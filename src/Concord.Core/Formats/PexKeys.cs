using System.Text.RegularExpressions;

namespace Concord.Core.Formats;

/// <summary>One thing a function does - a call, a property or script variable set - and what must hold for it to run
/// (the hotkey contexts, G3). Keys = the key handler's parameter is proven equal to one of these key sources
/// ("StruggleKey", "iKey:General", a global's name, "code:48"; "?" = a value Concord cannot name), empty = no key test
/// encloses it; Guards = the checks it runs under: "menu" / "scene" / "dialogue" (only there), "!menu" ... (never there);
/// Unknown = an if no rule reads encloses it (a call Concord does not know, an or of checks); Calls = a function of this
/// script it calls (its own checks count too); Registers = the key source a RegisterForKey call registers; Other = a function of
/// another script it calls, "script.function" by the type the code declares ("parent.x" = the parent script's).</summary>
public sealed record PexKeyStep(List<string> Keys, List<string> Guards, bool Unknown, string? Calls = null, string? Registers = null, string? Other = null);

/// <summary>A function's steps (only functions that do something are kept). State null = the default state.</summary>
public sealed record PexKeyFunction(string? State, string Name, List<PexKeyStep> Steps);

public static partial class Pex
{
    private const int OpReturn = 26;
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;

    // a check's result: key (the handler's key parameter == Name), guard (menu / scene / dialogue), unknown (a call
    // no rule reads); Neg = negated by a "not" or "== False"
    private sealed record KFact(string Kind, string Name, bool Neg = false);

    private sealed record KPart(List<string>? Keys, List<string> Guards, bool Unknown)
    {
        public static readonly KPart None = new(null, [], false);
    }

    // SexLab / OStim scene checks: SexLabFramework.IsActorActive, OActor.IsInOStim, OThread.IsRunning, AnimationRunning ...
    private static readonly Regex SceneOwner = new("sexlab|ostim|osex|oactor|othread", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SceneCheck = new("activ|animat|inscene|inostim|running|insex", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SceneFaction = new("animating|sexlab|ostim", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The steps of one function of a script with a key handler (PexKeyStep). A then-part ending in a return
    /// ("If Utility.IsInMenuMode() / Return / EndIf") proves the opposite for the rest of the block around it.</summary>
    private static void KeySteps(PexScript s, string? state, string fname, List<(string Name, string Type)> pars,
        Dictionary<string, string> locals, Dictionary<string, string> vars, List<(int Op, PexValue[] A, List<PexValue> X)> code)
    {
        var handler = fname.Equals("OnKeyDown", Oic) || fname.Equals("OnKeyUp", Oic);
        var fact = new Dictionary<string, KFact>(Cmp);    // temp / local -> the check it holds
        var held = new Dictionary<string, string>(Cmp);   // temp / local -> the key source it holds
        var keyVar = new HashSet<string>(Cmp);            // names holding the handler's key code
        if (handler && pars.Count > 0) keyVar.Add(pars[0].Name);
        var pending = new Dictionary<int, (bool Or, bool Mixed, List<KFact> Facts)>();   // an and / or chain landing on a jump
        var merges = new Dictionary<int, List<string>>();   // a temp tested at a jump: its value at the target is merged
        var regions = new List<(int Start, int End, KPart Part)>();
        var returns = new List<(int Jump, int After, KPart Part)>();

        string? Id(PexValue v) => v.Kind == "id" ? v.Value as string : null;
        static bool IsSelf(string? n) => string.Equals(n, "self", Oic);
        string? TypeOf(string n) => IsSelf(n) ? s.Name : locals.TryGetValue(n, out var t) || vars.TryGetValue(n, out t) ? t
            : pars.FirstOrDefault(p => p.Name.Equals(n, Oic)).Type;
        string? NameOf(PexValue v)
        {
            if (v.Kind == "int") return "code:" + v.Value;
            if (Id(v) is not { } n || IsSelf(n)) return null;
            return held.TryGetValue(n, out var h) ? h : vars.ContainsKey(n) ? Norm(n) : null;
        }
        KFact? FactOf(PexValue v) => Id(v) is { } n && fact.TryGetValue(n, out var f) ? f : null;
        bool IsKey(PexValue v) => Id(v) is { } n && keyVar.Contains(n);
        void Set(PexValue d, KFact? f, string? name, bool key = false)
        {
            if (Id(d) is not { } n) return;
            if (f != null) fact[n] = f; else fact.Remove(n);
            if (name != null) held[n] = name; else held.Remove(n);
            if (key) keyVar.Add(n); else keyVar.Remove(n);
        }
        // what a call's result says when an if tests it: null = nothing (a setting's getter, a held modifier key)
        KFact? Check(string? cls, string? target, string fn, List<PexValue> args)
        {
            if (string.Equals(cls, "Utility", Oic) && fn.Equals("IsInMenuMode", Oic)) return new("guard", "menu");
            if (string.Equals(cls, "UI", Oic) && fn.Equals("IsMenuOpen", Oic))
                return new("guard", args.Count > 0 && string.Equals(args[0].AsString, "Dialogue Menu", Oic) ? "dialogue" : "menu");
            if (string.Equals(cls, "UI", Oic) && fn.Equals("IsTextInputEnabled", Oic)) return new("guard", "menu");
            if (fn.Equals("IsInDialogueWithPlayer", Oic)) return new("guard", "dialogue");
            if (string.Equals(cls, "Input", Oic)) return null;   // Input.IsKeyPressed: a modifier held, not a context
            if (SceneOwner.IsMatch(cls ?? (target != null ? TypeOf(target) : null) ?? "") && SceneCheck.IsMatch(fn)) return new("guard", "scene");
            if (fn.Equals("IsInFaction", Oic) && args.Count > 0 && NameOf(args[0]) is { } fa && SceneFaction.IsMatch(fa)) return new("guard", "scene");
            if (fn.StartsWith("GetValue", Oic) || Key(args) != null) return null;   // a global's / a stored setting's value
            return new("unknown", fn);
        }
        static KPart One(KFact f, bool need) => f.Kind switch
        {
            "key" => need != f.Neg ? new KPart([f.Name], [], false) : KPart.None,
            "guard" => new KPart(null, [need != f.Neg ? f.Name : "!" + f.Name], false),
            "unknown" => new KPart(null, [], true),
            _ => KPart.None,
        };
        static KPart Join(IEnumerable<KPart> parts)
        {
            var l = parts.ToList();
            var keys = l.Where(p => p.Keys != null).SelectMany(p => p.Keys!).Distinct(Cmp).ToList();
            return new KPart(keys.Count > 0 ? keys : null, l.SelectMany(p => p.Guards).Distinct(Cmp).ToList(), l.Any(p => p.Unknown));
        }
        // the condition is AND(facts) (Or: OR(facts)); need = the value it must have for the part to run
        static KPart Part(List<KFact> facts, bool or, bool mixed, bool need)
        {
            if (mixed) return new KPart(null, [], facts.Any(f => f.Kind != "none"));
            if (facts.Count == 1) return One(facts[0], need);
            if (need && !or) return Join(facts.Select(f => One(f, true)));
            if (!need && or) return Join(facts.Select(f => One(f, false)));
            // either key of "keyCode == A || keyCode == B"; anything else in an or (or a failed and) proves nothing
            if (need && facts.All(f => f.Kind == "key" && !f.Neg)) return new KPart(facts.Select(f => f.Name).Distinct(Cmp).ToList(), [], false);
            return new KPart(null, [], need && facts.Any(f => f.Kind != "none"));
        }

        var steps = new List<PexKeyStep>();
        var stepAt = new List<(int At, string? Calls, string? Registers, string? Other)>();
        for (var i = 0; i < code.Count; i++)
        {
            var (op, a, x) = code[i];
            if (merges.Remove(i, out var merged))
                foreach (var t in merged)
                    if (!(op is OpJmpT or OpJmpF && string.Equals(Id(a[0]), t, Oic)) && fact.ContainsKey(t)) fact[t] = new("unknown", "merged");
            switch (op)
            {
                case 10 or 13 or 14: // not / assign / cast: dest src
                {
                    var f = FactOf(a[1]);
                    Set(a[0], f is null ? null : op == 10 ? f with { Neg = !f.Neg } : f, op == 10 ? null : NameOf(a[1]), op != 10 && IsKey(a[1]));
                    if (op == 13 && Id(a[0]) is { } to && !locals.ContainsKey(to) && vars.ContainsKey(to)) stepAt.Add((i, null, null, null));
                    break;
                }
                case >= 1 and <= 9 or 11 or 12 or 27 or 30 or 31 or 32: // arithmetic, negate, strcat, arrays: dest first
                    Set(a[0], null, null);
                    break;
                case 34 or 35:
                    Set(a[1], null, null);
                    break;
                case 15: // compare ==: dest a b
                {
                    var (l, r) = (a[1], a[2]);
                    if (IsKey(l) != IsKey(r)) { Set(a[0], new("key", NameOf(IsKey(l) ? r : l) ?? "?"), null); break; }
                    var (fl, fr) = (FactOf(l), FactOf(r));
                    // "Utility.IsInMenuMode() == False"
                    if (fl is { Kind: "guard" } && r.Kind == "bool") Set(a[0], fl with { Neg = (bool)r.Value! ? fl.Neg : !fl.Neg }, null);
                    else if (fr is { Kind: "guard" } && l.Kind == "bool") Set(a[0], fr with { Neg = (bool)l.Value! ? fr.Neg : !fr.Neg }, null);
                    else Set(a[0], fl is { Kind: "guard" or "unknown" } || fr is { Kind: "guard" or "unknown" } ? new("unknown", "compare") : null, null);
                    break;
                }
                case >= 16 and <= 19: // < <= > >=: no rule
                    Set(a[0], FactOf(a[1]) is { Kind: "guard" or "unknown" } || FactOf(a[2]) is { Kind: "guard" or "unknown" } || IsKey(a[1]) || IsKey(a[2])
                        ? new("unknown", "compare") : null, null);
                    break;
                case OpPropGet: // propget name object dest
                    Set(a[2], null, a[0].Value as string);
                    break;
                case OpPropSet:
                    stepAt.Add((i, null, null, null));
                    break;
                case OpCallMethod or OpCallStatic or OpCallParent:
                {
                    var fn = (op == OpCallStatic ? a[1].Value : a[0].Value) as string ?? "";
                    var cls = op == OpCallStatic ? a[0].Value as string : null;
                    var target = op == OpCallMethod ? Id(a[1]) : null;
                    var dest = op switch { OpCallMethod => a[2], OpCallStatic => a[2], _ => a[1] };
                    var name = fn.StartsWith("GetValue", Oic) && target != null ? NameOf(a[1]) : Key(x) is { } k ? k : null;
                    Set(dest, op == OpCallParent ? new("unknown", fn) : Check(cls, target, fn, x), name);
                    if (fn.Equals("RegisterForKey", Oic)) { stepAt.Add((i, null, x.Count > 0 ? NameOf(x[0]) ?? "?" : "?", null)); break; }
                    if (fn.StartsWith("Get", Oic) || fn.StartsWith("Is", Oic) || fn.StartsWith("Has", Oic) || fn.StartsWith("Find", Oic) ||
                        fn.StartsWith("Trace", Oic) || fn.StartsWith("Wait", Oic) || fn.StartsWith("Unregister", Oic) || RandomFns.Contains(fn)) break;
                    var self = op == OpCallMethod ? IsSelf(target) : op == OpCallStatic && string.Equals(cls, s.Name, Oic);
                    var on = self ? null : op == OpCallParent ? "parent" : cls ?? (target != null ? TypeOf(target) : null);
                    stepAt.Add((i, self ? fn.ToLowerInvariant() : null, null, on == null ? null : $"{on}.{fn}".ToLowerInvariant()));
                    break;
                }
                case OpJmpT or OpJmpF when a[1].Value is int off && off > 1:
                {
                    var c = Id(a[0]);
                    var facts = new List<KFact>();
                    var (or, mixed) = (op == OpJmpT, false);
                    if (pending.Remove(i, out var p)) { facts.AddRange(p.Facts); mixed = p.Mixed; or = p.Or; }
                    facts.Add(FactOf(a[0]) ?? new KFact("none", ""));
                    var to = i + off;
                    // "A && B": jmpf T lands on another jump on T (jmpt for "A || B") - the chain goes on there
                    if (c != null && to < code.Count && code[to].Op is OpJmpT or OpJmpF && string.Equals(Id(code[to].A[0]), c, Oic))
                    {
                        var chainOr = op == OpJmpT;
                        pending[to] = pending.TryGetValue(to, out var q)
                            ? (q.Or, true, q.Facts.Concat(facts).ToList())
                            : (chainOr, mixed || p.Facts != null && p.Or != chainOr, facts);
                    }
                    else if (c != null && to < code.Count)
                    {
                        if (!merges.TryGetValue(to, out var ml)) merges[to] = ml = [];
                        ml.Add(c);
                    }
                    var thenNeed = op == OpJmpF;
                    regions.Add((i + 1, to, Part(facts, or, mixed, thenNeed)));
                    var last = to - 1;
                    if (last < code.Count && code[last].Op == OpJmp && code[last].A[0].Value is int els && els > 0)
                        regions.Add((to, last + els, Part(facts, or, mixed, !thenNeed)));
                    // the compiler ends "If X / Return / EndIf" with "return, jmp 1"; a return inside an inner if is no
                    // early return of this one
                    var ret = last < code.Count && code[last].Op == OpReturn ? last
                        : last < code.Count && code[last].Op == OpJmp && last - 1 > i && code[last - 1].Op == OpReturn ? last - 1 : -1;
                    if (ret > 0 && !Enumerable.Range(i + 1, ret - i - 1).Any(k => code[k].Op is OpJmp or OpJmpT or OpJmpF &&
                            code[k].A[code[k].Op == OpJmp ? 0 : 1].Value is int ko && k + ko > ret))
                        returns.Add((i, to, Part(facts, or, mixed, !thenNeed)));
                    break;
                }
            }
        }
        // after "If X / Return / EndIf" the rest of the enclosing block runs only when X is false
        var blocks = regions.ToList();
        foreach (var (jump, after, part) in returns)
        {
            var end = blocks.Where(b => b.Start <= jump && jump < b.End).Select(b => b.End).DefaultIfEmpty(code.Count).Min();
            if (after < end) regions.Add((after, end, part));
        }
        foreach (var (at, calls, registers, other) in stepAt)
        {
            var around = regions.Where(g => g.Start <= at && at < g.End).ToList();
            var keys = around.Where(g => g.Part.Keys != null).OrderBy(g => g.End - g.Start).Select(g => g.Part.Keys!).FirstOrDefault() ?? [];
            var step = new PexKeyStep(keys, around.SelectMany(g => g.Part.Guards).Distinct(Cmp).Order(StringComparer.Ordinal).ToList(),
                around.Any(g => g.Part.Unknown), calls, registers, other);
            if (!steps.Any(o => o.Calls == step.Calls && o.Registers == step.Registers && o.Other == step.Other && o.Unknown == step.Unknown &&
                                o.Keys.SequenceEqual(step.Keys) && o.Guards.SequenceEqual(step.Guards)))
                steps.Add(step);
        }
        if (steps.Count > 0) s.KeyFunctions.Add(new PexKeyFunction(string.IsNullOrEmpty(state) ? null : state, fname, steps));
    }
}
