using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DL2Trainer.Core;
using Menu = DL2Trainer.Core.Menu;

namespace DL2Trainer;

/// <summary>A page with text fields of its own, which takes its own keys.</summary>
internal interface IFormPage
{
    void FocusLater();
    void TypeText(TextCompositionEventArgs e);
    /// <summary>Returns false for keys the menu or the focused control should have.</summary>
    bool HandleKey(Key key, bool ctrl, bool repeat);
}

/// <summary>The menu as shown in the overlay. Works with mouse and keyboard.</summary>
public partial class MenuView : UserControl
{
    private int heldSince;

    public event Action? CloseRequested;
    private Menu Model => (Menu)DataContext;
    /// <summary>The visible page with text fields of its own, or null on a page of cheats.</summary>
    private IFormPage? Form => Model.OnInventory ? Pack : Model.OnOwned ? Owned : Model.OnFinder ? Finder : null;

    /// <summary>The number pad types a value now instead of switching cheats.</summary>
    public bool TakesNumbers => Model.OnOwned && Owned.TakesNumbers;

    public MenuView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Model.Inventory.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PackMenu.Help)) ShowHelp(); };
            Model.Owned.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(OwnedMenu.Help)) ShowHelp(); };
            Model.Finder.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FinderMenu.Help)) ShowHelp(); };
            Model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(Menu.OnInventory) or nameof(Menu.OnOwned) or nameof(Menu.OnFinder)) ShowForm();
                if (e.PropertyName == nameof(Menu.Page)) Scroller.ScrollToTop();
                if (e.PropertyName is nameof(Menu.Row) or nameof(Menu.Page) or nameof(Menu.Searching)) { ShowRow(); ShowHelp(); }
            };
            ShowHelp();
        };
        // Clicking anywhere keeps the keyboard with the menu. The item pages have text fields of their own.
        PreviewMouseDown += (_, _) => { if (Form is null) Focus(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            Focus();
            if (Model is { OnInventory: true }) Model.Inventory.Shown();
            if (Model is { OnOwned: true }) Model.Owned.Shown();
            if (Model is { OnFinder: true }) Model.Finder.Shown();
        };
        // Those pages pass the keyboard on to their search box.
        GotKeyboardFocus += (_, e) => { if (e.NewFocus == this) Form?.FocusLater(); };
    }

    private void ShowForm()
    {
        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        (Cheats.Visibility, Pack.Visibility, Owned.Visibility, Finder.Visibility) = (If(Form is null), If(Model.OnInventory), If(Model.OnOwned), If(Model.OnFinder));
        if (Form is { } form) form.FocusLater(); else Focus();
        ShowHelp();
    }

    private void ShowRow() => Dispatcher.BeginInvoke(() =>
        (Rows.ItemContainerGenerator.ContainerFromItem(Model.Row) as FrameworkElement)?.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);

    private void ShowHelp()
    {
        if (Form is not null)
        {
            Help.Text = (Model.OnInventory ? Model.Inventory.Help : Model.OnOwned ? Model.Owned.Help : Model.Finder.Help) + "   Insert: close";
            return;
        }
        var r = Model.Row;
        Help.Text = Model.Empty || Model.Searching ? "Up, Down: choose   Enter: use   Esc: end search"
            : r.IsCapturing ? "Press a key, with Ctrl or Alt if you like.  Backspace: no hotkey  Esc: cancel"
            : r is { IsNumber: true, IsSwitch: true } ? "Enter: on or off   Left, Right: change   0-9: type a value"
            : r.Cheat.Clock ? "Left, Right: change   0-9: type a time"
            : r.IsNumber ? "Left, Right: change   0-9: type an amount"
            : r.IsAction ? "Enter: go   Tab: next page"
            : "Enter: on or off   Tab: next page";
        if (!r.IsCapturing) Help.Text += "   Insert: close";
    }

    private static T Of<T>(object sender) => (T)((FrameworkElement)sender).DataContext;
    private void PageDown(object sender, MouseButtonEventArgs e) => Model.Select(Of<PageView>(sender));

    private void RowDown(object sender, MouseButtonEventArgs e)
    {
        var r = Of<RowView>(sender);
        // A number has its own buttons, so the rest of its row only selects it.
        if (r is { IsNumber: true, IsSwitch: false }) Model.Select(r); else Model.Activate(r);
    }

    private void FieldDown(object sender, MouseButtonEventArgs e) { Model.BeginEdit(Of<RowView>(sender)); e.Handled = true; }
    private void LessClick(object sender, RoutedEventArgs e) => Model.Change(Of<RowView>(sender), -1);
    private void MoreClick(object sender, RoutedEventArgs e) => Model.Change(Of<RowView>(sender), 1);
    private void KeyClick(object sender, RoutedEventArgs e) { Model.BeginCapture(Of<RowView>(sender)); ShowHelp(); }

    private void SearchDown(object sender, MouseButtonEventArgs e) => Model.BeginSearch();
    private void ClearClick(object sender, RoutedEventArgs e) => Model.EndSearch();

    /// <summary>Letters always go to the search. Digits and spaces get here only while the search box is active.</summary>
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (Form is { } form) { form.TypeText(e); return; }
        if (Model.Capturing || Model.Editing || e.Text.Length == 0 || e.Text.Any(char.IsControl)) return;
        if (!Model.Searching && !char.IsLetter(e.Text[0])) return;
        e.Handled = true;
        Model.Search(Model.Query + e.Text);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var (ctrl, alt) = (Keyboard.Modifiers.HasFlag(ModifierKeys.Control), Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
        if (Model.Capturing) { e.Handled = true; Capture(key, ctrl, alt); return; }
        if (Form is { } form) { FormKey(form, key, ctrl, alt, e); return; }
        if (ctrl && !alt && key == Key.F) { e.Handled = true; Model.BeginSearch(); return; }
        if (ctrl || alt) return;
        // The number pad is left to the hotkeys.
        if (key is >= Key.NumPad0 and <= Key.Divide) { e.Handled = true; return; }
        // While searching, these are text.
        if (Model.Searching && key is (Key.Space or >= Key.D0 and <= Key.D9 or Key.OemPeriod)) return;
        e.Handled = true;
        if (Model.Empty && key is (Key.Left or Key.Right or Key.Enter or Key.Space)) return;
        // Holding a key changes large amounts faster.
        if (!e.IsRepeat) heldSince = e.Timestamp;
        var held = e.Timestamp - heldSince;
        var times = held > 4000 ? 50 : held > 1800 ? 10 : 1;
        switch (key)
        {
            case Key.Up: Model.Move(-1); break;
            case Key.Down: Model.Move(1); break;
            case Key.Left: Model.Change(Model.Row, -1, times); break;
            case Key.Right: Model.Change(Model.Row, 1, times); break;
            case Key.PageUp when !e.IsRepeat: Model.Turn(-1); break;
            case Key.PageDown when !e.IsRepeat: Model.Turn(1); break;
            case Key.Tab when !e.IsRepeat: Model.Turn(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); break;
            case Key.Enter or Key.Space when !e.IsRepeat: if (Model.Editing) Model.Commit(); else Model.Activate(Model.Row); break;
            case Key.Back: if (Model.Editing) Model.Erase(); else if (Model.Query != "") Model.Search(Model.Query[..^1]); break;
            case Key.Escape: if (Model.Editing) Model.CancelEdit(); else if (Model.Searching || Model.Query != "") Model.EndSearch(); else CloseRequested?.Invoke(); break;
            case >= Key.D0 and <= Key.D9: Model.Type((char)('0' + (key - Key.D0))); break;
            case Key.OemPeriod: Model.Type('.'); break;
            default: e.Handled = false; break;
        }
    }

    /// <summary>The item pages take their own keys. Pages and closing work as elsewhere.</summary>
    private void FormKey(IFormPage form, Key key, bool ctrl, bool alt, KeyEventArgs e)
    {
        if (!alt && !TakesNumbers && key is >= Key.NumPad0 and <= Key.Divide) { e.Handled = true; return; }
        if (alt) return;
        if (form.HandleKey(key, ctrl, e.IsRepeat)) { e.Handled = true; return; }
        if (ctrl) return;
        switch (key)
        {
            case Key.PageUp: if (!e.IsRepeat) Model.Turn(-1); break;
            case Key.PageDown: if (!e.IsRepeat) Model.Turn(1); break;
            case Key.Tab:
                if (!e.IsRepeat) Model.Turn(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
                break;
            case Key.Escape: CloseRequested?.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Capture(Key key, bool ctrl, bool alt)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        if (key == Key.Escape) Model.StopCapture();
        else if (key == Key.Back) Model.Capture(null);
        else Model.Capture(new Hotkey(KeyInterop.VirtualKeyFromKey(key), ctrl, alt));
        ShowHelp();
    }
}
