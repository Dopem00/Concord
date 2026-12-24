using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One Crash Logger log reduced to what identifies the crash.</summary>
public sealed class CrashLog
{
    public string File { get; set; } = "";
    public DateTime? Time { get; set; }
    public string? Game { get; set; }
    /// <summary>The crash logger and its version from the header ("CrashLoggerSSE v1-29-3-0", "Trainwreck v1.3.0").</summary>
    public string? Logger { get; set; }
    public string Exception { get; set; } = "";
    /// <summary>Where it crashed: module+offset (SkyrimSE.exe+148EF80).</summary>
    public string Location { get; set; } = "";
    /// <summary>For a crash in the game itself: the Address Library id of the function (104253), when the log gives it.</summary>
    public string? AddressId { get; set; }
    public string? Instruction { get; set; }
    public TimeSpan? Uptime { get; set; }
    /// <summary>Modules on the probable call stack, top first, each once.</summary>
    public List<string> Stack { get; set; } = [];
    /// <summary>Objects Crash Logger found near the crash: "Type \"name\" [formid] (plugin)".</summary>
    public List<string> Objects { get; set; } = [];
    public List<string> Plugins { get; set; } = [];
    public List<string> ObjectTypes { get; set; } = [];
    /// <summary>The SKSE plugins the session had loaded (its "SKSE PLUGINS:" list): which load order crashed.</summary>
    public List<string> SksePlugins { get; set; } = [];
    /// <summary>Lean Crash Helper NG's explanation from its crash-&lt;time&gt;.html beside the log, one line; null = none.</summary>
    public string? Explained { get; set; }
}

/// <summary>Crashes with the same signature (exception + where it crashed).</summary>
public sealed class CrashGroup
{
    public string Signature { get; set; } = "";
    public string Exception { get; set; } = "";
    public string Location { get; set; } = "";
    public string? AddressId { get; set; }
    public string? Instruction { get; set; }
    public string Where { get; set; } = "";
    public List<string> Files { get; set; } = [];
    public DateTime? First { get; set; }
    public DateTime? Last { get; set; }
    public TimeSpan? ShortestUptime { get; set; }
    public TimeSpan? LongestUptime { get; set; }
    /// <summary>DLLs on the probable stacks (not the game, Windows or drivers) -> the mod that ships each, and in how many of the crashes.</summary>
    public List<string> Dlls { get; set; } = [];
    /// <summary>Plugins named by the objects near the crash, with how many of the crashes name each.</summary>
    public List<string> Plugins { get; set; } = [];
    public List<string> ObjectTypes { get; set; } = [];
    /// <summary>The group's number in this report (for 'concord crashes verdict N').</summary>
    public int Number { get; set; }
    /// <summary>The mod the crash is put on: a verdict's, else the mod whose own DLL it crashed in (not a host that only
    /// surfaces others' faults: Engine Fixes' memory manager, tbbmalloc, Crash Logger, SKSE, MO2's file system).</summary>
    public string? Mod { get; set; }
    /// <summary>harmless | understood | fixed | open - a stored verdict (decisions\crash-verdicts.json); null = none.</summary>
    public string? Verdict { get; set; }
    public string? VerdictNote { get; set; }
    /// <summary>Fixed, but crashed again after the verdict.</summary>
    public bool Reopened { get; set; }
    /// <summary>Weighs on Mod's stability score: put on a mod, not harmless or fixed (unless reopened), and at least one
    /// of its crashes from a session of this workspace's profile (or of an unknown one).</summary>
    public bool Counts { get; set; }
    /// <summary>The MO2 profiles whose game sessions crashed this way, with counts ("My Profile 3"); "?" = MO2's logs
    /// do not say.</summary>
    public List<string> Profiles { get; set; } = [];
    /// <summary>Every crash of the group came from a session of another profile: it describes that load order.</summary>
    public bool OtherProfileOnly { get; set; }
    /// <summary>It crashed in a mod's DLL that ships no .pdb beside it (SkyrimNet since beta28 rc3): the log has
    /// module+offset only, and the offset moves with every build of that DLL.</summary>
    public bool NoSymbols { get; set; }
    /// <summary>The crash family rules\session.json names for it (code and label), or null.</summary>
    public string? Family { get; set; }
    public string? FamilyLabel { get; set; }
    /// <summary>Lean Crash Helper NG's explanation of the group's crashes ("crash-X.html: ..."), newest first, up to three.</summary>
    public List<string> Explained { get; set; } = [];
    /// <summary>The published fixes made for this signature (rules\knownfixes.json; M4): the same ones crashes.md names
    /// under "Known fixes first".</summary>
    public List<KnownFixRef> KnownFixes { get; set; } = [];
    /// <summary>The game and crash logger of the newest crash of the group (its log's header), for Copy for help.</summary>
    public string? Game { get; set; }
    public string? Logger { get; set; }
    /// <summary>The game sessions Concord kept logs of (LogCopies) and how many of them had this crash; 0 kept = none yet.</summary>
    public int SessionsWith { get; set; }
    public int SessionsKept { get; set; }
    /// <summary>Copy for help (0.2.1): the ready text for a Reddit / Discord post about this crash (HelpText.ForCrash).</summary>
    public string? Share { get; set; }
}

/// <summary>A verdict on a crash signature, written once by the user or Claude after looking at it. Matched by the
/// signature, or by the Address Library id and exception (offsets move between game versions, ids do not).
/// Verdict: harmless (never counts) | understood (Mod is at fault; counts) | fixed (stops counting; a crash after At
/// reopens it) | open.</summary>
public sealed class CrashVerdict
{
    public string Signature { get; set; } = "";
    public string? AddressId { get; set; }
    public string Exception { get; set; } = "";
    public string Verdict { get; set; } = "open";
    public string? Mod { get; set; }
    public string Note { get; set; } = "";
    public string At { get; set; } = "";
}

public sealed class CrashVerdictFile
{
    public List<CrashVerdict> Verdicts { get; set; } = [];
}

public sealed class CrashReport
{
    public string Folder { get; set; } = "";
    public int Logs { get; set; }
    public int Parsed { get; set; }
    public List<string> Unparsed { get; set; } = [];
    /// <summary>Lean Crash Helper NG's explanation of an unparsed log (a null call names no module: "at 0x0"), "crash-X.html: ...".</summary>
    public List<string> UnparsedExplained { get; set; } = [];
    public List<CrashGroup> Groups { get; set; } = [];
    /// <summary>Log copies (0.2.1): where Concord keeps the game sessions' logs, how many sessions and how big.</summary>
    public string? KeptFolder { get; set; }
    public int KeptSessions { get; set; }
    public long KeptBytes { get; set; }
}

/// <summary>Crash Logger SSE logs (crash-&lt;time&gt;.log in the SKSE log folder) and Trainwreck logs (&lt;time&gt;.log in its
/// Crashlogs subfolder) reduced to signatures (stage S11): every log is
/// counted once, in one group or as unparsed - the groups always add up to the logs read. A signature is the exception
/// plus the code it crashed in; recurring signatures are the ones worth a look. Plugins and DLLs are evidence near the
/// crash, not a verdict: the player record, for one, sits on nearly every stack.</summary>
public static class CrashLogs
{
    private static readonly Regex Exception = new(@"^Unhandled exception ""(?<exc>[^""]+)"" at 0x[0-9A-F]+ (?<mod>\S+?)\+(?<off>[0-9A-F]+)(?:\s+(?<ins>.+))?$", RegexOptions.Compiled);
    /// <summary>An exception at an address in no module (a bad code pointer was called): located at the first stack frame
    /// that names a module.</summary>
    private static readonly Regex NoModule = new(@"^Unhandled exception ""(?<exc>[^""]+)"" at (?<addr>0x[0-9A-F]+)\s*$", RegexOptions.Compiled);
    /// <summary>Trainwreck's probable call stack: "[0 ] 0x7FF6... SkyrimSE.exe+026FDD3 [function]".</summary>
    private static readonly Regex TwFrame = new(@"^\s*\[\s*(?<n>\d+)\s*\]\s+0x[0-9A-F]+\s+(?<mod>\S+?)\+(?<off>[0-9A-F]+)\b", RegexOptions.Compiled);
    /// <summary>The time in a crash log's file name: crash-2026-12-18-02-00-15.log (Crash Logger) or 2024-06-19-00-32-32.log
    /// (Trainwreck).</summary>
    private static readonly Regex FileTime = new(@"^(?:crash-)?(?<t>\d{4}-\d\d-\d\d-\d\d-\d\d-\d\d)\.log$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    /// <summary>Trainwreck writes its logs into this subfolder of the SKSE log folder.</summary>
    public const string TrainwreckFolder = "Crashlogs";
    /// <summary>A Crash Logger frame: module+offset, then anywhere on the line the Address Library id "-> 13663+0x1F", right
    /// after the offset or after the instruction / "| Symbol" Crash Logger writes between them.</summary>
    private static readonly Regex Frame = new(@"^\s*\[\s*\d+\]\[(?<k>[PS])\]\s+0x[0-9A-F]+\s+(?<mod>\S+?)\+(?<off>[0-9A-F]+)(?:.*?\s->\s*(?<id>\d+)\+0x[0-9A-F]+\b)?", RegexOptions.Compiled);
    private static readonly Regex Obj = new(@"^\s*\S+:\s+\((?<type>[^)]*?)\*?(?:\s+0x[0-9A-F]+)?\)(?<rest>.*)$", RegexOptions.Compiled);
    private static readonly Regex Plugin = new(@"\(""(?<p>[^""]+\.(?:esp|esm|esl))""\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Uptime = new(@"Process Uptime: (?<t>\d+:\d\d:\d\d)", RegexOptions.Compiled);

    /// <summary>Windows, DirectX, audio and driver modules: on many stacks, never a mod's fault by themselves.</summary>
    internal static readonly HashSet<string> SystemModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "ntdll.dll", "KERNELBASE.dll", "KERNEL32.DLL", "ucrtbase.dll", "MSVCP140.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll",
        "USER32.dll", "win32u.dll", "GDI32.dll", "gdi32full.dll", "combase.dll", "ole32.dll", "RPCRT4.dll", "d3d11.dll",
        "dxgi.dll", "d3dcompiler_47.dll", "XAudio2_7.dll", "X3DAudio1_7.dll", "xinput1_3.dll", "steam_api64.dll",
        "nvwgf2umx.dll", "nvldumdx.dll", "amdxx64.dll", "atidxx64.dll", "igd10iumd64.dll", "igc64.dll",
    };

    public static readonly string[] Verdicts = ["harmless", "understood", "fixed", "open"];

    /// <summary>DLLs that crash for other mods' faults: Engine Fixes' memory manager and tbbmalloc (corrupted memory
    /// surfaces in the allocator), Crash Logger itself.</summary>
    internal static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase) { "EngineFixes.dll", "tbbmalloc.dll", "CrashLogger.dll" };

    public static string VerdictFile(Work.Workspace ws) => Path.Combine(ws.DecisionsDir, "crash-verdicts.json");

    public static List<CrashLog> Read(string folder, DateTime? since = null)
    {
        var logs = new List<CrashLog>();
        var files = Files(folder);
        using var meter = Util.RunLog.Counting(null, "reading the crash logs", files.Count, "logs");
        foreach (var file in files)
        {
            using var counted = meter.One();
            if (since != null && System.IO.File.GetLastWriteTime(file) < since) continue;
            var log = Parse(file);
            log.File = Path.GetRelativePath(folder, file).Replace('\\', '/');
            logs.Add(log);
        }
        return logs;
    }

    /// <summary>The crash logs of an SKSE log folder: Crash Logger's crash-&lt;time&gt;.log in it and Trainwreck's
    /// &lt;time&gt;.log in its Crashlogs subfolder (a folder holding Trainwreck's logs itself is read too), oldest first by
    /// the time in the name.</summary>
    public static List<string> Files(string folder)
    {
        var files = new List<string>();
        if (!Directory.Exists(folder)) return files;
        foreach (var dir in new[] { folder, Path.Combine(folder, TrainwreckFolder) }.Where(Directory.Exists))
            files.AddRange(Directory.GetFiles(dir, "*.log").Where(f => Path.GetFileName(f) is var n &&
                (n.StartsWith("crash-", StringComparison.OrdinalIgnoreCase) || FileTime.IsMatch(n))));
        return files.OrderBy(f => NameTime(f) ?? DateTime.MaxValue).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The time a crash log's file name gives (Crash Logger and Trainwreck both name the file by it), or null.</summary>
    public static DateTime? NameTime(string file) =>
        FileTime.Match(Path.GetFileName(file)) is { Success: true } m &&
        DateTime.TryParseExact(m.Groups["t"].Value, "yyyy-MM-dd-HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    public static CrashLog Parse(string file)
    {
        var log = new CrashLog { File = Path.GetFileName(file) };
        string section = "";
        var objects = new List<string>();
        string? noModule = null;      // the address of an exception in no module, until a frame names one
        var topFrame = false;         // Trainwreck: the line after frame 0 is its instruction
        foreach (var raw in ReadShared(file))
        {
            var line = raw.TrimEnd();
            // before the generic header rule: an all-capitals "CALL STACK:" would otherwise become its own section
            if (line.StartsWith("CALL STACK", StringComparison.Ordinal)) { section = "CALL STACK"; continue; }
            if (line.Length > 0 && !char.IsWhiteSpace(raw[0]) && line.EndsWith(':') && !line.Any(char.IsLower)) { section = line; continue; }
            if (line.StartsWith("CRASH TIME:", StringComparison.Ordinal) &&
                DateTime.TryParseExact(line[11..].Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                log.Time = t;
            // Crash Logger: "Skyrim SSE v1.7.104"; Trainwreck: "SkyrimSE v1.6.1170" (VR: "SkyrimVR v...")
            else if (log.Game == null && (line.StartsWith("Skyrim ", StringComparison.Ordinal) || line.StartsWith("SkyrimSE v", StringComparison.Ordinal) ||
                                          line.StartsWith("SkyrimVR v", StringComparison.Ordinal))) log.Game = line;
            else if (log.Logger == null && HelpText.LoggerOf(line) is { } logger) log.Logger = logger;
            else if (Exception.Match(line) is { Success: true } e)
            {
                log.Exception = e.Groups["exc"].Value;
                log.Location = $"{e.Groups["mod"].Value}+{e.Groups["off"].Value}";
                log.Instruction = e.Groups["ins"].Success ? e.Groups["ins"].Value.Split('|')[0].Trim() : null;
            }
            else if (log.Location.Length == 0 && NoModule.Match(line) is { Success: true } nm)
                (log.Exception, noModule) = (nm.Groups["exc"].Value, nm.Groups["addr"].Value);
            else if (Uptime.Match(line) is { Success: true } u && TimeSpan.TryParse(u.Groups["t"].Value, CultureInfo.InvariantCulture, out var up))
                log.Uptime = up;
            else if (section is "SKSE PLUGINS:" or "SCRIPT EXTENDER PLUGINS:" && line.Trim() is var sp && sp.IndexOf(".dll", StringComparison.OrdinalIgnoreCase) is > 0 and var at)
                log.SksePlugins.Add(sp[..(at + 4)]);
            else if (section == "CALL STACK" && Frame.Match(line) is { Success: true } f && f.Groups["k"].Value == "P")
            {
                var mod = f.Groups["mod"].Value;
                Located(mod, f.Groups["off"].Value);
                if (log.AddressId == null && $"{mod}+{f.Groups["off"].Value}" == log.Location && f.Groups["id"].Success) log.AddressId = f.Groups["id"].Value;
                if (!log.Stack.Contains(mod, StringComparer.OrdinalIgnoreCase)) log.Stack.Add(mod);
            }
            else if (section == "PROBABLE CALL STACK:" && TwFrame.Match(line) is { Success: true } tf)
            {
                var mod = tf.Groups["mod"].Value;
                Located(mod, tf.Groups["off"].Value);
                topFrame = tf.Groups["n"].Value == "0" && $"{mod}+{tf.Groups["off"].Value}" == log.Location && log.Instruction == null;
                if (!log.Stack.Contains(mod, StringComparer.OrdinalIgnoreCase)) log.Stack.Add(mod);
                continue;
            }
            else if (topFrame && section == "PROBABLE CALL STACK:" && line.Trim() is { Length: > 0 } ins && !ins.StartsWith('['))
                log.Instruction = ins;
            else if (section == "POSSIBLE RELEVANT OBJECTS:" && Obj.Match(line) is { Success: true } o)
            {
                var type = o.Groups["type"].Value.Replace("FormID", "").Trim();
                type = (type.Contains("->") ? type[(type.IndexOf("->") + 2)..] : type).Trim().TrimEnd('*');
                if (!log.ObjectTypes.Contains(type)) log.ObjectTypes.Add(type);
                // the player record sits near nearly every crash: the plugin that last edited it is no lead
                if (type != "PlayerCharacter" && Plugin.Match(o.Groups["rest"].Value) is { Success: true } p)
                {
                    objects.Add($"{type} {o.Groups["rest"].Value.Trim()}");
                    if (!log.Plugins.Contains(p.Groups["p"].Value, StringComparer.OrdinalIgnoreCase)) log.Plugins.Add(p.Groups["p"].Value);
                }
            }
        }
        log.Objects = objects.Distinct().ToList();
        // Trainwreck writes no CRASH TIME line: both name the file by the time
        log.Time ??= NameTime(file);
        // Lean Crash Helper NG writes its page beside the log, same name
        var html = Path.ChangeExtension(file, ".html");
        if (System.IO.File.Exists(html))
            try { log.Explained = LeanCrashHelper.Explain(html) is { } e ? LeanCrashHelper.Line(e) : null; }
            catch (IOException) { }
        return log;

        void Located(string mod, string off)
        {
            if (noModule == null || log.Location.Length > 0) return;
            log.Location = $"{mod}+{off}";
            log.Instruction = $"called {noModule}, an address in no module (a bad code pointer), from here";
        }
    }

    /// <summary>The lines of a log the game may still be writing.</summary>
    private static IEnumerable<string> ReadShared(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        while (sr.ReadLine() is { } l) yield return l;
    }

    /// <summary>Groups the logs by signature, names each DLL's mod (the virtual Data folder's winner of
    /// SKSE\Plugins\&lt;dll&gt;), the group seen last first.</summary>
    /// <param name="profileOf">the MO2 profile of the session a crash log came from (null = unknown); with
    /// <paramref name="profile"/> (the workspace's), a group whose crashes all came from another profile does not count.</param>
    public static CrashReport Triage(string folder, IReadOnlyList<CrashLog> logs, VirtualData? data, IReadOnlyList<CrashVerdict>? verdicts = null,
        Func<CrashLog, string?>? profileOf = null, string? profile = null)
    {
        var report = new CrashReport { Folder = folder, Logs = logs.Count };
        var parsed = logs.Where(l => l.Location.Length > 0).ToList();
        report.Parsed = parsed.Count;
        report.Unparsed = logs.Where(l => l.Location.Length == 0).Select(l => l.File).ToList();
        report.UnparsedExplained = logs.Where(l => l.Location.Length == 0 && l.Explained != null)
            .Select(l => $"{Path.ChangeExtension(l.File, ".html")}: {l.Explained}").ToList();
        string Owner(string dll) =>
            dll.Equals("SkyrimSE.exe", StringComparison.OrdinalIgnoreCase) ? "the game" :
            dll.StartsWith("usvfs", StringComparison.OrdinalIgnoreCase) ? "MO2's virtual file system" :
            dll.StartsWith("skse64", StringComparison.OrdinalIgnoreCase) ? "SKSE" :
            SystemModules.Contains(dll) ? "Windows / DirectX / driver" :
            data?.Winner($"skse/plugins/{dll}") is { } w ? $"mod '{w.Layer}'" : "a DLL this list does not have (not in its SKSE\\Plugins)";
        // the player record and the script VM sit near most crashes: shown, but not as a lead
        // newest first: a crash of two years ago on another game version must not stand above yesterday's
        foreach (var g in parsed.GroupBy(l => $"{l.Exception} at {l.Location}").OrderByDescending(g => g.Max(l => l.Time)).ThenByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var list = g.OrderBy(l => l.Time).ToList();
            var first = list[0];
            int Share(Func<CrashLog, IEnumerable<string>> pick, string item) => list.Count(l => pick(l).Contains(item, StringComparer.OrdinalIgnoreCase));
            var dlls = list.SelectMany(l => l.Stack).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(d => !d.Equals("SkyrimSE.exe", StringComparison.OrdinalIgnoreCase) && !SystemModules.Contains(d))
                .Select(d => (d, n: Share(l => l.Stack, d))).OrderByDescending(x => x.n).ThenBy(x => x.d, StringComparer.OrdinalIgnoreCase)
                .Select(x => $"{x.d} ({Owner(x.d)}) in {x.n} of {list.Count}").ToList();
            var plugins = list.SelectMany(l => l.Plugins).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(p => (p, n: Share(l => l.Plugins, p))).OrderByDescending(x => x.n).ThenBy(x => x.p, StringComparer.OrdinalIgnoreCase)
                .Select(x => $"{x.p}" + (data?.Winner(x.p) is { } w && w.Layer != VirtualData.GameLayer ? $" (mod '{w.Layer}')" : "") + $" in {x.n} of {list.Count}").ToList();
            var types = list.SelectMany(l => l.ObjectTypes).Distinct(StringComparer.Ordinal)
                .Select(t => (t, n: Share(l => l.ObjectTypes, t))).OrderByDescending(x => x.n).ThenBy(x => x.t, StringComparer.Ordinal)
                .Take(12).Select(x => $"{x.t} ({x.n})").ToList();
            var module = first.Location.Split('+')[0];
            var group = new CrashGroup
            {
                Signature = g.Key, Exception = first.Exception, Location = first.Location, AddressId = first.AddressId,
                Instruction = first.Instruction, Where = Owner(module),
                Files = list.Select(l => l.File).ToList(), First = first.Time, Last = list[^1].Time,
                ShortestUptime = list.Min(l => l.Uptime), LongestUptime = list.Max(l => l.Uptime),
                Dlls = dlls, Plugins = plugins, ObjectTypes = types, Number = report.Groups.Count + 1,
                Explained = list.Where(l => l.Explained != null).Reverse().Take(3).Select(l => $"{Path.ChangeExtension(l.File, ".html")}: {l.Explained}").ToList(),
                Game = list.LastOrDefault(l => l.Game != null)?.Game, Logger = list.LastOrDefault(l => l.Logger != null)?.Logger,
            };
            // code puts a crash on a mod only when it happened in that mod's own DLL
            var codeMod = !Hosts.Contains(module) && data?.Winner($"skse/plugins/{module}") is { } owner && owner.Layer != VirtualData.GameLayer
                ? owner.Layer : null;
            var v = verdicts?.LastOrDefault(x => x.Signature.Equals(group.Signature, StringComparison.OrdinalIgnoreCase) ||
                                                 group.AddressId != null && x.AddressId == group.AddressId && x.Exception == group.Exception);
            group.Mod = v?.Mod ?? codeMod;
            group.NoSymbols = codeMod != null && data?.Winner($"skse/plugins/{Path.ChangeExtension(module, ".pdb")}") == null;
            group.Verdict = v?.Verdict;
            group.VerdictNote = v?.Note;
            if (v?.Verdict == "fixed" && DateTime.TryParse(v.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fixedAt))
                group.Reopened = list.Any(l => l.Time > fixedAt);
            if (profileOf != null)
            {
                var of = list.Select(l => profileOf(l) ?? "?").ToList();
                group.Profiles = of.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count())
                    .Select(x => $"{x.Key} {x.Count()}").ToList();
                group.OtherProfileOnly = profile != null && of.All(x => x != "?" && !x.Equals(profile, StringComparison.OrdinalIgnoreCase));
            }
            // MO2's session logs sit in the instance that started the game: a crash of ANOTHER instance's list shows
            // only in the crash log's own SKSE plugin list
            if (data != null && list.All(l => Verifier.ForeignSession(l.SksePlugins, data) != null))
            {
                group.OtherProfileOnly = true;
                group.Profiles = ["another list (its SKSE plugins are mostly not in this one)"];
            }
            group.Counts = group.Mod != null && !group.OtherProfileOnly &&
                           v?.Verdict switch { "harmless" => false, "fixed" => group.Reopened, _ => true };
            report.Groups.Add(group);
        }
        return report;
    }

    /// <summary>Each group's crash family (rules\session.json): the first family whose pattern matches its location,
    /// address id or the DLLs on its stacks.</summary>
    public static void Families(CrashReport r, IReadOnlyList<SessionRules.Family> families)
    {
        foreach (var g in r.Groups)
            if (families.FirstOrDefault(f => Regex.IsMatch($"{g.Location} {g.AddressId} {string.Join(" ", g.Dlls)}", f.Pattern)) is { } fam)
                (g.Family, g.FamilyLabel) = (fam.Code, fam.Label);
    }

    public static string Render(CrashReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Crash triage (Crash Logger, Trainwreck)").AppendLine();
        sb.AppendLine($"{r.Logs} logs in {r.Folder}: {r.Parsed} read into {r.Groups.Count} signature(s), {r.Unparsed.Count} unreadable" +
                      $"{(r.Unparsed.Count > 0 ? " (" + string.Join(", ", r.Unparsed) + ")" : "")}. " +
                      $"The groups add up to {r.Groups.Sum(g => g.Files.Count)} of {r.Parsed}.").AppendLine();
        foreach (var e in r.UnparsedExplained) sb.AppendLine($"- unreadable here, explained by Lean Crash Helper NG ({e})");
        if (r.UnparsedExplained.Count > 0) sb.AppendLine();
        sb.AppendLine("A signature is the exception plus the code it crashed in. The DLLs and plugins listed are what sat near the crash - " +
                      "leads, not verdicts. The player record is near nearly every crash, so the plugin that last edited it is not " +
                      "listed. A signature that repeats is the one to look at. Code puts a crash on a mod only when it happened in " +
                      "that mod's own DLL (not Engine Fixes' memory manager, tbbmalloc or Crash Logger, where other mods' faults " +
                      "surface); a verdict (`concord crashes verdict N harmless|understood|fixed|open [--mod MOD] [--note TEXT]`) " +
                      "settles the rest.").AppendLine();
        foreach (var g in r.Groups)
        {
            sb.AppendLine($"## {g.Number}. {g.Files.Count}x {g.Location}{(g.AddressId != null ? $" (Address Library id {g.AddressId})" : "")} - in {g.Where}" +
                          $"{(g.Family != null ? $" - family {g.Family} ({g.FamilyLabel})" : "")}");
            sb.AppendLine($"- verdict: {(g.Verdict ?? "none")}{(g.Reopened ? " - REOPENED: it crashed again after" : "")}" +
                          $"{(g.VerdictNote is { Length: > 0 } vn ? $" ({vn})" : "")}; put on: {g.Mod ?? "no mod"}" +
                          $"{(g.Counts ? " - counts against its stability" : "")}");
            sb.AppendLine($"- {g.Exception}{(g.Instruction != null ? $", instruction `{g.Instruction}`" : "")}");
            if (g.NoSymbols)
                sb.AppendLine($"- no {Path.ChangeExtension(g.Location.Split('+')[0], ".pdb")} beside the DLL: the log names no function, only the offset; " +
                              "an update of that DLL moves every offset, so a verdict covers this build - send the log to its author as it is");
            if (g.Profiles.Any(p => !p.StartsWith("? ", StringComparison.Ordinal)))
                sb.AppendLine($"- MO2 profile of the sessions: {string.Join(", ", g.Profiles)}" +
                              (g.OtherProfileOnly ? " - all from another profile than this workspace's: it does not count here" : ""));
            sb.AppendLine($"- when: {g.First:yyyy-MM-dd HH:mm}{(g.Files.Count > 1 ? $" .. {g.Last:yyyy-MM-dd HH:mm}" : "")}; after {Up(g.ShortestUptime)}" +
                          $"{(g.Files.Count > 1 ? $" to {Up(g.LongestUptime)}" : "")} of play" +
                          (g.LongestUptime is { TotalSeconds: < 60 } ? " (during loading)" : ""));
            if (g.Dlls.Count > 0) sb.AppendLine($"- DLLs on the probable stack: {string.Join("; ", g.Dlls)}");
            if (g.Plugins.Count > 0) sb.AppendLine($"- plugins named near the crash: {string.Join("; ", g.Plugins)}");
            if (g.ObjectTypes.Count > 0) sb.AppendLine($"- object types near the crash: {string.Join(", ", g.ObjectTypes)}");
            foreach (var e in g.Explained) sb.AppendLine($"- Lean Crash Helper NG ({e})");
            sb.AppendLine($"- logs: {string.Join(", ", g.Files)}").AppendLine();
        }
        return sb.ToString();

        static string Up(TimeSpan? t) => t == null ? "?" : t.Value.TotalMinutes < 1 ? $"{t.Value.TotalSeconds:0} s" : $"{t.Value.TotalMinutes:0} min";
    }
}
