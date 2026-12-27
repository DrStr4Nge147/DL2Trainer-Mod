namespace DL2Trainer.Core;

/// <summary>
/// Moves the player to a spot and lands them safely. The world there loads after the player arrives, so they
/// are held in place while the game's ray test looks for a surface. Once the same surface is found repeatedly,
/// they are put just above it. Without ground, or if they keep falling through, they go back to the start.
/// Call <see cref="Tick"/> every 50 ms.
/// </summary>
public sealed class Landing
{
    private readonly Game game;
    private readonly Cave cave;
    private readonly byte[] hold;
    private readonly float top, bottom;
    private uint kind = 1;
    private int ticks, falls, since, same, still;
    private float? ground;
    private float last, height;
    private bool searching, returning;

    public byte[] Origin { get; }
    public bool Finished { get; private set; }
    /// <summary>True when the player was sent back because no ground was found.</summary>
    public bool WentBack => returning;

    /// <param name="hold">Matrix the player is held at during the search.</param>
    public Landing(Game game, Cave cave, byte[] origin, byte[] hold, float top, float bottom)
    {
        (this.game, this.cave, Origin, this.hold, this.top, this.bottom) = (game, cave, origin, hold, top, bottom);
        Search();
    }

    public static (float X, float Y, float Z) Position(byte[] m) => (BitConverter.ToSingle(m, 0x0C), BitConverter.ToSingle(m, 0x1C), BitConverter.ToSingle(m, 0x2C));

    public static byte[] Placed(byte[] m, float? x = null, float? y = null, float? z = null)
    {
        var copy = (byte[])m.Clone();
        if (x is { } a) BitConverter.GetBytes(a).CopyTo(copy, 0x0C);
        if (y is { } b) BitConverter.GetBytes(b).CopyTo(copy, 0x1C);
        if (z is { } c) BitConverter.GetBytes(c).CopyTo(copy, 0x2C);
        return copy;
    }

    private void Search()
    {
        (searching, since, same, ground) = (true, 0, 0, null);
        cave.ResetRay();
        cave.Move(hold);
    }

    private void Drop(byte[] target)
    {
        (searching, since, still, height) = (false, 0, 0, Position(target).Y);
        cave.Move(target);
    }

    private void GoBack()
    {
        returning = true;
        Drop(Origin);
    }

    /// <summary>Reads the last ray test and asks for the next one. Returns true when a result arrived.</summary>
    private bool Probe()
    {
        var (state, y) = cave.RayResult();
        if (state == 1) return false;
        if (state == 2)
        {
            if (y is { } v)
            {
                same = ground is { } g && Math.Abs(v - g) < 0.1f ? same + 1 : 1;
                ground = v;
            }
            else
            {
                // Nothing solid of this kind: try the wider set of surfaces next, and the reverse.
                (same, ground, kind) = (0, null, kind == 1 ? 7u : 1u);
            }
        }
        var (x, _, z) = Position(hold);
        cave.RequestRay(kind, x, z, top, bottom);
        return state == 2;
    }

    public void Tick()
    {
        if (Finished) return;
        // Give up after two minutes.
        if (++ticks > 2400) { Finished = true; return; }
        if (cave.MovePending || game.Memory.F32(OrZero(game.PlayerMatrix())) is not { } y) return;

        if (searching)
        {
            if (y < Position(hold).Y - 1.5f) cave.Move(hold);
            if (!Probe()) return;
            since++;
            if (since >= 20 && same >= 10) Drop(Placed(hold, y: ground!.Value + 1));
            else if (since > 400) GoBack();
            return;
        }

        since++;
        if (since < 4) { last = y; return; }
        if (y < height - 6)
        {
            falls++;
            if (returning) Drop(Origin);
            else if (falls >= 5) GoBack();
            else Search();
            return;
        }
        // Exactly at the target height means the player has not started to fall yet (menu open or loading).
        var moved = Math.Abs(y - height) > 0.05f || returning;
        still = moved && Math.Abs(y - last) < 0.02f ? still + 1 : 0;
        last = y;
        // Done after standing still for 1 second, or 8 seconds without falling through.
        if (still >= 20 || (moved && since >= 160)) Finished = true;

        static ulong OrZero(ulong matrix) => matrix == 0 ? 0 : matrix + 0x1C;
    }
}
