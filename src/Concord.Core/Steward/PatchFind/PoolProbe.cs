// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/poolprobe/Program.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: a library call behind `concord patches pool` instead of a program; re-based on Concord's
// MO2 readers and plugin header reader; an instance whose mods folder is gone is named as not searched; the Ubiquitous
// set shared with PatchIndex; 7-Zip through the shared runner (SevenZip.cs); printed lines to the caller's writers.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
using System.Diagnostics;
using Concord.Core.Mo2;

namespace Concord.Core.Steward.PatchFind;

// DOWNLOADS NEVER INSTALLED — the patches you already own and have never unpacked.
//
// A shared download pool can hold thousands of archives. patchfind can only see the ones somebody
// installed somewhere, because its index is built from plugins on disk; for the rest it falls back
// to matching a .meta file's mod NAME, which surfaces candidates and cannot confirm one. A name is
// a guess. A master list is a fact.
//
// So this opens them. For every archive that no MO2 instance on this machine ever installed, read
// the plugins inside and ask the same question the applicability filter asks: is every master this
// plugin declares present and active in the TARGET instance right now? If it is, that archive is a patch
// that would install cleanly today, sitting unopened in a folder you already have.
//
// ARCHIVE GROUNDING, per the standing rule. Reading is done by the 7-Zip command line, checked
// against its own usage output rather than assumed, so there is no
// third-party library surface to guess at:
//     7z l -slt -ba -sccUTF-8 <archive>            technical listing, one "Path = ..." per entry
//     7z x -o<dir> <archive> <entry>               that entry to disk, keeping its filename
// The filename survives extraction so a hit names the plugin a modder would see.
//
// Every hit is a CANDIDATE that would install now: nothing here says it repairs a conflict. The hit list puts hits in
// order by where.archive, then where.entry, both ordinal (unique per hit), and unjudgeable items in ordinal order, so two
// runs on the same inputs write the same order whatever the thread timing.

/// <param name="Roots">folders swept for OTHER MO2 instances, so an archive another instance installed is not called
/// "never installed"; the target is always read</param>
/// <param name="SevenZip">7z.exe; null: SevenZip.Find()</param>
public sealed record PoolProbeOptions(string Instance, string Profile, string Downloads, IReadOnlyList<string> Roots,
    string? SevenZip = null, int List = 40, int Jobs = 0, int Max = int.MaxValue, string? Json = null, IEnumerable<string>? Ignored = null);

public static class PoolProbe
{
    // Creation Club plugins belong in the same bucket as the Ubiquitous masters: an order with many CC plugins active would
    // otherwise rank first the CC compatibility patches that declare dozens of CC masters apiece,
    // which score highest on master count while saying nothing about the mods being reconciled.
    static bool IsCreationClub(string m) => m.StartsWith("cc", StringComparison.OrdinalIgnoreCase)
                                         && m.Length > 6
                                         && (m.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)
                                          || m.EndsWith(".esm", StringComparison.OrdinalIgnoreCase));

    static void Bump(Dictionary<string, int> d, string k) => d[k] = d.GetValueOrDefault(k) + 1;

    /// <summary>Exit 0: answered. 2: a bad argument or a target that cannot be read.</summary>
    public static int Run(PoolProbeOptions opt, TextWriter o, TextWriter err)
    {
        string Pool = opt.Downloads, Instance = opt.Instance, Profile = opt.Profile;
        if (Instance.Length == 0 || Profile.Length == 0 || Pool.Length == 0)
            return PatchFindRun.Refuse(err, "name the target and its downloads: --instance DIR (the MO2 instance folder), --profile NAME and --downloads DIR.");
        if (!Directory.Exists(Pool)) return PatchFindRun.Refuse(err, $"the download pool '{Pool}' does not exist; pass the MO2 download folder to --downloads.");
        var sevenZipExe = opt.SevenZip ?? SevenZip.Find() ?? "";
        if (sevenZipExe.Length == 0 || !File.Exists(sevenZipExe))
            return PatchFindRun.Refuse(err, sevenZipExe.Length == 0 ? "7-Zip was not found (concord tools set 7z PATH, PATH, or its install folder); pass --7z with the path of 7z.exe."
                                                                  : $"7-Zip was not found at '{sevenZipExe}'; pass --7z with the path of 7z.exe.");
        var sz = new SevenZip(sevenZipExe);
        int listN = opt.List, max = opt.Max;
        int jobs = opt.Jobs > 0 ? opt.Jobs : Math.Max(2, Environment.ProcessorCount - 2);
        var roots = opt.Roots.ToList();
        // The target instance is always read for what it installed, whether or not a search root holds it.
        if (!PatchIndex.UnderAny(roots, Instance)) roots.Add(Instance);
        var hitList = opt.Json is null ? null : new DiscoveryHits("poolprobe", "pool");
        var Ubiquitous = PatchIndex.Ubiquitous;

        var sw = Stopwatch.StartNew();

        // ---------------------------------------------------------------------------------------
        // 1. What is active in the target profile
        // ---------------------------------------------------------------------------------------
        // The active set decides which patches apply; no load order is measured here.
        Instance inst;
        HashSet<string> active;
        try
        {
            inst = PatchIndex.OpenInstance(Instance);
            var profileDir = Path.Combine(inst.ProfilesDir, Profile);
            if (!Directory.Exists(profileDir)) return PatchFindRun.Refuse(err, $"the profile folder '{profileDir}' does not exist; check --instance and --profile.");
            active = PatchIndex.ActivePlugins(inst.Profile(Profile, opt.Ignored));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return PatchFindRun.Refuse(err, ex.Message); }

        // Everything that already exists as a plugin file anywhere in the target instance. An archive whose
        // plugin is already unpacked here is not a "never installed" finding, whatever its meta.ini says.
        var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in Directory.EnumerateDirectories(inst.ModsDir))
        {
            try { foreach (var f in Directory.GetFiles(d)) if (PatchIndex.IsPlugin(f)) here.Add(Path.GetFileName(f)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        o.WriteLine($"target: {Instance}  profile '{Profile}'");
        o.WriteLine($"   {active.Count:N0} active plugins, {here.Count:N0} plugin files present in the instance");

        // ---------------------------------------------------------------------------------------
        // 2. Every archive any MO2 instance on this machine ever installed
        // ---------------------------------------------------------------------------------------
        var everInstalled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int instances = 0;
        foreach (var dir in PatchIndex.FindInstanceFolders(roots, (kind, path, why) => hitList?.NotSearched(kind, path, why)))
        {
            string mods;
            // an instance whose folder settings cannot be resolved is said, never skipped silently, and the walk goes on
            try { mods = PatchIndex.OpenInstance(dir).ModsDir; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                o.WriteLine($"   not scanned: the MO2 instance {dir} ({ex.Message.TrimEnd('.')}), so archives it installed may be listed as never installed; fix its folders in MO2 to include it.");
                hitList?.NotSearched("instance", dir, ex.Message);
                continue;
            }
            instances++;
            hitList?.Searched("instance", dir, Path.GetFileName(PatchIndex.Norm(dir)));
            foreach (var modDir in Directory.EnumerateDirectories(mods))
            {
                try
                {
                    if (ModMeta.Read(modDir).InstallationFile is { Length: > 0 } v) everInstalled.Add(Path.GetFileName(v));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        o.WriteLine($"   {instances} MO2 instances scanned; {everInstalled.Count:N0} distinct archives were installed by at least one of them  ({sw.Elapsed.TotalSeconds:0.0}s)");

        // ---------------------------------------------------------------------------------------
        // 3. The archives nobody ever installed
        // ---------------------------------------------------------------------------------------
        var pool = Directory.EnumerateFiles(Pool)
            .Where(f => { var e = Path.GetExtension(f); return e.Equals(".7z", StringComparison.OrdinalIgnoreCase)
                                                            || e.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                                                            || e.Equals(".rar", StringComparison.OrdinalIgnoreCase); })
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
        var never = pool.Where(f => !everInstalled.Contains(Path.GetFileName(f))).Take(max).ToList();
        o.WriteLine($"   pool holds {pool.Count:N0} archives; {never.Count:N0} of them were never installed anywhere");
        if (pool.Count == 0)
        {
            hitList?.NotSearched("download-pool", Pool, "no .7z, .zip or .rar archive in it");
            o.WriteLine("   NOTHING TO SEARCH: no archive in the download folder");
        }
        else hitList?.Searched("download-pool", Pool, "every never-installed archive's plugins extracted and read");

        // ---------------------------------------------------------------------------------------
        // 4. Look inside
        // ---------------------------------------------------------------------------------------
        // A fresh scratch folder of its own: archives are untrusted, and nothing extracted is kept or run.
        var scratch = Directory.CreateTempSubdirectory("concord-poolprobe-").FullName;

        var found = new List<Hit>();
        int done = 0, withPlugins = 0, unreadable = 0, pluginsUnreadable = 0;
        var whyUnreadable = new Dictionary<string, int>(StringComparer.Ordinal);
        var unreadableExamples = new List<string>();
        var unlistableArchives = new List<string>();
        var noExtractExamples = new List<string>();
        var padlock = new object();

        try
        {
            // counted as each archive is taken up (the body has several ways out)
            Parallel.ForEach(never, new ParallelOptions { MaxDegreeOfParallelism = jobs }, arc =>
            {
                var listing = sz.List(arc, out var ok);
                if (!ok) { lock (padlock) { unreadable++; unlistableArchives.Add(Path.GetFileName(arc)); done++; } return; }

                // ⚠️ A .esp IS NOT ALWAYS A PLUGIN. FaceGen, voice and LOD mods ship DIRECTORIES named after the
                // plugin they belong to — `meshes\...\FaceGeom\Whatever.esp\` holds per-NPC .nif files, and
                // `Sound\Voice\Whatever.esp\` holds .fuz. Matching on the extension alone treated all of them as
                // plugins, 7-Zip declined to extract a directory as a file, and the run reported 221 "plugins
                // that would not extract or parse" — every one of them a false alarm, and none of them a lost
                // finding. `-slt` marks them `Attributes = D`, so the fix is to read the attribute rather than
                // trust the name. An entry with no Attributes line is treated as a FILE, so an unusual format
                // costs a wasted extraction rather than a silently skipped plugin.
                var plugins = new List<string>();
                {
                    string? pending = null;
                    void Flush(bool isDir) { if (pending is not null && !isDir) plugins.Add(pending); pending = null; }
                    foreach (var raw in listing.Split('\n'))
                    {
                        var line = raw.TrimEnd('\r');
                        if (line.StartsWith("Path = ", StringComparison.Ordinal))
                        {
                            Flush(false);                                    // previous entry had no Attributes line
                            var p = line[7..];
                            if (PatchIndex.IsPlugin(p)) pending = p;
                        }
                        else if (pending is not null && line.StartsWith("Attributes = ", StringComparison.Ordinal))
                            Flush(line[13..].Contains('D'));
                    }
                    Flush(false);
                }

                if (plugins.Count == 0) { lock (padlock) { done++; } return; }

                // ⚠️ ONE EXTRACTION PER ARCHIVE, NOT PER PLUGIN. The first version called 7z once per entry and
                // took 201s for 300 archives — a full pass would have been well over two hours. A solid .7z or
                // .rar has to walk the compressed stream from the start for every extraction, so N calls cost
                // N passes over the whole archive. Passing every wanted entry to a single call collapses that
                // to one pass, and the same 300 archives finish in a fraction of the time.
                var want = plugins.Take(60)
                                  .Where(e => !here.Contains(Path.GetFileName(e.Replace('/', '\\'))))
                                  .ToList();
                if (want.Count == 0) { lock (padlock) { done++; } return; }

                var local = new List<Hit>();
                // A private folder per archive: two archives in flight can hold plugins with the same leaf
                // name, and the leaf name has to survive because a hit is named by it. `x` keeps
                // the archive's directory structure, so duplicate leaves inside ONE archive stay separate too.
                var dir = Path.Combine(scratch, Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(dir);
                    sz.Extract(arc, dir, want, out var exOk);

                    var extracted = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(PatchIndex.IsPlugin)
                        .Order(StringComparer.Ordinal).ToList();
                    // "Counted but unexplained" is only half of method rule 6. A tally of failures says how much
                    // was not judged; it does not say whether the failures are one systematic class hiding real
                    // findings or scattered corruption that costs nothing. So the REASON is recorded too.
                    if (extracted.Count == 0)
                        lock (padlock)
                        {
                            pluginsUnreadable += want.Count;
                            // Count PLUGINS, not archives — the first version bumped the reason once per archive
                            // while the total counted per plugin, so the tally explained 30 of 221 and looked
                            // like most failures had no reason at all.
                            var why = exOk ? "7z reported success but extracted nothing (entry-name matching)" : "7z extract failed";
                            whyUnreadable[why] = whyUnreadable.GetValueOrDefault(why) + want.Count;
                            noExtractExamples.Add($"{Path.GetFileName(arc)}   wanted e.g. \"{want[0]}\"");
                        }

                    foreach (var onDisk in extracted)
                    {
                        // The header's MAST subrecords only; a file that is not a readable plugin makes no claim and is counted.
                        string[] masters;
                        if (PatchIndex.TryReadMasters(onDisk) is { } read) masters = read.ToArray();
                        else
                        {
                            long size = 0;
                            try { size = new FileInfo(onDisk).Length; } catch (IOException) { }
                            lock (padlock)
                            {
                                pluginsUnreadable++;
                                Bump(whyUnreadable, size == 0 ? "zero-byte file" : "not a readable plugin header");
                                unreadableExamples.Add($"{Path.GetFileName(onDisk)}  ({size:N0} bytes)  not a readable plugin header");
                            }
                            continue;
                        }

                        var absent = masters.Where(x => !active.Contains(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        var real = masters.Where(x => !Ubiquitous.Contains(x) && !IsCreationClub(x)).ToArray();
                        // Hashed HERE, while the extracted copy exists: the finally below deletes it.
                        Hashed? hash = null;
                        string? hashWhy = null;
                        if (hitList is not null) hash = DiscoveryHits.HashFile(onDisk, out hashWhy);
                        local.Add(new Hit(Path.GetFileName(arc), Path.GetFileName(onDisk), masters, absent, real,
                                          Path.GetRelativePath(dir, onDisk), hash, hashWhy));
                    }
                }
                finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

                lock (padlock)
                {
                    found.AddRange(local);
                    if (local.Count > 0) withPlugins++;
                    if (++done % 500 == 0) o.WriteLine($"   ... {done:N0}/{never.Count:N0} archives, {found.Count:N0} plugins read, {sw.Elapsed.TotalSeconds:0}s");
                }
            });
        }
        finally { try { Directory.Delete(scratch, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

        // The parallel loop appends in completion order; everything below reads these in a fixed, ordinal order instead.
        found.Sort((a, b) => { int c = string.CompareOrdinal(a.Archive, b.Archive); return c != 0 ? c : string.CompareOrdinal(a.Entry, b.Entry); });
        unlistableArchives.Sort(StringComparer.Ordinal);
        unreadableExamples.Sort(StringComparer.Ordinal);
        noExtractExamples.Sort(StringComparer.Ordinal);
        var reasons = whyUnreadable.OrderBy(w => w.Key, StringComparer.Ordinal).ToList();

        // ---------------------------------------------------------------------------------------
        // 5. Answer
        // ---------------------------------------------------------------------------------------
        o.WriteLine();
        o.WriteLine($"==== NEVER-INSTALLED ARCHIVES ====");
        o.WriteLine($"   examined                        : {never.Count:N0}");
        o.WriteLine($"   ...that hold a plugin not already unpacked here : {withPlugins:N0}");
        o.WriteLine($"   plugins read                    : {found.Count:N0}");
        o.WriteLine($"   ---- not judged, and why ----");
        o.WriteLine($"   archives 7-Zip could not list   : {unreadable:N0}   (usually truncated downloads — \"Cannot open the file as [7z] archive\")");
        o.WriteLine($"   plugins that would not extract or parse : {pluginsUnreadable:N0}");
        foreach (var w in reasons.OrderByDescending(w => w.Value))
            o.WriteLine($"      {w.Value,5}  {w.Key}");
        foreach (var e in unreadableExamples.Take(12)) o.WriteLine($"      e.g. {e}");
        foreach (var e in noExtractExamples.Take(8)) o.WriteLine($"      no-extract: {e}");
        foreach (var a in unlistableArchives) o.WriteLine($"      unlistable archive: {a}");

        // Same two tests the cross-list filter uses, for the same reasons: every master must be active for
        // the file to install cleanly, and a plugin whose only masters are vanilla + USSEP is a mod rather
        // than a patch, so it answers a question nobody asked.
        var applicable = found.Where(h => h.Absent.Length == 0).ToList();
        var patches = applicable.Where(h => h.RealMasters.Length > 0).ToList();
        var nearMiss = found.Where(h => h.Absent.Length == 1 && h.RealMasters.Length > 0).ToList();

        o.WriteLine();
        o.WriteLine($"   APPLICABLE now (every declared master active here)      : {applicable.Count:N0}");
        o.WriteLine($"   ...and PATCH-SHAPED (masters more than vanilla + USSEP) : {patches.Count:N0}   <- the answer");
        o.WriteLine($"   one master short                                        : {nearMiss.Count:N0}");
        o.WriteLine();
        o.WriteLine($"   Downloaded, never installed by any instance on this machine, and every master it");
        o.WriteLine($"   needs is active in {Path.GetFileName(PatchIndex.Norm(Instance))} right now. Not verified in game, and this says");
        o.WriteLine($"   nothing about whether the patch is correct or wanted — only that it would install.");

        // One plugin can sit in several archive VERSIONS of the same mod (Placed Light 2.3.6 / 2.4.2 /
        // 2.4.3 all carry the same ESP). That is one thing to do, not three, so the list is by plugin and
        // the extra versions are counted rather than repeated as rows.
        var distinct = patches.GroupBy(h => h.Plugin, StringComparer.OrdinalIgnoreCase)
                              .OrderByDescending(g => g.First().RealMasters.Length)
                              .ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        o.WriteLine($"   ...which are {distinct.Count:N0} DISTINCT plugins (the rest are other versions of the same download)");

        if (hitList is not null)
            foreach (var h in found.Where(h => h.RealMasters.Length > 0 && h.Absent.Length <= 1))
                hitList.Hit(h.Plugin, "pool-archive", new() { ["archive"] = h.Archive, ["entry"] = h.Entry, ["path"] = Path.Combine(Pool, h.Archive) },
                            h.Hash, "archive-entry", h.Masters,
                            new() { ["absentMasters"] = h.Absent, ["realMasters"] = h.RealMasters, ["applicable"] = h.Absent.Length == 0 },
                            h.HashWhy, ioFailure: h.Hash is null);

        foreach (var g in distinct.Take(listN))
        {
            var h = g.OrderByDescending(x => x.Archive, StringComparer.Ordinal).First();
            o.WriteLine($"\n   {h.Plugin}");
            o.WriteLine($"      reconciles: {string.Join(", ", h.RealMasters)}");
            o.WriteLine($"      in archive: {h.Archive}" + (g.Count() > 1 ? $"   (+{g.Count() - 1} other version(s) of the same download)" : ""));
        }

        o.WriteLine($"\n   ---- ONE MASTER SHORT ----");
        foreach (var g in nearMiss.GroupBy(h => h.Absent[0], StringComparer.OrdinalIgnoreCase)
                                  .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(listN))
            o.WriteLine($"   {g.Count(),4} downloaded patches wait on   {g.Key}    e.g. {g.First().Plugin}");

        if (hitList is not null)
        {
            foreach (var a in unlistableArchives) hitList.Unjudgeable(a, "7-Zip could not list the archive");
            foreach (var w in reasons) hitList.Unjudgeable($"{w.Value} plugin(s)", w.Key);
            hitList.Detail("candidateNote", "Every hit would install now (all its masters are active, or one is short); it is a candidate, not a verified remedy.");
            hitList.Write(opt.Json!, never.Count, unreadable + pluginsUnreadable, o);
        }
        o.WriteLine($"\nelapsed {sw.Elapsed.TotalSeconds:0.0}s");
        return 0;
    }

    /// <param name="Entry">The plugin's path inside the archive.</param>
    /// <param name="Hash">The extracted copy's sha256 when a hit list was asked for, else null.</param>
    sealed record Hit(string Archive, string Plugin, string[] Masters, string[] Absent, string[] RealMasters,
                      string Entry, Hashed? Hash, string? HashWhy);
}
