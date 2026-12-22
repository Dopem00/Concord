// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchreview.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; Concord's own record reader comes first: `local` compares the plugins
// record by record with Concord's PluginDiff and writes the same artifact shape (tool concord_plugindiff), and
// `housecarl` runs SkySteward's prepared housecarl_records calls itself through Concord's HouseCarlClient.RecordsToFile (no AI
// needed); collect takes houseCARL's artifact where there is one, else Concord's, and keeps each reader's epoch apart.
// A requested download is named, never made (Baseline.cs).

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using static Concord.Core.Steward.PatchAge.Age;

namespace Concord.Core.Steward.PatchAge;

/// <summary>One patch -> master comparison prepared, run and joined by plugin-qualified FormID. Prepare writes plan.json
/// (the comparison files staged outside MO2, the four record comparisons patch/current, patch/old, current/old,
/// old/current). Local runs them with Concord's own reader; houseCARL runs them field by field when it is there; collect
/// joins whatever artifacts exist into patch-deltas. The plan alone means unassessed.</summary>
public static partial class PatchReview
{
    public const string LocalTool = "concord_plugindiff";
    public const string HouseCarlTool = "housecarl_records";

    public sealed class PrepareOptions
    {
        public string? Age { get; init; }
        /// <summary>A local comparison with no catalogue: --facts + --archive + --basis.</summary>
        public string? Facts { get; init; }
        public string? Basis { get; init; }
        public required string Patch { get; init; }
        public required string Master { get; init; }
        public required string Out { get; init; }
        public string? Archive { get; init; }
        /// <summary>No retained archive: name the exact file to download (never downloaded here).</summary>
        public bool Download { get; init; }
        public string? Member { get; init; }
        public string? ProposedArchive { get; init; }
        public string? ProposedMember { get; init; }
        public IInstallHistory? History { get; init; }
        /// <summary>Opens the ledger the age report names (its evidence root) when --history is not given again.</summary>
        public Func<string, IInstallHistory>? OpenHistory { get; init; }
    }

    static (JsonObject Doc, JsonObject Source) Read(string path, string kind)
    {
        var (data, source) = ReadFile(path);
        var doc = Parse(data, path) as JsonObject;
        Require(doc != null && Int(doc["schemaVersion"]) == 1 && Str(doc["kind"]) == kind, $"expected a schema-1 {kind} document");
        return (doc!, source);
    }

    static JsonObject Current(JsonObject source)
    {
        var (facts, now) = PatchAge.ReadFacts(Str(source["path"])!);
        Require(Str(now["sha256"]) == Str(source["sha256"]), "the profile facts changed");
        return facts;
    }

    internal static JsonObject DeltaCalls(string directory, string patch, string master, string? active, string? old)
    {
        var calls = new JsonObject();
        void Add(string key, string scope, string left, string right) => calls[key] = new JsonObject
        {
            ["plugins"] = new JsonObject { ["names"] = Strings([scope]) }, ["source"] = left, ["versus"] = right,
            ["project"] = new JsonObject { ["form"] = "delta" }, ["format"] = "json", ["to_file"] = Path.Combine(directory, key + ".jsonl"),
        };
        if (active != null) Add("patchCurrent", patch, patch, active);
        if (old != null)
        {
            Add("patchOld", patch, patch, old);
            if (active != null)
            {
                // Scope follows the subject, including when two copies have the same filename.
                Add("currentOld", master, active, old);
                Add("oldCurrent", master, old, active);
            }
        }
        return calls;
    }

    static void EvidenceFolder(string output, JsonObject facts)
    {
        var protectedDirs = new List<string> { Str(facts["instance"])! };
        protectedDirs.AddRange((facts["directories"] as JsonArray ?? []).Select(d => Str(d?["path"])).OfType<string>());
        protectedDirs.AddRange((facts["mods"] as JsonArray ?? []).Select(m => Str(m?["path"])).OfType<string>()
            .Select(p => Path.GetDirectoryName(Path.GetFullPath(p))!));
        Require(!Directory.Exists(output) && !File.Exists(output) && !protectedDirs.Any(p => Within(output, p)),
            "choose a new evidence directory outside MO2, the game data and the mods directory");
        Directory.CreateDirectory(output);
    }

    /// <summary>prepare: writes OUT\plan.json (schema 1, kind patch-review). Returns the lines to print.</summary>
    public static List<string> Prepare(PrepareOptions args)
    {
        JsonObject age, facts;
        JsonObject? source;
        if (args.Facts != null)
        {
            Require(args.Archive != null && !string.IsNullOrWhiteSpace(args.Basis) && args.ProposedArchive == null,
                "a local comparison needs --archive and --basis without a proposal");
            (facts, var factSource) = PatchAge.ReadFacts(args.Facts);
            var all = ((JsonArray)facts["activePlugins"]!).OfType<JsonObject>().ToList();
            var activeByKey = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in all) activeByKey.TryAdd(Str(p["name"])!, p);
            Require(activeByKey.Count == all.Count, "active plugin names are ambiguous");
            Require(activeByKey.ContainsKey(args.Patch) && activeByKey.ContainsKey(args.Master), "name an active patch and master for the local comparison");
            var (left, right) = (activeByKey[args.Patch], activeByKey[args.Master]);
            var pair = new JsonObject
            {
                ["patch"] = Str(left["name"]), ["master"] = Str(right["name"]), ["chronology"] = "unknown",
                ["baseline"] = new JsonObject
                {
                    ["basis"] = "local-archive", ["evidence"] = args.Basis, ["release"] = new JsonObject { ["plugin"] = Str(right["name"]) },
                },
            };
            age = new JsonObject
            {
                ["facts"] = factSource, ["comparisons"] = new JsonArray(pair),
                ["plugins"] = new JsonObject { [Str(left["name"])!] = left.DeepClone(), [Str(right["name"])!] = right.DeepClone() },
            };
            source = null;
        }
        else
        {
            Require(args.Basis == null, "use --basis with --facts or supply the target to the age check");
            Require(args.Age != null, "prepare needs --age or --facts");
            (age, source) = Read(args.Age!, "patch-age");
            facts = Current((JsonObject)age["facts"]!);
        }
        var pairs = (age["comparisons"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(c => string.Equals(Str(c["patch"]), args.Patch, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(Str(c["master"]), args.Master, StringComparison.OrdinalIgnoreCase)).ToList();
        Require(pairs.Count == 1, "name one declared pair from the age report");
        var check = pairs[0];
        var (patch, master) = (Str(check["patch"])!, Str(check["master"])!);
        var active = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var p in ((JsonArray)facts["activePlugins"]!).OfType<JsonObject>()) active.TryAdd(Str(p["name"])!, p);
        Require(active.TryGetValue(patch, out var ap) && active.ContainsKey(master) && ap["masters"] is JsonArray { Count: > 0 } am
                && am.Any(m => string.Equals(Str(m), master, StringComparison.OrdinalIgnoreCase)),
            "this dependency is not active in the supplied facts");
        var agePlugins = (JsonObject)age["plugins"]!;
        foreach (var name in new[] { patch, master })
        {
            var p = active[name];
            Require(Text(p["path"]) && Text(p["sha256"]) && Str(p["sha256"]) == Str(agePlugins[name]?["sha256"])
                    && string.Equals(Path.GetFileName(Str(p["path"])), name, StringComparison.OrdinalIgnoreCase) && !name.StartsWith('@'),
                "the active file cannot be matched to the report");
        }
        var output = Path.GetFullPath(args.Out);
        var proposed = Bool(agePlugins[master]?["proposed"]) == true;
        Require((args.ProposedArchive != null) == proposed, "supply --proposed-archive exactly for a proposed update");
        var choice = check["baseline"] as JsonObject ?? new JsonObject();
        var release = Bool(choice["sameFile"]) == true ? null : choice["release"] as JsonObject;
        Require((args.Archive == null && args.Member == null) || release != null, "there is no unique comparison release to obtain");
        Require(!proposed || agePlugins[master]?["release"] is JsonObject, "the proposed file identity is unavailable");
        EvidenceFolder(output, facts);
        var staged = new JsonObject();
        var gaps = new List<string>();
        string? target = master;
        if (proposed)
        {
            var stagedProposed = Baseline.Stage(Path.Combine(output, "proposed"), master, (JsonObject)agePlugins[master]!["release"]!,
                archive: args.ProposedArchive, member: args.ProposedMember);
            staged["proposed"] = stagedProposed;
            target = Str(stagedProposed["path"]);
        }
        var installed = agePlugins[master]?["installed"]?["release"] as JsonObject;
        if (release != null && installed != null && args.Archive == null && args.Member == null
            && Int(release["modId"]) == Int(installed["modId"]) && Int(release["fileId"]) == Int(installed["fileId"]))
        {
            // The proposed file is off-order. The active master can supply the older side without a download.
            staged["baseline"] = new JsonObject
            {
                ["method"] = "installed", ["modId"] = Int(installed["modId"]), ["fileId"] = Int(installed["fileId"]),
                ["path"] = Str(active[master]["path"]), ["sha256"] = Str(active[master]["sha256"]),
            };
        }
        else if (release != null)
        {
            var history = args.History;
            if (history == null && age["history"] is JsonObject recorded && args.OpenHistory != null
                && (Str(recorded["root"]) ?? Str(recorded["path"])) is { } where)
                history = args.OpenHistory(where);
            staged["baseline"] = Baseline.Stage(Path.Combine(output, "baseline"), master, release, archive: args.Archive, member: args.Member,
                history: history, historyEvidence: age["history"] as JsonObject, request: args.Download);
        }
        else if (Bool(choice["sameFile"]) != true)
            gaps.Add(Str(choice["gap"]) ?? "No historical release was selected.");
        foreach (var (role, s) in staged)
            if (Str(s?["gap"]) is { } g) gaps.Add($"{role}: {g}");
        var comparison = staged["baseline"] as JsonObject;
        var old = Str(comparison?["method"]) == "installed" ? master : Str(comparison?["path"]);
        var calls = DeltaCalls(output, patch, master, target, old);
        JsonObject? fallback = null;
        if (old != null && target != null)
            // Some servers accept a path for an explicit FormID list but refuse a whole scan over it.
            fallback = new JsonObject
            {
                ["formids"] = Strings(["@" + Str(calls["patchCurrent"]!["to_file"])]), ["source"] = target, ["versus"] = old,
                ["project"] = new JsonObject { ["form"] = "delta" }, ["format"] = "json", ["to_file"] = Path.Combine(output, "targeted.jsonl"),
            };
        var plan = new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "patch-review", ["age"] = source, ["facts"] = age["facts"]!.DeepClone(),
            ["instance"] = Str(facts["instance"]), ["profile"] = Str(facts["profile"]), ["pair"] = check.DeepClone(), ["staged"] = staged,
            ["gaps"] = Strings(gaps), ["status"] = "unassessed", ["housecarl_records"] = calls, ["targetedFallback"] = fallback,
            ["liveTree"] = new JsonObject
            {
                ["plugins"] = new JsonObject { ["names"] = Strings([patch]) }, ["project"] = new JsonObject { ["form"] = "tree" }, ["format"] = "json",
            },
            ["liveCheck"] = new JsonObject { ["plugins"] = Strings([patch]), ["findings"] = Strings(["errors"]), ["format"] = "json" },
            ["skyWright"] = "Offer spatial inspection for world or cell edits, including disjoint FormIDs.",
        };
        WriteNew(Path.Combine(output, "plan.json"), plan);
        var lines = new List<string>(gaps)
        {
            $"Prepared {calls.Count} delta calls in {Path.Combine(output, "plan.json")}. No reader has run: " +
            "concord patches review local (Concord's own record comparison), then housecarl (field by field), then collect.",
        };
        return lines;
    }

    static string FormKey(string value)
    {
        var key = value.ToLowerInvariant();
        Require(Regex.IsMatch(key, @"^[0-9a-f]{6}:[^:/\\\r\n]+\.(esp|esm|esl)$"), $"invalid plugin-qualified FormID '{value}'");
        return key;
    }

    /// <summary>Check the transport, scope and record identities of one artifact (houseCARL's or Concord's).</summary>
    static (JsonObject Evidence, Dictionary<string, JsonObject> Rows, bool Complete) Scan(JsonObject call, JsonObject expected, bool partial = false)
    {
        var path = Str(call["to_file"])!;
        var (raw, evidence) = ReadFile(path);
        var lines = Encoding.UTF8.GetString(raw).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        var name = Path.GetFileName(path);
        Require(lines.Count > 0, $"{name} is empty");
        var manifest = Parse(Encoding.UTF8.GetBytes(lines[0]), path) as JsonObject;
        Require(manifest != null && manifest["query"] is JsonObject, $"{name} has no manifest");
        var query = (JsonObject)manifest!["query"]!;
        if (expected["plugins"] != null && Str(call["source"]) is { } src && Path.IsPathFullyQualified(src))
        {
            var sources = new[] { Str(expected["plugins"]), src }.Select(v => $"{v} (out-of-load-order)").ToHashSet(StringComparer.Ordinal);
            Require(Str(query["source"]) is { } qs && sources.Contains(qs), $"{name} has an unexpected off-order source");
            expected["source"] = Str(query["source"]);
        }
        var tool = Str(manifest["tool"]);
        var artifactOk = tool == HouseCarlTool ? Int(manifest["housecarl_artifact"]) == 1 : tool == LocalTool && Int(manifest["concord_artifact"]) == 1;
        var complete = Int(manifest["row_count"]) == Int(manifest["total"]) && Bool(manifest["truncated"]) != true
                       && Bool(manifest["capped"]) != true && (manifest["complete"] is null || Bool(manifest["complete"]) == true)
                       && (Int(manifest["offset"]) ?? 0) == 0 && Bool(manifest["has_more"]) != true;
        Require(artifactOk && Str(manifest["identity"]) == "formid" && Text(manifest["epoch"]) && Bool(manifest["order_degraded"]) != true
                && Int(manifest["row_count"]) is { } rc && Int(manifest["total"]) is { } total
                && lines.Count - 1 == rc && rc <= total && (complete || partial) && JsonNode.DeepEquals(query, expected),
            $"{name} has the wrong query, incomplete coverage or a degraded order");
        evidence["manifest"] = manifest.DeepClone();
        var rows = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            var row = Parse(Encoding.UTF8.GetBytes(line), path) as JsonObject;
            Require(row != null && Str(row["formid"]) != null, $"{name} has a row with no FormID");
            var key = FormKey(Str(row!["formid"])!);
            Require(!rows.ContainsKey(key), $"{name} has a repeated FormID");
            rows[key] = row;
        }
        return (evidence, rows, complete);
    }

    /// <summary>Read one whole delta, including refusals. Never parse its prose or field strings.</summary>
    static (JsonObject Evidence, Dictionary<string, JsonObject> Rows) Artifact(JsonObject call)
    {
        var name = Path.GetFileName(Str(call["to_file"]));
        var expected = new JsonObject { ["form"] = "delta", ["source"] = Str(call["source"]), ["versus"] = Str(call["versus"]) };
        if (call["formids"] is JsonArray ids) expected["formids"] = Str(ids[0]);
        else expected["plugins"] = Str(call["plugins"]!["names"]![0]);
        var (evidence, rows, _) = Scan(call, expected);
        foreach (var row in rows.Values)
        {
            if (row["error"] != null) continue;
            foreach (var (pole, want) in new[] { ("subject", Str(call["source"])!), ("reference", Str(call["versus"])!) })
            {
                var got = Str(row[pole]?["plugin"]) ?? "";
                var full = Path.IsPathFullyQualified(want);
                Require((got == want || (full && SamePath(got, want)) || got.Equals(Path.GetFileName(want), StringComparison.OrdinalIgnoreCase))
                        && Bool(row[pole]?["in_order"]) == !full, $"{name} compares the wrong files");
            }
            Require(row["deltas"] is JsonArray d && d.All(x => Str(x) != null) && Int(row["delta_count"]) == d.Count
                    && Int(row["no_verdict_count"]) is { } nv && nv >= 0 && nv <= d.Count, $"{name} has incomplete delta rows");
        }
        return (evidence, rows);
    }

    static string Relation(JsonObject? row)
    {
        if (row == null || row["error"] != null || Bool(row["complete"]) != true || (Int(row["no_verdict_count"]) ?? 0) != 0
            || Bool(row["nothing_compared"]) == true || Bool(row["deltas_truncated"]) == true || (Int(row["unresolved_string_count"]) ?? 0) != 0)
            return "unassessed";
        return Int(row["delta_count"]) > 0 ? "different" : "same";
    }

    internal static (JsonObject? Changes, JsonArray? Attention) Triage(Dictionary<string, Dictionary<string, JsonObject>> data)
    {
        Dictionary<string, JsonObject> Get(string k) => data.TryGetValue(k, out var v) ? v : [];
        var pc = Get("patchCurrent");
        var po = Get("patchOld");
        var newer = data.ContainsKey("currentOld") ? Get("currentOld") : Get("targeted");
        var older = Get("oldCurrent");
        var patch = pc.Keys.Union(po.Keys).ToHashSet(StringComparer.Ordinal);
        var patchKnown = data.ContainsKey("patchCurrent") || data.ContainsKey("patchOld");
        var both = data.ContainsKey("currentOld") && data.ContainsKey("oldCurrent");
        JsonObject? changes = null;
        if (data.ContainsKey("currentOld") || data.ContainsKey("oldCurrent") || data.ContainsKey("targeted"))
        {
            // A path-based reverse scan is unavailable on some servers. Keep successful forward comparisons.
            var groups = new Dictionary<string, JsonArray?>
            {
                ["currentOnly"] = both ? [] : null, ["oldOnly"] = both ? [] : null, ["changed"] = [], ["unassessed"] = [],
            };
            foreach (var fid in newer.Keys.Union(older.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                string group;
                if (both && !newer.ContainsKey(fid)) group = "oldOnly";
                else if (both && !older.ContainsKey(fid)) group = "currentOnly";
                else
                {
                    var values = new[] { newer, older }.Where(x => x.ContainsKey(fid)).Select(x => Relation(x[fid])).ToHashSet();
                    if (values.SetEquals(["same"])) continue;
                    group = values.SetEquals(["different"]) ? "changed" : "unassessed";
                }
                var row = newer.GetValueOrDefault(fid) ?? older[fid];
                groups[group]!.Add(new JsonObject
                {
                    ["formid"] = Str(row["formid"]), ["type"] = Str(row["type"]), ["touchedByPatch"] = patchKnown ? patch.Contains(fid) : null,
                });
            }
            changes = new JsonObject(groups.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
        }
        var attention = new JsonArray();
        foreach (var fid in patch.OrderBy(k => k, StringComparer.Ordinal))
        {
            var a = Relation(pc.GetValueOrDefault(fid));
            var b = Relation(po.GetValueOrDefault(fid));
            var c = Relation(newer.GetValueOrDefault(fid) ?? older.GetValueOrDefault(fid));
            string label;
            if (both && newer.ContainsKey(fid) && !older.ContainsKey(fid)) label = "current-only record";
            else if (both && older.ContainsKey(fid) && !newer.ContainsKey(fid)) label = "old-only record";
            else if (c == "different" && a == "different" && b == "same") label = "patch matches older master";
            else if (a == "same") label = "patch matches current master";
            else if (a == "different") label = "inspect differing override";
            else label = "unassessed";
            var row = pc.GetValueOrDefault(fid) ?? po[fid];
            // Carry the readers' actual field lines alongside each shared record without interpreting them.
            var details = new JsonObject();
            foreach (var (role, rows) in data)
                if (rows.TryGetValue(fid, out var r)) details[role] = r["deltas"]?.DeepClone();
            attention.Add(new JsonObject
            {
                ["formid"] = Str(row["formid"]), ["type"] = Str(row["type"]) ?? Str(po.GetValueOrDefault(fid)?["type"]),
                ["observation"] = label, ["patchCurrent"] = a, ["patchOld"] = b, ["currentOld"] = c, ["fieldDeltas"] = details,
            });
        }
        return (changes, patchKnown ? attention : null);
    }

    /// <summary>The local artifact beside a call's houseCARL artifact: KEY.concord.jsonl.</summary>
    public static string LocalFile(JsonObject call) => Path.ChangeExtension(Str(call["to_file"])!, null) + ".concord.jsonl";

    /// <summary>collect: joins the artifacts into OUT (schema 1, kind patch-deltas). Per comparison it takes houseCARL's
    /// artifact when there is one (field by field), else Concord's own (record by record).</summary>
    public static List<string> Collect(string planPath, string output)
    {
        Require(!File.Exists(output) && !Directory.Exists(output) && Path.GetExtension(output).Equals(".json", StringComparison.OrdinalIgnoreCase),
            "--out must name a new JSON file");
        var (plan, source) = Read(planPath, "patch-review");
        if (plan["age"] is JsonObject ageRef)
        {
            var (_, ageNow) = Read(Str(ageRef["path"])!, "patch-age");
            Require(Str(ageNow["sha256"]) == Str(ageRef["sha256"]), "the age report changed");
        }
        Current((JsonObject)plan["facts"]!);
        foreach (var (_, staged) in (JsonObject)plan["staged"]!)
            if (Str(staged?["path"]) is { } sp)
                Require(File.Exists(sp) && FileDigest(sp) == Str(staged!["sha256"]), "a staged plugin changed outside the load order");
        var data = new Dictionary<string, Dictionary<string, JsonObject>>(StringComparer.Ordinal);
        var sources = new JsonObject();
        var gaps = ((JsonArray)plan["gaps"]!).Select(g => Str(g)!).ToList();
        var epochs = new Dictionary<string, string>(StringComparer.Ordinal);
        var calls = new List<(string Key, JsonObject Call)>();
        foreach (var (k, v) in (JsonObject)plan["housecarl_records"]!) calls.Add((k, (JsonObject)v!));
        var fallback = plan["targetedFallback"] as JsonObject;
        var currentOld = calls.FirstOrDefault(c => c.Key == "currentOld").Call;
        if (fallback != null && File.Exists(Str(fallback["to_file"])) && currentOld != null
            && !File.Exists(Str(currentOld["to_file"])) && !File.Exists(LocalFile(currentOld)))
        {
            calls.Add(("targeted", fallback));
            gaps.Add("The fallback covers only patch FormIDs that houseCARL compared against the current master.");
        }
        foreach (var (key, call) in calls)
        {
            var use = call;
            if (!File.Exists(Str(call["to_file"])))
            {
                if (key != "targeted" && File.Exists(LocalFile(call))) use = With(call, ("to_file", LocalFile(call)));
                else
                {
                    gaps.Add($"Missing artifact {Path.GetFileName(Str(call["to_file"]))} (houseCARL) and {Path.GetFileName(LocalFile(call))} (Concord).");
                    continue;
                }
            }
            var (evidence, rows) = Artifact(use);
            var manifest = (JsonObject)evidence["manifest"]!;
            var tool = Str(manifest["tool"])!;
            var stamp = Str(manifest["epoch"])!;
            Require(!epochs.TryGetValue(tool, out var seen) || seen == stamp,
                tool == HouseCarlTool ? "houseCARL artifacts describe different load orders" : "Concord's artifacts describe different files");
            epochs[tool] = stamp;
            evidence["reader"] = tool == HouseCarlTool ? "houseCARL" : "Concord";
            data[key] = rows;
            sources[key] = evidence;
            var unresolved = rows.Values.Where(r => Relation(r) == "unassessed").Select(r => Str(r["formid"])).ToList();
            if (unresolved.Count > 0)
            {
                evidence["unassessed"] = Strings(unresolved!);
                gaps.Add($"{key} has {unresolved.Count} one-sided, incomplete or unreadable comparisons. See its rows.");
            }
        }
        Require(data.Count > 0, "no record comparison was supplied: run concord patches review local or housecarl first");
        if (data.TryGetValue("targeted", out var targeted))
            Require(data.TryGetValue("patchCurrent", out var pcRows)
                    && targeted.Keys.ToHashSet().SetEquals(pcRows.Where(kv => kv.Value["error"] == null).Select(kv => kv.Key)),
                "the targeted comparison does not match the usable patch rows");
        if (data.TryGetValue("patchOld", out var poRows) && data.TryGetValue("patchCurrent", out var pcAll))
            Require(poRows.Keys.ToHashSet().SetEquals(pcAll.Keys), "the two patch selections disagree");
        if (epochs.Count > 1) gaps.Add("Some comparisons are houseCARL's (field by field) and some Concord's (record by record); see artifacts.");
        var (changes, attention) = Triage(data);
        WriteNew(output, new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "patch-deltas", ["plan"] = source, ["epoch"] = epochs.GetValueOrDefault(HouseCarlTool) ?? epochs.Values.FirstOrDefault(),
            ["artifacts"] = sources, ["gaps"] = Strings(gaps), ["masterChanges"] = changes, ["patchRecords"] = attention,
            ["meaning"] = "Record comparisons only. Inspect field deltas, references and live winners before judging compatibility. " +
                          "SkyWright and runtime checks remain separate.",
        });
        return [$"Wrote {output} with {gaps.Count} coverage notes."];
    }
}
