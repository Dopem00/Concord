using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Extract;

namespace Concord.Tests;

/// <summary>The ways a made-up password took out of Concord beside its name: the question to the user of an AI app and its log,
/// somebody else's settings, reports about a fault, copies of logs (1 January 2027). Every value here is made up.</summary>
public static class SecretsWaysTests
{
    private const string Typed = "hunter-typed";

    private static string Input(string id, string label) => $"{{\"id\": \"{id}\", \"text\": \"{label}\", \"type\": \"input\", \"valueOptions\": {{\"sourceType\": \"ModSettingString\"}}}}";

    /// <summary>A menu with a field whose label says "password" while its id does not.</summary>
    private static Dictionary<string, string> CodeMenu() => new()
    {
        ["mods/Code Mod/MCM/Config/Code/config.json"] = $"{{\"modName\": \"Code\", \"displayName\": \"Code\", \"minMcmVersion\": 9, \"content\": [{Input("sCode:Main", "Your password")}, {Input("sTitle:Main", "Title")}]}}",
        // the DLL reads MCM Helper's file itself, so a change of these settings has an effect
        ["mods/Code Mod/SKSE/Plugins/Code.dll"] = "\0Data/MCM/Settings/Code.ini\0sCode\0sTitle\0",
        ["mods/Code Mod/MCM/Config/Code/settings.ini"] = "[Main]\nsCode=\nsTitle=x\n",
    };

    [Test]
    public static void A_change_that_is_refused_is_never_asked_and_never_logged()
    {
        using var sb = new Sandbox(CodeMenu());
        sb.FakeRecords();
        Assert.Equal(0, sb.Run("sheet").Code, "sheet");
        var was = (McpServer.CanElicit, McpServer.ChatApprovalForTests);
        var log = Path.Combine(sb.Ws, "ledger", "approvals.jsonl");
        try
        {
            (McpServer.CanElicit, McpServer.ChatApprovalForTests) = (false, true);
            (string? Refused, string? Approved) Ask(string name, string value, string? yes = null)
            {
                var (call, problem) = McpServer.Prepare("concord_decisions", new JsonObject { ["action"] = "settings change", ["name"] = name, ["value"] = value, ["apply"] = true });
                Assert.Null(problem, "prepared");
                var (no, what) = McpServer.LookFirst(call!.Outside!, call.Cmd!, c => Task.FromResult(sb.Run(c))).GetAwaiter().GetResult();
                return what == null ? (no, null) : McpServer.Approval(what, yes, call.Cmd!, sb.Ws, CancellationToken.None).GetAwaiter().GetResult();
            }
            var refused = Ask("mcmhelper:Code|sCode:Main", Typed).Refused ?? "";
            Assert.True(refused.Contains("password") && refused.Contains("in the mod's own menu, or by hand"), "the reason, and what to do instead: " + refused);
            Assert.False(refused.Contains(Typed) || refused.Contains("ok-"), "no question, and not the value: " + refused);
            Assert.False(File.Exists(log), "nothing in the log");
            // the setting beside it is asked as before, and its yes counts
            var asked = Ask("mcmhelper:Code|sTitle:Main", "plain words").Refused ?? "";
            Assert.True(asked.Contains("to 'plain words'") && asked.Contains("ok-"), asked);
            Assert.True(Ask("mcmhelper:Code|sTitle:Main", "plain words", System.Text.RegularExpressions.Regex.Match(asked, "ok-[0-9a-f]+").Value).Approved != null, "the yes counts");
            Assert.Contains("plain words", File.ReadAllText(log), "and is logged");
        }
        finally { (McpServer.CanElicit, McpServer.ChatApprovalForTests) = was; }
    }

    [Test]
    public static void The_sentence_of_a_question_shows_no_more_than_its_command()
    {
        var ws = Directory.CreateTempSubdirectory("concord-secrets-").FullName;
        var was = (McpServer.CanElicit, McpServer.ChatApprovalForTests);
        try
        {
            (McpServer.CanElicit, McpServer.ChatApprovalForTests) = (false, true);
            foreach (var (name, value) in new[] { ("config:a.ini#Main.sPassword", "zqx"), ("config:a.ini#Main.sNote", "https://me:" + "hunter2@host.example/") })
            {
                string[] cmd = ["settings", "change", name, "--value", value, "--apply"];
                string? Ask(string? yes, out string? approved) { (var no, approved) = McpServer.Approval($"set {name} to '{value}' in Concord's own mod", yes, cmd, ws, CancellationToken.None).GetAwaiter().GetResult(); return no; }
                var first = Ask(null, out _) ?? "";
                Assert.True(first.Contains("set " + name) && first.Contains(Secrets.Mask) && !first.Contains("zqx") && !first.Contains("hunter2"), first);
                var token = System.Text.RegularExpressions.Regex.Match(first, "ok-[0-9a-f]+").Value;
                Assert.True(McpServer.Held(token, cmd, ws) && !McpServer.Held(token, [.. cmd, "--json"], ws) && !McpServer.Held("ok-0000000000", cmd, ws) && !McpServer.Held(null, cmd, ws), "a yes belongs to one command");
                Ask(token, out var yes);
                Assert.True(yes != null, "the yes still counts");
            }
            var log = File.ReadAllText(Path.Combine(ws, "ledger", "approvals.jsonl"));
            Assert.False(log.Contains("zqx") || log.Contains("hunter2"), log);
        }
        finally { (McpServer.CanElicit, McpServer.ChatApprovalForTests) = was; Directory.Delete(ws, true); }
    }

    /// <summary>An export of Concord 0.2.4 can hold the passwords of the one who made it.</summary>
    [Test]
    public static void Somebody_elses_saved_settings_show_no_password()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Code Mod/SKSE/Plugins/Code.ini"] = "[Main]\nsName=x\nsNote=y\n",
            ["mods/Code Mod/SKSE/Plugins/Code.dll"] = "\0Data/SKSE/Plugins/Code.ini\0sName\0sNote\0",
        });
        sb.FakeRecords();
        Assert.Equal(0, sb.Run("sheet").Code, "sheet");
        Assert.Equal(0, sb.Run("settings", "page").Code, "page");
        const string at = "config:skse/plugins/code.ini#";
        static string Row(string id, string label, string value) => $"[\"{id}\", \"{label}\", \"{value}\"]";
        var theirs = Path.Combine(sb.Root, "theirs.json");
        File.WriteAllText(theirs, "{\"kind\": \"concord-settings\", \"schema\": 1, \"made\": \"2027-01-01\", \"mods\": [{\"mod\": \"Code Mod\", \"settings\": [" + string.Join(", ",
            Row(at + "Main.sName", "Main.sName", "z"), Row(at + "Main.sNote", "Main.sNote", "password: hunter-note"), Row(at + "Login.sPassword", "Login.sPassword", "hunter-one"),
            Row(at + "Login.api_key", "Login.api_key", "hunter-two"), Row("mcmhelper:Code|sCode:Main", "Your password", "hunter-three"), Row(at + "Main.sOther", "Main.sOther", "shown")) + "]}]}");
        var (code, text) = sb.Run("settings", "compare", "--file", theirs);
        Assert.Equal(0, code, text);
        var kept = File.ReadAllText(sb.State("settings-compare.json"));
        foreach (var s in new[] { "hunter-note", "hunter-one", "hunter-two", "hunter-three" }) Assert.False(text.Contains(s) || kept.Contains(s), $"{s}: {text}\n{kept}");
        Assert.True(kept.Contains("shown") && kept.Contains("Login.sPassword") && kept.Contains("Main.sName"), "the names and the other values stay: " + kept);
        Assert.Contains("looks like a password or a key", text, "and says why one is not compared");
    }

    /// <summary>The report of a fault is made to be given to others. Only the label of this field says that it takes a password.</summary>
    [Test]
    public static void The_report_of_a_fault_keeps_no_typed_value()
    {
        using var sb = new Sandbox(CodeMenu());
        sb.FakeRecords();
        Assert.Equal(0, sb.Run("sheet").Code, "sheet");
        // a sheet nobody writes like this, so that the command really breaks: a damaged file only gets a friendly sentence
        var sheet = Directory.GetFiles(sb.State("sheets"), "*.json").First();
        var odd = JsonNode.Parse(File.ReadAllText(sheet))!.AsObject();
        odd[odd.Single(p => p.Key.Equals("settings", StringComparison.OrdinalIgnoreCase)).Key] = new JsonArray((JsonNode?)null);
        File.WriteAllText(sheet, odd.ToJsonString());
        var report = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Concord", "last-error.txt");
        if (File.Exists(report)) File.Delete(report);
        var (code, text) = sb.Run("settings", "change", "mcmhelper:Code|sCode:Main", "--value", Typed);
        Assert.True(code != 0 && File.Exists(report), "a fault with its report: " + text);
        var kept = File.ReadAllText(report);
        Assert.True(kept.Contains("settings change mcmhelper:Code|sCode:Main --value <secret>") && !kept.Contains(Typed) && !text.Contains(Typed), kept + text);
        File.Delete(report);
    }

    [Test]
    public static void A_kept_log_with_a_password_in_it_is_named()
    {
        using var sb = new Sandbox();
        var skse = Path.Combine(sb.MyGames, "SKSE");
        Directory.CreateDirectory(skse);
        File.WriteAllText(Path.Combine(skse, "skse64.log"), "SKSE64 runtime: initialize (version = 2.2.6)\n");
        File.WriteAllText(Path.Combine(skse, "Voice.log"), $"asked with api_key={Typed}\n");
        File.WriteAllText(Path.Combine(skse, "Lamps.log"), "hotkey: F5\nall lamps are lit\n");
        var (code, text) = sb.Run("logs", "keep", "--my-games", sb.MyGames);
        Assert.Equal(0, code, text);
        Assert.True(text.Contains("skse/Voice.log: " + Secrets.DoNotShare) && !text.Contains("Lamps.log") && !text.Contains(Typed), text);
        Assert.Contains(Typed, File.ReadAllText(Directory.GetFiles(Path.Combine(sb.Ws, "logs"), "Voice.log", SearchOption.AllDirectories).Single()), "the copy itself is whole");
        Directory.Delete(Path.Combine(sb.Ws, "logs"), true);
        var json = JsonNode.Parse(sb.RunSplit("logs", "keep", "--my-games", sb.MyGames, "--json").Out)!;
        Assert.Equal("[\"skse/Voice.log\"]", json["hold_a_password"]!.ToJsonString(), "for a program");
    }

    /// <summary>A library of decisions can come from somebody else, and Concord 0.2.4 put the own values of its maker into it as they were.</summary>
    [Test]
    public static void A_library_of_decisions_from_somebody_else_shows_no_key()
    {
        const string theirs = "sk-" + "hunter0123456789abcdef", stand = "4321987", mod = "Config Mod";
        var lib = Directory.CreateTempSubdirectory("concord-secretlib-").FullName;
        static string Own(Sandbox s, string? value)
        {
            var ws = Core.Work.Workspace.Open(s.Ws);
            var (file, id) = (Core.Decide.DecisionLibrary.SheetFile(ws, mod), DecisionLibraryTests.Key(ws, "iLevel"));
            var sheet = Core.Util.Json.Read<Core.Decide.SheetFile>(file)!;
            Core.Util.Json.Write(file, sheet with { Settings = sheet.Settings.Select(r => r.Id == id ? r with { User = value } : r).ToList() });
            return id;
        }
        try
        {
            using (var a = DecisionLibraryTests.List(DecisionLibraryTests.Ini, "menu v1"))
            {
                var id = Own(a, stand);
                Core.Util.Json.Write(Core.Decide.SettingDecisions.FileFor(Core.Work.Workspace.Open(a.Ws), mod), new Core.Decide.SettingDecisionFile
                    { Mod = mod, DecidedBy = "claude", Settings = [new() { Id = id, Value = "keep", Reason = "what you play with", Source = "user" }] });
                var (code, text) = a.Run("library", "decisions", "export", "--to", lib);
                Assert.Equal(0, code, text);
            }
            var held = Directory.GetFiles(lib, "*.json", SearchOption.AllDirectories).Where(f => File.ReadAllText(f).Contains(stand)).ToList();
            Assert.True(held.Count > 0, "the library holds the own value");
            foreach (var f in held) File.WriteAllText(f, File.ReadAllText(f).Replace(stand, theirs));
            // an own value here too, and none
            foreach (var (mine, why) in new[] { ("7", "there, 7 here"), (null, "is a password or a key") })
            {
                using var b = DecisionLibraryTests.List(DecisionLibraryTests.Ini, "menu v1");
                Own(b, mine);
                var (code, text) = b.Run("library", "decisions", "match", "--from", lib, "--apply");
                Assert.Equal(0, code, text);
                var all = text + string.Concat(new[] { "state", "decisions" }.Select(d => Path.Combine(b.Ws, d)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).Select(File.ReadAllText));
                Assert.False(all.Contains(theirs), "the key of somebody else: " + text);
                Assert.True(all.Contains(why), $"the reason ({why}): " + text);
            }
        }
        finally { Directory.Delete(lib, true); }
    }
}
