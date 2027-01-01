// Part of Concord. Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using System.Globalization;
using System.Net;
using Concord.Core.Mo2;
using Concord.Core.Steward.PatchFind;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>A mod of the list the user picked. Title: its name on Nexus, once asked.</summary>
public sealed class PickedMod
{
    public string Name { get; set; } = "";
    public string? Title { get; set; }
    public long ModId { get; set; }
    public bool On { get; set; }
    public string? Page { get; set; }
}

/// <summary>One patch. Where: pc | download (its archive is there, not installed) | nexus. Sure: sure | likely | doubtful.
/// State: on | off | newer (you have an older file of it) | other (you have another file of its page) | "" (not on this PC).
/// Game: fits | other | unsaid (its author names no version) | unknown (your version is not known).</summary>
public sealed class FoundPatch
{
    public string Where { get; set; } = "";
    public string Sure { get; set; } = "";
    public string Name { get; set; } = "";
    public string? PageName { get; set; }
    public string? Author { get; set; }
    public string? Version { get; set; }
    public string? Date { get; set; }
    public long Size { get; set; }
    public long ModId { get; set; }
    public long FileId { get; set; }
    /// <summary>The picked mods it is for.</summary>
    public List<string> For { get; set; } = [];
    public string Why { get; set; } = "";
    public string? Doubt { get; set; }
    public string Game { get; set; } = "unsaid";
    public string GameSay { get; set; } = "";
    public string State { get; set; } = "";
    public string StateSay { get; set; } = "";
    public string? Folder { get; set; }
    public List<string> Plugins { get; set; } = [];
    /// <summary>The file on its Nexus page.</summary>
    public string? Page { get; set; }
    /// <summary>File numbers of older files with the same name on the page.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public HashSet<string> Older { get; set; } = [];
}

public sealed class FindPatchesReport
{
    public string Taken { get; set; } = "";
    public string? Runtime { get; set; }
    public List<PickedMod> Mods { get; set; } = [];
    /// <summary>When Nexus gave these answers; null: Nexus was not asked and nothing was saved.</summary>
    public string? Asked { get; set; }
    /// <summary>asked | saved | no (Internet = Never) | ask (nobody has said yes yet).</summary>
    public string Nexus { get; set; } = "";
    public string Say { get; set; } = "";
    public List<FoundPatch> Found { get; set; } = [];
    public List<string> Searched { get; set; } = [];
    public List<string> NotSearched { get; set; } = [];
    /// <summary>The button "Hand it to Mod Organizer" may be shown (Mo2HandOver.On).</summary>
    public bool HandOver { get; set; }
}

/// <summary>Patches between two or more mods of the list (0.2.3): what is on this PC first, then what Nexus' public lookup
/// knows. Only names, requirements and file lists are compared, so every find says why it is there. Installs nothing.</summary>
public static class FindPatches
{
    public const int MaxMods = 5;

    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "find-patches.json");

    // ---------- this PC ----------

    private sealed record Folder(string Name, string Dir, bool On, ModMeta Meta, long ModId, List<string> Plugins);

    /// <summary>What the search reads of the list: its mod folders with their plugins and Nexus numbers.</summary>
    public sealed class Pc
    {
        private readonly Instance _inst;
        private readonly List<Folder> _folders = [];
        private readonly HashSet<string> _active;

        public Pc(Instance inst, Profile profile)
        {
            _inst = inst;
            _active = PatchIndex.ActivePlugins(profile);
            foreach (var m in profile.ModList().Where(m => !m.Separator && !m.Unmanaged))
            {
                var dir = Path.Combine(inst.ModsDir, m.Name);
                if (!Directory.Exists(dir)) continue;
                ModMeta meta;
                List<string> plugins;
                try
                {
                    meta = ModMeta.Read(dir);
                    plugins = Directory.EnumerateFiles(dir).Where(IsPlugin).Select(f => Path.GetFileName(f)).ToList();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Unread++; continue; }
                var id = long.TryParse(meta.ModId, NumberStyles.None, CultureInfo.InvariantCulture, out var l) && IsSkyrimSe(meta.GameName) ? l : 0;
                _folders.Add(new Folder(m.Name, dir, m.Enabled, meta, id, plugins));
            }
        }

        public int Unread { get; private set; }
        public IEnumerable<string> Names => _folders.Select(f => f.Name);

        /// <summary>The mod the user means: its exact name, else the only one that has these words in it.</summary>
        public (PickedMod? Mod, List<string> Close) Pick(string text)
        {
            var hit = _folders.FirstOrDefault(f => f.Name.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase));
            var close = _folders.Where(f => f.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (hit == null && close.Count == 1) hit = close[0];
            if (hit == null || text.Trim() == "") return (null, close.OrderBy(f => !f.On).ThenBy(f => f.Name.Length).Select(f => f.Name).Take(6).ToList());
            return (new PickedMod { Name = hit.Name, ModId = hit.ModId, On = hit.On, Page = hit.ModId > 0 ? PageOf(hit.ModId) : null }, []);
        }

        private Folder? Of(PickedMod m) => _folders.FirstOrDefault(f => f.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase));

        internal List<(string Folder, bool On, ModMeta Meta)> OfPage(long modId) =>
            _folders.Where(f => f.ModId == modId).Select(f => (f.Name, f.On, f.Meta)).ToList();

        internal (string Folder, bool On)? WithPlugin(string plugin) =>
            _folders.Where(f => f.Plugins.Contains(plugin, StringComparer.OrdinalIgnoreCase)).OrderByDescending(f => f.On)
                .Select(f => ((string, bool)?)(f.Name, f.On && _active.Contains(plugin))).FirstOrDefault();

        /// <summary>Patches the user has already: plugins that need plugins of two picked mods, then folders and downloads
        /// named after two of them.</summary>
        internal List<FoundPatch> Patches(IReadOnlyList<PickedMod> mods, IReadOnlyList<PatchNames> names)
        {
            var found = new List<FoundPatch>();
            var own = mods.Select(m => new HashSet<string>(Of(m)?.Plugins ?? [], StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var f in _folders)
            {
                var self = Enumerable.Range(0, mods.Count).FirstOrDefault(i => mods[i].Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase), -1);
                var byPlugin = new List<(string Plugin, List<int> For)>();
                if (own.Count(o => o.Count > 0) >= 2)
                    foreach (var p in f.Plugins)
                    {
                        if (PatchIndex.TryReadMasters(Path.Combine(f.Dir, p)) is not { } masters) continue;
                        var hit = Enumerable.Range(0, mods.Count).Where(i => i == self || masters.Any(own[i].Contains)).ToList();
                        // a picked mod that simply needs the other one is no patch unless a plugin beside its first one does
                        if (hit.Count >= 2 && (self < 0 || f.Plugins.Count > 1 && names.Where((_, i) => i != self && hit.Contains(i)).Any(n => n.In(p) != Named.No)))
                            byPlugin.Add((p, hit));
                    }
                if (byPlugin.Count > 0)
                {
                    var on = byPlugin.Where(p => _active.Contains(p.Plugin)).Select(p => p.Plugin).ToList();
                    var all = byPlugin.Select(p => p.Plugin).ToList();
                    var isOn = f.On && on.Count == all.Count;
                    found.Add(Here(f, "sure", byPlugin.SelectMany(p => p.For).Distinct().Order().Select(i => mods[i].Name).ToList(),
                        self >= 0 ? $"{all[0]} is inside {f.Name} itself and needs plugins of the other mod too."
                            : all.Count == 1 ? $"{all[0]} needs plugins of both mods." : $"{all.Count} of its plugins need plugins of both mods.",
                        isOn, all, isOn ? "You have it and it is on." : !f.On ? "You have it, but the mod is turned off in Mod Organizer. Nothing to download."
                            : $"You have it, but {string.Join(", ", all.Except(on))} is turned off in the plugin list. Nothing to download."));
                    continue;
                }
                if (self >= 0) continue;
                var said = Enumerable.Range(0, mods.Count).Where(i => names[i].In(f.Name) == Named.Full).ToList();
                if (said.Count < 2) continue;
                var allOn = f.On && f.Plugins.All(_active.Contains);
                found.Add(Here(f, "likely", said.Select(i => mods[i].Name).ToList(), "Its name in Mod Organizer has both mods in it.", allOn, f.Plugins,
                    allOn ? "You have it and it is on." : f.On ? "You have it, but not all of its plugins are on. Nothing to download."
                        : "You have it, but it is turned off in Mod Organizer. Nothing to download."));
            }
            found.AddRange(Downloads(mods, names, found));
            return found;
        }

        private static FoundPatch Here(Folder f, string sure, List<string> mods, string why, bool on, List<string> plugins, string say) => new()
        {
            Where = "pc", Sure = sure, Name = f.Name, For = mods, Why = why, State = on ? "on" : "off", StateSay = say, Folder = f.Name, Plugins = plugins,
            ModId = f.ModId, FileId = f.Meta.FileIds is { Count: 1 } one && long.TryParse(one[0], out var id) ? id : 0, Version = f.Meta.Version,
            Page = f.ModId > 0 ? PageOf(f.ModId) : null,
        };

        // Mod Organizer writes NAME.meta beside each download it knows
        private List<FoundPatch> Downloads(IReadOnlyList<PickedMod> mods, IReadOnlyList<PatchNames> names, List<FoundPatch> have)
        {
            var found = new List<FoundPatch>();
            if (!Directory.Exists(_inst.DownloadsDir)) return found;
            var installed = _folders.Select(f => f.Meta.InstallationFile).OfType<string>().Select(f => Path.GetFileName(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fileIds = _folders.SelectMany(f => f.Meta.FileIds ?? []).ToHashSet();
            foreach (var file in Directory.EnumerateFiles(_inst.DownloadsDir))
            {
                if (Path.GetExtension(file).ToLowerInvariant() is not (".7z" or ".zip" or ".rar") || installed.Contains(Path.GetFileName(file))) continue;
                IniFile? meta = null;
                try { if (File.Exists(file + ".meta")) meta = IniFile.Load(file + ".meta"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                string? Get(string key) => meta?.Get("General", key) is { Length: > 0 } v ? v : null;
                if (Get("fileID") is { } fid && fid != "0" && fileIds.Contains(fid)) continue;
                var text = $"{Get("name")} | {Get("modName")} | {Path.GetFileNameWithoutExtension(file)}";
                var said = Enumerable.Range(0, mods.Count).Where(i => names[i].In(text) == Named.Full).ToList();
                if (said.Count < 2) continue;
                long Id(string key) => long.TryParse(Get(key), out var n) && IsSkyrimSe(Get("gameName")) ? n : 0;
                found.Add(new FoundPatch
                {
                    Where = "download", Sure = "likely", Name = Get("name") ?? Path.GetFileName(file), PageName = Get("modName"), Version = Get("version"),
                    For = said.Select(i => mods[i].Name).ToList(), Why = "The name of the download has both mods in it.", ModId = Id("modID"), FileId = Id("fileID"),
                    StateSay = $"Already downloaded, not installed: {Path.GetFileName(file)}", Page = Id("modID") > 0 ? PageOf(Id("modID"), Id("fileID")) : null,
                });
            }
            return found;
        }

        private static bool IsPlugin(string file) => Path.GetExtension(file).ToLowerInvariant() is ".esp" or ".esm" or ".esl";
    }

    // MO2 writes SkyrimSE (or SkyrimVR on VR instances, whose Nexus pages still live under skyrimspecialedition)
    private static bool IsSkyrimSe(string? game) => string.IsNullOrEmpty(game) || game.Equals("SkyrimSE", StringComparison.OrdinalIgnoreCase) ||
        game.Equals("SkyrimVR", StringComparison.OrdinalIgnoreCase) ||
        game.Equals("skyrimspecialedition", StringComparison.OrdinalIgnoreCase);

    internal static string PageOf(long modId, long fileId = 0) =>
        $"https://www.nexusmods.com/skyrimspecialedition/mods/{modId}" + (fileId > 0 ? $"?tab=files&file_id={fileId}" : "");

    // ---------- the answer ----------

    /// <summary>Puts this PC and the Nexus answers together. facts null: Nexus was not asked and nothing is saved.</summary>
    public static FindPatchesReport Build(Pc pc, IReadOnlyList<PickedMod> mods, PatchFacts? facts, string nexus, string? runtime, DateTime now)
    {
        foreach (var m in mods) m.Title = facts?.Pages.GetValueOrDefault(m.ModId)?.Name is { Length: > 0 } t ? t : null;
        var names = Names(mods, facts, pc.Names);
        var r = new FindPatchesReport { Taken = now.ToString("s"), Runtime = runtime, Mods = [.. mods], Asked = facts?.Asked, Nexus = nexus, HandOver = Mo2HandOver.On };
        var here = pc.Patches(mods, names);
        var found = new List<FoundPatch>(here);
        r.Searched.Add("Your mods in Mod Organizer, also the ones that are turned off, and your downloads");
        if (pc.Unread > 0) r.NotSearched.Add($"{pc.Unread} mod folder(s) on this PC could not be read");
        if (facts != null)
        {
            foreach (var f in facts.Pages.Values.SelectMany(p => Judge(p, facts, mods, names)))
            {
                f.Game = GameFit(f, facts, runtime, out var say);
                f.GameSay = say;
                if (Merge(f, here, pc)) continue;
                found.Add(f);
            }
            r.Searched.AddRange(facts.Searched);
            r.NotSearched.AddRange(facts.NotSearched);
        }
        else r.NotSearched.Add(nexus == "no" ? Offline.WindowNever ? "Nexus: the Internet setting is Never" : "Nexus: it was not asked this time" : nexus == "ask" ? "Nexus: nobody has said yes to asking it yet" : "Nexus: it did not answer");
        foreach (var (m, n) in mods.Zip(names))
            if (m.ModId == 0)
                r.NotSearched.Add($"The Nexus page of {m.Name}: Mod Organizer has no Nexus number for it, " +
                                  (n.HasWords ? "so only its name was searched" : "and its name has no word Concord could search for"));
            else if (!n.HasWords) r.NotSearched.Add($"The name {m.Name}: it has no word Concord could search for, so only its page counts");
        r.Found = [.. found.OrderBy(Rank).ThenBy(f => mods.All(m => m.ModId != f.ModId)).ThenByDescending(f => f.For.Count).ThenByDescending(f => f.Date, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
        r.Say = Say(r);
        return r;
    }

    internal static List<PatchNames> Names(IReadOnlyList<PickedMod> mods, PatchFacts? facts, IEnumerable<string> list)
    {
        var names = mods.Select(m => new PatchNames(m.Title ?? m.Name)).ToList();
        var longer = list.Concat(facts?.Others ?? []).Concat(mods.Select(m => m.Title ?? m.Name)).ToList();
        foreach (var n in names)
            foreach (var o in longer) n.AddOther(o);
        return names;
    }

    // what needs no download, then the surest; what is on already helps less than a find, a doubtful one comes last
    private static int Rank(FoundPatch f) => f.Sure == "doubtful" ? 5 : f.State == "off" ? 0 : f.Where == "download" ? 1 : f.State == "on" ? 4 : f.Sure == "sure" ? 2 : 3;

    private static string Say(FindPatchesReport r)
    {
        var who = r.Mods.Count == 2 ? $"{r.Mods[0].Name} and {r.Mods[1].Name}" : $"any two of these {r.Mods.Count} mods";
        var good = r.Found.Count(f => f.Sure != "doubtful");
        var doubtful = r.Found.Count - good;
        var where = r.Asked == null ? " on this PC" : "";
        if (r.Found.Count == 0)
            return $"No patch found{where} between {who}. The mods may not need one, or its author gave it another name." + (r.Asked == null ? " Nexus was not searched." : "");
        if (good == 0) return $"No sure patch found{where} between {who}. {Count(doubtful, "doubtful find")} below: read the page before you use one.";
        return $"{Count(good, "patch", "patches")} found{where} between {who}" + (doubtful > 0 ? $", and {Count(doubtful, "doubtful one")}." : ".");
    }

    private static string Count(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";

    // the same patch is on the PC: its line gets what Nexus says, and no second line is made
    private static bool Merge(FoundPatch f, List<FoundPatch> here, Pc pc)
    {
        var same = here.FirstOrDefault(h => h.ModId == f.ModId && h.FileId == f.FileId && h.FileId > 0);
        var have = pc.OfPage(f.ModId);
        var id = f.FileId.ToString(CultureInfo.InvariantCulture);
        var exact = have.Where(h => h.Meta.FileIds?.Contains(id) == true).ToList();
        if (same == null && exact.Count > 0) same = here.FirstOrDefault(h => h.Folder != null && exact.Any(e => e.Folder == h.Folder));
        if (same != null)
        {
            (same.PageName, same.Author, same.Date, same.Size, same.Page, same.FileId) = (f.PageName, f.Author, f.Date, f.Size, f.Page, f.FileId);
            (same.Game, same.GameSay) = (f.Game, f.GameSay);
            if (same.Where == "download" && f.Sure == "sure") (same.Sure, same.Why) = (f.Sure, f.Why);
            return true;
        }
        // a patch that is one choice of an installer: what counts is whether its plugin is there
        if (f.Plugins.Select(p => pc.WithPlugin(p)).FirstOrDefault(p => p != null) is { } plugin)
        {
            (f.State, f.Folder) = (plugin.On ? "on" : "off", plugin.Folder);
            f.StateSay = plugin.On ? $"You have its plugin in {plugin.Folder}, and it is on." : $"You have its plugin in {plugin.Folder}, but it is turned off. Nothing to download.";
            // the mod folder that holds it is a line of its own already
            return here.Any(h => h.Folder == plugin.Folder);
        }
        if (exact.Count > 0)
        {
            var e = exact.OrderByDescending(x => x.On).First();
            f.Folder = e.Folder;
            if (f.Plugins.Count > 0) (f.State, f.StateSay) = ("other", $"You have this file in {e.Folder}, without the patch. Install it again and choose the patch in its installer.");
            else (f.State, f.StateSay) = e.On ? ("on", $"You have it in {e.Folder}, and it is on.") : ("off", $"You have it in {e.Folder}, but it is turned off. Nothing to download.");
        }
        else if (have.Count > 0)
        {
            var e = have.OrderByDescending(x => x.On).First();
            f.Folder = e.Folder;
            var old = e.Meta.FileIds?.Any(x => f.Older.Contains(x)) == true;
            (f.State, f.StateSay) = old
                ? ("newer", $"You have an older one in {e.Folder}{(e.Meta.Version is { } v ? $" (version {v})" : "")}. This one replaced it.")
                : ("other", $"You have another file of this page in {e.Folder}. Check that you do not have the patch already.");
        }
        else f.StateSay = "Not on this PC.";
        return false;
    }

    // ---------- what a page's words are worth ----------

    private static IEnumerable<FoundPatch> Judge(PatchPage p, PatchFacts facts, IReadOnlyList<PickedMod> mods, IReadOnlyList<PatchNames> names)
    {
        if (p.Gone) return [];
        var all = Enumerable.Range(0, mods.Count).ToList();
        var own = all.FindIndex(i => mods[i].ModId == p.ModId && p.ModId > 0);
        var needs = all.Where(i => mods[i].ModId > 0 && p.Needs.Contains(mods[i].ModId)).ToHashSet();
        var title = all.Where(i => i != own && names[i].In(p.Name) == Named.Full).ToHashSet();
        var tied = needs.Union(title).ToHashSet();
        if (own >= 0) tied = [own];
        var foreign = PatchNames.SaysTranslation(p.Name);
        var files = p.Files.Where(f => f.Category is not ("REMOVED" or "OLD_VERSION" or "ARCHIVED" or "DELETED")).OrderByDescending(f => f.Date).ToList();
        var found = new List<FoundPatch>();
        FoundPatch Take(PageFile f, string sure, IEnumerable<int> who, string why, string? doubt = null, List<string>? plugins = null)
        {
            if (foreign || PatchNames.SaysTranslation(f.Name)) (sure, doubt) = ("doubtful", "It looks like a translation of a patch, not the patch itself.");
            return new FoundPatch
            {
                Where = "nexus", Sure = sure, Name = Plain(f.Name), PageName = Plain(p.Name), Author = Plain(p.Author), Version = f.Version, Size = f.Size, ModId = p.ModId, FileId = f.FileId,
                Date = f.Date is > 0 and < 253_402_300_800 ? DateTimeOffset.FromUnixTimeSeconds(f.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
                For = who.Distinct().Order().Select(i => mods[i].Name).ToList(), Why = why, Doubt = doubt, Plugins = plugins ?? [], Page = PageOf(p.ModId, f.FileId),
                Older = p.Files.Where(o => o.FileId != f.FileId && o.Date <= f.Date && Same(o.Name, f.Name)).Select(o => o.FileId.ToString(CultureInfo.InvariantCulture)).ToHashSet(),
            };
        }

        foreach (var f in files)
        {
            var inside = facts.Hits.Where(h => h.FileId == f.FileId).Select(h => Path.GetFileName(h.Path)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(x => (Plugin: x, For: all.Where(i => names[i].In(Path.GetFileNameWithoutExtension(x)) == Named.Full).ToHashSet()))
                .Where(x => own >= 0 ? x.For.Any(i => i != own) : x.For.Count >= 2).ToList();
            var said = all.Where(i => i != own && names[i].In(f.Name) == Named.Full).ToHashSet();
            if (inside.Count > 0)
            {
                var who = inside.SelectMany(x => x.For).Union(own >= 0 ? [own] : []).ToList();
                var what = inside.Count == 1 ? $"It holds {inside[0].Plugin}" : $"It holds {inside.Count} plugins named after them, such as {inside[0].Plugin}";
                var plugins = inside.Select(x => x.Plugin).ToList();
                found.Add(own >= 0 ? Take(f, "sure", who, $"{what}. It is on the page of {mods[own].Name} itself.", null, plugins)
                    // named after one mod, needing none, no word of a patch: the mod again, uploaded by somebody else
                    : needs.Count == 0 && title.Count == 1 && !PatchNames.SaysPatch(p.Name)
                        ? Take(f, "doubtful", who, $"{what}. {Tie(needs, title)}", $"It may be a copy or a changed version of {List(title)}, not only the patch.", plugins)
                    : tied.Count > 0 ? Take(f, "sure", who, $"{what}. {Tie(needs, title)}", null, plugins)
                    : Take(f, "doubtful", who, $"{what}.", "Its page does not say that it needs one of your mods. The patch may be for a third mod.", plugins));
            }
            else if (own >= 0 && said.Count > 0) found.Add(Take(f, "sure", said.Append(own), $"A file on the page of {mods[own].Name} itself, named after {List(said)}."));
            else if (own < 0 && said.Count >= 2)
                found.Add(needs.Count > 0 ? Take(f, "sure", said, $"The file is named after both mods. {Tie(needs, [])}")
                    : Take(f, "likely", said, "The file is named after both mods. Its page does not list one of them as needed."));
        }
        if (found.Count > 0) return found.OrderByDescending(f => f.Sure == "sure").ThenByDescending(f => f.Date, StringComparer.Ordinal).Take(4);
        if (own >= 0 || files.Count == 0) return [];

        // nothing names one file: the page as a whole
        var patch = PatchNames.SaysPatch(p.Name);
        var shortly = all.Where(i => !tied.Contains(i) && (names[i].In(p.Name) != Named.No || files.Any(f => names[i].In(f.Name) != Named.No))).ToList();
        var main = files.Where(f => f.Category == "MAIN").ToList();
        if (main.Count == 0) main = files.Take(1).ToList();
        var more = main.Count > 2 ? $" The page has {main.Count} main files: choose on the page." : "";
        List<FoundPatch> Page(string sure, IEnumerable<int> who, string why, string? doubt = null)
        {
            var w = who.ToList();
            return main.Take(main.Count > 2 ? 1 : 2).Select(f => Take(f, sure, w, why + more, doubt)).ToList();
        }
        if (title.Count >= 2) return Page(patch || needs.Count >= 2 ? needs.Count > 0 ? "sure" : "likely" : "likely", title, "The page is named after both mods. " + (needs.Count > 0 ? Tie(needs, []) : "It does not list one of them as needed."));
        // it needs mods nobody picked too, and does not name both: a patch for one of those
        var third = p.Needs.Count(n => mods.All(m => m.ModId != n));
        // a collection that needs half a list says nothing about these two
        if (needs.Count >= 2 && third > 10 && names.All(n => n.In(p.Name) == Named.No)) return [];
        if (needs.Count >= 2 && third > 0 && names.Count(n => n.In(p.Name) != Named.No) < 2)
            return Page("doubtful", needs, "Its page needs both mods.", $"It also needs {Count(third, "mod")} you did not pick. " + (patch ? $"The patch may be for {(third == 1 ? "that one" : "those")}." : "It may be a mod of its own, not a patch."));
        if (needs.Count >= 2)
            return patch || title.Count > 0 ? Page("likely", needs, "Its page needs both mods.")
                : Page("doubtful", needs, "Its page needs both mods.", "It may be a mod of its own that uses both, not a patch.");
        if (tied.Count >= 2)
            return patch ? Page("likely", tied, Tie(needs, title)) : Page("doubtful", tied, Tie(needs, title), "The page does not call itself a patch.");
        if (tied.Count == 1 && shortly.Count > 0)
            return Page("doubtful", tied.Concat(shortly), Tie(needs, title) + $" It seems to name {List(shortly)} too.", "Only a short form of the name fits. Another mod can have the same one.");
        return [];

        string List(IEnumerable<int> who) => string.Join(" and ", who.Distinct().Order().Select(i => mods[i].Name));
        string Tie(HashSet<int> need, HashSet<int> call) =>
            (need.Count > 0 ? $"Its page needs {List(need)}." : "") + (call.Except(need).Any() ? $"{(need.Count > 0 ? " " : "")}Its page is named after {List(call.Except(need))}." : "");
    }

    private static string Plain(string s) => WebUtility.HtmlDecode(s).Trim();

    private static bool Same(string a, string b)
    {
        static List<string> T(string s) => PatchNames.Tokens(s).Where(t => !t.All(char.IsDigit) && t != "v").ToList();
        return T(a).SequenceEqual(T(b));
    }

    private static string GameFit(FoundPatch f, PatchFacts facts, string? runtime, out string say)
    {
        var file = facts.Pages[f.ModId].Files.First(x => x.FileId == f.FileId);
        var spans = FixItFiles.Games(file.Name).Concat(FixItFiles.Games(file.Description)).ToList();
        if (!Version.TryParse(runtime, out var v) || v.Build < 0)
        {
            say = "Concord does not know your game version.";
            return "unknown";
        }
        var game = new Version(v.Major, v.Minor, v.Build);
        bool Has(FixItFiles.GameSpan s) => s.Lo.CompareTo(game) <= 0 && s.Hi.CompareTo(game) >= 0;
        if (spans.FirstOrDefault(s => !s.Not && Has(s)) is { } fits)
        {
            say = $"Its author writes \"{fits.Said}\". Your game is {game}.";
            return "fits";
        }
        if (spans.FirstOrDefault(s => !s.Not) is { } other || (other = spans.FirstOrDefault(Has)) != null)
        {
            say = $"Its author writes \"{(other.Not ? "not for " : "")}{other.Said}\". Your game is {game}.";
            return "other";
        }
        say = $"Its author does not name a game version. Your game is {game}.";
        return "unsaid";
    }
}
