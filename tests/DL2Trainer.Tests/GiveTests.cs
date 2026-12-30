using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>Adding items: the native code, the trainer's side of it and which entries are offered.</summary>
internal static class GiveTests
{
    private const ulong Firearm = 0x2750C68, Token = 0x2761798, Material = 0x274B378, Ammo = 0x2740240;

    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("give " + name, ok, detail);
        static string? Fails(Action a) { try { a(); return null; } catch (TrainerException e) { return e.Message; } }

        var game = new FakeGame();
        game.AddContainers();
        game.Variable(0x3348, VarKind.Bool, 0);
        foreach (var (o, k) in new[] { (0x1258u, VarKind.Bool), (0x9278u, VarKind.Float), (0x1E78u, VarKind.Float) }) game.Variable(o, k, 0); // used by landing
        var blueprint = game.Levels["Bp_Single"];
        var entries = new List<ulong> { game.Definition("Zero", 0) };
        ulong Add(string code, ulong type = 0x2757B78, int stack = 1, bool loaded = false, ushort mode = 0)
        {
            var d = game.Kind(game.Definition(code, entries.Count, type: type), stack, loaded);
            FakeGame.At<ushort>(d + 0x1AA) = mode;
            entries.Add(d);
            return d;
        }
        var medkit = Add("Medkit", stack: 100);
        var rifle = Add("Rifle", Firearm);
        var rounds = Add("Rounds", Ammo, 100, loaded: true);
        var odd = Add("Odd_stack", Material, 0);
        entries.Add(blueprint);
        foreach (var code in new[] { "greatest_hits", "Contest_prize", "Letter_testimony" }) Add(code);
        Add("Byte_mode", mode: 9);          // only the low three bits count: 1
        Add("Token_mode", Token, mode: 5);  // found another way, so the mode does not matter
        foreach (var code in new[] { "AI_Knife", "ai_bow", "Axe_test", "TEST_axe", "WeaponTest_Stick", "Axe_PlayTest2", "Zombie_fists_1" }) Add(code);
        Add("Lost_mode", mode: 2);
        Add("Unknown_class", 0x2700000);
        Add("Medkit", stack: 100);
        game.SetCatalog(entries);

        var memory = new Disguise(game);
        using var trainer = new Trainer();
        var said = new List<(string Text, bool Error)>();
        trainer.Given += (text, error) => said.Add((text, error));
        trainer.Connect(memory, game.Dll, game.Engine);
        var pack = trainer.Pack!;
        pack.Refresh();
        PackDefinition Entry(string code) => pack.Catalog.First(d => d.Code == code);

        var codes = pack.Addable().Select(d => d.Code).ToList();
        Check("offered", codes.SequenceEqual(["Medkit", "Rifle", "Rounds", "Odd_stack", "Bp_Single", "greatest_hits", "Contest_prize", "Letter_testimony", "Byte_mode", "Token_mode"]), string.Join(' ', codes));
        Check("list is kept", ReferenceEquals(pack.Addable(), pack.Addable()));
        Check("not offered is refused", Fails(() => trainer.GiveItem(Entry("AI_Knife"), 1)) == "The game does not allow this item to be added."
            && Fails(() => trainer.GiveItem(pack.Catalog.Last(d => d.Code == "Medkit"), 1)) is not null);

        void Reset() { FakeGame.Added.Clear(); FakeGame.Given.Clear(); said.Clear(); (FakeGame.Inits, FakeGame.Frees, FakeGame.Sets, FakeGame.Room) = (0, 0, 0, int.MaxValue); }
        // One frame of the game and one step of the trainer, until it reports.
        int Play()
        {
            var frames = 0;
            while (said.Count == 0 && frames < 500) { game.Frame(); trainer.Tick(); frames++; }
            return frames;
        }
        (int, int)[] Counts() => [.. FakeGame.Added.Select((a, i) => (i, a.Count))];
        bool Balanced() => FakeGame.Inits == FakeGame.Frees && FakeGame.BadCalls == 0;
        void Give(string code, int quantity) { Reset(); trainer.GiveItem(Entry(code), quantity); }

        foreach (var (start, _) in Cave.GiveFunctions)
        {
            var good = memory.Shown[game.Dll + start];
            memory.Shown[game.Dll + start] = [.. good[..^1], (byte)(good[^1] ^ 1)];
            Check($"changed function {start:X} refused", Fails(() => trainer.GiveItem(Entry("Medkit"), 1)) == "The game's code is different from what this cheat expects, so nothing was changed."
                && FakeGame.At<byte>(game.Dll + Cave.Frame.Offset) == Cave.Frame.Original[0]);
            memory.Shown[game.Dll + start] = good;
        }
        Check("quantity range", Fails(() => trainer.GiveItem(Entry("Medkit"), 0)) is not null && Fails(() => trainer.GiveItem(Entry("Medkit"), Trainer.MaxGive + 1)) is not null);

        Give("Medkit", 1);
        Check("nothing before the next frame", FakeGame.Inits == 0);
        Check("busy", Fails(() => trainer.GiveItem(Entry("Medkit"), 1)) == "The last item is still being added.");
        Play();
        Check("one item", said.SequenceEqual([("Medkit added.", false)]) && FakeGame.Added.SequenceEqual([(medkit, 1)]) && FakeGame.Sets == 1 && Balanced(), FakeGame.BadCalls);

        Reset();
        trainer.GiveItem(Entry("Medkit") with { Variant = "Upgrade 3" }, 1);
        Play();
        Check("message names the variant", said.SequenceEqual([("Medkit (Upgrade 3) added.", false)]), said.Count > 0 ? said[0].Text : null);

        Give("Medkit", 250);
        game.Frame();
        Check("one stack per frame", FakeGame.Added.Count == 1);
        trainer.Tick();
        Play();
        Check("stacks", Counts().SequenceEqual([(0, 100), (1, 100), (2, 50)]) && said.SequenceEqual([("250 Medkit added.", false)]) && Balanced());
        game.Frame();
        Check("nothing after the end", FakeGame.Added.Count == 3);

        Give("Rifle", 3);
        Play();
        Check("firearm copies", FakeGame.Added.SequenceEqual([(rifle, 1), (rifle, 1), (rifle, 1)]) && said[0] == ("3 Rifle added.", false) && Balanced());

        Give("Rounds", 2);
        Play();
        Check("loaded ammo keeps its count", FakeGame.Added.SequenceEqual([(rounds, 1), (rounds, 1)]) && FakeGame.Sets == 0 && Balanced());

        Give("Odd_stack", 2);
        Play();
        Check("stack of at least 1", FakeGame.Added.SequenceEqual([(odd, 1), (odd, 1)]) && Balanced());

        Give("Bp_Single", 5);
        Play();
        game.Frame();
        Check("blueprint", FakeGame.Given.SequenceEqual([blueprint]) && FakeGame.Inits == 0 && FakeGame.Added.Count == 0 && said.SequenceEqual([("Bp_Single added.", false)]));

        Give("Medkit", 250);
        FakeGame.Room = 2;
        Play();
        Check("partly full", said.SequenceEqual([("Only 200 of 250 Medkit added. Your backpack may be full, or this fight or mission may not allow new items.", true)]) && Balanced() && FakeGame.Inits == 3, said[0].Text);

        Give("Rifle", 2);
        FakeGame.Room = 0;
        Play();
        Check("full", said.SequenceEqual([("The game did not accept the item. Your backpack may be full, or this fight or mission may not allow new items.", true)]) && Balanced() && FakeGame.Inits == 1);

        // A full list takes a new stack while the item is added, and has its own limit again afterwards.
        bool OwnLimits() => FakeGame.Limited.Select(l => FakeGame.At<int>(l + 0x48)).SequenceEqual([36, 37]);
        foreach (var room in new[] { 1, 0 })
        {
            Give("Medkit", 1);
            (FakeGame.Room, FakeGame.Raised) = (room, false);
            Play();
            Check($"limits with room {room}", FakeGame.Raised && OwnLimits() && Balanced());
        }

        // Some fights put the backpack away. The item then goes to the temporary items.
        FakeGame.Temporary = true;
        Give("Medkit", 250);
        Play();
        Check("other limits stay", !FakeGame.Raised && OwnLimits());
        Check("temporary items", said.SequenceEqual([("250 Medkit added for this fight or mission only.", false)]) && FakeGame.Added.Count == 3 && Balanced(), said[0].Text);
        FakeGame.Temporary = false;
        Give("Medkit", 1);
        Play();
        Check("backpack again", said.SequenceEqual([("Medkit added.", false)]) && Balanced(), said[0].Text);

        foreach (var (name, fill, invalid) in new[] { ("fill", true, false), ("check", false, true) })
        {
            (FakeGame.FillFails, FakeGame.Invalid) = (fill, invalid);
            Give("Medkit", 3);
            Play();
            Check($"refused by {name}", said.SequenceEqual([("The game does not allow this item to be added.", true)]) && FakeGame.Added.Count == 0 && FakeGame.Inits == 1 && Balanced());
        }
        (FakeGame.FillFails, FakeGame.Invalid) = (false, false);

        // Without a player or a backpack the request waits.
        foreach (var (name, at) in new[] { ("player", game.Player + 0), ("backpack", game.Player + 0x470) })
        {
            Give("Medkit", 1);
            var hold = at == game.Player ? game.Dll + Layout.Player : at;
            var was = FakeGame.At<ulong>(hold);
            FakeGame.At<ulong>(hold) = 0;
            game.Frame(); game.Frame();
            var waited = FakeGame.Inits == 0;
            FakeGame.At<ulong>(hold) = was;
            Play();
            Check($"waits for the {name}", waited && said.SequenceEqual([("Medkit added.", false)]) && Balanced());
        }

        Give("Medkit", 1);
        for (var i = 0; i < 99; i++) trainer.Tick();
        Check("still waiting", said.Count == 0);
        trainer.Tick();
        Check("no response", said.SequenceEqual([("The game did not respond. Go back to the game and try again.", true)]));
        game.Frame();
        Check("cancelled after no response", FakeGame.Inits == 0);

        // Progress restarts the wait.
        Give("Medkit", 250);
        for (var i = 0; i < 2; i++) { for (var t = 0; t < 90; t++) trainer.Tick(); game.Frame(); }
        Play();
        Check("slow frames", said.SequenceEqual([("250 Medkit added.", false)]));

        // Losing the save drops the request.
        Give("Medkit", 1);
        var playerVariable = FakeGame.At<ulong>(game.Vars + 0x3348);
        FakeGame.At<ulong>(game.Vars + 0x3348) = 0;
        for (var i = 0; i < 10; i++) trainer.Tick();
        FakeGame.At<ulong>(game.Vars + 0x3348) = playerVariable;
        game.Frame();
        for (var i = 0; i < 200; i++) trainer.Tick();
        Check("save unloaded", said.Count == 0 && FakeGame.Inits == 0 && Fails(() => trainer.GiveItem(Entry("Medkit"), 1)) is null);
        Play();

        // Teleport and ray test run in the same frames.
        trainer.Run(Catalog.Get("save"));
        var home = game.Y;
        game.Y = home + 100;
        FakeGame.Ground = home;
        Give("Medkit", 250);
        var (rays, moves) = (FakeGame.Rays, FakeGame.Moves);
        trainer.Run(Catalog.Get("return"));
        for (var i = 0; i < 1000 && (trainer.Teleporting || said.Count == 0); i++) { game.Frame(); trainer.Tick(); }
        Check("with a teleport", FakeGame.Rays > rays && FakeGame.Moves > moves && game.Y == home && said.SequenceEqual([("250 Medkit added.", false)]) && Balanced(), game.Y);

        // A definition that is no longer in the catalog.
        var stale = Entry("Medkit");
        FakeGame.At<ulong>(game.Catalog + 8 * (ulong)stale.Index) = rifle;
        Check("stale definition refused", Fails(() => trainer.GiveItem(stale, 1))?.Contains("catalog changed") == true);
        FakeGame.At<ulong>(game.Catalog + 8 * (ulong)stale.Index) = medkit;

        Give("Medkit", 250);
        trainer.Dispose();
        game.Frame();
        Check("closing cancels", FakeGame.Inits == 0 && said.Count == 0);

        // A block left behind by a trainer that was closed by force must not carry out its old request.
        var first = new Trainer();
        first.Connect(memory, game.Dll, game.Engine);
        first.Write(Catalog.Get("speed"), 2);
        first.Switch(Catalog.Get("speed"), true);
        first.Pack!.Refresh();
        Reset();
        first.GiveItem(first.Pack.Catalog.First(d => d.Code == "Medkit"), 1);
        using var second = new Trainer();
        second.Connect(memory, game.Dll, game.Engine);
        second.Run(Catalog.Get("save"));
        second.Run(Catalog.Get("return"));
        game.Frame(); game.Frame();
        Check("old request reset", FakeGame.Inits == 0 && FakeGame.Added.Count == 0);
    }
}
