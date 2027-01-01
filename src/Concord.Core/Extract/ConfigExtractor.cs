using System.Text.Json;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.Extract;

/// <summary>Config files a mod ships (INI / TOML / JSON / YAML) with every key flattened, so later stages can decide each
/// value. Data folders that are not settings (SkyrimNet's prompt library, models, web assets, StorageUtil save data,
/// animation lists, translations, SEQ, distributors...) are skipped.</summary>
public static class ConfigExtractor
{
    private const long MaxParseBytes = 512 * 1024;

    private static readonly string[] SkipPrefixes =
    [
        "skse/plugins/skyrimnet/library/", "skse/plugins/skyrimnet/models/", "skse/plugins/skyrimnet/assets/",
        "skse/plugins/skyrimnet/sql/", "skse/plugins/skyrimnet/external/", "skse/plugins/skyrimnet/prompts/",
        "skse/plugins/skyrimnet/overlay/", "skse/plugins/skyrimnet/screenshots/", "skse/plugins/skyrimnet/jsondata/",
        "skse/plugins/skyrimnet/config/actions/", "skse/plugins/skyrimnet/config/triggers/", "skse/plugins/skyrimnet/data/",
        "skse/plugins/skyrimnet/logs/", "interface/translations/", "meshes/", "textures/", "sound/", "seq/", "scripts/",
        "fomod/", "docs/", "source/", "nemesis_engine/", "pandora_engine/", "calientetools/", "skse/plugins/slanims/",
        "skse/plugins/sexlab/animations/", "skse/plugins/creatureframework/", "skse/plugins/slavetats/",
        "mcm/config/", // MCM Helper menus: see McmHelperExtractor
    ];

    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase) { ".ini", ".toml", ".json", ".yaml", ".yml" };

    public static IEnumerable<ConfigFileInfo> Extract(string mod, IReadOnlyList<OwnFile> files, ExtractContext ctx)
    {
        foreach (var f in files)
        {
            var ext = Path.GetExtension(f.Rel);
            if (!Exts.Contains(ext)) continue;
            if (SkipPrefixes.Any(p => f.Rel.StartsWith(p))) continue;
            if (SkyrimNet.SnFiles.IsClosed(f.Rel) || SkyrimNet.SnFiles.ClosedFile(f.Full)) continue; // there for passwords and keys: never opened
            if (f.Rel.EndsWith("_distr.ini") || f.Rel.EndsWith("_kid.ini") || f.Rel.StartsWith("skse/plugins/skypatcher/")) continue;
            if (f.Rel.Contains("/storageutildata/") && f.Size > MaxParseBytes) continue; // save-like data, not settings
            var wins = ctx.Wins(mod, f.Rel);
            ConfigKeys? keys = null;
            string? error = null;
            if (f.Size <= MaxParseBytes)
            {
                try
                {
                    keys = Keys(ext, ExtractContext.Decode(File.ReadAllBytes(f.Full)));   // asked above whether it may be opened
                }
                catch (Exception e) { error = e.GetType().Name + ": " + Secrets.Hide(e.Message); }
            }
            else error = $"not parsed: {f.Size:N0} bytes";
            yield return new ConfigFileInfo(f.Rel, ext.TrimStart('.').ToLowerInvariant(), f.Size, wins,
                wins ? null : ctx.WinnerLayer(f.Rel), keys?.Count ?? 0, keys, error);
        }
    }

    /// <summary>Every key of a config text, flattened exactly as extraction does (".ini" / ".toml" / ".json" / ".yaml").
    /// Delivery uses it to prove a patched file changed only the decided keys. What <see cref="Secrets"/> takes for a
    /// password or a key is replaced by <see cref="SecretValue"/>.</summary>
    /// <param name="lists">false: an INI key on several lines stays one key per line (the patcher counts them).</param>
    public static List<ConfigKey> Keys(string extension, string text, bool lists = true) => Mask(Raw(extension, text, lists));

    /// <summary>The same with nothing hidden: only to compare two texts, never to show or keep.</summary>
    internal static List<ConfigKey> Raw(string extension, string text, bool lists = true) => extension.ToLowerInvariant().TrimStart('.') switch
    {
        "ini" => Ini(text, lists),
        "toml" => Toml(text),
        "json" => JsonKeys(text),
        _ => Yaml(text),
    };

    public const string SecretValue = Secrets.Mask;

    /// <summary>A secret by its name alone. Where the value is known, ask with it: hotkeys and small numbers are none.</summary>
    public static bool IsSecret(string key) => Secrets.Is(key, null);

    /// <summary>A secret by its name or by the shape of its value: see <see cref="Secrets"/>.</summary>
    public static bool IsSecret(string key, string value) => Secrets.Is(key, value);

    /// <summary>The values of a config text that are passwords or keys, line by line, for <see cref="Secrets.Hide"/>. A text that
    /// cannot be read as its kind has none: the lines are then judged by themselves.</summary>
    public static List<string> SecretsIn(string extension, string text)
    {
        try
        {
            // with the notes beside them: people keep an old password in the comment
            var raw = Raw(extension, text, lists: false);
            var named = Names(raw.Select(k => (k.Key, k.Value)));
            return raw.Where(k => Secrets.Is(k.Key, k.Value.Length > 0 ? k.Value : null) || k.Value.Length > 0 && named(k.Key, k.Value))
                .SelectMany(k => (k.Help?.Split('\n') ?? []).Where(h => h.Trim().Length >= 4).Concat(k.Value is ['[', .., ']'] ? k.Value[1..^1].Split(", ").Append(k.Value).ToArray() : k.Value.Split('\n'))).Select(v => v.Trim().Trim('"', '\'')).Where(v => v.Length > 0)
                .Distinct(StringComparer.Ordinal).OrderByDescending(v => v.Length).ToList();
        }
        catch (Exception) { return []; }
    }

    /// <summary>Is this value a password by the name that stands beside it: {"id": "sPassword", "value": "x"}?</summary>
    internal static Func<string, string, bool> Names(IEnumerable<(string Key, string Value)> keys)
    {
        static (string Above, string Name) Cut(string key) => key.LastIndexOf('.') is >= 0 and var dot ? (key[..dot], key[(dot + 1)..]) : ("", key);
        // the last letter tells for nearly every setting that its name is none of these
        static bool Ends(string key, string letters) => key.Length > 0 && letters.Contains(char.ToLowerInvariant(key[^1]));
        var names = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (key, value) in keys)
            if (value.Length is > 0 and <= 200 && Ends(key, "deylgn") && Cut(key) is var (above, name) && name.ToLowerInvariant() is "id" or "name" or "key" or "label" or "setting" or "option" or "optionlabel")
                (names.TryGetValue(above, out var l) ? l : names[above] = []).Add(value);
        return (key, value) => names.Count > 0 && Ends(key, "eta") && Cut(key) is var (above, name) && name.ToLowerInvariant() is "value" or "default" or "text" or "data" or "current" or "valuetext" &&
                               names.TryGetValue(above, out var mine) && mine.Any(n => Secrets.Is(n, value));
    }

    /// <summary>The keys of a file as an older Concord stored them, with what counts as a password or a key now covered.</summary>
    internal static ConfigKeys? Covered(ConfigKeys? keys)
    {
        if (keys == null) return null;
        var was = keys.ToList();
        var now = Mask(was);
        return now.SequenceEqual(was) ? keys : now;
    }

    internal static List<ConfigKey> Mask(List<ConfigKey> keys)
    {
        var named = Names(keys.Select(k => (k.Key, k.Value)));
        // the rule is asked once for each setting and each comment: a long list has millions of them
        var secret = keys.ConvertAll(k => Secrets.Is(k.Key, k.Value.Length > 0 ? k.Value : null));
        // a comment above a password is the note of the settings below it too
        static string Own(string help) => help.StartsWith(GroupNote, StringComparison.Ordinal) ? help[GroupNote.Length..] : help;
        var old = keys.Where((k, i) => k.Help != null && secret[i]).Select(k => Own(k.Help!)).ToHashSet(StringComparer.Ordinal);
        var notes = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? Note(string help)
        {
            if (notes.TryGetValue(help, out var note)) return note;
            note = old.Contains(Own(help)) ? null : Secrets.Hide(help);
            return notes[help] = note != null && SkyrimNet.SnFiles.LooksSecret(note) ? SecretValue : note;
        }
        return keys.Select((k, i) =>
        {
            if (k.Help != null) k = k with { Help = Note(k.Help) };
            return k.Value.Length > 0 && (secret[i] || named(k.Key, k.Value)) ? k with { Value = SecretValue } : k;
        }).ToList();
    }

    private static List<ConfigKey> Ini(string text, bool lists = true)
    {
        var list = new List<ConfigKey>();
        var section = "";
        var notes = new Notes();
        foreach (var raw in text.Split('\n'))
        {
            var l = IniLine.Parse(raw);
            switch (l.Kind)
            {
                case IniLineKind.Blank: notes.Blank(); continue;
                case IniLineKind.Comment: notes.Comment(raw.Trim()); continue;
                case IniLineKind.Section: section = l.Section; notes.Reset(); continue;
                case IniLineKind.Other: notes.Reset(); continue;
            }
            list.Add(new ConfigKey(IniLine.Flat(section, l.Key), l.Value(raw), notes.ForKey(l.Key, l.Comment)));
        }
        return lists ? Repeated(list) : list;
    }

    /// <summary>A key the file writes more than once (TrueHUD's 16 "Race = ..." lines: a list the plugin reads line by
    /// line) is one key whose value is the list "[a, b, ...]", like a TOML array - never only its last line. Its note is
    /// the first line's, marked.</summary>
    private static List<ConfigKey> Repeated(List<ConfigKey> list)
    {
        if (list.Select(k => k.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == list.Count) return list;
        var groups = list.GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ConfigKey>();
        foreach (var k in list)
        {
            if (!done.Add(k.Key)) continue;
            var g = groups[k.Key];
            if (g.Count == 1) { result.Add(k); continue; }
            var help = g.Select(x => x.Help).FirstOrDefault(h => h != null);
            result.Add(k with
            {
                Value = "[" + string.Join(", ", g.Select(x => x.Value)) + "]",
                Help = $"(a list: the file sets this key {g.Count} times, one value per line)" + (help != null ? "\n" + help : ""),
            });
        }
        return result;
    }

    /// <summary>The comment block that documents a key: the comment lines directly above it, plus a same-line comment.
    /// A key with no comment of its own that directly follows a documented key (no blank line between) shares that block:
    /// as is when the block names it ("ComboKey=1 and ToggleKey=0xD2 is Left Shift + Insert"), else marked "(group note)"
    /// - a comment over a group of keys may describe only the first. Long blocks keep head and tail.</summary>
    /// <summary>Prefix of a note that was written above an earlier key of the same group (see Notes).</summary>
    public const string GroupNote = "(group note) ";

    private sealed class Notes
    {
        private static readonly System.Text.RegularExpressions.Regex Rule = new("^[-=*#~_ ]{3,}$");
        private static readonly System.Text.RegularExpressions.Regex Assignment = new(@"^[\w.:\[\]-]+\s*=");
        private readonly List<string> _block = [];
        private string? _last; // the previous key's note, while keys follow each other with no blank line between
        private string? _lastKey;

        public void Comment(string line) => _block.Add(line.TrimStart(';', '#', '/').Trim());

        /// <summary>A blank line inside a comment block is kept as a separator; a blank line between keys ends sharing.</summary>
        public void Blank() { if (_block.Count > 0) _block.Add(""); else _last = null; }

        public void Reset() { _block.Clear(); _last = null; _lastKey = null; }

        public string? ForKey(string key, string? inline)
        {
            // a block separated from the key by a blank line still describes it (examples, value lists); decorative
            // rules ("=====") do not
            // commented-out settings ("; Race = Skyrim.esm:0x0131F9 ; GiantRace") are switched-off values, not a description:
            // they document nothing, and later keys must not inherit them
            var lines = _block.Where(l => !Rule.IsMatch(l)).ToList();
            if (lines.Count > 0 && lines.Where(l => l.Length > 0).All(l => Assignment.IsMatch(l))) lines.Clear();
            var text = string.Join("\n", lines).Trim();
            var leaf = key.Contains('.') ? key[(key.LastIndexOf('.') + 1)..] : key;
            var repeat = string.Equals(key, _lastKey, StringComparison.OrdinalIgnoreCase);
            _lastKey = key;
            string? note;
            if (text.Length > 0) { note = text; _last = text; }
            // the same key again (a list written line by line): the first line's note is the key's note
            else if (repeat) note = null;
            else if (_last == null) note = null;
            // the block names this key too: it documents it ("ComboKey=1 and ToggleKey=0xD2 ...")
            else if (leaf.Length > 2 && _last.Contains(leaf, StringComparison.OrdinalIgnoreCase)) note = _last;
            // a comment over a group of keys - context, possibly about the first key only: marked so a reader can judge
            else note = GroupNote + _last;
            _block.Clear();
            if (inline is { Length: > 0 }) note = note == null ? inline : note + "\n" + inline;
            if (note is { Length: > 1200 }) note = note[..600] + "\n...\n" + note[^500..];
            return note;
        }
    }

    private static List<ConfigKey> Toml(string text)
    {
        var list = new List<ConfigKey>();
        var model = Tomlyn.Toml.ToModel(text);
        void Walk(object? o, string prefix)
        {
            switch (o)
            {
                case TomlTable t:
                    foreach (var (k, v) in t) Walk(v, prefix.Length > 0 ? prefix + "." + k : k);
                    break;
                case TomlTableArray ta:
                    for (var i = 0; i < ta.Count; i++) Walk(ta[i], $"{prefix}[{i}]");
                    break;
                case TomlArray a:
                    list.Add(new ConfigKey(prefix, "[" + string.Join(", ", a.Select(Scalar)) + "]"));
                    break;
                default:
                    list.Add(new ConfigKey(prefix, Scalar(o)));
                    break;
            }
        }
        // as the file writes it: TOML booleans are lower case, numbers use '.' whatever the PC's language
        static string Scalar(object? v) => v switch
        {
            null => "",
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => v.ToString() ?? "",
        };
        Walk(model, "");
        return WithNotes(list, () => TomlNotes(text));
    }

    private static List<ConfigKey> WithNotes(List<ConfigKey> keys, Func<Dictionary<string, string?>> notes)
    {
        Dictionary<string, string?> map;
        try { map = notes(); }
        catch (Exception) { return keys; } // comments are a bonus; an unusual layout never costs the keys
        return keys.Select(k => map.TryGetValue(k.Key, out var n) && n != null ? k with { Help = n } : k).ToList();
    }

    /// <summary>Comment notes of a TOML text by flattened key path ("table.key", "array[i].key").</summary>
    private static Dictionary<string, string?> TomlNotes(string text)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        var notes = new Notes();
        var table = "";
        var arrays = new Dictionary<string, int>(StringComparer.Ordinal);
        var depth = 0;           // open brackets of a multi-line array value
        var inString = false;    // inside a multi-line """ / ''' string
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (inString) { if (line.Contains("\"\"\"") || line.Contains("'''")) inString = false; continue; }
            if (depth > 0) { depth += Count(line, '[') - Count(line, ']'); continue; }
            if (line.Length == 0) { notes.Blank(); continue; }
            if (line[0] == '#') { notes.Comment(line); continue; }
            if (line.StartsWith("[[") && line.Contains("]]"))
            {
                var name = Unquote(line[2..line.IndexOf("]]", StringComparison.Ordinal)]);
                arrays[name] = arrays.GetValueOrDefault(name) + 1;
                table = $"{name}[{arrays[name] - 1}]";
                notes.Reset();
                continue;
            }
            if (line[0] == '[' && line.Contains(']'))
            {
                var name = Unquote(line[1..line.IndexOf(']')]);
                var parent = arrays.Keys.Where(a => name.StartsWith(a + ".", StringComparison.Ordinal)).OrderByDescending(a => a.Length).FirstOrDefault();
                table = parent == null ? name : $"{parent}[{arrays[parent] - 1}]{name[parent.Length..]}";
                notes.Reset();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0) { notes.Reset(); continue; }
            var key = Unquote(line[..eq]);
            var val = line[(eq + 1)..].Trim();
            string? inline = null;
            var hash = CommentStart(val);
            if (hash >= 0) { inline = val[(hash + 1)..].Trim(); val = val[..hash].TrimEnd(); }
            if (val.StartsWith("\"\"\"") || val.StartsWith("'''")) inString = val.Length < 6 || !(val.EndsWith("\"\"\"") || val.EndsWith("'''"));
            else if (val.StartsWith('[')) depth = Math.Max(0, Count(val, '[') - Count(val, ']'));
            map[table.Length > 0 ? table + "." + key : key] = notes.ForKey(key, inline);
        }
        return map;
    }

    /// <summary>Comment notes of a YAML text by flattened key path ("a.b", "list[i].key"), the paths the parser produces.</summary>
    private static Dictionary<string, string?> YamlNotes(string text)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        var notes = new Notes();
        var frames = new List<(int Indent, string Path, int Items)>();
        var blockIndent = -1; // inside a block scalar (key: | or >): lines indented deeper than this
        var keyRx = new System.Text.RegularExpressions.Regex("^(\"([^\"]*)\"|'([^']*)'|([^\\s:#'\"\\-][^:#]*?|-[^\\s:#][^:#]*?))\\s*:(\\s+(.*))?$");
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            var indent = line.Length - line.TrimStart(' ').Length;
            if (blockIndent >= 0)
            {
                if (trimmed.Length == 0 || indent > blockIndent) continue;
                blockIndent = -1;
            }
            if (trimmed.Length == 0) { notes.Blank(); continue; }
            if (trimmed[0] == '#') { notes.Comment(trimmed); continue; }
            if (trimmed is "---" or "...") { notes.Reset(); frames.Clear(); continue; }
            var content = trimmed;
            if (content.StartsWith("- ") || content == "-")
            {
                // a sequence item: number it under the key that owns the sequence
                frames.RemoveAll(f => f.Indent > indent);
                if (frames.Count == 0) { notes.Reset(); continue; }
                var owner = frames[^1];
                frames[^1] = owner with { Items = owner.Items + 1 };
                var itemPath = $"{owner.Path}[{owner.Items}]";
                content = content.Length > 1 ? content[2..].TrimStart() : "";
                var inner = indent + (trimmed.Length - trimmed[1..].TrimStart().Length);
                frames.Add((indent + 1, itemPath, 0));
                if (content.Length == 0 || !keyRx.IsMatch(content)) { notes.Reset(); continue; }
                indent = inner;
            }
            var m = keyRx.Match(content);
            if (!m.Success) { notes.Reset(); continue; }
            frames.RemoveAll(f => f.Indent >= indent);
            var key = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value.Trim();
            var path = frames.Count > 0 ? frames[^1].Path + "." + key : key;
            var val = m.Groups[6].Success ? m.Groups[6].Value.Trim() : "";
            string? inline = null;
            var hash = CommentStart(val);
            if (hash >= 0) { inline = val[(hash + 1)..].Trim(); val = val[..hash].TrimEnd(); }
            map[path] = notes.ForKey(key, inline);
            if (val.Length == 0) frames.Add((indent, path, 0));
            else if (val[0] is '|' or '>') blockIndent = indent;
        }
        return map;
    }

    private static int Count(string s, char c) => s.Count(x => x == c);

    private static string Unquote(string s)
    {
        s = s.Trim();
        return string.Join(".", s.Split('.').Select(p => p.Trim().Trim('"', '\'')));
    }

    /// <summary>Index of the '#' that starts a same-line comment (a '#' outside quotes, after a space), or -1.</summary>
    private static int CommentStart(string v)
    {
        char? q = null;
        for (var i = 0; i < v.Length; i++)
        {
            var ch = v[i];
            if (q != null) { if (ch == q && (i == 0 || v[i - 1] != '\\')) q = null; continue; }
            if (ch is '"' or '\'') q = ch;
            else if (ch == '#' && (i == 0 || char.IsWhiteSpace(v[i - 1]))) return i;
        }
        return -1;
    }

    private static List<ConfigKey> JsonKeys(string text)
    {
        var list = new List<ConfigKey>();
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        void Walk(JsonElement e, string prefix)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject()) Walk(p.Value, prefix.Length > 0 ? prefix + "." + p.Name : p.Name);
                    break;
                case JsonValueKind.Array:
                    var i = 0;
                    var items = e.EnumerateArray().ToList();
                    if (items.All(x => x.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)))
                        list.Add(new ConfigKey(prefix, "[" + string.Join(", ", items.Select(x => x.ToString())) + "]"));
                    else foreach (var x in items) Walk(x, $"{prefix}[{i++}]");
                    break;
                default:
                    list.Add(new ConfigKey(prefix, e.ToString()));
                    break;
            }
        }
        Walk(doc.RootElement, "");
        return list;
    }

    private static List<ConfigKey> Yaml(string text)
    {
        var list = new List<ConfigKey>();
        var ys = new YamlStream();
        ys.Load(new StringReader(text));
        void Walk(YamlNode n, string prefix)
        {
            switch (n)
            {
                case YamlMappingNode m:
                    foreach (var (k, v) in m.Children) Walk(v, prefix.Length > 0 ? prefix + "." + k : k.ToString());
                    break;
                case YamlSequenceNode s:
                    if (s.Children.All(c => c is YamlScalarNode))
                        list.Add(new ConfigKey(prefix, "[" + string.Join(", ", s.Children.Select(c => ((YamlScalarNode)c).Value)) + "]"));
                    else for (var i = 0; i < s.Children.Count; i++) Walk(s.Children[i], $"{prefix}[{i}]");
                    break;
                case YamlScalarNode sc:
                    list.Add(new ConfigKey(prefix, sc.Value ?? ""));
                    break;
            }
        }
        foreach (var d in ys.Documents) Walk(d.RootNode, "");
        return WithNotes(list, () => YamlNotes(text));
    }
}
