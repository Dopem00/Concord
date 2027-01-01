// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/patchfind/PatchIndex.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: re-based on Concord's MO2 readers (Mo2/Instance, Mo2/Profile, IniFile) and plugin header
// reader (Formats/Esp) instead of SkySteward.Mo2; an instance under two roots is read once; the target's ignored mods
// (concord ignore) stay out of its active set; printed lines go to the caller's writer.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
using System.Diagnostics;
using Concord.Core.Formats;
using Concord.Core.Mo2;

namespace Concord.Core.Steward.PatchFind;

/// <summary>The sweep behind patchfind: every MO2 instance under the
/// search roots with its active plugins, every plugin of every instance indexed by each master and by each master pair it
/// reconciles, and the download pool's archives by name. A caller that records
/// where it searched (the hit list) passes <c>searched</c> and <c>notSearched</c>.</summary>
public sealed class PatchIndex
{
    public required List<ListInstance> Instances { get; init; }
    public required ListInstance Target { get; init; }
    public required Dictionary<(string, string), List<Found>> ByPair { get; init; }
    public required Dictionary<string, List<Found>> ByMaster { get; init; }
    public required Dictionary<string, List<Found>> SeenPlugin { get; init; }
    public required int Scanned { get; init; }
    public required int Unreadable { get; init; }
    public required List<(string File, string Name, string ModName)> PoolNames { get; init; }

    // "Masters both" carries information only when both sides are things a plugin could choose not to
    // master. Everything masters Skyrim.esm, so a pair with a base-game master on one side narrows
    // nothing, and a match found through it rests ENTIRELY on the record overlap. Marked, not hidden:
    // the record test is still exact, but the pair test behind it is doing no work.
    // USSEP is not base game but behaves the same way here — nearly everything masters it — so it is
    // listed for the same reason, not because it is vanilla.
    public static readonly HashSet<string> Ubiquitous = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm",
        "SkyrimVR.esm", "Unofficial Skyrim Special Edition Patch.esp",
    };

    // GENERATED plugins are never an answer to "where can I get a patch". DynDOLOD, ParallaxGen,
    // Synthesis and Reqtificator write these from whatever load order they were run against, so the
    // copy sitting in another list describes THAT list's mods and paths, not the target's. Worse, they
    // are regenerated: a fix imported from one goes stale on the next run. They do genuinely override
    // the records — the first run had DynDOLOD.esp and PG_1.esp filling candidate lists — so they are
    // excluded explicitly and COUNTED, not silently dropped.
    public static readonly HashSet<string> Generated = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "DynDOLOD.esm", "DynDOLOD.esp", "Occlusion.esp", "PGPatcher.esp", "PG_1.esp",
        "Synthesis.esp", "Requiem for the Indifferent.esp", "TexGen_Output.esp",
    };

    // Compare as normalised full paths: the configured target may carry forward slashes or a trailing separator
    // (hand-written), the discovered directory never does.
    public static string Norm(string d) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(d));

    /// <summary>Is <paramref name="dir"/> inside one of <paramref name="roots"/> (or one of them)?</summary>
    public static bool UnderAny(IEnumerable<string> roots, string dir) =>
        roots.Any(r => (Norm(dir) + Path.DirectorySeparatorChar).StartsWith(Norm(r) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every ModOrganizer.ini under the roots (to depth 3), each instance folder once. A recursive enumeration
    /// THROWS partway through on the first unreadable directory (a drive root has System Volume Information), losing
    /// every result found so far, so the walk is manual: one denied folder costs that folder and nothing else.</summary>
    public static List<string> FindInstanceFolders(IEnumerable<string> roots, Action<string, string, string>? notSearched = null)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) { notSearched?.Invoke("root", root, "the search root does not exist"); continue; }
            var stack = new Stack<(string Dir, int Depth)>();
            stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var (dir0, depth) = stack.Pop();
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir0, "ModOrganizer.ini"))
                    {
                        var dir = Path.GetDirectoryName(f)!;
                        if (dir.Contains("$RECYCLE", StringComparison.OrdinalIgnoreCase)) continue;
                        if (seen.Add(Norm(dir))) found.Add(dir);
                    }
                    if (depth < 3)
                        foreach (var sub in Directory.EnumerateDirectories(dir0))
                        {
                            var leaf = Path.GetFileName(sub);
                            if (leaf.StartsWith('$') || leaf.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
                            stack.Push((sub, depth + 1));
                        }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* unreadable directory: skip it, keep everything else */ }
            }
        }
        return found;
    }

    /// <summary>The instance in <paramref name="dir"/> through Concord's reader, refusing a mods folder Concord would have
    /// to guess (a relative path in ModOrganizer.ini resolves against whatever folder Concord runs in) or that is gone.</summary>
    public static Instance OpenInstance(string dir)
    {
        var raw = IniFile.Load(Path.Combine(dir, "ModOrganizer.ini")).Get("Settings", "mod_directory");
        if (!string.IsNullOrEmpty(raw) && !raw.Contains("%BASE_DIR%", StringComparison.OrdinalIgnoreCase) && !Path.IsPathFullyQualified(raw))
            throw new InvalidOperationException($"the configured mods folder '{raw}' is not a full path");
        var inst = new Instance(dir);
        if (!Directory.Exists(inst.ModsDir)) throw new InvalidOperationException($"the configured mods folder '{inst.ModsDir}' does not exist");
        return inst;
    }

    /// <summary>What a profile has switched on, for applicability (no order is measured): plugins.txt's ticked plugins plus
    /// the ones the game loads without it - its base masters, and Skyrim.ccc's entries whose file is in Data. Plugins
    /// only ignored mods provide are left out.</summary>
    public static HashSet<string> ActivePlugins(Profile profile)
    {
        var ignored = profile.IgnoredPlugins();
        var active = new HashSet<string>(profile.Plugins().Where(p => p.Active && !ignored.Contains(p.Name)).Select(p => p.Name),
            StringComparer.OrdinalIgnoreCase);
        foreach (var m in Vfs.VirtualData.GameMasters(profile.Instance)) active.Add(m);
        var inst = profile.Instance;
        if (!string.IsNullOrEmpty(inst.GamePath) && Path.IsPathFullyQualified(inst.GamePath))
            foreach (var p in Vfs.VirtualData.ImplicitPlugins(inst))
                if (!active.Contains(p) && File.Exists(Path.Combine(inst.DataDir, p))) active.Add(p);
        return active;
    }

    /// <summary>The plugin's declared masters, read off the TES4 header by Concord's reader; null when the file is not a
    /// readable plugin (an empty or truncated file, or an empty master name, makes no claim, and the caller must not
    /// invent one).</summary>
    public static IReadOnlyList<string>? TryReadMasters(string path)
    {
        try
        {
            var len = new FileInfo(path).Length;
            EspHeader h;
            using (var fs = File.OpenRead(path))
            {
                Span<byte> head = stackalloc byte[8];
                if (fs.Read(head) != 8) return null;
                var size = BitConverter.ToUInt32(head[4..]);
                // the whole header record must be there: a truncated one would read as fewer masters than it declares
                if (size == 0 || size > 1 << 24 || 24 + (long)size > len) return null;
            }
            h = EspHeader.Read(path);
            if (h.Masters.Any(m => m.Length == 0)) return null;
            // stewardmerge1221 (Grok p337 (3)): EspHeader clips a subrecord that runs past the header and does not check
            // the end, so a damaged header of full length could give a partial list; SkySteward's SkyWright reader (ported by the
            // author-reading lane) refuses those, so a header it cannot walk exactly makes no claim here either
            return AuthorReading.ProfileFacts.TryReadMasters(path) is null ? null : h.Masters;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
    }

    /// <summary>The sweep, or null when the target instance is not among the instances found (said on <paramref name="err"/>).</summary>
    /// <param name="targetIgnored">the workspace's ignore list for the target profile (concord ignore)</param>
    public static PatchIndex? Build(List<string> roots, string target, string? targetProfile, string? downloadPool, Stopwatch sw,
        TextWriter o, TextWriter err, Action<string, string, string>? searched = null, Action<string, string, string>? notSearched = null,
        IEnumerable<string>? targetIgnored = null)
    {
        // ---------------------------------------------------------------------------------------
        // 1. Find every MO2 instance
        // ---------------------------------------------------------------------------------------
        var instances = new List<ListInstance>();
        foreach (var dir in FindInstanceFolders(roots, notSearched))
        {
            string profileName;
            HashSet<string> active, modsOn, left;
            Instance inst;
            try
            {
                inst = OpenInstance(dir);
                bool isTarget = string.Equals(Norm(dir), Norm(target), StringComparison.OrdinalIgnoreCase);
                profileName = isTarget && !string.IsNullOrWhiteSpace(targetProfile) ? targetProfile! : inst.SelectedProfile;
                if (string.IsNullOrWhiteSpace(profileName)) throw new InvalidOperationException("ModOrganizer.ini selects no readable profile");
                var profile = inst.Profile(profileName, isTarget ? targetIgnored : null);
                // Applicability, not an order measured: implicit always-on masters count too.
                active = ActivePlugins(profile);
                // as Mod Organizer has them, whatever Concord's own ignore list says
                modsOn = profile.ModList().Where(m => m is { Enabled: true, Separator: false }).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var ignored = profile.IgnoredPlugins();
                left = profile.Plugins().Where(p => p.Active && ignored.Contains(p.Name)).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                notSearched?.Invoke("instance", dir, ex.Message);
                err.WriteLine($"Cannot read MO2 instance '{dir}': {ex.Message}; check its settings in MO2.");
                continue;
            }
            instances.Add(new ListInstance(Path.GetFileName(Norm(dir)), dir, inst.ModsDir, profileName, active, modsOn, left));
        }

        var targetInst = instances.FirstOrDefault(i => string.Equals(Norm(i.Dir), Norm(target), StringComparison.OrdinalIgnoreCase));
        o.WriteLine($"MO2 instances found: {instances.Count}");
        foreach (var inst in instances) searched?.Invoke("instance", inst.Dir, inst.Name);
        foreach (var inst in instances)
            o.WriteLine($"   {(inst == targetInst ? "TARGET " : "       ")}{inst.Name,-28} profile '{inst.Profile}'  {inst.Active.Count,5} active plugins");
        if (targetInst is null) { err.WriteLine("target instance not found."); return null; }

        // ---------------------------------------------------------------------------------------
        // 2. Index every plugin in every instance by the master pairs it reconciles
        // ---------------------------------------------------------------------------------------
        // A plugin with N masters asserts up to N*(N-1)/2 pairwise reconciliations. Capped, because a
        // merged patch or a big overhaul can master dozens of plugins and would otherwise dominate the
        // index with pairs it does not meaningfully reconcile.
        const int MaxMasters = 12;
        var byPair = new Dictionary<(string, string), List<Found>>();
        var byMaster = new Dictionary<string, List<Found>>(StringComparer.OrdinalIgnoreCase);
        var seenPlugin = new Dictionary<string, List<Found>>(StringComparer.OrdinalIgnoreCase);
        int scanned = 0, unreadable = 0;
        foreach (var inst in instances)
        {
            foreach (var modDir in Directory.EnumerateDirectories(inst.Mods).Order(StringComparer.OrdinalIgnoreCase))
            {
                string[] files;
                try { files = Directory.GetFiles(modDir); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var pl in files.Where(IsPlugin).Order(StringComparer.OrdinalIgnoreCase))
                {
                    scanned++;
                    // The header's MAST subrecords only; a file that is not a readable plugin makes no claim.
                    if (TryReadMasters(pl) is not { } read) { unreadable++; continue; }
                    string[] masters = read.ToArray();
                    if (masters.Length < 2) continue;

                    string file = Path.GetFileName(pl);
                    // plugins.txt can keep the tick of a mod that is switched off: nothing of it loads all the same
                    var modOn = inst.ModsOn.Contains(Path.GetFileName(modDir));
                    var on = modOn && inst.Active.Contains(file);
                    var state = inst == targetInst
                        ? (on ? Where.Active : Where.Installed)
                        : (on ? Where.OtherListActive : Where.OtherListPresent);
                    var f = new Found(file, inst.Name, Path.GetFileName(modDir), state, pl, masters, modOn, modOn && inst.Left.Contains(file));

                    if (!seenPlugin.TryGetValue(file, out var lst)) seenPlugin[file] = lst = new List<Found>();
                    lst.Add(f);

                    // Indexed by EACH master as well as by pair. The pair index is capped at 12 masters so a
                    // merged megapatch cannot flood it, but a record check must still be able to find that megapatch:
                    // there the question is not "does this look like a patch for A and B" but "does this file
                    // override the record that is broken", and a big patch is a perfectly good answer to it.
                    foreach (var m in masters)
                    {
                        var mk = m.ToLowerInvariant();
                        if (!byMaster.TryGetValue(mk, out var mb)) byMaster[mk] = mb = new List<Found>();
                        mb.Add(f);
                    }

                    if (masters.Length > MaxMasters) continue;
                    for (int a = 0; a < masters.Length; a++)
                        for (int b = a + 1; b < masters.Length; b++)
                        {
                            var key = Key(masters[a], masters[b]);
                            if (!byPair.TryGetValue(key, out var bag)) byPair[key] = bag = new List<Found>();
                            bag.Add(f);
                        }
                }
            }
            o.WriteLine($"   scanned {inst.Name,-28} {scanned:N0} plugins so far  ({sw.Elapsed.TotalSeconds:0}s)");
        }
        o.WriteLine($"\nindexed {scanned:N0} plugins ({unreadable:N0} unreadable), {byPair.Count:N0} distinct master pairs  ({sw.Elapsed.TotalSeconds:0.0}s)");

        // ---------------------------------------------------------------------------------------
        // 3. The shared download pool, by name only
        // ---------------------------------------------------------------------------------------
        // No archive is opened. MO2 writes a .meta beside every download naming the mod it came from, so
        // the pool can be searched for CANDIDATES cheaply. This is a weaker signal than a master pair and
        // is labelled as such — it says "an archive with a promising name exists", never "a patch exists".
        var poolNames = new List<(string File, string Name, string ModName)>();
        if (downloadPool is not null && Directory.Exists(downloadPool))
        {
            foreach (var meta in Directory.EnumerateFiles(downloadPool, "*.meta").Order(StringComparer.OrdinalIgnoreCase))
            {
                string? name = null, modName = null;
                try
                {
                    foreach (var line in File.ReadLines(meta))
                    {
                        if (line.StartsWith("name =", StringComparison.OrdinalIgnoreCase) || line.StartsWith("name=", StringComparison.OrdinalIgnoreCase))
                            name ??= line.Split('=', 2)[1].Trim();
                        else if (line.StartsWith("modName", StringComparison.OrdinalIgnoreCase))
                            modName ??= line.Split('=', 2)[1].Trim();
                        if (name is not null && modName is not null) break;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                poolNames.Add((Path.GetFileNameWithoutExtension(meta), name ?? "", modName ?? ""));
            }
        }
        if (downloadPool is null)
        {
            o.WriteLine("download pool: none named (--downloads), so no downloaded archive was looked at");
            notSearched?.Invoke("download-pool", "", "no download folder was named (--downloads), so downloaded archives were not looked at");
        }
        else
        {
            o.WriteLine($"download pool: {poolNames.Count:N0} archives with metadata at {downloadPool}");
            if (Directory.Exists(downloadPool)) searched?.Invoke("download-pool", downloadPool, "archive names from .meta files; no archive opened");
            else notSearched?.Invoke("download-pool", downloadPool, "the download pool directory does not exist");
        }

        return new PatchIndex
        {
            Instances = instances, Target = targetInst, ByPair = byPair, ByMaster = byMaster, SeenPlugin = seenPlugin,
            Scanned = scanned, Unreadable = unreadable, PoolNames = poolNames,
        };
    }

    public static bool IsPlugin(string p) => EspHeader.IsPlugin(p);

    public static (string, string) Key(string a, string b)
        => string.Compare(a, b, StringComparison.OrdinalIgnoreCase) <= 0 ? (a.ToLowerInvariant(), b.ToLowerInvariant())
                                                                         : (b.ToLowerInvariant(), a.ToLowerInvariant());
}

public enum Where { Active = 0, Installed = 1, OtherListActive = 2, OtherListPresent = 3 }
/// <param name="FullPath">Kept so a verifier can reopen the candidate and read its RECORDS, not just its header.</param>
/// <param name="Masters">The full declared master set — what applicability is decided from.</param>
/// <param name="ModOn">Its mod is switched on in that list's Mod Organizer.</param>
/// <param name="Left">It loads in the game, and only Concord leaves it out (the ignore list).</param>
public sealed record Found(string Plugin, string Instance, string Mod, Where State, string FullPath, string[] Masters, bool ModOn, bool Left);
/// <summary>One MO2 instance as the sweep read it (SkySteward's <c>Instance</c>; renamed beside Concord's Mo2.Instance).</summary>
public sealed record ListInstance(string Name, string Dir, string Mods, string Profile, HashSet<string> Active, HashSet<string> ModsOn, HashSet<string> Left);
