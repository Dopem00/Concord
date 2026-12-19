using Concord.Core.Formats;

namespace Concord.Tests;

/// <summary>The bytecode proofs (Pex): which value of a setting lets a roll run, and when nothing may be claimed. One
/// fixture function per case (Fixtures\ConcordTestGates.psc). A wrong rule here becomes a wrong setting decision.</summary>
public static class PexProofTests
{
    private static readonly Lazy<PexScript> Script = new(() => Fixtures.Pex("ConcordTestGates"));

    private static PexRoll Roll(string function) =>
        Assert.NotNull(Script.Value.Rolls.FirstOrDefault(r => r.InFunction.Equals(function, StringComparison.OrdinalIgnoreCase)), $"a roll in {function}");

    private static bool Is(PexSource s, string name) => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || s.Name.EndsWith("." + name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The rule for the gate on a source (around the call, or around the test with test: true), or "absent".</summary>
    private static string? Rule(PexRoll r, string source, bool test = false)
    {
        var gates = test ? r.TestGates ?? [] : r.Gates;
        var rules = test ? r.TestGateRules ?? [] : r.GateRules ?? [];
        var i = gates.FindIndex(g => Is(g, source));
        return i < 0 ? "absent" : i < rules.Count ? rules[i] : null;
    }

    [Test]
    public static void PlainGate_runs_only_when_true()
    {
        var r = Roll("PlainGate");
        Assert.True(r.Plain, "the roll's test is a plain if");
        Assert.Equal("true", Rule(r, "Enabled"), "gate Enabled");
        Assert.True(r.Chances.Any(c => c.Op == "<=" && Is(c.Against, "Chance")), "chance: roll <= Chance");
    }

    [Test]
    public static void NegatedElse_runs_only_when_true()
    {
        Assert.Equal("true", Rule(Roll("NegatedElse"), "Enabled"), "the else part of 'If !Enabled'");
    }

    [Test]
    public static void OrChance_proves_nothing()
    {
        var r = Roll("OrChance");
        Assert.False(r.Plain, "a roll inside an or is not a plain if");
        Assert.True((r.GateRules ?? []).All(x => x == null) && (r.TestGateRules ?? []).All(x => x == null), "no rule may come out of 'Chance >= 100 || roll'");
    }

    [Test]
    public static void AndChain_is_never_wrong()
    {
        var r = Roll("AndChain");
        foreach (var rule in new[] { Rule(r, "Enabled"), Rule(r, "Enabled", test: true) })
            Assert.True(rule is null or "absent" or "true", $"Enabled in 'Enabled && roll' may only be 'true' or unproven, got {rule}");
    }

    [Test]
    public static void GlobalLiteral_reads_a_cast_literal()
    {
        Assert.Equal("== 1", Rule(Roll("GlobalLiteral"), "Mode"), "a float global compared with an int literal");
    }

    [Test]
    public static void MergedLocal_proves_nothing()
    {
        var r = Roll("MergedLocal");
        Assert.True(r.Gates.Select((g, i) => (g, i)).All(x => !Is(x.g, "x") && !Is(x.g, "Enabled") || (r.GateRules ?? [])[x.i] == null),
            "a local set inside an if proves nothing");
    }

    [Test]
    public static void Computed_proves_nothing()
    {
        var r = Roll("Computed");
        Assert.True((r.GateRules ?? []).All(x => x == null), "'Chance - 1 == 0' is no rule on Chance");
    }

    [Test]
    public static void RollFirst_gets_a_test_gate()
    {
        var r = Roll("RollFirst");
        Assert.Equal("absent", Rule(r, "Enabled"), "the if is not around the call");
        Assert.Equal("true", Rule(r, "Enabled", test: true), "the if is around the test");
    }

    [Test]
    public static void Chatter_helper_is_chatter()
    {
        var s = Script.Value;
        var notify = Assert.NotNull(s.FunctionEffects.GetValueOrDefault("concordtestgates.notify"), "Notify's effects");
        Assert.True(notify.Chatter && !notify.Other && notify.Calls.Count == 0, "Notify only notifies");
        var viaHelper = s.GateUses.First(u => u.InFunction == "Chatter" && Is(u.Cond, "Messages"));
        Assert.True(viaHelper.Does.Calls.Contains("concordtestgates.notify"), "the if in Chatter calls Notify");
        var direct = s.GateUses.First(u => u.InFunction == "ChatterDirect" && Is(u.Cond, "Messages"));
        Assert.True(direct.Does.Chatter && !direct.Does.Other, "the if in ChatterDirect notifies directly");
        Assert.Equal("true", direct.Rule, "Messages runs the notification when true");
    }

    [Test]
    public static void Mechanic_is_not_chatter()
    {
        var s = Script.Value;
        var use = s.GateUses.First(u => u.InFunction == "Mechanic" && Is(u.Cond, "Enabled"));
        Assert.True(use.Does.Calls.Contains("concordtestgates.dothing"), "the if in Mechanic calls DoThing");
        var doThing = Assert.NotNull(s.FunctionEffects.GetValueOrDefault("concordtestgates.dothing"), "DoThing's effects");
        Assert.True(doThing.Calls.Contains("globalvariable.setvalue"), "DoThing sets a global");
    }

    [Test]
    public static void Chance_handed_to_a_helper_is_recorded()
    {
        var a = Script.Value.ArgSources.FirstOrDefault(x => x.Function.Equals("Maybe", StringComparison.OrdinalIgnoreCase));
        a = Assert.NotNull(a, "Maybe's call site");
        Assert.Equal(0, a.Arg, "the first argument");
        Assert.True(Is(a.Source, "Chance"), $"handed Chance (got {a.Source})");
        Assert.Equal("ConcordTestGates", a.TargetType, "called on the script itself");
        Assert.True(Roll("Maybe").Chances.Any(c => c.Against.Kind == "param"), "Maybe's chance is its parameter");
    }

    [Test]
    public static void Compile_time_is_read()
    {
        Assert.True(Script.Value.Compiled > 1_700_000_000, $"a compile time from the header (got {Script.Value.Compiled})");
    }
}
