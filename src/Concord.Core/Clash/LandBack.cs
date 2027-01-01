using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>"Put lost land back": in every outdoor cell the last plugin's whole ground is used, also when that plugin only
/// holds an old copy of it. This finds the cells where a mod's own ground is lost that way, asks where two mods both changed it
/// on purpose, leaves out what would not meet the cells next to it, and builds one patch with exactly these ground records.
/// A change counts as on purpose when it differs from the version the plugin was made on (the newest one among its own
/// masters), never because it differs from the ground in the game.</summary>
public sealed partial class LandBack
{
    private const int Shape = 0, Colour = 1, Textures = 2;
    private static readonly string[] Parts = ["shape", "colour", "textures"];
    /// <summary>Two steps of a colour, or this much of a texture, is what a tool's rounding does.</summary>
    private const int SameColour = 2;
    private const float SameOpacity = 0.01f;
    /// <summary>Half a metre: things of another mod would hang in the air or sink in when the ground moves that far.</summary>
    private const float Moves = 35f;
    private const int Quarter = 17 * 17, Whole = PlaceLand.Side * PlaceLand.Side;

    private static readonly uint Land = S("LAND"), Vhgt = S("VHGT"), Vnml = S("VNML"), Vclr = S("VCLR"), Btxt = S("BTXT"), Atxt = S("ATXT"),
        Vtxt = S("VTXT"), Data = S("DATA"), Name = S("NAME"), Refr = S("REFR"), Achr = S("ACHR"), Obnd = S("OBND"), Xscl = S("XSCL"),
        Gnam = S("GNAM"), Modl = S("MODL"), Xclc = S("XCLC"), Xclw = S("XCLW");
    /// <summary>What stands on the ground with all of its width: a tree or a plant has only its foot there.</summary>
    private static readonly uint[] Wide = [S("STAT"), S("FURN"), S("CONT"), S("DOOR")];
    /// <summary>By the folder or the name of the model file: a crock, a rocking chair, a tree house and a plantation are none.</summary>
    [GeneratedRegex(@"(?:^|[\\/])(?:rocks?|mountains?|cliffs?|boulders?|trees?|plants?)[\\/]|(?:(?<!c)rock(?!ing)|mountain|cliff|boulder|(?<!s)tree(?!house)|plant(?!er|ation|pot))[^\\/]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Natural();

    private static uint S(string s) => EspRecords.Sig(s);

    private readonly PlaceIndex _index;
    private readonly PlaceFind _find;
    private readonly PlaceLand _land;
    private readonly bool[] _made;
    private readonly HashSet<int>?[] _knows;
    /// <summary>The four edges of the ground used now, for every cell.</summary>
    private readonly Dictionary<(ulong World, int X, int Y), float[][]> _rims = [];
    private readonly Dictionary<(ulong World, int X, int Y), Spot> _spots = [];
    /// <summary>Cells where Concord cannot tell which ground the game uses, or where its own other patch changes the heights.</summary>
    private readonly HashSet<(ulong World, int X, int Y)> _blind = [];
    private readonly Dictionary<ulong, bool> _textures = [], _grassy = [];
    private readonly Dictionary<ulong, (bool Wide, bool Rock, float[] Box)> _boxes = [];
    private readonly Dictionary<int, int[]> _kin = [];
    private readonly List<LandBackCell> _cells = [];
    private ILookup<(ulong, int, int), (int Plugin, ulong Key, ClashHead Head)>? _far;
    private int _looked, _builtOn;

    private LandBack(PlaceIndex index)
    {
        _index = index;
        _find = new PlaceFind(index);
        _land = new PlaceLand(index, _find);
        _made = [.. index.Plugins.Select(p => XfixCommon.MakesGround(p.Name) || XfixCommon.IsPortPatch(p.Name) || Merged(p.Name))];
        _knows = new HashSet<int>?[index.Plugins.Count];
    }

    /// <summary>What a program builds from the whole list says nothing about the ground its maker wanted.</summary>
    private static bool Merged(string plugin) =>
        plugin.StartsWith("Bashed Patch", StringComparison.OrdinalIgnoreCase) || plugin.StartsWith("Smashed Patch", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- one cell

    /// <summary>One texture over a quarter of the cell, and how strongly it shows at each of its 17 x 17 points.</summary>
    internal sealed record Layer(int Quarter, int Number, ulong Texture, float[] Opacity);

    /// <summary>What a plugin's record says about the ground, FormIDs as load order keys.</summary>
    internal sealed class Ground
    {
        public float[]? Heights;
        public byte[]? Normals;
        /// <summary>Null: no colours, which the game draws as white.</summary>
        public byte[]? Colours;
        public readonly ulong[] Base = [0, 0, 0, 0];
        public List<Layer> Layers = [];
        /// <summary>Why this record cannot be copied; null when it can.</summary>
        public string? Odd;
    }

    /// <summary>One plugin's version. Class: per part, the first version with the same value.</summary>
    private sealed record Version(int Plugin, ClashLink Link, float[]? Heights, int[] Class);

    /// <summary>One ground to choose. Want: per part the class; Plugins: whose choice it is.</summary>
    private sealed class Choice
    {
        public required int[] Want;
        public List<int> Plugins = [];
        public string Id = "";
        /// <summary>Whose things would hang in the air or sink in, and how many.</summary>
        public List<string> Things = [];
        public int ThingCount;
        /// <summary>Whose things grass would grow through, and how many.</summary>
        public List<string> Grown = [];
        public int GrownCount;
        /// <summary>What the shape's own mod changed in the cell record and what the game does not use: water, holes.</summary>
        public List<string> Without = [];
    }

    /// <summary>A cell with ground to put back.</summary>
    private sealed class Spot
    {
        public required PlaceFind.CellPlace Cell;
        public required ulong Land;
        public required List<Version> All;
        public required LandBackCell Out;
        /// <summary>The plugin whose own change a class is, per part and class.</summary>
        public readonly Dictionary<(int Part, int Class), int> By = [];
        public List<Choice> Choices = [];
        /// <summary>The one that goes into the patch.</summary>
        public Choice? Taken;
        public int[] Now => All[^1].Class;
        public (ulong World, int X, int Y) Place => (Cell.World, Cell.X, Cell.Y);
        public float[]? Heights(Choice c) => c.Want[Shape] == Now[Shape] ? null : All[c.Want[Shape]].Heights;
        public int Author(int part, int cls) => By.TryGetValue((part, cls), out var by) ? by : All[cls].Plugin;
    }

    /// <summary>The mod a plugin comes from.</summary>
    private string Who(int plugin)
    {
        var p = _index.Plugins[plugin];
        return _land.IsGame(plugin) ? "the game" : p.Mod.Length == 0 || p.Mod.StartsWith('<') ? p.Name : p.Mod;
    }

    /// <summary>The mod a plugin comes from; with the plugin's name where another plugin of the same mod has a say in the cell.</summary>
    private string Called(Spot s, int plugin) =>
        !_land.IsGame(plugin) && s.By.Values.Append(s.All[^1].Plugin).Any(p => p != plugin && Who(p) == Who(plugin)) ? $"{Who(plugin)} ({_index.Plugins[plugin].Name})" : Who(plugin);

    /// <summary>The later plugin needs the earlier one, over any number of steps: its maker had the other's ground in front of
    /// them.</summary>
    private bool Needs(int later, int earlier)
    {
        if (_knows[later] is not { } all)
        {
            all = [];
            var open = new Stack<int>([later]);
            while (open.Count > 0)
                foreach (var m in _index.Plugins[open.Pop()].MasterIndexes)
                    if (m >= 0 && all.Add(m)) open.Push(m);
            _knows[later] = all;
        }
        return later > earlier && all.Contains(earlier);
    }

    /// <summary>It needs the earlier one, or both are in one mod.</summary>
    private bool Knows(int later, int earlier) => later > earlier && (Needs(later, earlier) || Who(later) == Who(earlier));

    private bool Related(int a, int b) => a == b || Knows(a, b) || Knows(b, a);

    /// <summary>The version a plugin's own was made on: the newest earlier one of the plugins it needs, else the first.</summary>
    private int BaseOf(List<Version> all, int i)
    {
        for (var j = i - 1; j > 0; j--)
            if (Needs(all[i].Plugin, all[j].Plugin)) return j;
        return 0;
    }

    /// <summary>A texture's key as the plugin names it; None when no plugin of the list has it.</summary>
    private ulong Texture(int plugin, uint raw)
    {
        var key = _index.Own(plugin, raw);
        if (key == XfixLoadOrder.None) return key;
        if (!_textures.TryGetValue(key, out var there)) _textures[key] = there = _index.Find(key) != null;
        return there ? key : XfixLoadOrder.None;
    }

    private static Ground Take(EspRecord r, Func<uint, ulong> texture)
    {
        var g = new Ground();
        Layer? open = null;
        foreach (var (sig, data) in r.Subs())
        {
            var d = data.Span;
            if (XfixPatchWriter.FidsOf(Land, sig, d) == null) g.Odd ??= $"it holds something Concord does not know ({EspRecords.SigName(sig)})";
            else if (sig == Vhgt) g.Heights = PlaceLand.Heights(d);
            else if (sig == Vnml) g.Normals = d.ToArray();
            else if (sig == Vclr)
            {
                if (d.Length == Whole * 3) g.Colours = d.ToArray();
                else g.Odd ??= "its colours are not complete";
            }
            else if (sig == Btxt || sig == Atxt)
            {
                open = null;
                var raw = BinaryPrimitives.ReadUInt32LittleEndian(d);
                var key = raw == 0 ? 0 : texture(raw);
                if (key == XfixLoadOrder.None) g.Odd ??= "it uses a ground texture that is not in your list";
                if (d[4] > 3) g.Odd ??= "one of its texture layers is damaged";
                else if (sig == Btxt) g.Base[d[4]] = key;
                else g.Layers.Add(open = new Layer(d[4], BinaryPrimitives.ReadInt16LittleEndian(d[6..]), key, new float[Quarter]));
            }
            else if (sig == Vtxt && open != null)
                for (var i = 0; i + 8 <= d.Length; i += 8)
                    if (BinaryPrimitives.ReadUInt16LittleEndian(d[i..]) is < Quarter and var at) open.Opacity[at] = BinaryPrimitives.ReadSingleLittleEndian(d[(i + 4)..]);
        }
        // a layer that shows nowhere is not seen; the others lie over each other by their number
        g.Layers = [.. g.Layers.Where(l => l.Opacity.Any(o => o > SameOpacity)).OrderBy(l => l.Quarter).ThenBy(l => l.Number)];
        return g;
    }

    private static bool Same(int part, Ground a, Ground b)
    {
        switch (part)
        {
            case Shape: return PlaceLand.Same(a.Heights, b.Heights);
            case Colour:
                if (a.Colours == null && b.Colours == null) return true;
                for (var i = 0; i < Whole * 3; i++)
                    if (Math.Abs((a.Colours?[i] ?? 255) - (b.Colours?[i] ?? 255)) > SameColour) return false;
                return true;
            default:
                if (!a.Base.SequenceEqual(b.Base) || a.Layers.Count != b.Layers.Count) return false;
                for (var i = 0; i < a.Layers.Count; i++)
                {
                    var (x, y) = (a.Layers[i], b.Layers[i]);
                    if (x.Quarter != y.Quarter || x.Texture != y.Texture) return false;
                    for (var k = 0; k < Quarter; k++)
                        if (MathF.Abs(x.Opacity[k] - y.Opacity[k]) > SameOpacity) return false;
                }
                return true;
        }
    }

    /// <summary>The value of a part as text that stays the same in another load order.</summary>
    private string Print(int part, Ground g)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Numbers(float[] f) => hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(f));
        void Texture(ulong key) => hash.AppendData(Encoding.UTF8.GetBytes(key is 0 or XfixLoadOrder.None ? "-" : _index.Id(key)));
        if (part == Shape) Numbers(g.Heights ?? []);
        if (part == Colour) hash.AppendData(g.Colours ?? []);
        if (part == Textures)
        {
            foreach (var b in g.Base) Texture(b);
            foreach (var l in g.Layers) { Numbers([l.Quarter]); Texture(l.Texture); Numbers(l.Opacity); }
        }
        return Convert.ToHexString(hash.GetHashAndReset().AsSpan(0, 8));
    }

    /// <summary>Every outdoor cell with ground, world by world and column by column.</summary>
    private void Scan(Action<string>? say)
    {
        foreach (var world in _find.Cells.Where(c => c.HasGrid).GroupBy(c => c.World))
        {
            if (_land.LandWorld(world.Key) != world.Key) continue;   // it shows its parent's ground
            var column = int.MinValue;
            foreach (var (x, y) in world.Select(c => (c.X, c.Y)).Distinct().OrderBy(p => p.X).ThenBy(p => p.Y))
            {
                if (x != column)
                {
                    _land.ForgetBefore(world.Key, x - 1);
                    _index.Forget();
                    column = x;
                }
                Look(world.Key, x, y);
            }
        }
        say?.Invoke($"{_looked:N0} cells with ground looked at, a mod's ground is lost in {_spots.Count:N0}");
    }

    /// <summary>One square of a world: does a mod's own ground get lost there, and to whom?</summary>
    private void Look(ulong world, int x, int y)
    {
        var there = _land.At(world, x, y);
        var all = there.Where(g => !_made[g.Plugin]).ToList();
        var used = all.Select(g => g.Heights).LastOrDefault(h => h != null);
        if (used != null)
            _rims[(world, x, y)] = [.. Enumerable.Range(0, 4).Select(s => Enumerable.Range(0, PlaceLand.Side).Select(i => PlaceLand.Edge(used, s, i)).ToArray())];
        if (all.Count == 0) return;
        _looked++;
        var places = _find.OnGrid(world, x, y);
        if (places.Count > 1 || all[^1].Heights == null || there.Any(g => XfixCommon.IsPortPatch(_index.Plugins[g.Plugin].Name) && g.Heights != null && !PlaceLand.Same(g.Heights, used)))
            _blind.Add((world, x, y));
        var gone = places.SelectMany(c => c.Versions).Where(v => !_made[v.Plugin] && _index.Kids(v.Plugin, v.Cell).Any(h => h.Sig == Land && h.Deleted)).ToList();
        if (gone.Count > 0) _blind.Add((world, x, y));
        if (all.All(g => _land.IsGame(g.Plugin))) return;

        var cell = places[^1];
        var card = new LandBackCell { Id = _index.Id(cell.Key), Name = _find.Called(cell), World = _find.WorldName(world), X = x, Y = y };
        void Leave(string why)
        {
            (card.State, card.Say, card.Why) = (LandBackCell.Left, "Not compared.", why);
            _cells.Add(card);
            _blind.Add((world, x, y));
        }

        if (gone.Count > 0) { Leave($"{Who(gone[^1].Plugin)} takes the ground of this cell out."); return; }
        if (all.Count < 2) return;
        var keys = all.Select(g => _index.Own(g.Plugin, g.Link.Head.FormId)).Distinct().ToList();
        if (places.Count > 1 || keys.Count > 1)
        {
            Leave("Two mods each made this cell anew. The game uses one of them, and Concord cannot tell which.");
            return;
        }
        if (all.Select(g => g.Plugin).Distinct().Count() < all.Count) { Leave("One plugin has two grounds for this cell."); return; }

        var grounds = new List<Ground>();
        var versions = new List<Version>();
        foreach (var g in all)
        {
            if (_index.Read(g.Link) is not { } r) { Leave($"The ground of {Who(g.Plugin)} could not be read."); return; }
            var mine = Take(r, raw => Texture(g.Plugin, raw));
            grounds.Add(mine);
            // what is the same as one of a class is in that class: a copy of a copy, each rounded a little, is no change
            int ClassOf(int part) => grounds.FindIndex(o => Same(part, o, mine)) is var at && at < versions.Count ? versions[at].Class[part] : at;
            versions.Add(new Version(g.Plugin, g.Link, mine.Heights, [ClassOf(Shape), ClassOf(Colour), ClassOf(Textures)]));
        }
        var other = there.FirstOrDefault(g => XfixCommon.IsPortPatch(_index.Plugins[g.Plugin].Name));
        Judge(new Spot { Cell = cell, Land = keys[0], All = versions, Out = card }, grounds,
            other == null ? null : $"{_index.Plugins[other.Plugin].Name}, another patch by Concord, holds the ground of this cell.");
    }

    private void Judge(Spot s, List<Ground> grounds, string? taken)
    {
        var (all, now, last, card) = (s.All, s.Now, s.All.Count - 1, s.Out);
        var voices = new List<int>[3];
        var (contested, doubted) = (new bool[3], new bool[3]);
        var builtOn = false;
        var whole = (int[])now.Clone();   // everything that is not contested, together
        var undone = new List<string>();
        for (var part = 0; part < 3; part++)
        {
            int Class(int i) => all[i].Class[part];
            var own = Enumerable.Range(1, last).Where(i => !_land.IsGame(all[i].Plugin) && Class(i) != Class(BaseOf(all, i))).ToList();
            bool Mod(int i) => !_land.IsGame(all[i].Plugin);
            // a later mod that had this ground in front of it and has another one: replaced on purpose. Two plugins of one mod that
            // do not need each other say nothing about that
            bool Replaced(int i) => Enumerable.Range(i + 1, last - i).Any(j => Mod(j) && Class(j) != Class(i) &&
                Needs(all[j].Plugin, all[i].Plugin) &&
                (own.Contains(j) || _index.Plugins[all[j].Plugin].MasterIndexes.Contains(all[i].Plugin)));
            // only the ground of an earlier mod once more, and what another mod made of that one is used now
            bool Repeats(int i) => Enumerable.Range(1, i - 1).Any(e => Mod(e) && Class(e) == Class(i) && Knows(all[i].Plugin, all[e].Plugin) &&
                own.Any(j => Class(j) == now[part] && Class(j) != Class(i) && Needs(all[j].Plugin, all[e].Plugin) && !Needs(all[i].Plugin, all[j].Plugin)));
            var heads = own.Where(i => !Replaced(i) && !Repeats(i)).ToList();
            builtOn |= own.Any(i => !heads.Contains(i) && Class(i) != now[part]);
            voices[part] = heads;
            foreach (var i in heads) s.By.TryAdd((part, Class(i)), all[i].Plugin);
            var classes = heads.Select(Class).Distinct().ToList();
            if (classes.Count == 1)
            {
                // the ground from before the one used now, brought by a mod that had both: meant that way, or only an old copy
                var users = classes[0] != now[part] ? own.Where(i => Class(i) == now[part]).ToList() : [];
                bool Knew(int user, int i) => !Mod(i) || Needs(all[user].Plugin, all[i].Plugin);
                var before = Enumerable.Range(0, heads[0]).FirstOrDefault(i => Class(i) == classes[0] && users.Any(u => Knew(u, i)), -1);
                if (before < 0) whole[part] = classes[0];
                else
                {
                    doubted[part] = true;
                    var three = new[] { heads[^1], before, users.First(u => Knew(u, before)) }.Select(i => all[i].Plugin).ToList();
                    s.By.TryAdd((part, now[part]), three[2]);
                    // two plugins of one mod are told apart
                    var names = three.Select(p => Mod(before) && three.Any(q => q != p && Who(q) == Who(p)) ? $"{Who(p)} ({_index.Plugins[p].Name})" : Called(s, p)).ToList();
                    undone.Add($"{names[0]} has the {Parts[part]} of {names[1]} here, and the ground used now has the {Parts[part]} of {names[2]}. Concord cannot tell if that was on purpose.");
                }
            }
            else if (classes.Count > 1) contested[part] = true;
            else if (own.Count == 0 && Enumerable.Range(1, last).LastOrDefault(i => _land.IsGame(all[i].Plugin)) is > 0 and var g && Class(g) != Class(0))
            {
                // the game's own later files changed it, and no mod did on purpose
                whole[part] = Class(g);
                s.By.TryAdd((part, Class(g)), all[g].Plugin);
            }
        }
        if (!contested.Contains(true) && !doubted.Contains(true) && whole.SequenceEqual(now))
        {
            if (builtOn) _builtOn++;
            return;
        }

        for (var part = 0; part < 3; part++) Lost(s, part, voices[part], whole[part]);
        _cells.Add(card);
        void Leave(string why) => (card.State, card.Say, card.Why) = (LandBackCell.Left, "Cannot be put back.", why);
        if (taken != null) { Leave(taken); return; }

        // what there is to choose from
        void Offer(int[] want, int plugin)
        {
            if (want.SequenceEqual(now)) return;
            if (s.Choices.FirstOrDefault(c => c.Want.SequenceEqual(want)) is not { } same) s.Choices.Add(same = new Choice { Want = want });
            if (!same.Plugins.Contains(plugin)) same.Plugins.Add(plugin);
        }
        var makers = voices.SelectMany(v => v).Select(i => all[i].Plugin).Distinct().OrderDescending().ToList();
        var others = !contested.Contains(true) && !doubted.Contains(true);
        if (!others)
            foreach (var plugin in makers)
            {
                bool Brings(int part) => voices[part].Any(i => all[i].Plugin == plugin && all[i].Class[part] != now[part]);
                int[] Want(bool all3)
                {
                    var want = (int[])whole.Clone();
                    for (var part = 0; part < 3; part++)
                        if ((all3 || !doubted[part]) && voices[part].LastOrDefault(i => all[i].Plugin == plugin, -1) is >= 0 and var mine) want[part] = all[mine].Class[part];
                    return want;
                }
                var asked = Enumerable.Range(0, 3).Any(p => contested[p] && voices[p].Any(i => all[i].Plugin == plugin));
                // what is in doubt is a choice of its own for a mod that brings something else too
                if (asked || Enumerable.Range(0, 3).Any(p => !doubted[p] && Brings(p))) Offer(Want(false), plugin);
                if (Enumerable.Range(0, 3).Any(p => doubted[p] && Brings(p))) Offer(Want(true), plugin);
                // the question is not about its ground, which is the one used now: what the others lost goes under their names
                others |= !asked && !Enumerable.Range(0, 3).Any(Brings);
            }
        if (others)
            for (var part = 2; part >= 0; part--)
                if (whole[part] != now[part]) Offer(whole, s.Author(part, whole[part]));
        foreach (var c in s.Choices)
        {
            c.Id = _index.Plugins[c.Plugins[0]].Name;
            // the second choice of a plugin says what it takes
            if (s.Choices.Any(o => o != c && o.Id == c.Id)) c.Id += $" ({Words([.. Enumerable.Range(0, 3).Where(p => c.Want[p] != now[p]).Select(p => Parts[p])])})";
            var odd = Sources(s, c.Want).Append(-1).First(i => i < 0 || grounds[i].Odd != null || grounds[i].Heights == null);
            if (odd >= 0)
            {
                Leave($"The ground of {Who(all[odd].Plugin)} cannot be copied: {grounds[odd].Odd ?? "it has no shape"}.");
                return;
            }
            if (s.Heights(c) != null && all[now[Shape]].Heights == null) { Leave($"The ground of {Who(all[last].Plugin)} has no shape, so there is nothing to compare."); return; }
            Standing(s, c, grounds);
            Leaves(s, c);
        }

        // without a question only when no change of a mod that knew nothing of the others is touched
        var why = new List<string>();
        if (contested.Contains(true))
        {
            var fought = Enumerable.Range(0, 3).Where(p => contested[p]).ToList();
            why.Add($"{Words([.. fought.SelectMany(p => voices[p]).Select(i => Called(s, all[i].Plugin)).Distinct()])} each changed the {Words([.. fought.Select(p => Parts[p])])} " +
                    "here on purpose, and only one can be used.");
        }
        else
        {
            if (makers.Any(a => makers.Any(b => !Related(a, b))))
                why.Add($"{Words([.. makers.Select(Who).Distinct()])} each changed another part of this ground. Together they may not look as either mod meant it.");
            if (s.Choices[0] is { ThingCount: > 0 } one)
                why.Add($"The ground would move by half a metre or more under {Count(one.ThingCount, "thing", "things")} that {Words(one.Things)} placed on the ground used now.");
            if (s.Choices[0] is { GrownCount: > 0 } grown)
                why.Add($"Grass would grow through {Count(grown.GrownCount, "thing", "things")} that {Words(grown.Grown)} placed.");
            if (s.Choices[0] is { Without.Count: > 0 } alone)
                why.Add($"{Called(s, s.Author(Shape, alone.Want[Shape]))} also changed {Words(alone.Without)} here, and that does not come back with the ground.");
        }
        why.AddRange(undone);
        card.State = why.Count > 0 ? LandBackCell.Ask : LandBackCell.Back;
        card.Why = why.Count > 0 ? string.Join(" ", why) : null;
        card.Options = [.. s.Choices.Select(c => new LandBackOption { Id = c.Id, Mods = [.. c.Plugins.Select(Who).Distinct()], Say = Describe(s, c) }),
            new LandBackOption { Id = LandBackChoices.Keep, Say = Stays(s, [.. contested.Zip(doubted, (a, b) => a || b)]) }];
        // whose grounds there are to choose from, and what they are like: an answer counts while this stays the same
        var prints = Enumerable.Range(0, 3).SelectMany(p => voices[p].Select(i => (Part: p, Class: all[i].Class[p])).Append((Part: p, Class: whole[p])).Append((Part: p, Class: now[p]))).Distinct()
            .Select(v => $"{v.Part}:{(s.By.TryGetValue((v.Part, v.Class), out var by) ? _index.Plugins[by].Name.ToLowerInvariant() : "-")}:{Print(v.Part, grounds[v.Class])}")
            .Concat(s.Choices.Select(c => $"things:{c.Id.ToLowerInvariant()}:{c.ThingCount}:{string.Join(",", c.Things.Order(StringComparer.Ordinal))}"))
            .Concat(s.Choices.Where(c => c.GrownCount > 0).Select(c => $"grass:{c.Id.ToLowerInvariant()}:{c.GrownCount}:{string.Join(",", c.Grown.Order(StringComparer.Ordinal))}"))
            .Concat(s.Choices.Where(c => c.Without.Count > 0).Select(c => $"without:{c.Id.ToLowerInvariant()}:{string.Join(",", c.Without)}"))
            .Append("now:" + string.Join(",", Enumerable.Range(0, 3).Select(p => Print(p, grounds[now[p]]))));
        card.Print = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", prints.Order(StringComparer.Ordinal)))).AsSpan(0, 8)).ToLowerInvariant();
        _spots[s.Place] = s;
    }

    /// <summary>Whose version of a part is not in the game, and what is there instead.</summary>
    private void Lost(Spot s, int part, List<int> voices, int whole)
    {
        var (all, now) = (s.All, s.Now[part]);
        var lost = voices.Where(i => all[i].Class[part] != now).Select(i => (all[i].Plugin, Class: all[i].Class[part])).Reverse().ToList();
        if (lost.Count == 0 && whole != now) lost.Add((s.Author(part, whole), whole));
        if (lost.Count == 0) return;
        var p = new LandBackPart
        {
            Part = "ground " + Parts[part], Lost = [.. lost.Select(l => Who(l.Plugin)).Distinct()], TakenBy = Who(all[^1].Plugin),
            Now = Who(s.Author(part, now)), OnPurpose = s.By.TryGetValue((part, now), out var by) && !_land.IsGame(by),
        };
        var moved = part == Shape && all[now].Heights is { } a && all[lost[0].Class].Heights is { } b && PlaceLand.Apart(a, b) is var d
            ? $" ({d.Points.ToString("N0", CultureInfo.InvariantCulture)} of 1,089 points, up to {Metres(d.Most)})" : "";
        var it = part == Textures ? "them" : "it";
        var (taker, used) = (Called(s, all[^1].Plugin), Called(s, s.Author(part, now)));
        p.Say = $"The {p.Part} of {Words([.. lost.Select(l => Called(s, l.Plugin)).Distinct()])} {(part == Textures ? "are" : "is")} lost{moved}. " + (!p.OnPurpose
            ? $"{taker} loads later with an older copy and changed nothing there itself."
            : used == taker ? $"{taker} loads later and changed {it} on purpose." : $"{used} changed {it} on purpose, and {taker}, which loads last, has the same.");
        s.Out.Parts.Add(p);
    }

    private string Describe(Spot s, Choice c)
    {
        var from = Enumerable.Range(0, 3).Where(p => c.Want[p] != s.Now[p]).GroupBy(p => Called(s, s.Author(p, c.Want[p])))
            .Select(g => $"the {Words([.. g.Select(p => Parts[p])])} of {g.Key}").ToList();
        // another mod's own change that stays is named, so that the player sees what they get
        var stays = Enumerable.Range(0, 3).Where(p => c.Want[p] == s.Now[p] && s.By.TryGetValue((p, s.Now[p]), out var by) && !_land.IsGame(by)).GroupBy(p => Called(s, s.By[(p, s.Now[p])]))
            .Select(g => $"the {Words([.. g.Select(p => Parts[p])])} of {g.Key}").ToList();
        var rest = stays.Count > 0 ? $". What stays: {Words(stays)}" : c.Want.Where((w, p) => w == s.Now[p]).Any() ? ", the rest stays as it is" : "";
        var things = c.ThingCount > 0 ? $" {Count(c.ThingCount, "thing", "things")} of {Words(c.Things)} may then hang in the air or stick in the ground." : "";
        if (c.GrownCount > 0) things += $" Grass may then grow through {Count(c.GrownCount, "thing", "things")} of {Words(c.Grown)}.";
        if (c.Without.Count > 0) things += $" What does not come with it: {Words(c.Without)}.";
        return $"Use {Words(from)}{rest}.{things}";
    }

    private string Stays(Spot s, bool[] contested)
    {
        var of = Enumerable.Range(0, 3).Where(p => contested[p] && s.By.ContainsKey((p, s.Now[p]))).GroupBy(p => Called(s, s.By[(p, s.Now[p])]))
            .Select(g => $"the {Words([.. g.Select(p => Parts[p])])} of {g.Key}").ToList();
        return $"Leave the ground as it is now{(of.Count > 0 ? ": " + Words(of) : "")}.";
    }

    /// <summary>The versions the record is put together from: those of the textures, the shape and the colours. A part that stays
    /// comes from the ground used now, the others from one that has everything wanted where there is one.</summary>
    private static List<int> Sources(Spot s, int[] want)
    {
        var one = s.All.FindLastIndex(v => v.Class.SequenceEqual(want));
        // the version whose own change it is: its light on the slopes was made with the shape
        int From(int part) => want[part] == s.Now[part] ? s.All.Count - 1 : one >= 0 ? one : s.All.FindIndex(v => v.Plugin == s.Author(part, want[part]) && v.Class[part] == want[part]);
        return [From(Textures), From(Shape), From(Colour)];
    }

    // ---------------------------------------------------------------- what stands there

    /// <summary>Things that a mod placed or moved without knowing the mod whose ground this is, where the ground would move
    /// under them or grass would grow through them.</summary>
    private void Standing(Spot s, Choice c, List<Ground> grounds)
    {
        var (then, now) = (s.Heights(c), s.All[s.Now[Shape]].Heights);
        if (now == null) then = null;
        var painted = c.Want[Textures] != s.Now[Textures];
        if (then == null && !painted) return;
        int shaper = s.Author(Shape, c.Want[Shape]), painter = s.Author(Textures, c.Want[Textures]);
        _far ??= _index.Far().Where(f => f.Ref.Sig == Refr || f.Ref.Sig == Achr)
            .ToLookup(f => (f.World, f.Ref.X, f.Ref.Y), f => (f.Plugin, f.Key, f.Ref.Head));
        var things = new Dictionary<ulong, List<ClashLink>>();
        void Add(int plugin, ulong key, ClashHead h)
        {
            if (_made[plugin]) return;
            if (!things.TryGetValue(key, out var list)) things[key] = list = [];
            list.Add(new ClashLink(plugin, h));
        }
        foreach (var v in s.Cell.Versions)
            foreach (var h in _index.Kids(v.Plugin, v.Cell))
                if (h.Sig == Refr || h.Sig == Achr) Add(v.Plugin, _index.Own(v.Plugin, h.FormId), h);
        foreach (var (plugin, key, head) in _far[s.Place]) Add(plugin, key, head);
        List<string> moved = [], grown = [];
        foreach (var (key, links) in things)
        {
            links.Sort((a, b) => a.Plugin.CompareTo(b.Plugin));
            if (links[^1].Head.Deleted || links[^1].Head.InitiallyDisabled) continue;
            var here = new Lazy<Thing?>(() => ThingOf(links[^1]));
            if (then != null && PlacedBy(key, links, here, shaper) is { } one &&
                Under(s, here.Value!).Any(p => MathF.Abs(Height(then, p.X, p.Y) - Height(now!, p.X, p.Y)) >= Moves) && !Elsewhere(key, links[^1].Plugin)) moved.Add(Who(one));
            if (painted && PlacedBy(key, links, here, painter) is { } other && here.Value! is { Wide: true, Rock: false } &&
                Under(s, here.Value).Any(p => Grass(grounds[c.Want[Textures]], p.X, p.Y) - Grass(grounds[s.Now[Textures]], p.X, p.Y) >= 0.5f) && !Elsewhere(key, links[^1].Plugin)) grown.Add(Who(other));
        }
        (c.ThingCount, c.Things) = (moved.Count, Most(moved));
        (c.GrownCount, c.Grown) = (grown.Count, Most(grown));
        static List<string> Most(List<string> owners) => [.. owners.GroupBy(o => o).OrderByDescending(g => g.Count()).Select(g => g.Key)];
    }

    /// <summary>A plugin after the last one that has the thing in this cell has it in another cell: it does not stand here.</summary>
    private bool Elsewhere(ulong key, int last) => Enumerable.Range(last + 1, _made.Length - last - 1).Any(p => !_made[p] && _index.Has(p, key));

    /// <summary>Where a thing stands and how far it reaches around that spot: least and most to the east, least and most to
    /// the north, at its size. No box: only the spot counts. Rock: grass around it, or hidden inside it, is as it should be.</summary>
    private sealed record Thing(float X, float Y, float Z, float Turn, bool Wide, bool Rock, float[] Box);

    /// <summary>The mod that put a thing where it is without knowing the ground's maker; null when that one had it there, or
    /// nobody but the game did.</summary>
    private int? PlacedBy(ulong key, List<ClashLink> links, Lazy<Thing?> here, int maker)
    {
        // nobody but the game and the ground's own maker has it
        if (links.All(l => _land.IsGame(l.Plugin) || Related(l.Plugin, maker)) || here.Value is not { } at) return null;
        bool Here(ClashLink l) => ThingOf(l) is { } p && MathF.Abs(p.X - at.X) < 1 && MathF.Abs(p.Y - at.Y) < 1 && MathF.Abs(p.Z - at.Z) < 1;
        var placed = links.First(Here).Plugin;
        if (!_land.IsGame(placed) && !Related(placed, maker)) return placed;
        // the maker, or a plugin that belongs to it, took it away or moved it, and a later mod has it at the old place again
        var last = links[^1].Plugin;
        if (_land.IsGame(last) || Related(last, maker)) return null;
        var knew = Kin(maker).LastOrDefault(p => _index.Has(p, key), -1);
        if (knew < 0) return null;
        // no version of that plugin here: it stands in another cell there
        var own = links.FindLastIndex(l => l.Plugin == knew);
        return own >= 0 && !links[own].Head.Deleted && !links[own].Head.InitiallyDisabled && Here(links[own]) ? null : last;
    }

    /// <summary>A plugin and those that belong to it, in load order.</summary>
    private int[] Kin(int maker) => _kin.TryGetValue(maker, out var kin) ? kin
        : _kin[maker] = [.. Enumerable.Range(0, _made.Length).Where(p => !_made[p] && !_land.IsGame(p) && Related(p, maker))];

    private Thing? ThingOf(ClashLink l)
    {
        if (_index.Read(l) is not { } r || r.Sub(Data) is not { Length: >= 12 } d) return null;
        var of = r.Sub(Name) is { Length: 4 } n ? _index.Resolve(l.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(n.Span)) : XfixLoadOrder.None;
        // the game's own markers are not seen
        if (of != XfixLoadOrder.None && XfixLoadOrder.ObjectOf(of) < 0x800) return null;
        float At(int i) => BinaryPrimitives.ReadSingleLittleEndian(d.Span[(i * 4)..]);
        if (!float.IsFinite(At(0)) || !float.IsFinite(At(1)) || !float.IsFinite(At(2))) return null;
        var (wide, rock, box) = of != XfixLoadOrder.None && r.Sig == Refr ? BoxOf(of) : (false, false, []);
        var size = r.Sub(Xscl) is { Length: >= 4 } x && BinaryPrimitives.ReadSingleLittleEndian(x.Span) is > 0 and < float.PositiveInfinity and var by ? by : 1;
        return new Thing(At(0), At(1), At(2), d.Length >= 24 && float.IsFinite(At(5)) ? At(5) : 0, wide, rock, [.. box.Select(b => b * size)]);
    }

    /// <summary>Is a thing one that stands with all of its width on the ground, is it a rock or a tree, and how wide is it?</summary>
    private (bool Wide, bool Rock, float[] Box) BoxOf(ulong key)
    {
        if (_boxes.TryGetValue(key, out var box)) return box;
        box = (false, false, []);
        if (_index.Find(key) is { } l && Wide.Contains(l.Head.Sig) && _index.Read(l) is { } r)
        {
            box.Wide = true;
            box.Rock = r.Sub(Modl) is { } m && Natural().IsMatch(Encoding.Latin1.GetString(m.Span));
            if (r.Sub(Obnd) is { Length: >= 12 } b)
                box.Box = [.. new[] { 0, 6, 2, 8 }.Select(i => (float)BinaryPrimitives.ReadInt16LittleEndian(b.Span[i..]))];
        }
        return _boxes[key] = box;
    }

    /// <summary>The spots of this cell a thing stands on, counted from the south-west corner.</summary>
    private static IEnumerable<(float X, float Y)> Under(Spot s, Thing t)
    {
        var (x, y) = (t.X - s.Cell.X * 4096f, t.Y - s.Cell.Y * 4096f);
        var spots = new List<(float X, float Y)> { (x, y) };
        if (t.Box is [var west, var east, var south, var north] && east > west && north > south)
        {
            var (sin, cos) = MathF.SinCos(t.Turn);
            int across = Math.Clamp((int)MathF.Ceiling((east - west) / 128), 1, 64), along = Math.Clamp((int)MathF.Ceiling((north - south) / 128), 1, 64);
            for (var i = 0; i <= across; i++)
                for (var j = 0; j <= along; j++)
                {
                    var (a, b) = (west + (east - west) * i / across, south + (north - south) * j / along);
                    spots.Add((x + a * cos + b * sin, y - a * sin + b * cos));
                }
        }
        return spots.Where(p => p.X >= 0 && p.Y >= 0 && p.X <= 4096 && p.Y <= 4096);
    }

    /// <summary>How much of the ground at a spot has a texture the game grows grass on, 0 to 1.</summary>
    private float Grass(Ground g, float x, float y)
    {
        int column = Math.Clamp((int)MathF.Round(x / 128), 0, 32), row = Math.Clamp((int)MathF.Round(y / 128), 0, 32);
        int east = column > 16 ? 1 : 0, north = row > 16 ? 1 : 0, quarter = north * 2 + east, at = (row - north * 16) * 17 + column - east * 16;
        var grass = Grows(g.Base[quarter]) ? 1f : 0f;
        foreach (var l in g.Layers.Where(l => l.Quarter == quarter)) grass = grass * (1 - l.Opacity[at]) + (Grows(l.Texture) ? l.Opacity[at] : 0);
        return grass;

        bool Grows(ulong texture)
        {
            if (texture is 0 or XfixLoadOrder.None) return false;
            if (!_grassy.TryGetValue(texture, out var grows))
                _grassy[texture] = grows = _index.Find(texture) is { } l && _index.Read(l) is { } r && r.Sub(Gnam) != null;
            return grows;
        }
    }

    /// <summary>The shape's own mod gave the cell another water height or cut holes into its ground, and the cell record the
    /// game uses has them differently: the patch copies the ground, not that.</summary>
    private void Leaves(Spot s, Choice c)
    {
        if (s.Heights(c) == null) return;
        var shaper = s.Author(Shape, c.Want[Shape]);
        var cells = s.Cell.Versions.Where(v => !_made[v.Plugin] || XfixCommon.IsPortPatch(_index.Plugins[v.Plugin].Name)).ToList();
        var mine = cells.FindIndex(v => v.Plugin == shaper);
        if (mine < 0 || Of(cells[mine]) is not { } own || Of(cells[^1]) is not { } used) return;
        var before = cells.Take(mine).LastOrDefault(v => _land.IsGame(v.Plugin) || Needs(shaper, v.Plugin)) is { } b ? Of(b) : null;
        if (MathF.Abs(own.Water - used.Water) >= 1 && own.Water != before?.Water) c.Without.Add("the height of the water");
        if (own.Holes != used.Holes && own.Holes != before?.Holes) c.Without.Add("the holes in the ground");

        // no height of its own: the one of the world, written as nothing or as a number beyond any
        (float Water, int Holes)? Of(PlaceFind.At v)
        {
            if (_index.Read(new ClashLink(v.Plugin, v.Cell.Head)) is not { } r) return null;
            var water = r.Sub(Xclw) is { Length: >= 4 } w ? BinaryPrimitives.ReadSingleLittleEndian(w.Span) : float.MaxValue;
            return (MathF.Abs(water) < 1e9f ? water : float.MaxValue, r.Sub(Xclc) is { Length: >= 9 } g ? g.Span[8] & 15 : 0);
        }
    }

    /// <summary>The ground's height at a spot counted from the cell's south-west corner.</summary>
    private static float Height(float[] h, float x, float y)
    {
        var (c, r) = (Math.Clamp(x / 128f, 0, PlaceLand.Side - 1.001f), Math.Clamp(y / 128f, 0, PlaceLand.Side - 1.001f));
        var (i, j) = ((int)c, (int)r);
        var (u, v) = (c - i, r - j);
        float At(int row, int col) => h[row * PlaceLand.Side + col];
        return (At(j, i) * (1 - u) + At(j, i + 1) * u) * (1 - v) + (At(j + 1, i) * (1 - u) + At(j + 1, i + 1) * u) * v;
    }

    // ---------------------------------------------------------------- words

    private static string Metres(float units) => (units / 70f).ToString("0.0", CultureInfo.InvariantCulture) + " m";

    private static string Words(List<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        > 4 => $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more",
        _ => string.Join(", ", names.SkipLast(1)) + " and " + names[^1],
    };

    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n.ToString("N0", CultureInfo.InvariantCulture)} {many}";
}
