using Concord.Core.Formats;

namespace Concord.Tests;

/// <summary>Rule B11's HUD half at the bytecode level (Fixtures\ConcordTestHud.psc): what a widget-drawing function reads
/// and what a message reports, as PexEffects.Reads - the values HudStats and the chatter switches are matched on.</summary>
public static class HudTests
{
    private static readonly Lazy<PexScript> Script = new(() => Fixtures.Pex("ConcordTestHud"));

    private static PexGateUse Gate(string function) =>
        Assert.NotNull(Script.Value.GateUses.FirstOrDefault(u => u.InFunction.Equals(function, StringComparison.OrdinalIgnoreCase) &&
                                                                 u.Cond.Name.EndsWith("ShowMessages", StringComparison.OrdinalIgnoreCase)),
            $"the ShowMessages if in {function}");

    [Test]
    public static void A_widget_call_and_the_number_it_shows()
    {
        var e = Assert.NotNull(Script.Value.FunctionEffects.GetValueOrDefault("concordtesthud.draw"), "Draw's effects");
        Assert.True(e.Calls.Contains("iwant_widgets.setmeterpercent"), $"the widget call by its type ({string.Join(", ", e.Calls)})");
        Assert.True((e.Reads ?? []).Contains("concordteststat.getlevel"), $"the getter it shows ({string.Join(", ", e.Reads ?? [])})");
    }

    [Test]
    public static void A_message_reports_what_it_reads()
    {
        var u = Gate("Report");
        Assert.Equal("true", u.Rule, "the message runs only when ShowMessages is true");
        Assert.True(u.Does.Chatter && !u.Does.Other, "a notification and nothing else");
        Assert.True((u.Does.Reads ?? []).Contains("concordteststat.getlevel"), $"what it reports ({string.Join(", ", u.Does.Reads ?? [])})");
    }

    [Test]
    public static void A_helper_message_reports_what_is_handed_to_it()
    {
        var u = Gate("ReportViaHelper");
        Assert.True(u.Does.Calls.Contains("concordtesthud.tell"), "the helper it calls");
        Assert.True((u.Does.Reads ?? []).Contains("concordteststat.getlevel"), "the value read before the call is the guarded code's");
        var helper = Assert.NotNull(Script.Value.FunctionEffects.GetValueOrDefault("concordtesthud.tell"), "the helper's effects");
        Assert.True(helper.Chatter && !helper.Other && helper.Calls.Count == 0, "the helper only notifies");
    }
}
