using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Vfs;
using Concord.Core.Xfix;
using Microsoft.Win32.SafeHandles;

namespace Concord.Core.Verify;

/// <summary>One find. Kind: emptied (a later plugin leaves a script setting empty that an earlier one fills), oldpatch (a patch
/// older than the mod it copies from), samename (two mods with different scripts of one name), header (plugin version 1.70 with
/// record numbers only 1.71 allows), wrongtype (a setting the game refused, from the Papyrus log).
/// Look: worth acting on; false = told in the details only, with the reason in Say.
/// Plugin / Mod / Url = where the fault sits, Other* = the mod it is about. Meant = "no" (an accident), "unknown", "maybe" (looks
/// done on purpose); null where the question does not come up. More = single settings, records or parts.</summary>
public sealed record LostRow(string Kind, bool Look, string What, string Say, string Todo, string Plugin, string Mod, string? Url,
    string? Other, string? OtherMod, string? OtherUrl, string? Record, string? Script, List<string> More, string? Meant = null);

/// <summary>Look / Quiet: per kind, how many to look at and how many quiet ones (Rows holds the first of them only).
/// NotChecked: what could not be looked at.</summary>
public sealed record LostReport(string Format, string Taken, int Plugins, int Records, double Seconds,
    Dictionary<string, int> Look, Dictionary<string, int> Quiet, List<LostRow> Rows, List<string> NotChecked);

/// <summary>What the check reads besides the plugins. Without scripts, "emptied" and "samename" cannot be judged. UsersOf: the
/// scripts that name a script. Page: a mod's web page. Log: the last session's Papyrus log. TakesLight: VirtualData.TakesLight.</summary>
public sealed record LostInputs(VirtualData? Data = null, ScriptStore? Scripts = null, Func<string, IEnumerable<string>>? UsersOf = null,
    Func<string, string?>? Page = null, string? Log = null, string? Language = null, bool TakesLight = true);

/// <summary>Script settings a later plugin has emptied, and four smaller faults of the same family. Read from the plugin files
/// by Concord itself. Only the version of a record that wins is judged.</summary>
public static partial class LostSettings
{
    public const string FormatName = "concord-lost 1";
    public const string Emptied = "emptied", OldPatch = "oldpatch", SameName = "samename", Header = "header", WrongType = "wrongtype";
    public static readonly string[] Kinds = [Emptied, OldPatch, SameName, Header, WrongType];

    /// <summary>Rows kept per kind: to look at, and quiet ones.</summary>
    private const int MostLook = 150, MostQuiet = 40;

    public static string FileFor(string stateDir) => Path.Combine(stateDir, "lost.json");

    /// <param name="order">Active plugins in load order: file name, full path, the mod it comes from.</param>
    public static LostReport Check(IReadOnlyList<(string Name, string Path, string Mod)> order, LostInputs? inputs = null)
    {
        using var run = new Run(order, inputs ?? new LostInputs());
        return run.All();
    }

    private const byte HasScripts = 1, IsDeleted = 2, IsOwn = 4, IsOff = 8;

    /// <summary>One version of a record: whose it is, which plugin holds it and where in the file. Parent = the key of the topic
    /// (dialogue line) or cell (placed object) it sits under.</summary>
    private readonly record struct Rec(ulong Key, ulong Parent, int Plugin, int Pos, uint Sig, byte Flags)
    {
        public bool Has(byte flag) => (Flags & flag) != 0;
    }

    private static readonly uint Vmad = EspRecords.Sig("VMAD"), Edid = EspRecords.Sig("EDID"), Full = EspRecords.Sig("FULL"), NameSig = EspRecords.Sig("NAME"),
        Qust = EspRecords.Sig("QUST"), Info = EspRecords.Sig("INFO"), Dial = EspRecords.Sig("DIAL"), Npc = EspRecords.Sig("NPC_"), Cont = EspRecords.Sig("CONT"),
        Refr = EspRecords.Sig("REFR"), Achr = EspRecords.Sig("ACHR"), Hedr = EspRecords.Sig("HEDR"), Alst = EspRecords.Sig("ALST"), Alls = EspRecords.Sig("ALLS"),
        Alid = EspRecords.Sig("ALID"), Scen = EspRecords.Sig("SCEN"), Pack = EspRecords.Sig("PACK"), Perk = EspRecords.Sig("PERK");

    /// <summary>The record types that can carry scripts.</summary>
    private static readonly HashSet<uint> Scripted = [.. "ACTI APPA ARMO BOOK CONT DOOR FLOR FURN INFO INGR KEYM LIGH MGEF MISC NPC_ PACK PERK QUST REFR ACHR SCEN SLGM TACT TREE WEAP PGRE PMIS PHZD PARW PBAR PBEA PCON PFLA"
        .Split(' ').Select(EspRecords.Sig)];

    private static bool Placed(uint sig) => sig == Refr || sig == Achr || EspRecords.SigName(sig) is "PHZD" or "PGRE" or "PMIS" or "PARW" or "PBAR" or "PBEA" or "PCON" or "PFLA";

    private sealed partial class Run : IDisposable
    {
        private readonly LostInputs _in;
        private readonly XfixLoadOrder _lo;
        private readonly string[] _mods;
        private readonly float[] _version;
        private readonly bool[] _master;
        private readonly SafeFileHandle?[] _handles;
        private readonly Tuple<DateTime, DateTime>?[] _dates;
        private readonly Lock _lock = new();
        private readonly SortedSet<string> _notChecked = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<LostRow>> _rows = Kinds.ToDictionary(k => k, _ => new List<LostRow>());
        private readonly Dictionary<string, int> _quiet = Kinds.ToDictionary(k => k, _ => 0);
        private readonly ScriptUse _use;

        private Rec[] _recs = [];
        private readonly List<(int Start, int End)> _groups = [];
        /// <summary>Scripts more than one mod brings, and every record with one of them.</summary>
        private readonly HashSet<string> _contested = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Script, Rec At)> _contestedAt = [];
        /// <summary>Records with a number below 0x800 in a plugin of version 1.70 or older: the plugin, whose record it is, how many, the first ones.</summary>
        private readonly Dictionary<(int Plugin, int Definer), (int Count, List<ulong> First)> _low = [];

        public Run(IReadOnlyList<(string Name, string Path, string Mod)> order, LostInputs inputs)
        {
            _in = inputs;
            order = MastersFirst(order, out var masters);
            _lo = XfixLoadOrder.Build(order.Select(o => (o.Name, o.Path)), inputs.TakesLight);
            _lo.Data = inputs.Data;
            if (inputs.Language is { } lang) _lo.Language = lang;
            var mods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in order)
            {
                mods[o.Name] = o.Mod;
                if (_lo.IndexOf(o.Name) < 0) _notChecked.Add($"{o.Name} could not be read");
            }
            foreach (var p in _lo.Plugins)
                for (var i = 0; i < p.Masters.Length; i++)
                    if (p.Masters[i] < 0) _notChecked.Add($"{p.Name} needs {p.MasterNames[i]}, which is not loaded before it: its changes to that plugin were left out");
            _mods = [.. _lo.Plugins.Select(p => mods[p.Name])];
            _version = new float[_mods.Length];
            _master = [.. _lo.Plugins.Select(p => masters.Contains(p.Name))];
            _handles = new SafeFileHandle?[_mods.Length];
            _dates = new Tuple<DateTime, DateTime>?[_mods.Length];
            _use = new ScriptUse(inputs.Scripts, inputs.UsersOf);
        }

        /// <summary>The game loads every master file before the normal plugins, wherever loadorder.txt has it. A normal plugin that a
        /// master file needs comes along, right before it.</summary>
        private static List<(string Name, string Path, string Mod)> MastersFirst(IReadOnlyList<(string Name, string Path, string Mod)> order, out HashSet<string> masters)
        {
            var master = order.Select(o => IsMaster(o.Path)).ToArray();
            masters = order.Where((_, i) => master[i]).Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < order.Count; i++) at.TryAdd(order[i].Name, i);
            var (first, taken) = (new List<int>(), new HashSet<int>());
            for (var i = 0; i < order.Count; i++)
                if (master[i]) Take(i);
            return [.. first.Concat(Enumerable.Range(0, order.Count).Where(i => !taken.Contains(i))).Select(i => order[i])];

            void Take(int i)
            {
                if (!taken.Add(i)) return;
                string[] needs = [];
                try { needs = [.. EspHeader.Read(order[i].Path).Masters]; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
                foreach (var n in needs)
                    if (at.TryGetValue(n, out var m) && !master[m]) Take(m);
                first.Add(i);
            }
        }

        private static bool IsMaster(string path)
        {
            if (Path.GetExtension(path).ToLowerInvariant() is ".esm" or ".esl") return true;
            try
            {
                using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                Span<byte> head = stackalloc byte[12];
                return RandomAccess.Read(file, head, 0) == 12 && (BinaryPrimitives.ReadUInt32LittleEndian(head[8..]) & EspHeader.FlagMaster) != 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }

        private int Plugins => _mods.Length;
        private string Name(int p) => _lo.Plugins[p].Name;
        /// <summary>The mod's name for the player; a plugin that is in no mod folder goes by its own name.</summary>
        private string Mod(int p) => _mods[p] is VirtualData.GameLayer or VirtualData.OverwriteLayer ? Name(p) : _mods[p];
        private string? Page(int p) => _mods[p] is VirtualData.GameLayer or VirtualData.OverwriteLayer ? null : _in.Page?.Invoke(_mods[p]);

        public LostReport All()
        {
            var clock = Stopwatch.StartNew();
            if (_in.Data != null)
                foreach (var (rel, by) in _in.Data.Files)
                    if (by.Count > 1 && rel.StartsWith("scripts/", StringComparison.Ordinal) && rel.EndsWith(".pex", StringComparison.Ordinal) && rel.IndexOf('/', 8) < 0)
                        _contested.Add(rel[8..^4]);
            var refused = ReadLog();
            Collect();
            CheckEmptiedAndOld();
            CheckSameName();
            CheckHeaders();
            CheckRefused(refused);

            var rows = new List<LostRow>();
            foreach (var k in Kinds)
            {
                rows.AddRange(_rows[k].Where(r => r.Look).Take(MostLook));
                rows.AddRange(_rows[k].Where(r => !r.Look).Take(MostQuiet));
            }
            return new LostReport(FormatName, DateTime.Now.ToString("s"), Plugins, _recs.Length, Math.Round(clock.Elapsed.TotalSeconds, 1),
                Kinds.ToDictionary(k => k, k => _rows[k].Count(r => r.Look)), Kinds.ToDictionary(k => k, k => _quiet[k] + _rows[k].Count(r => !r.Look)),
                rows, [.. _notChecked]);
        }

        // ---- reading the plugins ----

        private static readonly ParallelOptions Three = new() { MaxDegreeOfParallelism = 3 };

        /// <summary>Every record that can matter, from all plugins: changed ones, and those that carry scripts or lists a patch copies.</summary>
        private void Collect()
        {
            var parts = new List<Rec>[Plugins];
            var scripted = new HashSet<ulong>();
            var buffers = new ConcurrentBag<byte[]>();   // one per thread: a new one for each of thousands of files costs more than the reading
            Parallel.ForEach(Enumerable.Range(0, Plugins).OrderByDescending(i => new FileInfo(_lo.Plugins[i].Path).Length), Three, p =>
            {
                var list = parts[p] = [];
                var shared = new List<(string, Rec)>();
                var low = new Dictionary<int, (int, List<ulong>)>();
                try
                {
                    using var file = File.OpenHandle(_lo.Plugins[p].Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
                    var size = (int)Math.Min(RandomAccess.GetLength(file), Array.MaxLength);
                    if (!buffers.TryTake(out var data) || data.Length < size) data = GC.AllocateUninitializedArray<byte>(size);
                    var read = 0;
                    for (int n; read < size && (n = RandomAccess.Read(file, data.AsSpan(read, size - read), read)) > 0; read += n) { }
                    var whole = Walk(p, data.AsSpan(0, read), list, shared, low);
                    buffers.Add(data);
                    if (!whole)
                        lock (_lock) _notChecked.Add($"{Name(p)} breaks off: only the records before that were read");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (_lock) _notChecked.Add($"{Name(p)}: {e.Message}"); }
                lock (_lock)
                {
                    foreach (var r in list) if (r.Has(HasScripts)) scripted.Add(r.Key);
                    _contestedAt.AddRange(shared);
                    foreach (var (definer, x) in low) _low[(p, definer)] = x;
                }
            });
            _recs = [.. parts.SelectMany(l => l).Where(r => scripted.Contains(r.Key) || r.Sig == Qust || r.Sig == Npc || r.Sig == Cont)];
            var keys = Array.ConvertAll(_recs, r => (r.Key >> 32) << 40 | (r.Key & 0xFFFFFF) << 16 | (uint)r.Plugin);
            Array.Sort(keys, _recs);
            for (int a = 0, b; a < _recs.Length; a = b)
            {
                for (b = a + 1; b < _recs.Length && _recs[b].Key == _recs[a].Key; b++) { }
                _groups.Add((a, b));
            }
        }

        private bool Walk(int p, ReadOnlySpan<byte> data, List<Rec> list, List<(string, Rec)> shared, Dictionary<int, (int Count, List<ulong> First)> low)
        {
            if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != EspRecords.Tes4) return false;
            var plugin = _lo.Plugins[p];
            long pos = 24L + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
            if (pos > data.Length) return false;
            if (SubOf(data.Slice(24, (int)pos - 24), Hedr) is { Length: >= 4 } h) _version[p] = MathF.Round(BinaryPrimitives.ReadSingleLittleEndian(h), 2);
            var old = _version[p] is > 0 and < 1.705f;
            var groups = new Stack<(long End, uint Parent)>();
            while (pos < data.Length)
            {
                while (groups.Count > 0 && pos >= groups.Peek().End) groups.Pop();
                if (pos + 24 > data.Length) return false;
                var at = (int)pos;
                var sig = BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
                var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 4)..]);
                if (sig == EspRecords.Grup)
                {
                    if (size < 24 || pos + size > data.Length) return false;
                    // 6 = under a cell, 7 = under a topic; the groups inside a cell (8, 9) keep the cell
                    var type = BinaryPrimitives.ReadInt32LittleEndian(data[(at + 12)..]);
                    groups.Push((pos + size, type is >= 6 and <= 10 ? BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 8)..]) : 0));
                    pos += 24;
                    continue;
                }
                if (pos + 24L + size > data.Length) return false;
                pos += 24 + size;
                var raw = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 12)..]);
                var own = raw >> 24 >= plugin.Masters.Length;
                if (old && (raw & (own && plugin.Light ? 0xFFFu : 0xFFFFFFu)) < 0x800 && (!own || plugin.Light)) Low(raw, own);
                if (!Scripted.Contains(sig)) continue;
                var key = _lo.Resolve(p, raw);
                if (key == XfixLoadOrder.None) continue;
                var flags = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 8)..]);
                ReadOnlySpan<byte> body = data.Slice(at + 24, (int)size);
                if ((flags & EspRecord.FlagCompressed) != 0) body = EspRecords.Body(body, true);
                var vmad = SubOf(body, Vmad);
                if (own && vmad.Length == 0 && sig != Qust && sig != Npc && sig != Cont) continue;
                var rec = new Rec(key, groups.Count > 0 && groups.Peek().Parent != 0 ? _lo.Resolve(p, groups.Peek().Parent) : XfixLoadOrder.None, p, at, sig,
                    (byte)((vmad.Length > 0 ? HasScripts : 0) | ((flags & EspRecord.FlagDeleted) != 0 ? IsDeleted : 0) | (own ? IsOwn : 0) |
                           (Placed(sig) && (flags & EspRecord.FlagInitiallyDisabled) != 0 ? IsOff : 0)));
                list.Add(rec);
                if (vmad.Length > 0 && _contested.Count > 0 && (sig == Info || sig == Qust || sig == Scen || sig == Pack || sig == Perk))
                    foreach (var s in VmadData.Read(vmad, false).Scripts)
                        if (!s.Removed && _contested.Contains(s.Name)) shared.Add((s.Name, rec));
            }
            return true;

            void Low(uint raw, bool own)
            {
                var key = _lo.Resolve(p, raw);
                if (key == XfixLoadOrder.None || XfixLoadOrder.IsOfficial(_lo.NameOf(key))) return;
                var definer = XfixLoadOrder.PluginOf(key);
                if (!low.TryGetValue(definer, out var x)) x = (0, []);
                if (x.First.Count < 5) x.First.Add(key);
                low[definer] = (x.Count + 1, x.First);
            }
        }

        /// <summary>The first field of this name in a record body, without copying it.</summary>
        private static ReadOnlySpan<byte> SubOf(ReadOnlySpan<byte> body, uint sig)
        {
            var i = 0;
            uint big = 0;
            while (i + 6 <= body.Length)
            {
                var s = BinaryPrimitives.ReadUInt32LittleEndian(body[i..]);
                var len = big > 0 ? big : BinaryPrimitives.ReadUInt16LittleEndian(body[(i + 4)..]);
                big = 0;
                i += 6;
                if (len > body.Length - i) return [];
                if (s == EspRecords.Xxxx && len == 4) { big = BinaryPrimitives.ReadUInt32LittleEndian(body[i..]); i += 4; continue; }
                if (s == sig) return body.Slice(i, (int)len);
                i += (int)len;
            }
            return [];
        }

        private EspRecord? Record(Rec r)
        {
            SafeFileHandle h;
            lock (_handles)
                h = _handles[r.Plugin] ??= File.OpenHandle(_lo.Plugins[r.Plugin].Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[24];
            if (RandomAccess.Read(h, head, r.Pos) < 24) return null;
            var raw = new byte[EspRecords.Size(head[4..])];
            if (RandomAccess.Read(h, raw, r.Pos + 24L) < raw.Length) return null;
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
            var body = (flags & EspRecord.FlagCompressed) != 0 ? EspRecords.Body(raw, true) : raw;
            return body == null ? null : new EspRecord { Sig = r.Sig, Flags = flags, FormId = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]), Body = body };
        }

        private static VmadData? Scripts(EspRecord? r) => r?.Sub(Vmad) is { } v ? VmadData.Read(v.Span, r.Sig == Qust) : null;

        /// <summary>The version of a record that wins, when it is one of those collected.</summary>
        private Rec? Winner(ulong key) => GroupOf(key) is >= 0 and var g ? _recs[_groups[g].End - 1] : null;

        private int GroupOf(ulong key)
        {
            int lo = 0, hi = _groups.Count - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                var have = _recs[_groups[mid].Start].Key;
                if (have == key) return mid;
                if (have < key) lo = mid + 1; else hi = mid - 1;
            }
            return -1;
        }

        // ---- names ----

        private readonly Dictionary<ulong, (uint Sig, string Edid, string Full, ulong Base)> _names = [];

        /// <summary>Looks up the names of records in the plugins that define them.</summary>
        private void Learn(IEnumerable<ulong> keys)
        {
            Search(keys.Where(k => k != XfixLoadOrder.None && !_names.ContainsKey(k)).Distinct().GroupBy(XfixLoadOrder.PluginOf).Select(g => (g.Key, g.ToHashSet())).ToList());
        }

        /// <summary>A mod can put a new record under the number of another plugin: looks for the ones Learn did not find in the plugins that need that plugin.</summary>
        private void LearnElsewhere(IEnumerable<ulong> keys)
        {
            var set = keys.Where(Nowhere).ToHashSet();
            if (set.Count == 0) return;
            var of = set.Select(XfixLoadOrder.PluginOf).ToHashSet();
            var others = Enumerable.Range(0, _lo.Plugins.Count).Where(p => _lo.Plugins[p].Masters.Any(of.Contains)).ToList();
            Search(others.Select(p => (p, set)).ToList());
            // one of them could not be read to the end: the record may be in the rest
            foreach (var p in others.Where(p => !_searched.Contains(p))) _searched.ExceptWith(_lo.Plugins[p].Masters);
        }

        private void Search(List<(int Plugin, HashSet<ulong> Keys)> wanted)
        {
            var found = new List<(ulong Key, Rec At)>();
            Parallel.ForEach(wanted, Three, g =>
            {
                var (p, set) = g;
                try
                {
                    var data = File.ReadAllBytes(_lo.Plugins[p].Path);
                    long pos = 24L + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
                    while (pos + 24 <= data.Length)
                    {
                        var at = (int)pos;
                        var sig = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
                        if (sig == EspRecords.Grup) { pos += 24; continue; }
                        pos += 24L + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4));
                        var raw = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 12));
                        if (pos > data.Length || !set.Contains(_lo.Resolve(p, raw))) continue;
                        lock (found) found.Add((_lo.Resolve(p, raw), new Rec(_lo.Resolve(p, raw), 0, p, at, sig, 0)));
                    }
                    if (pos == data.Length) lock (found) _searched.Add(p);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { }
            });
            foreach (var (key, at) in found.OrderBy(f => f.At.Plugin)) _names[key] = NamesOf(at);
        }

        private (uint, string, string, ulong) NamesOf(Rec at)
        {
            var r = Record(at);
            if (r == null) return (at.Sig, "", "", XfixLoadOrder.None);
            var full = r.Sub(Full) is not { } f ? "" : Localized(at.Plugin) ? EspRecords.ZString(_lo.NameText(at.Plugin, f.Span)) : EspRecords.ZString(f.Span);
            var on = Placed(at.Sig) && r.Sub(NameSig) is { Length: 4 } n ? _lo.Resolve(at.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(n.Span)) : XfixLoadOrder.None;
            return (at.Sig, r.Text(Edid), full, on);
        }

        /// <summary>The plugins Learn read to the end.</summary>
        private readonly HashSet<int> _searched = [];

        /// <summary>Whether no plugin has the record, as far as can be told after Learn. Not told: numbers below 800 (the game makes some
        /// itself) and the game's own files (mods put new records under their numbers).</summary>
        private bool Nowhere(ulong key) => key != XfixLoadOrder.None && (key & 0xFFFFFF) >= 0x800 && !_names.ContainsKey(key) && Winner(key) == null &&
            _searched.Contains(XfixLoadOrder.PluginOf(key)) && !Official(XfixLoadOrder.PluginOf(key));

        private readonly Dictionary<int, bool> _localized = [];

        private bool Localized(int p)
        {
            if (_localized.TryGetValue(p, out var l)) return l;
            try { return _localized[p] = EspHeader.Read(_lo.Plugins[p].Path).Localized; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return _localized[p] = false; }
        }

        /// <summary>A record's name as the maker sees it: its editor name, else its number.</summary>
        private string Short(ulong key) =>
            key == XfixLoadOrder.None ? "nothing" : _names.TryGetValue(key, out var n) && n.Edid.Length > 0 ? n.Edid : _lo.HouseCarlId(key);

        /// <summary>What a record is, in a player's words: quest "A Winter Wedding" (Wedding).</summary>
        private string What(Rec r)
        {
            var (_, edid, full, on) = NamesOf(r);
            if (_names.TryGetValue(r.Key, out var first))
            {
                if (edid.Length == 0) edid = first.Edid;
                if (full.Length == 0) full = first.Full;
                if (on == XfixLoadOrder.None) on = first.Base;
            }
            var type = LightId.TypeName(r.Sig);
            if (r.Sig == Info)
                return _names.TryGetValue(r.Parent, out var topic) && (topic.Full.Length > 0 || topic.Edid.Length > 0)
                    ? $"{type} of the topic {Both(topic.Full, topic.Edid)}" : $"{type} {_lo.HouseCarlId(r.Key)}";
            if (Placed(r.Sig))
            {
                var named = edid.Length > 0 ? edid : on == XfixLoadOrder.None ? "" : _names.TryGetValue(on, out var b) ? Both(b.Full, b.Edid) : "";
                var where = _names.TryGetValue(r.Parent, out var c) ? Both(c.Full, c.Edid) : "";
                return $"{type}{(named.Length > 0 ? " " + named : " " + _lo.HouseCarlId(r.Key))}{(where.Length > 0 ? " in " + where : r.Parent != XfixLoadOrder.None ? " outdoors" : "")}";
            }
            return $"{type} {(full.Length + edid.Length > 0 ? Both(full, edid) : _lo.HouseCarlId(r.Key))}";
        }

        private static string Both(string full, string edid) => full.Length == 0 ? edid : edid.Length == 0 ? $"\"{full}\"" : $"\"{full}\" ({edid})";

        /// <summary>The records whose names a sentence about this one needs.</summary>
        private IEnumerable<ulong> Around(Rec r)
        {
            yield return r.Key;
            yield return r.Parent;
            if (Placed(r.Sig) && Record(r)?.Sub(NameSig) is { Length: 4 } n) yield return _lo.Resolve(r.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(n.Span));
        }

        // ---- dates and mods ----

        private (DateTime Written, DateTime Created) Dates(int p)
        {
            // three threads ask: one object is swapped in whole
            var d = _dates[p] ??= new Tuple<DateTime, DateTime>(File.GetLastWriteTimeUtc(_lo.Plugins[p].Path), File.GetCreationTimeUtc(_lo.Plugins[p].Path));
            return (d.Item1, d.Item2);
        }

        /// <summary>Written on this PC, not unpacked from a download: an unpacked file is created now with an older write date.</summary>
        private bool MadeHere(int p) => Dates(p) is var d && d.Created <= d.Written.AddSeconds(2);

        private bool Official(int p) => XfixLoadOrder.IsOfficial(Name(p));

        private static bool BugFixes(string plugin) => Regex.IsMatch(plugin, @"^unofficial .*patch", RegexOptions.IgnoreCase);

        public void Dispose()
        {
            foreach (var h in _handles) h?.Dispose();
        }
    }

    /// <summary>Whether a script needs a setting: it (or one it extends) has it, reads it, and nothing fills it in the game.</summary>
    private sealed class ScriptUse(ScriptStore? scripts, Func<string, IEnumerable<string>>? usersOf)
    {
        /// <summary>Scripts that name this one, looked through for reads and writes from outside.</summary>
        private const int MostUsers = 300;
        private readonly HcCheck.Settler _settler = new(scripts, usersOf);

        /// <summary>Reads the scripts that name these ones side by side: one after the other that takes seconds.</summary>
        public void Warm(IEnumerable<(string Script, string Property)> settings)
        {
            if (scripts == null || usersOf == null) return;
            var names = settings.SelectMany(x => Declares(_settler.Chain(x.Script), x.Property) is { } has ? _settler.NamesFor(x.Script, has.Name) : []);
            Parallel.ForEach(names.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(usersOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                new ParallelOptions { MaxDegreeOfParallelism = 3 }, s => scripts.Get(s));
        }

        private static PexScript? Declares(List<PexScript> chain, string property) =>
            chain.FirstOrDefault(s => s.Properties.Any(p => p.Name.Equals(property, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Whether the script fills the setting itself. Not when it calls something on it first: that call finds nothing.</summary>
        private static bool Fills(List<PexScript> chain, string property) => chain.Any(s => s.FillsFirst.Contains(property));

        /// <summary>Whether the script (or one it extends) has the setting and does not fill it itself.</summary>
        public bool Has(string script, string property, out PexValue? start)
        {
            start = null;
            if (scripts == null) return false;
            var chain = _settler.Chain(script);
            if (Declares(chain, property) is not { } has) return false;
            start = has.Defaults.GetValueOrDefault(property);
            return !Fills(chain, property);
        }

        /// <summary>The functions that read the setting ("" = another script does), or null when nothing needs it.</summary>
        public List<string>? Readers(string script, string property, out PexValue? start)
        {
            start = null;
            if (scripts == null) return null;
            var chain = _settler.Chain(script);
            if (Declares(chain, property) is not { } has) return null;
            start = has.Defaults.GetValueOrDefault(property);
            if (Fills(chain, property) || _settler.Outside(script, has.Name, property) != null) return null;
            var by = chain.SelectMany(s => s.Reads.TryGetValue(property, out var f) ? f : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (by.Count > 0) return by;
            foreach (var user in usersOf == null ? [] : _settler.NamesFor(script, has.Name).SelectMany(usersOf).Distinct(StringComparer.OrdinalIgnoreCase).Take(MostUsers))
                if (scripts.Get(user) is { } u && u.OuterReads.Any(x => x.Type != null && x.Name.Equals(property, StringComparison.OrdinalIgnoreCase) &&
                        _settler.Chain(x.Type).Any(c => c.Name.Equals(has.Name, StringComparison.OrdinalIgnoreCase)))) return [""];
            return null;
        }

        /// <summary>Whether every one of these functions first asks if the setting is there.</summary>
        public bool Asks(string script, string property, List<string> by) =>
            by.All(f => _settler.Chain(script).Any(s => s.Asks.TryGetValue(property, out var asks) && asks.Contains(f) &&
                !(s.UsesAtOnce.TryGetValue(property, out var uses) && uses.Contains(f))));

        /// <summary>Types the game brings itself: a thing is one of these by its record, with no script on it.</summary>
        private static readonly HashSet<string> Own = new(("Action Activator ActiveMagicEffect Actor ActorBase Alias Ammo Apparatus Armor ArmorAddon Art AssociationType Book Cell " +
            "CameraShot Class ColorForm CombatStyle ConstructibleObject Container Door EffectShader Enchantment EncounterZone EquipSlot Explosion Faction Flora Form FormList Furniture " +
            "GlobalVariable Hazard HeadPart Idle ImageSpaceModifier ImpactDataSet Ingredient Key Keyword LeveledActor LeveledItem LeveledSpell Light Location LocationAlias " +
            "LocationRefType MagicEffect Message MiscObject MusicType ObjectReference Outfit Package Perk Potion Projectile Quest Race ReferenceAlias Scene Scroll Shout SoulGem Sound " +
            "SoundCategory SoundDescriptor Spell Static TalkingActivator TextureSet Topic TopicInfo TreeObject VisualEffect VoiceType Weapon Weather WordOfPower WorldSpace")
            .Split(' '), StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether this type is a script that a thing must carry; false also when it could not be read.</summary>
        public bool IsScriptOfAMod(string type) => scripts != null && !Own.Contains(type) && _settler.Chain(type) is { Count: > 1 } chain && Own.Contains(chain[^1].Name);

        /// <summary>Whether the script is of the type; true also when that cannot be read.</summary>
        public bool MayBe(string script, string type) =>
            _settler.Chain(script) is var chain && (chain.Count == 0 || !Own.Contains(chain[^1].Name) || chain.Any(s => s.Name.Equals(type, StringComparison.OrdinalIgnoreCase)));

        /// <summary>The type the script gives the setting.</summary>
        public string? TypeOf(string script, string property) => scripts == null ? null :
            _settler.Chain(script).SelectMany(s => s.Properties).FirstOrDefault(p => p.Name.Equals(property, StringComparison.OrdinalIgnoreCase)).Type;
    }
}
