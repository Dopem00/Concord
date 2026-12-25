using System.Buffers.Binary;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

/// <summary>Dialogue lines the game can never play. In a topic the game takes the first line whose conditions hold. A line that
/// stands behind another one whose conditions hold every time its own do is never reached, so what it lacks harms nobody.
/// Said only when it is certain: the line's own "comes after" link (PNAM) leads to the other line, every condition of the
/// other line is also one of its own, and the other line is not a random one or one that is said only once.</summary>
public static class LineOrder
{
    private static readonly uint Dial = EspRecords.Sig("DIAL"), Info = EspRecords.Sig("INFO"), Pnam = EspRecords.Sig("PNAM"), Enam = EspRecords.Sig("ENAM"),
        Ctda = EspRecords.Sig("CTDA"), Cis1 = EspRecords.Sig("CIS1"), Cis2 = EspRecords.Sig("CIS2"), Snam = EspRecords.Sig("SNAM"), SharedLines = EspRecords.Sig("IDAT");

    /// <summary>ENAM flags of a line that gives way to a later one, or that does not play like the others: random, say once, needs the
    /// player to press activate, random end, invisible continue, walk away.</summary>
    private const int GivesWay = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
    /// <summary>The second byte: walk away, not shown in the menu.</summary>
    private const int GivesWayToo = 0x01;
    private const ushort GetRandomPercent = 77;

    private sealed record Condition(int Operator, ulong Value, ushort Function, ulong First, ulong Second, uint RunOn, ulong Reference, uint RunOnNumber, string Text = "");

    /// <summary>The winning copy of a line. All: the groups that must all hold, each a set of which one must hold (OR).</summary>
    private sealed record Line(ulong Key, ulong? After, bool GivesWay, bool Gone, List<HashSet<Condition>> All);

    /// <param name="infos">The lines asked about, as houseCARL names them ("70EA52:WhiterunValley3.esp").</param>
    /// <param name="order">The active plugins in load order with their files.</param>
    /// <returns>For each of them that is never reached, the line that answers instead.</returns>
    public static Dictionary<string, string> NeverReached(IEnumerable<string> infos, IEnumerable<(string Name, string Path)> order)
    {
        var lo = XfixLoadOrder.Build(order);
        var wanted = infos.Distinct(StringComparer.OrdinalIgnoreCase).Select(i => (Id: i, Key: LinkWinners.KeyOf(lo, i))).Where(x => x.Key != null)
            .ToDictionary(x => x.Id, x => x.Key!.Value, StringComparer.OrdinalIgnoreCase);
        var said = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return said;

        var keys = wanted.Values.ToHashSet();
        var topicOf = new Dictionary<ulong, ulong>();
        Each(keys.Select(XfixLoadOrder.PluginOf).ToHashSet(), (_, sig, _, key, topic, _) => { if (sig == Info && keys.Contains(key)) topicOf[key] = topic; });
        var topics = topicOf.Values.ToHashSet();
        var lines = new Dictionary<(ulong Topic, ulong Line), Line?>();
        var shared = new HashSet<ulong>();
        Each(topics.Select(XfixLoadOrder.PluginOf).ToHashSet(), (p, sig, flags, key, topic, body) =>
        {
            if (sig == Dial && topics.Contains(key) && body() is { } d && new EspRecord { Body = d }.Sub(Snam) is { Length: >= 4 } s &&
                BinaryPrimitives.ReadUInt32LittleEndian(s.Span) == SharedLines) shared.Add(key);
            if (sig == Info && topics.Contains(topic)) lines[(topic, key)] = body() is { } b ? Read(lo, p, key, flags, b) : null;
        });

        foreach (var (id, key) in wanted)
        {
            // lines other lines borrow their words from are not played in order
            if (!topicOf.TryGetValue(key, out var topic) || shared.Contains(topic) || lines.GetValueOrDefault((topic, key)) is not { } own) continue;
            if (Before(own, k => lines.GetValueOrDefault((topic, k))).FirstOrDefault(x => !x.GivesWay && !x.Gone && Covers(x, own)) is { } first)
                said[id] = lo.HouseCarlId(first.Key);
        }
        return said;

        // the DIAL group of every plugin that can hold records of these plugins, in load order
        void Each(HashSet<int> owners, Action<int, uint, uint, ulong, ulong, Func<byte[]?>> visit)
        {
            foreach (var x in lo.Plugins.Where(x => owners.Contains(x.Index) || x.Masters.Any(owners.Contains)))
                try
                {
                    EspTops.Each(x.Path, new HashSet<uint> { Dial }, (_, sig, flags, raw, label, body) =>
                        visit(x.Index, sig, flags, lo.Resolve(x.Index, raw), sig == Info ? lo.Resolve(x.Index, label) : XfixLoadOrder.None, body));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The lines this one stands behind. Links that run in a circle put none of the circle's lines first, so the walk
    /// ends at the first of them.</summary>
    private static List<Line> Before(Line own, Func<ulong, Line?> find)
    {
        var chain = new List<Line>();
        for (var at = own; at.After is { } k && find(k) is { } next; at = next)
        {
            if (k == own.Key) return [];
            if (chain.FindIndex(c => c.Key == k) is >= 0 and var i) return chain[..(i + 1)];
            chain.Add(next);
        }
        return chain;
    }

    /// <summary>Whether first's conditions hold every time later's do.</summary>
    private static bool Covers(Line first, Line later) =>
        first.All.All(need => need.All(c => c.Function != GetRandomPercent) && later.All.Any(has => has.IsSubsetOf(need)));

    private static Line Read(XfixLoadOrder lo, int p, ulong key, uint flags, byte[] body)
    {
        ulong? after = null;
        var (gives, open) = (false, false);
        var all = new List<List<Condition>>();
        foreach (var (sig, data) in new EspRecord { Body = body }.Subs())
        {
            var d = data.Span;
            if (sig == Pnam && d.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(d) is not 0 and var raw) after = lo.Resolve(p, raw);
            else if (sig == Enam && d.Length >= 4) gives = (d[0] & GivesWay) != 0 || (d[1] & GivesWayToo) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(d[2..]) != 0;
            else if (sig == Ctda && d.Length >= 28)
            {
                if (!open) all.Add([]);
                all[^1].Add(new Condition(d[0] & 0xFE, (d[0] & 4) != 0 ? Form(4, d) : BinaryPrimitives.ReadUInt32LittleEndian(d[4..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(d[8..]), Form(12, d), Form(16, d), BinaryPrimitives.ReadUInt32LittleEndian(d[20..]), Form(24, d),
                    // which quest alias (or package data) it is asked of
                    d.Length >= 32 ? BinaryPrimitives.ReadUInt32LittleEndian(d[28..]) : 0xFFFFFFFF));
                open = (d[0] & 1) != 0;
            }
            // what a condition asks for by name (a script variable) stands behind it
            else if ((sig == Cis1 || sig == Cis2) && all.Count > 0) all[^1][^1] = all[^1][^1] with { Text = $"{all[^1][^1].Text}|{EspRecords.SigName(sig)}={EspRecords.ZString(d).ToLowerInvariant()}" };
        }
        return new Line(key, after, gives, (flags & (EspRecord.FlagDeleted | 0x1000)) != 0, all.Select(g => g.ToHashSet()).ToList());

        // whether a value is a number or a record is not looked at: it is the same in two plugins when it is the same number and
        // would be a record of the same plugin
        ulong Form(int at, ReadOnlySpan<byte> d)
        {
            var (raw, x) = (BinaryPrimitives.ReadUInt32LittleEndian(d[at..]), lo.Plugins[p]);
            var hi = (int)(raw >> 24);
            return raw == 0 ? 0 : hi == x.Masters.Length ? XfixLoadOrder.Key(p, raw) : hi < x.Masters.Length && x.Masters[hi] >= 0 ? XfixLoadOrder.Key(x.Masters[hi], raw) : ulong.MaxValue - raw;
        }
    }
}
