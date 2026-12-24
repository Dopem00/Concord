using System.Text;

namespace Concord.Core.Util;

/// <summary>The text of MO2's list files. MO2 writes modlist.txt and loadorder.txt in UTF-8, but plugins.txt in the
/// code page of this Windows (the game reads it that way), so a plugin name with an accent or a Cyrillic letter is not
/// UTF-8 there. Each line is read as UTF-8 when it is that, else in the code page.</summary>
public static class ListText
{
    /// <summary>Test hook: another code page than this Windows'.</summary>
    internal static Encoding? AnsiForTest;

    private static readonly UTF8Encoding Strict = new(false, true);

    private static readonly Lazy<Encoding> System = new(() => CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.Latin1);

    public static Encoding Ansi => AnsiForTest ?? System.Value;

    public static string Decode(byte[] line)
    {
        try { return Strict.GetString(line); }
        catch (DecoderFallbackException) { return Ansi.GetString(line); }
    }

    /// <summary>The text in the code page, null when it has no byte for a letter in it: MO2 leaves such a plugin out too.</summary>
    public static byte[]? EncodeAnsi(string text)
    {
        var b = Ansi.GetBytes(text);
        return Ansi.GetString(b) == text ? b : null;
    }

    /// <summary>The lines without their ends (read with sharing: MO2 may write the file now).</summary>
    public static List<string> ReadLines(string path)
    {
        var b = LiveFile.ReadAllBytes(path);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return LiveFile.ReadLines(path, out _);
        var lines = new List<string>();
        var start = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
        while (start < b.Length)
        {
            var end = Array.IndexOf(b, (byte)'\n', start);
            if (end < 0) end = b.Length;
            lines.Add(Decode(b[start..end]).TrimEnd('\r'));
            start = end + 1;
        }
        return lines;
    }
}
