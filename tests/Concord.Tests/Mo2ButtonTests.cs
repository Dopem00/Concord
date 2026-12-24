using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>`concord connect mo2 --part button`: the Concord button copied into a made-up Mod Organizer, shown first, taken
/// out again, and never over a file Concord did not write.</summary>
public static class Mo2ButtonTests
{
    private sealed record Set(string Root, AppEnv Env, Mo2Button.Where At, string Source, string Window)
    {
        public string Folder => At.Folder!;
        public ConnectResult Run(bool undo = false, bool dry = false, bool yes = true) => Mo2Button.Run(undo, dry, yes, Env, At, Source, Window);
        public string State => Mo2Button.State(Env, Folder, Source, Window);
    }

    private static Set Make()
    {
        var t = Directory.CreateTempSubdirectory("concord-mo2button-").FullName;
        var source = Path.Combine(t, "Concord", "mo2-plugin", "concord");
        Directory.CreateDirectory(source);
        foreach (var f in new[] { "__init__.py", "button.py", "launch.py" }) File.WriteAllText(Path.Combine(source, f), "# " + f + "\n");
        var window = Path.Combine(t, "Concord", "ConcordDesktop.exe");
        File.WriteAllText(window, "");
        var mo2 = Path.Combine(t, "MO2");
        Directory.CreateDirectory(Path.Combine(mo2, "plugins"));
        File.WriteAllText(Path.Combine(mo2, "ModOrganizer.exe"), "");
        File.WriteAllText(Path.Combine(mo2, "ModOrganizer.ini"), "[General]\ngameName=Skyrim Special Edition\n");
        var env = new AppEnv(Path.Combine(t, "home"), Path.Combine(t, "Roaming"), Path.Combine(t, "Local"), _ => null);
        return new Set(t, env, Mo2Button.Find(new Instance(mo2), env, []), source, window);
    }

    [Test]
    public static void ShownFirstThenCopiedThenRemoved()
    {
        var s = Make();
        Assert.Equal(Path.Combine(s.Root, "MO2", "plugins", "concord"), s.Folder, "beside ModOrganizer.exe");
        var dry = s.Run(dry: true);
        Assert.Equal("dry-run", dry.State, "dry run");
        Assert.Equal(4, dry.Changes.Count, "three plugin files and the note");
        Assert.True(dry.Changes.All(c => c.Kind == "copy" && Path.IsPathFullyQualified(c.Target)), "each with its full path");
        Assert.Contains("start it again", dry.Message, "says to restart Mod Organizer");
        var ask = s.Run(yes: false);
        Assert.Equal("needs-yes", ask.State, "without --yes");
        Assert.Equal(2, ask.Exit, "exit 2");
        Assert.False(Directory.Exists(s.Folder), "nothing written yet");

        Assert.Equal("added", s.Run().State, "added");
        Assert.Equal(string.Join("|", dry.Changes.Select(c => c.Target).Order()), string.Join("|", Directory.GetFiles(s.Folder).Order()), "exactly the files shown");
        using (var note = JsonDocument.Parse(File.ReadAllText(Path.Combine(s.Folder, Mo2Button.Note))))
            Assert.Equal(s.Window, note.RootElement.GetProperty("window").GetString(), "the note names the window");
        Assert.Equal("already", s.Run().State, "a second time: already");
        Assert.Equal("ok", s.State, "state ok");

        // Python's compiled copies of the button's files go too
        var cache = Directory.CreateDirectory(Path.Combine(s.Folder, "__pycache__")).FullName;
        File.WriteAllText(Path.Combine(cache, "button.cpython-312.pyc"), "x");
        Assert.True(s.Run(undo: true, dry: true).Changes.Any(c => c.Target.EndsWith(".pyc")), "the .pyc is shown");
        Assert.True(Directory.Exists(s.Folder), "undo's dry run deletes nothing");
        Assert.Equal("removed", s.Run(undo: true).State, "removed");
        Assert.False(Directory.Exists(s.Folder), "the folder is gone");
        Assert.True(Directory.Exists(Path.Combine(s.Root, "MO2", "plugins")), "Mod Organizer's plugins folder stays");
        Assert.Equal("not-added", s.Run(undo: true).State, "nothing left to remove");
    }

    [Test]
    public static void AFolderConcordDidNotCopyIsLeftAlone()
    {
        var s = Make();
        Directory.CreateDirectory(s.Folder);
        var own = Path.Combine(s.Folder, "__init__.py");
        File.WriteAllText(own, "mine");
        Assert.Equal("exists-outside", s.Run().State, "add");
        Assert.Equal("exists-outside", s.Run(undo: true).State, "undo");
        Assert.Equal("mine", File.ReadAllText(own), "not touched");
        Assert.Equal(1, Directory.GetFiles(s.Folder).Length, "nothing added");
        Assert.Null(Mo2Button.Row(s.At, s.Env, s.Source, s.Window)!.Action, "the row offers nothing");
    }

    [Test]
    public static void AChangedFileIsNeverOverwrittenOrDeleted()
    {
        var s = Make();
        s.Run();
        var changed = Path.Combine(s.Folder, "button.py");
        File.WriteAllText(changed, "changed by hand");
        Assert.Equal("edited", s.Run().State, "add");
        Assert.Contains("--undo", Mo2Button.Row(s.At, s.Env, s.Source, s.Window)!.Action!, "the row offers Remove");
        var r = s.Run(undo: true);
        Assert.Equal("removed", r.State, "undo");
        Assert.Equal(1, r.Notes.Count, "names the file it left");
        Assert.Equal("button.py", string.Join("|", Directory.GetFiles(s.Folder).Select(Path.GetFileName)), "only the changed file is left");
        Assert.Equal("changed by hand", File.ReadAllText(changed), "as it was");
    }

    [Test]
    public static void ANewerConcordUpdatesItsOwnCopy()
    {
        var s = Make();
        s.Run();
        File.WriteAllText(Path.Combine(s.Source, "button.py"), "# newer\n");
        File.Delete(Path.Combine(s.Source, "launch.py"));
        Assert.Equal("old", s.State, "older copy");
        Assert.Equal("warn", Mo2Button.Row(s.At, s.Env, s.Source, s.Window)!.Status, "the row says so");
        Assert.Equal("added", s.Run().State, "copied again");
        Assert.Equal("# newer\n", File.ReadAllText(Path.Combine(s.Folder, "button.py")), "the new text");
        Assert.False(File.Exists(Path.Combine(s.Folder, "launch.py")), "a file the new version has not is gone");
        s.Run(undo: true);
        Assert.False(Directory.Exists(s.Folder), "and all of it can be removed");
    }

    [Test]
    public static void AStoppedCopyLeavesNothingOrATrueRecord()
    {
        var s = Make();
        // a folder where the note should go: the last copy fails
        s.Run();
        File.WriteAllText(Path.Combine(s.Source, "button.py"), "# newer\n");
        File.WriteAllText(Path.Combine(s.Source, "zz.py"), "# new file\n");
        Directory.CreateDirectory(Path.Combine(s.Folder, "zz.py"));
        Assert.Equal("failed", s.Run().State, "an update that cannot write");
        Directory.Delete(Path.Combine(s.Folder, "zz.py"));
        Assert.Equal("old", s.State, "half updated is still Concord's own, not 'edited'");
        Assert.Equal("added", s.Run().State, "and a second try finishes it");

        var t = Make();
        File.WriteAllText(Path.Combine(t.Root, "MO2", "plugins", "x"), "");
        Directory.Delete(Path.Combine(t.Root, "MO2", "plugins"), true);
        File.WriteAllText(Path.Combine(t.Root, "MO2", "plugins"), "a file, not a folder");
        var r = t.Run();
        Assert.Equal("failed", r.State, "no place to copy to");
        Assert.Equal(1, r.Exit, "exit 1");
    }

    [Test]
    public static void WithoutTheWindowOrModOrganizerItSaysSo()
    {
        var s = Make();
        Assert.Equal("unavailable", (s with { At = new Mo2Button.Where(null, "", ["here"]) }).Run().State, "no Mod Organizer found");
        Assert.Null(Mo2Button.Row(s.At, s.Env, s.Source, Path.Combine(s.Root, "no.exe")), "a command-line-only Concord has no such row");
        File.Delete(s.Window);
        Assert.Equal("unavailable", s.Run().State, "no window to open");
        Assert.False(Directory.Exists(s.Folder), "nothing copied");
    }

    [Test]
    public static void TheButtonsFilesAreBesideConcordExe()
    {
        var names = Directory.GetFiles(Mo2Button.Source).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal("__init__.py|button.py|concord.png|crashwatch.py|launch.py", string.Join("|", names), "mo2-plugin\\concord");
        Assert.False(Directory.Exists(Path.Combine(Mo2Button.Source, "concord_capture")), "Concord Capture is not part of it");
    }

    [Test]
    public static void ConcordCaptureInsideTheConcordFolderIsFound()
    {
        var plugins = Directory.CreateTempSubdirectory("concord-mo2plugins-").FullName;
        var dir = Path.Combine(plugins, "concord", "concord_capture");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "__init__.py"), "");
        Assert.Equal(dir, ToolChecks.FindPlugin(plugins, ToolChecks.Plugins.Single(p => p.Id == "concord_capture")), "concord\\concord_capture");
    }
}
