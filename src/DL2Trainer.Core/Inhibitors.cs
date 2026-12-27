namespace DL2Trainer.Core;

/// <summary>
/// Shows inhibitors on the map. All of them share one icon description, which has 40 variants
/// (by time of day, marked or not, and icon state). One byte in each variant holds the map settings.
/// </summary>
internal sealed class Inhibitors(Game game)
{
    public const string Icon = "MiscIcon_CollectableInhibitor";
    public const int Variants = 40, VariantSize = 0xA0, Flags = 0x10 + 0x9A;
    /// <summary>Shown: on the map, also in unexplored areas, and not pushed to the map's edge. Same bits as the game's own inhibitor signal icon.</summary>
    public const byte Hidden = 0x04, Shown = 0xA1;

    public void Show()
    {
        var at = game.MapIcon(Icon);
        if (at == 0) throw new TrainerException("The game's map icons were not found.");
        if (!Set(at, Shown)) throw new TrainerException("The game's map icons are different than expected, so nothing was changed.");
    }

    /// <summary>Shows them again if the game loaded its icons anew.</summary>
    public void Apply() => Set(game.MapIcon(Icon), Shown);
    public void Hide() => Set(game.MapIcon(Icon), Hidden);

    private bool Set(ulong at, byte value)
    {
        if (game.Memory.Bytes(at, Variants * VariantSize + 0x10) is not { } now) return false;
        var places = Enumerable.Range(0, Variants).Select(i => Flags + i * VariantSize).ToList();
        if (places.Any(p => now[p] is not (Hidden or Shown))) return false;
        foreach (var p in places.Where(p => now[p] != value)) game.Memory.Write(at + (ulong)p, [value]);
        return true;
    }
}
