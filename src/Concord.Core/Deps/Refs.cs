using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Deps;

/// <summary>The string table of every winning top-level script (scripts\*.pex), read in parallel (loose or from its
/// archive): what each script names - functions, types, StorageUtil / JsonUtil keys, mod event names, EditorIDs used as
/// text. Unreadable scripts are counted, not fatal.</summary>
public sealed class ScriptStrings
{
    public Dictionary<string, (string Layer, string[] Strings)> ByScript { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int Unreadable { get; private set; }

    public static ScriptStrings Build(VirtualData v, Func<string, bool>? layer = null)
    {
        var s = new ScriptStrings();
        var winners = v.Files.Where(kv => kv.Key.StartsWith("scripts/") && kv.Key.EndsWith(".pex") && kv.Key.Count(c => c == '/') == 1)
            .Select(kv => (Name: kv.Key[8..^4], Prov: kv.Value[^1])).Where(w => layer == null || layer(w.Prov.Layer)).ToList();
        var archives = new ConcurrentDictionary<string, Bsa>(StringComparer.OrdinalIgnoreCase);
        var results = new ConcurrentDictionary<string, (string, string[])>(StringComparer.OrdinalIgnoreCase);
        var bad = 0;
        Parallel.ForEach(winners, w =>
        {
            try
            {
                byte[] bytes;
                if (w.Prov.Loose) bytes = File.ReadAllBytes(w.Prov.FullPath);
                else
                {
                    var bsa = archives.GetOrAdd(w.Prov.FullPath, Bsa.Open);
                    bytes = bsa.Read(bsa.Find(w.Prov.Archive!) ?? throw new InvalidDataException("entry not found"));
                }
                results[w.Name] = (w.Prov.Layer, PexStrings.Read(bytes));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or IndexOutOfRangeException)
            {
                Interlocked.Increment(ref bad);
            }
        });
        foreach (var (k, val) in results) s.ByScript[k] = val;
        s.Unreadable = bad;
        return s;
    }

    /// <summary>Scripts naming <paramref name="text"/> exactly (case-insensitive, as Papyrus compares strings).</summary>
    public IEnumerable<(string Script, string Layer)> Naming(string text) =>
        ByScript.Where(kv => kv.Value.Strings.Any(x => x.Equals(text, StringComparison.OrdinalIgnoreCase))).Select(kv => (kv.Key, kv.Value.Layer));
}

/// <summary>One reference to the target: Kind (extends, uses-type, attached, listens, sends, names, master, master-off (a
/// plugin that does not load now), distributor, config, menu, skyrimnet, registers), Who (script, plugin, file, record),
/// Layer (the mod), How (the detail).</summary>
public sealed record RefHit(string Kind, string Who, string Layer, string How);

public sealed class RefsResult
{
    public string Target { get; set; } = "";
    public string Taken { get; set; } = "";
    /// <summary>What the target was read as: script, event, key, plugin, form (several when the name fits several).</summary>
    public List<string> As { get; set; } = [];
    public List<RefHit> Hits { get; set; } = [];
    public List<string> Searched { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    /// <summary>With no hit: what that 0 means, and what it does not.</summary>
    public string? None { get; set; }
}

/// <summary>'concord refs NAME': the reverse of the dependency graph - who references a script (extends it, uses its type,
/// carries it on a record, names it), a mod event (sends / listens), a settings key (scripts that name it, menus that
/// write it, config / distributor / SkyrimNet files that hold it), a plugin (masters, distributor and config lines) or a
/// form (Plugin.esp|0x800, an EditorID). Reads the deps / extract / records state plus each winning script's string
/// table. Read-only.</summary>
public static class Refs
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly Regex PluginName = new(@"\.(esp|esm|esl)$", RegexOptions.IgnoreCase);
    private static readonly Regex FormId = new(@"^(0x)?[0-9a-f]{3,8}$|\|", RegexOptions.IgnoreCase);
    // "012EB7:Skyrim.esm": a form as houseCARL, 'concord clashes' and 'concord place' write it
    private static readonly Regex ColonId = new(@"^(?<id>[0-9a-f]{6}|[0-9a-f]{8}):(?<p>[^|]+\.es[pml])$", RegexOptions.IgnoreCase);

    public static RefsResult Find(Workspace ws, Instance inst, string target, string? kind = null, int textLimitMb = 64)
    {
        var st = ws.StateDir;
        if (MapContext.MissingStep(st) is { } step && step != "records") throw new InvalidOperationException(MapContext.MissingMessage(step, false));
        var r = new RefsResult { Target = target, Taken = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
        if (kind is null or "form" && ColonId.Match(target.Trim()) is { Success: true } colon) target = $"{colon.Groups["p"].Value}|0x{colon.Groups["id"].Value}";
        var scripts = Json.ReadLines<ScriptSummary>(Path.Combine(st, "scripts.jsonl"));
        var plugins = Json.Read<List<PluginSummary>>(Path.Combine(st, "plugins.json")) ?? [];
        var isScript = scripts.Any(s => s.Name.Equals(target, StringComparison.OrdinalIgnoreCase));
        var isEvent = scripts.Any(s => s.Sends.Contains(target, Cmp) || s.Listens.Contains(target, Cmp));
        var isPlugin = PluginName.IsMatch(target);
        var isForm = !isPlugin && FormId.IsMatch(target);
        r.As = kind != null ? [kind] : new[] { (isScript, "script"), (isEvent, "event"), (isPlugin, "plugin"), (isForm, "form") }
            .Where(x => x.Item1).Select(x => x.Item2).DefaultIfEmpty("key").ToList();
        // a name that is no script, event or plugin is searched as a key / EditorID too
        if (kind == null && !isPlugin && !r.As.Contains("key")) r.As.Add("key");
        bool As(string k) => r.As.Contains(k);

        // scripts: extends, uses the type, natives
        if (As("script"))
        {
            foreach (var s in scripts)
            {
                if (s.Parent != null && s.Parent.Equals(target, StringComparison.OrdinalIgnoreCase)) r.Hits.Add(new RefHit("extends", s.Name, s.Layer, $"{s.Name} extends {target}"));
                else if (s.Needs.Contains(target, Cmp) && !s.Name.Equals(target, StringComparison.OrdinalIgnoreCase))
                    r.Hits.Add(new RefHit("uses-type", s.Name, s.Layer, $"{s.Name} names the type {target} (a property, variable, cast or call)"));
            }
            r.Searched.Add($"{scripts.Count:N0} scripts' types (deps)");
            if (MapContext.HasRecordsIn(st))
            {
                var att = Json.ReadLines<ScriptAttachment>(Path.Combine(st, "attachments.jsonl"));
                foreach (var a in att.Where(a => a.Script.Equals(target, StringComparison.OrdinalIgnoreCase)))
                    r.Hits.Add(new RefHit("attached", $"{a.Plugin} {a.FormId}", a.Plugin, $"{a.Type} {a.EditorId ?? a.FormId} carries it ({a.How})"));
                r.Searched.Add($"{att.Count:N0} script attachments (records)");
            }
            else r.Notes.Add("records have not run: records carrying the script are not listed ('concord records')");
        }
        if (As("event"))
            foreach (var s in scripts)
            {
                if (s.Sends.Contains(target, Cmp)) r.Hits.Add(new RefHit("sends", s.Name, s.Layer, $"{s.Name} sends the mod event {target}"));
                if (s.Listens.Contains(target, Cmp)) r.Hits.Add(new RefHit("listens", s.Name, s.Layer, $"{s.Name} registers for {target}"));
            }
        if (As("plugin"))
        {
            foreach (var p in plugins.Where(p => p.Masters.Contains(target, Cmp)))
                r.Hits.Add(new RefHit("master", p.Name, p.Layer, $"{p.Name} has {target} as a master"));
            r.Searched.Add($"{plugins.Count:N0} active plugins' masters");
            NotLoaded(r, ws.OpenProfile(inst), target, plugins);
        }

        // the winning copies of distributor, config and SkyrimNet files, and the menus, from the catalogs
        var inv = Json.Read<InventorySnapshot>(Path.Combine(st, "inventory.json"))!;
        var v = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
        var needle = Needle(target);
        var menuHits = new ConcurrentBag<RefHit>();
        var textFiles = new ConcurrentBag<(string Rel, string Layer, string Kind)>();
        Parallel.ForEach(inv.ModsByName.Values, rec =>
        {
            var cat = ModCatalog.Stored(Path.Combine(ws.CatalogDir, rec.Name, rec.EffectiveFingerprint + ".json"),
                nameof(ModCatalog.Distributors), nameof(ModCatalog.Configs), nameof(ModCatalog.SkyrimNet), nameof(ModCatalog.McmMenus));
            if (cat == null) return;
            foreach (var d in cat.Distributors.Where(d => d.Wins)) textFiles.Add((d.Path, rec.Name, "distributor"));
            // config files: their keys and values as extraction parsed them (no file read)
            if (As("key") || As("form") || As("plugin"))
                foreach (var c in cat.Configs.Where(c => c.Wins && c.Keys != null))
                    foreach (var k in c.Keys!.Where(k => needle.IsMatch(k.Value) || KeyIs(k.Key, target)))
                        menuHits.Add(new RefHit("config", $"{c.Path} [{k.Key}]", rec.Name, $"{k.Key} = {(k.Value.Length > 120 ? k.Value[..120] + "…" : k.Value)}"));
            foreach (var a in cat.SkyrimNet.Actions)
            {
                if (a.Script?.Equals(target, StringComparison.OrdinalIgnoreCase) == true || a.Function?.Equals(target, StringComparison.OrdinalIgnoreCase) == true)
                    menuHits.Add(new RefHit("skyrimnet", a.Name ?? a.File, rec.Name, $"SkyrimNet action {a.Name} calls {a.Script}.{a.Function} ({a.File})"));
            }
            foreach (var reg in cat.SkyrimNet.RuntimeRegistrations.Where(x => x.Script.Equals(target, StringComparison.OrdinalIgnoreCase) || x.Name.Equals(target, StringComparison.OrdinalIgnoreCase)))
                menuHits.Add(new RefHit("registers", reg.Script, rec.Name, $"{reg.Script} registers SkyrimNet {reg.Kind} {reg.Name}"));
            if (As("key") || As("script"))
                foreach (var m in cat.McmMenus)
                {
                    if (m.Script?.Equals(target, StringComparison.OrdinalIgnoreCase) == true)
                        menuHits.Add(new RefHit("menu", m.DisplayName ?? m.Name, rec.Name, $"the MCM menu '{m.DisplayName ?? m.Name}' is the script {target}"));
                    foreach (var o in m.Options)
                    {
                        if (o.Writes?.Any(w => needle.IsMatch(w)) == true || o.Shows != null && needle.IsMatch(o.Shows) || o.Id != null && needle.IsMatch(o.Id))
                            menuHits.Add(new RefHit("menu", m.DisplayName ?? m.Name, rec.Name, $"option \"{o.Text}\"{(o.Page != null ? $" (page {o.Page})" : "")} " +
                                (o.Writes?.FirstOrDefault(w => needle.IsMatch(w)) is { } w ? $"writes {w}" : o.Shows != null && needle.IsMatch(o.Shows) ? $"shows {o.Shows}" : $"is {o.Id}")));
                    }
                    foreach (var f in m.Files ?? [])
                        foreach (var k in f.Keys.Where(k => k.Key.Equals(target, StringComparison.OrdinalIgnoreCase)))
                            menuHits.Add(new RefHit("menu", m.DisplayName ?? m.Name, rec.Name, $"stores {k.Key} in {f.Path}"));
                }
        });
        r.Hits.AddRange(menuHits.OrderBy(h => h.Layer, Cmp));

        // text files: distributor lines, config values, SkyrimNet prompts / YAML (winning copies, up to textLimitMb read)
        var sn = v.Files.Where(kv => kv.Key.StartsWith("skse/plugins/skyrimnet/") && (kv.Key.EndsWith(".prompt") || kv.Key.EndsWith(".yaml") || kv.Key.EndsWith(".yml")))
            .Select(kv => (kv.Key, kv.Value[^1].Layer, "skyrimnet"));
        var budget = (long)textLimitMb * 1024 * 1024;
        var read = 0L;
        var skipped = 0;
        var closed = 0;
        var textHits = new ConcurrentBag<RefHit>();
        Parallel.ForEach(textFiles.Concat(sn).DistinctBy(t => t.Item1), t =>
        {
            if (v.Winner(t.Item1) is not { Loose: true } w) return;
            if (SkyrimNet.SnFiles.FileProblem(t.Item1, w) != null) { Interlocked.Increment(ref closed); return; }
            var len = new FileInfo(w.FullPath).Length;
            if (Interlocked.Add(ref read, len) > budget) { Interlocked.Increment(ref skipped); return; }
            string text;
            try { text = ExtractContext.ReadText(w.FullPath); }
            catch (IOException) { return; }
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                if (needle.IsMatch(lines[i]))
                    textHits.Add(new RefHit(t.Item3, $"{t.Item1}:{i + 1}", t.Item2, Secrets.Hide(lines[i].Trim()) is { Length: > 160 } l ? l[..160] + "…" : Secrets.Hide(lines[i].Trim())));
        });
        r.Hits.AddRange(textHits.OrderBy(h => h.Kind).ThenBy(h => h.Who, Cmp));
        r.Searched.Add($"{textFiles.Count:N0} distributor file(s) and the SkyrimNet prompts / YAML (winning copies); every mod's config keys and values (catalogs)");
        if (closed > 0) r.Notes.Add($"{closed} file(s) of SkyrimNet's not searched: they hold a password or a key, or are made for one");
        if (skipped > 0) r.Notes.Add($"{skipped} distributor / prompt file(s) not read: more than {textLimitMb} MB in all (--limit MB to raise it)");

        // every winning script's string table: who names it (a call by name, a StorageUtil key, an event, an EditorID)
        // (a plugin too: Game.GetFormFromFile(0x800, "SkyUI_SE.esp") / GetModByName name it only as text - a soft
        // dependency no master list shows)
        if (As("key") || As("event") || As("script") || As("form") || As("plugin"))
        {
            var strings = ScriptStrings.Build(v);
            var listed = r.Hits.Where(h => h.Kind is "extends" or "uses-type" or "sends" or "listens").Select(h => h.Who).ToHashSet(Cmp);
            foreach (var (s, layer) in strings.Naming(target).OrderBy(x => x.Script, Cmp))
                if (!listed.Contains(s) && !s.Equals(target, StringComparison.OrdinalIgnoreCase))
                    r.Hits.Add(new RefHit("names", s, layer, As("plugin") && PluginName.IsMatch(target)
                        ? $"{s} names the plugin \"{target}\" as text (GetFormFromFile / GetModByName / IsPluginInstalled: a soft dependency)"
                        : $"{s} holds the text \"{target}\" (a string or a name it calls)"));
            r.Searched.Add($"{strings.ByScript.Count:N0} winning scripts' string tables{(strings.Unreadable > 0 ? $" ({strings.Unreadable} unreadable)" : "")}");
        }
        r.Hits = r.Hits.DistinctBy(h => (h.Kind, h.Who, h.How)).ToList();
        if (r.Hits.Count == 0 && r.None == null)
            r.None = As("key") && !As("form") && !isScript && !isEvent
                ? $"\"{target}\" is no script, event or plugin Concord knows here, so it looked for it as a setting's key or an editor ID. Names of items, people and places are not searched: give their ID, for example Skyrim.esm|0x12EB7."
                : "Nothing Concord searched names it. Records inside the plugins are not searched.";
        return r;
    }

    /// <summary>The plugins that need the target and do not load now: of mods that are off, and without a tick. Turned on again, they
    /// need it. One that cannot be read may need it too: then a 0 is no answer.</summary>
    private static void NotLoaded(RefsResult r, Profile profile, string target, List<PluginSummary> active)
    {
        var loads = active.Select(p => p.Name).ToHashSet(Cmp);
        var inst = profile.Instance;
        var on = profile.EnabledModsLowToHigh().ToHashSet(Cmp);
        // Off: why nothing of the mod loads here, null when it does
        var places = profile.ModList().Where(m => m is { Separator: false, Unmanaged: false }).Select(m => (Mod: m.Name, Dir: Path.Combine(inst.ModsDir, m.Name),
                Off: on.Contains(m.Name) ? null : m.Enabled ? "Concord leaves the mod out (its ignore list)" : "the mod is switched off"))
            .Append((VirtualData.OverwriteLayer, inst.OverwriteDir, null)).Append((VirtualData.GameLayer, inst.DataDir, null));
        var ticked = profile.Plugins().Where(p => p.Active).Select(p => p.Name).ToHashSet(Cmp);
        var unread = new List<string>();
        var (there, looked) = (false, 0);
        foreach (var (mod, dir, off) in places)
        {
            string[] files;
            try { files = Directory.Exists(dir) ? Directory.GetFiles(dir) : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread.Add(mod); continue; }
            foreach (var f in files.Where(EspHeader.IsPlugin))
            {
                var name = Path.GetFileName(f);
                if (name.Equals(target, StringComparison.OrdinalIgnoreCase)) { there = true; continue; }
                // a copy that loads was looked at above; a second copy of it says nothing more
                if (off == null && loads.Contains(name)) continue;
                looked++;
                EspHeader h;
                try { h = EspHeader.Read(f); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { unread.Add(name); continue; }
                if (h.Masters.Contains(target, Cmp))
                    r.Hits.Add(new RefHit("master-off", name, mod, $"{name} has {target} as a master, but {off ?? (ticked.Contains(name) ? "it was turned on after Concord's last check ('concord deps' reads the list again)" : "it is not ticked")}"));
            }
        }
        r.Searched.Add($"{looked:N0} plugins that do not load now (mods that are switched off, plugins without a tick)");
        if (unread.Count > 0)
            r.Notes.Add($"{unread.Count} plugin{(unread.Count == 1 ? "" : "s")} could not be read, so nobody knows whether {(unread.Count == 1 ? "it needs" : "they need")} {target}: {string.Join(", ", unread.Take(5))}{(unread.Count > 5 ? ", ..." : "")}");
        r.None = !there && !loads.Contains(target) ? $"There is no plugin \"{target}\" in your list, also not in a mod that is switched off. Look at how the name is written."
            : unread.Count > 0 ? "" : "No plugin in your list needs it, also none that is switched off.";
    }

    /// <summary>The target as a whole word (a key "foo.bar" does not match "foo.barx"; "Skyrim.esm|0x123" matches its
    /// hex with or without 0x / leading zeros).</summary>
    private static Regex Needle(string target)
    {
        if (target.Split('|') is [var plugin, var id] && id.Trim().TrimStart('0', 'x', 'X') is { Length: > 0 } hex)
            return new Regex($@"{Regex.Escape(plugin.Trim())}\s*[|~]\s*(0x)?0*{Regex.Escape(hex)}\b", RegexOptions.IgnoreCase);
        return new Regex($@"(?<![\w.]){Regex.Escape(target)}(?![\w])", RegexOptions.IgnoreCase);
    }

    /// <summary>A flattened config key names the target: the whole key, or its last part ("General.fChance" names fChance).</summary>
    private static bool KeyIs(string key, string target) =>
        key.Equals(target, StringComparison.OrdinalIgnoreCase) ||
        key.Length > target.Length && key.EndsWith(target, StringComparison.OrdinalIgnoreCase) && key[^(target.Length + 1)] == '.';

    public static string Render(RefsResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# References to \"{r.Target}\" ({r.Hits.Count})").AppendLine();
        sb.AppendLine($"Taken {r.Taken}; read as: {string.Join(", ", r.As)}. Searched:");
        foreach (var s in r.Searched) sb.AppendLine($"- {s}");
        foreach (var n in r.Notes) sb.AppendLine($"- note: {n}");
        foreach (var g in r.Hits.GroupBy(h => h.Kind))
        {
            sb.AppendLine().AppendLine($"## {g.Key} ({g.Count()})");
            foreach (var h in g.OrderBy(h => h.Layer, Cmp).ThenBy(h => h.Who, Cmp)) sb.AppendLine($"- {h.Layer}: {h.Who} - {h.How}");
        }
        if (r.Hits.Count == 0 && r.None is { Length: > 0 } none) sb.AppendLine().AppendLine(none);
        return sb.ToString();
    }
}
