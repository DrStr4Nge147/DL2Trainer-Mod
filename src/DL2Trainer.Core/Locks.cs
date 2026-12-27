namespace DL2Trainer.Core;

/// <param name="Value">New value, given the game's own unmodified one.</param>
public sealed record Lock(uint Offset, VarKind Kind, Func<float, float> Value);

/// <summary>Player variables held at a value. They are written again on every tick, because the game resets them.</summary>
public sealed class LockSet(Game game)
{
    private readonly Dictionary<string, IReadOnlyList<Lock>> active = [];

    public void On(string id, IReadOnlyList<Lock> locks)
    {
        if (locks.Any(l => game.Variable(l.Offset, l.Kind) == 0)) throw new TrainerException("Load your save first.");
        active[id] = locks;
        Apply();
    }

    public void Off(string id)
    {
        if (!active.Remove(id, out var locks)) return;
        foreach (var l in locks)
        {
            var at = game.Variable(l.Offset, l.Kind);
            if (at != 0 && Original(at, l.Kind) is { } original) Set(at, l.Kind, original);
        }
        // Another cheat may hold the same variable.
        Apply();
    }

    public void Apply()
    {
        foreach (var l in active.Values.SelectMany(x => x))
        {
            var at = game.Variable(l.Offset, l.Kind);
            if (at != 0 && Original(at, l.Kind) is { } original) Set(at, l.Kind, l.Value(original));
        }
    }

    // The game keeps the unmodified value 4 bytes (number) or 1 byte (switch) after the live one.
    private float? Original(ulong at, VarKind kind) => kind == VarKind.Float ? game.Memory.F32(at + 4) : game.Memory.U8(at + 1);

    private void Set(ulong at, VarKind kind, float value)
    {
        if (kind == VarKind.Float) game.Memory.Put(at, value);
        else game.Memory.Write(at, [(byte)value]);
    }
}
