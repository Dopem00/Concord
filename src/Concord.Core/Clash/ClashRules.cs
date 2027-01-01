using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>What became of one mod's records. Rows: one per record that lost something, and one per earlier mod whose value
/// the mod changed. Shared: its records that a plugin outside the mod has too. NotChecked: plugins with records that could
/// not be read; those records have no row.</summary>
public sealed record ClashJudged(string Mod, IReadOnlyList<string> Plugins, int Shared, List<ClashRow> Rows, List<ClashProblem> NotChecked);

/// <summary>The rules: is a changed record harmless, wanted, or worth a look? Three versions of a record are compared, field
/// by field: what it was before the mod, what the mod made of it, and what is used now. Every lost field gets the first of
/// the 14 rules that fits, and the record takes the worst verdict of its fields.
/// Before: the last plugin ahead of the mod that its plugin was built on, else the record's first version.
/// Now: the last plugin that no tool generated. A generated one behind it can only show that the mod's value came back.</summary>
public sealed class ClashRules(IClashSource source, ModGroups groups)
{
    /// <summary>Goes into the key of every stored verdict: raise it when a rule changes. It holds the comparison's version too.</summary>
    public const int Version = 100 * ClashFields.Version + 1;

    /// <summary>Rule 14: from this many records on, one plugin's visual differences of one kind are a pattern and stay at Look.</summary>
    public const int Pattern = 10;

    /// <summary>The field id of a whole record.</summary>
    public const string Everything = "*";

    // rule 7, in game units and radians
    private const double SmallStep = 8, SmallTurn = 0.09, FarAway = 256;

    private const int Threads = 8;

    private readonly ClashFields _fields = new(source);

    // ---------------------------------------------------------------- one mod

    /// <summary>Judges every record of a mod, where it loses and where it wins.</summary>
    /// <param name="chains">At least the chains that hold a plugin of the mod; others are skipped.</param>
    public ClashJudged Judge(string mod, IEnumerable<ClashChain> chains)
    {
        var mine = source.Plugins.Where(p => p.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(p => p.Index).ToHashSet();
        var loses = new ConcurrentBag<(ulong Key, ClashRow Row)>();
        var wins = new ConcurrentBag<(ulong Key, ClashRow Row)>();
        var unread = new ConcurrentDictionary<int, int>();
        var shared = 0;
        Parallel.ForEach(chains, new ParallelOptions { MaxDegreeOfParallelism = Threads }, chain =>
        {
            var at = Array.FindLastIndex(chain.Links, l => mine.Contains(l.Plugin));
            if (at < 0 || chain.Links.All(l => mine.Contains(l.Plugin))) return;
            Interlocked.Increment(ref shared);
            var versions = new ClashVersion?[chain.Links.Length];
            try
            {
                var lost = One(chain, versions, at, ClashSide.Loses);
                var won = new List<ClashRow>();
                // the last version of each other mod between the record's maker and the picked mod
                foreach (var other in Enumerable.Range(1, Math.Max(0, at - 1)).Where(i => !mine.Contains(chain.Links[i].Plugin))
                             .GroupBy(i => ModOf(chain, i), StringComparer.OrdinalIgnoreCase))
                    if (One(chain, versions, other.Last(), ClashSide.Wins, mine) is { } row)
                    {
                        row.Mine = Name(chain, at);
                        won.Add(row);
                    }
                if (lost != null) loses.Add((chain.Key, lost));
                foreach (var row in won) wins.Add((chain.Key, row));
            }
            catch (UnreadableException e)
            {
                unread.AddOrUpdate(e.Plugin, 1, (_, n) => n + 1);
            }
        });
        var rows = new List<ClashRow>();
        foreach (var side in new[] { loses, wins })
        {
            var sorted = side.OrderBy(r => r.Key).ThenBy(r => r.Row.Card, StringComparer.OrdinalIgnoreCase).Select(r => r.Row).ToList();
            Stray(sorted);
            rows.AddRange(sorted);
        }
        return new ClashJudged(mod, [.. source.Plugins.Where(p => mine.Contains(p.Index)).Select(p => p.Name)], shared, rows,
            [.. unread.OrderBy(u => u.Key).Select(u => new ClashProblem(source.Plugins[u.Key].Name, source.Plugins[u.Key].Mod,
                "some of its records could not be read, so they are not checked", u.Value))]);
    }

    /// <summary>Judges one plugin's version of one record on its own: the row, or null when nothing was lost. Rule 14 is left out,
    /// it needs all records of a mod. False: a version could not be read, so nothing is known.</summary>
    public bool TryOne(ClashChain chain, int at, out ClashRow? row)
    {
        row = null;
        try
        {
            row = One(chain, new ClashVersion?[chain.Links.Length], at, ClashSide.Loses);
            return true;
        }
        catch (UnreadableException) { return false; }
    }

    private sealed class UnreadableException(int plugin) : Exception
    {
        public int Plugin { get; } = plugin;
    }

    /// <param name="versions">The chain's versions read so far, shared by the calls for one chain.</param>
    /// <param name="by">Keep only what these plugins changed (the wins side).</param>
    private ClashRow? One(ClashChain chain, ClashVersion?[] versions, int at, ClashSide side, HashSet<int>? by = null)
    {
        if (at == chain.Links.Length - 1) return null;
        var fate = new Fate(this, chain, versions, at);
        fate.Judge();
        var lost = by == null ? fate.Losses : fate.Losses.Where(l => by.Contains(chain.Links[l.Setter].Plugin)).ToList();
        if (lost.Count == 0) return null;
        ClashVersion mine = fate.V(at), now = fate.V(fate.End);
        var row = new ClashRow
        {
            Id = source.Id(chain.Key),
            FormId = source.FormId(chain.Key),
            Type = mine.Type,
            EditorId = Known(mine.EditorId) ?? Known(now.EditorId),
            Name = Known(mine.Name) ?? Known(now.Name) ?? _fields.PlacedName(mine),
            Side = side,
            Mine = Name(chain, at),
            OtherMod = side == ClashSide.Wins ? ModOf(chain, at) : null,
            Winner = Name(chain, chain.Links.Length - 1),
            BeforeFrom = fate.Before < 0 ? null : Name(chain, fate.Before),
            Chain = [.. chain.Links.Select(l => source.Plugins[l.Plugin].Name)],
            Fields = [.. lost.Select(l => l.Field)],
            Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lost.Select(l => l.Exact)))), 0, 8),
        };
        row.DecidedBy = fate.PatchForBoth();
        // a patch that chose between the two mods is no open question
        if (row.DecidedBy != null) foreach (var f in row.Fields.Where(f => f.Wanted == ClashWanted.Both)) f.Wanted = ClashWanted.Known;
        if (side == ClashSide.Wins)
        {
            row.Card = CardId(side, ClashVerdict.Harmless, Name(chain, at), row.Type);
            foreach (var f in row.Fields) f.Why = OtherWay.GetValueOrDefault(f.Why, f.Why);
        }
        Settle(row);
        return row;
    }

    /// <summary>The reasons that speak of "your" mod, as they read on the wins side, where the other mod is the one that lost.</summary>
    private static readonly Dictionary<string, string> OtherWay = new()
    {
        ["A tool put yours back"] = "A tool put the other mod's value back",
        ["Changed by a mod built on yours"] = "Changed by a mod built on the other one",
        ["This patch knows your mod"] = "This patch knows the other mod",
        ["Your change is gone"] = "The other mod's change is gone",
        [GoneBeside] = "The other mod's change is gone. Your mod changed other parts of it",
        [GoneFar] = "The other mod's change is gone, and it stands far from where that mod put it",
        ["Entries your mod added are gone"] = "Entries the other mod added are gone",
        ["Entries your mod took out are back"] = "Entries the other mod took out are back",
        ["Entries your mod added are gone, and some it took out are back"] = "Entries the other mod added are gone, and some it took out are back",
    };

    private static string? Known(string s) => s.Length > 0 ? s : null;

    private ClashPlugin Plugin(ClashChain chain, int i) => source.Plugins[chain.Links[i].Plugin];
    private string Name(ClashChain chain, int i) => Plugin(chain, i).Name;
    private string ModOf(ClashChain chain, int i) => Plugin(chain, i).Mod;

    // ---------------------------------------------------------------- the record's verdict and its card

    public static string CardId(ClashSide side, ClashVerdict verdict, string plugin, string type) =>
        $"{side.ToString().ToLowerInvariant()}|{verdict.ToString().ToLowerInvariant()}|{plugin}|{type}";

    /// <summary>The other plugin of a card id (a file name cannot hold the separator).</summary>
    public static string CardPlugin(string card) => card.Split('|')[2];

    /// <summary>The verdict, the half of Wanted and the card of a record from its fields. A record that lost something to two
    /// plugins goes on the card of the one with more fields of the worst verdict, the later one when even.</summary>
    internal static void Settle(ClashRow row)
    {
        row.Verdict = row.Fields.Max(f => f.Verdict);
        row.Wanted = row.Verdict != ClashVerdict.Wanted ? null
            : row.Fields.Any(f => f.Wanted == ClashWanted.Both) ? ClashWanted.Both : ClashWanted.Known;
        var plugin = row.Side == ClashSide.Wins ? CardPlugin(row.Card)
            : row.Fields.Where(f => f.Verdict == row.Verdict).GroupBy(f => f.By)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => row.Chain.IndexOf(g.Key)).First().Key;
        row.Card = CardId(row.Side, row.Verdict, plugin, row.Type);
    }

    /// <summary>The later mod did change this record, only not this part of it.</summary>
    internal const string GoneBeside = "Your change is gone. The later mod changed other parts of it";
    private const string GoneFar = "Your change is gone, and it stands far from where you put it";

    /// <summary>Rule 14: things you only see or hear. A few of them are strays; many by one plugin are a pattern. An object put
    /// back far away is never a stray: mods hide things by moving them under the ground.</summary>
    /// <param name="rows">All rows of one side of one mod.</param>
    private static void Stray(List<ClashRow> rows)
    {
        static bool Fits(ClashRow row, ClashField f) => f.Rule == 9 && ClashFields.IsVisual(row.Type, f.Field) && f.Why != GoneFar && f.Why != OtherWay[GoneFar];
        var count = rows.SelectMany(r => r.Fields.Where(f => Fits(r, f)).Select(f => (r.Id, f.By, f.Group))).Distinct()
            .GroupBy(x => (x.By, x.Group)).ToDictionary(g => g.Key, g => g.Count());
        foreach (var row in rows)
        {
            var strays = row.Fields.Where(f => Fits(row, f) && count[(f.By, f.Group)] < Pattern).ToList();
            foreach (var f in strays) (f.Rule, f.Verdict, f.Why) = (14, ClashVerdict.Harmless, "A stray visual difference");
            if (strays.Count > 0) Settle(row);
        }
    }

    // ---------------------------------------------------------------- one version of one record

    /// <summary>A judged field. Setter: the place in the chain of the plugin that set the value used now. Exact: the three
    /// values to the last byte, for the fingerprint.</summary>
    private sealed record Loss(ClashField Field, int Setter, string Exact);

    /// <summary>A lost value on its way to a verdict.</summary>
    private sealed class Change
    {
        /// <summary>"DATA", or "DATA+8" for one word of it.</summary>
        public required string Id { get; init; }
        public required ClashHow How { get; init; }
        /// <summary>From this place to the last plugin that no tool generated, all have the value used now.</summary>
        public required int Setter { get; init; }
        public string Before { get; init; } = "";
        public required string Mine { get; init; }
        public required string Now { get; init; }
        public required string Exact { get; init; }
        /// <summary>True when the generated plugin at the end of the chain holds what the mod wanted.</summary>
        public required Func<ClashVersion, bool> IsBack { get; init; }
        /// <summary>A list: the mod's entries that are gone, and those it took out that are back.</summary>
        public List<ClashItem> Gone { get; init; } = [];
        public List<ClashItem> Returned { get; init; } = [];
    }

    /// <summary>What became of version number at of one chain.</summary>
    private sealed class Fate
    {
        private const int MostEntries = 20, MostWords = 5;

        private readonly ClashRules _rules;
        private readonly ClashFields _fields;
        private readonly ClashChain _chain;
        private readonly ClashVersion?[] _versions;
        private readonly int _at;

        private ClashVersion _mine = null!, _now = null!;
        private ClashVersion? _before;
        private string _type = "";

        public List<Loss> Losses { get; } = [];
        /// <summary>The last plugin that no tool generated.</summary>
        public int End { get; }
        /// <summary>The version the mod was built on, -1 when the mod made the record.</summary>
        public int Before { get; } = -1;

        public Fate(ClashRules rules, ClashChain chain, ClashVersion?[] versions, int at)
        {
            (_rules, _fields, _chain, _versions, _at) = (rules, rules._fields, chain, versions, at);
            End = chain.Links.Length - 1;
            while (End > at && XfixCommon.IsGenerated(rules.Name(chain, End))) End--;
            for (var i = at - 1; i >= 0 && Before < 0; i--)
                if (!IsSameMod(i) && HasMaster(at, i)) Before = i;
            if (Before < 0 && at > 0 && !IsSameMod(0)) Before = 0;
        }

        private bool Generated => End < _chain.Links.Length - 1;

        public ClashVersion V(int i) => _versions[i] ??= _fields.Read(_chain.Links[i]) ?? throw new UnreadableException(_chain.Links[i].Plugin);

        private bool IsSameMod(int i) => _rules.ModOf(_chain, i).Equals(_rules.ModOf(_chain, _at), StringComparison.OrdinalIgnoreCase);

        /// <summary>The plugin at place i was built on the one at place j.</summary>
        private bool HasMaster(int i, int j) => _rules.Plugin(_chain, i).MasterIndexes.Contains(_chain.Links[j].Plugin);

        /// <summary>The plugin whose version is used, when it is a patch that had to decide between this mod and another one: built
        /// on both (for a mod that is a patch itself, a mod it was made for is enough). Null for any other plugin, also for a fix
        /// built on half the list.</summary>
        public string? PatchForBoth()
        {
            if (!Enumerable.Range(0, End).Any(i => HasMaster(End, i) && (i == _at || HasMaster(_at, i)) && !XfixLoadOrder.IsOfficial(_rules.Name(_chain, i)))) return null;
            var mods = Enumerable.Range(0, End).Where(i => HasMaster(End, i) && !XfixLoadOrder.IsOfficial(_rules.Name(_chain, i)))
                .Select(i => _rules.ModOf(_chain, i)).Where(m => !m.Equals(_rules.ModOf(_chain, End), StringComparison.OrdinalIgnoreCase));
            return mods.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1 ? _rules.Name(_chain, End) : null;
        }

        private static IReadOnlyList<ClashItem> Of(ClashVersion? v, string field) => v?[field] ?? [];

        public void Judge()
        {
            if (End == _at)
            {
                if (Generated) Rebuilt();
                return;
            }
            if (IsSameMod(End)) return;
            (_mine, _now) = (V(_at), V(End));
            if (_now.Sig != _mine.Sig) return;
            _before = Before < 0 ? null : V(Before);
            _type = _mine.Type;

            State();
            if (((_mine.State | _now.State) & EspRecord.FlagDeleted) != 0) return;
            var fields = _before == null ? _mine.Fields.Keys.ToList() : _mine.Fields.Keys.Union(_before.Fields.Keys).ToList();
            foreach (var field in fields)
            {
                // keywords and scripts are entries even when there is only one
                if (_mine[field].Count <= 1 && Of(_before, field).Count <= 1 && _now[field].Count <= 1 && field is not ("KWDA" or "VMAD")) OneValue(field);
                else Entries(field);
            }
        }

        // ------------------------------------------------------------ what was lost

        /// <summary>Rule 1 for a whole record: only generated plugins come after the mod.</summary>
        private void Rebuilt()
        {
            var tool = _chain.Links.Length - 1;
            Losses.Add(new Loss(new ClashField
            {
                Field = Everything,
                Label = "The whole record",
                Group = Everything,
                How = ClashHow.Replaced,
                Verdict = ClashVerdict.Wanted,
                Wanted = ClashWanted.Known,
                Rule = 1,
                Why = "A tool wrote this record again after your version",
                By = _rules.Name(_chain, tool),
            }, tool, Everything));
        }

        /// <summary>Deleted, switched off, or in the game.</summary>
        private void State()
        {
            uint mine = _mine.State, now = _now.State;
            if (now == mine) return;
            var changed = _before == null || mine != _before.State;
            if (!changed && now == 0) return;
            Add(new Change
            {
                Id = ClashFields.StateField,
                How = !changed ? ClashHow.Removed : now == _before?.State ? ClashHow.Undone : ClashHow.Replaced,
                Setter = SetterOf(v => v.State == now),
                Before = _before == null ? "" : ClashFields.ShowState(_before.State),
                Mine = ClashFields.ShowState(mine),
                Now = ClashFields.ShowState(now),
                Exact = $"{ClashFields.StateField}: {_before?.State:X} | {mine:X} | {now:X}",
                IsBack = tool => tool.State == mine,
            });
        }

        /// <summary>A field with one value: compared word by word when all three are of one size, else as a whole.</summary>
        private void OneValue(string field)
        {
            var changed = _before == null ? [ClashFields.Whole] : Differences(_before, field);
            if (changed.Count == 0) return;
            var lost = Differences(_now, field);
            if (lost.Count == 0) return;
            var place = field == "DATA" && _type is "REFR" or "ACHR";
            if (changed.Contains(ClashFields.Whole) || lost.Contains(ClashFields.Whole) || place || _mine[field][0].Data.Length <= 4)
            {
                WholeValue(field);
                return;
            }
            // words with the same setter and the same fate are one line on the page
            foreach (var words in changed.Intersect(lost).GroupBy(o =>
                         (Undone: _fields.SameSpot(_before!, _now, field, o), Setter: SetterOf(v => _fields.SameSpot(v, _now, field, o)))))
            {
                var spots = words.ToList();
                Add(new Change
                {
                    Id = $"{field}+{spots[0]}",
                    How = words.Key.Undone ? ClashHow.Undone : ClashHow.Replaced,
                    Setter = words.Key.Setter,
                    Before = ShowSpots(_before!, field, spots),
                    Mine = ShowSpots(_mine, field, spots),
                    Now = ShowSpots(_now, field, spots),
                    Exact = $"{field}+{string.Join(",", spots)}: {ExactSpots(_before!, field, spots)} | {ExactSpots(_mine, field, spots)} | {ExactSpots(_now, field, spots)}",
                    IsBack = IsBack(field, tool => spots.All(o => _fields.SameSpot(_mine, tool, field, o))),
                });
            }
        }

        private List<int> Differences(ClashVersion other, string field) =>
            _mine[field].Count != other[field].Count ? [ClashFields.Whole]
            : _mine[field] is [var mine] ? _fields.Diff(_mine.Plugin, mine, other.Plugin, other[field][0]) : [];

        private void WholeValue(string field) => Add(new Change
        {
            Id = field,
            How = _before != null && _fields.SameField(_before, _now, field) ? ClashHow.Undone : ClashHow.Replaced,
            Setter = SetterOf(v => _fields.SameField(v, _now, field)),
            Before = _before == null ? "" : _fields.Show(_before, field),
            Mine = _fields.Show(_mine, field),
            Now = _fields.Show(_now, field),
            Exact = Exact(field),
            IsBack = IsBack(field, tool => _fields.SameField(_mine, tool, field)),
        });

        /// <summary>A list with one entry can come back with others beside it, any other value only as it was.</summary>
        private Func<ClashVersion, bool> IsBack(string field, Func<ClashVersion, bool> asItWas) =>
            ClashFields.IsEntryList(_type, field) ? tool => IsListBack(tool, field, Gone(field), Returned(field)) : asItWas;

        private string ShowSpots(ClashVersion v, string field, List<int> spots) =>
            string.Join(", ", spots.Take(MostWords).Select(o => _fields.ShowSpot(v, field, o)).Distinct()) +
            (spots.Count > MostWords ? $" and {spots.Count - MostWords} more" : "");

        private string ExactSpots(ClashVersion v, string field, List<int> spots)
        {
            var value = v[field][0];
            return string.Join(",", spots.Select(o => value.IsFid(o) == true
                ? _fields.ShowWord(v.Plugin, ClashFields.WordAt(v, field, o), true)
                : Convert.ToHexString(value.Data.AsSpan(o, Math.Min(4, value.Data.Length - o)))));
        }

        /// <summary>A list: compared entry by entry, so a list the later mod only added to has lost nothing.</summary>
        private void Entries(string field)
        {
            List<ClashItem> gone = Gone(field), returned = Returned(field);
            if (gone.Count + returned.Count == 0) return;
            Add(new Change
            {
                Id = field,
                How = _before != null && _fields.SameField(_before, _now, field) ? ClashHow.Undone : ClashHow.Part,
                Setter = SetterOf(v => _fields.SameField(v, _now, field)),
                Before = _before == null ? "" : _fields.Show(_before, field),
                Mine = _fields.Show(_mine, field),
                Now = _fields.Show(_now, field),
                Exact = Exact(field),
                IsBack = tool => IsListBack(tool, field, gone, returned),
                Gone = gone,
                Returned = returned,
            });
        }

        /// <summary>The entries the mod added that are not there now.</summary>
        private List<ClashItem> Gone(string field)
        {
            var added = _before == null ? _mine[field] : _fields.Minus(_mine.Plugin, _mine[field], _before.Plugin, _before[field]);
            return _fields.Minus(_mine.Plugin, added, _now.Plugin, _now[field]);
        }

        /// <summary>The entries the mod took out that are there again.</summary>
        private List<ClashItem> Returned(string field) =>
            _before == null ? [] : [.. _fields.Minus(_before.Plugin, _before[field], _mine.Plugin, _mine[field]).Where(r => IsIn(r, _now, field))];

        private bool IsIn(ClashItem fromBefore, ClashVersion v, string field) => v[field].Any(i => _fields.Same(_before!.Plugin, fromBefore, v.Plugin, i));

        private string Exact(string field)
        {
            string Of(ClashVersion? v) => v == null ? "" : _fields.Exact(v.Plugin, v[field]);
            return $"{field}: {Of(_before)} | {Of(_mine)} | {Of(_now)}";
        }

        private int SetterOf(Func<ClashVersion, bool> isAsNow)
        {
            var i = End;
            while (i - 1 > _at && isAsNow(V(i - 1))) i--;
            return i;
        }

        // ------------------------------------------------------------ the verdict

        /// <summary>The rule table, top to bottom: the first rule that fits decides.</summary>
        private void Add(Change change)
        {
            var field = ClashFields.BaseField(change.Id);
            var family = ClashFields.Family(_type, field);
            var setters = Enumerable.Range(change.Setter, End - change.Setter + 1).ToList();
            var undone = change.How == ClashHow.Undone;
            var list = change.How == ClashHow.Part;
            var (step, turn) = Move(field);

            const ClashVerdict harmless = ClashVerdict.Harmless, wanted = ClashVerdict.Wanted, look = ClashVerdict.Look;
            var (rule, verdict, why) =
                Generated && V(_chain.Links.Length - 1) is var tool && tool.Sig == _mine.Sig && change.IsBack(tool) ? (1, wanted, "A tool put yours back")
                : ClashFields.IsEditorData(_type, field) ? (2, harmless, "Only data the editor saves by itself")
                : _before == null ? (3, wanted, "Changed by a mod built on yours")
                : setters.Any(i => HasMaster(i, _at) || IsSameMod(i)) ? (4, wanted, "This patch knows your mod")
                : setters.Any(i => _rules._groups.Hides(_chain.Links[i].Plugin, _chain.Links[_at].Plugin)) ? (5, wanted, "Listed as fine in an xEdit ModGroup")
                : _type == "PACK" && setters.Any(HasNewJob) ? (6, wanted, "The later mod gave this schedule another job")
                : step <= SmallStep && turn < SmallTurn ? (7, harmless, "Moved by less than a hand")
                : (undone || ClashFields.IsWhole(_type)) && setters.Any(i => Touched(i, family)) ? (8, wanted, "Both mods changed it")
                : undone ? (9, look, step is > FarAway and < double.MaxValue ? GoneFar : setters.Any(i => Touched(i, null)) ? GoneBeside : "Your change is gone")
                : list && ClashFields.IsEntryList(_type, field) ? WroteItsOwn(field) ? (11, wanted, "The later mod wrote its own list") : (10, look, LostEntries(change))
                : !list && ClashFields.IsWorkingPart(field) ? (12, look, "Both changed a part that must fit together")
                : (13, wanted, change.How == ClashHow.Removed ? "The later mod takes this out of the game" : "Both mods changed it");

            Losses.Add(new Loss(new ClashField
            {
                Field = change.Id,
                Label = ClashFields.Label(_type, field),
                Group = family,
                How = change.How,
                Verdict = verdict,
                Wanted = verdict != wanted ? null : rule is 8 or 11 or 13 ? ClashWanted.Both : ClashWanted.Known,
                Rule = rule,
                Why = why,
                By = _rules.Name(_chain, change.Setter),
                Before = change.Before,
                Mine = change.Mine,
                Now = change.Now,
                LostAdded = ShowEntries(_mine, field, change.Gone),
                LostRemoved = _before == null ? null : ShowEntries(_before, field, change.Returned),
            }, change.Setter, change.Exact));
        }

        /// <summary>Rule 1 for a list, in both directions: every lost entry is there again, and every returned one is out again.
        /// A tool that only does the first put the lists of two mods together and lost what the mod took out.</summary>
        private bool IsListBack(ClashVersion tool, string field, List<ClashItem> gone, List<ClashItem> returned) =>
            _fields.Minus(_mine.Plugin, gone, tool.Plugin, tool[field]).Count == 0 && !returned.Any(r => IsIn(r, tool, field));

        /// <summary>Rule 6: an AI schedule with a new Editor ID does something else now.</summary>
        private bool HasNewJob(int i) =>
            V(i).EditorId is { Length: > 0 } name && !name.Equals(_before!.EditorId, StringComparison.OrdinalIgnoreCase);

        /// <summary>Rule 7: how far an object stands from the place the mod gave it, and the largest turn (double.MaxValue for
        /// a field that is no place).</summary>
        private (double Step, double Turn) Move(string field)
        {
            if (field != "DATA" || _type is not ("REFR" or "ACHR") || _mine[field] is not [{ Data.Length: 24 }] || _now[field] is not [{ Data.Length: 24 }])
                return (double.MaxValue, double.MaxValue);
            double At(ClashVersion v, int o) => BitConverter.UInt32BitsToSingle(ClashFields.WordAt(v, field, o));
            double way = 0, turn = 0;
            for (var o = 0; o < 12; o += 4)
            {
                way += Math.Pow(At(_now, o) - At(_mine, o), 2);
                var angle = Math.Abs(At(_now, o + 12) - At(_mine, o + 12)) % Math.Tau;
                turn = Math.Max(turn, Math.Min(angle, Math.Tau - angle));
            }
            return (Math.Sqrt(way), turn);
        }

        /// <summary>Rule 8: the plugin at place i changed something in this group of fields against the version it was built on, so
        /// it meant the value it has. A plugin that changed nothing there only carries the old value along.</summary>
        /// <param name="family">null: any field of the record. A record that is one whole (IsWhole), and a person that now
        /// follows another template, count as touched everywhere: a field left empty there is no old value.</param>
        private bool Touched(int i, string? family)
        {
            var from = i - 1;
            while (from > 0 && !HasMaster(i, from)) from--;
            ClashVersion his = V(i), old = V(from);
            if (family == ClashFields.ShownOrHidden && his.State != old.State) return true;
            if (ClashFields.IsWhole(_type) || _type == "NPC_" && !_fields.SameField(his, old, "TPLT")) family = null;
            return his.Fields.Keys.Union(old.Fields.Keys).Any(f =>
                (family == null || ClashFields.Family(_type, f) == family) && !ClashFields.IsEditorData(_type, f) && !_fields.SameField(his, old, f));
        }

        /// <summary>Rule 11: under half of the list from before is left, so the later mod did not add to it but replaced it.</summary>
        private bool WroteItsOwn(string field)
        {
            var before = _before![field];
            var kept = before.Count - _fields.Minus(_before.Plugin, before, _now.Plugin, _now[field]).Count;
            return before.Count > 1 && kept * 2 < before.Count;
        }

        private static string LostEntries(Change change) =>
            change.Returned.Count == 0 ? "Entries your mod added are gone"
            : change.Gone.Count == 0 ? "Entries your mod took out are back"
            : "Entries your mod added are gone, and some it took out are back";

        private List<string>? ShowEntries(ClashVersion v, string field, List<ClashItem> items)
        {
            if (items.Count == 0) return null;
            var shown = items.Take(MostEntries).Select(i => _fields.Show(v.Plugin, _type, field, [i])).ToList();
            if (items.Count > MostEntries) shown.Add($"and {items.Count - MostEntries} more");
            return shown;
        }
    }

    private readonly ModGroups _groups = groups;
}
