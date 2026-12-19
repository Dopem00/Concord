using Concord.Core.Deps;
using Concord.Core.SkyrimNet;

namespace Concord.Tests;

/// <summary>Findings 3, 4 and 6 of the 21 Oct field report (Concord on "SkyrimNet Rebuild"): the not-assessed mods listed
/// in awareness.md, the Nexus check's lower-case "current" section and version pins, SkyrimNet plugins that need a newer
/// SkyrimNet. Findings 1 and 2 are ModEventTests.</summary>
public static class FieldReportTests
{
    private static SnAwarenessRow Row(string mod, string verdict) => new(mod, [], [], [], [], [], [], [], [], verdict);

    [Test]
    public static void Awareness_lists_the_not_assessed_mods()
    {
        var md = SnAwareness.Render([Row("Visible Mod", "visible"), Row("LMAO", "not assessed"), Row("Prison Overhaul", "not assessed")]);
        Assert.Contains("## not assessed (2)", md, "a section with the count");
        Assert.Contains("LMAO, Prison Overhaul", md, "the mods by name");
    }

    // houseCARL's housecarl_nexus_check_updates answer of 21 Oct, as it came
    private const string CheckText = """
        Update check (file-level) — 3 mod(s): 0 file-removed · 1 outdated · 0 file-gone · 1 no-fileid · 1 current · 0 latest-only · 0 not-found

        OUTDATED — an installed file was RETIRED to OLD/ARCHIVED (grab the newest same-name file) (1):
          [123521] The Dragonborn's Bestiary
              · file #525973 'The Dragonborn's Bestiary' v1.4 [OLD_VERSION] — RETIRED; newest 'The Dragonborn's Bestiary' v1.5.2 (2025-02-09)

        current — the exact file you installed is still a live file on the page (1):
          [37085] Embers XD
              · file #821730 'Embers XD' v3.3.0 [MAIN] — current

        no-fileid — best-effort notes (1):
          [555] Something
        """;

    [Test]
    public static void Lower_case_current_section_is_not_outdated()
    {
        var d = NexusFacts.ParseUpdateCheck(CheckText);
        Assert.Equal("current", d["37085"].Verdict, "Embers XD sits under 'current —', not the OUTDATED section above it");
        Assert.Equal("outdated", d["123521"].Verdict, "the Bestiary is retired");
        Assert.Equal("The Dragonborn's Bestiary v1.5.2", d["123521"].Newest, "its newest same-name file");
        Assert.False(d.ContainsKey("555"), "a section with no verdict gives none");
        Assert.Equal("current", NexusFacts.Verdict([new NexusFile("821730", "Embers XD", "3.3.0", "MAIN")]), "a stale cached 'outdated' is decided by the MAIN category");
    }

    private static NexusReport Report(string requirerNotes)
    {
        var old = new NexusMod { Mod = "The Dragonborn's Bestiary", ModId = "123521", InstalledVersion = "1.4.0.0", PageName = "The Dragonborn's Bestiary", Verdict = "outdated" };
        var patch = new NexusMod { Mod = "The Dragonborn's Bestiary - 1.7.104 DLL", ModId = "189566", Verdict = "current",
            Requirements = [new NexusRequirement("123521", "The Dragonborn's Bestiary", requirerNotes, false, "The Dragonborn's Bestiary")] };
        return new NexusReport { Mods = [old, patch] };
    }

    [Test]
    public static void Requirer_naming_the_installed_version_pins_it()
    {
        var desc = NexusFacts.PlainText("You [b]must[/b] have the original mod installed: [url=https://www.nexusmods.com/skyrimspecialedition/mods/123521]" +
                                        "The Dragonborn&#39;s Bestiary[/url] v1.4.0 by [b]JPSteel2[/b].\n<br />[b]The Dragonborn's Bestiary — 1.7.104 Patch[/b]");
        var r = Report("Absolute necessary.");
        NexusFacts.ApplyPins(r, new Dictionary<string, string> { ["189566"] = desc });
        var b = r.Mods[0];
        Assert.Equal("pinned", b.Verdict, "the DLL patch's page names v1.4.0, the installed version");
        Assert.Contains("189566", b.PinnedBy ?? "", "and says which mod pins it");
        Assert.Contains("Retired, but kept", NexusFacts.Render(r), "its own section, not the newer-file list");
    }

    [Test]
    public static void Requirer_naming_another_version_pins_nothing()
    {
        var r = Report("Needs The Dragonborn's Bestiary 1.5.2 or newer");
        NexusFacts.ApplyPins(r, new Dictionary<string, string>());
        Assert.Equal("outdated", r.Mods[0].Verdict, "1.5.2 is not the installed 1.4.0");
    }

    [Test]
    public static void Plugin_needing_a_newer_SkyrimNet_warns()
    {
        Assert.True(SnContent.OlderThan("0.25.3", "0.28.0"), "0.25.3 < 0.28.0");
        Assert.False(SnContent.OlderThan("0.28.0.0", "0.28.0"), "a DLL's four parts equal the manifest's three");
        Assert.False(SnContent.OlderThan("0.28.1", "0.28.0-rc3"), "a suffix reads as its numbers");
        SnLayer L(string id, string min, bool on = true) => new(id, "external", on, 0, null, "1.0.0", min, ["Mod " + id], 1, null);
        var layers = new[] { L("min.skyrimnet-prompts-cache-enabled", "0.28.0"), L("old.plugin", "0.24.0"), L("off.plugin", "0.29.0", false) };
        var w = SnContent.MinVersionWarnings(layers, "0.25.3").ToList();
        Assert.Equal(1, w.Count, "only the enabled plugin above the installed version");
        Assert.Contains("needs SkyrimNet 0.28.0 or newer, installed is 0.25.3", w[0], "names both versions");
        Assert.Equal(0, SnContent.MinVersionWarnings(layers, "0.28.0.0").Count(), "the 0.28 DLL satisfies it");
        Assert.Equal(0, SnContent.MinVersionWarnings(layers, null).Count(), "unknown installed version: no guess");
    }

    // findings 7 and 9 (the SkyrimNet pass)
    private static readonly List<SnStaticDecorator> Regs =
        [new("ag_join_status", "Mod A", "A_Init"), new("b_mood", "Mod B", "B_Init"), new("c_rank", "Mod C", "C_Init"), new("d_debt", "Mod D", "D_Init")];

    private static SnLog LogWith(params SnDecorator[] decorators)
    {
        var log = new SnLog();
        foreach (var d in decorators) log.Decorators[d.Name] = d;
        return log;
    }

    [Test]
    public static void Session_cause_when_every_script_decorator_is_missing()
    {
        var cause = SnPromptAudit.SessionCause(LogWith(new SnDecorator("render_template", "core", false, null, null)), Regs, null);
        Assert.NotNull(cause, "4 of 4 missing, none from Papyrus");
        Assert.Contains("4 of the 4", cause!, "the count");
        Assert.Contains("none was registered from Papyrus", cause!, "the reason");
    }

    [Test]
    public static void Session_cause_from_a_short_papyrus_log()
    {
        var log = LogWith(new SnDecorator("other_mod", "papyrus", false, "X", "F"));
        var t = new DateTime(2026, 10, 21, 20, 0, 0);
        Assert.NotNull(SnPromptAudit.SessionCause(log, Regs, (t, t.AddSeconds(40))), "Papyrus.0.log of 40 s");
        Assert.Null(SnPromptAudit.SessionCause(log, Regs, (t, t.AddMinutes(30))), "a full session with Papyrus decorators: each mod's own fault");
    }

    [Test]
    public static void No_session_cause_when_most_decorators_are_there()
    {
        var log = LogWith(new SnDecorator("ag_join_status", "papyrus", false, "A_Init", "F"), new SnDecorator("b_mood", "papyrus", false, "B_Init", "F"),
            new SnDecorator("c_rank", "papyrus", false, "C_Init", "F"));
        Assert.Null(SnPromptAudit.SessionCause(log, Regs, null), "1 of 4 missing");
        Assert.Null(SnPromptAudit.SessionCause(new SnLog(), Regs.Take(2).ToList(), null), "under 3 expected");
    }

    private static SnActionInfo Runtime(string name, string category) =>
        new(name, "runtime", "action", null, null, category, true, null, null, null, null, null, 0, [], [], []);

    [Test]
    public static void Action_report_names_the_runtime_actions_and_explains_the_question_mark()
    {
        var r = new SnActionReport { Source = "test" };
        r.Actions.AddRange([Runtime("PayDebt", "?"), Runtime("Kneel", "PAPYRUS"), Runtime("Beg", "?")]);
        r.RuntimeByCategory["?"] = 2;
        r.RuntimeByCategory["PAPYRUS"] = 1;
        r.ScriptActions.AddRange([new SnScriptAction("Kneel", "Mod A", "A_Init", true), new SnScriptAction("Flee", "Mod B", "B_Init", false)]);
        r.SessionCause = "4 of the 4 decorators scripts register are missing at once";
        var md = SnActionAudit.Render(r);
        Assert.Contains("Beg (?), Kneel, PayDebt (?)", md, "the names, ? marked");
        Assert.Contains("logged no \"Parsed category\" line", md, "what ? means");
        Assert.Contains("SkyrimNetApi.RegisterAction): 2, 1 in last session's log", md, "script registrations counted");
        Assert.Contains("not in the log: Mod B (B_Init): Flee - the session ended early", md, "the unseen one, with the session cause");
    }
}
