using System.Buffers.Binary;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The first new-tool batch (18 Dec): the change ledger, bisect, the hook map, the session report and save health.
/// Fixtures\diagnose holds trimmed copies of the 18 Dec logs (technical lines only, save names and paths neutralised);
/// Address Library databases, DLLs and saves are built here byte by byte.</summary>
public static class DiagnoseTests
{
    private static string Fx(params string[] parts) => Path.Combine([Fixtures.Dir, "diagnose", .. parts]);

    /// <summary>The fixture My Games folder copied to a temp folder, the DLL logs dated inside the 16:55 session.</summary>
    private static string MyGames()
    {
        var dir = Directory.CreateTempSubdirectory("concord-mygames-").FullName;
        foreach (var f in Directory.GetFiles(Fx("mygames"), "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dir, Path.GetRelativePath(Fx("mygames"), f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
        var skse = Path.Combine(dir, "SKSE");
        foreach (var f in new[] { "DoorPathNullCellFix.log", "CrowdEngine.log", "LoadAccel.log" })
            File.SetLastWriteTime(Path.Combine(skse, f), new DateTime(2026, 12, 18, 17, 0, 0));
        File.SetLastWriteTime(Path.Combine(skse, "MyModPathingGuard.log"), new DateTime(2026, 12, 18, 12, 8, 0));
        return dir;
    }

    // ---------------------------------------------------------------- Address Library + hook map

    /// <summary>A format-5 database: u32 offset per id.</summary>
    private static byte[] V5(Dictionary<int, uint> ids)
    {
        var count = ids.Keys.Max() + 1;
        var b = new byte[96 + 4 * count];
        BinaryPrimitives.WriteInt32LittleEndian(b, 5);
        foreach (var (i, v) in new[] { 1, 7, 104, 0 }.Select((v, i) => (i, v))) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4 + i * 4), (uint)v);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(84), 8);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(92), count);
        foreach (var (id, off) in ids) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(96 + id * 4), off);
        return b;
    }

    // ids of the 18 Dec case (the RVAs as in AE 1.7.104 where known)
    private static readonly Dictionary<int, uint> Ids = new()
    {
        [13663] = 0x1B4D80, [17680] = 0x2A0000 + 0x10, [19071] = 0x2C3060, [30932] = 0x4E48B0, [30933] = 0x4E4CF0, [30934] = 0x4E5200,
        [39187] = 0x6A0000 + 0x10, [41000] = 0x7894D0, [41001] = 0x789600,
    };

    /// <summary>A minimal PE64 with one code section holding the bytes given.</summary>
    private static byte[] Pe(byte[] code)
    {
        var b = new byte[0x400 + code.Length + 0x200];
        b[0] = (byte)'M'; b[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0x3C), 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x80), 0x00004550);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x86), 1);         // sections
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x94), 0xF0);      // optional header size
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x98), 0x20B);
        var s = 0x98 + 0xF0;
        Encoding.ASCII.GetBytes(".text").CopyTo(b, s);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(s + 8), (uint)code.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(s + 12), 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(s + 16), (uint)code.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(s + 20), 0x400);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(s + 36), 0x60000020);
        code.CopyTo(b, 0x400);
        return b;
    }

    private static byte[] Le(uint v) => BitConverter.GetBytes(v);

    [Test]
    public static void Address_library_reads_v5_and_packed_and_maps_an_address_to_id_plus_offset()
    {
        var lib = AddressLibrary.Parse(V5(Ids));
        Assert.Equal(5, lib.Format, "format 5");
        Assert.Equal("1.7.104.0", lib.Version, "version");
        Assert.True(lib.Has(30933) && !lib.Has(30935), "ids present / absent");
        Assert.Equal((30933UL, 0x64u), lib.Containing(0x4E4D54)!.Value, "SkyrimSE+4E4D54 is ID 30933 +0x64");
        Assert.Null(lib.Containing(0x100), "below every known address");
        Assert.Equal("versionlib-1-7-104-0.bin", AddressLibrary.FileName("1.7.104.0"), "AE file name");
        Assert.Equal("version-1-5-97-0.bin", AddressLibrary.FileName("1.5.97.0"), "SE file name");

        // format 2: header, then packed records - (id u16 = 6, offset u32 = 7), then (id+1, offset+1 delta), (id+u8, offset+u16)
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(2); w.Write(1); w.Write(6); w.Write(1170); w.Write(0); w.Write(0); w.Write(8); w.Write(3);
        w.Write((byte)0x76); w.Write((ushort)500); w.Write(0x1000u);
        w.Write((byte)0x11);
        w.Write((byte)0x42); w.Write((byte)4); w.Write((ushort)0x20);
        var packed = AddressLibrary.Parse(ms.ToArray());
        Assert.Equal("1.6.1170.0", packed.Version, "packed version");
        Assert.Equal(0x1000u, packed.Rva(500), "id 500");
        Assert.Equal(0x1001u, packed.Rva(501), "id 501: both deltas of one");
        Assert.Equal(0x1021u, packed.Rva(505), "id 505: id + u8, offset + u16");
    }

    [Test]
    public static void Static_scan_finds_paired_ids_and_exact_addresses()
    {
        var lib = AddressLibrary.Parse(V5(Ids));
        // RELOCATION_ID(17680, 30933): two immediates side by side; REL::Offset(0x4E4D54): mov qword [rbp-0x41], imm32
        byte[] code = [0x90, 0xB9, .. Le(17680), 0xBA, .. Le(30933), 0x90, 0x48, 0xC7, 0x45, 0xBF, .. Le(0x4E4D54), 0xC3,
            // a lone immediate that happens to be an id: no partner, not paired
            0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0xB8, .. Le(41001), 0xC3,
            // a REX-prefixed mov is no mov r32, imm32 (the lookbehind)
            0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x48, 0xB8, .. Le(41000), 0, 0, 0, 0];
        var (ids, sites) = HookMap.Scan(Pe(code), lib, lib.MaxRva);
        Assert.Equal("17680,30933", string.Join(",", ids), "the paired ids only");
        Assert.True(sites.Contains(new HookAddr(30933, 0x64)), $"the exact site ID 30933 +0x64 ({string.Join(", ", sites)})");
    }

    [Test]
    public static void Log_lines_give_sites_with_status()
    {
        var lib = AddressLibrary.Parse(V5(Ids));
        var door = HookMap.ReadLog("DoorPathNullCellFix.dll", "DoorPathNullCellFix.log", File.ReadLines(Fx("mygames", "SKSE", "DoorPathNullCellFix.log")), lib);
        Assert.True(door.Any(s => s.Id == 30933 && s.Status == "not-applied"), "not applied at ID 30933");
        Assert.True(door.Any(s => s.Id == 30933 && s.Offset == 0x64 && s.Status == "mentioned"), "the +0x64 line only mentions it");
        Assert.False(door.Any(s => s.Id == 19071 && s.Status != "mentioned"), "the callee named in the same line is no site");
        Assert.False(door.Any(s => s.Line.Contains("+000:")), "code dump lines skipped");
        var crowd = HookMap.ReadLog("CrowdEngine.dll", "CrowdEngine.log", File.ReadLines(Fx("mygames", "SKSE", "CrowdEngine.log")), lib);
        Assert.True(crowd.Any(s => s.Id == 39187 && s.Offset == 0xCC && s.Status == "applied"), "AE 39187+0xCC installed");
        Assert.True(crowd.Any(s => s.Id == 41000 && s.Offset == 0 && s.Status == "applied"), "SkyrimSE+7894D0 hooked = ID 41000 +0x0");
        var accel = HookMap.ReadLog("LoadAccel.dll", "LoadAccel.log", File.ReadLines(Fx("mygames", "SKSE", "LoadAccel.log")), lib);
        Assert.False(accel.Any(s => s.Status == "not-applied"), "'the engine's walk is skipped' is no failure to patch");
        Assert.True(accel.Any(s => s.Id == 18216 && s.Status == "applied"), "wrapped the call to ID 18216");
    }

    [Test]
    public static void Door_path_case_flags_cetweaks_as_the_likely_other_hook()
    {
        // 16:55 18 Dec: CE Tweaks' bPathing_DoorScanCache took ID 30933 +0x64, DoorPathNullCellFix stood down
        var mg = MyGames();
        var dir = Directory.CreateTempSubdirectory("concord-hooks-").FullName;
        var lib = AddressLibrary.Parse(V5(Ids));
        string Dll(string name, byte[] code) { var p = Path.Combine(dir, name); File.WriteAllBytes(p, Pe(code)); return p; }
        var cetweaks = Dll("cetweaks.dll", [0x48, 0xC7, 0x45, 0xBF, .. Le(0x4E4D54), 0xC3]);
        var door = Dll("DoorPathNullCellFix.dll", [0xB9, .. Le(17680), 0xBA, .. Le(30933), 0xC3]);
        var r = HookMap.Build([("cetweaks.dll", "Creation Engine Tweaks", cetweaks), ("DoorPathNullCellFix.dll", "Door Path Null Cell Fix", door)],
            lib, "test", "1.7.104.0", Path.Combine(mg, "SKSE"), new DateTime(2026, 12, 18, 16, 55, 0), Path.Combine(dir, "cache.json"));
        var c = r.Clashes.FirstOrDefault(x => x.Strength == "likely" && x.Id == 30933);
        Assert.NotNull(c, $"a likely clash on 30933 ({string.Join(" / ", r.Clashes.Select(x => x.Why))})");
        Assert.Equal(0x64u, c!.Offset, "at +0x64 (from the same log's other line)");
        Assert.Contains("cetweaks.dll names that exact address", c.Why, "the other hook named");
        Assert.False(r.Sites.Any(s => s.Dll.StartsWith("MyModPathing", StringComparison.Ordinal)), "a log older than the launch is not read");
        Assert.True(File.Exists(Path.Combine(dir, "cache.json")), "scan cache written");
        Assert.Contains("1 likely", HookMap.Summary(r), "summary");
        Assert.Contains("| likely | 30933 | +0x64 |", HookMap.Render(r), "report row");
    }

    [Test]
    public static void Lean_crash_helper_hooks_feed_the_hook_map()
    {
        // 20 Dec 06:24: the hooks Lean Crash Helper NG found on the crash path; ids as in AE 1.7.104 (63589 = UpdatePose at
        // 0xBCF480 per the crash log, 6E4C20 the frame function below it)
        var lib = AddressLibrary.Parse(V5(new Dictionary<int, uint> { [36544] = 0x6E4C20, [63589] = 0xBCF480 }));
        var dir = Directory.CreateTempSubdirectory("concord-leanhooks-").FullName;
        try
        {
            File.Copy(Path.Combine(Fixtures.Dir, "diagnose", "recorders", "SKSE", LeanCrashHelper.HooksFile), Path.Combine(dir, LeanCrashHelper.HooksFile));
            var h = LeanCrashHelper.ReadHooks(Path.Combine(dir, LeanCrashHelper.HooksFile));
            Assert.Equal(5, h.Hooks.Count, "five hooks");
            Assert.Equal(new DateTime(2026, 12, 20, 6, 24, 27), h.At, "the crash time");
            var r = HookMap.Build([("MultithreadedPhysicsNG.dll", "Multithreaded Physics NG", Path.Combine(dir, "none.dll"))], lib, "test", "1.7.104.0",
                dir, new DateTime(2026, 12, 20, 12, 0, 0), null);
            var site = r.Sites.Single(s => s.Dll == "MultithreadedPhysicsNG.dll");
            Assert.Equal((63589ul, (uint?)0x7C, "applied", LeanCrashHelper.HooksFile), (site.Id, site.Offset, site.Status, site.Log), "SkyrimSE.exe+BCF4FC = ID 63589 +0x7C, a real hook");
            Assert.Contains("seen at the crash of 2026-12-20 06:24:27", site.Line, "named with its crash");
            var c = r.Clashes.Single(x => x.Id == 36544);
            Assert.Equal("conflict", c.Strength, "HitchHunter and Outfit Distributor both hook the frame function");
            Assert.Equal("HitchHunter.dll|OutfitDistributor.dll", string.Join("|", c.Dlls.Order()), "the two DLLs");
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---------------------------------------------------------------- session report

    [Test]
    public static void Sessions_come_from_blackbox_and_papyrus_with_how_each_ended()
    {
        var s = SessionReport.Sessions(MyGames());
        Assert.Equal("2026-12-18_01-48|2026-12-18_12-44|2026-12-18_16-55", string.Join("|", s.Select(x => x.Id)), "three sessions");
        Assert.Equal("Papyrus.1.log", Path.GetFileName(s[1].Papyrus), "Papyrus log matched by its own time stamps");
        Assert.Contains("DID NOT end cleanly", s[0].EndedNote ?? "", "the next launch's BlackBox says how it ended");
        Assert.Equal(s[2], SessionReport.Pick(s, "1"), "1 = newest");
        Assert.Equal(s[1], SessionReport.Pick(s, "2026-12-18_12-44"), "by id");
        Assert.Equal(new DateTime(2026, 12, 18, 10, 8, 0), SessionReport.When("10:08", new DateTime(2026, 12, 18, 9, 0, 0)), "HH:mm on the day of reference");
    }

    [Test]
    public static void Session_report_groups_errors_measures_timings_and_diffs()
    {
        var mg = MyGames();
        var sessions = SessionReport.Sessions(mg);
        // a mod's own DLL log and timing lines come from a rules pack (Fixtures\diagnose\pack)
        var old = Concord.Core.Util.PrivatePack.Override;
        SessionRules rules;
        try { Concord.Core.Util.PrivatePack.Override = [Fx("pack")]; rules = SessionRules.Load(null); }
        finally { Concord.Core.Util.PrivatePack.Override = old; }
        var cur = SessionReport.Summarize(mg, sessions[2], null, null, rules, [], skyrimNet: false);
        Assert.Equal(3, cur.Papyrus!.Events, "error / warning events (load noise apart)");
        Assert.Equal(2, cur.Papyrus.Groups.Count, "grouped by message + top frame");
        Assert.Equal(2, cur.Papyrus.Groups[0].Count, "the biggest group first (SetDetailStrength x2)");
        Assert.Equal(2, cur.Papyrus.LoadGroups, "load-time lines apart (native replaced, frame from the save)");
        Assert.True(cur.Papyrus.StaleFrames.Contains("MyMod_PresetShading..Apply"), "own functions resumed from the save");
        Assert.Equal(651.0, cur.Papyrus.Timings["Hourly pass total"][""].Max, "hourly pass total");
        Assert.Equal(5100.0, cur.Papyrus.Timings["Deco draw chars"]["History"].Max, "deco view chars");
        Assert.Equal(18.8, Math.Round(cur.Papyrus.Timings["People look rows s"][""].Avg, 1), "scaled ms -> s");
        Assert.Equal("NOT APPLIED", cur.Dlls.First(d => d.Name == "DoorPathNullCellFix").State, "DLL state");
        Assert.Contains("overwritten by a later launch", cur.Dlls.First(d => d.Name == "MyModPathingGuard").State, "an older log");
        Assert.Equal(1, cur.Hangs.Count, "the 17:00 hang");
        Assert.Equal("cetweaks.dll|OutfitBodyMorphOffset.dll|EngineFixes.dll", string.Join("|", cur.Hangs[0].ModsOnMainChain), "mods on the main chain");
        Assert.Equal("NEW", cur.Hangs[0].Family, "no known hang family");
        Assert.Equal(111.0, cur.BlackBox!.StartupSeconds, "startup");
        var md = SessionReport.Render(cur, rules);
        Assert.Contains("(known: every launch, handled", md, "a known first-chance exception");
        Assert.Contains("views at/over 4096 chars", md, "the deco alert");
        var prev = SessionReport.Previous(sessions, sessions[2], null);
        Assert.Equal(sessions[1], prev, "the last earlier session with a Papyrus log");
        var d = SessionReport.Diff(cur, SessionReport.Summarize(mg, prev!, null, null, rules, [], skyrimNet: false), rules);
        Assert.Equal(1, d.NewGroups, "one new group (the None assignment)");
        Assert.Equal(1, d.GoneGroups, "one gone (GetTargetActor)");
        Assert.True(d.Timing.Any(t => t.StartsWith("Hourly pass total: avg 651", StringComparison.Ordinal)), $"timing diff ({string.Join(" / ", d.Timing)})");
    }

    [Test]
    public static void Crashes_get_their_family_and_stored_verdict()
    {
        var mg = MyGames();
        var rules = SessionRules.Load(null);
        var s = SessionReport.Sessions(mg)[0];
        var verdicts = new List<CrashVerdict> { new() { Signature = "EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+01B4D9F", Verdict = "fixed", At = "2026-12-18T01:00:00" } };
        var r = SessionReport.Summarize(mg, s, null, null, rules, verdicts, skyrimNet: false);
        var c = r.Crashes.Single();
        Assert.Equal("D", c.Family, "family D (door path null cell)");
        Assert.Equal("fixed", c.Verdict, "its stored verdict");
        Assert.True(c.Reopened, "a crash after 'fixed' reopens it");
        Assert.Contains("CRASH (D)", r.Ended, "how the session ended");
        // concord crashes: the same family on the triage group
        var report = CrashLogs.Triage(Path.Combine(mg, "SKSE"), CrashLogs.Read(Path.Combine(mg, "SKSE")), null);
        CrashLogs.Families(report, rules.CrashFamilies);
        Assert.Equal("D", report.Groups.Single().Family, "crashes: family on the group");
    }

    [Test]
    public static void Trainwreck_logs_and_a_call_into_no_module_are_read()
    {
        var skse = Path.Combine(MyGames(), "SKSE");
        var tw = Directory.CreateDirectory(Path.Combine(skse, CrashLogs.TrainwreckFolder)).FullName;
        // Trainwreck 1.4: its own folder, the time only in the file name, a "SkyrimSE v" header, "[0 ]" frames
        File.WriteAllText(Path.Combine(tw, "2026-12-18-02-30-00.log"), string.Join("\n",
            "SkyrimSE v1.6.1170", "trainwreck v1.4.0", "",
            "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF60C0CFDD3 SkyrimSE.exe+026FDD3", "",
            "SYSTEM SPECS:", "    OS: Windows", "",
            "PROBABLE CALL STACK:",
            "    [0 ] 0x7FF60C0CFDD3 SkyrimSE.exe+026FDD3", "        mov dword ptr [rax+134h],3F800000h",
            "    [1 ] 0x7FFFA6E9FB90 po3_PapyrusExtender.dll+00EFB90 RE::TES::ForEachReferenceInRange", "        test rax,rax", "",
            "REGISTERS:", "    RAX 0x0                (size_t)", "",
            "SCRIPT EXTENDER PLUGINS:", "    po3_PapyrusExtender.dll          v5.6.1", "    SmoothCam.dll                    v1.6", ""));
        // Crash Logger: a bad code pointer called from SkyrimSE.exe+015502D (Crash Fix Compendium's second StaleItemRows form)
        File.WriteAllText(Path.Combine(skse, "crash-2026-12-18-02-40-00.log"), string.Join("\n",
            "CRASH TIME: 2026-12-18 02:40:00", "Skyrim SSE v1.6.1170", "CrashLoggerSSE v1-17-0-0", "",
            "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x2B4A6C3D7E0", "",
            "CALL STACK ([P]robable / [S]tack scan):",
            "\t[ 0][P] 0x2B4A6C3D7E0",
            "\t[ 1][P] 0x7FF79450502D   SkyrimSE.exe+015502D\tmov rax, [rbx] |  ExtraDataList_CopyInventoryExtras",
            "\t[ 2][P] 0x7FF795123456   SkyrimSE.exe+0B3F2A0\tcall rax |  Inventory3DManager::LoadInventoryItem", ""));
        var logs = CrashLogs.Read(skse);
        Assert.Equal("crash-2026-12-18-02-00-15.log,Crashlogs/2026-12-18-02-30-00.log,crash-2026-12-18-02-40-00.log",
            string.Join(",", logs.Select(l => l.File)), "both folders, by the time in the name");
        var t = logs[1];
        Assert.Equal("SkyrimSE v1.6.1170", t.Game, "Trainwreck's game line");
        Assert.Equal("SkyrimSE.exe+026FDD3", t.Location, "where");
        Assert.Equal("mov dword ptr [rax+134h],3F800000h", t.Instruction, "the line under frame 0");
        Assert.Equal(new DateTime(2026, 12, 18, 2, 30, 0), t.Time, "the time from the file name");
        Assert.Equal("SkyrimSE.exe,po3_PapyrusExtender.dll", string.Join(",", t.Stack), "its frames");
        Assert.True(t.SksePlugins.Contains("SmoothCam.dll"), "its SCRIPT EXTENDER PLUGINS list");
        var h = logs[2];
        Assert.Equal("SkyrimSE.exe+015502D", h.Location, "a call into no module: the first frame that names one");
        Assert.True(h.Instruction?.StartsWith("called 0x2B4A6C3D7E0", StringComparison.Ordinal) == true, "said so");
        var fixes = KnownFixes.Load();
        string Ids(CrashLog l) => string.Join(",", KnownFixes.ForCrash(fixes, l.Location, () => File.ReadAllText(Path.Combine(skse, l.File))).Select(f => f.Id));
        Assert.Equal("cs-enable-light", Ids(t), "Chicken Soup on a 1.6.1170 Trainwreck log");
        Assert.Equal("cfc-stale-item-rows", Ids(h), "the StaleItemRows heap form");
        var report = CrashLogs.Triage(skse, logs, null);
        Assert.Equal(3, report.Parsed, "all three read");
        Assert.Contains("Crashlogs/2026-12-18-02-30-00.log", CrashLogs.Render(report), "the Trainwreck log in the report");
        // concord session: the same crashes, with the time from the name and the known fix first
        var s = SessionReport.Crashes(skse, null, null, SessionRules.Load(null), null);
        Assert.Equal("2026-12-18 02:00:15,2026-12-18 02:30:00,2026-12-18 02:40:00", string.Join(",", s.Select(c => c.Time)), "session: all three");
        Assert.Equal("Crashlogs/2026-12-18-02-30-00.log", s[1].File, "session: the Trainwreck file");
        Assert.True(s[1].KnownFixes.Any(k => k.Contains("Chicken Soup", StringComparison.Ordinal)), $"session: the known fix ({string.Join(" / ", s[1].KnownFixes)})");
    }

    // ---------------------------------------------------------------- save health

    private static void S(BinaryWriter w, string s) { w.Write((ushort)s.Length); w.Write(Encoding.Latin1.GetBytes(s)); }

    /// <summary>A save with one script (ScriptA, member MyText), one instance whose member holds a 5000-byte string, a
    /// 3900-byte string nobody holds, no stacks; LZ4 (ct 2) or none (ct 0).</summary>
    internal static byte[] Save(ushort ct)
    {
        var pap = new MemoryStream();
        var p = new BinaryWriter(pap);
        p.Write((ushort)6);
        string[] strings = ["ScriptA", "Quest", "MyText", new string('x', 5000), new string('y', 3900), "String"];
        p.Write(strings.Length);
        foreach (var s in strings) S(p, s);
        p.Write(1u); p.Write((ushort)0); p.Write((ushort)1); p.Write(1u); p.Write((ushort)2); p.Write((ushort)5);   // script ScriptA : Quest { MyText }
        p.Write(1u); p.Write(0x1234UL); p.Write((ushort)0); p.Write((ushort)0); p.Write((ushort)0); p.Write(new byte[3]); p.Write((byte)0);
        p.Write(0u); p.Write(0u);          // references, arrays
        p.Write(0u); p.Write(0u);          // Papyrus runtime, active scripts
        p.Write(0x1234UL); p.Write((byte)0); p.Write((ushort)0); p.Write(0u); p.Write(1u); p.Write((byte)2); p.Write((ushort)3);   // MyText = string #3
        p.Write(0u); p.Write(0u); p.Write(0u);   // queued calls, suspended x2
        var papyrus = pap.ToArray();

        var body = new MemoryStream();
        var bw = new BinaryWriter(body);
        bw.Write((byte)78);
        bw.Write(0u);                       // plugin info size
        var q = 1 + 4 + 100;
        var table = new uint[25];
        table[2] = (uint)q;                 // delta 0
        table[5] = (uint)q;                 // global data table 3 right after the table
        table[8] = 0;                       // one entry (the count is one short)
        table[9] = 7;                       // change forms
        foreach (var t in table) bw.Write(t);
        bw.Write(1001u); bw.Write((uint)papyrus.Length); bw.Write(papyrus);
        var raw = body.ToArray();

        var f = new MemoryStream();
        var fw = new BinaryWriter(f);
        fw.Write(Encoding.ASCII.GetBytes("TESV_SAVEGAME"));
        fw.Write(14u);
        fw.Write(12u); fw.Write(1u); fw.Write(1u); fw.Write(ct);
        fw.Write(new byte[4]);              // 1x1 screenshot
        if (ct == 0) fw.Write(raw);
        else
        {
            var packed = new byte[K4os.Compression.LZ4.LZ4Codec.MaximumOutputSize(raw.Length)];
            var n = K4os.Compression.LZ4.LZ4Codec.Encode(raw, 0, raw.Length, packed, 0, packed.Length);
            fw.Write((uint)raw.Length); fw.Write((uint)n); fw.Write(packed, 0, n);
        }
        return f.ToArray();
    }

    private static byte[] CoSaveWithStorage()
    {
        var text = Encoding.Latin1.GetBytes("1 20 2 mymod.ppl.name Abc sn.mem\x07x Defg");
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("SKSE")); w.Write(1u); w.Write(0x02030010u); w.Write(0x01070680u); w.Write(1u);
        w.Write(0x424510A2u); w.Write(1u); w.Write((uint)(12 + text.Length));
        w.Write((uint)('S' << 24 | 'T' << 16 | 'R' << 8 | 'V')); w.Write(1u); w.Write((uint)text.Length); w.Write(text);
        return ms.ToArray();
    }

    [Test]
    public static void Save_health_finds_long_strings_their_holder_and_storage()
    {
        foreach (ushort ct in new ushort[] { 0, 2 })
        {
            var dir = Directory.CreateTempSubdirectory("concord-save-").FullName;
            var ess = Path.Combine(dir, "Save1.ess");
            File.WriteAllBytes(ess, Save(ct));
            File.WriteAllBytes(Path.ChangeExtension(ess, ".skse"), CoSaveWithStorage());
            var r = SaveHealth.Check(ess, new SaveThresholds(), ["mymod", "sn"]);
            Assert.Null(r.ParseError, $"ct {ct}: parsed whole");
            Assert.Equal("WILL CRASH", r.Verdict, $"ct {ct}: verdict");
            Assert.Equal(5000, r.LongStrings.Single().Bytes, "the long string");
            Assert.Equal("member ScriptA.MyText", r.LongStrings[0].HeldBy.Single(), "held by the script member");
            Assert.Equal("(no live holder found)", r.NearStrings.Single().HeldBy.Single(), "the near one, unheld");
            Assert.Equal(1, r.InstancesByScript.Single().Count, "one ScriptA instance");
            Assert.Equal(7, r.ChangeForms, "change forms");
            Assert.Equal(2L, r.Storage!.Families.Sum(f => f.Keys), "two StorageUtil keys");
            Assert.True(r.Storage.Prefixes.Any(x => x.Name == "mymod.ppl") && r.Storage.Families.Any(x => x.Name == "sn.*"), "prefix mymod.ppl, family sn.*");
            Assert.False(SaveHealth.Render(r).Contains("xxxx"), "the string's text is never shown");
        }
    }

    [Test]
    public static void Save_compare_names_what_grew()
    {
        var dir = Directory.CreateTempSubdirectory("concord-save-").FullName;
        var a = Path.Combine(dir, "A.ess");
        var b = Path.Combine(dir, "B.ess");
        File.WriteAllBytes(a, Save(0));
        File.WriteAllBytes(b, Save(2));
        File.WriteAllBytes(Path.ChangeExtension(b, ".skse"), CoSaveWithStorage());
        var md = SaveHealth.Compare(SaveHealth.Check(a, new SaveThresholds(), ["mymod"]), SaveHealth.Check(b, new SaveThresholds(), ["mymod"]));
        Assert.Contains("| mymod.ppl |", md, "a new StorageUtil prefix");
        Assert.Contains("co-save none ->", md, "co-save then / now");
    }

    // ---------------------------------------------------------------- ledger + bisect

    [Test]
    public static void Ledger_imports_notes_change_lines_only_without_quotes()
    {
        var e = Ledger.ImportNotes(Fx("notes.md"), 2026);
        Assert.Equal("deploy|deploy|setting|update|setting|revert", string.Join("|", e.Select(x => x.Kind)), "change lines and their kinds");
        Assert.Equal("2026-12-18T01:35:00", e[0].When, "a section's time");
        Assert.False(e[0].Approx, "an exact heading time");
        Assert.Equal("2026-12-18T16:50:00", e[2].When, "16:5x");
        Assert.True(e[2].Approx, "16:5x is rough");
        Assert.Equal("D:/Mods/Backups/foo_ini_1218", e[2].Backup, "backup path");
        Assert.Equal("user", e[2].Source, "the user's word");
        Assert.Equal("2026-12-18T17:10:00", e[4].When, "a bullet without a time: its section's last time");
        Assert.Equal(("cetweaks_user.ini", "69111cfc", "800d067c"), (e[4].Files[0].Path, e[4].Files[0].Old, e[4].Files[0].New), "file with old -> new sha");
        Assert.Contains("Deploy now", File.ReadAllText(Fx("notes.md")), "the fixture quotes the user");
        Assert.False(e.Any(x => (x.What + x.Why).Contains("Deploy now")), "quoted words are never copied");
        Assert.False(e.Any(x => x.What.Contains("asked") || x.What.Contains("tame")), "a question and a play line are no changes");
    }

    [Test]
    public static void Ledger_appends_once_and_reads_a_window()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("concord-ledger-").FullName, "ledger", "changes.jsonl");
        var e = Ledger.ImportNotes(Fx("notes.md"), 2026);
        Assert.Equal(e.Count, Ledger.Append(file, e).Count, "first import: all");
        Assert.Equal(0, Ledger.Append(file, Ledger.ImportNotes(Fx("notes.md"), 2026)).Count, "second import: none (same ids)");
        var tmp = Path.Combine(Path.GetDirectoryName(file)!, "x.dll");
        File.WriteAllText(tmp, "abc");
        var rec = Ledger.Make("deploy", "x.dll 1.0", new DateTime(2026, 12, 18, 18, 0, 0), [tmp], ["aa11"], "test", "lead", null);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", rec.Files[0].New, "new sha256 read from the file");
        Ledger.Append(file, [rec]);
        var lines = File.ReadAllLines(file);
        Assert.Equal(e.Count + 1, lines.Length, "one line per entry, appended");
        var w = Ledger.Between(Ledger.Read(file), new DateTime(2026, 12, 18, 17, 0, 0), new DateTime(2026, 12, 18, 23, 0, 0));
        Assert.Equal("update|setting|revert|deploy", string.Join("|", w.Select(x => x.Kind)), "the window 17:00-23:00 in time order");
        try { Ledger.Make("oops", "x", DateTime.Now, [], [], null, "lead", null); Assert.True(false, "a bad kind is refused"); }
        catch (InvalidOperationException) { }
    }

    [Test]
    public static void Ledger_reads_mo2_modlist_backups_as_changes()
    {
        var src = Fx("profile");
        var dir = Path.Combine(Directory.CreateTempSubdirectory("concord-profile-").FullName, "Test Profile");
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dir, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
        File.SetLastWriteTime(Path.Combine(dir, "modlist.txt"), new DateTime(2026, 12, 18, 14, 0, 0));
        File.SetLastWriteTime(Path.Combine(dir, "plugins.txt.bak_test_1218"), new DateTime(2026, 12, 18, 13, 30, 0));
        var e = Ledger.ImportMo2(dir);
        Assert.Equal(3, e.Count, $"two modlist changes and a backup point ({string.Join(" / ", e.Select(x => x.What))})");
        Assert.Contains("on 1 (Mod C); off 1 (Mod B)", e[0].What, "12:00 -> 13:00");
        Assert.Contains("backup of plugins.txt", e[1].What, "the .bak copy");
        Assert.Contains("added 1 (Mod E); moved 1 (Mod D)", e[2].What, "13:00 -> modlist.txt now");
        Assert.True(e.All(x => x.Kind == "mo2" && x.Approx), "mo2, rough times");
    }

    [Test]
    public static void Bisect_ranks_the_change_that_touches_the_symptom_first()
    {
        var mg = MyGames();
        var sessions = SessionReport.Sessions(mg);
        var rules = SessionRules.Load(null);
        var bad = SessionReport.Summarize(mg, sessions[2], null, null, rules, [], skyrimNet: false);
        var hooks = new HookReport { Clashes = [new HookClash("likely", 30933, 0x64, ["DoorPathNullCellFix.dll", "cetweaks.dll"], "test")] };
        var terms = Bisect.Symptom(bad, null, hooks, []);
        Assert.True(terms.Any(t => t.Text == "doorpathnullcellfix.dll" && t.From.Contains("NOT APPLIED")), "the DLL not applied");
        Assert.True(terms.Any(t => t.Text == "cetweaks.dll" && t.From.Contains("hook map")), "the other DLL on its id, from the hook map");
        var changes = Ledger.ImportNotes(Fx("notes.md"), 2026).Where(e => e.Kind != "revert").ToList();
        var rows = Bisect.Rank(changes, terms, sessions[2].Start);
        Assert.Equal("cetweaks_user.ini", rows[0].Entry.Files[0].Path, "the CE Tweaks ini change first");
        Assert.Contains("a setting file of cetweaks.dll", rows[0].Reasons[0], "why");
        var steps = Bisect.Steps(rows);
        Assert.Contains("Undo the top suspect", steps[0], "step 1: the top suspect alone");
        Assert.True(steps.Count >= 2 && steps[1].Contains("earlier half"), "then halves");
        Assert.Contains("no change in the ledger", Bisect.Steps([])[0], "nothing to bisect");
    }

    [Test]
    public static void Help_lists_the_new_commands()
    {
        foreach (var cmd in new[] { "ledger", "bisect", "hooks", "session", "saves" })
        {
            var sw = new StringWriter();
            var old = Console.Out;
            Console.SetOut(sw);
            try { Assert.Equal(0, Concord.Cli.Program.Dispatch(["help", cmd]), $"help {cmd}"); }
            finally { Console.SetOut(old); }
            Assert.Contains("concord " + cmd, sw.ToString(), $"usage of {cmd}");
        }
    }
}
