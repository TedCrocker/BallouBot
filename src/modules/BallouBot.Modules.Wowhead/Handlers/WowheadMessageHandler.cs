using BallouBot.Core;
using BallouBot.Data;
using BallouBot.Modules.Wowhead.Models;
using BallouBot.Modules.Wowhead.Services;
using Discord;
using Discord.Webhook;
using Discord.WebSocket;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;

namespace BallouBot.Modules.Wowhead.Handlers;

/// <summary>
/// Handles incoming messages, expanding bracketed names and Wowhead page URLs into
/// tooltip embeds when posted in a guild's configured channel.
/// </summary>
public class WowheadMessageHandler
{
    private readonly IModuleContext _context;
    private readonly WowheadService _service;
    private readonly ILogger<WowheadMessageHandler> _logger;

    private const int MaxLookupsPerMessage = 3;
    private const int MaxDescriptionLength = 2048;
    // Keep the two tooltip columns inside Discord's compact, copyable ANSI code block.
    private const int TooltipWidth = 43;

    // True-color ANSI sequences for tooltip lines (gold / uncommon green).
    internal const string ItemLevelAnsi = "\u001b[38;2;255;209;0m";
    internal const string EquipAnsi = "\u001b[38;2;30;255;0m";

    private static readonly Regex SlotAndType = new(
        @"^(?<left>Two-Hand|One-Hand|Main Hand|Off Hand|Held In Off-hand|Ranged|Head|Neck|Shoulder|Back|Chest|Wrist|Hands|Waist|Legs|Feet|Finger|Trinket|Shirt|Tabard)\s+(?<right>Axe|Sword|Mace|Dagger|Staff|Polearm|Fist Weapon|Bow|Crossbow|Gun|Wand|Thrown|Fishing Pole|Shield|Cloth|Leather|Mail|Plate|Miscellaneous)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DamageAndSpeed = new(
        @"^(?<left>.+? Damage)\s+(?<right>Speed\s+[\d.,]+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DamageOnly = new(
        @"^.+? Damage$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SpeedOnly = new(
        @"^Speed\s+[\d.,]+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Initializes a new instance of the <see cref="WowheadMessageHandler"/> class.
    /// </summary>
    public WowheadMessageHandler(IModuleContext context, WowheadService service)
    {
        _context = context;
        _service = service;
        _logger = context.GetLogger<WowheadMessageHandler>();
    }

    /// <summary>
    /// Handles the MessageReceived event for the Wowhead module.
    /// </summary>
    public async Task HandleMessageReceivedAsync(SocketMessage message)
    {
        try
        {
            // Ignore every bot and webhook, including BallouBot's own tooltips.
            if (message.Author.IsBot || message.Author.IsWebhook)
            {
                return;
            }

            if (message.Channel is not SocketGuildChannel guildChannel)
            {
                return;
            }

            // Read the user's message text, never URLs in the embeds we post.
            var queries = WowheadService.ExtractBracketQueries(message.Content);
            var links = WowheadService.ExtractWowheadLinks(message.Content);
            if (queries.Count == 0 && links.Count == 0)
            {
                return;
            }

            using var scope = _context.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BotDbContext>();

            var config = await db.WowheadConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.GuildId == guildChannel.Guild.Id);

            if (config is null)
            {
                _logger.LogWarning("Wowhead: lookup in guild {GuildId} but the module has no config (run /wowhead channel).", guildChannel.Guild.Id);
                return;
            }

            if (!config.IsEnabled)
            {
                _logger.LogWarning("Wowhead: lookup in guild {GuildId} but the module is disabled.", guildChannel.Guild.Id);
                return;
            }

            if (config.ChannelId != guildChannel.Id)
            {
                _logger.LogWarning("Wowhead: lookup in channel {ChannelId}, but the configured channel is {ConfiguredChannelId}.", guildChannel.Id, config.ChannelId);
                return;
            }

            var entities = await ResolveEntitiesAsync(_service, links, queries, _logger);
            var postedUrlTooltip = false;

            foreach (var entity in entities)
            {
                var embed = BuildEmbed(entity);

                if (!string.IsNullOrEmpty(config.WebhookUrl))
                {
                    if (await SendViaWebhookAsync(config.WebhookUrl, embed, entity))
                    {
                        postedUrlTooltip |= IsFromLink(entity, links);
                        _logger.LogInformation("Wowhead: posted tooltip for '{Name}' ({Type}/{Id}) via webhook.", entity.Name, entity.Type, entity.Id);
                    }
                }
                else
                {
                    await message.Channel.SendMessageAsync(embed: embed);
                    postedUrlTooltip |= IsFromLink(entity, links);
                    _logger.LogInformation("Wowhead: posted tooltip for '{Name}' ({Type}/{Id}).", entity.Name, entity.Type, entity.Id);
                }
            }

            // Discord adds its own Wowhead link preview to the user's message.
            // Hide that preview once our tooltip has been posted, preserving other flags.
            var currentFlags = message.Flags ?? MessageFlags.None;
            if (postedUrlTooltip && !currentFlags.HasFlag(MessageFlags.SuppressEmbeds))
            {
                try
                {
                    // Editing through the channel permits flag-only edits to another
                    // user's message when the bot has Manage Messages permission.
                    await message.Channel.ModifyMessageAsync(message.Id,
                        properties => properties.Flags = currentFlags | MessageFlags.SuppressEmbeds);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Wowhead: could not suppress the link preview on message {MessageId}; check Manage Messages permission.",
                        message.Id);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling message in Wowhead module.");
        }
    }

    internal static async Task<List<WowheadEntity>> ResolveEntitiesAsync(
        WowheadService service, IEnumerable<WowheadLink> links, IEnumerable<string> queries, ILogger? logger = null)
    {
        var entities = new List<WowheadEntity>();
        var seen = new HashSet<(string Type, long Id, int? Rand)>();
        var linkedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Direct URLs identify the exact item/spell and take precedence over
        // a bracketed name in the same message (including Markdown links).
        foreach (var (type, id, rand) in links.Distinct())
        {
            if (entities.Count >= MaxLookupsPerMessage) break;
            var entity = await service.LookupByIdAsync(type, id, rand);
            if (entity is null)
            {
                logger?.LogInformation("Wowhead: no match found for {Type}={Id}.", type, id);
                continue;
            }

            if (!seen.Add((entity.Type, entity.Id, entity.RandomPropertyId))) continue;
            entities.Add(entity);
            linkedNames.Add(entity.Name);
        }

        foreach (var query in queries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (entities.Count >= MaxLookupsPerMessage) break;
            if (linkedNames.Contains(query)) continue;
            var entity = await service.LookupAsync(query);
            if (entity is null)
            {
                logger?.LogInformation("Wowhead: no match found for '{Query}'.", query);
                continue;
            }

            if (seen.Add((entity.Type, entity.Id, entity.RandomPropertyId))) entities.Add(entity);
        }

        return entities;
    }

    private static bool IsFromLink(WowheadEntity entity, IEnumerable<WowheadLink> links) =>
        links.Any(l => l.Type == entity.Type && l.Id == entity.Id);

    /// <summary>
    /// Sends a tooltip embed via a Discord webhook. Used for channels linked to WoW guild chat,
    /// where the bot token is blocked but webhooks are allowed.
    /// </summary>
    private async Task<bool> SendViaWebhookAsync(string webhookUrl, Embed embed, WowheadEntity entity)
    {
        try
        {
            using var webhook = new DiscordWebhookClient(webhookUrl);
            await webhook.SendMessageAsync(embeds: [embed]);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Wowhead: failed to send tooltip for '{Name}' via webhook.", entity.Name);
            return false;
        }
    }

    /// <summary>
    /// Builds a Discord embed representing a Wowhead item/quest tooltip.
    /// </summary>
    internal static Embed BuildEmbed(WowheadEntity entity)
    {
        // Item and spell names live inside the ANSI block. Items use their
        // quality color; spells (including talents) use white.
        var isItem = entity.Type.Equals("item", StringComparison.OrdinalIgnoreCase);
        var isSpell = entity.Type.Equals("spell", StringComparison.OrdinalIgnoreCase);
        var isColoredTooltip = isItem || isSpell;
        var name = string.IsNullOrWhiteSpace(entity.Name) ? "Wowhead" : entity.Name;
        var escapedName = name.Replace("\\", "\\\\").Replace("[", "\\[")
            .Replace("]", "\\]").Replace("*", "\\*");
        var heading = string.IsNullOrEmpty(entity.Url)
            ? $"**{escapedName}**"
            : $"**[{escapedName}]({entity.Url})**";
        var pageLink = isColoredTooltip && !string.IsNullOrEmpty(entity.Url)
            ? entity.Url
            : string.Empty;
        var reserved = isColoredTooltip ? pageLink.Length + (pageLink.Length > 0 ? 1 : 0) : heading.Length + 1;
        var tooltip = FormatTooltipForDiscord(entity, MaxDescriptionLength - reserved);
        var description = isColoredTooltip
            ? string.IsNullOrEmpty(pageLink) ? tooltip : tooltip + "\n" + pageLink
            : string.IsNullOrEmpty(tooltip) ? heading : heading + "\n" + tooltip;

        var builder = new EmbedBuilder()
            .WithColor(isSpell ? new Color(0xFFFFFF) : QualityColor(entity.Quality));

        if (!string.IsNullOrEmpty(entity.IconUrl))
        {
            builder.WithThumbnailUrl(entity.IconUrl);
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            builder.WithDescription(description);
        }

        return builder.Build();
    }

    /// <summary>
    /// Formats a Wowhead tooltip into a compact Discord code block.
    /// Displays an item's quality-colored or a spell's white name once, then removes the duplicate
    /// Wowhead HTML name, durability, and "Powered by Wowhead" lines.
    /// Retains drop chance and sell price when Wowhead supplies them, and ANSI-colors
    /// item level (yellow) and equip effects (green).
    /// </summary>
    internal static string FormatTooltipForDiscord(WowheadEntity entity, int maxLength = MaxDescriptionLength)
    {
        var rawText = entity.TooltipText;
        var isItem = entity.Type.Equals("item", StringComparison.OrdinalIgnoreCase);
        var isSpell = entity.Type.Equals("spell", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawText) && !isItem && !isSpell)
        {
            return string.Empty;
        }

        var lines = (rawText ?? string.Empty).Split('\n');
        var result = new List<string>();
        var tooltipWidth = TooltipWidth;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            // Item and spell names appear as the first line of the ANSI block.
            if (result.Count == 0 && !string.IsNullOrWhiteSpace(entity.Name)
                && (line.StartsWith(entity.Name, StringComparison.OrdinalIgnoreCase)
                    || (line.Length >= 4 && entity.Name.StartsWith(line, StringComparison.OrdinalIgnoreCase))))
            {
                // Wowhead sometimes appends the item level to the name's HTML row.
                line = line.StartsWith(entity.Name, StringComparison.OrdinalIgnoreCase)
                    ? line[entity.Name.Length..].Trim()
                    : string.Empty;
                if (line.Length == 0)
                {
                    continue;
                }
            }
            if (line.StartsWith("Durability ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (line.Equals("Powered by Wowhead", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // ANSI color: item level = gold, equip/effects = uncommon green (true-color)
            if (line.StartsWith("Item Level ", StringComparison.OrdinalIgnoreCase))
            {
                result.Add($"{ItemLevelAnsi}{line}\u001b[0m");
            }
            else if (line.StartsWith("Equip: ", StringComparison.OrdinalIgnoreCase)
                     || line.StartsWith("Use: ", StringComparison.OrdinalIgnoreCase)
                     || line.StartsWith("Chance on hit: ", StringComparison.OrdinalIgnoreCase))
            {
                result.Add($"{EquipAnsi}{line}\u001b[0m");
            }
            else
            {
                if (SpeedOnly.IsMatch(line) && result.Count > 0 && DamageOnly.IsMatch(result[^1]))
                {
                    // Some Wowhead tooltips put damage and speed in separate HTML rows.
                    // Keep them together in the same copyable, aligned text row.
                    result[^1] = AlignRight(result[^1], line, tooltipWidth);
                }
                else
                {
                    result.Add(AlignTooltipColumns(line, tooltipWidth));
                }
            }
        }

        if (isItem)
        {
            // Wowhead can put sell price or other text between the loot source and
            // its chance. Attach each percentage to the nearest preceding source.
            for (var i = result.Count - 1; i >= 0; i--)
            {
                if (!result[i].StartsWith("Drop Chance:", StringComparison.OrdinalIgnoreCase)) continue;
                var chance = result[i]["Drop Chance:".Length..].Trim();
                if (chance.Length == 0) continue;

                for (var source = i - 1; source >= 0; source--)
                {
                    if (!result[source].StartsWith("Dropped by:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!result[source].EndsWith($"({chance})", StringComparison.Ordinal))
                    {
                        result[source] += $" ({chance})";
                    }
                    result.RemoveAt(i);
                    break;
                }
            }
        }

        if (isItem || isSpell)
        {
            var name = string.IsNullOrWhiteSpace(entity.Name) ? (isItem ? "Item" : "Spell") : entity.Name;
            var rgb = isItem && entity.Quality is >= 0 and <= 7
                ? QualityColor(entity.Quality).RawValue : 0xFFFFFFu;
            // Palette first for older Discord renderers; RGB overrides it where
            // true-color ANSI is supported. SGR 38 changes only the foreground.
            result.Insert(0, $"\u001b[1;{(isSpell ? 37 : QualityAnsiColor(entity.Quality))}m" +
                $"\u001b[38;2;{(rgb >> 16) & 0xFF};{(rgb >> 8) & 0xFF};{rgb & 0xFF}m{name}\u001b[0m");
        }

        var formatted = string.Join("\n", result);
        var wrapperOverhead = 14; // ```ansi\n + \n```
        if (formatted.Length > maxLength - wrapperOverhead)
        {
            formatted = formatted[..(maxLength - wrapperOverhead - 1)] + "…";
        }
        return "```ansi\n" + formatted + "\n```";
    }

    /// <summary>
    /// Restores the right-hand column in item tooltip rows flattened by the HTML converter.
    /// Monospaced code blocks keep the spacing and let users select/copy the item text.
    /// </summary>
    internal static string AlignTooltipColumns(string line, int width = TooltipWidth)
    {
        var match = DamageAndSpeed.Match(line);
        if (!match.Success)
        {
            match = SlotAndType.Match(line);
        }

        if (!match.Success)
        {
            return line;
        }

        var left = match.Groups["left"].Value;
        var right = match.Groups["right"].Value;
        return AlignRight(left, right, width);
    }

    private static string AlignRight(string left, string right, int width) =>
        left + new string(' ', Math.Max(1, width - left.Length - right.Length)) + right;

    // The first SGR sequence is a color fallback for clients without RGB ANSI.
    internal static int QualityAnsiColor(int? quality) => quality switch
    {
        0 => 30, // Poor: gray
        1 => 37, // Common: white
        2 => 32, // Uncommon: green
        3 => 34, // Rare: blue
        4 => 35, // Epic: purple/magenta
        5 => 33, // Legendary: closest available yellow/gold
        6 => 33, // Artifact: closest available yellow/gold
        7 => 36, // Heirloom: cyan
        _ => 37
    };

    /// <summary>
    /// Maps a Wowhead quality index to its associated Discord colour.
    /// Quests (and other non-item entities) fall back to a gold colour.
    /// </summary>
    internal static Color QualityColor(int? quality) => quality switch
    {
        0 => new Color(0x9D9D9D), // Poor
        1 => new Color(0xFFFFFF), // Common
        2 => new Color(0x1EFF00), // Uncommon
        3 => new Color(0x0070DD), // Rare
        4 => new Color(0xA335EE), // Epic
        5 => new Color(0xFF8000), // Legendary
        6 => new Color(0xE6CC80), // Artifact
        7 => new Color(0x00CCFF), // Heirloom
        _ => new Color(0xFFC90F), // Quests / default (gold)
    };
}
