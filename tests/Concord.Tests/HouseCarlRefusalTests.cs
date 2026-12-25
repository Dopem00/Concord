using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.HouseCarl;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>What houseCARL says when it refuses a question, on a list with plugins it cannot read (Nexus 25 Dec: 6,000 mods
/// on 1.5.97, "houseCARL housecarl_records failed: records form=fields source=winner" and no plugin check at all). The
/// answers are houseCARL 2.2.3's own, taken from made-up lists.</summary>
public static class HouseCarlRefusalTests
{
    internal const string Heading = "records  form=fields  source=winner";

    private static List<string> Plugins(int good, params string[] bad)
    {
        var all = Enumerable.Range(0, good).Select(i => $"Good{i:D4}.esp").ToList();
        // spread over the list
        for (var i = 0; i < bad.Length; i++) all.Insert((i + 1) * all.Count / (bad.Length + 1), bad[i]);
        return all;
    }

    private static (RecordsResult Result, string Log) Records(string dir, List<string> plugins, string? key = null)
    {
        var (v, log) = (new VirtualData(), new RunLog { Quiet = true });
        // census answered per plugin costs a call each: the plugins whose own reading is tested are few
        var r = RecordsExtractor.Run(v, new ScriptStore(v), plugins, new HashSet<string>(), dir, log,
            key == null ? null : new RecordsReuse(key, p => p, false), allPlugins: plugins);
        return (r, string.Join("\n", log.Lines));
    }

    private static HcCheckReport Check(string dir, List<string> plugins, List<string>? seeds = null, string? key = null, bool faces = false) =>
        HcCheck.Run(plugins.Select(p => (p, "Mod of " + p)).ToList(), new ScriptStore(new VirtualData()), _ => [], null, dir, key, false,
            new RunLog { Quiet = true }, withFaces: faces, seeds: seeds, pluginKey: key == null ? null : p => p);

    /// <summary>Every good plugin was checked, and the bad ones are named with a reason.</summary>
    private static void Whole(HcCheckReport r, List<string> plugins, params string[] bad)
    {
        Assert.Equal(plugins.Count - bad.Length, r.Rows.Count(x => x.Open.ContainsKey("dangling")), "the other plugins are all checked");
        foreach (var b in bad)
        {
            var row = r.Rows.Single(x => x.Plugin == b);
            Assert.Equal(1, row.Open["unread_plugin"], b + " is one finding");
            Assert.True(row.Findings[0].Detail?.Length > 5, b + " has a reason");
        }
        Assert.Equal(bad.Length, r.Rows.Count(x => x.Open.ContainsKey("unread_plugin")), "and nothing else is called unreadable");
    }

    [Test]
    public static void The_records_go_on_without_the_plugins_houseCARL_cannot_read() => FakeHouseCarl.With("list", 60, dir =>
    {
        var plugins = Plugins(12, "Unread1.esp", "Unread2.esp");
        var (r, log) = Records(dir, plugins, "k");
        Assert.Equal(12, r.Attachments.Select(a => a.Plugin).Distinct().Count(), "every other plugin's scripts: " + log);
        Assert.Equal(12, r.Census.Count, "and counts");
        var note = r.Notes.Single(n => n.Contains("cannot read"));
        Assert.Contains("Unread1.esp, Unread2.esp", note, "both are named");
        Assert.Contains("Unexpected data", log, "with houseCARL's reason");
        // the same list again: the answers are reused, and it still says what is missing
        var (again, log2) = Records(dir, plugins, "k");
        Assert.Contains("reused", log2, "reused");
        Assert.True(again.Notes.Contains(note), "and the note stays");
        Assert.False(Directory.GetFiles(dir, "*.txt").Any(f => Path.GetFileName(f) != "mod-plugins.txt" && !f.EndsWith("missing-fragment-scripts.txt")), "no list left behind");
    });

    [Test]
    public static void The_records_go_on_when_houseCARL_ends_or_fails_over_one_plugin() => FakeHouseCarl.With("list", 60, dir =>
    {
        foreach (var bad in new[] { "Kill.esp", "Odd.esp", "Cut.esp" })
        {
            var (r, log) = Records(Path.Combine(dir, bad), Plugins(7, bad), "k");
            Assert.Equal(7, r.Attachments.Select(a => a.Plugin).Distinct().Count(), $"{bad}: every other plugin's scripts: {log}");
            Assert.True(r.Notes.Any(n => n.Contains("incomplete") && n.Contains(bad)), bad + " is named: " + string.Join(" / ", r.Notes));
            Assert.False(File.Exists(Path.Combine(dir, bad, "hc_reads.key")), "asked again next time");
            Assert.Equal(0, Directory.GetFiles(Path.Combine(dir, bad), "*-*.jsonl").Length, "no part left behind");
        }
    });

    [Test]
    public static void The_whole_order_is_read_in_parts_when_houseCARL_ends_over_it() => FakeHouseCarl.With("list", 60, dir =>
    {
        Environment.SetEnvironmentVariable(FakeHouseCarl.KillWholeVar, "1");
        try
        {
            var (r, log) = Records(dir, Plugins(6));
            Assert.Equal(6, r.Quests.Count, "every quest: " + log);
            Assert.False(r.Notes.Any(n => n.Contains("incomplete")), "and nothing is missing: " + string.Join(" / ", r.Notes));
        }
        finally { Environment.SetEnvironmentVariable(FakeHouseCarl.KillWholeVar, null); }
    });

    [Test]
    public static void Nothing_answered_is_still_an_error() => FakeHouseCarl.With("close", 60, dir =>
    {
        var said = "";
        try { Records(dir, Plugins(3)); } catch (InvalidOperationException e) { said = e.Message; }
        Assert.Contains("houseCARL", said, "the first failure is the message");
    });

    [Test]
    public static void The_plugin_check_goes_on_without_what_houseCARL_cannot_read() => FakeHouseCarl.With("list", 60, dir =>
    {
        // one call, and the same list in parts
        foreach (var good in new[] { 20, 230 })
        {
            var (plugins, own) = (Plugins(good, "Unread1.esp", "Unread2.esp"), Path.Combine(dir, "n" + good));
            Whole(Check(own, plugins, key: "k"), plugins, "Unread1.esp", "Unread2.esp");
            // one plugin more: the rest comes from the store, with what could not be read
            var more = plugins.Append("New.esp").ToList();
            Whole(Check(own, more, key: "k2"), more, "Unread1.esp", "Unread2.esp");
        }
    });

    [Test]
    public static void Asked_for_the_faces_too_every_family_refuses_in_its_own_section() => FakeHouseCarl.With("list", 60, dir =>
    {
        var plugins = Plugins(6, "Unread1.esp", "Unread2.esp");
        var r = Check(dir, plugins, key: "k", faces: true);
        Whole(r, plugins, "Unread1.esp", "Unread2.esp");
        Assert.Contains("Unexpected data", r.Rows.Single(x => x.Plugin == "Unread2.esp").Findings[0].Detail!, "houseCARL's reason, not that a file is missing");
    });

    [Test]
    public static void The_plugin_check_goes_on_when_houseCARL_ends_or_fails_over_one_plugin() => FakeHouseCarl.With("list", 60, dir =>
    {
        foreach (var bad in new[] { "Kill.esp", "Odd.esp", "Cut.esp" })
        {
            var (plugins, own) = (Plugins(9, bad), Path.Combine(dir, bad));
            Whole(Check(own, plugins, key: "k"), plugins, bad);
            Assert.Equal(0, Directory.GetFiles(own, "*.key").Length, bad + ": asked again next time");
        }
    });

    [Test]
    public static void The_plugin_check_with_dialogue_goes_on_over_one_bad_quest() => FakeHouseCarl.With("list", 60, dir =>
    {
        Environment.SetEnvironmentVariable("CONCORD_HC_PROCS", "1");
        try
        {
            var plugins = Plugins(5, "Unread1.esp");
            var r = Check(dir, plugins, ["000800:Good0001.esp", "000801:Kill.esp", "000802:Good0002.esp"], "k");
            Assert.Equal(5, r.Rows.Count(x => x.Open.ContainsKey("dangling")), "every plugin");
            Assert.Equal(2, r.Rows.Sum(x => x.Open.GetValueOrDefault("dialogue:dangling")), "the other quests");
            Assert.True(r.Unreadable.Any(f => f.FormId == "000801:Kill.esp"), "the quest is named");
            Assert.True(r.Unreadable.Any(f => f.Plugin == "Unread1.esp"), "and the plugin");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_HC_PROCS", null); }
    });

    /// <summary>What a plugin houseCARL always fails over leaves behind must not stop the next check (second reader, 25 Dec).</summary>
    [Test]
    public static void The_next_plugin_check_goes_on_too() => FakeHouseCarl.With("list", 60, dir =>
    {
        foreach (var bad in new[] { new[] { "Kill1.esp" }, ["Kill1.esp", "Kill2.esp"] })
        {
            var (plugins, own) = (Plugins(9, bad), Path.Combine(dir, "n" + bad.Length));
            for (var run = 1; run <= 3; run++) Whole(Check(own, plugins, key: "k"), plugins, bad);
            // houseCARL ends over everything, a good plugin too: that is no fault of the changed plugins
            Environment.SetEnvironmentVariable(FakeHouseCarl.KillAllVar, "1");
            try
            {
                var said = "";
                try { Check(own, plugins, key: "k"); } catch (InvalidOperationException e) { said = e.Message; }
                Assert.Contains("closed the connection", said, "the failure is the message, no plugin is blamed");
            }
            finally { Environment.SetEnvironmentVariable(FakeHouseCarl.KillAllVar, null); }
        }
    });

    [Test]
    public static void A_quest_it_fails_over_costs_its_plugin_nothing_else() => FakeHouseCarl.With("list", 60, dir =>
    {
        var plugins = Plugins(5);
        for (var run = 1; run <= 2; run++)
        {
            var r = Check(dir, plugins, ["000800:Good0001.esp", "Kill01:Good0003.esp"], "k");
            Assert.Equal(5, r.Rows.Count(x => x.Open.ContainsKey("dangling")), $"run {run}: every plugin's own findings, Good0003.esp's too");
            Assert.True(r.Unreadable.Any(f => f.FormId == "Kill01:Good0003.esp"), $"run {run}: the quest is named");
        }
    });

    [Test]
    public static void Two_plugins_far_apart_in_a_big_list_do_not_lose_the_records() => FakeHouseCarl.With("list", 60, dir =>
    {
        var plugins = Plugins(2000, "Kill1.esp", "Kill2.esp");
        var asked = 0;
        var alone = HouseCarlParts.Ask(plugins, new HouseCarlFailedException("first"), (_, part) =>
        {
            asked++;
            if (part.Any(p => p.Contains("Kill"))) throw new HouseCarlFailedException("it ended");
        });
        Assert.True(alone.ContainsKey("Kill1.esp") && alone.ContainsKey("Kill2.esp") && alone.Count < 60 && asked < 60, $"both are named, with at most a few beside them ({alone.Count} names, {asked} calls)");
        var said = "";
        try { HouseCarlParts.Ask(plugins, new HouseCarlFailedException("first"), (_, _) => throw new HouseCarlFailedException("it ended"), others: true); }
        catch (HouseCarlFailedException e) { said = e.Message; }
        Assert.Equal("first", said, "it fails over everything: still an error");
    });

    [Test]
    public static void A_family_that_refuses_beside_another_is_said_and_asked_again() => FakeHouseCarl.With("list", 60, dir =>
    {
        var plugins = Plugins(3, "Half.esp");
        var r = Check(dir, plugins, key: "k", faces: true);
        Assert.True(r.Notes.Any(n => n.Contains("facegen: no such folder")), "a note says what was not checked: " + string.Join(" / ", r.Notes));
        Assert.Equal(4, r.Rows.Count(x => x.Open.ContainsKey("dangling")), "the family that answered is kept");
        Assert.False(r.Rows.Any(x => x.Plugin.Length == 0), "no plugin without a name");
        Assert.False(File.Exists(Path.Combine(dir, "hc_check_store_facegen.json")), "no faces are kept as checked");
        // the next run asks for the faces alone, which works
        r = Check(dir, plugins, key: "k", faces: true);
        Assert.Equal(4, r.Rows.Count(x => x.Open.ContainsKey("facegen:dangling")), "the faces are asked again");
        Assert.Equal(0, r.Notes.Count, "and nothing is missing: " + string.Join(" / ", r.Notes));
    });

    [Test]
    public static void The_faces_of_a_plugin_in_use_are_asked_again() => FakeHouseCarl.With("list", 60, dir =>
    {
        var plugins = Plugins(3, "UnreadBusy.esp");
        var store = Path.Combine(dir, "hc_check_store_facegen.json");
        // the errors stand, so the faces are asked for alone
        Check(dir, plugins, key: "k");
        var r = Check(dir, plugins, key: "k", faces: true);
        Assert.False(File.Exists(store), "the faces are not kept as whole");
        Assert.Equal(1, r.Rows.Single(x => x.Plugin == "UnreadBusy.esp").Open.GetValueOrDefault("unread_faces"), "and it says whose are missing");
    });

    [Test]
    public static void A_plugin_named_by_one_family_alone_is_left_out() => FakeHouseCarl.With("list", 60, dir =>
    {
        var r = Check(dir, Plugins(3, "Half Lone.esp"), key: "k", faces: true);
        Assert.Equal(0, r.Notes.Count, "the faces of the others are checked: " + string.Join(" / ", r.Notes));
        Assert.Equal(1, r.Rows.Single(x => x.Plugin == "Half Lone.esp").Open.GetValueOrDefault("unread_plugin"), "and the plugin is named");
    });

    [Test]
    public static void Dark_faces_say_when_not_every_face_was_checked()
    {
        var d = DarkFace.Analyze([], new VirtualData(), [], "hc_check_facegen.jsonl", complete: false);
        Assert.Contains("did not check every face", string.Join(" ", d.Notes), "a check that left faces out");
        Assert.True(DarkFace.LeftOut(["{\"family\":\"errors\",\"class\":\"unread_faces\",\"plugin\":\"X.esp\",\"asked\":\"facegen\",\"ask_again\":true}"]) && !DarkFace.LeftOut(["{\"family\":\"facegen\"}"]), "read from the check's file");
    }

    [Test]
    public static void A_record_of_two_halves_has_the_values_of_the_later_plugin()
    {
        var dir = Directory.CreateTempSubdirectory("concord-join").FullName;
        try
        {
            string Part(string name, string winner)
            {
                var f = Path.Combine(dir, name);
                File.WriteAllLines(f, ["{\"total\":2,\"row_count\":2}", $"{{\"formid\":\"1:A.esp\",\"v\":\"{winner}\"}}", $"{{\"formid\":\"{name}\"}}"]);
                return f;
            }
            var (parts, to) = (new List<string> { Part("a", "early"), Part("b", "late") }, Path.Combine(dir, "to"));
            foreach (var last in new[] { true, false })
            {
                RecordsExtractor.JoinParts(parts, to, last);
                var lines = File.ReadAllLines(to);
                Assert.Equal(4, lines.Length, "each record once");
                Assert.Contains(last ? "late" : "early", lines[1], "and in its place");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Only_who_says_what_is_missing_goes_on_without_a_plugin() => FakeHouseCarl.With("list", 60, dir =>
    {
        using var hc = HouseCarlClient.Start();
        JsonObject Q() => new() { ["plugins"] = new JsonObject { ["names"] = new JsonArray("Good1.esp", "Unread1.esp") } };
        hc.CallTool("housecarl_records", Q(), goOn: true);
        var said = "";
        try { hc.CallTool("housecarl_records", Q()); } catch (InvalidOperationException e) { said = e.Message; }
        Assert.Contains("Unread1.esp", said, "another caller still gets the error");
    });

    [Test]
    public static void Only_the_faces_not_checked_says_so()
    {
        string[] rows = ["{\"housecarl_artifact\":1,\"total\":2,\"row_count\":2}",
            "{\"family\":\"errors\",\"class\":\"unread_faces\",\"plugin\":\"X.esp\",\"detail\":\"it ended\",\"asked\":\"facegen\",\"ask_again\":true}",
            "{\"family\":\"errors\",\"class\":\"dangling\",\"plugin\":\"Y.esp\",\"formid\":\"000800:Y.esp\",\"target\":\"000900:X.esp\"}"];
        var r = HcCheck.Read(rows, new Dictionary<string, string> { ["X.esp"] = "X", ["Y.esp"] = "Y" }, null, null, false);
        Assert.Contains("faces", r.Rows.Single(x => x.Plugin == "X.esp").Groups[0], "only its faces");
        Assert.Equal(1, r.Rows.Single(x => x.Plugin == "Y.esp").Open.GetValueOrDefault("dangling"), "a broken link into it stays broken");
        Assert.True(HouseCarlClient.MayPass("The process cannot access the file because it is being used by another process") && !HouseCarlClient.MayPass("Unexpected data"), "a file in use is asked again, a damaged one is not");
    }

    [Test]
    public static void A_refusal_says_the_reason_first_and_keeps_the_whole_answer()
    {
        const string why = "plugin 'Mod0004.esp' was excluded from this session: Mutagen could not read it through";
        var said = HouseCarlClient.Reason($"{Heading}\n  error: {why}\n");
        Assert.Equal(why, said.Split('\n')[0], "the first line is the reason, not the heading");
        Assert.Contains(Heading, said, "the whole answer follows");
        Assert.Equal("where= names no field 'X'", HouseCarlClient.Reason($"{Heading}\r\nwhere= names no field 'X'\r\nmore").Split('\n')[0], "a reason without 'error:'");
        Assert.Equal(why, HouseCarlClient.Reason("{\n  \"ok\": false,\n  \"error\": \"plugin \\u0027Mod0004.esp\\u0027 was excluded from this session: Mutagen could not read it through\"\n}").Split('\n')[0], "a JSON answer");
        foreach (var whole in new[] { "error: could not write the result artifact to 'Q:/no/x.jsonl'", Heading, "A plain sentence with a = in it.\nAnd another.", "" })
            Assert.Equal(whole, HouseCarlClient.Reason(whole), "an answer without a heading, or with nothing below it, stays as it is");
    }
}
