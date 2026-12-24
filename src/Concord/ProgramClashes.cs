using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Clash;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

/// <summary>concord clashes [read] | mods | status | decide | fix (lane w022-clash-page; fix: ProgramClashFix.cs): who else changed the records of a mod, field
/// by field, and what it lost. read writes state\record-clashes.summary.json, state\record-clashes\&lt;mod&gt;.jsonl and
/// state\record-clashes.list.json; when nothing changed since, it answers from them. decide keeps the player's answers in
/// decisions\record-clashes.json. MO2, the game and the mods are only read.</summary>
public static partial class Program
{
    // locks of their own: a read beside extract or records is fine, two reads would write the same summary
    private const string ClashReadLock = ".clashes.lock", ClashDecideLock = ".clashes-decide.lock";
    private const int ClashCardsShown = 5, ClashRecordsShown = 3;
    private const string ClashUsage = "clashes [read] [--mod \"A;B\"] [--name RECORD] [--filter look|wanted|harmless|wins|TYPE] [--limit N] [--force] [--json] | " +
        "mods | status | decide fine|later|clear --mod NAME (--card CARD | --record ID [--card CARD]) | " + ClashFixUsage;

    private static int RunClashes(Workspace ws, List<string> pos, Dictionary<string, string> o)
    {
        var verb = pos.Count > 0 ? pos[0].ToLowerInvariant() : "read";
        if (verb == "decide") return ClashesDecide(ws, pos, o);
        if (verb == "fix") return RunClashFix(ws, pos, o);
        if (pos.Count > 1) return Fail($"'{pos[1]}': a mod is named with --mod \"NAME\" - {ClashUsage}");
        return verb switch
        {
            "read" => ClashesRead(ws, o),
            "mods" => ClashesMods(ws, o),
            "status" => ClashesStatus(ws, o),
            _ => Fail($"clashes has no '{pos[0]}' - {ClashUsage}"),
        };
    }

    // ---------------------------------------------------------------- read

    private static int ClashesRead(Workspace ws, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var log = new RunLog { Quiet = json };
        int? limit = null;
        if (o.GetValueOrDefault("limit") is { } lt)
        {
            if (!int.TryParse(lt, out var l) || l < 1) return Fail($"--limit {lt}: give 1 or more");
            limit = l;
        }
        var filter = o.GetValueOrDefault("filter")?.Trim();
        if (filter != null && !Regex.IsMatch(filter, "^(look|wanted|harmless|wins|[A-Za-z0-9_]{4})$", RegexOptions.IgnoreCase))
            return Fail($"--filter {filter}: look, wanted, harmless, wins, or a record type such as NPC_");

        var last = LastClashes(ws);
        var (scan, top) = ClashScan.Take(OpenProfile(ws, new Instance(ws.Config.Instance), log));
        var before = LastClashScan(ws);
        List<string> names;
        if (o.GetValueOrDefault("mod") is { Length: > 0 } asked)
        {
            if (ClashModNames(ws, scan, asked) is not { } found) return 1;
            names = found;
        }
        else
        {
            if (last is not { Mods.Count: > 0 }) return Fail("no mod was read yet - name one: concord clashes --mod \"NAME\"");
            var newest = last.Mods.Max(m => m.Taken);
            names = [.. last.Mods.Where(m => m.Taken == newest).Select(m => m.Mod)];
        }

        var changed = before == null ? "Nothing is known about the list it was read from" : scan.Since(before);
        ClashSummary summary;
        if (last != null && !o.ContainsKey("force") && names.All(n => ClashModIn(last, n) is { } m && File.Exists(Path.Combine(ws.StateDir, m.Rows))) &&
            (changed == null || !o.ContainsKey("mod")))
        {
            summary = last;
            // the page opens with the mods asked for last
            if (o.ContainsKey("mod") && changed == null && !json) summary = ClashesTouch(ws, names) ?? last;
        }
        else
        {
            using var _ = WorkspaceLock.Acquire(ws.Root, LockWait, _ => RunLog.Line("waiting for another read of record clashes to finish"), null, ClashReadLock);
            summary = ClashesNow(ws, scan, top, names, log);
            changed = null;
        }

        var mods = names.Select(n => ClashModIn(summary, n)!).ToList();
        if (o.GetValueOrDefault("name") is { Length: > 0 } record) return ClashesRecord(ws, mods, record.Trim(), limit ?? ClashRecordsShown, json);
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { file = ClashFiles.Summary(ws), summary.Taken, changed, mods, summary.NotChecked, summary.ModGroupProblems }, Json.Options));
            return 0;
        }
        if (changed != null) Console.WriteLine($"This is an older answer. {changed} since. Name the mods with --mod to read again.");
        var decisions = ClashDecisionsOrNone(ws, log);
        foreach (var m in mods) ClashesPrint(ws, m, filter, limit ?? Math.Max(2, ClashCardsShown / mods.Count), decisions);
        foreach (var p in summary.NotChecked.Take(3))
            Console.WriteLine($"not checked: {p.Plugin}{(p.Mod.Length > 0 ? $" ({ClashLayer(p.Mod)})" : "")}: {p.Why}");
        if (summary.NotChecked.Count > 3) Console.WriteLine($"not checked: {summary.NotChecked.Count - 3} more, in the file");
        if (summary.ModGroupProblems.Count > 0) Console.WriteLine($"{summary.ModGroupProblems.Count} ModGroup lines could not be used, first: {summary.ModGroupProblems[0]}");
        Console.WriteLine($"-> {ClashFiles.Summary(ws)}");
        return 0;
    }

    private static ClashModSummary? ClashModIn(ClashSummary s, string mod) => s.Mods.FirstOrDefault(m => m.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase));

    /// <summary>The last answer; a file that cannot be read counts as none (the next read writes it again).</summary>
    private static ClashSummary? LastClashes(Workspace ws)
    {
        try { return ClashReport.ReadSummary(ws); }
        catch (InvalidDataException) { return null; }
    }

    private static ClashScan? LastClashScan(Workspace ws)
    {
        try { return File.Exists(ClashScan.FileFor(ws)) ? Json.Read<ClashScan>(ClashScan.FileFor(ws)) : null; }
        catch (InvalidDataException) { return null; }
    }

    private static ClashDecisions ClashDecisionsOrNone(Workspace ws, RunLog log)
    {
        try { return ClashDecisions.Load(ws); }
        catch (InvalidDataException e) { log.Warn(e.Message); return new ClashDecisions(); }
    }

    private static string ClashLayer(string mod) =>
        mod == VirtualData.GameLayer ? "the base game" : mod == VirtualData.OverwriteLayer ? "MO2's overwrite folder" : mod;

    /// <summary>--mod as the list spells the names: the whole text as one name first (a name may hold a ';'), then A;B. Null
    /// when one is no mod with an active plugin (said on stderr, with the near names).</summary>
    private static List<string>? ClashModNames(Workspace ws, ClashScan scan, string asked)
    {
        var mods = scan.Mods();
        mods.Remove(VirtualData.GameLayer);
        string? Known(string n) => mods.Keys.FirstOrDefault(k => k.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (Known(asked.Trim()) is { } whole) return [whole];
        var found = new List<string>();
        var bad = false;
        foreach (var n in asked.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Known(n) is { } name) { if (!found.Contains(name)) found.Add(name); continue; }
            bad = true;
            if (Directory.Exists(Path.Combine(new Instance(ws.Config.Instance).ModsDir, n)) && n.IndexOfAny(['\\', '/']) < 0 && n.Trim('.').Length > 0)
            {
                Fail($"'{n}' has no plugin that is switched on, so no record of it can clash");
                continue;
            }
            var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var near = mods.Where(m => words.Length > 0 && words.All(w => m.Key.Contains(w, StringComparison.OrdinalIgnoreCase)) || m.Value.Contains(n, StringComparer.OrdinalIgnoreCase))
                .Select(m => m.Key).OrderBy(k => !k.StartsWith(n, StringComparison.OrdinalIgnoreCase)).ThenBy(k => k.Length).Take(5).ToList();
            Fail($"'{n}' is not an enabled mod with a plugin" + (near.Count > 0 ? $" - did you mean: {string.Join(" | ", near)}" : " - 'concord clashes mods' lists them"));
        }
        if (!bad && found.Count == 0) Fail("--mod names no mod");
        return bad || found.Count == 0 ? null : found;
    }

    /// <summary>Marks the mods as asked for now, when the answer is still the one read before.</summary>
    private static ClashSummary? ClashesTouch(Workspace ws, List<string> names)
    {
        using var _ = WorkspaceLock.Acquire(ws.Root, LockWait, _ => RunLog.Line("waiting for another read of record clashes to finish"), null, ClashReadLock);
        if (LastClashes(ws) is not { } s || names.Any(n => ClashModIn(s, n) == null)) return null;
        var now = DateTime.Now.ToString("s");
        foreach (var n in names) ClashModIn(s, n)!.Taken = now;
        ClashReport.WriteSummary(ws, s);
        return s;
    }

    /// <summary>What the index needs of the virtual Data folder. A method of its own, so the folder is let go before the index opens.</summary>
    private static List<ClashIndex.Active> ClashPlugins(Workspace ws, RunLog log)
    {
        var profile = OpenProfile(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
        log.Info("record clashes: looking through the list");
        // the patch of the player's own choices is no other mod: the list is judged as it is without it
        return [.. ClashIndex.ActivePlugins(profile, VirtualData.Build(profile, new RunLog { Quiet = true })).Where(a => !ClashPatch.IsOurs(a.Name))];
    }

    /// <summary>Reads the list and judges the mods. Mods read earlier stay in the summary while the list is the same one.</summary>
    private static ClashSummary ClashesNow(Workspace ws, ClashScan scan, VirtualData top, List<string> names, RunLog log)
    {
        var active = ClashPlugins(ws, log);
        using var index = ClashIndex.Open(ws, active, HashCache.Load(ws), log);
        foreach (var w in index.Warnings) log.Warn(w);
        var groups = ModGroups.Read(index.Plugins, ModGroups.Files(index.Plugins, top));
        var rules = new ClashRules(index, groups);
        var lookup = ClashDecisionsOrNone(ws, log).Lookup();
        var taken = DateTime.Now.ToString("s");
        var mods = new List<ClashModSummary>();
        var problems = new List<ClashProblem>();
        foreach (var name in names)
        {
            log.Info($"record clashes: {name} ({mods.Count + 1}/{names.Count})");
            var judged = rules.Judge(name, index.Chains.SharedBy(index.PluginsOf(name)));
            var m = ClashReport.Summarize(index, judged, lookup);
            m.Taken = taken;
            ClashReport.WriteRows(ws, m, judged.Rows);
            problems.AddRange(judged.NotChecked);
            mods.Add(m);
        }
        problems.AddRange(index.NotChecked);
        var earlier = LastClashes(ws);
        var same = earlier?.ListKey == index.ListKey && LastClashScan(ws)?.Others.SequenceEqual(scan.Others) == true;
        if (same)
        {
            mods.AddRange(earlier!.Mods.Where(m => !names.Contains(m.Mod, StringComparer.OrdinalIgnoreCase)));
            problems.AddRange(earlier.NotChecked);
        }
        var summary = new ClashSummary
        {
            Taken = taken, Profile = ws.Config.Profile, RuleVersion = ClashRules.Version,
            Plugins = index.Plugins.Count, Records = index.Records, Different = index.Chains.Different,
            Shared = index.Chains.Count, SharedByThree = index.Chains.SharedByThree, ListKey = index.ListKey,
            Mods = mods,
            // one line per plugin and reason: a plugin's unread records are counted again for every mod
            NotChecked = [.. problems.GroupBy(p => (p.Plugin.ToLowerInvariant(), Whole: p.Records == null)).Select(g => g.MaxBy(p => p.Records ?? 0)!)],
            ModGroupProblems = [.. groups.Problems],
        };
        ClashReport.WriteSummary(ws, summary);
        Json.Write(ClashScan.FileFor(ws), scan);
        // the row files of mods the summary no longer names
        var keep = mods.Select(m => Path.GetFileName(m.Rows)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(ClashFiles.RowsDir(ws), "*.jsonl").Where(f => !keep.Contains(Path.GetFileName(f))).ToList())
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return summary;
    }

    // ---------------------------------------------------------------- the answer as text

    private static void ClashesPrint(Workspace ws, ClashModSummary m, string? filter, int limit, ClashDecisions decisions)
    {
        var l = m.Loses;
        Console.WriteLine($"{m.Mod}: loses {l.Look + l.Wanted + l.Harmless:N0} of {m.Shared:N0} shared records. {l.Look:N0} look, " +
                          $"{l.Wanted:N0} wanted ({l.WantedKnown:N0} known patch or tool, {l.WantedBoth:N0} both changed), {l.Harmless:N0} harmless.");
        var word = filter?.ToLowerInvariant();
        var cards = m.Cards.Where(c => word switch
        {
            null or "look" => c.Side == ClashSide.Loses && c.Verdict == ClashVerdict.Look,
            "wanted" => c.Side == ClashSide.Loses && c.Verdict == ClashVerdict.Wanted,
            "harmless" => c.Side == ClashSide.Loses && c.Verdict == ClashVerdict.Harmless,
            "wins" => c.Side == ClashSide.Wins && c.Verdict == ClashVerdict.Look,
            _ => c.Type.Equals(filter, StringComparison.OrdinalIgnoreCase),
        }).ToList();
        var answered = ClashesAnswered(ws, m, decisions);
        foreach (var c in cards.Take(limit))
        {
            var ids = string.Join(", ", c.Examples.Take(3).Select(e => e.Split(':')[0]));
            var said = answered.GetValueOrDefault(c.Id);
            Console.WriteLine($"{(c.Side == ClashSide.Wins ? "WINS " : "")}{c.Verdict.ToString().ToUpperInvariant()}  {c.Plugin}  {c.Type} {c.Records:N0}  {ClashWhy(c.Why)} ({ids}{(c.Records > 3 ? " ..." : "")})" +
                              (said > 0 ? $" [answered: {said:N0}]" : ""));
        }
        if (cards.Count > limit) Console.WriteLine($"... {cards.Count - limit:N0} more {(cards.Count - limit == 1 ? "card" : "cards")} (--limit)");
        if (cards.Count == 0) Console.WriteLine(word is null or "look" ? "Nothing to look at." : $"Nothing under {filter}.");
        if (word == null && m.Wins.Look > 0) Console.WriteLine($"It changes {m.Wins.Look:N0} {(m.Wins.Look == 1 ? "record" : "records")} of other mods worth a look (--filter wins).");
        Console.WriteLine($"every record: state\\{m.Rows.Replace('/', '\\')}");
    }

    /// <summary>The reason without the list of fields after it.</summary>
    private static string ClashWhy(string why)
    {
        var at = why.IndexOf(" It is about: ", StringComparison.Ordinal);
        if (at < 0) at = why.IndexOf(" Also: ", StringComparison.Ordinal);
        return at < 0 ? why : why[..at];
    }

    /// <summary>Card id -> how many of its records have an answer that still counts.</summary>
    private static Dictionary<string, int> ClashesAnswered(Workspace ws, ClashModSummary m, ClashDecisions decisions)
    {
        if (!decisions.Items.Any(i => i.Id.StartsWith(m.Mod + "|", StringComparison.OrdinalIgnoreCase))) return [];
        var of = decisions.Lookup();
        return ClashReport.ReadRows(ws, m.Mod).Where(r => of(ClashReport.DecisionId(m.Mod, r))?.Fingerprint == r.Fingerprint)
            .GroupBy(r => r.Card, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>--name: one record by its id ("0354EE", "0354EE:Skyrim.esm", xEdit's 8 digits), editor id or name.</summary>
    private static int ClashesRecord(Workspace ws, List<ClashModSummary> mods, string name, int limit, bool json)
    {
        bool Exact(ClashRow r) => r.Id.Equals(name, StringComparison.OrdinalIgnoreCase) || r.FormId.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            r.Id.Split(':')[0].Equals(name, StringComparison.OrdinalIgnoreCase) || string.Equals(r.EditorId, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase);
        bool Holds(ClashRow r) => r.EditorId?.Contains(name, StringComparison.OrdinalIgnoreCase) == true || r.Name?.Contains(name, StringComparison.OrdinalIgnoreCase) == true;
        var all = mods.SelectMany(m => ClashReport.ReadRows(ws, m.Mod).Select(r => (m.Mod, Row: r))).ToList();
        var found = all.Where(r => Exact(r.Row)).ToList();
        if (found.Count == 0) found = all.Where(r => Holds(r.Row)).ToList();
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { count = found.Count, records = found.Take(limit).Select(f => new { mod = f.Mod, f.Row }) }, Json.Options));
            return 0;
        }
        if (found.Count == 0)
        {
            Console.WriteLine($"no clash on '{name}' in {string.Join(", ", mods.Select(m => m.Mod))}: no other plugin has the record, or its values are the same");
            return 0;
        }
        foreach (var (mod, r) in found.Take(limit))
        {
            Console.WriteLine($"{r.Id}  {r.Type}  {string.Join("  ", new[] { r.EditorId, r.Name }.OfType<string>().Where(s => s.Length > 0))}".TrimEnd());
            Console.WriteLine($"  {mod} {(r.Side == ClashSide.Loses ? "loses" : $"wins over {ClashLayer(r.OtherMod ?? "")}")}, {r.Verdict.ToString().ToLowerInvariant()}; the game uses {r.Winner}");
            Console.WriteLine($"  every plugin: {string.Join(" > ", r.Chain)}");
            foreach (var f in r.Fields)
                Console.WriteLine($"  {f.Label}: before {ClashValue(f.Before)} | {(r.Side == ClashSide.Loses ? "mine" : "theirs")} {ClashValue(f.Mine)} | now {ClashValue(f.Now)} ({f.By}). {f.Why}");
        }
        if (found.Count > limit) Console.WriteLine($"... {found.Count - limit:N0} more (--limit)");
        return 0;
    }

    private static string ClashValue(string v) => v.Length == 0 ? "-" : v.Length > 120 ? v[..117] + "..." : v;

    // ---------------------------------------------------------------- mods, status

    private static int ClashesMods(Workspace ws, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var (scan, _) = ClashScan.Take(OpenProfile(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = json }));
        var mods = scan.Mods().Where(m => m.Key != VirtualData.GameLayer).OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
            .Select(m => new { mod = m.Key, plugins = m.Value }).ToList();
        if (json) { Console.WriteLine(Json.Serialize(new { mods })); return 0; }   // one line: the window gets every line as a message
        foreach (var m in mods) Console.WriteLine($"{m.mod}: {string.Join(", ", m.plugins)}");
        Console.WriteLine($"{mods.Count:N0} mods with an active plugin");
        return 0;
    }

    private static int ClashesStatus(Workspace ws, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var last = LastClashes(ws);
        var (patch, waiting, extra) = ClashPatchState(ws);
        string? why = null;
        var on = false;
        if (last != null || patch != null)
        {
            var (scan, _) = ClashScan.Take(OpenProfile(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = json }));
            on = patch != null && scan.Ours.Contains(patch.Plugin);
            if (last != null) why = LastClashScan(ws) is { } before ? scan.Since(before) : "Nothing is known about the list it was read from";
        }
        var running = new List<string>();
        if (Runs("ModOrganizer")) running.Add("Mod Organizer 2");
        if (Runs("SkyrimSE", "SkyrimVR")) running.Add("Skyrim");
        if (Runs("SSEEdit", "SSEEdit64", "xEdit", "xEdit64")) running.Add("xEdit");
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ready = last != null, changed = why != null, why = why ?? "", running, taken = last?.Taken,
                patch = patch == null ? null : new { patch.Id, patch.When, patch.Plugin, mod = Path.GetFileName(patch.ModDir), on, patch.Records, patch.Edits,
                    can_undo = XfixWrite.Undoable(patch, ws.StateDir).Ok, why = XfixWrite.Undoable(patch, ws.StateDir).Why,
                    notes = File.Exists(ClashPatch.NotesFile(ws.StateDir, patch.Id)) ? Json.Read<List<string>>(ClashPatch.NotesFile(ws.StateDir, patch.Id)) ?? [] : [] },
                waiting, extra,
            }, Json.Options));
            return 0;
        }
        Console.WriteLine(last == null ? "record clashes: no mod was read yet - concord clashes --mod \"NAME\""
            : $"record clashes: read {last.Taken}, {last.Mods.Count} mods: {string.Join(", ", last.Mods.Take(10).Select(m => m.Mod))}{(last.Mods.Count > 10 ? " ..." : "")}");
        if (last != null) Console.WriteLine(why == null ? "the list is the same since" : $"{why} since: read again");
        if (patch != null) Console.WriteLine($"your choices: {patch.Plugin}, {patch.Records:N0} {(patch.Records == 1 ? "record" : "records")}, written {patch.When}{(on ? "" : ", not turned on in Mod Organizer 2 yet")} (undo: concord xfix undo {patch.Id} --apply)");
        if (waiting + extra > 0) Console.WriteLine("the patch and your answers differ: " + string.Join(", ", new[]
            { waiting > 0 ? $"{waiting:N0} not in it yet" : null, extra > 0 ? $"{extra:N0} in it that you took back" : null }.OfType<string>()) + " - concord clashes fix makes it anew");
        if (running.Count > 0) Console.WriteLine($"running: {string.Join(", ", running)}");
        return 0;

        static bool Runs(params string[] programs) => programs.Any(p => Process.GetProcessesByName(p).Length > 0);
    }

    /// <summary>The patch in place, how many answers "mine" it does not hold, and how many it holds that were taken back
    /// (an undo gives the files back, not the answers).</summary>
    private static (XfixWriteSession? Patch, int Waiting, int Extra) ClashPatchState(Workspace ws)
    {
        var patch = ClashPatch.InPlace(ws.StateDir);
        var mine = ClashDecisionsOrNone(ws, new RunLog { Quiet = true }).Items.Where(i => i.Value == ClashDecisions.Mine).Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (patch == null) return (null, mine.Count, 0);
        var file = ClashPatch.AnswersFile(ws.StateDir, patch.Id);
        if (!File.Exists(file)) return (patch, 0, 0);
        var held = Json.Read<List<string>>(file) ?? [];
        return (patch, mine.Count(i => !held.Contains(i, StringComparer.OrdinalIgnoreCase)), held.Count(i => !mine.Contains(i)));
    }

    // ---------------------------------------------------------------- decide

    private static int ClashesDecide(Workspace ws, List<string> pos, Dictionary<string, string> o)
    {
        var value = pos.Count > 1 ? pos[1].ToLowerInvariant() : "";
        if (value == ClashDecisions.Mine) return Fail("to put your mod's values back, use: " + ClashFixUsage);
        if (pos.Count != 2 || value is not (ClashDecisions.Fine or ClashDecisions.Later or "clear")) return Fail(ClashUsage);
        if (o.GetValueOrDefault("mod") is not { Length: > 0 } mod) return Fail("name the mod: --mod \"NAME\"");
        string? card = o.GetValueOrDefault("card"), record = o.GetValueOrDefault("record");
        if (string.IsNullOrEmpty(card) && string.IsNullOrEmpty(record)) return Fail("name the card or the record: --card CARD or --record ID");
        if (LastClashes(ws) is not { } last || ClashModIn(last, mod) is not { } m) return Fail($"'{mod}' was not read yet: concord clashes --mod \"{mod}\"");
        using var _ = WorkspaceLock.Acquire(ws.Root, LockWait, null, null, ClashDecideLock);
        var rows = ClashReport.ReadRows(ws, m.Mod)
            .Where(r => (string.IsNullOrEmpty(card) || r.Card.Equals(card, StringComparison.OrdinalIgnoreCase)) &&
                        (string.IsNullOrEmpty(record) || r.Id.Equals(record, StringComparison.OrdinalIgnoreCase))).ToList();
        if (rows.Count == 0) return Fail($"{m.Mod} has no {(string.IsNullOrEmpty(record) ? $"card '{card}'" : $"record '{record}'")} in the last read; read it again");
        var decisions = ClashDecisions.Load(ws);
        // a record put back is in the patch: only fix --drop takes it out of both
        var mine = decisions.Items.Where(i => i.Value == ClashDecisions.Mine).Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var back = rows.RemoveAll(r => mine.Contains(ClashReport.DecisionId(m.Mod, r)));
        if (rows.Count == 0) return Fail($"you put {(back == 1 ? "this record" : $"these {back:N0} records")} back, and the patch holds {(back == 1 ? "it" : "them")}. Take that back first: concord clashes fix --drop, with the same --mod, --card and --record");
        if (back > 0) Console.WriteLine($"record clashes: {back:N0} {(back == 1 ? "record" : "records")} you put back left as {(back == 1 ? "it is" : "they are")} (concord clashes fix --drop takes that back)");
        if (value == "clear")
        {
            var gone = decisions.Clear(m.Mod, rows);
            if (gone > 0) decisions.Save(ws);
            Console.WriteLine($"record clashes: {gone:N0} {(gone == 1 ? "answer" : "answers")} taken back");
        }
        else
        {
            decisions.Set(m.Mod, rows, value);
            decisions.Save(ws);
            Console.WriteLine($"record clashes: {rows.Count:N0} {(rows.Count == 1 ? "record" : "records")} answered '{(value == ClashDecisions.Fine ? "this is fine" : "ask me later")}'");
        }
        Console.WriteLine($"-> {ClashDecisions.FileFor(ws)}");
        return 0;
    }
}
