using System.Text;
using Concord.Core.Deliver;
using Concord.Core.Live;
using Concord.Core.Mo2;

namespace Concord.Tests;

/// <summary>Review 3 batch 3: a Concord profile must still match the played one (Installer.SyncCheck - the installer's own
/// self-test covers "the played profile gained a mod" and --resync), and the companion DLL carries the hash of the source
/// it was built from (CompanionPackage.SourceHash, the same rules as companion\CMakeLists.txt).</summary>
public static class InstallSyncTests
{
    private static string Box()
    {
        var box = Directory.CreateTempSubdirectory("concord-sync-").FullName;
        File.WriteAllText(Path.Combine(box, "ModOrganizer.ini"), "[General]\ngamePath=C:/nowhere\nselected_profile=Play\n");
        foreach (var p in new[] { "Play", "Concord Play" }) Directory.CreateDirectory(Path.Combine(box, "profiles", p));
        Directory.CreateDirectory(Path.Combine(box, "mods"));
        return box;
    }

    private static void Lists(string box, string profile, string[] mods, string[] plugins)
    {
        File.WriteAllLines(Path.Combine(box, "profiles", profile, "modlist.txt"), ["# header", .. mods]);
        File.WriteAllLines(Path.Combine(box, "profiles", profile, "plugins.txt"), plugins);
    }

    [Test]
    public static void Sync_check_sees_order_and_disabled_mods_and_skips_ignored_and_own_ones()
    {
        var box = Box();
        try
        {
            var inst = new Instance(box);
            var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Concord - Play" };
            Lists(box, "Play", ["+A", "+B", "+Dev Mod", "-Concord - Play"], ["*A.esp", "*B.esp"]);
            Lists(box, "Concord Play", ["+Concord - Play", "+A", "+B", "-Dev Mod"], ["*A.esp", "*B.esp"]);
            var source = inst.Profile("Play", ["Dev Mod"]);
            Assert.Equal(0, Installer.SyncCheck(source, inst.Profile("Concord Play"), own).Count, "own and ignored mods are no difference");
            Assert.True(Installer.SyncCheck(inst.Profile("Play"), inst.Profile("Concord Play"), own).Any(d => d.Contains("Dev Mod")),
                "a mod the workspace does not ignore counts");

            Lists(box, "Concord Play", ["+Concord - Play", "+B", "+A"], ["*B.esp", "*A.esp"]);
            var diff = Installer.SyncCheck(source, inst.Profile("Concord Play"), own);
            Assert.True(diff.Any(d => d.StartsWith("mod order differs: 'A' comes before 'B'")), string.Join("; ", diff));
            Assert.True(diff.Any(d => d.StartsWith("plugin order differs")), "plugin order");

            Lists(box, "Concord Play", ["+Concord - Play", "+A", "-B"], ["*A.esp", "B.esp"]);
            diff = Installer.SyncCheck(source, inst.Profile("Concord Play"), own);
            Assert.True(diff.Any(d => d.Contains("enabled only in 'Play': B")) && diff.Any(d => d.Contains("active only in 'Play': B.esp")), string.Join("; ", diff));
        }
        finally { Directory.Delete(box, true); }
    }

    private static void Companion(string dir, string plugin = "// plugin\r\nint x;\r\n")
    {
        Directory.CreateDirectory(Path.Combine(dir, "src"));
        Directory.CreateDirectory(Path.Combine(dir, "include", "API"));
        File.WriteAllText(Path.Combine(dir, "CMakeLists.txt"), "project(X)\r\n");
        File.WriteAllText(Path.Combine(dir, "PCH.h"), "#pragma once\r\n");
        File.WriteAllText(Path.Combine(dir, "vcpkg.json"), "{}\r\n");
        File.WriteAllText(Path.Combine(dir, "src", "Plugin.cpp"), plugin);
        File.WriteAllText(Path.Combine(dir, "include", "API", "Host.h"), "// host\r\n");
        File.WriteAllText(Path.Combine(dir, "README.md"), "readme\r\n");
    }

    [Test]
    public static void The_source_hash_follows_the_companion_files_only()
    {
        var dir = Directory.CreateTempSubdirectory("concord-src-").FullName;
        try
        {
            Companion(dir);
            Assert.Equal("CMakeLists.txt|PCH.h|include/API/Host.h|src/Plugin.cpp|vcpkg.json", string.Join("|", CompanionPackage.SourceFiles(dir)), "files, sorted by / path");
            var h = CompanionPackage.SourceHash(dir);
            Assert.Equal(64, h.Length, "SHA-256 hex");
            File.WriteAllText(Path.Combine(dir, "README.md"), "other readme");
            Assert.Equal(h, CompanionPackage.SourceHash(dir), "the README is not source");
            File.WriteAllText(Path.Combine(dir, "src", "Plugin.cpp"), "// plugin\nint x;\n");
            Assert.Equal(h, CompanionPackage.SourceHash(dir), "CRLF and LF checkouts hash the same");
            File.WriteAllText(Path.Combine(dir, "src", "Plugin.cpp"), "// plugin\nint y;\n");
            Assert.True(CompanionPackage.SourceHash(dir) != h, "a source change changes the hash");
            Companion(dir);
            File.WriteAllText(Path.Combine(dir, "src", "New.cpp"), "");
            Assert.True(CompanionPackage.SourceHash(dir) != h, "a new source file changes the hash");

            // the manifest by hand: "path\nsha256(text)\n" per file, then its SHA-256 (what CMakeLists.txt builds)
            File.Delete(Path.Combine(dir, "src", "New.cpp"));
            static string Sha(string t) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(t)));
            var manifest = new StringBuilder();
            foreach (var (rel, text) in new[] { ("CMakeLists.txt", "project(X)\n"), ("PCH.h", "#pragma once\n"), ("include/API/Host.h", "// host\n"),
                                                 ("src/Plugin.cpp", "// plugin\nint x;\n"), ("vcpkg.json", "{}\n") })
                manifest.Append($"{rel}\n{Sha(text)}\n");
            Assert.Equal(Sha(manifest.ToString()), h, "the documented rule");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_cmake_build_and_the_dll_carry_the_same_rule()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Concord.sln"))) dir = dir.Parent;
        var repo = Assert.NotNull(dir, "repository").FullName;
        Assert.Equal(repo, CompanionPackage.Repo(), "the repository above the binary");
        var cmake = File.ReadAllText(Path.Combine(repo, "companion", "CMakeLists.txt"));
        foreach (var piece in new[] { "\"${CMAKE_CURRENT_SOURCE_DIR}/src/*\" \"${CMAKE_CURRENT_SOURCE_DIR}/include/*\"", "list(APPEND COMPANION_SOURCE_FILES CMakeLists.txt PCH.h vcpkg.json)",
                                      "list(SORT COMPANION_SOURCE_FILES)", "string(REPLACE \"\\r\\n\" \"\\n\" _text \"${_text}\")", "string(APPEND _manifest \"${_f}\\n${_h}\\n\")",
                                      "CONCORD_COMPANION_SOURCE=\"${COMPANION_SOURCE_HASH}\"" })
            Assert.Contains(piece, cmake, "CMakeLists.txt: " + piece);
        Assert.Contains($"kSourceTag = \"{CompanionPackage.SourceTag}\" CONCORD_COMPANION_SOURCE;", File.ReadAllText(Path.Combine(repo, "companion", "src", "Jobs.h")), "the tag in the DLL");
    }

    [Test]
    public static void The_checks_compare_the_dlls_source_hash_with_the_repositorys()
    {
        string a = new('a', 64), b = new('b', 64);
        static byte[] Dll(string text) => Encoding.ASCII.GetBytes("xx" + text + "\0yy");  // ReadSource only scans the bytes
        Assert.Equal(a, CompanionPackage.ReadSource(Dll(CompanionPackage.SourceTag + a)), "the hash after the tag");
        Assert.True(CompanionPackage.ReadSource(Dll("no tag")) == null, "no tag: no hash");
        Assert.True(CompanionPackage.ReadSource(Dll(CompanionPackage.SourceTag + "xyz")) == null, "not 64 hex digits");

        Assert.True(CompanionPackage.VersionNote("0.1.0", "0.1.0", a, a) == null, "same version and source: no note");
        Assert.True(CompanionPackage.VersionNote("0.1.0", "0.1.0", a, null) == null, "no repository: the version alone");
        Assert.Contains("other source (aaaaaaaaaaaa)", CompanionPackage.VersionNote("0.1.0", "0.1.0", a, b) ?? "", "another source");
        Assert.Contains("no source hash", CompanionPackage.VersionNote("0.1.0", "0.1.0", null, b) ?? "", "an older DLL");
        Assert.Contains("version 0.0.9", CompanionPackage.VersionNote("0.0.9", "0.1.0", a, a) ?? "", "the version first");
    }
}
