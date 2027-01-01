using System.Runtime.InteropServices;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Vfs;

/// <summary>Where one Data-relative path comes from: a loose file in a layer, or a file inside an archive.</summary>
public sealed record Provider(string Layer, bool Loose, string FullPath, string? Archive)
{
    // the path of a listed file is put together when somebody asks: a command needs a few of a million
    private readonly FolderFiles? _from;
    private readonly int _file;
    private string? _full = FullPath;

    internal Provider(string layer, FolderFiles from, int file) : this(layer, true, null!, null) => (_from, _file) = (from, file);

    public string FullPath { get => _full ??= _from!.FullPath(_from.FolderOf(_file), _file); init => _full = value; }

    public bool Equals(Provider? other) => other != null && Layer == other.Layer && Loose == other.Loose && Archive == other.Archive && FullPath == other.FullPath;
    public override int GetHashCode() => HashCode.Combine(Layer, Loose, FullPath, Archive);
}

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

        // 1. loose files: every layer's folder is listed through the file index (only what changed since the last command
        //    is read again), then merged low -> high, so the providers keep their precedence order
        var archivesByName = new Dictionary<string, (string Layer, string Path)>(StringComparer.OrdinalIgnoreCase);
        FolderFiles?[] listed;
        using (var meter = RunLog.Counting(log, "listing the mod folders", layers.Count, "folders"))
            listed = FileIndex.List(IndexCacheDir, layers.ConvertAll(l => l.Dir), () => meter.Tick());
        var keys = new string[layers.Count][];
        Parallel.For(0, layers.Count, i => keys[i] = listed[i] is { } files ? Keys(files) : []);
        v.Files.EnsureCapacity(keys.Sum(k => k.Length));
        for (var i = 0; i < layers.Count; i++)
        {
            var (name, dir) = layers[i];
            v.LayerDirs[name] = dir;
            if (listed[i] is not { } files)
            {
                if (name != OverwriteLayer) v.Warnings.Add($"layer folder missing: {name} ({dir})");
                continue;
            }
            if (files.Unread > 0) v.Warnings.Add($"{files.Unread} folder{(files.Unread == 1 ? "" : "s")} of {name} could not be read, so files in there are missing here: Windows refused access ({dir})");
            for (var f = 0; f < keys[i].Length; f++)
            {
                var key = keys[i][f];
                if (name != GameLayer && key is "meta.ini") continue;
                var file = new Provider(name, files, f);
                if (key.EndsWith(".mohidden", StringComparison.Ordinal)) // hidden in MO2: not part of the virtual Data folder
                {
                    if (key.Contains("/facegendata/", StringComparison.Ordinal)) v.HiddenFaces.Add((key, file));
                    continue;
                }
                ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(v.Files, key, out _);
                (list ??= new List<Provider>(1)).Add(file); // most paths have one provider
                if (key.EndsWith(".bsa", StringComparison.Ordinal) && !key.Contains('/')) archivesByName[key] = (name, file.FullPath); // later layer wins
            }
        }

        // 2. which archives load: one per active plugin ("<stem>.bsa", "<stem> - *.bsa"), plus the INI archive lists
        var active = ActivePluginsInOrder(profile, v);
        var order = ArchiveOrder(IniArchives(profile, active, v), active, archivesByName.Keys);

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

    /// <summary>Every file's normalised path (<see cref="Paths.Norm"/>), in the order of the list.</summary>
    private static string[] Keys(FolderFiles files)
    {
        var keys = new string[files.Count];
        for (var folder = 0; folder < files.Folders.Length; folder++)
        {
            var start = files.Folders[folder].Length == 0 ? "" : Paths.Norm(files.Folders[folder]) + "/";
            for (var f = files.First[folder]; f < files.First[folder + 1]; f++)
                keys[f] = files.Names == null && Ascii.IsValid(files.Utf8(f))
                    ? string.Create(start.Length + files.Utf8(f).Length, (start, files, f), static (to, x) =>
                    {
                        x.start.CopyTo(to);
                        Ascii.ToLower(x.files.Utf8(x.f), to[x.start.Length..], out _);
                    })
                    : start + files.Name(f).ToLowerInvariant();
        }
        return keys;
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

    /// <summary>Skyrim VR loads this sixth master by itself, and Mod Organizer keeps it out of plugins.txt like the other five.</summary>
    public const string VrMaster = "SkyrimVR.esm";

    /// <summary>Plugins the game loads without plugins.txt: the five base masters (Skyrim VR: and its own) plus every plugin listed
    /// in the game's Skyrim.ccc (Creation Club content and AE's _ResourcePack.esl) - those load only if their file exists. Nothing is
    /// ever taken out of the set, so it gives them in that file's order, which is the order the game loads them in.</summary>
    public static HashSet<string> ImplicitPlugins(Instance inst)
    {
        var set = new HashSet<string>(["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"],
            StringComparer.OrdinalIgnoreCase);
        if (inst.IsVr) set.Add(VrMaster);
        var ccc = Path.Combine(inst.GamePath, "Skyrim.ccc");
        if (File.Exists(ccc))
            foreach (var l in File.ReadLines(ccc))
                if (l.Trim().Length > 0) set.Add(l.Trim());
        return set;
    }

    /// <summary>Active plugins in load order: the game's own masters, then what Skyrim.ccc names and has a file, in that file's
    /// order, then loadorder.txt order filtered to the ones checked in plugins.txt. The game goes by Skyrim.ccc whether
    /// loadorder.txt names them yet or not (a new profile, a Creation MO2 has not seen). Without an answer to "is there a file"
    /// the ones of Skyrim.ccc are left out: a caller that counts or numbers plugins must give one.</summary>
    public static List<string> ActivePluginsInOrder(Profile profile, VirtualData? v = null) =>
        ActivePluginsInOrder(profile, v == null ? null : p => v.Winner(p) != null);

    /// <summary>The same, with "is there a file for this plugin" answered by the caller.</summary>
    public static List<string> ActivePluginsInOrder(Profile profile, Func<string, bool>? present)
    {
        var ignored = profile.IgnoredPlugins();
        var active = new HashSet<string>(profile.Plugins().Where(p => p.Active && !ignored.Contains(p.Name)).Select(p => p.Name),
            StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"]);
        if (profile.Instance.IsVr) result.Add(VrMaster);
        var have = new HashSet<string>(result, StringComparer.OrdinalIgnoreCase);
        var order = profile.LoadOrder();
        if (present != null)
            // spelled as loadorder.txt spells it, where it does
            foreach (var p in ImplicitPlugins(profile.Instance).Where(p => !have.Contains(p) && present(p)).ToList())
                if (have.Add(p)) result.Add(order.FirstOrDefault(x => x.Equals(p, StringComparison.OrdinalIgnoreCase)) ?? p);
        foreach (var p in order.Concat(active))
            if (active.Contains(p) && have.Add(p)) result.Add(p);
        return result;
    }

    /// <summary>The masters the game loads first and by itself: the five, and on Skyrim VR its own behind them.</summary>
    public static string[] GameMasters(Instance inst) => inst.IsVr ? [.. Verify.HcCheck.BaseMasters, VrMaster] : Verify.HcCheck.BaseMasters;

    /// <summary>The SKSE plugin of the mod Skyrim VR ESL Support.</summary>
    public const string VrLightDll = "SkyrimVRESL.dll";

    /// <summary>Whether the game takes light plugins. Skyrim VR does so only with the mod Skyrim VR ESL Support: without it a plugin with
    /// the light flag takes a full slot and a full number, and Mod Organizer counts it that way too.</summary>
    public static bool TakesLight(Profile profile)
    {
        var inst = profile.Instance;
        return !inst.IsVr || profile.EnabledModsLowToHigh().Select(m => Path.Combine(inst.ModsDir, m)).Append(inst.OverwriteDir).Append(inst.DataDir)
            .Any(d => File.Exists(Path.Combine(d, "SKSE", "Plugins", VrLightDll)));
    }

    /// <summary>sResourceArchiveList / sResourceArchiveList2 from the profile's (or the game's) main INI; a SkyrimCustom.ini
    /// beside it wins (not on Skyrim VR). What the loose INI of an active plugin names comes on top: whether it replaces the list is not proven.</summary>
    private static List<string> IniArchives(Profile profile, List<string> active, VirtualData v)
    {
        var candidates = new[]
        {
            Path.Combine(profile.Path, profile.Instance.MainIni),
            Path.Combine(Util.UserFolders.MyGames(profile.Instance), profile.Instance.MainIni),
        };
        // a profile without INI files of its own can still have old ones lying about
        var settings = Path.Combine(profile.Path, "settings.ini");
        var shared = string.Equals(Read(settings)?.Get("General", "LocalSettings"), "false", StringComparison.OrdinalIgnoreCase);
        var ini = (shared ? candidates.Reverse() : candidates).FirstOrDefault(File.Exists);
        var list = new List<string>();
        string[] keys = ["sResourceArchiveList", "sResourceArchiveList2"];
        // these add to the list; one that another program holds open must not end the look
        static IniFile? Read(string file)
        {
            try { return File.Exists(file) ? IniFile.Load(file) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
        static string[] Names(string? val) => (val ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (ini != null)
        {
            var f = IniFile.Load(ini);
            var own = profile.Instance.IsVr ? null : Read(Path.Combine(Path.GetDirectoryName(ini)!, "SkyrimCustom.ini"));
            foreach (var key in keys) list.AddRange(Names(own?.Get("Archive", key) ?? f.Get("Archive", key)));
        }
        // the list of Mod Organizer for a game without one of its own; VR has one archive more
        if (list.Count == 0)
            list.AddRange(["Skyrim - Misc.bsa", "Skyrim - Shaders.bsa", "Skyrim - Interface.bsa", "Skyrim - Animations.bsa",
                "Skyrim - Meshes0.bsa", "Skyrim - Meshes1.bsa", "Skyrim - Sounds.bsa", "Skyrim - Voices_en0.bsa",
                "Skyrim - Textures0.bsa", "Skyrim - Textures1.bsa", "Skyrim - Textures2.bsa", "Skyrim - Textures3.bsa",
                "Skyrim - Textures4.bsa", "Skyrim - Textures5.bsa", "Skyrim - Textures6.bsa", "Skyrim - Textures7.bsa",
                "Skyrim - Textures8.bsa", "Skyrim - Patch.bsa", .. profile.Instance.IsVr ? new[] { "Skyrim_VR - Main.bsa" } : []]);
        foreach (var plugin in active)
            if (v.Winner(Path.ChangeExtension(plugin, ".ini")) is { Loose: true } w && Read(w.FullPath) is { } more)
                foreach (var key in keys) list.AddRange(Names(more.Get("Archive", key)));
        return list;
    }
}
