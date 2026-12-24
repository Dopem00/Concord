// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_patchage.py (and the plugin / mo2_instance helpers of tests/python/fixtures.py) at commit c27cf8c4,
// with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python unittest to Concord's [Test]; the catalogue is filled through concord catalog import;
// the profile facts are written here as pagetext / concord author facts write them (that writer is another lane); the
// installation ledger is a fake IInstallHistory with SkySteward's test's two events; SkySteward's three download tests become tests of the
// named download request (Concord downloads nothing); new tests for Concord's own reader (local) and the houseCARL step.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Steward.PatchAge;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

/// <summary>Patch age and review on a synthetic profile, whole Nexus pages, offline staging and houseCARL's JSONL delta
/// shape. Nothing here is a real mod, page or file.</summary>
public static class StewardPatchAgeTests
{
    const string PATCH = "Harbour Patch.esp";
    const string MASTER = "Expansion.esp";

    sealed record Up(int FileId, string Name, string? Date, string Category = "MAIN");

    static Up Upload(int fid, string name, string? date, string category = "MAIN") => new(fid, name, date, category);

    static string Meta(int mod, params int[] ids) =>
        $"[General]\nmodid={mod}\nversion=99\n[installedFiles]\n" + string.Concat(ids.Select((fid, n) => $"{n + 1}\\fileid={fid}\n"));

    /// <summary>A minimal TES4 header (HEDR, CNAM, MAST/DATA per master) and, optionally, records after it.</summary>
    internal static byte[] Plugin(IEnumerable<string> masters, string tag = "", byte[]? records = null)
    {
        static byte[] Sub(string t, byte[] data) => [.. Encoding.ASCII.GetBytes(t), .. BitConverter.GetBytes((ushort)data.Length), .. data];
        var body = new List<byte>();
        body.AddRange(Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(0x800u)]));
        body.AddRange(Sub("CNAM", Encoding.ASCII.GetBytes((tag.Length > 0 ? tag : "fixture") + "\0")));
        foreach (var m in masters)
        {
            body.AddRange(Sub("MAST", Encoding.ASCII.GetBytes(m + "\0")));
            body.AddRange(Sub("DATA", new byte[8]));
        }
        var head = new List<byte>(Encoding.ASCII.GetBytes("TES4"));
        head.AddRange(BitConverter.GetBytes((uint)body.Count));
        head.AddRange(new byte[8]);
        head.AddRange(BitConverter.GetBytes((ushort)44));
        head.AddRange(new byte[6]);
        return [.. head, .. body, .. records ?? []];
    }

    /// <summary>One GLOB record (EDID, FNAM, FLTV) inside a GRUP: enough for Concord's record reader.</summary>
    internal static byte[] Glob(uint formId, string edid, float value)
    {
        static byte[] Sub(string t, byte[] data) => [.. Encoding.ASCII.GetBytes(t), .. BitConverter.GetBytes((ushort)data.Length), .. data];
        byte[] body = [.. Sub("EDID", Encoding.ASCII.GetBytes(edid + "\0")), .. Sub("FNAM", [(byte)'f']), .. Sub("FLTV", BitConverter.GetBytes(value))];
        byte[] rec = [.. Encoding.ASCII.GetBytes("GLOB"), .. BitConverter.GetBytes((uint)body.Length), .. new byte[4], .. BitConverter.GetBytes(formId),
            .. new byte[4], .. BitConverter.GetBytes((ushort)44), .. new byte[2], .. body];
        byte[] grup = [.. Encoding.ASCII.GetBytes("GRUP"), .. BitConverter.GetBytes((uint)(24 + rec.Length)), .. Encoding.ASCII.GetBytes("GLOB"),
            .. new byte[12]];
        return [.. grup, .. rec];
    }

    static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>An MO2 instance folder: mods is [(folder, {filename: bytes}, meta.ini text or null)] in modlist priority.</summary>
    static string Mo2Instance(string root, string name, string profile, (string Folder, Dictionary<string, byte[]> Files, string? Meta)[] mods, HashSet<string> active)
    {
        var inst = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(inst, "profiles", profile));
        File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), $"[General]\nselected_profile=@ByteArray({profile})\n");
        var order = new List<string>();
        foreach (var (folder, files, meta) in mods)
        {
            var d = Path.Combine(inst, "mods", folder);
            Directory.CreateDirectory(d);
            foreach (var (fname, data) in files)
            {
                File.WriteAllBytes(Path.Combine(d, fname), data);
                if (!order.Contains(fname)) order.Add(fname);
            }
            if (meta != null) File.WriteAllText(Path.Combine(d, "meta.ini"), meta);
        }
        var p = Path.Combine(inst, "profiles", profile);
        File.WriteAllText(Path.Combine(p, "plugins.txt"), string.Concat(order.Select(n => (active.Contains(n) ? "*" : "") + n + "\n")));
        File.WriteAllText(Path.Combine(p, "loadorder.txt"), string.Concat(order.Select(n => n + "\n")));
        File.WriteAllText(Path.Combine(p, "modlist.txt"), string.Concat(mods.Select(m => "+" + m.Folder + "\n")));
        return inst;
    }

    static readonly string[] FilterNames = ["meta.ini"];
    static readonly string[] FilterExts = [".esp", ".esm", ".esl"];

    static string[] Names(string dir) => !Directory.Exists(dir) ? [] : Directory.EnumerateFiles(dir).Select(f => Path.GetFileName(f))
        .Where(n => FilterNames.Contains(n, StringComparer.OrdinalIgnoreCase) || FilterExts.Contains(Path.GetExtension(n), StringComparer.OrdinalIgnoreCase))
        .OrderBy(n => n, StringComparer.Ordinal).ToArray();

    static List<string>? TryReadMasters(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 24 || Encoding.ASCII.GetString(b, 0, 4) != "TES4" || 24L + BitConverter.ToUInt32(b, 4) > b.Length) return null;
        try { return Concord.Core.Formats.EspHeader.Read(path).Masters; }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>Profile facts, schema 1, as pagetext --facts-only and concord author facts write them.</summary>
    static void ExportFacts(string inst, string profile, string game, string outFile)
    {
        inst = Path.GetFullPath(inst);
        var inputs = new List<(string Path, string? Sha)>();
        void Remember(string path)
        {
            path = Path.GetFullPath(path);
            if (inputs.All(i => !i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) inputs.Add((path, File.Exists(path) ? Sha(path) : null));
        }
        Remember(Path.Combine(inst, "ModOrganizer.ini"));
        var pdir = Path.Combine(inst, "profiles", profile);
        foreach (var n in new[] { "modlist.txt", "plugins.txt", "loadorder.txt" }) Remember(Path.Combine(pdir, n));
        var list = File.ReadAllLines(Path.Combine(pdir, "modlist.txt")).Where(l => l.Length > 1).ToList();
        var enabled = list.Where(l => l[0] == '+').Select(l => l[1..]).ToList();
        var disabled = list.Where(l => l[0] == '-').Select(l => l[1..]).ToList();
        var inactive = File.ReadAllLines(Path.Combine(pdir, "plugins.txt")).Where(l => l.Length > 0 && l[0] != '*').ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = File.ReadAllLines(Path.Combine(pdir, "loadorder.txt")).Where(l => l.Length > 0).ToList();
        var mods = Path.Combine(inst, "mods");
        var data = Path.Combine(game, "Data");
        var overwrite = Path.Combine(inst, "overwrite");
        var dirs = enabled.Select(f => Path.Combine(mods, f)).Append(data).Append(overwrite).Select(Path.GetFullPath).ToList();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Layer(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
                if (FilterExts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) map.TryAdd(Path.GetFileName(f), f);
        }
        Layer(overwrite);
        foreach (var m in enabled) Layer(Path.Combine(mods, m));
        Layer(data);
        foreach (var m in disabled) Layer(Path.Combine(mods, m));
        var loaded = ordered.Where(n => !inactive.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var warnings = new JsonArray();
        var plugins = new JsonArray();
        foreach (var name in ordered.Where(loaded.Contains))
        {
            map.TryGetValue(name, out var path);
            if (path == null) warnings.Add($"active plugin {name} has no readable file in this profile");
            else Remember(path);
            var masters = path == null ? null : TryReadMasters(path);
            plugins.Add(new JsonObject
            {
                ["name"] = name, ["path"] = path == null ? null : Path.GetFullPath(path), ["sha256"] = path == null ? null : Sha(path),
                ["masters"] = masters == null ? null : new JsonArray(masters.Select(m => (JsonNode?)m).ToArray()),
            });
        }
        var modRows = new JsonArray();
        foreach (var folder in enabled)
        {
            var root = Path.GetFullPath(Path.Combine(mods, folder));
            var metaFile = Path.Combine(root, "meta.ini");
            Remember(metaFile);
            int? id = null;
            string? version = null;
            var fileIds = new List<int>();
            if (File.Exists(metaFile))
                foreach (var line in File.ReadAllLines(metaFile))
                {
                    if (line.StartsWith("modid=") && int.TryParse(line[6..], out var n) && n > 0) id = n;
                    if (line.StartsWith("version=")) version = line[8..];
                    if (line.Contains("\\fileid=") && int.TryParse(line[(line.IndexOf('=') + 1)..], out var f) && f > 0) fileIds.Add(f);
                }
            else warnings.Add($"metadata for enabled mod {folder} is unavailable");
            modRows.Add(new JsonObject
            {
                ["nexusId"] = id, ["folder"] = folder, ["version"] = version, ["installedFileIds"] = new JsonArray(fileIds.Select(x => (JsonNode?)x).ToArray()),
                ["activePlugins"] = new JsonArray(Names(root).Where(loaded.Contains).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(x => (JsonNode?)x).ToArray()),
                ["metadataKnown"] = File.Exists(metaFile), ["path"] = root,
            });
        }
        var facts = new JsonObject
        {
            ["schemaVersion"] = 1, ["instance"] = inst, ["profile"] = profile, ["complete"] = warnings.Count == 0, ["mods"] = modRows,
            ["activePlugins"] = plugins,
            ["inputs"] = new JsonArray(inputs.Select(i => (JsonNode?)new JsonObject { ["path"] = i.Path, ["sha256"] = i.Sha }).ToArray()),
            ["directories"] = new JsonArray(dirs.Select(d => (JsonNode?)new JsonObject
                { ["path"] = d, ["files"] = new JsonArray(Names(d).Select(x => (JsonNode?)x).ToArray()) }).ToArray()),
            ["directoryFilter"] = new JsonObject
            {
                ["names"] = new JsonArray(FilterNames.Select(x => (JsonNode?)x).ToArray()), ["extensions"] = new JsonArray(FilterExts.Select(x => (JsonNode?)x).ToArray()),
            },
            ["warnings"] = warnings,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
        File.WriteAllText(outFile, facts.ToJsonString());
    }

    /// <summary>The installation ledger of SkySteward's replaced-archive test: install file 8 (older.zip), then replace with 10.</summary>
    sealed class FakeHistory(string root, string instance, string modsDir, List<(string Folder, int File, string Path, string Sha)> events) : IInstallHistory
    {
        public JsonObject Evidence => new() { ["root"] = root, ["path"] = root, ["sha256"] = "fake-" + events.Count };
        public string Instance => instance;
        public string ModsDirectory => modsDir;
        static JsonObject Archive((string Folder, int File, string Path, string Sha) e) => new()
        {
            ["nexus"] = new JsonObject { ["game"] = "skyrimspecialedition", ["modId"] = 101, ["fileId"] = e.File }, ["path"] = e.Path, ["sha256"] = e.Sha,
        };
        public JsonObject? Composition(string folder)
        {
            var last = events.LastOrDefault(e => e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
            return last.Folder == null ? null : new JsonObject
            {
                ["recordedCompositionComplete"] = true, ["appliedArchives"] = new JsonArray(new JsonObject { ["archive"] = Archive(last) }),
            };
        }
        public IEnumerable<JsonObject> ArchivesNewestFirst() => Enumerable.Reverse(events).Select(Archive);
    }

    sealed class Rig : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-age-").FullName;
        public string Store => Path.Combine(Root, "store");
        public string Game => Path.Combine(Root, "game");
        public string Inst;
        public List<Up> Files;
        public List<Up> Hub;
        public string Facts => Path.Combine(Root, "facts", "profile-facts.json");
        public string AgeFile => Path.Combine(Root, "age.json");
        public string PlanDir => Path.Combine(Root, "review");
        public string Plan => Path.Combine(PlanDir, "plan.json");
        public string Result => Path.Combine(Root, "result.json");

        public Rig(byte[]? masterBytes = null, byte[]? patchBytes = null)
        {
            Directory.CreateDirectory(Path.Combine(Game, "Data"));
            Inst = Mo2Instance(Root, "MO2", "P", [
                ("Main", new() { [MASTER] = masterBytes ?? Plugin([], "new") }, Meta(101, 10)),
                ("Hub", new() { [PATCH] = patchBytes ?? Plugin([MASTER.ToLowerInvariant(), "Other.esm"]) }, Meta(202, 21, 22)),
                ("Shadow", new() { [MASTER] = Plugin([], "ignored") }, Meta(303, 30)),
            ], [PATCH, MASTER]);
            Files = [Upload(10, "City's Expansion", "2026-02-03T10:40:00"), Upload(9, "Citys Expansion", "2026-01-26T10:00:00", "OLD_VERSION"),
                Upload(8, "Citys Expansion", "2026-01-20T10:00:00", "OLD_VERSION"), Upload(7, "Citys Expansion", "2026-01-02T10:00:00", "ARCHIVED"),
                Upload(6, "Citys Expansion Lite", "2026-01-23T10:00:00")];
            Hub = [Upload(21, "Collection", "2026-01-24T10:00:00"), Upload(22, "Other patches", "2026-02-20T10:00:00")];
            Concord.Cli.Program.InstallHistoryOpener = Concord.Cli.Program.DefaultHistoryOpener;
            Baseline.SevenZipOverride = null;
        }

        static JsonObject Page(int modId, string name, IEnumerable<Up> files, bool sizes)
        {
            var rows = files.Select(f => (FileRow: new FileRow(f.FileId, f.Name, f.Category,
                f.Date == null ? 0 : new DateTimeOffset(DateTime.SpecifyKind(DateTime.Parse(f.Date), DateTimeKind.Utc)).ToUnixTimeSeconds()), f.FileId)).ToList();
            var data = PageData(modId, name, rows.Select(r => r.FileRow));
            foreach (var (row, f) in ((JsonArray)data["modFiles"]!).OfType<JsonObject>().Zip(files))
            {
                row["version"] = f.FileId.ToString();
                if (!sizes) row["sizeInBytes"] = null;   // local fixture archives are built later
            }
            return data;
        }

        public void Catalog(string[]? extra = null, bool withExtra = true)
        {
            var dir = Path.Combine(Root, "envelopes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            const string at = "2026-03-05T10:00:00Z";
            var paths = new List<string>
            {
                WritePageEnvelope(dir, 101, Page(101, "City", Files, sizes: false), at),
                WritePageEnvelope(dir, 202, Page(202, "Collection", Hub, sizes: true), at),
                WriteContentsEnvelope(dir, 202, 21, WholeListing(Listing(202, 21, ["fomod/options/" + PATCH.ToUpperInvariant()])), at),
                WriteContentsEnvelope(dir, 101, 10, WholeListing(Listing(101, 10, [MASTER])), at),
            };
            if (withExtra) paths.Add(WriteContentsEnvelope(dir, 202, 22, WholeListing(Listing(202, 22, extra ?? ["Other Patch.esp"])), at));
            var o = new StringWriter();
            var e = new StringWriter();
            var exit = Concord.Cli.Program.RunCatalog(["--store", Store, "import", .. paths, "--format", "json"], o, e);
            Assert.Equal(0, exit, "catalog import: " + o + e);
        }

        public void Export() => ExportFacts(Inst, "P", Game, Facts);

        public (int Exit, string Out, string Err) Cli(params string[] args)
        {
            var o = new StringWriter();
            var e = new StringWriter();
            var exit = Concord.Cli.Program.RunPatchAge(args, o, e);
            return (exit, o.ToString(), e.ToString());
        }

        public JsonObject? Screen(int code = 0, params string[] args)
        {
            var (exit, o, e) = Cli(["age", "--facts", Facts, "--store", Store, "--out", AgeFile, "--master", MASTER.ToUpperInvariant(), .. args]);
            Assert.Equal(code, exit, "patches age: " + o + e);
            return code == 0 ? (JsonObject)JsonNode.Parse(File.ReadAllText(AgeFile))! : null;
        }

        public JsonObject Prepare(params string[] args)
        {
            var (exit, o, e) = Cli(["review", "prepare", "--age", AgeFile, "--patch", PATCH, "--master", MASTER, "--out", PlanDir, .. args]);
            Assert.Equal(0, exit, "review prepare: " + o + e);
            return (JsonObject)JsonNode.Parse(File.ReadAllText(Plan))!;
        }

        public string Archive(bool duplicate = false, byte[]? old = null)
        {
            var path = Path.Combine(Root, "older.zip");
            if (File.Exists(path)) File.Delete(path);
            using (var z = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                void Put(string name, byte[] bytes) { using var s = z.CreateEntry(name).Open(); s.Write(bytes); }
                Put("Data/" + MASTER, old ?? Plugin([], "old"));
                Put("../no.txt", Encoding.ASCII.GetBytes("never extracted"));
                if (duplicate) Put("option/" + MASTER, Plugin([], "option"));
            }
            return path;
        }

        /// <summary>houseCARL's four artifacts as SkySteward's test writes them: 000123 shared, one error row each.</summary>
        public JsonObject Populated()
        {
            Export();
            Catalog();
            Screen();
            var plan = Prepare("--archive", Archive());
            Assert.True(Plugin([], "old").AsSpan().SequenceEqual(File.ReadAllBytes(plan["staged"]!["baseline"]!["path"]!.ToString())), "staged old master bytes");
            Assert.Equal(4, ((JsonObject)plan["housecarl_records"]!).Count, "four calls");
            foreach (var (key, node) in (JsonObject)plan["housecarl_records"]!)
            {
                var call = (JsonObject)node!;
                var scope = call["plugins"]!["names"]![0]!.ToString();
                var left = call["source"]!.ToString();
                var right = call["versus"]!.ToString();
                var leftFull = Path.IsPathFullyQualified(left);
                var header = new JsonObject
                {
                    ["housecarl_artifact"] = 1, ["epoch"] = "test", ["identity"] = "formid", ["tool"] = "housecarl_records",
                    ["query"] = new JsonObject
                    {
                        ["form"] = "delta", ["plugins"] = scope, ["source"] = scope + (leftFull ? " (out-of-load-order)" : ""), ["versus"] = right,
                    },
                    ["row_count"] = 2, ["total"] = 2,
                };
                var deltas = key == "patchOld" ? new JsonArray() : new JsonArray("SomeField = 1 vs 2");
                var row = new JsonObject
                {
                    ["formid"] = "000123:Expansion.esp", ["type"] = "PlacedObject", ["complete"] = true,
                    ["subject"] = new JsonObject { ["plugin"] = Path.GetFileName(left), ["in_order"] = !leftFull },
                    ["reference"] = new JsonObject { ["plugin"] = right, ["in_order"] = !Path.IsPathFullyQualified(right) },
                    ["deltas"] = deltas, ["delta_count"] = deltas.Count, ["no_verdict_count"] = 0,
                };
                var other = new JsonObject
                {
                    ["formid"] = key == "oldCurrent" ? "000456:Expansion.esp" : "000789:Expansion.esp", ["error"] = "one-sided or unreadable",
                };
                File.WriteAllText(call["to_file"]!.ToString(), string.Join("\n", header.ToJsonString(), row.ToJsonString(), other.ToJsonString()));
            }
            return plan;
        }

        public JsonObject? Collect(int code = 0)
        {
            var (exit, o, e) = Cli("review", "collect", "--plan", Plan, "--out", Result);
            Assert.Equal(code, exit, "review collect: " + o + e);
            if (code == 0) return (JsonObject)JsonNode.Parse(File.ReadAllText(Result))!;
            Assert.False(File.Exists(Result), "no result after a refusal");
            return null;
        }

        public void Dispose()
        {
            Concord.Cli.Program.InstallHistoryOpener = Concord.Cli.Program.DefaultHistoryOpener;
            Baseline.SevenZipOverride = null;
            PatchReview.HouseCarlRunner = DefaultRunner;
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static readonly Func<JsonObject, string, bool> DefaultRunner = PatchReview.HouseCarlRunner;

    static string? S(JsonNode? n) => n?.ToString();
    static int? I(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    static void NeedSevenZip() =>
        _ = Baseline.FindSevenZip() ?? throw new AssertException("7-Zip was not found on PATH or at its default path; install it to run the archive cases");

    [Test]
    public static void HubAndReverseLookupCompareTheWinningFilesAndRankTheRightLineage()
    {
        using var r = new Rig();
        r.Export();
        r.Catalog();
        var doc = r.Screen()!;
        Assert.Equal("Main", S(doc["plugins"]![MASTER]!["folder"]), "master folder");
        Assert.Equal(21, I(doc["plugins"]![PATCH]!["release"]!["fileId"]), "patch release");
        Assert.Equal("stale", S(doc["plugins"]![PATCH]!["candidates"]![0]!["page"]!["provenance"]!["state"]), "page state");
        var check = (JsonObject)((JsonArray)doc["comparisons"]!).Single()!;
        Assert.Equal("potentially-outdated|true|unassessed", $"{check["chronology"]}|{check["needsReview"]}|{check["houseCARL"]}", "chronology");
        Assert.Equal("2026-01-24T10:00:00Z|2026-02-03T10:40:00Z", $"{check["patchUtc"]}|{check["masterUtc"]}", "times");
        Assert.Equal(8, I(check["baseline"]!["release"]!["fileId"]), "baseline");
        Assert.Equal("retired", S(check["baseline"]!["release"]!["status"]), "baseline status");
    }

    [Test]
    public static void ExplicitTargetWins()
    {
        using var r = new Rig();
        r.Catalog();
        r.Export();
        var check = r.Screen(0, "--patch", PATCH, "--target", "7", "--basis", "author quote, passage 3")!["comparisons"]![0]!;
        Assert.Equal("stated-target|7", $"{check["baseline"]!["basis"]}|{check["baseline"]!["release"]!["fileId"]}", "target");
        Assert.Equal("true", S(check["statedTargetDiffers"]), "differs");
    }

    [Test]
    public static void KnownTargetAbsentNeverSilentlyFallsBack()
    {
        using var r = new Rig();
        r.Catalog();
        r.Export();
        var check = r.Screen(0, "--patch", PATCH, "--target", "99", "--basis", "author quote")!["comparisons"]![0]!;
        Assert.True(check["baseline"]!["gap"] != null, "gap");
        Assert.Null(check["baseline"]!["release"], "no release");
    }

    [Test]
    public static void LaterPatchAndOtherUnsatisfiedMaster()
    {
        using var r = new Rig();
        r.Hub[0] = Upload(21, "Collection", "2026-02-03T10:40:01");
        r.Export();
        r.Catalog();
        var (exit, o, e) = r.Cli("age", "--facts", r.Facts, "--store", r.Store, "--out", r.AgeFile, "--patch", PATCH);
        Assert.Equal(0, exit, o + e);
        var c = (JsonArray)JsonNode.Parse(File.ReadAllText(r.AgeFile))!["comparisons"]!;
        Assert.Equal(2, c.Count, "two pairs");
        Assert.Equal("patch-uploaded-later|false|true", $"{c[0]!["chronology"]}|{c[0]!["needsReview"]}|{c[0]!["baseline"]!["sameFile"]}", "first");
        Assert.Equal("Other.esm|unknown|", $"{c[1]!["master"]}|{c[1]!["chronology"]}|{c[1]!["needsReview"]}", "second");
    }

    [Test]
    public static void TieNeverBreaksOnFileId()
    {
        using var r = new Rig();
        r.Files.Add(Upload(11, "Citys Expansion", "2026-01-20T10:00:00"));
        r.Export();
        r.Catalog();
        var old = r.Screen()!["comparisons"]![0]!["baseline"]!;
        Assert.Equal("8,11", string.Join(",", ((JsonArray)old["tiedFileIds"]!).Select(x => (int)x!).Order()), "tied");
        Assert.Null(old["release"], "no release");
    }

    [Test]
    public static void AmbiguousCollection()
    {
        using var r = new Rig();
        r.Export();
        r.Catalog([PATCH]);
        var doc = r.Screen()!;
        Assert.Null(doc["plugins"]![PATCH]!["release"], "no release");
        Assert.Null(doc["comparisons"]![0]!["needsReview"], "unknown review");
    }

    [Test]
    public static void ReplacedArchiveIsNotTheActiveVersionButCanSupplyTheBaseline()
    {
        NeedSevenZip();
        using var r = new Rig();
        File.WriteAllText(Path.Combine(r.Inst, "mods", "Main", "meta.ini"), Meta(101));
        r.Export();
        r.Catalog();
        var old = r.Archive();
        var renamed = Path.Combine(r.Root, "kept-older.zip");
        File.Move(old, renamed);
        var fresh = Path.Combine(r.Root, "new.zip");
        File.WriteAllBytes(fresh, Encoding.ASCII.GetBytes("new archive"));
        var history = new FakeHistory(Path.Combine(r.Root, "ledger"), r.Inst, Path.Combine(r.Inst, "mods"),
            [("Main", 8, renamed, Sha(renamed)), ("Main", 10, fresh, Sha(fresh))]);
        Concord.Cli.Program.InstallHistoryOpener = _ => history;
        var doc = r.Screen(0, "--history", Path.Combine(r.Root, "ledger"))!;
        Assert.Equal(10, I(doc["plugins"]![MASTER]!["release"]!["fileId"]), "active release from the ledger");
        var plan = r.Prepare();
        Assert.Equal("ledger-sha256", S(plan["staged"]!["baseline"]!["method"]), "method");
        Assert.Equal(8, I(plan["staged"]!["baseline"]!["fileId"]), "baseline file");
    }

    /// <summary>A Concord Capture folder (lane 6's layout) holding install/replace events of folder Main, published.</summary>
    static string CaptureFolder(string root, string inst, params (string Op, int File, string Path, string Sha)[] events)
    {
        var dir = Path.Combine(root, "capture");
        Directory.CreateDirectory(Path.Combine(dir, "ledger"));
        var mods = Path.Combine(inst, "mods");
        File.WriteAllText(Path.Combine(dir, "capture.json"), new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "mo2-capture-store", ["instance"] = inst, ["modsDirectory"] = mods, ["createdAt"] = "2026-12-01T10:00:00+00:00",
        }.ToJsonString());
        string? previous = null;
        var rows = new JsonArray();
        for (var i = 0; i < events.Length; i++)
        {
            var (op, file, path, sha) = events[i];
            var id = "e" + (i + 1);
            rows.Add(new JsonObject
            {
                ["id"] = id, ["mod"] = "Main", ["operation"] = op, ["previousEventId"] = previous, ["priorStateUnknown"] = null,
                ["date"] = "2026-12-01", ["by"] = "user", ["recordedAt"] = "2026-12-01T10:05:00+00:00",
                ["archive"] = new JsonObject
                {
                    ["file"] = Path.GetFileName(path), ["path"] = path, ["sha256"] = sha, ["version"] = null, ["versionSource"] = null,
                    ["versionUnknownReason"] = "not settled",
                    ["nexus"] = new JsonObject { ["game"] = "skyrimspecialedition", ["modId"] = 101, ["fileId"] = file },
                },
                ["choices"] = new JsonObject { ["status"] = "not-applicable", ["reason"] = "no installer dialog appeared" },
            });
            previous = id;
        }
        var bytes = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["schemaVersion"] = 2, ["kind"] = "installations", ["instance"] = inst, ["modsDirectory"] = mods, ["installations"] = rows,
        }.ToJsonString());
        File.WriteAllBytes(Path.Combine(dir, "ledger", "installations-000001.json"), bytes);
        File.WriteAllText(Path.Combine(dir, "ledger", "LATEST.json"), new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "installation-ledger-pointer", ["ledger"] = "installations-000001.json", ["sequence"] = 1,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)), ["eventCount"] = events.Length,
        }.ToJsonString());
        return dir;
    }

    [Test]
    public static void ReplacedArchiveFromConcordsOwnCaptureFolder()
    {
        // the same case as above, read through Concord's installation ledger (LedgerHistory) instead of a fake
        NeedSevenZip();
        using var r = new Rig();
        File.WriteAllText(Path.Combine(r.Inst, "mods", "Main", "meta.ini"), Meta(101));
        r.Export();
        r.Catalog();
        var renamed = Path.Combine(r.Root, "kept-older.zip");
        File.Move(r.Archive(), renamed);
        var fresh = Path.Combine(r.Root, "new.zip");
        File.WriteAllBytes(fresh, Encoding.ASCII.GetBytes("new archive"));
        var capture = CaptureFolder(r.Root, r.Inst, ("install", 8, renamed, Sha(renamed)), ("replace", 10, fresh, Sha(fresh)));
        var doc = r.Screen(0, "--history", capture)!;
        Assert.Equal(10, I(doc["plugins"]![MASTER]!["release"]!["fileId"]), "active release from the ledger");
        var plan = r.Prepare();
        Assert.Equal("ledger-sha256", S(plan["staged"]!["baseline"]!["method"]), "method");
        Assert.Equal(8, I(plan["staged"]!["baseline"]!["fileId"]), "baseline file");
    }

    [Test]
    public static void A_capture_folder_that_is_not_usable_is_refused_by_name()
    {
        using var r = new Rig();
        r.Export();
        var (exit, _, e) = r.Cli("age", "--facts", r.Facts, "--store", r.Store, "--out", r.AgeFile, "--master", MASTER, "--history", r.Root);
        Assert.Equal(2, exit, "no capture.json: refused");
        Assert.Contains("installation ledger", e, "says why");
        var capture = CaptureFolder(r.Root, r.Inst, ("install", 8, Path.Combine(r.Root, "a.zip"), new string('a', 64)),
            ("install", 10, Path.Combine(r.Root, "b.zip"), new string('b', 64)));
        (exit, _, e) = r.Cli("age", "--facts", r.Facts, "--store", r.Store, "--out", r.AgeFile, "--master", MASTER, "--history", capture);
        Assert.Equal(2, exit, "a second install into a recorded folder: refused");
        Assert.Contains("already recorded folder", e, "names the broken event");
        Assert.False(File.Exists(r.AgeFile), "no report after a refusal");
    }

    [Test]
    public static void SameTimeAndNoPredecessor()
    {
        using var r = new Rig();
        r.Files = [Upload(10, "Citys Expansion", "2026-01-24T10:00:00")];
        r.Export();
        r.Catalog();
        var check = r.Screen()!["comparisons"]![0]!;
        Assert.Equal("same-upload-time", S(check["chronology"]), "chronology");
        Assert.True(check["baseline"]!["gap"] != null, "gap");
    }

    [Test]
    public static void AuthorTargetMismatchTriggersReviewEvenIfThePatchIsLater()
    {
        using var r = new Rig();
        r.Hub[0] = Upload(21, "Collection", "2026-02-05T10:40:00");
        r.Export();
        r.Catalog();
        var check = r.Screen(0, "--patch", PATCH, "--target", "8", "--basis", "author quote")!["comparisons"]![0]!;
        Assert.Equal("patch-uploaded-later", S(check["chronology"]), "chronology");
        Assert.Equal("true", S(check["needsReview"]), "review");
    }

    [Test]
    public static void UnreadListingIsNotANegativeMatch()
    {
        using var r = new Rig();
        r.Export();
        r.Catalog(withExtra: false);
        var doc = r.Screen()!;
        Assert.True(doc["plugins"]![PATCH]!["gap"] != null, "patch gap");
        Assert.True(doc["plugins"]![PATCH]!["candidates"]![1]!["gap"] != null, "unread candidate gap");
    }

    [Test]
    public static void UnreadDate()
    {
        using var r = new Rig();
        r.Files[0] = Upload(10, "Citys Expansion", null);
        r.Export();
        r.Catalog();
        var doc = r.Screen()!;
        Assert.Null(doc["comparisons"]![0]!["needsReview"], "unknown review");
        Assert.Contains("no upload date", S(doc["plugins"]![MASTER]!["gap"]) ?? "", "gap");
    }

    [Test]
    public static void MissingPageAndBrokenHeaderAreGaps()
    {
        using var r = new Rig();
        File.WriteAllBytes(Path.Combine(r.Inst, "mods", "Hub", PATCH), Plugin([MASTER])[..^1]);
        r.Export();
        var doc = r.Screen()!;
        Assert.True(((JsonArray)doc["coverageGaps"]!).Any(g => S(g)!.Contains(PATCH)), "gap names the patch");
        Assert.Equal(0, ((JsonArray)doc["comparisons"]!).Count, "no comparisons");
    }

    [Test]
    public static void OverwriteCopyIsNotAttributedToShadowedFolder()
    {
        using var r = new Rig();
        Directory.CreateDirectory(Path.Combine(r.Inst, "overwrite"));
        File.WriteAllBytes(Path.Combine(r.Inst, "overwrite", PATCH), Plugin([MASTER]));
        r.Export();
        var doc = r.Screen()!;
        Assert.Null(doc["plugins"]![PATCH]!["folder"], "no folder");
        Assert.Contains("miss", S(doc["plugins"]![MASTER]!["candidates"]![0]!["gap"]) ?? "", "missing page");
    }

    [Test]
    public static void StaleFactsRefusedAndExistingOutputNotReplaced()
    {
        using var r = new Rig();
        r.Export();
        File.WriteAllBytes(Path.Combine(r.Inst, "mods", "Main", MASTER), Plugin([], "changed"));
        r.Screen(2);
        Assert.False(File.Exists(r.AgeFile), "nothing written");
        File.WriteAllText(r.AgeFile, "keep");
        r.Screen(2);
        Assert.Equal("keep", File.ReadAllText(r.AgeFile), "kept");
    }

    [Test]
    public static void MultipleVariantsNeedAMemberAndLiveComparisonSurvives()
    {
        NeedSevenZip();
        using var r = new Rig();
        r.Export();
        r.Catalog();
        r.Screen();
        var archive = r.Archive(true);
        var plan = r.Prepare("--archive", archive);
        Assert.Contains("unique", S(plan["staged"]!["baseline"]!["gap"]) ?? "", "gap");
        Assert.Equal("patchCurrent", string.Join(",", ((JsonObject)plan["housecarl_records"]!).Select(kv => kv.Key)), "calls");
        Assert.False(File.Exists(Path.Combine(r.Root, "no.txt")), "nothing outside");
        var staged = Baseline.Stage(Path.Combine(r.Root, "variant"), MASTER, new JsonObject { ["modId"] = 101, ["fileId"] = 8 },
            archive: archive, member: "option/" + MASTER);
        Assert.True(Plugin([], "option").AsSpan().SequenceEqual(File.ReadAllBytes(S(staged["path"])!)), "the named member");
    }

    [Test]
    public static void WrongArchiveSizeIsAGap()
    {
        using var r = new Rig();
        var stage = Baseline.Stage(Path.Combine(r.Root, "old"), MASTER, new JsonObject { ["modId"] = 101, ["fileId"] = 8, ["sizeInBytes"] = 42 },
            archive: r.Archive());
        Assert.Contains("size", S(stage["gap"]) ?? "", "gap");
        Assert.Null(stage["path"], "no path");
    }

    [Test]
    public static void NoPatchForTheModIsSaidInPlainWordsWithTheModAskedFor()
    {
        using var r = new Rig(patchBytes: Plugin(["Other.esm"]));
        r.Export();
        r.Catalog();
        var doc = r.Screen()!;
        Assert.Equal(0, ((JsonArray)doc["comparisons"]!).Count, "nothing to compare");
        Assert.Equal("None of your plugins is a patch for this mod, so there is nothing to compare.", S(doc["coverageGaps"]![0]), "the sentence");
        Assert.Equal(MASTER.ToUpperInvariant(), S(doc["asked"]!["master"]), "the mod asked for");
    }

    [Test]
    public static void UnavailableHistoryDoesNotPreventLivePlan()
    {
        using var r = new Rig();
        r.Files = r.Files.Take(1).ToList();
        r.Export();
        r.Catalog();
        r.Screen();
        var plan = r.Prepare("--download");
        Assert.Contains("shows no earlier version", S(plan["gaps"]![0]) ?? "", "gap");
        Assert.Equal("patchCurrent", string.Join(",", ((JsonObject)plan["housecarl_records"]!).Select(kv => kv.Key)), "calls");
        Assert.Equal(PATCH, S(plan["liveCheck"]!["plugins"]![0]), "live check");
    }

    [Test]
    public static void ProposedMasterUsesOffOrderPath()
    {
        NeedSevenZip();
        using var r = new Rig();
        r.Export();
        r.Catalog();
        r.Screen(0, "--proposed", "101", "9", "--file", PATCH, "202", "21");
        var plan = r.Prepare("--proposed-archive", r.Archive());
        Assert.Equal(S(plan["staged"]!["proposed"]!["path"]), S(plan["housecarl_records"]!["patchCurrent"]!["versus"]), "off-order path");
        Assert.True(Plugin([], "new").AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(r.Inst, "mods", "Main", MASTER))), "active master untouched");
    }

    [Test]
    public static void ProposalCanUseTheInstalledPredecessorWithoutDownloading()
    {
        NeedSevenZip();
        using var r = new Rig();
        File.WriteAllText(Path.Combine(r.Inst, "mods", "Main", "meta.ini"), Meta(101, 8));
        r.Export();
        r.Catalog();
        var doc = r.Screen(0, "--proposed", "101", "10")!;
        Assert.Equal(8, I(doc["plugins"]![MASTER]!["installed"]!["release"]!["fileId"]), "installed release");
        var plan = r.Prepare("--proposed-archive", r.Archive());
        Assert.Equal("installed", S(plan["staged"]!["baseline"]!["method"]), "method");
        Assert.Equal(MASTER, S(plan["housecarl_records"]!["oldCurrent"]!["source"]), "old side");
        Assert.Equal(MASTER, S(plan["housecarl_records"]!["patchOld"]!["versus"]), "patch vs old");
    }

    [Test]
    public static void DeltaJoinKeepsOneSidedRecordsAndHighlightsOldValues()
    {
        NeedSevenZip();
        using var r = new Rig();
        r.Populated();
        var result = r.Collect()!;
        Assert.Equal("patch matches older master", S(result["patchRecords"]![0]!["observation"]), "observation");
        Assert.Equal("SomeField = 1 vs 2", S(result["patchRecords"]![0]!["fieldDeltas"]!["currentOld"]![0]), "field line");
        Assert.Equal("true", S(result["masterChanges"]!["changed"]![0]!["touchedByPatch"]), "changed touched");
        Assert.Equal("true", S(result["masterChanges"]!["currentOnly"]![0]!["touchedByPatch"]), "current-only touched");
        Assert.Equal("false", S(result["masterChanges"]!["oldOnly"]![0]!["touchedByPatch"]), "old-only untouched");
        Assert.True(((JsonArray)result["gaps"]!).Count > 0, "gaps");
        Assert.Equal("houseCARL", S(result["artifacts"]!["patchCurrent"]!["reader"]), "reader");
    }

    [Test]
    public static void IncompleteArtifactsCannotBeUsedForAbsence()
    {
        NeedSevenZip();
        using var r = new Rig();
        var plan = r.Populated();
        var path = S(plan["housecarl_records"]!["oldCurrent"]!["to_file"])!;
        var orig = File.ReadAllText(path);
        foreach (var bad in new[] { orig.Split('\n')[0], orig.Replace("\"test\"", "\"changed\""),
                     orig.Replace("\"plugins\":\"Expansion.esp\"", "\"plugins\":\"Other.esp\"") })
        {
            Assert.True(bad != orig, "the variant differs");
            File.WriteAllText(path, bad);
            r.Collect(2);
        }
        File.Delete(path);
        var partial = r.Collect()!;
        Assert.Null(partial["masterChanges"]!["oldOnly"], "old-only unknown");
        Assert.Null(partial["masterChanges"]!["currentOnly"], "current-only unknown");
        Assert.Equal("000123:Expansion.esp", S(partial["masterChanges"]!["changed"]![0]!["formid"]), "changed");
        Assert.True(((JsonArray)partial["gaps"]!).Any(g => S(g)!.Contains("Missing")), "missing named");
    }

    [Test]
    public static void TargetedReadsDoNotImplyFullMasterCoverage()
    {
        NeedSevenZip();
        using var r = new Rig();
        var plan = r.Populated();
        var path = S(plan["housecarl_records"]!["currentOld"]!["to_file"])!;
        var lines = File.ReadAllText(path).Split('\n');
        var manifest = (JsonObject)JsonNode.Parse(lines[0])!;
        var row = lines[1];
        File.Delete(path);
        File.Delete(S(plan["housecarl_records"]!["oldCurrent"]!["to_file"])!);
        var fallback = (JsonObject)plan["targetedFallback"]!;
        var query = (JsonObject)manifest["query"]!;
        query.Remove("plugins");
        query["formids"] = S(fallback["formids"]![0]);
        manifest["row_count"] = 1;
        manifest["total"] = 1;
        File.WriteAllText(S(fallback["to_file"])!, manifest.ToJsonString() + "\n" + row);
        var result = r.Collect()!;
        Assert.Equal("patch matches older master", S(result["patchRecords"]![0]!["observation"]), "observation");
        Assert.Null(result["masterChanges"]!["currentOnly"], "current-only unknown");
        Assert.True(((JsonArray)result["gaps"]!).Any(g => S(g)!.Contains("fallback")), "fallback named");
    }

    [Test]
    public static void CutRowsAreNotAgreement()
    {
        NeedSevenZip();
        using var r = new Rig();
        var plan = r.Populated();
        var path = S(plan["housecarl_records"]!["patchOld"]!["to_file"])!;
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"complete\":true", "\"complete\":false"));
        Assert.Equal("unassessed", S(r.Collect()!["patchRecords"]![0]!["patchOld"]), "cut row");
    }

    [Test]
    public static void ChangedStagedFileIsOutsideEpochAndRefusedByHash()
    {
        NeedSevenZip();
        using var r = new Rig();
        var plan = r.Populated();
        File.WriteAllBytes(S(plan["staged"]!["baseline"]!["path"])!, Plugin([], "edited"));
        r.Collect(2);
    }

    // SkySteward's DownloadTests: Concord sends no download request (no API key, the user's word first), so the three become
    // checks of the named request: the exact file, nothing fetched, no fallback to the newest file, no partial file left.

    [Test]
    public static void DownloadRequestNamesTheExactFileAndFetchesNothing()
    {
        using var r = new Rig();
        var stage = Baseline.Stage(Path.Combine(r.Root, "evidence"), MASTER,
            new JsonObject { ["modId"] = 101, ["fileId"] = 8, ["status"] = "retired", ["sizeInBytes"] = 5, ["name"] = "Citys Expansion" }, request: true);
        Assert.Equal("https://www.nexusmods.com/skyrimspecialedition/mods/101?tab=files&file_id=8", S(stage["download"]!["url"]), "link");
        Assert.Equal(5, I(stage["download"]!["sizeInBytes"]), "size to expect");
        Assert.Contains("user's yes", S(stage["gap"]) ?? "", "gap says who decides");
        Assert.Null(stage["path"], "nothing staged");
        Assert.Equal(0, Directory.EnumerateFileSystemEntries(Path.Combine(r.Root, "evidence")).Count(), "nothing left in the folder");
    }

    [Test]
    public static void RemovedFileHasNoRequestAndNoFallbackToLatest()
    {
        using var r = new Rig();
        var stage = Baseline.Stage(Path.Combine(r.Root, "evidence"), MASTER,
            new JsonObject { ["modId"] = 101, ["fileId"] = 8, ["status"] = "removed", ["sizeInBytes"] = 5 }, request: true);
        Assert.Contains("removed", S(stage["gap"]) ?? "", "gap");
        Assert.Null(stage["download"], "no request");
        Assert.Equal(8, I(stage["fileId"]), "still file 8");
        Assert.Null(stage["path"], "nothing staged");
    }

    [Test]
    public static void NoArchiveAndNoRequestIsAGapWithNothingStaged()
    {
        using var r = new Rig();
        var path = Path.Combine(r.Root, "old");
        var stage = Baseline.Stage(path, MASTER, new JsonObject { ["modId"] = 101, ["fileId"] = 8, ["status"] = "live", ["sizeInBytes"] = 10 });
        Assert.Contains("Supply one or request a download", S(stage["gap"]) ?? "", "gap");
        Assert.Null(stage["download"], "no request without --download");
        Assert.Equal(0, Directory.EnumerateFileSystemEntries(path).Count(), "folder empty");
    }

    // New: Concord's own reader (review local) and the houseCARL step.

    static byte[] Records(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    [Test]
    public static void LocalReaderFindsThePatchStillMatchingTheOlderMaster()
    {
        NeedSevenZip();
        // current master: 000123 = 2.0 and a new record 000456; older master: 000123 = 1.0; the patch overrides 000123 with 1.0
        var current = Plugin([], "new", Records(Glob(0x000123, "CityValue", 2f), Glob(0x000456, "CityNew", 5f)));
        var older = Plugin([], "old", Glob(0x000123, "CityValue", 1f));
        var patch = Plugin([MASTER, "Other.esm"], "patch", Glob(0x00000123, "CityValue", 1f));
        using var r = new Rig(current, patch);
        r.Export();
        r.Catalog();
        r.Screen();
        r.Prepare("--archive", r.Archive(old: older));
        var (exit, o, e) = r.Cli("review", "local", "--plan", r.Plan);
        Assert.Equal(0, exit, "local: " + o + e);
        Assert.True(File.Exists(Path.Combine(r.PlanDir, "patchCurrent.concord.jsonl")), "local artifact beside houseCARL's name");
        var result = r.Collect()!;
        var rec = (JsonObject)((JsonArray)result["patchRecords"]!).Single()!;
        Assert.Equal("000123:Expansion.esp|patch matches older master", $"{rec["formid"]}|{rec["observation"]}", "observation");
        Assert.Equal("FLTV changed", S(rec["fieldDeltas"]!["currentOld"]![0]), "field");
        Assert.Equal("000456:Expansion.esp", S(result["masterChanges"]!["currentOnly"]![0]!["formid"]), "new record in the current master");
        Assert.Equal("Concord", S(result["artifacts"]!["patchCurrent"]!["reader"]), "reader");
    }

    [Test]
    public static void LocalReaderLeavesMisnumberedMastersToHouseCarl()
    {
        NeedSevenZip();
        // the patch lists Other.esm before the master, so index 0 means another plugin in each file
        var current = Plugin([], "new", Glob(0x000123, "CityValue", 2f));
        var patch = Plugin(["Other.esm", MASTER], "patch", Glob(0x01000123, "CityValue", 2f));
        using var r = new Rig(current, patch);
        r.Export();
        r.Catalog();
        r.Screen();
        r.Prepare("--archive", r.Archive(old: Plugin([], "old", Glob(0x000123, "CityValue", 1f))));
        var (exit, o, _) = r.Cli("review", "local", "--plan", r.Plan);
        Assert.Equal(0, exit, "local");
        Assert.Contains("houseCARL next", o, "the reader says what it cannot judge");
        var rec = (JsonObject)((JsonArray)r.Collect()!["patchRecords"]!).Single()!;
        Assert.Equal("unassessed", S(rec["patchCurrent"]), "bytes are not trusted across differently numbered masters");
        Assert.Equal("different", S(rec["currentOld"]), "the two masters themselves still compare");
    }

    static byte[] Localized(byte[] plugin)
    {
        plugin[8] |= 0x80;  // TES4 record flags: Localized
        return plugin;
    }

    [Test]
    public static void LocalReaderLeavesLocalizedFilesWithoutTheirStringTablesToHouseCarl()
    {
        // stewardmerge2_1221, Grok p343 (2): both files localized, so FULL/DESC hold string ids; with no loose string
        // tables beside them the same ids may name different texts: not judged by bytes
        NeedSevenZip();
        var current = Localized(Plugin([], "new", Glob(0x000123, "CityValue", 2f)));
        var patch = Localized(Plugin([MASTER, "Other.esm"], "patch", Glob(0x00000123, "CityValue", 2f)));
        using var r = new Rig(current, patch);
        r.Export();
        r.Catalog();
        r.Screen();
        r.Prepare("--archive", r.Archive(old: Localized(Plugin([], "old", Glob(0x000123, "CityValue", 1f)))));
        var (exit, o, _) = r.Cli("review", "local", "--plan", r.Plan);
        Assert.Equal(0, exit, "local");
        Assert.Contains("houseCARL next", o, "the reader says what it cannot judge");
        var rec = (JsonObject)((JsonArray)r.Collect()!["patchRecords"]!).Single()!;
        Assert.Equal("unassessed", S(rec["patchCurrent"]), "string ids are not trusted without the tables");
    }

    [Test]
    public static void HouseCarlStepRunsEveryCallAndCollectPrefersItsFile()
    {
        NeedSevenZip();
        using var r = new Rig();
        var plan = r.Populated();
        var asked = new List<string>();
        // a fake server: copies the artifacts Populated wrote (houseCARL's shape) into place, after a local run
        var saved = ((JsonObject)plan["housecarl_records"]!).ToDictionary(kv => kv.Key, kv => File.ReadAllText(S(kv.Value!["to_file"])!));
        foreach (var (_, node) in (JsonObject)plan["housecarl_records"]!) File.Delete(S(node!["to_file"])!);
        var (exit, o, e) = r.Cli("review", "local", "--plan", r.Plan);
        Assert.Equal(0, exit, "local: " + o + e);
        PatchReview.HouseCarlRunner = (request, file) =>
        {
            Assert.Null(request["to_file"], "the runner gets the file apart");
            var key = Path.GetFileNameWithoutExtension(file);
            asked.Add(key);
            File.WriteAllText(file, saved[key]);
            return true;
        };
        var lines = PatchReview.HouseCarl(r.Plan);
        Assert.Equal("patchCurrent,patchOld,currentOld,oldCurrent", string.Join(",", asked), "every call once, in order: " + string.Join(" / ", lines));
        var result = r.Collect()!;
        Assert.Equal("houseCARL", S(result["artifacts"]!["currentOld"]!["reader"]), "houseCARL's file wins over Concord's");
        Assert.Equal("patch matches older master", S(result["patchRecords"]![0]!["observation"]), "same join");
    }

    [Test]
    public static void HouseCarlRefusalIsAGapAndTheTargetedFallbackRuns()
    {
        NeedSevenZip();
        using var r = new Rig();
        var plan = r.Populated();
        foreach (var (_, node) in (JsonObject)plan["housecarl_records"]!) File.Delete(S(node!["to_file"])!);
        var asked = new List<string>();
        PatchReview.HouseCarlRunner = (request, file) =>
        {
            var key = Path.GetFileNameWithoutExtension(file);
            asked.Add(key);
            if (key == "currentOld") throw new InvalidOperationException("houseCARL refused a whole scan over a path");
            File.WriteAllText(file, "{}");
            return true;
        };
        var lines = PatchReview.HouseCarl(r.Plan);
        Assert.True(lines.Any(l => l.Contains("refused a whole scan")), "the refusal is reported");
        Assert.True(asked.Contains("targeted"), "the fallback ran: " + string.Join(",", asked));
    }

    [Test]
    public static void HistoryWithoutTheLedgerReaderIsRefusedByName()
    {
        using var r = new Rig();
        r.Export();
        Concord.Cli.Program.InstallHistoryOpener = null;  // a build without the installs reader (Rig.Dispose puts it back)
        var (exit, _, e) = r.Cli("age", "--facts", r.Facts, "--store", r.Store, "--out", r.AgeFile, "--master", MASTER, "--history", r.Root);
        Assert.Equal(2, exit, "refused");
        Assert.Contains("installation ledger reader", e, "says why");
        Assert.Contains("meta.ini", e, "says what is used instead");
        (exit, _, e) = r.Cli("bogus");
        Assert.Equal(2, exit, "unknown verb");
        Assert.Contains("patches age", e, "usage");
    }
}
