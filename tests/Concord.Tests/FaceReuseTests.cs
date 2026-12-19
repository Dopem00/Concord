using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>hccheck reuse beyond errors / scripts (concordfast1220, 20 Dec): facegen asked only for the NPCs a changed
/// plugin carries, dialogue reused while its key holds, the asset keys, the default process count.</summary>
public static class FaceReuseTests
{
    private static byte[] Sub(string sig, byte[] data) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)data.Length), .. data];
    private static byte[] Rec(string sig, uint formId, byte[] data) =>
        [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((uint)data.Length), 0, 0, 0, 0, .. BitConverter.GetBytes(formId), .. new byte[8], .. data];
    private static byte[] Group(string label, params byte[][] records)
    {
        var body = records.SelectMany(r => r).ToArray();
        return [.. "GRUP"u8, .. BitConverter.GetBytes((uint)(24 + body.Length)), .. Encoding.ASCII.GetBytes(label), .. new byte[12], .. body];
    }
    private static byte[] Plugin(string[] masters, params byte[][] groups)
    {
        byte[] header = [.. Sub("HEDR", new byte[12]), .. masters.SelectMany(m => Sub("MAST", [.. Encoding.ASCII.GetBytes(m), 0]).Concat(Sub("DATA", new byte[8])))];
        return [.. Rec("TES4", 0, header), .. groups.SelectMany(g => g)];
    }

    [Test]
    public static void A_plugins_npcs_are_named_as_houseCARL_names_them()
    {
        var dir = Directory.CreateTempSubdirectory("concord-npcs").FullName;
        try
        {
            var f = Path.Combine(dir, "Mine.esp");
            File.WriteAllBytes(f, Plugin(["Skyrim.esm"],
                Group("WEAP", Rec("WEAP", 0x01000801, [])),
                Group("NPC_", Rec("NPC_", 0x0001328D, [1, 2]), Rec("NPC_", 0x01000800, []))));
            var s = EspNpcs.Read(f)!;
            Assert.Equal("01328D:Skyrim.esm|000800:Mine.esp", string.Join("|", s.Npcs), "an override by its master, its own by itself");
            Assert.False(s.Race, "no RACE group");
            File.WriteAllBytes(f, Plugin(["Skyrim.esm"], Group("RACE", Rec("RACE", 0x00000019, []))));
            Assert.True(EspNpcs.Read(f)!.Race, "a RACE record is seen");
            File.WriteAllBytes(f, [1, 2, 3]);
            Assert.Null(EspNpcs.Read(f), "no plugin: null");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static HcCheck.HcInputs Inputs(string face, params (string, string?, string?)[] active) => new(face, "d", "s", "order1", active);

    private static HcCheck.FaceStore Store(HcCheck.HcInputs inputs, List<string> plugins) => new(HcCheck.StateOf(inputs, plugins),
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["a.esp"] = new("ha", ["000801:Skyrim.esm"], false),
            ["b.esp"] = new("hb", ["000802:Skyrim.esm"], false),
        }, ["row"]);

    [Test]
    public static void Facegen_is_asked_only_for_the_npcs_a_changed_plugin_carries()
    {
        List<string> plugins = ["A.esp", "B.esp"];
        var before = Inputs("f1", ("A.esp", "ha", "a"), ("B.esp", "hb", "b"));
        var store = Store(before, plugins);
        var plan = HcCheck.PlanFaces(store, plugins, before, read: _ => throw new InvalidOperationException("nothing to read"));
        Assert.Equal("row", string.Join("|", plan.Reuse ?? []), "an unchanged list reuses the stored rows");
        // a changed NPC record: B now carries another NPC as well
        var changed = Inputs("f1", ("A.esp", "ha", "a"), ("B.esp", "hb2", "b"));
        plan = HcCheck.PlanFaces(store, plugins, changed, read: _ => new NpcSet(["000803:Skyrim.esm"], false));
        Assert.Equal("000802:Skyrim.esm|000803:Skyrim.esm", string.Join("|", plan.Formids ?? []), "the NPCs it carried and carries now");
        Assert.Equal("hb2", plan.Sources!["b.esp"].Hash, "the new state is what gets stored");
        plan = HcCheck.PlanFaces(store, plugins, changed, read: _ => new NpcSet([], true));
        Assert.True(plan.Formids == null && plan.Reuse == null, "a changed plugin with a RACE record: the whole list");
        plan = HcCheck.PlanFaces(store, plugins, changed, read: _ => null);
        Assert.True(plan.Formids == null && plan.Reuse == null, "an unreadable changed plugin: the whole list");
        // a changed facegen file (or SkyPatcher file): another FaceAssets key
        plan = HcCheck.PlanFaces(store, plugins, Inputs("f2", ("A.esp", "ha", "a"), ("B.esp", "hb", "b")), read: _ => null);
        Assert.True(plan.Formids == null && plan.Reuse == null, "a changed facegen file: the whole list");
        plan = HcCheck.PlanFaces(store, ["A.esp"], before, read: _ => null);
        Assert.True(plan.Formids == null && plan.Reuse == null, "another plugin list: the whole list");
        plan = HcCheck.PlanFaces(store, plugins, before with { Order = "order2" }, read: _ => null);
        Assert.True(plan.Formids == null && plan.Reuse == null, "another load order: the whole list");
        plan = HcCheck.PlanFaces(store, plugins, Inputs("f1", ("A.esp", "ha", "a"), ("B.esp", null, null)), read: _ => null);
        Assert.True(plan.Formids == null && plan.Reuse == null, "a plugin that is no loose file: the whole list");
        // a plugin whose change carries no NPC: nothing to ask
        plan = HcCheck.PlanFaces(store with { Plugins = new(store.Plugins) { ["b.esp"] = new("hb", [], false) } }, plugins, changed, read: _ => new NpcSet([], false));
        Assert.Equal("row", string.Join("|", plan.Reuse ?? []), "no NPC on either side: reused");
    }

    private static string Face(string formId, string winner, string cls = "split_bake") =>
        new JsonObject { ["family"] = "facegen", ["class"] = cls, ["plugin"] = null, ["formid"] = formId, ["record_winner"] = winner }.ToJsonString();

    [Test]
    public static void Merged_facegen_rows_equal_a_whole_sweeps()
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Skyrim.esm"] = 0, ["A.esp"] = 1, ["B.esp"] = 2 };
        int Li(string p) => index.TryGetValue(p, out var i) ? i : int.MaxValue;
        // the whole sweep before: three NPCs; B.esp then drops its override of 000003 and changes 000002's class
        var before = HcCheck.FaceOrder([Face("000003:Skyrim.esm", "B.esp"), Face("000001:Skyrim.esm", "A.esp"), Face("000002:Skyrim.esm", "B.esp")], Li);
        Assert.Equal("000001|000002|000003", string.Join("|", before.Select(l => JsonNode.Parse(l)!["formid"]!.ToString()[..6])), "by winner, then id");
        var asked = new List<string> { "000002:Skyrim.esm", "000003:Skyrim.esm" };
        var fresh = new List<string> { Face("000003:Skyrim.esm", "A.esp"), Face("000002:Skyrim.esm", "B.esp", "stale_bake") };
        var merged = HcCheck.FaceOrder(HcCheck.MergeFaces(before, asked, fresh), Li);
        var whole = HcCheck.FaceOrder([Face("000002:Skyrim.esm", "B.esp", "stale_bake"), Face("000003:Skyrim.esm", "A.esp"), Face("000001:Skyrim.esm", "A.esp")], Li);
        Assert.Equal(string.Join("\n", whole), string.Join("\n", merged), "the same lines in the same order as the whole sweep");
        // an asked NPC that left the scope: its old row goes
        merged = HcCheck.MergeFaces(before, ["000003:Skyrim.esm"], []);
        Assert.Equal(2, merged.Count, "the row of an NPC houseCARL no longer names is dropped");
        Assert.Equal(1, HcCheck.FaceOrder([Face("000001:Skyrim.esm", "A.esp"), Face("000001:Skyrim.esm", "A.esp")], Li).Count, "one row per NPC");
    }

    [Test]
    public static void The_dialogue_key_holds_for_an_unchanged_list_and_moves_with_a_changed_dial()
    {
        var inputs = Inputs("f1");
        var k = HcCheck.DialogueKey("lo1", inputs, ["000D62:Q.esp"]);
        Assert.Equal(k, HcCheck.DialogueKey("lo1", inputs, ["000D62:Q.esp"]), "an unchanged list: the same key");
        // a changed DIAL changes its plugin's content hash, so LoadOrderKey
        Assert.True(k != HcCheck.DialogueKey("lo2", inputs, ["000D62:Q.esp"]), "a changed DIAL: another key");
        Assert.True(k != HcCheck.DialogueKey("lo1", inputs with { DialogueAssets = "d2" }, ["000D62:Q.esp"]), "a voice / script / .seq file: another key");
        Assert.True(k != HcCheck.DialogueKey("lo1", inputs, ["000D62:Q.esp", "000D63:Q.esp"]), "another seed: another key");
    }

    [Test]
    public static void The_asset_key_moves_with_a_changed_facegen_file_only()
    {
        var dir = Directory.CreateTempSubdirectory("concord-assets").FullName;
        try
        {
            var nif = Path.Combine(dir, "00012345.nif");
            var other = Path.Combine(dir, "other.dds");
            File.WriteAllBytes(nif, [1, 2, 3]);
            File.WriteAllBytes(other, [1]);
            var v = new VirtualData();
            const string rel = "meshes/actors/character/facegendata/facegeom/skyrim.esm/00012345.nif";
            v.Files[rel] = [new Provider("Mod A", true, nif, null)];
            v.Files["textures/other.dds"] = [new Provider("Mod A", true, other, null)];
            var k = HcCheck.AssetKey(v, HcCheck.FacePaths);
            Assert.Equal(k, HcCheck.AssetKey(v, HcCheck.FacePaths), "unchanged: the same key");
            File.WriteAllBytes(other, [1, 2]);
            Assert.Equal(k, HcCheck.AssetKey(v, HcCheck.FacePaths), "a file outside the facegen folders does not count");
            File.WriteAllBytes(nif, [1, 2, 3, 4]);
            var k2 = HcCheck.AssetKey(v, HcCheck.FacePaths);
            Assert.True(k != k2, "a changed facegen file: another key");
            Assert.Equal(HcCheck.AssetKey(v, HcCheck.FacePaths, stat: false), HcCheck.AssetKey(v, HcCheck.FacePaths, stat: false), "without stat the content is not read");
            v.Files[rel].Add(new Provider("Mod B", true, nif, null));
            Assert.True(k2 != HcCheck.AssetKey(v, HcCheck.FacePaths), "another mod wins the file: another key");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_default_process_count_is_three_bounded_by_cores_and_memory()
    {
        Assert.Equal(3, HcCheck.DefaultFor(16, 64L << 30), "the measured best");
        Assert.Equal(1, HcCheck.DefaultFor(2, 64L << 30), "two cores: one process");
        Assert.Equal(2, HcCheck.DefaultFor(4, 64L << 30), "four cores: two");
        Assert.Equal(1, HcCheck.DefaultFor(16, 6L << 30), "6 GB: one");
        Assert.Equal(2, HcCheck.DefaultFor(16, 9L << 30), "9 GB: two");
        Assert.Equal(1, HcCheck.DefaultFor(1, 1L << 30), "never under one");
    }
}
