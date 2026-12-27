using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DL2Trainer.Core;

namespace DL2Trainer;

/// <summary>The page that adds items. No popups, which break over the game.</summary>
public partial class PackView : UserControl, IFormPage
{
    private PackMenu? Model => DataContext as PackMenu;

    public PackView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (Model is not { } model) return;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(PackMenu.Picker)) return;
                Show();
                FocusLater();
            };
            Show();
        };
    }

    private void Show()
    {
        var ready = Model?.Picker is not null;
        (Entries.Visibility, Empty.Visibility) = ready ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
    }

    // ---- Keyboard ----

    public void FocusLater() => Dispatcher.BeginInvoke(FocusSearch, DispatcherPriority.Input);

    private void FocusSearch()
    {
        if (!IsVisible || Model?.Picker is null) return;
        UpdateLayout();
        if (Search.IsKeyboardFocused) return;
        Search.Focus();
        Search.CaretIndex = Search.Text.Length;
    }

    /// <summary>Typing anywhere on the page goes to the search.</summary>
    public void TypeText(TextCompositionEventArgs e)
    {
        if (Model?.Picker is null || Keyboard.FocusedElement is TextBox { IsVisible: true }) return;
        if (e.Text.Length == 0 || e.Text.Any(char.IsControl) || e.Text == " ") return;
        Search.Focus();
        Search.Text += e.Text;
        Search.CaretIndex = Search.Text.Length;
        e.Handled = true;
    }

    /// <summary>Keys of this page. Returns false for those the menu or the focused control should have.</summary>
    public bool HandleKey(Key key, bool ctrl, bool repeat)
    {
        if (Model is not { } model) return false;
        if (!ctrl && key == Key.F5)
        {
            if (!repeat) model.Refresh();
            return true;
        }
        if (model.Picker is not { } picker) return false;
        if (ctrl)
        {
            if (key != Key.F) return false;
            FocusSearch();
            Search.SelectAll();
            return true;
        }
        switch (key)
        {
            case Key.Escape: return model.Back();
            // Tab goes between the search and the quantity.
            case Key.Tab:
                if (AmountBox.IsKeyboardFocused) FocusSearch();
                else { AmountBox.Focus(); AmountBox.SelectAll(); }
                return true;
            case Key.Up or Key.Down:
                picker.Move(key == Key.Up ? -1 : 1);
                if (picker.Selected is { } choice) Choices.ScrollIntoView(choice);
                return true;
            case Key.Enter when Keyboard.FocusedElement is not ButtonBase { IsVisible: true }:
                if (!repeat) picker.Choose();
                return true;
            default: return false;
        }
    }

    // ---- Mouse ----

    private void RefreshClick(object sender, RoutedEventArgs e) { Model?.Refresh(); FocusLater(); }

    private void ChoiceUp(object sender, MouseButtonEventArgs e)
    {
        if (Model?.Picker is not { } picker) return;
        picker.Selected = (PackDefinition)((FrameworkElement)sender).DataContext;
        picker.Choose();
    }
}
