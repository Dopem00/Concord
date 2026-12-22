// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// the require / read_file / json_bytes / write_new helpers of skysteward/ricimport.py, file_digest of
// skysteward/installations.py and current_facts of skysteward/authorreading.py at commit c27cf8c4, with the author's
// permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took current_facts (authorreading.py) and plugin_folders (modnames.py) from SkyWright by A Piranha
// (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python to C#; one small helper class for the patch age files; the installation ledger is
// read through an interface (IInstallHistory) so Concord's own ledger reader (Steward/Installs, lane 6) plugs in.
// After the merge (stewardmerge2_1221) read_file, json_bytes, write_new and current_facts are one copy, in
// Steward/PatchTrack (TrackJson, TrackFacts); the names here pass to it.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

using Concord.Core.Steward.PatchTrack;

namespace Concord.Core.Steward.PatchAge;

/// <summary>A refusal by name: the input is not usable as it stands (exit 2). Never a partial answer.</summary>
public sealed class AgeRefusal(string message) : Exception(message);

/// <summary>What the patch age files read from an installation ledger (SkySteward's installations document; Concord's
/// reader is Steward/Installs/InstallLedger). Every shape is SkySteward's own, so SkySteward's reports and ours stay alike.</summary>
public interface IInstallHistory
{
    /// <summary>{path, sha256} of the ledger file that was read: a later step refuses when it changed.</summary>
    JsonObject Evidence { get; }

    /// <summary>The MO2 instance and mods folder the ledger binds to.</summary>
    string Instance { get; }
    string ModsDirectory { get; }

    /// <summary>A folder's recorded composition since its last install or replace (records.installation_projection):
    /// {recordedCompositionComplete: bool, appliedArchives: [{archive: {nexus: {game, modId, fileId} | null, path, sha256}}]}.
    /// Null when the ledger has no event for the folder.</summary>
    JsonObject? Composition(string folder);

    /// <summary>Every recorded archive, newest event first: {nexus: {game, modId, fileId} | null, path, sha256}. An archive
    /// the user replaced later can still be the earlier upload a review needs.</summary>
    IEnumerable<JsonObject> ArchivesNewestFirst();
}

internal static class Age
{
    public static void Require(bool ok, string message)
    {
        if (!ok) throw new AgeRefusal(message);
    }

    /// <summary>One copy of SkySteward's shared helpers (stewardmerge2_1221): read_file, json_bytes, write_new and
    /// current_facts live in Steward/PatchTrack (TrackJson, TrackFacts); here their refusals become patch age's.</summary>
    static T Shared<T>(Func<T> f)
    {
        try { return f(); }
        catch (TrackRefusal e) { throw new AgeRefusal(e.Message); }
    }

    public static string Digest(byte[] data) => TrackJson.Digest(data);

    /// <summary>Archives can be many GiB: hashed as a stream, never read whole.</summary>
    public static string FileDigest(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }

    /// <summary>The bytes and {path, sha256, modifiedAt}; refused when the file changed while it was read.</summary>
    public static (byte[] Data, JsonObject Evidence) ReadFile(string path) => Shared(() => TrackJson.ReadFile(path));

    /// <summary>UTF-8 (a BOM allowed) JSON with no repeated key.</summary>
    public static JsonNode Parse(byte[] data, string path) =>
        Shared(() => TrackJson.JsonBytes(data, path)) ?? throw new AgeRefusal($"{Path.GetFileName(path)} is not usable JSON (null)");

    /// <summary>Publish the whole document without replacing a file, even if another process creates it first.</summary>
    public static void WriteNew(string path, JsonNode doc) => Shared(() => { TrackJson.WriteNew(path, doc); return 0; });

    public static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public static bool Text(JsonNode? n) => Str(n) is { } s && s.Trim().Length > 0;

    public static int? Int(JsonNode? n)
    {
        if (n is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return null;
        return v.TryGetValue<int>(out var i) ? i : v.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue ? (int)l : null;
    }

    /// <summary>A whole number however the node holds it (a parsed document or a value set in code).</summary>
    public static long? Long(JsonNode? n) =>
        n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && long.TryParse(v.ToJsonString(), out var l) ? l : null;

    public static bool? Bool(JsonNode? n) => n is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>() : null;

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>b is a or inside it.</summary>
    public static bool Within(string inner, string outer)
    {
        var i = Path.GetFullPath(inner).TrimEnd('\\', '/');
        var o = Path.GetFullPath(outer).TrimEnd('\\', '/');
        return i.Equals(o, StringComparison.OrdinalIgnoreCase) || i.StartsWith(o + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static JsonArray Array(IEnumerable<JsonNode?> items) => new(items.ToArray());
    public static JsonArray Strings(IEnumerable<string> items) => new(items.Select(s => (JsonNode?)s).ToArray());
    public static JsonArray Ints(IEnumerable<int> items) => new(items.Select(s => (JsonNode?)s).ToArray());

    /// <summary>A copy of the object with the given members set (Python's dict(x, k=v)).</summary>
    public static JsonObject With(JsonObject? o, params (string Key, JsonNode? Value)[] set)
    {
        var copy = o?.DeepClone() as JsonObject ?? new JsonObject();
        foreach (var (k, v) in set) copy[k] = v?.DeepClone();
        return copy;
    }

    /// <summary>Profile facts (schema 1, written by `concord patches facts`, `concord author facts` or SkySteward's
    /// pagetext --facts-only), checked against the files they describe: every input's hash and every listed plugin folder
    /// must be as they were (authorreading.current_facts, one copy: TrackFacts.Current).</summary>
    public static JsonObject CurrentFacts(JsonNode? node) => Shared(() => TrackFacts.Current(node));

    /// <summary>patchage.read_facts (one copy: TrackFacts.Read).</summary>
    public static (JsonObject Facts, JsonObject Source) ReadFacts(string path) => Shared(() => TrackFacts.Read(path));

    /// <summary>({plugin: the enabled folder whose file the profile loads}) from profile facts (modnames.plugin_folders).
    /// A plugin whose loaded file is in no enabled folder, or that several folders hold with no loaded path, is absent.</summary>
    public static Dictionary<string, JsonObject> PluginFolders(JsonObject facts)
    {
        var byFolder = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var m in (facts["mods"] as JsonArray ?? []).OfType<JsonObject>())
            if (Str(m["folder"]) is { Length: > 0 } folder) byFolder.TryAdd(folder, m);
        var holders = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, mod) in byFolder)
            foreach (var p in (mod["activePlugins"] as JsonArray ?? []).Select(Str).OfType<string>())
            {
                if (!holders.TryGetValue(p, out var l)) holders[p] = l = [];
                l.Add(folder);
            }
        var winning = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var plugin in (facts["activePlugins"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Str(plugin["name"]) is not { Length: > 0 } name) continue;
            if (!holders.TryGetValue(name, out var folders) || folders.Count == 0) continue;
            var parent = Str(plugin["path"]) is { Length: > 0 } pp ? Path.GetDirectoryName(Path.GetFullPath(pp)) : null;
            string? chosen = null;
            if (parent != null)
                chosen = folders.FirstOrDefault(f => Str(byFolder[f]["path"]) is { Length: > 0 } fp
                    ? SamePath(parent, fp)
                    : string.Equals(f, Path.GetFileName(parent), StringComparison.OrdinalIgnoreCase));
            else if (folders.Count == 1) chosen = folders[0];
            if (chosen == null) continue;
            winning[name] = byFolder[chosen];
        }
        return winning;
    }
}
