using Concord.Core.Bridges;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>The hotspot review (19 Oct): a slider helper that calls itself, a bridge spec whose draft notes stay, a stored
/// decision naming a mod the profile no longer has, and delivery paths that would leave the delivery folder.</summary>
public static class ReviewTests
{
    [Test]
    public static void A_slider_helper_that_calls_itself_is_read_once()
    {
        // before: SliderLine followed ChanceSlider into itself until the stack overflowed (no catch stops that)
        const string source = """
            Scriptname TestMcm extends SKI_ConfigBase

            int oidChance

            Event OnPageReset(string page)
                oidChance = AddSliderOption("Chance", 25.0)
            EndEvent

            Event OnOptionSliderOpen(int option)
                if option == oidChance
                    ChanceSlider(25.0)
                endif
            EndEvent

            Function ChanceSlider(float start)
                SetSliderDialogRange(0.0, 100.0)
                if start > 100.0
                    ChanceSlider(100.0)
                endif
            EndFunction
            """;
        var menu = Assert.NotNull(PscMenuParser.Parse(source, "TestMcm", s => s), "the menu");
        var o = menu.Options.Single(x => x.Kind == "slider");
        Assert.Equal(0.0, o.Min, "the range the helper sets: min");
        Assert.Equal(100.0, o.Max, "the range the helper sets: max");
    }

    [Test]
    public static void A_menu_option_that_stores_through_StorageUtil_names_its_key()
    {
        // before: two regexes held a backspace byte where \b was meant, so a StorageUtil / JsonUtil write was never seen
        // (the option looked like a button or an untraced text option) and UI-only lines were not skipped
        const string source = """
            Scriptname TestMcm extends SKI_ConfigBase

            int oidMode
            int oidReset

            Event OnPageReset(string page)
                oidMode = AddTextOption("Mode", "Easy")
                oidReset = AddTextOption("Reset", "")
            EndEvent

            Event OnOptionSelect(int option)
                if option == oidMode
                    StorageUtil.SetIntValue(None, "test.mode", 1)
                    SetTextOptionValue(oidMode, "Hard")
                elseif option == oidReset
                    ResetAll()
                endif
            EndEvent

            Function ResetAll()
            EndFunction
            """;
        var menu = Assert.NotNull(PscMenuParser.Parse(source, "TestMcm", s => s), "the menu");
        var mode = menu.Options.Single(x => x.Text == "Mode");
        Assert.True(mode.Writes?.Contains("StorageUtil.SetIntValue \"test.mode\"") == true, $"the stored key ({string.Join("; ", mode.Writes ?? [])})");
        Assert.Equal(1, mode.Writes!.Count, "nothing else: the label update is not a write");
        var reset = menu.Options.Single(x => x.Text == "Reset");
        Assert.Equal("ResetAll()", reset.Writes?.SingleOrDefault(), "a button only calls a function");
    }

    [Test]
    public static void A_bridge_spec_keeps_its_draft_notes_but_no_TODO_value()
    {
        // the draft's own comments say TODO; a written spec may keep them
        Assert.False(BridgeDrafts.HasTodo("""
            # DRAFT by 'concord bridge draft' - Write every TODO, then check. A spec with TODO left is refused.
            id: mod.feature
            title: Start the feature
            guards: [alive]  # TODO: choose from the presets above
            description: "the speaker's #1 choice"
            why: it's the feature's own roll # TODO
            """), "TODO only in comments");
        Assert.True(BridgeDrafts.HasTodo("title: TODO\n"), "a TODO value");
        Assert.True(BridgeDrafts.HasTodo("      - call: { script: S, function: F, on: \"alias:Q/TODO\" }\n"), "a TODO inside a quoted value");
        Assert.True(BridgeDrafts.HasTodo("description: \"TODO (the function takes a Form)\"  # note\n"), "a quoted TODO before a comment");
        Assert.False(BridgeDrafts.HasTodo("title: TODOS and todo lists\n"), "TODO as part of a word");
    }

    [Test]
    public static void An_owner_Claude_chose_gets_the_others_filled_in_by_code()
    {
        // no clear leader: Claude names the owner; copying the others' controls from the maps is code's work, as it is
        // for a leader code names
        var job = new JobRule { Id = "defeat", Exclusive = true };
        var draft = new JobDecision
        {
            Job = "defeat", Owners = [new Owner { Mod = "B", Context = "all", Why = "the better defeat scenes" }],
            Candidates = [new RankedCandidate { Mod = "A", Scores = new() { ["coverage"] = 4 } }, new RankedCandidate { Mod = "B", Scores = new() { ["coverage"] = 4 } }],
        };
        var real = new List<RankCandidate> { new("A", [new Feature { Id = "robbery" }], false), new("B", [new Feature { Id = "scenes" }], false) };
        var criteria = new List<Criterion> { new() { Id = "coverage", Weight = 3 } };
        var (notes, errors) = RankCode.Propose(null!, job, draft, criteria, real);
        Assert.Equal(0, errors.Count, "coverage scored");
        Assert.Equal("B", draft.Owners.Single().Mod, "Claude's owner stays");
        var o = draft.Others.Single();
        Assert.Equal("A|robbery|patch", $"{o.Mod}|{o.Feature}|{o.Action}", "the non-owner's job feature, patch where no setting switches it");
        Assert.True(notes.Any(n => n.Contains("owner you chose")), "the note says so");
        // others already written are never replaced
        draft.Others[0].Action = "handoff";
        RankCode.Propose(null!, job, draft, criteria, real);
        Assert.Equal("handoff", draft.Others.Single().Action, "Claude's others stay");
    }

    [Test]
    public static void Delivery_paths_stay_in_the_delivery_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "concord-under");
        Assert.Equal(Path.Combine(root, "MCM", "Settings", "x.ini"), Paths.Under(root, "MCM/Settings/x.ini"), "a relative path");
        Assert.Equal(Path.Combine(root, "a b", "c.json"), Paths.Under(root + "\\", "a b/./c.json"), "spaces, a trailing separator, '.'");
        Assert.Null(Paths.Under(root, "../x.ini"), "'..' out of the folder");
        Assert.Null(Paths.Under(root, "skse/../../x.ini"), "'..' deeper in");
        Assert.Null(Paths.Under(root, "C:\\Windows\\x.ini"), "a rooted path");
        Assert.Null(Paths.Under(root, "\\x.ini"), "a path from the drive's root");
        Assert.Null(Paths.Under(root, "C:x.ini"), "a drive-relative path");
        Assert.Null(Paths.Under(root, ""), "the folder itself");
    }

    [Test]
    public static void A_decision_naming_a_gone_mod_drafts_no_bridge_and_does_not_crash()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        var ctx = s.Load(needsRecords: true);
        var (map, stale) = FeatureMaps.Load(ctx, "Gone Mod");
        Assert.Null(map, "no map for a mod the profile does not have");
        Assert.False(stale, "nor a stale one");
        // a stored job decision that switches off a feature of a mod removed since
        Json.Write(Path.Combine(s.Ws, "decisions", "jobs", "hud.json"), new JobDecision
        {
            Job = "hud", Status = "decided",
            Others = [new OtherFeature { Mod = "Gone Mod", Feature = "f1", Action = "off" }],
        });
        var (code, text) = s.Run("bridge", "draft");
        Assert.Equal(0, code, $"bridge draft ({text.Trim()})");
        Assert.Contains("no feature left behind", text, "nothing to draft");
    }
}
