using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;
using ConcordCli = Concord.Cli.Program;

namespace Concord.Tests;

/// <summary>The last review before 0.2.0 (22 Dec): B2 (no argument of an AI app names a program to start), S1 (no text of
/// an AI app adds an option or an action word to the command the user is asked about), S2 to S5 and S7, and the progress
/// lines the owner read on the real window.</summary>
public static class Release020Tests
{
    private static string Temp(string what)
    {
        var d = Path.Combine(Path.GetTempPath(), $"concord-{what}-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    private static JsonArray Arr(params string[] words) => new(words.Select(w => (JsonNode)w!).ToArray());

    // ---- B2 ----

    [Test]
    public static void No_tool_argument_names_a_program_to_start()
    {
        foreach (var (tool, arg, args) in new[]
                 {
                     ("concord_saves", "resaver", new JsonObject { ["resaver"] = @"C:\x\other.exe" }),
                     ("concord_papyrus_lint", "pitfalls", new JsonObject { ["pitfalls"] = @"C:\x" }),
                 })
        {
            var (call, problem) = McpServer.Prepare(tool, args);
            Assert.Null(call, $"{tool} {arg}= is refused");
            Assert.Contains(arg, problem ?? "", "the refusal names the argument");
        }
        foreach (var t in McpServer.Tools)
            foreach (var p in t.Schema["properties"]!.AsObject().Select(p => p.Key))
                Assert.False(p is "resaver" or "pitfalls" or "exe" or "housecarl" or "ffmpeg", $"{t.Name} takes no program path ({p})");
    }

    [Test]
    public static void Only_a_file_named_resaverpp_cli_is_taken_for_ReSaver()
    {
        var dir = Temp("b2");
        try
        {
            var other = Path.Combine(dir, "other.exe");
            var cli = Path.Combine(dir, ReSaver.CliName);
            File.WriteAllText(other, "");
            Assert.Null(ReSaver.Cli(other), "another program is not taken");
            Assert.Null(ReSaver.Cli(dir), "a folder without it: none");
            Assert.Null(ReSaver.Cli(Path.Combine(dir, ReSaver.GuiName)), "the window's program without the command-line one beside it: none");
            File.WriteAllText(cli, "");
            Assert.Equal(cli, ReSaver.Cli(cli), "the command-line program itself");
            Assert.Equal(cli, ReSaver.Cli(dir), "its folder");
            Assert.Equal(cli, ReSaver.Cli(Path.Combine(dir, ReSaver.GuiName)), "the window's program: the one beside it");
            Assert.Null(ReSaver.Cli(other), "another program beside it is still not taken");
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- S1 ----

    [Test]
    public static void A_text_that_starts_with_two_dashes_is_refused_by_name()
    {
        // the review's three ways around the question, one row each
        foreach (var (tool, arg, args) in new[]
                 {
                     ("concord_saves", "saves", new JsonObject { ["saves"] = Arr("clean", "MySave", "--yes") }),
                     ("concord_update", "skse_logs", new JsonObject { ["action"] = "renames", ["skse_logs"] = "--apply" }),
                     ("concord_library", "mods", new JsonObject { ["action"] = "export", ["mods"] = Arr("--to", @"C:\ws"), ["to"] = @"C:\out" }),
                 })
        {
            var (call, problem) = McpServer.Prepare(tool, args);
            Assert.Null(call, $"{tool} is not run");
            Assert.Contains($"{arg}: a value may not start with '--'", problem ?? "", $"{tool} says which argument");
        }
        // both tool shapes: the grouped tools go through the same rule
        var (grouped, why) = McpServer.Prepare("concord_logs", new JsonObject { ["action"] = "saves", ["saves"] = Arr("MySave", "--yes") });
        Assert.Null(grouped, "a grouped tool too");
        Assert.Contains("may not start with '--'", why ?? "", "with the same words");
        // the program's own StartsWith("--") names no comparison; it is by character too (InvariantGlobalization), so nothing in front hides an option from the rule
        foreach (var odd in new[] { "\u200b--yes", "\u00ad--yes", "\u200d--yes" })
#pragma warning disable CA1310
            Assert.False(odd.StartsWith("--"), "a word with an invisible character in front is no option to the program");
#pragma warning restore CA1310
        Assert.Null(McpServer.OptionText(new JsonObject { ["note"] = "a - b -- c", ["top"] = 5, ["mods"] = Arr("-Mod-", "A--B") }), "dashes elsewhere are fine");
        // args= is the command's own words, options included
        var (catalog, none) = McpServer.Prepare("concord_catalog", new JsonObject { ["args"] = Arr("search", "Alpha", "--limit", "5") });
        Assert.Null(none, "args= keeps its options");
        Assert.True(catalog!.Cmd!.Contains("--limit"), "and passes them on");
    }

    [Test]
    public static void The_words_in_args_never_say_yes_for_the_user()
    {
        // 0.2.1: args= is also the words of commands that write; the yes comes only from apply=true
        foreach (var (tool, args) in new[]
                 {
                     ("concord_plugin", Arr("write", "Mine.esp", "New.esp", "--old", "--yes")),
                     ("concord_plugin", Arr("write", "Mine.esp", "New.esp", "--YES=1")),
                     ("concord_fixit", Arr("--plugin", "--apply")),
                     ("concord_eslifier", Arr("--save", "--launch")),
                 })
        {
            var o = new JsonObject { ["args"] = args };
            if (tool == "concord_fixit") o["action"] = "links";
            if (tool == "concord_eslifier") o["action"] = "slots";
            var (call, problem) = McpServer.Prepare(tool, o);
            Assert.Null(call, $"{tool} is not run");
            Assert.Contains("is not taken here", problem ?? "", $"{tool} says why");
        }
        // a first word that is no action must not be dropped: "x undo ID" would undo without the question
        var (undo, why) = McpServer.Prepare("concord_plugin", new JsonObject { ["args"] = Arr("x", "undo", "1") });
        Assert.Null(undo, "an unknown first word is not run");
        Assert.Contains("args starts with", why ?? "", "and is named");
        var (asked, _) = McpServer.Prepare("concord_plugin", new JsonObject { ["args"] = Arr("undo", "1"), ["apply"] = true });
        Assert.NotNull(asked!.Outside, "a real undo asks the user");
    }

    [Test]
    public static void A_save_name_never_becomes_the_action_the_user_is_asked_about()
    {
        var (call, problem) = McpServer.Prepare("concord_saves", new JsonObject { ["saves"] = Arr("clean", "MySave") });
        Assert.Null(problem, "a save may be named clean");
        Assert.Equal("saves clean.ess MySave", string.Join(" ", call!.Cmd!), "it goes as a file name, not as the action");
        Assert.Null(call.Outside, "a report asks nobody");
        var (list, _) = McpServer.Prepare("concord_saves", new JsonObject { ["saves"] = Arr("list") });
        Assert.Equal("saves list.ess", string.Join(" ", list!.Cmd!), "list too");
        var (clean, _) = McpServer.Prepare("concord_saves", new JsonObject { ["action"] = "clean", ["saves"] = Arr("MySave") });
        Assert.Equal("saves clean MySave --yes", string.Join(" ", clean!.Cmd!), "the action itself is unchanged");
        Assert.NotNull(clean.Outside, "and the user is asked");
    }

    [Test]
    public static void Chronicle_compact_takes_its_step_only_from_step()
    {
        foreach (var extra in new[] { new JsonObject { ["ids"] = Arr("put", @"C:\plan.json") }, new JsonObject { ["mod"] = "put" } })
        {
            var args = new JsonObject { ["action"] = "compact" };
            foreach (var (k, v) in extra) args[k] = v!.DeepClone();
            var (call, problem) = McpServer.Prepare("concord_chronicle", args);
            Assert.Null(problem, "the call is prepared");
            Assert.Equal("chronicle compact plan", string.Join(" ", call!.Cmd!), "ids= and mod= do not reach compact");
            Assert.Null(call.Outside, "plan writes nothing outside the workspace");
        }
        var (put, _) = McpServer.Prepare("concord_chronicle", new JsonObject { ["action"] = "compact", ["step"] = "put", ["file"] = @"C:\plan.json" });
        Assert.Equal(@"chronicle compact put C:\plan.json", string.Join(" ", put!.Cmd!), "put as before");
        Assert.NotNull(put.Outside, "and the user is asked");
        var (use, _) = McpServer.Prepare("concord_chronicle", new JsonObject { ["action"] = "use", ["ids"] = Arr("a", "b") });
        Assert.Equal("chronicle use a b", string.Join(" ", use!.Cmd!), "the other actions keep their ids");
    }

    // ---- S2 ----

    [Test]
    public static void The_path_rule_refuses_a_folder_named_twice()
    {
        var ws = Temp("s2");
        try
        {
            var outside = Path.Combine(Path.GetTempPath(), "concord-s2-elsewhere");
            // a folder is a workspace only when it holds its workspace.json
            File.WriteAllText(Path.Combine(ws, "workspace.json"), new JsonObject { ["instance"] = Path.Combine(ws, "mo2"), ["profile"] = "P", ["created"] = "x", ["concord_version"] = "x" }.ToJsonString());
            var inside = Path.Combine(ws, "lib");
            Assert.Null(McpServer.PathRefusal(["library", "export", "--to", inside], ws), "one folder in the workspace");
            Assert.Contains("outside the workspace", McpServer.PathRefusal(["library", "export", "--to", outside], ws) ?? "", "one folder somewhere else");
            // twice: refused in every order, so that one folder cannot hide behind the other
            foreach (var (a, b) in new[] { (inside, outside), (outside, inside), (inside, inside) })
                Assert.Contains("is there twice", McpServer.PathRefusal(["library", "export", "--to", a, "--to", b], ws) ?? "", $"{a}, then {b}");
        }
        finally { Directory.Delete(ws, true); }
    }

    // ---- S4 ----

    [Test]
    public static void Release_check_out_never_takes_the_place_of_another_file()
    {
        var dir = Temp("s4");
        try
        {
            string? Refusal(string file) => McpServer.PathRefusal(["release", "check", dir, "--out", file], null);
            var notes = Path.Combine(dir, "notes.txt");
            Assert.Null(Refusal(notes), "a new .txt file in the checked folder");
            Assert.Null(Refusal(Path.Combine(dir, "report.md")), "a new .md file");
            File.WriteAllText(notes, "my own notes\n");
            Assert.Contains("not an earlier release report", Refusal(notes) ?? "", "someone's notes stay");
            Assert.Equal("my own notes\n", File.ReadAllText(notes), "untouched");
            File.WriteAllText(Path.Combine(dir, "empty.md"), "");
            Assert.Contains("not an earlier release report", Refusal(Path.Combine(dir, "empty.md")) ?? "", "an empty file is not a report");
            File.WriteAllText(notes, Concord.Core.Deliver.ReleaseCheck.Render(new Concord.Core.Deliver.ReleaseReport()));
            Assert.Null(Refusal(notes), "an earlier report is written again");
            Assert.Contains("not a .md or .txt", Refusal(Path.Combine(dir, "run.bat")) ?? "", "no other kind of file");
            Directory.CreateDirectory(Path.Combine(dir, "folder.md"));
            Assert.Contains("is a folder", Refusal(Path.Combine(dir, "folder.md")) ?? "", "a folder");
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- S3 ----

    [Test]
    public static void Init_leaves_a_readme_that_is_not_its_own()
    {
        using var s = new Sandbox(new Dictionary<string, string>());
        var dir = Temp("s3");
        try
        {
            var readme = Path.Combine(dir, "README.txt");
            File.WriteAllText(readme, "My project\nread me\n");
            Workspace.Init(new Instance(s.Root), "Test", dir);
            Assert.Equal("My project\nread me\n", File.ReadAllText(readme), "the folder's own README.txt stays");
            File.WriteAllText(readme, "Concord workspace for MO2 profile 'Old'.\nold text\n");
            Workspace.Init(new Instance(s.Root), "Test", dir);
            Assert.Contains("profile 'Test'", File.ReadAllText(readme), "Concord's own is written again");
            File.Delete(readme);
            Workspace.Init(new Instance(s.Root), "Test", dir);
            Assert.True(File.Exists(readme), "a missing one is written");
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- S5 ----

    [Test]
    public static void A_silent_Nexus_is_asked_once_and_marks_no_page_gone()
    {
        var ids = Enumerable.Range(1, 60).Select(i => i.ToString()).ToList();
        foreach (var reply in new[] { null, "<html>502</html>", "{\"message\":\"no upstream\"}" })
        {
            var asked = 0;
            var pages = NexusLive.Fetch(ids, _ => { asked++; return reply; }, changelog: false, pauseMs: 0);
            Assert.Equal(0, pages.Count, "no page, so none reads as gone");
            Assert.Equal(1, asked, "the first silence ends it: no wait per batch and per mod");
        }
        // it goes silent between two batches: the first batch's answers stay
        var n = 0;
        var some = NexusLive.Fetch(ids, q => ++n == 1 ? Answer(q, 1, NexusLive.Batch) : null, changelog: false, pauseMs: 0);
        Assert.Equal(NexusLive.Batch, some.Count, "what was answered is kept");
        Assert.True(some.Values.All(p => !p.Missing), "and read as pages");
        // page by page (a batch with an error in it): a page with no answer is left out; two in a row end it
        var one = new List<string>();
        var single = NexusLive.Fetch(["1", "2", "3", "4", "5"], q =>
        {
            one.Add(q);
            if (one.Count == 1) return "{\"data\":null,\"errors\":[{\"message\":\"Mod not found\"}]}";
            return q.Contains("m1:") || q.Contains("f1:") ? Answer(q, 1, 1) : null;
        }, changelog: false, pauseMs: 0);
        Assert.Equal("1", string.Join(",", single.Keys), "only the page that answered");
        Assert.Equal(1 + 2 + 2, one.Count, "the batch, page 1 and its files, then two silent pages");
    }

    /// <summary>A GraphQL answer for mods from..to with one file each (whatever q asks of them).</summary>
    private static string Answer(string q, int from, int to)
    {
        var data = new JsonObject();
        for (var i = from; i <= to; i++)
        {
            if (q.Contains($"m{i}:")) data[$"m{i}"] = new JsonObject { ["name"] = $"Mod {i}", ["version"] = "1.0", ["status"] = "published" };
            if (q.Contains($"f{i}:")) data[$"f{i}"] = new JsonArray(new JsonObject { ["fileId"] = 5, ["name"] = $"Mod {i}", ["version"] = "1.0", ["category"] = "MAIN", ["date"] = 1 });
        }
        return new JsonObject { ["data"] = data }.ToJsonString();
    }

    [Test]
    public static void The_update_check_without_network_reads_not_asked_and_saves_nothing()
    {
        var env = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        var http = ConcordCli.UpdatesHttp;
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1"); // the sandbox itself asks nothing
        Sandbox? s = null;
        try
        {
            s = new Sandbox(new Dictionary<string, string>
            {
                ["mods/Linked A/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=111\nversion=1.0\n[installedFiles]\n1\\modid=111\n1\\fileid=5\n",
                ["mods/Linked B/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=222\nversion=1.0\n",
            });
            var cacheFile = Path.Combine(s.Ws, "cache", "updates-nexus.json");
            ConcordCli.UpdatesHttp = _ => null;
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);

            JsonObject Plan(out string text)
            {
                var (code, t) = s!.Run("updates", "plan");
                Assert.Equal(0, code, "ran: " + t);
                text = t;
                return JsonNode.Parse(File.ReadAllText(s.State("updates-plan.json")))!.AsObject();
            }

            var r = Plan(out var said);
            Assert.Contains("Nexus did not answer: 2 page(s) not looked up", said, "the run says so");
            Assert.True(r["no_answer"]!.GetValue<bool>(), "and the plan");
            Assert.Equal(2, r["not_asked"]!.GetValue<int>(), "both mods");
            Assert.True(r["rows"]!.AsArray().All(x => x!["verdict"]!.GetValue<string>() == "NOT-FETCHED"), "never 'Page gone'");
            Assert.False(File.Exists(cacheFile), "nothing is saved as an answer");

            // older answers are better than none, with their own date; the file stays as it is
            var old = DateTime.Now.AddDays(-3).ToString("s");
            File.WriteAllText(cacheFile, new JsonObject
            {
                ["taken"] = old,
                ["pages"] = new JsonObject { ["111"] = new JsonObject { ["mod_id"] = "111", ["name"] = "Linked A", ["version"] = "2.0",
                    ["files"] = new JsonArray(new JsonObject { ["file_id"] = 5, ["name"] = "Linked A", ["version"] = "1.0", ["category"] = "MAIN", ["date"] = 1 }) } },
            }.ToJsonString());
            var before = File.ReadAllText(cacheFile);
            r = Plan(out said);
            Assert.Contains("using the answers of " + old, said, "it says which answers it shows");
            Assert.Equal(old, r["nexus_taken"]!.GetValue<string>(), "with their date");
            Assert.Equal(1, r["not_asked"]!.GetValue<int>(), "the other mod has no answer");
            Assert.Equal(before, File.ReadAllText(cacheFile), "the saved answers are untouched");

            // the network is back: the same command asks and saves, no --refresh needed
            ConcordCli.UpdatesHttp = q => Answer(q, 111, 111) is var a && q.Contains("m222:") ? Both(q) : a;
            r = Plan(out _);
            Assert.False(r["no_answer"]!.GetValue<bool>(), "answered");
            Assert.Equal(0, r["not_asked"]!.GetValue<int>(), "every mod");
            Assert.Contains("222", File.ReadAllText(cacheFile), "saved");
        }
        finally
        {
            ConcordCli.UpdatesHttp = http;
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", env);
            s?.Dispose();
        }

        static string Both(string q)
        {
            var a = JsonNode.Parse(Answer(q, 111, 111))!["data"]!.AsObject();
            foreach (var (k, v) in JsonNode.Parse(Answer(q, 222, 222))!["data"]!.AsObject()) a[k] = v!.DeepClone();
            return new JsonObject { ["data"] = a.DeepClone() }.ToJsonString();
        }
    }

    // ---- S7 ----

    [Test]
    public static void Internet_never_holds_while_its_settings_file_is_locked()
    {
        var dir = Temp("s7");
        var file = Path.Combine(dir, "settings.json");
        var env = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        var forced = Offline.Forced;
        var path = Offline.WindowSettingsPath;
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
        Offline.Forced = false;
        Offline.WindowSettingsPath = file;
        try
        {
            Assert.False(Offline.On, "no settings file: the window's default, not offline");
            File.WriteAllText(file, "{\"internet\": \"allow\"}");
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.True(Offline.On, "a file never read before that cannot be read: offline");
            Assert.False(Offline.On, "readable again: its own value");
            File.WriteAllText(file, "{\"internet\": \"never\"}");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
            Assert.True(Offline.On, "never");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(10));
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.True(Offline.On, "locked while the window saves it: the last value holds");
        }
        finally
        {
            Offline.WindowSettingsPath = path;
            Offline.Forced = forced;
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", env);
            Directory.Delete(dir, true);
        }
    }

    // ---- the lines the owner read on the real window ----

    [Test]
    public static void HouseCarl_start_is_said_in_words()
    {
        Assert.Equal("houseCARL 2.2.3 started", HouseCarlClient.StartedWords("{\"name\":\"houseCARL\",\"version\":\"2.2.3\"}"), "no raw JSON");
        Assert.Equal("houseCARL started", HouseCarlClient.StartedWords("{\"name\":\"houseCARL\"}"), "no version");
        Assert.Equal("houseCARL started", HouseCarlClient.StartedWords(""), "nothing sent");
    }

    [Test]
    public static void The_plugin_check_says_what_is_left_in_words()
    {
        Assert.Equal("houseCARL answers in 12 parts, a minute or more each", HcCheck.Words(12, 0, 3, null, 5_000), "nothing answered yet");
        Assert.Equal("about 3 min left", HcCheck.Words(12, 4, 3, 185, 60_000), "an estimate");
        Assert.Equal("about 40 s left", HcCheck.Words(12, 11, 1, 42, 60_000), "under a minute and a half");
        Assert.Equal("the last part is a big one: working 3 min 27 s", HcCheck.Words(12, 11, 1, -5, 207_000), "one part past the estimate");
        Assert.Equal("the last 2 parts are big ones: working 1 min 05 s", HcCheck.Words(12, 10, 2, 0, 65_000), "two parts past it");
        using var m = new RunLog { Quiet = true }.Part("plugin check", 3688, "plugins checked").With(() => HcCheck.Words(12, 11, 1, -5, 207_000));
        m.Tick(3109);
        Assert.Equal("plugin check: 3,109 of 3,688 plugins checked. The last part is a big one: working 3 min 27 s", m.Text(still: true), "the whole line, the time said once");
    }

    [Test]
    public static void A_heartbeat_is_silent_while_a_counted_part_speaks()
    {
        var sw = new StringWriter();
        var err = Console.Error;
        var was = RunLog.Jsonl;
        Console.SetError(sw);
        RunLog.Jsonl = true;
        try
        {
            var log = new RunLog();
            using var beat = log.Heartbeat(() => "still reading the records");
            using (var m = log.Part("reading quests", 100, "parts done"))
            {
                m.Tick(5);
                Thread.Sleep(5200);
            }
            Assert.False(sw.ToString().Contains("still reading the records"), "the part's own lines say it");
            Assert.True(sw.ToString().Contains("working "), "and they do come");
            Thread.Sleep(5200);
            Assert.True(sw.ToString().Contains("still reading the records"), "after the part the heartbeat speaks again");
        }
        finally
        {
            RunLog.Jsonl = was;
            Console.SetError(err);
        }
    }
}
