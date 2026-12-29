namespace DL2Trainer.Core;

/// <summary>One row of the menu: a switch, a number, a switch with a number, or an action.</summary>
public sealed record Cheat(string Id, string Page, string Label)
{
    internal Action<Trainer>? On { get; init; }
    internal Action<Trainer>? Off { get; init; }
    internal Action<Trainer>? Action { get; init; }
    /// <summary>The player variables this cheat holds, if it works that way.</summary>
    internal Func<Trainer, Lock[]>? Locks { get; init; }
    public bool IsSwitch => On is not null;
    public bool IsAction => Action is not null;
    /// <summary>Text on the button of an action.</summary>
    public string Verb { get; init; } = "Go";
    public bool IsNumber => Setting is not null || Whole || Clock;
    /// <summary>The number is the time of day in hours, shown and typed as a clock.</summary>
    public bool Clock { get; init; }
    /// <summary>Text to show after an action ran.</summary>
    public string Done { get; init; } = "Teleporting";

    /// <summary>Name of the user setting behind the number, for multipliers.</summary>
    public string? Setting { get; init; }
    public float Default { get; init; }
    /// <summary>The game's name of the item whose count this is, or "money".</summary>
    public string? Item { get; init; }
    public (int Id, string Name)? Agent { get; init; }
    public bool Whole => Item is not null || Agent is not null;
    public float Step { get; init; } = 1;
    public float Low { get; init; }
    public float High { get; init; } = 999999;

    /// <summary>Another cheat that has to be on for this one.</summary>
    public string? Needs { get; init; }
    /// <summary>Default hotkey, such as "Ctrl+Num 1".</summary>
    public string? Hotkey { get; init; }
    /// <summary>What the hotkey sets the number to.</summary>
    public float? HotkeyValue { get; init; }
    public string? Hint { get; init; }
    /// <summary>Close the overlay after running it.</summary>
    public bool Closes { get; init; }
}

public static class Catalog
{
    public static readonly string[] Pages = ["Player", "Combat", "Movement", "Crafting", "World", "Shops", "Materials", "Progress"];
    public static IReadOnlyList<Cheat> All { get; } = [.. Build()];
    private static readonly Dictionary<string, Cheat> ById = All.ToDictionary(c => c.Id);
    public static Cheat Get(string id) => ById[id];

    private static Lock F(uint offset, float value) => new(offset, VarKind.Float, _ => value);
    private static Lock B(uint offset) => new(offset, VarKind.Bool, _ => 1);
    private static Lock Dynamic(uint offset, Func<float, float> value) => new(offset, VarKind.Float, value);

    private static Cheat Vars(string id, string page, string label, params Lock[] locks) => Vars(id, page, label, _ => locks);
    private static Cheat Vars(string id, string page, string label, Func<Trainer, Lock[]> locks) =>
        new(id, page, label) { On = t => t.Lock(id, locks(t)), Off = t => t.Unlock(id), Locks = locks };
    private static Cheat Code(string id, string page, string label, params string[] patches) =>
        new(id, page, label) { On = t => t.Patch(id, patches), Off = t => t.Unpatch(id) };
    private static Cheat Amount(string page, string label, string item, float step, float high = 999999) =>
        new(item, page, label) { Item = item, Step = step, High = high };
    private static Cheat AgentXp(string label, int id, string name) =>
        new("agent" + id, "Progress", label) { Agent = (id, name), Step = 1000 };
    private static Func<Trainer, Lock[]> Times(string setting, params uint[] offsets) =>
        t => [.. offsets.Select(o => Dynamic(o, original => original * t.Settings[setting]))];

    private static IEnumerable<Cheat> Build()
    {
        const string player = "Player", combat = "Combat", move = "Movement", craft = "Crafting", world = "World", shops = "Shops", parts = "Materials", progress = "Progress";

        yield return Vars("god", player, "God mode", B(0x1258)) with { Hotkey = "Num 1" };
        yield return Vars("stamina", player, "Infinite stamina", B(0x3348), B(0x6570)) with { Hotkey = "Num 2" };
        yield return Vars("oxygen", player, "Infinite oxygen", B(0xCC58));
        yield return Vars("immunity", player, "Freeze immunity timer", B(0x6D8)) with { Hotkey = "Num 3" };
        yield return Vars("defense", player, "Defense", t => [Dynamic(0xCFF8, _ => 1 / t.Settings["defense"] - 1)])
            with { Setting = "defense", Default = 2, Step = 0.5f, Low = 1, High = 1000, Hotkey = "Num +" };
        yield return Vars("stealth", player, "Stealth mode", B(0x1248)) with { Hotkey = "Alt+Num 8" };
        yield return Code("chase", player, "No chases", "chase");
        yield return Vars("grab", player, "Enemies cannot grab you", B(0x11D8));
        yield return Vars("knockdown", player, "Knockdown immunity", B(0x35B8));
        yield return Vars("toxin", player, "Toxin immunity", B(0xA070));

        // The all-damage bonus is added to 1, so 2x damage is a bonus of 1.
        static Lock[] Damage(Trainer t) => [Dynamic(0xD010, _ => t.IsOn("onehit") ? 10000 : t.Settings["damage"] - 1)];
        yield return Vars("onehit", combat, "One hit kill", Damage) with { Hotkey = "Num 0" };
        yield return Vars("damage", combat, "Damage", Damage)
            with { Setting = "damage", Default = 2, Step = 0.5f, High = 1000, Hotkey = "Num ." };
        yield return Vars("staggering", combat, "Super stamina damage", F(0x9710, 100), F(0x92C0, 100)) with { Hotkey = "Num 9" };
        yield return Code("finisher", combat, "Easy finishers", "finisher");
        yield return Vars("durability", combat, "Weapons do not lose durability", F(0xD700, 1), F(0x7760, 0), F(0xA4E0, 0)) with { Hotkey = "Num 4" };
        yield return Vars("ammo", combat, "Infinite ammo, arrows, bolts",
            B(0x2110), B(0x2168), B(0x21C0), B(0x2248), B(0x2258), B(0x9FF0), F(0xD688, 1), F(0xD6B8, 1), F(0xD6D0, 1)) with { Hotkey = "Alt+Num 1" };
        yield return Vars("throwables", combat, "Infinite throwables", F(0xD6E8, 1));
        yield return Vars("reload", combat, "Instant reload", F(0x20F8, 0.05f), F(0x2150, 0.05f), F(0x21A8, 0.05f), F(0x2230, 0.05f)) with { Hotkey = "Alt+Num 2" };
        yield return Code("noreload", combat, "No reload", "magazine") with { Hint = "Shots use up your ammo, but the magazine stays loaded until it runs out" };
        yield return Vars("accuracy", combat, "Super accuracy",
            F(0x20C8, 0.01f), F(0x2120, 0.01f), F(0x2178, 0.01f), F(0x2200, 0.01f), F(0x21D0, 0.01f), F(0x21E8, 0.01f), F(0xD00, 0.01f), F(0xAC0, 0.01f),
            F(0xF0, 0), F(0xC0, 0), F(0x138, 0), F(0x7A68, 0)) with { Hotkey = "Alt+Num 3" };
        yield return Vars("recoil", combat, "No recoil", F(0x20E0, 0), F(0x2138, 0), F(0x2190, 0), F(0x2218, 0), F(0xD30, 0)) with { Hotkey = "Alt+Num 4" };

        yield return Vars("sprint", move, "Sprint speed", Times("sprint", 0x4240))
            with { Setting = "sprint", Default = 2, Step = 0.25f, Low = 0.25f, High = 10, Hotkey = "Alt+Num 6" };
        yield return Vars("jump", move, "Jump height", t => [.. Times("jump", 0x3098, 0x30E0, 0x30B0)(t), F(0x9278, 1)])
            with { Setting = "jump", Default = 2, Step = 0.25f, Low = 0.25f, High = 20, Hotkey = "Alt+Num 7", Hint = "Also removes fall damage" };
        yield return new Cheat("speed", move, "Game speed")
        {
            On = t => t.Speed(t.Settings["speed"]), Off = t => t.Speed(1),
            Setting = "speed", Default = 2, Step = 0.1f, Low = 0.1f, High = 10, Hotkey = "Num 8",
        };
        yield return Vars("gadgets", move, "No hook or glider cooldown", F(0x7948, 0), F(0x29C0, 0.25f));
        yield return new Cheat("waypoint", move, "Teleport to waypoint")
        { Action = t => t.ToWaypoint(), Closes = true, Hotkey = "Ctrl+Num -", Hint = "Place a waypoint on the map first" };
        yield return new Cheat("save", move, "Save this location") { Action = t => t.SaveLocation(), Verb = "Save", Done = "Location saved", Hotkey = "Ctrl+Num ." };
        yield return new Cheat("return", move, "Return to saved location") { Action = t => t.ReturnToSaved(), Closes = true, Hotkey = "Ctrl+Num +" };

        yield return Code("freecraft", craft, "Free crafting", "craftCount", "craftConsume") with { Hotkey = "Num 6" };
        yield return Code("materials", craft, "Infinite crafting materials", "craftConsume") with { Hotkey = "Num 5" };
        yield return Code("blueprints", craft, "Free blueprint upgrades", "upgradeMenu", "upgradeCheck", "upgradePay", "upgradePayHub", "upgradePayShop")
            with { Hint = "Upgrades are permanent" };
        yield return new Cheat("maxupgrade", craft, "One click upgrades to max")
        { On = t => t.Upgrades(true), Off = t => t.Upgrades(false), Needs = "blueprints", Hint = "Also turns on free blueprint upgrades" };

        yield return new Cheat("freeze", world, "Freeze time of day") { On = t => t.Freeze(true), Off = t => t.Freeze(false), Hotkey = "Ctrl+Num 9" };
        yield return new Cheat("hour", world, "Skip ahead 1 hour") { Action = t => t.AddHour(), Verb = "Skip", Done = "Skipped ahead 1 hour", Hotkey = "Ctrl+Num 0" };
        yield return new Cheat("time", world, "Time of day") { Clock = true, Hint = "An earlier hour is on the next day" };
        foreach (var (name, hour) in new[] { ("morning", 9), ("noon", 12), ("evening", 19), ("night", 21), ("midnight", 0) })
            yield return new Cheat(name, world, $"Skip to {name}") { Action = t => t.SetTime(hour / 24f), Done = $"Skipped to {name}" };
        yield return new Cheat("dayspeed", world, "Day and night speed")
        {
            On = t => t.DaySpeed(true), Off = t => t.DaySpeed(false), Setting = "dayspeed", Default = 2, Step = 0.25f, Low = 0.25f, High = 100,
            Hint = "Changes only how fast the time of day passes",
        };
        yield return Code("quest", world, "Freeze quest timers", "questTimer");
        yield return Code("challenge", world, "Freeze challenge timer", "challengeTimer") with { Hotkey = "Alt+Num 5" };
        yield return Code("lockpick", world, "Easy lockpicking", "lockpick");
        yield return Code("safe", world, "Open safes without the code", "safe") with { Hint = "Interact with a safe and it opens by itself" };
        yield return new Cheat("inhibitors", world, "Show all inhibitors on the map")
        {
            On = t => t.ShowInhibitors(true), Off = t => t.ShowInhibitors(false), Hint = "All that are available in your save and not picked up"
        };
        yield return Vars("search", world, "Fast searching", F(0x5C20, 0.01f));
        yield return Code("uv", world, "Infinite UV flashlight", "uvLight");
        yield return Vars("cables", world, "Long power cables", F(0xD60, 1000));

        yield return Amount(shops, "Old World Money", "money", 1000, 999999999) with { Hotkey = "Ctrl+Num 1", HotkeyValue = 999999 };
        yield return Code("freeshop", shops, "Purchases cost no money", "moneyCost");
        yield return Code("freeagents", shops, "Agent shops are free", "agentCost");
        yield return Vars("buy", shops, "Buy price", Times("buy", 0x33A0)) with { Setting = "buy", Default = 0.1f, Step = 0.1f, Low = 0.001f, High = 100 };
        yield return Vars("sell", shops, "Sell price", Times("sell", 0x33B8)) with { Setting = "sell", Default = 2, Step = 0.5f, High = 100 };
        yield return Amount(shops, "Hunter tokens", "Token_HuntersToken", 100) with { Hotkey = "Ctrl+Num 4", HotkeyValue = 50000 };
        yield return Amount(shops, "Mutation samples", "Token_MutationSamples", 100) with { Hotkey = "Ctrl+Num 5", HotkeyValue = 50000 };
        yield return Amount(shops, "Nightrunner tokens", "Token_NightrunnerToken", 100);
        yield return Amount(shops, "Exploration tokens", "Token_Exploration", 100);
        yield return Amount(shops, "Peacekeeper tokens", "Token_Peacekeepers", 100);
        yield return Amount(shops, "Scavenger tokens", "Token_Scavengers", 100);
        yield return Amount(shops, "Opera tokens", "Token_OperaToken", 100);
        yield return Amount(shops, "Tower Raid currency", "Token_TowerRaid_Currency", 100);

        foreach (var (label, item) in new[]
        {
            ("Scrap", "Craft_Scrap"), ("Rags", "Craft_Rags"), ("Resin", "Craft_Resin"), ("Pigments", "Craft_Pigments"), ("Feathers", "Craft_Feathers"),
            ("Blades", "Craft_Blades"), ("Battery", "Craft_Battery"), ("Electrical parts", "Craft_Electrical_Parts"), ("Wiring", "Craft_Wiring"),
            ("Weights", "Craft_Weights"), ("Alcohol", "Craft_Alcohol"), ("Oxidizer", "Craft_Oxidizer"), ("Accelerant", "Craft_Accelerant"),
            ("Leather", "Craft_Leather"), ("Container", "Craft_Container"), ("Cleaning supplies", "Craft_Cleaning_Supplies"), ("Honey", "Plant_Honey"),
            ("Chamomile", "Plant_Chamomile"), ("Lavender", "Plant_Lavender"), ("Poppy", "Plant_Poppy"), ("Cordyceps", "Plant_Cordyceps"),
            ("Recluse", "Plant_Recluse"), ("Lockpicks", "LockpickItem"), ("Infected trophy tier 1", "KeyCraft_SpecialInfected_Token_T1"),
            ("Infected trophy tier 2", "KeyCraft_SpecialInfected_Token_T2"), ("Infected trophy tier 3", "KeyCraft_SpecialInfected_Token_T3"),
        }) yield return Amount(parts, label, item, 10);

        static Lock[] Xp(Trainer t) => [Dynamic(0xA098, _ => t.IsOn("hugexp") ? 100 : t.Settings["xp"])];
        yield return Vars("hugexp", progress, "Huge XP (x100)", Xp) with { Hotkey = "Ctrl+Num 6" };
        yield return Vars("xp", progress, "XP", Xp) with { Setting = "xp", Default = 2, Step = 0.5f, High = 1000, Hotkey = "Ctrl+Num 7" };
        yield return Vars("nightxp", progress, "Night XP", t => [Dynamic(0xA0B0, _ => t.Settings["nightxp"])])
            with { Setting = "nightxp", Default = 2, Step = 0.5f, High = 1000 };
        yield return Vars("reputation", progress, "Agent reputation", Times("reputation", 0xE1C8))
            with { Setting = "reputation", Default = 5, High = 1000, Hotkey = "Ctrl+Num 8" };
        yield return Code("skills", progress, "Free skill points", "skillCost") with { Hint = "Skills you buy are permanent" };
        yield return AgentXp("Nightrunner agent XP", 0, "&Agent_Nightrunner&");
        yield return AgentXp("Chapter 2 agent XP", 1, "&Agent_Chapter2&");
        yield return AgentXp("Chapter 3 agent XP", 2, "&Agent_Chapter3&");
        yield return AgentXp("Co-op agent XP", 3, "&Agent_CoopMission&");
        yield return AgentXp("Raid hub agent XP", 20, "&Agent_OnlineVendorPrimary1&");
        yield return AgentXp("Raid hub second agent XP", 22, "&Agent_OnlineVendorSecondary1&");
        yield return AgentXp("Community maps agent XP", 31, "&UgcVendor1_name&");
    }
}
