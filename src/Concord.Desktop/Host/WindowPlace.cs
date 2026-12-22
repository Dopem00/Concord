using System.Text.Json;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Host;

/// <summary>Where the window opens: %LOCALAPPDATA%\Concord\gui\window.json keeps its last normal bounds (screen pixels)
/// and whether it was maximised. The first open (or a saved place no screen shows any more) is FirstSize at the screen's
/// scale, never more than Share of the work area, centred. A file of its own, not settings.json: the bridge rewrites that
/// one from the page, this one is written only when the window closes.</summary>
public sealed record WindowPlace(int X, int Y, int Width, int Height, bool Maximized, int Dpi = 0)
{
    /// <summary>The first-open size in 96-dpi pixels: the wizard's widest steps (1180 px of content) and its Get ready list
    /// without the step bar or the Back/Next row leaving the window on a 1080p screen.</summary>
    public static readonly Size FirstSize = new(1280, 940);
    /// <summary>The smallest size in 96-dpi pixels: every page still has its step bar, a scrolled middle and Back/Next.</summary>
    public static readonly Size Smallest = new(900, 600);
    /// <summary>The part of the work area the first open may take.</summary>
    public const double Share = 0.94;
    /// <summary>How much of a saved window must still be on a screen to open it there (a monitor unplugged since).</summary>
    public const int Visible = 160;

    public static string DefaultPath => Path.Combine(WindowSettings.Folder, "window.json");

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>Not saved: window.json keeps x, y, width, height, maximized and dpi only (the computed Rectangle was written
    /// beside them with its location, size, edges and isEmpty; no-AI test 21 Dec finding 26, Grok p346).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Rectangle Bounds => new(X, Y, Width, Height);

    /// <summary>The saved size at another screen scale (Dpi: the scale it was saved at, 0 = not known, kept as it is): the
    /// window keeps its size against the page when the scaling setting or the monitor changed since (Grok p346, 3). The
    /// top-left corner stays where it was.</summary>
    public WindowPlace At(int dpi)
    {
        if (Dpi <= 0 || dpi <= 0 || dpi == Dpi) return this;
        var f = dpi / (double)Dpi;
        return this with { Width = (int)Math.Round(Width * f), Height = (int)Math.Round(Height * f), Dpi = dpi };
    }

    /// <summary>The saved place, or null (none, unreadable, or nonsense sizes).</summary>
    public static WindowPlace? Load(string? path = null)
    {
        try
        {
            var p = JsonSerializer.Deserialize<WindowPlace>(File.ReadAllText(path ?? DefaultPath), Options);
            return p is { Width: > 0 and < 100_000, Height: > 0 and < 100_000 } ? p : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    public void Save(string? path = null) => FileUtil.WriteAtomic(path ?? DefaultPath, JsonSerializer.Serialize(this, Options));

    /// <summary>size (96-dpi pixels) at a screen's scale.</summary>
    public static Size Scaled(Size size, double scale) => new((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));

    /// <summary>The smallest size at this scale, never wider or taller than the work area.</summary>
    public static Size MinimumFor(Rectangle workArea, double scale)
    {
        var m = Scaled(Smallest, scale);
        return new(Math.Min(m.Width, workArea.Width), Math.Min(m.Height, workArea.Height));
    }

    /// <summary>The first open on a work area at a scale: FirstSize scaled, at most Share of the work area, at least the
    /// smallest size, centred.</summary>
    public static Rectangle First(Rectangle workArea, double scale)
    {
        var want = Scaled(FirstSize, scale);
        var min = MinimumFor(workArea, scale);
        var w = Math.Max(min.Width, Math.Min(want.Width, (int)(workArea.Width * Share)));
        var h = Math.Max(min.Height, Math.Min(want.Height, (int)(workArea.Height * Share)));
        return new(workArea.Left + (workArea.Width - w) / 2, workArea.Top + (workArea.Height - h) / 2, w, h);
    }

    /// <summary>The saved bounds when at least Visible pixels wide and 24 high of its title bar row lie on one of the work
    /// areas (something to grab and drag), else null; a saved size larger than that work area is cut to it.</summary>
    public Rectangle? OnScreen(IEnumerable<Rectangle> workAreas)
    {
        foreach (var wa in workAreas)
        {
            var r = Bounds;
            r.Width = Math.Min(r.Width, wa.Width);
            r.Height = Math.Min(r.Height, wa.Height);
            var top = Rectangle.Intersect(new Rectangle(r.X, r.Y, r.Width, Math.Min(r.Height, 32)), wa);
            if (top.Width >= Math.Min(Visible, r.Width) && top.Height >= Math.Min(24, r.Height)) return r;
        }
        return null;
    }
}
