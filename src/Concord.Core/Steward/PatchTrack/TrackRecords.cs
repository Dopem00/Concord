// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/records.py (Problems, date, evidence, check_decisions, check_tracking, check, template) at commit c27cf8c4,
// with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; only the two record kinds patch tracking writes (decisions, patch-tracking);
// the other kinds keep their own checkers in their lanes. Sentences unchanged.

using System.Globalization;
using System.Text.Json.Nodes;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Shape and honesty checks of an instance's own records: required fields, the fixed vocabularies, and that a
/// claim of verification names its evidence. It does not judge whether a decision is a good one.</summary>
public static class TrackRecords
{
    public static readonly string[] DecisionBasis = ["engine-requirement", "author-advice", "user-preference", "test-result", "assistant-judgement"];
    public static readonly string[] DecisionStatus = ["active", "superseded", "reversed"];

    private sealed class Problems : List<string>
    {
        public bool Need(bool ok, string sentence)
        {
            if (!ok) Add(sentence);
            return ok;
        }
    }

    public static bool Date(JsonNode? v)
    {
        if (Str(v) is not { } s || s.Length < 10) return false;
        if (!DateOnly.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        return s.Length == 10 || s.Contains('T');
    }

    private static void Evidence(Problems p, string where, JsonNode? items, bool required)
    {
        if (items is null && !required) return;
        if (!p.Need(items is JsonArray a0 && (a0.Count > 0 || !required), $"{where} needs an evidence list" + (required ? " with at least one entry" : ""))) return;
        var i = 0;
        foreach (var e in (JsonArray)items!)
        {
            var w = $"{where} evidence {++i}";
            if (!p.Need(e is JsonObject && Text(e["path"]) != Text(e["url"]), $"{w} names exactly one of path or url")) continue;
            if (Text(e!["path"])) p.Need(Text(e["sha256"]) && Str(e["sha256"])!.Length == 64, $"{w} gives the file's sha256, so a changed file is noticed");
            else p.Need(Date(e["readDate"]), $"{w} gives the date the page was read (readDate)");
        }
    }

    private static void CheckDecisions(JsonObject doc, Problems p)
    {
        if (!p.Need(doc["decisions"] is JsonArray, "decisions is a list")) return;
        var ids = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var i = 0;
        foreach (var node in (JsonArray)doc["decisions"]!)
        {
            i++;
            var d = node as JsonObject;
            var w = d != null && Text(d["id"]) ? $"decision '{Str(d["id"])}'" : $"decision {i}";
            if (!p.Need(d != null && Text(d["id"]), $"{w} has an id")) continue;
            var id = Str(d!["id"])!;
            p.Need(!ids.ContainsKey(id), $"{w} repeats an id; a changed decision gets a new entry that supersedes the old one");
            ids[id] = d;
            p.Need(Date(d["date"]), $"{w} has its date");
            p.Need(Text(d["subject"]) && Text(d["decision"]) && Text(d["reason"]), $"{w} states its subject, the decision and the reason");
            var basis = Str(d["basis"]);
            p.Need(basis != null && DecisionBasis.Contains(basis), $"{w} basis is one of: {string.Join(", ", DecisionBasis)}");
            p.Need(Str(d["status"]) is { } st && DecisionStatus.Contains(st), $"{w} status is one of: {string.Join(", ", DecisionStatus)}");
            Evidence(p, w, d["evidence"], basis is "author-advice" or "test-result" or "engine-requirement");
            if (d.ContainsKey("patchReview"))
            {
                var review = d["patchReview"] as JsonObject;
                if (p.Need(review != null && PluginName(Str(review["patch"])) && new[] { "instance", "profile", "scope", "reviewer" }.All(k => Text(review[k])),
                        $"{w} names the reviewed patch, instance, profile, scope and reviewer"))
                {
                    var snapshot = review!["snapshot"];
                    p.Need(snapshot is JsonObject && Text(snapshot["path"]) && d["evidence"] is JsonArray ev && ev.Any(x => Same(x, snapshot)),
                        $"{w} links its snapshot as evidence");
                    p.Need(review["dismissed"] is JsonArray dis && dis.All(Text), $"{w} lists the dismissed FormIDs for this snapshot");
                }
            }
            if (basis == "user-preference")
                p.Need(Text(d["statedBy"]), $"{w} rests on a preference, so it says whose and when it was stated (statedBy)");
        }
        foreach (var d in ids.Values)
            if (d["supersedes"] is { } sup)
            {
                var old = Str(sup) is { } s && ids.TryGetValue(s, out var o) ? o : null;
                p.Need(old != null && Str(old["status"]) is "superseded" or "reversed",
                    $"decision '{Str(d["id"])}' supersedes '{Str(sup) ?? sup.ToJsonString()}', which must exist and be marked superseded or reversed");
            }
    }

    private static void CheckTracking(JsonObject doc, Problems p)
    {
        var patches = doc["patches"] as JsonArray;
        if (p.Need(patches != null && patches.All(n => PluginName(Str(n))), "patches lists plugin filenames"))
        {
            p.Need(patches!.Select(n => Str(n)?.ToLowerInvariant()).Distinct().Count() == patches!.Count, "each patch is tracked once");
            p.Need(patches!.Count == 0 || Text(doc["instance"]) && Text(doc["profile"]), "tracked patches name their instance and profile");
        }
    }

    private static readonly Dictionary<string, (Action<JsonObject, Problems> Check, Func<JsonObject> Empty)> Kinds = new()
    {
        ["decisions"] = (CheckDecisions, () => new JsonObject { ["decisions"] = new JsonArray() }),
        ["patch-tracking"] = (CheckTracking, () => new JsonObject { ["instance"] = null, ["profile"] = null, ["patches"] = new JsonArray() }),
    };

    /// <summary>Every problem with one record document, each as one sentence; an empty list means it holds.</summary>
    public static List<string> Check(JsonNode? node)
    {
        var p = new Problems();
        if (!p.Need(node is JsonObject, "the record is a JSON object")) return p;
        var doc = (JsonObject)node!;
        p.Need(doc["schemaVersion"] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && Int(v) == 1, "schemaVersion is 1");
        var kind = Str(doc["kind"]);
        if (p.Need(kind != null && Kinds.ContainsKey(kind), $"kind is one of: {string.Join(", ", Kinds.Keys)}"))
            Kinds[kind!].Check(doc, p);
        return p;
    }

    public static JsonObject Template(string kind)
    {
        var doc = new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = kind,
            ["$comment"] = $"A {kind} record; the format is SkySteward's docs/INSTANCE-RECORDS.md. This file belongs to the instance.",
        };
        foreach (var (k, v) in Kinds[kind].Empty()) doc[k] = v?.DeepClone();
        return doc;
    }
}
