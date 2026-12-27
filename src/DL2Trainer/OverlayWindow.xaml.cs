using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DL2Trainer;

/// <summary>The menu on top of the game. It takes the keyboard while open and gives it back when closed.</summary>
public partial class OverlayWindow : Window
{
    private nint game;

    public OverlayWindow()
    {
        InitializeComponent();
        View.CloseRequested += Hide;
        // Rounds the corners of what is inside the border as well.
        View.SizeChanged += (_, _) => View.Clip = new RectangleGeometry(new Rect(View.RenderSize), 9, 9);
        IsVisibleChanged += (_, _) => { if (!IsVisible && game != 0 && Native.IsFrontMine()) Native.Focus(game); };
        Closing += (_, e) => { e.Cancel = !Application.Current.Dispatcher.HasShutdownStarted; if (e.Cancel) Hide(); };
    }

    /// <summary>The number pad types a value now instead of switching cheats.</summary>
    public bool TakesNumbers => IsVisible && View.TakesNumbers;

    public void Open(nint gameWindow)
    {
        game = gameWindow;
        ((Core.Menu)DataContext).EndSearch();
        Show();
        Native.PlaceOver(new WindowInteropHelper(this).Handle, gameWindow, 48);
        TakeInput();
        if (SystemParameters.ClientAreaAnimation) Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }

    /// <summary>Hides for another window of ours, which keeps the keyboard.</summary>
    public void HandOver()
    {
        game = 0;
        Hide();
    }

    /// <summary>Takes the keyboard and mouse from the game, also when the overlay is open but the game was clicked.</summary>
    public void TakeInput()
    {
        var handle = new WindowInteropHelper(this).Handle;
        Native.Focus(handle);
        Activate();
        View.Focus();
        Native.FreeCursor();
        Native.BringCursor(handle);
    }
}
