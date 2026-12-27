namespace DL2Trainer.Core;

/// <summary>
/// Makes days and nights pass faster or slower by changing how long the game takes for one.
/// The game has several lengths and uses one of them at a time, so all are changed.
/// </summary>
internal sealed class DayLength(Game game)
{
    private ulong cycle;
    private readonly float[] original = new float[Layout.DayLengths.Length], written = new float[Layout.DayLengths.Length];

    // Real lengths are thousands of seconds. Anything far from that is not what we think it is.
    private static bool Valid(float? seconds) => seconds is >= 60 and <= 1_000_000;
    private float? Read(ulong at, int i) => game.Memory.F32(at + Layout.DayLengths[i]);

    public void On(float multiplier)
    {
        var at = game.DayCycle();
        if (at == 0) throw new TrainerException("The game's clock was not found.");
        if (Enumerable.Range(0, original.Length).Any(i => !Valid(Read(at, i))))
            throw new TrainerException("The game's day length is different than expected, so nothing was changed.");
        cycle = 0;
        Apply(multiplier);
    }

    /// <summary>A length we did not write was set by the game, so it is the one to scale and restore.</summary>
    public void Apply(float multiplier)
    {
        var at = game.DayCycle();
        if (at == 0) return;
        if (at != cycle)
        {
            cycle = at;
            Array.Fill(written, float.NaN);
        }
        for (var i = 0; i < original.Length; i++)
        {
            if (Read(at, i) is not { } now) continue;
            if (now != written[i])
            {
                if (!Valid(now)) continue;
                original[i] = now;
            }
            var value = original[i] / multiplier;
            if (game.Memory.Put(at + Layout.DayLengths[i], value)) written[i] = value;
        }
    }

    public void Off()
    {
        var at = game.DayCycle();
        if (at != 0 && at == cycle)
            for (var i = 0; i < original.Length; i++)
                if (Read(at, i) == written[i]) game.Memory.Put(at + Layout.DayLengths[i], original[i]);
        cycle = 0;
    }
}
