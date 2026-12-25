using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;
using Concord.Desktop.Host;

namespace Concord.Desktop.Tests;

/// <summary>What Mod Organizer's Concord button does to the window: its arguments, one window only, and the list and page the
/// web page is told to show.</summary>
public static class OpenRequestTests
{
    private static BridgeHost Host(FakeUi ui, OpenRequest? open = null) => new(new BridgeOptions
    {
        ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("open"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1), Open = open,
    }, ui, new FakeCli([]));

    private static async Task<JsonObject> Hello(BridgeHost h) => (JsonObject)Json.Parse(await h.HandleAsync(Json.Req("hello", null)))["data"]!;

    private static string Ready(string instance, string profile)
    {
        var root = WorkspaceChoice.For(instance, profile).Root;
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "workspace.json"), "{}");
        return root;
    }

    [Test]
    public static void ArgumentsAreCheckedNotTrusted()
    {
        var inst = Fake.Instance("Main");
        var r = OpenRequest.Parse(["--instance", inst, "--profile", "Main", "--page", "Crashes"]);
        Assert.Equal(inst, r.Instance, "instance");
        Assert.Equal("Main", r.Profile, "profile");
        Assert.Equal("crashes", r.Page, "page");
        Assert.Equal(r, OpenRequest.FromJson(r.ToJson()), "the same through the pipe");
        Assert.Equal(new OpenRequest(), OpenRequest.Parse([]), "no arguments");
        Assert.Equal(new OpenRequest(), OpenRequest.Parse(["--instance"]), "a name without its value");
        Assert.Equal(new OpenRequest(), OpenRequest.Parse(["--instance", inst]), "no profile: no list");
        Assert.Equal(new OpenRequest(), OpenRequest.Parse(["--instance", Temp.Dir("empty"), "--profile", "Main"]), "no ModOrganizer.ini there");
        Assert.Equal(new OpenRequest(), OpenRequest.Parse(["--instance", inst, "--profile", @"..\..\x"]), "a profile that leaves its folder");
        Assert.True(OpenRequest.Parse(["--page", "settings/../x"]).Page == null, "a page that is not on the list");
        Assert.Equal(new OpenRequest(), OpenRequest.FromJson("not json"), "bad JSON");
        Assert.Equal(new OpenRequest(), OpenRequest.FromJson("null"), "null");
    }

    [Test]
    public static async Task ASecondStartHandsOverToTheFirst()
    {
        var name = OneWindow.NameFor(Temp.Dir("one"), AppContext.BaseDirectory);
        Assert.False(name == OneWindow.NameFor(Temp.Dir("one"), AppContext.BaseDirectory), "another settings folder is another window");
        var got = new ConcurrentQueue<OpenRequest>();
        using (var one = OneWindow.Take(name))
        {
            Assert.True(one != null, "the first start is the window");
            Assert.True(OneWindow.Take(name) == null, "the second is not");
            Assert.True(OneWindow.Send(name, new OpenRequest(Page: "crashes")), "it hands over");
            one!.Received = got.Enqueue;
            Assert.True(OneWindow.Send(name, new OpenRequest(Page: "home")), "and again");
            for (var i = 0; i < 3000 && got.Count < 2; i++) await Task.Delay(20);
            Assert.Equal("crashes|home", string.Join("|", got.Select(r => r.Page)), "the one from before the window was up is not lost");
        }
        using var next = OneWindow.Take(name);
        Assert.True(next != null, "after the window closed, a new start is the window again");
        Assert.False(OneWindow.Send(name + "x", new OpenRequest()), "no window answers: false");
    }

    [Test]
    public static async Task TheWindowStartsOnTheListTheButtonNamed()
    {
        var inst = Fake.Instance("Main");
        var root = Ready(inst, "Main");
        using var h = Host(new FakeUi(), new OpenRequest(inst, "Main", "crashes"));
        Assert.Equal(root, h.Settings.Workspace?.Root, "a list with notes is the window's list from the start");
        var open = (await Hello(h))["open"]!;
        Assert.Equal("card/crashes", open["route"]!.GetValue<string>(), "the page");
        Assert.True(open["same"]!.GetValue<bool>() && open["ready"]!.GetValue<bool>(), "same and ready");
        Assert.True((await Hello(h))["open"] == null, "told once: a reload does not go there again");
    }

    [Test]
    public static async Task AListWithoutNotesGoesThroughTheSetup()
    {
        var inst = Fake.Instance("Main");
        using var h = Host(new FakeUi(), new OpenRequest(inst, "Main"));
        Assert.True(h.Settings.Workspace == null, "not the window's list yet");
        var open = (await Hello(h))["open"]!;
        Assert.False(open["ready"]!.GetValue<bool>(), "not ready");
        Assert.Equal("Main", open["profile"]!.GetValue<string>(), "its profile, for the setup page");
    }

    [Test]
    public static async Task AnOpenWindowIsToldByAnEvent()
    {
        var ui = new FakeUi();
        using var h = Host(ui);
        h.Open(new OpenRequest(Page: "crashes"));
        Assert.Equal(0, ui.Events("open").Count, "before the page is up it waits for the first hello");
        Assert.Equal("card/crashes", (await Hello(h))["open"]!["route"]!.GetValue<string>(), "and comes with it");
        var inst = Fake.Instance("Main");
        Ready(inst, "Main");
        h.Open(new OpenRequest(inst, "Main"));
        var e = await ui.WaitFor("open");
        Assert.True(e["data"]!["ready"]!.GetValue<bool>() && !e["data"]!["same"]!.GetValue<bool>(), "another list, with notes");
        Assert.True(h.Settings.Workspace == null, "the page changes the list, not the host");
    }

    [Test]
    public static void TheButtonGoesOnlyIntoThisListsModOrganizer()
    {
        var inst = Fake.Instance("Main");
        var ctx = new RunContext { Workspace = WorkspaceChoice.For(inst, "Main") };
        string[] dry = ["connect", "mo2", "--part", "button", "--dry-run", "--json"], yes = ["connect", "mo2", "--part", "button", "--yes"];
        var argv = CommandPolicy.Build(dry, ctx).Argv;
        Assert.Equal(inst, argv[argv.ToList().IndexOf("--instance") + 1], "the host names the Mod Organizer");
        Assert.False(CommandPolicy.NeedsToken(dry), "showing the files needs no confirm");
        Assert.True(CommandPolicy.NeedsToken(yes) && CommandPolicy.NeedsToken(["connect", "mo2", "--part", "button", "--undo", "--yes"]), "adding and removing do");
        string Refused(string[] args, RunContext c) { try { CommandPolicy.Build(args, c); return "allowed"; } catch (BridgeError e) { return e.Code; } }
        Assert.Equal("refused", Refused([.. yes, "--instance", @"C:\Windows"], ctx), "the page cannot name another folder");
        Assert.Equal("no-workspace", Refused(dry, new RunContext()), "no list: no button");
    }
}
