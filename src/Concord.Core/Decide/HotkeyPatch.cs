using System.Globalization;
using System.Text;
using System.Text.Json;
using Concord.Core.Deliver;
using Concord.Core.Extract;

namespace Concord.Core.Decide;

/// <summary>Changes one key number in a settings file and nothing else: every other byte stays (comments, order, encoding,
/// line ends). INI, TOML and YAML go through ConfigPatcher and only the one changed line is taken over; in JSON only the
/// value's own bytes are replaced. A result that does not read back as "this key and no other" is refused.</summary>
public static class HotkeyPatch
{
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private static readonly JsonReaderOptions Loose = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    internal sealed record Leaf(string Path, string Text, int Start, int Length);

    /// <summary>The value as the file holds it, or null (no such key, or a file Concord cannot read).</summary>
    public static string? Read(string rel, byte[] bytes, string key) => Last(rel, bytes, key, ConfigExtractor.Keys);

    /// <summary>The same where the name of the key looks like a password's: only to compare with what Concord wrote, never to show.</summary>
    internal static string? Held(string rel, byte[] bytes, string key) => Last(rel, bytes, key, ConfigExtractor.Raw);

    private static string? Last(string rel, byte[] bytes, string key, Func<string, string, bool, List<ConfigKey>> keys)
    {
        try
        {
            if (IsJson(rel)) return JsonPath(bytes, key) is { } path ? Leaves(bytes).LastOrDefault(x => x.Path.Equals(path, Oic))?.Text : null;
            return keys(Path.GetExtension(rel), Open(bytes).Text, false).LastOrDefault(k => k.Key.Equals(key, Oic))?.Value;
        }
        catch (Exception e) when (Settings.SettingPatch.Unreadable(e)) { return null; }
    }

    /// <summary>The file with the key set to a number. bytes null = there is no file yet (an ini only: MCM Helper takes a
    /// file that holds just this key). Throws InvalidOperationException when the change cannot be proven clean. known = a key
    /// Concord wrote or found there before (SettingPatch.Set).</summary>
    public static byte[] Set(string rel, byte[]? bytes, string key, int code, bool known = false)
    {
        var (name, ini) = (Path.GetFileName(rel), Path.GetExtension(rel).Equals(".ini", Oic));
        if (bytes == null) return ini ? Insert([], key, code) : throw new InvalidOperationException($"{name} is not there");
        Whole(rel, bytes);
        if (IsJson(rel)) return SetJson(rel, bytes, key, code);
        if (Held(rel, bytes, key) is not { } old) return ini ? Insert(bytes, key, code) : InsertBeside(rel, bytes, key, code) ?? throw new InvalidOperationException($"{name} has no place for the key {key}");
        var (text, encode) = Open(bytes);
        var r = ConfigPatcher.Patch(Path.GetExtension(rel), text, new Dictionary<string, string> { [key] = Styled(old, code) }, known: known);
        if (r.Problems.Count > 0) throw new InvalidOperationException($"{name}: {r.Problems[0]}");
        // the patcher may write other line ends, or one more at the end: only the changed line is taken
        var (a, b) = (Lines(text), Lines(r.Text).Select(l => l.Text).ToList());
        while (b.Count > a.Count && b[^1].Length == 0) b.RemoveAt(b.Count - 1);
        while (b.Count < a.Count && a[b.Count].Text.Length == 0) b.Add("");
        if (a.Count != b.Count) throw new InvalidOperationException($"{name}: the change would move other lines");
        var diff = Enumerable.Range(0, a.Count).Where(i => a[i].Text != b[i]).ToList();
        if (diff.Count > 1) throw new InvalidOperationException($"{name}: the change would touch {diff.Count} lines");
        if (diff.Count == 1) a[diff[0]] = (b[diff[0]], a[diff[0]].End);
        return Checked(rel, bytes, encode(string.Concat(a.Select(l => l.Text + l.End))), key, code);
    }

    /// <summary>The new number in the old one's style: 0x2A stays hex, 47.0 stays a decimal number.</summary>
    public static string Styled(string? old, int code)
    {
        var o = old?.Trim().Trim('"', '\'') ?? "";
        if (o.StartsWith("0x", Oic))
            return o[..2] + code.ToString((o.Skip(2).Any(c => c is >= 'a' and <= 'f') ? "x" : "X") + (o.Length - 2), CultureInfo.InvariantCulture);
        var n = code.ToString(CultureInfo.InvariantCulture);
        var dot = o.IndexOf('.');
        return dot > 0 && o[(dot + 1)..].All(c => c == '0') ? n + o[dot..] : n;
    }

    internal static bool IsJson(string rel) => Path.GetExtension(rel).Equals(".json", Oic);

    /// <summary>The text and the way back to the very same bytes: UTF-16 and UTF-8 with their marks, plain UTF-8, else one
    /// byte per character (an old code page: its letters pass through untouched).</summary>
    internal static (string Text, Func<string, byte[]> Encode) Open(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return (Encoding.Unicode.GetString(b, 2, b.Length - 2), t => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(t)]);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
        {
            var (text, encode) = Open(b[3..]);
            return (text, t => [0xEF, 0xBB, 0xBF, .. encode(t)]);
        }
        try { return (new UTF8Encoding(false, true).GetString(b), t => Encoding.UTF8.GetBytes(t)); }
        catch (DecoderFallbackException) { return (Encoding.Latin1.GetString(b), t => Encoding.Latin1.GetBytes(t)); }
    }

    internal static List<(string Text, string End)> Lines(string t)
    {
        var l = new List<(string, string)>();
        var from = 0;
        for (var i = 0; i < t.Length; i++)
        {
            if (t[i] is not ('\n' or '\r')) continue;
            var end = t[i] == '\r' && i + 1 < t.Length && t[i + 1] == '\n' ? 2 : 1;
            l.Add((t[from..i], t.Substring(i, end)));
            i += end - 1;
            from = i + 1;
        }
        if (from < t.Length) l.Add((t[from..], ""));
        return l;
    }

    /// <summary>Adds a key the ini does not hold: after its section's last key, or in a new section at the end.</summary>
    private static byte[] Insert(byte[] bytes, string key, int code) => Checked("x.ini", bytes, Added(bytes, key, code.ToString(CultureInfo.InvariantCulture)), key, code);

    internal static byte[] Added(byte[] bytes, string key, string value)
    {
        var (text, encode) = Open(bytes);
        var dot = key.LastIndexOf('.');
        var (section, name) = dot > 0 ? (key[..dot], key[(dot + 1)..]) : ("", key);
        var lines = Lines(text);
        var end = lines.Where(l => l.End.Length > 0).GroupBy(l => l.End).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "\r\n";
        var parsed = lines.Select(l => IniLine.Parse(l.Text)).ToList();
        var keys = lines.Where((_, i) => parsed[i].Kind == IniLineKind.Key).ToList();
        var line = name + (keys.Count > 0 && keys.Count(k => k.Text.Contains(" =")) * 2 < keys.Count ? "=" : " = ") + value;
        if (lines.Count > 0 && lines[^1].End.Length == 0) lines[^1] = (lines[^1].Text, end);
        var at = section.Length == 0 ? 0 : parsed.FindIndex(p => p.Kind == IniLineKind.Section && p.Section.Equals(section, Oic)) + 1;
        if (section.Length > 0 && at == 0)
        {
            if (lines.Count > 0 && lines[^1].Text.Trim().Length > 0) lines.Add(("", end));
            lines.Add(($"[{section}]", end));
            lines.Add((line, end));
        }
        else
        {
            var to = at;
            for (var i = at; i < parsed.Count && parsed[i].Kind != IniLineKind.Section; i++) if (parsed[i].Kind == IniLineKind.Key) to = i + 1;
            lines.Insert(to, (line, end));
        }
        return encode(string.Concat(lines.Select(l => l.Text + l.End)));
    }

    /// <summary>Adds a key a YAML file does not hold yet: one more line behind a key of the same group. null = the file has
    /// no such group.</summary>
    public static byte[]? InsertBeside(string rel, byte[] bytes, string key, int code)
    {
        if (Path.GetExtension(rel).ToLowerInvariant() is not (".yaml" or ".yml")) return null;
        var (text, encode) = Open(bytes);
        var (group, name) = (key[..(key.LastIndexOf('.') + 1)], key[(key.LastIndexOf('.') + 1)..]);
        var beside = ConfigExtractor.Keys(Path.GetExtension(rel), text, lists: false).Select(k => k.Key)
            .Where(k => k.StartsWith(group, Oic) && k.IndexOf('.', group.Length) < 0).Select(k => k[group.Length..]).Reverse().ToList();
        var lines = Lines(text);
        var end = lines.FirstOrDefault(l => l.End.Length > 0).End ?? "\n";
        foreach (var b in beside)
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                var t = lines[i].Text;
                var indent = t[..(t.Length - t.TrimStart(' ').Length)];
                if (!t[indent.Length..].StartsWith(b + ":", StringComparison.Ordinal)) continue;
                var now = lines.ToList();
                now[i] = (t, end);
                now.Insert(i + 1, ($"{indent}{name}: {code.ToString(CultureInfo.InvariantCulture)}", lines[i].End));
                // a line of that name in another group, or a text over several lines: the check says no, and the next one is tried
                try { return Checked(rel, bytes, encode(string.Concat(now.Select(l => l.Text + l.End))), key, code); }
                catch (InvalidOperationException) { }
            }
        return null;
    }

    private static byte[] SetJson(string rel, byte[] bytes, string key, int code)
    {
        var name = Path.GetFileName(rel);
        List<Leaf> hits;
        try { hits = JsonPath(bytes, key) is { } path ? Leaves(bytes).Where(l => l.Path.Equals(path, Oic)).ToList() : []; }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new InvalidOperationException($"{name} cannot be read as JSON: {e.Message}"); }
        if (hits.Count == 0 && key.StartsWith("keybinds:", Oic)) return AddKeybind(rel, bytes, key, code);
        if (hits.Count == 0) throw new InvalidOperationException($"{name} has no key {key} any more");
        if (hits.Count > 1) throw new InvalidOperationException($"{name} has the key {key} {hits.Count} times");
        var h = hits[0];
        var value = Styled(h.Text, code);
        if (bytes[h.Start] == '"') value = $"\"{value}\"";
        return Checked(rel, bytes, [.. bytes[..h.Start], .. Encoding.ASCII.GetBytes(value), .. bytes[(h.Start + h.Length)..]], key, code);
    }

    /// <summary>A key MCM Helper has not saved yet: one more entry at the end of the "keybinds" list, the way MCM Helper
    /// writes them.</summary>
    private static byte[] AddKeybind(string rel, byte[] bytes, string key, int code)
    {
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var r = new Utf8JsonReader(bytes.AsSpan(bom), Loose);
        var (after, found) = (-1, false);   // after = behind the last entry, or behind the [
        while (!found && r.Read())
        {
            if (r.TokenType != JsonTokenType.PropertyName || r.CurrentDepth != 1 || r.GetString() != "keybinds" || !r.Read() || r.TokenType != JsonTokenType.StartArray) continue;
            after = (int)r.BytesConsumed + bom;
            while (r.Read() && !(r.TokenType == JsonTokenType.EndArray && r.CurrentDepth == 1)) after = (int)r.BytesConsumed + bom;
            found = true;
        }
        if (!found) throw new InvalidOperationException($"{Path.GetFileName(rel)} has no list of keys");
        var first = !Leaves(bytes).Any(l => l.Path.StartsWith("keybinds[", Oic));
        var bar = key.IndexOf('|');
        var line = bytes.AsSpan().IndexOf((byte)'\r') >= 0 ? "\r\n" : "\n";
        string[] entry = [first ? "" : ",", "    {", $"      \"keycode\": {code.ToString(CultureInfo.InvariantCulture)},", $"      \"modName\": {JsonSerializer.Serialize(key[9..bar])},",
            $"      \"id\": {JsonSerializer.Serialize(key[(bar + 1)..])}", "    }"];
        return Checked(rel, bytes, [.. bytes[..after], .. Encoding.UTF8.GetBytes(string.Join(line, entry)), .. first ? Encoding.UTF8.GetBytes(line + "  ") : [], .. bytes[after..]], key, code);
    }

    /// <summary>"keybinds:MOD|ID" as the place of that entry's number in keybinds.json; any other key as it is.</summary>
    private static string? JsonPath(byte[] bytes, string key)
    {
        if (!key.StartsWith("keybinds:", Oic)) return key;
        var bar = key.IndexOf('|');
        var (mod, id) = (key[9..bar], key[(bar + 1)..]);
        var entries = Leaves(bytes).Where(l => l.Path.StartsWith("keybinds[", Oic)).GroupBy(l => l.Path[..(l.Path.IndexOf(']') + 1)]);
        return entries.Where(g => g.Any(l => l.Path.Equals(g.Key + ".modName", Oic) && l.Text.Equals(mod, Oic)) && g.Any(l => l.Path.Equals(g.Key + ".id", Oic) && l.Text.Equals(id, Oic)))
            .Select(g => g.Key + ".keycode").FirstOrDefault();
    }

    /// <summary>Every value of a JSON file with its path as extraction writes it ("a.b[0].c") and its own bytes.</summary>
    internal static List<Leaf> Leaves(byte[] bytes)
    {
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var r = new Utf8JsonReader(bytes.AsSpan(bom), Loose);
        var list = new List<Leaf>();
        var stack = new Stack<(string Path, int Index)>();   // Index -1 = an object
        var name = "";
        string Here()
        {
            if (stack.Count == 0) return "";
            var (p, i) = stack.Pop();
            stack.Push((p, i < 0 ? i : i + 1));
            return i >= 0 ? $"{p}[{i}]" : p.Length > 0 ? p + "." + name : name;
        }
        while (r.Read())
            switch (r.TokenType)
            {
                case JsonTokenType.PropertyName: name = r.GetString() ?? ""; break;
                case JsonTokenType.StartObject: stack.Push((Here(), -1)); break;
                case JsonTokenType.StartArray: stack.Push((Here(), 0)); break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray: stack.Pop(); break;
                default:
                    var (start, end) = ((int)r.TokenStartIndex + bom, (int)r.BytesConsumed + bom);
                    list.Add(new Leaf(Here(), r.TokenType == JsonTokenType.String ? r.GetString()! : Encoding.UTF8.GetString(bytes, start, end - start), start, end - start));
                    break;
            }
        return list;
    }

    /// <summary>A file whose text does not lead back to its own bytes (half a letter at its end) would lose them.</summary>
    internal static void Whole(string rel, byte[] b)
    {
        var (text, encode) = Open(b);
        if (!encode(text).AsSpan().SequenceEqual(b)) throw new InvalidOperationException($"{Path.GetFileName(rel)}: the file's text is damaged, and a change would lose more of it");
    }

    private static byte[] Checked(string rel, byte[] before, byte[] after, string key, int code)
    {
        Whole(rel, before);
        List<(string Key, string Value)> Others(byte[] b)
        {
            var own = IsJson(rel) ? JsonPath(b, key) : key;
            var all = IsJson(rel) ? Leaves(b).Select(l => (l.Path, l.Text)) : ConfigExtractor.Raw(Path.GetExtension(rel), Open(b).Text, lists: false).Select(k => (k.Key, k.Value));
            // a keybinds.json entry that was not there before comes with its own names
            var added = own != null && key.StartsWith("keybinds:", Oic) && JsonPath(before, key) == null ? own[..(own.IndexOf(']') + 1)] + "." : null;
            return all.Where(k => !k.Item1.Equals(own, Oic) && (added == null || !k.Item1.StartsWith(added, Oic))).ToList();
        }
        if (!Others(before).SequenceEqual(Others(after))) throw new InvalidOperationException($"{Path.GetFileName(rel)}: the change would touch another setting");
        if (Held(rel, after, key) is not { } got || Hotkeys.ParseCode(got.Trim('\'')) != code)
            throw new InvalidOperationException($"{Path.GetFileName(rel)}: the key does not read back as {code}");
        return after;
    }
}
