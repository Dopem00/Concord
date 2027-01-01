using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One thing wrong. Kind: replaces (lands on a real object), doubled (an extra copy), nothing (the change does not
/// happen), own (the plugin's own record does not fit), link_wrong (a link reaches another object), link_empty (a link
/// finds nothing), covered (a later plugin sets it right). Look: worth acting on.</summary>
public sealed record LightIdItem(string Kind, bool Look, string Master, string Id, string GameId, string What, string Say,
    string? CoveredBy = null, string? Field = null);

public sealed record LightIdRow(string Plugin, string Mod, string? Url, string Cause, string Todo, List<LightIdItem> Items);

/// <summary>Records / OnRealObject count records (not links). Missing: masters that are not active, so nothing pointing into
/// them was checked.</summary>
public sealed record LightIdReport(string Format, string Taken, int Plugins, int Walked, int Records, int OnRealObject,
    int Links, int Look, double Seconds, List<LightIdRow> Rows, List<string> Missing, List<string> Errors);

/// <summary>Records whose ID does not fit a light master: the game keeps only the last three hex digits of an ID under a
/// light (ESL) plugin, so an ID above FFF lands on a different object. Read from the plugin files by Concord itself (no
/// houseCARL). Links inside records are checked for the fields in <see cref="Fields"/> and script properties only.</summary>
public static class LightId
{
    public const string FormatName = "concord-lightid 1";

    public static string FileFor(string stateDir) => Path.Combine(stateDir, "lightid.json");

    private readonly record struct Rec(int Plugin, int Target, uint Oid, uint Sig, uint Flags, uint Cell, int Pos, bool Own);

    private readonly record struct Link(int Plugin, int Target, uint Oid, int OwnerFile, uint OwnerOid, uint Sig, int Pos, string Field);

    private sealed class Plugin
    {
        public string Name = "", Path = "", Mod = "";
        public bool Light;
        public List<string> Masters = [];
        public int[] Targets = [];   // by master index, the last one = the plugin itself; -1 = a master that is not active
        public List<Rec> Recs = [];
        public List<Link> Links = [];
        public string? Error;
        public int Target(uint raw) => Targets[Math.Min((int)(raw >> 24), Targets.Length - 1)];
        public bool OwnIndex(uint raw) => (int)(raw >> 24) >= Targets.Length - 1;
    }

    /// <summary>The active plugins of a profile in load order with the file and mod each comes from, without building the
    /// virtual Data folder: only the top level of every layer is listed.</summary>
    public static List<(string Name, string Path, string Mod)> Active(Profile profile)
    {
        var inst = profile.Instance;
        var files = new Dictionary<string, (string Path, string Mod)>(StringComparer.OrdinalIgnoreCase);
        var layers = new List<(string Name, string Dir)> { (VirtualData.GameLayer, inst.DataDir) };
        layers.AddRange(profile.EnabledModsLowToHigh().Select(m => (m, Path.Combine(inst.ModsDir, m))));
        layers.Add((VirtualData.OverwriteLayer, inst.OverwriteDir));
        foreach (var (mod, dir) in layers)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*.es?"))
                if (EspHeader.IsPlugin(f)) files[Path.GetFileName(f)] = (f, mod);
        }
        return VirtualData.ActivePluginsInOrder(profile, files.ContainsKey).Where(files.ContainsKey)
            .Select(p => (Path.GetFileName(files[p].Path), files[p].Path, files[p].Mod)).ToList();
    }

    /// <param name="order">Active plugins in load order: file name, full path, the mod it comes from.</param>
    /// <param name="url">The mod's page, when it has one.</param>
    /// <param name="takesLight">false: the game does not take light plugins, so no ID has to fit one (VirtualData.TakesLight)</param>
    public static LightIdReport Check(IReadOnlyList<(string Name, string Path, string Mod)> order, Func<string, string?>? url = null, bool takesLight = true)
    {
        var clock = Stopwatch.StartNew();
        var plugins = new Plugin[order.Count];
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < order.Count; i++) index[order[i].Name] = i;
        Parallel.For(0, order.Count, i =>
        {
            var (name, path, mod) = order[i];
            var p = plugins[i] = new Plugin { Name = name, Path = path, Mod = mod };
            try
            {
                var h = EspHeader.Read(path);
                p.Masters = h.Masters;
                p.Light = takesLight && (h.Light || System.IO.Path.GetExtension(name).Equals(".esl", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { p.Error = e.Message; }
        });
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < plugins.Length; i++)
        {
            var p = plugins[i];
            p.Targets = [.. p.Masters.Select(m => index.GetValueOrDefault(m, -1)), i];
            foreach (var m in p.Masters)
                if (!index.ContainsKey(m)) missing.Add($"{m} (needed by {p.Name})");
        }

        var walk = plugins.Where(p => p.Error == null && p.Targets.Any(t => t >= 0 && plugins[t].Light)).ToList();
        Parallel.ForEach(walk, p => Read(p, plugins));

        // every record filed under (light master, last three digits), in load order; and the full IDs some record has
        var at = new Dictionary<(int, uint), List<Rec>>();
        var exact = new HashSet<(int, uint)>();
        var masterHigh = new HashSet<(int, uint)>();
        foreach (var p in walk)
            foreach (var r in p.Recs)
            {
                if (!at.TryGetValue((r.Target, r.Oid & 0xFFF), out var l)) at[(r.Target, r.Oid & 0xFFF)] = l = [];
                l.Add(r);
                exact.Add((r.Target, r.Oid));
                if (r.Own && r.Oid > 0xFFF) masterHigh.Add((r.Target, r.Oid));
            }

        // a high ID the master defines itself is the master's fault alone: its overrides only follow it
        var faults = walk.SelectMany(p => p.Recs).Where(r => r.Oid > 0xFFF && (r.Own || !masterHigh.Contains((r.Target, r.Oid))))
            .OrderBy(r => r.Plugin).ThenBy(r => r.Oid).ToList();
        var links = walk.SelectMany(p => p.Links).Where(k => !exact.Contains((k.Target, k.Oid)))
            .Distinct().OrderBy(k => k.Plugin).ThenBy(k => k.OwnerOid).ThenBy(k => k.Oid).ToList();

        var files = new Dictionary<int, byte[]>();
        byte[] Data(int i) => files.TryGetValue(i, out var d) ? d : files[i] = File.ReadAllBytes(plugins[i].Path);
        var bodies = new Dictionary<(int, int), EspRecord?>();
        EspRecord? Record(int plugin, int pos)
        {
            if (bodies.TryGetValue((plugin, pos), out var had)) return had;
            var d = Data(plugin);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos + 4));
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos + 8));
            var body = EspRecords.Body(d.AsSpan(pos + 24, size), (flags & EspRecord.FlagCompressed) != 0);
            return bodies[(plugin, pos)] = body == null ? null : new EspRecord { Sig = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos)), Flags = flags, Body = body };
        }

        // the records shown: each fault, what it lands on, and (for names) their base objects and cells
        var shown = new List<Rec>(faults);
        foreach (var f in faults)
            if (at[(f.Target, f.Oid & 0xFFF)].Where(r => r.Oid <= 0xFFF).ToList() is { Count: > 0 } real) shown.Add(Before(real, f));
        foreach (var k in links)
            if (at.TryGetValue((k.Target, k.Oid & 0xFFF), out var l) && l.FirstOrDefault(r => r.Oid <= 0xFFF) is { Sig: not 0 } t) shown.Add(t);

        var wanted = new HashSet<(int, uint)>();
        foreach (var r in shown)
        {
            var p = plugins[r.Plugin];
            if (r.Cell != 0 && p.Target(r.Cell) >= 0) wanted.Add((p.Target(r.Cell), r.Cell & 0xFFFFFF));
            if (Placed(r.Sig) && Record(r.Plugin, r.Pos)?.Sub(NameSig) is { Length: 4 } n)
            {
                var raw = BinaryPrimitives.ReadUInt32LittleEndian(n.Span);
                if (p.Target(raw) >= 0) wanted.Add((p.Target(raw), raw & 0xFFFFFF));
            }
        }
        foreach (var k in links) wanted.Add((k.OwnerFile, k.OwnerOid));

        // where those base objects and cells are defined, and which plugin has the last word on a record with a dead link
        var defined = new Dictionary<(int, uint), (int Plugin, int Pos)>();
        var last = new Dictionary<(int, uint), int>();
        if (wanted.Count > 0)
        {
            var files2 = wanted.Select(w => w.Item1).ToHashSet();
            var holders = plugins.Select((p, i) => (p, i)).Where(x => x.p.Error == null && x.p.Targets.Any(files2.Contains)).ToList();
            var found = new List<(int Plugin, (int, uint) Key, int Pos, bool Own)>[holders.Count];
            Parallel.For(0, holders.Count, h =>
            {
                var (p, i) = holders[h];
                var list = found[h] = [];
                try
                {
                    Walk(File.ReadAllBytes(p.Path), (pos, _, _, raw, _) =>
                    {
                        var key = (p.Target(raw), raw & 0xFFFFFF);
                        if (wanted.Contains(key)) list.Add((i, key, pos, p.OwnIndex(raw)));
                    });
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { p.Error = e.Message; }
            });
            foreach (var list in found)
                foreach (var (plugin, key, pos, own) in list)
                {
                    if (own) defined[key] = (plugin, pos);
                    last[key] = plugin;
                }
        }

        string Edid(int file, uint oid) =>
            defined.TryGetValue((file, oid), out var d) && Record(d.Plugin, d.Pos) is { } r ? r.Text(EdidSig) : "";

        string What(Rec r)
        {
            var p = plugins[r.Plugin];
            var rec = Record(r.Plugin, r.Pos);
            var name = rec?.Text(EdidSig) ?? "";
            if (Placed(r.Sig) && rec?.Sub(NameSig) is { Length: 4 } n)
            {
                var raw = BinaryPrimitives.ReadUInt32LittleEndian(n.Span);
                if (p.Target(raw) >= 0 && Edid(p.Target(raw), raw & 0xFFFFFF) is { Length: > 0 } b) name = b;
            }
            var what = TypeName(r.Sig) + (name.Length > 0 ? " " + name : "");
            if (r.Cell != 0 && p.Target(r.Cell) >= 0)
                what += Edid(p.Target(r.Cell), r.Cell & 0xFFFFFF) is { Length: > 0 } c ? $" in {c}" : " in an outdoor cell";
            return what;
        }

        string Id(int target, uint oid) => $"{oid:X6}:{plugins[target].Name}";
        var items = new SortedDictionary<int, List<LightIdItem>>();
        void Add(int plugin, LightIdItem item)
        {
            if (!items.TryGetValue(plugin, out var l)) items[plugin] = l = [];
            l.Add(item);
        }

        int records = 0, onReal = 0;
        foreach (var f in faults)
        {
            var list = at[(f.Target, f.Oid & 0xFFF)];
            var real = list.Where(r => r.Oid <= 0xFFF).ToList();
            var master = plugins[f.Target].Name;
            var (id, game, what) = (Id(f.Target, f.Oid), (f.Oid & 0xFFF).ToString("X3"), What(f));
            var off = (f.Flags & (EspRecord.FlagDeleted | EspRecord.FlagInitiallyDisabled)) != 0;
            records++;
            if (f.Own)
            {
                var say = real.Count > 0
                    ? $"This record of the plugin's own does not fit. The game reads it as {game}, which is {What(Before(real, f))}."
                    : $"This record of the plugin's own does not fit. The game reads it as {game}, so links to it can miss.";
                if (real.Count > 0) onReal++;
                Add(f.Plugin, new("own", true, master, id, game, what, say));
                continue;
            }
            if (real.Count > 0)
            {
                onReal++;
                var target = What(Before(real, f));
                if (real[^1].Plugin > f.Plugin)
                    Add(f.Plugin, new("covered", false, master, id, game, what,
                        $"It lands on {target}, but {plugins[real[^1].Plugin].Name} loads later and sets that object again.", plugins[real[^1].Plugin].Name));
                else
                {
                    var does = (f.Flags & EspRecord.FlagDeleted) != 0 ? "It deletes" : (f.Flags & EspRecord.FlagInitiallyDisabled) != 0 ? "It switches off" : "It replaces";
                    Add(f.Plugin, new("replaces", true, master, id, game, what, $"{does} a real object: {target}."));
                }
                continue;
            }
            if (list[^1].Plugin > f.Plugin)
                Add(f.Plugin, new("covered", false, master, id, game, what,
                    $"ID {game} is free in {master}. {plugins[list[^1].Plugin].Name} loads later and has the last word on it.", plugins[list[^1].Plugin].Name));
            else if (Placed(f.Sig) && !off)
                Add(f.Plugin, new("doubled", true, master, id, game, what,
                    $"ID {game} is free in {master}, so the game adds an extra copy. The object the patch meant to change stays as it was."));
            else
                Add(f.Plugin, new("nothing", false, master, id, game, what,
                    $"ID {game} is free in {master}. The change the patch meant does not happen."));
        }

        var linkCount = 0;
        foreach (var k in links)
        {
            var master = plugins[k.Target].Name;
            var (id, game) = (Id(k.Target, k.Oid), (k.Oid & 0xFFF).ToString("X3"));
            var owner = Record(k.Plugin, k.Pos)?.Text(EdidSig) ?? "";
            var what = $"{TypeName(k.Sig)} {(owner.Length > 0 ? owner : Id(k.OwnerFile, k.OwnerOid))}";
            var link = k.Field == "VMAD" ? "A script property" : $"The {k.Field} link";
            var covered = last.TryGetValue((k.OwnerFile, k.OwnerOid), out var w) && w > k.Plugin ? plugins[w].Name : null;
            var target = at.TryGetValue((k.Target, k.Oid & 0xFFF), out var l) ? l.FirstOrDefault(r => r.Oid <= 0xFFF) : default;
            linkCount++;
            if (covered != null)
                Add(k.Plugin, new("covered", false, master, id, game, what, $"{link} does not fit, but {covered} loads later and replaces this record.", covered, k.Field));
            else if (target.Sig != 0)
                Add(k.Plugin, new("link_wrong", true, master, id, game, what, $"{link} reaches the wrong object: {What(target)}.", null, k.Field));
            else
                Add(k.Plugin, new("link_empty", false, master, id, game, what, $"{link} finds nothing in game.", null, k.Field));
        }

        var rows = items.Select(x =>
        {
            var p = plugins[x.Key];
            var masters = x.Value.Where(i => i.Kind != "own").Select(i => i.Master).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var cause = x.Value.Any(i => i.Kind == "own")
                ? "This plugin is marked light, but some of its own records have IDs above FFF. That is the plugin's own fault."
                : "";
            var others = masters.Where(m => !m.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Count > 0) cause += $"{(cause.Length > 0 ? " " : "")}Likely made for an older copy of {string.Join(", ", others)}, before it was flagged light.";
            else if (cause.Length == 0) cause = "Some links in this plugin still use IDs from before it was flagged light.";
            var todo = !x.Value.Any(i => i.Look) ? "Nothing to do now. Tell the author when you like."
                : Generated(p.Name) ? "A tool made this plugin. Run that tool again."
                : "Look for a newer version of this plugin. If there is none, report it to its author, or make a small repair patch in xEdit.";
            return new LightIdRow(p.Name, p.Mod, url?.Invoke(p.Mod), cause, todo, x.Value);
        }).OrderByDescending(r => r.Items.Count(i => i.Kind == "replaces")).ThenByDescending(r => r.Items.Count(i => i.Look))
            .ThenBy(r => r.Plugin, StringComparer.OrdinalIgnoreCase).ToList();

        var errors = plugins.Where(p => p.Error != null).Select(p => $"{p.Name}: {p.Error}").ToList();
        return new LightIdReport(FormatName, DateTime.Now.ToString("s"), plugins.Length, walk.Count, records, onReal, linkCount,
            rows.Sum(r => r.Items.Count(i => i.Look)), Math.Round(clock.Elapsed.TotalSeconds, 1), rows, missing.ToList(), errors);
    }

    /// <summary>The object a record lands on as it was before that record loaded.</summary>
    private static Rec Before(List<Rec> real, Rec f) => real.LastOrDefault(r => r.Plugin < f.Plugin) is { Sig: not 0 } b ? b : real[0];

    public static bool Generated(string plugin) => System.Text.RegularExpressions.Regex.IsMatch(plugin,
        @"^(PG_\d+|PGPatcher|DynDOLOD.*|Occlusion.*|Synthesis.*|Requiem for the Indifferent|TexGen.*|xLODGen.*|Bashed Patch.*|Smashed Patch.*|ParallaxGen.*)\.es[pml]$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // ---- reading ----

    /// <summary>Every record header: offset, signature, flags, raw FormID and the raw FormID of the cell it sits in.</summary>
    private static void Walk(byte[] data, Action<int, uint, uint, uint, uint> visit)
    {
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != EspRecords.Tes4) throw new IOException("not a Skyrim plugin");
        long pos = 24L + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        var cells = new Stack<(long End, uint Cell)>();
        while (pos < data.Length)
        {
            while (cells.Count > 0 && pos >= cells.Peek().End) cells.Pop();
            if (pos + 24 > data.Length) throw new IOException("the file breaks off");
            var p = (int)pos;
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 4));
            if (sig == EspRecords.Grup)
            {
                if (size < 24 || pos + size > data.Length) throw new IOException("the file breaks off");
                if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 12)) == 6)
                    cells.Push((pos + size, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 8))));
                pos += 24;
                continue;
            }
            if (pos + 24L + size > data.Length) throw new IOException("the file breaks off");
            visit(p, sig, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 8)), BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 12)),
                cells.Count > 0 ? cells.Peek().Cell : 0);
            pos += 24 + size;
        }
    }

    /// <summary>One plugin: its records under light files, and its links above FFF into light files.</summary>
    private static void Read(Plugin p, Plugin[] all)
    {
        var self = p.Targets[^1];
        bool Light(int t) => t >= 0 && all[t].Light;
        try
        {
            var data = File.ReadAllBytes(p.Path);
            Walk(data, (pos, sig, flags, raw, cell) =>
            {
                var t = p.Target(raw);
                if (Light(t)) p.Recs.Add(new Rec(self, t, raw & 0xFFFFFF, sig, flags, cell, pos, p.OwnIndex(raw)));
                if (sig == Land || sig == Navm || sig == Navi) return;
                var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 4));
                var body = EspRecords.Body(data.AsSpan(pos + 24, size), (flags & EspRecord.FlagCompressed) != 0);
                if (body == null) return;
                var ownerFile = t;
                foreach (var (sub, d) in new EspRecord { Sig = sig, Body = body }.Subs())
                    foreach (var (link, field) in Links(sig, sub, d))
                    {
                        var oid = link & 0xFFFFFF;
                        if (oid <= 0xFFF || oid == 0xFFFFFF || ownerFile < 0) continue;
                        var to = p.Target(link);
                        if (Light(to)) p.Links.Add(new Link(self, to, oid, ownerFile, raw & 0xFFFFFF, sig, pos, field));
                    }
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { p.Error = e.Message; }
    }

    private enum Shape { One, Each, First, Second, Weather, Script }

    /// <summary>The subrecords read as links: record type (or * for any), subrecord, how the IDs sit in it.</summary>
    private static readonly Dictionary<(uint, uint), Shape> Fields = new (string Types, string Subs, Shape Shape)[]
    {
        ("*", "KWDA", Shape.Each), ("*", "VMAD", Shape.Script),
        ("REFR ACHR PHZD PGRE", "NAME XOWN XEMI XLCN XLIB XLRL", Shape.One),
        ("REFR ACHR PHZD PGRE", "XESP XTEL XAPR", Shape.First), ("REFR ACHR PHZD PGRE", "XLKR XLRT", Shape.Each),
        ("CELL", "XLCN XCAS XCMO XCIM XEZN XOWN XCWT LTMP XCCM", Shape.One), ("CELL", "XCLR", Shape.Each),
        ("NPC_", "SPLO PKID PNAM RNAM CNAM DOFT SOFT TPLT VTCK WNAM INAM HCLF FTST ATKR", Shape.One), ("NPC_", "CNTO SNAM", Shape.First),
        ("CONT COBJ", "CNTO", Shape.First), ("COBJ", "CNAM BNAM", Shape.One),
        ("LVLI LVLN LVSP", "LVLO", Shape.Second), ("FLST", "LNAM", Shape.One), ("OTFT", "INAM", Shape.Each),
        ("ARMO", "MODL RNAM ETYP EITM TNAM BIDS BAMT YNAM ZNAM", Shape.One), ("ARMA", "MODL RNAM SNDD", Shape.One),
        ("WEAP", "EITM ETYP BIDS BAMT YNAM ZNAM INAM SNAM NAM9 NAM8 UNAM TNAM CNAM", Shape.One),
        ("SPEL ENCH ALCH INGR SCRL", "EFID", Shape.One), ("REGN", "RDWT", Shape.Weather),
    }.SelectMany(f => f.Types.Split(' ').SelectMany(t => f.Subs.Split(' ').Select(s => (Key: (t == "*" ? 0u : EspRecords.Sig(t), EspRecords.Sig(s)), f.Shape))))
        .ToDictionary(x => x.Key, x => x.Shape);

    private static IEnumerable<(uint Id, string Field)> Links(uint rec, uint sub, ReadOnlyMemory<byte> d)
    {
        if (!Fields.TryGetValue((rec, sub), out var shape) && !Fields.TryGetValue((0, sub), out shape)) yield break;
        var name = EspRecords.SigName(sub);
        uint At(int i) => BinaryPrimitives.ReadUInt32LittleEndian(d.Span[i..]);
        switch (shape)
        {
            case Shape.One when d.Length == 4:
            case Shape.First when d.Length >= 4:
                yield return (At(0), name);
                break;
            case Shape.Second when d.Length >= 8:
                yield return (At(4), name);
                break;
            case Shape.Each:
                for (var i = 0; i + 4 <= d.Length; i += 4) yield return (At(i), name);
                break;
            case Shape.Weather:
                for (var i = 0; i + 12 <= d.Length; i += 12) { yield return (At(i), name); yield return (At(i + 8), name); }
                break;
            case Shape.Script:
                foreach (var id in ScriptObjects(d.Span, rec == Qust)) yield return (id, name);
                break;
        }
    }

    /// <summary>The objects a VMAD's script properties hold; for a quest also those of its alias scripts.</summary>
    private static List<uint> ScriptObjects(ReadOnlySpan<byte> v, bool quest)
    {
        var ids = new List<uint>();
        var p = 0;
        try
        {
            Scripts(v, ref p, ids);
            if (quest && p < v.Length)
            {
                p++;                                             // fragment data version
                int fragments = U16(v, ref p);
                Skip(v, ref p);                                  // fragment script file
                for (var i = 0; i < fragments; i++) { p += 9; Skip(v, ref p); Skip(v, ref p); }
                int aliases = U16(v, ref p);
                for (var i = 0; i < aliases; i++) { p += 8; Scripts(v, ref p, ids); }
            }
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or InvalidDataException) { }
        return ids;
    }

    private static int U16(ReadOnlySpan<byte> v, ref int p)
    {
        int n = BinaryPrimitives.ReadUInt16LittleEndian(v[p..]);
        p += 2;
        return n;
    }

    private static void Skip(ReadOnlySpan<byte> v, ref int p)
    {
        var n = U16(v, ref p);
        p += n;
    }

    private static void Scripts(ReadOnlySpan<byte> v, ref int p, List<uint> ids)
    {
        int version = U16(v, ref p), format = U16(v, ref p), count = U16(v, ref p);
        for (var s = 0; s < count; s++)
        {
            Skip(v, ref p);
            if (version >= 4) p++;
            var props = U16(v, ref p);
            for (var i = 0; i < props; i++)
            {
                Skip(v, ref p);
                var kind = v[p++];
                if (version >= 4) p++;
                var n = kind is >= 11 and <= 15 ? BinaryPrimitives.ReadInt32LittleEndian(v[p..]) : 0;
                if (kind >= 11) p += 4;
                if (n < 0 || n > v.Length) throw new InvalidDataException("bad array");
                switch (kind)
                {
                    case 1: ids.Add(Object(v, p, format)); p += 8; break;
                    case 2: Skip(v, ref p); break;
                    case 3 or 4: p += 4; break;
                    case 5: p += 1; break;
                    case 11: for (var k = 0; k < n; k++, p += 8) ids.Add(Object(v, p, format)); break;
                    case 12: for (var k = 0; k < n; k++) Skip(v, ref p); break;
                    case 13 or 14: p += 4 * n; break;
                    case 15: p += n; break;
                    default: throw new InvalidDataException($"property type {kind}");
                }
            }
        }
    }

    private static uint Object(ReadOnlySpan<byte> v, int p, int format) =>
        BinaryPrimitives.ReadUInt32LittleEndian(v[(p + (format == 1 ? 0 : 4))..]);

    private static readonly uint EdidSig = EspRecords.Sig("EDID"), NameSig = EspRecords.Sig("NAME"), Qust = EspRecords.Sig("QUST"),
        Land = EspRecords.Sig("LAND"), Navm = EspRecords.Sig("NAVM"), Navi = EspRecords.Sig("NAVI");

    private static bool Placed(uint sig) => EspRecords.SigName(sig) is "REFR" or "ACHR" or "PHZD" or "PGRE";

    internal static string TypeName(uint sig) => EspRecords.SigName(sig) switch
    {
        "REFR" => "placed object", "ACHR" => "placed character", "PHZD" => "placed hazard", "PGRE" => "placed trap",
        "NPC_" => "character", "CELL" => "cell", "WRLD" => "worldspace", "QUST" => "quest", "ARMO" => "armour", "ARMA" => "armour part",
        "WEAP" => "weapon", "STAT" => "static object", "MSTT" => "movable object", "FURN" => "furniture", "CONT" => "container",
        "DOOR" => "door", "LIGH" => "light", "ACTI" => "activator", "MISC" => "item", "BOOK" => "book", "SPEL" => "spell",
        "MGEF" => "magic effect", "WATR" => "water type", "WTHR" => "weather", "REGN" => "region", "LAND" => "ground",
        "NAVM" => "navmesh", "COBJ" => "recipe", "LVLI" => "item list", "LVLN" => "character list", "INFO" => "dialogue line",
        "DIAL" => "dialogue topic", "PACK" => "behaviour package", "FLST" => "form list", "OTFT" => "outfit",
        "SCEN" => "scene", "TXST" => "texture set", "IDLE" => "animation", "KYWD" => "keyword", "FACT" => "faction", "GLOB" => "global value",
        "PERK" => "perk", "ENCH" => "enchantment", "ALCH" => "potion or food", "INGR" => "ingredient", "FLOR" => "plant", "TREE" => "tree",
        "KEYM" => "key", "AMMO" => "ammunition", "SHOU" => "shout", "RACE" => "race", "LCTN" => "location", "MESG" => "message",
        "SOUN" or "SNDR" => "sound", "MUSC" => "music", "VTYP" => "voice type", "EFSH" => "visual effect", "TACT" => "talking object", var s => s + " record",
    };

    // ---- the report as text ----

    public static string Headline(LightIdReport r)
    {
        if (r.Rows.Count == 0) return $"No record or checked link above FFF under a light plugin ({r.Walked:N0} of {r.Plugins:N0} plugins have a light file to check).";
        var kinds = r.Rows.SelectMany(x => x.Items).GroupBy(i => i.Kind).ToDictionary(g => g.Key, g => g.Count());
        var parts = new (string Kind, string One, string Many)[]
        {
            ("replaces", "replaces a real object", "replace a real object"), ("own", "is a plugin's own record that does not fit", "are plugins' own records that do not fit"),
            ("doubled", "adds an extra copy", "add an extra copy"), ("nothing", "does nothing", "do nothing"),
            ("link_wrong", "link reaches the wrong object", "links reach the wrong object"), ("link_empty", "link finds nothing", "links find nothing"),
            ("covered", "is set right by a later plugin", "are set right by a later plugin"),
        }.Where(x => kinds.ContainsKey(x.Kind)).Select(x => $"{kinds[x.Kind]:N0} {(kinds[x.Kind] == 1 ? x.One : x.Many)}");
        return $"{r.Records:N0} record(s) and {r.Links:N0} link(s) do not fit a light file, in {r.Rows.Count:N0} plugin(s): {string.Join(", ", parts)}.";
    }

    public static string Render(LightIdReport r)
    {
        var sb = new StringBuilder("# IDs that do not fit a light plugin\n\n");
        sb.Append("Under a light (ESL) plugin the game keeps only the last three digits of an ID. An ID above FFF lands on a different object.\n\n");
        sb.Append(Headline(r)).Append("\n\n");
        foreach (var row in r.Rows)
        {
            sb.Append($"## {row.Plugin}\n\nMod: {row.Mod}{(row.Url != null ? $" - {row.Url}" : "")}\n\n{row.Cause}\n\nWhat to do: {row.Todo}\n\n");
            foreach (var i in row.Items)
                sb.Append($"- {(i.Look ? "**Look at this.** " : "")}{i.What} ({i.Id}, the game reads {i.GameId}). {i.Say}\n");
            sb.Append('\n');
        }
        if (r.Missing.Count > 0) sb.Append("## Not checked: missing masters\n\n").Append(string.Concat(r.Missing.Select(m => $"- {m}\n"))).Append('\n');
        if (r.Errors.Count > 0) sb.Append("## Files that could not be read\n\n").Append(string.Concat(r.Errors.Select(m => $"- {m}\n"))).Append('\n');
        sb.Append("Links are checked in the common record fields and script properties, not in conditions, INI files or Papyrus code.\n");
        return sb.ToString();
    }
}
