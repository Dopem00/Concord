using System.Text;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The caches that save a command from re-reading what did not change: archive indexes (cache\bsa-index.bin)
/// and file hashes (cache\file-hashes.json) - reuse, re-read after a change, and pruning of files that are gone.</summary>
public static class ArchiveCacheTests
{
    /// <summary>A minimal SE archive (v105, folder and file names stored) listing the given paths; contents are empty.</summary>
    internal static void WriteBsa(string file, params string[] paths)
    {
        var folders = paths.Select(p => p.Replace('/', '\\')).GroupBy(p => p[..p.LastIndexOf('\\')]).ToList();
        var cp = Encoding.Latin1;
        using var bw = new BinaryWriter(File.Create(file));
        bw.Write(0x00415342u); // "BSA\0"
        bw.Write(105u);
        bw.Write(36u); // folder records follow the header
        bw.Write(0x3u); // folder names + file names
        bw.Write((uint)folders.Count);
        bw.Write((uint)paths.Length);
        bw.Write((uint)folders.Sum(f => f.Key.Length + 1));
        bw.Write((uint)paths.Sum(p => p.Length - p.LastIndexOf('/')));
        bw.Write(0u); // file flags
        foreach (var f in folders)
        {
            bw.Write(0ul); // name hash (not checked)
            bw.Write((uint)f.Count());
            bw.Write(0u);
            bw.Write(0ul); // offset (not used for listing)
        }
        foreach (var f in folders)
        {
            bw.Write((byte)(f.Key.Length + 1));
            bw.Write(cp.GetBytes(f.Key + "\0"));
            foreach (var _ in f)
            {
                bw.Write(0ul);
                bw.Write(0u);
                bw.Write(0u);
            }
        }
        foreach (var p in folders.SelectMany(f => f)) bw.Write(cp.GetBytes(p[(p.LastIndexOf('\\') + 1)..] + "\0"));
    }

    /// <summary>A sandbox whose INI loads one archive, "Test - Misc.bsa" in Config Mod.</summary>
    private static (Sandbox Sb, string Bsa) WithArchive(params string[] paths)
    {
        var sb = new Sandbox();
        sb.Write("profiles/Test/skyrim.ini", "[Archive]\nsResourceArchiveList=Test - Misc.bsa\n");
        var bsa = Path.Combine(sb.Root, "mods", "Config Mod", "Test - Misc.bsa");
        WriteBsa(bsa, paths);
        return (sb, bsa);
    }

    [Test]
    public static void Archive_indexes_are_cached_by_size_and_time_and_reread_after_a_change()
    {
        var (sb, bsa) = WithArchive("textures/a/one.dds", "textures/a/two.dds", "meshes/b/three.nif");
        using var _ = sb;
        Assert.Equal(0, sb.Run("inventory").Code, "inventory");
        var cacheDir = Path.Combine(sb.Ws, "cache");
        Assert.True(File.Exists(Path.Combine(cacheDir, ArchiveIndexCache.FileName)), "a command that builds the Data folder writes the cache");

        var c = ArchiveIndexCache.Load(cacheDir);
        Assert.Equal(1, c.Known, "one archive indexed");
        Assert.Equal("meshes/b/three.nif|textures/a/one.dds|textures/a/two.dds", string.Join("|", c.Paths(bsa).Order()), "paths from the cache");
        Assert.Equal((1, 0), (c.Hits, c.Misses), "unchanged archive: a cache hit");

        WriteBsa(bsa, "textures/a/one.dds", "sound/fx/new.wav");
        File.SetLastWriteTimeUtc(bsa, DateTime.UtcNow.AddMinutes(1));
        var again = ArchiveIndexCache.Load(cacheDir);
        Assert.Equal("sound/fx/new.wav|textures/a/one.dds", string.Join("|", again.Paths(bsa).Order()), "a changed archive is read again");
        Assert.Equal((0, 1), (again.Hits, again.Misses), "changed archive: a miss");

        // the virtual Data folder is the same with and without the cache
        var profile = new Instance(sb.Root).Profile("Test");
        VirtualData.IndexCacheDir = cacheDir;
        var cached = VirtualData.Build(profile);
        var cachedAgain = VirtualData.Build(profile); // the second build reads only the cache
        VirtualData.IndexCacheDir = null;
        var direct = VirtualData.Build(profile);
        foreach (var v in new[] { cached, cachedAgain })
        {
            Assert.Equal(direct.Files.Count, v.Files.Count, "same paths");
            Assert.Equal(direct.Winner("sound/fx/new.wav")?.Archive, v.Winner("sound/fx/new.wav")?.Archive, "same winner");
        }
        Assert.Equal("sound/fx/new.wav", cachedAgain.Winner("Sound\\FX\\New.wav")?.Archive, "archived file found through the cache");
    }

    [Test]
    public static void Archive_cache_drops_archives_that_are_gone_and_survives_damage()
    {
        var (sb, bsa) = WithArchive("textures/a/one.dds");
        using var _ = sb;
        var cacheDir = Path.Combine(sb.Ws, "cache");
        var other = Path.Combine(sb.Root, "mods", "Dll Mod", "Other.bsa");
        WriteBsa(other, "meshes/x/y.nif");
        var c = ArchiveIndexCache.Load(cacheDir);
        c.Paths(bsa);
        c.Paths(other);
        c.Save();

        File.Delete(other);
        var next = ArchiveIndexCache.Load(cacheDir);
        Assert.Equal(2, next.Known, "both remembered");
        next.Save(); // asked for neither: the one still on disk stays
        Assert.Equal(1, next.Pruned, "the deleted archive is pruned");
        Assert.Equal(1, ArchiveIndexCache.Load(cacheDir).Known, "only the existing archive is kept");

        File.WriteAllText(Path.Combine(cacheDir, ArchiveIndexCache.FileName), "not a cache");
        var damaged = ArchiveIndexCache.Load(cacheDir);
        Assert.Equal(0, damaged.Known, "a damaged cache starts empty");
        Assert.Equal("textures/a/one.dds", string.Join("|", damaged.Paths(bsa)), "and is rebuilt from the archive");
        damaged.Save();
        Assert.Equal(1, ArchiveIndexCache.Load(cacheDir).Known, "rebuilt cache saved");
    }

    [Test]
    public static void Archive_cache_survives_damage_anywhere_in_the_file()
    {
        var (sb, bsa) = WithArchive("textures/a/one.dds");
        using var _ = sb;
        var cacheDir = Path.Combine(sb.Ws, "cache");
        var c = ArchiveIndexCache.Load(cacheDir);
        c.Paths(bsa);
        c.Save();
        var file = Path.Combine(cacheDir, ArchiveIndexCache.FileName);
        var good = File.ReadAllBytes(file);
        for (var at = 0; at + 5 <= good.Length; at++) // a string length or a count that cannot be, at every place
            foreach (var fill in new byte[] { 0xFF, 0x7F })
            {
                var bad = (byte[])good.Clone();
                bad.AsSpan(at, 5).Fill(fill);
                File.WriteAllBytes(file, bad);
                ArchiveIndexCache.Load(cacheDir); // throws nothing
            }
        var length = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        File.WriteAllBytes(file, [.. good.AsSpan(0, 12), .. length, .. good.AsSpan(17)]); // the first archive's name
        var damaged = ArchiveIndexCache.Load(cacheDir);
        Assert.Equal(0, damaged.Known, "a damaged string length starts it empty");
        Assert.Equal("textures/a/one.dds", string.Join("|", damaged.Paths(bsa)), "and is rebuilt from the archive");
    }

    [Test]
    public static void Hash_cache_drops_files_that_are_gone()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        foreach (var f in new[] { "hashes.json", "file-hashes.json" }) File.Delete(Path.Combine(ws.CacheDir, f));
        var keep = Path.Combine(sb.Root, "mods", "Config Mod", "SKSE", "Plugins", "ConfigMod.ini");
        var gone = Path.Combine(sb.Root, "mods", "Dll Mod", "SKSE", "Plugins", "DllMod.dll");
        var h = HashCache.Load(ws);
        foreach (var f in new[] { keep, gone }) h.Get(f, new FileInfo(f).Length, File.GetLastWriteTimeUtc(f).Ticks);
        h.Save();

        File.Delete(gone);
        var next = HashCache.Load(ws);
        Assert.Equal(2, next.Known, "both remembered");
        next.Save(); // another command asked for neither: the one on disk stays
        Assert.Equal(1, next.Pruned, "the deleted file is pruned");
        Assert.Equal(1, HashCache.Load(ws).Known, "only the existing file is kept");
    }
}
