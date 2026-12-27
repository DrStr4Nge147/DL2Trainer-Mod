using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DL2Trainer;

/// <summary>A short confirmation in the game after a hotkey. It never takes the mouse or the keyboard.</summary>
public partial class ToastWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };

    public ToastWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => { timer.Stop(); Hide(); };
        SourceInitialized += (_, _) => Native.MakeClickThrough(new WindowInteropHelper(this).Handle);
    }

    public void Say(string text, bool error, nint gameWindow)
    {
        Line.Text = text;
        Dot.Fill = (Brush)FindResource(error ? "Bad" : "Accent");
        Show();
        Native.PlaceOver(new WindowInteropHelper(this).Handle, gameWindow, 48);
        timer.Stop();
        timer.Start();
    }
}
