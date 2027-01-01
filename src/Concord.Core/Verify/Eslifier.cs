using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One full plugin as ESLifier would judge it (its own rules, read from its source: plugin_qualification_checker),
/// plus what Concord adds that ESLifier cannot fix. Pick: flag-only (no record number changes), needs-compacting (ESLifier
/// renumbers its new records and patches what points at them), not-eligible (more new records than the cap), generator
/// (made by a tool: rerun the tool instead), base (the game's own masters).</summary>
public sealed class EslPlugin
{
    public string Name { get; set; } = "";
    public string Mod { get; set; } = "";
    public bool Esm { get; set; }
    public float? HeaderVersion { get; set; }
    public List<string> Masters { get; set; } = [];
    public int NewRecords { get; set; }
    public int MaxNewId { get; set; }
    /// <summary>The lowest new record number (0 without new records).</summary>
    public int MinNewId { get; set; }
    public int NewNpcs { get; set; }
    public bool NewCell { get; set; }
    public bool NewWorldspace { get; set; }
    public bool NewWeather { get; set; }
    public int Cap { get; set; }
    public string CapWhy { get; set; } = "";
    public string Pick { get; set; } = "";
    public string Why { get; set; } = "";
    public bool? InSave { get; set; }
    /// <summary>The saves read that use it, newest first.</summary>
    public List<string> InSaves { get; set; } = [];
    public List<string> Dependents { get; set; } = [];
    public List<string> Dlls { get; set; } = [];
    /// <summary>Plain sentences: what ESLifier cannot fix or what to know first.</summary>
    public List<string> Warnings { get; set; } = [];
}

public sealed class EslSlotsReport
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    public int Full { get; set; }
    public int Light { get; set; }
    public int FullLimit { get; set; } = EslSlots.FullLimit;
    public int LightLimit { get; set; } = EslSlots.LightLimit;
    public int FreeFull => FullLimit - Full;
    public int FreeLight => LightLimit - Light;
    /// <summary>no-need | tight | over</summary>
    public string Pressure { get; set; } = "";
    public int FlagOnly { get; set; }
    public int NeedsCompacting { get; set; }
    public int NotEligible { get; set; }
    public int Generators { get; set; }
    public bool SkyrimNet { get; set; }
    /// <summary>The game's version (SkyrimSE.exe), null when it cannot be read.</summary>
    public string? Game { get; set; }
    /// <summary>The game takes light plugins of up to 4,096 new records (1.6.1130 and newer, or an older one with Backported
    /// Extended ESL Support); without, 2,048 numbered from 800 on.</summary>
    public bool WideLight { get; set; }
    /// <summary>The newest save read.</summary>
    public string? Save { get; set; }
    /// <summary>Every save read, newest first.</summary>
    public List<string> Saves { get; set; } = [];
    public List<EslPlugin> Plugins { get; set; } = [];
    public List<string> Missing { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>Slot pressure and ESL picks for one MO2 profile, all code, read only (ROADMAP write side 9: Concord drives
/// ESLifier by MaskPlague, Nexus 145168, and never ports or ships it). Full plugins against the 254 slots, light ones
/// against 4,096, and every full plugin judged by ESLifier's own published rules: new records counted by master byte,
/// cap 4096 (2048 when it or a dependent that lists it first lacks Skyrim.esm), flag-only when every new record number
/// is at most 0xFFF. On a game before 1.6.1130 without Backported Extended ESL Support the cap is 2048 and the numbers
/// start at 0x800; below that a plugin also needs the header version 1.71. Concord's own warnings come on top: generator output, every save read that uses the plugin,
/// SkyrimNet's people kept by record number, SKSE DLLs that name the plugin, new worldspaces and weathers.</summary>
public static class EslSlots
{
    public const int FullLimit = 254, LightLimit = 4096, MaxLightId = 0xFFF, MinLightId = 0x800;
    /// <summary>The card turns amber at or under these free slots.</summary>
    public const int TightFull = 10, TightLight = 200;

    public static readonly string[] BaseMasters = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];

    /// <summary>Plugins a generator makes (houseCARL's never-copy list): never a pick, the tool is run again instead.</summary>
    private static readonly string[] GeneratorNames =
    [
        "DynDOLOD.esm", "DynDOLOD.esp", "Occlusion.esp", "Synthesis.esp", "PGPatcher.esp", "PG_1.esp", "Requiem for the Indifferent.esp",
        "Smashed Patch.esp",
    ];

    /// <summary>The full plugins of the profile once this one is ticked too; 0 when it is light (or its file cannot be read).</summary>
    public static int FullWith(Profile profile, string plugin)
    {
        var (plugins, dlls) = Winners(profile);
        var takesLight = TakesLight(profile.Instance, dlls);
        bool Full(string p)
        {
            try { return plugins.TryGetValue(p, out var w) && !(takesLight && p.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)) && !(EspHeader.Read(w.Path).Light && takesLight); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
        }
        return Full(plugin) ? VirtualData.ActivePluginsInOrder(profile, plugins.ContainsKey).Append(plugin).Distinct(StringComparer.OrdinalIgnoreCase).Count(Full) : 0;
    }

    /// <summary>What to know before a full plugin is ticked that takes the last slot or one too many; null while there is room.</summary>
    public static string? SlotWarning(int full) => full < FullLimit ? null
        : full == FullLimit ? $"It takes the last of the {FullLimit} full plugin slots: another one is too many for the game."
        : $"With it the list has {full} full plugins and the game takes at most {FullLimit}: it will not run right. Untick another full plugin first, or make some light (concord eslifier slots).";

    public static bool IsGenerator(string plugin) =>
        GeneratorNames.Contains(plugin, StringComparer.OrdinalIgnoreCase) || plugin.StartsWith("Bashed Patch", StringComparison.OrdinalIgnoreCase);

    /// <summary>Where each plugin and SKSE DLL wins: the game's Data, every enabled mod by priority, overwrite (loose only:
    /// plugins and DLLs are never read from archives). Name -> (layer, full path).</summary>
    public static (Dictionary<string, (string Layer, string Path)> Plugins, Dictionary<string, (string Layer, string Path)> Dlls) Winners(Profile profile)
    {
        var inst = profile.Instance;
        var layers = new List<(string, string)> { (VirtualData.GameLayer, inst.DataDir) };
        layers.AddRange(profile.EnabledModsLowToHigh().Select(m => (m, Path.Combine(inst.ModsDir, m))));
        layers.Add((VirtualData.OverwriteLayer, inst.OverwriteDir));
        var plugins = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        var dlls = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (layer, dir) in layers)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir))
                if (EspHeader.IsPlugin(f)) plugins[Path.GetFileName(f)] = (layer, f);
            var skse = Path.Combine(dir, "SKSE", "Plugins");
            if (Directory.Exists(skse))
                foreach (var f in Directory.EnumerateFiles(skse, "*.dll"))
                    dlls[Path.GetFileName(f)] = (layer, f);
        }
        return (plugins, dlls);
    }

    /// <summary>The plugin lists of the saves to compare with: the one named (a path, or a name in the folder with or
    /// without .ess), else every .ess in the folder, newest first: an older save still in play that uses a plugin matters
    /// as much as the newest. A save that cannot be read is skipped with a line in problems.</summary>
    public static List<(string Save, IReadOnlyCollection<string> Plugins)> ReadSaves(string folder, string? named, List<string> problems)
    {
        var files = new List<string>();
        if (named != null)
            files.Add(File.Exists(named) ? named : Path.Combine(folder, named.EndsWith(".ess", StringComparison.OrdinalIgnoreCase) ? named : named + ".ess"));
        else if (Directory.Exists(folder))
            files.AddRange(new DirectoryInfo(folder).GetFiles("*.ess").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName));
        var saves = new List<(string, IReadOnlyCollection<string>)>();
        foreach (var ess in files)
        {
            if (!File.Exists(ess)) { problems.Add($"the save {Path.GetFileName(ess)} was not found"); continue; }
            try
            {
                var row = SaveList.Read(ess, plugins: true);
                saves.Add((row.File, [.. row.Plugins ?? [], .. row.LightPlugins ?? []]));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or SaveHealth.ParseException)
            { problems.Add($"the save {Path.GetFileName(ess)} could not be read ({e.Message})"); }
        }
        return saves;
    }

    /// <summary>Against one save (savePlugins null: none read).</summary>
    public static EslSlotsReport Scan(Profile profile, IReadOnlyCollection<string>? savePlugins, string? saveName = null, bool readDlls = true) =>
        Scan(profile, savePlugins == null ? null : [(saveName ?? "(no name)", savePlugins)], readDlls);

    /// <summary>The whole report. saves: the plugin lists of the saves read, newest first (null: none read). readDlls: also
    /// look for each pick's name inside the winning SKSE DLLs. game: the game's version instead of the installed one's.</summary>
    public static EslSlotsReport Scan(Profile profile, IReadOnlyList<(string Save, IReadOnlyCollection<string> Plugins)>? saves = null, bool readDlls = true, string? game = null)
    {
        var r = new EslSlotsReport { Taken = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Profile = profile.Name,
            Save = saves is { Count: > 0 } ? saves[0].Save : null, Saves = saves?.Select(x => x.Save).ToList() ?? [] };
        var (winners, dlls) = Winners(profile);
        var active = VirtualData.ActivePluginsInOrder(profile, winners.ContainsKey).Where(p => winners.ContainsKey(p) || !VirtualData.GameMasters(profile.Instance).Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        // the game's own: they take slots, but nobody makes them light
        var own = VirtualData.ImplicitPlugins(profile.Instance);
        r.SkyrimNet = dlls.ContainsKey("SkyrimNet.dll");
        r.Game = game ?? Deps.SkseDlls.Versions(profile.Instance).Runtime;
        var takesLight = TakesLight(profile.Instance, dlls);
        // with Skyrim VR ESL Support VR takes the 4,096 too (its author's FAQ: extended ESLs)
        r.WideLight = profile.Instance.IsVr ? takesLight : TakesWide(r.Game, dlls.Keys);
        if (!takesLight) r.LightLimit = 0;
        var flagged = 0;
        var headers = new Dictionary<string, EspHeader>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in active)
        {
            if (!winners.TryGetValue(p, out var w)) { r.Missing.Add(p); continue; }
            try { headers[p] = EspHeader.Read(w.Path); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { r.Missing.Add($"{p} ({e.Message})"); }
        }
        // who lists whom as a master; a dependent without Skyrim.esm whose FIRST master is the plugin caps it at 2048
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var firstMasterOfNoGame = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (p, h) in headers)
        {
            foreach (var m in h.Masters) (dependents.TryGetValue(m, out var l) ? l : dependents[m] = []).Add(p);
            if (h.Masters.Count > 0 && !h.Masters.Contains("Skyrim.esm", StringComparer.OrdinalIgnoreCase)) firstMasterOfNoGame.Add(h.Masters[0]);
        }
        var saveSets = saves?.Select(x => (x.Save, Set: new HashSet<string>(x.Plugins, StringComparer.OrdinalIgnoreCase))).ToList();
        foreach (var p in active)
        {
            if (!headers.TryGetValue(p, out var h)) continue;
            var light = h.Light || p.EndsWith(".esl", StringComparison.OrdinalIgnoreCase);
            if (light && takesLight) { r.Light++; continue; }
            r.Full++;
            if (light) flagged++;
            if (light || own.Contains(p)) continue;
            var row = Judge(p, winners[p].Layer, winners[p].Path, h, firstMasterOfNoGame.Contains(p), r.WideLight);
            row.Dependents = dependents.GetValueOrDefault(p) ?? [];
            if (saveSets != null)
            {
                row.InSaves = saveSets.Where(x => x.Set.Contains(p)).Select(x => x.Save).ToList();
                row.InSave = row.InSaves.Count > 0;
            }
            r.Plugins.Add(row);
        }
        if (readDlls)
        {
            var wanted = r.Plugins.Where(x => x.Pick is "flag-only" or "needs-compacting").Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (wanted.Count > 0)
                foreach (var (dll, (_, path)) in dlls)
                {
                    byte[] b;
                    try { b = File.ReadAllBytes(path); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.Notes.Add($"could not read {dll}: {e.Message}"); continue; }
                    foreach (var name in Deps.SkseDlls.Named(b, wanted))
                        r.Plugins.First(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Dlls.Add(dll);
                }
        }
        foreach (var row in r.Plugins) Warn(row, r.SkyrimNet, r.Saves);
        r.FlagOnly = r.Plugins.Count(x => x.Pick == "flag-only");
        r.NeedsCompacting = r.Plugins.Count(x => x.Pick == "needs-compacting");
        r.NotEligible = r.Plugins.Count(x => x.Pick == "not-eligible");
        r.Generators = r.Plugins.Count(x => x.Pick == "generator");
        r.Pressure = r.Full > FullLimit || r.Light > LightLimit ? "over"
            : r.FreeFull <= TightFull || takesLight && r.FreeLight <= TightLight ? "tight" : "no-need";
        // flag-only first, then by how little can go wrong
        r.Plugins = r.Plugins.OrderBy(x => x.Pick switch { "flag-only" => 0, "needs-compacting" => 1, "not-eligible" => 2, _ => 3 })
            .ThenBy(x => x.Warnings.Count).ThenBy(x => x.NewRecords).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (!takesLight)
            r.Notes.Add("Skyrim VR takes light plugins only with the mod Skyrim VR ESL Support (Nexus mod 106712), and this list does not have it. " +
                (flagged > 0 ? $"{(flagged == 1 ? "The plugin" : $"The {flagged:N0} plugins")} with the light flag {(flagged == 1 ? "takes" : "take")} a full slot{(flagged == 1 ? "" : " each")}, and making" : "Making") +
                " more of them light frees none. Its author says that it needs a new game");
        else if (profile.Instance.IsVr) { }
        else if (r.Game == null)
            r.Notes.Add("the game's version could not be read, so the picks go by the stricter rule of the games before 1.6.1130: at most 2,048 new records, numbered from 800 on (hexadecimal)");
        else if (!r.WideLight)
            r.Notes.Add($"your game is {r.Game}: a light plugin holds at most 2,048 new records there, numbered from 800 on (hexadecimal). Game 1.6.1130 and newer take 4,096, and so does an older one with the mod Backported Extended ESL Support (Nexus mod 106441)");
        if (saves == null) r.Notes.Add("no save was read: whether the current playthrough uses a plugin is not known");
        return r;
    }

    /// <summary>Skyrim VR takes light plugins only with Skyrim VR ESL Support (as VirtualData.TakesLight, from the DLLs already found).</summary>
    private static bool TakesLight(Instance inst, Dictionary<string, (string Layer, string Path)> dlls) => !inst.IsVr || dlls.ContainsKey(VirtualData.VrLightDll);

    /// <summary>Whether the game takes 4,096 new records in a light plugin: 1.6.1130 and newer, or with BEES (its DLL).</summary>
    private static bool TakesWide(string? game, IEnumerable<string> dlls) =>
        Version.TryParse(game, out var v) && v >= new Version(1, 6, 1130) || dlls.Any(d => d.StartsWith("BackportedESL", StringComparison.OrdinalIgnoreCase));

    /// <summary>One plugin by ESLifier's rules: its new records (master byte at or past the master count), the lowest and
    /// highest new record number, the cap. wide: see EslSlotsReport.WideLight.</summary>
    public static EslPlugin Judge(string name, string layer, string path, EspHeader h, bool dependentWithoutGame, bool wide = true)
    {
        var row = new EslPlugin { Name = name, Mod = layer, Esm = h.MasterFlag || name.EndsWith(".esm", StringComparison.OrdinalIgnoreCase),
            HeaderVersion = h.Version, Masters = h.Masters };
        if (IsGenerator(name))
        {
            row.Pick = "generator";
            row.Why = "made by a generator: never make it light by hand; run its tool again instead";
            return row;
        }
        var limiters = new List<string>();
        if (!wide) limiters.Add("the game is older than 1.6.1130");
        if (h.Masters.Count == 0) limiters.Add("it has no masters");
        if (h.Masters.Count > 0 && !h.Masters.Contains("Skyrim.esm", StringComparer.OrdinalIgnoreCase)) limiters.Add("it does not have Skyrim.esm as a master");
        if (dependentWithoutGame) limiters.Add("a plugin that lists it first has no Skyrim.esm master");
        row.Cap = limiters.Count == 0 ? 4096 : 2048;
        row.CapWhy = limiters.Count == 0 ? "" : "2048 because " + string.Join("; ", limiters);
        var mc = h.Masters.Count;
        byte[] data;
        try { data = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            row.Pick = "unreadable";
            row.Why = e.Message;
            return row;
        }
        var off = data.Length < 24 ? 0 : 24 + EspRecords.Size(data.AsSpan(4));
        var min = int.MaxValue;
        while (off + 24 <= data.Length)
        {
            var sig = data.AsSpan(off, 4);
            if (sig.SequenceEqual("GRUP"u8)) { off += 24; continue; }
            var size = EspRecords.Size(data.AsSpan(off + 4));
            if (data[off + 15] >= mc)
            {
                row.NewRecords++;
                var id = data[off + 12] | data[off + 13] << 8 | data[off + 14] << 16;
                if (id > row.MaxNewId) row.MaxNewId = id;
                if (id < min) min = id;
                if (sig.SequenceEqual("NPC_"u8)) row.NewNpcs++;
                else if (sig.SequenceEqual("CELL"u8)) row.NewCell = true;
                else if (sig.SequenceEqual("WRLD"u8)) row.NewWorldspace = true;
                else if (sig.SequenceEqual("WTHR"u8)) row.NewWeather = true;
            }
            off += 24 + size;
        }
        if (off != data.Length)
        {
            row.Pick = "unreadable";
            row.Why = "the file breaks off or a size in it is wrong: install the mod again";
            return row;
        }
        row.MinNewId = row.NewRecords == 0 ? 0 : min;
        var below = row.NewRecords > 0 && min < MinLightId;
        if (row.NewRecords > row.Cap)
        {
            row.Pick = "not-eligible";
            row.Why = $"{Records(row.NewRecords)}, more than a light plugin can hold ({row.Cap:N0}{(row.CapWhy.Length > 0 ? ", " + row.CapWhy : "")})";
        }
        else if (row.MaxNewId > MaxLightId)
        {
            row.Pick = "needs-compacting";
            row.Why = $"{Records(row.NewRecords)} {(row.NewRecords == 1 ? "fits" : "fit")}, but {(row.NewRecords == 1 ? "its number goes" : "their numbers go")} up to {row.MaxNewId:X6}: " +
                      $"ESLifier must renumber {(row.NewRecords == 1 ? "it" : "them")} (compact) and patch every file that points at {(row.NewRecords == 1 ? "it" : "them")}";
        }
        else if (!wide && below)
        {
            row.Pick = "needs-compacting";
            row.Why = $"{Records(row.NewRecords)} {(row.NewRecords == 1 ? "fits" : "fit")}, but {(row.NewRecords == 1 ? "its number is" : "their numbers start at")} {row.MinNewId:X6}, and on this game " +
                      $"a light plugin's numbers start at 000800: ESLifier must renumber {(row.NewRecords == 1 ? "it" : "them")} (compact) and patch every file that points at {(row.NewRecords == 1 ? "it" : "them")}";
        }
        else
        {
            row.Pick = "flag-only";
            row.Why = $"{Records(row.NewRecords)}, all numbered within the light range: ESLifier only sets the flag, no number changes";
        }
        if (row.Pick is "flag-only" or "needs-compacting" && wide && (below && row.Pick == "flag-only" || row.NewRecords > MaxLightId + 1 - MinLightId) && !(h.Version >= 1.71f))
            row.Warnings.Add($"Record numbers below 800 (hexadecimal) work in a light plugin only with the plugin version 1.71 in its header, and this one says {Shown(h.Version)}. " +
                             "After ESLifier ran, check that it says 1.71; without it the game can mix these records up with its own.");
        return row;
    }

    private static string Shown(float? version) => version?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "none";

    private static string Records(int n) => n == 1 ? "1 new record" : $"{n:N0} new records";

    /// <summary>Which saves read use the plugin, in words: the one save read, or the newest save and how many older ones.</summary>
    public static string SavesUsing(IReadOnlyList<string> inSaves, IReadOnlyList<string> read)
    {
        if (read.Count == 1) return $"Your save {read[0]} uses this plugin";
        var newest = read.Count > 0 ? read[0] : null;
        var newestUses = newest != null && inSaves.Contains(newest, StringComparer.OrdinalIgnoreCase);
        var older = inSaves.Count - (newestUses ? 1 : 0);
        var others = older == 1 ? "1 older save" : $"{older:N0} older saves";
        return newestUses
            ? older == 0 ? $"Your newest save ({newest}) uses this plugin" : $"Your newest save ({newest}) and {others} use this plugin"
            : older == 1 ? $"An older save ({inSaves[0]}) uses this plugin" : $"{others} use this plugin (the newest of them: {inSaves[0]})";
    }

    private static void Warn(EslPlugin row, bool skyrimNet, IReadOnlyList<string> read)
    {
        if (row.Pick is not ("flag-only" or "needs-compacting")) return;
        var compact = row.Pick == "needs-compacting";
        if (row.InSaves.Count > 0)
        {
            var those = row.InSaves.Count == 1 ? "that save" : "those saves";
            row.Warnings.Add(SavesUsing(row.InSaves, read) + (compact
                ? $". Renumbering it in the middle of a playthrough breaks {those}: do it before a new game, or skip it."
                : $". Making it light keeps its numbers, but test on a copy of {those} first."));
        }
        if (compact && skyrimNet && row.NewNpcs > 0)
            row.Warnings.Add($"SkyrimNet keeps its saved characters, bios and memories by record number, and this plugin adds {row.NewNpcs:N0} " +
                             $"{(row.NewNpcs == 1 ? "person" : "people")}. ESLifier cannot fix SkyrimNet's data (its open issue 161): renumbering may break " +
                             $"the links to {(row.NewNpcs == 1 ? "that person's" : "their")} saved history and memories.");
        foreach (var dll in row.Dlls)
            row.Warnings.Add(compact
                ? $"The SKSE plugin {dll} names this plugin and may look its records up by number. ESLifier does not patch DLLs, so after renumbering it can find the wrong record or none."
                : $"The SKSE plugin {dll} names this plugin; ESLifier hides such plugins by default. With no number changes a lookup should still work, but check that mod's page first.");
        if (row.NewWorldspace)
            row.Warnings.Add("It adds a worldspace: its landscape can vanish when it is made light, unless ESLifier's Generate Cell Master setting is on.");
        if (row.NewWeather)
            row.Warnings.Add("It adds weathers: ENB weather files that name it are not patched by ESLifier.");
        if (compact && row.Dependents.Count > 0)
            row.Warnings.Add($"{row.Dependents.Count} other plugin{(row.Dependents.Count == 1 ? "" : "s")} use it as a master; ESLifier patches copies of them (Concord checks them after).");
    }

    public static string Summary(EslSlotsReport r) =>
        $"{r.Full} of {r.FullLimit} full plugin slots used ({r.FreeFull} free), " +
        (r.LightLimit > 0 ? $"{r.Light:N0} of {r.LightLimit:N0} light ({r.FreeLight:N0} free): " : "and a light plugin takes a full one (Skyrim VR without Skyrim VR ESL Support): ") +
        (r.Pressure switch { "over" => "OVER THE LIMIT - the game will not load all plugins", "tight" => "slots are getting tight", _ => "no need to free slots" }) +
        $". {(r.LightLimit > 0 ? "Picks" : "Picks, of use only with that mod")}: {r.FlagOnly} can be made light as they are, {r.NeedsCompacting} only by renumbering, {r.NotEligible} cannot" +
        (r.Generators > 0 ? $", {r.Generators} generator output left out" : "") + "." +
        // a line without a reason is a ticked plugin with no file: the game does not load it either
        (r.Missing.Count(m => m.EndsWith(')')) is > 0 and var unread ? $" {unread} plugin{(unread == 1 ? "" : "s")} could not be read and {(unread == 1 ? "is" : "are")} not counted here." : "");

    public static string Render(EslSlotsReport r)
    {
        var sb = new StringBuilder("# Plugin slots and ESLifier picks\n\n");
        sb.AppendLine($"Profile {r.Profile}, taken {r.Taken}.").AppendLine().AppendLine(Summary(r)).AppendLine();
        sb.AppendLine("ESLifier (Nexus mod 145168, by MaskPlague) does the work; Concord only reads. Flag-only picks keep their record numbers. " +
                      "Picks that need renumbering change record numbers: a save that already uses them breaks, so that belongs before a new playthrough.");
        if (r.Saves.Count > 1) sb.AppendLine().AppendLine($"Saves read: {r.Saves.Count:N0} (newest {r.Save}); a plugin any of them uses is warned about.");
        else if (r.Save != null) sb.AppendLine().AppendLine($"Save read: {r.Save}.");
        foreach (var (pick, title) in new[] { ("flag-only", "Can be made light as they are"), ("needs-compacting", "Only by renumbering (compacting)"),
                     ("not-eligible", "Cannot be made light"), ("generator", "Generator output (run the tool again instead)"), ("unreadable", "Could not be read") })
        {
            var rows = r.Plugins.Where(p => p.Pick == pick).ToList();
            if (rows.Count == 0) continue;
            sb.AppendLine().AppendLine($"## {title} ({rows.Count})").AppendLine();
            foreach (var p in rows)
            {
                sb.AppendLine($"- **{p.Name}** ({p.Mod}): {p.Why}");
                foreach (var w in p.Warnings) sb.AppendLine($"  - {w}");
            }
        }
        if (r.Missing.Count > 0) sb.AppendLine().AppendLine($"## Not read ({r.Missing.Count})").AppendLine().AppendLine(string.Join("\n", r.Missing.Select(m => "- " + m)));
        if (r.Notes.Count > 0) sb.AppendLine().AppendLine("## Notes").AppendLine().AppendLine(string.Join("\n", r.Notes.Select(n => "- " + n)));
        return sb.ToString();
    }
}

/// <summary>Finding the user's own ESLifier, never starting it here: the path set with concord tools set eslifier,
/// Concord's tools folder, the ESLifier MO2 plugin's "ESLifier Folder" setting, an MO2 executable whose binary is
/// ESLifier-SSE.exe. Then its ESLifier_Data\settings.json (beside the exe) is read for the pre-flight: MO2 mode, the
/// instance and profile it reads (a wrong one patched old files, its issue 133), the output folder on the mods drive.</summary>
public static partial class EslifierFinder
{
    public const string Program = "ESLifier-SSE.exe", DataFolder = "ESLifier_Data", DefaultOutputName = "ESLifier Output";
    public const string Page = "https://www.nexusmods.com/skyrimspecialedition/mods/145168";

    public sealed class Found
    {
        public string? Exe { get; set; }
        public string Where { get; set; } = "";
        public string? DataDir { get; set; }
        public string? OutputDir { get; set; }
        public string? OutputMod { get; set; }
        public bool ThroughMo2Executable { get; set; }
        /// <summary>Pre-flight lines: (ok, sentence).</summary>
        public List<(bool Ok, string Line)> Checks { get; set; } = [];
        public List<string> Notes { get; set; } = [];
    }

    /// <summary>What find found, for --json: the pre-flight lines as {ok, line} (a tuple list has no names of its own).</summary>
    public static JsonObject ToJson(Found f) => new()
    {
        ["found"] = f.Exe != null,
        ["exe"] = f.Exe,
        ["where"] = f.Where,
        ["data_dir"] = f.DataDir,
        ["output_dir"] = f.OutputDir,
        ["output_mod"] = f.OutputMod,
        ["through_mo2_executable"] = f.ThroughMo2Executable,
        ["checks"] = new JsonArray(f.Checks.Select(c => (JsonNode)new JsonObject { ["ok"] = c.Ok, ["line"] = c.Line }).ToArray()),
        ["notes"] = new JsonArray(f.Notes.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()),
    };

    [GeneratedRegex(@"^ESLifier\\ESLifier(?:%20| )Folder\s*=\s*(.+?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PluginSetting();

    [GeneratedRegex(@"^\d+\\binary\s*=\s*(.+ESLifier-SSE\.exe)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BinaryLine();

    private static IEnumerable<string> IniLines(string instance)
    {
        var ini = Path.Combine(instance, "ModOrganizer.ini");
        return File.Exists(ini) ? File.ReadLines(ini) : [];
    }

    /// <summary>The folder the ESLifier MO2 plugin was pointed at, from ModOrganizer.ini.</summary>
    public static string? Mo2PluginFolder(string instance) =>
        IniLines(instance).Select(l => PluginSetting().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value.Trim('"').Replace('/', '\\'))
            .FirstOrDefault(v => v.Length > 0);

    public static string? Mo2Executable(string instance) =>
        IniLines(instance).Select(l => BinaryLine().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value.Trim('"').Replace('/', '\\'))
            .FirstOrDefault(File.Exists);

    public static Found Find(Profile? profile)
    {
        var inst = profile?.Instance;
        var throughExe = false;
        var tool = Setup.ToolFinder.Find("eslifier",
            ("the ESLifier MO2 plugin's ESLifier Folder setting", () => inst == null ? null : Setup.ToolFinder.Resolve(Mo2PluginFolder(inst.Path), Program)),
            ("an MO2 executable", () =>
            {
                var exe = inst == null ? null : Mo2Executable(inst.Path);
                throughExe = exe != null;
                return exe;
            }));
        var f = new Found { Exe = tool.Path, Where = tool.Where, ThroughMo2Executable = throughExe && tool.Path != null };
        f.Notes.AddRange(tool.Notes);
        if (f.Exe == null)
        {
            f.Notes.Add($"ESLifier was not found. Download it from {Page} and unzip it into its own folder inside Concord's tools folder " +
                        $"({Path.Combine(Setup.ToolFinder.ToolsDir, "ESLifier")}), or point Concord at it with concord tools set eslifier <path>");
            return f;
        }
        if (f.ThroughMo2Executable)
            f.Notes.Add("ESLifier is set up as an MO2 executable. Its author advises against starting it through MO2 (slow scans, broken features): " +
                        "Concord starts it directly, and ESLifier reads MO2 itself when its mod manager mode is MO2.");
        f.DataDir = Path.Combine(Path.GetDirectoryName(f.Exe)!, DataFolder);
        Preflight(f, profile);
        return f;
    }

    /// <summary>The pre-flight from ESLifier's own settings.json; each mismatch is one plain line with what to change on
    /// ESLifier's Settings page.</summary>
    public static void Preflight(Found f, Profile? profile)
    {
        var settingsFile = f.DataDir == null ? null : Path.Combine(f.DataDir, "settings.json");
        JsonObject? s = null;
        try { if (settingsFile != null && File.Exists(settingsFile)) s = JsonNode.Parse(File.ReadAllText(settingsFile)) as JsonObject; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { f.Notes.Add($"ESLifier's settings could not be read: {e.Message}"); }
        if (s == null)
        {
            f.Checks.Add((false, "ESLifier has no settings yet: open it once and fill in its Settings page (mod manager mode MO2, your instance and profile, the output folder)."));
            return;
        }
        string? S(string k) => s[k] is JsonValue v && v.TryGetValue<string>(out var t) ? t : null;
        var mode = s["mod_manager_mode"] is JsonValue mv && mv.TryGetValue<int>(out var m) ? m : 0;
        f.Checks.Add(mode == 2 ? (true, "ESLifier reads MO2 (mod manager mode MO2).")
            : (false, "ESLifier is not set to read MO2: on its Settings page set the mod manager mode to MO2."));
        var outPath = S("output_folder_path");
        var outName = S("output_folder_name") is { Length: > 0 } n ? n : DefaultOutputName;
        if (outPath is { Length: > 0 }) f.OutputDir = Path.Combine(outPath, outName);
        if (profile == null) return;
        var inst = profile.Instance;
        if (mode == 2)
        {
            var basePath = S("mo2_base_path");
            f.Checks.Add(basePath != null && Same(basePath, inst.Path)
                ? (true, "It reads this MO2 instance.")
                : (false, $"It reads another MO2 instance ({basePath ?? "none set"}); set it to {inst.Path} on its Settings page."));
            var prof = S("mo2_profile");
            f.Checks.Add(prof != null && prof.Equals(profile.Name, StringComparison.OrdinalIgnoreCase)
                ? (true, $"It reads the profile {profile.Name}.")
                : (false, $"It reads the profile {prof ?? "(none)"}, not {profile.Name}: a wrong profile makes it patch old files (its issue 133). Pick {profile.Name} on its Settings page."));
        }
        if (outPath is { Length: > 0 })
        {
            var sameDrive = string.Equals(Path.GetPathRoot(Path.GetFullPath(outPath)), Path.GetPathRoot(Path.GetFullPath(inst.ModsDir)), StringComparison.OrdinalIgnoreCase);
            f.Checks.Add(sameDrive ? (true, $"Its output folder is {f.OutputDir}.")
                : (false, $"Its output folder ({outPath}) is not on the same drive as MO2's mods folder ({inst.ModsDir}); ESLifier needs the same drive."));
            if (Same(outPath, inst.ModsDir)) f.OutputMod = outName;
            else f.Checks.Add((true, $"After a run, install {f.OutputDir} as a mod at the bottom of MO2's list (it must win every conflict)."));
        }
        else f.Checks.Add((false, "No output folder is set in ESLifier yet; MO2's mods folder is the easiest place (it then shows up as a mod)."));
        if (Directory.Exists(inst.OverwriteDir) && Directory.EnumerateFileSystemEntries(inst.OverwriteDir).Any())
            f.Checks.Add((false, "MO2's overwrite folder is not empty: move its files into a mod first, so ESLifier's output can win over them."));
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}

/// <summary>One finding of the after-check: ok, missing, loses, stale, warn.</summary>
public sealed record EslCheckRow(string State, string Plugin, string Line);

public sealed class EslCheckReport
{
    public string Taken { get; set; } = "";
    public string? DataDir { get; set; }
    public string? OutputDir { get; set; }
    public string? OutputMod { get; set; }
    public bool OutputEnabled { get; set; }
    public List<string> Flagged { get; set; } = [];
    public List<string> Compacted { get; set; } = [];
    public int OutputFiles { get; set; }
    public int FullNow { get; set; }
    public int LightNow { get; set; }
    public List<EslCheckRow> Rows { get; set; } = [];
    public List<string> LogLines { get; set; } = [];
    public bool Ok => Rows.All(r => r.State is "ok" or "warn");
}

/// <summary>After ESLifier ran: its own records (ESLifier_Data: esl_flagged.json, compacted_and_patched.json,
/// Form_ID_Maps, ESLifier.log) against the output folder and the profile. Every plugin made light is in the output with
/// the light flag; every dependent of a compacted plugin (the plan's list, else every active plugin that lists it as a
/// master now) has a patched copy there; FaceGen and voice files of renumbered records exist under their new numbers;
/// the output is a ticked mod and every file in it wins; no output plugin whose own mod is off (its issue 143). Read
/// only: what is missing is said, never made.</summary>
public static class EslifierCheck
{
    public static EslCheckReport Run(Profile profile, string dataDir, string? outputDir, string? outputMod, EslSlotsReport? plan)
    {
        var r = new EslCheckReport { Taken = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), DataDir = dataDir, OutputDir = outputDir, OutputMod = outputMod };
        var inst = profile.Instance;
        if (outputDir == null || !Directory.Exists(outputDir))
        {
            r.Rows.Add(new("missing", "", $"ESLifier's output folder is not there ({outputDir ?? "not set"}): it has not run yet, or the folder moved."));
            return r;
        }
        r.Flagged = ReadList(Path.Combine(dataDir, "esl_flagged.json"));
        var compacted = ReadMap(Path.Combine(dataDir, "compacted_and_patched.json"));
        r.Compacted = compacted.Keys.Where(k => EspHeader.IsPlugin(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        r.OutputFiles = Directory.EnumerateFiles(outputDir, "*", SearchOption.AllDirectories).Count();
        if (r.Flagged.Count + r.Compacted.Count == 0)
            r.Rows.Add(new("warn", "", "ESLifier's records name no plugin it flagged or compacted yet."));

        // the output as an MO2 mod: in the mods folder, ticked, and winning every file it has
        var mods = profile.ModList();
        outputMod ??= Path.GetFullPath(Path.GetDirectoryName(outputDir)!).TrimEnd('\\').Equals(Path.GetFullPath(inst.ModsDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(outputDir) : null;
        r.OutputMod = outputMod;
        if (outputMod == null)
            r.Rows.Add(new("missing", "", $"The output folder is outside MO2's mods folder: install {outputDir} as a mod at the bottom of the list."));
        else
        {
            var entry = mods.FirstOrDefault(m => m.Name.Equals(outputMod, StringComparison.OrdinalIgnoreCase));
            r.OutputEnabled = entry?.Enabled == true;
            if (!r.OutputEnabled) r.Rows.Add(new("missing", "", $"The output mod '{outputMod}' is not ticked in MO2: nothing ESLifier made is used yet."));
        }

        // where each plugin wins without the output (the source copies) and with it
        var (winners, _) = EslSlots.Winners(profile);
        var others = profile.EnabledModsLowToHigh().Where(m => !m.Equals(outputMod, StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var p in r.Flagged.Concat(r.Compacted).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var copy = Path.Combine(outputDir, p);
            if (!File.Exists(copy)) { r.Rows.Add(new("missing", p, $"{p} is in ESLifier's records but not in its output folder: run Scan and Rebuild Output in ESLifier.")); continue; }
            EspHeader h;
            try { h = EspHeader.Read(copy); }
            catch (Exception e) when (e is IOException or InvalidDataException) { r.Rows.Add(new("missing", p, $"{p} in the output cannot be read: {e.Message}")); continue; }
            r.Rows.Add(h.Light ? new("ok", p, $"{p} is light in the output.") : new("missing", p, $"{p} in the output is not flagged light."));
        }

        VirtualData? v = null;
        foreach (var p in r.Compacted)
        {
            var made = new HashSet<string>(compacted[p].Select(Paths.Norm), StringComparer.Ordinal);
            var mapFile = Path.Combine(dataDir, "Form_ID_Maps", p.ToLowerInvariant() + "_FormIdMap.txt");
            var map = ReadFormIdMap(mapFile);
            if (map == null)
                r.Rows.Add(new("warn", p, $"No record-number map for {p} in ESLifier_Data\\Form_ID_Maps. Keep that folder: without it a rebuild renumbers differently and saves break."));
            // dependents: the plan's, else every active plugin that lists it as a master now (from the source copies)
            var planned = plan?.Plugins.FirstOrDefault(x => x.Name.Equals(p, StringComparison.OrdinalIgnoreCase))?.Dependents;
            var deps = planned ?? DependentsNow(profile, winners, p, outputMod);
            var patched = 0;
            foreach (var d in deps)
            {
                if (made.Contains(Paths.Norm(d)) && File.Exists(Path.Combine(outputDir, d))) { patched++; continue; }
                r.Rows.Add(new("missing", p, $"{d} uses {p} as a master but has no patched copy in the output: it would point at the old record numbers. " +
                                             "Run Scan and Rebuild Output in ESLifier; if it stays missing, it is a gap to report to ESLifier."));
            }
            if (deps.Count > 0 && patched == deps.Count)
                r.Rows.Add(new("ok", p, $"All {deps.Count} plugin{(deps.Count == 1 ? "" : "s")} that use {p} as a master {(deps.Count == 1 ? "has a" : "have")} patched {(deps.Count == 1 ? "copy" : "copies")}."));
            if (planned == null) r.Rows.Add(new("warn", p, "No Concord plan named its dependents (concord eslifier slots before the run); they were read from the profile now."));

            // FaceGen and voice of renumbered records: the files are named by the record number
            if (map is { Count: > 0 })
            {
                v ??= VirtualData.Build(profile);
                var missing = new List<string>();
                var renamed = 0;
                var stem = Paths.Norm(p);
                foreach (var (key, providers) in v.Files)
                {
                    if (providers.All(x => x.Layer.Equals(outputMod, StringComparison.OrdinalIgnoreCase))) continue;
                    var at = IdSpan(key, stem);
                    if (at < 0) continue;
                    var oldId = key.Substring(at, 6);
                    if (!map.TryGetValue(oldId, out var newId) || newId == oldId) continue;
                    var expected = key[..at] + newId + key[(at + 6)..];
                    if (File.Exists(Path.Combine(outputDir, expected.Replace('/', '\\')))) renamed++;
                    else missing.Add(key);
                }
                if (missing.Count > 0)
                    r.Rows.Add(new("missing", p, $"{missing.Count} FaceGen or voice file{(missing.Count == 1 ? "" : "s")} of renumbered records {(missing.Count == 1 ? "has" : "have")} no copy under the new number " +
                                                 $"(dark faces or silent lines), e.g. {missing[0]}."));
                else if (renamed > 0) r.Rows.Add(new("ok", p, $"{renamed} FaceGen / voice file{(renamed == 1 ? "" : "s")} renamed to the new numbers."));
            }
        }

        // the output wins every file it has; a plugin in it whose own mod is off keeps that plugin alive (issue 143)
        if (outputMod != null && r.OutputEnabled)
        {
            v ??= VirtualData.Build(profile);
            var losing = new List<string>();
            foreach (var full in Directory.EnumerateFiles(outputDir, "*", SearchOption.AllDirectories))
            {
                var rel = Paths.Norm(Path.GetRelativePath(outputDir, full));
                var w = v.Winner(rel);
                if (w != null && !w.Layer.Equals(outputMod, StringComparison.OrdinalIgnoreCase)) losing.Add($"{rel} (wins: {w.Layer})");
            }
            if (losing.Count > 0)
                r.Rows.Add(new("loses", "", $"{losing.Count} file{(losing.Count == 1 ? "" : "s")} of the output lose to another mod; move the output mod to the bottom of MO2's list. First: {string.Join(", ", losing.Take(5))}"));
            else r.Rows.Add(new("ok", "", "Every file of the output wins in MO2."));
        }
        foreach (var f in Directory.EnumerateFiles(outputDir).Where(EspHeader.IsPlugin))
        {
            var name = Path.GetFileName(f);
            var source = others.Any(m => File.Exists(Path.Combine(inst.ModsDir, m, name))) || File.Exists(Path.Combine(inst.DataDir, name));
            if (!source) r.Rows.Add(new("stale", name, $"{name} is in the output but its own mod is off or gone: the output keeps it alive. Run Scan and Rebuild Output in ESLifier."));
        }

        // the counts as the game sees them now
        var takesLight = VirtualData.TakesLight(profile);
        foreach (var p in VirtualData.ActivePluginsInOrder(profile, winners.ContainsKey))
        {
            if (!winners.TryGetValue(p, out var w)) continue;
            try
            {
                var light = EspHeader.Read(w.Path).Light || p.EndsWith(".esl", StringComparison.OrdinalIgnoreCase);
                if (light && takesLight) r.LightNow++; else r.FullNow++;
            }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        }

        var log = Path.Combine(dataDir, "ESLifier.log");
        if (File.Exists(log))
            foreach (var l in File.ReadLines(log))
                if (l.Contains("Possible missing patcher for", StringComparison.OrdinalIgnoreCase) || l.Contains("Failed to", StringComparison.OrdinalIgnoreCase))
                    r.LogLines.Add(l.Trim());
        if (r.LogLines.Count > 0)
            r.Rows.Add(new("warn", "", $"ESLifier's log has {r.LogLines.Count} line{(r.LogLines.Count == 1 ? "" : "s")} about files it could not patch (missing patchers or failures); each such file still has the old numbers."));
        return r;
    }

    /// <summary>Where the record number sits in a FaceGen / voice path of this plugin (ESLifier's own rule): FaceGen
    /// "...facegendata/(facegeom|facetint)/&lt;plugin&gt;/xx&lt;6 hex&gt;.nif|.dds", voice
    /// "sound/voice/&lt;plugin&gt;/&lt;type&gt;/&lt;topic&gt;_xx&lt;6 hex&gt;_&lt;n&gt;.ext"; -1 otherwise.</summary>
    public static int IdSpan(string key, string pluginNorm)
    {
        if (key.Contains("/facegendata/") && key.Contains("/" + pluginNorm + "/") && key.Length > 10 && (key.EndsWith(".nif") || key.EndsWith(".dds")))
            return key.Length - 10;
        if (key.StartsWith("sound/voice/" + pluginNorm + "/"))
        {
            var u = key.LastIndexOf('_');
            if (u > 6 && key.LastIndexOf('/') < u - 6) return u - 6;
        }
        return -1;
    }

    /// <summary>The Form_ID_Map: lines "old|new", each four little-endian bytes in hex (master byte last); old 6-hex
    /// number (lower case) -> new one (upper case, as ESLifier renames). Null when there is no map.</summary>
    public static Dictionary<string, string>? ReadFormIdMap(string file)
    {
        if (!File.Exists(file)) return null;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(file))
        {
            var parts = line.Trim().Split('|');
            if (parts.Length < 2 || parts[0].Length < 6 || parts[1].Length < 6) continue;
            try
            {
                static string Id(string hex) => Convert.ToHexString(Convert.FromHexString(hex[..6]).Reverse().ToArray());
                map[Id(parts[0]).ToLowerInvariant()] = Id(parts[1]).ToLowerInvariant();
            }
            catch (FormatException) { }
        }
        return map;
    }

    private static List<string> DependentsNow(Profile profile, Dictionary<string, (string Layer, string Path)> winners, string plugin, string? outputMod)
    {
        var inst = profile.Instance;
        var list = new List<string>();
        foreach (var p in VirtualData.ActivePluginsInOrder(profile, winners.ContainsKey))
        {
            if (!winners.TryGetValue(p, out var w)) continue;
            var path = w.Path;
            // the source copy, not ESLifier's patched one
            if (outputMod != null && w.Layer.Equals(outputMod, StringComparison.OrdinalIgnoreCase))
                path = profile.EnabledModsLowToHigh().Where(m => !m.Equals(outputMod, StringComparison.OrdinalIgnoreCase)).Reverse()
                    .Select(m => Path.Combine(inst.ModsDir, m, p)).Append(Path.Combine(inst.DataDir, p)).FirstOrDefault(File.Exists) ?? path;
            try { if (EspHeader.Read(path).Masters.Contains(plugin, StringComparer.OrdinalIgnoreCase)) list.Add(p); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        }
        return list;
    }

    private static List<string> ReadList(string file)
    {
        try { return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonArray a ? a.Select(x => x!.GetValue<string>()).ToList() : []; }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { return []; }
    }

    private static Dictionary<string, List<string>> ReadMap(string file)
    {
        var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o)
                foreach (var (k, val) in o)
                    d[k] = val is JsonArray a ? a.Select(x => x!.GetValue<string>()).ToList() : [];
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { }
        return d;
    }

    public static string Summary(EslCheckReport r)
    {
        var bad = r.Rows.Count(x => x.State is "missing" or "loses" or "stale");
        return $"ESLifier after-check: {r.Flagged.Count} flagged, {r.Compacted.Count} compacted, {r.OutputFiles:N0} files in the output; " +
               (bad == 0 ? "nothing missing" : $"{bad} thing{(bad == 1 ? "" : "s")} to fix") +
               (r.FullNow + r.LightNow > 0 ? $". Now {r.FullNow} of {EslSlots.FullLimit} full slots, {r.LightNow:N0} light." : ".");
    }

    public static string Render(EslCheckReport r)
    {
        var sb = new StringBuilder("# ESLifier after-check\n\n");
        sb.AppendLine($"Taken {r.Taken}. Output: {r.OutputDir ?? "(not set)"}{(r.OutputMod != null ? $" (MO2 mod '{r.OutputMod}', {(r.OutputEnabled ? "ticked" : "not ticked")})" : "")}.")
            .AppendLine().AppendLine(Summary(r)).AppendLine();
        foreach (var (state, title) in new[] { ("missing", "Missing"), ("loses", "Loses in MO2"), ("stale", "Stale"), ("warn", "Worth knowing"), ("ok", "Fine") })
        {
            var rows = r.Rows.Where(x => x.State == state).ToList();
            if (rows.Count == 0) continue;
            sb.AppendLine($"## {title} ({rows.Count})").AppendLine();
            foreach (var x in rows) sb.AppendLine($"- {x.Line}");
            sb.AppendLine();
        }
        if (r.LogLines.Count > 0)
        {
            sb.AppendLine("## From ESLifier's log").AppendLine();
            foreach (var l in r.LogLines.Take(50)) sb.AppendLine($"- {l}");
        }
        return sb.ToString();
    }
}
