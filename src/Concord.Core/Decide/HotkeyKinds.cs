using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Decide;

/// <summary>More homes a key change outside the game is proven for (lane keys022):
///   - a load event in one script that calls another script, which registers the key again (LoadChain)
///   - a settings file a DLL keeps in its own folder under Data\SKSE (DllFolder), also when the mod's menu script asks that
///     DLL for the value (OnlyAsksItsDll)
///   - a file of defaults that names a user copy: the key goes into the user copy (UserCopy, Seed)
///   - a key MCM Helper has not saved yet, declared in the menu's own keybinds.json (Declared)
///   - a JsonUtil file whose key a script registers again at every load (JsonStore)</summary>
public sealed partial class HotkeyHomes
{
    public const string JsonStoreKind = "script-json";
    private static readonly Regex DllDir = new(@"^skse/(?!plugins/)[^/]+/[^/]+\.(ini|toml|ya?ml|json)$", RegexOptions.CultureInvariant);
    private static readonly Regex MenuEvent = new("^On(Option|KeyMap|Default|Slider|Menu|Input|Color|Select|Setting|Page)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // "Copy paste this file, name it `x_user.ini` to make sure updates don't overwrite your changes"
    private static readonly Regex CopyNote = new(@"\b(copy|overrid\w*|overwrit\w*|your (own )?(changes|settings))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex IniName = new(@"[\w\-]+(?:\.[\w\-]+)*\.ini\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly Dictionary<string, string?> _userCopy = new(StringComparer.Ordinal);

    private static Binding Unset(Binding b) => b with { Code = 0, KeyName = NoKey, OriginalCode = null };
    public const string NoKey = "no key", NotKnown = "not known";

    // ------------------------------------------------------------------ scripts that register a key at every load
    private static bool NamesLoad(byte[] bytes) => KeyHandlers.NamesKeyHandler(bytes) || Latin(bytes) is var t &&
        (t.Contains("onplayerloadgame", StringComparison.Ordinal) || t.Contains("ongamereload", StringComparison.Ordinal));

    /// <summary>The functions from a load event to RegisterForKey(id), or null. Every step runs with no check Concord cannot
    /// read; a call on another script goes by the type the code declares.</summary>
    public static List<(PexScript S, PexKeyFunction F)>? LoadChain(PexScript s, string id, Func<string, PexScript?>? get = null)
    {
        // a function of the script itself, else of the one it extends
        (PexScript S, PexKeyFunction F)? Find(PexScript? o, string name)
        {
            for (var up = 0; o != null && up < 5; up++, o = o.Parent is { Length: > 0 } p ? get?.Invoke(p) : null)
            {
                if (o.KeyFunctions.FirstOrDefault(x => x.State == null && x.Name.Equals(name, Oic)) is { } f) return (o, f);
                if (o.Functions.Any(x => string.IsNullOrEmpty(x.State) && x.Name.Equals(name, Oic))) return null;   // there, and it does nothing of the kind
            }
            return null;
        }
        List<(PexScript, PexKeyFunction)>? Walk((PexScript S, PexKeyFunction F)? at, int depth, HashSet<string> seen)
        {
            if (at is not var (o, f) || depth >= 6 || !seen.Add($"{o.Name}.{f.Name}")) return null;
            foreach (var st in f.Steps.Where(st => !st.Unknown && st.Guards.Count == 0))
            {
                if (id.Equals(st.Registers, Oic)) return [(o, f)];
                (PexScript, PexKeyFunction)? next = null;
                if (st.Calls is { } c) next = Find(o, c);
                else if (st.Other is { } other && get != null && other.LastIndexOf('.') is > 0 and var dot)
                    next = Find(other[..dot] == "parent" ? o.Parent is { } p ? get(p) : null : get(other[..dot]), other[(dot + 1)..]);
                if (next != null && Walk(next, depth + 1, seen) is { } rest) return [(o, f), .. rest];
            }
            return null;
        }
        foreach (var start in new[] { "OnGameReload", "OnPlayerLoadGame" })
            if (Walk(s.KeyFunctions.FirstOrDefault(f => f.State == null && f.Name.Equals(start, Oic)) is { } f ? (s, f) : null, 0, new(StringComparer.OrdinalIgnoreCase)) is { } chain) return chain;
        return null;
    }

    // ------------------------------------------------------------------ a DLL's own folder
    private static bool DllFolder(string rel) => DllDir.IsMatch(rel);

    /// <summary>The DLL names the folder as a path: "Data/SKSE/<folder>/".</summary>
    private static bool NamesFolder(string dll, string folder) => dll.Replace((char)92, '/').Contains($"skse/{folder}/", StringComparison.Ordinal);

    /// <summary>The script uses the setting's name only to ask or tell the mod's own DLL (native functions of the script
    /// itself), and tells it only from a menu event: nothing sets the key back at a load.</summary>
    public static bool OnlyAsksItsDll(PexScript s, string leaf)
    {
        if (s.Properties.Concat(s.Variables).Any(x => x.Name.Equals(leaf, Oic)) || s.Functions.Any(f => f.Name.Equals(leaf, Oic))) return false;
        var calls = s.Calls.Where(c => c.Args.Any(a => leaf.Equals(a.AsString, Oic))).ToList();
        var inCalls = calls.Sum(c => c.Args.Count(a => leaf.Equals(a.AsString, Oic)));
        return calls.Count > 0 && inCalls == s.FunctionStrings.Values.Sum(l => l.Count(x => x.Equals(leaf, Oic))) && calls.All(c =>
            (c.Class ?? (c.Target ?? "")) is var on && (on.Equals(s.Name, Oic) || on.Equals("self", Oic)) &&
            s.Functions.Any(f => f.Native && f.Name.Equals(c.Function, Oic)) &&
            (c.Function.StartsWith("Get", Oic) || MenuEvent.IsMatch(c.InFunction ?? "")));
    }

    // ------------------------------------------------------------------ defaults with a user copy
    private HotkeyHome Config(Binding b, string rel, string key)
    {
        if (JsonStore(b, rel, key) is { } json) return json;
        var user = UserCopy(rel);
        var defaults = user == null ? DefaultsOf(rel) : null;
        var home = ConfigFile(b, rel, key, user ?? defaults);
        if (user != null) return home with { File = home.CanChange ? user : rel, Falls = rel, Why = home.CanChange ? $"{home.Why} The file says your own values go into {Path.GetFileName(user)}, so an update of the mod does not touch them." : home.Why };
        return defaults != null ? home with { Falls = defaults } : home;
    }

    /// <summary>The user file a file of defaults names in its own comments, in the same folder.</summary>
    private string? UserCopy(string rel)
    {
        if (_userCopy.TryGetValue(rel, out var known)) return known;
        string? copy = null;
        if (rel.EndsWith(".ini", StringComparison.Ordinal) && Default.IsMatch(rel) && Under(rel) is { Loose: true } p && File.Exists(p.FullPath) && !SkyrimNet.SnFiles.ClosedFile(p.FullPath))
            copy = ExtractContext.ReadText(p).Split('\n').Take(60).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] is '#' or ';' && CopyNote.IsMatch(l))
                .SelectMany(l => IniName.Matches(l).Select(m => m.Value.ToLowerInvariant())).Where(n => n != Path.GetFileName(rel)).Distinct().ToList() is [var one] ? rel[..(rel.LastIndexOf('/') + 1)] + one : null;
        return _userCopy[rel] = copy;
    }

    private string? DefaultsOf(string rel)
    {
        if (!rel.EndsWith(".ini", StringComparison.Ordinal) || !rel.StartsWith("skse/", StringComparison.Ordinal)) return null;
        var folder = rel[..(rel.LastIndexOf('/') + 1)];
        return (_defaults ??= [.. v.Files.Keys.Where(f => f.StartsWith("skse/", StringComparison.Ordinal) && f.EndsWith(".ini", StringComparison.Ordinal) && Default.IsMatch(f))])
            .FirstOrDefault(f => f.StartsWith(folder, StringComparison.Ordinal) && UserCopy(f) == rel);
    }
    private List<string>? _defaults;

    /// <summary>What a file nobody has made yet starts from: the defaults it is a copy of; for keybinds.json an empty list,
    /// the way MCM Helper writes one.</summary>
    public byte[]? Seed(string rel) => rel == Keybinds ? Encoding.ASCII.GetBytes("{\n  \"version\": 1,\n  \"keybinds\": []\n}")
        : DefaultsOf(rel) is { } d && Under(d) is { Loose: true } p ? SkyrimNet.SnFiles.Bytes(p.FullPath) : null;

    /// <summary>One key can sit in a user file and in the defaults under it: the user file's row counts.</summary>
    private static List<HotkeyRow> OnePerKey(List<HotkeyRow> rows) =>
        rows.GroupBy(r => r.Home.CanChange && r.Home.Falls != null ? $"{r.Home.File}#{r.Home.Key}".ToLowerInvariant() : r.B.Setting.ToLowerInvariant() + "\0" + r.B.Mod)
            .SelectMany(g => g.First().Home is { CanChange: true, Falls: not null } h ? [g.FirstOrDefault(r => RelOf(r.B.Setting) == h.Falls) ?? g.First()] : g.ToList()).ToList();

    // ------------------------------------------------------------------ MCM Helper keys without an entry yet
    /// <summary>The menu's own keybinds.json declares this key, so MCM Helper listens to it once it has a number.</summary>
    private bool Declared(string menu, string id)
    {
        if (Winner($"mcm/config/{menu.ToLowerInvariant()}/keybinds.json") is not { } p) return false;
        try
        {
            using var d = JsonDocument.Parse(ExtractContext.ReadText(p), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return d.RootElement.TryGetProperty("keybinds", out var l) && l.ValueKind == JsonValueKind.Array &&
                l.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var i) && i.GetString() == id);
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { return false; }
    }

    // ------------------------------------------------------------------ JsonUtil files
    /// <summary>A key in a JsonUtil file ("int.name") that a script of the mod reads and registers again at every load.</summary>
    private HotkeyHome? JsonStore(Binding b, string rel, string key)
    {
        if (!rel.EndsWith(".json", StringComparison.Ordinal) || !rel.StartsWith("skse/plugins/", StringComparison.Ordinal) ||
            !key.StartsWith("int.", Oic) || key.IndexOf('.', 4) >= 0 || Default.IsMatch(rel) || Under(rel) is not { Loose: true }) return null;
        var name = key[4..];
        foreach (var script in Layers(rel, b.Mod).SelectMany(Scripts).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (store.Raw(script) is not { } raw || !NamesLoad(raw.Bytes) || store.Get(script) is not { } s || LoadChain(s, name, store.Get) is not { } chain) continue;
            var (last, f) = chain[^1];
            // the last function reads this name from a JSON file, and the script knows one JSON file only: this one
            var reads = last.Calls.Where(c => c.Args.Any(a => name.Equals(a.AsString, Oic)) && !c.Function.StartsWith("Set", Oic)).ToList();
            if (reads.Count == 0 || reads.Any(c => !"JsonUtil".Equals(c.Class, Oic))) continue;
            var files = last.Strings.Where(x => x.Contains('/') || x.Contains('\\') || x.EndsWith(".json", Oic)).Select(StoreFile).OfType<string>().Distinct().ToList();
            if (files is not [var only] || only != rel) continue;
            if (chain.Any(c => c.S.Calls.Any(x => c.F.Name.Equals(x.InFunction, Oic) && "JsonUtil".Equals(x.Class, Oic) && !x.Function.StartsWith("Get", Oic) &&
                    !x.Function.StartsWith("Has", Oic) && !x.Function.StartsWith("Is", Oic) && !x.Function.Equals("Load", Oic) && !x.Function.Equals("JsonExists", Oic)))) continue;
            return new(JsonStoreKind, true, rel, key, "dx", true, $"The script {last.Name} reads this file again at every load and registers the key.", InGame(b));
        }
        return null;
    }

    /// <summary>A JsonUtil file name as its Data path: it counts from StorageUtilData, ".json" may be left out.</summary>
    private static string? StoreFile(string name)
    {
        var parts = new List<string> { "skse", "plugins", "storageutildata" };
        foreach (var x in name.Replace('\\', '/').ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (x == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); }
            else if (x != ".") parts.Add(x);
        var rel = string.Join('/', parts);
        return rel.EndsWith(".json", StringComparison.Ordinal) ? rel : rel + ".json";
    }
}
