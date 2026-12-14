namespace BallouBot.Core.Entities;

/// <summary>
/// Stores Wowhead link-expansion configuration for a guild.
/// Controls which channel is watched for [bracketed] lookups and whether the feature is enabled.
/// </summary>
public class WowheadConfig
{
    /// <summary>
    /// Gets or sets the primary key.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the Discord guild (server) ID.
    /// </summary>
    public ulong GuildId { get; set; }

    /// <summary>
    /// Gets or sets the channel to watch for messages containing [bracketed] item/quest lookups.
    /// </summary>
    public ulong ChannelId { get; set; }

    /// <summary>
    /// Gets or sets whether Wowhead link expansion is enabled for this guild.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional Discord webhook URL used to post tooltips.
    /// When set, replies are sent via this webhook so they also work in channels
    /// linked to World of Warcraft guild chat (where the bot token is blocked).
    /// </summary>
    public string? WebhookUrl { get; set; }

    /// <summary>
    /// Gets or sets when this record was created.
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Gets or sets when this record was last updated.
    /// </summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Navigation property: the parent guild settings.
    /// </summary>
    public GuildSettings? GuildSettings { get; set; }
}