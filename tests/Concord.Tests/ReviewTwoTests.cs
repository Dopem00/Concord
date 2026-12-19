using Concord.Core.Decide;
using Concord.Core.Map;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Fixes from review 2 (the parts the hotspot review left out): extract keeps the dependency state current, a
/// menu choice whose text starts with a number is matched by its text, the compact job list, map-found rank candidates
/// and decide batch files with the grammar once.</summary>
public static class ReviewTwoTests
{
    [Test]
    public static void Extract_writes_the_dependency_state()
    {
        using var s = new Sandbox();
        string[] files = ["plugins.json", "scripts.jsonl", "edges.jsonl", "health.json", "archives.json"];
        foreach (var f in files) File.Delete(s.State(f));
        var (code, text) = s.Run("extract");
        Assert.Equal(0, code, $"'concord extract' ({text.Trim()})");
        foreach (var f in files) Assert.True(File.Exists(s.State(f)), $"extract wrote {f} (an extract after mod changes leaves no stale deps state)");
    }

    [Test]
    public static void Menu_choice_text_with_a_leading_number_is_that_choice()
    {
        var r = new SettingRow("m:1", "Mod", "mcm", "Menu", null, "Page", null, "Rest time", null, 0, null, "menu", null, "0",
            null, null, null, ["1 hour", "2 hours", "4 hours"], null, null, "0", null, null, null, null, null);
        Assert.Equal(2, SettingDecisions.MenuIndex(r, "4 hours"), "choice text, not index 4");
        Assert.Equal(1, SettingDecisions.MenuIndex(r, "1"), "a plain number is the index");
        Assert.Equal(1, SettingDecisions.MenuIndex(r, "1 (2 hours)"), "a leading number with a note is the index");
        Assert.True(SettingDecisions.Same(r, "2", "4 hours"), "index 2 and its text are the same value");
        Assert.False(SettingDecisions.Same(r, "0", "2 hours"), "index 0 is not '2 hours'");
        Assert.Null(SettingDecisions.ValueProblem(r, "4 hours"), "the choice text is a valid value");
    }

    [Test]
    public static void Job_list_is_one_line_per_job_and_much_smaller_than_the_yaml()
    {
        var jobs = Concord.Core.Map.Rules.Jobs();
        var list = Concord.Core.Map.Rules.JobList(jobs);
        Assert.Equal(jobs.Count, list.Split('\n').Length, "one line per job");
        Assert.True(list.Contains(jobs.First(j => j.Exclusive).Id + "! ("), "exclusive jobs carry '!'");
        var yaml = File.ReadAllText(Path.Combine(Concord.Core.Map.Rules.Dir(), "jobs.yaml"));
        Assert.True(list.Length * 2 < yaml.Length, $"compact list ({list.Length:N0} chars) under half the YAML ({yaml.Length:N0})");
    }

    [Test]
    public static void A_mod_the_scan_missed_is_a_candidate_when_its_map_tags_the_job()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        var ctx = s.Load(needsRecords: true);
        var map = new FeatureMap { Mod = "Config Mod", Role = "gameplay", Summary = "test" };
        map.Features.Add(new Feature { Id = "hunger_loop", Name = "Hunger", Jobs = ["needs"] });
        FeatureMaps.Save(ctx, map);
        var scan = new JobScanResult("needs", "Needs", "survival", true, []);
        var real = RankCode.Real(ctx, scan);
        Assert.Equal(1, real.Count, "the mapped mod is a candidate without a scan hit");
        Assert.True(real[0].FromMap && real[0].Features.Count == 1, "marked as found by its map, with its job feature");
        Assert.Equal(0, RankCode.Real(ctx, scan with { Job = "other_job" }).Count, "no candidate for a job the map does not tag");
    }

    [Test]
    public static void Batch_file_carries_the_grammar_once()
    {
        string Queue(string mod) => $"# Decide queue: {mod} (queue abc)\r\n{DecideQueues.RulesLine}\r\n{DecideQueues.Grammar}\r\n1. Option = on";
        var batch = DecideQueues.Batch([Queue("A"), Queue("B"), Queue("C")]);
        Assert.Equal(1, batch.Split(DecideQueues.Grammar).Length - 1, "grammar once");
        Assert.Equal(1, batch.Split(DecideQueues.RulesLine).Length - 1, "rules line once");
        Assert.Equal(3, batch.Split("1. Option = on").Length - 1, "every mod's items stay");
    }
}
