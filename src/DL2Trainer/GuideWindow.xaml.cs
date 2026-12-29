using System.Windows;
using System.Windows.Interop;
using DL2Trainer.Core;

namespace DL2Trainer;

/// <summary>The arrow at the top of the game. Up means straight ahead. It never takes the mouse or the keyboard.</summary>
public partial class GuideWindow : Window
{
    public GuideWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeClickThrough(new WindowInteropHelper(this).Handle);
    }

    public void Point(string title, Direction way, nint gameWindow)
    {
        Turn.Angle = way.Angle;
        Way.Text = $"{way.DistanceText}, {way.HeightText}";
        Line.Text = title;
        if (IsVisible) return;
        Show();
        Native.PlaceTop(new WindowInteropHelper(this).Handle, gameWindow, Width, 72);
    }
}
