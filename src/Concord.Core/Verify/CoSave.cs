using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Verify;

/// <summary>One record an SKSE plugin wrote into the co-save: Type = its four-character code, Version, Length (bytes).</summary>
public sealed record CoSaveRecord(string Type, uint Version, uint Length);

/// <summary>One SKSE plugin's block: Uid = the id it registered (SetUniqueID; "SKSE" for SKSE itself, id 0), Length =
/// its bytes, Records by type (count and bytes); Named = the loaded DLLs whose bytes hold that id (a lead, not a proof:
/// an id is a number in code); Problem = where the block does not add up.</summary>
public sealed record CoSavePlugin(string Uid, uint Length, List<(string Type, int Count, long Bytes)> Records, List<string> Named, string? Problem);

/// <summary>An SKSE co-save survey (stage S11), read-only: the .skse file SKSE writes beside every save. Layout as SKSE64's
/// Serialization.cpp writes it, little-endian: a 20-byte header (signature "SKSE", format version, SKSE version, runtime
/// version, plugin count), then per plugin {uid, record count, length of its records with their headers} and per record
/// {type, version, length} + data. SKSE's own block (uid 0) holds the plugin list at save time ("PLGN": a u16 count, then
/// per plugin a u8 index, a u16 light index when the index is 0xFE, a u16 name length and the name) and the scripts'
/// event registrations. Ported in idea from the Claude Code Modder's Toolkit's cosave-info (MIT), as code; the walk
/// follows SKSE's structure instead of scanning for codes. Nothing is ever written to a save.</summary>
public sealed class CoSaveReport
{
    public string File { get; set; } = "";
    public long Size { get; set; }
    public string Written { get; set; } = "";
    public uint FormatVersion { get; set; }
    public string SkseVersion { get; set; } = "";
    public string RuntimeVersion { get; set; } = "";
    public List<CoSavePlugin> Plugins { get; set; } = [];
    /// <summary>The plugin list at save time (SKSE's PLGN record), in its order.</summary>
    public List<string> SavedPlugins { get; set; } = [];
    /// <summary>Against the profile now: plugins the save had that are not active now (their records and co-save data
    /// are orphaned in that save), and active plugins the save did not have.</summary>
    public List<string> NotActiveNow { get; set; } = [];
    public List<string> NewSinceSave { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

public static class CoSave
{
    /// <summary>What SKSE's own records hold (its InternalSerialization.cpp); a plugin's own records have no public meaning.</summary>
    public static readonly IReadOnlyDictionary<string, string> SkseRecords = new Dictionary<string, string>
    {
        ["PLGN"] = "plugin list at save time",
        ["MODS"] = "plugin list (old format)",
        ["LMOD"] = "light plugin list (old format)",
        ["LIMD"] = "light plugin list (old format)",
        ["MENR"] = "scripts' menu open / close registrations",
        ["KEYR"] = "scripts' key registrations",
        ["CTLR"] = "scripts' control registrations",
        ["MCBR"] = "scripts' mod event registrations",
        ["CHRR"] = "scripts' crosshair registrations",
        ["CAMR"] = "scripts' camera registrations",
        ["AACT"] = "scripts' actor action registrations",
        ["NINU"] = "scripts' NiNode update registrations",
        ["OBMG"] = "SKSE's persistent object storage",
        ["DFMG"] = "SKSE's delayed function calls",
    };

    /// <summary>A packed version (MAKE_EXE_VERSION_EX: major 8 bits, minor 8, build 12, sub 4) as "1.6.1170".</summary>
    public static string Version(uint v) =>
        $"{v >> 24}.{(v >> 16) & 0xFF}.{(v >> 4) & 0xFFF}" + ((v & 0xF) != 0 ? $" (type {v & 0xF})" : "");

    /// <summary>A four-character code as the C++ source names it ('PLGN' is stored as the bytes "NGLP"); a value that is
    /// no text as hex.</summary>
    /// <summary>An id as the DLL's code holds it: the 32-bit number, little-endian ("ABCD" or "0x424510A2").</summary>
    public static byte[] UidBytes(string uid)
    {
        var b = new byte[4];
        var v = uid.StartsWith("0x", StringComparison.Ordinal) ? Convert.ToUInt32(uid[2..], 16) : BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(uid));
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }

    /// <summary>Who keeps a block: SKSE, the DLL(s) whose bytes hold its id, or "unknown owner" (R19).</summary>
    public static string Owner(CoSavePlugin p) =>
        p.Uid == "SKSE" ? "SKSE" : p.Named.Count > 0 ? string.Join(", ", p.Named) : "unknown owner";

    public static string Code(uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        foreach (var c in b) if (c is < 0x20 or > 0x7E) return $"0x{v:X8}";
        return Encoding.ASCII.GetString(b);
    }

    /// <summary>Reads a co-save. Throws InvalidDataException when it is no SKSE co-save; a block that does not add up is
    /// reported (Problem) and the walk stops there.</summary>
    public static CoSaveReport Read(string path)
    {
        var data = Util.LiveFile.ReadAllBytes(path);
        var r = new CoSaveReport { File = path, Size = data.Length, Written = System.IO.File.GetLastWriteTime(path).ToString("s") };
        if (data.Length < 20 || Encoding.ASCII.GetString(data, 0, 4) != "SKSE")
            throw new InvalidDataException($"{Path.GetFileName(path)} is no SKSE co-save (it does not start with \"SKSE\")");
        uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o, 4));
        r.FormatVersion = U(4);
        r.SkseVersion = Version(U(8));
        r.RuntimeVersion = Version(U(12));
        var declared = U(16);
        var off = 20;
        while (off + 12 <= data.Length)
        {
            uint uid = U(off), count = U(off + 4), length = U(off + 8);
            var name = uid == 0 ? "SKSE" : Code(uid);
            var start = off + 12;
            if ((long)start + length > data.Length)
            {
                r.Plugins.Add(new CoSavePlugin(name, length, [], [], $"its length ({length:N0} bytes) runs past the end of the file"));
                r.Notes.Add($"the file is cut short or damaged at byte {off:N0}: the walk stopped there");
                off = data.Length;
                break;
            }
            var records = new List<CoSaveRecord>();
            string? problem = null;
            var at = start;
            for (var i = 0; i < count; i++)
            {
                if (at + 12 > start + length) { problem = $"record {i + 1} of {count} runs past the plugin's block"; break; }
                var rec = new CoSaveRecord(Code(U(at)), U(at + 4), U(at + 8));
                if ((long)at + 12 + rec.Length > start + length) { problem = $"record {rec.Type} runs past the plugin's block"; break; }
                if (uid == 0 && rec.Type == "PLGN") r.SavedPlugins = PluginList(data.AsSpan(at + 12, (int)rec.Length));
                records.Add(rec);
                at += 12 + (int)rec.Length;
            }
            if (problem == null && at != start + length) problem = $"its records cover {at - start:N0} of {length:N0} bytes";
            var byType = records.GroupBy(x => x.Type).Select(g => (g.Key, g.Count(), g.Sum(x => (long)x.Length)))
                .OrderByDescending(x => x.Item3).ToList();
            r.Plugins.Add(new CoSavePlugin(name, length, byType, [], problem));
            off = start + (int)length;
        }
        if (off != data.Length) r.Notes.Add($"{data.Length - off:N0} bytes after the last plugin's block");
        if (declared != r.Plugins.Count) r.Notes.Add($"the header counts {declared} plugin blocks, the file holds {r.Plugins.Count}");
        return r;
    }

    private static List<string> PluginList(ReadOnlySpan<byte> d)
    {
        var list = new List<string>();
        if (d.Length < 2) return list;
        var n = BinaryPrimitives.ReadUInt16LittleEndian(d);
        var at = 2;
        for (var i = 0; i < n && at < d.Length; i++)
        {
            var index = d[at++];
            if (index == 0xFE) at += 2;
            if (at + 2 > d.Length) break;
            var len = BinaryPrimitives.ReadUInt16LittleEndian(d[at..]);
            at += 2;
            if (at + len > d.Length) break;
            list.Add(Encoding.UTF8.GetString(d.Slice(at, len)));
            at += len;
        }
        return list;
    }

    public static string Summary(CoSaveReport r) =>
        $"{Path.GetFileName(r.File)} ({r.Written}, {r.Size:N0} bytes): saved with SKSE {r.SkseVersion} on game {r.RuntimeVersion}; " +
        $"{r.Plugins.Count} SKSE plugin(s) keep data in it; {r.SavedPlugins.Count} plugins then - {r.NotActiveNow.Count} not active now, " +
        $"{r.NewSinceSave.Count} new since" + (r.Plugins.Any(p => p.Problem != null) ? "; the file does not add up (see the report)" : "") +
        // R19: the largest block named by its owner, or "unknown owner"
        (r.Plugins.Where(p => p.Uid != "SKSE").MaxBy(p => p.Length) is { } big ? $"; largest: {big.Uid} {big.Length:N0} bytes ({Owner(big)})" : "");

    public static string Render(CoSaveReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# SKSE co-save - {Path.GetFileName(r.File)}").AppendLine();
        sb.AppendLine("Read-only. What SKSE plugins keep in this save, and the plugin list it was saved with against the profile now.").AppendLine();
        sb.AppendLine($"- written {r.Written}, {r.Size:N0} bytes, format {r.FormatVersion}");
        sb.AppendLine($"- SKSE {r.SkseVersion}, game {r.RuntimeVersion}");
        foreach (var n in r.Notes) sb.AppendLine($"- NOTE: {n}");
        sb.AppendLine().AppendLine($"## SKSE plugins with data ({r.Plugins.Count})");
        sb.AppendLine("An id is what the plugin registered with SKSE; \"owner\" names the loaded DLLs whose bytes hold it (a lead), " +
                      "\"unknown owner\" when none or more than three do.");
        sb.AppendLine().AppendLine("| id | bytes | records | owner | problem |").AppendLine("|---|---:|---|---|---|");
        foreach (var p in r.Plugins.OrderByDescending(p => p.Length))
        {
            var recs = string.Join(", ", p.Records.Select(x => $"{x.Type} x{x.Count} ({x.Bytes:N0})" +
                                                               (p.Uid == "SKSE" && SkseRecords.TryGetValue(x.Type, out var m) ? $" {m}" : "")));
            sb.AppendLine($"| {p.Uid} | {p.Length:N0} | {recs} | {Owner(p)} | {p.Problem} |");
        }
        sb.AppendLine().AppendLine($"## Plugins in the save, not active now ({r.NotActiveNow.Count})");
        sb.AppendLine("The save holds data of these plugins; loaded without them, that data is orphaned. Mods on the ignore list are left out.");
        foreach (var p in r.NotActiveNow) sb.AppendLine($"- {p}");
        sb.AppendLine().AppendLine($"## Active now, not in the save ({r.NewSinceSave.Count})");
        foreach (var p in r.NewSinceSave) sb.AppendLine($"- {p}");
        return sb.ToString();
    }

    /// <summary>The saves folder of a profile: its own (MO2 LocalSaves=true) or the game's in My Games, under the
    /// sLocalSavePath its main INI sets (the profile's own INI with MO2 LocalSettings=true, else My Games').</summary>
    public static string SavesFolder(Mo2.Profile profile, string? myGames = null) => SavesPlace(profile, myGames).Folder;

    /// <summary>SavesFolder with the reason, for concord logs where.</summary>
    public static (string Folder, string Why) SavesPlace(Mo2.Profile profile, string? myGames = null)
    {
        var settings = Path.Combine(profile.Path, "settings.ini");
        var ini = System.IO.File.Exists(settings) ? Mo2.IniFile.Load(settings) : null;
        if (ini?.Get("General", "LocalSaves") is "true") return (Path.Combine(profile.Path, "saves"), "the profile's own saves (MO2: this profile uses local saves)");
        var games = myGames ?? GameLogs.DefaultMyGames(profile.Instance);
        var localInis = ini?.Get("General", "LocalSettings") is "true";
        var skyrimIni = Path.Combine(localInis ? profile.Path : games, profile.Instance.MainIni);
        string? sub = null;
        try { if (System.IO.File.Exists(skyrimIni)) sub = Mo2.IniFile.Load(skyrimIni).Get("General", "sLocalSavePath")?.Trim().Trim('\\', '/'); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return sub is { Length: > 0 } && !Path.IsPathRooted(sub) && !sub.Contains("..")
            ? (Path.Combine(games, sub), $"sLocalSavePath={sub} in {(localInis ? "the profile's own " : "")}{profile.Instance.MainIni}")
            : (Path.Combine(games, "Saves"), "the game's saves folder in My Games");
    }

    /// <summary>The co-save to read: a path, a save's name in the folder (with or without .ess / .skse), or the newest
    /// co-save there.</summary>
    public static string? Find(string folder, string? which)
    {
        if (which != null)
        {
            var path = System.IO.File.Exists(which) ? Path.ChangeExtension(which, ".skse")
                : Path.Combine(folder, (which.EndsWith(".ess", StringComparison.OrdinalIgnoreCase) || which.EndsWith(".skse", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(which) : which) + ".skse");
            return System.IO.File.Exists(path) ? path : null;
        }
        return Directory.Exists(folder)
            ? new DirectoryInfo(folder).GetFiles("*.skse").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName
            : null;
    }

    /// <summary>Compares the save with the profile now: its plugin list against the active plugins, its SKSE and runtime
    /// versions against the installed ones, and names the DLLs whose bytes hold each plugin id (dlls: file name and full
    /// path of the loaded SKSE plugins).</summary>
    public static void Compare(CoSaveReport r, IReadOnlyList<string> activeNow, string? runtime, string? skse,
        IReadOnlyList<(string Name, string Path)> dlls)
    {
        if (r.SavedPlugins.Count > 0)
        {
            var now = new HashSet<string>(activeNow, StringComparer.OrdinalIgnoreCase);
            var then = new HashSet<string>(r.SavedPlugins, StringComparer.OrdinalIgnoreCase);
            r.NotActiveNow = r.SavedPlugins.Where(p => !now.Contains(p)).ToList();
            r.NewSinceSave = activeNow.Where(p => !then.Contains(p)).ToList();
        }
        else r.Notes.Add("no plugin list in the co-save (SKSE's PLGN record): nothing to compare with the profile");
        if (runtime != null && !runtime.StartsWith(r.RuntimeVersion.Split(' ')[0], StringComparison.Ordinal))
            r.Notes.Add($"saved on game version {r.RuntimeVersion}; the game is {runtime} now");
        if (skse != null && r.SkseVersion.Split(' ')[0] != skse)
            r.Notes.Add($"saved with SKSE {r.SkseVersion}; SKSE {skse} is installed now");
        // a plugin id is a 32-bit number in the DLL's code (SetUniqueID('ABCD')): its bytes, little-endian
        // R19: an id that is no four letters ("0x424510A2") is looked for too, as the same 32-bit number
        var wanted = r.Plugins.Where(p => p.Uid != "SKSE").Select(p => p.Uid).Distinct().ToList();
        if (wanted.Count == 0 || dlls.Count == 0) return;
        var hits = wanted.ToDictionary(w => w, _ => new List<string>());
        var patterns = wanted.ToDictionary(w => w, UidBytes);
        using var meter = Util.RunLog.Counting(null, "reading the SKSE plugins for the co-save's ids", dlls.Count, "DLLs");
        foreach (var (name, file) in dlls)
        {
            using var counted = meter.One();
            byte[] bytes;
            try { bytes = Util.LiveFile.ReadAllBytes(file); }
            catch (IOException) { continue; }
            foreach (var w in wanted)
                if (bytes.AsSpan().IndexOf(patterns[w]) >= 0) hits[w].Add(name);
        }
        for (var i = 0; i < r.Plugins.Count; i++)
            if (hits.TryGetValue(r.Plugins[i].Uid, out var named))
                r.Plugins[i] = r.Plugins[i] with { Named = named.Count <= 3 ? named : [] };
    }
}
