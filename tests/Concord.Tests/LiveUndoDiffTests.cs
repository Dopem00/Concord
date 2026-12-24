using System.Text.Json.Nodes;
using Concord.Core.Live;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>concord live, after 0.2.0: stop (a running job ends on request), the undo file of a write, and diff (two
/// dumps compared, with the changes back to the older one).</summary>
public static class LiveUndoDiffTests
{
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    /// <summary>A dump of one menu "Mod" with one page "General".</summary>
    private static JsonObject Dump(string options, string status = "ok", string extra = "") =>
        Obj($$"""{"action":"dump"{{extra}},"mods":[{"mcm_id":"Q::Mod","name":"Mod","status":"{{status}}","pages":[{"name":"General","index":0,"options":[{{options}}]}]}]}""");

    private static McmDiff Diff(string old, string now) => McmDiff.Between(Dump(old), Dump(now));

    private static (Companion C, string Dir) Temp()
    {
        var dir = Path.Combine(Path.GetTempPath(), "concord-live-" + Guid.NewGuid().ToString("N")[..8]);
        var c = new Companion(dir);
        Directory.CreateDirectory(Path.Combine(c.Folder, "results"));
        return (c, dir);
    }

    private static void Status(Companion c, string state) =>
        AtomicFile.WriteAllText(Path.Combine(c.Folder, "status.json"), $$"""{"state":"{{state}}"}""");

    // ---- undo

    [Test]
    public static void Undo_restores_the_old_values_last_change_first()
    {
        var (undo, cannot) = Companion.Undo(Obj("""
            {"dry_run":false,"changes":[
              {"status":"set","type":"slider","before":6,"after":7,"index":4,"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Size","type":"slider","index":4},"value":7}},
              {"status":"unchanged","before":true,"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Same"},"value":true}},
              {"status":"set_unverified","type":"slider","before":7,"index":4,"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Size","type":"slider","index":4},"value":8}},
              {"status":"timed_out","type":"toggle","before":false,"index":1,"change":{"mcm_id":"Q::Mod","page":"P","option":{"state":"On"},"value":true}},
              {"status":"failed","before":1,"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Refused"},"value":2}},
              {"status":"not_run","change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Later"},"value":2}}]}
            """));
        Assert.Equal("false,7,6", string.Join(",", undo.Select(u => u!["value"]!.ToJsonString())), "old values, last change first");
        Assert.Equal("On", undo[0]!["option"]!["state"]!.GetValue<string>(), "the option keeps its own identity");
        Assert.Equal(0, cannot.Count, "all of them have a way back");
    }

    [Test]
    public static void Undo_of_a_fallback_write_names_the_option_that_was_found()
    {
        var (undo, _) = Companion.Undo(Obj("""
            {"changes":[{"status":"set","type":"toggle","before":false,"index":9,"fallback":"its state \"Old\" matched no single control",
              "change":{"mcm_id":"Q::Mod","page":"P","option":{"state":"Old","setting_id":"x","label":"On","index":3},"value":true}}]}
            """));
        var option = undo[0]!["option"]!.AsObject();
        Assert.True(option["state"] == null && option["setting_id"] == null, "the identity that missed is gone, a plain --write takes it");
        Assert.Equal(9, option["index"]!.GetValue<int>(), "where it was found");
        Assert.Equal("toggle", option["type"]!.GetValue<string>(), "and as what");
    }

    [Test]
    public static void Undo_says_what_has_no_way_back()
    {
        var (undo, cannot) = Companion.Undo(Obj("""
            {"changes":[
              {"status":"set","type":"keymap","before":-1,"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Hotkey"},"value":21}},
              {"status":"set","type":"menu","before":null,"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Theme"},"value":1}}]}
            """));
        Assert.Equal(0, undo.Count, "neither can be set back");
        Assert.Equal(2, cannot.Count, "both are named");
        Assert.Contains("Hotkey: it had no key", string.Join("\n", cannot), "an unbound key");
        Assert.Contains("Theme: its old value was not read", string.Join("\n", cannot), "no old value");
    }

    // ---- stop

    [Test]
    public static void Stop_withdraws_a_waiting_request_and_says_when_nothing_runs()
    {
        var (c, dir) = Temp();
        try
        {
            Status(c, "idle");
            Assert.Contains("nothing to stop", c.Stop(TimeSpan.Zero).Say, "idle");
            c.Send(new JsonObject { ["id"] = "w1", ["action"] = "dump" });
            var (ended, say) = c.Stop(TimeSpan.Zero);
            Assert.True(ended, "nothing runs");
            Assert.Contains("request w1 was still waiting: withdrawn", say, "the waiting one");
            Assert.False(File.Exists(c.RequestFile), "is gone");
            Assert.False(File.Exists(c.StopFile), "no stop file for a job that never ran");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Stop_names_the_running_job_in_the_stop_file()
    {
        var (c, dir) = Temp();
        try
        {
            Status(c, "running concord-1-2: dump 3/9 A: Menu");
            Assert.Equal("concord-1-2", c.RunningId(), "the id, without the progress text");
            var (ended, say) = c.Stop(TimeSpan.Zero);
            Assert.False(ended, "it still runs");
            Assert.Contains("still runs", say, "and that is said");
            Assert.Equal("concord-1-2", File.ReadAllText(c.StopFile), "the plugin compares this with its job");
            var idle = Task.Run(() => { Thread.Sleep(300); Status(c, "idle"); });
            Assert.True(c.Stop(TimeSpan.FromSeconds(20)).Ended, "ended once the plugin is idle");
            idle.Wait();
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- diff

    [Test]
    public static void Diff_lists_changes_and_writes_the_way_back()
    {
        var d = Diff(
            """{"index":1,"type":"toggle","label":"On","state":"OnST","value":true},{"index":2,"type":"slider","label":"Size","value":0.3},{"index":3,"type":"color","label":"Tint","value":255}""",
            """{"index":5,"type":"toggle","label":"Enabled","state":"OnST","value":false},{"index":6,"type":"slider","label":"Size","value":0.30000001192092896},{"index":7,"type":"color","label":"Tint","value":16711680}""");
        Assert.Equal(3, d.Compared, "all three pairs, the first by its state although its label changed");
        Assert.Equal(2, d.Changed.Count, "a float's rounding is no change");
        Assert.Contains("Mod / General / Enabled: true -> false", d.Changed[0], "the toggle");
        Assert.Contains("0x0000FF -> 0xFF0000", d.Changed[1], "a color as people write it");
        Assert.Equal(2, d.Apply.Count, "both can be set back");
        Assert.Equal("""{"mcm_id":"Q::Mod","menu_name":"Mod","page":"General","option":{"label":"Enabled","type":"toggle","index":5,"nth":0,"state":"OnST"},"value":true}""",
            d.Apply[0]!.ToJsonString(), "NEW's option, OLD's value");
    }

    [Test]
    public static void Diff_compares_a_menu_by_its_item_when_the_items_moved()
    {
        const string old = """{"index":1,"type":"menu","label":"Theme","value":1,"menu":{"items":["A","B"]}}""";
        Assert.Equal(0, Diff(old, """{"index":1,"type":"menu","label":"Theme","value":2,"menu":{"items":["New","A","B"]}}""").Changed.Count, "still B");
        var d = Diff(old, """{"index":1,"type":"menu","label":"Theme","value":1,"menu":{"items":["New","A","B"]}}""");
        Assert.Contains("\"B\" -> \"A\"", d.Changed[0], "the same index is another item now");
        Assert.Equal(2, d.Apply[0]!["value"]!.GetValue<int>(), "B's index in NEW");
        var gone = Diff(old, """{"index":1,"type":"menu","label":"Theme","value":0,"menu":{"items":["A","C"]}}""");
        Assert.Equal(0, gone.Apply.Count, "B is gone");
        Assert.Contains("NEW has no choice \"B\"", gone.NotApplicable[0], "and that is said");
    }

    [Test]
    public static void Diff_leaves_out_what_apply_cannot_set()
    {
        var d = Diff(
            """{"index":1,"type":"text","label":"Reset","value":"a"},{"index":2,"type":"keymap","label":"Key","value":-1},{"index":3,"type":"slider","label":"Size","value":9},{"index":4,"type":"toggle","label":"Off","value":true}""",
            """{"index":1,"type":"text","label":"Reset","value":"b"},{"index":2,"type":"keymap","label":"Key","value":21},{"index":3,"type":"slider","label":"Size","value":1,"slider":{"min":0,"max":5}},{"index":4,"type":"toggle","label":"Off","value":false,"disabled":true}""");
        Assert.Equal(3, d.Changed.Count, "the settings");
        Assert.Contains("Reset: \"a\" -> \"b\"", d.ChangedText.Single(), "a text line stands apart");
        Assert.Equal(0, d.Apply.Count, "none is applied");
        var why = string.Join("\n", d.NotApplicable);
        foreach (var part in new[] { "Key: OLD has no key", "Size: OLD's value 9 is outside NEW's range 0 to 5", "Off: the option is disabled" })
            Assert.Contains(part, why, part);
    }

    [Test]
    public static void Diff_tells_same_named_options_apart_and_lists_added_and_removed_ones()
    {
        var d = Diff(
            """{"index":1,"type":"toggle","label":"Use","value":true},{"index":2,"type":"toggle","label":"Use","value":true},{"index":3,"type":"toggle","label":"Gone","value":true},{"index":4,"type":"unknown","label":"Header"},{"index":8,"type":"toggle","value":true}""",
            """{"index":1,"type":"toggle","label":"Use","value":true},{"index":2,"type":"toggle","label":"Use","value":false},{"index":3,"type":"toggle","label":"Added","value":true}""");
        Assert.Equal(1, d.Changed.Count, "only the second 'Use'");
        Assert.Equal(1, d.Apply[0]!["option"]!["nth"]!.GetValue<int>(), "named as the second");
        Assert.Equal("Mod / General / Gone", string.Join("|", d.OnlyOld), "a header or an option without a name is not listed");
        Assert.Equal("Mod / General / Added", string.Join("|", d.OnlyNew), "added");
    }

    [Test]
    public static void The_mcp_diff_sends_the_older_dump_first()
    {
        var tool = Concord.Cli.McpServer.Tools.Single(t => t.Name == "concord_live");
        Assert.Equal("live diff a.json b.json", string.Join(" ", tool.Args(Obj("""{"action":"diff","old":"a.json","file":"b.json"}"""))), "OLD, then NEW, no bare option");
    }

    [Test]
    public static void Diff_does_not_call_unread_menus_removed()
    {
        const string one = """{"index":1,"type":"toggle","label":"Use","value":true}""";
        var stopped = McmDiff.Between(Dump(one), Obj("""{"action":"dump","stopped":"stopped on request after 0 of 9 menus","mods":[]}"""));
        Assert.Equal(0, stopped.OnlyOld.Count, "NEW never reached the menu");
        Assert.Contains("NEW is not a whole dump", stopped.NotCompared[0], "that is said instead");
        var partial = McmDiff.Between(Dump(one + ",{\"index\":2,\"type\":\"toggle\",\"label\":\"More\",\"value\":true}"), Dump(one, "partial"));
        Assert.Equal(0, partial.OnlyOld.Count, "a menu that was read in part");
        Assert.Contains("NEW did not read it whole (partial)", partial.NotCompared[0], "named");
        try { McmDiff.Between(Obj("""{"action":"status","mods":[]}"""), Dump(one)); }
        catch (InvalidDataException e) { Assert.Contains("not a dump", e.Message, "a status result"); return; }
        throw new Exception("a status result was compared");
    }
}
