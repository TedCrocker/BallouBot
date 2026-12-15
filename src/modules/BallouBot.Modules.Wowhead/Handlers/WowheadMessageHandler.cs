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

namespace BallouBot.Modules.Wowhead.Handlers;

/// <summary>
/// Handles incoming messages, expanding [bracketed] item/quest names into Wowhead
/// tooltip embeds when posted in a guild's configured channel.
/// </summary>
public class WowheadMessageHandler
{
    private readonly IModuleContext _context;
    private readonly WowheadService _service;
    private readonly ILogger<WowheadMessageHandler> _logger;

    private const int MaxLookupsPerMessage = 3;
    private const int MaxDescriptionLength = 2048;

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
            if (message.Author.IsBot)
            {
                return;
            }

            if (message.Channel is not SocketGuildChannel guildChannel)
            {
                return;
            }

            // Only act when the message actually contains [bracketed] lookups, so ordinary
            // messages never trigger a config/log check.
            var queries = WowheadService.ExtractBracketQueries(message.Content);
            if (queries.Count == 0)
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
                _logger.LogWarning("Wowhead: [bracketed] lookup in guild {GuildId} but the module has no config (run /wowhead channel).", guildChannel.Guild.Id);
                return;
            }

            if (!config.IsEnabled)
            {
                _logger.LogWarning("Wowhead: [bracketed] lookup in guild {GuildId} but the module is disabled.", guildChannel.Guild.Id);
                return;
            }

            if (config.ChannelId != guildChannel.Id)
            {
                _logger.LogWarning("Wowhead: [bracketed] lookup in channel {ChannelId}, but the configured channel is {ConfiguredChannelId}.", guildChannel.Id, config.ChannelId);
                return;
            }

            var lookups = queries
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxLookupsPerMessage);

            foreach (var query in lookups)
            {
                var entity = await _service.LookupAsync(query);
                if (entity is null)
                {
                    _logger.LogInformation("Wowhead: no match found for '{Query}'.", query);
                    continue;
                }

                var embed = BuildEmbed(entity);

                if (!string.IsNullOrEmpty(config.WebhookUrl))
                {
                    if (await SendViaWebhookAsync(config.WebhookUrl, embed, entity))
                    {
                        _logger.LogInformation("Wowhead: posted tooltip for '{Name}' ({Type}/{Id}) via webhook.", entity.Name, entity.Type, entity.Id);
                    }
                }
                else
                {
                    await message.Channel.SendMessageAsync(embed: embed);
                    _logger.LogInformation("Wowhead: posted tooltip for '{Name}' ({Type}/{Id}).", entity.Name, entity.Type, entity.Id);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling message in Wowhead module.");
        }
    }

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
        var description = FormatTooltipForDiscord(entity);

        var builder = new EmbedBuilder()
            .WithTitle(string.IsNullOrWhiteSpace(entity.Name) ? "Wowhead" : entity.Name)
            .WithColor(QualityColor(entity.Quality));

        if (!string.IsNullOrEmpty(entity.Url))
        {
            builder.WithUrl(entity.Url);
        }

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
    /// Removes hidden lines, merges related lines (speed + dps, drop source + chance),
    /// and ANSI-colors item level (yellow) and equip effects (green).
    /// </summary>
    internal static string FormatTooltipForDiscord(WowheadEntity entity)
    {
        var rawText = entity.TooltipText;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        var lines = rawText.Split('\n')
            .Select(static l => l.Trim())
            .Where(static l => l.Length > 0)
            .ToList();

        // Remove hidden lines.
        var filtered = new List<string>();
        foreach (var line in lines)
        {
            if (line.Equals(entity.Name, StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Durability ", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Sell Price:", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Equals("Powered by Wowhead", StringComparison.OrdinalIgnoreCase)) continue;
            filtered.Add(line);
        }

        // Merge related lines.
        var merged = new List<string>();
        for (var i = 0; i < filtered.Count; i++)
        {
            var line = filtered[i];
            var hasNext = i + 1 < filtered.Count;
            var next = hasNext ? filtered[i + 1] : string.Empty;

            // "Speed X" + "(Y damage per second)" -> "Speed X (Y damage per second)".
            if (hasNext
                && line.StartsWith("Speed ", StringComparison.OrdinalIgnoreCase)
                && IsDpsLine(next))
            {
                merged.Add(line + " " + next);
                i++;
                continue;
            }

            // "Dropped by: X" + "Drop Chance: Y%" -> "Dropped By: X (Y%)".
            if (hasNext
                && line.StartsWith("Dropped by:", StringComparison.OrdinalIgnoreCase)
                && next.StartsWith("Drop Chance:", StringComparison.OrdinalIgnoreCase))
            {
                var source = line["Dropped by:".Length..].Trim();
                var chance = next["Drop Chance:".Length..].Trim();
                merged.Add("Dropped By: " + source + " (" + chance + ")");
                i++;
                continue;
            }

            merged.Add(line);
        }

        // ANSI color: item level = yellow, equip/effects = green.
        var result = new List<string>();
        foreach (var line in merged)
        {
            if (line.StartsWith("Item Level ", StringComparison.OrdinalIgnoreCase))
            {
                result.Add("\u001b[33m" + line + "\u001b[0m");
            }
            else if (line.StartsWith("Equip: ", StringComparison.OrdinalIgnoreCase)
                     || line.StartsWith("Use: ", StringComparison.OrdinalIgnoreCase)
                     || line.StartsWith("Chance on hit: ", StringComparison.OrdinalIgnoreCase))
            {
                result.Add("\u001b[32m" + line + "\u001b[0m");
            }
            else
            {
                result.Add(line);
            }
        }

        var formatted = string.Join("\n", result);
        var wrapperOverhead = 14;
        if (formatted.Length > MaxDescriptionLength - wrapperOverhead)
        {
            formatted = formatted[..(MaxDescriptionLength - wrapperOverhead - 1)] + "…";
        }
        return "```ansi\n" + formatted + "\n```";
    }

    /// <summary>
    /// Returns true when a line looks like a DPS summary, e.g. "(27.12 damage per second)".
    /// </summary>
    private static bool IsDpsLine(string line)
    {
        return line.StartsWith('(')
            && line.EndsWith(')')
            && line.Contains("damage per second", StringComparison.OrdinalIgnoreCase);
    }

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