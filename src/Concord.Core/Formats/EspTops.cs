using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;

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

    /// <summary>Every record header of the file's wanted top groups (null = all), bodies only on demand: the top group, the
    /// signature, the flags, the raw FormID, the label of the group it sits in (a line's topic) and the body. A damaged file ends the
    /// walk where it breaks.</summary>
    public static void Each(string path, IReadOnlySet<uint>? only, Action<uint, uint, uint, uint, uint, Func<byte[]?>> visit)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var len = fs.Length;
        if (len < 24) return;
        using var map = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
        using var view = map.CreateViewAccessor(0, len, MemoryMappedFileAccess.Read);
        if (view.ReadUInt32(0) != EspRecords.Tes4) return;
        var pos = 24L + view.ReadUInt32(4);
        long topEnd = 0;
        uint top = 0, label = 0;
        while (pos + 24 <= len)
        {
            var (sig, size) = (view.ReadUInt32(pos), view.ReadUInt32(pos + 4));
            if (sig == EspRecords.Grup)
            {
                if (size < 24 || pos + size > len) return;
                if (pos >= topEnd)
                {
                    (top, topEnd) = (view.ReadUInt32(pos + 8), pos + size);
                    if (only != null && !only.Contains(top)) { pos = topEnd; continue; }
                }
                label = view.ReadUInt32(pos + 8);
                pos += 24;
                continue;
            }
            if (pos + 24 + size > len) return;
            var at = pos + 24;
            var flags = view.ReadUInt32(pos + 8);
            visit(top, sig, flags, view.ReadUInt32(pos + 12), label, () =>
            {
                var raw = new byte[size];
                if (size > 0) view.ReadArray(at, raw, 0, raw.Length);
                return EspRecords.Body(raw, (flags & EspRecord.FlagCompressed) != 0);
            });
            pos += 24 + size;
        }
    }
}
