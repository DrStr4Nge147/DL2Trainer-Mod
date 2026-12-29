using System.Diagnostics;
using DL2Trainer.Core;
using DL2Trainer.Tests;

// Run without arguments for the tests. Run with "live" to check a running game without changing it.
if (args is ["live"]) return LiveCheck.Run();

var failures = 0;
var passed = 0;
void Check(string name, bool ok, object? detail = null)
{
    if (ok) { passed++; return; }
    failures++;
    Console.WriteLine($"FAIL {name} {detail}");
}
string? Fails(Action a) { try { a(); return null; } catch (TrainerException e) { return e.Message; } }
static T Get<T>(ulong a) where T : unmanaged => FakeGame.At<T>(a);

var game = new FakeGame();
var trainer = new Trainer();
string? notice = null;
trainer.Notice += n => notice = n;
void Connect() => trainer.Connect(game.Memory, game.Dll, game.Engine);
void Ticks(int n) { for (var i = 0; i < n; i++) trainer.Tick(); }

// ---- Before a save is loaded ----
Check("needs game", Fails(() => trainer.Switch(Catalog.Get("god"), true)) == "Start Dying Light 2 first.");
Connect();
Check("needs save", Fails(() => trainer.Switch(Catalog.Get("god"), true)) == "Load your save first." && !trainer.IsOn("god"));

// ---- Give every variable a value of its own ----
var recorded = new Dictionary<uint, VarKind>();
game.Variable(0x3348, VarKind.Bool, 0);
foreach (var c in Catalog.All.Where(c => c.IsSwitch))
    foreach (var l in c.Locks?.Invoke(trainer) ?? []) recorded[l.Offset] = l.Kind;
foreach (var (o, k) in new[] { (0x1258u, VarKind.Bool), (0x9278u, VarKind.Float), (0x1E78u, VarKind.Float) }) recorded[o] = k;
foreach (var (o, k) in recorded) game.Variable(o, k, k == VarKind.Float ? 3 : 0);
Check("variables recorded", recorded.Count > 60, recorded.Count);

byte[] Snapshot() => [.. recorded.Keys.Order().SelectMany(o => game.Memory.Bytes(game.Vars + o, 16)!),
    .. PatchSet.All.Values.SelectMany(p => game.Memory.Bytes(game.Dll + p.Offset, 16)!),
    .. game.Memory.Bytes(game.InhibitorIcon - 0x1918, 0x1918 * 2)!,
    .. game.Memory.Bytes(game.Clock + 0x80, 12)!,
    .. Cave.Upgrades.Append(Cave.Frame).SelectMany(h => game.Memory.Bytes(game.Dll + h.Offset, 28)!)];
var clean = Snapshot();

// ---- Every switch changes something and puts it back ----
foreach (var c in Catalog.All.Where(c => c.IsSwitch && c.Id is not ("freeze" or "speed")))
{
    var error = Fails(() => trainer.Switch(c, true));
    Check($"{c.Id} on", error is null && trainer.IsOn(c.Id) && !Snapshot().SequenceEqual(clean), error);
    Ticks(5);
    trainer.Switch(c, false);
    if (c.Needs is { } n) { Check($"{c.Id} turned on {n}", trainer.IsOn(n)); trainer.Switch(Catalog.Get(n), false); }
    Check($"{c.Id} off", !trainer.IsOn(c.Id) && Snapshot().SequenceEqual(clean));
}

// ---- Values ----
float Live(uint o) => Get<float>(game.Vars + o + 8);
var damage = Catalog.Get("damage");
trainer.Switch(damage, true);
Check("damage 2x", Live(0xD010) == 1);
trainer.Write(damage, 5);
Check("damage follows number", Live(0xD010) == 4);
trainer.Switch(Catalog.Get("onehit"), true);
Check("one hit wins", Live(0xD010) == 10000);
trainer.Switch(Catalog.Get("onehit"), false);
Check("damage returns", Live(0xD010) == 4, Live(0xD010));
trainer.Switch(damage, false);
Check("damage restored", Live(0xD010) == 3);
trainer.Write(damage, 1e9f);
Check("clamped", trainer.Read(damage) == 1000);
trainer.Write(damage, float.NaN);
Check("not a number ignored", trainer.Read(damage) == 1000);
trainer.Switch(Catalog.Get("defense"), true);
Check("defense 2x", Live(0xCFF8) == -0.5f);
FakeGame.At<float>(game.Vars + 0xCFF8 + 8) = 3; // the game resets it
Ticks(5);
Check("written again", Live(0xCFF8) == -0.5f);
trainer.Switch(Catalog.Get("defense"), false);

// ---- Shared patch ----
trainer.Switch(Catalog.Get("freecraft"), true);
trainer.Switch(Catalog.Get("materials"), true);
trainer.Switch(Catalog.Get("freecraft"), false);
Check("shared patch stays", Get<byte>(game.Dll + 0xC73A80) == 0xB0 && Get<byte>(game.Dll + 0xC29EB0) == 0x48);
trainer.Switch(Catalog.Get("materials"), false);
Check("shared patch goes", Snapshot().SequenceEqual(clean));

// ---- Changed game code is refused, all or nothing ----
FakeGame.At<byte>(game.Dll + 0xFA4917) = 0x11;
Check("changed code refused", Fails(() => trainer.Switch(Catalog.Get("blueprints"), true)) is not null && !trainer.IsOn("blueprints") && Get<byte>(game.Dll + 0x16A3763) == 0x42);
FakeGame.At<byte>(game.Dll + 0xFA4917) = 0x44;
FakeGame.At<byte>(game.Dll + Cave.Upgrades[2].Offset + 1) = 0;
Check("changed hook site refused", Fails(() => trainer.Switch(Catalog.Get("maxupgrade"), true)) is not null && Get<byte>(game.Dll + Cave.Upgrades[0].Offset) == 0x48);
for (var i = 0; i < 5; i++) FakeGame.At<byte>(game.Dll + Cave.Upgrades[2].Offset + (ulong)i) = Cave.Upgrades[2].Original[i];
trainer.Switch(Catalog.Get("blueprints"), false);

// ---- Inhibitors on the map ----
var inhibitors = Catalog.Get("inhibitors");
int MapBytes(byte v) => Enumerable.Range(0, 40).Count(i => Get<byte>(game.InhibitorIcon + (ulong)(0xAA + i * 0xA0)) == v);
trainer.Switch(inhibitors, true);
Check("all variants shown", MapBytes(0xA1) == 40);
FakeGame.At<byte>(game.InhibitorIcon + 0xAA) = 4; // the game loads its icons again
Ticks(5);
Check("shown again", MapBytes(0xA1) == 40);
trainer.Switch(inhibitors, false);
FakeGame.At<byte>(game.InhibitorIcon + 0xAA + 0xA0 * 39) = 0x77;
Check("other icon data refused", Fails(() => trainer.Switch(inhibitors, true)) is not null && !trainer.IsOn("inhibitors") && MapBytes(4) == 39);
FakeGame.At<byte>(game.InhibitorIcon + 0xAA + 0xA0 * 39) = 4;

// ---- Inventory ----
Ticks(5);
var (money, scrap) = (Catalog.Get("money"), Catalog.Get("Craft_Scrap"));
Check("reads", trainer.Read(money) == 500 && trainer.Read(scrap) == 167 && trainer.Read(Catalog.Get("Token_HuntersToken")) == 7 && trainer.Read(Catalog.Get("LockpickItem")) == 3);
Check("not owned", trainer.Read(Catalog.Get("Craft_Rags")) is null && Fails(() => trainer.Write(Catalog.Get("Craft_Rags"), 5)) is not null);
trainer.Write(money, 999999);
Check("money in both places", Get<uint>(game.Wallet + 0x38) == 999999 && Get<uint>(game.Cash + 0x10) == 999999);
FakeGame.At<uint>(game.Wallet + 0x38) = 100;
Ticks(10);
Check("the game's own changes are left alone", Get<uint>(game.Wallet + 0x38) == 100 && Get<uint>(game.Cash + 0x10) == 999999);
trainer.Write(scrap, 500);
Check("scrap", Get<uint>(game.Scrap + 0x10) == 500);
var agent = Catalog.Get("agent0");
Check("agent", trainer.Read(agent) == 42 && trainer.Read(Catalog.Get("agent1")) is null);
trainer.Write(agent, 5000);
Check("agent written", Get<uint>(game.Agent) == 5000);

// ---- Clock ----
trainer.Switch(Catalog.Get("freeze"), true);
trainer.Run(Catalog.Get("hour"));
FakeGame.At<float>(game.Clock + 0x64) = 0.9f;
Ticks(5);
Check("time frozen an hour later", Math.Abs(Get<float>(game.Clock + 0x64) - (0.5f + 1 / 24f)) < 1e-5);
trainer.Switch(Catalog.Get("freeze"), false);

// ---- Time of day ----
var time = Catalog.Get("time");
float Now() => Get<float>(game.Clock + 0x64);
void SetNow(float t) => FakeGame.At<float>(game.Clock + 0x64) = t;
bool Near(float a, float b) => Math.Abs(a - b) < 1e-5;
SetNow(0.5f);
Check("time read", trainer.Read(time) == 12);
trainer.Write(time, 15);
Check("later hour stays the same day", Near(Now(), 15 / 24f), Now());
trainer.Write(time, 9);
Check("earlier hour is on the next day", Near(Now(), 1 + 9 / 24f) && MathF.Floor(Now()) == 1 && Near(trainer.Read(time)!.Value / 24, 9 / 24f), Now());
trainer.Write(time, 10);
Check("second change before a frame", Near(Now(), 1 + 10 / 24f), Now());
var was = Now();
trainer.Write(time, 10 + 0.4f / 60);
Check("same time does nothing", Now() == was, Now());
SetNow(0.99999f);
trainer.Run(Catalog.Get("midnight"));
Check("same time across midnight does nothing", Now() == 0.99999f, Now());
SetNow(0.5f);
trainer.Run(Catalog.Get("midnight"));
Check("midnight", Now() == 1 && trainer.Read(time) == 0, Now());
foreach (var (id, hour) in new[] { ("morning", 9), ("noon", 12), ("evening", 19), ("night", 21) })
{
    SetNow(0);
    trainer.Run(Catalog.Get(id));
    Check($"skip to {id}", Near(Now(), hour / 24f), Now());
}
SetNow(0.5f);
trainer.Switch(Catalog.Get("freeze"), true);
trainer.Run(Catalog.Get("morning"));
SetNow(0.7f);
Ticks(5);
Check("frozen time follows", Near(Now(), 9 / 24f), Now());
trainer.Switch(Catalog.Get("freeze"), false);
FakeGame.At<ulong>(game.Clock) = 0;
Check("clock missing", trainer.Read(time) is null && Fails(() => trainer.Write(time, 3)) == "The game's clock was not found."
    && Fails(() => trainer.Run(Catalog.Get("noon"))) == "The game's clock was not found." && Near(Now(), 9 / 24f));
FakeGame.At<ulong>(game.Clock) = game.Dll + Layout.DayCycleType;

// ---- Day and night speed ----
var dayspeed = Catalog.Get("dayspeed");
ref float Length(int i) => ref FakeGame.At<float>(game.Clock + 0x80 + (ulong)i * 4);
bool Lengths(float a, float b, float c) => Length(0) == a && Length(1) == b && Length(2) == c;
trainer.Switch(dayspeed, true);
Check("days 2x", Lengths(4320, 4100, 4100));
Ticks(10);
Check("not scaled twice", Lengths(4320, 4100, 4100));
trainer.Write(dayspeed, 4);
Check("days follow number", Lengths(2160, 2050, 2050));
(Length(0), Length(2)) = (6000, 4000); // the game loads its values again
Ticks(5);
Check("game's new values scaled", Lengths(1500, 2050, 1000));
trainer.Switch(dayspeed, false);
Check("off restores the newest values", Lengths(6000, 8200, 4000));
trainer.Switch(dayspeed, true);
Length(1) = 7000; // the game sets one and the switch goes off before the next tick
trainer.Switch(dayspeed, false);
Check("off keeps the game's own value", Lengths(6000, 7000, 4000));
foreach (var bad in new[] { float.NaN, float.PositiveInfinity, 0, 59, 2_000_000 })
{
    Length(2) = bad;
    Check($"day length {bad} refused", Fails(() => trainer.Switch(dayspeed, true)) is not null && !trainer.IsOn("dayspeed") && Length(0) == 6000 && Length(1) == 7000);
}
(Length(0), Length(1), Length(2)) = (8640, 8200, 8200);
FakeGame.At<ulong>(game.Clock) = 0;
Check("day speed needs the clock", Fails(() => trainer.Switch(dayspeed, true)) == "The game's clock was not found." && Lengths(8640, 8200, 8200));
FakeGame.At<ulong>(game.Clock) = game.Dll + Layout.DayCycleType;
trainer.Switch(dayspeed, true);
var moved = game.New(0x90);
FakeGame.At<ulong>(moved) = game.Dll + Layout.DayCycleType;
(FakeGame.At<float>(moved + 0x80), FakeGame.At<float>(moved + 0x84), FakeGame.At<float>(moved + 0x88)) = (1000, 2000, 3000);
FakeGame.At<ulong>(game.Dll + Layout.DayCycle) = moved;
Ticks(5);
trainer.Switch(dayspeed, false);
Check("a new day cycle gets its own values back", Get<float>(moved + 0x80) == 1000 && Get<float>(moved + 0x84) == 2000 && Get<float>(moved + 0x88) == 3000);
FakeGame.At<ulong>(game.Dll + Layout.DayCycle) = game.Clock;
(Length(0), Length(1), Length(2)) = (8640, 8200, 8200);
trainer.Write(dayspeed, 2);

// ---- One click upgrades: native code ----
Check("levels", BlueprintLevels.Build(new Dictionary<string, ulong> { ["A_1"] = 1, ["A_2"] = 2, ["B_Common"] = 3, ["B_Unique"] = 4, ["C"] = 5 })
    .Order().ToArray() is [(1, 2, 0), (3, 4, 4)]);
Check("levels up to exotic", BlueprintLevels.Build(new Dictionary<string, ulong> { ["A_Artifact"] = 1, ["A_Legendary"] = 2, ["A_Exotic"] = 3 })
    .Order().ToArray() is [(1, 2, 2), (2, 3, 1)]);
Check("skipped upgrade numbers", BlueprintLevels.Build(new Dictionary<string, ulong> { ["A_Upgrade4"] = 1, ["A_Upgrade7"] = 2, ["B_1"] = 3, ["B_3"] = 4 })
    .Order().ToArray() is [(1, 2, 0)]);
var knives = Enumerable.Range(1, 8).Select(i => game.Levels[$"Craftplan_Knives_Upgrade{i}"]).ToArray();
void Reset(params ulong[] owned) { FakeGame.Given.Clear(); FakeGame.Owned.Clear(); foreach (var o in owned) FakeGame.Owned.Add(o); }
var one = Catalog.Get("maxupgrade");
trainer.Switch(one, true);
Reset(knives[0], knives[1]);
Check("buy keeps replaced instruction", game.Buy(knives[2]));
Check("one click gives all levels", FakeGame.Given.SequenceEqual(knives[3..]), FakeGame.Given.Count);
Reset([.. knives]);
game.Buy(knives[7]);
Check("top level gives nothing", FakeGame.Given.Count == 0);
Reset();
game.Buy(game.Levels["Bp_Axe_Common"]);
Check("new blueprint is not upgraded", FakeGame.Given.Count == 0);
Reset(game.Levels["Bp_Axe_Common"]);
game.Buy(game.Levels["Bp_Axe_Rare"]);
Check("tier upgrade continues", FakeGame.Given.SequenceEqual([game.Levels["Bp_Axe_Artifact"]]));
Reset();
game.Buy(game.Levels["Bp_Single"]);
Check("no levels", FakeGame.Given.Count == 0);
foreach (var site in new[] { 1, 2 })
{
    Reset(knives[0]);
    game.Upgrade(site, knives[1]);
    Check($"weapon menu {site}", FakeGame.Given.Count == 7 && FakeGame.Given[1..].SequenceEqual(knives[2..]), FakeGame.Given.Count);
}
foreach (var slot in new[] { "TIP", "SHAFT" })
{
    var mods = Enumerable.Range(1, 8).Select(i => game.Levels[$"Craftplan_Mod_Heat_Random_Upgrade{i}_{slot}"]).ToArray();
    Reset();
    game.Upgrade(1, mods[0]);
    Check($"weapon mod {slot}", FakeGame.Given.Count == 8 && FakeGame.Given[1..].SequenceEqual(mods[1..]), FakeGame.Given.Count);
}
trainer.Switch(Catalog.Get("blueprints"), false);
Check("free upgrades off turns one click off", !trainer.IsOn("maxupgrade") && Snapshot().SequenceEqual(clean));
Reset(knives[0]);
game.Upgrade(1, knives[1]);
Check("original call after switching off", FakeGame.Given.Count == 1);

// ---- Teleport: native code and landing ----
var waypoint = Catalog.Get("waypoint");
Check("no waypoint", Fails(() => trainer.Run(waypoint)) == "Set a waypoint on the map first.");
Check("no saved location", Fails(() => trainer.Run(Catalog.Get("return"))) == "Save a location first.");
void SetWaypoint(float x, float y, float z, bool separateCount = false)
{
    var (list, place) = (game.New(8), game.New(0xC8));
    FakeGame.At<ulong>(place) = game.Dll + Layout.WaypointType;
    (FakeGame.At<float>(place + 0x98), FakeGame.At<float>(place + 0x9C), FakeGame.At<float>(place + 0xA0)) = (x, y, z);
    FakeGame.At<ulong>(list) = place;
    // The game stores one entry either with its count in the pointer or with a separate count.
    FakeGame.At<ulong>(game.Waypoints) = separateCount ? list : list | 2UL << 56;
    FakeGame.At<uint>(game.Waypoints + 8) = separateCount ? 1u : 0;
}
var positions = new Game(game.Memory, game.Dll);
foreach (var separate in new[] { true, false })
{
    SetWaypoint(-120, 7, 45, separate);
    Check($"waypoint read, separate count {separate}", positions.Waypoint() == (-120, 7, 45), positions.Waypoint());
}
FakeGame.At<ulong>(game.Waypoints) = (FakeGame.At<ulong>(game.Waypoints) & 0xFFFFFFFFFFFF) | 1UL << 56;
Check("removed waypoint", positions.Waypoint() is null);
float X() => Get<float>(game.Matrix + 0x0C);
// Runs the game and the trainer side by side until the landing is over. The world changes after "loads" steps.
(int Steps, float Lowest) Land(Cheat how, float? ground, int loads)
{
    notice = null;
    FakeGame.Ground = null;
    trainer.Run(how);
    var (steps, lowest) = (0, float.MaxValue);
    while (trainer.Teleporting && steps < 3000)
    {
        if (steps == loads) FakeGame.Ground = ground;
        trainer.Tick();
        for (var f = 0; f < 3; f++) game.Frame();
        lowest = Math.Min(lowest, game.Y);
        steps++;
    }
    return (steps, lowest);
}
FakeGame.At<float>(game.Matrix + 0x0C) = 10; game.Y = 50;
SetWaypoint(300, 50, 400);
foreach (var (name, ground, loads) in new[] { ("same height", 49f, 0), ("40 below", 10f, 0), ("roof above", 90f, 0), ("slow loading", 49f, 150) })
{
    FakeGame.At<float>(game.Matrix + 0x0C) = 10; game.Y = 50;
    var (steps, lowest) = Land(waypoint, ground, loads);
    Check($"landing {name}", X() == 300 && game.Y == ground && (ground > 65 || lowest > ground - 6) && notice is null && steps < 700, $"{X()} {game.Y} low {lowest} steps {steps}");
    Check($"landing {name} protection gone", !trainer.Teleporting && Get<byte>(game.Vars + 0x1258 + 8) == 0 && Live(0x1E78) == 3);
}
trainer.Switch(Catalog.Get("god"), true);
FakeGame.At<float>(game.Matrix + 0x0C) = 10; game.Y = 50;
var missing = false;
{
    // No ground at the marker: back to the start, where there is ground.
    notice = null; FakeGame.Ground = null;
    trainer.Run(waypoint);
    for (var i = 0; trainer.Teleporting && i < 3000; i++)
    {
        FakeGame.Ground = X() == 10 ? 50 : null;
        trainer.Tick();
        for (var f = 0; f < 3; f++) game.Frame();
    }
    missing = X() == 10 && game.Y == 50 && notice is not null;
}
Check("no ground goes back", missing, $"{X()} {game.Y} {notice}");
Check("god mode stays on", trainer.IsOn("god") && Get<byte>(game.Vars + 0x1258 + 8) == 1);
trainer.Switch(Catalog.Get("god"), false);
trainer.Run(Catalog.Get("save"));
FakeGame.At<float>(game.Matrix + 0x0C) = 900; game.Y = 5;
Land(Catalog.Get("return"), 49.5f, 0);
Check("return to saved", X() == 10 && game.Y == 49.5f, $"{X()} {game.Y}");
Check("ray tests ran", FakeGame.Rays > 100 && FakeGame.Moves > 5);

// ---- Game speed: native clock ----
var speed = Catalog.Get("speed");
double Rate(bool engine)
{
    var (a, ta) = (game.Time(engine), Stopwatch.GetTimestamp());
    Thread.Sleep(60);
    var (b, tb) = (game.Time(engine), Stopwatch.GetTimestamp());
    return (double)(b - a) / (tb - ta);
}
trainer.Write(speed, 3);
trainer.Switch(speed, true);
Check("speed 3x", Math.Abs(Rate(true) - 3) < 0.05 && Math.Abs(Rate(false) - 3) < 0.05, Rate(true));
trainer.Write(speed, 0.5f);
Check("speed 0.5x", Math.Abs(Rate(true) - 0.5) < 0.02, Rate(true));
var ordered = true;
Parallel.For(0, 8, i =>
{
    long last = 0;
    for (var k = 0; k < 200000; k++) { var t = game.Time(k % 2 == 0); if (t < last) ordered = false; last = t; }
});
Check("clock never goes back on 8 threads", ordered);
var before = game.Time(true);
trainer.Switch(speed, false);
Check("speed off", Math.Abs(Rate(true) - 1) < 0.02 && game.Time(true) > before);

// ---- Closing, and recovering from a forced close ----
trainer.Switch(one, true);
trainer.Switch(Catalog.Get("dayspeed"), true);
trainer.Dispose();
Check("closing restores everything", Snapshot().SequenceEqual(clean) && !trainer.Connected);
Check("clock still runs", Math.Abs(Rate(true) - 1) < 0.02);
trainer = new Trainer();
Connect();
trainer.Write(speed, 4);
trainer.Switch(speed, true);
Check("clock used again", Math.Abs(Rate(true) - 4) < 0.05, Rate(true));
trainer.Switch(one, true);
trainer.Switch(Catalog.Get("save"), true); // not a switch: no effect
trainer.Switch(Catalog.Get("freecraft"), true);
trainer.Switch(inhibitors, true);
trainer = new Trainer(); // forced close: nothing was undone
Connect();
Check("speed reset after forced close", Math.Abs(Rate(true) - 1) < 0.02, Rate(true));
Check("jumps removed after forced close", Get<byte>(game.Dll + Cave.Upgrades[0].Offset) == 0x48 && Get<byte>(game.Dll + Cave.Upgrades[1].Offset + 1) == 5);
foreach (var id in new[] { "freecraft", "maxupgrade", "inhibitors" }) { trainer.Switch(Catalog.Get(id), true); trainer.Switch(Catalog.Get(id), false); }
trainer.Dispose();
Check("clean after forced close", Snapshot().SequenceEqual(clean));

// ---- Menu ----
var file = Path.Combine(Path.GetTempPath(), $"dl2-test-{Environment.ProcessId}", "settings.json");
trainer = new Trainer();
Connect();
var prefs = new Preferences(trainer, file);
long now = 0;
var menu = new Menu(trainer, prefs, () => now);
RowView RowOf(string id) { menu.Select(menu.Pages.First(p => p.Rows.Any(r => r.Cheat.Id == id))); return menu.Page.Rows.First(r => r.Cheat.Id == id); }
Ticks(5);
menu.Move(-1);
Check("wraps to last row", menu.Row == menu.Page.Rows[^1]);
menu.Move(1);
menu.Activate(menu.Row);
Check("menu switches", trainer.IsOn("god") && menu.Row.IsOn && menu.Pages[0].Active == 1 && menu.Message == "God mode on");
menu.Change(menu.Row, 1);
Check("right on an active cheat does nothing", trainer.IsOn("god"));
menu.Change(menu.Row, -1);
Check("left switches off", !trainer.IsOn("god"));
now = 5000; menu.Refresh();
Check("message goes away", menu.Message is null);
menu.Turn(-1);
Check("pages wrap to the inventory", menu.Page == menu.InventoryPage && menu.OnInventory);
menu.Turn(1);
Check("pages wrap forward", menu.Page == menu.Pages[0] && !menu.OnInventory);
menu.Turn(-1); menu.Turn(-1);
Check("items come before adding them", menu.Page == menu.OwnedPage && menu.OnOwned && !menu.OnInventory);
menu.Turn(-1);
Check("the finder comes before the items", menu.Page == menu.FinderPage && menu.OnFinder && !menu.OnOwned);
menu.Turn(-1);
Check("pages wrap", menu.Page.Name == "Progress" && menu.Row == menu.Page.Rows[0]);
var m = RowOf("money");
menu.Select(m);
foreach (var c in "1.2x34") menu.Type(c);
Check("typing digits only", menu.Editing && m.ValueText == "1234");
menu.Erase(); menu.Commit();
Check("typed amount stored", Get<uint>(game.Wallet + 0x38) == 123 && m.ValueText == "123");
menu.Type('9'); menu.CancelEdit();
Check("cancel keeps amount", Get<uint>(game.Wallet + 0x38) == 123 && m.ValueText == "123");
menu.Change(m, 1); menu.Change(m, -1, 10);
Check("amount stops at 0", Get<uint>(game.Wallet + 0x38) == 0);
menu.Change(RowOf("Craft_Rags"), 1);
Check("missing item explained", menu.MessageIsError && menu.Message == "You must own at least 1 first." && RowOf("Craft_Rags").ValueText == "None");
var d = RowOf("defense");
menu.Change(d, 1);
Check("multiplier shown", d.ValueText == "2.5x", d.ValueText);
menu.Type('3'); menu.Type('.'); menu.Type('5'); menu.Move(1);
Check("moving away stores", trainer.Settings["defense"] == 3.5f);
menu.Search("  INHIB map");
Check("search finds", menu.Page.Rows is [{ Cheat.Id: "inhibitors" }] && menu.Row == menu.Page.Rows[0] && menu.Searching && menu.Query == "INHIB map");
menu.Activate(menu.Row);
Check("search result switches", trainer.IsOn("inhibitors") && menu.Row.IsOn && !menu.Searching && menu.Query != "");
menu.Activate(menu.Row);
menu.Search("money");
menu.Type('7'); menu.Search("mon");
Check("searching stores a typed amount", Get<uint>(game.Wallet + 0x38) == 7 && !menu.Editing);
trainer.Write(money, 0);
menu.Search("stamina");
Check("name matches first", menu.Page.Rows.Count >= 2 && menu.Page.Rows.All(r => r.Label.Contains("stamina", StringComparison.OrdinalIgnoreCase)));
menu.Search("xp");
Check("word starts come first", menu.Page.Rows[0].Label.Contains("XP") && menu.Page.Rows.Any(r => r.Label == "Exploration tokens"), menu.Page.Rows[0].Label);
menu.Search("shops");
Check("page name matches", menu.Page.Rows.Count >= Catalog.All.Count(c => c.Page == "Shops"));
menu.Search("zzz");
menu.Move(1); menu.Refresh();
Check("nothing found", menu.Empty && menu.Query == "zzz");
menu.EndSearch();
Check("search ends on the same page", menu.Page == menu.Pages[0] && menu.Row == menu.Page.Rows[0] && menu.Query == "" && !menu.Searching && menu.Page.IsSelected);
menu.Search("god"); menu.Turn(1);
Check("next page ends search", menu.Page == menu.Pages[1] && menu.Query == "" && menu.Pages.Count(p => p.IsSelected) == 1);
menu.Search("god"); menu.Select(menu.Pages[1]);
Check("choosing the page ends search", menu.Page == menu.Pages[1] && menu.Pages.SelectMany(p => p.Rows).Count(r => r.IsSelected) == 1);
Check("hotkey press", menu.Press(Catalog.Get("waypoint")) == ("Teleporting", false));
for (var i = 0; trainer.Teleporting && i < 3000; i++) { FakeGame.Ground = 20; trainer.Tick(); for (var f = 0; f < 3; f++) game.Frame(); }
Check("hotkey amount", menu.Press(money) == ("Old World Money: 999,999", false) && Get<uint>(game.Wallet + 0x38) == 999999);
// Time of day row
var clockRow = RowOf("time");
menu.Select(clockRow);
string Shown(float t) { FakeGame.At<float>(game.Clock + 0x64) = t; menu.Refresh(); return clockRow.ValueText; }
Check("clock shown", Shown((7 * 60 + 5) / 1440f) == "07:05" && clockRow.HasValue, clockRow.ValueText);
Check("every minute shown exactly", Enumerable.Range(0, 1440).All(i => Shown(i / 1440f) == $"{i / 60:00}:{i % 60:00}" && Shown(1 + i / 1440f) == $"{i / 60:00}:{i % 60:00}"));
Check("never 24:00", Shown((float)(86399.9 / 86400)) == "23:59", clockRow.ValueText);
void Enter(string digits) { foreach (var c in digits) menu.Type(c); menu.Commit(); }
foreach (var (typed, text) in new[] { ("730", "07:30"), ("2130", "21:30"), ("7", "07:00"), ("21", "21:00"), ("2137", "21:37"), ("0", "00:00"), ("2359", "23:59") })
{
    FakeGame.At<float>(game.Clock + 0x64) = 0.1f;
    Enter(typed);
    Check($"typing {typed}", clockRow.ValueText == text && menu.Message == $"Time set to {text}" && !menu.MessageIsError, $"{clockRow.ValueText} {menu.Message}");
}
Shown(0.5f);
foreach (var typed in new[] { "2561", "24", "1260" })
{
    Enter(typed);
    Check($"typing {typed} refused", menu.MessageIsError && Get<float>(game.Clock + 0x64) == 0.5f && clockRow.ValueText == "12:00", menu.Message);
}
foreach (var c in "1.23456") menu.Type(c);
Check("time takes 4 digits", menu.Editing && clockRow.ValueText == "1234", clockRow.ValueText);
menu.CancelEdit();
menu.BeginEdit(clockRow); menu.Commit();
Check("empty time changes nothing", Get<float>(game.Clock + 0x64) == 0.5f && clockRow.ValueText == "12:00");
Shown(23.5f / 24);
menu.Change(clockRow, 1);
Check("right past midnight", clockRow.ValueText == "00:30" && Get<float>(game.Clock + 0x64) > 1, clockRow.ValueText);
Shown(0.5f / 24);
menu.Change(clockRow, -1, 10);
Check("left past midnight", clockRow.ValueText == "23:30" && menu.Message == "Time set to 23:30", clockRow.ValueText);
FakeGame.At<ulong>(game.Clock) = 0;
menu.Change(clockRow, 1);
menu.Refresh();
Check("missing clock explained", menu.Message == "The game's clock was not found." && menu.MessageIsError && clockRow.ValueText == "--:--" && !clockRow.HasValue);
FakeGame.At<ulong>(game.Clock) = game.Dll + Layout.DayCycleType;
var noon = RowOf("noon");
menu.Activate(noon);
Check("skip message", menu.Message == "Skipped to noon" && noon.CanHaveHotkey);
menu.BeginCapture(noon); menu.Capture(Hotkey.Parse("Ctrl+F9"));
Check("hotkey on a time action", noon.HotkeyText == "Ctrl+F9" && menu.Press(noon.Cheat) == ("Skipped to noon", false));
Check("old action messages", menu.Press(Catalog.Get("hour")) == ("Skipped ahead 1 hour", false) && menu.Press(Catalog.Get("save")) == ("Location saved", false));
var g = RowOf("god");
menu.BeginCapture(g);
menu.Capture(new Hotkey(0x10));
Check("bad key refused", menu.Capturing && menu.MessageIsError);
menu.Capture(Hotkey.Parse("Num 2"));
Check("hotkey moved", g.HotkeyText == "Num 2" && RowOf("stamina").HotkeyText == "" && menu.Message == "Num 2 was moved here from Infinite stamina", menu.Message);
menu.BeginCapture(RowOf("ammo")); menu.Capture(null);
var other = new Trainer();
var again = new Preferences(other, file);
Check("preferences saved", again.Hotkeys["god"] == new Hotkey(0x62) && !again.Hotkeys.ContainsKey("stamina") && !again.Hotkeys.ContainsKey("ammo") && other.Settings["defense"] == 3.5f);
Check("sounds on by default", again.Sounds);
again.SetSounds(false);
Check("sounds setting saved", !new Preferences(new Trainer(), file).Sounds);

// ---- Cheats that were on come back ----
trainer.Dispose();
Check("closing keeps the remembered cheats", Snapshot().SequenceEqual(clean));
File.Delete(file);
Trainer Next(out Preferences p, out Menu m, out Restore r)
{
    trainer = new Trainer();
    (p, r) = (new Preferences(trainer, file), null!);
    (m, r) = (new Menu(trainer, p), new Restore(trainer, p));
    return trainer;
}
(string Text, bool Error)? Seconds(Restore r, int n) { for (var i = 0; i < n; i++) if (r.Tick() is { } said) return said; return null; }
Next(out var kept, out var keptMenu, out var restore);
Check("nothing to restore while the game is closed", Seconds(restore, 100) is null);
Connect();
Check("nothing remembered says nothing", Seconds(restore, 100) is null);
foreach (var id in new[] { "god", "uv", "maxupgrade", "defense" }) keptMenu.Press(Catalog.Get(id));
keptMenu.Press(Catalog.Get("uv"));
trainer.Dispose();
Next(out kept, out keptMenu, out restore);
Check("cheats saved", kept.Enabled.SetEquals(["god", "blueprints", "maxupgrade", "defense"]), string.Join(" ", kept.Enabled));
Connect();
Check("waits for the save to settle", Seconds(restore, Restore.Settle - 1) is null && !trainer.IsOn("god"));
Check("cheats restored", Seconds(restore, 1) == ("4 cheats are on again", false) && kept.Enabled.All(trainer.IsOn) && !trainer.IsOn("uv"));
keptMenu.Press(Catalog.Get("god"));
Check("restored only once", Seconds(restore, 100) is null && !trainer.IsOn("god"));
keptMenu.Press(Catalog.Get("blueprints"));
Check("switching off forgets what needs it", kept.Enabled.SetEquals(["defense"]), string.Join(" ", kept.Enabled));
keptMenu.Press(Catalog.Get("dayspeed"));
trainer.Dispose();
Connect();
Check("restored after the game restarts", Seconds(restore, Restore.Settle) == ("2 cheats are on again", false) && trainer.IsOn("defense"));
trainer.Dispose();
Next(out kept, out keptMenu, out restore);
Connect();
FakeGame.At<ulong>(game.Clock) = 0;
Check("keeps trying", Seconds(restore, Restore.Settle + 5) is null && trainer.IsOn("defense") && !trainer.IsOn("dayspeed"));
keptMenu.Press(Catalog.Get("god"));
Check("a waiting cheat stays remembered", kept.Enabled.SetEquals(["god", "defense", "dayspeed"]));
var gaveUp = Seconds(restore, 100);
Check("gives up with a message", gaveUp == ("Could not switch back on: Day and night speed", true) && kept.Enabled.Contains("dayspeed"), gaveUp);
FakeGame.At<ulong>(game.Clock) = game.Dll + Layout.DayCycleType;
kept.SetRemember(false);
keptMenu.Press(Catalog.Get("uv"));
kept = new Preferences(new Trainer(), file);
Check("not remembered when switched off", !kept.Remember && kept.Enabled.Count == 0);
trainer.Dispose();
Next(out kept, out keptMenu, out restore);
Connect();
keptMenu.Press(Catalog.Get("god"));
kept.SetRemember(true);
Check("remembering again takes what is on now", new Preferences(new Trainer(), file) is { Remember: true } p2 && p2.Enabled.SetEquals(["god"]));
trainer.Dispose();
Check("clean after restoring", Snapshot().SequenceEqual(clean));
File.WriteAllText(file, "{ \"On\": [\"god\", \"gone\", \"money\"] }");
Check("unknown cheats ignored", new Preferences(new Trainer(), file).Enabled.SetEquals(["god"]));

File.WriteAllText(file, "{ \"Values\": {}, \"Hotkeys\": {} }");
Check("older file remembers nothing yet", new Preferences(new Trainer(), file) is { Remember: true, Enabled.Count: 0 });
Check("older file keeps sounds on", new Preferences(new Trainer(), file).Sounds);
File.WriteAllText(file, "{ broken");
Check("damaged file ignored", new Preferences(new Trainer(), file).Hotkeys["god"] == new Hotkey(0x61));
Directory.Delete(Path.GetDirectoryName(file)!, true);
trainer.Dispose();
menu.Refresh();
menu.Activate(g);
Check("closed game explained", menu.Message == "Start Dying Light 2 first." && !menu.Ready);
foreach (var c in Catalog.All.Where(c => c.Hotkey is not null)) Check($"hotkey {c.Hotkey}", Hotkey.Parse(c.Hotkey)?.ToString() == c.Hotkey);

// ---- Catalogue ----
Check("ids unique", Catalog.All.Select(c => c.Id).Distinct().Count() == Catalog.All.Count);
var keys = Catalog.All.Where(c => c.Hotkey is not null).Select(c => c.Hotkey).ToList();
Check("hotkeys unique", keys.Distinct().Count() == keys.Count && keys.Count == 30, keys.Count);
Check("every page has rows", Catalog.Pages.All(p => Catalog.All.Any(c => c.Page == p)) && Catalog.All.All(c => Catalog.Pages.Contains(c.Page)));

// ---- Adding items ----
PackTests.Run(Check);
PackMenuTests.Run(Check);
OwnedTests.Run(Check);
RemovalTests.Run(Check);
FinderTests.Run(Check);
GiveTests.Run(Check);
QuickGiveTests.Run(Check);

Console.WriteLine($"{passed} passed, {failures} failed");
return failures == 0 ? 0 : 1;

