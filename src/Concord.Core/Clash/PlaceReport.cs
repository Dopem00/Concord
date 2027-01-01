using System.Diagnostics;
using System.Globalization;
using Concord.Core.Formats;
using Concord.Core.Verify;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>"What changed this place?": every plugin that touches one cell, by kind (land, objects, navmesh, light and weather),
/// what it changed, and whether that is in the game or lost to a plugin loaded later. A plugin's own change is what differs from
/// the version it was made on: the newest earlier one of its masters. Reads only.</summary>
public sealed class PlaceReport
{
    private static readonly uint Land = EspRecords.Sig("LAND"), Navm = EspRecords.Sig("NAVM"), Achr = EspRecords.Sig("ACHR"), Ligh = EspRecords.Sig("LIGH"),
        Refr = EspRecords.Sig("REFR"), BaseName = EspRecords.Sig("NAME");
    private const int ItemsShown = 50;
    /// <summary>Game units to a metre.</summary>
    private const float Metre = 70f;
    private const string Copy = "Holds a copy, changes nothing.";

    private readonly PlaceIndex _index;
    private readonly PlaceFind _find;
    private readonly ClashFields _fields;
    private readonly PlaceLand _land;

    public PlaceReport(PlaceIndex index)
    {
        _index = index;
        _find = new PlaceFind(index);
        _fields = new ClashFields(index);
        _land = new PlaceLand(index, _find);
    }

    /// <summary>asked: a place name, a cell name, grid numbers or a cell id. world: for grid numbers, null for Skyrim's own.</summary>
    public PlaceAnswer Ask(string asked, string? world = null) => Answer(asked, null, () => _find.Ask(asked, world));

    /// <summary>from: the name of the log or save, for the page.</summary>
    public PlaceAnswer AskCrash(IEnumerable<CrashObject> near, string from) => Answer("", from, () => _find.FromCrash(near));

    public PlaceAnswer AskSave(string location, string from) => Answer(location, from, () => _find.FromSave(location));

    private PlaceAnswer Answer(string asked, string? from, Func<PlaceFind.Found> look)
    {
        var sw = Stopwatch.StartNew();
        var f = look();
        var a = new PlaceAnswer { Asked = asked.Trim(), From = from, Say = f.Say, Matches = f.Matches, MatchCount = f.Count, Made = DateTime.Now, ReadAgain = _index.ReadAgain };
        if (f.Cell is { } cell) Fill(a, cell);
        a.NotChecked.AddRange(_index.NotChecked.Select(p => $"{p.Plugin}: {p.Why}"));
        if (a.Place != null)
        {
            a.NotChecked.Add("What a mod changes only while the game runs (scripts, SkyPatcher, Base Object Swapper).");
            a.NotChecked.Add("Meshes, textures and the far view (LOD). A gap you see can also come from those.");
            a.NotChecked.Add("Objects a mod moved in or out by more than one cell.");
        }
        a.Seconds = Math.Round(sw.Elapsed.TotalSeconds, 2);
        return a;
    }

    private void Fill(PlaceAnswer a, PlaceFind.CellPlace cell)
    {
        var outside = cell.HasGrid;
        var here = outside ? _find.OnGrid(cell.World, cell.X, cell.Y) : [cell];
        var location = _find.LocationOf(cell);
        var inWorld = cell.World != XfixLoadOrder.None;
        a.Place = new PlaceInfo(_find.Called(cell), _find.CellEditorId(cell), _index.Id(cell.Key), inWorld ? _find.WorldName(cell.World) : null,
            inWorld ? _index.Id(cell.World) : null, outside ? cell.X : null, outside ? cell.Y : null, location == XfixLoadOrder.None ? null : _index.Name(location));
        if (here.Count > 1)
            a.Notes.Add($"{here.Count} different cell records claim this spot ({string.Join(", ", here.Select(c => _index.Id(c.Key)))}). The game can use only one, so parts of the others can be missing.");

        if (outside) Ground(a, cell);
        var (objects, lights, navmeshes) = Inhabitants(here, cell);
        a.Kinds.Add(Records("objects", "Objects", objects, "object", "objects", "objects"));
        a.Kinds.Add(Records("navmesh", "Navmesh (where people can walk)", navmeshes, "navmesh", "navmeshes", "the navmesh"));
        a.Kinds.Add(LightAndWeather(cell, lights));

        var rows = a.Kinds.SelectMany(k => k.Rows).ToList();
        int Plugins(Func<PlaceRow, bool> which) => rows.Where(which).Select(r => r.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int mods = Plugins(r => r.Result != PlaceRow.Same), lost = Plugins(r => r.Result is PlaceRow.Lost or PlaceRow.Partly), torn = a.Tears.Count(t => !t.InGame);
        var unread = _index.NotChecked.Select(p => p.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        a.Say = (mods == 0 ? unread == 0 ? "Concord found no mod that changes this place."
                : $"No mod that Concord could read changes this place. {Count(unread, "plugin", "plugins")} could not be read in full." : $"{Count(mods, "plugin changes", "plugins change")} this place. " +
                (lost == 0 ? "Nothing is lost." : $"{Count(lost, "loses", "lose")} some or all of it to a plugin loaded later.")) +
            (torn > 0 ? $" The ground does not meet the next cell on {Count(torn, "side", "sides")}." : "") +
            (mods > 0 && unread > 0 ? $" {Count(unread, "plugin", "plugins")} could not be read in full, so more may be lost." : "");
    }

    // ------------------------------------------------------------ words

    /// <summary>The mod a plugin comes from.</summary>
    private string Who(int plugin)
    {
        var p = _index.Plugins[plugin];
        return _land.IsGame(plugin) ? "the game" : p.Mod.Length == 0 || p.Mod.StartsWith('<') ? p.Name : p.Mod;
    }

    /// <summary>"A is used", "A, B and 3 more are used".</summary>
    private string AreUsed(IEnumerable<int> plugins)
    {
        var names = plugins.Select(Who).Distinct().ToList();
        return names.Count > 3 ? $"{string.Join(", ", names.Take(2))} and {N(names.Count - 2)} more are used" : $"{List(names)} {(names.Count == 1 ? "is" : "are")} used";
    }

    private static string List(List<string> names) => names.Count < 2 ? string.Concat(names) : string.Join(", ", names.SkipLast(1)) + " and " + names[^1];

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Metres(float units) => (units / Metre).ToString("0.0", CultureInfo.InvariantCulture) + " m";
    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{N(n)} {many}";

    // ------------------------------------------------------------ who changed what

    /// <summary>One part a version changed. By: the plugin whose value is used instead when it is lost.</summary>
    private readonly record struct Change(int Version, int Part, bool Used, int By);

    /// <summary>The version a plugin's own was made on: the newest earlier one of its masters, else the first.</summary>
    private int BaseOf(List<int> plugins, int i)
    {
        var masters = _index.Plugins[plugins[i]].MasterIndexes;
        for (var j = i - 1; j > 0; j--)
            if (masters.Contains(plugins[j])) return j;
        return 0;
    }

    /// <summary>plugins: who has a version, in load order. same: whether a part has the same value in two versions. Gives every
    /// change by a mod, and the parts where the last version takes back another mod's change without a change of its own.</summary>
    private (List<Change> Changes, HashSet<int> Hidden) Judge(List<int> plugins, int parts, Func<int, int, int, bool> same)
    {
        var changes = new List<Change>();
        var hidden = new HashSet<int>();
        var last = plugins.Count - 1;
        for (var part = 0; part < parts; part++)
        {
            var author = 0;
            while (author < last && !same(part, author, last)) author++;
            var lost = false;
            for (var i = 1; i <= last; i++)
            {
                if (_land.IsGame(plugins[i]) || same(part, i, BaseOf(plugins, i))) continue;
                var used = same(part, i, last);
                changes.Add(new Change(i, part, used, plugins[used ? i : author > i ? author : last]));
                lost |= !used;
            }
            if (lost && !_land.IsGame(plugins[last]) && same(part, last, BaseOf(plugins, last))) hidden.Add(part);
        }
        return (changes, hidden);
    }

    /// <summary>What the first plugin with a version here did, when it is a mod. Added: the record is its own, or its owner no
    /// longer has it. Moved: the owner has it somewhere else. Changed: the owner's version could not be read.</summary>
    private string First(ulong key, int first, bool unread) =>
        XfixLoadOrder.PluginOf(key) is var owner && owner == first ? "added" : unread || !_index.Plugins[owner].Checked ? "changed" : _index.Has(owner, key) ? "moved" : "added";

    private PlaceRow Row(int plugin) => new() { Plugin = _index.Plugins[plugin].Name, Mod = _index.Plugins[plugin].Mod is var m && m.StartsWith('<') ? "" : m };

    private static string ResultOf(int used, int lost, bool hides) =>
        lost > 0 ? used > 0 ? PlaceRow.Partly : PlaceRow.Lost : used > 0 ? PlaceRow.Used : hides ? PlaceRow.Hides : PlaceRow.Same;

    // ------------------------------------------------------------ land

    private static readonly string[] LandParts = ["ground shape", "ground colour", "ground textures"];
    private static readonly string[][] LandFields = [[], ["VCLR"], ["BTXT", "ATXT", "VTXT"]];

    private void Ground(PlaceAnswer a, PlaceFind.CellPlace cell)
    {
        var kind = new PlaceKind { Kind = "land", Title = "Land" };
        a.Kinds.Add(kind);
        var world = _land.LandWorld(cell.World);
        if (world != cell.World) a.Notes.Add($"{_find.WorldName(cell.World)} uses the ground of {_find.WorldName(world)}, so the land here is from there.");
        var all = _land.At(world, cell.X, cell.Y);
        if (all.Count == 0) { kind.Say = "No plugin has ground for this cell."; return; }
        var plugins = all.Select(g => g.Plugin).ToList();
        var versions = all.Select(g => _fields.Read(g.Link)).ToList();
        var (changes, hidden) = Judge(plugins, LandParts.Length, (part, i, j) => part == 0 ? PlaceLand.Same(all[i].Heights, all[j].Heights)
            : versions[i] is { } x && versions[j] is { } y && LandFields[part].All(f => _fields.SameField(x, y, f)));

        for (var i = 0; i < all.Count; i++)
        {
            if (_land.IsGame(plugins[i])) continue;
            var row = Row(plugins[i]);
            kind.Rows.Add(row);
            if (i == 0)
            {
                var stays = PlaceLand.Same(all[0].Heights, all[^1].Heights);
                var made = First(_index.Own(plugins[0], all[0].Link.Head.FormId), plugins[0], versions[0] == null) == "added";
                var did = made ? "Made this ground" : "Has this ground from a plugin that is not compared here";
                row.Items = [new PlaceItem("ground", null, made ? "added" : "changed", stays, stays ? null : _index.Plugins[plugins[^1]].Name)];
                row.Result = stays ? PlaceRow.Used : PlaceRow.Lost;
                row.Say = stays ? $"{did}." : $"{did}, but its shape is lost: {Who(plugins[^1])} is used.";
            }
            else
            {
                var mine = changes.Where(c => c.Version == i).ToList();
                row.Items = [.. mine.Select(c => new PlaceItem(LandParts[c.Part], null, "changed", c.Used, c.Used ? null : _index.Plugins[c.By].Name))];
                row.Result = ResultOf(mine.Count(c => c.Used), mine.Count(c => !c.Used), i == all.Count - 1 && hidden.Count > 0);
                row.Say = row.Result == PlaceRow.Hides ? $"Changes no ground itself, but loads last with older {string.Join(" and ", hidden.Order().Select(p => LandParts[p]))} over another mod's."
                    : mine.Count == 0 ? Copy
                    : string.Join(" ", mine.Select(c => $"{Capital(LandParts[c.Part])}{Moved(c)}: " + (c.Used ? "used." : $"lost, {Who(c.By)} is used.")));
                string Moved(Change c) => c.Part == 0 && all[i].Heights is { } h && all[BaseOf(plugins, i)].Heights is { } was && PlaceLand.Apart(h, was) is var d
                    ? $" ({N(d.Points)} of 1,089 points moved, up to {Metres(d.Most)})" : "";
            }
            row.ItemCount = row.Items.Count;
        }

        // a mod that deletes the ground: nothing loaded before it is drawn
        var deleters = _land.DeletedBy(world, cell.X, cell.Y).Where(p => !_land.IsGame(p)).ToList();
        foreach (var p in deleters)
        {
            var row = Row(p);
            var ours = p > plugins[^1];
            row.Items = [new PlaceItem("ground", null, "deleted", ours, ours ? null : _index.Plugins[plugins[^1]].Name)];
            (row.Result, row.Say, row.ItemCount) = (ours ? PlaceRow.Used : PlaceRow.Lost, ours ? "Deletes the ground here." : $"Deletes the ground here: lost, {Who(plugins[^1])} is used.", 1);
            kind.Rows.Insert(plugins.Count(x => x < p && !_land.IsGame(x)) + deleters.IndexOf(p), row);
        }
        if (deleters.Count > 0 && deleters[^1] > plugins[^1])
        {
            foreach (var row in kind.Rows.Where(r => r.Result is PlaceRow.Used or PlaceRow.Partly && r.Items[0].What != "deleted"))
                (row.Result, row.Say, row.Items) = (PlaceRow.Lost, $"Lost: {Who(deleters[^1])} deletes the ground here.",
                    [.. row.Items.Select(i => i with { Used = false, By = _index.Plugins[deleters[^1]].Name })]);
            kind.Say = $"{Who(deleters[^1])} loads last and deletes the ground here.";
            return;
        }

        // the ground that is drawn, in words
        if (PlaceLand.Drawn(all) is not { } used)
        {
            kind.Say = all.All(g => g.Heights == null) ? "No plugin has a ground shape for this cell."
                : $"{Who(plugins[^1])} loads last here, and its ground has no heights in it. Concord cannot say what shape you see.";
            return;
        }
        var author = PlaceLand.Author(all, used);
        var losers = changes.Where(c => c.Part == 0 && !c.Used).Select(c => plugins[c.Version]).ToList();
        if (!_land.IsGame(plugins[0]) && !PlaceLand.Same(all[0].Heights, used.Heights)) losers.Insert(0, plugins[0]);
        kind.Say = !_land.IsGame(author.Plugin)
            ? $"{Who(author.Plugin)} shapes the ground here." + (Who(used.Plugin) != Who(author.Plugin) ? $" {Who(used.Plugin)} loads last and holds the same shape." : "")
            : losers.Count == 0 ? "The ground has the game's own shape." : $"The ground has the game's own shape, because {Who(used.Plugin)} loads last and holds it.";
        var lost = losers.Select(Who).Distinct().ToList();
        kind.Say += lost.Count switch
        {
            0 => "",
            1 => $" {lost[0]} had another shape; it is lost.",
            _ => $" {N(lost.Count)} others had another shape; theirs is lost: {(lost.Count > 4 ? $"{string.Join(", ", lost.Take(3))} and {N(lost.Count - 3)} more" : List(lost))}.",
        };

        Edges(a, world, cell);
        foreach (var p in losers.Distinct())
        {
            if (all.First(g => g.Plugin == p).Heights is not { } h) continue;
            var open = _land.NewTears(h, world, cell.X, cell.Y);
            var row = Row(p);
            a.Swaps.Add(new PlaceSwap(row.Plugin, row.Mod, open == 0, open, $"With the shape of {Who(p)}, " +
                (open == 0 ? "no edge would open further." : $"{Count(open, "edge", "edges")} would no longer meet the next cell.") +
                " Textures, navmesh and the objects on the ground were not compared for this."));
        }
    }

    private void Edges(PlaceAnswer a, ulong world, PlaceFind.CellPlace cell)
    {
        foreach (var (side, points, most, inGame, hereBy, thereBy) in _land.Tears(world, cell.X, cell.Y))
        {
            var (name, dx, dy) = PlaceLand.Sides[side];
            var (x, y) = (cell.X + dx, cell.Y + dy);
            string here = Who(hereBy.Plugin), there = Who(thereBy.Plugin);
            a.Tears.Add(new PlaceTear(name, x, y, points, (int)MathF.Round(most), inGame, here, there,
                $"The {name} edge does not meet cell {x}, {y}: up to {Metres(most)} apart at {points} of 33 points. " +
                (inGame ? "The game's own files have this gap too." : here == there ? $"{Capital(here)} shapes both sides." : $"{Capital(here)} shapes this side, {there} the other.")));
        }
    }

    // ------------------------------------------------------------ objects and navmeshes

    private sealed record Chain(ulong Key, List<ClashLink> Links);

    /// <summary>Everything a mod has a version of that stands here in some plugin, with all versions of it that are here, in a
    /// cell next to it, or kept with the world.</summary>
    private (List<Chain> Objects, List<Chain> Lights, List<Chain> Navmeshes) Inhabitants(IReadOnlyList<PlaceFind.CellPlace> here, PlaceFind.CellPlace cell)
    {
        var found = new Dictionary<ulong, SortedDictionary<int, ClashLink>>();
        void Take(int plugin, ulong key, ClashHead head, bool isNew)
        {
            if (key == XfixLoadOrder.None || head.Sig == Land) return;
            if (!found.TryGetValue(key, out var l))
            {
                if (!isNew) return;
                found[key] = l = [];
            }
            l.TryAdd(plugin, new ClashLink(plugin, head));
        }
        void TakeCell(PlaceFind.CellPlace c, bool isNew)
        {
            foreach (var v in c.Versions)
                foreach (var h in _index.Kids(v.Plugin, v.Cell)) Take(v.Plugin, _index.Own(v.Plugin, h.FormId), h, isNew);
        }
        foreach (var c in here) TakeCell(c, true);
        if (cell.HasGrid)
        {
            var far = _index.Far().ToList();
            foreach (var (plugin, key, world, r) in far)
                if (world == cell.World && r.X == cell.X && r.Y == cell.Y) Take(plugin, key, r.Head, true);
            foreach (var (plugin, key, _, r) in far) Take(plugin, key, r.Head, false);
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    if (dx != 0 || dy != 0)
                        foreach (var c in _find.OnGrid(cell.World, cell.X + dx, cell.Y + dy)) TakeCell(c, false);
        }
        var chains = found.Where(e => e.Value.Keys.Any(p => !_land.IsGame(p))).OrderBy(e => e.Key).Select(e => new Chain(e.Key, [.. e.Value.Values])).ToList();
        var kinds = chains.ToLookup(c => c.Links[^1].Head.Sig == Navm ? 2 : c.Links[^1].Head.Sig == Refr && _index.Find(BaseOf(c)) is { } l && l.Head.Sig == Ligh ? 1 : 0);
        return ([.. kinds[0]], [.. kinds[1]], [.. kinds[2]]);
    }

    /// <summary>What the object is placed from, by the last version that says it (a deleted one may not).</summary>
    private ulong BaseOf(Chain c)
    {
        for (var i = c.Links.Count - 1; i >= 0; i--)
            if (_index.Read(c.Links[i])?.Sub(BaseName) is { Length: 4 } n && _index.Resolve(c.Links[i].Plugin, BitConverter.ToUInt32(n.Span)) is var key && key != XfixLoadOrder.None) return key;
        return XfixLoadOrder.None;
    }

    private const int StatePart = 0, ObjectPart = 1, SpotPart = 2, OtherPart = 3;

    /// <summary>One plugin's change to one record. Names come later, only for the ones shown.</summary>
    private readonly record struct Doing(string What, Chain Of, bool Used, int By);

    private sealed class Deeds
    {
        public List<Doing> All { get; } = [];
        /// <summary>Records where this plugin loads last with older data over another mod's change.</summary>
        public int Hides { get; set; }
    }

    /// <summary>What every plugin does to these records, by plugin.</summary>
    private SortedDictionary<int, Deeds> Doings(List<Chain> chains)
    {
        var by = new SortedDictionary<int, Deeds>();
        Deeds Of(int plugin) => by.TryGetValue(plugin, out var x) ? x : by[plugin] = new Deeds();
        foreach (var chain in chains)
        {
            // a version that cannot be read is named in NotChecked
            var versions = chain.Links.Select(_fields.Read).OfType<ClashVersion>().ToList();
            if (versions.Count == 0) continue;
            var plugins = versions.Select(v => v.Plugin).ToList();
            var others = versions.SelectMany(v => v.Fields.Keys).Distinct().Where(f => f is not ("NAME" or "DATA" or "XSCL") && !ClashFields.IsEditorData(versions[0].Type, f)).ToList();
            bool Same(int part, int i, int j) => part switch
            {
                StatePart => versions[i].State == versions[j].State,
                // a deleted record can have lost its fields: that is no change of its own
                _ when ((versions[i].State | versions[j].State) & EspRecord.FlagDeleted) != 0 => true,
                ObjectPart => _fields.SameField(versions[i], versions[j], "NAME"),
                SpotPart => _fields.SameField(versions[i], versions[j], "DATA") && _fields.SameField(versions[i], versions[j], "XSCL"),
                _ => others.All(f => _fields.SameField(versions[i], versions[j], f)),
            };
            var (changes, hidden) = Judge(plugins, OtherPart + 1, Same);
            var last = versions.Count - 1;
            // who took it out of the game: the first of the versions that agree with the last on that
            var gone = versions[last].State == 0 ? -1 : last;
            while (gone > 0 && versions[gone - 1].State != 0) gone--;

            foreach (var p in plugins) if (!_land.IsGame(p)) Of(p);
            if (!_land.IsGame(plugins[0])) Of(plugins[0]).All.Add(new Doing(First(chain.Key, plugins[0], chain.Links.Any(l => l.Plugin == XfixLoadOrder.PluginOf(chain.Key))), chain, gone <= 0, plugins[Math.Max(gone, 0)]));
            foreach (var g in changes.GroupBy(c => c.Version))
            {
                var state = versions[g.Key].State;
                // out of the game in both: where it stood does not matter. Else a lost part is the one to name.
                var told = state != 0 && state == versions[last].State ? g.Where(c => c.Part == StatePart).DefaultIfEmpty(g.First() with { Used = true }).ToList()
                    : g.Any(c => !c.Used) ? g.Where(c => !c.Used).ToList() : g.ToList();
                var what = told.Min(c => c.Part) switch
                {
                    StatePart => (state & EspRecord.FlagDeleted) != 0 ? "deleted" : state != 0 ? "switched off" : "switched on",
                    ObjectPart => "replaced",
                    SpotPart => "moved",
                    _ => "changed",
                };
                var lost = told.Where(c => !c.Used).Select(c => c.By).DefaultIfEmpty(gone > g.Key && state == 0 ? plugins[gone] : -1).First();
                Of(plugins[g.Key]).All.Add(new Doing(what, chain, lost < 0, lost < 0 ? plugins[g.Key] : lost));
            }
            if (hidden.Count > 0) Of(plugins[last]).Hides++;
        }
        return by;
    }

    private static readonly string[] Whats = ["added", "deleted", "switched off", "switched on", "replaced", "moved", "changed"];

    private static string Counts(IEnumerable<Doing> doings) =>
        string.Join(", ", doings.GroupBy(d => d.What).OrderBy(g => Array.IndexOf(Whats, g.Key)).Select(g => $"{N(g.Count())} {g.Key}"));

    private PlaceItem Item(Doing d)
    {
        var sig = d.Of.Links[^1].Head.Sig;
        var name = sig == Navm ? "navmesh" : BaseOf(d.Of) is var key && key != XfixLoadOrder.None ? _index.Name(key) ?? _index.Id(key) : sig == Achr ? "person" : "object";
        return new PlaceItem(name, _index.Id(d.Of.Key), d.What, d.Used, d.Used ? null : _index.Plugins[d.By].Name);
    }

    /// <summary>one, many: how the records are counted; what: what the mods change here.</summary>
    private PlaceKind Records(string kind, string title, List<Chain> chains, string one, string many, string what)
    {
        var k = new PlaceKind { Kind = kind, Title = title };
        var losses = 0;
        foreach (var (plugin, deeds) in Doings(chains))
        {
            var row = Row(plugin);
            var (used, lost) = (deeds.All.Where(d => d.Used).ToList(), deeds.All.Where(d => !d.Used).ToList());
            losses += lost.Count;
            row.Result = ResultOf(used.Count, lost.Count, deeds.Hides > 0);
            row.ItemCount = deeds.All.Count;
            row.Items = [.. lost.Concat(used).Take(ItemsShown).Select(Item)];
            var say = new List<string>();
            if (used.Count > 0) say.Add($"In the game: {Counts(used)}.");
            if (lost.Count > 0) say.Add($"Lost: {Counts(lost)}; {AreUsed(lost.Select(d => d.By))}.");
            if (deeds.Hides > 0) say.Add($"Loads last with older data for {Count(deeds.Hides, one, many)} another mod changed.");
            row.Say = say.Count > 0 ? string.Join(" ", say) : Copy;
            k.Rows.Add(row);
        }
        var changing = k.Rows.Count(r => r.Result != PlaceRow.Same);
        k.Say = changing == 0 ? $"No mod changes {what} here."
            : $"{Count(changing, "plugin changes", "plugins change")} {what} here. {(losses == 0 ? "Nothing is lost." : $"{Count(losses, "change is", "changes are")} lost.")}";
        return k;
    }

    // ------------------------------------------------------------ light and weather

    private const string ThisCell = "this cell";

    /// <summary>The cell's own settings, the records it takes its light and weather from, and the lamps placed in it.</summary>
    private PlaceKind LightAndWeather(PlaceFind.CellPlace cell, List<Chain> lights)
    {
        var rows = new SortedDictionary<int, (List<PlaceItem> Items, bool Hides)>();
        void Put(int plugin, PlaceItem? item, bool hides = false)
        {
            if (!rows.TryGetValue(plugin, out var r)) r = ([], false);
            if (item != null && !r.Items.Contains(item)) r.Items.Add(item);
            rows[plugin] = (r.Items, r.Hides || hides);
        }
        // copies: a plugin that only holds a copy gets a row too
        void Settings(IEnumerable<ClashLink> links, string name, string? id, Func<string, bool> wanted, bool copies)
        {
            var versions = links.Select(_fields.Read).OfType<ClashVersion>().ToList();
            if (versions.Count == 0) return;
            var plugins = versions.Select(v => v.Plugin).ToList();
            var type = versions[0].Type;
            var fields = versions.SelectMany(v => v.Fields.Keys).Distinct().Where(f => !ClashFields.IsEditorData(type, f) && wanted(f)).ToList();
            var (changes, hidden) = Judge(plugins, fields.Count, (part, i, j) => _fields.SameField(versions[i], versions[j], fields[part]));
            if (copies)
            {
                foreach (var p in plugins) if (!_land.IsGame(p)) Put(p, null);
                if (!_land.IsGame(plugins[0])) Put(plugins[0], new PlaceItem(name, id, First(cell.Key, plugins[0], false), true));
            }
            foreach (var c in changes)
                Put(plugins[c.Version], new PlaceItem(name, id, type == "CELL" && fields[c.Part] == "XCLC" ? "hidden ground squares" : ClashFields.Label(type, fields[c.Part]).ToLowerInvariant(),
                    c.Used, c.Used ? null : _index.Plugins[c.By].Name));
            if (hidden.Count > 0) Put(plugins[^1], null, hides: true);
        }

        Settings(cell.Versions.Select(v => new ClashLink(v.Plugin, v.Cell.Head)), ThisCell, null, _ => true, true);
        var last = cell.Versions[^1];
        if (_fields.Read(new ClashLink(last.Plugin, last.Cell.Head)) is { } now)
            foreach (var (field, what) in new[] { ("XCLR", "region"), ("LTMP", "light template"), ("XCIM", "image space") })
                foreach (var item in now[field])
                    if (item.Data.Length == 4 && _index.Resolve(now.Plugin, BitConverter.ToUInt32(item.Data)) is var key && key != XfixLoadOrder.None)
                        Settings(_index.All(key), $"{what} {_index.Name(key)}".Trim(), _index.Id(key), _ => true, false);
        if (cell.World != XfixLoadOrder.None)
            Settings(_index.All(cell.World), $"world {_find.WorldName(cell.World)}", _index.Id(cell.World), f => f == "CNAM", false);
        foreach (var (plugin, deeds) in Doings(lights))
        {
            Put(plugin, null, deeds.Hides > 0);
            foreach (var d in deeds.All) Put(plugin, Item(d));
        }

        var k = new PlaceKind { Kind = "light", Title = "Light and weather" };
        foreach (var (plugin, (items, hides)) in rows)
        {
            var row = Row(plugin);
            var (used, lost) = (items.Count(i => i.Used), items.Count(i => !i.Used));
            row.Result = ResultOf(used, lost, hides);
            row.ItemCount = items.Count;
            row.Items = [.. items.OrderBy(i => i.Used).Take(ItemsShown)];
            var say = new List<string>();
            if (used > 0) say.Add($"{Count(used, "change is", "changes are")} in the game.");
            if (lost > 0) say.Add($"{Count(lost, "change is", "changes are")} lost.");
            if (hides) say.Add("Loads last with older settings over another mod's change.");
            row.Say = say.Count > 0 ? string.Join(" ", say) : Copy;
            k.Rows.Add(row);
        }
        var changing = k.Rows.Count(r => r.Result != PlaceRow.Same);
        k.Say = changing == 0 ? "No mod changes the light, the weather or the cell's settings here."
            : $"{Count(changing, "plugin changes", "plugins change")} the light, the weather or the cell's settings here." +
              (!_land.IsGame(last.Plugin) ? $" The cell's own settings come from {Who(last.Plugin)}, which loads last." : "");
        return k;
    }

    // ------------------------------------------------------------ the whole list

    /// <summary>Counts over every cell with ground: how many shapes are lost, and how often one could be put back alone without a
    /// new gap at an edge.</summary>
    public PlaceSurvey Survey(Action<string>? progress = null)
    {
        var sw = Stopwatch.StartNew();
        var s = new PlaceSurvey();
        foreach (var world in _find.Cells.Where(c => c.HasGrid).GroupBy(c => c.World))
        {
            if (_land.LandWorld(world.Key) != world.Key) continue;
            var column = int.MinValue;
            foreach (var (x, y) in world.Select(c => (c.X, c.Y)).Distinct().OrderBy(c => c.X).ThenBy(c => c.Y))
            {
                if (x != column)
                {
                    column = x;
                    _land.ForgetBefore(world.Key, x - 1);
                    _index.Forget();
                }
                var all = _land.At(world.Key, x, y);
                if (PlaceLand.Drawn(all) is not { } used) continue;
                s.Cells++;
                if (all.Any(g => !_land.IsGame(g.Plugin))) s.TouchedByMods++;
                if (!_land.IsGame(PlaceLand.Author(all, used).Plugin)) s.ShapedByMods++;
                foreach (var t in _land.Tears(world.Key, x, y))
                {
                    if (t.Side > 1) continue; // the south and west edges are the next cells' north and east
                    if (t.InGame) { s.GapsInTheGame++; continue; }
                    s.Gaps++;
                    s.Widest.Add(new PlaceSurvey.Gap(_find.WorldName(world.Key), x, y, PlaceLand.Sides[t.Side].Name, t.Points, (int)t.Most, Who(t.Here.Plugin), Who(t.There.Plugin)));
                }
                var plugins = all.Select(g => g.Plugin).ToList();
                var lost = Judge(plugins, 1, (_, i, j) => PlaceLand.Same(all[i].Heights, all[j].Heights)).Changes.Where(c => !c.Used).Select(c => all[c.Version].Heights).OfType<float[]>().Distinct().ToList();
                if (lost.Count == 0) continue;
                s.CellsWithALostShape++;
                s.LostShapes += lost.Count;
                s.WouldFit += lost.Count(h => _land.NewTears(h, world.Key, x, y) == 0);
            }
            progress?.Invoke($"{_find.WorldName(world.Key)}: so far {N(s.Cells)} cells, {N(s.LostShapes)} lost shapes, {N(s.WouldFit)} would fit");
        }
        s.Widest = [.. s.Widest.OrderByDescending(g => g.Units).Take(50)];
        s.Seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
        return s;
    }
}

/// <summary>state\place-survey.json (concord place --survey). A gap is one edge, counted once.</summary>
public sealed class PlaceSurvey
{
    public sealed record Gap(string World, int X, int Y, string Side, int Points, int Units, string Here, string There);

    public int Cells { get; set; }
    public int TouchedByMods { get; set; }
    public int ShapedByMods { get; set; }
    public int Gaps { get; set; }
    public int GapsInTheGame { get; set; }
    public int CellsWithALostShape { get; set; }
    public int LostShapes { get; set; }
    /// <summary>Lost shapes that open no new gap when put back alone. Textures, navmesh and objects were not compared.</summary>
    public int WouldFit { get; set; }
    public List<Gap> Widest { get; set; } = [];
    public double Seconds { get; set; }
}
