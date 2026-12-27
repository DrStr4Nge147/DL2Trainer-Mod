using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The quick give box without drawing.</summary>
internal static class QuickGiveTests
{
    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("quick " + name, ok, detail);

        var game = new FakeGame();
        game.AddContainers();
        var entries = new List<ulong> { game.Definition("Zero", 0) };
        entries.Add(game.Kind(game.Definition("Craftplan_Medkit", entries.Count, type: Layout.BlueprintType), 1, false));
        foreach (var code in new[] { "Medkit", "Medkit_big", "Lockpick" })
            entries.Add(game.Kind(game.Definition(code, entries.Count, type: 0x2757B78), 100, false));
        game.SetCatalog(entries);

        using var trainer = new Trainer();
        var given = new List<(string Code, int Count)>();
        string? refusal = null;
        var quick = new QuickGive(trainer, (d, n) =>
        {
            if (refusal is not null) throw new TrainerException(refusal);
            given.Add((d.Code, n));
        });
        var closed = 0;
        quick.CloseRequested += () => closed++;

        quick.Open();
        Check("not connected", quick.IsOpen && quick.Message == "Start Dying Light 2 first." && quick.MessageIsError, quick.Message);
        quick.Query = "med";
        quick.Give();
        Check("nothing without the game", quick.Results.Count == 0 && given.Count == 0 && closed == 0 && quick.IsOpen);
        trainer.Connect(game.Memory, game.Dll, game.Engine);
        quick.Open();
        Check("no save", quick.Message == "Load your save first." && quick.Results.Count == 0, quick.Message);
        Check("no hint under an error", quick.Hint == "", quick.Hint);

        game.Variable(0x3348, VarKind.Bool, 0);
        for (var i = 0; i < 10; i++) trainer.Tick();
        quick.Open();
        Check("empty until typed", quick.Message == "" && quick.Query == "" && quick.Quantity.Value == "1" && quick.Results.Count == 0 && quick.Selected is null, quick.Message);
        const string hint = "Items go to your backpack. For blueprints, start with bp, for example: bp medkit";
        Check("hint when opened", quick.Hint == hint, quick.Hint);
        var told = 0;
        quick.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(QuickGive.Hint)) told++; };
        quick.Query = "m";
        Check("no hint while typing", quick.Hint == "" && told > 0, quick.Hint);
        told = 0;
        quick.Query = "";
        Check("hint back when cleared", quick.Hint == hint && told > 0, quick.Hint);
        quick.Give();
        quick.Query = "  ";
        quick.Give();
        Check("enter without a search", quick.Results.Count == 0 && given.Count == 0 && closed == 0);
        quick.Query = "zzz";
        quick.Give();
        Check("no match", quick.Message == "No matches" && !quick.MessageIsError && quick.Selected is null && given.Count == 0 && closed == 0, quick.Message);

        quick.Query = "med";
        Check("search", quick.Results.Select(d => d.Code).SequenceEqual(["Medkit", "Medkit_big"]) && quick.Selected?.Code == "Medkit" && quick.Message == "");
        quick.Query = "bp med";
        Check("bp searches blueprints only", quick.Results.Select(d => d.Code).SequenceEqual(["Craftplan_Medkit"]) && quick.Results[0].Detail == "Blueprint");
        quick.Query = "med";
        quick.Move(1); quick.Move(1);
        Check("arrows", quick.Selected?.Code == "Medkit_big");
        quick.Selected = null;
        Check("selection is kept", quick.Selected?.Code == "Medkit_big");

        foreach (var bad in new[] { "0", "-1", "10000", "many", "" })
        {
            quick.Quantity.Value = bad;
            quick.Give();
            Check($"quantity '{bad}' refused", quick.Quantity.IsInvalid && quick.Message == "Quantity must be a whole number from 1 to 9,999." && given.Count == 0 && closed == 0, quick.Message);
        }
        quick.Quantity.Value = " 9999 ";
        Check("new number clears the message", quick.Message == "" && !quick.Quantity.IsInvalid);

        refusal = "The last item is still being added.";
        quick.Give();
        Check("busy stays open", quick.IsOpen && quick.Message == refusal && quick.MessageIsError && closed == 0, quick.Message);
        refusal = null;
        quick.Give();
        Check("gives and asks to close", given.SequenceEqual([("Medkit_big", 9999)]) && closed == 1 && !quick.IsOpen);
        quick.Give();
        Check("gives once", given.Count == 1 && closed == 1);

        quick.Open();
        Check("reopened fresh", quick.IsOpen && quick.Query == "" && quick.Quantity.Value == "1" && quick.Results.Count == 0 && quick.Message == "");

        quick.Watch();
        Check("stays while connected", quick.IsOpen && closed == 1);
        trainer.Dispose();
        quick.Watch();
        Check("closes when the game is lost", !quick.IsOpen && closed == 2);

        Search(Check);
        Labels(Check);
        Variants(Check);
    }

    /// <summary>What tells apart entries of one name, and how they are listed and found.</summary>
    private static void Variants(Action<string, bool, object?> check)
    {
        static PackDefinition Entry(int index, string code, string title, string type) => new((ulong)index, index, code, title) { Type = type };
        List<PackDefinition> Label(string type, string title, params string[] codes) =>
            PackVariant.Label([.. codes.Select((code, i) => Entry(i + 1, code, title, type))]);
        void Are(string name, string expected, params string[] codes)
        {
            var found = string.Join(" | ", Label("Item", "Same", codes).Select(d => d.Variant));
            check("quick variant " + name, found == expected, found);
        }

        Are("upgrades", "Base | Upgrade 1 | Upgrade 3, Nightrunner | Base, Nightrunner", "UV_Flare", "UV_Flare_Upgrade1", "UV_Flare_Upgrade3_Nightrunner", "UV_Flare_Nightrunner");
        Are("ranks", "Rank 12 | Rank 12, Dukes | Rank 12, Renegades", "wpn_mace_r12", "wpn_mace_r12_dukes", "wpn_mace_r12_renegades");
        Are("tiers", "Tier 1 | Tier 3", "Thrown_Spear_t1", "Thrown_Spear_t3");
        Are("outfit qualities", "Tier 2, Common | Tier 2, Unique | Tier 2, Artifact", "Outfitset_X_Tier2_White", "Outfitset_X_Tier2_Violet", "Outfitset_X_Tier2_Orange");
        Are("colours elsewhere", "Orange | Blue", "Paint_Orange", "Paint_Blue");
        Are("shaft and tip", "Upgrade 1, Shaft | Upgrade 1, Tip", "Mod_Random_Upgrade1_SHAFT", "Mod_Random_Upgrade1_TIP");
        Are("sizes", "Base | Medium | Large", "Ammo_Pistol", "Medium_Ammo_Pistol", "Large_Ammo_Pistol");
        Are("small ones", "Small, Base | Small, Upgrade 4 | Small, Base, TR", "Medkit_Small", "Medkit_Small_Upgrade4", "Medkit_Small_TR");
        Are("unknown words as written", "Base | IALR, HairTrigger | Challenge", "Weapon_Firearm_Pistol", "IALR_Pistol_HairTrigger", "Weapon_Firearm_Pistol_Challenge");
        Are("unclear numbers as written", "R1 | R2", "Paint_c_R1", "Paint_c_R2");
        Are("whole ID at worst", "a_x | x_a", "a_x", "x_a");

        var alone = Label("Medkit", "Military Medkit", "Medkit_Large").Concat(Label("Weapon", "Axe", "wpn_axe_r3")).Select(d => d.Variant).ToArray();
        check("quick variant size alone, nothing else", alone.SequenceEqual(["Large", ""]), string.Join('|', alone));
        var apart = PackVariant.Label([Entry(1, "a_Upgrade1", "Bar", "Throwable"), Entry(2, "b", "Bar", "Blueprint"), Entry(3, "c_t1", "c_t1", "Item")]);
        check("quick variant only within type and name", apart.All(d => d.Variant == ""), string.Join('|', apart.Select(d => d.Variant)));

        PackDefinition[] entries =
        [
            .. PackVariant.Label(
            [
                Entry(1, "UV_Flare_Upgrade8", "UV Bar", "Throwable"),
                Entry(2, "Medkit_Large", "Military Medkit", "Medkit"),
                Entry(3, "UV_Flare_Nightrunner", "UV Bar", "Throwable"),
                Entry(4, "UV_Flare_Upgrade2", "UV Bar", "Throwable"),
                Entry(5, "UV_Flare", "UV Bar", "Throwable"),
                Entry(6, "wpn_mace_r10", "Bolted Mace", "Weapon"),
                Entry(7, "wpn_mace_r2", "Bolted Mace", "Weapon"),
                Entry(8, "wpn_mace_r12_dukes", "Bolted Mace", "Weapon"),
            ]),
        ];
        var picker = new PackPicker(entries, _ => { }, PickerPlans.Hidden);
        void Is(string name, string query, string expected)
        {
            picker.Query = query;
            var found = string.Join(' ', picker.Results.Select(d => d.Index));
            check("quick variant " + name, found == expected, found);
        }
        Is("natural order", "", "5 4 1 3 2 7 6 8");
        Is("search upgrade", "uv bar upgrade 8", "1");
        Is("search rank", "mace rank 12", "8");
        Is("search size", "medkit large", "2");
        var named = new PackPicker([.. entries, Entry(9, "large_medkit", "Spare", "Item")], _ => { }, PickerPlans.Hidden) { Query = "medkit large" };
        check("quick variant counts as name", named.Results.Select(d => d.Index).SequenceEqual([2, 9]), named.Results.Count);
        var third = entries.First(d => d.Index == 4);
        check("quick variant full name", third.FullName == "UV Bar (Upgrade 2)" && third.Spoken == "UV Bar, Upgrade 2", third.FullName);
    }

    /// <summary>Ranking, types and the bp prefix, on entries with names of their own.</summary>
    private static void Search(Action<string, bool, object?> check)
    {
        static PackDefinition Entry(int index, string code, string title, string? type) => new((ulong)index, index, code, title) { Type = type };
        PackDefinition[] entries =
        [
            Entry(1, "Craftplan_Axe", "Axe", "Blueprint"),
            Entry(2, "axe_skin", "Camo", "Charm"),
            Entry(3, "w_2", "Waxed Rope", "Item"),
            Entry(4, "w_3", "Old Axe", "Weapon"),
            Entry(5, "w_4", "Axe of Hakon", "Weapon"),
            Entry(6, "w_5", "Axehead", "Weapon"),
            Entry(7, "Craftplan_Bow", "Bow", "Blueprint"),
            Entry(8, "bpm_1", "Bpm Meter", "Item"),
            Entry(9, "w_6", "Sharp Waxe", "Weapon"),
        ];
        PackPicker Make(PickerPlans plans) => new(entries, _ => { }, plans);
        string Found(PackPicker picker, string query)
        {
            picker.Query = query;
            return string.Join(' ', picker.Results.Select(d => d.Index));
        }
        void Is(PackPicker picker, string name, string query, string expected)
        {
            var found = Found(picker, query);
            check("quick " + name, found == expected, found);
        }

        var (quick, add) = (Make(PickerPlans.Hidden), Make(PickerPlans.Last));
        Is(quick, "ranked", "axe", "5 6 4 3 9 2");
        Is(quick, "every word must match", "axe hakon", "5");
        Is(quick, "words start words", "hak axe", "5");
        Is(quick, "empty keeps catalog order", "", "2 3 4 5 6 8 9");
        Is(add, "blueprints last", "axe", "5 6 4 3 9 2 1");
        Is(add, "blueprints last when empty", "", "2 3 4 5 6 8 9 1 7");
        Is(quick, "bp alone", "bp", "1 7");
        Is(quick, "BP with words", "BP ax", "1");
        Is(add, "bp on the page", "bP bow", "7");
        Is(quick, "bpm is not the prefix", "bpm", "8");
        Is(quick, "bp later is a word", "meter bp", "8");
        Is(quick, "type search", "weapon", "4 5 6 9");
        Is(quick, "name before type", "item", "3 8");
        Is(quick, "ID search", "w_4", "5");
        var unnamed = new PackPicker([Entry(1, "Medkit_Test", "Medkit_Test", "Medkit"), Entry(2, "m_1", "Military Medkit", "Medkit")], _ => { }, PickerPlans.Hidden);
        Is(unnamed, "entries without a name come last", "medkit", "2 1");
    }

    private static void Labels(Action<string, bool, object?> check)
    {
        void Is(string kind, int category, string code, string expected, string title = "")
        {
            var label = PackTypeLabel.Of(kind, category, new PackDefinition(1, 1, code, title));
            check($"quick type of {code}", label == expected, label);
        }
        Is("Melee", 13, "wpn_axe", "Weapon");
        Is("Melee", 57, "RopeHook", "Grappling hook");
        Is("Melee", 10, "Melee_Leg", "Item");
        Is("Firearm", 41, "wpn_bow", "Bow");
        Is("Firearm", 43, "basic_crossbow_01", "Crossbow");
        Is("Firearm", 43, "firearm_rifle_bd", "Crossbow", "PK Crossbow");
        Is("Firearm", 43, "WaterCannon", "Gun");
        Is("Outfit part", 161, "Mask", "Outfit");
        Is("Throwable", 58, "Parachute", "Paraglider");
        Is("Medkit", 2, "Medkit_Small", "Medkit");
        Is("Medkit", 2, "Bottle_Wine", "Consumable");
        Is("Medkit", 133, "PaperSheet", "Item");
        Is("Craft part", 6, "charm_dogtag", "Charm");
        Is("Craft part", 6, "DamageMod", "Mod");
        Is("Inventory item", 5, "Craft_Rags", "Material");
        Is("Inventory item", 5, "Valuable_Vodka", "Valuable");
        Is("Inventory item", 9, "Quest_Cheers", "Quest item");
        Is("Inventory item", 58, "Bicycle", "Item");
        Is("Ammo", 4, "Ammo_Arrow", "Ammo");
        Is("Inventory item", 5, "Craftplan_Odd", "Blueprint");
        Is("Blueprint", 67, "Anything", "Blueprint");
    }
}
