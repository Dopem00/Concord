using System.Text.Json.Nodes;
using Concord.Core.Formats;
using static Concord.Core.Steward.PatchAge.Age;

namespace Concord.Core.Steward.PatchAge;

// Concord's own code (not ported): the first reader for the comparisons SkySteward's patchreview prepares (PatchReview.cs,
// ported). It reads the plugins with Concord's PluginDiff and writes each comparison in the artifact shape houseCARL's
// housecarl_records writes (a manifest line, then one row per record of the subject), with tool concord_plugindiff, so
// the ported collect joins either reader's file the same way.

/// <summary>`patches review local`: the plan's record comparisons with no houseCARL and no AI. Record by record and
/// subrecord by subrecord (raw bytes). Where raw bytes cannot be trusted - the two files number their masters differently,
/// so a FormID inside a field means another plugin in each, or one file is localized and the other not, or both are and
/// their string tables are not the same loose files (stewardmerge2_1221, Grok p343 (2)) - every row of
/// that comparison is marked incomplete, and only houseCARL's field-by-field reading can settle it.</summary>
public static partial class PatchReview
{
    /// <summary>The masters of a file followed by the file itself: what each FormID index byte means in it.</summary>
    static List<string> Indexes(List<string> masters, string fileName) => [.. masters, fileName];

    /// <summary>Raw field bytes compare FormIDs correctly only when one file's index list is a prefix of the other's:
    /// then every index the shorter file can use names the same plugin in both.</summary>
    internal static bool Aligned(List<string> a, List<string> b)
    {
        var n = Math.Min(a.Count, b.Count);
        for (var i = 0; i < n; i++)
            if (!a[i].Equals(b[i], StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>The string tables beside a localized plugin (Strings\NAME_LANGUAGE.STRINGS / .DLSTRINGS / .ILSTRINGS):
    /// {"_language.ext" lower-case: sha256}. Empty when there are none as loose files.</summary>
    static Dictionary<string, string> StringTables(string plugin)
    {
        var tables = new Dictionary<string, string>(StringComparer.Ordinal);
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(plugin))!, "Strings");
        var name = Path.GetFileNameWithoutExtension(plugin);
        if (!Directory.Exists(dir)) return tables;
        foreach (var f in Directory.EnumerateFiles(dir, name + "_*"))
            if (Path.GetExtension(f).ToLowerInvariant() is ".strings" or ".dlstrings" or ".ilstrings")
                tables[Path.GetFileName(f)[name.Length..].ToLowerInvariant()] = FileDigest(f);
        return tables;
    }

    static string Owner(string key, string fileName) => key.StartsWith("own:", StringComparison.Ordinal) ? fileName : key[..key.LastIndexOf(':')];

    static string FormId(PluginRecord r, string fileName) => $"{r.Local:X6}:{Owner(r.Key, fileName)}";

    /// <summary>One comparison: rows for every record of the subject file (scope = the subject's records), each against the
    /// same FormID in the reference file. Returns the number of rows that could not be judged.</summary>
    internal static int LocalArtifact(JsonObject call, string subjectFile, string referenceFile, string epoch, string output)
    {
        var subject = PluginDiff.Read(subjectFile);
        var reference = PluginDiff.Read(referenceFile);
        Require(subject != null && reference != null, "a comparison file is no plugin Concord's reader can walk");
        var sName = Path.GetFileName(subjectFile);
        var rName = Path.GetFileName(referenceFile);
        var why = new List<string>();
        if (!Aligned(Indexes(subject!.Value.Masters, sName), Indexes(reference!.Value.Masters, rName)))
            why.Add("the two files number their masters differently, so FormIDs inside fields cannot be compared as bytes");
        // Grok p343 (2): an unreadable header is not trusted; two localized files agree on their texts only when the
        // string tables beside them (Strings\NAME_LANGUAGE.*STRINGS) are there and the same, byte for byte
        bool? Localized(string f) { try { return EspHeader.Read(f).Localized; } catch (Exception e) when (e is IOException or InvalidDataException) { return null; } }
        var (sLocal, rLocal) = (Localized(subjectFile), Localized(referenceFile));
        if (sLocal == null || rLocal == null)
            why.Add("a file header could not be read, so whether it keeps its texts in string tables is unknown");
        else if (sLocal != rLocal)
            why.Add("one file keeps its texts in string tables and the other does not");
        else if (sLocal == true && StringTables(subjectFile) is var st && StringTables(referenceFile) is var rt
                 && (st.Count == 0 || st.Count != rt.Count || st.Any(t => rt.GetValueOrDefault(t.Key) != t.Value)))
            why.Add(st.Count == 0 || rt.Count == 0
                ? "both files keep their texts in string tables, and the tables are not beside both files (inside an archive or missing)"
                : "both files keep their texts in string tables, and the tables beside them differ");
        var byId = new Dictionary<string, PluginRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reference.Value.Records.Values) byId[FormId(r, rName)] = r;
        var source = Str(call["source"])!;
        var versus = Str(call["versus"])!;
        var sourceFull = Path.IsPathFullyQualified(source);
        var versusFull = Path.IsPathFullyQualified(versus);
        var scope = Str(call["plugins"]?["names"]?[0]);
        var query = new JsonObject
        {
            ["form"] = "delta", ["plugins"] = scope,
            ["source"] = sourceFull ? $"{source} (out-of-load-order)" : source, ["versus"] = versus,
        };
        var rows = new List<JsonObject>();
        var unjudged = 0;
        foreach (var r in subject.Value.Records.Values.OrderBy(x => FormId(x, sName), StringComparer.OrdinalIgnoreCase))
        {
            var id = FormId(r, sName);
            if (!byId.TryGetValue(id, out var other))
            {
                rows.Add(new JsonObject { ["formid"] = id, ["type"] = r.Sig, ["error"] = $"absent from {rName}: a one-sided record" });
                unjudged++;
                continue;
            }
            var deltas = PluginDiff.FieldChanges(other, r);
            if (other.Sig != r.Sig) deltas.Insert(0, $"record type {other.Sig} -> {r.Sig}");
            var row = new JsonObject
            {
                ["formid"] = id, ["type"] = r.Sig, ["complete"] = why.Count == 0,
                ["subject"] = new JsonObject { ["plugin"] = source, ["in_order"] = !sourceFull },
                ["reference"] = new JsonObject { ["plugin"] = versus, ["in_order"] = !versusFull },
                ["deltas"] = Strings(deltas), ["delta_count"] = deltas.Count, ["no_verdict_count"] = 0,
            };
            if (why.Count > 0) { row["incompleteBecause"] = string.Join("; ", why); unjudged++; }
            rows.Add(row);
        }
        var manifest = new JsonObject
        {
            ["concord_artifact"] = 1, ["tool"] = LocalTool, ["identity"] = "formid", ["epoch"] = epoch, ["query"] = query,
            ["row_count"] = rows.Count, ["total"] = rows.Count, ["reader"] = "Concord PluginDiff: records and subrecords as raw bytes",
            ["files"] = new JsonObject
            {
                ["subject"] = new JsonObject { ["path"] = subjectFile, ["sha256"] = FileDigest(subjectFile) },
                ["reference"] = new JsonObject { ["path"] = referenceFile, ["sha256"] = FileDigest(referenceFile) },
            },
        };
        if (why.Count > 0) manifest["notes"] = Strings(why);
        var text = string.Join("\n", new[] { manifest }.Concat(rows).Select(o => o.ToJsonString())) + "\n";
        Require(!File.Exists(output), $"{Path.GetFileName(output)} already exists: prepare a new review folder to compare again");
        Concord.Core.Util.AtomicFile.WriteAllText(output, text);
        return unjudged;
    }

    /// <summary>local: every comparison of the plan with Concord's own reader, written beside houseCARL's files as
    /// KEY.concord.jsonl. In-order names are the active files of the plan's facts; paths are the staged copies.</summary>
    public static List<string> Local(string planPath)
    {
        var (plan, source) = Read(planPath, "patch-review");
        var facts = Current((JsonObject)plan["facts"]!);
        var active = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in ((JsonArray)facts["activePlugins"]!).OfType<JsonObject>())
            if (Str(p["path"]) is { } path) active.TryAdd(Str(p["name"])!, path);
        foreach (var (_, staged) in (JsonObject)plan["staged"]!)
            if (Str(staged?["path"]) is { } sp)
                Require(File.Exists(sp) && FileDigest(sp) == Str(staged!["sha256"]), "a staged plugin changed outside the load order");
        string Named(string named) => Path.IsPathFullyQualified(named) ? named
            : active.TryGetValue(named, out var p) ? p : throw new AgeRefusal($"{named} is not active in the plan's facts");
        var epoch = "concord:" + Str(source["sha256"]);
        var lines = new List<string>();
        foreach (var (key, node) in (JsonObject)plan["housecarl_records"]!)
        {
            var call = (JsonObject)node!;
            var output = LocalFile(call);
            var unjudged = LocalArtifact(call, Named(Str(call["source"])!), Named(Str(call["versus"])!), epoch, output);
            lines.Add($"{key}: {Path.GetFileName(output)}" + (unjudged > 0 ? $" ({unjudged} row(s) Concord's reader cannot judge: houseCARL next)" : ""));
        }
        lines.Add("Concord's own reading is record by record (raw bytes). concord patches review housecarl reads field by field; " +
                  "collect takes houseCARL's file where there is one.");
        return lines;
    }

    /// <summary>One houseCARL call to a file (tests replace it; default HouseCarlClient.RecordsToFile, no stored answer reused).</summary>
    public static Func<JsonObject, string, bool> HouseCarlRunner =
        (request, file) => Concord.Core.HouseCarl.HouseCarlClient.RecordsToFile(request, file, null, TimeSpan.FromMinutes(10));

    /// <summary>housecarl: Concord runs the plan's housecarl_records calls itself (read only), each to its to_file. A call
    /// houseCARL refuses is a gap, never a guess; the targeted fallback runs when the current/old scan failed.</summary>
    public static List<string> HouseCarl(string planPath)
    {
        var (plan, _) = Read(planPath, "patch-review");
        Current((JsonObject)plan["facts"]!);
        var lines = new List<string>();
        var failed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, node) in (JsonObject)plan["housecarl_records"]!)
        {
            var call = (JsonObject)node!;
            lines.Add(Ask(key, call) ? $"{key}: {Path.GetFileName(Str(call["to_file"]))}" : $"{key}: refused (see the gap)");
        }
        if (plan["targetedFallback"] is JsonObject fallback && failed.Contains("currentOld") && !failed.Contains("patchCurrent"))
            lines.Add(Ask("targeted", fallback) ? $"targeted: {Path.GetFileName(Str(fallback["to_file"]))}" : "targeted: refused");
        lines.Add("Next: concord patches review collect --plan PLAN --out NEW.json.");
        return lines;

        bool Ask(string key, JsonObject call)
        {
            var file = Str(call["to_file"])!;
            var request = (JsonObject)call.DeepClone();
            request.Remove("to_file");
            try
            {
                Require(!System.IO.File.Exists(file), $"{Path.GetFileName(file)} already exists");
                HouseCarlRunner(request, file);
                return true;
            }
            catch (Exception e) when (e is AgeRefusal or IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
            {
                failed.Add(key);
                lines.Add($"{key}: {e.Message}");
                return false;
            }
        }
    }
}
