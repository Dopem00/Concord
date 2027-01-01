using System.Globalization;
using System.Text.RegularExpressions;

namespace Concord.Core.Extract;

/// <summary>Reads a SkyUI MCM from its (decompiled or shipped) Papyrus SOURCE. The compiled-code reader sees which
/// options a script adds; the source adds what only control flow shows:
///   - the PAGE and section header of every option (OnPageReset's "if page == ..." blocks, through helper functions);
///   - help text, slider default / range / step and menu choices of non-state options (OnOptionHighlight /
///     OnOptionSliderOpen / OnOptionMenuOpen branches keyed by option id, including helper calls like
///     MakeChanceSlider(start, 0.5));
///   - how a computed label is built (kept as the expression, e.g. Events[i].EventName - one option per registered event).
/// Line-based: Papyrus statements are one per line. Unknown constructs are skipped, never guessed.</summary>
public static partial class PscMenuParser
{
    /// <summary>A function of the menu script or of a parent it inherits from; Defaults = its parameters' default values.</summary>
    private sealed record Func(string? State, string Name, List<string> Params, List<string> Body, Dictionary<string, string> Defaults);

    private static readonly Regex FuncStart = new(@"^\s*(?:[\w\[\]]+\s+)?(Function|Event)\s+(\w+)\s*\(([^)]*)\)", RegexOptions.IgnoreCase);
    private static readonly Regex FuncEnd = new(@"^\s*End(Function|Event)\b", RegexOptions.IgnoreCase);
    private static readonly Regex StateStart = new(@"^\s*(?:Auto\s+)?State\s+(\w+)", RegexOptions.IgnoreCase);
    private static readonly Regex StateEnd = new(@"^\s*EndState\b", RegexOptions.IgnoreCase);
    private static readonly Regex AddCall = new(@"\b(?:Self\.)?(Add(Toggle|Slider|Menu|KeyMap|Text|Input|Color)Option(ST)?)\s*\(", RegexOptions.IgnoreCase);
    private static readonly Regex HeaderCall = new(@"\b(?:Self\.)?AddHeaderOption\s*\(", RegexOptions.IgnoreCase);
    private static readonly Regex PageAssign = new(@"\bPages\s*\[\s*(\d+)\s*\]\s*=\s*(""(?:[^""\\]|\\.)*"")", RegexOptions.IgnoreCase);
    private static readonly Regex ArrayAssign = new(@"\b(\w+)\s*\[\s*(\d+)\s*\]\s*=\s*(""(?:[^""\\]|\\.)*"")\s*$", RegexOptions.IgnoreCase);
    private static readonly Regex Assign = new(@"^\s*(?:[\w\[\]]+\s+)?([\w\.]+(?:\s*\[[^\]]*\])?)\s*=\s*(?!=)", RegexOptions.IgnoreCase);
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "if", "elseif", "else", "while", "return", "endif", "endwhile" };
    private static readonly Regex Constant = new(@"^\s*(?:string|int|float|bool)\s+(?:Property\s+)?(\w+)\s*=\s*(""(?:[^""\\]|\\.)*""|-?[\d.]+|true|false)", RegexOptions.IgnoreCase);
    // "value = StorageUtil.GetFloatValue(Self, storeKey, default)" / "float value = ..." inside a function
    private static readonly Regex LocalAssign = new(@"^\s*(?:(\w+(?:\[\])?)\s+)?(\w+)\s*=(?!=)\s*(.+)$", RegexOptions.IgnoreCase);

    /// <param name="parents">sources of the scripts the menu inherits from, nearest first (a framework such as ecMCM,
    /// iSUm or zbf between the menu and SKI_ConfigBase): their functions count where the menu does not override them -
    /// the OnPageReset that calls the menu's own page function, the helpers that add its options.</param>
    public static McmMenu? Parse(string source, string scriptName, Func<string, string> tr, IReadOnlyList<string>? parents = null)
    {
        // ancestors first, the menu script last: what a later script defines overrides
        var sources = (parents ?? []).Reverse().Append(source).Select(s => s.Replace("\r", "").Split('\n')).ToList();
        var lines = sources[^1];
        var funcs = new List<Func>();
        var pages = new SortedDictionary<int, string>();
        var arrays = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        // raw text as the script holds it ("$KEY" or plain): MCM Recorder and MCM Memory find pages / choices by it
        var rawOfPage = new Dictionary<string, string>(StringComparer.Ordinal);
        var rawArrays = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        // script variables declared with a literal value (ecMCM's string ecState = "ecMCM_state_")
        var constants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? state = null;
        Func? cur = null;
        foreach (var raw in sources.SelectMany(s => s.Append("")))
        {
            var line = StripComment(raw);
            if (PageAssign.Match(line) is { Success: true } pa)
            {
                var rp = Unquote(pa.Groups[2].Value);
                pages[int.Parse(pa.Groups[1].Value)] = tr(rp);
                rawOfPage[tr(rp)] = rp;
            }
            if (ArrayAssign.Match(line) is { Success: true } aa)
            {
                var rv = Unquote(aa.Groups[3].Value);
                var i = int.Parse(aa.Groups[2].Value);
                (arrays.TryGetValue(aa.Groups[1].Value, out var arr) ? arr : arrays[aa.Groups[1].Value] = new())[i] = tr(rv);
                (rawArrays.TryGetValue(aa.Groups[1].Value, out var rarr) ? rarr : rawArrays[aa.Groups[1].Value] = new())[i] = rv;
            }
            if (cur == null)
            {
                if (StateStart.Match(line) is { Success: true } ss) { state = ss.Groups[1].Value; continue; }
                if (StateEnd.IsMatch(line)) { state = null; continue; }
                if (FuncStart.Match(line) is { Success: true } fs)
                {
                    // "string desc = """ - the name, and its default
                    var ps = new List<string>();
                    var defs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in fs.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var eq = p.IndexOf('=');
                        var name = (eq >= 0 ? p[..eq] : p).Split(' ', StringSplitOptions.RemoveEmptyEntries).Last();
                        ps.Add(name);
                        if (eq >= 0) defs[name] = p[(eq + 1)..].Trim();
                    }
                    cur = new Func(state, fs.Groups[2].Value, ps, [], defs);
                }
                else if (state == null && Constant.Match(line) is { Success: true } cm && Literal(cm.Groups[2].Value) != null)
                    constants[cm.Groups[1].Value] = cm.Groups[2].Value.Trim();
                continue;
            }
            if (FuncEnd.IsMatch(line)) { funcs.Add(cur); cur = null; continue; }
            cur.Body.Add(line);
        }
        // the menu's own function wins over an inherited one of the same name (parsed last)
        var byName = funcs.Where(f => f.State == null).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        if (!byName.TryGetValue("OnPageReset", out var pageReset)) return null;

        var menu = new McmMenu { Source = "skyui-source", Name = scriptName, Script = scriptName, Pages = pages.Values.ToList() };
        // ModName assigned in code (OnConfigInit etc.) - raw, as SkyUI registers it (MCM Memory keys menus by it)
        foreach (var l in sources.AsEnumerable().Reverse().SelectMany(s => s))
            if (Regex.Match(StripComment(l), @"\bModName\s*=\s*(""(?:[^""\\]|\\.)*"")", RegexOptions.IgnoreCase) is { Success: true } mn)
            { menu.DisplayName = Unquote(mn.Groups[1].Value); break; }
        var pageParam = pageReset.Params.FirstOrDefault() ?? "page";
        // Path = the if-branches the option sits in ("block:branch"), so options that only appear in alternative branches
        // ("Suspended = Yes" / "Suspended = No") can be told apart from options the menu really shows twice
        var options = new List<(McmOption Opt, string? Oid, List<string> Path)>();
        var blockIds = 0;

        string? PageOf(string cond, HashSet<string> pageNames)
        {
            var names = string.Join("|", pageNames.Select(Regex.Escape));
            var m = Regex.Match(cond, $@"\b(?:{names})\s*==\s*(Pages\s*\[\s*(\d+)\s*\]|""((?:[^""\\]|\\.)*)"")", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            if (m.Groups[2].Success) return pages.TryGetValue(int.Parse(m.Groups[2].Value), out var p) ? p : $"Pages[{m.Groups[2].Value}]";
            var lit = tr(m.Groups[3].Value);
            if (lit.Length > 0) rawOfPage[lit] = m.Groups[3].Value;
            if (lit.Length > 0) return lit;
            // page == "" (the menu's opening page) - look for another page test in the same condition
            var m2 = Regex.Match(cond[(m.Index + m.Length)..], $@"\b(?:{names})\s*==\s*Pages\s*\[\s*(\d+)\s*\]", RegexOptions.IgnoreCase);
            return m2.Success && pages.TryGetValue(int.Parse(m2.Groups[1].Value), out var p2) ? p2 : "(opening page)";
        }

        // a callee's parameters bound to the call's arguments - by position, or by name ("desc = ...") - resolved in the
        // caller's scope; parameters not passed take their defaults; script constants stay visible
        Dictionary<string, string> Bind(Func callee, List<string> a, Dictionary<string, string> scope)
        {
            var bind = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var bound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pos = 0;
            foreach (var x in a)
            {
                string? p = null, val = null;
                if (Regex.Match(x, @"^(\w+)\s*=(?!=)\s*(.+)$") is { Success: true } named && callee.Params.Contains(named.Groups[1].Value, StringComparer.OrdinalIgnoreCase))
                    (p, val) = (named.Groups[1].Value, named.Groups[2].Value);
                else if (pos < callee.Params.Count)
                    (p, val) = (callee.Params[pos++], x);
                if (p == null) continue;
                bind[p] = Resolve(val, scope)!;
                bound.Add(p);
            }
            foreach (var (p, d) in callee.Defaults) if (!bound.Contains(p)) bind[p] = d;
            return bind;
        }

        // returns the section header current at the end (a helper such as ecHeader sets its caller's section)
        string? Walk(Func f, string? page, Dictionary<string, string> args, int depth, HashSet<string> visiting, List<string> outer,
            HashSet<string> pageNames, string? section, string? returnsTo = null)
        {
            if (depth > 5 || !visiting.Add(f.Name)) return section;
            var scope = new Dictionary<string, string>(args, StringComparer.OrdinalIgnoreCase);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // locals this function declares
            var stack = new List<(string Kind, string? Page, int Block, int Branch)>(); // if / while blocks
            var sectionPage = page;
            List<string> PathNow() => outer.Concat(stack.Where(b => b.Kind == "if").Select(b => $"{b.Block}:{b.Branch}")).ToList();
            // a helper's parameter that names what its option is: "default", "min", "desc"... (ecMCM's ecSlider)
            string? Param(params string[] names) => f.Params
                .Where(p => names.Contains(Regex.Replace(p, "^a[sbifk](?=[A-Z])", ""), StringComparer.OrdinalIgnoreCase))
                .Select(p => scope.GetValueOrDefault(p)).FirstOrDefault(v => v != null);
            foreach (var line in f.Body)
            {
                var t = line.Trim();
                var lower = t.ToLowerInvariant();
                if (lower.StartsWith("if ") || lower.StartsWith("if(")) { stack.Add(("if", PageOf(t, pageNames), ++blockIds, 0)); continue; }
                if (lower.StartsWith("elseif")) { if (stack.Count > 0) stack[^1] = ("if", PageOf(t, pageNames), stack[^1].Block, stack[^1].Branch + 1); continue; }
                if (lower == "else") { if (stack.Count > 0) stack[^1] = ("if", null, stack[^1].Block, stack[^1].Branch + 1); continue; }
                if (lower.StartsWith("endif")) { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
                if (lower.StartsWith("while ") || lower.StartsWith("while(")) { stack.Add(("while", null, 0, 0)); continue; }
                if (lower.StartsWith("endwhile")) { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
                var curPage = stack.LastOrDefault(b => b.Page != null).Page ?? page;
                // a section header belongs to its page: entering another page's block starts without one
                if (curPage != sectionPage) { section = null; sectionPage = curPage; }
                var inLoop = stack.Any(b => b.Kind == "while");
                if (HeaderCall.Match(t) is { Success: true } h)
                {
                    var a = Args(t, h.Index + h.Length - 1);
                    section = a.Count > 0 ? Label(a[0], scope, tr, constants).Text : null;
                }
                foreach (Match m in AddCall.Matches(t))
                {
                    var a = Args(t, m.Index + m.Length - 1);
                    var isState = m.Groups[3].Success;
                    var kind = m.Groups[2].Value.ToLowerInvariant();
                    var (text, expr) = Label(a.ElementAtOrDefault(isState ? 1 : 0) ?? "", scope, tr, constants);
                    // the state's name may be built ("ecMCM_state_" + storeKey)
                    string? oid = isState ? "state:" + Unquote(Resolve(a.ElementAtOrDefault(0), scope, constants) ?? "") : null;
                    // "OID_X = AddToggleOption(...)": the call must be the whole right-hand side, not part of an expression
                    if (!isState && Assign.Match(t) is { Success: true } asg && asg.Index + asg.Length <= m.Index &&
                        string.IsNullOrWhiteSpace(t[(asg.Index + asg.Length)..m.Index]))
                        oid = Regex.Replace(asg.Groups[1].Value, @"\s+", "");
                    // a helper that returns the option's id: the id is the variable its caller assigns (iSUm's
                    // "oidX = MyAddToggleOption(...)" - the helper's own "iOption" means nothing to the handlers)
                    if (!isState && returnsTo != null) oid = returnsTo;
                    // the value argument right after the label, when it is a literal ("Yes", 5, True); flags anywhere
                    var labelAt = isState ? 1 : 0;
                    var value = kind is "header" or "keymap" ? null : Literal(Resolve(a.ElementAtOrDefault(labelAt + 1), scope));
                    var readOnly = a.Skip(labelAt + 1).Any(x => x.Contains("OPTION_FLAG_DISABLED", StringComparison.OrdinalIgnoreCase)) ? true : (bool?)null;
                    // what it shows: a non-literal value argument (a variable, Global.GetValue(), a property)
                    var shown = kind is "header" or "text" ? null : Resolve(a.ElementAtOrDefault(labelAt + 1), scope)?.Trim();
                    if (shown != null && (Literal(shown) != null || shown.Length == 0 || shown.Contains("OPTION_FLAG", StringComparison.OrdinalIgnoreCase))) shown = null;
                    var help = Param("desc", "description", "help", "info", "infoText", "tooltip") is { } hx ? Label(hx, [], tr).Text : null;
                    var opt = new McmOption(kind, text, expr, oid, curPage, help is { Length: > 0 } ? help : null,
                        value ?? Literal(Param("default", "defaultValue", "def")),
                        Num(Param("min", "minValue")), Num(Param("max", "maxValue")), Num(Param("step", "interval")), null,
                        $"psc {f.Name}{(inLoop ? " (loop: one option per item)" : "")}", section, ReadOnly: readOnly,
                        Shows: shown != null ? Regex.Replace(shown, @"\s+", " ") : null);
                    options.Add((opt, oid, PathNow()));
                }
                foreach (Match call in Regex.Matches(t, @"\b(\w+)\s*\("))
                {
                    var name = call.Groups[1].Value;
                    if (AddCall.IsMatch(name + "(") || name.Equals("AddHeaderOption", StringComparison.OrdinalIgnoreCase)) continue;
                    // framework wrappers defined in a parent script whose source is not at hand (iSUm MyAddSliderOption,
                    // ecMCM ecSlider, zbf CreateToggleOption...): same names the compiled-code reader recognises; label =
                    // first string argument
                    if (!byName.ContainsKey(name) && SkyUiMcmExtractor.WrapperKind(name) is { } wkind)
                    {
                        var wa = Args(t, call.Index + call.Length - 1).Select(x => Resolve(x, scope) ?? x).ToList();
                        var lit = wa.FirstOrDefault(x => Regex.IsMatch(x.Trim(), @"^""(?:[^""\\]|\\.)*""$"));
                        var (wtext, wexpr) = Label(lit ?? wa.FirstOrDefault() ?? "", [], tr);
                        string? woid = null;
                        if (Assign.Match(t) is { Success: true } wasg && wasg.Index + wasg.Length <= call.Index &&
                            string.IsNullOrWhiteSpace(t[(wasg.Index + wasg.Length)..call.Index]))
                            woid = Regex.Replace(wasg.Groups[1].Value, @"\s+", "");
                        if (wkind == "header") { section = wtext ?? section; continue; }
                        options.Add((new McmOption(wkind, wtext, wexpr, woid, curPage, null, null, null, null, null, null,
                            $"psc {f.Name} via {name}{(inLoop ? " (loop: one option per item)" : "")}", section), woid, PathNow()));
                        continue;
                    }
                    if (!byName.TryGetValue(name, out var callee) || callee == f) continue;
                    var ca = Args(t, call.Index + call.Length - 1);
                    // the page parameter handed on (OnPageReset -> ecPage(page)): the callee's "if page == ..." are pages too
                    var names = new HashSet<string>(pageNames, StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < Math.Min(ca.Count, callee.Params.Count); i++)
                        if (pageNames.Contains(ca[i].Trim())) names.Add(callee.Params[i]);
                    string? target = null;
                    if (Assign.Match(t) is { Success: true } casg && casg.Index + casg.Length <= call.Index &&
                        string.IsNullOrWhiteSpace(t[(casg.Index + casg.Length)..call.Index]) &&
                        callee.Body.Sum(b => AddCall.Matches(b).Count) == 1)
                        target = Regex.Replace(casg.Groups[1].Value, @"\s+", "");
                    section = Walk(callee, curPage, Bind(callee, ca, scope), depth + 1, visiting, PathNow(), names, section, target);
                }
                // a local the line sets ("value = StorageUtil.GetFloatValue(Self, storeKey, default)"), with what is bound
                // substituted - so an option showing "value" shows what it was read from
                if (LocalAssign.Match(t) is { Success: true } la && !AddCall.IsMatch(t) && !pageNames.Contains(la.Groups[2].Value) &&
                    !Keywords.Contains(la.Groups[1].Value))
                {
                    var (typed, local, rhs) = (la.Groups[1].Success, la.Groups[2].Value, la.Groups[3].Value);
                    if (typed) declared.Add(local);
                    if (typed) scope[local] = Substitute(rhs, scope);
                    else if (declared.Contains(local))
                    {
                        if (Literal(rhs) == null) scope[local] = Substitute(rhs, scope);
                        else scope.Remove(local);
                    }
                }
            }
            visiting.Remove(f.Name);
            return section;
        }
        Walk(pageReset, null, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), 0,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), [], new HashSet<string>([pageParam], StringComparer.OrdinalIgnoreCase), null);
        options = MergeAlternatives(options);

        // handlers keyed by option id
        var help = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var slider = new Dictionary<string, (string? Def, double? Min, double? Max, double? Step)>(StringComparer.OrdinalIgnoreCase);
        var choices = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var rawChoices = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        void Handler(string fname, Action<List<string>, string, Dictionary<string, string>> onLine)
        {
            if (!byName.TryGetValue(fname, out var f)) return;
            var param = f.Params.FirstOrDefault() ?? "option";
            // one entry per open if-block: the option ids its current branch tests (a nested if that does not test the
            // option inherits its parent's ids, so lines inside it still belong to the right option)
            var stack = new List<List<string>>();
            List<string> Parent() => stack.Count > 1 ? stack[^2] : [];
            foreach (var line in f.Body)
            {
                var t = line.Trim();
                var lower = t.ToLowerInvariant();
                var isElseIf = lower.StartsWith("elseif");
                if (isElseIf || lower.StartsWith("if ") || lower.StartsWith("if("))
                {
                    var found = Regex.Matches(t, $@"\b{Regex.Escape(param)}\s*==\s*([\w\.]+(?:\s*\[[^\]]*\])?)", RegexOptions.IgnoreCase)
                        .Select(m => Regex.Replace(m.Groups[1].Value, @"\s+", "")).ToList();
                    if (!isElseIf) stack.Add(found.Count > 0 ? found : stack.LastOrDefault() ?? []);
                    else if (stack.Count > 0) stack[^1] = found.Count > 0 ? found : Parent();
                    continue;
                }
                if (lower == "else") { if (stack.Count > 0) stack[^1] = Parent(); continue; }
                if (lower.StartsWith("endif")) { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
                var oids = stack.LastOrDefault() ?? [];
                if (oids.Count > 0) onLine(oids, t, []);
            }
        }
        void StateHandler(string fname, Action<List<string>, string, Dictionary<string, string>> onLine)
        {
            foreach (var f in funcs.Where(f => f.State != null && f.Name.Equals(fname, StringComparison.OrdinalIgnoreCase)))
                foreach (var line in f.Body) onLine(["state:" + f.State], line.Trim(), []);
        }

        // helpers being read: a helper that calls itself (or another that calls it back) would recurse until the stack
        // overflows, which no catch stops
        var sliderHelpers = new HashSet<Func>(ReferenceEqualityComparer.Instance);
        void SliderLine(List<string> oids, string t, Dictionary<string, string> args)
        {
            foreach (var oid in oids)
            {
                var cur2 = slider.GetValueOrDefault(oid);
                if (Call(t, "SetSliderDialogDefaultValue") is { } d && Num(Resolve(d.ElementAtOrDefault(0), args)) is { } dv) cur2.Def = dv.ToString(CultureInfo.InvariantCulture);
                if (Call(t, "SetSliderDialogRange") is { Count: >= 2 } r) { cur2.Min = Num(Resolve(r[0], args)); cur2.Max = Num(Resolve(r[1], args)); }
                if (Call(t, "SetSliderDialogInterval") is { } iv) cur2.Step = Num(Resolve(iv.ElementAtOrDefault(0), args));
                slider[oid] = cur2;
            }
            // helper call (e.g. MakeChanceSlider(start, 0.5)): read its SetSliderDialog* lines with the arguments bound
            foreach (Match call in Regex.Matches(t, @"\b(\w+)\s*\("))
            {
                if (!byName.TryGetValue(call.Groups[1].Value, out var callee) || callee.Name.StartsWith("SetSliderDialog", StringComparison.OrdinalIgnoreCase)) continue;
                if (!callee.Body.Any(b => b.Contains("SetSliderDialog", StringComparison.OrdinalIgnoreCase))) continue;
                if (sliderHelpers.Count >= 5 || !sliderHelpers.Add(callee)) continue;
                var a = Args(t, call.Index + call.Length - 1);
                var bind = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < Math.Min(a.Count, callee.Params.Count); i++) bind[callee.Params[i]] = a[i];
                foreach (var b in callee.Body) SliderLine(oids, b.Trim(), bind);
                sliderHelpers.Remove(callee);
            }
        }
        void HelpLine(List<string> oids, string t, Dictionary<string, string> _)
        {
            if (Call(t, "SetInfoText") is { Count: > 0 } a && Label(a[0], [], tr).Text is { } text)
                foreach (var oid in oids) help.TryAdd(oid, text);
        }
        void MenuLine(List<string> oids, string t, Dictionary<string, string> _)
        {
            if (Call(t, "SetMenuDialogOptions") is { Count: > 0 } a && arrays.TryGetValue(a[0].Trim(), out var arr))
                foreach (var oid in oids)
                {
                    choices.TryAdd(oid, arr.Values.ToList());
                    if (rawArrays.TryGetValue(a[0].Trim(), out var rarr)) rawChoices.TryAdd(oid, rarr.Values.ToList());
                }
        }
        // what each option's handler WRITES when the player changes it
        var writes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void WriteLine(List<string> oids, string t, Dictionary<string, string> _)
        {
            var found = new List<string>();
            var lower = t.ToLowerInvariant();
            if (Regex.IsMatch(t, @"^\s*(Self\.)?(Set\w+OptionValue(ST)?|SetOptionFlags(ST)?|ForcePageReset|SetInfoText|SetTitleText|SetCursor\w*|Return)\b", RegexOptions.IgnoreCase)) return;
            // a typed declaration is a local, not a setting
            if (Regex.Match(t, @"^\s*(?:int|float|bool|string|\w+\[\]|form|actor|objectreference|quest|globalvariable)\s+(\w+)\s*=", RegexOptions.IgnoreCase) is { Success: true }) return;
            if (Assign.Match(t) is { Success: true } asg)
            {
                var target = Regex.Replace(asg.Groups[1].Value, @"\s+", "");
                if (!Regex.IsMatch(target, @"^(a_|akarg|i$|index$|value$|option$)", RegexOptions.IgnoreCase)) found.Add(target);
            }
            foreach (Match m in Regex.Matches(t, @"([\w\.\[\]]+)\.(SetValue|SetValueInt|Mod|SetStage|Start|Stop|Reset|SetCurrentStageID)\s*\(", RegexOptions.IgnoreCase))
                found.Add($"{m.Groups[1].Value}.{m.Groups[2].Value}()");
            foreach (Match m in Regex.Matches(t, @"\b(StorageUtil|JsonUtil|PapyrusUtil|Game)\.((?:Set|Unset|Adjust|Toggle)\w*)\s*\(([^)]*)", RegexOptions.IgnoreCase))
            {
                var key = Regex.Match(m.Groups[3].Value, @"""([^""]+)""");
                found.Add($"{m.Groups[1].Value}.{m.Groups[2].Value}" + (key.Success ? $" \"{key.Groups[1].Value}\"" : ""));
            }
            if (Call(t, "SendModEvent") is { Count: > 0 } ev) found.Add("mod event " + ev[0].Trim());
            foreach (Match call in Regex.Matches(t, @"(?<![\w\.])(\w+)\s*\("))
                if (byName.ContainsKey(call.Groups[1].Value) && !call.Groups[1].Value.StartsWith("Set", StringComparison.OrdinalIgnoreCase) &&
                    !call.Groups[1].Value.StartsWith("Add", StringComparison.OrdinalIgnoreCase))
                    found.Add(call.Groups[1].Value + "()");
            if (found.Count == 0) return;
            foreach (var oid in oids)
            {
                if (!writes.TryGetValue(oid, out var l)) writes[oid] = l = [];
                foreach (var x in found) if (!l.Contains(x, StringComparer.OrdinalIgnoreCase) && l.Count < 10) l.Add(x);
            }
        }
        foreach (var h in new[] { "OnOptionSelect", "OnOptionSliderAccept", "OnOptionMenuAccept", "OnOptionKeyMapChange", "OnOptionInputAccept", "OnOptionColorAccept" })
            Handler(h, WriteLine);
        foreach (var h in new[] { "OnSelectST", "OnSliderAcceptST", "OnMenuAcceptST", "OnKeyMapChangeST", "OnInputAcceptST", "OnColorAcceptST" })
            StateHandler(h, WriteLine);

        Handler("OnOptionHighlight", HelpLine);
        Handler("OnOptionSliderOpen", SliderLine);
        Handler("OnOptionMenuOpen", MenuLine);
        StateHandler("OnHighlightST", HelpLine);
        StateHandler("OnSliderOpenST", SliderLine);
        StateHandler("OnMenuOpenST", MenuLine);

        foreach (var (o, oid, _) in options)
        {
            var key = oid ?? "";
            var s = slider.GetValueOrDefault(key);
            menu.Options.Add(o with
            {
                Help = help.GetValueOrDefault(key) ?? o.Help, Default = s.Def ?? o.Default, Min = s.Min ?? o.Min, Max = s.Max ?? o.Max, Step = s.Step ?? o.Step,
                Choices = choices.GetValueOrDefault(key), RawChoices = rawChoices.GetValueOrDefault(key),
                Writes = writes.GetValueOrDefault(key),
                RawPage = o.Page != null ? rawOfPage.GetValueOrDefault(o.Page) : null,
            });
        }
        menu.Files = Files(funcs, constants);
        return menu;
    }

    private static readonly Regex JsonCall = new(@"\bjsonutil\.(Set|Get)(\w*?)Value\s*\(", RegexOptions.IgnoreCase);

    /// <summary>The JsonUtil files the menu script writes and reads (Export / Import, a settings profile), with what each
    /// Set call stores - only files the script writes at least three keys to (fewer is bookkeeping, not settings).</summary>
    private static List<MenuFile>? Files(List<Func> funcs, Dictionary<string, string> constants)
    {
        var files = new Dictionary<string, MenuFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in funcs)
            foreach (var line in f.Body)
                foreach (Match m in JsonCall.Matches(line))
                {
                    var a = Args(line, m.Index + m.Length - 1);
                    if (a.Count < 2 || Literal(Resolve(a[0], [], constants)) is not { } path || path.Length == 0) continue;
                    var rel = JsonPath(path);
                    if (!files.TryGetValue(rel, out var file)) files[rel] = file = new MenuFile { Path = rel };
                    var fn = (f.State != null ? f.State + "." : "") + f.Name;
                    if (m.Groups[1].Value.Equals("Get", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!file.ReadBy.Contains(fn)) file.ReadBy.Add(fn);
                        continue;
                    }
                    if (a.Count < 3) continue;
                    if (!file.WrittenBy.Contains(fn)) file.WrittenBy.Add(fn);
                    // a key built per item: "LMAO_Crime_Controller.CrimeScripts[i].CrimeName + "_Crime_Enabled"" ->
                    // "{CrimeName}_Crime_Enabled"
                    var parts = SplitTop(a[1].Trim(), '+');
                    var perItem = parts.Any(p => Literal(p) == null);
                    var key = string.Concat(parts.Select(p => Literal(p) is { } lit ? lit
                        : "{" + Regex.Match(p, @"(\w+)\s*(?:\(\s*\))?\s*$").Groups[1].Value + "}"));
                    var value = Regex.Replace(a[2], @"\s+", " ").Trim();
                    if (file.Keys.All(k => k.Key != key)) file.Keys.Add(new MenuFileKey(key, value, perItem, m.Groups[2].Value.ToLowerInvariant()));
                }
        var list = files.Values.Where(f => f.Keys.Count >= 3).OrderByDescending(f => f.Keys.Count).ToList();
        return list.Count > 0 ? list : null;
    }

    /// <summary>A JsonUtil path as a Data-relative file: JsonUtil starts at SKSE\Plugins\StorageUtilData\ and adds ".json"
    /// when the name has no extension ("../../../Interface/LMAO/Settings.json" -> interface/lmao/settings.json).</summary>
    private static string JsonPath(string path)
    {
        var parts = new List<string> { "skse", "plugins", "storageutildata" };
        foreach (var p in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (p != ".") parts.Add(p);
        }
        var rel = string.Join('/', parts).ToLowerInvariant();
        return Path.GetExtension(rel).Length == 0 ? rel + ".json" : rel;
    }

    /// <summary>Options with the same label, kind, page, section and id that sit in different branches of one if/else are
    /// ONE option shown one way or the other (a status line "Suspended: Yes" / "No"): kept once, its values joined.</summary>
    private static List<(McmOption Opt, string? Oid, List<string> Path)> MergeAlternatives(List<(McmOption Opt, string? Oid, List<string> Path)> options)
    {
        static bool Exclusive(List<string> a, List<string> b) =>
            a.Select(x => x.Split(':')).Any(x => b.Select(y => y.Split(':')).Any(y => y[0] == x[0] && y[1] != x[1]));
        var result = new List<(McmOption, string?, List<string>)>();
        var used = new bool[options.Count];
        for (var i = 0; i < options.Count; i++)
        {
            if (used[i]) continue;
            var (o, oid, path) = options[i];
            var group = new List<int> { i };
            for (var j = i + 1; j < options.Count; j++)
            {
                var (p, pid, ppath) = options[j];
                if (used[j] || p.Kind != o.Kind || p.Text != o.Text || p.RawText != o.RawText || p.Page != o.Page ||
                    p.Section != o.Section || pid != oid) continue;
                if (group.All(k => Exclusive(options[k].Path, ppath))) group.Add(j);
            }
            foreach (var k in group) used[k] = true;
            if (group.Count == 1) { result.Add((o, oid, path)); continue; }
            var values = group.Select(k => options[k].Opt.Default).Where(v => v != null).Distinct().ToList();
            var merged = o with
            {
                Default = values.Count > 0 ? string.Join(" | ", values) : null,
                ReadOnly = group.All(k => options[k].Opt.ReadOnly == true) ? true : null,
                Source = o.Source + " (if/else: one of these shows)",
            };
            result.Add((merged, oid, path));
        }
        return result;
    }

    /// <summary>A literal argument as text ("Yes", 5, True), or null for anything computed.</summary>
    private static string? Literal(string? arg)
    {
        if (arg == null) return null;
        var a = arg.Trim();
        if (Regex.IsMatch(a, @"^""(?:[^""\\]|\\.)*""$")) return Unquote(a);
        if (Regex.IsMatch(a, @"^-?\d+(\.\d+)?$") || a.Equals("true", StringComparison.OrdinalIgnoreCase) || a.Equals("false", StringComparison.OrdinalIgnoreCase)) return a;
        return null;
    }

    private static string StripComment(string line)
    {
        var inStr = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"' && (i == 0 || line[i - 1] != '\\')) inStr = !inStr;
            if (!inStr && line[i] == ';') return line[..i];
        }
        return line;
    }

    private static string Unquote(string s)
    {
        s = s.Trim();
        return s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1].Replace("\\\"", "\"").Replace("\\n", "\n") : s;
    }

    /// <summary>A literal string label (translated), or null text plus the expression it is built from.</summary>
    private static (string? Text, string Expr) Label(string arg, Dictionary<string, string> args, Func<string, string> tr,
        IReadOnlyDictionary<string, string>? constants = null)
    {
        var a = Resolve(arg, args, constants) ?? "";
        a = a.Trim();
        if (Regex.IsMatch(a, @"^""(?:[^""\\]|\\.)*""$")) return (tr(Unquote(a)), Unquote(a));
        // a native string-table lookup (SeverActions' Native_L10n("mcm.installMode")): the table's text
        if (Regex.Match(a, @"^[\w\.]+\(\s*""([\w\.]+)""\s*\)$") is { Success: true } key && tr(key.Groups[1].Value) is var looked &&
            looked != key.Groups[1].Value)
            return (looked, a);
        return (null, a);
    }

    /// <summary>An argument as bound: a name -> what it is bound to; "ecState + storeKey" -> the string it builds when every
    /// part is a string literal or bound to one; anything else as written.</summary>
    /// <param name="constants">script variables with a literal value - for names (labels, state ids), never values</param>
    private static string? Resolve(string? arg, Dictionary<string, string> args, IReadOnlyDictionary<string, string>? constants = null)
    {
        if (arg == null) return null;
        var t = arg.Trim();
        string? Name(string n) => args.TryGetValue(n, out var v) ? constants?.GetValueOrDefault(v.Trim()) ?? v
            : constants?.GetValueOrDefault(n);
        if (Name(t) is { } whole) return whole;
        var parts = SplitTop(t, '+');
        if (parts.Count < 2) return arg;
        var built = new System.Text.StringBuilder();
        foreach (var p in parts)
        {
            var r = (Name(p) ?? p).Trim();
            if (!Regex.IsMatch(r, @"^""(?:[^""\\]|\\.)*""$")) return arg;
            built.Append(Unquote(r));
        }
        return "\"" + built.ToString().Replace("\"", "\\\"") + "\"";
    }

    /// <summary>The expression with every bound name (outside string literals) replaced by what it is bound to.</summary>
    private static string Substitute(string expr, Dictionary<string, string> args)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (piece, quoted) in Quoted(expr))
            sb.Append(quoted ? piece : Regex.Replace(piece, @"\b[A-Za-z_]\w*\b", m => args.TryGetValue(m.Value, out var v) ? v : m.Value));
        return sb.ToString();
    }

    private static IEnumerable<(string Piece, bool Quoted)> Quoted(string s)
    {
        var start = 0;
        var inStr = false;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '"' || i > 0 && s[i - 1] == '\\') continue;
            if (!inStr && i > start) yield return (s[start..i], false);
            if (inStr) yield return (s[start..(i + 1)], true);
            start = inStr ? i + 1 : i;
            inStr = !inStr;
        }
        if (start < s.Length) yield return (s[start..], inStr);
    }

    /// <summary>Splits at a separator outside strings and brackets.</summary>
    private static List<string> SplitTop(string s, char sep)
    {
        var list = new List<string>();
        var depth = 0;
        var inStr = false;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '"' && (i == 0 || s[i - 1] != '\\')) inStr = !inStr;
            if (inStr) continue;
            if (c is '(' or '[') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == sep && depth == 0) { list.Add(s[start..i].Trim()); start = i + 1; }
        }
        list.Add(s[start..].Trim());
        return list;
    }

    private static double? Num(string? s)
    {
        if (s == null) return null;
        s = s.Trim();
        if (s.EndsWith(" as float", StringComparison.OrdinalIgnoreCase)) s = s[..^9].Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Arguments of the call whose '(' is at openIndex (balanced parentheses / brackets, strings kept whole).</summary>
    private static List<string> Args(string line, int openIndex)
    {
        var list = new List<string>();
        var depth = 0;
        var inStr = false;
        var start = openIndex + 1;
        for (var i = openIndex; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"' && line[i - 1] != '\\') inStr = !inStr;
            if (inStr) continue;
            if (c is '(' or '[') depth++;
            else if (c is ')' or ']')
            {
                depth--;
                if (depth == 0) { if (i > start || list.Count > 0) list.Add(line[start..i].Trim()); return list; }
            }
            else if (c == ',' && depth == 1) { list.Add(line[start..i].Trim()); start = i + 1; }
        }
        return list;
    }

    private static List<string>? Call(string line, string fn)
    {
        var m = Regex.Match(line, $@"\b(?:Self\.)?{fn}\s*\(", RegexOptions.IgnoreCase);
        return m.Success ? Args(line, m.Index + m.Length - 1) : null;
    }
}
