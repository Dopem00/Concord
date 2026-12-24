using System.Text.Json.Nodes;
using Concord.Core.Live;

namespace Concord.Tests;

/// <summary>concord live --own: the companion works in the menus without MCM Bridge. What Concord checks and adds before
/// such a request goes out.</summary>
public static class LiveOwnTests
{
    private const string OwnId = "own:mod.esp|000800|modmcm";

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Test]
    public static void Own_is_refused_where_it_would_not_be_what_runs()
    {
        Assert.Equal(null, Companion.OwnRefusal(Obj("""{"hosts":["bridge","own"],"bridge_loaded":false}""")), "a new companion without MCM Bridge");
        Assert.Contains("too old", Companion.OwnRefusal(Obj("""{"bridge_loaded":false}"""))!, "an old one would ignore the field and use MCM Bridge");
        Assert.Contains("leave --own out", Companion.OwnRefusal(Obj("""{"hosts":["bridge","own"],"bridge_loaded":true}"""))!, "two hosts must not work in the same menus");
        Assert.Contains("no companion status", Companion.OwnRefusal(null)!, "nothing known");
    }

    [Test]
    public static void Own_write_asks_for_no_bridge_version_but_for_the_companions()
    {
        var status = Obj("""{"hosts":["bridge","own"],"bridge_loaded":false}""");
        Assert.True(Companion.WriteRefusal(status, null, false) != null, "without --own the MCM Bridge version is checked");
        Assert.Equal(null, Companion.WriteRefusal(status, null, false, own: true), "with it there is none");
        Assert.Contains("other build", Companion.WriteRefusal(status, "other build", false, own: true)!, "another companion build still stops a write");
    }

    [Test]
    public static void A_change_gets_the_menu_id_of_the_way_it_is_sent()
    {
        Assert.True(Companion.NeedsMenu(Obj("""{"mcm_id":"Quest::ModMCM"}"""), own: true), "MCM Bridge's id says nothing to the own way");
        Assert.True(Companion.NeedsMenu(Obj($$"""{"mcm_id":"{{OwnId}}"}"""), own: false), "nor the other way round");
        Assert.True(!Companion.NeedsMenu(Obj($$"""{"mcm_id":"{{OwnId}}"}"""), own: true), "its own id stays");
        Assert.True(Companion.NeedsMenu(Obj("""{"mcm_id":""}"""), own: false), "none at all");

        // an undo file written through MCM Bridge, applied with --own
        var changes = JsonNode.Parse("""
            [{"mcm_id":"Quest::ModMCM","script":"ModMCM","menu_name":"Mod","page":"P","option":{"label":"A"},"value":true},
             {"mcm_id":"Quest::Gone","script":"Gone","menu_name":"Gone","page":"P","option":{"label":"B"},"value":true}]
            """)!.AsArray();
        var registry = JsonNode.Parse($$"""[{"mcm_id":"{{OwnId}}","name":"Mod","script":"modmcm"}]""")!.AsArray();
        var left = Companion.ResolveMenus(changes, registry, own: true);
        Assert.Equal(1, changes.Count, "the menu the game does not run is left out");
        Assert.Equal(OwnId, changes[0]!["mcm_id"]!.GetValue<string>(), "found by its script");
        Assert.Contains("the game runs no such menu", left.Single(), "and says so without naming MCM Bridge");
    }

    [Test]
    public static void Undo_removes_a_key_only_where_the_menu_allows_it()
    {
        static JsonObject Result(string can) => Obj($$"""
            {"changes":[{"status":"set","type":"keymap","before":-1,"after":65,"index":3{{can}},"change":{"mcm_id":"Q::Mod","page":"P","option":{"label":"Open","type":"keymap"},"value":65} }]}
            """);
        var (undo, cannot) = Companion.Undo(Result(""));
        Assert.Equal("0/1", $"{undo.Count}/{cannot.Count}", "no way to remove it is known");
        (undo, cannot) = Companion.Undo(Result(""","can_unmap":true"""));
        Assert.Equal("1/0", $"{undo.Count}/{cannot.Count}", "the menu allows it");
        Assert.Equal(-1, undo[0]!["value"]!.GetValue<int>(), "no key");
    }

    [Test]
    public static void Dumps_of_the_two_ways_compare_by_script()
    {
        static JsonObject Dump(string id, string script, string host, bool on) => Obj($$"""
            {"action":"dump"{{host}},"mods":[{"mcm_id":"{{id}}","script":"{{script}}","name":"Mod","status":"ok","pages":[{"name":"P","index":0,
              "options":[{"index":0,"type":"toggle","label":"A","value":{{(on ? "true" : "false")}}}]}]}]}
            """);
        var diff = McmDiff.Between(Dump("Quest::ModMCM", "ModMCM", "", true), Dump(OwnId, "modmcm", ""","host":"own" """, false));
        Assert.Equal(1, diff.Apply.Count, "one menu, one difference");
        Assert.Equal(OwnId, diff.Apply[0]!["mcm_id"]!.GetValue<string>(), "the way back names the menu as the newer dump does");
        Assert.Equal(true, diff.Apply[0]!["value"]!.GetValue<bool>(), "and the old value");
    }

    [Test]
    public static void Choices_come_from_the_newest_dump_that_has_them()
    {
        static JsonObject Dump(string menu) => Obj($$"""
            {"action":"dump","mods":[{"mcm_id":"Quest::ModMCM","script":"ModMCM","name":"Mod","pages":[{"name":"P","options":[
              {"index":0,"type":"menu","label":"Mode","menu":{{menu}}},{"index":2,"type":"toggle","label":"On","value":true}]}]}]}
            """);
        var changes = JsonNode.Parse("""
            [{"mcm_id":"","script":"ModMCM","page":"P","option":{"label":"Mode","type":"menu"},"value":1},
             {"mcm_id":"","script":"ModMCM","page":"P","option":{"label":"On","type":"toggle"},"value":false},
             {"mcm_id":"","script":"ModMCM","page":"P","option":{"label":"Mode","type":"menu"},"value":0,"choices":["own list"]}]
            """)!.AsArray();
        var filled = McmDumps.FillChoices(changes, [Dump("""{"index":0,"items_unknown":true}"""), Dump("""{"index":0,"items":["Slow","Fast"]}"""), Dump("""{"index":0,"items":["Old"]}""")]);
        Assert.Equal(1, filled, "only the menu change without a list");
        Assert.Equal("""["Slow","Fast"]""", changes[0]!["choices"]!.ToJsonString(), "the newest list, past a dump of the own way that has none");
        Assert.True(changes[1]!["choices"] == null, "a switch has no choices");
        Assert.Equal("""["own list"]""", changes[2]!["choices"]!.ToJsonString(), "a list the change brings stays");
    }
}
