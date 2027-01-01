using System.Text;
using Concord.Cli;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.TestSupport;

namespace Concord.Tests;

/// <summary>Build round 3 (19 Dec): atomic writes, the safe MO2 change window, ReSaver++'s report, private rules packs,
/// "changed since the last run" and the long-string fix recommendation.</summary>
public static class BuildThreeTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-b3-" + name + "-").FullName;

    [Test]
    public static void Atomic_writes_replace_whole_and_leave_no_temp()
    {
        var dir = Temp("atomic");
        var f = Path.Combine(dir, "plugins.txt");
        AtomicFile.WriteAllLines(f, ["*A.esp", "B.esp"]);
        Assert.Equal("*A.esp" + Environment.NewLine + "B.esp" + Environment.NewLine, File.ReadAllText(f), "lines as File.WriteAllLines writes them");
        AtomicFile.WriteAllText(f, "x");
        Assert.Equal("x", File.ReadAllText(f), "replaced whole");
        Assert.False(File.ReadAllBytes(f).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), "no BOM by default");
        // a write that fails half-way leaves the old file as it was
        try { AtomicFile.Write(f, s => { s.Write("half"u8); throw new IOException("disk full"); }); }
        catch (IOException) { }
        Assert.Equal("x", File.ReadAllText(f), "a failed write never truncates the target");
        var copy = Path.Combine(dir, "sub", "copy.txt");
        File.SetLastWriteTimeUtc(f, new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));
        AtomicFile.Copy(f, copy);
        Assert.Equal("x", File.ReadAllText(copy), "copied");
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(copy), "copy keeps the time");
        Assert.Equal(0, Directory.GetFiles(dir, "*.tmp", SearchOption.AllDirectories).Length, "no temporary file left");
    }

    /// <summary>Another program keeps the file open: the error names the file (review 22 Dec: "Access to the path is denied.").</summary>
    [Test]
    public static void An_atomic_write_that_fails_names_the_file()
    {
        var f = Path.Combine(Temp("atomic-held"), "plugins.txt");
        File.WriteAllText(f, "old");
        Exception? error = null;
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read))
            try { AtomicFile.WriteAllText(f, "new"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e; }
        Assert.Contains(f, Assert.NotNull(error, "it fails").Message, "the file is named");
        Assert.Equal("old", File.ReadAllText(f), "and stays as it was");
    }

    [Test]
    public static void Mo2_lock_reads_free_lines_and_takes_only_a_free_lock()
    {
        var dir = Temp("lock");
        var l = Path.Combine(dir, "MO2_WRITE.lock");
        Assert.Null(Mo2Lock.Holder(l), "no file = free");
        File.WriteAllText(l, "FREE (lead 10:38, deploy done)\n");
        Assert.Null(Mo2Lock.Holder(l), "a FREE line = free");
        Assert.Null(Mo2Lock.Take(l, "HELD by me 11:00 (2026-12-19): test [concord mo2 1]"), "taken");
        Assert.Contains("HELD by me", Mo2Lock.Holder(l) ?? "", "held now");
        Assert.Contains("HELD by me", Mo2Lock.Take(l, "HELD by you") ?? "", "a held lock is not taken again");
        var g = Mo2WriteGuard.Check(dir, l, null, 0, TimeSpan.FromHours(1), new HashSet<string>());
        Assert.False(g.Checks.Single(c => c.Name == "write lock").Ok, "the guard sees it held");
        File.WriteAllText(l, "FREE (me 11:05, test done)");
        g = Mo2WriteGuard.Check(dir, l, null, 0, TimeSpan.FromHours(1), new HashSet<string>());
        Assert.True(g.Checks.Single(c => c.Name == "write lock").Ok, "the guard reads FREE as free (it said 'held' for any file before)");
    }

    /// <summary>Review 22 Dec, S6: several takers of the same FREE file at one moment. One gets it, every time, and the file
    /// names that one.</summary>
    [Test]
    public static void Mo2_lock_goes_to_one_of_many_takers()
    {
        var l = Path.Combine(Temp("lock-race"), "MO2_WRITE.lock");
        for (var round = 0; round < 300; round++)
        {
            File.WriteAllText(l, "FREE (round " + round + ", " + new string('x', 80) + ")\n");
            var got = new bool[6];
            using var start = new Barrier(got.Length);
            var threads = Enumerable.Range(0, got.Length).Select(i => new Thread(() =>
            {
                start.SignalAndWait();
                got[i] = Mo2Lock.Take(l, "HELD by taker " + i) == null;
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
            Assert.Equal(1, got.Count(g => g), "takers that got it in round " + round);
            Assert.Equal("HELD by taker " + Array.IndexOf(got, true), File.ReadAllText(l).Trim(), "the file names it, and nothing of the old line is left");
        }
    }

    /// <summary>A lock a dead run left behind: the error says how to free it.</summary>
    [Test]
    public static void A_held_lock_says_how_to_free_it()
    {
        var (state, backups, profile, lockFile, _) = Mo2Fixture("held");
        File.WriteAllText(lockFile, "HELD by me 11:00");
        try { Mo2Change.Begin(state, backups, profile, lockFile, "lead", "x", 0, new HashSet<string>(), DateTime.Now); Assert.True(false, "held"); }
        catch (InvalidOperationException e)
        {
            foreach (var part in new[] { "HELD by me 11:00", lockFile, "concord mo2 status", "delete that file" }) Assert.Contains(part, e.Message, "says it");
        }
    }

    internal static (string State, string Backups, string Profile, string Lock, string Ledger) Mo2Fixture(string name, int plugins = 40)
    {
        var root = Temp(name);
        var profile = Path.Combine(root, "profiles", "P");
        Directory.CreateDirectory(profile);
        File.WriteAllLines(Path.Combine(profile, "modlist.txt"), ["# This file was automatically generated by Mod Organizer.", "+ModA", "-ModB", "+ModC", "+Sep_separator"]);
        File.WriteAllLines(Path.Combine(profile, "plugins.txt"), Enumerable.Range(0, plugins).Select(i => $"*P{i}.esp").Prepend("# This file was automatically generated by Mod Organizer."));
        File.WriteAllLines(Path.Combine(profile, "loadorder.txt"), Enumerable.Range(0, plugins).Select(i => $"P{i}.esp"));
        File.WriteAllText(Path.Combine(root, "MO2_WRITE.lock"), "FREE (nobody)\n");
        return (Path.Combine(root, "ws", "state"), Path.Combine(root, "ws", "backups", "mo2"), profile, Path.Combine(root, "MO2_WRITE.lock"), Path.Combine(root, "ws", "ledger", "changes.jsonl"));
    }

    [Test]
    public static void Mo2_change_begin_check_end_writes_a_ledger_entry_and_gives_the_lock_back()
    {
        var (state, backups, profile, lockFile, ledger) = Mo2Fixture("end");
        var none = new HashSet<string>();
        var now = new DateTime(2026, 12, 19, 12, 0, 0);
        try { Mo2Change.Begin(state, backups, profile, lockFile, "lead", "x", 0, new HashSet<string> { "SkyrimSE" }, now); Assert.True(false, "refused while the game runs"); }
        catch (InvalidOperationException e) { Assert.Contains("game is running", e.Message, "why"); }
        var s = Mo2Change.Begin(state, backups, profile, lockFile, "lead", "tick ModB", 30, none, now);
        Assert.Equal(40, s.Ticked, "ticked counted");
        Assert.Contains("[concord mo2 " + s.Id + "]", File.ReadAllText(lockFile), "lock holds the session");
        Assert.True(File.Exists(Path.Combine(s.BackupDir, "plugins.txt")), "backed up");
        try { Mo2Change.Begin(state, backups, profile, lockFile, "lead", "again", 0, none, now); Assert.True(false, "one window at a time"); }
        catch (InvalidOperationException e) { Assert.Contains("already open", e.Message, "second begin refused"); }
        // the write an agent makes: ModB on, ModC moved first, P5 unticked, P39 moved to the top, P40 added
        File.WriteAllLines(Path.Combine(profile, "modlist.txt"), ["+ModC", "+ModA", "+ModB", "+Sep_separator"]);
        var lines = Enumerable.Range(0, 40).Select(i => i == 5 ? "P5.esp" : $"*P{i}.esp").ToList();
        lines.Remove("*P39.esp"); lines.Insert(0, "*P39.esp"); lines.Add("*P40.esp");
        File.WriteAllLines(Path.Combine(profile, "plugins.txt"), lines);
        var d = Mo2Change.Check(s, none);
        Assert.Equal("ModB", d.ModsOn.Single(), "mod turned on");
        Assert.True(d.ModsMoved.Count >= 1, "a mod moved");
        Assert.Equal("P5.esp", d.PluginsUnticked.Single(), "plugin unticked");
        Assert.Equal("P40.esp", d.PluginsAdded.Single(), "plugin added");
        Assert.Equal(0, d.Errors.Count, "no errors");
        Assert.Equal(40, d.TickedNow, "40 ticked (one off, one new)");
        Assert.Contains("game is running", Mo2Change.Check(s, new HashSet<string> { "SkyrimSE" }).Errors.Single(), "check refused while the game runs");
        var (_, e2) = Mo2Change.End(state, ledger, s, none, "lead", false, now.AddMinutes(5));
        Assert.Equal("mo2", Assert.NotNull(e2, "a ledger entry").Kind, "kind mo2");
        Assert.Equal(s.Sha["plugins.txt"], e2!.Files.Single(f => f.Path.EndsWith("plugins.txt")).Old, "old sha = the backup");
        Assert.Equal(1, Ledger.Read(ledger).Count, "one line in the ledger");
        Assert.True(File.ReadAllText(lockFile).StartsWith("FREE (lead"), "the FREE line is back");
        Assert.Null(Mo2Change.Open(state), "the window is closed");
    }

    [Test]
    public static void Mo2_change_catches_a_cut_plugins_txt_and_rolls_it_back_only_with_mo2_closed()
    {
        var (state, backups, profile, lockFile, ledger) = Mo2Fixture("cut", 60);
        File.Delete(lockFile);
        var none = new HashSet<string>();
        var s = Mo2Change.Begin(state, backups, profile, lockFile, "lead", "sort", 50, none, DateTime.Now);
        var plugins = Path.Combine(profile, "plugins.txt");
        var before = File.ReadAllBytes(plugins);
        File.WriteAllLines(plugins, ["*P0.esp", "*P1.esp"]);   // the 19 Dec slip: a script cut it short
        var d = Mo2Change.Check(s, none);
        Assert.True(d.Errors.Any(e => e.Contains("CUT SHORT")), "cut short is an error");
        Assert.True(d.Errors.Any(e => e.Contains("under the floor of 50")), "under the floor");
        try { Mo2Change.End(state, ledger, s, none, "lead", false, DateTime.Now); Assert.True(false, "end refused"); }
        catch (InvalidOperationException e) { Assert.Contains("rollback", e.Message, "end points at rollback"); }
        try { Mo2Change.Rollback(state, ledger, s, new HashSet<string> { "ModOrganizer" }, "lead", DateTime.Now); Assert.True(false, "refused with MO2 open"); }
        catch (InvalidOperationException e) { Assert.Contains("Close MO2", e.Message, "says why"); }
        var (restored, entry) = Mo2Change.Rollback(state, ledger, s, none, "lead", DateTime.Now);
        Assert.Equal("plugins.txt", restored.Single(), "only the changed file restored");
        Assert.True(File.ReadAllBytes(plugins).SequenceEqual(before), "byte-equal to the backup");
        Assert.Equal("revert", entry.Kind, "ledger kind revert");
        Assert.True(File.Exists(Path.Combine(s.BackupDir, "before-rollback", "plugins.txt")), "the cut file kept");
        Assert.False(File.Exists(lockFile), "no lock file before = none after");
    }

    private const string ReSaverSample =
        "Scripts 15638 | instances 235226 | references 16 | arrays 9179 | threads 1648 | function messages 353 | suspended stacks 1285 | change forms 56104 | strings 144333\n" +
        "Unattached instances 888 | undefined scripts 263 | undefined instances 326 | undefined threads 0 | terminated threads 0 | instances on missing created forms 0\n" +
        "\nFINDINGS\n" +
        "  * Script-call flood: 106 calls of FaceScript.OnNiNodeUpdate are queued (106 not started, 0 already running), on 88 object(s). Fix: --clear-floods FaceScript.OnNiNodeUpdate.\n" +
        "  * 1285 suspended stacks are queued (normal is a handful).\n" +
        "\nThreads by event script (frame 0)\n     1117  <no frames>\n      113  WeaponStyleEffect\n" +
        "\nThreads by current frame (what they are waiting in)\n       73  WeaponStyleEffect.GetAnimVar\n" +
        "\nSuspended stacks\n      106  FaceScript.OnNiNodeUpdate\n       75  <no data>\n       14  ModBridge.OnQuestStage\n";

    [Test]
    public static void A_second_rollback_keeps_the_first_before_rollback_copies()
    {
        // 0.2.0 review, LATER 5: the first try restored modlist.txt and stopped at plugins.txt; the second one then
        // copied the restored modlist.txt over the user's own
        var (state, backups, profile, lockFile, ledger) = Mo2Fixture("again");
        var none = new HashSet<string>();
        var (modlist, plugins) = (Path.Combine(profile, "modlist.txt"), Path.Combine(profile, "plugins.txt"));
        var original = File.ReadAllText(modlist);
        var s = Mo2Change.Begin(state, backups, profile, lockFile, "lead", "sort", 50, none, DateTime.Now);
        File.AppendAllText(modlist, "+Mine\n");
        File.AppendAllText(plugins, "*Mine.esp\n");
        var (mineMods, minePlugins) = (File.ReadAllText(modlist), File.ReadAllText(plugins));
        using (new FileStream(plugins, FileMode.Open, FileAccess.Read, FileShare.Read))
            try { Mo2Change.Rollback(state, ledger, s, none, "lead", DateTime.Now); Assert.True(false, "plugins.txt is held"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Assert.Equal(original, File.ReadAllText(modlist), "half done: modlist.txt is back");
        File.AppendAllText(plugins, "*Later.esp\n");
        var later = File.ReadAllText(plugins);

        Mo2Change.Rollback(state, ledger, s, none, "lead", DateTime.Now);
        var before = Path.Combine(s.BackupDir, "before-rollback");
        Assert.Equal(mineMods, File.ReadAllText(Path.Combine(before, "modlist.txt")), "the first copy of modlist.txt stays");
        Assert.Equal(minePlugins, File.ReadAllText(Path.Combine(before, "plugins.txt")), "and of plugins.txt");
        Assert.Equal(later, File.ReadAllText(Path.Combine(before + "-2", "plugins.txt")), "what changed between the two tries is kept too");
        Assert.False(File.Exists(Path.Combine(before + "-2", "modlist.txt")), "a list already restored needs no second copy");
        Assert.Equal(original, File.ReadAllText(modlist), "restored");
    }

    [Test]
    public static void ReSaver_report_is_read_into_counts_findings_floods_and_tables()
    {
        var r = ReSaver.Parse(ReSaverSample);
        Assert.Equal(1648L, r.Count("threads"), "threads");
        Assert.Equal(1285L, r.Count("suspended stacks"), "suspended");
        Assert.Equal(888L, r.Count("Unattached instances"), "unattached");
        Assert.Equal(326L, r.Count("undefined instances"), "undefined instances");
        Assert.Equal(2, r.Findings.Count, "findings");
        Assert.Equal("FaceScript.OnNiNodeUpdate", r.Floods.Single().Name, "flood");
        Assert.Equal(106L, r.Floods[0].Count, "flood size");
        Assert.Equal(2, r.ThreadsByScript.Count, "threads by script");
        Assert.Equal(3, r.Suspended.Count, "suspended table");
        var lines = string.Join("\n", ReSaver.Lines(r));
        Assert.Contains("suspended stacks 1,285", lines, "answer line");
        Assert.Contains("floods: FaceScript.OnNiNodeUpdate 106", lines, "floods line");
        Assert.Contains("ModBridge.OnQuestStage 14", lines, "suspended by script");
    }

    [Test]
    public static void ReSaver_is_found_through_an_mo2_executable_and_cleaning_actions_are_a_closed_list()
    {
        var inst = Temp("rsinst");
        var tools = Path.Combine(inst, "tools", "ReSaver PP");
        Directory.CreateDirectory(tools);
        File.WriteAllText(Path.Combine(tools, ReSaver.CliName), "");
        File.WriteAllText(Path.Combine(tools, ReSaver.GuiName), "");
        File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), "[customExecutables]\n1\\title=ReSaver\n1\\binary=" + tools.Replace('\\', '/') + "/ReSaverPP.exe\nsize=1\n");
        var old = Environment.GetEnvironmentVariable("CONCORD_RESAVER");
        Environment.SetEnvironmentVariable("CONCORD_RESAVER", null);
        // a private pack beside the build may name its own resaver: it would win over the MO2 executable
        var packs = PrivatePack.Override;
        PrivatePack.Override = [];
        try
        {
            Assert.Equal(Path.GetFullPath(Path.Combine(tools, ReSaver.CliName)), ReSaver.Find(null, inst), "the CLI beside MO2's ReSaverPP.exe");
            Assert.Equal(Path.GetFullPath(Path.Combine(tools, ReSaver.CliName)), ReSaver.Find(tools, null), "a folder given");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_RESAVER", old);
            PrivatePack.Override = packs;
        }
        try { ReSaver.Clean("x.exe", "y.ess", inst, ["delete-everything"], TimeSpan.FromSeconds(1)); Assert.True(false, "unknown action refused"); }
        catch (InvalidOperationException e) { Assert.Contains("one of remove-undefined", e.Message, "the list"); }
    }

    [Test]
    public static void Private_packs_lay_their_rules_over_the_shipped_ones_and_only_when_present()
    {
        var pack = Temp("pack");
        File.WriteAllText(Path.Combine(pack, "pack.json"), "{ \"name\": \"mine\", \"settings\": { \"own_prefix\": \"my\", \"mo2_floor\": 12 } }");
        File.WriteAllText(Path.Combine(pack, "session.json"), "{ \"dll_logs\": [ { \"name\": \"MyDll\", \"bases\": [\"MyDll\"] } ], \"long_string_fix_log\": \"MyFix\", " +
                                                             "\"timings\": [ { \"name\": \"My pass\", \"pattern\": \"pass took (?<value>\\\\d+) s\" } ] }");
        var before = PrivatePack.Override;
        try
        {
            PrivatePack.Override = [];
            var plain = SessionRules.Load(null);
            Assert.Null(PrivatePack.Setting("own_prefix"), "no pack: no setting");
            Assert.False(plain.DllLogs.Any(d => PrivateNames.Words().Any(w => d.Name.Contains(w, StringComparison.OrdinalIgnoreCase))), "the shipped rules name no private DLL");
            Assert.Equal(0, plain.Timings.Count, "the shipped rules have no private timing line");
            PrivatePack.Override = [pack];
            var r = SessionRules.Load(null);
            Assert.Equal(plain.DllLogs.Count + 1, r.DllLogs.Count, "a list is appended to");
            Assert.Equal("MyFix", r.LongStringFixLog, "a value is replaced");
            Assert.Equal("My pass", r.Timings.Single().Name, "timing added and compiled");
            Assert.NotNull(r.Timings[0].Rx, "compiled");
            Assert.Equal("my", PrivatePack.Setting("own_prefix"), "setting");
            Assert.Equal(12, PrivatePack.IntSetting("mo2_floor"), "int setting");
            Assert.Equal("mine", PrivatePack.Names().Single(), "name");
        }
        finally { PrivatePack.Override = before; }
    }

    [Test]
    public static void Answers_say_what_changed_since_the_last_one_without_timings()
    {
        var ws = Temp("since");
        string[] cmd = ["which", "a.nif", "--workspace", ws];
        Assert.Null(McpServer.SinceLast("concord_which", cmd, ws, "A wins (1.2 s)\nB second"), "first answer: nothing to compare");
        Assert.Contains("no change", McpServer.SinceLast("concord_which", cmd, ws, "A wins (3.4 s)\nB second") ?? "", "timings left out");
        var note = McpServer.SinceLast("concord_which", cmd, ws, "C wins (0.1 s)\nB second") ?? "";
        Assert.Contains("1 line(s) new, 1 gone", note, "counts");
        Assert.Contains("+ C wins", note, "the new line");
        Assert.Contains("- A wins", note, "the gone line");
        Assert.Contains("+ C wins (0.1 s)", note, "as the answer said it, no stand-in for the time");
        Assert.Contains("- A wins (3.4 s)", note, "the gone line too");
        Assert.Null(McpServer.SinceLast("concord_which", ["which", "b.nif", "--workspace", ws], ws, "x"), "other arguments: their own first answer");
        Assert.Null(McpServer.SinceLast("concord_mo2", ["mo2", "check"], ws, "x"), "a writing tool: no line");
        Assert.Null(McpServer.SinceLast("concord_update", ["update", "status"], ws, "x"), "update says it itself");
    }

    [Test]
    public static void A_save_with_long_strings_names_the_fix_mod()
    {
        Assert.Contains("Papyrus Long String Fix", KnownFixes.LongStringFix(), "named");
        Assert.Equal("https://www.nexusmods.com/skyrimspecialedition/mods/203904", KnownFixes.LongStringFixUrl, "its public page (19 Dec)");
        Assert.Contains("mods/203904", KnownFixes.LongStringFix(), "linked");
    }

    /// <summary>The programs of a package (CONCORD_PUBLIC_BINARIES, set by tools\check-names.ps1), else the ones this test was built with.</summary>
    private static List<string> PublicBinaries()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_PUBLIC_BINARIES") is not { Length: > 0 } folder) return [typeof(McpServer).Assembly.Location, typeof(AtomicFile).Assembly.Location];
        var found = Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories).Where(f => Path.GetFileName(f).ToLowerInvariant() is "concord.dll" or "concord.core.dll" or "concorddesktop.dll").ToList();
        foreach (var name in new[] { "concord.dll", "Concord.Core.dll" })
            Assert.True(found.Any(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)), $"{folder} holds no {name}");
        return found;
    }

    [Test]
    public static void The_public_binaries_carry_no_private_names()
    {
        // ASCII + UTF-16
        var words = PrivateNames.Words();
        if (words.Count == 0) throw new SkipException(PrivateNames.None);
        foreach (var asm in PublicBinaries())
        {
            // the texts a name could ride in: string literals (#US), identifiers (#Strings) and embedded resources. A scan of
            // every raw byte also met table bytes that happened to spell a short name (stewardmerge1221: a method table row of the
            // SkySteward merge's Concord.Core.dll), which change with any edit and are no name.
            var texts = new StringBuilder();
            var blobText = "";
            using (var pe = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(asm)))
            {
                var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
                for (var h = System.Reflection.Metadata.Ecma335.MetadataTokens.UserStringHandle(1); !h.IsNil; h = System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetNextHandle(md, h))
                    texts.Append(md.GetUserString(h)).Append('\n');
                for (var h = System.Reflection.Metadata.Ecma335.MetadataTokens.StringHandle(1); !h.IsNil; h = System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetNextHandle(md, h))
                    texts.Append(md.GetString(h)).Append('\n');
                // #Blob: custom attribute values and constants (Grok p345 (2)); signature bytes there are no text, so the
                // short word counts only between non-letters, as in the raw scan below
                var blobs = new StringBuilder();
                for (var h = System.Reflection.Metadata.Ecma335.MetadataTokens.BlobHandle(1); !h.IsNil; h = System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetNextHandle(md, h))
                {
                    var b = md.GetBlobBytes(h);
                    blobs.Append(Encoding.Latin1.GetString(b)).Append('\n').Append(Encoding.Unicode.GetString(b)).Append('\n');
                    // a UTF-16 string that starts at an odd byte of its blob (Grok p356 (5))
                    if (b.Length > 1) blobs.Append(Encoding.Unicode.GetString(b, 1, b.Length - 1)).Append('\n');
                }
                blobText = blobs.ToString().ToLowerInvariant();
                foreach (var d in pe.ReadDebugDirectory().Where(d => d.Type == System.Reflection.PortableExecutable.DebugDirectoryEntryType.CodeView))
                    texts.Append(pe.ReadCodeViewDebugDirectoryData(d).Path).Append('\n');   // the PDB path the build wrote
                foreach (var rh in md.ManifestResources)
                {
                    var r = md.GetManifestResource(rh);
                    if (!r.Implementation.IsNil) continue;
                    var block = pe.GetSectionData(pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress).GetReader();
                    block.Offset = (int)r.Offset;
                    var bytes = block.ReadBytes(block.ReadInt32());
                    texts.Append(Encoding.Latin1.GetString(bytes)).Append('\n').Append(Encoding.Unicode.GetString(bytes)).Append('\n');
                }
            }
            var all = texts.ToString().ToLowerInvariant();
            Assert.True(all.Contains("concord"), $"{Path.GetFileName(asm)}: its strings were read");
            foreach (var w in words)
                // a word of up to four letters counts only between other signs than letters, as everywhere: the game's "aipackages" holds no name
                Assert.False(Holds(all, w) || Holds(blobText, w), $"{Path.GetFileName(asm)} holds '{w}'");
            // every other byte (gui-full's scan): the long words anywhere (a longer word that holds one is caught too)
            var raw = File.ReadAllBytes(asm);
            var ascii = Encoding.Latin1.GetString(raw).ToLowerInvariant();
            var utf16 = Encoding.Unicode.GetString(raw).ToLowerInvariant() + Encoding.Unicode.GetString(raw, 1, raw.Length - 1).ToLowerInvariant();
            foreach (var w in words.Where(w => w.Length > 4))
                Assert.False(Holds(ascii, w) || Holds(utf16, w), $"{Path.GetFileName(asm)} holds '{w}'");
        }
    }

    /// <summary>The source is public too, and a name in it with one letter in brackets is readable for everybody.</summary>
    [Test]
    public static void The_public_sources_carry_no_private_names()
    {
        var words = PrivateNames.Words();
        if (words.Count == 0) throw new SkipException(PrivateNames.None);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Concord.sln"))) root = root.Parent;
        var closed = PrivateNames.NotPublic();
        var (bad, read) = (new List<string>(), 0);
        void Look(string dir)
        {
            foreach (var at in Directory.EnumerateFileSystemEntries(dir))
            {
                var rel = Path.GetRelativePath(root!.FullName, at).Replace('\\', '/');
                if (closed.Contains(rel, StringComparer.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(at))
                {
                    // what a build or a publish leaves here is not in the source
                    if (Path.GetFileName(at) is not (".git" or ".vs" or "bin" or "obj" or "dist" or "release" or "__pycache__" or "node_modules")) Look(at);
                    continue;
                }
                if (Path.GetFileName(at) == ".git" || new FileInfo(at).Length > 8 << 20) continue;
                read++;
                var bytes = File.ReadAllBytes(at);
                // a picture or a compiled script: its bytes spell a short word by chance
                var binary = bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0);
                var text = binary ? Encoding.Latin1.GetString(bytes).ToLowerInvariant() : Encoding.UTF8.GetString(bytes);
                bad.AddRange(words.Where(w => binary ? w.Length > 4 && text.Contains(w, StringComparison.Ordinal) : PrivateNames.In(text, w) || PrivateNames.In(rel, w)).Select(w => $"{rel} holds '{w}'"));
            }
        }
        Look(root!.FullName);
        Assert.True(read > 300, "the source was read: " + read);
        Assert.Equal(0, bad.Count, string.Join("\n", bad));
    }

    [Test]
    public static void A_private_name_in_a_disguised_spelling_is_found()
    {
        foreach (var text in new[] { "by Zorblat", "x|[z]orblat", "z[oO]rblat", "\"zor\" + \"blat\"", "\"zor\" +\n    $\"blat\"", "\\u007aorblat", "zor\\x62lat", "&#122;orblat", "zor(b)lat", "Zor-blat" })
            Assert.True(PrivateNames.In(text, "zorblat"), text);
        foreach (var text in new[] { "the zq list", "ZQ+", "[z]q", "\"z\" + \"q\"", "rules/zq/x" }) Assert.True(PrivateNames.In(text, "zq"), text);
        foreach (var text in new[] { "zqa", "azq", "z, q", "(z|q)" }) Assert.False(PrivateNames.In(text, "zq"), text);
        Assert.False(PrivateNames.In("zorbs are late", "zorblat"), "another word");
    }

    private static bool Holds(string text, string word)
    {
        if (word.Length > 4) return text.Contains(word, StringComparison.Ordinal);
        for (var i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
            if ((i == 0 || !char.IsAsciiLetter(text[i - 1])) && (i + word.Length >= text.Length || !char.IsAsciiLetter(text[i + word.Length])))
                return true;
        return false;
    }

    [Test]
    public static void First_run_findings_left_open_are_fixed()
    {
        // concordtest1218 #7: meta.ini linked to another mod's page
        Assert.True(Concord.Core.Deps.NexusFacts.OtherPage("El Men's Underwear", "Quick Dodge powers"), "another mod's page");
        Assert.False(Concord.Core.Deps.NexusFacts.OtherPage("SkyUI", "SkyUI"), "the same page");
        Assert.False(Concord.Core.Deps.NexusFacts.OtherPage("NPCs Names Distributor 2.6.4", "NPCs Names Distributor"), "a version in the folder name");
        Assert.False(Concord.Core.Deps.NexusFacts.OtherPage("Crowd Engine - Mass Battles", "Crowd Engine"), "a longer folder name");
        // concordux1218 #23: a version to name in a bug report
        Assert.Equal(0, Concord.Cli.Program.Dispatch(["--version"]), "--version runs without a workspace");
        Assert.Equal(0, Concord.Cli.Program.Dispatch(["version"]), "version too");
    }
}
