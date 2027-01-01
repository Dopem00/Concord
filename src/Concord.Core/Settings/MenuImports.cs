using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Util;

namespace Concord.Core.Settings;

/// <summary>One value a menu's import reads. Key = as the config reader flattens the file ("int.curfewenabled"); Target =
/// the script variable or global it goes into, cleaned (MenuImports.Clean), which is how an option of the menu finds it.</summary>
public sealed record ImportKey(string Key, string Target, string Type);

/// <summary>A settings file a SkyUI menu reads.
///   Format        jsonutil (PapyrusUtil json) | fiss (FISS xml) | mcm (MCM Helper's settings file)
///   Files         Data-relative, lower-case; '*' stands for a part the script builds (a profile number)
///   Button        the option that runs the import, as the menu shows it; null = not found
///   OnLoad        the menu reads the file by itself at every load, whatever its options say
///   KeepsMissing  a value the file does not hold stays as it is, so a file with one single key is safe to import</summary>
public sealed record MenuImport(string Mod, string Script, string Menu, string Format, List<string> Files, string? Button, bool OnLoad, bool KeepsMissing,
    List<ImportKey> Keys);

/// <summary>Finds the import of a SkyUI menu in its decompiled source: the functions that read at least three values from
/// one file (straight, through the menu's own ImportInt("key", value) helpers, or through FISS or MCM Helper), the option
/// that runs them, and which variable each value lands in. ModCatalog's MenuFile knows only the files a menu WRITES with a
/// literal path in the same call; this reads the other direction, for the settings page.</summary>
public static class MenuImports
{
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private const RegexOptions Rx = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private sealed record Line(string Text, bool Guarded);
    private sealed class Func
    {
        public string? State;
        public string Name = "";
        public List<string> Params = [];
        public List<Line> Body = [];
        public string Full => State == null ? Name : $"{State}.{Name}";
    }

    private sealed record Helper(bool Reads, string Type, int Key, int File, string FileText, int Value);
    private sealed record Hit(Func In, bool Reads, string Type, List<string> Files, string Key, string Target, bool Keeps);

    private static readonly Regex Head = new(@"^\s*(?:[\w\[\]]+\s+)?(?:function|event)\s+(\w+)\s*\((.*)\)", Rx);
    private static readonly Regex Json = new(@"\bjsonutil\.(Set|Get)(Path)?(Int|Float|String)Value\s*\(", Rx);
    private static readonly Regex Fiss = new(@"\b\w+\.(save|load)(Int|Float|String|Bool)\s*\(", Rx);
    private static readonly Regex FissFile = new(@"\b\w+\.begin(Load|Save)\s*\(", Rx);
    private static readonly Regex Mcm = new(@"\bmcm\.(Set|Get)ModSetting(Int|Float|String|Bool)\s*\(", Rx);
    private static readonly Regex ImportWords = new(@"\bimport|\bload\b.*\b(settings?|profile|preset|config\w*|file)\b|\b(settings?|profile|preset|config\w*)\b.*\bload\b", Rx);
    // "if the file is there" is no option of the menu
    private static readonly Regex FileGuard = new(@"jsonutil\.|exists|isgood|\bload\(", Rx);

    /// <summary>Every import of the menus 'concord menus' decompiled (cache\decompiled\script\hash).</summary>
    public static List<MenuImport> Read(IEnumerable<DecompiledMenu> menus, string decompiledDir) => menus.AsParallel().AsOrdered().SelectMany(m =>
    {
        var dir = Path.Combine(decompiledDir, m.Script, m.Hash);
        if (!Directory.Exists(dir) || Directory.GetFiles(dir, "*.psc").FirstOrDefault() is not { } psc) return [];
        try { return Of(m.Mod, m.Menu, File.ReadAllText(psc)); }
        catch (IOException) { return []; }
    }).ToList();

    public static List<MenuImport> Of(string mod, McmMenu menu, string source)
    {
        var (funcs, vars) = Parse(source);
        var hits = Hits(funcs, vars);
        var list = new List<MenuImport>();
        foreach (var g in hits.Where(h => h.Reads && h.Files.Count > 0).GroupBy(h => (Format: h.Type.Split(':')[0], Files: string.Join("|", h.Files))))
        {
            // a function that reads fewer than three values does bookkeeping; one that writes the file too is its export
            var by = g.GroupBy(h => h.In).Where(x => x.Select(h => h.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 3).ToList();
            var writers = hits.Where(h => !h.Reads && h.Files.Intersect(g.First().Files).Any()).Select(h => h.In).ToHashSet();
            if (by.Any(x => !writers.Contains(x.Key))) by = by.Where(x => !writers.Contains(x.Key)).ToList();
            if (by.Count == 0) continue;
            var readers = by.Select(x => x.Key).ToList();
            var read = by.SelectMany(x => x).ToList();
            var keys = read.GroupBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
                .Select(k => new ImportKey(k.Key, k.Select(h => h.Target).FirstOrDefault(t => t.Length > 0) ?? "", k.First().Type.Split(':')[1])).ToList();
            list.Add(new MenuImport(mod, menu.Script ?? menu.Name, menu.DisplayName ?? menu.Name, g.Key.Format, g.First().Files,
                Button(menu, funcs, readers), OnLoad(funcs, readers), g.Key.Format == "jsonutil" && read.All(h => h.Keeps), keys));
        }
        return list;
    }

    /// <summary>What an expression stands for, without casts, brackets and the way a global is read or written:
    /// "(Debt.GetValue() as int)", "Debt.SetValueInt()" and "Debt" are one thing.</summary>
    public static string Clean(string? expr)
    {
        var s = Regex.Replace(expr ?? "", @"\bas\s+\w+", "", Rx);
        s = Regex.Replace(s, @"\.(Get|Set)(ValueInt|Value)\b|\.Value$|\bself\.", "", Rx);
        return Regex.Replace(s, @"[\s()]+", "").ToLowerInvariant();
    }

    // ------------------------------------------------------------------ the source
    private static (List<Func>, Dictionary<string, List<string>>) Parse(string source)
    {
        var funcs = new List<Func>();
        var vars = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? state = null;
        Func? f = null;
        var guards = new Stack<bool>();
        foreach (var raw in Regex.Replace(source.Replace("\r\n", "\n"), @"\\[ \t]*\n", " ").Split('\n'))
        {
            var line = NoComment(raw).Trim();
            if (line.Length == 0) continue;
            if (f == null)
            {
                if (Regex.Match(line, @"^(?:auto\s+)?state\s+(\w+)", Rx) is { Success: true } st) state = st.Groups[1].Value;
                else if (line.Equals("endstate", Oic)) state = null;
                else if (Head.Match(line) is { Success: true } h)
                {
                    if (Regex.IsMatch(line, @"\)\s*(global\s+)?native\b", Rx)) continue;
                    f = new Func { State = state, Name = h.Groups[1].Value,
                        Params = Args(line, line.IndexOf('(')).Select(p => Regex.Match(p, @"^\s*[\w\[\]]+\s+(\w+)").Groups[1].Value).ToList() };
                    guards.Clear();
                }
                else if (Regex.Match(line, @"^string\s+(?:property\s+)?(\w+)\s*=\s*(.+?)(?:\s+(?:auto|autoreadonly|hidden|conditional)\b.*)?$", Rx) is { Success: true } v)
                    Add(v.Groups[1].Value, v.Groups[2].Value);
                continue;
            }
            if (Regex.IsMatch(line, @"^end(function|event)\b", Rx)) { funcs.Add(f); f = null; continue; }
            if (Regex.IsMatch(line, @"^end(if|while)\b", Rx)) { if (guards.Count > 0) guards.Pop(); continue; }
            if (Regex.IsMatch(line, @"^else", Rx) && guards.Count > 0) { guards.Pop(); guards.Push(true); }
            f.Body.Add(new Line(line, guards.Contains(true)));
            if (Regex.IsMatch(line, @"^(if|while)\b", Rx)) guards.Push(!FileGuard.IsMatch(line));
            if (Regex.Match(line, @"^(?:string\s+)?(\w+)\s*=\s*([^=].*)$", Rx) is { Success: true } a && !f.Params.Contains(a.Groups[1].Value, StringComparer.OrdinalIgnoreCase))
                // a local of its own; the decompiler declares it once and may fill it further down
                Add(line.StartsWith("string ", Oic) || vars.ContainsKey($"{f.Full}/{a.Groups[1].Value}") ? $"{f.Full}/{a.Groups[1].Value}" : a.Groups[1].Value, a.Groups[2].Value);
        }
        return (funcs, vars);

        void Add(string name, string value)
        {
            if (!vars.TryGetValue(name, out var l)) vars[name] = l = [];
            if (!l.Contains(value)) l.Add(value);
        }
    }

    private static string NoComment(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ';' && !quoted) return line[..i];
        return line;
    }

    /// <summary>The arguments of the call whose bracket opens at 'open'.</summary>
    private static List<string> Args(string s, int open)
    {
        var (args, depth, quoted, from) = (new List<string>(), 0, false, open + 1);
        for (var i = Math.Max(open, 0); i < s.Length; i++)
        {
            if (s[i] == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (s[i] is '(' or '[') depth++;
            else if (s[i] is ')' or ']')
            {
                if (--depth > 0) continue;
                if (i > from) args.Add(s[from..i].Trim());
                return args;
            }
            else if (s[i] == ',' && depth == 1) { args.Add(s[from..i].Trim()); from = i + 1; }
        }
        return args;
    }

    private static string? Literal(string s) => s.Trim() is { Length: >= 2 } t && t[0] == '"' && t.IndexOf('"', 1) == t.Length - 1 ? t[1..^1] : null;

    // ------------------------------------------------------------------ what is read and written
    private const string UtilRoot = "skse/plugins/storageutildata", FissRoot = "skse/plugins/fiss";

    private static List<Hit> Hits(List<Func> funcs, Dictionary<string, List<string>> vars)
    {
        // the menu's own one-line helpers: int Function ImportInt(string key, int value) -> JsonUtil.GetIntValue(File, key, value)
        var helpers = new Dictionary<string, Helper>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in funcs.Where(f => f.Body.Count <= 6))
            foreach (var l in f.Body)
                foreach (Match m in Json.Matches(l.Text))
                    if (Args(l.Text, m.Index + m.Length - 1) is { Count: >= 2 } a && Param(f, a[1]) is >= 0 and var key)
                        helpers.TryAdd(f.Name, new Helper(m.Groups[1].Value.Equals("Get", Oic), m.Groups[3].Value + (m.Groups[2].Success ? "path" : ""),
                            key, Param(f, a[0]), a[0], a.Count > 2 ? Param(f, a[2]) : -1));
        var own = helpers.Count == 0 ? null : new Regex($@"(?<![\w.])({string.Join("|", helpers.Keys.Select(Regex.Escape))})\s*\(", Rx);
        var hits = new List<Hit>();
        foreach (var f in funcs.Where(f => !helpers.ContainsKey(f.Name)))
        {
            List<string>? fiss = null;
            foreach (var l in f.Body)
            {
                List<string> Call(Match m) => Args(l.Text, m.Index + m.Length - 1);
                foreach (Match m in Json.Matches(l.Text))
                    if (Call(m) is { Count: >= 2 } a && Literal(a[1]) is { Length: > 0 } key)
                        Add(m, m.Groups[1].Value.Equals("Get", Oic), "jsonutil", m.Groups[3].Value + (m.Groups[2].Success ? "path" : ""), Files(a[0], f, funcs, vars, UtilRoot, ".json"), key, a.Count > 2 ? a[2] : null);
                foreach (Match m in own?.Matches(l.Text) ?? Enumerable.Empty<Match>())
                {
                    var (h, a) = (helpers[m.Groups[1].Value], Call(m));
                    if (a.Count <= h.Key || Literal(a[h.Key]) is not { Length: > 0 } key) continue;
                    Add(m, h.Reads, "jsonutil", h.Type, Files(h.File >= 0 && h.File < a.Count ? a[h.File] : h.FileText, f, funcs, vars, UtilRoot, ".json"), key,
                        h.Value >= 0 && h.Value < a.Count ? a[h.Value] : null);
                }
                foreach (Match m in FissFile.Matches(l.Text))
                    if (Call(m) is { Count: >= 1 } a) fiss = Files(a[0], f, funcs, vars, FissRoot, ".xml");
                if (fiss != null)
                    foreach (Match m in Fiss.Matches(l.Text))
                        if (Call(m) is { Count: >= 1 } a && Literal(a[0]) is { Length: > 0 } key)
                            Add(m, m.Groups[1].Value.Equals("load", Oic), "fiss", m.Groups[2].Value, fiss, key, a.Count > 1 ? a[1] : null);
                foreach (Match m in Mcm.Matches(l.Text))
                    if (Call(m) is { Count: >= 2 } a && Literal(a[1]) is { } id && id.IndexOf(':') is > 0 and var colon && Literal(a[0]) is { Length: > 0 } name)
                        Add(m, m.Groups[1].Value.Equals("Get", Oic), "mcm", m.Groups[2].Value, [$"mcm/settings/{name.ToLowerInvariant()}.ini"], IniLine.Flat(id[(colon + 1)..], id[..colon]), a.Count > 2 ? a[2] : null);

                void Add(Match m, bool reads, string format, string type, List<string> files, string key, string? other)
                {
                    type = type.ToLowerInvariant();
                    var path = type.EndsWith("path");
                    if (path) (type, key) = (type[..^4], key.TrimStart('.'));
                    else if (format == "jsonutil") key = $"{type}.{key.ToLowerInvariant()}";
                    var target = reads ? Target(l.Text, m.Index) : Clean(other);
                    hits.Add(new Hit(f, reads, $"{format}:{type}", files, key, target, !reads || target.Length > 0 && Clean(other) == target));
                }
            }
        }
        return hits;

        static int Param(Func f, string arg) => Clean(arg) is { Length: > 0 } c ? f.Params.FindIndex(p => p.Equals(c, Oic)) : -1;
    }

    /// <summary>Where a value that is read goes: "X = ...", "X.SetValue(...)". Empty = the source does not say.</summary>
    private static string Target(string line, int at)
    {
        if (Regex.Match(line, @"^(?:\w+\s+)?([\w.\[\]() ]+?)\s*=\s*(?=[^=])") is { Success: true } m && m.Length <= at) return Clean(m.Groups[1].Value);
        return Regex.Match(line[..at], @"^(.+?)\.(SetValueInt|SetValue)\s*\(", Rx) is { Success: true } g ? Clean(g.Groups[1].Value) : "";
    }

    /// <summary>The files an expression can name, '*' for what the script fills in. Empty = nothing readable in it.</summary>
    private static List<string> Files(string expr, Func f, List<Func> funcs, Dictionary<string, List<string>> vars, string root, string ext)
    {
        var found = new List<string>();
        foreach (var text in Texts(expr, f, 0))
        {
            // only stars, or a path whose start is unknown: no file to point at
            if (text.StartsWith('*') || text.Replace("*", "").Trim('/', '\\', '.').Length < 3) continue;
            var parts = root.Split('/').ToList();
            foreach (var p in text.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
                if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else if (p != ".") parts.Add(p);
            var rel = Regex.Replace(string.Join('/', parts), @"\*+", "*").ToLowerInvariant();
            if (Path.GetExtension(rel).Length == 0) rel += ext;
            if (!found.Contains(rel)) found.Add(rel);
        }
        return found.Order(StringComparer.Ordinal).ToList();

        List<string> Texts(string e, Func at, int depth)
        {
            if (depth > 5) return ["*"];
            var parts = Sum(e.Trim());
            if (parts.Count > 1)
            {
                List<string> all = [""];
                foreach (var p in parts) all = all.SelectMany(a => Texts(p, at, depth + 1).Select(b => a + b)).Take(12).ToList();
                return all;
            }
            if (Literal(e) is { } lit) return [lit];
            var name = Regex.Replace(e.Trim(), @"^\((.*)\)$", "$1").Trim();
            if (name.StartsWith("self.", Oic)) name = name[5..];
            if (!Regex.IsMatch(name, @"^\w+$")) return ["*"];
            // a parameter: what the callers hand over
            if (at.Params.FindIndex(p => p.Equals(name, Oic)) is >= 0 and var i)
            {
                var call = new Regex($@"(?<![\w.]){Regex.Escape(at.Name)}\s*\(", Rx);
                var given = funcs.SelectMany(c => c.Body.Select(l => (c, l, m: call.Match(l.Text))).Where(x => x.m.Success)
                    .Select(x => (x.c, a: Args(x.l.Text, x.m.Index + x.m.Length - 1))).Where(x => x.a.Count > i)
                    .SelectMany(x => Texts(x.a[i], x.c, depth + 1))).Distinct().Take(12).ToList();
                return given.Count > 0 ? given : ["*"];
            }
            // a value built from itself (s = s + ".json") says nothing on its own
            return (vars.GetValueOrDefault($"{at.Full}/{name}") ?? vars.GetValueOrDefault(name))?
                .Where(x => !Regex.IsMatch(x, $@"\b{Regex.Escape(name)}\b", Rx) && !x.Equals("none", Oic) && x != "\"\"")
                .SelectMany(x => Texts(x, at, depth + 1)).Distinct().Take(12).ToList() is { Count: > 0 } r ? r : ["*"];
        }

        static List<string> Sum(string s)
        {
            var (parts, depth, quoted, from) = (new List<string>(), 0, false, 0);
            for (var i = 0; i < s.Length; i++)
                if (s[i] == '"') quoted = !quoted;
                else if (quoted) continue;
                else if (s[i] == '(') depth++;
                else if (s[i] == ')') depth--;
                else if (depth == 0 && s[i] == '+') { parts.Add(s[from..i]); from = i + 1; }
            parts.Add(s[from..]);
            return parts;
        }
    }

    // ------------------------------------------------------------------ who runs the import
    private static IEnumerable<(Func Callee, Line Line)> Calls(Func f, List<Func> funcs) =>
        f.Body.SelectMany(l => Regex.Matches(l.Text, @"(?<![\w.])(?:self\.)?(\w+)\s*\(").Select(m => m.Groups[1].Value)
            .SelectMany(n => funcs.Where(x => x.Name.Equals(n, Oic) && (x.State == null || x.State == f.State)).Select(x => (x, l))));

    private static bool OnLoad(List<Func> funcs, List<Func> readers)
    {
        bool Reaches(Func f, HashSet<Func> seen) => readers.Contains(f) || seen.Add(f) && Calls(f, funcs).Any(c => !c.Line.Guarded && Reaches(c.Callee, seen));
        return funcs.Where(f => f.State == null && (f.Name.Equals("OnGameReload", Oic) || f.Name.Equals("OnPlayerLoadGame", Oic))).Any(f => Reaches(f, []));
    }

    private static bool IsHandler(Func f) => f.Name.StartsWith("On", Oic);

    private static string? Button(McmMenu menu, List<Func> funcs, List<Func> readers)
    {
        // the reading functions and what calls them, up to the menu's own handlers
        var names = readers.Where(r => !IsHandler(r)).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var states = readers.Where(r => r.State != null).Select(r => r.State!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < 4; i++)
            foreach (var f in funcs.Where(f => Calls(f, funcs).Any(c => names.Contains(c.Callee.Name))).ToList())
                if (!IsHandler(f)) names.Add(f.Name);
                else if (f.State != null) states.Add(f.State);
        var options = menu.Options.Where(o => o.Kind != "header" && (o.Text ?? o.RawText) is { Length: > 0 }).ToList();
        var hit = options.Where(o => o.Writes?.Any(w => w.EndsWith("()") && names.Contains(w[..^2])) == true ||
                                     o.Id is { } id && id.StartsWith("state:", StringComparison.Ordinal) && states.Contains(id[6..])).ToList();
        // one function may save and load, or do more than the import: then the words decide
        if (hit.Count > 1 && hit.Where(Words).ToList() is { Count: > 0 } named) hit = named;
        if (hit.Count == 0) hit = options.Where(o => o.Kind is "text" or "toggle" && Words(o)).ToList();
        return hit.Count == 0 ? null : string.Join(" or ", hit.Select(o => $"{(o.Page is { Length: > 0 } p ? PageName(p.Trim()) + " > " : "")}{(o.Text ?? o.RawText)!.Trim()}").Distinct().Take(3));

        // a page the script only names by its place in the list
        static string PageName(string p) => Regex.Match(p, @"^Pages\[(\d+)\]$") is { Success: true } m ? $"page {int.Parse(m.Groups[1].Value) + 1}" : p;
        static bool Words(McmOption o) => ImportWords.IsMatch($"{o.Text} {o.RawText?.Replace('_', ' ')}");
    }
}
