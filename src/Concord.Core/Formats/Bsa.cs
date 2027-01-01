using System.IO.Compression;
using System.Text;
using K4os.Compression.LZ4.Streams;

namespace Concord.Core.Formats;

/// <summary>One file inside an archive.</summary>
public sealed record BsaEntry(string Path, uint Size, uint Offset, bool Compressed);

/// <summary>Bethesda archive reader (.bsa v103/104 = Oblivion/LE, v105 = Skyrim SE): list files and read single files.
/// Layout per UESP "BSA File Format": 36-byte header; folder records; per folder an optional bzstring name followed by
/// its 16-byte file records (hash u64, size u32, offset u32); then a block of NUL-terminated file names in record order.
/// Compressed data: u32 original size + zlib (v104) or an LZ4 frame (v105).</summary>
public sealed class Bsa
{
    private const uint DirNames = 0x1, FileNames = 0x2, CompressedByDefault = 0x4, EmbedNames = 0x100;
    private const uint SizeCompressToggle = 0x40000000;

    public string ArchivePath { get; }
    public uint Version { get; }
    public uint Flags { get; }
    public IReadOnlyList<BsaEntry> Entries => _entries;
    private readonly List<BsaEntry> _entries = [];
    private Dictionary<string, BsaEntry>? _index;

    /// <summary>Find an entry by Data-relative path (any case / slash direction).</summary>
    public BsaEntry? Find(string path)
    {
        if (_index == null)
        {
            var idx = new Dictionary<string, BsaEntry>(_entries.Count, StringComparer.Ordinal);
            foreach (var e in _entries) idx[e.Path] = e;
            _index = idx;
        }
        return _index.GetValueOrDefault(path.Replace('\\', '/').ToLowerInvariant());
    }

    static Bsa() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private Bsa(string path, uint version, uint flags)
    {
        ArchivePath = path;
        Version = version;
        Flags = flags;
    }

    public static Bsa Open(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        using var br = new BinaryReader(fs);
        if (br.ReadUInt32() != 0x00415342) throw new InvalidDataException($"not a BSA: {path}"); // "BSA\0"
        var version = br.ReadUInt32();
        if (version is not (103 or 104 or 105)) throw new InvalidDataException($"unsupported BSA version {version}: {path}");
        var folderOffset = br.ReadUInt32();
        var flags = br.ReadUInt32();
        var folderCount = br.ReadUInt32();
        br.ReadUInt32(); // file count
        br.ReadUInt32(); // total folder name length
        var fileNamesLength = br.ReadUInt32();
        var bsa = new Bsa(path, version, flags);
        var recordSize = version == 105 ? 24 : 16;

        fs.Seek(folderOffset, SeekOrigin.Begin);
        var counts = new uint[folderCount];
        for (var i = 0; i < folderCount; i++) counts[i] = BitConverter.ToUInt32(br.ReadBytes(recordSize), 8);

        var cp = Encoding.GetEncoding(1252);
        var folders = new List<(string Name, List<(uint Size, uint Offset)> Files)>();
        for (var i = 0; i < folderCount; i++)
        {
            var name = "";
            if ((flags & DirNames) != 0)
            {
                int len = br.ReadByte();
                name = cp.GetString(br.ReadBytes(len)).TrimEnd('\0');
            }
            var files = new List<(uint, uint)>((int)counts[i]);
            for (var j = 0; j < counts[i]; j++)
            {
                br.ReadUInt64(); // name hash
                files.Add((br.ReadUInt32(), br.ReadUInt32()));
            }
            folders.Add((name, files));
        }
        if ((flags & FileNames) == 0) return bsa; // names not stored: contents unknown
        var names = cp.GetString(br.ReadBytes((int)fileNamesLength)).Split('\0');
        var k = 0;
        foreach (var (folder, files) in folders)
        {
            foreach (var (size, offset) in files)
            {
                if (k >= names.Length) break;
                var p = (folder.Length > 0 ? folder + "/" + names[k++] : names[k++]).Replace('\\', '/').ToLowerInvariant();
                var compressed = ((flags & CompressedByDefault) != 0) ^ ((size & SizeCompressToggle) != 0);
                bsa._entries.Add(new BsaEntry(p, size & ~SizeCompressToggle & 0x3FFFFFFF, offset, compressed));
            }
        }
        return bsa;
    }

    /// <summary>The first <paramref name="count"/> bytes of a file (decompressed), or fewer when it is shorter - for a
    /// header check without reading a whole voice file.</summary>
    public byte[] ReadHead(BsaEntry e, int count)
    {
        using var fs = new FileStream(ArchivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs);
        fs.Seek(e.Offset, SeekOrigin.Begin);
        var remaining = (int)e.Size;
        if ((Flags & EmbedNames) != 0 && Version >= 104)
        {
            int n = br.ReadByte();
            br.ReadBytes(n);
            remaining -= n + 1;
        }
        if (!e.Compressed) return br.ReadBytes(Math.Min(remaining, count));
        var original = (int)br.ReadUInt32();
        using var input = new MemoryStream(br.ReadBytes(remaining - 4));
        using Stream dec = Version == 105 ? LZ4Stream.Decode(input) : new ZLibStream(input, CompressionMode.Decompress);
        var output = new byte[Math.Min(original, count)];
        var read = 0;
        while (read < output.Length)
        {
            var n = dec.Read(output, read, output.Length - read);
            if (n == 0) break;
            read += n;
        }
        return output[..read];
    }

    /// <summary>Read one file's bytes (decompressed). Path is Data-relative, any case and slash direction.</summary>
    public byte[] Read(BsaEntry e)
    {
        using var fs = new FileStream(ArchivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs);
        fs.Seek(e.Offset, SeekOrigin.Begin);
        var remaining = (int)e.Size;
        if ((Flags & EmbedNames) != 0 && Version >= 104)
        {
            int n = br.ReadByte();
            br.ReadBytes(n);
            remaining -= n + 1;
        }
        if (!e.Compressed) return br.ReadBytes(remaining);
        var original = (int)br.ReadUInt32();
        var packed = br.ReadBytes(remaining - 4);
        using var input = new MemoryStream(packed);
        using Stream dec = Version == 105 ? LZ4Stream.Decode(input) : new ZLibStream(input, CompressionMode.Decompress);
        var output = new byte[original];
        var read = 0;
        while (read < original)
        {
            var n = dec.Read(output, read, original - read);
            if (n == 0) break;
            read += n;
        }
        return output;
    }
}
