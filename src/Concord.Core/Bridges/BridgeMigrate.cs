using Concord.Core.Map;
using Concord.Core.SkyrimNet;
using Concord.Core.Work;

namespace Concord.Core.Bridges;

/// <summary>Content a mod ships only in SkyrimNet's pre-Beta 25 folders (prompts\, config\actions\, config\triggers\) is
/// no longer read ("NOT LOADED", SnContent). The user chooses, file by file, which of it Concord carries into its own
/// layer (decisions\skyrimnet\migrate.txt, "Mod|file" per line); the bridge build copies those files, byte for byte, to
/// where Beta 25 reads them: prompts keep their path, an action / trigger is filed under the name its record carries
/// (record identity = filename stem). The mod's files are never touched.</summary>
public static class BridgeMigrate
{
    public static string ChosenFile(Workspace ws) => Path.Combine(ws.DecisionsDir, "skyrimnet", "migrate.txt");

    public static string Key(SnLegacy l) => l.Mod + "|" + l.File;

    public static HashSet<string> Chosen(Workspace ws) =>
        File.Exists(ChosenFile(ws))
            ? File.ReadAllLines(ChosenFile(ws)).Select(l => l.Split('#')[0].Trim()).Where(l => l.Contains('|')).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static void SetChosen(Workspace ws, IEnumerable<string> keys)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ChosenFile(ws))!);
        Concord.Core.Util.AtomicFile.WriteAllLines(ChosenFile(ws), new[] { "# pre-Beta 25 SkyrimNet files Concord carries into its own layer (concord bridge migrate use / drop)" }
            .Concat(keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>Where Beta 25 reads a legacy file (relative to the layer), from the record's own name.</summary>
    public static string Target(SnLegacy l, MapContext ctx)
    {
        var parts = l.File.Split('/');
        if (parts[0] == "prompts")
        {
            // the virtual path is lowercase; a loose file's own path keeps the author's casing
            var src = ctx.Data.Winner(SnContent.Root + l.File);
            var full = src?.Loose == true ? src.FullPath.Replace('\\', '/') : null;
            return full != null && full.EndsWith(l.File, StringComparison.OrdinalIgnoreCase) ? full[^l.File.Length..] : l.File;
        }
        var root = parts[1]; // config/<actions|triggers>/...
        var name = ctx.Data.Winner(SnContent.Root + l.File) is { } p && SnContent.ReadField(p, "name") is { Length: > 0 } n ? n : SnContent.Stem(l.File);
        return $"{root}/{name}.yaml";
    }

    /// <summary>Copies the chosen files that are still NOT LOADED into layerDir; chosen files that are loaded now (the mod
    /// was updated) or gone are reported, not copied.</summary>
    public static List<(SnLegacy Legacy, string Target)> Stage(Workspace ws, MapContext ctx, SnState st, string layerDir, List<string> notes)
    {
        var chosen = Chosen(ws);
        var done = new List<(SnLegacy, string)>();
        var notLoaded = st.NotLoaded.ToDictionary(Key, StringComparer.OrdinalIgnoreCase);
        foreach (var key in chosen)
        {
            if (!notLoaded.TryGetValue(key, out var l))
            {
                notes.Add($"migrate: {key} is no longer a NOT LOADED file (the mod now ships it where SkyrimNet reads it, or it is gone) - drop it from migrate.txt");
                continue;
            }
            var src = ctx.Data.Winner(SnContent.Root + l.File);
            if (src == null) { notes.Add($"migrate: {key} - the file is not in the virtual Data folder"); continue; }
            var target = Target(l, ctx);
            var dest = Path.Combine(layerDir, target.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Concord.Core.Util.AtomicFile.WriteAllBytes(dest, SnContent.ReadBytes(src));
            done.Add((l, target));
        }
        return done;
    }
}
