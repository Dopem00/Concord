using System.Collections.Concurrent;
using Concord.Core.Formats;

namespace Concord.Core.Vfs;

/// <summary>Reads and caches the WINNING compiled copy of a script by name (loose file or inside a loaded archive).
/// Names that resolve to nothing are remembered too, so "missing" is answered once per name. The scripts read last stay;
/// an older one is let go when nobody uses it and read again when asked for (a big list has 60,000, 600 MB parsed).</summary>
public sealed class ScriptStore(VirtualData v, int keep = 4096)
{
    private readonly ConcurrentDictionary<string, WeakReference<PexScript>?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly PexScript?[] _last = new PexScript?[keep];
    private int _reads;
    private readonly ConcurrentDictionary<string, Bsa> _archives = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _failures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names asked for that no layer provides.</summary>
    public SortedSet<string> Missing => new(_cache.Where(kv => kv.Value == null && !_failures.ContainsKey(kv.Key)).Select(kv => kv.Key),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Names that exist but could not be parsed, with the reason.</summary>
    public IReadOnlyDictionary<string, string> Unreadable => _failures;

    public bool Exists(string name) => v.Winner($"scripts/{name}.pex") != null;

    /// <summary>Whether a mod has the script's source text, compiled or not.</summary>
    public bool HasSource(string name) => v.Winner($"scripts/source/{name}.psc") != null || v.Winner($"source/scripts/{name}.psc") != null;

    public PexScript? Get(string name)
    {
        if (_cache.TryGetValue(name, out var known))
        {
            if (known == null) return null;
            if (known.TryGetTarget(out var kept)) return kept;
        }
        var s = Load(name);
        _cache[name] = s == null ? null : new WeakReference<PexScript>(s);
        if (s != null) _last[(uint)Interlocked.Increment(ref _reads) % _last.Length] = s;
        return s;
    }

    /// <summary>The winning compiled bytes, and the file's path when it is loose (null when it sits in an archive).</summary>
    public (byte[] Bytes, string? LoosePath)? Raw(string name)
    {
        var w = v.Winner($"scripts/{name}.pex");
        if (w == null) return null;
        if (w.Loose) return (File.ReadAllBytes(w.FullPath), w.FullPath);
        var bsa = _archives.GetOrAdd(w.FullPath, Bsa.Open);
        return (bsa.Read(bsa.Find(w.Archive!) ?? throw new InvalidDataException("entry not found in archive")), null);
    }

    private PexScript? Load(string name)
    {
        var w = v.Winner($"scripts/{name}.pex");
        if (w == null) return null;
        try
        {
            byte[] bytes;
            if (w.Loose) bytes = File.ReadAllBytes(w.FullPath);
            else
            {
                var bsa = _archives.GetOrAdd(w.FullPath, Bsa.Open);
                bytes = bsa.Read(bsa.Find(w.Archive!) ?? throw new InvalidDataException("entry not found in archive"));
            }
            return Pex.Parse(bytes);
        }
        catch (Exception e)
        {
            _failures[name] = e.Message;
            return null;
        }
    }
}
