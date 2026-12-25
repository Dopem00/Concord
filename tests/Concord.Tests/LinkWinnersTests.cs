using System.Text.Json.Nodes;
using Concord.Core.Verify;
using static Concord.Tests.EspBuilder;

namespace Concord.Tests;

/// <summary>Broken links the game never meets (24 Dec 2026, a list of 2,900 plugins: 339 "broken references", about 60 of
/// them real). Only the copy of a record that loads last counts, a link is counted once, the navmesh list is one finding.</summary>
public static class LinkWinnersTests
{
    private const uint Gone = 0x000BAD, Fine = 0x000900;

    private static string Row(string plugin, string formId, string type, string target = "000BAD:Base.esm") => new JsonObject
    {
        ["family"] = "errors", ["class"] = "dangling", ["plugin"] = plugin, ["formid"] = formId, ["record_type"] = type, ["target"] = target,
    }.ToJsonString();

    /// <summary>A record with one link field.</summary>
    private static byte[] Link(string sig, uint id, uint target, uint flags = 0, bool compress = false) =>
        Record(sig, id, Cat(Sub("EDID", Z("Rec")), Sub("KNAM", U32(target))), flags, compress);

    private static HcCheckReport Read(string dir, string[] rows, params string[] order) =>
        HcCheck.Read(rows, order.ToDictionary(p => p, p => "Mod " + p), null, null, false, order: order.Select(p => (p, Path.Combine(dir, p))));

    private static string Dir() => Directory.CreateTempSubdirectory("concord-linkwin-").FullName;
    private static int Broken(HcCheckReport r, string plugin) => r.Rows.FirstOrDefault(x => x.Plugin == plugin)?.Open.GetValueOrDefault("dangling") ?? 0;

    [Test]
    public static void A_broken_link_a_later_plugin_repairs_is_named_and_not_counted()
    {
        var dir = Dir();
        new EspBuilder().Top("WEAP", Link("WEAP", 0x800, Fine)).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Gone)).Save(dir, "Bad.esp");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Fine, compress: true)).Save(dir, "Patch.esp");
        var row = Row("Bad.esp", "000800:Base.esm", "Weapon");
        var r = Read(dir, [row], "Base.esm", "Bad.esp", "Patch.esp");
        Assert.Equal(0, Broken(r, "Bad.esp"), "the game uses Patch.esp's copy");
        Assert.Contains("repaired by Patch.esp", r.Elsewhere!.Single().Settled!, "who repairs it");
        Assert.Contains("repaired by Patch.esp", HcCheck.Render(r), "and in the report");
        // the real faults of the same kind
        Assert.Equal(1, Broken(Read(dir, [row], "Base.esm", "Patch.esp", "Bad.esp"), "Bad.esp"), "the broken copy loads last");
        Assert.Equal(1, Broken(Read(dir, [row], "Base.esm", "Bad.esp"), "Bad.esp"), "the patch is not active");
    }

    [Test]
    public static void A_later_copy_with_the_same_broken_link_repairs_nothing()
    {
        var dir = Dir();
        new EspBuilder().Top("WEAP", Link("WEAP", 0x800, Fine)).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Gone)).Save(dir, "Bad.esp");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Gone, compress: true)).Save(dir, "Last.esp");
        var (bad, last) = (Row("Bad.esp", "000800:Base.esm", "Weapon"), Row("Last.esp", "000800:Base.esm", "Weapon"));
        var both = Read(dir, [bad, last], "Base.esm", "Bad.esp", "Last.esp");
        Assert.Equal((0, 1), (Broken(both, "Bad.esp"), Broken(both, "Last.esp")), "counted once, where the game reads it");
        Assert.Equal(1, Broken(Read(dir, [bad], "Base.esm", "Bad.esp", "Last.esp"), "Bad.esp"), "the last copy was not checked and names it too: stays");
        // a last copy nobody can read proves nothing
        var broken = Record("WEAP", 0x800, [9, 0, 0, 0, 1, 2, 3, 4], Core.Formats.EspRecord.FlagCompressed);
        new EspBuilder().Master("Base.esm").Top("WEAP", broken).Save(dir, "Torn.esp");
        Assert.Equal(1, Broken(Read(dir, [bad], "Base.esm", "Bad.esp", "Torn.esp"), "Bad.esp"), "an unreadable last copy: stays");
    }

    [Test]
    public static void A_record_a_later_plugin_deletes_has_no_link_left_but_a_partial_cell_repairs_nothing()
    {
        var dir = Dir();
        new EspBuilder().Top("WEAP", Link("WEAP", 0x800, Fine)).Interior(0x810, Sub("XCIM", U32(Fine))).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Gone)).Interior(0x810, Sub("XCIM", U32(Gone))).Save(dir, "Bad.esp");
        new EspBuilder().Master("Base.esm").Top("WEAP", Record("WEAP", 0x800, [], Core.Formats.EspRecord.FlagDeleted))
            .Top("CELL", Record("CELL", 0x810, [], Core.Formats.EspRecord.FlagPartial)).Save(dir, "Late.esp");
        var r = Read(dir, [Row("Bad.esp", "000800:Base.esm", "Weapon"), Row("Bad.esp", "000810:Base.esm", "Cell", "000BAD:Base.esm")], "Base.esm", "Bad.esp", "Late.esp");
        Assert.Equal("not used: Late.esp loads later and deletes this record", r.Elsewhere!.Single().Settled, "the weapon: gone, not repaired");
        Assert.Equal(1, Broken(r, "Bad.esp"), "the cell's own fields still come from Bad.esp");
    }

    [Test]
    public static void One_broken_link_is_counted_once_not_for_every_record_around_it()
    {
        var dir = Dir();
        new EspBuilder().Top("STAT", Record("STAT", 0x900, [])).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Interior(0x01000810, Sub("DATA", U32(1)),
            Record("REFR", 0x01000811, Sub("NAME", U32(Gone))), Record("REFR", 0x01000812, Sub("NAME", U32(Gone))),
            Record("REFR", 0x01000813, Sub("NAME", U32(0xBAE)))).Save(dir, "House.esp");
        var r = Read(dir,
        [
            Row("House.esp", "000810:House.esp", "Cell"), Row("House.esp", "000810:House.esp", "Cell", "000BAE:Base.esm"),
            Row("House.esp", "000811:House.esp", "PlacedObject"), Row("House.esp", "000812:House.esp", "PlacedObject"),
            Row("House.esp", "000813:House.esp", "PlacedObject", "000BAE:Base.esm"),
        ], "Base.esm", "House.esp");
        Assert.Equal(2, Broken(r, "House.esp"), "two things are missing, whatever uses them");
        Assert.Equal(2, r.Elsewhere!.Count, "the cell only holds the objects");
        Assert.True(r.Rows.Single().Groups.Any(g => g.Contains("000BAD") && g.Contains("2 record(s)")), "both objects stay named: " + string.Join(" / ", r.Rows.Single().Groups));
        // a cell with a broken link of its own, and one whose object has no row
        new EspBuilder().Master("Base.esm").Interior(0x01000810, Sub("XCIM", U32(Gone))).Save(dir, "Own.esp");
        Assert.Equal(1, Broken(Read(dir, [Row("Own.esp", "000810:Own.esp", "Cell")], "Base.esm", "Own.esp"), "Own.esp"), "the cell's own link");
        Assert.Equal(1, Broken(Read(dir, [Row("House.esp", "000810:House.esp", "Cell")], "Base.esm", "House.esp"), "House.esp"), "named nowhere else: stays");
    }

    [Test]
    public static void The_navmesh_list_is_one_finding_per_plugin_under_its_own_name()
    {
        var dir = Dir();
        new EspBuilder().Top("NAVI", Record("NAVI", 0x12FB4, [])).Save(dir, "Skyrim.esm");
        new EspBuilder().Master("Skyrim.esm").Top("NAVI", Record("NAVI", 0x12FB4, U32(0xBAD, 0xBAE, 0xBAF))).Save(dir, "Roads.esp");
        new EspBuilder().Master("Skyrim.esm").Top("NAVI", Record("NAVI", 0x12FB4, [])).Save(dir, "Late.esp");
        string Navi(string target) => Row("Roads.esp", "012FB4:Skyrim.esm", "NavigationMeshInfoMap", target);
        var r = Read(dir, [Navi("000BAD:Skyrim.esm"), Navi("000BAE:Skyrim.esm"), Navi("000BAF:Skyrim.esm")], "Skyrim.esm", "Roads.esp", "Late.esp");
        var row = r.Rows.Single();
        Assert.Equal((0, 1), (row.Open.GetValueOrDefault("dangling"), row.Open.GetValueOrDefault("navmesh")), "one finding, still open: the game reads every plugin's list");
        Assert.Contains("3 link(s)", row.Groups.Single(), "how many links");
        Assert.Contains("navmesh", r.Words["navmesh"][0], "in plain words");
        Assert.Equal(1, HcCheck.Counts(r.Rows).Errors, "still an error");
    }

    [Test]
    public static void The_repair_leaves_out_what_the_report_says_the_game_never_meets()
    {
        var dir = Dir();
        new EspBuilder().Top("WEAP", Link("WEAP", 0x800, Fine), Link("WEAP", 0x801, Fine)).Save(dir, "Base.esm");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Gone), Link("WEAP", 0x801, Gone)).Save(dir, "Bad.esp");
        new EspBuilder().Master("Base.esm").Top("WEAP", Link("WEAP", 0x800, Fine)).Save(dir, "Patch.esp");
        var hc = Path.Combine(dir, "housecarl");
        Directory.CreateDirectory(hc);
        string[] rows = [Row("Bad.esp", "000800:Base.esm", "Weapon"), Row("Bad.esp", "000801:Base.esm", "Weapon")];
        File.WriteAllLines(Path.Combine(hc, "hc_check_errors.jsonl"), rows);
        var r = Read(dir, rows, "Base.esm", "Bad.esp", "Patch.esp");
        Assert.Equal("000801:Base.esm", string.Join(",", LinkFix.Findings(hc, r, []).Select(f => f.FormId)), "only the link that wins in the game");
        Assert.Equal(2, LinkFix.Findings(hc, r with { Elsewhere = null }, []).Count, "a report of an older Concord: as before");
    }
}
