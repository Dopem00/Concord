using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>hccheck reuse (concordfast1220, 20 Dec; checkspeed_1223): facegen asked only for the NPCs a change can touch
/// and split by NPC, scripts by the plugins that carry them, dialogue reused while its key holds, the default process
/// count.</summary>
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
            Assert.Equal("NPC_ 01328D:Skyrim.esm|NPC_ 000800:Mine.esp", string.Join("|", s.Records.Select(r => $"{r.Sig} {r.Id}")), "an override by its master, its own by itself");
            Assert.True(s.Records[0].Digest != s.Records[1].Digest, "another content: another digest");
            Assert.Equal(s.Records[0].ToString(), FaceRecord.Parse(s.Records[0].ToString()).ToString(), "a stored line reads back");
            File.WriteAllBytes(f, Plugin(["Skyrim.esm"], Group("NPC_", Rec("NPC_", 0x0001328D,
                [.. Sub("EDID", [.. "Ysolda"u8, 0]), .. Sub("TPLT", BitConverter.GetBytes(0x01000801u))]))));
            s = EspNpcs.Read(f)!;
            Assert.Equal("Ysolda <- 000801:Mine.esp", $"{s.Records[0].EditorId} <- {string.Join("|", s.Records[0].Refs)}", "its EditorID and template");
            File.WriteAllBytes(f, Plugin(["Skyrim.esm"], Group("RACE", Rec("RACE", 0x00000019, Sub("DATA", [.. new byte[32], 2, 0, 0, 0])), Rec("RACE", 0x0000001A, Sub("DATA", new byte[36])))));
            Assert.Equal("1|0", string.Join("|", EspNpcs.Read(f)!.Records.Select(r => r.Digest[..1])), "a race with baked heads, and one without");
            File.WriteAllBytes(f, [1, 2, 3]);
            Assert.Null(EspNpcs.Read(f), "no plugin: null");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string Npc(string id, string digest = "1", string editorId = "", string refs = "") => $"NPC_\t{id}\t{digest}\t{editorId}\t{refs}";

    /// <summary>A small load order: each plugin with its records; its content hash is those records.</summary>
    private sealed class World
    {
        public List<(string Name, string Layer, string[] Records)> Plugins = [("Skyrim.esm", "Game", [Npc("000001:Skyrim.esm", "a", "Ysolda"), Npc("000002:Skyrim.esm", "b", "Hulda"),
            Npc("000003:Skyrim.esm", "c", "Nazeem"), "RACE\t000019:Skyrim.esm\t1|r\tNordRace\t"]), ("A.esp", "Mod A", [Npc("000001:Skyrim.esm", "a2", "Ysolda")]),
            ("B.esp", "Mod B", [Npc("000001:Skyrim.esm", "b2", "Ysolda"), Npc("000002:Skyrim.esm", "b3", "Hulda")])];
        public Dictionary<string, string> Files = new() { ["000001:skyrim.esm"] = "f1", ["000003:skyrim.esm"] = "f3" };
        public string State = "s";
        public List<string> Inis = [];
        public List<string>? Lines = [];
        public List<string>? Unreadable;
        public List<string> Rows = [Face("000001:Skyrim.esm", "B.esp"), Face("000002:Skyrim.esm", "B.esp"), Face("000003:Skyrim.esm", "Skyrim.esm")];

        public World Set(string plugin, params string[] records)
        {
            Plugins = Plugins.Select(p => p.Name == plugin ? (p.Name, p.Layer, records) : p).ToList();
            return this;
        }
        public HcCheck.FaceInputs Inputs() => new(Plugins.Select(p => new HcCheck.FacePlugin(p.Name, string.Join("|", p.Records), p.Name, p.Layer, p.Name == "Skyrim.esm" ? [] : ["Skyrim.esm"])).ToList(),
            new(Files), State, Inis, Lines);
        public FaceRecords? Read(string path) => Unreadable?.Contains(path) == true ? null
            : new FaceRecords("h", Plugins.First(p => p.Name == path).Records.Select(FaceRecord.Parse).ToList());
        public List<string> Swept => Plugins.Skip(1).Select(p => p.Name).ToList();
        public HcCheck.FacePlan Plan(HcCheck.FaceStore? store) => HcCheck.PlanFaces(store, Swept, Inputs(), read: Read);
        public HcCheck.FaceStore Store() => Plan(null).Now! with { Rows = Rows };
    }

    /// <summary>What a plan asks: "reuse", "whole", or the NPCs (local ids) with the plugins and how many rows stay.</summary>
    private static string Say(HcCheck.FacePlan p) => p.Reuse != null ? $"reuse {p.Reuse.Count}" : p.Ask == null ? "whole"
        : $"{string.Join(" ", p.Ask.Select(a => a[..6]))} in {string.Join(" ", p.Scope!)}, {p.Kept!.Count} kept";

    [Test]
    public static void Facegen_is_asked_only_for_the_npcs_a_change_can_touch()
    {
        var store = new World().Store();
        Assert.Equal("whole", Say(new World().Plan(null)), "no earlier sweep");
        Assert.Equal("reuse 3", Say(new World().Plan(store)), "nothing changed");
        Assert.Equal("000002 in B.esp, 2 kept", Say(new World().Set("B.esp", Npc("000001:Skyrim.esm", "b2", "Ysolda"), Npc("000002:Skyrim.esm", "new", "Hulda")).Plan(store)), "one edited record");
        Assert.Equal("000001 in A.esp, 1 kept", Say(new World().Set("B.esp").Plan(store)), "two records dropped: Hulda has no swept plugin left, both rows go");
        var w = new World();
        w.Plugins.Add(("New.esp", "Mod N", [Npc("000003:Skyrim.esm", "n", "Nazeem")]));
        Assert.Equal("000003 in New.esp, 2 kept", Say(w.Plan(store)), "a plugin added");
        w = new World();
        w.Plugins.RemoveAt(1);
        Assert.Equal("000001 in B.esp, 2 kept", Say(w.Plan(store)), "a plugin removed");
        w = new World();
        (w.Plugins[1], w.Plugins[2]) = (w.Plugins[2], w.Plugins[1]);
        Assert.Equal("000001 in B.esp A.esp, 2 kept", Say(w.Plan(store)), "a plugin moved: only the NPCs both carry");
        w = new World();
        w.Plugins[1] = w.Plugins[1] with { Layer = "Mod A2" };
        Assert.Equal("000001 in A.esp B.esp, 2 kept", Say(w.Plan(store)), "a plugin from another mod");
        w = new World();
        w.Files["000002:skyrim.esm"] = "f2";
        Assert.Equal("000002 in B.esp, 2 kept", Say(w.Plan(store)), "a new face file");
        w = new World();
        w.Files.Remove("000003:skyrim.esm");
        Assert.Equal("reuse 2", Say(w.Plan(store)), "a face file gone of an NPC no swept plugin carries: its row goes, nothing to ask");
        Assert.Equal("whole", Say(new World { State = "s2" }.Plan(store)), "SkyPatcher or houseCARL changed");
        w = new World();
        w.Set("Skyrim.esm", [.. w.Plugins[0].Records[..3], "RACE\t000019:Skyrim.esm\t0|r\tNordRace\t"]);
        Assert.Equal("whole", Say(w.Plan(store)), "a race loses its baked heads");
        w = new World();
        w.Set("Skyrim.esm", [.. w.Plugins[0].Records[..3], "RACE\t000019:Skyrim.esm\t1|other\tNordRace\t"]);
        Assert.Equal("reuse 3", Say(w.Plan(store)), "another change of a race");
    }

    [Test]
    public static void An_unreadable_plugin_asks_the_whole_list_only_when_something_changed()
    {
        World Blind() => new() { Unreadable = ["A.esp"] };
        var store = Blind().Store();
        Assert.Equal("reuse 3", Say(Blind().Plan(store)), "the same plugins");
        Assert.Null(HcCheck.FaceParts(store, ["A.esp", "B.esp"], null, 3), "its NPCs are not known: no split by NPC");
        var w = Blind();
        w.Files["000002:skyrim.esm"] = "f2";
        Assert.Equal("000002 in B.esp, 2 kept", Say(w.Plan(store)), "a face file's NPC is known all the same");
        w = Blind();
        w.Plugins.RemoveAt(2);
        Assert.Equal("whole", Say(w.Plan(store)), "another plugin left");
        w = Blind().Set("A.esp", Npc("000001:Skyrim.esm", "x"));
        Assert.Equal("whole", Say(w.Plan(store)), "the unreadable one changed");
    }

    [Test]
    public static void A_skypatcher_face_line_ties_its_npcs_together()
    {
        World With(params string[] lines) => new() { Inis = ["skse/plugins/skypatcher/npc/mine.ini"], Lines = [.. lines] };
        string After(Action<World> change, params string[] lines)
        {
            var store = With(lines).Store();
            var w = With(lines);
            change(w);
            return Say(w.Plan(store));
        }
        void Hulda(World w) => w.Files["000002:skyrim.esm"] = "f2";
        Assert.Equal("000002 in B.esp, 2 kept", After(Hulda, "filterByNpcs=Skyrim.esm|1:skin=x"), "no face line");
        Assert.Equal("000001 000002 in A.esp B.esp, 1 kept", After(Hulda, "filterByNpcs=Skyrim.esm|1:copyVisualStyle=Skyrim.esm|0002"), "the donor changed: its target is asked too");
        Assert.Equal("000001 000002 in A.esp B.esp, 1 kept", After(Hulda, "filterByNpcs=Ysolda:copyVisualStyle=hulda"), "by EditorID");
        Assert.Equal("000002 in B.esp, 2 kept", After(Hulda, "filterByNpcs=Ysolda:copyVisualStyle=nazeem"), "another NPC's line");
        Assert.Equal("000001 000002 in A.esp B.esp, 1 kept", After(Hulda, "filterByNpcs=Skyrim.esm|FE001001:copyVisualStyle=Skyrim.esm|FE001002"), "light plugins' ids with their place in front");
        void Also(World w) => w.Set("A.esp", Npc("000001:Skyrim.esm", "a2", "Ysolda"), Npc("013002:Skyrim.esm", "m", "Mikael"));
        World Two(Action<World> change) { var t = With("filterByNpcs=Skyrim.esm|013002:copyVisualStyle=Nazeem"); Also(t); change(t); return t; }
        Assert.Equal("000002 in B.esp, 2 kept", Say(Two(Hulda).Plan(Two(_ => { }).Store())), "013002 is not 000002");
        Assert.Equal("000002 in B.esp, 2 kept", After(Hulda, "; filterByNpcs=Ysolda:copyVisualStyle=hulda"), "a comment");
        Assert.Equal("whole", After(Hulda, "filterByFactions=Skyrim.esm|0013:copyVisualStyle=Hulda"), "a line with no fixed targets whose donor changed");
        Assert.Equal("000002 in B.esp, 1 kept", After(Hulda, "filterByFactions=Skyrim.esm|0013:copyVisualStyle=Nazeem"), "its donor is asked along with a changed NPC");
        // targets by a part of the EditorID
        const string part = "filterByEditorIdContains=";
        Assert.Equal("000001 000002 in A.esp B.esp, 1 kept", After(Hulda, part + "Ysol:setRandomVisualStyle=Hulda~50~true~protected"), "the donor changed: every target is asked");
        Assert.Equal("000002 in B.esp, 1 kept", After(Hulda, part + "Hul,Ysol:setRandomVisualStyle=Nazeem"), "one target changed: it and the donor, not the other targets");
        Assert.Equal("000002 in B.esp, 2 kept", After(Hulda, part + "Ysol:setRandomVisualStyle=Nazeem"), "neither target nor donor");
        Assert.Equal("000002 in B.esp, 1 kept", After(Hulda, "filterByEditorIdContainsOr=Hul:setRandomVisualStyle=Nazeem", part + "Ysol:setRandomVisualStyle=Nazeem"),
            "a donor that is only asked along changes nothing for the other line");
        Assert.Equal("000001 000002 in A.esp B.esp, 0 kept", After(Hulda, "filterByNpcs=Nazeem:copyVisualStyle=Hulda", part + "Ysol:setRandomVisualStyle=Nazeem"), "one line leads to the next");
        Assert.Equal("whole", After(Hulda, "filterByEditorIdContainsExcluded=Ysol:setRandomVisualStyle=Hulda"), "only an exclusion names no targets");
        Assert.Equal("000001 000002 in A.esp B.esp, 1 kept", After(w => w.Set("B.esp", Npc("000001:Skyrim.esm", "b2", "Ysolda", "000002:Skyrim.esm"), Npc("000002:Skyrim.esm", "b4", "Hulda")),
            part + "Ysol:setRandomVisualStyle=Hulda"), "the donor's record");
        Assert.Equal("whole", After(Hulda, "filterBySomethingNew=1:copyVisualStyle=Nazeem"), "a filter this check does not know");
        Assert.Equal("reuse 3", After(_ => { }, "filterBySomethingNew=1:copyVisualStyle=Nazeem"), "nothing changed");
        var store = With().Store();
        var w = With();
        w.Inis = ["skse/plugins/skypatcher/npc/b.esp/faces.ini"];
        w.Plugins.RemoveAt(2);
        Assert.Equal("whole", Say(w.Plan(store)), "SkyPatcher reads a folder named after a plugin only with that plugin");
    }

    [Test]
    public static void The_whole_face_list_splits_into_parts_of_equal_cost()
    {
        var w = new World();
        // one plugin with 9,000 NPCs, which no split by plugins can share out
        w.Plugins.Add(("Big.esp", "Big", [.. Enumerable.Range(1, 9000).Select(i => Npc($"{i:X6}:Big.esp"))]));
        var now = w.Plan(null).Now!;
        var parts = HcCheck.FaceParts(now, w.Swept, null, 3)!;
        Assert.Equal(3, parts.Count, "~223 s of work: every process gets the same number of parts, each under 180 s");
        Assert.True(parts.Max(p => p.Seconds) - parts.Min(p => p.Seconds) < 0.1, "of the same cost");
        Assert.Equal(9002, parts.SelectMany(p => p.Npcs).Distinct().Count(), "every NPC a swept plugin carries, once");
        Assert.Equal(9002, parts.Sum(p => p.Npcs.Count), "and only once");
        parts = HcCheck.FaceParts(now, w.Swept, ["000001:Skyrim.esm", "000003:Skyrim.esm"], 3)!;
        Assert.Equal("000001:Skyrim.esm", string.Join("|", parts.Single().Npcs), "a small ask is one part, without NPCs no swept plugin carries");
    }

    [Test]
    public static void A_changed_script_sweeps_only_the_plugins_that_carry_it()
    {
        var dir = Directory.CreateTempSubdirectory("concord-scripts").FullName;
        try
        {
            var v = new VirtualData();
            void Pex(string name, string content)
            {
                var f = Path.Combine(dir, name + ".pex");
                File.WriteAllText(f, content);
                v.Files[$"scripts/{name}.pex"] = [new Provider("Mod", true, f, null)];
            }
            Pex("child", "1"); Pex("parent", "1"); Pex("other", "1"); Pex("odd", "1");
            Concord.Core.Deps.ScriptSummary S(string name, string? parent) => new(name, "Mod", true, parent, [], [], []);
            var classes = new Dictionary<string, IReadOnlyList<string>> { ["A.esp"] = ["Child"], ["B.esp"] = ["other", "gone"], ["C.esp"] = ["odd"] };
            Dictionary<string, string> Tokens(string all)
            {
                var t = HcCheck.ScriptTokens(v, [S("Child", "Parent"), S("Parent", null), S("Other", null)], p => classes.GetValueOrDefault(p), all);
                return new[] { "A.esp", "B.esp", "C.esp", "D.esp" }.ToDictionary(p => p, t);
            }
            string Moved(Dictionary<string, string> a, Dictionary<string, string> b) => string.Join(" ", a.Keys.Where(k => a[k] != b[k]));
            var before = Tokens("all1");
            Assert.Equal("", Moved(before, Tokens("all1")), "nothing changed");
            Pex("parent", "22");
            Assert.Equal("A.esp C.esp D.esp", Moved(before, Tokens("all2")), "a parent script: its child's plugin, a script Concord cannot read, a plugin it cannot read");
            before = Tokens("all2");
            Pex("gone", "1");
            Assert.Equal("B.esp C.esp D.esp", Moved(before, Tokens("all3")), "a missing script that is there now");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void An_unverifiable_note_moves_to_the_next_plugin_that_carries_the_script()
    {
        string Note(string plugin) => new JsonObject { ["family"] = "scripts", ["class"] = "unverifiable", ["plugin"] = plugin, ["script"] = "Gone" }.ToJsonString();
        List<string> order = ["X.esp", "A.esp", "B.esp", "C.esp", "D.esp"];
        var store = new HcCheck.PluginStore("errors,scripts", new()
        {
            ["x.esp"] = new("k", []), ["a.esp"] = new("k", [Note("A.esp")]), ["b.esp"] = new("k", []), ["c.esp"] = new("k", []), ["d.esp"] = new("k", []),
        }, order);
        // X was read too widely: it stood before the note and did not get it
        var classes = new Dictionary<string, IReadOnlyList<string>> { ["X.esp"] = ["gone"], ["A.esp"] = ["gone"], ["B.esp"] = [], ["C.esp"] = ["gone"], ["D.esp"] = ["gone"] };
        string Ask(List<string> plugins, params string[] changed) => string.Join(" ", HcCheck.WithNoteCarriers(store, plugins, [.. changed], p => classes[p]));
        Assert.Equal("", Ask(order), "nothing changed");
        Assert.Equal("B.esp", Ask(order, "B.esp"), "another plugin changed");
        Assert.Equal("A.esp C.esp D.esp", Ask(order, "A.esp"), "the one with the note changed: the carriers behind it");
        Assert.Equal("C.esp D.esp", Ask(["X.esp", "B.esp", "C.esp", "D.esp"]), "it left");
        Assert.Equal("D.esp", Ask(["X.esp", "D.esp", "A.esp", "B.esp", "C.esp"]), "a carrier moved before it");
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
        var kept = new List<string> { Face("000001:Skyrim.esm", "A.esp") }; // PlanFaces leaves the asked NPCs' rows out
        var fresh = new List<string> { Face("000003:Skyrim.esm", "A.esp"), Face("000002:Skyrim.esm", "B.esp", "stale_bake") };
        var merged = HcCheck.FaceOrder(HcCheck.MergeFaces(kept, fresh), Li);
        var whole = HcCheck.FaceOrder([Face("000002:Skyrim.esm", "B.esp", "stale_bake"), Face("000003:Skyrim.esm", "A.esp"), Face("000001:Skyrim.esm", "A.esp")], Li);
        Assert.Equal(string.Join("\n", whole), string.Join("\n", merged), "the same lines in the same order as the whole sweep");
        Assert.Equal(2, HcCheck.MergeFaces(before, [Face("000003:Skyrim.esm", "A.esp"), Face("000002:Skyrim.esm", "A.esp")]).Count - 1, "a kept row of an NPC the call names again goes");
        Assert.Equal(1, HcCheck.FaceOrder([Face("000001:Skyrim.esm", "A.esp"), Face("000001:Skyrim.esm", "A.esp")], Li).Count, "one row per NPC");
    }

    [Test]
    public static void The_dialogue_key_holds_for_an_unchanged_list_and_moves_with_a_changed_dial()
    {
        var inputs = new HcCheck.HcInputs(null, "d", "s");
        var k = HcCheck.DialogueKey("lo1", inputs, ["000D62:Q.esp"]);
        Assert.Equal(k, HcCheck.DialogueKey("lo1", inputs, ["000D62:Q.esp"]), "an unchanged list: the same key");
        // a changed DIAL changes its plugin's content hash, so LoadOrderKey
        Assert.True(k != HcCheck.DialogueKey("lo2", inputs, ["000D62:Q.esp"]), "a changed DIAL: another key");
        Assert.True(k != HcCheck.DialogueKey("lo1", inputs with { DialogueAssets = "d2" }, ["000D62:Q.esp"]), "a voice / script / .seq file: another key");
        Assert.True(k != HcCheck.DialogueKey("lo1", inputs, ["000D62:Q.esp", "000D63:Q.esp"]), "another seed: another key");
    }

    [Test]
    public static void Each_npcs_face_files_stand_for_themselves()
    {
        var dir = Directory.CreateTempSubdirectory("concord-assets").FullName;
        try
        {
            string At(string name, params byte[] bytes)
            {
                var f = Path.Combine(dir, name);
                File.WriteAllBytes(f, bytes);
                return f;
            }
            var v = new VirtualData();
            const string mesh = "meshes/actors/character/facegendata/facegeom/skyrim.esm/00012345.nif", tint = "textures/actors/character/facegendata/facetint/skyrim.esm/00012345.dds";
            const string second = "meshes/actors/character/facegendata/facegeom/a.esp/00000800.nif";
            v.Files[mesh] = [new Provider("Mod A", true, At("m", 1), null)];
            v.Files[tint] = [new Provider("Mod A", true, At("t", 1), null)];
            v.Files[second] = [new Provider("Mod A", true, At("s", 1), null)];
            v.Files["textures/other.dds"] = [new Provider("Mod A", true, At("o", 1), null)];
            var before = HcCheck.FaceFiles(v);
            Assert.Equal("000800:a.esp|012345:skyrim.esm", string.Join("|", before.Keys.Order(StringComparer.Ordinal)), "one entry an NPC, nothing outside the face folders");
            string Moved()
            {
                var now = HcCheck.FaceFiles(v);
                var moved = string.Join("|", now.Keys.Union(before.Keys).Where(k => now.GetValueOrDefault(k) != before.GetValueOrDefault(k)));
                before = now;
                return moved;
            }
            Assert.Equal("", Moved(), "unchanged");
            At("t", 1, 2);
            Assert.Equal("012345:skyrim.esm", Moved(), "its tint changed");
            v.Files[second].Add(new Provider("Mod B", true, Path.Combine(dir, "s"), null));
            Assert.Equal("000800:a.esp", Moved(), "another mod wins the file");
            v.HiddenFaces.Add((mesh + ".mohidden", new Provider("Mod C", true, Path.Combine(dir, "s"), null)));
            Assert.Equal("012345:skyrim.esm", Moved(), "a copy hidden in MO2");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_default_process_count_is_three_bounded_by_cores_and_memory()
    {
        Assert.Equal(2, HcCheck.DefaultFor(16, 64L << 30), "three went over 6 GB");
        Assert.Equal(1, HcCheck.DefaultFor(2, 64L << 30), "two cores: one process");
        Assert.Equal(2, HcCheck.DefaultFor(4, 64L << 30), "four cores: two");
        Assert.Equal(1, HcCheck.DefaultFor(16, 6L << 30), "6 GB: one");
        Assert.Equal(2, HcCheck.DefaultFor(16, 9L << 30), "9 GB: two");
        Assert.Equal(1, HcCheck.DefaultFor(1, 1L << 30), "never under one");
    }
}
