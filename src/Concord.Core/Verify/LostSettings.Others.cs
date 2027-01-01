using System.Globalization;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

public static partial class LostSettings
{
    private sealed partial class Run
    {
        // ---- 3. two mods with different scripts of one name ----

        /// <summary>The names the Creation Kit gives scripts by record number: two mods get the same one by chance.</summary>
        private static bool MadeByNumber(string script) => Regex.IsMatch(script, @"^(tif|qf|sf|pf|prkf)_", RegexOptions.IgnoreCase);

        private void CheckSameName()
        {
            if (_in.Data == null || _in.Scripts == null) return;
            var modOf = Enumerable.Range(0, Plugins).ToLookup(p => _mods[p], StringComparer.OrdinalIgnoreCase);
            var prints = new Dictionary<(string, string), string?>();
            var finds = new List<(Rec At, string Script, string Owner, string By, Rec? Its)>();
            foreach (var s in _contestedAt.GroupBy(c => c.Script, StringComparer.OrdinalIgnoreCase))
            {
                var by = _in.Data.Files[$"scripts/{s.Key.ToLowerInvariant()}.pex"];
                var wins = by[^1].Layer;
                // the records whose winning version carries the script
                var records = s.Select(c => c.At).Where(r => Winner(r.Key) is { } w && w.Plugin == r.Plugin && !w.Has(IsDeleted)).DistinctBy(r => r.Key).ToList();
                foreach (var r in records)
                {
                    var definer = XfixLoadOrder.PluginOf(r.Key);
                    var owner = new[] { _mods[definer], _mods[r.Plugin] }.FirstOrDefault(m => by.Any(b => Same(b.Layer, m)));
                    if (owner == null || Same(owner, wins)) continue;
                    var its = records.Where(x => Same(_mods[XfixLoadOrder.PluginOf(x.Key)], wins)).Select(x => (Rec?)x).FirstOrDefault();
                    if (Official(definer) && its == null) continue;             // a mod that changes a script of the game
                    // made for the other mod, or only scripts: replaced on purpose. The bytes are read last, they take the time
                    if (Same(_mods[r.Plugin], wins) || modOf[wins].Any(p => _lo.Plugins[p].Masters.Contains(definer)) || its == null && !modOf[wins].Any()) continue;
                    if (Print(s.Key, owner, by) is not { } a || Print(s.Key, wins, by) is not { } b || a == b) continue;
                    finds.Add((r, s.Key, owner, wins, its));
                }
            }
            Learn(finds.SelectMany(f => Around(f.At).Concat(f.Its is { } i ? Around(i) : [])));
            foreach (var g in finds.GroupBy(f => (Definer: XfixLoadOrder.PluginOf(f.At.Key), f.Owner, f.By, Sure: f.Its != null && MadeByNumber(f.Script))))
            {
                var (at, script, owner, by, its) = g.First();
                var sure = g.Key.Sure;
                var rest = g.Skip(1).Select(x => $"{x.Script}: {What(x.At)} ({_lo.HouseCarlId(x.At.Key)})").Distinct().ToList();
                var names = g.Select(x => x.Script).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                var other = its is { } i ? XfixLoadOrder.PluginOf(i.Key) : modOf[by].First();
                var say = $"{owner} and {by} both bring {(names == 1 ? $"a script named {script}" : $"{names:N0} scripts of the same names, for example {script}")}, with different content. The game can only load one of each, and {by} wins. " + (sure
                    ? $"Each mod needs its own one: {What(at)} from {owner} now runs the script that was made for {What(its!.Value)} from {by}, so it may do nothing or the wrong thing."
                    : $"{What(at)} from {owner} uses it. It is not known whether {by} replaces it on purpose.");
                var todo = sure ? "No order repairs both mods. Tell one of the authors that the script needs another name. Until then, let the mod win whose quest matters more to you."
                    : "Nothing to do, unless this part of the mod does not work for you.";
                _rows[SameName].Add(new LostRow(SameName, sure, What(at) + (rest.Count > 0 ? $" and {rest.Count:N0} more" : ""), say, todo, Name(other), by, Page(other), Name(g.Key.Definer), owner, Page(g.Key.Definer),
                    _lo.HouseCarlId(at.Key), script, [.. rest.Take(8), .. rest.Count > 8 ? [$"and {rest.Count - 8:N0} more"] : Array.Empty<string>()]));
            }

            string? Print(string script, string mod, List<Provider> by)
            {
                if (prints.TryGetValue((script, mod), out var p)) return p;
                try { p = Pex.Fingerprint(ExtractContext.ReadBytes(by.Last(x => Same(x.Layer, mod)))); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    _notChecked.Add($"script {script} of {mod}: {e.Message}");
                }
                return prints[(script, mod)] = p;
            }
        }

        // ---- 4. plugin version 1.70 with record numbers below 800 ----

        private void CheckHeaders()
        {
            var finds = _low.Where(x => x.Key.Plugin == x.Key.Definer || _version[x.Key.Definer] >= 1.705f).OrderByDescending(x => x.Value.Count).ToList();
            Learn(finds.SelectMany(f => f.Value.First));
            foreach (var ((p, definer), (count, first)) in finds)
            {
                var own = p == definer;
                var say = $"{Name(p)} says it is made for plugin version {_version[p].ToString("0.00", CultureInfo.InvariantCulture)}, but {(count == 1 ? "1 record" : $"{count:N0} records")} in it " +
                    $"{(count == 1 ? "has a number" : "have numbers")} below 800 (hexadecimal){(own ? "" : $", taken from {Name(definer)}")}. " +
                    "Only plugin version 1.71 allows such numbers. Without it the game can mix these records up with its own, which can cause wrong objects or crashes.";
                var todo = $"Look for a newer version of {Mod(p)}. If there is none, " + (MadeHere(p) && Page(p) == null ? "make the plugin again, or " : "tell its author, or ") +
                    "open a copy of the plugin in xEdit, set the version in its file header to 1.71 and save. Version 1.71 needs game version 1.6.1130 or later, or the mod Backported Extended ESL Support.";
                _rows[LostSettings.Header].Add(new LostRow(LostSettings.Header, true, $"plugin {Name(p)}", say, todo, Name(p), Mod(p), Page(p),
                    own ? null : Name(definer), own ? null : Mod(definer), own ? null : Page(definer), null, null, [.. first.Select(Named)]));
            }
        }

        private string Named(ulong key) => Short(key) is var s && s == _lo.HouseCarlId(key) ? s : $"{s} ({_lo.HouseCarlId(key)})";

        // ---- 5. "is not the right type" ----

        private sealed record Refused(string Script, string Property, uint On, uint Target);

        [GeneratedRegex(@"error: (?:Element \d+ of property|Property) (?<p>\S+) on script (?<s>\S+) attached to (?<on>.*?) cannot be bound because (?<to>.*?) is not the right type", RegexOptions.IgnoreCase)]
        private static partial Regex RefusedLine();

        [GeneratedRegex(@"\((?<id>[0-9A-F]{8})\)|topic info (?<id>[0-9A-F]{8})", RegexOptions.IgnoreCase | RegexOptions.RightToLeft)]
        private static partial Regex RuntimeId();

        private HashSet<Refused> ReadLog()
        {
            var found = new HashSet<Refused>();
            if (_in.Log == null) { _notChecked.Add(NoLog); return found; }
            try
            {
                using var reader = new StreamReader(new FileStream(_in.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), System.Text.Encoding.Latin1);
                while (reader.ReadLine() is { } line)
                {
                    if (!line.Contains("is not the right type", StringComparison.Ordinal) || RefusedLine().Match(line) is not { Success: true } m) continue;
                    if (Id(m.Groups["on"].Value) is { } on && Id(m.Groups["to"].Value) is { } to)
                        // an empty object: it is not in the game at that moment. Another fault, and often none
                        if (m.Groups["to"].Value.Contains("<nullptr", StringComparison.Ordinal)) _quiet[WrongType]++;
                        else found.Add(new Refused(m.Groups["s"].Value, m.Groups["p"].Value, on, to));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _notChecked.Add($"Papyrus log: {e.Message}"); }
            return found;

            static uint? Id(string s) => RuntimeId().Match(s) is { Success: true } m ? uint.Parse(m.Groups["id"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
        }

        /// <summary>The key of an ID as the running game writes it, or None when no plugin of the list has that place.</summary>
        private ulong FromGame(uint id)
        {
            _places ??= _lo.Plugins.GroupBy(p => p.LoadOrderPrefix).ToDictionary(x => x.Key, x => x.First().Index);
            var light = id >> 24 == 0xFE;
            return _places.TryGetValue(id & (light ? 0xFFFFF000 : 0xFF000000), out var p) ? XfixLoadOrder.Key(p, id & (light ? 0xFFFu : 0xFFFFFFu)) : XfixLoadOrder.None;
        }

        private Dictionary<uint, int>? _places;

        private void CheckRefused(HashSet<Refused> refused)
        {
            var finds = new List<(Rec At, Rec Set, Refused R, ulong Target)>();
            foreach (var r in refused)
            {
                var (on, target) = (FromGame(r.On), FromGame(r.Target));
                // the log may be from before a change to the list: what counts is what the winner holds today
                if (on == XfixLoadOrder.None || target == XfixLoadOrder.None || Winner(on) is not { } w || !Holds(w, r, target)) { _quiet[WrongType]++; continue; }
                var set = w;
                var g = _groups[GroupOf(on)];
                for (var i = g.End - 2; i >= g.Start && Holds(_recs[i], r, target); i--) set = _recs[i];
                if (Official(set.Plugin)) { _quiet[WrongType]++; continue; }
                finds.Add((w, set, r, target));
            }
            Learn(finds.SelectMany(f => Around(f.At).Append(f.Target)));
            foreach (var g in finds.GroupBy(f => (Winner: f.At.Plugin, Set: f.Set.Plugin, f.Target)).OrderByDescending(g => g.Count()))
            {
                var (at, set, r, target) = g.First();
                var (win, origin) = (Name(at.Plugin), XfixLoadOrder.PluginOf(target));
                var n = g.DistinctBy(f => (f.At.Key, f.R.Script, f.R.Property)).ToList();
                var records = g.DistinctBy(f => f.At.Key).Count();
                var kind = _names.TryGetValue(target, out var t) ? LightId.TypeName(t.Sig) : "thing";
                var wants = _use.TypeOf(r.Script, r.Property);
                var say = $"The game refused {(n.Count == 1 ? "a script setting" : $"{n.Count:N0} script settings")} in the last session: {(n.Count == 1 ? "it holds" : "they hold")} " +
                    $"the {kind} {Short(target)}, {(t.Sig == Npc && Same(wants ?? "", "actor") ? "which only describes the person, but the script wants the person who stands in the world" : wants == null ? "which is of another type than the script wants" : $"but the script wants the type {wants}")}. " +
                    $"For the game the setting is empty, so that part may do nothing.{(set.Plugin != at.Plugin ? $" The value comes from {Name(set.Plugin)}; {win} carries it on." : "")}";
                var todo = $"Look for a newer version of {Mod(set.Plugin)}" + (!Same(Mod(origin), Mod(set.Plugin)) && !Official(origin) ? $", and check that it fits the version of {Mod(origin)} you have" : "") + ". If there is none, tell its author.";
                _rows[WrongType].Add(new LostRow(WrongType, true, What(at) + (records > 1 ? $" and {records - 1:N0} more" : ""), say, todo, win, Mod(at.Plugin), Page(at.Plugin),
                    Name(origin), Mod(origin), Page(origin), _lo.HouseCarlId(at.Key), r.Script,
                    [.. n.Take(8).Select(f => $"{f.R.Script}, setting {f.R.Property}: holds {Named(target)}"), .. n.Count > 8 ? [$"and {n.Count - 8:N0} more"] : Array.Empty<string>()]));
            }

            bool Holds(Rec at, Refused r, ulong target) => at.Has(HasScripts) && Scripts(Record(at)) is { } d &&
                All(d).Any(x => x.Script.Name.Equals(r.Script, StringComparison.OrdinalIgnoreCase) &&
                    x.Script.Property(r.Property)?.Objects.Any(o => _lo.Resolve(at.Plugin, o.Form) == target) == true);
        }
    }
}
