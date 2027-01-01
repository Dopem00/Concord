using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>The second new-tool batch (18 Dec, lane concordb2): settings find / set, refs, deadkeys, which --conflicts,
/// SkyrimDiag reports. Each prints a short answer and names the file with the whole one.</summary>
public static partial class Program
{
    /// <summary>A file name for a query: lower case, letters / digits / '.', '-' and '_' kept.</summary>
    private static string Slug(string s)
    {
        var t = new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-').ToArray()).Trim('-');
        return t.Length == 0 ? "query" : t.Length > 60 ? t[..60] : t;
    }

    /// <summary>concord settings find NAME [--source S] [--exact] [--all-json] [--my-games DIR] [--limit N]
    ///         concord settings set NAME VALUE [--source S] [--file PATH] [--mod MOD] [--into FOLDER]</summary>
    private static int RunSettings(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        const string usage = "usage: concord settings find NAME [--source gameini|config|mcmhelper|skyui|storageutil|gmst|glob] [--exact] [--all-json] " +
                             "| set NAME VALUE [--source S] [--file PATH] [--mod MOD] [--into FOLDER]";
        if (a.Count > 0 && SettingsPageVerbs.Contains(a[0])) return RunSettingsPage(ws, a, o);
        if (a.Count < 2 || a[0] is not ("find" or "set") || a[0] == "set" && a.Count < 3) return Fail(usage);
        var inst = new Instance(ws.Config.Instance);
        var source = o.GetValueOrDefault("source");
        if (source != null && source.Split(',', ';').Select(x => x.Trim()).FirstOrDefault(x => !SettingsFind.Sources.Contains(x, StringComparer.OrdinalIgnoreCase) && x != "records") is { } bad)
            return Fail($"--source {bad}: one of {string.Join(", ", SettingsFind.Sources)}");
        var query = a[1];
        var log = new RunLog { Quiet = true };
        var r = SettingsFind.Find(ws, inst, query, exact: a[0] == "set" || o.ContainsKey("exact"), source, o.GetValueOrDefault("my-games"),
            o.ContainsKey("all-json"), log);
        if (a[0] == "find")
        {
            var dir = Path.Combine(ws.StateDir, "settings");
            Directory.CreateDirectory(dir);
            var md = Path.Combine(dir, $"find-{Slug(query)}.md");
            Concord.Core.Util.AtomicFile.WriteAllText(md, SettingsFind.Render(r));
            Json.Write(Path.ChangeExtension(md, ".json"), r);
            var limit = int.TryParse(o.GetValueOrDefault("limit"), out var l) && l > 0 ? l : 20;
            Console.WriteLine($"settings named \"{query}\": {r.Matches.Count} match(es)" +
                              (r.Matches.Count > 0 ? $" - {string.Join(", ", r.Matches.GroupBy(m => m.Source).Select(g => $"{g.Count()} {g.Key}"))}" : ""));
            foreach (var m in r.Matches.Take(limit)) Console.WriteLine("  " + SettingsFind.Line(m));
            if (r.Matches.Count > limit) Console.WriteLine($"  ... {r.Matches.Count - limit} more in the file");
            foreach (var n in r.Notes) Console.WriteLine("  note: " + n);
            Console.WriteLine($"-> {md}");
            return 0;
        }

        // set: one setting only, staged
        var picks = r.Matches.Where(m => m.Score <= 1 &&
                                         (o.GetValueOrDefault("file") is not { } f || Paths.Norm(m.Target) == Paths.Norm(f) || m.Target.Equals(f, StringComparison.OrdinalIgnoreCase)) &&
                                         (o.GetValueOrDefault("mod") is not { } mod || m.Owner.Equals(mod, StringComparison.OrdinalIgnoreCase))).ToList();
        if (picks.Count > 1 && picks.Count(m => m.Score == 0) == 1) picks = picks.Where(m => m.Score == 0).ToList();
        if (picks.Count != 1)
        {
            Console.Error.WriteLine(picks.Count == 0
                ? $"no setting named exactly \"{query}\"{(source != null ? $" in {source}" : "")} - 'concord settings find {query}' lists near names"
                : $"\"{query}\" names {picks.Count} settings - narrow it with --source, --file or --mod:");
            foreach (var m in picks.Take(15)) Console.Error.WriteLine("  " + SettingsFind.Line(m) + (m.Source is "config" or "storageutil" ? $"  --file \"{m.Target}\"" : ""));
            return 1;
        }
        var staged = SettingsStage.Set(ws, inst, picks[0], a[2], o.GetValueOrDefault("into"));
        Console.WriteLine($"staged [{picks[0].Source}] {picks[0].Id}: {staged.Before} -> {staged.After} (nothing live was written)");
        Console.Write(staged.Diff);
        foreach (var n in staged.Notes ?? []) Console.WriteLine($"  note: {n}");
        foreach (var s in staged.Steps) Console.WriteLine($"  to apply: {s}");
        Console.WriteLine($"-> {Path.Combine(staged.Folder, "CHANGES.md")}");
        return 0;
    }

    /// <summary>concord refs NAME [--kind script|event|key|plugin|form] [--limit MB]</summary>
    private static int RunRefs(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0) return Fail("usage: concord refs NAME [--kind script|event|key|plugin|form] [--limit MB]   (a script, mod event, settings key, plugin or form)");
        var kind = o.GetValueOrDefault("kind");
        if (kind != null && kind is not ("script" or "event" or "key" or "plugin" or "form")) return Fail("--kind: script, event, key, plugin or form");
        var r = Concord.Core.Deps.Refs.Find(ws, new Instance(ws.Config.Instance), a[0], kind,
            int.TryParse(o.GetValueOrDefault("limit"), out var mb) && mb > 0 ? mb : 64);
        var dir = Path.Combine(ws.StateDir, "refs");
        Directory.CreateDirectory(dir);
        var md = Path.Combine(dir, $"{Slug(a[0])}.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, Concord.Core.Deps.Refs.Render(r));
        Json.Write(Path.ChangeExtension(md, ".json"), r);
        Console.WriteLine($"references to \"{a[0]}\" (as {string.Join(" / ", r.As)}): {r.Hits.Count}" +
                          (r.Hits.Count > 0 ? " - " + string.Join(", ", r.Hits.GroupBy(h => h.Kind).Select(g => $"{g.Count()} {g.Key}")) : ""));
        foreach (var g in r.Hits.GroupBy(h => h.Kind))
            foreach (var h in g.Take(5)) Console.WriteLine($"  [{h.Kind}] {h.Layer}: {h.Who}{(h.Kind == "master-off" ? " - " + h.How[(h.How.LastIndexOf(", but ", StringComparison.Ordinal) + 6)..] : "")}");
        if (r.Hits.Count == 0 && PluginsOfMod(ws, a[0]) is { } own)
            Console.WriteLine(own.Count > 0 ? $"  That is the name of a mod. 0 does not mean that nobody needs it: ask for its plugins ({string.Join(", ", own)})."
                : "  That is the name of a mod without a plugin. 0 does not mean that nobody uses its files.");
        else if (r.Hits.Count == 0 && r.None is { Length: > 0 } none) Console.WriteLine("  " + none);
        foreach (var n in r.Notes) Console.WriteLine("  note: " + n);
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>The plugins in the folder of a mod with that name; null when there is no such mod.</summary>
    private static List<string>? PluginsOfMod(Workspace ws, string name)
    {
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.', ' ').Length == 0) return null;
        var dir = Path.Combine(new Instance(ws.Config.Instance).ModsDir, name);
        return !Directory.Exists(dir) ? null : [.. Directory.EnumerateFiles(dir).Where(Concord.Core.Formats.EspHeader.IsPlugin).Select(f => Path.GetFileName(f)).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>concord deadkeys [MOD...] [--configs] [--all-json]</summary>
    private static int RunDeadKeys(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (UnknownMods(ws, a) is { } bad) return bad;
        var r = DeadKeys.Run(ws, new Instance(ws.Config.Instance), a, o.ContainsKey("configs"), o.ContainsKey("all-json"));
        var md = Path.Combine(ws.StateDir, a.Count == 0 ? "deadkeys.md" : $"deadkeys-{Slug(string.Join("-", a))}.md");
        Concord.Core.Util.AtomicFile.WriteAllText(md, DeadKeys.Render(r));
        Json.Write(Path.ChangeExtension(md, ".json"), r);
        Console.WriteLine($"settings keys: {r.Rows.Count} - {r.Rows.Count(x => x.Status == "dead")} dead, {r.Rows.Count(x => x.Status == "menu")} menu only, " +
                          $"{r.Rows.Count(x => x.Status == "built")} built from a prefix, {r.Rows.Count(x => x.Status == "read")} read");
        foreach (var x in r.Rows.Where(x => x.Status is "dead" or "menu").Take(15)) Console.WriteLine($"  [{x.Status}] {x.Mod}: {x.Key} ({x.File})");
        Console.WriteLine("  a lead, not a removal list (a reader outside this list, a build step or old saves keep a key alive)");
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>concord which --conflicts [--under PREFIX] [--mod MOD] [--budget MB] [--out FILE]</summary>
    /// <summary>--out for a read-only command: a file inside the workspace (a relative name goes to state\), never anywhere
    /// else - the tool is marked read-only (it writes only the workspace), and --out must not make that untrue.</summary>
    internal static string? InWorkspace(Workspace ws, string? path)
    {
        if (path is not { Length: > 0 }) return null;
        var root = Path.GetFullPath(ws.Root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(ws.StateDir, path));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"--out '{path}': a file inside the workspace ({ws.Root}); a relative name goes to its state folder");
        return full;
    }

    private static int WhichConflicts(Workspace ws, Dictionary<string, string> o)
    {
        var inst = new Instance(ws.Config.Instance);
        var v = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
        var budget = (int.TryParse(o.GetValueOrDefault("budget"), out var mb) && mb > 0 ? mb : 1024) * (1L << 20);
        if (o.GetValueOrDefault("under") is { } typed) o["under"] = typed.TrimEnd('*');   // "a name that starts with", as for which --under
        var r = Conflicts.Find(ws, v, o.GetValueOrDefault("under"), o.GetValueOrDefault("mod"), budget);
        var outFile = InWorkspace(ws, o.GetValueOrDefault("out")) ?? Path.Combine(ws.StateDir, "conflicts.jsonl");
        Json.WriteLines(outFile, r.Rows);
        // the Which-mod-wins card's counts (M9), beside the rows
        Json.Write(Path.ChangeExtension(outFile, ".summary.json"), Conflicts.Summary(r, o.GetValueOrDefault("under"), o.GetValueOrDefault("mod"), outFile));
        var md = Path.ChangeExtension(outFile, ".md");
        // atomic like every other state file (Grok p181 2): a reader never sees half a report
        AtomicFile.Write(md, s =>
        {
            using var w = new StreamWriter(s, new System.Text.UTF8Encoding(false), 1 << 16, leaveOpen: true);
            w.WriteLine($"# File conflicts{(o.GetValueOrDefault("under") is { } u ? $" under {u}" : "")}{(o.GetValueOrDefault("mod") is { } m ? $" involving {m}" : "")}");
            w.WriteLine();
            w.WriteLine($"{r.Paths:N0} path(s) with more than one provider: {r.Differ:N0} differ, {r.Identical:N0} identical copies (not conflicts), {r.Unknown:N0} not compared.");
            foreach (var n in r.Notes) w.WriteLine($"- note: {n}");
            w.WriteLine();
            w.WriteLine("## Winner > loser (paths that differ)");
            foreach (var (pair, n) in r.Pairs.OrderByDescending(x => x.Value)) w.WriteLine($"- {pair}: {n}");
            Apart("As intended: files a tool made from your mods, over those mods", r.Made);
            Apart("No conflict: a mod's own loose files over its own archive", r.OwnArchive);
            void Apart(string head, Dictionary<string, int> of)
            {
                if (of.Count == 0) return;
                w.WriteLine();
                w.WriteLine($"## {head}");
                foreach (var (name, n) in of.OrderByDescending(x => x.Value)) w.WriteLine($"- {name}: {n}");
            }
            w.WriteLine();
            w.WriteLine("## Paths");
            foreach (var row in r.Rows)
                w.WriteLine($"- {row.Path}{(row.Unknown ? " (not compared)" : row.Made ? " (as intended)" : "")}: " +
                            string.Join(" > ", row.Copies.AsEnumerable().Reverse().Select(c => c.Layer + (c.Loose ? "" : $" [{c.Archive}]") + (c.SameAsWinner && c != row.Copies[^1] ? " (=)" : ""))));
        });
        Console.WriteLine($"{r.Paths:N0} path(s) with more than one provider: {r.Differ:N0} differ, {r.Identical:N0} identical (not conflicts), {r.Unknown:N0} not compared");
        // 0 in a folder that is not there is no "no conflicts"
        if (r.Paths == 0 && o.GetValueOrDefault("under") is { Length: > 0 } asked && !v.Files.Keys.Any(k => k.StartsWith(Paths.Norm(asked), StringComparison.Ordinal)))
            Console.WriteLine($"  there is no file under '{asked}' in this list, so nothing was compared");
        foreach (var (pair, n) in r.Pairs.OrderByDescending(x => x.Value).Take(12)) Console.WriteLine($"  {pair}: {n}");
        if (r.Made.Count > 0) Console.WriteLine($"  as intended: {r.Made.Values.Sum():N0} files a tool made from your mods win over those mods ({string.Join(", ", r.Made.OrderByDescending(x => x.Value).Take(4).Select(x => x.Key))}{(r.Made.Count > 4 ? ", ..." : "")})");
        if (r.OwnArchive.Count > 0) Console.WriteLine($"  no conflict: {r.OwnArchive.Values.Sum():N0} loose files of a mod over that mod's own archive ({r.OwnArchive.Count} mod(s))");
        foreach (var n in r.Notes) Console.WriteLine("  note: " + n);
        Console.WriteLine($"-> {md}");
        return 0;
    }

    /// <summary>The folders 'crashes' / 'session' read outside reports from: --diag DIR(s) ("A;B"), else the recorders'
    /// usual folders that exist (SkyrimDiag's, My Games\SKSE\TheWatcher and \BlackBox).</summary>
    internal static List<string> DiagDirs(Dictionary<string, string> o, string? myGames = null) =>
        o.GetValueOrDefault("diag") is { Length: > 0 } d ? d.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : SkyrimDiag.DefaultDirs(o.GetValueOrDefault("my-games") ?? myGames);

    /// <summary>The outside recorders' reports for a window (SkyrimDiag, BlackBox, The Watcher, Lean Crash Helper NG's
    /// pages in crashDir, Crash Logger's folder), one row per event, printed as a block; the lines for a report file.
    /// shownElsewhere: tools the caller lists itself; an event only they saw is left out. myGames: the folder of this list's game.</summary>
    internal static string? DiagBlock(Dictionary<string, string> o, DateTime? since, DateTime? until, string? crashDir = null,
        IReadOnlyCollection<string>? shownElsewhere = null, string? myGames = null)
    {
        var dirs = DiagDirs(o, myGames);
        if (dirs.Count == 0 && crashDir == null) return null;
        var reports = SkyrimDiag.Read(dirs, since, until, crashDir, shownElsewhere);
        Console.WriteLine($"hang / crash recorders ({string.Join("; ", crashDir != null ? [.. dirs, crashDir] : dirs)}): {reports.Count} event(s)" +
                          (reports.Count > 0 ? $" - {string.Join(", ", reports.GroupBy(r => r.Tool + " " + r.Kind).Select(g => $"{g.Count()} {g.Key}"))}" : ""));
        foreach (var r in reports.Take(5))
            Console.WriteLine($"  {r.At:MM-dd HH:mm} {r.Tool} {r.Kind}: {Trunc(r.Verdict ?? "-", 140)}{(r.Suspects.Count > 0 ? $" [{string.Join(", ", r.Suspects.Take(3))}]" : "")}" +
                              (r.Also is { Count: > 0 } also ? $" (also {string.Join(", ", also.Select(x => x.Split(' ')[0]).Distinct())})" : ""));
        return reports.Count == 0 ? "" : SkyrimDiag.Render(reports);
    }

    private static string Trunc(string s, int n) => s.Length > n ? s[..n] + "…" : s;
}
