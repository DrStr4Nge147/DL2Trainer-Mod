using System.ComponentModel;
using System.Globalization;

namespace DL2Trainer.Core;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnChanged(name);
        return true;
    }
    protected void OnChanged(string? name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>What one row shows right now.</summary>
public sealed class RowView(Cheat cheat) : Observable
{
    private bool isOn, isSelected, isEditing, isCapturing, hasValue;
    private string valueText = "", hotkeyText = "";
    public Cheat Cheat { get; } = cheat;
    public string Label => Cheat.Label;
    public string? Hint => Cheat.Hint;
    public bool IsSwitch => Cheat.IsSwitch;
    public bool IsAction => Cheat.IsAction;
    public bool IsNumber => Cheat.IsNumber;
    public bool CanHaveHotkey => IsSwitch || IsAction || Cheat.HotkeyValue is not null;
    public bool IsOn { get => isOn; set => Set(ref isOn, value); }
    public bool IsSelected { get => isSelected; set => Set(ref isSelected, value); }
    public bool IsEditing { get => isEditing; set => Set(ref isEditing, value); }
    public bool IsCapturing { get => isCapturing; set => Set(ref isCapturing, value); }
    public bool HasValue { get => hasValue; set => Set(ref hasValue, value); }
    public string ValueText { get => valueText; set => Set(ref valueText, value); }
    public string HotkeyText { get => hotkeyText; set => Set(ref hotkeyText, value); }
}

public sealed class PageView(string name, IReadOnlyList<RowView> rows) : Observable
{
    private int active;
    private bool isSelected;
    public string Name { get; } = name;
    public IReadOnlyList<RowView> Rows { get; } = rows;
    /// <summary>How many cheats on this page are on.</summary>
    public int Active { get => active; set => Set(ref active, value); }
    public bool IsSelected { get => isSelected; set => Set(ref isSelected, value); }
}

/// <summary>Everything the menu does, without any drawing. The overlay shows it.</summary>
public sealed class Menu : Observable
{
    private readonly Trainer trainer;
    private readonly Preferences preferences;
    private readonly Func<long> clock;
    private PageView page, home;
    private RowView row;
    private string? message;
    private bool messageIsError, ready, searching, onInventory, onOwned, onFinder;
    private string status = "", edit = "", query = "";
    private long messageUntil;

    /// <param name="clock">Milliseconds, for hiding messages.</param>
    public Menu(Trainer trainer, Preferences preferences, Func<long>? clock = null)
    {
        (this.trainer, this.preferences, this.clock) = (trainer, preferences, clock ?? (() => Environment.TickCount64));
        Inventory = new PackMenu(trainer, Say);
        Owned = new OwnedMenu(trainer, Say);
        Finder = new FinderMenu(trainer, Say);
        Finder.Leave += () => Leave?.Invoke();
        Pages = [.. Catalog.Pages.Select(p => new PageView(p, [.. Catalog.All.Where(c => c.Page == p).Select(c => new RowView(c))])), FinderPage, OwnedPage, InventoryPage];
        page = home = Pages[0];
        row = page.Rows[0];
        page.IsSelected = row.IsSelected = true;
        Refresh();
    }

    /// <summary>The pages of cheats, then what is to be found, the player's items and the inventory.</summary>
    public IReadOnlyList<PageView> Pages { get; }
    /// <summary>A page without rows: <see cref="Inventory"/> fills it.</summary>
    public PageView InventoryPage { get; } = new("Add item", []);
    public PackMenu Inventory { get; }
    public bool OnInventory { get => onInventory; private set => Set(ref onInventory, value); }
    /// <summary>Another page without rows: <see cref="Owned"/> fills it.</summary>
    public PageView OwnedPage { get; } = new("My items", []);
    public OwnedMenu Owned { get; }
    public bool OnOwned { get => onOwned; private set => Set(ref onOwned, value); }
    /// <summary>The third page without rows: <see cref="Finder"/> fills it.</summary>
    public PageView FinderPage { get; } = new("Finder", []);
    public FinderMenu Finder { get; }
    public bool OnFinder { get => onFinder; private set => Set(ref onFinder, value); }
    public PageView Page { get => page; private set => Set(ref page, value); }
    public RowView Row { get => row; private set => Set(ref row, value); }
    public string? Message { get => message; private set => Set(ref message, value); }
    public bool MessageIsError { get => messageIsError; private set => Set(ref messageIsError, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public bool Ready { get => ready; private set => Set(ref ready, value); }
    public bool Editing => Row.IsEditing;
    public bool Capturing => Row.IsCapturing;
    /// <summary>An action ran that should be followed by returning to the game.</summary>
    public event Action? Leave;

    public void Say(string text, bool error = false)
    {
        (MessageIsError, Message, messageUntil) = (error, text, clock() + 4000);
    }

    // ---- Moving around ----

    public void Select(PageView to)
    {
        Searching = false;
        if (to == Page) return;
        Query = "";
        home = to;
        Show(to);
    }

    private void Show(PageView to)
    {
        Commit();
        StopCapture();
        Page.IsSelected = false;
        to.IsSelected = true;
        Page = to;
        if (!Empty) SelectRow(to.Rows[0]);
        Message = null;
        OnInventory = to == InventoryPage;
        OnOwned = to == OwnedPage;
        OnFinder = to == FinderPage;
        if (OnInventory) Inventory.Shown();
        if (OnOwned) Owned.Shown();
        if (OnFinder) Finder.Shown();
        Refresh();
    }

    public void Turn(int way) => Select(Pages[(Index(Pages, home) + way + Pages.Count) % Pages.Count]);
    public void Move(int way)
    {
        if (!Empty) Select(Page.Rows[(Index(Page.Rows, Row) + way + Page.Rows.Count) % Page.Rows.Count]);
    }

    public void Select(RowView to)
    {
        Searching = false;
        if (to == Row) return;
        Commit();
        StopCapture();
        SelectRow(to);
    }

    private void SelectRow(RowView to)
    {
        Row.IsSelected = false;
        to.IsSelected = true;
        Row = to;
    }

    private static int Index<T>(IReadOnlyList<T> list, T item) where T : class
    {
        for (var i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
        return 0;
    }

    // ---- Searching ----

    /// <summary>What to look for. While it is not empty, the page shows the matches from all pages.</summary>
    public string Query { get => query; private set => Set(ref query, value); }
    /// <summary>The search box has the keyboard, so digits and spaces go there too.</summary>
    public bool Searching { get => searching; private set => Set(ref searching, value); }
    /// <summary>A search found nothing, so there is no row to act on.</summary>
    public bool Empty => Page.Rows.Count == 0;

    public void BeginSearch()
    {
        Commit();
        StopCapture();
        Searching = true;
    }

    public void Search(string text)
    {
        text = text.TrimStart();
        if (text.Length > 30) text = text[..30];
        BeginSearch();
        if (text == Query) return;
        Query = text;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool All(string where) => words.All(w => where.Contains(w, StringComparison.OrdinalIgnoreCase));
        bool Starts(string label) => words.All(w => label.Split(' ', '(').Any(l => l.StartsWith(w, StringComparison.OrdinalIgnoreCase)));
        // Matches in the name come before matches in the hint or page name.
        Show(words.Length == 0 ? home : new PageView("Search results",
            [.. Pages.SelectMany(p => p.Rows).Where(r => All($"{r.Label} {r.Hint} {r.Cheat.Page}")).OrderBy(r => Starts(r.Label) ? 0 : All(r.Label) ? 1 : 2)]));
    }

    public void EndSearch()
    {
        Search("");
        Searching = false;
    }

    // ---- Doing things ----

    /// <summary>Runs something and turns a problem into a message.</summary>
    private bool Try(Action action)
    {
        try { action(); return true; }
        catch (TrainerException e) { Say(e.Message, true); return false; }
        finally { Refresh(); }
    }

    public void Activate(RowView r)
    {
        Select(r);
        if (r.IsSwitch) Switch(r.Cheat, !trainer.IsOn(r.Cheat.Id));
        else if (r.IsAction)
        {
            if (!Try(() => trainer.Run(r.Cheat))) return;
            Say(r.Cheat.Done);
            if (r.Cheat.Closes) Leave?.Invoke();
        }
        else BeginEdit(r);
    }

    private void Switch(Cheat c, bool on)
    {
        if (!Try(() => trainer.Switch(c, on))) return;
        Say($"{c.Label} {(on ? "on" : "off")}");
        preferences.Switched(c);
    }

    /// <summary>Lowers or raises a number, or switches a cheat off or on.</summary>
    public void Change(RowView r, int way, int times = 1)
    {
        Select(r);
        r.IsEditing = false;
        if (r.IsNumber)
        {
            if (trainer.Read(r.Cheat) is { } now) Store(r, now + way * r.Cheat.Step * (r.Cheat.Whole ? times : 1));
            else Unavailable(r);
        }
        else if (r.IsSwitch && trainer.IsOn(r.Cheat.Id) != way > 0) Switch(r.Cheat, way > 0);
    }

    private void Store(RowView r, float value)
    {
        // Rounding hours would lose minutes.
        if (Try(() => trainer.Write(r.Cheat, r.Cheat.Whole || r.Cheat.Clock ? value : MathF.Round(value, 3))))
        {
            if (r.Cheat.Agent is not null) Say("Earn some XP with this agent to update the rank");
            if (r.Cheat.Clock) Say($"Time set to {Time(value)}");
        }
        if (r.Cheat.Setting is not null) preferences.Save();
    }

    private void Unavailable(RowView r) =>
        Say(!trainer.Ready ? "Load your save first." : r.Cheat.Clock ? "The game's clock was not found." : r.Cheat.Agent is null ? "You must own at least 1 first." : "This agent is not available in your save.", true);

    /// <summary>What the hotkey of a cheat does. Returns the text to show in the game.</summary>
    public (string Text, bool Error) Press(Cheat c)
    {
        Message = null;
        if (c.IsSwitch) Switch(c, !trainer.IsOn(c.Id));
        else if (c.IsAction)
        {
            if (Try(() => trainer.Run(c))) Say(c.Done);
        }
        else if (c.HotkeyValue is { } v && Try(() => trainer.Write(c, v))) Say($"{c.Label}: {v.ToString("N0", CultureInfo.InvariantCulture)}");
        return (Message ?? "", MessageIsError);
    }

    // ---- Typing a number ----

    public void BeginEdit(RowView r)
    {
        Select(r);
        if (!r.IsNumber || r.IsEditing) return;
        if (trainer.Read(r.Cheat) is null) { Unavailable(r); return; }
        edit = "";
        r.IsEditing = true;
        r.ValueText = "";
    }

    /// <summary>Adds a digit or a point. Starts editing if needed.</summary>
    public void Type(char c)
    {
        if (!Row.IsNumber) return;
        if (!Row.IsEditing) BeginEdit(Row);
        if (!Row.IsEditing || edit.Length >= (Row.Cheat.Clock ? 4 : 9)) return;
        if (char.IsAsciiDigit(c) || c == '.' && !Row.Cheat.Whole && !Row.Cheat.Clock && !edit.Contains('.')) edit += c;
        Row.ValueText = edit;
    }

    public void Erase()
    {
        if (!Row.IsEditing || edit.Length == 0) return;
        edit = edit[..^1];
        Row.ValueText = edit;
    }

    public void Commit()
    {
        if (!Row.IsEditing) return;
        Row.IsEditing = false;
        if (Row.Cheat.Clock) StoreTime(Row);
        else if (float.TryParse(edit, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) Store(Row, v);
        else Refresh();
    }

    /// <summary>One or two typed digits are an hour. With more, the last two are the minutes.</summary>
    private void StoreTime(RowView r)
    {
        if (int.TryParse(edit, NumberStyles.None, CultureInfo.InvariantCulture, out var typed))
        {
            var (hour, minute) = edit.Length > 2 ? (typed / 100, typed % 100) : (typed, 0);
            if (hour <= 23 && minute <= 59) { Store(r, hour + minute / 60f); return; }
            Say("That is not a time. Type an hour, or 2130 for 21:30.", true);
        }
        Refresh();
    }

    private static string Time(float hours)
    {
        // The small addition keeps float error from showing 12:20 as 12:19.
        var minutes = ((int)Math.Floor(hours * 60.0 + 0.001) % 1440 + 1440) % 1440;
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    public void CancelEdit()
    {
        Row.IsEditing = false;
        Refresh();
    }

    // ---- Choosing a hotkey ----

    public void BeginCapture(RowView r)
    {
        Select(r);
        Commit();
        if (r.CanHaveHotkey) r.IsCapturing = true;
    }

    public void StopCapture() => Row.IsCapturing = false;

    /// <param name="key">The new hotkey, or null for none.</param>
    public void Capture(Hotkey? key)
    {
        if (!Row.IsCapturing) return;
        if (key is { IsValid: false }) { Say("That key cannot be used.", true); return; }
        Row.IsCapturing = false;
        var loser = preferences.SetHotkey(Row.Cheat.Id, key);
        if (loser is not null) Say($"{key} was moved here from {loser.Label}");
        else Say(key is null ? "Hotkey removed" : $"Hotkey set to {key}");
        Refresh();
    }

    // ---- Showing the current state ----

    /// <summary>Call a few times a second while visible.</summary>
    public void Refresh()
    {
        (Status, Ready) = (trainer.Status, trainer.Ready);
        if (Message is not null && clock() > messageUntil) Message = null;
        if (OnInventory) Inventory.Watch();
        if (OnOwned) Owned.Watch();
        if (OnFinder) Finder.Watch();
        foreach (var p in Pages) p.Active = p.Rows.Count(r => trainer.IsOn(r.Cheat.Id));
        foreach (var r in Page.Rows)
        {
            r.IsOn = trainer.IsOn(r.Cheat.Id);
            r.HotkeyText = preferences.Hotkeys.TryGetValue(r.Cheat.Id, out var k) ? k.ToString() : "";
            if (!r.IsNumber || r.IsEditing) continue;
            var v = trainer.Read(r.Cheat);
            r.HasValue = v is not null;
            r.ValueText = r.Cheat.Clock ? v is { } hours ? Time(hours) : "--:--" : v is not { } n ? "None" : r.Cheat.Whole ? n.ToString("N0", CultureInfo.InvariantCulture) : n.ToString("0.###", CultureInfo.InvariantCulture) + "x";
        }
    }
}
