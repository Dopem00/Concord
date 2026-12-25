using System.Text;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>Advice on faces that nobody can follow, or that is not true (a reader of 0.2.3 found it, 25 Dec 2026).</summary>
public static partial class DarkFaceTests
{
    [Test]
    public static void No_advice_to_move_the_games_own_folder()
    {
        using var w = new World("Overhaul", "Faces");
        w.Plugin("Overhaul", "Overhaul.esp", "013BBC");
        // the head that fits lies loose in the game's Data folder, without a skin tint; a mod with another head wins
        w.Loose(VirtualData.GameLayer, Mesh("Skyrim.esm", "013BBC"), Head("game"));
        w.Loose("Overhaul", Tint("Skyrim.esm", "013BBC"), "tint");
        w.Loose("Faces", Mesh("Skyrim.esm", "013BBC"), Head("other", "Wig"));
        var c = DarkFace.Analyze(Rows(Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "Overhaul.esp")), w.V, Order).Cases.Single();
        Assert.False(c.Fix.Contains("move the game's Data folder") || c.Fix.Contains("below the game"), "the game's folder is not in MO2's left list: " + c.Fix);
        Assert.True(c.Fix.Contains("hide") || c.Copy != null, "a way that can be gone: " + c.Fix);
    }

    [Test]
    public static void An_npc_that_takes_its_face_from_another_needs_no_files()
    {
        using var w = new World("Game");
        File.WriteAllBytes(w.Loose("Game", "Skyrim.esm", ""), [.. Rec("TES4", 0, Sub("HEDR", new byte[12])),
            .. Group("RACE", Rec("RACE", 0xF000, Sub("EDID", [.. "R"u8, 0]))), .. Npc([], 1)]);
        var c = DarkFace.Look("000801:Skyrim.esm", null, w.V, Order);
        Assert.False(c!.Diagnosis.Contains("so the game draws a dark or grey face"), "its template gives it the face");
        Assert.Equal("none", c.FixKind, c.Fix);
    }

    [Test]
    public static void A_wolf_has_no_face_files()
    {
        using var w = new World("Game");
        File.WriteAllBytes(w.Loose("Game", "Skyrim.esm", ""), [.. Rec("TES4", 0, Sub("HEDR", new byte[12])),
            .. Group("RACE", Rec("RACE", 0xF000, Sub("EDID", [.. "WolfRace"u8, 0]))), .. Npc([], 0)]);
        var c = DarkFace.Look("000801:Skyrim.esm", null, w.V, Order);
        Assert.False(c!.Fix.Contains("re-bake"), "a creature with no head parts: nothing to bake");
        Assert.Equal("none", c.FixKind, c.Fix);
    }

    [Test]
    public static void A_plugin_that_cannot_be_read_gives_no_advice_to_copy()
    {
        using var w = new World("Overhaul", "Broken", "Faces");
        w.Plugin("Overhaul", "Overhaul.esp", "013BBC");
        File.WriteAllBytes(w.Loose("Broken", "Faces.esp", ""), Encoding.ASCII.GetBytes("no plugin at all, only words, more than 24"));
        foreach (var m in new[] { "Overhaul", "Faces" }) w.Loose(m, Mesh("Skyrim.esm", "013BBC"), Head(m));
        w.Loose("Overhaul", Tint("Skyrim.esm", "013BBC"), "tint");
        var c = DarkFace.Analyze(Rows(Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "Overhaul.esp")), w.V, Order).Cases.Single();
        Assert.True(c.Copy == null && c.Fix.Contains("Faces.esp"), "it says which plugin could not be read");
    }

    [Test]
    public static void A_damaged_head_mesh_is_no_head()
    {
        using var w = new World("Overhaul", "Faces");
        w.Plugin("Overhaul", "Overhaul.esp", "013BBC");
        w.Loose("Overhaul", Mesh("Skyrim.esm", "013BBC"), Head("x")[..90]);
        w.Loose("Overhaul", Tint("Skyrim.esm", "013BBC"), "tint");
        w.Loose("Faces", Mesh("Skyrim.esm", "013BBC"), Head("y", "Wig"));
        var c = DarkFace.Analyze(Rows(Row("split_bake", "013BBC:Skyrim.esm", "Ysolda", "Overhaul.esp")), w.V, Order).Cases.Single();
        Assert.Null(c.Copy, "half a file is not copied");
    }
}
