using System.Text.Json.Nodes;
using Concord.Core.Live;

namespace Concord.Tests;

/// <summary>concord live page, and the dump it is made from: the last whole one with what is newer laid over it.</summary>
public static class LivePageTests
{
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static string Menu(string name, int size) => $$"""
        {"mcm_id":"Q::{{name}}","script":"{{name}}MCM","name":"{{name}}","pages":[{"name":"P","options":[
          {"index":0,"type":"slider","label":"Size","value":{{size}},"slider":{"min":0,"max":10,"default":5} }]}]}
        """;

    private static string Sizes(string dir)
    {
        var (_, dump) = McmDumps.Current(dir)!.Value;
        return string.Join(",", McmDumps.Options(dump).Select(d => d.MenuName + d.Option["value"]));
    }

    /// <summary>Writes the files into a state folder's live\, each a minute newer than the one before.</summary>
    private static void With(string[] files, Action<string> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "concord-page-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "live"));
        try
        {
            for (var i = 0; i < files.Length; i++)
            {
                var f = Path.Combine(dir, "live", $"r{i}.json");
                File.WriteAllText(f, files[i]);
                File.SetLastWriteTimeUtc(f, new DateTime(2026, 12, 22, 10, i, 0, DateTimeKind.Utc));
            }
            test(dir);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string Dump(string extra, params string[] menus) => $$"""{"action":"dump"{{extra}},"mods":[{{string.Join(",", menus)}}]}""";
    private static string Set(int size, string dry = "false") => $$"""
        {"action":"apply","dry_run":{{dry}},"changes":[{"status":"set","after":{{size}},"change":{"script":"AMCM","page":"P","option":{"label":"Size","type":"slider"},"value":{{size}} } }]}
        """;

    [Test]
    public static void Newer_dumps_of_named_menus_and_writes_lie_over_the_whole_one()
    {
        With([Set(9), Dump("", Menu("A", 1), Menu("B", 2)), Dump(""","asked":["B"]""", Menu("B", 3)), Set(4), Set(7, dry: "true")], dir =>
        {
            Assert.Equal("A4,B3", Sizes(dir), "B as read later, A as set later; the older write and the dry run change nothing");
            Assert.Contains("r1.json", McmDumps.Current(dir)!.Value.File, "the whole dump is the one named");
        });
        With([Dump("", Menu("A", 1), Menu("B", 2)), Dump(""","stopped":"on request" """, Menu("A", 6))], dir =>
            Assert.Equal("A6,B2", Sizes(dir), "a stopped dump counts for the menus it reached"));
        With([Dump(""","asked":["A"]""", Menu("A", 6))], dir => Assert.Equal("A6", Sizes(dir), "no whole dump: what there is"));
        With([Set(4)], dir => Assert.True(McmDumps.Current(dir) == null, "a write alone is no dump"));
        With([], dir => Assert.True(McmDumps.Current(dir) == null, "nothing"));
    }

    [Test]
    public static void A_small_dump_of_an_older_Concord_is_not_taken_for_the_whole()
    {
        // 0.2.1 did not write "asked"
        With([Dump("", [.. "ABCDEFGH".Select(c => Menu(c.ToString(), 1))]), Dump("", Menu("B", 3))], dir =>
            Assert.Equal("A1,B3,C1,D1,E1,F1,G1,H1", Sizes(dir), "its one menu lies over the whole dump"));
    }

    /// <summary>Review 24 Dec: --out wrote over any file, a list of MO2's or a mod's own settings too.</summary>
    [Test]
    public static void Out_never_writes_over_a_file_that_is_not_Concords()
    {
        using var sb = new Sandbox();
        string Dump(string name, int value)
        {
            sb.Write("dumps/" + name, """{"action":"dump","mods":[{"mcm_id":"1","script":"XMCM","name":"X","pages":[{"name":"P","options":[{"index":0,"type":"toggle","label":"On","value":""" + (value == 1 ? "true" : "false") + "}]}]}]}");
            return Path.Combine(sb.Root, "dumps", name);
        }
        var (old, now) = (Dump("old.json", 0), Dump("now.json", 1));
        foreach (var (args, own) in new[] { (new[] { "live", "page", old }, "page.html"), (new[] { "live", "diff", old, now }, "back.json") })
        {
            foreach (var theirs in new[] { "modlist.txt", "mine" + Path.GetExtension(own) })
            {
                sb.Write("theirs/" + theirs, "[\"mine\"]");
                var f = Path.Combine(sb.Root, "theirs", theirs);
                var (no, why) = sb.Run([.. args, "--out", f]);
                Assert.True(no != 0, $"{args[1]} refuses {theirs}: {why}");
                Assert.Equal("[\"mine\"]", File.ReadAllText(f), $"{args[1]}: {theirs} is as it was");
            }
            var mine = Path.Combine(sb.Root, "out", own);
            foreach (var round in new[] { "new", "again" })
            {
                var (code, text) = sb.Run([.. args, "--out", mine]);
                Assert.True(code == 0 && File.Exists(mine), $"{args[1]} {round}: {text}");
            }
        }
    }

    [Test]
    public static void Page_shows_every_setting_as_text()
    {
        var (html, menus, settings) = McmPage.Build(Obj("""
            {"action":"dump","mods":[
              {"mcm_id":"1","script":"XMCM","name":"<font color='#fff'>Mod</font> X","pages":[{"name":"$Page","options":[
                {"index":0,"type":"header","label":"Head"},
                {"index":1,"type":"toggle","label":"<script>alert(1)</script>","value":true},
                {"index":2,"type":"slider","label":"Speed","value":0.30000001192092896,"slider":{"min":0,"max":1,"default":0.3}},
                {"index":3,"type":"slider","label":"Range","value":4,"slider":{"min":0,"max":9,"default":5}},
                {"index":4,"type":"menu","label":"Mode","value":1,"menu":{"default":0,"items":["Slow","$Fast"]}},
                {"index":5,"type":"menu","label":"Unread list","value":null,"value_text":"Loud","menu":{"items_unknown":true}},
                {"index":6,"type":"keymap","label":"Key","value":65},
                {"index":7,"type":"color","label":"Tint","value":255}]}]},
              {"mcm_id":"2","script":"YMCM","name":"Empty one","pages":[]}]}
            """), [], "2026-12-22 10:00", new Dictionary<string, string> { ["$Page"] = "General", ["$Fast"] = "Fast & loud" });
        Assert.Equal("1/7", $"{menus}/{settings}", "counts (a header is no setting)");
        Assert.True(!html.Contains("<script>alert"), "a label is text, never markup");
        Assert.Contains("<b>Mod X</b>", html, "a menu's name without its color");
        Assert.Contains("<h3>General</h3>", html, "the page in the player's words");
        Assert.Contains("<tr data-t=slider><td>Speed</td><td>0.3</td>", html, "a float as the player knows it, at its default");
        Assert.Contains("<tr data-t=slider data-c><td>Range</td><td>4</td>", html, "marked as off its default");
        Assert.Contains("<td>Fast &amp; loud</td><td class=q>of: Slow, Fast &amp; loud; default Slow</td>", html, "a choice by its words");
        Assert.Contains("<td>Unread list</td><td>Loud</td>", html, "a list that could not be read: what the menu shows");
        Assert.Contains("<td>F7</td>", html, "a key by its name");
        Assert.Contains("#0000FF", html, "a color");
        Assert.Contains("No settings read: Empty one", html, "a menu that is missing is named");
        Assert.True(!html.Contains("http"), "nothing is loaded from the internet");
    }
}
