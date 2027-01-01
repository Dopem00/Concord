using Concord.Core.Map;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Decide;

/// <summary>One setting a job decision requires: a non-owner's feature switched off (or handed off) through a control.
/// State: done (every matching setting has a required "job:&lt;job&gt;" decision) | missing (some have no decision) |
/// other (decided, but not as required for this job - check the value) | unresolved (the control matches no setting of
/// the sheets). SkyrimNet settings are sheet rows too (stage S8), so they resolve like config files.</summary>
public sealed record JobSwitch(string Job, string Mod, string Feature, string Action, string Control, string State,
    List<string> Ids, string Detail);

/// <summary>A job switch's "off" value proven from the code: Off = "0" (false / 0) or "1" (true / 1) for the setting,
/// Why = the rolls and conditions that prove it.</summary>
public sealed record SwitchProof(string Setting, string Off, string Why);

public static class JobSwitches
{
    private static readonly System.Text.RegularExpressions.Regex RollArgs =
        new(@"^Random(?<k>Int|Float)\((?<lo>-?[\d.]+), (?<hi>-?[\d.]+)\)$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The value of a control that switches its feature off, proven from the compiled code, or null with why not.
    /// Every random roll the setting gates or sets the chance of must stop at one value:
    ///   a gate (an if around the roll or its test AND what it runs, Pex GateRules / TestGateRules) - "true" / "> 0" /
    ///     "== 1" run only on 1 -> off 0;
    ///     "false" / "== 0" / "&lt;= 0" -> off 1; any other rule proves nothing (a slider may store a scaled value);
    ///   a chance (roll Op setting, its comparison tested by a plain if, literal bounds) - 0 stops "Random(1..) &lt;= S" and
    ///     "Random(0..) &lt; S".
    /// A roll neither proves, or two that need different values: not proven - Claude decides.</summary>
    public static SwitchProof? Prove(ControlTable t, ControlRef c, out string whyNot)
    {
        var setting = c.Ref != null ? t.Settings.FirstOrDefault(s => s.Id.Equals(c.Ref, StringComparison.OrdinalIgnoreCase)) : null;
        setting ??= t.Settings.FirstOrDefault(s => Same(s.Control, c));
        if (setting == null) { whyNot = "the control is no setting of the mod's control table"; return null; }
        var rolls = t.Rolls.Where(r => r.Gates.Concat(r.TestGates ?? []).Concat(r.Chances).Any(x => x.Settings.Contains(setting.Id, StringComparer.OrdinalIgnoreCase))).ToList();
        if (rolls.Count == 0) { whyNot = $"{setting.Id} decides no random roll the code shows"; return null; }
        var offs = new List<(string Off, string Why)>();
        foreach (var r in rolls)
        {
            string? off = null, why = null;
            foreach (var g in r.Gates.Concat(r.TestGates ?? []).Where(g => g.Settings.Contains(setting.Id, StringComparer.OrdinalIgnoreCase)))
            {
                var o = (g.RunsWhen ?? "").Replace(" ", "").ToLowerInvariant() switch
                {
                    "true" or "==true" or "==1" or ">0" or "!=0" or ">=1" or "!=false" => "0",
                    "false" or "==false" or "==0" or "<1" or "<=0" or "!=1" or "!=true" => "1",
                    _ => null,
                };
                if (o != null && (off == null || off == o)) { off = o; why = $"{r.Id} ({r.Where}) runs only when {g.Source} {g.RunsWhen}"; }
                else if (o != null) { whyNot = $"{r.Id} has gates on {setting.Id} that need different values"; return null; }
            }
            if (off == null && r.Plain && RollArgs.Match(r.Roll) is { Success: true } m &&
                double.TryParse(m.Groups["lo"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lo))
                foreach (var ch in r.Chances.Where(x => x.Settings.Contains(setting.Id, StringComparer.OrdinalIgnoreCase)))
                    if (ch.Op == "<" && lo >= 0 || ch.Op == "<=" && lo >= 1 && m.Groups["k"].Value.Equals("Int", StringComparison.OrdinalIgnoreCase))
                    {
                        off = "0";
                        why = $"{r.Id} ({r.Where}) fires only when {r.Roll} {ch.Op} {ch.Source}: never at 0";
                    }
            if (off == null) { whyNot = $"{r.Id} ({r.Where}) is not proven to stop at any value of {setting.Id}"; return null; }
            offs.Add((off, why!));
        }
        if (offs.Select(o => o.Off).Distinct().Count() > 1) { whyNot = $"the rolls of {setting.Id} need different values"; return null; }
        whyNot = "";
        return new SwitchProof(setting.Id, offs[0].Off, string.Join("; ", offs.Select(o => o.Why).Distinct().Take(4)));
    }

    /// <summary>Rule B11: a setting that switches only chatter, and the value that switches it off - every if it decides
    /// guards nothing but notifications, messages, Says and sounds, all with one proven 0 / 1 value, and it decides no
    /// roll (a roll may carry a mechanic). Null with why not.</summary>
    public static SwitchProof? ProveChatter(ControlTable t, ControlRef c, out string whyNot)
    {
        var setting = c.Ref != null ? t.Settings.FirstOrDefault(s => s.Id.Equals(c.Ref, StringComparison.OrdinalIgnoreCase)) : null;
        setting ??= t.Settings.FirstOrDefault(s => Same(s.Control, c));
        if (setting == null) { whyNot = "the control is no setting of the mod's control table"; return null; }
        var uses = t.Switches.Where(u => u.Setting.Equals(setting.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        if (uses.Count == 0) { whyNot = $"{setting.Id} guards no code the trace shows"; return null; }
        if (uses.FirstOrDefault(u => !u.ChatterOnly) is { } mech) { whyNot = $"{setting.Id} also guards other code ({mech.Where})"; return null; }
        if (t.Rolls.Any(r => r.Gates.Concat(r.TestGates ?? []).Concat(r.Chances).Any(x => x.Settings.Contains(setting.Id, StringComparer.OrdinalIgnoreCase))))
        { whyNot = $"{setting.Id} also decides a roll"; return null; }
        var offs = uses.Select(u => (u.RunsWhen ?? "").Replace(" ", "").ToLowerInvariant() switch
        {
            "true" or "==true" or "==1" or ">0" or "!=0" or ">=1" or "!=false" => "0",
            "false" or "==false" or "==0" or "<1" or "<=0" or "!=1" or "!=true" => "1",
            _ => null,
        }).ToList();
        if (offs.Any(o => o == null)) { whyNot = $"{setting.Id}: an if it decides has no proven on / off value"; return null; }
        if (offs.Distinct().Count() > 1) { whyNot = $"{setting.Id}: its ifs need different values"; return null; }
        whyNot = "";
        return new SwitchProof(setting.Id, offs[0]!, $"{setting.Id} guards only chatter in {uses.Count} place(s) ({string.Join(", ", uses.Select(u => u.Where).Distinct().Take(3))})");
    }

    /// <summary>The control table's setting a control names: by its dossier id, else by what it points at.</summary>
    public static SettingControl? SettingOf(ControlTable t, ControlRef c) =>
        (c.Ref != null ? t.Settings.FirstOrDefault(s => s.Id.Equals(c.Ref, StringComparison.OrdinalIgnoreCase)) : null) ??
        t.Settings.FirstOrDefault(s => Same(s.Control, c));

    private static bool Same(ControlRef a, ControlRef b)
    {
        static bool Eq(string? x, string? y) => string.Equals((x ?? "").Replace('\\', '/').Trim(), (y ?? "").Replace('\\', '/').Trim(), StringComparison.OrdinalIgnoreCase);
        if (!Eq(a.Source, b.Source)) return false;
        return a.Source is "config" or "skyrimnet" or "menufile"
            ? Eq(a.File, b.File) && Eq(a.Key, b.Key)
            : a.Source == "global" ? Eq(a.Target, b.Target)
            : Eq(a.Option, b.Option) && (a.Menu == null || b.Menu == null || Eq(a.Menu, b.Menu)) &&
              (a.Page is null or "*" || b.Page is null or "*" || Eq(a.Page, b.Page)) &&
              (a.Section is null or "*" || b.Section is null or "*" || Eq(a.Section, b.Section));
    }

    /// <summary>A proven off value ("0" / "1") as the row takes it: a toggle on / off, a slider or menu-less number, a config
    /// file's literal in its own spelling; null when the row's kind cannot take it or the value is out of its range.</summary>
    public static string? Format(SettingRow r, string off)
    {
        var one = off == "1";
        string? v = r.Kind switch
        {
            "toggle" => one ? "on" : "off",
            // a slider may store a scaled value: only 0 stays 0
            "slider" => off == "0" ? "0" : null,
            _ when r.Source == "config" => (r.Live ?? r.Shipped ?? r.Default)?.Trim() is { } have
                ? have.Equals("true", StringComparison.OrdinalIgnoreCase) || have.Equals("false", StringComparison.OrdinalIgnoreCase)
                    ? (one ? "true" : "false") is var b && have.All(char.IsUpper) ? b.ToUpperInvariant() : char.IsUpper(have[0]) ? char.ToUpperInvariant(b[0]) + b[1..] : b
                    : SettingDecisions.Num(have) != null ? off : null
                : null,
            _ => null,
        };
        return v != null && SettingDecisions.ValueProblem(r, v) == null ? v : null;
    }
    /// <summary>The sheet rows a control names. MCM: menu (name or script) + label, narrowed by page / section when given;
    /// config: file + key.</summary>
    public static List<SettingRow> Resolve(ControlRef c, IReadOnlyList<SheetFile> sheets, string? mod, Func<string, string> tr)
    {
        string N(string? s) => McmMemoryState.Norm(s, tr);
        var rows = sheets.SelectMany(s => s.Settings);
        switch (c.Source)
        {
            case "mcm":
            {
                var label = N(c.Option);
                var hits = rows.Where(r => r.Source is "mcm" or "mcmhelper" && (N(r.Label) == label || N(r.RawLabel) == label)).ToList();
                if (c.Menu != null)
                {
                    var menu = N(c.Menu);
                    hits = hits.Where(r => N(r.Menu) == menu || N(r.MenuName) == menu || N(r.RawMenuName) == menu).ToList();
                }
                else if (mod != null) hits = hits.Where(r => r.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).ToList();
                // "*" = every page / section with this label; "" section = the options above the first header
                if (c.Page is not (null or "*")) hits = hits.Where(r => N(r.Page) == N(c.Page) || N(r.RawPage) == N(c.Page)).ToList();
                if (c.Section is not (null or "*")) hits = hits.Where(r => N(r.Section) == N(c.Section)).ToList();
                return hits;
            }
            case "config":
            case "skyrimnet":
            {
                var file = (c.File ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();
                // SkyrimNet settings may be named relative to SkyrimNet's folder ("config/Memory.yaml")
                if (c.Source == "skyrimnet" && !file.StartsWith("skse/")) file = Concord.Core.SkyrimNet.SnContent.Root + file;
                return rows.Where(r => r.Source == "config" && (r.File ?? "").Equals(file, StringComparison.OrdinalIgnoreCase) &&
                                       (r.Key ?? "").Equals(c.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            default:
                return [];
        }
    }

    /// <summary><see cref="Resolve"/> for many controls: the sheets' rows indexed once by normalised label and by config
    /// file and key, then each control filtered exactly as Resolve does (hits in sheet order). Resolve normalises every row
    /// per control (four regexes each, ~25k rows): use one Resolver wherever more than a few controls are resolved.</summary>
    public sealed class Resolver
    {
        private readonly Func<string?, string> _n;
        private readonly ILookup<string, SettingRow> _byLabel;
        private readonly ILookup<(string, string), SettingRow> _byKey;
        private readonly Dictionary<SettingRow, int> _order = new(ReferenceEqualityComparer.Instance);

        public Resolver(IReadOnlyList<SheetFile> sheets, Func<string, string> tr)
        {
            _n = s => McmMemoryState.Norm(s, tr);
            var rows = sheets.SelectMany(s => s.Settings).ToList();
            for (var i = 0; i < rows.Count; i++) _order.TryAdd(rows[i], i);
            var mcm = rows.Where(r => r.Source is "mcm" or "mcmhelper").ToList();
            _byLabel = mcm.Select(r => (K: _n(r.Label), R: r)).Concat(mcm.Where(r => r.RawLabel != null).Select(r => (K: _n(r.RawLabel), R: r)))
                .ToLookup(x => x.K, x => x.R);
            _byKey = rows.Where(r => r.Source == "config").ToLookup(r => ((r.File ?? "").ToLowerInvariant(), (r.Key ?? "").ToLowerInvariant()));
        }

        public List<SettingRow> Resolve(ControlRef c, string? mod)
        {
            switch (c.Source)
            {
                case "mcm":
                {
                    var hits = _byLabel[_n(c.Option)].Distinct().OrderBy(r => _order[r]).ToList();
                    if (c.Menu != null)
                    {
                        var menu = _n(c.Menu);
                        hits = hits.Where(r => _n(r.Menu) == menu || _n(r.MenuName) == menu || _n(r.RawMenuName) == menu).ToList();
                    }
                    else if (mod != null) hits = hits.Where(r => r.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (c.Page is not (null or "*")) hits = hits.Where(r => _n(r.Page) == _n(c.Page) || _n(r.RawPage) == _n(c.Page)).ToList();
                    if (c.Section is not (null or "*")) hits = hits.Where(r => _n(r.Section) == _n(c.Section)).ToList();
                    return hits;
                }
                case "config":
                case "skyrimnet":
                {
                    var file = (c.File ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();
                    if (c.Source == "skyrimnet" && !file.StartsWith("skse/")) file = Concord.Core.SkyrimNet.SnContent.Root + file;
                    return _byKey[(file, (c.Key ?? "").ToLowerInvariant())].ToList();
                }
                default:
                    return [];
            }
        }
    }

    /// <summary>Every switch the stored job decisions require, and whether a setting decision carries it out.</summary>
    public static List<JobSwitch> Check(Workspace ws, IReadOnlyList<SheetFile> sheets, Func<string, string> tr, Resolver? resolver = null)
    {
        var list = new List<JobSwitch>();
        var dir = Path.Combine(ws.DecisionsDir, "jobs");
        if (!Directory.Exists(dir)) return list;
        var res = resolver ?? new Resolver(sheets, tr);
        var files = new Dictionary<string, SettingDecisionFile?>(StringComparer.OrdinalIgnoreCase);
        SettingDecisionFile? Decisions(string mod) =>
            files.TryGetValue(mod, out var f) ? f : files[mod] = Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(ws, mod));
        foreach (var path in Directory.GetFiles(dir, "*.json").OrderBy(p => p))
        {
            if (Json.Read<JobDecision>(path) is not { } jd) continue;
            foreach (var other in jd.Others.Where(o => o.Action is "off" or "handoff"))
                foreach (var c in other.How)
                {
                    var rows = res.Resolve(c, other.Mod);
                    if (rows.Count == 0)
                    {
                        list.Add(new JobSwitch(jd.Job, other.Mod, other.Feature, other.Action, c.ToString(), "unresolved", [],
                            c.Source is "mcm" or "config" ? "no setting of the sheets matches - fix the control (menu, page, label / file, key)" : $"{c.Source} controls are not settings"));
                        continue;
                    }
                    var missing = new List<string>();
                    var otherWay = new List<string>();
                    foreach (var r in rows)
                    {
                        var (one, group) = SettingDecisions.For(Decisions(r.Mod), r.Id);
                        var (src, strength) = one != null ? (one.Source, one.Strength) : group != null ? (group.Source, group.Strength) : (null, null);
                        if (src == null) missing.Add(r.Id);
                        else if (!src.Equals("job:" + jd.Job, StringComparison.OrdinalIgnoreCase) || strength != "required") otherWay.Add($"{r.Id} ({src}, {strength})");
                    }
                    var state = missing.Count > 0 ? "missing" : otherWay.Count > 0 ? "other" : "done";
                    var detail = state switch
                    {
                        "missing" => $"no decision for: {string.Join(", ", missing)}",
                        "other" => $"decided, but not as 'job:{jd.Job}' + required: {string.Join(", ", otherWay)}",
                        _ => "",
                    };
                    list.Add(new JobSwitch(jd.Job, other.Mod, other.Feature, other.Action, c.ToString(), state, rows.Select(r => r.Id).ToList(), detail));
                }
        }
        return list;
    }
}
