using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Desktop.Bridge;

/// <summary>&lt;workspace&gt;\gui\history.json: the window's finished checks as the page described them (title, steps, how
/// each ended), so Running shows them again after a restart. The window's own file beside running.json; Concord never
/// reads it. Kept short: the last Keep jobs, each at most MaxJobBytes.</summary>
public static class RunHistory
{
    public const int Keep = 100;
    public const int MaxJobBytes = 64 * 1024;

    /// <summary>How far back a start shows: today and yesterday (the page shows "Finished today"; a check that ended
    /// after midnight still belongs to the evening's work).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(2);

    public static string PathFor(string workspaceRoot) => Path.Combine(workspaceRoot, "gui", "history.json");

    public static JsonArray Read(string workspaceRoot)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(PathFor(workspaceRoot))) is not JsonArray all) return [];
            var since = DateTime.Now - Window;
            return [.. all.OfType<JsonObject>().Where(j => When(j) is not { } t || t >= since).Select(j => j.DeepClone())];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Each step's last times, whatever the job's age: { step id: { elapsed_s, part, part_e0, parts } } of the last
    /// finished job that ran it. The page weighs a running check's total by them (C.ui.jobPct), also when the last check
    /// is older than Window.</summary>
    public static JsonObject Times(string workspaceRoot)
    {
        var times = new JsonObject();
        try
        {
            if (JsonNode.Parse(File.ReadAllText(PathFor(workspaceRoot))) is not JsonArray all) return times;
            foreach (var s in all.OfType<JsonObject>().Where(j => Str(j, "state") == "done").SelectMany(j => (j["steps"] as JsonArray ?? []).OfType<JsonObject>()))
            {
                if (Str(s, "id") is not { } id || Str(s, "state") != "done" || s["elapsed_s"] is not JsonValue v || !v.TryGetValue<double>(out var took) || took <= 0) continue;
                var kept = new JsonObject();
                foreach (var key in (string[])["elapsed_s", "part", "part_e0", "parts"])
                    if (s[key] is { } value) kept[key] = value.DeepClone();
                times[id] = kept;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return times;
    }

    /// <summary>What is kept already; empty only when there is no file or it is broken. While another program has it open this waits, and
    /// after a second it gives up (throws): one check less is better than all of them.</summary>
    private static JsonArray Kept(string path)
    {
        for (var attempt = 0; ; attempt++)
            try { return JsonNode.Parse(File.ReadAllText(path)) as JsonArray ?? []; }
            catch (Exception e) when (e is JsonException or FileNotFoundException or DirectoryNotFoundException) { return []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20) { Thread.Sleep(50); }
    }

    /// <summary>Adds one finished job (the same id and start replace the older copy: the window counts its ids from j1
    /// again after every start, so an id alone would drop an earlier start's check; Grok p357 (2)); a running one or an
    /// oversized one is refused.</summary>
    public static bool Remember(string workspaceRoot, JsonObject job)
    {
        if (job["id"]?.GetValueKind() != JsonValueKind.String || job["state"]?.GetValue<string>() is null or "running") return false;
        if (job.ToJsonString().Length > MaxJobBytes) return false;
        var all = Kept(PathFor(workspaceRoot));
        var id = job["id"]!.GetValue<string>();
        var started = Str(job, "started");
        var kept = all.OfType<JsonObject>().Where(j => j["id"]?.GetValueKind() != JsonValueKind.String || j["id"]!.GetValue<string>() != id || Str(j, "started") != started)
            .Select(j => j.DeepClone()).Append(job.DeepClone()).TakeLast(Keep).ToArray();
        FileUtil.WriteAtomic(PathFor(workspaceRoot), new JsonArray(kept).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }

    /// <summary>The runs that ended while no window watched them (gui\finished\, outcome ended-unwatched) in the window.</summary>
    public static JsonArray Unwatched(string workspaceRoot)
    {
        var dir = RunningFile.FinishedDir(workspaceRoot);
        if (!Directory.Exists(dir)) return [];
        var since = DateTime.Now - Window;
        var list = new JsonArray();
        foreach (var f in Directory.EnumerateFiles(dir, "*.json").Order(StringComparer.Ordinal))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject o || o["outcome"]?.GetValue<string>() != "ended-unwatched") continue;
                if (When(o) is { } t && t < since) continue;
                list.Add(o);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
        }
        return list;
    }

    private static string? Str(JsonObject j, string key) => j[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static DateTime? When(JsonObject j) =>
        (j["ended"] ?? j["started"]) is JsonValue v && v.TryGetValue<string>(out var s) && DateTime.TryParse(s, out var t) ? t : null;
}
