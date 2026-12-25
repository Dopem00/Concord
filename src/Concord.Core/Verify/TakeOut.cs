using System.Text.RegularExpressions;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

/// <summary>"Take this mod out": what depends on a mod in the list, and what it leaves in one save. Nothing is written and
/// the save is only read. The list side comes from the profile and the files as they are now; only the scripts of other
/// mods come from the last scan.</summary>
public static partial class TakeOut
{
    public const string AnswerNothing = "Nothing found in the save.";
    public const string AnswerLeaves = "Leaves these things behind.";
    public const string AnswerDoNot = "Do not just turn it off: the game's start or other mods use it. The reasons are below.";

    /// <summary>What the player sees on loading a save whose plugin is gone, whatever else was found.</summary>
    public const string ContentMissing = "If you load it without the mod, the game says that content is missing and asks you to go on.";

    private const int MaxLines = 200, MaxNames = 12;

    /// <summary>Kinds whose editor id nobody writes into a settings file; they are counted, not read.</summary>
    private static readonly HashSet<uint> Unnamed = new[] { "REFR", "ACHR", "PGRE", "PHZD", "PMIS", "LAND", "NAVM", "INFO" }.Select(EspRecords.Sig).ToHashSet();

    /// <summary>Program files that read other mods' settings files: without them those files do nothing.</summary>
    private static readonly (string Dll, string Name, Func<string, bool> Reads)[] Readers =
    [
        ("po3_spellperkitemdistributor.dll", "Spell Perk Item Distributor", f => f.EndsWith("_distr.ini", StringComparison.Ordinal)),
        ("po3_keyworditemdistributor.dll", "Keyword Item Distributor", f => f.EndsWith("_kid.ini", StringComparison.Ordinal)),
        ("po3_baseobjectswapper.dll", "Base Object Swapper", f => f.EndsWith("_swap.ini", StringComparison.Ordinal)),
        ("po3_formlistmanipulator.dll", "FormList Manipulator", f => f.EndsWith("_flm.ini", StringComparison.Ordinal)),
        ("skypatcher.dll", "SkyPatcher", InSkyPatcher),
    ];

    private static bool InSkyPatcher(string f) => f.StartsWith("skse/plugins/skypatcher/", StringComparison.Ordinal) && f.EndsWith(".ini", StringComparison.Ordinal);
    private static bool HoldsLines(string f) => InSkyPatcher(f) || !f.Contains('/') && Readers.Any(r => r.Reads(f));

    /// <summary>One record a plugin of the mod adds: its signature, its editor id, and the name the game shows ("" = none, or
    /// a number into the plugin's string files).</summary>
    private readonly record struct Own(string Sig, string Name, string Title = "");

    /// <param name="save">The .ess to read; null = the list side alone.</param>
    /// <param name="scriptsFile">The scan's scripts.jsonl; missing = other mods' scripts are not checked, and it says so.</param>
    public static TakeOutReport Build(Profile profile, string mod, string? save, string? scriptsFile, RunLog? log = null)
    {
        var inst = profile.Instance;
        var entry = profile.ModList().FirstOrDefault(m => !m.Separator && m.Name.Equals(mod.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"no mod \"{mod}\" in this profile's list");
        if (entry.Unmanaged) throw new InvalidOperationException($"\"{entry.Name}\" is part of the game folder; Mod Organizer does not switch it");
        var folder = Path.Combine(inst.ModsDir, entry.Name);
        if (!Directory.Exists(folder)) throw new InvalidOperationException($"the folder of \"{entry.Name}\" is not there: {folder}");
        var r = new TakeOutReport { Mod = entry.Name, Taken = DateTime.Now.ToString("s"), Enabled = entry.Enabled };

        var v = VirtualData.Build(profile, log ?? new RunLog { Quiet = true });
        r.NotRead.AddRange(v.Warnings);
        var side = new ListSide(r, v, profile, folder);
        side.Plugins();
        side.Files();
        side.Settings();
        side.Scripts(scriptsFile);
        side.PatchNames();
        if (save != null) SaveSide(r, v, side, save);
        r.NotRead = r.NotRead.Distinct().ToList();
        NotChecked(r);
        Decide(r, side.Whole);
        return r;
    }

    private sealed class ListSide(TakeOutReport r, VirtualData v, Profile profile, string folder)
    {
        private readonly Dictionary<string, string> own = new(StringComparer.OrdinalIgnoreCase);   // path in Data -> this mod's file or archive
        private readonly HashSet<string> leaving = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> active = VirtualData.ActivePluginsInOrder(profile, v);
        public readonly Dictionary<string, Dictionary<uint, Own>> Records = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Scripts no other mod has: the game loses them with the mod.</summary>
        public readonly HashSet<string> LostScripts = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>The mod's SKSE program files nobody else has.</summary>
        public readonly List<(string Name, string Path)> Dlls = [];
        /// <summary>False = a folder or an archive of the mod did not open, so its scripts may be more than these.</summary>
        public bool Whole = true;

        private bool Mine(string layer) => layer.Equals(r.Mod, StringComparison.OrdinalIgnoreCase);
        private Provider? Other(string key) => v.Files.GetValueOrDefault(key)?.LastOrDefault(p => !Mine(p.Layer));

        public void Plugins()
        {
            foreach (var f in Directory.EnumerateFiles(folder).Where(EspHeader.IsPlugin).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(f);
                var other = Other(Paths.Norm(name))?.Layer;
                r.Plugins.Add(new TakeOutPlugin(name, active.Contains(name, StringComparer.OrdinalIgnoreCase), other == null, other == null ? null : Layer(other)));
                if (other != null) continue;
                leaving.Add(name);
                Records[name] = OwnRecords(f, name);
            }
            // whoever stays on and has a master that leaves cannot load, and whoever needs that one cannot either
            var masters = new List<(string Plugin, string Layer, List<string> Masters)>();
            foreach (var p in active.Where(p => !leaving.Contains(p)))
            {
                if (Other(Paths.Norm(p)) is not { } at) continue;
                try { masters.Add((p, at.Layer, EspHeader.Read(at.FullPath).Masters)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { r.NotRead.Add($"what {p} needs: {e.Message}"); }
            }
            var stopped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var again = true; again;)
            {
                again = false;
                foreach (var (p, layer, ms) in masters)
                {
                    if (stopped.Contains(p)) continue;
                    var direct = ms.Where(leaving.Contains).ToList();
                    var through = direct.Count > 0 ? null : ms.FirstOrDefault(stopped.Contains);
                    if (direct.Count == 0 && through == null) continue;
                    stopped.Add(p);
                    again = true;
                    var kind = XfixCommon.IsGenerated(p) ? "made by a tool"
                        : layer.StartsWith("Concord - ", StringComparison.OrdinalIgnoreCase) || (layer + " " + p).Contains("patch", StringComparison.OrdinalIgnoreCase) ? "patch" : "plugin";
                    r.Needs.Add(new TakeOutNeed(p, Layer(layer), through == null ? direct : [through], through, kind));
                }
            }
            if (r.Needs.Count == 0) return;
            var one = r.Needs.Count == 1;
            r.Blockers.Add($"The game does not start while a plugin's master is missing, and {Some(r.Needs.Select(n => n.Plugin).ToList())} " +
                $"{(one ? "needs" : "need")} {Some(leaving.Where(l => r.Needs.Any(n => n.Needs.Contains(l, StringComparer.OrdinalIgnoreCase))).ToList())}. Switch {(one ? "that plugin" : "those plugins")} off too.");
        }

        /// <summary>The records the plugin adds itself (a changed record of another plugin stays that plugin's).</summary>
        private Dictionary<uint, Own> OwnRecords(string file, string name)
        {
            var d = new Dictionary<uint, Own>();
            try
            {
                var head = EspHeader.Read(file);
                var (masters, words) = (head.Masters.Count, (head.Flags & EspHeader.FlagLocalized) == 0);
                var ok = EspRecords.Headers(file, (sig, _, id) => { if (id >> 24 >= masters) d[id & 0xFFFFFF] = new Own(EspRecords.SigName(sig), ""); });
                ok &= EspRecords.Walk(file, sig => !Unnamed.Contains(sig), rec =>
                {
                    if (rec.FormId >> 24 >= masters) d[rec.FormId & 0xFFFFFF] = 
                        new Own(rec.Signature, rec.Text(EspRecords.Sig("EDID")), words && rec.Sub(EspRecords.Sig("FULL")) is { } t ? Clash.ClashFields.Decode(t.Span)?.Trim() ?? "" : "");
                });
                if (!ok) r.NotRead.Add($"{name}: its records could not be read to the end");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { r.NotRead.Add($"{name}: {e.Message}"); }
            return d;
        }

        public void Files()
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            foreach (var f in Directory.EnumerateFiles(folder, "*", opts))
            {
                var key = Paths.Norm(Path.GetRelativePath(folder, f));
                if (key != "meta.ini" && !key.EndsWith(".mohidden", StringComparison.Ordinal)) own[key] = f;
            }
            // the listing above passes by what does not open; that is said here
            foreach (var d in Directory.EnumerateDirectories(folder, "*", opts))
                try { _ = Directory.EnumerateFileSystemEntries(d).Any(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    r.NotRead.Add($"the folder {Path.GetRelativePath(folder, d)} of this mod: Windows did not open it");
                    Whole = false;
                }
            // the archives that still load afterwards: by a plugin that stays, or (loaded by no plugin) by the game's INI
            var loaded = v.LoadedArchives.Select(a => Paths.Norm(Path.GetFileName(a.Path))).ToList();
            var still = VirtualData.ArchiveOrder([], active.Where(p => !leaving.Contains(p)), loaded)
                .Concat(loaded.Except(VirtualData.ArchiveOrder([], active, loaded))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool Lost(string path) => !still.Contains(Path.GetFileName(path));
            var mine = r.Enabled
                ? v.LoadedArchives.Where(a => Mine(a.Layer)).Select(a => a.Path).ToList()
                : VirtualData.ArchiveOrder([], r.Plugins.Select(p => p.Name), own.Keys.Where(k => !k.Contains('/') && k.EndsWith(".bsa", StringComparison.Ordinal)).ToList()).Select(k => own[k]).ToList();
            foreach (var a in mine)
                foreach (var e in Entries(a)) own.TryAdd(e, a);
            // another mod's archive of the same name takes its place while something still loads that name
            var instead = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in mine.Where(a => !Lost(a)))
                if (Other(Paths.Norm(Path.GetFileName(a))) is { } o)
                    foreach (var e in Entries(o.FullPath)) instead[e] = o.Layer;

            var replaced = new List<(string, string)>();
            var gone = new List<(string, string)>();
            void Take(string key, bool wins)
            {
                if (Note(key)) return;
                var after = v.Files.GetValueOrDefault(key)?.LastOrDefault(p => !Mine(p.Layer) && (p.Loose || !Lost(p.FullPath)))?.Layer ?? instead.GetValueOrDefault(key);
                if (after != null) { if (wins) replaced.Add((Layer(after), key)); return; }
                gone.Add((Kind(key), key));
                if (key.StartsWith("scripts/", StringComparison.Ordinal) && key.EndsWith(".pex", StringComparison.Ordinal) && key.IndexOf('/', 8) < 0)
                    LostScripts.Add(key[8..^4]);
                if (IsDll(key) && own.TryGetValue(key, out var at)) Dlls.Add((key[13..], at));
            }
            foreach (var key in own.Keys) Take(key, v.Winner(key) is { } w && Mine(w.Layer));
            foreach (var (layer, path) in v.LoadedArchives.Where(a => !Mine(a.Layer) && Lost(a.Path)))
            {
                r.Leans.Add(new TakeOutLean(Layer(layer), "its archive loads only through a plugin of this mod", 1, [Path.GetFileName(path)], false));
                foreach (var e in Entries(path)) if (!own.ContainsKey(e)) Take(e, true);
            }
            r.Replaced = Grouped(replaced);
            r.Gone = Grouped(gone);
        }

        private List<string> Entries(string archive)
        {
            try { return Bsa.Open(archive).Entries.Select(e => Paths.Norm(e.Path)).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                r.NotRead.Add($"the archive {Path.GetFileName(archive)}: {e.Message}");
                if (own.ContainsValue(archive)) Whole = false;
                return [];
            }
        }

        private static List<TakeOutFiles> Grouped(IEnumerable<(string Who, string File)> rows) =>
            rows.GroupBy(x => x.Who, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new TakeOutFiles(g.Key, g.Count(), g.Select(x => x.File).Order(StringComparer.Ordinal).Take(3).ToList())).ToList();

        /// <summary>A read-me, a picture or an installer's page at the top of a mod: nothing the game reads.</summary>
        private static bool Note(string key) => key.StartsWith("fomod/", StringComparison.Ordinal)
            || !key.Contains('/') && Path.GetExtension(key) is ".txt" or ".md" or ".jpg" or ".jpeg" or ".png" or ".pdf" or ".html" or ".url";

        private static string Kind(string key) => key.IndexOf('/') is var i && i < 0
            ? Path.GetExtension(key) switch { ".esp" or ".esm" or ".esl" => "plugins", ".bsa" => "archives", _ => "other files" }
            : key[..i] switch
            {
                "textures" => "textures", "meshes" => "models", "scripts" => "scripts", "sound" or "music" => "sounds",
                "interface" => "menus and texts", "skse" => "SKSE files", _ => "other files",
            };

        /// <summary>Lines of other mods (SPID, KID, Base Object Swapper, FormList Manipulator, SkyPatcher) that name a
        /// leaving plugin or a record it adds; and, when the mod is the reader of such files, the mods that have them.</summary>
        public void Settings()
        {
            foreach (var (dll, name, reads) in Readers.Where(x => Dlls.Any(d => d.Name == x.Dll)))
            {
                var users = Grouped(v.Files.Where(f => (InSkyPatcher(f.Key) || !f.Key.Contains('/')) && reads(f.Key) && !Mine(f.Value[^1].Layer)).Select(f => (Layer(f.Value[^1].Layer), f.Key)));
                if (users.Count == 0) continue;
                r.Leans.AddRange(users.Select(u => new TakeOutLean(u.Name, $"{name} reads its settings files; without it they do nothing", u.Count, u.Examples, true)));
                r.Blockers.Add($"{Some(users.Select(u => u.Name).ToList())} {(users.Count == 1 ? "has" : "have")} settings files that only {name} reads.");
            }
            if (leaving.Count == 0) return;
            // "Big Lib.esm" and "My-Lib.esm" are not Lib.esm; "0x800 - Lib.esm", "A.esp, Lib.esm" and "|-Lib.esm" are
            var plugins = leaving.Select(p => (Name: p, Find: new Regex(@"(?<![\w.]|[\w)\]!'&] +|[\w)\]]-)" + Regex.Escape(p) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToList();
            var names = Records.Values.SelectMany(d => d.Values).Select(o => o.Name).Where(n => n.Length >= 4).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, providers) in v.Files.Where(f => HoldsLines(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var p = providers[^1];
                if (Mine(p.Layer)) continue;
                if (!p.Loose) { r.NotRead.Add($"{key} ({p.Layer}): it is inside an archive"); continue; }
                List<string> lines;
                try { lines = LiveFile.ReadLines(p.FullPath, out _); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.NotRead.Add($"{key} ({p.Layer}): {e.Message}"); continue; }
                for (var i = 0; i < lines.Count; i++)
                {
                    var t = lines[i].Trim();
                    if (t.Length == 0 || t[0] is ';' or '#' || t.StartsWith("//", StringComparison.Ordinal)) continue;
                    var hit = plugins.FirstOrDefault(x => x.Find.IsMatch(t)).Name ?? (names.Count == 0 ? null : Regex.Matches(t, @"\w+").Select(m => m.Value).FirstOrDefault(names.Contains));
                    if (hit == null) continue;
                    r.LinesTotal++;
                    if (r.Lines.Count < MaxLines) r.Lines.Add(new TakeOutLine(key, Layer(p.Layer), i + 1, t.Length > 200 ? t[..200] + "..." : t, hit));
                }
            }
        }

        /// <summary>Other mods' scripts that are built on, call or name a script the game loses (from the scan).</summary>
        public void Scripts(string? file)
        {
            if (LostScripts.Count == 0) return;
            if (file == null || !File.Exists(file))
            {
                r.NotRead.Add("whether other mods' scripts need this mod's scripts: the list has not been scanned yet. Scan it, then look again");
                return;
            }
            var all = Json.ReadLines<ScriptSummary>(file);
            var known = all.Where(s => Mine(s.Layer)).ToList();
            if (known.Count == 0)
                r.NotRead.Add(r.Enabled ? $"which of its scripts call its program file: this mod's scripts are not in the last scan ({File.GetLastWriteTime(file):yyyy-MM-dd HH:mm})"
                    : "which of its scripts call its program file: a scan reads only the mods that are on");
            var natives = known.Where(s => s.Natives?.Count > 0).Select(s => s.Name).Where(LostScripts.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var rows = new List<(bool Hard, string Mod, string What, string Script)>();
            foreach (var s in all)
            {
                // only a script the game takes from that mod today
                if (Mine(s.Layer) || v.Winner($"scripts/{s.Name.ToLowerInvariant()}.pex")?.Layer.Equals(s.Layer, StringComparison.OrdinalIgnoreCase) != true) continue;
                if (s.Parent is { } parent && LostScripts.Contains(parent)) rows.Add((true, s.Layer, "its scripts are built on this mod's scripts", $"{s.Name} on {parent}"));
                else if (s.Needs.FirstOrDefault(natives.Contains) is { } n) rows.Add((true, s.Layer, "its scripts call this mod's program file", $"{s.Name} through {n}"));
                else if (s.Needs.FirstOrDefault(LostScripts.Contains) is { } u) rows.Add((false, s.Layer, "its scripts name this mod's scripts", $"{s.Name} names {u}"));
            }
            r.Leans.AddRange(rows.GroupBy(x => (x.Hard, x.Mod, x.What)).OrderByDescending(g => g.Key.Hard).ThenByDescending(g => g.Count()).ThenBy(g => g.Key.Mod, StringComparer.OrdinalIgnoreCase)
                .Select(g => new TakeOutLean(Layer(g.Key.Mod), g.Key.What, g.Count(), g.Select(x => x.Script).Take(3).ToList(), g.Key.Hard)));
            var mods = rows.Where(x => x.Hard).Select(x => Layer(x.Mod)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            if (mods.Count > 0) r.Blockers.Add($"Scripts of {Some(mods)} need its scripts. Some mods can do without; Concord cannot tell which.");
        }

        public void PatchNames()
        {
            static string Bare(string s) => " " + Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim() + " ";
            var name = Bare(r.Mod);
            if (name.Length < 7) return;
            var known = r.Needs.Select(n => n.Mod).ToHashSet(StringComparer.OrdinalIgnoreCase);
            r.PatchesByName = profile.ModList().Where(m => m.Enabled && !m.Separator && !Mine(m.Name) && !known.Contains(m.Name))
                .Where(m => Bare(m.Name) is var b && b.Contains(name, StringComparison.Ordinal) && (b.Contains(" patch", StringComparison.Ordinal) || b.StartsWith(" concord ", StringComparison.Ordinal)))
                .Select(m => m.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    private static bool IsDll(string key) => key.StartsWith("skse/plugins/", StringComparison.Ordinal) && key.EndsWith(".dll", StringComparison.Ordinal) && key.IndexOf('/', 13) < 0;

    private static string Layer(string layer) => layer switch
    {
        VirtualData.GameLayer => "the game's own files",
        VirtualData.OverwriteLayer => "MO2's Overwrite folder",
        _ => layer,
    };

    private static string Some(IReadOnlyList<string> names) =>
        names.Count switch
        {
            0 or 1 => string.Concat(names),
            2 or 3 => $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}",
            _ => $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more",
        };

    private static void NotChecked(TakeOutReport r)
    {
        var n = r.NotChecked;
        if (r.Save is { Opened: true })
        {
            n.Add("Who carries which item. The save only shows that it knows the item.");
            n.Add("Whether a quest is running, done or stopped.");
            n.Add("Things made while playing, such as a camp you set up or enchanted gear. Concord does not tell which mod each one came from.");
            n.Add("Changes in records of the game or of other mods that came about through this mod.");
            n.Add("Values stored under a name alone, and what other mods' program files keep about this mod.");
            if (r.Plugins.Any(p => p.StaysFrom != null))
                n.Add($"What differs between the two copies of {Some(r.Plugins.Where(p => p.StaysFrom != null).Select(p => p.Name).ToList())}.");
        }
        n.Add("Whether another mod's program file needs this mod.");
        n.Add("Settings files other than those of SPID, KID, Base Object Swapper, FormList Manipulator and SkyPatcher.");
    }

    private static void Decide(TakeOutReport r, bool whole)
    {
        var s = r.Save;
        if (r.Blockers.Count > 0) (r.Answer, r.AnswerLine) = ("do-not", AnswerDoNot);
        else if (s == null) r.AnswerLine = "No save was read, so there is no answer about a save. What the list shows is below.";
        else if (!s.Opened) r.AnswerLine = "The save could not be read, so there is no answer about it. What the list shows is below.";
        else if (s.Found) (r.Answer, r.AnswerLine) = ("leaves", AnswerLeaves);
        else if (!s.Complete) r.AnswerLine = "Part of the save could not be read, so there is no answer. Nothing was found in the rest.";
        else if (!whole) r.AnswerLine = "Part of the mod could not be read, so there is no answer. Nothing was found of the rest.";
        else (r.Answer, r.AnswerLine) = ("nothing", AnswerNothing);
    }
}
