using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Recipes;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>"My Concord patches" for the three kinds that are written file by file (PatchRefreshFiles.cs): copied face files,
/// recipe lines and plugin update mods. What "no longer fits" means for each is in DESIGN.md.</summary>
public static partial class Program
{
    /// <summary>A stopped refresh holds files of the face, recipe and update writers: they wait until it is taken back.</summary>
    private static string? HalfRefreshed(Workspace ws) =>
        PatchRefresh.Changes(ws.StateDir).FirstOrDefault(s => PatchRefresh.HalfDone(s) != null && s.Steps.Any(x => x.Set != null)) is { } half
            ? $"{PatchRefresh.HalfDone(half)} ('concord patches undo {half.Id} --apply')" : null;

    private sealed partial class PatchPlanner
    {
        /// <summary>One patch of these kinds. Held: the files as Concord wrote them, by their path in the mod folder.</summary>
        private sealed class MoreSlot
        {
            public PatchSlot S = new();
            public Dictionary<string, string> Held = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>What the refresh writes, and its line in the history.</summary>
            public List<PatchFileJob> Set = [];
            public string What = "";
            public Dictionary<string, FaceWritten> Faces = new(StringComparer.OrdinalIgnoreCase);
            public List<FaceJournal> FaceApplies = [];
            public List<(string File, RecipeJournal Journal)> Recipes = [];
            public PuSession? Update;
        }

        private readonly List<MoreSlot> _more = [];
        private HashSet<string>? _modsOn;
        private (string Name, VirtualData V)? _view;

        private List<string> OrderNow => [.. _active.Where(a => a.Path != "").Select(a => a.Name)];

        // ---- which there are -----------------------------------------------------------------------------------------------

        private void FindMore()
        {
            FindFaces();
            FindRecipes();
            FindUpdates();
            foreach (var m in _more.Where(m => !m.S.Settled && !m.S.Row.Enabled))
                if (UsedBy(m.S.Row.Mod) is [var other, ..]) Leave(m.S, PatchRefresh.Unchecked, $"it is not in use in this profile, but the profile '{other.Name}' uses it, so Concord leaves it alone. Check it there");
        }

        private MoreSlot More(string kind, string id, string title, string modDir, Dictionary<string, string> held, string plugin = "")
        {
            _modsOn ??= _profile.EnabledModsLowToHigh().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var file = Path.Combine(modDir, plugin);
            var at = plugin == "" ? -1 : _active.FindIndex(a => a.Path.Equals(file, StringComparison.OrdinalIgnoreCase));
            var on = plugin == "" ? _modsOn.Contains(Path.GetFileName(modDir)) : at >= 0;
            var m = new MoreSlot { Held = held };
            m.S = new PatchSlot
            {
                ModDir = modDir, File = file, Use = file, At = at < 0 ? int.MaxValue : at,
                Row = new PatchRow
                {
                    Id = id, Kind = kind, Title = title, Mod = Path.GetFileName(modDir), Plugin = plugin, Enabled = on,
                    OldSha = PatchRefresh.SetSha(held.Select(h => (h.Key, (string?)h.Value))),
                },
            };
            if (!on) m.S.Row.Notes.Add(plugin == "" ? "it is not in use: its mod is off in MO2"
                : "it is not in use: its mod or its plugin is off in MO2, or another mod has a plugin of the same name");
            _more.Add(m);
            return m;
        }

        private static string Slashed(string rel) => rel.Replace('/', '\\');

        /// <summary>Where a patch is whose folder is gone: the folder with Concord's mark in it and one of the files, if it is not
        /// another patch's. The files alone say nothing: the mod they were copied from has the same ones.</summary>
        private string? RenamedMore(string modDir, Func<string, bool> marked, IEnumerable<string> files, IReadOnlyCollection<string> known)
        {
            if (Directory.Exists(modDir) || !Directory.Exists(_inst.ModsDir) || Workspace.Elsewhere(_ws.StateDir, modDir) != null) return null;
            return Directory.GetDirectories(_inst.ModsDir).FirstOrDefault(d => !known.Contains(d, StringComparer.OrdinalIgnoreCase) &&
                files.Any(f => File.Exists(Path.Combine(d, f))) && marked(d));
        }

        private static bool Marked(string dir, string mark)
        {
            try { return File.ReadAllText(Path.Combine(dir, "meta.ini")).Contains(mark, StringComparison.Ordinal); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }

        private const string FaceMark = "Made by Concord darkface";

        /// <summary>A record that cannot be read is skipped here and named in the notes (HalfDone.DamagedIn).</summary>
        private static List<T> ReadAll<T>(string dir) where T : class
        {
            var all = new List<T>();
            foreach (var f in Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal) : Enumerable.Empty<string>())
                try { if (Json.Read<T>(f) is { } x) all.Add(x); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { }
            return all;
        }

        /// <summary>The applies that count for a folder, oldest first: when a later one had to make the folder again, the player had
        /// deleted it, and what the earlier ones wrote went with it.</summary>
        private static List<T> SinceMadeAgain<T>(List<T> applies, string dir, Func<T, bool> made, Func<T, IEnumerable<string>> files)
        {
            for (var i = applies.Count - 1; i > 0; i--)
            {
                if (!made(applies[i])) continue;
                var later = applies.Skip(i).SelectMany(files).Select(Slashed).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (applies.Take(i).SelectMany(files).Select(Slashed).All(f => later.Contains(f) || !File.Exists(Path.Combine(dir, f)))) return applies[i..];
            }
            return applies;
        }

        /// <summary>How the player takes recipe lines out: an undo brings back what the recipe before it wrote.</summary>
        private static string RecipeUndo(IReadOnlyList<(string File, RecipeJournal Journal)> js) => $"Undo on the page Maintenance ('concord recipe undo {js[^1].Journal.Id} --apply')" +
            (js.Count > 1 ? $", newest first, for each of the {js.Count} recipes written for {js[^1].Journal.Mod}" : "");

        /// <summary>One folder with faces and with recipe lines, both by Concord.</summary>
        private bool TwoKinds(PatchSlot s, IEnumerable<string> strangers)
        {
            var other = s.Row.Kind switch
            {
                "face" => RecipeWriter.Journals(_ws).Where(x => x.Journal.Outcome == null && Here(x.Journal.ModDir)).SelectMany(x => x.Journal.Files.Select(f => f.Rel)),
                "recipe" => ReadAll<FaceJournal>(Path.Combine(DarkFace.Dir(_ws), "journal")).Where(j => !j.Undone && Here(j.ModDir)).SelectMany(j => j.Files.Select(f => f.Rel)),
                _ => [],
            };
            return other.Select(Slashed).Intersect(strangers, StringComparer.OrdinalIgnoreCase).Any();

            bool Here(string dir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)).Equals(s.ModDir, StringComparison.OrdinalIgnoreCase);
        }

        private void FindFaces()
        {
            var open = ReadAll<FaceJournal>(Path.Combine(DarkFace.Dir(_ws), "journal")).Where(j => !j.Undone && j.Files.Count > 0).ToList();
            var dirs = open.Select(j => Path.TrimEndingDirectorySeparator(Path.GetFullPath(j.ModDir))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var dir in dirs)
            {
                var applies = SinceMadeAgain(DarkFace.OpenIn(open, dir).ToList(), dir, j => j.CreatedDir, j => j.Files.Select(f => f.Rel));
                var faces = DarkFace.HeldIn(applies, dir);
                var held = faces.ToDictionary(f => Slashed(f.Key), f => f.Value.Hash, StringComparer.OrdinalIgnoreCase);
                var id = applies[^1].Stamp;
                if (RenamedMore(dir, d => Marked(d, FaceMark), held.Keys, dirs) is { } now) { OtherName(More("face", id, "Dark faces repaired", now, held).S, dir); continue; }
                if (!Directory.Exists(dir)) continue;
                var m = More("face", id, "Dark faces repaired", dir, held);
                (m.Faces, m.FaceApplies) = (faces, applies);
                // the button takes the newest faces out, whatever their folder
                var undo = (dirs.Count == 1 ? "Undo on the page Maintenance ('concord darkface undo')" : $"the command 'concord darkface undo --mod \"{m.S.Row.Mod}\"'") +
                    (applies.Count > 1 ? $", {applies.Count} times," : "");
                // the record names a file before it is written
                var last = applies[^1].Files[^1];
                var stopped = !File.Exists(Path.Combine(dir, last.Rel)) || last.Backup != null && Ledger.Sha256(last.Backup) is { } b && b != last.Hash && b == Ledger.Sha256(Path.Combine(dir, last.Rel));
                Untouched(m, [], stopped ? $"{Path.GetFileName(last.Rel)} is not there as Concord noted it: Concord was stopped while it wrote these faces, or somebody took the file out" : null, undo);
            }
        }

        private void FindRecipes()
        {
            var open = RecipeWriter.Journals(_ws).Where(x => x.Journal.Outcome == null && x.Journal.Files.Count > 0).ToList();
            var dirs = open.Select(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x.Journal.ModDir))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var dir in dirs)
            {
                var here = SinceMadeAgain(open.Where(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x.Journal.ModDir)).Equals(dir, StringComparison.OrdinalIgnoreCase)).ToList(),
                    dir, x => x.Journal.CreatedDir, x => x.Journal.Files.Select(f => f.Rel));
                Dictionary<string, string> HeldBy(IEnumerable<(string File, RecipeJournal Journal)> js)
                {
                    var held = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var f in js.SelectMany(x => x.Journal.Files))
                        if (f.Hash == null) held.Remove(Slashed(f.Rel)); else held[Slashed(f.Rel)] = f.Hash;
                    return held;
                }
                var all = HeldBy(here);
                foreach (var g in here.GroupBy(x => x.Journal.Mod, StringComparer.OrdinalIgnoreCase))
                {
                    var held = HeldBy(g);
                    if (held.Count == 0) continue;
                    var (id, title) = (g.Last().Journal.Id, $"Recipe lines for {g.Last().Journal.Mod}");
                    if (RenamedMore(dir, d => Marked(d, RecipeWriter.Marker), held.Keys, dirs) is { } now) { OtherName(More("recipe", id, title, now, held).S, dir); continue; }
                    if (!Directory.Exists(dir)) continue;
                    var m = More("recipe", id, title, dir, held);
                    m.Recipes = [.. g];
                    var stopped = g.FirstOrDefault(x => x.Journal.LedgerId == null).Journal;
                    Untouched(m, all.Keys, stopped == null ? null : "Concord was stopped while it wrote these lines", stopped != null ? $"Undo on the page Maintenance ('concord recipe undo {stopped.Id} --apply')" : RecipeUndo(m.Recipes));
                }
            }
        }

        private void FindUpdates()
        {
            var open = PluginUpdateApply.Changes(_ws.StateDir).Where(x => x is { Mode: "patch", Outcome: null, ModDir.Length: > 0 }).DistinctBy(x => x.ModDir, StringComparer.OrdinalIgnoreCase).ToList();
            var dirs = open.Select(x => x.ModDir!).ToList();
            foreach (var x in open)
            {
                var plugin = Path.GetFileName(x.Written);
                var held = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [plugin] = x.Sha };
                var title = $"Update of {x.Plugin}";
                bool Mine(string d)
                {
                    try { return Json.Read<PuSession>(Path.Combine(d, PluginUpdateApply.ManifestName))?.Id == x.Id; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return false; }
                }
                if (RenamedMore(x.ModDir!, Mine, held.Keys, dirs) is { } now) { OtherName(More("update", x.Id, title, now, held, plugin).S, x.ModDir!); continue; }
                if (!Directory.Exists(x.ModDir)) continue;
                var m = More("update", x.Id, title, x.ModDir, held, plugin);
                m.Update = x;
                Untouched(m, [PluginUpdateApply.ManifestName], PluginUpdateApply.HalfDone(x), $"Undo on the page Maintenance ('concord plugin undo {x.Id}')");
            }
        }

        /// <summary>Theirs for these kinds: every file as Concord wrote it, and no other one beside them (known: Concord's own).</summary>
        private void Untouched(MoreSlot m, IReadOnlyCollection<string> known, string? half, string undo)
        {
            var s = m.S;
            if (Workspace.Elsewhere(_ws.StateDir, s.ModDir) is { } far) { Leave(s, PatchRefresh.Unchecked, far); return; }
            var stopped = PatchRefresh.Changes(_ws.StateDir).FirstOrDefault(x => PatchRefresh.HalfDone(x) != null && x.Steps.Any(y => !y.Undone && y.ModDir.Equals(s.ModDir, StringComparison.OrdinalIgnoreCase)));
            if (stopped != null && AtWork(_ws, stopped)) { Leave(s, PatchRefresh.Unchecked, AnotherIsAtWork); return; }
            if (stopped != null) { Leave(s, PatchRefresh.Unchecked, "a refresh of it was stopped half way", $"undo that refresh first ('concord patches undo {stopped.Id} --apply')"); return; }
            if (half != null) { Leave(s, PatchRefresh.Unchecked, half, "take it out first with " + undo); return; }
            foreach (var (rel, sha) in m.Held)
            {
                var name = Path.GetFileName(rel);
                if (Paths.Under(s.ModDir, rel) is not { } path) { Leave(s, PatchRefresh.Unchecked, "Concord's record of it names a file outside its folder"); return; }
                if (!File.Exists(path)) { Leave(s, PatchRefresh.ChangedByYou, $"{name} is not in the folder any more. Concord leaves it alone", AgainMore(s, undo)); return; }
                if (Ledger.Sha256(path) is not { } now) { Leave(s, PatchRefresh.Unchecked, $"{name} could not be read just now. Another program may have it open"); return; }
                if (now.Equals(sha, StringComparison.OrdinalIgnoreCase)) continue;
                Leave(s, PatchRefresh.ChangedByYou, $"{name} is not the file Concord wrote. You or another tool changed it, so Concord leaves it alone", "to keep your changes, do nothing. " + AgainMore(s, undo));
                return;
            }
            s.Files = FilesOf(s.ModDir);
            var more = s.Files.Where(f => !m.Held.ContainsKey(f) && !known.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
            if (more.Count > 0 && TwoKinds(s, more)) Leave(s, PatchRefresh.Unchecked, "this folder holds copied faces and recipe lines, and Concord checks only folders with one of the two",
                $"take {(s.Row.Kind == "face" ? "the faces" : "the lines")} out with {undo} and make them once more in a mod folder of their own (--mod NAME)");
            else if (more.Count > 0) Leave(s, PatchRefresh.ChangedByYou, $"there are files in the folder that Concord did not write ({string.Join(", ", more.Take(3))}), so Concord leaves it alone",
                "move those files into a mod of your own; then Refresh looks after this patch again");
        }

        private static string AgainMore(PatchSlot s, string undo) => s.Row.Kind == "update" ? Again
            : $"If you want Concord's own {(s.Row.Kind == "face" ? "faces" : "lines")} again, take them out with {undo}, which leaves a changed file where it is, and make them once more";

        /// <summary>The one line the player reads when a patch has to wait for the next check.</summary>
        private static void AfterOthers(PatchSlot s, string why) => Leave(s, PatchRefresh.Unchecked, why, "refresh the others, then check once more");

        /// <summary>Every patch this refresh writes again or takes out, of all kinds.</summary>
        private IEnumerable<PatchSlot> Changing => _slots.Concat(_more.Select(m => m.S)).Where(s => s.Row.Action != "none");

        /// <summary>The plugins a refresh changes or takes out, for a link fix that takes records from them.</summary>
        private IEnumerable<PatchSlot> MoreMoving => _more.Select(m => m.S).Where(s => s.Row.Action != "none" && s.Row.Plugin != "");

        /// <summary>An active plugin of these kinds as it will be after the refresh; null when it goes.</summary>
        private ClashIndex.Active? AfterRefresh(ClashIndex.Active a, int at) => _more.FirstOrDefault(m => m.S.At == at) is not { } m ? a
            : m.S.Use == null ? null : m.S.Use == a.Path ? a : a with { Path = m.S.Use };

        private static byte[] AsJson<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json.Options);

        private PatchFileJob Record(string file, byte[] bytes) => new(Path.GetRelativePath(_ws.StateDir, file), true, Ledger.Sha256(file), bytes);

        /// <summary>The row says what the refresh does; the set is what it writes.</summary>
        private void Write(MoreSlot m, string action, string state, string why, string what)
        {
            var row = m.S.Row;
            // two recipes can share a folder: a file this one adds is no stranger there
            foreach (var y in _more.Where(y => y != m && y.S.ModDir.Equals(m.S.ModDir, StringComparison.OrdinalIgnoreCase)))
                y.S.Files.AddRange(m.Set.Where(f => !f.State && f.Old == null).Select(f => f.Rel));
            (row.State, row.Why, row.Action, m.What) = (state, why, action, what);
            if (action == "rebuild") row.NewSha = PatchRefresh.SetSha(m.Set.Where(f => !f.State && !string.Equals(f.Old, f.New, StringComparison.OrdinalIgnoreCase)).Select(f => (f.Rel, f.New)));
        }

        private PatchJob JobOf(MoreSlot m) => PatchRefresh.FilesJob(m.S.Row, m.S.ModDir, _at, m.Set, m.What, _source, DateTime.Now, () => AsChecked(m.S));

        // ---- the other profiles --------------------------------------------------------------------------------------------

        /// <summary>Shared for these kinds: planned there too, the new files must be the same ones. unfit: why they are not.</summary>
        private void SharedMore(MoreSlot m, Func<OtherProfile, string?> unfit)
        {
            var s = m.S;
            if (s.Row.Action == "none") return;
            var others = UsedBy(s.Row.Mod);
            if (_darkProfiles.Count > 0) { Stay(Dark(_darkProfiles[0])); return; }
            if (others.Count == 0) return;
            s.Row.OtherProfiles = [.. others.Select(p => p.Name)];
            if (s.Row.Action == "remove") { Stay($"the profile '{others[0].Name}' uses it too. If neither needs it, turn it off there first"); return; }
            foreach (var p in others)
            {
                string? why;
                try { why = unfit(p); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Stay(Dark(p.Name)); return; }
                if (why != null) { Stay(why.StartsWith(DarkWord, StringComparison.Ordinal) ? why : $"the profile '{p.Name}' uses this patch too, and {why}"); return; }
            }
            Both(s.Row, others);

            void Stay(string why) => (s.Row.Action, s.Use, s.Row.Blocked) = ("none", s.File, why);
        }

        private const string DarkWord = "not everything in the profile";

        /// <summary>The files of another profile; the last one is kept, since the patches ask one after the other.</summary>
        private VirtualData ViewOf(OtherProfile p)
        {
            if (_view is { } had && had.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) return had.V;
            _view = null;
            var v = VirtualData.Build(p.Itself, new RunLog { Quiet = true });
            _view = (p.Name, v);
            return v;
        }

        /// <summary>Files Concord could not look into: with one of them, "there is nothing better" proves nothing.</summary>
        private static string? Unseen(VirtualData v)
        {
            const string archive = "unreadable archive ", layer = "layer folder missing: ";
            if (v.Warnings.FirstOrDefault(w => w.StartsWith(archive, StringComparison.Ordinal)) is { } a)
                return $"{Path.GetFileName(a[archive.Length..].Split(": ")[0])} could not be read";
            return v.Warnings.FirstOrDefault(w => w.StartsWith(layer, StringComparison.Ordinal)) is { } l
                ? $"the mod '{l[layer.Length..].Split(" (")[0]}' is on in MO2, but its folder is not there" : null;
        }

        // ---- dark faces ----------------------------------------------------------------------------------------------------

        private void PlanFace(MoreSlot m)
        {
            var s = m.S;
            Say($"{s.Row.Mod}: the faces looked at again");
            var ids = m.Faces.Keys.Select(DarkFace.NpcOf).ToList();
            if (ids.Contains(null)) { Leave(s, PatchRefresh.Unchecked, "it has a file Concord cannot match to a person"); return; }
            var people = ids.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var records = people.Select(p => p.Split(':')).Select(p => (p[1].ToLowerInvariant(), Convert.ToUInt32(p[0], 16))).ToHashSet();
            if (Changing.FirstOrDefault(y => y.Row.Plugin != "" && Held(y).Overlaps(records)) is { } moving)
            {
                AfterOthers(s, $"'{moving.Row.Mod}' changes one of these people, and this refresh changes that patch");
                return;
            }
            var judge = new DarkFace.FaceJudge(_v, OrderNow, s.Row.Mod);
            var now = people.Select(p => judge.Now(p, m.Faces)).ToList();
            List<FaceNow> Of(string say) => [.. now.Where(n => n.Say == say)];
            var (write, go, none, dark) = (Of(FaceNow.Write), Of(FaceNow.Go), Of(FaceNow.None), Of(FaceNow.Dark));
            string Say1(FaceNow n) => $"{n.FormId}: {n.Why}";
            string Rest(int count) => count > 1 ? $" ({count - 1} more like it)" : "";

            var gone = Gone([.. people.Select(p => p.Split(':')[1])]);
            if (write.Count + go.Count + none.Count > 0 || people.Any(p => gone.Contains(p.Split(':')[1], StringComparer.OrdinalIgnoreCase)))
            {
                var why = gone.Count > 0 ? $"{string.Join(", ", gone.Take(3))} {(gone.Count == 1 ? "is" : "are")} on in your plugin list, but no mod has the file" : Unseen(_v);
                if (why != null)
                {
                    Leave(s, PatchRefresh.Unchecked, $"{why}. Concord cannot tell which face these people should have",
                        "if you removed that mod, open MO2 once so that it tidies its lists. If not, install the mod again. Then check once more");
                    return;
                }
            }
            if (write.Count + go.Count == 0)
            {
                if (dark.Count > 0) Leave(s, PatchRefresh.Unchecked, Say1(dark[0]) + Rest(dark.Count), dark[0].Next ?? ReadAgain);
                else if (none.Count > 0) Leave(s, PatchRefresh.SourceChanged, Say1(none[0]) + Rest(none.Count), none[0].Next);
                return;
            }
            foreach (var n in none.Concat(dark).Take(5)) s.Row.Notes.Add($"stays as it is: {Say1(n)}{(n.Next != null ? $". What you can do: {n.Next}" : "")}");
            var all = go.Count == now.Count;
            foreach (var (rel, bytes, _) in write.SelectMany(n => n.Files!)) m.Set.Add(new PatchFileJob(Slashed(rel), false, m.Held.GetValueOrDefault(Slashed(rel)), bytes));
            var off = go.Select(n => n.FormId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (rel, sha) in m.Held.Where(h => off.Contains(DarkFace.NpcOf(h.Key)!))) m.Set.Add(new PatchFileJob(rel, false, sha, null));
            if (all && m.FaceApplies.Any(j => j.CreatedMeta) && Ledger.Sha256(Path.Combine(s.ModDir, "meta.ini")) is { } meta) m.Set.Add(new PatchFileJob("meta.ini", false, meta, null));
            var notes = DarkFace.Renoted(m.FaceApplies, now);
            foreach (var j in m.FaceApplies)
                if (notes[j.Stamp] is var n && (n.Undone || n.CreatedDir != j.CreatedDir || n.CreatedMeta != j.CreatedMeta || !n.Files.SequenceEqual(j.Files)))
                    m.Set.Add(Record(Path.Combine(DarkFace.Dir(_ws), "journal", j.Stamp + ".json"), AsJson(n)));
            s.Row.Items = [.. write.Select(n => $"{n.FormId}: the face of {DarkFace.ModWords(n.FromMod)}").Concat(go.Select(n => $"{n.FormId}: Concord's copy goes, {n.Why}")).Take(20)];
            var first = write.Concat(go).First();
            if (all) Write(m, "remove", PatchRefresh.NotNeeded, Say1(first) + Rest(now.Count), $"face files taken out of '{s.Row.Mod}': the mods fit by themselves now");
            else Write(m, "rebuild", PatchRefresh.SourceChanged, Say1(first) + Rest(write.Count + go.Count), $"face files in '{s.Row.Mod}' copied again: {write.Count} person(s) written, {go.Count} taken out");

            SharedMore(m, p =>
            {
                var v = ViewOf(p);
                if (Unseen(v) != null) return Dark(p.Name);
                var there = new DarkFace.FaceJudge(v, p.Order.Value, s.Row.Mod);
                foreach (var n in write.Concat(go))
                {
                    var t = there.Now(n.FormId, m.Faces);
                    if (!p.Plugins.Value.Contains(n.FormId.Split(':')[1])) continue;   // nobody there to have a face
                    if (t.Say == FaceNow.Dark) return Dark(p.Name);
                    if (t.Say != n.Say || n.Say == FaceNow.Write && !t.Files!.Select(f => f.Sha).SequenceEqual(n.Files!.Select(f => f.Sha)))
                        return $"{n.FormId} needs another face there. {Choose}";
                }
                return null;
            });
        }

        // ---- recipe lines --------------------------------------------------------------------------------------------------

        private static string RecipeAgain(MoreSlot m) => $"to have them checked from now on, take them out with {RecipeUndo(m.Recipes)} and write the recipe file once more";

        private void PlanRecipe(MoreSlot m)
        {
            var s = m.S;
            var last = m.Recipes[^1].Journal;
            var (spec, over) = last.SpecText != null ? (last.SpecText, last.AllowOverwrite) : Proven(m);
            var texts = m.Held.Keys.ToDictionary(k => k, k => File.ReadAllText(Path.Combine(s.ModDir, k)), StringComparer.OrdinalIgnoreCase);
            if (Changing.FirstOrDefault(y => y.Row.Action == "remove" && y.Row.Plugin != "" && texts.Values.Append(spec ?? "").Any(t => t.Contains(y.Row.Plugin, StringComparison.OrdinalIgnoreCase))) is { } moving)
            {
                AfterOthers(s, $"its lines name '{moving.Row.Plugin}', which this refresh takes out");
                return;
            }
            if (spec == null) { LinesAlone(m, texts); return; }

            Directory.CreateDirectory(_staged);
            var file = Path.Combine(_staged, $"recipe-{_more.IndexOf(m)}.json");
            File.WriteAllText(file, spec);
            var journals = RecipeWriter.Journals(_ws).Select(x => x.Journal).ToList();
            RecipePlan PlanIn(VirtualData v, List<string> order, bool on) => RecipeWriter.Plan(file, v, order, s.ModDir, on, journals, over, DateTime.Now);
            RecipePlan plan;
            try { plan = PlanIn(_v, OrderNow, s.Row.Enabled); }
            catch (Exception e) when (e is InvalidOperationException or InvalidDataException) { Leave(s, PatchRefresh.Unchecked, $"the recipe file it was made from cannot be read again: {e.Message.TrimEnd('.')}", RecipeAgain(m)); return; }

            // a line that is in the file and would be refused now stays with all the others: nothing is taken out for a mod that may only be off for a while
            if (plan.Lines.Where(l => l.Refused != null && Written(l.Id) && !Twice(plan, l.Id)).ToList() is { Count: > 0 } refused)
            {
                Leave(s, PatchRefresh.SourceChanged, $"the line '{refused[0].Id}' would not be written now: {refused[0].Refused!.TrimEnd('.')}{(refused.Count > 1 ? $" ({refused.Count - 1} more like it)" : "")}. The lines stay as they are",
                    $"turn on what is missing, then check once more. If you took it out for good, take these lines out too, with {RecipeUndo(m.Recipes)}");
                return;
            }
            if (plan.Files.FirstOrDefault(f => f.Action == "blocked") is { } blocked) { Leave(s, PatchRefresh.SourceChanged, blocked.Why!.TrimEnd('.') + ". The lines stay as they are", "take the other copy away, then check once more"); return; }
            if (plan.Files.FirstOrDefault(f => f.Action == "remove") is { } moved) { Leave(s, PatchRefresh.Unchecked, $"this Concord would put the lines of {Path.GetFileName(moved.Rel)} into another file", RecipeAgain(m)); return; }
            var write = plan.Files.Where(f => f.Action is "add" or "replace").ToList();
            // the words around the lines are Concord's own: a newer Concord may say them another way
            if (write.All(f => f.Old != null && Bare(f.Old).SequenceEqual(Bare(f.New!)))) return;

            var js = m.Recipes.ToDictionary(x => x.File, x => x.Journal with { Files = [.. x.Journal.Files], SpecText = x.Journal.Id == last.Id ? spec : x.Journal.SpecText, AllowOverwrite = x.Journal.Id == last.Id ? over : x.Journal.AllowOverwrite });
            foreach (var f in write)
            {
                m.Set.Add(new PatchFileJob(Slashed(f.Rel), false, f.OldHash, Encoding.UTF8.GetBytes(f.New!)));
                var at = js.Values.LastOrDefault(j => j.Files.Any(x => Slashed(x.Rel).Equals(Slashed(f.Rel), StringComparison.OrdinalIgnoreCase)) && f.OldHash != null) ?? js[m.Recipes[^1].File];
                var i = at.Files.FindLastIndex(x => Slashed(x.Rel).Equals(Slashed(f.Rel), StringComparison.OrdinalIgnoreCase));
                if (i < 0 || at.Files[i].Hash == null) at.Files.Add(new RecipeWritten(f.Rel, "add", f.NewHash, null, null));
                else at.Files[i] = at.Files[i] with { Hash = f.NewHash };
            }
            foreach (var (path, j) in m.Recipes)
                if (js[path] is var n && (!n.Files.SequenceEqual(j.Files) || n.SpecText != j.SpecText)) m.Set.Add(Record(path, AsJson(n)));
            s.Row.Items = [.. write.SelectMany(f => f.Diff.Where(l => l.Length > 1 && !l[1..].TrimStart().StartsWith(';')).Select(l => $"{Path.GetFileName(f.Rel)}: {l}")).Take(20)];
            Write(m, "rebuild", PatchRefresh.SourceChanged, $"the recipe gives other lines with the mods you have now ({string.Join(", ", write.Select(f => Path.GetFileName(f.Rel)).Take(3))})",
                $"recipe lines for {last.Mod} in '{s.Row.Mod}' written again: {string.Join(", ", write.Select(f => f.Rel))}");

            SharedMore(m, p =>
            {
                var v = ViewOf(p);
                if (Unseen(v) != null) return Dark(p.Name);
                var there = PlanIn(v, p.Order.Value, true);
                if (there.Lines.FirstOrDefault(l => l.Refused != null && !Twice(there, l.Id) && (Written(l.Id) || plan.Lines.Any(x => x.Id == l.Id && x.Refused == null))) is { } no) return $"its line '{no.Id}' does not work there: {no.Refused!.TrimEnd('.')}. {Choose}";
                string All(RecipePlan x) => string.Join("|", x.Files.Where(f => f.NewHash != null).Select(f => $"{f.Rel} {f.Action} {f.NewHash}").Order(StringComparer.OrdinalIgnoreCase));
                return All(there) == All(plan) ? null : $"it needs other lines there. {Choose}";
            });

            // an id used twice: the first line is the one in the file
            static bool Twice(RecipePlan p, string id) => p.Lines.Any(l => l.Refused == null && l.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            bool Written(string id) => texts.Values.Any(t => t.Split('\n').Any(l => l.StartsWith($"; {id}: ", StringComparison.OrdinalIgnoreCase)));
        }

        private static IEnumerable<string> Bare(string text) => text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && !l.StartsWith(';'));

        /// <summary>Lines from before 0.2.5: an apply takes its plan away, but a preview made since names the recipe file. It counts
        /// when that file is still the same one and gives exactly what is in the folder.</summary>
        private (string? Spec, bool Over) Proven(MoreSlot m)
        {
            try
            {
                if (!File.Exists(RecipeWriter.PlanFile(_ws)) || Json.Read<RecipePlan>(RecipeWriter.PlanFile(_ws)) is not { } plan || !File.Exists(plan.Spec)) return default;
                var files = plan.Files.Where(f => f.NewHash != null && f.Action != "blocked").ToList();
                return plan.Mod.Equals(m.Recipes[^1].Journal.Mod, StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFullPath(plan.ModDir).Equals(Path.GetFullPath(m.S.ModDir), StringComparison.OrdinalIgnoreCase) &&
                    RecipeWriter.HashOf(File.ReadAllBytes(plan.Spec)) == plan.SpecHash && files.Count == m.Held.Count &&
                    files.All(f => m.Held.GetValueOrDefault(Slashed(f.Rel)) is { } sha && sha.Equals(f.NewHash, StringComparison.OrdinalIgnoreCase))
                    ? (File.ReadAllText(plan.Spec), plan.AllowOverwrite) : default;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return default; }
        }

        private static readonly Regex PluginInLine = new(@"(?<no>-)?(?<name>[^\\/:*?""<>|~,=+\r\n]+?\.es[pml])(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Without the recipe file only the lines tell: a plugin they name is off, or the tool that reads them is gone.</summary>
        private void LinesAlone(MoreSlot m, Dictionary<string, string> texts)
        {
            var s = m.S;
            var tools = RecipeWriter.ReadTools(_v);
            foreach (var (rel, text) in texts)
            {
                var kind = rel.EndsWith("_DISTR.ini", StringComparison.OrdinalIgnoreCase) ? "spid" : rel.EndsWith("_KID.ini", StringComparison.OrdinalIgnoreCase) ? "kid" : "skypatcher";
                if (tools.FirstOrDefault(t => t.Tool == kind) is { Mod: null } tool) { No($"{tool.Name} is not installed any more, so the lines in {Path.GetFileName(rel)} do nothing"); return; }
                foreach (var hit in Bare(text).SelectMany(l => PluginInLine.Matches(l)))
                    // a name with a sign in it that also parts a line comes out shorter: the end of a name is enough. "-" means "not from there"
                    if (!hit.Groups["no"].Success && hit.Groups["name"].Value.Trim() is var name && !_active.Any(a => a.Name.EndsWith(name, StringComparison.OrdinalIgnoreCase)))
                    { No($"{Path.GetFileName(rel)} names {name}, which is not on any more"); return; }
            }
            Leave(s, PatchRefresh.Unchecked, "Concord 0.2.4 and older did not keep the recipe file. The plugins these lines name are on, more Concord cannot tell", RecipeAgain(m));

            void No(string why) => Leave(s, PatchRefresh.SourceChanged, why + ". The lines stay as they are", $"turn it on again, or take these lines out with {RecipeUndo(m.Recipes)}");
        }

        // ---- plugin updates ------------------------------------------------------------------------------------------------

        private void PlanUpdate(MoreSlot m)
        {
            var (s, u) = (m.S, m.Update!);
            Say($"{s.Row.Mod}: planned again");
            var redo = $"take this patch out with Undo on the page Maintenance ('concord plugin undo {u.Id}') and make the update once more there";
            void No(string why, string? next = null) => Leave(s, PatchRefresh.SourceChanged, why + ". The patch stays as it is", next ?? redo);

            var own = _v.Winner(u.Plugin);
            var ownAt = _active.FindIndex(a => a.Name.Equals(u.Plugin, StringComparison.OrdinalIgnoreCase));
            if (own is not { Loose: true } || ownAt < 0)
            {
                Leave(s, PatchRefresh.Unchecked, $"{u.Plugin}, the plugin it updates, is {(own == null ? "not in your mods any more" : "off")}",
                    $"turn {u.Plugin} on again, or turn this patch off: the game does not start while a plugin it needs is missing");
                return;
            }
            var ownSha = Ledger.Sha256(own.FullPath);
            if (ownSha == null) { Leave(s, PatchRefresh.Unchecked, $"{u.Plugin} could not be read just now", ReadAgain); return; }
            var same = ownSha.Equals(u.OldSha, StringComparison.OrdinalIgnoreCase);
            if (!same && !Path.GetFullPath(own.FullPath).Equals(Path.GetFullPath(u.Target), StringComparison.OrdinalIgnoreCase))
            {
                Leave(s, PatchRefresh.Unchecked, $"the game takes {u.Plugin} from {DarkFace.ModWords(own.Layer)} now, and this patch was made for the one in '{u.Mod}'", $"if that is how you want it, {redo}");
                return;
            }
            if (Changing.FirstOrDefault(y => y.Row.Plugin.Equals(u.Plugin, StringComparison.OrdinalIgnoreCase)) is { } moving)
            {
                AfterOthers(s, $"it was made from '{moving.Row.Mod}', which this refresh changes");
                return;
            }
            if (u.From is not { } from)
            {
                if (!same) No($"your copy of {u.Plugin} has changed since, and Concord 0.2.4 and older did not note what else the patch was made from");
                else Leave(s, PatchRefresh.Unchecked, $"your copy of {u.Plugin} is the one it was made from. Concord 0.2.4 and older did not note the rest, so Concord cannot plan it again", "to have it checked from now on, " + redo);
                TooEarly();
                return;
            }
            foreach (var (file, sha, what) in new[] { (u.Update, (string?)null, "the new version"), (from.Old, from.OldSha, "the old version"), (from.Map, null, "the FormID map") })
            {
                if (file == null) continue;
                var now = File.Exists(file) ? Ledger.Sha256(file) : null;
                // the old version is what tells an update from the player's own edit: another file in its place would make every update look like an edit
                var why = !File.Exists(file) ? $"{what} it was made from is gone ({file})" : now == null ? $"{what} it was made from could not be read ({file})"
                    : sha != null && !now.Equals(sha, StringComparison.OrdinalIgnoreCase) ? $"{what} it was made from is another file now ({file})"
                    : file == u.Update && now.Equals(from.OldSha, StringComparison.OrdinalIgnoreCase) ? $"the new version it was made from is the old one again ({file})" : null;
                if (why == null) continue;
                if (same) Leave(s, PatchRefresh.Unchecked, $"{why}, so Concord cannot plan it again. Your copy of {u.Plugin} is still the one it was made from", $"put that file back, or {redo}");
                else No($"your copy of {u.Plugin} has changed, and {why}", $"put that file back, or {redo}");
                TooEarly();
                return;
            }

            PuPlan plan;
            PuPlugin was;
            PluginUpdate.Inputs x;
            try
            {
                x = PluginUpdate.Compare(own.FullPath, u.Update, from.Old, from.Map);
                plan = PluginUpdate.Plan(x, "patch", s.Row.Plugin, from.Esl);
                was = PuPlugin.Read(s.File);
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException) { Leave(s, PatchRefresh.Unchecked, $"it could not be planned again: {e.Message.TrimEnd('.')}", ReadAgain); return; }
            if (plan.Bytes.Length > 0 && PluginUpdateApply.Sha(plan.Bytes).Equals(u.Sha, StringComparison.OrdinalIgnoreCase)) { TooEarly(); return; }

            var added = was.Records.Where(r => r.Index >= was.Masters.Count).ToList();
            // what the update could not carry over from the first day on is no reason: only a record this patch holds is
            var holds = was.Records.Select(r => was.KeyOf(r.FormId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool Holds(PuRefusal r) => x.Report.Rows.FirstOrDefault(w => w.Sig == r.Sig && w.Upstream == r.Upstream)?.Ours is { Length: > 0 } ours
                ? holds.Contains(ours.Contains(':') ? ours : $"{x.Ours.Name}:{ours}")
                : r.Upstream.Contains(':') && holds.Contains(r.Upstream) || r.EditorId is { Length: > 0 } id && added.Any(a => id.Equals(a.EditorId, StringComparison.OrdinalIgnoreCase));
            string Refusal(PuRefusal r) => $"{r.Sig} {r.EditorId ?? r.Upstream}: {r.Why}";
            var stuck = plan.Refused.Where(Holds).Select(Refusal).ToList();
            if (plan.Bytes.Length == 0)
            {
                if (x.Old == null || x.Ours.Localized || x.New.Localized) { No("Concord cannot write this update any more: " + string.Join("; ", plan.Notes.DefaultIfEmpty("no old version"))); return; }
                if (stuck.Count > 0) { No($"its records cannot be carried over any more ({stuck[0]})"); return; }
                if (added.Count > 0) { No($"your copy of {u.Plugin} seems to have everything now, but this patch adds {added.Count} new record(s) your saves may use"); return; }
                if (_active.FirstOrDefault(a => a.Path != "" && !a.Name.Equals(s.Row.Plugin, StringComparison.OrdinalIgnoreCase) && Masters(a.Path).Contains(s.Row.Plugin, StringComparer.OrdinalIgnoreCase)) is { } needs)
                {
                    Leave(s, PatchRefresh.NotNeeded, $"your copy of {u.Plugin} has all of it by itself now, but {needs.Name} still needs this plugin to start the game",
                        $"it does no harm where it is. If you take {needs.Name} out, check once more");
                    return;
                }
                m.Set.Add(new PatchFileJob(s.Row.Plugin, false, u.Sha, null));
                foreach (var f in new[] { PluginUpdateApply.ManifestName, "meta.ini" })
                    if (Ledger.Sha256(Path.Combine(s.ModDir, f)) is { } sha) m.Set.Add(new PatchFileJob(f, false, sha, null));
                var done = Json.Clone(u);
                done.Outcome = "taken out by a refresh " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                m.Set.Add(Record(PluginUpdateApply.FileOf(_ws.StateDir, u.Id), AsJson(done)));
                Write(m, "remove", PatchRefresh.NotNeeded, $"your copy of {u.Plugin} has all of it by itself now", $"plugin update patch '{s.Row.Mod}' taken out: {u.Plugin} has its values by itself now");
                s.Use = null;
                SharedMore(m, _ => null);
                return;
            }
            if (PluginUpdate.Verify(plan.Bytes, plan).Problems is { Count: > 0 } bad) { Leave(s, PatchRefresh.Unchecked, $"the new patch did not read back right: {bad[0]}"); return; }
            var next = PuPlugin.Read(plan.Bytes, s.File);
            // a new record's number is in the player's saves: it stays the same one for good
            foreach (var r in added)
                if (next.ByFormId.GetValueOrDefault((uint)next.Masters.Count << 24 | r.Local) is not { } n || n.Sig != r.Sig ||
                    !(r.EditorId is { Length: > 0 } ? string.Equals(r.EditorId, n.EditorId, StringComparison.OrdinalIgnoreCase) : Data(r).SequenceEqual(Data(n))))
                {
                    No($"the new record {r.EditorId ?? r.Local.ToString("X6")} would get another number or be left out, and your saves may use it");
                    return;
                }
            var keys = next.Records.Select(r => next.KeyOf(r.FormId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var lost = was.Records.Where(r => r.Index < was.Masters.Count && !keys.Contains(was.KeyOf(r.FormId))).ToList();
            if (lost.Count > 0 && stuck.Count > 0) { No($"{lost.Count} of its records cannot be carried over any more ({stuck[0]})"); return; }
            if (!same && !ownSha.Equals(PluginUpdateApply.Sha(x.New.Bytes), StringComparison.OrdinalIgnoreCase))
                s.Row.Notes.Add($"did you install a newer version of {u.Plugin} than the one this patch was made with ({u.Update})? Then do not refresh: take this patch out with Undo on the page Maintenance ('concord plugin undo {u.Id}')");
            foreach (var r in plan.Refused.OrderByDescending(Holds).Take(5)) s.Row.Notes.Add("not in the patch, look at it by hand: " + Refusal(r));

            var session = Json.Clone(u);
            (session.Sha, session.OldSha, session.Target, session.Mod) = (PluginUpdateApply.Sha(plan.Bytes), ownSha, own.FullPath, own.Layer);
            (session.Updated, session.Added) = (plan.Writes.Count(w => w.Status == "stale"), plan.Writes.Count(w => w.Status == "missing"));
            session.FormIds = [.. plan.Writes.Select(w => w.FormId)];
            session.From = new PuSource { UpdateSha = PluginUpdateApply.Sha(x.New.Bytes), Old = from.Old, OldSha = from.OldSha, Map = from.Map, MapSha = from.Map == null ? null : Ledger.Sha256(from.Map), Esl = from.Esl };
            m.Set.Add(new PatchFileJob(s.Row.Plugin, false, u.Sha, plan.Bytes));
            m.Set.Add(new PatchFileJob(PluginUpdateApply.ManifestName, false, Ledger.Sha256(Path.Combine(s.ModDir, PluginUpdateApply.ManifestName)), Encoding.UTF8.GetBytes(Json.Serialize(session))));
            m.Set.Add(Record(PluginUpdateApply.FileOf(_ws.StateDir, u.Id), AsJson(session)));
            s.Row.Items = [.. plan.Writes.Select(w => $"{(w.Status == "missing" ? "new" : "updated")}: {w.Sig} {w.EditorId ?? w.FormId}").Take(20)];
            var why2 = !same ? $"your copy of {u.Plugin} has changed since" : session.From.UpdateSha != from.UpdateSha ? $"the new version it was made from is another file now ({u.Update})"
                : session.From.MapSha != from.MapSha ? "the FormID map has changed since" : "this Concord writes it another way";
            Write(m, "rebuild", PatchRefresh.SourceChanged, why2, $"plugin update patch '{s.Row.Mod}' written again: {session.Updated} record(s) updated, {session.Added} new");
            s.Use = Path.Combine(_staged, $"update-{_more.IndexOf(m)}", s.Row.Plugin);
            Directory.CreateDirectory(Path.GetDirectoryName(s.Use)!);
            File.WriteAllBytes(s.Use, plan.Bytes);
            TooEarly();

            SharedMore(m, p => p.FileOf(u.Plugin) is not { } there || !p.Plugins.Value.Contains(u.Plugin) ? $"{u.Plugin} is not on there. {Choose}"
                : !string.Equals(Hash(there), ownSha, StringComparison.OrdinalIgnoreCase) ? $"{u.Plugin} is another file there, from another mod. {Choose}"
                : next.Masters.FirstOrDefault(n => !p.Plugins.Value.Contains(n)) is { } lacks ? $"the new one needs {lacks}, which is not on there. {Choose}" : null);

            static IEnumerable<string> Data(PuRecord r) => r.Fields.Select(f => f.Name + Convert.ToHexString(f.Data));

            void TooEarly()
            {
                var row = s.Row;
                var late = Masters(s.File).Where(n => _active.FindIndex(a => a.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) > s.At).ToList();
                if (s.At == int.MaxValue || late.Count == 0) return;
                var (why, move) = ($"{late[^1]} loads after it, and it needs that plugin", $"move '{row.Plugin}' below {late[^1]} in MO2; Concord does not change your load order");
                if (row.State == PatchRefresh.Right) (row.State, row.Why, row.Blocked) = (PatchRefresh.TooEarly, why, move);
                else row.Notes.Add($"it also loads too early: {why}. Move '{row.Plugin}' below {late[^1]} in MO2");
            }
        }
    }
}
