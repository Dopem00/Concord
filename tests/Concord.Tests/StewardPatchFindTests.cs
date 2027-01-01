// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_patchfind.py and tests/python/fixtures.py at commit c27cf8c4, with the author's permission.
// Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: C# on Concord's test runner, calling the library (PatchFindRun) instead of a program; the
// --verify refusal is now "unknown option" of `concord patches`; new cases for Concord: an instance under two roots,
// the workspace's ignored mods, the command writing state\patches\patchfind.json.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Steward.PatchFind;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Synthetic fixtures for the patch discovery tests: plugin headers, MO2 instances, 7-Zip archives. Nothing here
/// is a real mod; every name is made up for the test that uses it.</summary>
public static class StewardFixtures
{
    /// <summary>A minimal TES4 header (HEDR, CNAM, MAST/DATA per master): enough to read the masters from.</summary>
    public static byte[] Plugin(string[] masters, string tag = "")
    {
        var body = new MemoryStream();
        void Sub(string type, byte[] data)
        {
            body.Write(Encoding.ASCII.GetBytes(type));
            body.Write(BitConverter.GetBytes((ushort)data.Length));
            body.Write(data);
        }
        var hedr = new MemoryStream();
        hedr.Write(BitConverter.GetBytes(1.71f));
        hedr.Write(BitConverter.GetBytes(0));
        hedr.Write(BitConverter.GetBytes(0x800u));
        Sub("HEDR", hedr.ToArray());
        Sub("CNAM", Encoding.ASCII.GetBytes((tag.Length > 0 ? tag : "fixture") + "\0"));
        foreach (var m in masters)
        {
            Sub("MAST", Encoding.ASCII.GetBytes(m + "\0"));
            Sub("DATA", new byte[8]);
        }
        var b = body.ToArray();
        var head = new MemoryStream();
        head.Write(Encoding.ASCII.GetBytes("TES4"));
        head.Write(BitConverter.GetBytes((uint)b.Length));
        head.Write(BitConverter.GetBytes(0u));
        head.Write(BitConverter.GetBytes(0u));
        foreach (ushort u in new ushort[] { 0, 0, 44, 0 }) head.Write(BitConverter.GetBytes(u));
        head.Write(b);
        return head.ToArray();
    }

    public static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>An MO2 instance folder: mods is [(folder, {filename: bytes}, meta.ini text or null)] in modlist priority.</summary>
    public static string Mo2Instance(string root, string name, string profile,
        IEnumerable<(string Folder, Dictionary<string, byte[]> Files, string? Meta)> mods, ISet<string> active, bool selected = true)
    {
        var inst = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(inst, "profiles", profile));
        if (selected) File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), $"[General]\nselected_profile=@ByteArray({profile})\n");
        var order = new List<string>();
        var modList = mods.ToList();
        foreach (var (folder, files, meta) in modList)
        {
            var d = Path.Combine(inst, "mods", folder);
            Directory.CreateDirectory(d);
            foreach (var (fname, data) in files)
            {
                File.WriteAllBytes(Path.Combine(d, fname), data);
                if (!order.Contains(fname) && PatchIndex.IsPlugin(fname)) order.Add(fname);
            }
            if (meta is not null) File.WriteAllText(Path.Combine(d, "meta.ini"), meta);
        }
        var p = Path.Combine(inst, "profiles", profile);
        File.WriteAllText(Path.Combine(p, "plugins.txt"), string.Concat(order.Select(n => (active.Contains(n) ? "*" : "") + n + "\n")));
        File.WriteAllText(Path.Combine(p, "loadorder.txt"), string.Concat(order.Select(n => n + "\n")));
        File.WriteAllText(Path.Combine(p, "modlist.txt"), string.Concat(modList.Select(m => "+" + m.Folder + "\n")));
        return inst;
    }

    public static HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    public static Dictionary<string, byte[]> Files(params (string Name, byte[] Data)[] files) => files.ToDictionary(f => f.Name, f => f.Data);

    /// <summary>7-Zip on PATH or at its default install path. A missing 7-Zip is a FAILURE, never a skip: a suite that skips
    /// its archive cases reports a pass over nothing.</summary>
    public static string SevenZipExe() =>
        SevenZip.Find() ?? throw new AssertException("7-Zip was not found on PATH or at its default path; install it to run the archive cases");

    /// <summary>An archive in pool holding entries (path inside the archive -> bytes), written by 7-Zip itself.</summary>
    public static void Archive(string scratch, string pool, string name, Dictionary<string, byte[]> entries)
    {
        var stage = Path.Combine(scratch, "stage", Path.GetFileName(pool), name);
        foreach (var (rel, data) in entries)
        {
            var file = Path.Combine(stage, rel.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
        }
        var psi = new ProcessStartInfo(SevenZipExe()) { WorkingDirectory = stage, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "a", "-bso0", "-bsp0", Path.Combine(pool, name) }) psi.ArgumentList.Add(a);
        foreach (var top in entries.Keys.Select(k => k.Split('/')[0]).Distinct().Order(StringComparer.Ordinal)) psi.ArgumentList.Add(top);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode, $"7-Zip could not write {name}: {err}");
    }

    /// <summary>A run's printed text (stdout + stderr) and exit code.</summary>
    public static (int Code, string Out, string Err) Capture(Func<TextWriter, TextWriter, int> run)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = run(o, e);
        return (code, o.ToString(), e.ToString());
    }

    public static JsonNode? ReadJson(string path) => File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;

    public static List<JsonNode> Hits(JsonNode doc) => doc["hits"]!.AsArray().Select(h => h!).ToList();

    public static List<JsonNode> Named(JsonNode doc, string name) =>
        Hits(doc).Where(h => string.Equals((string?)h["file"], name, StringComparison.OrdinalIgnoreCase)).ToList();

    public static void Clean(string root)
    {
        try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Known answers for patchfind's hit list (SkySteward test_patchfind.py): candidates by master pair, where they
/// were found, what was not searched. The scratch machine is two MO2 instances with hand-written plugin headers, so no
/// real instance, download folder or archive is read.</summary>
public static class StewardPatchFindTests
{
    sealed class Machine
    {
        public readonly string Root, Roots, Pool, Target, Other;
        public readonly Dictionary<string, byte[]> Planted;

        public Machine()
        {
            Root = Directory.CreateTempSubdirectory("concord-patchfind-").FullName;
            Roots = Path.Combine(Root, "roots");
            Pool = Path.Combine(Root, "pool");
            Directory.CreateDirectory(Pool);
            var p = Planted = new Dictionary<string, byte[]>
            {
                ["A.esp"] = StewardFixtures.Plugin([], "A"), ["B.esp"] = StewardFixtures.Plugin([], "B"),
                ["AB Patch.esp"] = StewardFixtures.Plugin(["A.esp", "B.esp"], "installed patch"),
                ["AB Patch2.esp"] = StewardFixtures.Plugin(["A.esp", "B.esp"], "other list patch"),
            };
            Target = StewardFixtures.Mo2Instance(Roots, "Target", "P",
                [("A", StewardFixtures.Files(("A.esp", p["A.esp"])), null), ("B", StewardFixtures.Files(("B.esp", p["B.esp"])), null),
                 ("Patch", StewardFixtures.Files(("AB Patch.esp", p["AB Patch.esp"])), null)], StewardFixtures.Set("A.esp", "B.esp"));
            Other = StewardFixtures.Mo2Instance(Roots, "Other", "Q",
                [("A", StewardFixtures.Files(("A.esp", p["A.esp"])), null), ("B", StewardFixtures.Files(("B.esp", p["B.esp"])), null),
                 ("Patch2", StewardFixtures.Files(("AB Patch2.esp", p["AB Patch2.esp"])), null)], StewardFixtures.Set("A.esp", "B.esp", "AB Patch2.esp"));
            File.WriteAllText(Path.Combine(Pool, "pool-patch.7z"), "never opened");
            File.WriteAllText(Path.Combine(Pool, "pool-patch.7z.meta"), "[General]\nname=A and B patch\nmodName=A B Patch\n");
        }

        public (int Code, string Out, string Err, JsonNode? Doc) Find(IReadOnlyList<string> roots, string? downloads, string a, string b,
            string? profile = null, IEnumerable<string>? ignored = null)
        {
            var json = Path.Combine(Root, $"hits-{Guid.NewGuid():N}.json");
            var (code, o, e) = StewardFixtures.Capture((ow, ew) => PatchFindRun.Run(
                new PatchFindOptions(Target, profile, roots, downloads, [(a, b)], Json: json, Ignored: ignored), ow, ew));
            return (code, o, e, StewardFixtures.ReadJson(json));
        }
    }

    static void With(Action<Machine> body)
    {
        var m = new Machine();
        try { body(m); }
        finally { StewardFixtures.Clean(m.Root); }
    }

    [Test]
    public static void PairListsEachCandidateWhereItWasFoundWithTheHashOfItsBytes() => With(m =>
    {
        var (code, o, e, doc) = m.Find([m.Roots], m.Pool, "A.esp", "B.esp");
        Assert.Equal(0, code, o + e);
        Assert.Contains("MO2 instances found: 2", o, "both lists found");
        doc = Assert.NotNull(doc, "hit list");
        Assert.Equal("1|patchfind|pair", $"{doc["schemaVersion"]}|{doc["probe"]}|{doc["mode"]}", "schema, probe, mode");
        var instances = doc["sourcesSearched"]!.AsArray().Where(s => (string?)s!["kind"] == "instance").Select(s => (string)s!["path"]!).ToList();
        Assert.Equal(2, instances.Count, "instances searched");
        Assert.True(instances.All(x => Path.GetFullPath(x).StartsWith(Path.GetFullPath(m.Roots), StringComparison.OrdinalIgnoreCase)), "both under the roots");
        var installed = StewardFixtures.Named(doc, "AB Patch.esp");
        Assert.Equal(1, installed.Count, "installed hit");
        Assert.Equal($"installed|{StewardFixtures.Sha(m.Planted["AB Patch.esp"])}", $"{installed[0]["kind"]}|{installed[0]["sha256"]}", "kind and hash");
        Assert.Equal("a.esp|b.esp", string.Join("|", installed[0]["masters"]!.AsArray().Select(x => ((string)x!).ToLowerInvariant()).Order()), "masters");
        var other = StewardFixtures.Named(doc, "AB Patch2.esp");
        Assert.Equal(1, other.Count, "other-list hit");
        Assert.Equal($"other-list|{StewardFixtures.Sha(m.Planted["AB Patch2.esp"])}", $"{other[0]["kind"]}|{other[0]["sha256"]}", "kind and hash");
        var downloads = StewardFixtures.Hits(doc).Where(h => (string?)h["kind"] == "download-name").ToList();
        Assert.Equal(1, downloads.Count, "download-name hit");
        Assert.Null(downloads[0]["sha256"], "a name has no hash");
        Assert.Contains("name", (string)downloads[0]["unhashedReason"]!, "why unhashed");
        var onDisk = Directory.GetDirectories(m.Roots).SelectMany(i => Directory.GetDirectories(Path.Combine(i, "mods")))
            .SelectMany(Directory.GetFiles).Count(PatchIndex.IsPlugin);
        Assert.Equal($"{onDisk}|0|{StewardFixtures.Hits(doc).Count}", $"{doc["counts"]!["judged"]}|{doc["counts"]!["unjudgeable"]}|{doc["counts"]!["hits"]}", "counts");
        Assert.True((bool)doc["complete"]!, "complete");
        Assert.Contains("AB Patch.esp", o, "printed");
        Assert.Contains("[Installed", o, "printed state");
    });

    [Test]
    public static void EveryAnswerSaysACandidateIsNotAVerifiedRemedy() => With(m =>
    {
        var (_, o, _, doc) = m.Find([m.Roots], m.Pool, "A.esp", "B.esp");
        Assert.Contains("candidate, not a verified remedy", o, "printed");
        Assert.Contains("candidate, not a verified remedy", (string)doc!["detail"]!["candidateNote"]!, "hit list");
    });

    [Test]
    public static void AnUnnamedDownloadFolderIsASourceThatWasNotSearched() => With(m =>
    {
        var (code, _, e, doc) = m.Find([m.Roots], null, "A.esp", "B.esp");
        Assert.Equal(0, code, e);
        var missing = doc!["sourcesNotSearched"]!.AsArray().Where(s => (string?)s!["kind"] == "download-pool").ToList();
        Assert.Equal(1, missing.Count, "download pool not searched");
        Assert.Contains("--downloads", (string)missing[0]!["why"]!, "why");
        Assert.False((bool)doc["complete"]!, "incomplete");
        Assert.Equal(0, StewardFixtures.Hits(doc).Count(h => (string?)h["kind"] == "download-name"), "no download hits");
    });

    [Test]
    public static void AMissingSearchRootAndAMissingDownloadFolderAreNamedNotSkipped() => With(m =>
    {
        var gone = Path.Combine(m.Root, "no-such-root");
        var (code, _, e, doc) = m.Find([m.Roots, gone], Path.Combine(m.Root, "no-pool"), "A.esp", "B.esp");
        Assert.Equal(0, code, e);
        var kinds = doc!["sourcesNotSearched"]!.AsArray().ToDictionary(s => (string)s!["kind"]!, s => s!);
        Assert.Equal(gone, (string)kinds["root"]["path"]!, "missing root named");
        Assert.Contains("does not exist", (string)kinds["download-pool"]["why"]!, "missing pool named");
        Assert.False((bool)doc["complete"]!, "incomplete");
    });

    [Test]
    public static void AnUnreadablePluginIsCountedAndNeverBecomesAHit() => With(m =>
    {
        File.WriteAllText(Path.Combine(m.Other, "mods", "Patch2", "Broken AB Patch.esp"), "not a plugin header");
        // and a header cut short: it would read as fewer masters than it declares
        File.WriteAllBytes(Path.Combine(m.Other, "mods", "Patch2", "Cut AB Patch.esp"), m.Planted["AB Patch2.esp"][..40]);
        var (code, _, e, doc) = m.Find([m.Roots], m.Pool, "A.esp", "B.esp");
        Assert.Equal(0, code, e);
        Assert.Equal(2, (int)doc!["counts"]!["unjudgeable"]!, "unjudgeable");
        Assert.Equal(0, StewardFixtures.Named(doc, "Broken AB Patch.esp").Count + StewardFixtures.Named(doc, "Cut AB Patch.esp").Count, "never a hit");
    });

    [Test]
    public static void NoCandidateIsSaidAboutMastersAndThisMachineOnly() => With(m =>
    {
        var (code, o, e, doc) = m.Find([m.Roots], m.Pool, "A.esp", "Nobody.esp");
        Assert.Equal(0, code, e);
        Assert.Equal(0, StewardFixtures.Hits(doc!).Count, "no hits");
        Assert.Contains("NO PATCH anywhere on this machine masters both", o, "said");
    });

    [Test]
    public static void OnlyTheTargetIsSearchedWhenNoRootIsNamed() => With(m =>
    {
        var (code, o, e, doc) = m.Find([], m.Pool, "A.esp", "B.esp");
        Assert.Equal(0, code, e);
        Assert.Contains("MO2 instances found: 1", o, "only the target");
        Assert.Equal(0, StewardFixtures.Named(doc!, "AB Patch2.esp").Count, "no other list");
        Assert.Equal(1, StewardFixtures.Named(doc!, "AB Patch.esp").Count, "the target's own");
    });

    [Test]
    public static void TheNamedProfileDecidesWhatIsActiveInTheTarget() => With(m =>
    {
        var second = Path.Combine(m.Target, "profiles", "Second");
        Directory.CreateDirectory(second);
        foreach (var name in new[] { "modlist.txt", "loadorder.txt" })
            File.Copy(Path.Combine(m.Target, "profiles", "P", name), Path.Combine(second, name));
        File.WriteAllText(Path.Combine(second, "plugins.txt"), "*A.esp\n*B.esp\n*AB Patch.esp\n");
        var (code, _, e, doc) = m.Find([], null, "A.esp", "B.esp", profile: "Second");
        Assert.Equal(0, code, e);
        Assert.Equal("active", (string?)StewardFixtures.Named(doc!, "AB Patch.esp")[0]["kind"], "active in the named profile");
    });

    [Test]
    public static void AMissingOrWrongInstanceAndUnknownOptionsAreRefusedInOneSentence() => With(m =>
    {
        var none = Path.Combine(m.Root, "none.json");
        var (code, _, e) = StewardFixtures.Capture((o, er) => PatchFindRun.Run(new PatchFindOptions("", null, [], null, [("A.esp", "B.esp")], Json: none), o, er));
        Assert.Equal(2, code, "no instance");
        Assert.Contains("--instance", e, "said");
        (code, _, e) = StewardFixtures.Capture((o, er) => PatchFindRun.Run(new PatchFindOptions(m.Root, null, [], null, [("A.esp", "B.esp")], Json: none), o, er));
        Assert.Equal(2, code, "not an instance");
        Assert.Contains("ModOrganizer.ini", e, "said");
        Assert.False(File.Exists(none), "no hit list written");
        // the command line: --verify is not patchfind's (a specialist's record check), and no option is dropped
        var ws = Workspace.Init(new Instance(m.Target), "P", Path.Combine(m.Root, "ws"));
        foreach (var bad in new[] { "--verify", "--frobnicate" })
        {
            var err = Console.Error;
            var sw = new StringWriter();
            Console.SetError(sw);
            try { code = Concord.Cli.Program.RunPatches(ws, ["patches", "local", bad, "x.json"]); }
            finally { Console.SetError(err); }
            Assert.Equal(1, code, bad);
            Assert.Contains($"unknown option {bad}", sw.ToString(), bad);
        }
        // review M1: a file that is there is never replaced by the hit list
        var list = Path.Combine(m.Root, "modlist.txt");
        File.WriteAllText(list, "+Mod");
        foreach (var sub in new[] { "local", "pool", "fomod" })
        {
            var (c, _, said) = StewardFixtures.Capture((_, er) =>
            {
                var was = Console.Error;
                Console.SetError(er);
                try { return Concord.Cli.Program.RunPatches(ws, ["patches", sub, "--out", list, "--roots", m.Roots, "--downloads", m.Pool]); }
                finally { Console.SetError(was); }
            });
            Assert.Equal(1, c, sub);
            Assert.Contains("exists already", said, sub);
            Assert.Equal("+Mod", File.ReadAllText(list), sub + " left it alone");
        }
    });

    // ---- Concord's own cases

    [Test]
    public static void AnInstanceUnderTwoRootsIsReadOnce() => With(m =>
    {
        var (code, o, e, doc) = m.Find([m.Roots, m.Other, m.Target], m.Pool, "A.esp", "B.esp");
        Assert.Equal(0, code, e);
        Assert.Contains("MO2 instances found: 2", o, "each instance once");
        Assert.Equal(1, StewardFixtures.Named(doc!, "AB Patch2.esp").Count, "one hit per copy");
    });

    [Test]
    public static void TheWorkspacesIgnoredModsStayOutOfTheTargetsActiveSet() => With(m =>
    {
        File.WriteAllText(Path.Combine(m.Target, "profiles", "P", "plugins.txt"), "*A.esp\n*B.esp\n*AB Patch.esp\n");
        var (_, _, _, doc) = m.Find([], null, "A.esp", "B.esp");
        Assert.Equal("active", (string?)StewardFixtures.Named(doc!, "AB Patch.esp")[0]["kind"], "active");
        (_, _, _, doc) = m.Find([], null, "A.esp", "B.esp", ignored: ["Patch"]);
        Assert.Equal("installed", (string?)StewardFixtures.Named(doc!, "AB Patch.esp")[0]["kind"], "an ignored mod's plugin is not active");
    });

    [Test]
    public static void TheCommandWritesItsHitListIntoTheWorkspace() => With(m =>
    {
        var ws = Workspace.Init(new Instance(m.Target), "P", Path.Combine(m.Root, "ws"));
        var o = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        int code;
        try { code = Concord.Cli.Program.RunPatches(ws, ["patches", "local", "--pair", "A.esp", "B.esp", "--roots", m.Roots, "--downloads", m.Pool]); }
        finally { Console.SetOut(o); }
        Assert.Equal(0, code, sw.ToString());
        var doc = Assert.NotNull(StewardFixtures.ReadJson(Path.Combine(ws.StateDir, "patches", "patchfind.json")), "state\\patches\\patchfind.json");
        Assert.Equal(1, StewardFixtures.Named(doc, "AB Patch2.esp").Count, "the other list's patch");
        Assert.Contains("SkySteward by Piranha91", sw.ToString(), "credit line");
        Assert.Contains("candidate, not a fix", sw.ToString(), "wording kept");
    });

    [Test]
    public static void SurveyWithoutOtherListsSaysNoOtherListWasSearchedAndMarksIncomplete() => With(m =>
    {
        var json1 = Path.Combine(m.Root, "survey-no-roots.json");
        var (code1, o1, e1) = StewardFixtures.Capture((ow, ew) => PatchFindRun.Run(
            new PatchFindOptions(m.Target, null, [], m.Pool, [], Json: json1), ow, ew));
        Assert.Equal(0, code1, o1 + e1);
        Assert.Contains("no other MO2 list was searched", o1, "explicitly states no other list was searched");
        Assert.Contains("--roots", o1, "tells the user how to search other lists");
        Assert.False(o1.Contains("<- the answer", StringComparison.Ordinal), "does not report a misleading 0 answer");
        var doc1 = Assert.NotNull(StewardFixtures.ReadJson(json1), "hit list written");
        var unsearched1 = doc1["sourcesNotSearched"]!.AsArray().Where(s => (string?)s!["kind"] == "other-lists").ToList();
        Assert.Equal(1, unsearched1.Count, "other-lists recorded in sourcesNotSearched");
        Assert.Contains("--roots", (string)unsearched1[0]!["why"]!, "why mentions --roots");
        Assert.False((bool)doc1["complete"]!, "survey with no other lists is incomplete");

        var emptyRoot = Directory.CreateDirectory(Path.Combine(m.Root, "empty-root")).FullName;
        var json2 = Path.Combine(m.Root, "survey-empty-root.json");
        var (code2, o2, e2) = StewardFixtures.Capture((ow, ew) => PatchFindRun.Run(
            new PatchFindOptions(m.Target, null, [emptyRoot], m.Pool, [], Json: json2), ow, ew));
        Assert.Equal(0, code2, o2 + e2);
        Assert.Contains("no other MO2 list", o2, "explicitly states no other list was found under --roots");
        Assert.False(o2.Contains("<- the answer", StringComparison.Ordinal), "does not report a misleading 0 answer");
        var doc2 = Assert.NotNull(StewardFixtures.ReadJson(json2), "hit list written");
        var unsearched2 = doc2["sourcesNotSearched"]!.AsArray().Where(s => (string?)s!["kind"] == "other-lists").ToList();
        Assert.Equal(1, unsearched2.Count, "other-lists recorded when root holds no other list");
        Assert.False((bool)doc2["complete"]!, "survey with empty root is incomplete");
    });
}
