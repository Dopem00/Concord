using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord crash loop: crash -> named cause -> fix plan -> tracked fix -> did it come back (ROADMAP 4.1).</summary>
public static partial class Program
{
    private const string CrashLoopUsage =
        "usage: concord crash loop status [--json]\n" +
        "       concord crash loop plan [CRASH-LOG] [--dir DIR] [--json]\n" +
        "       concord crash loop track (--crash-log FILE | --signature SIG --cause NAME) --fix TEXT [--json]\n" +
        "       concord crash loop verify [--sessions N] [--dir DIR] [--json]\n" +
        "       concord crash loop checkin [--note TEXT] [--json]\n" +
        "  all take [--store FILE] (default: the workspace's decisions\\crash-loop.json)";

    /// <summary>concord crash loop status | plan | track | verify | checkin. The store is the workspace's
    /// decisions\crash-loop.json, or --store FILE (then no workspace is needed; with one, its MO2 game sessions count as
    /// clean runs and its profile says whether a known fix is installed).</summary>
    private static int RunCrashLoop(List<string> a, Dictionary<string, string> o)
    {
        if (a.Count < 2 || a[0] != "loop" || a[1] is not ("status" or "plan" or "track" or "verify" or "checkin")) return Fail(CrashLoopUsage);
        var json = o.ContainsKey("json");
        Workspace? ws = o.ContainsKey("store") ? TryWorkspace(o) : OpenWorkspace(o);
        var store = o.GetValueOrDefault("store") ?? CrashLoop.StoreFor(ws!);
        var folder = o.GetValueOrDefault("dir") ?? Path.Combine(GameLogs.DefaultMyGames(InstanceOrNull(ws)), "SKSE");
        switch (a[1])
        {
            case "status":
            {
                var s = CrashLoop.Load(store);
                if (json) { Print(new JsonObject { ["store"] = store, ["fixes"] = Node(s.Fixes), ["check_ins"] = Node(s.CheckIns) }); return 0; }
                if (s.Fixes.Count == 0) Console.WriteLine($"no tracked crash fix yet ({store}): 'concord crash loop plan' names the cause of the latest crash");
                else Console.Write(CrashLoop.Render(s.Fixes));
                Console.WriteLine($"{s.Fixes.Count} tracked fix(es): {string.Join(", ", s.Fixes.GroupBy(f => f.Status).Select(g => $"{g.Count()} {g.Key}"))}" +
                                  $"{(s.CheckIns.Count > 0 ? $"; {s.CheckIns.Count} clean-run check-in(s)" : "")}. 'concord crash loop verify' reads the crash logs again.");
                return 0;
            }
            case "plan":
            {
                var file = a.Count > 2 ? a[2] : CrashLoop.Latest(folder);
                if (file == null) return Fail($"no crash log in {folder} (--dir DIR, or name the log)");
                if (!File.Exists(file)) return Fail($"no such file or folder: {file}");
                var c = CrashLoop.Read(file, KnownFixes.Load(), Data(ws));
                if (json) { Print(Node(c)); return 0; }
                Console.WriteLine($"crash: {c.Signature ?? "unreadable"}{(c.AddressId != null ? $" (Address Library id {c.AddressId})" : "")}, {c.At?.Replace('T', ' ')} ({c.Log})");
                Console.WriteLine($"cause: {c.Plan.Cause}");
                if (c.Plan.Explained != null) Console.WriteLine($"Lean Crash Helper NG: {c.Plan.Explained}");
                Console.WriteLine($"fix ({c.Plan.Kind}): {c.Plan.Title}{(c.Plan.Url != null ? $" - {c.Plan.Url}" : "")}");
                for (var i = 0; i < c.Plan.Steps.Count; i++) Console.WriteLine($"  {i + 1}. {c.Plan.Steps[i]}");
                Console.WriteLine($"what changes: {c.Plan.Preview}");
                Console.WriteLine($"to undo: {c.Plan.Undo}");
                if (CrashLoop.Load(store).Fixes.FirstOrDefault(f => f.Status != CrashFixStatus.Superseded && c.Sig != null && f.Sig.Matches(c.Sig)) is { } t)
                    Console.WriteLine($"tracked already: {t.Summary}");
                return 0;
            }
            case "track":
            {
                CrashSignature? sig = null;
                var cause = o.GetValueOrDefault("cause");
                var log = o.GetValueOrDefault("crash-log");
                if (log != null)
                {
                    var (listed, group) = File.Exists(log) ? (null, null) : CrashLogOfTheList(ws, log);
                    if (group != null && listed == null)
                    {
                        // the log was deleted since the crash check read it: that check kept its signature
                        sig = CrashLoop.ParseSignature(group.Signature + (group.AddressId != null ? $"#{group.AddressId}" : ""));
                        if (sig == null) return Fail($"{log} is gone, and the crash check kept no module and offset of it");
                        cause ??= group.Where.StartsWith("mod '", StringComparison.Ordinal) ? group.Where : "";
                        log = null;
                    }
                    else
                    {
                        log = listed ?? log;
                        if (!File.Exists(log)) return Fail($"no such file or folder: {log}");
                        var c = CrashLoop.Read(log, KnownFixes.Load(), Data(ws));
                        if (c.Sig == null) return Fail($"{log}: no exception with a module and offset in it; give --signature SIG --cause NAME");
                        sig = c.Sig;
                        cause ??= c.Plan.Cause;
                    }
                }
                if (o.GetValueOrDefault("signature") is { } typed)
                    sig = CrashLoop.ParseSignature(typed) ?? throw new InvalidOperationException(
                        $"--signature '{typed}': use EXCEPTION@module+offset, \"EXCEPTION at Module+Offset\" (as 'concord crashes' prints it) or Module+Offset");
                if (sig == null || cause == null || o.GetValueOrDefault("fix") is not { Length: > 0 } fix || fix == "true") return Fail(CrashLoopUsage);
                var t = CrashLoop.Track(store, sig, cause, fix, log, DateTime.Now);
                if (json) { Print(Node(t)); return 0; }
                Console.WriteLine($"tracked {t.Id}: {t.Cause} at {t.Signature} - fix: {t.Fix}");
                Console.WriteLine($"  {t.Summary}");
                Console.WriteLine($"-> {store}");
                return 0;
            }
            case "checkin":
            {
                var c = CrashLoop.CheckIn(store, DateTime.Now, o.GetValueOrDefault("note"));
                if (json) { Print(Node(c)); return 0; }
                Console.WriteLine($"clean run recorded at {c.At.Replace('T', ' ')}: it counts for every fix tracked before it -> {store}");
                return 0;
            }
            default:  // verify
            {
                var need = CrashLoop.DefaultCleanRuns;
                if (o.GetValueOrDefault("sessions") is { } n && (!int.TryParse(n, out need) || need < 1)) return Fail($"--sessions '{n}': a whole number, 1 or more");
                var sessions = GameSessions(ws);
                var fixes = CrashLoop.VerifyOutcome(store, folder, sessions, need);
                if (json)
                {
                    Print(new JsonObject
                    {
                        ["store"] = store, ["crash_logs"] = folder, ["sessions_needed"] = need, ["game_sessions_seen"] = sessions.Count,
                        ["fixes"] = Node(fixes),
                    });
                    return 0;
                }
                if (fixes.Count == 0) Console.WriteLine($"no tracked crash fix yet ({store})");
                else Console.Write(CrashLoop.Render(fixes));
                if (!Directory.Exists(folder)) Console.WriteLine($"NOTE: no folder {folder}: no crash log was read, so no game session counts as a clean run");
                else Console.WriteLine($"read {folder}; {sessions.Count} game session(s) of this profile in MO2's logs; a fix needs {need} clean run(s) to count as resolved");
                return fixes.Any(f => f.Status == CrashFixStatus.Recurred) ? ExitCodes.Warnings : 0;
            }
        }

        static void Print(JsonNode n) => Console.WriteLine(n.ToJsonString(Json.Options));
        static JsonNode Node<T>(T value) => JsonSerializer.SerializeToNode(value, Json.Options)!;
    }

    /// <summary>The workspace when one is named or remembered and still there, else null (a command with its own files).</summary>
    private static Workspace? TryWorkspace(Dictionary<string, string> o)
    {
        var root = o.GetValueOrDefault("workspace") ?? DefaultWorkspace();
        return root != null && File.Exists(Path.Combine(root, "workspace.json")) ? Workspace.Open(root) : null;
    }

    /// <summary>A crash log named as crashes.json names it (relative to the folder that check read): its path while it exists, and its group.</summary>
    private static (string? Log, CrashGroup? Group) CrashLogOfTheList(Workspace? ws, string name)
    {
        if (ws == null || Path.IsPathRooted(name)) return (null, null);
        if (Json.Read<CrashReport>(Path.Combine(ws.StateDir, "crashes.json")) is not { Folder.Length: > 0 } report) return (null, null);
        var full = Path.GetFullPath(Path.Combine(report.Folder, name));
        return (File.Exists(full) ? full : null, report.Groups.FirstOrDefault(g => g.Files.Contains(name, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>The workspace profile's virtual Data folder (is a known fix installed, which mod ships a DLL), or null.</summary>
    private static VirtualData? Data(Workspace? ws)
    {
        if (ws == null) return null;
        try { return VirtualData.Build(ws.OpenProfile(new Instance(ws.Config.Instance)), new RunLog { Quiet = true }); }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The game launches of the workspace's profile in MO2's usvfs logs, as local times.</summary>
    private static List<PlayedSession> GameSessions(Workspace? ws)
    {
        if (ws == null) return [];
        return Sessions.All(ws.Config.Instance)
            .Where(s => s.Profile != null && s.Profile.Equals(ws.Config.Profile, StringComparison.OrdinalIgnoreCase))
            .Select(s => new PlayedSession(s.StartedUtc.ToLocalTime(), s.LastWriteUtc.ToLocalTime(), Path.GetFileName(s.Log))).ToList();
    }
}
