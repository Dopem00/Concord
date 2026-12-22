using Concord.Core.Extract;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>Backlog round (18 Dec): open follow-ups from HANDOVER-history.md, one test per fix.</summary>
public static class BacklogTests
{
    [Test]
    public static void An_all_capitals_call_stack_header_keeps_its_frames()
    {
        var dir = Directory.CreateTempSubdirectory("concord-backlog").FullName;
        try
        {
            var file = Path.Combine(dir, "crash-2026-12-18-12-00-00.log");
            File.WriteAllLines(file,
            [
                "Skyrim SSE v1.6.1170",
                "",
                "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FFB12A2B3C4 SkyrimNet.dll+1A2B3C4",
                "",
                "CALL STACK:",
                "\t[ 0][P] 0x7FFB12A2B3C4 SkyrimNet.dll+1A2B3C4",
                "\t[ 1][P] 0x7FF6A0001000 SkyrimSE.exe+0001000 -> 12345+0x10",
                "",
                "REGISTERS:",
                "\t[ 0][P] 0x7FF6A0002000 Other.dll+0002000",
            ]);
            var log = CrashLogs.Parse(file);
            Assert.Equal("SkyrimNet.dll,SkyrimSE.exe", string.Join(",", log.Stack), "frames under \"CALL STACK:\" read, the next section's not");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_menu_houseCARL_cannot_decompile_gets_its_pages_from_the_compiled_code()
    {
        var ctx = new ExtractContext
        {
            Data = new VirtualData(),
            ScriptParents = new(StringComparer.OrdinalIgnoreCase) { ["ConcordTestMenu"] = "SKI_ConfigBase", ["SKI_ConfigBase"] = "Quest" },
            Translations = new() { ["$General"] = "General", ["$Advanced"] = "Advanced", ["$Debug"] = "Debug", ["$Enabled"] = "Enabled" },
            ConfigBaseScripts = [],
        };
        var bytes = File.ReadAllBytes(Path.Combine(Fixtures.Dir, "ConcordTestMenu.pex"));
        var menu = SkyUiMcmExtractor.Extract([("scripts/concordtestmenu.pex", () => bytes)], ctx, []).Single();
        string? PageOf(string label) => menu.Options.Single(o => o.RawText == label).Page;
        Assert.Equal("(opening page)", PageOf("Welcome"), "page == \"\" is the opening page");
        Assert.Equal("General", PageOf("$Enabled"), "page == Pages[0], resolved from OnConfigInit and translated");
        Assert.Equal("$General", menu.Options.Single(o => o.RawText == "$Enabled").RawPage, "the raw page MCM Recorder finds it by");
        Assert.Equal("General", PageOf("Rate"), "the same branch");
        Assert.Equal("Advanced", PageOf("Advanced thing"), "a helper called under a literal test");
        Assert.Equal("Advanced", PageOf("Deep"), "a helper of a helper");
        Assert.Equal("Debug", PageOf("Debug info"), "the page parameter handed on and tested in the helper");
        Assert.Null(PageOf("Either page"), "a helper called under two pages: none");
        Assert.Null(PageOf("Footer"), "outside every page test: none");
        Assert.Contains("pages read from the compiled code: 6 of 8", string.Join("\n", menu.Notes), "the menu says where its pages come from");
    }

    private static string Row(Dictionary<string, string?> r) => System.Text.Json.JsonSerializer.Serialize(r);

    [Test]
    public static void Facegen_and_dialogue_findings_join_the_houseCARL_check_without_changing_its_counts()
    {
        // houseCARL 2.2.x rows (one schema for every family): a facegen row names no plugin, only the record winner
        string Face(string cls, string editorId, string winner) => Row(new()
        {
            ["family"] = "facegen", ["class"] = cls, ["plugin"] = null, ["formid"] = "0132AA:Skyrim.esm", ["editorid"] = editorId,
            ["defining_master"] = "Skyrim.esm", ["record_winner"] = winner, ["mesh_winner"] = "Faces Mod (loose)",
            ["tint_winner"] = "Skyrim - Textures1.bsa (BSA) in Texture Mod", ["owning_mod"] = "Faces Mod", ["fix"] = "Re-place BOTH halves from one source.",
        });
        string[] lines =
        [
            """{"housecarl_artifact":1,"tool":"housecarl_check","row_count":5,"total":5,"epoch":"e2-test"}""",
            Row(new() { ["family"] = "errors", ["class"] = "dangling", ["plugin"] = "A.esp", ["formid"] = "000801:A.esp", ["record_type"] = "Static", ["target"] = "0A1B2C:Skyrim.esm" }),
            Face("split_bake", "NpcOne", "A.esp"),
            Face("stale_bake", "NpcTwo", "A.esp"),
            Face("family_split", "NpcThree", "A.esp"),
            Row(new() { ["family"] = "dialogue", ["class"] = "missing_fuz", ["plugin"] = "B.esp", ["formid"] = "000900:B.esp", ["record_type"] = "INFO", ["detail"] = "sound\\voice\\b.esp\\x.fuz" }),
        ];
        var mods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["A.esp"] = "Mod A", ["B.esp"] = "Mod B" };
        var r = HcCheck.Read(lines, mods, null, null, false) with { Faces = true, Seeds = 3 };
        var a = r.Rows.Single(x => x.Plugin == "A.esp");
        Assert.Equal(1, a.Open["dangling"], "the error stays");
        Assert.Equal(1, a.Open["facegen:split_bake"], "a face is filed under its record winner, its class prefixed");
        Assert.False(a.Open.ContainsKey("facegen:family_split"), "family_split is advisory");
        Assert.Equal((1, 0), HcCheck.Counts(r.Rows), "errors / unbound counts as before: faces and dialogue are not errors");
        Assert.Equal((1, 2), HcCheck.MoreCounts(r.Rows), "dialogue and faces counted on their own");
        Assert.Contains("facegen split_bake: mesh Faces Mod (loose) / tint Skyrim - Textures1.bsa (BSA) in Texture Mod", string.Join("\n", a.Groups), "faces grouped by the two winners");
        var md = HcCheck.Render(r);
        Assert.Contains("+ facegen + dialogue (3 quests)", md, "the report names the families that ran");
        Assert.Contains("fix: Re-place BOTH halves", HcCheck.Describe(a.Findings.First(f => f.Family == "facegen")), "houseCARL's fix sentence is kept");
        Assert.Contains("1 dialogue:missing_fuz", md, "a dialogue finding is open");
    }
}
