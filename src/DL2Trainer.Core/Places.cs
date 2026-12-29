using System.IO.Compression;
using System.Text;

namespace DL2Trainer.Core;

/// <summary>Something to find on a map. The position is in the game's own units, which are metres, with Y up.</summary>
/// <param name="Id">The game's own id, or the file name of a quest. A collectible that can be in one of two places has two entries with the same id.</param>
/// <param name="Set">The list it belongs to, one of <see cref="Places.Sets"/>.</param>
/// <param name="Map">The map it is on, as the game names it.</param>
/// <param name="Step">For the next step of a quest, the id of that step in the story. 0 for everything else.</param>
public sealed record Place(string Id, string Set, string Title, string Map, float X, float Y, float Z, ulong Step = 0);

/// <summary>
/// Where things are. The inhibitors come from the location file in the game's own archive, which is read on first use:
/// a list of pointers to records, where every pointer is the offset in the file plus 1.
/// The other places come from places.tsv, which tools/places.py makes from the game's archives.
/// </summary>
public sealed class Places
{
    public const string City = "city", Opera = "dlc_opera";
    public const string Inhibitors = "Inhibitors", Postcards = "Postcards", Tapes = "Tapes", Notes = "Notes", MainQuests = "Main quests", SideQuests = "Side quests", Plus = "New Game+";
    /// <summary>The lists, in the order in which they are shown. The last one holds the inhibitors that are only there in New Game+.</summary>
    public static IReadOnlyList<string> Sets { get; } = [Inhibitors, Postcards, Tapes, Notes, MainQuests, SideQuests, Plus];
    public static bool HasQuests(string set) => set is MainQuests or SideQuests;
    /// <summary>What the ids of all collectibles start with.</summary>
    public const string Prefix = "Collectable_";
    private const string InhibitorPrefix = Prefix + "Inhibitor_";
    internal const string Entry = "maps/city/city.location_mgr.pc.bin";
    /// <summary>Offsets in a record of the 3x4 matrix and of the pointer to the name of what lies there.</summary>
    internal const int MatrixAt = 0x50, NameAt = 0xF8;
    private const int MaxBytes = 16 << 20, MaxRecords = 20000;
    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["OW"] = "Open world", ["GRE_Q"] = "GRE quarantine", ["MS"] = "Metro station", ["AD"] = "Airdrop", ["Plus"] = Plus,
    };
    internal static readonly Dictionary<string, string> TableKinds = new() { ["Postcard"] = Postcards, ["Tape"] = Tapes, ["Note"] = Notes, ["Main quest"] = MainQuests, ["Side quest"] = SideQuests };

    private readonly Lazy<IReadOnlyList<Place>> all;
    private readonly Lazy<IReadOnlyDictionary<string, Quest>> quests;

    /// <param name="archive">The archive with the location file.</param>
    /// <param name="text">Display name for a text key, or empty.</param>
    internal Places(Func<string?> archive, Func<string, string> text) => (all, quests) = (new(() => [.. Read(archive()), .. Table(Embedded("places.tsv"), text)]), new(() => Quest.Table(Embedded("quests.tsv"), text)));

    /// <summary>How to call a map in a sentence.</summary>
    public static string MapName(string map) => map == Opera ? "Carnage Hall (Bloody Ties)" : "the city";

    /// <summary>Without the inhibitors if the archive cannot be read.</summary>
    public IReadOnlyList<Place> All => all.Value;

    /// <summary>What tells how far each quest is, by the id of the quest.</summary>
    internal IReadOnlyDictionary<string, Quest> Quests => quests.Value;

    /// <summary>The archive belonging to a game DLL: four folders up from it, or null.</summary>
    public static string? ArchiveFor(string? gameDll)
    {
        var folder = gameDll;
        for (var i = 0; i < 4; i++) folder = Path.GetDirectoryName(folder);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "source", "data1.pak");
    }

    private static IReadOnlyList<Place> Read(string? path)
    {
        if (path is null || !File.Exists(path)) return [];
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry(Entry);
            if (entry is null || entry.Length is <= 0 or > MaxBytes) return [];
            var data = new byte[entry.Length];
            using (var stream = entry.Open()) stream.ReadExactly(data);
            return Parse(data);
        }
        // A damaged archive must never stop the trainer: it only costs this page.
        catch (Exception) { return []; }
    }

    private static string Embedded(string name)
    {
        using var reader = new StreamReader(typeof(Places).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>Lines of map, kind, id, name, x, y and z, with tabs between them. A name can start with the key of a text of the game, between two &amp;.</summary>
    internal static IEnumerable<Place> Table(string table, Func<string, string> text)
    {
        foreach (var line in table.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.TrimEnd('\r').Split('\t');
            float At(int i) => float.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
            var name = f[3];
            if (name.StartsWith('&') && name.IndexOf('&', 1) is > 0 and var end)
            {
                var shown = text(name[1..end]).Trim();
                name = (shown.Length > 0 ? shown : (f[2].StartsWith(Prefix, StringComparison.Ordinal) ? f[2][Prefix.Length..] : f[2]).Replace('_', ' ')) + name[(end + 1)..];
            }
            yield return new Place(f[2], TableKinds[f[1]], name, f[0], At(4), At(5), At(6));
        }
    }

    /// <summary>Throws when the file is not in the known form.</summary>
    internal static IReadOnlyList<Place> Parse(byte[] data)
    {
        // The top bytes of the first pointer hold something else.
        var list = (int)((BitConverter.ToUInt64(data, 0) & MemoryExtensions.PointerMask) - 1);
        var count = BitConverter.ToInt32(data, 8);
        if (count is < 0 or > MaxRecords) throw new InvalidDataException("Unsupported location file");
        var found = new List<Place>();
        for (var i = 0; i < count; i++)
        {
            var record = Offset(data, list + i * 8) ?? throw new InvalidDataException("Unsupported location file");
            if (record + NameAt + 8 > data.Length) throw new InvalidDataException("Unsupported location file");
            // Other kinds of places keep other things here, which need not be pointers.
            if (Offset(data, record + NameAt) is not { } name) continue;
            var end = Array.IndexOf(data, (byte)0, name);
            var id = Encoding.Latin1.GetString(data, name, (end < 0 ? data.Length : end) - name);
            if (!id.StartsWith(InhibitorPrefix, StringComparison.Ordinal)) continue;
            var cut = id.LastIndexOf('_');
            var group = cut < InhibitorPrefix.Length ? "" : id[InhibitorPrefix.Length..cut];
            if (!Kinds.TryGetValue(group, out var kind) || !int.TryParse(id[(cut + 1)..], out var number)) continue;
            float At(int offset) => BitConverter.ToSingle(data, record + MatrixAt + offset);
            var place = new Place(id, kind == Plus ? Plus : Inhibitors, $"{kind} {number}", City, At(0x0C), At(0x1C), At(0x2C));
            if (!float.IsFinite(place.X) || !float.IsFinite(place.Y) || !float.IsFinite(place.Z)) throw new InvalidDataException("Unsupported location file");
            found.Add(place);
        }
        return found;
    }

    /// <summary>Follows a pointer in the file. Null if it does not lead into the file.</summary>
    private static int? Offset(byte[] data, int at)
    {
        var to = BitConverter.ToUInt64(data, at);
        return to > 0 && to <= (ulong)data.Length ? (int)(to - 1) : null;
    }
}
