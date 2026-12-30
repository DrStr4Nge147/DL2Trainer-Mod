using System.Runtime.InteropServices;

namespace DL2Trainer.Core;

/// <param name="Original">The code that is replaced, followed by <paramref name="Context"/> that must also match.</param>
/// <param name="Opcode">E9 for a jump, E8 for a call.</param>
/// <param name="Entry">Header field of the block that holds the offset of the routine to go to.</param>
public sealed record Hook(ulong Offset, byte[] Original, byte[] Context, byte Opcode, int Entry);

/// <summary>
/// The block of code from cave.asm, placed inside the game, and the jumps that lead to it.
/// The block is never freed: a game thread could be running in it at that moment.
/// </summary>
public sealed class Cave
{
    public const int Size = 0x1000;
    private const int PlayerPtr = 0x00, FnEntity = 0x08, FnMove = 0x10, FnRay = 0x18, RetFrame = 0x20, FnGive = 0x28, RetBought = 0x30,
        FreeSite = 0x38, Levels = 0x40, FnClock = 0x48, Speed = 0x50, LastReal = 0x60, LastShown = 0x68, Magic = 0x78,
        Matrix = 0x80, MoveFlag = 0x148, Ray = 0x160, EntryClock = 0x194,
        GiveState = 0x198, GiveLeft = 0x19C, GiveAdded = 0x1A0, GiveFailed = 0x1A4, GiveBlueprint = 0x1A8, GivePlace = 0x1AC, GiveDefinition = 0x1B0,
        FnDescInit = 0x1B8, FnDescFill = 0x1C0, FnDescValid = 0x1C8, FnSetCount = 0x1D0, FnDescFree = 0x1D8, FnLoadedAmmo = 0x1E0,
        FnMenu = 0x1E8, OwnerPtr = 0x1F0, RemovePlayer = 0x1F8, RemoveUntil = 0x228, RemoveType = 0x230, RemoveWhere = 0x238,
        RemoveRequest = 0x244, RemoveCancel = 0x248, RemoveDone = 0x24C, RemoveOutcome = 0x250, RemoveAmount = 0x254;

    public static readonly Hook Frame = new(0x130FD6A, PatchSet.Hex("8B 43 10 0F 28 74 24 40"),
        PatchSet.Hex("48 8B BC 24 80 00 00 00 48 8B 6C 24 70 F3 44 0F 11 43 2C"), 0xE9, 0x188);
    public static readonly Hook[] Upgrades =
    [
        new(0xF9D24D, PatchSet.Hex("48 8B 9D B8 01 00 00"), PatchSet.Hex("C7 43 08 06 00 00 00"), 0xE9, 0x18C),
        new(0x1A2A446, PatchSet.Hex("E8 05 85 56 FF"), PatchSet.Hex("48 8B 8E 40 01"), 0xE8, 0x190),
        new(0x1A2A60D, PatchSet.Hex("E8 3E 83 56 FF"), PatchSet.Hex("48 8B 8E 10 02"), 0xE8, 0x190),
    ];

    /// <summary>
    /// A jump of the game's own that leads to the inventory menu's message handler. The game removes items inside
    /// that handler, so a removal belongs there and not in <see cref="Frame"/>, which runs elsewhere.
    /// </summary>
    public static readonly Hook MenuMessage = new(0x5145A0, PatchSet.Hex("E9 CB 7E 30 01"), PatchSet.Hex("CC CC CC CC CC CC CC CC CC CC CC"), 0xE9, 0x258);

    /// <summary>The functions a removal goes through, each with the bytes it starts with.</summary>
    public static readonly (ulong Offset, byte[] Start)[] RemoveFunctions =
    [
        (Layout.MenuHandler, PatchSet.Hex("40 55 53 56 48 8B EC 48 83 EC 50 48 63 42 30 48")),
        (Layout.RemoveOwned, PatchSet.Hex("48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57")),
        (Layout.RemoveFromGroup, PatchSet.Hex("48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48")),
        (Layout.RemoveFromMain, PatchSet.Hex("48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48")),
        (Layout.RemoveFromList, PatchSet.Hex("48 89 54 24 10 56 57 41 56 48 83 EC 20 45 8B F1")),
        (Layout.RemovalHeard, PatchSet.Hex("4D 85 C0 0F 84 58 07 00 00 48 8B C4 41 54 41 55")),
    ];

    /// <summary>The functions adding an item calls, each with the bytes it starts with.</summary>
    public static readonly (ulong Offset, byte[] Start)[] GiveFunctions =
    [
        (Layout.DescriptorInit, PatchSet.Hex("48 89 5C 24 10 57 48 83 EC 20 48 B8")),
        (Layout.DescriptorFill, PatchSet.Hex("48 89 5C 24 08 48 89 74 24 10 57 48")),
        (Layout.DescriptorValid, PatchSet.Hex("48 83 EC 28 48 8B 41 30 48 83 C1 30")),
        (Layout.SetCount, PatchSet.Hex("48 89 5C 24 08 48 89 6C 24 10 48 89")),
        (Layout.DescriptorFree, PatchSet.Hex("40 53 48 83 EC 20 48 8B D9 E8 52 85")),
        (Layout.IsLoadedAmmo, PatchSet.Hex("83 C1 E9 83 F9 14 77 21 48 63 C1 48")),
        (Layout.UsesTemporaryItems, PatchSet.Hex("83 B9 D0 31 00 00 FF 75 15 83 B9 B8")),
        (Layout.GiveItem, PatchSet.Hex("48 89 5C 24 08 48 89 74 24 10 48 89")),
    ];

    private static readonly byte[] Code = Load();
    private readonly Game game;
    private readonly ulong engine, realClock;
    private readonly HashSet<Hook> active = [];
    private ulong at, levelList;
    private int levelRoom;
    private bool clockHooked;

    private IMemory Memory => game.Memory;

    /// <param name="engine">Base address of the engine DLL.</param>
    /// <param name="realClock">Address of the system's own clock function. System DLLs sit at the same address in every process.</param>
    public Cave(Game game, ulong engine, ulong? realClock = null)
    {
        (this.game, this.engine) = (game, engine);
        this.realClock = realClock ?? (ulong)NativeLibrary.GetExport(NativeLibrary.Load("kernel32.dll"), "QueryPerformanceCounter");
        // Jumps stay behind if a trainer is closed by force. Put the original code back.
        foreach (var hook in Upgrades.Append(Frame))
        {
            if (Memory.Bytes(game.Dll + hook.Offset, hook.Original.Length + hook.Context.Length) is not { } now) continue;
            if (now[0] == hook.Opcode && !now.Take(hook.Original.Length).SequenceEqual(hook.Original) && now.Skip(hook.Original.Length).SequenceEqual(hook.Context))
                Memory.WriteProtected(game.Dll + hook.Offset, hook.Original);
        }
        RestoreMenu();
        // A changed game speed also stays, at normal speed. Continue with the block that provides it.
        var clock = Memory.U64(engine + Layout.EngineClockImport);
        var old = clock - BitConverter.ToUInt32(Code, EntryClock);
        if (clock != this.realClock && clock != 0 && Memory.Bytes(old + Magic, 8) is { } mark && mark.AsSpan().SequenceEqual(Code.AsSpan(Magic, 8)))
        {
            at = old;
            clockHooked = true;
            Memory.Put(at + Speed, 1.0);
            // A request that was never carried out must not run later.
            Memory.Put(at + GiveState, 0u);
            Memory.Put(at + RemoveRequest, 0u);
        }
    }

    /// <summary>
    /// Puts the game's own jump to the menu handler back if a trainer left its jump behind. The original is a
    /// jump as well, so one that leads anywhere but to a block of ours belongs to someone else and stays.
    /// </summary>
    private void RestoreMenu()
    {
        var site = game.Dll + MenuMessage.Offset;
        if (Memory.Bytes(site, 16) is not { } now || now[0] != 0xE9 || now.Take(5).SequenceEqual(MenuMessage.Original)
            || !now.Skip(5).SequenceEqual(MenuMessage.Context)) return;
        var target = site + 5 + (ulong)(long)BitConverter.ToInt32(now, 1);
        // Windows places every block at a multiple of 64 KB. The last sign of the mark is the version.
        if (Memory.Bytes((target & ~0xFFFFUL) + Magic, 7) is { } mark && mark.AsSpan().SequenceEqual(Code.AsSpan(Magic, 7)))
            Memory.WriteProtected(site, MenuMessage.Original);
    }

    private static byte[] Load()
    {
        using var s = typeof(Cave).Assembly.GetManifestResourceStream("cave.bin")!;
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return b;
    }

    private void Place()
    {
        if (at != 0) return;
        var block = Memory.Allocate(game.Dll, Size);
        var ok = block != 0 && Memory.Write(block, Code);
        void Set(int field, ulong value) => ok = ok && value != 0 && Memory.Put(block + (ulong)field, value);
        Set(PlayerPtr, game.Dll + Layout.Player);
        Set(FnEntity, Memory.U64(game.Dll + Layout.EntityImport));
        Set(FnMove, game.Dll + Layout.MovePlayer);
        Set(FnRay, Memory.U64(game.Dll + Layout.RayImport));
        Set(RetFrame, game.Dll + Frame.Offset + (ulong)Frame.Original.Length);
        Set(FnGive, game.Dll + Layout.GiveItem);
        Set(RetBought, game.Dll + Upgrades[0].Offset + (ulong)Upgrades[0].Original.Length);
        Set(FreeSite, game.Dll + PatchSet.UpgradePay);
        Set(FnClock, realClock);
        Set(FnDescInit, game.Dll + Layout.DescriptorInit);
        Set(FnDescFill, game.Dll + Layout.DescriptorFill);
        Set(FnDescValid, game.Dll + Layout.DescriptorValid);
        Set(FnSetCount, game.Dll + Layout.SetCount);
        Set(FnDescFree, game.Dll + Layout.DescriptorFree);
        Set(FnLoadedAmmo, game.Dll + Layout.IsLoadedAmmo);
        Set(FnMenu, game.Dll + Layout.MenuHandler);
        Set(OwnerPtr, game.Dll + Layout.Owner);
        Set(RemoveType, game.Dll + Layout.ItemType);
        if (!ok) throw new TrainerException("Windows did not allow memory to be reserved in the game.");
        at = block;
    }

    private void On(params Hook[] hooks)
    {
        Place();
        foreach (var h in hooks.Where(h => !active.Contains(h)))
        {
            byte[] expected = [.. h.Original, .. h.Context];
            if (Memory.Bytes(game.Dll + h.Offset, expected.Length) is not { } now || !now.SequenceEqual(expected))
                throw new TrainerException("The game's code is different from what this cheat expects, so nothing was changed.");
        }
        foreach (var h in hooks.Where(h => !active.Contains(h)))
        {
            var target = at + BitConverter.ToUInt32(Code, h.Entry);
            var distance = (long)target - (long)(game.Dll + h.Offset + 5);
            var code = new byte[h.Original.Length];
            Array.Fill(code, (byte)0x90);
            code[0] = h.Opcode;
            BitConverter.GetBytes(checked((int)distance)).CopyTo(code, 1);
            if (!Memory.WriteProtected(game.Dll + h.Offset, code))
            {
                Off(hooks);
                throw new TrainerException("Windows did not allow the game to be changed.");
            }
            active.Add(h);
        }
    }

    private void Off(params Hook[] hooks)
    {
        foreach (var h in hooks.Where(active.Remove)) Memory.WriteProtected(game.Dll + h.Offset, h.Original);
    }

    public void Release()
    {
        Off([.. active]);
        if (clockHooked) SetSpeed(1);
    }

    // ---- Moving the player ----

    public void EnableMoving() => On(Frame);
    public bool MovingEnabled => active.Contains(Frame);

    /// <summary>Asks the game to move the player to a 48-byte matrix on its next frame.</summary>
    public void Move(byte[] matrix)
    {
        Memory.Write(at + Matrix, matrix);
        Memory.Put(at + MoveFlag, 1u);
    }

    public bool MovePending => Memory.U32(at + MoveFlag) != 0;

    public void ResetRay() => Memory.Put(at + Ray, 0u);

    /// <summary>State of the last ray test: 0 none, 1 waiting, 2 finished. Height is null when nothing was hit.</summary>
    public (uint State, float? Height) RayResult()
    {
        var state = Memory.U32(at + Ray) ?? 0;
        var y = state == 2 && Memory.U32(at + Ray + 0x04) is > 0 ? Memory.F32(at + Ray + 0x20) : null;
        return (state, y is { } v && float.IsFinite(v) ? v : null);
    }

    /// <summary>Asks the game for the first surface straight down from <paramref name="top"/> to <paramref name="bottom"/>.</summary>
    public void RequestRay(uint kind, float x, float z, float top, float bottom)
    {
        Memory.Put(at + Ray + 0x08, kind);
        float[] points = [x, top, z, x, bottom, z];
        Memory.Write(at + Ray + 0x10, MemoryMarshal.AsBytes<float>(points));
        Memory.Put(at + Ray, 1u);
    }

    // ---- Adding items ----

    /// <summary>Asks the game to add an item, one stack or copy on each of its next frames.</summary>
    public void Give(ulong definition, bool blueprint, int quantity)
    {
        if (GiveFunctions.Any(f => Memory.Bytes(game.Dll + f.Offset, f.Start.Length) is not { } now || !now.SequenceEqual(f.Start)))
            throw new TrainerException("The game's code is different from what this cheat expects, so nothing was changed.");
        On(Frame);
        // The state goes last: the game only reads the rest once it says "requested".
        var ok = Memory.Put(at + GiveState, 0u) && Memory.Put(at + GiveLeft, (uint)quantity) && Memory.Put(at + GiveAdded, 0u)
            && Memory.Put(at + GiveFailed, 0u) && Memory.Put(at + GivePlace, 0u) && Memory.Put(at + GiveBlueprint, blueprint ? 1u : 0u) && Memory.Put(at + GiveDefinition, definition)
            && Memory.Put(at + GiveState, 1u);
        if (!ok) throw new TrainerException("Windows did not allow the game to be changed.");
    }

    /// <summary>State of the last request: 0 none, 1 waiting or adding, 2 finished. Failed is 0, 1 (did not fit) or 2 (refused).
    /// Temporary is true if the game had put the backpack away and the item went to the temporary items.</summary>
    public (uint State, int Added, int Left, uint Failed, bool Temporary) GiveResult()
    {
        // The state is read first: once it says "finished", the rest no longer changes.
        var state = Memory.U32(at + GiveState) ?? 0;
        return (state, (int)(Memory.U32(at + GiveAdded) ?? 0), (int)(Memory.U32(at + GiveLeft) ?? 0), Memory.U32(at + GiveFailed) ?? 0,
            Memory.U32(at + GivePlace) is > 0);
    }

    public void CancelGive()
    {
        if (at != 0) Memory.Put(at + GiveState, 0u);
    }

    // ---- Removing items ----

    /// <summary>
    /// Asks the game to remove a whole stack at the next message of the inventory menu. Returns the number of the
    /// request. It counts only while <see cref="KeepRemoval"/> is called again and again, so it dies with the trainer.
    /// </summary>
    public uint Remove(RemovalTarget target)
    {
        if (RemoveFunctions.Any(f => Memory.Bytes(game.Dll + f.Offset, f.Start.Length) is not { } now || !now.SequenceEqual(f.Start)))
            throw new TrainerException("The game's code is different from what this cheat expects, so nothing was changed.");
        Place();
        const string refused = "Windows did not allow the game to be changed.";
        if (!Memory.Put(at + RemoveRequest, 0u) || Memory.U32(at + RemoveDone) is not { } done || Memory.U32(at + RemoveCancel) is not { } cancelled)
            throw new TrainerException(refused);
        // Every request has a number of its own, so an old answer or cancellation never counts for a new one.
        var number = Math.Max(done, cancelled) + 1;
        ulong[] what = [target.Player, target.Group, target.List, target.Item, target.Definition, target.Serial];
        uint[] rest = [target.Place == OwnedPlace.Backpack ? 0u : 1u, (uint)target.Count, target.Seed];
        var ok = Memory.Write(at + RemovePlayer, MemoryMarshal.AsBytes<ulong>(what)) && Memory.Write(at + RemoveWhere, MemoryMarshal.AsBytes<uint>(rest)) && KeepRemoval();
        if (!ok) throw new TrainerException(refused);
        On(MenuMessage);
        // The number goes last: the game only reads the rest once it is there.
        if (Memory.Put(at + RemoveRequest, number)) return number;
        Off(MenuMessage);
        throw new TrainerException(refused);
    }

    /// <summary>Lets the waiting request count for a little longer. The game checks this right before it removes anything.</summary>
    public bool KeepRemoval() =>
        Memory.Put(at + RemoveUntil, (ulong)(System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency * 3 / 2));

    /// <summary>True while the game has not started on the request.</summary>
    public bool RemovalWaits(uint number) => Memory.U32(at + RemoveRequest) == number;

    /// <summary>The answer to a request, or null while there is none. An outcome of 0 means that the game's function was called.</summary>
    public (uint Outcome, int Amount)? RemovalResult(uint number)
    {
        // The number is read first: once it is there, the rest no longer changes.
        if (Memory.U32(at + RemoveDone) != number) return null;
        return Memory.U32(at + RemoveOutcome) is { } outcome && Memory.U32(at + RemoveAmount) is { } amount ? (outcome, (int)amount) : null;
    }

    /// <summary>Withdraws a request. Returns false if the game has already started on it, or if that cannot be told.</summary>
    public bool CancelRemoval(uint number)
    {
        // In this order: whoever takes the request from now on sees that it was cancelled.
        if (!Memory.Put(at + RemoveCancel, number) || !RemovalWaits(number)) return false;
        EndRemoval();
        return true;
    }

    /// <summary>Gives the game its own jump back.</summary>
    public void EndRemoval() => Off(MenuMessage);

    // ---- One click upgrades ----

    public void EnableUpgrades()
    {
        if (active.Contains(Upgrades[0])) return;
        Place();
        var rows = BlueprintLevels.Build(game.Blueprints());
        if (rows.Count == 0) throw new TrainerException("Load your save first.");
        var list = new ulong[(rows.Count + 1) * 4]; // the last row stays empty and marks the end
        for (var i = 0; i < rows.Count; i++)
        {
            list[i * 4] = Memory.U32(rows[i].Level + 0x40) ?? 0;
            list[i * 4 + 1] = rows[i].Above;
            list[i * 4 + 2] = rows[i].Below;
        }
        var bytes = MemoryMarshal.AsBytes<ulong>(list);
        if (levelRoom < bytes.Length)
        {
            levelList = Memory.Allocate(game.Dll, bytes.Length);
            levelRoom = levelList != 0 ? bytes.Length : 0;
        }
        if (levelList == 0 || !Memory.Write(levelList, bytes) || !Memory.Put(at + Levels, levelList))
            throw new TrainerException("Windows did not allow memory to be reserved in the game.");
        On(Upgrades);
    }

    public void DisableUpgrades() => Off(Upgrades);

    // ---- Game speed ----

    /// <summary>
    /// Makes the game's clock run faster or slower. Once used, the clock stays redirected at normal speed
    /// until the game closes, because switching back would make time jump.
    /// </summary>
    public void SetSpeed(double speed)
    {
        if (!clockHooked)
        {
            if (speed == 1) return;
            Place();
            ulong[] imports = [engine + Layout.EngineClockImport, game.Dll + Layout.ClockImport];
            if (imports.Any(i => Memory.U64(i) != realClock))
                throw new TrainerException("Another program is already changing the game's speed.");
            var now = (ulong)System.Diagnostics.Stopwatch.GetTimestamp();
            Memory.Put(at + LastReal, now);
            Memory.Put(at + LastShown, now);
            var target = BitConverter.GetBytes(at + BitConverter.ToUInt32(Code, EntryClock));
            clockHooked = true;
            foreach (var i in imports)
                if (!Memory.WriteProtected(i, target)) throw new TrainerException("Windows did not allow the game to be changed.");
        }
        Memory.Put(at + Speed, speed);
    }
}

/// <summary>Works out which blueprint comes after which from the game's names, such as X_Upgrade2, X_Upgrade2_TIP or X_Rare.</summary>
public static partial class BlueprintLevels
{
    private static readonly string[] Tiers = ["Common", "Uncommon", "Rare", "Unique", "Artifact", "Legendary", "Exotic"];

    [System.Text.RegularExpressions.GeneratedRegex(@"^(.*_Upgrade)(\d{1,4})(_[A-Za-z]+)?$")]
    private static partial System.Text.RegularExpressions.Regex Numbered();
    [System.Text.RegularExpressions.GeneratedRegex(@"^(.*_)(\d)$")]
    private static partial System.Text.RegularExpressions.Regex Digit();
    [System.Text.RegularExpressions.GeneratedRegex(@"^(.*_)([A-Za-z]+)$")]
    private static partial System.Text.RegularExpressions.Regex Tiered();

    /// <summary>One row per blueprint level that has a next level. Below is 0 when it does not matter.</summary>
    public static List<(ulong Level, ulong Above, ulong Below)> Build(IReadOnlyDictionary<string, ulong> byName)
    {
        var rows = new List<(ulong, ulong, ulong)>();
        foreach (var (name, level) in byName)
        {
            var m = Numbered().Match(name);
            var reach = m.Success ? 9 : 1; // Some upgrades skip numbers, such as from 4 to 7.
            if (!m.Success) m = Digit().Match(name);
            if (m.Success)
            {
                var next = Enumerable.Range(int.Parse(m.Groups[2].Value) + 1, reach)
                    .Select(n => byName.GetValueOrDefault(m.Groups[1].Value + n + m.Groups[3].Value)).FirstOrDefault(v => v != 0);
                if (next != 0) rows.Add((level, next, 0));
                continue;
            }
            m = Tiered().Match(name);
            var tier = m.Success ? Array.IndexOf(Tiers, m.Groups[2].Value) : -1;
            if (tier < 0) continue;
            ulong Find(IEnumerable<string> tiers) => tiers.Select(t => byName.GetValueOrDefault(m.Groups[1].Value + t)).FirstOrDefault(v => v != 0);
            var above = Find(Tiers.Skip(tier + 1));
            var below = Find(Tiers.Take(tier).Reverse());
            // The lowest tier is a new blueprint, not an upgrade: point at the next tier, which is not owned yet.
            if (above != 0) rows.Add((level, above, below != 0 ? below : above));
        }
        return rows;
    }
}
