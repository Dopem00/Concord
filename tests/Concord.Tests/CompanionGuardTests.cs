using System.Text.Json.Nodes;
using Concord.Core.Live;

namespace Concord.Tests;

/// <summary>Review 22 Dec, C19 / C20: 'live apply --write' is refused on a companion / Concord version mismatch, an MCM
/// Bridge the companion was not tested on, and (per option) a label fallback, unless --force; the apply summary names
/// a fallback and a timed-out write.</summary>
public static class CompanionGuardTests
{
    private static JsonObject Status(string? bridge) =>
        JsonNode.Parse(bridge == null
            ? """{"companion":"0.2.0","bridge_loaded":true,"state":"idle"}"""
            : $$"""{"companion":"0.2.0","bridge_loaded":true,"bridge_version":"{{bridge}}","state":"idle"}""")!.AsObject();

    [Test]
    public static void Write_is_refused_on_a_version_mismatch_unless_forced()
    {
        var note = "the companion is version 0.1.0, Concord is 0.2.0 - install ConcordCompanion-0.2.0.zip";
        var refusal = Companion.WriteRefusal(Status("1.2.0"), note, force: false);
        Assert.Contains("version 0.1.0", refusal ?? "", "the mismatch is named");
        Assert.Contains("--force", refusal ?? "", "and the way past it");
        Assert.Contains("nothing was sent", refusal ?? "", "and that nothing was written");
        Assert.True(Companion.WriteRefusal(Status("1.2.0"), note, force: true) == null, "--force sends it");
        Assert.True(Companion.WriteRefusal(Status("1.2.0"), null, force: false) == null, "same version, known Bridge: sent");
    }

    [Test]
    public static void Write_is_refused_on_an_unknown_or_untested_bridge()
    {
        Assert.True(Companion.WriteRefusal(Status("1.1.0"), null, false) == null, "1.1.0 tested");
        Assert.True(Companion.WriteRefusal(Status("1.2.0.0"), null, false) == null, "a file version's .0 is dropped");
        Assert.Contains("MCM Bridge 1.3.0 is not a version", Companion.WriteRefusal(Status("1.3.0"), null, false) ?? "", "untested build");
        Assert.Contains("does not say which MCM Bridge", Companion.WriteRefusal(Status(null), null, false) ?? "", "an older companion says none");
        Assert.Contains("does not say which MCM Bridge", Companion.WriteRefusal(Status("unknown"), null, false) ?? "", "a DLL without a version");
        Assert.Contains("no companion status", Companion.WriteRefusal(null, null, false) ?? "", "nothing to check");
        Assert.True(Companion.WriteRefusal(Status("1.3.0"), null, true) == null, "--force");
    }

    [Test]
    public static void Apply_summary_names_a_fallback_and_a_timed_out_write()
    {
        var result = JsonNode.Parse("""
            {"summary":{"would_set":2,"timed_out":1,"fallback_refused":1},"changes":[
              {"change":{"mcm_id":"m","page":"P","option":{"label":"$A","state":"old"}},"status":"would_set","matched_by":"label",
               "fallback":"its state \"old\" matched no single control on the page; found by label instead"},
              {"change":{"mcm_id":"m","page":"P","option":{"label":"$B"}},"status":"would_set","matched_by":"label"},
              {"change":{"mcm_id":"m","page":"P","option":{"label":"$C"}},"status":"timed_out",
               "detail":"SetSliderValue timed out; check the option in game (the change may still land)"},
              {"change":{"mcm_id":"m","page":"P","option":{"label":"$D","state":"gone"}},"status":"fallback_refused",
               "fallback":"its state \"gone\" matched no single control on the page; found by label instead",
               "detail":"nothing set: dump the menu again and make the change from the new dump (--force sets it anyway)"}]}
            """)!.AsObject();
        var (_, problems) = Companion.ApplySummary(result);
        Assert.Equal(3, problems.Count, "the fallback dry run, the timeout and the refusal; not the plain label match: " + string.Join("; ", problems));
        Assert.Contains("$A: would_set - its state \"old\" matched no single control", problems[0], "the fallback is said");
        Assert.Contains("--write refuses it unless --force", problems[0], "and what a write does with it");
        Assert.Contains("$C: timed_out - SetSliderValue timed out; check the option in game", problems[1], "a timeout is not 'failed'");
        Assert.Contains("$D: fallback_refused - nothing set", problems[2], "the refusal");
        Assert.False(problems[2].Contains("--write refuses it"), "said once");
    }
}
