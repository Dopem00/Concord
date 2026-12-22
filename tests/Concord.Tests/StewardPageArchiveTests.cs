// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_page_archive.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python unittest to Concord's [Test] (subtests as loops); pagetext.exe is concord author prepare.

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using static Concord.Tests.StewardAuthorReadingTests;
using static Concord.Tests.StewardPageTextTests;

namespace Concord.Tests;

/// <summary>Full synthetic page archives: provider identity, exact catalogue origin and unchanged source stores.</summary>
public static class StewardPageArchiveTests
{
    private sealed class Rig : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-page-archive-").FullName;
        public string CatalogRoot => Path.Combine(Root, "catalogue");
        int n;

        public Rig() => Directory.CreateDirectory(CatalogRoot);

        public (int Exit, string Err, string Out) Probe(int mod = 9002, string? page = null, params string[] extra)
        {
            n++;
            var output = Path.Combine(Root, $"out-{n}");
            List<string> args = ["prepare", "--mod", mod.ToString(), "--catalog", CatalogRoot, "--out", output];
            if (page is not null) args.AddRange(["--page", $"{mod}={page}"]);
            var (exit, _, e) = AuthorCli([.. args, .. extra]);
            return (exit, e, output);
        }

        public string WritePage(JsonObject doc)
        {
            var p = Path.Combine(Root, "page.json");
            File.WriteAllText(p, doc.ToJsonString());
            return p;
        }

        public (string Page, JsonObject Snapshot) Catalog(int identity = 9003)
        {
            var doc = RawPage(identity, "An authored synthetic page; no model interpretation.");
            var page = Path.Combine(CatalogRoot, "pages", identity.ToString());
            var raw = Path.Combine(page, "raw");
            Directory.CreateDirectory(raw);
            File.WriteAllText(Path.Combine(raw, "origin.json"), doc.ToJsonString());
            File.WriteAllText(Path.Combine(page, "origin.txt"), "origin.json");
            var mod = doc["data"]!["mod"]!;
            var snapshot = new JsonObject
            {
                ["schemaVersion"] = 1, ["modId"] = identity, ["completeness"] = "complete", ["readDate"] = doc["readDate"]!.DeepClone(),
                ["fetchedAt"] = doc["readAt"]!.DeepClone(), ["updatedAt"] = mod["updatedAt"]!.DeepClone(), ["name"] = mod["name"]!.DeepClone(),
                ["descriptionRaw"] = mod["description"]!.DeepClone(),
            };
            File.WriteAllText(Path.Combine(page, "snapshot.json"), snapshot.ToJsonString());
            return (page, snapshot);
        }

        public Dictionary<string, string> Listing() => !Directory.Exists(CatalogRoot) ? []
            : Directory.EnumerateFiles(CatalogRoot, "*", SearchOption.AllDirectories)
                .ToDictionary(p => Path.GetRelativePath(CatalogRoot, p), p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void Unavailable((int Exit, string Err, string Out) result, string text, string what)
    {
        Assert.Equal(2, result.Exit, what + ": " + result.Err);
        Assert.Contains("unavailable", result.Err, what + ": stderr");
        var doc = JsonNode.Parse(File.ReadAllBytes(Path.Combine(result.Out, "pages.json")))!;
        Assert.Equal("not-read", doc["readingStatus"]!.GetValue<string>(), what + ": not read");
        Assert.Equal("unavailable", doc["pages"]![0]!["status"]!.GetValue<string>(), what + ": unavailable");
        Assert.Contains(text, doc["pages"]![0]!["reason"]!.GetValue<string>(), what + ": reason");
        Assert.False(Directory.EnumerateFiles(result.Out, "rules-*.json").Any(), what + ": no rules");
    }

    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    [Test]
    public static void WrongEnvelopeAndDataIdentitiesAreRefused()
    {
        using var r = new Rig();
        foreach (var where in new[] { "envelope", "data" })
        {
            var doc = RawPage(9002);
            if (where == "envelope") doc["modId"] = 9003;
            else doc["data"]!["mod"]!["modId"] = 9003;
            Unavailable(r.Probe(page: r.WritePage(doc)), "identity", where);
        }
    }

    [Test]
    public static void UtcMidnightArchiveAcceptsTheSourceLocalCalendarDate()
    {
        using var r = new Rig();
        var doc = RawPage(9002);
        doc["readDate"] = "2026-11-30";
        doc["readAt"] = "2026-12-01T00:00:01.125Z";
        var (exit, err, _) = r.Probe(page: r.WritePage(doc));
        Assert.Equal(0, exit, err);
    }

    [Test]
    public static void ArchiveReadDateCannotBeDaysOrYearsFromTheObservedInstant()
    {
        using var r = new Rig();
        foreach (var date in new[] { "2026-12-03", "2020-11-30" })
        {
            var doc = RawPage(9002);
            doc["readDate"] = date;
            Unavailable(r.Probe(page: r.WritePage(doc)), "readDate", date);
        }
    }

    [Test]
    public static void CatalogReadDateCannotBeDaysOrYearsFromItsRawArchive()
    {
        using var r = new Rig();
        var (page, snapshot) = r.Catalog(9002);
        foreach (var date in new[] { "2026-12-02", "2020-11-30" })
        {
            snapshot["readDate"] = date;
            File.WriteAllText(Path.Combine(page, "snapshot.json"), snapshot.ToJsonString());
            Unavailable(r.Probe(), "stale", date);
        }
    }

    [Test]
    public static void CatalogMatchesExactInstantsAcrossTimezones()
    {
        using var r = new Rig();
        var (page, snapshot) = r.Catalog(9002);
        snapshot["readDate"] = "2026-12-01";
        snapshot["fetchedAt"] = "2026-11-30T16:00:01.125-08:00";
        var path = Path.Combine(page, "snapshot.json");
        File.WriteAllText(path, snapshot.ToJsonString());
        var before = r.Listing();
        var (exit, err, _) = r.Probe();
        Assert.Equal(0, exit, err);
        Assert.True(Same(before, r.Listing()), "the catalogue is not written");
        snapshot["fetchedAt"] = "2026-11-30T16:00:01.250-08:00";
        File.WriteAllText(path, snapshot.ToJsonString());
        Unavailable(r.Probe(), "stale", "another instant");
    }

    [Test]
    public static void CatalogUsesOnlyItsExactRawOriginReadOnly()
    {
        using var r = new Rig();
        var (page, _) = r.Catalog();
        File.WriteAllText(Path.Combine(page, "raw", "zz-newer.json"), "{\"modId\":99999}");
        var before = r.Listing();
        var (exit, err, output) = r.Probe(9003);
        Assert.Equal(0, exit, err);
        var source = JsonNode.Parse(File.ReadAllBytes(Path.Combine(output, "pages.json")))!["pages"]![0]!["source"]!;
        Assert.Equal("named-catalogue", source["kind"]!.GetValue<string>(), "kind");
        var origin = Path.Combine(page, "raw", "origin.json");
        Assert.Equal(Path.GetFullPath(origin), Path.GetFullPath(source["path"]!.GetValue<string>()), "the origin, not the newest file");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(origin))).ToLowerInvariant(), source["sha256"]!.GetValue<string>(), "hash");
        Assert.True(Same(before, r.Listing()), "the catalogue is not written");
    }

    [Test]
    public static void StaleOrWrongSnapshotIdentityAndEscapingOriginAreRefused()
    {
        using var r = new Rig();
        var (page, snapshot) = r.Catalog();
        foreach (var (key, value) in new (string, JsonNode)[] { ("modId", 1), ("readDate", "not a date"), ("updatedAt", "2026-11-30T00:00:00Z"), ("fetchedAt", "2026-10-16T08:50:35Z") })
        {
            var changed = (JsonObject)snapshot.DeepClone();
            changed[key] = value;
            File.WriteAllText(Path.Combine(page, "snapshot.json"), changed.ToJsonString());
            var before = r.Listing();
            Unavailable(r.Probe(9003), key == "modId" ? "identity" : "stale", key);
            Assert.True(Same(before, r.Listing()), key + ": the catalogue is not written");
        }
        File.WriteAllText(Path.Combine(page, "origin.txt"), "../outside.json");
        Unavailable(r.Probe(9003), "filename", "escaping origin");
    }

    [Test]
    public static void MissingProviderFullShapeAndBadDatesNeverMeanNoAdvice()
    {
        using var r = new Rig();
        Unavailable(r.Probe(), "origin", "nothing held");
        foreach (var corruption in new[] { "description", "files", "date", "readAt", "errors" })
        {
            var doc = RawPage(9002);
            switch (corruption)
            {
                case "description": ((JsonObject)doc["data"]!["mod"]!).Remove("description"); break;
                case "files": ((JsonObject)doc["data"]!).Remove("modFiles"); break;
                case "date": doc["readDate"] = "not a date"; break;
                case "readAt": doc["readAt"] = "not an instant"; break;
                case "errors": doc["errors"] = new JsonArray(new JsonObject { ["message"] = "incomplete" }); break;
            }
            var source = r.WritePage(doc);
            var before = File.ReadAllBytes(source);
            Unavailable(r.Probe(page: source), "unavailable", corruption);
            Assert.True(before.SequenceEqual(File.ReadAllBytes(source)), corruption + ": the saved page is not touched");
        }
        Assert.Equal(0, r.Listing().Count, "the catalogue stays empty");
    }

    [Test]
    public static void LiveFetchOptionsDoNotExist()
    {
        using var r = new Rig();
        var source = r.WritePage(RawPage(9002));
        foreach (var extra in new[] { new[] { "--refresh", "force" }, new[] { "--max-requests", "1" } })
        {
            var (exit, err, output) = r.Probe(page: source, extra: extra);
            Assert.Equal(2, exit, err);
            Assert.Contains("unknown option " + extra[0], err, "named");
            Assert.False(Directory.Exists(output), "nothing written");
        }
        Assert.Equal(0, r.Listing().Count, "the catalogue stays empty");
    }
}
