using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Extract;

/// <summary>What an SKSE plugin DLL reveals without running it: the in-game UI frameworks it builds a menu with (SKSE Menu
/// Framework, PrismaUI, ImGui...), the settings files it names (it reads / writes them; the saved copy often lands in
/// another mod's folder or in overwrite), and how many UI-like strings it carries (labels of its menu - listed by
/// 'concord strings'). Settings a DLL menu writes are invisible to an MCM reading; this is where a map finds them.
/// Header: what the DLL declares to SKSE (SkseDll) - the S1 runtime check judges it against the game and SKSE versions.</summary>
public sealed record SksePluginInfo(string Path, long Size, List<string> Frameworks, List<string> SettingsFiles, int UiStrings,
    SkseDllHeader? Header = null);

public static partial class SksePluginExtractor
{
    private static readonly (string Marker, string Name)[] FrameworkMarkers =
    [
        ("SKSEMenuFramework", "in-game menu (SKSE Menu Framework)"),
        ("SKSE Menu Framework", "in-game menu (SKSE Menu Framework)"),
        ("PrismaUI", "PrismaUI web views"),
        ("ImGui", "ImGui window"),
        ("SkyrimNetPublicAPI", "SkyrimNet plugin API"),
        ("SkyrimNet", "talks to SkyrimNet"),
    ];

    [GeneratedRegex(@"[A-Za-z0-9_\-\. /\\]{2,80}\.(?:json|ini|toml|yaml|yml)\b", RegexOptions.IgnoreCase)] private static partial Regex SettingsRx();
    [GeneratedRegex(@"^[A-Z][A-Za-z0-9'%()\-/,.: ]{2,70}$")] private static partial Regex UiRx();

    public static List<SksePluginInfo> Extract(IEnumerable<OwnFile> files)
    {
        var list = new List<SksePluginInfo>();
        foreach (var f in files.Where(f => f.Rel.StartsWith("skse/plugins/") && f.Rel.EndsWith(".dll") && f.Rel.Count(c => c == '/') == 2))
        {
            if (f.Size > 200_000_000) continue;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(f.Full); } catch (IOException) { continue; }
            var strings = Strings(bytes);
            var frameworks = FrameworkMarkers.Where(m => strings.Any(s => s.Contains(m.Marker, StringComparison.Ordinal)))
                .Select(m => m.Name).Distinct().ToList();
            // "talks to SkyrimNet" is implied by the plugin API entry
            if (frameworks.Contains("SkyrimNet plugin API")) frameworks.Remove("talks to SkyrimNet");
            var stem = System.IO.Path.GetFileNameWithoutExtension(f.Rel);
            var settings = strings.SelectMany(s => SettingsRx().Matches(s).Select(m => m.Value.Trim().Replace('\\', '/')))
                .Where(s => !s.Contains('%') && !s.StartsWith('.') && !s.Contains("//"))
                .Select(s => s.TrimStart('/'))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
            list.Add(new SksePluginInfo(f.Rel, f.Size, frameworks, settings, strings.Count(IsUiString), SkseDll.Read(bytes)));
        }
        return list;
    }

    /// <summary>A string that reads like a menu label or tooltip: starts with a capital, mostly letters and spaces,
    /// at least two words; code identifiers, paths, format strings and C++ symbols are left out.</summary>
    public static bool IsUiString(string s) =>
        s.Contains(' ') && s == s.Trim() && UiRx().IsMatch(s) && !s.Contains("::") && !s.Contains("  ") &&
        s.Count(char.IsLetter) >= s.Length * 0.6 && Words(s) && !RuntimeRx().IsMatch(s) &&
        // the plugin's own log lines, not labels
        !LogStarts.Any(p => s.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] LogStarts = ["Failed to ", "Attempted to ", "Could not ", "Unable to ", "Error ", "Warning: ", "Loaded ", "Registered ", "Skipping ", "SEH: "];

    // messages the C++ runtime and its libraries compile into every DLL (MSVC STL, fmt / std::format, iostreams,
    // spdlog, Windows errors): never a menu label
    [GeneratedRegex(@"\b(exception|bad (allocation|cast|array new length|function call|locale name|variant access|optional access|weak ptr)|" +
                    @"format (string|specifier)|type specification|presentation type|modifier requires|argument index|argument not found|" +
                    @"pointer is null|is not an integer|negative (width|precision)|null entity|ref count|attempted to call|(manual|automatic) (argument )?indexing|too long|out of range|invalid string position|" +
                    @"invalid (argument|fill|type specifier|presentation type|utf-?8|handle)|precision (not allowed|specifier)|number is too big|" +
                    @"ios_?base|iostream|stream error|null pointer|assertion failed|failed (opening|to open) file|access violation|" +
                    @"operation not permitted|resource deadlock|unknown error|stack overflow|not enough (memory|space)|" +
                    @"broken pipe|address (already )?in use|connection (refused|reset|aborted)|no such (file|device|process))\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeRx();

    /// <summary>Mostly real words, two at least: letters with a vowel, cased like words ("Max", "distance", "HUD").
    /// Machine code read as text gives "Soul GemH", "Lcz Lcr", "E desk", "B fff".</summary>
    private static bool Words(string s)
    {
        var words = s.Split(' ').Select(w => w.Trim('.', ',', ':', '!', '?', '(', ')', '%', '\'')).ToList();
        var real = words.Count(w => w.Length >= 2 && w.All(c => char.IsLetter(c) || c is '-' or '\'') &&
                                    (w[1..].All(c => !char.IsUpper(c)) || w.All(c => !char.IsLower(c))) &&
                                    w.Any(c => "aeiouyAEIOUY".Contains(c)));
        // x64 code read as text: a word, then an instruction's prefix byte - REX.W 'H' (0x48) or REX.WR 'L' (0x4C) -
        // glued to a short capital: "Voice IDH", "Group IDL"
        var last = words[^1];
        if (last.Length is 3 or 4 && last.All(char.IsUpper) && last[^1] is 'H' or 'L' && !KnownCaps.Contains(last)) return false;
        return real >= 2 && real >= words.Count * 0.6;
    }

    private static readonly HashSet<string> KnownCaps = new(StringComparer.Ordinal) { "ALL", "CTRL", "URL", "DLL", "HTML", "XML", "NULL", "FULL" };

    /// <summary>Printable strings (4+ characters) of a binary, ASCII and UTF-16 LE, in file order, deduplicated.</summary>
    public static List<string> Strings(byte[] b, int min = 4)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        void Add(string s) { if (s.Length >= min && seen.Add(s)) list.Add(s); }
        var sb = new StringBuilder();
        foreach (var c in b)
        {
            if (c is >= 0x20 and < 0x7F) { sb.Append((char)c); continue; }
            Add(sb.ToString()); sb.Clear();
        }
        Add(sb.ToString()); sb.Clear();
        for (var i = 0; i + 1 < b.Length; i += 2)
        {
            if (b[i + 1] == 0 && b[i] is >= 0x20 and < 0x7F) { sb.Append((char)b[i]); continue; }
            Add(sb.ToString()); sb.Clear();
        }
        Add(sb.ToString());
        return list;
    }
}
