// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// src/patchfind/Program.cs at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: a library call behind `concord patches local` instead of a program (options from the
// workspace, printed lines to the caller's writers, the hit list always written); re-based on Concord's MO2 readers.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
using System.Diagnostics;

namespace Concord.Core.Steward.PatchFind;

// PATCHFIND: "is there a patch for this anywhere on this machine?"
//
// Verifying that a candidate covers a conflict's records is a specialist's job (SkyWright's patchprobe --verify, or
// reading the candidate's records with houseCARL), never this one's.
//
// A detected conflict is only half a deliverable. The other half is what to DO about it, and the
// answer is usually not "write a patch": it is "someone already wrote one, and you have it".
//
// A patch declares what it reconciles: its MASTERS. A plugin mastering both A and B is, by
// construction, an assertion that A and B need reconciling. So indexing every plugin reachable on
// this machine by its master pairs turns the question into a lookup.
//
// Four places a patch can be, in descending order of "already yours":
//   ACTIVE     installed and enabled in the target profile         -> nothing to do
//   INSTALLED  installed in the target instance but NOT enabled     -> tick the box
//   OTHER LIST installed in another MO2 instance (a curated list)   -> import it, and note
//              that a list author already judged this conflict worth patching
//   DOWNLOAD   sitting in the download folder, never installed      -> install it
//
// The third is the one worth having: a curated list is a second opinion from someone who shipped
// these mods together on purpose. If a curated list ships a patch for a pair the TARGET list
// has unpatched, that is a strong recommendation. If a list ships BOTH mods and NO
// patch, that is evidence the pair is tolerable: a weaker signal, but not nothing, and it is
// reported too rather than silently read as "no data".
//
// MASTERING BOTH IS NOT FIXING. A plugin that masters A and B asserts they need reconciling
// about SOMETHING: a plugin can master a city overhaul and an unofficial patch and be a children's-appearance
// patch. Every answer here is a CANDIDATE; the printed answer and the hit list both say so.

/// <param name="Instance">the target MO2 instance folder (holds ModOrganizer.ini); always searched</param>
/// <param name="Profile">the target's profile; null: the one its ModOrganizer.ini selects</param>
/// <param name="Roots">folders swept for OTHER MO2 instances (to depth 3)</param>
/// <param name="Downloads">the MO2 download folder, searched by archive NAME only (its .meta files); null: recorded as a
/// source that was not searched</param>
/// <param name="Pairs">plugin pairs to answer; none: the cross-list survey</param>
/// <param name="Json">where the hit list (schema 1) goes; null: none written</param>
/// <param name="Ignored">the workspace's ignored mods, left out of the target's active set</param>
public sealed record PatchFindOptions(string Instance, string? Profile, IReadOnlyList<string> Roots, string? Downloads,
    IReadOnlyList<(string A, string B)> Pairs, int List = 30, string? Json = null, IEnumerable<string>? Ignored = null);

public static class PatchFindRun
{
    public const string CandidateNote = "A plugin that masters both mods is a candidate, not a verified remedy: its masters say the two "
        + "needed reconciling about something, not that it repairs the conflict in question. Read the candidate's records, or its page, before relying on it.";

    /// <summary>Exit 0: answered. 1: the target instance could not be read. 2: a bad argument.</summary>
    public static int Run(PatchFindOptions opt, TextWriter o, TextWriter err)
    {
        string target = opt.Instance;
        if (string.IsNullOrWhiteSpace(target)) return Refuse(err, "name the target MO2 instance folder: --instance DIR (the folder that holds ModOrganizer.ini).");
        if (!File.Exists(Path.Combine(target, "ModOrganizer.ini")))
            return Refuse(err, $"'{target}' holds no ModOrganizer.ini, so it is not an MO2 instance folder; pass the instance folder to --instance.");
        var roots = opt.Roots.ToList();
        var unreadLists = 0;
        var hits = opt.Json is null ? null : new DiscoveryHits("patchfind", opt.Pairs.Count > 0 ? "pair" : "survey");
        // The target instance is searched even when no search root holds it.
        if (!PatchIndex.UnderAny(roots, target)) roots.Add(target);

        var sw = Stopwatch.StartNew();
        var index = PatchIndex.Build(roots, target, opt.Profile, opt.Downloads, sw, o, err,
            (kind, path, name) => hits?.Searched(kind, path, name), (kind, path, why) => { if (kind == "instance") unreadLists++; hits?.NotSearched(kind, path, why); }, opt.Ignored);
        if (index is null) return 1;
        var instances = index.Instances;
        var targetInst = index.Target;
        var otherInstances = instances.Count(i => i != targetInst);
        // with no other list read, neither the survey nor "no patch for this pair" says anything about other lists
        var noOther = otherInstances > 0 ? null
            : unreadLists > 0 ? $"no other MO2 list could be read (only {targetInst.Name} was searched)"
            : opt.Roots.Count > 0 ? $"no other MO2 list was found in {string.Join("; ", opt.Roots)} (only {targetInst.Name} was searched); --roots \"DIR\" names another folder that holds MO2 lists"
            : $"no other MO2 list was searched, only {targetInst.Name}; --roots \"DIR\" names a folder that holds other MO2 lists";
        if (noOther != null) hits?.NotSearched("other-lists", "", noOther);
        var byPair = index.ByPair;
        var seenPlugin = index.SeenPlugin;
        int scanned = index.Scanned, unreadable = index.Unreadable;
        var poolNames = index.PoolNames;
        var Ubiquitous = PatchIndex.Ubiquitous;
        var Generated = PatchIndex.Generated;
        int listN = opt.List;

        void FileHit(Found f, string kind, Dictionary<string, object?> detail)
        {
            var hash = DiscoveryHits.HashFile(f.FullPath, out var why);
            hits!.Hit(f.Plugin, kind, new() { ["instance"] = f.Instance, ["mod"] = f.Mod, ["path"] = f.FullPath },
                      hash, "file", f.Masters, detail, why, ioFailure: hash is null);
        }
        static string KindOf(Where w) => w switch
        {
            Where.Active => "active", Where.Installed => "installed", _ => "other-list",
        };

        // ---------------------------------------------------------------------------------------
        // 4. Answer
        // ---------------------------------------------------------------------------------------
        var targetActive = targetInst.Active;

        void Report(string a, string b)
        {
            var key = PatchIndex.Key(a, b);
            o.WriteLine();
            o.WriteLine($"=== {a}  x  {b}");

            bool bothActive = targetActive.Contains(a) && targetActive.Contains(b);
            o.WriteLine($"    both active in {targetInst.Name}: {(bothActive ? "yes" : "no")}");

            if (!byPair.TryGetValue(key, out var found) || found.Count == 0)
            {
                o.WriteLine(noOther == null && unreadLists == 0 ? "    NO PATCH anywhere on this machine masters both."
                    : noOther == null ? $"    NO PATCH in the lists that could be read masters both ({unreadLists} could not be read)." : $"    NO PATCH in {targetInst.Name} masters both.");
                if (noOther != null) o.WriteLine($"    ({noOther})");
            }
            else
            {
                foreach (var g in found.GroupBy(f => f.Plugin, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Min(x => (int)x.State)))
                {
                    var best = g.OrderBy(x => (int)x.State).First();
                    o.WriteLine($"    [{best.State,-16}] {g.Key}");
                    if (best.State == Where.Installed)
                        o.WriteLine(g.Any(x => x.Left) ? "          You have it, and it is on in Mod Organizer. Its mod is on Concord's ignore list, so Concord leaves it out."
                            : $"          You have it, but {(g.Any(x => x is { State: Where.Installed, ModOn: true }) ? "the plugin is not ticked" : "its mod is switched off in Mod Organizer")}, so it does nothing now. Nothing to download.");
                    foreach (var f in g.OrderBy(x => x.Instance))
                    {
                        o.WriteLine($"          {f.Instance,-26} mod '{f.Mod}'  ({f.State})");
                        if (hits is not null)
                            FileHit(f, KindOf(f.State), new() { ["pair"] = new[] { a, b }, ["state"] = f.State.ToString() });
                    }
                }
            }

            // Which OTHER lists ship both mods, and what did they do about it?
            foreach (var inst in instances.Where(i => i != targetInst))
            {
                bool hasA = inst.Active.Contains(a), hasB = inst.Active.Contains(b);
                if (!hasA || !hasB) continue;
                bool patched = byPair.TryGetValue(key, out var f2)
                            && f2.Any(x => x.Instance == inst.Name && (x.State == Where.OtherListActive));
                o.WriteLine($"    second opinion: {inst.Name} ships BOTH and {(patched ? "PATCHES them" : "does NOT patch them")}");
            }

            // Uninstalled candidates, by name.
            string sa = Stem(a), sb = Stem(b);
            var cand = poolNames.Where(p => Mentions(p, sa) && Mentions(p, sb)).Take(6).ToList();
            foreach (var c in cand)
            {
                o.WriteLine($"    [DOWNLOAD (name)] {c.File}    (mod page: {c.ModName})");
                hits?.Hit(c.File, "download-name", new() { ["archive"] = c.File, ["modName"] = c.ModName }, null, "", null,
                          new() { ["pair"] = new[] { a, b } },
                          "matched by archive name only; patchfind does not open archives, so this is a name to look at, not a plugin that was read");
            }
        }

        if (opt.Pairs.Count > 0)
        {
            foreach (var (a, b) in opt.Pairs) Report(a, b);
        }
        else
        {
            // No pair was asked for: answer none rather than guess, say how to ask, then run the cross-list survey.
            o.WriteLine("\n──────── pairs ────────");
            o.WriteLine("   no pair asked: pass --pair A.esp B.esp for a per-pair answer");

            // ---------------------------------------------------------------------------------------
            // Cross-list patches, filtered to the ones that would actually apply.
            // ---------------------------------------------------------------------------------------
            // Unfiltered, this list runs to thousands of plugins and is unreadable, because most of them
            // patch mods the target list does not have. A patch is only
            // installable if EVERY master it declares is present and active here — that is a hard,
            // checkable property of the file, not a heuristic, and it turns the list into "patches that
            // would apply to you right now".
            //
            // The near-miss tier is kept deliberately: a patch missing exactly one master is a different
            // and still-useful answer ("this becomes available if you add that one mod"), and folding it
            // into either bucket would lose it.
            o.WriteLine($"\n──────── patches present in ANOTHER list but not active here ────────");

            if (noOther != null) o.WriteLine($"   {noOther}.");
            else
            {
                var missing = seenPlugin
                    .Where(kv => !targetActive.Contains(kv.Key)
                              && kv.Value.Any(f => f.State == Where.OtherListActive))
                    .Select(kv =>
                    {
                        var occs = kv.Value.Where(f => f.State == Where.OtherListActive).ToList();
                        // Per OCCURRENCE: the same filename can carry different masters in different lists, and
                        // the applicable one is the copy you would actually install.
                        var scored = occs.Select(f => (F: f, Absent: f.Masters
                                            .Where(m => !string.Equals(m, kv.Key, StringComparison.OrdinalIgnoreCase))
                                            .Where(m => !targetActive.Contains(m))
                                            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
                                         .OrderBy(x => x.Absent.Length).ToList();
                        return (Plugin: kv.Key,
                                Lists: occs.Select(f => f.Instance).Distinct().ToList(),
                                Best: scored[0]);
                    })
                    .ToList();

                var applicable = missing.Where(m => m.Best.Absent.Length == 0).ToList();
                var nearMiss = missing.Where(m => m.Best.Absent.Length == 1).ToList();

                // Applicability alone still lets through body, hair, quest and head mods whose only masters are
                // vanilla. Those are MODS, and a mod whose only
                // masters are vanilla is trivially "applicable" while answering a question nobody asked. What
                // makes a plugin a PATCH is that it masters something a mod author had to opt into — so the
                // filter is: at least one master outside the set nearly everything declares.
                bool PatchShaped(Found f) => f.Masters.Any(m => !Ubiquitous.Contains(m));
                var patches = applicable.Where(m => PatchShaped(m.Best.F) && !Generated.Contains(m.Plugin)).ToList();

                o.WriteLine($"   {missing.Count:N0} plugins are active in a curated list here but not in {targetInst.Name}");
                o.WriteLine($"   ...APPLICABLE now (every declared master is active here) : {applicable.Count:N0}");
                o.WriteLine($"   ...one master short                                      : {nearMiss.Count:N0}");
                o.WriteLine($"   ...for mods this list does not have                      : {missing.Count - applicable.Count - nearMiss.Count:N0}");
                o.WriteLine($"   ...and of the applicable, PATCH-SHAPED (masters something");
                o.WriteLine($"      other than vanilla + USSEP, and is not tool output)   : {patches.Count:N0}   <- the answer");

                o.WriteLine($"\n   ---- APPLICABLE PATCHES, most-corroborated first ----");
                o.WriteLine($"   (the list count is the signal: N curated lists shipped this patch and {targetInst.Name} does not)");
                if (hits is not null)
                    foreach (var m in patches.Concat(nearMiss.Where(n => PatchShaped(n.Best.F) && !Generated.Contains(n.Plugin))))
                        FileHit(m.Best.F, "other-list", new()
                        {
                            ["lists"] = m.Lists, ["absentMasters"] = m.Best.Absent, ["applicable"] = m.Best.Absent.Length == 0,
                        });
                foreach (var m in patches.OrderByDescending(m => m.Lists.Count).ThenBy(m => m.Plugin).Take(listN))
                    o.WriteLine($"   {m.Lists.Count,2} lists  {m.Plugin}"
                              + $"\n           masters: {string.Join(", ", m.Best.F.Masters.Where(x => !Ubiquitous.Contains(x)))}"
                              + $"\n           in: {string.Join(", ", m.Lists)}");

                o.WriteLine($"\n   ---- ONE MASTER SHORT: install that one mod and these become available ----");
                foreach (var g in nearMiss.GroupBy(m => m.Best.Absent[0], StringComparer.OrdinalIgnoreCase)
                                          .OrderByDescending(g => g.Count()).Take(listN))
                    o.WriteLine($"   {g.Count(),4} patches wait on   {g.Key}    e.g. {g.First().Plugin}");
            }
        }

        o.WriteLine("\n" + CandidateNote);
        if (hits is not null)
        {
            hits.Detail("masterPairs", byPair.Count);
            hits.Detail("candidateNote", CandidateNote);
            // Concord (stewardmerge1221, Grok p340 must-fix 2): a pair-mode list names the pairs it was asked, so a reader
            // never counts it as a search of a pair it did not look for. SkySteward's hit list has no such field.
            if (opt.Pairs.Count > 0) hits.Detail("pairsAsked", opt.Pairs.Select(p => new[] { p.Item1, p.Item2 }).ToList());
            hits.Write(opt.Json!, scanned, unreadable, o);
        }
        o.WriteLine($"\nelapsed {sw.Elapsed.TotalSeconds:0.0}s");
        return 0;
    }

    internal static int Refuse(TextWriter err, string sentence)
    {
        err.WriteLine("REFUSED: " + sentence);
        return 2;
    }

    static string Stem(string plugin)
    {
        var s = Path.GetFileNameWithoutExtension(plugin);
        int dash = s.IndexOf(" - ", StringComparison.Ordinal);
        return (dash > 3 ? s[..dash] : s).Trim();
    }

    static bool Mentions((string File, string Name, string ModName) p, string stem)
        => p.File.Contains(stem, StringComparison.OrdinalIgnoreCase)
        || p.Name.Contains(stem, StringComparison.OrdinalIgnoreCase)
        || p.ModName.Contains(stem, StringComparison.OrdinalIgnoreCase);
}
