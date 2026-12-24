using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>The grouped MCP tools (lane concordmcpux1218): every per-command tool sits in exactly one group, every listed
/// action resolves to that tool with its own schema and Needs, the old call forms still work, the listing stays small,
/// answers are short by default, and the server's own parts (help, jobs, questions, resources) behave.
/// tools/mcp_groups.py runs the same against a real server.</summary>
public static class McpGroupsTests
{
    [Test]
    public static void Every_command_is_in_exactly_one_group()
    {
        var grouped = McpServer.Groups.SelectMany(g => g.Commands.Select(c => "concord_" + c)).ToList();
        Assert.Equal(grouped.Count, grouped.Distinct().Count(), "no command in two groups");
        var tools = McpServer.Tools.Select(t => t.Name).ToHashSet();
        Assert.True(grouped.All(tools.Contains), "every grouped command is a tool: " + string.Join(", ", grouped.Where(g => !tools.Contains(g))));
        Assert.True(tools.All(grouped.Contains), "every tool is in a group: " + string.Join(", ", tools.Where(t => !grouped.Contains(t))));
        Assert.True(McpServer.Groups.All(g => !tools.Contains(g.Name) || g.Commands.Contains(g.Name[8..])),
            "a group named like a tool holds that tool (its old calls keep working)");
        Assert.True(McpServer.Groups.Length is >= 8 and <= 12, $"about ten groups ({McpServer.Groups.Length})");
    }

    [Test]
    public static void Every_listed_action_resolves_to_its_command()
    {
        foreach (var (name, (g, actions, listed)) in McpServer.Grouped)
        {
            var values = listed.Schema["properties"]!["action"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
            Assert.Equal(values.Count, values.Distinct().Count(), $"{name}: no action twice");
            foreach (var a in actions)
            {
                var (resolved, args, _) = McpServer.Resolve(name, new JsonObject { ["action"] = a.Name });
                Assert.True(resolved != null && resolved.Tool == a.Tool, $"{name} {a.Name} resolves to {a.Tool.Name}");
                if (a.SubArg != null) Assert.Equal(a.SubValue, args[a.SubArg]?.GetValue<string>(), $"{name} {a.Name}: the sub-argument is set");
            }
            Assert.True(McpServer.OwnActions(name).All(values.Contains), $"{name}: its own actions are listed");
            Assert.False(McpServer.Help(name, null).StartsWith("no action"), $"{name}: help without a topic");
            foreach (var v in values)
                Assert.False(McpServer.Help(name, v).StartsWith("no action"), $"{name}: help topic={v}");
        }
    }

    [Test]
    public static void Group_arguments_are_checked_by_the_command_tool()
    {
        var (_, _, missing) = McpServer.Resolve("concord_decisions", new JsonObject { ["action"] = "ask answer", ["id"] = "q" });
        Assert.Contains("'value'", missing ?? "", "a Need of the command");
        var (_, _, foreign) = McpServer.Resolve("concord_look", new JsonObject { ["action"] = "which", ["scripts"] = new JsonArray("x") });
        Assert.Contains("not an argument of action=which", foreign ?? "", "another command's argument");
        var (_, _, sub) = McpServer.Resolve("concord_look", new JsonObject { ["action"] = "report early", ["kind"] = "ingame" });
        Assert.Contains("not an argument", sub ?? "", "the sub-argument comes from the action only");
        var (_, _, bad) = McpServer.Resolve("concord_look", new JsonObject { ["action"] = "nonsense" });
        Assert.Contains("is not one of concord_look's", bad ?? "", "an unknown action names the known ones");
        var (call, problem) = McpServer.Prepare("concord_look", new JsonObject { ["action"] = "which", ["paths"] = new JsonArray("a.pex"), ["detail"] = "all" });
        Assert.True(call == null && problem!.Contains("'detail'"), "detail's values are checked");
        var (ok, _) = McpServer.Prepare("concord_look", new JsonObject { ["action"] = "which", ["paths"] = new JsonArray("a.pex"), ["detail"] = "full" });
        Assert.Equal("which a.pex", string.Join(" ", ok!.Cmd!), "the command line of the command tool");
        Assert.Equal("full", ok.Detail, "detail is the server's, not the command's");
    }

    [Test]
    public static void Old_forms_still_work()
    {
        static string[] Cmd(string tool, JsonObject args) =>
            McpServer.Prepare(tool, args) is ({ } c, null) ? c.Cmd! : throw new Exception(McpServer.Prepare(tool, args).Problem);
        Assert.Equal("map status", string.Join(" ", Cmd("concord_map", new() { ["action"] = "status" })), "concord_map action=status");
        Assert.Equal("rank status", string.Join(" ", Cmd("concord_map", new() { ["action"] = "rank status" })), "another command of a group");
        Assert.Equal("rank status", string.Join(" ", Cmd("concord_rank", new() { ["action"] = "status" })), "the old per-command name");
        Assert.Equal("update status", string.Join(" ", Cmd("concord_update", new() { ["action"] = "update status" })), "cmd sub in its own group");
        Assert.Equal("skyrimnet usage", string.Join(" ", Cmd("concord_skyrimnet", new() { ["action"] = "skyrimnet usage" })), "the long form");
        Assert.Equal("report early", string.Join(" ", Cmd("concord_look", new() { ["action"] = "report" })), "a bare command whose sub-action is optional");
        Assert.Equal("ignore", string.Join(" ", Cmd("concord_workspace", new() { ["action"] = "ignore" })), "ignore lists");
        Assert.Equal("papyrus lint", string.Join(" ", Cmd("concord_look", new() { ["action"] = "papyrus lint" }))[..12], "a shown name");
        var (_, rank) = McpServer.Prepare("concord_rank", new JsonObject { ["action"] = "status", ["detail"] = "full", ["background"] = true });
        Assert.Null(rank, "an old name takes detail and background too");
    }

    [Test]
    public static void Long_runs_go_to_the_background_and_outside_writes_ask_first()
    {
        Assert.True(McpServer.Prepare("concord_scan", new JsonObject { ["action"] = "records" }).Call!.Background, "records: a job by default");
        Assert.False(McpServer.Prepare("concord_scan", new JsonObject { ["action"] = "records", ["background"] = false }).Call!.Background, "unless background=false");
        Assert.False(McpServer.Prepare("concord_records", new JsonObject()).Call!.Background, "the old name answers when done, as before");
        Assert.False(McpServer.Prepare("concord_scan", new JsonObject { ["action"] = "loot" }).Call!.Background, "a short run is not");
        Assert.True(McpServer.Prepare("concord_ship", new JsonObject { ["action"] = "deliver install", ["to"] = "X" }).Call!.Outside != null, "an install asks");
        Assert.Null(McpServer.Prepare("concord_ship", new JsonObject { ["action"] = "deliver build" }).Call!.Outside, "a build does not");
        Assert.Null(McpServer.Prepare("concord_decisions", new JsonObject { ["action"] = "live apply", ["file"] = "f.json" }).Call!.Outside, "a dry run does not");
        Assert.True(McpServer.Prepare("concord_decisions", new JsonObject { ["action"] = "live apply", ["file"] = "f.json", ["write"] = true }).Call!.Outside != null,
            "a live write asks");
    }

    private static readonly string[] InstallX = ["deliver", "install", "--to", "X"];

    private static string? TokenIn(string? text) => text is null ? null
        : System.Text.RegularExpressions.Regex.Match(text, "confirm=\"(ok-[0-9a-f]+)\"") is { Success: true } m ? m.Groups[1].Value : null;

    [Test]
    public static void Confirm_is_a_one_time_token_bound_to_the_command()
    {
        var ws = Path.Combine(Path.GetTempPath(), "concord-approve-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        var clock = DateTime.UtcNow;
        McpServer.CanElicit = false;
        // the token flow is the user's opt-in (CONCORD_APPROVE_IN_CHAT=1, review C6); without it see McpSafeTests
        McpServer.ChatApprovalForTests = true;
        McpServer.Now = () => clock;
        try
        {
            (string? Refused, string? Approved) Ask(string? confirm, string[]? cmd = null, string? w = null) =>
                McpServer.Approval("install X", confirm, cmd ?? InstallX, w ?? ws, CancellationToken.None).GetAwaiter().GetResult();
            var first = Ask(null);
            var token = TokenIn(first.Refused);
            Assert.True(token != null && first.Approved == null, "without elicitation the question comes back with a token");
            var self = Ask("the user, in chat");
            Assert.True(self.Refused != null && self.Refused.Contains("only the token"), "a self-made approval is refused");
            Assert.True(TokenIn(self.Refused) != null, "with the question again (and a new token)");
            var other = Ask(token, ["deliver", "install", "--to", "Y"]);
            Assert.True(other.Refused?.Contains("another command") == true, "a token is for its own command only");
            var otherWs = Ask(token, null, ws + "-other");
            Assert.True(otherWs.Refused?.Contains("another command or workspace") == true, "and its own workspace only");
            var ok = Ask(token);
            Assert.True(ok.Refused == null && ok.Approved?.Contains("one-time token") == true, "the right token goes ahead");
            Assert.Contains("approvals.jsonl", ok.Approved ?? "", "and the answer says where it is logged");
            var again = Ask(token);
            Assert.True(again.Refused != null, "a token is used once");
            var late = TokenIn(Ask(null).Refused);
            clock += TimeSpan.FromMinutes(11);
            Assert.True(Ask(late).Refused != null, "a token expires after 10 minutes");
            var log = File.ReadAllLines(Path.Combine(ws, "ledger", "approvals.jsonl"));
            Assert.Equal(1, log.Length, "one approval logged");
            Assert.True(log[0].Contains("\"how\":\"token\"") && log[0].Contains("deliver install --to X"), "how and the command");
        }
        finally { McpServer.Now = () => DateTime.UtcNow; McpServer.ChatApprovalForTests = null; Directory.Delete(ws, true); }
    }

    [Test]
    public static void Elicitation_round_trip()
    {
        McpServer.CanElicit = true;
        JsonObject? sent = null;
        McpServer.SendToClient = m => sent = m;
        var ws = Path.Combine(Path.GetTempPath(), "concord-approve-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        try
        {
            // a confirm= never skips the form when the client can ask
            var asking = McpServer.Approval("install X", "the user, in chat", InstallX, ws, CancellationToken.None);
            Assert.Equal("elicitation/create", sent?["method"]?.GetValue<string>(), "the server asks the client, confirm= or not");
            Assert.False(asking.IsCompleted, "and waits for the user");
            Assert.True(McpServer.Answered(new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = sent!["id"]!.DeepClone(),
                ["result"] = new JsonObject { ["action"] = "accept", ["content"] = new JsonObject { ["approve"] = true } },
            }), "the answer is matched to the request");
            var yes = asking.GetAwaiter().GetResult();
            Assert.True(yes.Refused == null && yes.Approved?.Contains("form") == true, "a yes goes ahead");
            Assert.Contains("\"how\":\"form\"", File.ReadAllText(Path.Combine(ws, "ledger", "approvals.jsonl")), "the form's yes is logged");
            var no = McpServer.Approval("install X", null, InstallX, ws, CancellationToken.None);
            McpServer.Answered(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = sent!["id"]!.DeepClone(), ["result"] = new JsonObject { ["action"] = "decline" } });
            Assert.Contains("did not approve", no.GetAwaiter().GetResult().Refused ?? "", "a decline stops it");
            Assert.False(McpServer.Answered(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = "someone-else", ["result"] = new JsonObject() }), "a stranger's answer");
        }
        finally { McpServer.CanElicit = false; McpServer.SendToClient = null; Directory.Delete(ws, true); }
    }

    [Test]
    public static void Questions_are_read_from_ask_status()
    {
        var status = "== S0: 0 of 2 answered\n  [ ] setup.automation (bank): How much may Concord do on its own?\n" +
                     "      why: decides auto steps\n      options: ask: ask first | auto: do it   (recommended: ask)\n" +
                     "  [x] setup.done = yes\n  [ ] style.free (bank): Say it in your words\n      options: \n";
        var q = McpServer.OpenQuestions(status);
        Assert.Equal(2, q.Count, "two open questions");
        Assert.Equal("setup.automation", q[0].Id, "its id");
        Assert.Equal("ask", q[0].Recommended, "the recommendation");
        Assert.Equal(2, q[0].Options.Length, "its options");
        var form = McpServer.QuestionForm(q[0]);
        Assert.Equal("[\"ask\",\"auto\"]", form["properties"]!["choice"]!["enum"]!.ToJsonString(), "options by their name");
        Assert.Null(McpServer.QuestionForm(q[1])["properties"]!["choice"], "no options: own words only");
    }

    [Test]
    public static void Answers_are_short_by_default_and_the_listing_small()
    {
        var ws = Directory.CreateTempSubdirectory("concord-groups-").FullName;
        Directory.CreateDirectory(Path.Combine(ws, "state"));
        try
        {
            var text = string.Join("\n", Enumerable.Range(0, 2000).Select(i => $"line {i}"));
            var shortText = McpServer.Shape(text, "concord_x", ws, null);
            Assert.True(shortText.Length < McpServer.SummaryText + 300, $"summary is short ({shortText.Length})");
            Assert.Contains("detail=full", shortText, "it says how to get more");
            Assert.Contains("line 1999", shortText, "it keeps the end (the summary lines)");
            var full = McpServer.Shape(text, "concord_x", ws, "full");
            Assert.Equal(text, full, "full: the whole text when under 20,000");
            Assert.Equal("small", McpServer.Shape("small", "concord_x", ws, null), "a short answer as it is");
        }
        finally { Directory.Delete(ws, true); }
        static int Size(IEnumerable<McpServer.Tool> tools) => new JsonArray(tools.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(),
        }).ToArray()).ToJsonString().Length;
        var grouped = Size(McpServer.Grouped.Values.Select(g => g.Listed));
        var old = Size(McpServer.Tools);
        Assert.True(grouped < old * 0.45, $"the grouped listing is under 45% of the per-command one ({grouped:N0} of {old:N0} characters)");
        Assert.Equal("Only these MO2 folders", McpServer.Brief("Only these MO2 folders. More text (see help)."), "an argument's first clause");
    }

    /// <summary>tools/list as the server sends it (name, description, schema, annotations) stays under 33,000 characters,
    /// counted as tools/mcp_groups.py counts it: compact JSON, apostrophes and '+' not escaped (concord_next_merge: the
    /// write side, ESLifier and the 0.2.1 groups together).</summary>
    [Test]
    public static void Tools_list_stays_under_33000_characters()
    {
        var tools = new JsonArray(McpServer.Listed().Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(),
            ["annotations"] = McpServer.Grouped.TryGetValue(t.Name, out var g) ? McpServer.GroupAnnotations(g.Group) : McpAnnotations.For(t.Name),
        }).ToArray());
        var size = tools.ToJsonString(new System.Text.Json.JsonSerializerOptions
            { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Length;
        Assert.Equal(11, tools.Count, "the 11 groups");
        Assert.True(size < 33_000, $"tools/list under 33,000 characters ({size:N0})");
    }

    [Test]
    public static void Resources_refuse_what_they_cannot_read()
    {
        var (text, why) = McpServer.ReadResource("concord://nope/x", CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(text == null && why!.Contains("unknown resource"), "an unknown kind");
        var ws = Directory.CreateTempSubdirectory("concord-groups-").FullName;
        Directory.CreateDirectory(Path.Combine(ws, "state"));
        try
        {
            File.WriteAllText(Path.Combine(ws, "state", "plugins.json"),
                "[{\"name\":\"A.esm\",\"layer\":\"m\",\"active\":true,\"masters\":[]},{\"name\":\"B.esp\",\"layer\":\"n\",\"active\":true,\"masters\":[\"A.esm\"]}]");
            File.WriteAllText(Path.Combine(ws, "state", "crashes.md"), "# Crash triage\n\n## 1. 2x x.dll+01 - in mod 'X'\n- one\n\n## 2. 1x y.dll+02\n- two\n");
            var page = McpServer.PluginPage(ws, "a.esm");
            Assert.Contains("needed by (1): B.esp", page, "the plugins that need it");
            Assert.Contains("not a plugin", McpServer.PluginPage(ws, "C.esp"), "an unknown plugin");
            McpServer.LastWorkspace = ws;
            var (crash, _) = McpServer.ReadResource("concord://crash/1", CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(crash != null && crash.Contains("- one") && !crash.Contains("- two"), "one crash section");
            var (_, notDate) = McpServer.ReadResource("concord://ledger/yesterday", CancellationToken.None).GetAwaiter().GetResult();
            Assert.Contains("not a date", notDate ?? "", "a ledger day must be a date");
        }
        finally { McpServer.LastWorkspace = null; Directory.Delete(ws, true); }
    }
}
