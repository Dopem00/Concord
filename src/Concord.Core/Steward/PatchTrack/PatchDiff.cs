// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchdiff.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Adapts ideas and models from HappyCRappy (https://github.com/Synthesis-Collective/HappyCRappy,
// fe6b18d4b66acb22eb26736cdd58f53fcd03421d) by A Piranha, reused with the author's permission.
// Changes from the original: Python to C#; arguments as parameters instead of argparse. Wording unchanged.

using System.Text.Json.Nodes;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Compare saved evidence without touching the installation: per record what the patch carried when it was
/// last reviewed against what it carries now, which records newly disagree outside the patch, and which winners moved.
/// Attribute values, never a motive or a compatibility judgement.</summary>
public static class PatchDiff
{
    public static readonly HashSet<string> WorldTypes = new(StringComparer.Ordinal)
    {
        "REFR", "ACHR", "CELL", "WRLD", "LAND", "NAVM", "PlacedObject", "PlacedNpc", "Cell", "Worldspace",
        "Landscape", "NavigationMesh", "PlacedObjects", "Worldspaces", "Cells",
    };

    private static IEnumerable<string> Strings(JsonNode? a) => (a as JsonArray ?? []).Select(n => Str(n)!);

    private static JsonObject Bodies(JsonObject? row) => row?["bodies"] as JsonObject ?? [];

    private static JsonObject? Body(JsonObject? row, string? who) => who != null ? Bodies(row)[who] as JsonObject : null;

    public static HashSet<string> Known(JsonObject? row) =>
        Strings(row?["order"]).Concat(Bodies(row).Select(b => b.Key)).ToHashSet(StringComparer.Ordinal);

    public static bool Absent(JsonObject? snapshot, JsonObject? row, string who) =>
        snapshot != null && Truthy(snapshot["profileComplete"]) && !Known(row).Contains(who)
        && (Truthy(row?["chainComplete"]) || Strings(snapshot["inventories"]).Contains(who) || !(snapshot["plugins"] as JsonObject ?? []).ContainsKey(who));

    public static bool Comparable(JsonObject? a, JsonObject? b) =>
        a != null && b != null && Truthy(a["representation"]) && Str(a["representation"]) == Str(b["representation"]);

    private static bool? Deleted(JsonObject b) => Bool(b["deleted"]);

    /// <summary>True or false only in the common representation. Missing paths are not negative values.</summary>
    public static bool? Difference(JsonObject? a, JsonObject? b)
    {
        if (!Comparable(a, b)) return null;
        if (!Same(a!["type"], b!["type"])) return true;
        if (Deleted(a) is { } x && Deleted(b) is { } y && x != y) return true;
        if (a["fields"] is null) return !Same(a["payload"], b["payload"]);
        return Fingerprint(a["fields"]) != Fingerprint(b["fields"]);
    }

    /// <summary>Require two observed, independent participants. An incomplete comparison cannot establish equality.</summary>
    public static bool? Disagreement(JsonObject? row, IEnumerable<string> people)
    {
        var bodies = Bodies(row);
        var unknown = Truthy(row?["gaps"]);
        var list = people.Order(StringComparer.Ordinal).ToList();
        for (var i = 0; i < list.Count; i++)
            for (var j = i + 1; j < list.Count; j++)
            {
                var a = bodies[list[i]] as JsonObject;
                var b = bodies[list[j]] as JsonObject;
                if (!Comparable(a, b)) { unknown = true; continue; }
                if (!Same(a!["type"], b!["type"])) { unknown = true; continue; }
                if (Deleted(a) is { } da && Deleted(b) is { } db && da != db) return true;
                // A known difference survives a cut elsewhere. A path seen on just one side may itself be cut.
                var xf = a["fields"] as JsonObject ?? [];
                var yf = b["fields"] as JsonObject ?? [];
                if (xf.Any(p => yf.ContainsKey(p.Key) && !Same(p.Value, yf[p.Key]))) return true;
                if (!xf.Select(p => p.Key).ToHashSet().SetEquals(yf.Select(p => p.Key))) unknown = true;
            }
        return unknown ? null : false;
    }

    public static string? Overlap(JsonObject? before, JsonObject? old, JsonObject after, JsonObject? current)
    {
        var patch = Str(after["patch"])!;
        var people = Known(current);
        people.IntersectWith(Strings(after["participants"]));
        if (Known(current).Contains(patch) || people.Count < 2) return null;
        if (!Absent(after, current, patch)) return "patch coverage unknown";
        var result = Disagreement(current, people);
        if (result is null) return "unassessed";
        if (result == false) return "same projected values";
        if (Known(old).Contains(patch)) return "previously covered by the patch";
        if (before == null || Truthy(before["patchOnly"]) || !Absent(before, old, patch) || !Truthy(before["patchTreeComplete"]))
            return "present now, previous state unknown";
        // An earlier search must cover the same population, including previously unshared IDs.
        var inventories = Strings(before["inventories"]).ToHashSet();
        var plugins = before["plugins"] as JsonObject ?? [];
        if (people.Any(n => !inventories.Contains(n) && plugins.ContainsKey(n))) return "present now, previous state unknown";
        var prior = Known(old);
        prior.IntersectWith(people.Union(Strings(before["participants"])));
        var previous = Disagreement(old, prior);
        if (previous is null) return "present now, previous state unknown";
        if (previous == true) return "also present before";
        if (!Strings(before["participants"]).All(inventories.Contains)) return "present now, previous state unknown";
        return "new disagreement";
    }

    private static JsonArray FieldChanges(JsonObject a, JsonObject b)
    {
        var rows = new JsonArray();
        if (a["fields"] is not JsonObject left) return rows;
        var right = b["fields"] as JsonObject ?? [];
        foreach (var k in left.Select(p => p.Key).Union(right.Select(p => p.Key)).Order(StringComparer.Ordinal))
        {
            var inLeft = left.ContainsKey(k);
            var inRight = right.ContainsKey(k);
            if (inLeft && inRight && Fingerprint(left[k]) == Fingerprint(right[k])) continue;
            rows.Add(new JsonObject
            {
                ["path"] = k, ["before"] = left[k]?.DeepClone(), ["after"] = right[k]?.DeepClone(),
                ["scope"] = inLeft && inRight ? "both" : "one projection only",
            });
        }
        return rows;
    }

    private static JsonArray? WinnerChanges(JsonObject? old, JsonObject? @new)
    {
        var a = Body(old, Str(old?["winner"]));
        var b = Body(@new, Str(@new?["winner"]));
        if (Comparable(a, b) && Same(a!["type"], b!["type"]) && Deleted(a) == false && Deleted(b) == false) return FieldChanges(a, b);
        return null;
    }

    /// <summary>Show current disagreements, including a later winner, even without a previous snapshot.</summary>
    private static JsonArray DifferingFields(JsonObject? row, Func<string?, string?> label)
    {
        var groups = new SortedDictionary<(string Type, string Path), List<(string Who, JsonNode? Value)>>(
            Comparer<(string Type, string Path)>.Create((x, y) =>
            {
                var c = string.CompareOrdinal(x.Type, y.Type);
                return c != 0 ? c : string.CompareOrdinal(x.Path, y.Path);
            }));
        foreach (var (who, node) in Bodies(row))
        {
            var b = (JsonObject)node!;
            if (Truthy(b["type"]) && Deleted(b) == false)
                foreach (var (path, value) in b["fields"]!.AsObject())
                {
                    var key = (Str(b["type"])!, path);
                    if (!groups.TryGetValue(key, out var l)) groups[key] = l = [];
                    l.Add((who, value));
                }
        }
        var rows = new JsonArray();
        foreach (var ((kind, path), values) in groups)
        {
            if (values.Select(v => Canonical(v.Value)).Distinct().Count() <= 1) continue;
            var byLabel = new JsonObject();
            foreach (var (who, value) in values) byLabel[label(who)!] = value?.DeepClone();
            var winner = Str(row?["winner"]);
            rows.Add(new JsonObject
            {
                ["type"] = kind, ["path"] = path, ["values"] = byLabel,
                ["winningValue"] = values.Where(v => v.Who == winner).Select(v => v.Value?.DeepClone()).FirstOrDefault(),
            });
        }
        return rows;
    }

    /// <summary>A four-way comparison. Attribute values, never a motive or a compatibility judgement.</summary>
    private static JsonArray Forwarding(JsonObject? old, JsonObject current, string patch, Func<string?, string?> label)
    {
        var rows = new JsonArray();
        var edited = Body(current, patch);
        if (edited == null || Deleted(edited) != false || !Truthy(edited["type"])) return rows;
        var priorPatch = Body(old, patch);
        var winner = Body(current, Str(current["winner"]));
        foreach (var who in Strings(current["order"]))
        {
            if (who == patch) break;
            var a = Body(old, who);
            var b = Body(current, who);
            if (!(Comparable(a, b) && Comparable(b, edited) && Same(a!["type"], b!["type"]) && Same(b["type"], edited["type"])
                  && Deleted(a) == false && Deleted(b) == false)) continue;
            var af = a["fields"]!.AsObject();
            var bf = b["fields"]!.AsObject();
            var ef = edited["fields"]!.AsObject();
            foreach (var path in af.Select(p => p.Key).Where(k => bf.ContainsKey(k) && ef.ContainsKey(k)).Order(StringComparer.Ordinal))
            {
                var (left, right, value) = (af[path], bf[path], ef[path]);
                string outcome;
                if (Same(left, right))
                {
                    if (Same(value, right)) continue;
                    outcome = "independent patch difference";
                }
                else if (Same(value, right)) outcome = "forwards current value";
                else if (Same(value, left)) outcome = "matches earlier value — review";
                else outcome = "different from both — review";

                JsonNode? ReadOf(JsonObject? body) =>
                    Comparable(edited, body) && Same(body!["type"], edited["type"]) && Deleted(body) == false ? body["fields"]![path]?.DeepClone() : null;

                rows.Add(new JsonObject
                {
                    ["plugin"] = label(who), ["path"] = path, ["before"] = left?.DeepClone(), ["after"] = right?.DeepClone(),
                    ["patchBefore"] = ReadOf(priorPatch), ["patchNow"] = value?.DeepClone(), ["observation"] = outcome,
                    ["winningValue"] = ReadOf(winner),
                });
            }
        }
        return rows;
    }

    private static JsonArray Arr(IEnumerable<string?> items) => new(items.Select(i => (JsonNode?)i).ToArray());

    /// <summary>One record in both snapshots (old, new; null where a snapshot does not hold it). before and after are the
    /// snapshots without their records.</summary>
    public static JsonObject? Describe(string key, JsonObject? before, JsonObject? old, JsonObject after, JsonObject? @new, Func<string?, string?> label, JsonObject? decision)
    {
        var patch = Str(after["patch"])!;
        var (prev, curr) = (Known(old), Known(@new));
        var changes = new List<string>();
        var details = new JsonArray();
        var gaps = Strings(old?["gaps"]).Select(s => "Before: " + s).Concat(Strings(@new?["gaps"])).ToList();
        var outside = Overlap(before, old, after, @new);
        var beforeParticipants = Strings(before?["participants"]).ToHashSet(StringComparer.Ordinal);
        var oldOverlap = before != null && prev.Count(beforeParticipants.Contains) > 1;
        if (!prev.Contains(patch) && !curr.Contains(patch) && outside == null && !oldOverlap) return null;
        if (before == null && outside != "same projected values") gaps.Add("There is no earlier snapshot to compare with.");
        if (before != null && old == null && !Absent(before, old, patch)) gaps.Add("The earlier snapshot does not show this.");
        if (before != null && @new == null && !Absent(after, @new, patch)) gaps.Add("The new snapshot does not show this.");
        if (old != null && @new != null && Str(before!["origin"]) == Str(after["origin"]))
        {
            if (Truthy(old["type"]) && Truthy(@new["type"]) && !Same(old["type"], @new["type"])) changes.Add("record type changed");
            else if (!Same(old["formType"], @new["formType"])) changes.Add("saved type label changed");
        }
        if (old != null && @new != null)
        {
            var common = Strings(old["order"]).Intersect(Strings(@new["order"])).ToHashSet();
            if (!Strings(old["order"]).Where(common.Contains).SequenceEqual(Strings(@new["order"]).Where(common.Contains)))
                changes.Add("contributor order changed");
            if (Truthy(old["winner"]) && Truthy(@new["winner"]) && Str(old["winner"]) != Str(@new["winner"])) changes.Add("winner changed");
        }
        foreach (var who in prev.Union(curr).Order(StringComparer.Ordinal))
        {
            var a = Body(old, who);
            var b = Body(@new, who);
            var item = new JsonObject
            {
                ["plugin"] = label(who), ["beforeType"] = a?["type"]?.DeepClone(), ["afterType"] = b?["type"]?.DeepClone(),
                ["deletedBefore"] = a?["deleted"]?.DeepClone(), ["deletedNow"] = b?["deleted"]?.DeepClone(),
            };
            var flags = new List<string>();
            if (!prev.Contains(who) || !curr.Contains(who))
            {
                if (!prev.Contains(who) && Absent(before, old, who)) flags.Add("contribution added");
                else if (!curr.Contains(who) && Absent(after, @new, who)) flags.Add("contribution removed");
                else if (before != null) gaps.Add($"{label(who)} is in only one of the two snapshots. Concord cannot say whether it is really gone.");
            }
            else if (!Comparable(a, b))
                gaps.Add($"{label(who)} cannot be compared: one of the two snapshots does not hold it in the same form.");
            else
            {
                if (!Same(a!["type"], b!["type"])) flags.Add("type changed");
                else if (Difference(a, b) == true)
                {
                    if (a["fields"] is null) flags.Add("serialized text changed");
                    else
                    {
                        item["fields"] = FieldChanges(a, b);
                        if (item["fields"]!.AsArray().Count > 0) flags.Add("projected fields changed");
                    }
                }
                if (Deleted(a) is { } da && Deleted(b) is { } db && da != db) flags.Add(db ? "deleted" : "deletion cleared");
            }
            changes.AddRange(flags.Select(f => $"{label(who)} {f}"));
            item["changes"] = Arr(flags);
            details.Add(item);
        }
        string? winningState = Truthy(@new?["winner"]) && Body(@new, Str(@new!["winner"])) is { } wb && Truthy(wb["deleted"]) ? "deleted" : null;
        if (outside == "new disagreement") changes.Add(outside);
        if (outside is "present now, previous state unknown" or "unassessed" or "patch coverage unknown") gaps.Add(outside);
        if (oldOverlap && outside == null && !curr.Contains(patch) && before != null)
            if (prev.Intersect(beforeParticipants).Except(curr).Any(p => !Absent(after, @new, p)))
                gaps.Add("An earlier clash was not looked at this time.");
        if (@new != null && !Truthy(@new["winner"]) && Str(after["origin"]) != "HappyCRappy") gaps.Add("Current winner unknown.");
        if (@new == null && old != null) gaps.Add("Concord did not see which mod wins now.");
        var dismissed = decision != null && Strings(decision["patchReview"]!["dismissed"]).Contains(key) && gaps.Count == 0
                        && changes.Count == 0 && Same(old, @new) && !Truthy(before!["gaps"]) && !Truthy(after["gaps"]);
        return new JsonObject
        {
            ["formid"] = Str((@new ?? old)!["formid"]), ["typeBefore"] = old?["type"]?.DeepClone(), ["typeNow"] = @new?["type"]?.DeepClone(),
            ["orderBefore"] = Arr(Strings(old?["order"]).Select(label)), ["orderNow"] = Arr(Strings(@new?["order"]).Select(label)),
            ["winnerBefore"] = label(Str(old?["winner"])), ["winnerNow"] = label(Str(@new?["winner"])), ["winningState"] = winningState,
            ["changes"] = Arr(changes), ["gaps"] = Arr(gaps), ["contributors"] = details, ["outsidePatch"] = outside, ["dismissed"] = dismissed,
            ["winnerChanges"] = WinnerChanges(old, @new), ["differingFields"] = DifferingFields(@new, label),
            ["patchFields"] = curr.Contains(patch) ? Forwarding(old, @new!, patch, label) : new JsonArray(),
        };
    }

    /// <summary>The same row kept as text until it is written: thousands of rows as single nodes need over ten times that.</summary>
    private static JsonObject Compact(JsonObject row)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(row));
        return JsonObject.Create(doc.RootElement.Clone())!;
    }

    /// <summary>The snapshot to compare with: the last review's (beforePath its moved copy), else the named one.</summary>
    private static SavedSnapshot? Before(JsonObject after, string? beforePath, string? reviewsPath, out JsonObject? decision, out JsonObject? reviews)
    {
        decision = reviews = null;
        if (reviewsPath != null)
        {
            (var log, reviews) = Read(reviewsPath, "decisions");
            decision = PatchState.LastReview(PatchState.Check(log), after);
            if (decision != null) return PatchState.ReviewedSnapshot(decision, beforePath);
        }
        return beforePath != null ? new SavedSnapshot(beforePath) : null;
    }

    /// <summary>compare: the current observation against the last review's snapshot (or a named earlier one).</summary>
    public static JsonObject Compare(string currentPath, string? beforePath, string? reviewsPath, bool all)
    {
        using var now = new SavedSnapshot(currentPath);
        using var then = Before(now.Head, beforePath, reviewsPath, out var decision, out var reviews);
        var (after, current) = (now.Head, now.Source);
        var (before, source) = (then?.Head, then?.Source);
        if (before != null)
        {
            PatchState.SameProfile(before, after);
            Require(Str(before["patch"]) == Str(after["patch"]), "cannot compare different patches");
        }
        var patch = Str(after["patch"])!;
        var plugins = new JsonObject();
        foreach (var (k, v) in before?["plugins"] as JsonObject ?? []) plugins[k] = v?.DeepClone();
        foreach (var (k, v) in after["plugins"]!.AsObject()) plugins[k] = v?.DeepClone();
        string? Label(string? name) => name == null ? null
            : plugins[name] is JsonObject p ? Str(p["name"]) : throw new TrackRefusal($"the snapshots do not describe the plugin {name}");

        var gaps = Strings(after["gaps"]).ToList();
        if (before != null)
        {
            gaps.AddRange(Strings(before["gaps"]).Select(g => "Before: " + g));
            if (Str(before["origin"]) != Str(after["origin"])) gaps.Add("The two snapshots were made by different tools, so their contents cannot be compared.");
        }
        else gaps.Add("There is no earlier snapshot, so Concord cannot say since when the mods disagree.");
        if (decision == null) gaps.Add("You have not written down yet that you checked this patch.");
        var relevant = new HashSet<string>(StringComparer.Ordinal) { patch };
        foreach (var snap in new[] { before, after })
            if (snap != null)
            {
                relevant.UnionWith(Strings(snap["participants"]));
                relevant.UnionWith(Strings(snap["inherited"]));
            }
        var attention = new List<JsonObject>();
        var quiet = new List<JsonObject>();
        var spatial = new List<string>();
        var counts = new JsonObject();
        foreach (var key in (then?.Keys ?? []).Union(now.Keys).Order(StringComparer.Ordinal))
        {
            var (old, @new) = (then?.Get(key), now.Get(key));
            var item = Describe(key, before, old, after, @new, Label, decision);
            if (item == null) continue;
            relevant.UnionWith(Known(old));
            relevant.UnionWith(Known(@new));
            var category = Str(item["typeNow"]) ?? Str(item["typeBefore"]) ?? "unknown";
            counts[category] = (Int(counts[category]) ?? 0) + 1;
            if (item["changes"]!.AsArray().Count > 0 || item["gaps"]!.AsArray().Count > 0)
            {
                attention.Add(Compact(item));
                if (new[] { Str(item["typeBefore"]), Str(item["typeNow"]) }.Any(t => t != null && WorldTypes.Contains(t))) spatial.Add(Str(item["formid"])!);
            }
            else quiet.Add(all ? item : new JsonObject { ["formid"] = Str(item["formid"]), ["dismissed"] = Bool(item["dismissed"]) });
        }
        attention = attention.OrderBy(i => i["changes"]!.AsArray().Count == 0).ToList();   // stable, like Python's sort
        var files = new JsonArray();
        foreach (var who in relevant.Order(StringComparer.Ordinal))
        {
            var first = before?["plugins"]?[who] as JsonObject;
            var last = after["plugins"]![who] as JsonObject;
            var (x, y) = (Str(first?["sha256"]), Str(last?["sha256"]));
            files.Add(new JsonObject
            {
                ["plugin"] = Label(who), ["before"] = x, ["now"] = y,
                ["changed"] = !string.IsNullOrEmpty(x) && !string.IsNullOrEmpty(y) ? x != y : null,
                ["eventsBefore"] = before?["events"]?[who]?.DeepClone(), ["eventsNow"] = after["events"]?[who]?.DeepClone(),
            });
        }
        var doc = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "patch-comparison" };
        PatchState.Update(doc, PatchState.Identity(after));
        PatchState.Update(doc, new JsonObject
        {
            ["patch"] = Label(patch), ["createdUtc"] = Now(), ["current"] = current, ["before"] = source, ["reviews"] = reviews,
            ["review"] = decision?.DeepClone(), ["savedUtc"] = after["createdUtc"]?.DeepClone(), ["priorSavedUtc"] = before?["createdUtc"]?.DeepClone(),
            ["legacy"] = after["legacy"]?.DeepClone(), ["priorLegacy"] = before?["legacy"]?.DeepClone(),
            ["age"] = after["age"]?.DeepClone(), ["priorAge"] = before?["age"]?.DeepClone(),
            ["files"] = files, ["records"] = new JsonArray(attention.Select(a => (JsonNode?)a).ToArray()), ["countsByType"] = counts,
            ["gaps"] = Arr(gaps), ["unchanged"] = all ? new JsonArray(quiet.Select(q => (JsonNode?)q.DeepClone()).ToArray()) : null,
            ["unchangedCount"] = quiet.Count,
            ["dismissed"] = Arr(quiet.Where(r => Bool(r["dismissed"]) == true).Select(r => Str(r["formid"]))),
            ["inheritedExcluded"] = Arr(Strings(after["inherited"]).Select(Label)),
            ["participants"] = Arr(Strings(after["participants"]).Select(Label)),
            ["skyWright"] = new JsonObject { ["formids"] = Arr(spatial), ["task"] = "Inspect changed cells and nearby placements with different IDs." },
            ["scope"] = "Patch records and shared participant records. Compare like projections only. Missing fields " +
                        "do not establish removal. A matching value does not prove compatibility or intent.",
        });
        return doc;
    }
}
