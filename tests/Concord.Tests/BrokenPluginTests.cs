using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Navmesh;
using Concord.Core.Update;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>A plugin with wrong sizes in it (a download cut short, a tool that broke off): every reader says it cannot read
/// it, none stops the whole scan or never comes back (review of 0.2.2, part C).</summary>
public static class BrokenPluginTests
{
    private static byte[] Good()
    {
        var b = EslifierTests.Plugin(["Skyrim.esm"], [("GLOB", 0x0800), ("NPC_", 0x0801), ("QUST", 0x0802), ("CELL", 0x0803)]);
        // the last record compressed: its own size field, then the packed bytes
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write("EDID\u0002\0a\0"u8);
        var packed = ms.ToArray();
        var last = b.Length - 28;
        var end = new byte[28 + packed.Length];
        b.AsSpan(last, 24).CopyTo(end);
        BinaryPrimitives.WriteInt32LittleEndian(end.AsSpan(4), 4 + packed.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(8), 0x40000);
        BinaryPrimitives.WriteInt32LittleEndian(end.AsSpan(24), 8);
        packed.CopyTo(end, 28);
        byte[] all = [.. b[..last], .. end];
        var group = Group(all);
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(group + 4), all.Length - group);
        return all;
    }

    private static int Group(byte[] b) => 24 + BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4));

    private static readonly Dictionary<string, Action<string>> Readers = new()
    {
        ["record census"] = f => EspCensus.Count(f),
        ["header"] = f => EspHeader.Read(f),
        ["records"] = f => EspRecords.Walk(f, null, _ => { }),
        ["record headers"] = f => EspRecords.Headers(f, (_, _, _) => { }),
        ["people"] = f => EspNpcs.Read(f),
        ["game settings"] = f => EspGameForms.Read(f),
        ["scripts of a quest"] = f => EspVmad.Scripts(f, "QUST", "000802:" + Path.GetFileName(f)),
        ["plugin compare"] = f => PluginDiff.Read(f),
        ["plugin update"] = f => PuPlugin.Read(f),
        ["ESLifier picks"] = f => EslSlots.Judge(Path.GetFileName(f), "Mod", f, EspHeader.Read(f), false),
        ["navmesh"] = f => PluginNav.Read(f, "Broken.esp"),
        ["cells"] = f => NavCellDigest.Read(f, "Broken.esp"),
    };

    [Test]
    public static void No_reader_stops_on_a_broken_plugin()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var dir = Directory.CreateTempSubdirectory("concord-broken-").FullName;
        try
        {
            var good = Good();
            var group = Group(good);
            var files = new List<(string What, byte[] Bytes)> { ("whole", good) };
            foreach (var (part, at) in new[] { ("header", 4), ("group", group + 4), ("record", group + 28), ("unpacked", good.Length - Tail(good) + 24) })
                foreach (var size in new uint[] { 0, 1, 0x7FFFFFFF, 0x7FFFFFE8, 0x80000000, 0xFFFFFFE8, 0xFFFFFFFF })
                {
                    var b = (byte[])good.Clone();
                    BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), size);
                    files.Add(($"{part} size {size:X8}", b));
                }
            foreach (var cut in new[] { 0, 3, 6, 20, 24, group - 3, group + 10, group + 30, good.Length - 3 }) files.Add(($"cut at {cut}", good[..cut]));
            var bad = new List<string>();
            foreach (var (what, bytes) in files)
            {
                var f = Path.Combine(dir, "Broken.esp");
                File.WriteAllBytes(f, bytes);
                foreach (var (name, read) in Readers)
                {
                    Exception? thrown = null;
                    var t = new Thread(() => { try { read(f); } catch (Exception e) when (e is not (InvalidDataException or IOException)) { thrown = e; } catch (IOException) { } catch (InvalidDataException) { } }) { IsBackground = true };
                    t.Start();
                    if (!t.Join(TimeSpan.FromSeconds(20))) bad.Add($"{name}: never comes back ({what})");
                    else if (thrown != null) bad.Add($"{name}: {thrown.GetType().Name} ({what})");
                }
            }
            Assert.Equal("", string.Join("\n", bad), "readers that stop");
            Assert.Equal(4, EspCensus.Count(good)?.Defined.Count, "four kinds of records");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>The length of the last (compressed) record.</summary>
    private static int Tail(byte[] b)
    {
        for (int pos = Group(b) + 24, size; ; pos += 24 + size)
        {
            size = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos + 4));
            if (pos + 24 + size >= b.Length) return 24 + size;
        }
    }
}
