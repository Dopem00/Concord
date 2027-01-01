using System.Globalization;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One line Concord's own scripts wrote to the Papyrus log ("[Concord bridge &lt;id&gt;] Action: text" or
/// "[Concord Chronicle] text").</summary>
public sealed record ConcordLine(DateTime? Time, string Source, string Text);

/// <summary>A Papyrus error block (the error line and its stack) that names one of Concord's scripts.</summary>
public sealed record PapyrusError(DateTime? Time, string Message, List<string> Stack);

public sealed record SksePluginIssue(string Dll, string Line);

/// <summary>What the last game session's logs say about the setup (stage S11): the Papyrus log (streamed - it can be
/// hundreds of MB) for Concord's own lines and errors in its scripts, skse64.log for plugins that did not load, SkyrimNet.log
/// for problems that name Concord's content.</summary>
public sealed class GameLogs
{
    public string MyGames { get; set; } = "";
    public DateTime? PapyrusOpened { get; set; }
    public DateTime? PapyrusLast { get; set; }
    public List<ConcordLine> Concord { get; } = [];
    public List<PapyrusError> Errors { get; } = [];
    public int SkseChecked { get; set; }
    /// <summary>The DLL names SKSE checked in the last session (to tell whether that session ran this list).</summary>
    public List<string> SkseDlls { get; } = [];
    public int SkseLoaded { get; set; }
    public List<SksePluginIssue> SkseIssues { get; } = [];
    /// <summary>DLLs in SKSE\Plugins that SKSE checked but that are no plugins ("no version data": a library a plugin uses,
    /// like msdia140.dll); not counted in SkseChecked.</summary>
    public List<string> SkseHelpers { get; } = [];
    public List<string> SkyrimNetProblems { get; } = [];
    public List<string> Missing { get; } = [];

    private static readonly Regex Stamp = new(@"^\[(\d{2}/\d{2}/\d{4} - \d{2}:\d{2}:\d{2}[AP]M)\]\s?(.*)$");
    private static readonly Regex BridgeLine = new(@"^\[Concord bridge ([^\]]+)\] (.*)$");
    private static readonly Regex PathLine = new(@"^plugin ([^(]*\\.+?\.dll) (?:\(|does not appear)", RegexOptions.IgnoreCase);
    private static readonly Regex NoLoad = new(@"^couldn't load plugin (.+?\.dll) \(Error", RegexOptions.IgnoreCase);
    private static readonly Regex OurScript = new(@"\b(CB_\w+|CC_Chronicle\w*)\b", RegexOptions.IgnoreCase);

    /// <summary>The game's My Games folder: the parent of SKSE's log folder.</summary>
    public static string DefaultMyGames(Mo2.Instance? inst = null) => Path.GetDirectoryName(SkyrimNet.SnLog.DefaultFolder(inst).TrimEnd('\\', '/'))!;

    /// <param name="vr">The edition of the list asked about (Instance.IsVr): which SKSE log counts when both games write into one folder.</param>
    public static GameLogs Read(string? myGames = null, DateTime? since = null, bool? vr = null)
    {
        var g = new GameLogs { MyGames = myGames ?? DefaultMyGames() };
        ReadPapyrus(g, Path.Combine(g.MyGames, "Logs", "Script", "Papyrus.0.log"), since);
        ReadSkse(g, SkseLog(g.MyGames, vr) ?? Path.Combine(g.MyGames, "SKSE", vr == true ? "sksevr.log" : "skse64.log"));
        ReadSkyrimNet(g, Path.Combine(g.MyGames, "SKSE", "SkyrimNet.log"));
        return g;
    }

    /// <summary>SKSE's log in this folder, or null. Two games can write into one folder (concord tools set logs): then the log of
    /// the game asked about, and without one the newer.</summary>
    public static string? SkseLog(string myGames, bool? vr = null) =>
        new[] { "skse64.log", "sksevr.log" }.Select(f => Path.Combine(myGames, "SKSE", f)).Where(File.Exists)
            .OrderByDescending(f => vr == f.EndsWith("sksevr.log", StringComparison.Ordinal)).ThenByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    /// <summary>SKSE's log alone (the logging check: did a crash logger load), without the long Papyrus log; null = no log.</summary>
    public static GameLogs? ReadSkse(string myGames, bool? vr = null)
    {
        if (SkseLog(myGames, vr) is not { } file) return null;
        var g = new GameLogs { MyGames = myGames };
        ReadSkse(g, file);
        return g;
    }

    /// <summary>The first and last time stamp of Papyrus.0.log (the last game session), or null when there is none.</summary>
    public static (DateTime? First, DateTime? Last)? PapyrusSpan(string? myGames = null)
    {
        var file = Path.Combine(myGames ?? DefaultMyGames(), "Logs", "Script", "Papyrus.0.log");
        if (!File.Exists(file)) return null;
        DateTime? first = null, last = null;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        while (rd.ReadLine() is { } line)
            if (Stamp.Match(line) is { Success: true } m && ParseTime(m.Groups[1].Value) is { } t) { first ??= t; last = t; }
        return (first, last);
    }

    public static DateTime? ParseTime(string s) =>
        DateTime.TryParseExact(s, "MM/dd/yyyy - hh:mm:sstt", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    private static void ReadPapyrus(GameLogs g, string file, DateTime? since)
    {
        if (!File.Exists(file)) { g.Missing.Add(file); return; }
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        PapyrusError? open = null;
        bool ours = false;
        void Flush()
        {
            if (open != null && ours) g.Errors.Add(open);
            open = null; ours = false;
        }
        while (rd.ReadLine() is { } line)
        {
            var m = Stamp.Match(line);
            if (!m.Success)
            {
                // a stack line of the error above ("\t[...]")
                if (open != null && line.StartsWith('\t'))
                {
                    if (open.Stack.Count < 12) open.Stack.Add(line.Trim());
                    if (OurScript.IsMatch(line)) ours = true;
                }
                continue;
            }
            Flush();
            var time = ParseTime(m.Groups[1].Value);
            var text = m.Groups[2].Value;
            if (g.PapyrusOpened == null) g.PapyrusOpened = time;
            g.PapyrusLast = time ?? g.PapyrusLast;
            if (since != null && time < since) continue;
            if (text.StartsWith("[Concord ", StringComparison.Ordinal))
            {
                var b = BridgeLine.Match(text);
                if (b.Success) g.Concord.Add(new ConcordLine(time, "bridge " + b.Groups[1].Value, b.Groups[2].Value));
                else if (text.StartsWith("[Concord Chronicle] ")) g.Concord.Add(new ConcordLine(time, "chronicle", text[20..]));
                continue;
            }
            if (text.StartsWith("error", StringComparison.OrdinalIgnoreCase) || text.StartsWith("warning: Cannot", StringComparison.OrdinalIgnoreCase))
            {
                open = new PapyrusError(time, text, []);
                ours = OurScript.IsMatch(text);
            }
        }
        Flush();
    }

    private static void ReadSkse(GameLogs g, string file)
    {
        if (!File.Exists(file)) { g.Missing.Add(file); return; }
        // SKSE writes "checking plugin X.dll" for every DLL first, and each one's result later:
        // "plugin X.dll (<version data>) loaded correctly (handle N)" or the reason it was not loaded
        var checkedDlls = new List<string>();
        var results = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // the game keeps its logs open while it runs
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        while (rd.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.StartsWith("checking plugin ", StringComparison.OrdinalIgnoreCase))
            {
                checkedDlls.Add(Path.GetFileName(line[16..].Trim()));
                continue;
            }
            if (NoLoad.Match(line) is { Success: true } no) { results[Path.GetFileName(no.Groups[1].Value)] = line; continue; }
            if (!line.StartsWith("plugin ", StringComparison.OrdinalIgnoreCase)) continue;
            var dll = checkedDlls.FirstOrDefault(d => line.Length > 7 + d.Length && line.Substring(7, d.Length).Equals(d, StringComparison.OrdinalIgnoreCase) && line[7 + d.Length] == ' ');
            // SKSE for 1.5.97 and VR names the whole path
            if (dll == null && PathLine.Match(line) is { Success: true } m && Path.GetFileName(m.Groups[1].Value) is var name)
                dll = checkedDlls.FirstOrDefault(d => d.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (dll != null) results[dll] = line;
        }
        // "plugin X.dll (00000000 00000000) no version data 0": SKSE found no plugin exports - a helper library, not a plugin
        // (SKSE for 1.5.97 and VR: "does not appear to be an SKSE plugin")
        var helpers = checkedDlls.Where(d => results.TryGetValue(d, out var res) && (res.Contains("no version data", StringComparison.OrdinalIgnoreCase) ||
            res.Contains("does not appear to be an SKSE plugin", StringComparison.OrdinalIgnoreCase))).ToList();
        g.SkseHelpers.AddRange(helpers);
        g.SkseChecked = checkedDlls.Count - helpers.Count;
        g.SkseDlls.AddRange(checkedDlls);
        foreach (var d in checkedDlls.Except(helpers, StringComparer.OrdinalIgnoreCase))
        {
            if (results.TryGetValue(d, out var res) && res.Contains("loaded correctly", StringComparison.OrdinalIgnoreCase)) g.SkseLoaded++;
            else g.SkseIssues.Add(new SksePluginIssue(d, results.GetValueOrDefault(d) ?? "no result line (still loading, or SKSE stopped before it)"));
        }
    }

    private static void ReadSkyrimNet(GameLogs g, string file)
    {
        if (!File.Exists(file)) { g.Missing.Add(file); return; }
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        while (rd.ReadLine() is { } line)
        {
            if (line.IndexOf("concord", StringComparison.OrdinalIgnoreCase) < 0 && !OurScript.IsMatch(line)) continue;
            if (Regex.IsMatch(line, @"\b(error|fail|failed|not found|invalid|warn|warning)\b", RegexOptions.IgnoreCase) && g.SkyrimNetProblems.Count < 200)
                g.SkyrimNetProblems.Add(line.Length > 300 ? line[..300] : line);
        }
    }
}
