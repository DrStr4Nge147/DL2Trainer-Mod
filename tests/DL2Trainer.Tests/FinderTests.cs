using System.IO.Compression;
using System.Text;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>Reading where things are, pointing the way to them, and the page with both.</summary>
internal static class FinderTests
{
    /// <summary>A location file in the game's form: pointers are offsets plus 1, and names follow their records.</summary>
    private static byte[] LocationFile(params (string? Name, float X, float Y, float Z)[] places)
    {
        const int size = 0x140;
        var data = new byte[0x20 + places.Length * (8 + size)];
        BitConverter.GetBytes(0x21UL | 0x39UL << 48).CopyTo(data, 0);
        BitConverter.GetBytes(places.Length).CopyTo(data, 8);
        for (var i = 0; i < places.Length; i++)
        {
            var record = 0x20 + places.Length * 8 + i * size;
            BitConverter.GetBytes((ulong)record + 1).CopyTo(data, 0x20 + i * 8);
            BitConverter.GetBytes(places[i].X).CopyTo(data, record + Places.MatrixAt + 0x0C);
            BitConverter.GetBytes(places[i].Y).CopyTo(data, record + Places.MatrixAt + 0x1C);
            BitConverter.GetBytes(places[i].Z).CopyTo(data, record + Places.MatrixAt + 0x2C);
            if (places[i].Name is not { } name) continue;
            BitConverter.GetBytes((ulong)record + 0x111).CopyTo(data, record + Places.NameAt);
            Encoding.Latin1.GetBytes(name).CopyTo(data, record + 0x110);
        }
        return data;
    }

    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("finder " + name, ok, detail);
        static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }

        // ---- The location file ----
        var file = LocationFile((null, 1, 1, 1), ("Collectable_Inhibitor_OW_001", 100, 5, 0), ("facility_metro_active", 2, 2, 2), ("Collectable_Inhibitor_GRE_Q_010", 0, 40, 30),
            ("Collectable_Inhibitor_Plus_027", 0, 0, 20), ("Collectable_Inhibitor_Odd_001", 3, 3, 3), ("Collectable_Inhibitor_", 3, 3, 3), ("Collectable_Inhibitor_MS_002", -10, 0, 0));
        var places = Places.Parse(file);
        Check("only known inhibitors", places.Select(p => p.Title).SequenceEqual(["Open world 1", "GRE quarantine 10", "New Game+ 27", "Metro station 2"]), string.Join(", ", places.Select(p => p.Title)));
        Check("own position", places[0] is { X: 100, Y: 5, Z: 0, Map: "city", Set: Places.Inhibitors } && places[1] is { X: 0, Y: 40, Z: 30 } && places[2].Set == Places.Plus, places[0]);
        // The first record is of another kind and has something else where the name would be.
        var other = (byte[])file.Clone();
        BitConverter.GetBytes(0x3F80_0000_0000_0007UL).CopyTo(other, 0x20 + 8 * 8 + Places.NameAt);
        Check("other kinds of records skipped", Places.Parse(other).SequenceEqual(places));
        Check("cut off file refused", Throws(() => Places.Parse(file[..0x90])));
        Check("not a number refused", Throws(() => Places.Parse(LocationFile(("Collectable_Inhibitor_OW_001", float.NaN, 0, 0)))));

        var folder = Path.Combine(Path.GetTempPath(), "DL2TrainerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var pak = Path.Combine(folder, "data1.pak");
        using (var zip = ZipFile.Open(pak, ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry(Places.Entry).Open()) entry.Write(file);
        Check("from the archive", new Places(() => pak, NoText).All.Take(4).SequenceEqual(places));
        File.WriteAllText(pak, "broken");
        Check("damaged or missing archive", Inhibitors(() => pak) == 0 && Inhibitors(() => null) == 0 && Inhibitors(() => pak + "x") == 0);
        Directory.Delete(folder, true);
        Check("archive next to the game", Places.ArchiveFor(@"C:\G\ph\work\bin\x64\game.dll") == @"C:\G\ph\source\data1.pak", Places.ArchiveFor(@"C:\G\ph\work\bin\x64\game.dll"));

        // ---- The table ----
        var table = new Places(() => null, NoText).All;
        int Count(string map, string set) => table.Count(p => p.Map == map && p.Set == set);
        Check("table, city", Count("city", Places.Postcards) == 71 && Count("city", Places.Tapes) == 61 && Count("city", Places.Notes) == 95 && Count("city", Places.MainQuests) == 31 && Count("city", Places.SideQuests) == 180);
        Check("table, Bloody Ties", Count("dlc_opera", Places.Postcards) == 0 && Count("dlc_opera", Places.Tapes) == 4 && Count("dlc_opera", Places.Notes) == 26 && Count("dlc_opera", Places.MainQuests) == 3 && Count("dlc_opera", Places.SideQuests) == 16);
        Check("table is sound", table.All(p => p.Title.Length > 0 && !p.Title.Contains('&') && float.IsFinite(p.X + p.Y + p.Z)) && table.DistinctBy(p => (p.Map, p.Id, p.X, p.Y, p.Z)).Count() == table.Count);
        // The title comes from the game, so without its texts the file name is shown.
        var titled = new Places(() => null, k => k == "obj_7106479247487228963_text" ? "Backstory" : "").All;
        Check("quest by its title", titled.Single(p => p.Title.StartsWith("Backstory")) is { Title: "Backstory (Rune)", Map: "dlc_opera", Set: Places.SideQuests, Id: "dlc1_mq_rune" });
        var quests = new Places(() => null, NoText).Quests;
        Check("every start belongs to a quest", table.Where(p => Places.HasQuests(p.Set)).All(p => quests.TryGetValue(p.Id, out var q) && q.Set == p.Set) && quests.Values.All(q => q.Node != 0 && q.Goals.All(g => g.Map is "city" or "dlc_opera" && float.IsFinite(g.X + g.Y + g.Z))));
        Check("unknown line refused", Throws(() => Quest.Table("other\tx\n", NoText)));
        var named = Places.Table("city\tNote\tCollectable_ITEM_a_b\t&K_N&\t1.5\t-2\t3\r\ncity\tTape\tCollectable_Tape_c\t&None&  (place 1 of 2)\t1\t2\t3\ncity\tSide quest\tthe_quest\t&None& (Hilda)\t1\t2\t3\n", k => k == "K_N" ? "A letter " : "").ToList();
        Check("names", named.Select(p => p.Title).SequenceEqual(["A letter", "Tape c  (place 1 of 2)", "the quest (Hilda)"]) && named[0] is { X: 1.5f, Y: -2, Z: 3 }, string.Join('|', named.Select(p => p.Title)));

        // ---- The game ----
        var game = new FakeGame();
        game.Variable(0x3348, VarKind.Bool, 0);
        foreach (var (o, k) in new[] { (0x1258u, VarKind.Bool), (0x9278u, VarKind.Float), (0x1E78u, VarKind.Float) }) game.Variable(o, k, 0); // used by landing
        var catalog = new[] { "Craftplan_Medkit", "Collectable_Inhibitor_OW_001", "Collectable_Inhibitor_MS_002", "Collectable_Inhibitor_GRE_Q_010", "Collectable_Inhibitor_Plus_027" };
        game.AddContainers();
        game.SetCatalog([.. catalog.Select((c, i) => game.Definition(c, i))]);
        var reader = new Game(game.Memory, game.Dll, game.Engine);
        Check("no list of collectibles", reader.Collected("") is null);
        game.SetCollected();
        Check("nothing collected", reader.Collected("") is { Count: 0 });
        game.SetCollected(0, 2);
        Check("collected, by start of the name", reader.Collected(Places.Prefix) is { } c1 && c1.SetEquals(["Collectable_Inhibitor_MS_002"]) && reader.Collected("")!.Count == 2);
        game.SetCollected(2, 99);
        Check("unknown index: not trusted", reader.Collected(Places.Prefix) is null);
        game.SetCollected(2);

        Check("no map", reader.Map() is null);
        game.SetMap("ph/source/data/maps/dlc_opera/dlc_opera.city");
        Check("map of the DLC", reader.Map() == "dlc_opera", reader.Map());

        game.SetMap("ph/source/data/maps/prologue/prologue.city");

        // ---- Without a view, the body decides ----
        using var trainer = new Trainer();
        var said = new List<string>();
        trainer.Finder.Found += said.Add;
        var menu = new Menu(trainer, new Preferences(trainer, null), () => 0);
        var page = menu.Finder;
        var left = 0;
        menu.Leave += () => left++;
        menu.Select(menu.FinderPage);
        Check("not connected", menu.OnFinder && !page.Loaded && page.EmptyTitle == "Not connected" && !page.Back());
        page.Toggle(); page.Teleport(); page.Move(1);
        Check("nothing to choose", trainer.Finder.Target is null && !trainer.Teleporting);

        trainer.Connect(game.Memory, game.Dll, game.Engine);
        menu.Refresh();
        Check("no archive: the rest is listed", page.Loaded && page.CountText == "None on this map" && page.Note.StartsWith("These are in the city") && page.EmptyTitle == "", page.EmptyTitle);
        trainer.Places = PlacesOf(file);
        menu.Refresh();
        Check("other map: list without distances", page.Loaded && page.Results.Count == 2 && page.Results.All(r => r.Distance == "") && page.Note.Contains("Villedor") && !page.CanTeleport, page.Note);
        page.Toggle();
        Check("other map: chosen but no arrow", trainer.Finder.Target is not null && trainer.Finder.Point() is null && left == 0);
        page.Teleport();
        Check("other map: no teleport", menu is { Message: "Go to the city first.", MessageIsError: true } && !trainer.Teleporting, menu.Message);
        page.Stop();
        Check("arrow off", trainer.Finder.Target is null && !page.Tracking);

        // ---- The other lists, on both maps ----
        game.SetMap("ph/source/data/maps/dlc_opera/dlc_opera.city");
        page.Refresh();
        PlaceSet Set(string name) => page.Sets.Single(s => s.Name == name);
        page.Open(Set(Places.Notes));
        Check("notes of the DLC", page.Results.Count == 26 && page.CountText.StartsWith("24 left") && page.Results.All(r => r.Place.Map == "dlc_opera" && r.Distance != "") && page.CanTeleport, page.CountText);
        page.Open(Set(Places.Postcards));
        Check("no postcards in the DLC", page.Results.Count == 0 && page.CountText == "None on this map" && page.Note.Contains("Carnage Hall"), page.Note);
        page.SwitchSet();
        Check("next list", Set(Places.Tapes).IsOpen && page.Sets.Count(s => s.IsOpen) == 1 && page.Results.Count == 4);
        page.Open(Set(Places.MainQuests));
        Check("main quests of the DLC", page.Results.Count == 3 && page.CountText == "3 listed", page.CountText);
        page.Open(Set(Places.SideQuests));
        page.Toggle();
        Check("arrow to a side quest of the DLC", trainer.Finder.Point() is not null && page.CountText == "16 listed" && page.Note.Contains("does not say"), page.CountText);
        game.SetMap("ph/source/data/maps/city/city.city");
        Check("no arrow on the other map", trainer.Finder.Point() is null);
        page.Watch();
        Check("the list follows the map", page.Results.Count == 180 && page.Results.All(r => r.Place.Map == "city"), page.Results.Count);
        page.Stop();
        page.Open(Set(Places.Inhibitors));
        left = 0;

        // The body's X column points left and its Z column ahead. Here it looks along +Z, with +X to the left.
        game.SetMap("ph/source/data/maps/city/city.city");
        game.Stand(0, 0, 0, 1, 0);
        menu.Refresh();
        Check("nearest first", page.Results.Select(r => r.Title).SequenceEqual(["GRE quarantine 10", "Open world 1"]), string.Join(", ", page.Results.Select(r => $"{r.Title} {r.Distance}")));
        Check("distance and height", page.Results[0] is { Distance: "50 m", Height: "40 m up" } && page.Results[1].Distance == "100 m", page.Results[0].Distance);
        Check("counts", page.CountText == "2 left, 1 of 3 collected" && page.Note == "", page.CountText);

        double Angle(float x, float z) => Math.Round(trainer.Finder.To(new Place("", "", "", "", x, 0, z))!.Value.Angle);
        Check("body: ahead, left, right, behind", Angle(0, 9) == 0 && Angle(9, 0) == -90 && Angle(-9, 0) == 90 && Math.Abs(Angle(0, -9)) == 180, $"{Angle(0, 9)} {Angle(9, 0)} {Angle(-9, 0)} {Angle(0, -9)}");
        Check("levels", new Direction(0, 5, 1.2f).HeightText == "same level" && new Direction(0, 5, -7.6f).HeightText == "8 m down");

        // ---- The view, as read from the game: eye at 53.2, 98.6, -47.4, looking to -0.286, -0.132, -0.949 ----
        game.Stand(53.2f, 97.08f, -47.39f, 1, 0);
        game.SetView((0.958f, -0.014f, -0.287f), (-0.024f, 0.991f, -0.131f), (-0.286f, -0.132f, -0.949f), (53.2f, 98.61f, -47.39f));
        Check("view: ahead", Math.Abs(Angle(53.2f - 28.6f, -47.39f - 94.9f)) <= 1, Angle(53.2f - 28.6f, -47.39f - 94.9f));
        Check("view: right and left", Math.Abs(Angle(53.2f + 95.8f, -47.39f - 28.7f) - 90) <= 1 && Math.Abs(Angle(53.2f - 95.8f, -47.39f + 28.7f) + 90) <= 1, Angle(53.2f + 95.8f, -47.39f - 28.7f));
        game.SetView((0.958f, -0.014f, -0.287f), (-0.024f, 0.991f, -0.131f), (-0.286f, -0.132f, -0.949f), (500, 98.61f, -47.39f));
        Check("view of something else: the body", Angle(53.2f, 0) == 0, Angle(53.2f, 0));

        // ---- Choosing and collecting ----
        game.Stand(0, 0, 0, 1, 0);
        page.Refresh();
        page.Query = "open";
        Check("search", page.Results.Count == 1 && page.Selected!.Title == "Open world 1" && page.Back() && page.Results.Count == 2 && page.Selected.Title == "Open world 1");
        page.Move(-1);
        page.Toggle();
        Check("arrow on", page.Selected is { IsTarget: true, Title: "GRE quarantine 10" } && left == 1 && trainer.Finder.Point() is { Angle: 0, Distance: 50, Height: 40 }, trainer.Finder.Point());
        void Ticks(int n) { for (var i = 0; i < n; i++) trainer.Tick(); }
        Ticks(40);
        Check("still to be collected", said.Count == 0 && trainer.Finder.Target?.Title == "GRE quarantine 10");
        game.SetCollected(2, 3);
        Ticks(25);
        Check("goes on to the next one", said.SequenceEqual(["GRE quarantine 10 collected. Next: Open world 1."]) && trainer.Finder.Target?.Title == "Open world 1" && page.Results is [{ IsTarget: true }], string.Join('|', said));
        game.SetCollected(1, 2, 3);
        Ticks(25);
        Check("last one", said[^1] == "Open world 1 collected. That was the last one." && trainer.Finder.Target is null && page.Results.Count == 0 && page.CountText == "All collected", page.CountText);
        page.Open(page.Sets[^1]);
        Check("New Game+ apart", page.Sets.Single(s => s.IsOpen).Name == Places.Plus && page.Results is [{ Title: "New Game+ 27" }] && page.Note.Contains("New Game+"), page.Note);
        page.SwitchSet();
        game.SetCollected(99);
        page.Refresh();
        Check("unknown state: all of them", page.Results.Count == 3 && page.Note.StartsWith("The game does not say"), page.Note);

        // ---- Teleport ----
        FakeGame.Ground = 38;
        page.Selected = page.Results.Single(r => r.Title == "GRE quarantine 10");
        page.Teleport();
        Check("teleport starts", trainer.Teleporting && left == 2, menu.Message);
        for (var i = 0; i < 1500 && trainer.Teleporting; i++) { game.Frame(); trainer.Tick(); }
        Check("teleport lands", !trainer.Teleporting && Math.Abs(game.Y - 38) < 0.1f && FakeGame.At<float>(game.Matrix + 0x2C) == 30, game.Y);
        FakeGame.Ground = null;

        page.Toggle();
        page.Stop();

        // ---- How far the quests are: Backstory, with one of its four posters taken ----
        const ulong quest = 7106479247706024140, begin = 7106488750956745285, end = 7106489714591474894, lastBegin = 7106490900431710501, lastEnd = 7106491196850877820,
            backstage = 7106858028354955555, garden = 7106858059973312592, hall = 7106858071946245650, entrance = 7106490290009101650, talk = 7106490878301042451;
        game.SetMap("ph/source/data/maps/dlc_opera/dlc_opera.city");
        game.Stand(0, 100, -180, 1, 0);
        page.Open(Set(Places.SideQuests));
        Check("story not readable: all quests at their start", !trainer.Finder.KnowsQuests && page.CountText == "16 listed" && page.Note.StartsWith("The game does not say"), page.CountText);
        game.SetStory((quest, 1), (begin, 0), (end, 0), (lastBegin, 0), (lastEnd, 0), (backstage, 0), (garden, 0), (hall, 0), (entrance, 1), (talk, 0));
        IEnumerable<PlaceView> Rune() => page.Results.Where(r => r.Place.Id == "dlc1_mq_rune");
        page.Refresh();
        Check("not started: at the start, even with an active step", trainer.Finder.KnowsQuests && Rune().Single() is { Title: "dlc1 mq rune (Rune)", Place.Step: 0 } && page.CountText == "16 left, 0 finished", page.CountText);
        page.Selected = Rune().Single();
        page.Toggle();
        said.Clear();
        Ticks(40);
        Check("waits for the start", trainer.Finder.Target is { Step: 0 } && said.Count == 0);
        foreach (var (id, state) in new[] { (begin, (byte)2), (entrance, (byte)2), (backstage, (byte)1), (garden, (byte)1), (hall, (byte)1) }) game.SetStep(id, state);
        page.Refresh();
        Check("started: its next steps come first", page.Results.Take(3).Select(r => r.Place.Step).SequenceEqual([backstage, garden, hall]) && Rune().Count() == 3 && page.CountText == "16 left, 0 finished", string.Join(", ", page.Results.Take(4).Select(r => r.Title)));
        Ticks(25);
        Check("arrow goes on from the start to the nearest step", trainer.Finder.Target?.Step == backstage && said.Count == 1 && said[0].StartsWith("Next: "), string.Join('|', said));
        game.SetStep(backstage, 2);
        Ticks(25);
        Check("taken: on to the next one", trainer.Finder.Target?.Step == garden && page.Results.Count(r => r.Place.Id == "dlc1_mq_rune") == 2, trainer.Finder.Target);
        game.SetStep(garden, 2); game.SetStep(hall, 2);
        Ticks(20);
        Check("between two steps the arrow stays", trainer.Finder.Target?.Step == garden);
        foreach (var (id, state) in new[] { (end, (byte)2), (lastBegin, (byte)2), (talk, (byte)1) }) game.SetStep(id, state);
        Ticks(25);
        Check("last step", trainer.Finder.Target?.Step == talk);
        game.SetStep(talk, 2);
        Ticks(300);
        Check("no next step for long: the arrow goes away", trainer.Finder.Target is null && said[^1].Contains("no known place"), said[^1]);
        page.Refresh();
        Check("started without a known place", Rune().Single().Title.Contains("started, next place not known"), Rune().First().Title);
        page.Selected = Rune().Single();
        page.Toggle();
        game.SetStep(quest, 2);
        Ticks(25);
        Check("finished: left out", trainer.Finder.Target is null && said[^1] == "dlc1 mq rune finished." && !Rune().Any() && page.CountText == "15 left, 1 finished", page.CountText);
        game.SetStep(quest, 3);
        page.Refresh();
        Check("skipped counts as over", !Rune().Any());
        game.SetStory((quest, 1), (begin, 2), (end, 0), (entrance, 1), (backstage, 1), (garden, 1), (hall, 1));
        page.Refresh();
        Check("all four posters, each with its name", Rune().Count() == 4 && Rune().Any(r => r.Title.Contains(": Entrance note (")), string.Join(", ", Rune().Select(r => r.Title)));
        // Loading a save makes the story anew.
        game.SetStory((quest, 1), (begin, 2), (garden, 1));
        page.Refresh();
        Check("other save", Rune().Single().Place.Step == garden);
        game.SetStep(quest, 9);
        page.Refresh();
        Check("unknown state: listed at the start", Rune().Single().Place.Step == 0);
        page.Toggle();

        trainer.Dispose();
        menu.Refresh();
        Check("closed", trainer.Finder.Target is null && !page.Loaded && page.Results.Count == 0);
    }

    private static string NoText(string key) => "";
    private static int Inhibitors(Func<string?> archive) => new Places(archive, NoText).All.Count(p => p.Set is Places.Inhibitors or Places.Plus);

    private static Places PlacesOf(byte[] file)
    {
        var folder = Path.Combine(Path.GetTempPath(), "DL2TrainerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var pak = Path.Combine(folder, "data1.pak");
        using (var zip = ZipFile.Open(pak, ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry(Places.Entry).Open()) entry.Write(file);
        var places = new Places(() => pak, NoText);
        _ = places.All;
        Directory.Delete(folder, true);
        return places;
    }
}
