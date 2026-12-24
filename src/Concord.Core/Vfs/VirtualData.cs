using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Vfs;

/// <summary>Where one Data-relative path comes from: a loose file in a layer, or a file inside an archive.</summary>
public sealed record Provider(string Layer, bool Loose, string FullPath, string? Archive);

/// <summary>The virtual Data folder MO2 builds for a profile.
/// Layers, lowest first: the game's own Data folder, every enabled mod by priority, then overwrite.
/// Precedence: a loose file always beats an archived one; among loose files the higher layer wins; among archives the
/// one loaded later (its plugin later in the load order) wins. houseCARL remains the authority for edge cases; this is
/// the fast in-process model the core needs for inventory, fingerprints and dependencies.</summary>
public sealed class VirtualData
{
    public const string GameLayer = "<game Data>", OverwriteLayer = "<overwrite>";

    /// <summary>Normalised path -> providers, lowest precedence first; the LAST entry is the winner.</summary>
    public Dictionary<string, List<Provider>> Files { get; } = new(StringComparer.Ordinal);
    /// <summary>Layer name -> its folder on disk.</summary>
    public Dictionary<string, string> LayerDirs { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Archives that are loaded, in load order, with the layer that provides each.</summary>
    public List<(string Layer, string Path)> LoadedArchives { get; } = [];
    public List<string> Warnings { get; } = [];
    /// <summary>The baked face files hidden in MO2 (….mohidden), layer by layer; no other hidden file is kept.</summary>
    public List<(string Rel, Provider File)> HiddenFaces { get; } = [];

    /// <summary>The workspace cache folder that keeps the archive indexes (<see cref="ArchiveIndexCache"/>); set when a
    /// workspace opens. Null: every archive's index is read from the archive.</summary>
    public static string? IndexCacheDir { get; set; }

    public Provider? Winner(string rel) => Files.TryGetValue(Paths.Norm(rel), out var l) && l.Count > 0 ? l[^1] : null;

    public static VirtualData Build(Profile profile, RunLog? log = null)
    {
        var inst = profile.Instance;
        // without the game's own Data every later count (masters, scripts, DLLs) is wrong: one clear stop instead
        if (!Directory.Exists(inst.DataDir))
            throw new DirectoryNotFoundException($"the game folder from ModOrganizer.ini (gamePath = {inst.GamePath}) has no " +
                "Data folder - fix the game path in MO2 (Settings > General), then run the command again");
        var v = new VirtualData();
        var layers = new List<(string Name, string Dir)> { (GameLayer, inst.DataDir) };
        layers.AddRange(profile.EnabledModsLowToHigh().Select(m => (m, Path.Combine(inst.ModsDir, m))));
        layers.Add((OverwriteLayer, inst.OverwriteDir));

        // 1. loose files: every layer's folder is listed in parallel (disk-bound), then merged low -> high, so the
        //    providers keep their precedence order
        var archivesByName = new Dictionary<string, (string Layer, string Path)>(StringComparer.OrdinalIgnoreCase);
        var listed = new List<(string Key, string Full)>?[layers.Count];
        var hidden = new List<(string Key, string Full)>?[layers.Count];
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        using (var meter = RunLog.Counting(log, "listing the mod folders", layers.Count, "folders"))
        Parallel.For(0, layers.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, i =>
        {
            var (name, dir) = layers[i];
            if (!Directory.Exists(dir)) { meter.Tick(); return; }
            var files = new List<(string, string)>();
            foreach (var full in Directory.EnumerateFiles(dir, "*", opts))
            {
                var key = Paths.Norm(Path.GetRelativePath(dir, full));
                if (name != GameLayer && key is "meta.ini") continue;
                if (key.EndsWith(".mohidden")) // hidden in MO2: not part of the virtual Data folder
                {
                    if (key.Contains("/facegendata/", StringComparison.Ordinal)) (hidden[i] ??= []).Add((key, full));
                    continue;
                }
                files.Add((key, full));
            }
            listed[i] = files;
            meter.Tick();
        });
        for (var i = 0; i < layers.Count; i++)
        {
            var (name, dir) = layers[i];
            v.LayerDirs[name] = dir;
            if (listed[i] is not { } files)
            {
                if (name != OverwriteLayer) v.Warnings.Add($"layer folder missing: {name} ({dir})");
                continue;
            }
            foreach (var (key, full) in hidden[i] ?? []) v.HiddenFaces.Add((key, new Provider(name, true, full, null)));
            foreach (var (key, full) in files)
            {
                if (!v.Files.TryGetValue(key, out var list)) v.Files[key] = list = [];
                list.Add(new Provider(name, true, full, null));
                if (!key.Contains('/') && key.EndsWith(".bsa")) archivesByName[key] = (name, full); // later layer wins
            }
        }

        // 2. which archives load: one per active plugin ("<stem>.bsa", "<stem> - *.bsa"), plus the INI archive lists
        var order = ArchiveOrder(IniArchives(profile), ActivePluginsInOrder(profile, v), archivesByName.Keys);

        // 3. archived files: low -> high archive order, all of them BELOW every loose file; an archive's index comes from
        //    the workspace cache unless the archive changed
        var index = order.Count > 0 && IndexCacheDir is { } cacheDir ? ArchiveIndexCache.Load(cacheDir) : null;
        using var archiveMeter = order.Count > 0 ? RunLog.Counting(log, "reading the archive indexes", order.Count, "archives") : null;
        foreach (var bsaName in order)
        {
            archiveMeter!.Tick();
            var (layer, path) = archivesByName[bsaName];
            v.LoadedArchives.Add((layer, path));
            string[] entries;
            try { entries = index?.Paths(path) ?? Bsa.Open(path).Entries.Select(e => e.Path).ToArray(); }
            catch (Exception e) { v.Warnings.Add($"unreadable archive {path}: {e.Message}"); continue; }
            foreach (var entry in entries)
            {
                if (!v.Files.TryGetValue(entry, out var list)) v.Files[entry] = list = [];
                var firstLoose = list.FindIndex(p => p.Loose);
                var prov = new Provider(layer, false, path, entry);
                if (firstLoose < 0) list.Add(prov);
                else
                {
                    // insert after other archive providers but before any loose file (loose always wins)
                    list.Insert(firstLoose, prov);
                }
            }
        }
        index?.Save();
        log?.Info($"virtual Data: {v.Files.Count:N0} paths, {v.LoadedArchives.Count} archives loaded");
        return v;
    }

    /// <summary>The archives that load, in order: the INI archive lists first, then per active plugin "&lt;stem&gt;.bsa" and
    /// "&lt;stem&gt; - textures.bsa" - the only two names SSE loads for a plugin (libloot's rule for tes5se; "Plugin -
    /// Extra.bsa" loads only from the INI list). archives: the lower-case file names at the Data root. The archives are
    /// indexed by stem once, so this is one lookup per plugin, not plugins x archives.</summary>
    public static List<string> ArchiveOrder(IEnumerable<string> iniArchives, IEnumerable<string> activePlugins, ICollection<string> archives)
    {
        var known = new HashSet<string>(archives, StringComparer.OrdinalIgnoreCase);
        // "a.bsa" and "a - textures.bsa" answer to the stem "a"
        var byStem = new Dictionary<string, List<string>>();
        void Add(string stem, string k) { if (!byStem.TryGetValue(stem, out var l)) byStem[stem] = l = []; l.Add(k); }
        foreach (var k in archives)
        {
            if (k.EndsWith(" - textures.bsa")) Add(k[..^" - textures.bsa".Length], k);
            else if (k.EndsWith(".bsa")) Add(k[..^4], k);
        }
        var order = new List<string>();
        var seen = new HashSet<string>();
        foreach (var a in iniArchives)
            if (known.Contains(a.ToLowerInvariant()) && seen.Add(a.ToLowerInvariant())) order.Add(a.ToLowerInvariant());
        foreach (var plugin in activePlugins)
            if (byStem.TryGetValue(Path.GetFileNameWithoutExtension(plugin).ToLowerInvariant(), out var hits))
                foreach (var bsa in hits.OrderBy(k => k))
                    if (seen.Add(bsa)) order.Add(bsa);
        return order;
    }

    /// <summary>Plugins the game loads without plugins.txt: the five base masters plus every plugin listed in the game's
    /// Skyrim.ccc (Creation Club content and AE's _ResourcePack.esl) - those load only if their file exists.</summary>
    public static HashSet<string> ImplicitPlugins(Instance inst)
    {
        var set = new HashSet<string>(["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"],
            StringComparer.OrdinalIgnoreCase);
        var ccc = Path.Combine(inst.GamePath, "Skyrim.ccc");
        if (File.Exists(ccc))
            foreach (var l in File.ReadLines(ccc))
                if (l.Trim().Length > 0) set.Add(l.Trim());
        return set;
    }

    /// <summary>Active plugins in load order: implicit masters first, then loadorder.txt order filtered to active ones
    /// (checked in plugins.txt, or implicit with a file present).</summary>
    public static List<string> ActivePluginsInOrder(Profile profile, VirtualData? v = null) =>
        ActivePluginsInOrder(profile, v == null ? null : p => v.Winner(p) != null);

    /// <summary>The same, with "is there a file for this plugin" answered by the caller.</summary>
    public static List<string> ActivePluginsInOrder(Profile profile, Func<string, bool>? present)
    {
        var ignored = profile.IgnoredPlugins();
        var active = new HashSet<string>(profile.Plugins().Where(p => p.Active && !ignored.Contains(p.Name)).Select(p => p.Name),
            StringComparer.OrdinalIgnoreCase);
        var implicitSet = ImplicitPlugins(profile.Instance);
        string[] baseMasters = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];
        var result = new List<string>();
        foreach (var m in baseMasters) result.Add(m);
        foreach (var p in profile.LoadOrder())
        {
            if (result.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
            if (active.Contains(p) || (implicitSet.Contains(p) && present != null && present(p))) result.Add(p);
        }
        foreach (var p in active)
            if (!result.Contains(p, StringComparer.OrdinalIgnoreCase)) result.Add(p);
        return result;
    }

    /// <summary>sResourceArchiveList / sResourceArchiveList2 from the profile's (or the game's) Skyrim.ini.</summary>
    private static List<string> IniArchives(Profile profile)
    {
        var candidates = new[]
        {
            Path.Combine(profile.Path, "skyrim.ini"),
            Path.Combine(Util.UserFolders.MyGames(), "Skyrim.ini"),
        };
        var ini = candidates.FirstOrDefault(File.Exists);
        var list = new List<string>();
        if (ini != null)
        {
            var f = IniFile.Load(ini);
            foreach (var key in new[] { "sResourceArchiveList", "sResourceArchiveList2" })
            {
                var val = f.Get("Archive", key);
                if (val != null) list.AddRange(val.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }
        }
        if (list.Count == 0)
            list.AddRange(["Skyrim - Misc.bsa", "Skyrim - Shaders.bsa", "Skyrim - Interface.bsa", "Skyrim - Animations.bsa",
                "Skyrim - Meshes0.bsa", "Skyrim - Meshes1.bsa", "Skyrim - Sounds.bsa", "Skyrim - Voices_en0.bsa",
                "Skyrim - Textures0.bsa", "Skyrim - Textures1.bsa", "Skyrim - Textures2.bsa", "Skyrim - Textures3.bsa",
                "Skyrim - Textures4.bsa", "Skyrim - Textures5.bsa", "Skyrim - Textures6.bsa", "Skyrim - Textures7.bsa",
                "Skyrim - Textures8.bsa", "Skyrim - Patch.bsa"]);
        return list;
    }
}
