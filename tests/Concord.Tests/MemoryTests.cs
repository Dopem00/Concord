using System.Text;
using System.Text.Json;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Memory on a big list (22 Dec): config keys are kept packed and job texts are scanned in batches. What comes
/// out is the same as with plain lists.</summary>
public static class MemoryTests
{
    private static readonly List<ConfigKey> Mixed =
    [
        new("General.fRate", "1.0", "how often"), new("General.fRateMax", "2"), new("General.fRate", ""), new("", "no name"),
        new("Ünïcode.日本", "şğı 😀 \"quoted\" \\ back\tslash", "help\nwith a second line"), new("a", null!), new("a", null!, ""),
        new(new string('k', 700), new string('v', 70_000), new string('h', 300)), new(new string('k', 700) + ".x", "<b>&'+"),
    ];

    private static ConfigFileInfo With(ConfigKeys? keys) => new("a.ini", "ini", 1, true, null, keys?.Count ?? 0, keys, null);

    [Test]
    public static void Packed_keys_come_back_the_same()
    {
        ConfigKeys packed = Mixed;
        Assert.Equal(Mixed.Count, packed.Count, "the count");
        Assert.True(packed.SequenceEqual(Mixed), "every key, value and help, in order");
        Assert.True(packed.SequenceEqual(Mixed), "a second walk gives the same");
        // a walk left early, then two at once
        Assert.Equal(Mixed[0], packed.First(), "the first key");
        Assert.True(packed.Zip(packed).All(x => x.First == x.Second), "two walks side by side");
        ConfigKeys none = [];
        Assert.Equal(0, none.Count(), "an empty list");
        var lone = new List<ConfigKey> { new("half", "\ud83d") };
        ConfigKeys kept = lone;
        Assert.Equal("\ud83d", kept.Single().Value, "half a surrogate pair is kept as it is");
        ConfigKeys? missing = (List<ConfigKey>?)null;
        Assert.True(missing == null, "no list stays no list");
    }

    [Test]
    public static void Packed_keys_write_the_json_a_list_wrote()
    {
        ConfigKeys packed = Mixed;
        var asList = JsonSerializer.Serialize(Mixed, Json.Options);
        Assert.Equal(asList, JsonSerializer.Serialize(packed, Json.Options), "the same text");
        Assert.True(JsonSerializer.Deserialize<ConfigKeys>(asList, Json.Options)!.SequenceEqual(Mixed.Select(k => k with { })), "read back");
        // through a stream, in small pieces, inside a catalog
        using var sb = new Sandbox();
        var file = Path.Combine(sb.Ws, "one.json");
        var cat = new ModCatalog { Mod = "m", Configs = [With(packed), With(null), With([])] };
        Json.Write(file, cat);
        var back = Json.Read<ModCatalog>(file)!;
        Assert.True(back.Configs[0].Keys!.SequenceEqual(Mixed), "the catalog's keys");
        Assert.True(back.Configs[1].Keys == null, "a file not parsed has no keys");
        Assert.Equal(0, back.Configs[2].Keys!.Count, "a file with no keys");
        var bytes = File.ReadAllBytes(file);
        Json.Write(file, back);
        Assert.True(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "written again: the same bytes");
        // an unknown property is skipped, any order is read
        var odd = JsonSerializer.Deserialize<ConfigKeys>("""[{"value":"v","new":{"x":[1]},"key":"kı"}]""", Json.Options)!;
        Assert.Equal(new ConfigKey("kı", "v"), odd.Single(), "an unknown property");
    }

    [Test]
    public static void Packed_keys_are_small()
    {
        ConfigKeys packed = Enumerable.Range(0, 300).Select(i => new ConfigKey($"actors[{i}].outfit.armor_rating_multiplier", "1.0")).ToList();
        var field = typeof(ConfigKeys).GetField("_data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var size = ((byte[])field.GetValue(packed)!).Length;
        Assert.True(size < 300 * 12, $"300 keys in {size} bytes");
    }

    [Test]
    public static void The_job_scan_sees_every_batch_in_order()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        File.WriteAllText(sb.State("plugin-census.json"), "[]");
        var ctx = MapContext.Load(ws, new Concord.Core.Mo2.Instance(ws.Config.Instance), new RunLog { Quiet = true }, needsRecords: false);
        var keys = Enumerable.Range(0, 40_000).Select(i => new ConfigKey(i % 1000 == 7 ? $"Zebra{i}Rate" : $"Other{i}", "1")).ToList();
        ctx.Catalogs["Config Mod"].Configs = [new("big.ini", "ini", 1, true, null, keys.Count, keys, null)];
        List<JobRule> jobs = [new() { Id = "z", Name = "Z", Match = "zebra" }, new() { Id = "a", Name = "A", Match = "nothing_has_this" }];
        var r = JobScan.Run(ctx, jobs);
        Assert.Equal("z,a", string.Join(",", r.Select(x => x.Job)), "the jobs' order");
        var c = r[0].Candidates.Single();
        Assert.Equal(40, c.Hits["config key"], "hits of all five batches");
        Assert.Equal("big.ini: Zebra7Rate", c.Evidence[0], "the first evidence is the first text");
        Assert.Equal("big.ini: Zebra7007Rate", c.Evidence[7], "the eighth is the eighth");
        Assert.Equal(0, r[1].Candidates.Count, "no hit");
    }

    [Test]
    public static void The_script_store_lets_old_scripts_go_and_reads_them_again()
    {
        using var sb = new Sandbox();
        var dir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Config Mod", "Scripts")).FullName;
        foreach (var n in new[] { "one", "two", "three" }) File.Copy(Path.Combine(Fixtures.Dir, "ConcordTestGates.pex"), Path.Combine(dir, n + ".pex"));
        File.WriteAllText(Path.Combine(dir, "broken.pex"), "no script");
        var v = VirtualData.Build(new Profile(new Instance(sb.Root), "Test"), new RunLog { Quiet = true });
        var store = new ScriptStore(v, keep: 1);
        var one = First(store);
        store.Get("two");
        store.Get("three");
        GC.Collect();
        Assert.False(one.TryGetTarget(out _), "nobody uses the first one: it is let go");
        Assert.True(ReferenceEquals(store.Get("THREE"), store.Get("three")), "the last one is still there");
        Assert.Equal(Fixtures.Pex("ConcordTestGates").Calls.Count, store.Get("one")!.Calls.Count, "asked again: read again");
        Assert.True(store.Get("broken") == null && store.Get("nowhere") == null, "broken and missing scripts give nothing");
        Assert.Equal("nowhere", string.Join(",", store.Missing), "only the missing one counts as missing");
        Assert.Equal("broken", string.Join(",", store.Unreadable.Keys), "the broken one says so");

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference<Concord.Core.Formats.PexScript> First(ScriptStore s) => new(s.Get("one")!);
    }

    [Test]
    public static void Readers_fit_into_the_free_memory()
    {
        const long gb = 1L << 30;
        Assert.Equal(4, FreeMemory.Readers(4, 2 * gb, 2 * gb, 20 * gb), "room for all");
        Assert.Equal(3, FreeMemory.Readers(4, 2 * gb, 2 * gb, 9 * gb), "9 GB free: three");
        Assert.Equal(1, FreeMemory.Readers(4, 2 * gb, 2 * gb, gb), "never under one");
        Assert.Equal(4, FreeMemory.Readers(4, 2 * gb, 2 * gb, null), "not known: all");
        if (OperatingSystem.IsWindows()) Assert.True(FreeMemory.Now() > 0, "Windows says how much is free");
    }
}
