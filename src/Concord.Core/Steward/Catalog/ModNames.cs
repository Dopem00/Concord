// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/modnames.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python to C#; reads the catalogue through NexusCatalog instead of its files; besides SkySteward's
// profile-facts document, the plugin owners can come from Concord's own MO2 profile reader (FromProfile); a fetch goes
// through Concord's catalogue and Internet switch (one request per missing page), not through a nexuscatalog process.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;

namespace Concord.Core.Steward.Catalog;

/// <summary>Mod names for a profile's plugins, each with where it came from. In order: a declared name; the Nexus page
/// name of the mod folder that provides the loaded file (the folder's Nexus id from its meta.ini, the page from the
/// catalogue); else the MO2 folder's name with one sentence saying why no Nexus name was found. A plugin no enabled
/// folder provides (the game's own Data, say) gets no name and is listed under "unnamed" with the reason: nothing is
/// guessed. A filename several enabled folders hold is named for the folder whose file loads; the others are in alsoIn.</summary>
public static class ModNames
{
    public const string Schema = "mod-names-v1";

    /// <summary>One enabled mod folder: its name, path (or null), Nexus id (or null), whether its meta.ini was
    /// readable, and the plugin files it holds.</summary>
    public sealed record Folder(string Name, string? Path, int? NexusId, bool MetadataKnown, IReadOnlyList<string> Plugins);

    /// <summary>One active plugin and the path of the file the profile loads (null when not known).</summary>
    public sealed record Active(string Name, string? Path);

    /// <summary>What resolve reads: the enabled folders, the active plugins, and whether the reader saw everything.</summary>
    public sealed record Input(IReadOnlyList<Folder> Folders, IReadOnlyList<Active> Plugins, bool Complete, IReadOnlyList<string> Warnings);

    /// <summary>SkySteward's profile-facts document (schemaVersion 1: mods[] with folder, path, nexusId, metadataKnown,
    /// activePlugins; activePlugins[] with name and path). Throws InvalidDataException on another shape.</summary>
    public static Input FromFacts(JsonNode? facts)
    {
        if (facts is not JsonObject o || o["schemaVersion"]?.GetValueKind() != JsonValueKind.Number || (int)o["schemaVersion"]! != 1 ||
            o["mods"] is not JsonArray mods || o["activePlugins"] is not JsonArray active)
            throw new InvalidDataException("profile facts must be a schema-1 document with mods and activePlugins");
        var folders = new List<Folder>();
        foreach (var m in mods.OfType<JsonObject>())
        {
            var name = m["folder"]?.ToString();
            if (string.IsNullOrEmpty(name)) continue;
            int? id = m["nexusId"] is JsonValue v && v.TryGetValue<int>(out var n) && n > 0 ? n : null;
            var known = m["metadataKnown"] is not JsonValue k || !k.TryGetValue<bool>(out var b) || b;
            var plugins = (m["activePlugins"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? [];
            folders.Add(new Folder(name, m["path"]?.ToString(), id, known, plugins));
        }
        var list = active.OfType<JsonObject>().Where(p => p["name"] is not null)
            .Select(p => new Active(p["name"]!.ToString(), p["path"]?.ToString())).ToList();
        var warnings = (o["warnings"] as JsonArray)?.Select(x => x?.ToString() ?? "").ToList() ?? [];
        var complete = o["complete"] is JsonValue c && c.TryGetValue<bool>(out var cb) && cb;
        return new Input(folders, list, complete, warnings);
    }

    /// <summary>Concord's own reading of an MO2 profile: every enabled mod folder with the plugin files at its top, its
    /// meta.ini Nexus id; every active plugin with the file that loads (the highest-priority enabled folder holding
    /// it, else none: the game's Data). BSA-packed plugins do not exist, so loose files are the whole answer.</summary>
    public static Input FromProfile(Profile profile)
    {
        var folders = new List<Folder>();
        var winner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in profile.EnabledModsLowToHigh())
        {
            var dir = System.IO.Path.Combine(profile.Instance.ModsDir, name);
            if (!Directory.Exists(dir)) continue;
            var plugins = Directory.EnumerateFiles(dir).Select(System.IO.Path.GetFileName).OfType<string>()
                .Where(f => f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)).ToList();
            var metaFile = System.IO.Path.Combine(dir, "meta.ini");
            var meta = ModMeta.Read(dir);
            int? id = int.TryParse(meta.ModId, out var n) && n > 0 ? n : null;
            folders.Add(new Folder(name, dir, id, File.Exists(metaFile), plugins));
            foreach (var p in plugins) winner[p] = System.IO.Path.Combine(dir, p);   // low to high: the last holder wins
        }
        var active = profile.Plugins().Where(p => p.Active).Select(p => new Active(p.Name, winner.GetValueOrDefault(p.Name))).ToList();
        return new Input(folders, active, profile.Problems.Count == 0, profile.Problems.ToList());
    }

    /// <summary>(plugin -> the folder whose file loads, plugin -> the other enabled folders holding it). A plugin in no
    /// enabled folder is in neither; several holders with no loaded path named are not settled here.</summary>
    public static (Dictionary<string, Folder> Winning, Dictionary<string, List<string>> Also) PluginFolders(Input input)
    {
        var byName = input.Folders.GroupBy(f => f.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var holders = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in byName.Values)
            foreach (var p in f.Plugins)
            {
                if (!holders.TryGetValue(p, out var l)) holders[p] = l = [];
                l.Add(f.Name);
            }
        var winning = new Dictionary<string, Folder>(StringComparer.Ordinal);
        var also = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var plugin in input.Plugins)
        {
            if (!holders.TryGetValue(plugin.Name, out var folders) || folders.Count == 0) continue;
            var parent = plugin.Path is { Length: > 0 } pp ? System.IO.Path.GetDirectoryName(pp) : null;
            string? chosen = null;
            if (parent != null)
                chosen = folders.FirstOrDefault(f => byName[f].Path is { } fp
                    ? SamePath(parent, fp)
                    : string.Equals(f, System.IO.Path.GetFileName(parent), StringComparison.OrdinalIgnoreCase));
            else if (folders.Count == 1) chosen = folders[0];
            if (chosen == null) continue;
            winning[plugin.Name] = byName[chosen];
            also[plugin.Name] = folders.Where(f => f != chosen).ToList();
        }
        return (winning, also);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>The page name the catalogue holds for an id, with where it was read; (null, null) when none.</summary>
    public static (string? Name, JsonObject? Ref) PageName(NexusCatalog catalog, int nexusId)
    {
        var snap = catalog.Peek(nexusId);
        if (snap == null || string.IsNullOrWhiteSpace(snap.Name)) return (null, null);
        var path = System.IO.Path.Combine(catalog.Dir, "pages", nexusId.ToString(), "snapshot.json");
        return (snap.Name.Trim(), new JsonObject
        {
            ["path"] = path, ["sha256"] = File.Exists(path) ? Sha(path) : null, ["readDate"] = snap.ReadDate,
            ["checkedAt"] = snap.CheckedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"), ["sourceUrl"] = snap.SourceUrl,
        });
    }

    public static string Sha(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>(plugin -> {name, source, ...}, the evidence document). fetch: each page the catalogue lacks is asked for
    /// once (the catalogue's source and Internet switch decide whether a request leaves; offline it records why not).</summary>
    public static (SortedDictionary<string, JsonObject> Names, JsonObject Doc) Resolve(Input input, NexusCatalog catalog,
        IReadOnlyDictionary<string, string>? declared = null, bool fetch = false, Func<DateTimeOffset>? clock = null)
    {
        clock ??= () => DateTimeOffset.UtcNow;
        declared ??= new Dictionary<string, string>();
        var (winning, also) = PluginFolders(input);
        var names = new SortedDictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        var want = new SortedDictionary<int, List<string>>();
        var unnamed = new JsonArray();
        var all = input.Plugins.Select(p => p.Name).Concat(declared.Keys).Distinct(StringComparer.Ordinal)
            .OrderBy(p => p.ToLowerInvariant(), StringComparer.Ordinal);
        foreach (var plugin in all)
        {
            if (declared.TryGetValue(plugin, out var given) && !string.IsNullOrWhiteSpace(given))
            {
                names[plugin] = new JsonObject { ["name"] = given, ["source"] = "declared" };
                continue;
            }
            if (!winning.TryGetValue(plugin, out var mod))
            {
                unnamed.Add(new JsonObject
                {
                    ["plugin"] = plugin,
                    ["reason"] = "no enabled mod folder is known to provide the file the profile loads, so no mod name is given for it",
                });
                continue;
            }
            var e = new JsonObject { ["name"] = mod.Name, ["source"] = "mo2-folder", ["folder"] = mod.Name };
            if (also.TryGetValue(plugin, out var others) && others.Count > 0) e["alsoIn"] = new JsonArray(others.Select(x => (JsonNode)x).ToArray());
            if (mod.NexusId is { } id)
            {
                e["nexusId"] = id;
                if (!want.TryGetValue(id, out var l)) want[id] = l = [];
                l.Add(plugin);
            }
            else if (!mod.MetadataKnown) e["reason"] = $"mod folder '{mod.Name}' has no readable meta.ini, so no Nexus mod id is known";
            else e["reason"] = $"the meta.ini of mod folder '{mod.Name}' names no Nexus mod id";
            names[plugin] = e;
        }

        var fetches = new JsonArray();
        var fetched = new Dictionary<int, JsonObject>();
        if (fetch)
            foreach (var id in want.Keys.Where(i => PageName(catalog, i).Name == null))
            {
                var row = new JsonObject
                {
                    ["modId"] = id, ["time"] = Stamp(clock()), ["tool"] = "concord catalog",
                    ["args"] = new JsonObject { ["add"] = id.ToString(), ["refresh"] = "if-stale", ["max_requests"] = 1 },
                };
                var r = catalog.GetPageAsync(id, RefreshMode.IfStale, CancellationToken.None, 1).GetAwaiter().GetResult();
                var failed = r.Snapshot == null;
                row["isError"] = failed;
                row["result"] = failed
                    ? Guard.Flatten(r.Provenance.Note ?? r.Provenance.LastAttempt?.Kind ?? "no answer")
                    : $"{r.Snapshot!.Files.Count} file(s) stored ({r.RequestsAttempted} request(s))";
                row["completed"] = Stamp(clock());
                row["ok"] = PageName(catalog, id).Name != null;
                fetches.Add(row);
                fetched[id] = row;
            }

        foreach (var (id, plugins) in want)
        {
            var (name, where) = PageName(catalog, id);
            foreach (var plugin in plugins)
            {
                var e = names[plugin];
                if (name != null)
                {
                    e["name"] = name;
                    e["source"] = "nexus-catalogue";
                    e["catalogue"] = where!.DeepClone();
                    e["fetched"] = fetched.ContainsKey(id);
                    e.Remove("reason");
                }
                else if (fetched.TryGetValue(id, out var row))
                    e["reason"] = $"Nexus mod {id} has no page in the catalogue and fetching it did not store one: {row["result"]}";
                else
                    e["reason"] = $"Nexus mod {id} has no page in the catalogue at {catalog.Dir}, and names were read offline";
            }
        }

        var doc = new JsonObject
        {
            ["schema"] = Schema, ["mode"] = fetch ? "fetch" : "offline", ["catalogue"] = catalog.Dir,
            ["profileComplete"] = input.Complete, ["profileWarnings"] = new JsonArray(input.Warnings.Select(w => (JsonNode)w).ToArray()),
            ["mods"] = new JsonObject(names.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value.DeepClone()))),
            ["unnamed"] = unnamed, ["fetches"] = fetches,
        };
        return (names, doc);
    }

    /// <summary>One line: how many names came from where, and why each folder-name fallback fell back.</summary>
    public static string Summary(IReadOnlyDictionary<string, JsonObject> names)
    {
        int Count(string source) => names.Values.Count(v => v["source"]?.ToString() == source);
        var fallbacks = names.Where(kv => kv.Value["source"]?.ToString() == "mo2-folder")
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}: {kv.Value["reason"]}").ToList();
        return $"Mod names: {Count("nexus-catalogue")} from the Nexus catalogue, {Count("declared")} declared, {Count("mo2-folder")} from MO2 folders" +
               (fallbacks.Count > 0 ? $" ({string.Join("; ", fallbacks)})" : "") + ".";
    }

    private static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");
}
