namespace BallouBot.Modules.Wowhead.Models;

/// <summary>
/// A reference to a Wowhead entity parsed from a pasted link, e.g.
/// <c>https://www.wowhead.com/forever/item=19019/thunderfury</c>.
/// </summary>
/// <param name="Type">Entity type key used in Wowhead URLs ("item", "quest", "npc", ...), lower-case.</param>
/// <param name="Id">The Wowhead entity ID.</param>
public sealed record WowheadLink(string Type, long Id);
