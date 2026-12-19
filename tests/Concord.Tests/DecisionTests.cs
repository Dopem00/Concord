using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Map;

namespace Concord.Tests;

/// <summary>Decisions code makes: proven off values (JobSwitches.Prove / ProveChatter / Format), and the map side - library
/// values stripped (MapLibrary.NoValue), renumbered drafts mapped back (FeatureDrafts.Remap).</summary>
public static class DecisionTests
{
    private static SettingControl Setting(string id, string label) =>
        new(id, new ControlRef { Source = "mcm", Menu = "Menu", Option = label }, "toggle", null, null, [], []);

    private static RollControl Roll(string id, List<RollTerm> chances, List<RollTerm> gates, bool plain = true, string roll = "RandomInt(1, 100)") =>
        new(id, "S.F", roll, chances, gates, ["DoThing"], plain);

    private static ControlTable Table(params RollControl[] rolls) => new()
    {
        Mod = "Test",
        Settings = [Setting("M1", "Enable"), Setting("M2", "Chance"), Setting("M3", "Messages")],
        Rolls = [.. rolls],
    };

    private static ControlRef Ref(string id) => new() { Source = "mcm", Ref = id };

    [Test]
    public static void Gate_rule_proves_off()
    {
        var t = Table(Roll("Y1", [], [new RollTerm(null, "Enabled", ["M1"], "true")]));
        Assert.Equal("0", JobSwitches.Prove(t, Ref("M1"), out _)?.Off, "'true' runs it: off is 0");
        var inverted = Table(Roll("Y1", [], [new RollTerm(null, "Disabled", ["M1"], "== 0")]));
        Assert.Equal("1", JobSwitches.Prove(inverted, Ref("M1"), out _)?.Off, "'== 0' runs it: off is 1 (an inverted toggle)");
        var scaled = Table(Roll("Y1", [], [new RollTerm(null, "Mode", ["M1"], "== 5")]));
        Assert.Null(JobSwitches.Prove(scaled, Ref("M1"), out _), "'== 5' proves no on / off value");
    }

    [Test]
    public static void Chance_proves_zero_only_where_zero_never_hits()
    {
        Assert.Equal("0", JobSwitches.Prove(Table(Roll("Y1", [new RollTerm("<=", "Chance", ["M2"])], [])), Ref("M2"), out _)?.Off, "RandomInt(1, 100) <= 0 never");
        Assert.Null(JobSwitches.Prove(Table(Roll("Y1", [new RollTerm("<=", "Chance", ["M2"])], [], roll: "RandomInt(0, 99)")), Ref("M2"), out _),
            "RandomInt(0, 99) <= 0 still hits 1 in 100");
        Assert.Null(JobSwitches.Prove(Table(Roll("Y1", [new RollTerm("<=", "Chance", ["M2"])], [], plain: false)), Ref("M2"), out _),
            "a roll not tested by a plain if proves nothing");
    }

    [Test]
    public static void All_rolls_must_agree()
    {
        var t = Table(Roll("Y1", [], [new RollTerm(null, "Enabled", ["M1"], "true")]), Roll("Y2", [], [new RollTerm(null, "Enabled", ["M1"], "false")]));
        Assert.Null(JobSwitches.Prove(t, Ref("M1"), out var why), "two rolls that need different values");
        Assert.Contains("different", why, "the reason");
    }

    [Test]
    public static void Chatter_switch_only_when_it_guards_only_chatter()
    {
        var t = Table();
        t.Switches = [new SwitchUse("M3", "true", true, "S.Notify")];
        Assert.Equal("0", JobSwitches.ProveChatter(t, Ref("M3"), out _)?.Off, "guards only chatter, runs when true");
        t.Switches = [new SwitchUse("M3", "true", true, "S.Notify"), new SwitchUse("M3", "true", false, "S.Mechanic")];
        Assert.Null(JobSwitches.ProveChatter(t, Ref("M3"), out _), "also guards a mechanic");
        var withRoll = Table(Roll("Y1", [], [new RollTerm(null, "Messages", ["M3"], "true")]));
        withRoll.Switches = [new SwitchUse("M3", "true", true, "S.Notify")];
        Assert.Null(JobSwitches.ProveChatter(withRoll, Ref("M3"), out _), "also decides a roll");
    }

    private static SettingRow Row(string kind, string source = "mcm", string? live = null) =>
        new("id", "Test", source, "Menu", null, null, null, "Label", null, 0, null, kind, null, null, 0, 100, 1, null,
            source == "config" ? "skse/plugins/test.ini" : null, source == "config" ? "General.bEnable" : null, live, null, null, null, null, null);

    [Test]
    public static void Off_values_take_the_rows_form()
    {
        Assert.Equal("off", JobSwitches.Format(Row("toggle"), "0"), "a toggle");
        Assert.Equal("on", JobSwitches.Format(Row("toggle"), "1"), "an inverted toggle");
        Assert.Equal("0", JobSwitches.Format(Row("slider"), "0"), "a slider at 0");
        Assert.Null(JobSwitches.Format(Row("slider"), "1"), "a slider may store a scaled value: only 0");
        Assert.Equal("False", JobSwitches.Format(Row("", "config", "True"), "0"), "a config literal in its own spelling");
        Assert.Equal("0", JobSwitches.Format(Row("", "config", "1"), "0"), "a config number");
    }

    [Test]
    public static void Library_lines_lose_their_values()
    {
        Assert.Equal("- [C3] fixes.movementSpeed", MapLibrary.NoValue("- [C3] fixes.movementSpeed = True"), "a config line");
        Assert.Equal("draft G1: config x.ini [General]", MapLibrary.NoValue("draft G1: config x.ini [General]"), "a draft group stays");
    }

    [Test]
    public static void Renumbered_draft_is_mapped_back()
    {
        var map = new FeatureMap
        {
            Answer = JsonNode.Parse("""{"features":[{"id":"a","from":["G1","G2"]},{"id":"b","from":["G3"]}]}""")!.AsObject(),
            DraftGroups = ["G1|settings|Options", "G2|rolls|rolls in S", "G3|events|mod events heard"],
        };
        var now = new FeatureDraft { Groups = [new DraftGroup("G1", "settings", "Options", [], [], [], []), new DraftGroup("G2", "events", "mod events heard", [], [], [], [])] };
        var remapped = Assert.NotNull(FeatureDrafts.Remap(map, now), "a lost roll group is mapped back");
        Assert.Equal("[\"G1\"]", remapped["features"]![0]!["from"]!.ToJsonString(), "feature a keeps its settings group");
        Assert.Equal("[\"G2\"]", remapped["features"]![1]!["from"]!.ToJsonString(), "feature b follows its group's new id");
        var withNew = new FeatureDraft { Groups = [.. now.Groups, new DraftGroup("G3", "settings", "New page", [], [], [], [])] };
        Assert.Null(FeatureDrafts.Remap(map, withNew), "a new group: the model names it again");
    }
}
