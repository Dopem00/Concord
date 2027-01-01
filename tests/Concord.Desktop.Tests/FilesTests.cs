using System.Diagnostics;
using System.Text.RegularExpressions;
using Concord.Desktop.Bridge;
using Concord.Desktop.Host;
using Concord.TestSupport;

namespace Concord.Desktop.Tests;

/// <summary>The reader (workspace-only, atomic-write aware), the watcher, the window settings, tokens, drops, links, the
/// embedded site and ModOrganizer.ini through Concord's own code.</summary>
public static class FilesTests
{
    private static string Workspace()
    {
        var ws = Temp.Dir("ws");
        Directory.CreateDirectory(Path.Combine(ws, "state"));
        Directory.CreateDirectory(Path.Combine(ws, "runs", "20261220-1200-extract"));
        File.WriteAllText(Path.Combine(ws, "state", "crashes.json"), """{"logs":3,"groups":[]}""");
        File.WriteAllText(Path.Combine(ws, "state", "crashes.md"), "# Crashes\n");
        File.WriteAllText(Path.Combine(ws, "state", ".crashes.json.123.abc.tmp"), "{half");
        return ws;
    }

    [Test]
    public static void ReaderStaysInsideTheWorkspace()
    {
        var ws = Workspace();
        var r = new WorkspaceReader(ws);
        Assert.Equal(3, r.Read(@"state\crashes.json")["json"]!["logs"]!.GetValue<int>(), "JSON parsed");
        Assert.Equal("# Crashes\n", r.Read("state/crashes.md")["text"]!.GetValue<string>(), "text, either slash");
        string[] refused = [@"..\x.txt", @"state\..\..\x", @"C:\Windows\win.ini", @"\\server\share\x", @"\state\crashes.json", "/etc", "state:stream", @"state\crashes.json:alt", @"state\CON", "NUL.txt", @"state\com1.json", @"state\x. ", "."];
        foreach (var p in refused) Assert.Equal("outside-workspace", Assert.Throws<BridgeError>(() => r.Read(p), p).Code, p);
        Assert.Equal("temp-file", Assert.Throws<BridgeError>(() => r.Read(@"state\.crashes.json.123.abc.tmp"), "tmp").Code, "a write in progress is never read");
        Assert.Equal("not-found", Assert.Throws<BridgeError>(() => r.Read(@"state\none.json"), "missing").Code, "missing");
        var names = r.List("state").Select(e => e!["name"]!.GetValue<string>()).ToList();
        Assert.Equal("crashes.json|crashes.md", string.Join("|", names), "list leaves out temporary files");
        Assert.Equal("runs|state", string.Join("|", r.List("").Select(e => e!["name"]!.GetValue<string>())), "the root lists");
        Assert.False(r.Contains(Path.Combine(ws, "..", "other")), "Contains: outside");
        Assert.True(r.Contains(Path.Combine(ws, "staging", "x")), "Contains: inside");
    }

    [Test]
    public static void ReaderRefusesAJunctionOut()
    {
        var ws = Workspace();
        var outside = Temp.Dir("outside");
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "no");
        var link = Path.Combine(ws, "state", "jump");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, outside }, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(link), "junction made");
        Assert.Equal("outside-workspace", Assert.Throws<BridgeError>(() => new WorkspaceReader(ws).Read(@"state\jump\secret.txt"), "junction").Code, "a junction inside the workspace is not followed");
        Directory.Delete(link);
    }

    [Test]
    public static async Task ReaderDuringAtomicReplace()
    {
        var ws = Workspace();
        var target = Path.Combine(ws, "state", "status.json");
        File.WriteAllText(target, """{"n":0}""");
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            // Concord's way: a temp file beside the target, then one rename over it
            for (var i = 1; !stop.IsCancellationRequested; i++) FileUtil.WriteAtomic(target, "{\"n\":" + i + ",\"pad\":\"" + new string('x', 20000) + "\"}");
        });
        var r = new WorkspaceReader(ws);
        for (var i = 0; i < 300; i++) Assert.True(r.Read(@"state\status.json")["json"]!["n"]!.GetValue<int>() >= 0, "always a whole file");
        stop.Cancel();
        await writer;
    }

    [Test]
    public static void AFileTooBigForTheWindowIsRefusedUnread()
    {
        // the comparison of a big tracked patch was 420 MB; the page makes its own sentence out of "too-big"
        var ws = Workspace();
        using (var fs = File.Create(Path.Combine(ws, "state", "big.json"))) fs.SetLength(420L << 20);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var e = Assert.Throws<BridgeError>(() => new WorkspaceReader(ws).Read(@"state\big.json"), "420 MB");
        Assert.Equal("too-big", e.Code, "code");
        Assert.True(e.Message.Contains(" is 420 MB"), "the size is named: " + e.Message);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1 << 20, "nothing of it is read");
        File.Delete(Path.Combine(ws, "state", "big.json"));
    }

    [Test]
    public static async Task WatcherReportsTogetherAndSkipsNoise()
    {
        var ws = Workspace();
        var seen = new List<IReadOnlyCollection<string>>();
        using var w = new WorkspaceWatcher(ws, paths => { lock (seen) seen.Add(paths); }, TimeSpan.FromMilliseconds(200));
        File.WriteAllText(Path.Combine(ws, "state", "dlls.json"), "{}");
        File.WriteAllText(Path.Combine(ws, "state", "hotkeys.json"), "[]");
        File.WriteAllText(Path.Combine(ws, "state", ".x.json.1.a.tmp"), "{");
        File.WriteAllText(Path.Combine(ws, "state", ".write.lock"), "");
        Directory.CreateDirectory(Path.Combine(ws, "cache"));
        File.WriteAllText(Path.Combine(ws, "cache", "hashes.bin"), "x");
        for (var i = 0; i < 600 && seen.Count == 0; i++) await Task.Delay(100);
        await Task.Delay(400);
        List<string> all;
        lock (seen) all = seen.SelectMany(s => s).Distinct().ToList();
        Assert.True(all.Contains(@"state\dlls.json") && all.Contains(@"state\hotkeys.json"), "state changes reported: " + string.Join(",", all));
        Assert.False(all.Any(p => p.EndsWith(".tmp") || p.Contains(".write.lock") || p.StartsWith("cache")), "no temp, lock or cache: " + string.Join(",", all));
        Assert.True(seen.Count <= 2, $"reported together ({seen.Count} batches)");
    }

    [Test]
    public static void SettingsRoundTrip()
    {
        var path = Path.Combine(Temp.Dir("settings"), "settings.json");
        var s = WindowSettings.Load(path);
        Assert.Equal("ask", s.Internet, "default Internet: Ask me each time");
        Assert.True(s.CheckOnStart && !s.ShowCommands && !s.LightTheme, "defaults");
        s.Apply(Json.Parse("""{"mode":"solo","internet":"never","showCommands":true,"lightTheme":true,"largerText":true}"""));
        s.HouseCarl = @"D:\hc\housecarl-mcp.exe";
        s.Workspace = WorkspaceChoice.For(@"C:\MO2", "Main");
        s.PickedFolders.Add(@"D:\Lists\Big");
        s.Save(path);
        // a newer window's key survives an older window's save
        File.WriteAllText(path, File.ReadAllText(path).TrimEnd().TrimEnd('}') + ",\n  \"futureKey\": {\"a\": 1}\n}");
        var back = WindowSettings.Load(path);
        back.Save(path);
        var again = WindowSettings.Load(path);
        Assert.Equal("solo|never|True|True|True", $"{again.Mode}|{again.Internet}|{again.ShowCommands}|{again.LightTheme}|{again.LargerText}", "values");
        Assert.Equal(@"C:\MO2\Concord\Main", again.Workspace!.Root, "workspace");
        Assert.Equal(@"D:\Lists\Big", again.PickedFolders.Single(), "picked folders");
        Assert.Contains("futureKey", File.ReadAllText(path), "unknown keys kept");
        Assert.Equal("bad-field", Assert.Throws<BridgeError>(() => again.Apply(Json.Parse("""{"internet":"sometimes"}""")), "bad value").Code, "bad value");
        Assert.Equal("bad-field", Assert.Throws<BridgeError>(() => again.Apply(Json.Parse("""{"houseCarl":"C:\\evil.exe"}""")), "tool path").Code, "tool paths only through the picker");
        File.WriteAllText(path, "{ not json");
        Assert.Equal("ask", WindowSettings.Load(path).Internet, "a broken file gives the defaults");
        Assert.True(File.Exists(path + ".broken"), "and is kept aside");
        Assert.True(WindowSettings.Load(path + ".none").LoadNote == null, "no file: no note");
    }

    /// <summary>22 Dec review S1: two windows are open. What one saved is not put back by a save of the other.</summary>
    [Test]
    public static void ASecondWindowKeepsWhatTheFirstOneSaved()
    {
        var path = Path.Combine(Temp.Dir("settings-two"), "settings.json");
        File.WriteAllText(path, """{"version":1,"internet":"ask","workspace":{"instance":"C:\\MO2","profile":"Main","root":"C:\\MO2\\Concord\\Main"}}""");
        var (a, b) = (WindowSettings.Load(path), WindowSettings.Load(path));
        a.Apply(Json.Parse("""{"internet":"never"}"""));
        a.Workspace = WorkspaceChoice.For(@"C:\MO2", "Second");
        a.HouseCarl = @"D:\hc\housecarl-mcp.exe";
        a.Save(path);
        b.Apply(Json.Parse("""{"largerText":true}"""));
        b.Save(path);
        var now = WindowSettings.Load(path);
        Assert.Equal("never|True|Second", $"{now.Internet}|{now.LargerText}|{now.Workspace!.Profile}", "both windows' changes are kept");
        Assert.Equal(@"D:\hc\housecarl-mcp.exe", now.HouseCarl, "the picked tool too");
        Assert.Equal("never|Main", $"{b.Internet}|{b.Workspace!.Profile}", "the second window goes by Never now, and still shows its own list");
        b.Apply(Json.Parse("""{"internet":"ask"}"""));
        b.HouseCarl = null;
        b.Save(path);
        now = WindowSettings.Load(path);
        Assert.Equal("ask||Second", $"{now.Internet}|{now.HouseCarl}|{now.Workspace!.Profile}", "what the user changes here counts");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains(path, Assert.Throws<BridgeError>(() => b.Save(path), "locked").Message, "a locked file is named");
    }

    /// <summary>Review S8: a change made after a start that could not read settings.json keeps what the file holds.</summary>
    [Test]
    public static void SettingsHeldAtStartAreNotReplacedByTheDefaults()
    {
        var path = Path.Combine(Temp.Dir("settings-s8"), "settings.json");
        const string mine = """{"version":1,"internet":"never","mode":"solo","pickedFolders":["C:\\MO2"],"workspace":{"instance":"C:\\MO2","profile":"Main","root":"C:\\MO2\\Concord\\Main"},"later":5}""";
        File.WriteAllText(path, mine);
        WindowSettings s;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            s = WindowSettings.Load(path);
            Assert.True(s.LoadNote != null && s.Internet == "ask", "held at the start: the defaults, with a note");
            s.Apply(new System.Text.Json.Nodes.JsonObject { ["largerText"] = true });
            try { s.Save(path); Assert.True(false, "still held: the save says so"); }
            catch (BridgeError e) { Assert.Contains("not saved", e.Message, "in words"); }
        }
        Assert.Equal(mine, File.ReadAllText(path), "nothing was written over it");
        s.Save(path);
        var back = WindowSettings.Load(path);
        Assert.Equal("never|solo|True", $"{back.Internet}|{back.Mode}|{back.LargerText}", "Never and the mode stay, the change is in");
        Assert.Equal("Main|1", $"{back.Workspace?.Profile}|{back.PickedFolders.Count}", "the list and the picked folder too");
        Assert.True(back.Unknown?.ContainsKey("later") == true, "and a newer version's key");
        Assert.Equal("never", s.Internet, "the open window uses them from then on");
        s.Apply(new System.Text.Json.Nodes.JsonObject { ["internet"] = "ask" });
        s.Save(path);
        Assert.Equal("ask", WindowSettings.Load(path).Internet, "after that a change is a change");

        // a value put back to its default before the first save counts too, and a damaged file that is held is said, not thrown raw
        File.WriteAllText(path, mine);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) s = WindowSettings.Load(path);
        s.Apply(new System.Text.Json.Nodes.JsonObject { ["internet"] = "ask" });
        s.Save(path);
        back = WindowSettings.Load(path);
        Assert.Equal("ask|solo", $"{back.Internet}|{back.Mode}", "Ask, chosen in the open window, is kept; the rest comes from the file");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) s = WindowSettings.Load(path);
        File.WriteAllText(path, "{ not json");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            try { s.Save(path); Assert.True(false, "damaged and held: the save says so"); }
            catch (BridgeError e) { Assert.Contains("not saved", e.Message, "in words"); }

        // held for a moment only: the start waits for it
        File.WriteAllText(path, mine);
        var hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var free = Task.Run(() => { Thread.Sleep(250); hold.Dispose(); });
        Assert.Equal("never", WindowSettings.Load(path).Internet, "a file held for a quarter of a second is read");
        free.Wait();
    }

    [Test]
    public static void SettingsFileHeldByAnotherProgram()
    {
        // review C11: a sync or antivirus tool holds gui\settings.json; the window starts with the defaults and says so once
        var path = Path.Combine(Temp.Dir("settings-locked"), "settings.json");
        File.WriteAllText(path, """{"version":1,"internet":"never","mode":"solo"}""");
        WindowSettings s;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            s = WindowSettings.Load(path);
        Assert.Equal("ask|", $"{s.Internet}|{s.Mode}", "the defaults");
        Assert.Contains("could not read its settings file", s.LoadNote ?? "", "a note for the page");
        Assert.True(File.Exists(path) && !File.Exists(path + ".broken"), "the held file is left alone");
        Assert.Equal("never", WindowSettings.Load(path).Internet, "read again once it is free");
        Assert.True(WindowSettings.Load(path).LoadNote == null, "no note when it was read");
        s.Save(path + ".saved");
        Assert.False(File.ReadAllText(path + ".saved").Contains("loadNote", StringComparison.OrdinalIgnoreCase), "the note is never saved");
        File.WriteAllText(path, "{ not json");
        Assert.Contains("damaged", WindowSettings.Load(path).LoadNote ?? "", "a damaged file has a note too");
        var logDir = Temp.Dir("errlog");
        var log = global::Concord.Desktop.Program.WriteErrorLog(new InvalidOperationException("boom at start"), logDir);
        Assert.Equal(Path.Combine(logDir, "desktop-error.log"), log, "Main's error goes to desktop-error.log");
        Assert.Contains("boom at start", File.ReadAllText(log!), "with its message");
        Assert.Contains(Path.Combine("Concord", "gui", "settings.json"), WindowSettings.DefaultPath, "%LOCALAPPDATA%\\Concord\\gui\\settings.json");
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Test]
    public static void TokensOnceForOneCommandLine()
    {
        var clock = new Clock();
        var t = new WriteTokens(clock);
        string[] clean = ["saves", "clean", "Save 12"];
        var a = t.Issue(clean);
        Assert.True(t.Consume(a, clean), "first use");
        Assert.False(t.Consume(a, clean), "second use");
        var b = t.Issue(clean);
        Assert.False(t.Consume(b, ["saves", "clean", "Save 13"]), "other arguments");
        Assert.False(t.Consume(b, clean), "a wrong try burns the token");
        var c = t.Issue(clean);
        clock.Now += WriteTokens.Life + TimeSpan.FromSeconds(1);
        Assert.False(t.Consume(c, clean), "expired");
        Assert.False(t.Consume(null, clean), "none");
        Assert.False(t.Consume("00", clean), "made up");
    }

    [Test]
    public static void DropsFirstItemAndShortcuts()
    {
        var d = new Drops();
        var dir = Temp.Dir("drop");
        var got = d.Take([dir, @"C:\b", @"C:\c"])!;
        Assert.Equal(3, got.Count, "count");
        Assert.Equal(dir, d.Claim(got.DropId), "the first is used");
        Assert.Equal("drop-gone", Assert.Throws<BridgeError>(() => d.Claim(got.DropId), "twice").Code, "a drop is claimed once");
        Assert.Equal(null, d.Take([]), "nothing dropped");
        var lnk = Path.Combine(Temp.Dir("lnk"), "MO2.lnk");
        using (var p = Process.Start(new ProcessStartInfo("powershell.exe")
               {
                   ArgumentList = { "-NoProfile", "-Command", $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{lnk}'); $s.TargetPath='{dir}'; $s.Save()" },
                   UseShellExecute = false, CreateNoWindow = true,
               })!) p.WaitForExit();
        Assert.True(File.Exists(lnk), "shortcut made");
        var s = d.Take([lnk])!;
        Assert.True(s.Shortcut, "shortcut noticed");
        Assert.Equal(dir.TrimEnd('\\'), d.Claim(s.DropId).TrimEnd('\\'), "resolved to its target");
        var bad = Path.Combine(Temp.Dir("lnk"), "broken.lnk");
        File.WriteAllText(bad, "not a shortcut");
        var b = d.Take([bad])!;
        Assert.Equal(bad, d.Claim(b.DropId), "an unreadable shortcut stays the .lnk (checked as not-a-folder)");
    }

    /// <summary>0.2.1: another program holds the .lnk open (a sharing violation, an IOException): the drop is a shortcut that
    /// did not resolve, never an error nobody catches.</summary>
    [Test]
    public static void ALockedShortcutIsABrokenOne()
    {
        var lnk = Path.Combine(Temp.Dir("lnk"), "locked.lnk");
        File.WriteAllText(lnk, "held by another program");
        using var held = new FileStream(lnk, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var d = new Drops();
        var got = d.Take([lnk])!;
        Assert.True(got.Shortcut && got.ShortcutBroken, "a shortcut that did not resolve");
        Assert.Equal(lnk, d.Claim(got.DropId), "it stays the .lnk");
    }

    [Test]
    public static void LinkAllowList()
    {
        foreach (var ok in new[] { "https://www.nexusmods.com/skyrimspecialedition/mods/204041", "https://github.com/Dopem00", "https://loot.github.io/", "https://dotnet.microsoft.com/download/dotnet/10.0", "https://nexusmods.com/x" })
            Assert.True(Links.IsAllowed(ok, out _), ok);
        foreach (var bad in new[] { "http://www.nexusmods.com/", "https://evil.com/", "https://github.com.evil.com/", "https://user@github.com/", "https://github.com:8443/", "file:///C:/Windows", "javascript:alert(1)", "", null })
            Assert.False(Links.IsAllowed(bad, out _), bad ?? "null");
    }

    /// <summary>Every page a symptom's rule names as its source opens (rules/symptoms.json).</summary>
    [Test]
    public static void Every_source_of_the_symptoms_opens()
    {
        var table = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(CommandLineTests.Repo()!, "rules", "symptoms.json")))!;
        var links = table["symptoms"]!.AsArray().SelectMany(s => s!["rules"]!.AsArray())
            .SelectMany(r => System.Text.RegularExpressions.Regex.Matches(r!["source"]!.GetValue<string>(), @"https?://[^\s,)]+")).Select(m => m.Value).Distinct().ToList();
        Assert.True(links.Count > 50, $"the links: {links.Count}");
        foreach (var link in links) Assert.True(Links.IsAllowed(link, out _), link);
    }

    /// <summary>Every download page Concord itself names opens (audit020: the setup checklist's SKSE link and the tools
    /// list's ffmpeg / 7-Zip pages were refused with "the window opens only Nexus, GitHub, ...").</summary>
    [Test]
    public static void ConcordsOwnLinksOpen()
    {
        foreach (var t in Concord.Core.Setup.ToolFinder.Known.Where(t => t.Page.Length > 0))
            Assert.True(Links.IsAllowed(t.Page, out _), t.Name + ": " + t.Page);
        foreach (var ok in new[] { "https://skse.silverlock.org", "https://dotnet.microsoft.com/download/dotnet/10.0", "https://loot.github.io" })
            Assert.True(Links.IsAllowed(ok, out _), ok);
        Assert.False(Links.IsAllowed("https://evil.ffmpeg.org.example/", out _), "look-alike host");
    }

    [Test]
    public static void EmbeddedSiteServesOnlyItsFiles()
    {
        var index = EmbeddedSite.Find("https://app.concord.local/index.html");
        Assert.True(index != null && index.Value.ContentType.StartsWith("text/html"), "index.html");
        Assert.True(EmbeddedSite.Find("https://app.concord.local/") != null, "/ is index.html");
        Assert.True(EmbeddedSite.Find("https://app.concord.local/js/bridge.js?x=1") != null, "a script, query ignored");
        Assert.True(EmbeddedSite.Find("https://app.concord.local/../Concord.Desktop.dll") == null, "no way out");
        Assert.True(EmbeddedSite.Find("https://other.local/index.html") == null, "another origin");
        Assert.True(EmbeddedSite.Find("https://app.concord.local/none.html") == null, "404");
        var h = EmbeddedSite.Headers("text/html");
        Assert.Contains("connect-src 'none'", h, "no network from the page");
        Assert.Contains("script-src 'self'", h, "own scripts only");
        Assert.False(h.Contains("unsafe-inline") || h.Contains("unsafe-eval"), "no inline script, no eval");
        // the page itself: no inline script or style, nothing remote (the CSP would block it; this keeps it honest)
        using var r = new StreamReader(index!.Value.Body);
        var html = r.ReadToEnd();
        Assert.False(html.Contains("<script>") || html.Contains("style=") || html.Contains("http://") || html.Contains(" onclick"), "no inline code in index.html");
    }

    /// <summary>MVP_PLAN test 16 (Grok p338 note 4): nothing the window serves says "planned", and the Your tools texts
    /// name no M-number.</summary>
    [Test]
    public static void NoPlannedInTheServedPage()
    {
        var asm = typeof(EmbeddedSite).Assembly;
        var names = asm.GetManifestResourceNames().Where(n => n.Replace('\\', '/').StartsWith("web/", StringComparison.Ordinal) &&
            Path.GetExtension(n) is ".html" or ".js" or ".json" or ".css").ToList();
        Assert.True(names.Count > 20, "the page's files are embedded: " + names.Count);
        foreach (var n in names)
        {
            using var r = new StreamReader(asm.GetManifestResourceStream(n)!);
            Assert.False(Regex.IsMatch(r.ReadToEnd(), @"\bplanned\b", RegexOptions.IgnoreCase), n + " says planned");
        }
        var tools = EmbeddedSite.Find("https://app.concord.local/js/pages/tools/tools.json");
        Assert.True(tools != null, "tools.json is served");
        using var tr = new StreamReader(tools!.Value.Body);
        foreach (var t in System.Text.Json.Nodes.JsonNode.Parse(tr.ReadToEnd())!["tools"]!.AsArray())
            foreach (var field in new[] { "name", "what", "why" })
                Assert.False(Regex.IsMatch(t![field]?.GetValue<string>() ?? "", @"\bM[0-9]{1,2}\b"), $"{t["id"]}.{field} names an M-number");
    }

    /// <summary>Lane 021_rc_verify (22 Dec 2026): the page ships inside ConcordDesktop.exe, so no file it serves names the
    /// folders it was built in (tips-data.js's header named the generator's build folder).</summary>
    [Test]
    public static void NoBuildFoldersInTheServedPage()
    {
        var asm = typeof(EmbeddedSite).Assembly;
        var names = asm.GetManifestResourceNames().Where(n => n.Replace('\\', '/').StartsWith("web/", StringComparison.Ordinal)).ToList();
        Assert.True(names.Count > 20, "the page's files are embedded: " + names.Count);
        foreach (var n in names)
        {
            using var r = new StreamReader(asm.GetManifestResourceStream(n)!);
            var text = r.ReadToEnd();
            var m = Regex.Match(text, @"[A-Z]:[\\/]+Modding\b", RegexOptions.IgnoreCase);
            Assert.False(m.Success, $"{n} names a build folder: {m.Value}");
            // who built it: the words come from the environment, none stands here
            Assert.False(PrivateNames.Words().Any(w => PrivateNames.In(text, w)), $"{n} holds a private name");
        }
    }

    [Test]
    public static void SelectedProfileReadByConcordsOwnCode()
    {
        // Qt writes a non-ASCII profile as @ByteArray with \xHH bytes; the window must read what Concord reads (MVP 5a)
        var inst = Fake.Instance();
        File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), "[General]\ngamePath=@ByteArray(C:\\\\Game)\nselected_profile=@ByteArray(Hauptspiel \\xc3\\xa4)\n");
        var window = new Mo2Ini(AppContext.BaseDirectory).SelectedProfile(inst);
        var concord = new Concord.Core.Mo2.Instance(inst).SelectedProfile;
        Assert.Equal(concord, window, "the window's reading = Concord's");
        Assert.Equal("Hauptspiel ä", window, "decoded");
        File.WriteAllText(Path.Combine(inst, "ModOrganizer.ini"), "[General]\nselected_profile=Main\n");
        Assert.Equal("Main", new Mo2Ini(AppContext.BaseDirectory).SelectedProfile(inst), "plain name");
        Assert.Equal("not-mo2", Assert.Throws<BridgeError>(() => new Mo2Ini(AppContext.BaseDirectory).SelectedProfile(Temp.Dir("empty")), "no ini").Code, "no ModOrganizer.ini");
    }
}
