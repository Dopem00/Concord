using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>What the independent review of 0.2.2, part A (everything that writes or removes), found (24 Dec).</summary>
public static class Review022aTests
{
    private static void InTemp(Action<string> run)
    {
        var root = Directory.CreateTempSubdirectory("concord-review022a-").FullName;
        try { run(root); }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    // ---------------- one damaged record of a change (a power cut leaves an empty or cut file) ----------------

    [Test]
    public static void One_damaged_record_of_a_change_hides_no_other_and_stops_nothing() => InTemp(root =>
    {
        Put(Path.Combine(root, "ModOrganizer.ini"), "[General]\nselected_profile=Test\n");
        Directory.CreateDirectory(Path.Combine(root, "profiles", "Test"));
        var ws = Workspace.Init(new Concord.Core.Mo2.Instance(root), "Test");
        Json.Write(XfixWrite.FileOf(ws.StateDir, "a"), new XfixWriteSession { Id = "a" });
        Json.Write(LinkFix.FileOf(ws.StateDir, "a"), new LinkFixSession { Id = "a" });
        Json.Write(PluginUpdateApply.FileOf(ws.StateDir, "a"), new PuSession { Id = "a" });
        Json.Write(RedoApply.FileOf(ws.StateDir, "a"), new RedoSession { Id = "a" });
        string[] cut = [XfixWrite.FileOf(ws.StateDir, "b"), LinkFix.FileOf(ws.StateDir, "b"), PluginUpdateApply.FileOf(ws.StateDir, "b"), RedoApply.FileOf(ws.StateDir, "b")];
        Put(cut[0], "");
        foreach (var f in cut.Skip(1)) Put(f, "{ \"id\": \"b\", \"when\": \"2026-");

        Assert.Equal("a", XfixWrite.Changes(ws.StateDir).Single().Id, "xfix");
        Assert.Equal("a", LinkFix.Changes(ws.StateDir).Single().Id, "fixit");
        Assert.Equal("a", PluginUpdateApply.Changes(ws.StateDir).Single().Id, "plugin");
        Assert.Equal("a", RedoApply.Changes(ws.StateDir).Single().Id, "redo");
        // every command opens the workspace through this
        var said = HalfDone.Find(ws, null);
        foreach (var f in cut) Assert.True(said.Any(x => x.Text.Contains(f) && x.Text.Contains("cannot be read")), $"said: {f}");
    });

    // ---------------- the copy of a save is removed after the run: never the save itself ----------------

    [Test]
    public static void A_save_in_the_folder_of_the_copies_is_never_removed() => InTemp(root =>
    {
        var ess = Path.Combine(root, "resaver", "Save1", "Save1.ess");
        Put(ess, "save");
        Put(Path.ChangeExtension(ess, ".skse"), "co-save");
        try { ReSaver.Report(Path.Combine(root, "no-such.exe"), ess, Path.GetDirectoryName(ess)!, TimeSpan.FromSeconds(5)); }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
        Assert.True(File.Exists(ess), "the save is there");
        Assert.True(File.Exists(Path.ChangeExtension(ess, ".skse")), "its co-save too");
    });
}
