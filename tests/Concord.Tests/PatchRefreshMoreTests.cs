using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Recipes;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;
using Prog = Concord.Cli.Program;

namespace Concord.Tests;

/// <summary>"Refresh my Concord patches" for copied face files, recipe lines and plugin update mods.</summary>
public static partial class PatchRefreshTests
{
    private const string FaceMod = "Concord - FaceGen Fixes", LineMod = "Concord - Recipes", BathMod = "Concord - Plugin update Bath.esp", BathPatch = "Bath - Concord update.esp";
    private const string One1 = "013BBC", Two2 = "013BBD";

    private static string InMods(Sandbox sb, string mod, string rel) => Stops.Own(Path.Combine(sb.Root, "mods", mod, rel.Replace('/', '\\')));

    private static void Lists(Sandbox sb, string profile, string[] mods, string[] plugins)
    {
        sb.Write($"profiles/{profile}/modlist.txt", string.Concat(mods.Select(m => $"+{m}\n")));
        sb.Write($"profiles/{profile}/plugins.txt", string.Concat(plugins.Select(p => $"*{p}\n")));
        sb.Write($"profiles/{profile}/loadorder.txt", string.Concat(plugins.Select(p => p + "\n")));
    }

    /// <summary>One of Concord's records, changed by hand.</summary>
    private static void Note(string file, Action<JsonNode> change)
    {
        var node = JsonNode.Parse(File.ReadAllText(file))!;
        change(node);
        File.WriteAllText(file, node.ToJsonString());
    }

    private static string Said(PatchRow r) => $"{r.Kind} {r.State} {r.Action}";

    private static void Ok((int Code, string Text) r) => Assert.Equal(0, r.Code, r.Text);

    // ---- dark faces --------------------------------------------------------------------------------------------------------

    private static readonly string[] FaceMods = ["Face Pack", "NPC Overhaul", "Npc Mod"], FacePlugins = ["Skyrim.esm", "Overhaul.esp"];

    private static void Raw(Sandbox sb, string mod, string plugin, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(sb.Root, "mods", mod));
        File.WriteAllBytes(InMods(sb, mod, plugin), bytes);
    }

    private static void Face(Sandbox sb, string mod, string id, string text, string shape = "Hair", bool tint = true)
    {
        sb.Write($"mods/{mod}/{DarkFaceTests.Mesh("Skyrim.esm", id)}", DarkFaceTests.Head(text, shape));
        if (tint) sb.Write($"mods/{mod}/{DarkFaceTests.Tint("Skyrim.esm", id)}", text + " tint");
    }

    /// <summary>Two people whose head comes from Face Pack and whose skin comes from NPC Overhaul, repaired by Concord.</summary>
    private static Sandbox Faces(bool repaired = true)
    {
        var sb = new Sandbox(new Dictionary<string, string> { ["mods/Face Pack/readme.txt"] = "x" });
        Raw(sb, "Npc Mod", "Skyrim.esm", DarkFaceTests.FacePlugin(null, ["Hair"], One1, Two2));
        Raw(sb, "NPC Overhaul", "Overhaul.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["Hair"], One1, Two2));
        foreach (var id in new[] { One1, Two2 })
        {
            Face(sb, "NPC Overhaul", id, "overhaul " + id);
            Face(sb, "Face Pack", id, "pack " + id, tint: false);
        }
        Lists(sb, "Test", FaceMods, FacePlugins);
        Json.Write(Path.Combine(sb.Ws, "cache", "housecarl", "hc_check_store_facegen.json"), new HcCheck.FaceStore("s", [], [], [.. new[] { One1, Two2 }.Select(id =>
            DarkFaceTests.Row("split_bake", id + ":Skyrim.esm", "Npc" + id, "overhaul.esp", "Face Pack (loose)", "NPC Overhaul (loose)", "Re-place BOTH halves from one source."))]));
        if (!repaired) return sb;
        Ok(sb.Run("darkface", "plan"));
        Ok(sb.Run("darkface", "apply"));
        Lists(sb, "Test", [FaceMod, .. FaceMods], FacePlugins);
        return sb;
    }

    private static string Copy(Sandbox sb, string id) => InMods(sb, FaceMod, DarkFaceTests.Mesh("Skyrim.esm", id));

    private static bool SameFile(string a, string b) => File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    [Test]
    public static void A_copied_face_is_copied_again_when_its_mod_has_other_files() => Night(() =>
    {
        using var sb = Faces();
        var row = One(sb);
        Assert.Equal("face right none", Said(row), row.Why);
        Face(sb, "Face Pack", One1, "pack, new", tint: false);
        Assert.Equal("right", One(sb).State, "the mod it was not copied from may change");
        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        row = One(sb);
        Assert.Equal("face source changed rebuild", Said(row), row.Why);
        Assert.Contains("NPC Overhaul", row.Why, "which mod");
        Assert.Contains(One1, string.Join(" ", row.Items), "whose face");
        Assert.False(string.Join(" ", row.Items).Contains(Two2), "the other one stays");

        var (before, entries, other) = (Mods(sb), Entries(sb), File.GetLastWriteTimeUtc(Copy(sb, Two2)));
        var id = Refresh(sb);
        Assert.True(SameFile(InMods(sb, "NPC Overhaul", DarkFaceTests.Mesh("Skyrim.esm", One1)), Copy(sb, One1)), "the new head");
        Assert.True(SameFile(InMods(sb, "NPC Overhaul", DarkFaceTests.Tint("Skyrim.esm", One1)), InMods(sb, FaceMod, DarkFaceTests.Tint("Skyrim.esm", One1))), "with its skin");
        Assert.Equal(other, File.GetLastWriteTimeUtc(Copy(sb, Two2)), "the other person's file is not touched");
        Assert.Equal(entries + 1, Entries(sb), "one line in the history");
        Assert.Equal("face right none", Said(One(sb)), "right again");

        Ok(Patches(sb, "undo", id));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "undone");
        Assert.Equal("face source changed rebuild", Said(One(sb)), "and known as before");
        Refresh(sb);
        Ok(sb.Run("darkface", "undo"));
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", FaceMod)), "the undo of the repair itself still takes the new files out");
    });

    [Test]
    public static void A_copied_face_comes_from_another_mod_when_its_own_no_longer_fits() => Night(() =>
    {
        using var sb = Faces();
        // the overhaul gives this person another head: its face files are those of the old one
        Raw(sb, "NPC Overhaul", "Overhaul.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["Beard"], One1, Two2));
        var row = One(sb);
        Assert.Equal("face source changed none", Said(row), row.Why);
        Assert.Contains("no mod that is on", row.Why, "nobody has it");
        Assert.True(row.Blocked != null, "what to do");
        var before = Mods(sb);
        Patches(sb, "refresh");
        Patches(sb, "refresh", "--apply");
        Assert.Equal(before, Mods(sb), "the old copy stays");

        foreach (var id in new[] { One1, Two2 }) Face(sb, "Beards", id, "beard " + id, "Beard");
        Lists(sb, "Test", [FaceMod, "Face Pack", "Beards", "NPC Overhaul", "Npc Mod"], FacePlugins);
        row = One(sb);
        Assert.Equal("face source changed rebuild", Said(row), row.Why);
        Assert.Contains("Beards", row.Why, "the mod that fits");
        Refresh(sb);
        Assert.True(SameFile(InMods(sb, "Beards", DarkFaceTests.Mesh("Skyrim.esm", Two2)), Copy(sb, Two2)), "from the mod that fits");
        Assert.Equal("right", One(sb).State, "right again");
    });

    [Test]
    public static void A_copied_face_goes_when_the_mods_fit_by_themselves() => Night(() =>
    {
        using var sb = Faces();
        // one of the two first
        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        var row = One(sb);
        Assert.Equal("face source changed rebuild", Said(row), row.Why);
        Refresh(sb);
        Assert.False(File.Exists(Copy(sb, One1)), "the copy nobody needs is out");
        Assert.True(File.Exists(Copy(sb, Two2)), "the other one stays");
        Assert.Equal("right", One(sb).State, One(sb).Why);

        Lists(sb, "Test", [FaceMod, "NPC Overhaul", "Npc Mod"], FacePlugins);
        row = One(sb);
        Assert.Equal("face no longer needed remove", Said(row), row.Why);
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", FaceMod)), "the folder is gone");
        Assert.Equal(0, Rows(sb).Count, "no patch is left");
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "undone");
        Assert.Equal("face no longer needed remove", Said(One(sb)), "known as before");
        Ok(sb.Run("darkface", "undo"));
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", FaceMod)), "and its own undo works");
    });

    [Test]
    public static void Faces_the_player_changed_or_Concord_cannot_judge_stay() => Night(() =>
    {
        using var sb = Faces();
        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        void Stays(string said, string why, string what)
        {
            var (row, before) = (One(sb), Mods(sb));
            Assert.Equal(said, Said(row), $"{what}: {row.Why}");
            Assert.Contains(why, row.Why, what);
            Patches(sb, "refresh");
            Patches(sb, "refresh", "--apply");
            Assert.Equal(before, Mods(sb), what + ": left alone");
        }
        var kept = File.ReadAllBytes(Copy(sb, Two2));
        File.WriteAllText(Copy(sb, Two2), "mine");
        Stays("face changed by you none", "is not the file Concord wrote", "edited");
        File.Delete(Copy(sb, Two2));
        Stays("face changed by you none", "is not in the folder any more", "taken out");
        File.WriteAllBytes(Copy(sb, Two2), kept);
        sb.Write($"mods/{FaceMod}/textures/mine.dds", "mine");
        Stays("face changed by you none", "Concord did not write", "another file in it");
        File.Delete(InMods(sb, FaceMod, "textures/mine.dds"));

        Lists(sb, "Test", [FaceMod, "Gone Mod", .. FaceMods], FacePlugins);
        Stays("face not checked none", "'Gone Mod' is on in MO2, but its folder is not there", "a mod without its folder");
        Lists(sb, "Test", [FaceMod, .. FaceMods], [.. FacePlugins, "Lost.esp"]);
        Stays("face not checked none", "Lost.esp", "a plugin without its file");
        Lists(sb, "Test", ["Face Pack", FaceMod, "NPC Overhaul", "Npc Mod"], FacePlugins);
        Stays("face source changed none", "wins over Concord's copy", "another mod on top");
        Lists(sb, "Test", [FaceMod, .. FaceMods], FacePlugins);
        File.WriteAllText(InMods(sb, "NPC Overhaul", DarkFaceTests.Mesh("Skyrim.esm", One1)), "no head at all");
        Stays("face not checked none", "could not be read", "a head that cannot be read");
        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        Assert.Equal("face source changed rebuild", Said(One(sb)), "all in order again");
        Renamed(sb, FaceMod, "My faces", "face");
        Assert.Equal("face source changed rebuild", Said(One(sb)), "named back");
    });

    [Test]
    public static void Two_repairs_in_one_face_folder_are_one_patch() => Night(() =>
    {
        using var sb = Faces();
        // an older apply that holds the first person, a newer one with the second
        var dir = Path.Combine(sb.Ws, "state", "darkface", "journal");
        var file = Directory.GetFiles(dir, "*.json").Single();
        var (a, b) = (Json.Read<FaceJournal>(file)!, Json.Read<FaceJournal>(file)!);
        a.Files.RemoveAll(f => f.Rel.Contains(Two2, StringComparison.OrdinalIgnoreCase));
        b.Files.RemoveAll(f => f.Rel.Contains(One1, StringComparison.OrdinalIgnoreCase));
        Json.Write(file, a);
        var later = "9" + b.Stamp[1..];
        Json.Write(Path.Combine(dir, later + ".json"), b with { Stamp = later, CreatedDir = false, CreatedMeta = false });
        Assert.Equal("face right none", Said(One(sb)), One(sb).Why);

        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        Face(sb, "NPC Overhaul", Two2, "overhaul, new");
        Assert.Equal("face source changed rebuild", Said(One(sb)), One(sb).Why);
        Refresh(sb);
        Assert.Equal("face right none", Said(One(sb)), One(sb).Why);
        Ok(sb.Run("darkface", "undo"));
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", FaceMod)), "the last apply takes the folder with it");
        Assert.Equal(0, Rows(sb).Count, "nothing is left");
    });

    [Test]
    public static void A_face_folder_of_two_profiles_changes_only_when_both_need_the_same() => Night(() =>
    {
        using var sb = Faces();
        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        Lists(sb, "Other", [FaceMod, .. FaceMods], FacePlugins);
        var row = One(sb);
        Assert.Equal("face source changed rebuild", Said(row), row.Why + row.Blocked);
        Assert.Equal("Other", string.Join(",", row.OtherProfiles), "it says whose it is too");
        // there another mod with a pair of its own decides
        Raw(sb, "Beards", "Beards.esp", DarkFaceTests.FacePlugin("Skyrim.esm", ["Beard"], One1, Two2));
        foreach (var id in new[] { One1, Two2 }) Face(sb, "Beards", id, "beard " + id, "Beard");
        Lists(sb, "Other", [FaceMod, "Face Pack", "Beards", "NPC Overhaul", "Npc Mod"], [.. FacePlugins, "Beards.esp"]);
        row = One(sb);
        Assert.Equal("face source changed none", Said(row), row.Why);
        Assert.Contains("'Other'", row.Blocked ?? "", "why");
        Lists(sb, "Other", [FaceMod, .. FaceMods], FacePlugins);
        Lists(sb, "Test", [FaceMod, "NPC Overhaul", "Npc Mod"], FacePlugins);
        row = One(sb);
        Assert.Equal("face no longer needed none", Said(row), "never taken from another profile");
        Lists(sb, "Other", [FaceMod, "NPC Overhaul", "Npc Mod"], FacePlugins);
        Assert.Equal("face no longer needed none", Said(One(sb)), "not even when neither needs it");
        Lists(sb, "Test", FaceMods, FacePlugins);
        Assert.Equal("face not checked none", Said(One(sb)), "only the other profile uses it");
    });

    [Test]
    public static void A_stop_or_a_full_disk_anywhere_in_a_refresh_of_faces_can_be_undone() => Night(() =>
    {
        using (var sb = Faces())
        {
            Face(sb, "NPC Overhaul", One1, "overhaul, new");
            File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", Two2)));
            FullDisk(sb, "faces");
            RefreshAndUndo(sb, "faces");
        }
        using (var sb = Faces())
        {
            Lists(sb, "Test", [FaceMod, "NPC Overhaul", "Npc Mod"], FacePlugins);
            RefreshAndUndo(sb, "faces taken out");
        }
    });

    // ---- recipe lines ------------------------------------------------------------------------------------------------------

    private static readonly string[] LineMods = ["SPID", "KID", "SkyPatcher", "Bathtubs", "Npc Mod"], LinePlugins = ["Skyrim.esm", "X.esp"];
    private const string Spid = "Concord_Bath_Tubs_DISTR.ini";

    private static void WithTools(Action act)
    {
        var keep = RecipeWriter.FileVersion;
        RecipeWriter.FileVersion = p => Path.GetFileName(p) switch
        {
            "po3_SpellPerkItemDistributor.dll" => "7.3.0", "po3_KeywordItemDistributor.dll" => "4.1.0", "SkyPatcher.dll" => "8.0.1", _ => null,
        };
        try { Night(act); }
        finally { RecipeWriter.FileVersion = keep; }
    }

    private static Sandbox Lines()
    {
        var sb = new Sandbox();
        RecipeTests.Tools(sb);
        NpcMod(sb);
        new EspBuilder().Master("Skyrim.esm").Save(Path.Combine(sb.Root, "mods", "Bathtubs"), "X.esp");
        Lists(sb, "Test", LineMods, LinePlugins);
        sb.Write("bath.json", RecipeTests.ThreeTools);
        Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "bath.json")));
        Ok(sb.Run("recipe", "apply"));
        Lists(sb, "Test", [LineMod, .. LineMods], LinePlugins);
        return sb;
    }

    private static string RecipeNote(Sandbox sb) => Directory.GetFiles(Path.Combine(sb.Ws, "state", "recipes", "journal"), "*.json").Single();

    /// <summary>The file and Concord's note of it as an older Concord, or another version of SPID, would have made them.</summary>
    private static void OtherLines(Sandbox sb)
    {
        var file = InMods(sb, LineMod, Spid);
        File.WriteAllText(file, File.ReadAllText(file).Replace("BanditFaction", "WolfFaction", StringComparison.Ordinal));
        Note(RecipeNote(sb), n =>
        {
            foreach (var f in Fields(n, "files")!.AsArray())
                if (((string)Fields(f!, "rel")!).EndsWith(Spid, StringComparison.OrdinalIgnoreCase)) f![Name(f, "hash")] = Ledger.Sha256(file);
        });
    }

    private static string Name(JsonNode n, string like) => n.AsObject().Select(p => p.Key).First(k => k.Equals(like, StringComparison.OrdinalIgnoreCase));
    private static JsonNode? Fields(JsonNode n, string like) => n[Name(n, like)];
    private static void Forget(JsonNode n, string like)
    {
        n.AsObject().Remove(Name(n, like));
    }

    [Test]
    public static void Recipe_lines_are_written_again_from_the_recipe_they_were_made_from() => WithTools(() =>
    {
        using var sb = Lines();
        // the player's own recipe file is not needed any more
        File.Delete(Path.Combine(sb.Root, "bath.json"));
        Assert.Equal("recipe right none", Said(One(sb)), One(sb).Why);
        var asMade = Mods(sb);
        OtherLines(sb);
        var row = One(sb);
        Assert.Equal("recipe source changed rebuild", Said(row), row.Why);
        Assert.Contains("BanditFaction", string.Join("\n", row.Items), "the lines that change");
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.Equal(asMade, Mods(sb), "the lines the recipe gives");
        Assert.Equal("recipe right none", Said(One(sb)), "right again");
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "undone");
        Assert.Equal("recipe source changed rebuild", Said(One(sb)), "known as before");
        Refresh(sb);
        Ok(sb.Run("recipe", "undo", Path.GetFileNameWithoutExtension(RecipeNote(sb)), "--apply"));
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", LineMod)), "the recipe's own undo takes the new files out");
        Assert.Equal(0, Rows(sb).Count, "no patch is left");
    });

    [Test]
    public static void Recipe_lines_stay_when_a_mod_they_need_is_off_or_the_player_changed_them() => WithTools(() =>
    {
        using var sb = Lines();
        void Stays(string said, string why, string what)
        {
            var (row, before) = (One(sb), Mods(sb));
            Assert.Equal(said, Said(row), $"{what}: {row.Why}");
            Assert.Contains(why, row.Why, what);
            Patches(sb, "refresh");
            Patches(sb, "refresh", "--apply");
            Assert.Equal(before, Mods(sb), what + ": left alone");
        }
        Lists(sb, "Test", [LineMod, .. LineMods], ["Skyrim.esm"]);
        Stays("recipe source changed none", "X.esp", "its plugin is off");
        Lists(sb, "Test", [LineMod, "KID", "SkyPatcher", "Bathtubs", "Npc Mod"], LinePlugins);
        Stays("recipe source changed none", "SPID", "SPID is gone");
        Lists(sb, "Test", [LineMod, .. LineMods], LinePlugins);
        OtherLines(sb);
        var kept = File.ReadAllText(InMods(sb, LineMod, Spid));
        File.AppendAllText(InMods(sb, LineMod, Spid), "Keyword = Mine|NONE\n");
        Stays("recipe changed by you none", Spid, "a line of the player's own");
        File.WriteAllText(InMods(sb, LineMod, Spid), kept);
        sb.Write($"mods/{LineMod}/Mine_DISTR.ini", "Keyword = Mine|NONE\n");
        Stays("recipe changed by you none", "Mine_DISTR.ini", "a file of the player's own");
        File.Delete(InMods(sb, LineMod, "Mine_DISTR.ini"));
        Assert.Equal("recipe source changed rebuild", Said(One(sb)), "all in order again");
        Renamed(sb, LineMod, "My lines", "recipe");
        Assert.Equal("recipe source changed rebuild", Said(One(sb)), "named back");
    });

    [Test]
    public static void Recipe_lines_from_before_the_note_are_checked_as_far_as_Concord_can_tell() => WithTools(() =>
    {
        using var sb = Lines();
        Note(RecipeNote(sb), n => Forget(n, "spec_text"));
        Assert.Equal("recipe not checked none", Said(One(sb)), "an apply takes its plan away");
        Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "bath.json")));
        Assert.Equal("recipe right none", Said(One(sb)), "a new preview names the recipe file, and it gives these very lines: " + One(sb).Why);
        sb.Write("bath.json", RecipeTests.ThreeTools.Replace("BanditFaction", "WolfFaction", StringComparison.Ordinal));
        var row = One(sb);
        Assert.Equal("recipe not checked none", Said(row), "another recipe since: " + row.Why);
        Assert.Contains("did not keep the recipe file", row.Why, "why");
        Assert.True(row.Blocked != null, "what to do");
        Lists(sb, "Test", [LineMod, .. LineMods], ["Skyrim.esm"]);
        row = One(sb);
        Assert.Equal("recipe source changed none", Said(row), "a plugin its lines name is off");
        Assert.Contains("X.esp", row.Why, "which");
        Lists(sb, "Test", [LineMod, "SPID", "KID", "Bathtubs", "Npc Mod"], LinePlugins);
        Assert.Contains("SkyPatcher is not installed any more", One(sb).Why, "its tool is gone");
    });

    [Test]
    public static void Recipe_lines_of_two_profiles_change_only_when_both_get_the_same() => WithTools(() =>
    {
        using var sb = Lines();
        OtherLines(sb);
        Lists(sb, "Other", [LineMod, .. LineMods], LinePlugins);
        Assert.Equal("recipe source changed rebuild", Said(One(sb)), One(sb).Blocked);
        Lists(sb, "Other", [LineMod, .. LineMods], ["Skyrim.esm"]);
        var row = One(sb);
        Assert.Equal("recipe source changed none", Said(row), row.Why);
        Assert.Contains("'Other'", row.Blocked ?? "", "why");
    });

    [Test]
    public static void A_stop_or_a_full_disk_anywhere_in_a_refresh_of_lines_can_be_undone() => WithTools(() =>
    {
        using var sb = Lines();
        OtherLines(sb);
        FullDisk(sb, "lines");
        RefreshAndUndo(sb, "lines");
    });

    // ---- plugin updates ----------------------------------------------------------------------------------------------------

    private static readonly string[] BathMods = ["Bath Mod", "Npc Mod"], BathPlugins = ["Skyrim.esm", "Bath.esp"];

    private static byte[] Bath(uint first, string text, string towel = "Towel", string[]? added = null)
    {
        var id = 0x01000000 | first;
        return PluginUpdateTests.Plugin(["Skyrim.esm"], first + 0x100, false,
        [
            PluginUpdateTests.Misc(id, "Towel", towel),
            new PluginUpdateTests.R("MESG", id + 1, [PluginUpdateTests.Sub("EDID", PluginUpdateTests.Z("Confirm")), PluginUpdateTests.Sub("DESC", PluginUpdateTests.Z(text))]),
            .. (added ?? []).Select((a, i) => PluginUpdateTests.Misc(id + 0x10 + (uint)i, a, a)),
        ]);
    }

    private static string Up(Sandbox sb, string v) => Path.Combine(sb.Root, "downloads", v, "Bath.esp");

    private static void NewVersion(Sandbox sb, string text, params string[] added) => File.WriteAllBytes(Up(sb, "v2"), Bath(0x9DF1, text, added: added));

    /// <summary>Our own Bath.esp with other record numbers, and Concord's patch that brings the author's new version to it.</summary>
    private static Sandbox Bathing()
    {
        var sb = new Sandbox(new Dictionary<string, string> { ["mods/Bath Mod/readme.txt"] = "x", ["downloads/v1/x.txt"] = "x", ["downloads/v2/x.txt"] = "x" });
        NpcMod(sb);
        File.WriteAllBytes(Up(sb, "v1"), Bath(0x9DF1, "Old text"));
        NewVersion(sb, "New text", "Soap");
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "Old text"));
        sb.Write("downloads/map.csv", "old_id,new_id,type,editorid\n009DF1,000800,MISC,Towel\n009DF2,000801,MESG,Confirm\n");
        Lists(sb, "Test", BathMods, BathPlugins);
        Prog.PluginUpdateRunning = () => new HashSet<string>();
        Ok(sb.Run("plugin", "write", "Bath.esp", Up(sb, "v2"), "--old", Up(sb, "v1"), "--map", Path.Combine(sb.Root, "downloads", "map.csv"), "--yes"));
        Lists(sb, "Test", [BathMod, .. BathMods], [.. BathPlugins, BathPatch]);
        return sb;
    }

    private static PuSession Bathed(Sandbox sb) => PluginUpdateApply.Changes(State(sb)).Single();

    private static uint SoapId(Sandbox sb) => PuPlugin.Read(InMods(sb, BathMod, BathPatch)).Records.Single(r => r.EditorId == "Soap").FormId;

    [Test]
    public static void A_plugin_update_patch_is_made_again_when_what_it_was_made_from_changes() => Night(() =>
    {
        using var sb = Bathing();
        Assert.Equal("update right none", Said(One(sb)), One(sb).Why);
        var soap = SoapId(sb);
        NewVersion(sb, "Newer text", "Soap");
        var row = One(sb);
        Assert.Equal("update source changed rebuild", Said(row), row.Why);
        Assert.Contains("the new version", row.Why, "what changed");
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.True(Holds(InMods(sb, BathMod, BathPatch), "Newer text"), "the new text");
        Assert.Equal(soap, SoapId(sb), "the added record keeps its number");
        Assert.Equal("update right none", Said(One(sb)), One(sb).Why);
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "undone");
        Assert.Equal("update source changed rebuild", Said(One(sb)), "known as before");

        // the player's own copy changes: a record the update leaves alone is not in the patch, one it changes is theirs now
        NewVersion(sb, "New text", "Soap");
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "Old text", towel: "My towel"));
        Assert.Equal("update right none", Said(One(sb)), One(sb).Why);
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "My text"));
        row = One(sb);
        Assert.Equal("update source changed none", Said(row), row.Why);
        Assert.Contains("Confirm", row.Why, "the record that is stuck");
    });

    [Test]
    public static void An_update_patch_never_gives_an_added_record_another_number() => Night(() =>
    {
        using var sb = Bathing();
        var before = Mods(sb);
        foreach (var (added, what) in new[] { (new[] { "Brush", "Soap" }, "another record before it"), ([], "it is gone from the new version") })
        {
            NewVersion(sb, "Newer text", added);
            var row = One(sb);
            Assert.Equal("update source changed none", Said(row), $"{what}: {row.Why}");
            Assert.Contains("your saves may use it", row.Why, what);
            Patches(sb, "refresh");
            Patches(sb, "refresh", "--apply");
            Assert.Equal(before, Mods(sb), what + ": stays");
        }
        NewVersion(sb, "New text", "Soap", "Brush");
        Assert.Equal("update source changed rebuild", Said(One(sb)), One(sb).Why);
        var soap = SoapId(sb);
        Refresh(sb);
        Assert.Equal(soap, SoapId(sb), "one behind it takes the next number");
        // the player's plugin has the change by itself now, but not the records the patch adds
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "New text"));
        Assert.Equal("update source changed rebuild", Said(One(sb)), "the added records stay in it: " + One(sb).Why);
        Refresh(sb);
        Assert.Equal(soap, SoapId(sb), "with the same number");
    });

    [Test]
    public static void An_update_patch_goes_when_the_plugin_has_it_all_by_itself() => Night(() =>
    {
        using var sb = Bathing();
        // a patch that adds no record
        Ok(sb.Run("plugin", "undo", Bathed(sb).Id));
        NewVersion(sb, "New text");
        Lists(sb, "Test", BathMods, BathPlugins);
        Ok(sb.Run("plugin", "write", "Bath.esp", Up(sb, "v2"), "--old", Up(sb, "v1"), "--map", Path.Combine(sb.Root, "downloads", "map.csv"), "--yes"));
        Lists(sb, "Test", [BathMod, .. BathMods], [.. BathPlugins, BathPatch]);
        Assert.Equal("update right none", Said(One(sb)), One(sb).Why);
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "New text"));
        var row = One(sb);
        Assert.Equal("update no longer needed remove", Said(row), row.Why);
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", BathMod)), "gone");
        Assert.Equal(0, Rows(sb).Count, "no patch is left");
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "undone");
        Assert.Equal("update no longer needed remove", Said(One(sb)), "known as before");
        RefreshAndUndo(sb, "an update taken out");
    });

    [Test]
    public static void An_update_patch_stays_when_Concord_cannot_know() => Night(() =>
    {
        using var sb = Bathing();
        void Stays(string said, string why, string what)
        {
            var (row, before) = (One(sb), Mods(sb));
            Assert.Equal(said, Said(row), $"{what}: {row.Why}");
            Assert.Contains(why, row.Why, what);
            Assert.True(row.Blocked != null, what + ": what to do");
            Patches(sb, "refresh");
            Patches(sb, "refresh", "--apply");
            Assert.Equal(before, Mods(sb), what + ": left alone");
        }
        // the player put the new version where the old one was
        File.Copy(Up(sb, "v2"), Up(sb, "v1"), true);
        Stays("update not checked none", "the old version it was made from is another file now", "old overwritten");
        File.WriteAllBytes(Up(sb, "v1"), Bath(0x9DF1, "Old text"));
        File.Delete(Up(sb, "v2"));
        Stays("update not checked none", "the new version it was made from is gone", "download deleted");
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "Other text"));
        Stays("update source changed none", "has changed, and the new version it was made from is gone", "and the plugin changed");
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "Old text"));
        NewVersion(sb, "Newer text", "Soap");

        Lists(sb, "Test", [BathMod, .. BathMods], ["Skyrim.esm", BathPatch]);
        Stays("update not checked none", "Bath.esp", "its plugin is off");
        Lists(sb, "Test", [BathMod, .. BathMods], [.. BathPlugins, BathPatch]);
        // another mod brings the plugin now
        Raw(sb, "Bath Fix", "Bath.esp", Bath(0x800, "Fixed text"));
        Lists(sb, "Test", [BathMod, "Bath Fix", .. BathMods], [.. BathPlugins, BathPatch]);
        Stays("update not checked none", "Bath Fix", "from another mod now");
        Lists(sb, "Test", [BathMod, .. BathMods], [.. BathPlugins, BathPatch]);

        var patch = InMods(sb, BathMod, BathPatch);
        var kept = File.ReadAllBytes(patch);
        File.WriteAllBytes(patch, [.. kept, 0]);
        Stays("update changed by you none", "is not the file Concord wrote", "edited in xEdit");
        File.WriteAllBytes(patch, kept);
        Assert.Equal("update source changed rebuild", Said(One(sb)), "all in order again");
        Renamed(sb, BathMod, "My bath", "update");
        Assert.Equal("update source changed rebuild", Said(One(sb)), "named back");
    });

    [Test]
    public static void An_update_patch_from_before_the_note_is_judged_by_the_players_plugin_alone() => Night(() =>
    {
        using var sb = Bathing();
        var file = PluginUpdateApply.FileOf(State(sb), Bathed(sb).Id);
        Note(file, n => Forget(n, "from"));
        Assert.True(Bathed(sb).From == null, "a record of 0.2.4");
        var row = One(sb);
        Assert.Equal("update not checked none", Said(row), row.Why);
        Assert.Contains("0.2.4 and older", row.Why, "why");
        Assert.True(row.Blocked != null, "what to do");
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "Other text"));
        row = One(sb);
        Assert.Equal("update source changed none", Said(row), row.Why);
        Assert.Contains("has changed since", row.Why, "why");
    });

    [Test]
    public static void An_update_patch_of_two_profiles_needs_the_same_plugin_in_both() => Night(() =>
    {
        using var sb = Bathing();
        NewVersion(sb, "Newer text", "Soap");
        Lists(sb, "Other", [BathMod, .. BathMods], [.. BathPlugins, BathPatch]);
        Assert.Equal("update source changed rebuild", Said(One(sb)), One(sb).Blocked);
        Raw(sb, "Bath Fix", "Bath.esp", Bath(0x800, "Fixed text"));
        Lists(sb, "Other", [BathMod, "Bath Fix", .. BathMods], [.. BathPlugins, BathPatch]);
        var row = One(sb);
        Assert.Equal("update source changed none", Said(row), row.Why);
        Assert.Contains("'Other'", row.Blocked ?? "", "why");
    });

    [Test]
    public static void A_stop_or_a_full_disk_anywhere_in_a_refresh_of_an_update_can_be_undone() => Night(() =>
    {
        using var sb = Bathing();
        NewVersion(sb, "Newer text", "Soap");
        FullDisk(sb, "update");
        RefreshAndUndo(sb, "update");
    });

    // ---- all together ------------------------------------------------------------------------------------------------------

    [Test]
    public static void Old_and_new_kinds_are_refreshed_in_one_go_and_undone_in_one() => WithTools(() =>
    {
        using var sb = Bathing();
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] }) Ok(sb.Run(["xfix", "write", Gear, .. step]));
        RecipeTests.Tools(sb);
        new EspBuilder().Master("Skyrim.esm").Save(Path.Combine(sb.Root, "mods", "Bathtubs"), "X.esp");
        var gear = Path.GetFileName(Patch(sb, "Gear"));
        string[] mods = [BathMod, Path.GetFileNameWithoutExtension(gear), "SPID", "KID", "SkyPatcher", "Bathtubs", .. BathMods], plugins = [.. BathPlugins, "X.esp", BathPatch, gear];
        Lists(sb, "Test", mods, plugins);
        sb.Write("bath.json", RecipeTests.ThreeTools);
        Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "bath.json")));
        Ok(sb.Run("recipe", "apply"));
        Lists(sb, "Test", [LineMod, .. mods], plugins);
        Assert.Equal("right right right", string.Join(" ", Rows(sb).Select(r => r.State)), string.Join("; ", Rows(sb).Select(r => $"{r.Kind}: {r.Why}")));

        NewVersion(sb, "Newer text", "Soap");
        NpcMod(sb, bandit: "BanditTwo");
        OtherLines(sb);
        Assert.Equal("rebuild rebuild rebuild", string.Join(" ", Rows(sb).Select(r => r.Action)), string.Join("; ", Rows(sb).Select(r => $"{r.Kind}: {r.Why}")));
        FullDisk(sb, "three kinds");
        RefreshAndUndo(sb, "three kinds");
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.Equal("right right right", string.Join(" ", Rows(sb).Select(r => r.State)), "all of them");
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "one undo for all");
    });

    [Test]
    public static void A_file_that_changes_between_the_preview_and_the_yes_stops_the_refresh() => Night(() =>
    {
        using var sb = Bathing();
        NewVersion(sb, "Newer text", "Soap");
        Ok(Patches(sb, "refresh"));
        NewVersion(sb, "Newest text", "Soap");
        var before = Mods(sb);
        Assert.True(Patches(sb, "refresh", "--apply").Code != 0, "the plan is another one now");
        Assert.Equal(before, Mods(sb), "nothing is written");
    });
}
