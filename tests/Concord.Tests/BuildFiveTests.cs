using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Cli;
using Concord.Core.Deliver;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Build round 5 (19 Dec): the acceptance test's findings (B1-B19, R1-R21 of the 0.1.0 dist test), each with the
/// test that would have caught it, and the round's daily-use commands.</summary>
public static class BuildFiveTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-b5-" + name + "-").FullName;

    private static IEnumerable<string> Assemblies() =>
        new[] { typeof(McpServer).Assembly.Location, typeof(AtomicFile).Assembly.Location };

    [Test]
    public static void B1_the_binaries_carry_no_account_name_reviewer_or_local_path()
    {
        // the account name, the names a private pack gives (user_names / reviewer_names) and any C:\Users\ or C:\Modding\
        // path, ASCII and UTF-16, in the assemblies and their PDBs; the PE debug directory names no drive path
        var words = new List<string> { Environment.UserName };
        var packs = Path.Combine(AppContext.BaseDirectory, "rules", "private");
        foreach (var dir in Directory.Exists(packs) ? Directory.GetDirectories(packs) : [])
            foreach (var key in new[] { "user_names", "reviewer_names" })
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "pack.json")))?["settings"]?[key]?.GetValue<string>() is { } v)
                    words.AddRange(v.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var paths = new Regex(@"(?i)c:[\\/](users|modding)[\\/]");
        foreach (var asm in Assemblies())
            foreach (var file in new[] { asm, Path.ChangeExtension(asm, ".pdb") }.Where(File.Exists))
            {
                var bytes = File.ReadAllBytes(file);
                var ascii = Encoding.Latin1.GetString(bytes);
                var utf16 = Encoding.Unicode.GetString(bytes) + Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1);
                foreach (var w in words.Where(w => w.Length >= 3))
                    Assert.False(Regex.IsMatch(ascii + utf16, $@"(?i)(?<![a-z]){Regex.Escape(w)}(?![a-z])"), $"{Path.GetFileName(file)} holds a private name");
                Assert.False(paths.IsMatch(ascii) || paths.IsMatch(utf16), $"{Path.GetFileName(file)} holds a local path");
            }
        foreach (var asm in Assemblies())
        {
            using var pe = new PEReader(File.OpenRead(asm));
            foreach (var d in pe.ReadDebugDirectory().Where(d => d.Type == DebugDirectoryEntryType.CodeView))
                Assert.False(Regex.IsMatch(pe.ReadCodeViewDebugDirectoryData(d).Path, @"^[A-Za-z]:[\\/]"),
                    $"{Path.GetFileName(asm)} names its PDB by a full build path: {pe.ReadCodeViewDebugDirectoryData(d).Path}");
        }
        // Concord's own release check over its assemblies: no error
        var r = ReleaseCheck.Check(Assemblies(), ReleaseCheck.DefaultTerms(null));
        Assert.Equal(0, r.Findings.Count(f => f.Severity == "error"), "release check errors: " +
            string.Join(" | ", r.Findings.Where(f => f.Severity == "error").Select(f => f.What)));
        Assert.Equal(0, r.Findings.Count(f => f.Check == "local-path" && f.Severity == "warning"), "release check local paths: " +
            string.Join(" | ", r.Findings.Where(f => f.Check == "local-path").Select(f => f.What)));
    }

    [Test]
    public static void B1_ledger_sources_come_from_the_pack_not_from_code()
    {
        var old = PrivatePack.Override;
        try
        {
            PrivatePack.Override = [];
            Assert.Equal(null, Ledger.SourceOf("- 10:00 reviewer Zed said revert it"), "no reviewer named: unknown");
            Assert.Equal("user", Ledger.SourceOf("- 10:00 (user: go ahead)"), "the word user");
            Assert.True(Ledger.Sources.SequenceEqual(new[] { "user", "reviewer", "lead" }), "generic sources");
            var pack = Temp("pack");
            File.WriteAllText(Path.Combine(pack, "pack.json"), """{"name":"t","settings":{"user_names":"Alex","reviewer_names":"Zed"}}""");
            PrivatePack.Override = [pack];
            Assert.Equal("zed", Ledger.SourceOf("- 10:00 Zed said revert it"), "a reviewer the pack names");
            Assert.Equal("user", Ledger.SourceOf("- 10:00 Alex said go"), "a user name the pack gives");
            Assert.True(Ledger.Sources.Contains("zed"), "the pack's reviewer is a valid source");
        }
        finally { PrivatePack.Override = old; }
    }
    [Test]
    public static void B3_ledger_import_keeps_apostrophes_and_ampersand_file_names()
    {
        var dir = Temp("notes");
        var notes = Path.Combine(dir, "notes.md");
        File.WriteAllText(notes, "# Test notes 19 Dec\n\n## MOD UPDATES 19 Dec\n\n" +
            "- 10:05 kryptopyr's Patch Hub 4.4.1 -> 4.4.2: Adamant_T&amp;B_Patch.esp taken (4 -> 63 LVLI); Bob's Mod.esp kept\n" +
            "- 10:20 UPDATED Some Mod 1.0 -> 1.1 (user: \"go ahead\"; changes: fixed X)\n");
        var e = Ledger.ImportNotes(notes, 2026);
        Assert.Equal(2, e.Count, "two change lines");
        Assert.Contains("kryptopyr's Patch Hub 4.4.1 -> 4.4.2", e[0].What, "a possessive apostrophe is text");
        Assert.True(e[0].Files.Any(f => f.Path == "Adamant_T&B_Patch.esp"), "a file name keeps its & (and &amp; reads as &): " + string.Join(",", e[0].Files.Select(f => f.Path)));
        Assert.Contains("(user: \"..\"; changes: fixed X)", e[1].What, "a quote is left out, its brackets kept");
        Assert.Equal("user \"..\" + DllGate ticked", Ledger.Clean("user 'tick it too, let's try once' + DllGate ticked", 200), "a single-quoted quote with an apostrophe inside is left out too");
        Assert.Equal("user", e[1].Source, "the user's word");

        // repair: an entry an older parser damaged gets a correcting entry; the ledger line itself stays
        var file = Path.Combine(dir, "ledger", "changes.jsonl");
        var bad = new LedgerEntry { When = e[0].When, Kind = "update", What = "kryptopyr\"..\"s Mod.esp kept", Files = [new LedgerFile { Path = "B_Patch.esp" }], Ref = e[0].Ref, Source = "lead" };
        bad.Id = Ledger.IdOf(bad);
        Ledger.Append(file, [bad]);
        var before = File.ReadAllText(file);
        var fixes = Ledger.Repairs(Ledger.Read(file), e);
        Assert.Equal(1, fixes.Count, "one correction");
        Ledger.Append(file, fixes);
        Assert.True(File.ReadAllText(file).StartsWith(before, StringComparison.Ordinal), "append-only: the damaged line is still there");
        var read = Ledger.Read(file);
        Assert.Equal(1, read.Count, "the correction is folded into its entry");
        Assert.True(read[0].Corrected && read[0].Id == bad.Id, "the entry keeps its id, marked corrected");
        Assert.Contains("kryptopyr's Patch Hub", read[0].What, "the corrected text");
        Assert.Equal(0, Ledger.Repairs(Ledger.Read(file), e).Count, "a repaired ledger needs no second correction");
        Assert.Equal(2, Ledger.Read(file, raw: true).Count, "raw: both lines");
    }

    /// <summary>B6: a skill's prose named "redo_list=", an argument no tool has (the CLI's --redo-list is redo=). Every
    /// "name=" a skill writes, also outside a `concord_x ...` call, must be an argument of some Concord MCP tool.</summary>
    [Test]
    public static void B6_every_argument_a_skill_names_is_a_real_argument()
    {
        var repo = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(repo, "plugin"))) repo = Path.GetDirectoryName(repo.TrimEnd('\\', '/'))!;
        var known = McpServer.Tools.SelectMany(t => t.Schema["properties"]!.AsObject().Select(p => p.Key))
            .Concat(McpServer.Grouped.SelectMany(g => g.Value.Listed.Schema["properties"]!.AsObject().Select(p => p.Key))).ToHashSet();
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(repo, "plugin"), "SKILL.md", SearchOption.AllDirectories))
            // another server's call (`housecarl_records formids=...`, `mo2-agent ...`) has its own arguments: left out
            foreach (Match m in Regex.Matches(Regex.Replace(File.ReadAllText(file), @"`(?!concord)[a-z0-9-]+_[a-z_]+\s[^`]*`", ""),
                         @"(?<![\w.\-/$%])([a-z][a-z_]{1,30})=(?!=)"))
                if (!known.Contains(m.Groups[1].Value)) bad.Add($"{Path.GetFileName(Path.GetDirectoryName(file))}: {m.Groups[1].Value}=");
        Assert.True(bad.Count == 0, "arguments no tool has: " + string.Join("; ", bad.Distinct()));
    }
    /// <summary>B2: a log the running game holds open for writing is read (shared), and a log that still cannot be opened
    /// makes the answer say PARTIAL with its name.</summary>
    [Test]
    public static void B2_hooks_read_logs_the_game_holds_open_or_say_partial()
    {
        var dir = Temp("hooks");
        var log = Path.Combine(dir, "Some.log");
        File.WriteAllText(log, "applied: ID 30933 +0x64\n");
        using (var writer = new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.Equal(1, HookMap.ReadShared(log).Count, "a log open for writing (shared) is read");
        var r = new HookReport { LogsRead = 3 };
        r.LogsSkipped.Add("Busy.log");
        Assert.True(HookMap.Summary(r).StartsWith("PARTIAL - 1 log(s) could not be read (Busy.log)"), "the answer says it is partial: " + HookMap.Summary(r));
        Assert.Contains("PARTIAL", HookMap.Render(r), "the report too");
    }

    /// <summary>B4: logs, runtime state and a user's config copies are noise for the fingerprint; a settings file is not.</summary>
    [Test]
    public static void B4_B9_runtime_files_and_config_copies_change_no_mod()
    {
        foreach (var f in new[] { "skse/plugins/bugfixessse.log", "skse/plugins/actorlimitfix.log", "skse/plugins/seasonsofthesun/state.json",
                     "skse/plugins/skysync.json", "skse/plugins/sksemenuframeworkmenuconfig.json", "skse/plugins/skyrimnet example addon/prompt_state.json",
                     "skse/plugins/communityshaders/settingsuser_before_tbfiles_test_1824.json", "skse/plugins/communityshaders/settingsuser_tb_disabledatboot_1825.json",
                     "skse/plugins/foo.ini.bak", "skse/plugins/foo - copy.ini" })
            Assert.Equal("noise", Concord.Core.Work.ChangeRules.Kind(f), f);
        Assert.Equal("settings", Concord.Core.Work.ChangeRules.Kind("skse/plugins/communityshaders/settingsuser.json"), "the live settings file");
        Assert.Equal("settings", Concord.Core.Work.ChangeRules.Kind("skse/plugins/truehud.ini"), "a plugin's ini");
    }

    /// <summary>B5: the guard's backup is MO2's AutoModlistBackups (or a list copy), never another tool's *.backup file.</summary>
    [Test]
    public static void B5_guard_finds_the_real_mo2_backup()
    {
        var prof = Temp("profile");
        File.WriteAllText(Path.Combine(prof, "plugins.txt"), "*A.esp\n*B.esp\n");
        File.WriteAllText(Path.Combine(prof, "modlist.txt"), "+A\n");
        var tool = Path.Combine(prof, "mismatchr_cache.sqlite.backup");
        File.WriteAllText(tool, "x");
        File.SetLastWriteTime(tool, DateTime.Now.AddDays(-10));
        Directory.CreateDirectory(Path.Combine(prof, "AutoModlistBackups"));
        var auto = Path.Combine(prof, "AutoModlistBackups", "modlist_2026-12-18_20-23-01.txt");
        File.WriteAllText(auto, "+A\n");
        File.SetLastWriteTime(auto, DateTime.Now.AddHours(-16));
        var r = Mo2WriteGuard.Check(prof, null, null, 0, TimeSpan.FromHours(24), new HashSet<string>());
        var b = r.Checks.First(c => c.Name == "backup");
        Assert.True(b.Ok && b.What.Contains("modlist_2026-12-18_20-23-01.txt"), "MO2's automatic backup: " + b.What);
    }

    /// <summary>B8: a key on 16 lines is one list, commented-out lines describe nothing; the patcher still counts lines.</summary>
    [Test]
    public static void B8_repeated_ini_key_is_a_list_and_commented_lines_are_no_note()
    {
        const string ini = "[BossRecognition]\n; races that count as bosses\nRace = A:0x1\nRace = B:0x2\n; Race = C:0x3 ; GiantRace\n; Race = D:0x4 ; MammothRace\nRace = E:0x5\nfOther = 1\n";
        var keys = Concord.Core.Extract.ConfigExtractor.Keys(".ini", ini);
        var race = keys.Single(k => k.Key == "BossRecognition.Race");
        Assert.Equal("[A:0x1, B:0x2, E:0x5]", race.Value, "every line's value");
        Assert.Contains("a list", race.Help ?? "", "marked a list");
        Assert.False((race.Help ?? "").Contains("GiantRace"), "a commented-out value is no description");
        Assert.False((keys.Single(k => k.Key == "BossRecognition.fOther").Help ?? "").Contains("Race ="), "a later key does not inherit them");
        Assert.Equal(3, Concord.Core.Extract.ConfigExtractor.Keys(".ini", ini, lists: false).Count(k => k.Key == "BossRecognition.Race"), "the patcher sees each line");
    }

    /// <summary>B10: a read call of a tool with a write action says what changed; a long changed line shows its difference.</summary>
    [Test]
    public static void B10_read_calls_of_write_tools_say_what_changed()
    {
        Assert.True(McpServer.ReadCall(["crashes"]), "crashes without a verdict");
        Assert.True(McpServer.ReadCall(["ledger", "show"]), "ledger show");
        Assert.True(McpServer.ReadCall(["ledger", "import", "--notes", "x", "--dry-run"]), "a dry run");
        Assert.False(McpServer.ReadCall(["ledger", "import", "--notes", "x"]), "an import writes");
        Assert.False(McpServer.ReadCall(["crashes", "verdict", "1", "fixed"]), "a verdict writes");
        var head = new string('x', 150);
        var a = McpServer.Cut(head + " session A ends 12:51", head + " session A ends 12:52");
        var b = McpServer.Cut(head + " session A ends 12:52", head + " session A ends 12:51");
        Assert.True(a != b && a.Contains("12:51") && b.Contains("12:52"), $"+ and - differ: {a} | {b}");
    }

    /// <summary>B12 / B18 / B19: help by command, unknown actions listed at once, ignore list.</summary>
    [Test]
    public static void B12_B18_B19_help_unknown_actions_and_ignore_list()
    {
        var o = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try { Concord.Cli.Program.Dispatch(["help", "status"]); }
        finally { Console.SetOut(o); }
        var help = sw.ToString();
        Assert.False(help.Contains("mo2 begin") || help.Contains("decide auto"), "help status shows the status command only: " + help);
        Assert.Contains("also a subcommand", help, "and names the subcommands of that name");
        var e = Console.Error;
        var err = new StringWriter();
        Console.SetError(err);
        var sw2 = Stopwatch.StartNew();
        int code;
        try { code = Concord.Cli.Program.Dispatch(["map", "frobnicate", "--workspace", Temp("nows")]); }
        finally { Console.SetError(e); }
        Assert.True(code != 0 && err.ToString().Contains("use status | auto"), "an unknown action lists the actions: " + err);
        Assert.True(sw2.ElapsedMilliseconds < 3000, "before any loading");
        using var sb = new Sandbox();
        var (c2, t2) = sb.Run("ignore", "list");
        Assert.Equal(0, c2, "ignore list on the CLI: " + t2);
    }

    /// <summary>B13: an unknown mod name fails at once, with near names.</summary>
    [Test]
    public static void B13_unknown_mod_name_is_an_error()
    {
        using var sb = new Sandbox();
        var (code, text) = sb.Run("deadkeys", "No Such Mod");
        Assert.True(code != 0 && text.Contains("is not an enabled mod"), "deadkeys: " + text);
        Assert.False(File.Exists(sb.State("deadkeys-no-such-mod.md")), "no report written for it");
    }

    /// <summary>B14: a DLL SKSE finds no plugin exports in ("no version data") is a helper, not a failed plugin.</summary>
    [Test]
    public static void B14_helper_dll_is_not_a_failed_plugin()
    {
        var mg = Temp("mygames");
        Directory.CreateDirectory(Path.Combine(mg, "SKSE"));
        File.WriteAllText(Path.Combine(mg, "SKSE", "skse64.log"),
            "checking plugin a.dll\nchecking plugin msdia140.dll\nplugin a.dll (00000001 a 00000001) loaded correctly (handle 1)\nplugin msdia140.dll (00000000  00000000) no version data 0 (handle 0)\n");
        var g = GameLogs.Read(mg);
        Assert.Equal((1, 1, 0), (g.SkseChecked, g.SkseLoaded, g.SkseIssues.Count), "1 of 1 plugins loaded, no issue");
        Assert.Equal("msdia140.dll", g.SkseHelpers.Single(), "a helper");
    }

    /// <summary>SKSE 2.0.20 (game 1.5.97) names every DLL with its whole path, as in public logs of it.</summary>
    [Test]
    public static void SKSE_2_0_20_writes_whole_paths()
    {
        var mg = Temp("mygames");
        Directory.CreateDirectory(Path.Combine(mg, "SKSE"));
        const string dir = @"D:\SkyrimSE\Data\SKSE\Plugins\\";
        File.WriteAllText(Path.Combine(mg, "SKSE", "skse64.log"),
            "SKSE64 runtime: initialize (version = 2.0.20 01050610 01D834D7747AD1BF, os = 6.2 (9200))\n" +
            $"checking plugin {dir}ActorLimitFix.dll\nplugin {dir}ActorLimitFix.dll (00000001 ActorLimitFix 00000005) loaded correctly (handle 1)\n" +
            $"checking plugin {dir}CrashLogger.dll\nplugin {dir}CrashLogger.dll (00000001 CrashLogger 00000001) reported as incompatible during query (handle 0)\nplugin 4 allocated 64 bytes from branch pool\n");
        var g = GameLogs.Read(mg);
        Assert.Equal((2, 1, "CrashLogger.dll"), (g.SkseChecked, g.SkseLoaded, string.Join(",", g.SkseIssues.Select(i => i.Dll))), "one loaded, one not");
        Assert.Contains("reported as incompatible", g.SkseIssues.Single().Line, "with SKSE's reason");
    }

    /// <summary>The other result lines of SKSE 2.0.x, as public logs hold them: a helper library, a file Windows could not load,
    /// and a refusal without a handle number.</summary>
    [Test]
    public static void SKSE_2_0_says_helper_not_loadable_and_incompatible()
    {
        var mg = Temp("mygames");
        Directory.CreateDirectory(Path.Combine(mg, "SKSE"));
        const string dir = @"C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition\Data\SKSE\Plugins\\";
        var file = Path.Combine(mg, "SKSE", "skse64.log");
        File.WriteAllText(file, "SKSE64 runtime: initialize (version = 2.0.17 01050610 01D918DBD0865800, os = 6.2 (9200))\n" +
            $"checking plugin {dir}msdia140.dll\nplugin {dir}msdia140.dll does not appear to be an SKSE plugin\n" +
            $"checking plugin {dir}EngineFixes.dll\ncouldn't load plugin {dir}EngineFixes.dll (Error 1114)\n" +
            $"checking plugin {dir}PapyrusUtil.dll\nplugin {dir}PapyrusUtil.dll (00000001 papyrusutil plugin 00000002) reported as incompatible during query\n");
        var g = GameLogs.Read(mg);
        Assert.Equal("msdia140.dll", string.Join(",", g.SkseHelpers), "a helper is no failed plugin");
        Assert.Equal((2, 0, "EngineFixes.dll,PapyrusUtil.dll"), (g.SkseChecked, g.SkseLoaded, string.Join(",", g.SkseIssues.Select(i => i.Dll))), "two did not load");
        Assert.Contains("Error 1114", g.SkseIssues[0].Line, "with the reason");
        var said = Concord.Core.Deps.SkseDlls.ReadLog(file);
        Assert.Equal("does not appear to be an SKSE plugin|couldn't be loaded by Windows (error 1114)|reported as incompatible during query",
            string.Join("|", new[] { "msdia140.dll", "EngineFixes.dll", "PapyrusUtil.dll" }.Select(d => said.GetValueOrDefault(d))), "the plugin table reads the same lines");
        File.Move(file, Path.Combine(mg, "SKSE", "sksevr.log"));
        Assert.Equal(2, GameLogs.Read(mg).SkseChecked, "the log of VR");
    }

    /// <summary>Item 6: a crash a published fix is made for names that fix first; the stack frame is part of the match.</summary>
    [Test]
    public static void Known_fixes_match_location_and_stack()
    {
        var fixes = KnownFixes.Load();
        Assert.True(fixes.Any(f => f.Id == "door-path-null-cell" && f.Own), "the shipped file holds our own fixes");
        Assert.Equal("Door Path Null Cell Fix", KnownFixes.ForCrash(fixes, "SkyrimSE.exe+01B4D9F", () => "Skyrim SSE v1.7.104\n[ 3][P] TeleportDoorSearch::ExpandNode_4E4D59").Single().Name, "location + stack");
        Assert.Equal(0, KnownFixes.ForCrash(fixes, "SkyrimSE.exe+01B4D9F", () => "Skyrim SSE v1.7.104\nsome other stack").Count, "the same address on another stack is not it");
        Assert.Equal("Papyrus Long String Fix", KnownFixes.ForCrash(fixes, "SkyrimSE.exe+14AA7ED", () => "Skyrim SSE v1.7.104").Single().Name, "location and game version");
        Assert.Contains("by Concord's author", fixes.First(f => f.Own).Line, "our own say so plainly");
    }

    /// <summary>Item 4c: a pinned value that a tool rewrote is a drift; the same value is not; a lost key is gone.</summary>
    [Test]
    public static void Pins_report_drift()
    {
        var dir = Temp("pins");
        var file = Path.Combine(dir, "SettingsUser.json");
        File.WriteAllText(file, "{\"Lighting\": {\"preset\": \"warm\"}}");
        var f = new Concord.Core.Update.PinFile();
        var p = Concord.Core.Update.Pins.Add(f, file, "Lighting.preset", null, "decided 19 Dec");
        Assert.Equal("warm", p.Value, "the value now");
        Assert.Equal("same", Concord.Core.Update.Pins.Check(f).Single().State, "unchanged");
        File.WriteAllText(file, "{\"Lighting\": {\"preset\": \"orange\"}}");
        var s = Concord.Core.Update.Pins.Check(f).Single();
        Assert.Equal(("DRIFT", "orange"), (s.State, s.Now), "rewritten at launch");
        File.WriteAllText(file, "{}");
        Assert.Equal("gone", Concord.Core.Update.Pins.Check(f).Single().State, "the key is gone");
    }

    /// <summary>Item 4b / 4a: a save's header and plugin lists.</summary>
    [Test]
    public static void Save_header_and_plugin_lists_read()
    {
        var cp = System.Text.Encoding.Latin1;
        byte[] W(string t) { var b = cp.GetBytes(t); return [(byte)b.Length, 0, .. b]; }
        var body = new List<byte> { 78 };
        var plug = new List<byte> { 2 };
        plug.AddRange(W("Skyrim.esm")); plug.AddRange(W("Faction Fixes Patch USMP.esp"));
        plug.AddRange(BitConverter.GetBytes((ushort)1)); plug.AddRange(W("Light.esl"));
        body.AddRange(BitConverter.GetBytes(plug.Count)); body.AddRange(plug);
        var (list, light) = SaveList.PluginLists(body.ToArray(), cp.GetString);
        Assert.Equal("Skyrim.esm|Faction Fixes Patch USMP.esp", string.Join("|", list), "plugins");
        Assert.Equal("Light.esl", light.Single(), "light plugins");
        var dir = Temp("saves");
        var head = new List<byte>();
        head.AddRange(BitConverter.GetBytes(12u)); head.AddRange(BitConverter.GetBytes(72u)); head.AddRange(W("Aida"));
        head.AddRange(BitConverter.GetBytes(1u)); head.AddRange(W("The Bannered Mare")); head.AddRange(W("001.03.28"));
        var ess = new List<byte>(cp.GetBytes("TESV_SAVEGAME"));
        ess.AddRange(BitConverter.GetBytes((uint)head.Count)); ess.AddRange(head); ess.AddRange(new byte[64]);
        File.WriteAllBytes(Path.Combine(dir, "Save72.ess"), ess.ToArray());
        var r = SaveList.List(dir, 5, []).Single();
        Assert.Equal((72, "Aida", 1, "The Bannered Mare", "001.03.28"), (r.Number, r.Character, r.Level, r.Location, r.GameTime), "the Load menu's fields");
    }

    /// <summary>Item 4d: watch lines come out of the session's logs, newest kept.</summary>
    [Test]
    public static void Session_watch_lines_are_found()
    {
        var skse = Temp("skse");
        File.WriteAllText(Path.Combine(skse, "Fix.log"), "a\napplied: ID 1 +0x2\nb\nsave load finished: fixed 1 long strings\n");
        var rules = new SessionRules { Watch = [new SessionRules.WatchLine { Label = "fix", Pattern = "applied|finished", Log = "^Fix\\.log$", Keep = 1 }] };
        foreach (var w in rules.Watch) { w.Rx = new Regex(w.Pattern); w.LogRx = new Regex(w.Log!); }
        var found = SessionReport.Watched(skse, null, DateTime.Now.AddHours(-1), DateTime.Now, rules);
        Assert.Equal("fix: save load finished: fixed 1 long strings [Fix.log]", found.Single(), "the newest one");
    }
}
