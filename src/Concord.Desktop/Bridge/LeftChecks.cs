using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Desktop.Bridge;

/// <summary>&lt;workspace&gt;\gui\left-checks.json: the checks the window started and has not seen the end of, each with the
/// steps that are done. The window writes a step as done when it ends well; a step that was running when the window was
/// closed counts as done when its own result files are newer than its start. The next start goes on with the others; when
/// the list changed since, or the check is of another day, it does all of them. Only checks whose every step just reads the
/// list and writes a result named here are kept.</summary>
public static class LeftChecks
{
    /// <summary>One step: its command, its run (null: never started), when that started, whether it is done, how long it
    /// took, how often it was started.</summary>
    public sealed record Step(List<string> Args, string? RunId, DateTime? Started, bool Done, double Seconds, int Tries = 0);

    /// <summary>The window that drives a check.</summary>
    public sealed record Window(int Pid, long StartTicks);

    /// <summary>List: a mark for what modlist.txt and plugins.txt held when the check was taken up; null when not known.</summary>
    public sealed record Check(string Key, JsonObject Job, List<Step> Steps, Window? Owner = null, string? List = null);

    /// <summary>A step started this often without a result starts again only when the person asks for it: it may be what
    /// takes the PC down.</summary>
    public const int TriesAlone = 2;

    private static readonly TimeSpan Fresh = TimeSpan.FromHours(12);

    /// <summary>What each step writes in state\ when it gets to its end.</summary>
    private static readonly Dictionary<string, string[]> Results = new()
    {
        ["inventory"] = ["inventory.json"],
        ["extract"] = ["extract-summary.json", "health.json", "loot.json"],
        ["deps"] = ["health.json", "loot.json"],
        ["records"] = ["plugin-census.json"],
        ["hccheck"] = ["hccheck.json"],
        ["crashes"] = ["crashes.json"],
        ["dlls"] = ["skse-dlls.json"],
        ["saves"] = [@"saves\list.json"],
        ["cosave"] = ["cosave.json"],
        ["lost"] = ["lost.json"],
        ["loot"] = ["loot.json"],
        ["menus"] = ["menus.json"],
        ["nexus"] = ["nexus.json"],
        ["which --conflicts"] = ["conflicts.summary.json"],
        ["fixit"] = ["fixit.json"],
        ["health plan"] = ["health-plan.json"],
        ["updates plan"] = ["updates-plan.json"],
        ["logs check"] = ["logging.json"],
    };

    private static readonly object Gate = new();

    public static string PathFor(string workspaceRoot) => Path.Combine(workspaceRoot, "gui", "left-checks.json");

    private static string[]? ResultsOf(IEnumerable<string> args) =>
        Results.GetValueOrDefault(string.Join(' ', args.Where(a => a is not ("--json" or "--offline" or "--refresh"))));

    /// <summary>The step's results are there and were written after it started: when the last of them was, else null.</summary>
    public static DateTime? Made(string workspaceRoot, Step step)
    {
        if (step.Started is not { } started || ResultsOf(step.Args) is not { } files) return null;
        var times = files.Select(f => File.GetLastWriteTimeUtc(Path.Combine(workspaceRoot, "state", f))).ToList();
        return times.All(t => t >= started) && !(files[0] == "nexus.json" && NoAnswer(Path.Combine(workspaceRoot, "state", files[0]))) ? times.Max() : null;
    }

    /// <summary>nexus.json is also written to say that Nexus did not answer.</summary>
    private static bool NoAnswer(string file)
    {
        try { return JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o || o["no_answer"] != null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return true; }
    }

    public static Window OwnerOf(Process p) => new(p.Id, p.StartTime.ToUniversalTime().Ticks);

    public static Window Me()
    {
        using var p = Process.GetCurrentProcess();
        return OwnerOf(p);
    }

    /// <summary>Another window drives it and is still open.</summary>
    public static bool DrivenElsewhere(Check check)
    {
        if (check.Owner is not { } o || o.Pid == Environment.ProcessId) return false;
        using var p = RunningFile.Find(new RunningInfo { RunId = "", Pid = o.Pid, StartTicks = o.StartTicks, Argv = [], Started = "" });
        return p != null;
    }

    /// <summary>What its steps read is no longer what the list is.</summary>
    public static bool Old(Check check, string? list) =>
        check.List != null && list != null && check.List != list || check.Steps.Min(s => s.Started) is { } first && DateTime.UtcNow - first > Fresh;

    /// <summary>A mark for what the profile's modlist.txt and plugins.txt hold; null when they cannot be read.</summary>
    public static string? ListOf(WorkspaceChoice w)
    {
        try
        {
            var ini = File.ReadLines(Path.Combine(w.Instance, "ModOrganizer.ini")).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                .ToLookup(p => p[0].Trim(), p => p[1].Trim().Replace(@"\\", @"\"), StringComparer.OrdinalIgnoreCase);
            var home = ini["base_directory"].FirstOrDefault() is { Length: > 0 } b ? b : w.Instance;
            var profiles = ini["profiles_directory"].FirstOrDefault() is { Length: > 0 } d ? d.Replace("%BASE_DIR%", home) : Path.Combine(home, "profiles");
            var text = string.Join('\n', new[] { "modlist.txt", "plugins.txt" }.Select(f => File.ReadAllText(Path.Combine(profiles, w.Profile, f))));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Keeps a check the page starts; false when it is none of those that can go on later.</summary>
    public static bool Keep(string workspaceRoot, string key, JsonObject? job, string? list)
    {
        var steps = (job?["steps"] as JsonArray)?.Select(s => (s?["args"] as JsonArray)?.Select(a => a?.ToString() ?? "").ToList() ?? []).ToList();
        if (steps is not { Count: > 0 } || steps.Any(s => ResultsOf(s) == null)) return false;
        Change(workspaceRoot, all => { all.RemoveAll(c => c.Key == key); all.Add(new Check(key, (JsonObject)job!.DeepClone(), [.. steps.Select(s => new Step(s, null, null, false, 0))], Me(), list)); });
        return true;
    }

    public static void Started(string workspaceRoot, string key, int step, string runId, DateTime started) => Set(workspaceRoot, key, step, s => s with { RunId = runId, Started = started, Done = false, Tries = s.Tries + 1 });

    public static void Done(string workspaceRoot, string key, int step, double seconds) => Set(workspaceRoot, key, step, s => s with { Done = true, Seconds = seconds });

    /// <summary>The window saw it end without a result (houseCARL not there, no save yet): it did not take the PC down.</summary>
    public static void Failed(string workspaceRoot, string key, int step) => Set(workspaceRoot, key, step, s => s with { Tries = 0 });

    public static void Over(string workspaceRoot, string key) => Change(workspaceRoot, all => all.RemoveAll(c => c.Key == key));

    /// <summary>The check goes on under a new key, with what is known of its steps now.</summary>
    public static void Replace(string workspaceRoot, string key, Check now) => Change(workspaceRoot, all => { all.RemoveAll(c => c.Key == key); all.Add(now); });

    private static void Set(string root, string key, int step, Func<Step, Step> to) => Change(root, all =>
    {
        if (all.FirstOrDefault(c => c.Key == key) is { } c && step >= 0 && step < c.Steps.Count) c.Steps[step] = to(c.Steps[step]);
    });

    public static List<Check> Read(string workspaceRoot)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<Check?>>(File.ReadAllText(PathFor(workspaceRoot))) ?? []).OfType<Check>()
                .Where(c => c is { Key: not null, Job: not null, Steps.Count: > 0 } && c.Steps.All(s => s?.Args != null)).ToList();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    // a file that cannot be written costs the going on, never the check itself
    private static void Change(string root, Action<List<Check>> change)
    {
        lock (Gate)
        {
            if (!Directory.Exists(root)) return;
            var all = Read(root);
            var before = all.Count;
            change(all);
            try
            {
                if (all.Count > 0) FileUtil.WriteAtomic(PathFor(root), JsonSerializer.Serialize(all));
                else if (before > 0) File.Delete(PathFor(root));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
