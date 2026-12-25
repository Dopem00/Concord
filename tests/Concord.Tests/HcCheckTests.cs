using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>The houseCARL check integration (records round, 21 Oct): houseCARL's JSONL read, the classes that count, and
/// the code rules that settle unbound properties.</summary>
public static class HcCheckTests
{
    private static string Row(string family, string cls, string plugin, string formid, string? script = null, string? property = null,
        string? detail = null, string? target = null, string? type = "Quest") =>
        System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["family"] = family, ["class"] = cls, ["plugin"] = plugin, ["formid"] = formid, ["editorid"] = null,
            ["record_type"] = type, ["target"] = target, ["property"] = property, ["script"] = script, ["detail"] = detail,
        });

    private const string Manifest = """{"housecarl_artifact":1,"tool":"housecarl_check","row_count":7,"total":8,"epoch":"e2-test"}""";

    private static readonly string[] Lines =
    [
        Manifest,
        Row("errors", "dangling", "A.esp", "000801:A.esp", target: "0A1B2C:Skyrim.esm", type: "Static"),
        Row("errors", "scan_error", "B.esp", "000800:B.esp", detail: "ArgumentOutOfRangeException", type: null),
        Row("scripts", "scan_error", "B.esp", "000800:B.esp", type: null),
        Row("scripts", "unbound_object", "A.esp", "000802:A.esp", "WeaponRackActivateSCRIPT", "DA13Spellbreaker", "declared in WeaponRackActivateSCRIPT (Weapon)"),
        Row("scripts", "unbound_object", "A.esp", "000803:A.esp", "MyQuest", "Helper", "declared in MyQuest (Actor)"),
        Row("scripts", "unbound_object", "C.esp", "000810:C.esp", "zadEquipScript", "AllowedTool", "declared in zadEquipScript (Form)"),
        Row("scripts", "bound_null", "A.esp", "000804:A.esp", "MyQuest", "Other"),
    ];

    private static readonly Dictionary<string, string> Mods = new(StringComparer.OrdinalIgnoreCase) { ["A.esp"] = "Mod A", ["B.esp"] = "Mod B", ["C.esp"] = "Mod C" };

    [Test]
    public static void Errors_and_unbound_properties_are_open_the_advisory_classes_are_not()
    {
        var r = HcCheck.Read(Lines, Mods, null, null, true);
        Assert.Equal(7, r.Listed, "rows listed");
        Assert.Equal(8, r.Total, "houseCARL's own total");
        Assert.Contains("counted 8 findings and listed 7", r.Notes.Single(), "the difference is said");
        var (errors, unbound) = HcCheck.Counts(r.Rows);
        Assert.Equal("record houseCARL could not read", HcCheck.KindWords.GetValueOrDefault("scan_error")?[0], "in words, not \"scan error\"");
        Assert.Equal(2, errors, "dangling + the errors family's scan_error (the scripts family's copy is advisory)");
        Assert.Equal(3, unbound, "nothing settled without scripts / vanilla / carriers");
        Assert.Equal("000800:B.esp", r.Unreadable.Single().FormId, "the unreadable record is named once");
        Assert.Equal("Mod A", r.Rows.First(x => x.Plugin == "A.esp").Mod, "rows carry their mod");
        Assert.Equal(1, r.Rows.First(x => x.Plugin == "A.esp").Advisory, "bound_null is advisory");
    }

    [Test]
    public static void The_base_games_own_unbound_properties_and_author_wide_ones_are_settled()
    {
        var vanilla = new HashSet<string>(["weaponrackactivatescript.da13spellbreaker"], StringComparer.OrdinalIgnoreCase);
        // C.esp carries zadEquipScript on its one record only... and on two records it is still one finding: not every record
        int Carriers(string plugin, string script) => plugin == "C.esp" && script.Equals("zadEquipScript", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        var r = HcCheck.Read(Lines, Mods, null, null, true, vanilla, Carriers);
        var a = r.Rows.First(x => x.Plugin == "A.esp");
        Assert.Equal(1, a.Settled, "the base game leaves DA13Spellbreaker unbound too");
        Assert.Equal(1, a.Open["unbound_object"], "MyQuest.Helper stays open");
        Assert.Equal(1, r.Rows.First(x => x.Plugin == "C.esp").Open["unbound_object"], "one carrier is too few to call it the author's design");
        r = HcCheck.Read([.. Lines, Row("scripts", "unbound_object", "C.esp", "000811:C.esp", "zadEquipScript", "AllowedTool")],
            Mods, null, null, true, vanilla, (p, s) => p == "C.esp" ? 2 : 0);
        var c = r.Rows.First(x => x.Plugin == "C.esp");
        Assert.Equal(2, c.Settled, "unbound on both records that carry the script: the author's design");
        Assert.Equal(0, c.Open.Count, "nothing open");
        r = HcCheck.Read([.. Lines, Row("scripts", "unbound_object", "C.esp", "000811:C.esp", "zadEquipScript", "AllowedTool")],
            Mods, null, null, true, vanilla, (p, s) => p == "C.esp" ? 3 : 0);
        Assert.Equal(2, r.Rows.First(x => x.Plugin == "C.esp").Open["unbound_object"], "bound on the third record: the two are a slip to verify");
    }

    [Test]
    public static void Open_findings_are_grouped_by_target_or_script_property()
    {
        var r = HcCheck.Read([.. Lines, Row("scripts", "unbound_object", "C.esp", "000811:C.esp", "zadEquipScript", "AllowedTool", "declared in zadEquipScript (Form)")],
            Mods, null, null, true);
        Assert.Contains("unbound_object zadEquipScript.AllowedTool: 2 record(s)", r.Rows.First(x => x.Plugin == "C.esp").Groups[0], "one line for both records");
        Assert.Contains("dangling -> 0A1B2C:Skyrim.esm (Static): 1 record(s)", r.Rows.First(x => x.Plugin == "A.esp").Groups[0], "errors first");
        var md = HcCheck.Render(r with { Taken = "2026-10-21T22:00:00" });
        Assert.Contains("## Records houseCARL cannot read (1)", md, "the unreadable records get their own section");
    }

    [Test]
    public static void Vmad_script_names_are_read_past_every_property_kind()
    {
        static byte[] W(string s) => [.. BitConverter.GetBytes((ushort)s.Length), .. System.Text.Encoding.Latin1.GetBytes(s)];
        byte[] vmad =
        [
            5, 0, 2, 0, 2, 0,                                   // version 5, object format 2, 2 scripts
            .. W("First"), 0, 4, 0,                             // status, 4 properties
            .. W("Obj"), 1, 1, .. new byte[8],                  // object
            .. W("Str"), 2, 1, .. W("text"),                    // string
            .. W("Strs"), 12, 1, 2, 0, 0, 0, .. W("a"), .. W("bc"), // string array
            .. W("Ints"), 13, 1, 2, 0, 0, 0, .. new byte[8],    // int array
            .. W("Second\0"), 0, 0, 0,                          // a trailing NUL is trimmed
            .. new byte[] { 0xFF, 0xFF },                       // a damaged fragment part after the scripts
        ];
        byte[] body = [.. "EDID"u8, 3, 0, (byte)'Q', (byte)'1', 0, .. "VMAD"u8, .. BitConverter.GetBytes((ushort)vmad.Length), .. vmad];
        Assert.Equal("First | Second", string.Join(" | ", Concord.Core.Formats.EspVmad.Vmad(body) ?? []), "both names");
        Assert.True(Concord.Core.Formats.EspVmad.Vmad([.. "EDID"u8, 1, 0, 0]) == null, "no VMAD: null");
    }

    [Test]
    public static void Unbound_property_declared_by_a_parent_names_it()
    {
        var f = new HcFinding("scripts", "unbound_object", "A.esp", "000802:A.esp", null, "Quest", null, "Pages", "MyMcm", "declared in SKI_ConfigBase (String[])");
        Assert.Equal("SKI_ConfigBase", f.Declares, "the declaring script");
        Assert.Equal("unbound_object MyMcm.Pages (declared in SKI_ConfigBase)", HcCheck.GroupKey(f), "group key");
    }
}
