using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DL2Trainer.Core;

namespace DL2Trainer;

/// <summary>A search box in the middle of the game, for getting an item. It takes the keyboard like the overlay.</summary>
public partial class QuickWindow : Window
{
    private readonly QuickGive model;
    private nint game;

    public QuickWindow(QuickGive model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        model.CloseRequested += Hide;
        model.PropertyChanged += OnModel;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) return;
            model.Close();
            if (game != 0 && Native.IsFrontMine()) Native.Focus(game);
        };
        Closing += (_, e) => { e.Cancel = !Application.Current.Dispatcher.HasShutdownStarted; if (e.Cancel) Hide(); };
    }

    public void Open(nint gameWindow)
    {
        game = gameWindow;
        model.Open();
        Show();
        UpdateLayout();
        // The heading, the search box, the hint and the key help sit in the middle of the game; results hang below.
        Native.PlaceCentre(new WindowInteropHelper(this).Handle, gameWindow, Width, Head.ActualHeight + Head.Margin.Top + Hint.DesiredSize.Height + Help.ActualHeight + Help.Margin.Top + Help.Margin.Bottom);
        TakeInput();
        if (SystemParameters.ClientAreaAnimation) Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }

    /// <summary>Takes the keyboard and mouse from the game, also when the box is open but the game was clicked.</summary>
    public void TakeInput()
    {
        var handle = new WindowInteropHelper(this).Handle;
        Native.Focus(handle);
        Activate();
        Search.Focus();
        Native.FreeCursor();
        Native.BringCursor(handle);
    }

    /// <summary>Hides for another window of ours, which keeps the keyboard.</summary>
    public void HandOver()
    {
        game = 0;
        Hide();
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(QuickGive.Results) or nameof(QuickGive.Selected))) return;
        Choices.Visibility = model.Results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(() => { if (model.Selected is { } choice) Choices.ScrollIntoView(choice); }, DispatcherPriority.Loaded);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Alt)) return;
        e.Handled = true;
        switch (key)
        {
            // Opening and closing with Insert is watched by the app, as for the overlay.
            case Key.Insert: break;
            case Key.Escape: Hide(); break;
            case Key.Up: model.Move(-1); break;
            case Key.Down: model.Move(1); break;
            // A held Enter must not add twice.
            case Key.Enter: if (!e.IsRepeat) model.Give(); break;
            case Key.Tab:
                var box = Amount.IsKeyboardFocused ? Search : Amount;
                box.Focus();
                box.SelectAll();
                break;
            case Key.F when modifiers.HasFlag(ModifierKeys.Control):
                Search.Focus();
                Search.SelectAll();
                break;
            default: e.Handled = false; break;
        }
    }

    private void ChoiceUp(object sender, MouseButtonEventArgs e)
    {
        model.Selected = (PackDefinition)((FrameworkElement)sender).DataContext;
        model.Give();
    }
}
