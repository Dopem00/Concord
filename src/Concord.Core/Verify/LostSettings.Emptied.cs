using System.Buffers.Binary;
using System.Globalization;
using Concord.Core.Formats;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

public static partial class LostSettings
{
    private sealed partial class Run
    {
        /// <summary>A setting the winning version leaves empty. Filler = the last earlier version that fills it, Emptier = the version
        /// after that one, FilledBy = every plugin that fills it. Alias -1 = the record's own script. Fixer = an earlier bug fix that had taken it out (-1 =
        /// none), Swapped = the winner fills other settings of the script that the filler does not.</summary>
        private sealed record Lost(Rec Winner, Rec Filler, Rec Emptier, string Script, int Alias, VmadProperty Was, HashSet<int> FilledBy, VmadData Now, int Fixer, bool Swapped);

        /// <summary>A lost setting that counts: where the script uses it, whether the script first asks if it is there.</summary>
        private sealed record Kept(Lost L, string Where, bool Asked)
        {
            /// <summary>Why it was most likely emptied on purpose: 1 = a bug fix is back, 2 = other settings took its place, 0 = not.</summary>
            public int Reason => L.Fixer >= 0 ? 1 : L.Swapped && Asked ? 2 : 0;
        }

        /// <summary>Something a mod's record has and the later patch's copy lacks.</summary>
        private sealed record Lacks(Rec Patch, int Of, List<Part> Parts);

        private readonly record struct Part(string Kind, ulong Key, string Text);

        private void CheckEmptiedAndOld()
        {
            var lost = new List<Lost>();
            var lacks = new List<Lacks>();
            Parallel.ForEach(_groups.Where(g => g.End - g.Start > 1), Three, g =>
            {
                var w = _recs[g.End - 1];
                if (w.Has(IsDeleted) || Official(w.Plugin)) return;
                try
                {
                    var bodies = new EspRecord?[g.End - g.Start];
                    var older = Enumerable.Range(g.Start, g.End - g.Start - 1).Where(i => Copied(w.Plugin, _recs[i].Plugin)).ToList();
                    if (!w.Has(HasScripts) && older.Count == 0) return;
                    bodies[^1] = Record(w);
                    if (w.Has(HasScripts) && Emptied(g, bodies) is { Count: > 0 } found) lock (lost) lost.AddRange(found);
                    if (older.Count > 0) foreach (var l in Missing(g, bodies, older)) lock (lacks) lacks.Add(l);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                {
                    lock (_lock) _notChecked.Add($"{_lo.HouseCarlId(w.Key)}: {e.Message}");
                }
            });
             var old = OldRows(lacks);
            EmptiedRows(lost, old);
        }

        private EspRecord? Body((int Start, int End) g, EspRecord?[] bodies, int i) => bodies[i - g.Start] ??= Record(_recs[i]);

        // ---- 1. emptied ----

        private List<Lost> Emptied((int Start, int End) g, EspRecord?[] bodies)
        {
            var w = _recs[g.End - 1];
            var found = new List<Lost>();
            if (!Enumerable.Range(g.Start, g.End - g.Start - 1).Any(i => _recs[i].Has(HasScripts)) || Scripts(bodies[^1]) is not { } now) return found;
            for (var i = g.End - 2; i >= g.Start; i--)
            {
                if (!_recs[i].Has(HasScripts) || Scripts(Body(g, bodies, i)) is not { } then) continue;
                foreach (var (alias, script) in All(then).ToList())
                {
                    if (script.Removed || At(now, alias, script.Name) is not { Removed: false } here) continue;
                    foreach (var was in script.Properties)
                    {
                        if (!Fills(_recs[i].Plugin, was) || !Empty(here.Property(was.Name))) continue;
                        if (found.FirstOrDefault(f => f.Alias == alias && f.Script.Equals(script.Name, StringComparison.OrdinalIgnoreCase) &&
                                f.Was.Name.Equals(was.Name, StringComparison.OrdinalIgnoreCase)) is { } seen) { seen.FilledBy.Add(_recs[i].Plugin); continue; }
                        // the next version that has the script without the setting; one without the script or not readable is not it
                        var cut = Enumerable.Range(i + 1, g.End - i - 1).First(j => j == g.End - 1 || _recs[j].Has(HasScripts) && Scripts(Body(g, bodies, j)) is { } d &&
                            At(d, alias, script.Name) is { Removed: false } s && Empty(s.Property(was.Name)));
                        found.Add(new Lost(w, _recs[i], _recs[cut], here.Name, alias, was, [_recs[i].Plugin], now, FixedBefore(g, bodies, i, alias, script.Name, was),
                            here.Properties.Any(p => Fills(w.Plugin, p) && !script.Properties.Any(q => q.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase) && Fills(_recs[i].Plugin, q)))));
                    }
                }
            }
            // the winner switched the object off: its script never runs
            found.RemoveAll(f => w.Has(IsOff) && !f.Filler.Has(IsOff));
            return found;
        }

        /// <summary>The bug fix patch before version i that had taken out the very value version i has, else -1: the filler then only
        /// carries an old copy, and the empty setting is the right one.</summary>
        private int FixedBefore((int Start, int End) g, EspRecord?[] bodies, int i, int alias, string script, VmadProperty was)
        {
            for (var b = i - 1; b > g.Start; b--)
            {
                if (!BugFixes(Name(_recs[b].Plugin)) || Setting(b) is not { } fix || !Empty(fix.Property(was.Name))) continue;
                for (var j = b - 1; j >= g.Start; j--)
                    if (Setting(j)?.Property(was.Name) is { } old && !Empty(old)) return Stated(_recs[j].Plugin, old) == Stated(_recs[i].Plugin, was) ? _recs[b].Plugin : -1;
            }
            return -1;

            VmadScript? Setting(int at) => _recs[at].Has(HasScripts) && Scripts(Body(g, bodies, at)) is { } d ? At(d, alias, script) is { Removed: false } s ? s : null : null;
            string Stated(int plugin, VmadProperty p) => p.Kind is 1 or 11
                ? $"{p.Kind} {string.Join(",", p.Objects.Select(o => $"{_lo.Resolve(plugin, o.Form)}/{o.Alias}"))}"
                : $"{p.Kind} {p.Count} {Convert.ToString(p.Value, CultureInfo.InvariantCulture)}";
        }

        private static IEnumerable<(int Alias, VmadScript Script)> All(VmadData d) =>
            d.Scripts.Select(s => (-1, s)).Concat(d.Aliases.SelectMany(a => a.Scripts.Select(s => ((int)a.Alias, s))));

        private static VmadScript? At(VmadData d, int alias, string script) =>
            All(d).FirstOrDefault(x => x.Alias == alias && x.Script.Name.Equals(script, StringComparison.OrdinalIgnoreCase)).Script;

        private bool Fills(int plugin, VmadProperty p) => p.Status != 3 && p.Kind switch
        {
            1 => _lo.Resolve(plugin, p.Objects[0].Form) != XfixLoadOrder.None,
            11 => p.Objects.Any(o => _lo.Resolve(plugin, o.Form) != XfixLoadOrder.None),
            2 => p.Value is string { Length: > 0 },
            _ => p.Kind < 11 || p.Count > 0,
        };

        /// <summary>No value at all. A number or a text that is written down is set, even when it is 0 or blank; so is a link to a
        /// plugin that is not loaded, which is another fault.</summary>
        private static bool Empty(VmadProperty? p) => p == null || p.Status == 3 || p.Kind switch
        {
            1 or 11 => p.Objects.All(o => o.Form == 0),
            _ => p.Kind > 11 && p.Count == 0,
        };

        /// <summary>The value the script starts with anyway: 0, no and blank unless it says otherwise.</summary>
        private static bool IsStart(VmadProperty was, PexValue? start) => was.Kind switch
        {
            2 => string.Equals(was.Value as string, start?.Value as string ?? "", StringComparison.OrdinalIgnoreCase),
            3 or 4 => Math.Abs(Number(was.Value) - Number(start?.Value)) < 0.0001,
            5 => Number(was.Value) != 0 == (Number(start?.Value) != 0),
            _ => false,
        };

        private static double Number(object? v) => v switch
        {
            null or string => 0,
            bool b => b ? 1 : 0,
            _ => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        };

        private void EmptiedRows(List<Lost> lost, HashSet<(int Patch, int Of)> old)
        {
            if (lost.Count == 0) return;
            if (_in.Scripts == null) { _notChecked.Add("emptied settings: the scripts could not be read"); return; }
            var bases = new Dictionary<ulong, VmadData?>();
            // what the script alone settles goes first: reading every script that names this one is the slow part
            lost = lost.Where(l => _use.Has(l.Script, l.Was.Name, out var start) && !IsStart(l.Was, start) && !(Placed(l.Winner.Sig) && FromBase(l)) && !Refuses(l)).ToList();
            _use.Warm(lost.Select(l => (l.Script, l.Was.Name)));
            var kept = new List<Kept>();
            foreach (var l in lost)
            {
                var by = _use.Readers(l.Script, l.Was.Name, out var start);
                if (by == null) continue;
                var stages = "";
                if (l.Winner.Sig == Qust && l.Now.Whole && l.Alias < 0)
                {
                    // a stage function that no stage runs any more needs nothing
                    var runs = l.Now.Fragments.Where(f => f.Script.Equals(l.Script, StringComparison.OrdinalIgnoreCase)).ToLookup(f => f.Function, f => f.Stage, StringComparer.OrdinalIgnoreCase);
                    by = by.Where(f => !f.StartsWith("Fragment_", StringComparison.OrdinalIgnoreCase) || runs.Contains(f)).ToList();
                    if (by.Count == 0) continue;
                    var at = by.SelectMany(f => runs[f]).Distinct().Order().ToList();
                    if (at.Count > 0) stages = $"used at quest stage {string.Join(", ", at.Take(6))}{(at.Count > 6 ? " and more" : "")}";
                }
                kept.Add(new Kept(l, stages.Length > 0 ? stages : by[0].Length == 0 ? "used by another script" : l.Was.Kind is 3 or 4 or 5 && start?.Value is { } own ? $"the script's own value is {Plain(l.Was.Kind, own)}" : "", _use.Asks(l.Script, l.Was.Name, by)));
            }
             Learn(kept.SelectMany(k => Around(k.L.Winner).Concat(k.L.Was.Objects.Select(o => _lo.Resolve(k.L.Filler.Plugin, o.Form)))));
            LearnElsewhere(kept.SelectMany(k => k.L.Was.Objects.Select(o => _lo.Resolve(k.L.Filler.Plugin, o.Form))));
            // a value that points to a record nobody has was as good as empty before
            kept.RemoveAll(k => k.L.Was.Kind is 1 or 11 && k.L.Was.Objects.Select(o => _lo.Resolve(k.L.Filler.Plugin, o.Form)).All(x => x == XfixLoadOrder.None || Nowhere(x)));
             foreach (var g in kept.GroupBy(k => (k.L.Winner.Key, Script: k.L.Script.ToLowerInvariant(), Filler: k.L.Filler.Plugin, Emptier: k.L.Emptier.Plugin, k.Reason)))
                _rows[LostSettings.Emptied].Add(EmptiedRow(g.ToList(), old));
            _rows[LostSettings.Emptied].Sort((a, b) => a.Look != b.Look ? b.Look.CompareTo(a.Look) : Rank(a) != Rank(b) ? Rank(a) - Rank(b) :
                string.Compare(a.Plugin + a.What, b.Plugin + b.What, StringComparison.OrdinalIgnoreCase));

            bool FromBase(Lost l)
            {
                if (Record(l.Winner)?.Sub(NameSig) is not { Length: 4 } n) return false;
                var key = _lo.Resolve(l.Winner.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(n.Span));
                if (!bases.TryGetValue(key, out var d)) bases[key] = d = key != XfixLoadOrder.None && Winner(key) is { } b ? Scripts(Record(b)) : null;
                return d != null && At(d, -1, l.Script)?.Property(l.Was.Name) is { } p && !Empty(p);
            }
            // the game takes only a thing that carries a script of the wanted type; another one was as good as empty before
            bool Refuses(Lost l)
            {
                if (l.Was.Kind != 1 || _use.TypeOf(l.Script, l.Was.Name) is not { } type) return false;
                var (form, alias) = (l.Was.Objects[0].Form, l.Was.Objects[0].Alias);
                if (Winner(_lo.Resolve(l.Filler.Plugin, form)) is not { } target) return false;
                if (target.Sig == Npc && (Same(type, "Actor") || Same(type, "ObjectReference"))) return true;
                if (!_use.IsScriptOfAMod(type) || Record(target) is not { } body) return false;
                var has = target.Has(HasScripts) ? Scripts(body) is { } d ? All(d).Where(x => x.Alias == alias && !x.Script.Removed).Select(x => x.Script.Name).ToList() : null : [];
                if (has == null) return false;
                if (Placed(target.Sig))
                {
                    if (body.Sub(NameSig) is not { Length: 4 } n || Winner(_lo.Resolve(target.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(n.Span))) is not { } b) return false;
                    if (b.Has(HasScripts))
                        if (Scripts(Record(b)) is { } from) has.AddRange(from.Scripts.Select(s => s.Name));
                        else return false;
                }
                return !has.Any(s => _use.MayBe(s, type));
            }
            // quests and lines first: that is what a player meets
            static int Rank(LostRow r) => r.What.StartsWith("quest", StringComparison.Ordinal) ? 0 : r.What.StartsWith("dialogue", StringComparison.Ordinal) ? 1 : 2;
        }

        private LostRow EmptiedRow(List<Kept> of, HashSet<(int Patch, int Of)> old)
        {
            var (w, filler, emptier) = (of[0].L.Winner, of[0].L.Filler, of[0].L.Emptier);
            var filledBy = of.SelectMany(x => x.L.FilledBy).ToHashSet();
            var (win, fill, cut) = (Name(w.Plugin), Name(filler.Plugin), Name(emptier.Plugin));
            var outdated = old.Contains((emptier.Plugin, filler.Plugin));
            var sameMod = Same(Mod(emptier.Plugin), Mod(filler.Plugin));
            var meant = of[0].Reason > 0 || BugFixes(cut) || Official(emptier.Plugin) ? "maybe"
                : !outdated && (sameMod || _lo.Plugins[emptier.Plugin].Masters.Any(filledBy.Contains)) ? "unknown" : "no";
            var roles = of.Select(x => x.L.Alias).Where(a => a >= 0).Distinct().Select(a => $"\"{AliasName(w, a)}\"").ToList();
            var what = What(w) + (roles.Count == 0 ? "" : roles.Count == 1 ? $", its role {roles[0]}"
                : $", its roles {string.Join(", ", roles.Take(4))}{(roles.Count > 4 ? $" and {roles.Count - 4} more" : "")}");
            var one = of.Count == 1;
            // numbers, yes or no and texts are never empty: the script then starts with its own value
            var plain = of.Count(x => x.L.Was.Kind is 2 or 3 or 4 or 5);
            var gone = plain == of.Count ? $"no longer sets {(one ? "it" : "them")}, so the script takes its own {(one ? "value" : "values")} instead"
                : plain > 0 ? "leaves them empty or at the script's own values" : $"leaves {(one ? "it" : "them")} empty";
            var effect = plain == of.Count ? $"this may work in another way than {fill} wants"
                : of.All(x => x.Asked) ? "the script leaves that part out, because it first asks whether the setting is there" : Effect(w.Sig);
            var say = $"{fill} fills {(one ? "a setting" : $"{of.Count} settings")} of the script {of[0].L.Script} here. {cut}, which loads later, {gone}" +
                (emptier.Plugin == w.Plugin ? ". " : $", and {win}, which the game uses, carries that on. ") +
                $"The script still uses {(one ? "it" : "them")}, so {effect}. " + meant switch
                {
                    "maybe" when of[0].L.Fixer >= 0 => $"That is right: {Name(of[0].L.Fixer)} took the setting out as a bug fix, and {fill} only brought it back from an older copy.",
                    "maybe" when of[0].Reason == 2 => $"{win} fills other settings of this script instead, so this is most likely on purpose.",
                    "maybe" => "A bug fix patch did this, most likely on purpose.",
                    "no" when outdated => $"{cut} is older than the {fill} you have now, so this is probably not intended.",
                    "no" => $"{cut} is not made to work with {fill}, so this is probably not intended.",
                    _ when LightId.Generated(cut) => "",
                    _ => sameMod ? "Both plugins belong to the same mod. It is not known whether its author meant this." : "It is not known whether the author meant this.",
                };
            // a winner with its own empty copy stays empty when only the first one is repaired
            var two = !Same(Mod(emptier.Plugin), Mod(w.Plugin));
            string todo;
            if (meant == "maybe") todo = "Nothing to do, unless this part of the game does not work for you.";
            else if (LightId.Generated(cut)) todo = $"A tool made {cut}. Run that tool again.";
            else if (LightId.Generated(win)) todo = $"A tool made {win}. Set {cut} right first, then run that tool again.";
            else if (outdated && MadeHere(emptier.Plugin) && Page(emptier.Plugin) == null) todo = $"{cut} was made on this PC before {fill} was updated. Make it again.";
            else if (Needs(w.Plugin, filler.Plugin) || _master[filler.Plugin] && !_master[w.Plugin])
                todo = $"Moving plugins does not help, because {win} always loads after {fill}. Look for a newer version of {Mod(emptier.Plugin)}{(two ? $" and of {Mod(w.Plugin)}" : "")}. " +
                       $"If there is none, tell {(two ? "their authors" : "its author")}, or make a small patch in xEdit (a free tool that edits plugins) that fills the setting again and loads after {win}.";
            else if (Enumerable.Range(filler.Plugin + 1, w.Plugin - filler.Plugin).Where(p => Needs(p, filler.Plugin)).Select(Name).FirstOrDefault() is { } held)
                todo = $"Best is a small patch in xEdit (a free tool that edits plugins) with both changes, loaded after both. Do not move {fill} behind {win}: {held} needs {fill} and must load after it.";
            else
                todo = $"Best is a small patch in xEdit (a free tool that edits plugins) with both changes, loaded after both. Loading {fill} directly after {win} also fills the setting again, " +
                       "but then it decides everything else the two plugins both change.";
            if (meant != "maybe" && w.Plugin != emptier.Plugin && todo.EndsWith((LightId.Generated(cut) ? "Run that tool again." : "Make it again."), StringComparison.Ordinal))
                todo += $" {win} has its own empty copy: look for a newer version of {Mod(w.Plugin)} too, or make a small patch in xEdit (a free tool that edits plugins) that loads after it.";
            // the game keeps the settings of a script in the save; the scripts of lines, packages, perks and effects are made anew each time, as far as is known
            if (meant == "unknown" && !LightId.Generated(cut)) todo = $"This may be on purpose: look on the page of {Mod(emptier.Plugin)} or ask its author first. " + todo;
            if (meant != "maybe" && !(w.Sig == Info || w.Sig == Pack || w.Sig == Perk || EspRecords.SigName(w.Sig) == "MGEF"))
                todo += (w.Sig == Qust ? " A save you already have can keep the old state of this quest" : " A save you already have can keep the old state of things you have met") +
                        ", whatever you change here; only a new game is sure to get the repair.";
            var more = of.Select(x => $"{(roles.Count > 1 && x.L.Alias >= 0 ? $"role \"{AliasName(w, x.L.Alias)}\", " : "")}{x.L.Was.Name}: was {Value(filler.Plugin, x.L.Was)}{(x.Where.Length > 0 ? "; " + x.Where : "")}").ToList();
            return new LostRow(LostSettings.Emptied, meant != "maybe", what, say.TrimEnd(), todo, win, Mod(w.Plugin), Page(w.Plugin), fill, Mod(filler.Plugin), Page(filler.Plugin),
                _lo.HouseCarlId(w.Key), of[0].L.Script, more, meant);
        }

        /// <summary>Whether plugin p must load after plugin m: m is its master, or a master of one of them.</summary>
        private bool Needs(int p, int m)
        {
            var (seen, next) = (new HashSet<int> { p }, new Stack<int>([p]));
            while (next.TryPop(out var at))
                foreach (var of in _lo.Plugins[at].Masters)
                    if (of == m) return true;
                    else if (of >= 0 && seen.Add(of)) next.Push(of);
            return false;
        }

        private static string Effect(uint sig) =>
            sig == Qust ? "the quest may stop there, or a part of it may do nothing" :
            sig == Info ? "what should happen after this line may not happen" :
            EspRecords.SigName(sig) is "MGEF" or "PERK" ? "a part of the effect may be missing" : "a part of it may do nothing";

        private string Value(int plugin, VmadProperty p) => p.Kind switch
        {
            1 => Short(_lo.Resolve(plugin, p.Objects[0].Form)) + (p.Objects[0].Alias >= 0 ? $" (role {p.Objects[0].Alias})" : ""),
            11 => $"a list of {p.Objects.Count} ({string.Join(", ", p.Objects.Take(3).Select(o => Short(_lo.Resolve(plugin, o.Form))))}{(p.Objects.Count > 3 ? ", ..." : "")})",
            2 => $"\"{p.Value}\"",
            > 11 => $"a list of {p.Count}",
            _ => Plain(p.Kind, p.Value),
        };

        private static string Plain(int kind, object? v) => kind == 5 ? Number(v) != 0 ? "yes" : "no" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";

        /// <summary>The name of a quest's alias, from the winning version, else its number.</summary>
        private string AliasName(Rec quest, int alias)
        {
            var next = false;
            foreach (var (sig, data) in Record(quest)?.Subs() ?? [])
                if (sig == Alst || sig == Alls) next = data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data.Span) == alias;
                else if (next && sig == Alid) return EspRecords.ZString(data.Span);
            return alias.ToString(CultureInfo.InvariantCulture);
        }

        // ---- 2. a patch older than the mod it copies from ----

        /// <summary>Whether plugin p has a copy of plugin m's records from before m's version in the list.</summary>
        private bool Copied(int p, int m) => _older.GetOrAdd((p, m), x => IsOlder(x.P, x.M));

        private readonly System.Collections.Concurrent.ConcurrentDictionary<(int P, int M), bool> _older = [];

        private bool IsOlder(int p, int m)
        {
            if (!_lo.Plugins[p].Masters.Contains(m) || Official(m) || Official(p) || Same(Mod(p), Mod(m))) return false;
            var (patch, mod) = (Dates(p), Dates(m));
            // a mod's plugin saved on this PC (cleaned, made light) says when that was, and no longer how old the mod is
            return MadeHere(p) ? patch.Written < (MadeHere(m) ? mod.Written : mod.Created) : !MadeHere(m) && patch.Written.AddDays(1) < mod.Written;
        }

        private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

        private IEnumerable<Lacks> Missing((int Start, int End) g, EspRecord?[] bodies, List<int> older)
        {
            var w = _recs[g.End - 1];
            var has = Parts(w, bodies[^1]);
            // what a later master of the patch lacks too was taken out there, and the patch only follows it
            var masters = _lo.Plugins[w.Plugin].Masters;
            var versions = Enumerable.Range(g.Start, g.End - g.Start - 1).Where(i => masters.Contains(_recs[i].Plugin)).ToList();
            foreach (var i in older)
            {
                var parts = Parts(_recs[i], Body(g, bodies, i));
                parts.ExceptWith(has);
                foreach (var later in versions.Where(v => v > i))
                    if (parts.Count > 0) parts.IntersectWith(Parts(_recs[later], Body(g, bodies, later)));
                // and what an earlier version than the mod's had already is no news of the mod: the patch knew it and left it out
                foreach (var before in versions.Where(v => v < i))
                    if (parts.Count > 0) parts.ExceptWith(Parts(_recs[before], Body(g, bodies, before)));
                if (parts.Count > 0) yield return new Lacks(w, _recs[i].Plugin, [.. parts]);
            }
        }

        /// <summary>The countable parts of a record: scripts and their filled settings, quest stages, objectives and roles, and what a
        /// character or container is given.</summary>
        private HashSet<Part> Parts(Rec at, EspRecord? r)
        {
            var parts = new HashSet<Part>();
            if (r == null) return parts;
            if (at.Has(HasScripts) && Scripts(r) is { } d)
                foreach (var (alias, s) in All(d))
                {
                    if (s.Removed) continue;
                    parts.Add(new Part("script", (ulong)(alias + 1), s.Name.ToLowerInvariant()));
                    foreach (var p in s.Properties)
                        if (Fills(at.Plugin, p)) parts.Add(new Part("script setting", (ulong)(alias + 1), $"{p.Name.ToLowerInvariant()} of {s.Name.ToLowerInvariant()}"));
                }
            foreach (var (sig, data) in r.Subs())
            {
                var name = EspRecords.SigName(sig);
                if (at.Sig == Qust && data.Length >= 2 && name is "INDX" or "QOBJ")
                    parts.Add(new Part(name == "INDX" ? "quest stage" : "quest objective", 0, BinaryPrimitives.ReadUInt16LittleEndian(data.Span).ToString(CultureInfo.InvariantCulture)));
                else if (at.Sig == Qust && sig == Alid) parts.Add(new Part("quest role", 0, EspRecords.ZString(data.Span)));
                else if ((at.Sig == Npc && name is "SNAM" or "SPLO" or "PKID" or "PRKR" or "CNTO" || at.Sig == Cont && name == "CNTO") && data.Length >= 4 &&
                         _lo.Resolve(at.Plugin, BinaryPrimitives.ReadUInt32LittleEndian(data.Span)) is var key && key != XfixLoadOrder.None)
                    parts.Add(new Part(name switch { "SNAM" => "faction", "SPLO" => "spell", "PKID" => "behaviour", "PRKR" => "perk", _ => "item" }, key, ""));
            }
            return parts;
        }

        private HashSet<(int Patch, int Of)> OldRows(List<Lacks> lacks)
        {
            var pairs = new HashSet<(int, int)>();
            var rows = _rows[LostSettings.OldPatch];
            var groups = lacks.Where(l => !LightId.Generated(Name(l.Patch.Plugin))).GroupBy(l => (Patch: l.Patch.Plugin, l.Of)).OrderByDescending(g => g.Count()).ToList();
            Learn(groups.SelectMany(g => g.OrderBy(l => l.Patch.Sig == Qust ? 0 : 1).Take(12)).SelectMany(l => Around(l.Patch).Concat(l.Parts.Take(6).Where(p => p.Text.Length == 0).Select(p => p.Key))));
            foreach (var g in groups)
            {
                var (p, m) = (g.Key.Patch, g.Key.Of);
                pairs.Add((p, m));
                var here = MadeHere(p);
                var n = g.Count();
                var more = g.OrderBy(l => l.Patch.Sig == Qust ? 0 : 1).Take(12).Select(l =>
                    $"{What(l.Patch)}: lacks {string.Join(", ", l.Parts.Take(6).Select(Tell))}{(l.Parts.Count > 6 ? $" and {l.Parts.Count - 6} more" : "")}").ToList();
                if (n > 12) more.Add($"and {n - 12:N0} more records");
                var say = (here ? $"{Name(p)} was last saved on {Day(Dates(p).Written)}. {Name(m)} was installed or changed on {Day(MadeHere(m) ? Dates(m).Written : Dates(m).Created)}. "
                                : $"{Name(p)} is from {Day(Dates(p).Written)}, {Name(m)} from {Day(Dates(m).Written)}. ") +
                    $"{(n == 1 ? "One record" : $"{n:N0} records")} in the patch {(n == 1 ? "lacks" : "lack")} something the mod has now. " +
                    "The patch may be a copy of an older version of the mod, so new things in the mod may not work. It may also leave them out on purpose; that is not known.";
                var todo = here && Page(p) == null ? $"Make {Name(p)} again with the {Name(m)} you have now."
                    : $"Look for a newer version of {Mod(p)}. If there is none, ask its author whether it fits the version of {Mod(m)} you have.";
                rows.Add(new LostRow(LostSettings.OldPatch, true, $"patch {Name(p)}", say, todo, Name(p), Mod(p), Page(p), Name(m), Mod(m), Page(m),
                    _lo.HouseCarlId(g.First().Patch.Key), null, more));
            }
            return pairs;

            string Tell(Part p) => $"{p.Kind} {(p.Text.Length > 0 ? p.Text : Short(p.Key))}";
            static string Day(DateTime d) => d.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        }
    }
}
