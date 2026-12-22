// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/ricimport.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: C# port of build() and write_new(); the output keeps SkySteward's format and producer
// "skysteward.ricimport", so SkySteward's records.py check reads it; records.check itself is not ported (the merge input
// gets the shape checks build() relies on).
// Reads the save format of Remember Installation Choices by miere
// (https://www.nexusmods.com/skyrimspecialedition/mods/140678); no RIC code is included.
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Steward.Installs;

/// <summary>Refusal of a whole RIC import: one sentence, nothing written.</summary>
public sealed class RicRefusal(string message) : Exception(message);

/// <summary>Imports Remember Installation Choices saves into a new installer-choices record (SkySteward's format,
/// docs/INSTANCE-RECORDS.md). RIC 1.2.4's FomodSave.toDict shape: v4 names a save after the mod folder, v3 replaces
/// every character outside [a-zA-Z0-9_.-] with '_'. RIC records no archive, version or installation id, so every match
/// stays "unverified". Unreadable inputs, ambiguous names or a changed input refuse the whole import.</summary>
public static class RicImport
{
    public static readonly string[] Layouts = ["v4", "v3"];

    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    public static readonly Dictionary<string, string> ProvenanceLevels = new()
    {
        ["recorded-at-install"] = "ground truth: recorded by the mod manager or an installer plugin when the mod was installed",
        ["assistant-install"] = "ground truth: the assistant performed the install and recorded what it selected",
        ["user-stated"] = "the user's statement of what they selected",
        ["archive-diff"] = "inferred: the installer's option file lists compared with the installed files",
        ["unknown"] = "not known; nothing was reconstructed",
    };

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new RicRefusal(message);
    }

    /// <summary>A RIC save's file name for a mod folder (the layout's escape), with ".json".</summary>
    public static string SaveFilename(string mod, string layout)
    {
        Require(Layouts.Contains(layout), "RIC layout must be v3 or v4");
        if (layout == "v4") return mod + ".json";
        // Python's re.sub works on code points: one '_' for a character outside the BMP, not two
        var sb = new StringBuilder();
        foreach (var r in mod.EnumerateRunes())
            sb.Append(r.IsAscii && (char.IsAsciiLetterOrDigit((char)r.Value) || r.Value is '_' or '.' or '-') ? (char)r.Value : '_');
        return sb + ".json";
    }

    /// <summary>Where RIC 1.2.4 keeps one game's saves: &lt;MO2 plugin data&gt;\remember_installation_choices\saves_&lt;layout&gt;\&lt;game, v3-escaped&gt;.</summary>
    public static string SavesDirectory(string pluginData, string gameName, string layout = "v4")
    {
        Require(Layouts.Contains(layout), "RIC layout must be v3 or v4");
        Require(!string.IsNullOrWhiteSpace(gameName), "the managed game's name is needed to find RIC's saves");
        return Path.Combine(pluginData, "remember_installation_choices", "saves_" + layout, SaveFilename(gameName, "v3")[..^".json".Length]);
    }

    private sealed record Seen(string? Sha, long MtimeTicks);

    private static (byte[] Data, JsonObject Evidence) ReadFile(string path, Dictionary<string, Seen?> observed)
    {
        var before = new FileInfo(path);
        var data = File.ReadAllBytes(path);
        var after = new FileInfo(path);
        Require(before.Length == after.Length && before.LastWriteTimeUtc == after.LastWriteTimeUtc, $"{Path.GetFileName(path)} changed while it was read");
        var sha = InstallLedger.Sha256(data);
        observed[path] = new Seen(sha, after.LastWriteTimeUtc.Ticks);
        return (data, new JsonObject { ["path"] = path, ["sha256"] = sha, ["modifiedAt"] = Utc(after.LastWriteTimeUtc) });
    }

    /// <summary>Python's datetime.fromtimestamp(st_mtime, utc).isoformat() for the same file time: the time goes through a
    /// double of seconds (as os.stat's st_mtime does) and its fraction is rounded half-even to microseconds, so both
    /// write the same text; microseconds only when there are any.</summary>
    public static string Utc(DateTime utc)
    {
        // CPython's os.stat: st_mtime = sec + nsec * 1e-9 as a double (fill_time)
        var ticks = (utc - DateTime.UnixEpoch).Ticks;
        var t = (double)(ticks / TimeSpan.TicksPerSecond) + ticks % TimeSpan.TicksPerSecond * 100 * 1e-9;
        var seconds = Math.Floor(t);
        var micro = (long)Math.Round((t - seconds) * 1e6, MidpointRounding.ToEven);
        if (micro >= 1_000_000) { seconds += 1; micro -= 1_000_000; }
        var whole = DateTime.UnixEpoch.AddSeconds(seconds);
        return whole.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + (micro != 0 ? "." + micro.ToString("D6", CultureInfo.InvariantCulture) : "") + "+00:00";
    }

    private static JsonNode? ParseJson(byte[] data, string path)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(data).TrimStart('﻿');
            return JsonNode.Parse(text, documentOptions: Strict);
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or ArgumentException)
        {
            throw new RicRefusal($"{Path.GetFileName(path)} is not usable JSON ({e.Message})");
        }
    }

    private static bool Text(JsonNode? v) => v is JsonValue j && j.GetValueKind() == JsonValueKind.String && j.GetValue<string>().Trim().Length > 0;

    private static bool IsString(JsonNode? v) => v is JsonValue j && j.GetValueKind() == JsonValueKind.String;

    /// <summary>Every captured choice, selected and unselected, with labels and RIC positions kept even when labels repeat.</summary>
    public static (JsonArray Selected, JsonArray Unselected) Choices(JsonNode? doc)
    {
        Require(doc is JsonObject o && o["steps"] is JsonArray, "the RIC save needs a steps list");
        JsonArray selected = [], unselected = [];
        var steps = (JsonArray)doc!["steps"]!;
        for (var si = 0; si < steps.Count; si++)
        {
            var step = steps[si] as JsonObject;
            Require(step != null && IsString(step["title"]) && step["groups"] is JsonArray, $"RIC step {si} needs title and groups");
            var groups = (JsonArray)step!["groups"]!;
            for (var gi = 0; gi < groups.Count; gi++)
            {
                var group = groups[gi] as JsonObject;
                Require(group != null && IsString(group["title"]) && group["choices"] is JsonArray, $"RIC group {si}/{gi} needs title and choices");
                var choices = (JsonArray)group!["choices"]!;
                for (var ci = 0; ci < choices.Count; ci++)
                {
                    var choice = choices[ci] as JsonObject;
                    Require(choice != null && Text(choice["text"]) && choice["isChecked"] is JsonValue b && b.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                        $"RIC choice {si}/{gi}/{ci} needs text and a boolean isChecked");
                    var indices = new List<int>();
                    foreach (var x in new[] { step, group, choice! })
                    {
                        var w = x["widgetIndex"];
                        var ok = w == null ? true : w is JsonValue wv && wv.GetValueKind() == JsonValueKind.Number && wv.TryGetValue<int>(out var i) && i >= -1;
                        Require(ok, $"RIC choice {si}/{gi}/{ci} has an invalid widgetIndex");
                        indices.Add(w == null ? -1 : w.GetValue<int>());
                    }
                    var row = new JsonObject
                    {
                        ["step"] = step["title"]!.GetValue<string>(), ["group"] = group["title"]!.GetValue<string>(),
                        ["option"] = choice!["text"]!.GetValue<string>(), ["ricPosition"] = new JsonArray(si, gi, ci),
                        ["ricWidgetIndices"] = new JsonArray(indices.Select(i => (JsonNode?)i).ToArray()),
                    };
                    (choice["isChecked"]!.GetValue<bool>() ? selected : unselected).Add(row);
                }
            }
        }
        Require(selected.Count > 0 || unselected.Count > 0, "the RIC save contains no captured choices");
        return (selected, unselected);
    }

    private static List<string> DirectoryNames(string path, bool directories) =>
        (directories ? new DirectoryInfo(path).GetDirectories().Select(d => d.Name)
            : new DirectoryInfo(path).GetFiles().Where(f => f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase)).Select(f => f.Name))
        .OrderBy(n => n.ToLowerInvariant(), StringComparer.Ordinal).ToList();

    private static Dictionary<string, string> Keyed(IEnumerable<string> names, string label)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            Require(!result.ContainsKey(name.ToLowerInvariant()), $"{label} contains ambiguous names differing only by case: {name}");
            result[name.ToLowerInvariant()] = name;
        }
        return result;
    }

    private static JsonObject ReadChoiceRecord(string path, string modDir, string layout, Dictionary<string, Seen?> observed)
    {
        var (raw, source) = ReadFile(path, observed);
        JsonArray selected, unselected;
        try { (selected, unselected) = Choices(ParseJson(raw, path)); }
        catch (RicRefusal e) { throw new RicRefusal($"{Path.GetFileName(path)}: {e.Message}"); }
        var meta = Path.Combine(modDir, "meta.ini");
        JsonObject? metadata = null;
        if (File.Exists(meta)) metadata = ReadFile(meta, observed).Evidence;
        else observed[meta] = null;
        var ricSource = new JsonObject { ["schemaVersion"] = 1, ["recorder"] = "Remember Installation Choices", ["layout"] = layout };
        foreach (var kv in source) ricSource[kv.Key] = kv.Value?.DeepClone();
        return new JsonObject
        {
            ["provenance"] = "recorded-at-install", ["selected"] = selected, ["unselected"] = unselected, ["ricSource"] = ricSource,
            ["installationMatch"] = new JsonObject
            {
                ["status"] = "unverified", ["modDirectory"] = modDir, ["metadataAtImport"] = metadata,
                ["reason"] = "Matched by folder name in caller-supplied directories; RIC records no archive, version or installation identifier, so these choices may describe an earlier installation.",
            },
        };
    }

    /// <summary>The complete record in memory (ricimport.build): every RIC save matched to the one mod folder whose
    /// layout name it is, merged into an earlier record when given; a mod whose earlier record differs is replaced only
    /// when named in replace.</summary>
    public static JsonObject Build(string instance, string modsDir, string ricDir, string layout = "v4", string? merge = null, IReadOnlyCollection<string>? replace = null)
    {
        Require(Layouts.Contains(layout), "RIC layout must be v3 or v4");
        instance = Path.GetFullPath(instance);
        modsDir = Path.GetFullPath(modsDir);
        ricDir = Path.GetFullPath(ricDir);
        Require(File.Exists(Path.Combine(instance, "ModOrganizer.ini")), "the instance has no ModOrganizer.ini");
        Require(Directory.Exists(modsDir), "the named mods folder is unavailable");
        Require(Directory.Exists(ricDir), "the named RIC saves folder is unavailable");
        Require(!InstallLedger.SamePath(modsDir, ricDir), "the mods folder and RIC saves folder must differ");
        var observed = new Dictionary<string, Seen?>(StringComparer.OrdinalIgnoreCase);
        var instanceInput = ReadFile(Path.Combine(instance, "ModOrganizer.ini"), observed).Evidence;
        var modNames = DirectoryNames(modsDir, true);
        var saveNames = DirectoryNames(ricDir, false);
        Keyed(modNames, "the mods folder");
        var saves = Keyed(saveNames, "the RIC saves folder");
        Require(saveNames.Count > 0, "the RIC saves folder contains no JSON files");
        var candidates = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var name in modNames)
        {
            var key = SaveFilename(name, layout).ToLowerInvariant();
            if (!candidates.TryGetValue(key, out var list)) candidates[key] = list = [];
            list.Add(name);
        }

        JsonObject doc = Template();
        JsonObject? mergeEvidence = null;
        if (merge != null)
        {
            merge = Path.GetFullPath(merge);
            var (raw, ev) = ReadFile(merge, observed);
            mergeEvidence = ev;
            Require(ParseJson(raw, merge) is JsonObject m && InstallLedger.Str(m, "kind") == "installer-choices", "the merge input is not an installer-choices record");
            doc = (JsonObject)ParseJson(raw, merge)!;
            Require(doc["schemaVersion"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.Number && sv.GetValue<int>() == 1 && doc["mods"] is JsonObject,
                "the merge input fails the record checker: schemaVersion is 1 and mods is an object keyed by the mod folder's name");
            if (doc.ContainsKey("instance"))
                Require(IsString(doc["instance"]) && InstallLedger.SamePath(doc["instance"]!.GetValue<string>(), instance), "the merge input belongs to a different instance");
        }
        var mods = (JsonObject)doc["mods"]!;
        var existing = Keyed(mods.Select(kv => kv.Key).ToList(), "the existing record");
        var replacements = (replace ?? []).Select(r => r.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        Require(replacements.All(existing.ContainsKey), "--replace names a mod that is not in the existing record");
        doc["instance"] = instance;
        JsonArray imported = [], unchanged = [], replaced = [], unmatched = [];
        var matched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, filename) in saves)
        {
            if (!candidates.TryGetValue(key, out var matching))
            {
                unmatched.Add(new JsonObject { ["file"] = filename, ["reason"] = "no installed mod folder matches this RIC filename" });
                continue;
            }
            Require(matching.Count == 1, $"RIC filename {filename} matches several mod folders: {string.Join(", ", matching)}");
            var name = matching[0];
            matched.Add(name);
            var entry = ReadChoiceRecord(Path.Combine(ricDir, filename), Path.Combine(modsDir, name), layout, observed);
            if (existing.TryGetValue(name.ToLowerInvariant(), out var oldKey))
            {
                var old = mods[oldKey] as JsonObject;
                // extra user annotations on the earlier record do not make it a different observation
                if (old != null && entry.All(kv => JsonNode.DeepEquals(old[kv.Key], kv.Value)))
                {
                    unchanged.Add(oldKey);
                    continue;
                }
                Require(replacements.Contains(name.ToLowerInvariant()),
                    $"{name} already has a different record; review it and name it with --replace to import into the new output");
                replaced.Add(oldKey);
                mods.Remove(oldKey);
            }
            mods[name] = entry;
            imported.Add(name);
        }
        Require(matched.Count > 0, "no RIC save matched an installed mod folder");
        Require(replacements.All(r => matched.Any(m => m.ToLowerInvariant() == r)), "--replace names a mod with no matching RIC save");
        var without = new JsonArray(modNames.Where(n => !matched.Contains(n)).Select(n => (JsonNode?)new JsonObject
            { ["mod"] = n, ["reason"] = "no matching RIC save; this does not establish whether the mod used a FOMOD installer" }).ToArray());
        doc["ricImport"] = new JsonObject
        {
            ["schemaVersion"] = 1, ["producer"] = "skysteward.ricimport", ["importedAt"] = Utc(DateTime.UtcNow),
            ["layout"] = layout, ["modsDirectory"] = modsDir, ["savesDirectory"] = ricDir, ["directoryAssociation"] = "caller-supplied",
            ["instanceInput"] = instanceInput, ["mergeSource"] = mergeEvidence,
            ["importedMods"] = imported, ["unchangedMods"] = unchanged, ["replacedMods"] = replaced, ["modsWithoutSave"] = without,
            ["unmatchedSaves"] = unmatched,
            ["coverage"] = "Only JSON saves in the named directory were considered; current installation choices and unvisited installer steps are not verified.",
        };
        // refuse a recorder or installer changing any observed input during this operation
        foreach (var (path, seen) in observed)
            if (seen == null) Require(!File.Exists(path), $"{Path.GetFileName(path)} appeared during import");
            else Require(InstallLedger.Sha256(File.ReadAllBytes(path)) == seen.Sha && File.GetLastWriteTimeUtc(path).Ticks == seen.MtimeTicks,
                $"{Path.GetFileName(path)} changed during import");
        Require(DirectoryNames(modsDir, true).SequenceEqual(modNames) && DirectoryNames(ricDir, false).SequenceEqual(saveNames), "the mod or RIC directory changed during import");
        return doc;
    }

    /// <summary>records.template("installer-choices").</summary>
    public static JsonObject Template()
    {
        var levels = new JsonObject();
        foreach (var (k, v) in ProvenanceLevels) levels[k] = v;
        return new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "installer-choices",
            ["$comment"] = "A installer-choices record; the format is SkySteward's docs/INSTANCE-RECORDS.md. This file belongs to the instance.",
            ["provenanceLevels"] = levels, ["mods"] = new JsonObject(),
        };
    }

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Publishes the record as a NEW file (write_new): written whole to a temporary file, then moved to a name
    /// that must not exist; an existing file is never replaced. The output must be a .json outside the mods and RIC folders.</summary>
    public static void WriteNew(string output, JsonObject doc, params string[] outside)
    {
        output = Path.GetFullPath(output);
        Require(!File.Exists(output), "the output already exists");
        Require(output.EndsWith(".json", StringComparison.OrdinalIgnoreCase), "the output must be a JSON file");
        foreach (var dir in outside)
        {
            var root = Path.GetFullPath(dir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            Require(!output.StartsWith(root, StringComparison.OrdinalIgnoreCase), "the output must be outside the mods and RIC saves folders");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var tmp = output + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                var bytes = Encoding.UTF8.GetBytes(doc.ToJsonString(Pretty).Replace("\r\n", "\n") + "\n");
                fs.Write(bytes);
                fs.Flush(true);
            }
            File.Move(tmp, output, overwrite: false);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }
}
