using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Verify;

/// <summary>One save as the game's Load menu shows it: its number, character, level, location, the game-time text of
/// the header, the file's time and size; Plugins / LightPlugins are the save's own plugin lists (read only when asked:
/// they need the body decompressed). LongStrings: a Papyrus string of 4096+ bytes (null = not checked).</summary>
public sealed record SaveRow(string File, int Number, string Character, int Level, string Location, string GameTime, DateTime Written,
    long Size, List<string>? Plugins = null, List<string>? LightPlugins = null, bool? LongStrings = null);

/// <summary>Reads the header of Skyrim SE saves (.ess): "TESV_SAVEGAME", header size, version, save number, player name,
/// level, location, game time, race, sex, experience, file time, screenshot size, compression. Nothing is written.</summary>
public static class SaveList
{
    static SaveList() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>The header of one save; plugins: also its plugin lists (the body is decompressed for them).</summary>
    public static SaveRow Read(string ess, bool plugins = false)
    {
        var fi = new FileInfo(ess);
        byte[] b;
        if (plugins) b = System.IO.File.ReadAllBytes(ess);
        else
        {
            // the header is small: the first 4 KB hold it
            using var fs = new FileStream(ess, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            b = new byte[Math.Min(fs.Length, 4096)];
            fs.ReadExactly(b);
        }
        if (b.Length < 30 || Encoding.ASCII.GetString(b, 0, 13) != "TESV_SAVEGAME") throw new InvalidDataException($"{fi.Name}: not a Skyrim SE save (no TESV_SAVEGAME header)");
        var cp = Encoding.GetEncoding(1252);
        var p = 17;
        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p)); p += 4; return v; }
        string W() { int n = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(p)); var s = cp.GetString(b, p + 2, n); p += 2 + n; return s; }
        U32(); // version
        var number = (int)U32();
        var name = W();
        var level = (int)U32();
        var location = W();
        var gameTime = W();
        List<string>? list = null, light = null;
        if (plugins)
        {
            var (body, _, _, _, _, _) = SaveHealth.ReadEss(b);
            (list, light) = PluginLists(body, cp);
        }
        return new SaveRow(fi.Name, number, name, level, location, gameTime, fi.LastWriteTime, fi.Length, list, light);
    }

    /// <summary>The body's plugin lists: form version, plugin info size, count + names, then (SE) the light plugins.</summary>
    public static (List<string> Plugins, List<string> Light) PluginLists(byte[] body, Encoding cp)
    {
        var q = 1;
        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(q));
        q += 4;
        var end = q + size;
        string W() { int n = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(q)); var s = cp.GetString(body, q + 2, n); q += 2 + n; return s; }
        var count = body[q++];
        var list = new List<string>();
        for (var i = 0; i < count && q < end; i++) list.Add(W());
        var light = new List<string>();
        if (q + 2 <= end)
        {
            int lc = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(q));
            q += 2;
            for (var i = 0; i < lc && q < end; i++) light.Add(W());
        }
        return (list, light);
    }

    /// <summary>The saves of a folder, newest first (by file time), at most top.</summary>
    public static List<SaveRow> List(string folder, int top, List<string> problems)
    {
        var rows = new List<SaveRow>();
        if (!Directory.Exists(folder)) return rows;
        foreach (var f in new DirectoryInfo(folder).GetFiles("*.ess").OrderByDescending(f => f.LastWriteTimeUtc).Take(top))
            try { rows.Add(Read(f.FullName)); }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            { problems.Add($"{f.Name}: {e.Message}"); }
        return rows;
    }

    public static string Size(long bytes) => bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.0} MB" : $"{bytes / 1024} KB";

    public static string Render(IReadOnlyList<SaveRow> rows, string folder)
    {
        var sb = new StringBuilder("# Saves (the Load menu's view)\n\n").AppendLine($"Folder {folder}; newest first.").AppendLine();
        sb.AppendLine("| save | character | level | location | game time | written | size | long strings | file |").AppendLine("|---:|---|---:|---|---|---|---:|---|---|");
        foreach (var r in rows)
            sb.AppendLine($"| {r.Number} | {r.Character} | {r.Level} | {r.Location} | {r.GameTime} | {r.Written:yyyy-MM-dd HH:mm} | {Size(r.Size)} | " +
                          $"{(r.LongStrings == null ? "-" : r.LongStrings.Value ? "YES" : "no")} | {r.File} |");
        return sb.ToString();
    }
}
