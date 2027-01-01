using System.Collections.Concurrent;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>A DDS header: size, mip count, format name, bits per pixel, cube map.</summary>
public sealed record DdsInfo(int Width, int Height, int Mips, string Format, double Bpp, bool Cube, bool Unsupported);

/// <summary>One winning texture with its estimated VRAM.</summary>
public sealed record TextureRow(string Path, string Mod, bool Loose, int Width, int Height, int Mips, string Format, long VramBytes);

public sealed class ModAssets
{
    public string Mod { get; set; } = "";
    public int Textures { get; set; }
    public int TexturesLoose { get; set; }
    public long VramBytes { get; set; }
    public long DiskBytes { get; set; }
    public int Meshes { get; set; }
    public int MeshesLoose { get; set; }
    public int Over2K { get; set; }
}

public sealed class AssetReport
{
    public string Taken { get; set; } = "";
    public int Textures { get; set; }
    public int TexturesLoose { get; set; }
    public int Meshes { get; set; }
    public int MeshesLoose { get; set; }
    public long VramBytes { get; set; }
    public long LooseBytes { get; set; }
    public long ArchivedBytes { get; set; }
    public int Unreadable { get; set; }
    public Dictionary<string, int> Formats { get; set; } = [];
    public Dictionary<string, long> FormatVram { get; set; } = [];
    public Dictionary<string, int> Sizes { get; set; } = [];
    public List<ModAssets> Mods { get; set; } = [];
    public List<TextureRow> Largest { get; set; } = [];
    /// <summary>The textures counted in Unreadable, each with why.</summary>
    public List<string> Broken { get; set; } = [];
    /// <summary>Uncompressed colour maps, no mips on a big texture, not a power of two, a format SSE does not support.</summary>
    public List<string> Warnings { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>`concord assets`: the winning-asset budget list-wide - every winning .dds header read (loose, or from its BSA
/// decompressing only the first bytes), format and resolution counts, an estimated VRAM total (bits per pixel x pixels x
/// 4/3 for a mip chain, x6 for a cube map), loose against archived files and bytes, meshes per mod, the largest
/// textures, and textures worth a look (uncompressed colour maps, big textures without mips, non-power-of-two sizes,
/// R5G6B5 / X1R5G5B5 which SSE does not support). An estimate of what the textures would take if all loaded at once:
/// the game streams, so this ranks mods, it does not predict a frame.</summary>
public static class AssetBudget
{
    public static DdsInfo? ReadDds(ReadOnlySpan<byte> h)
    {
        if (h.Length < 128 || h[0] != 'D' || h[1] != 'D' || h[2] != 'S' || h[3] != ' ') return null;
        var bytes = h.ToArray();
        int I(int o) => BitConverter.ToInt32(bytes, o);
        var height = I(12);
        var width = I(16);
        // no graphics card takes a side longer than 16,384: a number past it is no size but a damaged header
        if (width is < 1 or > 16384 || height is < 1 or > 16384) return null;
        var mips = Math.Max(1, I(28));
        var pfFlags = I(80);
        var fourCc = Encoding.ASCII.GetString(h.Slice(84, 4));
        var rgbBits = I(88);
        var caps2 = I(112);
        var cube = (caps2 & 0x200) != 0;
        string fmt;
        double bpp;
        var unsupported = false;
        if ((pfFlags & 0x4) != 0)
        {
            if (fourCc == "DX10" && h.Length < 148) return null;   // the file ends inside its header
            if (fourCc == "DX10")
            {
                var dxgi = I(128);
                (fmt, bpp) = Dxgi(dxgi);
                unsupported = dxgi is 85 or 86;
                if ((I(128 + 12) & 0x4) != 0) cube = true; // D3D10_RESOURCE_MISC_TEXTURECUBE
            }
            else (fmt, bpp) = fourCc switch
            {
                "DXT1" => ("BC1", 4), "DXT2" or "DXT3" => ("BC2", 8), "DXT4" or "DXT5" => ("BC3", 8),
                "ATI1" or "BC4U" or "BC4S" => ("BC4", 4), "ATI2" or "BC5U" or "BC5S" => ("BC5", 8),
                _ => ("fourcc " + fourCc.TrimEnd('\0'), 8),
            };
        }
        else
        {
            var r = I(92); var g = I(96); var b = I(100); var a = I(104);
            bpp = rgbBits > 0 ? rgbBits : 32;
            fmt = rgbBits switch
            {
                32 => (pfFlags & 0x1) != 0 ? "B8G8R8A8" : "B8G8R8X8",
                24 => "R8G8B8",
                16 when r == 0xF800 && g == 0x07E0 && b == 0x1F => "R5G6B5",
                16 when r == 0x7C00 && g == 0x03E0 && b == 0x1F => a != 0 ? "A1R5G5B5" : "X1R5G5B5",
                16 => "16-bit",
                8 => "L8/A8",
                _ => $"{rgbBits}-bit",
            };
            unsupported = fmt is "R5G6B5" or "X1R5G5B5";
        }
        return new DdsInfo(width, height, mips, fmt, bpp, cube, unsupported);
    }

    private static (string, double) Dxgi(int f) => f switch
    {
        71 or 72 => ("BC1", 4), 74 or 75 => ("BC2", 8), 77 or 78 => ("BC3", 8), 80 or 81 => ("BC4", 4), 83 or 84 => ("BC5", 8),
        95 or 96 => ("BC6H", 8), 98 or 99 => ("BC7", 8), 28 or 29 => ("R8G8B8A8", 32), 87 or 91 => ("B8G8R8A8", 32), 88 or 93 => ("B8G8R8X8", 32),
        10 => ("R16G16B16A16F", 64), 2 => ("R32G32B32A32F", 128), 61 => ("R8", 8), 65 => ("A8", 8), 49 => ("R8G8", 16), 56 => ("R16", 16),
        85 => ("B5G6R5", 16), 86 => ("B5G5R5A1", 16), 24 => ("R10G10B10A2", 32), 26 => ("R11G11B10F", 32),
        _ => ($"DXGI {f}", 32),
    };

    /// <summary>Bytes in VRAM: the top level, plus a third for the mip chain, x6 for a cube map.</summary>
    public static long Vram(DdsInfo d)
    {
        var top = (double)Math.Max(1, d.Width) * Math.Max(1, d.Height) * d.Bpp / 8;
        if (d.Format.StartsWith("BC")) top = Math.Max(top, d.Bpp * 2); // a block is at least 4x4
        var all = d.Mips > 1 ? top * 4 / 3 : top;
        return (long)(all * (d.Cube ? 6 : 1));
    }

    /// <summary>The file ends before its biggest level does: a broken download or a copy that stopped. Only where the format's size is known.</summary>
    private static bool CutShort(DdsInfo d, long bytes, bool dx10)
    {
        if (d.Format.StartsWith("fourcc") || d.Format.StartsWith("DXGI") || d.Format.EndsWith("-bit")) return false;
        var blocks = d.Format.StartsWith("BC");
        var pixels = blocks ? (d.Width + 3L) / 4 * 4 * ((d.Height + 3L) / 4 * 4) : (long)d.Width * d.Height;
        return bytes < (dx10 ? 148 : 128) + (long)(pixels * d.Bpp / 8);
    }

    private static string SizeBucket(int w, int h)
    {
        var m = Math.Max(w, h);
        return m switch { <= 256 => "<=256", <= 512 => "512", <= 1024 => "1K", <= 2048 => "2K", <= 4096 => "4K", _ => "8K+" };
    }

    private static bool Pow2(int n) => n > 0 && (n & (n - 1)) == 0;

    /// <summary>Colour maps (no _n / _m / _s / _g suffix): an uncompressed one is worth a look.</summary>
    private static bool ColourMap(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return !System.Text.RegularExpressions.Regex.IsMatch(name, @"_(n|msn|m|s|g|e|p|sk|em|b|bl|rmaos|cnr|h|d)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    public static AssetReport Build(VirtualData v, Func<string, bool>? modFilter = null, int top = 50, Action<string>? progress = null)
    {
        var r = new AssetReport { Taken = DateTime.Now.ToString("s") };
        var mods = new ConcurrentDictionary<string, ModAssets>(StringComparer.OrdinalIgnoreCase);
        var formats = new ConcurrentDictionary<string, int>();
        var formatVram = new ConcurrentDictionary<string, long>();
        var sizes = new ConcurrentDictionary<string, int>();
        var rows = new ConcurrentBag<TextureRow>();
        var warnings = new ConcurrentBag<string>();
        var broken = new ConcurrentBag<string>();
        int textures = 0, texLoose = 0, meshes = 0, meshLoose = 0, unreadable = 0;
        long vram = 0, looseBytes = 0, archBytes = 0;
        var winners = v.Files.Where(kv => kv.Value.Count > 0 && (kv.Key.EndsWith(".dds", StringComparison.Ordinal) || kv.Key.EndsWith(".nif", StringComparison.Ordinal)))
            .Select(kv => (Path: kv.Key, W: kv.Value[^1])).Where(x => modFilter == null || modFilter(x.W.Layer)).ToList();
        ModAssets M(string mod) => mods.GetOrAdd(mod, m => new ModAssets { Mod = m });
        // meshes: counted only
        foreach (var (path, w) in winners.Where(x => x.Path.EndsWith(".nif", StringComparison.Ordinal)))
        {
            meshes++;
            var m = M(w.Layer);
            lock (m) { m.Meshes++; if (w.Loose) m.MeshesLoose++; }
            if (w.Loose) meshLoose++;
        }
        var tex = winners.Where(x => x.Path.EndsWith(".dds", StringComparison.Ordinal)).ToList();
        // archived textures grouped by archive: one open per archive
        var byArchive = tex.Where(x => !x.W.Loose).GroupBy(x => x.W.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
        var loose = tex.Where(x => x.W.Loose).ToList();
        var done = 0;
        void One(string path, Provider w, byte[]? head, long disk)
        {
            Interlocked.Increment(ref textures);
            if (w.Loose) { Interlocked.Increment(ref texLoose); Interlocked.Add(ref looseBytes, disk); }
            else Interlocked.Add(ref archBytes, disk);
            var m = M(w.Layer);
            var d = head == null ? null : ReadDds(head);
            // an archive tells the packed size, which says nothing about the picture
            var cut = d != null && w.Loose && CutShort(d, disk, head!.Length >= 148 && head[84] == 'D' && head[85] == 'X' && head[86] == '1' && head[87] == '0');
            if (d == null || cut)
            {
                Interlocked.Increment(ref unreadable);
                lock (m) { m.Textures++; if (w.Loose) m.TexturesLoose++; m.DiskBytes += disk; }
                broken.Add($"{path} [{w.Layer}]: {(cut ? "the file ends too early" : head == null ? "could not be opened" : "no texture, or its first bytes are damaged")}");
                return;
            }
            var bytes = Vram(d);
            Interlocked.Add(ref vram, bytes);
            formats.AddOrUpdate(d.Format, 1, (_, n) => n + 1);
            formatVram.AddOrUpdate(d.Format, bytes, (_, n) => n + bytes);
            sizes.AddOrUpdate(SizeBucket(d.Width, d.Height), 1, (_, n) => n + 1);
            lock (m)
            {
                m.Textures++; if (w.Loose) m.TexturesLoose++;
                m.VramBytes += bytes; m.DiskBytes += disk;
                if (Math.Max(d.Width, d.Height) > 2048) m.Over2K++;
            }
            rows.Add(new TextureRow(path, w.Layer, w.Loose, d.Width, d.Height, d.Mips, d.Format, bytes));
            if (d.Unsupported) warnings.Add($"{path} [{w.Layer}]: {d.Format} - a format SSE does not support (shows wrong or crashes)");
            else if (d.Format is "B8G8R8A8" or "B8G8R8X8" or "R8G8B8A8" or "R8G8B8" && Math.Max(d.Width, d.Height) >= 1024 && ColourMap(path) && !path.Contains("/lod/") && !path.StartsWith("textures/interface/"))
                warnings.Add($"{path} [{w.Layer}]: uncompressed {d.Format} {d.Width}x{d.Height} ({bytes / 1048576.0:F1} MB) - BC7/BC1 would be a quarter or less");
            // LOD and terrain textures (xLODGen / TexGen / DynDOLOD write them without mips, atlases in any size), FaceGen
            // tints and interface art are made that way on purpose: counted, not flagged
            var generated = path.StartsWith("textures/lod/") || path.StartsWith("textures/terrain/") || path.Contains("/lod/") ||
                            path.StartsWith("textures/actors/character/facegendata/") || path.StartsWith("textures/interface/") ||
                            path.StartsWith("textures/dyndolod/");
            if (generated) return;
            if (d.Mips == 1 && Math.Max(d.Width, d.Height) >= 512)
                warnings.Add($"{path} [{w.Layer}]: {d.Width}x{d.Height} without mipmaps (shimmers at a distance, full size always read)");
            if (!Pow2(d.Width) || !Pow2(d.Height))
                warnings.Add($"{path} [{w.Layer}]: {d.Width}x{d.Height} is not a power of two");
        }
        Parallel.ForEach(loose, new ParallelOptions { MaxDegreeOfParallelism = 8 }, x =>
        {
            byte[]? head = null;
            long disk = 0;
            try
            {
                using var fs = new FileStream(x.W.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                disk = fs.Length;
                head = new byte[Math.Min(148, (int)Math.Min(fs.Length, 148))];
                var n = fs.Read(head, 0, head.Length);
                head = head[..n];
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            One(x.Path, x.W, head, disk);
            if (Interlocked.Increment(ref done) % 20000 == 0) progress?.Invoke($"assets: {done} / {tex.Count} textures");
        });
        Parallel.ForEach(byArchive, new ParallelOptions { MaxDegreeOfParallelism = 4 }, g =>
        {
            Bsa? bsa = null;
            try { bsa = Bsa.Open(g.Key); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
            foreach (var x in g)
            {
                byte[]? head = null;
                long disk = 0;
                if (bsa?.Find(x.W.Archive!) is { } e)
                {
                    disk = e.Size;
                    try { head = bsa.ReadHead(e, 148); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException) { }
                }
                One(x.Path, x.W, head, disk);
                if (Interlocked.Increment(ref done) % 20000 == 0) progress?.Invoke($"assets: {done} / {tex.Count} textures");
            }
        });
        r.Textures = textures; r.TexturesLoose = texLoose; r.Meshes = meshes; r.MeshesLoose = meshLoose; r.Unreadable = unreadable;
        r.VramBytes = vram; r.LooseBytes = looseBytes; r.ArchivedBytes = archBytes;
        r.Formats = formats.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        r.FormatVram = formatVram.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        string[] order = ["<=256", "512", "1K", "2K", "4K", "8K+"];
        r.Sizes = order.Where(sizes.ContainsKey).ToDictionary(k => k, k => sizes[k]);
        r.Mods = mods.Values.OrderByDescending(m => m.VramBytes).ThenByDescending(m => m.Meshes).ToList();
        r.Largest = rows.OrderByDescending(x => x.VramBytes).ThenBy(x => x.Path, StringComparer.Ordinal).Take(top).ToList();
        r.Warnings = warnings.OrderBy(x => x, StringComparer.Ordinal).ToList();
        r.Broken = broken.OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (r.Unreadable > 0) r.Notes.Add($"{Count(r.Unreadable)} could not be read and {(r.Unreadable == 1 ? "has" : "have")} no size here. Reinstall the mod, or put the file there again: the list is below");
        return r;
    }

    private static string Count(int n) => n == 1 ? "1 texture" : $"{n:N0} textures";

    private static string Mb(long b) => b >= 1L << 30 ? $"{b / 1073741824.0:F1} GB" : $"{b / 1048576.0:F0} MB";

    public static string Summary(AssetReport r) =>
        $"assets: {(r.Unreadable > 0 ? $"{Count(r.Unreadable)} could not be read, so {(r.Unreadable == 1 ? "its size is" : "their sizes are")} missing here; " : "")}{r.Warnings.Count} texture(s) worth a look (the per-mod table names the heaviest mods); {r.Textures:N0} winning textures " +
        $"({r.TexturesLoose:N0} loose, {r.Textures - r.TexturesLoose:N0} in archives), {Mb(r.LooseBytes)} loose / {Mb(r.ArchivedBytes)} archived on disk; " +
        $"{r.Meshes:N0} meshes ({r.MeshesLoose:N0} loose); sizes {string.Join(" ", r.Sizes.Select(kv => $"{kv.Key}:{kv.Value:N0}"))}; " +
        $"sum of all textures in VRAM ~{Mb(r.VramBytes)} (an upper bound: the game loads only what is near the player)";

    public static string Render(AssetReport r, int mods = 60)
    {
        var sb = new StringBuilder("# Asset budget\n\n").AppendLine(Summary(r)).AppendLine();
        sb.AppendLine("VRAM = bits per pixel x pixels, +1/3 with mipmaps, x6 for cube maps: the size if every winning texture were loaded at once. The game streams; use it to rank, not to predict.");
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        if (r.Broken.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Could not be read ({r.Broken.Count})").AppendLine();
            foreach (var b in r.Broken.Take(200)) sb.AppendLine("- " + b);
            if (r.Broken.Count > 200) sb.AppendLine($"- ... {r.Broken.Count - 200} more in assets-budget.json");
        }
        sb.AppendLine().AppendLine("## Formats").AppendLine().AppendLine("| format | textures | VRAM |").AppendLine("|---|---|---|");
        foreach (var (f, n) in r.Formats) sb.AppendLine($"| {f} | {n:N0} | {Mb(r.FormatVram.GetValueOrDefault(f))} |");
        sb.AppendLine().AppendLine("## Sizes (largest side)").AppendLine();
        foreach (var (k, n) in r.Sizes) sb.AppendLine($"- {k}: {n:N0}");
        sb.AppendLine().AppendLine($"## Mods by VRAM (top {mods})").AppendLine().AppendLine("| mod | textures (loose) | VRAM | on disk | over 2K | meshes (loose) |").AppendLine("|---|---|---|---|---|---|");
        foreach (var m in r.Mods.Take(mods))
            sb.AppendLine($"| {m.Mod.Replace("|", "\\|")} | {m.Textures:N0} ({m.TexturesLoose:N0}) | {Mb(m.VramBytes)} | {Mb(m.DiskBytes)} | {m.Over2K:N0} | {m.Meshes:N0} ({m.MeshesLoose:N0}) |");
        sb.AppendLine().AppendLine("## Largest textures").AppendLine().AppendLine("| texture | mod | size | mips | format | VRAM |").AppendLine("|---|---|---|---|---|---|");
        foreach (var t in r.Largest) sb.AppendLine($"| {t.Path} | {t.Mod.Replace("|", "\\|")}{(t.Loose ? "" : " (archive)")} | {t.Width}x{t.Height} | {t.Mips} | {t.Format} | {Mb(t.VramBytes)} |");
        if (r.Warnings.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Worth a look ({r.Warnings.Count})").AppendLine();
            foreach (var w in r.Warnings.Take(500)) sb.AppendLine("- " + w);
            if (r.Warnings.Count > 500) sb.AppendLine($"- ... {r.Warnings.Count - 500} more in assets-budget.json");
        }
        return sb.ToString();
    }
}
