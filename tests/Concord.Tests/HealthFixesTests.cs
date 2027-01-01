using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The health fix plan (ROADMAP 4.2, HealthFixes): every check's note as fixes worst first, with command, safety
/// tier and undo; a fresh workspace is clean; stale and damaged notes are named; 'health fix' runs only reads, previews and
/// copies and refuses every write with its exact apply command.</summary>
public static class HealthFixesTests
{
    /// <summary>A workspace on a fake MO2 instance in a temp folder (no inventory run: the plan reads notes only).</summary>
    private sealed class Mini : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-healthfix-").FullName;
        public readonly Workspace Ws;
        public string MyGames => Path.Combine(Root, "My Games");

        public Mini()
        {
            var game = Path.Combine(Root, "game");
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            File.WriteAllText(Path.Combine(Root, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
            Directory.CreateDirectory(Path.Combine(Root, "profiles", "Test"));
            File.WriteAllText(Path.Combine(Root, "profiles", "Test", "modlist.txt"), "");
            File.WriteAllText(Path.Combine(Root, "profiles", "Test", "plugins.txt"), "");
            Directory.CreateDirectory(Path.Combine(Root, "mods"));
            Ws = Workspace.Init(new Instance(Root), "Test", Path.Combine(Root, "ws"));
            Directory.CreateDirectory(Ws.StateDir);
        }

        public string State(string rel) => Path.Combine(Ws.StateDir, rel);

        public void Text(string rel, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(State(rel))!);
            File.WriteAllText(State(rel), text);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static readonly DateTime Now = DateTime.Now;

    /// <summary>Every kind of finding at once: a crash with a published fix, no crash logger + Papyrus left on, a session
    /// not copied, a missing master, broken links, dark faces, a stale ITM copy, plugin slots over the limit.</summary>
    private static void Mixed(Mini m)
    {
        var fix = new KnownFixRef("door-fix", "Door Path Null Cell Fix", "https://example.invalid/door", false, "KNOWN FIX: crashes at a door", "rules");
        Json.Write(m.State("crashes.json"), new CrashReport
        {
            Logs = 2, Parsed = 2,
            Groups = [new CrashGroup { Number = 1, Location = "SkyrimSE.exe+123", Files = ["a.log", "b.log"], Counts = true, KnownFixes = [fix] }],
        });
        Json.Write(m.State("logging.json"), new LoggingReport
        {
            MyGames = m.MyGames,
            Findings =
            [
                new("crash-logger", "needs", "No crash logger", "A crash leaves no log.", Do: "Install Crash Logger SSE AE VR through Mod Organizer.", Link: LoggingCheck.CrashLoggerPage),
                new("crash-logger-load", "needs", "Crash Logger did not load", "SKSE refused it.", Do: "Get the Crash Logger file for your game version.", Link: LoggingCheck.CrashLoggerPage),
                new("papyrus", "look", "Papyrus logging is on", "It costs speed.", Fix: "papyrus-off"),
            ],
        });
        Directory.CreateDirectory(Path.Combine(m.MyGames, "SKSE"));
        File.WriteAllText(Path.Combine(m.MyGames, "SKSE", "skse64.log"), "checking plugin X.dll\n");
        Json.Write(m.State("health.json"), new JsonObject { ["missing_masters"] = new JsonArray("Foo.esp needs Bar.esm (not active)") });
        var face = new HcFinding("facegen", "split_bake", "Skyrim.esm", "01328D:Skyrim.esm", "Lydia", "NPC_", null, null, null, null);
        var advisory = new HcFinding("facegen", "inert", "Skyrim.esm", "01328E:Skyrim.esm", "Other", "NPC_", null, null, null, null);
        var dangling = new HcFinding("errors", "dangling", "A.esp", "000801:A.esp", null, "WEAP", "000999:Gone.esp", null, null, null);
        Json.Write(m.State("hccheck.json"), new HcCheckReport(Now.ToString("s"), "test", false, 1, 4, 4,
            [new HcPluginRow("A.esp", "Mod A", new Dictionary<string, int> { ["dangling"] = 3 }, 0, 0, [], [face, advisory, dangling])], [], [], Faces: true));
        m.Text("itm-check.md", "# ITM cleaned copies: 2, 1 to look at\n\n## Foo.esp - STALE\n- folder: x\n\n## Ok.esp - ok\n- folder: y\n");
        Json.Write(m.State("eslifier-slots.json"), new EslSlotsReport { Full = 260, Light = 10, Pressure = "over", FlagOnly = 12, NeedsCompacting = 3 });
    }

    [Test]
    public static void Broken_links_only_in_navmesh_lists_get_a_step_to_look_and_no_patch()
    {
        using var m = new Mini();
        Json.Write(m.State("hccheck.json"), new HcCheckReport(Now.ToString("s"), "test", false, 1, 4, 4,
            [new HcPluginRow("A.esp", "Mod A", new Dictionary<string, int> { ["navmesh"] = 1 }, 0, 0, [], [])], [], []));
        var a = HealthFixes.Build(m.Ws, Now).Actions.Single();
        Assert.Equal("navmesh-lists ReadOnly", $"{a.Id} {a.Tier}", "the walking paths, not a patch of links");
        Assert.Contains("1 plugin with", a.Title, "how many");
    }

    [Test]
    public static void Empty_FreshWorkspaceLooksClean()
    {
        using var m = new Mini();
        var p = HealthFixes.Build(m.Ws, Now);
        Assert.Equal(0, p.Actions.Count, "no note, no fix");
        Assert.Contains("Nothing found in what was checked", p.Summary, "nothing was checked, so nothing is called clean");
        Assert.True(p.Sources.Count > 5 && p.Sources.All(s => s.State == "never"), "every check named as not run: " + string.Join(", ", p.Sources.Select(s => $"{s.Name}={s.State}")));
        Assert.Contains("concord crashes", p.Sources.Single(s => s.Name == "crashes").Say, "the never-run note names its command");
        Assert.Contains("not run yet", p.Summary, "the summary says checks have not run");
        var text = HealthFixes.Render(p);
        Assert.Contains("Checks to run first", text, "the rendering lists them");
        // a fix asked for on an empty plan: unknown, nothing run
        var r = HealthFixes.Fix(p, "logs-keep", false, false, _ => throw new AssertException("must not run"));
        Assert.Equal("unknown", r.Outcome, "no such fix");
    }

    [Test]
    public static void Mixed_WorstFirstWithEverySource()
    {
        using var m = new Mini();
        Mixed(m);
        var p = HealthFixes.Build(m.Ws, Now, new HealthFixOptions(MyGames: m.MyGames));
        var ids = p.Actions.Select(a => a.Id).ToList();
        foreach (var want in new[] { "crash-fixes", "logs-crash-logger", "logs-papyrus", "logs-keep", "fixit-masters", "fixit-links", "darkface-plan", "itm-stale", "eslifier-slots" })
            Assert.True(ids.Contains(want), $"{want} in the plan: {string.Join(", ", ids)}");
        for (var i = 1; i < p.Actions.Count; i++)
            Assert.True(p.Actions[i - 1].Severity <= p.Actions[i].Severity, $"worst first: {string.Join(", ", p.Actions.Select(a => $"{a.Id}:{a.Severity}"))}");
        Assert.Equal(HealthSeverity.Critical, p.Actions[0].Severity, "a critical one first");
        Assert.Equal(HealthSeverity.Info, p.Actions[^1].Severity, "the log copy last");
        Assert.Equal("logs-keep", p.Actions[^1].Id, "info: the session copy");
        // the same thing from two findings: one fix (crash logger missing + not loading)
        Assert.Equal(1, ids.Count(x => x == "logs-crash-logger"), "deduplicated");
        Assert.Equal(2, p.Actions.Single(a => a.Id == "logs-crash-logger").Steps.Count(s => s.Contains("Crash Logger")), "both steps kept");
        Assert.Equal(1, p.Actions.Single(a => a.Id == "darkface-plan").Title.Count(char.IsDigit), "one dark face (the advisory kind is left out)");
        Assert.Contains("Foo.esp (STALE)", p.Actions.Single(a => a.Id == "itm-stale").Why, "the stale ITM copy named");
        Assert.Equal(p.Critical, p.Actions.Count(a => a.Severity == HealthSeverity.Critical), "critical count");
        Assert.True(p.Critical >= 3, "crash fix, masters, slots: critical");
        Assert.Contains($"Health fix plan: {p.Actions.Count} issues ({p.Critical} critical, {p.Warnings} warnings)", p.Summary, "summary: " + p.Summary);
        Assert.Contains($"{p.CanPreview} can preview right now, {p.External} need an external download", p.Summary, "summary: " + p.Summary);
        // within a severity, what Concord can do comes before the outside steps
        var crit = p.Actions.Where(a => a.Severity == HealthSeverity.Critical).ToList();
        Assert.True(crit.SkipWhile(a => a.Tier != HealthTier.ExternalTool).All(a => a.Tier == HealthTier.ExternalTool), "outside steps last within critical");
        var text = HealthFixes.Render(p);
        Assert.Contains("concord darkface apply", text, "the write named");
        Assert.Contains("Undo:", text, "each with its undo");
        if (Environment.GetEnvironmentVariable("CONCORD_SHOW_HEALTH") == "1") Console.WriteLine(text);
    }

    [Test]
    public static void SafetyTiers_NoWriteRunsAndEveryFixHasAnUndo()
    {
        using var m = new Mini();
        Mixed(m);
        var p = HealthFixes.Build(m.Ws, Now, new HealthFixOptions(MyGames: m.MyGames));
        foreach (var a in p.Actions)
        {
            Assert.True(a.Undo.Length > 0, $"{a.Id} has an undo");
            Assert.True(a.Runs.All(r => !HealthFixes.IsWrite(r)), $"{a.Id}: no write among its runs ({string.Join("; ", a.Runs.Select(HealthFixes.CommandLine))})");
            Assert.Equal(a.Tier is HealthTier.ReadOnly or HealthTier.SafeCopy, a.AutoRun, $"{a.Id}: auto-run only for read-only and safe copies");
            if (a.Tier == HealthTier.ExternalTool) Assert.Equal(0, a.Runs.Count, $"{a.Id}: nothing for Concord to run outside");
        }
        Assert.Equal(HealthTier.PreviewRequired, p.Actions.Single(a => a.Id == "darkface-plan").Tier, "dark faces: preview first");
        Assert.Equal(HealthTier.PreviewRequired, p.Actions.Single(a => a.Id == "fixit-masters").Tier, "masters: mo2 set preview first");
        Assert.Equal(HealthTier.SafeCopy, p.Actions.Single(a => a.Id == "logs-keep").Tier, "log copies: a safe copy");
        Assert.Equal(HealthTier.ExternalTool, p.Actions.Single(a => a.Id == "eslifier-slots").Tier, "ESLifier: outside");
        Assert.Equal(HealthTier.ReadOnly, p.Actions.Single(a => a.Id == "logs-papyrus").Tier, "papyrus: the guided lines only");

        // a write asked for: refused, nothing run, the exact apply named
        var ran = new List<string>();
        int Run(string[] a) { ran.Add(string.Join(" ", a)); return 0; }
        var r = HealthFixes.Fix(p, "darkface-plan", false, true, Run);
        Assert.Equal("refused", r.Outcome, "--apply refused");
        Assert.Equal(0, ran.Count, "nothing ran");
        Assert.Contains("concord darkface apply", r.Say, "the apply command named");
        Assert.Contains("concord darkface plan", r.Say, "the preview named");
        Assert.True(r.Exit != 0, "a refusal is no success");

        // the preview runs, the apply does not
        r = HealthFixes.Fix(p, "darkface-plan", false, false, Run);
        Assert.Equal("ran", r.Outcome, "the preview ran");
        Assert.Equal("darkface plan", ran.Single(), "only the preview");
        Assert.Contains("nothing changed", r.Say, "said so");
        Assert.Equal("concord darkface apply", r.ApplyCommand, "the apply is the user's");

        // outside steps: shown, never run
        ran.Clear();
        r = HealthFixes.Fix(p, "eslifier-slots", false, false, Run);
        Assert.Equal("steps", r.Outcome, "outside: the steps");
        Assert.Equal(0, ran.Count, "ESLifier is not started");

        // a plan whose step would write (a bug or a hand-edited plan): refused before anything runs
        var bad = new HealthActionPlan { Actions = [new HealthAction { Id = "x", Tier = HealthTier.ReadOnly, Runs = [["darkface", "apply"]], Undo = "u" }] };
        r = HealthFixes.Fix(bad, "x", false, false, Run);
        Assert.Equal("refused", r.Outcome, "a writing step is refused");
        Assert.Equal(0, ran.Count, "and not run");
        Assert.True(HealthFixes.IsWrite(["fixit", "links", "--apply"]) && HealthFixes.IsWrite(["saves", "clean", "S", "--yes"]) && HealthFixes.IsWrite(["itm", "undo", "A.esp"]),
            "writes recognised");
        Assert.False(HealthFixes.IsWrite(["fixit", "links"]) || HealthFixes.IsWrite(["mo2", "set", "--plugin", "A.esp", "--off"]) || HealthFixes.IsWrite(["logs", "keep"]),
            "previews and copies are no writes");
    }

    [Test]
    public static void DryRun_RunsNothingAndJsonRoundTrips()
    {
        using var m = new Mini();
        Mixed(m);
        var p = HealthFixes.Build(m.Ws, Now, new HealthFixOptions(MyGames: m.MyGames));
        var r = HealthFixes.Fix(p, "logs-keep", true, false, _ => throw new AssertException("a dry run runs nothing"));
        Assert.Equal("dry-run", r.Outcome, "dry run");
        Assert.Contains("concord logs keep", r.Say, "names what it would run");
        var json = JsonSerializer.Serialize(p, Json.Options);
        Assert.Contains("\"severity\": \"Critical\"", json, "severity as a word");
        Assert.Contains("\"tier\": \"PreviewRequired\"", json, "tier as a word");
        Assert.Contains("\"auto_run\": true", json, "auto-run in the JSON");
        Assert.Contains("\"apply_command\": \"concord darkface apply\"", json, "the apply command");
        var back = Assert.NotNull(JsonSerializer.Deserialize<HealthActionPlan>(json, Json.Options), "read back");
        Assert.Equal(p.Actions.Count, back.Actions.Count, "same fixes");
        Assert.Equal(p.Actions[0].Id, back.Actions[0].Id, "same order");
        Assert.Equal(p.Summary, back.Summary, "same summary");
    }

    [Test]
    public static void StaleAndDamagedNotes_NamedNotFatal()
    {
        using var m = new Mini();
        Mixed(m);
        File.SetLastWriteTime(m.State("eslifier-slots.json"), Now.AddDays(-30));
        File.WriteAllText(m.State("logging.json"), "{ not json");
        var p = HealthFixes.Build(m.Ws, Now, new HealthFixOptions(MyGames: m.MyGames));
        Assert.Equal("stale", p.Sources.Single(s => s.Name == "eslifier-slots").State, "old note: stale");
        Assert.True(p.Actions.Single(a => a.Id == "eslifier-slots").Stale, "its fix says so");
        Assert.Equal("damaged", p.Sources.Single(s => s.Name == "logging").State, "damaged note named");
        Assert.False(p.Actions.Any(a => a.Source == "logging"), "nothing made up from a damaged note");
        Assert.Contains("run it again first", HealthFixes.Render(p), "the stale fix in words");
        Assert.Contains("old: run again", p.Summary, "the summary: " + p.Summary);
        // a shorter limit makes the rest stale too
        var strict = HealthFixes.Build(m.Ws, Now.AddDays(2), new HealthFixOptions(StaleAfter: TimeSpan.FromDays(1)));
        Assert.Equal("stale", strict.Sources.Single(s => s.Name == "crashes").State, "past the limit given");
    }

    [Test]
    public static void DarkFaces_CountOnlyWhatACopyCanFix()
    {
        using var m = new Mini();
        HcFinding Face(string kind, string id) => new("facegen", kind, "Skyrim.esm", id + ":Skyrim.esm", "N" + id, "NPC_", null, null, null, null);
        Json.Write(m.State("hccheck.json"), new HcCheckReport(Now.ToString("s"), "test", false, 1, 4, 4,
            [new HcPluginRow("A.esp", "Mod A", new Dictionary<string, int>(), 0, 0, [], [Face("split_bake", "000801"), Face("stale_bake", "000802"), Face("bake_absent", "000803"), Face("bake_absent", "000804")])], [], [], Faces: true));
        HealthAction? Step(int? fixable) => HealthFixes.Build(m.Ws, Now, new HealthFixOptions(MyGames: m.MyGames, FixableFaces: fixable)).Actions.SingleOrDefault(a => a.Id == "darkface-plan");
        Assert.Contains("2 characters", Step(null)!.Title, "characters without any face file have nothing to copy");
        Assert.Contains("1 character may", Step(1)!.Title, "darkface's own count goes first");
        Assert.Equal(HealthSeverity.Advisory, Step(1)!.Severity, "a hair mod's head is often meant: no warning");
        Assert.Null(Step(0), "nothing to fix, no step");
    }

    [Test]
    public static void Dedupe_KeepsTheWorstAndBothSteps()
    {
        var d = HealthFixes.Dedupe([
            new HealthAction { Id = "a", Severity = HealthSeverity.Advisory, Steps = ["one"], Undo = "u" },
            new HealthAction { Id = "A", Severity = HealthSeverity.Critical, Steps = ["two", "one"], Undo = "u", Stale = true },
            new HealthAction { Id = "b", Severity = HealthSeverity.Info, Undo = "u" },
        ]);
        Assert.Equal(2, d.Count, "one per id");
        var a = d.Single(x => x.Id.Equals("a", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HealthSeverity.Critical, a.Severity, "the worst kept");
        Assert.Equal("two;one", string.Join(";", a.Steps), "steps of both, once");
        Assert.True(a.Stale, "stale if either was");
    }

    [Test]
    public static void Cli_PlanAndFixThroughDispatch()
    {
        using var sb = new Sandbox();
        sb.Write("My Games/SKSE/skse64.log", "checking plugin X.dll\n");
        var (code, text) = sb.Run("health", "plan", "--json", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "health plan: " + text);
        var plan = Assert.NotNull(JsonSerializer.Deserialize<HealthActionPlan>(text, Json.Options), "the JSON plan");
        Assert.True(plan.Actions.Any(a => a.Id == "logs-keep"), "the session not copied: " + string.Join(", ", plan.Actions.Select(a => a.Id)));
        Assert.True(File.Exists(sb.State("health-plan.json")) && File.Exists(sb.State("health-plan.md")), "the plan's own report");

        (code, text) = sb.Run("health", "plan", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "plain plan");
        Assert.Contains("Health fix plan:", text, "plain words");
        Assert.Contains("concord health fix --id logs-keep", text, "the command to take it");

        (code, text) = sb.Run("health", "fix", "--id", "logs-keep", "--apply", "--my-games", sb.MyGames);
        Assert.Equal(2, code, "a write asked for: refused: " + text);
        Assert.Equal(0, LogCopies.Sessions(sb.Ws).Count, "nothing copied by a refused run");

        (code, text) = sb.Run("health", "fix", "--id", "logs-keep", "--dry-run", "--json", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "dry run: " + text);
        var dry = Assert.NotNull(JsonSerializer.Deserialize<HealthFixResult>(text, Json.Options), "the JSON result");
        Assert.Equal("dry-run", dry.Outcome, "dry run");
        Assert.Equal(0, LogCopies.Sessions(sb.Ws).Count, "nothing copied by a dry run");

        (code, text) = sb.Run("health", "fix", "--id", "logs-keep", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "the safe copy: " + text);
        Assert.Equal(1, LogCopies.Sessions(sb.Ws).Count, "the session copied into the workspace");
        Assert.Contains("nothing of the game or MO2 changed", text, "said so");

        (code, text) = sb.Run("health", "plan", "--json", "--my-games", sb.MyGames);
        plan = Assert.NotNull(JsonSerializer.Deserialize<HealthActionPlan>(text, Json.Options), "the plan again");
        Assert.False(plan.Actions.Any(a => a.Id == "logs-keep"), "copied: no longer a fix");

        (code, text) = sb.Run("health", "fix", "--id", "no-such-fix");
        Assert.Equal(2, code, "unknown id: " + text);
        Assert.True(sb.Run("health", "fix").Code != 0, "fix without an id fails");
        Assert.True(sb.Run("health", "bogus").Code != 0, "an unknown subcommand fails");
        Assert.Equal(0, sb.Run("health", "--my-games", sb.MyGames).Code, "plain 'health' still the summary");
        Assert.Contains("health plan", sb.Run("help", "health").Text, "help names it");
    }

    /// <summary>The Navmesh Doctor's last scan (state\navmesh\findings.jsonl): a navmesh outside the z band (PORTS.md P6) and
    /// a dead NVPP hub become one read-only fix pointing at navmesh show / list and navmesh nvpp check; base-game findings
    /// and no scan at all add nothing.</summary>
    [Test]
    public static void Navmesh_z_band_and_nvpp_findings_surface_when_a_scan_exists()
    {
        using var m = new Mini();
        Assert.False(HealthFixes.Build(m.Ws, Now).Sources.Any(s => s.Name == "navmesh"), "no scan: the doctor is not a gap");
        m.Text(Path.Combine("navmesh", "findings.jsonl"), string.Join("\n",
            """{"id":"Z-00001","check":"Z","sev":"bad","code":"Z.out_of_band","inherited":false,"navm":"000801:Skyrim.esm","winner":"Bad.esp","zmin":-40000,"zmax":0,"out_of_band":1,"vertices":4,"retired":false}""",
            """{"id":"Z-00002","check":"Z","sev":"minor","code":"Z.out_of_band","inherited":true,"navm":"000900:Skyrim.esm","winner":"Skyrim.esm","zmin":-31000,"zmax":-31000,"out_of_band":3,"vertices":3,"retired":true}""",
            """{"id":"P-00001","check":"P","sev":"path","code":"P.hub_dead","inherited":false,"navm":"000802:Skyrim.esm"}""",
            """{"id":"C-00001","check":"C","sev":"path","code":"C.one_way","inherited":false,"navm":"000801:Skyrim.esm"}""") + "\n");
        var p = HealthFixes.Build(m.Ws, Now);
        Assert.Equal("fresh", p.Sources.Single(s => s.Name == "navmesh").State, "the scan is a source");
        var a = p.Actions.Single(x => x.Id == "navmesh-doctor");
        Assert.Equal(HealthSeverity.Warning, a.Severity, "a live navmesh out of band: a warning");
        Assert.Equal(HealthTier.ReadOnly, a.Tier, "report only");
        Assert.Contains("1 navmesh has vertices outside the z band", a.Why, "the inherited one is not counted");
        Assert.Contains("000801:Skyrim.esm (Bad.esp) z -40000 to 0", a.Why, "FormKey, plugin and range");
        Assert.Contains("1 dead hubs", a.Why, "the NVPP finding");
        Assert.Equal("concord navmesh show", a.Command, "points at the doctor");
        Assert.True(a.Steps.Any(x => x.StartsWith("concord navmesh nvpp check", StringComparison.Ordinal)), "and at the NVPP check");
        Assert.Equal("navmesh show|navmesh list Z|navmesh list P", string.Join("|", a.Runs.Select(r => string.Join(" ", r))), "only reads run");
        Assert.True(a.Runs.All(r => !HealthFixes.IsWrite(r)), "no write");

        // only a navmesh sunk on purpose: advisory; nothing new at all: no fix
        m.Text(Path.Combine("navmesh", "findings.jsonl"),
            """{"id":"Z-00001","check":"Z","sev":"minor","code":"Z.out_of_band","inherited":false,"navm":"000801:Skyrim.esm","winner":"O.esp","zmin":-35000,"zmax":-35000,"out_of_band":4,"vertices":4,"retired":true}""" + "\n");
        Assert.Equal(HealthSeverity.Advisory, HealthFixes.Build(m.Ws, Now).Actions.Single(x => x.Id == "navmesh-doctor").Severity, "sunk on purpose: advisory");
        m.Text(Path.Combine("navmesh", "findings.jsonl"), """{"id":"C-00001","check":"C","sev":"path","code":"C.one_way","inherited":false}""" + "\n");
        Assert.False(HealthFixes.Build(m.Ws, Now).Actions.Any(x => x.Id == "navmesh-doctor"), "no z or NVPP finding: no fix");
    }

    // ---- script settings a later plugin has emptied (lane lostset024): one action per kind, one line in the short answer
    private static LostReport Lost(int emptied, int old) => new(LostSettings.FormatName, "2026-12-25 04:00", 5, 9, 1,
        new() { ["emptied"] = emptied, ["oldpatch"] = old }, new() { ["emptied"] = 2 },
        [.. Enumerable.Range(1, emptied).Select(i => new LostRow("emptied", true, $"quest Q{i}", "Say.", "Do.", "P.esp", "Mod P", null, "O.esp", "Mod O", null, "000800:O.esp", "S", ["Priest: was person X"])),
         .. Enumerable.Range(1, old).Select(i => new LostRow("oldpatch", true, $"patch {i}", "Say.", "Do.", "P.esp", "Mod P", null, "O.esp", "Mod O", null, null, null, []))], ["X.pex: not read"]);

    [Test]
    public static void Lost_settings_are_one_action_per_kind_and_one_line()
    {
        using var m = new Mini();
        Assert.False(HealthFixes.Build(m.Ws, Now).Sources.Any(s => s.Name == "lost-settings"), "never run is no gap");
        Json.Write(LostSettings.FileFor(m.Ws.StateDir), Lost(40, 2));
        var acts = HealthFixes.Build(m.Ws, Now).Actions.Where(a => a.Id.StartsWith("lost-", StringComparison.Ordinal)).ToList();
        Assert.Equal("lost-emptied,lost-oldpatch", string.Join(",", acts.Select(a => a.Id).Order(StringComparer.Ordinal)), "forty-two finds, two actions");
        var main = acts.Single(a => a.Id == "lost-emptied");
        Assert.True(main.Title.StartsWith("40 things", StringComparison.Ordinal) && main.Why.Contains("quest Q3") && !main.Why.Contains("quest Q4"), "three named: " + main.Why);
        Assert.True(acts.All(a => a.Runs.All(r => !HealthFixes.IsWrite(r))), "only reads run");
        var line = HealthCheck.Build(m.Ws, Now).Lines.Single(l => l.Area == "Plugins");
        Assert.Equal("look", line.Level, "worth a look");
        Assert.True(line.Say.Contains("40 things") && line.Say.Contains("2 smaller faults"), line.Say);

        var text = LostSettings.Render(Lost(1, 0));
        Assert.True(text.Contains("quest Q1") && text.Contains("What to do: Do.") && text.Contains("X.pex: not read") && text.Contains("2 more are counted"), text);
        Json.Write(LostSettings.FileFor(m.Ws.StateDir), Lost(0, 0));
        Assert.False(HealthFixes.Build(m.Ws, Now).Actions.Any(a => a.Id.StartsWith("lost-", StringComparison.Ordinal)), "only quiet ones: nothing to fix");
        Assert.False(HealthCheck.Build(m.Ws, Now).Lines.Single(l => l.Area == "Plugins").Say.Contains("emptied"), "nor a word in the short answer");
    }
}
