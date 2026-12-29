using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using DL2Trainer.Core;
using Menu = DL2Trainer.Core.Menu;

namespace DL2Trainer;

public partial class App : Application
{
    private const int RightButton = 0x02, Insert = 0x2D, Ctrl = 0x11, Alt = 0x12;
    private readonly Trainer trainer = new();
    private readonly HashSet<int> held = [];
    private Mutex? single;
    private Preferences preferences = null!;
    private Restore restore = null!;
    private Menu menu = null!;
    private OverlayWindow overlay = null!;
    private ToastWindow toast = null!;
    private GuideWindow guide = null!;
    private QuickGive give = null!;
    private QuickWindow quick = null!;
    private TrayIcon? tray;
    private nint gameWindow;
    private bool rightHeld;
    private int beat;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        single = new Mutex(true, "DL2Trainer", out var first);
        if (!first) { single = null; MessageBox.Show("Dying Light 2 Trainer is already running in the tray.", "Dying Light 2 Trainer"); Shutdown(); return; }
        DispatcherUnhandledException += (_, x) =>
        {
            x.Handled = true;
            tray?.Dispose();
            MessageBox.Show($"Something went wrong, so the trainer turned everything off and will close.\n\n{x.Exception.Message}", "Dying Light 2 Trainer", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        };

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DL2Trainer");
        preferences = new Preferences(trainer, Path.Combine(folder, "settings.json"));
        restore = new Restore(trainer, preferences);
        menu = new Menu(trainer, preferences);
        overlay = new OverlayWindow { DataContext = menu };
        toast = new ToastWindow();
        guide = new GuideWindow();
        menu.Leave += overlay.Hide;
        give = new QuickGive(trainer);
        quick = new QuickWindow(give);
        // The overlay shows this itself.
        trainer.Given += (text, error) => { if (!overlay.IsVisible) Toast(text, error); };
        trainer.Removed += (text, error) => { if (!overlay.IsVisible) Toast(text, error); };
        trainer.Finder.Found += text => { menu.Say(text); if (!overlay.IsVisible) Toast(text, false); };
        trainer.Notice += text => { menu.Say(text, true); Toast(text, true); };
        tray = new TrayIcon(GetResourceStream(new Uri("app.ico", UriKind.Relative)).Stream, preferences.Sounds, preferences.Remember);
        tray.Sounds += preferences.SetSounds;
        tray.Remember += preferences.SetRemember;
        // Queued: the overlay opens after the tray menu has closed, and problems reach the handler above.
        tray.Open += () => Dispatcher.BeginInvoke(new Action(OpenOverlay), DispatcherPriority.ApplicationIdle);
        tray.Exit += () => Dispatcher.BeginInvoke(new Action(Shutdown));
        tray.Notify("Running in the tray. In the game, press Insert for the overlay or Ctrl+Insert to get an item.");
        trainer.Refresh();
        tray.Update(trainer.Status, trainer.ProcessId != 0);

        Every(50, Beat);
        Every(20, Keys);
        Every(33, Guide);
    }

    private static void Every(int ms, Action action)
    {
        var t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => action();
        t.Start();
    }

    private void Beat()
    {
        trainer.Tick();
        if (++beat % 20 == 0)
        {
            var connected = trainer.ProcessId != 0;
            trainer.Refresh();
            // The game closed, so the trainer closes with it.
            if (connected && trainer.ProcessId == 0) { Shutdown(); return; }
            if (restore.Tick() is var (text, error)) { menu.Say(text, error); if (!overlay.IsVisible) Toast(text, error); }
        }
        if (beat % 5 != 0) return;
        tray?.Update(trainer.Status, trainer.ProcessId != 0);
        if (overlay.IsVisible) menu.Refresh();
        if (quick.IsVisible) give.Watch();
    }

    /// <summary>Brings the game to the front and opens the overlay over it, as Insert does there.</summary>
    private void OpenOverlay()
    {
        if (trainer.ProcessId == 0) { tray?.Notify(trainer.Status); return; }
        nint window = 0;
        try
        {
            using var game = Process.GetProcessById(trainer.ProcessId);
            window = game.MainWindowHandle;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        if (window == 0) { tray?.Notify("The game window was not found.", true); return; }
        Native.Restore(window);
        Native.Focus(window);
        ShowOverlay(gameWindow = window);
    }

    // The new window opens before the other hides, so the game does not take the keyboard back in between.
    private void ShowOverlay(nint game)
    {
        overlay.Open(game);
        if (quick.IsVisible) quick.HandOver();
    }

    private void ShowQuick(nint game)
    {
        quick.Open(game);
        if (overlay.IsVisible) overlay.HandOver();
    }

    /// <summary>Watches the hotkeys while the game, the overlay or the quick box is in front.</summary>
    private void Keys()
    {
        var front = Native.FrontProcess();
        var inGame = trainer.ProcessId != 0 && front == trainer.ProcessId;
        if (inGame) gameWindow = Native.GetForegroundWindow();
        var inOverlay = overlay.IsVisible && overlay.IsActive;
        var inQuick = quick.IsVisible && quick.IsActive;
        var open = overlay.IsVisible || quick.IsVisible;
        if (open && !inGame && !inOverlay && !inQuick && front != 0 && front != Environment.ProcessId) { overlay.Hide(); quick.Hide(); }
        // A right click in the game goes back to the open window. On release, so the game sees the whole click.
        var right = inGame && open && Native.IsDown(RightButton);
        var clicked = rightHeld && !right && inGame && open;
        rightHeld = right;
        if (clicked) { if (quick.IsVisible) quick.TakeInput(); else overlay.TakeInput(); return; }
        if (!inGame && !inOverlay && !inQuick)
        {
            held.Clear();
            return;
        }
        // The game can lock the mouse again while one of them is open.
        if (inOverlay || inQuick) Native.FreeCursor();
        if (Pressed(Insert))
        {
            if (!Native.IsDown(Ctrl)) { if (overlay.IsVisible) overlay.Hide(); else ShowOverlay(gameWindow); }
            // Not while the menu waits for a new hotkey.
            else if (!(overlay.IsVisible && menu.Capturing)) { if (quick.IsVisible) quick.Hide(); else ShowQuick(gameWindow); }
            return;
        }

        var (ctrl, alt) = (Native.IsDown(Ctrl), Native.IsDown(Alt));
        // Several hotkeys can share a key with different modifiers, so note each key only once.
        var pressed = preferences.Hotkeys.Values.Select(k => k.Key).Distinct().Where(Pressed).ToHashSet();
        // The quick box needs the number pad for its quantity, so no cheat hotkeys while it is open.
        if (pressed.Count == 0 || menu.Capturing || quick.IsVisible) return;
        foreach (var (id, key) in preferences.Hotkeys.ToList())
        {
            // While the overlay is open, plain keys other than the number pad belong to it.
            if (!pressed.Contains(key.Key) || key.Ctrl != ctrl || key.Alt != alt) continue;
            if (inOverlay && !ctrl && !alt && key.Key is < 0x60 or > 0x87) continue;
            if (inOverlay && !ctrl && !alt && overlay.TakesNumbers && key.Key <= 0x6F) continue;
            var cheat = Catalog.Get(id);
            var (text, error) = menu.Press(cheat);
            if (cheat.IsSwitch && !error && preferences.Sounds) Chime.Play(trainer.IsOn(id));
            if (!overlay.IsVisible) Toast(text, error);
        }
    }

    /// <summary>Shows the way to the chosen place while the game is in front and nothing of ours covers it.</summary>
    private void Guide()
    {
        var finder = trainer.Finder;
        if (finder.Target is not { } target || trainer.ProcessId == 0 || overlay.IsVisible || quick.IsVisible
            || Native.FrontProcess() != trainer.ProcessId || finder.Point() is not { } way)
        {
            if (guide.IsVisible) guide.Hide();
            return;
        }
        guide.Point(target.Title, way, Native.GetForegroundWindow());
    }

    private bool Pressed(int key)
    {
        if (!Native.IsDown(key)) { held.Remove(key); return false; }
        return held.Add(key);
    }

    private void Toast(string text, bool error)
    {
        // The last item can be reported after the quick box was opened again.
        if (gameWindow != 0 && (Native.GetForegroundWindow() == gameWindow || quick.IsVisible && quick.IsActive)) toast.Say(text, error, gameWindow);
    }

    /// <summary>Removes the icon and gives the game back. Safe to call twice.</summary>
    private void CloseDown()
    {
        tray?.Dispose();
        trainer.Dispose();
    }

    /// <summary>Windows may end the process soon after this, so do not wait for OnExit.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) CloseDown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CloseDown();
        single?.ReleaseMutex();
        base.OnExit(e);
    }
}
