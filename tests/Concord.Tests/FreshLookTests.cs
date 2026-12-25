using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Deliver;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>A command that changes something looks at the files again first: each test changes a file between the check
/// (or the build, or the first step) and the write, and asks for the state of now.</summary>
public static class FreshLookTests
{
    private const string Live = "mods/Config Mod/SKSE/Plugins/ConfigMod.ini";

    private static string Staged(Sandbox s) =>
        Directory.GetFiles(Path.Combine(s.Ws, "staging", "settings-set"), "configmod.ini", SearchOption.AllDirectories).Single();

    private static (int Code, string Text) Set(Sandbox s, string key, string value, params string[] more) =>
        s.Run(["settings", "set", key, value, "--source", "config", .. more]);

    // ---------------------------------------------------------------- settings set

    [Test]
    public static void Settings_set_takes_the_file_as_it_is_now_not_the_first_copy()
    {
        using var s = new Sandbox();
        var (code, text) = Set(s, "General.fChance", "75.0");
        Assert.Equal(0, code, text);
        s.Write(Live, "[General]\n; turns the feature on\nbEnabled=1\nfChance=25.0\nfNew=3.5\n");
        (code, text) = Set(s, "General.bEnabled", "0");
        Assert.Equal(0, code, text);
        var now = File.ReadAllText(Staged(s));
        Assert.Contains("fNew=3.5", now, "the line that came with the change of the live file: " + now);
        Assert.Contains("fChance=75.0", now, "the first staged setting stays");
        Assert.Contains("bEnabled=0", now, "the second one");
    }

    [Test]
    public static void Settings_set_leaves_a_value_somebody_changed_in_the_file_since()
    {
        using var s = new Sandbox();
        Set(s, "General.fChance", "75.0");
        s.Write(Live, "[General]\n; turns the feature on\nbEnabled=1\nfChance=40.0\n");
        var (code, text) = Set(s, "General.bEnabled", "0");
        Assert.Equal(0, code, text);
        Assert.Contains("fChance=40.0", File.ReadAllText(Staged(s)), "the newer value of the player's own file");
        Assert.Contains("fChance was changed in the file to 40.0", text, "says so");
    }

    [Test]
    public static void Settings_set_never_throws_away_a_staged_copy_edited_by_hand()
    {
        using var s = new Sandbox();
        Set(s, "General.fChance", "75.0");
        File.AppendAllText(Staged(s), "; my note\n");
        var (code, text) = Set(s, "General.bEnabled", "0");   // the live file is the same: build on the edit
        Assert.Equal(0, code, text);
        Assert.Contains("; my note", File.ReadAllText(Staged(s)), "the edit stays");
        File.AppendAllText(Staged(s), "; my second note\n");
        var mine = File.ReadAllText(Staged(s));
        s.Write(Live, "[General]\nbEnabled=1\nfChance=25.0\nfNew=3.5\n");
        (code, text) = Set(s, "General.fChance", "80.0");
        Assert.Equal(1, code, text);
        Assert.Equal(mine, File.ReadAllText(Staged(s)), "nothing written");
        Assert.Contains("--into", text, "says what to do");
    }

    [Test]
    public static void Settings_set_remembers_an_edit_by_hand_after_the_next_value()
    {
        using var s = new Sandbox();
        Set(s, "General.fChance", "75.0");
        File.AppendAllText(Staged(s), "; my note\n");
        Set(s, "General.bEnabled", "0");
        var mine = File.ReadAllText(Staged(s));
        s.Write(Live, "[General]\nbEnabled=1\nfChance=25.0\nfNew=3.5\n");
        var (code, text) = Set(s, "General.fChance", "80.0");
        Assert.Equal(1, code, text);
        Assert.Equal(mine, File.ReadAllText(Staged(s)), "the note is still there, nothing written");
    }

    [Test]
    public static void Settings_set_keeps_a_second_value_set_after_the_first_was_installed()
    {
        using var s = new Sandbox();
        Set(s, "General.fChance", "75.0");
        var installed = File.ReadAllText(Staged(s));
        s.Write(Live, installed);
        Set(s, "General.fChance", "80.0");
        s.Write(Live, installed + "fNew=3.5\n");   // another key changes; fChance is still the installed 75.0
        var (code, text) = Set(s, "General.bEnabled", "0");
        Assert.Equal(0, code, text);
        var now = File.ReadAllText(Staged(s));
        Assert.True(now.Contains("fChance=80.0") && now.Contains("fNew=3.5"), "the newest wish on the newest file: " + now);
        Assert.False(text.Contains("was changed in the file"), "nobody changed it: " + text);
        Assert.Contains("General.fChance = 80.0", text, "names the value that comes along");
    }

    [Test]
    public static void Settings_set_goes_on_when_its_own_patch_was_installed()
    {
        using var s = new Sandbox();
        Set(s, "General.fChance", "75.0");
        s.Write(Live, File.ReadAllText(Staged(s)));
        var (code, text) = Set(s, "General.bEnabled", "0");
        Assert.Equal(0, code, text);
        var now = File.ReadAllText(Staged(s));
        Assert.True(now.Contains("fChance=75.0") && now.Contains("bEnabled=0"), "both values: " + now);
    }

    [Test]
    public static void Settings_set_does_not_guess_about_a_copy_an_older_Concord_staged()
    {
        using var s = new Sandbox();
        Set(s, "General.fChance", "75.0");
        File.Delete(s.State("settings-set.json"));
        var (code, text) = Set(s, "General.bEnabled", "0");
        Assert.Equal(1, code, text);
        Assert.Contains("does not know which of the two is newer", text, "says why");
    }

    // ---------------------------------------------------------------- deliver install

    private static Sandbox Built(string value = "50.0")
    {
        var s = new Sandbox();
        s.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        s.Write("profiles/Test/Skyrim.ini", "[Display]\nfTestIni=1.5\n");
        var (code, text) = s.Run("sheet");
        Assert.Equal(0, code, text);
        var ws = Workspace.Open(s.Ws);
        var row = Json.Read<SheetFile>(s.State("sheets/Config Mod.json"))!.Settings.Single(r => r.Key == "General.fChance");
        Directory.CreateDirectory(Path.GetDirectoryName(SettingDecisions.FileFor(ws, "Config Mod"))!);
        Json.Write(SettingDecisions.FileFor(ws, "Config Mod"), new SettingDecisionFile
        {
            Mod = "Config Mod", Settings = [new SettingDecision { Id = row.Id, Value = value, Reason = "test", Source = "user", Strength = "required" }],
        });
        (code, text) = s.Run("deliver", "build");
        Assert.Equal(0, code, text);
        return s;
    }

    private static (int Code, string Text) Install(Sandbox s, params string[] more)
    {
        var keep = Installer.Running;
        try
        {
            Installer.Running = () => [];
            return s.Run(["deliver", "install", "--to", "Concord New", .. more]);
        }
        finally { Installer.Running = keep; }
    }

    private static string Delivered(Sandbox s) => Path.Combine(s.Root, "mods", "Concord - Test", "SKSE", "Plugins", "ConfigMod.ini");

    [Test]
    public static void Deliver_installs_what_was_built_when_nothing_changed()
    {
        using var s = Built();
        var (code, text) = Install(s);
        Assert.Equal(0, code, text);
        Assert.Contains("fChance=50.0", File.ReadAllText(Delivered(s)), "the decided value");
    }

    [Test]
    public static void Deliver_does_not_install_a_copy_of_a_file_that_changed_since_the_build()
    {
        using var s = Built();
        s.Write(Live, "[General]\n; turns the feature on\nbEnabled=0\nfChance=25.0\nfNew=3.5\n");
        var (code, text) = Install(s);
        Assert.False(File.Exists(Delivered(s)) && !File.ReadAllText(Delivered(s)).Contains("fNew=3.5"), "an old copy would win over the changed file: " + text);
        Assert.Equal(1, code, text);
        Assert.Contains("ConfigMod.ini", text, "names the file");
        Assert.Contains("concord deliver build", text, "and what to do");
        Assert.False(Directory.Exists(Path.Combine(s.Root, "profiles", "Concord New")), "nothing is written, no profile either");
    }

    [Test]
    public static void Deliver_wants_a_new_build_after_a_new_decision_and_for_an_older_build()
    {
        using var s = Built();
        var file = SettingDecisions.FileFor(Workspace.Open(s.Ws), "Config Mod");
        var decided = File.ReadAllText(file);
        File.WriteAllText(file, decided.Replace("50.0", "60.0"));
        var (code, text) = Install(s);
        Assert.Equal(1, code, text);
        Assert.Contains("your setting decisions: changed", text, "names it");
        File.WriteAllText(file, decided);
        File.Delete(Path.Combine(s.Ws, "staging", "delivery", "built-from.json"));
        (code, text) = Install(s);
        Assert.Equal(1, code, text);
        Assert.Contains("concord deliver build", text, "a build of an older Concord has no list of its files");
        Assert.False(Directory.Exists(Path.Combine(s.Root, "profiles", "Concord New")), "nothing written");
        (code, text) = s.Run("deliver", "build");
        Assert.Equal(0, code, text);
        (code, text) = Install(s);
        Assert.Equal(0, code, "built again it installs: " + text);
    }

    [Test]
    public static void Deliver_wants_a_new_build_after_new_sheets_but_not_after_the_same_ones()
    {
        using var s = Built();
        var file = s.State("sheets/Config Mod.json");
        var sheet = Json.Read<SheetFile>(file)!;
        Json.Write(file, sheet with { Built = "2030-01-01T00:00:00" });
        var (code, text) = Install(s);
        Assert.Equal(0, code, text);
        Json.Write(file, sheet with { Settings = [.. sheet.Settings.Skip(1)] });
        (code, text) = Install(s);
        Assert.Equal(1, code, text);
        Assert.Contains("the setting sheets: changed", text, "says what");
    }

    [Test]
    public static void Deliver_sees_another_mod_win_the_file_since_the_build()
    {
        using var s = Built();
        s.Write("mods/Newer Mod/SKSE/Plugins/ConfigMod.ini", "[General]\nbEnabled=0\nfChance=30.0\n");
        s.Write("profiles/Test/modlist.txt", "+Newer Mod\n+Config Mod\n+Dll Mod\n");
        var (code, text) = Install(s);
        Assert.Equal(1, code, text);
        Assert.Contains("now from 'Newer Mod'", text, "names the mod");
    }

    // ---------------------------------------------------------------- bridge install, chronicle install

    /// <summary>A package with its stage and the list of files it was built from (made as the build makes it).</summary>
    private static (Concord.Core.Mo2.Profile Profile, string Staging, string Backups) Package(Sandbox s, ModPackage p)
    {
        s.Write("mods/Dll Mod/Scripts/HerScript.pex", "first");
        s.Write("profiles/Test/" + Installer.Marker, "{}");
        var ws = Workspace.Open(s.Ws);
        var profile = ws.OpenProfile(new Concord.Core.Mo2.Instance(s.Root));
        Directory.CreateDirectory(Path.Combine(ws.StagingDir, p.StageName, "Scripts"));
        File.WriteAllText(Path.Combine(ws.StagingDir, p.RecordsName), "[]");
        var look = new FreshLook();
        look.Scripts(Concord.Core.Vfs.VirtualData.Build(profile, new RunLog { Quiet = true }), ["HerScript.psc"], p.HouseCarlFolder);
        look.Save(p.BasisFile(ws.StagingDir));
        return (profile, ws.StagingDir, ws.BackupsDir);
    }

    [Test]
    public static void A_package_is_not_installed_when_a_script_it_was_compiled_against_changed()
    {
        foreach (var p in new[] { Concord.Core.Bridges.BridgePackage.Package, Concord.Core.Chronicle.ChroniclePackage.Package })
        {
            using var s = new Sandbox();
            var (profile, staging, backups) = Package(s, p);
            s.Write("mods/Dll Mod/Scripts/HerScript.pex", "second");
            var before = File.ReadAllText(Path.Combine(profile.Path, "modlist.txt"));
            var why = "";
            try { ModPackageInstaller.Install(p, staging, backups, profile, "x", new RunLog { Quiet = true }); }
            catch (InvalidOperationException e) { why = e.Message; }
            Assert.Contains("scripts/HerScript.pex: changed", why, p.StageName);
            Assert.Contains(p.BuildCommand, why, "what to do");
            Assert.False(Directory.Exists(backups) && Directory.GetDirectories(backups).Length > 0, "stopped before anything was touched");
            Assert.Equal(before, File.ReadAllText(Path.Combine(profile.Path, "modlist.txt")), "the list");
        }
    }

    [Test]
    public static void A_package_is_compared_without_the_mods_the_user_ignores()
    {
        foreach (var p in new[] { Concord.Core.Bridges.BridgePackage.Package, Concord.Core.Chronicle.ChroniclePackage.Package })
        {
            using var s = new Sandbox();
            s.Write("mods/Ignored Mod/Scripts/HerScript.pex", "ignored");
            s.Write("profiles/Test/modlist.txt", "+Ignored Mod\n+Config Mod\n+Dll Mod\n");
            Workspace.Open(s.Ws).SetIgnoredMods(["Ignored Mod"]);
            var (played, staging, _) = Package(s, p);
            var ws = Workspace.Open(s.Ws);
            var target = played.Instance.Profile(played.Name);   // as InstallTarget opens it
            string? Look(Concord.Core.Mo2.Profile at)
            {
                try { FreshLook.Demand(p.BasisFile(staging), () => Concord.Core.Vfs.VirtualData.Build(at, new RunLog { Quiet = true }), p.BuildCommand); return null; }
                catch (InvalidOperationException e) { return e.Message; }
            }
            Assert.NotNull(Look(target), "read plainly, the ignored mod wins the file");
            Assert.Null(Look(ws.SeenAsBuilt(target)), p.StageName + ": nothing changed");
            s.Write("mods/Dll Mod/Scripts/HerScript.pex", "second");
            Assert.NotNull(Look(ws.SeenAsBuilt(target)), "a real change is still seen");
        }
    }

    [Test]
    public static void A_build_looks_at_the_chosen_bridges_and_entries()
    {
        using var s = new Sandbox();
        var ws = Workspace.Open(s.Ws);
        var v = Concord.Core.Vfs.VirtualData.Build(ws.OpenProfile(new Concord.Core.Mo2.Instance(s.Root)), new RunLog { Quiet = true });
        foreach (var (look, chosen) in new[]
                 {
                     (Concord.Core.Bridges.BridgePackage.LookAt(ws, v), Concord.Core.Bridges.BridgeSpecs.ChosenFile(ws)),
                     (Concord.Core.Chronicle.ChroniclePackage.LookAt(ws, v), Concord.Core.Chronicle.ChronicleSpecs.ChosenFile(ws)),
                 })
        {
            Assert.Equal(0, look.Changed(() => v).Count, "nothing changed yet");
            Directory.CreateDirectory(Path.GetDirectoryName(chosen)!);
            File.WriteAllText(chosen, "another-one\n");
            Assert.Contains("you chose: there is one now", string.Join("; ", look.Changed(() => v)), "a new choice");
        }
    }

    // ---------------------------------------------------------------- update renames --apply

    /// <summary>A sandbox whose Config Mod has a decision and was renamed to Config Mod 2 since the accepted run.</summary>
    private static (Sandbox S, string Decided) Renamed()
    {
        var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Config Mod/SKSE/Plugins/ConfigMod.ini"] = "[General]\nbEnabled=1\n", ["mods/Config Mod/meta.ini"] = "[General]\nmodid=11\n",
        });
        s.Write("profiles/Test/modlist.txt", "+Config Mod\n+Dll Mod\n");
        s.Run("inventory");
        var ws = Workspace.Open(s.Ws);
        var inv = Json.Read<InventorySnapshot>(s.State("inventory.json"))!;
        Baselines.Save(ws, new Baseline { Taken = inv.Taken, Profile = "Test", Mods = new(inv.ModsByName, StringComparer.OrdinalIgnoreCase) }, []);
        var decided = SettingDecisions.FileFor(ws, "Config Mod");
        Directory.CreateDirectory(Path.GetDirectoryName(decided)!);
        Json.Write(decided, new SettingDecisionFile { Mod = "Config Mod" });
        Directory.Move(Path.Combine(s.Root, "mods", "Config Mod"), Path.Combine(s.Root, "mods", "Config Mod 2"));
        s.Write("profiles/Test/modlist.txt", "+Config Mod 2\n+Dll Mod\n");
        s.Run("inventory");
        return (s, decided);
    }

    [Test]
    public static void Renames_are_carried_even_when_the_renamed_mod_was_edited()
    {
        var (s, decided) = Renamed();
        using (s)
        {
            s.Write("mods/Config Mod 2/SKSE/Plugins/ConfigMod.ini", "[General]\nbEnabled=0\n");
            var (code, text) = s.Run("update", "renames", "--apply");
            Assert.Equal(0, code, text);
            Assert.False(File.Exists(decided), "the decision moved");
            Assert.True(File.Exists(SettingDecisions.FileFor(Workspace.Open(s.Ws), "Config Mod 2")), "to the new name");
        }
    }

    [Test]
    public static void Renames_are_not_carried_to_another_mod_or_to_one_that_is_off()
    {
        var (s, decided) = Renamed();
        using (s)
        {
            s.Write("profiles/Test/modlist.txt", "-Config Mod 2\n+Dll Mod\n");
            var (code, text) = s.Run("update", "renames", "--apply");
            Assert.Equal(1, code, text);
            Assert.Contains("Config Mod 2: is off or gone", text, "off");
            s.Write("profiles/Test/modlist.txt", "+Config Mod 2\n+Dll Mod\n");
            s.Write("mods/Config Mod 2/meta.ini", "[General]\nmodid=99\n");
            (code, text) = s.Run("update", "renames", "--apply");
            Assert.Equal(1, code, text);
            Assert.Contains("another mod has this name now", text, "another Nexus page");
            Assert.True(File.Exists(decided), "the decision stays");
        }
    }


    [Test]
    public static void Renames_are_not_carried_to_a_folder_that_is_gone_again()
    {
        using var s = new Sandbox();
        var ws = Workspace.Open(s.Ws);
        var inv = Json.Read<InventorySnapshot>(s.State("inventory.json"))!;
        Baselines.Save(ws, new Baseline { Taken = inv.Taken, Profile = "Test", Mods = new(inv.ModsByName, StringComparer.OrdinalIgnoreCase) }, []);
        var decided = SettingDecisions.FileFor(ws, "Config Mod");
        Directory.CreateDirectory(Path.GetDirectoryName(decided)!);
        Json.Write(decided, new SettingDecisionFile { Mod = "Config Mod" });
        void Rename(string from, string to)
        {
            Directory.Move(Path.Combine(s.Root, "mods", from), Path.Combine(s.Root, "mods", to));
            s.Write("profiles/Test/modlist.txt", $"+{to}\n+Dll Mod\n");
        }
        Rename("Config Mod", "Config Mod 2");
        var (code, text) = s.Run("inventory");
        Assert.Equal(0, code, text);
        (code, text) = s.Run("update", "renames");
        Assert.Contains("Config Mod -> Config Mod 2", text, "the rename is found");
        Rename("Config Mod 2", "Config Mod");
        (code, text) = s.Run("update", "renames", "--apply");
        Assert.True(File.Exists(decided), "the decisions of a mod that has its old name again stay with it: " + text);
        Assert.Equal(1, code, text);
        Assert.Contains("concord inventory", text, "says what to do");
    }

    // ---------------------------------------------------------------- fixit links --apply

    private static JsonObject Record(string id, params (string Path, string Value)[] fields) => new()
    {
        ["formid"] = id, ["type"] = "Npc", ["editorid"] = "E" + id[..6], ["winner"] = id[7..],
        ["fields"] = new JsonArray(fields.Select(f => (JsonNode)new JsonObject { ["path"] = f.Path, ["value"] = f.Value }).ToArray()),
    };

    /// <summary>What houseCARL answered on 25 Dec 2026 for a record of a plugin that is not there (one row per id, with this error).</summary>
    private static string NotThere(string id) => $"FormID {id} is not present in the load order (3777 plugins): its plugin '{id[7..]}' is not in the order (names match the plugin FILENAME incl. .esp/.esm, case-insensitively).";

    [Test]
    public static void Fixit_links_keeps_a_link_whose_target_is_back()
    {
        using var s = new Sandbox();
        Json.Write(s.State("hccheck.json"), new HcCheckReport("2026-12-21T09:00:00", "h", false, 1, 1, 1,
            [new HcPluginRow("A.esp", "Config Mod", new() { ["dangling"] = 1 }, 0, 0, [], [])], [], []));
        var hc = Path.Combine(s.Ws, "cache", "housecarl");
        Directory.CreateDirectory(hc);
        File.WriteAllLines(Path.Combine(hc, "hc_check_errors.jsonl"), ["{\"housecarl_artifact\":1}", new JsonObject
        {
            ["family"] = "errors", ["class"] = "dangling", ["plugin"] = "A.esp", ["formid"] = "000801:A.esp", ["record_type"] = "Npc", ["target"] = "000883:Back.esm",
        }.ToJsonString()]);
        var world = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase)
        {
            ["000801:A.esp"] = Record("000801:A.esp", ("DefaultOutfit", "000883:Back.esm")),
        };
        var patch = Path.Combine(s.Root, "mods", "houseCARL - Concord Link Fix");
        var (keepTools, keepRun) = (Concord.Cli.Program.LinkFixTools, Concord.Cli.Program.RunningNow);
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Concord.Cli.Program.LinkFixTools = () => new Concord.Cli.Program.LinkFixHouseCarl(
                ids => new JsonObject
                {
                    ["records"] = new JsonArray(ids.Select(id => world.TryGetValue(id, out var r) ? r.DeepClone()
                        : new JsonObject { ["formid"] = id, ["error"] = NotThere(id) }).ToArray()),
                },
                (_, _) => null,
                (_, _) =>
                {
                    Directory.CreateDirectory(patch);
                    File.WriteAllText(Path.Combine(patch, "Concord Link Fix.esp"), "TES4 stand-in");
                    return "{}";
                }, _ => "houseCARL's check of the patch: 0 broken link(s) in it", null);
            var (code, text) = s.Run("fixit", "links");
            Assert.Equal(0, code, text);
            Assert.Contains("DefaultOutfit", text, "the preview takes the broken link out");
            world["000883:Back.esm"] = Record("000883:Back.esm");   // the player turned the missing plugin on
            (code, text) = s.Run("fixit", "links", "--apply");
            Assert.False(Directory.Exists(patch), "no patch may take out a link that works now: " + text);
            Assert.Contains("work now", text, "says why");
            Assert.Equal(1, code, text);
        }
        finally { (Concord.Cli.Program.LinkFixTools, Concord.Cli.Program.RunningNow) = (keepTools, keepRun); }
    }

    [Test]
    public static void Links_that_work_now_leave_the_plan_and_unseen_ones_are_not_touched()
    {
        HcFinding Link(string id, string target) => new("errors", "dangling", "A.esp", id, null, "Npc", target, null, null, null);
        var world = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase)
        {
            ["000801:A.esp"] = Record("000801:A.esp", ("DefaultOutfit", "000883:Back.esm"), ("SleepingOutfit", "000884:Gone.esm")),
            ["000802:A.esp"] = Record("000802:A.esp", ("DefaultOutfit", "000883:Back.esm")),
            ["000883:Back.esm"] = Record("000883:Back.esm"),
        };
        JsonNode? Read(IReadOnlyList<string> ids) => new JsonObject
        {
            ["records"] = new JsonArray(ids.Select(id => world.TryGetValue(id, out var r) ? r.DeepClone() : new JsonObject { ["formid"] = id, ["error"] = NotThere(id) }).ToArray()),
        };
        List<HcFinding> found = [Link("000801:A.esp", "000883:Back.esm"), Link("000801:A.esp", "000884:Gone.esm"), Link("000802:A.esp", "000883:Back.esm")];
        LinkFixPlan Plan(Func<IReadOnlyList<string>, JsonNode?>? look) =>
            LinkFix.Plan(found, null, null, new Dictionary<string, string>(), 100, Read, null, _ => null, DateTime.Now, look: look);

        var plan = Plan(Read);
        var one = plan.Records.Single(r => r.FormId.StartsWith("000801"));
        Assert.True(one.Skip == null && one.Ops.Count == 1 && one.Ops[0].FieldPath == "SleepingOutfit", "only the link that is still broken: " + one.Skip);
        Assert.Contains("work now", plan.Records.Single(r => r.FormId.StartsWith("000802")).Skip ?? "", "the other record");
        Assert.Contains("2 link(s) work now", string.Join("; ", plan.Notes), "the note");

        foreach (var broken in new Func<IReadOnlyList<string>, JsonNode?>[] { _ => null, _ => throw new TimeoutException("no answer in time"), _ => new JsonObject() })
        {
            plan = Plan(broken);
            Assert.True(plan.Records.Count == 2 && plan.Records.All(r => r.Skip?.Contains("could not look") == true), "not looked at = not touched");
        }
    }
}
