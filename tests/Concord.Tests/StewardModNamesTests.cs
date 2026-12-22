// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_modnames.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python unittest to Concord's [Test]; the profile facts are written here as the document
// pagetext writes (pagetext is not ported in this lane), the catalogue is filled through concord catalog import, the
// CLI is concord catalog names; the meta.ini check runs Concord's own ModMeta reader; one more test reads the owners from
// an MO2 profile through Concord's Profile.

using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Steward.Catalog;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

/// <summary>Mod names from profile facts and the catalogue: declared, catalogue, folder fallback, and what stays unnamed.</summary>
public static class StewardModNamesTests
{
    private sealed class Rig : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-modnames-").FullName;
        public string Store => Path.Combine(Root, "catalogue");
        public JsonObject Facts;

        public Rig()
        {
            var env = WritePageEnvelope(Root, 9101, PageData(9101, "Alpha, the Page Name", []), "2026-03-05T10:00:00Z");
            var (exit, _, err) = Cli("--store", Store, "import", env, "--format", "json");
            Assert.Equal(0, exit, "import: " + err);
            var mods = Path.Combine(Root, "Instance", "mods");
            JsonObject Mod(string folder, int? id, bool known, params string[] plugins) => new()
            {
                ["folder"] = folder, ["path"] = Path.Combine(mods, folder), ["nexusId"] = id, ["metadataKnown"] = known,
                ["activePlugins"] = new JsonArray(plugins.Select(p => (JsonNode)p).ToArray()),
            };
            JsonObject Active(string name, string dir) => new() { ["name"] = name, ["path"] = Path.Combine(dir, name) };
            Facts = new JsonObject
            {
                ["schemaVersion"] = 1, ["complete"] = true, ["warnings"] = new JsonArray(),
                ["mods"] = new JsonArray(Mod("Alpha Folder", 9101, true, "Alpha.esp"), Mod("Beta Folder", 9102, true, "Beta.esp"),
                    Mod("No Id Folder", null, true, "Loose.esp"), Mod("No Meta Folder", null, false, "Bare.esp")),
                ["activePlugins"] = new JsonArray(Active("Game.esm", Path.Combine(Root, "game", "Data")),
                    Active("Alpha.esp", Path.Combine(mods, "Alpha Folder")), Active("Beta.esp", Path.Combine(mods, "Beta Folder")),
                    Active("Loose.esp", Path.Combine(mods, "No Id Folder")), Active("Bare.esp", Path.Combine(mods, "No Meta Folder"))),
            };
        }

        public (SortedDictionary<string, JsonObject> Names, JsonObject Doc) Resolve(IReadOnlyDictionary<string, string>? declared = null)
        {
            using var cat = new NexusCatalog(new NexusCatalogOptions { Dir = Store });
            return ModNames.Resolve(ModNames.FromFacts(Facts), cat, declared);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static (int Exit, string Out, string Err) Cli(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var exit = Concord.Cli.Program.RunCatalog(args, o, e);
        return (exit, o.ToString(), e.ToString());
    }

    [Test]
    public static void NamesComeFromTheCatalogueThenTheFolderWithTheReason()
    {
        using var rig = new Rig();
        var (names, doc) = rig.Resolve();
        Assert.Equal("Alpha, the Page Name|nexus-catalogue", $"{names["Alpha.esp"]["name"]}|{names["Alpha.esp"]["source"]}", "Alpha.esp");
        Assert.Equal("2026-03-05", names["Alpha.esp"]["catalogue"]?["readDate"]?.ToString(), "the page's read date");
        Assert.Equal("Beta Folder|mo2-folder", $"{names["Beta.esp"]["name"]}|{names["Beta.esp"]["source"]}", "Beta.esp");
        Assert.Contains("no page in the catalogue", names["Beta.esp"]["reason"]!.ToString(), "Beta reason");
        Assert.Contains("read offline", names["Beta.esp"]["reason"]!.ToString(), "Beta reason");
        Assert.Contains("names no Nexus mod id", names["Loose.esp"]["reason"]!.ToString(), "Loose reason");
        Assert.Contains("no readable meta.ini", names["Bare.esp"]["reason"]!.ToString(), "Bare reason");
        Assert.Equal("mod-names-v1", doc["schema"]!.ToString(), "schema");
        Assert.Equal(0, ((JsonArray)doc["fetches"]!).Count, "no fetches offline");
    }

    [Test]
    public static void APluginWithNoModFolderIsListedUnnamedNeverGuessed()
    {
        using var rig = new Rig();
        var (names, doc) = rig.Resolve();
        Assert.False(names.ContainsKey("Game.esm"), "Game.esm has no name");
        var unnamed = (JsonArray)doc["unnamed"]!;
        Assert.Equal("Game.esm", string.Join(",", unnamed.Select(u => u!["plugin"]!.ToString())), "unnamed");
        Assert.Contains("no mod name is given", unnamed[0]!["reason"]!.ToString(), "reason");
    }

    [Test]
    public static void ADeclaredNameWinsAndIsLabelled()
    {
        using var rig = new Rig();
        var (names, _) = rig.Resolve(new Dictionary<string, string> { ["Alpha.esp"] = "What the user calls it", ["Game.esm"] = "The base game" });
        Assert.Equal("""{"name":"What the user calls it","source":"declared"}""", names["Alpha.esp"].ToJsonString(), "Alpha.esp");
        Assert.Equal("declared", names["Game.esm"]["source"]!.ToString(), "Game.esm");
    }

    [Test]
    public static void AFilenameInTwoEnabledFoldersIsNamedForTheLoadedFileAndListsTheOther()
    {
        using var rig = new Rig();
        var beta = (JsonObject)((JsonArray)rig.Facts["mods"]!)[1]!;
        ((JsonArray)beta["activePlugins"]!).Add("Alpha.esp");   // Beta Folder holds an Alpha.esp too; Alpha Folder's loads
        var (names, _) = rig.Resolve();
        Assert.Equal("Alpha Folder", names["Alpha.esp"]["folder"]!.ToString(), "the loaded file's folder");
        Assert.Equal("""["Beta Folder"]""", names["Alpha.esp"]["alsoIn"]!.ToJsonString(), "alsoIn");
    }

    [Test]
    public static void IncompleteProfileFactsAreCarriedIntoTheNamesDocument()
    {
        using var rig = new Rig();
        rig.Facts["complete"] = false;
        rig.Facts["warnings"] = new JsonArray("metadata for enabled mod Beta Folder is unavailable");
        var (_, doc) = rig.Resolve();
        Assert.Equal(false, doc["profileComplete"]!.GetValue<bool>(), "profileComplete");
        Assert.Equal("""["metadata for enabled mod Beta Folder is unavailable"]""", doc["profileWarnings"]!.ToJsonString(), "warnings");
    }

    [Test]
    public static void CliWritesTheDocumentAndRefusesBadFactsOrAnExistingOutput()
    {
        using var rig = new Rig();
        var facts = Path.Combine(rig.Root, "profile-facts.json");
        File.WriteAllText(facts, rig.Facts.ToJsonString());
        var outFile = Path.Combine(rig.Root, "names.json");
        var done = Cli("--store", rig.Store, "names", "--facts", facts, "--out", outFile, "--declare", "Beta.esp=Declared Beta");
        Assert.Equal(0, done.Exit, "names: " + done.Err);
        var doc = JsonNode.Parse(File.ReadAllText(outFile))!;
        Assert.Equal("declared", doc["mods"]!["Beta.esp"]!["source"]!.ToString(), "Beta declared");
        Assert.Equal(ModNames.Sha(facts), doc["facts"]!["sha256"]!.ToString(), "facts sha256");
        Assert.Contains("1 from the Nexus catalogue", done.Out, "summary line");

        var again = Cli("--store", rig.Store, "names", "--facts", facts, "--out", outFile);
        Assert.Equal(2, again.Exit, "an existing --out");
        Assert.Contains("already exists", again.Err, "says so");

        var bad = Path.Combine(rig.Root, "bad.json");
        File.WriteAllText(bad, """{"schemaVersion": 2}""");
        var n2 = Path.Combine(rig.Root, "n2.json");
        var refused = Cli("--store", rig.Store, "names", "--facts", bad, "--out", n2);
        Assert.Equal(2, refused.Exit, "bad facts");
        Assert.False(File.Exists(n2), "nothing written for bad facts");
    }

    [Test]
    public static void MetaIniReaderTakesOnlyTheGeneralModId()
    {
        var dir = Directory.CreateTempSubdirectory("concord-modnames-meta-").FullName;
        try
        {
            var meta = Path.Combine(dir, "meta.ini");
            File.WriteAllText(meta, "[installedFiles]\n1\\modid=7\n[General]\nmodid=42\n");
            Assert.Equal("42", ModMeta.Read(dir).ModId, "General modid");
            File.WriteAllText(meta, "[General]\nmodid=0\n");
            Assert.Null(ModMeta.Read(dir).ModId, "modid 0");
            Assert.Null(ModMeta.Read(Path.Combine(dir, "absent")).ModId, "no meta.ini");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void OwnersComeFromAnMo2ProfileThroughConcordsReader()
    {
        var root = Directory.CreateTempSubdirectory("concord-modnames-mo2-").FullName;
        try
        {
            void Write(string rel, string text)
            {
                var f = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllText(f, text);
            }
            var game = Path.Combine(root, "game");
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            Write("ModOrganizer.ini", $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=P\n");
            // modlist.txt: top line = highest priority
            Write("profiles/P/modlist.txt", "+Beta Folder\n+Alpha Folder\n-Off Folder\n");
            Write("profiles/P/plugins.txt", "*Alpha.esp\n*Beta.esp\n*Game.esm\n");
            Write("mods/Alpha Folder/Alpha.esp", "a");
            Write("mods/Alpha Folder/meta.ini", "[General]\nmodid=9101\n");
            Write("mods/Beta Folder/Beta.esp", "b");
            Write("mods/Beta Folder/Alpha.esp", "a, the winning copy");
            Write("mods/Off Folder/Beta.esp", "off");
            var input = ModNames.FromProfile(new Profile(new Instance(root), "P"));
            var (winning, also) = ModNames.PluginFolders(input);
            Assert.Equal("Beta Folder", winning["Alpha.esp"].Name, "the higher-priority folder's Alpha.esp loads");
            Assert.Equal("Alpha Folder", string.Join(",", also["Alpha.esp"]), "the other holder");
            Assert.Equal("Beta Folder", winning["Beta.esp"].Name, "a disabled folder never owns a plugin");
            Assert.False(winning.ContainsKey("Game.esm"), "no folder holds Game.esm");
            Assert.Equal(9101, input.Folders.Single(f => f.Name == "Alpha Folder").NexusId, "meta.ini id");
            Assert.False(input.Folders.Single(f => f.Name == "Beta Folder").MetadataKnown, "no meta.ini");
        }
        finally { Directory.Delete(root, true); }
    }
}
