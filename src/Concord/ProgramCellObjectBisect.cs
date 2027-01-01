using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Cli;

/// <summary>concord bisect objects CELL --start | --good | --bad | --stop: Duke's Cell Bisect at object level
/// (CellObjectBisect, PORTS P4). One cell freezes or breaks; its placed objects are halved round by round to the one that
/// does it. Each round can write "Concord - Cell Bisect.esp" to --out (replaced each round with --replace). Writes only its
/// state file and that plugin; never installs it, never touches the MO2 profile, plugins.txt or an input plugin. The
/// plugin-level "bisect cell" is a separate command and is unchanged.</summary>
public static partial class Program
{
    private const string ObjectBisectUsage =
        "usage: concord bisect objects CELL --start [--plugins A;B;...] [--force]   CELL: a FormID (0001A26F), an id (01A26F:Skyrim.esm),\n" +
        "                                an interior's editor ID or WORLD:X,Y\n" +
        "       concord bisect objects CELL --good | --bad   the answer for the pending round (good: the cell worked; bad: the problem showed)\n" +
        "       concord bisect objects CELL --stop [--note TEXT]   end the hunt; lists what to roll back by hand\n" +
        "       concord bisect objects CELL [--status]\n" +
        "  every one takes [--state FILE] [--out FILE.esp|DIR [--replace] [--esl]] [--plugins A;B;...] [--json]; --out writes the pending\n" +
        "  round's plugin (DIR: DIR\\" + CellObjectBisect.PluginName + "), --replace swaps last round's file there; Concord never installs it";

    private static int RunObjectBisect(List<string> a, Dictionary<string, string> o)
    {
        var actions = new[] { "start", "good", "bad", "stop", "status" }.Where(o.ContainsKey).ToList();
        if (actions.Count > 1) return Fail($"one of --start, --good, --bad, --stop at a time (got {string.Join(", ", actions.Select(x => "--" + x))})\n" + ObjectBisectUsage);
        var action = actions.FirstOrDefault() ?? "status";
        // a switch given before the cell takes the cell as its value ("--good Riverwood"): it is the cell
        var cell = a.FirstOrDefault() ?? (o.GetValueOrDefault(action) is { } v && v != "true" ? v : null);
        if (a.Count > 1) return Fail($"one cell at a time (got {string.Join(", ", a)})\n" + ObjectBisectUsage);
        string file;
        if (o.TryGetValue("state", out var given) && given != "true") file = Path.GetFullPath(given);
        else if (cell != null) file = CellObjectBisect.DefaultFile(OpenWorkspace(o).StateDir, cell);
        else return Fail("name the cell (or --state FILE)\n" + ObjectBisectUsage);
        var json = o.ContainsKey("json");
        void Say(string m) { if (!json) Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}"); }

        if (CellObjectBisect.NotAHunt(file) is { } notHunt) return Fail(notHunt);
        ObjectBisectState? s;
        JsonObject? written = null;
        if (action == "start")
        {
            if (cell == null) return Fail("--start needs the cell\n" + ObjectBisectUsage);
            var existing = CellObjectBisect.Load(file);
            if (existing is { Done: false } && !o.ContainsKey("force"))
                return Fail($"{file} holds an object hunt in progress ({CellObjectBisect.Progress(existing)}): answer --good / --bad, --stop it, or start again with --force");
            var lo = HuntOrder(o, null, out var err);
            if (lo == null) return Fail(err!);
            Say($"{lo.Plugins.Count:N0} plugins");
            var scan = CellObjectBisect.Scan(lo, cell, Say);
            if (scan.Error != null) return Fail(scan.Error);
            s = CellObjectBisect.Start(lo, scan, cell);
        }
        else
        {
            s = CellObjectBisect.Load(file);
            if (s == null) return Fail($"no object hunt in {file}: start one with concord bisect objects CELL --start");
            if (cell != null && !Same(s, cell)) return Fail($"{file} holds the hunt for {s.Cell} ({s.CellFormId}), not '{cell}'");
            switch (action)
            {
                case "good" or "bad":
                    if (s.Done) return Fail($"the hunt in {file} is over ({s.Status}): {s.Result?.Say} Start a new one with --start --force");
                    CellObjectBisect.Answer(s, action == "good");
                    break;
                case "stop":
                    if (s.Done) return Fail($"the hunt in {file} is already over ({s.Status})");
                    CellObjectBisect.Stop(s, o.GetValueOrDefault("note") is { } n && n != "true" ? n : null);
                    break;
            }
        }
        CellObjectBisect.Save(file, s);

        if (o.GetValueOrDefault("out") is { } outArg && outArg != "true" && s.Pending is { Phase: ObjectBisectPhase.Search })
        {
            var code = WriteRoundPlugin(s, file, outArg, o, Say, out written, out var why);
            if (code != 0) return Fail(why + (action is "good" or "bad" ? " (the answer is recorded; run again with --status --out to write the round plugin)" : ""));
        }

        if (json)
        {
            var j = CellObjectBisect.ToJson(s);
            j["state"] = file;
            j["roundPlugin"] = written;
            j["install"] = s.Pending is { Phase: ObjectBisectPhase.Search } && written == null
                ? $"add --out FOLDER to write this round's plugin ({CellObjectBisect.PluginName}); Concord never installs it"
                : written?["install"]?.GetValue<string>();
            Console.WriteLine(j.ToJsonString(Json.Options));
            return 0;
        }
        if (action == "start")
            Console.WriteLine($"object hunt for {CellObjectBisect.CellName(s)}: {s.Candidates.Count} object(s) -> {file}");
        Console.Write(CellObjectBisect.Render(s));
        if (written != null)
        {
            Console.WriteLine($"round plugin: {written["path"]} ({written["refs"]} object(s) Initially Disabled, masters {string.Join(", ", written["masters"]!.AsArray().Select(x => x!.ToString()))}); verified");
            Console.WriteLine(written["install"]!.GetValue<string>());
        }
        else if (s.Pending is { Phase: ObjectBisectPhase.Search })
            Console.WriteLine($"add --out FOLDER (or FILE.esp) to write this round's plugin; --replace swaps last round's. Concord never installs it.");
        else if (s.Pending is { Phase: ObjectBisectPhase.Baseline })
            Console.WriteLine("baseline: no round plugin; if one from an earlier hunt is enabled, switch it off first.");
        if (s.Done && s.Status != ObjectBisectStatus.Aborted && s.Written.Count > 0)
            Console.WriteLine($"the hunt is over: switch off and remove {string.Join(", ", s.Written.Distinct(StringComparer.OrdinalIgnoreCase).Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase))} from the load order.");
        return 0;
    }

    private static bool Same(ObjectBisectState s, string cell) =>
        new[] { s.Cell, s.CellFormId, s.CellId, s.CellEditorId }.Any(x => x != null && x.Equals(cell.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The load order of the hunt: --plugins, else the state's files (after --start), else the workspace's profile
    /// (read only). The round plugin itself is always left out.</summary>
    private static XfixLoadOrder? HuntOrder(Dictionary<string, string> o, ObjectBisectState? s, out string? error)
    {
        error = null;
        if (o.GetValueOrDefault("plugins") is { } pl && pl != "true")
        {
            var paths = pl.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Path.GetFullPath).ToList();
            var missing = paths.Where(p => !File.Exists(p)).ToList();
            if (missing.Count > 0) { error = "--plugins: no file " + string.Join(", ", missing); return null; }
            return XfixLoadOrder.Build(paths.Where(p => !CellObjectBisect.IsRoundPlugin(Path.GetFileName(p))).Select(p => (Path.GetFileName(p), p)));
        }
        if (s != null) return CellObjectBisect.Order(s);
        var ws = OpenWorkspace(o);
        var profile = ws.OpenProfile(new Instance(ws.Config.Instance));
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var names = VirtualData.ActivePluginsInOrder(profile, v).Where(n => !CellObjectBisect.IsRoundPlugin(n));
        var lo = XfixLoadOrder.Build(names.Select(n => (n, v.Winner(n) is { Loose: true } w ? w.FullPath : "")), VirtualData.TakesLight(profile));
        (lo.Data, lo.Language) = (v, GameLanguage(profile.Path, profile.Instance));
        return lo;
    }

    private static int WriteRoundPlugin(ObjectBisectState s, string file, string outArg, Dictionary<string, string> o, Action<string> say,
        out JsonObject? written, out string? why)
    {
        written = null;
        why = null;
        var full = Path.GetFullPath(outArg);
        var path = Directory.Exists(full) || Path.GetExtension(full).Length == 0 ? Path.Combine(full, CellObjectBisect.PluginName) : full;
        var lo = HuntOrder(o, s, out var err);
        if (lo == null) { why = err; return 1; }
        var replace = o.ContainsKey("replace");
        if (CellObjectBisect.Refusal(path, lo, replace) is { } refusal) { why = refusal; return 1; }
        say($"building round {s.Pending!.Number}'s plugin ({s.Pending.Off} objects off)");
        var plan = CellObjectBisect.BuildRoundPlugin(lo, s, o.ContainsKey("esl"));
        if (plan.Problems.Count > 0) { why = "the round plugin cannot be built: " + string.Join("; ", plan.Problems); return 1; }
        var check = CellObjectBisect.Verify(plan.Bytes, plan.Raw);
        if (!check.Ok) { why = "the round plugin did not verify, nothing written: " + string.Join("; ", check.Problems); return 1; }
        CellObjectBisect.Write(path, plan.Bytes, replace);
        var disk = CellObjectBisect.Verify(File.ReadAllBytes(path), plan.Raw);
        if (!disk.Ok) { why = $"{path} was written but does not verify from disk: " + string.Join("; ", disk.Problems); return 1; }
        s.Pending.Plugin = path;
        if (!s.Written.Contains(path, StringComparer.OrdinalIgnoreCase)) s.Written.Add(path);
        CellObjectBisect.Save(file, s);
        written = new JsonObject
        {
            ["path"] = path, ["round"] = s.Pending.Number, ["refs"] = plan.Refs.Count, ["hedrCount"] = plan.HedrCount, ["esl"] = plan.Esl,
            ["masters"] = new JsonArray(plan.Masters.Select(m => (JsonNode)m).ToArray()),
            ["disabled"] = new JsonArray(plan.Refs.Select(r => (JsonNode)r).ToArray()),
            ["leftOut"] = new JsonArray(plan.LeftOut.Select(r => (JsonNode)r).ToArray()),
            ["notes"] = new JsonArray(plan.Notes.Select(r => (JsonNode)r).ToArray()),
            ["verify"] = disk.Json(), ["installed"] = false, ["profileChanged"] = false,
            ["install"] = CellObjectBisect.InstallWords(path),
        };
        return 0;
    }
}
