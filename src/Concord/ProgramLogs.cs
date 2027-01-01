using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord logs where: the folder every log reader uses (GameFolders), why, and what it lacks.</summary>
public static partial class Program
{
    /// <summary>concord logs where [--json] [--my-games DIR]: which folder each log reader uses and why (a run's own
    /// folder option, the folder set with concord tools set logs, the edition whose logs are newest, or the default),
    /// the editions' folders seen, and what is missing. With a workspace it adds the profile's saves folder.</summary>
    private static int RunLogs(List<string> a, Dictionary<string, string> o)
    {
        if (a is ["check"]) return RunLogsCheck(o);
        if (a is ["fix", var fix]) return RunLogsFix(fix, o);
        if (a is ["keep"]) return RunLogsKeep(o);
        if (a is not ["where"]) return Fail("usage: concord logs where | check | keep [--json] [--my-games DIR] | fix papyrus-off|papyrus-on");
        Instance? inst = null;
        (string Folder, string Why)? saves = null;
        string? savesNote = null;
        try
        {
            if ((o.GetValueOrDefault("workspace") ?? DefaultWorkspace()) is { } root && Directory.Exists(root))
            {
                var ws = Workspace.Open(root);
                inst = new Instance(ws.Config.Instance);
                saves = CoSave.SavesPlace(ws.OpenProfile(inst), o.GetValueOrDefault("my-games"));
            }
            else savesNote = "no workspace: the saves folder depends on the profile (concord init first, or --workspace)";
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            savesNote = "the workspace's profile could not be read: " + e.Message;
        }
        var place = GameFolders.Resolve(o.GetValueOrDefault("my-games"), inst);
        var g = place.MyGames;
        var skse = Path.Combine(g, "SKSE");
        var script = Path.Combine(g, "Logs", "Script");
        int crashCount = Directory.Exists(skse) ? CrashLogs.Files(skse).Count : 0;
        var skseLogName = inst?.IsVr == true || !File.Exists(Path.Combine(skse, "skse64.log")) && File.Exists(Path.Combine(skse, "sksevr.log"))
            ? "sksevr.log" : "skse64.log";
        var readers = new List<(string Id, string Label, string Path, bool Found, string Detail)>
        {
            ("crashes", "Crash logs (concord crashes)", skse, crashCount > 0, crashCount > 0 ? $"{crashCount} crash log(s)" : "no crash log"),
            ("skse", "SKSE's log (dlls, hooks)", Path.Combine(skse, skseLogName),
                File.Exists(Path.Combine(skse, "skse64.log")) || File.Exists(Path.Combine(skse, "sksevr.log")), "SKSE's log of the last start"),
            ("papyrus", "Papyrus log (papyrus, session, test)", Path.Combine(script, "Papyrus.0.log"), File.Exists(Path.Combine(script, "Papyrus.0.log")), "the last session's Papyrus log"),
            ("skyrimnet", "SkyrimNet's log (skyrimnet)", Path.Combine(skse, "SkyrimNet.log"), File.Exists(Path.Combine(skse, "SkyrimNet.log")), "only with SkyrimNet"),
            ("live", "Concord Companion (live)", Path.Combine(skse, "ConcordCompanion"), Directory.Exists(Path.Combine(skse, "ConcordCompanion")), "only with Concord Companion"),
        };
        var missing = GameFolders.Missing(g);
        if (o.ContainsKey("json"))
        {
            var j = new JsonObject
            {
                ["my_games"] = g, ["source"] = place.Source, ["why"] = place.Why, ["setting"] = GameFolders.Setting(),
                ["notes"] = new JsonArray(place.Notes.Select(n => (JsonNode)n!).ToArray()),
                ["readers"] = new JsonArray(readers.Select(r => (JsonNode)new JsonObject
                    { ["id"] = r.Id, ["label"] = r.Label, ["path"] = r.Path, ["found"] = r.Found, ["detail"] = r.Detail }).ToArray()),
                ["editions"] = new JsonArray(place.Seen.Select(c => (JsonNode)new JsonObject
                    { ["edition"] = c.Edition, ["folder"] = c.Folder, ["newest"] = c.Newest?.ToString("s"), ["file"] = c.NewestFile }).ToArray()),
                ["missing"] = new JsonArray(missing.Select(m => (JsonNode)m!).ToArray()),
                ["saves"] = saves is { } s ? new JsonObject { ["folder"] = s.Folder, ["why"] = s.Why, ["found"] = Directory.Exists(s.Folder) } : null,
                ["saves_note"] = savesNote,
            };
            Console.WriteLine(j.ToJsonString(Json.Options));
            return 0;
        }
        Console.WriteLine($"game logs folder: {g}");
        Console.WriteLine($"  why: {place.Why}");
        foreach (var n in place.Notes) Console.WriteLine($"  note: {n}");
        Console.WriteLine("readers:");
        foreach (var r in readers) Console.WriteLine($"  {(r.Found ? "found  " : "missing")}  {r.Label,-38} {r.Path}{(r.Found ? $"  ({r.Detail})" : "")}");
        if (saves is { } sv) Console.WriteLine($"  {(Directory.Exists(sv.Folder) ? "found  " : "missing")}  {"Saves (saves, cosave)",-38} {sv.Folder}  ({sv.Why})");
        else if (savesNote != null) Console.WriteLine($"  saves: {savesNote}");
        if (place.Seen.Count > 0)
        {
            Console.WriteLine("editions' folders seen:");
            foreach (var c in place.Seen)
                Console.WriteLine($"  {c.Edition,-30} {c.Folder}  {(c.Newest is { } t ? $"newest log {t:yyyy-MM-dd HH:mm} ({c.NewestFile})" : "no game log")}");
        }
        if (missing.Count > 0)
        {
            Console.WriteLine("missing:");
            foreach (var m in missing) Console.WriteLine("  " + m);
        }
        Console.WriteLine(place.Source == "setting"
            ? "concord tools forget logs goes back to the folder Concord finds itself; a run's --my-games / --dir / --skse-logs wins for that run"
            : "concord tools set logs <folder> sets it for every reader; a run's --my-games / --dir / --skse-logs wins for that run");
        return 0;
    }

    /// <summary>The [Papyrus] settings as the game resolves its INI files (GameInis, the one resolver), each with the file that
    /// sets it, and the main INI the game reads; without a readable list (no inventory yet) the main INI and, but on
    /// Skyrim VR, SkyrimCustom.ini of the profile or My Games, in that order.</summary>
    private static (Dictionary<string, (string Value, string From)> Values, string IniFile) PapyrusSettings(Workspace ws, Instance inst, string myGames)
    {
        var d = new Dictionary<string, (string Value, string From)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var ctx = Concord.Core.Map.MapContext.Load(ws, inst, new RunLog { Quiet = true }, needsRecords: false, lightCatalogs: true);
            var state = Concord.Core.Map.GameInis.Read(ctx, myGames);
            foreach (var st in state.Settings.Where(x => x.Section.Equals("Papyrus", StringComparison.OrdinalIgnoreCase) && x.Value != null))
                d[st.Key] = (st.Value!, st.From ?? inst.MainIni);
            return (d, Path.Combine(state.Folder, inst.MainIni));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        var profile = ws.OpenProfile(inst);
        var local = File.Exists(Path.Combine(profile.Path, "settings.ini")) && IniFile.Load(Path.Combine(profile.Path, "settings.ini")).Get("General", "LocalSettings") is "true";
        var folder = local ? profile.Path : myGames;
        foreach (var name in inst.MainInis)
            if (Path.Combine(folder, name) is var f && File.Exists(f))
                foreach (var (sec, key, value, dup) in Concord.Core.Map.GameInis.Parse(f))
                    if (!dup && sec.Equals("Papyrus", StringComparison.OrdinalIgnoreCase)) d[key] = (value, name);
        return (d, Path.Combine(folder, inst.MainIni));
    }

    /// <summary>The logging check on this workspace's profile, written to state\logging.json + .md (logs check, health).</summary>
    private static LoggingReport WriteLogging(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var place = GameFolders.Resolve(o.GetValueOrDefault("my-games"), inst);
        var days = int.TryParse(Concord.Core.Setup.ToolFinder.Remembered(LoggingCheck.StaleDaysSetting), out var sd) && sd > 0 ? sd : 30;
        var (papyrus, iniFile) = PapyrusSettings(ws, inst, place.MyGames);
        var data = VirtualData.Build(profile, new RunLog { Quiet = true });
        var (runtime, skse) = Concord.Core.Deps.SkseDlls.Versions(profile);
        var start = new Concord.Core.Deps.SkseDlls.LastStart(inst, profile.Name, data, place.MyGames, runtime, skse);
        var r = LoggingCheck.Run(data, place, papyrus, iniFile, DateTime.Now, days, start, runtime);
        Json.Write(Path.Combine(ws.StateDir, "logging.json"), r);
        AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "logging.md"), LoggingCheck.Render(r));
        return r;
    }

    /// <summary>concord logs check [--json] [--my-games DIR]: the logging check (LoggingCheck) -> state\logging.json + .md.</summary>
    private static int RunLogsCheck(Dictionary<string, string> o)
    {
        var ws = OpenWorkspace(o);
        var r = WriteLogging(ws, o);
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options)); return 0; }
        Console.WriteLine($"logging: {r.Level} - game logs in {r.MyGames}; Papyrus logging {(r.PapyrusLogging ? "on" : "off")}");
        foreach (var f in r.Findings)
            Console.WriteLine($"  [{f.Level,-5}] {f.Title}: {f.Say}{(f.Do != null ? $" -> {f.Do}" : "")}{(f.Fix != null ? $" (concord logs fix {f.Fix})" : "")}");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "logging.md")}");
        return 0;
    }

    /// <summary>concord logs fix papyrus-off|papyrus-on [--my-games DIR]: the guided step, the Skyrim.ini the game reads and
    /// the exact [Papyrus] lines. Concord writes nothing: MO2 never applies a mod's INI Tweaks (Grok p384), so the 0.2.1
    /// draft's own MO2 mod would not have reached the game; --apply is refused with that reason.</summary>
    private static int RunLogsFix(string fix, Dictionary<string, string> o)
    {
        if (o.ContainsKey("apply"))
            return Fail("concord logs fix does not change your INI files: Mod Organizer does not apply a mod's INI Tweaks to the game, " +
                        "so Concord shows the file and the lines to set instead (run it without --apply)");
        var ws = OpenWorkspace(o);
        var (lines, problem) = LoggingCheck.Guide(fix, WriteLogging(ws, o));
        if (problem != null) return Fail(problem);
        Console.WriteLine($"what to set (Concord changes nothing): concord logs fix {fix}");
        foreach (var l in lines) Console.WriteLine("  " + l);
        return 0;
    }

    /// <summary>concord logs keep [--json] [--my-games DIR]: the last game session's logs into the workspace's logs\&lt;session&gt;
    /// (LogCopies; crashes does it too), the cap applied, and the kept sessions.</summary>
    private static int RunLogsKeep(Dictionary<string, string> o)
    {
        var ws = OpenWorkspace(o);
        var (maxSessions, maxBytes) = LogCopies.Caps();
        var r = LogCopies.Keep(ws.Root, GameFolders.Resolve(o.GetValueOrDefault("my-games"), InstanceOrNull(ws)).MyGames, LogCopies.GameRunning(), maxSessions, maxBytes);
        var total = r.Sessions.Sum(x => x.Bytes);
        List<string> secret = r.Copied == null ? [] : LogCopies.HoldSecrets(ws.Root, r.Copied);
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(new JsonObject
            {
                ["say"] = r.Say, ["copied"] = r.Copied?.Id, ["removed"] = new JsonArray(r.Removed.Select(x => (JsonNode)x!).ToArray()),
                ["folder"] = LogCopies.Dir(ws.Root), ["sessions"] = r.Sessions.Count, ["bytes"] = total,
                ["max_sessions"] = maxSessions, ["max_bytes"] = maxBytes, ["hold_a_password"] = new JsonArray(secret.Select(x => (JsonNode)x!).ToArray()),
            }.ToJsonString(Json.Options));
            return 0;
        }
        Console.WriteLine("log copies: " + r.Say);
        if (r.Copied is { Cut.Count: > 0 } c) foreach (var cut in c.Cut) Console.WriteLine("  cut to fit the cap: " + cut);
        foreach (var f in secret.Take(5)) Console.WriteLine($"  {f}: {Concord.Core.Extract.Secrets.DoNotShare}");
        if (secret.Count > 5) Console.WriteLine($"  and {secret.Count - 5} more like that");
        if (r.Removed.Count > 0) Console.WriteLine($"  removed the oldest: {string.Join(", ", r.Removed)} (over {maxSessions} sessions or {LogCopies.Mb(maxBytes)})");
        Console.WriteLine($"  {r.Sessions.Count} session(s) kept, {LogCopies.Mb(total)} in {LogCopies.Dir(ws.Root)} (cap: {maxSessions} sessions, {LogCopies.Mb(maxBytes)}; " +
                          $"concord tools set {LogCopies.SessionsSetting} N / {LogCopies.MbSetting} N)");
        return 0;
    }

    /// <summary>concord health [--json] [--my-games DIR]: the health check (0.2.1): the last game session's logs kept, the
    /// logging check, then one plain summary from the notes the checks wrote -> state\health-check.json + .md.</summary>
    private static int RunHealth(Dictionary<string, string> o)
    {
        var ws = OpenWorkspace(o);
        var myGames = GameFolders.Resolve(o.GetValueOrDefault("my-games"), InstanceOrNull(ws)).MyGames;
        try
        {
            var (maxSessions, maxBytes) = LogCopies.Caps();
            LogCopies.Keep(ws.Root, myGames, LogCopies.GameRunning(), maxSessions, maxBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine("log copies: not made (" + e.Message + ")"); }
        WriteLogging(ws, o);
        var h = HealthCheck.Build(ws, DateTime.Now, Concord.Core.Setup.AppEnv.Current());
        Json.Write(Path.Combine(ws.StateDir, "health-check.json"), h);
        AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "health-check.md"), HealthCheck.Render(h));
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(h, Json.Options)); return 0; }
        Console.WriteLine(h.Headline);
        foreach (var l in h.Lines.OrderBy(l => HealthCheck.Rank(l.Level)))
            Console.WriteLine($"  {HealthCheck.Word(l.Level),-15} {l.Area}: {l.Say}{(l.Next != null ? $"  Next: {l.Next}" : "")}{HealthCheck.AsOf(l)}");
        Console.WriteLine($"-> {Path.Combine(ws.StateDir, "health-check.md")}");
        return 0;
    }
}
