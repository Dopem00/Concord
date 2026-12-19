using Concord.Core.Bridges;
using Concord.Core.Chronicle;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>World rules against bridge texts and Chronicle meanings (SnWorldCheck): rule sentences with stable ids, the
/// checks code decides (banned terms, the year, modern and meta words), the pairs left for Claude and their verdicts.</summary>
public static class WorldCheckTests
{
    private const string Pack = """
        {# a comment: never "skipped" #}
        {{ "# Setting" }}
        ## The world
        Skyrim, 4E 201: a grounded roleplay. No modern language or meta-commentary, and never say "milk-drinker" to a guest.
        - Helgen burned, and no one has seen a dragon since that day.
        {% if exists("npc") %}{{ npc.name }} is here.{% endif %}
        ### Law and prison
        Prison is rarely chains: it is endless work, a fine that grows, papers in the jarl's strongbox.
        A jailed thief is the guard's business, and a runaway is a criminal in Whiterun.
        """;

    private static SnSpecText T(string field, string text, bool inWorld = true, string spec = "acme.take") =>
        new("bridge", spec, "workspace", field, text, inWorld, true);

    [Test]
    public static void The_pack_splits_into_rule_sentences_with_stable_ids()
    {
        var rules = SnWorldCheck.Rules("submodules/system_head/0010_setting.prompt", Pack);
        Assert.False(rules.Any(r => r.Text.Contains("skipped") || r.Text.Contains("npc")), "comments and template code are not rules");
        Assert.True(rules.All(r => r.Id.StartsWith("system_head/0010_setting#")), "ids name the folder and the prompt");
        var dragon = Assert.NotNull(rules.FirstOrDefault(r => r.Text.Contains("dragon")), "a bullet is a rule");
        Assert.Equal("the-world", dragon.Section, "the heading names the section");
        Assert.True(dragon.Hard, "'no one' binds");
        Assert.Equal("law-and-prison", rules.First(r => r.Text.StartsWith("Prison")).Section, "sections follow the headings");
        Assert.Equal(2, rules.Count(r => r.Section == "the-world" && !r.Text.Contains("dragon")), "one line, two sentences");
        // moving a sentence keeps its id
        var moved = SnWorldCheck.Rules("submodules/system_head/0010_setting.prompt", "## The world\n\nfiller line that is long enough here.\n- Helgen burned, and no one has seen a dragon since that day.");
        Assert.Equal(dragon.Id, moved.First(r => r.Text.Contains("dragon")).Id, "the id follows the sentence, not its line");
    }

    [Test]
    public static void Code_decides_banned_terms_the_year_and_modern_or_meta_words()
    {
        var rules = SnWorldCheck.Rules("submodules/system_head/0010_setting.prompt", Pack);
        var texts = new List<SnSpecText>
        {
            T("A.event_string", "{{ actor.name }} called {{ player.name }} a milk-drinker"),
            T("A.do[0].tell", "It happened in 4E 205, okay, after the NPC reloaded"),
            T("A.description", "Use when the player says ok in 4E 180; the mod tracks it", inWorld: false),
            T("A.do[1].chronicle", "{speaker} remembers a sweetroll thief"),
        };
        var r = SnWorldCheck.Check(rules, ["sweetroll"], texts, new());
        string Of(string field) => string.Join("; ", r.Findings.Where(f => f.Field == field && f.Level is "error" or "warning").Select(f => $"{f.Level}: {f.Why}"));
        Assert.Contains("error: banned term 'milk-drinker'", Of("A.event_string"), "the pack's own never-say term");
        Assert.Contains("'4E 205' is after the world's year 4E 201", Of("A.do[0].tell"), "a later year contradicts");
        Assert.Contains("'okay'", Of("A.do[0].tell"), "a modern word in an in-world text");
        Assert.Contains("'NPC'", Of("A.do[0].tell"), "a game word in an in-world text");
        Assert.Equal("", Of("A.description"), "an instruction may say ok and mod; 4E 180 is history");
        Assert.Contains("your list", Of("A.do[1].chronicle"), "the user's banned terms");
        // a pack that does not forbid them: no modern / meta warnings
        var plain = SnWorldCheck.Rules("submodules/x/y.prompt", "## World\nThe roads are dangerous at night for everyone.");
        Assert.Equal(0, SnWorldCheck.Check(plain, [], texts, new()).Findings.Count(f => f.Level == "warning"), "no rule, no warning");
    }

    [Test]
    public static void The_world_year_is_the_latest_the_pack_mentions_not_the_most_mentioned()
    {
        // a pack that tells history names older years more often than its own
        var rules = SnWorldCheck.Rules("submodules/x/0010_setting.prompt", """
            ## History
            The Thalmor took the Imperial City in 4E 171, and the Concordat was signed in 4E 175.
            After 4E 175 the worship of Talos was outlawed across the Empire, as the Concordat demanded.
            ## Now
            It is 4E 201, and the civil war divides Skyrim.
            """);
        var texts = new List<SnSpecText> { T("A.do[0].tell", "In 4E 201 the courier came"), T("A.do[1].tell", "Years later, in 4E 203, it was told") };
        var r = SnWorldCheck.Check(rules, [], texts, new());
        Assert.Contains("the year: 4E 201", string.Join("; ", r.Checks), "the latest year the pack names");
        Assert.False(r.Findings.Any(f => f.Field == "A.do[0].tell" && f.Level == "error"), "the pack's own year is no error");
        Assert.True(r.Findings.Any(f => f.Field == "A.do[1].tell" && f.Why.Contains("'4E 203' is after the world's year 4E 201")), "a later year still is");
    }

    [Test]
    public static void Claude_gets_only_pairs_on_the_same_topic_and_verdicts_stick()
    {
        var rules = SnWorldCheck.Rules("submodules/system_head/0010_setting.prompt", Pack);
        var texts = new List<SnSpecText>
        {
            T("A.description", "Use when the guards have {{ player.name }} under arrest, jailed, and take them away to prison", inWorld: false),
            T("A.event_string", "{{ actor.name }} saw a dragon over the hills"),
            T("A.do[0].tell", "{speaker} sang a cheerful song about turnips"),
        };
        var r = SnWorldCheck.Check(rules, [], texts, new());
        var open = r.Findings.Where(f => f.Level == "candidate").ToList();
        Assert.Equal(0, open.Count(f => f.Field == "A.do[0].tell"), "nothing in common: no pair");
        Assert.Contains("there is no dragon", open.First(f => f.Field == "A.event_string").Why, "a rule that denies something comes first");
        var chains = open.Where(f => f.Field == "A.description").ToList();
        Assert.True(chains.Count is > 0 and <= SnWorldCheck.MaxPerText, $"a few pairs per text (got {chains.Count}; all: " +
            string.Join("; ", open.Select(f => $"{f.Field} ~ {f.RuleId}: {f.Why}")) + "; rules: " + string.Join(" | ", rules.Select(x => x.Text)) + ")");
        Assert.True(chains.Any(f => f.Rule!.StartsWith("Prison") || f.Rule!.StartsWith("A jailed")), "the prison rules, by shared words and topic");
        Assert.Contains("{player.name}", chains[0].Text, "Claude reads the variables short");

        var dragon = open.First(f => f.Field == "A.event_string");
        var bends = chains[0];
        var verdicts = new Dictionary<string, SnWorldVerdict>
        {
            [dragon.Key!] = new() { Verdict = "contradicts", Note = "a dragon seen now" },
            [bends.Key!] = new() { Verdict = "bends", Note = "chains are rare" },
            ["0000000000"] = new() { Verdict = "fits" },
        };
        var again = SnWorldCheck.Check(rules, [], texts, verdicts);
        Assert.Equal("error", again.Findings.First(f => f.Key == dragon.Key).Level, "contradicts -> an error");
        Assert.Equal("warning", again.Findings.First(f => f.Key == bends.Key).Level, "bends -> a warning");
        Assert.Equal(1, again.StaleVerdicts, "a verdict no pair uses is counted, not applied");
        // a changed text asks again
        texts[1] = T("A.event_string", "{{ actor.name }} heard a rumour of a dragon over the hills");
        Assert.Equal("candidate", SnWorldCheck.Check(rules, [], texts, verdicts).Findings.First(f => f.Field == "A.event_string").Level, "new text, new key");
    }

    [Test]
    public static void The_workspace_check_reads_specs_drafts_and_stores_verdicts()
    {
        using var s = new Sandbox();
        var ws = Workspace.Open(s.Ws);
        var bridge = new BridgeSpec
        {
            Id = "acme.take", Title = "t", Plugin = "Acme.esp", Why = "never rendered: a dragon",
            Actions = [new BridgeAction { Name = "AC_Take", Description = "Take {{ player.name }} to prison, jailed by the guards", EventString = "{{ actor.name }} saw a dragon" }],
        };
        Directory.CreateDirectory(Path.Combine(ws.DecisionsDir, "bridges"));
        File.WriteAllText(Path.Combine(ws.DecisionsDir, "bridges", "acme.take.yaml"), BridgeSpecs.Write(bridge));
        var drafts = Path.Combine(ws.StateDir, "chronicle", "drafts");
        Directory.CreateDirectory(drafts);
        File.WriteAllText(Path.Combine(drafts, "Acme.yaml"), "# header\n\n---\ntype: acme.one\ntitle: \"TODO (One)\"\nabout: a dragon nests in Helgen\n\n---\ntype: acme.two\nabout: >-\n  TODO: what it is\n");
        var (texts, specs) = SnWorldCheck.SpecTexts(ws);
        var mine = texts.Where(t => t.Spec.StartsWith("acme.")).ToList();
        Assert.Equal("bridge acme.take AC_Take.description workspace True|bridge acme.take AC_Take.event_string workspace True|chronicle acme.one about draft False",
            string.Join("|", mine.Select(t => $"{t.Kind} {t.Spec} {t.Field} {t.Source} {t.Used}")), "rendered texts only, TODOs skipped, drafts unused");
        Assert.True(specs >= 3, "both drafts and the workspace spec are counted");

        var rules = SnWorldCheck.Rules("submodules/system_head/0010_setting.prompt", Pack);
        var r = SnWorldCheck.Check(rules, [], texts, SnWorldCheck.Verdicts(ws));
        Json.Write(Path.Combine(ws.StateDir, "skyrimnet", "world-check.json"), r);
        var dragon = r.Findings.First(f => f.Spec == "acme.take" && f.Field == "AC_Take.event_string" && f.Level == "candidate");
        Assert.Contains("needs a note", SnWorldCheck.Judge(ws, dragon.Key!, "contradicts", "") ?? "", "a contradiction says why");
        Assert.Contains("fits | bends", SnWorldCheck.Judge(ws, dragon.Key!, "maybe", "x") ?? "", "three verdicts");
        Assert.Null(SnWorldCheck.Judge(ws, dragon.Key!, "contradicts", "a dragon is seen now; the world says none since Helgen"), "stored");
        var judged = SnWorldCheck.Check(rules, [], texts, SnWorldCheck.Verdicts(ws));
        var errors = new List<string>(); var warnings = new List<string>(); var notes = new List<string>();
        Assert.True(SnWorldCheck.Apply(judged, "bridge", "acme.take", "workspace", errors, warnings, notes), "the bridge check gets an error");
        Assert.Contains("AC_Take.event_string: Claude: contradicts", errors[0], "the field and the verdict");
        Assert.Contains("for Claude to judge", string.Join(" ", notes), "the open pairs are a note");

        // G5: many verdicts from one file - the good lines stored in one write, each bad line named
        var open = r.Findings.Where(f => f.Level == "candidate" && f.Key != dragon.Key).Select(f => f.Key!).Distinct().ToList();
        Assert.True(open.Count >= 1, "another open pair to judge");
        var (items, bad) = SnWorldCheck.VerdictLines($"# verdicts\n\n{open[0]} fits\n{dragon.Key} bends \"a dragon, but only in a tale\"\nnokey.x fits\n{open[0]} maybe x\n{dragon.Key} contradicts\nlonely\n");
        Assert.Equal(1, bad.Count, "a line with one word");
        Assert.Equal("a dragon, but only in a tale", items[1].Note, "a quoted note loses its quotes");
        var (stored, errs) = SnWorldCheck.JudgeMany(ws, items);
        Assert.Equal(2, stored, "two good lines");
        Assert.Equal(3, errs.Count, "unknown key, unknown verdict, a contradiction without a note");
        Assert.True(errs.All(e => e.Contains(": ")), "each error names its key");
        var stored2 = SnWorldCheck.Verdicts(ws);
        Assert.Equal("fits", stored2[open[0]].Verdict, "the fits line");
        Assert.Equal("bends", stored2[dragon.Key!].Verdict, "the later line replaces the earlier verdict");

        // banned terms live beside the pin and survive it
        SnWorldRules.SaveBanned(ws, ["sweetroll", " ", "Sweetroll", "okay"]);
        SnWorldRules.SavePin(ws, "acme.world");
        Assert.Equal("okay, sweetroll", string.Join(", ", SnWorldRules.Banned(ws)), "trimmed, one per word, kept by the pin");
    }
}
