using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>The diagnosis commands of the first new-tool batch (18 Dec): ledger, bisect, hooks, session, saves.</summary>
public static partial class Program
{
    private static string MyGames(Dictionary<string, string> o, Instance? inst = null) => o.GetValueOrDefault("my-games") ?? GameLogs.DefaultMyGames(inst);

    /// <summary>The workspace's MO2 instance, for which edition's logs to read; null when it is gone: the logs are read all the same.</summary>
    private static Instance? InstanceOrNull(Workspace? ws)
    {
        try { return ws == null ? null : new Instance(ws.Config.Instance); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>The user's own script prefix and its label (a private rules pack's own_prefix / own_label; none = not grouped).</summary>
    private static string? OwnPrefix => PrivatePack.Setting("own_prefix");
    private static string? OwnLabel => PrivatePack.Setting("own_label") ?? OwnPrefix?.ToUpperInvariant();

    /// <summary>The StorageUtil key families a save / co-save answer splits out: --families, else a private pack's
    /// storage_families, else none (every key under its own first part).</summary>
    private static List<string> Families(Dictionary<string, string> o) =>
        (o.GetValueOrDefault("families") ?? PrivatePack.Setting("storage_families") ?? "")
        .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToLowerInvariant()).ToList();

    /// <summary>A time ("HH:mm" today, "yyyy-MM-dd HH:mm", "yyyy-MM-dd") or a session ("1" newest, "2", an id
    /// 2026-12-18_09-58): (time, the session or null). For a session, the time is its launch.</summary>
    private static (DateTime? Time, GameSession? Session) TimeOrSession(string text, List<GameSession> sessions)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{1,2}$|^\d{4}-\d\d-\d\d_\d\d-\d\d$") &&
            SessionReport.Pick(sessions, text) is { } s) return (s.Start, s);
        return (SessionReport.When(text, DateTime.Now), null);
    }

    /// <summary>concord ledger record | import | show | since T | between T1 T2 - the change ledger (append-only
    /// ledger\changes.jsonl in the workspace). -> state\ledger.md for show / since / between.</summary>
    private static int RunLedger(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var file = Ledger.FileFor(ws.Root);
        var sub = a.Count > 0 ? a[0] : "show";
        List<string> Split(string? s) => s == null ? [] : s.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        switch (sub)
        {
            case "record":
            {
                if (!o.TryGetValue("kind", out var kind) || !o.TryGetValue("what", out var what))
                    return Fail("usage: concord ledger record --kind deploy|update|setting|mo2|revert|save-clean|tool|patch --what TEXT [--files \"A;B\"] [--old \"SHA;SHA\"] [--why TEXT] [--source user|reviewer|lead] [--backup PATH] [--when TIME]");
                var when = o.TryGetValue("when", out var w) ? SessionReport.When(w, DateTime.Now) : DateTime.Now;
                if (when == null) return Fail($"--when '{w}': use HH:mm, yyyy-MM-dd HH:mm or yyyy-MM-dd");
                var e = Ledger.Make(kind, what, when.Value, Split(o.GetValueOrDefault("files")), Split(o.GetValueOrDefault("old")).Cast<string?>().ToList(),
                    o.GetValueOrDefault("why"), o.GetValueOrDefault("source") ?? "user", o.GetValueOrDefault("backup"));
                var missing = e.Files.Where(f => f.New == null).Select(f => f.Path).ToList();
                var added = Ledger.Append(file, [e]);
                Console.WriteLine(added.Count > 0 ? $"recorded {e.Id}: {Ledger.Short(e)}" : $"already in the ledger: {e.Id}");
                if (missing.Count > 0) Console.WriteLine($"  NOTE: no file at {string.Join(", ", missing)} - its new sha256 is unknown");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            case "import":
            {
                DateTime? since = null;
                if (o.TryGetValue("since", out var s) && (since = SessionReport.When(s, DateTime.Now)) == null) return Fail($"--since '{s}': use yyyy-MM-dd [HH:mm]");
                var notes = Split(o.GetValueOrDefault("notes"));
                if (notes.Count == 0 && !o.ContainsKey("mo2") && !o.ContainsKey("backups"))
                    return Fail("usage: concord ledger import [--notes \"FILE;FILE\"] [--mo2] [--backups DIR] [--since TIME] [--year N]");
                var all = new List<LedgerEntry>();
                foreach (var n in notes)
                {
                    if (!File.Exists(n)) return Fail($"no notes file {n}");
                    var year = o.TryGetValue("year", out var y) && int.TryParse(y, out var yy) ? yy : File.GetLastWriteTime(n).Year;
                    var got = Ledger.ImportNotes(n, year, since);
                    Console.WriteLine($"  notes {Path.GetFileName(n)}: {got.Count} change line(s)");
                    all.AddRange(got);
                }
                if (o.ContainsKey("mo2"))
                {
                    var profile = ws.OpenProfile(new Instance(ws.Config.Instance));
                    var got = Ledger.ImportMo2(profile.Path, since);
                    Console.WriteLine($"  MO2 profile {ws.Config.Profile}: {got.Count} modlist change(s) / backup point(s)");
                    all.AddRange(got);
                }
                if (o.TryGetValue("backups", out var bdir))
                {
                    if (!Directory.Exists(bdir)) return Fail($"no folder {bdir}");
                    var got = Ledger.ImportBackups(bdir, since);
                    Console.WriteLine($"  backups {bdir}: {got.Count} backup point(s)");
                    all.AddRange(got);
                }
                if (o.ContainsKey("dry-run"))
                {
                    var have = Ledger.Read(file).Select(e => e.Id).ToHashSet();
                    var fresh = all.Where(e => !have.Contains(e.Id)).OrderBy(e => e.When, StringComparer.Ordinal).ToList();
                    var preview = Path.Combine(ws.StateDir, "ledger-import.md");
                    Concord.Core.Util.AtomicFile.WriteAllText(preview, Ledger.Render(fresh, $"Ledger import preview: {fresh.Count} new (nothing written)"));
                    Console.WriteLine($"ledger import --dry-run: {fresh.Count} new of {all.Count}; nothing written -> {preview}");
                    return 0;
                }
                var added = Ledger.Append(file, all);
                Console.WriteLine($"ledger import: {added.Count} new of {all.Count} ({all.Count - added.Count} already in the ledger)");
                foreach (var g in added.GroupBy(e => e.Kind)) Console.WriteLine($"  {g.Key}: {g.Count()}");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            case "repair":
            {
                // entries an older importer damaged: the notes read again with today's parser; where an entry's text or files
                // differ, a correcting entry is appended (the ledger is never rewritten)
                var notes = Split(o.GetValueOrDefault("notes"));
                if (notes.Count == 0) return Fail("usage: concord ledger repair --notes \"FILE;FILE\" [--year N] [--dry-run]  (the notes the entries were imported from)");
                var have = Ledger.Read(file);
                var fixes = new List<LedgerEntry>();
                foreach (var n in notes)
                {
                    if (!File.Exists(n)) return Fail($"no notes file {n}");
                    var year = o.TryGetValue("year", out var y) && int.TryParse(y, out var yy) ? yy : File.GetLastWriteTime(n).Year;
                    fixes.AddRange(Ledger.Repairs(have, Ledger.ImportNotes(n, year)));
                }
                var md = Path.Combine(ws.StateDir, "ledger-repair.md");
                Concord.Core.Util.AtomicFile.WriteAllText(md, Ledger.Render(fixes, $"Ledger repair: {fixes.Count} correction(s){(o.ContainsKey("dry-run") ? " (nothing written)" : "")}"));
                var added = o.ContainsKey("dry-run") ? fixes : Ledger.Append(file, fixes);
                Console.WriteLine(fixes.Count == 0 ? "ledger repair: every imported entry matches its notes line; nothing to correct"
                    : $"ledger repair: {added.Count} correcting entr{(added.Count == 1 ? "y" : "ies")} {(o.ContainsKey("dry-run") ? "would be appended (--dry-run)" : "appended")}");
                foreach (var e in fixes.Take(10)) Console.WriteLine($"  {e.Corrects} -> {Ledger.Short(e)}");
                Console.WriteLine($"-> {md}");
                return 0;
            }
            case "show" or "since" or "between":
            {
                var problems = new List<string>();
                var all = Ledger.Read(file, problems);
                var sessions = SessionReport.Sessions(MyGames(o, InstanceOrNull(ws)));
                DateTime? from = null, to = null;
                if (sub == "since")
                {
                    if (a.Count < 2) return Fail("usage: concord ledger since TIME|SESSION  (yesterday, HH:mm, yyyy-MM-dd [HH:mm], or a session: 1 = newest, an id from 'concord session --list')");
                    if (TimeOrSession(a[1], sessions).Time is not { } t)
                        return Fail($"'{a[1]}' is not a time or session: use yesterday, HH:mm, yyyy-MM-dd [HH:mm], or a session (1 = newest, an id from 'concord session --list')");
                    from = t;
                }
                else if (sub == "between")
                {
                    if (a.Count < 3) return Fail("usage: concord ledger between TIME|SESSION TIME|SESSION");
                    var (t1, s1) = TimeOrSession(a[1], sessions);
                    var (t2, _) = TimeOrSession(a[2], sessions);
                    if (t1 == null || t2 == null) return Fail("a time: HH:mm, yyyy-MM-dd HH:mm, yyyy-MM-dd or a session id / number");
                    // from a session: after it ended
                    from = s1?.End ?? t1;
                    to = t2;
                }
                var list = sub == "show" ? all.OrderBy(e => e.When, StringComparer.Ordinal).TakeLast(30).ToList() : Ledger.Between(all, from, to);
                var md = Path.Combine(ws.StateDir, "ledger.md");
                Concord.Core.Util.AtomicFile.WriteAllText(md, Ledger.Render(list, sub == "show" ? "Ledger: the last 30 changes" : $"Ledger: {from:yyyy-MM-dd HH:mm} .. {(to != null ? to.Value.ToString("yyyy-MM-dd HH:mm") : "now")}"));
                Console.WriteLine($"{list.Count} change(s){(from != null ? $" from {from:yyyy-MM-dd HH:mm}" : "")}{(to != null ? $" to {to:yyyy-MM-dd HH:mm}" : "")} of {all.Count} in the ledger");
                if (list.Count == 0) Console.WriteLine("  The ledger has only what Concord wrote, or was told to note.");
                foreach (var p in problems) Console.WriteLine("  NOTE: " + p);
                foreach (var e in list.TakeLast(25)) Console.WriteLine("  " + Ledger.Short(e));
                if (list.Count > 25) Console.WriteLine($"  ... {list.Count - 25} earlier in the file");
                Console.WriteLine($"-> {md}");
                return 0;
            }
            case "mark-good":
            {
                // the lists as they are now, kept beside the mark, so since-good compares exactly from here
                string? profileDir = null;
                try { profileDir = ws.OpenProfile(new Instance(ws.Config.Instance)).Path; }
                catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException) { }
                var newest = SessionReport.Sessions(MyGames(o, InstanceOrNull(ws))).LastOrDefault();
                var m = SinceGood.Mark(ws.Root, o.GetValueOrDefault("note"), DateTime.Now, profileDir, newest?.Id, o.GetValueOrDefault("source") ?? "user");
                Console.WriteLine($"marked good: {m.Id} at {m.When.Replace('T', ' ')}{(m.Note != null ? $" ({m.Note})" : "")}");
                Console.WriteLine(m.Snapshot != null ? $"  the profile's lists kept in {m.Snapshot}" : "  no MO2 profile found: no copy of the lists kept (since-good then reads the ledger only)");
                Console.WriteLine($"-> {SinceGood.MarksFile(ws.Root)}");
                return 0;
            }
            case "since-good":
            {
                // reads only: the ledger, the good marks, the game's session and crash logs and the profile's lists
                var problems = new List<string>();
                string? profileDir = null;
                try { profileDir = ws.OpenProfile(new Instance(ws.Config.Instance)).Path; }
                catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException) { }
                var myGames = MyGames(o, InstanceOrNull(ws));
                var input = new SinceGoodInput
                {
                    Entries = Ledger.Read(file, problems), Marks = SinceGood.ReadMarks(SinceGood.MarksFile(ws.Root), problems),
                    Sessions = SessionReport.Sessions(myGames), Crashes = CrashLogs.Read(o.GetValueOrDefault("dir") ?? Path.Combine(myGames, "SKSE")),
                    ProfileDir = profileDir, Since = o.GetValueOrDefault("since"), Now = DateTime.Now,
                };
                SinceGoodReport r;
                try { r = SinceGood.Analyze(input); }
                catch (InvalidOperationException e) { return Fail("--since: " + e.Message); }
                r.Notes.AddRange(problems);
                if (o.ContainsKey("json")) Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options));
                else Console.Write(SinceGood.Render(r));
                return 0;
            }
            default:
                return Fail($"unknown: concord ledger {sub} - use record | import [--dry-run] | repair --notes FILE | show | since TIME | between TIME TIME | since-good [--since REF] [--json] | mark-good [--note TEXT]");
        }
    }

    /// <summary>concord bisect --good SESSION|TIME --bad SESSION|TIME [--symptom WORDS]: the ledger's changes between the two,
    /// ranked against the bad session's symptom, with halving steps. -> state\bisect.md, bisect.json</summary>
    private static int RunBisect(Workspace ws, Dictionary<string, string> o)
    {
        if (!o.TryGetValue("good", out var good) || !o.TryGetValue("bad", out var bad))
            return Fail("usage: concord bisect --good SESSION|TIME --bad SESSION|TIME [--symptom WORDS]  (SESSION: 1 = newest, 2, or an id like 2026-12-18_09-58; 'concord session --list')");
        var myGames = MyGames(o, InstanceOrNull(ws));
        var sessions = SessionReport.Sessions(myGames);
        var (gt, gs) = TimeOrSession(good, sessions);
        var (bt, bs) = TimeOrSession(bad, sessions);
        if (gt == null || bt == null) return Fail("--good / --bad: a session (1, 2, an id) or a time (HH:mm, yyyy-MM-dd HH:mm)");
        var from = gs?.End ?? gt.Value;
        var to = bt.Value;
        if (to <= from) return Fail($"the bad one ({to:yyyy-MM-dd HH:mm}) is not after the good one ({from:yyyy-MM-dd HH:mm})");
        var r = new BisectReport { Good = gs?.Id ?? $"{gt:yyyy-MM-dd HH:mm}", Bad = bs?.Id ?? $"{bt:yyyy-MM-dd HH:mm}", From = $"{from:yyyy-MM-dd HH:mm}", To = $"{to:yyyy-MM-dd HH:mm}" };
        var rules = SessionRules.Load(ws.AnswersDir);
        var verdicts = (Json.Read<CrashVerdictFile>(CrashLogs.VerdictFile(ws)) ?? new()).Verdicts;
        SessionSummary? badSum = null;
        SessionDiff? diff = null;
        if (bs != null)
        {
            badSum = SessionReport.Summarize(myGames, bs, null, null, rules, verdicts, skyrimNet: false, OwnPrefix);
            if (gs?.Papyrus != null) diff = SessionReport.Diff(badSum, SessionReport.Summarize(myGames, gs, null, null, rules, verdicts, skyrimNet: false, OwnPrefix), rules);
        }
        else r.Notes.Add("the bad side is a time, not a session: no crash / log symptom read (give --symptom, or a session id)");
        var hooks = Json.Read<HookReport>(Path.Combine(ws.StateDir, "hooks.json"));
        var terms = Bisect.Symptom(badSum, diff, hooks, o.TryGetValue("symptom", out var words) ? [words] : []);
        r.Symptom = terms.Select(t => $"{t.Kind} {t.Text} (weight {t.Weight}, {t.From})").ToList();
        var problems = new List<string>();
        var changes = Ledger.Between(Ledger.Read(Ledger.FileFor(ws.Root), problems), from, to);
        r.Notes.AddRange(problems);
        if (!File.Exists(Ledger.FileFor(ws.Root))) r.Notes.Add("the ledger is empty, it has only what Concord wrote: 'concord ledger import --mo2 --notes FILE' fills it from MO2's backups and change notes");
        r.Rows = Bisect.Rank(changes, terms, to);
        r.Steps = Bisect.Steps(r.Rows);
        var md = Path.Combine(ws.StateDir, "bisect.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, Bisect.Render(r));
        Json.Write(Path.Combine(ws.StateDir, "bisect.json"), r);
        Console.WriteLine(Bisect.Summary(r));
        foreach (var n in r.Notes) Console.WriteLine("  NOTE: " + n);
        foreach (var row in r.Rows.Take(8))
            Console.WriteLine($"  {row.Score,5:0.0}  {Ledger.Short(row.Entry)}{(row.Reasons.Count > 0 ? " - " + string.Join("; ", row.Reasons.Take(2)) : "")}");
        foreach (var s in r.Steps.Take(3)) Console.WriteLine("  " + (s.Length > 260 ? s[..260] + "..." : s));
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>concord hooks [--id N] [--dll NAME] [--since TIME]: the hook map of the list's SKSE plugins against the
    /// game's Address Library, and the patch lines of their logs since the last launch. -> state\hooks.md, hooks.json</summary>
    private static int RunHooks(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var vdata = VirtualData.Build(profile, new RunLog { Quiet = true });
        var (runtime, _) = Concord.Core.Deps.SkseDlls.Versions(inst);
        var dlls = vdata.Files.Where(kv => kv.Key.StartsWith("skse/plugins/", StringComparison.Ordinal) && kv.Key.EndsWith(".dll", StringComparison.Ordinal) &&
                                           kv.Key.Count(c => c == '/') == 2 && kv.Value.Count > 0 && kv.Value[^1].Loose)
            .Select(kv => (Path.GetFileName(kv.Value[^1].FullPath), kv.Value[^1].Layer, kv.Value[^1].FullPath)).ToList();
        AddressLibrary? lib = null;
        string? libName = null;
        if (runtime != null && vdata.Winner("skse/plugins/" + AddressLibrary.FileName(runtime)) is { } w)
        {
            lib = AddressLibrary.Read(w.FullPath);
            libName = $"{Path.GetFileName(w.FullPath)} ({w.Layer}, {lib.Count:N0} ids)";
        }
        var myGames = MyGames(o, inst);
        DateTime? since;
        if (o.TryGetValue("since", out var s))
        {
            since = SessionReport.When(s, DateTime.Now);
            if (since == null) return Fail($"--since '{s}': use HH:mm or yyyy-MM-dd HH:mm");
        }
        else
        {
            var skseLog = GameLogs.SkseLog(myGames, inst.IsVr)
                ?? Path.Combine(myGames, "SKSE", inst.IsVr ? "sksevr.log" : "skse64.log");
            since = SessionReport.Sessions(myGames).LastOrDefault()?.Start ?? File.GetLastWriteTime(skseLog).AddMinutes(-30);
        }
        var r = HookMap.Build(dlls, lib, libName, runtime, Path.Combine(myGames, "SKSE"), since, Path.Combine(ws.CacheDir, "hook-scan.json"));
        ulong? onlyId = o.TryGetValue("id", out var idText) && ulong.TryParse(idText, out var id) ? id : null;
        var onlyDll = o.GetValueOrDefault("dll");
        // the full map keeps hooks.md / hooks.json; a filtered view (--id / --dll) gets its own file and never replaces them
        var filtered = onlyId != null || onlyDll != null;
        if (!filtered) Json.Write(Path.Combine(ws.StateDir, "hooks.json"), r);
        var md = Path.Combine(ws.StateDir, filtered ? $"hooks-{(onlyId != null ? "id" + onlyId : Slug(onlyDll!))}.md" : "hooks.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, HookMap.Render(r, onlyId, onlyDll));
        Console.WriteLine(HookMap.Summary(r));
        foreach (var n in r.Notes) Console.WriteLine("  NOTE: " + n);
        bool Pick(HookClash c) => (onlyId == null || c.Id == onlyId) && (onlyDll == null || c.Dlls.Any(d => d.Contains(onlyDll, StringComparison.OrdinalIgnoreCase)));
        foreach (var c in r.Clashes.Where(c => c.Strength is "conflict" or "likely" && Pick(c)).Take(12))
            Console.WriteLine($"  {c.Strength.ToUpperInvariant()} ID {c.Id}{(c.Offset != null ? $" +0x{c.Offset:X}" : "")}: {c.Why}");
        if (onlyId != null || onlyDll != null)
        {
            foreach (var x in r.Sites.Where(x => (onlyId == null || x.Id == onlyId) && (onlyDll == null || x.Dll.Contains(onlyDll, StringComparison.OrdinalIgnoreCase))).Take(15))
                Console.WriteLine($"  log  {x.Dll}: ID {x.Id}{(x.Offset != null ? $" +0x{x.Offset:X}" : "")} {x.Status} ({x.Log})");
            foreach (var x in r.Scans.Where(x => onlyId != null && (x.Ids.Contains(onlyId.Value) || x.Sites.Any(y => y.Id == onlyId)) ||
                                                  onlyId == null && x.Dll.Contains(onlyDll!, StringComparison.OrdinalIgnoreCase)).Take(15))
                Console.WriteLine($"  code {x.Dll} ({x.Mod}): {x.Ids.Count} paired id(s){(onlyId != null ? SitesIn(x, onlyId.Value) : "")}");
        }
        Console.WriteLine($"-> {md}");
        return 0;
    }

    private static string SitesIn(HookScan x, ulong id)
    {
        var offs = x.Sites.Where(y => y.Id == id).Select(y => $"+0x{y.Offset:X}").ToList();
        return offs.Count == 0 ? $"; names ID {id} in code, no exact game address there" : $"; exact addresses in ID {id}: {string.Join(", ", offs)}";
    }

    /// <summary>concord session [--list] [--session N|ID] [--since T] [--until T] [--prev ID] [--no-skyrimnet] [--no-diff]:
    /// one play session's report, with the previous session's diff and the ledger's changes in between.
    /// -> state\session.md, session.json</summary>
    private static int RunSession(Workspace ws, Dictionary<string, string> o)
    {
        var myGames = MyGames(o, InstanceOrNull(ws));
        var sessions = SessionReport.Sessions(myGames);
        if (sessions.Count == 0 && !(o.ContainsKey("list") && o.ContainsKey("json"))) return Fail($"no game session in the logs under {myGames} (BlackBox Session_*.log or Logs\\Script\\Papyrus.*.log)");
        if (o.ContainsKey("list") && o.ContainsKey("json"))
        {
            // Concord Desktop's bisect picker: newest first, the ids bisect --good / --bad take; "ended" = what the next
            // launch's BlackBox said about how this one ended (a crash, a freeze), when it said anything
            Console.WriteLine(Json.Serialize(new
            {
                Sessions = Enumerable.Range(0, sessions.Count).Reverse().Select(i => sessions[i]).Select(x => new
                {
                    x.Id, Started = x.Start.ToString("s"), Ended = x.End.ToString("s"), Minutes = (int)Math.Round((x.End - x.Start).TotalMinutes),
                    Papyrus = x.Papyrus != null, BlackBox = x.BlackBox != null, EndedNote = x.EndedNote,
                }),
            }));
            return 0;
        }
        if (o.ContainsKey("list"))
        {
            for (var i = sessions.Count - 1; i >= 0; i--)
            {
                var x = sessions[i];
                Console.WriteLine($"{sessions.Count - i,3}  {x.Id}  {x.Start:HH:mm:ss} .. {x.End:HH:mm:ss}  papyrus={(x.Papyrus != null ? Path.GetFileName(x.Papyrus) : "-")}  " +
                                  $"blackbox={(x.BlackBox != null ? Path.GetFileName(x.BlackBox) : "-")}");
            }
            return 0;
        }
        var reference = sessions[^1].Start;
        DateTime? t0 = null, t1 = null;
        if (o.TryGetValue("since", out var s) && (t0 = SessionReport.When(s, reference)) == null) return Fail($"--since '{s}': use HH:mm[:ss] or yyyy-MM-dd HH:mm");
        if (o.TryGetValue("until", out var u) && (t1 = SessionReport.When(u, reference)) == null) return Fail($"--until '{u}': use HH:mm[:ss] or yyyy-MM-dd HH:mm");
        var cur = SessionReport.Pick(sessions, o.GetValueOrDefault("session"), t0);
        if (cur == null) return Fail($"no session '{o.GetValueOrDefault("session")}' - 'concord session --list' shows them");
        var rules = SessionRules.Load(ws.AnswersDir);
        var verdicts = (Json.Read<CrashVerdictFile>(CrashLogs.VerdictFile(ws)) ?? new()).Verdicts;
        // the profile's files: a known fix already in the list is said as installed, as concord crashes says it
        VirtualData? vdata = null;
        try { vdata = VirtualData.Build(ws.OpenProfile(new Instance(ws.Config.Instance)), new RunLog { Quiet = true }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        var r = SessionReport.Summarize(myGames, cur, t0, t1, rules, verdicts, !o.ContainsKey("no-skyrimnet"), OwnPrefix, vdata);
        if (Sessions.Note(ws.Config.Instance, ws.Config.Profile, cur.Papyrus ?? cur.BlackBox ?? "", "This session") is { } other) r.Notes.Add(other);
        if (!o.ContainsKey("no-diff") && SessionReport.Previous(sessions, cur, o.GetValueOrDefault("prev")) is { } prev)
        {
            r.Diff = SessionReport.Diff(r, SessionReport.Summarize(myGames, prev, null, null, rules, verdicts, skyrimNet: false, OwnPrefix), rules);
            r.Diff.Changes = Ledger.Between(Ledger.Read(Ledger.FileFor(ws.Root)), prev.End, cur.Start).Select(Ledger.Short).ToList();
        }
        Json.Write(Path.Combine(ws.StateDir, "session.json"), r);
        var md = Path.Combine(ws.StateDir, "session.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, SessionReport.Render(r, rules, ownLabel: OwnLabel));
        // known fixes first: named before anything else
        foreach (var k in r.Crashes.SelectMany(c => c.KnownFixes).Distinct()) Console.WriteLine(k);
        Console.WriteLine(SessionReport.Summary(r));
        // what SkyrimDiag / The Watcher / BlackBox / Lean Crash Helper NG (and --diag folders) caught in this session's window,
        // one row per event; BlackBox's hangs and stalls and Lean Crash Helper NG's pages are listed above, so an event
        // only they saw is left out here
        if (DiagBlock(o, t0 ?? cur.Start, t1 ?? (cur.WindowEnd > cur.End ? cur.WindowEnd : cur.End), Path.Combine(myGames, "SKSE"),
                ["BlackBox", LeanCrashHelper.Tool], myGames) is { Length: > 0 } diag)
            File.AppendAllText(md, "\n## Hang / crash recorders (SkyrimDiag, The Watcher, BlackBox, Lean Crash Helper NG)\n\n" + diag);
        foreach (var n in r.Notes) Console.WriteLine("  NOTE: " + n);
        foreach (var c in r.Crashes) Console.WriteLine($"  CRASH {c.Time[11..]} [{c.Family}] {c.Signature}{(c.Verdict != null ? $" - verdict {c.Verdict}{(c.Reopened ? " REOPENED" : "")}" : "")}");
        foreach (var h in r.Hangs) Console.WriteLine($"  HANG {h.Time[11..]} [{h.Family}] {(h.StoppedSeconds?.ToString() ?? "?")} s; main chain: {string.Join(", ", h.ModsOnMainChain.Take(3))}");
        foreach (var d in r.Dlls.Where(d => d.State == "NOT APPLIED")) Console.WriteLine($"  NOT APPLIED {d.Name} ({d.File})");
        if (r.Papyrus != null)
            foreach (var g in r.Papyrus.Groups.Take(5)) Console.WriteLine($"  {g.Count,6}x {(g.Msg.Length > 90 ? g.Msg[..90] : g.Msg)} || {g.Top}");
        if (r.Diff != null)
            Console.WriteLine($"  vs {r.Diff.Previous}: {r.Diff.NewGroups} new / {r.Diff.GoneGroups} gone Papyrus groups; events/h {r.Diff.EventsPerHourNow} (before {r.Diff.EventsPerHourBefore}); " +
                              $"{r.Diff.DllStateChanges.Count} DLL state change(s); {r.Diff.Changes.Count} ledger change(s) in between");
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>concord saves [SAVE...] [--compare] [--near N] [--top N] [--families "a;b"] [--risky-*] [--resaver EXE]
    /// [--no-resaver]: save health of the newest save (or the named ones) read-only - Concord's own parse plus ReSaver++'s
    /// Papyrus report of a COPY when ReSaver++ is there; with --compare and two saves, what grew between them.
    /// concord saves clean SAVE [--actions "a;b"] --yes: a CLEANED COPY through ReSaver++ (staging\saves-clean).
    /// -> state\saves\&lt;save&gt;.md / .json (compare: state\saves\compare.md)</summary>
    private static int RunSaves(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var folder = CoSave.SavesFolder(profile, o.GetValueOrDefault("my-games"));
        if (a.Count > 0 && a[0] == "list") return ListSaves(ws, folder, o);
        var clean = a.Count > 0 && a[0] == "clean";
        if (clean) a = a.Skip(1).ToList();
        var resaver = o.ContainsKey("no-resaver") ? null : ReSaver.Find(o.GetValueOrDefault("resaver"), ws.Config.Instance);
        var timeout = TimeSpan.FromMinutes(int.TryParse(o.GetValueOrDefault("wait"), out var wm) && wm > 0 ? wm : 10);
        var files = new List<string>();
        foreach (var n in a)
        {
            var p = File.Exists(n) ? n : Path.Combine(folder, n.EndsWith(".ess", StringComparison.OrdinalIgnoreCase) ? n : n + ".ess");
            if (!File.Exists(p)) return Fail($"no save '{n}' in {folder}");
            files.Add(Path.ChangeExtension(p, ".ess"));
        }
        // cleaning takes one save the user named, never "the newest": a save written between the report and the clean
        // would be another file than the one they approved
        if (clean && files.Count != 1)
            return Fail("saves clean needs exactly one save, named: concord saves clean SAVE --yes  ('concord saves list' shows the saves by number)");
        if (files.Count == 0)
        {
            var newest = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("*.ess").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
            if (newest == null) return Fail($"no save (.ess) in {folder}", ErrorKeys.NoSaves);
            files.Add(newest.FullName);
        }
        if (clean) return CleanSave(ws, files, o, resaver, timeout);
        var resaverVersion = resaver != null ? ReSaver.Version(resaver) : null;
        int Int(string k, int d) => o.TryGetValue(k, out var v) && int.TryParse(v, out var x) ? x : d;
        var th = new SaveThresholds(Int("near", 3800), Int("risky-suspended", 250), Int("risky-active", 500), Int("risky-storage-mb", 96), Int("top", 25));
        var families = Families(o);
        var dir = Path.Combine(ws.StateDir, "saves");
        Directory.CreateDirectory(dir);
        var reports = new List<SaveHealthReport>();
        var unread = new List<string>();
        // the count by time (RunLog.Meter), the save being read named on its lines; a stop asked for ends between saves (M15)
        var now = "";
        using var meter = RunLog.Counting(null, "checking the saves", files.Count, "saves").With(() => now.Length > 0 ? "now: " + now : "");
        foreach (var f in files)
        {
            using var counted = meter.One();
            now = Path.GetFileName(f);
            Cancel.Check();
            SaveHealthReport r;
            try { r = SaveHealth.Check(f, th, families); }
            catch (Exception e) when (e is SaveHealth.ParseException or IOException or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                Console.WriteLine($"{Path.GetFileName(f)}: ERROR {e.Message}");
                unread.Add(f);
                continue;
            }
            reports.Add(r);
            var stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(f));
            // ReSaver++ on a copy: threads, suspended stacks, unattached / undefined instances, floods (its own report)
            ReSaverReport? rs = null;
            if (resaver != null)
            {
                try { rs = ReSaver.Report(resaver, f, Path.Combine(ws.CacheDir, "resaver", Path.GetFileNameWithoutExtension(f)), timeout); }
                catch (Exception e) when (e is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    rs = new ReSaverReport { Error = e.Message };
                }
                rs.Version = resaverVersion ?? "?";
                Json.Write(stem + ".resaver.json", rs);
            }
            Concord.Core.Util.AtomicFile.WriteAllText(stem + ".md", SaveHealth.Render(r) + (rs != null ? ReSaver.Render(rs) : ""));
            Json.Write(stem + ".json", r);
            Console.WriteLine($"{r.Save}: {r.VerdictLine} ({r.Seconds} s)");
            foreach (var fix in r.Fixes) Console.WriteLine("  " + fix);
            foreach (var p in r.Storage?.Prefixes.Take(4) ?? []) Console.WriteLine($"  StorageUtil {p.Name}: {p.Bytes / 1048576.0:0.00} MB in {p.Keys:N0} keys");
            if (rs != null) foreach (var l in ReSaver.Lines(rs)) Console.WriteLine("  " + l);
            Console.WriteLine($"-> {stem}.md");
        }
        // saves\list.json follows every report (M7): the Saves card reads the newest save's verdict from it
        if (Directory.Exists(folder))
        {
            var listProblems = new List<string>();
            WriteSaveListJson(dir, SaveList.List(folder, 20, listProblems), folder, listProblems);
        }
        var notCompared = o.ContainsKey("compare") ? NoCompare(files, unread, folder) : null;
        if (notCompared != null) Console.WriteLine("compare: not made: " + notCompared);
        else if (o.ContainsKey("compare"))
        {
            var md = Path.Combine(dir, "compare.md");
            Concord.Core.Util.AtomicFile.WriteAllText(md, SaveHealth.Compare(reports[0], reports[^1]));
            static string Size(long? bytes) => bytes is { } b ? $"{b / 1048576.0:0.0} MB" : "none";
            Console.WriteLine($"compare {reports[0].Save} -> {reports[^1].Save}: co-save {Size(reports[0].CoSaveBytes)} -> {Size(reports[^1].CoSaveBytes)}, " +
                              $"StorageUtil {Size(reports[0].Storage?.TotalBytes)} -> {Size(reports[^1].Storage?.TotalBytes)}");
            foreach (var r in new[] { reports[0], reports[^1] }.Where(r => r.ParseError != null))
                Console.WriteLine($"  {r.Save} could not be read to its end, so its numbers can be too small: {r.ParseError}");
            Console.WriteLine($"-> {md}");
        }
        if (resaver == null && !o.ContainsKey("no-resaver"))
            Console.WriteLine($"ReSaver++ not found: its Papyrus report (threads, suspended stacks, unattached / undefined instances, floods) is left out. {ReSaver.Where}");
        else if (resaver != null) Console.WriteLine("Clean a COPY (after the user's yes): concord saves clean SAVE --yes; live stacks while the game runs: SkyLink stack_report / check_save");
        return reports.Count == 0 ? 1 : notCompared != null ? ExitCodes.Warnings : 0;
    }

    /// <summary>Why --compare has nothing to compare, with the command that does it; null when the first and the last save named were read.</summary>
    private static string? NoCompare(List<string> files, List<string> unread, string folder)
    {
        static string Name(string f) => Path.GetFileNameWithoutExtension(f);
        if (files.Count > 1 && files[0].Equals(files[^1], StringComparison.OrdinalIgnoreCase)) return $"{Path.GetFileName(files[0])} was named twice. Name two saves.";
        if (files.Count > 1)
            return new[] { files[0], files[^1] }.Where(unread.Contains).Select(f => Path.GetFileName(f)).ToList() is { Count: > 0 } bad
                ? $"{string.Join(" and ", bad)} could not be read. Name two saves that can be read ('concord saves list' shows them)." : null;
        var one = new FileInfo(files[0]);
        var others = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("*.ess").Where(f => !f.Name.Equals(one.Name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.LastWriteTimeUtc).ToList() : [];
        if (others.Count == 0) return $"a comparison needs two saves, and there is only one in {folder}.";
        // the one before it, else the oldest of the ones after it
        var other = others.FirstOrDefault(f => f.LastWriteTimeUtc <= one.LastWriteTimeUtc) ?? others[^1];
        var (a, b) = other.LastWriteTimeUtc <= one.LastWriteTimeUtc ? (other.Name, one.Name) : (one.Name, other.Name);
        return $"a comparison needs two saves, and only {one.Name} was looked at. Name both: concord saves \"{Name(a)}\" \"{Name(b)}\" --compare";
    }

    /// <summary>concord saves list [--top N] [--strings N]: the saves as the Load menu shows them, newest first - number,
    /// character, level, location, game time, file time, size; long strings (4096+ bytes) checked for the newest N
    /// (default 3, in parallel: each is a full read). -> state\saves\list.md</summary>
    private static int ListSaves(Workspace ws, string folder, Dictionary<string, string> o)
    {
        var top = int.TryParse(o.GetValueOrDefault("top"), out var t) && t > 0 ? t : 20;
        var check = int.TryParse(o.GetValueOrDefault("strings"), out var sN) && sN >= 0 ? sN : 3;
        var problems = new List<string>();
        var rows = SaveList.List(folder, top, problems);
        if (rows.Count == 0 && problems.Count == 0) return Fail($"no save (.ess) in {folder}", ErrorKeys.NoSaves);
        var th = new SaveThresholds(3800, 250, 500, 96, 25);
        var checkedRows = rows.Take(check).AsParallel().AsOrdered().Select(r =>
        {
            try { return r with { LongStrings = SaveHealth.Check(Path.Combine(folder, r.File), th).LongStrings.Count > 0 }; }
            // a save cut short (a crash or a full disk while saving) keeps its row
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or SaveHealth.ParseException)
            {
                lock (problems) problems.Add($"{r.File}: not whole ({e.Message})");
                return r;
            }
        }).ToList();
        rows = checkedRows.Concat(rows.Skip(check)).ToList();
        var dir = Path.Combine(ws.StateDir, "saves");
        Directory.CreateDirectory(dir);
        var md = Path.Combine(dir, "list.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, SaveList.Render(rows, folder));
        WriteSaveListJson(dir, rows, folder, problems);
        Console.WriteLine($"{rows.Count} save(s), newest first ({folder}):");
        foreach (var r in rows)
            Console.WriteLine($"  {r.Number,5}  {r.Character} (level {r.Level}), {r.Location}, {r.GameTime} - {r.Written:yyyy-MM-dd HH:mm}, {SaveList.Size(r.Size)}" +
                              $"{(r.LongStrings == true ? ", LONG STRINGS (needs the Papyrus Long String Fix)" : r.LongStrings == false ? ", no long strings" : "")}  [{r.File}]");
        foreach (var p in problems) Console.WriteLine("  NOTE: " + p);
        Console.WriteLine("  next: concord saves SAVE (the full report; SAVE = the file name), concord launch-check --save SAVE");
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>state\saves\list.json (M7): the rows, each with its last report's verdict; long-string answers of the last
    /// list kept for saves not checked this time.</summary>
    private static void WriteSaveListJson(string dir, IReadOnlyList<SaveRow> rows, string folder, List<string> problems)
    {
        var file = Path.Combine(dir, "list.json");
        var earlier = File.Exists(file) ? Json.Read<SaveListFile>(file) : null;
        Json.Write(file, SaveListFile.Build(rows, folder, dir, problems, earlier));
    }

    /// <summary>concord saves clean SAVE [--actions "remove-undefined;clear-floods;..."] --yes: ReSaver++ cleans a COPY into
    /// staging\saves-clean\&lt;save's short name&gt;-&lt;time&gt;\ (Cleaned_&lt;save&gt;.ess + its co-save copy), read back with a new report. The
    /// save in the game's folder is never opened for writing; putting the cleaned copy in its place is the user's step.</summary>
    /// <summary>A cleaned copy's folder name: the save's file name up to its first '_' (the game's own names: Save78_8742BE44_...),
    /// the whole name when it has none, at most 60 characters.</summary>
    internal static string CleanFolderName(string ess)
    {
        var stem = Path.GetFileNameWithoutExtension(ess);
        var name = stem.Split('_')[0] is { Length: > 0 } head ? head : stem;
        return name.Length > 60 ? name[..60].TrimEnd() : name;
    }

        private static int CleanSave(Workspace ws, List<string> files, Dictionary<string, string> o, string? resaver, TimeSpan timeout)
    {
        if (resaver == null) return Fail($"cleaning needs ReSaver++ (resaverpp-cli.exe). {ReSaver.Where}");
        if (files.Count != 1) return Fail("usage: concord saves clean SAVE [--actions \"a;b\"] --yes (one save, named)");
        var actions = (o.GetValueOrDefault("actions") ?? string.Join(";", ReSaver.CleanActions))
            .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimStart('-')).ToList();
        var ess = files[0];
        if (!o.ContainsKey("yes"))
        {
            Console.WriteLine($"not cleaned: this writes a CLEANED COPY of {Path.GetFileName(ess)} with ReSaver++ ({string.Join(", ", actions)}) into the workspace's " +
                              "staging\\saves-clean (the original is never touched). Ask the user; with their yes run it again with --yes.");
            return 2;
        }
        // the folder takes the save's short name (Save78, Quicksave0): with the whole file name twice in one path (the folder
        // and Cleaned_<name>.ess in its check folder) a cleaned copy's read-back reached 260 characters, the length
        // ReSaver++ cannot open (lane concordwrite2_1221, a real save copy on a scratch workspace)
        var outDir = Path.Combine(ws.StagingDir, "saves-clean", $"{CleanFolderName(ess)}-{DateTime.Now:yyyyMMdd-HHmmss}");
        var version = ReSaver.Version(resaver) ?? "?";
        var before = ReSaver.Report(resaver, ess, Path.Combine(outDir, "before"), timeout);
        var (cleaned, log, after) = ReSaver.Clean(resaver, ess, outDir, actions, timeout);
        (before.Version, after.Version) = (version, version);
        static string Line(ReSaverReport r) => $"threads {r.Count("threads"):N0}, suspended {r.Count("suspended stacks"):N0}, instances {r.Count("instances"):N0} " +
                                               $"(unattached {r.Count("Unattached instances"):N0}, undefined {r.Count("undefined instances"):N0}), queued in floods {r.Floods.Sum(f => f.Count)}";
        Console.WriteLine($"cleaned copy: {cleaned}");
        Console.WriteLine($"  before: {Line(before)}");
        Console.WriteLine($"  after:  {Line(after)}{(after.Error != null ? " - " + after.Error : "")}");
        Console.WriteLine($"  the original {ess} was not changed (sha256 checked); log {log}");
        Console.WriteLine("  next: the user load-tests the cleaned copy (put it in the saves folder under a NEW name); the original stays");
        // M19: the ledger entry (kind save-clean), so the history shows the cleaned copy like every other change; the save's
        // file is listed with the same sha256 before and after (it was not changed), the copy as a new file
        try
        {
            var sha = Ledger.Sha256(ess);
            var entry = Ledger.Make("save-clean", Ledger.Clean($"cleaned copy of {Path.GetFileName(ess)} with ReSaver++ {version} ({string.Join(", ", actions)}): " +
                                                              $"before {Line(before)}; after {Line(after)}{(after.Error != null ? " - " + after.Error : "")}", 600),
                DateTime.Now, [ess, cleaned], [sha, null], "a cleaned copy in staging; the original save was not changed", "user", outDir);
            Ledger.Append(Ledger.FileFor(ws.Root), [entry]);
            Console.WriteLine($"  ledger: {entry.Id} (kind save-clean) in {Ledger.FileFor(ws.Root)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"  ledger: not written ({e.Message})");
        }
        return after.Error != null ? 2 : 0;
    }
}
