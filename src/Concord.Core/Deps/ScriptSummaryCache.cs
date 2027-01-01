using System.Collections.Concurrent;
using System.Text;
using Concord.Core.Vfs;

namespace Concord.Core.Deps;

/// <summary>Remembers what the dependency graph needs from each compiled script by (its file, size, modification time; for
/// a script in an archive the archive's), so a second plugin check only parses the scripts that changed. Stored as
/// cache\script-summaries.bin in the workspace; safe to delete. Saving keeps only the scripts asked for in this run.
/// It cannot see a file rewritten with the same size and write time (as HcCheck.AssetKey).</summary>
public sealed class ScriptSummaryCache
{
    public const string FileName = "script-summaries.bin";
    private const uint Magic = 0x53534243; // "CBSS"
    /// <summary>Raise it when Pex.Parse, ModEvents or the summary changes what it says.</summary>
    private const int FormatVersion = 1;

    private sealed record Entry(string Stamp, ScriptSummary Script);

    private readonly Dictionary<string, Entry> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Entry> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _archives = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _path;
    private int _misses;
    public int Misses => _misses;

    private ScriptSummaryCache(string path) => _path = path;

    /// <summary>The cache in a workspace's cache folder; a missing, unreadable or older-format file starts it empty.
    /// fresh: start empty and only store (--force).</summary>
    public static ScriptSummaryCache Load(string cacheDir, bool fresh = false)
    {
        var c = new ScriptSummaryCache(Path.Combine(cacheDir, FileName));
        if (fresh || !File.Exists(c._path)) return c;
        try
        {
            using var br = new BinaryReader(new BufferedStream(File.OpenRead(c._path), 1 << 16), Encoding.UTF8);
            if (br.ReadUInt32() != Magic || br.ReadInt32() != FormatVersion) return c;
            // every name once: scripts share most of what they need
            var names = new string[br.ReadInt32()];
            for (var i = 0; i < names.Length; i++) names[i] = br.ReadString();
            string Name() => names[br.ReadInt32()];
            string? Maybe() => br.ReadInt32() is >= 0 and var i ? names[i] : null;
            List<string> Names() => Enumerable.Range(0, br.ReadInt32()).Select(_ => Name()).ToList();
            for (int n = br.ReadInt32(), i = 0; i < n; i++)
            {
                var (file, stamp) = (br.ReadString(), br.ReadString());
                c._known[file] = new Entry(stamp, new ScriptSummary(Name(), "", false, Maybe(), Names(), Names(), Names(),
                    br.ReadBoolean() ? Names() : null, Maybe()));
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException
                                      or IndexOutOfRangeException or ArgumentException)
        {
            c._known.Clear(); // a damaged cache is rebuilt from the scripts
        }
        return c;
    }

    /// <summary>The script's summary: from the cache when its file is unchanged, else from parse.</summary>
    public ScriptSummary Get(Provider p, Func<ScriptSummary> parse)
    {
        var file = p.Loose ? p.FullPath : p.FullPath + "|" + p.Archive;
        var stamp = p.Loose ? Stat(p.FullPath) : _archives.GetOrAdd(p.FullPath, Stat);
        if (_known.TryGetValue(file, out var e) && e.Stamp == stamp)
        {
            _used[file] = e;
            return e.Script with { Layer = p.Layer, Loose = p.Loose };
        }
        Interlocked.Increment(ref _misses);
        var s = parse();
        _used[file] = new Entry(stamp, s);
        return s;
    }

    private static string Stat(string path) => new FileInfo(path) is { Exists: true } fi ? $"{fi.Length} {fi.LastWriteTimeUtc.Ticks}" : "gone";

    /// <summary>Writes the file when the scripts are not the ones it holds. A failed write only costs the next run its hits.</summary>
    public void Save()
    {
        if (_misses == 0 && _used.Count == _known.Count) return;
        var names = new List<string>();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string s)
        {
            if (at.TryGetValue(s, out var i)) return i;
            names.Add(s);
            return at[s] = names.Count - 1;
        }
        using var body = new MemoryStream();
        using (var bw = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            void Names(List<string> l) { bw.Write(l.Count); foreach (var s in l) bw.Write(Id(s)); }
            bw.Write(_used.Count);
            foreach (var (file, e) in _used.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                bw.Write(file);
                bw.Write(e.Stamp);
                bw.Write(Id(e.Script.Name));
                bw.Write(e.Script.Parent is { } parent ? Id(parent) : -1);
                Names(e.Script.Needs);
                Names(e.Script.Listens);
                Names(e.Script.Sends);
                bw.Write(e.Script.Natives != null);
                if (e.Script.Natives is { } natives) Names(natives);
                bw.Write(e.Script.Compiled is { } compiled ? Id(compiled) : -1);
            }
        }
        var tmp = _path + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var bw = new BinaryWriter(new BufferedStream(File.Create(tmp), 1 << 16), Encoding.UTF8))
            {
                bw.Write(Magic);
                bw.Write(FormatVersion);
                bw.Write(names.Count);
                foreach (var n in names) bw.Write(n);
                bw.Write(body.GetBuffer(), 0, (int)body.Length);
            }
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
