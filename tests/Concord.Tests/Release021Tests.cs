using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>The last review of 0.2.1 (24 Dec): a save is never removed, and one damaged record of a change stops nothing.</summary>
public static class Release021Tests
{
    private static void InTemp(Action<string> run)
    {
        var root = Directory.CreateTempSubdirectory("concord-release021-").FullName;
        try { run(root); }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private static string Said(Action run)
    {
        try { run(); return ""; }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException or System.ComponentModel.Win32Exception) { return e.Message; }
    }

    // ---------------- the copy of a save is removed after the run: never the save itself ----------------

    [Test]
    public static void A_save_in_the_folder_of_the_copies_is_never_removed() => InTemp(root =>
    {
        var ess = Path.Combine(root, "resaver", "Save1", "Save1.ess");
        Put(ess, "save");
        Put(Path.ChangeExtension(ess, ".skse"), "co-save");
        var said = Said(() => ReSaver.Report(Path.Combine(root, "no-such.exe"), ess, Path.GetDirectoryName(ess)!, TimeSpan.FromSeconds(5)));
        Assert.True(File.Exists(ess), "the save is there");
        Assert.True(File.Exists(Path.ChangeExtension(ess, ".skse")), "its co-save too");
        Assert.Contains("Move the save to another folder", said, "and what to do is said");
    });

    [Test]
    public static void A_save_reached_through_a_folder_link_is_never_removed() => InTemp(root =>
    {
        var ess = Path.Combine(root, "saves", "Save1.ess");
        Put(ess, "save");
        Put(Path.ChangeExtension(ess, ".skse"), "co-save");
        var link = Path.Combine(root, "copies");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(ess)}\"")
                   { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!) p.WaitForExit();
        Assert.True(File.Exists(Path.Combine(link, "Save1.ess")), "the link is there");
        try
        {
            Said(() => ReSaver.Report(Path.Combine(root, "no-such.exe"), ess, link, TimeSpan.FromSeconds(5)));
            Assert.True(File.Exists(ess), "the save is there");
            Assert.True(File.Exists(Path.ChangeExtension(ess, ".skse")), "its co-save too");
        }
        finally { Directory.Delete(link); }
    });

    [Test]
    public static void A_copy_left_by_a_run_that_was_cut_off_is_replaced() => InTemp(root =>
    {
        var ess = Path.Combine(root, "saves", "Save1.ess");
        var dir = Path.Combine(root, "resaver", "Save1");
        Put(ess, "save");
        Put(Path.Combine(dir, "Save1.ess"), "an older copy");
        Assert.Equal("save", File.ReadAllText(ReSaver.CopySave(ess, dir)), "the copy is the save of now");
        Assert.Equal("save", File.ReadAllText(ess), "the save is as it was");
    });

    // ---------------- one damaged record of a change (a power cut leaves an empty or cut file) ----------------

    [Test]
    public static void One_damaged_record_of_a_change_hides_no_other() => InTemp(state =>
    {
        string At(string dir, string id) => Path.Combine(dir, id + ".json");
        Json.Write(At(XfixWrite.SessionsDir(state), "a"), new XfixWriteSession { Id = "a" });
        Json.Write(At(LinkFix.SessionsDir(state), "a"), new LinkFixSession { Id = "a" });
        Json.Write(At(PluginUpdateApply.SessionsDir(state), "a"), new PuSession { Id = "a" });
        Json.Write(At(RedoApply.SessionsDir(state), "a"), new RedoSession { Id = "a" });
        foreach (var dir in new[] { XfixWrite.SessionsDir(state), LinkFix.SessionsDir(state), PluginUpdateApply.SessionsDir(state), RedoApply.SessionsDir(state) })
        {
            Put(At(dir, "b"), "");
            Put(At(dir, "c"), "{ \"id\": \"c\", \"when\": \"2026-");
        }
        Assert.Equal("a", XfixWrite.Changes(state).Single().Id, "xfix");
        Assert.Equal("a", LinkFix.Changes(state).Single().Id, "fixit");
        Assert.Equal("a", PluginUpdateApply.Changes(state).Single().Id, "plugin");
        Assert.Equal("a", RedoApply.Changes(state).Single().Id, "redo");
    });

    [Test]
    public static void Damaged_records_are_named_and_never_to_be_deleted()
    {
        using var sb = new Sandbox();
        foreach (var (dir, list, undo) in new (string, string[], string[])[]
                 {
                     ("xfix-changes", ["xfix", "changes"], ["xfix", "undo", "b"]),
                     ("linkfix-changes", ["fixit", "changes"], ["fixit", "undo", "b"]),
                     ("plugupd-changes", ["plugin", "changes"], ["plugin", "undo", "b"]),
                     ("redo-changes", ["redo", "undo"], ["redo", "undo", "b"]),
                     ("mo2-changes", ["mo2", "changes"], ["mo2", "undo", "b"]),
                 })
        {
            var file = sb.State(Path.Combine(dir, "b.json"));
            Put(file, "{ \"id\": \"b\", ");
            var (code, _, err) = sb.RunSplit(list);
            Assert.Equal(0, code, $"{dir}: the list still works: {err}");
            Assert.Contains(file, err, $"{dir}: the damaged record is named");
            var (undone, text) = sb.Run(undo);
            Assert.True(undone != 0 && text.Contains(file), $"{dir}: its undo says which file cannot be read: {text}");
            foreach (var said in new[] { err, text })
                Assert.True(!said.Contains("delete it and", StringComparison.OrdinalIgnoreCase) && said.Contains("Keep the file"), $"{dir}: never 'delete it': {said}");
            Assert.True(File.Exists(file), $"{dir}: and the record is still there");
        }
    }

    [Test]
    public static void A_damaged_record_of_an_undo_stops_no_list_of_mo2_changes() => InTemp(state =>
    {
        // change 1 was taken back by change 2, whose own record is cut off; 1 came from an install queue
        Json.Write(Path.Combine(state, "mo2-changes", "1.json"), new Mo2ChangeSession { Id = "1", Outcome = "undone (2)" });
        Put(Path.Combine(state, "mo2-changes", "2.json"), "{ \"id\": ");
        Json.Write(InstallQueue.DoneFile(state, "1"), new InstallQueueRun { Id = "1", Outcome = "ended" });
        var row = Mo2Edit.Changes(state).Single();
        Assert.Equal("1", row.Id, "the readable one is listed");
        Assert.False(row.CanUndo, "and nothing is guessed about it: " + row.Why);
    });

    [Test]
    public static void A_damaged_file_of_the_decision_library_hides_no_other() => InTemp(root =>
    {
        Json.Write(Path.Combine(root, "mods", "Good.json"), new Concord.Core.Decide.DecisionEntry { Format = Concord.Core.Decide.DecisionLibrary.Format });
        Put(Path.Combine(root, "mods", "Bad.json"), "{ \"format\": ");
        Put(Concord.Core.Decide.DecisionLibrary.WorldFile(root), "");
        var library = Concord.Core.Decide.DecisionLibrary.LoadLibrary([root], new Concord.Core.Util.RunLog { Quiet = true });
        Assert.True(library.Mods.Single().File.EndsWith("Good.json", StringComparison.Ordinal), "the readable one is there");
    });

    [Test]
    public static void No_damaged_file_is_told_to_be_deleted() => InTemp(root =>
    {
        foreach (var rel in new[] { "mo2-change.json", "mo2-queue.json", @"xfix-changes\1.json", "plugins.json" })
        {
            var file = Path.Combine(root, rel);
            Put(file, "{ \"id\": ");
            var said = Said(() => Json.Read<Mo2ChangeSession>(file)) + "\n" + Said(() => Json.ReadLines<Mo2ChangeSession>(file));
            Assert.Equal(2, said.Split('\n').Count(l => l.Contains(file) && l.Contains("damaged")), "both name the file: " + said);
            Assert.False(said.Contains("- delete it", StringComparison.OrdinalIgnoreCase), said);
        }
    });
}
