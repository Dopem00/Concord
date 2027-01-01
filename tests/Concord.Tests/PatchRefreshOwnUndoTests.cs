using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>"My Concord patches" beside the undo the face, recipe and update writers have of their own (a later reader's finds).</summary>
public static partial class PatchRefreshTests
{
    private static void NewFaces(Sandbox sb)
    {
        foreach (var id in new[] { One1, Two2 }) Face(sb, "NPC Overhaul", id, "overhaul, new " + id);
    }

    private static bool Holds(string file, byte[] bytes) => File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes);

    [Test]
    public static void An_undo_of_the_writer_after_a_refresh_does_not_shut_the_undo_of_the_other_patches() => WithTools(() =>
    {
        using var sb = Bathing();
        RecipeTests.Tools(sb);
        new EspBuilder().Master("Skyrim.esm").Save(Path.Combine(sb.Root, "mods", "Bathtubs"), "X.esp");
        string[] mods = [BathMod, "SPID", "KID", "SkyPatcher", "Bathtubs", .. BathMods], plugins = [.. BathPlugins, "X.esp", BathPatch];
        Lists(sb, "Test", mods, plugins);
        sb.Write("bath.json", RecipeTests.ThreeTools);
        Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "bath.json")));
        Ok(sb.Run("recipe", "apply"));
        Lists(sb, "Test", [LineMod, .. mods], plugins);
        NewVersion(sb, "Newer text", "Soap");
        OtherLines(sb);
        var update = File.ReadAllBytes(InMods(sb, BathMod, BathPatch));
        var id = Refresh(sb);

        Ok(sb.Run("recipe", "undo", Path.GetFileNameWithoutExtension(RecipeNote(sb)), "--apply"));
        Assert.False(File.Exists(InMods(sb, LineMod, Spid)), "the lines are out");
        var (code, text) = Patches(sb, "undo", id);
        Assert.Equal(0, code, text);
        Assert.Contains("you took it out since", text, "the preview says what stays out");
        Assert.Contains($"The patch from before would come back: {BathMod}", text, "and what comes back");
        (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("the patch from before is back", text, "one of the two");
        Assert.False(File.Exists(InMods(sb, LineMod, Spid)), "the lines stay out");
        Assert.True(Holds(InMods(sb, BathMod, BathPatch), update), "the update patch is the one from before");
        Assert.Equal("", Unfinished(sb), "nothing half done");
    });

    [Test]
    public static void An_undo_of_the_faces_or_the_update_after_a_refresh_stays_done() => Night(() =>
    {
        using (var sb = Faces())
        {
            NewFaces(sb);
            var id = Refresh(sb);
            Ok(sb.Run("darkface", "undo"));
            Ok(Patches(sb, "undo", id, "--apply"));
            Assert.False(File.Exists(Copy(sb, One1)), "the faces stay out");
            Assert.Equal(0, Rows(sb).Count, "no patch is left");
        }
        using (var sb = Bathing())
        {
            NewVersion(sb, "Newer text", "Soap");
            var id = Refresh(sb);
            Ok(sb.Run("plugin", "undo", Bathed(sb).Id));
            Ok(Patches(sb, "undo", id, "--apply"));
            Assert.False(File.Exists(InMods(sb, BathMod, BathPatch)), "the update patch stays out");
        }
    });

    [Test]
    public static void The_undo_names_the_recipe_that_was_written_over_the_refresh() => WithTools(() =>
    {
        using var sb = Lines();
        OtherLines(sb);
        var id = Refresh(sb);
        var (after, first) = (Mods(sb), RecipeNote(sb));
        sb.Write("bath.json", RecipeTests.ThreeTools.Replace("BanditFaction", "BearFaction", StringComparison.Ordinal));
        Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "bath.json")));
        Ok(sb.Run("recipe", "apply"));
        Assert.False(after == Mods(sb), "other lines now");
        var later = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.GetDirectoryName(first)!, "*.json").Single(f => f != first));
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.True(code != 0, "refused: " + text);
        Assert.Contains($"concord recipe undo {later} --apply", text, "it names the way out");
        Ok(sb.Run("recipe", "undo", later, "--apply"));
        Assert.Equal(after, Mods(sb), "as after the refresh");
        Ok(Patches(sb, "undo", id, "--apply"));
    });

    [Test]
    public static void The_undo_of_a_stopped_refresh_brings_back_all_but_the_face_the_player_changed() => Night(() =>
    {
        using var sb = Faces();
        string Tint(string npc) => InMods(sb, FaceMod, DarkFaceTests.Tint("Skyrim.esm", npc));
        var (two, twoTint) = (File.ReadAllBytes(Copy(sb, Two2)), File.ReadAllBytes(Tint(Two2)));
        NewFaces(sb);
        var id = Refresh(sb);
        var newTint = File.ReadAllBytes(Tint(One1));
        // as a stop after its last file leaves it, and then an edit
        var file = PatchRefresh.FileOf(State(sb), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        (s.Pid, s.Steps[0].Done) = (int.MaxValue, false);
        Json.Write(file, s);
        File.WriteAllText(Copy(sb, One1), "mine");

        Assert.Contains("The other files of this patch go back", Patches(sb, "undo", id).Text, "the preview says so");
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal("mine", File.ReadAllText(Copy(sb, One1)), "the edit stays");
        Assert.True(Holds(Tint(One1), newTint), "and the skin that goes with it");
        Assert.True(Holds(Copy(sb, Two2), two) && Holds(Tint(Two2), twoTint), "the other person's face is the one from before");
        Assert.Equal("", Unfinished(sb), "nothing half done");
        Assert.Equal("face changed by you none", Said(One(sb)), One(sb).Why);
        sb.Run("darkface", "undo");
        Assert.False(File.Exists(Tint(One1)), "the skin was Concord's, and its own undo knows it");
        Assert.Equal("mine", File.ReadAllText(Copy(sb, One1)), "the edit still stays");
    });

    /// <summary>As if the lines had been written with SPID alone: a refresh adds the others.</summary>
    private static void SpidOnly(Sandbox sb)
    {
        Note(RecipeNote(sb), n =>
        {
            var files = Fields(n, "files")!.AsArray();
            foreach (var f in files.Where(f => !((string)Fields(f!, "rel")!).EndsWith(Spid, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                File.Delete(InMods(sb, LineMod, (string)Fields(f!, "rel")!));
                files.Remove(f);
            }
        });
        Directory.Delete(InMods(sb, LineMod, "SKSE"), true);
    }

    [Test]
    public static void The_undo_of_a_stopped_refresh_leaves_no_empty_folder() => WithTools(() =>
    {
        using var sb = Lines();
        SpidOnly(sb);
        var before = Mods(sb);
        var id = Refresh(sb);
        // stopped with the folder of the next new file made, and the file itself not there yet
        var sky = Directory.GetFiles(InMods(sb, LineMod, "SKSE"), "*", SearchOption.AllDirectories);
        Assert.True(sky.Length > 0, "the SkyPatcher lines are new");
        foreach (var f in sky) File.Delete(Stops.Own(f));
        Stopped(sb, id, s => s.Steps[0].Done = false);
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "the lines as before");
        Assert.False(Directory.Exists(InMods(sb, LineMod, "SKSE")), "and no empty folder among them");
    });

    [Test]
    public static void A_stopped_refresh_without_its_kept_file_stays_new_as_a_whole() => Night(() =>
    {
        using var sb = Bathing();
        NewVersion(sb, "Newer text", "Soap");
        var id = Refresh(sb);
        var file = PatchRefresh.FileOf(State(sb), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        (s.Pid, s.Steps[0].Done) = (int.MaxValue, false);
        Json.Write(file, s);
        var after = Mods(sb);
        File.Delete(Stops.Own(Path.Combine(sb.Ws, "backups", s.Steps[0].Set!.Single(f => f.Rel == BathPatch).Kept!)));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(after, Mods(sb), "all new");
        Ok(sb.Run("plugin", "undo", Bathed(sb).Id));
        Assert.False(File.Exists(InMods(sb, BathMod, BathPatch)), "and its own undo takes it out");
    });

    [Test]
    public static void A_face_file_in_the_way_is_named_before_a_stopped_undo_leaves_anything() => Night(() =>
    {
        using var sb = Faces();
        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        // the second person's mods fit by themselves: that copy goes
        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", Two2)));
        var two = File.ReadAllBytes(Copy(sb, Two2));
        var id = Refresh(sb);
        Assert.False(File.Exists(Copy(sb, Two2)), "taken out");
        var file = PatchRefresh.FileOf(State(sb), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        (s.Pid, s.Steps[0].Done) = (int.MaxValue, false);
        Json.Write(file, s);
        File.WriteAllText(Copy(sb, One1), "mine");
        Directory.CreateDirectory(Path.GetDirectoryName(Copy(sb, Two2))!);
        File.WriteAllText(Copy(sb, Two2), "a stranger");
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.True(code != 0, "it waits");
        Assert.Contains("move it away first", text, "for what the player can do");
        File.Delete(Copy(sb, Two2));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.True(Holds(Copy(sb, Two2), two), "then the old one is back");
        Assert.Equal("mine", File.ReadAllText(Copy(sb, One1)), "and the edit stays");
    });

    [Test]
    public static void A_record_another_program_holds_does_not_break_the_list_of_refreshes() => Night(() =>
    {
        using var sb = Faces();
        NewFaces(sb);
        var id = Refresh(sb);
        using (File.Open(Directory.GetFiles(Path.Combine(State(sb), "darkface", "journal"), "*.json").Single(), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var (code, text) = Patches(sb, "changes");
            Assert.Equal(0, code, text);
            Assert.Contains(id, text, "still listed");
            Assert.Contains("no undo:", text, "with the reason");
        }
        Ok(Patches(sb, "undo", id, "--apply"));
    });

    [Test]
    public static void Patches_made_again_after_their_mod_was_deleted_are_looked_after() => WithTools(() =>
    {
        using (var sb = Faces())
        {
            Directory.Delete(InMods(sb, FaceMod, ""), true);
            Lists(sb, "Test", FaceMods, FacePlugins);
            var store = Path.Combine(sb.Ws, "cache", "housecarl", "hc_check_store_facegen.json");
            var rows = Json.Read<HcCheck.FaceStore>(store)!;
            rows.Rows.RemoveAt(1);
            Json.Write(store, rows);
            Ok(sb.Run("darkface", "plan"));
            Ok(sb.Run("darkface", "apply"));
            Lists(sb, "Test", [FaceMod, .. FaceMods], FacePlugins);
            Assert.False(File.Exists(Copy(sb, Two2)), "only one person this time");
            Assert.Equal("face right none", Said(One(sb)), One(sb).Why);
            NewFaces(sb);
            Refresh(sb);
            Assert.Equal("face right none", Said(One(sb)), One(sb).Why);
        }
        using (var sb = Lines())
        {
            Directory.Delete(InMods(sb, LineMod, ""), true);
            Lists(sb, "Test", LineMods, LinePlugins);
            sb.Write("bath.json", """{"mod":"Bath Tubs","recipes":[{"id":"spid-1","what":"keyword","form":"HC_Tag","to":{"faction":"BanditFaction","level":">=10"}}]}""");
            Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "bath.json")));
            Ok(sb.Run("recipe", "apply"));
            Lists(sb, "Test", [LineMod, .. LineMods], LinePlugins);
            Assert.Equal("recipe right none", Said(One(sb)), One(sb).Why);
        }
    });

    [Test]
    public static void The_faces_of_one_folder_can_be_taken_out_without_the_newer_ones_of_another() => Night(() =>
    {
        using var sb = Faces(repaired: false);
        foreach (var mod in new[] { "Faces A", "Faces B" })
        {
            Ok(sb.Run("darkface", "plan", "--mod", mod));
            Ok(sb.Run("darkface", "apply", "--mod", mod));
        }
        string In(string mod, string npc) => InMods(sb, mod, DarkFaceTests.Mesh("Skyrim.esm", npc));
        File.WriteAllText(In("Faces A", One1), "mine");
        Lists(sb, "Test", ["Faces A", .. FaceMods], FacePlugins);
        Assert.Contains("concord darkface undo --mod \"Faces A\"", Rows(sb).Single(r => r.Mod == "Faces A").Blocked ?? "", "the way out names the folder");
        Ok(sb.Run("darkface", "undo", "--mod", "Faces C"));
        Assert.True(File.Exists(In("Faces A", Two2)) && File.Exists(In("Faces B", Two2)), "another name takes nothing out");
        sb.Run("darkface", "undo", "--mod", "faces a");
        Assert.False(File.Exists(In("Faces A", Two2)), "A is out");
        Assert.Equal("mine", File.ReadAllText(In("Faces A", One1)), "but not the edit");
        Assert.True(File.Exists(In("Faces B", Two2)), "B is still there");
    });

    [Test]
    public static void Faces_and_lines_in_one_folder_are_called_what_they_are() => Night(() =>
    {
        using var sb = Faces();
        var dir = Path.Combine(sb.Root, "mods", FaceMod);
        sb.Write($"mods/{FaceMod}/{Spid}", "; lines\n");
        Json.Write(Path.Combine(State(sb), "recipes", "journal", "20250101-000000.json"), new Concord.Core.Recipes.RecipeJournal("20250101-000000", "2025-01-01T00:00:00", "Bath Tubs", dir, false, false,
            [new Concord.Core.Recipes.RecipeWritten(Spid, "add", Ledger.Sha256(Path.Combine(dir, Spid)), null, null)], LedgerId: "x"));
        foreach (var r in Rows(sb))
        {
            Assert.Equal("not checked", r.State, r.Kind);
            Assert.Contains("holds copied faces and recipe lines", r.Why, r.Kind);
        }
        Assert.Equal(2, Rows(sb).Count, "both are named");
    });

    [Test]
    public static void What_a_face_patch_says_is_true_for_the_overwrite_folder_and_for_a_mod_without_its_face() => Night(() =>
    {
        using (var sb = Faces())
        {
            sb.Write("overwrite/" + DarkFaceTests.Mesh("Skyrim.esm", One1), DarkFaceTests.Head("stray", "Beard"));
            var row = One(sb);
            Assert.Equal("face source changed none", Said(row), row.Why);
            Assert.Contains("Move that face file out of it", row.Blocked ?? "", "something the player can do");
        }
        using (var sb = Faces())
        {
            foreach (var id in new[] { One1, Two2 })
            {
                Face(sb, "Third", id, "third " + id);
                foreach (var f in new[] { DarkFaceTests.Mesh("Skyrim.esm", id), DarkFaceTests.Tint("Skyrim.esm", id) }) File.Delete(InMods(sb, "NPC Overhaul", f));
            }
            Lists(sb, "Test", [FaceMod, "Face Pack", "Third", "NPC Overhaul", "Npc Mod"], FacePlugins);
            var row = One(sb);
            Assert.Equal("face source changed rebuild", Said(row), row.Why);
            Assert.Contains("so Concord takes the face of Third", row.Why, "why");
        }
    });
}
