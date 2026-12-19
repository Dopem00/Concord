using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>The NPCs a plugin carries (its own and its overrides of a master's), as houseCARL names them
/// ('01328D:Skyrim.esm': the local id and the plugin that defines the record), and whether it carries any RACE record.
/// What the facegen check of one plugin's change can touch (HcCheck.FaceStore). Only the TES4 header (masters) and the
/// NPC_ and RACE top groups are read; every other group is skipped by its size.</summary>
public sealed record NpcSet(List<string> Npcs, bool Race);

public static class EspNpcs
{
    private const uint Grup = 0x50555247, Npc = 0x5F43504E, Race = 0x45434152; // "GRUP", "NPC_", "RACE"

    static EspNpcs() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Null when the file is no plugin this walk can read (the caller then sweeps the whole list).</summary>
    public static NpcSet? Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
            var head = new byte[24];
            if (fs.Length < 24 || fs.Read(head, 0, 24) != 24 || BinaryPrimitives.ReadUInt32LittleEndian(head) != 0x34534554) return null; // "TES4"
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            if (24L + headerSize > fs.Length) return null;
            var header = new byte[headerSize];
            if (fs.Read(header, 0, header.Length) != header.Length) return null;
            var masters = Masters(header);
            var self = Path.GetFileName(path);
            var npcs = new List<string>();
            var race = false;
            var pos = 24L + headerSize;
            while (pos < fs.Length)
            {
                if (pos + 24 > fs.Length) return null;
                fs.Position = pos;
                if (fs.Read(head, 0, 24) != 24 || BinaryPrimitives.ReadUInt32LittleEndian(head) != Grup) return null; // a top level holds only groups
                var size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
                var label = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
                if (size < 24 || pos + size > fs.Length) return null;
                if (label == Race && size > 24) race = true;
                else if (label == Npc)
                {
                    var body = new byte[size - 24];
                    if (fs.Read(body, 0, body.Length) != body.Length) return null;
                    for (var i = 0; i + 24 <= body.Length;)
                    {
                        var sig = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i));
                        var len = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i + 4));
                        if (sig == Grup) { i += (int)Math.Max(24, len); continue; }
                        var id = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i + 12));
                        var index = (int)(id >> 24);
                        npcs.Add($"{id & 0xFFFFFF:X6}:{(index < masters.Count ? masters[index] : self)}");
                        i += 24 + (int)len;
                    }
                }
                pos += size;
            }
            return new NpcSet(npcs, race);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static List<string> Masters(byte[] h)
    {
        var list = new List<string>();
        for (var i = 0; i + 6 <= h.Length;)
        {
            int len = BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(i + 4));
            if (i + 6 + len > h.Length) break;
            if (h[i] == 'M' && h[i + 1] == 'A' && h[i + 2] == 'S' && h[i + 3] == 'T')
                list.Add(Encoding.GetEncoding(1252).GetString(h, i + 6, len).TrimEnd('\0'));
            i += 6 + len;
        }
        return list;
    }
}
