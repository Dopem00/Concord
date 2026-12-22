using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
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
        if (a is not ["where"]) return Fail("usage: concord logs where [--json] [--my-games DIR]");
        var place = GameFolders.Resolve(o.GetValueOrDefault("my-games"));
        var g = place.MyGames;
        var skse = Path.Combine(g, "SKSE");
        var script = Path.Combine(g, "Logs", "Script");
        int crashCount = Directory.Exists(skse) ? CrashLogs.Files(skse).Count : 0;
        var readers = new List<(string Id, string Label, string Path, bool Found, string Detail)>
        {
            ("crashes", "Crash logs (concord crashes)", skse, crashCount > 0, crashCount > 0 ? $"{crashCount} crash log(s)" : "no crash log"),
            ("skse", "SKSE's log (dlls, hooks)", Path.Combine(skse, "skse64.log"),
                File.Exists(Path.Combine(skse, "skse64.log")) || File.Exists(Path.Combine(skse, "sksevr.log")), "SKSE's log of the last start"),
            ("papyrus", "Papyrus log (papyrus, session, test)", Path.Combine(script, "Papyrus.0.log"), File.Exists(Path.Combine(script, "Papyrus.0.log")), "the last session's Papyrus log"),
            ("skyrimnet", "SkyrimNet's log (skyrimnet)", Path.Combine(skse, "SkyrimNet.log"), File.Exists(Path.Combine(skse, "SkyrimNet.log")), "only with SkyrimNet"),
            ("live", "Concord Companion (live)", Path.Combine(skse, "ConcordCompanion"), Directory.Exists(Path.Combine(skse, "ConcordCompanion")), "only with Concord Companion"),
        };
        (string Folder, string Why)? saves = null;
        string? savesNote = null;
        try
        {
            if ((o.GetValueOrDefault("workspace") ?? DefaultWorkspace()) is { } root && Directory.Exists(root))
            {
                var ws = Workspace.Open(root);
                saves = CoSave.SavesPlace(ws.OpenProfile(new Instance(ws.Config.Instance)), o.GetValueOrDefault("my-games"));
            }
            else savesNote = "no workspace: the saves folder depends on the profile (concord init first, or --workspace)";
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            savesNote = "the workspace's profile could not be read: " + e.Message;
        }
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
}
