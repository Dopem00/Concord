using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Setup;

/// <summary>"Found" means it really started once (tooldrop_1224): houseCARL without its .NET was called Found and the full
/// check ended after one step. The start test (ToolInstall.Probe) runs once per program file; the answer is kept with the
/// file's size and time in %LOCALAPPDATA%\Concord\tools-started.json, so the next look costs nothing. A failed start is
/// kept for a minute only, and not when its .NET changed: Check again sees a repaired program.</summary>
public static class ToolStarted
{
    /// <summary>The tools with a start test. 7-Zip, WHAM and ESLifier are found by their file (ESLifier is a window).</summary>
    public static readonly string[] Tested = ["housecarl", "resaver", "ffmpeg", "pitfalls"];

    public static string StoreFile => Path.Combine(Util.UserFolders.LocalAppData(), "Concord", "tools-started.json");

    /// <summary>Tests: how long a failed start is remembered.</summary>
    public static TimeSpan FailedFor { get; set; } = TimeSpan.FromMinutes(1);

    private static readonly object Lock = new();

    /// <summary>Did this program start: from the store, else started now. Line: its answer, or why not.</summary>
    public static (bool Ok, string Line) Check(ToolFinder.Tool tool, string exe)
    {
        if (!Tested.Contains(tool.Name)) return (true, "");
        if (ToolInstall.ProbeOverride is { } fake) return fake(tool, exe);
        lock (Lock)
        {
            var runtime = DotNet.For(tool.Label, exe);
            var key = Key(exe, runtime);
            var store = Load();
            if (key != null && store[tool.Name] is JsonObject had && had["key"]?.GetValue<string>() == key)
            {
                if (had["ok"]?.GetValue<bool>() == true) return (true, had["line"]?.GetValue<string>() ?? "");
                if (had["at"]?.GetValue<DateTime>() is { } at && DateTime.UtcNow - at is var ago && ago >= TimeSpan.Zero && ago < FailedFor)
                    return (false, had["line"]?.GetValue<string>() ?? "");
            }
            var r = runtime?.State == "missing" ? (Ok: false, Line: runtime.Text) : ToolInstall.Probe(tool, exe, null);
            Keep(store, tool, key, r);
            return r;
        }
    }

    /// <summary>The start test passed just now (ToolInstall's own, after an install).</summary>
    public static void Passed(ToolFinder.Tool tool, string exe, string line)
    {
        if (ToolInstall.ProbeOverride != null) return;
        lock (Lock) Keep(Load(), tool, Key(exe, DotNet.For(tool.Label, exe)), (true, line));
    }

    private static string? Key(string exe, DotNet.Runtime? runtime)
    {
        var f = new FileInfo(exe);
        return f.Exists ? $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{runtime?.State} {runtime?.Version}" : null;
    }

    private static void Keep(JsonObject store, ToolFinder.Tool tool, string? key, (bool Ok, string Line) r)
    {
        if (key == null) return;
        store[tool.Name] = new JsonObject { ["key"] = key, ["ok"] = r.Ok, ["line"] = r.Line, ["at"] = DateTime.UtcNow };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoreFile)!);
            Util.AtomicFile.WriteAllText(StoreFile, store.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static JsonObject Load()
    {
        try { return File.Exists(StoreFile) ? JsonNode.Parse(File.ReadAllText(StoreFile)) as JsonObject ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return []; }
    }
}
