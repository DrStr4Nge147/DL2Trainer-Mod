namespace DL2Trainer.Core;

/// <summary>One line of the Finder page.</summary>
public sealed class PlaceView(Place place) : Observable
{
    private string distance = "", height = "";
    private bool isTarget;
    public Place Place { get; } = place;
    public string Title => Place.Title;
    public string Distance { get => distance; set => Set(ref distance, value); }
    public string Height { get => height; set => Set(ref height, value); }
    /// <summary>The arrow points to it.</summary>
    public bool IsTarget { get => isTarget; set => Set(ref isTarget, value); }
}

/// <summary>One of the lists of the Finder page.</summary>
public sealed class PlaceSet(string name) : Observable
{
    private bool isOpen;
    public string Name { get; } = name;
    public bool IsOpen { get => isOpen; internal set => Set(ref isOpen, value); }
}

/// <summary>The page with what is still to be found, without any drawing. It only reads the game.</summary>
public sealed class FinderMenu : Observable
{
    private readonly Trainer trainer;
    private readonly Action<string, bool> say;
    private Places? source;
    private IReadOnlySet<string>? collected;
    private bool wasReady, loaded;
    /// <summary>The map the player was on, or null, and the one that is listed.</summary>
    private string? wasOn;
    private string map = Places.City;
    private PlaceSet open;
    private IReadOnlyList<PlaceView> all = [], results = [];
    private PlaceView? selected;
    private string query = "", countText = "", note = "", emptyTitle = "", emptyText = "", help = "";

    public FinderMenu(Trainer trainer, Action<string, bool> say)
    {
        (this.trainer, this.say) = (trainer, say);
        open = Sets[0];
        open.IsOpen = true;
        trainer.Finder.TargetChanged += Mark;
        // The list no longer has what was just collected.
        trainer.Finder.Found += _ => { if (Loaded) Refresh(); };
        Refresh();
    }

    /// <summary>The place was chosen, so the player should get back to the game.</summary>
    public event Action? Leave;

    /// <summary>False while there is nothing to list; <see cref="EmptyTitle"/> then says why.</summary>
    public bool Loaded { get => loaded; private set => Set(ref loaded, value); }
    public string EmptyTitle { get => emptyTitle; private set => Set(ref emptyTitle, value); }
    public string EmptyText { get => emptyText; private set => Set(ref emptyText, value); }
    /// <summary>The keys of the current state, for the footer.</summary>
    public string Help { get => help; private set => Set(ref help, value); }
    /// <summary>Something to know about the list, or empty.</summary>
    public string Note { get => note; private set => Set(ref note, value); }

    public IReadOnlyList<PlaceSet> Sets { get; } = [.. Places.Sets.Select(s => new PlaceSet(s))];
    private bool OnMap => wasOn == map;
    public string CountText { get => countText; private set => Set(ref countText, value); }
    public IReadOnlyList<PlaceView> Results { get => results; private set => Set(ref results, value); }
    public string Query { get => query; set { if (Set(ref query, value)) Filter(); } }
    public PlaceView? Selected
    {
        get => selected;
        // The list reports no selection while its entries are replaced.
        set { if (value is not null) Choose(value); }
    }
    public bool Tracking => trainer.Finder.Target is not null;
    public string TargetText => trainer.Finder.Target is { } t ? $"The arrow points to {t.Title}" : "Choose a line to get an arrow to it";
    public bool CanTeleport => Selected is not null && OnMap;

    private void Choose(PlaceView? view)
    {
        if (ReferenceEquals(view, selected)) return;
        selected = view;
        OnChanged(nameof(Selected));
        OnChanged(nameof(CanTeleport));
    }

    private void Mark()
    {
        foreach (var v in all) v.IsTarget = v.Place == trainer.Finder.Target;
        OnChanged(nameof(Tracking));
        OnChanged(nameof(TargetText));
    }

    // ---- Reading ----

    /// <summary>Call a few times a second while the page is visible.</summary>
    public void Watch()
    {
        if (!ReferenceEquals(trainer.Places, source) || trainer.Ready != wasReady || trainer.Finder.Map != wasOn) Refresh();
        else Measure();
    }

    /// <summary>The page came into view.</summary>
    public void Shown() => Refresh();

    public void Open(PlaceSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (set == open) return;
        open.IsOpen = false;
        open = set;
        open.IsOpen = true;
        Choose(null);
        Refresh();
    }

    public void SwitchSet()
    {
        var at = 0;
        while (Sets[at] != open) at++;
        Open(Sets[(at + 1) % Sets.Count]);
    }

    /// <summary>Reads again what is left and sorts it by distance. The search and the selected place stay.</summary>
    public void Refresh()
    {
        (source, wasReady, wasOn) = (trainer.Places, trainer.Ready, trainer.Finder.Map);
        map = wasOn ?? Places.City;
        var ready = source is not null && wasReady;
        collected = ready ? trainer.Game!.Collected(Places.Prefix) : null;
        var known = ready && source!.All.Count > 0;
        all = known ? [.. trainer.Finder.Left(open.Name, map, collected).Select(p => new PlaceView(p))] : [];
        Loaded = known;
        Note = !known ? ""
            : !OnMap ? "These are in the city of Villedor. Go there to see distances and the arrow."
            : Total == 0 ? $"There are none in {Places.MapName(map)}."
            : Places.HasQuests(open.Name) ? trainer.Finder.KnowsQuests
                ? "Quests you have started are first, at their next step. The others are where they start, which may not be unlocked yet."
                : "The game does not say how far your quests are, so all of them are listed where they start."
            : collected is null ? "The game does not say what you have already collected, so all of them are listed."
            : open.Name == Places.Plus ? "These are only there in New Game+."
            : "";
        (EmptyTitle, EmptyText) = known ? ("", "")
            : source is null ? ("Not connected", "Start Dying Light 2 and load your save.")
            : !wasReady ? ("Save not loaded", "Load your save, then press F5.")
            : ("The locations could not be read", "The game's file with the locations is missing or different than expected.");
        Help = known ? "Enter: arrow on or off   Ctrl+Enter: teleport   F2: next list   F5: refresh" : "F5: refresh   Tab: next page";
        Mark();
        Measure();
        Filter();
    }

    private void Measure()
    {
        foreach (var v in all)
        {
            var way = OnMap ? trainer.Finder.To(v.Place) : null;
            (v.Distance, v.Height) = way is { } w ? (w.DistanceText, w.HeightText) : ("", "");
        }
    }

    /// <summary>What can be in one of two places counts once.</summary>
    private static int Count(IEnumerable<Place> places) => places.Select(p => p.Id).Distinct().Count();
    private int Total => Count(source?.All.Where(p => p.Set == open.Name && p.Map == map) ?? []);

    private void Filter()
    {
        var words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var keep = selected?.Place;
        Results = [.. all.Where(v => words.All(w => $"{v.Title} {v.Place.Id}".Contains(w, StringComparison.OrdinalIgnoreCase)))];
        var total = Total;
        CountText = Results.Count == 0 && all.Count > 0 ? "No matches"
            : all.Count == 0 && Loaded ? total == 0 ? "None on this map" : Places.HasQuests(open.Name) ? "All finished" : "All collected"
            : Places.HasQuests(open.Name) && trainer.Finder.KnowsQuests ? $"{Count(Results.Select(v => v.Place))} left, {trainer.Finder.FinishedQuests(open.Name, map)} finished"
            : collected is null || Places.HasQuests(open.Name) ? $"{Results.Count} listed" : $"{Count(Results.Select(v => v.Place))} left, {total - Count(all.Select(v => v.Place))} of {total} collected";
        Choose(Results.FirstOrDefault(v => v.Place == keep) ?? Results.FirstOrDefault());
        // The list drops its selection when its entries are replaced, also when the place stays the same.
        OnChanged(nameof(Selected));
        OnChanged(nameof(CanTeleport));
    }

    // ---- Doing things ----

    public void Move(int way)
    {
        if (Results.Count == 0) return;
        var at = 0;
        for (var i = 0; i < Results.Count; i++) if (ReferenceEquals(Results[i], Selected)) at = i;
        Choose(Results[Math.Clamp(at + way, 0, Results.Count - 1)]);
    }

    /// <summary>Clears the search. Returns false when there was nothing to clear.</summary>
    public bool Back()
    {
        if (!Loaded || Query == "") return false;
        Query = "";
        return true;
    }

    /// <summary>Points the arrow to the selected place, or removes the arrow if it already points there.</summary>
    public void Toggle()
    {
        if (Selected is not { } view) return;
        if (view.IsTarget) { Stop(); return; }
        trainer.Finder.Follow(view.Place);
        if (OnMap) { say($"The arrow points to {view.Title}.", false); Leave?.Invoke(); }
        else say($"The arrow to {view.Title} appears once you are in {Places.MapName(view.Place.Map)}.", false);
    }

    public void Stop()
    {
        if (!Tracking) return;
        trainer.Finder.Stop();
        say("Arrow off.", false);
    }

    public void Teleport()
    {
        if (Selected is not { } view) return;
        try { trainer.ToPlace(view.Place); }
        catch (TrainerException e) { say(e.Message, true); return; }
        say("Teleporting", false);
        Leave?.Invoke();
    }
}
