// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/authorreading.py and skysteward/authorreading.json at commit c27cf8c4, with the author's permission.
// Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python to C# over System.Text.Json nodes, same documents (pages.json, claims.json,
// profile-facts.json, report-ID.json, rules-ID.json, all schema 1) and the same refusals and wording. Spans stay
// Unicode code points (SkySteward's contract): a code-point offset is mapped to the UTF-16 index with PageWords.CodePoints, so
// SkySteward's claims files and Concord's are interchangeable. Python equality is kept where it matters (an integer is not a
// boolean, 9001 equals 9001.0); a file that cannot be read, or text that is not valid Unicode, is a refusal by name
// here (SkySteward's script refused those in main). The label is a constant instead of authorreading.json.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Steward.AuthorReading;

/// <summary>A claim, page, profile or hash the verifier will not accept; the message names which and why.</summary>
public sealed class AuthorReadingRefusal(string message) : Exception(message);

/// <summary>Verifies model-authored page claims against exact passages and named profile facts. No prose interpretation,
/// network access or provider launch occurs here: page preparation owns text cleanup and MO2 resolution; this checks
/// quotations and structured claims. A verified quotation shows the author wrote it, not that the reading is right.</summary>
public static class Verify
{
    public const string Label = "AI reading of the author's page";
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal)
        { "order", "clash", "requirement", "patch", "asset-priority", "loot-group", "note" };

    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    static void Require(bool condition, string why)
    {
        if (!condition) throw new AuthorReadingRefusal(why);
    }

    static bool Nonempty(JsonNode? value) => Str(value) is { } s && !string.IsNullOrWhiteSpace(s);

    static string? Str(JsonNode? value) => value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    /// <summary>Python's type(x) is int: a JSON number without fraction or exponent (true and 1.0 are not).</summary>
    static bool IsInt(JsonNode? value, out long n)
    {
        n = 0;
        if (value is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return false;
        var raw = v.ToJsonString();
        return raw.IndexOfAny(['.', 'e', 'E']) < 0 && long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n);
    }

    static bool IsBool(JsonNode? value, out bool b)
    {
        b = false;
        if (value is not JsonValue v) return false;
        var kind = v.GetValueKind();
        if (kind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        b = kind == JsonValueKind.True;
        return true;
    }

    /// <summary>Python's == on decoded JSON: numbers by value, strings ordinal, None == None, lists and objects deeply.</summary>
    static bool PyEq(JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is JsonValue va && b is JsonValue vb)
        {
            var ka = va.GetValueKind();
            var kb = vb.GetValueKind();
            if (ka == JsonValueKind.Number && kb == JsonValueKind.Number)
                return decimal.TryParse(va.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    && decimal.TryParse(vb.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && x == y;
            if (ka == JsonValueKind.String && kb == JsonValueKind.String) return va.GetValue<string>() == vb.GetValue<string>();
            return ka == kb && ka is JsonValueKind.True or JsonValueKind.False;
        }
        return JsonNode.DeepEquals(a, b);
    }

    /// <summary>Python truthiness of a decoded JSON value.</summary>
    static bool Truthy(JsonNode? value) => value switch
    {
        null => false,
        JsonArray a => a.Count > 0,
        JsonObject o => o.Count > 0,
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.False => false,
            JsonValueKind.String => v.GetValue<string>().Length > 0,
            JsonValueKind.Number => !decimal.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || d != 0,
            _ => true,
        },
        _ => true,
    };

    /// <summary>Python's repr of a claim id in a refusal: 'load-order', None, 5.</summary>
    static string Repr(JsonNode? value)
    {
        if (value is null) return "None";
        if (Str(value) is { } s)
        {
            var quote = s.Contains('\'') && !s.Contains('"') ? '"' : '\'';
            var body = s.Replace("\\", "\\\\");
            if (quote == '\'') body = body.Replace("'", "\\'");
            return quote + body + quote;
        }
        return value.ToJsonString();
    }

    /// <summary>str() of a warning in a reason.</summary>
    static string PyStr(JsonNode? value) => Str(value) ?? value?.ToJsonString() ?? "None";

    static string Utf8Hash(string text, string what)
    {
        byte[] bytes;
        try { bytes = StrictUtf8.GetBytes(text); }
        catch (EncoderFallbackException) { throw new AuthorReadingRefusal($"{what} is not valid Unicode text"); }
        return Digest(bytes);
    }

    static byte[] ReadBytes(string path, string what)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new AuthorReadingRefusal($"{what} '{path}' cannot be read ({e.Message.Trim()})");
        }
    }

    /// <summary>One prepared page: its decoded document, its text and the code-point index of that text.</summary>
    sealed record Page(JsonObject Doc, string? Text, int[] Index)
    {
        public int Length => Index.Length - 1;
        public string Slice(long start, long end) => Text![Index[start]..Index[end]];
    }

    static Dictionary<long, Page> PreparedPages(JsonNode? document)
    {
        Require(document is JsonObject d && IsInt(d["schemaVersion"], out var sv) && sv == 1
            && Str(d["producer"]) == "pagetext", "pages must be a pagetext schema-1 document");
        var doc = (JsonObject)document!;
        Require(doc["pages"] is JsonArray, "pages has no page list");
        var pages = new Dictionary<long, Page>();
        foreach (var node in (JsonArray)doc["pages"]!)
        {
            Require(node is JsonObject p0 && IsInt(p0["pageId"], out _), "a prepared page has no integer identity");
            var page = (JsonObject)node!;
            IsInt(page["pageId"], out var identity);
            Require(identity > 0 && !pages.ContainsKey(identity), $"page {identity} has an invalid or duplicate identity");
            var status = Str(page["status"]);
            Require(status is "available" or "unavailable", $"page {identity} has no availability status");
            if (status == "unavailable")
            {
                pages[identity] = new Page(page, null, [0]);
                Require(Nonempty(page["reason"]), $"page {identity} has no unavailability reason");
                continue;
            }
            var text = Str(page["text"]);
            var source = page["source"] as JsonObject;
            Require(source is not null && Nonempty(source["path"]) && Nonempty(source["sha256"]),
                $"page {identity} has no full-archive provenance");
            Require(Digest(ReadBytes(Str(source!["path"])!, $"page {identity}'s source archive")) == Str(source["sha256"]),
                $"page {identity}'s source archive changed");
            Require(text is not null && PyEq(Utf8Hash(text, $"page {identity}'s text"), page["textSha256"]),
                $"page {identity} does not match its cleaned-text hash");
            Require(Str(page["spanUnit"]) == "unicode-code-points" && page["passages"] is JsonArray,
                $"page {identity} has no Unicode passage index");
            var p = new Page(page, text, PageWords.CodePoints(text!));
            pages[identity] = p;
            long end = 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var passageNode in (JsonArray)page["passages"]!)
            {
                Require(passageNode is JsonObject, $"page {identity} has an invalid passage");
                var passage = (JsonObject)passageNode!;
                var pid = passage["id"];
                var pidText = Str(pid);
                var ok = Nonempty(pid) && !ids.Contains(pidText!) && IsInt(passage["start"], out var start) && IsInt(passage["end"], out var stop)
                    && start == end && start < stop && stop <= p.Length && p.Slice(start, stop) == Str(passage["text"]);
                Require(ok, $"page {identity} passage {PyStr(pid)} does not cover its exact text once");
                ids.Add(pidText!);
                IsInt(passage["end"], out end);
            }
            Require(end == p.Length, $"page {identity} has uncovered cleaned text");
        }
        Require(IsInt(doc["targetPageId"], out var target) && pages.ContainsKey(target), "the prepared target page is missing");
        return pages;
    }

    /// <summary>Checks the factual exporter inputs, without becoming another MO2 parser: every input re-hashed, every listed
    /// folder re-listed under the document's own filter. A change is a refusal: prepare the facts again.</summary>
    static JsonObject? CurrentFacts(JsonNode? factsNode)
    {
        if (factsNode is null) return null;
        Require(factsNode is JsonObject f && IsInt(f["schemaVersion"], out var sv) && sv == 1
            && f["mods"] is JsonArray && f["activePlugins"] is JsonArray
            && f["inputs"] is JsonArray inputs0 && inputs0.Count > 0
            && f["directories"] is JsonArray, "profile facts are incomplete; run concord author facts with the explicit profile");
        var facts = (JsonObject)factsNode!;
        var filter = facts["directoryFilter"] as JsonObject;
        Require(filter is not null && new[] { "names", "extensions" }.All(key =>
                filter[key] is JsonArray list && list.All(Nonempty)),
            "profile facts have no directory filter; prepare their facts again");
        var names = ((JsonArray)filter!["names"]!).Select(n => Str(n)!.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var extensions = ((JsonArray)filter["extensions"]!).Select(n => Str(n)!.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        foreach (var sourceNode in (JsonArray)facts["inputs"]!)
        {
            Require(sourceNode is JsonObject s && Nonempty(s["path"]), "a profile input has no path");
            var path = Str(sourceNode!["path"])!;
            var actual = File.Exists(path) ? Digest(ReadBytes(path, "profile input")) : null;
            Require(PyEq(actual, sourceNode["sha256"]), $"profile input {Path.GetFileName(path)} changed; prepare its facts again");
        }
        foreach (var sourceNode in (JsonArray)facts["directories"]!)
        {
            Require(sourceNode is JsonObject s && Nonempty(s["path"]) && s["files"] is JsonArray, "a profile directory has no file list");
            var path = Str(sourceNode!["path"])!;
            var seen = Directory.Exists(path)
                ? Directory.EnumerateFiles(path).Select(Path.GetFileName).OfType<string>()
                    .Where(n => names.Contains(n.ToLowerInvariant()) || extensions.Contains(PySuffix(n).ToLowerInvariant())).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var listed = (JsonArray)sourceNode["files"]!;
            var same = listed.All(n => Str(n) is not null) && seen.SetEquals(listed.Select(n => Str(n)!));
            Require(same, $"profile plugin directory {Path.GetFileName(path.TrimEnd('\\', '/'))} changed; prepare its facts again");
        }
        return facts;
    }

    /// <summary>pathlib's suffix: from the last dot, unless the dot starts or ends the name.</summary>
    static string PySuffix(string name)
    {
        var i = name.LastIndexOf('.');
        return i > 0 && i < name.Length - 1 ? name[i..] : "";
    }

    static JsonObject Answer(string status, string why, IEnumerable<string>? plugins = null) => new()
    {
        ["status"] = status, ["reason"] = why, ["activePlugins"] = new JsonArray((plugins ?? []).Select(p => (JsonNode)p).ToArray()),
    };

    static JsonObject Resolution(JsonNode? reference, long pageId, JsonObject? facts)
    {
        Require(reference is JsonObject r && r.Count == 1, "each reference must name one plugin, Nexus id, pageMod or unresolved reason");
        var (key, value) = ((JsonObject)reference!).First();
        Require(key is "plugin" or "nexusId" or "pageMod" or "unresolved", $"unsupported reference kind {key}");
        Require((key == "plugin" && Nonempty(value)) || (key == "nexusId" && IsInt(value, out var nid) && nid > 0)
            || (key == "pageMod" && IsBool(value, out var pm) && pm) || (key == "unresolved" && Nonempty(value)), $"invalid {key} reference");
        if (key == "unresolved") return Answer("cannot-be-resolved", Str(value)!);
        if (facts is null) return Answer("cannot-be-resolved", "complete current profile facts were not supplied");
        if (!Truthy(facts["complete"]))
        {
            var warnings = string.Join("; ", (facts["warnings"] as JsonArray ?? []).Where(Truthy).Select(PyStr));
            return Answer("cannot-be-resolved", "the supplied profile facts are incomplete: "
                + (warnings.Length > 0 ? warnings : "the exporter marked them incomplete without a warning"));
        }
        var active = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in (JsonArray)facts["activePlugins"]!)
        {
            var name = p is JsonObject po ? Str(po["name"]) : null;
            Require(name is not null, "an active plugin in the profile facts has no name");
            active[name!.ToLowerInvariant()] = name;
        }
        if (key == "plugin")
        {
            var lower = Str(value)!.ToLowerInvariant();
            return active.TryGetValue(lower, out var exact) ? Answer("resolved", "the exact filename is active", [exact])
                : Answer("not-in-this-profile", "the named filename is not active");
        }
        JsonNode identity = key == "pageMod" ? JsonValue.Create(pageId) : value!;
        var allMods = ((JsonArray)facts["mods"]!).ToList();
        var mods = allMods.Where(m => m is JsonObject mo && PyEq(mo["nexusId"], identity)).Cast<JsonObject>().ToList();
        if (mods.Count == 0)
        {
            var unknown = allMods.Any(m => !Truthy((m as JsonObject)?["nexusId"]));
            return Answer(unknown ? "cannot-be-resolved" : "not-in-this-profile",
                unknown ? "an enabled folder has no Nexus identity" : "no enabled folder names that Nexus id");
        }
        var plugins = new List<string>();
        foreach (var m in mods)
        {
            Require(m["activePlugins"] is JsonArray, "a mod in the profile facts has no activePlugins list");
            foreach (var p in (JsonArray)m["activePlugins"]!)
                if (Str(p) is { } s && active.TryGetValue(s.ToLowerInvariant(), out var exact) && !plugins.Contains(exact)) plugins.Add(exact);
        }
        return plugins.Count > 0 ? Answer("resolved", "enabled MO2 folders and active filenames confirm the Nexus id", plugins)
            : Answer("not-in-this-profile", "the mod contributes no active plugin");
    }

    static JsonObject ConditionCheck(JsonNode? condition, long pageId, JsonObject? facts)
    {
        if (condition is null)
            return new JsonObject { ["state"] = "true", ["text"] = null, ["reason"] = "the model recorded no condition" };
        Require(condition is JsonObject c && Nonempty(c["text"]) && c["check"] is JsonObject,
            "a condition needs the author's condition text and a structured check");

        (string State, string Reason) Decide(JsonNode? checkNode)
        {
            Require(checkNode is JsonObject, "a condition check must be an object");
            var check = (JsonObject)checkNode!;
            var kind = Str(check["kind"]);
            if (kind == "unknown") return ("unknown", "the available profile facts cannot decide this condition");
            if (kind is "all" or "any")
            {
                Require(check["checks"] is JsonArray terms0 && terms0.Count > 0, "a combined condition needs checks");
                var states = ((JsonArray)check["checks"]!).Select(t => Decide(t).State).ToList();
                var decisive = kind == "all" ? "false" : "true";
                var result = states.Contains(decisive) ? decisive : states.Contains("unknown") ? "unknown" : kind == "all" ? "true" : "false";
                return (result, $"{kind} of the recorded profile conditions");
            }
            Require(kind is "plugin-active" or "nexus-active" or "installed-file", $"unsupported condition kind {(kind ?? PyStr(check["kind"]))}");
            var expected = true;
            if (check.ContainsKey("value")) Require(IsBool(check["value"], out expected), "a condition's expected value must be true or false");
            bool value;
            if (kind == "installed-file")
            {
                Require(IsInt(check["nexusId"], out var n) && n > 0 && IsInt(check["fileId"], out var f) && f > 0,
                    "an installed-file condition needs positive integer ids");
                List<JsonObject> mods = facts is null ? [] : ((facts["mods"] as JsonArray) ?? []).OfType<JsonObject>()
                    .Where(m => PyEq(m["nexusId"], check["nexusId"])).ToList();
                if (facts is null || !Truthy(facts["complete"]) || mods.Count != 1 || !Truthy(mods[0]["installedFileIds"]))
                    return ("unknown", "the profile does not establish one installed-file selection");
                value = mods[0]["installedFileIds"] is JsonArray ids && ids.Any(i => PyEq(i, check["fileId"]));
            }
            else
            {
                var reference = kind == "plugin-active"
                    ? new JsonObject { ["plugin"] = check["plugin"]?.DeepClone() }
                    : new JsonObject { ["nexusId"] = check["nexusId"]?.DeepClone() };
                var found = Resolution(reference, pageId, facts);
                if (Str(found["status"]) == "cannot-be-resolved") return ("unknown", Str(found["reason"])!);
                value = Str(found["status"]) == "resolved";
            }
            return (value == expected ? "true" : "false", "checked against current profile facts");
        }

        var (state, reason) = Decide(condition!["check"]);
        return new JsonObject { ["state"] = state, ["text"] = condition["text"]!.DeepClone(), ["reason"] = reason };
    }

    /// <summary>The advice result (report-ID.json). claims null: an explicit unassessed report. facts null: every reference
    /// stays cannot-be-resolved. Throws AuthorReadingRefusal by name; never a partial result.</summary>
    public static JsonObject Run(JsonNode? document, JsonNode? claims = null, JsonNode? facts = null)
    {
        var pages = PreparedPages(document);
        var currentFacts = CurrentFacts(facts);
        var doc = (JsonObject)document!;
        var report = new JsonObject
        {
            ["schemaVersion"] = 1, ["label"] = Label, ["targetPageId"] = doc["targetPageId"]!.DeepClone(),
            ["readingStatus"] = "not-read", ["model"] = null, ["pages"] = new JsonArray(), ["claims"] = new JsonArray(),
            ["rules"] = new JsonArray(), ["clashes"] = new JsonArray(),
        };
        var readings = new Dictionary<long, JsonObject>();
        JsonObject? claimsDoc = null;
        if (claims is not null)
        {
            Require(claims is JsonObject c && IsInt(c["schemaVersion"], out var sv) && sv == 1 && Nonempty(c["model"])
                && PyEq(c["targetPageId"], doc["targetPageId"]), "claims need schema 1, a model name and the matching target page");
            claimsDoc = (JsonObject)claims!;
            Require(claimsDoc["readings"] is JsonArray && claimsDoc["claims"] is JsonArray, "claims need readings and claims lists");
            report["model"] = claimsDoc["model"]!.DeepClone();
            foreach (var readingNode in (JsonArray)claimsDoc["readings"]!)
            {
                Require(readingNode is JsonObject, "a page reading is not an object");
                var reading = (JsonObject)readingNode!;
                Require(IsInt(reading["pageId"], out var identity) && pages.ContainsKey(identity) && !readings.ContainsKey(identity),
                    "a reading names a missing or duplicate page");
                IsInt(reading["pageId"], out identity);
                var page = pages[identity].Doc;
                Require(Str(page["status"]) == "available" && Str(reading["state"]) == "read"
                    && PyEq(reading["textSha256"], page["textSha256"]), $"page {identity}'s reading has unavailable or different text");
                readings[identity] = reading;
            }
        }
        foreach (var (identity, page) in pages)
            ((JsonArray)report["pages"]!).Add(new JsonObject
            {
                ["pageId"] = identity, ["availability"] = page.Doc["status"]?.DeepClone(),
                ["reading"] = readings.ContainsKey(identity) ? "read" : "not-read", ["reason"] = page.Doc["reason"]?.DeepClone(),
                ["name"] = page.Doc["name"]?.DeepClone(), ["url"] = page.Doc["url"]?.DeepClone(), ["source"] = page.Doc["source"]?.DeepClone(),
                ["textSha256"] = page.Doc["textSha256"]?.DeepClone(), ["readDate"] = page.Doc["readDate"]?.DeepClone(),
            });
        if (claimsDoc is null)
        {
            report["note"] = "No model reading was supplied; author advice is unassessed.";
            return report;
        }
        report["readingStatus"] = readings.Count == pages.Count ? "read" : "incomplete";
        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claimNode in (JsonArray)claimsDoc["claims"]!)
        {
            var idNode = claimNode is JsonObject co ? co["id"] : null;
            try
            {
                Require(Nonempty(idNode) && !identifiers.Contains(Str(idNode)!), "a unique claim id is required");
                var identity = Str(idNode)!;
                identifiers.Add(identity);
                var claim = (JsonObject)claimNode!;
                Require(IsInt(claim["pageId"], out var pid) && readings.ContainsKey(pid), "its page has no matching model reading");
                var page = pages[pid];
                Require(PyEq(claim["textSha256"], page.Doc["textSha256"]), "its cleaned-text hash does not match the page");
                var kind = Str(claim["kind"]);
                Require(kind is not null && Kinds.Contains(kind) && Nonempty(claim["interpretation"]), "its kind or interpretation is missing");
                Require(claim["quotes"] is JsonArray q0 && q0.Count > 0, "at least one verbatim quote is required");
                var quotes = (JsonArray)claim["quotes"]!;
                var passages = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                foreach (var pn in (JsonArray)page.Doc["passages"]!) passages[Str(((JsonObject)pn!)["id"])!] = (JsonObject)pn;
                var quoteTexts = new List<string>();
                foreach (var quoteNode in quotes)
                {
                    Require(quoteNode is JsonObject, "a quote is not an object");
                    var quote = (JsonObject)quoteNode!;
                    var passage = Str(quote["passageId"]) is { } qp && passages.TryGetValue(qp, out var found) ? found : null;
                    long start = 0, end = 0, ps = 0, pe = 0;
                    var ok = passage is not null && IsInt(quote["start"], out start) && IsInt(quote["end"], out end)
                        && IsInt(passage["start"], out ps) && IsInt(passage["end"], out pe)
                        && ps <= start && start < end && end <= pe && page.Slice(start, end) == Str(quote["quote"]);
                    Require(ok, "a quote is not verbatim at its stated passage and span");
                    quoteTexts.Add(Str(quote["quote"])!);
                }
                Require(claim["mentions"] is JsonArray, "its mentions must be a list");
                var mentions = (JsonArray)claim["mentions"]!;
                var resolved = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                var order = new List<string>();
                foreach (var mentionNode in mentions)
                {
                    var mention = mentionNode as JsonObject;
                    Require(mention is not null && Nonempty(mention["id"]) && !resolved.ContainsKey(Str(mention["id"])!)
                        && Nonempty(mention["asWritten"]) && Str(mention["confidence"]) is "high" or "medium" or "low",
                        "a mention needs a unique id, author's wording and confidence");
                    var asWritten = Str(mention!["asWritten"])!;
                    Require(quoteTexts.Any(t => t.Contains(asWritten, StringComparison.Ordinal)), "a mention's author's wording is not in the quoted evidence");
                    var merged = (JsonObject)mention.DeepClone();
                    foreach (var (k, v) in Resolution(mention["reference"], pid, currentFacts)) merged[k] = v?.DeepClone();
                    resolved[Str(mention["id"])!] = merged;
                    order.Add(Str(mention["id"])!);
                }
                var condition = ConditionCheck(claim["condition"], pid, currentFacts);
                var statuses = order.Select(k => Str(resolved[k]["status"])!).ToList();
                JsonObject? pageResolution = null;
                if (kind == "clash")
                {
                    Require(mentions.Count > 0, "a stated clash must name the other mod or plugin");
                    pageResolution = Resolution(new JsonObject { ["pageMod"] = true }, pid, currentFacts);
                    statuses.Add(Str(pageResolution["status"])!);
                }
                var status = statuses.Count == 0 || statuses.Contains("cannot-be-resolved") ? "cannot-be-resolved"
                    : statuses.Contains("not-in-this-profile") ? "not-in-this-profile" : "resolved";
                var detail = statuses.Count > 0 ? "profile references checked" : "no profile reference was proposed";
                JsonArray MentionList() => new(order.Select(k => (JsonNode)resolved[k].DeepClone()).ToArray());
                var row = (JsonObject)claim.DeepClone();
                row["quoteVerified"] = true;
                row["label"] = Label;
                row["source"] = page.Doc["url"]?.DeepClone();
                row["resolution"] = new JsonObject
                {
                    ["status"] = status, ["reason"] = detail, ["mentions"] = MentionList(), ["pageMod"] = pageResolution?.DeepClone(),
                };
                row["conditionResult"] = condition;
                var conditionState = Str(condition["state"]);
                string ActiveOne(string k) => Str(((JsonArray)resolved[k]["activePlugins"]!)[0])!;
                if (kind == "order")
                {
                    var orderNode = claim["order"] as JsonArray;
                    Require(orderNode is not null && orderNode.Count >= 2 && orderNode.All(k => Str(k) is { } ks && resolved.ContainsKey(ks)),
                        "an ordering needs at least two of its mention ids in order");
                    var sequence = orderNode!.Select(k => Str(k)!).ToList();
                    if (status == "resolved" && sequence.Any(k => ((JsonArray)resolved[k]["activePlugins"]!).Count != 1))
                    {
                        var res = (JsonObject)row["resolution"]!;
                        res["status"] = "cannot-be-resolved";
                        res["reason"] = "an ordering mention names several active plugins; name its exact filename";
                    }
                    else if (status == "resolved" && conditionState == "true")
                    {
                        for (var i = 0; i + 1 < sequence.Count; i++)
                        {
                            string a = ActiveOne(sequence[i]), b = ActiveOne(sequence[i + 1]);
                            Require(!string.Equals(a.ToLowerInvariant(), b.ToLowerInvariant(), StringComparison.Ordinal),
                                "an ordering resolves both sides to the same plugin");
                            ((JsonArray)report["rules"]!).Add(new JsonObject
                            {
                                ["before"] = a, ["after"] = b, ["hardness"] = "advice", ["reason"] = claim["interpretation"]!.DeepClone(),
                                ["provenance"] = new JsonObject
                                {
                                    ["source"] = page.Doc["url"]?.DeepClone(), ["checked"] = page.Doc["readDate"]?.DeepClone(),
                                    ["versionScope"] = "the named profile facts; the model owns the interpretation",
                                    ["note"] = Label + ": " + string.Join(" | ", quoteTexts),
                                },
                                ["$comment"] = new JsonArray($"claim {identity}",
                                    "Only relative precedence is checked by this rule; retain any stronger qualifier in the reading report."),
                            });
                        }
                    }
                }
                if (kind == "clash")
                {
                    Require(Nonempty(claim["symptom"]), "a stated clash needs its symptom");
                    if (status == "resolved" && conditionState == "true")
                        ((JsonArray)report["clashes"]!).Add(new JsonObject
                        {
                            ["claimId"] = identity, ["pageModId"] = pid, ["symptom"] = claim["symptom"]!.DeepClone(),
                            ["interpretation"] = claim["interpretation"]!.DeepClone(), ["quotes"] = quotes.DeepClone(),
                            ["source"] = page.Doc["url"]?.DeepClone(), ["label"] = Label, ["mentions"] = MentionList(),
                        });
                }
                ((JsonArray)report["claims"]!).Add(row);
            }
            catch (AuthorReadingRefusal ex)
            {
                throw new AuthorReadingRefusal($"claim {Repr(idNode)} refused: {ex.Message}");
            }
        }
        report["note"] = "The model's interpretation is recorded with verified quotations; code does not judge that interpretation.";
        return report;
    }

    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static JsonNode? ParseFile(byte[] bytes, string what)
    {
        try
        {
            var span = bytes.AsSpan();
            if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) span = span[3..];
            return JsonNode.Parse(span);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new AuthorReadingRefusal($"{what} is not readable JSON ({e.Message.Trim()})");
        }
    }

    /// <summary>The file form (SkySteward's script's main): pages (+ claims, + facts) to report-ID.json and rules-ID.json in a new or
    /// empty folder. A reading that names profileSha256 binds the exact facts bytes; supplied facts need that binding.
    /// Exit 0 with the one-line summary, or 2 with the refusal (nothing written).</summary>
    public static (int Exit, string Message) Files(string pagesPath, string? claimsPath, string? factsPath, string outDir)
    {
        try
        {
            var pages = ParseFile(ReadBytes(pagesPath, "pages"), "pages");
            var claims = claimsPath is null ? null : ParseFile(ReadBytes(claimsPath, "claims"), "claims");
            var factBytes = factsPath is null ? null : ReadBytes(factsPath, "profile facts");
            var requested = claims is JsonObject co ? co["profileSha256"] : null;
            if (Truthy(requested))
                Require(factBytes is not null && PyEq(Digest(factBytes), requested), "the reading's profile-facts hash does not match");
            if (factBytes is not null && claims is not null)
                Require(claims is JsonObject cb && Nonempty(cb["profileSha256"]), "the reading must bind its supplied profile facts by SHA-256");
            var report = Run(pages, claims, factBytes is null ? null : ParseFile(factBytes, "profile facts"));
            var output = Path.GetFullPath(outDir);
            Require(!File.Exists(output), "output is a file; choose a new evidence folder");
            Require(!Directory.Exists(output) || !Directory.EnumerateFileSystemEntries(output).Any(), "output is not empty; choose a new evidence folder");
            Directory.CreateDirectory(output);
            var target = report["targetPageId"]!.ToJsonString();
            var rules = new JsonObject
            {
                ["schemaVersion"] = 1, ["fixed"] = new JsonArray(), ["rules"] = report["rules"]!.DeepClone(),
                ["$comment"] = new JsonArray(Label, $"reading status: {Str(report["readingStatus"])}", Str(report["note"])),
            };
            foreach (var (name, doc) in new[] { ($"report-{target}.json", report), ($"rules-{target}.json", rules) })
                File.WriteAllText(Path.Combine(output, name), doc.ToJsonString(Indented) + "\n", new UTF8Encoding(false));
            return (0, $"{Label}: {Str(report["readingStatus"])}; {((JsonArray)report["claims"]!).Count} quote-verified claim(s).");
        }
        catch (Exception ex) when (ex is AuthorReadingRefusal or IOException or UnauthorizedAccessException)
        {
            return (2, "REFUSED: " + ex.Message.Replace("\r", " ").Replace("\n", " ") + "; correct the named evidence and retry.");
        }
    }
}
