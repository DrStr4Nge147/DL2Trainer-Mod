using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The page that adds items, without drawing.</summary>
internal static class PackMenuTests
{
    public static void Run(Action<string, bool, object?> report)
    {
        void Check(string name, bool ok, object? detail = null) => report("page " + name, ok, detail);

        var game = new FakeGame();
        game.AddContainers();
        var levels = game.Levels.Values.ToList();
        var first = levels.Count + 1;
        ulong[] things = [game.Definition("Pipe", first), game.Definition("Axe", first + 1), game.Definition("Medkit", first + 2)];
        game.SetCatalog([.. levels, 0, .. things]);

        using var trainer = new Trainer();
        var menu = new Menu(trainer, new Preferences(trainer, null), () => 0);
        var page = menu.Inventory;
        menu.Select(menu.InventoryPage);
        Check("not connected", menu.OnInventory && menu.Page.Name == "Add item" && page.EmptyTitle == "Not connected" && page.Picker is null);
        Check("nothing to clear", !page.Back());
        trainer.Connect(game.Memory, game.Dll, game.Engine);
        menu.Refresh();
        Check("loads once connected", page.Picker is { Quantity.Value: "1" } && page.EmptyTitle == "" && page.Help.Contains("Enter: add it"), page.EmptyTitle);
        var offered = page.Picker!.Results;
        Check("offers items, never index 0", offered.Count == levels.Count + 2 && offered.All(d => d.Index != 0), offered.Count);
        Check("blueprints last", offered.Any(d => d.IsPlan) && !offered[0].IsPlan && offered.SkipWhile(d => !d.IsPlan).All(d => d.IsPlan), string.Join(' ', offered.Select(d => d.Detail)));

        // The fake game has no save variable, so the trainer refuses; the page shows why.
        page.Picker.Choose();
        Check("problem becomes a message", menu.MessageIsError && menu.Message == "Load your save first." && page.Picker is not null, menu.Message);

        // A save that is not loaded.
        var type = FakeGame.At<ulong>(game.Box);
        FakeGame.At<ulong>(game.Box) = 0;
        page.Shown();
        Check("save not loaded", page.EmptyTitle == "Save not loaded" && page.Picker is null, page.EmptyTitle);
        FakeGame.At<ulong>(game.Box) = type;
        page.Refresh();
        Check("refresh finds the save", page.Picker is not null && page.EmptyTitle == "");

        // With the game call replaced.
        var given = new List<(string Code, int Quantity)>();
        var said = new List<(string Text, bool Error)>();
        var adding = new PackMenu(trainer, (text, error) => said.Add((text, error)), (d, n) => given.Add((d.Code, n)));
        adding.Shown();
        var picker = adding.Picker!;
        picker.Query = "Medkit";
        Check("search", picker.Results is [{ Code: "Medkit" }] && picker.CountText == "1 match", picker.CountText);
        foreach (var wrong in new[] { "0", "10000", "-1", "1.5", "many", "" })
        {
            picker.Quantity!.Value = wrong;
            picker.Choose();
            Check($"quantity '{wrong}' refused", given.Count == 0 && picker.Quantity.IsInvalid && said[^1] == ("Quantity must be a whole number from 1 to 9,999.", true), said[^1].Text);
        }
        picker.Quantity!.Value = "9999";
        Check("typing clears the mark", !picker.Quantity.IsInvalid);
        picker.Choose();
        picker.Quantity.Value = "5";
        picker.Choose();
        Check("adds and stays open", given.SequenceEqual([("Medkit", 9999), ("Medkit", 5)]) && ReferenceEquals(adding.Picker, picker));
        adding.Refresh();
        Check("refresh keeps an unchanged list", ReferenceEquals(adding.Picker, picker));

        // A catalog that moved is offered anew, with what was typed.
        game.SetCatalog([.. levels, 0, .. things]);
        adding.Refresh();
        Check("changed catalog keeps the search and quantity", !ReferenceEquals(adding.Picker, picker) && adding.Picker is { Query: "Medkit", Quantity.Value: "5" }
            && adding.Picker.Results is [{ Code: "Medkit" }]);
        adding.Picker!.Choose();
        Check("adds from the new list", given.Count == 3 && given[^1] == ("Medkit", 5));
        Check("back clears the search once", adding.Back() && adding.Picker.Query == "" && !adding.Back());

        trainer.Dispose();
        adding.Watch();
        Check("disconnect drops the list", adding.Picker is null && adding.EmptyTitle == "Not connected");
    }
}
