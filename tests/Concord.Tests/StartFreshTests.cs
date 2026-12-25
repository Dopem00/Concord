using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>'concord workspace fresh' and 'remove-data' on a made-up PC: what goes, what stays, what is refused. The Recycle
/// Bin is a folder and the running programs are a list; nothing of the test machine is read or moved.</summary>
public static class StartFreshTests
{
    internal sealed class Pc : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-fresh-").FullName;
        public readonly AppEnv Env;
        public string Mo2 => Path.Combine(Root, "MO2");
        public string Ws => Path.Combine(Mo2, "Concord", "Main");
        public string Second => Path.Combine(Mo2, "Concord", "Second");
        public string Home => Path.Combine(Root, "Local", "Concord");
        public string Bin => Path.Combine(Root, "bin");
        public List<OwnProcess> Running = [];
        public string? NoBin;
        public Action<string>? Before;
        private readonly (Action<string>, Func<string, string?>, Func<List<OwnProcess>>, TimeSpan) _was = (OwnData.Recycle, OwnData.NoBin, OwnData.Processes, OwnData.Patience);

        public Pc()
        {
            foreach (var d in new[] { "home", "Roaming", "Local", "tmp", "bin", "game/Data" }) Directory.CreateDirectory(Path.Combine(Root, d));
            Write("MO2/ModOrganizer.exe", "");
            Write("MO2/ModOrganizer.ini", $"[General]\ngameName=Skyrim Special Edition\ngamePath={Root.Replace('\\', '/')}/game\nselected_profile=Main\n");
            foreach (var p in new[] { "Main", "Second" }) { Write($"MO2/profiles/{p}/modlist.txt", "+Better Rocks\n"); Write($"MO2/profiles/{p}/plugins.txt", ""); }
            Write("MO2/mods/Better Rocks/rocks.ini", "[a]\nb=1\n");
            Write("MO2/mods/Concord - Main/meta.ini", "[General]\n");
            Env = new AppEnv(Path.Combine(Root, "home"), Path.Combine(Root, "Roaming"), Path.Combine(Root, "Local"), _ => null);
            foreach (var (ws, p) in new[] { (Ws, "Main"), (Second, "Second") })
            {
                Workspace.Init(new Instance(Mo2), p, ws);
                foreach (var f in new[] { "cache/hashes.json", "state/inventory.json", "ledger/changes.jsonl", "installs/installs.jsonl", "answers/a.json", "decisions/d.json", "logs/x.log" })
                    Write(Path.GetRelativePath(Root, ws) + "/" + f, "{}");
            }
            Write("MO2/Concord/library/maps/m.json", "{}");
            Write("Local/Concord/last-workspace.txt", Ws);
            Write("Local/Concord/tools.json", "{}");
            Write("Local/Concord/gui/settings.json", "{}");
            Write("Local/Concord/WebView2/EBWebView/x", "x");
            Write("tmp/concord-linkfix-0123456789abcdef0123456789abcdef.jsonl", "x");
            Write("tmp/concord-notes-of-mine.txt", "x");
            var n = 0;
            OwnData.Recycle = p =>
            {
                Before?.Invoke(p);
                TestSupport.Fence.Own(Root, p, orHome: true); // OwnData.DoFresh(pc.Ws) alone takes the user folders of the whole run
                var to = Path.Combine(Bin, (n++).ToString());
                if (Directory.Exists(p)) Directory.Move(p, to); else File.Move(p, to);
            };
            OwnData.NoBin = _ => NoBin;
            OwnData.Processes = () => Running;
            OwnData.Patience = TimeSpan.Zero;
        }

        public void Write(string rel, string text)
        {
            var file = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        public OwnData.Where At(bool window = false, string? workspace = null) =>
            new(Env, Path.Combine(Root, "tmp"), Path.Combine(Root, "Program", "concord.exe"), Path.Combine(Root, "Program", "plugin"), Workspaces: workspace == null ? null : [workspace], FromWindow: window);

        public void Undo(string ws, string outcome = "done") => Write(Path.GetRelativePath(Root, ws) + "/state/mo2-changes/1.json", $"{{\"outcome\":\"{outcome}\"}}");

        /// <summary>Every file outside the bin with its text: the proof that nothing was touched.</summary>
        public string All() => string.Join("\n", Directory.EnumerateFiles(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(f => !f.StartsWith(Bin, StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).StartsWith(".write.lock", StringComparison.Ordinal)).Order().Select(f => f + "=" + File.ReadAllText(f)));

        /// <summary>What is still there of Concord, for a failure's text.</summary>
        public string Rest() => string.Join("; ", new[] { Path.Combine(Mo2, "Concord"), Home }.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories).Prepend(d)).Select(f => f[Root.Length..]));

        public bool Has(string rel) => File.Exists(Path.Combine(Root, rel)) || Directory.Exists(Path.Combine(Root, rel));

        public void Dispose()
        {
            (OwnData.Recycle, OwnData.NoBin, OwnData.Processes, OwnData.Patience) = _was;
            foreach (var l in Directory.EnumerateDirectories(Root, "*", new EnumerationOptions { RecurseSubdirectories = false }).Append(Path.Combine(Ws, "xfix")).Append(Path.Combine(Mo2, "Concord", "Linked")))
                if (Directory.Exists(l) && new DirectoryInfo(l).LinkTarget != null) Directory.Delete(l);
            Directory.Delete(Root, true);
        }
    }

    internal static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "the junction is there");
    }

    // ---------------- start fresh ----------------

    [Test]
    public static void LookingChangesNothing()
    {
        using var pc = new Pc();
        var before = pc.All();
        var fresh = OwnData.Fresh(pc.Ws);
        var remove = OwnData.Remove(pc.At());
        Assert.Equal(before, pc.All(), "nothing written, nothing moved");
        Assert.True(fresh.Goes.Count > 0 && remove.Goes.Count > 0, "both name what goes");
        Assert.True(fresh.Goes.All(g => Path.IsPathFullyQualified(g.Path)), "with the full path");
        Assert.Equal(2L, fresh.Goes.Single(g => g.Path.EndsWith("cache")).Bytes, "and the size");
        Assert.True(fresh.LastLooked != null, "when the list was last read");
        Assert.True(fresh.Stays.Any(s => s.Path.EndsWith("Concord - Main")), "a mod made with Concord is named as staying");
    }

    [Test]
    public static void FreshForgetsThisListAndNoOther()
    {
        using var pc = new Pc();
        // a test before this one that asked houseCARL leaves its note in the tests' home, and it would go to the bin too
        if (Path.Combine(Concord.Core.Util.UserFolders.LocalAppData(), "Concord", "housecarl-binding.json") is var note && File.Exists(note)) File.Delete(note);
        var r = OwnData.DoFresh(pc.Ws);
        Assert.Equal("done", r.State, r.Message);
        Assert.False(File.Exists(Path.Combine(pc.Ws, "state", "inventory.json")), "the old results are gone");
        Assert.True(File.Exists(Path.Combine(pc.Ws, "installs", "installs.jsonl")), "the install history stays: all profiles use it");
        Assert.True(File.Exists(Path.Combine(pc.Ws, "answers", "a.json")), "your answers stay: not ticked");
        Assert.True(File.Exists(Path.Combine(pc.Ws, "decisions", "d.json")), "your decisions stay: not ticked");
        Assert.Equal("Main", Workspace.Open(pc.Ws).Config.Profile, "the list can be used at once");
        Assert.True(File.Exists(Path.Combine(pc.Second, "state", "inventory.json")), "the other list is as it was");
        Assert.True(pc.Has("Local/Concord/tools.json") && pc.Has("Local/Concord/gui/settings.json") && pc.Has("MO2/Concord/library/maps/m.json"), "settings, tools and the shared library stay");
        Assert.True(pc.Has("MO2/mods/Better Rocks/rocks.ini") && pc.Has("MO2/mods/Concord - Main/meta.ini"), "no mod is touched");
        Assert.Equal(1, Directory.EnumerateFileSystemEntries(pc.Bin).Count(), "one thing in the Recycle Bin");
        Assert.False(Directory.EnumerateDirectories(pc.Ws, "Concord data *").Any(), "no folder left from the move");
    }

    [Test]
    public static void FreshWithDecisionsTakesTheWholeFolder()
    {
        using var pc = new Pc();
        File.Delete(Path.Combine(pc.Ws, "installs", "installs.jsonl"));     // an install history would stay
        Assert.Equal("done", OwnData.DoFresh(pc.Ws, decisions: true).State, "done");
        Assert.False(File.Exists(Path.Combine(pc.Ws, "answers", "a.json")), "ticked: the answers go");
        Assert.True(File.Exists(Path.Combine(pc.Bin, "0", "workspace.json")), "the whole folder lies in the bin, ready to be put back");
        Assert.Equal("Main", Workspace.Open(pc.Ws).Config.Profile, "and an empty one is there");
        Assert.Equal("done", OwnData.DoFresh(pc.Ws, decisions: true).State, "a second time works too");
    }

    [Test]
    public static void TheUndoListIsKeptUnlessToldOtherwise()
    {
        using var pc = new Pc();
        Assert.Equal(0, OwnData.Fresh(pc.Ws).Undoable, "nothing to undo yet");
        Assert.False(OwnData.Fresh(pc.Ws).KeepUndo, "so nothing is kept for it");
        pc.Undo(pc.Ws, "undone 2026-12-01");
        Assert.Equal(0, OwnData.Fresh(pc.Ws).Undoable, "an undone change is no change");
        pc.Undo(pc.Ws);
        var plan = OwnData.Fresh(pc.Ws);
        Assert.Equal(1, plan.Undoable, "one change can be undone");
        Assert.True(plan.KeepUndo, "kept without being asked");
        Assert.Equal("done", OwnData.DoFresh(pc.Ws).State, "done");
        Assert.True(File.Exists(Path.Combine(pc.Ws, "state", "mo2-changes", "1.json")) && File.Exists(Path.Combine(pc.Ws, "ledger", "changes.jsonl")), "the undo list is there");
        Assert.False(File.Exists(Path.Combine(pc.Ws, "state", "inventory.json")), "the results are not");
        pc.Write("MO2/Concord/Main/state/mo2-changes/1.json", "no json");
        Assert.Equal(1, OwnData.Fresh(pc.Ws).Undoable, "a record nobody can read counts");
        Assert.Equal("done", OwnData.DoFresh(pc.Ws, keepUndo: false).State, "done");
        Assert.False(File.Exists(Path.Combine(pc.Ws, "state", "mo2-changes", "1.json")), "told so: gone");
    }

    [Test]
    public static void NoFolderWithoutProof()
    {
        using var pc = new Pc();
        pc.Write("MO2/Concord/NoMarker/cache/x", "x");
        pc.Write("MO2/Concord/BadMarker/workspace.json", "{\"a\":1}");
        pc.Write("Mine/holiday.txt", "x");
        File.Copy(Path.Combine(pc.Ws, "workspace.json"), Path.Combine(pc.Root, "Mine", "workspace.json"));
        File.Copy(Path.Combine(pc.Ws, "workspace.json"), Path.Combine(pc.Mo2, "workspace.json"));
        Junction(Path.Combine(pc.Mo2, "Concord", "Linked"), pc.Second);
        var before = pc.All();
        foreach (var d in new[] { "MO2/Concord/NoMarker", "MO2/Concord/BadMarker", "Mine", "MO2", "MO2/Concord/Linked" })
        {
            var r = OwnData.DoFresh(Path.Combine(pc.Root, d), false, true);
            Assert.Equal("refused", r.State, d);
            Assert.True(r.Message.Length > 20, "with the reason");
        }
        Assert.Equal(before, pc.All(), "nothing was touched");
    }

    [Test]
    public static void ForeignFilesAndLinksStay()
    {
        using var pc = new Pc();
        pc.Write("MO2/Concord/Main/my notes.txt", "mine");
        Junction(Path.Combine(pc.Ws, "xfix"), Path.Combine(pc.Mo2, "mods"));
        Assert.Equal("done", OwnData.DoFresh(pc.Ws, false, true).State, "done");
        Assert.True(File.Exists(Path.Combine(pc.Ws, "my notes.txt")), "a file Concord did not make stays");
        Assert.True(Directory.Exists(Path.Combine(pc.Ws, "xfix")) && pc.Has("MO2/mods/Better Rocks/rocks.ini"), "a link is not followed and not moved");
        Assert.True(OwnData.Fresh(pc.Ws).Stays.Any(s => s.Path.EndsWith("xfix")), "and it is named");
    }

    [Test]
    public static void AFailureHalfwayPutsEverythingBack()
    {
        using var pc = new Pc();
        pc.Undo(pc.Ws);
        var before = pc.All();
        using (File.Open(Path.Combine(pc.Ws, "state", "inventory.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var r = OwnData.DoFresh(pc.Ws, keepUndo: false);
            Assert.Equal("failed", r.State, "a file in use");
            Assert.Equal(1, r.Exit, "exit code");
        }
        Assert.Equal(before, pc.All(), "all as it was");
        pc.Before = _ => throw new IOException("the bin said no");
        Assert.Equal("failed", OwnData.DoFresh(pc.Ws).State, "the bin refused");
        pc.Before = null;
        Assert.Equal(before, pc.All(), "all as it was");
        pc.NoBin = "This drive has no Recycle Bin";
        var none = OwnData.DoFresh(pc.Ws);
        Assert.Equal("refused", none.State, "no bin: nothing is deleted for good");
        Assert.Contains(pc.Ws, none.Message, "and the folder is named");
        Assert.Equal(before, pc.All(), "all as it was");
    }

    [Test]
    public static void RefusedWhileConcordIsAtWork()
    {
        using var pc = new Pc();
        var before = pc.All();
        pc.Running = [new(900001, "claude", null, 1), new(900002, "concord", null, 900001)];
        var r = OwnData.DoFresh(pc.Ws);
        Assert.Equal("refused", r.State, "an AI app's Concord");
        Assert.Contains("close Claude", r.Message, "says what to close");
        pc.Running = [new(900003, "ConcordDesktop", null, 1)];
        Assert.Contains("window", OwnData.DoFresh(pc.Ws).Message, "the window beside a terminal");
        pc.Running = [new(900003, "ConcordDesktop", null, 1), new(Environment.ProcessId, "concord", null, 900003)];
        Assert.Equal(0, OwnData.Fresh(pc.Ws).Blockers.Count, "the window that runs this command is no obstacle");
        pc.Running = [new(900004, "ModOrganizer", null, 1)];
        Assert.Equal(0, OwnData.Fresh(pc.Ws).Blockers.Count, "Mod Organizer may be open for a fresh start");
        Assert.Contains("Mod Organizer", OwnData.DoRemove(pc.At()).Message, "but not to remove everything");
        pc.Running = [];
        using (WorkspaceLock.Acquire(pc.Ws, TimeSpan.FromSeconds(1), who: "concord extract"))
            Assert.Contains("working", OwnData.DoFresh(pc.Ws).Message, "a running job");
        pc.Write("MO2/Concord/Main/state/mo2-change.json", "{}");
        Assert.Contains("not finished", OwnData.DoFresh(pc.Ws).Message, "an open change to Mod Organizer");
        File.Delete(Path.Combine(pc.Ws, "state", "mo2-change.json"));
        pc.Write("Local/Concord/perf/state.json", "{}");
        Assert.Contains("Performance mode", OwnData.DoRemove(pc.At()).Message, "performance mode");
        File.Delete(Path.Combine(pc.Home, "perf", "state.json"));
        Assert.Equal(before, pc.All(), "nothing was touched in all of this");
    }

    [Test]
    public static void OnlyWhatWasShown()
    {
        using var pc = new Pc();
        var token = OwnData.Fresh(pc.Ws).Token;
        pc.Write("MO2/Concord/Main/runs/new/log.txt", "x");
        Assert.Equal(token, OwnData.Fresh(pc.Ws).Token, "a file more in a folder that was shown is the same list");
        pc.Undo(pc.Ws);
        Assert.Equal("refused", OwnData.DoFresh(pc.Ws, expect: token).State, "a change to undo came up since: look again");
        Assert.Equal("done", OwnData.DoFresh(pc.Ws, expect: OwnData.Fresh(pc.Ws).Token).State, "looked again");
    }

    // ---------------- remove Concord's data ----------------

    [Test]
    public static void RemoveLeavesNothingOfConcord()
    {
        using var pc = new Pc();
        var r = OwnData.DoRemove(pc.At());
        Assert.Equal("done", r.State, r.Message + string.Join("; ", r.Left));
        Assert.False(pc.Has("MO2/Concord"), "both lists and the library, and the empty folder");
        Assert.False(pc.Has("Local/Concord"), "the settings: " + pc.Rest());
        Assert.False(pc.Has("tmp/concord-linkfix-0123456789abcdef0123456789abcdef.jsonl"), "a work file");
        Assert.True(pc.Has("tmp/concord-notes-of-mine.txt"), "a file that only sounds like it stays");
        Assert.True(pc.Has("MO2/mods/Concord - Main/meta.ini") && pc.Has("MO2/ModOrganizer.ini") && pc.Has("MO2/profiles/Main/modlist.txt"), "mods and profiles stay");
        Assert.Equal(0, OwnData.Remove(pc.At()).Goes.Count, "a second look finds nothing");
    }

    [Test]
    public static void RemoveKnowsTheNotesOnStartedToolsAndTheLentDotNet()
    {
        using var pc = new Pc();
        pc.Write("Local/Concord/tools-started.json", "{}");
        pc.Write("Local/Concord/tools-newer.json", "{}");
        pc.Write("Local/Concord/tools-newer.json.lock", "");
        pc.Write("Local/Concord/dotnet/10.0.1-0123abcd/host/fxr/10.0.1/hostfxr.dll", "x");
        var plan = OwnData.Remove(pc.At());
        Assert.False(plan.Stays.Any(x => x.Path.Contains("tools-started.json") || x.Path.EndsWith("dotnet")), "both are Concord's own");
        var r = OwnData.DoRemove(pc.At());
        Assert.Equal("done", r.State, r.Message + string.Join("; ", r.Left));
        Assert.False(pc.Has("Local/Concord"), "nothing is left: " + pc.Rest());
    }

    [Test]
    public static void RemoveKeepsTheUndoListOfTheListThatHasOne()
    {
        using var pc = new Pc();
        pc.Undo(pc.Ws);
        var r = OwnData.DoRemove(pc.At());
        Assert.Equal("done", r.State, "done");
        Assert.Contains(pc.Ws, r.Message, "says where the undo list is: Concord's own note of it is gone");
        Assert.True(File.Exists(Path.Combine(pc.Ws, "state", "mo2-changes", "1.json")) && File.Exists(Path.Combine(pc.Ws, "workspace.json")), "the undo list and whose it is");
        Assert.False(Directory.Exists(Path.Combine(pc.Ws, "answers")), "nothing else of it");
        Assert.False(Directory.Exists(pc.Second), "the list without changes goes whole");
        Assert.Equal("done", OwnData.DoRemove(pc.At(workspace: pc.Ws), keepUndo: false).State, "now without");
        Assert.False(pc.Has("MO2/Concord"), "all gone: " + pc.Rest());
    }

    [Test]
    public static void RemoveTakesTheButtonAndTheAiAppsOutFirst()
    {
        using var pc = new Pc();
        pc.Write("Program/mo2-plugin/concord/__init__.py", "#\n");
        pc.Write("Program/ConcordDesktop.exe", "");
        var button = Mo2Button.Run(false, false, true, pc.Env, Mo2Button.Find(new Instance(pc.Mo2), pc.Env, []), Path.Combine(pc.Root, "Program", "mo2-plugin", "concord"), Path.Combine(pc.Root, "Program", "ConcordDesktop.exe"));
        Assert.True(pc.Has("MO2/plugins/concord"), button.Message);
        pc.Write("home/.codex/config.toml", "model = \"x\"\n");
        pc.Write("Program/concord.exe", "");
        var at = pc.At();
        var add = Connect.Run("codex", "server", false, false, true, false, false, pc.Env, at.ConcordExe, at.PluginDir, null, false);
        Assert.Contains("concord", File.ReadAllText(Path.Combine(pc.Root, "home", ".codex", "config.toml")), add.Message);
        Assert.Equal(2, OwnData.Remove(at).Goes.Count(g => g.Group == "connection" && g.Files == 0), "the button and the Codex entry are shown");
        var r = OwnData.DoRemove(at);
        Assert.Equal("done", r.State, r.Message + string.Join("; ", r.Left));
        Assert.False(pc.Has("MO2/plugins/concord"), "the button is out");
        Assert.Equal("model = \"x\"", File.ReadAllText(Path.Combine(pc.Root, "home", ".codex", "config.toml")).Trim(), "Codex's file is as it was");
        Assert.Equal(1, Directory.EnumerateFiles(Path.Combine(pc.Root, "home", ".codex")).Count(), "and no copies lie beside it");
        Assert.False(pc.Has("Local/Concord"), "the record goes last");
    }

    [Test]
    public static void TheProgramItselfIsNamedNotTouched()
    {
        using var pc = new Pc();
        // unpacked into the Mod Organizer folder: program and lists share <MO2>\Concord
        pc.Write("MO2/Concord/concord.exe", "x");
        pc.Write("MO2/Concord/library/maps/shipped.json", "{}");
        var plan = OwnData.Remove(pc.At());
        Assert.True(plan.Stays.Any(s => s.Path == Path.Combine(pc.Mo2, "Concord") && s.Why.Contains("yourself")), "says to delete the program folder by hand");
        Assert.Equal("done", OwnData.DoRemove(pc.At()).State, "done");
        Assert.True(pc.Has("MO2/Concord/concord.exe") && pc.Has("MO2/Concord/library/maps/shipped.json"), "the program is whole");
        Assert.False(pc.Has("MO2/Concord/Main"), "the lists are gone");
    }

    [Test]
    public static void AFolderTheUserPickedOnlyWhenAllOfItIsConcords()
    {
        using var pc = new Pc();
        var own = Path.Combine(pc.Root, "Picked");
        Directory.Delete(pc.Second, true);
        Workspace.Init(new Instance(pc.Mo2), "Second", own);
        pc.Write("Picked/photo.png", "x");
        var plan = OwnData.Remove(pc.At(workspace: own));
        Assert.False(plan.Goes.Any(g => g.Path.StartsWith(own)), "nothing of it goes");
        Assert.Contains("photo.png", plan.Stays.Single(s => s.Path == own).Why, "and the reason is told");
        File.Delete(Path.Combine(own, "photo.png"));
        Assert.Equal("done", OwnData.DoRemove(pc.At(workspace: own)).State, "done");
        Assert.False(Directory.Exists(own), "nothing foreign in it: it goes");
    }

    [Test]
    public static void TheWindowsOwnFilesGoWhenItIsClosed()
    {
        using var pc = new Pc();
        Assert.True(OwnData.Remove(pc.At(true)).Goes.Any(g => g.Path.EndsWith("WebView2")), "shown from the start");
        Assert.Equal("done", OwnData.DoRemove(pc.At(true)).State, "done");
        Assert.True(pc.Has("Local/Concord/gui/settings.json") && pc.Has("Local/Concord/WebView2"), "still in use by the window");
        Assert.False(pc.Has("Local/Concord/tools.json"), "the rest is gone");
        pc.Running = [new(900003, "ConcordDesktop", null, 1)];
        Assert.Equal("refused", OwnData.WindowFiles(pc.Env, 0, TimeSpan.Zero).State, "opened again: they stay");
        pc.Running = [];
        Assert.Equal("done", OwnData.WindowFiles(pc.Env, 0, TimeSpan.Zero).State, "closed");
        Assert.False(pc.Has("Local/Concord"), "nothing left: " + pc.Rest());
    }

    // ---------------- the command line ----------------

    internal static (int Code, string Text) Cli(Pc pc, params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        var vars = new[] { ("LOCALAPPDATA", "Local"), ("APPDATA", "Roaming"), ("USERPROFILE", "home"), ("TEMP", "tmp"), ("TMP", "tmp"), ("CONCORD_WORKSPACE", null), ("PATH", null) };
        var was = vars.Select(v => Environment.GetEnvironmentVariable(v.Item1)).ToList();
        foreach (var (n, d) in vars) Environment.SetEnvironmentVariable(n, d == null ? null : Path.Combine(pc.Root, d));
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally
        {
            Console.SetOut(o);
            Console.SetError(e);
            for (var i = 0; i < vars.Length; i++) Environment.SetEnvironmentVariable(vars[i].Item1, was[i]);
        }
    }

    /// <summary>A Nexus user, 24 Dec: wanted to start again without houseCARL, and Concord found it over and over. What
    /// Concord noted about houseCARL goes; houseCARL itself is another program, and both lists say so.</summary>
    [Test]
    public static void HouseCarlsNotesGoAndHouseCarlIsNamed()
    {
        using var pc = new Pc();
        var exe = Path.Combine(pc.Root, "Other", "houseCARL", "housecarl-mcp.exe");
        pc.Write("Other/houseCARL/housecarl-mcp.exe", "x");
        pc.Write("Local/Concord/tools.json", new JsonObject { ["housecarl"] = exe }.ToJsonString());
        pc.Write("Local/Concord/housecarl-binding.json", "{}");
        pc.Write("Local/Concord/housecarl-binding.json.1234.tmp", "{}");
        JsonNode Look(params string[] a) => JsonNode.Parse(Cli(pc, [.. a, "--json"]).Text)!;
        bool In(JsonNode plan, string list, string end) => plan[list]!.AsArray().Any(x => ((string)x!["path"]!).EndsWith(end, StringComparison.OrdinalIgnoreCase));
        string Why(JsonNode plan) => (string)plan["stays"]!.AsArray().Single(x => (string)x!["what"]! == "houseCARL")!["why"]!;

        var fresh = Look("workspace", "fresh", "--workspace", pc.Ws);
        Assert.True(In(fresh, "goes", "housecarl-binding.json"), "fresh: the note about houseCARL goes");
        Assert.True(In(fresh, "stays", "tools.json"), "fresh: the places of the tools stay, by name");
        Assert.Contains("another program", Why(fresh), "fresh: houseCARL stays");
        var (code, text) = Cli(pc, "workspace", "fresh", "--yes", "--workspace", pc.Ws);
        Assert.Equal(0, code, text);
        Assert.False(pc.Has("Local/Concord/housecarl-binding.json"), "gone");
        Assert.True(pc.Has("Local/Concord/tools.json") && File.Exists(exe), "the places and houseCARL are still there");

        pc.Write("Local/Concord/housecarl-binding.json", "{}");
        var remove = Look("workspace", "remove-data");
        Assert.True(In(remove, "goes", "housecarl-binding.json") && In(remove, "goes", "tools.json"), "remove: both go");
        Assert.Contains("another program", Why(remove), "remove: houseCARL stays");
        (code, text) = Cli(pc, "workspace", "remove-data", "--yes");
        Assert.Equal(0, code, text);
        Assert.False(pc.Has("Local/Concord"), "nothing left: " + pc.Rest());
        Assert.True(File.Exists(exe), "houseCARL is still there");
    }

    [Test]
    public static void TheCommandShowsFirstAndDoesWithYes()
    {
        using var pc = new Pc();
        var before = pc.All();
        var (code, text) = Cli(pc, "workspace", "fresh");
        Assert.Equal(0, code, text);
        Assert.Contains("Nothing was changed", text, "a preview");
        Assert.Contains(Path.Combine(pc.Ws, "cache"), text, "names the folders");
        Assert.Equal(before, pc.All(), "nothing was touched");
        (code, text) = Cli(pc, "workspace", "fresh", "--yes");
        Assert.True(code != 0, "to do it, the list must be named");
        Assert.Equal(before, pc.All(), "nothing was touched");
        (code, text) = Cli(pc, "workspace", "fresh", "--yes", "--workspace", pc.Ws);
        Assert.Equal(0, code, text);
        Assert.False(File.Exists(Path.Combine(pc.Ws, "state", "inventory.json")), "forgotten");
        (code, text) = Cli(pc, "workspace", "remove-data", "--json");
        Assert.Equal(0, code, text);
        var j = JsonNode.Parse(text)!;
        Assert.Equal("remove", (string?)j["scope"], "json");
        Assert.True((long)j["bytes"]! > 0 && j["goes"]!.AsArray().Count > 5 && ((string?)j["token"])?.Length == 16, "sizes, pieces and the token");
        (code, text) = Cli(pc, "workspace", "remove-data", "--yes");
        Assert.Equal(0, code, text);
        Assert.False(pc.Has("MO2/Concord") || pc.Has("Local/Concord"), "nothing left, and nothing written back: " + pc.Rest());
        Assert.True(Cli(pc, "workspace", "nonsense").Code != 0, "an unknown action");
        Assert.Contains("remove-data", Cli(pc, "help", "workspace").Text, "help");
    }
}
