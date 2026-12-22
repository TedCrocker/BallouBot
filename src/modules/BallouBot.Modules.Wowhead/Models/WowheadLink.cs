namespace BallouBot.Modules.Wowhead.Models;

/// <summary>
/// A Wowhead page referenced by a pasted URL, with the item's random-enchantment
/// (<c>?rand=</c>) ID when the URL selects one.
/// </summary>
public readonly record struct WowheadLink(string Type, long Id, int? RandomPropertyId = null);
