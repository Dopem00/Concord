using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Verify;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>Real faults that look as much as possible like the false alarms of FalseAlarmTests and LinkWinnersTests: they must
/// still be named (25 Dec 2026, second reading of the false-alarm rules).</summary>
public static class HiddenFaultTests
{
    // ---- LOOT ----

    [Test]
    public static void Loot_still_names_a_file_in_the_games_folder_that_a_pattern_finds()
    {
        string Text(string pattern, string file)
        {
            using var sb = new Sandbox(new Dictionary<string, string> { ["mods/M/A Patch.esp"] = "x" });
            sb.Write("masterlist.yaml", $"plugins:\n  - name: 'A Patch.esp'\n    inc:\n      - '{pattern}'\n");
            var inst = new Instance(sb.Root);
            File.WriteAllText(Path.Combine(inst.GamePath, file), "x");
            var r = Loot.Check(Path.Combine(sb.Root, "masterlist.yaml"), inst, VirtualData.Build(inst.Profile("Test")),
                [new PluginSummary("A Patch.esp", "M", true, false, false, false, 1, [])], Path.Combine(sb.Root, "crc.json"));
            return string.Join("; ", r.Plugins.SelectMany(p => p.Findings).Select(f => f.Text));
        }
        Assert.Contains("incompatible with ../d3dx9_42.dll", Text("../d3dx9_42.dll", "d3dx9_42.dll"), "by its name");
        Assert.Contains("incompatible with ../d3dx9_4.\\.dll", Text("../d3dx9_4.\\.dll", "d3dx9_42.dll"), "by a pattern");
        Assert.Equal("", Text("../d3dx9_4.\\.dll", "other.dll"), "nothing there");
    }

    // ---- keys ----

    private static string? Keys(int code, params string[] helps) => (string?)Hotkeys.Summary([.. helps.Select((h, i) =>
        new Binding(code, Hotkeys.Name(code), $"Mod {i}", $"mcmhelper:Mod {i}|iKey:Keys", "Hotkey", "page", "SKSE", null, false, h, null, null, null, null))])
        ["clashes"]!.AsArray().SingleOrDefault()?["verdict"];

    [Test]
    public static void Two_held_keys_that_act_by_themselves_may_clash()
    {
        const int shift = 42, pad = 274;
        Assert.Equal("judge", Keys(shift, "Hold this key while sprinting to slide.", "Hold this key while sneaking to go prone."), "each does something without another key");
        Assert.Equal("judge", Keys(pad, "The button to hold while in combat to lock on.", "Hold this button before landing to roll."), "on a gamepad too");
        // held for another key: nothing happens when it is pressed alone
        Assert.Equal("probably-no-clash", Keys(shift, "Key to hold before pressing the follow key.", "Hold this key while clicking an item to drop all."), "two helpers");
        Assert.Equal("probably-no-clash", Keys(shift, "The key to hold with the hotkey below.", "Hold this key while equipping a ring to choose a finger."), "two helpers, other words");
        // both wait for the same second key or click: it does two things
        Assert.Equal("judge", Keys(shift, "Hold this key while clicking an item to drop all.", "Hold this key while left-clicking an item to sell all."), "the same click");
        Assert.Equal("judge", Keys(shift, "Hold this key while pressing forward to dodge.", "Key to hold before pressing the forward key."), "the same key");
        Assert.Equal("probably-no-clash", Keys(shift, "Hold this key while pressing forward to dodge.", "Hold this key while pressing back to roll."), "another key");
        Assert.Equal("probably-no-clash", Keys(shift, "Hold this key while right-clicking an item.", "Key to hold with the follow key."), "a click and a key");
        // the same second key in other words
        Assert.Equal("judge", Keys(shift, "Hold this key while equipping a ring to choose a finger.", "Hold this key before you equip a ring to wear two."), "the same ring");
        Assert.Equal("judge", Keys(shift, "Hold this key while pressing forward or back to dodge.", "Hold this key while pressing back to roll."), "one of two keys");
        Assert.Equal("judge", Keys(shift, "Hold this key while pressing jump in combat.", "Hold this key while tapping jump to climb."), "the same key at some time");
        Assert.Equal("judge", Keys(shift, "Hold this key while pressing the left mouse button.", "Hold this key while clicking an item."), "the left mouse button is the click");
        Assert.Equal("probably-no-clash", Keys(shift, "Hold this key while left-clicking an item.", "Hold this key while right-clicking an item."), "left and right");
        Assert.Equal("probably-no-clash", Keys(shift, "Hold this key while tapping forward to dodge.", "Hold this key while tapping back to roll."), "two directions");
    }

    [Test]
    public static void A_scene_key_and_a_free_camera_key_may_meet()
    {
        Assert.Equal("judge", Keys(37, "Next position during a scene.", "Slower while in free camera."), "the free camera is used in scenes");
        Assert.Equal("probably-no-clash", Keys(37, "Search in the inventory.", "Slower while in free camera."), "not in a menu");
    }

    // ---- scripts ----

    [Test]
    public static void An_add_on_without_its_mod_is_a_note_in_the_report()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        Json.Write(s.State("unlinked-scripts.json"), new List<UnlinkedScript>
        {
            new("a_AddOn", "Quests", ["xyzz_Quest"], true, "inert", "not used: an add-on for a mod you do not have. Install it", [], [], []),
            new("a_Other", "Quests", ["zzz_Main"], false, "inert", "not attached and nothing uses it", [], [], []),
        });
        var (code, text) = s.Run("report", "early");
        Assert.Equal(0, code, text);
        Assert.Contains("1 script(s) are add-ons for a mod you do not have", text, "a mod that was forgotten is found here");
        Assert.Contains("Quests: a_AddOn needs the script xyzz_Quest", text, "which one");
    }

    // ---- files a tool made ----

    private const string Tool = "mods/BodySlide Output/Interface/a.txt", Mod = "mods/Dress/Interface/a.txt";

    /// <summary>A tool's file over a mod's, with these ages in days. Mod Organizer keeps the date an author's file was made, so
    /// only the day it arrived says that a mod is newer than the tool's run.</summary>
    private static JsonNode Built(int toolWritten, int toolArrived, int modWritten, int modArrived)
    {
        using var s = new Sandbox(new Dictionary<string, string> { [Tool] = "built", [Mod] = "raw" });
        foreach (var (file, written, arrived) in new[] { (Tool, toolWritten, toolArrived), (Mod, modWritten, modArrived) })
        {
            File.SetCreationTimeUtc(Path.Combine(s.Root, file), DateTime.UtcNow.AddDays(-arrived));
            File.SetLastWriteTimeUtc(Path.Combine(s.Root, file), DateTime.UtcNow.AddDays(-written));
        }
        var (code, text) = s.Run("which", "--conflicts", "--under", "interface");
        Assert.Equal(0, code, text);
        return JsonNode.Parse(File.ReadAllText(s.State("conflicts.summary.json")))!;
    }

    [Test]
    public static void Only_the_file_the_tool_read_can_make_its_result_old()
    {
        // a tool reads the file that wins below its own: a newer one further down changes nothing
        using var s = new Sandbox(new Dictionary<string, string> { [Tool] = "built", [Mod] = "raw", ["mods/Below/Interface/a.txt"] = "lost" });
        int Differ(int dress, int below)
        {
            foreach (var (file, days) in new[] { (Tool, 10), (Mod, dress), ("mods/Below/Interface/a.txt", below) })
            {
                File.SetCreationTimeUtc(Path.Combine(s.Root, file), DateTime.UtcNow.AddDays(-days));
                File.SetLastWriteTimeUtc(Path.Combine(s.Root, file), DateTime.UtcNow.AddDays(-days));
            }
            return DifferNow();
        }
        int DifferNow()
        {
            var (code, text) = s.Run("which", "--conflicts", "--under", "interface");
            Assert.Equal(0, code, text);
            return (int)JsonNode.Parse(File.ReadAllText(s.State("conflicts.summary.json")))!["differ"]!;
        }
        Assert.Equal(0, Differ(dress: 30, below: 3), "the new file was never the one the tool reads");
        Assert.Equal(1, Differ(dress: 3, below: 30), "the one it reads is newer");
        // the one it reads cannot be compared (another program holds it): not "as intended" when it is newer
        File.WriteAllText(Path.Combine(s.Root, Mod), "later");
        using (File.Open(Path.Combine(s.Root, Mod), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(1, DifferNow(), "newer and not compared");
    }

    [Test]
    public static void A_mod_installed_after_the_tool_ran_is_not_as_intended()
    {
        var r = Built(toolWritten: 10, toolArrived: 10, modWritten: 400, modArrived: 3);
        Assert.Equal(1, (int)r["differ"]!, "the tool never saw this file: its result shows the mod from before");
        Assert.Contains("hide: BodySlide Output (1)", r["notes"]!.ToJsonString(), "and which tool to run again");
        Assert.Equal(0, (int)Built(10, 10, 400, 30)["differ"]!, "installed before the tool ran");
        Assert.Equal(0, (int)Built(10, 40, 400, 30)["differ"]!, "the tool wrote over its file of an earlier run");
        Assert.Equal(0, (int)Built(10, 2, 400, 1)["differ"]!, "the whole list was copied to another drive: the days say nothing");
    }

    // ---- broken links ----

    private const uint Gone = 0x000BAD, Fine = 0x000900;

    private static byte[] Link(uint id, params uint[] targets) => Record("WEAP", id, Cat([Sub("EDID", Z("Rec")), .. targets.Select(t => Sub("KNAM", U32(t)))]));

    private static string Row(string plugin, string target, string formId = "000800:Base.esm", string type = "Weapon") => new JsonObject
    {
        ["family"] = "errors", ["class"] = "dangling", ["plugin"] = plugin, ["formid"] = formId, ["record_type"] = type, ["target"] = target,
    }.ToJsonString();

    private static int Broken(string dir, string plugin, string[] rows, params string[] order) =>
        HcCheck.Read(rows, order.ToDictionary(p => p, p => "Mod " + p), null, null, false, order: order.Select(p => (p, Path.Combine(dir, p))))
            .Rows.FirstOrDefault(x => x.Plugin == plugin)?.Open.GetValueOrDefault("dangling") ?? 0;

    [Test]
    public static void A_later_plugin_that_repairs_only_a_part_hides_nothing_else()
    {
        var dir = Directory.CreateTempSubdirectory("concord-hidden-").FullName;
        new EspBuilder().Top("WEAP", Link(0x800, Fine), Link(0x801, Fine)).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link(0x800, Gone, 0xBAE), Link(0x801, Gone)).Save(dir, "Bad.esp");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link(0x800, Fine, 0xBAE)).Save(dir, "Half.esp");
        string[] one = [Row("Bad.esp", "000BAD:Base.esm")], two = [.. one, Row("Bad.esp", "000BAE:Base.esm")];
        Assert.Equal(0, Broken(dir, "Bad.esp", one, "Base.esm", "Bad.esp", "Half.esp"), "the repaired one");
        Assert.Equal(1, Broken(dir, "Bad.esp", two, "Base.esm", "Bad.esp", "Half.esp"), "the second link of the same record is still broken");
        Assert.Equal(1, Broken(dir, "Bad.esp", [.. one, Row("Bad.esp", "000BAD:Base.esm", "000801:Base.esm")], "Base.esm", "Bad.esp", "Half.esp"), "the same target in a record nobody repairs");
        Assert.Equal(1, Broken(dir, "Half.esp", [.. two, Row("Half.esp", "000BAE:Base.esm")], "Base.esm", "Bad.esp", "Half.esp"), "the last copy's own broken link is counted there");
    }

    [Test]
    public static void The_same_broken_link_written_with_another_number_is_still_broken()
    {
        // the last plugin has one master more in front, so the same target has another first byte in its file
        var dir = Directory.CreateTempSubdirectory("concord-hidden-").FullName;
        new EspBuilder().Save(dir, "Zero.esm");
        new EspBuilder().Top("WEAP", Link(0x800, Fine)).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link(0x800, Gone)).Save(dir, "Bad.esp");
        new EspBuilder().Master("Zero.esm").Master("Base.esm").Top("WEAP", Link(0x01000800, 0x01000BAD)).Save(dir, "Last.esp");
        Assert.Equal(1, Broken(dir, "Bad.esp", [Row("Bad.esp", "000BAD:Base.esm")], "Zero.esm", "Base.esm", "Bad.esp", "Last.esp"), "no row names the last copy: stays");
        // a location's lists are put together from every plugin
        new EspBuilder().Master("Base.esm").Top("LCTN", Record("LCTN", 0x810, Sub("PNAM", U32(Gone)))).Save(dir, "Place.esp");
        new EspBuilder().Master("Base.esm").Top("LCTN", Record("LCTN", 0x810, Sub("PNAM", U32(Fine)))).Save(dir, "Place2.esp");
        Assert.Equal(1, Broken(dir, "Place.esp", [Row("Place.esp", "000BAD:Base.esm", "000810:Base.esm", "Location")], "Base.esm", "Place.esp", "Place2.esp"), "a location");
    }
}
