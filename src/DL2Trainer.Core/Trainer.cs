using System.Diagnostics;
using System.Globalization;

namespace DL2Trainer.Core;

/// <summary>Connects to the game, runs the cheats and undoes them. Not thread-safe: use it from one thread.</summary>
public sealed class Trainer : IDisposable
{
    private const int SlowTicks = 5; // cheats are written again every 5 ticks of 50 ms
    private GameProcess? process;
    private readonly HashSet<string> on = [];
    private LockSet locks = null!;
    private PatchSet patches = null!;
    private Cave cave = null!;
    private Inhibitors inhibitors = null!;
    private DayLength dayLength = null!;
    private Dictionary<string, ulong> items = [];
    private Landing? landing;
    private byte[]? saved;
    private float? frozenTime;
    private int tick;
    private const int GivePatience = 100; // ticks of 50 ms without progress
    private Request? giving;
    private Removal? removal;

    private sealed record Request(string Title, int Wanted)
    {
        public int Added, Waited;
    }

    public Game? Game { get; private set; }
    /// <summary>The items that can be added, or null while not connected. Use it from the same thread as the trainer.</summary>
    public Pack? Pack { get; private set; }
    /// <summary>The items the player has, or null while not connected. Use it from the same thread as the trainer.</summary>
    public Owned? Owned { get; private set; }
    /// <summary>What there is to find, or null while not connected.</summary>
    public Places? Places { get; internal set; }
    /// <summary>Points the way to a place. It stays the same while the game comes and goes.</summary>
    public Finder Finder { get; }

    public Trainer() => Finder = new Finder(this);

    /// <summary>One line for the user about the connection.</summary>
    public string Status { get; private set; } = "Game not running";
    public bool Connected => Game is not null;
    public bool Ready { get; private set; }
    public int ProcessId => process?.Id ?? 0;
    /// <summary>Something that happened by itself, such as a teleport that found no ground.</summary>
    public event Action<string>? Notice;
    /// <summary>The game finished adding an item: the message, and whether it is an error.</summary>
    public event Action<string, bool>? Given;
    /// <summary>A deletion is over: the message, and whether it is a problem.</summary>
    public event Action<string, bool>? Removed;
    /// <summary>The most of one item that can be added at a time.</summary>
    public const int MaxGive = 9999;

    /// <summary>Values the user can change, such as the damage multiplier.</summary>
    public Dictionary<string, float> Settings { get; } = Catalog.All.Where(c => c.Setting is not null).ToDictionary(c => c.Setting!, c => c.Default);

    // ---- Connection ----

    /// <summary>Looks for the game, or notices that it closed. Call about once a second.</summary>
    public void Refresh()
    {
        if (process is not null)
        {
            if (process.HasExited) Drop("Game not running");
            return;
        }
        var found = Process.GetProcessesByName(Layout.ProcessName);
        try
        {
            if (found.Length == 0) { Status = "Game not running"; return; }
            GameProcess? p = null;
            try
            {
                p = GameProcess.Open(found[0].Id);
                var dll = p.Module(Layout.GameDll);
                var engine = p.Module(Layout.EngineDll);
                if (dll == 0 || engine == 0) { Status = "Waiting for the game to start"; return; }
                if (Stamp(p, dll) != Layout.GameStamp || Stamp(p, engine) != Layout.EngineStamp)
                {
                    Status = $"This game version is not supported. The app is made for {Layout.Version}.";
                    return;
                }
                Connect(p, dll, engine);
                process = p;
                p = null;
            }
            catch (TrainerException e) { Status = e.Message; }
            finally { p?.Dispose(); }
        }
        finally { foreach (var f in found) f.Dispose(); }
    }

    private static uint Stamp(IMemory m, ulong module) => m.U32(module + (m.U32(module + 0x3C) ?? 0) + 8) ?? 0;

    internal void Connect(IMemory memory, ulong dll, ulong engine, ulong? realClock = null)
    {
        var game = new Game(memory, dll, engine);
        (locks, patches, cave, inhibitors) = (new LockSet(game), new PatchSet(game), new Cave(game, engine, realClock), new Inhibitors(game));
        dayLength = new DayLength(game);
        Game = game;
        // The game's text is only read when a name is first needed.
        var language = new Language(() => Language.ArchiveFor((memory as GameProcess)?.ModulePath(Layout.GameDll)));
        Pack = new Pack(game, language);
        Owned = new Owned(game, Pack);
        Places = new Places(() => Places.ArchiveFor((memory as GameProcess)?.ModulePath(Layout.GameDll)), language.DisplayName);
        removal = new Removal(Owned, cave);
        UpdateReady();
    }

    private void UpdateReady()
    {
        Ready = Game?.Ready == true;
        if (!Ready)
        {
            CancelGive();
            if (removal?.Pending is not null)
            {
                removal.Forget();
                Removed?.Invoke("Nothing more will be deleted, because the save was closed.", true);
            }
        }
        Status = Ready ? "Connected" : "Load your save";
    }

    private void Drop(string status)
    {
        process?.Dispose();
        (process, Game, Pack, Owned, Ready, landing, saved, frozenTime, giving, removal) = (null, null, null, null, false, null, null, null, null, null);
        Places = null;
        Finder.Stop();
        on.Clear();
        items = [];
        Status = status;
    }

    /// <summary>Turns everything off and lets go of the game.</summary>
    public void Dispose()
    {
        if (Game is null) return;
        CancelGive();
        removal?.Forget();
        EndLanding();
        foreach (var c in Catalog.All.Where(c => on.Contains(c.Id)).ToList()) Switch(c, false);
        cave.Release();
        Drop("Closed");
    }

    // ---- Cheats ----

    public bool IsOn(string id) => on.Contains(id);

    public void Switch(Cheat cheat, bool enable)
    {
        if (cheat.On is null || IsOn(cheat.Id) == enable) return;
        if (!enable)
        {
            // Removed first, because cheats that share a variable look at each other's state.
            on.Remove(cheat.Id);
            foreach (var other in Catalog.All.Where(c => c.Needs == cheat.Id)) Switch(other, false);
            cheat.Off!(this);
            return;
        }
        RequireReady();
        if (cheat.Needs is { } needs) Switch(Catalog.Get(needs), true);
        on.Add(cheat.Id);
        try { cheat.On(this); }
        catch { on.Remove(cheat.Id); throw; }
    }

    public void Run(Cheat cheat)
    {
        if (cheat.Action is null) return;
        RequireReady();
        cheat.Action(this);
    }

    /// <summary>Adds an item to the backpack. <see cref="Given"/> reports the result.</summary>
    public void GiveItem(PackDefinition definition, int quantity)
    {
        ArgumentNullException.ThrowIfNull(definition);
        RequireReady();
        if (giving is not null) throw new TrainerException("The last item is still being added.");
        if (Removing is not null) throw new TrainerException("An item is still waiting to be deleted. Cancel that first.");
        if (quantity < 1 || quantity > MaxGive) throw new TrainerException($"Quantity must be a whole number from 1 to {MaxGive.ToString("N0", CultureInfo.InvariantCulture)}.");
        Pack!.RequireAddable(definition);
        var blueprint = Pack.IsBlueprint(definition);
        if (blueprint) quantity = 1;
        cave.Give(definition.Address & MemoryExtensions.PointerMask, blueprint, quantity);
        giving = new Request(definition.FullName, quantity);
    }

    /// <summary>Changes the one value of an owned item that can be changed. It refuses if the item is no longer as it was read.</summary>
    public void SetOwned(OwnedItem item, int value)
    {
        ArgumentNullException.ThrowIfNull(item);
        RequireReady();
        if (item.Editable == OwnedValue.Quantity) Owned!.SetQuantity(item, value);
        else if (item.Editable == OwnedValue.Durability) Owned!.SetDurability(item, value);
        else throw new TrainerException(item.Reason);
    }

    /// <summary>The item that waits for the player to open the inventory and be deleted, or null.</summary>
    public OwnedItem? Removing => removal?.Pending;

    /// <summary>Asks the game to delete a whole stack for good. <see cref="Removed"/> reports the result.</summary>
    public void RemoveOwned(OwnedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        RequireReady();
        if (giving is not null) throw new TrainerException("The last item is still being added.");
        removal!.Start(item);
    }

    /// <summary>Withdraws the waiting deletion.</summary>
    public void CancelRemove()
    {
        if (removal?.Cancel() == false) throw new TrainerException("The game has already started to delete it.");
    }

    private void WatchRemoval()
    {
        if (removal?.Tick() is var (text, error)) Removed?.Invoke(text, error);
    }

    private void CancelGive()
    {
        if (giving is null) return;
        giving = null;
        cave.CancelGive();
    }

    /// <summary>The game only reports that nothing was added, not why.</summary>
    private const string NotAccepted = "Your backpack may be full, or this fight or mission may not allow new items.";

    private void WatchGive()
    {
        if (giving is not { } request) return;
        var (state, added, _, failed, temporary) = cave.GiveResult();
        if (state == 2)
        {
            giving = null;
            var what = added > 1 ? $"{added} {request.Title}" : request.Title;
            Given?.Invoke(failed switch
            {
                0 when temporary => $"{what} added for this fight or mission only.",
                0 => $"{what} added.",
                1 when added == 0 => $"The game did not accept the item. {NotAccepted}",
                1 => $"Only {added} of {request.Wanted} {request.Title} added. {NotAccepted}",
                _ => "The game does not allow this item to be added.",
            }, failed != 0);
        }
        else if (added != request.Added) (request.Added, request.Waited) = (added, 0);
        else if (++request.Waited >= GivePatience)
        {
            CancelGive();
            Given?.Invoke("The game did not respond. Go back to the game and try again.", true);
        }
    }

    private void RequireReady()
    {
        if (Game is null) throw new TrainerException("Start Dying Light 2 first.");
        UpdateReady();
        if (!Ready) throw new TrainerException("Load your save first.");
    }

    internal void Lock(string id, IReadOnlyList<Lock> list) => locks.On(id, list);
    internal void Unlock(string id) => locks.Off(id);
    internal void Patch(string id, IReadOnlyList<string> names) => patches.On(id, names);
    internal void Unpatch(string id) => patches.Off(id);
    internal void Upgrades(bool enable) { if (enable) cave.EnableUpgrades(); else cave.DisableUpgrades(); }
    internal void ShowInhibitors(bool enable) { if (enable) inhibitors.Show(); else inhibitors.Hide(); }
    internal void Speed(double speed) => cave.SetSpeed(speed);
    internal void DaySpeed(bool enable) { if (enable) dayLength.On(Settings["dayspeed"]); else dayLength.Off(); }

    // ---- Numbers ----

    /// <summary>Current number, or null when the player does not have the item or the clock is not there.</summary>
    public float? Read(Cheat cheat)
    {
        if (cheat.Setting is { } s) return Settings[s];
        if (cheat.Clock) return Ready && Game!.Memory.F32(Game.Clock()) is { } t && float.IsFinite(t) && t >= 0 ? t % 1 * 24 : null;
        return Address(cheat) is var at and not 0 ? Game!.Memory.U32(at) : null;
    }

    public void Write(Cheat cheat, float value)
    {
        if (!float.IsFinite(value)) return;
        if (cheat.Clock)
        {
            RequireReady();
            SetTime((value % 24 + 24) % 24 / 24); // past midnight, hours start again
            return;
        }
        value = Math.Clamp(value, cheat.Low, cheat.High);
        if (cheat.Setting is { } s)
        {
            Settings[s] = value;
            if (!IsOn(cheat.Id)) return;
            if (cheat.Id == "speed") Speed(value);
            else if (cheat.Id == "dayspeed") dayLength.Apply(value);
            else locks.Apply();
            return;
        }
        RequireReady();
        // Items move in memory, so look the address up again right before writing.
        items = Game!.Inventory(out _);
        var at = Address(cheat);
        if (at == 0) throw new TrainerException(cheat.Agent is null ? "You must own at least 1 first." : "This agent is not available in your save.");
        if (!Game.Memory.Put(at, (uint)value)) throw new TrainerException("The game did not accept the change.");
        if (cheat.Item == "money") SyncMoney((uint)value);
    }

    private ulong Address(Cheat cheat)
    {
        if (Game is null || !Ready) return 0;
        if (cheat.Item is { } item) return items.GetValueOrDefault(item);
        return cheat.Agent is { } a ? Game.AgentXp(a.Id, a.Name) : 0;
    }

    /// <summary>The game stores money twice: as a total and as the count of a cash item. Keep them equal.</summary>
    private void SyncMoney(uint total)
    {
        Game!.Inventory(out var wallet);
        var cash = wallet != 0 ? Game.Memory.U64(wallet + 0x40) : 0;
        if (cash == 0 || Game.Memory.U64(cash) != Game.Dll + Layout.ItemType) return;
        Game.Memory.Put(cash + 0x10, total);
    }

    // ---- Time and position ----

    internal void Freeze(bool enable)
    {
        if (!enable) { frozenTime = null; return; }
        frozenTime = Game!.Memory.F32(Game.Clock()) ?? throw new TrainerException("The game's clock was not found.");
    }

    // The game itself moves to the next day at 1.
    internal void AddHour()
    {
        var (at, now) = Now();
        SetClock(at, now + 1 / 24f);
    }

    /// <param name="target">Time of day, from 0 up to but not including 1.</param>
    internal void SetTime(float target)
    {
        var (at, now) = Now();
        var gap = Math.Abs(now % 1 - target);
        if (Math.Min(gap, 1 - gap) < 1f / 2880) return; // already there, within half a minute
        // The game counts a clock that goes back as a day passing, so an earlier time is written as tomorrow's.
        var t = MathF.Floor(now) + target;
        SetClock(at, t < now ? t + 1 : t);
    }

    private (ulong At, float Time) Now()
    {
        var at = Game!.Clock();
        return Game.Memory.F32(at) is { } now && float.IsFinite(now) ? (at, now) : throw new TrainerException("The game's clock was not found.");
    }

    private void SetClock(ulong at, float t)
    {
        if (!Game!.Memory.Put(at, t)) throw new TrainerException("The game did not accept the change.");
        if (frozenTime is not null) frozenTime = t % 1;
    }

    private byte[] Here() => Game!.Memory.Bytes(Game.PlayerMatrix(), 48) ?? throw new TrainerException("The player's position was not found.");

    internal void SaveLocation() => saved = Here();

    internal void ReturnToSaved()
    {
        if (saved is null) throw new TrainerException("Save a location first.");
        // A saved spot can be indoors, so only look for the floor right below it.
        var y = Landing.Position(saved).Y;
        Land(saved, y + 1.5f, y - 10);
    }

    internal void ToWaypoint()
    {
        if (Game!.Waypoint() is not { } w) throw new TrainerException("Set a waypoint on the map first.");
        var here = Here();
        // A waypoint has no usable height, so look for the highest surface at its map position.
        Land(Landing.Placed(here, w.X, Math.Max(w.Y, Landing.Position(here).Y) + 15, w.Z), 800, -200);
    }

    /// <summary>Goes to a place to find. It can be indoors, so only look for the floor right below it.</summary>
    internal void ToPlace(Place place)
    {
        RequireReady();
        if (Finder.Map != place.Map) throw new TrainerException($"Go to {Places.MapName(place.Map)} first.");
        Land(Landing.Placed(Here(), place.X, place.Y + 1, place.Z), place.Y + 1.5f, place.Y - 10);
    }

    private void Land(byte[] hold, float top, float bottom)
    {
        var origin = landing?.Origin ?? Here();
        cave.EnableMoving();
        EndLanding();
        // No damage, no fall damage, and no instant death from a long fall until the player stands safely.
        Lock("landing", [new(0x1258, VarKind.Bool, _ => 1), new(0x9278, VarKind.Float, _ => 1), new(0x1E78, VarKind.Float, _ => 100000)]);
        landing = new Landing(Game!, cave, origin, hold, top, bottom);
    }

    private void EndLanding()
    {
        if (landing is null) return;
        landing = null;
        Unlock("landing");
    }

    public bool Teleporting => landing is not null;

    // ---- Heartbeat ----

    /// <summary>Call every 50 ms.</summary>
    public void Tick()
    {
        if (Game is null) return;
        if (landing is not null)
        {
            landing.Tick();
            if (landing.Finished)
            {
                var back = landing.WentBack;
                EndLanding();
                if (back) Notice?.Invoke("No ground found there. You are back where you started.");
            }
        }
        WatchGive();
        WatchRemoval();
        if (++tick % SlowTicks != 0) return;
        UpdateReady();
        if (!Ready) { items = []; return; }
        Finder.Tick();
        locks.Apply();
        if (IsOn("inhibitors")) inhibitors.Apply();
        if (IsOn("dayspeed")) dayLength.Apply(Settings["dayspeed"]);
        items = Game.Inventory(out _);
        if (frozenTime is { } t && Game.Clock() is var at and not 0) Game.Memory.Put(at, t);
    }
}
