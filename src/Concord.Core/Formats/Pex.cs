using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>A literal or identifier argument of a Papyrus instruction.</summary>
public sealed record PexValue(string Kind, object? Value)
{
    public bool IsLiteral => Kind is "str" or "int" or "float" or "bool";
    public string? AsString => Kind == "str" ? (string?)Value : null;
}

/// <summary>A call found in a script: callmethod ("method"), callstatic ("static") or callparent ("parent").
/// State is the script state the calling function belongs to (null/empty = the default state).
/// Shown = per argument, what a compiler temp ("::temp199") was last made from before the call ("GoldBase.GetValue()",
/// "(Form)Gold001"; one assignment back, nested temps expanded while short); null for other arguments.</summary>
public sealed record PexCall(string Op, string? Class, string Function, string? Target, string? State, string InFunction, List<PexValue> Args,
    List<string?>? Shown = null, List<PexParamIs>? ParamIs = null)
{
    /// <summary>An argument as a reader wants it: a literal as is, a temp as what it was made from, a name in angle brackets.</summary>
    public string Arg(int i)
    {
        var a = Args[i];
        if (a.IsLiteral) return Convert.ToString(a.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        return "<" + (Shown is { } sh && i < sh.Count && sh[i] != null ? sh[i] : a.Value is string n ? Pex.Norm(n) : a.Value) + ">";
    }
}

/// <summary>A call runs only where parameter Param equals Value: the then-part of "if a_page == "$General"" or
/// "if a_page == Pages[0]" (Element = "Pages[0]", Value = what the script's own code stores there, or null). Outer
/// tests first. Read for MCM pages when no decompiled source is at hand.</summary>
public sealed record PexParamIs(string Param, string? Value, string? Element = null);

public sealed record PexFunction(string? State, string Name, string Returns, List<(string Name, string Type)> Params,
    bool Native, bool Global);

/// <summary>What a call site hands a function: argument Arg of Function (on an object of TargetType - this script for a
/// call on self) comes from Source, in the caller's InFunction. The way back from a roll's chance that is a parameter
/// ("MaybeKidnap(Config.KidnapChance)") to the setting behind it.</summary>
public sealed record PexArgSource(string Function, string? TargetType, int Arg, PexSource Source, string InFunction);

/// <summary>What a stretch of code does, for rule B11: Chatter = it notifies, shows a message, says or plays a sound
/// itself; Other = it sets a property or a script variable; Calls = the other functions it calls ("type.function",
/// lower case) - chatter too only if each of them does nothing but chatter (worked out over the mod's scripts).
/// Getters, traces, rolls and waits are nothing. Reads = the values it reads from elsewhere, lower case: a getter
/// ("type.getfoo"), a stored key ("key:name"), a global ("global:name"), another object's property ("type.prop") - what
/// a message reports and a HUD widget shows (rule B11).</summary>
public sealed record PexEffects(bool Chatter, bool Other, List<string> Calls, List<string>? Reads = null);

/// <summary>An if a value decides: Rule = the value it must have for the guarded code to run (as GateRules; null =
/// unproven); Does = what the guarded code does (PexEffects).</summary>
public sealed record PexGateUse(PexSource Cond, string? Rule, string InFunction, PexEffects Does);

/// <summary>A value a script writes outside its own variables: a global's SetValue / SetValueInt / Mod ("global"), or a
/// property set on an object ("property", propset; Owner = the variable holding the object, null = self, "A.B" = a
/// property read from A). Through = the same-script helper the global was handed to: Chesko's
/// MenuHandler_Toggle(msgOn, msgOff, _Frost_Setting_X) sets its parameter, so the write is _Frost_Setting_X's.
/// DrivenBy = the script variable whose value is written or whose if decides the write: an MCM's
/// "if DripPlayer / _WetQuest._WetDripPlayerToggle.SetValue(1)" -> DripPlayer, "if option == Rate_OID / ..." -> Rate_OID.</summary>
public sealed record PexWrite(string Via, string Name, string? Owner, string? OwnerType, string? State, string InFunction,
    PexValue? Value, string? DrivenBy, string? Through = null);

/// <summary>Where a value comes from. Kind: variable (this script's own; Name = its name), property (another object's,
/// Name = "Owner.Property"), global (Name = the global's property name), key (a StorageUtil / JsonUtil key or an MCM
/// Helper setting "iChance:General"), literal (Name = the value), call (Name = the function whose result it is), param.
/// Type = for a property, the script type of the object it is read from (an MCM script's: the menu's variable).</summary>
public sealed record PexSource(string Kind, string Name, string? Type = null)
{
    public override string ToString() => Kind is "variable" or "literal" ? Name : $"{Kind} {Name}";
}

/// <summary>What a roll's result is compared with, as "roll Op Against" (the comparison turned around when the roll
/// stands on the right).</summary>
public sealed record PexChance(string Op, PexSource Against);

/// <summary>A random roll (Utility.RandomInt / RandomFloat). Chances = what its result is compared with - none means
/// it picks (an index, an amount) rather than decides; Gates = the if-conditions around the call, outer first (the
/// switches that can stop the roll); Does = functions called where its comparison holds. GateRules = for each gate, the
/// value its source must have for the roll to run ("true", "false", "== 1", "> 0" ...), read from the jump's direction,
/// "not" and a comparison with a literal; null where that is not proven (a compound and / or condition, a comparison
/// with another variable, the same gate on both sides, an if that does not enclose what the roll runs).
/// Plain = the roll's comparison is tested by a plain if (not part of an and / or): what Does lists runs only when the
/// comparison holds. A gate rule is kept only where its if encloses that test and everything it runs - a switch that
/// stops the roll in "Chance >= 100 || Random &lt;= Chance" turns the result on, not off.
/// TestGates / TestGateRules: the ifs around the roll's test but not around the call ("r = Random(); if Enabled; if r &lt;
/// Chance ..."), with their rules on the same terms.</summary>
public sealed record PexRoll(string? State, string InFunction, string Function, List<PexValue> Args, List<PexChance> Chances,
    List<PexSource> Gates, List<string> Does, List<string?>? GateRules = null, bool Plain = false,
    List<PexSource>? TestGates = null, List<string?>? TestGateRules = null);

/// <summary>Everything Concord needs from one compiled script, without a decompiler.</summary>
public sealed class PexScript
{
    public string Source { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Parent { get; set; }
    /// <summary>When the compiler wrote it (the header's time stamp, Unix seconds; 0 when none).</summary>
    public long Compiled { get; set; }
    public List<(string Name, string Type)> Properties { get; } = [];
    /// <summary>Script variables (an auto property's backing variable "::Rate_var" as Rate).</summary>
    public List<(string Name, string Type)> Variables { get; } = [];
    public List<PexFunction> Functions { get; } = [];
    /// <summary>Script types this script needs to link: parent, property/variable/parameter/local types, static-call classes.</summary>
    public SortedSet<string> Needs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<PexCall> Calls { get; } = [];
    /// <summary>The sources of call arguments that are not literals (PexArgSource).</summary>
    public List<PexArgSource> ArgSources { get; } = [];
    /// <summary>Every if a value decides, once per function and rule (PexGateUse).</summary>
    public List<PexGateUse> GateUses { get; } = [];
    /// <summary>What each function does as a whole (by name, lower case; PexEffects) - for helpers like notify(msg).</summary>
    public Dictionary<string, PexEffects> FunctionEffects { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Globals it sets and properties it sets on objects, in instruction order (helper flows last).</summary>
    public List<PexWrite> Writes { get; } = [];
    /// <summary>Random rolls, with what decides them.</summary>
    public List<PexRoll> Rolls { get; } = [];
    /// <summary>What each script variable is assigned from, in any function (literals left out): the way back from a
    /// variable a roll reads to the MCM property or global it was copied from.</summary>
    public Dictionary<string, List<PexSource>> VariableSources { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Script variables and properties this script's code writes, in any function (an auto property by its own
    /// name; a property set on self, e.g. a parent's "Pages = new String[3]"). An unbound property in this set is filled
    /// at runtime, not forgotten (Verify.HcCheck).</summary>
    public SortedSet<string> Assigned { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Script variables and properties this script's code reads (an auto property by its own name; a parent's as the
    /// child reads it on self), each with the functions that do. A property in no script's list is never missed when empty
    /// (Verify.LostSettings).</summary>
    public Dictionary<string, SortedSet<string>> Reads { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Of Reads, the functions that also ask whether the value is there at all ("if Reward").</summary>
    public Dictionary<string, SortedSet<string>> Asks { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Of Reads, the functions that call something on the object, or hand it to a call on another object (not to the script's
    /// own or a static function, which may take nothing for an answer), before the first jump and before they look whether it is there or fill it.</summary>
    public Dictionary<string, SortedSet<string>> UsesAtOnce { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Of Assigned, what some function fills that does not use it before (UsesAtOnce).</summary>
    public SortedSet<string> FillsFirst { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Properties this script reads on other objects: the name and the type of the object (null = not known).</summary>
    public HashSet<(string Name, string? Type)> OuterReads { get; } = [];
    /// <summary>The value each script variable starts with (an auto property's by the property's name).</summary>
    public Dictionary<string, PexValue> Defaults { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedSet<string> Strings { get; } = new(StringComparer.Ordinal);
    /// <summary>Every string literal per function ("state.function" or "function"), in instruction order. Used to read
    /// things like an MCM's page list (string array filled in OnConfigInit) without a decompiler.</summary>
    public Dictionary<string, List<string>> FunctionStrings { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What each function does and under which checks (PexKeyFunction) - only in a script with an OnKeyDown /
    /// OnKeyUp handler (the hotkey contexts).</summary>
    public List<PexKeyFunction> KeyFunctions { get; } = [];

    /// <summary>Mod events this script listens for (RegisterForModEvent) and sends (SendModEvent / ModEvent.Create).</summary>
    public (List<string> Listens, List<string> Sends) ModEvents()
    {
        var listen = new SortedSet<string>(StringComparer.Ordinal);
        var send = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var c in Calls)
        {
            var first = c.Args.Count > 0 ? c.Args[0].AsString : null;
            if (first == null) continue;
            if (c.Function.Equals("RegisterForModEvent", StringComparison.OrdinalIgnoreCase)) listen.Add(first);
            else if (c.Function.Equals("SendModEvent", StringComparison.OrdinalIgnoreCase)) send.Add(first);
            else if (c.Function.Equals("Create", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(c.Class, "ModEvent", StringComparison.OrdinalIgnoreCase)) send.Add(first);
        }
        return (listen.ToList(), send.ToList());
    }
}

/// <summary>Reader for Skyrim .pex files (big-endian, magic 0xFA57C0DE).</summary>
public static partial class Pex
{
    // opcode -> fixed argument count; 23 callmethod, 24 callparent, 25 callstatic carry varargs after these.
    private static readonly int[] Args =
        [0, 3, 3, 3, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3, 1, 2, 2, 3, 2, 3, 1, 3, 3, 3, 2, 2, 3, 3, 4, 4];

    private const int OpJmp = 20, OpJmpT = 21, OpJmpF = 22, OpCallMethod = 23, OpCallParent = 24, OpCallStatic = 25,
        OpPropGet = 28, OpPropSet = 29;
    private static readonly HashSet<string> Prims = new(StringComparer.OrdinalIgnoreCase)
        { "", "none", "int", "float", "bool", "string", "var" };
    private static readonly HashSet<string> GlobalSetters = new(StringComparer.OrdinalIgnoreCase) { "SetValue", "SetValueInt", "Mod" };
    private static readonly HashSet<string> KeyWords = new(StringComparer.OrdinalIgnoreCase) { "OnKeyDown", "OnKeyUp", "RegisterForKey", "OnPlayerLoadGame", "OnGameReload" };
    private static readonly HashSet<string> RandomFns = new(StringComparer.OrdinalIgnoreCase) { "RandomInt", "RandomFloat" };

    /// <summary>The key a getter's string arguments name: an MCM Helper setting ("iChance:General") first, else the first
    /// string that is not a file (JsonUtil's file comes before its key).</summary>
    private static string? Key(IEnumerable<PexValue> args)
    {
        var strings = args.Select(a => a.AsString).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
        return strings.FirstOrDefault(x => x.Contains(':') && !x.Contains('/') && !x.Contains('\\'))
               ?? strings.FirstOrDefault(x => !x.Contains('/') && !x.Contains('\\') &&
                                              !x.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !x.EndsWith(".ini", StringComparison.OrdinalIgnoreCase));
    }
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    // looked up once (every string of every script is read with it); after the provider is registered
    private static readonly Encoding Cp1252;

    static Pex()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Cp1252 = Encoding.GetEncoding(1252);
    }

    public static PexScript Read(string path) => Parse(File.ReadAllBytes(path));

    public static PexScript Parse(byte[] data) => Parse(data, null);

    /// <summary>What the script does, as one hash: two copies with the same one run the same code. When it was compiled, by
    /// whom, line numbers, the order things are listed in and the spelling of names in upper or lower case do not count.</summary>
    public static string Fingerprint(byte[] data)
    {
        var text = new StringBuilder();
        Parse(data, text);
        var blocks = text.ToString().Split('\f');
        Array.Sort(blocks, StringComparer.Ordinal);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\f', blocks))))[..32];
    }

    private static PexScript Parse(byte[] data, StringBuilder? print)
    {
        var r = new Reader(data);
        if (r.U32() != 0xFA57C0DE) throw new InvalidDataException("not a Skyrim pex");
        r.U8(); r.U8(); r.U16();
        var compiled = (long)((ulong)r.U32() << 32 | r.U32());
        var s = new PexScript { Source = r.WStr(), Compiled = compiled };
        r.WStr(); r.WStr(); // user, machine
        var st = new string[r.U16()];
        for (var i = 0; i < st.Length; i++) st[i] = r.WStr();
        if (r.U8() != 0) // debug info
        {
            r.Skip(8);
            for (int i = 0, n = r.U16(); i < n; i++)
            {
                r.U16(); r.U16(); r.U16(); r.U8();
                r.Skip(2 * r.U16());
            }
        }
        for (int i = 0, n = r.U16(); i < n; i++) { r.U16(); r.U8(); } // user flags
        // a script that handles or registers keys, or runs at a load: every function's steps are read (KeySteps), for the hotkey
        // contexts and for "does it register this key again at every load"
        var keyScript = st.Any(x => KeyWords.Contains(x));

        var vars = new Dictionary<string, string>(Cmp);   // script variable (incl. "::X_var" auto-property backing) -> type
        var setters = new Dictionary<string, HashSet<int>>(Cmp);   // function -> parameters it sets as a global
        var forwards = new List<(string From, int Param, string To, int Arg)>();   // a parameter handed on to another function
        var flows = new List<(string To, int Arg, PexWrite Write)>();   // a global handed to a same-script function
        var elements = new Dictionary<string, string>(Cmp);   // "Pages[0]" -> the string literal the script stores there

        string Type(int idx)
        {
            var t = st[idx];
            var b = t.EndsWith("[]") ? t[..^2] : t;
            if (!Prims.Contains(b)) s.Needs.Add(b);
            return t;
        }

        PexValue Val()
        {
            var k = r.U8();
            switch (k)
            {
                case 1: return new PexValue("id", st[r.U16()]);
                case 2:
                    var str = st[r.U16()];
                    s.Strings.Add(str);
                    return new PexValue("str", str);
                case 3: return new PexValue("int", r.I32());
                case 4: return new PexValue("float", r.F32());
                case 5: return new PexValue("bool", r.U8() != 0);
                default: return new PexValue("none", null);
            }
        }

        void Print(PexValue v) => print!.Append(' ').Append(v.Kind).Append(':')
            .Append(v.Kind == "id" ? ((string)v.Value!).ToLowerInvariant() : Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture));

        // which of its own variables and properties a function reads, and which properties of other objects
        void ReadBy(string fname, List<(string Name, string Type)> pars, Dictionary<string, string> locals,
            List<(int Op, PexValue[] A, List<PexValue> X)> code)
        {
            void Put(Dictionary<string, SortedSet<string>> to, string name)
            {
                if (!to.TryGetValue(name, out var by)) to[name] = by = new SortedSet<string>(Cmp);
                by.Add(fname);
            }
            void Add(string name) => Put(s.Reads, name);
            var straight = true;
            var settled = new HashSet<string>(Cmp);      // asked for or filled so far
            var held = new Dictionary<string, string>(Cmp);   // a local -> the own variable it was copied or cast from
            string? Own(PexValue v) => v is not { Kind: "id", Value: string n } ? null : locals.ContainsKey(n) ? held.GetValueOrDefault(n) : vars.TryGetValue(n, out var its) && !Prims.Contains(its) ? Norm(n) : null;
            var used = new HashSet<string>(Cmp);
            void AtOnce(PexValue v)
            {
                if (straight && Own(v) is { } n && !settled.Contains(n) && used.Add(n)) Put(s.UsesAtOnce, n);
            }
            void Fills(string name)
            {
                settled.Add(name);
                if (!used.Contains(name)) s.FillsFirst.Add(name);
            }
            foreach (var (op, a, x) in code)
            {
                // the operands that are names of functions, classes and properties, and the one the result goes to
                var (skip, dest) = op switch
                {
                    OpCallMethod => (1, 2), OpCallStatic => (2, 2), OpCallParent => (1, 1), OpPropGet => (1, 2), OpPropSet => (1, -1),
                    34 or 35 => (0, 1), 33 => (0, -1), >= 1 and <= 19 or 27 or 30 or 31 or 32 => (0, 0), _ => (0, -1),
                };
                for (var i = skip; i < a.Length; i++)
                    if (i != dest && a[i].Kind == "id" && a[i].Value is string n && vars.ContainsKey(n) && !locals.ContainsKey(n)) Add(Norm(n));
                foreach (var v in x)
                    if (v.Kind == "id" && v.Value is string n && vars.ContainsKey(n) && !locals.ContainsKey(n)) Add(Norm(n));
                // "if Reward": a jump on it, "not" of it, a cast to a yes or no, or a comparison with None
                var asked = op switch
                {
                    21 or 22 => a[0],
                    10 => a[1],
                    14 when a[0].Value is string to && locals.GetValueOrDefault(to) is { } t && t.Equals("bool", StringComparison.OrdinalIgnoreCase) => a[1],
                    15 => a[1].Kind == "none" ? a[2] : a[2].Kind == "none" ? a[1] : null,
                    _ => null,
                };
                if (asked is { Kind: "id", Value: string q } && vars.ContainsKey(q) && !locals.ContainsKey(q)) Put(s.Asks, Norm(q));
                if (op == OpCallMethod)
                {
                    AtOnce(a[1]);
                    if (a[1].Value is not string to3 || !to3.Equals("self", StringComparison.OrdinalIgnoreCase)) x.ForEach(AtOnce);
                }
                if (asked != null && Own(asked) is { } looked) settled.Add(looked);
                if (op is OpJmp or OpJmpT or OpJmpF) straight = false;
                if (DestOf(op, a) is { } to2)
                {
                    if (locals.ContainsKey(to2)) { if (op is 13 or 14 && Own(a[1]) is { } from) held[to2] = from; else held.Remove(to2); }
                    else if (op != 33 && vars.ContainsKey(to2)) Fills(Norm(to2));   // 33 sets one element: that makes no list
                }
                if (op == OpPropSet && a[1].Value is string me && me.Equals("self", StringComparison.OrdinalIgnoreCase)) Fills(a[0].Value as string ?? "");
                if (op != OpPropGet || a[0].Value is not string prop || a[1].Value is not string on) continue;
                if (on.Equals("self", StringComparison.OrdinalIgnoreCase)) { Add(prop); continue; }
                var type = locals.TryGetValue(on, out var lt) ? lt : pars.FirstOrDefault(p => p.Name.Equals(on, StringComparison.OrdinalIgnoreCase)).Type
                    ?? vars.GetValueOrDefault(on);
                s.OuterReads.Add((prop, type));
            }
        }

        void Function(string? state, string fname)
        {
            var key = string.IsNullOrEmpty(state) ? fname : state + "." + fname;
            var fstrings = new List<string>();
            s.FunctionStrings[key] = fstrings;
            var ret = Type(r.U16());
            r.U16(); r.U32();
            var fl = r.U8();
            print?.Append($"\ffn {key} {ret} {fl}".ToLowerInvariant());
            var pars = new List<(string, string)>();
            for (int i = 0, n = r.U16(); i < n; i++) { var pn = st[r.U16()]; pars.Add((pn, Type(r.U16()))); print?.Append($" {pars[^1]}".ToLowerInvariant()); }
            var locals = new Dictionary<string, string>(Cmp);
            for (int i = 0, n = r.U16(); i < n; i++) { var ln = st[r.U16()]; locals[ln] = Type(r.U16()); }
            var code = new List<(int Op, PexValue[] A, List<PexValue> X)>();
            var made = new Dictionary<string, string>(Cmp);   // temp -> what it was last made from (PexCall.Shown)
            var firstCall = s.Calls.Count;
            for (int i = 0, n = r.U16(); i < n; i++)
            {
                var op = r.U8();
                if (op >= Args.Length) throw new InvalidDataException($"unknown opcode {op}");
                var a = new PexValue[Args[op]];
                for (var j = 0; j < a.Length; j++) a[j] = Val();
                if (print != null) { print.Append($"\n{op}"); foreach (var v in a) Print(v); }
                foreach (var v in a) if (v.Kind == "str") fstrings.Add((string)v.Value!);
                if (op is not (OpCallMethod or OpCallParent or OpCallStatic)) { code.Add((op, a, [])); Made(made, locals, op, a, []); continue; }
                var cnt = Val();
                var extra = new List<PexValue>();
                var m = cnt.Kind == "int" ? (int)cnt.Value! : 0;
                for (var j = 0; j < m; j++) extra.Add(Val());
                if (print != null) foreach (var v in extra) Print(v);
                code.Add((op, a, extra));
                foreach (var v in extra) if (v.Kind == "str") fstrings.Add((string)v.Value!);
                var shown = extra.Select(v => v.Kind == "id" && v.Value is string t && made.TryGetValue(t, out var e) ? e : null).ToList();
                if (shown.All(x => x == null)) shown = null;
                switch (op)
                {
                    case OpCallMethod: // callmethod <function> <self> <dest> [args]
                        s.Calls.Add(new PexCall("method", null, a[0].Value as string ?? "", a[1].Value as string, state, fname, extra, shown));
                        break;
                    case OpCallStatic: // callstatic <class> <function> <dest> [args]
                        var cls = a[0].Value as string;
                        if (cls != null && !Prims.Contains(cls)) s.Needs.Add(cls);
                        s.Calls.Add(new PexCall("static", cls, a[1].Value as string ?? "", null, state, fname, extra, shown));
                        break;
                    default: // callparent <function> <dest> [args]
                        s.Calls.Add(new PexCall("parent", null, a[0].Value as string ?? "", null, state, fname, extra, shown));
                        break;
                }
                Made(made, locals, op, a, extra);
            }
            s.Functions.Add(new PexFunction(state, fname, ret, pars, (fl & 2) != 0, (fl & 1) != 0));
            ParamTests(s, pars, code, firstCall, elements);
            Trace(state, fname, pars, locals, code);
            ReadBy(fname, pars, locals, code);
            if (keyScript) KeySteps(s, state, fname, pars, locals, vars, code);
        }

        // One pass over a function. Temps and locals remember what they were made from: the script variable (cast,
        // assign, compare - for DrivenBy), the global or object they hold (propget), the literal they were cast from,
        // their source (PexSource) and the roll they carry. Every forward if / else range is marked with its condition,
        // so a write knows what decides it and a roll knows the switches around it.
        void Trace(string? state, string fname, List<(string Name, string Type)> pars, Dictionary<string, string> locals,
            List<(int Op, PexValue[] A, List<PexValue> X)> code)
        {
            // CONCORD_PEX_DUMP=Script.Function or Script.State.Function: its instructions to stderr (to check what Trace reads)
            if (Environment.GetEnvironmentVariable("CONCORD_PEX_DUMP") is { } dump &&
                (dump.Equals($"{s.Name}.{fname}", StringComparison.OrdinalIgnoreCase) || dump.Equals($"{s.Name}.{state}.{fname}", StringComparison.OrdinalIgnoreCase)))
                for (var i = 0; i < code.Count; i++)
                    Console.Error.WriteLine($"{i,4} op{code[i].Op,-3} {string.Join("  ", code[i].A.Concat(code[i].X).Select(v => $"{v.Kind}:{v.Value}"))}");
            var param = new Dictionary<string, int>(Cmp);
            for (var i = 0; i < pars.Count; i++) param.TryAdd(pars[i].Name, i);
            var origin = new Dictionary<string, string?>(Cmp);
            var read = new Dictionary<string, (string Name, string? Owner, string? OwnerType)>(Cmp);
            var lit = new Dictionary<string, PexValue>(Cmp);   // temp -> the literal it was cast / assigned from
            var srcOf = new Dictionary<string, PexSource>(Cmp);
            var rnd = new Dictionary<string, int>(Cmp);        // temp -> the roll (s.Rolls index) its value comes from
            var rcmp = new Dictionary<string, int>(Cmp);       // temp -> the roll whose comparison it holds
            var regions = new List<(int Start, int End, PexSource Cond, string? When)>();
            // a condition temp: what it tests ("Config.Enabled", "== 1", negated by a "not")
            var conds = new Dictionary<string, (PexSource Src, string? Op, string? Lit, bool Neg)>(Cmp);
            var defAt = new Dictionary<string, int>(Cmp);   // name -> the instruction that last wrote it
            var tainted = new HashSet<string>(Cmp);         // made from a merged value: never a provable condition
            var computed = new HashSet<string>(Cmp);        // arithmetic on a source: "x - 1 == 0" is no rule on x
            var rollTest = new Dictionary<int, (int Jump, int End, bool Plain)>();   // roll -> the if that tests its comparison
            var aroundOf = new Dictionary<int, List<(int Start, int End, PexSource Cond, string? When)>>();
            var curI = 0;
            // instructions some jump lands on: a temp written before one of them and tested after it holds an and / or
            var targets = new HashSet<int>();
            for (var j = 0; j < code.Count; j++)
            {
                var (jop, ja, _) = code[j];
                if (jop == OpJmp && ja.Length > 0 && ja[0].Value is int o1) targets.Add(j + o1);
                else if (jop is OpJmpT or OpJmpF && ja.Length > 1 && ja[1].Value is int o2) targets.Add(j + o2);
            }
            var does = new List<(int Start, int End, int Roll)>();
            var gov = new string?[code.Count];
            var govStart = new int[code.Count];
            Array.Fill(govStart, -1);

            string? Id(PexValue v) => v.Kind == "id" ? v.Value as string : null;
            static bool IsSelf(string? n) => string.Equals(n, "self", StringComparison.OrdinalIgnoreCase);
            string? TypeOf(string n) => IsSelf(n) ? s.Name
                : locals.TryGetValue(n, out var t) || vars.TryGetValue(n, out t) ? t
                : param.TryGetValue(n, out var p) ? pars[p].Type : null;
            // the script variable a value comes from: the variable itself, or what a temp / local was last made from
            string? Own(PexValue v) => Id(v) is not { } n || param.ContainsKey(n) ? null
                : locals.ContainsKey(n) ? origin.GetValueOrDefault(n)
                : vars.ContainsKey(n) ? Norm(n) : null;
            PexSource? Src(PexValue v)
            {
                if (v.IsLiteral) return new PexSource("literal", Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "");
                if (Id(v) is not { } n || IsSelf(n)) return null;
                if (param.ContainsKey(n)) return new PexSource("param", n);
                if (locals.ContainsKey(n)) return srcOf.GetValueOrDefault(n);
                return vars.ContainsKey(n) ? new PexSource("variable", Norm(n)) : null;
            }
            // a named source over a literal: "Chance * 100" comes from Chance
            static PexSource? Prefer(PexSource? x, PexSource? y) => x is { Kind: not "literal" } ? x : y is { Kind: not "literal" } ? y : x ?? y;
            int? Roll(PexValue v) => Id(v) is { } n && rnd.TryGetValue(n, out var r) ? r : null;
            // the global or object a name holds: a script variable, or a property a temp was read from
            (string Name, string? Owner, string? OwnerType)? Holds(string n) => read.TryGetValue(n, out var g) ? g
                : vars.ContainsKey(n) ? (Norm(n), null, null) : null;
            // an object no variable holds (a call's result, cast) is named by its type: "(dflowsoldscript)"
            string? OwnerOf(string n) => IsSelf(n) ? null
                : read.TryGetValue(n, out var g) ? (g.Owner != null ? g.Owner + "." : "") + g.Name
                : n.StartsWith("::temp", StringComparison.OrdinalIgnoreCase) ? $"({TypeOf(n)})" : Norm(n);
            PexValue Value(PexValue v) => Id(v) is { } n && lit.TryGetValue(n, out var l) ? l : v;
            string? Dest(PexValue v, string? own, (string, string?, string?)? holds = null, PexValue? literal = null, PexSource? source = null)
            {
                if (Id(v) is not { } d) return null;
                origin[d] = own;
                if (holds is { } h) read[d] = h; else read.Remove(d);
                if (literal is { IsLiteral: true }) lit[d] = literal; else lit.Remove(d);
                if (source != null) srcOf[d] = source; else srcOf.Remove(d);
                rnd.Remove(d);
                rcmp.Remove(d);
                conds.Remove(d);
                tainted.Remove(d);
                computed.Remove(d);
                defAt[d] = curI;
                return d;
            }
            // a local read at curI may hold a value from more than one path (an and / or, a value set in an if): a jump
            // lands between its last write and here
            bool Merged(PexValue v) => Id(v) is { } n && (tainted.Contains(n) ||
                locals.ContainsKey(n) && defAt.TryGetValue(n, out var df) && targets.Any(t => t > df && t <= curI));
            // the value a condition's source must have for the condition to be needTrue
            static string When((PexSource Src, string? Op, string? Lit, bool Neg) c, bool needTrue)
            {
                var t = needTrue != c.Neg;
                if (c.Op == null) return t ? "true" : "false";
                if (t) return $"{c.Op} {c.Lit}";
                return c.Op switch { "==" => "!=", "<" => ">=", "<=" => ">", ">" => "<=", _ => "<" } + " " + c.Lit;
            }
            void Mark(int start, int end, string own)
            {
                for (var j = start; j < Math.Min(end, code.Count); j++)
                    if (start > govStart[j]) { gov[j] = own; govStart[j] = start; }
            }
            // an if's then-part, and its else-part when the then-part ends with a jump over it
            IEnumerable<(int Start, int End)> Branches(int i, int off)
            {
                yield return (i + 1, i + off);
                var last = i + off - 1;
                if (last < code.Count && code[last].Op == OpJmp && code[last].A[0].Value is int els && els > 0)
                    yield return (i + off, last + els);
            }
            bool IsGlobal(string n) => string.Equals(TypeOf(n), "GlobalVariable", StringComparison.OrdinalIgnoreCase);
            // a function called where a roll's comparison holds is what the roll does
            void Called(int i, string fn)
            {
                if (fn.StartsWith("Get", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("Is", StringComparison.OrdinalIgnoreCase) ||
                    fn.StartsWith("Trace", StringComparison.OrdinalIgnoreCase) || RandomFns.Contains(fn)) return;
                foreach (var (start, end, r) in does)
                    if (i >= start && i < end && s.Rolls[r].Does.Count < 12 && !s.Rolls[r].Does.Contains(fn, StringComparer.OrdinalIgnoreCase))
                        s.Rolls[r].Does.Add(fn);
            }

            for (var i = 0; i < code.Count; i++)
            {
                var (op, a, x) = code[i];
                curI = i;
                if (DestOf(op, a) is { } written && !locals.ContainsKey(written) && vars.ContainsKey(written)) s.Assigned.Add(Norm(written));
                switch (op)
                {
                    case >= 1 and <= 9: // arithmetic: dest a b
                    {
                        var r = Roll(a[1]) ?? Roll(a[2]);
                        var ad = Dest(a[0], Own(a[1]) ?? Own(a[2]), source: Prefer(Src(a[1]), Src(a[2])));
                        if (ad != null) computed.Add(ad);
                        if (ad is { } d && r is { } rr) rnd[d] = rr;
                        break;
                    }
                    case >= 15 and <= 19: // compare: dest a b
                    {
                        var (r1, r2) = (Roll(a[1]), Roll(a[2]));
                        var merged = Merged(a[1]) || Merged(a[2]) || Id(a[1]) is { } c1n && computed.Contains(c1n) || Id(a[2]) is { } c2n && computed.Contains(c2n);
                        if ((r1 ?? r2) is not { } r)
                        {
                            var cd = Dest(a[0], Own(a[1]) ?? Own(a[2]), source: Prefer(Src(a[1]), Src(a[2])));
                            // "x == 1", "1 < x" (turned around): a source compared with a literal is a provable condition
                            var (l, rr) = (Src(a[1]), Src(a[2]));
                            // a temp cast from a literal ("cast ::temp88, 1") compares as the literal
                            var (lv, rv) = (Value(a[1]), Value(a[2]));
                            static string Lit(PexValue v) => Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                            if (merged) { if (cd != null) tainted.Add(cd); }
                            else if (cd != null && l is { Kind: not ("literal" or "param") } && !lv.IsLiteral && rv.IsLiteral)
                                conds[cd] = (l, new[] { "==", "<", "<=", ">", ">=" }[op - 15], Lit(rv), false);
                            else if (cd != null && rr is { Kind: not ("literal" or "param") } && !rv.IsLiteral && lv.IsLiteral)
                                conds[cd] = (rr, new[] { "==", ">", ">=", "<", "<=" }[op - 15], Lit(lv), false);
                            break;
                        }
                        // the roll on the left: "roll < chance"; on the right the comparison turns around
                        string[] ops = r1 != null ? ["==", "<", "<=", ">", ">="] : ["==", ">", ">=", "<", "<="];
                        var chance = new PexChance(ops[op - 15], Src(r1 != null ? a[2] : a[1]) ?? new PexSource("?", ""));
                        if (!s.Rolls[r].Chances.Contains(chance)) s.Rolls[r].Chances.Add(chance);
                        if (Dest(a[0], Own(a[1]) ?? Own(a[2])) is { } d) rcmp[d] = r;
                        break;
                    }
                    case 27: // strcat
                        Dest(a[0], Own(a[1]) ?? Own(a[2]));
                        break;
                    case >= 10 and <= 14: // not, negate, assign, cast: dest src
                    {
                        var source = Src(a[1]);
                        // a script variable assigned: remember from what
                        if (op >= 13 && Id(a[0]) is { } to && !locals.ContainsKey(to) && vars.ContainsKey(to) && source is { Kind: not ("literal" or "param") })
                            VariableSource(Norm(to), source);
                        // read before the write: "cast ::temp5, ::temp5" keeps its own condition
                        var mixed = Merged(a[1]);
                        var fromComputed = Id(a[1]) is { } cpn && computed.Contains(cpn);
                        (PexSource Src, string? Op, string? Lit, bool Neg)? before = !mixed && Id(a[1]) is { } cf && conds.TryGetValue(cf, out var cv0) ? cv0 : null;
                        var d = Dest(a[0], Own(a[1]), Id(a[1]) is { } src ? Holds(src) : null, op >= 13 ? Value(a[1]) : null, source);
                        if (d != null && Id(a[1]) is { } from)
                        {
                            if (rnd.TryGetValue(from, out var r)) rnd[d] = r;
                            if (rcmp.TryGetValue(from, out var c)) rcmp[d] = c;
                        }
                        // "not x" flips a condition; assign / cast carry it (the negations of numbers, 11 / 12, do not)
                        if (d != null && mixed) tainted.Add(d);
                        if (d != null && fromComputed && op is 13 or 14) computed.Add(d);
                        if (d != null && op is 10 or 13 or 14)
                        {
                            if (before is { } b0) conds[d] = op == 10 ? b0 with { Neg = !b0.Neg } : b0;
                            else if (!mixed && !fromComputed && source is { Kind: not ("literal" or "param") }) conds[d] = (source, null, null, op == 10);
                        }
                        break;
                    }
                    case OpJmpT or OpJmpF when a[1].Value is int off && off > 1:
                        if (Own(a[0]) is { } cond)
                            foreach (var (start, end) in Branches(i, off)) Mark(start, end, cond);
                        if (Id(a[0]) is { } cv && rcmp.TryGetValue(cv, out var roll))
                        {
                            does.Add((i + 1, i + off, roll));   // what runs where the roll's comparison holds
                            // jmpf: the then-part runs only when the comparison holds - unless the tested value is merged
                            if (!rollTest.ContainsKey(roll)) rollTest[roll] = (i, i + off, op == OpJmpF && !Merged(a[0]));
                        }
                        else if (Src(a[0]) is { Kind: not ("literal" or "param") } gate)
                        {
                            // jmpf skips the then-part when the condition is false: the then-part runs only when it is
                            // true (jmpt: false), the else-part the other way
                            var cn = Id(a[0]);
                            (PexSource Src, string? Op, string? Lit, bool Neg)? cvv = cn != null && conds.TryGetValue(cn, out var cv1) ? cv1
                                : cn != null && !locals.ContainsKey(cn) ? (gate, null, null, false) : null;
                            // a temp written before a jump target and tested after it carries an and / or: not provable
                            if (Merged(a[0])) cvv = null;
                            var arm = 0;
                            foreach (var (start, end) in Branches(i, off))
                            {
                                var needTrue = arm++ == 0 ? op == OpJmpF : op == OpJmpT;
                                regions.Add((start, end, cvv?.Src ?? gate, cvv is { } c2 ? When(c2, needTrue) : null));
                            }
                            // "A && B": jmpf T lands on a second jmpf of the same T - when A is false T stays false there, so
                            // A guards that test's then-part too (an "||" jumps with jmpt and proves nothing of the kind)
                            if (op == OpJmpF && cn != null && i + off < code.Count && code[i + off] is { Op: OpJmpF } next &&
                                Id(next.A[0]) is { } nt && nt.Equals(cn, StringComparison.OrdinalIgnoreCase) && next.A[1].Value is int off2 && off2 > 1)
                                regions.Add((i + off + 1, i + off + off2, cvv?.Src ?? gate, cvv is { } c3 ? When(c3, true) : null));
                        }
                        break;
                    case OpPropGet: // propget name object dest
                    {
                        var obj = Id(a[1]) ?? "";
                        var name = a[0].Value as string ?? "";
                        Dest(a[2], IsSelf(obj) ? name : null, (name, OwnerOf(obj), TypeOf(obj)),
                            source: IsSelf(obj) ? new PexSource("variable", name) : new PexSource("property", $"{OwnerOf(obj)}.{name}", TypeOf(obj)));
                        break;
                    }
                    case OpPropSet: // propset name object value
                        var on = Id(a[1]) ?? "";
                        if (IsSelf(on)) s.Assigned.Add(a[0].Value as string ?? "");
                        if (IsSelf(on) && Src(a[2]) is { Kind: not ("literal" or "param") } assigned) VariableSource(a[0].Value as string ?? "", assigned);
                        s.Writes.Add(new PexWrite("property", a[0].Value as string ?? "", OwnerOf(on), TypeOf(on), state, fname,
                            Value(a[2]), Own(a[2]) ?? gov[i]));
                        break;
                    case OpCallMethod or OpCallStatic:
                    {
                        var fn = (op == OpCallMethod ? a[0].Value : a[1].Value) as string ?? "";
                        var cls = op == OpCallStatic ? a[0].Value as string : null;
                        var target = op == OpCallMethod ? Id(a[1]) : null;
                        Called(i, fn);
                        // where each argument comes from (a chance handed to a helper that rolls it)
                        var targetType = op == OpCallStatic ? cls : IsSelf(target) ? s.Name : target != null ? TypeOf(target) : null;
                        for (var k = 0; k < x.Count && k < 16; k++)
                            if (!x[k].IsLiteral && Src(x[k]) is { Kind: not "literal" } argSrc)
                                s.ArgSources.Add(new PexArgSource(fn, targetType, k, argSrc, fname));
                        if (target != null && GlobalSetters.Contains(fn) && IsGlobal(target))
                        {
                            if (param.TryGetValue(target, out var p)) Setters(fname).Add(p);
                            else if (Holds(target) is { } g)
                                s.Writes.Add(new PexWrite("global", g.Name, g.Owner, g.OwnerType, state, fname,
                                    x.Count > 0 ? Value(x[0]) : null, (x.Count > 0 ? Own(x[0]) : null) ?? gov[i]));
                        }
                        // a call to a function of this script: a global handed in may be one it sets
                        var self = op == OpCallMethod ? IsSelf(target) : string.Equals(cls, s.Name, StringComparison.OrdinalIgnoreCase);
                        if (self)
                            for (var k = 0; k < x.Count; k++)
                            {
                                if (Id(x[k]) is not { } arg) continue;
                                if (param.TryGetValue(arg, out var p)) forwards.Add((fname, p, fn, k));
                                else if (IsGlobal(arg) && Holds(arg) is { } g)
                                    flows.Add((fn, k, new PexWrite("global", g.Name, g.Owner, g.OwnerType, state, fname, null, gov[i], fn)));
                            }
                        if (string.Equals(cls, "Utility", StringComparison.OrdinalIgnoreCase) && RandomFns.Contains(fn))
                        {
                            // the switches around the roll: every if-range it sits in, outer first
                            var around = regions.Where(g => i >= g.Start && i < g.End).OrderBy(g => g.Start).ToList();
                            var gates = around.Select(g => g.Cond).Distinct().ToList();
                            // one rule per gate; the same source under two different rules (or an unproven one): none
                            var rules = gates.Select(gt => around.Where(g => g.Cond == gt).Select(g => g.When).Distinct().ToList() is [{ } one] ? one : null).ToList();
                            s.Rolls.Add(new PexRoll(state, fname, fn, x.Select(Value).ToList(), [], gates, [], rules));
                            aroundOf[s.Rolls.Count - 1] = around;
                            if (Dest(a[2], null) is { } d) rnd[d] = s.Rolls.Count - 1;
                            break;
                        }
                        // what the result is: a global's value, a stored / MCM Helper key, another function's result
                        PexSource? result = null;
                        if (target != null && fn.StartsWith("GetValue", StringComparison.OrdinalIgnoreCase) && IsGlobal(target) && Holds(target) is { } held)
                            result = new PexSource("global", held.Name);
                        else if (cls != null && fn.StartsWith("Get", StringComparison.OrdinalIgnoreCase) && Key(x.Select(Value)) is { } key)
                            result = new PexSource("key", key);
                        Dest(a[2], null, source: result ?? new PexSource("call", (cls != null ? cls + "." : "") + fn));
                        break;
                    }
                    case OpCallParent:
                        Called(i, a[0].Value as string ?? "");
                        Dest(a[1], null, source: new PexSource("call", a[0].Value as string ?? ""));
                        break;
                    case 30 or 31 or 32: // array create / length / get element: dest first
                        Dest(a[0], null);
                        break;
                    case 34 or 35: // array find: array dest value start
                        Dest(a[1], null);
                        break;
                }
            }
            // what each instruction does, for rule B11: chatter (a notification, a message, a Say, a sound), nothing
            // (getters, traces, rolls, waits, local values) or an effect (any other call, a property or script variable set)
            var chatter = new bool[code.Count];
            var effect = new bool[code.Count];
            var calls = new string?[code.Count];
            var reads = new string?[code.Count];
            static bool Getter(string fn) => fn.StartsWith("Get", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("Is", StringComparison.OrdinalIgnoreCase) ||
                                            fn.StartsWith("Has", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("Find", StringComparison.OrdinalIgnoreCase);
            static bool Reader(string fn) => fn.StartsWith("Get", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < code.Count; i++)
            {
                var (op, a, va) = code[i];
                switch (op)
                {
                    case OpCallStatic:
                    {
                        var cls = a[0].Value as string ?? "";
                        var fn = a[1].Value as string ?? "";
                        if (cls.Equals("Debug", StringComparison.OrdinalIgnoreCase) && fn is "Notification" or "MessageBox" ||
                            cls.Equals("Debug", StringComparison.OrdinalIgnoreCase) && fn.Equals("notification", StringComparison.OrdinalIgnoreCase))
                            chatter[i] = true;
                        else if (!(Getter(fn) || cls.Equals("Debug", StringComparison.OrdinalIgnoreCase) && fn.StartsWith("Trace", StringComparison.OrdinalIgnoreCase) ||
                                   cls.Equals("Utility", StringComparison.OrdinalIgnoreCase) && (RandomFns.Contains(fn) || fn.StartsWith("Wait", StringComparison.OrdinalIgnoreCase))))
                            calls[i] = $"{cls}.{fn}".ToLowerInvariant();
                        if (Reader(fn)) reads[i] = Key(va.Select(Value)) is { } k ? "key:" + k.ToLowerInvariant() : $"{cls}.{fn}".ToLowerInvariant();
                        break;
                    }
                    case OpCallMethod:
                    {
                        var fn = a[0].Value as string ?? "";
                        var tid = Id(a[1]);
                        var type = tid is { } t ? TypeOf(t) : null;
                        if (fn.Equals("Say", StringComparison.OrdinalIgnoreCase) ||
                            fn is "Show" or "ShowAsHelpMessage" && string.Equals(type, "Message", StringComparison.OrdinalIgnoreCase) ||
                            (fn.Equals("Play", StringComparison.OrdinalIgnoreCase) || fn.Equals("PlayAndWait", StringComparison.OrdinalIgnoreCase)) &&
                            string.Equals(type, "Sound", StringComparison.OrdinalIgnoreCase))
                            chatter[i] = true;
                        else if (!Getter(fn)) calls[i] = $"{(tid is { } st && IsSelf(st) ? s.Name : type ?? "?")}.{fn}".ToLowerInvariant();
                        if (Reader(fn))
                            reads[i] = tid != null && fn.StartsWith("GetValue", StringComparison.OrdinalIgnoreCase) && IsGlobal(tid) && Holds(tid) is { } g
                                ? "global:" + g.Name.ToLowerInvariant()
                                : $"{(tid != null && IsSelf(tid) ? s.Name : type ?? "?")}.{fn}".ToLowerInvariant();
                        break;
                    }
                    case OpPropGet: // another object's property; this script's own are its state
                        if (Id(a[1]) is { } po && !IsSelf(po) && TypeOf(po) is { } pt) reads[i] = $"{pt}.{a[0].Value}".ToLowerInvariant();
                        break;
                    case OpCallParent:
                        if (!Getter(a[0].Value as string ?? "")) calls[i] = $"{s.Parent ?? "?"}.{a[0].Value}".ToLowerInvariant();
                        break;
                    case OpPropSet:
                        effect[i] = true;
                        break;
                    case 13: // assign to a script variable
                        if (Id(a[0]) is { } dv && !locals.ContainsKey(dv) && vars.ContainsKey(dv)) effect[i] = true;
                        break;
                }
            }
            PexEffects Span(int from, int to)
            {
                var span = Enumerable.Range(from, Math.Max(0, Math.Min(to, code.Count) - from)).ToList();
                return new PexEffects(span.Any(j => chatter[j]), span.Any(j => effect[j]),
                    span.Select(j => calls[j]).OfType<string>().Distinct().ToList(), span.Select(j => reads[j]).OfType<string>().Distinct().ToList());
            }
            // the same function name in several states: what any of them does
            var fnName = $"{s.Name}.{fname}".ToLowerInvariant();
            var whole = Span(0, code.Count);
            s.FunctionEffects[fnName] = s.FunctionEffects.TryGetValue(fnName, out var earlier)
                ? new PexEffects(whole.Chatter || earlier.Chatter, whole.Other || earlier.Other, whole.Calls.Union(earlier.Calls).ToList(),
                    (whole.Reads ?? []).Union(earlier.Reads ?? []).ToList())
                : whole;
            foreach (var g in regions.GroupBy(g => (g.Cond, g.When)))
            {
                var parts = g.Select(r => Span(r.Start, r.End)).ToList();
                // a part that only evaluates further conditions does nothing of its own: left out
                parts = parts.Where(p => p.Chatter || p.Other || p.Calls.Count > 0).ToList();
                if (parts.Count == 0) continue;
                var use = new PexGateUse(g.Key.Cond, g.Key.When, fname,
                    new PexEffects(parts.Any(p => p.Chatter), parts.Any(p => p.Other), parts.SelectMany(p => p.Calls).Distinct().ToList(),
                        parts.SelectMany(p => p.Reads ?? []).Distinct().ToList()));
                if (!s.GateUses.Any(u => u.Cond == use.Cond && u.Rule == use.Rule && u.InFunction == use.InFunction)) s.GateUses.Add(use);
            }
            // a gate proves "off" only when its if encloses the roll's test and what that test runs; a roll whose result
            // is not tested by a plain if proves nothing
            foreach (var (ri, around) in aroundOf)
            {
                var roll = s.Rolls[ri];
                var test = rollTest.TryGetValue(ri, out var t0) ? t0 : ((int Jump, int End, bool Plain)?)null;
                var rules = roll.GateRules?.Select((rule, k) => rule != null && test is { Plain: true } t &&
                        around.Where(g => g.Cond == roll.Gates[k]).All(g => g.Start <= t.Jump && t.End <= g.End) ? rule : null).ToList();
                // ifs around the test (not around the call): they stop what the roll runs only when they enclose all of it
                List<PexSource>? testGates = null;
                List<string?>? testRules = null;
                if (test is { } tt)
                {
                    var atTest = regions.Where(g => g.Start <= tt.Jump && tt.Jump < g.End && !roll.Gates.Contains(g.Cond)).OrderBy(g => g.Start).ToList();
                    testGates = atTest.Select(g => g.Cond).Distinct().ToList();
                    testRules = testGates.Select(gt => tt.Plain && atTest.Where(g => g.Cond == gt).All(g => tt.End <= g.End) &&
                                                       atTest.Where(g => g.Cond == gt).Select(g => g.When).Distinct().ToList() is [{ } one] ? one : null).ToList();
                }
                s.Rolls[ri] = roll with { GateRules = rules, Plain = test is { Plain: true }, TestGates = testGates, TestGateRules = testRules };
            }
        }

        HashSet<int> Setters(string fname) => setters.TryGetValue(fname, out var set) ? set : setters[fname] = [];

        void VariableSource(string variable, PexSource source)
        {
            if (source is { Kind: "variable" } && source.Name.Equals(variable, StringComparison.OrdinalIgnoreCase)) return;   // X = X + 5
            if (!s.VariableSources.TryGetValue(variable, out var list)) s.VariableSources[variable] = list = [];
            if (!list.Contains(source) && list.Count < 8) list.Add(source);
        }

        for (int o = 0, objects = r.U16(); o < objects; o++)
        {
            s.Name = st[r.U16()];
            r.U32();
            var parent = st[r.U16()];
            s.Parent = parent.Length > 0 ? parent : null;
            if (s.Parent != null) s.Needs.Add(s.Parent);
            r.U16(); r.U32(); var auto = st[r.U16()];
            print?.Append($"\fscript {s.Name} {parent} {auto}".ToLowerInvariant());
            for (int i = 0, n = r.U16(); i < n; i++)
            {
                var vn = st[r.U16()];
                vars[vn] = Type(r.U16());
                s.Variables.Add((Norm(vn), vars[vn]));
                r.U32();
                var start = Val();
                s.Defaults[Norm(vn)] = start;
                if (print != null) { print.Append($"\fvar {vn} {vars[vn]}".ToLowerInvariant()); Print(start); }
            }
            for (int i = 0, n = r.U16(); i < n; i++)
            {
                var pn = st[r.U16()];
                var pt = Type(r.U16());
                r.U16(); r.U32();
                var fl = r.U8();
                s.Properties.Add((pn, pt));
                print?.Append($"\fprop {pn} {pt} {fl}".ToLowerInvariant());
                if ((fl & 4) != 0) r.U16();
                else
                {
                    if ((fl & 1) != 0) Function(null, pn + ".get");
                    if ((fl & 2) != 0) Function(null, pn + ".set");
                }
            }
            for (int i = 0, n = r.U16(); i < n; i++)
            {
                var sname = st[r.U16()];
                for (int j = 0, m = r.U16(); j < m; j++) { var fname = st[r.U16()]; Function(sname, fname); }
            }
        }
        s.Needs.Remove(s.Name);
        // helpers that hand a parameter on to a setter set it too
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var f in forwards)
                if (setters.TryGetValue(f.To, out var set) && set.Contains(f.Arg)) changed |= Setters(f.From).Add(f.Param);
        }
        foreach (var f in flows)
            if (setters.TryGetValue(f.To, out var set) && set.Contains(f.Arg)) s.Writes.Add(f.Write);
        // "a_page == Pages[0]": the element's value from the script's own writes, which may come in a later function
        for (var i = 0; i < s.Calls.Count; i++)
            if (s.Calls[i].ParamIs is { } pis && pis.Any(p => p.Element != null))
                s.Calls[i] = s.Calls[i] with { ParamIs = pis.Select(p => p.Element != null ? p with { Value = elements.GetValueOrDefault(p.Element) } : p).ToList() };
        return s;
    }

    /// <summary>The parameter tests around each call of one function: a call in the then-part of a plain "jmpf" on
    /// "param == string literal" (or "param == Arr[n]") gets PexCall.ParamIs. A test whose temp a jump lands between
    /// (an and / or) is not read, nor an else-part. Fills elements with "Arr[n]" = literal from the function's own
    /// array writes (an own property or variable, or a local array stored into one).</summary>
    private static void ParamTests(PexScript s, List<(string Name, string Type)> pars, List<(int Op, PexValue[] A, List<PexValue> X)> code,
        int firstCall, Dictionary<string, string> elements)
    {
        var param = new HashSet<string>(pars.Select(p => p.Name), Cmp);
        var arr = new Dictionary<string, string>(Cmp);    // temp -> the own property / variable array it holds
        var elem = new Dictionary<string, string>(Cmp);   // temp -> "Arr[n]"
        var strs = new Dictionary<string, string>(Cmp);   // temp -> the string literal assigned to it
        var tests = new Dictionary<string, (PexParamIs Is, int At)>(Cmp);
        var regions = new List<(int Start, int End, PexParamIs Is)>();
        var callAt = new List<int>();
        var targets = new HashSet<int>();
        for (var j = 0; j < code.Count; j++)
            if (code[j].Op == OpJmp && code[j].A[0].Value is int o1) targets.Add(j + o1);
            else if (code[j].Op is OpJmpT or OpJmpF && code[j].A[1].Value is int o2) targets.Add(j + o2);
        static string? Id(PexValue v) => v.Kind == "id" ? v.Value as string : null;
        string ArrName(string id) => arr.GetValueOrDefault(id) ?? Norm(id);
        string? Str(PexValue v) => v.AsString ?? (Id(v) is { } n ? strs.GetValueOrDefault(n) : null);
        for (var i = 0; i < code.Count; i++)
        {
            var (op, a, _) = code[i];
            if (op != 33 && DestOf(op, a) is { } d) { arr.Remove(d); elem.Remove(d); strs.Remove(d); tests.Remove(d); }
            switch (op)
            {
                case 13 or 14 when Id(a[0]) is { } ad && Str(a[1]) is { } av: // assign / cast a string literal
                    strs[ad] = av;
                    break;
                case OpPropGet when Id(a[1]) is { } o && o.Equals("self", StringComparison.OrdinalIgnoreCase) && Id(a[2]) is { } pd:
                    arr[pd] = a[0].Value as string ?? "";
                    break;
                case OpPropSet when Id(a[1]) is { } o && o.Equals("self", StringComparison.OrdinalIgnoreCase) && Id(a[2]) is { } from:
                    // a local array stored into the property: its elements are the property's
                    var prefix = ArrName(from) + "[";
                    foreach (var (k, v) in elements.Where(e => e.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                        elements[(a[0].Value as string ?? "") + k[(prefix.Length - 1)..]] = v;
                    break;
                case 32 when Id(a[1]) is { } ga && a[2].Value is int gi && Id(a[0]) is { } gd: // array_getelement dest array index
                    elem[gd] = $"{ArrName(ga)}[{gi}]";
                    break;
                case 33 when Id(a[0]) is { } sa && a[1].Value is int si && Str(a[2]) is { } sv: // array_setelement array index value
                    elements[$"{ArrName(sa)}[{si}]"] = sv;
                    break;
                case 15 when Id(a[0]) is { } cd: // cmp_eq dest a b
                {
                    PexParamIs? Test(PexValue p, PexValue v) =>
                        Id(p) is { } pn && param.Contains(pn)
                            ? Str(v) is { } lit ? new PexParamIs(pn, lit)
                            : Id(v) is { } ev && elem.TryGetValue(ev, out var el) ? new PexParamIs(pn, null, el) : null
                            : null;
                    if ((Test(a[1], a[2]) ?? Test(a[2], a[1])) is { } t) tests[cd] = (t, i);
                    break;
                }
                case OpJmpF when Id(a[0]) is { } jt && a[1].Value is int off && off > 1 &&
                                 tests.TryGetValue(jt, out var test) && !targets.Any(x => x > test.At && x <= i):
                    regions.Add((i + 1, i + off, test.Is));
                    break;
                case OpCallMethod or OpCallStatic or OpCallParent:
                    callAt.Add(i);
                    break;
            }
        }
        if (regions.Count == 0) return;
        for (var k = 0; k < callAt.Count && firstCall + k < s.Calls.Count; k++)
            if (regions.Where(g => callAt[k] >= g.Start && callAt[k] < g.End).OrderBy(g => g.Start).Select(g => g.Is).ToList() is { Count: > 0 } around)
                s.Calls[firstCall + k] = s.Calls[firstCall + k] with { ParamIs = around };
    }

    /// <summary>Records what an instruction makes its destination temp from, as readable text (PexCall.Shown): the
    /// instruction just before a call, in file order (a temp set on both sides of an if shows the later one). A temp
    /// inside it is expanded while the text stays short; a write to a non-temp forgets nothing (only temps are kept).</summary>
    private static void Made(Dictionary<string, string> made, Dictionary<string, string> locals, int op, PexValue[] a, List<PexValue> x)
    {
        string T(PexValue v)
        {
            if (v.IsLiteral) return v.Kind == "str" ? $"\"{v.Value}\"" : Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
            if (v.Value is not string n) return "None";
            return made.TryGetValue(n, out var e) && e.Length <= 60 ? (e.Contains(' ') ? $"({e})" : e) : Norm(n);
        }
        string On(PexValue v) => v.Value is string n && n.Equals("self", StringComparison.OrdinalIgnoreCase) ? "" : T(v) + ".";
        string Args() => string.Join(", ", x.Select(T));
        string? dest = null, text = null;
        switch (op)
        {
            case >= 1 and <= 9:
                var sym = (op - 1) switch { 0 or 1 => "+", 2 or 3 => "-", 4 or 5 => "*", 6 or 7 => "/", _ => "%" };
                dest = a[0].Value as string; text = $"{T(a[1])} {sym} {T(a[2])}"; break;
            case 10: dest = a[0].Value as string; text = $"!{T(a[1])}"; break;
            case 11 or 12: dest = a[0].Value as string; text = $"-{T(a[1])}"; break;
            case 13: dest = a[0].Value as string; text = T(a[1]); break;
            case 14:
                dest = a[0].Value as string;
                text = dest != null && locals.TryGetValue(dest, out var ct) ? $"({ct}){T(a[1])}" : T(a[1]); break;
            case >= 15 and <= 19:
                var cmp = (op - 15) switch { 0 => "==", 1 => "<", 2 => "<=", 3 => ">", _ => ">=" };
                dest = a[0].Value as string; text = $"{T(a[1])} {cmp} {T(a[2])}"; break;
            case OpCallMethod: dest = a[2].Value as string; text = $"{On(a[1])}{a[0].Value}({Args()})"; break;
            case OpCallParent: dest = a[1].Value as string; text = $"parent.{a[0].Value}({Args()})"; break;
            case OpCallStatic: dest = a[2].Value as string; text = $"{a[0].Value}.{a[1].Value}({Args()})"; break;
            case 27: dest = a[0].Value as string; text = $"{T(a[1])} + {T(a[2])}"; break;
            case 28: dest = a[2].Value as string; text = $"{On(a[1])}{a[0].Value}"; break;
            case 30: dest = a[0].Value as string; text = $"new [{T(a[1])}]"; break;
            case 31: dest = a[0].Value as string; text = $"{T(a[1])}.Length"; break;
            case 32: dest = a[0].Value as string; text = $"{T(a[1])}[{T(a[2])}]"; break;
            case 34 or 35: dest = a[1].Value as string; text = $"{T(a[0])}.{(op == 34 ? "Find" : "RFind")}({T(a[2])})"; break;
        }
        if (dest != null && text != null && dest.StartsWith("::temp", StringComparison.OrdinalIgnoreCase)) made[dest] = text;
    }

    /// <summary>The variable an instruction writes (Made's table), or an array whose elements it sets (array_setelement).</summary>
    private static string? DestOf(int op, PexValue[] a) => op switch
    {
        >= 1 and <= 19 or 27 or 30 or 31 or 32 or 33 => a[0].Value as string,
        OpCallMethod or OpCallStatic or 28 => a[2].Value as string,
        OpCallParent => a[1].Value as string,
        34 or 35 => a[1].Value as string,
        _ => null,
    };

    /// <summary>"::Rate_var" (an auto property's backing variable) -> Rate.</summary>
    internal static string Norm(string n) =>
        n.StartsWith("::", StringComparison.Ordinal) && n.EndsWith("_var", StringComparison.OrdinalIgnoreCase) ? n[2..^4] : n;

    private sealed class Reader(byte[] b)
    {
        private int _p;
        public byte U8() => b[_p++];
        public ushort U16() { var v = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(_p)); _p += 2; return v; }
        public uint U32() { var v = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(_p)); _p += 4; return v; }
        public int I32() { var v = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(_p)); _p += 4; return v; }
        public float F32() { var v = BinaryPrimitives.ReadSingleBigEndian(b.AsSpan(_p)); _p += 4; return v; }
        public void Skip(int n) => _p += n;
        public string WStr()
        {
            int n = U16();
            var v = Cp1252.GetString(b, _p, n);
            _p += n;
            return v;
        }
    }
}
