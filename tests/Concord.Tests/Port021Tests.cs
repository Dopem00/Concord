using Concord.Core.Mo2;
using Concord.Core.Recipes;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>The fixes of 0.2.1 after its review: undo records in a copied MO2 folder, a rollback over a changed list, the
/// crash report without names.</summary>
public static class Port021Tests
{
    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e, r) = (Console.Out, Console.Error, Concord.Cli.Program.RunningNow);
        Console.SetOut(sw);
        Console.SetError(sw);
        Concord.Cli.Program.RunningNow = () => [];
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); Concord.Cli.Program.RunningNow = r; }
    }

    /// <summary>An MO2 folder A with a patch mod in it, its Concord workspace, and what 'record' leaves in that workspace;
    /// then its copy B. The run gets A's patch folder, the state folder and the workspace of B.</summary>
    private static void Copied(Action<string, string> record, Action<string, string> run)
    {
        var root = Directory.CreateTempSubdirectory("concord-port021-").FullName;
        try
        {
            var a = Path.Combine(root, "A");
            var patch = Path.Combine(a, "mods", "Patch");
            Directory.CreateDirectory(patch);
            Directory.CreateDirectory(Path.Combine(a, "profiles", "Test"));
            var game = Directory.CreateDirectory(Path.Combine(root, "game", "Data")).Parent!.FullName;
            File.WriteAllText(Path.Combine(a, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
            File.WriteAllText(Path.Combine(a, "profiles", "Test", "modlist.txt"), "+Patch\r\n");
            File.WriteAllText(Path.Combine(a, "profiles", "Test", "plugins.txt"), "");
            File.WriteAllText(Path.Combine(a, "profiles", "Test", "loadorder.txt"), "");
            File.WriteAllText(Path.Combine(patch, "Patch.esp"), "new");
            var ws = Workspace.Init(new Instance(a), "Test");
            record(patch, ws.Root);
            var b = Path.Combine(root, "B");
            foreach (var f in Directory.GetFiles(a, "*", SearchOption.AllDirectories))
            {
                var t = Path.Combine(b, Path.GetRelativePath(a, f));
                Directory.CreateDirectory(Path.GetDirectoryName(t)!);
                File.Copy(f, t);
            }
            var wsB = Path.Combine(b, Path.GetRelativePath(a, ws.Root));
            // as after 'concord init' in the copy: it reads the copy's own lists
            var cfg = Path.Combine(wsB, "workspace.json");
            File.WriteAllText(cfg, File.ReadAllText(cfg).Replace(a.Replace("\\", "\\\\"), b.Replace("\\", "\\\\")));
            run(patch, wsB);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static void Refused(string what, Action<string, string> record, params string[] args) => Copied(record, (patch, ws) =>
    {
        var (_, text) = Cli([.. args, "--workspace", ws]);
        Assert.Equal("new", File.Exists(Path.Combine(patch, "Patch.esp")) ? File.ReadAllText(Path.Combine(patch, "Patch.esp")) : "gone", $"{what}: the original's file stays ({text.Trim()})");
        Assert.Contains("another MO2 folder", text, $"{what}: and why");
    });

    private static string Sha(string patch) => Ledger.Sha256(Path.Combine(patch, "Patch.esp"))!;
    private static void State(string ws, string dir, string id, object s) => Json.Write(Path.Combine(ws, "state", dir, id + ".json"), s);

    [Test]
    public static void A_link_fix_of_the_original_is_not_undone_from_the_copy() => Refused("fixit undo", (patch, ws) =>
        State(ws, "linkfix-changes", "x1", new LinkFixSession { Id = "x1", ModDir = patch, Plugin = "Patch.esp", Sha = Sha(patch) }), "fixit", "undo", "x1", "--apply");

    [Test]
    public static void An_xedit_patch_of_the_original_is_not_undone_from_the_copy() => Refused("xfix undo", (patch, ws) =>
        State(ws, "xfix-changes", "x1", new XfixWriteSession { Id = "x1", ModDir = patch, Plugin = "Patch.esp", Sha = Sha(patch) }), "xfix", "undo", "x1", "--apply");

    [Test]
    public static void A_plugin_update_of_the_original_is_not_undone_from_the_copy() => Refused("plugin undo", (patch, ws) =>
        State(ws, "plugupd-changes", "x1", new PuSession { Id = "x1", ModDir = patch, Plugin = "Patch.esp", Written = Path.Combine(patch, "Patch.esp"), Sha = Sha(patch) }), "plugin", "undo", "x1", "--yes");

    [Test]
    public static void A_redo_of_the_original_is_not_undone_from_the_copy() => Refused("redo undo", (patch, ws) =>
    {
        var old = Path.Combine(ws, "old.esp");
        File.WriteAllText(old, "old");
        State(ws, "redo-changes", "x1", new RedoSession { Id = "x1", Files = [new RedoWritten { Id = "e1", Path = Path.Combine(patch, "Patch.esp"), Backup = old, Before = Ledger.Sha256(old), After = Sha(patch) }] });
    }, "redo", "undo", "x1", "--yes");

    [Test]
    public static void A_recipe_of_the_original_is_not_undone_from_the_copy() => Refused("recipe undo", (patch, ws) =>
        Json.Write(Path.Combine(RecipeWriter.JournalDir(Workspace.Open(ws)), "x1.json"),
            new RecipeJournal("x1", "2026-12-22T10:00:00", "Patch", patch, false, false, [new RecipeWritten("Patch.esp", "add", Sha(patch), null, null)])), "recipe", "undo", "x1", "--apply");

    [Test]
    public static void A_dark_face_fix_of_the_original_is_not_undone_from_the_copy() => Refused("darkface undo", (patch, ws) =>
        Json.Write(Path.Combine(DarkFace.Dir(Workspace.Open(ws)), "journal", "x1.json"),
            new FaceJournal("x1", patch, false, false, [new FaceWritten("Patch.esp", Sha(patch), null, "Patch")])), "darkface", "undo");

    private static string ModList(string patch) => Path.Combine(patch, "..", "..", "profiles", "Test", "modlist.txt");

    private static void Begin(string patch, string ws)
    {
        var (code, text) = Cli("mo2", "begin", "--reason", "test", "--lock", Path.Combine(ws, "lock.txt"), "--workspace", ws);
        Assert.Equal(0, code, "begin: " + text);
        File.WriteAllText(ModList(patch), "-Patch\r\n");
    }

    [Test]
    public static void A_list_change_of_the_original_is_not_undone_from_the_copy() => Copied((patch, ws) =>
    {
        Begin(patch, ws);
        var (code, text) = Cli("mo2", "end", "--accept", "--workspace", ws);
        Assert.Equal(0, code, "end: " + text);
    }, (patch, ws) =>
    {
        var id = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(ws, "state", "mo2-changes"), "*.json").Single());
        var (_, text) = Cli("mo2", "undo", id, "--apply", "--workspace", ws);
        Assert.Contains("-Patch", File.ReadAllText(ModList(patch)), "the original's list stays: " + text);
        Assert.Contains("another MO2 folder", text, "and why");
    });

    [Test]
    public static void An_open_list_change_of_the_original_is_not_rolled_back_from_the_copy() => Copied(Begin, (patch, ws) =>
    {
        foreach (var verb in new[] { "end", "rollback" })
        {
            var (code, text) = Cli("mo2", verb, verb == "end" ? "--accept" : "--force", "--workspace", ws);
            Assert.Equal(1, code, verb + ": " + text);
            Assert.Contains("-Patch", File.ReadAllText(ModList(patch)), "the original's list stays");
            Assert.Contains("another MO2 folder", text, "and why");
            Assert.Contains("mo2-change.json", text, "and the way on");
        }
    });

    [Test]
    public static void A_rollback_over_a_changed_list_asks_for_force() => Copied((patch, ws) =>
    {
        Begin(patch, ws);
        var (code, text) = Cli("mo2", "rollback", "--workspace", ws);
        Assert.Equal(1, code, "refused: " + text);
        Assert.Contains("-Patch", File.ReadAllText(ModList(patch)), "nothing written");
        Assert.Contains("modlist.txt changed since", text, "what changed");
        Assert.Contains("--force", text, "and how to go on");
        Assert.Equal(1, text.Trim().Split('\n').Length, "in one line");
        (code, text) = Cli("mo2", "rollback", "--force", "--workspace", ws);
        Assert.Equal(0, code, "with --force: " + text);
        Assert.Contains("+Patch", File.ReadAllText(ModList(patch)), "the old list is back");
        // nothing changed since: no question
        (code, text) = Cli("mo2", "begin", "--reason", "test", "--lock", Path.Combine(ws, "lock.txt"), "--workspace", ws);
        Assert.Equal(0, code, "begin again: " + text);
        (code, text) = Cli("mo2", "rollback", "--workspace", ws);
        Assert.Equal(0, code, "an unchanged list needs no --force: " + text);
    }, (_, _) => { });

    [Test]
    public static void The_crash_report_file_has_no_user_name() => Copied((patch, ws) =>
    {
        var (o, e, r) = (Console.Out, Console.Error, Concord.Cli.Program.RunningNow);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        Concord.Cli.Program.RunningNow = () => throw new FormatException(@"cannot read C:\Users\Jane Smith\Mods\x.txt");
        try { Concord.Cli.Program.Dispatch(["mo2", "rollback", "--workspace", ws]); }
        finally { Console.SetOut(o); Console.SetError(e); Concord.Cli.Program.RunningNow = r; }
        var report = File.ReadAllText(Path.Combine(UserFolders.LocalAppData(), "Concord", "last-error.txt"));
        Assert.Contains("cannot read", report, "this crash");
        Assert.False(report.Contains("Smith"), "no part of the user's name: " + report[..Math.Min(300, report.Length)]);
    }, (_, _) => { });

    [Test]
    public static void A_calls_pattern_that_is_none_is_said_not_a_bug() => Copied((patch, ws) =>
    {
        var (code, text) = Cli("pex", "Some", "--calls", "[", "--workspace", ws);
        Assert.Equal(1, code, text);
        Assert.Contains("not a pattern", text, "in words");
        Assert.False(text.Contains("this is a bug in Concord"), "no bug report");
    }, (_, _) => { });

    [Test]
    public static void A_plugin_named_with_a_local_letter_reads_as_mo2_writes_it() => Copied((patch, ws) =>
    {
        var ansi = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(0)!;
        var name = ansi.GetString([0xFE]) + "x.esp"; // a letter of this Windows' code page (ş on a Turkish one)
        var profile = Path.Combine(patch, "..", "..", "profiles", "Test");
        File.WriteAllBytes(Path.Combine(profile, "plugins.txt"), ansi.GetBytes("*" + name + "\r\n"));
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), name + "\r\n");
        var p = Workspace.Open(ws).OpenProfile(new Instance(Path.Combine(patch, "..", "..")));
        Assert.True(p.Plugins().Any(x => x.Name == name && x.Active), "found, active");
    }, (_, _) => { });
}
