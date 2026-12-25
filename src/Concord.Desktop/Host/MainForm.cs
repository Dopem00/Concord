using System.Diagnostics;
using System.Runtime.InteropServices;
using Concord.Desktop.Bridge;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Concord.Desktop.Host;

/// <summary>The window: one WebView2 that shows the embedded web UI, the bridge behind it, and the native pieces the page
/// cannot do itself (drops, pickers, the browser, Explorer). DESIGN 8: WebView2 user data in
/// %LOCALAPPDATA%\Concord\WebView2 (the exe may sit in a read-only or MO2 folder); navigation outside the app's own
/// origin cancelled; allowed links in the default browser; no new windows, downloads or permissions; DevTools and the
/// context menu only in a Debug build. Window polish (21 Dec, user): Concord's icon (title bar, taskbar, Alt+Tab), the
/// dark title bar, a start splash until the page has drawn, and the size and place kept between runs (WindowPlace).</summary>
public sealed class MainForm : Form, IHostUi
{
    private WebView2 _web = NewWeb();
    private readonly BridgeHost _bridge;
    private readonly PageQueue _toPage;
    private readonly OneDialog _dialogs;
    /// <summary>CONCORD_DESKTOP_SELFTEST=FILE: an unseen window that loads the page and closes after the page's first
    /// hello, writing "ok" and the reply to FILE (or "timeout"). Proves WebView2 start, the embedded page under its CSP
    /// and one bridge round trip without anyone at the screen (READY.txt, test run).</summary>
    private readonly string? _selfTest = Environment.GetEnvironmentVariable("CONCORD_DESKTOP_SELFTEST") is { Length: > 0 } st ? st : null;

    private Splash? _splash;
    /// <summary>Watches over the page and helps it when it hears nothing any more (PageGuard); not in the self-test.</summary>
    private readonly PageGuard _guard;
    private readonly System.Windows.Forms.Timer _guardTick = new() { Interval = PageGuard.TickMs };

    private static WebView2 NewWeb() => new() { Dock = DockStyle.Fill, AllowExternalDrop = false, DefaultBackgroundColor = Color.FromArgb(9, 16, 33) };

    protected override bool ShowWithoutActivation => _selfTest != null;

    public MainForm(string concordExe, OpenRequest? open = null)
    {
        _toPage = new PageQueue(WakePage, json => _web.CoreWebView2?.PostWebMessageAsJson(json));
        _dialogs = new OneDialog(show => BeginInvoke(show));
        _guard = new PageGuard(() => Environment.TickCount64, AskWeb, WakeWeb, RenewWeb, line => Program.WriteLogLine(line));
        _guardTick.Tick += (_, _) => _guard.Tick();
        Text = "Concord";
        Icon = AppIcon();
        MinimumSize = WindowPlace.Smallest;
        Size = WindowPlace.FirstSize;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(9, 16, 33);
        // route B (Grok round 3): the form takes drops; WebView2 does not, so Windows' FileDrop gives the real paths
        AllowDrop = true;
        DragEnter += OnDragEnter;
        DragOver += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragLeave += (_, _) => _bridge?.DragLeave();
        DragDrop += OnDragDrop;
        Controls.Add(_web);
        if (_selfTest == null)
        {
            _splash = new Splash(Resource("web/img/concord-mark.png") is { } png ? new Bitmap(Image.FromStream(png)) : null);
            Controls.Add(_splash);
            _splash.BringToFront();
        }
        _bridge = new BridgeHost(new BridgeOptions { ConcordExe = concordExe, AppVersion = Application.ProductVersion.Split('+')[0], Open = open }, this);
        if (_selfTest != null)
        {
            Opacity = 0;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            var limit = new System.Windows.Forms.Timer { Interval = 60_000 };
            limit.Tick += (_, _) => { limit.Stop(); File.WriteAllText(_selfTest, "timeout\n"); Close(); };
            limit.Start();
        }
        Load += async (_, _) => await InitWebAsync();
        FormClosing += (_, _) => { _guardTick.Dispose(); KeepPlace(); _bridge.Dispose(); };
    }

    /// <summary>Concord.ico (16 to 256 px, tools/desktop_icon.py), the same file as the exe's own icon.</summary>
    private static Icon? AppIcon() => Resource("Concord.ico") is { } s ? new Icon(s) : null;

    private static MemoryStream? Resource(string name)
    {
        using var s = typeof(MainForm).Assembly.GetManifestResourceStream(name);
        if (s == null) return null;
        var m = new MemoryStream();
        s.CopyTo(m);
        m.Position = 0;
        return m;
    }

    // ---- the window's place (WindowPlace) ----

    protected override void OnLoad(EventArgs e)
    {
        if (_selfTest == null) Place();
        base.OnLoad(e);
    }

    /// <summary>The saved place when a screen still shows it, else the first-open size centred on the screen the mouse is
    /// on; the smallest size at that screen's scale.</summary>
    private void Place()
    {
        var saved = WindowPlace.Load();
        var areas = Screen.AllScreens.Select(sc => sc.WorkingArea).ToList();
        var bounds = saved?.OnScreen(areas);
        var screen = bounds is { } b ? Screen.FromRectangle(b) : Screen.FromPoint(Cursor.Position);
        // the scale of the screen the window opens on, not of the one it was created on (Grok p346, 3: two monitors at
        // different scales gave the first open the primary's size); a saved size made at another scale is rescaled
        var dpi = ScreenDpi(screen) ?? DeviceDpi;
        if (bounds != null && saved!.Dpi > 0 && saved.Dpi != dpi) bounds = saved.At(dpi).OnScreen(areas) ?? bounds;
        var scale = dpi / 96.0;
        MinimumSize = WindowPlace.MinimumFor(screen.WorkingArea, scale);
        Bounds = bounds ?? WindowPlace.First(screen.WorkingArea, scale);
        if (bounds != null && saved!.Maximized) WindowState = FormWindowState.Maximized;
        _maximized = WindowState == FormWindowState.Maximized;
    }

    /// <summary>Whether the window was maximised before it was minimised: a maximised window closed from the taskbar while
    /// minimised reopened not maximised (Grok p346, 3).</summary>
    private bool _maximized;

    protected override void OnResize(EventArgs e)
    {
        if (WindowState != FormWindowState.Minimized) _maximized = WindowState == FormWindowState.Maximized;
        base.OnResize(e);
    }

    /// <summary>On close: the normal bounds (also of a maximised or minimised window), whether it was maximised (before a
    /// minimise too) and the screen scale they were measured at.</summary>
    private void KeepPlace()
    {
        if (_selfTest != null || _bridge.Removed) return;
        var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (r.Width <= 0 || r.Height <= 0) return;
        var maximized = WindowState == FormWindowState.Maximized || WindowState == FormWindowState.Minimized && _maximized;
        try { new WindowPlace(r.X, r.Y, r.Width, r.Height, maximized, ScreenDpi(Screen.FromRectangle(r)) ?? DeviceDpi).Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next open is centred again */ }
    }

    /// <summary>A screen's effective DPI (Windows 8.1+), or null when Windows does not say.</summary>
    private static int? ScreenDpi(Screen screen)
    {
        try
        {
            var b = screen.Bounds;
            var mon = MonitorFromPoint(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2), 2 /* MONITOR_DEFAULTTONEAREST */);
            return GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out var x, out _) == 0 && x > 0 ? (int)x : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    // ---- the title bar: dark, or light with the light look ----

    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE: 20 from Windows 10 20H1 on, 19 on the builds before it.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        TitleBar();
        _handle = Handle;
        _toPage.Renew();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _handle = 0;
        base.OnHandleDestroyed(e);
    }

    private int _titleDark = -1;

    private void TitleBar()
    {
        var on = _bridge?.Settings.LightTheme == true ? 0 : 1;
        if (on == _titleDark || !IsHandleCreated) return;
        _titleDark = on;
        if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
            _ = DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>The page has drawn its own splash (or failed to load): the native one goes.</summary>
    private void EndSplash()
    {
        if (_splash == null) return;
        Controls.Remove(_splash);
        _splash.Dispose();
        _splash = null;
    }

    private static string UserDataFolder =>
        Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Concord", "WebView2");

    /// <summary>What Microsoft documents to keep WebView2 quiet: crash dumps are not sent (they stay in the user data
    /// folder). SmartScreen goes off in InitWebAsync. No browser flags: Microsoft says not to use them in a finished app.</summary>
    internal static CoreWebView2EnvironmentOptions WebOptions() => new() { IsCustomCrashReportingEnabled = true };

    /// <summary>Half a second apart: about ten seconds before the window gives up.</summary>
    private const int WebTries = 20;

    private async Task InitWebAsync()
    {
        try
        {
            string? first = null;
            for (var tries = 1; ; tries++)
            {
                try { await StartWebAsync(_web, ""); break; }
                // the WebView2 of a window that closed a moment ago still ends, and until then no new one starts
                catch (Exception e) when (e is COMException or InvalidOperationException && tries < WebTries)
                {
                    if (first != e.Message) Program.WriteLogLine("WebView2 did not start, tried again: " + (first = e.Message).ReplaceLineEndings(" "));
                    if (_splash != null) _splash.Waiting = "Microsoft Edge WebView2, which is still busy with a Concord window that closed";
                    await Task.Delay(500);
                    if (IsDisposed) return;
                    var old = _web;
                    _web = NewWeb();
                    Controls.Add(_web);
                    Controls.Remove(old);
                    old.Dispose();
                    _splash?.BringToFront();
                }
            }
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            if (IsDisposed) return;
            Program.WriteLogLine("WebView2 did not start: " + e.Message.ReplaceLineEndings(" "));
            EndSplash();
            TaskDialog.ShowDialog(this, new TaskDialogPage
            {
                Caption = "Concord Desktop", Heading = "The window could not start Microsoft Edge WebView2", Text = e.Message,
                Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.Close },
            });
            Close();
            return;
        }
        if (_selfTest == null && !IsDisposed) _guardTick.Start();
    }

    /// <summary>Starts WebView2 in this control and shows the page, at the place "#..." names.</summary>
    private async Task StartWebAsync(WebView2 web, string place)
    {
        var env = await CoreWebView2Environment.CreateAsync(null, UserDataFolder, WebOptions());
        if (IsDisposed || web != _web) return;
        await web.EnsureCoreWebView2Async(env);
        // closed, or renewed once more, while it started
        if (IsDisposed || web != _web) return;
        var core = web.CoreWebView2;
#if DEBUG
        const bool dev = true;
#else
        const bool dev = false;
#endif
        core.Settings.AreDevToolsEnabled = dev;
        core.Settings.AreDefaultContextMenusEnabled = dev;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsWebMessageEnabled = true;
        // SmartScreen would ask Microsoft about pages: only Concord's own embedded page is ever shown here
        try { core.Settings.IsReputationCheckingRequired = false; }
        catch (Exception e) when (e is NotImplementedException or InvalidCastException or COMException) { /* an older WebView2 without this setting */ }

        core.AddWebResourceRequestedFilter(EmbeddedSite.Origin + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            e.Response = EmbeddedSite.Find(e.Request.Uri) is { } f
                ? env.CreateWebResourceResponse(f.Body, 200, "OK", EmbeddedSite.Headers(f.ContentType))
                : env.CreateWebResourceResponse(null, 404, "Not Found", EmbeddedSite.Headers("text/plain"));
        };
        core.NavigationStarting += (_, e) => Guard(e.Uri, () => e.Cancel = true);
        core.FrameNavigationStarting += (_, e) => Guard(e.Uri, () => e.Cancel = true);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (Links.IsAllowed(e.Uri, out var u)) OpenExternal(u!);
        };
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.WebMessageReceived += (_, e) => OnWebMessage(web, e);
        core.NavigationCompleted += (_, _) => EndSplash();
        if (_splash != null) _splash.Waiting = "the window's page to load";
        core.Navigate(EmbeddedSite.Origin + "/index.html" + place);
    }

    // ---- a page that hears nothing any more (PageGuard) ----

    /// <summary>A question WebView2's browser process answers by itself, also while the page's script computes. The answer comes
    /// through the same queue as everything the page says.</summary>
    private async void AskWeb(Action answered)
    {
        try
        {
            if (_web.CoreWebView2 is not { } core) return;
            await core.CallDevToolsProtocolMethodAsync("Browser.getVersion", "{}");
            answered();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException) { /* no answer */ }
    }

    private const nint MessageOnly = -3;
    /// <summary>What Chromium posts to its own message window to say "there is work".</summary>
    private const int HaveWork = 0x401;

    /// <summary>Says it again to the message windows of this thread: with the first one lost, WebView2 never looks.</summary>
    private static void WakeWeb()
    {
        var mine = GetCurrentThreadId();
        var name = new char[64];
        for (nint w = 0; (w = FindWindowExW(MessageOnly, w, null, null)) != 0;)
        {
            if (GetWindowThreadProcessId(w, 0) != mine) continue;
            var n = GetClassNameW(w, name, name.Length);
            if (new string(name, 0, n).StartsWith("Chrome_MessageWindow", StringComparison.Ordinal)) PostMessageW(w, HaveWork, 0, 0);
        }
    }

    /// <summary>A new WebView2 on the same page in the place of the old one. The checks run on in the bridge; the new page gets
    /// them with its hello (BridgeHost.KeepJob).</summary>
    private async void RenewWeb()
    {
        try
        {
            var old = _web;
            var place = old.Source is { } at ? at.Fragment : "";
            var focus = old.ContainsFocus;
            var web = _web = NewWeb();
            Controls.Add(web);
            Controls.Remove(old);
            old.Dispose();
            _splash?.BringToFront();
            await StartWebAsync(web, place);
            if (focus && web == _web && !IsDisposed) web.Focus();
        }
        catch (Exception e) { if (!IsDisposed) Program.WriteLogLine("the new page could not start: " + e.Message.ReplaceLineEndings(" ")); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowExW(nint parent, nint after, string? type, string? title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, nint process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, [Out] char[] name, int size);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>Navigation outside the app is cancelled; an allowed link goes to the default browser instead.</summary>
    private void Guard(string uri, Action cancel)
    {
        if (uri.StartsWith(EmbeddedSite.Origin + "/", StringComparison.OrdinalIgnoreCase) || uri == "about:blank") return;
        cancel();
        if (Links.IsAllowed(uri, out var u)) OpenExternal(u!);
    }

    private async void OnWebMessage(WebView2 web, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // a page that was replaced says nothing any more
        if (web != _web) return;
        _guard.Heard();
        // only the app's own page may talk to the bridge (a frame or a navigated page never can: both are blocked anyway)
        if (!e.Source.StartsWith(EmbeddedSite.Origin + "/", StringComparison.OrdinalIgnoreCase)) return;
        string json;
        try { json = e.WebMessageAsJson; } catch (ArgumentException) { return; }
        var reply = await _bridge.HandleAsync(json);
        TitleBar();
        // the new page counts its questions from 1 again: an answer to the page before would be taken for its own
        if (web != _web) return;
        Post(reply);
        if (_selfTest != null && json.Contains("\"hello\"", StringComparison.Ordinal))
        {
            File.WriteAllText(_selfTest, "ok\n" + reply + "\n");
            CloseWindow();   // behind the reply
        }
    }

    // ---- drops (route B) ----

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
        {
            e.Effect = DragDropEffects.Copy;
            _bridge.DragEnter(paths.Length);
        }
        else e.Effect = DragDropEffects.None;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] paths) { _bridge.DragLeave(); return; }
        // page pixels: the WebView's client pixels over its DPI scale and zoom
        var pt = _web.PointToClient(new Point(e.X, e.Y));
        var scale = _web.DeviceDpi / 96.0 * _web.ZoomFactor;
        _bridge.Drop(paths, Math.Round(pt.X / scale), Math.Round(pt.Y / scale));
    }

    /// <summary>A second start asked for this window (OneWindow; any thread): out of the taskbar if it was minimised, to the
    /// front, and the page shows what was asked for.</summary>
    public void Open(OpenRequest request)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(() => Open(request)); } catch (InvalidOperationException) { } return; }
        if (WindowState == FormWindowState.Minimized) WindowState = _maximized ? FormWindowState.Maximized : FormWindowState.Normal;
        Activate();
        _bridge.Open(request);
    }

    // ---- IHostUi ----

    public void Post(string json)
    {
        if (IsDisposed) return;
        _toPage.Add(json);
    }

    /// <summary>The wake-up of <see cref="PageQueue"/>. A message of our own and not BeginInvoke: WinForms works off everything
    /// that was BeginInvoked in one go, so slices that ask for the next one that way never let WebView2's messages through, and
    /// it does not say when Windows refuses the message.</summary>
    private const int WmToPage = 0x8000 + 22;

    private volatile nint _handle;

    // no window (yet): nothing to wake, OnHandleCreated asks
    private bool WakePage() => _handle is var h && (h == 0 || PostMessageW(h, WmToPage, 0, 0));

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmToPage) { _toPage.Drain(); return; }
        base.WndProc(ref m);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint window, int message, nint w, nint l);

    public Task<string?> PickFolderAsync(string title) => _dialogs.Show(() =>
    {
        using var d = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true, ShowNewFolderButton = false };
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    });

    public Task<string?> PickFileAsync(string title, string fileName) => _dialogs.Show(() =>
    {
        using var d = new OpenFileDialog { Title = title, Filter = $"{fileName}|{fileName}", CheckFileExists = true, DereferenceLinks = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });

    public void OpenExternal(Uri url) => Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();

    public void CloseWindow() => BeginInvoke(Close);

    public void OpenPath(string fullPath, bool folder)
    {
        if (folder)
        {
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(fullPath);
            Process.Start(psi)?.Dispose();
        }
        else Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true })?.Dispose();
    }
}
