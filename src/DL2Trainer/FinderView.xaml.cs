using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DL2Trainer.Core;

namespace DL2Trainer;

/// <summary>The page with what is still to be found.</summary>
public partial class FinderView : UserControl, IFormPage
{
    private FinderMenu? Model => DataContext as FinderMenu;

    public FinderView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (Model is not { } model) return;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FinderMenu.Loaded)) { Show(); FocusLater(); }
                if (e.PropertyName == nameof(FinderMenu.Selected) && model.Selected is { } view) Rows.ScrollIntoView(view);
            };
            Show();
        };
    }

    private void Show()
    {
        var ready = Model?.Loaded == true;
        (Entries.Visibility, Empty.Visibility) = ready ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
    }

    // ---- Keyboard ----

    public void FocusLater() => Dispatcher.BeginInvoke(FocusSearch, DispatcherPriority.Input);

    private void FocusSearch()
    {
        if (!IsVisible || Model?.Loaded != true) return;
        UpdateLayout();
        if (Search.IsKeyboardFocused) return;
        Search.Focus();
        Search.CaretIndex = Search.Text.Length;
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
            if (!repeat) { if (key == Key.F5) model.Refresh(); else model.SwitchSet(); }
            return true;
        }
        if (!model.Loaded) return false;
        if (ctrl)
        {
            if (key == Key.Enter)
            {
                if (!repeat) model.Teleport();
                return true;
            }
            if (key != Key.F) return false;
            FocusSearch();
            Search.SelectAll();
            return true;
        }
        switch (key)
        {
            case Key.Escape: return model.Back();
            case Key.Up or Key.Down: model.Move(key == Key.Up ? -1 : 1); return true;
            case Key.Enter: if (!repeat) model.Toggle(); return true;
            default: return false;
        }
    }

    // ---- Mouse ----

    // The rows cannot take the keyboard, so the list does not select them on a click by itself.
    private void RowDown(object sender, MouseButtonEventArgs e)
    {
        if (Model is not { } model) return;
        model.Selected = (PlaceView)((FrameworkElement)sender).DataContext;
        if (e.ClickCount == 2 && model.Selected is { IsTarget: false }) model.Toggle();
    }

    private void RefreshClick(object sender, RoutedEventArgs e) { Model?.Refresh(); FocusLater(); }
    private void SetClick(object sender, RoutedEventArgs e) { Model?.Open((PlaceSet)((FrameworkElement)sender).DataContext); FocusLater(); }
    private void PointClick(object sender, RoutedEventArgs e) { if (Model?.Selected is { IsTarget: false }) Model.Toggle(); FocusLater(); }
    private void StopClick(object sender, RoutedEventArgs e) { Model?.Stop(); FocusLater(); }
    private void TeleportClick(object sender, RoutedEventArgs e) { Model?.Teleport(); FocusLater(); }
}
