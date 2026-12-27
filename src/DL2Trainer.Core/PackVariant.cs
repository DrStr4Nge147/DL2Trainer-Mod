using System.Text.RegularExpressions;

namespace DL2Trainer.Core;

/// <summary>
/// What tells apart entries that have the same name, read from their IDs. An ID is taken as words joined by
/// underscores. The numbers are the ID's own, and a word of uncertain meaning is shown as written.
/// </summary>
internal static class PackVariant
{
    private const string Base = "Base";

    // In the order they are listed in.
    private static readonly string[] Sizes = ["Small", "Medium", "Large"];
    private static readonly string[] Suffixes = ["Nightrunner", "TR", "NG", "MAX", "Challenge", "Dukes", "Renegades", "Shaft", "Tip"];

    // The colours of outfit parts stand for qualities, in the same order.
    private static readonly string[] Colors = ["White", "Green", "Blue", "Violet", "Orange"];
    private static readonly string[] Qualities = ["Common", "Uncommon", "Rare", "Unique", "Artifact"];

    // "r" and "t" count only in lower case: capitals are other things.
    private static readonly Regex Numbered = new(@"^(?:(?<upgrade>(?i:upgrade))|(?<rank>r)|(?<tier>t|(?i:tier)))(?<number>\d+)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex Digits = new(@"\d+", RegexOptions.CultureInvariant);

    private enum Kind { Word, Size, Upgrade, Grade, Suffix }

    private readonly record struct Token(string Written, string Text, Kind Kind);

    /// <summary>
    /// The entries with their <see cref="PackDefinition.Variant"/>. No two of the same type and name get the
    /// same one. An entry the game has no name for gets none: its ID is its name.
    /// </summary>
    public static List<PackDefinition> Label(IReadOnlyList<PackDefinition> entries)
    {
        var result = entries.ToList();
        var groups = Enumerable.Range(0, result.Count).Where(i => result[i].Title != result[i].Code)
            .GroupBy(i => (result[i].Type, result[i].Title.ToUpperInvariant()));
        foreach (var group in groups)
        {
            int[] members = [.. group];
            var variants = Of([.. members.Select(i => result[i].Code)]);
            for (var i = 0; i < members.Length; i++) result[members[i]] = result[members[i]] with { Variant = variants[i] };
        }
        return result;
    }

    /// <summary>The variants of the IDs that share one name.</summary>
    private static string[] Of(string[] codes)
    {
        var tokens = codes.Select(Read).ToArray();
        if (codes.Length == 1) return [string.Join(", ", tokens[0].Where(t => t.Kind == Kind.Size).Select(t => t.Text))];

        var counts = tokens.SelectMany(t => t.Select(w => w.Written).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(w => w, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var upgrades = tokens.Any(t => t.Any(w => w.Kind == Kind.Upgrade));
        // Sizes, upgrades, ranks, tiers and qualities always count. A plain word that most of the IDs have is
        // part of what the thing is called; a suffix is left out only when all of them have it.
        var result = tokens.Select(t => Join(t, w => w.Kind switch
        {
            Kind.Word => counts[w.Written] * 2 <= codes.Length,
            Kind.Suffix => counts[w.Written] < codes.Length,
            _ => true,
        }, upgrades)).ToArray();

        // Where that is not enough: every word the IDs do not all have, and at worst the whole ID.
        for (var level = 1; level <= 2; level++)
        {
            var same = result.GroupBy(v => v, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (same.Count == 0) break;
            for (var i = 0; i < codes.Length; i++)
            {
                if (!same.Contains(result[i])) continue;
                result[i] = level == 2 ? codes[i]
                    : Join(tokens[i], w => w.Kind is not (Kind.Word or Kind.Suffix) || counts[w.Written] < codes.Length, upgrades);
            }
        }
        return result;
    }

    private static Token[] Read(string code)
    {
        var outfit = code.StartsWith("Outfitset_", StringComparison.OrdinalIgnoreCase);
        return [.. code.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(word =>
        {
            if (char.IsAsciiDigit(word[^1]) && Numbered.Match(word) is { Success: true } match)
            {
                var (name, kind) = match.Groups["upgrade"].Success ? ("Upgrade", Kind.Upgrade)
                    : (match.Groups["rank"].Success ? "Rank" : "Tier", Kind.Grade);
                return new Token(word, $"{name} {match.Groups["number"].Value}", kind);
            }
            if (Known(Sizes, word) is { } size) return new Token(word, size, Kind.Size);
            if (outfit && Array.FindIndex(Colors, c => c.Equals(word, StringComparison.OrdinalIgnoreCase)) is >= 0 and var level)
                return new Token(word, Qualities[level], Kind.Grade);
            return Known(Suffixes, word) is { } suffix ? new Token(word, suffix, Kind.Suffix) : new Token(word, word, Kind.Word);
        })];
    }

    private static string? Known(string[] words, string word) => words.FirstOrDefault(w => w.Equals(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>The shown words in the ID's order. Plain words next to each other stay together.</summary>
    private static string Join(Token[] tokens, Func<Token, bool> shown, bool upgrades)
    {
        var parts = new List<(string Text, Kind Kind)>();
        var last = -2;
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (!shown(token)) continue;
            if (token.Kind == Kind.Word && last == i - 1 && parts[^1].Kind == Kind.Word) parts[^1] = ($"{parts[^1].Text} {token.Text}", Kind.Word);
            else parts.Add((token.Text, token.Kind));
            last = i;
        }
        // "Base": the one without an upgrade number, or without anything else to show.
        var plain = upgrades && !tokens.Any(t => t.Kind == Kind.Upgrade) && parts.All(p => p.Kind is not Kind.Word);
        if (plain || parts.Count == 0) parts.Insert(parts.FindLastIndex(p => p.Kind == Kind.Size) + 1, (Base, Kind.Upgrade));
        return string.Join(", ", parts.Select(p => p.Text));
    }

    /// <summary>
    /// Sorts variants of one name in natural order with <see cref="StringComparer.Ordinal"/>: Base before
    /// Upgrade 1, Rank 2 before Rank 10, sizes and qualities from the lowest, and each suffix together.
    /// </summary>
    public static string SortKey(string variant)
    {
        var parts = variant.Split(", ");
        var suffixes = parts.Where(p => Suffixes.Contains(p)).Select(p => $"{Array.IndexOf(Suffixes, p):00}");
        var rest = parts.Where(p => !Suffixes.Contains(p)).Select(p =>
            p == Base ? "\u0001"
            : Array.IndexOf(Sizes, p) is >= 0 and var size ? $"\u0002{size}"
            : Qualities.Contains(p) ? $"\u0003{Array.IndexOf(Qualities, p)}"
            : Digits.Replace(p, m => m.Value.PadLeft(9, '0')));
        return string.Join('\u0000', suffixes) + "\u0004" + string.Join('\u0000', rest);
    }
}
