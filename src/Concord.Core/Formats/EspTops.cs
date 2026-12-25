using System.Buffers.Binary;

namespace Concord.Core.Formats;

/// <summary>Reads the records of a few types from a plugin: its header and the top groups asked for. Every other group is
/// skipped by its size, so 4,000 plugins cost one open and a few seeks each.</summary>
public static class EspTops
{
    /// <summary>The records of these types, in file order, with the id houseCARL names ('01328D:Skyrim.esm': the local id and
    /// the plugin that defines the record). Null when the file is no plugin this walk can read.</summary>
    public static List<(string Id, EspRecord Record)>? Read(string path, IReadOnlySet<uint> types)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
            var head = new byte[24];
            if (fs.ReadAtLeast(head, 24, false) != 24 || BinaryPrimitives.ReadUInt32LittleEndian(head) != EspRecords.Tes4) return null;
            var headerSize = EspRecords.Size(head.AsSpan(4));
            if (24L + headerSize > fs.Length) return null;
            var header = new byte[headerSize];
            fs.ReadExactly(header);
            var masters = new EspRecord { Body = header }.Subs().Where(s => s.Sig == EspRecords.Sig("MAST")).Select(s => EspRecords.PluginName(s.Data.Span)).ToList();
            var self = Path.GetFileName(path);
            var list = new List<(string, EspRecord)>();
            for (var pos = 24L + headerSize; pos < fs.Length;)
            {
                fs.Position = pos;
                if (fs.ReadAtLeast(head, 24, false) != 24 || BinaryPrimitives.ReadUInt32LittleEndian(head) != EspRecords.Grup) return null;
                var size = EspRecords.Size(head.AsSpan(4));
                if (size < 24 || pos + size > fs.Length) return null;
                if (types.Contains(BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8))))
                {
                    var body = new byte[size - 24];
                    fs.ReadExactly(body);
                    for (var i = 0; i + 24 <= body.Length;)
                    {
                        var at = body.AsSpan(i);
                        var sig = BinaryPrimitives.ReadUInt32LittleEndian(at);
                        var len = EspRecords.Size(at[4..]);
                        if (sig == EspRecords.Grup) { i += Math.Max(24, len); continue; }
                        if (i + 24L + len > body.Length) return null;
                        var (flags, raw) = (BinaryPrimitives.ReadUInt32LittleEndian(at[8..]), BinaryPrimitives.ReadUInt32LittleEndian(at[12..]));
                        if (types.Contains(sig))
                        {
                            if (EspRecords.Body(at.Slice(24, len), (flags & EspRecord.FlagCompressed) != 0) is not { } data) return null;
                            var master = (int)(raw >> 24);
                            list.Add(($"{raw & 0xFFFFFF:X6}:{(master < masters.Count ? masters[master] : self)}",
                                new EspRecord { Sig = sig, Flags = flags, FormId = raw, Body = data }));
                        }
                        i += 24 + len;
                    }
                }
                pos += size;
            }
            return list;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }
}
