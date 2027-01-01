using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Concord.Core.Deps;

/// <summary>One thing LOOT's masterlist says about a plugin in this list. Kind: error | warn | say (LOOT's own messages),
/// requirement (a file the plugin needs is missing), incompatible (a file it cannot run with is present), dirty (this
/// exact version has ITMs / deleted references / deleted navmeshes), clean (this exact version was checked clean).
/// Checked is false when a condition used something Concord cannot read (it is shown, marked).</summary>
public sealed record LootFinding(string Kind, string Text, bool Checked = true);

public sealed class LootPlugin
{
    public string Plugin { get; set; } = "";
    public string Mod { get; set; } = "";
    public bool Active { get; set; }
    public string? Crc { get; set; }
    public List<string> Urls { get; set; } = [];
    public List<LootFinding> Findings { get; set; } = [];
    public int Itm { get; set; }
    public int Udr { get; set; }
    public int Nav { get; set; }
}

public sealed class LootReport
{
    public string Masterlist { get; set; } = "";
    public string? MasterlistDate { get; set; }
    public int Entries { get; set; }
    public int PluginsChecked { get; set; }
    public List<LootFinding> General { get; set; } = [];
    /// <summary>Only plugins LOOT says something about.</summary>
    public List<LootPlugin> Plugins { get; set; } = [];
}

/// <summary>LOOT's masterlist (stage S1 health, S4 facts): community knowledge per plugin version - messages, missing
/// requirements, incompatibilities, and dirty edits by exact CRC. Read from LOOT's own copy
/// (%LOCALAPPDATA%\LOOT\games\Skyrim Special Edition\masterlist.yaml, refreshed whenever LOOT runs); LOOT itself is never
/// started. Conditions are evaluated as LOOT documents them (loot-api conditions page) against the virtual Data folder
/// (loose files, as LOOT sees MO2's), the game folder ("../") and the active plugins. houseCARL's check is the other half:
/// findings computed from the files themselves (dangling references, missing masters); the two do not overlap.</summary>
public static class Loot
{
    public static string DefaultMasterlist(Instance? inst = null)
    {
        var games = Path.Combine(Util.UserFolders.LocalAppData(), "LOOT", "games");
        if (inst?.IsVr == true)
        {
            foreach (var name in new[] { "Skyrim VR", "SkyrimVR", "Skyrim Special Edition" })
            {
                var path = Path.Combine(games, name, "masterlist.yaml");
                if (File.Exists(path)) return path;
            }
            return Path.Combine(games, "Skyrim VR", "masterlist.yaml");
        }
        return Path.Combine(games, "Skyrim Special Edition", "masterlist.yaml");
    }

    private sealed record LootFile(string Name, string? Display, string? Condition);
    private sealed record LootMessage(string Type, string Text, string? Condition);
    private sealed record LootClean(uint Crc, string? Util, int Itm, int Udr, int Nav);
    private sealed class Entry
    {
        public string Name = "";
        public Regex? Pattern;
        public List<string> Urls = [];
        public List<LootMessage> Messages = [];
        public List<LootFile> Req = [];
        public List<LootFile> Inc = [];
        public List<LootClean> Dirty = [];
        public List<LootClean> Clean = [];
    }

    public static LootReport Check(string masterlist, Instance inst, VirtualData v, IReadOnlyList<PluginSummary> plugins, string crcCacheFile)
    {
        var report = new LootReport { Masterlist = masterlist };
        if (!File.Exists(masterlist)) return report;
        report.MasterlistDate = File.GetLastWriteTime(masterlist).ToString("yyyy-MM-dd");
        var (entries, general) = Parse(File.ReadAllText(masterlist));
        report.Entries = entries.Count;
        var crcs = new CrcCache(crcCacheFile);
        var env = new Env(inst, v, plugins, crcs);
        foreach (var m in general)
            if (env.Eval(m.Condition) is var r && r != false) report.General.Add(new LootFinding(m.Type, m.Text, r == true || m.Condition == null));

        var literal = entries.Where(e => e.Pattern == null).GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var patterns = entries.Where(e => e.Pattern != null).ToList();
        using var meter = Util.RunLog.Counting(null, "LOOT's notes: plugins checked", plugins.Count, "plugins");
        foreach (var p in plugins)
        {
            using var counted = meter.One();
            var matched = (literal.GetValueOrDefault(p.Name) ?? []).Concat(patterns.Where(e => e.Pattern!.IsMatch(p.Name))).ToList();
            report.PluginsChecked++;
            if (matched.Count == 0) continue;
            var lp = new LootPlugin { Plugin = p.Name, Mod = p.Layer, Active = p.Active };
            lp.Urls = matched.SelectMany(e => e.Urls).Distinct().ToList();
            void Add(string kind, string text, bool? cond) { if (cond != false) lp.Findings.Add(new LootFinding(kind, text, cond == true)); }
            foreach (var m in matched.SelectMany(e => e.Messages)) Add(m.Type, m.Text, m.Condition == null ? true : env.Eval(m.Condition));
            foreach (var f in matched.SelectMany(e => e.Req))
                if ((f.Condition == null ? true : env.Eval(f.Condition)) is var c && c != false && env.File(f.Name) == false)
                    Add("requirement", $"needs {f.Display ?? f.Name}, which is not installed", c);
            foreach (var f in matched.SelectMany(e => e.Inc))
                if ((f.Condition == null ? true : env.Eval(f.Condition)) is var c && c != false && p.Active && env.InUse(f.Name))
                    Add("incompatible", $"incompatible with {f.Display ?? f.Name}, which is installed", c);
            var dirty = matched.SelectMany(e => e.Dirty).ToList();
            var clean = matched.SelectMany(e => e.Clean).ToList();
            // SkyrimVR.esm is the game's own: nobody is told to clean it
            if ((dirty.Count > 0 || clean.Count > 0) && !p.Name.Equals(VirtualData.VrMaster, StringComparison.OrdinalIgnoreCase) && env.Crc(p.Name) is { } crc)
            {
                lp.Crc = $"0x{crc:X8}";
                if (dirty.FirstOrDefault(d => d.Crc == crc) is { } d)
                {
                    (lp.Itm, lp.Udr, lp.Nav) = (d.Itm, d.Udr, d.Nav);
                    var parts = new[] { (d.Itm, "identical-to-master records (ITM)"), (d.Udr, "deleted references (UDR)"), (d.Nav, "deleted navmeshes") }
                        .Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}");
                    Add("dirty", $"this version has {string.Join(", ", parts)}" +
                                 (d.Nav > 0 ? " - deleted navmeshes cannot be cleaned automatically; check the mod page for a fixed version" :
                                     $" - clean it with {d.Util ?? "xEdit"} (Quick Auto Clean)"), true);
                }
                else if (clean.Any(c => c.Crc == crc)) Add("clean", "this version was checked clean by LOOT's maintainers", true);
            }
            if (lp.Findings.Count > 0) report.Plugins.Add(lp);
        }
        crcs.Save();
        report.Plugins = report.Plugins.OrderBy(x => Rank(x)).ThenBy(x => x.Plugin, StringComparer.OrdinalIgnoreCase).ToList();
        return report;
    }

    private static int Rank(LootPlugin p) =>
        p.Findings.Any(f => f.Kind is "error" or "requirement" or "incompatible") ? 0 : p.Findings.Any(f => f.Kind is "warn" or "dirty") ? 1 : 2;

    // ---------- reading the masterlist ----------

    private static (List<Entry> Entries, List<LootMessage> General) Parse(string yaml)
    {
        var parser = new MergingParser(new Parser(new StringReader(yaml)));
        // an empty or comment-only masterlist (LOOT mid-download, a fresh install) is no document: nothing to say
        var root = new DeserializerBuilder().Build().Deserialize<Dictionary<object, object>?>(parser) ?? [];
        var entries = new List<Entry>();
        if (root.GetValueOrDefault("plugins") is List<object> list)
            foreach (var item in list.OfType<Dictionary<object, object>>())
            {
                var name = Str(item, "name");
                if (name == null) continue;
                var e = new Entry { Name = name };
                if (IsRegex(name)) e.Pattern = new Regex("^(?:" + name + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                e.Urls = Items(item.GetValueOrDefault("url")).Select(u => u is string s ? s : Str(u as Dictionary<object, object>, "link")).OfType<string>().ToList();
                e.Messages = Items(item.GetValueOrDefault("msg")).Select(Message).OfType<LootMessage>().ToList();
                e.Req = Items(item.GetValueOrDefault("req")).Select(FileRef).OfType<LootFile>().ToList();
                e.Inc = Items(item.GetValueOrDefault("inc")).Select(FileRef).OfType<LootFile>().ToList();
                e.Dirty = Items(item.GetValueOrDefault("dirty")).Select(Clean).OfType<LootClean>().ToList();
                e.Clean = Items(item.GetValueOrDefault("clean")).Select(Clean).OfType<LootClean>().ToList();
                entries.Add(e);
            }
        var general = Items(root.GetValueOrDefault("globals")).Select(Message).OfType<LootMessage>().ToList();
        return (entries, general);
    }

    /// <summary>LOOT: a name is a regular expression when it contains any of :\*?|</summary>
    private static bool IsRegex(string s) => s.IndexOfAny([':', '\\', '*', '?', '|']) >= 0;

    private static IEnumerable<object> Items(object? o) => o switch { List<object> l => l, null => [], _ => [o] };

    private static string? Str(Dictionary<object, object>? d, string key) => d?.GetValueOrDefault(key)?.ToString();

    private static LootMessage? Message(object o)
    {
        if (o is not Dictionary<object, object> d) return null;
        var text = d.GetValueOrDefault("content") switch
        {
            string s => s,
            List<object> l => l.OfType<Dictionary<object, object>>().FirstOrDefault(x => Str(x, "lang") is "en" or null) is { } en ? Str(en, "text") : null,
            _ => null,
        };
        if (text == null) return null;
        var subs = Items(d.GetValueOrDefault("subs")).Select(x => x.ToString() ?? "").ToList();
        for (var i = 0; i < subs.Count; i++) text = text.Replace("{" + i + "}", subs[i]).Replace($"%{i + 1}%", subs[i]);
        return new LootMessage(Str(d, "type") ?? "say", text, Str(d, "condition"));
    }

    private static LootFile? FileRef(object o) => o switch
    {
        string s => new LootFile(s, null, null),
        Dictionary<object, object> d when Str(d, "name") is { } n => new LootFile(n, Str(d, "display"), Str(d, "condition")),
        _ => null,
    };

    private static LootClean? Clean(object o)
    {
        if (o is not Dictionary<object, object> d || Str(d, "crc") is not { } c) return null;
        uint crc;
        try { crc = c.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToUInt32(c[2..], 16) : uint.Parse(c); }
        catch (FormatException) { return null; }
        static int N(Dictionary<object, object> d, string k) => int.TryParse(Str(d, k), out var n) ? n : 0;
        return new LootClean(crc, Str(d, "util"), N(d, "itm"), N(d, "udr"), N(d, "nav"));
    }

    // ---------- conditions ----------

    /// <summary>The world a condition is evaluated in. Three-valued: null = Concord cannot tell (shown, marked unchecked).</summary>
    private sealed class Env(Instance inst, VirtualData v, IReadOnlyList<PluginSummary> plugins, CrcCache crcs)
    {
        private readonly Dictionary<string, PluginSummary> _plugins = plugins.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool?> _memo = new(StringComparer.Ordinal);

        /// <summary>The file on disk for a LOOT path: "../x" in the game folder, anything else in the virtual Data folder
        /// (loose files only - LOOT does not look inside archives).</summary>
        private string? Disk(string path)
        {
            path = path.Replace('\\', '/');
            if (path.StartsWith("../"))
            {
                var full = Path.GetFullPath(Path.Combine(inst.GamePath, path[3..]));
                return System.IO.File.Exists(full) || Directory.Exists(full) ? full : null;
            }
            return v.Winner(path) is { Loose: true } w ? w.FullPath : null;
        }

        /// <summary>Files matching a regex path. LOOT: only the file name is a regex, '/' is the only separator (a backslash
        /// is a regex escape), the name is anchored at both ends.</summary>
        private IEnumerable<string> Matching(string path)
        {
            var slash = path.LastIndexOf('/');
            var dir = slash >= 0 ? path[..(slash + 1)] : "";
            var rx = new Regex("^(?:" + path[(slash + 1)..] + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (dir.StartsWith("../"))
            {
                var full = Path.GetFullPath(Path.Combine(inst.GamePath, dir[3..]));
                return Directory.Exists(full) ? Directory.GetFiles(full).Select(Path.GetFileName).Where(n => rx.IsMatch(n!)).Select(n => n!) : [];
            }
            var d = Paths.Norm(dir);
            return v.Files.Where(kv => kv.Value[^1].Loose && kv.Key.StartsWith(d, StringComparison.Ordinal) && kv.Key.IndexOf('/', d.Length) < 0
                                       && rx.IsMatch(kv.Key[d.Length..])).Select(kv => kv.Key);
        }

        public bool? File(string path) => IsRegex(path[(path.LastIndexOf('/') + 1)..]) ? Matching(path).Any() : Disk(path) != null || LooseDir(path);

        /// <summary>Is a file there that can clash: a plugin only when it is ticked (LOOT looks at it the same way), any other
        /// file when it is in the Data folder.</summary>
        public bool InUse(string path)
        {
            if (!IsRegex(path[(path.LastIndexOf('/') + 1)..])) return On(path);
            return path.StartsWith("../") ? Matching(path).Any() : Matching(path).Any(On); // names from the game folder come without the ../

            bool On(string file) => File(file) == true &&
                (Paths.Ext(file) is not (".esp" or ".esm" or ".esl") || file.StartsWith("../") || _plugins.GetValueOrDefault(file)?.Active == true);
        }

        private HashSet<string>? _looseDirs;

        /// <summary>libloot's file() is true for a folder too: one that holds a loose file of the virtual Data folder.</summary>
        private bool LooseDir(string path)
        {
            path = path.Replace('\\', '/');
            if (path.StartsWith("../")) return false; // Disk() already looked in the game folder
            _looseDirs ??= v.Files.Where(kv => kv.Value.Count > 0 && kv.Value[^1].Loose)
                .SelectMany(kv => Parents(kv.Key)).ToHashSet(StringComparer.Ordinal);
            return _looseDirs.Contains(Paths.Norm(path).TrimEnd('/'));
            static IEnumerable<string> Parents(string rel)
            {
                for (var i = rel.LastIndexOf('/'); i > 0; i = rel.LastIndexOf('/', i - 1)) yield return rel[..i];
            }
        }

        private bool Active(string name) => IsRegex(name)
            ? _plugins.Values.Any(p => p.Active && Regex.IsMatch(p.Name, "^(?:" + name + ")$", RegexOptions.IgnoreCase))
            : _plugins.TryGetValue(name, out var p) && p.Active;

        public uint? Crc(string path) => Disk(path) is { } full && System.IO.File.Exists(full) ? crcs.Get(full) : null;

        private string? Version(string path, bool product)
        {
            if (Disk(path) is not { } full || !System.IO.File.Exists(full)) return null;
            if (EspHeader.IsPlugin(full))
                return product ? null : PluginVersion(full);
            var info = FileVersionInfo.GetVersionInfo(full);
            return (product ? info.ProductVersion : info.FileVersion)?.Replace(", ", ".");
        }

        public bool? Eval(string? condition)
        {
            if (string.IsNullOrWhiteSpace(condition)) return true;
            if (_memo.TryGetValue(condition, out var cached)) return cached;
            bool? result;
            try { result = new ConditionParser(condition, this).Run(); }
            catch (Exception e) when (e is FormatException or ArgumentException or RegexParseException) { result = null; }
            _memo[condition] = result;
            return result;
        }

        public bool? Call(string fn, List<string> args)
        {
            string A(int i) => i < args.Count ? args[i] : throw new FormatException($"{fn}: argument {i + 1} missing");
            switch (fn)
            {
                case "file": case "readable": return File(A(0));
                case "active": return Active(A(0));
                case "many": return Matching(A(0)).Take(2).Count() == 2;
                case "many_active":
                    return _plugins.Values.Count(p => p.Active && Regex.IsMatch(p.Name, "^(?:" + A(0) + ")$", RegexOptions.IgnoreCase)) > 1;
                case "is_master": return _plugins.TryGetValue(A(0), out var pm) && pm.MasterFlag;
                case "is_executable":
                    return Disk(A(0)) is { } exe && System.IO.File.Exists(exe) && Path.GetExtension(exe).ToLowerInvariant() is ".exe" or ".dll";
                case "checksum":
                    return Crc(A(0)) is { } crc && crc == Convert.ToUInt32(A(1).StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? A(1)[2..] : A(1), 16);
                case "file_size":
                    return Disk(A(0)) is { } sized && System.IO.File.Exists(sized) && new FileInfo(sized).Length == long.Parse(A(1));
                case "version":
                case "product_version":
                {
                    // current order (path, operator, version); the deprecated one is (path, version, operator)
                    var (op, want) = IsOperator(A(1)) ? (A(1), A(2)) : (A(2), A(1));
                    var have = Version(A(0), fn == "product_version");
                    return have == null ? false : Compare(have, want) is var c && op switch
                    {
                        "==" => c == 0, "!=" => c != 0, "<" => c < 0, ">" => c > 0, "<=" => c <= 0, ">=" => c >= 0,
                        _ => throw new FormatException("operator " + op),
                    };
                }
                case "description_contains":
                    return Disk(A(0)) is { } plugin && EspHeader.IsPlugin(plugin) && Description(plugin) is { } desc &&
                           Regex.IsMatch(desc, A(1), RegexOptions.IgnoreCase);
                default:
                    return null; // filename_version and anything newer: not evaluated
            }
        }
    }

    private static bool IsOperator(string s) => s is "==" or "!=" or "<" or ">" or "<=" or ">=";

    /// <summary>LOOT's grammar: function calls joined by and / or / not with C precedence (not > and > or), parentheses.</summary>
    private sealed class ConditionParser(string text, Env env)
    {
        private int _i;

        public bool? Run()
        {
            var r = Or();
            Skip();
            if (_i != text.Length) throw new FormatException("trailing text in condition");
            return r;
        }

        private void Skip() { while (_i < text.Length && char.IsWhiteSpace(text[_i])) _i++; }

        private bool Word(string w)
        {
            Skip();
            if (string.CompareOrdinal(text, _i, w, 0, w.Length) == 0 && (_i + w.Length == text.Length || !char.IsLetter(text[_i + w.Length])))
            {
                _i += w.Length;
                return true;
            }
            return false;
        }

        private bool? Or()
        {
            var r = And();
            while (Word("or")) { var b = And(); r = r == true || b == true ? true : r == false && b == false ? false : null; }
            return r;
        }

        private bool? And()
        {
            var r = Not();
            while (Word("and")) { var b = Not(); r = r == false || b == false ? false : r == true && b == true ? true : null; }
            return r;
        }

        private bool? Not()
        {
            if (Word("not")) return Not() is { } x ? !x : null;
            Skip();
            if (_i < text.Length && text[_i] == '(')
            {
                _i++;
                var r = Or();
                Skip();
                if (_i >= text.Length || text[_i] != ')') throw new FormatException("missing )");
                _i++;
                return r;
            }
            var start = _i;
            while (_i < text.Length && (char.IsLetter(text[_i]) || text[_i] == '_')) _i++;
            var fn = text[start.._i];
            Skip();
            if (fn.Length == 0 || _i >= text.Length || text[_i] != '(') throw new FormatException("expected a function");
            _i++;
            var args = new List<string>();
            while (true)
            {
                Skip();
                if (_i < text.Length && text[_i] == ')') { _i++; break; }
                if (_i < text.Length && text[_i] == '"')
                {
                    var end = text.IndexOf('"', _i + 1);
                    if (end < 0) throw new FormatException("unterminated string");
                    args.Add(text[(_i + 1)..end]);
                    _i = end + 1;
                }
                else
                {
                    var s = _i;
                    while (_i < text.Length && text[_i] != ',' && text[_i] != ')') _i++;
                    args.Add(text[s.._i].Trim());
                }
                Skip();
                if (_i < text.Length && text[_i] == ',') _i++;
            }
            return env.Call(fn, args);
        }
    }

    /// <summary>LOOT's version order: release ids split on . or ,, compared numerically when both are numbers, else as
    /// lower-case text (letters after a number sort after it: 1.1A > 1.1); missing ids count as 0.</summary>
    public static int Compare(string a, string b)
    {
        static List<string> Ids(string v) =>
            Regex.Split(v.Trim().ToLowerInvariant().TrimStart('v'), @"[.,]\s*").Where(x => x.Length > 0).ToList();
        var x = Ids(a);
        var y = Ids(b);
        for (var i = 0; i < Math.Max(x.Count, y.Count); i++)
        {
            var p = i < x.Count ? x[i] : "0";
            var q = i < y.Count ? y[i] : "0";
            var pm = Regex.Match(p, @"^(\d*)(.*)$");
            var qm = Regex.Match(q, @"^(\d*)(.*)$");
            var pn = pm.Groups[1].Value.Length > 0 ? ulong.Parse(pm.Groups[1].Value) : 0;
            var qn = qm.Groups[1].Value.Length > 0 ? ulong.Parse(qm.Groups[1].Value) : 0;
            if (pn != qn) return pn.CompareTo(qn);
            var c = string.CompareOrdinal(pm.Groups[2].Value, qm.Groups[2].Value);
            if (c != 0) return Math.Sign(c);
        }
        return 0;
    }

    /// <summary>A plugin's description (the TES4 header's SNAM).</summary>
    private static string? Description(string plugin)
    {
        try
        {
            using var fs = File.OpenRead(plugin);
            var head = new byte[24];
            if (fs.Read(head, 0, 24) != 24 || Encoding.ASCII.GetString(head, 0, 4) != "TES4") return null;
            var size = BitConverter.ToInt32(head, 4);
            var data = new byte[size];
            if (fs.Read(data, 0, size) != size) return null;
            for (var i = 0; i + 6 <= size;)
            {
                var type = Encoding.ASCII.GetString(data, i, 4);
                var len = BitConverter.ToUInt16(data, i + 4);
                if (type == "SNAM") return Encoding.Latin1.GetString(data, i + 6, Math.Max(0, len - 1));
                i += 6 + len;
            }
        }
        catch (IOException) { }
        return null;
    }

    /// <summary>The version a plugin's description states ("Version: 1.2", "v1.2.3"), as LOOT reads it; null when none.</summary>
    private static string? PluginVersion(string plugin) =>
        Description(plugin) is { } d && Regex.Match(d, @"(?i)\b(?:version\s*[:.]?\s*|v\.?\s*)(\d+(?:[.,]\d+)*[a-z]?)") is { Success: true } m
            ? m.Groups[1].Value : null;

    /// <summary>CRC-32 by (path, size, modified time): only plugins the masterlist names a CRC for are read, once.</summary>
    private sealed class CrcCache(string file)
    {
        private sealed record Item(long Size, long Mtime, uint Crc);
        private readonly Dictionary<string, Item> _map =
            new(Json.Read<Dictionary<string, Item>>(file) ?? [], StringComparer.OrdinalIgnoreCase);
        private bool _dirty;

        public uint Get(string path)
        {
            var fi = new FileInfo(path);
            if (_map.TryGetValue(path, out var it) && it.Size == fi.Length && it.Mtime == fi.LastWriteTimeUtc.Ticks) return it.Crc;
            var crc = Crc32.File(path);
            _map[path] = new Item(fi.Length, fi.LastWriteTimeUtc.Ticks, crc);
            _dirty = true;
            return crc;
        }

        public void Save() { if (_dirty) Json.Write(file, _map); }
    }

    public static string Render(LootReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# LOOT masterlist findings").AppendLine();
        if (r.MasterlistDate == null) { sb.AppendLine($"No LOOT masterlist at {r.Masterlist} - run LOOT once so it downloads it."); return sb.ToString(); }
        sb.AppendLine($"Masterlist {r.Masterlist} ({r.MasterlistDate}; LOOT refreshes it whenever it runs), {r.Entries:N0} entries; " +
                      $"{r.PluginsChecked} plugins checked, {r.Plugins.Count} with something to say.").AppendLine();
        sb.AppendLine("Kinds: error / warn / say = LOOT's messages; requirement = a needed file is missing; incompatible = a file " +
                      "it cannot run with is installed; dirty = this exact version (by CRC) has records to clean; clean = this exact " +
                      "version was checked clean. (unchecked) = a condition used something Concord cannot read.").AppendLine();
        if (r.General.Count > 0)
        {
            sb.AppendLine("## General").AppendLine();
            foreach (var f in r.General) sb.AppendLine($"- {f.Kind}: {f.Text}{(f.Checked ? "" : " (unchecked)")}");
            sb.AppendLine();
        }
        foreach (var p in r.Plugins)
        {
            sb.AppendLine($"## {p.Plugin} - mod '{p.Mod}'{(p.Active ? "" : " (inactive)")}{(p.Crc != null ? $", CRC {p.Crc}" : "")}");
            foreach (var f in p.Findings) sb.AppendLine($"- {f.Kind}: {f.Text}{(f.Checked ? "" : " (unchecked)")}");
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
