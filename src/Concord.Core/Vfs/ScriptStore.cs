using System.Collections.Concurrent;
using Concord.Core.Formats;

namespace Concord.Core.Vfs;

/// <summary>Reads and caches the WINNING compiled copy of a script by name (loose file or inside a loaded archive).
/// Names that resolve to nothing are remembered too, so "missing" is answered once per name.</summary>
public sealed class ScriptStore(VirtualData v)
{
    private readonly ConcurrentDictionary<string, PexScript?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Bsa> _archives = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _failures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names asked for that no layer provides.</summary>
    public SortedSet<string> Missing => new(_cache.Where(kv => kv.Value == null && !_failures.ContainsKey(kv.Key)).Select(kv => kv.Key),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Names that exist but could not be parsed, with the reason.</summary>
    public IReadOnlyDictionary<string, string> Unreadable => _failures;

    public bool Exists(string name) => v.Winner($"scripts/{name}.pex") != null;

    public PexScript? Get(string name) => _cache.GetOrAdd(name, Load);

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
