using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>Lane guifix2_1221 (21 Dec 2026): the findings of the two re-tests of the full Concord Desktop (no-AI and AI)
/// that live in Concord itself; the window's own fixes are in Concord.Desktop.Tests and the web suites.</summary>
public static class GuiFix2Tests
{
    private static string Temp() => Directory.CreateTempSubdirectory("concord-fix2-").FullName;

    private static void Clean(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Touch(string path, string text = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static AppEnv Env(string t, Dictionary<string, string>? vars = null)
    {
        vars ??= [];
        var home = Path.Combine(t, "home");
        Directory.CreateDirectory(home);
        return new AppEnv(home, Path.Combine(t, "Roaming"), Path.Combine(t, "Local"), n => vars.GetValueOrDefault(n));
    }

    private static string Mo2(string root)
    {
        Touch(Path.Combine(root, "ModOrganizer.ini"), "[General]\ngameName=Skyrim Special Edition\nselected_profile=@ByteArray(Default)\n");
        Touch(Path.Combine(root, "profiles", "Default", "modlist.txt"), "");
        Directory.CreateDirectory(Path.Combine(root, "mods"));
        return root;
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    /// <summary>AI re-test B1 (serious): import-ric's "--replace A;B" made --replace a value option for every command, so
    /// `connect claude-code --part server --replace` (the window's Replace...) failed "--replace needs a value".</summary>
    [Test]
    public static void Connect_replace_is_a_switch_again_while_import_ric_keeps_its_value()
    {
        var t = Temp();
        var keep = new[] { "CLAUDE_CONFIG_DIR", "LOCALAPPDATA", "PATH" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            var cfg = Path.Combine(t, "claude");
            Touch(Path.Combine(cfg, ".claude.json"), """{"mcpServers":{"concord":{"type":"stdio","command":"C:\\Tools\\OtherConcord\\concord.exe","args":["mcp"]}}}""");
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", cfg);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(t, "Local"));
            // a claude on PATH: without one the dry run says "unavailable" (rctest1221); a file named claude.exe is enough
            Environment.SetEnvironmentVariable("PATH", Path.Combine(t, "nobin"));
            var (code0, text0) = Cli("connect", "claude-code", "--part", "server", "--replace", "--dry-run", "--json");
            Assert.True(code0 == 2 && text0.Contains("\"unavailable\"") && text0.Contains("claude mcp"), "no claude on PATH: the dry run says so, with the lines to run: " + text0);
            Touch(Path.Combine(t, "bin", "claude.exe"));
            Environment.SetEnvironmentVariable("PATH", Path.Combine(t, "bin"));
            var (code, text) = Cli("connect", "claude-code", "--part", "server", "--replace", "--dry-run", "--json");
            Assert.False(text.Contains("needs a value"), "connect --replace is a switch: " + text);
            Assert.Equal(0, code, "the dry run of a replace answers: " + text);
            var r = JsonNode.Parse(text.Trim().Split('\n').Last(l => l.TrimStart().StartsWith('{')))!;
            Assert.Equal("dry-run", r["state"]!.GetValue<string>(), "a replace to make, not exists-outside");
            Assert.Contains("mcp remove --scope user concord", r.ToJsonString(), "the other Concord's entry goes first");
            // the same switch before the app name's options, and with nothing after it
            Assert.False(Cli("connect", "claude-code", "--part", "server", "--dry-run", "--json", "--replace").Text.Contains("needs a value"), "--replace last");
            Assert.Contains("--replace needs a value", Cli("installs", "import-ric", "--ric-dir", t, "--replace").Text, "import-ric's --replace still takes its list");
            Assert.Contains("--replace", Cli("help").Text, "the usage names connect's --replace");
        }
        finally
        {
            foreach (var (k, v) in keep) Environment.SetEnvironmentVariable(k, v);
            Clean(t);
        }
    }

    /// <summary>AI re-test B2: a user's own "housecarl" entry in Claude Code was reported as added by Concord, and Remove
    /// took it out. Now only the entry Concord's record names is Concord's; the user's own is named and left alone.</summary>
    [Test]
    public static void A_users_own_housecarl_entry_is_never_claimed_or_removed()
    {
        var t = Temp();
        var calls = new List<string>();
        var real = Connect.RunProgram;
        var pinned = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        Connect.RunProgram = (exe, args) => { calls.Add(string.Join(" ", args)); return (0, ""); };
        try
        {
            var env = Env(t, new() { ["PATH"] = Path.Combine(t, "bin") });
            Touch(Path.Combine(t, "bin", "claude.exe"));
            var ours = Path.Combine(t, "Concord", "tools", "houseCARL", "server", "housecarl-mcp.exe");
            // houseCARL "installed" on any PC: the checklist finds this dummy file, never one on the machine (so a missing
            // Action below is the user's entry, not a houseCARL that is not there)
            Touch(ours);
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", ours);
            ConnectResult Hc(bool undo = false) =>
                Connect.Run("claude-code", "housecarl", undo, false, true, false, false, env, @"C:\Concord\concord.exe", Path.Combine(t, "plugin"), ours, false);
            var json = Path.Combine(env.Home, ".claude.json");
            var theirs = Path.Combine(t, "Tools", "MyHouseCarl", "housecarl-mcp.exe");
            Touch(theirs);
            Touch(json, """{"mcpServers":{"housecarl":{"type":"stdio","command":"THEIRS","args":[],"env":{"HouseCarl__Mo2InstanceDir":"D:\\MO2"}}}}""".Replace("THEIRS", theirs.Replace("\\", "\\\\")));

            var add = Hc();
            Assert.Equal("exists-outside", add.State, "the user's own entry: not 'already' (" + add.Message + ")");
            Assert.Contains(theirs, add.Message, "it names what is there");
            Assert.Contains("not added by Concord", add.Message, "and whose it is");
            var undo = Hc(undo: true);
            Assert.Equal("exists-outside", undo.State, "Remove leaves it: " + undo.Message);
            Assert.Equal(0, calls.Count, "no claude command ran");

            var app = AiApps.Detect(env).First(a => a.Id == "claude-code");
            Assert.False(app.HouseCarlByConcord, "detection: not Concord's");
            var pre = new SetupReport { Profile = "Default", Checks = [] };
            var row = Checklist.Build(pre, new Instance(Mo2(Path.Combine(t, "mo2"))), "ai", [app], ["claude-code"], @"C:\Concord\concord.exe")
                .Rows.First(r => r.Id == "housecarl_in_claude_code");
            Assert.Equal("ok", row.Status, "it is there and works");
            Assert.Contains("your own entry", row.Detail, "said as the user's");
            Assert.Equal(null, row.Action, "no action: the window offers no Remove");

            // Concord adds its own: the record names the command, and then it is Concord's to remove
            Touch(json, """{"mcpServers":{}}""");
            Assert.Equal("added", Hc().State, "added when there is none");
            Assert.True(File.Exists(Connect.RecordFile(env)), "the record is kept");
            Touch(json, "{\"mcpServers\":{\"housecarl\":{\"type\":\"stdio\",\"command\":" + JsonValue.Create(ours).ToJsonString() + ",\"args\":[]}}}");
            app = AiApps.Detect(env).First(a => a.Id == "claude-code");
            Assert.True(app.HouseCarlByConcord, "detection: Concord's own now");
            Assert.Equal("already", Hc().State, "Concord's own entry: nothing to do");
            row = Checklist.Build(pre, new Instance(Mo2(Path.Combine(t, "mo2b"))), "ai", [app], ["claude-code"], @"C:\Concord\concord.exe")
                .Rows.First(r => r.Id == "housecarl_in_claude_code");
            Assert.Contains("added by Concord", row.Detail, "said as Concord's");
            Assert.Contains("--part housecarl", row.Action ?? "", "its Remove is offered");
            Assert.Equal("removed", Hc(undo: true).State, "and Remove takes it out");
            Assert.False(File.ReadAllText(Connect.RecordFile(env)).Contains("claude-code housecarl"), "the record goes with it");
        }
        finally
        {
            Connect.RunProgram = real;
            Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", pinned);
            Clean(t);
        }
    }

    /// <summary>Codex: a [mcp_servers.housecarl] table without Concord's markers is the user's (not Concord's).</summary>
    [Test]
    public static void A_codex_housecarl_table_is_concords_only_with_its_marker()
    {
        var t = Temp();
        try
        {
            var env = Env(t, new() { ["CODEX_HOME"] = Path.Combine(t, "codex") });
            var toml = Path.Combine(t, "codex", "config.toml");
            Touch(toml, "[mcp_servers.housecarl]\ncommand = 'C:\\Tools\\h.exe'\n");
            Assert.False(AiApps.Detect(env).First(a => a.Id == "codex").HouseCarlByConcord, "no marker: the user's");
            Touch(toml, "# >>> concord housecarl\n[mcp_servers.housecarl]\ncommand = 'C:\\Tools\\h.exe'\n# <<< concord housecarl\n");
            Assert.True(AiApps.Detect(env).First(a => a.Id == "codex").HouseCarlByConcord, "Concord's marked block");
        }
        finally { Clean(t); }
    }

    /// <summary>no-AI re-test A20: Papyrus Pitfalls had no download link, and its row said "download" it from nowhere. It is
    /// public now, so every tool names its page.</summary>
    [Test]
    public static void A_missing_tool_names_its_page()
    {
        var m = ToolFinder.Missing("pitfalls");
        Assert.Contains("download Papyrus Pitfalls from https://www.nexusmods.com/skyrimspecialedition/mods/204994", m, "its page (public since 0.2.3)");
        Assert.True(ToolFinder.Known.All(t => t.Page.StartsWith("https://", StringComparison.Ordinal)), "no tool without a page");
        Assert.Contains("nexusmods.com", ToolFinder.Missing("resaver"), "a tool with a page still names it");
    }

    /// <summary>AI re-test B10: the AI did not find the saved Nexus pages or the install history. The server's instructions
    /// name both, and the install history has an action (show / gaps / choices; join and import-ric since concordquick2_1221).</summary>
    [Test]
    public static void The_saved_pages_and_the_install_history_are_reachable_over_mcp()
    {
        var tool = McpServer.Tools.First(x => x.Name == "concord_installs");
        Assert.Equal("installs|gaps", string.Join("|", tool.Args(new JsonObject { ["args"] = new JsonArray("gaps") })), "gaps passes through");
        Assert.Equal("installs|choices|Some Mod", string.Join("|", tool.Args(new JsonObject { ["args"] = new JsonArray("choices", "Some Mod") })), "choices MOD");
        // join and import-ric write only the workspace: MCP actions too since concordquick2_1221 (Concord021bTests)
        Assert.Equal("installs|join|--dry-run", string.Join("|", tool.Args(new JsonObject { ["args"] = new JsonArray("join", "--dry-run") })), "join passes through");
        var (action, _, problem) = McpServer.Resolve("concord_steward", new JsonObject { ["action"] = "installs" });
        Assert.Equal(null, problem, "concord_steward action=installs resolves");
        Assert.True(action != null, "and names the action");
        var src = File.ReadAllText(Path.Combine(Repo(), "src", "Concord", "McpServer.cs"));
        Assert.Contains("Saved Nexus pages", src, "the instructions name the saved pages");
        Assert.Contains("concord_steward action=installs", src, "and the install history");
        // pairs belong to patches local; pool and fomod drop them instead of failing the call (AI re-test B8)
        var patches = McpServer.Tools.First(x => x.Name == "concord_patches");
        var pool = patches.Args(new JsonObject { ["action"] = "pool", ["pairs"] = new JsonArray("A.esp|B.esp") });
        Assert.False(pool.Contains("--pair"), "pool gets no --pair");
        Assert.True(patches.Args(new JsonObject { ["action"] = "local", ["pairs"] = new JsonArray("A.esp|B.esp") }).Contains("--pair"), "local keeps it");
    }

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "Concord.sln"))) d = d.Parent;
        return d?.FullName ?? throw new AssertException("no repository above the test folder");
    }
}
