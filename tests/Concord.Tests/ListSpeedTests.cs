using Concord.Core.Extract;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Speed on a 4,000-mod list (18 Dec): extract takes a cached mod's counts from cache\extract-counts.json, menus
/// reads only the catalogs' menus, and lookup-only commands leave file-hashes.json alone when nothing was hashed.</summary>
public static class ListSpeedTests
{
    [Test]
    public static void Extract_counts_a_cached_mod_without_reading_its_catalog()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        var first = File.ReadAllText(sb.State("extract-summary.json"));
        var counts = Json.Read<Dictionary<string, CatalogCounts>>(Path.Combine(ws.CacheDir, "extract-counts.json"))!;
        Assert.True(counts.ContainsKey("Config Mod"), "the counts file names every extracted mod");
        Assert.Equal(1, counts["Config Mod"].Configs, "Config Mod ships one config file");

        // the catalog is not counted again: one without its config file would count 0
        var catalog = Directory.GetFiles(Path.Combine(ws.CatalogDir, "Config Mod"), "*.json").Single(f => !f.EndsWith(".features.json"));
        var good = File.ReadAllText(catalog);
        var emptied = Json.Read<ModCatalog>(catalog)!;
        emptied.Configs = [];
        Json.Write(catalog, emptied);
        var (code, text) = sb.Run("extract");
        Assert.Equal(0, code, "extract with the counts cache: " + text.Trim());
        Assert.Contains("0 extracted", text, "every mod cached");
        Assert.Equal(Strip(first), Strip(File.ReadAllText(sb.State("extract-summary.json"))), "same summary from the counts cache");

        // a counts row of another fingerprint is not used: the catalog is read again
        File.WriteAllText(catalog, good);
        counts["Config Mod"] = counts["Config Mod"] with { Fingerprint = "other", Configs = 99 };
        Json.Write(Path.Combine(ws.CacheDir, "extract-counts.json"), counts);
        (code, text) = sb.Run("extract");
        Assert.Equal(0, code, "extract with a stale counts row: " + text.Trim());
        Assert.Equal(Strip(first), Strip(File.ReadAllText(sb.State("extract-summary.json"))), "the stale row is not counted");
        Assert.Equal(1, Json.Read<Dictionary<string, CatalogCounts>>(Path.Combine(ws.CacheDir, "extract-counts.json"))!["Config Mod"].Configs,
            "the row is written again from the catalog");
    }

    [Test]
    public static void Light_catalogs_keep_configs_only_for_mapped_mods()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        var inst = new Concord.Core.Mo2.Instance(sb.Root);
        var log = new RunLog { Quiet = true };
        Assert.Equal(0, Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false, lightCatalogs: true).Catalogs["Config Mod"].Configs.Count,
            "no feature map: the configs are skipped");
        Assert.Equal(1, Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false).Catalogs["Config Mod"].Configs.Count,
            "the full read keeps them");
        // any feature map in the mod's folder (current or older) needs its configs (FeatureMap.Basis)
        File.WriteAllText(Path.Combine(ws.CatalogDir, "Config Mod", "old.features.json"), "{}");
        Assert.Equal(1, Concord.Core.Map.MapContext.Load(ws, inst, log, needsRecords: false, lightCatalogs: true).Catalogs["Config Mod"].Configs.Count,
            "a mapped mod is read in full");
    }

    [Test]
    public static void ReadOnly_fills_the_named_property_and_skips_the_rest()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-").FullName;
        try
        {
            var file = Path.Combine(dir, "c.json");
            var cat = new ModCatalog
            {
                Mod = "M", Fingerprint = "f",
                Configs = [new ConfigFileInfo("a.ini", "ini", 1, true, null, 1, [new ConfigKey("S.k", "1")], null)],
                McmMenus = [new McmMenu { Source = "skyui", Script = "M_MCM" }],
            };
            Json.Write(file, cat);
            var only = Json.ReadOnly<ModCatalog>(file, nameof(ModCatalog.McmMenus))!;
            Assert.Equal("M_MCM", only.McmMenus.Single().Script, "menus read");
            Assert.Equal(0, only.Configs.Count, "configs skipped");
            Assert.Equal("", only.Mod, "other properties skipped");
            Assert.Equal(1, Json.Read<ModCatalog>(file)!.Configs.Count, "the full read is unchanged");
            Assert.Null(Json.ReadOnly<ModCatalog>(Path.Combine(dir, "none.json"), nameof(ModCatalog.McmMenus)), "a missing file");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Hash_cache_is_not_rewritten_when_nothing_was_hashed()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        var file = Path.Combine(ws.CacheDir, "file-hashes.json");
        var ini = Path.Combine(sb.Root, "mods", "Config Mod", "SKSE", "Plugins", "ConfigMod.ini");
        var h = HashCache.Load(ws);
        h.Get(ini, new FileInfo(ini).Length, File.GetLastWriteTimeUtc(ini).Ticks);
        h.SaveIfChanged();
        var written = File.GetLastWriteTimeUtc(file);

        Thread.Sleep(20);
        var again = HashCache.Load(ws);
        again.Get(ini, new FileInfo(ini).Length, File.GetLastWriteTimeUtc(ini).Ticks);
        again.SaveIfChanged();
        Assert.Equal(written, File.GetLastWriteTimeUtc(file), "a run that only looked hashes up leaves the file alone");

        File.AppendAllText(ini, "x=1\n");
        var changed = HashCache.Load(ws);
        changed.Get(ini, new FileInfo(ini).Length, File.GetLastWriteTimeUtc(ini).Ticks);
        changed.SaveIfChanged();
        Assert.True(File.GetLastWriteTimeUtc(file) > written, "a run that hashed a file saves");
    }

    [Test]
    public static void A_page_Nexus_does_not_know_is_an_answer_not_a_failure()
    {
        const string err = "houseCARL housecarl_nexus_graphql failed: error: Nexus Mods query error: Mod not found";
        Assert.Equal(err, Concord.Core.Deps.NexusFacts.Answer(() => throw new InvalidOperationException(err)),
            "the error text is the answer: Query splits it and asks again");
        Assert.Equal("{}", Concord.Core.Deps.NexusFacts.Answer(() => "{}"), "a normal answer");
        var threw = false;
        try { Concord.Core.Deps.NexusFacts.Answer(() => throw new InvalidOperationException("houseCARL housecarl_nexus_graphql failed: no key")); }
        catch (InvalidOperationException) { threw = true; }
        Assert.True(threw, "any other failure still stops the refresh");
    }

    /// <summary>The summary without its cached / extracted split (which run did the work).</summary>
    private static string Strip(string summary) =>
        System.Text.RegularExpressions.Regex.Replace(summary, "\"(extracted|cached)\": \\d+", "");
}
