using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.Clash;

/// <summary>Which plugins have which record, for the active plugins of a profile. Open reads every record header (from the
/// cache where the plugin did not change), makes the chains and lets the headers go; record bodies are read one by one when a
/// rule asks (Read). Dispose closes the plugin files. Nothing in the MO2 instance is written.
/// A plugin that is missing, unreadable or cut off is in no chain and is named in NotChecked.</summary>
public sealed class ClashIndex : IClashSource, IDisposable
{
    internal const int Threads = 8;
    private const uint MaxBody = 1u << 28; // a record that says it unpacks to more is damaged

    private readonly XfixLoadOrder _lo;
    private readonly List<ClashPlugin> _plugins = [];
    private readonly List<ClashProblem> _problems = [];
    private readonly Dictionary<int, IReadOnlyList<Provider>> _textFiles = []; // localized plugin -> its string files
    private readonly ConcurrentDictionary<int, Lazy<List<TextTable>>> _texts = new();
    private readonly ConcurrentDictionary<int, Lazy<SafeFileHandle?>> _files = new();
    private readonly ConcurrentDictionary<(int Plugin, uint FormId), byte> _unread = new();
    private readonly ConcurrentQueue<string> _warnings = new();
    // where each plugin's own records with a name start, by FormID; names read so far
    private readonly (uint[] Ids, uint[] At)[] _named;
    private readonly int _skyrim = -1;
    /// <summary>Per plugin: its own records' ids below 0x800, the range of the game's own forms.</summary>
    private readonly HashSet<uint>[] _low;
    private readonly ConcurrentDictionary<ulong, string?> _names = new();

    public IReadOnlyList<ClashPlugin> Plugins => _plugins;
    public ClashChains Chains { get; }
    /// <summary>Record headers in all checked plugins.</summary>
    public int Records { get; }
    /// <summary>One value for the active plugins, their order, mods and content. Another value: the list changed since.</summary>
    public string ListKey { get; }
    /// <summary>Plugins whose headers came from the cache, and those read from the file.</summary>
    public int FromCache { get; }
    public int FromFile { get; }
    /// <summary>Things that went wrong without costing a record: a cache that could not be saved, texts not found.</summary>
    public IReadOnlyCollection<string> Warnings => _warnings;

    public IReadOnlyCollection<ClashProblem> NotChecked =>
        [.. _problems, .. _unread.Keys.GroupBy(k => k.Plugin).OrderBy(g => g.Key).Select(g => new ClashProblem(_plugins[g.Key].Name,
            _plugins[g.Key].Mod, g.Count() == 1 ? "One record could not be read." : $"{g.Count()} records could not be read.", g.Count()))];

    /// <summary>One active plugin as MO2 gives it: Path "" when no mod has the file. Texts: the string files a localized plugin
    /// would use, null when they were not looked up.</summary>
    public sealed record Active(string Name, string Mod, string Path, IReadOnlyList<Provider>? Texts = null);

    /// <summary>All the index needs of the virtual Data folder. That one takes more memory than the index: let it go before Open.</summary>
    public static List<Active> ActivePlugins(Profile profile, VirtualData v)
    {
        var language = Language(profile);
        return [.. VirtualData.ActivePluginsInOrder(profile, v).Select(n =>
        {
            var stem = "strings/" + Path.GetFileNameWithoutExtension(n) + "_";
            var texts = new[] { ".strings", ".dlstrings", ".ilstrings" }
                .Select(ext => v.Winner(stem + language + ext) ?? v.Winner(stem + "english" + ext)).OfType<Provider>().ToList();
            return v.Winner(n) is { Loose: true } w ? new Active(n, w.Layer, w.FullPath, texts) : new Active(n, "", "", texts);
        })];
    }

    /// <summary>The index of the list ActivePlugins gave.</summary>
    public static ClashIndex Open(Workspace ws, IReadOnlyList<Active> active, HashCache hashes, RunLog? log = null)
    {
        // hand back what the virtual Data folder used, so the two do not add up to the peak
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        var index = new ClashIndex(active, hashes, ClashFiles.Cache(ws), VirtualData.TakesLight(ws.OpenProfile(new Instance(ws.Config.Instance))));
        hashes.SaveIfChanged();
        log?.Info($"record clashes: {index.Records:N0} records in {index.Plugins.Count(p => p.Checked):N0} plugins ({index.FromFile:N0} read again), " +
                  $"{index.Chains.Count:N0} records in two or more" + (index._problems.Count > 0 ? $"; {index._problems.Count} not checked" : ""));
        foreach (var w in index.Warnings) log?.Warn(w);
        return index;
    }

    /// <summary>cache: the header cache file, null for none.</summary>
    internal ClashIndex(IReadOnlyList<Active> active, HashCache hashes, string? cache, bool takesLight = true)
    {
        _cache = cache;
        _lo = XfixLoadOrder.Build(active.Select(a => (a.Name, a.Path)), takesLight);
        var byName = new Dictionary<string, Active>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in active)
        {
            byName[a.Name] = a;
            if (_lo.IndexOf(a.Name) < 0) _problems.Add(new ClashProblem(a.Name, a.Mod, WhyNoHeader(a.Path)));
        }

        var n = _lo.Plugins.Count;
        var keys = new string[n];
        var why = new string?[n];
        var many = new ParallelOptions { MaxDegreeOfParallelism = Threads };
        Parallel.For(0, n, many, i =>
        {
            try { keys[i] = ContentKey(hashes, _lo.Plugins[i].Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { (keys[i], why[i]) = ("", CannotOpen(e)); }
        });

        var known = cache == null ? [] : ClashCache.Load(cache, keys.Where(k => k != "").ToHashSet());
        var files = new ClashFile?[n];
        int read = 0, changing = 0;
        Parallel.For(0, n, many, i =>
        {
            if (keys[i] == "" || known.TryGetValue(keys[i], out files[i])) return;
            try
            {
                files[i] = Scan(_lo.Plugins[i].Path);
                Interlocked.Increment(ref read);
                // written to while it was read: good for this answer, not for the cache
                if (ContentKey(hashes, _lo.Plugins[i].Path) != keys[i]) { keys[i] = ""; Interlocked.Increment(ref changing); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { (files[i], why[i]) = (null, CannotOpen(e)); }
        });
        (FromFile, FromCache) = (read, files.Count(f => f != null) - read);
        if (cache != null && read > changing)
        {
            var keep = new Dictionary<string, ClashFile>(StringComparer.Ordinal);
            for (var i = 0; i < n; i++) if (keys[i] != "" && files[i] is { } f) keep[keys[i]] = f;
            try { ClashCache.Save(cache, keep); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _warnings.Enqueue($"the record headers could not be kept for next time ({e.Message.TrimEnd('.')})");
            }
        }

        _skyrim = _lo.IndexOf("Skyrim.esm");
        // a plugin's own records carry its number of masters in the top byte
        _low = [.. files.Select((f, i) => f == null ? [] : f.Heads.Where(h => h.FormId >> 24 >= _lo.Plugins[i].Masters.Length)
            .Select(h => h.FormId & (_lo.Plugins[i].Light ? 0xFFFu : 0xFFFFFFu)).Where(id => id < 0x800).ToHashSet())];

        var heads = new ClashHead[]?[n];
        for (var i = 0; i < n; i++)
        {
            var (x, f) = (_lo.Plugins[i], files[i]);
            var mod = byName[x.Name].Mod;
            if (f is { Damaged: true }) why[i] = $"The file is cut off or damaged after {f.Heads.Length:N0} records.";
            if (why[i] is { } w) _problems.Add(new ClashProblem(x.Name, mod, w));
            else heads[i] = f!.Heads;
            _plugins.Add(new ClashPlugin(i, x.Name, mod, x.Path, x.Light, ((f?.Flags ?? 0) & EspHeader.FlagLocalized) != 0, [.. x.MasterNames],
                x.Masters, new FileInfo(x.Path) is { Exists: true } fi ? fi.Length : 0, keys[i], heads[i]?.Length ?? 0, heads[i] != null));
            // records of a plugin that is not there belong to nothing this index knows
            if (heads[i] is { } h && x.Masters.Contains(-1) && h.Count(r => r.FormId != 0 && Resolve(i, r.FormId) == XfixLoadOrder.None) is > 0 and var lost)
                _problems.Add(new ClashProblem(x.Name, mod, "These records belong to a plugin that is not loaded or not readable: " +
                    string.Join(", ", x.MasterNames.Where((_, m) => x.Masters[m] < 0)) + ".", lost));
        }
        _named = new (uint[], uint[])[n];
        Parallel.For(0, n, many, i => _named[i] = Named(i, heads[i] ?? []));
        Records = heads.Sum(h => h?.Length ?? 0);
        Chains = ClashChains.Build(heads, Resolve);
        ListKey = Hashing.Lines(active.Select(a => $"{a.Name}|{a.Mod}|{(_lo.IndexOf(a.Name) is >= 0 and var i ? keys[i] : "")}"));

        foreach (var p in _plugins.Where(p => p.Localized && p.Checked))
        {
            if (byName[p.Name].Texts is not { } texts) continue;
            _textFiles[p.Index] = texts;
            if (texts.Count == 0) _warnings.Enqueue($"{p.Name}: its text files were not found, so its names are missing");
        }
    }

    /// <summary>The plugin's content hash. Hashing reads only the ends of a file over 64 MiB, so there the time of the last
    /// change is part of it: an edit in the middle must not find the old headers.</summary>
    private static string ContentKey(HashCache hashes, string path)
    {
        var fi = new FileInfo(path);
        var hash = hashes.Get(path, fi.Length, fi.LastWriteTimeUtc.Ticks);
        return fi.Length > Hashing.BigFile ? $"{hash}-{fi.LastWriteTimeUtc.Ticks:x}" : hash;
    }

    private static string CannotOpen(Exception e) => "The file could not be opened: " + e.Message;

    /// <summary>Why the load order left a plugin out.</summary>
    private static string WhyNoHeader(string path)
    {
        if (!File.Exists(path)) return "Its file is not there: the mod is off or was removed.";
        try { EspHeader.Read(path); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { return "The file is not a Skyrim plugin, or its start is damaged."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return CannotOpen(e); }
        return "The file could not be opened a moment ago. Read again.";
    }

    /// <summary>Every record header of the file, bodies skipped (the file is mapped, so skipped parts are mostly not read).</summary>
    internal static ClashFile Scan(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var len = fs.Length;
        if (len < 24) return new ClashFile(0, true, []);
        using var map = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
        using var view = map.CreateViewAccessor(0, len, MemoryMappedFileAccess.Read);
        uint U(long at) => view.ReadUInt32(at);
        var flags = U(8);
        if (U(0) != EspRecords.Tes4) return new ClashFile(flags, true, []);
        var heads = new List<ClashHead>((int)Math.Min(len / 128, 1 << 20));
        ClashFile Done(bool damaged) => new(flags, damaged, [.. heads]);

        var groups = new Stack<(long End, int Type, uint Label)>();
        // the innermost cell or topic and the worldspace, worked out once per group
        uint parent = 0, world = 0;
        var kind = 0;
        void Where()
        {
            (parent, world, kind) = (0, 0, 0);
            foreach (var g in groups)
                if (g.Type is >= 6 and <= 10) { if (kind == 0) (parent, kind) = (g.Label, g.Type); }
                else if (g.Type == 1) { world = g.Label; break; }
        }

        var pos = 24L + U(4);
        while (pos < len)
        {
            if (groups.Count > 0 && pos >= groups.Peek().End)
            {
                while (groups.Count > 0 && pos >= groups.Peek().End) groups.Pop();
                Where();
            }
            if (pos + 24 > len) return Done(true);
            uint sig = U(pos), size = U(pos + 4);
            if (sig == EspRecords.Grup)
            {
                if (size < 24 || pos + size > len) return Done(true);
                groups.Push((pos + size, view.ReadInt32(pos + 12), U(pos + 8)));
                Where();
                pos += 24;
                continue;
            }
            if (pos + 24 + size > len) return Done(true);
            heads.Add(new ClashHead(U(pos + 12), sig, U(pos + 8), (uint)pos, size, parent, world, kind));
            pos += 24L + size;
        }
        return Done(pos > len);
    }

    // ------------------------------------------------------------ ids

    /// <summary>XfixLoadOrder.Resolve, with the id of a light plugin's own record cut to its three digits: the game and xEdit
    /// ignore the digits above them. An id below 0x800 with no master byte that the first master has no record for is a form of
    /// the game itself (the player is 00000014 in every file, whatever its masters are): Skyrim.esm's.</summary>
    public ulong Resolve(int plugin, uint raw)
    {
        if (raw is > 0 and < 0x800 && _skyrim >= 0 && (_lo.Plugins[plugin].Masters is [var first, ..] ? first : plugin) is var owner &&
            owner >= 0 && owner != _skyrim && !_low[owner].Contains(raw)) return XfixLoadOrder.Key(_skyrim, raw);
        var key = _lo.Resolve(plugin, raw);
        return key != XfixLoadOrder.None && _lo.Plugins[XfixLoadOrder.PluginOf(key)].Light ? key & ~0xFFF000UL : key;
    }

    public string Id(ulong key) => _lo.HouseCarlId(key);
    public string FormId(ulong key) => _lo.FormKey(key);

    // ------------------------------------------------------------ records only one plugin has

    // the headers the chains let go, sorted by FormID; read again for the few plugins a story asks about
    private readonly ConcurrentDictionary<int, Lazy<ClashHead[]>> _heads = new();
    private readonly string? _cache;

    private ClashHead[] HeadsOf(int plugin) => _heads.GetOrAdd(plugin, p => new(() =>
    {
        var x = _plugins[p];
        if (!x.Checked) return [];
        try
        {
            var file = _cache != null && x.Hash != "" && ClashCache.Load(_cache, new HashSet<string> { x.Hash }).TryGetValue(x.Hash, out var kept) ? kept : Scan(x.Path);
            var heads = (ClashHead[])file.Heads.Clone();
            Array.Sort(heads, (a, b) => a.FormId.CompareTo(b.FormId));
            return heads;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    })).Value;

    public ClashLink? Find(ulong key) => All(key) is { Length: > 0 } all ? all[^1] : null;

    public ClashLink[] All(ulong key)
    {
        if (key == XfixLoadOrder.None) return [];
        if (Chains.Find(key) is { } chain) return chain.Links;
        var p = XfixLoadOrder.PluginOf(key);
        if (_lo.RawIn(p, key) is not { } raw) return [];
        var heads = HeadsOf(p);
        int lo = 0, hi = heads.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (heads[mid].FormId == raw) return [new ClashLink(p, heads[mid])];
            if (heads[mid].FormId < raw) lo = mid + 1;
            else hi = mid - 1;
        }
        return [];
    }

    public IEnumerable<ClashLink> OfType(int plugin, string type)
    {
        var sig = EspRecords.Sig(type);
        return HeadsOf(plugin).Where(h => h.Sig == sig).Select(h => new ClashLink(plugin, h));
    }

    /// <summary>The load order behind the keys, for code that writes a plugin (RawIn).</summary>
    public XfixLoadOrder LoadOrder => _lo;

    /// <summary>A mod's checked plugins, as ClashChains.SharedBy wants them.</summary>
    public HashSet<int> PluginsOf(string mod) =>
        [.. _plugins.Where(p => p.Checked && p.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(p => p.Index)];

    // ------------------------------------------------------------ bodies and texts

    public EspRecord? Read(ClashLink link)
    {
        var h = link.Head;
        try
        {
            if (_files.GetOrAdd(link.Plugin, p => new(() => OpenPlugin(p))).Value is { } file)
            {
                var raw = new byte[24L + h.Size];
                int got = 0, n;
                while (got < raw.Length && (n = RandomAccess.Read(file, raw.AsSpan(got), (long)h.Offset + got)) > 0) got += n;
                uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(at));
                // the same header as when it was indexed: otherwise the file was replaced since
                if (got == raw.Length && U(0) == h.Sig && U(4) == h.Size && U(8) == h.Flags && U(12) == h.FormId &&
                    (!h.Compressed || h.Size >= 4 && U(24) <= MaxBody) &&
                    EspRecords.Body(raw.AsSpan(24), h.Compressed) is { } body && (!h.Compressed || body.Length == U(24)))
                    return new EspRecord
                    {
                        Sig = h.Sig, Flags = h.Flags, FormId = h.FormId, Body = body, ParentCell = h.Group == 7 ? 0 : h.Parent,
                        ParentWorld = h.World, ChildGroup = h.Group is 8 or 9 or 10 ? h.Group : 0,
                        FormVersion = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(20)),
                        Version2 = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(22)),
                    };
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _unread[(link.Plugin, h.FormId)] = 0;
        return null;
    }

    private SafeFileHandle? OpenPlugin(int p)
    {
        try { return File.OpenHandle(_plugins[p].Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static readonly HashSet<string> Nameless = ["REFR", "ACHR", "LAND", "NAVM", "NAVI", "INFO", "PGRE", "PHZD", "PMIS", "TES4"];

    private (uint[] Ids, uint[] At) Named(int plugin, ClashHead[] heads)
    {
        var skip = Nameless.Select(EspRecords.Sig).ToHashSet();
        var own = heads.Where(h => !skip.Contains(h.Sig) && Resolve(plugin, h.FormId) is var k && k != XfixLoadOrder.None && XfixLoadOrder.PluginOf(k) == plugin).ToArray();
        var (ids, at) = (own.Select(h => h.FormId & 0xFFFFFF).ToArray(), own.Select(h => h.Offset).ToArray());
        Array.Sort(ids, at);
        return (ids, at);
    }

    /// <summary>The name as the last plugin gives it, else the one of the plugin that made the record.</summary>
    public string? Name(ulong key) => _names.GetOrAdd(key, k =>
    {
        if (Chains.Find(k) is { } chain)
            return Nameless.Contains(chain.Type) ? null : Read(chain.Winner) is { } r ? NameIn(chain.Winner.Plugin, r.Subs()) : null;
        var plugin = XfixLoadOrder.PluginOf(k);
        if (plugin >= _named.Length) return null;
        var (ids, at) = _named[plugin];
        var number = (uint)(k & 0xFFFFFF);
        if (Array.BinarySearch(ids, number) is not (>= 0 and var i) || _files.GetOrAdd(plugin, p => new(() => OpenPlugin(p))).Value is not { } file) return null;
        try
        {
            var head = new byte[24];
            if (RandomAccess.Read(file, head, at[i]) != 24) return null;
            uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(o));
            return (U(12) & 0xFFFFFF) == number || _lo.Plugins[plugin].Light
                ? Read(new ClashLink(plugin, new ClashHead(U(12), U(0), U(8), at[i], U(4), 0, 0, 0))) is { } r ? NameIn(plugin, r.Subs()) : null
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    });

    private string? NameIn(int plugin, IEnumerable<(uint Sig, ReadOnlyMemory<byte> Data)> subs)
    {
        string? editorId = null;
        foreach (var (sig, data) in subs)
            if (sig == EspRecords.Sig("EDID")) editorId = EspRecords.ZString(data.Span);
            else if (sig == EspRecords.Sig("FULL"))
            {
                var name = data.Length == 4 && _plugins[plugin].Localized ? Text(plugin, BinaryPrimitives.ReadUInt32LittleEndian(data.Span)) : ClashFields.Decode(data.Span);
                if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
            }
        return editorId is { Length: > 0 } ? editorId : null;
    }

    public string? Text(int plugin, uint stringId)
    {
        if (stringId == 0) return "";
        foreach (var t in _texts.GetOrAdd(plugin, p => new(() => LoadTexts(p))).Value)
            if (t.Find(stringId) is { } s) return s;
        return null;
    }

    private List<TextTable> LoadTexts(int plugin)
    {
        var tables = new List<TextTable>();
        foreach (var f in _textFiles.GetValueOrDefault(plugin) ?? [])
            try
            {
                byte[]? data = null;
                if (f.Loose) data = File.ReadAllBytes(f.FullPath);
                else if (Bsa.Open(f.FullPath) is var bsa && bsa.Find(f.Archive!) is { } e) data = bsa.Read(e);
                if (data != null) tables.Add(new TextTable(data, !(f.Archive ?? f.FullPath).EndsWith(".strings", StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _warnings.Enqueue($"{_plugins[plugin].Name}: a text file could not be read ({e.Message.TrimEnd('.')})");
            }
        return tables;
    }

    /// <summary>One .strings / .dlstrings / .ilstrings file: count, size, (id, offset) pairs, texts. In the last two a text has
    /// its length in front. Texts are decoded when asked for: UTF-8, or Windows-1252 where that is not valid.</summary>
    private sealed class TextTable
    {
        private static readonly UTF8Encoding Strict = new(false, true);
        private readonly byte[] _data;
        private readonly Dictionary<uint, uint> _at = [];
        private readonly long _texts;

        public TextTable(byte[] data, bool lengths)
        {
            _data = data;
            if (data.Length < 8) return;
            var count = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data), (uint)(data.Length - 8) / 8);
            _texts = 8 + 8L * count + (lengths ? 4 : 0);
            var pairs = MemoryMarshal.Cast<byte, uint>(data.AsSpan(8, (int)count * 8));
            for (var i = 0; i < pairs.Length; i += 2) _at[pairs[i]] = pairs[i + 1];
        }

        public string? Find(uint id)
        {
            if (!_at.TryGetValue(id, out var offset) || _texts + offset >= _data.Length) return null;
            var text = _data.AsSpan((int)(_texts + offset));
            if (text.IndexOf((byte)0) is >= 0 and var end) text = text[..end];
            try { return Strict.GetString(text); }
            catch (DecoderFallbackException) { return EspRecords.ZString(text); }
        }
    }

    /// <summary>sLanguage from the profile's main INI, or the game's.</summary>
    private static string Language(Profile profile)
    {
        var ini = new[] { Path.Combine(profile.Path, profile.Instance.MainIni), Path.Combine(UserFolders.MyGames(profile.Instance), profile.Instance.MainIni) }.FirstOrDefault(File.Exists);
        try { return ini != null && IniFile.Load(ini).Get("General", "sLanguage") is { Length: > 0 } l ? l.Trim().ToLowerInvariant() : "english"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "english"; }
    }

    // ------------------------------------------------------------ the key of an answer

    /// <summary>What a verdict over these chains depends on, as one value: the plugins in the chains and those their records
    /// belong to (content, mod, order, number in the FormID, which masters are loaded), their text files, and what the caller
    /// adds: ModGroup files with their content, the names taken as generated, and every other plugin or setting its rules looked
    /// at. Null when one plugin has no hash: judge again.</summary>
    public string? VerdictKey(IEnumerable<ClashChain> chains, int ruleVersion, IEnumerable<string> extra)
    {
        var used = new SortedSet<int>();
        foreach (var c in chains)
        {
            used.Add(XfixLoadOrder.PluginOf(c.Key));
            foreach (var l in c.Links) used.Add(l.Plugin);
        }
        var lines = new List<string> { "rules " + ruleVersion };
        foreach (var p in used.Select(i => _plugins[i]))
        {
            if (p.Hash == "") return null;
            lines.Add($"plugin {p.Name}|{p.Mod}|{p.Hash}|{_lo.Plugins[p.Index].LoadOrderPrefix:x}|{string.Concat(p.MasterIndexes.Select(m => m < 0 ? '0' : '1'))}");
            foreach (var t in _textFiles.GetValueOrDefault(p.Index) ?? [])
                lines.Add(new FileInfo(t.FullPath) is { Exists: true } fi ? $"text {t.FullPath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}" : $"text {t.FullPath}");
        }
        lines.AddRange(extra);
        return Hashing.Lines(lines);
    }

    public void Dispose()
    {
        foreach (var f in _files.Values) if (f.IsValueCreated) f.Value?.Dispose();
        _files.Clear();
    }
}
