using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>Duke's Cell Bisect at object level (concord bisect objects, PORTS P4): synthetic plugins built byte by byte in
/// temp folders; candidate filtering and FormID order, a full hunt to a known bad object in ceil(log2 n) rounds, baseline
/// not reproduced, stop, the round plugin and its verifier, refusals, the enable-parent note and the CLI.</summary>
public static class CellObjectBisectTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("concord-objbisect-").FullName;

    private static byte[] Ref(string sig, uint id, uint baseRaw, uint flags = 0, params byte[][] extra) =>
        Record(sig, id, Cat([Sub("EDID", Z($"Obj{id:X}")), Sub("NAME", U32(baseRaw)), .. extra, Sub("DATA", F32(1, 2, 3, 0, 0, 0))]), flags);

    private static byte[] Room(uint cell, string edid) => Cat(Sub("EDID", Z(edid)), Sub("DATA", new byte[] { 1, 0 }));

    /// <summary>Skyrim.esm: a rock, the XMarker (0x3B), TestRoom (0x900) with refs of every kind and state, and OtherRoom;
    /// Mod.esp overrides TestRoom: re-enables one ref, deletes one, disables one, and adds two of its own.</summary>
    private static string Filtering(string d)
    {
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))), Record("STAT", 0x3B, Sub("EDID", Z("XMarker"))))
            .Interior(0x900, Room(0x900, "TestRoom"),
                Ref("REFR", 0x1005, 0x800), Ref("ACHR", 0x1001, 0x800), Ref("PGRE", 0x1003, 0x800),
                Ref("REFR", 0x1002, 0x800, EspRecord.FlagDeleted), Ref("REFR", 0x1004, 0x800, EspRecord.FlagInitiallyDisabled),
                Ref("ACRE", 0x1006, 0x800), Ref("PHZD", 0x1007, 0x800),
                Ref("REFR", 0x1008, 0x800, EspRecord.FlagInitiallyDisabled),   // Mod.esp enables it
                Ref("REFR", 0x1009, 0x800),                                    // Mod.esp deletes it
                Ref("REFR", 0x100A, 0x800))                                    // Mod.esp disables it
            .Save(d, "Skyrim.esm");
        new EspBuilder().Master("Skyrim.esm")
            .Interior(0x910, Room(0x910, "OtherRoom"), Ref("REFR", 0x01000801, 0x800))
            .Save(d, "Other.esp");
        new EspBuilder().Master("Skyrim.esm")
            .Interior(0x900, Room(0x900, "TestRoom"),
                Ref("REFR", 0x01000802, 0x800), Ref("PMIS", 0x01000801, 0x800),
                Ref("REFR", 0x1008, 0x800), Ref("REFR", 0x1009, 0x800, EspRecord.FlagDeleted), Ref("REFR", 0x100A, 0x800, EspRecord.FlagInitiallyDisabled))
            .Save(d, "Mod.esp");
        return d;
    }

    private static readonly string[] FilterNames = ["Skyrim.esm", "Other.esp", "Mod.esp"];

    private static XfixLoadOrder Order(string d, params string[] names) => XfixLoadOrder.Build(names.Select(n => (n, Path.Combine(d, n))));

    /// <summary>Skyrim.esm with n refs in TestRoom (0x900), FormIDs 0x2000 + i, written in reverse; refs of several kinds.</summary>
    private static string Big(string d, int n, params byte[][] more)
    {
        string[] sigs = ["REFR", "ACHR", "PGRE", "PMIS", "PARW", "PBEA", "PFLA", "PCON", "PBAR", "PHZD"];
        var refs = Enumerable.Range(0, n).Reverse().Select(i => Ref(sigs[i % sigs.Length], (uint)(0x2000 + i), 0x800)).Concat(more).ToArray();
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))), Record("STAT", 0x3B, Sub("EDID", Z("XMarker"))))
            .Interior(0x900, Room(0x900, "TestRoom"), refs)
            .Save(d, "Skyrim.esm");
        return d;
    }

    /// <summary>Plays the tester: the problem shows while the bad object is on.</summary>
    private static int Hunt(ObjectBisectState s, string bad, Action<ObjectBisectState>? each = null)
    {
        var rounds = 0;
        CellObjectBisect.Answer(s, good: false);   // baseline: it shows with everything on
        while (!s.Done)
        {
            rounds++;
            each?.Invoke(s);
            var off = CellObjectBisect.Disabled(s).Select(c => c.FormId).ToHashSet();
            CellObjectBisect.Answer(s, good: off.Contains(bad));
            Assert.True(rounds < 40, "the hunt ends");
        }
        return rounds;
    }

    [Test]
    public static void Candidates_are_winning_enabled_placed_refs_in_formid_order()
    {
        var d = Filtering(Dir());
        try
        {
            var lo = Order(d, FilterNames);
            var scan = CellObjectBisect.Scan(lo, "TestRoom");
            Assert.Null(scan.Error, "the cell is found by editor ID");
            var ids = scan.Candidates.Select(c => c.FormId).ToList();
            Assert.Equal("00001001|00001003|00001005|00001007|00001008|02000801|02000802", string.Join("|", ids),
                "ACHR, PGRE, REFR, PHZD, the re-enabled ref, then Mod.esp's own: sorted by load-order FormID");
            Assert.Equal(2, scan.Deleted, "deleted in Skyrim.esm, deleted by Mod.esp");
            Assert.Equal(2, scan.Disabled, "already disabled, disabled by Mod.esp");
            Assert.Equal(1, scan.OtherSigs, "ACRE is not one of Duke's signatures");
            var reenabled = scan.Candidates.Single(c => c.FormId == "00001008");
            Assert.Equal("Mod.esp", reenabled.Plugin, "the winning override is the version used");
            Assert.Equal("PMIS", scan.Candidates.Single(c => c.FormId == "02000801").Sig, "Mod.esp's own 0x801 (Other.esp's 0x801 is another cell)");
            Assert.Equal("00000800", reenabled.Base, "base object resolved");
            Assert.Equal("001008:Skyrim.esm", reenabled.Id, "houseCARL id");

            Assert.Equal(scan.Cell, CellObjectBisect.Scan(lo, "00000900").Cell, "by load-order FormID");
            Assert.Equal(scan.Cell, CellObjectBisect.Scan(lo, "000900:Skyrim.esm").Cell, "by houseCARL id");
            Assert.Contains("no cell", CellObjectBisect.Scan(lo, "NoSuchRoom").Error ?? "", "an unknown cell");
            var other = CellObjectBisect.Scan(lo, "OtherRoom");
            Assert.Equal("01000801", other.Candidates.Single().FormId, "Other.esp's ref in its own cell (second full plugin)");
        }
        finally { Directory.Delete(d, true); }
    }

    [Test]
    public static void A_hunt_isolates_the_bad_object_in_log2_rounds()
    {
        foreach (var (n, badIndex) in new[] { (100, 37), (100, 0), (100, 99), (1000, 613), (2, 1), (3, 2) })
        {
            var d = Big(Dir(), n);
            try
            {
                var lo = Order(d, "Skyrim.esm");
                var scan = CellObjectBisect.Scan(lo, "TestRoom");
                Assert.Equal(n, scan.Candidates.Count, "every ref is a candidate");
                Assert.True(scan.Candidates.Select(c => c.FormId).SequenceEqual(scan.Candidates.Select(c => c.FormId).Order(StringComparer.Ordinal)),
                    "sorted by FormID although the file holds them in reverse");
                var s = CellObjectBisect.Start(lo, scan, "TestRoom");
                Assert.Equal(ObjectBisectPhase.Baseline, s.Pending!.Phase, "baseline first");
                Assert.Equal(0, CellObjectBisect.Disabled(s).Count, "the baseline switches nothing off");
                var bad = $"{0x2000 + badIndex:X8}";
                var rounds = Hunt(s, bad, st =>
                {
                    Assert.Equal((st.Pending!.Suspects + 1) / 2, st.Pending.Off, "half the suspects off");
                    Assert.Contains($"Round {st.Pending.Number}: {st.Pending.Off} of {st.Pending.Suspects} objects off; answer good or bad",
                        CellObjectBisect.Progress(st), "plain-word progress");
                });
                Assert.Equal(ObjectBisectStatus.Isolated, s.Status, $"n={n}: isolated");
                Assert.Equal(bad, s.Result!.Culprit, $"n={n}: the bad object");
                Assert.True(rounds <= CellObjectBisect.ExpectedRounds(n) && rounds >= CellObjectBisect.ExpectedRounds(n) - 1,
                    $"n={n}: {rounds} rounds vs ceil(log2 n) = {CellObjectBisect.ExpectedRounds(n)}");
                Assert.Contains("Culprit:", s.Result.Say, "in words");
                Assert.Null(s.Result.EnableParentNote, "a plain rock: no enable-parent note");
            }
            finally { Directory.Delete(d, true); }
        }
        Assert.Equal(7, CellObjectBisect.ExpectedRounds(100), "100 objects: 7 rounds");
        Assert.Equal(14, CellObjectBisect.ExpectedRounds(16000), "16,000 objects: 14 rounds (Duke's 10-14)");
    }

    [Test]
    public static void Baseline_that_does_not_reproduce_is_inconclusive_and_stop_lists_the_rollback()
    {
        var d = Big(Dir(), 20);
        try
        {
            var lo = Order(d, "Skyrim.esm");
            var s = CellObjectBisect.Start(lo, CellObjectBisect.Scan(lo, "TestRoom"), "TestRoom");
            CellObjectBisect.Answer(s, good: true);
            Assert.Equal(ObjectBisectStatus.Inconclusive, s.Status, "the problem never showed");
            Assert.Equal("not-reproduced", s.Result!.Kind, "kind");
            Assert.True(s.Done, "over");
            var threw = false;
            try { CellObjectBisect.Answer(s, good: false); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "no answers after the end");

            var t = CellObjectBisect.Start(lo, CellObjectBisect.Scan(lo, "TestRoom"), "TestRoom");
            CellObjectBisect.Answer(t, good: false);
            var fake = Path.Combine(d, CellObjectBisect.PluginName);
            File.WriteAllBytes(fake, [1]);
            t.Written.Add(fake);
            CellObjectBisect.Stop(t, "out of time");
            Assert.Equal(ObjectBisectStatus.Aborted, t.Status, "aborted");
            Assert.Null(t.Pending, "nothing pending");
            Assert.Contains("out of time", t.Result!.Say, "the note");
            Assert.True(t.Result.RollBack.Any(r => r.Contains(CellObjectBisect.PluginName)), "the round plugin is on the rollback list");
            Assert.True(t.Result.RollBack.Any(r => r.Contains("never changed the MO2 profile")), "and says nothing else was changed");
            Assert.True(File.Exists(fake), "stop deletes nothing by itself");

            new EspBuilder().Interior(0x900, Room(0x900, "Empty")).Save(d, "Empty.esm");
            var e = Order(d, "Empty.esm");
            var none = CellObjectBisect.Start(e, CellObjectBisect.Scan(e, "Empty"), "Empty");
            Assert.Equal(ObjectBisectStatus.Inconclusive, none.Status, "no objects: nothing to hunt");
            Assert.Equal("no-objects", none.Result!.Kind, "kind");
        }
        finally { Directory.Delete(d, true); }
    }

    [Test]
    public static void Round_plugin_disables_exactly_the_rounds_half_and_verifies()
    {
        var d = Filtering(Dir());
        try
        {
            var lo = Order(d, FilterNames);
            var s = CellObjectBisect.Start(lo, CellObjectBisect.Scan(lo, "TestRoom"), "TestRoom");
            Assert.Equal(0, CellObjectBisect.BuildRoundPlugin(lo, s).Bytes.Length, "nothing to write for the baseline");
            CellObjectBisect.Answer(s, good: false);
            var off = CellObjectBisect.Disabled(s);
            Assert.Equal("00001001|00001003|00001005|00001007", string.Join("|", off.Select(c => c.FormId)), "the first half of 7");
            var plan = CellObjectBisect.BuildRoundPlugin(lo, s);
            Assert.Equal(0, plan.Problems.Count, string.Join("; ", plan.Problems));
            Assert.Equal("Skyrim.esm", string.Join("|", plan.Masters), "only the plugin named: minimal masters");
            Assert.Equal(1 + 4 + 5, plan.HedrCount, "CELL + 4 refs + the CELL, block, sub-block, children and temporary groups");
            var v = CellObjectBisect.Verify(plan.Bytes, plan.Raw);
            Assert.True(v.Ok, string.Join("; ", v.Problems));
            Assert.Equal(4, v.Refs, "four refs read back");

            var path = Path.Combine(d, "out", CellObjectBisect.PluginName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Assert.Null(CellObjectBisect.Refusal(path, lo, replace: false), "a new file is fine");
            CellObjectBisect.Write(path, plan.Bytes, replace: false);
            Assert.True(CellObjectBisect.IsOwnRoundPlugin(path), "marked as Concord's round plugin");
            var recs = new List<EspRecord>();
            Assert.True(EspRecords.Walk(path, null, recs.Add), "walks to its end");
            var refs = recs.Where(r => r.Signature != "CELL").ToList();
            Assert.Equal(4, refs.Count, "four overrides");
            Assert.True(refs.All(r => r.InitiallyDisabled && !r.Deleted), "each Initially Disabled, none deleted");
            Assert.True(refs.All(r => r.ParentCell == 0x900), "inside TestRoom");
            var achr = refs.Single(r => r.FormId == 0x1001);
            Assert.Equal("ACHR", achr.Signature, "signature kept");
            Assert.Equal(3f, BinaryPrimitives.ReadSingleLittleEndian(achr.Sub(EspRecords.Sig("DATA"))!.Value.Span[8..]), "position unchanged");
            Assert.Equal("TestRoom", recs.Single(r => r.Signature == "CELL").Text(EspRecords.Sig("EDID")), "the cell copied as it wins");
            Assert.True(EspHeader.Read(path).Masters.SequenceEqual(["Skyrim.esm"]), "TES4 masters");

            // the next round's plugin replaces it, only with --replace
            CellObjectBisect.Answer(s, good: false);
            var plan2 = CellObjectBisect.BuildRoundPlugin(lo, s);
            Assert.Equal("00001008|02000801", string.Join("|", plan2.Refs), "the next half: Mod.esp's version and Mod.esp's own");
            Assert.Equal("Skyrim.esm|Mod.esp", string.Join("|", plan2.Masters), "masters in load order");
            Assert.Contains("--replace", CellObjectBisect.Refusal(path, lo, replace: false) ?? "", "an existing file needs --replace");
            Assert.Null(CellObjectBisect.Refusal(path, lo, replace: true), "its own round plugin may be replaced");
            CellObjectBisect.Write(path, plan2.Bytes, replace: true);
            Assert.True(CellObjectBisect.Verify(File.ReadAllBytes(path), plan2.Raw).Ok, "the replaced file verifies");
            Assert.False(CellObjectBisect.Verify(File.ReadAllBytes(path), plan.Raw).Ok, "and holds this round's objects, not last round's");

            // the verifier catches damage
            var b = (byte[])plan2.Bytes.Clone();
            var at = FindRecord(b, plan2.Raw[0]);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 8), 0);
            Assert.True(CellObjectBisect.Verify(b, plan2.Raw).Problems.Any(p => p.Contains("not Initially Disabled")), "a cleared flag");
            Assert.False(CellObjectBisect.Verify(plan2.Bytes[..^3], plan2.Raw).Ok, "a cut-off file");
            var hedr = (byte[])plan2.Bytes.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(hedr.AsSpan(24 + 6 + 4), 99);
            Assert.True(CellObjectBisect.Verify(hedr, plan2.Raw).Problems.Any(p => p.Contains("HEDR counts")), "a wrong record count");
            Assert.True(CellObjectBisect.Verify(plan2.Bytes, [.. plan2.Raw, 0x00001005]).Problems.Any(p => p.Contains("not in the plugin")), "a missing object");
        }
        finally { Directory.Delete(d, true); }
    }

    private static int FindRecord(byte[] b, uint fid)
    {
        for (var i = 0; i + 16 <= b.Length; i++)
            if (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 12)) == fid && EspRecords.SigName(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i))) is "REFR" or "PMIS")
                return i;
        throw new AssertException($"record {fid:X8} not found");
    }

    [Test]
    public static void Round_plugin_refuses_inputs_and_foreign_files()
    {
        var d = Filtering(Dir());
        try
        {
            var lo = Order(d, FilterNames);
            Assert.Contains("input plugins", CellObjectBisect.Refusal(Path.Combine(d, "Mod.esp"), lo, replace: true) ?? "", "never an input, even with --replace");
            Assert.Contains("name of a plugin", CellObjectBisect.Refusal(Path.Combine(d, "x", "Mod.esp"), lo, false) ?? "", "never an input's name");
            Assert.Contains(".esp or .esl", CellObjectBisect.Refusal(Path.Combine(d, "a.txt"), lo, false) ?? "", "a plugin extension");
            Assert.Contains("no folder", CellObjectBisect.Refusal(Path.Combine(d, "missing", "r.esp"), lo, false) ?? "", "an existing folder");
            var foreign = new EspBuilder().Master("Skyrim.esm").Save(d, "Someone Else.esp");
            Assert.Contains("not a round plugin", CellObjectBisect.Refusal(foreign, lo, replace: true) ?? "", "a file Concord did not write is never replaced");
        }
        finally { Directory.Delete(d, true); }
    }

    [Test]
    public static void Exterior_cell_round_plugin_carries_its_worldspace()
    {
        var d = Dir();
        try
        {
            new EspBuilder()
                .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))))
                .Top("WRLD", Record("WRLD", 0xA00, Sub("EDID", Z("Tamriel"))),
                    Group(0xA00, 1, Group(UdrPatchWriter.GridLabel(0, -1), 4, Group(UdrPatchWriter.GridLabel(0, -1), 5,
                        Record("CELL", 0xA01, Cat(Sub("EDID", Z("Outside")), Sub("XCLC", Cat(U32(3, unchecked((uint)-2)), new byte[4])))),
                        Group(0xA01, 6, Group(0xA01, 9, Ref("REFR", 0xA05, 0x800), Ref("REFR", 0xA04, 0x800), Ref("PBAR", 0xA03, 0x800)))))))
                .Save(d, "Skyrim.esm");
            var lo = Order(d, "Skyrim.esm");
            var scan = CellObjectBisect.Scan(lo, "Tamriel:3,-2");
            Assert.Null(scan.Error, "found by grid");
            Assert.Equal("00000A03|00000A04|00000A05", string.Join("|", scan.Candidates.Select(c => c.FormId)), "FormID order");
            var s = CellObjectBisect.Start(lo, scan, "Tamriel:3,-2");
            CellObjectBisect.Answer(s, good: false);
            var plan = CellObjectBisect.BuildRoundPlugin(lo, s);
            Assert.Equal(0, plan.Problems.Count, string.Join("; ", plan.Problems));
            var v = CellObjectBisect.Verify(plan.Bytes, plan.Raw);
            Assert.True(v.Ok, string.Join("; ", v.Problems));
            var recs = new List<EspRecord>();
            Assert.True(EspRecords.Walk(plan.Bytes, null, recs.Add), "walks");
            Assert.Equal("WRLD|CELL|PBAR|REFR", string.Join("|", recs.Select(r => r.Signature)), "world, cell, the two refs off");
            Assert.Equal(0xA00u, recs.Single(r => r.Signature == "CELL").ParentWorld, "inside the worldspace");
        }
        finally { Directory.Delete(d, true); }
    }

    [Test]
    public static void Hunt_ending_on_an_enable_parent_marker_adds_dukes_note()
    {
        // 0x2000-0x2007 rocks; 0x2008 an XMarker that 0x2001 and 0x2003 hang on
        var marker = Ref("REFR", 0x2008, 0x3B);
        var d = Big(Dir(), 0);
        try
        {
            Big(d, 0, [.. Enumerable.Range(0, 8).Select(i => Ref("REFR", (uint)(0x2000 + i), 0x800, 0,
                i is 1 or 3 ? [Sub("XESP", U32(0x2008, 0))] : [])), marker]);
            var lo = Order(d, "Skyrim.esm");
            var scan = CellObjectBisect.Scan(lo, "TestRoom");
            var m = scan.Candidates.Single(c => c.FormId == "00002008");
            Assert.True(m.Marker, "its base is the XMarker");
            Assert.Equal(2, m.Children, "two refs have it as enable parent");
            Assert.Equal("00002008", scan.Candidates.Single(c => c.FormId == "00002001").EnableParent, "the child names its parent");
            var s = CellObjectBisect.Start(lo, scan, "TestRoom");
            Hunt(s, "00002008");
            Assert.Equal("00002008", s.Result!.Culprit, "the hunt ends on the marker");
            var note = s.Result.EnableParentNote ?? "";
            Assert.Contains("enable parent", note, "Duke's note");
            Assert.Contains("00002001", note, "names the children");
            Assert.Contains("children", note, "in plain words");
            Assert.Contains(note, CellObjectBisect.Render(s), "shown with the result");

            // the round plugin drops a child's own enable parent so its flag decides
            var t = CellObjectBisect.Start(lo, scan, "TestRoom");
            CellObjectBisect.Answer(t, good: false);
            var plan = CellObjectBisect.BuildRoundPlugin(lo, t);
            Assert.True(plan.LeftOut.Contains("XESP"), "XESP left out of the overrides");
            var recs = new List<EspRecord>();
            EspRecords.Walk(plan.Bytes, null, recs.Add);
            Assert.False(recs.Any(r => r.Has(EspRecords.Sig("XESP"))), "no enable parent written");
        }
        finally { Directory.Delete(d, true); }
    }

    private static (int Code, string Out, string Err) Cli(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var (so, se) = (new StringWriter(), new StringWriter());
        Console.SetOut(so);
        Console.SetError(se);
        try { return (Concord.Cli.Program.Dispatch(args), so.ToString(), se.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    [Test]
    public static void Cli_runs_a_hunt_and_replaces_the_round_plugin_each_round()
    {
        var d = Big(Dir(), 40);
        try
        {
            var plugin = Path.Combine(d, "Skyrim.esm");
            var original = File.ReadAllBytes(plugin);
            var state = Path.Combine(d, "state", "hunt.json");
            var outDir = Path.Combine(d, "round");
            Directory.CreateDirectory(outDir);
            var start = Cli("bisect", "objects", "TestRoom", "--start", "--plugins", plugin, "--state", state, "--json");
            Assert.Equal(0, start.Code, "start: " + start.Err);
            var j = JsonNode.Parse(start.Out)!;
            Assert.Equal("Baseline", j["pending"]!["phase"]!.ToString(), "baseline pending");
            Assert.Equal(40, j["candidates"]!.GetValue<int>(), "candidates");
            Assert.Equal(6, j["expectedRounds"]!.GetValue<int>(), "ceil(log2 40)");
            Assert.True(File.Exists(state), "state written where asked");
            Assert.Equal(1, Cli("bisect", "objects", "TestRoom", "--start", "--plugins", plugin, "--state", state).Code, "a hunt in progress is kept");

            var plain = Cli("bisect", "objects", "TestRoom", "--bad", "--state", state, "--out", outDir);
            Assert.Equal(0, plain.Code, "first answer: " + plain.Err);
            Assert.Contains("Round 1: 20 of 40 objects off; answer good or bad", plain.Out, "plain-word progress");
            Assert.Contains("did NOT install it", plain.Out, "says it is not installed");
            var round = Path.Combine(outDir, CellObjectBisect.PluginName);
            Assert.True(File.Exists(round), "round plugin written into the folder");

            const string bad = "00002019";
            var rounds = 0;
            while (true)
            {
                var st = JsonNode.Parse(Cli("bisect", "objects", "--state", state, "--json").Out)!;
                if (st["status"]!.ToString() != "InProgress") break;
                var off = st["pending"]!["disabled"]!.AsArray().Select(x => x!.ToString()).ToList();
                var recs = new List<EspRecord>();
                EspRecords.Walk(round, null, recs.Add);
                Assert.Equal(string.Join("|", off), string.Join("|", recs.Where(r => r.Signature != "CELL").Select(r => r.FormId.ToString("X8"))),
                    "the round plugin on disk holds this round's half");
                var noReplace = Cli("bisect", "objects", "TestRoom", off.Contains(bad) ? "--good" : "--bad", "--state", state, "--out", outDir, "--json");
                if (JsonNode.Parse(Cli("bisect", "objects", "--state", state, "--json").Out)!["status"]!.ToString() == "InProgress")
                {
                    Assert.Equal(1, noReplace.Code, "the next round's plugin needs --replace");
                    Assert.Contains("--replace", noReplace.Err, "says so");
                    var write = Cli("bisect", "objects", "TestRoom", "--status", "--state", state, "--out", outDir, "--replace", "--json");
                    Assert.Equal(0, write.Code, "write with --replace: " + write.Err);
                    var w = JsonNode.Parse(write.Out)!["roundPlugin"]!;
                    Assert.Equal(true, w["verify"]!["ok"]!.GetValue<bool>(), "verified from disk");
                    Assert.Equal(false, w["installed"]!.GetValue<bool>(), "not installed");
                }
                rounds++;
                Assert.True(rounds < 20, "ends");
            }
            var end = JsonNode.Parse(Cli("bisect", "objects", "--state", state, "--json").Out)!;
            Assert.Equal("Isolated", end["status"]!.ToString(), "isolated across CLI calls");
            Assert.Equal(bad, end["result"]!["culprit"]!.ToString(), "the bad object");
            Assert.Equal("PBEA", end["result"]!["culpritRef"]!["sig"]!.ToString(), "with its details (0x2019 = 25th: the sixth signature)");
            Assert.True(rounds is 5 or 6, $"{rounds} rounds for 40 objects");
            Assert.True(original.SequenceEqual(File.ReadAllBytes(plugin)), "the input plugin is untouched");
            Assert.Equal(1, Cli("bisect", "objects", "TestRoom", "--good", "--state", state).Code, "no answer after the end");
            Assert.Equal(1, Cli("bisect", "objects", "OtherRoom", "--state", state).Code, "another cell's name for this state");

            // stop, the input refused as --out, one action at a time
            var s2 = Path.Combine(d, "state", "two.json");
            Assert.Equal(0, Cli("bisect", "objects", "TestRoom", "--start", "--plugins", plugin, "--state", s2).Code, "second hunt");
            var refused = Cli("bisect", "objects", "TestRoom", "--bad", "--state", s2, "--out", plugin, "--replace");
            Assert.Equal(1, refused.Code, "an input plugin is never the output");
            Assert.Contains("input plugin", refused.Err, "says why");
            Assert.True(original.SequenceEqual(File.ReadAllBytes(plugin)), "still untouched");
            Assert.Equal(1, Cli("bisect", "objects", "TestRoom", "--good", "--bad", "--state", s2).Code, "two answers at once");
            var stop = Cli("bisect", "objects", "TestRoom", "--stop", "--note", "enough", "--state", s2, "--json");
            Assert.Equal(0, stop.Code, "stop: " + stop.Err);
            var sj = JsonNode.Parse(stop.Out)!;
            Assert.Equal("Aborted", sj["status"]!.ToString(), "aborted");
            Assert.True(sj["result"]!["rollBack"]!.AsArray().Count >= 1, "rollback listed");
            Assert.Equal(1, Cli("bisect", "objects", "TestRoom", "--bad", "--state", Path.Combine(d, "none.json")).Code, "no state file");
            var foreignState = Path.Combine(d, "notes.json");
            File.WriteAllText(foreignState, "{\"something\": 1}");
            var notHunt = Cli("bisect", "objects", "TestRoom", "--start", "--plugins", plugin, "--state", foreignState, "--force");
            Assert.Equal(1, notHunt.Code, "a --state file that is not a hunt is never overwritten, even with --force");
            Assert.Equal("{\"something\": 1}", File.ReadAllText(foreignState), "left as it was");
            File.WriteAllText(foreignState, "not json");
            Assert.Equal(1, Cli("bisect", "objects", "TestRoom", "--start", "--plugins", plugin, "--state", foreignState).Code, "nor a damaged one");
            Assert.Equal("not json", File.ReadAllText(foreignState), "left as it was");

            // the plugin-level bisect and the help are still there
            var help = Cli("help", "bisect");
            Assert.Contains("bisect cell init", help.Out, "plugin-level bisect documented");
            Assert.Contains("bisect objects CELL --start", help.Out, "object-level bisect documented");
            Assert.Equal(1, Cli("bisect", "cell", "frob", "--state", Path.Combine(d, "c.json")).Code, "bisect cell still dispatches");
        }
        finally { Directory.Delete(d, true); }
    }
}
