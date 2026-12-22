// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchstate.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Adapts ideas and models from HappyCRappy (https://github.com/Synthesis-Collective/HappyCRappy,
// fe6b18d4b66acb22eb26736cdd58f53fcd03421d) by A Piranha, reused with the author's permission.
// Changes from the original: Python to C#; arguments as a record instead of argparse; the outer HappyCRappy file is
// read as strict JSON (its writer is Newtonsoft), never a YAML or CLR type.

using System.Text.Json.Nodes;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Private patch observations and decisions: which patches a profile tracks, a HappyCRappy snapshot read as an
/// observation, and an explicit review that names the exact snapshot it accepted. Only a review moves the baseline.</summary>
public static class PatchState
{
    public static JsonObject Check(JsonObject doc)
    {
        var problems = TrackRecords.Check(doc);
        Require(problems.Count == 0, string.Join(" / ", problems));
        return doc;
    }

    public static JsonObject Identity(JsonObject facts)
    {
        Require(Text(facts["instance"]) && Text(facts["profile"]), "missing instance or profile");
        return new JsonObject { ["instance"] = Str(facts["instance"]), ["profile"] = Str(facts["profile"]) };
    }

    public static void SameProfile(JsonObject a, JsonObject b) =>
        Require(SamePath(Str(a["instance"]), Str(b["instance"])) && Str(a["profile"]) == Str(b["profile"]),
            "the records name different instances or profiles");

    /// <summary>The active plugins by case-folded name, in load order.</summary>
    public static OrderedDictionary<string, JsonObject> Active(JsonObject facts)
    {
        var rows = facts["activePlugins"]!.AsArray();
        var plugins = new OrderedDictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var row = (JsonObject)r!;
            plugins[Plugin(Str(row["name"]))] = row;
        }
        Require(plugins.Count == rows.Count, "duplicate active plugin names");
        foreach (var row in plugins.Values)
        {
            var masters = row["masters"];
            Require(masters is null || masters is JsonArray m && m.All(x => PluginName(Str(x))), $"invalid header masters for {Str(row["name"])}");
        }
        return plugins;
    }

    public static void Update(JsonObject doc, JsonObject more)
    {
        foreach (var (k, v) in more) doc[k] = v?.DeepClone();
    }

    /// <summary>track: the patches a profile tracks, by name or from HappyCRappy's Settings.json (TrackedModKeys).</summary>
    public static JsonObject Track(IReadOnlyList<string> patches, string? settings, JsonObject facts, JsonObject source)
    {
        var doc = TrackRecords.Template("patch-tracking");
        Update(doc, Identity(facts));
        doc["facts"] = source.DeepClone();
        doc["createdUtc"] = Now();
        var names = new List<string>(patches);
        if (settings != null)
        {
            var (s, evidence) = Raw(settings);
            doc["settings"] = evidence;
            Require(s["TrackedModKeys"] is JsonArray, "expected HappyCRappy TrackedModKeys");
            names.AddRange(s["TrackedModKeys"]!.AsArray().Select(n => Str(n) ?? n?.ToJsonString() ?? ""));
        }
        Require(names.Count > 0, "select at least one patch");
        var plugins = Active(facts);
        doc["patches"] = new JsonArray(names.Select(n => (JsonNode?)n).ToArray());
        doc["absentFromActiveFacts"] = new JsonArray(names.Where(n => !plugins.ContainsKey(Plugin(n))).Select(n => (JsonNode?)n).ToArray());
        return Check(doc);
    }

    public static JsonObject LegacyHeader(JsonObject saved)
    {
        var stamp = Str(saved["DateTaken"]);
        Require(stamp != null, "expected a HappyCRappy DateTaken");
        // Python's fromisoformat: an offset (or Z) makes the time aware; HappyCRappy writes 7 fractional digits
        Require(System.Text.RegularExpressions.Regex.IsMatch(stamp!, @"^\d{4}-\d\d-\d\d([T ]\d\d:\d\d(:\d\d(\.\d+)?)?)?(Z|[+-]\d\d:?\d\d)?$")
                && DateTime.TryParse(stamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out _),
            $"DateTaken '{stamp}' is not an ISO time");
        var offset = System.Text.RegularExpressions.Regex.IsMatch(stamp!, @"(Z|[+-]\d\d:?\d\d)$");
        return new JsonObject { ["dateTaken"] = stamp, ["offsetKnown"] = offset, ["version"] = saved["Version"]?.DeepClone() };
    }

    /// <summary>The outer file is always Newtonsoft JSON. Never load a CLR type or evaluate a YAML tag.</summary>
    private static JsonObject LegacyBody(JsonObject context, string? version, List<string> gaps, string label)
    {
        var fmt = context.ContainsKey("SerializationType") ? Str(context["SerializationType"]) : "JSON";
        var payload = context["SerializationString"];
        var body = new JsonObject
        {
            ["format"] = fmt, ["payload"] = payload?.DeepClone(), ["fields"] = null, ["deleted"] = null, ["representation"] = null,
        };
        if (Text(payload) && fmt is "JSON" or "YAML")
        {
            if (fmt == "JSON")
            {
                try
                {
                    var obj = Parse(Str(payload)!, label) as JsonObject;
                    Require(obj != null && obj.Count > 0, "empty or non-object JSON");
                    Fingerprint(obj);
                    body["fields"] = obj!.DeepClone();
                    if (Bool(obj["IsDeleted"]) is { } del) body["deleted"] = del;
                }
                catch (TrackRefusal)
                {
                    gaps.Add($"{label} has unreadable inner JSON. Its original payload is retained.");
                    return body;
                }
            }
            if (version is { } v && v.Trim().Length > 0)
            {
                body["representation"] = $"HappyCRappy/{v}/{fmt}";
                return body;
            }
        }
        gaps.Add($"{label} lacks a known serializer, version or payload. Contents are incomparable.");
        return body;
    }

    /// <summary>import: a HappyCRappy snapshot (JSON, or its .yaml name holding the same JSON) as a patch-snapshot.</summary>
    public static JsonObject ImportSnapshot(string file, string instance, string profile)
    {
        var (saved, source) = Raw(file);
        var meta = LegacyHeader(saved);
        Require(profile.Trim().Length > 0, "provide a profile for the imported snapshot");
        var crKey = Str(saved["CRModKey"]);
        var patch = Plugin(crKey);
        Require(saved["SnapshotsByType"] is JsonArray, "expected a HappyCRappy snapshot list");
        var gaps = new List<string> { "HappyCRappy recorded patch contexts only. Plugin hashes, full inventories, profile and actual winners " +
                                      "were not verified. The instance and profile are caller-supplied." };
        if (Bool(meta["offsetKnown"]) != true) gaps.Add("DateTaken has no UTC offset. The original local time is retained.");
        var forms = new JsonObject();
        var plugins = new JsonObject { [patch] = new JsonObject { ["name"] = crKey, ["sha256"] = null } };
        var version = Str(meta["version"]);
        foreach (var r in saved["SnapshotsByType"]!.AsArray())
        {
            var row = r as JsonObject;
            Require(row != null, "expected HappyCRappy snapshot rows");
            var key = FormKey(Str(row!["FormKey"]));
            Require(!forms.ContainsKey(key) && row["OverrideOrder"] is JsonArray && row["ContextSnapshots"] is JsonArray
                    && (row["RecordType"] is null || Str(row["RecordType"]) != null),
                $"duplicate or malformed legacy record {key}");
            var order = row["OverrideOrder"]!.AsArray().Select(n => Plugin(Str(n))).ToList();
            Require(order.Count == order.Distinct().Count(), $"repeated provider for {key}");
            foreach (var n in row["OverrideOrder"]!.AsArray())
                if (!plugins.ContainsKey(Plugin(Str(n)))) plugins[Plugin(Str(n))] = new JsonObject { ["name"] = Str(n), ["sha256"] = null };
            var bodies = new JsonObject();
            var issues = new List<string>();
            foreach (var c in row["ContextSnapshots"]!.AsArray())
            {
                var context = (JsonObject)c!;
                var name = Str(context["SourceModKey"]);
                var who = Plugin(name);
                Require(!bodies.ContainsKey(who), $"repeated context for {key}");
                if (!plugins.ContainsKey(who)) plugins[who] = new JsonObject { ["name"] = name, ["sha256"] = null };
                bodies[who] = LegacyBody(context, version, issues, $"{key} in {name}");
            }
            if (!order.ToHashSet().SetEquals(bodies.Select(b => b.Key)) || !order.Contains(patch))
                issues.Add($"{key} has incomplete or inconsistent saved contexts.");
            if (!Text(row["RecordType"])) issues.Add($"{key} has no serialized record category.");
            forms[key] = new JsonObject
            {
                ["formid"] = Str(row["FormKey"]), ["type"] = row["RecordType"]?.DeepClone(), ["formType"] = row["FormType"]?.DeepClone(),
                ["order"] = new JsonArray(order.Select(o => (JsonNode?)o).ToArray()), ["winner"] = null,
                ["lastListed"] = order.Count > 0 ? order[^1] : null, ["chainComplete"] = false, ["bodies"] = bodies,
                ["gaps"] = new JsonArray(issues.Select(i => (JsonNode?)i).ToArray()),
            };
        }
        if (forms.Any(r => r.Value!["bodies"]!.AsObject().Any(b => Str(b.Value!["format"]) == "YAML")))
            gaps.Add("YAML is preserved verbatim. Only exact text differences within one serializer version are shown.");
        return new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "patch-snapshot", ["origin"] = "HappyCRappy", ["createdUtc"] = Now(),
            ["instance"] = Path.GetFullPath(instance), ["profile"] = profile, ["patch"] = patch, ["legacy"] = meta,
            ["plugins"] = plugins, ["source"] = source, ["records"] = forms, ["inventories"] = new JsonArray(),
            ["participants"] = new JsonArray(), ["gaps"] = new JsonArray(gaps.Select(g => (JsonNode?)g).ToArray()),
        };
    }

    /// <summary>load: a saved patch-snapshot whose contents still match its contentSha256.</summary>
    public static (JsonObject Snap, JsonObject Source) Load(string path)
    {
        var (snap, source) = Read(path, "patch-snapshot");
        var digest = Str(snap["contentSha256"]);
        snap.Remove("contentSha256");
        Require(digest == Fingerprint(snap), "snapshot contents changed");
        var plugins = snap["plugins"] as JsonObject;
        Require(Str(snap["origin"]) is "HappyCRappy" or "houseCARL" && plugins != null && Str(snap["patch"]) is { } p && plugins.ContainsKey(p)
                && snap["gaps"] is JsonArray && snap["records"] is JsonObject, "invalid snapshot");
        Identity(snap);
        foreach (var (key, r) in snap["records"]!.AsObject())
        {
            var row = r as JsonObject;
            Require(row != null && FormKey(Str(row["formid"])) == key && row["bodies"] is JsonObject b && b.All(x => plugins!.ContainsKey(x.Key))
                    && (!Truthy(row["winner"]) || plugins!.ContainsKey(Str(row["winner"]) ?? "")), $"invalid saved record {key}");
        }
        return (snap, source);
    }

    /// <summary>The decisions file to add a review to (a new version is written; the old file is never changed).</summary>
    public static JsonObject ReviewLog(string? path)
    {
        if (path == null) return TrackRecords.Template("decisions");
        var (doc, source) = Read(path, "decisions");
        Check(doc);
        doc["previousDecisions"] = source;
        return doc;
    }

    /// <summary>The one active review of this snapshot's patch, instance and profile, or null.</summary>
    public static JsonObject? LastReview(JsonObject doc, JsonObject snap)
    {
        var matches = doc["decisions"]!.AsArray().OfType<JsonObject>().Where(d => Str(d["status"]) == "active"
            && d["patchReview"] is JsonObject r && Plugin(Str(r["patch"])) == Str(snap["patch"])
            && SamePath(Str(r["instance"]), Str(snap["instance"])) && Str(r["profile"]) == Str(snap["profile"])).ToList();
        Require(matches.Count <= 1, "several active reviews for this patch, reconcile the decisions");
        return matches.FirstOrDefault();
    }

    /// <summary>The snapshot a review accepted (or its relocated copy), checked against the review's hash.</summary>
    public static (JsonObject Snap, JsonObject Evidence) ReviewedSnapshot(JsonObject decision, string? overridePath = null)
    {
        var reference = decision["patchReview"]!["snapshot"]!;
        var (snap, evidence) = Load(overridePath ?? Str(reference["path"])!);
        Require(Str(evidence["sha256"]) == Str(reference["sha256"]) && Str(snap["patch"]) == Plugin(Str(decision["patchReview"]!["patch"])),
            "the snapshot does not match the review");
        SameProfile(snap, (JsonObject)decision["patchReview"]!);
        return (snap, evidence);
    }

    public sealed record ReviewArgs(string Snapshot, string? Reviews, string Id, string Scope, string Decision, string Reason, string By,
        string Basis, IReadOnlyList<string> Evidence, IReadOnlyList<string> Dismiss);

    /// <summary>review: an explicit review in a new version of the decisions file; an earlier active review of the same
    /// patch is marked superseded.</summary>
    public static JsonObject Review(ReviewArgs a)
    {
        Require(a.Basis is "user-preference" or "assistant-judgement" or "test-result", "--basis is user-preference, assistant-judgement or test-result");
        var (snap, source) = Load(a.Snapshot);
        var doc = ReviewLog(a.Reviews);
        var previous = LastReview(doc, snap);
        var dismissed = a.Dismiss.Select(FormKey).Distinct().Order(StringComparer.Ordinal).ToList();
        var records = snap["records"]!.AsObject();
        Require(records.Count > 0 && dismissed.All(records.ContainsKey), "review needs observed records and any dismissed IDs must be among them");
        var who = Str(snap["plugins"]![Str(snap["patch"])!]!["name"]);
        var info = Identity(snap);
        var now = Now();
        Update(info, new JsonObject
        {
            ["patch"] = who, ["snapshot"] = source.DeepClone(), ["scope"] = a.Scope, ["reviewer"] = a.By, ["reviewedUtc"] = now,
            ["dismissed"] = new JsonArray(dismissed.Select(d => (JsonNode?)d).ToArray()), ["origin"] = Str(snap["origin"]),
        });
        var evidence = new JsonArray(source.DeepClone());
        foreach (var e in a.Evidence) evidence.Add(ReadFile(e).Evidence);
        var entry = new JsonObject
        {
            ["id"] = a.Id, ["date"] = now[..10], ["subject"] = who, ["reason"] = a.Reason, ["decision"] = a.Decision,
            ["status"] = "active", ["basis"] = a.Basis, ["patchReview"] = info, ["evidence"] = evidence,
        };
        if (a.Basis == "user-preference") entry["statedBy"] = a.By;
        if (previous != null)
        {
            previous["status"] = "superseded";
            entry["supersedes"] = previous["id"]?.DeepClone();
        }
        doc["decisions"]!.AsArray().Add(entry);
        return Check(doc);
    }
}
