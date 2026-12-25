using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane wontstart: the look and the preview of "plugins off" are checks and need no token; the change needs one, word
/// for word; the look does not wait for a running plugin check; only these options pass.</summary>
public static class WontStartHostTests
{
    private const string Sha = "3f9a1c5e7b2d4860";

    private static RunContext Ctx() => new() { Workspace = WorkspaceChoice.For(@"C:\MO2 Inst", "Main"), Online = false, Capabilities = new HashSet<string>(), InheritedEnv = _ => null };

    [Test]
    public static void Look_and_preview_read_the_change_needs_a_token()
    {
        Assert.False(CommandPolicy.NeedsToken(["wontstart", "--json"]), "the look reads");
        Assert.False(CommandPolicy.NeedsToken(["wontstart", "off", "--needs", "B.esm", "--json"]), "the preview reads");
        Assert.True(CommandPolicy.NeedsToken(["wontstart", "off", "--needs", "B.esm", "--apply", "--sha", Sha]), "the change is a write");
        Assert.True(CommandPolicy.NeedsToken(["wontstart", "off", "--plugin", "A.esp", "--APPLY", "--sha", Sha]), "--APPLY is a write too");
        Assert.Equal($"wontstart|off|--needs|B.esm|--apply|--sha|{Sha}", string.Join("|", CommandPolicy.Build(["wontstart", "off", "--needs", "B.esm", "--apply", "--sha", Sha], Ctx()).Argv.Take(7)), "built as given");
    }

    [Test]
    public static void The_look_does_not_wait_for_the_plugin_check()
    {
        Assert.True(CommandPolicy.RunsBesidePluginCheck(["wontstart", "--json"]), "the look");
        Assert.False(CommandPolicy.RunsBesidePluginCheck(["wontstart", "off", "--needs", "B.esm", "--apply", "--sha", Sha]), "the change waits");
    }

    [Test]
    public static void Other_words_are_refused()
    {
        foreach (var bad in new string[][] { ["wontstart", "off", "--needs", @"..\B.esm"], ["wontstart", "off", "--plugin", "A.txt"],
            ["wontstart", "off", "--needs", "B.esm", "--apply", "--sha", "x; y"], ["wontstart", "off", "--needs", "B.esm", "--profile", "Other"] })
        {
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(bad, Ctx()), string.Join(" ", bad)).Code, "refused: " + string.Join(" ", bad));
        }
    }
}
