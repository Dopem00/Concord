using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>The scripts family's reuse: a plugin's rows depend on the script files of the classes its records carry, so a
/// changed .pex sweeps only the plugins that use it.</summary>
public static partial class HcCheck
{
    /// <summary>The script classes of each plugin's records (EspVmad.Classes) by the plugin's content hash, kept in cacheFile;
    /// a plugin that cannot be read, or that is no loose file, gives null.</summary>
    public static Func<string, IReadOnlyList<string>?> PluginClasses(string cacheFile, IReadOnlyList<(string Plugin, string? Hash, string? Path)> plugins)
    {
        Dictionary<string, List<string>>? kept = null;
        try { kept = File.Exists(cacheFile) ? Json.Read<Dictionary<string, List<string>>>(cacheFile) : null; }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException) { } // read again below
        var known = new ConcurrentDictionary<string, List<string>>(kept ?? []);
        var todo = plugins.Where(p => p.Hash != null && p.Path != null && !known.ContainsKey(p.Hash)).DistinctBy(p => p.Hash).ToList();
        if (todo.Count > 0)
        {
            using var meter = RunLog.Counting(null, "the scripts each plugin's records carry", todo.Count, "plugins");
            Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4) }, p =>
            {
                using var counted = meter.One();
                if (EspVmad.Classes(p.Path!) is { } classes) known[p.Hash!] = classes;
            });
            var used = plugins.Select(p => p.Hash).OfType<string>().ToHashSet();
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            Json.Write(cacheFile, known.Where(k => used.Contains(k.Key)).OrderBy(k => k.Key, StringComparer.Ordinal).ToDictionary(k => k.Key, k => k.Value));
        }
        var hashes = plugins.GroupBy(p => p.Plugin, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Hash, StringComparer.OrdinalIgnoreCase);
        return p => hashes.GetValueOrDefault(p) is { } h ? known.GetValueOrDefault(h) : null;
    }

    /// <summary>One plugin's script files as one hash: for each class its records carry and each script that one extends,
    /// the .pex the game loads (its mod, size and write time) or "missing". A plugin whose classes are not known, or a
    /// script whose parent is not (a .pex Concord cannot read), stands for every script file (allScripts).</summary>
    public static Func<string, string> ScriptTokens(VirtualData v, IEnumerable<ScriptSummary> scripts, Func<string, IReadOnlyList<string>?> classesOf, string allScripts)
    {
        var parents = scripts.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Parent, StringComparer.OrdinalIgnoreCase);
        var chains = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Chain(string script)
        {
            var lines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var s = script; !string.IsNullOrEmpty(s) && seen.Add(s);)
            {
                var file = v.Winner($"scripts/{s.ToLowerInvariant().Replace(':', '/')}.pex");
                lines.Add($"{s.ToLowerInvariant()} {(file == null ? "missing" : FileId(file))}");
                if (file == null) break;
                if (!parents.TryGetValue(s, out var parent)) { lines.Add("all " + allScripts); break; }
                s = parent;
            }
            return string.Join('\n', lines);
        }
        return p => classesOf(p) is { } classes ? Hashing.Lines(classes.Select(c => chains.GetOrAdd(c, Chain))) : "all " + allScripts;
    }

    /// <summary>The scripts a plugin's stored rows note as 'unverifiable' (no .pex to check their properties against).</summary>
    private static IEnumerable<string> NotedScripts(StoredPlugin p) =>
        p.Rows.Where(l => l.Contains("\"unverifiable\"", StringComparison.Ordinal)).Select(l => JsonNode.Parse(l))
            .Where(n => n?["class"]?.ToString() == "unverifiable").Select(n => n?["script"]?.ToString()).OfType<string>();

    /// <summary>houseCARL notes an 'unverifiable' script once a call, at the first plugin that carries it, so the stored rows
    /// of the carriers after it do not have it. When the plugin with the note changes or leaves, or a carrier that stood
    /// behind it now stands before it, that carrier is asked again too. A plugin that stood before the note at the last run
    /// (store.Order) and does not have it is no carrier, whatever EspVmad.Classes says. Returns the changed plugins with
    /// those added, in list order.</summary>
    public static List<string> WithNoteCarriers(PluginStore store, List<string> plugins, List<string> changed, Func<string, IReadOnlyList<string>?>? classesOf)
    {
        var noted = store.Plugins.SelectMany(p => NotedScripts(p.Value).Select(s => (Script: s, Plugin: p.Key)))
            .GroupBy(x => x.Script, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        var place = (store.Order ?? []).Select((p, i) => (p, i)).DistinctBy(x => x.p, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.p, x => x.i, StringComparer.OrdinalIgnoreCase);
        // where each note stood; -1 = not known, so every carrier counts
        var stood = noted.ToDictionary(n => n.Key, n => n.Value.Min(p => place.GetValueOrDefault(p, -1)), StringComparer.OrdinalIgnoreCase);
        var again = changed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = again.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var open = noted.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase); // no unchanged plugin with the note so far
        foreach (var p in plugins)
        {
            if (open.Count == 0) break;
            if (own.Contains(p)) continue;
            foreach (var s in open.Where(s => noted[s].Contains(p)).ToList()) open.Remove(s);
            var was = place.GetValueOrDefault(p, int.MaxValue);
            var behind = open.Where(s => was > stood[s]).ToList();
            if (behind.Count == 0) continue;
            var classes = classesOf?.Invoke(p);
            if (classes == null || classes.Any(k => behind.Contains(k, StringComparer.OrdinalIgnoreCase))) again.Add(p);
        }
        return plugins.Where(again.Contains).ToList();
    }
}
