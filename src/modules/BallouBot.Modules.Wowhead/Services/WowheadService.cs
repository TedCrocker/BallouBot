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

    private static readonly Regex WowheadPageUrl = new(
        @"https?://(?:www\.)?wowhead\.com/(?:forever/)?(?<type>item|quest|npc|object|spell|zone|achievement|currency|faction)=(?<id>\d+)(?!\d)(?<rest>[^\s<>()\[\]]*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RandomPropertyParam = new(
        @"[?&]rand=(?<rand>-?\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string RandomEnchantmentLine = "<Random enchantment>";
    private const string SuffixSeparator = " of ";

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

    private readonly RandomEnchantCatalog _randomEnchants;

    public WowheadService(HttpClient httpClient, ILogger<WowheadService> logger, RandomEnchantCatalog? randomEnchants = null)
    {
        _httpClient = httpClient;
        _logger = logger;
        _randomEnchants = randomEnchants ?? RandomEnchantCatalog.Default;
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

            // "Wizard's Hand of Shadow Wrath" is a random-enchantment roll of "Wizard's Hand";
            // Wowhead's search only knows the base item.
            if (match is null || !string.Equals(match.Name, term, StringComparison.OrdinalIgnoreCase))
            {
                var suffixed = await LookupRandomSuffixAsync(term);
                if (suffixed is not null)
                {
                    return suffixed;
                }
            }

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

            var name = string.IsNullOrWhiteSpace(tooltip.Name) ? match.Name : tooltip.Name!;
            var icon = string.IsNullOrEmpty(tooltip.Icon) ? match.Icon : tooltip.Icon;

            return new WowheadEntity
            {
                Type = entityType,
                Id = match.Id,
                Name = string.IsNullOrWhiteSpace(name) ? term : name,
                // Some tooltip responses omit quality even when search supplies it.
                Quality = entityType == "item"
                    ? tooltip.Quality is >= 0 ? tooltip.Quality : match.Quality is >= 0 ? match.Quality : null
                    : null,
                Icon = icon ?? string.Empty,
                TooltipText = ConvertTooltipHtmlToText(tooltip.Tooltip ?? string.Empty),
                Url = string.Format(EntityUrlTemplate, entityType, match.Id),
                IconUrl = string.IsNullOrEmpty(icon)
                    ? string.Empty
                    : string.Format(IconUrlTemplate, icon)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to look up Wowhead entity for query '{Query}'.", term);
            return null;
        }
    }

    /// <summary>
    /// Looks up a specific Wowhead page without relying on ambiguous name search.
    /// </summary>
    public async Task<WowheadEntity?> LookupByIdAsync(string type, long id, int? randomPropertyId = null)
    {
        if (id <= 0 || !SupportedEntityTypes.Values.Contains(type, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        type = type.ToLowerInvariant();
        var rand = type == "item" && randomPropertyId is not null and not 0 ? randomPropertyId : null;
        try
        {
            var tooltip = await FetchTooltipAsync(type, id, rand);
            if (tooltip is null)
            {
                return null;
            }

            var icon = tooltip.Icon ?? string.Empty;
            return new WowheadEntity
            {
                Type = type,
                Id = id,
                RandomPropertyId = rand,
                Name = string.IsNullOrWhiteSpace(tooltip.Name) ? $"{type} {id}" : tooltip.Name,
                Quality = type == "item" && tooltip.Quality is >= 0 ? tooltip.Quality : null,
                Icon = icon,
                TooltipText = ConvertTooltipHtmlToText(tooltip.Tooltip ?? string.Empty),
                Url = string.Format(EntityUrlTemplate, type, id) + (rand is null ? string.Empty : $"?rand={rand}"),
                IconUrl = icon.Length == 0 ? string.Empty : string.Format(IconUrlTemplate, icon)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to look up Wowhead {Type}/{Id}.", type, id);
            return null;
        }
    }

    /// <summary>
    /// Resolves "Base Item of Suffix" to its base item when that item has a random enchantment.
    /// If the item can roll that suffix only one way, returns that exact roll; otherwise the
    /// tooltip shows the suffix's stat range (or "stats vary" for items not in the catalog).
    /// </summary>
    private async Task<WowheadEntity?> LookupRandomSuffixAsync(string term)
    {
        for (var i = term.LastIndexOf(SuffixSeparator, StringComparison.OrdinalIgnoreCase);
             i > 0;
             i = term.LastIndexOf(SuffixSeparator, i - 1, StringComparison.OrdinalIgnoreCase))
        {
            var baseName = term[..i].Trim();
            var suffix = term[(i + 1)..].Trim();

            var match = await SearchAsync(baseName);
            if (match is null
                || ToEntityType(match.TypeName) != "item"
                || !string.Equals(match.Name, baseName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var tooltip = await FetchTooltipAsync("item", match.Id);
            var tooltipText = ConvertTooltipHtmlToText(tooltip?.Tooltip ?? string.Empty);
            if (tooltip is null || !tooltipText.Contains(RandomEnchantmentLine, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rolls = _randomEnchants.GetRolls(match.Id, suffix);
            if (rolls.Count == 1)
            {
                var exact = await LookupByIdAsync("item", match.Id, rolls[0].Id);
                if (exact is not null)
                {
                    exact.Quality ??= match.Quality is >= 0 ? match.Quality : null;
                    return exact;
                }
            }

            if (rolls.Count > 0)
            {
                suffix = rolls[0].Suffix;
            }

            var detail = rolls.Count > 1 ? $"{suffix}: {RandomEnchantCatalog.DescribeRange(rolls)}" : $"{suffix}, stats vary";
            var name = string.IsNullOrWhiteSpace(tooltip.Name) ? match.Name : tooltip.Name!;
            var icon = string.IsNullOrEmpty(tooltip.Icon) ? match.Icon : tooltip.Icon;
            return new WowheadEntity
            {
                Type = "item",
                Id = match.Id,
                Name = $"{name} {suffix}",
                Quality = tooltip.Quality is >= 0 ? tooltip.Quality : match.Quality is >= 0 ? match.Quality : null,
                Icon = icon ?? string.Empty,
                TooltipText = tooltipText.Replace(RandomEnchantmentLine, $"<Random enchantment: {detail}>", StringComparison.OrdinalIgnoreCase),
                Url = string.Format(EntityUrlTemplate, "item", match.Id),
                IconUrl = string.IsNullOrEmpty(icon) ? string.Empty : string.Format(IconUrlTemplate, icon)
            };
        }

        return null;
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

    private async Task<TooltipResponse?> FetchTooltipAsync(string type, long id, int? randomPropertyId = null)
    {
        var url = $"{string.Format(TooltipEndpoint, type, id)}?dataEnv={DataEnv}&locale=0"
            + (randomPropertyId is null ? string.Empty : $"&rand={randomPropertyId}");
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

    /// <summary>
    /// Extracts direct Wowhead item/spell/etc. URLs from message text only.
    /// </summary>
    public static List<WowheadLink> ExtractWowheadLinks(string? content)
    {
        var links = new List<WowheadLink>();
        if (string.IsNullOrWhiteSpace(content))
        {
            return links;
        }

        foreach (Match match in WowheadPageUrl.Matches(content))
        {
            if (long.TryParse(match.Groups["id"].Value, out var id) && id > 0)
            {
                var rand = RandomPropertyParam.Match(match.Groups["rest"].Value);
                links.Add(new WowheadLink(
                    match.Groups["type"].Value.ToLowerInvariant(),
                    id,
                    rand.Success && int.TryParse(rand.Groups["rand"].Value, out var r) && r != 0 ? r : null));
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
