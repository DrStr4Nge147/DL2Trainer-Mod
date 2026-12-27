using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>Deleting a stack for good: the native code, the request and the page.</summary>
internal static class RemovalTests
{
    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("remove " + name, ok, detail);
        static string? Fails(Action a) { try { a(); return null; } catch (TrainerException e) { return e.Message; } }

        var game = new FakeGame();
        game.AddOwned();
        game.AddRemoval();
        var memory = new Disguise(game);
        ulong List(OwnedKind kind, OwnedPlace place = OwnedPlace.Backpack) => game.ListOf(place, kind);
        var (beer, medkit, scrap, flare) = (game.StackDefinition("Beer", 20, 0), game.StackDefinition("Medkit", 999, 1), game.StackDefinition("Scrap", 9999, 0), game.StackDefinition("Flare", 50, 0));
        var axe = game.OwnedThing(game.WeaponDefinition("Axe", 120, 0), 1, 100, 6 << 10);
        ulong oneBeer = 0, kits = 0, flares = 0;

        // The same things again, each a new copy, as after loading a save.
        void Fill()
        {
            (oneBeer, kits, flares) = (game.OwnedThing(beer, 1), game.OwnedThing(medkit, 70), game.OwnedThing(flare, 3));
            game.Put(List(OwnedKind.Consumable), true, oneBeer | 0x1234UL << 48, kits, game.OwnedThing(beer, 4));
            game.Put(List(OwnedKind.Material), false, game.OwnedThing(scrap, 12), game.OwnedThing(scrap, 9));
            game.Put(List(OwnedKind.Weapon), false, axe);
            game.Put(List(OwnedKind.Throwable, OwnedPlace.Storage), false, game.OwnedThing(medkit, 2), flares);
            (FakeGame.Behaviour, FakeGame.MenuMessages, FakeGame.BadMessages) = (FakeGame.Removes.Normally, 0, 0);
            FakeGame.RemoveCalls.Clear();
        }
        Fill();

        var trainer = new Trainer();
        var said = new List<(string Text, bool Error)>();
        void Hear(string text, bool error) => said.Add((text, error));
        trainer.Removed += Hear;
        trainer.Connect(memory, game.Dll, game.Engine);
        void Ticks(int n) { for (var i = 0; i < n; i++) trainer.Tick(); }
        OwnedItem At(ulong address) => trainer.Owned!.Everything().Single(i => i.Address == address);
        void Again() { Fill(); said.Clear(); }
        string Left() => string.Join(' ', trainer.Owned!.Everything().Select(i => $"{i.Code}{i.Count}"));
        bool Quiet() => FakeGame.RemoveCalls.Count == 0 && game.MenuClean && trainer.Removing is null;

        // ---- It works, in both places ----
        trainer.RemoveOwned(At(oneBeer));
        Check("waits for the menu", trainer.Removing?.Code == "Beer" && !game.MenuClean && FakeGame.RemoveCalls.Count == 0);
        Ticks(20);
        Check("still waits", trainer.Removing is not null && said.Count == 0);
        game.Message();
        Check("the game was asked as it asks itself", FakeGame.RemoveCalls.SequenceEqual([(oneBeer, -1, 15u, 0ul)]) && FakeGame.MenuMessages == 1 && FakeGame.BadMessages == 0);
        trainer.Tick();
        Check("one item", said.SequenceEqual([("Deleted 1 Beer from the backpack.", false)]) && Left() == "Axe1 Medkit70 Beer4 Scrap12 Scrap9 Medkit2 Flare3", Left());
        Check("game code restored", game.MenuClean && trainer.Removing is null);
        game.Message(); game.Message(); Ticks(10);
        Check("only once", FakeGame.RemoveCalls.Count == 1 && said.Count == 1 && FakeGame.MenuMessages == 3);

        Again();
        trainer.RemoveOwned(At(flares));
        game.Message(); trainer.Tick();
        Check("whole stack from the storage", said.SequenceEqual([("Deleted 3 Flare from the storage.", false)]) && FakeGame.RemoveCalls.SequenceEqual([(flares, -1, 15u, 1ul)]) && Left() == "Axe1 Beer1 Medkit70 Beer4 Scrap12 Scrap9 Medkit2", Left());
        trainer.RemoveOwned(At(kits));
        game.Message(); trainer.Tick();
        trainer.RemoveOwned(At(oneBeer));
        game.Message(); trainer.Tick();
        Check("several in a row", said.Count == 3 && said.All(s => !s.Error) && Left() == "Axe1 Beer4 Scrap12 Scrap9 Medkit2" && game.MenuClean, Left());

        // Messages can come on several threads at once.
        for (var round = 0; round < 20; round++)
        {
            Again();
            trainer.RemoveOwned(At(kits));
            Parallel.For(0, 16, _ => game.Message());
            trainer.Tick();
            if (FakeGame.RemoveCalls.Count != 1 || said.Count != 1 || said[0].Error || FakeGame.MenuMessages != 16 || FakeGame.BadMessages != 0) { Check("one of many threads", false, $"{FakeGame.RemoveCalls.Count} {said.Count} {FakeGame.MenuMessages}"); break; }
            if (round == 19) Check("one of many threads", true);
        }

        // ---- Refused from the start ----
        void Refused(string name, ulong address, string message)
        {
            var item = At(address);
            Check(name, !item.CanDelete && Fails(() => trainer.RemoveOwned(item)) == message && Quiet(), Fails(() => trainer.RemoveOwned(item)));
        }
        Again();
        Refused("weapon refused", axe, "Weapons cannot be deleted here.");
        foreach (var (kind, message) in new[] { (OwnedKind.Quest, "Quest items cannot be deleted."), (OwnedKind.Token, "Tokens cannot be deleted."), (OwnedKind.Gear, "Special gear cannot be deleted."), (OwnedKind.Ammo, "Ammo cannot be deleted here.") })
        {
            var thing = game.OwnedThing(scrap, 5);
            game.Put(List(kind), true, thing);
            Refused($"{kind} refused", thing, message);
            game.Put(List(kind), true);
        }
        void RefusedMaterial(string name, ulong definition, string message, int count = 5, float durability = -1)
        {
            var thing = game.OwnedThing(definition, count, durability);
            game.Put(List(OwnedKind.Material), true, thing);
            Refused(name, thing, message);
        }
        const string stacks = "Only things that stack can be deleted.", drop = "The game does not let you drop this, so it cannot be deleted.", quest = "This may belong to a quest, so it cannot be deleted.";
        RefusedMaterial("outfit refused", game.StackDefinition("Boots", 1, 4), stacks, 1);
        RefusedMaterial("unknown stack limit refused", game.StackDefinition("Odd", 99, 1, true), stacks);
        RefusedMaterial("worn thing refused", scrap, stacks, 5, 40);
        RefusedMaterial("count 0 refused", scrap, "Its quantity could not be understood, so it cannot be deleted.", 0);
        foreach (var code in new[] { "Quest_Bomb", "quest_letter", "Chapter1_Mission_Rope" }) RefusedMaterial($"{code} refused", game.StackDefinition(code, 9, 0), quest);
        void Rule(string name, uint type, byte rule, byte kept, bool allowed)
        {
            var d = game.StackDefinition("Ruled", 9, 0);
            FakeGame.At<uint>(d + 0x84) = 0xFu << 24 | type << 8; FakeGame.At<byte>(d + 0x1AC) = rule; FakeGame.At<byte>(d + 0x1D8) = kept;
            if (!allowed) { RefusedMaterial(name, d, drop); return; }
            var thing = game.OwnedThing(d, 5);
            game.Put(List(OwnedKind.Material), true, thing);
            Check(name, At(thing).CanDelete, At(thing).KeepReason);
        }
        Rule("menu rule: neither bit", 5, 0x03, 0, false);
        Rule("menu rule: first bit", 5, 0x04, 0, true);
        Rule("menu rule: second bit", 5, 0x08, 0, true);
        Rule("menu rule: forbidden bit", 5, 0x84, 0, false);
        Rule("menu rule: type 0A", 0x0A, 0x0C, 0, false);
        Rule("menu rule: type 7D kept", 0x7D, 0x0C, 1, false);
        Rule("menu rule: type 7D", 0x7D, 0x0C, 0, true);
        Again();
        const string using_ = "This is in a quick slot or in your hands, so it cannot be deleted.", unclear = "It could not be read whether you are using this, so it cannot be deleted.";
        foreach (var set in Layout.SlotSets)
        {
            foreach (var (index, column) in new[] { (0, 8ul), (3, 8ul), (2, 16ul) })
            {
                game.Assign(set, index, kits, true, column);
                Refused($"quick slot {set:X} {index} {column} refused", kits, using_);
                game.Assign(set, index, kits, false, column);
            }
            game.Assign(set, 6, kits, true);
            Refused($"other place {set:X} refused", kits, "This has a place in the game's item grid, and deleting such items has not been tested yet.");
            FakeGame.At<int>(game.Self + set + 0x48) = 6;
            Refused($"active place {set:X} refused", kits, using_);
            FakeGame.At<int>(game.Self + set + 0x48) = 3;
            game.Assign(set, 6, kits, false);
        }
        foreach (var held in Layout.HeldItems)
        {
            FakeGame.At<ulong>(game.Self + held) = kits;
            var stale = At(kits).CanDelete;
            FakeGame.At<ulong>(game.Self + held - 8) = 1;
            Refused($"held item {held:X} refused", kits, using_);
            (FakeGame.At<ulong>(game.Self + held - 8), FakeGame.At<ulong>(game.Self + held)) = (0, 0);
            Check($"old reference {held:X} does not count", stale);
        }
        FakeGame.At<byte>(kits + 0x1B0) = 4;
        Refused("item and slots disagree", kits, unclear);
        FakeGame.At<byte>(kits + 0x1B0) = 0;
        foreach (var (field, bad, good) in new[] { (0x18ul, -1, 8), (0x0Cul, 0, 4) })
        {
            FakeGame.At<int>(game.Self + Layout.SlotSets[1] + field) = bad;
            Refused($"unreadable slots refused {field:X}", kits, unclear);
            FakeGame.At<int>(game.Self + Layout.SlotSets[1] + field) = good;
        }

        void Spoiled<T>(string name, ulong at, T value, string message) where T : unmanaged
        {
            var item = At(kits);
            var was = FakeGame.At<T>(at);
            FakeGame.At<T>(at) = value;
            var problem = Fails(() => trainer.RemoveOwned(item));
            FakeGame.At<T>(at) = was;
            Check(name, problem?.StartsWith(message) == true && Quiet(), problem);
        }
        const string changed = "The game's code is different", strange = "The inventory is not in the form", busy = "The game does not let you drop items right now.";
        Spoiled("player does not listen", game.Self + Layout.Inventory + Layout.HearsRemovals, (byte)0, busy);
        Spoiled("player keeps items", game.Self + Layout.KeepsItems, (byte)0x40, busy);
        foreach (var set in Layout.SlotSets) Spoiled($"replaced equipment {set:X}", game.Self + set + 0x50, 2, busy);
        Spoiled("other inventory class", game.Self + Layout.Inventory, game.Dll + Layout.ItemType, strange);
        Spoiled("other remove function", game.Dll + Layout.InventoryType + 0x80, game.Dll, strange);
        Spoiled("count changed", kits + 0x10, 69, "The game changed this item");
        Spoiled("other code after the jump", game.Dll + Cave.MenuMessage.Offset + 9, (byte)0x90, changed);
        foreach (var (start, _) in Cave.RemoveFunctions)
        {
            var good = memory.Shown[game.Dll + start];
            memory.Shown[game.Dll + start] = [.. good[..^1], (byte)(good[^1] ^ 1)];
            Check($"changed function {start:X} refused", Fails(() => trainer.RemoveOwned(At(kits)))?.StartsWith(changed) == true && Quiet());
            memory.Shown[game.Dll + start] = good;
        }

        // ---- Withdrawn before the menu opens ----
        void Dropped(string name, Action spoil, Action repair, string message)
        {
            Again();
            trainer.RemoveOwned(At(kits));
            Ticks(2);
            spoil();
            Ticks(10);
            repair();
            game.Message(); Ticks(10);
            Check(name, Quiet() && said.Count == 1 && said[0].Error && said[0].Text.StartsWith(message), said.Count > 0 ? said[0].Text : "nothing said");
        }
        const string nothing = "Nothing was deleted. ";
        Dropped("drops when some were used", () => FakeGame.At<int>(kits + 0x10) = 69, () => { }, nothing + "The game changed this item");
        Dropped("drops when the item moved", () => game.Put(List(OwnedKind.Consumable), true, oneBeer), () => { }, nothing + "This item was moved");
        Dropped("drops when it goes into a slot", () => game.Assign(Layout.SlotSets[2], 1, kits, true), () => game.Assign(Layout.SlotSets[2], 1, kits, false), nothing + "This is in a quick slot");
        Dropped("drops when loaded again", Fill, () => { }, nothing + "This item was moved");
        var vars = FakeGame.At<ulong>(game.Dll + Layout.Variables);
        Dropped("drops when the save closes", () => FakeGame.At<ulong>(game.Dll + Layout.Variables) = 0, () => FakeGame.At<ulong>(game.Dll + Layout.Variables) = vars, "Nothing more will be deleted, because the save was closed.");
        Dropped("drops after a minute", () => Ticks(Removal.Patience), () => { }, "Nothing was deleted, because the inventory was not opened in time.");
        Again();
        trainer.RemoveOwned(At(kits));
        Check("one at a time", Fails(() => trainer.RemoveOwned(At(oneBeer))) == "Another item is still waiting to be deleted.");
        trainer.CancelRemove();
        game.Message(); Ticks(10);
        Check("cancelled", Quiet() && said.Count == 0 && Left().Contains("Medkit70"));

        // ---- The game's own last look, when the trainer had no time to notice ----
        void LastLook<T>(string name, ulong at, T value, string message) where T : unmanaged
        {
            Again();
            trainer.RemoveOwned(At(oneBeer));
            Late(name, at, value, message);
        }
        void Late<T>(string name, ulong at, T value, string message) where T : unmanaged
        {
            var was = FakeGame.At<T>(at);
            FakeGame.At<T>(at) = value;
            game.Message();
            FakeGame.At<T>(at) = was;
            trainer.Tick();
            Check($"last look: {name}", Quiet() && said.SequenceEqual([(nothing + message, true)]) && FakeGame.BadMessages == 0, said.Count > 0 ? said[0].Text : "nothing said");
        }
        const string inTheMeantime = "The game changed this item in the meantime.", saveChanged = "The save changed.", notThere = "The item is no longer there.";
        LastLook("no player", game.Dll + Layout.Owner, 0ul, saveChanged);
        LastLook("another player", game.Dll + Layout.Owner, game.Player, saveChanged);
        LastLook("another backpack", game.Self + Layout.Backpack, 5ul, saveChanged);
        LastLook("list in use", List(OwnedKind.Consumable) + 0x30, (byte)1, "The game was busy with this list. Try again.");
        LastLook("empty list", List(OwnedKind.Consumable) + 0x38, 1UL << 56, notThere);
        foreach (var length in new[] { 0, -1, 5001 })
        {
            Again();
            trainer.RemoveOwned(trainer.Owned!.Everything().Single(i => i is { Code: "Scrap", Count: 9 }));
            Late($"list length {length}", List(OwnedKind.Material) + 0x40, length, notThere);
        }
        foreach (var (name, offset) in new[] { ("class", 0ul), ("definition", 0x48ul), ("serial", 0x1A8ul) })
        {
            Again();
            trainer.RemoveOwned(At(oneBeer));
            Late(name, oneBeer + offset, 77ul, inTheMeantime);
        }
        foreach (var (name, offset) in new[] { ("quantity", 0x10ul), ("seed", 0x50ul) })
        {
            Again();
            trainer.RemoveOwned(At(oneBeer));
            Late(name, oneBeer + offset, 77, inTheMeantime);
        }
        Again();
        trainer.RemoveOwned(At(oneBeer));
        Thread.Sleep(1700);
        game.Message(); trainer.Tick();
        Check("a request without a trainer runs out", Quiet() && said.SequenceEqual([(nothing + "The request was too old.", true)]), said.Count > 0 ? said[0].Text : "nothing said");

        // ---- Honest about the result ----
        Again();
        FakeGame.Behaviour = FakeGame.Removes.Nothing;
        trainer.RemoveOwned(At(kits));
        game.Message(); trainer.Tick();
        Check("game did nothing", said.SequenceEqual([("The game did not delete Medkit. It is still there.", true)]) && game.MenuClean);
        Again();
        FakeGame.Behaviour = FakeGame.Removes.TooMuch;
        trainer.RemoveOwned(At(kits));
        game.Message(); trainer.Tick();
        Check("something else went too", said.Count == 1 && said[0].Error && said[0].Text.StartsWith("Medkit is gone, but something else changed"));
        Again();
        trainer.RemoveOwned(At(kits));
        game.Message();
        var group = FakeGame.At<ulong>(game.Self + Layout.Backpack);
        FakeGame.At<ulong>(game.Self + Layout.Backpack) = 0;
        Ticks(3);
        var patient = said.Count == 0;
        Ticks(30);
        Check("cannot be confirmed", patient && said.Count == 1 && said[0].Error && said[0].Text.StartsWith("It could not be confirmed") && game.MenuClean);
        FakeGame.At<ulong>(game.Self + Layout.Backpack) = group;

        // ---- Closing, a forced close and other programs ----
        Again();
        trainer.RemoveOwned(At(kits));
        trainer.Dispose();
        game.Message();
        Check("closing withdraws it", FakeGame.RemoveCalls.Count == 0 && game.MenuClean && FakeGame.MenuMessages == 1);
        var lost = new Trainer();
        lost.Connect(memory, game.Dll, game.Engine);
        lost.RemoveOwned(lost.Owned!.Everything().Single(i => i.Address == kits));
        Check("a lost trainer leaves its jump", !game.MenuClean);
        trainer = new Trainer();
        trainer.Removed += Hear;
        trainer.Connect(memory, game.Dll, game.Engine);
        game.Message();
        Check("the next one removes it and the request", FakeGame.RemoveCalls.Count == 0 && game.MenuClean);
        trainer.RemoveOwned(At(kits));
        game.Message(); trainer.Tick();
        Check("and works", said.Count == 1 && !said[0].Error);
        trainer.Dispose();
        FakeGame.At<int>(game.Dll + Cave.MenuMessage.Offset + 1) += 0x40;
        trainer = new Trainer();
        trainer.Connect(memory, game.Dll, game.Engine);
        Check("another program's jump stays", !game.MenuClean && Fails(() => trainer.RemoveOwned(At(oneBeer)))?.StartsWith(changed) == true && !game.MenuClean);
        FakeGame.At<int>(game.Dll + Cave.MenuMessage.Offset + 1) -= 0x40;
        trainer.Dispose();

        Page(Check, game, memory, Fill, () => kits);
    }

    private static void Page(Action<string, bool, object?> check, FakeGame game, IMemory memory, Action fill, Func<ulong> kits)
    {
        void Check(string name, bool ok, object? detail = null) => check("page: " + name, ok, detail);
        fill();
        using var trainer = new Trainer();
        var menu = new Menu(trainer, new Preferences(trainer, null), () => 0);
        var page = menu.Owned;
        trainer.Connect(memory, game.Dll, game.Engine);
        menu.Select(menu.OwnedPage);
        page.ConfirmDelete();
        Check("nothing without a question", trainer.Removing is null && page.Idle);
        page.AskDelete();
        Check("weapon: says why not", !page.Asking && menu is { MessageIsError: true, Message: "Weapons cannot be deleted here." });
        page.Query = "medkit";
        page.AskDelete();
        Check("asks first", page.Asking && !page.Idle && page.Question == "Delete all 70 of Medkit from your backpack? This cannot be undone." && trainer.Removing is null && game.MenuClean, page.Question);
        page.Keep();
        page.ConfirmDelete();
        Check("kept", page.Idle && trainer.Removing is null);
        foreach (var (name, act) in new (string, Action)[] { ("search", () => page.Query = "beer"), ("another item", () => page.Move(1)), ("refresh", page.Refresh), ("other place", page.SwitchPlace) })
        {
            page.AskDelete();
            var asked = page.Asking;
            act();
            page.ConfirmDelete();
            Check($"{name} ends the question", asked && !page.Asking && trainer.Removing is null);
        }
        page.SwitchPlace();
        page.Query = "medkit";
        page.AskDelete();
        page.ConfirmDelete();
        Check("waits", page.Waiting && !page.Asking && !page.Idle && page.WaitingText.Contains("70 Medkit from your backpack") && page.WaitingText.Contains("open the inventory"), page.WaitingText);
        page.AskDelete();
        Check("no second question", !page.Asking);
        Check("adding waits too", trainer.Pack is not null && Refuses(() => trainer.GiveItem(new PackDefinition(1, 1, "x", "x"), 1)));
        page.CancelDelete();
        game.Message();
        Check("cancel", page.Idle && menu.Message == "Nothing was deleted." && FakeGame.RemoveCalls.Count == 0 && game.MenuClean);
        page.AskDelete();
        page.ConfirmDelete();
        var told = 0;
        page.PropertyChanged += (_, e) => told += e.PropertyName == nameof(OwnedMenu.Idle) ? 1 : 0;
        game.Message(); trainer.Tick();
        Check("deleted and read again", page.Idle && told > 0 && page.Results.Count == 0 && menu is { MessageIsError: false, Message: "Deleted 70 Medkit from the backpack." }, menu.Message);
        page.Query = "beer";
        page.AskDelete();
        FakeGame.At<int>(page.Selected!.Address + 0x10) = 9;
        page.ConfirmDelete();
        Check("stale item refused and read again", page.Idle && trainer.Removing is null && menu.MessageIsError && page.Selected?.Count == 9, menu.Message);
        page.AskDelete();
        page.ConfirmDelete();
        told = 0;
        trainer.Dispose();
        menu.Refresh();
        Check("disconnecting ends the wait", page.Idle && !page.Waiting && told > 0 && game.MenuClean);
        static bool Refuses(Action a) { try { a(); return false; } catch (TrainerException e) { return e.Message.StartsWith("An item is still waiting"); } }
    }
}
