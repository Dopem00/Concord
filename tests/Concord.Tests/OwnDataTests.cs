using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Work;
using Pc = Concord.Tests.StartFreshTests.Pc;

namespace Concord.Tests;

/// <summary>What 0.2.2's "Start fresh" and "Remove Concord's data" left out or said wrong, on the same made-up PC.</summary>
public static class OwnDataTests
{
    // ---------------- entries in AI apps that Concord does not take out ----------------

    [Test]
    public static void RemoveNamesAnEntryThatStartsAnotherConcord()
    {
        using var pc = new Pc();
        pc.Write("home/.claude.json", """{"mcpServers":{"concord":{"type":"stdio","command":"D:\\Old\\concord.exe","args":["mcp"]}}}""");
        pc.Write("home/.codex/config.toml", "[mcp_servers.concord]\ncommand = 'D:\\Old\\concord.exe'\nargs = ['mcp']\n");
        pc.Write("home/.cursor/mcp.json", """{"mcpServers":{"concord":{"command":"D:\\Old\\concord.exe","args":["mcp"]}}}""");
        string Files() => string.Join("|", new[] { ".claude.json", ".codex/config.toml", ".cursor/mcp.json" }.Select(f => File.ReadAllText(Path.Combine(pc.Root, "home", f))));
        var before = Files();
        var plan = OwnData.Remove(pc.At());
        foreach (var (app, file) in new[] { ("Claude Code", ".claude.json"), ("Codex", "config.toml"), ("Cursor", "mcp.json") })
        {
            var s = Assert.NotNull(plan.Stays.SingleOrDefault(x => x.What.Contains(app)), $"{app}: named before");
            Assert.True(s.Path.EndsWith(file), $"{app}: with its file, {s.Path}");
            Assert.Contains(@"D:\Old\concord.exe", s.Why, $"{app}: and the Concord it starts");
            Assert.Contains("yourself", s.Why, $"{app}: and what to do");
        }
        var r = OwnData.DoRemove(pc.At());
        Assert.Equal(3, r.Left.Count(x => x.Why.Contains(@"D:\Old\concord.exe")), "and named after: " + r.Message);
        Assert.Equal("done", r.State, "another Concord's entry is no failure: " + string.Join("; ", r.Left));
        Assert.False(pc.Has("Local/Concord"), "its own data went whole: " + pc.Rest());
        Assert.Equal(before, Files(), "and no file was changed");
    }

    [Test]
    public static void AnEntryRemoveTakesOutIsNotNamedTwice()
    {
        using var pc = new Pc();
        pc.Write("Program/concord.exe", "");
        pc.Write("home/.codex/config.toml", "model = \"x\"\n");
        var at = pc.At();
        Connect.Run("codex", "server", false, false, true, false, false, pc.Env, at.ConcordExe, at.PluginDir, null, false);
        var plan = OwnData.Remove(at);
        Assert.Equal(1, plan.Goes.Count(g => g.What.Contains("Codex") && g.Files == 0), "it goes");
        Assert.False(plan.Stays.Any(s => s.What.Contains("Codex")), "so it does not stay");
        var r = OwnData.DoRemove(at);
        Assert.Equal(0, r.Left.Count, "nothing is left: " + string.Join("; ", r.Left));
    }

    // ---------------- paths that are too long ----------------

    /// <summary>A file in cache\ whose whole path is this long.</summary>
    private static string Long(Pc pc, int length)
    {
        var dir = Path.Combine(pc.Ws, "cache", new string('d', 60));
        var file = Path.Combine(dir, new string('f', length - dir.Length - 1));
        Directory.CreateDirectory(dir);
        File.WriteAllText(file, "x");
        Assert.Equal(length, file.Length, "the made-up path");
        return file;
    }

    /// <summary>The bin's own rule for lengths (RecycleBin.WhyNone).</summary>
    private static string? TooLong(string path) =>
        (Directory.Exists(path) ? Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories).Prepend(path) : [path])
            .FirstOrDefault(p => p.Length > 259) is { } deep ? $"a path in it is too long for the Recycle Bin ({deep})" : null;

    [Test]
    public static void StartFreshSaysBeforeWhatIsTooLong()
    {
        using var pc = new Pc();
        OwnData.NoBin = TooLong;
        pc.Before = p => { if (TooLong(p) is { } why) throw new IOException(why); };
        var file = Long(pc, 235);
        var plan = OwnData.Fresh(pc.Ws);
        Assert.Equal(0, plan.Blockers.Count, "235 characters: the preview sees nothing in the way");
        var r = OwnData.DoFresh(pc.Ws, expect: plan.Token);
        Assert.Equal("done", r.State, "and it works: " + r.Message);
        Assert.False(File.Exists(file), "gone");
        foreach (var length in new[] { 254, 259, 262 })
        {
            file = Long(pc, length);
            var before = pc.All();
            Assert.True(OwnData.Fresh(pc.Ws).Blockers.Any(b => b.What.Contains("too long") && b.What.Contains(file)), $"{length}: the preview says it, with the path");
            Assert.Equal("refused", OwnData.DoFresh(pc.Ws).State, $"{length}: and nothing is tried");
            Assert.Equal(before, pc.All(), $"{length}: all as it was");
            File.Delete(file);
        }
        Assert.Equal(0, OwnData.Fresh(pc.Ws).Blockers.Count, "the long file away: it works again");
    }

    [Test]
    public static void RemoveSaysBeforeWhatIsTooLongAndTakesTheRest()
    {
        using var pc = new Pc();
        OwnData.NoBin = TooLong;
        var file = Long(pc, 262);
        var plan = OwnData.Remove(pc.At());
        Assert.False(plan.Goes.Any(g => g.Path.StartsWith(pc.Ws + "\\")), "that list cannot go");
        Assert.Contains("too long", plan.Stays.Single(s => s.Path == pc.Ws).Why, "and the preview says why");
        var r = OwnData.DoRemove(pc.At(), expect: plan.Token);
        Assert.Equal("partly", r.State, r.Message);
        Assert.True(r.Left.Any(l => l.Path == pc.Ws) && File.Exists(file), "the list is there and named");
        Assert.False(pc.Has("MO2/Concord/Second") || pc.Has("Local/Concord"), "the rest is gone: " + pc.Rest());
    }

    // ---------------- what the answer says ----------------

    [Test]
    public static void NothingInTheBinIsNotCalledInTheBin()
    {
        using var pc = new Pc();
        pc.Before = _ => throw new IOException("the bin said no");
        var r = OwnData.DoRemove(pc.At());
        Assert.Equal(0, r.Gone.Count, "nothing went");
        Assert.False(r.Message.Contains("is in the Recycle Bin"), r.Message);
        Assert.Equal("failed", r.State, "so it is no part of a success");
        Assert.True(r.Left.Count > 2, "each with its reason");
        // some of it goes
        pc.Before = p => { if (p.EndsWith("tools.json")) throw new IOException("in use"); };
        r = OwnData.DoRemove(pc.At());
        Assert.Equal("partly", r.State, r.Message);
        Assert.Contains("is in the Recycle Bin, but 1 thing", r.Message, "now it is true");
        // and with nothing there at all
        pc.Before = null;
        OwnData.DoRemove(pc.At());
        r = OwnData.DoRemove(pc.At());
        Assert.Equal("done", r.State, "nothing to do");
        Assert.False(r.Message.Contains("is in the Recycle Bin"), r.Message);
    }

    // ---------------- the install history ----------------

    [Test]
    public static void StartFreshLeavesTheInstallHistory()
    {
        using var pc = new Pc();
        var history = Path.Combine(pc.Ws, "installs");
        foreach (var decisions in new[] { false, true })
        {
            var plan = OwnData.Fresh(pc.Ws, decisions: decisions);
            Assert.False(plan.Goes.Any(g => g.Path == history), "it does not go");
            Assert.Contains("all profiles", plan.Stays.Single(s => s.Path == history).Why, "and one line says why");
            var r = OwnData.DoFresh(pc.Ws, decisions: decisions);
            Assert.Equal("done", r.State, r.Message);
            Assert.Contains("install history", r.Message, "the answer says it too");
            Assert.True(File.Exists(Path.Combine(history, "installs.jsonl")), "it is there");
            Assert.Equal("Main", Workspace.Open(pc.Ws).Config.Profile, "and the folder still says whose it is");
        }
        Assert.True(OwnData.Remove(pc.At()).Goes.Any(g => g.Path == history), "Remove takes it");
        Assert.Equal("done", OwnData.DoRemove(pc.At()).State, "done");
        Assert.False(pc.Has("MO2/Concord"), "all of it: " + pc.Rest());
    }

    // ---------------- a second Mod Organizer ----------------

    private static string SecondMo2(Pc pc)
    {
        pc.Write("Other MO2/ModOrganizer.exe", "");
        pc.Write("Other MO2/ModOrganizer.ini", $"[General]\ngameName=Skyrim Special Edition\ngamePath={pc.Root.Replace('\\', '/')}/game\nselected_profile=Two\n");
        pc.Write("Other MO2/profiles/Two/modlist.txt", "");
        pc.Write("Other MO2/profiles/Two/plugins.txt", "");
        return Path.Combine(pc.Root, "Other MO2");
    }

    [Test]
    public static void RemoveFindsEveryModOrganizerConcordWorkedWith()
    {
        using var pc = new Pc();
        var other = SecondMo2(pc);
        var (_, text) = StartFreshTests.Cli(pc, "init", "--instance", other, "--profile", "Two");
        Assert.True(pc.Has("Other MO2/Concord/Two/workspace.json"), text);
        StartFreshTests.Cli(pc, "init", "--instance", pc.Mo2, "--profile", "Main");
        Assert.Equal(pc.Ws, File.ReadAllText(Path.Combine(pc.Home, "last-workspace.txt")).Trim(), "only the last one is the default");
        // a fresh start of the one does not forget the other
        Assert.Equal(0, StartFreshTests.Cli(pc, "workspace", "fresh", "--yes", "--workspace", pc.Ws).Code, "fresh");
        var (code, plan) = StartFreshTests.Cli(pc, "workspace", "remove-data", "--json");
        Assert.True(JsonNode.Parse(plan)!["goes"]!.AsArray().Any(g => ((string)g!["path"]!).StartsWith(other)), "the second one is shown");
        (code, text) = StartFreshTests.Cli(pc, "workspace", "remove-data", "--yes");
        Assert.Equal(0, code, text);
        Assert.False(pc.Has("Other MO2/Concord") || pc.Has("MO2/Concord") || pc.Has("Local/Concord"), "nothing is left: " + pc.Rest());
        Assert.True(pc.Has("Other MO2/ModOrganizer.ini") && pc.Has("Other MO2/profiles/Two/modlist.txt"), "Mod Organizer itself is whole");
    }

    /// <summary>A line in lists.txt is no proof: the folder itself has to say that it is Concord's.</summary>
    [Test]
    public static void RemoveTakesNothingFromAFolderThatOnlyLooksLikeAList()
    {
        using var pc = new Pc();
        // a program's own folder with a file of the same name, and one that even has the right words in it but holds the player's things
        pc.Write("Work/My Editor/workspace.json", "{\"folders\":[{\"path\":\"src\"}]}");
        pc.Write("Work/My Editor/src/novel.txt", "ten years of work");
        pc.Write("Work/Mixed/workspace.json", new JsonObject { ["instance"] = pc.Mo2, ["profile"] = "Main", ["created"] = "2026-12-24T10:00:00", ["concord_version"] = "0.2.2" }.ToJsonString());
        pc.Write("Work/Mixed/holiday.jpg", "a picture");
        var (editor, mixed) = (Path.Combine(pc.Root, "Work", "My Editor"), Path.Combine(pc.Root, "Work", "Mixed"));
        pc.Write("Local/Concord/lists.txt", editor + "\r\n" + mixed + "\r\n" + Path.Combine(pc.Root, "Work") + "\r\n");
        var plan = OwnData.Remove(pc.At());
        foreach (var folder in new[] { editor, mixed })
        {
            Assert.False(plan.Goes.Any(g => g.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)), "nothing in it goes: " + folder);
            Assert.True(plan.Stays.Any(s => s.Path.Equals(folder, StringComparison.OrdinalIgnoreCase) && s.Why.Length > 0), "it is named with the reason: " + folder + " | " + string.Join(" | ", plan.Stays));
        }
        Assert.Equal("done", OwnData.DoRemove(pc.At()).State, "the rest goes");
        Assert.True(pc.Has("Work/My Editor/workspace.json") && pc.Has("Work/My Editor/src/novel.txt") && pc.Has("Work/Mixed/workspace.json") && pc.Has("Work/Mixed/holiday.jpg"), "every file is still there: " + pc.Rest());
        Assert.False(pc.Has("Local/Concord"), "Concord's own folder went whole");
    }

    /// <summary>The lock beside tools.json goes when its program ends; after a power cut it can be left.</summary>
    [Test]
    public static void RemoveKnowsTheLockOfTheToolList()
    {
        using var pc = new Pc();
        pc.Write("Local/Concord/tools.json", "{}");
        pc.Write("Local/Concord/tools.json.lock", "");
        var plan = OwnData.Remove(pc.At());
        Assert.False(plan.Stays.Any(s => s.Path.EndsWith("tools.json.lock")), "not called somebody else's");
        Assert.Equal("done", OwnData.DoRemove(pc.At()).State, "done");
        Assert.False(pc.Has("Local/Concord"), "nothing is left: " + pc.Rest());
    }

    /// <summary>houseCARL is set to the one, Concord works with the other: then it gets a settings folder of Concord's.</summary>
    [Test]
    public static void RemoveTakesTheSettingsFolderHouseCarlGotFromConcord()
    {
        using var pc = new Pc();
        pc.Write("Local/Concord/housecarl-data/houseCARL.user.json", "{}");
        var folder = Path.Combine(pc.Home, "housecarl-data");
        Assert.True(OwnData.Remove(pc.At()).Goes.Any(g => g.Path == folder), "it is shown");
        Assert.Equal("done", OwnData.DoRemove(pc.At()).State, "done");
        Assert.False(pc.Has("Local/Concord"), "nothing is left: " + pc.Rest());
    }

    [Test]
    public static void RemoveReadsTheNoteOnHouseCarlToo()
    {
        using var pc = new Pc();
        var other = SecondMo2(pc);
        Workspace.Init(new Instance(other), "Two");
        pc.Write("Local/Concord/housecarl-binding.json", new JsonObject { ["k"] = new JsonObject { ["instance"] = other, ["binding"] = "checked", ["at"] = "2026-12-24T10:00:00" }, ["odd"] = 3 }.ToJsonString());
        Assert.True(OwnData.Remove(pc.At()).Goes.Any(g => g.Path.StartsWith(other)), "a list that 0.2.2 set up is found as well");
        pc.Write("Local/Concord/housecarl-binding.json", "no json");
        Assert.True(OwnData.Remove(pc.At()).Goes.Count > 0, "a broken note stops nothing");
    }

    // ---------------- another Concord that is just ending ----------------

    /// <summary>The running programs, one answer per look; the last one stays.</summary>
    private static void Looks(List<OwnProcess> first, params List<OwnProcess>[] then)
    {
        List<OwnProcess>[] answers = [first, .. then];
        var n = 0;
        OwnData.Processes = () => answers[Math.Min(n++, answers.Length - 1)];
    }

    private static readonly OwnProcess Window = new(900003, "ConcordDesktop", null, 1), Me = new(Environment.ProcessId, "concord", null, 900003);

    [Test]
    public static void AShortCommandOfTheWindowIsWaitedFor()
    {
        using var pc = new Pc();
        OwnData.Patience = TimeSpan.FromSeconds(10);
        // the second one: its path cannot be read yet
        foreach (var path in new[] { @"C:\Concord\concord.exe", null })
        {
            List<OwnProcess> busy = [Window, Me, new(900010, "concord", path, 900003)], free = [Window, Me];
            Looks(busy, busy, free);
            Assert.Equal(0, OwnData.Fresh(pc.Ws).Blockers.Count, "fresh: it ended, so nothing is in the way");
            Looks(busy, busy, free);
            Assert.Equal("done", OwnData.DoFresh(pc.Ws).State, "and it is done");
        }
        Looks([Window, Me, new(900010, "concord", null, 900003)], [Window, Me]);
        Assert.Equal("done", OwnData.DoRemove(pc.At(true)).State, "remove too");
    }

    [Test]
    public static void ACommandThatGoesOnIsRefusedInPlainWords()
    {
        using var pc = new Pc();
        var before = pc.All();
        OwnData.Patience = TimeSpan.FromMilliseconds(600);
        // its starter has ended: nobody can close "the program it runs in"
        Looks([new(900011, "concord", null, 900099)]);
        var clock = Stopwatch.StartNew();
        var r = OwnData.DoFresh(pc.Ws);
        Assert.Equal("refused", r.State, "still there after the wait");
        Assert.True(clock.ElapsedMilliseconds >= 500, "it did wait");
        Assert.False(r.Message.Contains("program it runs in"), r.Message);
        Assert.Contains("Task Manager", r.Message, "says how to end it");
        Assert.Contains("900011", r.Message, "and which one");
        Looks([new(900012, "explorer", null, 1), new(900013, "cmd", null, 900012), new(900014, "concord", null, 900013)]);
        Assert.Contains("command window", OwnData.DoFresh(pc.Ws).Message, "typed into a command window");
        Looks([Window, Me, new(900013, "cmd", null, 900003), new(900014, "concord", null, 900013)]);
        Assert.Contains("check of the Concord window", OwnData.DoFresh(pc.Ws).Message, "through a shell: still the window's");
        Assert.Equal(before, pc.All(), "nothing was touched");
    }

    [Test]
    public static void AnAiAppsConcordIsNotWaitedFor()
    {
        using var pc = new Pc();
        OwnData.Patience = TimeSpan.FromSeconds(30);
        Looks([new(900001, "claude", null, 1), new(900002, "concord", null, 900001)]);
        var clock = Stopwatch.StartNew();
        Assert.Contains("close Claude", OwnData.DoFresh(pc.Ws).Message, "it runs as long as the app does");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "so the answer comes at once");
    }

    /// <summary>A program is asked for its path the moment it starts: its modules are not loaded yet, Windows knows it already.</summary>
    [Test]
    public static void ThePathOfAStartingAndOfAnEndedProgram()
    {
        var exe = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        for (var i = 0; i < 20; i++)
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            var (path, ended) = OwnData.PathOf(p.Id);
            p.Kill();
            p.WaitForExit();
            Assert.Equal(exe.ToLowerInvariant(), path?.ToLowerInvariant(), "its path, at once");
            Assert.False(ended, "it runs");
            Assert.True(OwnData.PathOf(p.Id).Ended, "after its end it is no program at work");
        }
    }
}
