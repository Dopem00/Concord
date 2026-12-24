using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord fixit files [--refresh] [--json] (0.2.2): the exact file for each step of the last 'concord fixit', from
/// its Nexus page. Asks Nexus for a page's file list once a day (--refresh: now; --offline: never, the saved lists answer).
/// Downloads and installs nothing. -> state\fixit-files.json</summary>
public static partial class Program
{
    /// <summary>One question to Nexus' public lookup; tests put their own answers here.</summary>
    internal static Func<string, string?> FixItNexus = Concord.Core.Update.NexusLive.Http;

    private static int RunFixItFiles(Workspace ws, Dictionary<string, string> o, DateTime now)
    {
        var file = FixIt.FileFor(ws);
        if (!File.Exists(file) || Json.Read<FixItReport>(file) is not { } steps) return Fail("no steps yet: run concord fixit first");
        var wanted = steps.Items.Where(FixItFiles.Wants).ToList();
        var ids = wanted.Select(i => FixItFiles.PageId(i.Url)).OfType<string>().Distinct().ToList();

        var cache = FixItFiles.CacheFor(ws);
        Dictionary<string, FilePage> saved;
        try { saved = File.Exists(cache) ? Json.Read<Dictionary<string, FilePage>>(cache) ?? [] : []; }
        catch (InvalidDataException) { saved = []; }
        bool Fresh(string id) => saved.TryGetValue(id, out var p) && DateTime.TryParse(p.Asked, out var at) && now - at < TimeSpan.FromDays(1) && at <= now;
        var ask = Offline.On ? [] : ids.Where(id => o.ContainsKey("refresh") || !Fresh(id)).ToList();
        var got = FixItFiles.Ask(ask, FixItNexus, now);
        if (got.Count > 0)
        {
            foreach (var (id, p) in got) saved[id] = p;
            Json.Write(cache, saved);
        }

        var inst = new Instance(ws.Config.Instance);
        var r = new FixItFilesReport { Taken = now.ToString("s"), Runtime = steps.Runtime };
        // "Update X" names no mod folder: the installed mods of that page are looked up, once
        Dictionary<string, List<string>>? installed = null;
        foreach (var i in wanted)
        {
            var page = FixItFiles.PageId(i.Url);
            List<string>? have = null;
            if (i.Mod != null) have = ModMeta.Read(Path.Combine(inst.ModsDir, i.Mod)).FileIds;
            else if (i.Kind == "check" && page != null)
            {
                installed ??= InstalledFiles(inst.ModsDir, ModsOn(Mo2ProfileDir(ws, o)));
                installed.TryGetValue(page, out have);
            }
            r.Steps.Add(FixItFiles.Choose(i, page != null ? saved.GetValueOrDefault(page) : null, steps.Runtime, have));
        }
        Json.Write(FixItFiles.FileFor(ws), r);
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options)); return 0; }

        if (r.Steps.Count == 0) Console.WriteLine("No step needs a file from a page.");
        var n = 0;
        foreach (var s in r.Steps)
        {
            Console.WriteLine($"  {++n}. {s.Do}");
            Console.WriteLine($"     {s.Say}");
            foreach (var f in s.File != null ? [s.File] : s.Others)
                Console.WriteLine($"     - {f.Name}{(f.Version != "" ? $", version {f.Version}" : "")} ({f.Date}): {f.Page}");
        }
        var silent = ask.Count(id => !got.ContainsKey(id));
        if (silent > 0) Console.WriteLine($"  Nexus did not answer for {silent} of {ask.Count} page(s). Saved answers are used where there are any.");
        Console.WriteLine($"Concord downloads nothing: open the file on Nexus and get it there. -> {FixItFiles.FileFor(ws)}");
        return 0;
    }

    private static Dictionary<string, List<string>> InstalledFiles(string modsDir, IEnumerable<string> mods)
    {
        var files = new Dictionary<string, List<string>>();
        foreach (var m in mods)
        {
            var meta = ModMeta.Read(Path.Combine(modsDir, m));
            if (meta.ModId == null || meta.FileIds is not { Count: > 0 } ids) continue;
            if (!files.TryGetValue(meta.ModId, out var all)) files[meta.ModId] = all = [];
            all.AddRange(ids);
        }
        return files;
    }
}
