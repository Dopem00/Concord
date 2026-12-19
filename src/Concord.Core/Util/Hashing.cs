using System.Security.Cryptography;
using System.Text;

namespace Concord.Core.Util;

/// <summary>Content hashes for fingerprints. "Key" files (plugins, scripts, configs, prompts, DLLs, archives...) are hashed
/// by content; everything else (textures, meshes, sounds) by size + modification time, which is fast and still notices a
/// replaced file.</summary>
public static class Hashing
{
    public static readonly HashSet<string> KeyExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".esp", ".esm", ".esl", ".pex", ".psc", ".dll", ".ini", ".toml", ".json", ".yaml", ".yml", ".txt", ".xml",
        ".prompt", ".hkx", ".bsa", ".ba2", ".seq", ".csv", ".lua", ".cfg",
    };

    /// <summary>Key files bigger than this (big archives) are hashed by size + first and last MiB.</summary>
    public const long BigFile = 64L * 1024 * 1024;

    public static bool IsKeyFile(string path) => KeyExts.Contains(Path.GetExtension(path));

    /// <summary>Files up to this size are read whole into a pooled buffer and hashed in one call: a first inventory hashes
    /// ~395k key files on a 4,000-mod list, 315k of them under 64 KiB, and a 1 MiB stream buffer per file was a large
    /// object allocated (and collected) per file.</summary>
    private const int SmallFile = 1 << 20;

    public static string File(string path, long size)
    {
        if (size <= SmallFile)
        {
            using var handle = System.IO.File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var whole = System.Buffers.ArrayPool<byte>.Shared.Rent((int)size + 1);
            try
            {
                int total = 0, got;
                while (total < whole.Length && (got = RandomAccess.Read(handle, whole.AsSpan(total), total)) > 0) total += got;
                // the whole file fitted (it did not grow past the listed size): the same hash as the stream below
                if (total < whole.Length) return Convert.ToHexStringLower(SHA256.HashData(whole.AsSpan(0, total)))[..32];
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(whole); }
        }
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        if (size <= BigFile) return Convert.ToHexStringLower(SHA256.HashData(fs))[..32];
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[1 << 20];
        sha.AppendData(Encoding.UTF8.GetBytes(size.ToString()));
        int n = fs.Read(buf, 0, buf.Length);
        sha.AppendData(buf, 0, n);
        fs.Seek(-buf.Length, SeekOrigin.End);
        n = fs.Read(buf, 0, buf.Length);
        sha.AppendData(buf, 0, n);
        return Convert.ToHexStringLower(sha.GetHashAndReset())[..32];
    }

    public static string Lines(IEnumerable<string> lines)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var l in lines)
        {
            sha.AppendData(Encoding.UTF8.GetBytes(l));
            sha.AppendData("\n"u8);
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset())[..32];
    }
}
