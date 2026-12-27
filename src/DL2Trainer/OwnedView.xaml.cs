using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DL2Trainer.Core;

namespace DL2Trainer;

/// <summary>The page with what the player has. No popups, which break over the game.</summary>
public partial class OwnedView : UserControl, IFormPage
{
    private OwnedMenu? Model => DataContext as OwnedMenu;

    public OwnedView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (Model is not { } model) return;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OwnedMenu.Loaded)) { Show(); FocusLater(); }
                if (e.PropertyName == nameof(OwnedMenu.Selected)) ShowSelected();
            };
            Show();
            ShowSelected();
        };
    }

    private void Show()
    {
        var ready = Model?.Loaded == true;
        (Entries.Visibility, Empty.Visibility) = ready ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
    }

    private void ShowSelected()
    {
        Details.Opacity = Model?.Selected is null ? 0 : 1;
        Details.IsEnabled = Model?.Selected is not null;
        if (Model?.Selected is { } item) Rows.ScrollIntoView(item);
        // The value box may just have gone, and the keyboard with it.
        if (Model?.CanChange != true) FocusLater();
    }

    // ---- Keyboard ----

    /// <summary>A number is being typed, so the number pad belongs to it and not to the hotkeys.</summary>
    public bool TakesNumbers => ValueBox is { IsVisible: true, IsKeyboardFocused: true };

    public void FocusLater() => Dispatcher.BeginInvoke(FocusSearch, DispatcherPriority.Input);

    private void FocusSearch()
    {
        if (!IsVisible || Model?.Loaded != true) return;
        UpdateLayout();
        if (Search.IsKeyboardFocused) return;
        Search.Focus();
        Search.CaretIndex = Search.Text.Length;
    }

    private void FocusValue()
    {
        if (Model?.CanChange != true) return;
        ValueBox.Focus();
        ValueBox.SelectAll();
    }

    /// <summary>Typing anywhere on the page goes to the search.</summary>
    public void TypeText(TextCompositionEventArgs e)
    {
        if (Model?.Loaded != true || Keyboard.FocusedElement is TextBox { IsVisible: true }) return;
        if (e.Text.Length == 0 || e.Text.Any(char.IsControl) || e.Text == " ") return;
        Search.Focus();
        Search.Text += e.Text;
        Search.CaretIndex = Search.Text.Length;
        e.Handled = true;
    }

    public bool HandleKey(Key key, bool ctrl, bool repeat)
    {
        if (Model is not { } model) return false;
        if (!ctrl && key is Key.F5 or Key.F2)
        {
            if (!repeat) { if (key == Key.F5) model.Refresh(); else model.SwitchPlace(); }
            return true;
        }
        if (!model.Loaded) return false;
        if (ctrl)
        {
            if (key == Key.Delete)
            {
                if (!repeat) { if (model.Waiting) model.CancelDelete(); else model.AskDelete(); FocusLater(); }
                return true;
            }
            if (key == Key.Enter)
            {
                if (!repeat) model.ConfirmDelete();
                return true;
            }
            if (key != Key.F) return false;
            FocusSearch();
            Search.SelectAll();
            return true;
        }
        switch (key)
        {
            case Key.Escape when model.Asking: model.Keep(); return true;
            case Key.Escape when ValueBox.IsKeyboardFocused: FocusSearch(); return true;
            case Key.Escape: return model.Back();
            // Tab goes between the search and the value.
            case Key.Tab:
                if (ValueBox.IsKeyboardFocused) FocusSearch(); else FocusValue();
                return true;
            case Key.Up or Key.Down: model.Move(key == Key.Up ? -1 : 1); return true;
            // The first Enter goes to the value and the second one changes it.
            case Key.Enter:
                if (repeat) return true;
                if (!model.Idle) return true;
                if (!ValueBox.IsKeyboardFocused && model.CanChange) FocusValue();
                else if (model.Apply()) FocusSearch();
                return true;
            default: return false;
        }
    }

    // ---- Mouse ----

    // The rows cannot take the keyboard, so the list does not select them on a click by itself.
    private void RowDown(object sender, MouseButtonEventArgs e)
    {
        if (Model is { } model) model.Selected = (OwnedItem)((FrameworkElement)sender).DataContext;
    }

    // The first click selects the old value, so that typing replaces it.
    private void ValueDown(object sender, MouseButtonEventArgs e)
    {
        if (ValueBox.IsKeyboardFocused) return;
        FocusValue();
        e.Handled = true;
    }

    private void RefreshClick(object sender, RoutedEventArgs e) { Model?.Refresh(); FocusLater(); }
    private void BackpackClick(object sender, RoutedEventArgs e) { Model?.Open(OwnedPlace.Backpack); FocusLater(); }
    private void StorageClick(object sender, RoutedEventArgs e) { Model?.Open(OwnedPlace.Storage); FocusLater(); }
    private void DeleteClick(object sender, RoutedEventArgs e) { Model?.AskDelete(); FocusLater(); }
    private void ConfirmClick(object sender, RoutedEventArgs e) { Model?.ConfirmDelete(); FocusLater(); }
    private void KeepClick(object sender, RoutedEventArgs e) { Model?.Keep(); FocusLater(); }
    private void CancelClick(object sender, RoutedEventArgs e) { Model?.CancelDelete(); FocusLater(); }
    private void ChangeClick(object sender, RoutedEventArgs e) { if (Model?.Apply() == true) FocusLater(); }
}
