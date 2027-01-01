using System.Globalization;
using System.Text;
using Concord.Core.Extract;
using Concord.Core.Formats;

namespace Concord.Core.Map;

/// <summary>A numbered dossier line: what a compact map's reference ("M12") stands for.
/// Item = what the line was made from, for code that needs more than the text (the MCM line's McmOption).</summary>
public sealed record DossierRef(string Id, string Text, ControlRef? Control, object? Item = null);

/// <summary>What a mod's scripts do that matters for mapping, read from the compiled code.</summary>
public sealed record ScriptSignals(string Script, List<string> Hotkeys, List<string> Timers, int RandomCalls,
    List<string> Listens, List<string> Sends, List<string> SkyrimNet, List<string> Storage, string? AttachedTo);

/// <summary>The compact page Claude reads to map a mod: identity, links, health, every setting, quests, dialogue with
/// effects, attachments and script signals. Size-capped per section; nothing is cut silently (each cut says how much is
/// left and how to see it all).</summary>
public static class Dossier
{
    /// <summary>Index: when given, Build fills it with every numbered line (id -> text, and the setting it names) - what a
    /// compact feature map's "M12" / "C3" references expand to.</summary>
    public sealed record Options(int MaxChars = 40_000, bool Full = false, Dictionary<string, DossierRef>? Index = null);

    /// <summary>Every numbered line of a mod's dossier: the id ("M12"), its text and the setting it names (an MCM option,
    /// a config key, a SkyrimNet setting), if any.</summary>
    public static Dictionary<string, DossierRef> Index(MapContext ctx, string mod)
    {
        var idx = new Dictionary<string, DossierRef>(StringComparer.OrdinalIgnoreCase);
        Build(ctx, mod, new Options(Full: true, Index: idx));
        return idx;
    }

    private static readonly HashSet<string> TimerFns = new(StringComparer.OrdinalIgnoreCase)
        { "RegisterForUpdate", "RegisterForSingleUpdate", "RegisterForUpdateGameTime", "RegisterForSingleUpdateGameTime" };
    private static readonly HashSet<string> RandomFns = new(StringComparer.OrdinalIgnoreCase) { "RandomInt", "RandomFloat" };
    private static readonly HashSet<string> StorageClasses = new(StringComparer.OrdinalIgnoreCase)
        { "StorageUtil", "JsonUtil", "JDB", "JFormDB", "JMap", "JValue" };

    public static List<ScriptSignals> Signals(MapContext ctx, string mod)
    {
        var attached = ctx.AttachedLabels;
        // fragment scripts whatever their name (some mods name their dialogue fragments after the topic): the quest,
        // dialogue and scene sections already show what they do
        var fragments = ctx.FragmentScripts;
        var list = new List<ScriptSignals>();
        foreach (var (rel, _, wins) in ctx.FilesByMod.GetValueOrDefault(mod) ?? [])
        {
            if (!wins || ModProfiler.Category(rel) != "script") continue;
            var name = rel[8..^4];
            if (ctx.Scripts.Get(name) is not { } s) continue;
            static string Arg(PexValue v) => v.IsLiteral ? Convert.ToString(v.Value, CultureInfo.InvariantCulture) ?? "" : "<" + v.Value + ">";
            var hot = s.Calls.Where(c => c.Function.StartsWith("RegisterForKey", StringComparison.OrdinalIgnoreCase) ||
                                         c.Function.StartsWith("RegisterForControl", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Args.Count > 0 ? Arg(c.Args[0]) : "?").Distinct().ToList();
            var timers = s.Calls.Where(c => TimerFns.Contains(c.Function))
                .Select(c => $"{c.Function.Replace("RegisterFor", "")}({(c.Args.Count > 0 ? Arg(c.Args[0]) : "")})").Distinct().ToList();
            var random = s.Calls.Count(c => RandomFns.Contains(c.Function));
            var (listens, sends) = s.ModEvents();
            var sn = s.Calls.Where(c => c.Class?.Equals("SkyrimNetApi", StringComparison.OrdinalIgnoreCase) == true)
                .Select(c => c.Function + (c.Args.FirstOrDefault(a => a.Kind == "str") is { } a0 ? $"({a0.Value})" : "")).Distinct().ToList();
            var storage = s.Calls.Where(c => c.Class != null && StorageClasses.Contains(c.Class))
                .SelectMany(c => c.Args.Where(a => a.Kind == "str").Select(a => (string)a.Value!)).Where(k => k.Length > 0)
                .Distinct().Take(12).ToList();
            var onlyAttached = hot.Count + timers.Count + random + listens.Count + sends.Count + sn.Count + storage.Count == 0;
            var fragment = fragments.Contains(name) ||
                           System.Text.RegularExpressions.Regex.IsMatch(name, @"^(\w+?_)?_?(QF|SF|PF|TIF|PRKF|TopicInfo)_", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (onlyAttached && (fragment || !attached.ContainsKey(name))) continue;
            list.Add(new ScriptSignals(s.Name.Length > 0 ? s.Name : name, hot, timers, random, listens, sends, sn, storage,
                attached.GetValueOrDefault(name)));
        }
        return list.OrderBy(x => x.Script, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The setting a config line stands for. A SkyrimNet plugin manifest's "schema.fields[i].path" line names the
    /// plugin setting itself (config/plugins/&lt;plugin&gt;/settings.yaml, that key); its other lines name none.</summary>
    private static ControlRef? ConfigControl(string path, ConfigKey k)
    {
        var m = System.Text.RegularExpressions.Regex.Match(path, @"^skse/plugins/skyrimnet/config/plugins/([^/]+)/manifest\.ya?ml$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
            return System.Text.RegularExpressions.Regex.IsMatch(k.Key, @"^schema\.fields\[\d+\]\.path$")
                ? new ControlRef { Source = "skyrimnet", File = $"config/plugins/{m.Groups[1].Value}/settings.yaml", Key = k.Value }
                : null;
        return new ControlRef { Source = "config", File = path, Key = k.Key };
    }

    public static string Build(MapContext ctx, string mod, Options? opt = null)
    {
        opt ??= new Options();
        var full = opt.Full;
        var sb = new StringBuilder();
        var p = ModProfiler.Profile(ctx, mod);
        var rec = ctx.Inventory.ModsByName[mod];
        var cat = ctx.Catalogs.GetValueOrDefault(mod);
        var plugins = p.Plugins;
        var pluginSet = new HashSet<string>(plugins, StringComparer.OrdinalIgnoreCase);

        // prefix: every "- " line gets an id ("[M12]") a feature map can cite instead of copying the line; controls (aligned
        // with those lines) = the setting each line names, which the id expands to in a map's controls
        void Section(string title, IEnumerable<string> lines, int cap, string? prefix = null, IList<ControlRef?>? controls = null,
            IList<object?>? items = null)
        {
            var all = lines.ToList();
            if (all.Count == 0) return;
            if (prefix != null)
            {
                var k = 0;
                for (var i = 0; i < all.Count; i++)
                {
                    if (!all[i].StartsWith("- ")) continue;
                    var id = $"{prefix}{++k}";
                    var ctl = controls != null && k - 1 < controls.Count ? controls[k - 1] : null;
                    opt.Index?.TryAdd(id, new DossierRef(id, all[i][2..], ctl, items != null && k - 1 < items.Count ? items[k - 1] : null));
                    all[i] = $"- [{id}] {all[i][2..]}";
                }
            }
            sb.AppendLine().AppendLine("## " + title);
            var shown = full ? all.Count : Math.Min(cap, all.Count);
            foreach (var l in all.Take(shown)) sb.AppendLine(l);
            if (shown < all.Count) sb.AppendLine($"... +{all.Count - shown} more (concord dossier \"{mod}\" --full)");
        }
        // --full shows everything whole: no cut texts, no "first N" lists
        string Short(string? s, int n) => s == null ? "" : (s = s.Replace("\r", " ").Replace("\n", " ").Trim()).Length <= n || full ? s : s[..(n - 1)] + "…";
        int Lim(int n) => full ? int.MaxValue : n;

        sb.AppendLine($"# {mod}");
        sb.AppendLine($"kind: {string.Join(", ", p.Kinds)} | needs mapping: {(p.NeedsMapping ? "yes" : "no")} ({p.Why}) | priority {p.Priority}");
        sb.AppendLine($"version: {rec.Version ?? "?"} | nexus id: {rec.NexusId ?? "-"} | installed from: {Path.GetFileName(rec.InstallationFile ?? "-")}");
        sb.AppendLine($"contents: {p.Summary}");
        if (p.TopFolders.Count > 0) sb.AppendLine($"top folders: {string.Join(", ", p.TopFolders)}");
        sb.AppendLine(Facts.Line(Facts.For(ctx, mod)));
        foreach (var pl in plugins)
        {
            var ps = ctx.Plugins.First(x => x.Name.Equals(pl, StringComparison.OrdinalIgnoreCase));
            var c = ctx.Census.GetValueOrDefault(pl);
            var masters = ps.Masters.Select(m => ctx.ModOfPlugin.TryGetValue(m, out var mm) && mm != Vfs.VirtualData.GameLayer ? $"{m} [{mm}]" : m);
            sb.AppendLine($"plugin {pl}{(ps.Light ? " (ESL)" : "")}{(ps.MasterFlag ? " (ESM)" : "")}: " +
                          $"{c?.DefinedTotal ?? 0} new, {c?.OverridesTotal ?? 0} overrides; masters: {string.Join(", ", masters)}");
        }

        // links
        var outEdges = ctx.Edges.Where(e => e.From.Equals(mod, StringComparison.OrdinalIgnoreCase) && e.To != Vfs.VirtualData.GameLayer).ToList();
        var inEdges = ctx.Edges.Where(e => e.To.Equals(mod, StringComparison.OrdinalIgnoreCase)).ToList();
        var links = new List<string>();
        // edge directions: master/script From = the mod that needs To; modevent From = the LISTENER, To = the sender
        foreach (var g in outEdges.GroupBy(e => (e.Kind, e.To)).OrderBy(g => g.Key.Kind))
            links.Add(g.Key.Kind switch
            {
                "master" => $"- requires plugin(s) of {g.Key.To}: {Short(string.Join("; ", g.Select(e => e.Detail).Distinct().Take(Lim(4))), 160)}",
                "script" => $"- uses scripts of {g.Key.To}: {Short(string.Join("; ", g.Select(e => e.Detail).Distinct().Take(Lim(4))), 160)}",
                "modevent" => $"- listens to events of {g.Key.To}: {Short(string.Join(", ", g.Select(e => e.Detail).Distinct()), 160)}",
                _ => $"- {g.Key.Kind} -> {g.Key.To}",
            });
        foreach (var g in inEdges.GroupBy(e => (e.Kind, e.From)).OrderBy(g => g.Key.Kind))
            links.Add(g.Key.Kind switch
            {
                "master" => $"- {g.Key.From} requires its plugin(s)",
                "script" => $"- {g.Key.From} uses its scripts: {Short(string.Join("; ", g.Select(e => e.Detail).Distinct().Take(Lim(3))), 140)}",
                "modevent" => $"- {g.Key.From} listens to its events: {Short(string.Join(", ", g.Select(e => e.Detail).Distinct()), 160)}",
                _ => $"- {g.Key.From} {g.Key.Kind}",
            });
        Section($"Links ({outEdges.Select(e => e.To).Distinct().Count()} mods it needs, {inEdges.Select(e => e.From).Distinct().Count()} mods that need it)", links, 40, "L");

        // API: this mod's scripts that OTHER mods' scripts use - for a framework these functions are its entry points
        var apiUsers = inEdges.Where(e => e.Kind == "script" && e.Detail.Contains(" needs "))
            .GroupBy(e => e.Detail[(e.Detail.LastIndexOf(" needs ", StringComparison.Ordinal) + 7)..], StringComparer.OrdinalIgnoreCase)
            .Select(g => (Script: g.Key, Users: g.Select(e => e.From).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderByDescending(x => x.Users.Count).ToList();
        var api = new List<string>();
        foreach (var (script, users) in apiUsers)
        {
            if (ctx.Scripts.Get(script) is not { } ps) continue;
            var fns = ps.Functions.Where(f => !f.Name.StartsWith("On", StringComparison.OrdinalIgnoreCase) && f.State is null or "" &&
                                              f.Name is not ("GetState" or "GotoState"))
                .DistinctBy(f => f.Name.ToLowerInvariant())
                .Select(f => $"{(f.Global ? "" : "~")}{f.Name}({string.Join(", ", f.Params.Select(p => p.Type + " " + p.Name))})" +
                             (f.Returns is "" or "None" ? "" : ":" + f.Returns)).ToList();
            if (fns.Count == 0) continue;
            api.Add($"- {ps.Name} (used by {users.Count}: {Short(string.Join(", ", users), 120)}): {Short(string.Join("; ", fns), full ? 100_000 : 900)}");
        }
        Section("API used by other mods (~ = method on an instance, the rest are global functions)", api, 15, "I");

        // health
        var health = new List<string>();
        foreach (var u in ctx.Unlinked.Where(u => u.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)))
            health.Add($"- script {u.Script}: {u.Verdict} - {u.Why}");
        foreach (var m in ctx.MissingFragments.Where(m => pluginSet.Contains(m.Plugin)))
            health.Add($"- missing fragment script {(m.Unused == null ? "" : "(no fault) ")}{m.Script} ({m.Records.Count} record(s){(m.SourceShipped.Count > 0 ? ", source shipped" : "")}): {Short(string.Join("; ", m.Records.Take(Lim(3))), 140)}{(m.Unused == null ? "" : $" - {m.Unused}")}");
        if (cat != null)
        {
            foreach (var a in cat.Animations.Where(a => a.BehaviorFilePresent == false))
                health.Add($"- animation list without behaviour file: {a.Path}");
            foreach (var c in cat.Configs.Where(c => !c.Wins))
                health.Add($"- config {c.Path} is overridden by {c.WinnerIfLost}");
            foreach (var n in cat.Notes) health.Add("- " + n);
        }
        if (rec.OverriddenKeyFiles > 0) health.Add($"- {rec.OverriddenKeyFiles} of its key files are overridden by other mods");
        foreach (var (plugin, f) in ctx.LootFor(mod))
            health.Add($"- LOOT ({ctx.Loot!.MasterlistDate}) {plugin}: {f.Kind}: {Short(f.Text, 220)}{(f.Checked ? "" : " (condition not checked)")}");
        foreach (var row in ctx.HcCheckFor(mod))
        {
            health.Add($"- houseCARL check {row.Plugin}: {string.Join(", ", row.Open.Select(c => $"{c.Value} {c.Key}"))}" +
                       (row.Settled > 0 ? $" ({row.Settled} more settled by code)" : ""));
            foreach (var g in row.Groups.Take(Lim(3))) health.Add($"  - {Short(g, 200)}");
        }
        if (ctx.NexusFor(mod) is { } nx)
        {
            if (nx.Verdict is "outdated" or "removed" or "gone")
                health.Add($"- Nexus ({nx.ModId}): the installed file is {nx.Verdict}{(nx.Newest != null ? $" - newest {nx.Newest}" : "")}");
            if (nx.FileIdMismatch != null && !nx.UpdatedByHand) health.Add($"- Nexus ({nx.ModId}): {nx.FileIdMismatch}");
            if (nx.Status is { } st && st != "published") health.Add($"- Nexus ({nx.ModId}): page status {st}");
            foreach (var q in nx.Requirements.Where(q => q.InstalledAs == null && q.Kind is "required" or "offsite"))
                health.Add($"- Nexus requirement not installed: {q.Name}{(q.External ? " (off-site)" : $" [{q.ModId}]")}{(q.Notes.Length > 0 ? $" - \"{Short(q.Notes, 120)}\"" : "")}");
        }
        foreach (var d in ctx.DllsFor(mod).Where(d => d.Verdict is "refused" or "unknown" ||
                                                     d.Log != null && !d.Log.StartsWith("loaded correctly") && d.Verdict != "helper"))
            health.Add($"- SKSE plugin {d.File} {(d.Verdict == "unknown" && d.Log == null ? "could not be judged" : "will not load or did not")}: {d.Why}{(d.Log != null ? $"; SKSE log: \"{d.Log}\"" : "")}");
        foreach (var g in (ctx.Audio?.Findings ?? []).Where(f => f.Level == "bad" && f.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase))
                     .GroupBy(f => f.What).Take(3))
            health.Add($"- Sound files the game may not play: {g.Count()} - {g.Key} (e.g. {g.First().File})");
        foreach (var g in ctx.CrashesFor(mod))
            health.Add($"- Crash Logger: {g.Files.Count}x {g.Exception} at {g.Location} ({g.First:yyyy-MM-dd} .. {g.Last:yyyy-MM-dd})" +
                       (g.Verdict != null ? $" - verdict {g.Verdict}{(g.Reopened ? ", crashed again after it" : "")}{(g.VerdictNote is { Length: > 0 } n ? $": {Short(n, 120)}" : "")}" : " - in its own DLL"));
        foreach (var g in ctx.PapyrusFor(mod).Where(g => g.Counts).Take(4))
            health.Add($"- Papyrus log ({ctx.Papyrus!.Opened}): {g.Count}x {g.Kind} in {g.Script}: {Short(g.Template, 160)}" +
                       (g.Stack.Count > 0 ? $" (stack: {Short(g.Stack[0], 100)})" : ""));
        Section("Health", health, 25, "H");

        if (cat != null)
        {
            // MCM
            var mcm = new List<string>();
            var mcmCtl = new List<ControlRef?>();
            var mcmItems = new List<object?>();
            foreach (var m in cat.McmMenus)
            {
                mcm.Add($"### {m.Name} ({m.Source}{(m.Script != null ? ", script " + m.Script : "")}) - {m.Options.Count} options" +
                        (m.Pages.Count > 0 ? $"; pages: {string.Join(" | ", m.Pages)}" : ""));
                foreach (var n in m.Notes) mcm.Add("  note: " + n);
                // "$KEY" texts translated now: cached menu readings may predate a translation file
                string? T(string? s) => s is { } x && x.StartsWith('$') ? ctx.Tr(x) : s;
                var menuSections = m.Options.Any(x => x.Kind != "header" && !string.IsNullOrWhiteSpace(x.Section));
                foreach (var o in m.Options.Where(o => o.Kind != "header"))
                {
                    var range = o.Min != null || o.Max != null ? $" [{o.Min}..{o.Max}{(o.Step != null ? " step " + o.Step : "")}]" : "";
                    var choices = o.Choices is { Count: > 0 } ch ? $" {{{Short(string.Join(" / ", ch.Select(c => T(c))), 100)}}}" : "";
                    // a section is shown (and named in the control) also when the page is unknown: a label often repeats
                    // across sections of a one-page menu ("Bikini" under each item class)
                    var hasSection = !string.IsNullOrWhiteSpace(o.Section);
                    var where = o.Page != null ? $"[{T(o.Page)}{(hasSection ? " > " + T(o.Section) : "")}] "
                              : hasSection ? $"[> {T(o.Section)}] " : "";
                    var flags = (o.ReadOnly == true ? " (read-only: shows a state, switches nothing)" : "") +
                                (o.Source?.StartsWith("runtime:") == true ? $" ({o.Source[8..].Trim()})" : "") +
                                (o.Source?.Contains("(if/else") == true ? " (shown one way or the other)" : "");
                    // the setting a map's "M<n>" stands for; a computed label or a read-only line names none
                    mcmItems.Add(o);
                    mcmCtl.Add(o.Text == null || o.ReadOnly == true ? null : new ControlRef
                    {
                        Source = "mcm", Menu = m.Name, Option = T(o.Text),
                        Page = o.Page != null ? T(o.Page) : null,
                        // page unknown: "" = above the first header, when the menu's reading knows its sections at all
                        Section = o.Page != null ? (o.Section is { Length: > 0 } sc ? T(sc) : "") : hasSection ? T(o.Section)
                                : menuSections ? "" : null,
                    });
                    // the option -> setting link: what it shows and what its handler writes (decompiled source)
                    var link = (o.Writes is { Count: > 0 } w ? $" [writes {Short(string.Join(", ", w), 90)}]" : "") +
                               (o.Shows != null && o.Writes is not { Count: > 0 } ? $" [shows {Short(o.Shows, 60)}]" : "");
                    mcm.Add($"- {where}{o.Kind} \"{Short(T(o.Text ?? o.RawText), 70)}\"" +
                            $"{(o.Default != null ? " = " + o.Default : "")}{range}{choices}{flags}{link}{(o.Help != null ? " - " + Short(T(o.Help), 140) : "")}");
                }
            }
            // R4: every control on the menu pages, headers and repeats included - not the sheet's rows or the controls' settings
            Section($"Settings: MCM ({cat.McmMenus.Count} menus, {cat.McmMenus.Sum(m => m.Options.Count)} menu options, headers and repeats included)", mcm, 220, "M", mcmCtl, mcmItems);

            // JsonUtil files a menu writes and reads (Export / Import, a settings profile): many values set at once
            var mf = new List<string>();
            var mfCtl = new List<ControlRef?>();
            var mfItems = new List<object?>();
            foreach (var m in cat.McmMenus.Where(m => m.Files != null))
                foreach (var f in m.Files!)
                {
                    var onDisk = ctx.Data.Winner(f.Path);
                    mf.Add($"### {f.Path} ({m.Name}): written by {string.Join(", ", f.WrittenBy)}; read by " +
                           $"{(f.ReadBy.Count > 0 ? string.Join(", ", f.ReadBy) : "nothing in the menu")}; {f.Keys.Count} keys" +
                           (f.Keys.Any(k => k.PerItem) ? $" ({f.Keys.Count(k => k.PerItem)} per item: one per crime / city / entry)" : "") +
                           (onDisk != null ? $"; on disk in '{onDisk.Layer}'" : "; not on disk yet (the menu writes it)"));
                    foreach (var k in f.Keys)
                    {
                        mf.Add($"- {k.Key} = {Short(k.Value, 100)}{(k.PerItem ? " (one per item)" : "")}");
                        mfCtl.Add(new ControlRef { Source = "menufile", File = f.Path, Key = k.Key });
                        mfItems.Add(k);
                    }
                }
            Section("Settings files the menu writes and reads (export / import, profiles: many values set at once)", mf, 150, "E", mfCtl, mfItems);

            // only SETTINGS files are listed key by key (ConfigRoles); data tables, translations, tool state and the MCM
            // Helper menu definition are one line per folder - read the file itself when a feature needs it
            var cfg = new List<string>();
            var cfgCtl = new List<ControlRef?>();
            var winning = cat.Configs.Where(c => c.Wins).ToList();
            foreach (var c in winning.Where(c => c.Role is null or "settings"))
            {
                cfg.Add($"### {c.Path} ({c.Format}, {c.KeyCount} keys)");
                foreach (var k in c.Keys ?? [])
                {
                    cfg.Add($"- {Short(k.Key, 80)} = {Short(k.Value, 60)}");
                    cfgCtl.Add(ConfigControl(c.Path, k));
                }
            }
            var other = winning.Where(c => c.Role is not (null or "settings")).ToList();
            if (other.Count > 0)
            {
                cfg.Add("### not settings (not listed; open the file when a feature needs it)");
                foreach (var g in other.GroupBy(c => (c.Role, Dir: Path.GetDirectoryName(c.Path.Replace('\\', '/'))?.Replace('\\', '/') ?? "")).OrderBy(g => g.Key.Dir, StringComparer.Ordinal))
                {
                    cfg.Add($"- {g.Key.Role}: {(g.Key.Dir.Length > 0 ? g.Key.Dir + "/" : "")} {g.Count()} file(s), {g.Sum(c => c.KeyCount):N0} keys" +
                            (g.Count() <= 3 ? $" ({string.Join(", ", g.Select(c => Path.GetFileName(c.Path)))})" : $" (e.g. {string.Join(", ", g.Take(2).Select(c => Path.GetFileName(c.Path)))})"));
                    cfgCtl.Add(null);
                }
            }
            Section($"Settings: config files ({winning.Count(c => c.Role is null or "settings")} settings files of {winning.Count} winning)", cfg, 150, "C", cfgCtl);

            // SKSE plugins: a menu the DLL builds itself (no MCM reading shows it) and the settings files it names. The
            // saved copy often lives in another mod's folder or in overwrite - this mod's own file list never shows it.
            var skse = new List<string>();
            var foreign = new List<(string Mod, ConfigFileInfo C)>();
            // not a runtime state file or cache the DLL writes (ConfigRoles tool-state), nor translations; data tables other
            // mods add for the DLL (Dynamic Armor Variants sets, Injury Engine injuries, RaceMenu tags) stay - maps need them
            var winningConfigs = ctx.Catalogs.SelectMany(kv => kv.Value.Configs.Where(c => c.Wins && c.Role is not ("tool-state" or "translation"))
                .Select(c => (Mod: kv.Key, C: c))).ToList();
            var generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "settings.json", "settings.ini", "config.json", "config.ini", "settings.toml", "config.toml" };
            foreach (var d in cat.SksePlugins)
            {
                var stem = Path.GetFileNameWithoutExtension(d.Path);
                var named = d.SettingsFiles.Select(n => Path.GetFileName(n)).Where(n => !generic.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var found = winningConfigs.Where(x => x.C.Path.StartsWith("skse/plugins/") &&
                        (Path.GetFileNameWithoutExtension(x.C.Path).Equals(stem, StringComparison.OrdinalIgnoreCase) ||
                         x.C.Path.Contains("/" + stem.ToLowerInvariant() + "/") || named.Contains(Path.GetFileName(x.C.Path))))
                    .ToList();
                var parts = new List<string>();
                if (d.Frameworks.Count > 0) parts.Add(string.Join(", ", d.Frameworks));
                if (d.SettingsFiles.Count > 0) parts.Add("names settings files " + Short(string.Join(", ", d.SettingsFiles), 200));
                if (d.UiStrings > 0) parts.Add($"{d.UiStrings} UI-like strings (concord strings \"{mod}\")");
                skse.Add($"- {d.Path} ({d.Size / 1024:N0} KB){(parts.Count > 0 ? ": " + string.Join("; ", parts) : "")}");
                foreach (var (fm, fc) in found)
                {
                    if (fm.Equals(mod, StringComparison.OrdinalIgnoreCase)) { skse.Add($"  settings: {fc.Path} (its own file, under config files)"); continue; }
                    skse.Add($"  settings: {fc.Path} - the copy the game reads is in mod '{fm}' ({fc.KeyCount} keys, listed below)");
                    foreign.Add((fm, fc));
                }
                var missing = named.Where(n => !found.Any(x => Path.GetFileName(x.C.Path).Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
                if (missing.Count > 0 && d.Frameworks.Any(f => f.Contains("menu")))
                    skse.Add($"  not on disk: {string.Join(", ", missing)} (a DLL menu usually writes its file when settings are first saved; until then the built-in defaults apply)");
            }
            Section($"SKSE plugins ({cat.SksePlugins.Count} DLLs)", skse, 40, "Z");
            var fcfg = new List<string>();
            var fcfgCtl = new List<ControlRef?>();
            foreach (var (fm, fc) in foreign.DistinctBy(x => x.C.Path))
            {
                fcfg.Add($"### {fc.Path} ({fc.Format}, {fc.KeyCount} keys) - saved in mod '{fm}'");
                foreach (var k in fc.Keys ?? [])
                {
                    fcfg.Add($"- {Short(k.Key, 80)} = {Short(k.Value, 60)}");
                    fcfgCtl.Add(ConfigControl(fc.Path, k));
                }
            }
            Section("Settings saved in another mod's folder (config controls: source config, this file path)", fcfg, 150, "X", fcfgCtl);

            var sn = new List<string>();
            foreach (var pk in cat.SkyrimNet.Packages) sn.Add($"- package {pk.Id} {pk.Version}: {Short(pk.Description, 160)}");
            foreach (var a in cat.SkyrimNet.Actions) sn.Add($"- action {a.Name}: {Short(a.Description, 160)}");
            foreach (var r in cat.SkyrimNet.RuntimeRegistrations) sn.Add($"- registers {r.Kind} {r.Name} (script {r.Script})");
            foreach (var t in cat.SkyrimNet.Triggers) sn.Add($"- trigger {t}");
            if (cat.SkyrimNet.Prompts.Count > 0)
                sn.Add($"- prompts: {cat.SkyrimNet.Prompts.Count} ({string.Join(", ", cat.SkyrimNet.Prompts.GroupBy(x => x.Layer).Select(g => $"{g.Count()} {g.Key}"))}); " +
                       $"{cat.SkyrimNet.Prompts.Count(x => !x.WinsFile)} lose to another layer");
            Section("SkyrimNet", sn, 60, "K");

            Section("Animations and distribution",
                cat.Animations.Select(a => $"- {a.Kind} {a.Path} ({a.Entries} entries){(a.Detail != null ? " " + Short(a.Detail, 80) : "")}")
                    .Concat(cat.Distributors.Select(d => $"- {d.Kind} {d.Path} ({d.Lines} lines{(d.Wins ? "" : ", overridden")})")), 40, "V");

            // the author's own documentation in the shipped sources: API guides, function docs, documented mod events
            // (a DLL that sends events has no script that does - they appear only here)
            var docs = new List<string>();
            foreach (var d in cat.ScriptDocs)
            {
                docs.Add($"### {d.Script} ({d.File})");
                if (d.Events.Count > 0) docs.Add($"documented mod events: {string.Join(", ", d.Events)}");
                foreach (var b in d.Blocks.Take(Lim(3)))
                    // continuation lines indented: a comment line starting with "## " must not read as a dossier section
                    docs.Add("- " + (full ? b.Replace("\r", "").Replace("\n", "\n  ") : Short(b, 1200)));
                if (d.Blocks.Count > Lim(3)) docs.Add($"(+{d.Blocks.Count - 3} more comment blocks: --full)");
                foreach (var fd in d.Functions)
                    docs.Add($"- {fd.Name}: {Short(fd.Doc, 220)}");
            }
            Section($"Documentation in shipped sources ({cat.ScriptDocs.Count} scripts)", docs, 80, "O");
        }

        // options this mod's records make ANOTHER mod's menu show at runtime (rules\runtime-menus.yaml)
        var rtCtl = new List<ControlRef?>();
        var runtimeAdds = ctx.RuntimeMenuOptions.Where(o => o.Mod.Equals(mod, StringComparison.OrdinalIgnoreCase)).Select(o =>
        {
            var owner = ctx.Catalogs.FirstOrDefault(kv => kv.Value.McmMenus.Any(m => string.Equals(m.Script, o.MenuScript, StringComparison.OrdinalIgnoreCase))).Key ?? "?";
            var menuName = ctx.Catalogs.Values.SelectMany(c => c.McmMenus).FirstOrDefault(m => string.Equals(m.Script, o.MenuScript, StringComparison.OrdinalIgnoreCase))?.Name ?? o.MenuScript;
            rtCtl.Add(new ControlRef { Source = "mcm", Menu = menuName, Page = o.Page, Section = o.Section, Option = o.Label });
            var range = o.Min != null || o.Max != null ? $" [{o.Min}..{o.Max}]" : "";
            return $"- {owner} menu {o.MenuScript} [{o.Page}{(o.Section != null ? " > " + o.Section : "")}] {o.Kind} \"{o.Label}\"" +
                   $"{(o.Default != null ? " = " + o.Default : "")}{range} - from {o.Script} on {o.Record}{(o.Help != null ? " - " + Short(o.Help, 140) : "")}";
        });
        Section("Options it adds to another mod's menu at runtime (controls: that menu, this label)", runtimeAdds.ToList(), 30, "R", rtCtl);

        // quests
        var questsByForm = ctx.Quests.ToDictionary(q => q.FormId, StringComparer.OrdinalIgnoreCase);
        var quests = ctx.Quests.Where(q => pluginSet.Contains(q.Plugin)).ToList();
        Section($"Quests ({quests.Count})", quests.Select(q =>
        {
            var frags = q.Fragments.Where(f => f.Calls.Count > 0).OrderBy(f => f.Stage)
                .Select(f => $"{f.Stage}: {Short(string.Join(", ", f.Calls.Distinct().Take(Lim(4))), 90)}");
            return $"- {q.EditorId}{(q.Name != null ? $" \"{q.Name}\"" : "")}: stages {string.Join(",", q.Stages.Take(Lim(30)))}" +
                   (q.Scripts.Count > 0 ? $"; scripts {string.Join(", ", q.Scripts.Take(Lim(6)))}" : "") +
                   (frags.Any() ? $"; fragments {string.Join(" | ", frags.Take(Lim(10)))}" : "");
        }), 80, "Q");

        // attachments to non-quest records
        var att = ctx.Attachments.Where(a => pluginSet.Contains(a.Plugin) && a.Type != "Quest" && a.Type != "DialogResponses")
            .GroupBy(a => a.Type).Select(g => $"- {g.Key} ({g.Count()}): {Short(string.Join(", ", g.Select(a => $"{a.EditorId ?? a.FormId} -> {a.Script}").Distinct().Take(Lim(12))), 400)}");
        Section("Scripts attached to other records", att, 30, "A");

        var signals = Signals(ctx, mod);
        Section($"Script signals ({signals.Count} scripts)", signals.Select(s =>
        {
            var parts = new List<string>();
            if (s.AttachedTo != null) parts.Add("on " + s.AttachedTo);
            if (s.Hotkeys.Count > 0) parts.Add("hotkeys " + string.Join(",", s.Hotkeys));
            if (s.Timers.Count > 0) parts.Add("timers " + string.Join(",", s.Timers.Take(Lim(4))));
            if (s.RandomCalls > 0) parts.Add($"random x{s.RandomCalls}");
            if (s.Listens.Count > 0) parts.Add("listens " + Short(string.Join(",", s.Listens), 120));
            if (s.Sends.Count > 0) parts.Add("sends " + Short(string.Join(",", s.Sends), 120));
            if (s.SkyrimNet.Count > 0) parts.Add("SkyrimNet " + Short(string.Join(",", s.SkyrimNet), 120));
            if (s.Storage.Count > 0) parts.Add("stores " + Short(string.Join(",", s.Storage), 100));
            return $"- {s.Script}: {string.Join("; ", parts)}";
        }), 120, "S");

        // dialogue, one line per quest (a big mod has thousands of lines): what its lines do - the functions they call
        // with their literal arguments, the stages they set, the globals / properties their fragments set - then its
        // player choices and NPC lines, with examples. Every line, word for word: concord dossier MOD --dialogue.
        var modLines = ctx.Dialogue.Where(d => pluginSet.Contains(d.Plugin)).ToList();
        var effects = modLines.ToDictionary<DialogueRecord, DialogueRecord, List<(string Name, string Args)>>(d => d, DialogueEffects, ReferenceEqualityComparer.Instance);
        // examples and argument texts are samples: cut even with --full (--dialogue has every line whole)
        static string Cut(string? s, int n) => s == null ? "" : (s = s.Replace("\r", " ").Replace("\n", " ").Trim()).Length <= n ? s : s[..(n - 1)] + "…";
        // one example per distinct prompt (a topic often repeats one prompt with many responses)
        string Examples(IEnumerable<DialogueRecord> lines, int n) => string.Join(" | ", lines
            .Where(d => !string.IsNullOrWhiteSpace(d.Prompt ?? d.TopicText ?? d.FirstResponse))
            .DistinctBy(d => d.Prompt ?? d.TopicText ?? d.FirstResponse)
            .Select(d => (d.Prompt ?? d.TopicText) is { } pr
                ? $"\"{Cut(pr, 60)}\"" + (Cut(d.FirstResponse, 50) is { Length: > 0 } r ? $" -> \"{r}\"" : "")
                : $"\"{Cut(d.FirstResponse, 70)}\"")
            .Take(full ? n + 1 : n));
        var scripted = new List<string>();
        foreach (var g in modLines.Select(d => (d, Fx: effects[d])).Where(x => x.Fx.Count > 0)
                     .GroupBy(x => QuestName(questsByForm, x.d.Quest)).OrderByDescending(g => g.Count()))
        {
            var fns = g.SelectMany(x => x.Fx).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(f => f.Count()).ThenBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
                .Select(f =>
                {
                    // quest objectives are bookkeeping: their numbers say nothing the stages do not
                    var args = f.Key.StartsWith("SetObjective", StringComparison.OrdinalIgnoreCase) ? []
                        : f.Select(x => x.Args).Where(a => a.Length > 0).Distinct().ToList();
                    var stages = f.Key.Equals("SetStage", StringComparison.OrdinalIgnoreCase);
                    var shown = stages ? args.OrderBy(a => int.TryParse(a, out var n) ? n : int.MaxValue).ToList() : args;
                    var keep = stages ? Lim(30) : full ? 6 : 3;
                    return $"{f.First().Name} x{f.Count()}" + (args.Count == 0 ? ""
                        : $" ({string.Join(" | ", shown.Take(keep).Select(a => Cut(a, 40)))}{(args.Count > keep ? $" +{args.Count - keep}" : "")})");
                }).ToList();
            var sets = g.Select(x => x.d.FragmentScript).Where(f => f != null).Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(f => ctx.Scripts.Get(f!)?.Writes.Where(w => w.Via == "global" || w.Owner != null).Select(w => w.Name)
                                 .Distinct(StringComparer.OrdinalIgnoreCase) ?? [])
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Count())
                .Select(n => n.Count() > 1 ? $"{n.Key} x{n.Count()}" : n.Key).ToList();
            scripted.Add($"- [{g.Key}] {g.Count()} line(s): {string.Join(", ", fns.Take(Lim(12)))}{(fns.Count > Lim(12) ? $", +{fns.Count - 12} more functions" : "")}" +
                         (sets.Count > 0 ? $"; sets {string.Join(", ", sets.Take(Lim(10)))}{(sets.Count > Lim(10) ? $" +{sets.Count - 10}" : "")}" : "") +
                         $"; e.g. {Examples(g.Select(x => x.d), 2)}");
        }
        Section($"Dialogue that runs scripts, by quest ({modLines.Count(d => effects[d].Count > 0)} lines; each line: concord dossier \"{mod}\" --dialogue)",
            scripted, 100, "D");
        var playerChoices = modLines.Where(d => (d.Prompt != null || d.TopicText != null) && effects[d].Count == 0)
            .GroupBy(d => QuestName(questsByForm, d.Quest)).OrderByDescending(g => g.Count())
            .Select(g => $"- [{g.Key}] {g.Count()} player choice(s) in {g.Select(d => d.Topic).Distinct().Count()} topic(s), e.g. {Examples(g, 3)}");
        Section("Player dialogue choices (without scripts), by quest", playerChoices, 80, "P");
        var barks = modLines.Where(d => d.Prompt == null && d.TopicText == null && d.FirstResponse != null && effects[d].Count == 0)
            .GroupBy(d => QuestName(questsByForm, d.Quest)).OrderByDescending(g => g.Count())
            .Select(g =>
            {
                var topics = g.Where(d => d.Topic != null).GroupBy(d => d.Topic!).OrderByDescending(t => t.Count()).Select(t => $"{t.Key} {t.Count()}").ToList();
                return $"- [{g.Key}] {g.Count()} NPC line(s)" +
                       (topics.Count > 0 ? $" in {topics.Count} topic(s) ({string.Join(", ", topics.Take(Lim(4)))}{(topics.Count > Lim(4) ? $", +{topics.Count - 4}" : "")})" : "") +
                       $", e.g. {Examples(g, 2)}";
            });
        Section($"NPC lines without a player choice or script, by quest ({modLines.Count(d => d.Prompt == null && d.TopicText == null && d.FirstResponse != null && effects[d].Count == 0)})",
            barks, 60, "N");

        // what parallel drafters found about THIS mod while mapping another (staging\notes\<mod>.md, one finding a line):
        // a DLL's events seen only from the listener, a setting another mod overwrites...
        var notesFile = Path.Combine(ctx.Ws.StagingDir, "notes", mod + ".md");
        if (File.Exists(notesFile))
            Section("Notes other drafters left about this mod (verify each against the evidence before using it)",
                File.ReadAllLines(notesFile).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))
                    .Select(l => l.StartsWith("- ") ? l : "- " + l), 60, "T");

        var text = sb.ToString();
        if (!full && text.Length > opt.MaxChars)
            text = text[..opt.MaxChars] + $"\n... dossier cut at {opt.MaxChars:N0} characters (concord dossier \"{mod}\" --full)\n";
        return text;
    }

    /// <summary>Every dialogue line of a mod (or of one of its quests) word for word: prompt, first response, the calls
    /// its fragment makes, the globals / properties it sets, how many conditions it has. What a bridge or the Chronicle
    /// mirrors; the dossier only summarises dialogue by quest.</summary>
    public static string DialogueLines(MapContext ctx, string mod, string? quest = null)
    {
        var plugins = ModProfiler.Profile(ctx, mod).Plugins.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var quests = ctx.Quests.ToDictionary(q => q.FormId, StringComparer.OrdinalIgnoreCase);
        var lines = ctx.Dialogue.Where(d => plugins.Contains(d.Plugin) &&
                                            (quest == null || QuestName(quests, d.Quest).Equals(quest, StringComparison.OrdinalIgnoreCase))).ToList();
        static string Clean(string s) => s.Replace("\r", " ").Replace("\n", " ").Trim();
        var sb = new StringBuilder();
        sb.AppendLine($"# {mod} - dialogue{(quest != null ? " of " + quest : "")} ({lines.Count} lines)");
        foreach (var g in lines.GroupBy(d => QuestName(quests, d.Quest)).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine().AppendLine($"## {g.Key} ({g.Count()} lines)");
            foreach (var d in g.OrderBy(d => d.Topic, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.FormId, StringComparer.OrdinalIgnoreCase))
            {
                var calls = d.BeginCalls.Concat(d.EndCalls).Where(c => !c.Contains("GetOwningQuest", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
                var sets = d.FragmentScript != null && ctx.Scripts.Get(d.FragmentScript) is { } s
                    ? s.Writes.Where(w => w.Via == "global" || w.Owner != null)
                        .Select(w => (w.Owner != null ? w.Owner + "." : "") + w.Name + (w.Value is { IsLiteral: true } v ? $" = {v.Value}" : ""))
                        .Distinct().ToList()
                    : [];
                sb.AppendLine($"- {d.FormId} [{d.Topic}]" +
                              ((d.Prompt ?? d.TopicText) is { } p ? $" player: \"{Clean(p)}\"" : "") +
                              (d.FirstResponse != null ? $" -> \"{Clean(d.FirstResponse)}\"" : "") +
                              (calls.Count > 0 ? $" => {string.Join(", ", calls)}" : "") +
                              (sets.Count > 0 ? $"; sets {string.Join(", ", sets)}" : "") +
                              (d.Conditions > 0 ? $" ({d.Conditions} condition(s))" : ""));
            }
        }
        return sb.ToString();
    }

    private static string QuestName(Dictionary<string, QuestRecord> quests, string? formId) =>
        formId != null && quests.TryGetValue(formId, out var q) ? q.EditorId ?? formId : formId ?? "?";

    private static readonly System.Text.RegularExpressions.Regex CallName = new(@"^(?:[^(]*\.)?(\w+)\((.*)\)$");

    /// <summary>What a dialogue line does: each call its fragment makes (function name, its literal arguments) - reads
    /// (Get* / Is* / Has*) and logging left out, since they change nothing.</summary>
    private static List<(string Name, string Args)> DialogueEffects(DialogueRecord d)
    {
        var list = new List<(string, string)>();
        foreach (var c in d.BeginCalls.Concat(d.EndCalls))
        {
            if (CallName.Match(c) is not { Success: true } m) continue;
            var name = m.Groups[1].Value;
            if (name.StartsWith("Get", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Is", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Has", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Trace", StringComparison.OrdinalIgnoreCase)) continue;
            // literal arguments only ("<akSpeaker>" / "<::temp0>" are variables)
            var args = string.Join(", ", m.Groups[2].Value.Split(", ").Where(a => !(a.StartsWith('<') && a.EndsWith('>'))));
            list.Add((name, args));
        }
        return list;
    }
}
