using System.Text.Json.Nodes;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>The MCP server's contract (lane concordmcp1218, FINDINGS.md F1-F21): value lists, minimums and what one
/// value needs are refused by the server itself, at once; capped answers keep their own file and whole characters; the
/// CLI answers a bad file, folder, limit or empty list in plain words; a writer that waits too long for the workspace
/// says so instead of crashing. tools/mcp_contract.py runs the same against a real server.</summary>
public static class McpContractTests
{
    private static McpServer.Tool T(string name) => McpServer.Tools.First(t => t.Name == name);

    private static string? Check(string tool, JsonObject args) => McpServer.Invalid(T(tool).Schema, args) ?? McpServer.Unmet(T(tool), args);

    [Test]
    public static void Value_lists_minimums_and_lists_are_checked_by_the_server()
    {
        Assert.Contains("must be one of: status | auto | draft", Check("concord_rank", new() { ["action"] = "bogus" }) ?? "", "an action outside the list");
        Assert.Contains("'tier'", Check("concord_map", new() { ["action"] = "status", ["tier"] = "bogus" }) ?? "", "an optional value list");
        Assert.Contains("1 or more", Check("concord_strings", new() { ["mod"] = "M", ["limit"] = 0 }) ?? "", "a limit of 0");
        Assert.Contains("0 or more", Check("concord_chronicle", new() { ["action"] = "compact", ["keep"] = -1 }) ?? "", "keep -1");
        Assert.Contains("at least one item", Check("concord_pex", new() { ["scripts"] = new JsonArray() }) ?? "", "an empty required list");
        Assert.Contains("a whole number", Check("concord_strings", new() { ["mod"] = "M", ["limit"] = "3" }) ?? "", "plain words for an integer");
        Assert.Null(Check("concord_strings", new() { ["mod"] = "M", ["limit"] = 1 }), "the minimum itself");
        var tier = T("concord_map").Schema["properties"]!["tier"]!;
        Assert.Equal("recheck|deep|light|code|auto", string.Join("|", tier["enum"]!.AsArray().Select(x => x!.GetValue<string>())), "the schema declares the values");
        Assert.Equal(1, T("concord_pex").Schema["properties"]!["scripts"]!["minItems"]!.GetValue<int>(), "a required list declares minItems");
    }

    [Test]
    public static void What_one_value_needs_is_refused_at_once()
    {
        (string Tool, JsonObject Args, string Needs)[] refused =
        [
            ("concord_ask", new() { ["action"] = "answer" }, "'id'"), ("concord_ask", new() { ["action"] = "answer", ["id"] = "q" }, "'value'"),
            ("concord_decide", new() { ["action"] = "put" }, "'file'"), ("concord_decide", new() { ["action"] = "queue" }, "'mods'"),
            ("concord_deliver", new() { ["action"] = "install" }, "'to'"), ("concord_deliver", new() { ["action"] = "install", ["to"] = "" }, "'to'"),
            ("concord_rules", new() { ["action"] = "off", ["id"] = "B11" }, "'file'"), ("concord_test", new() { ["action"] = "record", ["id"] = "x" }, "'result'"),
            ("concord_chronicle", new() { ["action"] = "use", ["ids"] = new JsonArray() }, "'ids'"), ("concord_chronicle", new() { ["action"] = "draft" }, "'mod'"),
            ("concord_chronicle", new() { ["action"] = "compact", ["step"] = "put" }, "'file'"), ("concord_bridge", new() { ["action"] = "migrate", ["op"] = "use" }, "'ids'"),
            ("concord_map", new() { ["action"] = "draft" }, "'all'"), ("concord_rank", new() { ["action"] = "draft" }, "'jobs'"),
            ("concord_crashes", new() { ["verdict"] = "fixed" }, "'number'"), ("concord_skyrimnet", new() { ["key"] = "k" }, "'verdict'"),
            ("concord_live", new() { ["action"] = "apply" }, "'file'"), ("concord_live", new() { ["action"] = "diff", ["file"] = "a" }, "'old'"), ("concord_ignore", new() { ["action"] = "add" }, "'mods'"),
            ("concord_dossier", new(), "'mods'"), ("concord_dossier", new() { ["mods"] = new JsonArray("M"), ["quest"] = "Q" }, "'dialogue'"),
            ("concord_controls", new() { ["all"] = false }, "'all'"), ("concord_which", new(), "'under'"),
        ];
        foreach (var (tool, args, needs) in refused)
            Assert.Contains(needs, Check(tool, args) ?? "", $"{tool} {args.ToJsonString()}");
        (string Tool, JsonObject Args)[] fine =
        [
            ("concord_ask", new() { ["action"] = "answer", ["id"] = "q", ["value"] = "v" }), ("concord_ask", new() { ["action"] = "status" }),
            ("concord_decide", new() { ["action"] = "queue", ["all"] = true }), ("concord_map", new() { ["action"] = "draft", ["all"] = true }),
            ("concord_map", new() { ["action"] = "status" }), ("concord_chronicle", new() { ["action"] = "compact", ["step"] = "plan" }),
            ("concord_bridge", new() { ["action"] = "migrate" }), ("concord_crashes", new()), ("concord_skyrimnet", new() { ["action"] = "worldcheck" }),
            ("concord_ignore", new() { ["action"] = "list" }), ("concord_ignore", new()), ("concord_dossier", new() { ["all"] = true }),
            ("concord_which", new() { ["under"] = "scripts" }), ("concord_controls", new() { ["mods"] = new JsonArray("M") }),
        ];
        foreach (var (tool, args) in fine)
            Assert.Null(Check(tool, args), $"{tool} {args.ToJsonString()} passes");
        foreach (var n in McpServer.Needs)
        {
            var props = T(n.Tool).Schema["properties"]!.AsObject();
            Assert.True(n.When.Length == 0 || props.ContainsKey(n.When), $"{n.Tool}: '{n.When}' is an argument");
            Assert.True(n.Needs.Split('|').All(props.ContainsKey), $"{n.Tool}: '{n.Needs}' are arguments");
        }
    }

    /// <summary>Every value of every value list turns into a command line of a known command (no value list names an
    /// action the CLI lacks).</summary>
    [Test]
    public static void Every_listed_value_runs_a_known_command()
    {
        foreach (var t in McpServer.Tools)
            foreach (var (name, p) in t.Schema["properties"]!.AsObject().Where(x => x.Value!["enum"] is not null))
                foreach (var v in p!["enum"]!.AsArray().Select(x => x!.GetValue<string>()))
                {
                    var args = new JsonObject { [name] = v };
                    foreach (var r in t.Schema["required"]!.AsArray().Select(x => x!.GetValue<string>()).Where(r => r != name))
                        args[r] = t.Schema["properties"]![r]!["enum"] is JsonArray e ? e[0]!.GetValue<string>() : "x";
                    var cmd = t.Args(args);
                    Assert.True(Concord.Cli.Program.Commands.ContainsKey(cmd[0]), $"{t.Name} {name}={v} runs '{cmd[0]}'");
                }
    }

    [Test]
    public static void Two_capped_answers_keep_their_own_file_and_whole_characters()
    {
        var ws = Directory.CreateTempSubdirectory("concord-mcp-").FullName;
        try
        {
            var state = Directory.CreateDirectory(Path.Combine(ws, "state")).FullName;
            var old = Path.Combine(state, "mcp-last-concord_x.txt");
            File.WriteAllText(old, "old");
            File.SetLastWriteTime(old, DateTime.Now.AddDays(-2));
            var a = McpServer.Cap("A" + new string('a', 40_000), "concord_x", ws);
            var b = McpServer.Cap("B" + new string('b', 40_000), "concord_x", ws);
            string FileOf(string capped) => capped.Split("the full output: ")[1].Split(" ...]")[0];
            Assert.True(FileOf(a) != FileOf(b), "one file per answer");
            Assert.True(File.ReadAllText(FileOf(a)).StartsWith('A') && File.ReadAllText(FileOf(b)).StartsWith('B'), "each holds its own text");
            Assert.False(File.Exists(old), "files older than a day are removed");

            // an astral character across either cut stays whole (a lone surrogate cannot go into JSON)
            var emoji = char.ConvertFromUtf32(0x1F600);
            var text = new string('x', McpServer.MaxText - 6_000 - 1) + emoji + new string('y', 30_000) + emoji + new string('z', 5_999);
            var capped = McpServer.Cap(text, "concord_x", ws);
            Assert.False(capped.Where((c, i) => char.IsHighSurrogate(c) && (i + 1 >= capped.Length || !char.IsLowSurrogate(capped[i + 1]))).Any(), "no lone high surrogate");
            Assert.False(capped.Where((c, i) => char.IsLowSurrogate(c) && (i == 0 || !char.IsHighSurrogate(capped[i - 1]))).Any(), "no lone low surrogate");
            Assert.False(capped.Contains('�'), "no replacement character: a pair on the cut goes whole");
            var head = capped[..capped.IndexOf("\n\n[... ")];
            var tail = capped[(capped.IndexOf(" ...]\n\n") + 7)..];
            var counted = capped[(head.Length + 7)..].Split(" characters")[0];
            Assert.Equal((text.Length - head.Length - tail.Length).ToString("N0"), counted, "the cut count adds up");
        }
        finally { Directory.Delete(ws, true); }
    }

    [Test]
    public static void Bad_files_folders_and_lists_are_said_plainly()
    {
        var ws = Directory.CreateTempSubdirectory("concord-cli-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(ws, "state"));
            var missing = Path.Combine(ws, "no", "such");
            Assert.Equal(1, Concord.Cli.Program.Dispatch(["keys", Path.Combine(missing, "x.ini")]), "keys: a missing file");
            Assert.Equal(@"no such file or folder: C:\no\such.json",
                Concord.Cli.Program.Plain(new DirectoryNotFoundException(@"Could not find a part of the path 'C:\no\such.json'.")), ".NET's words become plain");
            Assert.Equal(@"no such file or folder: C:\x.ini", Concord.Cli.Program.Plain(new FileNotFoundException(@"Could not find file 'C:\x.ini'.")), "a missing file");
            Assert.Equal("rules\\jobs.yaml not found next to concord.exe",
                Concord.Cli.Program.Plain(new FileNotFoundException("rules\\jobs.yaml not found next to concord.exe")), "Concord's own words stay");
            foreach (var opt in new[] { "--my-games", "--skse-logs", "--dir" })
                Assert.Equal(1, Concord.Cli.Program.Dispatch(["verify", "--workspace", ws, opt, missing]), $"{opt}: a missing folder");

            // a writer that waits past the lock wait gives up with a message, not an unhandled IOException
            using var held = new FileStream(Path.Combine(ws, "state", ".write.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var wait = Concord.Cli.Program.LockWait;
            try
            {
                // an action the command lacks is a usage error at once, not after the lock
                Concord.Cli.Program.LockWait = TimeSpan.FromSeconds(20);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var c in new[] { "rank", "decide", "rules", "bridge", "chronicle", "test", "update", "deliver" })
                    Assert.Equal(1, Concord.Cli.Program.Dispatch([c, "bogus", "--workspace", ws]), $"{c} bogus fails");
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"without waiting for the lock ({sw.Elapsed.TotalSeconds:0.0} s)");
                Concord.Cli.Program.LockWait = TimeSpan.FromSeconds(1);
                Assert.Equal(3, Concord.Cli.Program.Dispatch(["ignore", "add", "X", "--workspace", ws]), "the lock wait ends as busy (exit code 3, M16)");
            }
            finally { Concord.Cli.Program.LockWait = wait; }
        }
        finally { Directory.Delete(ws, true); }
    }

    // grok-020-prepub's C2 test, kept on mcpsafe020's one rule (rc020b): out= the AI names through either tool shape
    // (grouped concord_release, or the per-command tool) reaches PathRefusal; outside the workspace and the checked folders
    // it is refused, %TEMP% included; inside the workspace, or no out= at all, it runs
    [Test]
    public static void Release_check_out_path_is_confined_to_the_workspace_on_both_tool_shapes()
    {
        var ws = Path.Combine(Path.GetTempPath(), "concord-c2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ws);
        File.WriteAllText(Path.Combine(ws, "workspace.json"), "{\"instance\": \"C:/Nowhere/MO2\", \"profile\": \"P\", \"created\": \"x\", \"concord_version\": \"x\"}");
        try
        {
            var outside = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "concord-victim.txt");
            var traversal = Path.Combine(ws, "..", "concord-victim.txt");
            var temp = Path.Combine(Path.GetTempPath(), "concord-release-check-test.md");
            var inside = Path.Combine(ws, "state", "release-check.md");
            string? Refusal(JsonObject args)
            {
                var (call, problem) = McpServer.Prepare("concord_release", args);
                Assert.Null(problem, "the call is prepared");
                return McpServer.PathRefusal(call!.Cmd!, ws);
            }
            foreach (var bad in new[] { outside, traversal, temp })
            {
                Assert.Contains("outside the workspace", Refusal(new() { ["action"] = "release", ["out"] = bad }) ?? "", $"grouped out= {bad} is refused");
                Assert.Contains("outside the workspace", Refusal(new() { ["out"] = bad }) ?? "", $"per-command out= {bad} is refused");
            }
            Assert.Null(Refusal(new() { ["action"] = "release", ["out"] = inside }), "grouped out= inside the workspace runs");
            Assert.Null(Refusal(new() { ["action"] = "release" }), "grouped release without out= runs");
        }
        finally { Directory.Delete(ws, true); }
    }
}