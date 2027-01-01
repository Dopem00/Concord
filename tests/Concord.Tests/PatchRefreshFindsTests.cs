using System.Text.Json.Nodes;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>"My Concord patches" for faces, recipe lines and plugin updates: what two second readers found, kept as tests.</summary>
public static partial class PatchRefreshTests
{
    [Test]
    public static void A_face_copy_stays_when_the_head_that_wins_was_baked_for_another_plugin() => Night(() =>
    {
        using var sb = Faces();
        // Face Pack has a whole pair now and wins without Concord, but the plugin that decides is NPC Overhaul's
        foreach (var id in new[] { One1, Two2 }) Face(sb, "Face Pack", id, "pack " + id);
        Assert.Equal("face right none", Said(One(sb)), One(sb).Why);
    });

    [Test]
    public static void A_face_copy_stays_when_the_head_that_counts_cannot_be_read() => Night(() =>
    {
        using var sb = Faces();
        foreach (var id in new[] { One1, Two2 }) Face(sb, "Face Pack", id, "pack " + id);
        File.WriteAllText(InMods(sb, "NPC Overhaul", DarkFaceTests.Mesh("Skyrim.esm", One1)), "half a file");
        var (row, before) = (One(sb), Mods(sb));
        Assert.Equal("face not checked none", Said(row), row.Why);
        Patches(sb, "refresh", "--apply");
        Assert.Equal(before, Mods(sb), "left alone");
    });

    [Test]
    public static void A_face_whose_plugin_file_is_missing_is_not_called_right() => Night(() =>
    {
        using var sb = Faces();
        File.Delete(InMods(sb, "Npc Mod", "Skyrim.esm"));
        var (row, before) = (One(sb), Mods(sb));
        Assert.Equal("face not checked none", Said(row), row.Why);
        Patches(sb, "refresh");
        Patches(sb, "refresh", "--apply");
        Assert.Equal(before, Mods(sb), "left alone");
    });

    [Test]
    public static void A_head_that_cannot_be_read_is_no_reason_to_say_nobody_has_a_face() => Night(() =>
    {
        using var sb = Faces();
        File.Delete(InMods(sb, "NPC Overhaul", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        File.WriteAllText(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)), "half a file");
        Assert.Equal("face not checked none", Said(One(sb)), One(sb).Why);
    });

    [Test]
    public static void A_face_of_a_plugin_that_is_off_is_left_as_it_is()
    {
        var judge = new DarkFace.FaceJudge(new Concord.Core.Vfs.VirtualData(), ["Skyrim.esm"], FaceMod);
        var now = judge.Now("013BBC:Gone.esp", new Dictionary<string, FaceWritten>());
        Assert.Equal(FaceNow.Keep, now.Say, now.Why);
        Assert.Contains("Gone.esp is off", now.Why, "and says why");
    }

    [Test]
    public static void A_file_that_is_not_as_planned_stops_the_write_before_the_first_one() => Night(() =>
    {
        using var sb = new Sandbox();
        var ws = Concord.Core.Work.Workspace.Open(sb.Ws);
        var at = new PatchPlaces(ws.StateDir, ws.BackupsDir, Ledger.FileFor(ws.Root));
        foreach (var f in new[] { "a.txt", "b.txt" }) sb.Write($"mods/Concord - Recipes/{f}", "old " + f);
        string Sha(string f) => Ledger.Sha256(InMods(sb, "Concord - Recipes", f))!;
        var set = new[] { "a.txt", "b.txt" }.Select(f => new PatchFileJob(f, false, Sha(f), "new"u8.ToArray())).ToList();
        sb.Write("mods/Concord - Recipes/b.txt", "somebody else's");
        var row = new PatchRow { Id = "r", Kind = "recipe", Mod = "Concord - Recipes", Action = "rebuild" };
        var (before, said) = (Mods(sb), "");
        try { PatchRefresh.Apply([PatchRefresh.FilesJob(row, Path.Combine(sb.Root, "mods", "Concord - Recipes"), at, set, "lines", "user", DateTime.Now)], at, new HashSet<string>(), "user", DateTime.Now); }
        catch (InvalidOperationException e) { said = e.Message; }
        Assert.Contains("b.txt has changed since the preview", said, "it says which file");
        Assert.True(PatchRefresh.Changes(ws.StateDir).All(s => s.Steps.Count == 0), "seen before the step is on record");
        Assert.Equal(before, Mods(sb), "and nothing is written");
    });

    [Test]
    public static void A_meta_ini_MO2_wrote_again_does_not_stop_the_undo() => Night(() =>
    {
        using var sb = Faces();
        Lists(sb, "Test", [FaceMod, "NPC Overhaul", "Npc Mod"], FacePlugins);
        var copy = File.ReadAllBytes(Copy(sb, One1));
        var id = Refresh(sb);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", FaceMod)), "gone");
        sb.Write($"mods/{FaceMod}/meta.ini", "[General]\n");
        Ok(Patches(sb, "undo", id));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.True(copy.AsSpan().SequenceEqual(File.ReadAllBytes(Copy(sb, One1))), "the copy is back");
        Assert.True(File.Exists(InMods(sb, FaceMod, "meta.ini")), "with a meta.ini");
        Assert.Equal("face no longer needed remove", Said(One(sb)), One(sb).Why);
    });

    [Test]
    public static void The_writers_wait_while_a_refresh_is_half_done() => WithTools(() =>
    {
        using (var sb = Faces())
        {
            Face(sb, "NPC Overhaul", One1, "overhaul, new");
            Waits(sb, ["darkface", "undo"], ["darkface", "apply"]);
        }
        using (var sb = Lines())
        {
            OtherLines(sb);
            Waits(sb, ["recipe", "undo", Path.GetFileNameWithoutExtension(RecipeNote(sb)), "--apply"]);
        }
        using (var sb = Bathing())
        {
            NewVersion(sb, "Newer text", "Soap");
            Waits(sb, ["plugin", "undo", Bathed(sb).Id]);
        }

        static void Waits(Sandbox sb, params string[][] commands)
        {
            var before = Mods(sb);
            var id = Refresh(sb);
            Stopped(sb, id);
            var half = Mods(sb);
            foreach (var c in commands)
            {
                var (code, text) = sb.Run(c);
                Assert.True(code != 0, string.Join(" ", c) + " has to wait: " + text);
                Assert.Contains($"concord patches undo {id} --apply", text, string.Join(" ", c) + ": the way out");
                Assert.Equal(half, Mods(sb), string.Join(" ", c) + ": nothing moved");
            }
            Ok(Patches(sb, "undo", id, "--apply"));
            Assert.Equal(before, Mods(sb), "undone");
        }
    });

    [Test]
    public static void Two_recipes_in_one_folder_can_both_change_and_one_can_add_a_file() => WithTools(() =>
    {
        using var sb = Lines();
        sb.Write("second.json", """{"mod":"Second Bath","recipes":[{"id":"two-1","what":"keyword","form":"HC_Two","to":{"faction":"BanditFaction"}}]}""");
        Ok(sb.Run("recipe", "plan", "--file", Path.Combine(sb.Root, "second.json")));
        Ok(sb.Run("recipe", "apply"));
        Assert.Equal("right right", string.Join(" ", Rows(sb).Select(r => r.State)), string.Join("; ", Rows(sb).Select(r => r.Why)));
        var asMade = Mods(sb);

        // as if the first one had been written without KID, and the second one by an older Concord
        foreach (var note in Directory.GetFiles(Path.Combine(sb.Ws, "state", "recipes", "journal"), "*.json"))
            Note(note, n =>
            {
                var files = Fields(n, "files")!.AsArray();
                foreach (var f in files.ToList())
                {
                    var file = InMods(sb, LineMod, (string)Fields(f!, "rel")!);
                    if (file.EndsWith("_KID.ini", StringComparison.OrdinalIgnoreCase)) { files.Remove(f); File.Delete(file); }
                    if (!file.EndsWith("Second_Bath_DISTR.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    File.WriteAllText(file, File.ReadAllText(file).Replace("BanditFaction", "WolfFaction", StringComparison.Ordinal));
                    f![Name(f, "hash")] = Ledger.Sha256(file);
                }
            });
        var before = Mods(sb);
        Assert.Equal("rebuild rebuild", string.Join(" ", Rows(sb).Select(r => r.Action)), string.Join("; ", Rows(sb).Select(r => r.Why)));
        var id = Refresh(sb);
        Assert.Equal(asMade, Mods(sb), "both as their recipes say");
        Assert.Equal("right right", string.Join(" ", Rows(sb).Select(r => r.State)), string.Join("; ", Rows(sb).Select(r => r.Why)));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "undone");
        RefreshAndUndo(sb, "two recipes in one folder");
    });

    [Test]
    public static void An_update_patch_made_from_another_one_waits_for_it() => Night(() =>
    {
        using var sb = Bathing();
        // the player updates the patch itself: Soap, the record it adds, gets other words
        const string second = "Bath - Concord update - Concord update.esp";
        Directory.CreateDirectory(Path.Combine(sb.Root, "downloads", "v3"));
        File.Copy(Up(sb, "v2"), Path.Combine(sb.Root, "downloads", "v3", "old.esp"));
        var bytes = Bath(0x9DF1, "New text", added: ["Soap"]);
        var at = bytes.AsSpan().LastIndexOf("Soap"u8);
        "Bars"u8.CopyTo(bytes.AsSpan(at));
        File.WriteAllBytes(Up(sb, "v3"), bytes);
        sb.Write("downloads/map3.csv", $"old_id,new_id,type,editorid\n009E01,{SoapId(sb) & 0xFFFFFF:X6},MISC,Soap\n");
        Ok(sb.Run("plugin", "write", BathPatch, Up(sb, "v3"), "--old", Path.Combine(sb.Root, "downloads", "v3", "old.esp"), "--map", Path.Combine(sb.Root, "downloads", "map3.csv"), "--yes"));
        var made = PluginUpdateApply.Changes(State(sb)).Single(s => s.Plugin == BathPatch);
        Assert.Equal(second, Path.GetFileName(made.Written), "the second patch");
        Lists(sb, "Test", [Path.GetFileName(made.ModDir!), BathMod, .. BathMods], [.. BathPlugins, BathPatch, second]);
        string All() => string.Join("; ", Rows(sb).OrderBy(r => r.Plugin.Length).Select(r => $"{r.State} {r.Action}"));
        string Whys() => string.Join("; ", Rows(sb).Select(r => $"{r.Plugin}: {r.Why}"));
        Assert.Equal("right none; right none", All(), Whys());

        NewVersion(sb, "Newer text", "Soap");
        Assert.Equal("source changed rebuild; not checked none", All(), Whys());
        Refresh(sb);
        Assert.Equal("right none; right none", All(), "the second one fits the new first one: " + Whys());
    });

    [Test]
    public static void An_update_patch_nobody_needs_stays_while_another_plugin_is_built_on_it() => Night(() =>
    {
        using var sb = Bathing();
        Ok(sb.Run("plugin", "undo", Bathed(sb).Id));
        NewVersion(sb, "New text");
        Lists(sb, "Test", BathMods, BathPlugins);
        Ok(sb.Run("plugin", "write", "Bath.esp", Up(sb, "v2"), "--old", Up(sb, "v1"), "--map", Path.Combine(sb.Root, "downloads", "map.csv"), "--yes"));
        new EspBuilder().Master("Skyrim.esm").Master(BathPatch).Save(Path.Combine(sb.Root, "mods", "Addon"), "Addon.esp");
        Lists(sb, "Test", [BathMod, "Addon", .. BathMods], [.. BathPlugins, BathPatch, "Addon.esp"]);
        // the player's copy is the new version itself now
        Raw(sb, "Bath Mod", "Bath.esp", Bath(0x800, "New text"));
        var (row, before) = (One(sb), Mods(sb));
        Assert.Equal("update no longer needed none", Said(row), row.Why);
        Assert.Contains("Addon.esp", row.Why, "who needs it");
        Patches(sb, "refresh");
        Patches(sb, "refresh", "--apply");
        Assert.Equal(before, Mods(sb), "left alone");
        Lists(sb, "Test", [BathMod, .. BathMods], [.. BathPlugins, BathPatch]);
        Assert.Equal("update no longer needed remove", Said(One(sb)), "nobody needs it");
    });

    [Test]
    public static void A_refresh_after_another_one_is_undone_first_even_when_the_clock_went_back() => Night(() =>
    {
        using var sb = Faces();
        var start = Mods(sb);
        Face(sb, "NPC Overhaul", One1, "overhaul, second");
        var first = Refresh(sb);
        Face(sb, "NPC Overhaul", One1, "overhaul, third");
        var second = Refresh(sb);
        Note(PatchRefresh.FileOf(State(sb), first), n => n[Name(n, "when")] = "2099-01-01 00:00:00");
        var before = Mods(sb);
        var (code, text) = Patches(sb, "undo", first, "--apply");
        Assert.True(code != 0, "the later one lies on it: " + text);
        Assert.Equal(before, Mods(sb), "nothing moved");
        Ok(Patches(sb, "undo", second, "--apply"));
        Ok(Patches(sb, "undo", first, "--apply"));
        Assert.True(File.ReadAllText(Copy(sb, One1)) != "" && start.Length > 0, "both undone");
        Assert.Equal("face source changed rebuild", Said(One(sb)), One(sb).Why);
    });

    /// <summary>The real AI tool was tried in the lab: --apply in args is refused there, so it needs apply=true to write at all.</summary>
    [Test]
    public static void An_AI_app_refreshes_and_undoes_only_with_the_users_yes()
    {
        static JsonObject Of(bool apply, params string[] w) => new() { ["action"] = "patches", ["workspace"] = "W", ["args"] = new JsonArray([.. w.Select(x => (JsonNode)x)]), ["apply"] = apply };
        static Concord.Cli.McpServer.Call Call(bool apply, params string[] w) => Concord.Cli.McpServer.Prepare("concord_steward", Of(apply, w)) is var (call, problem) && call != null
            ? call : throw new InvalidOperationException(problem);
        static string Problem(JsonObject a) => Concord.Cli.McpServer.Prepare("concord_steward", a).Problem ?? "";

        foreach (var w in new string[][] { ["refresh"], ["undo", "r-1"], ["status"], ["changes"] })
        {
            var look = Call(false, w);
            Assert.Null(look.Outside, "a look asks nothing: " + w[0]);
            Assert.False(look.Cmd!.Contains("--apply"), "and writes nothing: " + w[0]);
        }
        var go = Call(true, "refresh");
        Assert.True(go.Cmd!.Contains("--apply"), "written");
        Assert.Contains("all or none", go.Outside ?? "", "after a question");
        foreach (var w in new string[][] { ["refresh"], ["refresh", "--run-xedit"], ["refresh", "--shown", "KEY", "--json"] })
            Assert.Contains("xEdit is started if", Call(true, w).Outside ?? "", "which names the program it can start: " + string.Join(" ", w));
        Assert.Contains("UNDO the patch refresh r-1", Call(true, "undo", "r-1").Outside ?? "", "undo asks with its id");
        Assert.True(Call(true, "undo", "r-1").Cmd!.Contains("--apply"), "and is done");
        Assert.Contains("UNDO the patch refresh r-1", Call(true, "undo", "--json", "r-1").Outside ?? "", "the id, not the word before it");
        foreach (var w in new string[][] { ["status"], ["capture"], ["REFRESH"], ["undo"], ["undo", "--source", "r-1", "r-2"], ["undo", "r-1", "r-2"],
            ["refresh", "--with", "Mod"], ["refresh", "--allow-overwrite"], ["--json", "refresh"], ["--json", "undo", "r-1"], ["refresh", "--RUN-XEDIT"], ["refresh", "--shown"], ["refresh", "--shown", "--with"], ["refresh", "--workspace", "D:/Other"] })
            Assert.Contains("nothing was run", Problem(Of(true, w)), "apply goes with nothing else: " + string.Join(" ", w));
        Assert.Contains("--apply is not taken here", Problem(Of(false, "refresh", "--apply")), "no yes among the words");
        Assert.True((bool)Concord.Cli.McpAnnotations.For("concord_patches")["destructiveHint"]!, "marked as a write");
    }
}
