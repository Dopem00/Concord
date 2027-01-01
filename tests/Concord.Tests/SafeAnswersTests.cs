using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Answers that sounded safe and were not (a1/mcpuse, 25 Dec): Fix it says "nothing to do" on a list that cannot
/// start, and the question before a mod is turned off keeps quiet about that. Made-up lists only.</summary>
public static class SafeAnswersTests
{
    /// <summary>Snowy Patch needs SnowyRoads.esp, which nobody has; Extra Lines needs Lydia Expanded; Wide Doors has two plugins.</summary>
    private static Sandbox List()
    {
        var sb = new Sandbox();
        Plugin(sb, "Snowy Patch", "SnowyRoadsPatch.esp", "SnowyRoads.esp");
        Plugin(sb, "Lydia Expanded", "LydiaExpanded.esp");
        Plugin(sb, "Extra Lines", "LydiaExtraLines.esp", "LydiaExpanded.esp");
        Plugin(sb, "Wide Doors", "Doors.esp");
        Plugin(sb, "Wide Doors", "WideDoors.esp", "Doors.esp");
        Lists(sb, "+Snowy Patch\n+Extra Lines\n+Lydia Expanded\n+Wide Doors\n+Config Mod\n", "*LydiaExpanded.esp\n*LydiaExtraLines.esp\n*Doors.esp\n*WideDoors.esp\n*SnowyRoadsPatch.esp\n");
        Assert.Equal(0, sb.Run("deps").Code, "deps");
        return sb;
    }

    private static void Plugin(Sandbox sb, string mod, string name, params string[] masters)
    {
        var b = new EspBuilder();
        foreach (var m in masters) b.Master(m);
        var dir = Path.Combine(sb.Root, "mods", mod);
        Directory.CreateDirectory(dir);
        b.Save(dir, name);
    }

    private static void Lists(Sandbox sb, string mods, string plugins)
    {
        sb.Write("profiles/Test/modlist.txt", mods);
        sb.Write("profiles/Test/plugins.txt", plugins);
    }

    /// <summary>The lists as they are now, saved after the last check.</summary>
    private static void SavedAgain(Sandbox sb)
    {
        foreach (var f in new[] { "modlist.txt", "plugins.txt" })
            File.SetLastWriteTime(Path.Combine(sb.Root, "profiles", "Test", f), DateTime.Now.AddMinutes(5));
    }

    private static string First(string text) => text.Split('\n')[0].Trim();

    private static List<(string Kind, string Do)> Steps(Sandbox sb) =>
        [.. JsonNode.Parse(File.ReadAllText(sb.State("fixit.json")))!["items"]!.AsArray().Select(i => ((string)i!["kind"]!, (string)i["do"]!))];

    /// <summary>The other checks have run and found nothing.</summary>
    private static void AllElseRan(Sandbox sb, params MissingMasterStep[] links)
    {
        Json.Write(sb.State("skse-dlls.json"), new SkseDllReport("2026-12-24T20:00:00", "1.6.1170.0", "2.2.6", null, null, [], []));
        Json.Write(sb.State("crashes.json"), new CrashReport());
        Json.Write(sb.State("linkfix.json"), new LinkFixPlan { Taken = "2026-12-24T20:00:00", MissingMasters = [.. links] });
    }

    [Test]
    public static void Fixit_names_what_stops_the_start_without_houseCARL()
    {
        using var sb = List();
        var fix = new KnownFixRef("door", "Door Path Null Cell Fix", "https://example.invalid/door", false, "KNOWN FIX: a door", "rules");
        Json.Write(sb.State("crashes.json"), new CrashReport { Groups = [new CrashGroup { Number = 1, Location = "SkyrimSE.exe+1", Files = ["a.log"], Counts = true, KnownFixes = [fix] }] });
        var (code, text) = sb.Run("fixit");
        Assert.Equal(0, code, text);
        Assert.Contains("The game will not start: SnowyRoadsPatch.esp needs SnowyRoads.esp.", First(text), "the first line: " + text);
        Assert.Equal("masters known-fix", string.Join(" ", Steps(sb).Select(s => s.Kind)), "nothing else matters while the game does not start");
        Assert.Contains("Install SnowyRoads.esp (needed by SnowyRoadsPatch.esp), or turn SnowyRoadsPatch.esp off.", text, "the step");
        Assert.Contains("The game will not start: SnowyRoadsPatch.esp needs SnowyRoads.esp.", File.ReadAllText(sb.State("fixit.md")), "the report");
        // the plan behind the Home card and the page's list
        Assert.Equal(0, sb.Run("health", "plan").Code, "health plan");
        Assert.Equal("fixit-masters", (string?)JsonNode.Parse(File.ReadAllText(sb.State("health-plan.json")))!["actions"]![0]!["id"], "first there too");
    }

    [Test]
    public static void Fixit_names_a_plugin_once_when_both_checks_do()
    {
        using var sb = List();
        AllElseRan(sb, new MissingMasterStep("snowyroadspatch.esp", "Snowy Patch", ["SnowyRoads.esp", "Snow.esm"], "x"), new MissingMasterStep("Late.esp", null, ["Later.esm"], "x"));
        var (_, text) = sb.Run("fixit");
        var steps = Steps(sb);
        Assert.Equal(2, steps.Count, "two plugins, two steps: " + text);
        Assert.Contains("Install SnowyRoads.esp, Snow.esm (needed by SnowyRoadsPatch.esp)", steps[0].Do, "with the masters of both");
        Assert.Contains("needed by Late.esp", steps[1].Do, "what only houseCARL knows stays");
    }

    [Test]
    public static void Fixit_says_nothing_to_do_only_when_every_check_ran()
    {
        using var sb = new Sandbox();
        var (_, text) = sb.Run("fixit");
        Assert.Contains("Fix it: nothing found, but 2 checks have not run yet", First(text), "crashes and links");
        Assert.Contains("2 checks have not run yet, 1 check gave no answer", First(text), "the SKSE plugin check ran, and this list has no game version");
        AllElseRan(sb);
        File.Delete(sb.State("health.json"));
        Assert.Contains("nothing found, but 1 check has not run yet", First(sb.Run("fixit").Text), "nobody looked for missing masters");
        File.WriteAllText(sb.State("health.json"), "{ damaged");
        Assert.Contains("nothing found, but 1 check has not run yet", First(sb.Run("fixit").Text), "nor when their note cannot be read");
        Assert.Equal(0, sb.Run("deps").Code, "deps");
        Assert.Contains("Fix it: nothing to do", First(sb.Run("fixit").Text), "all have run");
        sb.Write("profiles/Test/saves/Save 1.ess", "x");
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSaves=true\n");
        Assert.Contains("nothing found, but 1 check has not run yet", First(sb.Run("fixit").Text), "a save nobody looked at");
    }

    [Test]
    public static void Fixit_says_when_the_list_changed_after_the_check()
    {
        using var sb = List();
        AllElseRan(sb);
        SavedAgain(sb);
        Assert.False(sb.Run("fixit").Text.Contains("changed since"), "MO2 saved the same lists again: nothing changed");
        Lists(sb, "+Snowy Patch\n+Extra Lines\n+Lydia Expanded\n+Wide Doors\n+Config Mod\n", "*LydiaExpanded.esp\n*LydiaExtraLines.esp\n*Doors.esp\n*WideDoors.esp\nSnowyRoadsPatch.esp\n");
        SavedAgain(sb);
        var (_, text) = sb.Run("fixit");
        Assert.Contains("1 check is older than your list", First(text), "said at once: " + text);
        Assert.Contains("Your list has changed since the check for missing masters", text, "which one");
        Assert.Equal(0, sb.Run("health", "plan").Code, "health plan");
        Assert.True((bool)JsonNode.Parse(File.ReadAllText(sb.State("health-plan.json")))!["actions"]![0]!["stale"]!, "the plan's step is marked too");
        Assert.Equal(0, sb.Run("deps").Code, "deps");
        SavedAgain(sb);
        Assert.Contains("Fix it: nothing to do", First(sb.Run("fixit").Text), "unticked and checked again");
        Lists(sb, "+Snowy Patch\n+Extra Lines\n-Lydia Expanded\n+Wide Doors\n+Config Mod\n", "*LydiaExpanded.esp\n*LydiaExtraLines.esp\n*Doors.esp\n*WideDoors.esp\nSnowyRoadsPatch.esp\n");
        SavedAgain(sb);
        Assert.Contains("nothing found, but 1 check is older than your list", First(sb.Run("fixit").Text), "a mod went off: its plugin is ticked as before");
    }

    /// <summary>Who needs the plugin, and who needs that one (review 3): the page counted them all, the change only the first row.</summary>
    [Test]
    public static void Every_plugin_that_stops_the_start_is_counted_the_same_everywhere()
    {
        using var sb = new Sandbox();
        Plugin(sb, "Lamps", "Lamps.esp");
        Plugin(sb, "Lamps Patch", "Patch.esp", "Lamps.esp", "Deep.esp");   // these two need each other: a circle must end too
        Plugin(sb, "Deep", "Deep.esp", "Patch.esp");
        Lists(sb, "+Deep\n+Lamps Patch\n+Lamps\n", "*Lamps.esp\n*Patch.esp\n*Deep.esp\n");
        var (_, page) = sb.Run("takeout", "Lamps", "--no-save");
        Assert.Contains("Patch.esp and Deep.esp need Lamps.esp", page, "the page");
        const string both = "\"Patch.esp\", \"Deep.esp\"";
        foreach (var with in new[] { false, true })
        {
            string[] cmd = ["mo2", "set", "--mod", "Lamps", "--off", .. with ? ["--with-plugins"] : Array.Empty<string>()];
            var (_, text) = sb.Run(cmd);
            Assert.Contains(both, text, $"the preview (with its plugins: {with})");
            var plan = JsonNode.Parse(sb.Run([.. cmd, "--json"]).Text)!["plan"]!;
            Assert.Equal($"The game will not start then: {both} need \"Lamps.esp\".", (string?)plan["wont_start"], $"the question (with its plugins: {with})");
        }
        var one = JsonNode.Parse(sb.Run("mo2", "set", "--plugin", "Lamps.esp", "--off", "--json").Text)!["plan"]!;
        Assert.Equal($"The game will not start then: {both} need \"Lamps.esp\".", (string?)one["wont_start"], "one plugin");

        // another mod has the same plugin: the game uses that one, so nothing stops
        Plugin(sb, "Lamps Again", "Lamps.esp");
        Lists(sb, "+Lamps Again\n+Deep\n+Lamps Patch\n+Lamps\n", "*Lamps.esp\n*Patch.esp\n*Deep.esp\n");
        foreach (var with in new[] { false, true })
        {
            string[] cmd = ["mo2", "set", "--mod", "Lamps", "--off", .. with ? ["--with-plugins"] : Array.Empty<string>()];
            var plan = JsonNode.Parse(sb.Run([.. cmd, "--json"]).Text)!["plan"]!;
            Assert.True(plan["wont_start"] == null, "no false alarm: " + plan["wont_start"]);
            Assert.Contains("the mod \"Lamps Again\" has a plugin of that name too", plan["lines"]!.ToJsonString().Replace("\\u0022", "\""), "and why");
        }
    }

    [Test]
    public static void Mo2_set_says_that_the_game_will_not_start_and_how_long_undo_works()
    {
        using var sb = List();
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            var (_, text) = sb.Run("mo2", "set", "--mod", "Lydia Expanded", "--off");
            var notes = text.Split('\n').Where(l => l.Contains("Note: ")).ToList();
            Assert.True(notes[0].Contains("the game will not start") && notes[0].Contains("LydiaExtraLines.esp"), "the first note: " + text);
            Assert.Contains("Undo works only until you open MO2 again", text, "the limit");
            Assert.False(text.Contains("in one step"), "no more than it can: " + text);
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    [Test]
    public static void Mcp_looks_first_and_then_asks()
    {
        using var sb = List();
        var lockFile = Path.Combine(sb.Root, "MO2_WRITE.lock");
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            (string? Refused, string? What) Look(JsonObject args)
            {
                var (call, problem) = Concord.Cli.McpServer.Prepare("concord_release", args);
                Assert.Null(problem, "prepared");
                return Concord.Cli.McpServer.LookFirst(call!.Outside!, call.Cmd!, c => Task.FromResult(sb.Run([.. c, "--lock", lockFile]))).GetAwaiter().GetResult();
            }
            JsonObject Off(string kind, string name) => new() { ["action"] = "mo2 set", [kind] = name, ["on"] = false, ["apply"] = true };
            foreach (var (kind, name) in new[] { ("mod", "Lydia Expanded"), ("plugin", "LydiaExpanded.esp") })
            {
                var what = Look(Off(kind, name)).What!;
                Assert.Contains($"turn the {kind} '{name}' off. The game will not start then: \"LydiaExtraLines.esp\" needs \"LydiaExpanded.esp\" (", what, "which plugin");
                Assert.Contains("undo works only until you open MO2 again", what, "the limit");
                Assert.False(what.Contains("in one step"), what);
            }
            Assert.False(Look(Off("mod", "Extra Lines")).What!.Contains("not start"), "nobody needs this one");
            var patch = Look(new() { ["action"] = "mo2 set", ["mod"] = "Nobody", ["on"] = false, ["apply"] = true });
            Assert.True(patch.What == null && patch.Refused!.Contains("no mod \"Nobody\""), "a change that cannot be made asks nothing: " + patch.Refused);
            // an undo that is not possible any more: said before the question
            var (code, text) = sb.Run("mo2", "set", "--mod", "Extra Lines", "--off", "--apply", "--lock", lockFile);
            Assert.Equal(0, code, text);
            var id = System.Text.RegularExpressions.Regex.Match(text, @"mo2 undo (\S+) --apply").Groups[1].Value;
            JsonObject Undo() => new() { ["action"] = "mo2 undo", ["id"] = id, ["apply"] = true };
            Assert.Contains("UNDO the MO2 change " + id, Look(Undo()).What ?? "", "possible: the question");
            sb.Write("profiles/Test/plugins.txt", "*LydiaExpanded.esp\nLydiaExtraLines.esp\n*Doors.esp\n*WideDoors.esp\n*SnowyRoadsPatch.esp\n");
            var late = Look(Undo());
            Assert.True(late.What == null && late.Refused!.Contains("not possible"), "MO2 was opened: refused without a question: " + late.Refused);
            Concord.Cli.Program.RunningNow = () => ["ModOrganizer"];
            var busy = Look(Off("mod", "Lydia Expanded"));
            Assert.True(busy.What == null && busy.Refused!.Contains("Close MO2"), "MO2 is open: refused without a question: " + busy.Refused);
            var other = Concord.Cli.McpServer.LookFirst("x", ["deliver", "install"], _ => throw new AssertException("no look at anything else")).GetAwaiter().GetResult();
            Assert.Equal("x", other.What, "the other questions as they were");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }
}
