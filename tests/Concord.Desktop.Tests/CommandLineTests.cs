using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.Wham;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>B3 (22 Dec, the lead's real-window check): the window adds options to a page's command (--workspace, --offline,
/// --progress jsonl) and some commands read their own options and refuse one they do not know, so both Ask Nexus buttons
/// ended with exit 2 and the Running page called that Done. Here every command the window may run goes through
/// CommandPolicy.Build and the runner into the real concord.exe, with the Internet allowed and with Internet = Never.
/// Nothing here asks Nexus: CONCORD_OFFLINE=1 is set for every child, whatever the command line says.</summary>
public static class CommandLineTests
{
    /// <summary>Every command line shape the pages send, and every other subcommand the policy lets a page run. NoRun: why
    /// it is not started here (then only its command line is built).</summary>
    private sealed record Row(string[] Args, string? NoRun = null);

    private const string Game = "acts on the running game or its programs";

    private static readonly Row[] Rows =
    [
        new(["help"]), new(["version"]), new(["--version"]), new(["capabilities", "--json"]), new(["instances", "--json"]), new(["instances", "--json", "--picked", "{ws}"]), new(["instances", "--check", "{ws}", "--json"]),
        new(["init"]), new(["status", "--json"]), new(["status"]), new(["setup"]), new(["setup", "--json", "--mode", "ai"]), new(["setup", "--json", "--mode", "solo"]), new(["setup", "--json", "--mode", "ai", "--apps", "codex"]), new(["setup", "--json", "--apps-only"]),
        new(["inventory"]), new(["deps"]), new(["extract"]), new(["records"]), new(["hccheck"]), new(["menus"]), new(["dlls"]), new(["loot"]),
        new(["which", "scripts/a.pex", "--json"]), new(["which", "scripts/a.pex", "--out", "lookup.jsonl"]), new(["which", "--conflicts"]),
        new(["sheet"]), new(["cosave"]), new(["launch-check"]), new(["profile"]), new(["logs", "where", "--json"]), new(["session", "--list", "--json"]),
        new(["bisect", "--good", "1", "--bad", "2", "--symptom", "a crash"]),
        new(["nexus"]), new(["nexus", "--refresh"]), new(["nexus", "find-file", "A Patch.esp"]), new(["nexus", "dependents", "12604"]), new(["nexus", "dependents", "12604", "--max-pages", "25"]),
        new(["crashes"]), new(["crashes", "verdict", "1", "fixed"]),
        new(["takeout", "Some Mod", "--json"]), new(["takeout", "Some Mod", "--json", "--save", "Save 212"]), new(["takeout", "Some Mod", "--json", "--no-save"]),
        new(["saves"]), new(["saves", "list"]), new(["saves", "Save 212"]), new(["saves", "clean", "Save 212", "--yes"]),
        new(["ledger", "show"]), new(["ledger", "import", "--mo2", "--dry-run"]), new(["ledger", "import", "--mo2"]), new(["ledger", "record", "--kind", "setting", "--what", "a change", "--source", "user", "--why", "a test"]),
        new(["ignore", "list"]), new(["ignore", "add", "Some Mod"]), new(["ignore", "remove", "Some Mod"]),
        new(["updates", "plan"]), new(["update", "status"]), new(["update", "accept", "--why", "a test"]),
        new(["skyrimnet", "audit"]), new(["skyrimnet", "usage"]),
        new(["tools", "list"]), new(["tools", "--json"]), new(["tools", "install", "{zip}", "--name", "resaver", "--dry-run", "--json"]), new(["tools", "install", "{zip}", "--name", "resaver", "--json"]), new(["tools", "install", "{zip}", "--name", "resaver", "--update", "--fingerprint", "--json"]),
        new(["tools", "remove", "resaver", "--json"]), new(["tools", "set", "logs", "{logs}"]), new(["tools", "forget", "resaver"]),
        new(["tools", "open", "resaver", "--json"], "opens a folder window on this PC"),
        new(["tools", "get", "housecarl", "--dry-run", "--json"]), new(["tools", "get", "housecarl", "--json"], "downloads a program"), new(["tools", "get", "housecarl", "--json", "--update"], "downloads a program"),
        new(["tools", "newer", "--json"]), new(["tools", "update", "housecarl", "--dry-run", "--json"]), new(["tools", "update", "housecarl", "--json"], "downloads a program"),
        new(["tools", "back", "housecarl", "--dry-run", "--json"]), new(["tools", "back", "housecarl", "--json"]),
        new(["decide", "show", "--json"]), new(["pin", "list"]), new(["pin", "check"]), new(["redo", "show"]), new(["redo", "check"]), new(["redo", "list"]),
        new(["devbench", "status", "--json"]), new(["devbench", "run", "a-test", "--json", "--set", "a=1"], Game),
        new(["perf", "status", "--json"]), new(["perf", "explain"]), new(["perf", "on", "--until-exit", "--elevated"], Game), new(["perf", "off"], Game), new(["perf", "ab", "--log", "x.csv", "--arm", "A", "--note", "n"], Game),
        new(["test", "plan"]), new(["test", "export"]),
        new(["patches", "local"]), new(["patches", "find", "Mod A", "Mod B"]), new(["patches", "find", "Mod A", "Mod B", "--refresh"]), new(["patches", "status", "--json"]), new(["patches", "refresh"]), new(["patches", "refresh", "--run-xedit"]), new(["patches", "refresh", "--apply"]), new(["patches", "refresh", "--apply", "--shown", "0123456789abcdef"]), new(["patches", "changes", "--json"]), new(["patches", "undo", "20261224-101600-a7b8", "--apply"]), new(["patches", "pool"]), new(["patches", "fomod"]), new(["patches", "facts", "--out", "facts-1.json"]),
        new(["patches", "age", "--facts", "{ws}\\state\\facts-1.json", "--master", "A.esp", "--out", "age-1.json"]), new(["patches", "compare", "--current", "s.json"]),
        new(["patches", "search", "--pair", "A.esp=12=Mod A", "--pair", "B.esp=34=Mod B"]), new(["patches", "candidates", "build"]),
        new(["patches", "candidates", "mark", "candidates.json", "--pair", "A.esp", "B.esp", "--file", "P.esp", "--status", "verified", "--by", "you (Concord Desktop)", "--what", "a test", "--evidence", "https://www.nexusmods.com/skyrimspecialedition/mods/12"]),
        new(["test", "record", "no-such-test", "passed"]),
        new(["patches", "capture", "--patch", "A.esp"]), new(["patches", "track", "--patch", "A.esp"]), 
        new(["patches", "review", "--snapshot", "s.json", "--decision", "checked", "--scope", "records", "--basis", "user-preference", "--reason", "a test", "--by", "user", "--id", "r1", "--reviews", "{ws}\\decisions\\patch-tracking\\reviews.json"]),
        new(["catalog", "status", "--format", "json"]), new(["catalog", "where"]), new(["catalog", "history", "9200", "--format", "json"]), new(["catalog", "search", "Armour", "--format", "json"]),
        new(["catalog", "add", "9200"]), new(["catalog", "refresh", "stale"]), new(["catalog", "page", "9200"]),
        new(["installs", "show", "--json"]), new(["installs", "gaps"]), new(["installs", "choices", "Some Mod"]),
        new(["author", "verify", "--pages", "p.json", "--out", "author-1"]),
        new(["connect", "codex", "--part", "server", "--dry-run", "--json"]), new(["connect", "codex", "--part", "guide", "--agents-note", "--dry-run", "--json"]), new(["connect", "claude-code", "--part", "server", "--replace", "--dry-run", "--json"]), new(["connect", "codex", "--part", "guide", "--undo", "--dry-run", "--json"]), new(["connect", "claude-desktop", "--print"]),
        new(["connect", "codex", "--part", "server", "--yes", "--json"], "changes an AI app's settings"),
        // 0.2.1's commands
        new(["lightid"]), new(["lightid", "--json"]), new(["lost"]), new(["lost", "--json"]), new(["place", "Riverwood", "--json"]), new(["place", "5,-3", "--world", "Skyrim", "--json"]), new(["place", "--crash", "--json"]), new(["place", "--save", "--json"]), new(["health"]), new(["health", "--json"]), new(["health", "plan", "--json"]),
        new(["logs", "check"]), new(["logs", "fix", "papyrus-on"]), new(["logs", "fix", "papyrus-off"]),
        new(["ledger", "since-good", "--json"]), new(["ledger", "since-good", "--json", "--since", "good"]), new(["ledger", "mark-good"]), new(["ledger", "mark-good", "--note", "a test"]),
        new(["ledger", "repair", "--notes", "{notes}", "--dry-run"]), new(["ledger", "repair", "--notes", "{notes}"]),
        new(["eslifier", "slots", "--json"]), new(["eslifier", "slots", "--json", "--no-save", "--no-dlls"]), new(["eslifier", "slots", "--save", "Save 212"]),
        new(["eslifier", "find", "--json"]), new(["eslifier", "check", "--json"]), new(["eslifier", "open", "--launch"], "starts ESLifier"),
        new(["symptom", "list", "--json"]), new(["symptom", "npc-no-attack", "--json"]),
        new(["itm", "status", "--json"]), new(["itm", "check", "--json"]), new(["itm", "plan", "A.esp", "--json"]), new(["itm", "undo", "A.esp"]), new(["itm", "apply", "A.esp"], "starts xEdit"),
        new(["darkface", "status", "--json"]), new(["darkface", "status", "--json", "--all"]), new(["darkface", "explain", "A.esp|000800", "--json"]), new(["darkface", "plan", "--json", "--mod", "Some Mod"]),
        new(["darkface", "apply"]), new(["darkface", "apply", "--mod", "Some Mod"]), new(["darkface", "undo"]),
        new(["crash", "loop", "status", "--json"]), new(["crash", "loop", "plan", "--json"]), new(["crash", "loop", "verify", "--json", "--sessions", "3"]), new(["crash", "loop", "checkin", "--json", "--note", "a test"]),
        new(["bisect", "cell", "status", "--json"]), new(["bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--candidates", "A.esp;B.esp"]), new(["bisect", "cell", "record", "--verdict", "clean"]), new(["bisect", "cell", "abort"]),
        new(["crash", "loop", "track", "--crash-log", "crash-2026-12-22-21-04-11.log", "--fix", "a test"]),
        new(["wontstart", "--json"]), new(["wontstart", "off", "--plugin", "A.esp", "--json"]), new(["wontstart", "off", "--needs", "B.esm", "--apply", "--sha", "3f9a1c5e7b2d4860"]),
        new(["fixit"]), new(["fixit", "files"]), new(["fixit", "files", "--refresh"]), new(["fixit", "links", "--json"]), new(["fixit", "links", "--apply"]), new(["fixit", "changes", "--json"]), new(["fixit", "undo", "20261222-120000-a1b2"]), new(["fixit", "undo", "20261222-120000-a1b2", "--apply"]),
        new(["mo2", "status"]), new(["mo2", "check"]), new(["mo2", "changes", "--json"]), new(["mo2", "list", "--json"]), new(["mo2", "set", "--mod", "Some Mod", "--off", "--with-plugins", "--json"]), new(["mo2", "set", "--mod", "Some Mod", "--on"]), new(["mo2", "set", "--mod", "Some Mod", "--off", "--apply"]),
        new(["mo2", "set", "--plugin", "A.esp", "--before", "B.esp"]), new(["mo2", "set", "--plugin", "A.esp", "--after", "B.esp"]), new(["mo2", "undo", "20261222-120000-a1b2"]), new(["mo2", "undo", "20261222-120000-a1b2", "--apply"]),
        new(["redo", "add", "--mod", "Some Mod", "--file", "a.ini", "--change", "a test", "--set", "fShake=0.0", "--why", "a reason"]), new(["redo", "apply", "--dry-run", "--json"]), new(["redo", "apply", "--yes"]), new(["redo", "undo"]), new(["redo", "undo", "20261222-120000-a1b2", "--yes"]),
        new(["navmesh", "check"]), new(["navmesh", "show"]), new(["navmesh", "list"]), new(["navmesh", "why", "0001A26F"]), new(["navmesh", "diff", "A.esp", "B.esp"]), new(["navmesh", "preflight", "0001A26F"]),
        new(["navmesh", "cells"]), new(["navmesh", "status"]), new(["navmesh", "plan", "nvpp"]), new(["navmesh", "nvpp", "check", "--plugins", "A.esp"]), new(["navmesh", "nvpp", "verify", "--patch", "{new}"]),
        new(["xfix", "assets", "--json"]), new(["xfix", "stacked", "--json", "--plan"]), new(["xfix", "keywords", "--json", "--plan"]), new(["xfix", "gear", "--json", "--plan"]), new(["xfix", "zrange", "--json", "--plan"]),
        new(["xfix", "udr", "--json", "--plan"]), new(["xfix", "write", "zrange", "--json"]), new(["xfix", "write", "zrange", "--apply", "--json"]), new(["xfix", "write", "relevel", "--opt-in-relevel", "--json"]),
        new(["xfix", "changes", "--json"]), new(["xfix", "undo", "20261222-120000-a1b2"]), new(["xfix", "undo", "20261222-120000-a1b2", "--apply"]), new(["xfix", "undo", "20261222-120000-a1b2", "--all"]), new(["xfix", "undo", "20261222-120000-a1b2", "--all", "--apply"]),
        new(["hotkeys"]), new(["hotkeys", "set", "config:skse/plugins/a.ini#Keys.iShow", "--code", "65", "--json"]), new(["hotkeys", "set", "config:skse/plugins/a.ini#Keys.iShow", "--code", "65", "--apply", "--json"]), new(["hotkeys", "changes", "--json"]),
        new(["hotkeys", "undo", "20261222-120000-a1b2"]), new(["hotkeys", "undo", "20261222-120000-a1b2", "--apply"]), new(["hotkeys", "undo", "20261222-120000-a1b2", "--apply", "--changed", "0a1b2c3d4e5f"]), new(["hotkeys", "reapply", "--json"]), new(["hotkeys", "reapply", "--json", "--apply"]),
        new(["clashes", "read", "--mod", "A", "--force", "--json"]), new(["clashes", "mods", "--json"]), new(["clashes", "status", "--json"]), new(["clashes", "decide", "fine", "--mod", "A", "--record", "0A93B4:Skyrim.esm"]),
        new(["clashes", "decide", "later", "--mod", "A", "--card", "loses|look|Plugin.esp|REFR"]), new(["clashes", "fix", "--mod", "A", "--record", "0A93B4:Skyrim.esm", "--dry-run", "--json"]), new(["clashes", "fix", "--mod", "A", "--record", "0A93B4:Skyrim.esm", "--yes", "--json"]),
        new(["clashes", "fix", "--mod", "A", "--card", "loses|look|Plugin.esp|REFR", "--allow-overwrite", "--yes", "--json"]),
        new(["clashes", "fix", "--drop", "--mod", "A", "--record", "0A93B4:Skyrim.esm", "--yes", "--json"]),
        new(["land", "look"]), new(["land", "look", "--dry-run", "--json"]), new(["land", "look", "--allow-overwrite", "--json"]), new(["land", "look", "--yes", "--json"]), new(["land", "status", "--json"]), new(["land", "pick", "--cell", "009751:Skyrim.esm;009752:Skyrim.esm", "--mod", "A", "--use", "--json"]),
        new(["land", "pick", "--cell", "009751:Skyrim.esm", "--keep", "--json"]), new(["land", "pick", "--cell", "009751:Skyrim.esm", "--clear", "--json"]),
        new(["settings", "page", "--json"]), new(["settings", "change", "config:skse/plugins/a.ini#Main.fRain", "--value", "2", "--json"]), new(["settings", "change", "config:skse/plugins/a.ini#Main.fRain", "--value", "2", "--apply", "--json"]),
        new(["settings", "changes", "--json"]), new(["settings", "undo", "20261222-120000-a1b2"]), new(["settings", "undo", "20261222-120000-a1b2", "--apply"]), new(["settings", "undo", "20261222-120000-a1b2", "--apply", "--changed", "0a1b2c3d4e5f"]), new(["settings", "reapply", "--json"]), new(["settings", "reapply", "--apply", "--json"]),
        new(["settings", "export", "--json"]), new(["settings", "compare", "--file", "{recipes}", "--json"]),
        new(["recipe", "plan", "--file", "{recipes}", "--json"]), new(["recipe", "apply", "--json"]), new(["recipe", "list", "--json"]), new(["recipe", "undo", "20261222-120000-123"]), new(["recipe", "undo", "20261222-120000-123", "--apply"]),
        new(["plugin", "update", "A.esp", "{new}", "--old", "{old}", "--map", "{map}", "--json"]), new(["plugin", "write", "A.esp", "{new}", "--old", "{old}", "--map", "{map}", "--json"]),
        new(["plugin", "write", "A.esp", "{new}", "--old", "{old}", "--yes", "--json"]), new(["plugin", "changes", "--json"]), new(["plugin", "undo", "20261222-120000-a1b2", "--dry-run"]), new(["plugin", "undo", "20261222-120000-a1b2"]),
    ];

    /// <summary>0.2.1's command lines the window never sends (it refuses them, or no card has them): run as a terminal or an
    /// AI app would, with the same --workspace, --offline and --progress jsonl.</summary>
    private static readonly Row[] OutsideTheWindow =
    [
        new(["installs", "join", "--dry-run"]), new(["installs", "join"]), new(["installs", "import-ric", "--ric-dir", "{logs}"]),
        new(["mo2", "queue", "{queue}"]), new(["mo2", "queue", "{queue}", "--apply", "--json"]), new(["mo2", "begin", "--reason", "test"]), new(["mo2", "end"]), new(["mo2", "rollback"]),
        new(["recipe", "plan", "--file", "{recipes}", "--mod-folder", "A Folder", "--allow-overwrite"]),
        new(["plugin", "write", "A.esp", "{new}", "--old", "{old}", "--in-place", "--esl", "--allow-overwrite"]), new(["plugin", "diff", "{old}", "{new}", "--map", "{map}"]),
        new(["fixit", "list"]), new(["logs", "where"]), new(["logs", "keep", "--json"]), new(["health", "fix", "--id", "no-such-fix", "--dry-run", "--json"]),
        new(["redo", "import", "{notes}"]), new(["redo", "drop", "no-such-id"]),
        new(["crash", "loop", "track", "--signature", "S", "--cause", "Test", "--fix", "x"]), new(["bisect", "cell", "init", "--cell", "0001A26F", "--candidates", "A.esp,B.esp"]), new(["bisect", "cell", "next"]), new(["bisect", "cell", "abort"]),
        new(["bisect", "objects", "0001A26F", "--start"]), new(["bisect", "objects", "0001A26F", "--status"]),
        new(["navmesh", "nvpp", "patch", "--plugins", "A.esp", "--out", "{logs}\\P.esp", "--dry-run"]),
        new(["xfix", "missing-assets"]), new(["xfix", "stacked-duplicates"]), new(["xfix", "invalid-keywords"]), new(["xfix", "npc-gear-duplicates"]), new(["xfix", "z-range"]), new(["xfix", "relevel"]),
        new(["settings", "find", "fRain"]), new(["settings", "set", "fRain", "2"]),
    ];

    /// <summary>The words a command says when it does not take an option (or a command line) it was given.</summary>
    private static readonly Regex NotTaken = new(@"--?[\w-]+'? is not an? .*option|is not an option|unknown option|unknown command|needs a value|takes --.* only|usage: concord ", RegexOptions.IgnoreCase);

    internal static string? Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Concord", "Concord.csproj"))) return d.FullName;
        return null;
    }

    private static readonly HashSet<string> AllCapabilities = typeof(Capability).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToHashSet();

    private sealed class Bench
    {
        public required string Concord, Scratch, Logs, Zip;
        /// <summary>The files the user would pick, by their name in a row.</summary>
        public Dictionary<string, string> Files { get; } = [];
        public required WorkspaceChoice Ws;

        public string[] Fill(string[] args) => [.. args.Select(a => Files.Aggregate(a.Replace("{ws}", Ws.Root).Replace("{logs}", Logs).Replace("{zip}", Zip), (x, f) => x.Replace("{" + f.Key + "}", f.Value)))];

        public RunContext Ctx(bool online) => new() { Workspace = Ws, Online = online, Capabilities = AllCapabilities, InheritedEnv = _ => null, HouseCarl = Path.Combine(Scratch, "no-housecarl.exe") };

        public async Task<(RunResult Result, string Text)> Run(IReadOnlyList<string> argv, IReadOnlyDictionary<string, string?> env)
        {
            var e = new Dictionary<string, string?>(env, StringComparer.OrdinalIgnoreCase)
            {
                ["LOCALAPPDATA"] = Path.Combine(Scratch, "la"), ["APPDATA"] = Path.Combine(Scratch, "ra"), ["USERPROFILE"] = Path.Combine(Scratch, "home"),
                ["CONCORD_OFFLINE"] = "1", ["CONCORD_MO2_LOCK"] = Path.Combine(Scratch, "MO2_WRITE.lock"),
            };
            var lines = new List<string>();
            var h = new ConcordRunner(Concord).Start(argv, e, Ws.Root, ev => { if (ev is RunEvent.Output o) lock (lines) lines.Add(o.Line); });
            var done = await Task.WhenAny(h.Completion, Task.Delay(TimeSpan.FromMinutes(2)));
            if (done != h.Completion) { await h.StopAsync(TimeSpan.Zero); throw new AssertException($"did not end in 2 minutes: concord {string.Join(" ", argv)}"); }
            var r = await h.Completion;
            lock (lines) return (r, string.Join("\n", lines.Append(r.ErrorLine ?? "")));
        }
    }

    /// <summary>A small made-up list set up in scratch folders, with the game's logs folder set there too (a My Games folder
    /// of this PC is never read).</summary>
    private static async Task<Bench> MakeBench()
    {
        var repo = Repo() ?? throw new AssertException("not run from the source tree");
        var exe = new[] { "Release", "Debug" }.OrderBy(c => AppContext.BaseDirectory.Contains($@"\{c}\", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(c => Path.Combine(repo, "src", "Concord", "bin", c, "net10.0", "concord.exe")).FirstOrDefault(File.Exists)
            ?? throw new AssertException("no built concord.exe: build src\\Concord first");
        var scratch = Temp.Dir("allcmds");
        foreach (var d in new[] { "la", "ra", "home", "logs" }) Directory.CreateDirectory(Path.Combine(scratch, d));
        var zip = Path.Combine(scratch, "tool.zip");
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("readme.txt").Open())) w.Write("not a tool");
        var b = new Bench { Concord = exe, Scratch = scratch, Logs = Path.Combine(scratch, "logs"), Zip = zip, Ws = WorkspaceChoice.For(Fake.Instance("Main"), "Main") };
        foreach (var (name, file, text) in new[] { ("new", "New.esp", ""), ("old", "Old.esp", ""), ("map", "map.csv", "old_id,new_id,type,editorid\n"), ("recipes", "recipes.json", "{}"),
                     ("queue", "queue.json", "[]"), ("notes", "notes.md", "## Some Mod\na note\n") })
        {
            b.Files[name] = Path.Combine(scratch, file);
            File.WriteAllText(b.Files[name], text);
        }
        foreach (var args in new[] { new[] { "tools", "set", "logs", b.Logs }, ["init"], ["extract"] })
        {
            var (argv, env) = CommandPolicy.Build(args, b.Ctx(online: false));
            var (r, text) = await b.Run(argv, env);
            Assert.True(r.Outcome is Outcome.Ok or Outcome.Warnings, $"the made-up list: concord {string.Join(" ", args)}: exit {r.Code}: {text}");
        }
        return b;
    }

    [Test]
    public static async Task Every_command_takes_the_options_the_window_adds()
    {
        var b = await MakeBench();
        var bad = new List<string>();
        var ran = 0;
        // several at a time (each is a process of its own; the writers wait for each other)
        await Parallel.ForEachAsync(Rows.Select(r => (Row: r, Window: true)).Concat(OutsideTheWindow.Select(r => (Row: r, Window: false))), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (item, _) =>
        {
            var row = item.Row;
            var args = b.Fill(row.Args);
            var lines = new List<(List<string> Argv, Dictionary<string, string?> Env)>();
            if (!item.Window) lines.Add(([.. args, "--workspace", b.Ws.Root, "--offline", "--progress", "jsonl"], CommandPolicy.Build(["status"], b.Ctx(online: false)).Env));
            else foreach (var online in new[] { true, false })
            {
                var built = CommandPolicy.Build(args, b.Ctx(online));
                if (!lines.Any(l => l.Argv.SequenceEqual(built.Argv))) lines.Add(built);
            }
            if (args[0] is "nexus" or "extract" || args[0] == "updates") Assert.Equal(2, lines.Count, $"{args[0]}: Internet = Never adds --offline");
            if (row.NoRun != null) return;
            foreach (var (argv, env) in lines)
            {
                var (r, text) = await b.Run(argv, env);
                Interlocked.Increment(ref ran);
                if (text.Split('\n').FirstOrDefault(l => NotTaken.IsMatch(l)) is { } said && args[0] != "help") lock (bad) bad.Add($"concord {string.Join(" ", argv)}\n      exit {r.Code}: {said}");
                // a step this made-up list cannot do (no houseCARL, no save) says so plainly, never as a crash of Concord
                if (text.Contains("this is a bug in Concord")) lock (bad) bad.Add($"concord {string.Join(" ", argv)}\n      {r.ErrorLine}");
                if (r.Outcome is Outcome.Busy or Outcome.Killed) lock (bad) bad.Add($"concord {string.Join(" ", argv)}: {r.Outcome}");
            }
        });
        Assert.True(bad.Count == 0, $"{bad.Count} of {ran} command lines were not taken:\n    " + string.Join("\n    ", bad));
        Assert.True(ran > 200, $"{ran} command lines ran");
        Console.WriteLine($"    {ran} command lines ran through concord.exe");

        // the test sees a refusal: an option no command has, on each command that reads its own options
        foreach (var args in new[] { new[] { "nexus", "find-file", "A.esp" }, ["nexus", "dependents", "12604"], ["catalog", "status"], ["author", "verify"], ["patches", "local"], ["patches", "age"],
                     ["patches", "track", "--patch", "A.esp"], ["patches", "candidates", "build"] })
        {
            var (argv, env) = CommandPolicy.Build([.. args, "--bogus-option", "x"], b.Ctx(online: false));
            var (r, text) = await b.Run(argv, env);
            Assert.True(text.Split('\n').Any(l => NotTaken.IsMatch(l)), $"the test sees that concord {string.Join(" ", args)} refuses an option: {text}");
            Assert.Equal(Outcome.Failed, r.Outcome, $"and the window calls a refused option failed: concord {string.Join(" ", args)} (exit {r.Code}, key {r.ErrorKey})");
        }
    }

    /// <summary>The table has every command and subcommand the policy names, every one a page sends and every option a page
    /// sends: a new one has to be added there.</summary>
    [Test]
    public static void The_table_has_every_command_the_window_can_send()
    {
        var pairs = Rows.Select(r => (Cmd: r.Args[0], Sub: r.Args.Length > 1 ? r.Args[1] : null)).ToHashSet();
        bool Has(string cmd, string? sub = null) => sub == null ? pairs.Any(p => p.Cmd == cmd) : pairs.Contains((cmd, sub));
        var missing = CommandPolicy.AllChecks.Concat(CommandPolicy.AllLong).Where(c => !Has(c)).ToList();
        foreach (var subs in new[] { CommandPolicy.ReadSubs, CommandPolicy.WriteSubCommands })
            foreach (var (cmd, list) in subs)
                missing.AddRange(list.Where(s => !Has(cmd, s)).Select(s => cmd + " " + s));
        // the lines the policy holds word for word, each with every option it lets through
        foreach (var (cmd, sub, opts) in CommandPolicy.ShapedLines)
        {
            // an entry with no subcommand is the bare command, never one of its subcommands
            var rows = Rows.Where(r => sub.Length == 0 ? r.Args[0] == cmd && (r.Args.Length == 1 || r.Args[1].StartsWith("--"))
                : string.Join(" ", r.Args.Append("")).StartsWith($"{cmd} {sub} ", StringComparison.Ordinal)).ToList();
            if (rows.Count == 0) missing.Add($"{cmd} {sub}");
            else missing.AddRange(opts.Where(x => !rows.Any(r => r.Args.Contains(x))).Select(x => $"{cmd} {sub} {x}"));
        }
        missing.AddRange(CommandPolicy.NavmeshReadSubs.Where(x => !Has("navmesh", x)).Select(x => "navmesh " + x));
        Assert.True(Has("devbench", "run") && Has("tools", "install"), "the long subcommands");

        var web = Path.Combine(Repo() ?? throw new AssertException("not run from the source tree"), "src", "Concord.Desktop", "web");
        var known = pairs.Select(p => p.Cmd).ToHashSet();
        var options = Rows.SelectMany(r => r.Args).Where(a => a.StartsWith("--")).ToHashSet();
        // set by the host itself, or never a concord option
        string[] host = ["--workspace", "--instance", "--profile", "--no-default", "--default-if-none", "--offline"];
        foreach (var f in Directory.EnumerateFiles(web, "*.js", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(web, f);
            if (Regex.IsMatch(rel, @"(^|\\)(_local|tests|data)\\|sample|fake-adapter|js\\app\.js|js\\bridge\.js")) continue;
            var text = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(text, "\\[\"([a-z-]+)\"(?:, ?\"([a-z][a-z-]*)\")?"))
            {
                var (cmd, sub) = (m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : null);
                if (sub is not (null or "grey") && known.Contains(cmd) && !known.Contains(sub) && !Has(cmd, sub) && cmd != "which" && !(cmd == "setup" && sub == "settings") && !(cmd == "settings" && sub == "copy") && !(cmd == "lost" && sub == "partly" && rel.EndsWith("page.js")) && !(cmd == "update" && sub == "hand")) missing.Add($"{cmd} {sub} ({rel})");
            }
            foreach (Match m in Regex.Matches(text, "\"(--[a-z0-9-]+)\""))
                if (!options.Contains(m.Groups[1].Value) && !host.Contains(m.Groups[1].Value)) missing.Add($"{m.Groups[1].Value} ({rel})");
        }
        // 0.2.1's commands as concord.exe itself lists them (Program.Subcommands): in one of the two tables
        var program = File.ReadAllText(Path.Combine(Repo()!, "src", "Concord", "Program.cs"));
        var all = pairs.Concat(OutsideTheWindow.Select(r => (Cmd: r.Args[0], Sub: (string?)r.Args[1]))).ToHashSet();
        foreach (var cmd in new[] { "navmesh", "plugin", "mo2", "fixit", "wontstart", "itm", "redo", "logs", "installs", "xfix", "eslifier", "darkface", "recipe", "crash", "health", "hotkeys", "settings" })
        {
            var list = Regex.Match(program, $@"\[""{cmd}""\] = \[([^\]]*)\]");
            Assert.True(list.Success, $"Program.cs lists {cmd}'s subcommands");
            missing.AddRange(Regex.Matches(list.Groups[1].Value, "\"([a-z-]+)\"").Select(m => m.Groups[1].Value).Where(x => !all.Contains((cmd, x))).Select(x => $"{cmd} {x} (Program.cs)"));
        }
        Assert.True(missing.Count == 0, "not in the table: " + string.Join("; ", missing.Distinct()));
    }

    /// <summary>Exit 2 is two things: a check that ended with findings (done) and a command that refused what it was given
    /// (failed). The key or the refusal line tells them apart.</summary>
    [Test]
    public static void A_refusal_is_failed_and_findings_are_done()
    {
        Assert.Equal(Outcome.Warnings, Outcome.For(2, false, false, null), "findings: exit 2 alone");
        Assert.Equal(Outcome.Warnings, Outcome.For(2, false, false, "3 plugins have a missing master"), "findings with a line");
        Assert.Equal(Outcome.Failed, Outcome.For(2, false, false, "--x is not a catalog option", Outcome.KeyRefused), "the key says refused");
        Assert.Equal(Outcome.Failed, Outcome.For(2, false, false, "asked nobody", Outcome.KeyOfflineNoAnswer), "a lookup that asked nobody");
        Assert.Equal(Outcome.Failed, Outcome.For(2, false, false, "x", null, refused: true), "an older concord.exe's REFUSED line");
        Assert.Equal(Outcome.Warnings, Outcome.For(1, false, false, "asked", Outcome.KeyIncomplete), "a saved answer that is not complete");
        Assert.Equal(Outcome.Failed, Outcome.For(1, false, false, "x"), "exit 1");
        Assert.True(Outcome.IsRefusalLine("error: --x is not a catalog option") && Outcome.IsRefusalLine("REFUSED: no plugin A.esp"), "the refusal lines");
        Assert.False(Outcome.IsRefusalLine("ReSaver++: 3 errors found") || Outcome.IsRefusalLine("no error: all fine"), "not a line that only has the word");
    }

    private const string OneFile = """{"data":{"modFileContents":{"totalCount":1,"nodes":[{"modId":9200,"fileId":5,"filePath":"A Patch.esp","fileSize":"42"}]}}}""";
    private const string OneDependent = """{"data":{"legacyModsByDomain":{"nodes":[{"name":"SkyUI","modRequirements":{"modsRequiringThisMod":{"totalCount":1,"nodes":[{"modId":"9200","modName":"A Mod","gameId":"1704","notes":null}]}}}]}}}""";

    /// <summary>Both Ask Nexus buttons end to end: the page's run message through the host into the real concord.exe. With a
    /// saved answer (Internet = Never) the run ends well and the page's answer file is there; without one it is failed with
    /// the key the page explains, never done.</summary>
    [Test]
    public static async Task Both_Ask_Nexus_buttons_end_with_an_answer_or_a_reason()
    {
        var b = await MakeBench();
        foreach (var (args, query, other) in new[]
                 {
                     (new[] { "nexus", "find-file", "A Patch.esp" }, Wham.SearchFilesQuery("A Patch.esp"), new[] { "nexus", "find-file", "Another.esp" }),
                     (["nexus", "dependents", "12604"], Wham.DependentsQuery(12604), ["nexus", "dependents", "4711"]),
                 })
        {
            // no answer yet: failed, with the reason's key, whatever the setting that made it offline
            foreach (var online in new[] { true, false })
            {
                var (argv, env) = CommandPolicy.Build(args, b.Ctx(online));
                var (r, text) = await b.Run(argv, env);
                Assert.Equal(Outcome.Failed, r.Outcome, $"no answer: failed, not done ({string.Join(" ", argv)}): exit {r.Code}, {text}");
                Assert.Equal(Outcome.KeyOfflineNoAnswer, r.ErrorKey, "with the key the page explains: " + text);
                Assert.True((r.ErrorLine ?? "").Contains("Nexus was not asked"), "and its line: " + r.ErrorLine);
            }
            // an earlier lookup's saved answer: Concord's own record of made-up Nexus replies (no network)
            var saved = NexusLookup.Discover(query, (q, _, _) => Task.FromResult(new NexusReply(200, "OK", null, q == NexusLookup.FilesQuery ? OneFile : OneDependent, null, null, TimeSpan.Zero)), (_, _) => Task.CompletedTask);
            Wham.WriteNew(Path.Combine(b.Ws.Root, "decisions", "patch-search", "wham", $"answer-{args[1]}.json"), saved);
            foreach (var online in new[] { true, false })
            {
                var (argv, env) = CommandPolicy.Build(args, b.Ctx(online));
                var (r, text) = await b.Run(argv, env);
                Assert.Equal(Outcome.Ok, r.Outcome, $"the saved answer: done ({string.Join(" ", argv)}): exit {r.Code}, {text}");
                Assert.True(text.Contains("9200"), "and it is shown: " + text);
            }
            var no = CommandPolicy.Build(other, b.Ctx(online: false));
            Assert.Equal(Outcome.KeyOfflineNoAnswer, (await b.Run(no.Argv, no.Env)).Result.ErrorKey, "another question has no answer from it");
        }
    }
}
