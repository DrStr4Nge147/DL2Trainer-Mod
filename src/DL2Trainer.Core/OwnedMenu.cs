using System.Globalization;

namespace DL2Trainer.Core;

/// <summary>The page with what the player has, without any drawing. It reads the game when shown, on request and after a change.</summary>
public sealed class OwnedMenu : Observable
{
    private readonly Trainer trainer;
    private readonly Action<string, bool> say;
    private readonly Action<OwnedItem, int> change;
    private Owned? source;
    private bool wasReady, loaded;
    private OwnedPlace place;
    private IReadOnlyList<OwnedItem> all = [], results = [];
    private OwnedItem? selected;
    private string query = "", countText = "", emptyTitle = "", emptyText = "", help = "";

    public OwnedMenu(Trainer trainer, Action<string, bool> say) : this(trainer, say, trainer.SetOwned) { }

    /// <param name="change">Changes an item; replaced by tests.</param>
    internal OwnedMenu(Trainer trainer, Action<string, bool> say, Action<OwnedItem, int> change)
    {
        (this.trainer, this.say, this.change) = (trainer, say, change);
        trainer.Removed += (text, error) => { Asking = false; if (Loaded) Refresh(); Tell(); say(text, error); };
        Show(null);
    }

    /// <summary>False while there is nothing to list; <see cref="EmptyTitle"/> then says why.</summary>
    public bool Loaded { get => loaded; private set => Set(ref loaded, value); }
    public string EmptyTitle { get => emptyTitle; private set => Set(ref emptyTitle, value); }
    public string EmptyText { get => emptyText; private set => Set(ref emptyText, value); }
    /// <summary>The keys of the current state, for the footer.</summary>
    public string Help { get => help; private set => Set(ref help, value); }

    public bool InBackpack => place == OwnedPlace.Backpack;
    public bool InStorage => place == OwnedPlace.Storage;
    public string CountText { get => countText; private set => Set(ref countText, value); }
    public IReadOnlyList<OwnedItem> Results { get => results; private set => Set(ref results, value); }
    public string Query { get => query; set { if (Set(ref query, value)) Filter(null); } }

    /// <summary>The new value of the selected item, as typed.</summary>
    public PackField Field { get; } = new("");
    public OwnedItem? Selected
    {
        get => selected;
        // The list reports no selection while its entries are replaced.
        set { if (value is not null) Choose(value); }
    }
    public bool CanChange => Selected is { Editable: not OwnedValue.None };
    public string FieldLabel => Selected is { } i && CanChange ? $"{i.Editable} (1 to {i.Highest.ToString("N0", CultureInfo.InvariantCulture)})" : "";

    // ---- Deleting ----

    private bool asking;
    /// <summary>The page asks whether the selected item should really go.</summary>
    public bool Asking { get => asking; private set { if (Set(ref asking, value)) Tell(); } }
    public string Question => Selected is { } i ? $"Delete all {i.Count.ToString("N0", CultureInfo.InvariantCulture)} of {i.FullName} from your {i.PlaceText}? This cannot be undone." : "";
    /// <summary>A deletion waits for the game's inventory to be opened.</summary>
    public bool Waiting => trainer.Removing is not null;
    public string WaitingText => trainer.Removing is { } i
        ? $"Waiting to delete {i.Count.ToString("N0", CultureInfo.InvariantCulture)} {i.FullName} from your {i.PlaceText}. Press Insert, then open the inventory in the game within a minute. If it is open already, close it and open it again." : "";
    /// <summary>Neither asking nor waiting: the page shows the selected item.</summary>
    public bool Idle => !Asking && !Waiting;

    private void Tell()
    {
        OnChanged(nameof(Question));
        OnChanged(nameof(Waiting));
        OnChanged(nameof(WaitingText));
        OnChanged(nameof(Idle));
    }

    /// <summary>The first step. It changes nothing.</summary>
    public void AskDelete()
    {
        if (Waiting || Selected is not { } item) return;
        if (!item.CanDelete) { say(item.KeepReason, true); return; }
        Asking = true;
    }

    public void Keep() => Asking = false;

    /// <summary>The second step, for the item the question named.</summary>
    public void ConfirmDelete()
    {
        if (!Asking || Selected is not { } item) return;
        Asking = false;
        string? problem = null;
        try { trainer.RemoveOwned(item); }
        catch (TrainerException e) { problem = e.Message; }
        if (problem is not null) { Refresh(); say(problem, true); }
        Tell();
    }

    public void CancelDelete()
    {
        if (!Waiting) return;
        try { trainer.CancelRemove(); say("Nothing was deleted.", false); }
        catch (TrainerException e) { say(e.Message, true); }
        Tell();
    }

    private void Choose(OwnedItem? item)
    {
        // The question was about the item as it was.
        if (!ReferenceEquals(item, selected)) Asking = false;
        var same = ReferenceEquals(item, selected);
        selected = item;
        if (!same || item is null) Field.Value = CanChange ? item!.Current.ToString(CultureInfo.InvariantCulture) : "";
        if (same) return;
        Field.IsInvalid = false;
        OnChanged(nameof(Selected));
        OnChanged(nameof(CanChange));
        OnChanged(nameof(FieldLabel));
    }

    // ---- Reading ----

    /// <summary>
    /// Call a few times a second while the page is visible. Loads after connecting or loading a save, and tries
    /// again while the items cannot be read, because the game fills them in a little later.
    /// </summary>
    public void Watch()
    {
        if (!ReferenceEquals(trainer.Owned, source) || trainer.Ready != wasReady || (trainer.Ready && !Loaded)) Refresh();
    }

    /// <summary>The page came into view.</summary>
    public void Shown() => Refresh();

    public void Open(OwnedPlace to)
    {
        if (to == place) return;
        place = to;
        OnChanged(nameof(InBackpack));
        OnChanged(nameof(InStorage));
        Choose(null);
        Refresh();
    }

    public void SwitchPlace() => Open(InBackpack ? OwnedPlace.Storage : OwnedPlace.Backpack);

    /// <summary>Reads the items again. The search and, where it is still there, the selected item stay.</summary>
    public void Refresh()
    {
        (source, wasReady) = (trainer.Owned, trainer.Ready);
        Asking = false;
        string? problem = null;
        IReadOnlyList<OwnedItem>? found = null;
        if (source is not null && trainer.Ready)
        {
            try { found = source.Read(place); }
            catch (TrainerException e) { problem = e.Message; }
        }
        all = found ?? [];
        Loaded = found is not null;
        Filter(selected);
        Show(problem);
        Tell();
    }

    /// <param name="keep">The item to select again if it is still listed.</param>
    private void Filter(OwnedItem? keep)
    {
        var words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var row = keep is null ? 0 : Math.Max(0, Index(keep));
        Results = [.. all.Where(i => words.All(w => $"{i.FullName} {i.Code} {i.KindText} {i.QualityText}".Contains(w, StringComparison.OrdinalIgnoreCase)))];
        CountText = Results.Count switch { 0 => all.Count == 0 ? "Nothing here" : "No matches", 1 => "1 item", var n => $"{n.ToString("N0", CultureInfo.InvariantCulture)} items" };
        Choose(Results.Count == 0 ? null : Results.FirstOrDefault(i => keep?.IsSame(i) == true) ?? Results[Math.Min(row, Results.Count - 1)]);
        // The list drops its selection when its entries are replaced, also when the item stays the same.
        OnChanged(nameof(Selected));
    }

    private int Index(OwnedItem item)
    {
        for (var i = 0; i < Results.Count; i++) if (ReferenceEquals(Results[i], item)) return i;
        return -1;
    }

    private void Show(string? problem)
    {
        (EmptyTitle, EmptyText) = Loaded ? ("", "")
            : source is null ? ("Not connected", "Start Dying Light 2 and load your save.")
            : problem is not null ? ("Your items could not be read", problem)
            : ("Save not loaded", "Load your save, then press F5.");
        Help = Loaded ? "Enter: change   Ctrl+Delete: delete   F2: backpack or storage   F5: refresh" : "F5: refresh   Tab: next page";
    }

    // ---- Doing things ----

    public void Move(int way)
    {
        if (Results.Count == 0) return;
        Choose(Results[Math.Clamp((Selected is { } s ? Index(s) : 0) + way, 0, Results.Count - 1)]);
    }

    /// <summary>Clears the search. Returns false when there was nothing to clear.</summary>
    public bool Back()
    {
        if (!Loaded || Query == "") return false;
        Query = "";
        return true;
    }

    /// <summary>Puts the typed value into the game. Returns false if that did not work.</summary>
    public bool Apply()
    {
        if (Selected is not { } item) return false;
        if (!CanChange) { say(item.Reason, true); return false; }
        if (!int.TryParse(Field.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1 || value > item.Highest)
        {
            Field.IsInvalid = true;
            say(item.Rule, true);
            return false;
        }
        var what = item.Editable.ToString();
        if (value == item.Current) { say($"{what} is already {item.ValueText}.", false); return true; }
        string? problem = null;
        try { change(item, value); }
        catch (TrainerException e) { problem = e.Message; }
        Refresh();
        say(problem ?? $"{item.Title}: {what.ToLowerInvariant()} set to {value.ToString("N0", CultureInfo.InvariantCulture)}.", problem is not null);
        return problem is null;
    }
}
