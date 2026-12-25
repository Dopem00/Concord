using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Deliver;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Review 0.2.0 fixes of lane mcpserver020: the server's own actions stay in their own group (C16), the installs
/// guard reads the verb as the CLI does (C16), background jobs end with the server (C17), a stopped call says it may have
/// written part of its work and the installer asks again whether MO2 started before it writes the list (C29), the CLI's
/// verb is the word after the command whenever that word is not an option (C33, the window's rule), the window's Stop file
/// names its process (C43), and the log folder arguments name no fixed edition (C45).</summary>
public static class McpServer020Tests
{
    [Test]
    public static void Jobs_is_the_job_scan_under_concord_map_and_the_servers_jobs_under_concord_workspace()
    {
        var (map, p1) = McpServer.Prepare("concord_map", new JsonObject { ["action"] = "jobs" });
        Assert.Null(p1, "concord_map action=jobs is valid");
        Assert.True(map!.Own == null && map.Cmd is ["jobs", ..], "concord_map action=jobs runs 'concord jobs' (the job scan): " + string.Join(" ", map.Cmd ?? []));
        var (ws, p2) = McpServer.Prepare("concord_workspace", new JsonObject { ["action"] = "jobs" });
        Assert.Null(p2, "concord_workspace action=jobs is valid");
        Assert.True(ws!.Own != null && ws.Cmd == null, "concord_workspace action=jobs lists this server's background jobs");
        var (cancel, _) = McpServer.Prepare("concord_workspace", new JsonObject { ["action"] = "cancel", ["id"] = "j0" });
        Assert.True(cancel!.Own != null, "cancel stays the server's own");
        var (help, _) = McpServer.Prepare("concord_map", new JsonObject { ["action"] = "help" });
        Assert.True(help!.Own != null, "help is every group's own");
    }

    [Test]
    public static void Installs_reads_its_verb_after_options_too()
    {
        // join and import-ric are MCP actions since 0.2.1 (they write the workspace only): wherever the verb stands, the
        // words go through as given and the lock rule reads the same verb as the CLI
        static string Words(params string[] words)
        {
            var (call, problem) = McpServer.Prepare("concord_steward", new JsonObject { ["action"] = "installs", ["args"] = new JsonArray(words.Select(w => (JsonNode)w!).ToArray()) });
            Assert.Null(problem, string.Join(" ", words));
            return string.Join(" ", call!.Cmd!);
        }
        string[] join = ["--records", @"C:\cap", "join"], ric = ["--records", @"C:\cap", "import-ric", "--ric-dir", "x"], show = ["--records", @"C:\cap", "show"];
        foreach (var w in new[] { join, ric, show }) Assert.Equal("installs " + string.Join(" ", w), Words(w), "the words as given");
        Assert.True(Concord.Cli.Program.Writes(["installs", .. join]), "join after an option and its value takes the lock");
        Assert.True(Concord.Cli.Program.Writes(["installs", .. ric]), "import-ric after an option takes the lock");
        Assert.False(Concord.Cli.Program.Writes(["installs", .. show]), "show after an option reads");
        Assert.False(Concord.Cli.Program.Writes(["installs", "choices", "join"]), "a mod named join is not the verb");
        Assert.Equal("join", Concord.Cli.Program.Positional(join).FirstOrDefault(), "the CLI reads join there too");
    }

    /// <summary>A job that runs ~30 s (a batch file: cmd.exe and its ping child) and ignores its arguments.</summary>
    private static McpServer.Job SlowJob(string dir, params string[] cmd)
    {
        var slow = Path.Combine(dir, "slow.cmd");
        File.WriteAllText(slow, "@ping -n 30 127.0.0.1 >nul\r\n");
        return McpServer.StartJob(cmd[0], "concord_" + cmd[0], cmd, exe: slow);
    }

    [Test]
    public static void Background_jobs_are_killed_when_the_server_ends()
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("concord-test-").FullName;
        try
        {
            var job = SlowJob(dir, "records", "--workspace", Path.Combine(dir, "ws"));
            var until = DateTime.Now.AddSeconds(15);
            while (job.Child == null && DateTime.Now < until) Thread.Sleep(50);
            var child = Assert.NotNull(job.Child, "the job's process is tracked");
            var pid = child.Id;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.True(McpServer.StopJobs(TimeSpan.FromSeconds(20)) >= 1, "the running job is stopped");
            Assert.True(job.Done.Task.IsCompleted, "it has ended when StopJobs returns");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"at once, not after its 30 s ({sw.Elapsed.TotalSeconds:0.0} s)");
            Assert.True(job.Child == null, "no process is kept for an ended job");
            bool alive;
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); alive = !p.HasExited; }
            catch (ArgumentException) { alive = false; }
            Assert.False(alive, "its process is gone");
            Assert.Contains("part-way", job.Text ?? "", "its answer says it stopped part-way");
            Assert.Equal(0, McpServer.StopJobs(TimeSpan.FromSeconds(1)), "nothing left to stop");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Test]
    public static void A_stopped_call_says_it_may_have_written_part_of_its_work()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var (code, text) = McpServer.RunChild(["/c", "ping -n 30 127.0.0.1 >nul"], TimeSpan.FromSeconds(1), CancellationToken.None, cmd).GetAwaiter().GetResult();
        Assert.Equal(-1, code, "stopped");
        Assert.Contains("part-way", text, "it was stopped part-way");
        Assert.Contains("run it again", text, "and is to be run again");
        Assert.False(text.Contains("did not happen"), "no promise that nothing changed");
    }

    [Test]
    public static void The_installer_asks_again_before_it_writes_the_list()
    {
        var box = Directory.CreateTempSubdirectory("concord-c29-").FullName;
        var was = Installer.Running;
        try
        {
            File.WriteAllText(Path.Combine(box, "ModOrganizer.ini"), "[General]\ngamePath=C:/nowhere\nselected_profile=Play\n");
            var profile = Path.Combine(box, "profiles", "Concord Play");
            Directory.CreateDirectory(profile);
            File.WriteAllLines(Path.Combine(profile, "modlist.txt"), ["# header", "+A"]);
            File.WriteAllText(Path.Combine(profile, Installer.Marker), "{}");
            Directory.CreateDirectory(Path.Combine(box, "mods"));
            var staging = Path.Combine(box, "staging", "Concord - Play");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "x.ini"), "[a]\nb=1\n");
            var target = new Instance(box).Profile("Concord Play");
            var asked = 0;
            // closed at the start, open by the time the list is written
            Installer.Running = () => ++asked == 1 ? [] : ["ModOrganizer"];
            string? refused = null;
            try { Installer.Install(target, staging, null, "Concord - Play", Path.Combine(box, "backups"), new RunLog { Quiet = true }); }
            catch (InvalidOperationException e) { refused = e.Message; }
            Assert.True(asked >= 2, "asked again before the list write");
            Assert.Contains("started during the install", refused ?? "", "refused with why");
            Assert.Contains("NOT enabled", refused ?? "", "and what is left undone");
            Assert.False(File.ReadAllLines(Path.Combine(profile, "modlist.txt")).Any(l => l.Contains("Concord - Play")), "the list is untouched");
            Installer.Running = () => [];
            Installer.Install(target, staging, null, "Concord - Play", Path.Combine(box, "backups"), new RunLog { Quiet = true });
            Assert.Equal("+Concord - Play", File.ReadAllLines(Path.Combine(profile, "modlist.txt"))[1], "run again: enabled at the top");
        }
        finally
        {
            Installer.Running = was;
            try { Directory.Delete(box, true); } catch (IOException) { }
        }
    }

    /// <summary>C33, the CLI side of the window's rule (CommandPolicy.Verb): when the word after the command is not an
    /// option, every subcommand parser takes it as the subcommand; when an option comes first, its value may be taken for
    /// one, so the subcommand cannot be told without the CLI's option list (the window then asks for a write token).</summary>
    [Test]
    public static void The_cli_subcommand_is_the_word_after_the_command_when_that_is_no_option()
    {
        foreach (var verb in new[] { "show", "join", "status", "refresh", "plan", "list", "clean", "verdict" })
        {
            Assert.Equal(verb, Concord.Cli.Program.Positional([verb, "--json"]).First(), verb + " first");
            Assert.Equal(verb, Concord.Cli.Program.Positional([verb, "--records", "x", "other"]).First(), verb + " first, options after");
            Assert.Equal(verb, Concord.Cli.Program.Positional(["--json", verb]).First(), verb + " after a switch");
        }
        // an option before the subcommand: its value can be read as the subcommand, or swallow it
        Assert.Equal("join", Concord.Cli.Program.Positional(["--records", "show", "join"]).First(), "--records takes 'show': the verb is join");
        Assert.Equal("show", Concord.Cli.Program.Positional(["--json", "show", "join"]).First(), "--json is a switch: the verb is show");
    }

    [Test]
    public static void The_cancel_file_stops_only_the_process_it_names()
    {
        var dir = Directory.CreateTempSubdirectory("concord-c43-").FullName;
        try
        {
            var f = Path.Combine(dir, "cancel");
            File.WriteAllText(f, "");
            Assert.True(Cancel.ForThisProcess(f, 100), "an empty file (a hand-made one, an older window) stops every command");
            File.WriteAllText(f, "pid 100\nasked 2026-12-22T10:00:00\n");
            Assert.True(Cancel.ForThisProcess(f, 100), "the window's run");
            Assert.False(Cancel.ForThisProcess(f, 200), "another concord.exe on the workspace (an AI app's) goes on");
            Assert.False(Cancel.ForThisProcess(f), "this test process is not pid 100 either");
            File.WriteAllText(f, $"pid {Environment.ProcessId}\n");
            Assert.True(Cancel.ForThisProcess(f), "its own pid");
            File.WriteAllText(f, "pid 99999999999999\n");
            Assert.False(Cancel.ForThisProcess(f, 1), "a number too large for a pid names no one here");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>Review 22 Dec, S1: the release check asked for by an AI app hung. git inherited the server's input, on which
    /// the server is always reading, and waited there. A real 'concord mcp', a client that keeps its side open and says
    /// nothing more, one release check of a 3-file folder. The limit is measured on this PC at this moment: the same check on
    /// the command line, which cannot wait on that input, 20 times over and 30 s more.</summary>
    [Test]
    public static void The_release_check_answers_while_the_client_keeps_its_side_open_and_silent()
    {
        var dir = Directory.CreateTempSubdirectory("concord-mcp-").FullName;
        var mod = Path.Combine(dir, "My Mod");
        Directory.CreateDirectory(mod);
        foreach (var f in new[] { "readme.txt", "LICENSE.txt", "notes.md" }) File.WriteAllText(Path.Combine(mod, f), "A small mod.\r\n");
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "concord.exe"), "mcp")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false), StandardOutputEncoding = new System.Text.UTF8Encoding(false),
        };
        foreach (var v in new[] { "LOCALAPPDATA", "APPDATA", "USERPROFILE" })
        {
            psi.Environment[v] = Path.Combine(dir, v.ToLowerInvariant());
            Directory.CreateDirectory(psi.Environment[v]!);
        }
        psi.Environment["CONCORD_OFFLINE"] = "1";
        psi.Environment.Remove("CONCORD_WORKSPACE");
        var own = new System.Diagnostics.ProcessStartInfo(psi.FileName) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "release", "check", mod }) own.ArgumentList.Add(a);
        foreach (var v in new[] { "LOCALAPPDATA", "APPDATA", "USERPROFILE", "CONCORD_OFFLINE" }) own.Environment[v] = psi.Environment[v];
        own.Environment.Remove("CONCORD_WORKSPACE");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var c = System.Diagnostics.Process.Start(own)!)
        {
            c.StandardInput.Close();
            var err = c.StandardError.ReadToEndAsync();
            Assert.Contains("release check", c.StandardOutput.ReadToEnd() + err.Result, "the same check on the command line");
            c.WaitForExit();
        }
        var limit = TimeSpan.FromSeconds(30) + 20 * sw.Elapsed;
        using var answered = new ManualResetEventSlim();
        string? answer = null;
        using var p = System.Diagnostics.Process.Start(psi)!;
        try
        {
            p.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null || JsonNode.Parse(e.Data) is not JsonObject o || o["id"]?.ToString() != "2") return;
                answer = e.Data;
                answered.Set();
            };
            p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            void Send(JsonObject m) { m["jsonrpc"] = "2.0"; p.StandardInput.Write(m.ToJsonString() + "\n"); p.StandardInput.Flush(); }
            Send(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } } });
            Send(new JsonObject { ["method"] = "notifications/initialized" });
            Send(new JsonObject { ["id"] = 2, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "concord_release",
                ["arguments"] = new JsonObject { ["action"] = "release", ["paths"] = new JsonArray(mod) } } });
            Assert.True(answered.Wait(limit), $"no answer in {limit.TotalSeconds:0} s: a program the release check started waits on the server's input");
            Assert.Contains("release check", answer!, "the release check's own answer");
        }
        finally
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            p.WaitForExit(5000);
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Test]
    public static void A_program_that_ended_before_its_input_is_closed_is_no_error()
    {
        for (var i = 0; i < 3; i++)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit 0")
                { RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.WaitForExit();
            ChildInput.Close(p); // throws nothing
            ChildInput.Close(p); // nor the second time
            Assert.Equal(0, p.ExitCode, "it ended by itself");
        }
    }

    [Test]
    public static void Log_folder_arguments_name_no_single_edition()
    {
        foreach (var t in McpServer.Tools)
            foreach (var (k, v) in t.Schema["properties"]!.AsObject())
            {
                if (k is not ("skse_logs" or "my_games")) continue;
                var text = v!["description"]!.GetValue<string>();
                // concord_logs where: its own "a folder to check instead" text names no folder either
                if (t.Name != "concord_logs_where") Assert.Contains("the one Concord finds", text, $"{t.Name} {k}");
                Assert.False(text.Contains(@"when not Documents\My Games\Skyrim Special Edition"), $"{t.Name} {k}: no fixed SE folder");
            }
        var live = McpServer.Tools.First(t => t.Name == "concord_live");
        Assert.Contains("not Skyrim VR", live.Description, "live says what it supports");
    }
}
