using System.Text;

namespace Concord.Core.Util;

/// <summary>The files MO2 and the game keep using (lists, INIs, saves) as they are on disk: read without locking out MO2,
/// the game or an autosave (read, write and delete sharing), and text written back in the encoding it was read in. MO2
/// writes UTF-8, a hand editor may leave ANSI: a file that is not UTF-8 is read as Latin-1 and stays Latin-1, so a name
/// with accents is not turned into replacement marks in the copy Concord writes (review 22 Dec, C32). UTF-16 with its mark
/// stays UTF-16.</summary>
public static class LiveFile
{
    /// <summary>The sharing every reader of a live file uses: the writer (MO2, the game) is never refused.</summary>
    public const FileShare Shared = FileShare.ReadWrite | FileShare.Delete;

    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly UTF8Encoding Utf8Bom = new(true);

    /// <summary>File.ReadAllBytes with read, write and delete sharing.</summary>
    public static byte[] ReadAllBytes(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, Shared);
        using var ms = new MemoryStream(fs.CanSeek ? (int)Math.Min(fs.Length, int.MaxValue) : 0);
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The text and the encoding it was read in: UTF-16 with its mark, UTF-8 (with its BOM when the file had one), else Latin-1.</summary>
    public static string Read(string path, out Encoding encoding) => Decode(ReadAllBytes(SkyrimNet.SnFiles.Openable(path)), out encoding);

    /// <summary>Decodes as Read does.</summary>
    public static string Decode(byte[] bytes, out Encoding encoding)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = Encoding.Unicode;
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            encoding = bom ? Utf8Bom : Utf8;
            return text;
        }
        catch (DecoderFallbackException)
        {
            encoding = Encoding.Latin1;
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>The text as bytes in the encoding its file was read in, with the mark. Null when the file is in an old code
    /// page (read as Latin-1) and <paramref name="added"/>, the text put in, holds a letter outside plain ASCII: which byte
    /// that letter has there is not known.</summary>
    public static byte[]? Encode(string text, Encoding encoding, IEnumerable<string> added) =>
        encoding.CodePage == Encoding.Latin1.CodePage && !added.All(t => t.All(char.IsAscii)) ? null : [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];

    /// <summary>The lines (as File.ReadAllLines splits them) and the encoding they were read in.</summary>
    public static List<string> ReadLines(string path, out Encoding encoding)
    {
        var text = Read(path, out encoding);
        var lines = new List<string>();
        using var r = new StringReader(text);
        while (r.ReadLine() is { } l) lines.Add(l);
        return lines;
    }

    /// <summary>Writes the lines whole (AtomicFile) in <paramref name="encoding"/>; a Latin-1 file that now holds a
    /// character Latin-1 has no byte for is written as UTF-8 instead (nothing is lost either way).</summary>
    public static void WriteLines(string path, IReadOnlyCollection<string> lines, Encoding encoding) =>
        AtomicFile.WriteAllLines(path, lines, Fits(encoding, lines) ? encoding : Utf8);

    /// <summary>Writes the text whole (AtomicFile) in <paramref name="encoding"/>, as WriteLines.</summary>
    public static void WriteText(string path, string text, Encoding encoding) =>
        AtomicFile.WriteAllText(path, text, Fits(encoding, [text]) ? encoding : Utf8);

    private static bool Fits(Encoding encoding, IEnumerable<string> texts) =>
        encoding.CodePage != Encoding.Latin1.CodePage || texts.All(t => t.All(c => c <= 0xFF));
}
