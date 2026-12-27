using System.Text.RegularExpressions;
using static DL2Trainer.Core.MemoryExtensions;

namespace DL2Trainer.Core;

/// <summary>The items the game knows, and which of them can be added. It only reads. Not thread-safe: use it from one thread.</summary>
public sealed class Pack(Game game, Language language)
{
    private const int CatalogLimit = 100000;

    private (ulong Items, int Count) catalogKey;
    private List<PackDefinition>? addable;

    private IMemory Memory => game.Memory;

    /// <summary>The catalog as of the last <see cref="Refresh"/>, in index order. Empty until the game has one.</summary>
    public IReadOnlyList<PackDefinition> Catalog { get; private set; } = [];

    /// <summary>The definition classes that can be added, by the address of their type in the game DLL.</summary>
    internal static IReadOnlyDictionary<ulong, string> AddableClasses { get; } = new Dictionary<ulong, string>
    {
        [0x2757B78] = "Melee", [0x2750C68] = "Firearm", [0x27591D0] = "Outfit part", [0x275D490] = "Throwable",
        [0x2760140] = "Liquid throwable", [0x2739888] = "Inventory item", [0x2741848] = "Powerup", [0x2756570] = "Medkit",
        [0x2740240] = "Ammo", [0x2761798] = "Token", [0x274B378] = "Craft part", [0x2752308] = "Flashlight",
        [0x275A830] = "Shield", [Layout.BlueprintType] = "Blueprint",
    };

    // Developer entries. "Test" counts only as a word of its own, so that "greatest" or "testimony" stay.
    private static readonly Regex Internal = new(@"^(?i:AI_)|(?i:playtest|_fists)|(?<![A-Za-z])(?i:test)(?![a-z])|Test(?![a-z])",
        RegexOptions.CultureInvariant);

    /// <summary>The entries of <see cref="Catalog"/> that can be added to the backpack.</summary>
    public IReadOnlyList<PackDefinition> Addable()
    {
        if (addable is not null) return addable;
        var found = new List<PackDefinition>();
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var named = new Dictionary<ulong, bool>();
        var data = new byte[0x1AC];
        foreach (var definition in Catalog)
        {
            // A name leads the game to the first entry that has it, so later ones cannot be added.
            if (!codes.Add(definition.Code) || definition.Index == 0 || Internal.IsMatch(definition.Code)) continue;
            var at = definition.Address & PointerMask;
            var whole = Memory.Read(at, data);
            var type = whole ? BitConverter.ToUInt64(data) : Memory.U64(at);
            if (!AddableClasses.ContainsKey(type - game.Dll)) continue;
            if (!named.TryGetValue(type, out var byName)) named[type] = byName = Memory.U64(type + 0x848) == game.Dll + Layout.NamedLookup;
            // Some modes of these classes cannot be found again by name, which would lose the item.
            if (byName && (!whole || (BitConverter.ToUInt16(data, 0x1AA) & 7) > 1)) continue;
            var category = whole ? BitConverter.ToUInt32(data, 0x84) : 0;
            found.Add(definition with { Type = PackTypeLabel.Of(AddableClasses[type - game.Dll], (int)(category << 12) >> 20, definition) });
        }
        return addable = PackVariant.Label(found);
    }

    /// <summary>Refuses a definition that is no longer in the catalog, or that cannot be added.</summary>
    internal void RequireAddable(PackDefinition definition)
    {
        CheckDefinition(definition);
        if (!Addable().Any(d => d.Index == definition.Index && d.Address == definition.Address)) throw new TrainerException("The game does not allow this item to be added.");
    }

    /// <summary>The kind of an entry of <see cref="Addable"/>.</summary>
    internal string ClassOf(PackDefinition definition) =>
        AddableClasses.GetValueOrDefault(Memory.U64(definition.Address & PointerMask) - game.Dll) ?? "Other";

    internal bool IsBlueprint(PackDefinition definition) => Memory.U64(definition.Address & PointerMask) == game.Dll + Layout.BlueprintType;

    /// <summary>Loads the catalog if it changed. Returns false while there is no backpack to add to.</summary>
    public bool Refresh()
    {
        RefreshCatalog();
        return game.Container() != 0;
    }

    private PackDefinition Definition(ulong address, int index)
    {
        var at = address & PointerMask;
        var code = Memory.Text(Memory.Require64(at + 8) & PointerMask, 512);
        if (string.IsNullOrEmpty(code)) throw new TrainerException("An item definition could not be identified.");
        var title = "";
        if (language.Count > 0)
        {
            // The definition points to a string object, which points to the key text. Many have none.
            var name = Memory.Require64(at + 0x10) & PointerMask;
            if (name != 0 && Memory.Text(Memory.U64(name) & PointerMask, 512) is { } key) title = language.DisplayName(key.Trim('&'));
            if (title.Length == 0) title = Language.NameKeys(code).Select(language.DisplayName).FirstOrDefault(t => t.Length > 0) ?? "";
        }
        return new PackDefinition(address, index, code, title.Length > 0 ? title : code);
    }

    private void RefreshCatalog()
    {
        var key = game.ItemCatalog(CatalogLimit);
        if (key.Items == 0 || key.Count == 0)
        {
            (Catalog, catalogKey, addable) = ([], default, null);
            return;
        }
        if (catalogKey == key) return;
        var data = Memory.Require(key.Items, key.Count * 8);
        var list = new List<PackDefinition>(key.Count);
        for (var index = 0; index < key.Count; index++)
        {
            var entry = BitConverter.ToUInt64(data, index * 8);
            if (entry == 0) continue;
            try { list.Add(Definition(entry, index)); }
            catch (TrainerException) { }
        }
        (Catalog, catalogKey, addable) = (list, key, null);
    }

    private void CheckDefinition(PackDefinition definition)
    {
        var (head, count) = game.ItemCatalog(CatalogLimit);
        if (head == 0 || definition.Address == 0 || definition.Index < 0 || definition.Index >= count
            || Memory.Require64(head + 8 * (ulong)definition.Index) != definition.Address)
        {
            throw new TrainerException("The item catalog changed. Search for the item again.");
        }
    }
}
