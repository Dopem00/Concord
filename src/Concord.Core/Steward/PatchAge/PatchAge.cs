// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchage.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; the release list is read from Concord's catalogue in process (the same
// schema-1 document as `nexuscatalog releases`, never a subprocess, never a request); the installation ledger comes
// through IInstallHistory (Concord's ledger reader plugs in); texts name Concord's commands. Same report, schema 1.

using System.Text.Json.Nodes;
using Concord.Core.Steward.Catalog;
using static Concord.Core.Steward.PatchAge.Age;

namespace Concord.Core.Steward.PatchAge;

/// <summary>Which master release might a patch target? For each patch -> master pair the profile declares, the specific
/// Nexus upload holding each active plugin (the archive inside a patch collection, not the page's last update) and
/// whether the patch was uploaded before the master's installed upload. A screening clue only: a date is a reason to
/// check, not proof. Offline: reads the catalogue, the profile facts and, when given, the installation ledger.</summary>
public static class PatchAge
{
    public const string Meaning = "Upload order is a screening clue. A collection can carry an unchanged patch. " +
                                  "Neither target version nor compatibility is proved by dates or archive membership.";

    public sealed class Options
    {
        public required string Facts { get; init; }
        public string? Patch { get; init; }
        public string? Master { get; init; }
        public IInstallHistory? History { get; init; }
        /// <summary>--file PLUGIN MOD FILE: the caller's attribution of a winning file to one Nexus archive.</summary>
        public List<(string Plugin, int Mod, int File)> Files { get; init; } = [];
        /// <summary>--proposed MOD FILE: screen a prospective master upload instead of the active release.</summary>
        public (int Mod, int File)? Proposed { get; init; }
        public int? Target { get; init; }
        public string? Basis { get; init; }
        /// <summary>The catalogue folder (null: Concord's per-user catalogue).</summary>
        public string? Store { get; init; }
    }

    /// <summary>The held file list of one page for one plugin filename (the catalogue's releases document), read offline.
    /// (page without files, fileId -> file); files empty and page["gap"] set when the page is not held.</summary>
    internal static (JsonObject Page, Dictionary<int, JsonObject> Files) Releases(NexusCatalog catalog, int mod, string plugin)
    {
        Require(mod > 0 && plugin.Trim().Length > 0 && plugin.IndexOfAny(['/', '\\']) < 0,
            "releases need a positive page id and a plugin filename");
        var view = catalog.GetPageAsync(mod, RefreshMode.Offline, CancellationToken.None).GetAwaiter().GetResult();
        if (view.Snapshot is { } snap)
            Require(snap.ModId == mod && snap.GameId == LiveSource.SkyrimSeGameId && snap.Files.All(f => f.ModId == mod),
                "the stored releases belong to another game or page, please refresh this Skyrim SE page");
        var page = (JsonObject)Parse(System.Text.Encoding.UTF8.GetBytes(CatalogJson.Releases(catalog, view, plugin)), "releases");
        Require(Int(page["schemaVersion"]) == 1 && Int(page["modId"]) == mod && Str(page["plugin"]) == plugin,
            "the catalogue returned a different release query");
        var files = page["files"];
        page.Remove("files");
        if (files is not JsonArray list)
        {
            var state = Str(page["provenance"]?["state"]) ?? "not held";
            page["gap"] = $"Page {mod} is {state} in the offline catalogue. Hold the page (concord catalog add {mod}) and retry.";
            return (page, []);
        }
        var rows = list.OfType<JsonObject>().ToList();
        Require(rows.Count == list.Count && rows.All(f => Int(f["fileId"]) is > 0)
                && rows.Select(f => Int(f["fileId"])).Distinct().Count() == rows.Count, $"page {mod} has invalid or duplicate file ids");
        return (page, rows.ToDictionary(f => Int(f["fileId"])!.Value));
    }

    /// <summary>Evidence for the active file, separate from whether the archive can still be obtained:
    /// (ids, basis, gap).</summary>
    internal static (List<(int Mod, int File)> Ids, string Basis, string? Gap) Identities(JsonObject? mod, JsonObject? composition, (int, int)? stated)
    {
        if (stated is { } s) return ([s], "caller-supplied", null);
        var meta = new List<(int, int)>();
        if (mod != null && Int(mod["nexusId"]) is { } nid and > 0)
            foreach (var fid in (mod["installedFileIds"] as JsonArray ?? []).Select(Int).OfType<int>()) meta.Add((nid, fid));
        if (composition != null)
        {
            var applied = (composition["appliedArchives"] as JsonArray ?? []).Select(r => r?["archive"]?["nexus"] as JsonObject).ToList();
            if (Bool(composition["recordedCompositionComplete"]) != true || applied.Any(x =>
                    x == null || !string.Equals(Str(x["game"]), "skyrimspecialedition", StringComparison.OrdinalIgnoreCase)))
                return ([], "history", "The recorded composition has an unknown base or an unidentified Skyrim SE archive.");
            var recorded = applied.Select(x => (Int(x!["modId"]) ?? 0, Int(x["fileId"]) ?? 0)).ToList();
            if (meta.Except(recorded).Any())
                return ([], "history", "The folder and ledger disagree on installed file IDs. Check the winning archive.");
            return (recorded.Distinct().ToList(), "history", null);
        }
        if (meta.Count == 0)
            return ([], "meta.ini", "No installed Nexus file ID. Supply the installation history or an identified --file.");
        return (meta.Distinct().ToList(), "meta.ini", null);
    }

    internal sealed class Pages(NexusCatalog catalog)
    {
        public readonly Dictionary<(int, string), (JsonObject Page, Dictionary<int, JsonObject> Files)> Held = [];

        public (JsonObject Page, Dictionary<int, JsonObject> Files) Get(int mod, string plugin)
        {
            var key = (mod, plugin.ToLowerInvariant());
            if (!Held.TryGetValue(key, out var v)) Held[key] = v = Releases(catalog, mod, plugin);
            return v;
        }
    }

    internal static JsonObject Resolve(JsonObject plugin, JsonObject? mod, JsonObject? composition, (int, int)? stated, Pages pages, bool proposed = false)
    {
        var info = new JsonObject
        {
            ["plugin"] = Str(plugin["name"]), ["path"] = Str(plugin["path"]), ["sha256"] = Str(plugin["sha256"]),
            ["folder"] = mod == null ? null : Str(mod["folder"]), ["release"] = null, ["proposed"] = proposed,
        };
        if (!Text(plugin["path"]) || !Text(plugin["sha256"]))
            return With(info, ("gap", "The active plugin file could not be established."));
        if (mod == null && stated == null)
            return With(info, ("gap", "The winning file has no identified enabled mod folder."));
        var (ids, basis, gap) = Identities(mod, composition, stated);
        info["basis"] = proposed ? "proposed" : basis;
        var candidates = new JsonArray();
        info["candidates"] = candidates;
        if (gap != null) return With(info, ("gap", gap));
        var possible = new List<JsonObject>();
        var incomplete = false;
        foreach (var (mid, fid) in ids)
        {
            var (page, files) = pages.Get(mid, Str(plugin["name"])!);
            files.TryGetValue(fid, out var file);
            var row = new JsonObject { ["modId"] = mid, ["fileId"] = fid, ["page"] = page.DeepClone() };
            if (file == null)
            {
                incomplete = true;
                row["gap"] = Str(page["gap"]) ?? $"File {fid} is not on the saved Nexus page.";
            }
            else if (file["paths"] is JsonArray { Count: 0 })
                row["gap"] = "This plugin is not in that download.";
            else if (file["paths"] is null && ids.Count > 1)
            {
                incomplete = true;
                row["gap"] = Str(file["contents"]?["sentence"]) ?? "Concord has not seen what is inside this download.";
            }
            else possible.Add(With(file, ("modId", mid)));
            row["file"] = file?.DeepClone();
            candidates.Add(row);
        }
        if (incomplete || possible.Count != 1)
            return With(info, ("gap", "Concord cannot tell which download this plugin came from."));
        info["release"] = possible[0];
        if (!Text(possible[0]["uploadedUtc"])) info["gap"] = "Nexus gives no upload date for this file.";
        return info;
    }

    /// <summary>The comparison release: a stated target, else the latest upload strictly before the patch in the master
    /// file's own lineage (the catalogue's normalised name), never the newest MAIN or a guessed version number.</summary>
    internal static JsonObject Baseline(JsonObject? current, Dictionary<int, JsonObject> files, string? cutoff, int? target, string? evidence)
    {
        if (current == null)
        {
            var r = new JsonObject { ["gap"] = "Concord does not know which download the main mod came from." };
            if (target != null) { r["basis"] = "stated-target"; r["evidence"] = evidence; r["requestedFileId"] = target; }
            return r;
        }
        JsonObject result;
        JsonObject chosen;
        if (target is { } t)
        {
            result = new JsonObject { ["basis"] = "stated-target", ["evidence"] = evidence, ["requestedFileId"] = t };
            if (!files.TryGetValue(t, out var stated) || stated["paths"] is JsonArray { Count: 0 })
                return With(result, ("gap", "That file is not on the saved Nexus page, or it does not hold this plugin."));
            chosen = stated;
        }
        else
        {
            result = new JsonObject { ["basis"] = "latest-earlier-same-name", ["cutoffUtc"] = cutoff };
            var lineage = Str(current["lineage"]);
            if (string.IsNullOrEmpty(cutoff) || string.IsNullOrEmpty(lineage))
                return With(result, ("gap", "Concord has no upload date for the patch, or no older files of the main mod to compare with."));
            var family = files.Values.Where(f => Str(f["lineage"]) == lineage && f["paths"] is not JsonArray { Count: 0 }).ToList();
            var undated = family.Where(f => !Text(f["uploadedUtc"])).Select(f => Int(f["fileId"])!.Value).ToList();
            if (undated.Count > 0)
                return With(result, ("gap", "Some uploads have no date, so Concord cannot put them in order."), ("unrankedFileIds", Ints(undated)));
            var earlier = family.Where(f => string.CompareOrdinal(Str(f["uploadedUtc"]), cutoff) < 0).ToList();
            if (earlier.Count == 0)
                return With(result, ("gap", "The saved Nexus page shows no earlier version of this file."));
            var latest = earlier.Select(f => Str(f["uploadedUtc"])!).Max(StringComparer.Ordinal);
            var leads = earlier.Where(f => Str(f["uploadedUtc"]) == latest).ToList();
            if (leads.Count != 1)
                return With(result, ("gap", "Several earlier versions were uploaded at the same time, so Concord cannot pick one."),
                    ("tiedFileIds", Ints(leads.Select(f => Int(f["fileId"])!.Value))));
            chosen = leads[0];
        }
        return With(result, ("release", With(chosen, ("modId", Int(current["modId"])))),
            ("sameFile", Int(chosen["fileId"]) == Int(current["fileId"])));
    }

    internal static JsonObject Compare(JsonObject patch, JsonObject master, Pages pages, int? target, string? evidence)
    {
        var left = patch["release"] as JsonObject;
        var right = master["release"] as JsonObject;
        var when = left == null ? null : Str(left["uploadedUtc"]);
        var installed = right == null ? null : Str(right["uploadedUtc"]);
        var dated = !string.IsNullOrEmpty(when) && !string.IsNullOrEmpty(installed);
        var status = "unknown";
        if (dated)
        {
            var c = string.CompareOrdinal(when, installed);
            status = c < 0 ? "potentially-outdated" : c == 0 ? "same-upload-time" : "patch-uploaded-later";
        }
        bool? mismatch = target != null && right != null ? Int(right["fileId"]) != target : null;
        var review = status == "potentially-outdated" || mismatch == true;
        JsonObject? old = null;
        if (target != null || dated)
        {
            var files = right != null ? pages.Get(Int(right["modId"])!.Value, Str(master["plugin"])!).Files : [];
            old = Baseline(right, files, string.IsNullOrEmpty(when) ? null : when, target, evidence);
        }
        return new JsonObject
        {
            ["patch"] = Str(patch["plugin"]), ["master"] = Str(master["plugin"]),
            ["patchUtc"] = string.IsNullOrEmpty(when) ? null : when, ["masterUtc"] = string.IsNullOrEmpty(installed) ? null : installed,
            ["chronology"] = status, ["statedTargetDiffers"] = mismatch,
            ["needsReview"] = review || dated ? review : null,
            ["baseline"] = old, ["houseCARL"] = "unassessed",
            ["skyWright"] = review ? "offer for world or cell edits" : "unassessed",
        };
    }

    /// <summary>The facts document, checked against its files, and where it was read ({path, sha256, modifiedAt}).</summary>
    public static (JsonObject Facts, JsonObject Source) ReadFacts(string path) => Age.ReadFacts(path);

    internal static (Dictionary<string, JsonObject> Winning, IInstallHistory? History) FolderHistory(JsonObject facts, IInstallHistory? history)
    {
        var winning = PluginFolders(facts);
        if (history != null)
        {
            Require(SamePath(history.Instance, Str(facts["instance"]) ?? ""), "history names another instance");
            Require(winning.Values.All(m => SamePath(Path.GetDirectoryName(Path.GetFullPath(Str(m["path"])!))!, history.ModsDirectory)),
                "history names a different mods directory");
        }
        return (winning, history);
    }

    /// <summary>The schema-1 patch-age report. Throws AgeRefusal on unusable input.</summary>
    public static JsonObject Audit(Options args, NexusCatalog catalog)
    {
        var (facts, source) = ReadFacts(args.Facts);
        var active = ((JsonArray)facts["activePlugins"]!).OfType<JsonObject>().ToList();
        var plugins = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in active) plugins.TryAdd(Str(p["name"]) ?? "", p);
        Require(plugins.Count == active.Count, "active plugin names are ambiguous");
        var patch = args.Patch?.ToLowerInvariant();
        var master = args.Master?.ToLowerInvariant();
        Require(!string.IsNullOrEmpty(patch) || !string.IsNullOrEmpty(master), "name a --patch, a --master or both");
        Require(string.IsNullOrEmpty(patch) || plugins.ContainsKey(patch), "the requested dependent is absent from the active facts");
        Require(args.Proposed == null || !string.IsNullOrEmpty(master), "--proposed needs a named --master");
        Require(args.Target == null || (!string.IsNullOrEmpty(patch) && !string.IsNullOrEmpty(master) && args.Target > 0 && !string.IsNullOrWhiteSpace(args.Basis)),
            "--target needs a positive file ID, --patch, --master and --basis");
        Require(args.Basis == null || args.Target != null, "--basis needs --target");
        var pairs = new List<(string Patch, string Master)>();
        var gaps = new List<string>();
        foreach (var (key, p) in plugins)
        {
            if (!string.IsNullOrEmpty(patch) && !patch.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            var headers = p["masters"];
            if (headers is null)
            {
                gaps.Add($"{Str(p["name"])} could not be read, so Concord does not know which mods it needs. Check again; if it stays, install that mod again.");
                continue;
            }
            Require(headers is JsonArray h && h.All(Text), "malformed plugin master list");
            foreach (var name in ((JsonArray)headers).Select(x => Str(x)!))
                if (string.IsNullOrEmpty(master) || name.Equals(master, StringComparison.OrdinalIgnoreCase))
                    pairs.Add((Str(p["name"])!, plugins.TryGetValue(name, out var m) ? Str(m["name"])! : name));
        }
        if (pairs.Count == 0) gaps.Add("None of your plugins is a patch for this mod, so there is nothing to compare.");
        var stated = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, mid, fid) in args.Files)
        {
            Require(plugins.ContainsKey(name) && !stated.ContainsKey(name) && Math.Min(mid, fid) > 0,
                "--file needs a unique active plugin and positive mod and file IDs");
            stated[name] = (mid, fid);
        }
        if (args.Proposed is { } prop)
        {
            Require(plugins.ContainsKey(master!) && !stated.ContainsKey(master!) && Math.Min(prop.Mod, prop.File) > 0,
                "--proposed needs an active master and positive mod and file IDs without --file for that master");
            stated[master!] = (prop.Mod, prop.File);
        }
        var (winning, history) = FolderHistory(facts, args.History);
        var pages = new Pages(catalog);
        var info = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var pair in pairs)
            foreach (var name in new[] { pair.Patch, pair.Master })
            {
                if (info.ContainsKey(name)) continue;
                order.Add(name);
                var key = name.ToLowerInvariant();
                winning.TryGetValue(name, out var mod);
                if (!plugins.TryGetValue(key, out var plugin))
                {
                    info[name] = new JsonObject { ["plugin"] = name, ["release"] = null, ["gap"] = "This plugin is needed but not switched on in your list." };
                    continue;
                }
                var composition = mod != null ? history?.Composition(Str(mod["folder"])!) : null;
                var proposed = args.Proposed != null && key == master;
                (int, int)? given = stated.TryGetValue(key, out var st) ? st : null;
                info[name] = Resolve(plugin, mod, composition, given, pages, proposed);
                if (proposed) info[name]["installed"] = Resolve(plugin, mod, composition, null, pages);
            }
        var checks = pairs.Select(pr => (JsonNode)Compare(info[pr.Patch], info[pr.Master], pages, args.Target, args.Basis)).ToArray();
        return new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "patch-age", ["createdUtc"] = DateTimeOffset.UtcNow.ToString("o"),
            ["facts"] = source, ["instance"] = Str(facts["instance"]), ["profile"] = Str(facts["profile"]),
            ["profileComplete"] = Bool(facts["complete"]), ["profileWarnings"] = facts["warnings"]!.DeepClone(),
            ["asked"] = new JsonObject { ["patch"] = args.Patch, ["master"] = args.Master },
            ["history"] = history?.Evidence.DeepClone(), ["coverageGaps"] = Strings(gaps),
            ["plugins"] = new JsonObject(order.Select(n => KeyValuePair.Create(n, (JsonNode?)info[n]))),
            ["comparisons"] = new JsonArray(checks),
            ["meaning"] = Meaning,
        };
    }

    /// <summary>Publish the report as a new file (never replacing one).</summary>
    public static void Save(string path, JsonObject report) => WriteNew(path, report);

    /// <summary>The lines the command prints: one per pair, the gaps, and where the evidence is.</summary>
    public static IEnumerable<string> Lines(JsonObject report, string output)
    {
        foreach (var c in (report["comparisons"] as JsonArray ?? []).OfType<JsonObject>())
            yield return $"{Str(c["patch"])} ({Str(c["patchUtc"]) ?? "unknown"}) / {Str(c["master"])} ({Str(c["masterUtc"]) ?? "unknown"}) " +
                         Str(c["chronology"]) + (Bool(c["needsReview"]) == true ? " — review records" : "");
        foreach (var g in (report["coverageGaps"] as JsonArray ?? []).Concat(report["profileWarnings"] as JsonArray ?? []))
            yield return Str(g) ?? "";
        yield return $"See {output} for evidence and gaps. Compatibility remains unassessed.";
    }
}
