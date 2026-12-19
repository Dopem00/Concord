using System.Runtime.InteropServices;
using System.Text;

namespace Concord.Core.ReleaseKit;

/// <summary>One picture written: its file, size and how much of it is not background (a title that drew nothing shows as 0).</summary>
public sealed record ArtFile(string Path, int Width, int Height, double Ink);

/// <summary>`concord release art`: text-only page pictures for a mod page - white text centred on black, a bold title, a
/// subtitle and smaller lines below - in the three sizes the sites use: 1920x1080 (gallery), 1300x372 (Nexus header) and
/// 1280x640 (GitHub social preview). Drawn with Windows' own GDI+ (gdiplus.dll) and the fonts Windows has installed; no
/// image library. Each line shrinks until it fits 90% of the width.</summary>
public static class ReleaseArt
{
    public static readonly (int W, int H, string Suffix)[] Sizes = [(1920, 1080, "1920x1080"), (1300, 372, "header_1300x372"), (1280, 640, "1280x640")];

    /// <summary>A file name stem from a title: letters, digits, '-' and '_' kept, the rest dropped.</summary>
    public static string Stem(string title)
    {
        var s = new string(title.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return s.Length > 0 ? s : "card";
    }

    public static List<ArtFile> Make(string title, string? subtitle, IReadOnlyList<string> lines, string outDir, string font = "Segoe UI")
    {
        Directory.CreateDirectory(outDir);
        var stem = Stem(title);
        var files = new List<ArtFile>();
        using var gdi = new Gdi();
        foreach (var (w, h, suffix) in Sizes)
        {
            var path = System.IO.Path.Combine(outDir, $"{stem}_{suffix}.png");
            var ink = h == 372 ? gdi.Header(w, h, title, subtitle, lines, font, path) : gdi.Card(w, h, title, subtitle, lines, font, path);
            files.Add(new ArtFile(path, w, h, ink));
        }
        return files;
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

        private static double Draw(int w, int h, string path, Action<IntPtr> body)
        {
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
                // ink: the share of sampled pixels that are not black (every 4th pixel each way)
                int lit = 0, all = 0;
                for (var y = 0; y < h; y += 4)
                    for (var x = 0; x < w; x += 4)
                    {
                        all++;
                        if (GdipBitmapGetPixel(bmp, x, y, out var argb) == 0 && (argb & 0xFFFFFF) != 0) lit++;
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
    }
}
