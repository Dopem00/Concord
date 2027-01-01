using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Concord.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.Clash;

/// <summary>The record headers of one plugin file as read once. Damaged: the file breaks off after these.</summary>
/// <param name="Flags">Of the TES4 header (localized, light).</param>
internal sealed record ClashFile(uint Flags, bool Damaged, ClashHead[] Heads);

/// <summary>Keeps the record headers of every plugin between runs, in one file (cache\record-clashes.bin; safe to delete).
/// A plugin is found again by its content, so moving it in the load order or to another mod costs nothing and an edited one is
/// read again. Headers hold the plugin's own FormIDs; load-order keys and chains are made new on every run.
/// Layout: magic, count, table (key, header flags, damaged, record count, checksum), checksum of the table, then the headers of
/// each plugin in the table's order. An entry whose checksum is wrong counts as missing.</summary>
internal static class ClashCache
{
    private const ulong Magic = 0x31305848_4C434343; // raise the 1 at the front when ClashHead or the scan changes
    private const int KeySize = 64, RowSize = KeySize + 24, HeadSize = 32;

    /// <summary>The entries whose key is wanted. Never throws: a missing, cut or foreign file is an empty cache.</summary>
    public static Dictionary<string, ClashFile> Load(string path, IReadOnlySet<string> wanted)
    {
        var found = new Dictionary<string, ClashFile>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path)) return found;
            using var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = RandomAccess.GetLength(h);
            var top = new byte[16];
            if (!Fill(h, top, 0) || BinaryPrimitives.ReadUInt64LittleEndian(top) != Magic) return found;
            var count = BinaryPrimitives.ReadInt64LittleEndian(top.AsSpan(8));
            if (count < 0 || count > (length - 24) / RowSize) return found;
            var table = new byte[count * RowSize + 8];
            if (!Fill(h, table, 16) || Sum(table.AsSpan(0, table.Length - 8)) != BinaryPrimitives.ReadUInt64LittleEndian(table.AsSpan(table.Length - 8)))
                return found;
            var rows = new List<(string Key, uint Flags, bool Damaged, int Records, ulong Sum, long At)>();
            var at = 16L + table.Length;
            for (var i = 0; i < count; i++)
            {
                var row = table.AsSpan(i * RowSize, RowSize);
                var key = Encoding.ASCII.GetString(row[..KeySize]).TrimEnd('\0');
                var records = BinaryPrimitives.ReadInt32LittleEndian(row[(KeySize + 8)..]);
                if (wanted.Contains(key))
                    rows.Add((key, BinaryPrimitives.ReadUInt32LittleEndian(row[KeySize..]), row[KeySize + 4] != 0, records,
                        BinaryPrimitives.ReadUInt64LittleEndian(row[(KeySize + 16)..]), at));
                at += (long)records * HeadSize;
            }
            Parallel.ForEach(rows, new ParallelOptions { MaxDegreeOfParallelism = ClashIndex.Threads }, r =>
            {
                if (r.At + (long)r.Records * HeadSize > length) return;
                var heads = new ClashHead[r.Records];
                var bytes = MemoryMarshal.AsBytes(heads.AsSpan());
                if (!Fill(h, bytes, r.At) || Sum(bytes) != r.Sum) return;
                lock (found) found[r.Key] = new ClashFile(r.Flags, r.Damaged, heads);
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found;
    }

    public static void Save(string path, IReadOnlyDictionary<string, ClashFile> files) => AtomicFile.Write(path, s =>
    {
        var list = files.Where(f => f.Key.Length <= KeySize).ToList();
        var top = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(top, Magic);
        BinaryPrimitives.WriteInt64LittleEndian(top.AsSpan(8), list.Count);
        s.Write(top);
        var table = new byte[list.Count * RowSize + 8];
        for (var i = 0; i < list.Count; i++)
        {
            var (key, f) = list[i];
            var row = table.AsSpan(i * RowSize, RowSize);
            Encoding.ASCII.GetBytes(key, row);
            BinaryPrimitives.WriteUInt32LittleEndian(row[KeySize..], f.Flags);
            row[KeySize + 4] = f.Damaged ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteInt32LittleEndian(row[(KeySize + 8)..], f.Heads.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(row[(KeySize + 16)..], Sum(MemoryMarshal.AsBytes(f.Heads.AsSpan())));
        }
        BinaryPrimitives.WriteUInt64LittleEndian(table.AsSpan(table.Length - 8), Sum(table.AsSpan(0, table.Length - 8)));
        s.Write(table);
        foreach (var (_, f) in list) s.Write(MemoryMarshal.AsBytes(f.Heads.AsSpan()));
    });

    private static bool Fill(SafeFileHandle h, Span<byte> to, long at)
    {
        while (to.Length > 0)
        {
            var n = RandomAccess.Read(h, to, at);
            if (n == 0) return false;
            to = to[n..];
            at += n;
        }
        return true;
    }

    /// <summary>A fast checksum over 8-byte steps (every length here is a multiple of 8): finds damage, not tampering.</summary>
    private static ulong Sum(ReadOnlySpan<byte> bytes)
    {
        var h = 14695981039346656037UL;
        foreach (var x in MemoryMarshal.Cast<byte, ulong>(bytes))
        {
            h = (h ^ x) * 1099511628211UL;
            h ^= h >> 32;
        }
        return h;
    }
}
