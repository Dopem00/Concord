using System.Reflection;

namespace Concord.Desktop.Host;

/// <summary>The web UI, embedded in the exe (web\** as "web/&lt;path&gt;"), served as https://app.concord.local/&lt;path&gt;
/// through WebResourceRequested: no server, no port, nothing on the network (DESIGN 8). Every answer carries the
/// Content-Security-Policy: own files only, no inline script, no network.</summary>
public static class EmbeddedSite
{
    public const string Origin = "https://app.concord.local";

    /// <summary>DESIGN 8 hardening, made stricter where it costs nothing: no inline script or style, no plugins, no
    /// frames, no forms, no base tag; img also data: (the brand mark as a data URL is allowed).</summary>
    public const string Csp = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; " +
                              "connect-src 'none'; object-src 'none'; frame-src 'none'; frame-ancestors 'none'; form-action 'none'; base-uri 'none'";

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".png"] = "image/png",
        [".svg"] = "image/svg+xml",
        [".ico"] = "image/x-icon",
        [".woff2"] = "font/woff2",
    };

    private static readonly Assembly Asm = typeof(EmbeddedSite).Assembly;

    /// <summary>The resource names, "web/index.html" style (MSBuild may give the folder part with backslashes).</summary>
    private static readonly Dictionary<string, string> Names = Asm.GetManifestResourceNames()
        .Where(n => n.Replace('\\', '/').StartsWith("web/", StringComparison.Ordinal))
        .ToDictionary(n => n.Replace('\\', '/'), n => n, StringComparer.OrdinalIgnoreCase);

    /// <summary>The file for a request URL, or null (404). Only this origin; "/" is index.html; query and fragment ignored.</summary>
    public static (Stream Body, string ContentType)? Find(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !string.Equals(u.GetLeftPart(UriPartial.Authority), Origin, StringComparison.OrdinalIgnoreCase))
            return null;
        var path = Uri.UnescapeDataString(u.AbsolutePath).TrimStart('/');
        if (path.Length == 0) path = "index.html";
        if (path.Contains("..", StringComparison.Ordinal)) return null;
        if (!Names.TryGetValue("web/" + path, out var name)) return null;
        var s = Asm.GetManifestResourceStream(name);
        if (s == null) return null;
        return (s, Types.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream"));
    }

    public static string Headers(string contentType) =>
        $"Content-Type: {contentType}\r\nContent-Security-Policy: {Csp}\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer";
}
