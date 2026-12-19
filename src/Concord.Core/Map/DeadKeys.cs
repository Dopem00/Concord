using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Map;

/// <summary>One settings key and who reads it. Status: read (a script, DLL or text file names it), built (no reader names
/// it whole, but a script builds keys from a prefix / suffix it starts or ends with: "abc." + x), menu (only a menu
/// shows or writes it: nothing that acts on it), dead (nothing names it). ReadBy: up to 5 readers.</summary>
public sealed record DeadKeyRow(string Mod, string File, string Key, string Value, string Status, List<string> ReadBy, string? BuiltBy);

public sealed class DeadKeysResult
{
    public string Taken { get; set; } = "";
    public List<DeadKeyRow> Rows { get; set; } = [];
    public List<string> Searched { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>'concord deadkeys [MOD...]': settings keys nothing reads - the method of the hand sweeps (acct2
/// two of the author's dead-code sweeps) as code. Keys: StorageUtil JSON settings (SKSE\Plugins\StorageUtilData\**
/// settings / config JSON; a JsonUtil type group "int" / "float" / "string" ... is not part of the key) and, with
/// configs, the mods' INI / TOML settings. Readers, list-wide: every winning script's string table; the owning mod's SKSE
/// DLLs (ASCII and UTF-16 strings); the owning mod's other text (JSON, YAML, prompts, INI) and every SkyrimNet prompt /
/// YAML. A prefix a script concatenates keys from ("mod.area." + x) marks keys under it "built", like the hand method.
/// The verdict is a lead, never a removal: a key read only by a mod outside this list, by a build step or by a save's
/// old value is dead here and alive there (lostreaders1218's 22 keys were all alive or deliberate).</summary>
public static class DeadKeys
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> JsonUtilGroups = new(Cmp)
        { "int", "float", "string", "form", "intList", "floatList", "stringList", "formList", "bool" };
    private static readonly Regex Token = new(@"[A-Za-z_][A-Za-z0-9_.:\-]{2,}", RegexOptions.Compiled);

    /// <summary>The key a reader names: a JsonUtil file's type group is not part of it ("int.mod.x" -> "mod.x").</summary>
    public static string ReadKey(string flat)
    {
        var dot = flat.IndexOf('.');
        return dot > 0 && JsonUtilGroups.Contains(flat[..dot]) ? flat[(dot + 1)..] : flat;
    }

    public static DeadKeysResult Run(Workspace ws, Instance inst, IReadOnlyCollection<string> mods, bool configs, bool allJson)
    {
        var st = ws.StateDir;
        if (MapContext.MissingStep(st) is { } step && step != "records") throw new InvalidOperationException(MapContext.MissingMessage(step, false));
        var r = new DeadKeysResult { Taken = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
        var v = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
        bool InScope(string layer) => mods.Count == 0 || mods.Contains(layer, Cmp);

        // the keys
        var keys = new List<(string Mod, string File, string Key, string Value, string Ext)>();
        foreach (var (rel, provs) in v.Files.Where(kv => kv.Key.StartsWith("skse/plugins/storageutildata/") && kv.Key.EndsWith(".json")))
        {
            var w = provs[^1];
            if (!InScope(w.Layer) || !w.Loose || !(allJson || IsSettingsName(Path.GetFileName(rel)))) continue;
            if (new FileInfo(w.FullPath).Length > 8 * 1024 * 1024) { r.Notes.Add($"{rel}: over 8 MB, not read"); continue; }
            try
            {
                foreach (var k in ConfigExtractor.Keys("json", ExtractContext.ReadText(w.FullPath)))
                    if (!k.Key.Split('.').Any(p => p.StartsWith('_')) && !k.Key.Contains('[')) keys.Add((w.Layer, rel, ReadKey(k.Key), k.Value, "json"));
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { r.Notes.Add($"{rel}: unreadable ({e.Message})"); }
        }
        var inv = Json.Read<InventorySnapshot>(Path.Combine(st, "inventory.json"))!;
        if (configs)
            foreach (var rec in inv.ModsByName.Values.Where(m => InScope(m.Name)))
            {
                var cat = Json.Read<ModCatalog>(Path.Combine(ws.CatalogDir, rec.Name, rec.EffectiveFingerprint + ".json"));
                foreach (var c in cat?.Configs.Where(c => c.Wins && c.Keys != null && c.Format is "ini" or "toml" && !c.Path.StartsWith("mcm/settings/") &&
                                                          (c.Role == null || c.Role == "settings")) ?? [])
                    foreach (var k in c.Keys!)
                        keys.Add((rec.Name, c.Path, k.Key.Contains('.') ? k.Key[(k.Key.LastIndexOf('.') + 1)..] : k.Key, k.Value, c.Format));
            }
        r.Searched.Add($"{keys.Count:N0} key(s): StorageUtil JSON settings{(configs ? " + INI / TOML settings" : "")}{(mods.Count > 0 ? $" of {string.Join(", ", mods)}" : ", every mod")}");

        // the readers
        var strings = ScriptStrings.Build(v);
        var pexNames = new Dictionary<string, List<string>>(Cmp);
        var prefixes = new Dictionary<string, string>(Cmp);
        var suffixes = new Dictionary<string, string>(Cmp);
        foreach (var (script, (layer, sts)) in strings.ByScript)
            foreach (var s in sts)
            {
                (pexNames.TryGetValue(s, out var l) ? l : pexNames[s] = []).Add($"{script} ({layer})");
                if (s.Length >= 3 && (s.EndsWith('.') || s.EndsWith('_'))) prefixes.TryAdd(s, $"{script} ({layer})");
                if (s.Length >= 4 && s.StartsWith('.')) suffixes.TryAdd(s, $"{script} ({layer})");
            }
        r.Searched.Add($"{strings.ByScript.Count:N0} winning scripts' string tables{(strings.Unreadable > 0 ? $" ({strings.Unreadable} unreadable)" : "")}");
        var owners = keys.Select(k => k.Mod).Distinct(Cmp).ToList();
        var modText = new ConcurrentDictionary<string, Dictionary<string, string>>(Cmp); // mod -> token -> where
        var dllCount = 0;
        Parallel.ForEach(owners, mod =>
        {
            var d = new Dictionary<string, string>(Cmp);
            foreach (var (rel, provs) in v.Files.Where(kv => kv.Value[^1].Layer.Equals(mod, StringComparison.OrdinalIgnoreCase) && kv.Value[^1].Loose))
            {
                var ext = Path.GetExtension(rel).ToLowerInvariant();
                var full = provs[^1].FullPath;
                long len;
                try { len = new FileInfo(full).Length; } catch (IOException) { continue; }
                if (ext == ".dll" && rel.StartsWith("skse/plugins/") && len < 64 * 1024 * 1024)
                {
                    Interlocked.Increment(ref dllCount);
                    foreach (var t in DllStrings(full)) d.TryAdd(t, rel);
                }
                else if (ext is ".json" or ".yaml" or ".yml" or ".prompt" or ".ini" or ".toml" or ".txt" && len < 4 * 1024 * 1024 &&
                         !keys.Any(k => k.File.Equals(rel, StringComparison.OrdinalIgnoreCase)))
                {
                    try { foreach (Match m in Token.Matches(File.ReadAllText(full))) d.TryAdd(m.Value.Trim('.', ':'), rel); }
                    catch (IOException) { }
                }
            }
            modText[mod] = d;
        });
        var snTokens = new Dictionary<string, string>(Cmp);
        foreach (var (rel, provs) in v.Files.Where(kv => kv.Key.StartsWith("skse/plugins/skyrimnet/") && (kv.Key.EndsWith(".prompt") || kv.Key.EndsWith(".yaml") || kv.Key.EndsWith(".yml"))))
            if (provs[^1].Loose)
                try { foreach (Match m in Token.Matches(File.ReadAllText(provs[^1].FullPath))) snTokens.TryAdd(m.Value.Trim('.', ':'), $"{provs[^1].Layer}: {rel}"); }
                catch (IOException) { }
        r.Searched.Add($"{dllCount} SKSE DLL(s) and the other text files of the {owners.Count} owning mod(s); {snTokens.Count:N0} SkyrimNet prompt / YAML tokens");

        // menus: what they show / write (a key only a menu names is not read by anything that acts on it)
        // list-wide: a menu of one mod can set another's key; only the menus of each catalog are read
        var menuNames = new ConcurrentDictionary<string, string>(Cmp);
        Parallel.ForEach(inv.ModsByName.Values, rec =>
        {
            foreach (var m in Json.ReadOnly<ModCatalog>(Path.Combine(ws.CatalogDir, rec.Name, rec.EffectiveFingerprint + ".json"), nameof(ModCatalog.McmMenus))?.McmMenus ?? [])
                foreach (var o in m.Options)
                    foreach (var n in (o.Writes ?? []).Append(o.Shows).Append(o.Id).OfType<string>())
                        foreach (Match t in Token.Matches(n))
                            foreach (var part in t.Value.Split(':').Prepend(t.Value)) menuNames.TryAdd(part, $"menu '{m.DisplayName ?? m.Name}' ({rec.Name})");
        });

        foreach (var (mod, file, key, value, _) in keys.DistinctBy(k => (k.Mod, k.File, k.Key)))
        {
            var by = new List<string>();
            if (pexNames.TryGetValue(key, out var ps)) by.AddRange(ps.Take(3).Select(p => "script " + p));
            if (modText.TryGetValue(mod, out var mt) && mt.TryGetValue(key, out var where)) by.Add((where.EndsWith(".dll") ? "dll " : "file ") + where);
            if (snTokens.TryGetValue(key, out var sw)) by.Add("skyrimnet " + sw);
            string status, built = null!;
            if (by.Count > 0) status = "read";
            else if (prefixes.Keys.Where(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase) && p.Length < key.Length).MaxBy(p => p.Length) is { } pre)
                (status, built) = ("built", $"\"{pre}\" + ... in {prefixes[pre]}");
            else if (suffixes.Keys.FirstOrDefault(s => key.EndsWith(s, StringComparison.OrdinalIgnoreCase) && s.Length < key.Length) is { } suf)
                (status, built) = ("built", $"... + \"{suf}\" in {suffixes[suf]}");
            else if (menuNames.TryGetValue(key, out var menu)) (status, by) = ("menu", [menu]);
            else status = "dead";
            r.Rows.Add(new DeadKeyRow(mod, file, key, value.Length > 80 ? value[..80] + "…" : value, status, by.Take(5).ToList(), built));
        }
        r.Rows = r.Rows.OrderBy(x => x.Status switch { "dead" => 0, "menu" => 1, "built" => 2, _ => 3 }).ThenBy(x => x.Mod, Cmp).ThenBy(x => x.Key, Cmp).ToList();
        r.Notes.Add("a lead, not a removal list: a key read by a mod outside this list, a build step, or kept for old saves shows as dead here");
        return r;
    }

    private static bool IsSettingsName(string name) =>
        new[] { "setting", "config", "option", "pref" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>The printable strings of a DLL (ASCII and UTF-16LE runs of 3+ word characters).</summary>
    public static IEnumerable<string> DllStrings(string path)
    {
        var b = File.ReadAllBytes(path);
        var set = new HashSet<string>(Cmp);
        static bool W(byte c) => c is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9' or (byte)'_' or (byte)'.' or (byte)':' or (byte)'-';
        var sb = new StringBuilder();
        void Flush() { if (sb.Length >= 3) foreach (Match m in Token.Matches(sb.ToString())) set.Add(m.Value.Trim('.', ':')); sb.Clear(); }
        for (var i = 0; i < b.Length; i++) { if (W(b[i])) sb.Append((char)b[i]); else Flush(); }
        Flush();
        for (var i = 0; i + 1 < b.Length; i += 2) { if (b[i + 1] == 0 && W(b[i])) sb.Append((char)b[i]); else Flush(); }
        Flush();
        for (var i = 1; i + 1 < b.Length; i += 2) { if (b[i + 1] == 0 && W(b[i])) sb.Append((char)b[i]); else Flush(); }
        Flush();
        return set;
    }

    public static string Render(DeadKeysResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Settings keys nothing reads - {r.Rows.Count(x => x.Status == "dead")} dead, {r.Rows.Count(x => x.Status == "menu")} menu only, " +
                      $"{r.Rows.Count(x => x.Status == "built")} built from a prefix, {r.Rows.Count(x => x.Status == "read")} read").AppendLine();
        sb.AppendLine($"Taken {r.Taken}. Searched:");
        foreach (var s in r.Searched) sb.AppendLine($"- {s}");
        foreach (var n in r.Notes) sb.AppendLine($"- note: {n}");
        foreach (var g in r.Rows.Where(x => x.Status != "read").GroupBy(x => x.Status))
        {
            sb.AppendLine().AppendLine($"## {g.Key} ({g.Count()})");
            foreach (var m in g.GroupBy(x => (x.Mod, x.File)))
            {
                sb.AppendLine($"### {m.Key.Mod}: {m.Key.File}");
                foreach (var x in m) sb.AppendLine($"- `{x.Key}` = {x.Value}{(x.BuiltBy != null ? $" - built: {x.BuiltBy}" : "")}{(x.Status == "menu" ? $" - {string.Join(", ", x.ReadBy)}" : "")}");
            }
        }
        return sb.ToString();
    }
}
