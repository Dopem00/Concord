using System.Text.RegularExpressions;
using Concord.Core.Formats;

namespace Concord.Core.Decide;

/// <summary>Where a key is live, proven from a script's bytecode (G3): Context = scene | menu | dialogue | always, null =
/// the handler was read but code cannot tell (Why says what stopped it).</summary>
public sealed record KeyContext(string? Context, string Why);

/// <summary>Hotkey contexts from the compiled OnKeyDown / OnKeyUp handlers (Pex KeyFunctions), so Claude judges only the
/// clash candidates code cannot settle. Per key source the handler tests ("keyCode == StruggleKey"):
///   - every action of that key runs under a scene check (SexLab / OStim "is in scene", a SexLab animating faction), a
///     dialogue check (IsInDialogueWithPlayer, UI.IsMenuOpen("Dialogue Menu")) or a menu check (Utility.IsInMenuMode,
///     UI.IsMenuOpen) - also through the script's own functions it calls, and through early returns;
///   - else the handler lives only in a state named for a scene / menu / dialogue, or RegisterForKey for that key runs
///     only when a scene starts (a SexLab / OStim start event's callback, a scene-named function or state, a scene check);
///   - else "always" when no if code cannot read encloses its actions (a key handled out of menus only is "always" too:
///     it is live in play, scenes included).</summary>
public static class KeyHandlers
{
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private static readonly Regex SceneWords = new(@"scene|anim|sex|struggl|ostim|bound|restrain|escape", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MenuWords = new(@"menu", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DialogueWords = new(@"dialog|talk|convers", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // mod events a scene starts with: SexLab "AnimationStart" / "HookAnimationStart_x" / "StageStart", OStim "ostim_start"
    private static readonly Regex SceneStart = new(@"(animation|stage|scene|thread)_?start|ostim_start|sexlab.*start", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Ranked = ["scene", "dialogue", "menu"];

    public static bool IsHandler(string fn) => fn.Equals("OnKeyDown", Oic) || fn.Equals("OnKeyUp", Oic);

    /// <summary>A key source as both sides name it: "Config.StruggleKey", "iStruggleKey:General" (MCM Helper), a config
    /// key "General.iStruggleKey", "StruggleKeyGlobal.SetValue()" -> "strugglekey" / "strugglekeyglobal"; "code:48" stays.</summary>
    public static string? Norm(string? k)
    {
        if (string.IsNullOrWhiteSpace(k)) return null;
        var x = k.Trim();
        if (x.StartsWith("code:", Oic)) return x.ToLowerInvariant();
        if (Regex.Match(x, "\"([^\"]+)\"") is { Success: true } q) x = q.Groups[1].Value;   // StorageUtil.SetIntValue "key"
        x = Regex.Replace(x, @"\.(SetValue|SetValueInt|Mod)\(\)$", "", RegexOptions.IgnoreCase);
        if (x.EndsWith("()", StringComparison.Ordinal) || x.StartsWith("mod event", Oic)) return null;   // a function, an event
        if (x.Contains(':')) x = x[..x.IndexOf(':')];
        x = x[(x.LastIndexOf('.') + 1)..];
        x = Regex.Replace(x, @"^::|_var$", "", RegexOptions.IgnoreCase);
        if (x.Length > 1 && "ifbsu".Contains(x[0]) && char.IsUpper(x[1])) x = x[1..];   // iStruggleKey -> StruggleKey
        return x.Length == 0 ? null : x.ToLowerInvariant();
    }

    /// <summary>Per key source (Norm), what the script's handlers prove; "*" = actions no key test encloses (a handler for
    /// one key). Empty when the script has no key handler.</summary>
    public static Dictionary<string, KeyContext> Read(PexScript s)
    {
        var result = new Dictionary<string, KeyContext>(StringComparer.Ordinal);
        var handlers = s.KeyFunctions.Where(f => IsHandler(f.Name)).ToList();
        if (handlers.Count == 0) return result;
        PexKeyFunction? Find(string? state, string fn) =>
            s.KeyFunctions.FirstOrDefault(f => f.Name.Equals(fn, Oic) && string.Equals(f.State, state, Oic))
            ?? s.KeyFunctions.FirstOrDefault(f => f.Name.Equals(fn, Oic) && f.State == null);
        // a step and, for a call to the script's own function, that function's steps under it
        List<(HashSet<string> Guards, bool Unknown)> Leaves(PexKeyStep st, string? state, int depth, HashSet<string> seen)
        {
            var own = (new HashSet<string>(st.Guards, StringComparer.OrdinalIgnoreCase), st.Unknown);
            if (st.Calls is not { } c || depth >= 3 || Find(state, c) is not { } f || !seen.Add($"{f.State}.{f.Name}")) return [own];
            var inner = f.Steps.Where(x => x.Registers == null).SelectMany(x => Leaves(x, state, depth + 1, seen)).ToList();
            seen.Remove($"{f.State}.{f.Name}");
            return inner.Count == 0 ? [own] : inner.Select(l => (new HashSet<string>(own.Item1.Concat(l.Guards), StringComparer.OrdinalIgnoreCase), own.Unknown || l.Unknown)).ToList();
        }
        static KeyContext Judge(List<(HashSet<string> Guards, bool Unknown)> leaves, string where)
        {
            var common = leaves.Skip(1).Aggregate(new HashSet<string>(leaves[0].Guards, StringComparer.OrdinalIgnoreCase),
                (acc, l) => { acc.IntersectWith(l.Guards); return acc; });
            foreach (var c in Ranked)
                if (common.Contains(c)) return new(c, $"{where}: every action under a {c} check");
            if (leaves.Any(l => l.Unknown)) return new(null, $"{where}: an if code cannot read (a call it does not know, an or)");
            return new("always", $"{where}: no scene / menu / dialogue check" + (common.Contains("!menu") ? " (out of menus)" : ""));
        }
        static string? StateWords(string? state) => state == null ? null
            : SceneWords.IsMatch(state) ? "scene" : DialogueWords.IsMatch(state) ? "dialogue" : MenuWords.IsMatch(state) ? "menu" : null;

        var perKey = new Dictionary<string, List<KeyContext>>(StringComparer.Ordinal);
        foreach (var h in handlers)
        {
            var where = h.State == null ? h.Name : $"{h.Name} (state {h.State})";
            // a handler only in a named state is live only there
            var onlyIn = h.State != null && !handlers.Any(o => o.State == null && o.Name.Equals(h.Name, Oic)) ? StateWords(h.State) : null;
            var groups = h.Steps.Where(x => x.Registers == null)
                .SelectMany(x => (x.Keys.Count == 0 ? ["*"] : x.Keys.Select(k => Norm(k) ?? "?")).Select(k => (Key: k, Step: x)))
                .GroupBy(t => t.Key, StringComparer.Ordinal);
            foreach (var g in groups)
            {
                var ctx = Judge(g.SelectMany(t => Leaves(t.Step, h.State, 0, new(StringComparer.OrdinalIgnoreCase))).ToList(), where);
                if (onlyIn != null && ctx.Context is null or "always") ctx = new(onlyIn, $"{h.Name} only in state {h.State}");
                if (!perKey.TryGetValue(g.Key, out var l)) perKey[g.Key] = l = [];
                l.Add(ctx);
            }
        }
        // RegisterForKey only where a scene starts
        var sceneEvents = s.Calls.Where(c => c.Function.Equals("RegisterForModEvent", Oic) && c.Args.Count > 1 &&
                                             c.Args[0].AsString is { } ev && SceneStart.IsMatch(ev))
            .Select(c => c.Args[1].AsString).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registers = s.KeyFunctions.SelectMany(f => f.Steps.Where(x => x.Registers != null).Select(x => (Fn: f, Step: x))).ToList();
        bool SceneRegistration((PexKeyFunction Fn, PexKeyStep Step) r) =>
            r.Step.Guards.Contains("scene", StringComparer.OrdinalIgnoreCase) || sceneEvents.Contains(r.Fn.Name) ||
            SceneWords.IsMatch(r.Fn.Name) || StateWords(r.Fn.State) == "scene";
        foreach (var (key, list) in perKey)
        {
            var ctx = list.Select(c => c.Context).Distinct().Count() == 1 ? list[0]
                : new KeyContext(null, "handlers differ: " + string.Join("; ", list.Select(c => $"{c.Context ?? "?"} ({c.Why})")));
            var regs = key == "*" ? registers : registers.Where(r => Norm(r.Step.Registers) == key).ToList();
            if (ctx.Context is null or "always" && regs.Count > 0 && regs.All(SceneRegistration))
                ctx = new("scene", $"RegisterForKey only when a scene starts ({string.Join(", ", regs.Select(r => r.Fn.Name).Distinct(StringComparer.OrdinalIgnoreCase))})");
            result[key] = ctx;
        }
        return result;
    }

    /// <summary>A mod's scripts that handle keys (its own copy or a winning patch's), each read once: scripts/*.pex the mod
    /// provides whose bytes name OnKeyDown / OnKeyUp.</summary>
    public static Func<string, IReadOnlyList<(string Script, Dictionary<string, KeyContext> Keys)>> ScriptsOf(Vfs.VirtualData v, Vfs.ScriptStore store)
    {
        var byLayer = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, providers) in v.Files)
        {
            if (!path.StartsWith("scripts/", StringComparison.Ordinal) || !path.EndsWith(".pex", StringComparison.Ordinal) || path.IndexOf('/', 8) >= 0) continue;
            foreach (var layer in providers.Select(p => p.Layer).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!byLayer.TryGetValue(layer, out var l)) byLayer[layer] = l = [];
                l.Add(path[8..^4]);
            }
        }
        return mod =>
        {
            var list = new List<(string, Dictionary<string, KeyContext>)>();
            foreach (var name in byLayer.GetValueOrDefault(mod) ?? [])
            {
                if (store.Raw(name) is not { } raw || !NamesKeyHandler(raw.Bytes) || store.Get(name) is not { } s) continue;
                if (Read(s) is { Count: > 0 } keys) list.Add((s.Name, keys));
            }
            return list;
        };
    }

    /// <summary>Cheap test before a parse: the string table names OnKeyDown / OnKeyUp.</summary>
    public static bool NamesKeyHandler(byte[] bytes)
    {
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        return text.Contains("onkeydown", Oic) || text.Contains("onkeyup", Oic);
    }

    /// <summary>The context code proves for one binding, from the handler scripts of its mod: the key source its setting
    /// writes (Links) or its code as a literal, else the one context every key handler of the mod shares. Null = no
    /// handler of the mod handles keys.</summary>
    public static KeyContext? For(Binding b, IReadOnlyList<(string Script, Dictionary<string, KeyContext> Keys)> scripts)
    {
        if (scripts.Count == 0) return null;
        var links = (b.Links ?? []).Select(Norm).OfType<string>().Append($"code:{b.Code}").Distinct(StringComparer.Ordinal).ToList();
        var hits = scripts.SelectMany(sc => links.Where(sc.Keys.ContainsKey).Select(l => (sc.Script, Ctx: sc.Keys[l]))).ToList();
        if (hits.Count > 0)
            return hits.Select(h => h.Ctx.Context).Distinct().Count() == 1
                ? new KeyContext(hits[0].Ctx.Context, $"{hits[0].Script}.{hits[0].Ctx.Why}")
                : new KeyContext(null, "handlers differ: " + string.Join("; ", hits.Select(h => $"{h.Script} {h.Ctx.Context ?? "?"}")));
        var all = scripts.SelectMany(sc => sc.Keys.Values.Select(k => (sc.Script, Ctx: k))).ToList();
        return all.Select(h => h.Ctx.Context).Distinct().Count() == 1 && all[0].Ctx.Context != null
            ? new KeyContext(all[0].Ctx.Context, $"every key handler of the mod ({string.Join(", ", all.Select(h => h.Script).Distinct())}): {all[0].Ctx.Why}")
            : new KeyContext(null, $"the mod's key handlers ({string.Join(", ", all.Select(h => h.Script).Distinct().Take(3))}) do not name this setting's key");
    }
}
