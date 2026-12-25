using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;
using Concord.Core.Xfix;
using Prog = Concord.Cli.Program;

namespace Concord.Tests;

/// <summary>The second look at "Refresh my Concord patches": a stop at every point, folders under another name, other
/// profiles, records that are old or damaged, and what is said when Concord is not sure.</summary>
public static partial class PatchRefreshTests
{
    private static string State(Sandbox sb) => Path.Combine(sb.Ws, "state");

    private static string Facts(Sandbox sb) => string.Join("\n", Rows(sb).Select(r => $"{r.Mod}: {r.State} {r.Enabled}").Order(StringComparer.Ordinal));

    private static string Unfinished(Sandbox sb) => string.Join("\n", HalfDone.Find(Workspace.Open(sb.Ws), null).Select(x => x.Text + " " + x.Next));

    /// <summary>Stops the change at every point in it. After each stop, "patches undo" alone brings the mods, the rows and
    /// Concord's records back to what they were before the refresh.</summary>
    private static void StopAnywhere(Sandbox sb, string what, string mods, string facts, Action change, Action? put = null)
    {
        var points = Stops.Each(sb.Root, change, i =>
        {
            put?.Invoke();
            foreach (var s in PatchRefresh.Changes(State(sb)).Where(s => s.Outcome == null))
            {
                var (code, text) = Patches(sb, "undo", s.Id, "--apply");
                Assert.Equal(0, code, $"{what}, stop {i}: {text}");
            }
            Assert.Equal(mods, Mods(sb), $"{what}, stop {i}: the mods as before");
            Assert.Equal("", Unfinished(sb), $"{what}, stop {i}: nothing half done is left");
            Assert.Equal(facts, Facts(sb), $"{what}, stop {i}: the patches are known as before");
        });
        Assert.True(points >= 5, $"{what}: {points} points");
    }

    /// <summary>The refresh stopped anywhere, then its undo stopped anywhere.</summary>
    private static void RefreshAndUndo(Sandbox sb, string what, Action? put = null)
    {
        var (mods, facts) = (Mods(sb), Facts(sb));
        Assert.Equal(0, Patches(sb, "refresh").Code, what + ": preview");
        StopAnywhere(sb, what, mods, facts, () => { var (code, text) = Patches(sb, "refresh", "--apply"); Assert.Equal(0, code, text); }, put);
        put?.Invoke();
        foreach (var s in PatchRefresh.Changes(State(sb)).Where(s => s.Outcome == null)) Patches(sb, "undo", s.Id, "--apply");
        put?.Invoke();
        var id = Refresh(sb);
        StopAnywhere(sb, what + ", undone", mods, facts, () => { var (code, text) = Patches(sb, "undo", id, "--apply"); Assert.Equal(0, code, text); }, put);
    }

    [Test]
    public static void A_stop_anywhere_in_a_refresh_of_xEdits_fixes_can_be_undone() => Night(() =>
    {
        using (var sb = List(Gear, Keywords))
        {
            NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
            RefreshAndUndo(sb, "written again");
        }
        using (var sb = List(Gear, Keywords))
        {
            NpcMod(sb, twice: false, empty: false);
            RefreshAndUndo(sb, "taken out");
        }
    });

    [Test]
    public static void A_stop_anywhere_in_a_refresh_of_put_mine_back_can_be_undone() => Night(() =>
    {
        using (var sb = Clash())
        {
            Things(sb, "Later.esp", "Dll Mod", 1, 7);
            RefreshAndUndo(sb, "written again");
        }
        using (var sb = Clash())
        {
            ClashOn(sb, true, mine: false);
            RefreshAndUndo(sb, "taken out");
        }
    });

    [Test]
    public static void A_stop_anywhere_in_a_refresh_of_a_link_fix_can_be_undone() => Night(() =>
    {
        using (var sb = List())
        {
            var (house, made) = LinkFixed(sb);
            var old = new Dictionary<string, string>(house.Has[(made.Plugin, Linked)]);
            house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
            RefreshAndUndo(sb, "written again", () => house.Has[(made.Plugin, Linked)] = new(old));
        }
        using (var sb = List())
        {
            var (house, _) = LinkFixed(sb);
            house.Has[("Skyrim.esm", Linked)].Remove("DefaultOutfit");
            RefreshAndUndo(sb, "taken out");
        }
    });

    [Test]
    public static void A_stop_anywhere_in_a_refresh_of_a_cleaned_copy_can_be_undone() => Night(() =>
    {
        foreach (var (what, words) in new[] { ("cleaned again", "TWO [ITM]"), ("taken out", "TWO") })
        {
            using var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", []));
            File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes(words));
            RefreshAndUndo(sb, what);
        }
    });

    // ---- the disk is full ----

    /// <summary>With the disk full at every point, the player gets a plain sentence with the way out, and with room again
    /// "patches undo" brings everything back. After an undo that ran into it, that is the same undo once more.</summary>
    private static void FullDisk(Sandbox sb, string what, Action? put = null)
    {
        var (mods, facts) = (Mods(sb), Facts(sb));
        void Run(string say, params string[] args) => Assert.True(Stops.FullDisk(sb.Root,
            () => { put?.Invoke(); var (code, text) = Patches(sb, args); return code == 0 ? null : text; }, (i, text) =>
        {
            var at = $"{what}, {say}, room for {i}: ";
            Assert.Contains("not enough space on the disk", text, at + "the cause");
            put?.Invoke();
            var open = PatchRefresh.Changes(State(sb)).Where(s => s.Outcome == null).ToList();
            if (say == "refresh") Assert.Equal(open.Count == 0, text.Contains("All patches are as they were"), at + "says how it stands: " + text);
            foreach (var s in open)
            {
                Assert.Contains($"concord patches undo {s.Id} --apply", text, at + "the way out");
                var (code, said) = Patches(sb, "undo", s.Id, "--apply");
                Assert.Equal(0, code, at + said);
            }
            Assert.Equal(mods, Mods(sb), at + "the mods as before");
            Assert.Equal("", Unfinished(sb), at + "nothing half done is left");
            Assert.Equal(facts, Facts(sb), at + "the patches are known as before");
        }) >= 2, what + ": points");
        Assert.Equal(0, Patches(sb, "refresh").Code, what + ": preview");
        Run("refresh", "refresh", "--apply");
        var id = PatchRefresh.Changes(State(sb)).First(s => s.Outcome == null).Id;
        Run("undo", "undo", id, "--apply");
    }

    [Test]
    public static void A_full_disk_during_a_refresh_leaves_a_way_back() => Night(() =>
    {
        using (var sb = List(Gear, Keywords))
        {
            NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
            FullDisk(sb, "written again");
        }
        using (var sb = List(Gear, Keywords))
        {
            NpcMod(sb, twice: false, empty: false);
            FullDisk(sb, "taken out");
        }
        using (var sb = Clash())
        {
            Things(sb, "Later.esp", "Dll Mod", 1, 7);
            FullDisk(sb, "put mine back");
        }
        using (var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", [])))
        {
            File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("TWO [ITM]"));
            FullDisk(sb, "cleaned again");
        }
        using (var sb = List())
        {
            var (house, made) = LinkFixed(sb);
            var old = new Dictionary<string, string>(house.Has[(made.Plugin, Linked)]);
            house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
            FullDisk(sb, "link", () => house.Has[(made.Plugin, Linked)] = new(old));
        }
    });

    // ---- the folder has another name ----

    private static void Renamed(Sandbox sb, string from, string to, string kind)
    {
        var mods = Path.Combine(sb.Root, "mods");
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        void Name(string a, string b)
        {
            Directory.Move(Path.Combine(mods, a), Path.Combine(mods, b));
            File.WriteAllText(list, string.Join("\n", File.ReadAllLines(list).Select(l => l.Length > 0 && l[1..] == a ? l[..1] + b : l)) + "\n");
        }
        Name(from, to);
        var before = Mods(sb);
        var row = One(sb);
        Assert.Equal($"{kind} not checked none", $"{row.Kind} {row.State} {row.Action}", $"{to}: {row.Why}");
        Assert.Equal(to, row.Mod, "under the name it has now");
        Assert.Contains("another name", row.Why, "why");
        Assert.Contains(from, row.Blocked ?? "", "the name it needs");
        Patches(sb, "refresh");
        Patches(sb, "refresh", "--apply");
        Assert.Equal(before, Mods(sb), "left alone");
        Name(to, from);
    }

    [Test]
    public static void A_patch_in_a_renamed_mod_folder_is_not_lost() => Night(() =>
    {
        using (var sb = List(Gear))
        {
            NpcMod(sb, bandit: "BanditTwo");
            Renamed(sb, Path.GetFileName(Path.GetDirectoryName(Patch(sb, "Gear")))!, "My gear patch", "xfix");
            Assert.Equal("source changed", One(sb).State, "named back");
        }
        using (var sb = List())
        {
            var (_, made) = LinkFixed(sb);
            Renamed(sb, Path.GetFileName(made.ModDir), "Links", "link");
            Assert.Equal("right", One(sb).State, "named back");
        }
        using (var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", [])))
        {
            var was = One(sb).State;
            Renamed(sb, ItmClean.FolderName("Old.esp"), ItmClean.FolderName("Old.esp") + " (mine)", "itm");
            Renamed(sb, ItmClean.FolderName("Old.esp"), "Old, cleaned", "itm");
            Assert.Equal(was, One(sb).State, "named back");
        }
    });

    [Test]
    public static void A_patch_deleted_by_hand_and_made_again_is_one_patch() => Night(() =>
    {
        using var sb = List(Gear);
        var dir = Path.GetDirectoryName(Patch(sb, "Gear"))!;
        // a second record that says the same folder is its own: the first patch was deleted by hand and written anew
        var first = XfixWrite.Changes(State(sb)).Single();
        var again = Json.Read<XfixWriteSession>(XfixWrite.FileOf(State(sb), first.Id))!;
        first.Id = "20200101-000000-aaaa";
        first.When = "2020-01-01T00:00:00.000";
        first.Sha = new string('0', 64);
        Json.Write(XfixWrite.FileOf(State(sb), first.Id), first);
        Assert.Equal(dir, again.ModDir, "the same folder");
        Assert.Equal("right", One(sb).State, "one row, for the one that is there");
        NpcMod(sb, bandit: "BanditTwo");
        Refresh(sb);
        Assert.Equal("right", One(sb).State, "and one job");
    });

    // ---- other profiles ----

    [Test]
    public static void A_patch_another_profile_uses_is_not_taken_from_it() => Night(() =>
    {
        using var sb = List(Gear);
        var mod = Path.GetFileName(Path.GetDirectoryName(Patch(sb, "Gear")))!;
        sb.Write("profiles/Other/modlist.txt", $"+{mod}\n+Npc Mod\n");
        // on in both, and nothing to patch here
        NpcMod(sb, twice: false);
        var row = One(sb);
        Assert.Equal("no longer needed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Other", row.Blocked ?? "", "names the profile");
        // written again: the folder is the same one for both, and that is said
        NpcMod(sb, bandit: "BanditTwo");
        row = One(sb);
        Assert.Equal("source changed rebuild", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Other", string.Join(" ", row.Notes), "said");
        // off here, on there: this profile's plugins say nothing about it
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(list, File.ReadAllText(list).Replace("+" + mod, "-" + mod));
        row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Other", row.Why, "why");
    });

    [Test]
    public static void A_new_patch_another_profile_cannot_load_is_not_written() => Night(() =>
    {
        // the new one needs a plugin the other profile does not have: its game would not start
        using (var sb = List(Gear))
        {
            sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(Patch(sb, "Gear"))}\n+Npc Mod\n");
            Own(sb);
            On(sb, more: ["Npcs.esp"]);
            var row = One(sb);
            Assert.Equal("source changed none", $"{row.State} {row.Action}", row.Why);
            Assert.Contains("'Other' uses this patch too, and the new one needs Npcs.esp", row.Blocked ?? "", "which profile, which plugin");
            sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(Patch(sb, "Gear"))}\n+Npc Mod\n+Config Mod\n");
            sb.Write("profiles/Other/plugins.txt", "*Skyrim.esm\n*Npcs.esp\n");
            row = One(sb);
            Assert.Equal("source changed rebuild Other", $"{row.State} {row.Action} {string.Join(",", row.OtherProfiles)}", "it is on there too: " + row.Blocked);
        }
        // the new one leaves out a plugin the other profile still has
        using (var sb = WithOwn())
        {
            sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(Patch(sb, "Gear"))}\n+Npc Mod\n+Config Mod\n");
            sb.Write("profiles/Other/plugins.txt", "*Skyrim.esm\n*Npcs.esp\n");
            On(sb);
            var row = One(sb);
            Assert.Equal("source changed none", $"{row.State} {row.Action}", row.Why);
            Assert.Contains("still has Npcs.esp", row.Blocked ?? "", "why");
            File.Delete(Path.Combine(sb.Root, "profiles", "Other", "modlist.txt"));
            Assert.Equal("rebuild", One(sb).Action, "this profile alone");
        }
    });

    [Test]
    public static void A_smaller_patch_from_a_list_with_a_missing_plugin_is_not_written() => Night(() =>
    {
        using var sb = WithOwn();
        var npcs = Path.Combine(sb.Root, "mods", "Config Mod", "Npcs.esp");
        File.WriteAllText(npcs, "not a plugin");
        var row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", "unreadable: " + row.Why);
        Assert.True(row.Why.Contains("Npcs.esp") && row.Blocked != null, "which one, and what to do: " + row.Why);
        File.Delete(npcs);
        row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", "its line is on, the file is gone: " + row.Why);
        Assert.Contains("Npcs.esp", row.Why, "which one");
        On(sb);
        Assert.Equal("source changed rebuild", $"{One(sb).State} {One(sb).Action}", "MO2 tidied its list: " + One(sb).Why);
    });

    /// <summary>Npcs.esp changes the bandit of Skyrim.esm: the patch has its name for them, and does not need the plugin.</summary>
    private static void Renames(Sandbox sb, string name) => new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x830, name, [0x800, 0x801], [0x700]))
        .Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Npcs.esp");

    [Test]
    public static void A_mod_the_patch_does_not_name_counts_too() => Night(() =>
    {
        using var sb = List();
        Renames(sb, "BanditOne");
        On(sb, more: ["Npcs.esp"]);
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Assert.Equal(0, sb.Run(["xfix", "write", Gear, .. step]).Code, "written");
        On(sb, more: ["Npcs.esp"]);
        var patch = Patch(sb, "Gear");
        Assert.True(Holds(patch, "BanditOne") && !Holds(patch, "Npcs.esp"), "its value, not its name");

        // its file is gone while a mod is installed again
        var npcs = Path.Combine(sb.Root, "mods", "Config Mod", "Npcs.esp");
        File.Delete(npcs);
        var row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Npcs.esp is on in your plugin list, but no mod has the file", row.Why, "which one");

        // another profile without that mod
        Renames(sb, "BanditTwo");
        sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(patch)}\n+Npc Mod\n");
        sb.Write("profiles/Other/plugins.txt", $"*Skyrim.esm\n*{Path.GetFileName(patch)}\n");
        row = One(sb);
        Assert.Equal("source changed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Npcs.esp is on in only one of the two profiles", row.Blocked ?? "", "why");
        // and the other way round: it is off here, on there
        sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(patch)}\n+Npc Mod\n+Config Mod\n");
        sb.Write("profiles/Other/plugins.txt", $"*Skyrim.esm\n*Npcs.esp\n*{Path.GetFileName(patch)}\n");
        On(sb);
        row = One(sb);
        Assert.Equal("source changed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Npcs.esp is on in only one of the two profiles", row.Blocked ?? "", "why");
        // on in both, or a mod that changes something else
        On(sb, more: ["Npcs.esp"]);
        Assert.Equal("rebuild", One(sb).Action, "on in both: " + One(sb).Blocked);
        Own(sb);
        sb.Write("profiles/Other/plugins.txt", $"*Skyrim.esm\n*{Path.GetFileName(patch)}\n");
        On(sb);
        Assert.Equal("rebuild", One(sb).Action, "off in both: " + One(sb).Blocked);
    });

    [Test]
    public static void The_other_profile_is_read_as_it_is() => Night(() =>
    {
        using var sb = List();
        Renames(sb, "BanditOne");
        On(sb, more: ["Npcs.esp"]);
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Assert.Equal(0, sb.Run(["xfix", "write", Gear, .. step]).Code, "written");
        On(sb, more: ["Npcs.esp"]);
        var patch = Patch(sb, "Gear");
        var (mine, theirs) = (Path.Combine(sb.Root, "mods", "Config Mod", "Npcs.esp"), Path.Combine(sb.Root, "mods", "Second Mod", "Npcs.esp"));
        Directory.CreateDirectory(Path.GetDirectoryName(theirs)!);
        File.Copy(mine, theirs);
        void Other(string mods, string plugins)
        {
            sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(patch)}\n+Npc Mod\n{mods}");
            sb.Write("profiles/Other/plugins.txt", $"*Skyrim.esm\n{plugins}*{Path.GetFileName(patch)}\n");
        }
        Other("+Second Mod\n", "*Npcs.esp\n");
        var row = One(sb);
        Assert.Equal("right none Other", $"{row.State} {row.Action} {string.Join(",", row.OtherProfiles)}", "right here: " + row.Why);
        Assert.Contains("checked only for the profile 'Test'. Also used by: Other", Patches(sb, "status").Text, "and only here");

        // the mod is updated here; the other profile has the old one from another folder
        Renames(sb, "BanditTwo");
        void Blocked(string says)
        {
            var r = One(sb);
            Assert.Equal("source changed none", $"{r.State} {r.Action}", r.Why);
            Assert.Contains(says, r.Blocked ?? "", "why");
        }
        Blocked("Npcs.esp is another file there");
        File.WriteAllText(theirs, "not a plugin");
        Blocked("Npcs.esp could not be read there");
        File.Delete(theirs);
        Blocked("there Npcs.esp is on, but no mod has the file");
        // the same file in another folder is no difference
        File.Copy(mine, theirs);
        Assert.Equal("rebuild", One(sb).Action, "the same bytes: " + One(sb).Blocked);
        // a plugin in overwrite is there for every profile; here it is off
        File.Delete(theirs);
        On(sb);
        Directory.CreateDirectory(Path.Combine(sb.Root, "overwrite"));
        File.Move(mine, Path.Combine(sb.Root, "overwrite", "Npcs.esp"));
        Blocked("Npcs.esp is on in only one of the two profiles");
    });

    [Test]
    public static void A_damaged_record_in_a_mod_is_not_passed_over() => Night(() =>
    {
        using var sb = List(Gear);
        // the file is whole, one person in it cannot be unpacked: a new patch would be made without them
        void Hurt(string sig, uint id, uint flags = 0) => DamagedPerson(sb, "Config Mod", sig, id, flags);
        string Note() => string.Join("; ", Whole(sb).Notes);
        const string says = "with a damaged record inside: Npcs.esp";
        Hurt("NPC_", 0x01000850);
        On(sb, more: ["Npcs.esp"]);
        Assert.Equal("right", One(sb).State, One(sb).Why);
        Assert.Contains(says, Note(), "said beside a right patch");
        // the person of the patch
        Hurt("NPC_", 0x830);
        NpcMod(sb, bandit: "BanditTwo");
        var row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("a record in Npcs.esp is damaged", row.Why, "which one");
        // somebody else, a deleted one, and a kind the patch does not hold
        Hurt("NPC_", 0x01000850);
        Assert.Equal("rebuild", One(sb).Action, "no matter to this patch: " + One(sb).Why);
        Assert.Contains(says, Note(), "but said");
        Hurt("NPC_", 0x830, 0x20);
        Assert.Equal("rebuild", One(sb).Action, "deleted: " + One(sb).Why);
        Hurt("WEAP", 0x01000850);
        Assert.Equal("rebuild", One(sb).Action, "another kind: " + One(sb).Why);
        Assert.False(Note().Contains(says, StringComparison.Ordinal), "nothing a patch could miss");
    });

    /// <summary>Npcs.esp with one record that cannot be unpacked.</summary>
    private static void DamagedPerson(Sandbox sb, string mod, string sig, uint id, uint flags = 0) => new EspBuilder().Master("Skyrim.esm")
        .Top(sig, EspBuilder.Record(sig, id, [9, 0, 0, 0, 1, 2, 3, 4], 0x40000 | flags)).Save(Path.Combine(sb.Root, "mods", mod), "Npcs.esp");

    /// <summary>The gear patch of a list with these plugins on, and another profile that has it on too.</summary>
    private static string InBothProfiles(Sandbox sb, string[] more, string mods, string[] there)
    {
        On(sb, more: more);
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Assert.Equal(0, sb.Run(["xfix", "write", Gear, .. step]).Code, "written");
        On(sb, more: more);
        var patch = Patch(sb, "Gear");
        sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileNameWithoutExtension(patch)}\n{mods}+Npc Mod\n+Config Mod\n");
        OnThere(sb, there);
        return patch;
    }

    private static void OnThere(Sandbox sb, params string[] plugins) =>
        sb.Write("profiles/Other/plugins.txt", $"*Skyrim.esm\n{string.Concat(plugins.Select(p => $"*{p}\n"))}*{Path.GetFileName(Patch(sb, "Gear"))}\n");

    private static void Blocked(Sandbox sb, string says)
    {
        var row = Rows(sb).Single(r => r.Plugin.Contains("Gear", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("source changed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains(says, row.Blocked ?? "", "why");
    }

    [Test]
    public static void Another_order_in_the_other_profile_counts() => Night(() =>
    {
        using var sb = List();
        void Late(string name) => new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x830, name, [0x800, 0x801], [0x700])).Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Late.esp");
        Renames(sb, "BanditOne");
        Late("BanditLate");
        new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x831, "Guard", [0x800], [0x700])).Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Guards.esp");
        InBothProfiles(sb, ["Npcs.esp", "Late.esp", "Guards.esp"], "", ["Late.esp", "Npcs.esp", "Guards.esp"]);
        Late("BanditNew");
        Blocked(sb, "load in another order there");
        // the one that is moved changes somebody else
        OnThere(sb, "Guards.esp", "Npcs.esp", "Late.esp");
        Assert.Equal("rebuild", One(sb).Action, "the same two in the same order: " + One(sb).Blocked);
    });

    [Test]
    public static void The_other_profile_has_the_same_exceptions_as_this_one() => Night(() =>
    {
        // a mod the player told Concord to leave out is left out there too
        using (var sb = List())
        {
            Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Shy Mod"));
            new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x830, "Shy", [0x800, 0x801], [0x700])).Save(Path.Combine(sb.Root, "mods", "Shy Mod"), "Shy.esp");
            InBothProfiles(sb, [], "+Shy Mod\n", ["Shy.esp"]);
            NpcMod(sb, bandit: "BanditTwo");
            Blocked(sb, "Shy.esp is on in only one of the two profiles");
            Workspace.Open(sb.Ws).SetIgnoredMods(["Shy Mod"]);
            Assert.Equal("rebuild", One(sb).Action, "left out: " + One(sb).Blocked);
        }
        // Creation Club content the lists of the other profile do not have yet: the game loads it all the same
        using (var sb = List())
        {
            var inst = new Concord.Core.Mo2.Instance(Workspace.Open(sb.Ws).Config.Instance);
            Directory.CreateDirectory(inst.DataDir);
            File.WriteAllText(Path.Combine(inst.GamePath, "Skyrim.ccc"), "ccNew.esl\n");
            new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x830, "Club", [0x800, 0x801], [0x700])).Save(inst.DataDir, "ccNew.esl");
            Renames(sb, "BanditOne");
            InBothProfiles(sb, ["ccNew.esl", "Npcs.esp"], "", ["Npcs.esp"]);
            Renames(sb, "BanditTwo");
            Assert.Equal("rebuild", One(sb).Action, "on in both: " + One(sb).Blocked);
        }
    });

    [Test]
    public static void Another_fix_that_is_on_there_only_counts() => Night(() =>
    {
        using var sb = List();
        void Bandit(string name) => new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x830, name, [0x800, 0x801], [0x700, 0])).Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Npcs.esp");
        Bandit("BanditOne");
        On(sb, more: ["Npcs.esp"]);
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Assert.Equal(0, sb.Run(["xfix", "write", "keywords", .. step]).Code, "written");
        var first = Path.GetFileName(Written(sb).Single());
        var (mod, rest) = (Path.GetFileNameWithoutExtension(first), "+Npc Mod\n+Config Mod\n");
        void Here(string ours, string plugins)
        {
            sb.Write("profiles/Test/modlist.txt", $"{ours}-{mod}\n{rest}");
            sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*Npcs.esp\n{plugins}");
        }
        Here("", "");
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Assert.Equal(0, sb.Run(["xfix", "write", Gear, .. step]).Code, "written");
        var gear = Path.GetFileNameWithoutExtension(Patch(sb, "Gear"));
        Here($"+{gear}\n", $"*{gear}.esp\n");
        sb.Write("profiles/Other/modlist.txt", $"+{gear}\n+{mod}\n{rest}");
        OnThere(sb, "Npcs.esp", first);
        Bandit("BanditTwo");
        Blocked(sb, $"{first} is on in only one of the two profiles");
    });

    [Test]
    public static void Another_version_there_counts_only_where_it_says_something_else() => Night(() =>
    {
        using var sb = List();
        Renames(sb, "BanditOne");
        Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Second Mod"));
        void Theirs(string name) => new EspBuilder().Master("Skyrim.esm").Top("ARMO", Armor(0x01000900, "More")).Top("NPC_", Npc(0x830, name, [0x800, 0x801], [0x700]))
            .Save(Path.Combine(sb.Root, "mods", "Second Mod"), "Npcs.esp");
        Theirs("BanditTwo");
        InBothProfiles(sb, ["Npcs.esp"], "+Second Mod\n", ["Npcs.esp"]);
        Renames(sb, "BanditTwo");
        Assert.Equal("rebuild", One(sb).Action, "another version, the same bandit: " + One(sb).Blocked);
        Theirs("BanditThree");
        Blocked(sb, "Npcs.esp is another file there");
        DamagedPerson(sb, "Second Mod", "NPC_", 0x830);
        Blocked(sb, "Npcs.esp is another file there");
    });

    [Test]
    public static void Another_profile_that_cannot_be_read_stops_the_change_and_not_the_page() => Night(() =>
    {
        using var sb = List();
        Renames(sb, "BanditOne");
        InBothProfiles(sb, ["Npcs.esp"], "", ["Npcs.esp"]);
        using (File.Open(Path.Combine(sb.Root, "profiles", "Other", "modlist.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("right", One(sb).State, One(sb).Why);
            Assert.Contains("the profile 'Other' could not be read", string.Join("; ", Whole(sb).Notes), "said");
            Renames(sb, "BanditTwo");
            Blocked(sb, "not everything in the profile 'Other' could be read");
        }
        using (File.Open(Path.Combine(sb.Root, "profiles", "Other", "plugins.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            Blocked(sb, "not everything in the profile 'Other' could be read");
        Assert.Equal("rebuild", One(sb).Action, "readable again: " + One(sb).Blocked);
    });

    [Test]
    public static void A_cleaned_copy_whose_plugin_is_another_file_there_is_not_written() => Night(() =>
    {
        using var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", []));
        var theirs = Path.Combine(sb.Root, "mods", "Second Mod", "Old.esp");
        Directory.CreateDirectory(Path.GetDirectoryName(theirs)!);
        sb.Write("profiles/Other/modlist.txt", $"+{ItmClean.FolderName("Old.esp")}\n+Second Mod\n+Config Mod\n");
        sb.Write("profiles/Other/plugins.txt", "*Old.esp\n");
        var mine = Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp");
        File.WriteAllBytes(mine, ItmCleanTests.PluginBytes("TWO [ITM]", []));
        File.WriteAllBytes(theirs, ItmCleanTests.PluginBytes("THREE [ITM]", []));
        var row = One(sb, "refresh");
        Assert.Equal("none", row.Action, row.Why);
        Assert.Contains("there Old.esp comes from 'Second Mod', not from 'Config Mod'", row.Blocked ?? "", "why");
        File.Copy(mine, theirs, true);
        Assert.Equal("rebuild", One(sb, "refresh").Action, "the same bytes: " + One(sb, "refresh").Blocked);
    });

    [Test]
    public static void A_refresh_says_no_when_another_profile_took_the_patch_since_the_preview()
    {
        PatchReport Of(params string[] others) => new() { Patches = [new PatchRow { Id = "a", Kind = "xfix", Action = "rebuild", OldSha = "1", NewSha = "2", OtherProfiles = [.. others] }] };
        Assert.True(PatchRefresh.Fingerprint(Of()) == PatchRefresh.Fingerprint(Of()), "the same");
        Assert.True(PatchRefresh.Fingerprint(Of()) != PatchRefresh.Fingerprint(Of("Other")), "the player did not see that profile named");
    }

    [Test]
    public static void Without_xEdit_a_cleaned_copy_is_not_called_right() => Night(() =>
    {
        using var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", []));
        Concord.Cli.Program.ItmCleanerOverride = null;
        var row = One(sb, "refresh", "--run-xedit", "--xedit", Path.Combine(sb.Root, "nowhere", "SSEEdit.exe"));
        Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("xEdit was not found", row.Blocked ?? "", "what to do");
    });

    [Test]
    public static void A_plugin_that_cannot_be_read_is_said_beside_a_right_patch_and_costs_no_answer() => Night(() =>
    {
        using (var sb = List(Gear))
        {
            Assert.Equal("right 0", $"{One(sb).State} {Whole(sb).Notes.Count}", "all read");
            sb.Write("mods/Config Mod/Npcs.esp", "not a plugin");
            On(sb, more: ["Npcs.esp"]);
            Assert.Equal("right", One(sb).State, One(sb).Why);
            Assert.Contains("could not be read: Npcs.esp", string.Join("; ", Whole(sb).Notes), "said");
        }
        using (var sb = Clash())
        {
            sb.Write("mods/Config Mod/Mine.esp", "not a plugin");
            var row = One(sb);
            Assert.Equal("not checked none", $"{row.State} {row.Action}", "the answers are still good: " + row.Why);
            Assert.Contains("Mine.esp", row.Why, "which one");
        }
    });

    [Test]
    public static void An_xEdit_that_fails_is_not_called_right() => Night(() =>
    {
        using var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", []));
        Concord.Cli.Program.ItmCleanerOverride = _ => new ItmClean.CleanRun(3, "crashed");
        var row = One(sb, "refresh", "--run-xedit");
        Assert.Equal("not checked none True", $"{row.State} {row.Action} {row.PluginOnly}", row.Why);
        Assert.True(row.Blocked != null, "says what happened");
    });

    [Test]
    public static void A_cleaned_copy_another_profile_cannot_load_is_not_written() => Night(() =>
    {
        using var sb = CleanedCopies(FakeClean, ("New.esp", "ONE [ITM]", []), ("Old.esp", "TWO [ITM]", []));
        var on = File.ReadAllText(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"));
        sb.Write("profiles/Other/modlist.txt", on);
        sb.Write("profiles/Other/plugins.txt", "*Old.esp\n");
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("THREE [ITM]", ["New.esp"]));
        var row = Whole(sb, "refresh").Patches.Single(p => p.Plugin == "Old.esp");
        Assert.Equal("source changed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("the new one needs New.esp", row.Blocked ?? "", "why");
        sb.Write("profiles/Other/plugins.txt", "*New.esp\n*Old.esp\n");
        row = Whole(sb, "refresh").Patches.Single(p => p.Plugin == "Old.esp");
        Assert.Equal("rebuild", row.Action, "on there too: " + row.Blocked);
    });

    [Test]
    public static void A_file_put_beside_a_patch_during_the_check_stays_there() => Night(() =>
    {
        using var sb = List(Gear);
        var added = Path.Combine(Path.GetDirectoryName(Patch(sb, "Gear"))!, "Concord.seq");
        NpcMod(sb, bandit: "BanditTwo");
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        File.WriteAllText(added, "mine");
        var before = Mods(sb);
        File.Delete(added);
        AtomicFile.WritingForTest = () => { if (PatchRefresh.Changes(State(sb)).Count > 0 && !File.Exists(added)) File.WriteAllText(added, "mine"); };
        try
        {
            var (code, text) = Patches(sb, "refresh", "--apply");
            Assert.Equal(1, code, text);
            Assert.Contains("Concord.seq", text, "by name");
        }
        finally { AtomicFile.WritingForTest = null; }
        Assert.Equal(before, Mods(sb), "the patch and the file are where they were");
    });

    [Test]
    public static void A_file_put_beside_any_patch_while_it_was_planned_stays_there() => Night(() =>
    {
        void Try(Sandbox sb, string kind)
        {
            var added = Path.Combine(Path.Combine(sb.Root, "mods", One(sb).Mod), "Mine.txt");
            Assert.Equal(0, Patches(sb, "refresh").Code, kind + ": preview");
            File.WriteAllText(added, "mine");
            var before = Mods(sb);
            File.Delete(added);
            // asked at the start, and again when everything is planned
            var asked = 0;
            var none = Prog.RunningNow;
            Prog.RunningNow = () => { if (++asked == 2) File.WriteAllText(added, "mine"); return none(); };
            try
            {
                var (code, text) = Patches(sb, "refresh", "--apply");
                Assert.Equal(1, code, $"{kind}: {text}");
                Assert.Contains("Mine.txt was put into its folder during the check", text, kind);
            }
            finally { Prog.RunningNow = none; }
            Assert.Equal(before, Mods(sb), kind + ": the patch and the file are where they were");
        }
        using (var sb = List(Gear))
        {
            NpcMod(sb, bandit: "BanditTwo");
            Try(sb, "conflict patch");
        }
        using (var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", [])))
        {
            File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("TWO [ITM]"));
            Try(sb, "cleaned copy");
        }
        using (var sb = List())
        {
            var (house, _) = LinkFixed(sb);
            house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
            Try(sb, "link patch");
        }
    });

    [Test]
    public static void An_undo_that_meets_a_damaged_record_says_that_it_stopped() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        AtomicFile.WritingForTest = () => throw new InvalidDataException("damaged");
        string text;
        try { (_, text) = Patches(sb, "undo", id, "--apply"); }
        finally { AtomicFile.WritingForTest = null; }
        Assert.Contains("the undo stopped before", text, "in words");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "and goes on");
        Assert.Equal("source changed", One(sb).State, "back");
    });

    [Test]
    public static void A_link_fix_keeps_its_name_when_it_is_made_again() => Night(() =>
    {
        using var sb = List();
        var first = Path.Combine(sb.Root, "mods", "houseCARL - " + LinkFix.PatchName);
        Directory.CreateDirectory(first);
        var (house, made) = LinkFixed(sb);
        Assert.False(made.ModDir.Equals(first, StringComparison.OrdinalIgnoreCase), "the second of its name");
        Directory.Delete(first);
        house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
        Refresh(sb);
        Assert.True(File.Exists(Path.Combine(made.ModDir, made.Plugin)) && !Directory.Exists(first), "MO2 knows it by that name, and has it on");
    });

    [Test]
    public static void Only_xEdit_tells_whether_a_new_master_matters_and_the_page_can_ask_it() => Night(() =>
    {
        var other = "";
        ItmClean.CleanRun Clean(ItmClean.CleanRequest r)
        {
            var run = FakeClean(r);
            File.AppendAllText(r.Copy, other);
            return run;
        }
        using var sb = CleanedCopies(Clean, ("Old.esp", "ONE [ITM]", []));
        other = "one of its masters changed";
        var row = One(sb, "refresh");
        Assert.Equal("right True", $"{row.State} {row.PluginOnly}", "the plugin is the same");
        row = One(sb, "refresh", "--run-xedit");
        Assert.Equal("source changed rebuild False", $"{row.State} {row.Action} {row.PluginOnly}", row.Why);
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(0, code, "it writes what that preview said: " + text);
        Assert.True(Holds(Path.Combine(sb.Root, "mods", ItmClean.FolderName("Old.esp"), "Old.esp"), other), "cleaned again");
    });

    [Test]
    public static void A_link_fix_another_profile_uses_is_not_taken_from_it() => Night(() =>
    {
        using var sb = List();
        var (house, made) = LinkFixed(sb);
        sb.Write("profiles/Other/modlist.txt", $"+{Path.GetFileName(made.ModDir)}\n+Npc Mod\n");
        house.Has[("Skyrim.esm", Linked)].Remove("DefaultOutfit");
        var row = One(sb);
        Assert.Equal("no longer needed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Other", row.Blocked ?? "", "names the profile");
    });

    // ---- which refresh goes back first ----

    [Test]
    public static void The_later_refresh_goes_back_first_whatever_the_clock_says() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var one = Refresh(sb);
        NpcMod(sb, bandit: "BanditThree");
        var two = Refresh(sb);
        // the PC's clock was put back between the two
        var file = PatchRefresh.FileOf(State(sb), two);
        var s = Json.Read<PatchRefreshSession>(file)!;
        s.When = "2020-01-01T00:00:00.000";
        Json.Write(file, s);
        var before = Mods(sb);
        var (code, text) = Patches(sb, "undo", one, "--apply");
        Assert.True(code != 0, "refused");
        Assert.Contains("undo that one first", text, "and why");
        Assert.Equal(before, Mods(sb), "nothing changed");
        Assert.Equal(0, Patches(sb, "undo", two, "--apply").Code, "the later one");
        Assert.Equal(0, Patches(sb, "undo", one, "--apply").Code, "then the first");
    });

    // ---- what is said when Concord is not sure ----

    [Test]
    public static void A_record_from_an_older_Concord_is_not_taken_for_the_players_change() => Night(() =>
    {
        using (var sb = List(Gear))
        {
            var x = XfixWrite.Changes(State(sb))[0];
            var sha = x.Sha;
            x.Sha = "";
            Json.Write(XfixWrite.FileOf(State(sb), x.Id), x);
            var row = One(sb);
            Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
            x.Sha = sha;
            Json.Write(XfixWrite.FileOf(State(sb), x.Id), x);
            NpcMod(sb, bandit: "BanditTwo");
            Assert.Contains("Concord itself", One(sb).Why, "a newer Concord may make the same patch another way");
        }
        using (var sb = List())
        {
            var (_, made) = LinkFixed(sb);
            made.FormIds = [];
            Json.Write(LinkFix.FileOf(State(sb), made.Id), made);
            var row = One(sb);
            Assert.Equal("not checked none", $"{row.State} {row.Action}", "no list of records is not an empty one: " + row.Why);
        }
    });

    [Test]
    public static void A_patch_file_in_use_is_not_called_changed() => Night(() =>
    {
        using var sb = List(Gear);
        using (File.Open(Patch(sb, "Gear"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var row = One(sb);
            Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
            Assert.Contains("could not be read", row.Why, "why");
        }
        Assert.Equal("right", One(sb).State, "free again");
    });

    [Test]
    public static void A_damaged_record_is_named_where_the_patches_are() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        var file = XfixWrite.FileOf(State(sb), XfixWrite.Changes(State(sb)).Single(x => x.Port == Gear).Id);
        File.WriteAllText(file, "{ \"Id\": \"2026");
        Assert.Equal(1, Rows(sb).Count, "the other one");
        Assert.Contains(Path.GetFileName(file), Patches(sb, "status").Text, "one patch is missing here, and that is said");
        File.Delete(file);
        Assert.False(Patches(sb, "status").Text.Contains("cannot be read"), "no record, no line");
    });

    [Test]
    public static void A_refresh_that_was_not_finished_is_said_with_the_patches() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        var file = PatchRefresh.FileOf(State(sb), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        void Pid(int? pid) { s.Pid = pid; Json.Write(file, s); }
        string? Half() => JsonNode.Parse(Patches(sb, "changes", "--json").Text)!["changes"]![0]!["half_done"]?.ToString();
        Assert.True(Half() == null, "finished");
        Pid(int.MaxValue);
        Assert.Contains($"concord patches undo {id} --apply", Patches(sb, "status").Text, "in the look");
        Assert.True(!string.IsNullOrEmpty(Half()), "and in the list the page reads");
    });

    [Test]
    public static void An_undo_takes_the_old_preview_with_it() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        Assert.Equal(0, Patches(sb, "refresh").Code, "all right, says this preview");
        var preview = Path.Combine(State(sb), "patch-refresh.json");
        Patches(sb, "undo", id);
        Assert.True(File.Exists(preview), "a look changes nothing");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        Assert.False(File.Exists(preview), "it is not true any more");
    });

    // ---- read only files ----

    [Test]
    public static void Read_only_files_stop_neither_a_refresh_nor_its_undo() => Night(() =>
    {
        void Twice(Sandbox sb)
        {
            void Lock() { foreach (var d in Directory.GetDirectories(Path.Combine(sb.Root, "mods"), "Concord - *")) foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.ReadOnly); }
            try
            {
                foreach (var d in Directory.GetDirectories(Path.Combine(sb.Root, "mods"), "Concord - *")) File.WriteAllText(Path.Combine(d, "meta.ini"), "[General]\nnotes=mine\n");
                var before = Mods(sb);
                Lock();
                var id = Refresh(sb);
                Lock();
                var (code, text) = Patches(sb, "undo", id, "--apply");
                Assert.Equal(0, code, text);
                Assert.Equal(before, Mods(sb), "as before");
            }
            finally { foreach (var f in Directory.GetFiles(sb.Root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); }
        }
        using (var sb = List(Gear)) { NpcMod(sb, bandit: "BanditTwo"); Twice(sb); }
        using (var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", [])))
        {
            File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("TWO [ITM]"));
            Twice(sb);
        }
    });

    // ---- a stopped refresh and what the player did after it ----

    /// <summary>Changes the record of a refresh by hand, as a stop in the middle leaves it.</summary>
    private static void Stopped(Sandbox sb, string id, Action<PatchRefreshSession>? change = null)
    {
        var file = PatchRefresh.FileOf(State(sb), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        s.Pid = int.MaxValue;
        change?.Invoke(s);
        Json.Write(file, s);
    }

    private static void NotNoted(PatchRefreshSession s) =>
        (s.Steps[0].Done, s.Steps[0].NewId, s.Steps[0].NewSha, s.Steps[0].NewModDir, s.Steps[0].OldKept) = (false, null, null, null, null);

    [Test]
    public static void A_stopped_refresh_gives_back_what_it_can_and_names_the_rest() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
        var gear = File.ReadAllBytes(Patch(sb, "Gear"));
        var id = Refresh(sb);
        Stopped(sb, id);
        File.AppendAllText(Patch(sb, "Keywords"), "x");
        var mine = File.ReadAllBytes(Patch(sb, "Keywords"));
        var (code, text) = Patches(sb, "undo", id);
        Assert.Contains("stay as they are now", text, "the preview says it");
        Assert.Contains("The patch from before would come back: " + Path.GetFileNameWithoutExtension(Patch(sb, "Gear")), text, "and names only the one that goes back");
        (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("the patch from before is back", text, "one of the two");
        Assert.Contains("left as it is now: '" + Path.GetFileNameWithoutExtension(Patch(sb, "Keywords")), text, "the other by name");
        Assert.Contains("The patch from before is kept in ", text, "and where its old one is");
        Assert.True(gear.AsSpan().SequenceEqual(File.ReadAllBytes(Patch(sb, "Gear"))), "the old gear patch");
        Assert.True(mine.AsSpan().SequenceEqual(File.ReadAllBytes(Patch(sb, "Keywords"))), "the edit is untouched");
        Assert.Equal(0, Patches(sb, "refresh").Code, "nothing is blocked any more");
        Assert.Contains("not all of it", Patches(sb, "changes").Text, "and the list remembers");
    });

    [Test]
    public static void A_patch_the_player_edited_before_the_stopped_refresh_got_to_it_stays() => Night(() =>
    {
        using var sb = List(Gear);
        var file = Patch(sb, "Gear");
        var old = XfixWrite.Changes(State(sb)).Single();
        var begun = new XfixWriteSession { Id = "20991231-000000-abcd", When = old.When, Port = old.Port, Title = old.Title, ModDir = old.ModDir, Plugin = old.Plugin, Sha = "00", Replaces = old.Id, Unfinished = XfixWrite.Writing, Pid = int.MaxValue };
        Json.Write(XfixWrite.FileOf(State(sb), begun.Id), begun);
        var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
            Steps = [new() { Kind = "xfix", Title = old.Title, ModDir = old.ModDir, Plugin = old.Plugin, Action = "rebuild", OldId = old.Id, OldSha = old.Sha }] };
        Json.Write(PatchRefresh.FileOf(State(sb), s.Id), s);
        File.AppendAllText(file, "x");
        var mine = File.ReadAllBytes(file);
        var (code, text) = Patches(sb, "undo", s.Id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("was changed since the refresh began", text, "why it stays");
        Assert.True(mine.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "untouched");
        Assert.Equal("changed by you", One(sb).State, "and seen as the player's");
        Assert.Equal(0, Patches(sb, "refresh").Code, "nothing is blocked");
    });

    [Test]
    public static void The_undo_of_a_stop_says_where_a_begun_patch_went() => Night(() =>
    {
        void Check(Sandbox sb, string id, string plugin)
        {
            Stopped(sb, id, NotNoted);
            File.AppendAllText(plugin, "my edit");
            var (code, text) = Patches(sb, "undo", id, "--apply");
            Assert.Equal(0, code, text);
            var kept = System.Text.RegularExpressions.Regex.Match(text, "had begun is in (.+), in case").Groups[1].Value;
            Assert.True(kept != "", text);
            Assert.True(File.ReadAllText(Path.Combine(kept, Path.GetFileName(plugin))).EndsWith("my edit", StringComparison.Ordinal), "the edit is there");
        }
        using (var sb = List(Gear))
        {
            NpcMod(sb, bandit: "BanditTwo");
            var id = Refresh(sb);
            // stopped while the writer was at it: a finished one that was edited is left where it is
            var begun = XfixWrite.Changes(State(sb)).Single(x => x.Outcome == null);
            (begun.Unfinished, begun.Pid) = (XfixWrite.Writing, int.MaxValue);
            Json.Write(XfixWrite.FileOf(State(sb), begun.Id), begun);
            Check(sb, id, Patch(sb, "Gear"));
        }
        using (var sb = List())
        {
            var (house, made) = LinkFixed(sb);
            house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
            var id = Refresh(sb);
            var begun = LinkFix.Changes(State(sb)).Single(x => x.Outcome == null);
            (begun.Writing, begun.Sha) = (int.MaxValue, null);
            Json.Write(LinkFix.FileOf(State(sb), begun.Id), begun);
            Check(sb, id, Path.Combine(made.ModDir, made.Plugin));
        }
        using (var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", [])))
        {
            File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("TWO [ITM]"));
            var id = Refresh(sb);
            Check(sb, id, Path.Combine(Json.Read<PatchRefreshSession>(PatchRefresh.FileOf(State(sb), id))!.Steps[0].ModDir, "Old.esp"));
        }
    });

    [Test]
    public static void A_link_fix_the_player_made_after_the_stop_is_not_the_refreshs() => Night(() =>
    {
        foreach (var same in new[] { true, false })
        {
            using var sb = List();
            var (_, made) = LinkFixed(sb);
            var ws = Workspace.Open(sb.Ws);
            LinkFix.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "linkfix"), Ledger.FileFor(ws.Root), made.Id, new HashSet<string>(), "user", DateTime.Now);
            var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
                Steps = [new() { Kind = "link", Title = "Link fix", ModDir = made.ModDir, Plugin = made.Plugin, Action = "rebuild", OldId = made.Id, OldSha = made.Sha! }] };
            Json.Write(PatchRefresh.FileOf(State(sb), s.Id), s);
            var (_, mine) = same ? LinkFixed(sb) : LinkFixed(sb, _ => ItmCleanTests.PluginBytes("MINE"));
            var before = Mods(sb);
            var (code, text) = Patches(sb, "undo", s.Id, "--apply");
            Assert.Equal(0, code, text);
            Assert.Equal(before, Mods(sb), "the player's own stays");
            Assert.True(LinkFix.Changes(State(sb)).Single(x => x.Id == mine.Id).Outcome == null, "and is still on record");
            if (!same) Assert.Contains("you made this patch again since then", text, "said");
        }
    });

    [Test]
    public static void The_history_gets_what_a_stopped_refresh_could_not_write() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        Stopped(sb, id);
        var lost = Path.Combine(PatchRefresh.SessionsDir(State(sb)), "ledger-0123.tmp");
        Ledger.Append(lost, [Ledger.Make("revert", "the folder that went out before the stop", DateTime.Now, ["x"], ["00"], "test", "user", null)]);
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        Assert.Equal(1, Ledger.Read(Ledger.FileFor(sb.Ws)).Count(x => x.What.Contains("went out before the stop", StringComparison.Ordinal)), "in the history once");
        Assert.False(File.Exists(lost), "and the leftover is gone");
    });

    [Test]
    public static void A_preview_that_cannot_be_deleted_does_not_turn_a_refresh_into_a_failure() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        var preview = PatchRefresh.PreviewFile(State(sb));
        File.SetAttributes(preview, FileAttributes.ReadOnly);
        try
        {
            var (code, text) = Patches(sb, "refresh", "--apply");
            Assert.Equal(0, code, text);
            Assert.Contains("Done (refresh", text, "it was done");
        }
        finally { File.SetAttributes(preview, FileAttributes.Normal); }
        Assert.Equal("right", One(sb).State, "and it is so");
    });

    [Test]
    public static void Of_two_records_for_one_folder_the_one_whose_file_is_there_counts() => Night(() =>
    {
        using var sb = List(Gear);
        var x = XfixWrite.Changes(State(sb)).Single();
        (x.Id, x.Sha) = ("20991231-000000-abcd", "00");
        Json.Write(XfixWrite.FileOf(State(sb), x.Id), x);
        Assert.Equal("right", One(sb).State, "not the player's edit");
    });

    [Test]
    public static void A_second_mod_with_the_link_fixs_plugin_is_said_before_the_refresh() => Night(() =>
    {
        using var sb = List();
        var (house, made) = LinkFixed(sb);
        house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
        Assert.False(One(sb).Notes.Any(n => n.Contains("same name", StringComparison.Ordinal)), "no copy, no word");
        Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "My copy"));
        File.Copy(Path.Combine(made.ModDir, made.Plugin), Path.Combine(sb.Root, "mods", "My copy", made.Plugin));
        Assert.Contains("the mod 'My copy' has a plugin of the same name", string.Join(" ", One(sb).Notes), "said in time");
    });

    // ---- what must not close a stopped refresh, and what must ----

    [Test]
    public static void A_file_another_program_holds_does_not_end_the_undo() => Night(() =>
    {
        using var sb = List(Gear);
        var old = File.ReadAllBytes(Patch(sb, "Gear"));
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        Stopped(sb, id);
        var file = Patch(sb, "Gear");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var (no, why) = Patches(sb, "undo", id, "--apply");
            Assert.True(no != 0, why);
            Assert.True(PatchRefresh.Changes(State(sb)).Single().Outcome == null, "still open");
            Assert.Equal(0, Patches(sb, "changes").Code, "and the list still shows");
        }
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.True(old.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "the old one is back");
    });

    [Test]
    public static void What_the_player_can_move_away_keeps_the_undo_open() => Night(() =>
    {
        using (var sb = List(Gear))
        {
            var old = File.ReadAllBytes(Patch(sb, "Gear"));
            NpcMod(sb, bandit: "BanditTwo");
            var id = Refresh(sb);
            Stopped(sb, id);
            var more = Path.Combine(Path.GetDirectoryName(Patch(sb, "Gear"))!, "My notes.txt");
            File.WriteAllText(more, "mine");
            var (code, text) = Patches(sb, "undo", id);
            Assert.Equal(0, code, text);
            Assert.Contains("No patch from before can come back now", text, "the preview says it");
            Assert.Contains("something is in the way", text, "and why");
            (code, text) = Patches(sb, "undo", id, "--apply");
            Assert.True(code != 0, text);
            Assert.True(File.Exists(more), "untouched");
            Assert.True(PatchRefresh.Changes(State(sb)).Single().Outcome == null, "still open");
            File.Move(more, Path.Combine(sb.Root, "My notes.txt"));
            (code, text) = Patches(sb, "undo", id, "--apply");
            Assert.Equal(0, code, text);
            Assert.True(old.AsSpan().SequenceEqual(File.ReadAllBytes(Patch(sb, "Gear"))), "the old one is back");
        }
        using (var sb = List())
        {
            var (_, made) = LinkFixed(sb);
            var ws = Workspace.Open(sb.Ws);
            LinkFix.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "linkfix"), Ledger.FileFor(ws.Root), made.Id, new HashSet<string>(), "user", DateTime.Now);
            var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
                Steps = [new() { Kind = "link", Title = "Link fix", ModDir = made.ModDir, Plugin = made.Plugin, Action = "rebuild", OldId = made.Id, OldSha = made.Sha! }] };
            Json.Write(PatchRefresh.FileOf(State(sb), s.Id), s);
            Directory.CreateDirectory(made.ModDir);
            File.WriteAllText(Path.Combine(made.ModDir, "Something.txt"), "mine");
            var (code, text) = Patches(sb, "undo", s.Id, "--apply");
            Assert.True(code != 0, text);
            Assert.Contains("move that folder out", text, "what to do");
            Directory.Move(made.ModDir, Path.Combine(sb.Root, "Something"));
            (code, text) = Patches(sb, "undo", s.Id, "--apply");
            Assert.Equal(0, code, text);
            Assert.True(File.Exists(Path.Combine(made.ModDir, made.Plugin)), "the old fix is back");
        }
    });

    [Test]
    public static void A_copy_the_player_cleaned_after_the_stop_stays() => Night(() =>
    {
        using var sb = CleanedCopies(FakeClean, ("Old.esp", "ONE [ITM]", []));
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("TWO [ITM]"));
        var id = Refresh(sb);
        // the stop came while xEdit worked: the step has only what it was going to write
        Stopped(sb, id, s => { var planned = s.Steps[0].NewSha; NotNoted(s); s.Steps[0].NewSha = planned; });
        var file = Path.Combine(PatchRefresh.Changes(State(sb)).Single().Steps[0].ModDir, "Old.esp");
        File.WriteAllBytes(file, ItmCleanTests.PluginBytes("THREE"));
        var mine = File.ReadAllBytes(file);
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.True(mine.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "untouched");
        Assert.Contains("so it is yours", text, "said");
        Assert.True(PatchRefresh.Changes(State(sb)).Single().Outcome != null, "and nothing is blocked");
    });

    [Test]
    public static void A_patch_the_player_made_after_the_stop_is_not_the_begun_one() => Night(() =>
    {
        using var sb = List(Gear);
        var ws = Workspace.Open(sb.Ws);
        var old = XfixWrite.Changes(ws.StateDir).Single();
        XfixWrite.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "xfix"), Ledger.FileFor(ws.Root), old.Id, new HashSet<string>(), "user", DateTime.Now);
        var begun = new XfixWriteSession { Id = "20991231-000000-abcd", When = old.When, Port = old.Port, Title = old.Title, ModDir = old.ModDir, Plugin = old.Plugin, Sha = "00", Replaces = old.Id, Unfinished = XfixWrite.Writing, Pid = int.MaxValue };
        Json.Write(XfixWrite.FileOf(ws.StateDir, begun.Id), begun);
        var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
            Steps = [new() { Kind = "xfix", Title = old.Title, ModDir = old.ModDir, Plugin = old.Plugin, Action = "rebuild", OldId = old.Id, OldSha = "11" }] };
        Json.Write(PatchRefresh.FileOf(ws.StateDir, s.Id), s);
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] })
        {
            var r = sb.Run(["xfix", "write", Gear, .. step]);
            Assert.Equal(0, r.Code, "written by the player");
        }
        var before = Mods(sb);
        var (code, text) = Patches(sb, "undo", s.Id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Equal(before, Mods(sb), "the player's own stays");
        Assert.Contains("you made this patch again since then", text, "said");
    });

    [Test]
    public static void An_undo_that_could_not_move_the_folder_still_looks_for_edits_later() => Night(() =>
    {
        using var sb = List(Gear);
        var ws = Workspace.Open(sb.Ws);
        var old = XfixWrite.Changes(ws.StateDir).Single();
        var file = Patch(sb, "Gear");
        var kept = Path.Combine(ws.BackupsDir, "xfix");
        void Undo() => XfixWrite.Undo(ws.StateDir, kept, Ledger.FileFor(ws.Root), old.Id, new HashSet<string>(), "user", DateTime.Now);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failed = false;
            try { Undo(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed = true; }
            Assert.True(failed, "the folder cannot move while a file in it is open");
        }
        Assert.True(XfixWrite.Changes(ws.StateDir).Single() is { Unfinished: null, Kept: null }, "not marked as begun");
        // killed between the mark and the move: the undo of the refresh takes the mark away
        Json.Write(XfixWrite.FileOf(ws.StateDir, old.Id), Marked());
        var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
            Steps = [new() { Kind = "xfix", Title = old.Title, ModDir = old.ModDir, Plugin = old.Plugin, Action = "remove", OldId = old.Id, OldSha = old.Sha }] };
        Json.Write(PatchRefresh.FileOf(ws.StateDir, s.Id), s);
        var (code, text) = Patches(sb, "undo", s.Id, "--apply");
        Assert.Equal(0, code, text);
        File.AppendAllText(file, "my edit");
        Assert.False(XfixWrite.Undoable(XfixWrite.Changes(ws.StateDir).Single(), ws.StateDir).Ok, "the edit is seen");

        XfixWriteSession Marked()
        {
            var x = XfixWrite.Changes(ws.StateDir).Single();
            (x.Unfinished, x.Kept, x.Pid) = (XfixWrite.Undoing, Path.Combine(kept, x.Id, Path.GetFileName(x.ModDir)), int.MaxValue);
            return x;
        }
    });

    [Test]
    public static void Where_a_begun_patch_went_is_known_after_a_second_stop_too() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        var was = PatchRefresh.Changes(State(sb)).Single().Steps[0];
        var kept = Path.Combine(XfixWrite.Changes(State(sb)).Single(x => x.Id == was.OldId).Kept!, was.Plugin);
        Stopped(sb, id, NotNoted);
        var begun = XfixWrite.Changes(State(sb)).Single(x => x.Id == was.NewId);
        (begun.Unfinished, begun.Pid) = (XfixWrite.Writing, int.MaxValue);
        Json.Write(XfixWrite.FileOf(State(sb), begun.Id), begun);
        File.AppendAllText(Patch(sb, "Gear"), "my edit");
        // the new one goes out, the old one cannot come in
        using (File.Open(kept, FileMode.Open, FileAccess.Read, FileShare.Read)) { var (no, why) = Patches(sb, "undo", id, "--apply"); Assert.True(no != 0, "stopped between the two: " + why); }
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        var went = System.Text.RegularExpressions.Regex.Match(text, "had begun is in (.+), in case").Groups[1].Value;
        Assert.True(went != "" && File.ReadAllText(Path.Combine(went, was.Plugin)).EndsWith("my edit", StringComparison.Ordinal), text);
    });

    [Test]
    public static void A_stopped_refresh_of_another_MO2_folder_can_be_closed() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var before = Mods(sb);
        var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
            Steps = [new() { Kind = "xfix", Title = "Gear", ModDir = @"C:\Another MO2\mods\Concord - Gear", Plugin = "Gear.esp", Action = "rebuild", OldId = "x", OldSha = "00" }] };
        Json.Write(PatchRefresh.FileOf(State(sb), s.Id), s);
        // the notes lie in the MO2 folder itself: that way Concord knows which one they came along with
        var ws = Path.Combine(sb.Root, "Concord", "ws");
        Directory.CreateDirectory(Path.GetDirectoryName(ws)!);
        Directory.Move(sb.Ws, ws);
        var (code, text) = PatchesAt(ws, "undo", s.Id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("another MO2 folder", text, "why");
        Assert.Equal(before, Mods(sb), "nothing touched");
        Assert.Equal(0, PatchesAt(ws, "refresh").Code, "and a new check runs");
    });

    // ---- a kill at the worst moment, and what the player did next ----

    [Test]
    public static void An_edit_after_an_undo_was_killed_before_the_move_is_not_taken() => Night(() =>
    {
        using var sb = List(Gear);
        var ws = Workspace.Open(sb.Ws);
        var kept = Path.Combine(ws.BackupsDir, "xfix");
        void Mark(string unfinished)
        {
            var x = XfixWrite.Changes(ws.StateDir).Single();
            (x.Unfinished, x.Kept, x.Pid) = (unfinished, Path.Combine(kept, x.Id, Path.GetFileName(x.ModDir)), int.MaxValue);
            Json.Write(XfixWrite.FileOf(ws.StateDir, x.Id), x);
        }
        XfixWriteSession Undo() => XfixWrite.Undo(ws.StateDir, kept, Ledger.FileFor(ws.Root), XfixWrite.Changes(ws.StateDir).Single().Id, new HashSet<string>(), "user", DateTime.Now);
        var file = Patch(sb, "Gear");
        Mark(XfixWrite.Undoing);
        File.AppendAllText(file, "my edit");
        var (ok, why) = XfixWrite.Undoable(XfixWrite.Changes(ws.StateDir).Single(), ws.StateDir);
        Assert.False(ok, "the edit is seen");
        Assert.Contains("has changed since it was written", why, "and said");
        var refused = false;
        try { Undo(); }
        catch (InvalidOperationException) { refused = true; }
        Assert.True(refused, "and it stays");
        Assert.True(File.Exists(file), "in its place");
        // stopped before the last mark: the edit is seen as well
        Mark(XfixWrite.Writing);
        Assert.False(XfixWrite.Undoable(XfixWrite.Changes(ws.StateDir).Single(), ws.StateDir).Ok, "seen after a stopped write too");
        // one without its plugin has no edit to look for: it goes, and a second stop after the move is known too
        File.Move(file, Path.Combine(sb.Root, "mine.esp"));
        Undo();
        Assert.False(File.Exists(file), "out");
        Mark(XfixWrite.Writing);
        var half = XfixWrite.Changes(ws.StateDir).Single();
        half.Outcome = null;
        Json.Write(XfixWrite.FileOf(ws.StateDir, half.Id), half);
        Assert.Contains("while it took back", XfixWrite.HalfDone(half) ?? "", "seen");
        Assert.True(Undo().Outcome != null, "and closed");
    });

    [Test]
    public static void A_copy_of_a_link_fix_under_another_name_is_the_players() => Night(() =>
    {
        using var sb = List();
        var (_, made) = LinkFixed(sb);
        var ws = Workspace.Open(sb.Ws);
        LinkFix.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "linkfix"), Ledger.FileFor(ws.Root), made.Id, new HashSet<string>(), "user", DateTime.Now);
        // stopped before houseCARL had written the new one
        var begun = new LinkFixSession { Id = "20991231-000000-abcd", When = made.When, ModDir = made.ModDir, Plugin = made.Plugin, Replaces = made.Id, Writing = int.MaxValue };
        Json.Write(LinkFix.FileOf(ws.StateDir, begun.Id), begun);
        var s = new PatchRefreshSession { Id = "20991231-000000-dcba", When = "2099-12-31T00:00:00.000", Pid = int.MaxValue,
            Steps = [new() { Kind = "link", Title = "Link fix", ModDir = made.ModDir, Plugin = made.Plugin, Action = "rebuild", OldId = made.Id, OldSha = made.Sha! }] };
        Json.Write(PatchRefresh.FileOf(State(sb), s.Id), s);
        sb.Write($"mods/My own copy/{made.Plugin}", "mine");
        var (code, text) = Patches(sb, "undo", s.Id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(sb.Root, "mods", "My own copy", made.Plugin)), "untouched");
        Assert.True(File.Exists(Path.Combine(made.ModDir, made.Plugin)), "and the old fix is back");
    });

    [Test]
    public static void A_copy_xEdit_made_otherwise_than_in_the_preview_is_known_as_Concords() => Night(() =>
    {
        var other = false;
        string folder = "";
        using var sb = CleanedCopies(r =>
        {
            var run = FakeClean(r);
            if (other && !Directory.Exists(folder)) File.AppendAllText(r.Copy, "other");
            return run;
        }, ("Old.esp", "ONE [ITM]", []));
        folder = Path.Combine(sb.Root, "mods", ItmClean.FolderName("Old.esp"));
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", "Old.esp"), ItmCleanTests.PluginBytes("TWO [ITM]"));
        var before = Mods(sb);
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        var planned = Json.Read<PatchReport>(PatchRefresh.PreviewFile(State(sb)))!.Patches.Single().NewSha;
        other = true;
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.True(code != 0 && text.Contains("xEdit did not give the same file"), text);
        Assert.Equal(before, Mods(sb), "all as before");
        var step = PatchRefresh.Changes(State(sb)).Single().Steps.Single();
        Assert.True(step.NewSha != planned, "the record has the file that was there, not the one of the preview");
        Assert.True(Directory.GetFiles(PatchesPlaces(sb).ItmKept, "Old.esp", SearchOption.AllDirectories).Any(f => Ledger.Sha256(f) == step.NewSha), "which is in the backups");
    });

    private static PatchPlaces PatchesPlaces(Sandbox sb) { var ws = Workspace.Open(sb.Ws); return new(ws.StateDir, ws.BackupsDir, Ledger.FileFor(ws.Root)); }

    [Test]
    public static void An_old_record_of_the_same_folder_is_not_a_patch_made_since() => Night(() =>
    {
        using var sb = List(Gear);
        var real = XfixWrite.Changes(State(sb)).Single();
        // deleted by hand once and written anew: its first record is still there
        var stale = Json.Read<XfixWriteSession>(XfixWrite.FileOf(State(sb), real.Id))!;
        (stale.Id, stale.When, stale.Sha) = ("20200101-000000-aaaa", "2020-01-01T00:00:00.000", new string('0', 64));
        Json.Write(XfixWrite.FileOf(State(sb), stale.Id), stale);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        // killed in the undo of it, with the old one back in its place and its record not written yet
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        var back = XfixWrite.Changes(State(sb)).Single(x => x.Id == real.Id);
        (back.Outcome, back.Kept) = ("undone 2026-12-24T00:00:00", Path.Combine(sb.Root, "nowhere"));
        Json.Write(XfixWrite.FileOf(State(sb), back.Id), back);
        var s = PatchRefresh.Changes(State(sb)).Single();
        (s.Outcome, s.Pid, s.Steps[0].Undone) = (null, int.MaxValue, false);
        Json.Write(PatchRefresh.FileOf(State(sb), s.Id), s);
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.True(XfixWrite.Changes(State(sb)).Single(x => x.Id == real.Id).Outcome == null, "its record says it is there");
        Assert.Equal("source changed", One(sb).State, "and it is not taken for the player's edit");
    });

    [Test]
    public static void The_window_writes_only_the_check_it_showed() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        string Key() => Json.Read<PatchReport>(PatchRefresh.PreviewFile(State(sb)))!.Key;
        Assert.Equal(0, Patches(sb, "refresh").Code, "the page shows this one");
        var shown = Key();
        NpcMod(sb, bandit: "BanditThree");
        Assert.Equal(0, Patches(sb, "refresh").Code, "somebody else checks again");
        Assert.True(shown.Length == 16 && Key() != shown, "another result");
        var before = Mods(sb);
        var (code, text) = Patches(sb, "refresh", "--apply", "--shown", shown);
        Assert.True(code != 0 && text.Contains("checked again since this page showed them"), text);
        Assert.Equal(before, Mods(sb), "nothing written");
        (code, text) = Patches(sb, "refresh", "--apply", "--shown", Key());
        Assert.Equal(0, code, text);
    });

    [Test]
    public static void An_undo_stopped_between_two_drives_can_be_finished() => Night(() =>
    {
        using (var sb = List(Gear))
        {
            var ws = Workspace.Open(sb.Ws);
            var x = XfixWrite.Changes(ws.StateDir).Single();
            var kept = Path.Combine(ws.BackupsDir, "xfix");
            // the whole copy is in the backups, the folder it came from not gone yet
            (x.Unfinished, x.Kept, x.Pid) = (XfixWrite.Undoing, Path.Combine(kept, x.Id, Path.GetFileName(x.ModDir)), int.MaxValue);
            Json.Write(XfixWrite.FileOf(ws.StateDir, x.Id), x);
            Directory.CreateDirectory(x.Kept);
            File.Copy(Path.Combine(x.ModDir, x.Plugin), Path.Combine(x.Kept, x.Plugin));
            Assert.True(XfixWrite.HalfDone(x) == null, "it is a patch as written");
            var u = XfixWrite.Undo(ws.StateDir, kept, Ledger.FileFor(ws.Root), x.Id, new HashSet<string>(), "user", DateTime.Now);
            Assert.True(!Directory.Exists(x.ModDir) && File.Exists(Path.Combine(u.Kept!, x.Plugin)) && File.Exists(Path.Combine(x.Kept, x.Plugin)), "out, and nothing written over");
        }
        using (var sb = List())
        {
            var (_, made) = LinkFixed(sb);
            var ws = Workspace.Open(sb.Ws);
            var kept = Path.Combine(ws.BackupsDir, "linkfix");
            sb.Write(Path.GetRelativePath(sb.Root, Path.Combine(kept, made.Id, Path.GetFileName(made.ModDir), made.Plugin)), "copy");
            LinkFix.Undo(ws.StateDir, kept, Ledger.FileFor(ws.Root), made.Id, new HashSet<string>(), "user", DateTime.Now);
            Assert.False(Directory.Exists(made.ModDir), "out");
        }
    });

    [Test]
    public static void A_stop_anywhere_between_two_drives_can_be_undone()
    {
        SafeMove.OtherDriveForTest = true;
        try
        {
            A_stop_anywhere_in_a_refresh_of_xEdits_fixes_can_be_undone();
            A_stop_anywhere_in_a_refresh_of_put_mine_back_can_be_undone();
            A_stop_anywhere_in_a_refresh_of_a_link_fix_can_be_undone();
            A_stop_anywhere_in_a_refresh_of_a_cleaned_copy_can_be_undone();
        }
        finally { SafeMove.OtherDriveForTest = false; }
    }

    [Test]
    public static void The_folder_with_the_players_edit_is_the_one_that_is_named() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        var begun = XfixWrite.Changes(State(sb)).Single(x => x.Outcome == null);
        (begun.Unfinished, begun.Pid) = (XfixWrite.Writing, int.MaxValue);
        Json.Write(XfixWrite.FileOf(State(sb), begun.Id), begun);
        Stopped(sb, id, NotNoted);
        // a stop on the way to another drive left a copy under the name the undo wants
        var copy = Path.Combine(Workspace.Open(sb.Ws).BackupsDir, "xfix", begun.Id, Path.GetFileName(begun.ModDir));
        Directory.CreateDirectory(copy);
        File.AppendAllText(Patch(sb, "Gear"), "my edit");
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("is in " + copy + " (2), in case", text, "the one with the edit");
    });

    [Test]
    public static void What_another_Concord_is_writing_is_left_alone() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            Stopped(sb, id, s => s.Pid = other.Id);
            File.SetLastWriteTimeUtc(PatchRefresh.FileOf(State(sb), id), DateTime.UtcNow);
            var before = Mods(sb);
            using (WorkspaceLock.Acquire(sb.Ws))
            {
                var (code, text) = Patches(sb, "undo", id);
                Assert.True(code != 0 && text.Contains("another Concord is changing your patches right now"), text);
                Assert.True(!Patches(sb, "changes", "--json").Text.Contains("was not finished"), "not stopped: it runs");
            }
            Assert.Equal(before, Mods(sb), "nothing moved");
            // the number belongs to another program now (after a restart): nobody is at it, so nobody has to wait
            Assert.Contains("was not finished", Patches(sb, "changes", "--json").Text, "named as stopped");
            Assert.Contains("patches undo " + id, Patches(sb, "refresh").Text, "the way out");
            var (done, said) = Patches(sb, "undo", id, "--apply");
            Assert.Equal(0, done, said);
        }
        finally { other.Kill(); other.WaitForExit(); }
    });

    [Test]
    public static void An_edit_after_a_stop_between_two_drives_stays_in_its_place() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        var (stops, edited) = (0, 0);
        SafeMove.OtherDriveForTest = true;
        try
        {
            var sha = Ledger.Sha256(Patch(sb, "Gear"));
            Stops.Each(sb.Root, () => { var (code, text) = Patches(sb, "refresh", "--apply"); Assert.Equal(0, code, text); }, n =>
            {
                stops++;
                if (PatchRefresh.Changes(State(sb)).FirstOrDefault() is not { } s) return;
                Stopped(sb, s.Id);
                var file = Path.Combine(s.Steps[0].ModDir, s.Steps[0].Plugin);
                if (s.Steps[0].Done || !File.Exists(file) || Ledger.Sha256(file) != sha) return;
                edited++;
                File.AppendAllText(file, "my edit");
                var mine = Ledger.Sha256(file);
                Assert.Contains("was changed since the refresh began", Patches(sb, "undo", s.Id).Text, $"stop {n}: the preview says it");
                var (code, text) = Patches(sb, "undo", s.Id, "--apply");
                Assert.Equal(0, code, $"stop {n}: {text}");
                Assert.True(!text.Contains("Concord had begun"), $"stop {n}: no new one was made: {text}");
                Assert.Equal(mine, Ledger.Sha256(file), $"stop {n}: the edit is in its place");
                Assert.True(XfixWrite.Changes(State(sb)).All(x => XfixWrite.HalfDone(x) == null), $"stop {n}: nothing half done");
                Assert.Equal(0, Patches(sb, "refresh").Code, $"stop {n}: checked again");
                Assert.Equal("changed by you", Json.Read<PatchReport>(PatchRefresh.PreviewFile(State(sb)))!.Patches.Single().State, $"stop {n}: named");
            });
        }
        finally { SafeMove.OtherDriveForTest = false; }
        Assert.True(edited >= 3, $"{edited} of {stops} stops with the old one still there");
    });

    [Test]
    public static void Another_folder_after_a_stop_between_two_drives_is_not_the_old_patch() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        var (seen, sha, dir) = (0, Ledger.Sha256(Patch(sb, "Gear")), Path.GetDirectoryName(Patch(sb, "Gear"))!);
        SafeMove.OtherDriveForTest = true;
        try
        {
            Stops.Each(sb.Root, () => { var (code, text) = Patches(sb, "refresh", "--apply"); Assert.Equal(0, code, text); }, n =>
            {
                if (PatchRefresh.Changes(State(sb)).FirstOrDefault() is not { } s || s.Steps[0].Done || Directory.Exists(dir)) return;
                Stopped(sb, s.Id);
                if (XfixWrite.Changes(State(sb)).All(x => x.Outcome != null || x.Kept == null || !Directory.Exists(x.Kept))) return;
                seen++;
                // the player gives the half deleted folder its name back
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "note.txt"), "mine");
                foreach (var d in SafeMove.Leftovers(dir)) File.AppendAllText(Path.Combine(d, "note.txt"), "mine");
                var left = SafeMove.Leftovers(dir).Count;
                var (code, text) = Patches(sb, "undo", s.Id, "--apply");
                Assert.True(code != 0 && text.Contains("a mod folder of that name is there again"), $"stop {n}: {text}");
                Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, "note.txt")), $"stop {n}: the folder stays");
                Directory.Move(dir, Path.Combine(sb.Root, "aside"));
                (code, text) = Patches(sb, "undo", s.Id, "--apply");
                Assert.Equal(0, code, $"stop {n}: {text}");
                Assert.Equal(sha, Ledger.Sha256(Patch(sb, "Gear")), $"stop {n}: the old one is back");
                Assert.Equal(left, text.Split("a folder the stop had left").Length - 1, $"stop {n}: what was put away is named: {text}");
                Assert.Equal(0, SafeMove.Leftovers(dir).Count, $"stop {n}: nothing left");
            });
        }
        finally { SafeMove.OtherDriveForTest = false; }
        Assert.True(seen >= 1, $"{seen} stops with the old one only in the backups");
    });

    [Test]
    public static void A_leftover_stopped_on_its_way_out_is_found_too()
    {
        using var sb = new Sandbox();
        var (g, mod) = (Guid.NewGuid().ToString("N"), Path.Combine(sb.Root, "Patch"));
        foreach (var n in new[] { $".concord-moved-{g}", $".concord-moved-{g}.concord-moved-{g}", $".concord-moved-{g}.mine", " two" }) Directory.CreateDirectory(mod + n);
        Assert.Equal(2, SafeMove.Leftovers(mod).Count, "both, and nobody else's");
    }

    [Test]
    public static void A_patch_written_over_a_stopped_undo_is_its_own() => Night(() =>
    {
        foreach (var mark in new[] { XfixWrite.Undoing, XfixWrite.Writing })
        {
            using var sb = List(Gear);
            var ws = Workspace.Open(sb.Ws);
            var a = XfixWrite.Changes(ws.StateDir).Single();
            // killed after the folder moved out
            var u = XfixWrite.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "xfix"), Ledger.FileFor(ws.Root), a.Id, new HashSet<string>(), "user", DateTime.Now);
            (u.Outcome, u.Unfinished, u.Pid) = (null, mark, int.MaxValue);
            Json.Write(XfixWrite.FileOf(ws.StateDir, u.Id), u);
            Assert.True(XfixWrite.HalfDone(u) != null, "seen");
            foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Assert.Equal(0, sb.Run(["xfix", "write", Gear, .. step]).Code, "written anew");
            var all = XfixWrite.Changes(ws.StateDir);
            Assert.True(all.All(x => XfixWrite.HalfDone(x) == null), "nothing half done");
            Assert.True(all.Single(x => x.Id == a.Id).Outcome!.StartsWith("undone", StringComparison.Ordinal), "the first is out");
            Assert.True(XfixWrite.Undoable(all.Single(x => x.Id != a.Id), ws.StateDir).Ok, "the second is there");
        }
    });

    [Test]
    public static void An_edit_of_a_link_fix_nothing_checked_is_seen() => Night(() =>
    {
        using var sb = List();
        var (_, made) = LinkFixed(sb);
        var ws = Workspace.Open(sb.Ws);
        made.Writing = int.MaxValue;
        Json.Write(LinkFix.FileOf(ws.StateDir, made.Id), made);
        Assert.Contains("nothing checked it", LinkFix.Undoable(made, ws.StateDir).Why, "as written");
        File.AppendAllText(Path.Combine(made.ModDir, made.Plugin), "my edit");
        var (ok, why) = LinkFix.Undoable(made, ws.StateDir);
        Assert.False(ok, "not taken");
        Assert.Contains("has changed since it was written", why, "said");
    });
}
