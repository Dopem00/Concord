// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_pagetext.py and tests/SkySteward.Tests/FetchThenPrepareTests.cs at commit c27cf8c4, with the
// author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python unittest and xunit to Concord's [Test]; pagetext.exe is concord author prepare; the
// fetch-then-prepare test fetches through Concord's catalogue and LiveSource over the fake Nexus.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using static Concord.Tests.StewardAuthorReadingTests;

namespace Concord.Tests;

/// <summary>Whole saved pages and factual profile inputs; no model, server or network is started.</summary>
public static class StewardPageTextTests
{
    /// <summary>SkySteward's test_pagetext.page(): a saved page archive with a UTC-midnight read instant.</summary>
    internal static JsonObject RawPage(int identity = 9001, string description = "A synthetic page.") => new()
    {
        ["modId"] = identity, ["readDate"] = "2026-11-30", ["readAt"] = "2026-12-01T00:00:01.125Z",
        ["data"] = new JsonObject
        {
            ["mod"] = new JsonObject
            {
                ["modId"] = identity, ["name"] = $"Synthetic {identity}", ["description"] = description, ["updatedAt"] = "2026-11-01T00:00:00Z",
                ["modRequirements"] = new JsonObject { ["nexusRequirements"] = new JsonObject { ["nodes"] = new JsonArray() } },
            },
            ["modFiles"] = new JsonArray(),
        },
    };

    private sealed class Rig : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-pagetext-").FullName;
        int n;

        public string Saved(JsonObject doc, string name = "page.json")
        {
            var path = Path.Combine(Root, name);
            File.WriteAllText(path, doc.ToJsonString(Concord.Core.Steward.AuthorReading.Verify.Indented), new UTF8Encoding(false));
            return path;
        }

        public (int Exit, string Out, string Err, string Dir, JsonNode? Doc) RunPage(string[]? args = null, string? output = null)
        {
            n++;
            var dir = output ?? Path.Combine(Root, $"out-{n}");
            var (exit, o, e) = AuthorCli(["prepare", "--mod", "9001", "--out", dir, .. args ?? []]);
            var pages = Path.Combine(dir, "pages.json");
            return (exit, o, e, dir, File.Exists(pages) ? JsonNode.Parse(File.ReadAllBytes(pages)) : null);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string S(JsonNode? n) => n?.GetValue<string>() ?? "";
    private static string Hex(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    [Test]
    public static void LongUnicodePageKeepsEveryCleanCharacterOnceAndStablePassages()
    {
        using var r = new Rig();
        var paragraphs = Enumerable.Range(0, 900).Select(n => $"Paragraph {n:D4}: Città 東京 \U0001F98E remains in the full page.").ToList();
        var expected = "Heading\n" + string.Join("\n\n", paragraphs) + "\n\n• First & final item";
        var raw = "<h1>Heading</h1>" + string.Join("\n\n", paragraphs) + "\n[list][*]First &amp; final item[/list]";
        var path = r.Saved(RawPage(description: raw));
        var digest = Hex(File.ReadAllBytes(path));
        JsonArray? first = null;
        for (var i = 0; i < 2; i++)
        {
            var (exit, o, e, dir, doc) = r.RunPage(["--page", path]);
            Assert.Equal(0, exit, "prepare: " + o + e);
            var p = doc!["pages"]![0]!;
            Assert.Equal("not-read", S(doc["readingStatus"]), "not read");
            Assert.Equal(expected, S(p["text"]), "the cleaned text");
            Assert.True(CpLength(S(p["text"])) > 30000, "a long page is not cut");
            Assert.Equal(Hex(Encoding.UTF8.GetBytes(expected)), Hex(File.ReadAllBytes(Path.Combine(dir, S(p["textFile"])))), "description file = text, no BOM");
            Assert.Equal(Hex(Encoding.UTF8.GetBytes(expected)), S(p["textSha256"]), "text hash");
            Assert.Equal(digest, S(p["source"]!["sha256"]), "source hash");
            var passages = (JsonArray)p["passages"]!;
            Assert.Equal(expected, string.Concat(passages.Select(x => S(x!["text"]))), "passages concatenate to the text");
            var end = 0;
            foreach (var passage in passages)
            {
                Assert.Equal(end, passage!["start"]!.GetValue<int>(), "contiguous");
                Assert.Equal(S(passage["text"]), Cp(expected, passage["start"]!.GetValue<int>(), passage["end"]!.GetValue<int>()), "code-point span");
                end = passage["end"]!.GetValue<int>();
            }
            Assert.Equal(CpLength(expected), end, "covers the whole text");
            if (first is not null) Assert.True(JsonNode.DeepEquals(first, passages), "stable passages");
            first = (JsonArray)passages.DeepClone();
        }
        Assert.Equal(digest, Hex(File.ReadAllBytes(path)), "the saved page is not touched");
    }

    [Test]
    public static void NeighbourPagesKeepTheirOwnIdentity()
    {
        using var r = new Rig();
        var a = r.Saved(RawPage(description: "Target text."), "a.json");
        var b = r.Saved(RawPage(9002, "Neighbour text."), "b.json");
        var (exit, _, e, _, doc) = r.RunPage(["--page", a, "--with", "9002", "--page", $"9002={b}"]);
        Assert.Equal(0, exit, e);
        var pages = (JsonArray)doc!["pages"]!;
        Assert.Equal("9001,9002", string.Join(",", pages.Select(p => p!["pageId"]!.GetValue<int>())), "ids");
        Assert.Equal("Target text.|Neighbour text.", string.Join("|", pages.Select(p => S(p!["text"]))), "texts");
        Assert.Null(doc["profileFacts"], "no facts");
    }

    [Test]
    public static void BracketedAuthorWordsSurviveKnownBbcodeCleanup()
    {
        using var r = new Rig();
        const string raw = "[b][ESL][/b] [SSE] [Optional] [REQUIRED] [custom=leave] [color=red]version[/color]";
        var (exit, _, e, _, doc) = r.RunPage(["--page", r.Saved(RawPage(description: raw))]);
        Assert.Equal(0, exit, e);
        Assert.Equal("[ESL] [SSE] [Optional] [REQUIRED] [custom=leave] version", S(doc!["pages"]![0]!["text"]), "author words kept");
    }

    [Test]
    public static void LiteralBackslashesSurviveArchiveJsonDecoding()
    {
        using var r = new Rig();
        const string raw = @"Copy Data\textures\nordic and Data\rough\new; literal \n and \t are author text.";
        var (exit, _, e, _, doc) = r.RunPage(["--page", r.Saved(RawPage(description: raw))]);
        Assert.Equal(0, exit, e);
        Assert.Equal(raw, S(doc!["pages"]![0]!["text"]), "backslashes kept");
    }

    [Test]
    public static void MissingPageIsExplicitAndNoReadingIsClaimed()
    {
        using var r = new Rig();
        var (exit, _, e, _, doc) = r.RunPage();
        Assert.Equal(2, exit, e);
        Assert.Equal("unavailable", S(doc!["pages"]![0]!["status"]), "unavailable");
        Assert.Equal("not-read", S(doc["readingStatus"]), "not read");
        Assert.False(((JsonObject)doc).ContainsKey("rules"), "no rules");
    }

    [Test]
    public static void WrongIdentityIncompleteShapeAndBadDateAreRefused()
    {
        using var r = new Rig();
        foreach (var change in new Action<JsonObject>[]
                 {
                     d => d["modId"] = 7,
                     d => ((JsonObject)d["data"]!["mod"]!).Remove("description"),
                     d => d["readDate"] = "invalid",
                 })
        {
            var doc = RawPage();
            change(doc);
            var (exit, _, e, _, saved) = r.RunPage(["--page", r.Saved(doc)]);
            Assert.Equal(2, exit, e);
            Assert.Equal("unavailable", S(saved!["pages"]![0]!["status"]), "unavailable");
            Assert.True(S(saved["pages"]![0]!["reason"]).Length > 0, "a reason");
        }
    }

    [Test]
    public static void ProfileFactsUseEnabledModsAndActivePluginsOnly()
    {
        using var r = new Rig();
        var instance = Path.Combine(r.Root, "instance");
        var profile = Path.Combine(instance, "profiles", "P");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(instance, "ModOrganizer.ini"), "[General]\nselected_profile=@ByteArray(P)\n");
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+SyntheticMod\n-DisabledMod\n");
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), "Active.esp\nOptional.esp\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Active.esp\nOptional.esp\n");
        var mod = Path.Combine(instance, "mods", "SyntheticMod");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "meta.ini"), "[General]\nmodid=9001\nversion=1.0\n[installedFiles]\n1\\fileid=123\n");
        foreach (var name in new[] { "Active.esp", "Optional.esp" })
            File.WriteAllBytes(Path.Combine(mod, name), "metadata-only: no plugin record is read"u8.ToArray());
        var game = Path.Combine(r.Root, "game");
        Directory.CreateDirectory(Path.Combine(game, "Data"));
        var (exit, _, e, dir, doc) = r.RunPage(["--page", r.Saved(RawPage()), "--instance", instance, "--profile", "P", "--game", game]);
        Assert.Equal(0, exit, e);
        var facts = JsonNode.Parse(File.ReadAllBytes(Path.Combine(dir, S(doc!["profileFacts"]))))!;
        Assert.True(facts["complete"]!.GetValue<bool>(), "complete: " + facts["warnings"]!.ToJsonString());
        Assert.Equal("{\"names\":[\"meta.ini\"],\"extensions\":[\".esp\",\".esm\",\".esl\"]}", facts["directoryFilter"]!.ToJsonString(), "filter");
        Assert.Equal("Active.esp", string.Join(",", ((JsonArray)facts["activePlugins"]!).Select(x => S(x!["name"]))), "active plugins");
        Assert.Equal("Active.esp", string.Join(",", ((JsonArray)facts["mods"]![0]!["activePlugins"]!).Select(x => S(x))), "the mod's active plugins");
        Assert.Equal(9001, facts["mods"]![0]!["nexusId"]!.GetValue<int>(), "nexus id");
        Assert.Equal("123", string.Join(",", ((JsonArray)facts["mods"]![0]!["installedFileIds"]!).Select(x => x!.ToJsonString())), "file ids");
        var directory = ((JsonArray)facts["directories"]!).First(d => Path.GetFullPath(S(d!["path"])) == Path.GetFullPath(mod))!;
        Assert.Equal("Active.esp,Optional.esp,meta.ini", string.Join(",", ((JsonArray)directory["files"]!).Select(x => S(x)).Order(StringComparer.Ordinal)), "listing");
        foreach (var entry in (JsonArray)facts["inputs"]!)
            if (entry!["sha256"] is { } sha)
                Assert.Equal(Hex(File.ReadAllBytes(S(entry["path"]))), S(sha), "input hash " + S(entry["path"]));
    }

    [Test]
    public static void ExistingEvidenceAndReadonlyCatalogueAreNotOutputDestinations()
    {
        using var r = new Rig();
        var path = r.Saved(RawPage());
        var (exit, _, e, dir, _) = r.RunPage(["--page", path]);
        Assert.Equal(0, exit, e);
        var before = File.ReadAllBytes(Path.Combine(dir, "pages.json"));
        (exit, _, _, _, _) = r.RunPage(["--page", path], dir);
        Assert.Equal(2, exit, "a used evidence folder is refused");
        Assert.True(before.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, "pages.json"))), "pages.json untouched");
        var catalog = Path.Combine(r.Root, "catalog");
        (exit, _, _, _, _) = r.RunPage(["--page", path, "--catalog", catalog], Path.Combine(catalog, "bad-output"));
        Assert.Equal(2, exit, "an output inside the catalogue is refused");
        Assert.False(Directory.Exists(catalog), "the catalogue is not created");
    }

    /// <summary>SkySteward's fixtures.plugin(): a minimal TES4 header (HEDR, CNAM, MAST/DATA per master).</summary>
    internal static byte[] Plugin(params string[] masters)
    {
        var body = new List<byte>();
        void Sub(string type, byte[] data)
        {
            body.AddRange(Encoding.ASCII.GetBytes(type));
            body.AddRange(BitConverter.GetBytes((ushort)data.Length));
            body.AddRange(data);
        }
        Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(0x800u)]);
        Sub("CNAM", Encoding.ASCII.GetBytes("fixture\0"));
        foreach (var m in masters)
        {
            Sub("MAST", Encoding.ASCII.GetBytes(m + "\0"));
            Sub("DATA", new byte[8]);
        }
        var head = new List<byte>(Encoding.ASCII.GetBytes("TES4"));
        head.AddRange(BitConverter.GetBytes(body.Count));
        head.AddRange(new byte[16]);
        return [.. head, .. body];
    }

    /// <summary>New (Concord): profile facts carry each active plugin's masters from its header, and null, never a guess,
    /// for a header that is cut short or whose subrecord runs past it (SkySteward's SkyWright reader; Grok p337 note 3).</summary>
    [Test]
    public static void ProfileFactsReadMastersAndMakeNoClaimForADamagedHeader()
    {
        using var r = new Rig();
        var instance = Path.Combine(r.Root, "instance");
        var profile = Path.Combine(instance, "profiles", "P");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(instance, "ModOrganizer.ini"), "[General]\nselected_profile=@ByteArray(P)\n");
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Patch\n");
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), "Good.esp\nCut.esp\nDamaged.esp\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Good.esp\n*Cut.esp\n*Damaged.esp\n");
        var mod = Path.Combine(instance, "mods", "Patch");
        Directory.CreateDirectory(mod);
        var good = Plugin("Skyrim.esm", "Alpha.esp");
        File.WriteAllBytes(Path.Combine(mod, "Good.esp"), good);
        File.WriteAllBytes(Path.Combine(mod, "Cut.esp"), good[..(good.Length - 5)]);
        var damaged = (byte[])good.Clone();
        damaged[24 + 4] = 0xFF;                                        // HEDR claims 255 bytes: runs past the header
        File.WriteAllBytes(Path.Combine(mod, "Damaged.esp"), damaged);
        var dir = Path.Combine(r.Root, "facts");
        var (exit, o, e) = AuthorCli("facts", "--instance", instance, "--profile", "P", "--game", Path.Combine(r.Root, "game"), "--out", dir);
        Assert.Equal(0, exit, "facts: " + o + e);
        var plugins = (JsonArray)JsonNode.Parse(File.ReadAllBytes(Path.Combine(dir, "profile-facts.json")))!["activePlugins"]!;
        Assert.Equal("[\"Skyrim.esm\",\"Alpha.esp\"]", plugins[0]!["masters"]!.ToJsonString(), "masters of a whole header");
        Assert.Null(plugins[1]!["masters"], "a header cut short makes no claim");
        Assert.Null(plugins[2]!["masters"], "a subrecord past the header makes no claim");
    }

    /// <summary>SkySteward's FetchThenPrepareTests: a page the catalogue fetched is readable by preparation straight from the
    /// catalogue, the raw envelope's readAt and the snapshot's fetchedAt one instant digit for digit (a clock off the
    /// second boundary).</summary>
    [Test]
    public static void AFetchedPageIsPreparedFromTheCatalogueItWasStoredIn()
    {
        using var r = new Rig();
        const int mod = 900300;
        var fake = new FakeNexus();
        fake.Pages[mod] = NexusContentsFixtures.PageData(mod, "Fetched Page",
            [new NexusContentsFixtures.FileRow(7001, "Fetched Page", "MAIN", 1_700_000_000)]);
        ((JsonObject)fake.Pages[mod]["mod"]!)["description"] = "Load [b]Fetched.esp[/b] after Other.esp.";
        var now = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero).AddTicks(3_339_496);
        var store = Path.Combine(r.Root, "store");
        using (var cat = new NexusCatalog(new NexusCatalogOptions
               {
                   Dir = store, Clock = () => now, Source = new LiveSource(new HttpClient(fake), TimeSpan.Zero),
                   Delay = (_, _) => Task.CompletedTask, Backoff = Array.Empty<TimeSpan>(),
               }))
        {
            var page = cat.GetPageAsync(mod, RefreshMode.Force, CancellationToken.None, 1).GetAwaiter().GetResult();
            Assert.Equal("fetch", page.ServedFrom, "fetched");
            Assert.Equal(now, page.Snapshot!.FetchedAt, "fetchedAt");
        }
        var origin = File.ReadAllText(Path.Combine(store, "pages", mod.ToString(), "origin.txt")).Trim();
        var raw = JsonNode.Parse(File.ReadAllText(Path.Combine(store, "pages", mod.ToString(), "raw", origin)))!;
        Assert.Equal(now, DateTimeOffset.Parse(S(raw["readAt"])), "readAt = fetchedAt");

        var output = Path.Combine(r.Root, "prepared");
        var (exit, o, e) = AuthorCli("prepare", "--mod", mod.ToString(), "--store", store, "--out", output);
        Assert.Equal(0, exit, "prepare: " + o + e);
        var prepared = JsonNode.Parse(File.ReadAllText(Path.Combine(output, "pages.json")))!["pages"]![0]!;
        Assert.Equal("available", S(prepared["status"]), "available");
        Assert.Equal("named-catalogue", S(prepared["source"]!["kind"]), "from the catalogue");
        Assert.Equal("Load Fetched.esp after Other.esp.", S(prepared["text"]), "cleaned");
    }
}
