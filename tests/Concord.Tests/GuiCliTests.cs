using System.Text.Json.Nodes;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>What Concord Desktop's cards and Running page read from the command line (lane guiclib1220): status --json
/// (M2), --progress jsonl (M3), known fixes in crashes.json (M4) and skse-dlls.json (M8), saves\list.json (M7), the
/// page version per update row (M10), the cancel file (M15), exit code 3 = busy (M16), the offline switch for every
/// Nexus call (M17) and the ledger entry of a cleaned save copy (M19).</summary>
public static class GuiCliTests
{
    private static JsonObject Obj(string text) => JsonNode.Parse(text)!.AsObject();

    /// <summary>M16: a writer that waited past the lock wait ends with exit code 3 (busy), not 1, and says who holds it.</summary>
    [Test]
    public static void Busy_workspace_ends_with_exit_code_3()
    {
        using var s = new Sandbox();
        var wait = Concord.Cli.Program.LockWait;
        Concord.Cli.Program.LockWait = TimeSpan.FromSeconds(1);
        try
        {
            using (WorkspaceLock.Acquire(s.Ws, who: "concord extract (pid 1, since 09:00:00)"))
            {
                var (code, text) = s.Run("inventory");
                Assert.Equal(3, code, "busy");
                Assert.Contains("another Concord command has been writing this workspace", text, "the lock message stays");
            }
            Assert.Equal(0, s.Run("inventory").Code, "free again: runs");
        }
        finally { Concord.Cli.Program.LockWait = wait; }
    }

    /// <summary>M15: a cancel file written after the command started stops it (exit 4) with the lock released; a file left
    /// from before the process started is ignored, so a stale one never stops the next run.</summary>
    [Test]
    public static void Cancel_file_stops_a_command_and_a_stale_one_is_ignored()
    {
        using var s = new Sandbox();
        var cancel = Cancel.FileFor(s.Ws);
        Directory.CreateDirectory(Path.GetDirectoryName(cancel)!);
        File.WriteAllText(cancel, "");
        try
        {
            var (code, text) = s.Run("extract");
            Assert.Equal(4, code, "stopped: " + text);
            Assert.Contains("stopped:", text, "says so");
            Assert.False(WorkspaceLock.Held(s.Ws), "the workspace lock is released");
            File.SetLastWriteTimeUtc(cancel, DateTime.UtcNow.AddDays(-1));
            Assert.Equal(0, s.Run("extract").Code, "a cancel file older than the process is ignored");
        }
        finally { File.Delete(cancel); }
        Assert.Equal(0, s.Run("extract").Code, "no cancel file: runs");
        Assert.False(Cancel.Requested, "nothing pending after the command");
    }

    /// <summary>M15 (Grok p329 must-fix): a stop that arrives while extract is working on the mods ends the run with exit 4;
    /// the per-mod catch does not count it as mods failing, and extract-summary.json is not rewritten with them.</summary>
    [Test]
    public static void A_stop_during_extract_is_not_written_as_failed_mods()
    {
        using var s = new Sandbox();
        var summary = Path.Combine(s.Ws, "state", "extract-summary.json");
        var before = File.ReadAllText(summary);
        Concord.Core.Extract.Extractor.BeforeMod = _ => throw new StoppedException("stopped: the cancel file asked this command to stop");
        try
        {
            var (code, text) = s.Run("extract", "--force");
            Assert.Equal(4, code, "stopped: " + text);
            Assert.False(WorkspaceLock.Held(s.Ws), "the workspace lock is released");
        }
        finally { Concord.Core.Extract.Extractor.BeforeMod = null; Cancel.Reset(); }
        var after = File.ReadAllText(summary);
        Assert.False(after.Contains("StoppedException"), "no stopped mod listed as failed");
        Assert.Equal(before, after, "the summary of the last whole run stays");
    }

    /// <summary>M3: --progress jsonl turns the progress lines into JSON lines on stderr, with start and end events and the
    /// exit code; without it the plain lines stay; another form is refused.</summary>
    [Test]
    public static void Progress_jsonl_lines_with_start_and_end()
    {
        using var s = new Sandbox();
        var (code, text) = s.Run("extract", "--progress", "jsonl");
        Assert.Equal(0, code, "ran: " + text);
        var json = text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('{') && l.Contains("\"step\"")).Select(Obj).ToList();
        Assert.Equal("start", json.First()["event"]?.GetValue<string>(), "first: start");
        Assert.Equal("end", json.Last()["event"]?.GetValue<string>(), "last: end");
        Assert.Equal(0, json.Last()["exit"]!.GetValue<int>(), "the end event carries the exit code");
        Assert.True(json.Any(o => o["line"] != null && o["step"]!.GetValue<string>() == "extract" && o["elapsed_s"] != null), "log lines as JSON");
        Assert.False(text.Contains("s] "), "no plain [  1.0s] lines beside them");
        var plain = s.Run("extract").Text;
        Assert.False(plain.Contains("\"event\""), "plain mode: no JSON");
        Assert.Equal(1, s.Run("extract", "--progress", "xml").Code, "only jsonl");
        // a counted line carries done / total
        RunLog.Jsonl = true;
        RunLog.Step = "records";
        var sw = new StringWriter();
        var err = Console.Error;
        Console.SetError(sw);
        try { new RunLog().Info("records: 660/1031 plugins"); RunLog.Progress("parts", 2, 5); }
        finally { Console.SetError(err); RunLog.Jsonl = false; RunLog.Step = ""; }
        var lines = sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Obj).ToList();
        Assert.Equal((660L, 1031L), (lines[0]["done"]!.GetValue<long>(), lines[0]["total"]!.GetValue<long>()), "counted line");
        Assert.Equal((2L, 5L, "parts"), (lines[1]["done"]!.GetValue<long>(), lines[1]["total"]!.GetValue<long>(), lines[1]["what"]!.GetValue<string>()), "Progress");
    }

    /// <summary>M2: status --json is one JSON object with the steps, the card files, the lock and a pending cancel.</summary>
    [Test]
    public static void Status_json_has_steps_cards_and_lock()
    {
        using var s = new Sandbox();
        var (code, text) = s.Run("status", "--json");
        Assert.Equal(0, code, "ran");
        var o = Obj(text);
        Assert.Equal(Path.GetFullPath(s.Ws).TrimEnd('\\'), Path.GetFullPath(o["workspace"]!.GetValue<string>()).TrimEnd('\\'), "workspace");
        Assert.Equal("Test", o["profile"]!.GetValue<string>(), "profile");
        var steps = o["steps"]!.AsArray().Select(x => x!["step"]!.GetValue<string>()).ToList();
        Assert.True(steps.Contains("inventory") && steps.Contains("hccheck"), "steps: " + string.Join(",", steps));
        Assert.True(o["steps"]!.AsArray().First(x => x!["step"]!.GetValue<string>() == "inventory")!["last"] != null, "inventory ran: its time");
        Assert.True(o["cards"]!["crashes"] is JsonObject && o["cards"]!["saves"]!["last"] == null, "card files, null before a run");
        Assert.False(o["busy"]!["held"]!.GetValue<bool>(), "not busy");
        Assert.False(o["cancel_pending"]!.GetValue<bool>(), "no cancel");
        Assert.Equal(2, o["inventory"]!["mods"]!.GetValue<int>(), "inventory counts");
        Assert.False(s.Run("status").Text.TrimStart().StartsWith('{'), "plain status unchanged");
    }

    /// <summary>p402 Q2: status --json names the PC's default list (last-workspace.txt, what Claude Code's concord reads) and
    /// the profiles of this MO2 that have a list, so the Add to Claude Code dialog can say which one Claude Code uses.</summary>
    [Test]
    public static void Status_json_names_the_default_list_and_the_lists_of_this_mo2()
    {
        using var s = new Sandbox();
        var keep = new[] { "LOCALAPPDATA", "CONCORD_WORKSPACE" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            var lad = Path.Combine(s.Root, "Local");
            Environment.SetEnvironmentVariable("LOCALAPPDATA", lad);
            Environment.SetEnvironmentVariable("CONCORD_WORKSPACE", null);
            var o = Obj(s.Run("status", "--json").Text);
            Assert.True(o.ContainsKey("default_workspace") && o["default_workspace"] == null, "no default on this PC yet: null");
            Assert.Equal("Test", string.Join(",", o["lists"]!.AsArray().Select(x => x!.GetValue<string>())), "one list: this one");

            // a second profile set up in this MO2's own Concord folder, made the PC's default by a terminal init
            s.Write("profiles/Other/modlist.txt", "");
            s.Write("profiles/Other/plugins.txt", "");
            var other = Workspace.Init(new Concord.Core.Mo2.Instance(s.Root), "Other").Root;
            Directory.CreateDirectory(Path.Combine(lad, "Concord"));
            File.WriteAllText(Path.Combine(lad, "Concord", "last-workspace.txt"), other + "\n");
            o = Obj(s.Run("status", "--json").Text);
            Assert.Equal(other, o["default_workspace"]!["workspace"]!.GetValue<string>(), "the default list's folder");
            Assert.Equal("Other", o["default_workspace"]!["profile"]!.GetValue<string>(), "and its profile");
            Assert.Equal("Other,Test", string.Join(",", o["lists"]!.AsArray().Select(x => x!.GetValue<string>())), "both lists of this MO2");
        }
        finally { foreach (var (k, v) in keep) Environment.SetEnvironmentVariable(k, v); }
    }

    /// <summary>Grok p338 check 2 (DESIGN 4.1, Check again runs what is out of date, as status decides): a card whose
    /// input changed after its file was written is stale, with the reason; a card made after its inputs is not; a card
    /// not made yet is not stale (its last is null); loot / updates / nexus carry no stale field.</summary>
    [Test]
    public static void Status_json_marks_out_of_date_cards()
    {
        using var s = new Sandbox();
        var profile = Path.Combine(s.Root, "profiles", "Test");
        var saves = Path.Combine(profile, "saves");
        Directory.CreateDirectory(saves);
        File.WriteAllText(Path.Combine(profile, "settings.ini"), "[General]\nLocalSaves=true\n");
        var t0 = DateTime.Now.AddHours(-2);
        foreach (var f in Directory.GetFiles(profile)) File.SetLastWriteTime(f, t0);
        void Card(string rel, DateTime at) { var p = s.State(rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "{}"); File.SetLastWriteTime(p, at); }
        Card("skse-dlls.json", t0.AddMinutes(10));
        Card("hccheck.json", t0.AddMinutes(10));
        Card(Path.Combine("saves", "list.json"), t0.AddMinutes(10));
        JsonObject Cards() => Obj(s.Run("status", "--json").Text)["cards"]!.AsObject();
        var c = Cards();
        Assert.False(c["skse_dlls"]!["stale"]!.GetValue<bool>(), "made after the list: fresh");
        Assert.False(c["saves"]!["stale"]!.GetValue<bool>(), "no save at all: fresh");
        Assert.False(c["health"]!["stale"]!.GetValue<bool>(), "not made yet: not stale (last null)");
        Assert.Null(c["nexus"]!["stale"], "nexus keeps its own freshness rule");
        // the list changes, then a new save is written
        File.SetLastWriteTime(Path.Combine(profile, "modlist.txt"), t0.AddMinutes(20));
        File.WriteAllText(Path.Combine(saves, "Save3.ess"), "x");
        c = Cards();
        Assert.True(c["skse_dlls"]!["stale"]!.GetValue<bool>() && c["hccheck"]!["stale"]!.GetValue<bool>(), "the list changed after them");
        Assert.Contains("modlist.txt", c["skse_dlls"]!["stale_why"]!.GetValue<string>(), "the reason names the file");
        Assert.Contains("a newer save", c["saves"]!["stale_why"]!.GetValue<string>(), "a save newer than the list file");
        // made again: fresh
        Card("skse-dlls.json", DateTime.Now.AddMinutes(1));
        Assert.False(Cards()["skse_dlls"]!["stale"]!.GetValue<bool>(), "made again: fresh");
    }

    /// <summary>M17: offline, NexusLive.Http asks nothing (null at once, no retries) and Fetch over it returns no page (none
    /// marked missing for want of an answer).</summary>
    [Test]
    public static void Offline_http_asks_nothing()
    {
        Offline.Forced = true;
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Null(NexusLive.Http("query{ x }"), "no answer");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), "at once (no request, no retry pauses)");
            var said = new List<string>();
            Assert.Equal(0, NexusLive.Fetch(["1", "2"], NexusLive.Http, false, said.Add, 0).Count, "no pages");
            Assert.Contains("offline", string.Join(" ", said), "says so");
        }
        finally { Offline.Forced = false; }
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        try { Assert.True(Offline.On, "the environment switch"); }
        finally { Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null); }
        Assert.False(Offline.On, "off by default");
    }

    private static Sandbox Linked() => new(new Dictionary<string, string>
    {
        ["mods/Linked A/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=111\nversion=1.0\n[installedFiles]\n1\\modid=111\n1\\fileid=5\n",
        ["mods/Linked B/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=222\nversion=1.0\n",
    });

    /// <summary>M17 (Grok's note a): with a stale Nexus cache, extract and nexus offline keep the old answers and their date,
    /// write the cache back unchanged, start no houseCARL, and count the pages not looked up.</summary>
    [Test]
    public static void Offline_nexus_keeps_the_old_cache_and_its_date()
    {
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1"); // the sandbox's own extract asks nothing either
        Sandbox? s = null;
        try
        {
            s = Linked();
            var old = DateTime.Now.AddDays(-3).ToString("s");
            var cacheFile = Path.Combine(s.Ws, "cache", "nexus.json");
            File.WriteAllText(cacheFile, new JsonObject
            {
                ["taken"] = old,
                ["info"] = new JsonObject { ["111"] = new JsonObject { ["name"] = "Linked A", ["version"] = "2.0" } },
                ["files"] = new JsonObject { ["111"] = new JsonArray(new JsonObject { ["fileId"] = "5", ["name"] = "Linked A", ["version"] = "1.0", ["category"] = "MAIN" }) },
            }.ToJsonString());
            var before = File.ReadAllBytes(cacheFile);
            var (code, text) = s.Run("extract");
            Assert.Equal(0, code, "extract offline: " + text);
            Assert.Contains("Nexus not asked (offline)", text, "the run log says so");
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
            (code, text) = s.Run("nexus", "--offline");
            Assert.Equal(0, code, "nexus --offline (no houseCARL started: it would fail here): " + text);
            var r = Obj(File.ReadAllText(s.State("nexus.json")));
            Assert.Equal(old, r["taken"]!.GetValue<string>(), "the old date");
            Assert.True(r["offline"]!.GetValue<bool>(), "offline: true");
            Assert.Equal(1, r["not_asked"]!.GetValue<int>(), "Linked B not looked up");
            Assert.Equal("2.0", r["mods"]!.AsArray().First(m => m!["mod_id"]!.GetValue<string>() == "111")!["page_version"]!.GetValue<string>(), "cached answers used");
            Assert.True(before.SequenceEqual(File.ReadAllBytes(cacheFile)), "the cache is left as it was");
            Assert.Contains("offline: Nexus not asked", text, "the summary says so");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
            s?.Dispose();
        }
    }

    /// <summary>Review 22 Dec, S2: offline and never asked about is "not looked up yet", never "Page not found"; a page Nexus
    /// said it does not have keeps that verdict offline too.</summary>
    [Test]
    public static void Offline_a_page_never_asked_about_is_not_called_missing()
    {
        var before = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        Sandbox? s = null;
        try
        {
            s = Linked();
            string Verdict(string id) => Obj(File.ReadAllText(s.State("nexus.json")))["mods"]!.AsArray()
                .First(m => m!["mod_id"]!.GetValue<string>() == id)!["verdict"]!.GetValue<string>();
            var (code, text) = s.Run("nexus");
            Assert.Equal(0, code, "nexus offline, no saved answer: " + text);
            Assert.Equal("not-asked,not-asked", Verdict("111") + "," + Verdict("222"), "neither page was asked about");
            Assert.Contains(" 0 page not found", text, "none counted as not found");
            Assert.Contains("2 page(s) not looked up", text, "the line that says so stays");
            var md = File.ReadAllText(s.State("nexus.md"));
            Assert.False(md.Contains("Page not found"), "no 'Page not found' section");
            Assert.Contains("2 page(s) added since are not looked up", md, "the report says so too");
            // the readers of the verdict: a mod's facts line and the early report say it in words
            var facts = new Concord.Core.Map.ModFacts("Linked A", "1.0", null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], 0, 0, 0, [], 0, 0) { NexusVerdict = "not-asked" };
            Assert.Contains("Nexus: page not looked up yet (offline)", Concord.Core.Map.Facts.Line(facts), "the facts line");

            // Nexus once said it has no page 222: that stays "page not found"; 111 is still only not asked
            File.WriteAllText(Path.Combine(s.Ws, "cache", "nexus.json"), new JsonObject { ["taken"] = DateTime.Now.AddDays(-3).ToString("s"), ["not_found"] = new JsonArray("222") }.ToJsonString());
            (code, text) = s.Run("nexus");
            Assert.Equal(0, code, "nexus offline, a saved 'not found': " + text);
            Assert.Equal("not-asked,page-missing", Verdict("111") + "," + Verdict("222"), "the saved answer counts, a missing one does not");
            Assert.Contains(" 1 page not found", text, "one counted");
            Assert.Contains("Page not found (hidden, deleted or another game) (1)", File.ReadAllText(s.State("nexus.md")), "its section, with that page only");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", before);
            s?.Dispose();
        }
    }

    /// <summary>M17 + M10: updates plan offline uses a stale page cache with its date, leaves the cache file alone and gives
    /// each row the page's version (latest).</summary>
    [Test]
    public static void Offline_updates_plan_uses_the_stale_cache_and_gives_latest()
    {
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        Sandbox? s = null;
        try
        {
            s = Linked();
            var old = DateTime.Now.AddDays(-3).ToString("s");
            var cacheFile = Path.Combine(s.Ws, "cache", "updates-nexus.json");
            File.WriteAllText(cacheFile, new JsonObject
            {
                ["taken"] = old,
                ["pages"] = new JsonObject { ["111"] = new JsonObject
                {
                    ["mod_id"] = "111", ["name"] = "Linked A", ["version"] = "2.0",
                    ["files"] = new JsonArray(new JsonObject { ["file_id"] = 5, ["name"] = "Linked A", ["version"] = "1.0", ["category"] = "MAIN", ["date"] = 1 }),
                } },
            }.ToJsonString());
            var before = File.ReadAllBytes(cacheFile);
            var (code, text) = s.Run("updates", "plan");
            Assert.Equal(0, code, "ran: " + text);
            var r = Obj(File.ReadAllText(s.State("updates-plan.json")));
            Assert.True(r["offline"]!.GetValue<bool>(), "offline");
            Assert.Equal(old, r["nexus_taken"]!.GetValue<string>(), "the cache's date");
            Assert.Equal(1, r["not_asked"]!.GetValue<int>(), "222 not cached, not asked");
            var rows = r["rows"]!.AsArray();
            Assert.Equal("2.0", rows.First(x => x!["mod_id"]!.GetValue<string>() == "111")!["latest"]!.GetValue<string>(), "latest = the page version");
            Assert.Equal("NOT-FETCHED", rows.First(x => x!["mod_id"]!.GetValue<string>() == "222")!["verdict"]!.GetValue<string>(), "not cached: not fetched");
            Assert.True(before.SequenceEqual(File.ReadAllBytes(cacheFile)), "cache untouched");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
            s?.Dispose();
        }
    }

    /// <summary>M4: a crash signature a known fix is made for carries it in crashes.json (id, name, url, own, line, source).</summary>
    [Test]
    public static void Crash_groups_carry_their_known_fixes()
    {
        using var s = new Sandbox();
        var file = Path.Combine(s.Root, "knownfixes.json");
        File.WriteAllText(file, """
            { "fixes": [ { "id": "t-fix", "name": "Test Fix", "author": "Someone", "url": "https://example.invalid/1", "fixes": "a test",
              "match": { "crash": ["^SkyrimSE\\.exe\\+0*1B4D9F$"] } } ] }
            """);
        KnownFixes.FileOverride = file;
        try
        {
            var (code, text) = s.Run("crashes", "--dir", Path.Combine(Fixtures.Dir, "diagnose", "mygames", "SKSE"));
            Assert.Equal(0, code, "ran: " + text);
            var g = Obj(File.ReadAllText(s.State("crashes.json")))["groups"]!.AsArray().Single(x => x!["location"]!.GetValue<string>().EndsWith("1B4D9F"))!;
            var k = g["known_fixes"]!.AsArray().Single()!;
            Assert.Equal(("t-fix", "Test Fix", "https://example.invalid/1", false), (k["id"]!.GetValue<string>(), k["name"]!.GetValue<string>(),
                k["url"]!.GetValue<string>(), k["own"]!.GetValue<bool>()), "the fix");
            Assert.Contains("KNOWN FIX: Test Fix", k["line"]!.GetValue<string>(), "its line");
            Assert.True(k["source"] != null, "its source");
        }
        finally { KnownFixes.FileOverride = null; }
    }

    /// <summary>M8: skse-dlls.json carries the DLL known fixes and the list of verdict values with their meaning.</summary>
    [Test]
    public static void Dll_report_carries_known_fixes_and_verdicts()
    {
        using var s = new Sandbox();
        var file = Path.Combine(s.Root, "knownfixes.json");
        File.WriteAllText(file, """
            { "fixes": [ { "id": "dll-fix", "name": "Dll Fix", "author": "Someone", "url": "", "fixes": "a test", "match": { "dll": ["DllMod\\.dll"] } } ] }
            """);
        KnownFixes.FileOverride = file;
        try
        {
            var (code, text) = s.Run("dlls");
            Assert.Equal(0, code, "ran: " + text);
            var r = Obj(File.ReadAllText(s.State("skse-dlls.json")));
            Assert.Equal("dll-fix", r["known_fixes"]!.AsArray().Single()!["id"]!.GetValue<string>(), "the fix in the JSON");
            var verdicts = r["verdicts"]!.AsObject().Select(kv => kv.Key).Order().ToList();
            Assert.Equal("helper|ok|refused|unknown", string.Join("|", verdicts), "every verdict documented");
            foreach (var d in r["dlls"]!.AsArray()) Assert.True(verdicts.Contains(d!["verdict"]!.GetValue<string>()), "a row's verdict is in the list");
        }
        finally { KnownFixes.FileOverride = null; }
    }

    private static void WriteSave(string dir, string name, uint number)
    {
        var cp = System.Text.Encoding.Latin1;
        byte[] W(string t) { var b = cp.GetBytes(t); return [(byte)b.Length, 0, .. b]; }
        var head = new List<byte>();
        head.AddRange(BitConverter.GetBytes(12u)); head.AddRange(BitConverter.GetBytes(number)); head.AddRange(W("Hero"));
        head.AddRange(BitConverter.GetBytes(1u)); head.AddRange(W("Riften")); head.AddRange(W("001.03.28"));
        var ess = new List<byte>(cp.GetBytes("TESV_SAVEGAME"));
        ess.AddRange(BitConverter.GetBytes((uint)head.Count)); ess.AddRange(head); ess.AddRange(new byte[64]);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name), ess.ToArray());
    }

    /// <summary>M7: saves list writes saves\list.json beside list.md, each save with its last report's verdict when that
    /// report is of the same file (report_current), else none.</summary>
    [Test]
    public static void Saves_list_json_with_verdicts()
    {
        using var s = new Sandbox();
        var saves = Path.Combine(s.Root, "profiles", "Test", "saves");
        WriteSave(saves, "Save1.ess", 1);
        WriteSave(saves, "Save2.ess", 2);
        File.SetLastWriteTime(Path.Combine(saves, "Save1.ess"), DateTime.Now.AddHours(-1));
        File.WriteAllText(Path.Combine(s.Root, "profiles", "Test", "settings.ini"), "[General]\nLocalSaves=true\n");
        var dir = s.State("saves");
        Directory.CreateDirectory(dir);
        var written = File.GetLastWriteTime(Path.Combine(saves, "Save2.ess")).ToString("s");
        File.WriteAllText(Path.Combine(dir, "Save2.json"), new JsonObject { ["save"] = "Save2.ess", ["written"] = written, ["verdict"] = "OK", ["verdict_line"] = "OK: fine" }.ToJsonString());
        var (code, text) = s.Run("saves", "list", "--strings", "0");
        Assert.Equal(0, code, "ran: " + text);
        var r = Obj(File.ReadAllText(Path.Combine(dir, "list.json")));
        var list = r["saves"]!.AsArray();
        Assert.Equal("Save2.ess|Save1.ess", string.Join("|", list.Select(x => x!["file"]!.GetValue<string>())), "newest first");
        Assert.Equal(("OK", true), (list[0]!["verdict"]!.GetValue<string>(), list[0]!["report_current"]!.GetValue<bool>()), "Save2's verdict, current");
        Assert.Null(list[1]!["verdict"], "Save1: no report");
        Assert.Equal(2, list[0]!["number"]!.GetValue<int>(), "the Load menu's number");
        Assert.True(File.Exists(Path.Combine(dir, "list.md")), "list.md stays");
    }

    /// <summary>Grok p338 note 2: no save yet is named by key in the jsonl end event ("error":"no-saves"), so a window
    /// acts on the key, not on the message; the message and exit 1 stay; another failure has no key.</summary>
    [Test]
    public static void No_saves_is_named_by_key_in_the_end_event()
    {
        using var s = new Sandbox();
        var saves = Path.Combine(s.Root, "profiles", "Test", "saves");
        Directory.CreateDirectory(saves);
        File.WriteAllText(Path.Combine(s.Root, "profiles", "Test", "settings.ini"), "[General]\nLocalSaves=true\n");
        JsonObject End(string text) => text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('{') && l.Contains("\"event\":\"end\"")).Select(Obj).Single();
        foreach (var args in new[] { new[] { "saves", "--no-resaver" }, new[] { "saves", "list" } })
        {
            var (code, text) = s.Run([.. args, "--progress", "jsonl"]);
            Assert.Equal(1, code, string.Join(" ", args) + ": exit 1 as before: " + text);
            Assert.True(text.Contains("error: no save (.ess) in "), "the message stays");
            Assert.Equal("no-saves", End(text)["error"]?.GetValue<string>(), string.Join(" ", args) + ": the end event's key");
        }
        var other = s.Run("saves", "NoSuchSave", "--no-resaver", "--progress", "jsonl");
        Assert.Equal(1, other.Code, "a named save that is not there fails");
        Assert.Null(End(other.Text)["error"], "no key for another failure");
        var ok = s.Run("extract", "--progress", "jsonl");
        Assert.Null(End(ok.Text)["error"], "no key left over from the command before");
        Assert.True(s.Run("capabilities", "--json").Text.Contains("\"error-keys\""), "capability error-keys");
    }

    /// <summary>M19: save-clean is a ledger kind, and an entry of it is appended like the others.</summary>
    [Test]
    public static void Save_clean_is_a_ledger_kind()
    {
        Assert.True(Ledger.Kinds.Contains("save-clean"), "kind");
        var dir = Directory.CreateTempSubdirectory("concord-ledger-").FullName;
        try
        {
            var copy = Path.Combine(dir, "Cleaned_Save1.ess");
            File.WriteAllText(copy, "x");
            var e = Ledger.Make("save-clean", "cleaned copy of Save1.ess", DateTime.Now, [copy], [null], "a cleaned copy", "user", dir);
            var file = Ledger.FileFor(dir);
            Assert.Equal(1, Ledger.Append(file, [e]).Count, "appended");
            Assert.Equal("save-clean", Ledger.Read(file).Single().Kind, "read back");
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Grok's note: a hard kill leaves .&lt;name&gt;.&lt;pid&gt;.&lt;guid&gt;.tmp beside a state file. The next writer clears those of
    /// processes that are gone and keeps one whose writer still runs.</summary>
    [Test]
    public static void Stale_temp_files_are_cleared_by_the_next_writer()
    {
        using var s = new Sandbox();
        var g = Guid.NewGuid().ToString("N");
        var dead = s.State($".inventory.json.{int.MaxValue - 7}.{g}.tmp");
        var mine = s.State($".inventory.json.{Environment.ProcessId}.{g}.tmp");
        var other = s.State("notes.tmp");
        foreach (var f in new[] { dead, mine, other }) File.WriteAllText(f, "");
        Assert.Equal(0, s.Run("inventory").Code, "a writer ran");
        Assert.False(File.Exists(dead), "a dead writer's temp file is cleared");
        Assert.True(File.Exists(mine), "a live writer's temp file stays");
        Assert.True(File.Exists(other), "other .tmp files stay");
    }
}
