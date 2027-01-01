using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Extract;

/// <summary>A SkyUI menu read from its decompiled source, for one mod.</summary>
public sealed record DecompiledMenu(string Mod, string Script, string Hash, McmMenu Menu);

/// <summary>What the quest record says about a SkyUI menu script: the name shown in the MCM list (ModName property) and,
/// for menus that set them in the record, the page names (Pages property).</summary>
public sealed record MenuIdentity(string Script, string Quest, string? DisplayName, List<string> Pages);

/// <summary>Decompiles every SkyUI MCM script (through houseCARL) and reads it with PscMenuParser. Cached by the script's
/// content hash in cache\decompiled\&lt;script&gt;\&lt;hash&gt;\, so a script is decompiled once per version.</summary>
public static class MenuDecompiler
{
    public static List<DecompiledMenu> Run(IReadOnlyDictionary<string, ModCatalog> catalogs, ScriptStore store, ExtractContext ectx,
        string cacheDir, RunLog log)
    {
        var jobs = catalogs.SelectMany(kv => kv.Value.McmMenus.Where(m => m.Source == "skyui" && m.Script != null)
            .Select(m => (Mod: kv.Key, Script: m.Script!))).DistinctBy(x => x.Script.ToLowerInvariant()).ToList();
        var results = new List<DecompiledMenu>();
        HouseCarlClient? hc = null;
        int decompiled = 0, cached = 0, failed = 0;
        // a script's source: decompiled once per content hash (cache\decompiled\<script>\<hash>\)
        (string? Psc, string Dir, string Hash, string? Error) Source(string script)
        {
            var raw = store.Raw(script);
            if (raw == null) return (null, "", "", "script not found");
            var hash = Convert.ToHexString(SHA256.HashData(raw.Value.Bytes))[..16].ToLowerInvariant();
            var dir = Path.Combine(cacheDir, script, hash);
            var psc = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.psc").FirstOrDefault() : null;
            if (psc != null) { cached++; return (psc, dir, hash, null); }
            // a script houseCARL could not decompile fails again until the script or houseCARL changes: not retried
            var failedFile = Path.Combine(dir, "failed.txt");
            var hcVersion = LoadOrderKey.HouseCarlVersion();
            if (File.Exists(failedFile) && File.ReadAllLines(failedFile) is [var v, var failedWhy, ..] && v == hcVersion)
                return (null, dir, hash, failedWhy + " (cached failure: same script, same houseCARL)");
            Directory.CreateDirectory(dir);
            var pex = raw.Value.LoosePath;
            if (pex == null)
            {
                pex = Path.Combine(dir, "pex", script + ".pex");
                Directory.CreateDirectory(Path.GetDirectoryName(pex)!);
                Concord.Core.Util.AtomicFile.WriteAllBytes(pex, raw.Value.Bytes);
            }
            hc ??= HouseCarlClient.Start();
            string text;
            try { text = hc.CallTool("housecarl_decompile_script", new JsonObject { ["paths"] = new JsonArray(pex), ["out_path"] = dir }, TimeSpan.FromMinutes(5)); }
            catch (Exception e) { return (null, dir, hash, "decompile failed: " + e.Message); }
            psc = Directory.GetFiles(dir, "*.psc").FirstOrDefault();
            if (psc == null)
            {
                var why = $"houseCARL wrote no source ({Short(text)})";
                Concord.Core.Util.AtomicFile.WriteAllLines(failedFile, [hcVersion, why]);
                return (null, dir, hash, why);
            }
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(dir, "decompile.txt"), text);
            decompiled++;
            return (psc, dir, hash, null);
        }
        try
        {
            using var meter = log.Part("SkyUI menus: decompiling and reading", jobs.Count, "menu scripts");
            foreach (var (mod, script) in jobs)
            {
                using var counted = meter.One();
                var (psc, dir, hash, error) = Source(script);
                if (psc == null)
                {
                    // round 8 (item 6.2): the menu is not lost - its options stay as Concord's own compiled-code reading
                    // (Pex) found them; only what the source adds (sections, states, defaults from the code) is missing
                    var own = catalogs[mod].McmMenus.FirstOrDefault(m => m.Script?.Equals(script, StringComparison.OrdinalIgnoreCase) == true)?.Options.Count ?? 0;
                    log.Warn($"{script}: {error} - its {own} option(s) come from Concord's compiled-code reading, without the source's sections and defaults");
                    failed++;
                    continue;
                }
                // a framework between the menu and SKI_ConfigBase (ecMCM, iSUm, zbf) holds OnPageReset and the helpers
                // that add the options: read with the menu
                var parents = new List<string>();
                var parentNames = new List<string>();
                for (var p = store.Get(script)?.Parent; p != null && !p.Equals("SKI_ConfigBase", StringComparison.OrdinalIgnoreCase) && parents.Count < 4;
                     p = store.Get(p)?.Parent)
                {
                    var (ppsc, _, _, perr) = Source(p);
                    if (ppsc == null) { log.Warn($"{script}: parent {p}: {perr}"); break; }
                    parents.Add(File.ReadAllText(ppsc));
                    parentNames.Add(p);
                }
                var menu = PscMenuParser.Parse(File.ReadAllText(psc), script, ectx.Tr, parents);
                if (menu == null) { log.Warn($"{script}: no OnPageReset in the source"); failed++; continue; }
                if (parentNames.Count > 0) menu.Notes.Add($"read with the script(s) it extends: {string.Join(", ", parentNames)}");
                var note = File.Exists(Path.Combine(dir, "decompile.txt")) ? File.ReadAllText(Path.Combine(dir, "decompile.txt")) : "";
                if (note.Contains("failure", StringComparison.OrdinalIgnoreCase) && !note.Contains("all structured clean", StringComparison.OrdinalIgnoreCase))
                    menu.Notes.Add("the decompile reported functions it could not structure; options there may be missing");
                results.Add(new DecompiledMenu(mod, script, hash, menu));
            }
        }
        finally { hc?.Dispose(); }
        log.Info($"menus: {jobs.Count} SkyUI menu scripts - {decompiled} decompiled, {cached} cached, {failed} failed; " +
                 $"{results.Sum(r => r.Menu.Options.Count):N0} options, {results.Sum(r => r.Menu.Options.Count(o => o.Page != null)):N0} with a page, " +
                 $"{results.Sum(r => r.Menu.Options.Count(o => o.Help != null)):N0} with help, " +
                 $"{results.Sum(r => r.Menu.Options.Count(o => o.Min != null || o.Default != null)):N0} with a range or default, " +
                 $"{results.Sum(r => r.Menu.Options.Count(o => o.Text == null)):N0} computed labels");
        return results;
    }

    /// <summary>When the compiled-code reading is kept, still gives its options what the source reading found each one
    /// shows and writes, matched by kind and untranslated label. A label the source reading has more than one way
    /// ("Drips" for the player and for NPCs, or a linked and an unlinked "Enabled") stays unlinked rather than guessed.</summary>
    private static void CarryLinks(McmMenu compiled, McmMenu source)
    {
        var links = source.Options.GroupBy(o => (o.Kind, Label: o.RawText ?? o.Text))
            .Select(g => g.DistinctBy(o => (o.Shows, string.Join("\n", o.Writes ?? []))).ToList())
            .Where(l => l.Count == 1 && (l[0].Shows != null || l[0].Writes != null))
            .ToDictionary(l => (l[0].Kind, Label: l[0].RawText ?? l[0].Text), l => l[0]);
        var carried = 0;
        compiled.Options = compiled.Options.Select(o =>
        {
            if (o.Shows != null || o.Writes != null || !links.TryGetValue((o.Kind, o.RawText ?? o.Text), out var s)) return o;
            carried++;
            return o with { Shows = s.Shows, Writes = s.Writes };
        }).ToList();
        if (carried > 0) compiled.Notes.Add($"{carried} options got what they show / write from the source reading, matched by label");
    }

    /// <summary>Puts the source-read menus in place of the compiled-code ones (same script), keeping the compiled-code
    /// reader's help / ranges for state options the source reader did not fill.</summary>
    public static void Apply(IDictionary<string, ModCatalog> catalogs, IEnumerable<DecompiledMenu> menus)
    {
        foreach (var d in menus)
        {
            if (!catalogs.TryGetValue(d.Mod, out var cat)) continue;
            var i = cat.McmMenus.FindIndex(m => string.Equals(m.Script, d.Script, StringComparison.OrdinalIgnoreCase));
            if (i < 0) continue;
            var old = cat.McmMenus[i];
            // never lose options: if the source reading found clearly fewer than the compiled-code reading (helpers in
            // other scripts, constructs the line reader does not follow), keep the compiled-code options and say why
            var oldCount = old.Options.Count(o => o.Kind != "header");
            if (d.Menu.Options.Count < oldCount * 0.95)
            {
                old.Notes.Add($"source reading found {d.Menu.Options.Count} of {oldCount} options - kept the compiled-code reading (no pages)");
                if (old.Pages.Count == 0) old.Pages = d.Menu.Pages;
                old.Files = d.Menu.Files;
                CarryLinks(old, d.Menu);
                continue;
            }
            var byState = old.Options.Where(o => o.Id != null).GroupBy(o => "state:" + o.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var merged = d.Menu.Options.Select(o => o.Id != null && byState.TryGetValue(o.Id, out var p)
                ? o with { Help = o.Help ?? p.Help, Default = o.Default ?? p.Default, Min = o.Min ?? p.Min, Max = o.Max ?? p.Max, Step = o.Step ?? p.Step }
                : o).ToList();
            cat.McmMenus[i] = new McmMenu
            {
                Source = "skyui+source", Name = old.Name, Script = old.Script, ScriptParent = old.ScriptParent, DisplayName = d.Menu.DisplayName,
                Pages = d.Menu.Pages.Count > 0 ? d.Menu.Pages : old.Pages, Options = merged, Files = d.Menu.Files,
                Notes = d.Menu.Notes.Concat(old.Notes.Where(n => !n.StartsWith("needs decompile"))).Append("pages and sections from the decompiled source").ToList(),
            };
        }
    }

    /// <summary>Reads the ModName / Pages properties of each menu script from its quest record (one houseCARL call for all
    /// menus). quests: (menu script, quest FormID) - from the script attachments.</summary>
    public static List<MenuIdentity> ReadIdentities(IReadOnlyList<(string Script, string Quest)> quests, string workFile, RunLog log,
        string? loadOrderKey = null)
    {
        var result = new List<MenuIdentity>();
        if (quests.Count == 0) return result;
        if (!HouseCarlClient.RecordsToFile(new JsonObject
            {
                ["formids"] = new JsonArray(quests.Select(q => (JsonNode)q.Quest).Distinct().ToArray()),
                ["project"] = new JsonObject { ["form"] = "rows", ["fields"] = new JsonArray("VirtualMachineAdapter.Scripts"), ["depth"] = 6 },
            }, workFile, loadOrderKey, TimeSpan.FromMinutes(10)))
            log.Info("menu identities: load order unchanged - houseCARL's last answer reused");
        var wanted = quests.GroupBy(q => q.Quest, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Script).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        var first = true;
        foreach (var line in File.ReadLines(workFile))
        {
            if (first) { first = false; continue; }
            if (line.Length == 0 || JsonNode.Parse(line) is not { } row) continue;
            var formId = row["formid"]?.GetValue<string>() ?? "";
            var fields = (row["fields"] as JsonArray ?? []).Select(f => (Path: f?["path"]?.GetValue<string>() ?? "",
                Value: f?["value"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null)).ToList();
            string? Get(string path) => fields.FirstOrDefault(f => f.Path == path).Value;
            for (var i = 0; Get($"VirtualMachineAdapter.Scripts[{i}].Name") is { } script; i++)
            {
                if (!wanted.TryGetValue(formId, out var scripts) || !scripts.Contains(script)) continue;
                string? display = null;
                var pages = new List<string>();
                for (var k = 0; Get($"VirtualMachineAdapter.Scripts[{i}].Properties[{k}].Name") is { } prop; k++)
                {
                    var p = $"VirtualMachineAdapter.Scripts[{i}].Properties[{k}].Data";
                    if (prop.Equals("ModName", StringComparison.OrdinalIgnoreCase)) display = Get(p);
                    else if (prop.Equals("Pages", StringComparison.OrdinalIgnoreCase))
                        for (var m = 0; Get($"{p}[{m}]") is { } page; m++) pages.Add(page);
                }
                result.Add(new MenuIdentity(script, formId, display, pages));
            }
        }
        log.Info($"menu identities: {result.Count} menus, {result.Count(r => r.DisplayName != null)} with a display name, " +
                 $"{result.Count(r => r.Pages.Count > 0)} with pages in the record");
        return result;
    }

    /// <summary>Puts display names, quests and record-set pages on the catalog's menus (all sources, decompiled or not).</summary>
    public static void ApplyIdentities(IDictionary<string, ModCatalog> catalogs, IEnumerable<MenuIdentity> ids, Func<string, string> tr)
    {
        var byScript = ids.GroupBy(i => i.Script, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var m in catalogs.Values.SelectMany(c => c.McmMenus))
        {
            if (m.Script == null || !byScript.TryGetValue(m.Script, out var id)) continue;
            m.DisplayName ??= id.DisplayName; // a ModName the script assigns in code (read from its source) wins at runtime
            m.Quest = id.Quest;
            if (m.Pages.Count == 0 && id.Pages.Count > 0) m.Pages = id.Pages.Select(tr).ToList();
        }
    }

    private static string Short(string s) => s.Length > 200 ? s[..200] + "…" : s;
}
