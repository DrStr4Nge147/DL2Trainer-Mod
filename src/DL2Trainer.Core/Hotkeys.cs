namespace DL2Trainer.Core;

/// <summary>A key with optional Ctrl or Alt. Key is a Windows virtual key code.</summary>
public readonly record struct Hotkey(int Key, bool Ctrl = false, bool Alt = false)
{
    private static readonly Dictionary<int, string> Names = Build();
    private static readonly Dictionary<string, int> Codes = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<int, string> Build()
    {
        var n = new Dictionary<int, string>
        {
            [0x6A] = "Num *", [0x6B] = "Num +", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
            [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End", [0x24] = "Home", [0x2E] = "Delete",
        };
        for (var i = 0; i < 10; i++) { n[0x60 + i] = $"Num {i}"; n[0x30 + i] = $"{i}"; }
        for (var i = 1; i <= 12; i++) n[0x6F + i] = $"F{i}";
        for (var c = 'A'; c <= 'Z'; c++) n[c] = $"{c}";
        return n;
    }

    public bool IsValid => Names.ContainsKey(Key);
    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + Names.GetValueOrDefault(Key, "");

    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var (ctrl, alt) = (false, false);
        while (true)
        {
            if (text.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase)) { ctrl = true; text = text[5..]; }
            else if (text.StartsWith("Alt+", StringComparison.OrdinalIgnoreCase)) { alt = true; text = text[4..]; }
            else break;
        }
        return Codes.TryGetValue(text, out var key) ? new Hotkey(key, ctrl, alt) : null;
    }
}

/// <summary>The user's choices: hotkeys, multipliers, sounds and which cheats are on. Saved to a file after each change.</summary>
public sealed class Preferences
{
    private sealed record Saved(Dictionary<string, float>? Values, Dictionary<string, string>? Hotkeys, bool? Sounds = null, bool? Remember = null, List<string>? On = null);
    private static readonly System.Text.Json.JsonSerializerOptions Format = new() { WriteIndented = true };

    private readonly string? path;
    private readonly Trainer trainer;
    private readonly Dictionary<string, Hotkey> keys = [];
    private readonly HashSet<string> enabled = [];

    public IReadOnlyDictionary<string, Hotkey> Hotkeys => keys;

    /// <summary>Play a sound when a hotkey switches a cheat on or off.</summary>
    public bool Sounds { get; private set; } = true;

    /// <summary>Keep the switched on cheats for the next time.</summary>
    public bool Remember { get; private set; } = true;

    /// <summary>The cheats to switch on again, by ID. Empty when they are not remembered.</summary>
    public IReadOnlySet<string> Enabled => enabled;

    /// <param name="path">File to load from and save to, or null to keep nothing.</param>
    public Preferences(Trainer trainer, string? path)
    {
        (this.trainer, this.path) = (trainer, path);
        foreach (var c in Catalog.All) if (Hotkey.Parse(c.Hotkey) is { } k) keys[c.Id] = k;
        if (path is null || !File.Exists(path)) return;
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<Saved>(File.ReadAllText(path));
            Sounds = saved?.Sounds ?? true;
            Remember = saved?.Remember ?? true;
            if (Remember && saved?.On is { } on) enabled.UnionWith(Catalog.All.Where(c => c.IsSwitch && on.Contains(c.Id)).Select(c => c.Id));
            foreach (var c in Catalog.All)
            {
                if (c.Setting is { } s && saved?.Values?.TryGetValue(s, out var v) == true && float.IsFinite(v)) trainer.Settings[s] = Math.Clamp(v, c.Low, c.High);
                if (saved?.Hotkeys is not { } h || !h.TryGetValue(c.Id, out var text)) continue;
                if (Hotkey.Parse(text) is { } k) keys[c.Id] = k; else keys.Remove(c.Id);
            }
        }
        // A damaged file is not worth stopping for: the defaults apply and the next change replaces it.
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Gives a cheat a hotkey, or none. Returns the cheat that lost the same hotkey, if any.</summary>
    public Cheat? SetHotkey(string id, Hotkey? key)
    {
        string? loser = null;
        if (key is { } k)
        {
            loser = keys.FirstOrDefault(p => p.Value == k && p.Key != id).Key;
            if (loser is not null) keys.Remove(loser);
            keys[id] = k;
        }
        else keys.Remove(id);
        Save();
        return loser is null ? null : Catalog.Get(loser);
    }

    public void SetSounds(bool on)
    {
        Sounds = on;
        Save();
    }

    public void SetRemember(bool on)
    {
        Remember = on;
        enabled.Clear();
        if (on) AddActive();
        Save();
    }

    /// <summary>Call after the user switched a cheat. Others that are still waiting to be switched on again stay remembered.</summary>
    public void Switched(Cheat cheat)
    {
        if (!Remember) return;
        // Switching one cheat can also switch the one it needs, or the ones that need it.
        if (!trainer.IsOn(cheat.Id)) enabled.RemoveWhere(id => id == cheat.Id || Catalog.Get(id).Needs == cheat.Id);
        AddActive();
        Save();
    }

    private void AddActive() => enabled.UnionWith(Catalog.All.Where(c => trainer.IsOn(c.Id)).Select(c => c.Id));

    public void Save()
    {
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Cheats without a hotkey are saved as empty, so a removed default stays removed.
            var hotkeys = Catalog.All.Where(c => c.Hotkey is not null || keys.ContainsKey(c.Id))
                .ToDictionary(c => c.Id, c => keys.TryGetValue(c.Id, out var k) ? k.ToString() : "");
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new Saved(trainer.Settings, hotkeys, Sounds, Remember, [.. enabled]), Format));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
