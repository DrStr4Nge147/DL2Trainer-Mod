using System.Globalization;

namespace DL2Trainer.Core;

/// <summary>A typed value, as text.</summary>
public sealed class PackField(string value) : Observable
{
    private string value = value;
    private bool isInvalid;

    public event Action? Changed;
    public bool IsInvalid { get => isInvalid; set => Set(ref isInvalid, value); }

    public string Value
    {
        get => value;
        set
        {
            if (!Set(ref this.value, value)) return;
            IsInvalid = false;
            Changed?.Invoke();
        }
    }
}

/// <summary>What a picker does with blueprints unless the search starts with <c>bp</c>, which shows only them.</summary>
internal enum PickerPlans { Hidden, Last }

/// <summary>Choosing an item to add. Results are ranked by how well the name matches.</summary>
public sealed class PackPicker : Observable
{
    private readonly IReadOnlyList<(PackDefinition Definition, string Text)> all;
    private readonly Action<PackDefinition> chosen;
    private readonly PickerPlans plans;
    private string query = "", countText = "";
    private IReadOnlyList<PackDefinition> results = [];
    private PackDefinition? selected;

    internal PackPicker(IEnumerable<PackDefinition> definitions, Action<PackDefinition> chosen, PickerPlans plans)
    {
        (this.chosen, this.plans) = (chosen, plans);
        // Entries of one name go together, at the place of the first, in the order of their variants.
        var first = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        all = [.. definitions.Select((d, at) => (Definition: d, At: first.TryAdd(d.Title, at) ? at : first[d.Title]))
            .OrderBy(e => e.At).ThenBy(e => e.Definition.Type, StringComparer.Ordinal)
            .ThenBy(e => PackVariant.SortKey(e.Definition.Variant), StringComparer.Ordinal)
            .Select(e => (e.Definition, $"{e.Definition.Title} {e.Definition.Variant} {e.Definition.Code} {e.Definition.Type}"))];
        Filter();
    }

    /// <summary>How many to add; null where the quantity is kept elsewhere.</summary>
    public PackField? Quantity { get; init; }
    public string Query { get => query; set { if (Set(ref query, value)) Filter(); } }
    public IReadOnlyList<PackDefinition> Results { get => results; private set => Set(ref results, value); }
    public PackDefinition? Selected { get => selected; set => Set(ref selected, value); }
    public string CountText { get => countText; private set => Set(ref countText, value); }

    private void Filter()
    {
        var words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var onlyPlans = words.Length > 0 && words[0].Equals("bp", StringComparison.OrdinalIgnoreCase);
        if (onlyPlans) words = words[1..];
        var found = all.Where(e => (onlyPlans ? e.Definition.IsPlan : plans != PickerPlans.Hidden || !e.Definition.IsPlan)
            && words.All(w => e.Text.Contains(w, StringComparison.OrdinalIgnoreCase))).Select(e => e.Definition);
        // The sort is stable, so equal ones stay in the order above.
        found = found.OrderBy(d => (d.IsPlan ? 4 : 0) + (words.Length > 0 ? Rank(d, words) : 0));
        Results = [.. found];
        Selected = Results.Count > 0 ? Results[0] : null;
        CountText = Results.Count switch { 0 => "No matches", 1 => "1 match", var n => $"{n.ToString("N0", CultureInfo.InvariantCulture)} matches" };
    }

    /// <summary>
    /// 0: the name starts with the query. 1: each word starts a word of the name. 2: the name has every word.
    /// 3: only the ID or the type completes the match, or the game has no name for it.
    /// The variant counts as the end of the name.
    /// </summary>
    private static int Rank(PackDefinition definition, string[] words)
    {
        var title = definition.Title;
        if (title == definition.Code) return 3;
        var query = string.Join(' ', words);
        if (definition.Variant.Length > 0) title = $"{title} {definition.Variant}";
        if (title.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 0;
        if (words.All(w => StartsAWord(title, w))) return 1;
        return words.All(w => title.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 2 : 3;
    }

    private static bool StartsAWord(string title, string word)
    {
        for (var at = title.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = title.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            // An apostrophe does not end a word: "s" does not start one in "Hakon's".
            if (at == 0 || !(char.IsLetterOrDigit(title[at - 1]) || title[at - 1] is '\'' or '\u2019')) return true;
        }
        return false;
    }

    public void Move(int way)
    {
        if (Results.Count == 0) return;
        var at = 0;
        for (var i = 0; i < Results.Count; i++) if (ReferenceEquals(Results[i], Selected)) { at = i; break; }
        Selected = Results[Math.Clamp(at + way, 0, Results.Count - 1)];
    }

    public void Choose() { if (Selected is { } d) chosen(d); }
}

/// <summary>The page that adds items, without any drawing. It reads the game only when shown and on request.</summary>
public sealed class PackMenu : Observable
{
    private readonly Trainer trainer;
    private readonly Action<string, bool> say;
    private readonly Action<PackDefinition, int> give;
    private Pack? pack;
    private bool wasReady;
    private IReadOnlyList<PackDefinition>? offered;
    private PackPicker? picker;
    private string emptyTitle = "", emptyText = "", help = "";

    public PackMenu(Trainer trainer, Action<string, bool> say) : this(trainer, say, trainer.GiveItem) { }

    /// <param name="give">Adds an item; replaced by tests.</param>
    internal PackMenu(Trainer trainer, Action<string, bool> say, Action<PackDefinition, int> give)
    {
        (this.trainer, this.say, this.give) = (trainer, say, give);
        trainer.Given += say;
        Show(null);
    }

    /// <summary>Null while nothing can be added; <see cref="EmptyTitle"/> then says why.</summary>
    public PackPicker? Picker { get => picker; private set => Set(ref picker, value); }
    public string EmptyTitle { get => emptyTitle; private set => Set(ref emptyTitle, value); }
    public string EmptyText { get => emptyText; private set => Set(ref emptyText, value); }
    /// <summary>The keys of the current state, for the footer.</summary>
    public string Help { get => help; private set => Set(ref help, value); }

    /// <summary>Drops everything when the connection changed. Returns false if it did. Cheap: it reads nothing from the game.</summary>
    private bool Check()
    {
        if (ReferenceEquals(trainer.Pack, pack)) return true;
        (pack, offered, Picker) = (trainer.Pack, null, null);
        Show(null);
        return false;
    }

    /// <summary>Call a few times a second while the page is visible. Loads once after connecting or loading a save.</summary>
    public void Watch()
    {
        var same = Check();
        var ready = trainer.Ready;
        if (pack is not null && (!same || (ready && !wasReady))) Refresh();
        wasReady = ready;
    }

    /// <summary>The page came into view.</summary>
    public void Shown()
    {
        wasReady = trainer.Ready;
        Refresh();
    }

    /// <summary>Reads the catalog again. The search and the quantity stay.</summary>
    public void Refresh()
    {
        Check();
        IReadOnlyList<PackDefinition>? found = null;
        string? problem = null;
        try { if (pack?.Refresh() == true && pack.Addable() is { Count: > 0 } list) found = list; }
        catch (TrainerException e) { say(problem = e.Message, true); }
        if (found is null) Picker = null;
        else if (Picker is null || !ReferenceEquals(found, offered))
        {
            var quantity = Picker?.Quantity ?? new PackField("1");
            Picker = new PackPicker(found, d => Give(d, quantity), PickerPlans.Last) { Quantity = quantity, Query = Picker?.Query ?? "" };
        }
        offered = found;
        Show(problem);
    }

    private void Show(string? problem)
    {
        (EmptyTitle, EmptyText) = Picker is not null ? ("", "")
            : pack is null ? ("Not connected", "Start Dying Light 2 and load your save.")
            : problem is not null ? ("The item catalog could not be read", problem)
            : ("Save not loaded", "Load your save, then press F5.");
        Help = Picker is null ? "F5: refresh   Tab: next page" : "Up, Down: choose   Enter: add it   Tab: quantity   Page Up, Page Down: other pages";
    }

    /// <summary>Clears the search. Returns false when there was nothing to clear.</summary>
    public bool Back()
    {
        if (Picker is not { Query: not "" } open) return false;
        open.Query = "";
        return true;
    }

    private void Give(PackDefinition definition, PackField quantity)
    {
        if (!Check()) return;
        if (!GiveQuantity.TryParse(quantity.Value, out var n))
        {
            quantity.IsInvalid = true;
            say(GiveQuantity.Rule, true);
            return;
        }
        quantity.IsInvalid = false;
        try { give(definition, n); }
        catch (TrainerException e) { say(e.Message, true); }
    }
}
