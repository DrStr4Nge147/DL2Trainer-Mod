using System.Text;

namespace DL2Trainer.Core;

/// <summary>A problem the user can act on. The message is shown as is.</summary>
public sealed class TrainerException(string message) : Exception(message);

/// <summary>Memory of the game, or a stand-in for it in tests.</summary>
public interface IMemory
{
    bool Read(ulong address, Span<byte> buffer);
    bool Write(ulong address, ReadOnlySpan<byte> data);
    /// <summary>Writes to pages that are normally read-only, such as code.</summary>
    bool WriteProtected(ulong address, ReadOnlySpan<byte> data);
    /// <summary>Reserves executable memory within reach of a 32-bit jump from <paramref name="near"/>. Returns 0 on failure.</summary>
    ulong Allocate(ulong near, int size);
}

public static class MemoryExtensions
{
    /// <summary>The game keeps extra data in the top 16 bits of many pointers.</summary>
    public const ulong PointerMask = 0xFFFFFFFFFFFF;

    public static byte[]? Bytes(this IMemory m, ulong address, int count)
    {
        var b = new byte[count];
        return address != 0 && m.Read(address, b) ? b : null;
    }

    /// <summary>Reads a pointer-sized value. Returns 0 when the address cannot be read.</summary>
    public static ulong U64(this IMemory m, ulong address)
    {
        Span<byte> b = stackalloc byte[8];
        return address != 0 && m.Read(address, b) ? BitConverter.ToUInt64(b) : 0;
    }

    public static uint? U32(this IMemory m, ulong address)
    {
        Span<byte> b = stackalloc byte[4];
        return address != 0 && m.Read(address, b) ? BitConverter.ToUInt32(b) : null;
    }

    public static float? F32(this IMemory m, ulong address)
    {
        Span<byte> b = stackalloc byte[4];
        return address != 0 && m.Read(address, b) ? BitConverter.ToSingle(b) : null;
    }

    public static byte? U8(this IMemory m, ulong address)
    {
        Span<byte> b = stackalloc byte[1];
        return address != 0 && m.Read(address, b) ? b[0] : null;
    }

    // ---- Strict access: a failed read must never pass as 0. ----

    public static byte[] Require(this IMemory m, ulong address, int count) =>
        m.Bytes(address, count) ?? throw new TrainerException("Game memory changed or could not be read. Try again.");
    public static ulong Require64(this IMemory m, ulong address) => BitConverter.ToUInt64(m.Require(address, 8));

    public static bool Put(this IMemory m, ulong address, uint value) => m.Write(address, BitConverter.GetBytes(value));
    public static bool Put(this IMemory m, ulong address, float value) => m.Write(address, BitConverter.GetBytes(value));
    public static bool Put(this IMemory m, ulong address, ulong value) => m.Write(address, BitConverter.GetBytes(value));
    public static bool Put(this IMemory m, ulong address, double value) => m.Write(address, BitConverter.GetBytes(value));

    public static string? Text(this IMemory m, ulong address, int limit)
    {
        if (address == 0) return null;
        var b = new byte[limit];
        // A short string can sit at the end of readable memory, so fall back to smaller reads.
        while (!m.Read(address, b))
        {
            if (b.Length <= 8) return null;
            b = new byte[b.Length / 2];
        }
        var end = Array.IndexOf(b, (byte)0);
        return Encoding.Latin1.GetString(b, 0, end < 0 ? b.Length : end);
    }

    /// <summary>
    /// Reads one of the game's lists: a tagged pointer followed by a count. Short lists keep
    /// their length + 1 in the top byte of the pointer instead.
    /// </summary>
    public static (ulong Items, int Count) List(this IMemory m, ulong address, int limit)
    {
        var raw = m.U64(address);
        var items = raw & PointerMask;
        if (items == 0) return (0, 0);
        var tag = (int)(raw >> 56);
        var count = tag != 0 ? tag - 1 : (long)(m.U32(address + 8) ?? 0);
        return count >= 0 && count <= limit ? (items, (int)count) : (0, 0);
    }
}
