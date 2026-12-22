// Part of Concord. Read and Current are ported from SkySteward by A Piranha (Piranha91),
// https://github.com/Piranha91/SkySteward, skysteward/patchage.py (read_facts) and skysteward/authorreading.py
// (current_facts) at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; Build is Concord's own (SkySteward's facts come from SkyWright's pagetext, which
// Concord does not take): the same schema-1 document from Concord's MO2 readers (Mo2.Instance, Mo2.Profile, ModMeta,
// Formats.EspHeader, VirtualData.ActivePluginsInOrder), so SkySteward's facts files and Concord's are read the same way. File
// hashes are remembered within one process by path, size and time, so a capture's repeated checks do not re-read
// every plugin.

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Vfs;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Profile facts, schema 1: the enabled mod folders of one MO2 profile, the active plugins in load order with
/// their files, hashes and header masters, and the hashes and listings a later reader uses to tell whether those inputs
/// changed. An unreadable part is a warning that marks the facts incomplete, never an empty installed set.</summary>
public static class TrackFacts
{
    private static readonly string[] FilterNames = ["meta.ini"];
    private static readonly string[] FilterExtensions = [".esp", ".esm", ".esl"];

    private static readonly ConcurrentDictionary<(string Path, long Size, DateTime Time), string> Hashes = new();

    /// <summary>SHA-256 of a file, or null when there is none.</summary>
    public static string? Hash(string path)
    {
        var f = new FileInfo(path);
        if (!f.Exists) return null;
        var key = (f.FullName.ToLowerInvariant(), f.Length, f.LastWriteTimeUtc);
        return Hashes.TryGetValue(key, out var h) ? h : Hashes[key] = Digest(File.ReadAllBytes(path));
    }

    private static string[] Names(string dir) => !Directory.Exists(dir) ? [] : Directory.EnumerateFiles(dir)
        .Where(p => FilterNames.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                    || FilterExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
        .Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray();

    /// <summary>The facts of one profile as houseCARL sees it: MO2's own lists, no workspace ignore list, the active
    /// plugins the game loads (the five base masters, Skyrim.ccc entries whose file exists, every checked plugin) in
    /// load order.</summary>
    public static JsonObject Build(string instancePath, string profileName)
    {
        var inst = new Instance(instancePath);
        var profile = inst.Profile(profileName);
        var inputs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        void Remember(string path)
        {
            path = Path.GetFullPath(path);
            if (!inputs.ContainsKey(path)) { inputs[path] = null; order.Add(path); }
        }
        Remember(Path.Combine(inst.Path, "ModOrganizer.ini"));
        foreach (var name in new[] { "modlist.txt", "plugins.txt", "loadorder.txt" })
        {
            var file = Path.Combine(profile.Path, name);
            if (!File.Exists(file)) throw new TrackRefusal($"the profile has no {name}");
            Remember(file);
        }
        var warnings = new List<string>();
        var enabled = profile.EnabledModsLowToHigh();
        warnings.AddRange(profile.Problems);
        var layers = enabled.Select(m => (Name: m, Dir: Path.GetFullPath(Path.Combine(inst.ModsDir, m)))).ToList();
        layers.Insert(0, (VirtualData.GameLayer, Path.GetFullPath(inst.DataDir)));
        layers.Add((VirtualData.OverwriteLayer, Path.GetFullPath(inst.OverwriteDir)));
        var listed = new string[layers.Count][];
        Parallel.For(0, layers.Count, i => listed[i] = Names(layers[i].Dir));
        // the plugin files of every layer, lowest first: the winner of a name is the highest layer holding it
        var v = new VirtualData();
        for (var i = 0; i < layers.Count; i++)
            foreach (var n in listed[i].Where(n => FilterExtensions.Contains(Path.GetExtension(n), StringComparer.OrdinalIgnoreCase)))
            {
                var key = Util.Paths.Norm(n);
                if (!v.Files.TryGetValue(key, out var l)) v.Files[key] = l = [];
                l.Add(new Provider(layers[i].Name, true, Path.Combine(layers[i].Dir, n), null));
            }
        var activeOrder = VirtualData.ActivePluginsInOrder(profile, v);
        var loaded = new HashSet<string>(activeOrder, StringComparer.OrdinalIgnoreCase);
        var paths = activeOrder.Select(n => v.Winner(n)?.FullPath).ToArray();
        foreach (var p in paths.OfType<string>()) Remember(p);
        var mods = new JsonArray();
        var metaFiles = new List<string>();
        for (var i = 0; i < enabled.Count; i++)
        {
            var root = layers[i + 1].Dir;
            var metaFile = Path.Combine(root, "meta.ini");
            Remember(metaFile);
            var known = File.Exists(metaFile);
            if (!known) warnings.Add($"metadata for enabled mod {enabled[i]} is unavailable");
            var meta = known ? ModMeta.Read(root) : null;
            var active = listed[i + 1].Where(loaded.Contains).Order(StringComparer.OrdinalIgnoreCase).Select(n => (JsonNode?)n).ToArray();
            mods.Add(new JsonObject
            {
                ["nexusId"] = int.TryParse(meta?.ModId, out var id) && id > 0 ? id : null,
                ["folder"] = enabled[i], ["version"] = meta?.Version,
                ["installedFileIds"] = new JsonArray((meta?.FileIds ?? []).Select(f => int.TryParse(f, out var n) ? (JsonNode?)n : null).Where(n => n != null).ToArray()),
                ["activePlugins"] = new JsonArray(active), ["metadataKnown"] = known, ["path"] = root,
            });
        }
        // hashes in parallel (thousands of plugins), then checked once more: a changed source is not a snapshot
        var keys = order.ToArray();
        var hashed = new string?[keys.Length];
        Parallel.For(0, keys.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, i => hashed[i] = Hash(keys[i]));
        for (var i = 0; i < keys.Length; i++) inputs[keys[i]] = hashed[i];
        var plugins = new JsonArray();
        for (var i = 0; i < activeOrder.Count; i++)
        {
            var path = paths[i];
            if (path is null) warnings.Add($"active plugin {activeOrder[i]} has no readable file in this profile");
            List<string>? masters = null;
            if (path != null)
                try { masters = Formats.EspHeader.Read(path).Masters; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { masters = null; }
            plugins.Add(new JsonObject
            {
                ["name"] = activeOrder[i], ["path"] = path is null ? null : Path.GetFullPath(path),
                ["sha256"] = path is null ? null : inputs[Path.GetFullPath(path)],
                ["masters"] = masters is null ? null : new JsonArray(masters.Select(m => (JsonNode?)m).ToArray()),
            });
        }
        foreach (var (path, hash) in inputs)
            if (Hash(path) != hash) throw new TrackRefusal($"profile input {Path.GetFileName(path)} changed while it was being read");
        for (var i = 0; i < layers.Count; i++)
            if (!Names(layers[i].Dir).SequenceEqual(listed[i], StringComparer.Ordinal))
                throw new TrackRefusal("the profile's plugin files changed while they were being listed");
        return new JsonObject
        {
            ["schemaVersion"] = 1, ["instance"] = inst.Path, ["profile"] = profile.Name, ["complete"] = warnings.Count == 0,
            ["mods"] = mods, ["activePlugins"] = plugins,
            ["inputs"] = new JsonArray(order.Select(p => (JsonNode?)new JsonObject { ["path"] = p, ["sha256"] = inputs[p] }).ToArray()),
            ["directories"] = new JsonArray(layers.Select((l, i) => (JsonNode?)new JsonObject
                { ["path"] = l.Dir, ["files"] = new JsonArray(listed[i].Select(n => (JsonNode?)n).ToArray()) }).ToArray()),
            ["directoryFilter"] = new JsonObject
            {
                ["names"] = new JsonArray(FilterNames.Select(n => (JsonNode?)n).ToArray()),
                ["extensions"] = new JsonArray(FilterExtensions.Select(n => (JsonNode?)n).ToArray()),
            },
            ["warnings"] = new JsonArray(warnings.Select(w => (JsonNode?)w).ToArray()),
        };
    }

    /// <summary>authorreading.current_facts: the facts' inputs are unchanged on disk (every hash and every plugin
    /// folder's listing), else refused.</summary>
    public static JsonObject Current(JsonNode? node)
    {
        var facts = node as JsonObject;
        Require(facts != null && Int(facts["schemaVersion"]) == 1 && facts["mods"] is JsonArray && facts["activePlugins"] is JsonArray
                && facts["inputs"] is JsonArray inp && inp.Count > 0 && facts["directories"] is JsonArray,
            "profile facts are incomplete; prepare them again with the explicit profile");
        var filter = facts!["directoryFilter"] as JsonObject;
        Require(filter != null && new[] { "names", "extensions" }.All(k => filter[k] is JsonArray a && a.All(Text)),
            "profile facts have no directory filter; prepare their facts again");
        var names = filter!["names"]!.AsArray().Select(n => Str(n)!.ToLowerInvariant()).ToHashSet();
        var exts = filter["extensions"]!.AsArray().Select(n => Str(n)!.ToLowerInvariant()).ToHashSet();
        foreach (var source in facts["inputs"]!.AsArray())
        {
            Require(source is JsonObject && Text(source["path"]), "a profile input has no path");
            var path = Str(source!["path"])!;
            var actual = File.Exists(path) ? Hash(path) : null;
            Require(actual == Str(source["sha256"]), $"profile input {Path.GetFileName(path)} changed; prepare its facts again");
        }
        foreach (var source in facts["directories"]!.AsArray())
        {
            Require(source is JsonObject && Text(source["path"]) && source["files"] is JsonArray, "a profile directory has no file list");
            var path = Str(source!["path"])!;
            var now = Directory.Exists(path)
                ? Directory.EnumerateFiles(path).Select(Path.GetFileName).OfType<string>()
                    .Where(n => names.Contains(n.ToLowerInvariant()) || exts.Contains(Path.GetExtension(n).ToLowerInvariant())).ToHashSet(StringComparer.Ordinal)
                : [];
            Require(now.SetEquals(source["files"]!.AsArray().Select(n => Str(n)!)), $"profile plugin directory {Path.GetFileName(path)} changed; prepare its facts again");
        }
        return facts;
    }

    /// <summary>patchage.read_facts: the facts document, current on disk, with every active plugin's hash among its inputs.</summary>
    public static (JsonObject Facts, JsonObject Source) Read(string path)
    {
        var (raw, source) = ReadFile(path);
        var facts = Current(JsonBytes(raw, path));
        Require(Bool(facts["complete"]) != null && facts["warnings"] is JsonArray, "profile coverage is missing");
        var inputs = facts["inputs"]!.AsArray().ToDictionary(i => Path.GetFullPath(Str(i!["path"])!), i => Str(i!["sha256"]), StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in facts["activePlugins"]!.AsArray())
            if (Text(plugin?["path"]) && Text(plugin!["sha256"]))
            {
                var file = Path.GetFullPath(Str(plugin["path"])!);
                Require(Path.GetFileName(file).Equals(Str(plugin["name"]), StringComparison.OrdinalIgnoreCase)
                        && inputs.GetValueOrDefault(file) == Str(plugin["sha256"]), "active plugin hash differs from facts inputs");
            }
        return (facts, source);
    }

    /// <summary>patchreview.current: the facts named by an earlier record, unchanged since.</summary>
    public static JsonObject Again(JsonNode? source)
    {
        var (facts, now) = Read(Str(source?["path"]) ?? throw new TrackRefusal("the record names no profile facts"));
        Require(Str(now["sha256"]) == Str(source!["sha256"]), "the profile facts changed");
        return facts;
    }
}
