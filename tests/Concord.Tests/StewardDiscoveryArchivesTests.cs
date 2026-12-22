// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_discovery_archives.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: C# on Concord's test runner, calling the library (PoolProbe, FomodProbe) instead of the
// programs; the "unknown argument" refusal moved to `concord patches` (StewardPatchFindTests).
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Steward.PatchFind;

namespace Concord.Tests;

/// <summary>Known answers for the two discovery tools that open archives: the pool probe (downloads never installed) and
/// the FOMOD probe (installer options never selected). The scratch machine is two MO2 instances, a download folder of
/// 7-Zip archives and hand-written plugin headers. Needs 7-Zip: a missing 7-Zip is a FAILURE, never a skip.</summary>
public static class StewardDiscoveryArchivesTests
{
    const string FomodXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <config xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <moduleName>Fixture Hub</moduleName>
          <requiredInstallFiles><file source="core\Core.esp" destination="Core.esp"/></requiredInstallFiles>
          <installSteps order="Explicit">
            <installStep name="Patches">
              <optionalFileGroups order="Explicit">
                <group name="Patches" type="SelectAny">
                  <plugins order="Explicit">
                    <plugin name="B patch">
                      <description>for B</description>
                      <files><file source="opt\BPatch.esp" destination="BPatch.esp"/></files>
                      <typeDescriptor><dependencyType><defaultType name="Optional"/><patterns><pattern>
                        <dependencies operator="And"><fileDependency file="B.esp" state="Active"/></dependencies>
                        <type name="Recommended"/>
                      </pattern></patterns></dependencyType></typeDescriptor>
                    </plugin>
                  </plugins>
                </group>
              </optionalFileGroups>
            </installStep>
          </installSteps>
        </config>
        """;

    /// <summary>An installer whose required file is <paramref name="core"/> and whose options, in this order, each install
    /// their plugins (in this order) and are recommended when B.esp is active.</summary>
    static string HubXml(string core, (string Name, string[] Files)[] options)
    {
        var plugs = string.Concat(options.Select(op =>
            $"<plugin name=\"{op.Name}\"><description>for B</description><files>"
            + string.Concat(op.Files.Select(f => $"<file source=\"opt\\{f}\" destination=\"{f}\"/>"))
            + "</files><typeDescriptor><dependencyType><defaultType name=\"Optional\"/><patterns><pattern>"
            + "<dependencies operator=\"And\"><fileDependency file=\"B.esp\" state=\"Active\"/></dependencies>"
            + "<type name=\"Recommended\"/></pattern></patterns></dependencyType></typeDescriptor></plugin>"));
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?><config><moduleName>Order Hub</moduleName>"
             + $"<requiredInstallFiles><file source=\"core\\{core}\" destination=\"{core}\"/></requiredInstallFiles>"
             + "<installSteps order=\"Explicit\"><installStep name=\"Patches\"><optionalFileGroups order=\"Explicit\">"
             + $"<group name=\"Patches\" type=\"SelectAny\"><plugins order=\"Explicit\">{plugs}</plugins></group>"
             + "</optionalFileGroups></installStep></installSteps></config>";
    }

    sealed class Machine
    {
        public readonly string Root, Roots, Pool, Target, Other, Sz;
        public readonly Dictionary<string, byte[]> Planted;
        int n;

        public Machine()
        {
            Sz = StewardFixtures.SevenZipExe();
            Root = Directory.CreateTempSubdirectory("concord-discovery-").FullName;
            Roots = Path.Combine(Root, "roots");
            Pool = Path.Combine(Root, "pool");
            Directory.CreateDirectory(Pool);
            var p = Planted = new Dictionary<string, byte[]>
            {
                ["A.esp"] = StewardFixtures.Plugin([], "A"), ["B.esp"] = StewardFixtures.Plugin([], "B"),
                ["AB Patch.esp"] = StewardFixtures.Plugin(["A.esp", "B.esp"], "installed patch"),
                ["AB Patch2.esp"] = StewardFixtures.Plugin(["A.esp", "B.esp"], "other list patch"),
                ["Core.esp"] = StewardFixtures.Plugin(["B.esp"], "hub core"), ["BPatch.esp"] = StewardFixtures.Plugin(["B.esp"], "hub option"),
                ["PoolPatch.esp"] = StewardFixtures.Plugin(["A.esp", "B.esp"], "pool patch"),
            };
            const string meta = "[General]\ninstallationFile={0}\n";
            Target = StewardFixtures.Mo2Instance(Roots, "Target", "P", [
                ("A", StewardFixtures.Files(("A.esp", p["A.esp"])), null), ("B", StewardFixtures.Files(("B.esp", p["B.esp"])), null),
                ("Patch", StewardFixtures.Files(("AB Patch.esp", p["AB Patch.esp"])), null),
                ("FomodHub", StewardFixtures.Files(("Core.esp", p["Core.esp"])), string.Format(meta, "fomod.7z"))], StewardFixtures.Set("A.esp", "B.esp", "Core.esp"));
            Other = StewardFixtures.Mo2Instance(Roots, "Other", "Q", [
                ("A", StewardFixtures.Files(("A.esp", p["A.esp"])), null), ("B", StewardFixtures.Files(("B.esp", p["B.esp"])), null),
                ("Patch2", StewardFixtures.Files(("AB Patch2.esp", p["AB Patch2.esp"])), null)], StewardFixtures.Set("A.esp", "B.esp", "AB Patch2.esp"));
            StewardFixtures.Archive(Root, Pool, "pool-patch.7z", StewardFixtures.Files(("PoolPatch.esp", p["PoolPatch.esp"])));
            File.WriteAllText(Path.Combine(Pool, "pool-patch.7z.meta"), "[General]\nname=A and B patch\nmodName=A B Patch\n");
            StewardFixtures.Archive(Root, Pool, "fomod.7z", StewardFixtures.Files(("fomod/ModuleConfig.xml", Encoding.UTF8.GetBytes(FomodXml)),
                ("core/Core.esp", p["Core.esp"]), ("opt/BPatch.esp", p["BPatch.esp"])));
        }

        public (int Code, string Out, JsonNode? Doc) Pool_(string? pool = null, int jobs = 0, bool roots = true)
        {
            var json = Path.Combine(Root, $"poolprobe-{++n}.json");
            var (code, o, e) = StewardFixtures.Capture((ow, ew) => PoolProbe.Run(
                new PoolProbeOptions(Target, "P", pool ?? Pool, roots ? [Roots] : [], Sz, Jobs: jobs, Json: json), ow, ew));
            return (code, o + e, StewardFixtures.ReadJson(json));
        }

        public (int Code, string Out, JsonNode? Doc) Fomod(string? instance = null, string? pool = null, int jobs = 0)
        {
            var json = Path.Combine(Root, $"fomodprobe-{++n}.json");
            var (code, o, e) = StewardFixtures.Capture((ow, ew) => FomodProbe.Run(
                new FomodProbeOptions(instance ?? Target, "P", pool ?? Pool, Sz, Jobs: jobs, Json: json), ow, ew));
            return (code, o + e, StewardFixtures.ReadJson(json));
        }
    }

    static void With(Action<Machine> body)
    {
        var m = new Machine();
        try { body(m); }
        finally { StewardFixtures.Clean(m.Root); }
    }

    static void Shape(JsonNode doc, string probe)
    {
        Assert.Equal($"1|{probe}", $"{doc["schemaVersion"]}|{doc["probe"]}", "schema and probe");
        foreach (var h in StewardFixtures.Hits(doc))
            if (h["sha256"] is null) Assert.True(((string?)h["unhashedReason"])?.Length > 0, $"unhashed hit says why: {h.ToJsonString()}");
        Assert.Equal(StewardFixtures.Hits(doc).Count, (int)doc["counts"]!["hits"]!, "hit count");
    }

    static string Entry(JsonNode h) => ((string?)h["where"]!["entry"] ?? "").Replace('/', '\\');

    // ---- pool probe

    [Test]
    public static void ANeverInstalledArchiveIsOneHitWithTheHashOfItsPlugin() => With(m =>
    {
        var (code, o, doc) = m.Pool_();
        Assert.Equal(0, code, o);
        Assert.Contains("2 MO2 instances scanned", o, "both lists read");
        doc = Assert.NotNull(doc, "hit list");
        Shape(doc, "poolprobe");
        var hit = StewardFixtures.Named(doc, "PoolPatch.esp");
        Assert.Equal(1, hit.Count, "one hit");
        Assert.Equal($"pool-archive|{StewardFixtures.Sha(m.Planted["PoolPatch.esp"])}|pool-patch.7z",
            $"{hit[0]["kind"]}|{hit[0]["sha256"]}|{hit[0]["where"]!["archive"]}", "kind, hash, archive");
        Assert.Equal("1|0", $"{doc["counts"]!["judged"]}|{doc["counts"]!["unjudgeable"]}", "counts");
        Assert.Equal(0, StewardFixtures.Named(doc, "BPatch.esp").Count, "an archive some instance installed is not a pool hit");
    });

    [Test]
    public static void AnInstanceWhoseFoldersCannotBeResolvedIsNamedAndTheWalkGoesOn() => With(m =>
    {
        var broken = Path.Combine(m.Roots, "Broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "ModOrganizer.ini"), "[Settings]\nmod_directory=relative\\mods\n");
        var (code, o, doc) = m.Pool_();
        Assert.Equal(0, code, o);
        Assert.Equal(1, o.Split('\n').Count(l => l.Contains("not scanned") && l.Contains(broken)), "said once");
        Assert.Contains("2 MO2 instances scanned", o, "the walk went on");
        var missed = doc!["sourcesNotSearched"]!.AsArray().Where(s => (string?)s!["kind"] == "instance").Select(s => Path.GetFullPath((string)s!["path"]!)).ToList();
        Assert.Equal(Path.GetFullPath(broken), string.Join(";", missed), "named as not searched");
        Assert.False((bool)doc["complete"]!, "incomplete");
    });

    [Test]
    public static void PoolHitsAndUnjudgeableItemsKeepOneOrderAtAnyJobCount() => With(m =>
    {
        var pool = Path.Combine(m.Root, "pool-order");
        Directory.CreateDirectory(pool);
        StewardFixtures.Archive(m.Root, pool, "a-nearmiss.7z", StewardFixtures.Files(("NearMiss.esp", StewardFixtures.Plugin(["A.esp", "C.esp"], "one master short"))));
        StewardFixtures.Archive(m.Root, pool, "m-multi.7z", StewardFixtures.Files(("zeta.esp", StewardFixtures.Plugin(["A.esp", "B.esp"], "root entry")),
            ("sub/alpha.esp", StewardFixtures.Plugin(["A.esp", "B.esp"], "subfolder entry"))));
        StewardFixtures.Archive(m.Root, pool, "pool-patch.7z", StewardFixtures.Files(("PoolPatch.esp", m.Planted["PoolPatch.esp"])));
        StewardFixtures.Archive(m.Root, pool, "c-empty.7z", StewardFixtures.Files(("Empty.esp", Array.Empty<byte>())));
        StewardFixtures.Archive(m.Root, pool, "d-corrupt.7z", StewardFixtures.Files(("Corrupt.esp", Encoding.ASCII.GetBytes("not a plugin header"))));
        File.WriteAllText(Path.Combine(pool, "Broken.7z"), "not an archive");
        File.WriteAllText(Path.Combine(pool, "a-broken.7z"), "not an archive either");
        var wantHits = "a-nearmiss.7z NearMiss.esp|m-multi.7z sub\\alpha.esp|m-multi.7z zeta.esp|pool-patch.7z PoolPatch.esp";
        var wantUnjudgeable = "Broken.7z: 7-Zip could not list the archive|a-broken.7z: 7-Zip could not list the archive|" +
                              "1 plugin(s): not a readable plugin header|1 plugin(s): zero-byte file";
        string? first = null;
        foreach (var jobs in new[] { 1, 2, 8, 8 })
        {
            var (code, o, doc) = m.Pool_(pool, jobs);
            Assert.Equal(0, code, o);
            Assert.Equal(wantHits, string.Join("|", StewardFixtures.Hits(doc!).Select(h => $"{h["where"]!["archive"]} {Entry(h)}")), $"--jobs {jobs}: hits in order");
            Assert.Equal(wantUnjudgeable, string.Join("|", doc!["unjudgeableItems"]!.AsArray().Select(u => $"{u!["what"]}: {u!["why"]}")), $"--jobs {jobs}: unjudgeable in order");
            var same = doc["hits"]!.ToJsonString() + doc["unjudgeableItems"]!.ToJsonString();
            first ??= same;
            Assert.Equal(first, same, $"--jobs {jobs}: the same document");
        }
    });

    // ---- FOMOD probe

    [Test]
    public static void AnUnselectedOptionTheInstallerRecommendsIsOneHitWithItsConditions() => With(m =>
    {
        var (code, o, doc) = m.Fomod();
        Assert.Equal(0, code, o);
        doc = Assert.NotNull(doc, "hit list");
        Shape(doc, "fomodprobe");
        var hit = StewardFixtures.Named(doc, "BPatch.esp");
        Assert.Equal(1, hit.Count, "one hit");
        Assert.Equal($"fomod-option|{StewardFixtures.Sha(m.Planted["BPatch.esp"])}", $"{hit[0]["kind"]}|{hit[0]["sha256"]}", "kind and hash");
        Assert.Equal("opt\\bpatch.esp", Entry(hit[0]).ToLowerInvariant(), "entry");
        Assert.True(hit[0]["detail"]!["conditions"]!.AsArray().Any(c => (string?)c == "B.esp"), "condition B.esp");
        Assert.Equal("ABSENT", (string?)hit[0]["detail"]!["verdict"], "verdict");
        var cost = doc["detail"]!["hashExtraction"]!;
        Assert.True(cost["plugins"] is JsonValue pv && pv.TryGetValue<int>(out _), "plugins is a whole number");
        Assert.True(cost["seconds"] is JsonValue sv && sv.TryGetValue<double>(out _), "seconds is a number");
        Assert.Equal(1, (int)doc["counts"]!["judged"]!, "judged");
    });

    [Test]
    public static void InstallerOptionHitsKeepOneOrderAndOneFolderAtAnyJobCount() => With(m =>
    {
        // Carried from SkyWright's test_discovery_probes.py (its cases 1871 to 1873). No other order passes: directory
        // order ignores case (a-home, a-hub, a-hub2, B-home, B-hub) while ordinal order puts upper case first, the
        // installer lists "Z patch" before "A patch", and "A patch" lists Y2.esp before X1.esp.
        var root = Path.Combine(m.Root, "fomod-order");
        var pool = Path.Combine(root, "pool-order");
        Directory.CreateDirectory(pool);
        var plug = new[] { "CoreA.esp", "CoreB.esp", "ZPatch.esp", "Y2.esp", "X1.esp", "OnlyPatch.esp", "InPatch.esp" }
            .ToDictionary(x => x, x => StewardFixtures.Plugin(["B.esp"], x));
        plug["A.esp"] = m.Planted["A.esp"];
        plug["B.esp"] = m.Planted["B.esp"];

        void Hub(string name, string core, (string Name, string[] Files)[] options)
        {
            var entries = new Dictionary<string, byte[]> { ["fomod/ModuleConfig.xml"] = Encoding.UTF8.GetBytes(HubXml(core, options)), [$"core/{core}"] = plug[core] };
            foreach (var (_, files) in options)
                foreach (var f in files) entries[$"opt/{f}"] = plug[f];
            StewardFixtures.Archive(m.Root, pool, name, entries);
        }

        Hub("b-hub.7z", "CoreB.esp", [("Z patch", ["ZPatch.esp"]), ("A patch", ["Y2.esp", "X1.esp"])]);
        Hub("A-hub.7z", "CoreA.esp", [("Only", ["OnlyPatch.esp"]), ("Inactive", ["InPatch.esp"])]);
        const string meta = "[General]\ninstallationFile={0}\n";
        // A-hub.7z is installed into two folders; its hits are the same hits, reported once, for the ordinal-first one
        var inst = StewardFixtures.Mo2Instance(Path.Combine(root, "roots"), "FomodOrder", "P", [
            ("A", StewardFixtures.Files(("A.esp", plug["A.esp"])), null), ("B", StewardFixtures.Files(("B.esp", plug["B.esp"])), null),
            ("a-hub", StewardFixtures.Files(("CoreB.esp", plug["CoreB.esp"])), string.Format(meta, "b-hub.7z")),
            ("a-hub2", StewardFixtures.Files(("CoreA.esp", plug["CoreA.esp"])), string.Format(meta, "A-hub.7z")),
            ("B-hub", StewardFixtures.Files(("CoreA.esp", plug["CoreA.esp"])), string.Format(meta, "A-hub.7z"))],
            StewardFixtures.Set("A.esp", "B.esp", "CoreA.esp", "CoreB.esp"));
        // two folders outside the mod list hold the inactive option's plugin
        foreach (var home in new[] { "a-home", "B-home" })
        {
            Directory.CreateDirectory(Path.Combine(inst, "mods", home));
            File.WriteAllBytes(Path.Combine(inst, "mods", home, "InPatch.esp"), plug["InPatch.esp"]);
        }
        var order = new[] { "A.esp", "B.esp", "CoreA.esp", "CoreB.esp", "InPatch.esp" };
        var active = StewardFixtures.Set("A.esp", "B.esp", "CoreA.esp", "CoreB.esp");
        var prof = Path.Combine(inst, "profiles", "P");
        File.WriteAllText(Path.Combine(prof, "plugins.txt"), string.Concat(order.Select(x => (active.Contains(x) ? "*" : "") + x + "\n")));
        File.WriteAllText(Path.Combine(prof, "loadorder.txt"), string.Concat(order.Select(x => x + "\n")));

        var want = new[]
        {
            ("A-hub.7z", "Inactive", "opt\\InPatch.esp", "B-hub", "INACTIVE"), ("A-hub.7z", "Only", "opt\\OnlyPatch.esp", "B-hub", "ABSENT"),
            ("b-hub.7z", "A patch", "opt\\X1.esp", "a-hub", "ABSENT"), ("b-hub.7z", "A patch", "opt\\Y2.esp", "a-hub", "ABSENT"),
            ("b-hub.7z", "Z patch", "opt\\ZPatch.esp", "a-hub", "ABSENT"),
        };
        string? first = null;
        foreach (var jobs in new[] { 1, 2, 8, 8 })
        {
            var (code, o, doc) = m.Fomod(inst, pool, jobs);
            Assert.Equal(0, code, o);
            var hits = StewardFixtures.Hits(doc!);
            var got = hits.Select(h => ((string)h["where"]!["archive"]!, (string)h["detail"]!["option"]!, Entry(h), (string)h["detail"]!["mod"]!, (string)h["detail"]!["verdict"]!)).ToList();
            Assert.Equal(string.Join("|", want.Select(w => $"{w.Item1} {w.Item2} {w.Item3}")), string.Join("|", got.Select(g => $"{g.Item1} {g.Item2} {g.Item3}")),
                $"--jobs {jobs}: hits in (archive, option, entry) order");
            Assert.Equal(string.Join("|", want.Select(w => w.Item4)), string.Join("|", got.Select(g => g.Item4)), $"--jobs {jobs}: the ordinal-first folder of an archive installed twice");
            Assert.Equal(string.Join("|", want.Select(w => w.Item5)), string.Join("|", got.Select(g => g.Item5)), $"--jobs {jobs}: verdicts");
            Assert.Equal("B-home, a-home", string.Join("|", hits.Where(h => (string?)h["detail"]!["verdict"] == "INACTIVE").Select(h => (string)h["detail"]!["onDiskIn"]!)),
                $"--jobs {jobs}: an inactive hit lists its folders in ordinal order");
            var same = doc!["hits"]!.ToJsonString();
            first ??= same;
            Assert.Equal(first, same, "the same hits at every job count");
        }
    });

    [Test]
    public static void MissingFoldersAMissing7ZipAndAMissingProfileAreRefused() => With(m =>
    {
        var none = Path.Combine(m.Root, "none.json");
        foreach (var probe in new[] { "fomod", "pool" })
        {
            Func<string, string, string, string?, (int, string, string)> run = (instance, profile, pool, sz) => probe == "pool"
                ? StewardFixtures.Capture((o, e) => PoolProbe.Run(new PoolProbeOptions(instance, profile, pool, [], sz, Json: none), o, e))
                : StewardFixtures.Capture((o, e) => FomodProbe.Run(new FomodProbeOptions(instance, profile, pool, sz, Json: none), o, e));
            var (code, _, err) = run(m.Target, "", m.Pool, m.Sz);
            Assert.Equal(2, code, probe);
            Assert.Contains("--profile", err, probe);
            (code, _, err) = run(m.Target, "P", m.Pool, Path.Combine(m.Root, "no-7z.exe"));
            Assert.Equal(2, code, probe);
            Assert.Contains("7-Zip was not found", err, probe);
            (code, _, err) = run(m.Target, "NoSuchProfile", m.Pool, m.Sz);
            Assert.Equal(2, code, probe);
            Assert.Contains("profile folder", err, probe);
            Assert.False(File.Exists(none), "no hit list written");
        }
    });
}
