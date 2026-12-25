using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The first hour of a new user (24 Dec): a missing master that is on the PC but switched off is not one to install.</summary>
public static class FirstUseTests
{
    [Test]
    public static void MissingMaster_SaysWhenAModHasItButIsOff()
    {
        using var box = new Sandbox();
        void Plugin(string mod, string name, params string[] masters)
        {
            var b = new EspBuilder();
            foreach (var m in masters) b.Master(m);
            Directory.CreateDirectory(Path.Combine(box.Root, "mods", mod));
            b.Save(Path.Combine(box.Root, "mods", mod), name);
        }
        Plugin("Dark Doors", "DarkDoors.esp", "BetterDoors.esp");
        Plugin("Better Doors", "BetterDoors.esp");
        Plugin("Lamp Patch", "LampPatch.esp", "Lamps.esp");
        Plugin("Lamps", "Lamps.esp");
        Plugin("Lost Doors", "LostDoors.esp", "Gone.esm");
        box.Write("profiles/Test/modlist.txt", "+Lost Doors\n+Lamps\n+Lamp Patch\n-Better Doors\n+Dark Doors\n");
        box.Write("profiles/Test/plugins.txt", "*DarkDoors.esp\n*LampPatch.esp\nLamps.esp\n*LostDoors.esp\n");
        var profile = new Profile(new Instance(box.Root), "Test");
        var log = new RunLog { Quiet = true };
        var missing = DependencyGraph.Build(profile, VirtualData.Build(profile, log), log).Health.MissingMasters.Where(x => x.Contains(" needs ")).ToList();
        Assert.Equal(3, missing.Count, "three plugins, three masters: " + string.Join(" | ", missing));
        Assert.True(missing.Contains("DarkDoors.esp needs BetterDoors.esp (not active: the mod \"Better Doors\" has it, but that mod is switched off)"), "the mod is off: " + string.Join(" | ", missing));
        Assert.True(missing.Contains("LampPatch.esp needs Lamps.esp (not active: the mod \"Lamps\" has it, but the plugin is switched off)"), "the plugin is off: " + string.Join(" | ", missing));
        Assert.True(missing.Contains("LostDoors.esp needs Gone.esm (not active)"), "nobody has it: " + string.Join(" | ", missing));
    }

    [Test]
    public static void MissingMaster_SaysWhenTheGameFolderOrOverwriteHasIt()
    {
        using var box = new Sandbox();
        foreach (var (dir, name, masters) in new (string, string, string[])[] { ("game/Data", "Big.esm", []), ("overwrite", "Made.esp", []), ("mods/Doors", "Doors.esp", ["Big.esm", "Made.esp"]) })
        {
            var b = new EspBuilder();
            foreach (var m in masters) b.Master(m);
            Directory.CreateDirectory(Path.Combine(box.Root, dir));
            b.Save(Path.Combine(box.Root, dir), name);
        }
        box.Write("profiles/Test/modlist.txt", "+Doors\n");
        box.Write("profiles/Test/plugins.txt", "Big.esm\nMade.esp\n*Doors.esp\n");
        var profile = new Profile(new Instance(box.Root), "Test");
        var log = new RunLog { Quiet = true };
        var missing = string.Join(" | ", DependencyGraph.Build(profile, VirtualData.Build(profile, log), log).Health.MissingMasters.Where(x => x.Contains(" needs ")));
        Assert.Contains("Doors.esp needs Big.esm (not active: your game folder has it, but the plugin is switched off)", missing, "the game folder");
        Assert.Contains("Doors.esp needs Made.esp (not active: MO2's Overwrite has it, but the plugin is switched off)", missing, "Overwrite");
        Json.Write(box.State("health.json"), new JsonObject { ["missing_masters"] = new JsonArray([.. missing.Split(" | ").Select(x => JsonValue.Create(x))]) });
        var act = HealthFixes.Build(Workspace.Open(box.Ws), DateTime.Now).Actions.Single(a => a.Id == "fixit-masters");
        Assert.True(act.Steps.Any(s => s.Contains("turn Big.esm on")) && act.Steps.Any(s => s.Contains("turn Made.esp on")), "a step for each master: " + string.Join(" | ", act.Steps));
        Assert.True(!act.Steps.Any(s => s.Contains("install")), "nothing to install: " + string.Join(" | ", act.Steps));
        Assert.Equal(1, act.Runs.Count, "one plugin to turn off");
        Assert.Contains("1 plugin needs", act.Title, "one plugin");
    }

    /// <summary>The plugin check's own finding only knows the master's name; whether it is here comes from the last check of the masters.</summary>
    [Test]
    public static void FixPlan_TheBrokenLinkPlanTurnsOnWhatIsThereToo()
    {
        using var box = new Sandbox();
        string[] lines = ["Doors.esp needs Big.esm (not active: the mod \"Big\" has it, but that mod is switched off)", "Doors.esp needs Gone.esm (not active)"];
        Json.Write(box.State("health.json"), new JsonObject { ["missing_masters"] = new JsonArray([.. lines.Select(x => JsonValue.Create(x))]) });
        HcFinding Miss(string plugin, string master) => new("errors", "missing_master", plugin, null, null, null, master, null, null, null);
        var link = new HcFinding("errors", "dangling", "Doors.esp", "000801:Doors.esp", null, "WEAP", "000999:Big.esm", null, null, null);
        var ws = Workspace.Open(box.Ws);
        var plan = LinkFix.Plan([Miss("Doors.esp", "Big.esm"), Miss("Doors.esp", "Gone.esm"), Miss("Lamps.esp", "Lost.esm"), link], null, null, new Dictionary<string, string>(), 9,
            _ => null, null, _ => null, DateTime.Now, known: MissingMaster.Last(ws.StateDir));
        const string both = "turn on the mod \"Big\" and install Gone.esm";
        Assert.Equal(both, plan.MissingMasters.Single(m => m.Plugin == "Doors.esp").Get, "one is here, one is not");
        Assert.Equal("install Lost.esm", plan.MissingMasters.Single(m => m.Plugin == "Lamps.esp").Get, "not here");
        Assert.Contains(both, plan.Records.Single().Skip, "the link that waits says it");
        Assert.Contains(both[1..], LinkFix.Render(plan, null), "the preview says it");
        Json.Write(LinkFix.PlanFile(ws), plan);
        var fix = FixIt.Build(null, null, _ => (null, null), DateTime.Now, null, plan);
        Assert.True(fix.Items.Any(i => i.Do.StartsWith("Turn on the mod \"Big\" and install Gone.esm (needed by Doors.esp)", StringComparison.Ordinal)), "Fix it says it: " + string.Join(" | ", fix.Items.Select(i => i.Do)));
        var steps = HealthFixes.Build(ws, DateTime.Now).Actions.Single(a => a.Id == "fixit-masters").Steps;
        Assert.Equal(3, steps.Count, "each master once: " + string.Join(" | ", steps));
        Assert.True(steps.Any(s => s.Contains("Big.esm") && s.Contains("turn that mod on") && !s.Contains("install")), "turned on: " + string.Join(" | ", steps));
    }

    [Test]
    public static void FixPlan_TurnsOnWhatIsThere()
    {
        using var box = new Sandbox();
        Json.Write(box.State("health.json"), new JsonObject { ["missing_masters"] = new JsonArray(
            "DarkDoors.esp needs BetterDoors.esp (not active: the mod \"Better Doors\" has it, but that mod is switched off)", "LostDoors.esp needs Gone.esm (not active)") });
        var act = HealthFixes.Build(Workspace.Open(box.Ws), DateTime.Now).Actions.Single(a => a.Id == "fixit-masters");
        Assert.Contains("turn that mod on", act.Steps[0], "the first step");
        Assert.True(!act.Steps[0].Contains("install the master"), "nothing to install: " + act.Steps[0]);
        Assert.Contains("--plugin \"DarkDoors.esp\" --off", act.Steps[0], "the plugin's name is read from the longer line");
        Assert.Contains("install the master", act.Steps[1], "the one that is not there");
        Assert.True(!act.Title.Contains("does not have"), "the title is true for both: " + act.Title);
    }

    /// <summary>The Saves button runs saves and then cosave: a list with no save yet, or one played without SKSE, is not a failed check.</summary>
    [Test]
    public static void CoSave_SaysByKeyThatThereIsNone()
    {
        using var s = new Sandbox();
        var saves = Path.Combine(s.Root, "profiles", "Test", "saves");
        Directory.CreateDirectory(saves);
        File.WriteAllText(Path.Combine(s.Root, "profiles", "Test", "settings.ini"), "[General]\nLocalSaves=true\n");
        string? Key(params string[] args)
        {
            var (code, text) = s.Run([.. args, "--progress", "jsonl"]);
            Assert.Equal(1, code, "exit 1 as before: " + text);
            return JsonNode.Parse(text.Split('\n').Single(l => l.Contains("\"event\":\"end\"")))!["error"]?.GetValue<string>();
        }
        Assert.Equal("no-saves", Key("cosave"), "no save at all");
        File.WriteAllText(Path.Combine(saves, "Save1.ess"), "x");
        Assert.Equal("no-cosave", Key("cosave"), "a save made without SKSE");
        Assert.Null(Key("cosave", "NoSuchSave"), "a named one that is not there is a failure");
    }
}
