using System.Diagnostics;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Extract;

/// <summary>What houseCARL's record reads depend on, as one hash: the content of every plugin file in the virtual Data
/// root, which plugins are active and in what order, and the houseCARL release. An equal key means houseCARL would return
/// the same records, so a stored read is reused instead of asked again. Content hashes come from the workspace hash cache
/// (the inventory already hashed the plugins), so computing the key reads almost nothing.</summary>
public static class LoadOrderKey
{
    public static string Compute(Profile profile, VirtualData v, Work.HashCache hashes) => Hashing.Lines(Lines(profile, v, hashes));

    /// <summary>What the key is made of, a line each: "housecarl VERSION", "plugin *X.esp" (* = on), "order X.esp", "file x.esp HASH".</summary>
    public static List<string> Lines(Profile profile, VirtualData v, Work.HashCache hashes)
    {
        var lines = new List<string> { "housecarl " + HouseCarlVersion() };
        lines.AddRange(profile.Plugins().Select(p => $"plugin {(p.Active ? "*" : "")}{p.Name}"));
        lines.AddRange(profile.LoadOrder().Select(l => "order " + l));
        var files = v.Files.Where(kv => !kv.Key.Contains('/') && EspHeader.IsPlugin(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        using var meter = RunLog.Counting(null, "the load order's key (plugin hashes)", files.Count, "plugins");
        foreach (var (rel, providers) in files)
        {
            using var counted = meter.One();
            if (providers[^1] is { Loose: true } w && new FileInfo(w.FullPath) is { Exists: true } fi)
                lines.Add($"file {rel} {hashes.Get(w.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks)}");
        }
        return lines;
    }

    /// <summary>One plugin's content hash (its winning copy), or null when it is not a loose file.</summary>
    public static string? PluginHash(VirtualData v, Work.HashCache hashes, string plugin) =>
        v.Winner(plugin) is { Loose: true } w && new FileInfo(w.FullPath) is { Exists: true } fi
            ? hashes.Get(w.FullPath, fi.Length, fi.LastWriteTimeUtc.Ticks) : null;

    public static string HouseCarlVersion()
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(HouseCarl.HouseCarlClient.FindServer()).ProductVersion ?? "?";
        }
        catch (FileNotFoundException)
        {
            return "missing";
        }
    }
}
