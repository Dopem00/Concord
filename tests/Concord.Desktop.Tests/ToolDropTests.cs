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
    /// panel; the window's exe dropped means the CLI beside it; folders further down are found, up to ToolDrop.Depth.</summary>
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
        var deep = Temp.Dir("deep");
        var two = Touch(Path.Combine(deep, "a", "b", "resaverpp-cli.exe"));
        One(ToolDrop.Resolve(deep, "resaver"), "resaver", two, "two folders down (tooldrop_1224)");
        var far = Temp.Dir("far");
        Touch(Path.Combine(far, "1", "2", "3", "4", "5", "6", "7", "resaverpp-cli.exe"));
        Assert.Contains("found no resaverpp-cli.exe", Refused(ToolDrop.Resolve(far, "resaver"), "seven folders down"), "a bounded search");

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

    /// <summary>The answer "Use it where it is" to the question about a folder.</summary>
    private static async Task<JsonObject> Used(BridgeHost h, JsonObject asked)
    {
        Assert.True(asked["ask"]?.GetValue<bool>() == true && asked["exe"] != null, "asked first: " + Json.Text(asked));
        var r = Json.Parse(await h.HandleAsync(Json.Req("drop.route", new JsonObject { ["dropId"] = asked["dropId"]!.DeepClone(), ["target"] = "use:" + asked["tool"]!.GetValue<string>() })));
        Assert.True(Json.Ok(r), "use: " + Json.Text(r));
        return (JsonObject)r["data"]!;
    }

    /// <summary>Windows' Extract All: a folder named as the zip, the zip's own folder in it, then houseCARL\server (the
    /// owner's helper programs, 24 Dec). The nearest copy counts, and an older one deeper down is not asked about.</summary>
    [Test]
    public static void AnExtractAllFolderIsFound()
    {
        var root = Path.Combine(Temp.Dir("x"), "houseCARL 181738 2.2.3 2026-12-08T09-34Z OyYrP2IC1");
        var hc = Touch(Path.Combine(root, "houseCARL", "housecarl", "server", "housecarl-mcp.exe"));
        Touch(Path.Combine(root, "houseCARL", "houseCARL-Setup.exe"));
        One(ToolDrop.Resolve(root, null), "housecarl", hc, "the folder Extract All made");
        One(ToolDrop.Resolve(Path.GetDirectoryName(root)!, "housecarl"), "housecarl", hc, "one folder above it");
        Assert.Equal(Path.Combine(root, "houseCARL", "housecarl"), ToolDrop.ProgramFolder(new("housecarl", "houseCARL", hc)), "the program's own folder, not the whole download");
        Touch(Path.Combine(root, "houseCARL", "housecarl", "server", "old", "housecarl-mcp.exe"));
        One(ToolDrop.Resolve(root, null), "housecarl", hc, "the nearest one");
    }

    /// <summary>houseCARL-Setup.exe is for AI apps and is never run (LEAD_NOTE_1): the program in its folder counts, else
    /// the words say what to do.</summary>
    [Test]
    public static void TheSetupProgramIsNeverRun()
    {
        var dl = Temp.Dir("setup");
        var setup = Touch(Path.Combine(dl, "houseCARL-Setup.exe"));
        foreach (var name in new[] { "housecarl", null })
        {
            var why = Refused(ToolDrop.Resolve(setup, name), "alone");
            Assert.Contains("only for AI apps", why, "what it is");
            Assert.Contains("Drop the zip instead", why, "what to do");
        }
        var hc = Touch(Path.Combine(dl, "housecarl", "server", "housecarl-mcp.exe"));
        One(ToolDrop.Resolve(setup, null), "housecarl", hc, "the program beside it");
    }

    /// <summary>A zip, 7z or rar goes back to the page as an archive from every zone: the install dialog looks into it.
    /// Nothing is set, and the Mod Organizer check is not asked.</summary>
    [Test]
    public static async Task AZipIsAnArchiveOnEveryPage()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        foreach (var ext in new[] { ".zip", ".7z", ".RAR" })
        foreach (var target in new[] { "settool:any", "settool:housecarl", "setup", "settings" })
        {
            var zip = Touch(Path.Combine(Temp.Dir("zip"), "houseCARL 181738 2.2.3" + ext));
            var r = await Route(h, ui, zip, target);
            Assert.True(r["archive"]?.GetValue<bool>() == true && r["target"]?.GetValue<string>() == "settool" && r["refused"] == null, $"{ext} on {target}: {Json.Text(r)}");
            Assert.Equal(zip, r["path"]?.GetValue<string>(), "its path");
        }
        Assert.Equal(0, cli.ToolsSet.Count, "nothing set");
        h.Dispose();
    }

    /// <summary>A dropped folder is asked about once, with a copy recommended when it lies in Downloads or Temp; one in
    /// Concord's own tools folder is taken at once.</summary>
    [Test]
    public static async Task AFolderIsAskedAboutOnce()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        var root = Path.Combine(Temp.Dir("ask"), "Downloads", "hc");
        var hc = Touch(Path.Combine(root, "housecarl", "server", "housecarl-mcp.exe"));
        foreach (var target in new[] { "settool:any", "settool:housecarl", "settings", "setup" })
        {
            var r = await Route(h, ui, root, target);
            Assert.True(r["ask"]?.GetValue<bool>() == true && r["recommend"]?.GetValue<bool>() == true && r["can_copy"]?.GetValue<bool>() == true, target + ": " + Json.Text(r));
            Assert.Equal(Path.Combine(root, "housecarl"), r["folder"]?.GetValue<string>(), "what a copy would take");
        }
        Assert.Equal(0, cli.ToolsSet.Count, "nothing set before the answer");
        await Used(h, await Route(h, ui, root, "settool:any"));
        Assert.Equal(hc, cli.ToolsSet.GetValueOrDefault("housecarl"), "used where it is");
        h.Dispose();
    }

    /// <summary>A big folder takes a while to look through: the window's own thread does not wait for it.</summary>
    [Test]
    public static async Task ABigFolderIsLookedThroughAside()
    {
        var (h, ui, _) = Make(Capability.LogsFolder);
        var big = Temp.Dir("big");
        for (var i = 0; i < 40; i++)
            for (var k = 0; k < 40; k++) Directory.CreateDirectory(Path.Combine(big, "d" + i, "e" + k));
        h.Drop([big], 5, 5);
        var drop = await ui.WaitFor("drop");
        var t = h.HandleAsync(Json.Req("drop.route", new JsonObject { ["dropId"] = drop["data"]!["dropId"]!.DeepClone(), ["target"] = "settool:any" }));
        Assert.False(t.IsCompleted, "the call comes back before the folder is searched");
        var r = Json.Parse(await t);
        Assert.True(r["data"]?["refused"] != null, "then the answer: " + Json.Text(r));
        h.Dispose();
    }

    /// <summary>A program lying loose in Downloads: its folder is never copied. A drive neither.</summary>
    [Test]
    public static void ALooseFolderIsNotCopied()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.False(ToolDrop.CanCopy(user) || ToolDrop.CanCopy(Path.Combine(user, "Downloads")) || ToolDrop.CanCopy(Path.GetPathRoot(user)!) || ToolDrop.CanCopy(Path.GetTempPath()), "not these");
        Assert.True(ToolDrop.CanCopy(ReSaverFolder()), "a program's own folder");
        Assert.True(ToolDrop.Fleeting(@"C:\Users\you\Downloads\hc") && !ToolDrop.Fleeting(@"C:\Tools\hc"), "Downloads is emptied");
    }

    /// <summary>Choose the folder... and Choose the zip...: the same answers as a drop.</summary>
    [Test]
    public static async Task TheFolderPickerAnswersAsADrop()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        var rs = ReSaverFolder();
        ui.FolderAnswer = rs;
        async Task<JsonObject> Pick(string target) => Json.Parse(await h.HandleAsync(Json.Req("pickFolder", new JsonObject { ["target"] = target })));
        var r = await Pick("settool:resaver");
        Assert.True(Json.Ok(r), Json.Text(r));
        await Used(h, (JsonObject)r["data"]!);
        Assert.Equal(Path.Combine(rs, "resaverpp-cli.exe"), cli.ToolsSet.GetValueOrDefault("resaver"), "set");
        r = await Pick("settool:housecarl");
        Assert.Contains("found no housecarl-mcp.exe", r["data"]?["refused"]?.GetValue<string>() ?? "", "the wrong folder: said");
        ui.FolderAnswer = null;
        Assert.Equal(true, (await Pick("settool:resaver"))["data"]?["cancelled"]?.GetValue<bool>(), "cancelled");
        Assert.Equal("bad-field", Json.Code(await Pick("settool:nope")), "an unknown tool");
        h.Dispose();
    }

    /// <summary>Through the host: the drop ends in `concord tools set` with the program, as Set file... does; a refusal
    /// sets nothing; several tools wait for the page's answer under a new drop id.</summary>
    [Test]
    public static async Task TheHostSetsTheDroppedToolThroughTheCli()
    {
        var (h, ui, cli) = Make(Capability.LogsFolder);
        var rs = ReSaverFolder();
        var r = await Used(h, await Route(h, ui, rs, "settool:resaver"));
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
        var again = Json.Parse(await h.HandleAsync(Json.Req("drop.route", new JsonObject { ["dropId"] = r["dropId"]!.DeepClone(), ["target"] = "use:housecarl" })));
        Assert.True(Json.Ok(again), "the answer: " + Json.Text(again));
        Assert.Equal(hc, cli.ToolsSet.GetValueOrDefault("housecarl"), "houseCARL set after the answer");
        Assert.Equal(hc, h.Settings.HouseCarl, "and the window's own copy");
        Assert.False(cli.ToolsSet.ContainsKey("ffmpeg"), "only the one asked for");

        var ff = Path.Combine(both, "ffmpeg.exe");
        cli.RefuseTools.Add(ff);
        r = await Used(h, await Route(h, ui, ff, "settool:ffmpeg"));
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
        var r = await Used(h, await Route(h, ui, rs, "settool:resaver"));
        Assert.True(r["exe"] != null && h.Settings.ReSaver == rs && cli.ToolsSet.Count == 0, "ReSaver++: the window's own: " + Json.Text(r));
        var ff = Touch(Path.Combine(Temp.Dir("ff"), "ffmpeg.exe"));
        r = await Used(h, await Route(h, ui, ff, "settool:ffmpeg"));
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
            var r = await Used(h, await Route(h, ui, folder, "settool:any"));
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
