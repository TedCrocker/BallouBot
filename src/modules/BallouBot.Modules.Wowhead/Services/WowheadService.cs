using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BallouBot.Modules.Wowhead.Models;
using Microsoft.Extensions.Logging;

namespace BallouBot.Modules.Wowhead.Services;

/// <summary>
/// Resolves item and quest names against Wowhead and converts their tooltips into
/// Discord-friendly plain text. No API key is required.
/// </summary>
public class WowheadService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<WowheadService> _logger;

    private const string SearchEndpoint = "https://www.wowhead.com/forever/search/suggestions-template";
    private const string TooltipEndpoint = "https://nether.wowhead.com/forever/tooltip/{0}/{1}";
    private const string IconUrlTemplate = "https://wow.zamimg.com/images/wow/icons/large/{0}.jpg";
    private const string EntityUrlTemplate = "https://www.wowhead.com/forever/{0}={1}";
    private const int DataEnv = 16;

    private static readonly Dictionary<string, string> SupportedEntityTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Item"] = "item",
            ["Quest"] = "quest",
            ["NPC"] = "npc",
            ["Object"] = "object",
            ["Spell"] = "spell",
            ["Zone"] = "zone",
            ["Achievement"] = "achievement",
            ["Currency"] = "currency",
            ["Faction"] = "faction",
        };

    public WowheadService(HttpClient httpClient, ILogger<WowheadService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    /// <summary>
    /// Maps a Wowhead suggestion typeName ("Item", "NPC", ...) to its entity key used in
    /// tooltip and page URLs, or null if the type isn't supported.
    /// </summary>
    private static string? ToEntityType(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        return SupportedEntityTypes.TryGetValue(typeName, out var key) ? key : null;
    }

    /// <summary>
    /// Looks up an item or quest by name and returns its tooltip content, or null if none found.
    /// </summary>
    public async Task<WowheadEntity?> LookupAsync(string? query)
    {
        var term = query?.Trim() ?? string.Empty;
        if (term.Length == 0)
        {
            return null;
        }

        try
        {
            var match = await SearchAsync(term);
            if (match is null)
            {
                return null;
            }

            var entityType = ToEntityType(match.TypeName);
            if (entityType is null)
            {
                return null;
            }

            var tooltip = await FetchTooltipAsync(entityType, match.Id);
            if (tooltip is null)
            {
                return null;
            }

            return BuildEntity(entityType, match.Id, tooltip, match, term);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to look up Wowhead entity for query '{Query}'.", term);
            return null;
        }
    }

    /// <summary>
    /// Looks up an entity directly by its type and ID (for example from a pasted Wowhead link)
    /// and returns its tooltip content, or null if the type is unsupported or nothing was found.
    /// </summary>
    public async Task<WowheadEntity?> LookupByIdAsync(string? type, long id)
    {
        var entityType = ToEntityType(type);
        if (entityType is null || id <= 0)
        {
            return null;
        }

        try
        {
            var tooltip = await FetchTooltipAsync(entityType, id);
            if (tooltip is null)
            {
                return null;
            }

            return BuildEntity(entityType, id, tooltip, match: null, fallbackName: "Wowhead");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to look up Wowhead {Type}/{Id}.", entityType, id);
            return null;
        }
    }

    /// <summary>
    /// Combines a tooltip response (and, for name searches, the matching search result)
    /// into a <see cref="WowheadEntity"/>.
    /// </summary>
    private static WowheadEntity BuildEntity(
        string entityType, long id, TooltipResponse tooltip, SearchResult? match, string fallbackName)
    {
        var name = string.IsNullOrWhiteSpace(tooltip.Name) ? match?.Name : tooltip.Name;
        var icon = string.IsNullOrEmpty(tooltip.Icon) ? match?.Icon : tooltip.Icon;

        return new WowheadEntity
        {
            Type = entityType,
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? fallbackName : name,
            // Some tooltip responses omit quality even when search supplies it.
            Quality = entityType == "item"
                ? tooltip.Quality is >= 0 ? tooltip.Quality : match?.Quality is >= 0 ? match.Quality : null
                : null,
            Icon = icon ?? string.Empty,
            TooltipText = ConvertTooltipHtmlToText(tooltip.Tooltip ?? string.Empty),
            Url = string.Format(EntityUrlTemplate, entityType, id),
            IconUrl = string.IsNullOrEmpty(icon)
                ? string.Empty
                : string.Format(IconUrlTemplate, icon)
        };
    }

    private async Task<SearchResult?> SearchAsync(string query)
    {
        var url = $"{SearchEndpoint}?q={Uri.EscapeDataString(query)}";
        using var response = await _httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Wowhead search returned {StatusCode} for '{Query}'.", (int)response.StatusCode, query);
            return null;
        }

        var payload = await response.Content.ReadFromJsonAsync<SearchResponse>();

        return payload?.Results
            .Where(r => ToEntityType(r.TypeName) is not null)
            .OrderBy(r => string.Equals(r.Name, query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(r => r.Popularity)
            .FirstOrDefault();
    }

    private async Task<TooltipResponse?> FetchTooltipAsync(string type, long id)
    {
        var url = $"{string.Format(TooltipEndpoint, type, id)}?dataEnv={DataEnv}&locale=0";
        using var response = await _httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Wowhead tooltip returned {StatusCode} for {Type}/{Id}.", (int)response.StatusCode, type, id);
            return null;
        }

        return await response.Content.ReadFromJsonAsync<TooltipResponse>();
    }

    /// <summary>
    /// Extracts [bracketed] lookup terms from a message. Returns an empty list if none exist.
    /// </summary>
    public static List<string> ExtractBracketQueries(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        var queries = new List<string>();
        foreach (Match match in Regex.Matches(content, @"\[([^\]\[\r\n]{1,128})\]"))
        {
            var query = match.Groups[1].Value.Trim();
            if (query.Length > 0)
            {
                queries.Add(query);
            }
        }

        return queries;
    }

    // Matches e.g. https://www.wowhead.com/item=19019, .../forever/item=19019/thunderfury.
    // Only the default and "forever" paths are accepted because the bot renders WoW: Forever
    // data; links for other game versions (classic, wotlk, ptr, ...) use different IDs/data.
    private static readonly Regex WowheadLinkRegex = new(
        @"https?://(?:www\.)?wowhead\.com/(?:forever/)?(?<type>item|quest|npc|object|spell|zone|achievement|currency|faction)=(?<id>\d{1,9})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Extracts Wowhead entity links (item, quest, npc, spell, ...) from a message,
    /// in order of appearance with duplicates removed. Returns an empty list if none exist.
    /// </summary>
    public static List<WowheadLink> ExtractWowheadLinks(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        var links = new List<WowheadLink>();
        foreach (Match match in WowheadLinkRegex.Matches(content))
        {
            var link = new WowheadLink(
                match.Groups["type"].Value.ToLowerInvariant(),
                long.Parse(match.Groups["id"].Value, System.Globalization.CultureInfo.InvariantCulture));

            if (!links.Contains(link))
            {
                links.Add(link);
            }
        }

        return links;
    }

    /// <summary>
    /// Converts Wowhead tooltip HTML into readable plain text suitable for a Discord embed.
    /// </summary>
    public static string ConvertTooltipHtmlToText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        // The denomination is encoded in the class, not in the visible text.
        // Preserve it before stripping the HTML tags (36 silver + 29 copper -> 36s 29c).
        var text = Regex.Replace(html,
            @"<span\b[^>]*\bclass\s*=\s*[""']?money(?<unit>gold|silver|copper)\b[^>]*>(?<amount>[\d,.]+)</span\s*>",
            match =>
            {
                var suffix = match.Groups["unit"].Value.ToLowerInvariant() switch
                {
                    "gold" => "g",
                    "silver" => "s",
                    _ => "c"
                };
                return match.Groups["amount"].Value + suffix;
            }, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<table\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        // Spell tooltips often place a <div> immediately after the linked name
        // (for example, "Boundless Light" followed by "Talent").
        text = Regex.Replace(text, @"<div\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</(tr|table|p|div|li)>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</(td|th)>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<!--.*?-->", string.Empty, RegexOptions.Singleline);
        text = Regex.Replace(text, @"<[^>]+>", string.Empty);
        text = System.Net.WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');
        // Wowhead can put these extra fields directly after Sell Price on one HTML row.
        text = Regex.Replace(text, @"[ \t]+(?=(?:Dropped by|Drop Chance):)", "\n", RegexOptions.IgnoreCase);

        var result = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = Regex.Replace(rawLine, @"[\t ]+", " ").Trim();
            if (line.Length == 0)
            {
                if (result.Count > 0 && result[^1].Length != 0)
                {
                    result.Add(string.Empty);
                }
            }
            else
            {
                result.Add(line);
            }
        }

        while (result.Count > 0 && result[^1].Length == 0)
        {
            result.RemoveAt(result.Count - 1);
        }

        return string.Join("\n", result);
    }

    private sealed class SearchResponse
    {
        [JsonPropertyName("results")]
        public List<SearchResult> Results { get; set; } = [];
    }

    private sealed class SearchResult
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("typeName")]
        public string? TypeName { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("quality")]
        public int? Quality { get; set; }

        [JsonPropertyName("popularity")]
        public int Popularity { get; set; }
    }

    private sealed class TooltipResponse
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("quality")]
        public int? Quality { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("tooltip")]
        public string? Tooltip { get; set; }
    }
}
