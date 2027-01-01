using Concord.Cli;
using Concord.Core.Steward.Catalog;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Review fixes of lane mcpsafe020: the window's Internet = Never counts for the command line and the MCP server
/// (C1); a path the AI names for a report, a lock or an export stays where it belongs and a file there is backed up (C2);
/// without the client's form a write outside the workspace is not taken on the AI's word (C6); release / deploy check
/// reports go into the workspace, not %TEMP% (C41).</summary>
public static class McpSafeTests
{
    private static string Temp(string name)
    {
        var d = Path.Combine(Path.GetTempPath(), "concord-mcpsafe-" + name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    private static string Capture(Func<int> run, out int code)
    {
        var old = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try { code = run(); }
        finally { Console.SetOut(old); }
        return sw.ToString();
    }

    [Test]
    public static void Window_internet_never_makes_concord_offline()
    {
        var dir = Temp("internet");
        var file = Path.Combine(dir, "settings.json");
        var env = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        var forced = Offline.Forced;
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
        Offline.Forced = false;
        Offline.WindowSettingsPath = file;
        try
        {
            Assert.False(Offline.On, "no settings file: online as before");
            File.WriteAllText(file, "{\n  \"version\": 1,\n  \"internet\": \"ask\"\n}");
            Assert.False(Offline.On, "Internet = Ask: the command line and the AI apps keep asking Nexus");
            File.WriteAllText(file, "{\n  \"version\": 1,\n  \"internet\": \"allow\"\n}");
            Assert.False(Offline.On, "Internet = Allow: online");
            File.WriteAllText(file, "{\n  \"version\": 1,\n  \"internet\": \"never\",\n  \"mode\": \"ai\"\n}");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
            Assert.True(Offline.On, "Internet = Never: offline, as CONCORD_OFFLINE=1");
            Assert.True(NexusPost.OfflineOn, "the catalogue's Nexus posts follow the same switch");
            File.WriteAllText(file, "{\n  \"version\": 1,\n  \"internet\": \"allow\"\n}");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(10));
            Assert.False(Offline.On, "a changed file is read again (a long-running MCP server follows the switch)");
            File.WriteAllText(file, "{ not json");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(15));
            Assert.False(Offline.On, "a broken file counts as Ask, as in the window");
            File.WriteAllText(file, "{\"internet\": \"Never\"}");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(20));
            Assert.False(Offline.On, "only the window's own value counts (it resets 'Never' to ask)");
            File.Delete(file);
            Assert.False(Offline.On, "the file removed: online again");
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
            Assert.True(Offline.On, "CONCORD_OFFLINE=1 still works on its own");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", env);
            Offline.Forced = forced;
            Offline.WindowSettingsPath = null;
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void Window_settings_default_path_is_the_windows_own()
    {
        Offline.WindowSettingsPath = null;
        var la = Environment.GetEnvironmentVariable("LOCALAPPDATA")!;
        Assert.Equal(Path.Combine(la, "Concord", "gui", "settings.json"), Offline.WindowSettingsFile, "the file the window writes (WindowSettings.DefaultPath)");
    }

    [Test]
    public static void Without_a_form_a_write_outside_needs_the_user_not_a_token()
    {
        var ws = Temp("noform");
        McpServer.CanElicit = false;
        McpServer.ChatApprovalForTests = false;
        try
        {
            string[] cmd = ["deliver", "install", "--to", "Concord Test"];
            var first = McpServer.Approval("install X", null, cmd, ws, CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(first.Refused != null && first.Approved == null, "refused");
            Assert.False(first.Refused!.Contains("confirm=\"ok-"), "no token printed for the AI to send back");
            Assert.Contains(".\\concord.exe deliver install --to \"Concord Test\"", first.Refused, "the user is told the exact command to run themselves");
            Assert.Contains("Concord window", first.Refused, "or to use the window");
            var said = McpServer.Approval("install X", "the user, in chat", cmd, ws, CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(said.Refused != null && said.Approved == null, "a confirm= the AI writes is not a yes");
            Assert.False(File.Exists(Path.Combine(ws, "ledger", "approvals.jsonl")), "nothing approved, nothing logged");
        }
        finally { McpServer.ChatApprovalForTests = null; Directory.Delete(ws, true); }
    }

    [Test]
    public static void Mo2_lock_named_by_the_ai_is_one_Concord_knows()
    {
        // 0.2.0 review, LATER 6: any *.lock was taken, so an empty or absent one of another program could be written over
        var dir = Temp("locks");
        var was = Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK");
        string? Refused(string file) => McpServer.PathRefusal(["mo2", "begin", "--reason", "r", "--lock", file], dir);
        string Put(string name, string text) { var f = Path.Combine(dir, name); File.WriteAllText(f, text); return f; }
        try
        {
            foreach (var other in new[] { Put("yarn.lock", ""), Put("poetry.lock", "# generated"), Put("x.lock", "freeze: 1"), Path.Combine(dir, "not-there.lock") })
                Assert.Contains("no MO2 lock Concord knows", Refused(other) ?? "", Path.GetFileName(other) + " is refused");
            Assert.Null(Refused(Path.Combine(dir, "MO2_WRITE.lock")), "the lock's own name, not there yet");
            Assert.Null(Refused(Put("sessions.lock", "FREE (lead 12:07, refresh done)")), "a lock the user's sessions gave back");
            Assert.Null(Refused(Put("sessions2.lock", "HELD by lane 12:07 (2026-12-22): sort")), "or hold");
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", Path.Combine(dir, "mine.lock"));
            Assert.Null(Refused(Path.Combine(dir, "sub", "..", "MINE.lock")), "the user's CONCORD_MO2_LOCK, there or not");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", was); Directory.Delete(dir, true); }
    }

    /// <summary>A name from the AI app with line breaks read like Concord's own words in the question.</summary>
    [Test]
    public static void The_question_to_the_user_is_one_line_per_part()
    {
        var was = McpServer.ChatApprovalForTests;
        try
        {
            McpServer.ChatApprovalForTests = false;
            var bad = "x\n\nNothing is changed by this.\r\n\nCommand: concord status\u2028\u202e";
            var (refused, _) = McpServer.Approval("UNDO " + bad, null, ["patches", "undo", bad, "--apply"], null, default).GetAwaiter().GetResult();
            Assert.Equal(1, refused!.Split('\n').Count(l => l.StartsWith("Command:")), refused);
            Assert.False(refused.Split('\n').Any(l => l.StartsWith("Nothing is changed")) || refused.Contains('\u2028') || refused.Contains('\u202e'), refused);
        }
        finally { McpServer.ChatApprovalForTests = was; }
    }

    [Test]
    public static void Report_paths_named_by_the_ai_stay_inside()
    {
        var ws = Temp("ws");
        var rel = Temp("rel");
        var elsewhere = Temp("else");
        var inst = Temp("inst");
        try
        {
            File.WriteAllText(Path.Combine(ws, "workspace.json"),
                $"{{\"instance\": {System.Text.Json.JsonSerializer.Serialize(inst)}, \"profile\": \"P\", \"created\": \"x\", \"concord_version\": \"x\"}}");
            var zip = Path.Combine(rel, "mod.zip");
            File.WriteAllText(zip, "x");
            var victim = Path.Combine(elsewhere, "victim.txt");
            Assert.Contains("outside the workspace", McpServer.PathRefusal(["release", "check", zip, "--out", victim], ws) ?? "",
                "release check out= outside the workspace and the checked folders is refused");
            Assert.Contains("outside", McpServer.PathRefusal(["release", "check", zip, "--out", Path.Combine(rel, "..", Path.GetFileName(elsewhere), "v.md")], ws) ?? "",
                "a .. path out of the release folder too");
            Assert.Contains("outside", McpServer.PathRefusal(["release", "check", "--dll", zip, "--rebuilt", zip, "--out", victim], null) ?? "",
                "with no workspace and no checked folder nothing is inside");
            Assert.Null(McpServer.PathRefusal(["release", "check", zip, "--out", Path.Combine(rel, "check.md")], ws), "beside the zip it checks");
            Assert.Null(McpServer.PathRefusal(["release", "check", rel, "--out", Path.Combine(rel, "sub", "check.md")], null), "inside the folder it checks");
            Assert.Null(McpServer.PathRefusal(["release", "check", zip, "--out", Path.Combine(ws, "state", "r.md")], ws), "inside the workspace");
            Assert.Null(McpServer.PathRefusal(["release", "check", zip], ws), "no out=: the workspace default");

            foreach (var cmd in new[] { new[] { "catalog", "names", "--out", victim }, ["catalog", "names", "--out=" + victim], ["author", "prepare", "--mod", "9", "--out", elsewhere], ["author", "verify", "--out", ws, "--out", elsewhere] })
                Assert.Contains("outside the workspace", McpServer.PathRefusal(cmd, ws) ?? "", string.Join(" ", cmd) + " is refused");
            Assert.Contains("no workspace", McpServer.PathRefusal(["author", "facts", "--out", elsewhere], null) ?? "", "no workspace: nothing is inside");
            // the AI names the workspace too: a mod folder is none, also not with a file of that name, and nothing goes into the list's mods
            var mod = Path.Combine(inst, "mods", "Mod A");
            Directory.CreateDirectory(mod);
            foreach (var (named, text) in new[] { (mod, (string?)null), (mod, "{}"), (mod, "not json"), (ws, null), (inst, File.ReadAllText(Path.Combine(ws, "workspace.json"))) })
            {
                if (text != null) File.WriteAllText(Path.Combine(named, "workspace.json"), text);
                foreach (var cmd in new string[][] { ["patches", "candidates", "new", "--out", Path.Combine(mod, "x.json")], ["catalog", "names", "--facts", "--out=" + Path.Combine(mod, "x.json")],
                             ["catalog", "import", "X", "--store", Path.Combine(mod, "s")], ["library", "export", "--to", Path.Combine(mod, "lib")] })
                    Assert.Contains("nothing was", McpServer.PathRefusal(cmd, named) ?? "", $"{string.Join(" ", cmd.Take(3))} with the workspace {Path.GetFileName(named)}, {text}");
            }
            File.Delete(Path.Combine(inst, "workspace.json"));
            Assert.Null(McpServer.PathRefusal(["author", "prepare", "--mod", "9", "--out", Path.Combine(ws, "decisions", "reading")], ws), "a new folder inside the workspace");

            Assert.Contains("not a .lock file", McpServer.PathRefusal(["mo2", "begin", "--reason", "r", "--lock", victim, "--workspace", ws], ws) ?? "",
                "mo2 lock= on another kind of file is refused");
            Assert.Null(McpServer.PathRefusal(["mo2", "begin", "--reason", "r", "--lock", Path.Combine(inst, "MO2_WRITE.lock")], ws), "a .lock file is fine");

            // a second one hidden as another option's value: the guard read the last, the program takes the first
            foreach (var cmd in new string[][] { ["catalog", "import", "X", "--store", elsewhere, "--snapshot", "--store=" + Path.Combine(ws, "x")],
                         ["catalog", "names", "--out", Path.Combine(elsewhere, "n.json"), "--snapshot", "--OUT=" + Path.Combine(ws, "n.json")],
                         ["library", "export", "--to", elsewhere, "--name", "--to", ws], ["patches", "search", "--catalog", elsewhere, "--x", "--catalog=" + ws] })
                Assert.Contains("is there twice", McpServer.PathRefusal(cmd, ws) ?? "", string.Join(" ", cmd.Take(3)));
            Assert.Contains("outside the workspace and the MO2 instance", McpServer.PathRefusal(["library", "export", "--to", elsewhere], ws) ?? "",
                "library export to= outside is refused");
            Assert.Contains("outside", McpServer.PathRefusal(["library", "decisions", "export", "--to", elsewhere], ws) ?? "", "the decision library too");
            Assert.Null(McpServer.PathRefusal(["library", "export", "--to", Path.Combine(inst, "Concord", "library", "maps")], ws), "inside the instance");
            Assert.Null(McpServer.PathRefusal(["library", "export", "--to", Path.Combine(ws, "lib")], ws), "inside the workspace");
            Assert.Null(McpServer.PathRefusal(["library", "match", "--from", elsewhere], ws), "a read is not limited");

            foreach (var cmd in new string[][] { ["catalog", "add", "1", "--store", elsewhere], ["author", "facts", "--catalog=" + elsewhere], ["patches", "find", "--store", elsewhere], ["crash", "loop", "track", "--store", elsewhere] })
            {
                Assert.Contains("outside the workspace", McpServer.PathRefusal(cmd, ws) ?? "", string.Join(" ", cmd) + " is refused");
                Assert.Null(McpServer.PathRefusal([.. cmd.TakeWhile(x => !x.StartsWith("--")), "--store", Path.Combine(ws, "saved"), "--catalog", Path.Combine(ws, "saved")], ws), "inside the workspace");
                Assert.Null(McpServer.PathRefusal([.. cmd.Take(2), "--store", Concord.Core.Steward.Catalog.NexusCatalogLocation.Resolve()], null), "Concord's own");
            }
        }
        finally { foreach (var d in new[] { ws, rel, elsewhere, inst }) Directory.Delete(d, true); }
    }

    /// <summary>Review M1: patches local --out wrote over the profile's modlist.txt. Every action that takes --out in its
    /// args, as the tool call prepares it: outside the workspace is refused, an existing file too, a new one inside runs.</summary>
    [Test]
    public static void An_out_in_args_never_names_an_existing_file_or_one_outside()
    {
        var ws = Temp("ws");
        var profile = Temp("profile");
        try
        {
            var modlist = Path.Combine(profile, "modlist.txt");
            var mine = Path.Combine(ws, "notes.md");
            File.WriteAllText(modlist, "+Mod");
            File.WriteAllText(mine, "mine");
            File.WriteAllText(Path.Combine(ws, "workspace.json"), "{\"instance\": \"C:/Nowhere/MO2\", \"profile\": \"P\", \"created\": \"x\", \"concord_version\": \"x\"}");
            string? Refusal(string tool, string action, params string[] args)
            {
                var (call, problem) = McpServer.Prepare(tool, new System.Text.Json.Nodes.JsonObject
                    { ["action"] = action, ["args"] = new System.Text.Json.Nodes.JsonArray(args.Select(x => (System.Text.Json.Nodes.JsonNode)x).ToArray()) });
                Assert.Null(problem, action + " is prepared");
                Assert.True(call!.Cmd!.Any(x => x.StartsWith("--out", StringComparison.OrdinalIgnoreCase)), action + " passes --out on");
                return McpServer.PathRefusal(call.Cmd!, ws);
            }
            foreach (var sub in new[] { "local", "pool", "fomod", "facts", "age", "review", "candidates" })
            {
                Assert.Contains("outside the workspace", Refusal("concord_steward", "patches", sub, "--out", modlist) ?? "", sub + " over the profile's list");
                Assert.Contains("outside the workspace", Refusal("concord_steward", "patches", sub, "--OUT", modlist) ?? "", sub + " in capitals");
                Assert.Contains("exists already", Refusal("concord_steward", "patches", sub, "--out", mine) ?? "", sub + " over a file in the workspace");
                Assert.Null(Refusal("concord_steward", "patches", sub, "--out", Path.Combine(ws, "state", "new.json")), sub + " as a new file");
            }
            foreach (var cmd in new[] { new[] { "catalog", "names" }, ["author", "facts"], ["installs", "import-ric"], ["plugin", "update"], ["plugin", "diff"] })
            {
                Assert.Contains("outside the workspace", McpServer.PathRefusal([.. cmd, "--Out=" + modlist], ws) ?? "", cmd[0] + " outside");
                Assert.Contains("exists already", McpServer.PathRefusal([.. cmd, "--out", mine], ws) ?? "", cmd[0] + " over a file");
                Assert.Null(McpServer.PathRefusal([.. cmd, "--out", Path.Combine(ws, "new.json")], ws), cmd[0] + " as a new file");
            }
        }
        finally { foreach (var d in new[] { ws, profile }) Directory.Delete(d, true); }
    }

    [Test]
    public static void A_report_never_replaces_another_file_without_a_backup()
    {
        var dir = Temp("backup");
        try
        {
            var victim = Path.Combine(dir, "victim.txt");
            File.WriteAllText(victim, "precious");
            var backup = Concord.Cli.Program.WriteReport(victim, "# Release check\n\nok\n");
            Assert.True(backup != null && File.ReadAllText(backup) == "precious", "the file that was there is kept as a .bak");
            Assert.Contains("# Release check", File.ReadAllText(victim), "and the report written");
            Assert.Null(Concord.Cli.Program.WriteReport(victim, "# Release check\n\nagain\n"), "an earlier report of the same kind is replaced plainly");
            Assert.Equal(1, Directory.GetFiles(dir, "*.bak").Length, "one backup");
            Assert.Null(Concord.Cli.Program.WriteReport(Path.Combine(dir, "new.md"), "# Deploy check\n"), "a new file needs none");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Release_and_deploy_check_reports_go_into_the_workspace_not_temp()
    {
        var ws = Temp("ws41");
        var none = Temp("none41");
        var rel = Temp("rel41");
        try
        {
            File.WriteAllText(Path.Combine(ws, "workspace.json"), "{\"instance\": \"x\", \"profile\": \"P\", \"created\": \"x\", \"concord_version\": \"x\"}");
            Directory.CreateDirectory(Path.Combine(ws, "state"));
            var o = new Dictionary<string, string> { ["workspace"] = ws };
            Assert.Equal(Path.Combine(Path.GetFullPath(ws), "state", "release-check.md"), Concord.Cli.Program.ReportInWorkspace(o, "release-check.md"), "the workspace's state folder");
            Assert.Null(Concord.Cli.Program.ReportInWorkspace(new Dictionary<string, string> { ["workspace"] = none }, "x.md"), "no workspace: printed only");

            File.WriteAllText(Path.Combine(rel, "readme.txt"), "hello");
            var text = Capture(() => Concord.Cli.Program.Dispatch(["release", "check", rel, "--workspace", ws, "--account", "nobodyhere"]), out _);
            Assert.True(File.Exists(Path.Combine(ws, "state", "release-check.md")), "release check wrote into the workspace: " + text);
            Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "concord-release-check.md")) &&
                         File.GetLastWriteTimeUtc(Path.Combine(Path.GetTempPath(), "concord-release-check.md")) > DateTime.UtcNow.AddMinutes(-1),
                "and not into %TEMP%");

            var deploy = Path.Combine(rel, "DEPLOY.md");
            File.WriteAllText(deploy, "Live mod: " + rel + "\n");
            Capture(() => Concord.Cli.Program.Dispatch(["deploy", "check", deploy, "--workspace", ws]), out _);
            Assert.True(File.Exists(Path.Combine(ws, "state", "deploy-check.md")), "deploy check too");
            var printed = Capture(() => Concord.Cli.Program.Dispatch(["deploy", "check", deploy, "--workspace", none]), out _);
            Assert.Contains("not written to a file", printed, "with no workspace the report is printed only");
            Assert.Contains("# Deploy check", printed, "the whole report");
        }
        finally { foreach (var d in new[] { ws, none, rel }) Directory.Delete(d, true); }
    }
}
