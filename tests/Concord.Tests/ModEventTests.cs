using Concord.Core.Formats;
using Concord.Core.Papyrus;

namespace Concord.Tests;

/// <summary>Findings 1 and 2 of the 21 Oct field report: call arguments built in temps read as what they were made from
/// (PexCall.Shown), and a listener's mod events traced to the senders' arguments (ModEventTrace), on the fixtures
/// ConcordTestEventSend / ConcordTestEventListen.</summary>
public static class ModEventTests
{
    private static readonly Lazy<PexScript> Send = new(() => Fixtures.Pex("ConcordTestEventSend"));
    private static readonly Lazy<PexScript> Listen = new(() => Fixtures.Pex("ConcordTestEventListen"));

    private static PexScript? Get(string n) => n switch
    {
        "ConcordTestEventSend" => Send.Value, "ConcordTestEventListen" => Listen.Value, _ => null,
    };

    [Test]
    public static void Temp_arguments_read_one_assignment_back()
    {
        var add = Assert.NotNull(Send.Value.Calls.FirstOrDefault(c => c.Function.Equals("AddItem", StringComparison.OrdinalIgnoreCase)), "AddItem call");
        var text = Concord.Core.Extract.RecordsExtractor.Render(add);
        Assert.False(text.Contains("::temp"), $"no temp left: {text}");
        Assert.Contains("(form)Gold001", text, "the cast property");
        Assert.Contains("Count / 2", text, "the arithmetic");
    }

    [Test]
    public static void SendModEvent_arguments_reach_the_handler()
    {
        var rows = ModEventTrace.Trace(Listen.Value, Get, new Dictionary<string, List<string>>
        {
            ["CT_Paid"] = ["ConcordTestEventSend"], ["CT_Custom"] = ["ConcordTestEventSend"],
        });
        var paid = rows.Single(r => r.Event == "CT_Paid");
        Assert.Equal("OnPaid", paid.Handler, "the handler the register names");
        var s = paid.Senders.Single();
        Assert.Equal("Pay", s.InFunction, "sender function");
        Assert.Contains("strArg = <Who + \"_paid\">", string.Join("; ", s.Values), "strArg by the handler's name");
        Assert.Contains("numArg = <(Float)Count>", string.Join("; ", s.Values), "numArg");
        Assert.Null(paid.Note, "traced: no note");
    }

    [Test]
    public static void Custom_event_pushes_map_to_the_handler_parameters()
    {
        var rows = ModEventTrace.Trace(Listen.Value, Get, new Dictionary<string, List<string>> { ["CT_Custom"] = ["ConcordTestEventSend"] });
        var v = string.Join("; ", rows.Single(r => r.Event == "CT_Custom").Senders.Single().Values);
        Assert.Equal("akTarget = <(form)akTarget>; asWhat = \"struggle\"; aiCount = <Count>", v, "pushes in order, named by OnCustom's parameters");
    }

    [Test]
    public static void Untraceable_event_says_so()
    {
        var rows = ModEventTrace.Trace(Listen.Value, Get, new Dictionary<string, List<string>>());
        var dll = rows.Single(r => r.Event == "CT_FromDll");
        Assert.True(dll.Senders.Count == 0, "nothing sends it");
        Assert.Contains("not traceable", dll.Note ?? "", "the output says it cannot be traced");
        Assert.Contains("deps has not run", ModEventTrace.Trace(Listen.Value, Get, null).Single(r => r.Event == "CT_FromDll").Note ?? "", "and why, without deps");
    }
}
