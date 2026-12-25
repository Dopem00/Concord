using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>SKSE's plugin loading rules as Concord judges them (SkseDlls.Judge), and which file changes a map rests on
/// (ChangeRules, ConfigRoles.ByPath).</summary>
public static class RuleTests
{
    private const string Game = "1.7.104.0", Skse = "2.3.1";
    private static uint Unix(int y, int m, int d) => (uint)new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private static SkseDllHeader AddressLibrary(uint linked, bool v5 = false) =>
        new("version-data", linked, 1, "Test", null, "1.0.0.0", SkseDll.AddressLibraryPostAE | SkseDll.StructsPost629, v5 ? SkseDll.AddressLibraryV5 : 0, [], null);

    [Test]
    public static void Version_packing_round_trips()
    {
        Assert.Equal("1.7.104.0", SkseDll.Unpack(SkseDll.Pack("1.7.104.0")), "pack / unpack");
        Assert.Equal(0x01070680u, SkseDll.Pack("1.7.104"), "SKSE's packed 1.7.104");
    }

    [Test]
    public static void Se_era_plugin_is_refused_on_ae()
    {
        Assert.Equal("refused", SkseDlls.Judge(new SkseDllHeader("query-only", Unix(2020, 1, 1)), Game, Skse).Verdict, "SKSEPlugin_Query only");
        Assert.Equal("helper", SkseDlls.Judge(new SkseDllHeader("none", Unix(2020, 1, 1)), Game, Skse).Verdict, "no exports");
    }

    [Test]
    public static void Skse_231_address_library_date_rule()
    {
        Assert.Equal("refused", SkseDlls.Judge(AddressLibrary(Unix(2024, 1, 1)), Game, Skse).Verdict, "linked before 2025-05-26, no v5 bit");
        Assert.Equal("ok", SkseDlls.Judge(AddressLibrary(Unix(2025, 6, 1)), Game, Skse).Verdict, "linked after the cut-off");
        Assert.Equal("ok", SkseDlls.Judge(AddressLibrary(Unix(2023, 3, 10), v5: true), Game, Skse).Verdict, "old, but marked for v5");
        Assert.Equal("ok", SkseDlls.Judge(AddressLibrary(Unix(2024, 1, 1)), Game, "2.2.6").Verdict, "SKSE before 2.3.1 has no such rule");
        Assert.Equal("ok", SkseDlls.Judge(AddressLibrary(Unix(2099, 8, 8)), Game, Skse).Verdict, "a future date passes the check");
    }

    [Test]
    public static void Runtime_list_and_minimum()
    {
        var listed = new SkseDllHeader("version-data", Unix(2025, 1, 1), 1, "Test", Compatible: ["1.7.104.0"]);
        Assert.Equal("ok", SkseDlls.Judge(listed, Game, Skse).Verdict, "built for this runtime");
        Assert.Equal("refused", SkseDlls.Judge(listed with { Compatible = ["1.6.1170.0"] }, Game, Skse).Verdict, "built for another runtime");
        var needsNewer = AddressLibrary(Unix(2026, 1, 1)) with { XseMinimum = "2.4.0" };
        Assert.Equal("refused", SkseDlls.Judge(needsNewer, Game, Skse).Verdict, "needs a newer SKSE");
        var sig = new SkseDllHeader("version-data", Unix(2020, 1, 1), 1, "Test", Independence: SkseDll.Signatures | SkseDll.StructsPost629);
        Assert.Equal("ok", SkseDlls.Judge(sig, Game, Skse).Verdict, "signature scanning");
    }

    [Test]
    public static void Change_rules_kinds()
    {
        Assert.Equal("noise", ChangeRules.Kind("skse/plugins/bugfixessse.log"), "a log");
        Assert.Equal("noise", ChangeRules.Kind("celloffsets/foo.esp/tamriel.fco"), "a cell offset cache");
        Assert.Equal("noise", ChangeRules.Kind("skse/plugins/mudynamicnormalmap/shader/compiled/cs.cso"), "a runtime-compiled shader");
        Assert.Equal("noise", ChangeRules.Kind("skse/plugins/example_mod/prompt_state.json"), "a runtime state file");
        Assert.Equal("noise", ChangeRules.Kind("skse/plugins/enginefixes_snct.ini"), "Engine Fixes' sound category volumes");
        Assert.Equal("generated", ChangeRules.Kind("scripts/fnis_aa2.pex"), "a patcher-generated script");
        Assert.Equal("settings", ChangeRules.Kind("skse/plugins/bugfixessse.json"), "a plugin's settings file");
        Assert.Equal("settings", ChangeRules.Kind("skse/plugins/communityshaders/settingsdefault.json"), "named settings");
        Assert.Equal("content", ChangeRules.Kind("scripts/myscript.pex"), "a script");
        Assert.True(ChangeRules.RuntimeLayer("<overwrite>") && ChangeRules.RuntimeLayer("Pandora Output") && ChangeRules.RuntimeLayer("Overwrite File"),
            "overwrite, generated output and overwrite kept as a mod");
        Assert.False(ChangeRules.RuntimeLayer("Some Patch"), "a real patch");
    }
}
