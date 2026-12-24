using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Deliver;
using Concord.Core.Live;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>The delivery builders on fixture settings: config patches that change only the decided keys, the new profile's
/// game INIs, the companion's apply plan and how 'live apply' places its menus, and the installer's own sandbox test.</summary>
public static class DeliveryTests
{
    private static SettingRow Row(string id, string source, string kind, string? file = null, string? key = null, string menu = "",
        string? menuName = null, string? page = null, string label = "", int index = 0, string? state = null) =>
        new(id, "Fixture Mod", source, menu, menuName, page, null, label, label, index, state, kind, null, null, null, null, null, null,
            file, key, null, null, null, null, null, null);

    private static DeliveryItem Item(SettingRow r, string final, string route) => new(new FinalSetting(r, final, "set", "test", "rule:B1", false), route, null);

    [Test]
    public static void Config_patches_change_only_the_decided_keys()
    {
        var ini = ConfigPatcher.Patch(".ini", "[General]\n; turns the feature on\nbEnabled=1\nfChance=25.0\n", new Dictionary<string, string> { ["General.fChance"] = "50.0" });
        Assert.Equal(0, ini.Problems.Count, string.Join("; ", ini.Problems));
        Assert.Contains("; turns the feature on", ini.Text, "the comment stays");
        Assert.Contains("fChance=50.0", ini.Text, "the decided key");
        Assert.Contains("bEnabled=1", ini.Text, "the other key as it was");
        var json = ConfigPatcher.Patch(".json", "{\"a\": {\"b\": 1, \"c\": true}, \"d\": \"x\"}", new Dictionary<string, string> { ["a.b"] = "2" });
        Assert.Equal(0, json.Problems.Count, string.Join("; ", json.Problems));
        Assert.True(JsonNode.Parse(json.Text) is JsonObject o && o["a"]!["b"]!.GetValue<int>() == 2 && o["a"]!["c"]!.GetValue<bool>() && o["d"]!.GetValue<string>() == "x",
            "JSON: the decided key, the others unchanged");
    }

    [Test]
    public static void Game_inis_are_patched_from_where_the_game_reads_them()
    {
        var src = Directory.CreateTempSubdirectory("concord-ini-src-").FullName;
        var outDir = Path.Combine(Directory.CreateTempSubdirectory("concord-ini-out-").FullName, "profile-ini");
        File.WriteAllText(Path.Combine(src, "skyrim.ini"), "[Display]\n; brightness\nfGamma=1.0000\n[General]\nsLanguage=ENGLISH\n");
        var items = new List<DeliveryItem>
        {
            Item(Row("G1", "gameini", "slider", "Skyrim.ini", "Display.fGamma"), "1.2", "game-ini"),
            Item(Row("C1", "config", "slider", "x.ini", "General.a"), "1", "config"),
        };
        var r = Builders.GameInis(items, src, outDir);
        Assert.Equal(1, r.Delivered.Count, "the game-ini item only");
        var text = File.ReadAllText(Path.Combine(outDir, "skyrim.ini"));
        Assert.Contains("fGamma=1.2", text, "patched");
        Assert.Contains("; brightness", text, "the comment stays");
        Assert.Contains("sLanguage=ENGLISH", text, "the rest as the game had it");
    }

    [Test]
    public static void Live_plan_names_menus_and_values_the_companion_can_set()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("concord-live-").FullName, "live-apply.json");
        var items = new List<DeliveryItem>
        {
            Item(Row("M1", "mcm", "toggle", menu: "_Frost_Config", menuName: "Frostfall", page: "Gameplay", label: "Exposure", state: "s1"), "on", "manual"),
            Item(Row("M2", "mcm", "slider", menu: "_Frost_Config", menuName: "Frostfall", page: "Gameplay", label: "Rate", index: 1), "5", "manual"),
            Item(Row("M3", "mcm", "keymap", menu: "_Frost_Config", label: "Key"), "-1", "manual"),
            Item(Row("M4", "mcm", "toggle", menu: "_Frost_Config", label: "Delivered"), "on", "mcm-memory"),
        };
        var r = Builders.LivePlan(items, file);
        var changes = (JsonNode.Parse(File.ReadAllText(file))!["changes"] as JsonArray)!.OfType<JsonObject>().ToList();
        Assert.Equal(2, changes.Count, "manual MCM items the companion can take; delivered ones and an unbindable key left out");
        Assert.Equal("", changes[0]["mcm_id"]!.GetValue<string>(), "the menu id is the game's, looked up at apply time");
        Assert.Equal("_Frost_Config", changes[0]["script"]!.GetValue<string>(), "named by its script");
        Assert.True(changes[0]["value"]!.GetValue<bool>(), "a toggle as true / false");
        Assert.Equal(5.0, changes[1]["value"]!.GetValue<double>(), "a slider as a number");
        Assert.Equal(1, changes[1]["option"]!["nth"]!.GetValue<int>(), "the option's place among options with its label");
        Assert.True(r.Notes.Any(n => n.Contains("cannot take '-1'")), "the key that cannot be set is noted");
        Assert.Null(Builders.LiveValue(Row("X", "mcm", "text"), "a"), "a text option has no value to set");
        Assert.Equal(2, Builders.LiveValue(Row("X", "mcm", "menu"), "2")!.GetValue<int>(), "a menu by index");
    }

    [Test]
    public static void Live_apply_places_menus_by_script_then_name()
    {
        var registry = new JsonArray(
            new JsonObject { ["mcm_id"] = "m1", ["name"] = "Frostfall", ["script"] = "_Frost_Config" },
            new JsonObject { ["mcm_id"] = "m2", ["name"] = "Twin", ["script"] = "a" },
            new JsonObject { ["mcm_id"] = "m3", ["name"] = "Twin", ["script"] = "b" });
        JsonObject Change(string script, string name, string id = "") =>
            new() { ["mcm_id"] = id, ["script"] = script, ["menu_name"] = name, ["option"] = new JsonObject { ["label"] = "x" } };
        var changes = new JsonArray(Change("_frost_config", ""), Change("gone", "Frostfall"), Change("", "Twin"), Change("nope", "Nope"), Change("", "", "given"));
        var unresolved = Companion.ResolveMenus(changes, registry);
        var ids = changes.Select(c => c!["mcm_id"]!.GetValue<string>()).ToList();
        Assert.Equal("m1|m1|given", string.Join("|", ids), "by script (any case), by name, an id given stays");
        Assert.Equal(2, unresolved.Count, "an ambiguous name and an unknown menu are left out");
        Assert.True(unresolved.Any(u => u.Contains("more than one")) && unresolved.Any(u => u.Contains("no such menu")), string.Join("; ", unresolved));
    }

    [Test]
    public static void Installer_self_test_passes()
    {
        var staging = Directory.CreateTempSubdirectory("concord-install-").FullName;
        try
        {
            var problems = Installer.SelfTest(staging, Path.Combine(staging, "no-build"), null, new RunLog { Quiet = true });
            Assert.Equal(0, problems.Count, string.Join("; ", problems));
        }
        finally { try { Directory.Delete(staging, true); } catch (IOException) { } }
    }

    /// <summary>Review 22 Dec, M4: the delivered copy stays in the encoding of the file it is made from.</summary>
    [Test]
    public static void Config_copies_keep_an_old_code_page_or_are_refused()
    {
        var dir = Directory.CreateTempSubdirectory("concord-enc-").FullName;
        try
        {
            var cfg = Path.Combine(dir, "some.ini");
            byte[] Bytes(string v) => [.. "; Ba"u8, 0xFE, .. System.Text.Encoding.ASCII.GetBytes($"ka\n[General]\nfChance={v}\n")];
            File.WriteAllBytes(cfg, Bytes("25"));
            var v = new Concord.Core.Vfs.VirtualData();
            v.Files["skse/plugins/some.ini"] = [new Concord.Core.Vfs.Provider("Some Mod", true, cfg, null)];
            var opt = new DeliveryOptions { ConfigModName = "Concord - Test", ProfileName = "Concord Test", RecordingName = "Concord Test" };
            var row = Row("x", "config", "number", "skse/plugins/some.ini", "General.fChance");
            var res = Builders.Configs(v, [Item(row, "50", "config")], Path.Combine(dir, "out"), opt);
            Assert.Equal(1, res.Files.Count, "one copy: " + string.Join("; ", res.Failed.Select(x => x.Item2)));
            Assert.Equal(Convert.ToHexString(Bytes("50")), Convert.ToHexString(File.ReadAllBytes(Path.Combine(dir, "out", res.Files[0]))), "only the value changed");
            res = Builders.Configs(v, [Item(row, "ş", "config")], Path.Combine(dir, "out2"), opt);
            Assert.Equal("0 1", $"{res.Files.Count} {res.Failed.Count}", "a letter with no known byte is refused");
            Assert.Contains("old Windows encoding", res.Failed[0].Item2, "says why");
        }
        finally { Directory.Delete(dir, true); }
    }
}
