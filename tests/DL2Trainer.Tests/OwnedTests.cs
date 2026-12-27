using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>What the player has: reading it, changing it, and refusing to.</summary>
internal static class OwnedTests
{
    private const uint Exotic = 6 << 10;

    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("owned " + name, ok, detail);
        static string? Fails(Action a) { try { a(); return null; } catch (TrainerException e) { return e.Message; } }

        var game = new FakeGame();
        game.AddOwned();
        var memory = new Unreliable(game.Memory);
        var reader = new Game(memory, game.Dll);
        var owned = new Owned(reader, new Pack(reader, new Language((string?)null)));
        IReadOnlyList<OwnedItem> Backpack() => owned.Read(OwnedPlace.Backpack);
        OwnedItem Get(string code, OwnedPlace place = OwnedPlace.Backpack) => owned.Read(place).Single(i => i.Code == code);
        ulong List(OwnedKind kind, OwnedPlace place = OwnedPlace.Backpack) => game.ListOf(place, kind);

        // ---- Reading ----
        Check("empty", Backpack().Count == 0 && owned.Read(OwnedPlace.Storage).Count == 0);

        var medkit = game.StackDefinition("Medkit_Small", 999, 1);
        var (axe, bow) = (game.WeaponDefinition("Axe", 120, 9), game.WeaponDefinition("Hammer", 120, 0));
        var stack = game.OwnedThing(medkit, 70);
        var good = game.OwnedThing(axe, 1, 326.4f, Exotic, game.Modification(1, 150));
        var plain = game.OwnedThing(bow, 0, 100, 4 << 10);
        game.Put(List(OwnedKind.Consumable), true, stack | 0x1234UL << 48);
        game.Put(List(OwnedKind.Weapon), false, good, plain);
        game.Put(List(OwnedKind.Weapon, OwnedPlace.Storage), false, game.OwnedThing(axe, 0, 370, Exotic));
        game.Put(List(OwnedKind.Material), false, game.OwnedThing(game.StackDefinition("Scrap", 9999, 0), 12), game.OwnedThing(game.StackDefinition("Boots", 1, 4), 1));
        game.Put(List(OwnedKind.Ammo), true, game.OwnedThing(game.StackDefinition("Arrow", 99, 2, true), 30));
        game.Put(List(OwnedKind.Quest), true, game.OwnedThing(game.StackDefinition("Letter", 10, 0), 2));

        Check("order", Backpack().Select(i => i.Code).SequenceEqual(["Axe", "Hammer", "Medkit_Small", "Arrow", "Scrap", "Boots", "Letter"]), string.Join(' ', Backpack().Select(i => i.Code)));
        Check("stack", Get("Medkit_Small") is { Count: 70, Limit: 999, Quality: 1, QualityText: "Uncommon", Level: 0, LevelText: "", Wears: false, ValueText: "70", Editable: OwnedValue.Quantity, Highest: 999, Kind: OwnedKind.Consumable, Reason: "" });
        Check("weapon with a modification", Get("Axe") is { Quality: 6, Level: 9, Durability: 326.4f, MaxDurability: 520, ValueText: "326 / 520", Editable: OwnedValue.Durability, Current: 326, Highest: 520 }, Get("Axe"));
        Check("weapon without one", Get("Hammer") is { Quality: 4, MaxDurability: 330 }, Get("Hammer").MaxDurability);
        Check("storage", Get("Axe", OwnedPlace.Storage) is { Place: OwnedPlace.Storage, Durability: 370, MaxDurability: 370 } && owned.Read(OwnedPlace.Storage).Count == 1);
        Check("does not stack", Get("Boots") is { Editable: OwnedValue.None, ValueText: "", QualityText: "Artifact" } && Get("Boots").Reason.StartsWith("This does not stack"));
        Check("other class: values unknown, not 0", Get("Arrow") is { Limit: null, Quality: null, Level: null, Count: 30, ValueText: "30", Editable: OwnedValue.None } && Get("Arrow").Reason.StartsWith("Its stack limit is not known"));
        Check("quest items are for viewing", Get("Letter") is { Editable: OwnedValue.None, Reason: "Quest items can only be viewed." });

        FakeGame.At<uint>(medkit + 0x84) = 3u << 24 | 5u << 20;
        Check("fixed quality, second form", Get("Medkit_Small").Quality == 5);
        FakeGame.At<uint>(medkit + 0x84) = 0xFu << 24 | 0xFu << 20;
        Check("quality out of range is unknown", Get("Medkit_Small").Quality is null);
        FakeGame.At<uint>(medkit + 0x84) = 0xFu << 24 | 1u << 20;

        // ---- Maximum durability ----
        FakeGame.At<byte>(axe + 0x3B2) = 1;
        Check("no bonus", Get("Axe").MaxDurability == 270, Get("Axe").MaxDurability);
        FakeGame.At<byte>(axe + 0x3B2) = 0;
        FakeGame.At<uint>(plain + 0x50) = 2 << 10;
        Check("quality without a bonus: unknown", Get("Hammer") is { MaxDurability: null, Editable: OwnedValue.None, ValueText: "100 / ?" });
        FakeGame.At<uint>(plain + 0x50) = 4 << 10;
        FakeGame.At<uint>(game.Bonus + 0x248) = 5;
        Check("incomplete bonuses: unknown", Get("Axe").MaxDurability is null);
        FakeGame.At<uint>(game.Bonus + 0x248) = 4;
        var modification = FakeGame.At<ulong>(good + 0x80);
        FakeGame.At<ulong>(good + 0x80) = plain;
        Check("not a modification: unknown", Get("Axe").MaxDurability is null);
        FakeGame.At<ulong>(good + 0x80) = modification;
        FakeGame.At<float>(good + 0xF8) = float.NaN;
        Check("impossible durability: unknown", Get("Axe") is { Durability: null, Editable: OwnedValue.None, ValueText: "? / 520" });
        FakeGame.At<float>(good + 0xF8) = 0;
        Check("broken", Get("Axe") is { Editable: OwnedValue.None } broken && broken.Reason.StartsWith("This is broken"));
        FakeGame.At<float>(good + 0xF8) = -1;
        Check("does not wear", Get("Axe") is { Wears: false, ValueText: "", Editable: OwnedValue.None } solid && solid.Reason.StartsWith("This weapon does not wear"));
        FakeGame.At<float>(good + 0xF8) = 326.4f;

        // ---- Failed reads are never 0 ----
        const string unread = "Game memory changed or could not be read. Try again.";
        void Unread(string name, ulong at)
        {
            memory.NoRead = (a, n) => a <= at && at < a + (ulong)n;
            Check($"unreadable {name}", Fails(() => Backpack()) == unread, Fails(() => Backpack()));
            memory.NoRead = (_, _) => false;
        }
        Unread("player", game.Dll + Layout.Owner);
        Unread("backpack", game.Self + Layout.Backpack);
        Unread("list", List(OwnedKind.Weapon) + 0x38);
        Unread("list length", List(OwnedKind.Weapon) + 0x40);
        Unread("list contents", FakeGame.At<ulong>(List(OwnedKind.Weapon) + 0x38));
        Unread("item", stack + 0x10);
        Unread("definition", medkit);
        memory.NoRead = (a, _) => a == medkit + 0x194;
        Check("unreadable limit is unknown", Get("Medkit_Small") is { Limit: null, Editable: OwnedValue.None });
        memory.NoRead = (a, _) => a == axe + 0x2AC || a == axe + 0x80;
        Check("unreadable base and level are unknown", Get("Axe") is { MaxDurability: null, Level: null, Editable: OwnedValue.None });
        memory.NoRead = (a, _) => a == modification + 0x47C;
        Check("unreadable modification is unknown", Get("Axe").MaxDurability is null);
        memory.NoRead = (_, _) => false;

        // ---- Anything of another form is refused ----
        void Wrong(string name, ulong at, ulong value, string message)
        {
            var before = FakeGame.At<ulong>(at);
            FakeGame.At<ulong>(at) = value;
            Check(name, Fails(() => Backpack())?.StartsWith(message) == true, Fails(() => Backpack()));
            FakeGame.At<ulong>(at) = before;
        }
        const string strange = "The inventory is not in the form";
        Wrong("no save", game.Dll + Layout.Owner, 0, "Load your save first.");
        Wrong("no backpack", game.Self + Layout.Backpack, 0, "Load your save first.");
        Wrong("player of another class", game.Dll + Layout.Owner, stack, strange);
        Wrong("list of another class", List(OwnedKind.Ammo), game.Dll + Layout.TokenListType, strange);
        Wrong("impossible length", List(OwnedKind.Weapon) + 0x40, 0xFFFFFFFF, strange);
        Wrong("length without contents", List(OwnedKind.Weapon) + 0x38, 0, strange);
        Wrong("item of another class", stack, game.Dll + Layout.TokenListType, "The inventory changed while it was read.");

        // ---- Changing ----
        int Count() => FakeGame.At<int>(stack + 0x10);
        float Durability() => FakeGame.At<float>(good + 0xF8);
        var bytes = game.Memory.Bytes(stack, 0x1D0)!;
        owned.SetQuantity(Get("Medkit_Small"), 71);
        Check("quantity", Count() == 71 && memory.Writes.SequenceEqual([(stack + 0x10, 4)]), Count());
        FakeGame.At<int>(stack + 0x10) = 70;
        Check("nothing else changed", game.Memory.Bytes(stack, 0x1D0)!.SequenceEqual(bytes));
        owned.SetQuantity(Get("Medkit_Small"), 999);
        Check("quantity up to the limit", Count() == 999);
        owned.SetQuantity(Get("Medkit_Small"), 1);
        Check("quantity down to 1", Count() == 1);
        FakeGame.At<int>(stack + 0x10) = 70;
        memory.Writes.Clear();
        owned.SetDurability(Get("Axe"), 520);
        Check("durability up to the maximum", Durability() == 520 && memory.Writes.SequenceEqual([(good + 0xF8, 4)]), Durability());
        FakeGame.At<float>(good + 0xF8) = 326.4f;
        owned.SetDurability(Get("Axe", OwnedPlace.Storage), 12);
        Check("in the storage", Get("Axe", OwnedPlace.Storage).Durability == 12 && Durability() == 326.4f);
        memory.Writes.Clear();

        // Nothing below may write, except where it says so.
        foreach (var wrong in new[] { 0, -1, 1000, int.MaxValue, int.MinValue })
            Check($"quantity {wrong} refused", Fails(() => owned.SetQuantity(Get("Medkit_Small"), wrong)) == "Quantity must be a whole number from 1 to 999.");
        foreach (var wrong in new[] { 0, -1, 521 })
            Check($"durability {wrong} refused", Fails(() => owned.SetDurability(Get("Axe"), wrong)) == "Durability must be a whole number from 1 to 520.");
        Check("quantity of a weapon refused", Fails(() => owned.SetQuantity(Get("Axe"), 5)) is not null && Fails(() => owned.SetDurability(Get("Medkit_Small"), 5)) is not null);
        foreach (var code in new[] { "Boots", "Arrow", "Letter" }) Check($"{code} refused", Fails(() => owned.SetQuantity(Get(code), 1)) == Get(code).Reason);

        void Stale(string name, Action spoil, Action repair, string message, OwnedItem? of = null)
        {
            var item = of ?? Get("Medkit_Small");
            spoil();
            var problem = Fails(() => { if (item.Kind == OwnedKind.Weapon) owned.SetDurability(item, 5); else owned.SetQuantity(item, 5); });
            repair();
            Check(name, problem?.StartsWith(message) == true, problem);
        }
        const string moved = "This item was moved", other = "Another item is in its place", changed = "The game changed this item";
        var consumables = List(OwnedKind.Consumable);
        Stale("item gone", () => game.Put(consumables, true), () => game.Put(consumables, true, stack), moved);
        Stale("list gone", () => FakeGame.At<ulong>(game.Dll + Layout.Owner) = 0, () => FakeGame.At<ulong>(game.Dll + Layout.Owner) = game.Self, "Load your save first.");
        Stale("item in another list", () => { game.Put(consumables, true); game.Put(List(OwnedKind.Throwable), true, stack); },
            () => { game.Put(consumables, true, stack); game.Put(List(OwnedKind.Throwable), true); }, moved);
        var serial = FakeGame.At<ulong>(stack + 0x1A8);
        Stale("new copy at the same address", () => FakeGame.At<ulong>(stack + 0x1A8) = 5, () => FakeGame.At<ulong>(stack + 0x1A8) = serial, other);
        var drink = game.StackDefinition("Drink", 999, 1);
        Stale("other item at the same address", () => FakeGame.At<ulong>(stack + 0x48) = drink, () => FakeGame.At<ulong>(stack + 0x48) = medkit, other);
        Stale("other seed", () => FakeGame.At<uint>(stack + 0x50) = 9, () => FakeGame.At<uint>(stack + 0x50) = 0, other);
        Stale("item freed", () => FakeGame.At<ulong>(stack) = 1, () => FakeGame.At<ulong>(stack) = game.Dll + Layout.ItemType, "The inventory changed");
        Stale("quantity used meanwhile", () => FakeGame.At<int>(stack + 0x10) = 69, () => FakeGame.At<int>(stack + 0x10) = 70, changed);
        Stale("weapon used meanwhile", () => FakeGame.At<float>(good + 0xF8) = 302.4f, () => FakeGame.At<float>(good + 0xF8) = 326.4f, changed, Get("Axe"));
        Stale("weapon broken meanwhile", () => FakeGame.At<float>(good + 0xF8) = 0, () => FakeGame.At<float>(good + 0xF8) = 326.4f, "This is broken", Get("Axe"));
        Stale("lower limit", () => FakeGame.At<int>(medkit + 0x194) = 4, () => FakeGame.At<int>(medkit + 0x194) = 999, "Quantity must be a whole number from 1 to 4.");

        // The item changes between the check and the write.
        var reads = 0;
        Stale("used at the last moment", () => memory.BeforeRead = a => { if (a == stack && ++reads == 2) FakeGame.At<int>(stack + 0x10) = 69; },
            () => { memory.BeforeRead = null; FakeGame.At<int>(stack + 0x10) = 70; }, changed);
        reads = 0;
        Stale("unreadable at the last moment", () => memory.NoRead = (a, _) => a == stack && ++reads == 2, () => memory.NoRead = (_, _) => false, unread);
        Check("no refusal wrote anything", memory.Writes.Count == 0 && Count() == 70 && Durability() == 326.4f, memory.Writes.Count);

        memory.NoWrite = true;
        Check("failed write", Fails(() => owned.SetQuantity(Get("Medkit_Small"), 5)) == "The game did not accept the change." && Count() == 70);
        (memory.NoWrite, memory.IgnoreWrite) = (false, true);
        Check("write without effect", Fails(() => owned.SetDurability(Get("Axe"), 5)) == "The game did not accept the change." && Durability() == 326.4f);
        memory.IgnoreWrite = false;
        memory.NoRead = (a, _) => a == stack + 0x10;
        Check("change that cannot be checked", Fails(() => owned.SetQuantity(Get("Medkit_Small"), 70)) == "The change could not be checked. Look at the item in the game.");
        memory.NoRead = (_, _) => false;

        Page(Check, game, stack);
    }

    private static void Page(Action<string, bool, object?> check, FakeGame game, ulong stack)
    {
        void Check(string name, bool ok, object? detail = null) => check("page: " + name, ok, detail);
        using var trainer = new Trainer();
        var menu = new Menu(trainer, new Preferences(trainer, null), () => 0);
        var page = menu.Owned;
        menu.Select(menu.OwnedPage);
        Check("not connected", menu.OnOwned && !page.Loaded && page.EmptyTitle == "Not connected" && !page.Apply() && !page.Back());
        trainer.Connect(game.Memory, game.Dll, game.Engine);
        menu.Refresh();
        Check("loads once connected", page.Loaded && page.Results.Count == 7 && page.CountText == "7 items" && page.EmptyTitle == "" && page.InBackpack, page.EmptyTitle);
        Check("first item selected", page.Selected?.Code == "Axe" && page.CanChange && page.Field.Value == "326" && page.FieldLabel == "Durability (1 to 520)", page.FieldLabel);
        page.Move(-1);
        Check("stops at the top", page.Selected?.Code == "Axe");
        page.Move(100);
        Check("stops at the bottom, nothing to change", page.Selected?.Code == "Letter" && !page.CanChange && page.FieldLabel == "" && page.Field.Value == "" && !page.Apply() && menu is { MessageIsError: true, Message: "Quest items can only be viewed." }, menu.Message);
        page.Query = "weapon";
        Check("search by kind", page.Results.Count == 2 && page.CountText == "2 items");
        page.Query = "medkit";
        Check("search by name", page.Selected?.Code == "Medkit_Small" && page.Field.Value == "70" && page.FieldLabel == "Quantity (1 to 999)");
        page.Selected = null;
        Check("the list cannot clear the selection", page.Selected is not null);

        int Count() => FakeGame.At<int>(stack + 0x10);
        foreach (var wrong in new[] { "", "0", "-5", "1000", "1.5", "abc", "99999999999" })
        {
            page.Field.Value = wrong;
            Check($"'{wrong}' refused", !page.Apply() && page.Field.IsInvalid && menu.Message == "Quantity must be a whole number from 1 to 999." && Count() == 70 && page.Field.Value == wrong, menu.Message);
        }
        page.Field.Value = " 71 ";
        Check("typing clears the mark", !page.Field.IsInvalid);
        Check("changes", page.Apply() && Count() == 71 && page.Selected is { Code: "Medkit_Small", Count: 71 } && page.Field.Value == "71" && menu is { MessageIsError: false, Message: "Medkit_Small: quantity set to 71." }, menu.Message);
        Check("same value does nothing", page.Apply() && menu.Message == "Quantity is already 71.", menu.Message);
        FakeGame.At<int>(stack + 0x10) = 65;
        page.Field.Value = "80";
        Check("stale item refused and read again", !page.Apply() && Count() == 65 && page.Selected?.Count == 65 && page.Field.Value == "65" && menu.MessageIsError && page.Query == "medkit", menu.Message);
        page.Field.Value = "80";
        Check("then it works", page.Apply() && Count() == 80);
        Check("back clears the search once", page.Back() && page.Query == "" && page.Results.Count == 7 && !page.Back());

        page.SwitchPlace();
        Check("storage", page.InStorage && !page.InBackpack && page.Results is [{ Place: OwnedPlace.Storage }] && page.CountText == "1 item");
        game.Put(game.ListOf(OwnedPlace.Storage, OwnedKind.Weapon), true);
        var told = false;
        page.PropertyChanged += (_, e) => told |= e.PropertyName == nameof(OwnedMenu.Selected);
        page.Refresh();
        Check("empty storage", page.Loaded && page.Results.Count == 0 && page.CountText == "Nothing here" && page.Selected is null && !page.CanChange && told && !page.Apply());
        page.SwitchPlace();
        page.Move(2);
        page.Refresh();
        Check("refresh keeps the selection", page.Selected?.Code == "Medkit_Small", page.Selected?.Code);

        FakeGame.At<ulong>(game.Dll + Layout.Owner) = 0;
        page.Refresh();
        Check("items missing", !page.Loaded && page.EmptyText.StartsWith("Load your save first.") && page.Selected is null && page.Results.Count == 0, page.EmptyText);
        FakeGame.At<ulong>(game.Dll + Layout.Owner) = game.Self;
        menu.Refresh();
        Check("loads by itself when they are back", page.Loaded && page.Results.Count == 7);
        page.Query = "medkit";
        var ready = FakeGame.At<ulong>(game.Dll + Layout.Variables);
        FakeGame.At<ulong>(game.Dll + Layout.Variables) = 0;
        page.Field.Value = "5";
        Check("save closed", !page.Apply() && Count() == 80 && menu.Message == "Load your save first." && page is { Loaded: false, EmptyTitle: "Save not loaded" }, menu.Message);
        FakeGame.At<ulong>(game.Dll + Layout.Variables) = ready;
        for (var i = 0; i < 5; i++) trainer.Tick();
        menu.Refresh();
        Check("loads again with the save", page.Loaded && page.Selected?.Code == "Medkit_Small");
        trainer.Dispose();
        menu.Refresh();
        Check("disconnect drops the items", !page.Loaded && page.EmptyTitle == "Not connected" && page.Results.Count == 0);
    }
}
