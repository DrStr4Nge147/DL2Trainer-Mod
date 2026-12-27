using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>
/// A stand-in for the game inside the test process. It has the same memory layout, and the native
/// block really runs in it, reached through the same jumps as in the game.
/// </summary>
internal sealed unsafe partial class FakeGame
{
    public readonly GameProcess Memory = GameProcess.Open(Environment.ProcessId);
    public readonly ulong Dll = Alloc(0x3BCF000), Engine = Alloc(0x1A14000), Heap = Alloc(0x400000);
    private ulong next;
    public readonly ulong Player, Matrix, Wallet, Cash, Scrap, Waypoints, Clock, Agent, InhibitorIcon;
    public readonly Dictionary<string, ulong> Levels = [];
    private readonly ulong thunks, proxy, bought, session;

    // What the native code did, and how the world behaves.
    public static readonly List<ulong> Given = [];
    public static readonly HashSet<ulong> Owned = [];
    public static float? Ground;
    public static int Rays, Moves;
    private static ulong matrix, currentPlayer;

    [LibraryImport("kernel32")]
    private static partial ulong VirtualAlloc(ulong at, nuint size, uint type, uint protect);
    private static ulong Alloc(int size) => VirtualAlloc(0, (nuint)size, 0x3000, 0x40);

    public ulong New(int size) { var a = Heap + next; next += (ulong)(size + 15 & ~15); return a; }
    public static ref T At<T>(ulong a) where T : unmanaged => ref Unsafe.AsRef<T>((void*)a);
    public ulong Text(string s) { var a = New(s.Length + 1); Encoding.Latin1.GetBytes(s).CopyTo(new Span<byte>((void*)a, s.Length)); return a; }
    private static void Code(ulong at, string hex) => PatchSet.Hex(hex).CopyTo(new Span<byte>((void*)at, 4096));
    private static void Stub(ulong at, void* target) { Code(at, "48 B8"); At<ulong>(at + 2) = (ulong)target; Code(at + 10, "FF E0"); }

    public FakeGame()
    {
        foreach (var p in PatchSet.All.Values) p.Original.CopyTo(new Span<byte>((void*)(Dll + p.Offset), 32));

        // Player variables: type, live value, unmodified value.
        var vars = New(0x10000);
        At<ulong>(Dll + Layout.Variables) = vars;
        Vars = vars;

        // Player and position.
        Player = New(0x600);
        var (entity, node, scene) = (New(0x200), New(0x40), New(0x80));
        var list = New(0x100);
        At<ulong>(Player + 8) = entity; At<ulong>(entity + 0x148) = node; At<ulong>(node + 0x20) = scene; At<ulong>(scene + 0x58) = list;
        At<uint>(node + 0x28) = 0xABC000 | 2;
        Matrix = matrix = list + 2 * 0x30;
        At<ulong>(Player + 0x40) = 1;
        currentPlayer = Player;
        At<ulong>(Dll + Layout.Player) = Player;

        // Inventory: one short list and one long one.
        var box = New(0x100);
        At<ulong>(Player + 0x470) = box;
        At<ulong>(box) = Dll + Layout.ContainerType;
        Wallet = New(0x60);
        At<ulong>(box + 0x38) = Wallet; At<ulong>(Wallet) = Dll + Layout.MoneyType;
        Cash = Item("OldWorldMoney", 500); At<ulong>(Wallet + 0x40) = Cash; At<uint>(Wallet + 0x38) = 500;
        Scrap = Item("Craft_Scrap", 167);
        var (small, large) = (New(0x60), New(0x60));
        At<ulong>(box + 0x60) = small; At<ulong>(box + 0x78) = large;
        ulong[] a = [Scrap | 0x1234UL << 48, Cash], b = [Item("Token_HuntersToken", 7), Item("LockpickItem", 3)];
        var (pa, pb) = (New(64), New(64));
        a.CopyTo(new Span<ulong>((void*)pa, 2)); b.CopyTo(new Span<ulong>((void*)pb, 2));
        At<ulong>(small + 0x38) = pa | 3UL << 56;
        At<ulong>(large + 0x38) = pb; At<uint>(large + 0x40) = 2;

        // Session, waypoint and blueprints.
        var core = New(0x1000);
        At<ulong>(Dll + Layout.Core) = core;
        session = New(0x1500);
        var level = New(0x2400);
        At<ulong>(core + 0x140) = session; At<ulong>(session + 0x1440) = level;
        Waypoints = New(0x20); At<ulong>(level + 0x23D0) = Waypoints;
        string[] names = [.. Enumerable.Range(1, 8).Select(i => $"Craftplan_Knives_Upgrade{i}"), "Bp_Axe_Common", "Bp_Axe_Rare", "Bp_Axe_Artifact", "Bp_Single",
            .. Enumerable.Range(1, 8).SelectMany(i => new[] { $"Craftplan_Mod_Heat_Random_Upgrade{i}_SHAFT", $"Craftplan_Mod_Heat_Random_Upgrade{i}_TIP" })];
        var registry = New(0x40); var array = New(names.Length * 8);
        At<ulong>(core + 0xF88) = registry; At<ulong>(registry + 0x28) = array; At<uint>(registry + 0x30) = (uint)names.Length;
        for (var i = 0; i < names.Length; i++)
        {
            var blueprint = New(0x50);
            At<ulong>(blueprint) = Dll + Layout.BlueprintType; At<ulong>(blueprint + 8) = Text(names[i]) | 1UL << 61; At<uint>(blueprint + 0x40) = (uint)(1000 + i);
            At<ulong>(array + (ulong)i * 8) = blueprint; Levels[names[i]] = blueprint;
        }

        // Map icons: the inhibitor's is second, and its name is second in its chain.
        var icons = Dll + Layout.MapIcons; var descriptions = New(0x1918 * 2);
        At<ulong>(icons + 0x3288) = descriptions; At<uint>(icons + 0x3290) = 2;
        var (first, second) = (New(0x40) + 0x18, New(0x40) + 0x18);
        At<ulong>(icons + 0x32B8 + 77 * 8) = first; At<ulong>(first) = second;
        At<ulong>(first - 0x18) = Text(Inhibitors.Icon + "_Machine") | 1UL << 61; At<ulong>(second - 0x18) = Text(Inhibitors.Icon) | 1UL << 61;
        At<ulong>(second - 0x10) = 0xCCCC0001;
        InhibitorIcon = descriptions + 0x1918;
        new Span<byte>((void*)descriptions, 0x1918 * 2).Fill(0x55);
        for (var i = 0; i < Inhibitors.Variants; i++) At<byte>(InhibitorIcon + (ulong)(Inhibitors.Flags + i * Inhibitors.VariantSize)) = Inhibitors.Hidden;

        // Clock and agents.
        Clock = New(0x90); At<ulong>(Dll + Layout.DayCycle) = Clock; At<ulong>(Clock) = Dll + Layout.DayCycleType; At<float>(Clock + 0x64) = 0.5f;
        (At<float>(Clock + 0x80), At<float>(Clock + 0x84), At<float>(Clock + 0x88)) = (8640, 8200, 8200);
        var manager = New(0x100); var records = New(0x1298 * 4);
        At<ulong>(Dll + Layout.Agents) = manager; At<ulong>(manager) = Dll + Layout.AgentsType; At<ulong>(manager + 0xA0) = records;
        Agent = records + 0x10F8; At<ulong>(records + 0x1138) = Text("&Agent_Nightrunner&"); At<uint>(Agent) = 42;

        // Game functions the native code calls.
        Stub(Dll + Layout.MovePlayer, (delegate* unmanaged<ulong, ulong, uint, ulong, byte>)&OnMove);
        Stub(Dll + Layout.GiveItem, (delegate* unmanaged<ulong, ulong, byte>)&OnGive);
        At<ulong>(Dll + Layout.EntityImport) = (ulong)(delegate* unmanaged<ulong, ulong, ulong>)&OnEntity;
        At<ulong>(Dll + Layout.RayImport) = (ulong)(delegate* unmanaged<ulong, uint, ulong, float*, float*, byte>)&OnRay;
        var purchases = New(0x40); At<ulong>(purchases + 0x30) = (ulong)(delegate* unmanaged<ulong, ulong, byte>)&OnOwned; At<ulong>(Player + 0x490) = purchases;
        var proxyType = New(0x2A0); At<ulong>(proxyType + 0x298) = (ulong)(delegate* unmanaged<ulong, ulong>)&OnId;
        proxy = New(0x40); At<ulong>(proxy) = proxyType;
        QueryPerformanceCounterAddress = (ulong)NativeLibrary.GetExport(NativeLibrary.Load("kernel32.dll"), "QueryPerformanceCounter");
        At<ulong>(Dll + Layout.ClockImport) = At<ulong>(Engine + Layout.EngineClockImport) = QueryPerformanceCounterAddress;
        AddItemFunctions();

        // The places the jumps are put in, with callers that set up registers and stack as the game does.
        thunks = New(0x400);
        var frame = Dll + Cave.Frame.Offset;
        byte[] site = [.. Cave.Frame.Original, .. Cave.Frame.Context];
        site.CopyTo(new Span<byte>((void*)frame, 64));
        Code(frame + (ulong)site.Length, "48 81 C4 90 00 00 00 5F 5D 5B C3"); // add rsp,90; pop rdi; pop rbp; pop rbx; ret
        // push rbx,rbp,rdi; sub rsp,90; movaps [rsp+40],xmm6; mov [rsp+80],rdi; mov [rsp+70],rbp; mov rbx,rcx; jmp site
        Code(thunks, "53 55 57 48 81 EC 90 00 00 00 0F 29 74 24 40 48 89 BC 24 80 00 00 00 48 89 6C 24 70 48 8B D9 48 B8");
        Jump(thunks + 33, frame);

        var shop = Dll + Cave.Upgrades[0].Offset;
        site = [.. Cave.Upgrades[0].Original, .. Cave.Upgrades[0].Context];
        site.CopyTo(new Span<byte>((void*)shop, 64));
        Code(shop + (ulong)site.Length, "48 8B C3 48 83 C4 28 41 5D 5D 5E 5B C3"); // mov rax,rbx; add rsp,28; pop r13,rbp,rsi,rbx; ret
        // push rbx,rsi,rbp,r13; sub rsp,28; mov r13,rcx; mov rsi,rdx; mov rbp,r8; jmp site
        Code(thunks + 0x80, "53 56 55 41 55 48 83 EC 28 4C 8B E9 48 8B F2 49 8B E8 48 B8");
        Jump(thunks + 0x80 + 20, shop);
        bought = New(0x200); At<ulong>(bought + 0x1B8) = New(0x10);

        for (var i = 1; i <= 2; i++)
        {
            var give = Dll + Cave.Upgrades[i].Offset;
            Cave.Upgrades[i].Original.CopyTo(new Span<byte>((void*)give, 8));
            Code(give + 5, i == 1 ? "48 8B 8E 40 01 00 00 48 83 C4 20 5E C3" : "48 8B 8E 10 02 00 00 48 83 C4 20 5E C3"); // mov rcx,[rsi+..]; add rsp,20; pop rsi; ret
            // push rsi; sub rsp,20; mov rsi,rcx; jmp site
            var t = thunks + 0x100 + (ulong)i * 0x40;
            Code(t, "56 48 83 EC 20 48 8B F1 48 B8");
            Jump(t + 10, give);
        }
        static void Jump(ulong operand, ulong target) { At<ulong>(operand) = target; Code(operand + 8, "FF E0"); }
    }

    public readonly ulong Vars, QueryPerformanceCounterAddress;

    public ulong Item(string name, uint count)
    {
        var (item, d) = (New(0x50), New(0x10));
        At<ulong>(item) = Dll + Layout.ItemType; At<uint>(item + 0x10) = count; At<ulong>(item + 0x48) = d; At<ulong>(d + 8) = Text(name) | 0x7000UL << 48;
        return item;
    }

    public void Variable(uint offset, VarKind kind, float value)
    {
        At<ulong>(Vars + offset) = Dll + (kind == VarKind.Float ? Layout.FloatType : Layout.BoolType);
        if (kind == VarKind.Float) At<float>(Vars + offset + 8) = At<float>(Vars + offset + 12) = value;
        else At<byte>(Vars + offset + 8) = At<byte>(Vars + offset + 9) = (byte)value;
    }

    public float Y { get => At<float>(Matrix + 0x1C); set => At<float>(Matrix + 0x1C) = value; }

    /// <summary>One frame of the game: the hooked code, then gravity.</summary>
    public void Frame()
    {
        var context = stackalloc uint[16];
        context[4] = 77;
        if (((delegate* unmanaged<uint*, uint>)thunks)(context) != 77) throw new Exception("The replaced instructions did not run.");
        if (Ground is { } g && Y >= g - 2) Y = Math.Max(g, Y - 0.4f);
        else Y -= 1.5f;
    }

    /// <summary>A shop purchase of one blueprint level. Returns what the replaced instruction loaded.</summary>
    public bool Buy(ulong level)
    {
        At<uint>(proxy + 8) = At<uint>(level + 0x40);
        Owned.Add(level);
        // rsi + 30h is the proxy.
        return ((delegate* unmanaged<ulong, ulong, ulong, ulong>)(thunks + 0x80))(Player, proxy - 0x30, bought) == At<ulong>(bought + 0x1B8);
    }

    public void Upgrade(int site, ulong level)
    {
        At<uint>(proxy + 8) = At<uint>(level + 0x40);
        ((delegate* unmanaged<ulong, ulong, ulong>)(thunks + 0x100 + (ulong)site * 0x40))(Player, proxy);
    }

    public long Time(bool engine)
    {
        long t;
        ((delegate* unmanaged<long*, int>)At<ulong>(engine ? Engine + Layout.EngineClockImport : Dll + Layout.ClockImport))(&t);
        return t;
    }

    [UnmanagedCallersOnly]
    private static byte OnMove(ulong player, ulong m, uint one, ulong entity)
    {
        if (player != currentPlayer || one != 1 || At<ulong>(entity) != 0xE17) return 0;
        new Span<byte>((void*)m, 48).CopyTo(new Span<byte>((void*)matrix, 48));
        Moves++;
        return 1;
    }

    [UnmanagedCallersOnly]
    private static ulong OnEntity(ulong at, ulong zero) { At<ulong>(at) = zero == 0 ? 0xE17u : 0; return at; }

    [UnmanagedCallersOnly]
    private static byte OnRay(ulong physics, uint kind, ulong zero, float* from, float* to)
    {
        Rays++;
        if (physics != currentPlayer + 0x20 || zero != 0 || kind != 1 && kind != 7) return 0;
        if (Ground is not { } g || g > from[1] || g < to[1]) return 0;
        to[1] = g;
        return 1;
    }

    // Weapon upgrades pass the proxy, later levels the level itself. Record the level in both cases.
    [UnmanagedCallersOnly]
    private static byte OnGive(ulong player, ulong level)
    {
        if (player != currentPlayer) return 0;
        Given.Add(level);
        Owned.Add(level);
        return 1;
    }

    [UnmanagedCallersOnly]
    private static byte OnOwned(ulong inventory, ulong id) => (byte)(inventory == currentPlayer + 0x490 && Owned.Contains(id - 0x40) ? 1 : 0);

    [UnmanagedCallersOnly]
    private static ulong OnId(ulong self) => self + 8;
}
