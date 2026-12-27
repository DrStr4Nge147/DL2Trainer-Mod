using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DL2Trainer;

/// <summary>The icon in the system tray. With no window, it also shows the status and reports problems.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const string Title = "Dying Light 2 Trainer";
    private const int TipLimit = 127; // a longer tooltip throws
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Forms.ToolStripMenuItem state = new() { Enabled = false }, open = new("Open overlay");
    private readonly Drawing.Font bold;
    private readonly Forms.NotifyIcon icon;
    private string status = "";
    private bool disposed;

    public event Action? Open, Exit;
    public event Action<bool>? Sounds, Remember;

    public TrayIcon(Stream ico, bool sounds, bool remember)
    {
        bold = new Drawing.Font(open.Font, Drawing.FontStyle.Bold); // marks the default item
        open.Font = bold;
        open.Click += (_, _) => Open?.Invoke();
        var sound = new Forms.ToolStripMenuItem("Hotkey sounds") { CheckOnClick = true, Checked = sounds };
        sound.CheckedChanged += (_, _) => Sounds?.Invoke(sound.Checked);
        var keep = new Forms.ToolStripMenuItem("Remember cheats") { CheckOnClick = true, Checked = remember };
        keep.CheckedChanged += (_, _) => Remember?.Invoke(keep.Checked);
        menu.Items.AddRange([state, open, sound, keep, new Forms.ToolStripSeparator(), new Forms.ToolStripMenuItem("Exit", null, (_, _) => Exit?.Invoke())]);
        using (ico) icon = new Forms.NotifyIcon { Icon = new Drawing.Icon(ico, Forms.SystemInformation.SmallIconSize), Text = Title, ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open?.Invoke(); };
    }

    /// <summary>Shows the current status. A status the user must act on is also announced, once.</summary>
    /// <param name="attached">The game is there, so the overlay can be opened.</param>
    public void Update(string now, bool attached)
    {
        if (disposed) return;
        open.Enabled = attached;
        if (now == status) return;
        status = state.Text = now;
        var tip = $"{Title}\n{now}";
        icon.Text = tip.Length <= TipLimit ? tip : tip[..(TipLimit - 1)] + "…";
        // Anything else is a problem, such as an unsupported version or denied access.
        if (now is not ("Game not running" or "Waiting for the game to start" or "Load your save" or "Connected" or "Closed")) Notify(now, true);
    }

    public void Notify(string text, bool problem = false)
    {
        if (!disposed) icon.ShowBalloonTip(5000, Title, text, problem ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var image = icon.Icon;
        icon.Visible = false;
        icon.Dispose();
        image?.Dispose();
        menu.Dispose();
        bold.Dispose();
    }
}
