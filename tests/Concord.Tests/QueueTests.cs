using Concord.Core.Decide;
using Concord.Core.Map;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>The cheaper S6 and S4: rows code settles (buttons, information lines, export-file keys), the decide queue with
/// its exceptions-only answers, and the ranking scores code computes.</summary>
public static class QueueTests
{
    private static SettingRow Row(string id, string kind, string label, string source = "mcm", string? file = null, string? key = null,
        string? live = null, string? def = null, double? min = null, double? max = null) =>
        new(id, "Fixture Mod", source, "FixMcm", "Fixture", "Page", null, label, label, 0, null, kind, null, def, min, max, null, null,
            file, key, live, null, null, null, null, null);

    [Test]
    public static void Code_settles_buttons_lines_and_export_files()
    {
        Assert.NotNull(AutoDecisions.Inert(Row("a", "text", "Export Settings") with { Writes = ["ExportSettings()"] }), "a button that only calls a function");
        Assert.NotNull(AutoDecisions.Inert(Row("b", "text", "Status") with { ReadOnly = true }), "a greyed-out information line");
        Assert.Null(AutoDecisions.Inert(Row("c", "text", "Mode: Easy") with { Writes = ["iMode"] }), "a text option that sets a value is a setting");
        Assert.Null(AutoDecisions.Inert(Row("d", "text", "Unknown")), "nothing traced: Claude sees it");
        Assert.NotNull(AutoDecisions.Inert(Row("e", "value", "k", "config", "x/export.json", "int.k") with { FileRole = "menu-export" }), "an export file's key");
        Assert.Null(AutoDecisions.Inert(Row("f", "value", "k", "config", "x/loaded.json", "int.k") with { FileRole = "menu-auto" }), "a file read at start holds settings");
    }

    private static (SheetFile Sheet, DecideQueue Queue) Fixture()
    {
        var rows = new List<SettingRow>
        {
            Row("r1", "toggle", "Enabled", live: "on", def: "on"),
            Row("r2", "slider", "Chance", live: "25", def: "25", min: 0, max: 100),
            Row("r3", "slider", "Chance", live: "25", def: "25", min: 0, max: 100),
            Row("r4", "slider", "Chance", live: "25", def: "25", min: 0, max: 100),
        };
        var sheet = new SheetFile("Fixture Mod", "now", rows.Count, 0, 0, rows);
        var q = new DecideQueue
        {
            Mod = "Fixture Mod", Hash = DecideQueues.Hash(rows),
            Items = [new QueueItem { N = 1, Ids = ["r1"] }, new QueueItem { N = 2, Shape = "repeats", Ids = ["r2", "r3", "r4"] }],
        };
        return (sheet, q);
    }

    [Test]
    public static void An_answer_lists_only_exceptions()
    {
        var (sheet, q) = Fixture();
        var (mod, hash, rest, lines, errors) = DecideQueues.Parse(
            $"mod: Fixture Mod\nqueue: {q.Hash}\n# a comment\n2 = 10 | answer:style.survival | fewer events\n2.3 = 50 | taste ! | this one often\nrest: keep | default-confirmed | nothing asks for a change\n");
        Assert.Equal(0, errors.Count, string.Join("; ", errors));
        Assert.Equal(("Fixture Mod", q.Hash), (mod!, hash!), "header");
        var (file, fromLines, fromRest, aerr) = DecideQueues.Apply(q, sheet, null, rest, lines);
        Assert.Equal(0, aerr.Count, string.Join("; ", aerr));
        Assert.Equal((3, 1), (fromLines, fromRest), "three members from the lines, the toggle from the rest line");
        var d = file.Settings.ToDictionary(x => x.Id);
        Assert.Equal("10", d["r2"].Value, "the item's value on its members");
        Assert.Equal(("50", "required"), (d["r4"].Value, d["r4"].Strength), "a later member line wins, '!' makes it required");
        Assert.Equal("keep", d["r1"].Value, "the rest");
        Assert.Equal(0, SettingDecisions.Check(sheet, file, new Dictionary<string, Answer>(), new HashSet<string>()).Undecided.Count, "nothing left undecided");
    }

    [Test]
    public static void Bad_answers_are_refused_by_line()
    {
        var (sheet, q) = Fixture();
        var (_, _, _, _, perr) = DecideQueues.Parse("2 = 10\nqueue: x\n");
        Assert.True(perr.Any(e => e.Contains("line 1")) && perr.Any(e => e.Contains("mod:")), $"parse errors name the line and the header ({string.Join("; ", perr)})");
        var (_, _, rest, lines, _) = DecideQueues.Parse($"mod: Fixture Mod\nqueue: {q.Hash}\n1 = maybe | taste | ?\n9 = on | taste | no such item\n2.7 = 1 | taste | no such member\n");
        var (_, _, _, aerr) = DecideQueues.Apply(q, sheet, null, rest, lines);
        Assert.True(aerr.Any(e => e.Contains("toggle value 'maybe'")), "a value that does not fit");
        Assert.True(aerr.Any(e => e.Contains("no item 9")), "an unknown item");
        Assert.True(aerr.Any(e => e.Contains("members 2.1-2.3")), "an unknown member");
    }

    [Test]
    public static void Marked_items_need_their_own_line()
    {
        var (sheet, q) = Fixture();
        q.Items[1].Check = ["style.survival"];
        var (_, _, rest, lines, _) = DecideQueues.Parse($"mod: Fixture Mod\nqueue: {q.Hash}\nrest: keep | default-confirmed | as shipped\n");
        var (_, _, _, aerr) = DecideQueues.Apply(q, sheet, null, rest, lines);
        Assert.True(aerr.Any(e => e.Contains("item 2 is marked [check: style.survival]")), $"the rest line does not cover a marked item ({string.Join("; ", aerr)})");
        (_, _, rest, lines, _) = DecideQueues.Parse($"mod: Fixture Mod\nqueue: {q.Hash}\n2 = keep | answer:style.survival | the answer asks for nothing here\nrest: keep | default-confirmed | as shipped\n");
        Assert.Equal(0, DecideQueues.Apply(q, sheet, null, rest, lines).Errors.Count, "its own line, keep included, is fine");
    }

    [Test]
    public static void One_answer_file_answers_a_batch()
    {
        var blocks = DecideQueues.Blocks("# batch 1\nmod: A\nqueue: x\n1 = on | taste | a\nrest: keep | default-confirmed | b\n\nmod: B\nqueue: y\nrest: keep | default-confirmed | c\n");
        Assert.Equal(2, blocks.Count, "one block per mod");
        Assert.Equal("A", DecideQueues.Parse(blocks[0]).Mod, "the first block");
        Assert.Equal("B", DecideQueues.Parse(blocks[1]).Mod, "the second block");
    }

    [Test]
    public static void Coverage_is_scored_before_a_leader_is_named()
    {
        var job = new JobRule { Id = "defeat", Exclusive = true };
        var draft = new JobDecision { Job = "defeat", Candidates = [new RankedCandidate { Mod = "A", Scores = new() { ["integration"] = 5 } }, new RankedCandidate { Mod = "B" }] };
        var real = new List<RankCandidate> { new("A", [new Feature { Id = "f" }], false), new("B", [new Feature { Id = "g" }], false) };
        var criteria = new List<Criterion> { new() { Id = "coverage", Weight = 3 }, new() { Id = "integration", Weight = 3, Auto = new CriterionAuto() } };
        var (_, errors) = RankCode.Propose(null!, job, draft, criteria, real);
        Assert.Equal(2, errors.Count, "both candidates still need a coverage score - nothing is proposed before");
        Assert.Equal(0, draft.Owners.Count, "no owner named");
    }

    [Test]
    public static void Quest_journal_and_aliases_from_records()
    {
        // the field paths houseCARL returns for a quest record (an example mod's quest)
        var f = new Dictionary<string, string>
        {
            ["Stages[0].Index"] = "1", ["Stages[1].Index"] = "10", ["Stages[2].Index"] = "100",
            ["Stages[0].LogEntries[0].Entry"] = "You joined the caravan.", ["Stages[2].LogEntries[0].Entry"] = "The caravan reached Riften.",
            ["Aliases[0].Name"] = "Player", ["Aliases[1].Name"] = "CaravanLeader",
        };
        var (journal, aliases) = Concord.Core.Extract.RecordsExtractor.QuestFacts(f);
        Assert.Equal("You joined the caravan.", journal[1], "a stage's journal text by its value");
        Assert.Equal("The caravan reached Riften.", journal[100], "the third stage");
        Assert.False(journal.ContainsKey(10), "a stage without a journal entry has none");
        Assert.Equal("Player|CaravanLeader", string.Join("|", aliases), "alias names in order");
    }

    [Test]
    public static void Queue_merges_sibling_files_and_answers_store()
    {
        string Json5(int x) => "{\"int\": {\"a\": " + x + ", \"b\": 1, \"c\": 2, \"d\": 3, \"e\": 4}}";
        using var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Sib Mod/SKSE/Plugins/SibMod/preset1.json"] = Json5(1),
            ["mods/Sib Mod/SKSE/Plugins/SibMod/preset2.json"] = Json5(2),
            ["mods/Sib Mod/SKSE/Plugins/SibMod/preset3.json"] = Json5(3),
            ["mods/Sib Mod/SibMod.dll"] = "x",
        });
        s.FakeRecords();
        Assert.Equal(0, s.Run("sheet").Code, "sheets");
        var (code, text) = s.Run("decide", "queue", "Sib Mod");
        Assert.Equal(0, code, text.Trim());
        Assert.Contains("the same key in 3 files", text, "sibling files merged");
        var q = Assert.NotNull(Json.Read<DecideQueue>(DecideQueues.FileFor(Concord.Core.Work.Workspace.Open(s.Ws), "Sib Mod")), "the queue file");
        Assert.True(q.Items.Count >= 5 && q.Items.All(i => i.Ids.Count == 3), $"one item per key of the three files ({q.Items.Count} items)");
        var answer = Path.Combine(s.Root, "answer.txt");
        File.WriteAllText(answer, $"mod: Sib Mod\nqueue: {q.Hash}\n1.2 = 9 | taste | the second preset differs\nrest: keep | default-confirmed | presets as shipped\n");
        (code, text) = s.Run("decide", "answer", answer);
        Assert.True(code is 0 or 2, $"stored ({text.Trim()})");
        var f = Assert.NotNull(Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(Concord.Core.Work.Workspace.Open(s.Ws), "Sib Mod")), "decisions");
        Assert.Equal(q.Items.Sum(i => i.Ids.Count), f.Settings.Count, "every queued row decided");
        Assert.Equal(1, f.Settings.Count(d => d.Value == "9"), "the one member changed");
        (code, text) = s.Run("decide", "answer", answer);
        Assert.Equal(1, code, "the same answer again is refused");
        Assert.Contains("changed since queue", text, "the queue is stale once decisions are stored");
    }

    [Test]
    public static void Ranking_scores_from_code()
    {
        Feature F(string id, int controls, string trigger = "event", string affects = "player") =>
            new() { Id = id, Kind = "mechanic", Affects = affects, Triggers = [new Trigger { Kind = trigger }],
                    Controls = Enumerable.Range(0, controls).Select(i => new ControlRef { Source = "mcm", Option = "o" + i }).ToList() };
        var big = new RankCandidate("Big", [F("a", 6), F("b", 4, "timer", "both")], false);
        var small = new RankCandidate("Small", [F("c", 1)], false);
        var cov = RankCode.Coverage([big, small]);
        Assert.Equal(5.0, cov["Big"].Score, "the best covers fully");
        Assert.True(cov["Small"].Score is >= 1 and < 3, $"a smaller one relative to it ({cov["Small"].Score})");
        var costs = new List<FeatureCost>
        {
            new("Big", big.Features[0], "proven", null, "x"), new("Big", big.Features[1], "patch", null, "x"),
            new("Small", small.Features[0], "unproven", null, "x"),
        };
        Assert.Equal(4.5, RankCode.Conflicts("Big", costs).Score, "Big owns: one switch to check");
        Assert.Equal(4.0, RankCode.Conflicts("Small", costs).Score, "Small owns: a proven switch and a patch (5 - 0.25 - 1 = 3.75, to halves 4)");
    }
}
