using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Concord.Core.ReleaseKit;

public sealed class PackageResult
{
    public string Main { get; set; } = "";
    public string? Pdb { get; set; }
    public string Sums { get; set; } = "";
    public List<string> Entries { get; set; } = [];
    public List<string> PdbEntries { get; set; } = [];
    /// <summary>file name -> sha256 (lowercase hex), as SHA256SUMS lists them.</summary>
    public Dictionary<string, string> Sha256 { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>`concord release package`: an SKSE plugin's release archives, laid out for a mod manager.
///   &lt;Name&gt;-&lt;version&gt;.zip      SKSE/Plugins/&lt;dll&gt; + SKSE/Plugins/&lt;folder&gt;/&lt;every file of --docs&gt; (README, LICENSE,
///                             NOTICE, THIRD-PARTY-NOTICES, ...)
///   &lt;Name&gt;-&lt;version&gt;-pdb.zip  the .pdb at the root, with the licence files of --docs
///   SHA256SUMS                 the DLL, the PDB and both zips (sha256sum's format: "hash *name")
/// Members sorted, forward slashes, one fixed time (the DLL's write time), so the same input gives the same zip.</summary>
public static class ReleasePackage
{
    public static PackageResult Pack(string dll, string? pdb, string name, string version, string outDir, string? docs, string? folder)
    {
        if (!File.Exists(dll)) throw new FileNotFoundException($"no DLL {dll}", dll);
        if (pdb != null && !File.Exists(pdb)) throw new FileNotFoundException($"no PDB {pdb}", pdb);
        if (docs != null && !Directory.Exists(docs)) throw new DirectoryNotFoundException($"no docs folder {docs}");
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || version.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("--name and --version must be file-name safe");
        Directory.CreateDirectory(outDir);
        var r = new PackageResult();
        var dllName = System.IO.Path.GetFileName(dll);
        folder ??= System.IO.Path.GetFileNameWithoutExtension(dll);
        var when = File.GetLastWriteTime(dll);
        var docFiles = docs == null ? [] : Directory.EnumerateFiles(docs, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Rel: System.IO.Path.GetRelativePath(docs, f).Replace('\\', '/')))
            .Where(f => !f.Rel.Split('/').Any(p => p.StartsWith('.'))).OrderBy(f => f.Rel, StringComparer.Ordinal).ToList();
        if (!docFiles.Any(f => IsLicence(f.Rel))) r.Notes.Add("--docs has no LICENSE / COPYING file: the release check will call that an error for a DLL");

        var main = new List<(string Entry, string File)> { ($"SKSE/Plugins/{dllName}", dll) };
        main.AddRange(docFiles.Select(f => ($"SKSE/Plugins/{folder}/{f.Rel}", f.Full)));
        r.Main = System.IO.Path.Combine(outDir, $"{name}-{version}.zip");
        Zip(r.Main, main, when);
        r.Entries = main.Select(m => m.Entry).ToList();
        if (pdb != null)
        {
            var side = new List<(string, string)> { (System.IO.Path.GetFileName(pdb), pdb) };
            side.AddRange(docFiles.Where(f => !f.Rel.Contains('/') && IsLicence(f.Rel)).Select(f => (f.Rel, f.Full)));
            r.Pdb = System.IO.Path.Combine(outDir, $"{name}-{version}-pdb.zip");
            Zip(r.Pdb, side, when);
            r.PdbEntries = side.Select(s => s.Item1).ToList();
        }
        foreach (var f in new[] { dll, pdb, r.Main, r.Pdb }.Where(f => f != null)) r.Sha256[System.IO.Path.GetFileName(f!)] = Sha(f!);
        r.Sums = System.IO.Path.Combine(outDir, "SHA256SUMS");
        Util.AtomicFile.WriteAllText(r.Sums, string.Concat(r.Sha256.Select(kv => $"{kv.Value} *{kv.Key}\n")));
        return r;
    }

    public static bool IsLicence(string rel)
    {
        var n = System.IO.Path.GetFileName(rel).ToLowerInvariant();
        return n.StartsWith("license") || n.StartsWith("licence") || n.StartsWith("copying") || n.StartsWith("notice") ||
               n.Contains("third") && n.Contains("part");
    }

    public static string Sha(string file)
    {
        using var fs = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private static void Zip(string path, List<(string Entry, string File)> members, DateTime when)
    {
        // zip times run from 1980; a DLL time before that (or a broken one) is no reason to fail
        var stamp = new DateTimeOffset(when < new DateTime(1980, 1, 2) ? new DateTime(1980, 1, 2) : when);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var z = new ZipArchive(fs, ZipArchiveMode.Create, false, Encoding.UTF8))
            foreach (var (entry, file) in members.OrderBy(m => m.Entry, StringComparer.Ordinal))
            {
                var e = z.CreateEntry(entry, CompressionLevel.SmallestSize);
                e.LastWriteTime = stamp;
                using var to = e.Open();
                using var from = File.OpenRead(file);
                from.CopyTo(to);
            }
        File.Move(tmp, path, overwrite: true);
    }
}
