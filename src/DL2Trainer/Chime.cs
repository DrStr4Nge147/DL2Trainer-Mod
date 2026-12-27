using System.IO;

namespace DL2Trainer;

/// <summary>The short sounds for a cheat switched by hotkey: rising for on, falling for off.</summary>
internal static class Chime
{
    private const int Rate = 44100;
    private static readonly byte[] On = Build(660, 990), Off = Build(660, 440);

    public static void Play(bool on) => Native.PlayWave(on ? On : Off);

    /// <summary>A mono 16-bit wave file with one tone after the other. Pinned, because Windows reads it while it plays.</summary>
    private static byte[] Build(params int[] tones)
    {
        const int length = Rate * 80 / 1000, fade = Rate * 8 / 1000;
        const double volume = 0.2;
        var size = tones.Length * length * 2;
        var wave = GC.AllocateArray<byte>(44 + size, pinned: true);
        using var w = new BinaryWriter(new MemoryStream(wave));
        w.Write("RIFF"u8); w.Write(36 + size); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(size);
        foreach (var tone in tones)
            for (var i = 0; i < length; i++)
            {
                // Fading each tone in and out avoids clicks.
                var level = Math.Min(1, Math.Min(i, length - 1 - i) / (double)fade);
                w.Write((short)(Math.Sin(2 * Math.PI * tone * i / Rate) * level * volume * short.MaxValue));
            }
        return wave;
    }
}
