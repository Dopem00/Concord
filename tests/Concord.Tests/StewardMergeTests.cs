// Part of Concord. Checks where the SkySteward port lanes meet after their merge (stewardmerge1221): the catalogue lane's
// store read by the installation history, the WHAM lane's one discovery reader under patch search, the ToolFinder rows.
// The ported parts are from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward, at commit
// c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.Installs;
using Concord.Core.Steward.PatchSearch;
using Concord.Core.Steward.Wham;
using static Concord.Tests.NexusContentsFixtures;

namespace Concord.Tests;

public static class StewardMergeTests
{
    private static T Throws<T>(Action a) where T : Exception
    {
        try { a(); }
        catch (T e) { return e; }
        throw new AssertException($"expected {typeof(T).Name}");
    }

    private static (int Code, string Text) Run(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var sw = new StringWriter();
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private static string Scratch()
    {
        var d = Path.Combine(Path.GetTempPath(), "concord-steward-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Test]
    public static void A_page_the_catalogue_stored_settles_an_installs_version()
    {
        // Grok p339 note 1: the snapshot the catalogue lane writes is the one FromCatalogue reads
        var root = Scratch();
        try
        {
            var store = Path.Combine(root, "catalogue");
            using (var cat = new NexusCatalog(new NexusCatalogOptions { Dir = store }))
                cat.ImportFile(WritePageEnvelope(root, 9001, PageData(9001, "Alpha", [new FileRow(101, "Alpha Main", "MAIN", 1_700_000_000)]), "2026-03-05T10:00:00Z"));
            var hit = InstallLedger.FromCatalogue(9001, 101, store);
            Assert.True(hit != null, "the stored page is found");
            Assert.Equal(("1.0", "Alpha Main", "2026-03-05"), (hit!.Version, hit.FileName, hit.ReadDate), "version, file name, read date");
            Assert.Null(InstallLedger.FromCatalogue(9001, 999, store), "a file the stored page does not list");
            var saved = Environment.GetEnvironmentVariable("CONCORD_CATALOG_DIR");
            try
            {
                Environment.SetEnvironmentVariable("CONCORD_CATALOG_DIR", store);
                Assert.Equal(NexusCatalogLocation.Resolve(), InstallLedger.CatalogDir(), "one folder rule for both");
            }
            finally { Environment.SetEnvironmentVariable("CONCORD_CATALOG_DIR", saved); }
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Test]
    public static void Patch_search_reads_a_discovery_record_through_the_wham_reader()
    {
        // Grok p342 (1): one read_discovery after the merge; a repeated key is a refusal, not an unhandled exception
        var root = Scratch();
        try
        {
            var bad = Path.Combine(root, "dup.json");
            File.WriteAllText(bad, "{\"schemaVersion\":1,\"schemaVersion\":1,\"provider\":\"WHAM nexus-api-tool\",\"game\":\"skyrimspecialedition\"}");
            var e1 = Throws<InvalidDataException>(() => WhamDiscoveryRecord.Read(bad));
            Assert.Contains("not readable JSON", e1.Message, "patch search's reader");
            var e2 = Throws<WhamRefusal>(() => Wham.ReadDiscovery(bad));
            Assert.Equal(e1.Message, e2.Message, "the same sentence");
            var nested = Path.Combine(root, "dup2.json");
            File.WriteAllText(nested, "{\"schemaVersion\":1,\"provider\":\"WHAM nexus-api-tool\",\"game\":\"skyrimspecialedition\",\"query\":{\"command\":\"x\",\"command\":\"y\"}}");
            Assert.Contains("not readable JSON", Throws<InvalidDataException>(() => WhamDiscoveryRecord.Read(nested)).Message, "a repeated key deeper down");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Test]
    public static void The_tool_table_names_7z_and_wham_once_each()
    {
        var names = Concord.Core.Setup.ToolFinder.Known.Select(t => t.Name).ToList();
        Assert.Equal(1, names.Count(n => n == "7z"), "7z");
        Assert.Equal(1, names.Count(n => n == "wham"), "wham");
        var (_, help) = Run("help");
        Assert.Contains("patches wham", help, "help names wham");
        Assert.Contains("installs show", help, "help names installs");
        Assert.Contains("author prepare", help, "help names author");
    }
}
