using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Lane review022: the finds of the review of 0.2.2, one test each.</summary>
public static class Review022FixTests
{
    private static string Mo2(string root, string name)
    {
        var mo2 = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(mo2, "profiles", "Test"));
        Directory.CreateDirectory(Path.Combine(mo2, "mods", "Armor"));
        var game = Directory.CreateDirectory(Path.Combine(root, "game", "Data")).Parent!.FullName;
        File.WriteAllText(Path.Combine(mo2, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllText(Path.Combine(mo2, "profiles", "Test", "modlist.txt"), "+Armor\r\n");
        File.WriteAllText(Path.Combine(mo2, "profiles", "Test", "plugins.txt"), "");
        return mo2;
    }

    private static void CopyAll(string from, string to)
    {
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var t = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            File.Copy(f, t);
        }
    }

    private static void InTemp(Action<string> run)
    {
        var root = Directory.CreateTempSubdirectory("concord-review-").FullName;
        try { run(root); }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Test]
    public static void A_copied_mo2_folder_works_on_itself() => InTemp(root =>
    {
        var a = Mo2(root, "A");
        var first = Workspace.Init(new Instance(a), "Test");
        var b = Path.Combine(root, "B");
        CopyAll(a, b);
        var there = Path.Combine(b, Path.GetRelativePath(a, first.Root));
        Assert.True(Workspace.SameFolder(b, Workspace.Open(there).Config.Instance), "opened: the copy, not the original");
        Assert.True(Workspace.SameFolder(b, Workspace.Init(new Instance(b), "Test").Config.Instance), "set up again: the copy");
        Assert.True(Workspace.SameFolder(a, Workspace.Open(first.Root).Config.Instance), "the original keeps its own");
    });

    [Test]
    public static void A_workspace_elsewhere_never_changes_to_another_mo2() => InTemp(root =>
    {
        var (a, b, ws) = (Mo2(root, "A"), Mo2(root, "B"), Path.Combine(root, "notes"));
        Workspace.Init(new Instance(a), "Test", ws);
        var said = "";
        try { Workspace.Init(new Instance(b), "Test", ws); }
        catch (InvalidOperationException e) { said = e.Message; }
        Assert.Contains("--workspace", said, "refused, with the way out");
        Assert.True(Workspace.SameFolder(a, Workspace.Open(ws).Config.Instance), "and still the first one's");
    });

    [Test]
    public static void A_change_of_another_mo2_folder_is_not_undone_here()
    {
        var s = new Mo2ChangeSession { ProfileDir = @"C:\A\profiles\Test" };
        Assert.Null(Mo2Change.MadeElsewhere(s, @"c:\a\profiles\Test\"), "the same folder, written another way");
        Assert.Contains("another MO2 folder", Mo2Change.MadeElsewhere(s, @"C:\B\profiles\Test")!, "another one");
    }

    [Test]
    public static void An_ignored_mod_keeps_the_number_sign_in_its_name()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        ws.SetIgnoredMods(["Armor #2"]);
        Assert.Equal("Armor #2", string.Join("|", ws.IgnoredMods()), "not 'Armor', which is another mod");
        File.WriteAllText(ws.IgnoreFile, "# mine\nSwords # too big\n");
        Assert.Equal("Swords", string.Join("|", ws.IgnoredMods()), "comments stay comments");
    }

    [Test]
    public static void A_nexus_error_is_no_missing_page()
    {
        bool? Missing(string answer) => NexusLive.Fetch(["1"], _ => answer, false, null, 0).TryGetValue("1", out var x) ? x.Missing : null;
        Assert.True(Missing("""{"errors":[{"message":"Internal server error"}],"data":null}""") == null, "a server error is no answer");
        Assert.True(Missing("""{"errors":[{"message":"Mod not found"}],"data":{"m1":null}}""") == true, "a page that is gone is");
    }

    [Test]
    public static void Health_says_what_was_not_asked()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        File.WriteAllText(Path.Combine(ws.StateDir, "updates-plan.json"), """{"offline":true,"not_asked":300,"verdicts":{"NOT-FETCHED":300,"OK":2}}""");
        var up = HealthCheck.Build(ws, DateTime.Now).Lines.Single(l => l.Area == "Updates");
        Assert.Equal("unknown", up.Level, "not fine");
        Assert.Contains("300 mods were not looked up", up.Say, "the count");
    }

    [Test]
    public static void Text_to_share_has_no_part_of_the_user_name_and_no_private_note()
    {
        Assert.Equal(@"%USERPROFILE%\Documents\a.txt", HelpText.Anonymize(@"C:\Users\Jane Smith\Documents\a.txt", @"C:\Users\me"), "a name with a space");
        Assert.Equal("%USERPROFILE% was opened", HelpText.Anonymize(@"C:\Users\Jane was opened", @"C:\Users\me"), "the words after a bare folder stay");
        var g = new CrashGroup { Exception = "E", Where = "w", Location = "l", Mod = "M", Verdict = "understood", VerdictNote = "ask Anna" };
        Assert.False((HelpText.Cause(g) ?? "").Contains("Anna"), "the note is the user's own");
    }

    [Test]
    public static void A_file_for_other_game_versions_is_not_safe_by_itself()
    {
        PlanRow Tiered(string log, params string[] flags)
        {
            var r = new PlanRow { ModId = "1", Installed = "1.0", Verdict = "NEWER-FILE", Changelog = log, Successor = new LiveFile(2, "Main", "1.1", "MAIN", 0) };
            r.ChangelogFlags.AddRange(flags);
            UpdatePlan.Tier(r, [], false);
            return r;
        }
        Assert.Equal("1", Tiered("Fixed a typo").Tier, "nothing named: safe");
        Assert.Equal("2", Tiered("Built for 1.7.10 only", "runtime").Tier, "a game version named: read first");
        Assert.Contains("no changelog to check", string.Join(" ", Tiered("").Why), "no 'no risk words' about words nobody read");
    }

    [Test]
    public static void A_version_or_newer_is_still_required()
    {
        Assert.False(Core.Deps.NexusFacts.Optional("Version 5.2 or newer"), "'or newer' names no alternative");
        Assert.True(Core.Deps.NexusFacts.Optional("This or FLICK"), "'or' between mods does");
    }

    [Test]
    public static void A_save_cut_short_is_a_failed_check_not_a_crash()
    {
        using var sb = new Sandbox();
        var save = Path.Combine(sb.Root, "Save1.ess");
        File.WriteAllBytes(save, [.. "TESV_SAVEGAME"u8, 60, 0, 0, 0, 12, 0]);
        var p = new Instance(sb.Root).Profile("Test");
        var r = LaunchCheck.Run(p, new Core.Vfs.VirtualData(), new HashSet<string>(), null, 0, save);
        Assert.Contains("cannot be read", r.Items.Single(i => i.Name == "save's plugins").What, "said in words");
    }

    [Test]
    public static void Health_does_not_call_plugins_fine_before_their_check_ran()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        File.WriteAllText(Path.Combine(ws.StateDir, "health.json"), """{"missing_masters":[]}""");
        var line = HealthCheck.Build(ws, DateTime.Now).Lines.Single(l => l.Area == "Plugins");
        Assert.Equal("unknown", line.Level, line.Say);
        File.WriteAllText(Path.Combine(ws.StateDir, "hccheck.json"), "{}");
        Assert.Equal("ok", HealthCheck.Build(ws, DateTime.Now).Lines.Single(l => l.Area == "Plugins").Level, "after the check");
    }

    [Test]
    public static void A_private_note_on_a_crash_is_not_shared()
    {
        var g = new CrashGroup { Exception = "E", Where = "w", Location = "l", Mod = "M", Verdict = "understood", VerdictNote = "ask Anna" };
        Assert.False((HelpText.Cause(g) ?? "").Contains("Anna"), "the note is the user's own: " + HelpText.Cause(g));
    }

    [Test]
    public static void No_changelog_is_not_called_free_of_risk_words()
    {
        var r = new PlanRow { ModId = "1", Installed = "1.0", Verdict = "NEWER-FILE", Changelog = "", Successor = new LiveFile(2, "Main", "1.1", "MAIN", 0) };
        UpdatePlan.Tier(r, [], false);
        Assert.Contains("no changelog to check", string.Join(" ", r.Why), "said as it is");
    }
}
