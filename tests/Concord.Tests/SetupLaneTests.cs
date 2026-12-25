using System.Diagnostics;
using System.IO.Compression;
using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>Lane setup020 (22 Dec), the 0.2.0 review's setup findings: SKSE in a Root Builder mod (C14), claude.cmd's
/// command line and its time limit (C15), the plugin marketplace and the Codex block after Concord moved, the plugin's
/// rollback, and what a tool update sends to the Recycle Bin (C28), the Codex approval line (C34). Temp folders only.</summary>
public static class SetupLaneTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("concord-setup020-").FullName;

    private static void Clean(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Touch(string file, string text = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private static AppEnv Env(string t, Dictionary<string, string>? vars = null)
    {
        vars ??= [];
        var home = Path.Combine(t, "home");
        Directory.CreateDirectory(home);
        return new AppEnv(home, Path.Combine(t, "Roaming"), Path.Combine(t, "Local"), n => vars.GetValueOrDefault(n));
    }

    // ---------------- C14: SKSE through Root Builder ----------------

    [Test]
    public static void Skse_in_an_enabled_mods_Root_folder_counts()
    {
        using var sb = new Sandbox();
        // any PE file with a version stands in for SkyrimSE.exe: its version names the SKSE build looked for
        var pe = Path.Combine(AppContext.BaseDirectory, "Concord.Core.dll");
        var game = Path.Combine(sb.Root, "game");
        File.Copy(pe, Path.Combine(game, "SkyrimSE.exe"));
        var parts = FileVersionInfo.GetVersionInfo(pe).FileVersion!.Replace(", ", ".").Split('.');
        var dll = $"skse64_{parts[0]}_{parts[1]}_{parts[2]}.dll";
        SetupCheck Skse() => Preflight.Run(new Instance(sb.Root), "Test").Checks.Single(c => c.Id == "skse");

        var none = Skse();
        Assert.Equal("missing", none.Status, "nowhere: missing");
        Assert.Contains("not in the game folder", none.Detail, "says where it looked");
        Assert.Contains("Root folder", none.Detail, "and that a root-folder mod is fine");

        sb.Write($"mods/SKSE Root/Root/{dll}", "dll");
        sb.Write("mods/SKSE Root/Root/skse64_loader.exe", "exe");
        // a disabled mod's Root folder does not count
        Assert.Equal("missing", Skse().Status, "the mod is not in the mod list yet");
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(list, "+SKSE Root\n" + File.ReadAllText(list));
        var root = Skse();
        Assert.Equal("ok", root.Status, root.Detail);
        Assert.Contains("SKSE Root", root.Detail, "names the mod");
        Assert.Contains("Root Builder", root.Detail, "and how it gets there");

        File.Copy(Path.Combine(sb.Root, "mods", "SKSE Root", "Root", dll), Path.Combine(game, dll));
        File.Copy(Path.Combine(sb.Root, "mods", "SKSE Root", "Root", "skse64_loader.exe"), Path.Combine(game, "skse64_loader.exe"));
        Assert.False(Skse().Detail.Contains("Root Builder"), "in the game folder: said as before");
    }

    // ---------------- C15: claude.cmd's command line ----------------

    [Test]
    public static void A_cmd_command_line_keeps_paths_with_spaces()
    {
        var (file, line) = Connect.CommandLine(@"C:\Users\Jane Doe\AppData\Roaming\npm\claude.cmd",
            ["mcp", "add", "--scope", "user", "concord", "--", @"C:\My Tools\Concord\concord.exe", "mcp"]);
        Assert.True(file.EndsWith(@"\cmd.exe", StringComparison.OrdinalIgnoreCase), "a .cmd runs through cmd.exe");
        Assert.Equal("/d /s /c \"\"C:\\Users\\Jane Doe\\AppData\\Roaming\\npm\\claude.cmd\" mcp add --scope user concord -- \"C:\\My Tools\\Concord\\concord.exe\" mcp\"",
            line, "one more pair of quotes around the whole /c line");
        var (exe, plain) = Connect.CommandLine(@"C:\My Tools\claude.exe", ["plugin", "marketplace", "add", @"C:\My Tools\Concord\plugin\"]);
        Assert.Equal(@"C:\My Tools\claude.exe", exe, "an exe runs as it is");
        Assert.Equal("plugin marketplace add \"C:\\My Tools\\Concord\\plugin\\\\\"", plain, "a trailing backslash before the closing quote is doubled");
        Assert.Equal("\"\"", Connect.ArgQuote(""), "an empty argument stays one");
        Assert.Equal("\"say \\\"hi\\\"\"", Connect.ArgQuote("say \"hi\""), "a quote inside");
    }

    [Test]
    public static void A_cmd_script_in_a_folder_with_a_space_gets_its_arguments_whole()
    {
        var t = Temp();
        try
        {
            var script = Path.Combine(t, "Jane Doe", "claude.cmd");
            Touch(script, "@echo off\r\necho [%~1][%~2][%~3]\r\n");
            var (code, output) = Connect.RunProgram(script, ["mcp", @"C:\My Tools\Concord\concord.exe", "a b"]);
            Assert.Equal(0, code, output);
            Assert.Equal(@"[mcp][C:\My Tools\Concord\concord.exe][a b]", output.Trim(), "each argument as it was");
        }
        finally { Clean(t); }
    }

    [Test]
    public static void A_command_that_hangs_is_stopped()
    {
        var t = Temp();
        var limit = Connect.RunTimeout;
        try
        {
            var script = Path.Combine(t, "Jane Doe", "claude.cmd");
            Touch(script, "@echo off\r\nping -n 30 127.0.0.1 >nul\r\n");
            Connect.RunTimeout = TimeSpan.FromSeconds(2);
            var clock = Stopwatch.StartNew();
            var (code, output) = Connect.RunProgram(script, ["mcp", "list"]);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"it returned after {clock.Elapsed.TotalSeconds:0} s");
            Assert.Equal(-1, code, "stopped, not an exit code");
            Assert.Contains("did not end within 2 s", output, "says why");
        }
        finally
        {
            Connect.RunTimeout = limit;
            Clean(t);
        }
    }

    // ---------------- C28: the plugin after Concord moved, its rollback ----------------

    [Test]
    public static void The_plugin_is_added_again_from_a_moved_Concord_folder_and_a_half_add_is_undone()
    {
        var t = Temp();
        var calls = new List<string>();
        var real = Connect.RunProgram;
        Connect.RunProgram = (_, args) => { calls.Add(string.Join(" ", args)); return (0, ""); };
        try
        {
            var env = Env(t, new() { ["PATH"] = Path.Combine(t, "bin") });
            Touch(Path.Combine(t, "bin", "claude.exe"));
            var plugin = Path.Combine(t, "New Place", "plugin");
            Touch(Path.Combine(plugin, ".claude-plugin", "marketplace.json"), "{}");
            ConnectResult Plugin(bool dry = false) =>
                Connect.Run("claude-code", "plugin", false, dry, true, false, false, env, @"C:\New Place\concord.exe", plugin, null, false);
            var markets = Path.Combine(env.Home, ".claude", "plugins", "known_marketplaces.json");
            Touch(Path.Combine(env.Home, ".claude", "plugins", "installed_plugins.json"), "{\"plugins\":{\"concord@concord\":[{\"scope\":\"user\"}]}}");
            Touch(markets, "{\"concord\":{\"source\":{\"source\":\"directory\",\"path\":" + System.Text.Json.JsonSerializer.Serialize(plugin + "\\") + "}}}");
            Assert.Equal("already", Plugin().State, "the same folder (a trailing backslash aside): nothing to do");
            Assert.Equal(0, calls.Count, "nothing ran");

            var old = Path.Combine(t, "Old Place", "plugin");
            Touch(markets, "{\"concord\":{\"source\":{\"source\":\"directory\",\"path\":" + System.Text.Json.JsonSerializer.Serialize(old) + "}}}");
            Assert.Equal(old, AiApps.PluginMarketplaceDir(env), "the folder Claude Code reads");
            var dry = Plugin(dry: true);
            Assert.Equal("dry-run", dry.State, dry.Message);
            Assert.True(dry.Notes.Any(n => n.Contains(old)), "the dry run names the old folder");
            var moved = Plugin();
            Assert.Equal("added", moved.State, moved.Message);
            Assert.Equal($"plugin uninstall concord@concord --scope user|plugin marketplace remove concord|plugin marketplace add {plugin}|plugin install concord@concord --scope user",
                string.Join("|", calls), "out from the old folder, in from this one");

            // install fails after the marketplace was added: the marketplace comes out again
            File.Delete(Path.Combine(env.Home, ".claude", "plugins", "installed_plugins.json"));
            File.Delete(markets);
            calls.Clear();
            Connect.RunProgram = (_, args) => { calls.Add(string.Join(" ", args)); return args[1] == "install" ? (1, "no network") : (0, ""); };
            var half = Plugin();
            Assert.Equal("failed", half.State, half.Message);
            Assert.Contains("removed again", half.Message, "says the half-add was undone");
            Assert.Equal($"plugin marketplace add {plugin}|plugin install concord@concord --scope user|plugin marketplace remove concord", string.Join("|", calls), "the rollback ran");
        }
        finally
        {
            Connect.RunProgram = real;
            Clean(t);
        }
    }

    // ---------------- C28: Codex's block after Concord moved; C34: its approval line ----------------

    [Test]
    public static void A_Codex_block_for_an_old_Concord_folder_is_noticed_and_replaced()
    {
        var t = Temp();
        try
        {
            var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
            var file = Path.Combine(t, "codex", "config.toml");
            Touch(file, "model = \"x\"\n");
            ConnectResult Server(string exe, bool dry = false) =>
                Connect.Run("codex", "server", false, dry, true, false, false, env, exe, @"C:\nowhere", null, false);
            var first = Server(@"C:\Old Place\concord.exe");
            Assert.Equal("added", first.State, first.Message);
            var text = File.ReadAllText(file);
            Assert.Contains("default_tools_approval_mode = \"writes\"", text, "the approval mode stays writes (C34)");
            Assert.Contains("# writes: concord_scan and concord_look run without asking", text, "and the block says what it means");
            Assert.Equal(@"C:\Old Place\concord.exe mcp", AiApps.Detect(env).Single(a => a.Id == "codex").ConcordAt, "Codex's command is read");
            Assert.Equal("already", Server(@"C:\Old Place\concord.exe").State, "the same Concord: nothing to do");

            var dry = Server(@"C:\New Place\concord.exe", dry: true);
            Assert.Equal("dry-run", dry.State, dry.Message);
            Assert.Contains(@"C:\Old Place\concord.exe", dry.Message, "names the old folder");
            Assert.Equal(text, File.ReadAllText(file), "a dry run writes nothing");
            var moved = Server(@"C:\New Place\concord.exe");
            Assert.Equal("added", moved.State, moved.Message);
            Assert.Contains("replaced", moved.Message, "says it replaced the block");
            var after = File.ReadAllText(file);
            Assert.True(after.Contains(@"C:\New Place\concord.exe") && !after.Contains(@"C:\Old Place"), "only the new block");
            Assert.True(after.StartsWith("model = \"x\""), "the user's lines stay");
            Assert.Equal("removed", Connect.Run("codex", "server", true, false, true, false, false, env, @"C:\New Place\concord.exe", @"C:\nowhere", null, false).State,
                "undo knows the new block");
            Assert.Equal("model = \"x\"\n", File.ReadAllText(file), "and the file is as it was");

            // the user's own [mcp_servers.concord] for another folder is still left alone
            Touch(file, "[mcp_servers.concord]\ncommand = 'C:\\Elsewhere\\concord.exe'\n");
            Assert.Equal("exists-outside", Server(@"C:\New Place\concord.exe").State, "not Concord's block: never replaced");
        }
        finally { Clean(t); }
    }

    [Test]
    public static void The_Codex_approval_note_names_the_read_only_groups()
    {
        // "writes" runs a tool marked readOnlyHint without asking; the block's note names which Concord groups those are
        var readOnly = Concord.Cli.McpServer.Groups.Where(g => Concord.Cli.McpServer.GroupAnnotations(g)["readOnlyHint"]!.GetValue<bool>())
            .Select(g => g.Name).OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal("concord_look,concord_scan", string.Join(",", readOnly), "the groups the Codex note calls read-only");
    }

    // ---------------- C28: a tool update and the user's own files ----------------

    [Test]
    public static void A_tool_update_names_the_files_the_new_copy_does_not_have()
    {
        var root = Directory.CreateTempSubdirectory("concord-setup020-tools-").FullName;
        var recycle = ToolInstall.Recycle;
        var hc = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        var recycled = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", null);
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            foreach (var tool in ToolFinder.Known) ToolFinder.Forget(tool.Name);
            ToolInstall.Recycle = p => { recycled.Add(p); TestSupport.Fence.Recycle(root, p); };
            ToolInstall.NoBin = _ => null;
            ToolInstall.ProbeOverride = (_, exe) => (File.Exists(exe), "it answered (test)");
            string Zip(string name)
            {
                var path = Path.Combine(root, name);
                using var z = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var entry in new[] { "ffmpeg/bin/ffmpeg.exe", "ffmpeg/README.txt" })
                    using (var w = new StreamWriter(z.CreateEntry(entry).Open())) w.Write("x");
                return path;
            }
            var ready = ToolInstall.Inspect(Zip("ffmpeg-1.zip"), "ffmpeg");
            Assert.Contains("not checked against a known hash", ready.Message, "the one start is said before it, with what stands before it");
            var fresh = ToolInstall.Install(Path.Combine(root, "ffmpeg-1.zip"), "ffmpeg", allowUpdate: false);
            Assert.Equal("done", fresh.State, fresh.Message);
            var dest = ToolInstall.FolderFor(ToolFinder.Get("ffmpeg"));
            Touch(Path.Combine(dest, "my notes.txt"), "mine");

            var listing = ToolInstall.Inspect(Zip("ffmpeg-2.zip"), "ffmpeg");
            Assert.Equal("update", listing.State, listing.Message);
            Assert.Equal(1, listing.OldOnlyCount, string.Join(", ", listing.OldOnly));
            Assert.Equal("my notes.txt", listing.OldOnly.Single(), "the user's own file, not the ones the archive brings again");
            Assert.Contains("whole old folder goes to the Recycle Bin", listing.Message, "said before the update");
            Assert.Contains("my notes.txt", listing.Message, "with the file named");
            Assert.Contains("my notes.txt", ToolInstall.Install(Path.Combine(root, "ffmpeg-2.zip"), "ffmpeg", allowUpdate: false).Message, "and when --update is missing");

            var update = ToolInstall.Install(Path.Combine(root, "ffmpeg-2.zip"), "ffmpeg", allowUpdate: true);
            Assert.Equal("done", update.State, update.Message);
            Assert.Contains("Recycle Bin, with 1 file the new copy does not have", update.Message, "the end says where it went");
        }
        finally
        {
            foreach (var tool in ToolFinder.Known) ToolFinder.Forget(tool.Name);
            ToolFinder.ConcordDirOverride = null;
            ToolInstall.Recycle = recycle;
            ToolInstall.NoBin = Concord.Core.Util.RecycleBin.WhyNone;
            ToolInstall.ProbeOverride = null;
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", hc);
            Clean(root);
        }
    }
}
