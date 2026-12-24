using Concord.Desktop.Host;

namespace Concord.Desktop.Tests;

/// <summary>The window's polish (21 Dec): where it opens (WindowPlace), its icon file and the page's scrolling rules.
/// The real window is checked by the e2e harness (scrolling on every page, first open, place kept, dark title bar).</summary>
public static class WindowTests
{
    private static readonly Rectangle Hd = new(0, 0, 1920, 1032);          // 1080p at 100 %, taskbar 48 px
    private static readonly Rectangle Laptop = new(0, 0, 2560, 1528);       // 2560 x 1600 at 150 %

    [Test]
    public static void FirstOpenFitsAndIsCentred()
    {
        var r = WindowPlace.First(Hd, 1.0);
        Assert.Equal(new Size(1280, 940), r.Size, "1080p at 100 %: the first-open size as it is");
        Assert.Equal(new Point((1920 - 1280) / 2, (1032 - 940) / 2), r.Location, "centred on the work area");
        var l = WindowPlace.First(Laptop, 1.5);
        Assert.Equal(new Size(1920, 1410), l.Size, "150 %: scaled");
        var small = WindowPlace.First(new Rectangle(0, 0, 1536, 824), 1.25);   // 1080p at 125 %
        Assert.Equal(new Size(1536 * 94 / 100, 824 * 94 / 100), small.Size, "never more than 94 % of the work area");
        Assert.True(small.Width >= 900 * 1.25 - 1 && small.Height <= 824, "and never below the smallest size that fits");
        var tiny = WindowPlace.First(new Rectangle(100, 50, 800, 500), 1.0);
        Assert.Equal(new Rectangle(100, 50, 800, 500), tiny, "a work area smaller than the smallest size: all of it");
    }

    [Test]
    public static void SmallestSizeScalesAndFits()
    {
        Assert.Equal(new Size(900, 600), WindowPlace.MinimumFor(Hd, 1.0), "100 %");
        Assert.Equal(new Size(1350, 900), WindowPlace.MinimumFor(Laptop, 1.5), "150 %");
        Assert.Equal(new Size(800, 500), WindowPlace.MinimumFor(new Rectangle(0, 0, 800, 500), 1.0), "never larger than the screen");
    }

    [Test]
    public static void SavedPlaceOnlyWhereAScreenShowsIt()
    {
        var screens = new[] { Hd, new Rectangle(1920, 0, 1920, 1032) };
        Assert.Equal(new Rectangle(2000, 40, 1000, 700), new WindowPlace(2000, 40, 1000, 700, false).OnScreen(screens), "on the second screen");
        Assert.Equal(null, new WindowPlace(5000, 40, 1000, 700, false).OnScreen(screens), "the screen it was on is gone");
        Assert.Equal(null, new WindowPlace(100, -600, 1000, 700, false).OnScreen(screens), "its title bar above every screen");
        Assert.Equal(null, new WindowPlace(1840, 1020, 1000, 700, false).OnScreen(screens), "only a corner left: no title bar to grab");
        Assert.Equal(new Rectangle(0, 0, 1920, 1032), new WindowPlace(0, 0, 3000, 2000, false).OnScreen(screens), "too large: cut to the screen");
    }

    [Test]
    public static void PlaceRoundTripsAndBadFilesAreIgnored()
    {
        var dir = Temp.Dir("place");
        var file = Path.Combine(dir, "gui", "window.json");
        Assert.Equal(null, WindowPlace.Load(file), "no file yet");
        new WindowPlace(10, 20, 1300, 900, true).Save(file);
        Assert.Equal(new WindowPlace(10, 20, 1300, 900, true), WindowPlace.Load(file), "saved and read back");
        File.WriteAllText(file, "{ not json");
        Assert.Equal(null, WindowPlace.Load(file), "a broken file: the first-open place");
        File.WriteAllText(file, """{"x":0,"y":0,"width":0,"height":-5,"maximized":false}""");
        Assert.Equal(null, WindowPlace.Load(file), "nonsense sizes");
    }

    [Test]
    public static void WebView2AsksMicrosoftForNothingItCanBeToldNotTo()
    {
        // 0.2.0 review, LATER 9: the documented settings only, no browser flags ("For production apps, do not use these flags")
        var o = MainForm.WebOptions();
        Assert.Equal(true, o.IsCustomCrashReportingEnabled, "crash dumps stay on this PC");
        Assert.True(string.IsNullOrEmpty(o.AdditionalBrowserArguments), "no browser flags");
        // the settings object exists only in a running WebView2: the window's start is read instead
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Path.Combine(d.FullName, "src", "Concord.Desktop", "Host", "MainForm.cs") is var f && File.Exists(f))
            {
                var code = File.ReadAllText(f);
                Assert.True(code.Contains("CreateAsync(null, UserDataFolder, WebOptions())"), "the window starts with these options");
                Assert.True(code.Contains("core.Settings.IsReputationCheckingRequired = false;"), "SmartScreen is off: the page is Concord's own");
                return;
            }
        throw new AssertException("MainForm.cs not found above the test program");
    }

    [Test]
    public static void IconHasEverySize()
    {
        using var s = typeof(MainForm).Assembly.GetManifestResourceStream("Concord.ico");
        Assert.True(s != null, "Concord.ico is inside the exe");
        var head = new byte[6];
        s!.ReadExactly(head);
        var count = BitConverter.ToUInt16(head, 4);
        var sizes = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var e = new byte[16];
            s.ReadExactly(e);
            sizes.Add(e[0] == 0 ? 256 : e[0]);
        }
        Assert.Equal("16 20 24 32 40 48 64 256", string.Join(" ", sizes), "the icon's sizes");
        s.Position = 0;
        using var icon = new Icon(s, 16, 16);
        Assert.Equal(16, icon.Width, "Windows reads the 16 px frame");
    }

    [Test]
    public static void PagesScrollAndWizardKeepsItsButtons()
    {
        // the page's own rules (the e2e harness checks them in the real window at the smallest size and at 1080p)
        var css = Site("css/desktop.css");
        Assert.Contains("body:not(:has(.app)) { overflow-y: auto; }", css, "pages without the sidebar scroll the window");
        Assert.Contains(".wizard > .steps, .wizard > .wiz-nav { position: sticky;", css, "the step bar and Back/Next stay in view");
        // the Back/Next row is marked by wizard.js frame() (Grok p346), not guessed as the wizard's last .row
        Assert.Contains("wiz-nav", Site("js/pages/wizard/wizard.js"), "frame() marks it");
        Assert.Contains("color-scheme: dark", css, "dark scrollbars");
        var html = Site("index.html");
        Assert.Contains("class=\"splash\"", html, "the page's start splash");
    }

    private static string Site(string path)
    {
        var f = EmbeddedSite.Find(EmbeddedSite.Origin + "/" + path) ?? throw new AssertException(path + " not embedded");
        using var r = new StreamReader(f.Body);
        return r.ReadToEnd();
    }
}
