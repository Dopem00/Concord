using System.Text;
using Concord.Core.Deps;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Extract;

/// <summary>A mod's own file (Data-relative, normalised) and its path on disk.</summary>
public sealed record OwnFile(string Rel, string Full, long Size);

/// <summary>Shared, read-only data every extractor may use.</summary>
public sealed class ExtractContext
{
    public required VirtualData Data { get; init; }
    /// <summary>Script name -> parent script name, for every winning script (to find SkyUI MCM configs by inheritance).</summary>
    public required Dictionary<string, string?> ScriptParents { get; init; }
    /// <summary>"$KEY" -> English text, from every winning Interface\Translations\*_english.txt.</summary>
    public required Dictionary<string, string> Translations { get; init; }

    private Dictionary<string, List<(string BehaviorDir, string ProjectName)>>? _projects;

    /// <summary>Behavior projects of an actor folder (e.g. "meshes/actors/canine"): each "behaviors*" folder directly
    /// under it, with the project name Pandora uses: "behaviors wolf" -> "wolf"; plain "behaviors" -> the project file
    /// (&lt;name&gt;project.hkx in the actor folder) that has no "behaviors &lt;name&gt;" folder of its own.</summary>
    public List<(string BehaviorDir, string ProjectName)> BehaviorProjects(string actorRoot)
    {
        if (_projects == null)
        {
            var map = new Dictionary<string, List<(string, string)>>(StringComparer.Ordinal);
            var dirs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var projectFiles = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var k in Data.Files.Keys)
            {
                if (!k.StartsWith("meshes/actors/")) continue;
                var b = k.IndexOf("/behaviors", StringComparison.Ordinal);
                if (b > 0)
                {
                    var root = k[..b];
                    var slash = k.IndexOf('/', b + 1);
                    if (slash > 0)
                        (dirs.TryGetValue(root, out var set) ? set : dirs[root] = []).Add(k[(b + 1)..slash]);
                }
                if (k.EndsWith("project.hkx"))
                {
                    var root = k[..k.LastIndexOf('/')];
                    var stem = Path.GetFileNameWithoutExtension(k);
                    (projectFiles.TryGetValue(root, out var set) ? set : projectFiles[root] = []).Add(stem[..^"project".Length]);
                }
            }
            foreach (var (root, set) in dirs)
            {
                var named = set.Where(d => d.StartsWith("behaviors ")).Select(d => d["behaviors ".Length..]).ToHashSet();
                var list = new List<(string, string)>();
                foreach (var d in set)
                {
                    string proj;
                    if (d.StartsWith("behaviors ")) proj = d["behaviors ".Length..];
                    else
                    {
                        var candidates = projectFiles.GetValueOrDefault(root)?.Where(p => !named.Contains(p)).ToList() ?? [];
                        proj = candidates.Count == 1 ? candidates[0] : "";
                    }
                    list.Add(($"{root}/{d}", proj));
                }
                map[root] = list;
            }
            _projects = map;
        }
        return _projects.GetValueOrDefault(actorRoot) ?? [];
    }

    public bool Wins(string mod, string rel) =>
        Data.Winner(rel) is { Loose: true } w && string.Equals(w.Layer, mod, StringComparison.OrdinalIgnoreCase);

    public string? WinnerLayer(string rel) => Data.Winner(rel)?.Layer;

    /// <summary>"mcm.installMode" -> English text, from the JSON string tables SKSE plugins ship
    /// (SeverActions_L10n.json: { "en": { "mcm.installMode": "..." } }) - the keys a native label function looks up.</summary>
    public Dictionary<string, string> StringTables { get; init; } = new(StringComparer.Ordinal);

    public string Tr(string? s) => s == null ? "" : s.StartsWith('$') ? Translate(Translations, s) : StringTables.GetValueOrDefault(s) ?? s;

    private static readonly System.Text.RegularExpressions.Regex Args = new(@"\{([^{}]*)\}");

    /// <summary>"$KEY" -> its text. SkyUI's parameter form "$KEY{a}{b}" is looked up as "$KEY{}{}" (the translation files
    /// carry the placeholders in the key: "$SKI_INFO1{}  Default: {}") and the arguments fill the "{}"s in order.</summary>
    public static string Translate(IReadOnlyDictionary<string, string> t, string s)
    {
        if (!s.StartsWith('$')) return s;
        if (t.TryGetValue(s, out var v)) return v;
        // a sentence used as its own key ("$Turn on or off loyal mood") that the mod's file lacks: the game shows the key;
        // the sentence is the readable form
        string Fallback() => s.Contains(' ') && !s.Contains('{') ? s[1..] : s;
        if (!s.Contains('{')) return Fallback();
        var args = Args.Matches(s).Select(m => m.Groups[1].Value).ToList();
        if (!t.TryGetValue(Args.Replace(s, "{}"), out var text)) return Fallback();
        var parts = text.Split("{}");
        var sb = new System.Text.StringBuilder(parts[0]);
        for (var k = 1; k < parts.Length; k++) sb.Append(k - 1 < args.Count ? args[k - 1] : "{}").Append(parts[k]);
        return sb.ToString();
    }

    public bool InheritsFrom(string script, string ancestor)
    {
        var seen = 0;
        var cur = script;
        while (cur != null && seen++ < 32)
        {
            if (cur.Equals(ancestor, StringComparison.OrdinalIgnoreCase)) return true;
            cur = ScriptParents.GetValueOrDefault(cur);
        }
        return false;
    }

    /// <summary>Framework base classes between SKI_ConfigBase and real menus (MCM_ConfigBase, iSUmConfigBase,
    /// zbfConfigBase...): any config script that another config script inherits from. They are not menus themselves.</summary>
    public required HashSet<string> ConfigBaseScripts { get; init; }

    public static ExtractContext Build(VirtualData v, DependencyGraph g)
    {
        var parents = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in g.Scripts) parents[s.Name] = s.Parent;
        var ctx0 = new ExtractContext
        {
            Data = v, ScriptParents = parents, Translations = LoadTranslations(v), StringTables = LoadStringTables(v),
            ConfigBaseScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };
        foreach (var s in g.Scripts)
            if (s.Parent != null && !s.Parent.Equals("SKI_ConfigBase", StringComparison.OrdinalIgnoreCase) &&
                ctx0.InheritsFrom(s.Parent, "SKI_ConfigBase"))
                ctx0.ConfigBaseScripts.Add(s.Parent);
        return ctx0;
    }

    public static Dictionary<string, string> LoadTranslations(VirtualData v)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // mods' string files first, then the game's own interface\translate_english.txt ("$Controls", "$Settings"... that
        // menus reuse without defining them)
        var files = v.Files.Where(kv => kv.Key.StartsWith("interface/translations/") && kv.Key.EndsWith("_english.txt"))
            .Concat(v.Files.Where(kv => kv.Key == "interface/translate_english.txt"));
        foreach (var (rel, provs) in files)
        {
            var w = provs[^1];
            try
            {
                // loose or archived (SkyUI's own strings live in SkyUI_SE.bsa)
                foreach (var line in ReadText(w).Split('\n'))
                {
                    if (line.Length == 0 || line[0] != '$') continue;
                    var tab = line.IndexOf('\t');
                    if (tab > 0) { map.TryAdd(line[..tab].Trim(), line[(tab + 1)..].TrimEnd('\r')); continue; }
                    // some files separate key and text with a space ("$HimboSkirtText Himbo Skirt"); read for display only
                    var sp = line.IndexOf(' ');
                    if (sp > 1) map.TryAdd(line[..sp], line[(sp + 1)..].Trim());
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or FileNotFoundException) { }
        }
        return map;
    }

    /// <summary>The English strings of the JSON string tables under SKSE\Plugins (a file named *l10n* / *locali[sz]ation* /
    /// *strings*, holding { "en": { key: text } } or { "english": ... }). Only dotted keys ("mcm.installMode"): a plain
    /// word could be a real label.</summary>
    public static Dictionary<string, string> LoadStringTables(VirtualData v)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rel, provs) in v.Files)
        {
            if (!rel.StartsWith("skse/plugins/") || !rel.EndsWith(".json") ||
                !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(rel), "l10n|locali[sz]ation|strings", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                continue;
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(ReadText(provs[^1])) is not System.Text.Json.Nodes.JsonObject root) continue;
                var en = root.FirstOrDefault(kv => kv.Key.Equals("en", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("english", StringComparison.OrdinalIgnoreCase)).Value
                    as System.Text.Json.Nodes.JsonObject;
                foreach (var (k, val) in en ?? [])
                    if (k.Contains('.') && !k.Contains(' ') && val is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var text))
                        map.TryAdd(k, text);
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { }
        }
        return map;
    }

    /// <summary>Skyrim translation files are usually UTF-16 LE with a BOM; some are UTF-8.</summary>
    public static string ReadText(string path) => Decode(File.ReadAllBytes(SkyrimNet.SnFiles.Openable(path)));

    /// <summary>The text of the copy a provider holds: a loose file, or an entry of a BSA (FullPath = the archive, Archive =
    /// the path inside it).</summary>
    public static string ReadText(Provider p) => Decode(ReadBytes(p));

    /// <summary>The bytes of the copy a provider holds, as ReadText finds it.</summary>
    public static byte[] ReadBytes(Provider p)
    {
        if (p.Loose) return File.ReadAllBytes(SkyrimNet.SnFiles.Openable(p.FullPath));
        if (SkyrimNet.SnFiles.IsClosed(p.Archive!)) throw new IOException(SkyrimNet.SnFiles.Closed);
        var bsa = Formats.Bsa.Open(p.FullPath);
        return bsa.Read(bsa.Find(p.Archive!) ?? throw new FileNotFoundException($"{p.Archive} not in {p.FullPath}"));
    }

    /// <summary>Text by byte-order mark (UTF-16 LE - translation files - or UTF-8), else UTF-8.</summary>
    public static string Decode(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        return Encoding.UTF8.GetString(b);
    }

    public static List<OwnFile> ListOwnFiles(string modDir)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var list = new List<OwnFile>();
        if (!Directory.Exists(modDir)) return list;
        foreach (var full in Directory.EnumerateFiles(modDir, "*", opts))
        {
            var rel = Paths.Norm(Path.GetRelativePath(modDir, full));
            if (rel == "meta.ini") continue;
            if (rel.EndsWith(".mohidden")) continue; // hidden in MO2 (fingerprints still count it: hiding is a change)
            list.Add(new OwnFile(rel, full, new FileInfo(full).Length));
        }
        return list;
    }
}
