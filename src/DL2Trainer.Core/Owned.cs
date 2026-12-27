using static DL2Trainer.Core.MemoryExtensions;

namespace DL2Trainer.Core;

/// <summary>
/// The items in the backpack and the storage, the two values of them that can be changed, and which can be deleted. Items are
/// destroyed and built again on every load and move, so nothing is kept between calls: each one starts at
/// the player. Not thread-safe: use it from one thread.
/// </summary>
public sealed class Owned(Game game, Pack pack)
{
    private const int ListLimit = 5000, ItemSize = 0x1C0, AssignedAt = 0x1B0;
    private const int CountAt = 0x10, DescriptionAt = 0x40, DefinitionAt = 0x48, SeedAt = 0x50, ModificationAt = 0x80, DurabilityAt = 0xF8, SerialAt = 0x1A8;
    private const string Refused = "The game did not accept the change.";
    private const string Unknown = "The inventory is not in the form this trainer knows.";

    private sealed record Slot(OwnedKind Kind, ulong Class, int Type, ulong Inner = 0);

    // Weapons, throwables and consumables sit in three lists of their own inside list 4.
    private static readonly Slot[] Slots =
    [
        new(OwnedKind.Weapon, Layout.PlainListType, 4, 0x50), new(OwnedKind.Throwable, Layout.PlainListType, 4, 0x48),
        new(OwnedKind.Consumable, Layout.PlainListType, 4, 0x40), new(OwnedKind.Ammo, Layout.AmmoListType, 1),
        new(OwnedKind.Material, Layout.ItemsListType, 5), new(OwnedKind.Gear, Layout.SpecialListType, 6),
        new(OwnedKind.Token, Layout.TokenListType, 8), new(OwnedKind.Quest, Layout.LooseListType, 3),
    ];

    private IMemory Memory => game.Memory;

    /// <summary>What all copies of an item share.</summary>
    private sealed record SlotItems(HashSet<ulong> Assigned, HashSet<ulong> InUse);
    private sealed record Shared(string Code, int? Limit, int? Level, int? FixedQuality, bool SeedQuality, float? BaseDurability, bool NoBonus, bool? CanDrop);

    // ---- Reading ----

    /// <summary>Everything in one place, in the order of <see cref="OwnedKind"/> and then the game's own.</summary>
    public IReadOnlyList<OwnedItem> Read(OwnedPlace place)
    {
        var player = Player();
        var group = Group(player, place);
        var names = Names();
        var bonuses = Bonuses();
        var slots = InSlots(player);
        var definitions = new Dictionary<ulong, Shared>();
        var found = new List<OwnedItem>();
        foreach (var slot in Slots)
        {
            foreach (var address in Items(List(group, slot)))
            {
                var item = Item(place, slot.Kind, address, definitions, bonuses, slots);
                found.Add(names.TryGetValue(item.Definition, out var name) ? item with { Title = name.Title, Variant = name.Variant } : item);
            }
        }
        return found;
    }

    /// <summary>Everything in both places.</summary>
    internal IReadOnlyList<OwnedItem> Everything() => [.. Read(OwnedPlace.Backpack), .. Read(OwnedPlace.Storage)];

    private ulong Player()
    {
        var player = Memory.Require64(game.Dll + Layout.Owner);
        if (player == 0) throw new TrainerException("Load your save first.");
        if (!game.IsClass(player, "PlayerDI_PH")) throw new TrainerException(Unknown);
        return player;
    }

    private ulong Group(ulong player, OwnedPlace place) =>
        Object(player + (place == OwnedPlace.Backpack ? Layout.Backpack : Layout.OwnedStorage), Layout.ContainerType)
            ?? throw new TrainerException("Load your save first.");

    /// <summary>
    /// The items in the player's slots, or null if they cannot be read. The game keeps every place of its item grid in
    /// the same three tables. Only the first few of each are quick slots; those, the active one and what the player holds are in use.
    /// </summary>
    private SlotItems? InSlots(ulong player)
    {
        var slots = new SlotItems([], []);
        foreach (var set in Layout.SlotSets)
        {
            if (Memory.Bytes(player + set, 0x50) is not { } head) return null;
            var quick = BitConverter.ToInt32(head, 0x0C);
            var active = BitConverter.ToInt32(head, 0x48);
            var count = head[0x17] != 0 ? head[0x17] - 1 : BitConverter.ToInt32(head, 0x18);
            if (count is < 0 or > 500 || quick is < 1 or > 500) return null;
            if (count == 0) continue;
            if (Memory.Bytes(BitConverter.ToUInt64(head, 0x10) & PointerMask, count * 0x20) is not { } raw) return null;
            for (var i = 0; i < count; i++)
            {
                foreach (var column in new[] { 0x08, 0x10 })
                {
                    var item = BitConverter.ToUInt64(raw, i * 0x20 + column) & PointerMask;
                    slots.Assigned.Add(item);
                    if (i < quick || i == active) slots.InUse.Add(item);
                }
            }
        }
        foreach (var held in Layout.HeldItems)
        {
            // The game's own reference comes first and is empty once the item is gone.
            if (Memory.Bytes(player + held - 8, 16) is not { } pair) return null;
            if (BitConverter.ToUInt64(pair) != 0) slots.InUse.Add(BitConverter.ToUInt64(pair, 8) & PointerMask);
        }
        return slots;
    }

    /// <summary>Follows a pointer to an object of a known class. Null if the pointer is empty.</summary>
    private ulong? Object(ulong pointer, ulong type)
    {
        var at = Memory.Require64(pointer);
        if (at == 0) return null;
        return Memory.Require64(at) == game.Dll + type ? at : throw new TrainerException(Unknown);
    }

    /// <summary>Address of the list of a kind of item, or 0 if the game has none.</summary>
    private ulong List(ulong group, Slot slot)
    {
        var from = group + 0x38 + 8 * (ulong)slot.Type;
        if (slot.Inner != 0)
        {
            if (Object(from, Layout.MainListsType) is not { } main) return 0;
            from = main + slot.Inner;
        }
        return Object(from, slot.Class) ?? 0;
    }

    private ulong[] Items(ulong list)
    {
        if (list == 0) return [];
        // The top byte says how long a short list is. A long one has its length after the pointer.
        var head = Memory.Require(list + 0x38, 12);
        var count = head[7] != 0 ? head[7] - 1 : BitConverter.ToInt32(head, 8);
        if (count == 0) return [];
        var items = BitConverter.ToUInt64(head) & PointerMask;
        if (count is < 0 or > ListLimit || items == 0) throw new TrainerException(Unknown);
        var raw = Memory.Require(items, count * 8);
        return [.. Enumerable.Range(0, count).Select(i => BitConverter.ToUInt64(raw, i * 8) & PointerMask)];
    }

    private OwnedItem Item(OwnedPlace place, OwnedKind kind, ulong address, Dictionary<ulong, Shared> definitions, Dictionary<int, float>? bonuses, SlotItems? slots)
    {
        var data = Memory.Require(address, ItemSize);
        if (BitConverter.ToUInt64(data) != game.Dll + Layout.ItemType || BitConverter.ToUInt64(data, DescriptionAt) != game.Dll + Layout.DescriptionType)
        {
            throw new TrainerException("The inventory changed while it was read. Try again.");
        }
        var definition = BitConverter.ToUInt64(data, DefinitionAt) & PointerMask;
        if (!definitions.TryGetValue(definition, out var shared)) definitions[definition] = shared = Define(definition);
        var seed = BitConverter.ToUInt32(data, SeedAt);
        var durability = BitConverter.ToSingle(data, DurabilityAt);
        var quality = shared.SeedQuality ? (int)(seed >> 10 & 7) : shared.FixedQuality;
        if (quality is < 0 or > 6) quality = null;
        var wears = durability != -1;
        // The item says itself whether it is in one of the tables. If the two disagree, neither can be trusted.
        bool? inSlot = slots is null || slots.Assigned.Contains(address) != ((data[AssignedAt] & 4) != 0) ? null : slots.InUse.Contains(address);
        return new OwnedItem(place, kind, address, definition, BitConverter.ToUInt64(data, SerialAt), seed, shared.Code)
        {
            Count = BitConverter.ToInt32(data, CountAt), Limit = shared.Limit, Quality = quality, Level = shared.Level, Wears = wears, CanDrop = shared.CanDrop, InSlot = inSlot, InGrid = (data[AssignedAt] & 4) != 0,
            Durability = wears && durability is >= 0 and <= 1_000_000 ? durability : null,
            MaxDurability = wears && kind == OwnedKind.Weapon ? Maximum(shared, quality, BitConverter.ToUInt64(data, ModificationAt) & PointerMask, bonuses) : null,
        };
    }

    private Shared Define(ulong at)
    {
        var table = Memory.Require64(at);
        var code = Memory.Text(Memory.Require64(at + 8) & PointerMask, 512);
        if (string.IsNullOrEmpty(code)) throw new TrainerException("An item could not be identified.");
        // Classes can answer in a way of their own. Then the value is not where it is for the others.
        bool Answers(ulong slot, ulong function) => Memory.U64(table + slot) == game.Dll + function;

        int? limit = Answers(0x818, Layout.StackLimit) && Memory.U32(at + 0x194) is { } stack ? (int)stack : null;
        int? level = Answers(0x1240, Layout.ItemLevel) ? Memory.U8(at + 0x80) : null;
        var (bySeed, quality) = (false, (int?)null);
        if (Answers(0x278, Layout.QualitySource) && Memory.U32(at + 0x84) is { } flags)
        {
            // Two signed numbers of 4 bits: where the quality comes from, and the quality itself.
            var source = (int)(flags << 4) >> 28;
            bySeed = source is not (-1 or 3);
            if (!bySeed && Answers(0x268, Layout.FixedQuality)) quality = (int)(flags << 8) >> 28;
        }
        var durability = Answers(0xEC0, Layout.BaseDurability) ? Memory.F32(at + 0x2AC) : null;
        var plain = durability is null ? null : Memory.U8(at + 0x3B2);
        return new Shared(code, limit, level, quality, bySeed, plain is null ? null : durability, plain is > 0, CanDrop(at));
    }

    /// <summary>The part of the menu's rule for dropping that depends on the kind of item.</summary>
    private bool? CanDrop(ulong definition)
    {
        if (Memory.U32(definition + 0x84) is not { } flags || Memory.U8(definition + 0x1AC) is not { } rule) return null;
        if ((rule & 0x80) != 0 || (rule & 0x0C) == 0) return false;
        var type = flags >> 8 & 0xFFF;
        if (type == 0x7D) return Memory.U8(definition + 0x1D8) is { } kept ? kept == 0 : null;
        return type != 0x0A;
    }

    /// <summary>The game works the maximum out each time instead of keeping it. Null if any part is missing.</summary>
    private float? Maximum(Shared shared, int? quality, ulong modification, Dictionary<int, float>? bonuses)
    {
        if (shared.BaseDurability is not { } value || !(value > 0)) return null;
        if (!shared.NoBonus)
        {
            if (quality is not { } q || bonuses is null || !bonuses.TryGetValue(q, out var bonus)) return null;
            value += bonus;
        }
        value = MathF.Floor(value);
        if (modification != 0)
        {
            if (!game.IsClass(modification, "ItemDescWeaponModification")
                || Memory.F32(modification + 0x478) is not { } times || Memory.F32(modification + 0x47C) is not { } plus) return null;
            value = value * times + plus;
        }
        return float.IsFinite(value) && value > 0 ? value : null;
    }

    /// <summary>The durability each quality adds, from a small tree in the item manager. Null if it cannot be read whole.</summary>
    private Dictionary<int, float>? Bonuses()
    {
        var core = Memory.U64(game.Dll + Layout.Core);
        var manager = core != 0 ? Memory.U64(core + Layout.Registry) : 0;
        if (manager == 0 || Memory.U32(manager + 0x248) is not (> 0 and <= 64 and var count)) return null;
        var found = new Dictionary<int, float>();
        var nodes = new Stack<ulong>();
        nodes.Push(manager + 0x240);
        while (nodes.Count > 0)
        {
            if (Memory.Bytes(nodes.Pop(), 8) is not { } link) return null;
            var node = BitConverter.ToUInt64(link) & PointerMask;
            if (node == 0) continue;
            if (Memory.U32(node - 8) is not { } quality || Memory.F32(node - 4) is not { } bonus || !float.IsFinite(bonus)) return null;
            if (!found.TryAdd((int)quality, bonus) || found.Count > count) return null;
            nodes.Push(node);
            nodes.Push(node + 0x10);
        }
        return found.Count == count ? found : null;
    }

    /// <summary>Names by definition. Without them, items show their IDs.</summary>
    private Dictionary<ulong, PackDefinition> Names()
    {
        var names = new Dictionary<ulong, PackDefinition>();
        try
        {
            pack.Refresh();
            // The entries that can be added come first, because only they know their variant.
            foreach (var d in pack.Addable().Concat(pack.Catalog)) names.TryAdd(d.Address & PointerMask, d);
        }
        catch (TrainerException) { }
        return names;
    }

    // ---- Changing ----

    /// <summary>Changes the size of a stack.</summary>
    internal void SetQuantity(OwnedItem item, int quantity) => Change(item, OwnedValue.Quantity, quantity, CountAt, BitConverter.GetBytes(quantity));

    /// <summary>Changes the durability of a weapon that still works.</summary>
    internal void SetDurability(OwnedItem item, int durability) => Change(item, OwnedValue.Durability, durability, DurabilityAt, BitConverter.GetBytes((float)durability));

    /// <summary>The item as it is now, and the list it is in. Refuses if it is no longer there.</summary>
    private (OwnedItem Now, ulong List) Find(OwnedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var player = Player();
        var list = List(Group(player, item.Place), Slots.Single(s => s.Kind == item.Kind));
        if (!Items(list).Contains(item.Address)) throw new TrainerException("This item was moved, used up or loaded again. Choose it again.");
        var now = Item(item.Place, item.Kind, item.Address, [], Bonuses(), InSlots(player));
        if (!now.IsSame(item)) throw new TrainerException("Another item is in its place now. Choose it again.");
        return (now, list);
    }

    /// <summary>What the game needs to delete a stack. Refuses unless the item is as it was read and everything about it is known to be safe.</summary>
    internal RemovalTarget Target(OwnedItem item)
    {
        var (now, list) = Find(item);
        if (!now.CanDelete) throw new TrainerException(now.KeepReason);
        if (now.Count != item.Count) throw new TrainerException("The game changed this item in the meantime. Check it and try again.");
        var player = Player();
        var inventory = player + Layout.Inventory;
        var type = Memory.Require64(inventory);
        if (type != game.Dll + Layout.InventoryType || Memory.Require64(type + 0x80) != game.Dll + Layout.RemoveOwned) throw new TrainerException(Unknown);
        // The game clears an item from the player's slots only while the player listens.
        if (Memory.Require(inventory + Layout.HearsRemovals, 1)[0] == 0 || (Memory.Require(player + Layout.KeepsItems, 1)[0] & 0x40) != 0)
            throw new TrainerException("The game does not let you drop items right now.");
        // While the game replaces the player's equipment for a while, it has rules of its own.
        foreach (var set in Layout.SlotSets)
            if ((int)BitConverter.ToUInt32(Memory.Require(player + set + 0x50, 4)) != -1) throw new TrainerException("The game does not let you drop items right now.");
        return new RemovalTarget(item.Place, player, Group(player, item.Place), list, now.Address, now.Definition, now.Serial, now.Count, now.Seed);
    }

    private void Change(OwnedItem item, OwnedValue what, int value, int offset, byte[] data)
    {
        var (now, _) = Find(item);
        if (now.Editable != what) throw new TrainerException(now.Reason.Length > 0 ? now.Reason : $"The {what.ToString().ToLowerInvariant()} of this item cannot be changed.");
        if ((now.Count, now.Durability) != (item.Count, item.Durability)) throw new TrainerException("The game changed this item in the meantime. Check it and try again.");
        if (value < 1 || value > now.Highest) throw new TrainerException(now.Rule);

        // Once more right before writing, because working out the limits took a moment.
        var at = item.Address;
        var last = Memory.Require(at, ItemSize);
        var before = what == OwnedValue.Quantity ? BitConverter.GetBytes(now.Count) : BitConverter.GetBytes(now.Durability!.Value);
        if (BitConverter.ToUInt64(last) != game.Dll + Layout.ItemType || (BitConverter.ToUInt64(last, DefinitionAt) & PointerMask) != now.Definition
            || BitConverter.ToUInt64(last, SerialAt) != now.Serial || !last.AsSpan(offset, 4).SequenceEqual(before))
        {
            throw new TrainerException("The game changed this item in the meantime. Check it and try again.");
        }
        if (!Memory.Write(at + (ulong)offset, data)) throw new TrainerException(Refused);
        if (Memory.Bytes(at + (ulong)offset, 4) is not { } after) throw new TrainerException("The change could not be checked. Look at the item in the game.");
        if (!after.AsSpan().SequenceEqual(data)) throw new TrainerException(Refused);
    }
}
