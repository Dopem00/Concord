using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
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

/// <summary>A record outside the cells: what an object is placed from, a region, a texture, a worldspace.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct PlaceHead(uint FormId, uint Sig, uint Flags, uint Offset, uint Size);

/// <summary>One cell of one plugin. Kids: the group with its ground, objects and navmeshes, 0 when it has none. Edid, Full:
/// numbers into PlaceFile.Texts, -1 for none; FullId: a localized plugin's string id.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct PlaceCell(uint FormId, uint Flags, uint Offset, uint Size, uint World, uint KidsAt, uint KidsSize,
    uint Location, int X, int Y, int Kind, int Edid, int Full, uint FullId)
{
    /// <summary>NoGrid: a worldspace's own cell, which holds what is kept with the worldspace.</summary>
    public const int Inside = 0, Outside = 1, NoGrid = 2;
    public ClashHead Head => new(FormId, EspRecords.Cell, Flags, Offset, Size, 0, World, 0);
}

/// <summary>An object kept with its worldspace, not with a cell: it belongs to the cell it stands in.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct PlaceFar(uint FormId, uint Sig, uint Flags, uint Offset, uint Size, uint World, int X, int Y)
{
    public ClashHead Head => new(FormId, Sig, Flags, Offset, Size, 0, World, 8);
}

/// <summary>Something with a name that is no cell: a map marker (Sig XMRK, with World, X, Y), a location or a worldspace.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct PlaceName(uint FormId, uint Sig, uint World, int X, int Y, int Edid, int Full, uint FullId);

/// <summary>What one plugin says about places, as read once. Heads are sorted by FormId.</summary>
internal sealed record PlaceFile(uint Flags, bool Damaged, PlaceHead[] Heads, PlaceCell[] Cells, PlaceFar[] Far, PlaceName[] Names, string[] Texts);

/// <summary>Where every cell of the list is, much smaller than the whole ClashIndex: a group with a cell's objects is only
/// noted, and read when a question is about that cell. Kept between runs in cache\places.bin by path, size and time (safe to
/// delete). It answers IClashSource, so ClashFields compares and names the records.</summary>
public sealed class PlaceIndex : IClashSource, IDisposable
{
    private readonly XfixLoadOrder _lo;
    private readonly ClashPlugin[] _plugins;
    private readonly PlaceFile?[] _files;
    private readonly List<ClashProblem> _problems = [];
    private readonly ConcurrentDictionary<(int Plugin, uint FormId), byte> _unread = new();
    private readonly ConcurrentDictionary<int, Lazy<SafeFileHandle?>> _open = new();
    private readonly ConcurrentDictionary<int, Lazy<Dictionary<uint, string>>> _texts = new();
    private readonly ConcurrentDictionary<ulong, string?> _names = new();
    private readonly ConcurrentDictionary<int, ConcurrentDictionary<uint, byte[]>> _blocks = new();
    private readonly Dictionary<int, IReadOnlyList<Provider>> _textFiles = [];
    private readonly HashSet<uint>[] _low;
    private readonly int _skyrim;
    private readonly string _language;

    private static int Threads => Math.Clamp(Environment.ProcessorCount, 1, 8);

    /// <summary>Plugins whose file was read in this run; the others came from the cache.</summary>
    public int ReadAgain { get; }

    public static string CacheFile(Workspace ws) => Path.Combine(ws.CacheDir, "places.bin");

    /// <summary>The active plugins Open left out.</summary>
    public IReadOnlyList<string> LeftOut { get; private set; } = [];

    /// <summary>The active plugins of the profile, as MO2 would show them to the game. without: plugins to leave out.</summary>
    public static PlaceIndex Open(Workspace ws, Profile profile, RunLog? log = null, Func<string, bool>? without = null)
    {
        var (_, top) = ClashScan.Take(profile);
        var active = ClashIndex.ActivePlugins(profile, top);
        var i = new PlaceIndex(without == null ? active : [.. active.Where(a => !without(a.Name))], CacheFile(ws), Language(profile), VirtualData.TakesLight(profile));
        i.LeftOut = without == null ? [] : [.. active.Where(a => a.Path != "" && without(a.Name)).Select(a => a.Name)];
        log?.Info($"places: {i._plugins.Length:N0} plugins ({i.ReadAgain:N0} read again)" + (i._problems.Count > 0 ? $"; {i._problems.Count} not checked" : ""));
        return i;
    }

    /// <summary>sLanguage from the profile's main INI, or the game's.</summary>
    private static string Language(Profile profile)
    {
        var ini = new[] { Path.Combine(profile.Path, profile.Instance.MainIni), Path.Combine(UserFolders.MyGames(profile.Instance), profile.Instance.MainIni) }.FirstOrDefault(File.Exists);
        try { return ini != null && IniFile.Load(ini).Get("General", "sLanguage") is { Length: > 0 } l ? l.Trim().ToLowerInvariant() : "english"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "english"; }
    }

    /// <summary>cache: the file kept between runs, null for none.</summary>
    internal PlaceIndex(IReadOnlyList<ClashIndex.Active> active, string? cache, string language = "english", bool takesLight = true)
    {
        _language = language;
        _lo = XfixLoadOrder.Build(active.Select(a => (a.Name, a.Path)), takesLight);
        var byName = new Dictionary<string, ClashIndex.Active>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in active)
        {
            byName[a.Name] = a;
            if (_lo.IndexOf(a.Name) < 0)
                _problems.Add(new ClashProblem(a.Name, a.Mod, File.Exists(a.Path) ? "The file could not be read as a Skyrim plugin." : "Its file is not there: the mod is off or was removed."));
        }

        var n = _lo.Plugins.Count;
        _files = new PlaceFile?[n];
        _plugins = new ClashPlugin[n];
        var keys = new string[n];
        var sizes = new long[n];
        for (var i = 0; i < n; i++)
        {
            var f = new FileInfo(_lo.Plugins[i].Path);
            sizes[i] = f.Exists ? f.Length : 0;
            keys[i] = $"{f.FullName.ToLowerInvariant()}|{sizes[i]}|{f.LastWriteTimeUtc.Ticks}";
        }
        var kept = cache == null ? [] : PlaceCache.Load(cache, keys.ToHashSet(StringComparer.Ordinal));
        var why = new string?[n];
        var again = 0;
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = Threads }, i =>
        {
            if (kept.TryGetValue(keys[i], out var k)) { _files[i] = k; return; }
            try
            {
                _files[i] = Scan(_lo.Plugins[i].Path);
                Interlocked.Increment(ref again);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why[i] = "The file could not be opened: " + e.Message; }
        });
        ReadAgain = again;
        if (cache != null && again > 0)
            PlaceCache.Save(cache, [.. Enumerable.Range(0, n).Where(i => _files[i] != null).DistinctBy(i => keys[i]).Select(i => (keys[i], _files[i]!))]);
        for (var i = 0; i < n; i++)
        {
            var (p, f) = (_lo.Plugins[i], _files[i]);
            var a = byName[p.Name];
            if (f is { Damaged: true }) why[i] = "The file breaks off in the middle.";
            if (why[i] is { } w) { _problems.Add(new ClashProblem(p.Name, a.Mod, w)); _files[i] = null; }
            _plugins[i] = new ClashPlugin(i, p.Name, a.Mod, p.Path, p.Light, f != null && (f.Flags & 0x80) != 0, [.. p.MasterNames], p.Masters,
                sizes[i], "", f?.Heads.Length ?? 0, _files[i] != null);
            if (a.Texts is { Count: > 0 } t) _textFiles[i] = t;
            // cells in the world of a master that is not there: Cells() leaves them out
            var lost = (_files[i]?.Cells ?? []).Where(c => c.World != 0 && Own(i, c.World) == XfixLoadOrder.None).Select(c => (int)(c.World >> 24)).ToList();
            if (lost.Count > 0)
                _problems.Add(new ClashProblem(p.Name, a.Mod, $"{(lost.Count == 1 ? "1 of its places is" : $"{lost.Count:N0} of its places are")} in a world of {string.Join(", ", lost.Distinct().Select(m => p.MasterNames.ElementAtOrDefault(m) ?? "a master"))}, which your list does not load.", lost.Count));
        }
        _skyrim = _lo.IndexOf("Skyrim.esm");
        _low = [.. _files.Select((f, i) => f == null ? [] : f.Heads.Select(h => h.FormId).Concat(f.Cells.Select(c => c.FormId)).Concat(f.Far.Select(r => r.FormId))
            .Where(id => id >> 24 >= _lo.Plugins[i].Masters.Length).Select(id => id & (_lo.Plugins[i].Light ? 0xFFFu : 0xFFFFFFu)).Where(id => id < 0x800).ToHashSet())];
    }

    // ------------------------------------------------------------ reading a plugin

    private static readonly uint Edid = EspRecords.Sig("EDID"), Full = EspRecords.Sig("FULL"), Data = EspRecords.Sig("DATA"), Xclc = EspRecords.Sig("XCLC"),
        Xlcn = EspRecords.Sig("XLCN"), Lctn = EspRecords.Sig("LCTN"), Dial = EspRecords.Sig("DIAL"), Navi = EspRecords.Sig("NAVI");
    internal static readonly uint Marker = EspRecords.Sig("XMRK");

    /// <summary>No spot is known.</summary>
    internal const int Nowhere = int.MinValue;

    /// <summary>The cell a spot is in: a cell is 4,096 units wide.</summary>
    internal static int Grid(float at) => float.IsFinite(at) && MathF.Abs(at) < 1e8f ? (int)MathF.Floor(at / 4096f) : Nowhere;

    internal static PlaceFile Scan(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var len = fs.Length;
        if (len < 24) return new PlaceFile(0, true, [], [], [], [], []);
        using var map = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
        using var view = map.CreateViewAccessor(0, len, MemoryMappedFileAccess.Read);
        uint U(long at) => view.ReadUInt32(at);
        var flags = U(8);
        var localized = (flags & 0x80) != 0;
        List<PlaceHead> heads = [];
        List<PlaceCell> cells = [];
        List<PlaceFar> far = [];
        List<PlaceName> names = [];
        List<string> texts = [];
        PlaceFile Done(bool damaged)
        {
            heads.Sort((a, b) => a.FormId.CompareTo(b.FormId));
            return new PlaceFile(flags, damaged, [.. heads], [.. cells], [.. far], [.. names], [.. texts]);
        }
        if (U(0) != EspRecords.Tes4) return Done(true);

        int Keep(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return -1;
            texts.Add(s.Trim());
            return texts.Count - 1;
        }
        EspRecord? Body(long at, uint size, uint recordFlags)
        {
            var raw = new byte[size];
            view.ReadArray(at + 24, raw, 0, raw.Length);
            return EspRecords.Body(raw, (recordFlags & EspRecord.FlagCompressed) != 0) is { } b ? new EspRecord { Body = b } : null;
        }
        (int Edid, int Full, uint FullId) Called(EspRecord? r)
        {
            var full = r?.Sub(Full);
            var byId = localized && full is { Length: 4 };
            return (Keep(r?.Text(Edid)), full is { } f && !byId ? Keep(ClashFields.Decode(f.Span)) : -1,
                byId ? BinaryPrimitives.ReadUInt32LittleEndian(full!.Value.Span) : 0);
        }

        var groups = new Stack<(long End, int Type, uint Label)>();
        var pos = 24L + U(4);
        while (pos < len)
        {
            while (groups.Count > 0 && pos >= groups.Peek().End) groups.Pop();
            if (pos + 24 > len) return Done(true);
            uint sig = U(pos), size = U(pos + 4);
            if (sig == EspRecords.Grup)
            {
                if (size < 24 || pos + size > len) return Done(true);
                var label = U(pos + 8);
                var type = view.ReadInt32(pos + 12);
                // topics and the navmesh map say nothing about a place; a cell's own group is noted and read when asked for
                var skip = type == 0 && (label == Dial || label == Navi);
                if (type == 6 && cells.Count > 0 && cells[^1].FormId == label && cells[^1].Kind != PlaceCell.NoGrid)
                {
                    cells[^1] = cells[^1] with { KidsAt = (uint)pos + 24, KidsSize = size - 24 };
                    skip = true;
                }
                if (!skip) groups.Push((pos + size, type, label));
                pos += skip ? size : 24;
                continue;
            }
            if (pos + 24 + size > len) return Done(true);
            uint recordFlags = U(pos + 8), id = U(pos + 12), world = 0;
            var inCell = false;
            foreach (var g in groups)
                if (g.Type is >= 6 and <= 10) inCell = true;
                else if (g.Type == 1) { world = g.Label; break; }
            if (sig == EspRecords.Cell)
            {
                var r = Body(pos, size, recordFlags);
                var (edid, full, fullId) = Called(r);
                int kind = PlaceCell.Inside, x = Nowhere, y = Nowhere;
                if (world != 0)
                {
                    // the worldspace's own cell sits straight in its group, the others in blocks
                    kind = groups.Peek().Type == 1 ? PlaceCell.NoGrid : PlaceCell.Outside;
                    if (kind == PlaceCell.Outside && r?.Sub(Xclc) is { Length: >= 8 } grid)
                        (x, y) = (BinaryPrimitives.ReadInt32LittleEndian(grid.Span), BinaryPrimitives.ReadInt32LittleEndian(grid.Span[4..]));
                }
                cells.Add(new PlaceCell(id, recordFlags, (uint)pos, size, world, 0, 0,
                    r?.Sub(Xlcn) is { Length: 4 } l ? BinaryPrimitives.ReadUInt32LittleEndian(l.Span) : 0, x, y, kind, edid, full, fullId));
            }
            else if (inCell)
            {
                var r = Body(pos, size, recordFlags);
                int x = Nowhere, y = Nowhere;
                if (r?.Sub(Data) is { Length: >= 12 } at)
                    (x, y) = (Grid(BinaryPrimitives.ReadSingleLittleEndian(at.Span)), Grid(BinaryPrimitives.ReadSingleLittleEndian(at.Span[4..])));
                far.Add(new PlaceFar(id, sig, recordFlags, (uint)pos, size, world, x, y));
                if (r != null && r.Has(Marker) && Called(r) is var (_, full, fullId) && (full >= 0 || fullId != 0))
                    names.Add(new PlaceName(id, Marker, world, x, y, -1, full, fullId));
            }
            else
            {
                heads.Add(new PlaceHead(id, sig, recordFlags, (uint)pos, size));
                if (sig == EspRecords.Wrld || sig == Lctn)
                {
                    var (edid, full, fullId) = Called(Body(pos, size, recordFlags));
                    names.Add(new PlaceName(id, sig, 0, Nowhere, Nowhere, edid, full, fullId));
                }
            }
            pos += 24L + size;
        }
        return Done(pos > len);
    }

    // ------------------------------------------------------------ the places

    /// <summary>Every plugin's cells, plugins in load order. World: None for an interior. A cell in the world of a master
    /// that is not there is left out: the game has no such place, and the plugin is named as not checked.</summary>
    internal IEnumerable<(int Plugin, ulong Key, ulong World, PlaceCell Cell)> Cells()
    {
        for (var p = 0; p < _files.Length; p++)
            foreach (var c in _files[p]?.Cells ?? [])
                if (Own(p, c.FormId) is var key && key != XfixLoadOrder.None && (c.World == 0 ? XfixLoadOrder.None : Own(p, c.World)) is var world
                    && (c.World == 0 || world != XfixLoadOrder.None)) yield return (p, key, world, c);
    }

    /// <summary>Every object kept with a worldspace, plugins in load order.</summary>
    internal IEnumerable<(int Plugin, ulong Key, ulong World, PlaceFar Ref)> Far()
    {
        for (var p = 0; p < _files.Length; p++)
            foreach (var r in _files[p]?.Far ?? [])
                if (Own(p, r.FormId) is var key && key != XfixLoadOrder.None) yield return (p, key, Own(p, r.World), r);
    }

    /// <summary>Map markers, locations and worldspaces, plugins in load order.</summary>
    internal IEnumerable<(int Plugin, ulong Key, ulong World, PlaceName Name)> Names()
    {
        for (var p = 0; p < _files.Length; p++)
            foreach (var r in _files[p]?.Names ?? [])
                if (Own(p, r.FormId) is var key && key != XfixLoadOrder.None) yield return (p, key, r.World == 0 ? XfixLoadOrder.None : Own(p, r.World), r);
    }

    /// <summary>A text of this plugin: the kept one, or the string file's; "" for none.</summary>
    internal string Said(int plugin, int text, uint stringId = 0) =>
        text >= 0 ? _files[plugin]!.Texts[text] : stringId != 0 ? Text(plugin, stringId)?.Trim() ?? "" : "";

    /// <summary>The records in one plugin's cell: ground, navmeshes, objects, people.</summary>
    internal List<ClashHead> Kids(int plugin, PlaceCell cell)
    {
        var found = new List<ClashHead>();
        if (cell.KidsSize == 0) return found;
        var blocks = _blocks.GetOrAdd(plugin, _ => new());
        if (!blocks.TryGetValue(cell.KidsAt, out var data))
        {
            if (ReadAt(plugin, cell.KidsAt, cell.KidsSize) is not { } read) { _unread[(plugin, cell.FormId)] = 0; return found; }
            blocks[cell.KidsAt] = data = read;
        }
        uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
        var groups = new Stack<(int End, int Type)>();
        var pos = 0;
        while (pos < data.Length)
        {
            while (groups.Count > 0 && pos >= groups.Peek().End) groups.Pop();
            var size = pos + 24 <= data.Length ? U(pos + 4) : uint.MaxValue;
            var group = size != uint.MaxValue && U(pos) == EspRecords.Grup;
            if (size == uint.MaxValue || pos + size + (group ? 0L : 24L) > data.Length || group && size < 24) { _unread[(plugin, cell.FormId)] = 0; break; }
            if (group)
            {
                groups.Push((pos + (int)size, (int)U(pos + 12)));
                pos += 24;
                continue;
            }
            found.Add(new ClashHead(U(pos + 12), U(pos), U(pos + 8), cell.KidsAt + (uint)pos, size, cell.FormId, cell.World, groups.Count > 0 ? groups.Peek().Type : 6));
            pos += 24 + (int)size;
        }
        return found;
    }

    private readonly Dictionary<int, HashSet<ulong>> _standing = [];

    /// <summary>The plugin itself has this object, in any of its cells. Reads all its cells once: only for a record that
    /// another plugin has here and its owner has not.</summary>
    internal bool Has(int plugin, ulong key)
    {
        if (!_standing.TryGetValue(plugin, out var all))
        {
            _standing[plugin] = all = [.. (_files[plugin]?.Far ?? []).Select(r => Own(plugin, r.FormId))];
            foreach (var cell in _files[plugin]?.Cells ?? [])
            {
                var kept = _blocks.TryGetValue(plugin, out var blocks) && blocks.ContainsKey(cell.KidsAt);
                foreach (var h in Kids(plugin, cell)) all.Add(Own(plugin, h.FormId));
                if (!kept && _blocks.TryGetValue(plugin, out blocks)) blocks.TryRemove(cell.KidsAt, out _);
            }
        }
        return all.Contains(key);
    }

    /// <summary>Lets go of the cells read so far: a walk over the whole list would keep them all.</summary>
    internal void Forget() => _blocks.Clear();

    private byte[]? ReadAt(int plugin, long at, long size)
    {
        try
        {
            if (size > int.MaxValue || _open.GetOrAdd(plugin, p => new(() => OpenPlugin(p))).Value is not { } file) return null;
            var raw = new byte[size];
            int got = 0, n;
            while (got < raw.Length && (n = RandomAccess.Read(file, raw.AsSpan(got), at + got)) > 0) got += n;
            return got == raw.Length ? raw : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private SafeFileHandle? OpenPlugin(int p)
    {
        try { return File.OpenHandle(_plugins[p].Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------ IClashSource

    public IReadOnlyList<ClashPlugin> Plugins => _plugins;
    public XfixLoadOrder LoadOrder => _lo;

    public IReadOnlyCollection<ClashProblem> NotChecked =>
        [.. _problems, .. _unread.Keys.GroupBy(k => k.Plugin).OrderBy(g => g.Key).Select(g => new ClashProblem(_plugins[g.Key].Name,
            _plugins[g.Key].Mod, g.Count() == 1 ? "One record could not be read." : $"{g.Count()} records could not be read.", g.Count()))];

    /// <summary>The same rule as ClashIndex.Resolve; only numbers below 0x800 of objects inside a cell are not known here.</summary>
    public ulong Resolve(int plugin, uint raw)
    {
        if (raw is > 0 and < 0x800 && _skyrim >= 0 && (_lo.Plugins[plugin].Masters is [var first, ..] ? first : plugin) is var owner &&
            owner >= 0 && owner != _skyrim && !_low[owner].Contains(raw)) return XfixLoadOrder.Key(_skyrim, raw);
        return Own(plugin, raw);
    }

    /// <summary>The number of a record itself, or of the cell or world it is in: always the master's its high byte names, never
    /// one of the engine's own forms.</summary>
    internal ulong Own(int plugin, uint raw)
    {
        var key = _lo.Resolve(plugin, raw);
        return key != XfixLoadOrder.None && _lo.Plugins[XfixLoadOrder.PluginOf(key)].Light ? key & ~0xFFF000UL : key;
    }

    public string Id(ulong key) => _lo.HouseCarlId(key);
    public string FormId(ulong key) => _lo.FormKey(key);

    /// <summary>"0354EE:Skyrim.esm" -> the key; None when it is no such id or the plugin is not active.</summary>
    public ulong KeyOf(string id) =>
        id.Split(':', 2) is [var hex, var plugin] && hex.Trim() is { Length: > 0 and <= 8 } h && uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw) &&
        _lo.IndexOf(plugin.Trim()) is >= 0 and var p ? XfixLoadOrder.Key(p, _lo.Plugins[p].Light ? raw & 0xFFF : raw & 0xFFFFFF) : XfixLoadOrder.None;

    /// <summary>A FormID of the running game (0001A26F, FE00A812) -> the key, by today's load order.</summary>
    public ulong KeyOfRunning(uint id)
    {
        var light = id >> 24 == 0xFE;
        var prefix = light ? id & 0xFFFFF000 : id & 0xFF000000;
        return _lo.Plugins.FirstOrDefault(p => p.Light == light && p.LoadOrderPrefix == prefix) is { } found
            ? XfixLoadOrder.Key(found.Index, light ? id & 0xFFF : id & 0xFFFFFF) : XfixLoadOrder.None;
    }

    /// <summary>Records outside the cells only, as All.</summary>
    public ClashLink? Find(ulong key) => Versions(key, last: true) is [var l, ..] ? l : null;
    public ClashLink[] All(ulong key) => [.. Versions(key, last: false)];

    private List<ClashLink> Versions(ulong key, bool last)
    {
        var found = new List<ClashLink>();
        if (key == XfixLoadOrder.None) return found;
        for (var p = _files.Length - 1; p >= XfixLoadOrder.PluginOf(key); p--)
        {
            if (_files[p] is not { Heads: { Length: > 0 } heads } || _lo.RawIn(p, key) is not { } raw) continue;
            int lo = 0, hi = heads.Length - 1;
            while (lo < hi) { var mid = (lo + hi) / 2; if (heads[mid].FormId < raw) lo = mid + 1; else hi = mid; }
            var h = heads[lo];
            if (h.FormId != raw) continue;
            found.Add(new ClashLink(p, new ClashHead(h.FormId, h.Sig, h.Flags, h.Offset, h.Size, 0, 0, 0)));
            if (last) break;
        }
        found.Reverse();
        return found;
    }

    public EspRecord? Read(ClashLink link)
    {
        var h = link.Head;
        byte[]? raw = null;
        if (h.Parent != 0 && _blocks.TryGetValue(link.Plugin, out var blocks))
            foreach (var (at, block) in blocks)
                if (h.Offset >= at && h.Offset + 24L + h.Size <= at + (long)block.Length)
                {
                    raw = block.AsSpan((int)(h.Offset - at), 24 + (int)h.Size).ToArray();
                    break;
                }
        raw ??= ReadAt(link.Plugin, h.Offset, 24L + h.Size);
        // the same header as when it was indexed: otherwise the file was replaced since
        if (raw != null && BinaryPrimitives.ReadUInt32LittleEndian(raw) == h.Sig && BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(12)) == h.FormId &&
            EspRecords.Body(raw.AsSpan(24), h.Compressed) is { } body)
            return new EspRecord
            {
                Sig = h.Sig, Flags = h.Flags, FormId = h.FormId, Body = body, ParentCell = h.Parent, ParentWorld = h.World,
                ChildGroup = h.Group is 8 or 9 or 10 ? h.Group : 0, FormVersion = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(20)),
                Version2 = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(22)),
            };
        _unread[(link.Plugin, h.FormId)] = 0;
        return null;
    }

    /// <summary>The name, else the Editor ID, of a record outside the cells: the last plugin that gives one.</summary>
    public string? Name(ulong key) => _names.GetOrAdd(key, k =>
    {
        string? editorId = null;
        foreach (var link in Versions(k, last: false).AsEnumerable().Reverse())
            if (Read(link) is { } r)
            {
                if (r.Sub(Full) is { } f && (f.Length == 4 && _plugins[link.Plugin].Localized
                        ? Text(link.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(f.Span)) : ClashFields.Decode(f.Span)) is { } name && !string.IsNullOrWhiteSpace(name))
                    return name.Trim();
                editorId ??= r.Text(Edid) is { Length: > 0 } e ? e : null;
            }
        return editorId;
    });

    public string? Text(int plugin, uint stringId) =>
        stringId == 0 ? "" : _texts.GetOrAdd(plugin, p => new(() => LoadTexts(p))).Value.GetValueOrDefault(stringId);

    /// <summary>The .strings file: a loose one MO2 shows, else the one in the archives beside the plugin (the game's own are in
    /// Skyrim - Interface.bsa).</summary>
    private Dictionary<uint, string> LoadTexts(int plugin)
    {
        var (dir, stem) = (Path.GetDirectoryName(_plugins[plugin].Path)!, Path.GetFileNameWithoutExtension(_plugins[plugin].Name));
        try
        {
            if (_textFiles.GetValueOrDefault(plugin)?.FirstOrDefault(f => f.Loose && f.FullPath.EndsWith(".strings", StringComparison.OrdinalIgnoreCase)) is { } loose)
                return Parse(File.ReadAllBytes(loose.FullPath));
            var archives = Directory.GetFiles(dir, "*.bsa").Where(f => Path.GetFileName(f) is var n &&
                (n.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || n.Equals("Skyrim - Interface.bsa", StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var lang in new[] { _language, "english" }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var rel = $"strings/{stem}_{lang}.strings".ToLowerInvariant();
                if (Path.Combine(dir, rel) is var beside && File.Exists(beside)) return Parse(File.ReadAllBytes(beside));
                foreach (var a in archives)
                    if (Bsa.Open(a) is var bsa && bsa.Find(rel) is { } e) return Parse(bsa.Read(e));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { }
        return [];
    }

    private static Dictionary<uint, string> Parse(byte[] d)
    {
        var found = new Dictionary<uint, string>();
        if (d.Length < 8) return found;
        var count = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(d), (uint)(d.Length - 8) / 8);
        var texts = 8 + 8L * count;
        for (var i = 0; i < count; i++)
            if (texts + BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(12 + i * 8)) is var at && at < d.Length)
                found[BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(8 + i * 8))] = ClashFields.Decode(d.AsSpan((int)at));
        return found;
    }

    public void Dispose()
    {
        foreach (var f in _open.Values)
            if (f.IsValueCreated) f.Value?.Dispose();
        _open.Clear();
    }
}

/// <summary>cache\places.bin: magic, checksum of the rest, then per plugin its key and tables.</summary>
internal static class PlaceCache
{
    private const ulong Magic = 0x31304C50_4F434E43; // raise the 1 at the front when a table or the scan changes

    /// <summary>Never throws: a missing, cut or foreign file is an empty cache.</summary>
    public static Dictionary<string, PlaceFile> Load(string path, IReadOnlySet<string> wanted)
    {
        var found = new Dictionary<string, PlaceFile>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path)) return found;
            var data = File.ReadAllBytes(path);
            if (data.Length < 20 || BinaryPrimitives.ReadUInt64LittleEndian(data) != Magic ||
                Sum(data.AsSpan(16)) != BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(8))) return found;
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            r.BaseStream.Position = 16;
            T[] Many<T>() where T : unmanaged
            {
                var rows = new T[r.ReadInt32()];
                r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(rows.AsSpan()));
                return rows;
            }
            for (var left = r.ReadInt32(); left > 0; left--)
            {
                var key = r.ReadString();
                var file = new PlaceFile(r.ReadUInt32(), r.ReadBoolean(), Many<PlaceHead>(), Many<PlaceCell>(), Many<PlaceFar>(), Many<PlaceName>(), new string[r.ReadInt32()]);
                for (var i = 0; i < file.Texts.Length; i++) file.Texts[i] = r.ReadString();
                if (wanted.Contains(key)) found[key] = file;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OverflowException or ArgumentException) { found.Clear(); }
        return found;
    }

    /// <summary>A cache that cannot be written costs time on the next run, nothing else.</summary>
    public static void Save(string path, List<(string Key, PlaceFile File)> files)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        void Many<T>(T[] rows) where T : unmanaged
        {
            w.Write(rows.Length);
            w.Write(MemoryMarshal.AsBytes(rows.AsSpan()));
        }
        w.Write(Magic);
        w.Write(0UL);
        w.Write(files.Count);
        foreach (var (key, f) in files)
        {
            w.Write(key);
            w.Write(f.Flags);
            w.Write(f.Damaged);
            Many(f.Heads);
            Many(f.Cells);
            Many(f.Far);
            Many(f.Names);
            w.Write(f.Texts.Length);
            foreach (var t in f.Texts) w.Write(t);
        }
        w.Flush();
        var data = ms.ToArray();
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(8), Sum(data.AsSpan(16)));
        try { AtomicFile.WriteAllBytes(path, data); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static ulong Sum(ReadOnlySpan<byte> bytes)
    {
        var h = 14695981039346656037UL;
        foreach (var x in MemoryMarshal.Cast<byte, ulong>(bytes)) { h = (h ^ x) * 1099511628211UL; h ^= h >> 32; }
        foreach (var x in bytes[(bytes.Length & ~7)..]) h = (h ^ x) * 1099511628211UL;
        return h;
    }
}
