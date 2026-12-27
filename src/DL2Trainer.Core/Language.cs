using System.IO.Compression;
using System.Text;

namespace DL2Trainer.Core;

/// <summary>
/// Display names from the game's installed English text archive. The archive is read on first use.
/// Without a readable one there are no names, and items show their internal ids.
/// </summary>
public sealed class Language
{
    private const string Entry = "texts/pc/pc_en_lang.binsloc";
    private const int MaxStrings = 300000, MaxBytes = 256 << 20;
    private readonly Lazy<Dictionary<string, string>> texts;

    public Language(string? archive) : this(() => archive) { }

    internal Language(Func<string?> archive) => texts = new(() => Read(archive()));

    /// <summary>Number of keys that have a text.</summary>
    public int Count => texts.Value.Count;

    /// <summary>The archive belonging to a game DLL: four folders up from it, or null.</summary>
    public static string? ArchiveFor(string? gameDll)
    {
        var folder = gameDll;
        for (var i = 0; i < 4; i++) folder = Path.GetDirectoryName(folder);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "source", "data_lang", "dataen.pak");
    }

    /// <summary>Text for a key, following texts that only name another key. Empty if there is none.</summary>
    public string DisplayName(string key)
    {
        for (var i = 0; i < 8; i++)
        {
            var value = texts.Value.GetValueOrDefault(key, "");
            if (value.Length <= 2 || value[0] != '&' || value[^1] != '&' || value.Count(c => c == '&') != 2) return value;
            key = value[1..^1];
        }
        return "";
    }

    /// <summary>Keys to try for a definition without a name key of its own.</summary>
    internal static IEnumerable<string> NameKeys(string code)
    {
        yield return code + "_n";
        var stem = code.TrimEnd("0123456789".ToCharArray());
        if (stem != code && stem.EndsWith('_')) yield return stem + "n"; // Upgrade levels share one name.
        var split = code.IndexOf('_');
        var (kind, skin) = split < 0 ? (code, "") : (code[..split], code[(split + 1)..]);
        if (!kind.Equals("parachute", StringComparison.OrdinalIgnoreCase)) yield break;
        // Paragliders are named by their tool skin.
        if (skin.Length == 0) { yield return "Tool_Paraglider"; yield break; }
        yield return $"ToolSkin_Paraglider_{skin}_n";
        yield return $"ToolSkin_Paraglider_{skin.Replace("_", "")}_n";
    }

    private static Dictionary<string, string> Read(string? path)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (path is null || !File.Exists(path)) return found;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry(Entry);
            if (entry is null || entry.Length is <= 0 or > MaxBytes) return found;
            var data = new byte[entry.Length];
            using (var stream = entry.Open()) stream.ReadExactly(data);
            var start = data.AsSpan(0, Math.Min(data.Length, 128)).IndexOf("m_keys"u8);
            var (keys, end) = Field(data, start, "m_keys"u8);
            var (values, _) = Field(data, end + 3, "m_Values"u8);
            if (keys.Length != values.Length) return found;
            for (var i = 0; i < keys.Length; i++)
            {
                if (values[i].Trim() is { Length: > 0 } value) found[keys[i]] = value;
            }
        }
        // A damaged archive must never stop the trainer: it only costs the names.
        catch (Exception) { found.Clear(); }
        return found;
    }

    /// <summary>A named array of length-prefixed strings. Returns it and the offset after it.</summary>
    private static (string[] Strings, int End) Field(byte[] data, int offset, ReadOnlySpan<byte> name)
    {
        if (offset < 0 || offset > data.Length - name.Length - 8 || !data.AsSpan(offset, name.Length).SequenceEqual(name))
        {
            throw new InvalidDataException("Unsupported localization format");
        }
        var count = BitConverter.ToUInt32(data, offset + name.Length + 4);
        offset += name.Length + 8;
        if (count > MaxStrings) throw new InvalidDataException("Unsupported localization size");
        var strings = new string[count];
        for (var i = 0; i < strings.Length; i++)
        {
            // Both throw when the file ends early.
            int length = BitConverter.ToUInt16(data.AsSpan(offset, 2));
            strings[i] = Encoding.UTF8.GetString(data.AsSpan(offset + 2, length));
            offset += 2 + length;
        }
        return (strings, offset);
    }
}
