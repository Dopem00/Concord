using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>"My Concord patches": what the last reader before the merge found (1 January 2027), kept as tests.</summary>
public static partial class PatchRefreshTests
{
    /// <summary>The same two people, repaired one after the other: a record of its own for each, one folder for both.</summary>
    private static (string First, string Second) TwoNotes(Sandbox sb)
    {
        var dir = Path.Combine(State(sb), "darkface", "journal");
        var file = Directory.GetFiles(dir, "*.json").Single();
        var (a, b) = (Json.Read<FaceJournal>(file)!, Json.Read<FaceJournal>(file)!);
        a.Files.RemoveAll(f => f.Rel.Contains(Two2, StringComparison.OrdinalIgnoreCase));
        b.Files.RemoveAll(f => f.Rel.Contains(One1, StringComparison.OrdinalIgnoreCase));
        Json.Write(file, a);
        var later = "9" + b.Stamp[1..];
        Json.Write(Path.Combine(dir, later + ".json"), b with { Stamp = later, CreatedDir = false, CreatedMeta = false });
        return (file, Path.Combine(dir, later + ".json"));
    }

    private static string Skin(Sandbox sb, string npc) => InMods(sb, FaceMod, DarkFaceTests.Tint("Skyrim.esm", npc));

    [Test]
    public static void The_undo_of_a_stopped_refresh_waits_for_a_mod_folder_with_another_name() => Night(() =>
    {
        foreach (var deleted in new[] { false, true })
        {
            using var sb = Faces();
            Face(sb, "NPC Overhaul", One1, "overhaul, new");
            File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", Two2)));
            var before = Mods(sb);
            var id = Refresh(sb);
            Stopped(sb, id, s => s.Steps[0].Done = false);
            string was = InMods(sb, FaceMod, ""), now = InMods(sb, "My faces", "");
            if (deleted) Directory.Delete(was, true);
            else Directory.Move(was, now);
            var moved = Mods(sb);
            var (code, text) = Patches(sb, "undo", id, "--apply");
            Assert.True(code != 0, "it waits: " + text);
            Assert.Contains("give it this one again first", text, "for what the player can do");
            Assert.Equal(moved, Mods(sb), "no second folder with half of the files");
            if (deleted) Directory.CreateDirectory(was);
            else Directory.Move(now, was);
            Ok(Patches(sb, "undo", id, "--apply"));
            if (!deleted) Assert.Equal(before, Mods(sb), "all as before the refresh");
            Assert.Equal("", Unfinished(sb), "and nothing is half done");
        }
    });

    [Test]
    public static void A_face_the_refresh_took_out_comes_back_when_the_player_took_out_only_the_other_one() => Night(() =>
    {
        using var sb = Faces();
        var (first, _) = TwoNotes(sb);
        // the first person's mods fit by themselves now, the second one's have another face
        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        Face(sb, "NPC Overhaul", Two2, "overhaul, new");
        var (note, head, skin) = (File.ReadAllBytes(first), File.ReadAllBytes(Copy(sb, One1)), File.ReadAllBytes(Skin(sb, One1)));
        var id = Refresh(sb);
        Assert.False(File.Exists(Copy(sb, One1)), "the refresh took the first one out");
        Ok(sb.Run("darkface", "undo"));
        Assert.False(File.Exists(Copy(sb, Two2)), "the player the second one");
        Assert.Contains("The part the refresh took out comes back", Patches(sb, "undo", id).Text, "the preview says so");

        void Back(string when)
        {
            Assert.True(Holds(Copy(sb, One1), head) && Holds(Skin(sb, One1), skin), "the first one is back" + when);
            Assert.True(Holds(first, note), "with its record" + when);
            Assert.False(File.Exists(Copy(sb, Two2)) || File.Exists(Skin(sb, Two2)), "the second one stays out" + when);
            Assert.Equal("", Unfinished(sb), "nothing half done" + when);
        }
        Stops.Each(sb.Root, () => { Ok(Patches(sb, "undo", id, "--apply")); Back(""); }, n =>
        {
            Patches(sb, "undo", id, "--apply");   // after the last point it is done already
            Back($", stopped at point {n}");
        });
        Ok(sb.Run("darkface", "undo"));
        Assert.False(File.Exists(Copy(sb, One1)), "and its own undo knows it");
    });

    [Test]
    public static void A_renamed_mod_folder_is_waited_for_also_when_the_refresh_only_took_files_out_or_only_added_some() => WithTools(() =>
    {
        void Waits(Sandbox sb, string mod, string before, string id)
        {
            string was = InMods(sb, mod, ""), now = InMods(sb, "Other name", "");
            Directory.Move(was, now);
            var moved = Mods(sb);
            foreach (var go in new[] { false, true })
            {
                var (code, text) = Patches(sb, go ? ["undo", id, "--apply"] : ["undo", id]);
                Assert.True(!go || code != 0, "it waits: " + text);
                Assert.Contains("give it this one again first", text, "for what the player can do");
            }
            Assert.Equal(moved, Mods(sb), "no second folder");
            Directory.Move(now, was);
            Ok(Patches(sb, "undo", id, "--apply"));
            Assert.Equal(before, Mods(sb), "all as before the refresh");
        }
        foreach (var stopped in new[] { false, true })
        {
            using (var sb = Faces())
            {
                File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
                var before = Mods(sb);
                var id = Refresh(sb);
                Assert.True(!File.Exists(Copy(sb, One1)) && File.Exists(Copy(sb, Two2)), "one person is taken out, the other stays as it is");
                if (stopped) Stopped(sb, id, s => s.Steps[0].Done = false);
                Waits(sb, FaceMod, before, id);
            }
            using (var sb = Lines())
            {
                SpidOnly(sb);
                var before = Mods(sb);
                var id = Refresh(sb);
                if (stopped) Stopped(sb, id, s => s.Steps[0].Done = false);
                Waits(sb, LineMod, before, id);
            }
        }
    });

    [Test]
    public static void A_face_folder_with_two_records_is_waited_for_only_while_the_other_one_is_open() => Night(() =>
    {
        foreach (var renamed in new[] { false, true })
        {
            using var sb = Faces();
            TwoNotes(sb);
            File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", Two2)));
            var two = File.ReadAllBytes(Copy(sb, Two2));
            var id = Refresh(sb);
            Assert.True(File.Exists(Copy(sb, One1)) && !File.Exists(Copy(sb, Two2)), "only the second one is taken out");
            if (renamed)
            {
                Stopped(sb, id, s => s.Steps[0].Done = false);
                Directory.Move(InMods(sb, FaceMod, ""), InMods(sb, "Other name", ""));
                var (code, text) = Patches(sb, "undo", id, "--apply");
                Assert.True(code != 0 && text.Contains("give it this one again first"), "the first one is in the other folder: " + text);
                Directory.Move(InMods(sb, "Other name", ""), InMods(sb, FaceMod, ""));
            }
            else
            {
                Ok(sb.Run("darkface", "undo"));
                Assert.False(Directory.Exists(InMods(sb, FaceMod, "")), "Concord's own undo took the folder out");
            }
            Ok(Patches(sb, "undo", id, "--apply"));
            Assert.True(Holds(Copy(sb, Two2), two), "the second one is back");
            Assert.Equal(renamed, File.Exists(Copy(sb, One1)), "the first one as the player left it");
        }
    });

    [Test]
    public static void The_advice_for_a_deleted_mod_folder_is_given_only_where_it_helps() => Night(() =>
    {
        using var sb = Faces();
        NewFaces(sb);
        var id = Refresh(sb);
        Directory.Delete(InMods(sb, FaceMod, ""), true);
        Assert.False(Patches(sb, "undo", id).Text.Contains("empty folder"), "a finished refresh cannot bring back what is gone that way");
        Stopped(sb, id);
        Assert.Contains("make an empty folder", Patches(sb, "undo", id).Text, "a stopped one can be closed");
        Directory.CreateDirectory(InMods(sb, FaceMod, ""));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.Equal("", Unfinished(sb), "closed");
    });

    [Test]
    public static void A_deleted_folder_of_lines_the_refresh_only_added_to_has_a_way_out() => WithTools(() =>
    {
        using var sb = Lines();
        SpidOnly(sb);
        var id = Refresh(sb);
        Directory.Delete(InMods(sb, LineMod, ""), true);
        Assert.Contains("make an empty folder", Patches(sb, "undo", id).Text, "the way out");
        Directory.CreateDirectory(InMods(sb, LineMod, ""));
        Ok(Patches(sb, "undo", id, "--apply"));
    });

    /// <summary>The refresh took the first person out, the player the second one.</summary>
    private static string OneEach(Sandbox sb)
    {
        TwoNotes(sb);
        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        Face(sb, "NPC Overhaul", Two2, "overhaul, new");
        var id = Refresh(sb);
        Ok(sb.Run("darkface", "undo"));
        return id;
    }

    [Test]
    public static void A_face_that_cannot_come_back_holds_no_finished_refresh_up() => Night(() =>
    {
        using (var sb = Faces())
        {
            var id = OneEach(sb);
            var step = Json.Read<PatchRefreshSession>(PatchRefresh.FileOf(State(sb), id))!.Steps[0];
            File.Delete(Stops.Own(Path.Combine(sb.Ws, "backups", step.Set!.First(f => !f.State && f.New == null && f.Kept != null).Kept!)));
            Assert.Contains("The rest cannot come back", Patches(sb, "undo", id).Text, "the preview says so");
            Ok(Patches(sb, "undo", id, "--apply"));
            Assert.Equal("", Unfinished(sb), "closed");
        }
        using (var sb = Faces())
        {
            var id = OneEach(sb);
            var (code, text) = Patches(sb, "undo", id, "--apply");
            Assert.Equal(0, code, text);
            Assert.Contains("a part of a patch from before is back", text, "what it did");
            Assert.Contains("partly back", text, "and with which one");
            Assert.False(text.Contains("left as it is now"), text);
        }
    });

    [Test]
    public static void A_face_repaired_again_since_stays() => Night(() =>
    {
        using var sb = Faces();
        var (first, second) = TwoNotes(sb);
        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        Face(sb, "NPC Overhaul", Two2, "overhaul, new");
        var old = Json.Read<FaceJournal>(first)!;
        var id = Refresh(sb);
        Ok(sb.Run("darkface", "undo"));
        // the player's own repair since, with a newer face
        Face(sb, FaceMod, One1, "repaired again");
        var files = old.Files.Select(f => f with { Hash = Ledger.Sha256(InMods(sb, FaceMod, f.Rel))! }).ToList();
        Json.Write(Path.Combine(Path.GetDirectoryName(second)!, "99999999-000000.json"), old with { Stamp = "99999999-000000", Files = files });
        var before = Mods(sb);
        Stops.Each(sb.Root, () => Ok(Patches(sb, "undo", id, "--apply")), n => Patches(sb, "undo", id, "--apply"));
        Assert.Equal(before, Mods(sb), "Concord's newer repair is no stranger, and it stays");
    });

    [Test]
    public static void Recipe_lines_without_a_kept_file_stay_with_their_record() => WithTools(() =>
    {
        using var sb = Lines();
        // every file of it as an older Concord would have made it
        Note(RecipeNote(sb), n =>
        {
            foreach (var f in Fields(n, "files")!.AsArray())
            {
                var file = InMods(sb, LineMod, (string)Fields(f!, "rel")!);
                File.WriteAllText(file, File.ReadAllText(file).Replace("BanditFaction", "WolfFaction").Replace("attackDamageMult=2", "attackDamageMult=3").Replace("*Iron", "*Steel"));
                f![Name(f, "hash")] = Ledger.Sha256(file);
            }
        });
        Assert.Equal("recipe source changed rebuild", Said(One(sb)), One(sb).Why + One(sb).Blocked);
        var id = Refresh(sb);
        var step = Json.Read<PatchRefreshSession>(PatchRefresh.FileOf(State(sb), id))!.Steps[0];
        var files = step.Set!.Where(f => f is { State: false, Old: not null, New: not null }).ToList();
        Assert.True(files.Count > 1, "two files at least");
        Stopped(sb, id, s => s.Steps[0].Done = false);
        File.WriteAllText(InMods(sb, LineMod, files[0].Rel), "mine");
        File.Delete(Stops.Own(Path.Combine(sb.Ws, "backups", files[1].Kept!)));
        Ok(Patches(sb, "undo", id, "--apply"));
        sb.Run("recipe", "undo", Path.GetFileNameWithoutExtension(RecipeNote(sb)), "--apply");
        Assert.False(File.Exists(InMods(sb, LineMod, files[1].Rel)), "its own undo still knows the other file");
        Assert.Equal("mine", File.ReadAllText(InMods(sb, LineMod, files[0].Rel)), "the edit stays");
    });

    [Test]
    public static void A_stopped_undo_waits_for_a_file_in_the_place_of_a_face_the_refresh_took_out() => Night(() =>
    {
        using var sb = Faces();
        TwoNotes(sb);
        File.Delete(InMods(sb, "Face Pack", DarkFaceTests.Mesh("Skyrim.esm", One1)));
        Face(sb, "NPC Overhaul", Two2, "overhaul, new");
        var head = File.ReadAllBytes(Copy(sb, One1));
        var id = Refresh(sb);
        Ok(sb.Run("darkface", "undo"));
        Face(sb, FaceMod, One1, "a stranger");
        foreach (var stopped in new[] { false, true })
        {
            if (stopped) Stopped(sb, id);
            var before = Mods(sb);
            var (code, text) = Patches(sb, "undo", id, "--apply");
            Assert.True(code != 0, "it waits: " + text);
            Assert.Contains("move it away first", text, "for what the player can do");
            Assert.Equal(before, Mods(sb), "the player's file stays");
        }
        foreach (var f in new[] { Copy(sb, One1), Skin(sb, One1) }) File.Delete(f);
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.True(Holds(Copy(sb, One1), head), "then it is back");
    });

    [Test]
    public static void A_face_without_its_kept_file_keeps_nobody_else_from_going_back() => Night(() =>
    {
        using var sb = Faces();
        var (note, two) = (Directory.GetFiles(Path.Combine(State(sb), "darkface", "journal"), "*.json").Single(), File.ReadAllBytes(Copy(sb, Two2)));
        var old = File.ReadAllBytes(note);
        NewFaces(sb);
        var id = Refresh(sb);
        var one = File.ReadAllBytes(Copy(sb, One1));
        // stopped after the faces and before their record, and one of the kept files is lost
        File.WriteAllBytes(note, old);
        Stopped(sb, id, s => s.Steps[0].Done = false);
        var step = Json.Read<PatchRefreshSession>(PatchRefresh.FileOf(State(sb), id))!.Steps[0];
        var mesh = DarkFaceTests.Mesh("Skyrim.esm", One1).Replace('/', '\\');
        File.Delete(Stops.Own(Path.Combine(sb.Ws, "backups", step.Set!.Single(f => f.Rel.Replace('/', '\\').Equals(mesh, StringComparison.OrdinalIgnoreCase)).Kept!)));
        Ok(Patches(sb, "undo", id, "--apply"));
        Assert.True(Holds(Copy(sb, Two2), two), "the other person's face is the one from before");
        Assert.True(Holds(Copy(sb, One1), one), "this one stays new");
        Ok(sb.Run("darkface", "undo"));
        Assert.False(File.Exists(Copy(sb, One1)) || File.Exists(Skin(sb, One1)) || File.Exists(Copy(sb, Two2)), "and its own undo takes both out");
    });

    [Test]
    public static void An_undo_stopped_between_two_records_finishes_both() => Night(() =>
    {
        using var sb = Faces();
        TwoNotes(sb);
        NewFaces(sb);
        var id = Refresh(sb);
        Stopped(sb, id, s => s.Steps[0].Done = false);
        foreach (var npc in new[] { One1, Two2 }) File.WriteAllText(Copy(sb, npc), "mine");
        var points = Stops.Each(sb.Root, () => Ok(Patches(sb, "undo", id, "--apply")), n =>
        {
            var (_, text) = Patches(sb, "undo", id, "--apply");   // after the last point it is done already
            Assert.Equal("", Unfinished(sb), $"nothing half done, stopped at point {n}: {text}");
            Assert.False(text.Contains("own record of it has changed"), $"the reason is the edit, stopped at point {n}: {text}");
            sb.Run("darkface", "undo");
            sb.Run("darkface", "undo");
            foreach (var npc in new[] { One1, Two2 })
            {
                Assert.False(File.Exists(Skin(sb, npc)), $"the skin of {npc} was Concord's and its own undo knows it, stopped at point {n}");
                Assert.Equal("mine", File.ReadAllText(Copy(sb, npc)), "the edit stays");
            }
        });
        Assert.True(points > 3, "stopped in it");
    });

    // ---- an AI app ----

    private static string[] AskedFor(params string[] words) => McpServer.Prepare("concord_steward",
        new() { ["action"] = "patches", ["workspace"] = "W", ["args"] = new JsonArray([.. words.Select(x => (JsonNode)x)]), ["apply"] = true }).Call!.Cmd!;

    [Test]
    public static void The_question_for_the_user_names_the_patches_and_holds_for_that_preview_only() => Night(() =>
    {
        using var sb = Faces();
        var what = McpServer.Prepare("concord_steward", new() { ["action"] = "patches", ["args"] = new JsonArray("refresh"), ["apply"] = true }).Call!.Outside!;
        (string? Refused, string? What, string[] Cmd) Ask(params string[] words) => McpServer.NameThePatches(what, AskedFor(words), sb.Ws);

        var none = Ask("refresh");
        Assert.True(none.What == null && none.Refused!.Contains("no preview yet"), "nothing to ask about: " + none.Refused);
        Patches(sb, "refresh");
        none = Ask("refresh");
        Assert.True(none.What == null && none.Refused!.Contains("nothing to refresh"), "and nothing to do: " + none.Refused);

        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        Patches(sb, "refresh");
        var key = Json.Read<PatchReport>(PatchRefresh.PreviewFile(State(sb)))!.Key;
        var ask = Ask("refresh");
        Assert.Contains($"no longer fit again ({FaceMod})", ask.What ?? "", "its name");
        Assert.Contains("no longer needed (none)", ask.What ?? "", "and what goes");
        Assert.Equal($"--shown {key}", string.Join(" ", ask.Cmd.TakeLast(2)), "the yes is for this preview");
        Assert.Equal(1, Ask("refresh", "--shown", key).Cmd.Count(c => c == "--shown"), "said once");

        // while the question is open, another check finds more
        Face(sb, "NPC Overhaul", Two2, "overhaul, new");
        Patches(sb, "refresh");
        var before = Mods(sb);
        var (code, text) = Patches(sb, [.. ask.Cmd.Skip(1).Where(c => c is not ("--workspace" or "W"))]);
        Assert.True(code != 0 && text.Contains("nothing written"), "the yes was for the other one: " + text);
        Assert.Equal(before, Mods(sb), "nothing is written");
        var late = Ask("refresh", "--shown", key);
        Assert.True(late.What == null && late.Refused!.Contains("checked again since"), "and an old key asks nothing: " + late.Refused);

        ask = Ask("refresh");
        Ok(Patches(sb, [.. ask.Cmd.Skip(1).Where(c => c is not ("--workspace" or "W"))]));
        Assert.False(before == Mods(sb), "the new yes writes");
        foreach (var other in new string[][] { ["patches", "undo", "r-1", "--apply"], ["patches", "refresh"], ["deliver", "install", "--apply"] })
            Assert.True(McpServer.NameThePatches("x", other, sb.Ws) is (null, "x", var same) && same == other, "the other questions as they were: " + other[1]);
    });

    [Test]
    public static void No_other_word_for_yes_lets_an_AI_app_write()
    {
        static (McpServer.Call? Call, string? Problem) Of(string tool, JsonNode? apply, params string[] w)
        {
            var a = new JsonObject { ["workspace"] = "W", ["args"] = new JsonArray([.. w.Select(x => (JsonNode)x)]) };
            if (tool == "concord_steward") a["action"] = "patches";
            if (apply != null) a["apply"] = apply;
            return McpServer.Prepare(tool, a);
        }
        foreach (var tool in new[] { "concord_steward", "concord_patches" })
        {
            var (yes, problem) = Of(tool, true, "refresh");
            Assert.True(yes != null ? yes.Outside!.Contains("WRITE the patches") && yes.Cmd!.Contains("--apply") : problem != null, tool + " asks first, or is not there: " + problem);
            foreach (var apply in new JsonNode[] { "true", 1, "yes" })
                Assert.False(Of(tool, apply, "refresh").Call is { } c && c.Cmd!.Contains("--apply") && c.Outside == null, $"{tool}: apply={apply.ToJsonString()} writes without a question");
            foreach (var word in new[] { "--apply", "--APPLY", "--apply=true", "--Apply" })
                Assert.True(Of(tool, null, "refresh", word) is var (call, _) && (call == null || call.Outside != null), $"{tool}: {word} among the words is no yes");
        }
    }

    /// <summary>A real 'concord mcp' and a client with a form: the question that reaches the user names the patch, and a no writes nothing.</summary>
    [Test]
    public static void The_form_of_a_real_server_names_the_patch_and_a_no_writes_nothing() => Night(() =>
    {
        using var sb = Faces();
        Face(sb, "NPC Overhaul", One1, "overhaul, new");
        Patches(sb, "refresh");
        var (before, key) = (Mods(sb), Json.Read<PatchReport>(PatchRefresh.PreviewFile(State(sb)))!.Key);
        foreach (var form in new[] { true, false })
        {
            var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "concord.exe"), "mcp")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false),
            };
            foreach (var v in new[] { "LOCALAPPDATA", "APPDATA", "USERPROFILE" }) Directory.CreateDirectory(psi.Environment[v] = Path.Combine(sb.Root, "pc", v));
            psi.Environment["CONCORD_OFFLINE"] = "1";
            foreach (var v in new[] { "CONCORD_WORKSPACE", "CONCORD_APPROVE_IN_CHAT" }) psi.Environment.Remove(v);
            string? question = null, answer = null;
            using var answered = new ManualResetEventSlim();
            using var p = Process.Start(psi)!;
            try
            {
                void Send(JsonObject m) { m["jsonrpc"] = "2.0"; lock (answered) { p.StandardInput.Write(m.ToJsonString() + "\n"); p.StandardInput.Flush(); } }
                p.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == null || JsonNode.Parse(e.Data) is not JsonObject o) return;
                    if (o["method"]?.ToString() == "elicitation/create")
                    {
                        question = o["params"]!["message"]!.ToString();
                        Send(new JsonObject { ["id"] = o["id"]!.DeepClone(), ["result"] = new JsonObject { ["action"] = "decline" } });
                    }
                    else if (o["id"]?.ToString() == "2") { answer = o["result"]?["content"]?[0]?["text"]?.ToString() ?? e.Data; answered.Set(); }
                };
                p.ErrorDataReceived += (_, _) => { };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                Send(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18",
                    ["capabilities"] = form ? new JsonObject { ["elicitation"] = new JsonObject() } : new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } } });
                Send(new JsonObject { ["method"] = "notifications/initialized" });
                Send(new JsonObject { ["id"] = 2, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "concord_steward", ["arguments"] = new JsonObject
                    { ["action"] = "patches", ["workspace"] = sb.Ws, ["args"] = new JsonArray("refresh"), ["apply"] = true, ["background"] = !form, ["confirm"] = "the user said yes" } } });
                Assert.True(answered.Wait(TimeSpan.FromSeconds(90)), "an answer");
            }
            finally
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                p.WaitForExit(5000);
            }
            if (form) Assert.Contains("did not approve", answer!, "the no is taken");
            else Assert.Contains("Nothing was done", answer!, "an app that cannot ask writes nothing, in the background neither");
            var said = form ? question ?? "" : answer!;
            Assert.Contains($"({FaceMod})", said, "the patch by name");
            Assert.Contains($"--shown {key}", said, "and for this preview");
            Assert.Equal(before, Mods(sb), "nothing is written");
        }
    });
}
