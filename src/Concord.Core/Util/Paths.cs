namespace Concord.Core.Util;

/// <summary>Data-relative path helpers. Windows paths are case-insensitive, so every key is lower case with '/'.</summary>
public static class Paths
{
    /// <summary>"Meshes\Foo.NIF" -> "meshes/foo.nif"</summary>
    public static string Norm(string rel) => rel.Replace('\\', '/').TrimStart('/').ToLowerInvariant();

    public static string Ext(string path) => Path.GetExtension(path).ToLowerInvariant();

    /// <summary>root + rel as a full path, or null when rel leaves root (a rooted path, a drive, "..") - for writes whose
    /// relative path comes from data.</summary>
    public static string? Under(string root, string rel)
    {
        var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (rel.Length == 0 || Path.IsPathRooted(rel) || rel.Contains(':')) return null;
        var full = Path.GetFullPath(Path.Combine(top, rel.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(top, StringComparison.OrdinalIgnoreCase) && full.Length > top.Length ? full : null;
    }
}
