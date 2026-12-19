using Concord.Core.Decide;
using Concord.Core.Deliver;
using Concord.Core.Map;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The decision library: decisions of one list reused on another only where code proves they fit - the same
/// option, the same menu script (or known writes), the same answer / taste / own value they rested on. Only Claude's and
/// the user's rows are stored; a taste row rests only on the answers that bear on its feature.</summary>
public static class DecisionLibraryTests
{
    internal const string Ini = "[General]\n; turns the feature on\nbEnabled=1\nfChance=25.0\niMode=2\nfOther=1.0\niLevel=1\n";
    private const string Mod = "Config Mod";

    /// <summary>A list with Config Mod's sheet (its INI keys + two MCM options: one whose handler's writes are known, one
    /// without) and a fake menu script (only its content matters here).</summary>
    internal static Sandbox List(string ini, string pex)
    {
        var s = new Sandbox();
        s.Write("mods/Config Mod/SKSE/Plugins/ConfigMod.ini", ini);
        foreach (var step in new[] { "inventory", "extract" })
        {
            var (rc, log) = s.Run(step);
            Assert.Equal(0, rc, $"{step} ({log.Trim()})");
        }
        s.Write("mods/Config Mod/Scripts/TestMcm.pex", pex);
        var (code, text) = s.Run("sheet");
        Assert.Equal(0, code, $"sheet ({text.Trim()})");
        var file = DecisionLibrary.SheetFile(Workspace.Open(s.Ws), Mod);
        var sheet = Assert.NotNull(Json.Read<SheetFile>(file), "the sheet");
        var a = new SettingRow("mcm:TestMcm|Main|Toggle A#0", Mod, "mcm", "TestMcm", "Test", "Main", null, "Toggle A", null, 0, null, "toggle",
            null, "off", null, null, null, null, null, null, "off", null, null, null, null, null) { Writes = ["gToggleA"] };
        Json.Write(file, sheet with { Settings = [.. sheet.Settings, a, a with { Id = "mcm:TestMcm|Main|Toggle B#0", Label = "Toggle B", Writes = null }] });
        return s;
    }

    internal static string Key(Workspace ws, string key) =>
        Json.Read<SheetFile>(DecisionLibrary.SheetFile(ws, Mod))!.Settings.First(r => r.Key?.EndsWith(key, StringComparison.OrdinalIgnoreCase) == true).Id;

    private static string Always(Workspace ws) => Questions.All(ws).First(q => q.When.Trim() == "always").Id;

    private static (string Code, string Text) Run(Sandbox s, params string[] args)
    {
        var (code, text) = s.Run(args);
        Assert.Equal(0, code, $"concord {string.Join(" ", args)} ({text.Trim()})");
        return (code.ToString(), text);
    }

    [Test]
    public static void Decisions_are_reused_where_code_proves_they_fit_and_the_rest_goes_back_to_work()
    {
        var lib = Directory.CreateTempSubdirectory("concord-declib-").FullName;
        try
        {
            // list A: decided by answer, by option default, by taste, by your own value; a code group (not stored); an
            // adapter; a world verdict
            using (var a = List(Ini, "menu v1"))
            {
                var ws = Workspace.Open(a.Ws);
                var sheetFile = DecisionLibrary.SheetFile(ws, Mod);
                var sheet = Json.Read<SheetFile>(sheetFile)!;
                var level = Key(ws, "iLevel");
                Json.Write(sheetFile, sheet with { Settings = sheet.Settings.Select(r => r.Id == level ? r with { User = "4" } : r).ToList() });
                Questions.SaveAnswer(ws, new Answer("lib_test", "no", "2026-10-20", null, "user"));
                Questions.SaveAnswer(ws, new Answer(Always(ws), "yes", "2026-10-20", null, "user"));
                Json.Write(SettingDecisions.FileFor(ws, Mod), new SettingDecisionFile
                {
                    Mod = Mod, DecidedBy = "claude",
                    Settings =
                    [
                        new() { Id = Key(ws, "bEnabled"), Value = "0", Reason = "the user said no", Source = "answer:lib_test", Strength = "required" },
                        new() { Id = Key(ws, "fChance"), Value = "40", Reason = "a little more often", Source = "default-confirmed" },
                        new() { Id = Key(ws, "iMode"), Value = "3", Reason = "fits the play style", Source = "taste" },
                        new() { Id = "mcm:TestMcm|Main|Toggle A#0", Value = "on", Reason = "wanted", Source = "default-confirmed" },
                        new() { Id = "mcm:TestMcm|Main|Toggle B#0", Value = "on", Reason = "wanted", Source = "default-confirmed" },
                        new() { Id = level, Value = "keep", Reason = "your 4 is what you play with", Source = "user" },
                    ],
                    Groups = [new() { Match = "config:*fother", Value = "keep", Reason = "code: a technical mod - its settings stay as they are" }],
                });
                Json.Write(DeliveryPlan.AdaptersFile(ws), new List<Adapter> { new(Mod, "skse/plugins/configmod.ini", "TestMcm > Main > press \"Import\"", "complete", null) });
                Json.Write(SnWorldCheck.VerdictFile(ws), new Dictionary<string, SnWorldVerdict> { ["k1"] = new() { Verdict = "fits", Rule = "r1" } });
                var (_, text) = Run(a, "library", "decisions", "export", "--to", lib);
                Assert.Contains("6 decisions, 1 adapters", text, "every row Claude or you decided (not the code group) and the adapter");
                Assert.True(File.Exists(DecisionLibrary.WorldFile(lib)), "the world verdicts");
                var (_, status) = Run(a, "library", "decisions", "status", "--from", lib);
                Assert.Contains("1 mod entries", status, "status reads it back");
            }

            // list B: the same mod, the same answers (and one more that bears on no feature of it) - every decision fits,
            // the adapter and the world verdict too; no own value of yours here
            using (var b = List(Ini, "menu v1"))
            {
                var ws = Workspace.Open(b.Ws);
                Questions.SaveAnswer(ws, new Answer("lib_test", "No", "2026-10-21", null, "user"));
                Questions.SaveAnswer(ws, new Answer(Always(ws), "yes", "2026-10-21", null, "user"));
                Questions.SaveAnswer(ws, new Answer("style.messages", "few", "2026-10-21", null, "user"));
                Json.Write(Path.Combine(ws.StateDir, "skyrimnet", "world-check.json"), new SnWorldCheckReport { Findings = [new SnWorldFinding { Key = "k1" }] });
                var (_, preview) = Run(b, "library", "decisions", "match", "--from", lib);
                Assert.False(File.Exists(SettingDecisions.FileFor(ws, Mod)), "a preview writes no decision");
                Assert.Contains("Config Mod: exact - reuse 6", preview, "same content, same answers");
                Run(b, "library", "decisions", "match", "--from", lib, "--apply");
                var f = Assert.NotNull(Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(ws, Mod)), "decisions written");
                Assert.Equal(6, f.Settings.Count, "six rows");
                Assert.True(f.Settings.All(d => d.Library?.StartsWith(Mod) == true), "each says where it came from");
                Assert.Equal("required", f.Settings.First(d => d.Source == "answer:lib_test").Strength, "strength kept");
                Assert.Equal("complete", DeliveryPlan.Adapters(ws).Single().Completeness, "the adapter's judgement");
                var mine = f.Settings.Single(d => d.Source == "user");
                Assert.Equal("4", mine.Value, "your value from the other list, not 'keep' (which would keep this list's 1)");
                Assert.Contains("other list", mine.Reason, "the reason says where it came from");
                Assert.False(f.Settings.Any(d => d.Id == Key(ws, "fOther")), "decide auto's row is recomputed here, not reused");
                Assert.True(SnWorldCheck.Verdicts(ws).ContainsKey("k1"), "the world verdict of a candidate here");
            }

            // list C: another version (a changed default, a new key, a changed menu script), another answer and taste;
            // one row decided here already
            using (var c = List(Ini.Replace("fChance=25.0", "fChance=30.0") + "bNew=1\n", "menu v2"))
            {
                var ws = Workspace.Open(c.Ws);
                Questions.SaveAnswer(ws, new Answer("lib_test", "yes", "2026-10-21", null, "user"));
                Questions.SaveAnswer(ws, new Answer(Always(ws), "no", "2026-10-21", null, "user"));
                var other = Key(ws, "iLevel");
                Json.Write(SettingDecisions.FileFor(ws, Mod), new SettingDecisionFile
                {
                    Mod = Mod, DecidedBy = "claude",
                    Settings = [new() { Id = other, Value = "2", Reason = "decided here", Source = "default-confirmed" }],
                });
                var cache = HashCache.Load(ws);
                var ctx = c.Load(needsRecords: false);
                var library = DecisionLibrary.LoadLibrary([lib], new RunLog { Quiet = true });
                var m = DecisionLibrary.Match(ctx, Mod, library, cache, new DecisionLibrary.Proofs(ctx, cache));
                string Why(string id) => m.Back.GetValueOrDefault(id) ?? $"(reused or not back: {string.Join("; ", m.Back.Select(kv => kv.Key + " = " + kv.Value))})";
                Assert.Equal("partial", m.Verdict, "another version: only what is proven");
                Assert.False(m.SameContent, "content differs");
                Assert.Contains("answer to lib_test differs", Why(Key(ws, "bEnabled")), "another answer");
                Assert.Equal(1, m.Unlocks.GetValueOrDefault("lib_test"), "the report names the question");
                Assert.Equal("option changed", Why(Key(ws, "fChance")), "another default");
                Assert.Contains($"taste: your answers that bear on it differ ({Always(ws)})", Why(Key(ws, "iMode")), "another general answer");
                Assert.Contains("menu script changed", Why("mcm:TestMcm|Main|Toggle B#0"), "a menu option without known writes needs its script unchanged");
                Assert.Equal("new option", Why(Key(ws, "bNew")), "a new key");
                Assert.True(m.Back.ContainsKey("adapter:skse/plugins/configmod.ini"), "the import file's keys changed");
                Assert.Equal(1, m.DecidedHere, "decided here already");
                var reused = Assert.NotNull(m.Reused.SingleOrDefault(), $"one reused (got {m.Reused.Count})");
                Assert.Equal("mcm:TestMcm|Main|Toggle A#0", reused.Id, "the option that says what it sets");
                Assert.Equal(1, m.ByOption, "reused by the option alone");
                DecisionLibrary.Apply(ws, m);
                var f = Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(ws, Mod))!;
                Assert.Equal("2", f.Settings.Single(d => d.Id == other).Value, "a decision made here is never overwritten");
                Assert.Equal(2, f.Settings.Count, "only the proven row added");
            }
        }
        finally { Directory.Delete(lib, true); }
    }

    [Test]
    public static void A_taste_row_rests_on_the_general_answers_and_those_about_its_features_jobs()
    {
        using var s = new Sandbox();
        var ws = Workspace.Open(s.Ws);
        var jobs = Rules.Jobs(ws);
        var bank = Questions.All(ws).Append(new BankQuestion { Id = "job.own", When = "always", Affects = ["S6"], Origin = "job:notifications" }).ToList();
        var notes = DecisionLibrary.TasteQuestions(bank, jobs, new HashSet<string>(["notifications"]));
        var none = DecisionLibrary.TasteQuestions(bank, jobs, new HashSet<string>());
        Assert.True(notes.Contains("style.messages") && notes.Contains("style.convenience"), "the questions about its job");
        Assert.False(none.Contains("style.messages"), "not for a feature of another job");
        Assert.True(none.Contains("style.lore") && none.Contains("style.role"), "the general taste questions");
        Assert.False(notes.Contains("style.performance"), "a question about other jobs");
        Assert.False(notes.Contains("setup.budget"), "a question that decides no settings");
        Assert.False(notes.Contains("job.own"), "a ranking's own question (its id is made per list)");
        Assert.True(notes.Contains("style.difficulty") == jobs.Any(j => j.Id == "notifications" && j.Group == "gameplay"), "a group question only for its group");
    }

    [Test]
    public static void A_ranking_is_reused_only_against_the_same_candidates()
    {
        using var a = List(Ini, "menu v1");
        var ws = Workspace.Open(a.Ws);
        var jobs = Rules.Jobs(ws);
        var job = jobs[0];
        var d = new JobDecision
        {
            Job = job.Id, Status = "proposed", Confidence = "high", DecidedBy = "claude", Summary = "one candidate",
            Candidates = [new RankedCandidate { Mod = Mod, Reasons = "the only one" }],
            Owners = [new Owner { Mod = Mod, Context = "all", Why = "the only one" }],
        };
        var ctx = a.Load(needsRecords: false);
        var cache = HashCache.Load(ws);
        var entry = DecisionLibrary.ExportJob(ctx, d, cache, jobs);
        var library = new DecisionLibrary.Library([], [(entry, "job.json")], []);

        using var b = List(Ini, "menu v1");
        b.FakeRecords();  // the ranking check reads the facts, which need records
        var bctx = b.Load(needsRecords: true);
        var bcache = HashCache.Load(Workspace.Open(b.Ws));
        string Id(string m) => MapLibrary.Manifest(bctx, m, bcache).Id;
        JobScanResult Scan(params string[] mods) => new(job.Id, job.Id, "", false,
            mods.Select(m => m.Split(':') is var x ? new JobCandidate(x[0], x.Length > 1 ? double.Parse(x[1]) : JobScan.RealScore, [], []) : null!).ToList());
        var same = DecisionLibrary.MatchJob(bctx, Scan(Mod, "Dll Mod:3"), library, Id, jobs);
        Assert.Equal("exact", same.Verdict, $"the same candidate by content ({same.Why})");
        Assert.Equal(Mod, Assert.NotNull(same.Decision, "the ranking").Owners.Single().Mod, "its owner (a low-score lead is no rival)");
        Assert.False(same.Decision!.Basis.ContainsKey("Dll Mod"), "nor part of what the ranking rests on");
        Assert.True(same.Decision!.DecidedBy.StartsWith("library"), "marked as reused");
        var more = DecisionLibrary.MatchJob(bctx, Scan(Mod, "Dll Mod"), library, Id, jobs);
        Assert.Equal("stale", more.Verdict, "another candidate here");
        Assert.Contains("Dll Mod", more.Why, "named");
    }
}
