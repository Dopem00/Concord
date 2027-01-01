using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>Dark faces (ROADMAP 2.7, concord-darkface): which NPC, which plugin wins its record and which mod its two face
/// files, the fix in words, and the override mod's plan / apply / undo, which never changes a source mod's file.</summary>
public static partial class DarkFaceTests
{
    // ---- fixtures ----

    /// <summary>A temp folder of mod folders and a VirtualData built by hand over them: layers lowest first, a loose file
    /// is a real file, an archived one an entry of a real uncompressed archive.</summary>
    private sealed class World : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-darkface-").FullName;
        public readonly VirtualData V = new();
        public string Mods => Path.Combine(Root, "mods");

        public World(params string[] layers)
        {
            foreach (var l in new[] { VirtualData.GameLayer }.Concat(layers).Append(VirtualData.OverwriteLayer))
                V.LayerDirs[l] = Path.Combine(Mods, l.Trim('<', '>'));
        }

        /// <summary>A loose file of a layer; providers are kept in layer order (a later layer wins).</summary>
        public string Loose(string layer, string rel, string content)
        {
            var full = Path.Combine(V.LayerDirs[layer], rel.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
            Add(rel, new Provider(layer, true, full, null));
            return full;
        }

        /// <summary>A plugin of a layer whose records change those NPCs of a master, each asking for the one head part "Hair".</summary>
        public void Plugin(string layer, string name, params string[] npcs) => Records(layer, name, "Skyrim.esm", ["Hair"], npcs);

        public void Records(string layer, string name, string master, string[] parts, params string[] npcs) =>
            File.WriteAllBytes(Loose(layer, name, ""), FacePlugin(name == master ? null : master, parts, npcs));

        /// <summary>An archive of a layer holding the files (Data path -> text); archived files sit below every loose one.</summary>
        public string Archive(string layer, string name, params (string Rel, string Text)[] files)
        {
            var full = Path.Combine(V.LayerDirs[layer], name);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            WriteBsa(full, files);
            foreach (var (rel, _) in files)
            {
                var key = Paths.Norm(rel);
                if (!V.Files.TryGetValue(key, out var list)) V.Files[key] = list = [];
                var firstLoose = list.FindIndex(p => p.Loose);
                var prov = new Provider(layer, false, full, key);
                if (firstLoose < 0) list.Add(prov); else list.Insert(firstLoose, prov);
            }
            return full;
        }

        private void Add(string rel, Provider p)
        {
            var key = Paths.Norm(rel);
            if (!V.Files.TryGetValue(key, out var list)) V.Files[key] = list = [];
            list.Add(p);
            var order = V.LayerDirs.Keys.ToList();
            // loose after archived, loose by layer order
            V.Files[key] = list.OrderBy(x => x.Loose ? 1 : 0).ThenBy(x => x.Loose ? order.IndexOf(x.Layer) : 0).ToList();
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    /// <summary>A minimal SE archive (v105, names stored, nothing compressed) holding the files' bytes.</summary>
    internal static void WriteBsa(string file, (string Rel, string Text)[] files)
    {
        var items = files.Select(f => (Path: f.Rel.Replace('/', '\\').ToLowerInvariant(), Data: Encoding.UTF8.GetBytes(f.Text))).ToList();
        var folders = items.GroupBy(p => p.Path[..p.Path.LastIndexOf('\\')]).ToList();
        var cp = Encoding.Latin1;
        var namesLength = items.Sum(p => p.Path.Length - p.Path.LastIndexOf('\\'));
        var dataStart = 36 + folders.Count * 24 + folders.Sum(f => 1 + f.Key.Length + 1 + 16 * f.Count()) + namesLength;
        using var bw = new BinaryWriter(File.Create(file));
        bw.Write(0x00415342u);
        bw.Write(105u);
        bw.Write(36u);
        bw.Write(0x3u);
        bw.Write((uint)folders.Count);
        bw.Write((uint)items.Count);
        bw.Write((uint)folders.Sum(f => f.Key.Length + 1));
        bw.Write((uint)namesLength);
        bw.Write(0u);
        foreach (var f in folders)
        {
            bw.Write(0ul);
            bw.Write((uint)f.Count());
            bw.Write(0u);
            bw.Write(0ul);
        }
        var offset = dataStart;
        foreach (var f in folders)
        {
            bw.Write((byte)(f.Key.Length + 1));
            bw.Write(cp.GetBytes(f.Key + "\0"));
            foreach (var p in f)
            {
                bw.Write(0ul);
                bw.Write((uint)p.Data.Length);
                bw.Write((uint)offset);
                offset += p.Data.Length;
            }
        }
        foreach (var p in folders.SelectMany(f => f)) bw.Write(cp.GetBytes(p.Path[(p.Path.LastIndexOf('\\') + 1)..] + "\0"));
        foreach (var p in folders.SelectMany(f => f)) bw.Write(p.Data);
    }

    /// <summary>A head mesh: a NIF of nothing but its shapes, by name. The label is its author, so two heads differ.</summary>
    internal static string Head(string label, params string[] shapes)
    {
        if (shapes.Length == 0) shapes = ["Hair"];
        byte[] U(int n) => BitConverter.GetBytes(n);
        byte[] S(string t) => [.. U(t.Length), .. Encoding.ASCII.GetBytes(t)];
        byte[] Short(string t) => [(byte)(t.Length + 1), .. Encoding.ASCII.GetBytes(t), 0];
        return Encoding.ASCII.GetString([.. "Gamebryo File Format, Version 20.2.0.7\n"u8, .. U(0x14020007), 1, .. U(12), .. U(shapes.Length), .. U(100),
            .. Short(label), .. Short(""), .. Short(""), .. BitConverter.GetBytes((ushort)1), .. S("BSDynamicTriShape"),
            .. shapes.SelectMany(_ => new byte[2]), .. shapes.SelectMany(_ => U(4)), .. U(shapes.Length), .. U(shapes.Max(x => x.Length)),
            .. shapes.SelectMany(S), .. U(0), .. shapes.SelectMany((_, i) => U(i))]);
    }

    /// <summary>A head mesh whose shapes have points, so that two heads can have the same face and other hair.</summary>
    private static string Baked(params (string Shape, float[] Points)[] shapes)
    {
        byte[] U(int n) => BitConverter.GetBytes(n);
        byte[] S(string t) => [.. U(t.Length), .. Encoding.ASCII.GetBytes(t)];
        byte[] Block(int name, float[] points)
        {
            var dots = points.SelectMany(p => (byte[])[.. BitConverter.GetBytes(p), .. new byte[12]]).ToArray();   // x of each point
            return [.. U(name), .. new byte[104], 0, 0, .. BitConverter.GetBytes((ushort)points.Length), .. new byte[124], .. U(dots.Length), .. dots];   // the file is written as text: a size below 256 could not be
        }
        var blocks = shapes.Select((x, i) => Block(i, x.Points)).ToList();
        return Encoding.ASCII.GetString([.. "Gamebryo File Format, Version 20.2.0.7\n"u8, .. U(0x14020007), 1, .. U(12), .. U(shapes.Length), .. U(100),
            1, 0, 1, 0, 1, 0, 1, 0, .. S("BSDynamicTriShape"), .. shapes.SelectMany(_ => new byte[2]), .. blocks.SelectMany(b => U(b.Length)),
            .. U(shapes.Length), .. U(shapes.Max(x => x.Shape.Length)), .. shapes.SelectMany(x => S(x.Shape)), .. U(0), .. blocks.SelectMany(b => b)]);
    }

    /// <summary>A plugin with a race, the head parts, and a record of each NPC (of its master, or its own when master is null)
    /// that asks for all of them.</summary>
    internal static byte[] FacePlugin(string? master, string[] parts, params string[] npcs)
    {
        var own = master == null ? 0u : 0x01000000u;
        byte[] Group(string sig, byte[] body) =>
            [.. "GRUP"u8, .. BitConverter.GetBytes((uint)(24 + body.Length)), .. Encoding.ASCII.GetBytes(sig), .. new byte[12], .. body];
        byte[] Id(uint id) => BitConverter.GetBytes(id);
        byte[] header = [.. Sub("HEDR", new byte[12]), .. master == null ? [] : Sub("MAST", [.. Encoding.ASCII.GetBytes(master), 0])];
        return [.. Rec("TES4", 0, header),
            .. Group("HDPT", parts.SelectMany((p, i) => Rec("HDPT", own | 0xF100u + (uint)i,
                [.. Sub("EDID", [.. Encoding.ASCII.GetBytes(p), 0]), .. Sub("PNAM", Id((uint)i + 1)), .. Sub("MODL", [.. "a.nif"u8, 0])])).ToArray()),
            .. Group("RACE", Rec("RACE", own | 0xF000u, Sub("EDID", [.. "R"u8, 0]))),
            .. Group("NPC_", npcs.SelectMany(n => Rec("NPC_", Convert.ToUInt32(n, 16),
                [.. Sub("ACBS", new byte[24]), .. Sub("RNAM", Id(own | 0xF000u)), .. parts.SelectMany((_, i) => Sub("PNAM", Id(own | 0xF100u + (uint)i)))])).ToArray())];
    }

    internal static string Mesh(string master, string id) => $"meshes/actors/character/facegendata/facegeom/{master}/00{id}.nif";
    internal static string Tint(string master, string id) => $"textures/actors/character/facegendata/facetint/{master}/00{id}.dds";

    /// <summary>A houseCARL facegen row as hccheck stores it.</summary>
    internal static string Row(string cls, string formId, string? editorId, string? winner, string? mesh = null, string? tint = null,
        string? fix = null, string? detail = null) =>
        new JsonObject
        {
            ["family"] = "facegen", ["class"] = cls, ["plugin"] = null, ["formid"] = formId, ["editorid"] = editorId,
            ["defining_master"] = formId[(formId.IndexOf(':') + 1)..], ["record_winner"] = winner, ["mesh_winner"] = mesh,
            ["tint_winner"] = tint, ["fix"] = fix, ["detail"] = detail,
        }.ToJsonString();

    private static List<HcFinding> Rows(params string[] rows) => HcCheck.Parse(rows).Findings;

    private static readonly List<string> Order = ["Skyrim.esm", "Update.esm", "Overhaul.esp", "Faces.esp"];

    // ---- analysis ----

    [Test]
    public static void A_split_bake_names_the_record_winner_and_both_file_winners_and_picks_the_winners_own_pair()
    {
        using var w = new World("NPC Overhaul", "Face Pack");
        w.Plugin("NPC Overhaul", "Overhaul.esp", "013BBC", "000B01");
        w.Loose("NPC Overhaul", Mesh("Skyrim.esm", "013BBC"), Head("overhaul mesh"));
        w.Loose("NPC Overhaul", Tint("Skyrim.esm", "013BBC"), "overhaul tint");
        w.Loose("Face Pack", Mesh("Skyrim.esm", "013BBC"), Head("pack mesh"));
        var r = DarkFace.Analyze(Rows(Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "overhaul.esp", "Face Pack (loose)", "NPC Overhaul (loose)",
            "Re-place BOTH halves from one source.")), w.V, Order);
        var c = r.Cases.Single();
        Assert.Equal("Overhaul.esp", c.RecordWinner, "the record winner in the load order's spelling");
        Assert.Equal("NPC Overhaul", c.RecordWinnerMod, "the mod that ships the record winner");
        Assert.Equal("Face Pack", c.Mesh.WinnerMod, "the head mesh's winner");
        Assert.Equal("NPC Overhaul", c.Tint.WinnerMod, "the tint's winner");
        Assert.True(c.WinnerMismatch, "the record winner's own face files lose: a mismatch");
        Assert.False(c.Changed, "houseCARL saw the same winners");
        Assert.Equal("override", c.FixKind, "a copy fixes it");
        Assert.Equal("NPC Overhaul", c.CopyFrom, "the record winner's own pair, not the highest pair");
        Assert.Equal(2, c.Copy!.Count, "both halves, from one source");
        Assert.True(c.Copy.All(x => x.FromMod == "NPC Overhaul" && x.Loose), "both copies from the overhaul, loose");
        Assert.Contains(@"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif", c.Mesh.Path, "the game's spelling of the head mesh");
        Assert.Contains("head mesh and the skin tint come from different mods", c.Diagnosis, "the diagnosis in plain words");
        Assert.Contains("ships its own face files in NPC Overhaul, but they lose to Face Pack", c.Diagnosis, "the mismatch in words");
        Assert.Contains("record winner's own pair", c.Fix, "the fix names the source");
        Assert.Contains("move NPC Overhaul below Face Pack", c.Fix, "the MO2 way too: both copies are loose");
        var md = DarkFace.Render(r);
        Assert.Contains("1 face whose head mesh and skin tint come from different mods", md, "the headline in words");
        Assert.Contains("Ysolda [013BBC:Skyrim.esm]", md, "the NPC by editor id and form id");
        Assert.Contains("Record winner: Overhaul.esp (NPC Overhaul)", md, "which plugin wins and from which mod");
    }

    [Test]
    public static void A_split_bake_without_the_winners_pair_takes_the_highest_mod_with_both_and_says_an_archive_cannot_be_reordered()
    {
        using var w = new World("Old Faces", "Archive Faces", "Loose Tint");
        w.Plugin(VirtualData.GameLayer, "Skyrim.esm", "000801");
        w.Loose("Old Faces", Mesh("Skyrim.esm", "000801"), Head("old mesh"));
        w.Loose("Old Faces", Tint("Skyrim.esm", "000801"), "old tint");
        w.Archive("Archive Faces", "Archive Faces.bsa", (Mesh("Skyrim.esm", "000801"), Head("bsa mesh")), (Tint("Skyrim.esm", "000801"), "bsa tint"));
        w.Loose("Loose Tint", Tint("Skyrim.esm", "000801"), "stray tint");
        var c = DarkFace.Analyze(Rows(Row("split_bake", "000801:Skyrim.esm", "Npc", "Skyrim.esm")), w.V, Order).Cases.Single();
        Assert.Equal("Old Faces", c.Mesh.WinnerMod, "loose beats archived: the old mod's mesh wins");
        Assert.Equal("Loose Tint", c.Tint.WinnerMod, "the later loose tint wins");
        Assert.Equal("Archive Faces", c.CopyFrom, "the highest-priority mod shipping both");
        Assert.True(c.Copy!.All(x => !x.Loose && x.Entry != null), "copied out of the archive");
        Assert.Contains("cannot do it here", c.Fix, "reordering cannot beat loose files with archived ones");
        Assert.False(c.WinnerMismatch, "Skyrim.esm's mod (the game's Data) ships no face files: no mismatch");
    }

    /// <summary>Crowded Streets, 22 Dec: a patch brings the record that wins and only head meshes; the base mod has both files,
    /// but its head was made for the record the patch replaces. That pair was copied over the right head.</summary>
    [Test]
    public static void A_head_that_does_not_fit_the_record_that_wins_is_never_copied()
    {
        using var w = new World("Crowded Streets", "Crowded Streets - HPH Faces", "Other Faces");
        w.Records("Crowded Streets", "Overhaul.esp", "Skyrim.esm", ["OldHair"], "000801", "000802", "000803");
        w.Records("Crowded Streets - HPH Faces", "Faces.esp", "Skyrim.esm", ["HphHair", "Brows"], "000801", "000802", "000803");
        foreach (var id in new[] { "000801", "000802", "000803" })
        {
            w.Loose("Crowded Streets", Mesh("Skyrim.esm", id), Head("base", "OldHair"));
            w.Loose("Crowded Streets", Tint("Skyrim.esm", id), "base tint");
        }
        w.Loose("Crowded Streets - HPH Faces", Mesh("Skyrim.esm", "000801"), Head("hph", "Brows", "HphHair"));   // wins and fits
        w.Loose("Crowded Streets - HPH Faces", Mesh("Skyrim.esm", "000802"), Head("hph", "Brows", "HphHair"));   // fits and loses
        w.Loose("Other Faces", Mesh("Skyrim.esm", "000802"), Head("other", "OtherHair"));
        w.Loose("Other Faces", Mesh("Skyrim.esm", "000803"), Head("other", "OtherHair"));                         // nothing fits
        var r = DarkFace.Analyze(Rows(Row("split_bake", "000801:Skyrim.esm", "Shown", "Faces.esp"), Row("split_bake", "000802:Skyrim.esm", "Loses", "Faces.esp"),
            Row("split_bake", "000803:Skyrim.esm", "Nobody", "Faces.esp"), Row("split_bake", "000804:Skyrim.esm", "Unknown", "Faces.esp")), w.V, Order);
        DarkFaceCase K(string name) => r.Cases.Single(c => c.EditorId == name);
        Assert.Equal(0, r.Fixable, "no head that fits comes with its tint: " + string.Join(", ", r.Cases.Select(c => $"{c.EditorId} from {c.CopyFrom}")));
        Assert.Equal(0, DarkFace.Plan(r, Path.Combine(w.Mods, "x"), false, []).ToWrite, "nothing copied");
        Assert.Contains("already fits the record in Faces.esp", K("Shown").Fix, "the head that shows is the right one");
        Assert.Contains("move Crowded Streets - HPH Faces below Other Faces", K("Loses").Fix, "the right head loses: the order in MO2");
        Assert.Contains("no mod has a head that fits", K("Nobody").Fix, "no head at all");
        Assert.Contains("Ctrl+F4", K("Nobody").Fix, "and what to do instead");
        Assert.Contains("cannot tell which head", K("Unknown").Fix, "no record read: not certain, nothing copied");
        Assert.Equal("Shown Loses Nobody Unknown", string.Join(" ", DarkFace.Plan(r, Path.Combine(w.Mods, "x"), false, []).Left!.Select(l => l.EditorId).OrderBy(n => "SLNU".IndexOf(n![0]))), "the page gets them by name");
    }

    /// <summary>Madesi, Talen-Jei and nine others of a real list: a hair mod's head has the parts and the face of the patch's
    /// head, only the hair is another mesh. The plan put the old hair back.</summary>
    [Test]
    public static void A_head_with_only_other_hair_is_meant_to_win_and_one_with_another_face_is_still_repaired()
    {
        string[] ids = ["000801", "000802", "000803", "000804", "000805", "000806"];
        (string, float[])[] patch = [("Face", [2f, 2.5f]), ("Hair", [2f])];
        using var w = new World("Patch", "Other Skin", "Hair Mod", "Skin Two", "Skin Three");
        w.Records("Patch", "Overhaul.esp", "Skyrim.esm", ["Face", "Hair"], ids);
        foreach (var id in ids)
        {
            w.Loose("Patch", Mesh("Skyrim.esm", id), Baked(patch));
            w.Loose("Patch", Tint("Skyrim.esm", id), "tint");
        }
        w.Loose("Other Skin", Tint("Skyrim.esm", "000804"), "another tint");
        w.Loose("Hair Mod", Mesh("Skyrim.esm", "000801"), Baked(("Hair", [2f, 2f, 2f]), ("Face", [2f, 2.5f])));
        // real: another face shape, a head without the record's parts, the skin of a third mod, a face Concord cannot read
        w.Loose("Hair Mod", Mesh("Skyrim.esm", "000802"), Baked(("Hair", [2f, 2f, 2f]), ("Face", [2f, 3f])));
        w.Loose("Hair Mod", Mesh("Skyrim.esm", "000803"), Baked(("ManHair", [2f]), ("Face", [2f, 2.5f])));
        w.Loose("Hair Mod", Mesh("Skyrim.esm", "000804"), Baked(("Hair", [2f, 2f, 2f]), ("Face", [2f, 2.5f])));
        w.Loose("Hair Mod", Mesh("Skyrim.esm", "000805"), Head("hair", "Face", "Hair"));
        // two other skins above the hair mod
        w.Loose("Hair Mod", Mesh("Skyrim.esm", "000806"), Baked(("Hair", [2f, 2f, 2f]), ("Face", [2f, 2.5f])));
        w.Loose("Skin Two", Tint("Skyrim.esm", "000806"), "a second tint");
        w.Loose("Skin Three", Tint("Skyrim.esm", "000806"), "a third tint");
        var r = DarkFace.Analyze(Rows([.. ids.Select(id => Row("split_bake", id + ":Skyrim.esm", "N" + id[5], "Overhaul.esp"))]), w.V, Order);
        DarkFaceCase K(int n) => r.Cases.Single(c => c.EditorId == "N" + n);
        Assert.True(K(1) is { Advisory: true, Copy: null }, "the hair mod's head stays: " + K(1).Fix);
        Assert.Contains("the same face", K(1).Diagnosis, "why it is no dark face");
        Assert.Contains("hide " + Mesh("Skyrim.esm", "000801"), K(1).Fix.Replace('\\', '/'), "and what to do if it is dark after all");
        foreach (var n in new[] { 2, 3, 5 }) Assert.True(K(n) is { Advisory: false, CopyFrom: "Patch" }, $"N{n} is repaired: {K(n).Fix}");
        Assert.True(K(4) is { Advisory: false, Copy: null, FixKind: "reorder" }, "only the skin is wrong, so the head is not replaced: " + K(4).Fix);
        Assert.Contains("move Patch below Other Skin", K(4).Fix, "what to do");
        Assert.Contains("in Skin Two and in Skin Three", K(6).Fix, "every skin that wins over the right one is hidden, not only the first");
        Assert.Equal("N2 N3 N5", string.Join(" ", DarkFace.Plan(r, Path.Combine(w.Mods, "x"), false, []).Items.Select(i => i.EditorId).Distinct().Order()), "the plan");
    }

    [Test]
    public static void Of_several_heads_that_fit_the_record_winners_product_comes_before_the_highest_mod()
    {
        using var w = new World("Crowded Streets", "Crowded Streets - Patch", "Other Faces", "Unfit Faces", "Stray Tint");
        w.Plugin("Crowded Streets - Patch", "Faces.esp", "000801", "000802");
        foreach (var (mod, hair) in new[] { ("Crowded Streets", "Hair"), ("Other Faces", "Hair"), ("Unfit Faces", "OtherHair") })
        {
            w.Loose(mod, Mesh("Skyrim.esm", "000801"), Head(mod, hair));
            w.Loose(mod, Tint("Skyrim.esm", "000801"), "tint");
        }
        w.Loose("Stray Tint", Tint("Skyrim.esm", "000801"), "stray");
        var row = Rows(Row("split_bake", "000801:Skyrim.esm", "N", "Faces.esp"));
        Assert.Equal("Crowded Streets", DarkFace.Analyze(row, w.V, Order).Cases.Single().CopyFrom, "the winner's product, not the highest");
        w.V.Files[Paths.Norm(Mesh("Skyrim.esm", "000801"))].RemoveAll(p => p.Layer == "Crowded Streets");
        Assert.Equal("Other Faces", DarkFace.Analyze(row, w.V, Order).Cases.Single().CopyFrom, "else the highest that fits");
    }

    [Test]
    public static void A_mod_that_only_reworks_many_skin_files_makes_no_dark_face_but_a_small_one_or_a_head_without_skin_does()
    {
        using var w = new World("Overhaul A", "Overhaul B", "Texture Output", "Small Tints", "Heads Only");
        var ids = Enumerable.Range(1, DarkFace.TexturePassFiles + 2).Select(i => $"000F{i:X2}").ToList();
        foreach (var id in ids)
        {
            w.Loose("Overhaul A", Mesh("Skyrim.esm", id), Head("mesh"));
            w.Loose("Overhaul A", Tint("Skyrim.esm", id), "tint");
            w.Loose("Texture Output", Tint("Skyrim.esm", id), "smaller tint");
            w.Loose("Overhaul A", Mesh("Update.esm", id), Head("mesh"));
            w.Loose("Overhaul A", Tint("Update.esm", id), "tint");
            w.Loose("Heads Only", Mesh("Update.esm", id), "head");           // as many files as the texture mod, but heads
        }
        w.Loose("Overhaul B", Mesh("Skyrim.esm", ids[1]), Head("b mesh"));         // a real split under the texture mod
        w.Loose("Overhaul B", Tint("Skyrim.esm", "000FF1"), "b tint");
        w.Loose("Overhaul A", Mesh("Skyrim.esm", "000FF0"), Head("mesh"));
        w.Loose("Overhaul A", Tint("Skyrim.esm", "000FF0"), "tint");
        w.Loose("Small Tints", Tint("Skyrim.esm", "000FF0"), "one stray tint");
        w.Plugin(VirtualData.GameLayer, "Skyrim.esm", [.. ids, "000FF0"]);
        w.Records(VirtualData.GameLayer, "Update.esm", "Update.esm", ["Hair"], [.. ids]);
        string Split(string id, string master = "Skyrim.esm") => Row("split_bake", $"{id}:{master}", "N" + id, "Skyrim.esm");
        var r = DarkFace.Analyze(Rows(Split(ids[0]), Split(ids[1]), Split("000FF0"), Split(ids[0], "Update.esm")), w.V, Order);
        DarkFaceCase K(string id, string master = "Skyrim.esm") => r.Cases.Single(c => c.FormId == $"{id}:{master}");
        Assert.Equal(DarkFace.TexturePass, K(ids[0]).Kind, "the texture mod works on Overhaul A's faces");
        Assert.True(K(ids[0]).Advisory && K(ids[0]).Copy == null, "nothing to do, nothing copied");
        Assert.Contains("is meant to win", K(ids[0]).Diagnosis, "why");
        Assert.Equal("split_bake", K(ids[1]).Kind, "past the texture mod the head is still another mod's");
        Assert.Equal("split_bake", K("000FF0").Kind, "one stray skin file is no texture mod");
        Assert.Equal("split_bake", K(ids[0], "Update.esm").Kind, "a new head without its skin file is a dark face, however many");
        Assert.Equal(3, r.Fixable, "what the plan counts");
    }

    [Test]
    public static void Each_face_kind_gets_its_own_diagnosis_and_fix()
    {
        using var w = new World("Mod A", "Mod B");
        w.Loose("Mod A", "Overhaul.esp", "plugin");
        w.Loose("Mod A", Tint("Skyrim.esm", "000A01"), "tint only");                      // mesh_absent
        w.Loose("Mod A", Mesh("Skyrim.esm", "000A02"), "mesh only");                      // tint_absent
        w.Loose("Mod B", Mesh("Skyrim.esm", "000A03"), Head("b mesh"));                          // stale, no winner pair
        w.Loose("Mod B", Tint("Skyrim.esm", "000A03"), "b tint");
        w.Loose("Mod B", Mesh("Gone.esp", "000A05"), "leftover");                          // foreign_index
        var r = DarkFace.Analyze(Rows(
            Row("bake_absent", "000A00:Skyrim.esm", "NoBake", "Overhaul.esp"),
            Row("mesh_absent", "000A01:Skyrim.esm", "NoMesh", "Overhaul.esp", null, "Mod A (loose)"),
            Row("tint_absent", "000A02:Skyrim.esm", "NoTint", "Overhaul.esp", "Mod A (loose)"),
            Row("stale_bake", "000A03:Skyrim.esm", "Stale", "Overhaul.esp", "Mod B (loose)", "Mod B (loose)", "Forward the appearance from the facegen owner's plugin, or re-bake.",
                "winner Overhaul.esp disagrees with the bake's own plugin Faces.esp on FaceMorph.EyesUpVsDown"),
            Row("foreign_index", "000A05:Gone.esp", null, null, "Mod B (loose)"),
            Row("family_split", "000A06:Skyrim.esm", "Benign", "Skyrim.esm"),
            Row("never_baked", "000A07:Skyrim.esm", "Preset", "Skyrim.esm", fix: "No bake expected.")), w.V, Order);
        DarkFaceCase K(string kind) => r.Cases.Single(c => c.Kind == kind);
        Assert.Equal(5, r.Open.Count, "the advisory kinds are not open");
        Assert.True(K("family_split").Advisory && K("never_baked").Advisory, "family_split and never_baked are advisory");
        Assert.Equal("rebake", K("bake_absent").FixKind, "no files: re-bake");
        Assert.Contains("No mod has this NPC's face files", K("bake_absent").Diagnosis, "bake_absent in words");
        Assert.Contains("Ctrl+F4", K("bake_absent").Fix, "how to re-bake");
        Assert.Equal("reinstall", K("mesh_absent").FixKind, "a half missing: reinstall");
        Assert.Contains("no mod has the head mesh", K("mesh_absent").Diagnosis, "mesh_absent in words");
        Assert.Contains("Reinstall Mod A", K("mesh_absent").Fix, "the mod whose tint is there");
        Assert.Contains("no mod has the skin tint", K("tint_absent").Diagnosis, "tint_absent in words");
        Assert.Equal("forward-or-rebake", K("stale_bake").FixKind, "the winner's mod ships no pair: forward or re-bake");
        Assert.Contains("baked for another version of the NPC", K("stale_bake").Diagnosis, "stale_bake in words");
        Assert.Contains("EyesUpVsDown", K("stale_bake").Diagnosis, "houseCARL's detail kept");
        Assert.Null(K("stale_bake").Copy, "no copy fixes a stale bake without the winner's pair");
        Assert.Equal("plugin-missing", K("foreign_index").FixKind, "face files for a plugin the list lacks");
        Assert.Contains("does not load", K("foreign_index").Diagnosis, "foreign_index in words");
        Assert.Equal("No bake expected.", K("never_baked").Fix, "an advisory case keeps houseCARL's sentence");
        Assert.Equal("stale_bake|bake_absent|mesh_absent|tint_absent|foreign_index", string.Join("|", r.Open.Select(c => c.Kind)), "the worst kinds first");
        var md = DarkFace.Render(r);
        Assert.Contains("5 face(s) to fix", md, "the open count");
        Assert.Contains("2 more need nothing", md, "the advisory count");
        Assert.False(md.Contains("## Benign"), "advisory cases only with --all");
        Assert.Contains("## Benign", DarkFace.Render(r, all: true), "--all lists them");
        var capped = DarkFace.Render(r, limit: 2);
        Assert.Contains("... 3 more: 'concord darkface status --all'", capped, "a long list is capped and says how to see the rest");
        Assert.False(capped.Contains("## NoTint"), "a case past the cap is not listed");
        Assert.Contains("## Where they come from", md, "the mod combinations the open faces come from");
        Assert.Contains("- 1 face missing its skin tint: record Overhaul.esp, head mesh Mod A, tint no mod", md, "one combination in words");
    }

    [Test]
    public static void A_stale_bake_whose_record_winner_ships_a_losing_pair_is_fixed_by_that_pair()
    {
        using var w = new World("NPC Overhaul", "Face Pack");
        w.Plugin("NPC Overhaul", "Overhaul.esp", "013BBC", "000B01");
        w.Loose("NPC Overhaul", Mesh("Skyrim.esm", "000B01"), Head("overhaul mesh"));
        w.Loose("NPC Overhaul", Tint("Skyrim.esm", "000B01"), "overhaul tint");
        w.Loose("Face Pack", Mesh("Skyrim.esm", "000B01"), Head("pack mesh"));
        w.Loose("Face Pack", Tint("Skyrim.esm", "000B01"), "pack tint");
        var c = DarkFace.Analyze(Rows(Row("stale_bake", "000B01:Skyrim.esm", "Stale", "Overhaul.esp", "Face Pack (loose)", "Face Pack (loose)")), w.V, Order).Cases.Single();
        Assert.True(c.WinnerMismatch, "the winner's pair loses to the face pack");
        Assert.Equal("override", c.FixKind, "the winner's own pair fixes it");
        Assert.Equal("NPC Overhaul", c.CopyFrom, "copied from the record winner's mod");
        Assert.Contains("ships a bake made for its record", c.Fix, "why that pair");
    }

    [Test]
    public static void Winners_that_moved_since_hccheck_are_flagged()
    {
        using var w = new World("Mod A", "Mod B");
        w.Loose("Mod A", Mesh("Skyrim.esm", "000C01"), "a");
        w.Loose("Mod B", Tint("Skyrim.esm", "000C01"), "b");
        var same = DarkFace.Analyze(Rows(Row("split_bake", "000C01:Skyrim.esm", "N", "Skyrim.esm", "Mod A (loose)", "Mod B (loose)")), w.V, Order);
        Assert.False(same.Cases.Single().Changed, "the same winners: not changed");
        var moved = DarkFace.Analyze(Rows(Row("split_bake", "000C01:Skyrim.esm", "N", "Skyrim.esm", "Mod C (loose)", "Mod B (loose)")), w.V, Order);
        Assert.True(moved.Cases.Single().Changed, "another mesh winner now: changed");
        Assert.Contains("run 'concord hccheck' again", string.Join("\n", moved.Notes), "the note says to check again");
        w.V.LayerDirs[DarkFace.DefaultModName] = Path.Combine(w.Mods, DarkFace.DefaultModName);
        w.Loose(DarkFace.DefaultModName, Mesh("Skyrim.esm", "000C01"), "a");
        w.Loose(DarkFace.DefaultModName, Tint("Skyrim.esm", "000C01"), "b");
        var fixedNow = DarkFace.Analyze(Rows(Row("split_bake", "000C01:Skyrim.esm", "N", "Skyrim.esm", "Mod A (loose)", "Mod B (loose)")), w.V, Order).Cases.Single();
        Assert.True(fixedNow.Changed && !fixedNow.WinnerMismatch, "the override mod wins both: changed, no mismatch");
        Assert.Contains("wins both files now", fixedNow.Fix, "says the override already fixed it");
        var archive = DarkFace.Analyze(Rows(Row("split_bake", "000C01:Skyrim.esm", "N", "Skyrim.esm", "Mod A (loose)", "Mod B (loose)")), w.V, Order, complete: false);
        Assert.Contains("ten findings per plugin", string.Join("\n", archive.Notes), "an incomplete source is named");
    }

    [Test]
    public static void An_npc_is_found_by_form_id_plugin_pipe_id_bare_hex_or_editor_id()
    {
        using var w = new World("Mod A");
        var r = DarkFace.Analyze(Rows(Row("bake_absent", "013BBC:Skyrim.esm", "Ysolda", "Skyrim.esm"), Row("bake_absent", "000D01:Update.esm", "YsoldaTwin", "Update.esm")), w.V, Order);
        Assert.Equal("Ysolda", DarkFace.Find(r, "013bbc:skyrim.esm").Single().EditorId, "a form id, any case");
        Assert.Equal("Ysolda", DarkFace.Find(r, "Skyrim.esm|00013BBC").Single().EditorId, "Plugin|id");
        Assert.Equal("Ysolda", DarkFace.Find(r, "13BBC").Single().EditorId, "a bare hex id");
        Assert.Equal("Ysolda", DarkFace.Find(r, "ysolda").Single().EditorId, "an exact editor id first");
        Assert.Equal(2, DarkFace.Find(r, "Ysol").Count, "a part of an editor id: every match");
        Assert.Equal(0, DarkFace.Find(r, "000E00:Skyrim.esm").Count, "an NPC not listed: none");
    }

    private static byte[] Sub(string sig, byte[] data) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)data.Length), .. data];
    private static byte[] Rec(string sig, uint formId, byte[] data) =>
        [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((uint)data.Length), 0, 0, 0, 0, .. BitConverter.GetBytes(formId), .. new byte[8], .. data];
    private static byte[] NpcPlugin(params uint[] npcs)
    {
        var body = npcs.SelectMany(n => Rec("NPC_", n, [])).ToArray();
        byte[] header = [.. Sub("HEDR", new byte[12]), .. Sub("MAST", [.. "Skyrim.esm"u8, 0]), .. Sub("DATA", new byte[8])];
        return [.. Rec("TES4", 0, header), .. "GRUP"u8, .. BitConverter.GetBytes((uint)(24 + body.Length)), .. "NPC_"u8, .. new byte[12], .. body];
    }

    [Test]
    public static void Concords_own_look_finds_the_record_winner_from_the_plugins_and_classifies_the_files()
    {
        using var w = new World("NPC Overhaul", "Face Pack");
        var overhaul = w.Loose("NPC Overhaul", "Overhaul.esp", "");
        File.WriteAllBytes(overhaul, NpcPlugin(0x00013BBC));
        var faces = w.Loose("Face Pack", "Faces.esp", "");
        File.WriteAllBytes(faces, NpcPlugin(0x00000123));
        w.Loose("NPC Overhaul", Mesh("Skyrim.esm", "013BBC"), "m");
        w.Loose("Face Pack", Tint("Skyrim.esm", "013BBC"), "t");
        var c = Assert.NotNull(DarkFace.Look("13BBC:Skyrim.esm", null, w.V, Order), "a form id gives a look");
        Assert.True(c.Live, "Concord's own look");
        Assert.Equal("013BBC:Skyrim.esm", c.FormId, "the form id spelled as houseCARL spells it");
        Assert.Equal("Overhaul.esp", c.RecordWinner, "the last active plugin carrying the NPC wins");
        Assert.Equal("split_bake", c.Kind, "mesh and tint from two mods");
        Assert.Null(DarkFace.Look("not a form id", null, w.V, Order), "no form id: no look");
        w.Loose("NPC Overhaul", Tint("Skyrim.esm", "013BBC"), "t2");
        w.Loose("Face Pack", Tint("Skyrim.esm", "013BBC"), "t3"); // the pack still wins the tint
        Assert.Equal("split_bake", DarkFace.Look("013BBC:Skyrim.esm", null, w.V, Order)!.Kind, "still split");
        Assert.Equal("bake_absent", DarkFace.Look("000999:Skyrim.esm", null, w.V, Order)!.Kind, "no files at all");
        Assert.Equal("foreign_index", DarkFace.Look("000999:Absent.esp", null, w.V, Order)!.Kind, "a master the list does not load");
    }

    // ---- the override mod ----

    private static Dictionary<string, string> Hashes(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => DarkFace.HashOf(File.ReadAllBytes(f)), StringComparer.OrdinalIgnoreCase);

    [Test]
    public static void Plan_apply_and_undo_copy_pairs_into_the_override_folder_only_and_never_touch_a_source_mod()
    {
        using var w = new World("NPC Overhaul", "Face Pack", "Archive Faces", "Loose Tint");
        w.Plugin("NPC Overhaul", "Overhaul.esp", "013BBC", "000B01");
        w.Loose("NPC Overhaul", Mesh("Skyrim.esm", "013BBC"), Head("overhaul mesh"));
        w.Loose("NPC Overhaul", Tint("Skyrim.esm", "013BBC"), "overhaul tint");
        w.Loose("Face Pack", Mesh("Skyrim.esm", "013BBC"), Head("pack mesh"));
        w.Archive("Archive Faces", "Archive Faces.bsa", (Mesh("Skyrim.esm", "000801"), Head("bsa mesh")), (Tint("Skyrim.esm", "000801"), "bsa tint"));
        w.Loose("Loose Tint", Tint("Skyrim.esm", "000801"), "stray tint");
        w.Plugin(VirtualData.GameLayer, "Skyrim.esm", "000801");
        var report = DarkFace.Analyze(Rows(
            Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "Overhaul.esp"),
            Row("split_bake", "000801:Skyrim.esm", "Archived", "Skyrim.esm"),
            Row("bake_absent", "000A00:Skyrim.esm", "NoBake", "Overhaul.esp")), w.V, Order);
        var before = Hashes(w.Mods);
        var modDir = Path.Combine(w.Mods, DarkFace.DefaultModName);
        var plan = DarkFace.Plan(report, modDir, false, []);
        Assert.Equal(4, plan.ToWrite, "two pairs to write");
        Assert.True(plan.Items.All(i => i.Action == "add"), "all new");
        Assert.Equal(1, plan.NotByCopy.Count, "the missing bake is no copy");
        Assert.Contains("NoBake", plan.NotByCopy[0], "named with its fix");
        Assert.False(Directory.Exists(modDir), "a plan writes nothing");
        Assert.Contains("would be made", DarkFace.RenderPlan(plan), "the preview says the folder is new");
        Assert.Equal(plan.Key, DarkFace.Plan(report, modDir, false, []).Key, "the same state: the same key");

        var journalDir = Path.Combine(w.Root, "ws", "journal");
        var j = DarkFace.Apply(plan, Path.Combine(journalDir, "1.json"), Path.Combine(w.Root, "ws", "backups", "1"));
        Assert.Equal(4, j.Files.Count, "four files written");
        Assert.True(j.CreatedDir && j.CreatedMeta, "apply made the folder and its meta.ini");
        Assert.Equal(Head("overhaul mesh"), File.ReadAllText(Path.Combine(modDir, @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif")), "the winner's mesh copied");
        Assert.Equal("bsa tint", File.ReadAllText(Path.Combine(modDir, @"textures\actors\character\FaceGenData\FaceTint\Skyrim.esm\00000801.dds")), "a tint copied out of the archive");
        Assert.Contains("Made by Concord darkface", File.ReadAllText(Path.Combine(modDir, "meta.ini")), "the meta.ini marks the folder");
        foreach (var (f, h) in before) Assert.Equal(h, DarkFace.HashOf(File.ReadAllBytes(f)), $"a source file is unchanged: {f}");
        Assert.Equal(before.Count + 5, Hashes(w.Mods).Count, "only the override folder's five files are new");
        Assert.NotNull(Json.Read<FaceJournal>(Path.Combine(journalDir, "1.json")), "the journal is on disk");

        // in place: a new plan has nothing to write
        var again = DarkFace.Plan(report, modDir, true, [j]);
        Assert.Equal(0, again.ToWrite, "every pair already in place");
        Assert.True(again.Items.All(i => i.Action == "same"), "same");

        // a changed source: Concord's own copy is replaced (backed up); a file Concord did not write blocks the pair
        File.WriteAllText(w.V.Files[Paths.Norm(Mesh("Skyrim.esm", "013BBC"))].First(p => p.Layer == "NPC Overhaul").FullPath, Head("overhaul mesh v2"));
        var stranger = Path.Combine(modDir, @"textures\actors\character\FaceGenData\FaceTint\Skyrim.esm\00000801.dds");
        File.WriteAllText(stranger, "hand placed");
        var third = DarkFace.Plan(report, modDir, true, [j]);
        Assert.True(plan.Key != third.Key, "a changed source or target: another key");
        Assert.Equal("replace", third.Items.Single(i => i.Rel.EndsWith("00013BBC.nif")).Action, "Concord's earlier copy: replace");
        Assert.True(third.Items.Where(i => i.FormId == "000801:Skyrim.esm").All(i => i.Action == "blocked"), "a stranger's file blocks the whole pair");
        Assert.Contains("left alone", DarkFace.RenderPlan(third), "blocked in words");
        var j2 = DarkFace.Apply(third, Path.Combine(journalDir, "2.json"), Path.Combine(w.Root, "ws", "backups", "2"));
        Assert.Equal(1, j2.Files.Count, "only the replaced mesh written");
        Assert.Equal("hand placed", File.ReadAllText(stranger), "the stranger's file is untouched");
        Assert.Equal(Head("overhaul mesh v2"), File.ReadAllText(Path.Combine(modDir, @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif")), "the new copy");

        // undo, newest first: the earlier copy comes back; then the first apply goes, a changed file stays
        var (u2, lines2) = DarkFace.Undo(j2);
        Assert.True(u2.Undone, "marked undone");
        Assert.Contains("put back the earlier copy", string.Join("\n", lines2), "the backup restored");
        Assert.Equal(Head("overhaul mesh"), File.ReadAllText(Path.Combine(modDir, @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif")), "the earlier copy is back");
        var (_, lines1) = DarkFace.Undo(j);
        Assert.Contains("LEFT (changed since apply)", string.Join("\n", lines1), "the hand-placed file is left and named");
        Assert.True(File.Exists(stranger), "a changed file survives undo");
        Assert.False(File.Exists(Path.Combine(modDir, @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif")), "Concord's copy removed");
        Assert.True(Directory.Exists(modDir), "the folder stays while a file it did not write is in it");
        File.Delete(stranger);
        var (_, lines3) = DarkFace.Undo(j);
        Assert.Contains("removed the folder Concord made", string.Join("\n", lines3), "the empty folder goes on a second undo");
        Assert.False(Directory.Exists(modDir), "no override folder left");
        foreach (var (f, h) in before.Where(kv => !kv.Key.Contains("Overhaul\\meshes", StringComparison.OrdinalIgnoreCase)))
            Assert.Equal(h, DarkFace.HashOf(File.ReadAllBytes(f)), $"a source file is unchanged after undo: {f}");
    }

    // ---- the command line ----

    private static string Ws(Sandbox sb, string rel) => Path.Combine(sb.Ws, rel);

    [Test]
    public static void The_darkface_command_reports_explains_previews_applies_only_the_preview_and_undoes()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/NPC Overhaul/" + Mesh("Skyrim.esm", "013BBC")] = Head("overhaul mesh"),
            ["mods/NPC Overhaul/" + Tint("Skyrim.esm", "013BBC")] = "overhaul tint",
            ["mods/Face Pack/" + Mesh("Skyrim.esm", "013BBC")] = Head("pack mesh"),
        });
        // the plugin after the sandbox's own steps; the profile's modlist: Face Pack above NPC Overhaul
        File.WriteAllBytes(Path.Combine(sb.Root, @"mods\NPC Overhaul\Overhaul.esp"), FacePlugin("Skyrim.esm", ["Hair"], "013BBC"));
        sb.Write("profiles/Test/plugins.txt", "*Overhaul.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nOverhaul.esp\n");
        sb.Write("profiles/Test/modlist.txt", "+Face Pack\n+NPC Overhaul\n+Config Mod\n+Dll Mod\n");
        var (none, noneText) = sb.Run("darkface", "status");
        Assert.Equal(1, none, "no face check yet: " + noneText);
        // said before any mod is looked at (4,000 mods took 5 s for this one line): even with a mod list nobody can read
        using (File.Open(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.True(sb.Run("darkface", "status").Item2.Contains("no face check yet"), "the face check is asked for first");
        Assert.Contains("run 'concord hccheck' first", noneText, "says what to run");
        Json.Write(Ws(sb, @"cache\housecarl\hc_check_store_facegen.json"), new HcCheck.FaceStore("s", [], [],
        [
            Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "overhaul.esp", "Face Pack (loose)", "NPC Overhaul (loose)", "Re-place BOTH halves from one source."),
            Row("bake_absent", "000A00:Skyrim.esm", "NoBake", "Overhaul.esp"),
        ]));
        var (code, text) = sb.Run("darkface", "status");
        Assert.Equal(0, code, "status: " + text);
        Assert.Contains("2 face(s) to fix", text, "both open");
        Assert.Contains("Record winner: Overhaul.esp (NPC Overhaul)", text, "the plugin and its mod");
        Assert.Contains("Head mesh: Face Pack (loose)", text, "the mesh winner");
        var (jc, json) = sb.Run("darkface", "status", "--json");
        Assert.Equal(0, jc, json);
        var o = JsonNode.Parse(json)!;
        Assert.Equal(2, o["open"]!.GetValue<int>(), "JSON open count");
        Assert.Equal("override", o["cases"]![0]!["fix_kind"]!.GetValue<string>(), "snake case JSON with the fix kind");
        var (ec, explain) = sb.Run("darkface", "explain", "Ysolda");
        Assert.Equal(0, ec, explain);
        Assert.Contains("## Ysolda [013BBC:Skyrim.esm]", explain, "the NPC explained");
        var (lc, look) = sb.Run("darkface", "explain", "Skyrim.esm|000123");
        Assert.Equal(0, lc, look);
        Assert.Contains("Concord's own look", look, "an unlisted NPC: Concord's look");
        Assert.Equal(1, sb.Run("darkface", "explain", "NobodyAtAll").Code, "an unknown editor id fails");

        Assert.False(Concord.Cli.Program.Writes(["darkface", "status"]) || Concord.Cli.Program.Writes(["darkface", "plan"]) ||
                     Concord.Cli.Program.Writes(["darkface", "explain", "x"]), "status / explain / plan take no lock");
        Assert.True(Concord.Cli.Program.Writes(["darkface", "apply"]) && Concord.Cli.Program.Writes(["darkface", "undo"]), "apply / undo take the lock");

        var modDir = Path.Combine(sb.Root, "mods", DarkFace.DefaultModName);
        // the writes refuse beside MO2 or the game (lane w021-winwrite); the sandbox has neither
        var keepRun = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => [];
        try {
        var (ac, applyText) = sb.Run("darkface", "apply");
        Assert.Equal(1, ac, "no preview: refused - " + applyText);
        Assert.Contains("run 'concord darkface plan' first", applyText, "says to preview");
        Assert.False(Directory.Exists(modDir), "nothing written without a preview");
        var (pc, planText) = sb.Run("darkface", "plan");
        Assert.Equal(0, pc, planText);
        Assert.Contains("preview only", planText, "a preview");
        Assert.True(File.Exists(Ws(sb, @"state\darkface\plan.md")), "the preview file");
        Assert.False(Directory.Exists(modDir), "plan writes no mod");
        // the list changes after the preview: apply refuses
        sb.Write("mods/NPC Overhaul/" + Mesh("Skyrim.esm", "013BBC"), Head("overhaul mesh, rebuilt and longer"));
        var (sc, stale) = sb.Run("darkface", "apply");
        Assert.Equal(1, sc, "a changed source after the preview: refused - " + stale);
        Assert.Contains("changed since the preview", stale, "says why");
        Assert.Equal(0, sb.Run("darkface", "plan").Code, "preview again");
        var (okc, applied) = sb.Run("darkface", "apply");
        Assert.Equal(0, okc, applied);
        Assert.Contains("enable 'Concord - FaceGen Fixes'", applied, "says to enable the mod");
        Assert.Equal(Head("overhaul mesh, rebuilt and longer"), File.ReadAllText(Path.Combine(modDir, @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif")), "the previewed copy");
        Assert.Equal(Head("pack mesh"), File.ReadAllText(Path.Combine(sb.Root, "mods", "Face Pack", Mesh("Skyrim.esm", "013BBC"))), "the face pack untouched");
        Assert.Equal(1, sb.Run("darkface", "apply").Code, "one preview, one apply");
        using (new FileStream(Path.Combine(modDir, @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BBC.nif"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (hc, held) = sb.Run("darkface", "undo");
            Assert.Equal(1, hc, "a file in use: " + held);
            Assert.Contains("the undo is not finished", held, "says to run it again");
        }
        var (uc, undone) = sb.Run("darkface", "undo");
        Assert.Equal(0, uc, undone);
        Assert.False(Directory.Exists(modDir), "undo removes the folder it made");
        Assert.Contains("nothing to undo", sb.Run("darkface", "undo").Text, "a second undo has nothing");
        Assert.Contains("ledger entry ", applied, "the apply names its ledger entry");
        Assert.Contains("ledger entry ", undone, "and the undo its own");
        Assert.Equal("patch revert", string.Join(" ", Ledger.Read(Ws(sb, @"ledger\changes.jsonl")).Select(e => e.Kind)), "both in the ledger");
        Concord.Cli.Program.RunningNow = () => new HashSet<string> { "SkyrimSE" };
        Assert.Equal(0, sb.Run("darkface", "plan").Code, "a preview beside the game is fine");
        var (bc, beside) = sb.Run("darkface", "apply");
        Assert.Equal(1, bc, "an apply beside the game: refused - " + beside);
        Assert.Contains("SkyrimSE is running", beside, "says why");
        Assert.False(Directory.Exists(modDir), "nothing written beside the game");
        }
        finally { Concord.Cli.Program.RunningNow = keepRun; }

        // --mod naming a mod Concord did not make: refused
        var (mc, mine) = sb.Run("darkface", "plan", "--mod", "Face Pack");
        Assert.Equal(1, mc, "another mod's folder: refused - " + mine);
        Assert.Contains("never writes into another mod", mine, "says why");
        Assert.Equal(1, sb.Run("darkface", "plan", "--mod", "..\\x").Code, "a path as mod name: refused");
        Assert.Contains("usage: concord darkface", sb.Run("darkface", "explain").Text, "explain needs an NPC");
    }

    /// <summary>An override mod that is on but above the mod whose head wins changes nothing in the game: the check after the
    /// write sees that and takes the files back.</summary>
    [Test]
    public static void An_apply_that_leaves_the_face_dark_is_taken_back_and_says_why()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/NPC Overhaul/" + Mesh("Skyrim.esm", "013BBC")] = Head("overhaul"),
            ["mods/NPC Overhaul/" + Tint("Skyrim.esm", "013BBC")] = "overhaul tint",
            ["mods/Face Pack/" + Mesh("Skyrim.esm", "013BBC")] = Head("pack", "OtherHair"),
            [$"mods/{DarkFace.DefaultModName}/meta.ini"] = "comments=Made by Concord darkface",
        });
        File.WriteAllBytes(Path.Combine(sb.Root, @"mods\NPC Overhaul\Overhaul.esp"), FacePlugin("Skyrim.esm", ["Hair"], "013BBC"));
        sb.Write("profiles/Test/plugins.txt", "*Overhaul.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nOverhaul.esp\n");
        sb.Write("profiles/Test/modlist.txt", $"+Face Pack\n+{DarkFace.DefaultModName}\n+NPC Overhaul\n+Config Mod\n+Dll Mod\n");
        Json.Write(Ws(sb, @"cache\housecarl\hc_check_store_facegen.json"), new HcCheck.FaceStore("s", [], [],
            [Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "overhaul.esp")]));
        var keepRun = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => [];
        try
        {
            Assert.Equal(0, sb.Run("darkface", "plan").Code, "a preview");
            var (code, text) = sb.Run("darkface", "apply");
            Assert.Equal(1, code, "the face pack's head still wins: " + text);
            Assert.Contains("Face Pack still wins over", text, "says who");
            Assert.Contains("to the bottom of the left list", text, "and what to do");
            Assert.Equal(1, Directory.GetFiles(Path.Combine(sb.Root, "mods", DarkFace.DefaultModName), "*", SearchOption.AllDirectories).Length, "only the meta.ini is left");
            Assert.Contains("nothing to undo", sb.Run("darkface", "undo").Text, "the journal is closed");
            sb.Write("profiles/Test/modlist.txt", $"+{DarkFace.DefaultModName}\n+Face Pack\n+NPC Overhaul\n+Config Mod\n+Dll Mod\n");
            Assert.Equal(0, sb.Run("darkface", "plan").Code, "again");
            (code, text) = sb.Run("darkface", "apply");
            Assert.Equal(0, code, "at the bottom it wins: " + text);
        }
        finally { Concord.Cli.Program.RunningNow = keepRun; }
    }

    /// <summary>Writer audit 22 Dec: an apply that stops half way takes back what it wrote; an undo that meets a file in use
    /// stays open and finishes on the next run.</summary>
    [Test]
    public static void An_apply_that_stops_is_taken_back_and_an_undo_can_be_finished_later()
    {
        using var w = new World("NPC Overhaul", "Face Pack");
        w.Plugin("NPC Overhaul", "Overhaul.esp", "013BBC", "000B01");
        w.Loose("NPC Overhaul", Mesh("Skyrim.esm", "013BBC"), Head("overhaul mesh"));
        w.Loose("NPC Overhaul", Tint("Skyrim.esm", "013BBC"), "overhaul tint");
        w.Loose("Face Pack", Mesh("Skyrim.esm", "013BBC"), Head("pack mesh"));
        var report = DarkFace.Analyze(Rows(Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "Overhaul.esp")), w.V, Order);
        var modDir = Path.Combine(w.Mods, DarkFace.DefaultModName);
        var plan = DarkFace.Plan(report, modDir, false, []);
        Assert.Equal(2, plan.ToWrite, "a mesh and a tint");
        var (journal, backups) = (Path.Combine(w.Root, "ws", "journal"), Path.Combine(w.Root, "ws", "backups"));
        var last = plan.Items[^1].Source!;
        var kept = File.ReadAllBytes(last);
        File.Delete(last);
        string? why = null;
        try { DarkFace.Apply(plan, Path.Combine(journal, "1.json"), Path.Combine(backups, "1")); }
        catch (IOException e) { why = e.Message; }
        Assert.Contains("taken back", why ?? "", "says what happened to the first file");
        Assert.False(Directory.Exists(modDir), "nothing left of it");
        Assert.True(Json.Read<FaceJournal>(Path.Combine(journal, "1.json"))!.Undone, "nothing left to undo");

        File.WriteAllBytes(last, kept);
        var j = DarkFace.Apply(plan, Path.Combine(journal, "2.json"), Path.Combine(backups, "2"));
        FaceJournal open;
        using (new FileStream(Path.Combine(modDir, plan.Items[0].Rel), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            (open, var lines) = DarkFace.Undo(j);
            Assert.False(open.Undone, "not finished");
            Assert.Contains(DarkFace.InUse, string.Join("\n", lines), "the file in use is named");
        }
        Assert.True(DarkFace.Undo(open).Journal.Undone, "finished");
        Assert.False(Directory.Exists(modDir), "all gone");
    }
}
