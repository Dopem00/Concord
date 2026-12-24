using System.Buffers.Binary;
using Concord.Core.Formats;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>The pure-C# override writers (XfixPatchWriter, UdrPatchWriter, the object bisect's round plugin) copy each record
/// with its source's form version and the 16 bits after it, not a fixed 44: an Oldrim-era record (form version 43 or lower)
/// keeps saying which layout its data is in. Found by cross-checking the written plugins with Mutagen, which reads the
/// override's header and compares it with the source's.</summary>
public static class WriterFormVersionTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("concord-formversion-").FullName;
    private static XfixLoadOrder Order(string d, params string[] names) => XfixLoadOrder.Build(names.Select(n => (n, Path.Combine(d, n))));

    private static byte[] Refr(uint id, uint baseRaw, float z, uint flags = 0) =>
        Record("REFR", id, Cat(Sub("NAME", U32(baseRaw)), Sub("DATA", F32(10, 20, z, 0, 0, 0))), flags);

    /// <summary>Sets the form version and version 2 of the records of a plugin file whose raw FormID is in the map.</summary>
    private static void Stamp(string path, Dictionary<uint, (ushort Version, ushort Version2)> map)
    {
        var b = File.ReadAllBytes(path);
        for (var pos = 0; pos + 24 <= b.Length;)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos)) == EspRecords.Grup) { pos += 24; continue; }
            if (map.TryGetValue(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 12)), out var v))
            {
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(pos + 20), v.Version);
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(pos + 22), v.Version2);
            }
            pos += 24 + (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4));
        }
        File.WriteAllBytes(path, b);
    }

    private static Dictionary<uint, EspRecord> Written(string d, byte[] bytes)
    {
        Assert.True(bytes.Length > 0, "something was written");
        var path = Path.Combine(d, "Out " + Guid.NewGuid().ToString("N")[..6] + ".esp");
        File.WriteAllBytes(path, bytes);
        var l = new Dictionary<uint, EspRecord>();
        Assert.True(EspRecords.Walk(path, null, r => l[r.FormId] = r), "the patch walks to its end");
        Assert.Equal((ushort)44, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(20)), "the TES4 header of Concord's own is form version 44");
        return l;
    }

    private static void Kept(Dictionary<uint, EspRecord> recs, uint fid, ushort version, ushort version2, string what)
    {
        Assert.True(recs.ContainsKey(fid), $"{what} {fid:X8} is in the patch");
        Assert.Equal(version, recs[fid].FormVersion, $"{what}: the source's form version, not 44");
        Assert.Equal(version2, recs[fid].Version2, $"{what}: the source's version 2");
    }

    [Test]
    public static void Xfix_override_keeps_the_form_version_of_the_record_and_its_cell()
    {
        var d = Dir();
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))))
            .Interior(0x900, Sub("EDID", Z("Deep")), Refr(0x901, 0x800, -35000), Refr(0x902, 0x800, -36000))
            .Save(d, "A.esm");
        Stamp(Path.Combine(d, "A.esm"), new() { [0x900] = (40, 7), [0x901] = (43, 0x0102), [0x902] = (44, 0) });
        var lo = Order(d, "A.esm");
        var plan = XfixPatchWriter.ZRangeRefs(lo, ZRange.Run(lo), esl: false);
        var recs = Written(d, plan.Bytes);
        Kept(recs, 0x901, 43, 0x0102, "an Oldrim-era ref");
        Kept(recs, 0x902, 44, 0, "a Skyrim SE ref");
        Kept(recs, 0x900, 40, 7, "its parent cell, copied unchanged");
        Assert.Equal(-30000f, BinaryPrimitives.ReadSingleLittleEndian(recs[0x901].Sub(EspRecords.Sig("DATA"))!.Value.Span[8..]), "and the edit is made");
    }

    [Test]
    public static void Udr_override_keeps_the_form_version_of_its_source_and_cell()
    {
        var d = Dir();
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))))
            .Interior(0x900, Sub("EDID", Z("TestRoom")), Refr(0x901, 0x800, 50))
            .Save(d, "Base.esm");
        new EspBuilder().Master("Base.esm")
            .Interior(0x900, Sub("EDID", Z("TestRoom")), Record("REFR", 0x901, [], EspRecord.FlagDeleted))
            .Save(d, "Cleaner.esp");
        Stamp(Path.Combine(d, "Base.esm"), new() { [0x900] = (43, 0), [0x901] = (43, 9) });
        Stamp(Path.Combine(d, "Cleaner.esp"), new() { [0x900] = (42, 1), [0x901] = (44, 0) });
        var lo = Order(d, "Base.esm", "Cleaner.esp");
        var plan = UdrPatchWriter.Build(lo, UdrCheck.Run(lo), esl: true);
        var recs = Written(d, plan.Bytes);
        Kept(recs, 0x901, 43, 9, "the ref, restored from Base.esm's version");
        Kept(recs, 0x900, 42, 1, "the cell, copied from its winner (Cleaner.esp)");
    }

    [Test]
    public static void Object_bisect_round_plugin_keeps_the_form_version_of_each_ref_and_the_cell()
    {
        var d = Dir();
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x800, Sub("EDID", Z("Rock"))))
            .Interior(0x900, Cat(Sub("EDID", Z("TestRoom")), Sub("DATA", new byte[] { 1, 0 })),
                Refr(0x2000, 0x800, 1), Refr(0x2001, 0x800, 2), Refr(0x2002, 0x800, 3), Refr(0x2003, 0x800, 4))
            .Save(d, "Skyrim.esm");
        Stamp(Path.Combine(d, "Skyrim.esm"), new() { [0x900] = (41, 2), [0x2000] = (43, 5), [0x2001] = (40, 0), [0x2002] = (44, 0), [0x2003] = (44, 0) });
        var lo = Order(d, "Skyrim.esm");
        var s = CellObjectBisect.Start(lo, CellObjectBisect.Scan(lo, "TestRoom"), "TestRoom");
        CellObjectBisect.Answer(s, good: false);   // baseline: the problem shows; round 1 switches off the first half
        var plan = CellObjectBisect.BuildRoundPlugin(lo, s);
        Assert.Equal(0, plan.Problems.Count, string.Join("; ", plan.Problems));
        var recs = Written(d, plan.Bytes);
        Kept(recs, 0x2000, 43, 5, "a ref switched off");
        Kept(recs, 0x2001, 40, 0, "another ref switched off");
        Kept(recs, 0x900, 41, 2, "the cell, copied unchanged");
    }
}
