// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchcapture.py (with patchage.folder_history and records.installation_projection, which it calls) at
// commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Adapts ideas and models from HappyCRappy (https://github.com/Synthesis-Collective/HappyCRappy,
// fe6b18d4b66acb22eb26736cdd58f53fcd03421d) by A Piranha, reused with the author's permission.
// Changes from the original: Python to C#. Body reads ask houseCARL for project.depth=4 and the projection reads
// houseCARL 2.2.3's fixed notes: "(absent)", "(null link)" and list/dict counts are values, struct headers are
// structure, only a depth cut, a "…" row or another note is an unread value; storage-only header fields (VersionControl,
// Version2, FormVersion, IsCompressed and the compression bit of the flag fields) are left out. This is representation
// "houseCARL/everything/2"; SkySteward's "/1" snapshots stay readable and are never compared as equal to it. The installation
// history is checked by its projection only (Concord Capture's reader checks its full shape).

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Steward.Catalog;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Scoped houseCARL reads for a tracked patch: the plan's first request, every later request recomputed from
/// the plan and the checked spills, and the observation (patch-snapshot) they add up to.</summary>
public static class PatchCapture
{
    /// <summary>The body depth every everything read asks for: deep enough for placements, lists and their items.</summary>
    public const int BodyDepth = 4;
    public const string Representation = "houseCARL/everything/2";

    public static JsonObject MakeCall(string folder, string name, string form, string? scope = null, string? source = null, IReadOnlyList<string>? ids = null)
    {
        var project = new JsonObject { ["form"] = form };
        if (form == "everything") project["depth"] = BodyDepth;
        var call = new JsonObject { ["format"] = "json", ["project"] = project, ["to_file"] = Path.Combine(folder, name + ".jsonl") };
        if (scope != null) call["plugins"] = new JsonObject { ["names"] = new JsonArray(scope) };
        else call["formids"] = new JsonArray(ids!.Select(i => (JsonNode?)i).ToArray());
        if (source != null) call["source"] = source;
        return call;
    }

    public sealed record PlanArgs(string Track, string Patch, IReadOnlyList<string> Include, string? Previous, bool PatchOnly,
        string? Age, string? History, string Out, string? Own = null);

    /// <summary>plan: the first housecarl_records request for one tracked active patch, in a new evidence folder.</summary>
    public static JsonObject Plan(PlanArgs a, JsonObject facts, JsonObject source)
    {
        var (track, tracking) = Read(a.Track, "patch-tracking");
        PatchState.SameProfile(PatchState.Check(track), facts);
        var active = PatchState.Active(facts);
        var patch = Plugin(a.Patch);
        Require(track["patches"]!.AsArray().Any(n => Plugin(Str(n)) == patch) && active.ContainsKey(patch), "select a tracked active patch");
        var include = a.Include.Select(Plugin).Distinct().Order(StringComparer.Ordinal).ToList();
        Require(include.All(n => n != patch && active.ContainsKey(n)) && !(include.Count > 0 && a.PatchOnly),
            "include active updated plugins other than the patch in an inventory scan");
        JsonObject? prior = null;
        var follow = new JsonObject();
        if (a.Previous != null)
        {
            using var saved = new SavedSnapshot(a.Previous);
            var previous = saved.Head;
            prior = saved.Source;
            PatchState.SameProfile(previous, facts);
            Require(Str(previous["patch"]) == patch, "the previous observation belongs to another patch");
            foreach (var (k, r) in saved.Keys.Select(k => (k, saved.Get(k)!)))
                if (r["order"]!.AsArray().Any(o => Str(o) == patch) || r["bodies"]!.AsObject().ContainsKey(patch))
                    follow[k] = Str(r["formid"]);
            if (!a.PatchOnly)
                include = include.Union(previous["participants"]!.AsArray().Select(n => Str(n)!).Where(active.ContainsKey)).Distinct().Order(StringComparer.Ordinal).ToList();
        }
        var (winning, history, ledger) = FolderHistory(facts, a.History);
        var events = new JsonObject();
        foreach (var (name, mod) in winning)
            if (history.TryGetValue(mod.Name.ToLowerInvariant(), out var row))
                events[Plugin(name)] = new JsonObject
                {
                    ["folder"] = mod.Name, ["complete"] = row["recordedCompositionComplete"]?.DeepClone(),
                    ["eventIds"] = new JsonArray(row["appliedArchives"]!.AsArray().Select(x => x!["eventId"]?.DeepClone()).ToArray()),
                };
        JsonObject? age = null;
        if (a.Age != null)
        {
            var (report, evidence) = Read(a.Age, "patch-age");
            Require(Str(report["facts"]?["sha256"]) == Str(source["sha256"]), "age report used different profile facts");
            var pairs = report["comparisons"]!.AsArray().Where(c => Plugin(Str(c!["patch"])) == patch).ToList();
            Require(pairs.Count > 0, "the age report does not include this patch");
            var names = pairs.SelectMany(p => new[] { Str(p!["patch"])!, Str(p!["master"])! }).Distinct().Order(StringComparer.Ordinal).ToList();
            var plugins = new JsonObject();
            foreach (var n in names) plugins[n] = report["plugins"]![n]!.DeepClone();
            age = new JsonObject
            {
                ["source"] = evidence, ["pairs"] = new JsonArray(pairs.Select(p => p!.DeepClone()).ToArray()),
                ["gaps"] = report["coverageGaps"]?.DeepClone(), ["plugins"] = plugins,
                ["proposed"] = new JsonArray(names.Where(n => Truthy(report["plugins"]![n]!["proposed"])).Select(n => (JsonNode?)n).ToArray()),
            };
        }
        var folder = Path.GetFullPath(a.Out);
        var call = MakeCall(folder, "patch", "tree", scope: Str(active[patch]["name"]));
        var doc = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "patch-capture-plan", ["createdUtc"] = Now(), ["status"] = "unassessed" };
        PatchState.Update(doc, PatchState.Identity(facts));
        PatchState.Update(doc, new JsonObject
        {
            ["patch"] = patch, ["include"] = new JsonArray(include.Select(i => (JsonNode?)i).ToArray()), ["patchOnly"] = a.PatchOnly,
            ["facts"] = source.DeepClone(), ["tracking"] = tracking, ["history"] = ledger, ["events"] = events, ["age"] = age,
            ["previous"] = prior, ["follow"] = follow, ["housecarl_records"] = new JsonArray(call),
        });
        doc["contentSha256"] = Fingerprint(doc);
        EvidenceFolder(folder, facts, a.Own);
        return doc;
    }

    /// <summary>patchage.folder_history: the folder each active plugin loads from and, with an installations ledger
    /// (schema 2), what was recorded for that folder.</summary>
    public static (Dictionary<string, ModNames.Folder> Winning, Dictionary<string, JsonObject> History, JsonObject? Source) FolderHistory(JsonObject facts, string? path)
    {
        var (winning, _) = ModNames.PluginFolders(ModNames.FromFacts(facts));
        var history = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        JsonObject? source = null;
        if (path != null)
        {
            var (doc, src) = Raw(path);
            source = src;
            Require(Str(doc["kind"]) == "installations", "history must be an installations record");
            Require(Int(doc["schemaVersion"]) == 2,
                "history must use installations schema 2; preserve the legacy record and explicitly record known archive operations in a new ledger");
            var (projection, problems) = InstallationProjection(doc);
            Require(problems.Count == 0, "history fails validation: " + string.Join("; ", problems));
            Require(SamePath(Str(doc["instance"]), Str(facts["instance"])), "history names another instance");
            foreach (var m in projection) history[Str(m["mod"])!.ToLowerInvariant()] = m;
            Require(winning.Values.All(m => m.Path != null && SamePath(Path.GetDirectoryName(Path.GetFullPath(m.Path)), Str(doc["modsDirectory"]))),
                "history names a different mods directory");
        }
        return (winning, history, source);
    }

    /// <summary>records.installation_projection: replay the ledger, checking each event's predecessor link.</summary>
    public static (List<JsonObject> Mods, List<string> Problems) InstallationProjection(JsonObject doc)
    {
        var p = new List<string>();
        var states = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var order = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in doc["installations"] as JsonArray ?? [])
        {
            var row = (JsonObject)r!;
            var key = Str(row["mod"])!.ToLowerInvariant();
            var eventId = Str(row["id"])!;
            var op = Str(row["operation"]);
            states.TryGetValue(key, out var state);
            var previous = state != null ? Str(state["lastEventId"]) : null;
            if (!ids.Add(eventId)) p.Add($"installation event '{eventId}' repeats an id; append a new event instead");
            if (Str(row["previousEventId"]) != previous)
                p.Add($"installation event '{eventId}' previousEventId must name the immediately preceding event for this mod ('{previous}')");
            if (op == "install" && state != null) p.Add($"installation event '{eventId}' installs into an already recorded folder; specify merge or replace");
            if (op == "merge" && state == null)
            {
                if (!Text(row["priorStateUnknown"])) p.Add($"installation event '{eventId}' merges without a recorded base; supply priorStateUnknown");
            }
            else if (row["priorStateUnknown"] is not null)
                p.Add($"installation event '{eventId}' priorStateUnknown is only for a first merge without a recorded base");
            if (state == null || op is "install" or "replace")
            {
                state = new JsonObject
                {
                    ["mod"] = Str(row["mod"]), ["lastEventId"] = eventId, ["unrecordedBase"] = row["priorStateUnknown"]?.DeepClone(),
                    ["recordedCompositionComplete"] = row["priorStateUnknown"] is null, ["appliedArchives"] = new JsonArray(),
                    ["fileAttribution"] = "not-assessed",
                };
                if (!states.ContainsKey(key)) order.Add(key);
                states[key] = state;
            }
            state["lastEventId"] = eventId;
            state["appliedArchives"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = eventId, ["operation"] = op, ["date"] = row["date"]?.DeepClone(),
                ["archive"] = row["archive"]?.DeepClone(), ["choices"] = row["choices"]?.DeepClone(),
            });
        }
        return (order.Select(k => states[k]).ToList(), p);
    }

    /// <summary>Read fixed status labels only. Unrecognized server versions cannot establish the active profile.</summary>
    public static JsonObject CheckStatus(string path, JsonObject facts, string? epoch)
    {
        var (raw, source) = ReadFile(path);
        var text = System.Text.Encoding.UTF8.GetString(raw).TrimStart('﻿');
        string Label(string pattern)
        {
            var values = Regex.Matches(text, pattern, RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
            Require(values.Count == 1, "save a fresh, complete, unfiltered housecarl_load_order_status reply");
            return values[0].Trim();
        }
        var profile = Label(@"^load order status [—-] profile '(.+)'");
        var instance = Label(@"^instance:[ \t]+(.+?)\r?$");
        var build = Label(@"^server:[ \t]+(.+?)\r?$");
        var stamp = Label(@"^resolver:.*\bepoch=(\S+)");
        var count = int.Parse(Label(@"^  active:\s+(\d+)"), CultureInfo.InvariantCulture);
        var resolved = int.Parse(Label(@"^resolver:\s+(\d+) plugins? resolved"), CultureInfo.InvariantCulture);
        PatchState.SameProfile(facts, new JsonObject { ["instance"] = instance, ["profile"] = profile });
        Require(stamp == epoch && count == resolved && count == facts["activePlugins"]!.AsArray().Count
                && !text.Contains("refresh still pending", StringComparison.OrdinalIgnoreCase), "the server order is unresolved or changed");
        return new JsonObject
        {
            ["source"] = source, ["build"] = build, ["epoch"] = stamp, ["active"] = count, ["profile"] = profile, ["instance"] = instance,
        };
    }

    /// <summary>Header fields that say how a record was stored, not what it holds: every save and every tool changes them.</summary>
    public static readonly HashSet<string> StorageFields = new(StringComparer.Ordinal) { "VersionControl", "Version2", "FormVersion", "IsCompressed" };

    /// <summary>The compression bit of a record's flags (0x40000): storage, not content.</summary>
    private const long CompressedBit = 0x40000;

    // "(null link, subrecord present)" is a fixed state like "(null link)" (stewardmerge2_1221, Grok p344 (1))
    private static readonly HashSet<string> NoteValues = new(StringComparer.Ordinal) { "(absent)", "(null link)", "(null link, subrecord present)" };

    /// <summary>What one field's note means: a value it stands for, structure (its items follow), or nothing read.</summary>
    public static (string? Value, bool Unread) ReadNote(string path, string note)
    {
        if (path == "…" || note.Contains("pass project.depth", StringComparison.Ordinal)) return (null, true);
        if (NoteValues.Contains(note)) return (note, false);
        if (Regex.IsMatch(note, @"^\[(list|dict): \d+ (item|pair)\(s\)\]$")) return (note, false);
        if (Regex.IsMatch(note, @"^\[[A-Za-z][A-Za-z0-9_]*\]( .*)?$")) return (null, false);
        return (null, true);
    }

    /// <summary>SkyrimMajorRecordFlags written as names ("Compressed", "Compressed, Persistent": houseCARL prints the
    /// enum's names when every set bit has one) without the storage-only "Compressed"; nothing left reads as "0", the
    /// same as the masked number (stewardmerge2_1221, Grok p344 (1)).</summary>
    public static string WithoutCompressed(string names)
    {
        var kept = names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(n => !n.Equals("Compressed", StringComparison.Ordinal)).ToList();
        return kept.Count == 0 ? "0" : string.Join(", ", kept);
    }

    /// <summary>Ignore runtime numbering, link labels, display hints and storage-only header fields. A field with no
    /// resolved value is a gap, never a value.</summary>
    public static JsonObject Projection(JsonObject row, JsonArray issues)
    {
        using var doc = JsonDocument.Parse(row.ToJsonString());
        var found = new List<string>();
        var text = new StringBuilder();
        Projection(doc.RootElement, found, text);
        foreach (var i in found) issues.Add(i);
        return Parse(text.ToString(), "projection")!.AsObject();
    }

    /// <summary>A row without its fields: small whatever the record is.</summary>
    private static JsonObject Outline(JsonElement row)
    {
        var o = new JsonObject();
        foreach (var p in row.EnumerateObject())
            if (p.Name != "fields") o[p.Name] = Build(p.Value);
        return o;
    }

    /// <summary>The projection of one row as Canonical would write it, appended to text without a tree in between: a row of a
    /// worldspace has hundreds of thousands of fields. Returns the row without its fields.</summary>
    public static JsonObject Projection(JsonElement element, List<string> issues, StringBuilder text)
    {
        var row = Outline(element);
        Require(Text(row["type"]) && element.TryGetProperty("fields", out var list) && list.ValueKind == JsonValueKind.Array, "expected typed houseCARL fields");
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var source = Str(row["source"]);
        foreach (var field in element.GetProperty("fields").EnumerateArray())
        {
            var path = field.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            Require(path != null && path.Trim().Length > 0, "empty houseCARL field path");
            var known = field.TryGetProperty("value", out var v) && v.ValueKind != JsonValueKind.Null;
            var resolved = !(field.TryGetProperty("link", out var link) && link.ValueKind == JsonValueKind.Object
                             && link.TryGetProperty("resolved", out var ok) && ok.ValueKind == JsonValueKind.False);
            string? value;
            if (known && v.ValueKind == JsonValueKind.String && resolved) value = v.GetString();
            else if (!known && field.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String)
            {
                var (meaning, unread) = ReadNote(path!, n.GetString()!);
                if (unread) { issues.Add($"{source} {path} has no resolved value. Inspect the saved field notes."); continue; }
                if (meaning == null) continue;
                value = meaning;
            }
            else { issues.Add($"{source} {path} has no resolved value. Inspect the saved field notes."); continue; }
            if (StorageFields.Contains(path!)) continue;
            if (path is "MajorRecordFlagsRaw" or "SkyrimMajorRecordFlags" && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags))
                value = (flags & ~CompressedBit).ToString(CultureInfo.InvariantCulture);
            else if (path == "SkyrimMajorRecordFlags" && value != null)
                value = WithoutCompressed(value);
            Require(fields.TryAdd(path!, value!), $"repeated field {path}");
        }
        if (fields.Remove("FormKey", out var formKey))
            Require(string.Equals(formKey, Str(row["formid"]), StringComparison.OrdinalIgnoreCase), "field FormKey differs from the row");
        bool? deleted = null;
        if (fields.Remove("IsDeleted", out var flag))
            deleted = flag switch { "True" => true, "False" => false, _ => null };
        if (deleted == null) issues.Add($"{source} has no known deletion flag.");
        if (fields.Count == 0 || Bool(row["complete"]) == false || new[] { "truncated", "fields_truncated", "unresolved_string_count", "partial", "partial_record" }.Any(k => Truthy(row[k])))
            issues.Add($"{source} has an incomplete field projection.");
        text.Append("{\"deleted\":").Append(deleted switch { true => "true", false => "false", _ => "null" }).Append(",\"editorid\":");
        Write(text, row["editorid"]);
        text.Append(",\"fields\":");
        var mark = '{';
        foreach (var path in fields.Keys.Order(StringComparer.Ordinal))
        {
            text.Append(mark);
            mark = ',';
            Str(text, path);
            text.Append(':');
            Str(text, fields[path]);
        }
        text.Append(fields.Count == 0 ? "{}" : "}").Append(",\"representation\":");
        Str(text, Representation);
        text.Append(",\"type\":");
        Str(text, Str(row["type"])!);
        text.Append('}');
        return row;
    }

    /// <summary>The query echo houseCARL writes in a spill's manifest for one call (checked against 2.2.3's own
    /// manifests): the form, the plugin scope or the count of inline FormIDs, the body depth as text, the source, or the
    /// winner as reference when no source is named.</summary>
    public static JsonObject ExpectedQuery(JsonObject call)
    {
        var query = new JsonObject { ["form"] = Str(call["project"]!["form"]) };
        if (call["plugins"] is JsonObject pl) query["plugins"] = Str(pl["names"]![0]);
        else query["formids"] = $"{call["formids"]!.AsArray().Count} inline formid(s)";
        if (call["project"]!["depth"] is { } depth) query["depth"] = depth.ToJsonString();
        if (call["source"] is { } src) query["source"] = Str(src);
        else
        {
            query["versus"] = "winner";
            if (call.ContainsKey("formids")) query["source"] = "winner";
        }
        return query;
    }

    /// <summary>One checked spill: its rows without their fields, and for a body its projection (packed) and that one's
    /// gaps. Size and time tell whether the file is still the one that was read.</summary>
    public sealed record Spill(long Size, DateTime Time, string Call, JsonObject Evidence, bool Complete, List<SpillRow> Rows);
    public sealed record SpillRow(string Key, JsonObject Row, byte[]? Body, List<string> Gaps);

    /// <summary>Recompute each next request from the plan and checked evidence, including during final collection.
    /// spills: what an earlier round of the same run has read already; without it every file is read again.</summary>
    public sealed class Collection
    {
        public JsonObject PlanDoc { get; }
        public JsonObject Source { get; }
        private readonly string _folder;
        private readonly JsonObject _facts;
        private readonly OrderedDictionary<string, JsonObject> _plugins;
        public List<string> Gaps { get; }
        private readonly string _patch;
        public string? Epoch { get; private set; }
        public JsonArray Pending { get; } = [];
        private readonly JsonArray _artifacts = [];
        private readonly Dictionary<string, JsonObject> _forms = new(StringComparer.Ordinal);   // in "bodies" only the type; the rest is in _bodies
        private readonly Dictionary<(string Key, string Who), byte[]> _bodies = [];
        private readonly Dictionary<string, Spill> _spills;
        private readonly SortedSet<string> _inventories = new(StringComparer.Ordinal);
        private readonly HashSet<string> _trees = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _positions;
        private bool _patchTreeComplete;
        private List<string> _focus = [], _excluded = [];

        public Collection(string path, Dictionary<string, Spill>? spills = null)
        {
            _spills = spills ?? new Dictionary<string, Spill>(StringComparer.OrdinalIgnoreCase);
            var (plan, source) = Read(path, "patch-capture-plan");
            var digest = Str(plan["contentSha256"]);
            plan.Remove("contentSha256");
            Require(digest == Fingerprint(plan), "the capture plan changed");
            PlanDoc = plan;
            Source = source;
            _folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            _facts = TrackFacts.Again(plan["facts"]);
            PatchState.SameProfile(plan, _facts);
            _plugins = PatchState.Active(_facts);
            Gaps = _facts["warnings"]!.AsArray().Select(w => Str(w)!).ToList();
            if (Bool(_facts["complete"]) != true) Gaps.Add("Concord could not read all of your list, so another mod may change these things too.");
            foreach (var p in _plugins.Values)
                if (!Truthy(p["path"]) || !Truthy(p["sha256"])) Gaps.Add($"{Str(p["name"])} could not be read.");
            _patch = Str(plan["patch"])!;
            _positions = _plugins.Keys.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.Ordinal);
        }

        private Spill Rows(JsonObject call, string path, JsonObject query, bool bodies)
        {
            var file = new FileInfo(path);
            var same = Canonical(call);
            if (_spills.TryGetValue(path, out var had) && had.Size == file.Length && had.Time == file.LastWriteTimeUtc && had.Call == same) return had;
            var rows = new List<SpillRow>();
            var text = new StringBuilder();
            var (evidence, complete) = Scan(call, query, (key, row) =>
            {
                var gaps = new List<string>();
                if (!bodies || row.TryGetProperty("error", out _)) rows.Add(new SpillRow(key, (JsonObject)Build(row)!, null, gaps));
                else
                {
                    var outline = Projection(row, gaps, text);
                    rows.Add(new SpillRow(key, outline, BigJson.Pack(text), gaps));
                }
            }, partial: true);
            return _spills[path] = new Spill(file.Length, file.LastWriteTimeUtc, same, evidence, complete, rows);
        }

        private (HashSet<string> Rows, bool Complete) ReadCall(JsonObject call)
        {
            var path = Str(call["to_file"])!;
            if (!File.Exists(path))
            {
                Pending.Add(call.DeepClone());
                Gaps.Add($"Missing {Path.GetFileName(path)}. Run the corresponding housecarl_records call.");
                return ([], false);
            }
            var form = Str(call["project"]!["form"])!;
            var query = ExpectedQuery(call);
            var spill = Rows(call, path, query, form != "tree");
            var (evidence, complete) = (spill.Evidence, spill.Complete);
            var keys = spill.Rows.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
            Epoch = SameEpoch(Epoch, evidence);
            var start = WholeSeconds(ParseTime(Str(PlanDoc["createdUtc"])!));
            var created = ParseTime(Str(evidence["manifest"]!["created"])!);
            Require(start <= created && created <= Clock(), $"{Path.GetFileName(path)} is outside this capture period");
            if (call.ContainsKey("formids"))
            {
                var expected = call["formids"]!.AsArray().Select(f => FormKey(Str(f))).ToHashSet(StringComparer.Ordinal);
                Require(keys.All(expected.Contains) && (!complete || expected.SetEquals(keys)), $"{Path.GetFileName(path)} has a different FormID selection");
            }
            if (!complete) Gaps.Add($"{Path.GetFileName(path)} is not complete, so something may be missing here. Compare again.");
            var artifact = (JsonObject)evidence.DeepClone();
            artifact["call"] = call.DeepClone();
            _artifacts.Add(artifact);
            foreach (var (key, row, body, gaps) in spill.Rows)
            {
                if (!_forms.TryGetValue(key, out var record))
                    _forms[key] = record = new JsonObject
                    {
                        ["formid"] = Str(row["formid"]), ["type"] = null, ["order"] = new JsonArray(), ["winner"] = null,
                        ["chainComplete"] = false, ["bodies"] = new JsonObject(), ["gaps"] = new JsonArray(),
                    };
                if (row.ContainsKey("error"))
                {
                    complete = false;
                    record["gaps"]!.AsArray().Add($"{Path.GetFileName(path)} could not read {key}: {row["error"]?.ToJsonString().Trim('"')}");
                    continue;
                }
                if (form == "tree") Tree(key, row, record, Str(query["plugins"]));
                else Body(key, row, body!, gaps, record, Str(query["source"])!);
            }
            return (keys, complete);
        }

        private void Winner(JsonObject record, string? name)
        {
            var who = Plugin(name);
            Require(_plugins.ContainsKey(who) && (record["winner"] is null || Str(record["winner"]) == who), "inconsistent or inactive record winner");
            record["winner"] = who;
        }

        private void Tree(string key, JsonObject row, JsonObject record, string? scope)
        {
            var order = row["touchers"]!.AsArray().Select(n => Plugin(Str(n))).ToList();
            Require(order.Count > 0 && order.Count == order.Distinct().Count() && order.All(_plugins.ContainsKey)
                    && order.SequenceEqual(order.OrderBy(o => _positions[o])) && (scope == null || order.Contains(Plugin(scope))),
                $"{key} tree disagrees with profile order or scope");
            var nodes = row["nodes"] as JsonArray;
            Require(nodes != null && Text(row["type"]), $"malformed tree for {key}");
            Winner(record, Str(row["reference"]));
            var winners = nodes!.Where(n => Truthy(n!["is_winner"])).Select(n => Plugin(Str(n!["plugin"]))).ToList();
            Require(Str(record["winner"]) == order[^1] && (winners.Count == 0 || winners.SequenceEqual([order[^1]])), $"{key} tree has inconsistent winners");
            var complete = nodes!.Where(n => Truthy(n!["plugin"])).Select(n => Plugin(Str(n!["plugin"]))).SequenceEqual(order)
                           && winners.Count > 0 && !Truthy(row["truncated"]) && !Truthy(row["nodes_truncated"]);
            if (!complete || nodes!.Any(n => Bool(n!["complete"]) == false || Truthy(n!["note"])))
                record["gaps"]!.AsArray().Add("The override tree has missing nodes or incomplete comparisons.");
            if (Truthy(row["child_declarers"]))
            {
                record["gaps"]!.AsArray().Add("Inspect owned child records separately. See the saved declarations.");
                record["childDeclarers"] = row["child_declarers"]!.DeepClone();
            }
            record["order"] = new JsonArray(order.Select(o => (JsonNode?)o).ToArray());
            record["chainComplete"] = complete;
            record["type"] = Str(row["type"]);
            _trees.Add(key);
        }

        private void Body(string key, JsonObject row, byte[] body, List<string> gaps, JsonObject record, string source)
        {
            var who = Plugin(source);
            Require(Plugin(Str(row["source"])) == who && !record["bodies"]!.AsObject().ContainsKey(who), "unexpected or repeated plugin contribution");
            Winner(record, Str(row["winner"]));
            var depth = row["override_depth"] is JsonValue dv && dv.GetValueKind() == System.Text.Json.JsonValueKind.Number ? Int(dv) : null;
            Require(depth is > 0 && (record["depth"] is null || Int(record["depth"]) == depth), "invalid or inconsistent override depth");
            record["depth"] ??= depth;
            record["bodies"]![who] = new JsonObject { ["type"] = Str(row["type"]) };
            _bodies[(key, who)] = body;
            foreach (var g in gaps) record["gaps"]!.AsArray().Add(g);
            if (record["type"] is null || who == Str(record["winner"])) record["type"] = Str(row["type"]);
        }

        private void Targeted(IEnumerable<string> keySet, string? provider = null)
        {
            var keys = keySet.Order(StringComparer.Ordinal).ToList();
            for (var pos = 0; pos < keys.Count; pos += 100)
            {
                var batch = keys.Skip(pos).Take(100).ToList();
                var source = provider != null ? Str(_plugins[provider]["name"]) : null;
                var name = "ids-" + Fingerprint(new JsonArray(provider, new JsonArray(batch.Select(b => (JsonNode?)b).ToArray())))[..20];
                ReadCall(MakeCall(_folder, name, source != null ? "everything" : "tree", source: source,
                    ids: batch.Select(k => _forms.TryGetValue(k, out var f) ? Str(f["formid"])! : Str(PlanDoc["follow"]![k])!).ToList()));
            }
        }

        private static IEnumerable<string> Strings(JsonNode? a) => (a as JsonArray ?? []).Select(n => Str(n)!);

        public void Collect()
        {
            var patchName = Str(_plugins[_patch]["name"])!;
            var call = MakeCall(_folder, "patch", "tree", scope: patchName);
            Require(Same(new JsonArray(call), PlanDoc["housecarl_records"]), "the plan moved or its first request changed");
            var (patchRows, whole) = ReadCall(call);
            _patchTreeComplete = whole && _forms.Values.All(r => Bool(r["chainComplete"]) == true);
            var participants = _forms.Values.SelectMany(r => Strings(r["order"])).ToHashSet(StringComparer.Ordinal);
            participants.Remove(_patch);
            Targeted(PlanDoc["follow"]!.AsObject().Select(k => k.Key).Where(k => !patchRows.Contains(k)));
            var include = Strings(PlanDoc["include"]).ToList();
            participants.UnionWith(include);
            var inherited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in participants)
            {
                var masters = _plugins[name]["masters"];
                if (masters is null) Gaps.Add($"{name} could not be read, so Concord does not know which mods it needs.");
                inherited.UnionWith(Strings(masters).Select(Plugin));
            }
            var excluded = participants.Intersect(inherited).Except(include).ToHashSet(StringComparer.Ordinal);
            var focus = participants.Except(excluded).ToHashSet(StringComparer.Ordinal);
            if (Bool(PlanDoc["patchOnly"]) == true)
            {
                focus.Clear();
                Gaps.Add("Only the patch itself was looked at, not the other mods that change the same things.");
            }
            if (!_patchTreeComplete) Gaps.Add("Not every mod that changes the same things was looked at.");
            var scanning = focus.Append(_patch).ToHashSet(StringComparer.Ordinal);
            foreach (var who in scanning.Order(StringComparer.Ordinal))
            {
                var name = Str(_plugins[who]["name"])!;
                var (rows, complete) = ReadCall(MakeCall(_folder, $"plugin-{_positions[who]}", "everything", scope: name, source: name));
                if (complete)
                {
                    _inventories.Add(who);
                    if (who == _patch && whole)
                        Require(rows.SetEquals(patchRows), "patch tree and patch inventory disagree");
                }
                else Gaps.Add($"The {name} list is not complete.");
            }
            // Capture the actual chain even outside the patch, then request only the missing providers' bodies.
            Targeted(_forms.Where(f => !_trees.Contains(f.Key) && (f.Value["bodies"]!.AsObject().ContainsKey(_patch)
                || f.Value["bodies"]!.AsObject().Count(b => focus.Contains(b.Key)) >= 2)).Select(f => f.Key).ToList());
            var missing = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var key in _trees)
            {
                var row = _forms[key];
                var order = Strings(row["order"]).ToHashSet(StringComparer.Ordinal);
                var bodies = row["bodies"]!.AsObject().Select(b => b.Key).ToHashSet(StringComparer.Ordinal);
                Require(bodies.IsSubsetOf(order), $"{key} inventory contradicts the tree");
                foreach (var who in order.Except(bodies))
                {
                    Require(!_inventories.Contains(who), $"{key} is missing from a complete inventory");
                    if (!scanning.Contains(who))
                    {
                        if (!missing.TryGetValue(who, out var l)) missing[who] = l = [];
                        l.Add(key);
                    }
                }
            }
            foreach (var (who, keys) in missing)
            {
                // Keep patch lookups stable as later rounds uncover new overlaps.
                Targeted(keys.Where(patchRows.Contains).ToList(), who);
                Targeted(keys.Where(k => !patchRows.Contains(k)).ToList(), who);
            }
            foreach (var (key, row) in _forms)
            {
                var gaps = row["gaps"]!.AsArray();
                var bodies = row["bodies"]!.AsObject();
                if (bodies.Count == 0 && row["order"]!.AsArray().Count == 0) Gaps.AddRange(gaps.Select(g => Str(g)!));
                if (!_trees.Contains(key))
                {
                    // A single inventory row is useful prior evidence even without a whole chain.
                    var order = bodies.Select(b => b.Key).OrderBy(k => _positions[k]).ToList();
                    row["order"] = new JsonArray(order.Select(o => (JsonNode?)o).ToArray());
                    if (order.Count == Int(row["depth"]) && Str(row["winner"]) == order[^1]) row["chainComplete"] = true;
                    else if (order.Count >= 2 || order.Contains(_patch)) gaps.Add("Concord knows only part of the order in which the mods load.");
                }
                else if ((Int(row["depth"]) ?? row["order"]!.AsArray().Count) != row["order"]!.AsArray().Count)
                {
                    row["chainComplete"] = false;
                    gaps.Add("The number of mods that change this does not add up. Compare again.");
                }
                foreach (var who in Strings(row["order"]))
                    if (!bodies.ContainsKey(who)) gaps.Add($"Concord could not read what this mod changes: {who}.");
                if (bodies.Select(b => Str(b.Value!["type"])).Distinct().Count() > 1)
                    gaps.Add("Two mods use the same ID for two different things.");
            }
            _focus = focus.Order(StringComparer.Ordinal).ToList();
            _excluded = excluded.Order(StringComparer.Ordinal).ToList();
        }

        /// <summary>next: the calls still owed, as one patch-requests document.</summary>
        public JsonObject Requests() => new()
        {
            ["schemaVersion"] = 1, ["kind"] = "patch-requests", ["status"] = "unassessed", ["epoch"] = Epoch,
            ["housecarl_records"] = Pending.DeepClone(), ["gaps"] = new JsonArray(Gaps.Select(g => (JsonNode?)g).ToArray()),
        };

        /// <summary>The observation as a new snapshot file; returns it without its records.</summary>
        public JsonObject Snapshot(string status, string path)
        {
            Require(_trees.Count > 0 || _inventories.Count > 0 || _forms.Values.Any(r => r["bodies"]!.AsObject().Count > 0),
                "no usable houseCARL record evidence was supplied");
            var context = CheckStatus(status, _facts, Epoch);
            // Windows stamps files up to 16 ms behind the clock the plan's time comes from
            Require(ParseTime(Str(context["source"]!["modifiedAt"])!).AddMilliseconds(20) >= WholeSeconds(ParseTime(Str(PlanDoc["createdUtc"])!)),
                "the status file predates this capture");
            var plugins = new JsonObject();
            foreach (var (k, v) in _plugins) plugins[k] = v.DeepClone();
            var doc = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "patch-snapshot", ["origin"] = "houseCARL", ["createdUtc"] = Now() };
            PatchState.Update(doc, PatchState.Identity(_facts));
            PatchState.Update(doc, new JsonObject
            {
                ["patch"] = _patch, ["plan"] = Source.DeepClone(), ["facts"] = Clone(PlanDoc["facts"]), ["tracking"] = Clone(PlanDoc["tracking"]),
                ["age"] = Clone(PlanDoc["age"]), ["history"] = Clone(PlanDoc["history"]), ["events"] = Clone(PlanDoc["events"]), ["status"] = context,
                ["epoch"] = Epoch, ["artifacts"] = _artifacts.DeepClone(), ["plugins"] = plugins,
                ["activeOrder"] = new JsonArray(_plugins.Keys.Select(k => (JsonNode?)k).ToArray()), ["profileComplete"] = Clone(_facts["complete"]),
                ["previous"] = Clone(PlanDoc["previous"]), ["patchTreeComplete"] = _patchTreeComplete, ["patchOnly"] = Clone(PlanDoc["patchOnly"]),
                ["inventories"] = new JsonArray(_inventories.Select(i => (JsonNode?)i).ToArray()),
                ["participants"] = new JsonArray(_focus.Select(i => (JsonNode?)i).ToArray()),
                ["inherited"] = new JsonArray(_excluded.Select(i => (JsonNode?)i).ToArray()),
                ["gaps"] = new JsonArray(Gaps.Select(g => (JsonNode?)g).ToArray()),
            });
            BigJson.WriteSnapshot(path, doc, _forms.Keys, WriteRecord);
            return doc;
        }

        private void WriteRecord(string key, StringBuilder text, Stream to)
        {
            var mark = '{';
            foreach (var (name, value) in _forms[key].OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                text.Append(mark);
                mark = ',';
                Str(text, name);
                text.Append(':');
                if (name != "bodies")
                {
                    Write(text, value);
                    continue;
                }
                text.Append('{');
                var first = true;
                foreach (var who in value!.AsObject().Select(b => b.Key).Order(StringComparer.Ordinal))
                {
                    if (!first) text.Append(',');
                    first = false;
                    Str(text, who);
                    text.Append(':');
                    BigJson.Emit(text, to);
                    BigJson.Unpack(_bodies[(key, who)], to);
                }
                text.Append('}');
            }
            text.Append('}');
        }
    }
}
