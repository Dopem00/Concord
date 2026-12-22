
namespace Concord.Tests;

/// <summary>concord.exe double-clicked opens the window (the user, 21 Dec): only with no arguments, nothing redirected, and
/// a console that holds this process alone. A terminal, an AI app's `concord mcp` and any argument keep the old behaviour.</summary>
public static class DoubleClickTests
{
    [Test]
    public static void Double_click_opens_the_window()
    {
        Assert.True(Concord.Cli.Program.OpensWindow(0, false, 1), "no arguments, own console: Explorer started it");
    }

    [Test]
    public static void Terminal_ai_app_and_arguments_keep_the_command_line()
    {
        Assert.False(Concord.Cli.Program.OpensWindow(0, false, 2), "a terminal shares its console: the help is printed as before");
        Assert.False(Concord.Cli.Program.OpensWindow(0, true, 1), "redirected (an AI app, a pipe, a test): never a window");
        Assert.False(Concord.Cli.Program.OpensWindow(1, false, 1), "any argument (concord mcp, concord help): the command runs");
        Assert.False(Concord.Cli.Program.OpensWindow(0, false, 0), "cannot tell (no console, not Windows): the command line");
    }
}
