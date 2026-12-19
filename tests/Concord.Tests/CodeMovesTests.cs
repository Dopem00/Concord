using Concord.Core.Deliver;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Two checks moved from Claude to code after the hotspot review: the import buttons of decisions\adapters.json
/// (rule B17) and the map check's rolls whose chance setting no random trigger cites.</summary>
public static class CodeMovesTests
{
    private const string Menu = """
        Scriptname TestMcm extends SKI_ConfigBase

        int oidImport
        int oidExport

        Event OnPageReset(string page)
            oidExport = AddTextOption("Export Settings", "")
            oidImport = AddTextOption("Import Settings", "")
            AddTextOptionST("ProfileLoadST", "Load Profile", "")
        EndEvent

        Event OnOptionSelect(int option)
            if option == oidExport
                ExportSettings()
            elseif option == oidImport
                ImportSettings()
            endif
        EndEvent

        Function ExportSettings()
            JsonUtil.SetIntValue("../Test/Settings.json", "a", 1)
            JsonUtil.SetIntValue("../Test/Settings.json", "b", 2)
            JsonUtil.SetIntValue("../Test/Settings.json", "c", 3)
            JsonUtil.SetIntValue("Test/Profile", "x", 1)
            JsonUtil.SetIntValue("Test/Profile", "y", 2)
            JsonUtil.SetIntValue("Test/Profile", "z", 3)
            JsonUtil.SetIntValue("Test/Auto", "p", 1)
            JsonUtil.SetIntValue("Test/Auto", "q", 2)
            JsonUtil.SetIntValue("Test/Auto", "r", 3)
        EndFunction

        Function ImportSettings()
            int a = JsonUtil.GetIntValue("../Test/Settings.json", "a", 1)
        EndFunction

        State ProfileLoadST
            Event OnSelectST()
                int x = JsonUtil.GetIntValue("Test/Profile", "x", 1)
            EndEvent
        EndState

        Event OnConfigInit()
            int p = JsonUtil.GetIntValue("Test/Auto", "p", 1)
        EndEvent
        """;

    [Test]
    public static void Code_names_the_button_that_imports_a_menu_file_and_keeps_Claudes_entries()
    {
        var menu = Assert.NotNull(PscMenuParser.Parse(Menu, "TestMcm", s => s), "the menu");
        var cats = new Dictionary<string, ModCatalog>(StringComparer.OrdinalIgnoreCase) { ["Test Mod"] = new() { Mod = "Test Mod", McmMenus = [menu] } };
        var found = DeliveryPlan.FromMenus(cats);
        string? Button(string file) => Assert.NotNull(found.FirstOrDefault(a => a.File.Equals(file, StringComparison.OrdinalIgnoreCase)),
            $"{file} (found: {string.Join("; ", found.Select(a => $"{a.File} = {a.Button}"))}; menu files: " +
            $"{string.Join("; ", (menu.Files ?? []).Select(f => $"{f.Path} r={string.Join(",", f.ReadBy)}"))})").Button;
        Assert.Equal("TestMcm > ? > press \"Import Settings\"", Button("skse/plugins/test/settings.json"), "the option whose handler calls the reading function");
        Assert.Equal("TestMcm > ? > press \"Load Profile\"", Button("skse/plugins/storageutildata/test/profile.json"), "the state option that reads it");
        Assert.False(found.Any(a => a.File.EndsWith("auto.json", StringComparison.OrdinalIgnoreCase)), "a file the mod reads back on its own needs no button");
        Assert.True(found.All(a => a.Completeness == null && a.Mod == "Test Mod"), "completeness stays Claude's");

        using var s = new Sandbox();
        var w = Workspace.Open(s.Ws);
        Json.Write(DeliveryPlan.AdaptersFile(w), new List<Adapter> { new("Test Mod", @"SKSE\Plugins\Test\Settings.json", "by Claude", "complete", null) });
        Assert.Equal(1, DeliveryPlan.StoreFromMenus(w, cats, dryRun: true).Count, "dry run: the profile file would be added");
        Assert.Equal(1, DeliveryPlan.Adapters(w).Count, "dry run writes nothing");
        DeliveryPlan.StoreFromMenus(w, cats, dryRun: false);
        var stored = DeliveryPlan.Adapters(w);
        Assert.Equal(2, stored.Count, "the profile file added");
        Assert.Equal("by Claude", stored[0].Button, "Claude's entry (another spelling of the same path) kept as it is");
        Assert.Equal(0, DeliveryPlan.StoreFromMenus(w, cats, dryRun: false).Count, "a second run adds nothing");
    }

    [Test]
    public static void Map_check_warns_about_a_roll_whose_chance_setting_no_random_trigger_cites()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        var ctx = s.Load(needsRecords: true);
        const string mod = "Config Mod";
        ControlRef Mcm(string option) => new() { Source = "mcm", Menu = "TestMcm", Option = option };
        RollTerm Chance(params string[] settings) => new("<", "property TestMcm.X", [.. settings]);
        var table = new ControlTable
        {
            Mod = mod, Fingerprint = ctx.Inventory.ModsByName[mod].EffectiveFingerprint,
            Settings =
            [
                new("M1", Mcm("Rob Chance"), "slider", null, null, [], []),
                new("M2", Mcm("Gag Chance"), "slider", null, null, [], []),
                new("M3", Mcm("Weight"), "slider", null, null, [], []),
            ],
            Rolls =
            [
                new("Y1", "Rob.Roll", "RandomInt(0, 100)", [Chance("M1")], [], []),
                new("Y2", "Gag.Roll", "RandomInt(0, 100)", [Chance("M2")], [], []),
                new("Y3", "Fixed.Roll", "RandomInt(0, 100)", [new("<", "25", [])], [], []),
                new("Y4", "Other.Roll", "RandomInt(0, 100)", [Chance("MCM Other: Chance")], [], []),
                new("Y5", "Pick.Roll", "RandomInt(0, 100)", [Chance("M3")], [], []),
            ],
        };
        Json.Write(ControlTables.FileFor(ctx, mod), table);
        var map = new FeatureMap
        {
            Mod = mod, Role = "content", Summary = "s",
            Features =
            [
                new Feature { Id = "rob", Kind = "mechanic", Triggers = [new Trigger { Kind = "random", Controls = [Mcm("Rob Chance")] }] },
                new Feature { Id = "gag", Kind = "mechanic", Controls = [new ControlRef { Source = "mcm", Ref = "M2" }],
                    Triggers = [new Trigger { Kind = "event" }] },
            ],
        };
        var warnings = FeatureMaps.UncitedRolls(ctx, map);
        Assert.Equal(2, warnings.Count, string.Join(" | ", warnings));
        Assert.True(warnings.Any(w => w.StartsWith("roll Y2 ") && w.Contains("feature 'gag' lists it as a control")), "M2: the feature that lists it");
        Assert.True(warnings.Any(w => w.StartsWith("roll Y5 ") && w.Contains("the feature the roll decides")), "M3: cited nowhere");
        Assert.True(FeatureMaps.Check(ctx, map, []).Warnings.Any(w => w.StartsWith("roll Y2 ")), "the map check carries it");

        table.Fingerprint = "old";
        Json.Write(ControlTables.FileFor(ctx, mod), table);
        Assert.Equal(0, FeatureMaps.UncitedRolls(ctx, map).Count, "a table of an older version of the mod is not read");
    }
}
