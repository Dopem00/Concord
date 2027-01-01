using System.Text.Json.Nodes;
using Concord.Core.Update;
using Concord.Core.Util;
using LiveFile = Concord.Core.Update.LiveFile;

namespace Concord.Tests;

/// <summary>0.2.5, an update is not called safe when the text under the file says otherwise: it is made for another version of the
/// game, or it needs a new game or another mod. Made-up pages, worded as real ones are.</summary>
public static class UpdTextTests
{
    private const long Day0 = 1_793_491_200;
    private static LiveFile F(long id, string version, string category, int day, string? text = null, params string[] log) =>
        new(id, "Containers SE", version, category, Day0 + day * 86400L, Changelog: log.Length > 0 ? [.. log] : null, Description: text);

    private static PlanRow Row(string? game, bool dll, params LiveFile[] files) => UpdatePlan.Build([new InstalledMod("Containers", "42", files[0].Version, [$"{files[0].FileId}"], null, 0)],
        new Dictionary<string, LivePage> { ["42"] = new() { ModId = "42", Name = "Containers SE", Version = files[^1].Version, Status = "published", Files = [.. files] } },
        [], [], [], _ => dll, game: game).Rows[0];

    private static string Why(PlanRow r) => string.Join("; ", r.Why);

    private const string ForNow = "SKSE 2.3.1 / SSE (SAE) 1.7.104", ForOld = "SKSE 2.0.19 or 2.0.20 / SSE 1.5.97<br /><br />(The last release before AE)";

    [Test]
    public static void A_file_for_another_game_version_is_never_safe_and_the_plan_says_why()
    {
        var r = Row("1.7.104.0", true, F(10, "4.3.2", "MAIN", 0, ForNow), F(20, "4.3.4", "MAIN", 30, ForOld));
        Assert.Equal("2", r.Tier, "the build for the old game, with a higher number: " + Why(r));
        Assert.Contains("the page says this file is for 1.5.97, SKSE 2.0.19; your game is 1.7.104", Why(r).Replace("SKSE 2.0.19, 1.5.97", "1.5.97, SKSE 2.0.19"), "why");
        Assert.Equal("1", Row("1.5.97.0", true, F(10, "4.3.2", "MAIN", 0, ForOld), F(20, "4.3.4", "MAIN", 30, ForOld)).Tier, "on the old game it is the right one");
        Assert.Equal("2", Row("1.6.1170.0", true, F(10, "4.3.2", "MAIN", 0), F(20, "4.3.4", "MAIN", 30, "Needs SKSE 2.3.1")).Tier, "only SKSE is named, the one for the newer game");
    }

    [Test]
    public static void A_file_that_fits_or_names_no_version_keeps_its_tier()
    {
        foreach (var text in new[] { null, "", "Load it last", "Supports SE 1.5.97<br />Supports AE 1.6.640 and higher.", "For Skyrim 1.6.640 - 1.7.104. Also works for 1.6.1179 (GOG)", "For game version 1.7.99.0 (And later).",
                     "For 1.5.97, 1.6.1170, 1.4.15 (VR), or 1.7.104. Other versions may work", "AE 1.6.629 and newer", "Requires SKSE 2.0.17 or newer", "If you're still using 1.5.97, take version 2.0.", "Slide only, also works with 1.5.97", "Version 1.6.2 with new colours" })
            Assert.Equal("1", Row("1.7.104.0", true, F(10, "4.3.2", "OLD_VERSION", 0), F(20, "4.3.4", "MAIN", 30, text)) is var r ? r.Tier : "", $"'{text}': {Why(r)}");
    }

    [Test]
    public static void Without_a_game_version_the_plan_says_nothing_about_it()
    {
        foreach (var game in new[] { null, "", "no number", "1.7" })
        {
            var r = Row(game, true, F(10, "4.3.2", "MAIN", 0, ForNow), F(20, "4.3.4", "MAIN", 30, ForOld));
            Assert.Equal("1", r.Tier, $"game '{game}': nothing known, nothing changed: {Why(r)}");
            Assert.False(Why(r).Contains("your game is"), "and nothing said: " + Why(r));
        }
    }

    [Test]
    public static void What_stands_under_the_file_or_far_down_in_the_notes_counts()
    {
        PlanRow Said(string? text, string? had = null, params string[] log) => Row("1.7.104.0", false, F(10, "1.01", "OLD_VERSION", 0, had), F(20, "1.03", "MAIN", 30, text, log));
        var stop = Said("If you want lods run Dyndolod after installation.<br /><br />Save game compatible now! If you have version 1.01 or older installed and already started a new game DO NOT UPDATE :) Otherwise it's the same");
        Assert.Equal("3", stop.Tier, "do not update: " + Why(stop));
        Assert.Contains("DO NOT UPDATE", Why(stop), "in the author's words");
        Assert.Equal("3", Said("Load at the bottom<br />Updating from V3 requires a new game. Some V3 add-ons may not work").Tier, "a new game");
        var far = Said(null, null, [.. Enumerable.Repeat("Added another rule for the names of people in the north", 9).Select((s, i) => $"{s} {i}"), "REQUIRES SPID 7+"]);
        Assert.Equal("3", far.Tier, "behind the first 240 letters: " + Why(far));
        Assert.Contains("REQUIRES SPID 7+", Why(far), "and quoted");
        Assert.True(far.Changelog.Length < 260, "the plan's own line stays short");
    }

    [Test]
    public static void Long_texts_do_not_raise_a_false_alarm()
    {
        PlanRow Said(string? text, string? had = null, params string[] log) => Row("1.7.104.0", false, F(10, "1.0", "OLD_VERSION", 0, had), F(20, "2.0", "MAIN", 30, text, log));
        var long1 = Enumerable.Repeat("Moved a lamp in the big hall a little to the left side", 9).Select((s, i) => $"{s} {i}").ToList();
        foreach (var t in new[] { "Fixed a crash when starting a new game", "Removed the \"Skip\" button from the first room", "The first rank now requires 30 Light Armor", "A clean save should not be necessary", "Safe to update mid-game" })
            Assert.Equal("1", Said(null, null, [.. long1, t]) is var r ? r.Tier : "", $"'{t}': {Why(r)}");
        Assert.Equal("1", Said("Requires Lamps 2+.", "Made for towns. Requires Lamps 2+.").Tier, "the installed file needed it already");
    }

    /// <summary>The command tells the plan which game it is. An answer an older Concord kept has no text: then the plan is as it was.</summary>
    [Test]
    public static void The_command_reads_the_game_version_and_old_answers_still_work()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Containers/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=42\nversion=4.3.2\n[installedFiles]\nsize=1\n1\\modid=42\n1\\fileid=10\n",
            ["mods/Containers/SKSE/Plugins/Containers.dll"] = "x",
        });
        var game = Path.Combine(sb.Root, "game");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(sb.Root, "ModOrganizer.ini"), $"[General]\ngameName=Skyrim Special Edition\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllBytes(Path.Combine(game, "SkyrimSE.exe"), VrNexusAndUpdatesTests.Versioned("1.7.104.0"));
        PlanRow Plan(bool texts)
        {
            JsonObject File1(long id, string version, int day, string text)
            {
                var o = new JsonObject { ["file_id"] = id, ["name"] = "Containers SE", ["version"] = version, ["category"] = "MAIN", ["date"] = Day0 + day * 86400L };
                if (texts) o["description"] = text;
                return o;
            }
            Directory.CreateDirectory(Path.Combine(sb.Ws, "cache"));
            File.WriteAllText(Path.Combine(sb.Ws, "cache", "updates-nexus.json"), new JsonObject
            {
                ["taken"] = "2026-12-31T12:00:00", ["changelogs"] = new JsonArray("42"),
                ["pages"] = new JsonObject { ["42"] = new JsonObject { ["mod_id"] = "42", ["name"] = "Containers SE", ["version"] = "4.3.2", ["status"] = "published",
                    ["files"] = new JsonArray(File1(10, "4.3.2", 0, ForNow), File1(20, "4.3.4", 30, ForOld)) } },
            }.ToJsonString());
            var (code, text) = sb.Run("updates", "plan", "--offline");
            Assert.Equal(0, code, text);
            return Json.Read<UpdatePlanReport>(sb.State("updates-plan.json"))!.Rows.Single();
        }
        var r = Plan(texts: true);
        Assert.Equal("2", r.Tier, "not safe: " + Why(r));
        Assert.Contains("your game is 1.7.104", Why(r), "the version of the game's own file");
        var old = Plan(texts: false);
        Assert.Equal("1", old.Tier, "kept by an older Concord: no text, no new word: " + Why(old));
        File.Delete(Path.Combine(game, "SkyrimSE.exe"));
        Assert.Equal("1", Plan(texts: true).Tier, "no game file to read: as before");
    }
}
