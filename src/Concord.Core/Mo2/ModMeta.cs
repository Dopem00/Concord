namespace Concord.Core.Mo2;

/// <summary>What MO2 recorded about a mod in its meta.ini. Versions can lag behind the real files (manual updates,
/// repacks), which is why change detection uses file fingerprints, not this version. FileIds: the Nexus file ids MO2
/// recorded under [installedFiles] (can be stale after a manual update - compare the file's version with Version).</summary>
public sealed record ModMeta(string? Version, string? ModId, string? InstallationFile, string? Url, string? Repository,
    string? GameName = null, List<string>? FileIds = null)
{
    public static ModMeta Read(string modDir)
    {
        var p = Path.Combine(modDir, "meta.ini");
        if (!File.Exists(p)) return new ModMeta(null, null, null, null, null);
        var ini = IniFile.Load(p);
        string? G(string k) => NullIfEmpty(ini.Get("General", k));
        // [installedFiles] holds "1\modid=..." / "1\fileid=..." pairs; read the lines as they are
        var fileIds = new List<string>();
        var inFiles = false;
        foreach (var raw in File.ReadLines(p))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inFiles = line.Equals("[installedFiles]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inFiles) continue;
            var eq = line.IndexOf('=');
            if (eq > 0 && line[..eq].EndsWith("\\fileid", StringComparison.OrdinalIgnoreCase) && NullIfEmpty(line[(eq + 1)..]) is { } id)
                fileIds.Add(id.Trim());
        }
        return new ModMeta(G("version"), G("modid"), G("installationFile"), G("url"), G("repository"), G("gameName"), fileIds);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) || s == "0" ? null : s;
}
