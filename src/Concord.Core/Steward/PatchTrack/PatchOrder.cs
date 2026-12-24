// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchorder.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Adapts ideas and models from HappyCRappy (https://github.com/Synthesis-Collective/HappyCRappy,
// fe6b18d4b66acb22eb26736cdd58f53fcd03421d) by A Piranha, reused with the author's permission.
// Changes from the original: Python to C#; Python's graphlib cycle check written as a depth-first search (when there
// are several cycles it may name another one of them).

using System.Text.Json.Nodes;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Read-only block advice: named plugin groups saved from the current order (or HappyCRappy's
/// LoadOrderStash.json), then checked against a later order, its header masters and advisory rules. Nothing is moved.</summary>
public static class PatchOrder
{
    private static JsonObject Block(string? name, JsonNode? members, string? after, string? before)
    {
        var list = members as JsonArray;
        Require(name != null && name.Trim().Length > 0 && list != null && list.Count > 0
                && list.Select(m => Plugin(Str(m))).Distinct().Count() == list.Count, "each named group needs distinct plugins");
        foreach (var anchor in new[] { after, before })
            if (anchor != null) Require(!list!.Any(m => Plugin(Str(m)) == Plugin(anchor)), "an anchor belongs outside its group");
        return new JsonObject { ["name"] = name, ["members"] = list!.DeepClone(), ["after"] = after, ["before"] = before };
    }

    /// <summary>stash: named contiguous groups of the current order (each anchored by its neighbours), or HappyCRappy's
    /// LoadOrderStash.json (ModChunks).</summary>
    public static JsonObject Stash(IReadOnlyList<IReadOnlyList<string>> groups, string? file, JsonObject facts, JsonObject source)
    {
        var doc = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "plugin-groups" };
        PatchState.Update(doc, PatchState.Identity(facts));
        doc["createdUtc"] = Now();
        var rows = new JsonArray();
        doc["groups"] = rows;
        if (file != null)
        {
            var (saved, evidence) = Raw(file);
            doc["source"] = evidence;
            doc["legacy"] = PatchState.LegacyHeader(saved);
            Require(saved["ModChunks"] is JsonArray, "expected HappyCRappy ModChunks");
            var i = 0;
            foreach (var g in saved["ModChunks"]!.AsArray())
            {
                i++;
                var group = (JsonObject)g!;
                // VM_LoadOrderBlock can serialize new ModKey() as the literal string "Null".
                var after = Str(group["PlaceAfter"]);
                var before = Str(group["PlaceBefore"]);
                if (group["Mods"] is JsonArray { Count: 0 })
                {
                    if (doc["skippedEmptyGroups"] is not JsonArray skipped) doc["skippedEmptyGroups"] = skipped = [];
                    skipped.Add(i);
                    continue;
                }
                rows.Add(Block(Truthy(group["Name"]) ? Str(group["Name"]) : $"Group {i}", group["Mods"],
                    after == "Null" ? null : after, before == "Null" ? null : before));
            }
        }
        else
        {
            doc["facts"] = source.DeepClone();
            doc["profileWarnings"] = facts["warnings"]!.DeepClone();
            var order = PatchState.Active(facts).Keys.ToList();
            var names = facts["activePlugins"]!.AsArray().Select(p => Str(p!["name"])!).ToList();
            foreach (var g in groups)
            {
                var (name, selected) = (g[0], g.Skip(1).ToList());
                Require(selected.Count > 0 && selected.All(n => order.Contains(Plugin(n))), "name a group and its active members");
                var indices = selected.Select(n => order.IndexOf(Plugin(n))).Order().ToList();
                var (start, end) = (indices[0], indices[^1]);
                Require(indices.SequenceEqual(Enumerable.Range(start, end - start + 1)), "capture contiguous groups separately");
                rows.Add(Block(name, new JsonArray(names[start..(end + 1)].Select(n => (JsonNode?)n).ToArray()),
                    start > 0 ? names[start - 1] : null, end + 1 < order.Count ? names[end + 1] : null));
            }
        }
        Require(rows.Count > 0, "no nonempty plugin groups supplied");
        return doc;
    }

    private sealed record Edge(string A, string B, string Basis);

    private static (List<Edge> Edges, JsonArray Sources, List<string> Gaps) Constraints(OrderedDictionary<string, JsonObject> active, IReadOnlyList<string> paths)
    {
        var edges = new List<Edge>();
        var sources = new JsonArray();
        var gaps = new List<string>();
        foreach (var (key, p) in active)
        {
            if (p["masters"] is null) gaps.Add($"{Str(p["name"])} could not be read, so Concord does not know which mods it needs.");
            foreach (var m in p["masters"] as JsonArray ?? [])
            {
                var master = Str(m)!;
                if (!active.ContainsKey(Plugin(master))) gaps.Add($"{Str(p["name"])} needs {master}, which is not switched on in your list.");
                else edges.Add(new Edge(Plugin(master), key, "header master"));
            }
        }
        foreach (var path in paths)
        {
            var (doc, source) = Raw(path);
            Require(Int(doc["schemaVersion"]) == 1 && doc["rules"] is JsonArray && !Truthy(doc["fixed"]),
                "use schema-1 advisory plugin rules without fixed entries");
            sources.Add(source);
            foreach (var r in doc["rules"]!.AsArray())
            {
                Require(Str(r!["hardness"]) == "advice" && Text(r["reason"]), "expected an advisory rule");
                var (a, b) = (Plugin(Str(r["before"])), Plugin(Str(r["after"])));
                if (active.ContainsKey(a) && active.ContainsKey(b)) edges.Add(new Edge(a, b, "advice: " + Str(r["reason"])));
                else gaps.Add($"The advice to load {a} before {b} does not count: one of the two is not switched on.");
            }
        }
        return (edges, sources, gaps);
    }

    /// <summary>One cycle of the "a before b" graph as its nodes (the first repeated at the end), or empty.</summary>
    private static List<string> FindCycle(List<Edge> edges)
    {
        var next = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var e in edges)
        {
            if (!next.TryGetValue(e.A, out var l)) next[e.A] = l = [];
            l.Add(e.B);
        }
        var state = new Dictionary<string, int>(StringComparer.Ordinal);   // 1 on the path, 2 done
        var path = new List<string>();
        List<string>? found = null;
        bool Visit(string n)
        {
            state[n] = 1;
            path.Add(n);
            foreach (var m in next.GetValueOrDefault(n) ?? [])
            {
                if (state.GetValueOrDefault(m) == 1)
                {
                    found = path[path.IndexOf(m)..];
                    found.Add(m);
                    return true;
                }
                if (state.GetValueOrDefault(m) == 0 && Visit(m)) return true;
            }
            path.RemoveAt(path.Count - 1);
            state[n] = 2;
            return false;
        }
        foreach (var n in next.Keys.ToList())
            if (state.GetValueOrDefault(n) == 0 && Visit(n)) break;
        return found ?? [];
    }

    /// <summary>order: each saved group against the current active order, header masters and advisory rules; where
    /// one block alone would fit. Changes nothing.</summary>
    public static JsonObject Order(IReadOnlyList<string> stashes, IReadOnlyList<string> rules, JsonObject facts, JsonObject source)
    {
        var active = PatchState.Active(facts);
        var keys = active.Keys.ToList();
        var positions = keys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i, StringComparer.Ordinal);
        var (edges, ruleSources, gaps) = Constraints(active, rules);
        var sources = new JsonArray();
        var rows = new List<JsonObject>();
        var owners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var path in stashes)
        {
            var (doc, evidence) = Read(path, "plugin-groups");
            PatchState.SameProfile(facts, doc);
            sources.Add(evidence.DeepClone());
            foreach (var gn in doc["groups"]!.AsArray())
            {
                var g = (JsonObject)gn!;
                var saved = Block(Str(g["name"]), g["members"], Str(g["after"]), Str(g["before"]));
                var memberNames = g["members"]!.AsArray().Select(m => Str(m)!).ToList();
                var members = memberNames.Select(Plugin).ToList();
                foreach (var k in members)
                {
                    if (!owners.TryGetValue(k, out var l)) owners[k] = l = [];
                    l.Add(Str(g["name"])!);
                }
                var left = Str(g["after"]) is { Length: > 0 } la ? Plugin(la) : null;
                var right = Str(g["before"]) is { Length: > 0 } rb ? Plugin(rb) : null;
                var missing = memberNames.Where(n => !active.ContainsKey(Plugin(n))).ToList();
                var lost = new[] { Str(g["after"]), Str(g["before"]) }.Where(n => !string.IsNullOrEmpty(n) && !active.ContainsKey(Plugin(n))).Select(n => n!).ToList();
                var present = members.Where(active.ContainsKey).OrderBy(k => positions[k]).ToList();
                var issues = new JsonArray();
                if (missing.Count > 0) issues.Add("Members missing from active facts. Installation and activation remain unknown.");
                if (lost.Count > 0) issues.Add("Lost anchor. The old position is uncertain even if one neighbor remains.");
                if (left != null && right != null && active.ContainsKey(left) && active.ContainsKey(right) && positions[left] >= positions[right])
                    issues.Add("Anchors are reversed or coincide.");
                if (left == null && right == null) issues.Add("No anchors. Only the internal order was saved.");
                bool? moved;
                if (present.Count > 0)
                {
                    var (lo, hi) = (positions[present[0]], positions[present[^1]]);
                    if (hi - lo + 1 != present.Count) issues.Add("The group is split.");
                    if (!present.SequenceEqual(members.Where(active.ContainsKey))) issues.Add("Internal order changed.");
                    moved = left != null && active.ContainsKey(left) && positions[left] + 1 != lo
                            || right != null && active.ContainsKey(right) && positions[right] - 1 != hi;
                }
                else moved = null;
                var chain = new[] { left }.Concat(members).Append(right).Where(k => k != null && active.ContainsKey(k)).Select(k => k!).ToList();
                if (missing.Count == 0 && lost.Count == 0)
                    edges.AddRange(chain.Zip(chain.Skip(1)).Select(p => new Edge(p.First, p.Second, "group: " + Str(g["name"]))));
                var row = (JsonObject)saved.DeepClone();
                PatchState.Update(row, new JsonObject
                {
                    ["source"] = evidence.DeepClone(), ["missing"] = new JsonArray(missing.Select(m => (JsonNode?)m).ToArray()),
                    ["lostAnchors"] = new JsonArray(lost.Select(m => (JsonNode?)m).ToArray()), ["moved"] = moved,
                    ["currentMembers"] = new JsonArray(present.Select(k => (JsonNode?)Str(active[k]["name"])).ToArray()), ["issues"] = issues,
                });
                rows.Add(row);
            }
        }
        Require(rows.Count > 0, "no groups to review");
        var cycle = FindCycle(edges);

        JsonArray Violations(Dictionary<string, int> index, HashSet<string>? relevant = null) => new(edges
            .Where(e => index[e.A] >= index[e.B] && (relevant == null || relevant.Contains(e.A) || relevant.Contains(e.B)))
            .Select(e => (JsonNode?)new JsonObject { ["before"] = Str(active[e.A]["name"]), ["after"] = Str(active[e.B]["name"]), ["basis"] = e.Basis }).ToArray());

        if (Bool(facts["complete"]) != true)
        {
            var warnings = facts["warnings"]!.AsArray().Select(w => Str(w)!).ToList();
            gaps.AddRange(warnings.Count > 0 ? warnings : ["Profile coverage is incomplete."]);
        }
        foreach (var row in rows)
        {
            var members = row["members"]!.AsArray().Select(m => Plugin(Str(m))).ToList();
            var issues = row["issues"]!.AsArray();
            foreach (var name in members)
                if (owners[name].Count > 1) issues.Add($"Overlapping groups for {name}: {string.Join(", ", owners[name])}.");
            if (cycle.Count > 0 && members.Intersect(cycle).Any()) issues.Add("Ordering constraints form a cycle.");
            row["fits"] = null;
            if (row["missing"]!.AsArray().Count > 0 || row["lostAnchors"]!.AsArray().Count > 0 || !(Truthy(row["before"]) || Truthy(row["after"]))) continue;
            // Simulate a single block in memory, then check the effect on dependents as well as its own masters.
            var rest = keys.Where(n => !members.Contains(n)).ToList();
            var at = Truthy(row["before"]) ? rest.IndexOf(Plugin(Str(row["before"]))) : rest.IndexOf(Plugin(Str(row["after"]))) + 1;
            var candidate = rest.Take(at).Concat(members).Concat(rest.Skip(at)).ToList();
            var conflicts = Violations(candidate.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i, StringComparer.Ordinal), members.ToHashSet());
            row["conflicts"] = conflicts;
            if (conflicts.Count > 0) issues.Add("The saved placement conflicts with a master, group or advisory rule.");
            if (conflicts.Count > 0 || members.Any(n => owners[n].Count > 1) || members.Intersect(cycle).Any()) row["fits"] = false;
            else if (gaps.Count == 0 && cycle.Count == 0)
            {
                row["fits"] = true;
                row["placement"] = Truthy(row["before"]) ? "before " + Str(row["before"]) : "after " + Str(row["after"]);
            }
        }
        var outDoc = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "plugin-order-review" };
        PatchState.Update(outDoc, PatchState.Identity(facts));
        PatchState.Update(outDoc, new JsonObject
        {
            ["facts"] = source, ["groups"] = new JsonArray(rows.Select(r => (JsonNode?)r).ToArray()), ["stashes"] = sources, ["advice"] = ruleSources,
            ["gaps"] = new JsonArray(gaps.Select(x => (JsonNode?)x).ToArray()), ["cycle"] = new JsonArray(cycle.Select(c => (JsonNode?)c).ToArray()),
            ["currentViolations"] = Violations(positions),
            ["scope"] = "One block at a time, active plugin order only. Advice is conditional on its original reading. " +
                        "No files, activation, folder priorities or plugin order were changed.",
        });
        return outDoc;
    }
}
