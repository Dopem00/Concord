using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Live;

namespace Concord.Tests;

/// <summary>Concord Companion's archive: the MO2 layout, the DLL's own name / version / exports read from the PE file,
/// one version for Concord and the companion, the README naming every requirement.</summary>
public static class CompanionPackageTests
{
    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Concord.sln not found above the test binary");
    }

    /// <summary>A minimal x64 PE file with one section: an export table naming <paramref name="exports"/> (all pointing at
    /// the SKSEPlugin_Version data: dataVersion, REL::Version-packed version, name) and <paramref name="text"/> after it.</summary>
    internal static byte[] FakeDll(string name, string version, string[] exports, string text = "")
    {
        var b = new byte[0x600];
        void U16(int o, int v) => BitConverter.GetBytes((ushort)v).CopyTo(b, o);
        void U32(int o, uint v) => BitConverter.GetBytes(v).CopyTo(b, o);
        void Str(int o, string s) => Encoding.ASCII.GetBytes(s).CopyTo(b, o);
        int File(uint rva) => (int)(rva - 0x1000 + 0x200);
        Str(0, "MZ");
        U32(0x3C, 0x40);
        Str(0x40, "PE\0\0");
        U16(0x44, 0x8664);
        U16(0x46, 1);
        U16(0x54, 240);
        const int opt = 0x58;
        U16(opt, 0x20B);
        U32(opt + 108, 16);
        U32(opt + 112, 0x1000);
        U32(opt + 116, 0x100);
        const int section = opt + 240;
        U32(section + 8, 0x400);
        U32(section + 12, 0x1000);
        U32(section + 16, 0x400);
        U32(section + 20, 0x200);
        var dir = File(0x1000);
        U32(dir + 24, (uint)exports.Length);
        U32(dir + 28, 0x1040);
        U32(dir + 32, 0x1060);
        U32(dir + 36, 0x1080);
        for (var i = 0; i < exports.Length; i++)
        {
            U32(File(0x1040) + i * 4, 0x1200);
            U32(File(0x1060) + i * 4, (uint)(0x10A0 + i * 32));
            U16(File(0x1080) + i * 2, i);
            Str(File((uint)(0x10A0 + i * 32)), exports[i]);
        }
        var v = version.Split('.').Select(uint.Parse).ToArray();
        U32(File(0x1200), 1);
        U32(File(0x1204), v[0] << 24 | v[1] << 16 | v[2] << 4);
        Str(File(0x1208), name);
        Str(File(0x1300), text);
        return b;
    }

    private static readonly string[] SkseExports = ["SKSEPlugin_Load", "SKSEPlugin_Version"];

    [Test]
    public static void The_dll_check_reads_name_version_and_exports_from_the_pe_file()
    {
        var info = Assert.NotNull(CompanionPackage.ReadDll(FakeDll("ConcordCompanion", "0.1.0", SkseExports)), "the PE file");
        Assert.True(info.X64, "x64");
        Assert.Equal("ConcordCompanion", info.Name, "name from SKSEPlugin_Version");
        Assert.Equal("0.1.0", info.Version, "version from SKSEPlugin_Version");
        Assert.Equal(0, CompanionPackage.CheckDll(FakeDll("ConcordCompanion", "0.1.0", SkseExports), "0.1.0").Count, "a right DLL");
        Assert.True(CompanionPackage.CheckDll(FakeDll("ConcordCompanion", "0.2.3", SkseExports), "0.1.0").Any(p => p.Contains("version 0.2.3")), "another version");
        Assert.True(CompanionPackage.CheckDll(FakeDll("ConcordCompanion", "0.1.0", ["SKSEPlugin_Version"]), "0.1.0").Any(p => p.Contains("SKSEPlugin_Load")), "no load export");
        Assert.True(CompanionPackage.CheckDll(FakeDll("Other", "0.1.0", SkseExports), "0.1.0").Any(p => p.Contains("'Other'")), "another plugin");
        Assert.True(CompanionPackage.CheckDll(FakeDll("ConcordCompanion", "0.1.0", SkseExports, @"C:\Modding\Build\x.cpp"), "0.1.0").Any(p => p.Contains("build path")), "a leaked path");
        string src = new('c', 64), other = new('d', 64);
        var tagged = FakeDll("ConcordCompanion", "0.1.0", SkseExports, CompanionPackage.SourceTag + src);
        Assert.Equal(src, CompanionPackage.ReadDll(tagged)?.Source, "the source hash inside the DLL");
        Assert.Equal(0, CompanionPackage.CheckDll(tagged, "0.1.0", src).Count, "built from the repository's source");
        Assert.True(CompanionPackage.CheckDll(tagged, "0.1.0", other).Any(p => p.Contains("other source")), "built from other source");
        Assert.True(CompanionPackage.CheckDll(FakeDll("ConcordCompanion", "0.1.0", SkseExports), "0.1.0", other).Any(p => p.Contains("no source hash")), "built before the hash");
        Assert.Equal("the DLL is not a readable PE file", CompanionPackage.CheckDll(Encoding.ASCII.GetBytes("not a dll"), "0.1.0").Single(), "garbage");
    }

    [Test]
    public static void The_archive_has_the_mo2_layout_and_its_check_catches_bad_ones()
    {
        var repo = Repo();
        var dir = Path.Combine(Path.GetTempPath(), "concord-companion-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            string readme = Path.Combine(repo, "companion", "README.md"), license = Path.Combine(repo, "LICENSE"),
                notice = Path.Combine(repo, "NOTICE"), third = Path.Combine(repo, "THIRD-PARTY-NOTICES.md");
            var dll = Path.Combine(dir, "ConcordCompanion.dll");
            File.WriteAllBytes(dll, FakeDll("ConcordCompanion", "0.1.0", SkseExports));
            var zip = CompanionPackage.Pack(dll, readme, license, notice, third, "0.1.0", Path.Combine(dir, "release"));
            Assert.Equal("ConcordCompanion-0.1.0.zip", Path.GetFileName(zip), "archive name");
            Assert.Equal(0, CompanionPackage.Check(zip, "0.1.0").Count, "the packaged archive checks out");
            using (var a = ZipFile.OpenRead(zip))
                Assert.Equal(string.Join("|", CompanionPackage.Entries), string.Join("|", a.Entries.Select(e => e.FullName)), "entries");
            Assert.True(CompanionPackage.Check(zip, "0.2.0").Any(p => p.Contains("Concord is 0.2.0")), "another Concord");

            File.WriteAllBytes(dll, FakeDll("ConcordCompanion", "0.0.9", SkseExports));
            var refused = false;
            try { CompanionPackage.Pack(dll, readme, license, notice, third, "0.1.1", Path.Combine(dir, "refused")); }
            catch (InvalidDataException) { refused = true; }
            Assert.True(refused, "a DLL of another version is not packaged");
            Assert.False(File.Exists(Path.Combine(dir, "refused", CompanionPackage.FileName("0.1.1"))), "nothing left behind");

            var bad = Path.Combine(dir, "bad.zip");
            using (var a = ZipFile.Open(bad, ZipArchiveMode.Create))
            {
                a.CreateEntryFromFile(dll, @"SKSE\Plugins\ConcordCompanion.dll");
                a.CreateEntry("ConcordCompanion.esp");
                using var w = new StreamWriter(a.CreateEntry(CompanionPackage.ReadmeEntry).Open());
                w.Write("Needs SKSE.");
            }
            var problems = CompanionPackage.Check(bad, "0.0.9");
            Assert.True(problems.Any(p => p.Contains("uses '\\'")), "backslash entry");
            Assert.True(problems.Any(p => p.Contains("unexpected entry 'ConcordCompanion.esp'")), "extra entry");
            Assert.True(problems.Any(p => p.Contains("missing " + CompanionPackage.LicenseEntry)), "no license");
            Assert.True(problems.Any(p => p.Contains("missing " + CompanionPackage.NoticeEntry)) &&
                        problems.Any(p => p.Contains("missing " + CompanionPackage.ThirdPartyEntry)), "no NOTICE, no third-party notices");
            Assert.True(problems.Any(p => p.Contains("does not name MCM Bridge")), "requirements not stated");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_companion_carries_concords_version_from_one_place()
    {
        var repo = Repo();
        var version = Regex.Match(File.ReadAllText(Path.Combine(repo, "src", "Concord", "Concord.csproj")), @"<Version>([0-9.]+)</Version>").Groups[1].Value;
        Assert.True(version.Length > 0, "Concord.csproj has a version");
        var cmake = File.ReadAllText(Path.Combine(repo, "companion", "CMakeLists.txt"));
        Assert.Contains("src/Concord/Concord.csproj", cmake, "CMake reads Concord's version");
        Assert.Contains("project(ConcordCompanion VERSION ${CMAKE_MATCH_1}", cmake, "CMake's project version is Concord's");
        Assert.Contains("CONCORD_COMPANION_VERSION=\"${PROJECT_VERSION}\"", cmake, "the DLL gets it as a define");
        var jobs = File.ReadAllText(Path.Combine(repo, "companion", "src", "Jobs.h"));
        Assert.Contains("kVersion = CONCORD_COMPANION_VERSION;", jobs, "kVersion is the define");
        Assert.Contains($"\"version-string\": \"{version}\"", File.ReadAllText(Path.Combine(repo, "companion", "vcpkg.json")), "vcpkg.json");
        Assert.Equal(0, CompanionPackage.MissingRequirements(File.ReadAllText(Path.Combine(repo, "companion", "README.md"))).Count, "README names the requirements");
        Assert.True(CompanionPackage.VersionNote(version, version) == null, "same version: no note");
        Assert.Contains("ConcordCompanion-" + version + ".zip", CompanionPackage.VersionNote("0.0.1", version) ?? "", "another version: install this one");
    }
}
