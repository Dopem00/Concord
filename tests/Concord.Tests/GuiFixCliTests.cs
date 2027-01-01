using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Mo2;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The slim Concord Desktop test findings of 21 Dec 2026 that sit in the command line and its core (lane
/// guifixcli1221): each test fails on the build the testers had (gui-slim d3ebc02).</summary>
public static class GuiFixCliTests
{
    private static JsonObject Obj(string text) => JsonNode.Parse(text)!.AsObject();

    /// <summary>no-AI S1 1 + 2: an offline first check leaves state\nexus.json with an empty date; setup cut it
    /// (ArgumentOutOfRangeException, "a bug in Concord"), and every line naming the date said "()" or ": ".</summary>
    [Test]
    public static void Setup_after_an_offline_check_says_never_asked_and_does_not_crash()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.State("nexus.json"), """{"taken":"","linked":0,"mods":[],"problems":[],"offline":true,"not_asked":2397}""");
        var (code, text) = s.Run("setup");
        Assert.True(code is 0 or 2, "setup runs to its checklist (2 = something missing): " + text);
        Assert.False(text.Contains("bug in Concord"), "no crash: " + text);
        Assert.False(text.Contains("ArgumentOutOfRange"), "no crash: " + text);
        Assert.Contains("Nexus never asked yet", File.ReadAllText(s.State("setup.md")), "the Nexus row names no empty date");
        var r = new Concord.Core.Deps.NexusReport { Taken = "", Offline = true, NotAsked = 3 };
        Assert.Equal("Nexus never asked yet", Concord.Core.Deps.NexusFacts.Day(r), "the day of no answers");
        Assert.Contains("Nexus (never asked yet)", Concord.Core.Deps.NexusFacts.Summary(r), "the summary");
        Assert.Contains("# Nexus facts (Nexus never asked yet)", Concord.Core.Deps.NexusFacts.Render(r), "the report title");
        Assert.Equal("2026-12-21", Concord.Core.Deps.NexusFacts.Day(new Concord.Core.Deps.NexusReport { Taken = "2026-12-21T03:00:00" }), "a real date");
    }

    /// <summary>no-AI S1 3 / AI 3: the known fixes were named for crashes although the fix was installed and enabled
    /// (under its own folder name, renamed, or inside an all-in-one bundle). Found by the fix's DLL, whatever the mod
    /// folder is called; a disabled mod does not count; a crash after the install is said too.</summary>
    [Test]
    public static void An_installed_known_fix_is_said_as_installed_by_its_dll()
    {
        using var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/My Papyrus Long String Fix/SKSE/Plugins/PapyrusLongStringFix.dll"] = "x",
            ["mods/Dopem's Fixes - All in One/SKSE/Plugins/DopemFixes.dll"] = "x",
        });
        s.Write("mods/Chicken Soup/SKSE/Plugins/ChickenSoup.dll", "x"); // on disk, not enabled
        var data = VirtualData.Build(Workspace.Open(s.Ws).OpenProfile(new Instance(s.Root)));
        var fixes = KnownFixes.Load();
        KnownFix F(string id) => fixes.Single(f => f.Id == id);

        var lsf = KnownFixRef.Of(F("papyrus-long-string"), data, DateTime.Now.AddYears(-1));
        Assert.Equal("My Papyrus Long String Fix", lsf.InstalledIn, "a renamed folder is found by its DLL");
        Assert.False(lsf.CrashedSince, "the crash is older than the fix");
        Assert.Contains("INSTALLED FIX: Papyrus Long String Fix", lsf.Say, "said as installed");
        Assert.False(lsf.Say.Contains("KNOWN FIX"), "not as one to install");

        var door = KnownFixRef.Of(F("door-path-null-cell"), data, DateTime.Now.AddDays(1));
        Assert.Equal("Dopem's Fixes - All in One", door.InstalledIn, "the all-in-one bundle has it");
        Assert.True(door.CrashedSince, "a crash after the install is said");
        Assert.Contains("AFTER", door.Say, "and worded");

        var cs = KnownFixRef.Of(F("cs-missing-master"), data, DateTime.Now);
        Assert.Null(cs.InstalledIn, "a disabled mod is not installed");
        Assert.Contains("KNOWN FIX: Chicken Soup", cs.Say, "still offered");

        var json = Obj(System.Text.Json.JsonSerializer.Serialize(lsf, Concord.Core.Util.Json.Options));
        Assert.Equal("My Papyrus Long String Fix", json["installed_in"]?.GetValue<string>(), "the window reads installed_in");
        Assert.Equal("SKSE/Plugins/PapyrusLongStringFix.dll", json["installed_file"]?.GetValue<string>(), "and the file");
    }

    /// <summary>no-AI S1 4 + 5: the headline counted settled and advisory findings (192,659 against 43,535 open), 399
    /// plugins with nothing open counted as plugins with problems, and four face kinds were all "dark faces".</summary>
    [Test]
    public static void Hccheck_json_carries_open_counts_and_plain_words_per_kind()
    {
        string Row(string family, string cls, string plugin, string formid, string? script = null, string? property = null, string? target = null) =>
            System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string?>
            {
                ["family"] = family, ["class"] = cls, ["plugin"] = plugin, ["formid"] = formid, ["record_type"] = "NPC_",
                ["target"] = target, ["property"] = property, ["script"] = script,
            });
        var r = HcCheck.Read(
        [
            """{"housecarl_artifact":1,"tool":"housecarl_check","row_count":6,"total":6,"epoch":"e2-test"}""",
            Row("facegen", "split_bake", "A.esp", "000801:A.esp"),
            Row("facegen", "bake_absent", "A.esp", "000802:A.esp"),
            Row("facegen", "stale_bake", "A.esp", "000803:A.esp"),
            Row("facegen", "mesh_absent", "A.esp", "000804:A.esp"),
            Row("facegen", "family_split", "B.esp", "000805:B.esp"),
            Row("scripts", "bound_null", "B.esp", "000806:B.esp", "S", "P"),
        ], new Dictionary<string, string> { ["A.esp"] = "A", ["B.esp"] = "B" }, null, null, true);
        Assert.Equal(6, r.Total, "houseCARL's total stays");
        Assert.Equal(4, r.OpenTotal, "only the open ones");
        Assert.Equal(1, r.OpenPlugins, "B.esp has nothing open");
        Assert.Equal(4, r.Words.Count, "one entry per open kind");
        Assert.Equal(4, r.Words.Values.Select(w => w[0]).Distinct().Count(), "four kinds, four names");
        Assert.False(r.Words.Values.Any(w => w[0].Contains("dark face")), "none is just a dark face");
        var o = Obj(System.Text.Json.JsonSerializer.Serialize(r, Concord.Core.Util.Json.Options));
        Assert.Equal(4, o["open_total"]!.GetValue<int>(), "open_total in hccheck.json");
        Assert.Equal(1, o["open_plugins"]!.GetValue<int>(), "open_plugins in hccheck.json");
        Assert.Equal("NPC with no baked face", o["words"]!["facegen:bake_absent"]![0]!.GetValue<string>(), "words in hccheck.json");
    }

    /// <summary>no-AI S2 6 / AI 13: 411 "broken references" all named 000028:Skyrim.esm, a texture set the game's exe
    /// makes (checked through houseCARL on the real list: Skyrim.esm defines no 000028; PG_1.esp's alternate textures
    /// name it). Settled with the reason; a real missing Skyrim.esm form stays open.</summary>
    [Test]
    public static void A_link_to_an_engine_made_form_is_not_a_broken_reference()
    {
        string Row(string target) => System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["family"] = "errors", ["class"] = "dangling", ["plugin"] = "PG_1.esp", ["formid"] = "0EA98C:Lux Via.esp", ["record_type"] = "Activator", ["target"] = target,
        });
        var r = HcCheck.Read([Row("000028:Skyrim.esm"), Row("0A1B2C:Skyrim.esm"), Row("000028:Other.esp")],
            new Dictionary<string, string> { ["PG_1.esp"] = "PG" }, null, null, true);
        var row = r.Rows.Single();
        Assert.Equal(1, row.Settled, "000028:Skyrim.esm settled");
        Assert.Equal(2, row.Open["dangling"], "a missing 0A1B2C and another plugin's 000028 stay open");
        Assert.True(HcCheck.EngineForm("0007FF:Skyrim.esm"), "the whole engine range");
        Assert.False(HcCheck.EngineForm("000800:Skyrim.esm"), "not above it");
        // the same id in a plugin whose first master is another one, or that has none (23 Dec 2026: 000014, the player)
        var masters = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["PG_1.esp"] = ["Other.esp", "Skyrim.esm"], ["Bars.esp"] = [] };
        row = HcCheck.Read([Row("000028:Other.esp"), Row("000028:Third.esp"), Row("0A1B2C:Other.esp")],
            new Dictionary<string, string> { ["PG_1.esp"] = "PG" }, null, null, true, masters: masters).Rows.Single();
        Assert.Equal((1, 2), (row.Settled, row.Open["dangling"]), "the first master's name on an engine id; a third plugin's id and a real one stay open");
        Assert.True(HcCheck.EngineForm("000014:Bars.esp", "bars.esp", masters), "no masters: its own name");
        Assert.False(HcCheck.EngineForm("000014:Bars.esp", "PG_1.esp", masters), "not through another plugin");
        // a link into something houseCARL could not read is not known to be broken
        var unread = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string?> { ["family"] = "errors", ["class"] = "unreadable", ["plugin"] = "Third.esp" });
        row = HcCheck.Read([Row("0A1B2C:Third.esp"), unread], new Dictionary<string, string> { ["PG_1.esp"] = "PG" }, null, null, true)
            .Rows.Single(x => x.Plugin == "PG_1.esp");
        Assert.Equal(1, row.Settled, "a plugin it could not open");
    }

    /// <summary>AI 4 / no-AI 9: setup (the window's Settings, Get ready, Your tools) waited for the workspace lock while
    /// extract or records ran, and held it against them. It writes only its own reports: it runs beside a writer.</summary>
    [Test]
    public static void Setup_runs_beside_a_writer()
    {
        using var s = new Sandbox();
        Assert.False(Concord.Cli.Program.Writes(["setup", "--json", "--mode", "solo"]), "setup is no writer");
        var wait = Concord.Cli.Program.LockWait;
        Concord.Cli.Program.LockWait = TimeSpan.FromSeconds(1);
        try
        {
            using (WorkspaceLock.Acquire(s.Ws, who: "concord extract (pid 1, since 09:00:00)"))
            {
                var (code, text) = s.Run("setup");
                Assert.True(code is 0 or 2, "runs while extract holds the list: " + text);
                Assert.False(text.Contains("waiting for another Concord"), "without waiting");
            }
        }
        finally { Concord.Cli.Program.LockWait = wait; }
    }

    /// <summary>no-AI S2 10: extract's bar counted mods, so it sat full at "about 1 s left" for 4 minutes while the last,
    /// biggest mods were read, and its time froze. Now: progress in MB of mod data (a mod's size + 1 MB), ending at the
    /// total, then a line for the summing up.</summary>
    [Test]
    public static void Extract_progress_counts_mod_data_not_mods()
    {
        using var s = new Sandbox(new Dictionary<string, string> { ["mods/Big Mod/textures/big.dds"] = new string('x', 3 * 1024 * 1024) });
        var (code, text) = s.Run("extract", "--force", "--progress", "jsonl");
        Assert.Equal(0, code, text);
        var lines = text.Split((char)10).Where(l => l.TrimStart().StartsWith('{')).Select(l => Obj(l.Trim())).ToList();
        var mb = lines.Where(o => o["part"]?.GetValue<string>() == "reading mod data").ToList();
        Assert.True(mb.Count > 0, "MB progress lines: " + text);
        var last = mb[^1];
        Assert.Equal(last["total"]!.GetValue<long>(), last["done"]!.GetValue<long>(), "it ends at the total");
        Assert.True(last["total"]!.GetValue<long>() >= 3 + 3, "the big mod weighs its 3 MB (+1 each)");
        Assert.True(lines.Any(o => o["line"]?.GetValue<string>()?.Contains("adding up the counts") == true), "the summing up is said");
        Assert.Equal(1L, Concord.Core.Extract.Extractor.Weight(new Concord.Core.Work.ModRecord("m", 1, null, null, null, 0, 0, 0, [], [], 0, "", "")), "an empty mod weighs 1");
    }

    /// <summary>AI 2: the AI could not keep Concord offline (no MCP tool had the switch the CLI has). offline=true on
    /// extract, nexus and updates adds --offline, through the groups too; without it nothing is added.</summary>
    [Test]
    public static void Mcp_tools_take_the_offline_switch()
    {
        static string Cmd(string tool, JsonObject args) =>
            Concord.Cli.McpServer.Prepare(tool, args) is ({ } c, null) ? string.Join(" ", c.Cmd!) : throw new Exception(Concord.Cli.McpServer.Prepare(tool, args).Problem);
        Assert.Equal("updates plan --offline", Cmd("concord_update", new() { ["action"] = "updates", ["offline"] = true }), "updates plan");
        Assert.Equal("nexus --offline", Cmd("concord_scan", new() { ["action"] = "nexus", ["offline"] = true, ["background"] = false }), "nexus");
        Assert.Equal("extract --offline", Cmd("concord_scan", new() { ["action"] = "extract", ["offline"] = true, ["background"] = false }), "extract");
        Assert.Equal("nexus", Cmd("concord_scan", new() { ["action"] = "nexus", ["background"] = false }), "not asked: as before");
    }

    /// <summary>AI 7: "key 104" had no name, and an AI called it F1 from the help text. 104 is no DirectX key; as a
    /// Windows key code it is Num 8 (SkyrimNet SexLab's default).</summary>
    [Test]
    public static void A_key_code_no_directx_key_has_is_named_as_a_windows_key()
    {
        Assert.Equal("key 104 (no DirectX key; as a Windows key code: Num8)", Concord.Core.Decide.Hotkeys.Name(104), "104");
        Assert.Equal("Num8", Concord.Core.Decide.Hotkeys.Name(72), "a DirectX key keeps its name");
    }

    /// <summary>A stop while houseCARL (the stand-in in mode) works on a question. Waited: how long Concord meant to wait from the
    /// stop on, in milliseconds; Asked: the process of each question; Again: what Concord said about asking once more.</summary>
    private static (Exception? Caught, int Waited, List<int> Asked, List<string> Again) StopDuring(string mode)
    {
        Exception? caught = null;
        var waited = 0;
        List<int> asked = [];
        List<string> again = [];
        FakeHouseCarl.With(mode, 300, dir =>
        {
            var (cancel, mark) = (Path.Combine(dir, "cancel"), Path.Combine(dir, "mark"));
            var (file, waits, retried) = (Cancel.File, HouseCarlClient.Waits, HouseCarlClient.Retried);
            HouseCarlClient? hc = null;
            try
            {
                Cancel.File = cancel;
                Cancel.Reset();
                HouseCarlClient.Retried = again.Add;
                // the stop comes while Concord waits for the answer: houseCARL has the question, and a wait begins
                HouseCarlClient.Waits = ms =>
                {
                    if (new FileInfo(mark) is not { Exists: true, Length: > 0 }) return;
                    if (!File.Exists(cancel)) File.WriteAllText(cancel, "");
                    waited += ms;
                };
                try { HouseCarlClient.CallFresh(ref hc, "housecarl_check", new JsonObject(), TimeSpan.FromMinutes(1), "part 1 of 1"); }
                finally { hc?.Dispose(); }
            }
            catch (Exception e) { caught = e; }
            finally
            {
                (Cancel.File, HouseCarlClient.Waits, HouseCarlClient.Retried) = (file, waits, retried);
                Cancel.Reset();
            }
            asked = [.. (File.Exists(mark) ? File.ReadAllText(mark) : "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];
        });
        return (caught, waited, asked, again);
    }

    /// <summary>The process has ended. A full PC may take its time to end it, a houseCARL left behind never does.</summary>
    private static bool Ended(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.WaitForExit(60_000); }
        catch (ArgumentException) { return true; }
    }

    /// <summary>no-AI S2 13: Stop took 11 s during the plugin check (a houseCARL wait looked at the cancel file every 2 s,
    /// then each houseCARL process got 3 s to close). Now a stop ends a waiting call and its process within about a second.
    /// Counted is how long Concord waits by its own choice, not the clock: a full PC made the same stop take 2.4 to 14.2 s.</summary>
    [Test]
    public static void A_stop_ends_a_houseCARL_wait_at_once()
    {
        var (caught, waited, asked, again) = StopDuring("hang");
        Assert.True(Cancel.Find(caught) != null, "stopped: " + caught);
        Assert.True(waited is > 0 and <= 1500, $"about a second of waiting after the stop, not the whole wait for the answer ({waited} ms)");
        Assert.Equal(1, asked.Count, "houseCARL is not asked a second time");
        Assert.Equal(0, again.Count, "and nothing is said of a second try: " + string.Join(" | ", again));
        Assert.True(Ended(asked[0]), "no houseCARL is left behind");
    }

    /// <summary>The stop was looked at only when houseCARL was silent for half a second: one that keeps talking could not be
    /// stopped.</summary>
    [Test]
    public static void A_stop_ends_a_houseCARL_that_keeps_talking()
    {
        var (caught, _, asked, _) = StopDuring("chatty");
        Assert.True(Cancel.Find(caught) != null, "stopped: " + caught);
        Assert.Equal(1, asked.Count, "houseCARL is not asked a second time");
        Assert.True(Ended(asked[0]), "no houseCARL is left behind");
    }

    /// <summary>While MO2 holds its files open Concord waits 5 and then 15 s before it asks again: a stop was not looked for meanwhile.</summary>
    [Test]
    public static void A_stop_ends_the_wait_for_MO2s_files()
    {
        var (caught, waited, asked, _) = StopDuring("held");
        Assert.True(Cancel.Find(caught) != null, "stopped: " + caught);
        Assert.True(waited is > 0 and <= 2000, $"not after the whole wait ({waited} ms)");
        Assert.Equal(1, asked.Count, "houseCARL is not asked a second time");
        Assert.True(Ended(asked[0]), "no houseCARL is left behind");
    }

    /// <summary>no-AI S2 11: the first-check step had no "Your list: N mods" line and fell back to "several minutes the
    /// first time" (21:45 real): setup --json had no counts. It has {mods, plugins} now.</summary>
    [Test]
    public static void Setup_json_carries_the_list_size()
    {
        using var s = new Sandbox();
        s.Write("profiles/Test/plugins.txt", "*A.esp\nB.esp\n*C.esm\n");
        var (_, text) = s.Run("setup", "--json", "--mode", "solo");
        var o = Obj(text[text.IndexOf('{')..]);
        Assert.Equal(2, o["counts"]!["mods"]!.GetValue<int>(), "the two enabled mods");
        Assert.Equal(2, o["counts"]!["plugins"]!.GetValue<int>(), "the active plugins");
    }

    /// <summary>Found by guiintnotes1221: a Stop while a command waited for another Concord's lock ended "killed" after
    /// the window's grace (the wait never looked at the cancel file). It ends at once with exit 4 now.</summary>
    [Test]
    public static void A_stop_ends_a_wait_for_the_lock()
    {
        using var s = new Sandbox();
        var cancel = Cancel.FileFor(s.Ws);
        Directory.CreateDirectory(Path.GetDirectoryName(cancel)!);
        try
        {
            using (WorkspaceLock.Acquire(s.Ws, who: "concord extract (pid 1, since 09:00:00)"))
            {
                File.WriteAllText(cancel, "");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var (code, text) = s.Run("inventory");
                Assert.Equal(4, code, "stopped: " + text);
                Assert.True(sw.Elapsed.TotalSeconds < 5, "at once");
                Assert.Contains("waited for another Concord", text, "says so");
            }
        }
        finally { File.Delete(cancel); Cancel.Reset(); }
    }
}
