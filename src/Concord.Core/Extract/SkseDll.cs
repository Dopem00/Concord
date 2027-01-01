using System.Text;

namespace Concord.Core.Extract;

/// <summary>What an SKSE plugin DLL declares to SKSE, read from the file without running it (S1).
/// Api: "version-data" (exports SKSEPlugin_Version - the AE-era API), "query-only" (exports only SKSEPlugin_Query - the
/// SE-era API SKSE for AE does not load), "none" (exports neither: a helper DLL, not a plugin).
/// LinkTime: the PE header's TimeDateStamp (Unix seconds) - SKSE 2.3.1 judges Address Library plugins by it.
/// The version data mirrors SKSE's PluginVersionData (SKSE / CommonLib Interfaces.h): dataVersion, pluginVersion, name,
/// author, versionIndependenceEx, versionIndependence, compatibleVersions[16], xseMinimum - versions as "1.7.104.0".
/// Query: the DLL has the SE-era entry too (SKSEPlugin_Query), the only one SKSE for 1.5.97 and VR asks; null = a catalog
/// from before this was read. Bit32: a 32-bit file, made for the old Skyrim (LE); null as with Query.</summary>
public sealed record SkseDllHeader(string Api, uint LinkTime, uint DataVersion = 0, string? Name = null, string? Author = null,
    string? PluginVersion = null, uint Independence = 0, uint IndependenceEx = 0, List<string>? Compatible = null, string? XseMinimum = null,
    bool? Query = null, bool? Bit32 = null);

public static class SkseDll
{
    // PluginVersionData flags (SKSE PluginAPI.h / CommonLib SKSE\Interfaces.h)
    public const uint AddressLibraryPostAE = 1 << 0, Signatures = 1 << 1, StructsPost629 = 1 << 2;
    public const uint NoStructUse = 1 << 0, AddressLibraryV5 = 1 << 1;

    /// <summary>REL::Version::pack: major 8 bits, minor 8, build 12, sub 4.</summary>
    public static string Unpack(uint v) => $"{v >> 24}.{(v >> 16) & 0xFF}.{(v >> 4) & 0xFFF}.{v & 0xF}";

    public static uint Pack(string version)
    {
        var p = version.Split('.').Select(x => uint.TryParse(x, out var n) ? n : 0).Concat([0u, 0u, 0u, 0u]).ToArray();
        return (p[0] & 0xFF) << 24 | (p[1] & 0xFF) << 16 | (p[2] & 0xFFF) << 4 | (p[3] & 0xF);
    }

    /// <summary>The header of a PE64 / PE32 image, or null when the bytes are not one.</summary>
    public static SkseDllHeader? Read(byte[] b)
    {
        uint U32(int o) => o >= 0 && o <= b.Length - 4 ? BitConverter.ToUInt32(b, o) : 0;
        ushort U16(int o) => o >= 0 && o <= b.Length - 2 ? BitConverter.ToUInt16(b, o) : (ushort)0;
        if (b.Length < 0x40 || b[0] != 'M' || b[1] != 'Z') return null;
        var pe = (int)U32(0x3C);
        if (pe <= 0 || U32(pe) != 0x00004550) return null;
        var bit32 = U16(pe + 24) == 0x10B;
        int sections = U16(pe + 6), optSize = U16(pe + 20), opt = pe + 24;
        var linkTime = U32(pe + 8);
        var dirs = opt + (bit32 ? 96 : 112);
        uint expRva = U32(dirs), expSize = U32(dirs + 4);
        var secTable = opt + optSize;

        int Off(uint rva)
        {
            for (var i = 0; i < sections; i++)
            {
                var s = secTable + i * 40;
                uint vsize = U32(s + 8), va = U32(s + 12), rawSize = U32(s + 16), raw = U32(s + 20);
                if (rva >= va && rva < va + Math.Max(vsize, rawSize))
                    return rva - va < rawSize ? (int)(raw + (rva - va)) : -1;
            }
            return -1;
        }

        var exports = new Dictionary<string, uint>(StringComparer.Ordinal);
        var ed = expRva == 0 || expSize == 0 ? -1 : Off(expRva);
        if (ed >= 0)
        {
            uint names = U32(ed + 24);
            int funcs = Off(U32(ed + 28)), nameRvas = Off(U32(ed + 32)), ords = Off(U32(ed + 36));
            for (var i = 0; i < names && i < 100_000 && funcs >= 0 && nameRvas >= 0 && ords >= 0; i++)
            {
                var n = Off(U32(nameRvas + i * 4));
                if (n < 0 || n >= b.Length) continue;
                var end = Array.IndexOf(b, (byte)0, n, Math.Min(256, b.Length - n));
                if (end < 0) continue;
                exports[Encoding.ASCII.GetString(b, n, end - n)] = U32(funcs + U16(ords + i * 2) * 4);
            }
        }
        var query = exports.ContainsKey("SKSEPlugin_Query");
        if (!exports.TryGetValue("SKSEPlugin_Version", out var vRva))
            return new SkseDllHeader(query ? "query-only" : "none", linkTime, Query: query, Bit32: bit32);
        var v = Off(vRva);
        if (v < 0 || v > b.Length - 848) return new SkseDllHeader("version-data", linkTime, Query: query, Bit32: bit32);
        string Str(int o, int len)
        {
            var end = Array.IndexOf(b, (byte)0, o, len);
            var s = Encoding.ASCII.GetString(b, o, (end < 0 ? o + len : end) - o);
            return s.Trim() is { Length: > 0 } t ? t : s;   // SKSE takes a name of one space
        }
        var compatible = Enumerable.Range(0, 16).Select(i => U32(v + 780 + i * 4)).TakeWhile(x => x != 0).Select(Unpack).ToList();
        var xse = U32(v + 844);
        return new SkseDllHeader("version-data", linkTime, U32(v), Str(v + 8, 256), Str(v + 264, 256), Unpack(U32(v + 4)),
            U32(v + 776), U32(v + 772), compatible, xse == 0 ? null : Unpack(xse), query, bit32);
    }
}
