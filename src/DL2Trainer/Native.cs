using System.Runtime.InteropServices;

namespace DL2Trainer;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] private static extern bool AttachThreadInput(int from, int to, bool attach);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] private static extern bool IsIconic(nint window);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32")] private static extern bool ClipCursor(nint rect);
    [DllImport("user32")] private static extern int ShowCursor(bool show);
    [DllImport("user32")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32")] private static extern nint SetWindowLongPtrW(nint window, int index, nint value);

    [DllImport("winmm")] private static extern bool PlaySoundW(nint sound, nint module, uint flags);

    /// <summary>Plays a wave file from memory without waiting. The array must be pinned and stay alive.</summary>
    public static void PlayWave(byte[] pinned) =>
        PlaySoundW(Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0), 0, 0x0001 | 0x0002 | 0x0004); // async, no default sound, memory

    public static bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    public static int FrontProcess()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        return id;
    }

    public static bool IsFrontMine() => FrontProcess() == Environment.ProcessId;

    /// <summary>Windows only lets the program in front hand over the keyboard, so join its input for a moment.</summary>
    public static void Focus(nint window)
    {
        var front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var mine = GetWindowThreadProcessId(window, out _);
        var join = front != 0 && front != mine && AttachThreadInput(mine, front, true);
        SetForegroundWindow(window);
        if (join) AttachThreadInput(mine, front, false);
    }

    public static void Restore(nint window)
    {
        if (IsIconic(window)) ShowWindow(window, 9);
    }

    /// <summary>Puts a window in the top left part of the game, on whichever screen that is.</summary>
    public static void PlaceOver(nint window, nint game, int margin)
    {
        if (!GetWindowRect(game, out var r)) return;
        // First move it to that screen, so its size follows that screen's scaling.
        for (var i = 0; i < 2; i++)
        {
            var m = (int)(margin * GetDpiForWindow(window) / 96.0);
            SetWindowPos(window, -1, r.Left + m, r.Top + m, 0, 0, 0x0001 | 0x0010); // keep size, do not activate
        }
    }

    /// <summary>
    /// Centres the top part of a window on the game, on whichever screen that is. The width and the height of
    /// that part are in the window's own units.
    /// </summary>
    public static void PlaceCentre(nint window, nint game, double width, double height)
    {
        if (!GetWindowRect(game, out var r)) return;
        // First move it to that screen, so its size follows that screen's scaling.
        for (var i = 0; i < 2; i++)
        {
            var scale = GetDpiForWindow(window) / 96.0;
            var x = (r.Left + r.Right - (int)(width * scale)) / 2;
            var y = (r.Top + r.Bottom - (int)(height * scale)) / 2;
            SetWindowPos(window, -1, x, y, 0, 0, 0x0001 | 0x0010); // keep size, do not activate
        }
    }

    /// <summary>Centres a window at the top of the game, on whichever screen that is. The width and the margin are in the window's own units.</summary>
    public static void PlaceTop(nint window, nint game, double width, double margin)
    {
        if (!GetWindowRect(game, out var r)) return;
        // First move it to that screen, so its size follows that screen's scaling.
        for (var i = 0; i < 2; i++)
        {
            var scale = GetDpiForWindow(window) / 96.0;
            SetWindowPos(window, -1, (r.Left + r.Right - (int)(width * scale)) / 2, r.Top + (int)(margin * scale), 0, 0, 0x0001 | 0x0010); // keep size, do not activate
        }
    }

    /// <summary>The game locks the mouse to its window, and joining its input can pass on its hidden cursor. Undoes both.</summary>
    public static void FreeCursor()
    {
        ClipCursor(0);
        // Windows counts shows and hides, and shows the cursor from 0. This leaves the count at exactly 0 or as it was above.
        var count = ShowCursor(true);
        if (count > 0) ShowCursor(false);
        for (var i = 0; i < 100 && count < 0; i++) count = ShowCursor(true);
    }

    /// <summary>Moves the mouse to the middle of a window, unless it is already over it.</summary>
    public static void BringCursor(nint window)
    {
        if (!GetWindowRect(window, out var r) || !GetCursorPos(out var p)) return;
        if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return;
        SetCursorPos((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    public static void MakeClickThrough(nint window)
    {
        const int exStyle = -20;
        SetWindowLongPtrW(window, exStyle, GetWindowLongPtrW(window, exStyle) | 0x20 | 0x80 | 0x08000000); // transparent, tool window, never active
    }
}
