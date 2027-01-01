using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Extract;
using Concord.Core.Vfs;
using YamlDotNet.RepresentationModel;

namespace Concord.Core.SkyrimNet;

/// <summary>One layer of SkyrimNet's content library. Kind: overlay (the player's dashboard edits) | hub | local |
/// external (a plugin folder shipped inside a mod) | base (skyrimnet.base, SkyrimNet's own content). Rank: lower wins -
/// overlay -1, plugins by the registry's priority list (0 = top), base last.</summary>
public sealed record SnLayer(string Id, string Kind, bool Enabled, int Rank, string? Title, string? Version, string? MinVersion,
    List<string> Mods, int Files, string? Problem);

/// <summary>One copy of a content file: the layer that holds it, the MO2 layer (mod) the file comes from, its hash.</summary>
public sealed record SnCopy(string Layer, string Mod, string FullPath, string? Archive, string Hash);

/// <summary>One content path (its identity) with every copy, winner first. Root = prompts | triggers | actions | ...;
/// Path = root-relative, lowercase. Active = the winner's resolved activation (a registry override, else the record's own
/// `enabled:`); Pinned = the winner was chosen by a pin.</summary>
public sealed record SnEntry(string Root, string Path, string Display, List<SnCopy> Copies, bool Active, bool Pinned, string? Note)
{
    public SnCopy Winner => Copies[0];
}

/// <summary>A file in a pre-Beta 25 place: the mod that ships it and the content path it would have under Beta 25.</summary>
public sealed record SnLegacy(string Mod, string File, string WouldBe);

public sealed class SnState
{
    public string? BaseVersion { get; set; }
    /// <summary>SkyrimNet.dll's own version (SKSEPlugin_Version), the installed SkyrimNet; null when it is not readable.</summary>
    public string? SkyrimNetVersion { get; set; }
    public List<SnLayer> Layers { get; set; } = [];
    public List<SnEntry> Entries { get; set; } = [];
    /// <summary>Per-save copies (saves\&lt;save&gt;\): counted only - they win for their own playthrough.</summary>
    public int SaveFiles { get; set; }
    /// <summary>Mod -> files it ships in the pre-Beta 25 places (SkyrimNet\prompts\, config\triggers\, config\actions\),
    /// which Beta 25+ no longer reads: dead weight, or content the mod has not migrated.</summary>
    public Dictionary<string, int> LegacyFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Legacy files with no counterpart (same root and path) in any layer: content SkyrimNet does not load at all.</summary>
    public List<SnLegacy> NotLoaded { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

/// <summary>Resolves SkyrimNet's content library (Beta 25+) the way SkyrimNet does, from the virtual Data folder:
/// layers library\skyrimnet.base, library\&lt;id&gt; (Hub / local plugins the registry knows), external\&lt;id&gt; (plugin
/// folders shipped in mods; folder name = manifest id), overlay\ (the player's edits); order and on/off from
/// content-registry.json ("priority": highest first; a pin beats the overlay; "items": per-path activation overrides).
/// Sources: SkyrimNet devkit docs (CONTENT_ROOTS.md, MIGRATING_TO_BETA25.md) and its dashboard code
/// (PinVersionDropdown: overlay/per-save on top, plugins by priority, base last).</summary>
public static class SnContent
{
    public const string Root = "skse/plugins/skyrimnet/";

    /// <summary>Content roots and the extension each reads (CONTENT_ROOTS.md).</summary>
    public static readonly Dictionary<string, string> Roots = new()
    {
        ["prompts"] = ".prompt", ["triggers"] = ".yaml", ["actions"] = ".yaml", ["knowledge"] = ".sknpack",
        ["entities"] = ".entity.yaml", ["voice_effects"] = ".yaml", ["items"] = ".yaml", ["spells"] = ".yaml",
        ["furniture"] = ".yaml", ["identity"] = ".yaml", ["filters"] = ".yaml", ["translator"] = ".yaml",
        ["dialogue_actions"] = ".yaml", ["settings"] = ".yaml",
    };

    /// <summary>Record roots: the in-file field that must equal the filename stem (null = the path is the identity).</summary>
    public static readonly Dictionary<string, string?> IdentityField = new()
    {
        ["triggers"] = "name", ["actions"] = "name", ["voice_effects"] = "id",
    };

    public static SnState Resolve(VirtualData v)
    {
        var st = new SnState();
        var reg = Registry(v, st);
        // 1. every content file of every layer
        var files = new Dictionary<string, List<(string Layer, string Root, string Path, string Display, Provider P)>>(StringComparer.Ordinal);
        var layerMods = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var layerFiles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var manifests = new Dictionary<string, Provider>(StringComparer.OrdinalIgnoreCase);
        var legacy = new List<SnLegacy>();
        foreach (var (key, provs) in v.Files)
        {
            if (!key.StartsWith(Root) || provs.Count == 0) continue;
            var parts = key[Root.Length..].Split('/');
            string layer;
            int start;
            switch (parts[0])
            {
                case "library" or "external" when parts.Length >= 3:
                    layer = parts[1]; start = 2;
                    if (parts.Length == 3 && parts[2] == "manifest.json") { manifests[parts[0] + ":" + layer] = provs[^1]; continue; }
                    layer = (parts[0] == "external" ? "external:" : "library:") + layer;
                    break;
                case "overlay" when parts.Length >= 2:
                    layer = "overlay"; start = 1; break;
                case "saves":
                    st.SaveFiles++; continue;
                case "prompts":
                case "config" when parts.Length > 2 && parts[1] is "triggers" or "actions":
                    st.LegacyFiles[provs[^1].Layer] = st.LegacyFiles.GetValueOrDefault(provs[^1].Layer) + 1;
                    // a legacy action / trigger is the record its name field names (a migrated copy may carry a new filename)
                    legacy.Add(new SnLegacy(provs[^1].Layer, key[Root.Length..],
                        parts[0] == "prompts" ? key[Root.Length..]
                            : parts[1] + "/" + Stem(ReadField(provs[^1], "name") is { Length: > 0 } nm ? nm : string.Join('/', parts.Skip(2)))));
                    continue;
                default:
                    continue;
            }
            var root = parts.Length > start ? parts[start] : "";
            if (parts.Length <= start + 1) continue;
            // the base layer also resolves its own config\*.yaml (carry tags...); prompts may hold translation tables (.csv)
            var isBase = layer.Equals("library:skyrimnet.base", StringComparison.OrdinalIgnoreCase);
            if (!Roots.TryGetValue(root, out var ext) && !(isBase && root == "config" && (ext = ".yaml") != null)) continue;
            var rel = string.Join('/', parts.Skip(start + 1));
            // extensions are exact and case-sensitive (".yml" / ".YAML" are rejected): check the file's own spelling
            var display = DisplayTail(provs[^1].FullPath, parts.Length - start - 1);
            if (!display.EndsWith(ext, StringComparison.Ordinal) && !(root == "prompts" && display.EndsWith(".csv", StringComparison.Ordinal))) continue;
            var identity = IdentityField.ContainsKey(root) ? Stem(rel) : rel;
            var id = root + "/" + identity;
            if (!files.TryGetValue(id, out var list)) files[id] = list = [];
            list.Add((layer, root, rel, display, provs[^1]));
            (layerMods.TryGetValue(layer, out var ms) ? ms : layerMods[layer] = new(StringComparer.OrdinalIgnoreCase)).Add(provs[^1].Layer);
            layerFiles[layer] = layerFiles.GetValueOrDefault(layer) + 1;
        }

        // 2. layers: base, plugins in registry order (unknown external folders register at the top), overlay
        var layers = new List<SnLayer>();
        foreach (var name in layerFiles.Keys.Concat(manifests.Keys.Select(k => k.StartsWith("external:") ? k : "library:" + k[8..]))
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            if (name == "overlay")
            {
                layers.Add(new SnLayer("overlay", "overlay", true, -1, "your dashboard edits", null, null, Mods(name), layerFiles.GetValueOrDefault(name), null));
                continue;
            }
            var kind = name.StartsWith("external:") ? "external" : "library";
            var id = name[(name.IndexOf(':') + 1)..];
            var m = ReadManifest(manifests.GetValueOrDefault((kind == "external" ? "external:" : "library:") + id));
            if (id.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase))
            {
                st.BaseVersion = m.Version;
                layers.Add(new SnLayer(id, "base", true, 1_000_000, m.Title ?? "SkyrimNet base", m.Version, null, Mods(name), layerFiles.GetValueOrDefault(name), null));
                continue;
            }
            string? problem = null;
            var known = reg.Plugins.TryGetValue(id, out var rp);
            if (kind == "library" && !known) problem = "a library folder SkyrimNet did not install: ignored";
            if (kind == "external" && m.Id == null) problem = "no readable manifest.json: SkyrimNet rejects the folder";
            else if (kind == "external" && !m.Id!.Equals(id, StringComparison.OrdinalIgnoreCase)) problem = $"manifest id '{m.Id}' differs from the folder name: SkyrimNet rejects the folder";
            var idx = reg.Priority.FindIndex(p => p.Equals(id, StringComparison.OrdinalIgnoreCase));
            // a newly found external layer registers at the top of the order (ranked above every listed plugin)
            var lk = kind == "external" ? "external" : rp?.Source is { Length: > 0 } s ? s : "hub";
            layers.Add(new SnLayer(id, lk, problem == null && (rp?.Enabled ?? true), idx >= 0 ? idx : int.MinValue / 2 + layers.Count,
                m.Title, m.Version, m.MinVersion, Mods(name), layerFiles.GetValueOrDefault(name), problem ?? (idx < 0 && kind == "external" ? "new: SkyrimNet registers it at the top of the order on its next start" : null)));
        }
        st.Layers = layers.OrderBy(l => l.Rank).ToList();
        foreach (var id in reg.Priority.Where(p => layers.All(l => !l.Id.Equals(p, StringComparison.OrdinalIgnoreCase))))
            st.Warnings.Add($"registry lists '{id}' but no layer folder exists (mod disabled or removed)");
        // the installed SkyrimNet is its DLL's version: the base content's manifest lags (0.25.3 under the 0.28 DLL)
        if (v.Winner("skse/plugins/skyrimnet.dll") is { } dll)
            try { st.SkyrimNetVersion = SkseDll.Read(ReadBytes(dll))?.PluginVersion; } catch (IOException) { } catch (InvalidDataException) { }
        st.Warnings.AddRange(MinVersionWarnings(st.Layers, st.SkyrimNetVersion ?? st.BaseVersion));
        var rankOf = st.Layers.ToDictionary(l => l.Kind == "overlay" ? "overlay" : (l.Kind == "external" ? "external:" : "library:") + l.Id, l => l, StringComparer.OrdinalIgnoreCase);

        // 3. one entry per identity: winner = a pin (when its plugin provides the path), else the best-ranked enabled layer
        foreach (var (id, list) in files.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var usable = list.Where(x => rankOf.TryGetValue(x.Layer, out var l) && l.Enabled).OrderBy(x => rankOf[x.Layer].Rank).ToList();
            if (usable.Count == 0) continue;
            var root = usable[0].Root;
            var path = usable[0].Path;
            var pinned = false;
            if (reg.Pins.TryGetValue(root + "/" + path, out var pin))
            {
                var pi = usable.FindIndex(x => rankOf[x.Layer].Id.Equals(pin, StringComparison.OrdinalIgnoreCase));
                if (pi > 0) { var p = usable[pi]; usable.RemoveAt(pi); usable.Insert(0, p); pinned = true; }
                else if (pi < 0) st.Warnings.Add($"pin on {root}/{path} names '{pin}', which does not provide it");
            }
            var copies = usable.Select(x => new SnCopy(rankOf[x.Layer].Id, x.P.Layer, x.P.FullPath, x.P.Archive, Hash(x.P))).ToList();
            var activation = reg.Items.GetValueOrDefault(root + "/" + path);
            bool active = activation switch
            {
                "enabled" => true,
                "disabled" => false,
                _ => Roots.GetValueOrDefault(root) == ".yaml" ? OwnEnabled(usable[0].P) : true,
            };
            string? note = null;
            if (IdentityField.TryGetValue(root, out var field) && field != null && ReadField(usable[0].P, field) is { } fv &&
                !Stem(fv).Equals(Stem(path), StringComparison.OrdinalIgnoreCase) && !Slug(fv).Equals(Stem(path), StringComparison.OrdinalIgnoreCase))
                note = $"{field} '{fv}' differs from the filename: SkyrimNet skips the file";
            st.Entries.Add(new SnEntry(root, path, usable[0].Display, copies, active, pinned, note));
        }
        // legacy content with no Beta 25 counterpart is not loaded at all
        var ids = st.Entries.Select(e => e.Root + "/" + (IdentityField.ContainsKey(e.Root) ? Stem(e.Path) : e.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        st.NotLoaded = legacy.Where(l => !ids.Contains(l.WouldBe)).ToList();
        return st;

        List<string> Mods(string layer) => (layerMods.GetValueOrDefault(layer) ?? []).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private sealed record RegPlugin(bool Enabled, string Source);

    private sealed class Registry2
    {
        public Dictionary<string, RegPlugin> Plugins { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Priority { get; } = [];
        public Dictionary<string, string> Pins { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static Registry2 Registry(VirtualData v, SnState st)
    {
        var r = new Registry2();
        if (v.Winner(Root + "content-registry.json") is not { } w) { st.Warnings.Add("no content-registry.json: SkyrimNet has not started with this content yet - default order"); return r; }
        try
        {
            var root = JsonNode.Parse(ExtractContext.ReadText(w))!.AsObject();
            if (root["plugins"] is JsonObject ps)
                foreach (var (id, val) in ps)
                    r.Plugins[id] = new RegPlugin(val?["enabled"]?.GetValue<bool>() ?? true, val?["source"]?.GetValue<string>() ?? "");
            if (root["priority"] is JsonArray pr) r.Priority.AddRange(pr.Select(x => x!.GetValue<string>()));
            // pins: path -> plugin id; items: path -> activation ("enabled" | "disabled"). Shapes from the dashboard's
            // set-pin { path, pluginId } and set-item-activation { path, activation } calls; objects are read too.
            if (root["pins"] is JsonObject pins)
                foreach (var (path, val) in pins)
                    if (Str(val, "pluginId", "plugin") is { } p) r.Pins[Norm(path)] = p;
                    else st.Warnings.Add($"pin on {path}: unrecognised format {val?.ToJsonString()}");
            if (root["items"] is JsonObject items)
                foreach (var (path, val) in items)
                    if (Str(val, "activation") is { } a) r.Items[Norm(path)] = a.ToLowerInvariant();
                    else if (val is JsonValue jb && jb.TryGetValue<bool>(out var b)) r.Items[Norm(path)] = b ? "enabled" : "disabled";
                    else if (val?["enabled"] is JsonValue je && je.TryGetValue<bool>(out var e)) r.Items[Norm(path)] = e ? "enabled" : "disabled";
                    else st.Warnings.Add($"activation override on {path}: unrecognised format {val?.ToJsonString()}");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            st.Warnings.Add($"content-registry.json unreadable: {e.Message}");
        }
        return r;

        static string Norm(string p) => p.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
        static string? Str(JsonNode? n, params string[] keys) =>
            n is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : keys.Select(k => n?[k] is JsonValue x && x.TryGetValue<string>(out var y) ? y : null).FirstOrDefault(x => x != null);
    }

    private sealed record Manifest(string? Id, string? Title, string? Version, string? MinVersion);

    private static Manifest ReadManifest(Provider? p)
    {
        if (p == null) return new(null, null, null, null);
        try
        {
            var o = JsonNode.Parse(ExtractContext.ReadText(p))!.AsObject();
            string? S(string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            return new(S("id"), S("title"), S("version"), S("min_skyrimnet_version"));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException) { return new(null, null, null, null); }
    }

    /// <summary>The filename up to its first dot, lowercased (SkyrimNet's record identity).</summary>
    public static string Stem(string path)
    {
        var name = path.Contains('/') ? path[(path.LastIndexOf('/') + 1)..] : path;
        var dot = name.IndexOf('.');
        return (dot > 0 ? name[..dot] : name).ToLowerInvariant();
    }

    /// <summary>Lowercase, every run outside a-z0-9 one "_" (identity links' name slug; the import assistant's file names).</summary>
    public static string Slug(string s) => System.Text.RegularExpressions.Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');

    private static string DisplayTail(string fullPath, int segments)
    {
        var parts = fullPath.Replace('\\', '/').Split('/');
        return string.Join('/', parts.Skip(Math.Max(0, parts.Length - segments)));
    }

    /// <summary>A warning per enabled plugin whose manifest min_skyrimnet_version is newer than the installed SkyrimNet
    /// (null installed = not known: no warnings).</summary>
    public static IEnumerable<string> MinVersionWarnings(IEnumerable<SnLayer> layers, string? installed)
    {
        if (installed == null) yield break;
        foreach (var l in layers.Where(l => l.Enabled && l.MinVersion != null && l.Kind is not ("base" or "overlay")))
            if (OlderThan(installed, l.MinVersion!))
                yield return $"plugin '{l.Id}' ({string.Join(", ", l.Mods)}) needs SkyrimNet {l.MinVersion} or newer, installed is {installed}: " +
                             "update SkyrimNet, or the plugin's prompts / actions may use what this version lacks";
    }

    /// <summary>a &lt; b, numeric part by part ("0.28.0.0" = "0.28.0"; "0.28.0-rc3" reads as 0.28.0).</summary>
    public static bool OlderThan(string a, string b)
    {
        static List<int> Parts(string s) => System.Text.RegularExpressions.Regex.Match(s.Trim().TrimStart('v', 'V'), @"^\d+(?:\.\d+)*").Value
            .Split('.', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).ToList();
        var (x, y) = (Parts(a), Parts(b));
        if (x.Count == 0 || y.Count == 0) return false;
        for (var i = 0; i < Math.Max(x.Count, y.Count); i++)
        {
            var (p, q) = (i < x.Count ? x[i] : 0, i < y.Count ? y[i] : 0);
            if (p != q) return p < q;
        }
        return false;
    }

    public static byte[] ReadBytes(Provider p)
    {
        if (p.Loose) return File.ReadAllBytes(SnFiles.Openable(p.FullPath));
        if (SnFiles.IsClosed(p.Archive!)) throw new IOException(SnFiles.Closed);
        var bsa = Formats.Bsa.Open(p.FullPath);
        return bsa.Read(bsa.Find(p.Archive!) ?? throw new FileNotFoundException(p.Archive));
    }

    private static string Hash(Provider p)
    {
        try
        {
            // line endings and a BOM do not make two copies different
            var text = ExtractContext.Decode(ReadBytes(p)).Replace("\r\n", "\n").TrimEnd();
            return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FileNotFoundException) { return "unreadable"; }
    }

    /// <summary>A record's own `enabled:` (true when absent).</summary>
    private static bool OwnEnabled(Provider p) => ReadField(p, "enabled") is not { } v || !v.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);

    public static string? ReadField(Provider p, string field)
    {
        try
        {
            var ys = new YamlStream();
            ys.Load(new StringReader(ExtractContext.ReadText(p)));
            return ys.Documents.Count > 0 && ys.Documents[0].RootNode is YamlMappingNode m &&
                   m.Children.FirstOrDefault(c => c.Key is YamlScalarNode k && k.Value == field).Value is YamlScalarNode s ? s.Value : null;
        }
        catch (Exception) { return null; }
    }
}
