using Concord.Core.Bridges;
using Concord.Core.Extract;
using Concord.Core.SkyrimNet;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>SkyrimNet 0.28's turn-taking (checked against beta28-rc2): overrides that drop the speech_turn block, the
/// removed post-player cooldown setting, the reserved "_skyrimnet" event-data key, one reaction per bridge action.</summary>
public static class TurnTakingTests
{
    private const string Merged = "submodules/user_final_instructions/0805_merged_events.prompt";
    private const string BaseMerged = "{% if render_mode == \"full\" and exists(\"speech_turn\") %}{{ speech_turn.merged_count }}{% endif %}";

    private static SnCopy Copy(string dir, string layer, string name, string text)
    {
        var path = Path.Combine(dir, layer + "_" + name.Replace('/', '_'));
        File.WriteAllText(path, text);
        return new SnCopy(layer, layer, path, null, text.GetHashCode().ToString("x"));
    }

    private static SnEntry Entry(string path, params SnCopy[] copies) => new("prompts", path, path, copies.ToList(), true, false, null);

    [Test]
    public static void An_override_without_speech_turn_or_its_render_is_a_problem()
    {
        var dir = Directory.CreateTempSubdirectory("concord-turns").FullName;
        try
        {
            var st = new SnState();
            st.Entries.Add(Entry(Merged, Copy(dir, "acme.prompts", Merged, "Answer everything in turn."), Copy(dir, "skyrimnet.base", Merged, BaseMerged)));
            st.Entries.Add(Entry("dialogue_response.prompt",
                Copy(dir, "acme.prompts", "dialogue_response.prompt", "[ user ]\n{{ render_subcomponent(\"system_head\", \"full\") }}\n[ end user ]"),
                Copy(dir, "skyrimnet.base", "dialogue_response.prompt",
                    "[ user ]\n{{ render_subcomponent(\"system_head\", \"full\") }}\n{{ render_subcomponent(\"user_final_instructions\", \"full\") }}\n[ end user ]")));
            // an override that keeps the block and the render is fine
            st.Entries.Add(Entry("player_thoughts.prompt",
                Copy(dir, "good.prompts", "player_thoughts.prompt", "{# mine #}{{ render_subcomponent(\"user_final_instructions\", \"thoughts\") }} speech_turn kept"),
                Copy(dir, "skyrimnet.base", "player_thoughts.prompt", "{{ render_subcomponent(\"user_final_instructions\", \"thoughts\") }} speech_turn")));
            var r = SnPromptAudit.Run(st, null);
            var kinds = r.Problems.Where(p => SnTurnTaking.PromptKinds.Contains(p.Kind)).Select(p => $"{p.Path}:{p.Kind}").Order().ToList();
            Assert.Equal("dialogue_response.prompt:drops-render|" + Merged + ":drops-speech-turn", string.Join("|", kinds), "only the two overrides that lose turn-taking");
            Assert.Contains("speech_turn", r.Problems.First(p => p.Kind == "drops-render").Detail, "the user_final_instructions render names what it carries");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_removed_cooldown_counts_only_on_a_turn_taking_build()
    {
        var dir = Directory.CreateTempSubdirectory("concord-turns").FullName;
        try
        {
            var cfg = Path.Combine(dir, "SkyrimNet.yaml");
            File.WriteAllText(cfg, "speech:\n  postPlayerInteractionCooldownSeconds: 4\n  other: 1\n");
            var v = new VirtualData();
            v.Files[SnContent.Root + "config/skyrimnet.yaml"] = [new Provider("<overwrite>", true, cfg, null)];
            var old = new SnState();
            Assert.False(SnSettings.HasTurnTaking(old), "no 0805 base prompt: before 0.28");
            Assert.Equal(0, SnSettings.Stale(v, old).Count, "before 0.28 the key is still read");

            var now = new SnState();
            now.Entries.Add(Entry(Merged, Copy(dir, "skyrimnet.base", Merged, BaseMerged)));
            Assert.True(SnSettings.HasTurnTaking(now), "SkyrimNet's own 0805 prompt: turn-taking build");
            var stale = SnSettings.Stale(v, now);
            Assert.Equal("speech.postPlayerInteractionCooldownSeconds=4", string.Join("|", stale.Select(s => $"{s.Key}={s.Value}")), "the removed key and its value");
            Assert.Contains("Conversation.yaml", stale[0].Instead, "names what replaced it");

            // G6: the delivery takes the dead key out, also when nothing else in the file was decided
            var outRoot = Path.Combine(dir, "out");
            var opt = new Concord.Core.Deliver.DeliveryOptions { ConfigModName = "Concord - Test", ProfileName = "Concord Test", RecordingName = "Concord Test" };
            Assert.Equal(0, Concord.Core.Deliver.Builders.Configs(v, [], outRoot, opt, SnSettings.DeadKeys(v, old)).Files.Count, "before 0.28 nothing is removed");
            var res = Concord.Core.Deliver.Builders.Configs(v, [], outRoot, opt, SnSettings.DeadKeys(v, now));
            Assert.Equal(1, res.Files.Count, "one patched copy");
            Assert.Equal("speech:\n  other: 1\n", File.ReadAllText(Path.Combine(outRoot, res.Files[0])), "the dead line gone, the rest as it was");
            Assert.Contains("removed speech.postPlayerInteractionCooldownSeconds - SkyrimNet 0.28+", string.Join(" ", res.Notes), "the delivery says what it removed and why");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Key_removal_is_yaml_scalars_only_and_a_decision_wins()
    {
        var removed = Concord.Core.Deliver.ConfigPatcher.Patch(".yaml", "# top\na:\n  b: 1 # note\n  c: 2\nd: 3\n", new Dictionary<string, string> { ["d"] = "4" }, ["a.b"]);
        Assert.Equal(0, removed.Problems.Count, "proven: " + string.Join("; ", removed.Problems));
        Assert.Equal("# top\na:\n  c: 2\nd: 4\n", removed.Text, "removal and change together, comments kept");
        Assert.Contains("holds a block", string.Join(" ", Concord.Core.Deliver.ConfigPatcher.Patch(".yaml", "a:\n  b: 1\n", new Dictionary<string, string>(), ["a"]).Problems), "a mapping is not removed");
        Assert.Contains("YAML files only", string.Join(" ", Concord.Core.Deliver.ConfigPatcher.Patch(".ini", "[A]\nk=1\n", new Dictionary<string, string>(), ["A.k"]).Problems), "INI refuses");
        var both = Concord.Core.Deliver.ConfigPatcher.Patch(".yaml", "k: 1\n", new Dictionary<string, string> { ["k"] = "2" }, ["k"]);
        Assert.Equal("k: 2\n", both.Text, "a decided value wins over a removal");
        Assert.Equal("x: 1\n", Concord.Core.Deliver.ConfigPatcher.Patch(".yaml", "x: 1\n", new Dictionary<string, string>(), ["gone"]).Text, "a key the file lacks is no problem");
    }

    [Test]
    public static void The_reserved_key_is_matched_only_as_a_whole_name()
    {
        foreach (var s in new[] { "_skyrimnet", "{\"_skyrimnet\":{\"source\":\"x\"}}", "data._skyrimnet.source" })
            Assert.True(SkyrimNetExtractor.ReservedKey.IsMatch(s), $"'{s}' names the reserved key");
        foreach (var s in new[] { "mymod_skyrimnet", "_skyrimnet_action", "skyrimnet" })
            Assert.False(SkyrimNetExtractor.ReservedKey.IsMatch(s), $"'{s}' is another name");
    }

    [Test]
    public static void A_bridge_action_gets_one_reaction()
    {
        BridgeStep Tell(bool react) => new() { Tell = new TellStep { Text = "{speaker} did it", React = react } };
        var one = new BridgeAction { Name = "DoIt", Do = [Tell(true), Tell(false)] };
        var two = new BridgeAction { Name = "DoIt", Do = [Tell(true), Tell(true)] };
        Assert.Null(BridgeCheck.TurnWarning(one), "one react tell is fine");
        Assert.Contains("react: false", BridgeCheck.TurnWarning(two) ?? "", "two react tells: keep one");
    }
}
