using System.Drawing.Drawing2D;

namespace Concord.Desktop.Host;

/// <summary>The start splash over the window until the page has drawn: Concord's mark, "Starting Concord...", a moving
/// bar and, after WaitHint, what it is waiting for (Microsoft Edge WebView2 starts first; its first start after an update
/// takes longest). The page's own splash (index.html) looks the same and takes over from it, so the hand-over does not
/// show.</summary>
public sealed class Splash : Control
{
    /// <summary>After this long the splash says what it waits for instead of looking stuck.</summary>
    public static readonly TimeSpan WaitHint = TimeSpan.FromSeconds(10);

    private static readonly Color Back = Color.FromArgb(11, 18, 34);
    private static readonly Color Text1 = Color.FromArgb(244, 246, 250);
    private static readonly Color Muted = Color.FromArgb(169, 182, 207);
    private static readonly Color Track = Color.FromArgb(10, 17, 33);
    private static readonly Color Line = Color.FromArgb(42, 58, 94);
    private static readonly Color Teal = Color.FromArgb(56, 205, 190);

    private readonly Image? _mark;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 40 };
    private readonly DateTime _since = DateTime.UtcNow;
    private string _waiting = "Microsoft Edge WebView2 to start (its first start after an update can take up to a minute)";

    public Splash(Image? mark)
    {
        _mark = mark;
        Dock = DockStyle.Fill;
        BackColor = Back;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.Animation;
        AccessibleName = "Starting Concord";
        _tick.Tick += (_, _) => Invalidate();
        _tick.Start();
    }

    /// <summary>What the window waits for now (shown after WaitHint).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Waiting { get => _waiting; set { _waiting = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var s = DeviceDpi / 96f;
        float mark = 96 * s, gap = 18 * s, barW = 220 * s, barH = 6 * s;
        using var title = new Font("Segoe UI Semibold", 15f, FontStyle.Regular);
        using var small = new Font("Segoe UI", 9.75f, FontStyle.Regular);
        var titleH = g.MeasureString("Starting Concord...", title).Height;
        var elapsed = DateTime.UtcNow - _since;
        var hint = elapsed >= WaitHint ? $"Still starting: waiting for {_waiting}." : "";
        var hintBox = new SizeF(Math.Min(560 * s, Width - 40 * s), 60 * s);
        var total = mark + gap + titleH + gap + barH + (hint.Length > 0 ? gap + hintBox.Height : 0);
        var y = Math.Max(10 * s, (Height - total) / 2);
        var cx = Width / 2f;

        if (_mark != null)
        {
            using var clip = Rounded(new RectangleF(cx - mark / 2, y, mark, mark), 18 * s);
            g.SetClip(clip);
            g.DrawImage(_mark, cx - mark / 2, y, mark, mark);
            g.ResetClip();
        }
        y += mark + gap;
        using (var b = new SolidBrush(Text1))
        using (var center = new StringFormat { Alignment = StringAlignment.Center })
            g.DrawString("Starting Concord...", title, b, new RectangleF(0, y, Width, titleH + 4), center);
        y += titleH + gap;

        // the moving bar (an indeterminate one: the window cannot know how long WebView2 takes)
        var bar = new RectangleF(cx - barW / 2, y, barW, barH);
        using (var track = Rounded(bar, barH / 2))
        using (var tb = new SolidBrush(Track))
        using (var pen = new Pen(Line, 1))
        {
            g.FillPath(tb, track);
            g.DrawPath(pen, track);
            g.SetClip(track);
            var t = (float)(elapsed.TotalSeconds % 1.6 / 1.6);
            var w = barW * 0.35f;
            using var fill = Rounded(new RectangleF(bar.X - w + (barW + w) * t, y, w, barH), barH / 2);
            using var teal = new SolidBrush(Teal);
            g.FillPath(teal, fill);
            g.ResetClip();
        }
        y += barH + gap;

        if (hint.Length > 0)
        {
            using var mb = new SolidBrush(Muted);
            using var center = new StringFormat { Alignment = StringAlignment.Center };
            g.DrawString(hint, small, mb, new RectangleF(cx - hintBox.Width / 2, y, hintBox.Width, hintBox.Height), center);
        }
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tick.Dispose(); _mark?.Dispose(); }
        base.Dispose(disposing);
    }
}
