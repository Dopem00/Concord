using System.IO.Compression;
using System.Text;

namespace Concord.Core.Live;

/// <summary>Concord Companion's MO2-installable archive (companion\README.md, "Package"): release\ConcordCompanion-&lt;version&gt;.zip
/// whose root is the game's Data folder - the DLL in SKSE\Plugins, its README, LICENSE, NOTICE and THIRD-PARTY-NOTICES
/// in a folder beside it (SKSE loads only the *.dll files there), so a standalone upload carries its notices too. The
/// companion carries Concord's version (CMakeLists.txt reads it from Concord.csproj); the check reads it back from the DLL's SKSEPlugin_Version data, so an archive never pairs a DLL with another Concord.
/// The version stays the same between releases, so the DLL also carries a hash of the companion source it was built from
/// (<see cref="SourceHash"/>); the checks compare it with the repository's when concord.exe runs from one.</summary>
public static class CompanionPackage
{
    public const string DllEntry = "SKSE/Plugins/ConcordCompanion.dll";
    public const string ReadmeEntry = "SKSE/Plugins/ConcordCompanion/README.md";
    public const string LicenseEntry = "SKSE/Plugins/ConcordCompanion/LICENSE";
    public const string NoticeEntry = "SKSE/Plugins/ConcordCompanion/NOTICE";
    public const string ThirdPartyEntry = "SKSE/Plugins/ConcordCompanion/THIRD-PARTY-NOTICES.md";
    public static readonly string[] Entries = [DllEntry, ReadmeEntry, LicenseEntry, NoticeEntry, ThirdPartyEntry];
    public const string PluginName = "ConcordCompanion";

    /// <summary>What the README must name: the companion's requirements and the mod it cannot run beside.</summary>
    public static readonly string[] Requirements = ["SKSE", "Address Library", "MCM Bridge", "MCM Helper", "MCM Unlocked"];

    /// <summary>Text that means the builder's folders leaked into the DLL (CMakeLists.txt trims them with /d1trimfile).</summary>
    private static readonly string[] LeakMarks = [@"Modding\Build", "Modding/Build", @"Modding\Concord", "Modding/Concord", @"\Users\", "/Users/"];

    /// <summary>What precedes the 64 hex digits of the source hash inside the DLL (Jobs.h kSourceTag).</summary>
    public const string SourceTag = "ConcordCompanionSource:";

    public static string FileName(string version) => $"ConcordCompanion-{version}.zip";

    /// <summary>The files the DLL is built from, relative with "/" and sorted ordinally - CMakeLists.txt hashes the same set:
    /// CMakeLists.txt, PCH.h, vcpkg.json and everything under src and include (not the README).</summary>
    public static List<string> SourceFiles(string companionDir)
    {
        var files = new List<string>();
        foreach (var sub in new[] { "src", "include" })
            if (Directory.Exists(Path.Combine(companionDir, sub)))
                files.AddRange(Directory.EnumerateFiles(Path.Combine(companionDir, sub), "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(companionDir, f).Replace('\\', '/')));
        files.AddRange(["CMakeLists.txt", "PCH.h", "vcpkg.json"]);
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    /// <summary>The companion source hash, as CMakeLists.txt computes it: per file the SHA-256 of its text with CRLF as LF,
    /// then the SHA-256 of "path\nfilehash\n" for every file in <see cref="SourceFiles"/> order (lowercase hex). A missing
    /// file hashes as empty text (CMake would stop: the hashes then differ, which is right).</summary>
    public static string SourceHash(string companionDir)
    {
        var manifest = new StringBuilder();
        foreach (var rel in SourceFiles(companionDir))
        {
            var file = Path.Combine(companionDir, rel);
            var text = File.Exists(file) ? File.ReadAllBytes(file) : [];
            manifest.Append(rel).Append('\n').Append(Hex(Lf(text))).Append('\n');
        }
        return Hex(Encoding.UTF8.GetBytes(manifest.ToString()));

        static string Hex(byte[] b) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b));
        static byte[] Lf(byte[] b)
        {
            var o = new List<byte>(b.Length);
            for (var i = 0; i < b.Length; i++)
                if (!(b[i] == '\r' && i + 1 < b.Length && b[i + 1] == '\n')) o.Add(b[i]);
            return o.ToArray();
        }
    }

    /// <summary>The Concord repository above concord.exe (the folder with Concord.sln), or null for a concord.exe without one.</summary>
    public static string? Repo()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) return dir.FullName;
        return null;
    }

    /// <summary>The source hash of the repository's companion folder, or null without a repository (then only the version is
    /// compared).</summary>
    public static string? RepoSourceHash() => Repo() is { } repo && Directory.Exists(Path.Combine(repo, "companion"))
        ? SourceHash(Path.Combine(repo, "companion")) : null;

    public static string Short(string hash) => hash.Length > 12 ? hash[..12] : hash;

    /// <summary>Concord's own version (x.y.z) - the companion must carry the same one.</summary>
    public static string ConcordVersion() =>
        (System.Reflection.Assembly.GetEntryAssembly() ?? typeof(CompanionPackage).Assembly).GetName().Version?.ToString(3) ?? "?";

    /// <summary>What the PE file says about itself: x64, its exports, and from SKSEPlugin_Version the plugin's name and
    /// version (CommonLib's REL::Version::pack: major 8 bits, minor 8, patch 12, build 4).</summary>
    public sealed record DllInfo(bool X64, IReadOnlyList<string> Exports, string? Name, string? Version, string? Source = null);

    /// <summary>The source hash after <see cref="SourceTag"/> in the DLL's bytes, or null (a DLL built before it had one).</summary>
    public static string? ReadSource(byte[] pe)
    {
        var tag = Encoding.ASCII.GetBytes(SourceTag);
        var at = pe.AsSpan().IndexOf(tag);
        if (at < 0 || at + tag.Length + 64 > pe.Length) return null;
        var hash = Encoding.ASCII.GetString(pe, at + tag.Length, 64);
        return hash.All(Uri.IsHexDigit) ? hash.ToLowerInvariant() : null;
    }

    public static DllInfo? ReadDll(byte[] pe)
    {
        try
        {
            if (pe.Length < 0x40 || pe[0] != 'M' || pe[1] != 'Z') return null;
            var nt = I32(pe, 0x3C);
            if (U32(pe, nt) != 0x00004550) return null;  // "PE\0\0"
            var x64 = U16(pe, nt + 4) == 0x8664;
            var sections = U16(pe, nt + 6);
            var opt = nt + 24;
            if (U16(pe, opt) != 0x20B) return new DllInfo(x64, [], null, null);  // not PE32+
            var table = opt + U16(pe, nt + 20);
            int Offset(uint rva)
            {
                for (var i = 0; i < sections; i++)
                {
                    var s = table + i * 40;
                    uint va = U32(pe, s + 12), size = Math.Max(U32(pe, s + 8), U32(pe, s + 16));
                    if (rva >= va && rva < va + size) return checked((int)(rva - va + U32(pe, s + 20)));
                }
                throw new InvalidDataException($"RVA 0x{rva:X} is in no section");
            }
            var exportRva = U32(pe, opt + 112);
            if (exportRva == 0) return new DllInfo(x64, [], null, null);
            var dir = Offset(exportRva);
            var count = (int)U32(pe, dir + 24);
            int funcs = Offset(U32(pe, dir + 28)), names = Offset(U32(pe, dir + 32)), ords = Offset(U32(pe, dir + 36));
            var exports = new List<string>();
            string? name = null, version = null;
            for (var i = 0; i < count; i++)
            {
                var export = CString(pe, Offset(U32(pe, names + i * 4)), 256);
                exports.Add(export);
                if (export != "SKSEPlugin_Version") continue;
                var data = Offset(U32(pe, funcs + U16(pe, ords + i * 2) * 4));
                var v = U32(pe, data + 4);
                version = $"{v >> 24 & 0xFF}.{v >> 16 & 0xFF}.{v >> 4 & 0xFFF}";
                name = CString(pe, data + 8, 256);
            }
            return new DllInfo(x64, exports, name, version, ReadSource(pe));
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>Why this DLL is not the companion of Concord <paramref name="version"/> (empty: it is). With
    /// <paramref name="source"/> (the repository's <see cref="SourceHash"/>) it must also be built from that source.</summary>
    public static List<string> CheckDll(byte[] pe, string version, string? source = null)
    {
        var info = ReadDll(pe);
        if (info == null) return ["the DLL is not a readable PE file"];
        var problems = new List<string>();
        if (!info.X64) problems.Add("the DLL is not x64");
        foreach (var export in new[] { "SKSEPlugin_Load", "SKSEPlugin_Version" })
            if (!info.Exports.Contains(export)) problems.Add($"the DLL does not export {export} (SKSE will not load it)");
        if (info.Name != null && info.Name != PluginName) problems.Add($"the DLL calls itself '{info.Name}', not {PluginName}");
        if (info.Version != null && info.Version != version) problems.Add($"the DLL is version {info.Version}, Concord is {version} - rebuild it (tools/package-companion.ps1)");
        if (SourceProblem(info.Source, source) is { } sp) problems.Add(sp + " - rebuild it (tools/package-companion.ps1)");
        var text = Encoding.Latin1.GetString(pe);
        foreach (var mark in LeakMarks)
            if (text.Contains(mark, StringComparison.OrdinalIgnoreCase)) problems.Add($"the DLL holds a build path ('{mark}')");
        return problems;
    }

    /// <summary>The requirements the README does not name.</summary>
    public static List<string> MissingRequirements(string readme) =>
        Requirements.Where(r => !readme.Contains(r, StringComparison.Ordinal)).ToList();

    /// <summary>Writes the archive into <paramref name="outDir"/> and checks it; throws with every problem when the DLL or
    /// the result is not right (nothing is left behind then).</summary>
    public static string Pack(string dll, string readme, string license, string notice, string thirdParty, string version, string outDir,
        string? source = null)
    {
        var problems = CheckDll(File.ReadAllBytes(dll), version, source);
        problems.AddRange(MissingRequirements(File.ReadAllText(readme)).Select(r => $"the README does not name {r}"));
        if (problems.Count > 0) throw new InvalidDataException($"{dll}: not packaged:\n  " + string.Join("\n  ", problems));
        Directory.CreateDirectory(outDir);
        var zip = Path.Combine(outDir, FileName(version));
        var temp = zip + ".tmp";
        using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            foreach (var (entry, file) in new[] { (DllEntry, dll), (ReadmeEntry, readme), (LicenseEntry, license), (NoticeEntry, notice), (ThirdPartyEntry, thirdParty) })
                archive.CreateEntryFromFile(file, entry, CompressionLevel.Optimal);
        problems = Check(temp, version, source);
        if (problems.Count > 0)
        {
            File.Delete(temp);
            throw new InvalidDataException($"{zip}: the archive failed its check:\n  " + string.Join("\n  ", problems));
        }
        File.Move(temp, zip, overwrite: true);
        return zip;
    }

    /// <summary>Why <paramref name="zip"/> is not an installable companion of Concord <paramref name="version"/> (empty: it is):
    /// exactly the five entries with "/" separators, the DLL's own check, the README naming every requirement, the GPL, a
    /// NOTICE naming the GPL and third-party notices naming CommonLib.</summary>
    public static List<string> Check(string zip, string version, string? source = null)
    {
        var problems = new List<string>();
        using var archive = ZipFile.OpenRead(zip);
        var names = archive.Entries.Select(e => e.FullName).ToList();
        foreach (var n in names.Where(n => n.Contains('\\'))) problems.Add($"entry '{n}' uses '\\' (MO2 needs '/')");
        foreach (var n in names.Where(n => !Entries.Contains(n.Replace('\\', '/')))) problems.Add($"unexpected entry '{n}'");
        foreach (var e in Entries.Where(e => !names.Any(n => n.Replace('\\', '/') == e))) problems.Add($"missing {e}");
        string? Read(string entry)
        {
            var e = archive.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/') == entry);
            if (e == null) return null;
            using var s = e.Open();
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
        if (archive.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/') == DllEntry) is { } dll)
        {
            using var s = dll.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            problems.AddRange(CheckDll(m.ToArray(), version, source));
        }
        if (Read(ReadmeEntry) is { } readme) problems.AddRange(MissingRequirements(readme).Select(r => $"the README does not name {r}"));
        if (Read(LicenseEntry) is { } license && !license.Contains("GNU GENERAL PUBLIC LICENSE")) problems.Add("the LICENSE is not the GPL");
        if (Read(NoticeEntry) is { } notice && !System.Text.RegularExpressions.Regex.IsMatch(notice, @"GNU\s+General\s+Public\s+License", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) problems.Add("the NOTICE does not name the GPL");
        if (Read(ThirdPartyEntry) is { } third && !third.Contains("CommonLib", StringComparison.Ordinal)) problems.Add("the third-party notices do not name CommonLib (the companion's library)");
        return problems;
    }

    /// <summary>A note when the companion (status.json's "companion" / "source", or the DLL's) is not this Concord's version,
    /// or - when <paramref name="repoSource"/> is known - not built from the repository's companion source.</summary>
    public static string? VersionNote(string? companion, string concord, string? companionSource = null, string? repoSource = null, bool? fromSource = null, string? appDir = null)
    {
        if (companion == null) return null;
        // a user's Concord (no source checkout) is never told about the build script; the zip is named only where it is
        if (companion != concord && !(fromSource ?? Repo() != null))
            return ShippedZip(concord, appDir) is { } shipped
                ? $"the companion is version {companion}, Concord is {concord} - install {shipped} in Concord's folder through Mod Organizer"
                // 0.2.0: the companion is its own download on every site, never inside the Concord zip (22 Dec: the note
                // said "keep it until a release brings one" while the release had it as the optional file)
                : $"the companion is version {companion}, Concord is {concord} - it still reads your menus; to update it, download {FileName(concord)} (its own download beside Concord's: an asset of the GitHub release, the optional file \"Concord Companion\" on Nexus and Dwemer) and install it through Mod Organizer";
        if (companion != concord)
            return $"the companion is version {companion}, Concord is {concord} - install {FileName(concord)} (tools/package-companion.ps1) into the profile";
        return SourceProblem(companionSource, repoSource) is { } sp ? $"{sp} - rebuild and install {FileName(concord)} (tools/package-companion.ps1)" : null;
    }

    /// <summary>This version's companion zip when somebody put it into Concord's folder, relative to it: in companion\ (up to
    /// 0.2.3 the download from GitHub or Dwemer had it there) or beside concord.exe; null when it is not there, which is the
    /// usual case since 0.2.4: the companion is a download of its own.</summary>
    internal static string? ShippedZip(string concord, string? appDir = null)
    {
        var dir = appDir ?? Setup.ToolFinder.ConcordDir;
        foreach (var rel in new[] { Path.Combine("companion", FileName(concord)), FileName(concord) })
            if (File.Exists(Path.Combine(dir, rel))) return rel;
        return null;
    }

    /// <summary>Why a companion with source hash <paramref name="dll"/> is not built from <paramref name="repo"/> (null: it is,
    /// or the repository's hash is unknown).</summary>
    private static string? SourceProblem(string? dll, string? repo) =>
        repo == null || dll == repo ? null
            : dll == null ? "the companion carries no source hash (a build from before the source check)"
            : $"the companion is built from other source ({Short(dll)}), the repository's companion is {Short(repo)}";

    private static ushort U16(byte[] b, int o) => BitConverter.ToUInt16(b, o);
    private static uint U32(byte[] b, int o) => BitConverter.ToUInt32(b, o);
    private static int I32(byte[] b, int o) => BitConverter.ToInt32(b, o);

    private static string CString(byte[] b, int o, int max)
    {
        var end = o;
        while (end < b.Length && end - o < max && b[end] != 0) end++;
        return Encoding.ASCII.GetString(b, o, end - o);
    }
}
