// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/ricimport.py (require, digest, utc, unique_object, json_bytes, read_file, write_new), skysteward/records.py
// (text, plugin_name) and skysteward/patchreview.py (read, form_key, scan, same_epoch, evidence_folder) at commit
// c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; Python's sorted compact json.dumps written out as Canonical so SkySteward's
// fingerprints and contentSha256 values stay the same; write_new publishes with a no-replace move instead of a hard link.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>A refusal: the input cannot support the record asked for. The sentence names what to check.</summary>
public sealed class TrackRefusal(string message) : Exception(message);

/// <summary>The JSON and file rules every patch-tracking record shares (SkySteward's ricimport/records/patchreview helpers).</summary>
public static partial class TrackJson
{
    public static void Require(bool ok, string message)
    {
        if (!ok) throw new TrackRefusal(message);
    }

    public static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>Python's datetime.isoformat() of a UTC time: microseconds only when not zero, "+00:00".</summary>
    public static string Utc(DateTimeOffset t)
    {
        t = t.ToUniversalTime();
        var micro = (t.Ticks % TimeSpan.TicksPerSecond) / 10;
        return t.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + (micro != 0 ? "." + micro.ToString("D6", CultureInfo.InvariantCulture) : "") + "+00:00";
    }

    /// <summary>The clock (tests replace it).</summary>
    public static Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    public static string Now() => Utc(Clock());

    public static DateTimeOffset ParseTime(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    /// <summary>datetime.fromisoformat(x).replace(microsecond=0).</summary>
    public static DateTimeOffset WholeSeconds(DateTimeOffset t) => new(t.Ticks - t.Ticks % TimeSpan.TicksPerSecond, t.Offset);

    /// <summary>Python's json.dumps(value, sort_keys=True, separators=(",", ":")) with its default ensure_ascii.</summary>
    public static string Canonical(JsonNode? node)
    {
        var sb = new StringBuilder();
        Write(sb, node);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, JsonNode? node)
    {
        switch (node)
        {
            case null: sb.Append("null"); break;
            case JsonObject o:
                sb.Append('{');
                var first = true;
                foreach (var (k, v) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Str(sb, k);
                    sb.Append(':');
                    Write(sb, v);
                }
                sb.Append('}');
                break;
            case JsonArray a:
                sb.Append('[');
                for (var i = 0; i < a.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Write(sb, a[i]);
                }
                sb.Append(']');
                break;
            case JsonValue v:
                var e = v.GetValueKind();
                if (e == JsonValueKind.String) Str(sb, v.GetValue<string>());
                else if (e == JsonValueKind.True) sb.Append("true");
                else if (e == JsonValueKind.False) sb.Append("false");
                else if (e == JsonValueKind.Number)
                {
                    var raw = v.ToJsonString();
                    if (long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) sb.Append(n.ToString(CultureInfo.InvariantCulture));
                    else
                    {
                        var d = double.Parse(raw, CultureInfo.InvariantCulture);
                        Require(double.IsFinite(d), "a number is not finite");
                        var r = d.ToString("R", CultureInfo.InvariantCulture);
                        sb.Append(r.Contains('.') || r.Contains('E') ? r.Replace("E", "e") : r + ".0");
                    }
                }
                else sb.Append("null");
                break;
        }
    }

    private static void Str(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20 || c > 0x7e) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        sb.Append('"');
    }

    public static string Fingerprint(JsonNode? value) => Digest(Encoding.ASCII.GetBytes(Canonical(value)));

    /// <summary>JSON text as a tree in document order; a repeated key, NaN or anything after the value is refused.</summary>
    public static JsonNode? Parse(string text, string label)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            return Build(doc.RootElement);
        }
        catch (JsonException e) { throw new TrackRefusal($"{label} is not usable JSON ({e.Message})"); }
    }

    private static JsonNode? Build(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var o = new JsonObject();
                foreach (var p in e.EnumerateObject())
                {
                    Require(!o.ContainsKey(p.Name), $"JSON repeats the key '{p.Name}'");
                    o[p.Name] = Build(p.Value);
                }
                return o;
            case JsonValueKind.Array:
                var a = new JsonArray();
                foreach (var x in e.EnumerateArray()) a.Add(Build(x));
                return a;
            case JsonValueKind.String: return JsonValue.Create(e.GetString());
            case JsonValueKind.Number: return JsonValue.Create(e.Clone());
            case JsonValueKind.True: return JsonValue.Create(true);
            case JsonValueKind.False: return JsonValue.Create(false);
            default: return null;
        }
    }

    /// <summary>json_bytes: UTF-8 with or without a byte order mark.</summary>
    public static JsonNode? JsonBytes(byte[] data, string path)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException e) { throw new TrackRefusal($"{Path.GetFileName(path)} is not usable JSON ({e.Message})"); }
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        return Parse(text, Path.GetFileName(path));
    }

    /// <summary>read_file: the bytes and {path, sha256, modifiedAt}; a file that changed while it was read is refused.</summary>
    public static (byte[] Data, JsonObject Evidence) ReadFile(string path)
    {
        path = Path.GetFullPath(path);
        Require(File.Exists(path), $"{Path.GetFileName(path)} does not exist");
        var before = new FileInfo(path);
        var (size, time) = (before.Length, before.LastWriteTimeUtc);
        var data = File.ReadAllBytes(path);
        var after = new FileInfo(path);
        Require(after.Length == size && after.LastWriteTimeUtc == time, $"{Path.GetFileName(path)} changed while it was read");
        return (data, new JsonObject { ["path"] = path, ["sha256"] = Digest(data), ["modifiedAt"] = Utc(new DateTimeOffset(after.LastWriteTimeUtc, TimeSpan.Zero)) });
    }

    /// <summary>raw: a JSON file and its evidence.</summary>
    public static (JsonObject Doc, JsonObject Evidence) Raw(string path)
    {
        var (data, evidence) = ReadFile(path);
        var doc = JsonBytes(data, path) as JsonObject;
        Require(doc != null, $"{Path.GetFileName(path)} is not a JSON object");
        return (doc!, evidence);
    }

    /// <summary>patchreview.read: a schema-1 document of one kind.</summary>
    public static (JsonObject Doc, JsonObject Evidence) Read(string path, string kind)
    {
        var (doc, evidence) = Raw(path);
        Require(Int(doc["schemaVersion"]) == 1 && Str(doc["kind"]) == kind, $"expected a schema-1 {kind} document");
        return (doc, evidence);
    }

    private static readonly JsonSerializerOptions Pretty = new()
        { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, IndentSize = 2 };

    /// <summary>write_new: the whole document is written beside the target and then moved into place without replacing
    /// a file, even one another process created first.</summary>
    public static void WriteNew(string path, JsonNode doc)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                var bytes = new UTF8Encoding(false).GetBytes(doc.ToJsonString(Pretty) + "\n");
                fs.Write(bytes);
                fs.Flush(true);
            }
            try { File.Move(tmp, path, overwrite: false); }
            catch (IOException) when (File.Exists(path)) { throw new TrackRefusal($"{Path.GetFileName(path)} already exists; a record is never overwritten"); }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public static bool Text(JsonNode? v) => v is JsonValue j && j.GetValueKind() == JsonValueKind.String && j.GetValue<string>().Trim().Length > 0;

    public static string? Str(JsonNode? v) => v is JsonValue j && j.GetValueKind() == JsonValueKind.String ? j.GetValue<string>() : null;

    public static long? Int(JsonNode? v) => v is JsonValue j && j.GetValueKind() == JsonValueKind.Number && j.TryGetValue<long>(out var n) ? n
        : v is JsonValue k && k.GetValueKind() == JsonValueKind.Number && long.TryParse(k.ToJsonString(), out var m) ? m : null;

    public static bool? Bool(JsonNode? v) => v is JsonValue j && j.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? j.GetValue<bool>() : null;

    /// <summary>Python truthiness of a JSON value.</summary>
    public static bool Truthy(JsonNode? v) => v switch
    {
        null => false,
        JsonObject o => o.Count > 0,
        JsonArray a => a.Count > 0,
        JsonValue j => j.GetValueKind() switch
        {
            JsonValueKind.String => j.GetValue<string>().Length > 0,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => j.ToJsonString() is not ("0" or "0.0" or "-0" or "-0.0"),
            _ => false,
        },
        _ => false,
    };

    public static JsonNode? Clone(JsonNode? v) => v?.DeepClone();

    public static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    [GeneratedRegex(@"^[^@<>:""/\\|?*\x00-\x1f][^<>:""/\\|?*\x00-\x1f]*\.(esp|esm|esl)$", RegexOptions.IgnoreCase)]
    private static partial Regex PluginNameRx();

    /// <summary>records.plugin_name.</summary>
    public static bool PluginName(string? name) => name != null && name.Trim().Length > 0 && PluginNameRx().IsMatch(name);

    /// <summary>patchstate.plugin: a valid plugin filename, case-folded.</summary>
    public static string Plugin(string? name)
    {
        Require(PluginName(name), $"invalid plugin name '{name}'");
        return name!.ToLowerInvariant();
    }

    [GeneratedRegex(@"^[0-9a-f]{6}:[^:/\\\r\n]+\.(esp|esm|esl)$")]
    private static partial Regex FormKeyRx();

    /// <summary>patchreview.form_key: a plugin-qualified FormID, case-folded.</summary>
    public static string FormKey(string? value)
    {
        var key = value?.ToLowerInvariant();
        Require(key != null && FormKeyRx().IsMatch(key), $"invalid plugin-qualified FormID '{value}'");
        return key!;
    }

    /// <summary>patchreview.evidence_folder: a new directory outside MO2, the game data and the mods directory.</summary>
    public static void EvidenceFolder(string folder, JsonObject facts)
    {
        folder = Path.GetFullPath(folder);
        var protectedDirs = new List<string> { Str(facts["instance"])! };
        protectedDirs.AddRange((facts["directories"] as JsonArray ?? []).Select(d => Str(d?["path"])).OfType<string>());
        protectedDirs.AddRange((facts["mods"] as JsonArray ?? []).Select(m => Str(m?["path"])).OfType<string>().Select(p => Path.GetDirectoryName(p)).OfType<string>());
        Require(!Directory.Exists(folder) && !File.Exists(folder) && !protectedDirs.Any(p => Inside(folder, p)),
            "choose a new evidence directory outside MO2, the game data and the mods directory");
        Directory.CreateDirectory(folder);
    }

    /// <summary>Path.is_relative_to on resolved paths.</summary>
    public static bool Inside(string path, string root)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var r = Path.GetFullPath(root).TrimEnd('\\', '/');
        return p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SamePath(string? a, string? b) =>
        a != null && b != null && Path.GetFullPath(a).TrimEnd('\\', '/').Equals(Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>patchreview.scan: check the transport, scope and record identities of one housecarl_records spill.
    /// Returns the evidence (with its manifest), the rows by case-folded FormID and whether the spill is whole.</summary>
    public static (JsonObject Evidence, Dictionary<string, JsonObject> Rows, bool Complete) Scan(JsonObject call, JsonObject expected, bool partial = false)
    {
        var path = Str(call["to_file"])!;
        var (raw, evidence) = ReadFile(path);
        var lines = SplitLines(raw);
        Require(lines.Count > 0, $"{Path.GetFileName(path)} is empty");
        var manifest = JsonBytes(lines[0], path) as JsonObject;
        Require(manifest != null, $"{Path.GetFileName(path)} has no manifest");
        var query = manifest!["query"];
        if (expected.ContainsKey("plugins") && call["source"] is { } src && Str(src) is { } s && Path.IsPathFullyQualified(s))
        {
            var sources = new[] { Str(expected["plugins"]), s }.Select(v => $"{v} (out-of-load-order)").ToHashSet();
            Require(Str(query?["source"]) is { } qs && sources.Contains(qs), $"{Path.GetFileName(path)} has an unexpected off-order source");
            expected["source"] = Str(query!["source"]);
        }
        var rowCount = Int(manifest["row_count"]);
        var total = Int(manifest["total"]);
        var complete = rowCount == total && !Truthy(manifest["truncated"]) && !Truthy(manifest["capped"])
                       && (manifest["complete"] is null || Bool(manifest["complete"]) == true)
                       && !Truthy(manifest["offset"]) && !Truthy(manifest["has_more"]);
        Require(Int(manifest["housecarl_artifact"]) == 1 && Str(manifest["tool"]) == "housecarl_records"
                && Str(manifest["identity"]) == "formid" && Truthy(manifest["epoch"]) && !Truthy(manifest["order_degraded"])
                && manifest["row_count"] is JsonValue rc && rc.GetValueKind() == JsonValueKind.Number && rowCount != null
                && manifest["total"] is JsonValue tc && tc.GetValueKind() == JsonValueKind.Number && total != null
                && lines.Count - 1 == rowCount && rowCount <= total
                && (complete || partial) && Same(query, expected),
            $"{Path.GetFileName(path)} has the wrong query, incomplete coverage or a degraded order");
        evidence["manifest"] = manifest.DeepClone();
        var rows = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            var row = JsonBytes(line, path) as JsonObject;
            Require(row != null, $"{Path.GetFileName(path)} has a row that is not an object");
            var key = FormKey(Str(row!["formid"]));
            Require(!rows.ContainsKey(key), $"{Path.GetFileName(path)} has a repeated FormID");
            rows[key] = row;
        }
        return (evidence, rows, complete);
    }

    /// <summary>bytes.splitlines() for \n and \r\n files.</summary>
    private static List<byte[]> SplitLines(byte[] raw)
    {
        var list = new List<byte[]>();
        var start = 0;
        for (var i = 0; i <= raw.Length; i++)
        {
            if (i < raw.Length && raw[i] != (byte)'\n' && raw[i] != (byte)'\r') continue;
            if (i < raw.Length || i > start) list.Add(raw[start..i]);
            if (i < raw.Length && raw[i] == (byte)'\r' && i + 1 < raw.Length && raw[i + 1] == (byte)'\n') i++;
            start = i + 1;
        }
        return list;
    }

    /// <summary>patchreview.same_epoch: every artifact of one capture describes one load order.</summary>
    public static string SameEpoch(string? epoch, JsonObject evidence)
    {
        var stamp = Str(evidence["manifest"]?["epoch"])!;
        Require(epoch == null || epoch == stamp, "houseCARL artifacts describe different load orders");
        return stamp;
    }
}
