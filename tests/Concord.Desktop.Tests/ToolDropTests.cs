using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane tooldrop020 (22 Dec 2026, the owner: "why can't I drag and drop resaverpp here to the page to set its
/// path?"): a tool's exe, its folder or a shortcut to either, dropped on its row or on the tools panel, is set with
/// `concord tools set` (the setting Set file... writes), or refused with the reason; a wrong file is never set.</summary>
public static class ToolDropTests
{
    private static string Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private static string ReSaverFolder(bool cli = true)
    {
        var dir = Path.Combine(Temp.Dir("drop"), "ReSaverPP");
        Touch(Path.Combine(dir, "ReSaverPP.exe"));
        if (cli) Touch(Path.Combine(dir, "resaverpp-cli.exe"));
        return dir;
    }

    private static void One(ToolDrop.Answer a, string tool, string exe, string what)
    {
        Assert.True(a.Refused == null, $"{what}: not refused ({a.Refused})");
        Assert.Equal(1, a.Matches.Count, what + ": one tool");
        Assert.Equal(tool, a.Matches[0].Name, what + ": the tool");
        Assert.Equal(Path.GetFullPath(exe), a.Matches[0].Exe, what + ": the program");
    }

    private static string Refused(ToolDrop.Answer a, string what)
    {
        Assert.Equal(0, a.Matches.Count, what + ": nothing matched");
        Assert.True(a.Refused is { Length: > 0 }, what + ": with a reason");
        return a.Refused!;
    }

    /// <summary>The folder the ReSaver++ download unpacks to (ReSaverPP.exe and resaverpp-cli.exe), on the row and on the
    /// panel; the window's exe dropped means the CLI beside it; one folder down is found, two are not.</summary>
    [Test]
    public static void AFolderOrExeResolvesToTheProgram()
    {
        var rs = ReSaverFolder();
        var cli = Path.Combine(rs, "resaverpp-cli.exe");
        One(ToolDrop.Resolve(rs, "resaver"), "resaver", cli, "the folder on the ReSaver++ row");
        One(ToolDrop.Resolve(rs, "resaverpp"), "resaver", cli, "the page's name for the row");
        One(ToolDrop.Resolve(rs, null), "resaver", cli, "the folder on the panel: worked out from the exe names");
        One(ToolDrop.Resolve(cli, "resaver"), "resaver", cli, "resaverpp-cli.exe itself");
        One(ToolDrop.Resolve(Path.Combine(rs, "ReSaverPP.exe"), null), "resaver", cli, "ReSaverPP.exe: the CLI beside it, never the window");

        var parent = Path.GetDirectoryName(rs)!;
        One(ToolDrop.Resolve(parent, "resaver"), "resaver", cli, "one folder up (the program one level down)");
        var two = Path.GetDirectoryName(Touch(Path.Combine(Temp.Dir("deep"), "a", "b", "resaverpp-cli.exe")))!;
        Assert.Contains("found no resaverpp-cli.exe", Refused(ToolDrop.Resolve(Path.GetDirectoryName(Path.GetDirectoryName(two))!, "resaver"), "two folders down"),
            "two folders down is not searched");

        var hc = Touch(Path.Combine(Temp.Dir("hc"), "server", "housecarl-mcp.exe"));
        One(ToolDrop.Resolve(Path.GetDirectoryName(Path.GetDirectoryName(hc))!, null), "housecarl", hc, "houseCARL's folder on the panel");
    }

    /// <summary>A wrong drop is refused with what Concord looked for, and never sets another file.</summary>
    [Test]
    public static void AWrongDropIsRefusedWithTheReason()
    {
        var gui = ReSaverFolder(cli: false);
        var why = Refused(ToolDrop.Resolve(Path.Combine(gui, "ReSaverPP.exe"), "resaver"), "the window without the CLI");
        Assert.Contains("resaverpp-cli.exe", why, "names the program it needs");
        why = Refused(ToolDrop.Resolve(gui, "resaver"), "a folder with only the window");
        Assert.Contains("ReSaverPP.exe is there, but not resaverpp-cli.exe", why, "says what is there and what is not");

        var hc = Touch(Path.Combine(Temp.Dir("hc"), "housecarl-mcp.exe"));
        why = Refused(ToolDrop.Resolve(hc, "resaver"), "houseCARL's program on the ReSaver++ row");
        Assert.Contains("houseCARL's program, not ReSaver++'s", why, "whose it is");

        var txt = Touch(Path.Combine(Temp.Dir("txt"), "notes.txt"));
        Assert.Contains("notes.txt is not ReSaver++'s resaverpp-cli.exe", Refused(ToolDrop.Resolve(txt, "resaver"), "a text file"), "a text file");
        Assert.Contains("notes.txt is not a program of a tool Concord runs", Refused(ToolDrop.Resolve(txt, null), "a text file on the panel"), "on the panel");
        Assert.Contains("not there any more", Refused(ToolDrop.Resolve(Path.Combine(Temp.Dir("gone"), "x"), null), "gone"), "a path that is gone");
        Assert.Contains("shortcut", Refused(ToolDrop.Resolve(Touch(Path.Combine(Temp.Dir("lnk"), "broken.lnk")), "resaver"), "a broken shortcut"), "a broken shortcut");

        var copies = Temp.Dir("copies");
        Touch(Path.Combine(copies, "old", "resaverpp-cli.exe"));
        Touch(Path.Combine(copies, "new", "resaverpp-cli.exe"));
        Assert.Contains("2 copies of resaverpp-cli.exe", Refused(ToolDrop.Resolve(copies, "resaver"), "two copies"), "two copies: Concord does not pick one");

        Assert.Equal("bad-field", Assert.Throws<BridgeError>(() => ToolDrop.Resolve(copies, "notatool"), "unknown row").Code, "an unknown tool name");
    }

    /// <summary>A folder holding two tools dropped on the panel: both are named, so the page can ask.</summary>
    [Test]
    public static void AFolderWithTwoToolsNamesBoth()
    {
        var both = Temp.Dir("both");
        Touch(Path.Combine(both, "housecarl-mcp.exe"));
        Touch(Path.Combine(both, "ReSaver", "resaverpp-cli.exe"));
        var a = ToolDrop.Resolve(both, null);
        Assert.Equal("housecarl,resaver", string.Join(",", a.Matches.Select(m => m.Name)), "both tools");
        One(ToolDrop.Resolve(both, "resaver"), "resaver", Path.Combine(both, "ReSaver", "resaverpp-cli.exe"), "on the ReSaver++ row only ReSaver++");
    }

    /// <summary>A shortcut to the folder or to the exe: Drops.Take resolves it, and the target resolves as above.</summary>
    [Test]
    public static void AShortcutToTheFolderOrExe()
    {
        var rs = ReSaverFolder();
        var cli = Path.Combine(rs, "resaverpp-cli.exe");
        var d = new Drops();
        foreach (var (name, target) in new[] { ("folder.lnk", rs), ("exe.lnk", Path.Combine(rs, "ReSaverPP.exe")) })
        {
            var lnk = Path.Combine(Temp.Dir("lnk"), name);
            using (var p = Process.Start(new ProcessStartInfo("powershell.exe")
                   {
                       ArgumentList = { "-NoProfile", "-Command", $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{lnk}'); $s.TargetPath='{target}'; $s.Save()" },
                       UseShellExecute = false, CreateNoWindow = true,
                   })!) p.WaitForExit();
            Assert.True(File.Exists(lnk), name + " made");
            var took = d.Take([lnk])!;
            Assert.True(took.Shortcut, name + ": a shortcut");
            One(ToolDrop.Resolve(d.Claim(took.DropId), "resaver"), "resaver", cli, name);
        }
    }

    /// <summary>The window's list is Concord.Core's ToolFinder.Known (names, labels, programs, other programs).</summary>
    [Test]
    public static void TheListIsTheCliList()
    {
        string Line(string n, string l, string p, IEnumerable<string> also) => $"{n}|{l}|{p}|{string.Join(",", also)}";
        Assert.Equal(string.Join("\n", Concord.Core.Setup.ToolFinder.Known.Select(t => Line(t.Name, t.Label, t.Program, t.Also))),
            string.Join("\n", ToolDrop.Known.Select(k => Line(k.Name, k.Label, k.Program, k.Also))), "the same tools");
    }

    private static (BridgeHost Host, FakeUi Ui, FakeCli Cli) Make(params string[] caps)
    {
        var ui = new FakeUi();
        var cli = new FakeCli(caps);
        var settings = Path.Combine(Temp.Dir("gui"), "settings.json");
        return (new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings, StopGrace = TimeSpan.FromSeconds(1) }, ui, cli), ui, cli);
    }

    private static async Task<JsonObject> Route(BridgeHost h, FakeUi ui, string path, string target)
    {
        ui.Posted.Clear();
        h.Drop([path], 5, 5);
        var drop = await ui.WaitFor("drop");
        var r = Json.Parse(await h.HandleAsync(Json.Req("drop.route", new JsonObject { ["dropId"] = drop["data"]!["dropId"]!.DeepClone(), ["target"] = target })));
        Assert.True(Json.Ok(r), $"drop.route {target}: {Json.Text(r)}");
        return (JsonObject)r["data"]!;
    }

    /// <summary>Through the host: the drop ends in `concord tools set` with the program, as Set file... does; a refusal
    /// sets nothing; several tools wait for the page's answer under a new drop id.</summary>
    [Test]
    public static async Task TheHostSetsTheDroppedToolThroughTheCli()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        var rs = ReSaverFolder();
        var r = await Route(h, ui, rs, "settool:resaver");
        var exe = Path.Combine(rs, "resaverpp-cli.exe");
        Assert.Equal(exe, r["exe"]?.GetValue<string>(), "the answer names the program");
        Assert.Equal(exe, cli.ToolsSet.GetValueOrDefault("resaver"), "concord tools set resaver <resaverpp-cli.exe>");
        Assert.Equal(rs, h.Settings.ReSaver, "and the window's own copy (its folder, as Set file...)");

        var txt = Touch(Path.Combine(Temp.Dir("txt"), "readme.txt"));
        r = await Route(h, ui, txt, "settool:housecarl");
        Assert.Contains("readme.txt is not houseCARL's housecarl-mcp.exe", r["refused"]?.GetValue<string>() ?? "", "refused with the reason");
        Assert.False(cli.ToolsSet.ContainsKey("housecarl"), "nothing set");

        var both = Temp.Dir("both");
        var hc = Touch(Path.Combine(both, "houseCARL", "housecarl-mcp.exe"));
        Touch(Path.Combine(both, "ffmpeg.exe"));
        r = await Route(h, ui, both, "settool:any");
        Assert.Equal(2, (r["choose"] as JsonArray)?.Count ?? 0, "two tools: the page asks");
        Assert.False(cli.ToolsSet.ContainsKey("housecarl") || cli.ToolsSet.ContainsKey("ffmpeg"), "nothing set yet");
        var again = Json.Parse(await h.HandleAsync(Json.Req("drop.route", new JsonObject { ["dropId"] = r["dropId"]!.DeepClone(), ["target"] = "settool:housecarl" })));
        Assert.True(Json.Ok(again), "the answer: " + Json.Text(again));
        Assert.Equal(hc, cli.ToolsSet.GetValueOrDefault("housecarl"), "houseCARL set after the answer");
        Assert.Equal(hc, h.Settings.HouseCarl, "and the window's own copy");
        Assert.False(cli.ToolsSet.ContainsKey("ffmpeg"), "only the one asked for");

        var ff = Path.Combine(both, "ffmpeg.exe");
        cli.RefuseTools.Add(ff);
        r = await Route(h, ui, ff, "settool:ffmpeg");
        Assert.Contains("no ffmpeg program", r["refused"]?.GetValue<string>() ?? "", "the CLI's refusal comes back as the reason");

        h.Drop([rs], 5, 5);
        var d = await ui.WaitFor("drop");
        Assert.Equal("bad-field", Json.Code(Json.Parse(await h.HandleAsync(Json.Req("drop.route", new JsonObject { ["dropId"] = d["data"]!["dropId"]!.DeepClone(), ["target"] = "settool:notatool" })))),
            "an unknown tool zone is refused");
        h.Dispose();
    }

    /// <summary>A concord.exe older than the window: houseCARL and ReSaver++ stay the window's own (as Set file...); the
    /// other tools cannot be set and say so.</summary>
    [Test]
    public static async Task AnOlderCliKeepsTheWindowsOwnOrSaysSo()
    {
        var (h, ui, cli) = Make();
        var rs = ReSaverFolder();
        var r = await Route(h, ui, rs, "settool:resaver");
        Assert.True(r["exe"] != null && h.Settings.ReSaver == rs && cli.ToolsSet.Count == 0, "ReSaver++: the window's own: " + Json.Text(r));
        var ff = Touch(Path.Combine(Temp.Dir("ff"), "ffmpeg.exe"));
        r = await Route(h, ui, ff, "settool:ffmpeg");
        Assert.Contains("older than the window", r["refused"]?.GetValue<string>() ?? "", "ffmpeg: says why");
        h.Dispose();
    }

    /// <summary>The concord.exe this repository built (src\Concord\bin\Release\net10.0), when it is there.</summary>
    private static string? BuiltConcord()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Path.Combine(d.FullName, "src", "Concord", "bin", "Release", "net10.0", "concord.exe") is var exe && File.Exists(exe)) return exe;
        return null;
    }

    /// <summary>End to end with the real concord.exe and a throwaway LOCALAPPDATA: the drop goes through the host to
    /// `concord tools set`, and `concord tools --json` (what the command line and the AI apps read) then names the
    /// program. The owner's real ReSaverPP folder (read only) when this PC has it, else a made-up one.</summary>
    [Test]
    public static async Task ADropReachesTheCliSetting()
    {
        if (BuiltConcord() is not { } concord) return;
        const string real = @"C:\Modding\Tools\ReSaverPP";
        var folder = File.Exists(Path.Combine(real, "resaverpp-cli.exe")) ? real : ReSaverFolder();
        var before = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var scratch = Temp.Dir("localappdata");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", scratch);
        try
        {
            var ui = new FakeUi();
            var h = new BridgeHost(new BridgeOptions { ConcordExe = concord, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1) }, ui);
            var r = await Route(h, ui, folder, "settool:any");
            var exe = Path.Combine(folder, "resaverpp-cli.exe");
            Assert.Equal(exe, r["exe"]?.GetValue<string>(), "the drop's answer: " + Json.Text(r));
            var p = Process.Start(new ProcessStartInfo(concord) { ArgumentList = { "tools", "--json" }, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            var json = JsonNode.Parse(await p.StandardOutput.ReadToEndAsync())!;
            await p.WaitForExitAsync();
            var rs = (json["tools"] as JsonArray)!.First(t => t?["name"]?.GetValue<string>() == "resaver")!;
            Assert.Equal(exe, rs["set"]?.GetValue<string>(), "concord tools --json: set");
            Assert.Equal(exe, rs["path"]?.GetValue<string>(), "concord tools --json: found there");
            Assert.Equal("the path you set (concord tools set)", rs["where"]?.GetValue<string>(), "as the path you set");
            Assert.True(File.Exists(Path.Combine(scratch, "Concord", "tools.json")), "kept in the throwaway LOCALAPPDATA only");
            Console.WriteLine($"  tooldrop proof: {folder} -> {r["exe"]} ({rs["where"]})");
            h.Dispose();
        }
        finally { Environment.SetEnvironmentVariable("LOCALAPPDATA", before); }
    }

    /// <summary>The owner's real folder (read only, when this PC has it): the drop's own code picks resaverpp-cli.exe.</summary>
    [Test]
    public static void TheOwnersReSaverPPFolder()
    {
        const string real = @"C:\Modding\Tools\ReSaverPP";
        if (!File.Exists(Path.Combine(real, "resaverpp-cli.exe"))) return;
        One(ToolDrop.Resolve(real, "resaver"), "resaver", Path.Combine(real, "resaverpp-cli.exe"), "the ReSaverPP folder on the ReSaver++ row");
        One(ToolDrop.Resolve(real, null), "resaver", Path.Combine(real, "resaverpp-cli.exe"), "the ReSaverPP folder on the panel");
        One(ToolDrop.Resolve(Path.Combine(real, "ReSaverPP.exe"), null), "resaver", Path.Combine(real, "resaverpp-cli.exe"), "ReSaverPP.exe on the panel");
    }
}
