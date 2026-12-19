using Concord.Core.Deliver;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Build round 8 (19 Dec): the release check's console "->" line masked like the report, and the round's other
/// fixes.</summary>
public static class BuildEightTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-b8-" + name + "-").FullName;

    private static string Capture(Action run)
    {
        var o = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try { run(); }
        finally { Console.SetOut(o); }
        return sw.ToString();
    }

    [Test]
    public static void Release_check_console_masks_the_report_path()
    {
        var root = Temp("rel");
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "zorkuser")).FullName;
            var r = new ReleaseReport { MaskWords = ["zorkuser"], MaskAccount = "zorkuser" };
            var outFile = Path.Combine(dir, "concord-release-check.md");
            var text = Capture(() => Concord.Cli.Program.PrintRelease(r, outFile));
            Assert.True(File.Exists(outFile), "the report is written where asked");
            Assert.False(text.Contains("zorkuser", StringComparison.OrdinalIgnoreCase), "the console names the account:\n" + text);
            Assert.Contains("-> " + Path.Combine(root, "<the account name>", "concord-release-check.md"), text, "the path is shown masked");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Grok p181 (1): a cut that keeps more than half the lines, a big relative drop, and an end over errors in
    /// the ledger.</summary>
    [Test]
    public static void Mo2_change_catches_a_cut_tail_and_logs_an_accepted_end()
    {
        var (state, backups, profile, lockFile, ledger) = BuildThreeTests.Mo2Fixture("tail", 60);
        var none = new HashSet<string>();
        var s = Mo2Change.Begin(state, backups, profile, lockFile, "lead", "sort", 0, none, DateTime.Now);
        var plugins = Path.Combine(profile, "plugins.txt");
        var all = Enumerable.Range(0, 60).Select(i => $"*P{i}.esp").ToList();
        // 50 of 60 lines kept, the last cut mid-name: over half, so only the tail check sees it
        File.WriteAllText(plugins, string.Join("\r\n", all.Take(49)) + "\r\n*P4");
        var d = Mo2Change.Check(s, none);
        Assert.True(d.Errors.Any(e => e.Contains("does not end with a line break")), "no line break at the end: " + string.Join("; ", d.Errors));
        File.WriteAllText(plugins, string.Join("\r\n", all.Take(49)) + "\r\n*P4.e\r\n");
        Assert.True(Mo2Change.Check(s, none).Errors.Any(e => e.Contains("not a plugin name")), "a cut name");
        File.WriteAllText(plugins, string.Join("\r\n", all.Take(49)) + "\r\n*Zz.esp\r\n");
        d = Mo2Change.Check(s, none);
        Assert.True(d.Warnings.Any(e => e.Contains("neither begin's lists nor loadorder.txt")), "an unknown last name is a warning");
        Assert.False(d.Errors.Any(e => e.Contains("CUT SHORT")), "a whole new name is no cut error: " + string.Join("; ", d.Errors));
        // a whole file with ten fewer ticked: not cut, but a big drop against begin's own count
        File.WriteAllLines(plugins, all.Select((l, i) => i < 10 ? l[1..] : l));
        d = Mo2Change.Check(s, none);
        Assert.False(d.Errors.Any(e => e.Contains("CUT SHORT")), "a whole file is not cut: " + string.Join("; ", d.Errors));
        Assert.True(d.Errors.Any(e => e.Contains("100 or 10% of begin's count")), "10 of 60 unticked is a big relative drop");
        File.WriteAllLines(plugins, all.Select((l, i) => i < 3 ? l[1..] : l));
        Assert.Equal(0, Mo2Change.Check(s, none).Errors.Count, "3 of 60: a warning only");
        File.WriteAllLines(plugins, all.Select((l, i) => i < 10 ? l[1..] : l));
        var (_, e) = Mo2Change.End(state, ledger, s, none, "lead", true, DateTime.Now);
        Assert.Contains("ACCEPTED OVER 1 ERROR(S)", Assert.NotNull(e, "a ledger entry")!.What, "the ledger says the end was accepted over errors");
    }

    /// <summary>R4: the controls' settings, the sheet's rows and the dossier's menu options each say what they count.</summary>
    [Test]
    public static void Three_counts_of_one_mod_say_what_they_count()
    {
        var t = new Concord.Core.Map.ControlTable { Mod = "M" };
        foreach (var id in new[] { "M1", "M2", "M3", "C1" })
            t.Settings.Add(new Concord.Core.Map.SettingControl(id, new Concord.Core.Map.ControlRef(), null, null, null, [], []));
        var sum = Concord.Core.Map.ControlTables.Summary(t);
        Assert.Contains("4 settings (dossier lines of every kind: 3 MCM, 1 config;", sum, "controls: by kind");
        var sheet = Concord.Core.Decide.Sheets.Render(new Concord.Core.Decide.SheetFile("M", "2026-12-19", 2, 0, 0, []));
        Assert.Contains("2 rows (one per setting to decide; menu headers and repeats left out)", sheet, "sheet: rows to decide");
    }

    /// <summary>R2: a one-mod sheet reads only that mod's catalog (and those sharing a file with it), no record files; a
    /// bridge / chronicle entry whose plugin is not loaded is decided from the active plugins alone.</summary>
    [Test]
    public static void One_mod_answers_read_only_what_they_need()
    {
        using var sb = new Sandbox();
        var ws = Concord.Core.Work.Workspace.Open(sb.Ws);
        var inst = new Concord.Core.Mo2.Instance(sb.Root);
        var log = new Concord.Core.Util.RunLog { Quiet = true };
        var all = Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false);
        Assert.True(all.Catalogs.ContainsKey("Dll Mod") && all.Catalogs.ContainsKey("Config Mod"), "the full load reads every catalog");
        var one = Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false, onlyMods: ["Config Mod"]);
        Assert.Equal("Config Mod", string.Join("|", one.Catalogs.Keys), "the narrowed load reads the named mod's catalog only");
        Assert.Equal(1, one.Catalogs["Config Mod"].Configs.Count, "in full, configs included");

        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Here.esp" };
        var gone = new Concord.Core.Bridges.BridgeSpec { Id = "x.gone", Title = "t", Plugin = "Gone.esp", Why = "w", Actions = [new() { Name = "A" }] };
        var (r, done) = Concord.Core.Bridges.BridgeCheck.Precheck(gone, "", "library", active);
        Assert.True(done && r.Status == "not applicable", "a bridge whose plugin is not loaded: " + r.Status);
        var here = new Concord.Core.Bridges.BridgeSpec { Id = "x.here", Title = "t", Plugin = "Here.esp", Why = "w", Actions = [new() { Name = "B" }] };
        Assert.False(Concord.Core.Bridges.BridgeCheck.Precheck(here, "", "library", active).Done, "a loaded one needs the full check");
        var entry = new Concord.Core.Chronicle.ChronicleType { Type = "x.gone", Title = "t", About = "a", Plugin = "Gone.esp" };
        var (c, cdone) = Concord.Core.Chronicle.ChronicleCheck.Precheck(entry, "", "library", active);
        Assert.True(cdone && c.Status == "not applicable", "a chronicle entry whose plugin is not loaded: " + c.Status);
    }

    private static byte[] Sub(string sig, byte[] data) => [.. System.Text.Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)data.Length), .. data];
    private static byte[] Z(string s) => [.. System.Text.Encoding.ASCII.GetBytes(s), 0];
    private static byte[] Rec(string sig, uint formId, params byte[][] subs)
    {
        var body = subs.SelectMany(x => x).ToArray();
        return [.. System.Text.Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((uint)body.Length), .. BitConverter.GetBytes(0u),
            .. BitConverter.GetBytes(formId), .. new byte[8], .. body];
    }
    private static byte[] Plugin(params byte[][] records)
    {
        var head = Rec("TES4", 0, Sub("HEDR", new byte[12]), Sub("MAST", Z("Skyrim.esm")), Sub("DATA", new byte[8]));
        var inner = records.SelectMany(x => x).ToArray();
        byte[] grup = [.. System.Text.Encoding.ASCII.GetBytes("GRUP"), .. BitConverter.GetBytes((uint)(24 + inner.Length)), .. System.Text.Encoding.ASCII.GetBytes("MISC"),
            .. BitConverter.GetBytes(0), .. new byte[8], .. inner];
        return [.. head, .. grup];
    }

    /// <summary>Round 5 brief item 1: an author's two plugin versions record by record and field by field, and with our
    /// FormID map which records our copy needs.</summary>
    [Test]
    public static void Plugin_diff_names_changed_new_and_removed_records_and_our_ids()
    {
        var root = Temp("plugdiff");
        try
        {
            var oldP = Path.Combine(root, "old.esp");
            var newP = Path.Combine(root, "new.esp");
            File.WriteAllBytes(oldP, Plugin(Rec("MISC", 0x01000800, Sub("EDID", Z("ItemA")), Sub("FULL", Z("Old name"))),
                Rec("MISC", 0x00000123, Sub("EDID", Z("Vanilla")), Sub("DATA", [1, 0, 0, 0])),
                Rec("MISC", 0x01000802, Sub("EDID", Z("Gone")))));
            File.WriteAllBytes(newP, Plugin(Rec("MISC", 0x01000800, Sub("EDID", Z("ItemA")), Sub("FULL", Z("New name")), Sub("KWDA", [9, 9, 9, 9])),
                Rec("MISC", 0x00000123, Sub("EDID", Z("Vanilla")), Sub("DATA", [1, 0, 0, 0])),
                Rec("MISC", 0x01000801, Sub("EDID", Z("ItemB")))));
            var map = Path.Combine(root, "old.esp.csv");
            File.WriteAllLines(map, ["old_id,new_id,type,editorid", "000800,000900,MISC,ItemA", "000802,000902,MISC,Gone"]);
            var r = Concord.Core.Formats.PluginDiff.Compare(oldP, newP, map);
            var changed = r.Changes.Single(c => c.Kind == "changed");
            Assert.Equal("own:000800", changed.Key, "the own record that changed");
            Assert.Equal("FULL changed|KWDA added", string.Join("|", changed.Fields), "field by field");
            Assert.Equal("000900", changed.Ours, "our id from the map");
            var added = r.Changes.Single(c => c.Kind == "new");
            Assert.Contains("needs a new id", added.Need, "a new own record needs an id in our copy");
            var gone = r.Changes.Single(c => c.Kind == "removed");
            Assert.Contains("still has it at 000902", gone.Need, "our copy still has a removed record");
            Assert.False(r.Changes.Any(c => c.Key == "Skyrim.esm:000123"), "an unchanged override is no change");
            Assert.Contains("1 changed, 1 new, 1 removed; our copy: 1 to update, 1 need a new id", Concord.Core.Formats.PluginDiff.Summary(r), "summary");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>R19: a co-save id that is no four letters is looked for in the DLLs too; with no hit it says "unknown owner".</summary>
    [Test]
    public static void Cosave_names_the_owner_of_a_number_id_or_says_unknown()
    {
        var root = Temp("cosave");
        try
        {
            var r = new CoSaveReport { File = "Save1.skse", Plugins =
            [
                new CoSavePlugin("SKSE", 10, [], [], null),
                new CoSavePlugin("0x424510A2", 29_000_000, [("DATA", 1, 29_000_000L)], [], null),
                new CoSavePlugin("0x01020304", 50, [("DATA", 1, 50L)], [], null),
            ] };
            Assert.Equal("A2-10-45-42", BitConverter.ToString(CoSave.UidBytes("0x424510A2")), "the number, little-endian");
            Assert.Equal("44-43-42-41", BitConverter.ToString(CoSave.UidBytes("ABCD")), "four letters as before");
            var dll = Path.Combine(root, "big.dll");
            File.WriteAllBytes(dll, [0x90, 0xA2, 0x10, 0x45, 0x42, 0x90]);
            CoSave.Compare(r, [], null, null, [("big.dll", dll)]);
            Assert.Equal("big.dll", CoSave.Owner(r.Plugins[1]), "the DLL holding the number");
            Assert.Equal("unknown owner", CoSave.Owner(r.Plugins[2]), "said plainly when no DLL holds it");
            Assert.Contains("largest: 0x424510A2 29,000,000 bytes (big.dll)", CoSave.Summary(r), "the summary names the largest block's owner");
            Assert.Contains("| unknown owner |", CoSave.Render(r), "the report too");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Grok p181 (2) and (4): jsonl read while a writer holds the file, and saves (clean writes) not read-only.</summary>
    [Test]
    public static void Jsonl_reads_beside_an_open_writer_and_saves_is_not_read_only()
    {
        var root = Temp("jsonl");
        try
        {
            var f = Path.Combine(root, "rows.jsonl");
            File.WriteAllText(f, "{\"a\":1}\n{\"a\":2}\n");
            using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                Assert.Equal(2, Concord.Core.Util.Json.ReadLines<Dictionary<string, int>>(f).Count, "read while another handle writes");
            File.WriteAllText(f, "{\"a\":1}\n{\"a\":\n");
            try { Concord.Core.Util.Json.ReadLines<Dictionary<string, int>>(f); Assert.True(false, "a damaged line is named"); }
            catch (InvalidDataException e) { Assert.Contains("line 2 is damaged", e.Message, "which line"); }
        }
        finally { Directory.Delete(root, true); }
        Assert.False(Concord.Cli.McpAnnotations.For("concord_saves")["readOnlyHint"]!.GetValue<bool>(), "saves clean writes a copy");
        var logs = Concord.Cli.McpServer.Groups.Single(g => g.Name == "concord_logs");
        Assert.False(Concord.Cli.McpServer.GroupAnnotations(logs)["readOnlyHint"]!.GetValue<bool>(), "so its group is not read-only either");
    }

    [Test]
    public static void Tests_never_reach_the_users_own_folders()
    {
        // the runner points LOCALAPPDATA and CONCORD_DOCUMENTS into a temp folder: the default SkyrimNet.log (196 MB on
        // the real machine), LOOT masterlist and MO2 instances are all inside it
        var temp = Path.GetFullPath(Path.GetTempPath());
        foreach (var (what, path) in new[]
                 {
                     ("SKSE logs", Concord.Core.SkyrimNet.SnLog.DefaultFolder()), ("LOOT masterlist", Concord.Core.Deps.Loot.DefaultMasterlist()),
                     ("LOCALAPPDATA", Concord.Core.Util.UserFolders.LocalAppData()), ("My Games", Concord.Core.Util.UserFolders.MyGames()),
                 })
            Assert.True(Path.GetFullPath(path).StartsWith(temp, StringComparison.OrdinalIgnoreCase), $"{what} is under the temp folder ({path})");
    }

    [Test]
    public static void An_empty_LOOT_masterlist_says_nothing()
    {
        // an empty or comment-only masterlist is no YAML document (Loot.Parse threw a NullReferenceException on it)
        using var sb = new Sandbox();
        sb.Write("masterlist.yaml", "# downloading\n");
        var inst = new Concord.Core.Mo2.Instance(sb.Root);
        var data = Concord.Core.Vfs.VirtualData.Build(inst.Profile("Test"));
        var r = Concord.Core.Deps.Loot.Check(Path.Combine(sb.Root, "masterlist.yaml"), inst, data, [], Path.Combine(sb.Root, "crc.json"));
        Assert.Equal(0, r.Plugins.Count + r.General.Count, "nothing from an empty masterlist");
    }
}
