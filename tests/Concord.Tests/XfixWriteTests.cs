using System.Text.Json.Nodes;
using Concord.Core.Verify;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>Lane w021-winwrite: `xfix write PORT` (the window's Apply) on a sandbox MO2 instance: a preview first, --apply
/// writes the previewed patch only (MO2 and the game closed) into a NEW mod folder, reads it back, writes the ledger and an
/// undo id; changes lists it; undo moves it into backups. A changed list, a master in MO2's overwrite folder and relevel
/// without its opt-in are refused.</summary>
public static class XfixWriteTests
{
    private static byte[] U16(ushort v) => [(byte)v, (byte)(v >> 8)];

    private static T Throws<T>(Action act, string what) where T : Exception
    {
        try { act(); }
        catch (T e) { return e; }
        throw new Exception("expected " + typeof(T).Name + ": " + what);
    }

    /// <summary>A.esm, Other.esm and Mod.esp (a weapon with one good keyword and three bad ones) in the mod "Kw Mod".</summary>
    private static void KeywordPlugins(string d, bool extraBad = false)
    {
        new EspBuilder()
            .Top("STAT", Record("STAT", 0x801, Sub("EDID", Z("Rock"))))
            .Top("WEAP", Record("WEAP", 0x802, Cat(Sub("EDID", Z("BadSword")), Sub("FULL", Z("Bad Sword")), Sub("KSIZ", U32(1)), Sub("KWDA", U32(0)))))
            .Save(d, "A.esm");
        new EspBuilder()
            .Top("KYWD", Record("KYWD", 0x800, Sub("EDID", Z("WeapTypeSword"))))
            .Top("ENCH", Record("ENCH", 0x801, Sub("EDID", Z("EnchFire"))))
            .Save(d, "Other.esm");
        var kw = extraBad ? U32(0x00000800, 0, 0x01000801, 0x05000001, 0x05000002) : U32(0x00000800, 0, 0x01000801, 0x05000001);
        new EspBuilder().Master("Other.esm").Master("A.esm")
            .Top("WEAP", Record("WEAP", 0x01000802, Cat(Sub("EDID", Z("BadSword")), Sub("FULL", Z("Bad Sword")), Sub("EITM", U32(0x00000801)),
                Sub("KSIZ", U32(extraBad ? 5u : 4u)), Sub("KWDA", kw),
                Sub("DATA", Cat(U32(10), F32(2), U16(5))), Sub("DNAM", new byte[100]), Sub("CRDT", Cat(new byte[16], U32(0), new byte[4])))))
            .Save(d, "Mod.esp");
    }

    internal static Sandbox KeywordSandbox()
    {
        var sb = new Sandbox(new Dictionary<string, string> { ["mods/Kw Mod/readme.txt"] = "x" });
        KeywordPlugins(Path.Combine(sb.Root, "mods", "Kw Mod"));
        sb.Write("profiles/Test/plugins.txt", "*A.esm\n*Other.esm\n*Mod.esp\n");
        return sb;
    }

    private static JsonNode Answer(string text) => JsonNode.Parse(text[text.IndexOf('{')..text.LastIndexOf('}')] + "}")!;

    [Test]
    public static void Preview_apply_changes_undo_on_a_scratch_instance()
    {
        using var sb = KeywordSandbox();
        var mods = Path.Combine(sb.Root, "mods");
        var patchDir = Path.Combine(mods, "Concord - Clean Invalid Keywords Patch");
        var plugin = Path.Combine(patchDir, "Concord - Clean Invalid Keywords Patch.esp");
        var originals = Directory.GetFiles(Path.Combine(mods, "Kw Mod")).ToDictionary(f => f, File.ReadAllBytes);
        var ledger = Path.Combine(sb.Ws, "ledger", "changes.jsonl");
        var keepRun = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Assert.True(Concord.Cli.Program.Writes(["xfix", "write", "keywords", "--apply"]) && Concord.Cli.Program.Writes(["xfix", "undo", "x", "--apply"]), "applies take the lock");
            Assert.False(Concord.Cli.Program.Writes(["xfix", "write", "keywords"]) || Concord.Cli.Program.Writes(["xfix", "changes"]), "previews and the list do not");

            var (code, text) = sb.Run("xfix", "write", "keywords", "--apply");
            Assert.Equal(1, code, "no preview yet: " + text);
            Assert.Contains("no preview yet", text, "says so");

            (code, text) = sb.Run("xfix", "write", "keywords", "--json");
            Assert.Equal(0, code, "preview: " + text);
            var p = Answer(text);
            Assert.False((bool)p["applied"]!, "a preview");
            Assert.Equal(1, (int)p["preview"]!["records"]!, "one record");
            Assert.Equal(3, (int)p["preview"]!["edits"]!, "three edits");
            Assert.Equal("Concord - Clean Invalid Keywords Patch.esp", (string)p["preview"]!["plugin"]!, "the patch's name");
            Assert.Equal("A.esm,Other.esm", string.Join(",", p["preview"]!["masters"]!.AsArray().Select(m => (string)m!)), "its masters");
            Assert.True(p["preview"]!["refusal"] == null, "nothing refused");
            Assert.True(File.Exists(sb.State(@"xfix-write\keywords.json")) && File.Exists(sb.State(@"xfix-write\keywords.md")), "the preview's files");
            Assert.False(Directory.Exists(patchDir), "a preview writes no mod");

            Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
            (code, text) = sb.Run("xfix", "write", "keywords", "--apply");
            Assert.Equal(1, code, "refused beside MO2: " + text);
            Assert.Contains("ModOrganizer is running", text, "says why");
            Assert.False(Directory.Exists(patchDir), "nothing written beside MO2");
            Concord.Cli.Program.RunningNow = () => [];

            (code, text) = sb.Run("xfix", "write", "keywords", "--apply", "--json");
            Assert.Equal(0, code, "written: " + text);
            var w = Answer(text);
            Assert.True((bool)w["applied"]!, "applied");
            var id = (string)w["id"]!;
            Assert.True(System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d{8}-\d{6}-[0-9a-f]{4}$"), "the id is the shape the window takes: " + id);
            Assert.True((bool)w["session"]!["verified"]!, "read back from disk");
            Assert.True(File.Exists(plugin), "the patch is in its own new mod folder");
            foreach (var (f, b) in originals) Assert.True(b.SequenceEqual(File.ReadAllBytes(f)), Path.GetFileName(f) + " untouched");
            var entries = Ledger.Read(ledger);
            Assert.Equal("patch", string.Join(" ", entries.Select(e => e.Kind)), "one ledger entry");
            Assert.Equal((string)w["session"]!["ledger_id"]!, entries[0].Id, "the session names it");
            Assert.False(File.Exists(sb.State(@"xfix-write\keywords.json")), "one preview, one apply");
            (code, text) = sb.Run("xfix", "write", "keywords", "--apply");
            Assert.Equal(1, code, "a second apply needs a new preview: " + text);

            // the plain text names the ledger entry and the undo (the window reads both off the run's lines)
            (code, text) = sb.Run("xfix", "write", "keywords");
            Assert.Equal(0, code, "a second preview: " + text);
            Assert.Contains("Concord - Clean Invalid Keywords Patch 2.esp", text, "a second patch gets its own name beside the first");

            (code, text) = sb.Run("xfix", "changes", "--json");
            Assert.Equal(0, code, text);
            var row = Answer(text)["changes"]!.AsArray().Single()!;
            Assert.True((bool)row["can_undo"]! && (string)row["id"]! == id && (string)row["port"]! == "keywords", "listed as undoable: " + text);

            (code, text) = sb.Run("xfix", "undo", id);
            Assert.Equal(0, code, text);
            Assert.Contains("Preview", text, "undo previews first");
            Assert.True(File.Exists(plugin), "a preview moves nothing");
            Concord.Cli.Program.RunningNow = () => new HashSet<string> { "SkyrimSE" };
            Assert.Equal(1, sb.Run("xfix", "undo", id, "--apply").Code, "refused beside the game");
            Concord.Cli.Program.RunningNow = () => [];
            SafeMoveTests.UndoWithAnOpenFile(sb, "Concord - Clean Invalid Keywords Patch", "xfix", "undo", id, "--apply");
            (code, text) = sb.Run("xfix", "undo", id, "--apply");
            Assert.Equal(0, code, "undone: " + text);
            Assert.False(SafeMoveTests.IsOn(sb, "Concord - Clean Invalid Keywords Patch"), "turned off after the move: " + text);
            Assert.Contains("ledger entry ", text, "names its ledger entry");
            Assert.False(Directory.Exists(patchDir), "out of the mods folder");
            Assert.True(File.Exists(Path.Combine(sb.Ws, "backups", "xfix", id, "Concord - Clean Invalid Keywords Patch", "Concord - Clean Invalid Keywords Patch.esp")), "kept in backups");
            Assert.Equal("patch revert mo2", string.Join(" ", Ledger.Read(ledger).Select(e => e.Kind)), "both in the ledger, and the mod turned off");
            Assert.Contains("\"can_undo\": false", sb.Run("xfix", "changes", "--json").Text, "no second undo");
            Assert.Equal(1, sb.Run("xfix", "undo", id, "--apply").Code, "an undone patch cannot be undone again");
        }
        finally { Concord.Cli.Program.RunningNow = keepRun; }
    }

    [Test]
    public static void A_changed_list_an_overwrite_master_and_relevel_without_its_opt_in_are_refused()
    {
        using var sb = KeywordSandbox();
        var mods = Path.Combine(sb.Root, "mods");
        var keepRun = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Assert.Equal(0, sb.Run("xfix", "write", "keywords").Code, "preview");
            KeywordPlugins(Path.Combine(mods, "Kw Mod"), extraBad: true);
            var (code, text) = sb.Run("xfix", "write", "keywords", "--apply");
            Assert.Equal(1, code, "the list changed since the preview: " + text);
            Assert.Contains("not the one previewed", text, "says so");
            Assert.False(Directory.Exists(Path.Combine(mods, "Concord - Clean Invalid Keywords Patch")), "nothing written");
            (code, text) = sb.Run("xfix", "write", "keywords", "--apply");
            Assert.Equal(0, code, "the new preview applies: " + text);

            // a master that wins from MO2's overwrite folder: no patch on it
            File.Copy(Path.Combine(mods, "Kw Mod", "Other.esm"), Path.Combine(sb.Root, "overwrite", "Other.esm"));
            (code, text) = sb.Run("xfix", "write", "keywords");
            Assert.Equal(2, code, "refused: " + text);
            Assert.Contains("overwrite folder", text, "says why");
            Assert.Equal(1, sb.Run("xfix", "write", "keywords", "--apply").Code, "and its apply too");

            (code, text) = sb.Run("xfix", "write", "relevel");
            Assert.Equal(2, code, "relevel without its opt-in: " + text);
            Assert.Equal(1, sb.Run("xfix", "write", "assets").Code, "Missing Assets has no patch");
            Assert.Equal(1, sb.Run("xfix", "undo", "20990101-000000-abcd", "--apply").Code, "an unknown id");
        }
        finally { Concord.Cli.Program.RunningNow = keepRun; }
    }

    [Test]
    public static void Apply_refuses_a_patch_its_read_back_does_not_vouch_for()
    {
        var d = Directory.CreateTempSubdirectory("concord-xfixwrite-").FullName;
        var mods = Path.Combine(d, "mods");
        Directory.CreateDirectory(mods);
        var ledger = Path.Combine(d, "ledger", "changes.jsonl");
        var bytes = new byte[] { 1, 2, 3 };
        var p = XfixWrite.Preview("stacked", XfixWrite.NameFor(mods, "stacked", _ => false), bytes, 1, 1, 1, 0, 0, ["Skyrim.esm"], ["REFR x"], [], [], false, DateTime.Now);
        var e = Throws<InvalidOperationException>(() => XfixWrite.Apply(p, p.Sha, bytes, mods, Path.Combine(d, "state"), ledger, Path.Combine(d, "backups"), new HashSet<string>(),
            _ => (false, ["the header is wrong"]), "user", DateTime.Now), "a bad read-back");
        Assert.Contains("the header is wrong", e.Message, "says what the read-back found");
        Assert.False(Directory.Exists(Path.Combine(mods, "Concord - Stacked Duplicates Patch")), "moved straight out of MO2's mods");
        Assert.Equal("patch revert", string.Join(" ", Ledger.Read(ledger).Select(x => x.Kind)), "and both steps in the ledger");
        Throws<InvalidOperationException>(() => XfixWrite.Apply(p, "other", bytes, mods, Path.Combine(d, "state"), ledger, Path.Combine(d, "backups"), new HashSet<string>(),
            _ => (true, []), "user", DateTime.Now), "a sha that is not the previewed one");
        var none = XfixWrite.Preview("gear", "x", [], 0, 0, 0, 0, 0, [], [], [], [], false, DateTime.Now);
        Assert.Contains("nothing to write", none.Refusal ?? "", "an empty patch is refused at the preview");
        Assert.Equal("Concord - Z-Range Patch 2", XfixWrite.NameFor(mods, "zrange", n => n == "Concord - Z-Range Patch.esp"), "a name in the load order is taken");
    }

    private static byte[] Refr(uint id, uint b, float x, float y, float z) =>
        Record("REFR", id, Cat(Sub("NAME", U32(b)), Sub("DATA", F32(x, y, z, 0, 0, 0))));

    private static void Localize(string p)
    {
        var b = File.ReadAllBytes(p);
        b[8] |= 0x80;
        File.WriteAllBytes(p, b);
    }

    /// <summary>A room of A.esm with a rock that B.esp places once more at the same spot, the mod "Room Mod".</summary>
    private static Sandbox RoomSandbox(bool localized, int fillers = 0)
    {
        var sb = new Sandbox(new Dictionary<string, string> { ["mods/Room Mod/readme.txt"] = "x" });
        var d = Path.Combine(sb.Root, "mods", "Room Mod");
        var room = Cat(Sub("EDID", Z("Room")), Sub("FULL", localized ? U32(0x1234) : Z("Nice Room")), Sub("DATA", U16(1)));
        new EspBuilder().Top("STAT", Record("STAT", 0x800, Cat(Sub("EDID", Z("RockA")), Sub("MODL", Z("rock01.nif")))))
            .Interior(0x900, room, Refr(0x901, 0x800, 100, 200, 300)).Save(d, "A.esm");
        new EspBuilder().Master("A.esm").Interior(0x900, room, Refr(0x01000A01, 0x800, 100, 200, 300)).Save(d, "B.esp");
        if (localized) { Localize(Path.Combine(d, "A.esm")); Localize(Path.Combine(d, "B.esp")); }
        var list = new System.Text.StringBuilder("*A.esm\n*B.esp\n");
        for (var i = 0; i < fillers; i++) { new EspBuilder().Save(d, $"F{i:000}.esp"); list.Append($"*F{i:000}.esp\n"); }
        sb.Write("profiles/Test/plugins.txt", list.ToString());
        return sb;
    }

    private static string PatchFile(Sandbox sb, string like) =>
        Directory.GetFiles(Path.Combine(sb.Root, "mods"), "*Patch*.esp", SearchOption.AllDirectories).Single(f => Path.GetFileName(f).Contains(like));

    private static List<Concord.Core.Formats.EspRecord> Records(string p)
    {
        var l = new List<Concord.Core.Formats.EspRecord>();
        Concord.Core.Formats.EspRecords.Walk(p, null, l.Add);
        return l;
    }

    private static void Mo2Closed(Action act)
    {
        var keep = Concord.Cli.Program.RunningNow;
        try { Concord.Cli.Program.RunningNow = () => new HashSet<string>(); act(); }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    /// <summary>Review 22 Dec, S12: the room of a localized plugin keeps its name in the patch, or its records are left out.</summary>
    [Test]
    public static void A_localized_room_keeps_its_name_or_is_left_out() => Mo2Closed(() =>
    {
        using (var sb = RoomSandbox(true))
        {
            var (code, text) = sb.Run("xfix", "write", "stacked");
            Assert.Equal(2, code, "no text for the name: nothing to write: " + text);
            Assert.Contains("1 left out: the name of its cell is not in B.esp's .strings file", text, "the reason is in the preview");
        }
        using (var sb = RoomSandbox(true))
        {
            // the names come from another mod, as a translation brings them: two entries, the second is the room's
            var name = new byte[] { (byte)'N', (byte)'i', 0xE7, 0 };
            var strings = Path.Combine(sb.Root, "mods", "Config Mod", "Strings");
            Directory.CreateDirectory(strings);
            File.WriteAllBytes(Path.Combine(strings, "B_English.STRINGS"), Cat(U32(2, 6), U32(0x1000, 0, 0x1234, 2), new byte[] { (byte)'x', 0 }, name));
            Assert.Equal(0, sb.Run("xfix", "write", "stacked").Code, "preview");
            var (code, text) = sb.Run("xfix", "write", "stacked", "--apply");
            Assert.Equal(0, code, "written: " + text);
            var cell = Records(PatchFile(sb, "Stacked")).Single(r => r.Signature == "CELL");
            Assert.Equal(Convert.ToHexString(name), Convert.ToHexString(cell.Sub(Concord.Core.Formats.EspRecords.Sig("FULL")) is { } f ? f.ToArray() : []), "the name's bytes as they are");
        }
    });

    /// <summary>Review 22 Dec, S13: a record the active patch of another port changes is left out with that patch's name; the
    /// same port's own earlier patch does not stand in the way.</summary>
    [Test]
    public static void A_second_patch_does_not_take_back_what_another_did() => Mo2Closed(() =>
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Npc Mod/readme.txt"] = "x" });
        byte[] Armor(uint id, string e) => Record("ARMO", id, Cat(Sub("EDID", Z(e)), Sub("BOD2", U32(4, 0))));
        byte[] Item(uint i) => Sub("CNTO", U32(i, 1));
        byte[] Npc(uint id, string e, params byte[][] items) => Record("NPC_", id, Cat([Sub("EDID", Z(e)), Sub("ACBS", new byte[24]), Sub("RNAM", U32(7)),
            Sub("COCT", U32((uint)items.Length)), .. items, Sub("KSIZ", U32(2)), Sub("KWDA", U32(0x700, 0))]));
        new EspBuilder().Top("KYWD", Record("KYWD", 0x700, Sub("EDID", Z("Kw"))))
            .Top("ARMO", Armor(0x800, "CuirassA"), Armor(0x801, "CuirassB"))
            .Top("NPC_", Npc(0x830, "Bandit", Item(0x800), Item(0x801)), Npc(0x831, "Guard", Item(0x800)))
            .Save(Path.Combine(sb.Root, "mods", "Npc Mod"), "Skyrim.esm");
        sb.Write("profiles/Test/plugins.txt", "*Skyrim.esm\n");
        Assert.Equal(0, sb.Run("xfix", "write", "gear").Code, "gear preview");
        Assert.Equal(0, sb.Run("xfix", "write", "gear", "--apply").Code, "gear written");
        var gear = Path.GetFileName(PatchFile(sb, "Gear"));
        sb.Write("profiles/Test/modlist.txt", $"+{Path.GetFileNameWithoutExtension(gear)}\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*{gear}\n");
        var (code, text) = sb.Run("xfix", "write", "keywords");
        Assert.Equal(0, code, "the guard is still fixed: " + text);
        Assert.Contains($"1 left out: {gear} changes the same record", text, "said before anything is written");
        Assert.Equal(0, sb.Run("xfix", "write", "keywords", "--apply").Code, "written");
        Assert.Equal("831", string.Join(",", Records(PatchFile(sb, "Keywords")).Where(r => r.Signature == "NPC_").Select(r => (r.FormId & 0xFFF).ToString("X"))), "the bandit stays as the gear patch has it");
        (code, text) = sb.Run("xfix", "write", "gear");
        Assert.Equal("0 False", $"{code} {text.Contains("left out: ")}", "the gear patch again: its own earlier one is no obstacle: " + text);
    });

    /// <summary>Review 22 Dec, S14: a new patch is light, so a list with all 254 full slots in use can take it; ticking a full
    /// plugin says when it takes the last slot or one too many.</summary>
    [Test]
    public static void The_full_plugin_limit_is_kept_in_sight() => Mo2Closed(() =>
    {
        using var sb = RoomSandbox(false, 253);
        var all = File.ReadAllText(Path.Combine(sb.Root, "profiles", "Test", "plugins.txt"));
        Assert.Equal(0, sb.Run("xfix", "write", "stacked").Code, "preview");
        Assert.Equal(0, sb.Run("xfix", "write", "stacked", "--apply").Code, "written");
        Assert.True(Concord.Core.Formats.EspHeader.Read(PatchFile(sb, "Stacked")).Light, "the patch is light");

        sb.Write("profiles/Test/plugins.txt", all.Replace("*F252.esp", "F252.esp"));
        Assert.Contains("With it the list has 255 full plugins", sb.Run("mo2", "set", "--plugin", "F252.esp", "--on").Text, "one too many");
        sb.Write("profiles/Test/plugins.txt", all.Replace("*F252.esp", "F252.esp").Replace("*F251.esp", "F251.esp"));
        Assert.Contains("the last of the 254 full plugin slots", sb.Run("mo2", "set", "--plugin", "F252.esp", "--on").Text, "the last one");
        sb.Write("profiles/Test/plugins.txt", all.Replace("*F252.esp", "F252.esp").Replace("*F251.esp", "F251.esp").Replace("*F250.esp", "F250.esp"));
        Assert.False(sb.Run("mo2", "set", "--plugin", "F252.esp", "--on").Text.Contains("254 full plugin"), "room left: no word");
    });
}
