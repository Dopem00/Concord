using Concord.Core.Decide;
using Concord.Core.Formats;

namespace Concord.Tests;

/// <summary>G3: hotkey contexts from the compiled OnKeyDown handlers (Pex.KeySteps + KeyHandlers), on the fixtures
/// ConcordTestKeys / ConcordTestKeysState / ConcordTestKeysScene. A wrong context here settles a clash wrongly.</summary>
public static class KeyContextTests
{
    private static readonly Lazy<Dictionary<string, KeyContext>> Keys = new(() => KeyHandlers.Read(Fixtures.Pex("ConcordTestKeys")));

    private static string? Ctx(string key) => Assert.NotNull(Keys.Value.GetValueOrDefault(key), $"the handler names key {key}").Context;

    [Test]
    public static void Menu_check_around_the_action()
    {
        Assert.Equal("menu", Ctx("menukeyglobal"), "a global's key, action inside 'If Utility.IsInMenuMode()'");
    }

    [Test]
    public static void Early_return_proves_dialogue()
    {
        Assert.Equal("dialogue", Ctx("talkkey"), "'If !IsInDialogueWithPlayer() / Return' before the action");
    }

    [Test]
    public static void Scene_check_in_an_and()
    {
        Assert.Equal("scene", Ctx("strugglekey"), "'keyCode == StruggleKey && SexLab.IsActorActive(...)', action in a function of the script");
    }

    [Test]
    public static void Plain_key_is_always_out_of_menus()
    {
        var k = Keys.Value["plainkey"];
        Assert.Equal("always", k.Context, "no scene / menu / dialogue check");
        Assert.True(k.Why.Contains("out of menus"), $"the menu early return is named: {k.Why}");
    }

    [Test]
    public static void Or_of_checks_proves_nothing()
    {
        Assert.Equal(null, Ctx("mixedkey"), "'scene || dialogue' is no single context");
    }

    [Test]
    public static void Helper_function_guards_count()
    {
        Assert.Equal("scene", Ctx("helperkey"), "Helper() returns early when no scene runs");
    }

    [Test]
    public static void Return_inside_an_inner_if_proves_nothing()
    {
        Assert.Equal("always", Ctx("nestedkey"), "'If !scene / If count > 5 / Return' may fall through without a scene");
    }

    [Test]
    public static void Literal_key_code()
    {
        Assert.Equal("always", Ctx("code:35"), "'keyCode == 35'");
    }

    [Test]
    public static void Handler_only_in_a_scene_state()
    {
        var k = KeyHandlers.Read(Fixtures.Pex("ConcordTestKeysState"));
        Assert.Equal("scene", Assert.NotNull(k.GetValueOrDefault("*"), "a handler without a key test").Context, "OnKeyDown only in state Struggling");
    }

    [Test]
    public static void Registered_only_when_a_scene_starts()
    {
        var k = KeyHandlers.Read(Fixtures.Pex("ConcordTestKeysScene"));
        var r = Assert.NotNull(k.GetValueOrDefault("resistkey"), "ResistKey");
        Assert.Equal("scene", r.Context, "RegisterForKey only in the HookAnimationStart callback");
        Assert.True(r.Why.Contains("OnBegin"), $"names the callback: {r.Why}");
    }

    [Test]
    public static void Scripts_without_a_key_handler_are_skipped()
    {
        Assert.True(Fixtures.Pex("ConcordTestGates").KeyFunctions.Count == 0, "no OnKeyDown: no key steps kept");
        Assert.True(KeyHandlers.NamesKeyHandler(File.ReadAllBytes(Path.Combine(Fixtures.Dir, "ConcordTestKeys.pex"))), "the cheap test finds OnKeyDown");
        Assert.False(KeyHandlers.NamesKeyHandler(File.ReadAllBytes(Path.Combine(Fixtures.Dir, "ConcordTestGates.pex"))), "and skips a script without one");
    }

    [Test]
    public static void Names_meet_across_menu_config_and_script()
    {
        Assert.Equal("strugglekey", KeyHandlers.Norm("Config.StruggleKey"), "an MCM write");
        Assert.Equal("strugglekey", KeyHandlers.Norm("iStruggleKey:General"), "an MCM Helper key");
        Assert.Equal("strugglekey", KeyHandlers.Norm("General.iStruggleKey"), "a config key");
        Assert.Equal("menukeyglobal", KeyHandlers.Norm("MenuKeyGlobal.SetValue()"), "a global set by the menu");
        Assert.Equal(null, KeyHandlers.Norm("RegisterKeys()"), "a function call is no key source");
    }

    private static Binding B(string mod, int code, string? link, string label = "key") =>
        new(code, Hotkeys.Name(code), mod, $"{mod}#{label}", label, "MCM", "SKSE", null, false, null, mod, link == null ? null : [link]);

    [Test]
    public static void Clash_settled_by_code()
    {
        var scripts = new Dictionary<string, IReadOnlyList<(string, Dictionary<string, KeyContext>)>>
        {
            ["A"] = [("ConcordTestKeys", Keys.Value)],
            ["B"] = [("ConcordTestKeysState", KeyHandlers.Read(Fixtures.Pex("ConcordTestKeysState")))],
            ["C"] = [],
        };
        IReadOnlyList<(string, Dictionary<string, KeyContext>)> Of(string m) => scripts[m];
        // menu (A, via the global its MCM sets) vs scene (B, its only handler): settled, no clash
        var apart = Hotkeys.WithCode([B("A", 30, "MenuKeyGlobal.SetValue()"), B("B", 30, null)], Of);
        Assert.True(Hotkeys.Settled(apart), "both contexts proven");
        Assert.True(Hotkeys.Render(apart).Contains("SETTLED, contexts differ"), "rendered as settled, no clash");
        // always (A's plain key) vs scene: settled, a clash
        var clash = Hotkeys.WithCode([B("A", 31, "Config.PlainKey"), B("B", 31, null)], Of);
        Assert.True(Hotkeys.Render(clash).Contains("SETTLED: a clash"), "always + scene is a clash");
        // a mod with no key handler: Claude judges
        var open = Hotkeys.WithCode([B("A", 32, "Config.StruggleKey"), B("C", 32, null)], Of);
        Assert.False(Hotkeys.Settled(open), "C's context is not proven");
        Assert.True(Hotkeys.Render(open).Contains("[scene, code]"), "A's proven context is shown");
    }
}
