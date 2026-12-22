namespace BallouBot.Modules.Wowhead.Models;

/// <summary>
/// Represents a resolved Wowhead item or quest with its converted tooltip content.
/// </summary>
public class WowheadEntity
{
    /// <summary>
    /// Gets or sets the entity type used in Wowhead URLs/tooltips ("item" or "quest").
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Wowhead entity ID.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets the item's random-enchantment ID (Wowhead <c>?rand=</c>), when a specific roll was requested.
    /// </summary>
    public int? RandomPropertyId { get; set; }

    /// <summary>
    /// Gets or sets the display name of the entity.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the item quality (null for quests and non-item entities).
    /// </summary>
    public int? Quality { get; set; }

    /// <summary>
    /// Gets or sets the icon filename (e.g., "inv_sword_39"), if any.
    /// </summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the tooltip content converted to plain text.
    /// </summary>
    public string TooltipText { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the canonical Wowhead page URL (e.g., "https://www.wowhead.com/item=19019").
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full URL to the large icon image.
    /// </summary>
    public string IconUrl { get; set; } = string.Empty;
}