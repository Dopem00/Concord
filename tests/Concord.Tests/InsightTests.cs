using System.Text;
using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Deps;
using Concord.Core.HouseCarl;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The second new-tool batch (lane concordb2, 18 Dec): settings find / set, refs, deadkeys, which --conflicts,
/// SkyrimDiag reports, MCP annotations + freshness stamps, and the update fixes of concordtest1218b #11-#14.</summary>
public static class InsightTests
{
    // ---------------------------------------------------------------- a plugin with GMST / GLOB records

    private static byte[] Sub(string type, byte[] data)
    {
        var b = new byte[6 + data.Length];
        Encoding.ASCII.GetBytes(type).CopyTo(b, 0);
        BitConverter.GetBytes((ushort)data.Length).CopyTo(b, 4);
        data.CopyTo(b, 6);
        return b;
    }

    private static byte[] Rec(string type, uint id, params byte[][] subs)
    {
        var data = subs.SelectMany(x => x).ToArray();
        var h = new byte[24];
        Encoding.ASCII.GetBytes(type).CopyTo(h, 0);
        BitConverter.GetBytes((uint)data.Length).CopyTo(h, 4);
        BitConverter.GetBytes(id).CopyTo(h, 12);
        BitConverter.GetBytes((ushort)44).CopyTo(h, 20);
        return [.. h, .. data];
    }

    private static byte[] Group(string label, params byte[][] records)
    {
        var body = records.SelectMany(x => x).ToArray();
        var h = new byte[24];
        Encoding.ASCII.GetBytes("GRUP").CopyTo(h, 0);
        BitConverter.GetBytes((uint)(24 + body.Length)).CopyTo(h, 4);
        Encoding.ASCII.GetBytes(label).CopyTo(h, 8);
        return [.. h, .. body];
    }

    private static byte[] Z(string s) => [.. Encoding.ASCII.GetBytes(s), 0];

    /// <summary>A plugin with one GMST float, one GLOB float and a KYWD group in between (skipped by its size).</summary>
    public static byte[] Plugin(float gmst, float glob)
    {
        var tes4 = Rec("TES4", 0, Sub("HEDR", [.. BitConverter.GetBytes(1.7f), .. BitConverter.GetBytes(2), .. BitConverter.GetBytes(0x800u)]));
        return [.. tes4,
            .. Group("GMST", Rec("GMST", 0x123, Sub("EDID", Z("fTestValue")), Sub("DATA", BitConverter.GetBytes(gmst)))),
            .. Group("KYWD", Rec("KYWD", 0x801, Sub("EDID", Z("SomeKeyword")))),
            .. Group("GLOB", Rec("GLOB", 0x802, Sub("EDID", Z("TestGlobal")), Sub("FNAM", [(byte)'f']), Sub("FLTV", BitConverter.GetBytes(glob))))];
    }

    private static readonly Dictionary<string, string> Mods = new()
    {
        // a later copy of Config Mod's INI (the extra mods sit above Config Mod in the modlist: they win)
        ["mods/Zed Patch/SKSE/Plugins/ConfigMod.ini"] = "[General]\n; turns the feature on\nbEnabled=1\nfChance=50.0\n",
        ["mods/Helper Mod/MCM/Config/HelperMod/config.json"] =
            "{\"modName\":\"HelperMod\",\"displayName\":\"Helper Mod\",\"pages\":[{\"pageDisplayName\":\"Main\",\"content\":[" +
            "{\"id\":\"fSpeed:General\",\"text\":\"Speed\",\"type\":\"slider\",\"valueOptions\":{\"min\":0,\"max\":10,\"step\":1}}]}]}",
        ["mods/Helper Mod/MCM/Config/HelperMod/settings.ini"] = "[General]\nfSpeed=5\n",
        ["mods/Store Mod/SKSE/Plugins/StorageUtilData/StoreMod/settings.json"] =
            "{\"int\": {\"store.alpha\": 3, \"Welcome\": 1, \"store.dead\": 0, \"fSpeed\": 2}, \"float\": {\"store.dllkey\": 1.5}}",
        ["mods/Store Mod/SKSE/Plugins/StoreMod.dll"] = "MZ fake image ... store.dllkey ... end",
    };

    private static Sandbox Box()
    {
        var s = new Sandbox(Mods);
        s.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        s.Write("profiles/Test/Skyrim.ini", "[Display]\nfTestIni=1.5\n");
        s.Write("profiles/Test/SkyrimCustom.ini", "[Display]\nfTestIni=2.5\n");
        File.WriteAllBytes(Path.Combine(s.Root, "mods", "Config Mod", "Base.esp"), Plugin(1f, 10f));
        File.WriteAllBytes(Path.Combine(s.Root, "mods", "Zed Patch", "Patch.esp"), Plugin(2f, 20f));
        s.Write("profiles/Test/plugins.txt", "*Base.esp\n*Patch.esp\n");
        s.Write("profiles/Test/loadorder.txt", "Base.esp\nPatch.esp\n");
        return s;
    }

    private static SettingsFindResult Find(Sandbox s, string q, bool exact = false, string? source = null) =>
        SettingsFind.Find(Workspace.Open(s.Ws), new Instance(s.Root), q, exact, source);

    // ---------------------------------------------------------------- 1. settings find / set

    [Test]
    public static void Score_reads_every_way_of_writing_a_key()
    {
        Assert.Equal(0, SettingsFind.Score("General.fChance", "General.fChance", false), "the whole id");
        Assert.Equal(0, SettingsFind.Score("General.fChance", "[General] fChance", false), "[Section] Key");
        Assert.Equal(0, SettingsFind.Score("fSpeed:General", "General.fSpeed", true), "MCM Helper key:Section as Section.Key");
        Assert.Equal(1, SettingsFind.Score("General.fChance", "fchance", true), "the key without its section");
        Assert.Equal(2, SettingsFind.Score("General.fChanceMax", "chance", false), "a part, not exact");
        Assert.Equal(-1, SettingsFind.Score("General.fChanceMax", "fChance", true), "exact: no partial match");
    }

    [Test]
    public static void Gmst_and_glob_are_read_by_group_and_the_last_plugin_wins()
    {
        var forms = Concord.Core.Formats.EspGameForms.Read(WriteTemp(Plugin(76f, 3f)));
        Assert.Equal("gmst fTestValue 76|glob TestGlobal 3", string.Join("|", forms.Select(f => $"{f.Kind} {f.EditorId} {f.Value}")), "both, the KYWD group skipped");
        using var s = Box();
        var r = Find(s, "fTestValue");
        var m = r.Matches.Single(x => x.Source == "gmst");
        Assert.Equal("2", m.Effective, "Patch.esp loads last");
        Assert.Equal("Patch.esp", m.From, "the winner");
        Assert.Equal("1", m.Default, "the first plugin's value");
        Assert.Equal(2, m.Copies.Count, "both plugins");
        Assert.True(m.Copies[^1].Wins && !m.Copies[0].Wins, "only the last copy wins");
        Assert.Equal("20", Find(s, "TestGlobal", source: "glob").Matches.Single().Effective, "the global too");
    }

    private static string WriteTemp(byte[] b)
    {
        var f = Path.Combine(Path.GetTempPath(), $"concord-gmst-{Guid.NewGuid():N}.esp");
        File.WriteAllBytes(f, b);
        return f;
    }

    [Test]
    public static void Find_gives_the_effective_value_and_the_winning_file_in_every_source()
    {
        using var s = Box();
        var cfg = Find(s, "fChance").Matches.Single(x => x.Source == "config");
        Assert.Equal("50.0", cfg.Effective, "Zed Patch's copy wins");
        Assert.Contains("Zed Patch", cfg.From ?? "", "named");
        Assert.Equal(2, cfg.Copies.Count, "both copies listed");
        Assert.Equal("25.0", cfg.Copies[0].Value, "the losing copy's own value");

        s.Write("overwrite/MCM/Settings/HelperMod.ini", "[General]\nfSpeed=7\n");
        var mcm = Find(s, "fSpeed", source: "mcmhelper").Matches.Single();
        Assert.Equal("7", mcm.Effective, "the user's MCM\\Settings value (overwrite) over the default");
        Assert.Equal("5", mcm.Default, "the shipped default");
        Assert.Equal("mcm/settings/helpermod.ini", mcm.Target, "set would stage the user file");

        var store = Find(s, "store.alpha", exact: true).Matches.Single(x => x.Source == "storageutil");
        Assert.Equal("3", store.Effective, "found without its JsonUtil type group");

        var ini = Find(s, "fTestIni").Matches.Single(x => x.Source == "gameini");
        Assert.Equal("2.5", ini.Effective, "SkyrimCustom.ini over Skyrim.ini");
        Assert.Equal("SkyrimCustom.ini", ini.From, "the winning layer");

        var (code, text) = s.Run("settings", "find", "fChance");
        Assert.Equal(0, code, text);
        Assert.Contains("find-fchance.md", text, "the file pointer");
        Assert.Contains("to change it, its name is config:skse/plugins/configmod.ini#", text, "the whole id 'change' asks for");
        Assert.False(text.Contains("engine default"), "nothing about game settings beside a hit in a file: " + text);
    }

    [Test]
    public static void Answers_an_ai_app_can_go_on_with()
    {
        using var s = Box();
        var (_, text) = s.Run("which", "configmod.ini");
        Assert.Contains("Give the path with its folders: skse/plugins/configmod.ini", text, "a bare name");
        Assert.Contains("nor in a folder of it", s.Run("which", "nosuch.ini").Item2, "a name nothing has");
        Assert.Contains("no mod, archive or the game provides it", s.Run("which", "meshes/nosuch.nif").Item2, "a whole path");
        int code;
        (code, text) = s.Run("ledger", "since", "yesterday");
        Assert.Equal(0, code, text);
        Assert.Contains("The ledger has only what Concord wrote", text, "an empty ledger is no proof that nothing changed");
        var calls = Concord.Cli.McpServer.Calls("error: no setting 'fHarvestChance' in this list ('concord settings page' names each one; after a mod changed, run 'concord sheet' first)");
        Assert.Equal("error: 'fHarvestChance' is no setting id. concord_look action=sheet mods=[MOD] shows them (config:FILE#Section.Key)", calls, "change");
        Assert.Equal("error: no workspace: concord_workspace action=init instance=FOLDER", Concord.Cli.McpServer.Calls("error: no workspace: run 'concord init --instance DIR' first"), "init");
        Assert.Equal("error: first run concord_look action=sheet", Concord.Cli.McpServer.Calls("error: no sheets - run 'concord sheet' first"), "sheet");
        var own = new System.Text.Json.Nodes.JsonObject { ["action"] = "change", ["name"] = "config:a.ini#A.b", ["value"] = "4", ["apply"] = true };
        Assert.Contains("in Concord's own mod 'Concord - Settings', which the user then turns on in MO2", Concord.Cli.McpServer.OutsideWrite("settings", own) ?? "", "the question names the true place");
    }

    [Test]
    public static void Set_stages_a_patch_mod_and_never_writes_the_live_file()
    {
        using var s = Box();
        var live = Path.Combine(s.Root, "mods", "Zed Patch", "SKSE", "Plugins", "ConfigMod.ini");
        var before = File.ReadAllText(live);
        var (code, text) = s.Run("settings", "set", "General.fChance", "75.0", "--source", "config");
        Assert.Equal(0, code, text);
        Assert.Equal(before, File.ReadAllText(live), "the live file is untouched");
        var folder = Path.Combine(s.Ws, "staging", "settings-set", SettingsStage.DefaultFolder);
        var staged = File.ReadAllText(Path.Combine(folder, "skse", "plugins", "configmod.ini"));
        Assert.Contains("fChance=75.0", staged, "the staged copy holds the new value");
        Assert.Contains("bEnabled=1", staged, "and every other key");
        Assert.True(File.Exists(Path.Combine(folder, "meta.ini")), "an MO2 mod folder");
        var changes = File.ReadAllText(Path.Combine(folder, "CHANGES.md"));
        Assert.Contains("-fChance=50.0", changes, "the diff: before");
        Assert.Contains("+fChance=75.0", changes, "the diff: after");

        // MCM Helper: the user file holds only changed keys - the section and key are added
        (code, text) = s.Run("settings", "set", "fSpeed", "9", "--source", "mcmhelper");
        Assert.Equal(0, code, text);
        Assert.Contains("fSpeed=9", File.ReadAllText(Path.Combine(folder, "mcm", "settings", "helpermod.ini")), "the user file is staged");

        // two settings of that name: refused with the list
        (code, text) = s.Run("settings", "set", "fChance", "1");
        Assert.Equal(0, code, "fChance alone is one config setting (the only exact one)");
        (code, text) = s.Run("settings", "set", "fTestValue", "3");
        Assert.Equal(0, code, text);
        Assert.True(Directory.GetFiles(Path.Combine(folder, "record-specs")).Length == 1, "a GMST gets a record spec, no plugin");
    }

    [Test]
    public static void Set_refuses_a_skyui_option_and_an_unknown_name()
    {
        using var s = Box();
        var (code, text) = s.Run("settings", "set", "NoSuchSettingAnywhere", "1");
        Assert.Equal(1, code, "nothing named so");
        Assert.Contains("settings find", text, "points at find");
        var m = new SettingMatch("skyui", "x", "Mod", null, null, null, [], null, "S", "mcm", "x", 0);
        try
        {
            SettingsStage.Set(Workspace.Open(s.Ws), new Instance(s.Root), m, "1");
            Assert.True(false, "a SkyUI option must be refused");
        }
        catch (InvalidOperationException e) { Assert.Contains("save", e.Message, "its value lives in the save"); }
    }

    // ---------------------------------------------------------------- 2. refs

    [Test]
    public static void Refs_finds_the_scripts_that_extend_name_or_carry_a_name()
    {
        using var s = Box();
        foreach (var f in new[] { "ConcordTestMenu.pex", "SKI_ConfigBase.pex" })
        {
            Directory.CreateDirectory(Path.Combine(s.Root, "mods", "Helper Mod", "Scripts"));
            File.Copy(Path.Combine(Fixtures.Dir, f), Path.Combine(s.Root, "mods", "Helper Mod", "Scripts", f));
        }
        s.Write("mods/Helper Mod/HelperMod_DISTR.ini", "Keyword = ConcordTestKeyword|ActorTypeNPC\n");
        var (code, text) = s.Run("extract");
        Assert.Equal(0, code, text);
        var r = Refs.Find(Workspace.Open(s.Ws), new Instance(s.Root), "SKI_ConfigBase");
        Assert.True(r.Hits.Any(h => h.Kind == "extends" && h.Who.Equals("ConcordTestMenu", StringComparison.OrdinalIgnoreCase)), "the child script");
        r = Refs.Find(Workspace.Open(s.Ws), new Instance(s.Root), "Debug info", "key");
        Assert.True(r.Hits.Any(h => h.Kind == "names" && h.Who.Equals("ConcordTestMenu", StringComparison.OrdinalIgnoreCase)), "the script holding the text");
        r = Refs.Find(Workspace.Open(s.Ws), new Instance(s.Root), "ConcordTestKeyword");
        Assert.True(r.Hits.Any(h => h.Kind == "distributor" && h.Layer == "Helper Mod"), "the distributor line");
        (code, text) = s.Run("refs", "fChance");
        Assert.Equal(0, code, text);
        Assert.Contains("config", text, "the config files that hold the key");
        // people say a mod's name, and 0 would read as "nobody needs it" (an AI app told so, 25 Dec)
        (code, text) = s.Run("refs", "Helper Mod");
        Assert.Contains("That is the name of a mod without a plugin. 0 does not mean that nobody uses its files.", text, "a mod without a plugin");
        s.Write("mods/Helper Mod/Helper.esp", "TES4");
        s.Write("mods/Helper Mod/Readme.txt", "x");
        (code, text) = s.Run("refs", "helper mod");
        Assert.Contains("That is the name of a mod. 0 does not mean that nobody needs it: ask for its plugins (Helper.esp).", text, "names its plugins");
        (code, text) = s.Run("refs", "NobodyKnowsThis");
        Assert.False(text.Contains("the name of a mod"), text);
    }

    // ---------------------------------------------------------------- 3. deadkeys

    [Test]
    public static void Deadkeys_sorts_keys_into_read_menu_and_dead()
    {
        using var s = Box();
        Directory.CreateDirectory(Path.Combine(s.Root, "mods", "Helper Mod", "Scripts"));
        File.Copy(Path.Combine(Fixtures.Dir, "ConcordTestMenu.pex"), Path.Combine(s.Root, "mods", "Helper Mod", "Scripts", "ConcordTestMenu.pex"));
        Assert.Equal(0, s.Run("extract").Code, "extract");
        var r = DeadKeys.Run(Workspace.Open(s.Ws), new Instance(s.Root), ["Store Mod"], configs: false, allJson: false);
        string Status(string k) => r.Rows.Single(x => x.Key == k).Status;
        Assert.Equal("read", Status("Welcome"), "a script names it");
        Assert.Equal("read", Status("store.dllkey"), "the mod's DLL names it");
        Assert.Equal("dead", Status("store.dead"), "nothing names it");
        Assert.Equal("dead", Status("store.alpha"), "nothing names it either");
        Assert.Equal("store.alpha", DeadKeys.ReadKey("int.store.alpha"), "the type group is not part of the key");
        Assert.Equal("a.b", DeadKeys.ReadKey("a.b"), "no type group: the whole key");
        var (code, text) = s.Run("deadkeys", "Store Mod");
        Assert.Equal(0, code, text);
        Assert.Contains("dead", text, "the summary");
    }

    [Test]
    public static void Deadkeys_calls_a_key_only_a_menu_names_menu()
    {
        using var s = Box();
        var r = DeadKeys.Run(Workspace.Open(s.Ws), new Instance(s.Root), ["Store Mod", "Helper Mod"], configs: false, allJson: false);
        Assert.Equal("menu", r.Rows.Single(x => x.Key == "fSpeed").Status, "the MCM option names it, nothing acts on it");
    }

    // ---------------------------------------------------------------- 4. which --conflicts

    [Test]
    public static void Conflicts_leave_out_identical_copies()
    {
        using var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Copy A/Interface/same.txt"] = "the same bytes",
            ["mods/Copy B/Interface/same.txt"] = "the same bytes",
            ["mods/Copy A/Interface/diff.txt"] = "one",
            ["mods/Copy B/Interface/diff.txt"] = "two!",
            ["mods/Copy A/Interface/sizeeq.txt"] = "aaaa",
            ["mods/Copy B/Interface/sizeeq.txt"] = "bbbb",
        });
        var ws = Workspace.Open(s.Ws);
        var v = VirtualData.Build(ws.OpenProfile(new Instance(s.Root)));
        var r = Conflicts.Find(ws, v, "interface/", null);
        Assert.Equal(3, r.Paths, "three shared paths");
        Assert.Equal(1, r.Identical, "same.txt is no conflict");
        Assert.Equal("interface/diff.txt|interface/sizeeq.txt", string.Join("|", r.Rows.Where(x => x.Real).Select(x => x.Path)), "the two that differ (by size; by hash)");
        Assert.Equal(2, r.Pairs["Copy A > Copy B"], "Copy A wins both");
        var (code, text) = s.Run("which", "--conflicts", "--under", "interface");
        Assert.Equal(0, code, text);
        Assert.Contains("1 identical", text, "the summary");
    }

    // ---------------------------------------------------------------- 5. SkyrimDiag / BlackBox reports

    [Test]
    public static void SkyrimDiag_and_blackbox_reports_are_read_newest_first()
    {
        var dir = Directory.CreateTempSubdirectory("concord-diag-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "SkyrimDiag_Hang_20261128_024252_745_SkyrimDiagSummary.json"),
                "{\"actionable_candidates\":[{\"confidence\":\"Medium\",\"display_name\":\"PrismaUI.dll\"},{\"confidence\":\"Low\",\"display_name\":\"Magelight.dll\"}]," +
                "\"analysis\":{\"is_hang_like\":true}}");
            File.WriteAllText(Path.Combine(dir, "SkyrimDiag_Hang_20261128_024252_745_SkyrimDiagReport.txt"),
                "SkyrimDiag Report\nQuick answer\n  The game froze. Suspected mod: PrismaUI.dll — possible\n\nDetails\n" +
                "Summary: Hang detected. Open at the time: Main Menu. Candidate: PrismaUI.dll\nCrashBucketKey: HANG1-e3fd\n");
            var sub = Directory.CreateDirectory(Path.Combine(dir, "hang_1218_2352")).FullName;
            File.WriteAllText(Path.Combine(sub, "Hang_2026-12-17_23-52-35.txt"),
                "BlackBox hang report\n\nMain thread stopped for 20 s in game\nLocation: ???\nSignature: Waiting at ID 35409\n\n" +
                "VERDICT: Waiting for something that never happens\nSuspects (mods on the chain): SSEDisplayTweaks.dll, CrowdEngine.dll\n");
            File.WriteAllText(Path.Combine(dir, "Hang_2026-12-18_10-00-00.txt"), "Main thread stopped for 4 s in game\nSignature: short\n");
            var r = SkyrimDiag.Read([dir]);
            Assert.Equal("BlackBox stall|BlackBox hang|SkyrimDiag hang", string.Join("|", r.Select(x => $"{x.Tool} {x.Kind}")), "newest first; 4 s is a stall");
            var diag = r[^1];
            Assert.Equal("PrismaUI.dll (Medium)|Magelight.dll (Low)", string.Join("|", diag.Suspects), "the candidates");
            Assert.Contains("PrismaUI.dll", diag.Verdict ?? "", "the quick answer");
            Assert.Equal("HANG1-e3fd", diag.Bucket, "the bucket");
            Assert.Equal("Main Menu", diag.Where, "where");
            Assert.Equal("SSEDisplayTweaks.dll|CrowdEngine.dll", string.Join("|", r[1].Suspects), "BlackBox suspects, one folder down");
            Assert.Equal(1, SkyrimDiag.Read([dir], since: new DateTime(2026, 12, 18)).Count, "since");

            // The Watcher: an independent capture with verdict.txt, a recovered stall with stacks.txt
            var cap = Directory.CreateDirectory(Path.Combine(dir, "independent_emergency_20261218_165915_934_1")).FullName;
            File.WriteAllText(Path.Combine(cap, "verdict.txt"), "=====\nVERDICT: Freeze of an unrecognized kind\n=====\nCapture reason: the game stopped drawing frames\n" +
                                                                "Mod DLLs on the stuck thread's call chain: DebugMenu.dll; OverlayFix.dll;\n\nSIGNATURE: unknown | ID 35409 < OverlayFix.dll\n");
            var stall = Directory.CreateDirectory(Path.Combine(dir, "stall_20261218_170022_1")).FullName;
            File.WriteAllText(Path.Combine(stall, "stacks.txt"), "The Watcher version 13 stall capture #1\nReason: independent capture completed\n" +
                                                                 "RECOVERED: the game was running again\nContext: cell 0001605E 'The Bannered Mare' (interior)\n");
            var w = SkyrimDiag.Read([dir], since: new DateTime(2026, 12, 18, 12, 0, 0));
            // the stall report is the capture's supplemental report (67 s later): one freeze, one row, the capture leading
            Assert.Equal("TheWatcher hang", string.Join("|", w.Select(x => $"{x.Tool} {x.Kind}")), "both Watcher folders, one event");
            Assert.Equal("DebugMenu.dll|OverlayFix.dll", string.Join("|", w[0].Suspects), "the DLLs on the stuck chain");
            Assert.Contains("unrecognized kind (the game stopped drawing frames)", w[0].Verdict ?? "", "verdict + reason");
            Assert.Equal("unknown | ID 35409 < OverlayFix.dll", w[0].Bucket, "the signature groups repeats");
            Assert.Equal("The Bannered Mare", w[0].Where, "the stall's cell fills in where");
            Assert.Equal("TheWatcher stall (stall_20261218_170022_1)", string.Join("|", w[0].Also ?? []), "the stall report named with it");
            // an older stall report alone still reads (version 13 format)
            Assert.Contains("recovered stall", SkyrimDiag.Read([dir], since: new DateTime(2026, 12, 18, 17, 0, 0)).Single().Verdict ?? "", "a recovered stall says so");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Crashes_report_carries_the_recorder_section()
    {
        using var s = new Sandbox();
        var dir = Path.Combine(s.Root, "diag");
        s.Write("diag/Hang_2026-12-17_23-52-35.txt", "Main thread stopped for 20 s in game\nVERDICT: a lost event\nSuspects: A.dll\n");
        Directory.CreateDirectory(Path.Combine(s.MyGames, "SKSE"));
        var (code, text) = s.Run("crashes", "--dir", Path.Combine(s.MyGames, "SKSE"), "--diag", dir);
        Assert.Equal(0, code, text);
        Assert.Contains("1 event(s)", text, "the recorder line");
        Assert.Contains("a lost event", File.ReadAllText(s.State("crashes.md")), "the section in crashes.md");
    }

    [Test]
    public static void Session_window_takes_only_its_recorder_reports()
    {
        var dir = Directory.CreateTempSubdirectory("concord-diagwin-").FullName;
        var (o, e) = (Console.Out, Console.Error);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Hang_2026-12-18_10-00-00.txt"), "Main thread stopped for 20 s in game\nVERDICT: inside the window\n");
            File.WriteAllText(Path.Combine(dir, "Hang_2026-12-18_17-00-00.txt"), "Main thread stopped for 20 s in game\nVERDICT: after the session\n");
            Console.SetOut(TextWriter.Null);
            var md = Concord.Cli.Program.DiagBlock(new Dictionary<string, string> { ["diag"] = dir },
                new DateTime(2026, 12, 18, 9, 0, 0), new DateTime(2026, 12, 18, 12, 0, 0)) ?? "";
            Assert.Contains("inside the window", md, "the session's own hang");
            Assert.False(md.Contains("after the session"), "a later hang is another session's");
            var none = Path.Combine(dir, "BlackBox");
            Directory.CreateDirectory(none);
            Assert.Equal(0, Concord.Cli.Program.DiagDirs(new Dictionary<string, string> { ["diag"] = none }).Count(d => d != none),
                "an explicit --diag folder is read as given");
        }
        finally
        {
            Console.SetOut(o);
            Console.SetError(e);
            Directory.Delete(dir, true);
        }
    }

    // ---------------------------------------------------------------- 6. annotations + freshness

    [Test]
    public static void Every_mcp_tool_has_annotations_and_the_writers_are_not_read_only()
    {
        var missing = McpServer.Tools.Select(t => t.Name).Where(n => !McpAnnotations.ByTool.ContainsKey(n)).ToList();
        Assert.True(missing.Count == 0, $"tools without annotations: {string.Join(", ", missing)}");
        Assert.True(McpAnnotations.For("concord_deliver")["destructiveHint"]!.GetValue<bool>(), "deliver installs into MO2");
        Assert.False(McpAnnotations.For("concord_deliver")["readOnlyHint"]!.GetValue<bool>(), "deliver writes");
        Assert.True(McpAnnotations.For("concord_refs")["readOnlyHint"]!.GetValue<bool>(), "refs only reads");
        Assert.True(McpAnnotations.For("concord_nexus")["openWorldHint"]!.GetValue<bool>(), "nexus is online");
        Assert.False(McpAnnotations.For("concord_unknown")["readOnlyHint"]!.GetValue<bool>(), "an unlisted tool is not called read-only");
        foreach (var t in new[] { "concord_settings", "concord_refs", "concord_deadkeys" })
            Assert.True(McpServer.Tools.Any(x => x.Name == t), $"{t} is served");
    }

    [Test]
    public static void Freshness_stamp_names_the_steps_and_the_files_an_answer_points_at()
    {
        using var s = new Sandbox();
        var now = DateTime.Now;
        var file = s.State("crashes.md");
        File.WriteAllText(file, "x");
        File.SetLastWriteTime(file, now.AddDays(-3));
        var stamp = Freshness.Stamp(s.Ws, $"done\n-> {file}\nalso state\\crashes.md", pinned: true, now: now)!;
        Assert.Contains("(pinned)", stamp, "the pin");
        Assert.Contains($"inventory {Freshness.When(File.GetLastWriteTime(s.State("inventory.json")), now)}", stamp, "the step time");
        Assert.Contains("records not run", stamp, "records never ran here");
        Assert.Contains($"state\\crashes.md {now.AddDays(-3):yyyy-MM-dd HH:mm}", stamp, "the named file, once, with its date");
        Assert.Equal(1, stamp.Split("crashes.md").Length - 1, "named once");
        Assert.Null(Freshness.Stamp(Path.Combine(s.Root, "none"), "x"), "no workspace, no stamp");
        Assert.Equal("yesterday 10:00", Freshness.When(now.Date.AddDays(-1).AddHours(10), now), "yesterday");
    }

    // ---------------------------------------------------------------- 7. update fixes (#11-#14)

    [Test]
    public static void HouseCarl_binding_refuses_another_instance_or_profile()
    {
        const string status = "load order status — profile 'Main Profile'\nserver:   2.2.3+c1dfa1e\ninstance: C:\\Users\\x\\AppData\\Local\\ModOrganizer\\Skyrim Special Edition\nmods: 1\n";
        Assert.Equal("Main Profile", HouseCarlClient.StatusProfile(status), "the profile");
        Assert.Null(HouseCarlClient.BindingProblem(status, @"C:\Users\x\AppData\Local\ModOrganizer\Skyrim Special Edition\", "main profile"), "the same instance and profile");
        Assert.Contains("another list", HouseCarlClient.BindingProblem(status, @"C:\sandbox\inst", "Main Profile") ?? "", "another instance (finding 11)");
        Assert.Contains("select 'Main'", HouseCarlClient.BindingProblem(status, @"C:\Users\x\AppData\Local\ModOrganizer\Skyrim Special Edition", "Main") ?? "", "another profile");
        Assert.Null(HouseCarlClient.BindingProblem("load order status (old build)\n", @"C:\sandbox", "Main"), "an older houseCARL that names neither passes");
    }

    private static string Report(string text) =>
        File.ReadAllText(text.Split('\n').Select(l => l.Trim()).Last(l => l.StartsWith("-> ") && l.EndsWith("UPDATE.md"))[3..]);

    [Test]
    public static void Update_lists_version_only_changes_plugins_and_distributors_and_accept_keeps_sheets()
    {
        using var s = new Sandbox(new Dictionary<string, string> { ["mods/Dist Mod/Dist_DISTR.ini"] = "Keyword = A|ActorTypeNPC|NONE|NONE|50\n" });
        var before = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", Path.Combine(s.Root, "no-housecarl.exe"));
        try
        {
            s.FakeRecords();
            s.Write("mods/Config Mod/meta.ini", "[General]\nversion=6.12\n");
            Assert.Equal(0, s.Run("inventory").Code, "the inventory reads the version");
            // #13: the first accept on a workspace where 'concord sheet' never ran
            Assert.False(Directory.Exists(s.State("sheets")) && Directory.GetFiles(s.State("sheets")).Length > 0, "no sheets yet");
            var (code, text) = s.Run("update", "accept");
            Assert.Equal(0, code, text);
            Assert.True(Directory.GetFiles(Path.Combine(s.Ws, "baseline", "sheets")).Length > 0, "accept made the sheets first; the baseline keeps them");

            // #12 version only; #14 a plugin added, a distributor line count changed; #13 one setting changed
            s.Write("mods/Config Mod/meta.ini", "[General]\nversion=6.13\n");
            File.WriteAllBytes(Path.Combine(s.Root, "mods", "Dll Mod", "Added.esp"), Plugin(1f, 1f));
            s.Write("mods/Dist Mod/Dist_DISTR.ini", "Keyword = A|ActorTypeNPC|NONE|NONE|25\nKeyword = B|ActorTypeNPC\n");
            (code, text) = s.Run("update", "status");
            Assert.True(code is 0 or 2, text);
            Assert.Contains("1 version-only", text, "the version-only change is counted (finding 12)");
            var md = Report(text);
            Assert.Contains("version changed (files the same) (1): Config Mod 6.12 -> 6.13", md, "listed with its versions");
            Assert.Contains("plugins added (1): Added.esp", md, "the new plugin (finding 14)");
            Assert.Contains("Dist_DISTR.ini: 1 -> 2 lines", md, "the distributor file (finding 14)");
            Assert.Contains("then concord records", md, "a plugin added means records must be read again");
            Assert.False(md.Contains("new settings ("), "no false 'new settings' after an accept without sheets (finding 13)");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", before); }
    }

    [Test]
    public static void Update_says_so_when_the_baseline_had_no_sheets()
    {
        using var s = new Sandbox();
        var before = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL");
        Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", Path.Combine(s.Root, "no-housecarl.exe"));
        try
        {
            s.FakeRecords();
            Assert.Equal(0, s.Run("update", "accept").Code, "accept");
            // an old baseline (taken before this fix): no sheets in it
            foreach (var f in Directory.GetFiles(Path.Combine(s.Ws, "baseline", "sheets"))) File.Delete(f);
            s.Write("mods/Config Mod/SKSE/Plugins/ConfigMod.ini", "[General]\n; turns the feature on\nbEnabled=1\nfChance=25.0\nfNew=2.0\n");
            var (code, text) = s.Run("update", "status");
            Assert.True(code is 0 or 2, text);
            var md = Report(text);
            Assert.Contains("baseline has no settings sheets", md, "said, not 'new settings'");
            Assert.False(md.Contains("new settings ("), "no false new settings");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", before); }
    }

    /// <summary>Writer audit 22 Dec: the staged copy keeps the encoding of the live file, also on a second change; new letters an
    /// old code page file cannot take are refused.</summary>
    [Test]
    public static void Set_keeps_the_encoding_of_the_file()
    {
        using var s = Box();
        var live = Path.Combine(s.Root, "mods", "Zed Patch", "SKSE", "Plugins", "ConfigMod.ini");
        var staged = Path.Combine(s.Ws, "staging", "settings-set", SettingsStage.DefaultFolder, "skse", "plugins", "configmod.ini");
        var old = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(live)) + "; café\n";
        File.WriteAllBytes(live, System.Text.Encoding.Latin1.GetBytes(old));
        foreach (var value in new[] { "75.0", "80.0" })
        {
            var (code, text) = s.Run("settings", "set", "General.fChance", value, "--source", "config");
            Assert.Equal(0, code, text);
            Assert.Equal(old.Replace("fChance=50.0", "fChance=" + value), System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(staged)), "only the value differs: " + value);
        }
        var (no, why) = s.Run("settings", "set", "General.fChance", "ł", "--source", "config");
        Assert.True(no != 0, "refused: " + why);
        Assert.Contains("old code page", why, "says why");
    }

    /// <summary>Writer audit 22 Dec: patch-test never writes its input, and its copy keeps the encoding.</summary>
    [Test]
    public static void Patch_test_never_writes_the_original()
    {
        using var s = Box();
        s.Write("lab/a.ini", "");
        var (file, copy) = (Path.Combine(s.Root, "lab", "a.ini"), Path.Combine(s.Root, "lab", "b.ini"));
        byte[] before = [.. "[A]\r\n; caf"u8, 0xE9, .. "\r\nk=1\r\n"u8];
        File.WriteAllBytes(file, before);
        var (code, text) = s.Run("patch-test", file, "A.k=2", "--out", Path.Combine(s.Root, "lab", ".", "A.INI"));
        Assert.True(code != 0, "refused: " + text);
        Assert.Equal(Convert.ToHexString(before), Convert.ToHexString(File.ReadAllBytes(file)), "the original as it was");
        (code, text) = s.Run("patch-test", file, "A.k=2", "--out", copy);
        Assert.Equal(0, code, text);
        Assert.Equal(Convert.ToHexString([.. "[A]\r\n; caf"u8, 0xE9, .. "\r\nk=2\r\n"u8]), Convert.ToHexString(File.ReadAllBytes(copy)), "the copy: only the value differs");
    }
}
