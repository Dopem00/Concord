using System.Runtime.InteropServices;
using System.Text;

namespace Concord.Core.ReleaseKit;

/// <summary>One picture written: its file, size and how much of it is not background (a title that drew nothing shows as 0).</summary>
public sealed record ArtFile(string Path, int Width, int Height, double Ink);

/// <summary>The designed look of `release art` (0.1.1): a mark drawn by code (Mark, its orbit's nodes labelled with Nodes)
/// or the author's own logo picture (Logo) on the left, the text left-aligned on the right, on a navy gradient with a
/// dot grid - the look of Concord's own pictures. Footer: a line in a band along the bottom of the 1920x1080 card (and the
/// social preview's last row).</summary>
public sealed class ArtDesign
{
    public bool Mark { get; init; }
    public IReadOnlyList<string> Nodes { get; init; } = [];
    public string? Logo { get; init; }
    public string? Footer { get; init; }
}

/// <summary>`concord release art`: page pictures for a mod page in the three sizes the sites use: 1920x1080 (gallery),
/// 1300x372 (Nexus header) and 1280x640 (GitHub social preview). Plain: white text centred on black, a bold title, a
/// subtitle and smaller lines below. Designed (<see cref="ArtDesign"/>): a mark or logo beside the text on navy, and with a
/// mark a fourth picture, the mark alone at 512x512. Drawn with Windows' own GDI+ (gdiplus.dll) and the fonts Windows has
/// installed; no image library. Each line shrinks until it fits.</summary>
public static class ReleaseArt
{
    public static readonly (int W, int H, string Suffix)[] Sizes = [(1920, 1080, "1920x1080"), (1300, 372, "header_1300x372"), (1280, 640, "1280x640")];

    /// <summary>A file name stem from a title: letters, digits, '-' and '_' kept, the rest dropped.</summary>
    public static string Stem(string title)
    {
        var s = new string(title.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return s.Length > 0 ? s : "card";
    }

    public static List<ArtFile> Make(string title, string? subtitle, IReadOnlyList<string> lines, string outDir, string font = "Segoe UI",
        ArtDesign? design = null)
    {
        if (design?.Logo is { } logo && !File.Exists(logo)) throw new FileNotFoundException($"--logo: no file '{logo}'", logo);
        if (design?.Logo != null && PngSize(design.Logo) == null && !IsJpeg(design.Logo))
            throw new InvalidDataException($"--logo: '{design.Logo}' is no PNG or JPEG picture");
        Directory.CreateDirectory(outDir);
        var stem = Stem(title);
        var files = new List<ArtFile>();
        using var gdi = new Gdi();
        foreach (var (w, h, suffix) in Sizes)
        {
            var path = System.IO.Path.Combine(outDir, $"{stem}_{suffix}.png");
            var ink = design != null ? gdi.Designed(w, h, title, subtitle, lines, font, design, path)
                : h == 372 ? gdi.Header(w, h, title, subtitle, lines, font, path) : gdi.Card(w, h, title, subtitle, lines, font, path);
            files.Add(new ArtFile(path, w, h, ink));
        }
        if (design is { Mark: true })
        {
            var path = System.IO.Path.Combine(outDir, $"{stem}_mark_512.png");
            files.Add(new ArtFile(path, 512, 512, gdi.MarkOnly(512, design, path)));
        }
        return files;
    }

    private static bool IsJpeg(string path)
    {
        using var f = File.OpenRead(path);
        return f.ReadByte() == 0xFF && f.ReadByte() == 0xD8;
    }

    /// <summary>Width and height from a PNG's IHDR (null when the file is no PNG).</summary>
    public static (int W, int H)? PngSize(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 24 || b[0] != 0x89 || b[1] != (byte)'P' || b[2] != (byte)'N' || b[3] != (byte)'G') return null;
        static int Be(byte[] d, int o) => d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3];
        return (Be(b, 16), Be(b, 20));
    }

    /// <summary>The GDI+ flat API, the few calls a text card needs. GDI+ starts once per process and is never shut down
    /// (a Startup / Shutdown per call, with GDI+'s own background thread, was the one native lifecycle in a test run that
    /// could damage the process' memory); one instance draws at a time.</summary>
    private sealed class Gdi : IDisposable
    {
        private static readonly object Gate = new();
        private static IntPtr _token;

        public Gdi()
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("release art draws with Windows' GDI+");
            Monitor.Enter(Gate);
            try
            {
                if (_token != IntPtr.Zero) return;
                var input = new StartupInput { Version = 1 };
                Ok(GdiplusStartup(out _token, ref input, IntPtr.Zero), "GdiplusStartup");
            }
            catch { Monitor.Exit(Gate); throw; }
        }

        public void Dispose() => Monitor.Exit(Gate);

        private const int Black = unchecked((int)0xFF000000);
        private static int Grey(int v) => unchecked((int)0xFF000000) | v << 16 | v << 8 | v;
        private static int Rgb(int r, int g, int b, int a = 255) => a << 24 | r << 16 | g << 8 | b;

        // the colours of Concord's own picture set
        private static readonly int NavyTop = Rgb(9, 16, 33), NavyBottom = Rgb(20, 38, 72), Gold = Rgb(242, 185, 80), GoldDim = Rgb(196, 146, 58),
            Teal = Rgb(56, 205, 190), TealDim = Rgb(32, 120, 118), White = Rgb(244, 246, 250), Muted = Rgb(160, 174, 200),
            Dark = Rgb(14, 26, 50), Dots = Rgb(42, 62, 98), Band = Rgb(8, 14, 28);

        /// <summary>The designed card: the mark (or logo) at a fixed place per size, the text left-aligned beside it.</summary>
        public double Designed(int w, int h, string title, string? subtitle, IReadOnlyList<string> lines, string font, ArtDesign d, string path)
        {
            var (mx, my, ms, x) = h switch { 372 => (190, 186, 300, 390), 640 => (330, 320, 390, 620), _ => (500, 540, 640, 960) };
            return Draw(w, h, path, g =>
            {
                Background(g, w, h, mx, my, h == 372 ? 190 : h == 640 ? 250 : 420);
                Emblem(g, d, mx, my, ms, h != 372, font);
                var avail = w - x - (h == 372 ? 40 : 60);
                using var black = new Face(font, "Black", FontStyleBold);
                using var semi = new Face(font, "Semibold", FontStyleBold);
                using var reg = new Face(font, null, FontStyleRegular);
                if (h == 372)
                {
                    Write(g, title, black, 112, new RectF { X = x, Y = 64, Width = avail, Height = 160 }, White, 1);
                    if (subtitle != null) Write(g, subtitle, semi, 36, new RectF { X = x + 6, Y = 210, Width = avail, Height = 60 }, Gold, 1);
                    if (lines.Count > 0) Write(g, string.Join("  ·  ", lines), reg, 26, new RectF { X = x + 6, Y = 268, Width = avail, Height = 50 }, Muted, 1);
                    return;
                }
                var big = h == 1080;
                var titlePx = big ? 176 : 118;
                var y = big ? 250.0 : 150.0;
                Write(g, title, black, titlePx, new RectF { X = x, Y = (float)y, Width = avail, Height = titlePx * 1.6f }, White, 1);
                y += big ? 220 : 150;
                if (subtitle != null)
                {
                    var subPx = big ? 56 : 40;
                    var n = Write(g, subtitle, semi, subPx, new RectF { X = x + 6, Y = (float)y, Width = avail, Height = subPx * 3f }, Gold, 2);
                    y += n * subPx * 1.25 + (big ? 45 : 40);
                }
                if (big)
                {
                    var bottom = d.Footer != null ? h - 104 : h - 40;
                    foreach (var line in lines)
                    {
                        if (y + 50 > bottom) break;
                        Fill(g, Teal, x + 10, (float)y + 17, 16, 16, ellipse: true);
                        Write(g, line, reg, 38, new RectF { X = x + 48, Y = (float)y, Width = avail - 48, Height = 60 }, White, 1);
                        y += 64;
                    }
                    if (d.Footer != null)
                    {
                        Fill(g, Band, 0, h - 84, w, 84);
                        Fill(g, GoldDim, 0, h - 86, w, 2);
                        Write(g, d.Footer, semi, 28, new RectF { X = w * 0.04f, Y = h - 84, Width = w * 0.92f, Height = 84 }, Muted, 1, StringAlignmentCenter, StringAlignmentCenter);
                    }
                }
                else
                {
                    // two lines at most, broken only after a " · ": each phrase's own spaces become non-breaking
                    var row = string.Join("\u00A0\u00A0·  ", (d.Footer ?? string.Join("  ·  ", lines)).Split('·')
                        .Select(p => p.Trim().Replace(' ', '\u00A0')).Where(p => p.Length > 0));
                    if (row.Length > 0) Write(g, row, reg, 26, new RectF { X = x + 4, Y = (float)Math.Max(y, 400), Width = avail, Height = 90 }, Muted, 2);
                }
            }, Bright);
        }

        /// <summary>512x512: the mark alone on the navy background (a profile or page icon).</summary>
        public double MarkOnly(int size, ArtDesign d, string path) => Draw(size, size, path, g =>
        {
            Background(g, size, size, size / 2, size / 2, size * 0.45);
            Mark(g, size / 2f, size / 2f, size * 0.9f, d.Nodes.Count, null, null);
        }, Bright);

        /// <summary>Designed pictures count as ink what is bright (text, the mark): the navy background never is.</summary>
        private static bool Bright(int argb) => Math.Max(argb >> 16 & 0xFF, Math.Max(argb >> 8 & 0xFF, argb & 0xFF)) > 150;

        /// <summary>Navy gradient (darker top-left), a soft teal glow behind the mark, a faint dot grid.</summary>
        private static void Background(IntPtr g, int w, int h, double gx, double gy, double r)
        {
            // t = 0.65 y/h + 0.35 x/w: a line gradient from (0,0) to (a,b)/(a^2+b^2)
            double a = 0.35 / w, b = 0.65 / h, n = a * a + b * b;
            var p0 = new PointF { X = 0, Y = 0 };
            var p1 = new PointF { X = (float)(a / n), Y = (float)(b / n) };
            Ok(GdipCreateLineBrush(ref p0, ref p1, NavyTop, NavyBottom, WrapModeTileFlipXY, out var grad), "GdipCreateLineBrush");
            try { Ok(GdipFillRectangleI(g, grad, 0, 0, w, h), "GdipFillRectangleI"); }
            finally { GdipDeleteBrush(grad); }
            for (var i = 0; i < 24; i++)
            {
                var rr = r * 1.3 * (1 - i / 24.0);
                Fill(g, Rgb(30, 110, 120, 6), (float)(gx - rr), (float)(gy - rr), (float)(rr * 2), (float)(rr * 2), ellipse: true);
            }
            var step = Math.Max(18, w / 64);
            Ok(GdipCreateSolidFill(Dots, out var dot), "GdipCreateSolidFill");
            try
            {
                for (var y = step / 2; y < h; y += step)
                    for (var x = step / 2; x < w; x += step)
                        GdipFillRectangleI(g, dot, x, y, 1, 1);
            }
            finally { GdipDeleteBrush(dot); }
        }

        /// <summary>The mark (with its node labels when it has room), or the logo picture fitted into the same square.</summary>
        private static void Emblem(IntPtr g, ArtDesign d, int cx, int cy, int size, bool labels, string font)
        {
            if (d.Logo != null)
            {
                Ok(GdipLoadImageFromFile(System.IO.Path.GetFullPath(d.Logo), out var img), "GdipLoadImageFromFile");
                try
                {
                    GdipGetImageWidth(img, out var iw);
                    GdipGetImageHeight(img, out var ih);
                    var k = size * 0.9 / Math.Max(1, Math.Max(iw, ih));
                    int dw = (int)(iw * k), dh = (int)(ih * k);
                    GdipSetInterpolationMode(g, InterpolationModeHighQualityBicubic);
                    Ok(GdipDrawImageRectI(g, img, cx - dw / 2, cy - dh / 2, dw, dh), "GdipDrawImageRectI");
                }
                finally { GdipDisposeImage(img); }
                return;
            }
            if (!d.Mark) return;
            using var semi = new Face(font, "Semibold", FontStyleBold);
            Mark(g, cx, cy, size, d.Nodes.Count, labels ? d.Nodes : null, semi);
        }

        /// <summary>The mark: a gold ring open to the right (the record that closes around the list) around a teal dot, an
        /// orbit with one teal node per name (six when no names), each wired to the hub.</summary>
        private static void Mark(IntPtr g, float cx, float cy, float s, int count, IReadOnlyList<string>? names, Face? face)
        {
            var n = count > 0 ? count : 6;
            float orbit = s * 0.40f, nodeR = s * 0.052f, hub = s * 0.20f, ring = s * 0.075f;
            var pts = Enumerable.Range(0, n).Select(i => -Math.PI / 2 + i * 2 * Math.PI / n)
                .Select(t => (X: cx + orbit * (float)Math.Cos(t), Y: cy + orbit * (float)Math.Sin(t), A: t)).ToList();
            Stroke(g, TealDim, s * 0.008f, p => GdipDrawEllipse(g, p, cx - orbit, cy - orbit, orbit * 2, orbit * 2));
            foreach (var pt in pts) Stroke(g, TealDim, s * 0.010f, p => GdipDrawLine(g, p, cx, cy, pt.X, pt.Y));
            var back = hub + ring * 0.2f;
            Fill(g, Dark, cx - back, cy - back, back * 2, back * 2, ellipse: true);
            // the ring's stroke is centred on its path: hub - ring/2 puts its outer edge at hub
            var rr = hub - ring / 2;
            Stroke(g, Gold, ring, p => GdipDrawArc(g, p, cx - rr, cy - rr, rr * 2, rr * 2, 40, 280), round: true);
            var dot = s * 0.045f;
            Fill(g, Teal, cx - dot, cy - dot, dot * 2, dot * 2, ellipse: true);
            foreach (var pt in pts)
            {
                Fill(g, Dark, pt.X - nodeR * 1.35f, pt.Y - nodeR * 1.35f, nodeR * 2.7f, nodeR * 2.7f, ellipse: true);
                Fill(g, Teal, pt.X - nodeR, pt.Y - nodeR, nodeR * 2, nodeR * 2, ellipse: true);
            }
            if (names == null || face == null) return;
            var rad = orbit + nodeR * 1.35f + s * 0.03f;
            for (var i = 0; i < pts.Count && i < names.Count; i++)
            {
                double ca = Math.Cos(pts[i].A), sa = Math.Sin(pts[i].A);
                float x = cx + rad * (float)ca, y = cy + rad * (float)sa;
                // above or below the orbit: centred; beside it: away from the mark, centred on the node's height
                var (rect, align, line) = Math.Abs(ca) < 0.2
                    ? (sa < 0 ? new RectF { X = x - 400, Y = y - 200, Width = 800, Height = 200 } : new RectF { X = x - 400, Y = y, Width = 800, Height = 200 },
                       StringAlignmentCenter, sa < 0 ? StringAlignmentFar : StringAlignmentNear)
                    : (ca > 0 ? new RectF { X = x, Y = y - 100, Width = 800, Height = 200 } : new RectF { X = x - 800, Y = y - 100, Width = 800, Height = 200 },
                       ca > 0 ? StringAlignmentNear : StringAlignmentFar, StringAlignmentCenter);
                Write(g, names[i], face, s * 0.047, rect, Muted, 1, align, line, shrink: false);
            }
        }

        private static void Fill(IntPtr g, int argb, float x, float y, float w, float h, bool ellipse = false)
        {
            Ok(GdipCreateSolidFill(argb, out var brush), "GdipCreateSolidFill");
            try { Ok(ellipse ? GdipFillEllipse(g, brush, x, y, w, h) : GdipFillRectangle(g, brush, x, y, w, h), "GdipFill"); }
            finally { GdipDeleteBrush(brush); }
        }

        private static void Stroke(IntPtr g, int argb, float width, Func<IntPtr, int> draw, bool round = false)
        {
            Ok(GdipCreatePen1(argb, width, UnitPixel, out var pen), "GdipCreatePen1");
            try
            {
                if (round) { GdipSetPenStartCap(pen, LineCapRound); GdipSetPenEndCap(pen, LineCapRound); }
                Ok(draw(pen), "GdipDraw");
            }
            finally { GdipDeletePen(pen); }
        }

        /// <summary>An installed font family with a weight of its own ("Segoe UI Black"), else the family with a style.</summary>
        private sealed class Face : IDisposable
        {
            public readonly IntPtr Family;
            public readonly int Style;

            public Face(string name, string? weight, int style)
            {
                if (weight != null && GdipCreateFontFamilyFromName($"{name} {weight}", IntPtr.Zero, out var f) == 0) (Family, Style) = (f, FontStyleRegular);
                else (Family, Style) = (Gdi.Family(name), style);
            }

            public void Dispose() => GdipDeleteFontFamily(Family);
        }

        /// <summary>Text in a box, left-aligned unless told; the font shrinks (2 px steps) until it fits the box's width in at
        /// most maxLines lines. Returns the lines drawn.</summary>
        private static int Write(IntPtr g, string text, Face face, double size, RectF box, int argb, int maxLines,
            int align = 0, int line = 0, bool shrink = true)
        {
            Ok(GdipCreateStringFormat(maxLines > 1 ? 0 : StringFormatFlagsNoWrap, 0, out var format), "GdipCreateStringFormat");
            Ok(GdipCreateSolidFill(argb, out var brush), "GdipCreateSolidFill");
            try
            {
                GdipSetStringFormatAlign(format, align);
                GdipSetStringFormatLineAlign(format, line);
                var px = (float)Math.Max(10, size);
                IntPtr font;
                int used;
                while (true)
                {
                    Ok(GdipCreateFont(face.Family, px, face.Style, UnitPixel, out font), "GdipCreateFont");
                    var layout = new RectF { X = 0, Y = 0, Width = maxLines > 1 ? box.Width : 100_000, Height = 10_000 };
                    Ok(GdipMeasureString(g, text, text.Length, font, ref layout, format, out var measured, out _, out used), "GdipMeasureString");
                    if (!shrink || measured.Width <= box.Width && used <= maxLines || px <= 10) break;
                    GdipDeleteFont(font);
                    px -= 2;
                }
                try
                {
                    var rect = box;
                    if (maxLines > 1) rect.Height = Math.Max(rect.Height, px * 1.3f * used);
                    Ok(GdipDrawString(g, text, text.Length, font, ref rect, format, brush), "GdipDrawString");
                }
                finally { GdipDeleteFont(font); }
                return Math.Max(1, used);
            }
            finally
            {
                GdipDeleteBrush(brush);
                GdipDeleteStringFormat(format);
            }
        }

        /// <summary>1920x1080 / 1280x640: title at 27% of the height, subtitle at 47%, the lines from 57% on (scaled from
        /// the 1080 layout).</summary>
        public double Card(int w, int h, string title, string? subtitle, IReadOnlyList<string> lines, string font, string path)
        {
            var s = h / 1080.0;
            return Draw(w, h, path, g =>
            {
                Text(g, w, title, font, true, 150 * s, h * 0.27, 255);
                if (subtitle != null) Text(g, w, subtitle, font, false, 60 * s, h * 0.47, 235);
                for (var i = 0; i < lines.Count; i++)
                    Text(g, w, lines[i], font, false, (i == 0 ? 44 : 36) * s, h * (0.57 + 0.09 * i), i == 0 ? 200 : 170);
            });
        }

        /// <summary>1300x372: the title, then the subtitle and the lines on one row joined by " · ".</summary>
        public double Header(int w, int h, string title, string? subtitle, IReadOnlyList<string> lines, string font, string path) =>
            Draw(w, h, path, g =>
            {
                Text(g, w, title, font, true, 96, 70, 255, 0.92);
                var row = string.Join("  ·  ", new[] { subtitle }.Concat(lines.Take(1)).Where(x => !string.IsNullOrWhiteSpace(x)));
                if (row.Length > 0) Text(g, w, row, font, false, 34, 220, 220, 0.92);
            });

        private static double Draw(int w, int h, string path, Action<IntPtr> body, Func<int, bool>? ink = null)
        {
            ink ??= argb => (argb & 0xFFFFFF) != 0;
            Ok(GdipCreateBitmapFromScan0(w, h, 0, PixelFormat32bppARGB, IntPtr.Zero, out var bmp), "GdipCreateBitmapFromScan0");
            try
            {
                Ok(GdipGetImageGraphicsContext(bmp, out var g), "GdipGetImageGraphicsContext");
                try
                {
                    Ok(GdipGraphicsClear(g, Black), "GdipGraphicsClear");
                    GdipSetTextRenderingHint(g, TextRenderingHintAntiAliasGridFit);
                    GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
                    body(g);
                }
                finally { GdipDeleteGraphics(g); }
                // ink: the share of sampled pixels that are not background (every 4th pixel each way)
                int lit = 0, all = 0;
                for (var y = 0; y < h; y += 4)
                    for (var x = 0; x < w; x += 4)
                    {
                        all++;
                        if (GdipBitmapGetPixel(bmp, x, y, out var argb) == 0 && ink(argb)) lit++;
                    }
                var png = PngEncoder;
                var tmp = path + ".tmp";
                Ok(GdipSaveImageToFile(bmp, tmp, ref png, IntPtr.Zero), "GdipSaveImageToFile");
                File.Move(tmp, path, overwrite: true);
                return all == 0 ? 0 : (double)lit / all;
            }
            finally { GdipDisposeImage(bmp); }
        }

        /// <summary>One centred line at top y, the font shrunk (2 px steps) until it fits maxShare of the width.</summary>
        private static void Text(IntPtr g, int w, string text, string fontName, bool bold, double size, double y, int grey, double maxShare = 0.9)
        {
            var family = Family(fontName);
            Ok(GdipCreateStringFormat(StringFormatFlagsNoWrap, 0, out var format), "GdipCreateStringFormat");
            Ok(GdipCreateSolidFill(Grey(grey), out var brush), "GdipCreateSolidFill");
            try
            {
                GdipSetStringFormatAlign(format, StringAlignmentCenter);
                var px = (float)Math.Max(10, size);
                IntPtr font;
                while (true)
                {
                    Ok(GdipCreateFont(family, px, bold ? FontStyleBold : FontStyleRegular, UnitPixel, out font), "GdipCreateFont");
                    var layout = new RectF { X = 0, Y = 0, Width = 100_000, Height = 10_000 };
                    Ok(GdipMeasureString(g, text, text.Length, font, ref layout, format, out var box, out _, out _), "GdipMeasureString");
                    if (box.Width <= w * maxShare || px <= 10) break;
                    GdipDeleteFont(font);
                    px -= 2;
                }
                try
                {
                    var rect = new RectF { X = 0, Y = (float)y, Width = w, Height = px * 2 };
                    Ok(GdipDrawString(g, text, text.Length, font, ref rect, format, brush), "GdipDrawString");
                }
                finally { GdipDeleteFont(font); }
            }
            finally
            {
                GdipDeleteBrush(brush);
                GdipDeleteStringFormat(format);
                GdipDeleteFontFamily(family);
            }
        }

        /// <summary>The installed font family by name; Arial when it is not installed (fonts from Windows only).</summary>
        private static IntPtr Family(string name)
        {
            if (GdipCreateFontFamilyFromName(name, IntPtr.Zero, out var f) == 0) return f;
            Ok(GdipCreateFontFamilyFromName("Arial", IntPtr.Zero, out f), $"font '{name}' not installed, nor Arial");
            return f;
        }

        private static void Ok(int status, string call)
        {
            if (status != 0) throw new InvalidOperationException($"GDI+ {call} failed (status {status})");
        }

        // the PNG encoder's CLSID (GDI+'s built-in image encoders)
        private static readonly Guid PngEncoder = new("557cf406-1a04-11d3-9a73-0000f81ef32e");
        private const int PixelFormat32bppARGB = 0x26200A, TextRenderingHintAntiAliasGridFit = 3, SmoothingModeAntiAlias = 4;
        private const int StringFormatFlagsNoWrap = 0x1000, StringAlignmentCenter = 1, FontStyleRegular = 0, FontStyleBold = 1, UnitPixel = 2;
        private const int StringAlignmentNear = 0, StringAlignmentFar = 2, WrapModeTileFlipXY = 3, LineCapRound = 2, InterpolationModeHighQualityBicubic = 7;

        [StructLayout(LayoutKind.Sequential)]
        private struct PointF
        {
            public float X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInput
        {
            public uint Version;
            public IntPtr DebugEventCallback;
            public int SuppressBackgroundThread;
            public int SuppressExternalCodecs;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RectF
        {
            public float X, Y, Width, Height;
        }

        private const string Dll = "gdiplus.dll";
        [DllImport(Dll)] private static extern int GdiplusStartup(out IntPtr token, ref StartupInput input, IntPtr output);
        [DllImport(Dll)] private static extern void GdiplusShutdown(IntPtr token);
        [DllImport(Dll)] private static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, IntPtr scan0, out IntPtr bitmap);
        [DllImport(Dll)] private static extern int GdipGetImageGraphicsContext(IntPtr image, out IntPtr graphics);
        [DllImport(Dll)] private static extern int GdipGraphicsClear(IntPtr graphics, int argb);
        [DllImport(Dll)] private static extern int GdipSetTextRenderingHint(IntPtr graphics, int hint);
        [DllImport(Dll)] private static extern int GdipSetSmoothingMode(IntPtr graphics, int mode);
        [DllImport(Dll)] private static extern int GdipDeleteGraphics(IntPtr graphics);
        [DllImport(Dll)] private static extern int GdipDisposeImage(IntPtr image);
        [DllImport(Dll)] private static extern int GdipBitmapGetPixel(IntPtr bitmap, int x, int y, out int argb);
        [DllImport(Dll, CharSet = CharSet.Unicode)] private static extern int GdipSaveImageToFile(IntPtr image, string file, ref Guid encoder, IntPtr parameters);
        [DllImport(Dll, CharSet = CharSet.Unicode)] private static extern int GdipCreateFontFamilyFromName(string name, IntPtr collection, out IntPtr family);
        [DllImport(Dll)] private static extern int GdipDeleteFontFamily(IntPtr family);
        [DllImport(Dll)] private static extern int GdipCreateFont(IntPtr family, float size, int style, int unit, out IntPtr font);
        [DllImport(Dll)] private static extern int GdipDeleteFont(IntPtr font);
        [DllImport(Dll)] private static extern int GdipCreateSolidFill(int argb, out IntPtr brush);
        [DllImport(Dll)] private static extern int GdipDeleteBrush(IntPtr brush);
        [DllImport(Dll)] private static extern int GdipCreateStringFormat(int flags, int language, out IntPtr format);
        [DllImport(Dll)] private static extern int GdipSetStringFormatAlign(IntPtr format, int align);
        [DllImport(Dll)] private static extern int GdipDeleteStringFormat(IntPtr format);
        [DllImport(Dll, CharSet = CharSet.Unicode)]
        private static extern int GdipMeasureString(IntPtr graphics, string text, int length, IntPtr font, ref RectF layout, IntPtr format, out RectF box, out int fitted, out int lines);
        [DllImport(Dll, CharSet = CharSet.Unicode)]
        private static extern int GdipDrawString(IntPtr graphics, string text, int length, IntPtr font, ref RectF layout, IntPtr format, IntPtr brush);
        [DllImport(Dll)] private static extern int GdipSetStringFormatLineAlign(IntPtr format, int align);
        [DllImport(Dll)] private static extern int GdipCreateLineBrush(ref PointF p1, ref PointF p2, int color1, int color2, int wrapMode, out IntPtr brush);
        [DllImport(Dll)] private static extern int GdipFillRectangleI(IntPtr graphics, IntPtr brush, int x, int y, int w, int h);
        [DllImport(Dll)] private static extern int GdipFillRectangle(IntPtr graphics, IntPtr brush, float x, float y, float w, float h);
        [DllImport(Dll)] private static extern int GdipFillEllipse(IntPtr graphics, IntPtr brush, float x, float y, float w, float h);
        [DllImport(Dll)] private static extern int GdipCreatePen1(int argb, float width, int unit, out IntPtr pen);
        [DllImport(Dll)] private static extern int GdipDeletePen(IntPtr pen);
        [DllImport(Dll)] private static extern int GdipSetPenStartCap(IntPtr pen, int cap);
        [DllImport(Dll)] private static extern int GdipSetPenEndCap(IntPtr pen, int cap);
        [DllImport(Dll)] private static extern int GdipDrawEllipse(IntPtr graphics, IntPtr pen, float x, float y, float w, float h);
        [DllImport(Dll)] private static extern int GdipDrawLine(IntPtr graphics, IntPtr pen, float x1, float y1, float x2, float y2);
        [DllImport(Dll)] private static extern int GdipDrawArc(IntPtr graphics, IntPtr pen, float x, float y, float w, float h, float start, float sweep);
        [DllImport(Dll, CharSet = CharSet.Unicode)] private static extern int GdipLoadImageFromFile(string file, out IntPtr image);
        [DllImport(Dll)] private static extern int GdipGetImageWidth(IntPtr image, out uint width);
        [DllImport(Dll)] private static extern int GdipGetImageHeight(IntPtr image, out uint height);
        [DllImport(Dll)] private static extern int GdipSetInterpolationMode(IntPtr graphics, int mode);
        [DllImport(Dll)] private static extern int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int w, int h);
    }
}
