using System.Buffers.Binary;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

/// <summary>Which of houseCARL's dangling rows the game never meets. houseCARL reads every plugin's own copy of a record, but
/// the game uses one copy only: the one that loads last. A broken link in an older copy does nothing when the last copy does
/// not have it. And a cell, a worldspace or a dialogue topic is named for the links of the records inside it, which have rows
/// of their own. Both are read from the plugins' bytes, so a link counts as gone only when the winning copy does not hold
/// the target's id anywhere.</summary>
public static class LinkWinners
{
    /// <summary>Records the game may put together from several plugins' copies, so the last copy is not all it uses: the
    /// navmesh list (NAVI) and a location's lists of what is in it.</summary>
    private static readonly HashSet<string> NoWinner = new(StringComparer.OrdinalIgnoreCase) { "NavigationMeshInfoMap", "Location" };
    /// <summary>Records houseCARL also names for the links of the records inside them.</summary>
    private static readonly HashSet<string> Holders = new(StringComparer.OrdinalIgnoreCase) { "Cell", "Worldspace", "DialogTopic" };

    /// <summary>One plugin's copy of a record. Body null: it could not be unpacked.</summary>
    private sealed record Copy(int Plugin, uint Flags, byte[]? Body)
    {
        public bool Partial => (Flags & EspRecord.FlagPartial) != 0;
        public bool Deleted => (Flags & EspRecord.FlagDeleted) != 0;
    }

    /// <summary>A dangling row's key: the plugin, the record and the target.</summary>
    public static (string, string, string) Key(HcFinding f) => (f.Plugin.ToLowerInvariant(), (f.FormId ?? "").ToLowerInvariant(), (f.Target ?? "").ToLowerInvariant());

    /// <summary>A row of the navmesh list: a plugin's copy of one big table, so all its rows are one finding.</summary>
    public static bool IsNavmeshList(HcFinding f) => f is { Class: "dangling", Type: "NavigationMeshInfoMap" };

    /// <param name="open">The dangling rows still open.</param>
    /// <param name="order">The active plugins in load order with their files.</param>
    /// <returns>Why a row is not counted, for each that is not.</returns>
    public static Dictionary<(string, string, string), string> Settle(IEnumerable<HcFinding> open, IEnumerable<(string Name, string Path)> order)
    {
        var rows = open.Where(f => f is { Class: "dangling", FormId: not null, Target: not null } && !IsNavmeshList(f)).DistinctBy(Key).ToList();
        var said = new Dictionary<(string, string, string), string>();
        if (rows.Count == 0) return said;
        var lo = XfixLoadOrder.Build(order);
        var wanted = rows.Select(f => KeyOf(lo, f.FormId!)).OfType<ulong>().ToHashSet();
        var copies = Read(lo, wanted, rows.Select(f => lo.IndexOf(f.Plugin)).Where(i => i >= 0).ToHashSet());
        var has = rows.Select(Key).ToHashSet();
        List<Copy> CopiesOf(HcFinding f) => KeyOf(lo, f.FormId!) is { } k && copies.TryGetValue(k, out var c) ? c : [];
        Copy? Own(HcFinding f) => CopiesOf(f).Find(c => c.Plugin == lo.IndexOf(f.Plugin));

        // the rows whose record names the target itself
        var direct = rows.Where(f => Own(f) is { Body: { } b } own && Names(lo, own.Plugin, b, f.Target!)).ToList();
        var inside = direct.ToLookup(f => (f.Plugin.ToLowerInvariant(), f.Target!.ToLowerInvariant()));
        foreach (var f in rows.Except(direct))
            if (Own(f) is { Body: not null } && Holders.Contains(f.Type ?? "") &&
                inside[(f.Plugin.ToLowerInvariant(), f.Target!.ToLowerInvariant())].FirstOrDefault() is { } i)
                said[Key(f)] = $"the link is in a record inside this one ({i.Type ?? "record"} {i.EditorId ?? i.FormId}), which is listed on its own";
        foreach (var f in direct)
        {
            if (NoWinner.Contains(f.Type ?? "") || CopiesOf(f).FindLast(c => !c.Partial) is not { } last || last.Plugin <= Own(f)!.Plugin) continue;
            var by = lo.Plugins[last.Plugin].Name;
            if (last.Deleted) said[Key(f)] = $"not used: {by} loads later and deletes this record";
            else if (has.Contains(Key(f with { Plugin = by })))
                said[Key(f)] = $"the game uses {by}'s copy of this record, which has the same broken link: listed there";
            else if (last.Body is { } body && !Names(lo, last.Plugin, body, f.Target!))
                said[Key(f)] = $"repaired by {by}: it loads later, and its copy of this record does not have the broken link";
        }
        return said;
    }

    private static (uint Id, string Owner)? Parts(string formId) =>
        formId.Split(':', 2) is [var id, var owner] && uint.TryParse(id, System.Globalization.NumberStyles.HexNumber, null, out var n) ? (n, owner) : null;

    internal static ulong? KeyOf(XfixLoadOrder lo, string formId) =>
        Parts(formId) is var (id, owner) && lo.IndexOf(owner) is >= 0 and var p ? lo.KeyIn(p, id) : null;

    /// <summary>Whether a record's bytes hold the target's id anywhere, as plugin p writes it. Four bytes that only happen to
    /// look like it make this true, which keeps a row listed.</summary>
    private static bool Names(XfixLoadOrder lo, int p, byte[] body, string target)
    {
        if (Parts(target) is not var (id, owner)) return true;
        var x = lo.Plugins[p];
        var mask = lo.IndexOf(owner) is >= 0 and var o && lo.Plugins[o].Light ? 0xFFFu : 0xFFFFFFu;
        var own = x.Name.Equals(owner, StringComparison.OrdinalIgnoreCase);
        for (var i = 0; i + 4 <= body.Length; i++)
        {
            var raw = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(i));
            if ((raw & mask) != (id & mask)) continue;
            var hi = (int)(raw >> 24);
            if (hi < x.MasterNames.Count ? x.MasterNames[hi].Equals(owner, StringComparison.OrdinalIgnoreCase) : own) return true;
        }
        return false;
    }

    /// <summary>Every plugin's copy of the wanted records, in load order. The plugins the rows are from are read first: they
    /// say in which top groups the records are, and the others are only read there.</summary>
    private static Dictionary<ulong, List<Copy>> Read(XfixLoadOrder lo, HashSet<ulong> wanted, HashSet<int> first)
    {
        var owners = wanted.Select(XfixLoadOrder.PluginOf).ToHashSet();
        var groups = new HashSet<uint>();
        var found = new List<(ulong Key, Copy Copy)>();
        void Scan(int p, IReadOnlySet<uint>? only)
        {
            var x = lo.Plugins[p];
            if (!owners.Contains(p) && !x.Masters.Any(owners.Contains)) return;
            var mine = new List<(ulong, Copy)>();
            var tops = new HashSet<uint>();
            try
            {
                EspTops.Each(x.Path, only, (top, _, flags, raw, _, body) =>
                {
                    var key = lo.Resolve(p, raw);
                    if (!wanted.Contains(key)) return;
                    tops.Add(top);
                    mine.Add((key, new Copy(p, flags, body())));
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            lock (found) { found.AddRange(mine); groups.UnionWith(tops); }
        }
        var few = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        Parallel.ForEach(first, few, p => Scan(p, null));
        if (groups.Contains(EspRecords.Cell) || groups.Contains(EspRecords.Wrld)) groups.UnionWith([EspRecords.Cell, EspRecords.Wrld]);
        var only = groups.ToHashSet();
        Parallel.For(0, lo.Plugins.Count, few, p => { if (!first.Contains(p)) Scan(p, only); });
        return found.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Select(x => x.Copy).OrderBy(c => c.Plugin).ToList());
    }
}
