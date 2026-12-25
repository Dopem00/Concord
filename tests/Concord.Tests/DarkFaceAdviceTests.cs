using System.Text;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>What Concord says about a stale bake: a head that fits a record whose face is the same is only to be looked at in
/// the game; a head that does not fit, a face that really differs, or a case Concord cannot tell keeps its advice.</summary>
public static partial class DarkFaceTests
{
    private const uint Hair = 0xF100, Eyes = 0xF101, Wig = 0xF102, Paint = 0xF103;

    private static byte[] Form(uint id) => BitConverter.GetBytes(id);
    private static byte[] Floats(params float[] f) => f.SelectMany(BitConverter.GetBytes).ToArray();
    private static byte[] Slider(int at, float value)
    {
        var f = new float[19];
        f[at] = value;
        return Sub("NAM9", Floats(f));
    }
    private static byte[] Names(params uint[] parts) => parts.SelectMany(p => Sub("PNAM", Form(p))).ToArray();
    private static byte[] Group(string sig, byte[] body) =>
        [.. "GRUP"u8, .. BitConverter.GetBytes((uint)(24 + body.Length)), .. Encoding.ASCII.GetBytes(sig), .. new byte[12], .. body];
    private static byte[] Npc(byte[] face, uint template) => Group("NPC_", Rec("NPC_", 0x801,
        [.. Sub("ACBS", [.. new byte[18], .. BitConverter.GetBytes((ushort)template), .. new byte[4]]), .. template != 0 ? Sub("TPLT", Form(0x802)) : [], .. Sub("RNAM", Form(0xF000)), .. face]));

    /// <summary>NPC 000801 of Skyrim.esm, whose race gives Hair and Eyes, with one face in Skyrim.esm (whose bake it is) and
    /// another in Overhaul.esp, which wins. Wig is another hair, Paint a part without a mesh. One mod has the head and the tint.</summary>
    private static DarkFaceCase Stale(byte[] bake, byte[] winner, string[]? shapes = null, string? on = "Skyrim.esm on something",
        string meshSeen = "Faces (loose)", uint template = 0, byte[]? after = null)
    {
        using var w = new World("Game", "Overhaul", "Faces");
        byte[] Part(uint id, string name, uint kind, bool mesh = true) =>
            Rec("HDPT", id, [.. Sub("EDID", [.. Encoding.ASCII.GetBytes(name), 0]), .. Sub("PNAM", Form(kind)), .. mesh ? Sub("MODL", [.. "a.nif"u8, 0]) : []]);
        File.WriteAllBytes(w.Loose("Game", "Skyrim.esm", ""), [.. Rec("TES4", 0, Sub("HEDR", new byte[12])),
            .. Group("HDPT", [.. Part(Hair, "Hair", 3), .. Part(Eyes, "Eyes", 2), .. Part(Wig, "Wig", 3), .. Part(Paint, "Paint", 6, false)]),
            .. Group("RACE", Rec("RACE", 0xF000, [.. Sub("EDID", [.. "R"u8, 0]), .. Sub("NAM0", []), .. Sub("MNAM", []), .. Sub("HEAD", Form(Hair)), .. Sub("HEAD", Form(Eyes))])),
            .. Npc(bake, template)]);
        File.WriteAllBytes(w.Loose("Overhaul", "Overhaul.esp", ""),
            [.. Rec("TES4", 0, [.. Sub("HEDR", new byte[12]), .. Sub("MAST", [.. "Skyrim.esm"u8, 0])]), .. Npc(winner, template), .. after != null ? Npc(after, template) : []]);
        w.Loose("Faces", Mesh("Skyrim.esm", "000801"), Head("bake", shapes ?? ["Hair", "Eyes"]));
        w.Loose("Faces", Tint("Skyrim.esm", "000801"), "tint");
        return DarkFace.Analyze(Rows(Row("stale_bake", "000801:Skyrim.esm", "Somebody", "Overhaul.esp", meshSeen, "Faces (loose)",
            "Forward the appearance from the facegen owner's plugin, or re-bake.",
            on is null ? null : "winner Overhaul.esp disagrees with the bake's own plugin " + on)), w.V, Order).Cases.Single();
    }

    private static void OnlyLook(DarkFaceCase c, string why)
    {
        Assert.Equal("check", c.FixKind, why);
        Assert.Contains("the head that shows now already fits the record in Overhaul.esp. Look at Somebody", c.Fix, "the words a split has for it");
        Assert.Contains("in the game. If the face is fine, there is nothing to do.", c.Fix, "the words a split has for it");
        Assert.False(c.Diagnosis.Contains("no longer fit"), "it does not say the head does not fit: " + c.Diagnosis);
        Assert.Null(c.Copy, "nothing to copy");
        var sb = new StringBuilder();
        DarkFace.Explain(sb, c);
        Assert.False(sb.ToString().Contains("houseCARL says"), "no second line that says to forward or re-bake: " + sb);
    }

    private static void AsBefore(DarkFaceCase c, string why)
    {
        Assert.Equal("forward-or-rebake", c.FixKind, why);
        Assert.Contains("so head and face no longer fit", c.Diagnosis, why + ": the diagnosis as it was");
    }

    private static string Report(params DarkFaceCase[] cases) => DarkFace.Render(new DarkFaceReport("now", "test", true, [.. cases], []));

    [Test]
    public static void A_stale_bake_that_differs_only_by_minus_zero_is_only_to_be_looked_at()
    {
        OnlyLook(Stale(Slider(10, -0f), Slider(10, 0f)), "-0 and 0 are one number (a slider)");
        OnlyLook(Stale(Sub("QNAM", Floats(-0f, 1, 1)), Sub("QNAM", Floats(0f, 1, 1))), "-0 and 0 are one number (the skin colour)");
    }

    [Test]
    public static void A_stale_bake_whose_skin_colour_was_only_rounded_is_only_to_be_looked_at()
    {
        // 206/255 as the Creation Kit and as a patch tool write it: the last bit of the number differs, the colour does not
        float kit = BitConverter.Int32BitsToSingle(0x3F4ECED0), tool = BitConverter.Int32BitsToSingle(0x3F4ECECF);
        OnlyLook(Stale([.. Slider(10, -0f), .. Sub("QNAM", Floats(kit, 1, 1))], [.. Slider(10, 0f), .. Sub("QNAM", Floats(tool, 1, 1))]), "one colour");
        Assert.Equal("forward-or-rebake", Stale(Sub("QNAM", Floats(206 / 255f, 1, 1)), Sub("QNAM", Floats(207 / 255f, 1, 1))).FixKind, "the next shade is another colour");
    }

    [Test]
    public static void A_stale_bake_whose_winner_only_writes_out_the_races_parts_is_only_to_be_looked_at()
    {
        OnlyLook(Stale([], Names(Hair, Eyes)), "the race gives both already");
        OnlyLook(Stale(Names(Eyes, Hair), Names(Hair)), "and the other way round");
    }

    [Test]
    public static void A_stale_bake_whose_head_does_not_fit_keeps_its_advice()
    {
        AsBefore(Stale(Slider(10, -0f), Slider(10, 0f), ["Wig", "Eyes"]), "another hair in the head, whatever the numbers say");
        AsBefore(Stale([], Names(Wig)), "the winner asks for another hair");
    }

    [Test]
    public static void A_stale_bake_with_a_real_difference_is_still_told_as_one()
    {
        void Told(byte[] bake, byte[] winner, string what)
        {
            var c = Stale(bake, winner);
            Assert.Equal("forward-or-rebake", c.FixKind, what + " differs");
            Assert.Contains($"other values than Overhaul.esp has: {what}.", c.Diagnosis, "what differs, in words");
            Assert.False(c.Diagnosis.Contains("no longer fit"), "the head does fit: " + c.Diagnosis);
            Assert.False((c.Diagnosis + c.Fix).Contains("nothing to do") || (c.Diagnosis + c.Fix).Contains("face is fine"), "it does not claim the face is fine");
        }
        Told(Slider(10, 0.5f), Slider(10, 0f), "face shape sliders");
        Told([], Slider(10, 0.5f), "face shape sliders");
        Told(Sub("NAMA", new byte[16]), Sub("NAMA", [1, .. new byte[15]]), "nose, eye and mouth shapes");
        Told(Sub("HCLF", Form(0x111)), Sub("HCLF", Form(0x112)), "hair colour");
        Told([], Sub("FTST", Form(0x113)), "face texture");
        Told(Sub("QNAM", Floats(1, 1, 1)), Sub("QNAM", Floats(1, 0.5f, 1)), "skin colour");
        Told(Sub("TINC", [1, 2, 3, 4]), Sub("TINC", [1, 2, 3, 5]), "tint layers");
        Told(Sub("NAM7", Floats(50)), Sub("NAM7", Floats(100)), "weight");
        Told(Names(Paint), [], "head parts");
        Told([.. Slider(10, -0f), .. Sub("HCLF", Form(0x111))], [.. Slider(10, 0f), .. Sub("HCLF", Form(0x112))], "hair colour");   // beside a -0
        Told([.. Slider(3, 1f), .. Sub("NAM7", Floats(50))], [.. Names(Hair), .. Slider(3, 0f), .. Sub("NAM7", Floats(60))], "face shape sliders, weight");
    }

    [Test]
    public static void A_stale_bake_concord_cannot_judge_keeps_its_advice()
    {
        AsBefore(Stale(Slider(10, -0f), Slider(10, 0f), on: null), "houseCARL did not name the bake's plugin");
        AsBefore(Stale(Slider(10, -0f), Slider(10, 0f), on: "Gone.esp on HeadParts"), "that plugin has no record of the NPC");
        AsBefore(Stale(Slider(10, -0f), [.. Names(0x999), .. Slider(10, 0f)]), "a head part no plugin has: which head fits is unknown");
        AsBefore(Stale(Slider(10, -0f), Slider(10, 0f), meshSeen: "Other Faces (loose)"), "the files moved since the check");
        AsBefore(Stale(Slider(10, -0f), Slider(10, 0f), template: 1), "the face comes from a template");
        AsBefore(Stale(Sub("NAM9", [1, 2, 3]), Slider(10, 0f)), "sliders that cannot be read");
    }

    [Test]
    public static void The_report_says_how_many_faces_only_need_a_look()
    {
        var look = Stale([], Names(Hair, Eyes));
        var real = Stale([], Slider(10, 0.5f));
        var none = Stale([], Names(Wig));
        Assert.Contains("1 of them only needs a look in the game: the head that shows now already fits.", Report(look, real), "counted apart");
        Assert.False(Report(real, none).Contains("a look in the game"), "none: no line");
    }

    [Test]
    public static void A_stale_bake_whose_head_belongs_to_the_winner_is_not_told_to_go_back()
    {
        // the head has the winner's wig, not the hair of the plugin houseCARL names: forwarding that plugin's face would spoil a head that fits
        foreach (var bake in new[] { Slider(3, 0f), Slider(3, 1f) })
        {
            var c = Stale(bake, [.. Names(Wig), .. Slider(3, 0f)], ["Wig", "Eyes"]);
            Assert.False((c.Diagnosis + c.Fix).Contains("forward the face"), "no forward from Skyrim.esm: " + c.Fix);
            Assert.False(c.Diagnosis.Contains("were baked for Skyrim.esm"), "the head shows it was not baked for that record: " + c.Diagnosis);
            Assert.Contains("not the ones Skyrim.esm asks for", c.Diagnosis, "why");
            OnlyLook(c, "the head fits the winner and not the plugin it is said to be baked for");
        }
    }

    [Test]
    public static void An_npc_that_stands_twice_in_a_plugin_counts_as_the_last_one()
    {
        // which head fits is asked of the last record, so what differs has to be too
        byte[] hair = Sub("HCLF", Form(0x111)), other = Sub("HCLF", Form(0x112));
        Assert.Contains("hair colour", Stale(hair, hair, after: other).Diagnosis, "the last record has another colour");
        OnlyLook(Stale(hair, other, after: hair), "the last record has the same colour");
    }
}
