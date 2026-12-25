using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>0.2.2: a crash names the object by reference and base record, says when it came back after a note, and names a
/// known cause to check. The log text is cut from a real one (Crash Logger 1.29, game 1.7.104).</summary>
public static class CrashObjectTests
{
    private const string Cell = "\t\tParentCell: ---\n\t\t\tFile: \"Some Patch.esp\"\n\t\t\tModified by: Skyrim.esm -> Some Patch.esp\n\t\t\tName: \"The Bannered Mare\"\n" +
                                "\t\t\tEditorID: \"WhiterunBanneredMare\"\n\t\t\tFormID: 0x0001605E\n\t\t\tFormType: Cell (60)\n";

    private static string Deep(string s) => string.Join("\n", s.Split('\n').Select(l => l.Length > 0 ? "\t" + l : l));

    private static string Node(string slot, string name, string mesh, string file, string id, string? edited = null) =>
        $"\t[{slot}] 0x2808E911480      (BSFadeNode*) \"{name}\" (\"{mesh}\")\n\t\tRTTIName: \"BSFadeNode\"\n" +
        "\t\tChecking Owner: -----\n\t\t\tFile: \"Other.esp\"\n\t\t\tName: \"Some Faction\"\n\t\t\tFormID: 0x0009E1B4\n\t\t\tFormType: Faction (11)\n" +
        $"\t\tChecking User Data: -----\n\t\t\tObject Reference: \n\t\t\tFile: \"{edited ?? file}\"\n" + (edited != null ? $"\t\t\tModified by: {file} -> {edited}\n" : "") +
        $"\t\t\tFormID: 0x{id}\n\t\t\tFormType: Static (34)\n" + Deep(Cell);

    private static string Ref(string slot, string id, string plugin) =>
        $"\t[{slot}] 0x281ED977BA0      (TESObjectREFR*) [0x{id}] (\"{plugin}\")\n\t\tObject Reference: \n\t\tFormType: Static (34)\n" + Cell;

    private static string Log(string time, string reference, bool second = false, string runtime = "1.7.104") =>
        $"CRASH TIME: {time}\nSkyrim SSE v{runtime}\nCrashLoggerSSE v1-29-3-0\n\n" +
        "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF7A11ACF89 SkyrimSE.exe+09DCF89\tmovzx edx, byte ptr [r8+0x1A]\n\n" +
        "POSSIBLE RELEVANT OBJECTS:\n\tRDI: (SkyrimVM*)\n\tRSP+8: (BSFadeNode*) \"MarkerX\" (\"MarkerX.nif\")\n" +
        "\tRSP+40: (TESObjectCELL*) \"The Bannered Mare\" [0x0001605E] (\"Some Patch.esp\") \"The Bannered Mare\"\n" +
        $"\tRSP+90: (TESObjectREFR*) [0x{reference}] (\"Skyrim.esm\")\n\tRSP+C8: (ShadowSceneNode*) \"shadow scene node\"\n\tRSP+D8: (QueuedReference*)\n" +
        (second ? "\tRSP+3F8: (BSFadeNode*) \"GlazedCandles01\" (\"Clutter\\GlazedCandles01.nif\")\n\tRSP+510: (TESObjectREFR*) [0xFE123DC9] (\"Inn.esp\")\n" : "") +
        "\tRSP+600: (PlayerCharacter*) \"Prisoner\" [0x00000014] (\"Skyrim.esm\")\n\n" +
        "REGISTERS:\n\tRDI 0x7FF7A3A01760     (SkyrimVM*)\n\nSTACK:\n" +
        Node("RSP+8  ", "MarkerX", "MarkerX.nif", "Skyrim.esm", "0000003B") + "\t[RSP+10 ] 0x0                (size_t) [0]\n" + Ref("RSP+90 ", reference, "Skyrim.esm") +
        "\t[RSP+E0 ] 0x281ED977BA0      (TESObjectREFR*) See RSP+90\n" +
        (second ? Node("RSP+3F8", "GlazedCandles01", "Clutter\\GlazedCandles01.nif", "Skyrim.esm", "000D5A3B", "Lights.esp") + Ref("RSP+510", "FE123DC9", "Inn.esp") : "") +
        "\nMODULES:\n\tSkyrimSE.exe 0x7FF7A07D0000\n";

    private static T With<T>(Func<Func<string, string, CrashLog>, T> f)
    {
        var dir = Directory.CreateTempSubdirectory("concord-crashobj-").FullName;
        try
        {
            return f((name, text) =>
            {
                var file = Path.Combine(dir, name);
                File.WriteAllText(file, text);
                return CrashLogs.Parse(file);
            });
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_object_is_named_by_reference_and_base_record()
    {
        var log = With(p => p("crash-2026-12-22-23-48-17.log", Log("2026-12-22 23:48:17", "FF00116B")));
        Assert.Equal(1, log.Near.Count, "the marker's mesh and its reference are one object; the player and the cell are none");
        var o = log.Near[0];
        Assert.Equal("FF00116B", o.Reference!, "reference");
        Assert.True(o.MadeWhilePlaying && o.Plugin == null && o.Inferred, "FF: made while playing, in no plugin");
        Assert.Equal("XMarker 00003B in Skyrim.esm", $"{o.BaseName} {o.Base} in {o.BasePlugin}", "base record, not the owner faction");
        Assert.Equal("The Bannered Mare", o.Cell!, "cell");
        Assert.Equal("MarkerX (mesh MarkerX.nif), reference FF00116B (made while playing, so no plugin has it), base record XMarker 00003B in Skyrim.esm, " +
                     "in The Bannered Mare (cell 0001605E)", o.Say, "the line");
        Assert.True(log.QueuedLoad, "a load was waiting");
    }

    [Test]
    public static void Two_meshes_and_two_references_pair_in_order()
    {
        var near = With(p => p("a.log", Log("2026-12-22 22:58:12", "FF0011BE", second: true))).Near;
        Assert.Equal(2, near.Count, "two objects");
        Assert.Equal("FF0011BE MarkerX.nif", $"{near[0].Reference} {near[0].Mesh}", "the marker first");
        Assert.Equal("FE123DC9 0D5A3B in Skyrim.esm", $"{near[1].Reference} {near[1].Base} in {near[1].BasePlugin}", "the base record's own plugin, not the last one that edited it");
        Assert.Equal("Inn.esp", near[1].Plugin!, "the placed one's plugin");
    }

    [Test]
    public static void Came_back_after_any_note_and_what_the_logs_share()
    {
        var logs = With(p => new List<CrashLog>
        {
            p("a.log", Log("2026-12-22 22:58:12", "FF0011BE", second: true)), p("b.log", Log("2026-12-22 23:29:21", "FF001178")), p("c.log", Log("2026-12-22 23:48:17", "FF00116B")),
        });
        CrashGroup Of(string verdict, string at) => CrashLogs.Triage("x", logs, null, [new CrashVerdict
            { Signature = "EXCEPTION_ACCESS_VIOLATION at SkyrimSE.exe+09DCF89", Exception = "EXCEPTION_ACCESS_VIOLATION", Verdict = verdict, At = at }]).Groups.Single();
        var g = Of("open", "2026-12-22T23:04:06");
        Assert.Equal("came back 25 min after your note of 2026-12-22 23:04; 2 crashes since", g.CameBackSay!, "an open note");
        Assert.Equal(2, g.AfterNote, "two after it");
        Assert.False(g.Reopened, "only a crash marked fixed is reopened");
        Assert.True(Of("fixed", "2026-12-22T23:04:06") is { Reopened: true, CameBackSay: not null }, "fixed: both");
        Assert.True(Of("open", "2026-12-22T23:50:00") is { CameBackSay: null, AfterNote: 0 }, "a note after the last crash: it did not come back");
        Assert.True(CrashLogs.Triage("x", logs, null).Groups[0].CameBackSay == null, "no note, nothing to come back after");
        Assert.True(g.Shared.Contains("mesh MarkerX.nif") && g.Shared.Contains("base record XMarker 00003B in Skyrim.esm") && !g.Shared.Any(s => s.Contains("Glazed")), string.Join("; ", g.Shared));
        Assert.Contains("FF0011BE, FF001178, FF00116B", g.Differs.Single(), "the numbers differ");
        var help = HelpText.ForCrash(g, new HelpText.Versions(null, null, null));
        Assert.Contains("It came back 25 min after a note of 2026-12-22 23:04", help, "copy for help says so");
        Assert.Contains("Nearest object: MarkerX (mesh MarkerX.nif), reference FF00116B", help, "and names the object");
    }

    [Test]
    public static void The_marker_crash_is_a_known_cause_to_check()
    {
        var causes = KnownFixes.Causes();
        var text = Log("2026-12-22 23:48:17", "FF00116B");
        var c = KnownFixes.CausesOf(causes, "SkyrimSE.exe+09DCF89", () => text).Single();
        Assert.Equal("marker-holder-count", c.Match.Id, "the shipped rule matches");
        Assert.Equal(0, KnownFixes.CausesOf(causes, "SkyrimSE.exe+09DCF89", () => text.Replace("MarkerX.nif", "Chair.nif")).Count(), "another object: not this cause");
        Assert.Equal(0, KnownFixes.CausesOf(causes, "SkyrimSE.exe+09DCF89", () => Log("2026-12-22 23:48:17", "FF00116B", runtime: "1.6.1170")).Count(), "the offset is of game 1.7.104");
        Assert.Equal(0, KnownFixes.CausesOf(causes, "SkyrimSE.exe+01B4D9F", () => text).Count(), "another place");
        var r = KnownCauseRef.Of(c, null);
        Assert.Equal("known cause, check if you have both mods", r.Head, "never as a verdict");
        Assert.Contains("Dynamic Candles NG: not in this list; Dynamic Footprints: not in this list", r.Have, "which of them is here");
        // seen only after coc from the main menu; with a loaded save the count was given back (markercrash_1222): nobody has to turn a mod off
        Assert.True(r.Say.Contains("coc from the main menu") && r.Do.Contains("Then load a save") && r.Do.Contains("You do not need to turn off either mod"), r.Say + " | " + r.Do);
        Assert.True(r.Source.Length > 0 && r.Mods.All(m => m.Url.StartsWith("https://www.nexusmods.com/skyrimspecialedition/mods/", StringComparison.Ordinal)), "source and pages");
        Assert.Equal("known cause, check if you have both mods: A marker whose holder count ran over", HelpText.Cause(new CrashGroup { KnownCauses = [r] })!, "copy for help");
    }
}
