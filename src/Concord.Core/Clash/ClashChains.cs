using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>Every record that two or more plugins have, with those plugins in load order. Kept as flat arrays (about 40 bytes
/// a link), so the headers of the records only one plugin has can be let go. Ordered by key.</summary>
public sealed class ClashChains
{
    private readonly ulong[] _keys;
    private readonly int[] _start; // of chain i in _links; one more at the end
    private readonly ClashLink[] _links;

    /// <summary>Different records on the whole list, those in 2+ plugins (Count) and those in 3+.</summary>
    public int Different { get; }
    public int Count => _keys.Length;
    public int SharedByThree { get; }
    public int Longest { get; }

    private ClashChains(ulong[] keys, int[] start, ClashLink[] links, int different)
    {
        (_keys, _start, _links, Different) = (keys, start, links, different);
        for (var i = 0; i < keys.Length; i++)
        {
            var n = start[i + 1] - start[i];
            if (n > 2) SharedByThree++;
            Longest = Math.Max(Longest, n);
        }
    }

    /// <summary>heads[p]: the records of plugin p, null for one that is not checked. A record whose FormID belongs to no loaded
    /// plugin has no key and is left out. A plugin that has the same record twice counts with the last one, as in the game.</summary>
    internal static ClashChains Build(IReadOnlyList<ClashHead[]?> heads, Func<int, uint, ulong> resolve)
    {
        var at = new int[heads.Count + 1];
        for (var p = 0; p < heads.Count; p++) at[p + 1] = checked(at[p] + (heads[p]?.Length ?? 0));
        var keys = new ulong[at[^1]];
        var owner = new ulong[at[^1]]; // plugin, row: also the order of the links in a chain
        Parallel.For(0, heads.Count, p =>
        {
            if (heads[p] is not { } h) return;
            for (var j = 0; j < h.Length; j++)
            {
                keys[at[p] + j] = resolve(p, h[j].FormId);
                owner[at[p] + j] = (ulong)(uint)p << 32 | (uint)j;
            }
        });
        Array.Sort(keys, owner);

        var outKeys = new List<ulong>();
        var start = new List<int> { 0 };
        var links = new List<ClashLink>();
        var different = 0;
        for (int a = 0, b; a < keys.Length && keys[a] != XfixLoadOrder.None; a = b)
        {
            for (b = a + 1; b < keys.Length && keys[b] == keys[a];) b++;
            different++;
            if (b - a == 1) continue;
            Array.Sort(owner, a, b - a);
            for (var x = a; x < b; x++)
            {
                var p = (int)(owner[x] >> 32);
                if (x + 1 < b && (int)(owner[x + 1] >> 32) == p) continue;
                links.Add(new ClashLink(p, heads[p]![(int)(uint)owner[x]]));
            }
            if (links.Count - start[^1] == 1) { links.RemoveAt(links.Count - 1); continue; } // one plugin, twice
            outKeys.Add(keys[a]);
            start.Add(links.Count);
        }
        return new ClashChains([.. outKeys], [.. start], [.. links], different);
    }

    public ClashChain this[int i] => new(_keys[i], _links[_start[i].._start[i + 1]]);

    public IEnumerable<ClashChain> All()
    {
        for (var i = 0; i < Count; i++) yield return this[i];
    }

    /// <summary>The chain of one record, null when fewer than two plugins have it.</summary>
    public ClashChain? Find(ulong key) => Array.BinarySearch(_keys, key) is >= 0 and var i ? this[i] : null;

    /// <summary>The records one of these plugins has and a plugin outside them has too: what a mod shares with others.</summary>
    public IEnumerable<ClashChain> SharedBy(IReadOnlySet<int> plugins)
    {
        for (var i = 0; i < Count; i++)
        {
            bool inside = false, outside = false;
            for (var l = _start[i]; l < _start[i + 1] && !(inside && outside); l++)
                if (plugins.Contains(_links[l].Plugin)) inside = true;
                else outside = true;
            if (inside && outside) yield return this[i];
        }
    }

    /// <summary>Per mod: how many records it shares with another mod (the picker's list), in one pass.</summary>
    public Dictionary<string, int> SharedPerMod(IReadOnlyList<ClashPlugin> plugins)
    {
        var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Count; i++)
        {
            mods.Clear();
            for (var l = _start[i]; l < _start[i + 1]; l++) mods.Add(plugins[_links[l].Plugin].Mod);
            if (mods.Count < 2) continue;
            foreach (var m in mods) count[m] = count.GetValueOrDefault(m) + 1;
        }
        return count;
    }
}
