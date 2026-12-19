using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Deep speed round (18 Dec): houseCARL's check runs as contiguous plugin chunks on a few processes at once and is
/// joined into the file one whole sweep writes; a call refused because a plugin changed on disk is asked again.</summary>
public static class SweepSpeedTests
{
    [Test]
    public static void Chunks_are_contiguous_and_balanced_by_weight()
    {
        var plugins = Enumerable.Range(0, 10).Select(i => $"p{i}.esp").ToList();
        var chunks = HcCheck.Chunks(plugins, p => p == "p0.esp" ? 90 : 10, 3);
        Assert.Equal(string.Join(",", plugins), string.Join(",", chunks.SelectMany(c => c)), "every plugin once, in list order");
        Assert.Equal("p0.esp", string.Join(",", chunks[0]), "the heavy plugin alone in its chunk");
        Assert.True(chunks.Count <= 3, "no more chunks than asked");
        Assert.Equal(0, HcCheck.Chunks([], null, 3).Count, "no plugins, no chunks");
        Assert.Equal(1, HcCheck.Chunks(plugins, null, 1).Count, "one chunk");
    }

    [Test]
    public static void Join_gives_the_rows_of_one_whole_sweep()
    {
        var dir = Directory.CreateTempSubdirectory("concord-join").FullName;
        try
        {
            string Row(string family, string cls, string plugin, string? script = null) =>
                new JsonObject { ["family"] = family, ["class"] = cls, ["plugin"] = plugin, ["script"] = script }.ToJsonString();
            string Part(string name, int total, string epoch, params string[] rows)
            {
                var f = Path.Combine(dir, name);
                File.WriteAllLines(f, rows.Prepend(new JsonObject
                {
                    ["housecarl_artifact"] = true, ["total"] = total, ["row_count"] = rows.Length, ["epoch"] = epoch,
                    ["notes"] = new JsonArray("same note"),
                }.ToJsonString()));
                return f;
            }
            var a = Part("a.jsonl", 3, "e1", Row("errors", "dangling", "A.esp"), Row("scripts", "unbound_object", "A.esp", "S"),
                Row("scripts", "unverifiable", "A.esp", "Missing"));
            // houseCARL would not list the second 'Missing' note in one sweep: it counts it in the total only
            var b = Part("b.jsonl", 3, "e1", Row("errors", "dangling", "B.esp"), Row("scripts", "unverifiable", "B.esp", "Missing"),
                Row("scripts", "unbound_scalar", "B.esp", "T"));
            var whole = Part("w.jsonl", 1, "e1", Row("facegen", "split_bake", "A.esp"));
            var file = Path.Combine(dir, "out.jsonl");
            HcCheck.Join([a, b], whole, file);
            var lines = File.ReadAllLines(file);
            var m = JsonNode.Parse(lines[0])!;
            Assert.Equal(7, m["total"]!.GetValue<int>(), "totals summed");
            Assert.Equal(6, m["row_count"]!.GetValue<int>(), "rows written");
            Assert.Equal(1, m["notes"]!.AsArray().Count, "a note every part gives once");
            var order = lines.Skip(1).Select(l => JsonNode.Parse(l)!).Select(n => $"{n["family"]}:{n["plugin"]}:{n["class"]}").ToList();
            Assert.Equal("errors:A.esp:dangling|errors:B.esp:dangling|scripts:A.esp:unbound_object|scripts:A.esp:unverifiable|" +
                         "scripts:B.esp:unbound_scalar|facegen:A.esp:split_bake", string.Join("|", order),
                "family by family, chunk by chunk; a script's second unverifiable note dropped; the whole-list part last");
            var (_, findings) = HcCheck.Parse(lines);
            Assert.Equal(6, findings.Count, "the joined file parses like houseCARL's");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Small_files_hash_as_before()
    {
        // the pooled whole-file read gives the same hash as the stream read (fingerprints and catalogs key on it)
        var dir = Directory.CreateTempSubdirectory("concord-hash").FullName;
        try
        {
            var rnd = new Random(7);
            foreach (var size in new[] { 0, 1, 4095, 65536, (1 << 20) - 1, 1 << 20, (1 << 20) + 1, 3 << 20 })
            {
                var data = new byte[size];
                rnd.NextBytes(data);
                var f = Path.Combine(dir, $"f{size}.pex");
                File.WriteAllBytes(f, data);
                var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data))[..32];
                Assert.Equal(expected, Concord.Core.Util.Hashing.File(f, size), $"{size} bytes");
            }
            // a file that grew after it was listed: hashed whole, as the stream read did
            var grown = Path.Combine(dir, "grown.pex");
            File.WriteAllBytes(grown, new byte[5000]);
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new byte[5000]))[..32],
                Concord.Core.Util.Hashing.File(grown, 100), "the listed size was smaller than the file");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_call_refused_for_a_plugin_changed_on_disk_is_asked_again()
    {
        Assert.True(HouseCarlClient.ChangedOnDisk("error: 'MissivesForTheBadGuys.esp' changed on disk during this call, after houseCARL " +
            "indexed it, so the answer would mix two states of the load order; nothing was answered or written. Rerun the call."),
            "houseCARL's refusal (18 Dec, verbatim)");
        Assert.False(HouseCarlClient.ChangedOnDisk("error: unknown field 'Foo'"), "another error is not asked again");
        Assert.True(HouseCarlClient.ChangedOnDiskRetries >= 1, "asked again at least once");
    }

    [Test]
    public static void A_plugin_key_changes_with_the_plugin_or_a_master_not_with_a_sibling()
    {
        var masters = new Dictionary<string, IReadOnlyList<string>>
        {
            ["Skyrim.esm"] = [], ["M.esm"] = ["Skyrim.esm"], ["A.esp"] = ["M.esm"], ["B.esp"] = ["Skyrim.esm"], ["C.esp"] = ["Gone.esm"],
        };
        var hash = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["Skyrim.esm"] = "s", ["M.esm"] = "m1", ["A.esp"] = "a", ["B.esp"] = "b", ["C.esp"] = "c" };
        Func<string, string?> Keys(string hc = "2.0.5") => HcCheck.PluginKeys(masters.Select(kv => (kv.Key, kv.Value)), p => hash.GetValueOrDefault(p), hc);
        var before = Keys();
        var (a, b, c) = (before("A.esp"), before("B.esp"), before("C.esp"));
        Assert.Equal(a, Keys()("a.esp"), "the same inputs, the same key (names in any case)");
        hash["M.esm"] = "m2";
        Assert.True(Keys()("A.esp") != a, "a changed master changes the key");
        Assert.Equal(b, Keys()("B.esp"), "a plugin that does not need it keeps its key");
        hash["Skyrim.esm"] = "s2";
        Assert.True(Keys()("B.esp") != b, "a master's master counts too");
        Assert.True(Keys("2.0.6")("C.esp") != c, "another houseCARL release changes every key");
        hash["C.esp"] = null;
        Assert.True(Keys()("C.esp") == null, "no loose file: no key, always swept");
    }

    [Test]
    public static void Reused_plugins_join_into_the_rows_of_one_whole_sweep()
    {
        string Row(string family, string cls, string plugin, string? script = null) =>
            new JsonObject { ["family"] = family, ["class"] = cls, ["plugin"] = plugin, ["script"] = script }.ToJsonString();
        const string manifest = """{"housecarl_artifact":1,"tool":"housecarl_check","total":6,"row_count":6,"epoch":"e1"}""";
        List<string> plugins = ["A.esp", "B.esp", "C.esp"];
        List<string> perPlugin = ["errors", "scripts"];
        var keys = new Dictionary<string, string?> { ["A.esp"] = "ka", ["B.esp"] = "kb", ["C.esp"] = "kc" };
        string[] whole =
        [
            manifest, Row("errors", "dangling", "A.esp"), Row("errors", "dangling", "C.esp"), Row("scripts", "unbound_object", "A.esp", "S"),
            Row("scripts", "unverifiable", "A.esp", "Missing"), Row("scripts", "unbound_scalar", "C.esp", "T"), Row("facegen", "split_bake", "A.esp"),
        ];
        var store = HcCheck.Remember(null, whole, plugins, keys, perPlugin);
        Assert.Equal(0, store.Plugins["b.esp"].Rows.Count, "a plugin with nothing found is stored empty");
        Assert.Equal(3, store.Plugins["a.esp"].Rows.Count, "facegen rows are not kept per plugin");
        // B changed: swept alone, houseCARL lists the 'Missing' note again for it (one sweep would not)
        keys["B.esp"] = "kb2";
        store = HcCheck.Remember(store, [manifest, Row("errors", "dangling", "B.esp"), Row("scripts", "unverifiable", "B.esp", "Missing")], ["B.esp"], keys, perPlugin);
        var file = HcCheck.Assemble(store, plugins, perPlugin, manifest, [manifest, Row("facegen", "split_bake", "A.esp")]);
        var order = file.Skip(1).Select(l => JsonNode.Parse(l)!).Select(n => $"{n["family"]}:{n["plugin"]}:{n["class"]}").ToList();
        Assert.Equal("errors:A.esp:dangling|errors:B.esp:dangling|errors:C.esp:dangling|scripts:A.esp:unbound_object|scripts:A.esp:unverifiable|" +
                     "scripts:C.esp:unbound_scalar|facegen:A.esp:split_bake", string.Join("|", order),
            "family by family in list order; the changed plugin's rows in its place; a repeated note once; facegen from the whole-list call last");
        var m = JsonNode.Parse(file[0])!;
        Assert.Equal(7, m["total"]!.GetValue<int>(), "total = the rows written");
        Assert.True(m["parts"]!.GetValue<int>() >= 2, "marked as parts, so Read settles houseCARL's per-process spellings");
        var r = HcCheck.Read(file, plugins.ToDictionary(p => p, p => "Mod " + p), null, null, true);
        Assert.Equal((3, 2), HcCheck.Counts(r.Rows), "the joined file reads like houseCARL's");
        var dir = Directory.CreateTempSubdirectory("concord-store").FullName;
        try
        {
            var f = Path.Combine(dir, "store.json");
            Concord.Core.Util.Json.Write(f, store);
            var back = Concord.Core.Util.Json.Read<HcCheck.PluginStore>(f)!;
            Assert.Equal("kb2", back.Plugins["b.esp"].Key, "the store reads back");
            Assert.Equal(string.Join("|", file), string.Join("|", HcCheck.Assemble(back, plugins, perPlugin, manifest, [manifest, Row("facegen", "split_bake", "A.esp")])),
                "the same file from the stored copy");
        }
        finally { Directory.Delete(dir, true); }
    }
}
