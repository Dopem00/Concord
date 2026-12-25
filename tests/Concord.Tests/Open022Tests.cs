using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>The points the review of 0.2.2 left open (22 Dec, part C and A13): undo records of a copied MO2 folder, and
/// changes stopped half way.</summary>
public static class Open022Tests
{
    private static void InTemp(Action<string> run)
    {
        var root = Directory.CreateTempSubdirectory("concord-open022-").FullName;
        try { run(root); }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private static string Mo2(string root, string name)
    {
        var mo2 = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(root, "game", "Data"));
        Directory.CreateDirectory(Path.Combine(mo2, "mods"));
        Put(Path.Combine(mo2, "ModOrganizer.ini"), $"[General]\ngamePath={root.Replace('\\', '/')}/game\nselected_profile=Test\n");
        Put(Path.Combine(mo2, "profiles", "Test", "modlist.txt"), "+Armor\r\n");
        Put(Path.Combine(mo2, "profiles", "Test", "plugins.txt"), "");
        Put(Path.Combine(mo2, "profiles", "Test", "loadorder.txt"), "");
        return mo2;
    }

    // ---------------- a copied MO2 folder ----------------

    [Test]
    public static void An_undo_in_a_copied_mo2_folder_changes_the_copy() => InTemp(root =>
    {
        var a = Mo2(root, "A");
        var ws = Workspace.Init(new Instance(a), "Test");
        var patch = Path.Combine(a, "mods", "Patch");
        Put(Path.Combine(patch, "Patch.esp"), "bytes");
        Put(Path.Combine(root, "elsewhere.txt"), "x");
        XfixWriteSession s = new() { Id = "one", When = "2026-12-23T09:00:00", ModDir = patch, Plugin = "Patch.esp", Sha = Ledger.Sha256(Path.Combine(patch, "Patch.esp")) };
        Json.Write(XfixWrite.FileOf(ws.StateDir, "one"), s);

        // a copy, and a copy of that copy
        foreach (var (from, to) in new[] { ("A", "B"), ("B", "C") })
        {
            Stops.CopyAll(Path.Combine(root, from), Path.Combine(root, to));
            var mo2 = Path.Combine(root, to);
            var copy = Workspace.Open(Path.Combine(mo2, Path.GetRelativePath(a, ws.Root)));
            Assert.Equal(Path.Combine(mo2, "mods", "Patch"), XfixWrite.Changes(copy.StateDir).Single().ModDir, $"{to}: the record names the copy's folder");
        }
        var c = Workspace.Open(Path.Combine(root, "C", Path.GetRelativePath(a, ws.Root)));
        XfixWrite.Undo(c.StateDir, Path.Combine(c.Root, "backups"), Path.Combine(c.Root, "ledger", "changes.jsonl"), "one", new HashSet<string>(), "user", DateTime.Now);
        Assert.False(Directory.Exists(Path.Combine(root, "C", "mods", "Patch")), "taken back in the copy, also when it is opened a second time");
        Assert.True(File.Exists(Path.Combine(patch, "Patch.esp")) && File.Exists(Path.Combine(root, "B", "mods", "Patch", "Patch.esp")), "and nowhere else");
        Assert.Equal(patch, XfixWrite.Changes(Workspace.Open(ws.Root).StateDir).Single().ModDir, "the original reads its own");

        // a path outside the MO2 folder, or in one whose name only starts the same, stays
        var f = Path.Combine(c.StateDir, "paths.json");
        Json.Write(f, new List<string> { Path.Combine(root, "elsewhere.txt"), a + "2\\x", a.Replace('\\', '/') + "/mods/x", "A", patch });
        var read = Json.Read<List<string>>(f)!;
        Assert.Equal(string.Join("|", Path.Combine(root, "elsewhere.txt"), a + "2\\x", Path.Combine(root, "C") + "/mods/x", "A", Path.Combine(root, "C", "mods", "Patch")), string.Join("|", read), "only paths in the old folder");
    });

    // ---------------- stopped half way ----------------

    private static string Files(params string[] folders) => string.Join("\n", folders.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories))
        .Where(f => !f.Contains(".concord-backup-")).Order(StringComparer.Ordinal).Select(f => f + " " + Connect.Sha(File.ReadAllBytes(f))));

    /// <summary>A change stopped at each point: the same again finishes it, its undo takes it out; and what is neither the
    /// state before nor the state after is said.</summary>
    private static void StoppedAnywhere(string what, string root, Func<string> state, AppEnv env, Func<bool, ConnectResult> run)
    {
        var before = state();
        var start = Directory.CreateTempSubdirectory("concord-open022-start-").FullName;
        try
        {
            Stops.CopyAll(root, start);
            var after = "";
            foreach (var undo in new[] { false, true })
            {
                foreach (var d in Directory.GetDirectories(root)) Directory.Delete(d, true);
                foreach (var f in Directory.GetFiles(root)) File.Delete(f);
                foreach (var d in Directory.GetDirectories(start, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(root, Path.GetRelativePath(start, d)));
                foreach (var f in Directory.GetFiles(start, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(root, Path.GetRelativePath(start, f)));
                var n = Stops.Each(root, () =>
                {
                    var r = run(false);
                    Assert.Equal("added", r.State, what + ": " + r.Message);
                    after = state();
                    Assert.Equal(0, Connect.Stopped(env).Count, what + ": done, nothing is said");
                }, i =>
                {
                    var now = state();
                    if (now != before && now != after) Assert.Equal(1, Connect.Stopped(env).Count, $"{what}, stop {i}: half done, and said");
                    var r = run(undo);
                    Assert.Equal(0, r.Exit, $"{what}, stop {i}, undo {undo}: {r.State} {r.Message}");
                    Assert.Equal(undo ? before : after, state(), $"{what}, stop {i}: {(undo ? "undo takes all of it out" : "the same again finishes it")} ({r.State})");
                    Assert.Equal(0, Connect.Stopped(env).Count, $"{what}, stop {i}: and nothing is half done any more");
                });
                Assert.True(n >= 3, $"{what}: {n} stops");
            }
        }
        finally { Directory.Delete(start, true); }
    }

    [Test]
    public static void Codex_stopped_at_any_point_is_finished_or_taken_out() => InTemp(t =>
    {
        var root = Path.Combine(t, "pc");
        var plugin = Path.Combine(t, "plugin");
        foreach (var s in new[] { "concord-a", "concord-b" }) Put(Path.Combine(plugin, "skills", s, "SKILL.md"), "# " + s);
        Put(Path.Combine(plugin, "agents", "helper.md"), "---\nname: helper\ndescription: d\n---\nbody");
        var codex = Path.Combine(root, "codex");
        var env = new AppEnv(Path.Combine(root, "home"), Path.Combine(root, "Roaming"), Path.Combine(root, "Local"), n => n == "CODEX_HOME" ? codex : null);
        Directory.CreateDirectory(env.Home);
        Put(Path.Combine(codex, "config.toml"), "model = \"x\"\n");
        Put(Path.Combine(codex, "AGENTS.md"), "mine\n");
        string State() => Files(codex, env.Home);
        ConnectResult Run(string part, bool undo, string exe = @"C:\New\concord.exe") => Connect.Run("codex", part, undo, false, true, false, true, env, exe, plugin, null, false);
        StoppedAnywhere("the guide", root, State, env, undo => Run("guide", undo));
        Assert.Equal(0, Run("guide", true).Exit, "out again");
        StoppedAnywhere("the server", root, State, env, undo => Run("server", undo));
    });

    [Test]
    public static void Claude_Code_stopped_at_any_point_is_finished_or_taken_out() => InTemp(t =>
    {
        var root = Path.Combine(t, "pc");
        var plugin = Path.Combine(t, "plugin");
        Put(Path.Combine(plugin, ".claude-plugin", "marketplace.json"), "{}");
        var bin = Path.Combine(t, "bin");
        Put(Path.Combine(bin, "claude.exe"), "");
        var env = new AppEnv(Path.Combine(root, "home"), Path.Combine(root, "Roaming"), Path.Combine(root, "Local"), n => n == "PATH" ? bin : null);
        Directory.CreateDirectory(env.Home);
        Put(env.ClaudeJson, "{}");
        var real = Connect.RunProgram;
        var refuse = false;
        try
        {
            Connect.RunProgram = (_, a) => refuse && a[1] == "add" ? (1, "refused") : Claude(env, a);
            string State() => Files(env.Home);
            ConnectResult Run(string part, bool undo, bool replace = false) =>
                Connect.Run("claude-code", part, undo, false, true, false, false, env, @"C:\New\concord.exe", plugin, @"C:\hc\housecarl-mcp.exe", false, replace);
            StoppedAnywhere("the server", root, State, env, undo => Run("server", undo));
            StoppedAnywhere("the plugin", root, State, env, undo => Run("plugin", undo));
            Run("plugin", true);
            StoppedAnywhere("houseCARL", root, State, env, undo => Run("housecarl", undo));

            // --replace: the other Concord's entry is out, this one is not in
            const string other = "{\"mcpServers\":{\"concord\":{\"command\":\"C:\\\\Old\\\\concord.exe\",\"args\":[\"mcp\"],\"env\":{\"KEY\":\"a%b|c\"}}}}";
            Put(env.ClaudeJson, other);
            Stops.Each(root, () => Assert.Equal("added", Run("server", false, replace: true).State, "replaced"), i =>
            {
                if (AiApps.Detect(env).First(x => x.Id == "claude-code").ConcordAt == null)
                    Assert.Contains(@"C:\Old\concord.exe", Connect.Stopped(env).Single().Text, $"stop {i}: which server was there is said");
                Run("server", false, replace: true);
                Assert.Equal(@"C:\New\concord.exe mcp", AiApps.Detect(env).First(x => x.Id == "claude-code").ConcordAt!, $"stop {i}: the same again finishes it");
                Assert.True(Directory.GetFiles(Path.GetDirectoryName(Connect.RecordFile(env))!, "claude-code-concord-before*.json").Any(f => File.ReadAllText(f).Contains("a%b|c")), $"stop {i}: and the player's key is still to be had");
            });
            // houseCARL in a new place, with settings the player added to the entry
            Put(env.ClaudeJson, "{}");
            ConnectResult Move(string hc) => Connect.Run("claude-code", "housecarl", false, false, true, false, false, env, @"C:\New\concord.exe", plugin, hc, false);
            Move(@"C:\Old\housecarl-mcp.exe");
            var own = JsonNode.Parse(File.ReadAllText(env.ClaudeJson))!;
            own["mcpServers"]!["housecarl"]!["env"] = new JsonObject { ["KEY"] = "s3cret" };
            own["mcpServers"]!["housecarl"]!["args"] = new JsonArray("--token", "s3cret");
            Put(env.ClaudeJson, own.ToJsonString());
            string[] Kept() => Directory.GetFiles(Path.GetDirectoryName(Connect.RecordFile(env))!, "claude-code-housecarl-before*.json");
            Stops.Each(root, () => Assert.Equal("added", Move(@"C:\New\housecarl-mcp.exe").State, "moved"), i =>
            {
                Assert.False(Connect.Stopped(env).Any(x => x.Text.Contains("s3cret")) || File.ReadAllText(Connect.RecordFile(env)).Contains("s3cret"), $"stop {i}: no value is shown or noted");
                var again = Move(@"C:\New\housecarl-mcp.exe");
                Assert.True(again.State is "added" or "already", $"stop {i}: the same again finishes it: {again.State} {again.Message}");
                var now = JsonNode.Parse(File.ReadAllText(env.ClaudeJson))!["mcpServers"]!["housecarl"]!;
                Assert.Equal(@"C:\New\housecarl-mcp.exe|s3cret|s3cret", $"{now["command"]}|{now["env"]?["KEY"]}|{now["args"]?[1]}", $"stop {i}: with the player's settings");
                Assert.True(AiApps.Detect(env).First(x => x.Id == "claude-code").HouseCarlByConcord, $"stop {i}: still Concord's own entry");
                Assert.Equal(0, Kept().Length + Connect.Stopped(env).Count, $"stop {i}: nothing is left over");
            });
            Put(env.ClaudeJson, other);
            refuse = true;
            var r = Run("server", false, replace: true);
            Assert.Equal("failed", r.State, r.Message);
            Assert.Contains("the entry that was there before is back", r.Message, "said");
            Assert.False(r.Message.Contains("a%b"), "its settings are not printed");
            Assert.Equal(JsonNode.Parse(other)!.ToJsonString(), JsonNode.Parse(File.ReadAllText(env.ClaudeJson))!.ToJsonString(), "with its own settings");
            Assert.Equal(0, Connect.Stopped(env).Count, "nothing half done");
        }
        finally { Connect.RunProgram = real; }
    });

    /// <summary>What `claude mcp` and `claude plugin` do to their files.</summary>
    private static (int, string) Claude(AppEnv env, IReadOnlyList<string> a)
    {
        var plugins = Path.Combine(env.ClaudeDir, "plugins");
        void Edit(string file, Action<JsonObject> change)
        {
            var o = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))!.AsObject() : [];
            change(o);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, o.ToJsonString());
        }
        JsonObject Servers(JsonObject o) => (JsonObject)(o["mcpServers"] ??= new JsonObject());
        void Out(JsonObject o, string server) { Servers(o).Remove(server); if (Servers(o).Count == 0) o.Remove("mcpServers"); }
        void Gone(string file) { File.Delete(file); if (!Directory.EnumerateFileSystemEntries(plugins).Any()) Directory.Delete(plugins); AtomicFile.WrittenForTest?.Invoke(); }
        switch (a[0] + " " + a[1])
        {
            case "mcp add": Edit(env.ClaudeJson, o => Servers(o)[a[4]] = new JsonObject { ["command"] = a[6], ["args"] = new JsonArray([.. a.Skip(7).Select(x => (JsonNode?)x)]) }); break;
            case "mcp add-json": Edit(env.ClaudeJson, o => Servers(o)[a[4]] = JsonNode.Parse(a[5])); break;
            case "mcp remove": Edit(env.ClaudeJson, o => Out(o, a[4])); break;
            case "plugin marketplace" when a[2] == "add":
                if (File.Exists(Path.Combine(plugins, "known_marketplaces.json"))) return (1, "already there");
                Edit(Path.Combine(plugins, "known_marketplaces.json"), o => o["concord"] = new JsonObject { ["source"] = new JsonObject { ["source"] = "directory", ["path"] = a[3] } });
                break;
            case "plugin marketplace": Gone(Path.Combine(plugins, "known_marketplaces.json")); break;
            case "plugin install": Edit(Path.Combine(plugins, "installed_plugins.json"), o => o["plugins"] = new JsonObject { ["concord@concord"] = new JsonArray(new JsonObject()) }); break;
            case "plugin uninstall": Gone(Path.Combine(plugins, "installed_plugins.json")); break;
            default: return (1, "unknown");
        }
        return (0, "");
    }

    [Test]
    public static void The_button_stopped_at_any_point_is_finished_or_taken_out() => InTemp(t =>
    {
        var root = Path.Combine(t, "pc");
        var source = Path.Combine(t, "source");
        foreach (var f in new[] { "__init__.py", "button.py" }) Put(Path.Combine(source, f), "# one " + f);
        var window = Path.Combine(t, "ConcordDesktop.exe");
        Put(window, "");
        var folder = Path.Combine(root, "MO2", "plugins", "concord");
        Directory.CreateDirectory(Path.Combine(root, "MO2", "plugins"));
        var env = new AppEnv(Path.Combine(root, "home"), Path.Combine(root, "Roaming"), Path.Combine(root, "Local"), _ => null);
        ConnectResult Run(bool undo) => Mo2Button.Run(undo, false, true, env, new Mo2Button.Where(Path.Combine(root, "MO2"), "", []), source, window);
        StoppedAnywhere("the button", root, () => Files(Path.Combine(root, "MO2")), env, Run);

        // a newer Concord's files over it: at any point Concord's own, never "edited" or someone else's
        var first = Run(false);
        Assert.Equal("added", first.State, first.Message);
        foreach (var f in new[] { "__init__.py", "button.py" }) Put(Path.Combine(source, f), "# two " + f);
        Stops.Each(root, () => Assert.Equal("added", Run(false).State, "updated"), i =>
        {
            Assert.True(Mo2Button.State(env, folder, source, window) is "old" or "ok", $"update, stop {i}: {Mo2Button.State(env, folder, source, window)}");
            Assert.Equal("removed", Run(true).State, $"update, stop {i}: undo");
            Assert.False(Directory.Exists(folder), $"update, stop {i}: all of it is out");
        });
    });

    [Test]
    public static void A_baseline_stopped_at_any_point_is_the_old_or_the_new_one() => InTemp(root =>
    {
        var ws = Workspace.Init(new Instance(Mo2(root, "A")), "Test");
        Put(Path.Combine(ws.CatalogDir, "Armor", "1.json"), "{}");
        Put(Path.Combine(ws.CatalogDir, "Armor", "2.json"), "{}");
        void Save(string when, string print) => Baselines.Save(ws, new Baseline { Taken = when }, [("Armor", print)]);
        Save("one", "1");
        Stops.Each(ws.Root, () => Save("two", "2"), i =>
        {
            var there = Baselines.Load(ws)?.Taken;
            Assert.True(there is "one" or "two", $"stop {i}: a whole baseline is there ({there})");
            Assert.True(File.Exists(Path.Combine(Baselines.Dir(ws), "catalog", "Armor.json.gz")), $"stop {i}: with its catalogs");
            Save("three", "2");
            Assert.Equal("three", Baselines.Load(ws)!.Taken, $"stop {i}: the next one goes in");
            Assert.Equal(there, Json.Read<Baseline>(Path.Combine(ws.Root, "baseline-previous", "baseline.json"))!.Taken, $"stop {i}: and the one before is kept");
            Assert.False(Directory.Exists(Path.Combine(ws.Root, "baseline-new")), $"stop {i}: no leftover");
        });
        // the half one of a Concord before this one, and a half new one: said, once nobody can be writing it
        File.Delete(Path.Combine(ws.Root, "baseline", "baseline.json"));
        Assert.Null(Baselines.HalfDone(ws), "just written: maybe not done yet");
        Directory.SetLastWriteTimeUtc(Path.Combine(ws.Root, "baseline"), DateTime.UtcNow.AddHours(-1));
        Assert.Contains("still in use", HalfDone.Find(ws, null).Single().Text, "said in plain words");
    });

    [Test]
    public static void The_health_check_says_what_was_left_half_done() => InTemp(root =>
    {
        var ws = Workspace.Init(new Instance(Mo2(root, "A")), "Test");
        var env = new AppEnv(Path.Combine(root, "home"), Path.Combine(root, "Roaming"), Path.Combine(root, "Local"), _ => null);
        Assert.False(HealthCheck.Build(ws, DateTime.Now, env).Lines.Any(l => l.Area == "Half done"), "nothing half done: not a word");
        Directory.CreateDirectory(Path.Combine(root, "A", "mods", "Patch"));
        Json.Write(XfixWrite.FileOf(ws.StateDir, "one"), new XfixWriteSession { Id = "one", ModDir = Path.Combine(root, "A", "mods", "Patch"), Plugin = "Patch.esp", Sha = "x", Unfinished = XfixWrite.Writing });
        Connect.Begin(new ConnectResult { App = "codex", Part = "guide" }, env, "adding Concord's skills to Codex", "concord connect codex --part guide --yes");
        var lines = HealthCheck.Build(ws, DateTime.Now, env).Lines.Where(l => l.Area == "Half done").ToList();
        Assert.Equal("concord xfix undo one --apply|concord connect codex --part guide --yes", string.Join("|", lines.Select(l => l.Next)), "each with its next step");
        Assert.Contains("stopped while it wrote the patch 'Patch'", lines[0].Say, "in plain words");
    });

    [Test]
    public static void A_ledger_line_cut_short_does_not_swallow_the_next_one() => InTemp(root =>
    {
        var file = Path.Combine(root, "changes.jsonl");
        Put(file, "{\"id\":\"cut");
        Ledger.Append(file, [new LedgerEntry { Id = "next", When = "2026-12-23T09:00:00", Kind = "patch", What = "x" }]);
        Assert.True(Ledger.Read(file).Any(e => e.Id == "next"), "the next entry reads");
    });
}
