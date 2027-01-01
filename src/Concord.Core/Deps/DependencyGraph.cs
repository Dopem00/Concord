using System.Collections.Concurrent;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Deps;

public sealed record DepEdge(string From, string To, string Kind, string Detail);

/// <summary>Natives = the native functions the script declares (an SKSE plugin must register each under the script's
/// name, or the Papyrus VM logs "could find no matching ... function" and the call returns None).</summary>
public sealed record ScriptSummary(string Name, string Layer, bool Loose, string? Parent, List<string> Needs,
    List<string> Listens, List<string> Sends, List<string>? Natives = null, string? Compiled = null);

public sealed record PluginSummary(string Name, string Layer, bool Active, bool Light, bool MasterFlag, bool Localized,
    uint? Records, List<string> Masters);

public sealed record Health(List<string> MissingMasters, List<string> UnlinkedScripts, List<string> UnreadableFiles,
    List<string> OrphanEvents);

/// <summary>What depends on what, and what is broken:
///  - plugin masters (hard: the game will not start without them)
///  - script types (hard at link time: a script that names a missing type fails to link)
///  - mod events (soft: one mod sends, another listens)
/// Every edge is between LAYERS (mods, the game's Data folder, overwrite).</summary>
public sealed class DependencyGraph
{
    public List<DepEdge> Edges { get; } = [];
    public List<PluginSummary> Plugins { get; } = [];
    public List<ScriptSummary> Scripts { get; } = [];
    public Health Health { get; } = new([], [], [], []);

    /// <param name="cache">What earlier runs parsed (the caller saves it); null parses every script.</param>
    public static DependencyGraph Build(Profile profile, VirtualData v, RunLog log, ScriptSummaryCache? cache = null)
    {
        var g = new DependencyGraph();
        g.BuildPlugins(profile, v, log);
        g.BuildScripts(v, log, cache);
        return g;
    }

    private void BuildPlugins(Profile profile, VirtualData v, RunLog log)
    {
        var active = VirtualData.ActivePluginsInOrder(profile, v);
        var activeSet = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
        var layerOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var meter = log.Part("reading the plugin headers", active.Count, "plugins");
        foreach (var p in active)
        {
            using var counted = meter.One();
            var w = v.Winner(p);
            if (w == null || !w.Loose) { Health.MissingMasters.Add($"{p}: active but no file found"); continue; }
            layerOf[p] = w.Layer;
            EspHeader h;
            try { h = EspHeader.Read(w.FullPath); }
            catch (Exception e) { Health.UnreadableFiles.Add($"{p}: {e.Message}"); continue; }
            // the engine reads an .esl as light AND as a master whatever its header bits (.esm: a master)
            var ext = Path.GetExtension(p);
            var esl = ext.Equals(".esl", StringComparison.OrdinalIgnoreCase);
            Plugins.Add(new PluginSummary(p, w.Layer, true, h.Light || esl, h.MasterFlag || esl || ext.Equals(".esm", StringComparison.OrdinalIgnoreCase),
                h.Localized, h.Records, h.Masters));
        }
        // a tick without a file loads nothing, so what needs that plugin lacks a master (the game's own are another matter: no game folder here)
        var own = VirtualData.GameMasters(profile.Instance);
        activeSet.RemoveWhere(p => v.Winner(p) is not { Loose: true } && !own.Contains(p, StringComparer.OrdinalIgnoreCase));
        // a master that is on this PC but switched off is turned on, not installed again: the line says where it is
        var off = profile.ModList().Where(x => x is { Enabled: false, Separator: false, Unmanaged: false }).Select(x => x.Name).ToList();
        var have = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string HaveIt(string master)
        {
            if (have.TryGetValue(master, out var said)) return said;
            var w = v.Winner(master);
            if (w is { Loose: true })
                return have[master] = $": {(w.Layer switch { VirtualData.GameLayer => "your game folder", VirtualData.OverwriteLayer => "MO2's Overwrite", var mod => $"the mod \"{mod}\"" })} has it, but the plugin is switched off";
            var there = off.FirstOrDefault(x => File.Exists(Path.Combine(profile.Instance.ModsDir, x, master)));
            return have[master] = there == null ? "" : $": the mod \"{there}\" has it, but that mod is switched off";
        }
        foreach (var p in Plugins)
        {
            foreach (var m in p.Masters)
            {
                if (!activeSet.Contains(m)) { Health.MissingMasters.Add($"{p.Name} needs {m} (not active{HaveIt(m)})"); continue; }
                if (layerOf.TryGetValue(m, out var ml) && !string.Equals(ml, p.Layer, StringComparison.OrdinalIgnoreCase))
                    Edges.Add(new DepEdge(p.Layer, ml, "master", $"{p.Name} -> {m}"));
            }
        }
        log.Info($"plugins: {Plugins.Count} active, {Health.MissingMasters.Count} master problems");
    }

    private void BuildScripts(VirtualData v, RunLog log, ScriptSummaryCache? cache)
    {
        // winning .pex per script name
        var winners = v.Files.Where(kv => kv.Key.StartsWith("scripts/") && kv.Key.EndsWith(".pex") && kv.Key.Count(c => c == '/') == 1)
            .Select(kv => (Name: kv.Key[8..^4], Prov: kv.Value[^1])).ToList();
        var provider = winners.ToDictionary(w => w.Name, w => w.Prov.Layer, StringComparer.OrdinalIgnoreCase);
        var archives = new ConcurrentDictionary<string, Bsa>(StringComparer.OrdinalIgnoreCase);
        var results = new ConcurrentBag<(string File, ScriptSummary Script)>();
        var unreadable = new ConcurrentBag<string>();
        ScriptSummary Parse(string name, Provider p)
        {
            byte[] bytes;
            if (p.Loose) bytes = File.ReadAllBytes(p.FullPath);
            else
            {
                var bsa = archives.GetOrAdd(p.FullPath, Bsa.Open);
                var entry = bsa.Find(p.Archive!) ?? throw new InvalidDataException("entry not found in archive");
                bytes = bsa.Read(entry);
            }
            var s = Pex.Parse(bytes);
            var (listens, sends) = s.ModEvents();
            var natives = s.Functions.Where(f => f.Native).Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // the compile date matters next to a DLL's link date (natives of a script much older than its DLL)
            var compiled = s.Compiled > 0 && s.Compiled < 4_102_444_800 ? DateTimeOffset.FromUnixTimeSeconds(s.Compiled).UtcDateTime.ToString("yyyy-MM-dd") : null;
            return new ScriptSummary(s.Name.Length > 0 ? s.Name : name, p.Layer, p.Loose, s.Parent,
                s.Needs.ToList(), listens, sends, natives.Count > 0 ? natives : null, natives.Count > 0 ? compiled : null);
        }
        using (var meter = log.Part("parsing the scripts", winners.Count, "scripts"))
        Parallel.ForEach(winners, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, w =>
        {
            using var counted = meter.One();
            try
            {
                results.Add((w.Name, cache?.Get(w.Prov, () => Parse(w.Name, w.Prov)) ?? Parse(w.Name, w.Prov)));
            }
            catch (Exception e)
            {
                unreadable.Add($"scripts/{w.Name}.pex ({w.Prov.Layer}): {e.Message}");
            }
        });
        // two files can hold a script of the same name: their file names settle the order
        Scripts.AddRange(results.OrderBy(r => r.Script.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.File, StringComparer.Ordinal).Select(r => r.Script));
        Health.UnreadableFiles.AddRange(unreadable.OrderBy(x => x));
        log.Info($"scripts: {Scripts.Count:N0} parsed ({unreadable.Count} unreadable)");

        // type links: a script needs a type -> that type's providing layer
        var edgeSet = new HashSet<(string, string, string)>();
        foreach (var s in Scripts)
        {
            var missing = new List<string>();
            foreach (var t in s.Needs)
            {
                if (!provider.TryGetValue(t, out var to)) { missing.Add(t); continue; }
                if (!string.Equals(to, s.Layer, StringComparison.OrdinalIgnoreCase) && to != VirtualData.GameLayer)
                    if (edgeSet.Add((s.Layer, to, t))) Edges.Add(new DepEdge(s.Layer, to, "script", $"{s.Name} needs {t}"));
            }
            if (missing.Count > 0) Health.UnlinkedScripts.Add($"{s.Name} ({s.Layer}): missing {string.Join(", ", missing)}");
        }

        // mod events: listener layer <- sender layer
        var senders = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var listeners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var s in Scripts)
        {
            foreach (var e in s.Sends) (senders.TryGetValue(e, out var set) ? set : senders[e] = new(StringComparer.OrdinalIgnoreCase)).Add(s.Layer);
            foreach (var e in s.Listens) (listeners.TryGetValue(e, out var set) ? set : listeners[e] = new(StringComparer.OrdinalIgnoreCase)).Add(s.Layer);
        }
        foreach (var (ev, ls) in listeners)
        {
            if (!senders.TryGetValue(ev, out var ss)) continue;
            foreach (var l in ls)
                foreach (var snd in ss)
                    if (!string.Equals(l, snd, StringComparison.OrdinalIgnoreCase))
                        Edges.Add(new DepEdge(l, snd, "modevent", ev));
        }
        foreach (var (ev, ss) in senders)
            if (!listeners.ContainsKey(ev))
                Health.OrphanEvents.Add($"{ev} sent by {string.Join(", ", ss)} - no installed listener");
        log.Info($"dependencies: {Edges.Count:N0} edges; {Health.UnlinkedScripts.Count} scripts with missing types");
    }

    /// <summary>Mods that (directly or indirectly) depend on any of the given mods.</summary>
    public HashSet<string> DependentsOf(IEnumerable<string> mods)
    {
        var rev = Edges.GroupBy(e => e.To, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(e => e.From).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(mods);
        while (queue.Count > 0)
        {
            var m = queue.Dequeue();
            if (!rev.TryGetValue(m, out var deps)) continue;
            foreach (var d in deps)
                if (seen.Add(d)) queue.Enqueue(d);
        }
        return seen;
    }
}
