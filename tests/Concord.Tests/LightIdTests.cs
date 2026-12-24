using System.Text;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Records and links whose ID does not fit a light master (lane w022-lightid).</summary>
public static class LightIdTests
{
    // ---------------------------------------------------------------- plugin bytes

    private const uint LightFlag = 0x200, Disabled = 0x800;

    private static byte[] Sub(string sig, byte[] d) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)d.Length), .. d];
    private static byte[] Z(string s) => [.. Encoding.ASCII.GetBytes(s), 0];
    private static byte[] U(uint v) => BitConverter.GetBytes(v);

    private static byte[] Rec(string sig, uint fid, params byte[][] subs) => Flagged(sig, 0, fid, subs);

    private static byte[] Flagged(string sig, uint flags, uint fid, params byte[][] subs)
    {
        byte[] body = [.. subs.SelectMany(s => s)];
        return [.. Encoding.ASCII.GetBytes(sig), .. U((uint)body.Length), .. U(flags), .. U(fid), .. new byte[4], .. BitConverter.GetBytes((ushort)44), .. new byte[2], .. body];
    }

    private static byte[] Edid(string name) => Sub("EDID", Z(name));

    private static byte[] Plugin(uint flags, string[] masters, params byte[][] records)
    {
        byte[][] head = [Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0x800)]),
            .. masters.SelectMany(m => new[] { Sub("MAST", Z(m)), Sub("DATA", new byte[8]) })];
        byte[] content = [.. records.SelectMany(r => r)];
        byte[] grup = [.. "GRUP"u8, .. U((uint)(24 + content.Length)), .. "STAT"u8, .. U(0), .. new byte[8], .. content];
        return [.. Flagged("TES4", flags, 0, head), .. grup];
    }

    private static byte[] Ref(uint fid, uint baseFid, uint flags = 0) => Flagged("REFR", flags, fid, Sub("NAME", U(baseFid)));

    /// <summary>The light master: two bases, two placed objects. 0x800 is the ID a high 0x012800 lands on.</summary>
    private static byte[] Master(uint flags) => Plugin(flags, [],
        Rec("STAT", 0x001, Edid("Fence")), Rec("STAT", 0x002, Edid("Post")), Ref(0x800, 0x001), Ref(0xFFF, 0x002));

    private static LightIdReport Check(params (string Name, byte[] Bytes)[] plugins)
    {
        var dir = Directory.CreateTempSubdirectory("concord-lightid-").FullName;
        try
        {
            var order = plugins.Select(p =>
            {
                var f = Path.Combine(dir, p.Name);
                File.WriteAllBytes(f, p.Bytes);
                return (p.Name, f, p.Name[..^4] + " mod");
            }).ToList();
            return LightId.Check(order);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static byte[] OldPatch(string master) => Plugin(0, [master],
        Ref(0x012800, 0x002),                                  // lands on the fence at 800
        Ref(0x012950, 0x002),                                  // 950 is free: an extra copy
        Flagged("REFR", Disabled, 0x012960, Sub("NAME", U(0x001))),  // switched off: no copy
        Rec("LVLI", 0x012970, Edid("Parts")));

    private static string Kinds(LightIdReport r) => string.Join(",", r.Rows.SelectMany(x => x.Items).Select(i => $"{i.GameId}:{i.Kind}").Order(StringComparer.Ordinal));

    // ---------------------------------------------------------------- records

    [Test]
    public static void A_master_flagged_light_the_high_ids_of_an_old_patch_are_named()
    {
        var r = Check(("Lanterns.esp", Master(LightFlag)), ("Patch.esp", OldPatch("Lanterns.esp")));
        Assert.Equal("800:replaces,950:doubled,960:nothing,970:nothing", Kinds(r), "kinds");
        Assert.Equal(4, r.Records, "records");
        Assert.Equal(1, r.OnRealObject, "on a real object");
        Assert.Equal(2, r.Look, "to look at");
        var row = r.Rows.Single();
        Assert.Equal("Patch.esp", row.Plugin, "plugin");
        Assert.Contains("older copy of Lanterns.esp", row.Cause, "cause");
        Assert.Contains("newer version", row.Todo, "what to do");
        Assert.Contains("Fence", row.Items.Single(i => i.Kind == "replaces").Say, "what it lands on");
    }

    [Test]
    public static void A_master_light_by_its_esl_name_counts_and_a_full_master_does_not()
    {
        var esl = Check(("Lanterns.esl", Master(0)), ("Patch.esp", OldPatch("Lanterns.esl")));
        Assert.Equal(4, esl.Records, ".esl without the flag");
        var full = Check(("Lanterns.esp", Master(0)), ("Patch.esp", OldPatch("Lanterns.esp")));
        Assert.Equal(0, full.Rows.Count, "a full master keeps the whole ID");
        Assert.Equal(0, full.Walked, "nothing to walk");
    }

    [Test]
    public static void Ids_up_to_FFF_are_fine_in_either_esl_range()
    {
        var master = Plugin(LightFlag, [], Rec("STAT", 0x001, Edid("A")), Rec("STAT", 0x7FF, Edid("B")), Rec("STAT", 0x800, Edid("C")), Rec("STAT", 0xFFF, Edid("D")));
        var fine = Plugin(0, ["M.esp"], Rec("STAT", 0x001), Rec("STAT", 0x800), Rec("STAT", 0xFFF), Rec("STAT", 0x01000001, Edid("Own")));
        Assert.Equal(0, Check(("M.esp", master), ("Fine.esp", fine)).Rows.Count, "001, 800 and FFF");
        var high = Check(("M.esp", master), ("High.esp", Plugin(0, ["M.esp"], Rec("STAT", 0x1001))));
        Assert.Equal("001:nothing", Kinds(high).Replace("001:replaces", "001:nothing"), "1001 reads as 001");
        Assert.Equal(1, high.OnRealObject, "1001 lands on the record at 001");
    }

    [Test]
    public static void A_plugins_own_records_above_FFF_are_its_own_fault()
    {
        var own = Plugin(LightFlag, [], Rec("STAT", 0x800, Edid("Good")), Rec("STAT", 0x1800, Edid("TooHigh")));
        var user = Plugin(0, ["Own.esp"], Rec("STAT", 0x1800, Edid("TooHigh")));
        var r = Check(("Own.esp", own), ("User.esp", user));
        var row = r.Rows.Single();
        Assert.Equal("Own.esp", row.Plugin, "only the plugin at fault, not the one that follows it");
        Assert.Equal("own", row.Items.Single().Kind, "kind");
        Assert.Contains("own fault", row.Cause, "a different message");
        Assert.False(row.Cause.Contains("older copy"), "no talk of an old patch");
        Assert.Contains("Good", row.Items[0].Say, "lands on the plugin's own record");
    }

    [Test]
    public static void A_missing_master_is_listed_and_nothing_is_guessed()
    {
        var r = Check(("Patch.esp", OldPatch("Gone.esp")));
        Assert.Equal(0, r.Rows.Count, "no rows");
        Assert.Contains("Gone.esp (needed by Patch.esp)", string.Join(";", r.Missing), "missing");
        Assert.Equal(0, r.Errors.Count, "no errors");
    }

    [Test]
    public static void A_later_plugin_that_sets_the_object_again_covers_the_fault()
    {
        var later = Plugin(0, ["Lanterns.esp"], Ref(0x800, 0x001));
        var r = Check(("Lanterns.esp", Master(LightFlag)), ("Patch.esp", Plugin(0, ["Lanterns.esp"], Ref(0x012800, 0x002))), ("Later.esp", later));
        var i = r.Rows.Single().Items.Single();
        Assert.Equal("covered", i.Kind, "kind");
        Assert.Equal("Later.esp", i.CoveredBy, "by whom");
        Assert.False(i.Look, "quiet");
    }

    [Test]
    public static void A_broken_file_is_reported_and_the_rest_is_checked()
    {
        var broken = OldPatch("Lanterns.esp")[..^7];
        var r = Check(("Lanterns.esp", Master(LightFlag)), ("Broken.esp", broken), ("Patch.esp", OldPatch("Lanterns.esp")));
        Assert.Contains("Broken.esp", string.Join(";", r.Errors), "named");
        Assert.True(r.Rows.Any(x => x.Plugin == "Patch.esp"), "the rest is checked");
    }

    // ---------------------------------------------------------------- links

    [Test]
    public static void Links_above_FFF_say_what_they_reach()
    {
        var patch = Plugin(0, ["Lanterns.esp"],
            Rec("FLST", 0x01000800, Edid("List"), Sub("LNAM", U(0x012001)), Sub("LNAM", U(0x012555))),
            Ref(0x01000801, 0x012002));
        var r = Check(("Lanterns.esp", Master(LightFlag)), ("Patch.esp", patch));
        Assert.Equal("001:link_wrong,002:link_wrong,555:link_empty", Kinds(r), "kinds");
        Assert.Equal(3, r.Links, "links");
        Assert.Equal(0, r.Records, "no records");
        Assert.Contains("Fence", r.Rows[0].Items.First(i => i.GameId == "001").Say, "the wrong object");
    }

    [Test]
    public static void A_script_property_above_FFF_is_a_link()
    {
        byte[] Str(string s) => [.. BitConverter.GetBytes((ushort)s.Length), .. Encoding.ASCII.GetBytes(s)];
        byte[] vmad = [5, 0, 2, 0, 1, 0, .. Str("LampScript"), 0, 1, 0, .. Str("Target"), 1, 1, 0, 0, 0xFF, 0xFF, .. U(0x012001)];
        var patch = Plugin(0, ["Lanterns.esp"], Rec("ACTI", 0x01000800, Edid("Switch"), Sub("VMAD", vmad)));
        var i = Check(("Lanterns.esp", Master(LightFlag)), ("Patch.esp", patch)).Rows.Single().Items.Single();
        Assert.Equal("link_wrong", i.Kind, "kind");
        Assert.Contains("script property", i.Say, "words");
    }

    // ---------------------------------------------------------------- command and health

    [Test]
    public static void The_command_reads_the_profiles_active_plugins_and_the_health_check_names_them()
    {
        using var sb = new Sandbox();
        void Put(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", name), bytes);
        foreach (var m in new[] { "Skyrim", "Update", "Dawnguard", "HearthFires", "Dragonborn" })
            File.WriteAllBytes(Path.Combine(sb.Root, "game", "Data", m + ".esm"), Plugin(1, []));
        Put("Lanterns.esp", Master(LightFlag));
        Put("Patch.esp", OldPatch("Lanterns.esp"));
        sb.Write("profiles/Test/plugins.txt", "*Lanterns.esp\n*Patch.esp\n");
        var (code, text) = sb.Run("lightid");
        Assert.Equal(0, code, text);
        Assert.Contains("4 record(s)", text, "headline");
        Assert.Contains("Fence", text, "names what it lands on");
        var r = Json.Read<LightIdReport>(sb.State("lightid.json"))!;
        Assert.Equal("Config Mod", r.Rows.Single().Mod, "the mod it comes from");
        Assert.Contains("Look at this", File.ReadAllText(sb.State("lightid.md")), "report as text");

        var (again, deps) = sb.Run("deps");
        Assert.Equal(0, again, deps);
        Assert.Contains("light IDs:", deps, "deps runs it too");
        var (_, health) = sb.Run("health");
        Assert.Contains("IDs too high for a light plugin (light master)", health, "health check");
    }
}
