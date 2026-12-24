using System.Globalization;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Cli;

/// <summary>concord bisect cell init | next | record | status | abort: one cell crashes, several plugins touch it;
/// binary-search them round by round (CellBisect). Each round says which candidates to switch on and off, and can write a
/// DevBench scenario for the in-game part. Writes only its state file (--state, default bisect\cell.json in the
/// workspace's state folder); never starts the game, never changes the MO2 profile.</summary>
public static partial class Program
{
    private const string CellBisectUsage =
        "usage: concord bisect cell init --cell ID --candidates P1,P2,... [--pinned M1,M2] [--data-dir DIR[;DIR2]] [--masters \"P=M1+M2;...\"]\n" +
        "                                [--name TEXT] [--coc CMD]\n" +
        "                                [--soak S] [--timeout S] [--clean-repeats N] [--no-confirm] [--skip-baseline] [--skip-floor] [--force]\n" +
        "       concord bisect cell next [--emit-devbench FILE]\n" +
        "       concord bisect cell record --verdict clean|crash|timeout|aborted [--crash-log PATH] [--note TEXT]\n" +
        "       concord bisect cell status | abort\n" +
        "  every one takes [--state FILE] [--json]; ID: WORLD:X,Y (an exterior, e.g. Tamriel:5,-1), X,Y (Tamriel), or an interior's editor ID";

    private static int RunCellBisect(List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0 || a[0] is not ("init" or "next" or "record" or "status" or "abort")) return Fail(CellBisectUsage);
        var file = o.TryGetValue("state", out var given) && given != "true" ? Path.GetFullPath(given) : CellBisect.DefaultFile(OpenWorkspace(o).StateDir);
        var json = o.ContainsKey("json");
        if (a[0] == "init") return CellBisectInit(file, o, json);
        var s = CellBisect.Load(file);
        if (s == null) return Fail($"no cell bisect in {file}: start one with concord bisect cell init --cell ID --candidates P1,P2,...");
        switch (a[0])
        {
            case "next":
            {
                var r = CellBisect.Next(s);
                CellBisect.Save(file, s);
                if (r != null && o.TryGetValue("emit-devbench", out var emit) && emit != "true")
                {
                    var path = Path.GetFullPath(emit);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    AtomicFile.WriteAllText(path, CellBisect.Scenario(s, r).ToJsonString(Json.Options));
                    if (!json) Console.WriteLine($"DevBench scenario -> {path}");
                }
                if (json)
                {
                    var j = CellBisect.ToJson(s);
                    if (r != null) j["scenario"] = CellBisect.Scenario(s, r);
                    Console.WriteLine(j.ToJsonString(Json.Options));
                }
                else Console.Write(r != null ? CellBisect.RenderRound(s, r) : CellBisect.Render(s));
                return 0;
            }
            case "record":
            {
                if (s.Done) return Fail($"the cell bisect in {file} is over ({s.Status}): {s.Result?.Say} Start a new one with init --force");
                if (!o.TryGetValue("verdict", out var vt) || !Enum.TryParse<CellBisectVerdict>(vt, ignoreCase: true, out var verdict) || int.TryParse(vt, out _))
                    return Fail("--verdict clean|crash|timeout|aborted: what this round showed");
                var r = CellBisect.Record(s, new CellBisectOutcome(verdict, o.GetValueOrDefault("crash-log"), o.GetValueOrDefault("note")));
                CellBisect.Next(s);
                CellBisect.Save(file, s);
                if (json) Console.WriteLine(CellBisect.ToJson(s).ToJsonString(Json.Options));
                else
                {
                    Console.WriteLine($"round {r.Number}: {r.Verdict} recorded ({r.Active.Count} of {s.Candidates.Count} on)");
                    Console.Write(s.Done ? CellBisect.Render(s) : CellBisect.RenderRound(s, s.Pending!));
                }
                return 0;
            }
            case "abort":
                CellBisect.Abort(s, o.GetValueOrDefault("note"));
                CellBisect.Save(file, s);
                if (json) Console.WriteLine(CellBisect.ToJson(s).ToJsonString(Json.Options));
                else Console.Write(CellBisect.Render(s));
                return 0;
            default:
                if (json) Console.WriteLine(CellBisect.ToJson(s).ToJsonString(Json.Options));
                else Console.Write(CellBisect.Render(s));
                return 0;
        }
    }

    private static int CellBisectInit(string file, Dictionary<string, string> o, bool json)
    {
        if (!o.TryGetValue("cell", out var cellId) || cellId == "true") return Fail("--cell ID: the cell that crashes (WORLD:X,Y, X,Y, or an interior's editor ID)\n" + CellBisectUsage);
        if (CellTarget.Parse(cellId) is not { } target) return Fail($"--cell '{cellId}': WORLD:X,Y (e.g. Tamriel:5,-1), X,Y, or an interior's editor ID or FormID");
        var candidates = new List<string>();
        if (o.TryGetValue("candidates", out var cl) && cl != "true") candidates.AddRange(CellBisect.ParseList(cl));
        if (o.TryGetValue("candidates-file", out var cf) && cf != "true")
        {
            if (!File.Exists(cf)) return Fail($"--candidates-file: no file '{cf}'");
            candidates.AddRange(CellBisect.ParseList(File.ReadAllText(cf)));
        }
        if (!o.ContainsKey("candidates") && !o.ContainsKey("candidates-file"))
            return Fail("--candidates P1,P2,...: the plugins touching the cell, in load order (or --candidates-file FILE, one per line)");
        var existing = CellBisect.Load(file);
        if (existing != null && !existing.Done && !o.ContainsKey("force"))
            return Fail($"{file} holds a cell bisect in progress ({CellBisect.Progress(existing)}): go on with next / record, or start again with --force");
        int? Int(string key)
        {
            if (!o.TryGetValue(key, out var v)) return null;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new ArgumentException($"--{key} '{v}': a whole number");
        }
        try
        {
            target.Name = o.GetValueOrDefault("name") is { } n && n != "true" ? n : null;
            target.Coc = o.GetValueOrDefault("coc") is { } c && c != "true" ? c : null;
            if (Int("soak") is { } soak) target.SoakSeconds = soak;
            if (Int("timeout") is { } to) target.TimeoutSeconds = to;
            var options = new CellBisectOptions
            {
                CleanRepeats = Int("clean-repeats") ?? 1,
                ConfirmFinal = !o.ContainsKey("no-confirm"),
                SkipBaseline = o.ContainsKey("skip-baseline"),
                SkipFloor = o.ContainsKey("skip-floor"),
            };
            var pinned = o.TryGetValue("pinned", out var pl) && pl != "true" ? CellBisect.ParseList(pl) : [];
            var given = o.TryGetValue("masters", out var ml) && ml != "true" ? CellBisect.ParseMasters(ml) : null;
            // --data-dir: each plugin's masters from its own header; --masters adds to them (or stands alone)
            var readNotes = new List<string>();
            Dictionary<string, List<string>>? read = null;
            if (o.TryGetValue("data-dir", out var dd))
            {
                var dirs = dd == "true" ? [] : dd.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Path.GetFullPath).ToList();
                if (dirs.Count == 0) return Fail("--data-dir DIR: the folder holding the plugins (the game's Data, or several separated by ';')");
                if (dirs.FirstOrDefault(d => !Directory.Exists(d)) is { } gone) return Fail($"--data-dir: no folder '{gone}'");
                read = CellBisect.ReadMasters(candidates.Concat(pinned), dirs, readNotes);
                readNotes.Insert(0, $"masters read from the plugin headers in {string.Join(" / ", dirs)}: {read.Count} plugin(s) need another of the list" +
                                    (given != null ? "; --masters added to them" : ""));
            }
            // the list's own bisect: each plugin's masters from the file that wins in the profile, so no master goes off under its patch
            else if (given == null && !o.ContainsKey("state") && Data(OpenWorkspace(o)) is { } data)
            {
                var listed = candidates.Concat(pinned).ToList();
                var won = listed.Select(p => data.Winner(p)?.FullPath).OfType<string>().Select(f => Path.GetDirectoryName(f)!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var gone = listed.Where(p => data.Winner(p) == null).ToList();
                if (gone.Count > 0) return Fail($"not in this profile: {string.Join(", ", gone)}. Write each plugin's file name as MO2 shows it");
                read = CellBisect.ReadMasters(listed, won, readNotes);
            }
            var masters = read != null ? CellBisect.MergeMasters(read, given) : given;
            var s = CellBisect.Init(target, candidates, pinned, masters, options);
            s.Notes.InsertRange(0, readNotes);
            CellBisect.Next(s);
            CellBisect.Save(file, s);
            if (json) Console.WriteLine(CellBisect.ToJson(s).ToJsonString(Json.Options));
            else
            {
                Console.WriteLine($"cell bisect for {target.Describe()}: {s.Candidates.Count} candidate(s), {s.Pinned.Count} pinned -> {file}");
                foreach (var note in s.Notes) Console.WriteLine($"  note: {note}");
                Console.Write(s.Done ? CellBisect.Render(s) : CellBisect.RenderRound(s, s.Pending!));
            }
            return 0;
        }
        catch (ArgumentException e)
        {
            return Fail(e.Message);
        }
    }
}
