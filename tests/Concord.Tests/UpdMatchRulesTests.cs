using Concord.Core.Update;

namespace Concord.Tests;

/// <summary>0.2.2, tier 1 ("safe"): never a mod much of the list builds on, one with a row in the redo list, or one a held
/// plan names.</summary>
public static class UpdMatchRulesTests
{
    private static PlanRow Candidate(string folder, int dependents = 0, List<HeldItem>? held = null, List<RedoHit>? redo = null, bool pbr = false)
    {
        var page = new LivePage
        {
            ModId = "266", Name = folder, Version = "1.1", Status = "published",
            Files = [new LiveFile(10, folder, "1.0", "OLD_VERSION", 1_790_000_000), new LiveFile(20, folder, "1.1", "MAIN", 1_791_000_000)],
        };
        var r = UpdatePlan.Analyze(new InstalledMod(folder, "266", "1.0", ["10"], null, 0), page);
        r.Redo.AddRange(redo ?? []);
        UpdatePlan.Tier(r, held ?? [], false, dependents, pbr);
        return r;
    }

    [Test]
    public static void A_mod_many_plugins_depend_on_is_not_safe()
    {
        Assert.Equal("1", Candidate("Small Mod", 1).Tier, "one patch depends on it");
        var big = Candidate("Unofficial Patch", UpdatePlan.ManyDependents);
        Assert.Equal("2", big.Tier, "many do");
        Assert.True(big.Why.Any(w => w.Contains("active plugins of other mods build on it")), "and the plan says so");
    }

    [Test]
    public static void A_mod_that_feeds_PGPatcher_is_not_safe()
    {
        var road = Candidate("Roads - PBR", pbr: true);
        Assert.Equal("3", road.Tier, "a tool has to run again");
        Assert.True(road.Why.Any(w => w.Contains("run PGPatcher again")), "and the plan says which");

        var dir = Directory.CreateTempSubdirectory("concord-updpbr-").FullName;
        try
        {
            string Mod(string name, params string[] files)
            {
                foreach (var f in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, name, f))!);
                    File.WriteAllText(Path.Combine(dir, name, f), "x");
                }
                return Path.Combine(dir, name);
            }
            Assert.True(UpdatePlan.HasPbrFiles(Mod("Rules", "PBRNifPatcher/a.json")), "PBR rules");
            Assert.True(UpdatePlan.HasPbrFiles(Mod("Textures", "Textures/PBR/road.dds")), "PBR textures");
            Assert.False(UpdatePlan.HasPbrFiles(Mod("Hair - PBR", "textures/hair/a.dds", "meshes/hair/a.nif")), "PBR in the name only");
            Assert.True(UpdatePlan.IsPgPatcherOutput(Mod("Any name", "ParallaxGen_Diff.json")), "the output, whatever it is called");
            Assert.False(UpdatePlan.IsPgPatcherOutput(Mod("PGPatcher", "PGPatcher.exe")), "the tool itself");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_row_of_the_redo_list_and_a_held_plan_by_name_keep_a_mod_out_of_tier_1()
    {
        var dir = Directory.CreateTempSubdirectory("concord-updrules-").FullName;
        try
        {
            var redo = Path.Combine(dir, "REDO_AFTER_UPDATE.md");
            File.WriteAllText(redo, "# After an update\n\n## Settings we changed\n\n| Mod | Redo |\n|---|---|\n| Honest Work | set fPay=2 in HonestWork.ini again |\n\n" +
                                    "- see Nexus 777 for the other one: edit its ini\n");
            var names = UpdatePlan.RedoNames(redo);
            Assert.Equal(1, UpdatePlan.RedoFor("Honest Work", "5", names, []).Count, "a table row names the mod");
            Assert.Equal(1, UpdatePlan.RedoFor("Some Folder", "777", names, []).Count, "a line names its Nexus id");
            Assert.Equal(0, UpdatePlan.RedoFor("Other Work", "5", names, []).Count, "nobody named this one");
            Assert.True(Candidate("Honest Work", redo: UpdatePlan.RedoFor("Honest Work", "5", names, [])).Tier != "1", "so it is not safe");

            var plan = Path.Combine(dir, "HELD_PLAN.md");
            File.WriteAllText(plan, "# Held\n\n## 7. Talents 6.0.9, USSEP 4.4.0: **WAIT (after the sweep)**\n- records changed, look first\n");
            var held = UpdatePlan.HeldPlan(plan);
            Assert.Equal("H", Candidate("Talents", held: held).Tier, "held by its name");
            Assert.Equal("H", Candidate("Unofficial Skyrim Special Edition Patch - USSEP", held: held).Tier, "held by its short name");
            Assert.Equal("1", Candidate("Talented Birds", held: held).Tier, "a name that only starts alike is not");
        }
        finally { Directory.Delete(dir, true); }
    }
}
