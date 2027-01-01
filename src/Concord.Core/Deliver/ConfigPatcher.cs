using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Extract;

namespace Concord.Core.Deliver;

/// <summary>A patched config text, the keys it changed, and what went wrong (empty = proven correct).</summary>
public sealed record PatchResult(string Text, List<string> Changed, List<string> Problems);

/// <summary>Changes only the decided keys of a config file (rule B16: "INI patches that change only the decided keys").
/// Keys are addressed exactly as extraction flattens them ("Section.Key", "a.b[0].c"). INI, TOML and YAML are edited line
/// by line, so comments and layout survive; JSON is rewritten from its tree (order kept, comments lost - reported).
/// Every result is re-read with the extraction parser and compared key by key with the original: the decided keys must
/// hold their new values and every other key must be unchanged.
/// Removals (YAML scalars only): keys the program no longer reads, deleted with their line (SkyrimNet's dead settings,
/// SnSettings.Removed); a removed key must be gone afterwards, a removal the file does not hold is no problem.</summary>
public static class ConfigPatcher
{
    /// <param name="known">true: the values stood in this file before (an undo, or a copy made again), so a password goes back
    /// too. Everything else asks with false.</param>
    public static PatchResult Patch(string ext, string text, IReadOnlyDictionary<string, string> changes, IReadOnlyCollection<string>? removals = null, bool known = false)
    {
        ext = ext.ToLowerInvariant().TrimStart('.');
        var changesCi = new Dictionary<string, string>(changes, StringComparer.OrdinalIgnoreCase);
        var removeCi = new HashSet<string>(removals ?? [], StringComparer.OrdinalIgnoreCase);
        removeCi.ExceptWith(changesCi.Keys);   // a decided value wins over a removal
        if (Refused(ext, text, changesCi, known) is { Count: > 0 } refused) return new PatchResult(text, [], refused);
        if (removeCi.Count > 0 && ext is not ("yaml" or "yml")) return new PatchResult(text, [], [$"removing keys is supported in YAML files only, not .{ext}"]);
        var r = ext switch
        {
            "ini" => Ini(text, changesCi),
            "toml" => Toml(text, changesCi),
            "json" => Json(text, changesCi),
            "yaml" or "yml" => Yaml(text, changesCi, removeCi),
            _ => new PatchResult(text, [], [$"cannot patch .{ext} files"]),
        };
        return Verify(ext, text, r, changesCi, removeCi);
    }

    /// <summary>The mask is never written, and no password or key is changed.</summary>
    private static List<string> Refused(string ext, string text, Dictionary<string, string> changes, bool known)
    {
        if (changes.Count == 0) return [];
        if (known) return changes.Where(c => Secrets.IsMask(c.Value)).Select(c => $"'{c.Key}': {Secrets.MaskWish}").ToList();
        Dictionary<string, string> now = new(StringComparer.OrdinalIgnoreCase);
        try { foreach (var k in ConfigExtractor.Raw(ext, text, lists: false)) now[k.Key] = k.Value; }
        catch (Exception) { }   // the patch itself says that the file cannot be read
        return changes.Select(c => Secrets.WhyNot(c.Key, c.Value, now.GetValueOrDefault(c.Key)) is { } why ? why == Secrets.MaskWish ? $"'{c.Key}': {why}" : why : null).OfType<string>().ToList();
    }

    /// <summary>Re-reads original and result with the extraction parser: decided keys changed as asked, removed keys gone,
    /// nothing else moved.</summary>
    private static PatchResult Verify(string ext, string before, PatchResult r, Dictionary<string, string> changes, HashSet<string>? removed = null)
    {
        removed ??= [];
        var problems = new List<string>(r.Problems);
        Dictionary<string, string> Read(string t) => ConfigExtractor.Raw(ext, t, lists: false).GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> a, b;
        try { a = Read(before); b = Read(r.Text); }
        catch (Exception e) { return r with { Problems = [.. problems, $"the patched file does not parse: {e.Message}"] }; }
        // a key the file holds more than once (a repeated section or key) cannot be addressed by one decision
        var lines = ConfigExtractor.Keys(ext, before, lists: false).GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var k in changes.Keys)
            if (lines.TryGetValue(k, out var n) && n > 1) problems.Add($"'{k}' is on {n} lines of the file (a repeated section or key): ambiguous, not patched");
        foreach (var (k, v) in changes)
        {
            if (!b.TryGetValue(k, out var got)) { if (!problems.Any(p => p.Contains(k))) problems.Add($"'{k}' is missing after the patch"); }
            else if (!Equivalent(got, v)) problems.Add(Secrets.Is(k, got) || Secrets.Is(k, v) || ConfigExtractor.Names(b.Select(x => (x.Key, x.Value))) is var named && (named(k, got) || named(k, v)) ? $"'{k}' does not read back after the patch" : $"'{k}' reads '{got}' after the patch, expected '{v}'");
        }
        foreach (var k in removed)
            if (b.ContainsKey(k)) problems.Add($"'{k}' is still there after its removal");
        foreach (var (k, v) in a)
            if (!changes.ContainsKey(k) && !removed.Contains(k) && (!b.TryGetValue(k, out var got) || got != v)) problems.Add($"'{k}' changed although it was not decided");
        foreach (var k in b.Keys.Where(k => !a.ContainsKey(k) && !changes.ContainsKey(k))) problems.Add($"'{k}' appeared although it was not decided");
        return r with { Problems = problems.Distinct().ToList() };
    }

    public static bool Equivalent(string a, string b)
    {
        static string N(string s) => s.Trim().Trim('"', '\'');
        a = N(a); b = N(b);
        if (Bool(a) is { } x && Bool(b) is { } y) return x == y;
        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var da) &&
            double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var db)) return Math.Abs(da - db) < 1e-9;
        return string.Equals(Regex.Replace(a, @"\s+", ""), Regex.Replace(b, @"\s+", ""), StringComparison.OrdinalIgnoreCase);
    }

    private static bool? Bool(string s) => s.ToLowerInvariant() switch
    {
        "true" or "on" or "yes" => true, "false" or "off" or "no" => false, _ => null,
    };

    private static (List<string> Lines, string Eol, bool FinalEol) Lines(string text)
    {
        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var finalEol = lines.Count > 0 && lines[^1].Length == 0;
        if (finalEol) lines.RemoveAt(lines.Count - 1);
        return (lines, eol, finalEol);
    }

    private static string Join(List<string> lines, string eol, bool finalEol) => string.Join(eol, lines) + (finalEol ? eol : "");

    // ------------------------------------------------------------------ INI
    private static PatchResult Ini(string text, Dictionary<string, string> changes)
    {
        var (lines, eol, fin) = Lines(text);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lastLineOfSection = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var section = "";
        lastLineOfSection[""] = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var l = IniLine.Parse(lines[i]);
            if (l.Kind == IniLineKind.Section) { section = l.Section; lastLineOfSection[section] = i; continue; }
            if (l.Kind != IniLineKind.Key) continue;
            lastLineOfSection[section] = i;
            var flat = IniLine.Flat(section, l.Key);
            if (!changes.TryGetValue(flat, out var nv)) continue;
            // the same-line comment keeps its own spacing (" ; x", "\t; x"); a value without one loses trailing blanks
            var comment = l.Comment != null ? lines[i][l.ValueEnd..] : "";
            lines[i] = lines[i][..l.ValueStart] + nv + comment;
            done.Add(flat);
        }
        // keys the file does not have yet: into their section (split at the last '.' when no existing section matches)
        foreach (var (flat, nv) in changes.Where(kv => !done.Contains(kv.Key)).ToList())
        {
            var sec = lastLineOfSection.Keys.Where(s => s.Length > 0 && flat.StartsWith(s + ".", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => s.Length).FirstOrDefault()
                ?? (flat.Contains('.') ? flat[..flat.LastIndexOf('.')] : "");
            var key = sec.Length > 0 ? flat[(sec.Length + 1)..] : flat;
            if (lastLineOfSection.TryGetValue(sec, out var at) && (at >= 0 || sec.Length == 0))
            {
                lines.Insert(at + 1, $"{key} = {nv}");
                foreach (var s in lastLineOfSection.Keys.ToList()) if (lastLineOfSection[s] > at) lastLineOfSection[s]++;
                lastLineOfSection[sec] = at + 1;
            }
            else
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add($"[{sec}]");
                lines.Add($"{key} = {nv}");
                lastLineOfSection[sec] = lines.Count - 1;
            }
            done.Add(flat);
        }
        return new PatchResult(Join(lines, eol, fin), done.ToList(), []);
    }

    // ------------------------------------------------------------------ TOML
    private static string TomlKeyPath(string keyText) =>
        string.Join(".", Regex.Matches(keyText, @"""((?:[^""\\]|\\.)*)""|'([^']*)'|([A-Za-z0-9_\-]+)")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value));

    private static string TomlValue(string oldValue, string nv)
    {
        var o = oldValue.Trim();
        if (o.StartsWith('"')) return "\"" + nv.Trim('"').Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        if (o.StartsWith('\'')) return "'" + nv.Trim('\'') + "'";
        if (o is "true" or "false") return Bool(nv) is { } b ? (b ? "true" : "false") : nv;
        return nv;
    }

    private static PatchResult Toml(string text, Dictionary<string, string> changes)
    {
        var (lines, eol, fin) = Lines(text);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var prefix = "";
        var arrayCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastLineOfTable = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [""] = -1 };
        var multi = 0; // open brackets of a multi-line array
        var inTriple = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (inTriple) { if (t.Contains("\"\"\"") || t.Contains("'''")) inTriple = false; continue; }
            if (multi > 0) { multi += t.Count(ch => ch == '[') - t.Count(ch => ch == ']'); continue; }
            if (t.Length == 0 || t[0] == '#') continue;
            if (t.StartsWith("[["))
            {
                var name = TomlKeyPath(t[2..t.IndexOf("]]", StringComparison.Ordinal)]);
                var n = arrayCounts.GetValueOrDefault(name);
                arrayCounts[name] = n + 1;
                prefix = $"{name}[{n}]";
                lastLineOfTable[prefix] = i;
                continue;
            }
            if (t[0] == '[') { prefix = TomlKeyPath(t[1..t.IndexOf(']')]); lastLineOfTable[prefix] = i; continue; }
            var eq = FindEquals(lines[i]);
            if (eq <= 0) continue;
            lastLineOfTable[prefix] = i;
            var flat = (prefix.Length > 0 ? prefix + "." : "") + TomlKeyPath(lines[i][..eq]);
            var after = lines[i][(eq + 1)..];
            var valStart = eq + 1 + (after.Length - after.TrimStart().Length);
            var (value, comment) = SplitComment(lines[i][valStart..], '#');
            if (value.TrimStart().StartsWith("\"\"\"") || value.TrimStart().StartsWith("'''")) { inTriple = !value.TrimEnd().EndsWith("\"\"\"", StringComparison.Ordinal) || value.Trim().Length == 3; }
            if (value.TrimStart().StartsWith('[')) multi = value.Count(ch => ch == '[') - value.Count(ch => ch == ']');
            if (!changes.TryGetValue(flat, out var nv)) continue;
            if (multi > 0 || inTriple) { problems.Add($"'{flat}' spans several lines - patch it by hand"); multi = 0; inTriple = false; continue; }
            lines[i] = lines[i][..valStart] + TomlValue(value, nv) + comment;
            done.Add(flat);
        }
        foreach (var (flat, nv) in changes.Where(kv => !done.Contains(kv.Key)).ToList())
        {
            var table = lastLineOfTable.Keys.Where(s => s.Length > 0 && flat.StartsWith(s + ".", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => s.Length).FirstOrDefault() ?? "";
            if (table.Contains('[') || problems.Any(p => p.Contains($"'{flat}'"))) { problems.Add($"'{flat}' is not in the file and cannot be added safely"); continue; }
            var key = table.Length > 0 ? flat[(table.Length + 1)..] : flat;
            var keyText = string.Join(".", key.Split('.').Select(p => Regex.IsMatch(p, "^[A-Za-z0-9_-]+$") ? p : "\"" + p + "\""));
            var val = Bool(nv) is { } b ? (b ? "true" : "false")
                : double.TryParse(nv, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? nv : "\"" + nv.Replace("\"", "\\\"") + "\"";
            var at = lastLineOfTable[table];
            lines.Insert(at + 1, $"{keyText} = {val}");
            foreach (var s in lastLineOfTable.Keys.ToList()) if (lastLineOfTable[s] > at) lastLineOfTable[s]++;
            lastLineOfTable[table] = at + 1;
            done.Add(flat);
        }
        return new PatchResult(Join(lines, eol, fin), done.ToList(), problems);
    }

    /// <summary>Position of the key/value '=' outside quotes (TOML keys may be quoted).</summary>
    private static int FindEquals(string line)
    {
        char? q = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (q != null) { if (c == q && (i == 0 || line[i - 1] != '\\')) q = null; continue; }
            if (c is '"' or '\'') q = c;
            else if (c == '=') return i;
            else if (c == '#') return -1;
        }
        return -1;
    }

    /// <summary>Value text and a trailing comment (outside quotes), comment keeping its leading spaces.</summary>
    private static (string Value, string Comment) SplitComment(string s, char mark)
    {
        char? q = null;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (q != null) { if (c == q && s[i - 1] != '\\') q = null; continue; }
            if (c is '"' or '\'') q = c;
            else if (c == mark && (i == 0 || char.IsWhiteSpace(s[i - 1])))
            {
                var start = i;
                while (start > 0 && char.IsWhiteSpace(s[start - 1])) start--;
                return (s[..start], s[start..]);
            }
        }
        return (s.TrimEnd(), s[s.TrimEnd().Length..]);
    }

    // ------------------------------------------------------------------ JSON
    private static PatchResult Json(string text, Dictionary<string, string> changes)
    {
        var problems = new List<string>();
        var docOpts = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var root = JsonNode.Parse(text, null, docOpts);
        if (root == null) return new PatchResult(text, [], ["empty JSON"]);
        if (Regex.IsMatch(text, @"(^|\s)//|/\*")) problems.Add("the original has comments; they are not kept in the patched copy");
        // leaves, flattened exactly like extraction (arrays of primitives are one leaf)
        var leaves = new Dictionary<string, (JsonNode? Parent, string? Prop, int Index)>(StringComparer.OrdinalIgnoreCase);
        void Walk(JsonNode? n, JsonNode? parent, string? prop, int index, string path)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var (k, v) in o.ToList()) Walk(v, o, k, -1, path.Length > 0 ? path + "." + k : k);
                    break;
                case JsonArray a when a.All(x => x is not (JsonObject or JsonArray)):
                    leaves[path] = (parent, prop, index);
                    break;
                case JsonArray a:
                    for (var i = 0; i < a.Count; i++) Walk(a[i], a, null, i, $"{path}[{i}]");
                    break;
                default:
                    leaves[path] = (parent, prop, index);
                    break;
            }
        }
        Walk(root, null, null, -1, "");
        var done = new List<string>();
        foreach (var (flat, nv) in changes)
        {
            if (leaves.TryGetValue(flat, out var at))
            {
                var old = at.Prop != null ? at.Parent![at.Prop] : ((JsonArray)at.Parent!)[at.Index];
                JsonNode? nn;
                try { nn = Typed(old, nv); }
                catch (Exception e) { problems.Add($"'{flat}': {e.Message}"); continue; }
                if (at.Prop != null) ((JsonObject)at.Parent!)[at.Prop] = nn;
                else ((JsonArray)at.Parent!)[at.Index] = nn;
                done.Add(flat);
                continue;
            }
            // a new key: only along plain object paths
            if (flat.Contains('[')) { problems.Add($"'{flat}' is not in the file (array paths are not added)"); continue; }
            var parts = flat.Split('.');
            var cur = root as JsonObject;
            for (var i = 0; i < parts.Length - 1 && cur != null; i++)
                cur = cur[parts[i]] as JsonObject ?? (cur[parts[i]] == null ? (JsonObject)(cur[parts[i]] = new JsonObject()) : null);
            if (cur == null) { problems.Add($"'{flat}' cannot be added (a value is in the way)"); continue; }
            cur[parts[^1]] = Typed(null, nv);
            done.Add(flat);
        }
        // keep the file's own indentation (e.g. SexLab exports indent by one space)
        var firstIndented = text.Replace("\r\n", "\n").Split('\n').Skip(1).FirstOrDefault(l => l.Length > 0 && char.IsWhiteSpace(l[0]));
        var indentChar = firstIndented != null && firstIndented[0] == '\t' ? '\t' : ' ';
        var indentSize = firstIndented == null ? 2 : Math.Clamp(firstIndented.Length - firstIndented.TrimStart().Length, 1, 8);
        var opts = new JsonSerializerOptions
        {
            WriteIndented = true, IndentCharacter = indentChar, IndentSize = indentSize,
            NewLine = text.Contains("\r\n") ? "\r\n" : "\n", // the file's own line ending, set once (never converted after)
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        var outText = root.ToJsonString(opts);
        // a byte-level check the key-level verify cannot see: no stray carriage returns
        if (outText.Contains("\r\r")) problems.Add("line endings came out doubled");
        if (text.TrimEnd().Length < text.Length && outText.TrimEnd().Length == outText.Length) outText += opts.NewLine;
        return new PatchResult(outText, done, problems);
    }

    /// <summary>The new value with the old value's JSON type (number / bool / string / array).</summary>
    private static JsonNode? Typed(JsonNode? old, string nv)
    {
        var s = nv.Trim();
        if (old is JsonArray || s.StartsWith('[')) return JsonNode.Parse(s) as JsonArray ?? throw new FormatException($"'{s}' is not a JSON array");
        if (old is JsonValue ov)
        {
            if (ov.TryGetValue<bool>(out _)) return Bool(s) is { } b ? JsonValue.Create(b) : throw new FormatException($"'{s}' is not true / false");
            if (ov.GetValueKind() == JsonValueKind.Number)
            {
                if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) throw new FormatException($"'{s}' is not a number");
                var oldText = ov.ToJsonString();
                return !oldText.Contains('.') && !oldText.Contains('e') && d == Math.Floor(d) && Math.Abs(d) < 9e15
                    ? JsonValue.Create((long)d) : JsonNumber.Float(d);
            }
            return JsonValue.Create(s.Trim('"'));
        }
        if (Bool(s) is { } nb) return JsonValue.Create(nb);
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return JsonValue.Create(l);
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var dd)) return JsonValue.Create(dd);
        return JsonValue.Create(s.Trim('"'));
    }

    // ------------------------------------------------------------------ YAML (block style)
    private static PatchResult Yaml(string text, Dictionary<string, string> changes, HashSet<string>? removals = null)
    {
        var (lines, eol, fin) = Lines(text);
        var problems = new List<string>();
        var done = new List<string>();
        var drop = new HashSet<int>();
        // stack of (indent, path) for open mappings / sequence items
        var stack = new List<(int Indent, string Path, bool IsKey)>();
        var seqCount = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var t = line.TrimStart();
            if (t.Length == 0 || t[0] == '#' || t.StartsWith("---") || t.StartsWith("...")) continue;
            var indent = line.Length - t.Length;
            var isItem = t.StartsWith("- ") || t == "-";
            // close what this line leaves; a list may sit at its key's own indentation ("key:" then "- item")
            while (stack.Count > 0 && (stack[^1].Indent > indent || stack[^1].Indent == indent && !(isItem && stack[^1].IsKey)))
                stack.RemoveAt(stack.Count - 1);
            var parent = stack.Count > 0 ? stack[^1].Path : "";
            if (isItem)
            {
                var n = seqCount.GetValueOrDefault(parent + "@" + indent);
                seqCount[parent + "@" + indent] = n + 1;
                var itemPath = $"{parent}[{n}]";
                var inner = t.Length > 1 ? t[2..] : "";
                var innerIndent = indent + 2;
                stack.Add((indent, itemPath, false));
                if (inner.Length == 0) continue;
                t = inner;
                indent = innerIndent;
                parent = itemPath;
            }
            var colon = KeyColon(t);
            if (colon < 0) continue;
            var key = t[..colon].Trim().Trim('"', '\'');
            var path = parent.Length > 0 ? parent + "." + key : key;
            var rest = t[(colon + 1)..];
            var (value, comment) = SplitComment(rest, '#');
            if (value.Trim().Length == 0)
            {
                if (removals?.Contains(path) == true) problems.Add($"'{path}' holds a block - remove it by hand");
                stack.Add((indent, path, true));
                continue;
            }
            if (removals?.Contains(path) == true && !isItem)
            {
                drop.Add(i);
                done.Add(path);
                continue;
            }
            if (!changes.TryGetValue(path, out var nv)) continue;
            if (value.TrimStart().StartsWith('[') || value.TrimStart().StartsWith('{') || value.Trim() is "|" or ">" or "|-" or ">-")
            {
                problems.Add($"'{path}' is a flow / block value - patch it by hand");
                continue;
            }
            var v0 = value.TrimStart();
            var lead = value[..(value.Length - v0.Length)];
            var formatted = v0.StartsWith('"') ? "\"" + nv.Trim('"').Replace("\"", "\\\"") + "\""
                : v0.StartsWith('\'') ? "'" + nv.Trim('\'').Replace("'", "''") + "'"
                : v0 is "true" or "false" ? (Bool(nv) is { } b ? (b ? "true" : "false") : nv) : nv;
            var keyPart = line[..(line.Length - t.Length)] + t[..(colon + 1)];
            lines[i] = keyPart + lead + formatted + comment;
            done.Add(path);
        }
        if (drop.Count > 0) lines = lines.Where((_, n) => !drop.Contains(n)).ToList();
        foreach (var k in changes.Keys.Where(k => !done.Contains(k, StringComparer.OrdinalIgnoreCase) && !problems.Any(p => p.Contains($"'{k}'"))).ToList())
        {
            // a new TOP-LEVEL scalar can be appended safely (flat settings files such as Acheron's); nested ones cannot
            var topLevelMapping = lines.Any(l => l.Length > 0 && !char.IsWhiteSpace(l[0]) && KeyColon(l) > 0) &&
                                  !lines.Any(l => l.TrimStart().StartsWith("- ") && l.Length - l.TrimStart().Length == 0);
            if (k.Contains('.') || k.Contains('[') || !topLevelMapping) { problems.Add($"'{k}' is not in the file (only top-level YAML keys are added)"); continue; }
            var nv = changes[k];
            var val = Bool(nv) is { } b ? (b ? "true" : "false")
                : double.TryParse(nv, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? nv : "\"" + nv.Replace("\"", "\\\"") + "\"";
            lines.Add($"{k}: {val}");
            done.Add(k);
        }
        return new PatchResult(Join(lines, eol, fin), done, problems);
    }

    /// <summary>The ':' that ends a mapping key (followed by a space or the end), outside quotes.</summary>
    private static int KeyColon(string t)
    {
        char? q = null;
        for (var i = 0; i < t.Length; i++)
        {
            var c = t[i];
            if (q != null) { if (c == q) q = null; continue; }
            if (c is '"' or '\'' && i == 0) q = c;
            else if (c == ':' && (i + 1 == t.Length || char.IsWhiteSpace(t[i + 1]))) return i;
            else if (c == '#' && i > 0 && char.IsWhiteSpace(t[i - 1])) return -1;
        }
        return -1;
    }
}
