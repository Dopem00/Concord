using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Clash;
using Concord.Core.Decide;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>What an AI app gets to read (a1/mcpuse, 25 Dec): two questions it could not ask, and short answers that cut the
/// answer itself out.</summary>
public static class McpAnswersTests
{
    [Test]
    public static void Wontstart_and_takeout_can_be_asked_and_change_nothing()
    {
        var look = McpServer.Grouped["concord_look"];
        var names = look.Listed.Schema["properties"]!["action"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        foreach (var (action, more, cmd) in new[] { ("wontstart", null, "wontstart"), ("takeout", "Snowy Roads", "takeout Snowy Roads") })
        {
            Assert.True(names.Contains(action), action + " is listed");
            var args = new JsonObject { ["action"] = action };
            if (more != null) args["mod"] = more;
            var (call, problem) = McpServer.Prepare("concord_look", args);
            Assert.Null(problem, action);
            Assert.Equal(cmd, string.Join(" ", call!.Cmd!), "its command line");
            Assert.Null(call.Outside, action + " asks no question: it writes nothing outside the workspace");
            Assert.True(McpAnnotations.For("concord_" + action)["readOnlyHint"]!.GetValue<bool>(), action + " is read-only");
        }
        Assert.True(McpServer.GroupAnnotations(look.Group)["readOnlyHint"]!.GetValue<bool>(), "and the group stays so");
        // "wontstart off" unticks plugins: not from here, in any form
        Assert.False(names.Contains("wontstart off"), "not listed");
        foreach (var args in new[] { new JsonObject { ["action"] = "wontstart off" }, new JsonObject { ["action"] = "wontstart", ["apply"] = true }, new JsonObject { ["action"] = "wontstart", ["name"] = "off" }, new JsonObject { ["action"] = "wontstart", ["args"] = new JsonArray("off") } })
            Assert.True(McpServer.Prepare("concord_look", args).Problem != null, "refused: " + args.ToJsonString());
        Assert.True(McpServer.Prepare("concord_look", new JsonObject { ["action"] = "takeout" }).Problem != null, "takeout needs a mod");
        // a value is never an option of the command
        Assert.True(McpServer.Prepare("concord_look", new JsonObject { ["action"] = "takeout", ["mod"] = "A", ["save"] = "Save 4" }).Call!.Cmd is ["takeout", "A", "--save", "Save 4"], "a save by name");
    }

    /// <summary>A write asks for the player's yes under its old name too: the question is the grouped call's own.</summary>
    [Test]
    public static void A_write_asks_the_player_under_every_name()
    {
        var asked = 0;
        foreach (var (group, (_, actions, _)) in McpServer.Grouped)
            foreach (var a in actions)
                foreach (var words in new string[][] { [], ["undo", "x-1"], ["write", "A.esp", "n.esp"] })
                {
                    var props = a.Tool.Schema["properties"]!.AsObject();
                    var args = new JsonObject();
                    foreach (var k in new[] { "apply", "write" }) if (props[k]?["type"]?.GetValue<string>() == "boolean") args[k] = true;
                    if (words.Length > 0 && props.ContainsKey("args")) args["args"] = new JsonArray([.. words.Select(w => (JsonNode)w)]);
                    if (props.ContainsKey("step")) args["step"] = "put";
                    foreach (var k in new[] { "id", "name", "value", "mod", "to", "file" }) if (props[k]?["type"]?.GetValue<string>() == "string" && props[k]!["enum"] == null) args[k] = "x";
                    if (a.Name == "mo2 set") args["on"] = false;
                    var old = args.DeepClone().AsObject();
                    if (a.SubArg != null) old[a.SubArg] = a.SubValue;
                    args["action"] = a.Name;
                    var (now, no) = McpServer.Prepare(group, args);
                    var (was, _) = McpServer.Prepare(a.Tool.Name, old);
                    if (no != null || was == null) continue;
                    Assert.Equal(now!.Outside ?? "", was.Outside ?? "", a.Tool.Name + " " + a.SubValue + " " + string.Join(" ", words));
                    if (was.Outside != null) asked++;
                }
        Assert.True(asked >= 15, "writes that ask: " + asked);
        var fix = McpServer.Prepare("concord_clashes_fix", new JsonObject { ["args"] = new JsonArray("undo", "x-1"), ["apply"] = true });
        Assert.Contains("UNDO the patch x-1", fix.Call?.Outside ?? "", "clashes fix, by its old name");
    }

    private static string Problem(string group, string action) =>
        McpServer.Resolve(group, new JsonObject { ["action"] = action }).Problem ?? "";

    [Test]
    public static void An_action_of_another_tool_is_named_with_its_tool()
    {
        // moved in 0.2.1 (an app may have stored the old call), and the ones an app looks for in the wrong tool
        foreach (var (group, action, call) in new[]
                 {
                     ("concord_update", "catalog", "concord_steward action=catalog"), ("concord_logs", "installs", "concord_steward action=installs"),
                     ("concord_scan", "patches local", "concord_steward action=\"patches local\""), ("concord_scan", "patches", "concord_steward action=patches"),
                     ("concord_look", "crashes", "concord_logs action=crashes"), ("concord_update", "mo2 undo", "concord_release action=\"mo2 undo\""),
                     ("concord_look", "jobs", "concord_workspace action=jobs"),
                 })
        {
            var said = Problem(group, action);
            Assert.Contains("is not one of " + group + "'s: call " + call, said, action);
            Assert.True(said.Length < 200, "and no list of the wrong tool's actions: " + said);
        }
        Assert.Contains("here it is action=\"upstream check\" or \"deploy check\" or \"mo2 check\"", Problem("concord_release", "check"), "its own first");
        // words of the command line behind an action that takes arguments
        Assert.Contains("action=symptom (arguments: workspace, filter)", Problem("concord_look", "symptom npc-no-attack"), "the action is right, the rest is an argument");
        Assert.Contains("concord_look action=wontstart", Problem("concord_release", "wontstart off"), "with its tool");
        Assert.Contains("(which, clashes,", Problem("concord_look", "nonsense"), "a word nobody knows still gets the list");
    }

    [Test]
    public static void The_command_line_form_of_an_action_works()
    {
        foreach (var (group, args, cmd) in new[]
                 {
                     ("concord_update", new JsonObject { ["action"] = "updates plan" }, "updates plan"),
                     ("concord_release", new JsonObject { ["action"] = "release check", ["paths"] = new JsonArray("a.zip") }, "release check a.zip"),
                     ("concord_look", new JsonObject { ["action"] = "clashes read", ["mods"] = new JsonArray("Snowy Roads") }, "clashes read"),
                     ("concord_look", new JsonObject { ["action"] = "assets budget" }, "assets budget"),
                     ("concord_skyrimnet", new JsonObject { ["action"] = "skyrimnet budget" }, "skyrimnet budget"),
                     ("concord_logs", new JsonObject { ["action"] = "logs where" }, "logs where"),
                 })
        {
            var (call, problem) = McpServer.Prepare(group, args);
            Assert.Null(problem, cmd);
            Assert.True(string.Join(" ", call!.Cmd!).StartsWith(cmd, StringComparison.Ordinal), cmd + ": " + string.Join(" ", call.Cmd!));
        }
    }

    /// <summary>Every action the tool list, its help and the shipped skills name can be called as written.</summary>
    [Test]
    public static void Every_action_a_text_names_can_be_called()
    {
        var texts = new Dictionary<string, string>();
        foreach (var (name, (group, _, listed)) in McpServer.Grouped)
        {
            texts[name] = listed.Description;
            foreach (var c in group.Commands) texts[name + " help " + c] = McpServer.Help(name, c);
        }
        var root = RepoRoot();
        foreach (var f in Directory.GetFiles(Path.Combine(root, "plugin"), "SKILL.md", SearchOption.AllDirectories)) texts[f[root.Length..]] = File.ReadAllText(f);
        Assert.True(texts.Count > 80, "texts read: " + texts.Count);
        var bad = new List<string>();
        foreach (var (where, text) in texts)
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "(concord_[a-z]+) action=(?:\"([^\"<]+)\"|([a-z][a-z_-]*))"))
            {
                var action = (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Split('|', '\\')[0]; // "add|remove" in a table
                if (!McpServer.Grouped.ContainsKey(m.Groups[1].Value) || action == "help" || McpServer.OwnActions(m.Groups[1].Value).Contains(action)) continue;
                if (Problem(m.Groups[1].Value, action).Contains("is not one of")) bad.Add($"{where}: {m.Value}");
            }
        Assert.Equal("", string.Join("; ", bad.Distinct()), "can be called as written");
        // help of a command in a group: its actions as this tool takes them
        Assert.Contains("action=\"perf next game\"", McpServer.Help("concord_ship", "perf"), "the group's own form");
        Assert.False(McpServer.Help("concord_ship", "perf").Contains("action=\"next game\""), "not the command's");
        Assert.Contains("action=\"mo2 begin\"", McpServer.Help("concord_release", "mo2"), "without quotes in the text too");
        Assert.Contains("needs: action=\"settings set\"|\"settings change\"", McpServer.Help("concord_decisions", "settings"), "what it needs too");
        Assert.Contains("action=\"settings set\" / \"settings change\"", McpServer.Help("concord_decisions", "settings"), "every one of several");
        Assert.False(McpServer.Help("concord_map", "map").Contains("\"map "), "the command a group is named after stands without its name");
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "plugin", "skills"))) return d.FullName;
        throw new InvalidOperationException("no repository above the test folder");
    }

    [Test]
    public static void The_tool_list_names_what_there_is()
    {
        string D(string g) => McpServer.Grouped[g].Listed.Description;
        Assert.Contains("action=release: privacy", D("concord_release"), "the action's name, not nothing");
        Assert.Contains("undo", D("concord_release"), "the way back");
        foreach (var (name, (_, _, listed)) in McpServer.Grouped) Assert.False(listed.Description.Contains("action=:"), name);
        Assert.Contains("patches: local: yours", D("concord_steward"), "the word that is an action");
        Assert.Contains("catalog: saved Nexus pages: status, search, page, history", D("concord_steward"), "words the command takes");
        // the symptoms are data (rules\symptoms.json): the list must not name one as if it were all
        Assert.Contains("symptom: causes of what the player sees", D("concord_look"), "any symptom");
        Assert.False(McpServer.Help("concord_look", "symptom").Contains("One symptom so far"), "no count that the rules file changes");
    }

    [Test]
    public static void An_answer_for_the_command_line_says_the_way_from_here()
    {
        const string takeOut = "Snowy Roads: ...\n  nothing was changed. The switch: concord mo2 set --mod \"Snowy Roads\" --off --with-plugins  (a preview; --apply does it)\n";
        var s = McpServer.Shape(takeOut, "concord_takeout", null, null);
        Assert.Contains("concord_release action=\"mo2 set\"", s, "the tool that has it");
        Assert.Contains("on=false", s, "off");
        Assert.True(s.IndexOf("plugins that need it", StringComparison.Ordinal) is > 0 and var p && p < s.IndexOf("then the mod", StringComparison.Ordinal), "what needs it goes first: " + s);
        Assert.Contains("needs the player's yes", s, "the player's yes");
        Assert.Contains("concord_release action=\"mo2 set\"", McpServer.Shape("Turn off A.esp: concord wontstart off --needs B.esp\n", "concord_wontstart", null, null), "wontstart's fix");
        Assert.Contains("concord_logs action=crashes", McpServer.Shape("What to do: Open the Crashes page.\n", "concord_wontstart", null, null), "a page of the window");
        Assert.Contains("concord_look action=wontstart", McpServer.Shape("Next: Open Plugin check for which ones.\n", "concord_health", null, null), "another page of the window");
        var words = File.ReadAllText(Path.Combine(DocsTextTests.Repo(), "src", "Concord.Core", "Verify", "HealthCheck.cs"));
        foreach (var said in new[] { "Open Plugin check, then Lost script settings.", "Open Plugin check, then IDs in light plugins.", "Open Plugin check for which ones." })
            Assert.Contains(said, words, "the health line still says it in these words");
        var lost = McpServer.Shape("Next: Open Plugin check, then Lost script settings.\n", "concord_health", null, null);
        Assert.True(lost.Contains("concord_scan action=lost") && !lost.Contains("wontstart"), "lost script settings are not a start problem: " + lost);
        var light = McpServer.Shape("Next: Open Plugin check, then IDs in light plugins.\n", "concord_health", null, null);
        Assert.True(light.Contains("concord_scan action=lightid") && !light.Contains("wontstart"), "nor are IDs in light plugins: " + light);
        foreach (var (preview, here) in new[] { ("  2 to write again, 0 to take out. Do it: concord patches refresh --apply  (MO2 and the game closed)\n", "concord_steward action=patches args=[refresh] apply=true"), ("  do it: concord patches undo 20261225-1 --apply\n", "concord_steward action=patches args=[undo, ID] apply=true") })
            foreach (var say in new[] { here, "the player's yes", "My Concord patches" }) Assert.Contains(say, McpServer.Shape(preview, "concord_patches", null, null), "the way for an AI app");
        Assert.Contains("apply=true; it needs the player's yes", McpServer.Shape("  run it: the same command with --apply (MO2 and the game closed).\n", "concord_mo2", null, null), "a preview's next step");
        Assert.Contains("concord_workspace action=init instance=", McpServer.Shape("error: no workspace: run 'concord init --instance DIR' first\n", "concord_status", null, null), "the first step");
        Assert.Contains("concord_release action=\"mo2 set\"", McpServer.Shape("  concord mo2 set --plugin \"A.esp\" --off\n", "concord_fixit", null, null), "Fix it's step");
        Assert.Contains("concord_scan action=hccheck", McpServer.Shape("Skyrim does not start: concord wontstart. A crash: concord crashes.", "concord_symptom", null, null), "the other ways");
        Assert.Contains("saves is concord_logs action=saves", McpServer.Shape("Next: concord saves\n", "concord_health", null, null), "the next command");
        Assert.Equal("nothing else\n", McpServer.Shape("nothing else\n", "concord_status", null, null), "no line where none is needed");
        // it stays in a short answer that is cut
        var lines = string.Join("\n", Enumerable.Range(1, 300).Select(i => "a long line of the answer " + i));
        var dir = Directory.CreateTempSubdirectory("concord-answers-").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "state"));
        try
        {
            s = McpServer.Shape(takeOut + lines, "concord_takeout", dir, null);
            Assert.Contains("characters cut", s, "cut");
            Assert.Contains("concord_release action=\"mo2 set\"", s, "after the cut");
            Assert.True(s.Length < McpServer.SummaryText + 800, $"still short ({s.Length:N0})");
        }
        finally { Directory.Delete(dir, true); }
        // its help says the same order
        Assert.Contains("first each plugin it names, then the mod", McpServer.Help("concord_look", "takeout"), "the order that never leaves a list that cannot start");
    }

    /// <summary>The start of the short answer: what a default call shows before the cut.</summary>
    private static string Short(string tool, string text)
    {
        var dir = Directory.CreateTempSubdirectory("concord-answers-").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "state"));
        try
        {
            var s = McpServer.Shape(text, tool, dir, null);
            Assert.True(text.Length <= McpServer.SummaryText || s.Contains("characters cut"), "cut and said so");
            Assert.True(s.Length < McpServer.SummaryText + 500, $"short ({s.Length:N0})");
            return s.Split("\n\n[...")[0];
        }
        finally { Directory.Delete(dir, true); }
    }

    private static Binding Key(int code, string name, string mod, string label) => new(code, name, mod, $"mcmhelper:{mod}|{label}", label, $"MCM {mod} > Main", "SKSE", null, false, "Press this key at any time.", null);

    [Test]
    public static void Hotkeys_name_the_clash_first()
    {
        var one = new List<Binding> { Key(34, "G", "Dodge Roll", "Dodge key"), Key(34, "G", "Quick Loot Lite", "Loot key"), Key(35, "H", "Quick Loot Lite", "Hide") };
        var s = Short("concord_hotkeys", Hotkeys.Render(one));
        Assert.Contains("1 key has more than one mod. G (34): Dodge Roll \"Dodge key\", Quick Loot Lite \"Loot key\". They clash only when they work at the same time.", s, "the clash");
        Assert.True(s.IndexOf("Dodge Roll", StringComparison.Ordinal) < 300, "at the top");
        Assert.True(Hotkeys.Render(one).StartsWith("# Hotkey table - 3 bindings, 2 keys", StringComparison.Ordinal), "the title stays the first line (EarlyReport)");
        var many = Enumerable.Range(16, 12).SelectMany(c => new[] { Key(c, "K" + c, "Dodge Roll", "Dodge"), Key(c, "K" + c, "Quick Loot Lite", "Loot") }).ToList();
        Assert.Contains("12 keys have more than one mod. K16 (16): Dodge Roll \"Dodge\", Quick Loot Lite \"Loot\"; K17 (17)", Short("concord_hotkeys", Hotkeys.Render(many)), "many");
        Assert.Contains("; and 7 more. They clash", Hotkeys.Render(many), "the rest is counted");
        Assert.Contains("No key has more than one mod.", Hotkeys.Render([one[0]]), "none");
        // the scripts prove that they never work at the same time
        var apart = new List<Binding> { one[0] with { CodeContext = "scene" }, one[1] with { CodeContext = "menu" } };
        Assert.Contains("No clash: 1 key has more than one mod, but they never work at the same time.", Hotkeys.Render(apart), "settled");
    }

    [Test]
    public static void A_symptom_names_every_cause_first()
    {
        static SymptomFinding F(string title, params string[] mods) => new("r", title, new string('s', 200), new string('d', 150), "https://example.invalid/" + new string('x', 60), [.. mods.Select(m => new SymptomProof(m, "meta.ini", "version 1.0"))], mods.Length);
        var r = new SymptomReport(new Symptom("npc-no-attack", "", "NPCs don't attack", "NPCs draw their weapons and move back and forth, but they do not strike.", [], [], [("A command typed in the console.", new string('c', 300))]), "Test", DateTime.Now,
            [], [F("Number of enemies that may attack at once", "Wait Your Turn Redux"), F("An old version of Wait Your Turn Redux", "Wait Your Turn Redux"), F("Two or more mods that decide who may attack", "Wait Your Turn", "Wait Your Turn Redux")], [("f", new string('f', 300))], []);
        var s = Short("concord_symptom", Symptoms.Render(r));
        Assert.Contains("In short: nothing found. Possible, not proven: 1. Number of enemies that may attack at once (Wait Your Turn Redux); 2. An old version of Wait Your Turn Redux; 3. Two or more mods that decide who may attack (Wait Your Turn, Wait Your Turn Redux).", s, "all three");
        s = Symptoms.Render(r with { Found = [F("A command that switches combat off")], Possible = [] });
        Assert.Contains("In short: found: 1. A command that switches combat off.", s, "found");
        Assert.Contains("In short: nothing found, and nothing possible.", Symptoms.Render(r with { Possible = [] }), "neither");
        Assert.Contains("In short: nothing found, and nothing possible. 1 thing could not be checked.", Symptoms.Render(r with { Possible = [], Unchecked = [("u", "a file")] }), "not checked is said");
    }

    /// <summary>The list of symptoms is longer than a short answer: every name stands before the cut.</summary>
    [Test]
    public static void The_symptom_list_names_every_one()
    {
        using var sb = new Sandbox();
        var (code, text) = sb.Run("symptom", "list");
        Assert.Equal(0, code, text);
        var s = Short("concord_symptom", text);
        foreach (var x in Symptoms.Load()) Assert.Contains(" " + x.Id, s, "named: " + x.Id);
    }

    [Test]
    public static void An_unknown_symptom_shows_the_other_ways()
    {
        using var sb = new Sandbox();
        var (code, text) = sb.Run("symptom", "zzqx");
        Assert.True(code != 0, "an error");
        foreach (var way in new[] { "npc-no-attack", "concord wontstart", "concord crashes", "concord hccheck" }) Assert.Contains(way, text, "names " + way);
        Assert.False(text.Contains("usage:"), "and no usage line: " + text);
    }

    [Test]
    public static void A_place_names_the_mods_first()
    {
        var rows = Enumerable.Range(1, 14).Select(i => new PlaceRow { Plugin = $"Filler{i}.esp", Mod = $"Filler Mod {i}", Result = PlaceRow.Used, Say = "In the game: 1 added." }).ToList();
        var a = new PlaceAnswer
        {
            Say = "15 plugins change this place.", Place = new PlaceInfo("Riverwood", "RiverwoodCenter", "001000:Skyrim.esm", "Skyrim", "00003C:Skyrim.esm", 5, -3, null),
            Kinds = [new() { Kind = "land", Title = "Land", Rows = [new() { Plugin = "Fixes.esp", Mod = "Landscape Fixes", Result = PlaceRow.Lost }, new() { Plugin = "Riverwood.esp", Mod = "Riverwood Rebuilt", Result = PlaceRow.Used }] },
                new() { Kind = "objects", Title = "Objects", Rows = [.. rows, new() { Plugin = "Riverwood.esp", Mod = "Riverwood Rebuilt", Result = PlaceRow.Used }, new() { Plugin = "Copy.esp", Mod = "Only A Copy", Result = PlaceRow.Same }] }],
        };
        var was = Console.Out;
        var w = new StringWriter();
        try { Console.SetOut(w); Concord.Cli.Program.PrintPlace(a, null); }
        finally { Console.SetOut(was); }
        var s = Short("concord_place", w.ToString());
        Assert.Contains("By: Riverwood Rebuilt (land, objects); Landscape Fixes (land, lost); Filler Mod 14 (objects); ", s, "who and what, the last loaded first");
        Assert.Contains("and 6 more.", s, "the rest is counted");
        Assert.False(s.Contains("Only A Copy"), "a copy changes nothing");
    }

    [Test]
    public static void The_change_since_the_last_answer_never_pushes_the_answer_out()
    {
        var since = "Since this tool's last answer here (2026-12-25 00:04, 4 min ago): 3 line(s) new, 3 gone.\n  + " + new string('a', 200) + "\n  - " + new string('b', 200);
        var answer = "The game will not start: A.esp needs B.esm.\n" + new string('x', 4_000);
        Assert.Equal(since.Split('\n')[0] + "\n\n" + answer, McpServer.WithSince("concord_wontstart", since, answer), "one line, when the answer is cut");
        Assert.Equal(since + "\n\nshort", McpServer.WithSince("concord_wontstart", since, "short"), "all of it, when there is room");
        Assert.Equal(since + "\n\n" + answer, McpServer.WithSince("concord_which", since, answer), "other tools as before");
        Assert.True(Short("concord_wontstart", answer).Length > 1_100, "the start gets the room, not the end");
    }
}
