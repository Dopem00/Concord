using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord mo2 list and the helpers of mo2 set --with-plugins (lane fix022).</summary>
public static partial class Program
{
    /// <summary>concord mo2 list [--json]: the profile's mods and plugins with their tick boxes, to pick one to turn on or off.
    /// Reads the lists as they are on disk now; writes only state\mo2-list.json.</summary>
    private static int RunMo2List(Workspace ws, Dictionary<string, string> o, DateTime now)
    {
        var inst = new Instance(ws.Config.Instance);
        var r = Mo2Listing.Read(Mo2ProfileDir(ws, o), ws.Config.Profile, mod => PluginFiles(Path.Combine(inst.ModsDir, mod)), now);
        var file = Path.Combine(ws.StateDir, "mo2-list.json");
        AtomicFile.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(r, Json.Options));
        var counts = new { profile = r.Profile, mods = r.Mods.Count, mods_on = r.Mods.Count(m => m.On), plugins = r.Plugins.Count, plugins_on = r.Plugins.Count(x => x.On), file };
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(counts, Json.Options)); return 0; }
        Console.WriteLine($"{counts.profile}: {counts.mods} mods, {counts.mods_on} on; {counts.plugins} plugins, {counts.plugins_on} ticked");
        Console.WriteLine("  turn one on or off: concord mo2 set --mod NAME --off --with-plugins  (a preview; --apply does it)");
        Console.WriteLine($"-> {file}");
        return 0;
    }

    private static List<string> PluginFiles(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir).Select(Path.GetFileName).OfType<string>()
                    .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Where the game would still find a plugin file with one mod off, in words; null = nowhere.</summary>
    private static string? PluginElsewhere(Instance inst, string profileDir, string without, string plugin)
    {
        if (File.Exists(Path.Combine(inst.OverwriteDir, plugin))) return "MO2's Overwrite folder";
        if (ModsOn(profileDir).FirstOrDefault(m => !m.Equals(without.Trim(), StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(inst.ModsDir, m, plugin))) is { } mod)
            return $"the mod \"{mod}\"";
        return File.Exists(Path.Combine(inst.DataDir, plugin)) ? "the game's Data folder" : null;
    }
}
