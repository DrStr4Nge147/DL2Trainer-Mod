namespace DL2Trainer.Core;

/// <summary>Addresses for Dying Light 2 version 1.31.0. All are relative to the game DLL unless noted.</summary>
public static class Layout
{
    public const string GameDll = "gamedll_ph_x64_rwdi.dll", EngineDll = "engine_x64_rwdi.dll", ProcessName = "DyingLightGame_x64_rwdi";
    public const string Version = "1.31.0";
    /// <summary>Build stamps in the file headers. A different game version has different ones.</summary>
    public const uint GameStamp = 0x6B11DDB1, EngineStamp = 0x6B120EBB;

    public const ulong Variables = 0x3741738, Player = 0x36C2F70, Core = 0x37ABE30, Agents = 0x36BF438, DayCycle = 0x37289C0, MapIcons = 0x363F3B0;
    public const ulong FloatType = 0x279E1E8, BoolType = 0x27FD378;
    public const ulong ContainerType = 0x2812DE8, MoneyType = 0x2812CA0, ItemType = 0x29D76B0, BlueprintType = 0x274DFC8;
    public const ulong DayCycleType = 0x28E1F90, AgentsType = 0x27FD4B8, WaypointType = 0x27849B8;
    public const ulong EntityImport = 0x248AD80, RayImport = 0x2486B78, MovePlayer = 0xFF1510, GiveItem = 0xF92950;
    // Functions that build an item description and add it, and the lookup by name that most item classes share.
    public const ulong DescriptorInit = 0x18F1A50, DescriptorFill = 0x197A850, DescriptorValid = 0x1998C80, SetCount = 0x19FF7B0,
        DescriptorFree = 0x1902690, IsLoadedAmmo = 0xA01780, NamedLookup = 0x9F5AE0,
        UsesTemporaryItems = 0xFC03E0;
    public const ulong ClockImport = 0x24820D0, EngineClockImport = 0x1A13108; // the second is relative to the engine DLL
    // Offsets inside the player, the core object and the definition registry.
    public const ulong Backpack = 0x470, Registry = 0xF88, DefinitionTree = 0x38;
    // What the player owns: the player object, the groups of lists in it, and the classes of those lists.
    public const ulong Owner = 0x3743430, OwnedStorage = 0x478, ImageSize = 0x3BCF000;
    public const ulong MainListsType = 0x2812F20, PlainListType = 0x28089C8, AmmoListType = 0x2813450, LooseListType = 0x2813568,
        ItemsListType = 0x2813338, SpecialListType = 0x2813080, TokenListType = 0x2813798;
    // An item's description of itself, and the functions a definition answers with. A definition that has
    // another function in the same place keeps the value somewhere else.
    public const ulong DescriptionType = 0x27368F8, StackLimit = 0x9F3B40, QualitySource = 0x9EC190, FixedQuality = 0x9E2620,
        ItemLevel = 0x9EE900, BaseDurability = 0x9F9A90;
    // Removing: the player's inventory and its class, the functions a removal goes through, and what the player object says about it.
    public const ulong Inventory = 0x468, InventoryType = 0x24AA6C0, RemoveOwned = 0xDFB4C0, RemoveFromGroup = 0xDFB6E0, RemoveFromMain = 0xDFB760,
        RemoveFromList = 0xDFB550, RemovalHeard = 0xFBF720, MenuHandler = 0x181C470, HearsRemovals = 0x3498, KeepsItems = 0x382C;
    /// <summary>Offsets in the player of the slots for weapons, throwables and consumables.</summary>
    public static readonly ulong[] SlotSets = [0x35E8, 0x36D0, 0x3728];
    /// <summary>Offsets in the player of the pointers to the items in the player's hands.</summary>
    public static readonly ulong[] HeldItems = [0x2888, 0x28B0, 0x28D8, 0x2900, 0x2928, 0x2950];
    /// <summary>
    /// The matrix from the world to the screen, relative to the engine DLL. Its rows are right, up, depth and
    /// forward, each with its distance from the origin.
    /// </summary>
    public const ulong View = 0x29C7D10;
    /// <summary>The list of the collectibles and blueprints the player has, and the path of the loaded map in the level.</summary>
    public const ulong Collectibles = 0x48, CollectiblesType = 0x2808AE0, MapPath = 0x88;
    /// <summary>The way from the core to the graph of the story, and in the graph the list of its steps, sorted by id.</summary>
    public const ulong StoryManager = 0x9A8, Campaign = 0x1E8, StoryGraph = 0x38, StoryGraphType = 0x2AF3D80, StorySteps = 0x18;
    /// <summary>Offset in a step of its state, and of its id.</summary>
    public const int StepState = 0x22, StepId = 0x08;
    /// <summary>Key of the tree node that holds the item catalog.</summary>
    public const int CatalogKey = -2;
    /// <summary>Offset in the day cycle of the time, where 0 to 1 is one day.</summary>
    public const ulong DayTime = 0x64;
    /// <summary>Offsets in the day cycle of the seconds one day takes. Which one counts depends on the session and the time of day.</summary>
    public static readonly ulong[] DayLengths = [0x80, 0x84, 0x88];
}

public enum VarKind { Float, Bool }

/// <summary>Reads the running game: player variables, inventory, position, waypoint, clock and agents.</summary>
/// <param name="engine">Address of the engine DLL, which is only needed for the view.</param>
public sealed class Game(IMemory memory, ulong dll, ulong engine = 0)
{
    public IMemory Memory { get; } = memory;
    public ulong Dll { get; } = dll;

    /// <summary>Follows a pointer in the game DLL and checks the type of what it finds.</summary>
    private bool Is(ulong thing, ulong type) => thing != 0 && Memory.U64(thing) == Dll + type;

    /// <summary>
    /// True if the object is of the named class, going by the type information the compiler puts in front of
    /// the class's function table.
    /// </summary>
    internal bool IsClass(ulong thing, string name)
    {
        var table = Memory.U64(thing);
        if (table <= Dll || table >= Dll + Layout.ImageSize) return false;
        var info = Memory.U64(table - 8);
        if (info <= Dll || info >= Dll + Layout.ImageSize) return false;
        // Version 1, and the object starts here rather than being part of a larger one.
        if (Memory.U32(info) != 1 || Memory.U32(info + 4) != 0 || Memory.U32(info + 12) is not { } type || type >= Layout.ImageSize) return false;
        return Memory.Text(Dll + type + 16, 64) == $".?AV{name}@@";
    }

    /// <summary>Address of a player variable's live value, or 0 if it is not there.</summary>
    public ulong Variable(uint offset, VarKind kind)
    {
        var vars = Memory.U64(Dll + Layout.Variables);
        return vars != 0 && Is(vars + offset, kind == VarKind.Float ? Layout.FloatType : Layout.BoolType) ? vars + offset + 8 : 0;
    }

    /// <summary>True once a save is loaded.</summary>
    public bool Ready => Variable(0x3348, VarKind.Bool) != 0 && Memory.U64(Dll + Layout.Player) != 0;

    /// <summary>Address of the day cycle, or 0.</summary>
    public ulong DayCycle()
    {
        var cycle = Memory.U64(Dll + Layout.DayCycle);
        return Is(cycle, Layout.DayCycleType) ? cycle : 0;
    }

    /// <summary>Address of the clock, where 0 to 1 is one day, or 0.</summary>
    public ulong Clock() => DayCycle() is var cycle and not 0 ? cycle + Layout.DayTime : 0;

    /// <summary>Address of the player's 3x4 world matrix, or 0.</summary>
    public ulong PlayerMatrix()
    {
        var player = Memory.U64(Dll + Layout.Player);
        var entity = player != 0 ? Memory.U64(player + 8) : 0;
        var node = entity != 0 ? Memory.U64(entity + 0x148) : 0;
        var scene = node != 0 ? Memory.U64(node + 0x20) : 0;
        var list = scene != 0 ? Memory.U64(scene + 0x58) : 0;
        return list != 0 && Memory.U32(node + 0x28) is { } index ? list + (index & 0xFFF) * 0x30 : 0;
    }

    /// <summary>Address and number of the entries of the list of story steps, each an id and a pointer, or 0.</summary>
    public (ulong Items, int Count) StorySteps()
    {
        ulong Next(ulong from, ulong offset) => from != 0 ? Memory.U64(from + offset) & MemoryExtensions.PointerMask : 0;
        var graph = Next(Next(Next(Memory.U64(Dll + Layout.Core), Layout.StoryManager), Layout.Campaign), Layout.StoryGraph);
        if (!Is(graph, Layout.StoryGraphType)) return (0, 0);
        var count = Memory.U32(graph + Layout.StorySteps + 8) ?? 0;
        return count is > 0 and <= 200000 ? (Next(graph, Layout.StorySteps), (int)count) : (0, 0);
    }

    private ulong Level()
    {
        var core = Memory.U64(Dll + Layout.Core);
        var session = core != 0 ? Memory.U64(core + 0x140) : 0;
        return session != 0 ? Memory.U64(session + 0x1440) : 0;
    }

    /// <summary>The game's name for the loaded map, such as "city", or null.</summary>
    public string? Map()
    {
        var level = Level();
        var path = level != 0 ? Memory.Text(Memory.U64(level + Layout.MapPath) & MemoryExtensions.PointerMask, 128) : null;
        return path?.Split('/') is [.., var folder, _] ? folder : null;
    }

    /// <summary>
    /// The direction to the right of the view on the ground, with length 1. Null when the view is not the player's,
    /// as in a cutscene, or cannot be read.
    /// </summary>
    public (float X, float Z)? ViewRight((float X, float Y, float Z) player)
    {
        if (engine == 0 || Memory.Bytes(engine + Layout.View, 64) is not { } raw) return null;
        float At(int row, int column) => BitConverter.ToSingle(raw, row * 16 + column * 4);
        // Each row measures how far a point is to that side of the view, times a zoom.
        bool Near(int row)
        {
            var length = MathF.Sqrt(At(row, 0) * At(row, 0) + At(row, 1) * At(row, 1) + At(row, 2) * At(row, 2));
            var side = At(row, 0) * player.X + At(row, 1) * player.Y + At(row, 2) * player.Z + At(row, 3);
            return length is > 0.1f and < 100 && Math.Abs(side / length) < 5;
        }
        if (!Near(0) || !Near(1) || !Near(3)) return null;
        var flat = MathF.Sqrt(At(0, 0) * At(0, 0) + At(0, 2) * At(0, 2));
        return flat > 0.01f ? (At(0, 0) / flat, At(0, 2) / flat) : null;
    }

    /// <summary>
    /// The names of the collectibles the player has that start with some text, or null if they cannot be read.
    /// The game keeps only their catalog indexes.
    /// </summary>
    public IReadOnlySet<string>? Collected(string prefix)
    {
        var box = Container();
        var list = box != 0 ? Memory.U64(box + Layout.Collectibles) : 0;
        if (!Is(list, Layout.CollectiblesType)) return null;
        var (entries, count) = Memory.List(list + 0x38, 20000);
        var (items, size) = ItemCatalog(60000);
        if (size == 0) return null;
        var found = new HashSet<string>();
        // An empty list has no memory of its own.
        if (count == 0) return Memory.U32(list + 0x40) is 0 ? found : null;
        if (Memory.Bytes(entries, count * 8) is not { } raw || Memory.Bytes(items, size * 8) is not { } catalog) return null;
        for (var i = 0; i < count; i++)
        {
            var index = BitConverter.ToUInt32(raw, i * 8);
            if (index >= size) return null;
            var item = BitConverter.ToUInt64(catalog, (int)index * 8) & MemoryExtensions.PointerMask;
            var name = item != 0 ? Memory.Text(Memory.U64(item + 8) & MemoryExtensions.PointerMask, 64) : null;
            if (name is null) return null;
            if (name.StartsWith(prefix, StringComparison.Ordinal)) found.Add(name);
        }
        return found;
    }

    /// <summary>
    /// Map waypoint, or null if none is set. Its height is the player's own height from when it was placed.
    /// This is the level's own list, which the map draws. The copy in the player object is only for
    /// network play and the game does not always fill it in.
    /// </summary>
    public (float X, float Y, float Z)? Waypoint()
    {
        var level = Level();
        var waypoints = level != 0 ? Memory.U64(level + 0x23D0) : 0;
        if (waypoints == 0) return null;
        var (list, count) = Memory.List(waypoints, 64);
        for (var i = 0; i < count; i++)
        {
            var place = Memory.U64(list + (ulong)i * 8);
            if (!Is(place, Layout.WaypointType)) continue;
            if (Memory.F32(place + 0x98) is not { } x || Memory.F32(place + 0x9C) is not { } y || Memory.F32(place + 0xA0) is not { } z) continue;
            if (Math.Abs(x) <= 100000 && Math.Abs(y) <= 100000 && Math.Abs(z) <= 100000) return (x, y, z);
        }
        return null;
    }

    /// <summary>Address of the player's backpack, or 0 if it is not there.</summary>
    public ulong Container()
    {
        var player = Memory.U64(Dll + Layout.Player);
        var box = player != 0 ? Memory.U64(player + Layout.Backpack) : 0;
        return Is(box, Layout.ContainerType) ? box : 0;
    }

    /// <summary>
    /// The list of every item and blueprint definition, where a definition's position is its catalog
    /// index, or (0, 0). It is one node of a binary tree in the registry. The registry's own flat list
    /// holds the same definitions in another order and must not be used for this.
    /// </summary>
    public (ulong Items, int Count) ItemCatalog(int limit)
    {
        var core = Memory.U64(Dll + Layout.Core);
        var registry = core != 0 ? Memory.U64(core + Layout.Registry) : 0;
        if (registry == 0) return (0, 0);
        var nodes = new Stack<ulong>();
        nodes.Push(Memory.U64(registry + Layout.DefinitionTree) & MemoryExtensions.PointerMask);
        for (var visits = 0; nodes.Count > 0 && visits < 10000; visits++)
        {
            var node = nodes.Pop();
            if (node == 0) continue;
            if (Memory.U32(node - 0x18) is { } key && (int)key == Layout.CatalogKey) return Memory.List(node - 0x10, limit);
            nodes.Push(Memory.U64(node) & MemoryExtensions.PointerMask);
            nodes.Push(Memory.U64(node + 0x10) & MemoryExtensions.PointerMask);
        }
        return (0, 0);
    }

    /// <summary>Addresses of the money total and of every item count the player owns, by the game's item name.</summary>
    public Dictionary<string, ulong> Inventory(out ulong wallet)
    {
        var found = new Dictionary<string, ulong>();
        wallet = 0;
        var box = Container();
        if (box == 0) return found;
        var money = Memory.U64(box + 0x38);
        if (Is(money, Layout.MoneyType))
        {
            wallet = money;
            found["money"] = money + 0x38;
        }
        foreach (var slot in new ulong[] { 0x60, 0x78 })
        {
            var list = Memory.U64(box + slot);
            if (list == 0) continue;
            var (items, count) = Memory.List(list + 0x38, 2000);
            if (count == 0 || Memory.Bytes(items, count * 8) is not { } raw) continue;
            for (var i = 0; i < count; i++)
            {
                var item = BitConverter.ToUInt64(raw, i * 8) & MemoryExtensions.PointerMask;
                if (!Is(item, Layout.ItemType)) continue;
                var description = Memory.U64(item + 0x48);
                if (description == 0) continue;
                var name = Memory.Text(Memory.U64(description + 8) & MemoryExtensions.PointerMask, 64);
                if (!string.IsNullOrEmpty(name)) found.TryAdd(name, item + 0x10);
            }
        }
        return found;
    }

    /// <summary>Address of an agent's XP, or 0.</summary>
    public ulong AgentXp(int id, string name)
    {
        var manager = Memory.U64(Dll + Layout.Agents);
        if (!Is(manager, Layout.AgentsType)) return 0;
        var array = Memory.U64(manager + 0xA0) & MemoryExtensions.PointerMask;
        if (array == 0) return 0;
        var record = array + (ulong)id * 0x1298;
        return Memory.Text(Memory.U64(record + 0x1138) & MemoryExtensions.PointerMask, 64) == name ? record + 0x10F8 : 0;
    }

    /// <summary>Address of the description of a kind of map icon, or 0.</summary>
    public ulong MapIcon(string name)
    {
        var (icons, count) = Memory.List(Dll + Layout.MapIcons + 0x3288, 1000);
        // The names are in a hash table with 256 chains.
        if (count == 0 || Memory.Bytes(Dll + Layout.MapIcons + 0x32B8, 256 * 8) is not { } chains) return 0;
        for (var i = 0; i < 256; i++)
        {
            var link = BitConverter.ToUInt64(chains, i * 8);
            for (var n = 0; link != 0 && n < 50; n++, link = Memory.U64(link))
            {
                if (Memory.Text(Memory.U64(link - 0x18) & 0x1FFFFFFFFFFFFFFF, 64) != name) continue;
                var index = (Memory.U32(link - 0x10) ?? 0xFFFF) & 0xFFFF;
                return index < count ? icons + index * 0x1918 : 0;
            }
        }
        return 0;
    }

    /// <summary>Address of every blueprint level, by the game's name for it.</summary>
    public Dictionary<string, ulong> Blueprints()
    {
        var found = new Dictionary<string, ulong>();
        var core = Memory.U64(Dll + Layout.Core);
        var registry = core != 0 ? Memory.U64(core + 0xF88) : 0;
        if (registry == 0) return found;
        var (items, count) = Memory.List(registry + 0x28, 60000);
        if (count == 0 || Memory.Bytes(items, count * 8) is not { } raw) return found;
        for (var i = 0; i < count; i++)
        {
            var item = BitConverter.ToUInt64(raw, i * 8) & MemoryExtensions.PointerMask;
            if (Is(item, Layout.BlueprintType) && Memory.Text(Memory.U64(item + 8) & 0x1FFFFFFFFFFFFFFF, 120) is { Length: > 0 } name) found[name] = item;
        }
        return found;
    }
}
