using System.IO.Compression;
using System.Text;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The inventory part of the stand-in game: the backpack and the catalog.</summary>
internal sealed unsafe partial class FakeGame
{
    public ulong Box;
    public ulong Catalog;

    public ulong Definition(string code, int index, string? key = null, ulong type = 0x2757B78)
    {
        var d = New(0x1E0);
        At<ulong>(d) = Dll + type;
        At<ulong>(d + 8) = Text(code) | 1UL << 61;
        if (key is not null) { var holder = New(8); At<ulong>(holder) = Text(key); At<ulong>(d + 0x10) = holder; }
        At<uint>(d + 0x40) = (uint)index;
        return d;
    }

    /// <summary>
    /// The registry: a tree with the catalog in a node below the root, and a flat list of the same
    /// definitions in another order, which the trainer must not use.
    /// </summary>
    public void SetCatalog(IReadOnlyList<ulong> entries)
    {
        Catalog = New(entries.Count * 8);
        for (var i = 0; i < entries.Count; i++) At<ulong>(Catalog + (ulong)i * 8) = entries[i];
        var flat = entries.Where(e => e != 0).Reverse().ToList();
        var array = New(flat.Count * 8);
        for (var i = 0; i < flat.Count; i++) At<ulong>(array + (ulong)i * 8) = flat[i];
        var registry = At<ulong>(At<ulong>(Dll + Layout.Core) + Layout.Registry);
        At<ulong>(registry + 0x28) = array; At<uint>(registry + 0x30) = (uint)flat.Count;

        ulong Node(int key, ulong items, int count, bool tagged = false)
        {
            var node = New(0x40) + 0x20;
            At<int>(node - 0x18) = key;
            At<ulong>(node - 0x10) = tagged ? items | (ulong)(count + 1) << 56 : items;
            if (!tagged) At<uint>(node - 8) = (uint)count;
            return node;
        }
        var root = Node(5, array, flat.Count);
        var (low, high) = (Node(-7, array, 1, true), Node(9, array, 1, true));
        At<ulong>(root) = low; At<ulong>(root + 0x10) = high;
        At<ulong>(low + 0x10) = Node(Layout.CatalogKey, Catalog, entries.Count);
        At<ulong>(registry + Layout.DefinitionTree) = root;
    }

    public void AddContainers()
    {
        Box = New(0x100);
        At<ulong>(Box) = Dll + Layout.ContainerType;
        At<ulong>(Player + Layout.Backpack) = Box;
        // The lists of consumables, throwables and weapons, each with its limit. The last one is missing.
        var main = New(0x60);
        At<ulong>(Box + 0x58) = main;
        for (var i = 0; i < 2; i++)
        {
            Limited[i] = New(0x70);
            At<int>(Limited[i] + 0x48) = 36 + i;
            At<ulong>(main + 0x40 + 8 * (ulong)i) = Limited[i];
        }
    }

    /// <summary>The lists of the backpack that have a limit.</summary>
    public static readonly ulong[] Limited = new ulong[2];
}

/// <summary>Fails on anything but reading.</summary>
internal sealed class ReadOnly(IMemory inner) : IMemory
{
    public bool Read(ulong address, Span<byte> buffer) => inner.Read(address, buffer);
    public bool Write(ulong address, ReadOnlySpan<byte> data) => throw new InvalidOperationException("The catalog is only read.");
    public bool WriteProtected(ulong address, ReadOnlySpan<byte> data) => throw new InvalidOperationException("The catalog is only read.");
    public ulong Allocate(ulong near, int size) => throw new InvalidOperationException("The catalog is only read.");
}

internal static class PackTests
{
    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("pack " + name, ok, detail);

        var folder = Path.Combine(Path.GetTempPath(), $"dl2-pack-{Environment.ProcessId}");
        Directory.CreateDirectory(folder);
        try
        {
            Languages(Check, folder);
            Reading(Check, new Language(Path.Combine(folder, "good.pak")));
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- Language ----

    private static byte[] Table(string[] keys, string[] values)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write("head"u8);
        void Field(string name, string[] strings)
        {
            w.Write(Encoding.ASCII.GetBytes(name)); w.Write(0); w.Write(strings.Length);
            foreach (var text in strings) { var b = Encoding.UTF8.GetBytes(text); w.Write((ushort)b.Length); w.Write(b); }
        }
        Field("m_keys", keys);
        w.Write(new byte[3]);
        Field("m_Values", values);
        return s.ToArray();
    }

    private static string Archive(string folder, string name, byte[] table)
    {
        var path = Path.Combine(folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var stream = zip.CreateEntry("texts/pc/pc_en_lang.binsloc").Open();
        stream.Write(table);
        return path;
    }

    private static void Languages(Action<string, bool, object?> check, string folder)
    {
        var table = Table(["Pipe_Name", "Alias", "Loop", "Blank", "Axe_n", "Knife_n", "ToolSkin_Paraglider_RedOne_n", "Medkit_n"],
            ["  Pipe  ", "&pipe_name&", "&Loop&", "   ", "Axe", "Knife", "Red wing", "M\u00e9dkit"]);
        var good = new Language(Archive(folder, "good.pak", table));
        check("names", good.Count == 7 && good.DisplayName("PIPE_NAME") == "Pipe" && good.DisplayName("Medkit_n") == "M\u00e9dkit", good.Count);
        check("alias followed, loop and blank empty", good.DisplayName("Alias") == "Pipe" && good.DisplayName("Loop") == "" && good.DisplayName("Blank") == "" && good.DisplayName("none") == "", null);
        check("name keys", Language.NameKeys("GRE_Key_2").SequenceEqual(["GRE_Key_2_n", "GRE_Key_n"])
            && Language.NameKeys("Parachute_Red_One").SequenceEqual(["Parachute_Red_One_n", "ToolSkin_Paraglider_Red_One_n", "ToolSkin_Paraglider_RedOne_n"])
            && Language.NameKeys("Parachute").SequenceEqual(["Parachute_n", "Tool_Paraglider"]), null);
        check("archive path", Language.ArchiveFor(@"C:\g\ph\work\bin\x64\gamedll.dll") == @"C:\g\ph\source\data_lang\dataen.pak"
            && Language.ArchiveFor(null) is null && Language.ArchiveFor(@"C:\x.dll") is null, null);
        var broken = Path.Combine(folder, "broken.pak");
        File.WriteAllText(broken, "not a zip");
        check("missing archive", new Language((string?)null).Count == 0 && new Language(Path.Combine(folder, "no.pak")).Count == 0, null);
        check("corrupt archive", new Language(broken).Count == 0, null);
        check("cut table", new Language(Archive(folder, "cut.pak", table[..^4])).Count == 0, null);
        var huge = (byte[])table.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(huge, 14);
        check("impossible count", new Language(Archive(folder, "huge.pak", huge)).Count == 0, null);
        check("no keys", new Language(Archive(folder, "nokeys.pak", new byte[200])).Count == 0, null);
    }

    // ---- Catalog ----

    private static void Reading(Action<string, bool, object?> check, Language language)
    {
        var game = new FakeGame();
        var pack = new Pack(new Game(new ReadOnly(game.Memory), game.Dll), language);
        pack.Refresh();
        check("no catalog yet", pack.Catalog.Count == 0, pack.Catalog.Count);
        game.AddContainers();

        // The blueprint levels, a hole, then items.
        var levels = game.Levels.Values.ToList();
        var first = levels.Count + 1;
        ulong[] added = [game.Definition("Pipe", first, "&Alias&"), game.Definition("Axe", first + 1), game.Definition("Medkit", first + 2), game.Definition("Tip_mod", first + 3)];
        game.SetCatalog([.. levels, 0, .. added]);
        PackDefinition Entry(string code) => pack.Catalog.Single(d => d.Code == code);

        check("catalog from the tree, in position order", pack.Refresh() && pack.Catalog.Select(d => d.Address).SequenceEqual([.. levels, .. added])
            && pack.Catalog.All(d => FakeGame.At<ulong>(game.Catalog + 8 * (ulong)d.Index) == d.Address), pack.Catalog.Count);
        check("game blueprints still read", new Game(game.Memory, game.Dll).Blueprints().Count == levels.Count, null);
        check("titles", Entry("Pipe").Title == "Pipe" && Entry("Axe").Title == "Axe" && Entry("Medkit").Title == "M\u00e9dkit" && Entry("Tip_mod").Title == "Tip_mod", null);
        var before = pack.Catalog;
        check("unchanged catalog is kept", pack.Refresh() && ReferenceEquals(pack.Catalog, before), null);
        game.SetCatalog([.. levels, 0, added[1]]);
        check("new catalog is read", pack.Refresh() && pack.Catalog.Count == levels.Count + 1 && Entry("Axe").Index == first, pack.Catalog.Count);
        FakeGame.At<ulong>(game.Box) = 0;
        check("wrong container type", !pack.Refresh(), null);

        using var trainer = new Trainer();
        check("no catalog without game", trainer.Pack is null, null);
        trainer.Connect(game.Memory, game.Dll, game.Engine);
        check("trainer has a catalog", trainer.Pack?.Refresh() == false && trainer.Pack.Catalog.Count == levels.Count + 1, null);
        trainer.Dispose();
        check("catalog gone after closing", trainer.Pack is null, null);
    }
}
