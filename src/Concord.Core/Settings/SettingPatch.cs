using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Deliver;
using Concord.Core.Extract;

namespace Concord.Core.Settings;

/// <summary>Changes one value of a settings file and nothing else, as HotkeyPatch does for a key number: comments, order,
/// encoding and line ends stay, a value keeps its kind (a number stays a number, true/false stays true/false, quotes stay
/// quotes), and a result that does not read back as "this setting and no other" is refused. FISS's xml is changed in place.</summary>
public static class SettingPatch
{
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private const RegexOptions Rx = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    public static readonly HashSet<string> Formats = new(StringComparer.OrdinalIgnoreCase) { ".ini", ".json", ".toml", ".yaml", ".yml", ".xml" };

    private static string Ext(string rel) => Path.GetExtension(rel).ToLowerInvariant();

    /// <summary>Every setting of a file with its value as the file holds it. Throws what the format's reader throws.</summary>
    public static List<(string Key, string Value)> Values(string rel, byte[] bytes) => Ext(rel) switch
    {
        ".json" => HotkeyPatch.Leaves(bytes).Select(l => (l.Path, l.Text)).ToList(),
        ".xml" => Fiss(HotkeyPatch.Open(bytes).Text).Select(m => (m.Groups[1].Value, Unescape(m.Groups[2].Value))).ToList(),
        ".ini" => IniLines(HotkeyPatch.Open(bytes).Text).Select(l => (l.Flat, l.Ini.Value(l.Raw))).ToList(),
        _ => ConfigExtractor.Keys(Ext(rel), HotkeyPatch.Open(bytes).Text, lists: false).Select(k => (k.Key, k.Value)).ToList(),
    };

    /// <summary>The value as the file holds it, or null (no such key, or a file Concord cannot read).</summary>
    public static string? Read(string rel, byte[]? bytes, string key)
    {
        if (bytes == null) return null;
        try { return Values(rel, bytes).LastOrDefault(v => v.Key.Equals(key, Oic)).Value; }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>What to write for a wish: the new value in the old one's style. Problem = the file cannot take it; Note =
    /// it can, but it is worth a look.</summary>
    public static (string Value, string? Problem, string? Note) Styled(string rel, string key, string? old, string wish)
    {
        var w = wish.Trim();
        if (w.IndexOfAny(['\r', '\n', '\0']) >= 0) return (w, "A value is one line.", null);
        var o = old?.Trim() ?? "";
        var bare = o.Trim('"', '\'');
        var leaf = key[(key.LastIndexOfAny(['.', ':']) + 1)..];
        var ini = Ext(rel) == ".ini";
        if (Word(bare) is { } word)
        {
            if (SettingDecisions.Bool(w) is not { } on) return (w, $"This setting is {bare} now. It takes on or off.", null);
            var s = word switch { "yes" or "no" => on ? "yes" : "no", "on" or "off" => on ? "on" : "off", _ => on ? "true" : "false" };
            return (Cased(bare, s), null, null);
        }
        if (Number(bare) is { } was)
        {
            // 1 and 0 are also how many files say on and off
            if (Word(w) != null)
                return was is 0 or 1 ? (Like(bare, SettingDecisions.Bool(w) == true ? "1" : "0"), null, null) : (w, $"This setting is a number now ({bare}).", null);
            if (Number(w) is not { } n) return (w, $"This setting is a number now ({bare}); '{w}' is not.", null);
            if (bare.StartsWith("0x", Oic) != w.StartsWith("0x", Oic))
            {
                if (n != Math.Floor(n) || n is < 0 or > uint.MaxValue) return (w, "This setting is a whole number.", null);
                return (w.StartsWith("0x", Oic) ? ((long)n).ToString(CultureInfo.InvariantCulture) : bare[..2] + ((long)n).ToString("X" + (bare.Length - 2), CultureInfo.InvariantCulture), null, null);
            }
            var whole = !bare.Contains('.') && !bare.Contains('e', Oic);
            if (ini && Regex.IsMatch(leaf, "^b[A-Z]") && n is not (0 or 1)) return (w, "This setting takes 1 (on) or 0 (off).", null);
            if (whole && n != Math.Floor(n) && !bare.StartsWith("0x", Oic))
                return ini && Regex.IsMatch(leaf, "^[iu][A-Z]") || key.StartsWith("int.", Oic) ? (w, $"This setting is a whole number ({bare} now).", null)
                    : (w, null, "This setting was a whole number until now. Some mods do not take a decimal number here.");
            return (Like(bare, w), null, null);
        }
        if (o.Length == 0 && ini) return (w, null, null);
        if (w.Contains('"') && Ext(rel) != ".json") return (w, "Concord does not write quotation marks into this file.", null);
        // a text in yaml that would read as something else without quotes
        if (Ext(rel) is ".yaml" or ".yml" && o.Length > 0 && o[0] is not ('"' or '\'') && (Word(w) != null || Number(w) != null || w is "" or "~" or "null" || w.IndexOfAny([':', '#', '{', '}', '[', ']', '&', '*', '!', '|', '>', '\'', '%', '@', '`', ',']) >= 0 || w[0] is '-' or '?'))
            return ($"\"{w.Replace("\\", "\\\\")}\"", null, null);
        return (w, null, null);

        static string Like(string old, string n) => old.Contains('.') && !n.Contains('.') && !n.Contains('e', Oic) ? n + ".0" : n;
        static string Cased(string old, string s) => old.All(c => !char.IsLower(c)) ? s.ToUpperInvariant() : char.IsUpper(old[0]) ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    /// <summary>true/false/yes/no/on/off, or null. 1 and 0 are numbers.</summary>
    private static string? Word(string v) => v.Trim().ToLowerInvariant() is "true" or "false" or "yes" or "no" or "on" or "off" ? v.Trim().ToLowerInvariant() : null;

    public static double? Number(string? v)
    {
        var t = v?.Trim() ?? "";
        if (t.StartsWith("0x", Oic)) return long.TryParse(t[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var h) ? h : null;
        // C++ configs write 1.5f
        return double.TryParse(t.EndsWith('f') || t.EndsWith('F') ? t[..^1] : t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
    }

    /// <summary>Two values that mean the same in a settings file (1.0 = 1, True = true, "x" = x).</summary>
    public static bool Same(string? a, string? b) => a == b || a != null && b != null && ConfigPatcher.Equivalent(a, b);

    /// <summary>The file with the key set to a value that went through Styled. bytes null = there is no file yet (an ini, or
    /// PapyrusUtil's json when the mod keeps what the file does not hold). Throws InvalidOperationException when the change
    /// cannot be proven clean.</summary>
    public static byte[] Set(string rel, byte[]? bytes, string key, string value, bool add = false)
    {
        var name = Path.GetFileName(rel);
        if (key.Contains('[')) throw new InvalidOperationException($"{key} sits in a list, so Concord cannot name its line safely");
        if (bytes == null) return add ? Checked(rel, [], AddTo(rel, [], key, value), key, value) : throw new InvalidOperationException($"{name} is not there");
        List<(string Key, string Value)> all;
        try { all = Values(rel, bytes); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { throw new InvalidOperationException($"Concord cannot read {name}: {e.Message}"); }
        var hits = all.Count(v => v.Key.Equals(key, Oic));
        if (hits > 1) throw new InvalidOperationException($"{name} has the setting {key} {hits} times");
        if (hits == 0) return add ? Checked(rel, bytes, AddTo(rel, bytes, key, value), key, value) : throw new InvalidOperationException($"{name} has no setting {key} any more");
        var (text, encode) = HotkeyPatch.Open(bytes);
        byte[] after;
        switch (Ext(rel))
        {
            case ".json":
                var h = HotkeyPatch.Leaves(bytes).First(l => l.Path.Equals(key, Oic));
                after = [.. bytes[..h.Start], .. Encoding.UTF8.GetBytes(bytes[h.Start] == '"' ? Quoted(value) : value), .. bytes[(h.Start + h.Length)..]];
                break;
            case ".xml":
                var m = Fiss(text).First(x => x.Groups[1].Value.Equals(key, Oic)).Groups[2];
                after = encode(text[..m.Index] + Escape(value) + text[(m.Index + m.Length)..]);
                break;
            case ".ini":
                var l0 = IniLines(text).First(x => x.Flat.Equals(key, Oic));
                var q = l0.Ini.Value(l0.Raw) is { Length: >= 2 } r && r[0] == '"' && r[^1] == '"' ? "\"" : "";
                after = encode(text[..(l0.At + l0.Ini.ValueStart)] + q + value + q + text[(l0.At + l0.Ini.ValueEnd)..]);
                break;
            default: after = encode(Line(rel, text, key, value)); break;
        }
        return Checked(rel, bytes, after, key, value);
    }

    /// <summary>TOML and YAML: ConfigPatcher makes the change, and only the one changed line is taken over.</summary>
    private static string Line(string rel, string text, string key, string value)
    {
        var name = Path.GetFileName(rel);
        var r = ConfigPatcher.Patch(Ext(rel), text, new Dictionary<string, string> { [key] = value });
        if (r.Problems.Count > 0) throw new InvalidOperationException($"{name}: {r.Problems[0]}");
        var (a, b) = (HotkeyPatch.Lines(text), HotkeyPatch.Lines(r.Text).Select(l => l.Text).ToList());
        while (b.Count > a.Count && b[^1].Length == 0) b.RemoveAt(b.Count - 1);
        while (b.Count < a.Count && a[b.Count].Text.Length == 0) b.Add("");
        if (a.Count != b.Count) throw new InvalidOperationException($"{name}: the change would move other lines");
        var diff = Enumerable.Range(0, a.Count).Where(i => a[i].Text != b[i]).ToList();
        if (diff.Count > 1) throw new InvalidOperationException($"{name}: the change would touch {diff.Count} lines");
        if (diff.Count == 1) a[diff[0]] = (b[diff[0]], a[diff[0]].End);
        return string.Concat(a.Select(l => l.Text + l.End));
    }

    /// <summary>A setting the file does not hold yet: an ini line in its section, or "type"."key" in PapyrusUtil's json.</summary>
    private static byte[] AddTo(string rel, byte[] bytes, string key, string value)
    {
        if (Ext(rel) == ".ini") return HotkeyPatch.Added(bytes, key, value);
        var dot = key.IndexOf('.');
        if (Ext(rel) != ".json" || dot <= 0 || key[..dot] is not ("int" or "float" or "string")) throw new InvalidOperationException($"{Path.GetFileName(rel)} has no setting {key}");
        var (type, name) = (key[..dot], key[(dot + 1)..]);
        if (bytes.Length > 0) throw new InvalidOperationException($"{Path.GetFileName(rel)} has no setting {key} any more");
        var v = type == "string" ? Quoted(value) : value;
        return Encoding.UTF8.GetBytes($"{{\n   \"{type}\" : \n   {{\n      {Quoted(name)} : {v}\n   }}\n}}\n");
    }

    private static string Quoted(string s) => JsonSerializer.Serialize(s, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static byte[] Checked(string rel, byte[] before, byte[] after, string key, string value)
    {
        List<(string, string)> Others(byte[] b) => b.Length == 0 ? [] : Values(rel, b).Where(v => !v.Key.Equals(key, Oic)).ToList();
        var name = Path.GetFileName(rel);
        try
        {
            if (!Others(before).SequenceEqual(Others(after))) throw new InvalidOperationException($"{name}: the change would touch another setting");
        }
        catch (Exception e) when (e is JsonException or FormatException) { throw new InvalidOperationException($"{name} would not read any more: {e.Message}"); }
        if (Read(rel, after, key) is not { } got || !Same(got, value)) throw new InvalidOperationException($"{name}: {key} does not read back as {value}");
        return after;
    }

    // ------------------------------------------------------------------ ini lines with their place in the text
    private static List<(string Flat, IniLine Ini, string Raw, int At)> IniLines(string text)
    {
        var list = new List<(string, IniLine, string, int)>();
        var (section, at) = ("", 0);
        foreach (var (raw, end) in HotkeyPatch.Lines(text))
        {
            var l = IniLine.Parse(raw);
            if (l.Kind == IniLineKind.Section) section = l.Section;
            else if (l.Kind == IniLineKind.Key) list.Add((IniLine.Flat(section, l.Key), l, raw, at));
            at += raw.Length + end.Length;
        }
        return list;
    }

    // ------------------------------------------------------------------ FISS: <fiss><Header>..</Header><Data><key>value</key></Data></fiss>
    private static IEnumerable<Match> Fiss(string text)
    {
        var data = Regex.Match(text, @"<Data>(.*)</Data>", Rx | RegexOptions.Singleline).Groups[1];
        return data.Success ? new Regex(@"<([\w.\-]+)>([^<]*)</\1>", Rx).Matches(text, data.Index).TakeWhile(m => m.Index < data.Index + data.Length) : [];
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Unescape(string s) => s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'").Replace("&amp;", "&");
}
