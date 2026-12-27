namespace DL2Trainer.Core;

/// <summary>Switches the remembered cheats back on, once for each time the game is started.</summary>
public sealed class Restore(Trainer trainer, Preferences preferences)
{
    /// <summary>Seconds a save has to be loaded first, because the game fills in its data bit by bit.</summary>
    public const int Settle = 5;
    /// <summary>Seconds to keep trying a cheat that does not switch on.</summary>
    public const int Patience = 30;

    private Game? game;
    private int loaded;
    private bool done;

    /// <summary>Call about once a second. Returns a message for the user when it is finished, otherwise null.</summary>
    public (string Text, bool Error)? Tick()
    {
        if (trainer.Game != game) (game, loaded, done) = (trainer.Game, 0, false);
        if (game is null || done) return null;
        if (!trainer.Ready) { loaded = 0; return null; }
        if (++loaded < Settle) return null;

        var failed = new List<string>();
        foreach (var c in Catalog.All.Where(c => preferences.Enabled.Contains(c.Id) && !trainer.IsOn(c.Id)))
        {
            try { trainer.Switch(c, true); }
            catch (TrainerException) { failed.Add(c.Label); }
        }
        if (failed.Count > 0 && loaded < Settle + Patience) return null;
        done = true;
        if (failed.Count > 0) return ($"Could not switch back on: {string.Join(", ", failed)}", true);
        var count = preferences.Enabled.Count;
        return count == 0 ? null : (count == 1 ? "1 cheat is on again" : $"{count} cheats are on again", false);
    }
}
