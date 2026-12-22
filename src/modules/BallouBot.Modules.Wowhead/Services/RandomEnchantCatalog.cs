using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BallouBot.Modules.Wowhead.Services;

/// <summary>
/// One random enchantment an item can roll: its Wowhead <c>rand</c> ID, drop chance (%),
/// suffix ("of Shadow Wrath") and stats ("+10 Shadow Spell Damage").
/// </summary>
public sealed record RandomEnchantRoll(int Id, double Chance, string Suffix, IReadOnlyList<string> Stats);

/// <summary>
/// Which random enchantments each Classic item can roll, from Data/random-enchants.json
/// (regenerate with tools/RandomEnchantData/generate.py).
/// </summary>
public sealed class RandomEnchantCatalog
{
    private const string ResourceName = "BallouBot.Modules.Wowhead.random-enchants.json";

    private static readonly Lazy<RandomEnchantCatalog> DefaultCatalog = new(LoadDefault);

    private static readonly Regex PlusFirst = new(@"^\+(?<value>\d+)(?<pct>%?) (?<stat>.+)$", RegexOptions.Compiled);
    private static readonly Regex PlusLast = new(@"^(?<stat>.+) \+(?<value>\d+)$", RegexOptions.Compiled);

    private readonly Dictionary<long, int> _itemGroups;
    private readonly Dictionary<int, (int Id, double Chance)[]> _groups;
    private readonly Dictionary<int, (string Suffix, string[] Stats)> _rolls;

    private RandomEnchantCatalog(
        Dictionary<long, int> itemGroups,
        Dictionary<int, (int Id, double Chance)[]> groups,
        Dictionary<int, (string Suffix, string[] Stats)> rolls)
    {
        _itemGroups = itemGroups;
        _groups = groups;
        _rolls = rolls;
    }

    /// <summary>Gets the catalog embedded in this assembly.</summary>
    public static RandomEnchantCatalog Default => DefaultCatalog.Value;

    /// <summary>Gets an empty catalog (no item data).</summary>
    public static RandomEnchantCatalog Empty { get; } = new([], [], []);

    /// <summary>Reads a catalog from the random-enchants.json format.</summary>
    public static RandomEnchantCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var items = root.GetProperty("items").EnumerateObject()
            .ToDictionary(p => long.Parse(p.Name, CultureInfo.InvariantCulture), p => p.Value.GetInt32());
        var groups = root.GetProperty("groups").EnumerateObject()
            .ToDictionary(
                p => int.Parse(p.Name, CultureInfo.InvariantCulture),
                p => p.Value.EnumerateArray().Select(r => (r[0].GetInt32(), r[1].GetDouble())).ToArray());
        var rolls = root.GetProperty("rolls").EnumerateObject()
            .ToDictionary(
                p => int.Parse(p.Name, CultureInfo.InvariantCulture),
                p => (p.Value[0].GetString() ?? string.Empty, p.Value[1].EnumerateArray().Select(s => s.GetString() ?? string.Empty).ToArray()));

        return new RandomEnchantCatalog(items, groups, rolls);
    }

    /// <summary>
    /// Returns the rolls of <paramref name="suffix"/> ("of Shadow Wrath") that the item can have;
    /// empty if the item isn't in the catalog or can't roll that suffix.
    /// </summary>
    public IReadOnlyList<RandomEnchantRoll> GetRolls(long itemId, string suffix)
    {
        if (!_itemGroups.TryGetValue(itemId, out var groupId) || !_groups.TryGetValue(groupId, out var group))
        {
            return [];
        }

        return group
            .Where(r => _rolls.TryGetValue(r.Id, out var roll) && string.Equals(roll.Suffix, suffix, StringComparison.OrdinalIgnoreCase))
            .Select(r => new RandomEnchantRoll(r.Id, r.Chance, _rolls[r.Id].Suffix, _rolls[r.Id].Stats))
            .ToList();
    }

    /// <summary>
    /// Summarizes the stats across rolls, e.g. "+8–12 Agility, +8–12 Stamina" or "Mace Skill +2–6".
    /// </summary>
    public static string DescribeRange(IEnumerable<RandomEnchantRoll> rolls)
    {
        var ranges = new List<(string Key, string Prefix, string Suffix, bool PlusLast, int Min, int Max)>();
        var other = new List<string>();

        foreach (var stat in rolls.SelectMany(r => r.Stats))
        {
            var first = PlusFirst.Match(stat);
            var last = first.Success ? Match.Empty : PlusLast.Match(stat);
            if (!first.Success && !last.Success)
            {
                if (!other.Contains(stat)) other.Add(stat);
                continue;
            }

            var m = first.Success ? first : last;
            var value = int.Parse(m.Groups["value"].Value, CultureInfo.InvariantCulture);
            var pct = first.Success ? first.Groups["pct"].Value : string.Empty;
            var key = $"{(first.Success ? "+" : "-")}{pct}{m.Groups["stat"].Value}";
            var index = ranges.FindIndex(r => r.Key == key);
            if (index < 0)
            {
                ranges.Add((key, pct, m.Groups["stat"].Value, !first.Success, value, value));
            }
            else
            {
                var r = ranges[index];
                ranges[index] = r with { Min = Math.Min(r.Min, value), Max = Math.Max(r.Max, value) };
            }
        }

        var parts = ranges.Select(r =>
        {
            var amount = r.Min == r.Max ? $"+{r.Min}" : $"+{r.Min}–{r.Max}";
            return r.PlusLast ? $"{r.Suffix} {amount}" : $"{amount}{r.Prefix} {r.Suffix}";
        });

        return string.Join(", ", parts.Concat(other));
    }

    private static RandomEnchantCatalog LoadDefault()
    {
        using var stream = typeof(RandomEnchantCatalog).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return Empty;
        }

        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
