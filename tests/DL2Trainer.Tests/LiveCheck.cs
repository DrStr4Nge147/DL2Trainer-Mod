using System.Diagnostics;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>Reads a running game and compares it with what the app expects. Never writes to it.</summary>
internal static class LiveCheck
{
    public static int Run()
    {
        var found = Process.GetProcessesByName(Layout.ProcessName).FirstOrDefault();
        if (found is null) { Console.WriteLine("The game is not running."); return 1; }
        using var p = GameProcess.Open(found.Id);
        var (dll, engine) = (p.Module(Layout.GameDll), p.Module(Layout.EngineDll));
        uint Stamp(ulong m) => p.U32(m + p.U32(m + 0x3C)!.Value + 8) ?? 0;
        Console.WriteLine($"version ok: {Stamp(dll) == Layout.GameStamp && Stamp(engine) == Layout.EngineStamp}");
        var game = new Game(p, dll);
        Console.WriteLine($"save loaded: {game.Ready}");
        foreach (var (name, x) in PatchSet.All)
        {
            var now = p.Bytes(dll + x.Offset, x.Original.Length)!;
            if (!now.SequenceEqual(x.Original)) Console.WriteLine($"patch {name}: {(now.SequenceEqual(x.Patched) ? "already on" : "DIFFERENT " + Convert.ToHexString(now))}");
        }
        foreach (var h in Cave.Upgrades.Append(Cave.Frame))
        {
            var now = p.Bytes(dll + h.Offset, h.Original.Length + h.Context.Length)!;
            if (!now.SequenceEqual([.. h.Original, .. h.Context])) Console.WriteLine($"hook {h.Offset:X}: {(now[0] == h.Opcode ? "in use" : "DIFFERENT")} {Convert.ToHexString(now)}");
        }
        foreach (var (offset, start) in Cave.GiveFunctions)
        {
            var now = p.Bytes(dll + offset, start.Length);
            Console.WriteLine($"item function {offset:X}: {(now is not null && now.SequenceEqual(start) ? "ok" : "DIFFERENT " + Convert.ToHexString(now ?? []))}");
        }
        var clock = (ulong)System.Runtime.InteropServices.NativeLibrary.GetExport(System.Runtime.InteropServices.NativeLibrary.Load("kernel32.dll"), "QueryPerformanceCounter");
        Console.WriteLine($"clock imports: {p.U64(engine + Layout.EngineClockImport) == clock} {p.U64(dll + Layout.ClockImport) == clock}");
        var missing = 0; var total = 0;
        var trainer = new Trainer();
        foreach (var l in Catalog.All.Where(c => c.IsSwitch).SelectMany(c => c.Locks?.Invoke(trainer) ?? []))
        {
            total++;
            if (game.Variable(l.Offset, l.Kind) == 0) { missing++; Console.WriteLine($"variable {l.Offset:X} {l.Kind} NOT FOUND"); }
        }
        Console.WriteLine($"variables: {total - missing} of {total}");
        var items = game.Inventory(out var wallet);
        Console.WriteLine($"items: {items.Count}, wallet: {wallet != 0}, menu items owned: {Catalog.All.Count(c => c.Item is { } i && items.ContainsKey(i))}");
        Console.WriteLine($"agents: {Catalog.All.Count(c => c.Agent is { } a && game.AgentXp(a.Id, a.Name) != 0)} of 7");
        Console.WriteLine($"clock: {p.F32(game.Clock())}, position: {(p.Bytes(game.PlayerMatrix(), 48) is { } m ? Landing.Position(m) : null)}, waypoint: {game.Waypoint()}");
        var cycle = game.DayCycle();
        Console.WriteLine($"seconds per day: {string.Join(' ', Layout.DayLengths.Select(o => p.F32(cycle + o)))}");
        var icon = game.MapIcon(Inhibitors.Icon);
        Console.WriteLine($"inhibitor icon: {icon != 0}, map settings: {string.Join(' ', Enumerable.Range(0, Inhibitors.Variants).Select(i => $"{p.U8(icon + (ulong)(Inhibitors.Flags + i * Inhibitors.VariantSize)):X2}").Distinct())}");
        var watch = Stopwatch.StartNew();
        var blueprints = game.Blueprints();
        Console.WriteLine($"blueprints: {blueprints.Count}, with next level: {BlueprintLevels.Build(blueprints).Count}, {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        for (var i = 0; i < 20; i++) game.Inventory(out _);
        Console.WriteLine($"inventory read: {watch.ElapsedMilliseconds / 20.0} ms");
        // With nothing switched on, the trainer itself only reads too. Connecting can still tidy up after a
        // trainer that was closed by force, so writes are blocked here.
        var guard = new ReadOnlyMemory(p);
        trainer.Connect(guard, dll, engine);
        trainer.Places = new Places(() => Places.ArchiveFor(p.ModulePath(Layout.GameDll)), new Language(Language.ArchiveFor(p.ModulePath(Layout.GameDll))).DisplayName);
        for (var i = 0; i < 10; i++) trainer.Tick();
        Console.WriteLine($"trainer: {trainer.Status}, numbers shown: {Catalog.All.Count(c => c.Whole && trainer.Read(c) is not null)} of {Catalog.All.Count(c => c.Whole)}");
        PackReport(p, new Pack(new Game(guard, dll), new Language(Language.ArchiveFor(p.ModulePath(Layout.GameDll)))),
            new Language(Language.ArchiveFor(p.ModulePath(Layout.GameDll))));
        OwnedReport(guard, dll, new Language(Language.ArchiveFor(p.ModulePath(Layout.GameDll))));
        FinderReport(trainer);
        Console.WriteLine($"writes attempted: {guard.Refused}");
        return 0;
    }

    /// <summary>What can be added. Only reads.</summary>
    private static void PackReport(GameProcess p, Pack pack, Language language)
    {
        Console.WriteLine($"language strings: {language.Count}");
        try
        {
            var watch = Stopwatch.StartNew();
            Console.WriteLine($"backpack: {(pack.Refresh() ? "ok" : "not available")}");
            var catalog = pack.Catalog;
            var matching = catalog.Count(d => p.U32((d.Address & Core.MemoryExtensions.PointerMask) + 0x40) == (uint)d.Index);
            Console.WriteLine($"catalog: {catalog.Count}, index == position: {matching} of {catalog.Count}, "
                + $"named: {catalog.Count(d => d.Title != d.Code)}, {watch.ElapsedMilliseconds} ms");
            watch.Restart();
            var addable = pack.Addable();
            Console.WriteLine($"addable: {addable.Count}, {watch.ElapsedMilliseconds} ms");
            foreach (var kind in addable.GroupBy(pack.ClassOf))
                Console.WriteLine($"  {kind.Key}: {kind.Count()} ({string.Join(", ", kind.GroupBy(d => d.Type).Select(t => $"{t.Key} {t.Count()}"))})");
            foreach (var plans in new[] { PickerPlans.Hidden, PickerPlans.Last })
            {
                var picker = new PackPicker(addable, _ => { }, plans);
                foreach (var query in new[] { "a", "medkit", "rifle ammo", "bp", "bp medkit" })
                {
                    watch.Restart();
                    picker.Query = query;
                    Console.WriteLine($"filter {plans} \"{query}\": {picker.Results.Count} matches, {watch.Elapsed.TotalMilliseconds:0.0} ms, first: {string.Join(", ", picker.Results.Take(3).Select(d => $"{d.Title} [{d.Type}]"))}");
                }
            }
        }
        catch (TrainerException e) { Console.WriteLine($"pack: {e.Message}"); }
    }

    /// <summary>What is left to find, to compare with the game. Only reads.</summary>
    private static void FinderReport(Trainer trainer)
    {
        var game = trainer.Game!;
        var watch = Stopwatch.StartNew();
        var places = trainer.Places!.All;
        Console.WriteLine($"places: {places.Count} ({string.Join(", ", places.GroupBy(x => x.Map + " " + x.Set).Select(g => $"{g.Key} {g.Count()}"))}), {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        var collected = game.Collected(Places.Prefix);
        Console.WriteLine($"collected: {collected?.Count.ToString() ?? "unknown"}, of these places: {places.Count(x => collected?.Contains(x.Id) == true)}, {watch.ElapsedMilliseconds} ms");
        var here = game.Memory.Bytes(game.PlayerMatrix(), 48);
        Console.WriteLine($"map: {game.Map()}, right of the view: {(here is null ? null : game.ViewRight(Landing.Position(here)))?.ToString() ?? "not the player's"}, "
            + $"right of the body: {(here is null ? "" : $"({-BitConverter.ToSingle(here, 0)}, {-BitConverter.ToSingle(here, 0x20)})")}");
        var map = trainer.Finder.Map ?? Places.City;
        foreach (var set in Places.Sets)
        {
            var left = trainer.Finder.Left(set, map, collected);
            Console.WriteLine($"{set}: {left.Count} left of {places.Count(x => x.Set == set && x.Map == map)}");
            if (Places.HasQuests(set))
                foreach (var m in new[] { Places.City, Places.Opera })
                {
                    watch.Restart();
                    var quests = trainer.Finder.Left(set, m, collected);
                    Console.WriteLine($"  {m}: progress known: {trainer.Finder.KnowsQuests}, {trainer.Finder.FinishedQuests(set, m)} finished, {watch.ElapsedMilliseconds} ms, started:");
                    foreach (var x in quests.Where(x => x.Step != 0 || x.Title.Contains("started,"))) Console.WriteLine($"    {x.Title} [{x.Id}]");
                }
            foreach (var x in left.Take(6)) Console.WriteLine($"  {x.Title} [{x.Id}] {(trainer.Finder.Map is null ? null : trainer.Finder.To(x))}");
        }
    }

    /// <summary>What the player has, to compare with the game's menu. Only reads.</summary>
    private static void OwnedReport(IMemory guard, ulong dll, Language language)
    {
        var reader = new Game(guard, dll);
        var owned = new Owned(reader, new Pack(reader, language));
        foreach (var place in Enum.GetValues<OwnedPlace>())
        {
            try
            {
                owned.Read(place);
                var watch = Stopwatch.StartNew();
                var items = owned.Read(place);
                Console.WriteLine($"{place}: {items.Count} items, {watch.ElapsedMilliseconds} ms");
                foreach (var kind in items.GroupBy(i => i.Kind))
                {
                    Console.WriteLine($"  {kind.Key}: {kind.Count()}, quantity can change: {kind.Count(i => i.Editable == OwnedValue.Quantity)}, over the limit: {kind.Count(i => i.Count > i.Limit)}, "
                        + $"no limit: {kind.Count(i => i.Limit is null)}, no quality: {kind.Count(i => i.Quality is null)}, no level: {kind.Count(i => i.Level is null)}, wear: {kind.Count(i => i.Wears)}, can be deleted: {kind.Count(i => i.CanDelete)}");
                    foreach (var why in kind.Where(i => !i.CanDelete).GroupBy(i => i.KeepReason)) Console.WriteLine($"    {why.Count()}: {why.Key}");
                }
                foreach (var i in items.Where(i => i.Wears || i.Kind == OwnedKind.Weapon))
                    Console.WriteLine($"  {i.FullName} [{i.Code}] {i.QualityText}, level {i.Level}, durability {i.Durability} of {i.MaxDurability}, {i.Editable}");
            }
            catch (TrainerException e) { Console.WriteLine($"{place}: {e.Message}"); }
        }
    }

    private sealed class ReadOnlyMemory(IMemory inner) : IMemory
    {
        public int Refused;
        public bool Read(ulong address, Span<byte> buffer) => inner.Read(address, buffer);
        public bool Write(ulong address, ReadOnlySpan<byte> data) { Refused++; return false; }
        public bool WriteProtected(ulong address, ReadOnlySpan<byte> data) { Refused++; return false; }
        public ulong Allocate(ulong near, int size) { Refused++; return 0; }
    }
}
