using System.IO.Compression;
using System.Text.Json;
using Concord.Core.Bridges;
using Concord.Core.Chronicle;
using Concord.Core.Decide;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.HouseCarl;
using Concord.Core.Map;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Update;

/// <summary>A bridge as it stood: its state and the exact entry points it reached ("Owner.Function(Type, ...) -> Ret").</summary>
public sealed record BridgeState(string Status, string Plugin, List<string> Targets, List<string> Actions);

/// <summary>A Chronicle entry as it stood: its state, its progress quest and that quest's stages.</summary>
public sealed record ChronicleState(string Status, string Plugin, string? Quest, List<int> QuestStages, List<int> Stages);

/// <summary>The accepted state of a run (stage S12): what an update run compares against. Taken with 'concord update
/// accept' once a run is finished (delivered / installed). Re-extraction keeps only a mod's current catalog, so the
/// baseline keeps its own copies of every catalog, every settings sheet and the dependency edges (gzip).</summary>
public sealed class Baseline
{
    public string Taken { get; set; } = "";
    public string ConcordVersion { get; set; } = "";
    public string Profile { get; set; } = "";
    public string? SkyrimNetBuild { get; set; }
    public string? SkyrimNetBase { get; set; }
    public string? HouseCarlServer { get; set; }
    /// <summary>houseCARL tool -> hash of its input schema.</summary>
    public Dictionary<string, string> HouseCarlTools { get; set; } = new();
    public Dictionary<string, Work.ModRecord> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Mod -> the fingerprint its feature map was written for.</summary>
    public Dictionary<string, string> FeatureMaps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>SkyrimNet's own content: path -> content hash.</summary>
    public Dictionary<string, string> BaseFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Paths of SkyrimNet's own content that another layer overrides -> that layer.</summary>
    public Dictionary<string, string> BaseOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, BridgeState> Bridges { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ChronicleState> Chronicle { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Ignored { get; set; } = [];
    /// <summary>Rule file -> hash of its effective text (shipped + this workspace's changes, M9).</summary>
    public Dictionary<string, string> Rules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class Baselines
{
    /// <summary>The baseline's folder. Concord stopped while it saved one: the new one when it was whole (its baseline.json
    /// is written last), otherwise the one before, which is still there under another name.</summary>
    public static string Dir(Workspace ws)
    {
        var dir = Path.Combine(ws.Root, "baseline");
        return Whole(dir) ? dir : Whole(dir + "-new") ? dir + "-new" : Whole(dir + "-previous") ? dir + "-previous" : dir;
    }

    private static bool Whole(string dir) => System.IO.File.Exists(Path.Combine(dir, "baseline.json"));
    private static string File(Workspace ws) => Path.Combine(Dir(ws), "baseline.json");

    /// <summary>What a stop while saving a baseline left, in plain words; null when nothing. The next save clears it up.</summary>
    public static string? HalfDone(Workspace ws)
    {
        var dir = Path.Combine(ws.Root, "baseline");
        var left = Directory.Exists(dir + "-new") && !Whole(dir + "-new") ? dir + "-new" : Directory.Exists(dir) && !Whole(dir) ? dir : null;
        if (left == null || (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(left)).TotalMinutes < 10) return null;   // one may be saving now
        return "Concord was stopped while it saved a new baseline (the state updates are compared with). " +
            (Whole(Dir(ws)) ? "The one from before is still in use" : "There is no whole one now");
    }

    public static Baseline? Load(Workspace ws) => Json.Read<Baseline>(File(ws));

    /// <summary>The current state, as a baseline would record it.</summary>
    public static Baseline Take(Workspace ws, MapContext ctx, SnLog? log, HouseCarlClient? hc)
    {
        var st = SnContent.Resolve(ctx.Data);
        var b = new Baseline
        {
            Taken = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ConcordVersion = BridgePackage.Generator,
            Profile = ws.Config.Profile,
            SkyrimNetBuild = log?.Build,
            SkyrimNetBase = st.BaseVersion,
            HouseCarlServer = hc?.ServerInfo,
            HouseCarlTools = hc?.ToolSchemas() ?? new(),
            Mods = new Dictionary<string, Work.ModRecord>(ctx.Inventory.ModsByName, StringComparer.OrdinalIgnoreCase),
            Ignored = ws.IgnoredMods(),
        };
        foreach (var f in RuleOverlay.Files)
        {
            var text = f == "general" ? RuleOverlay.General(ws).Text : RuleOverlay.Yaml(f, ws).Text;
            b.Rules[f] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
        }
        foreach (var mod in ctx.Inventory.ModsByName.Keys)
        {
            var dir = Path.Combine(ws.CatalogDir, mod);
            if (!Directory.Exists(dir)) continue;
            var map = Directory.GetFiles(dir, "*.features.json").Select(f => (f, t: System.IO.File.GetLastWriteTimeUtc(f))).OrderByDescending(x => x.t).FirstOrDefault().f;
            if (map != null) b.FeatureMaps[mod] = Path.GetFileName(map).Split('.')[0];
        }
        foreach (var e in st.Entries)
        {
            var baseCopy = e.Copies.FirstOrDefault(c => c.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase));
            if (baseCopy == null) continue;
            b.BaseFiles[$"{e.Root}/{e.Path}"] = baseCopy.Hash;
            if (!e.Winner.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase)) b.BaseOverrides[$"{e.Root}/{e.Path}"] = e.Winner.Layer;
        }
        foreach (var r in BridgePackage.Check(ws, ctx, log, null, selectedOnly: true, st))
            b.Bridges[r.Spec.Id] = new BridgeState(r.Status, r.Spec.Plugin,
                r.Targets.Values.Select(Signature).Distinct().OrderBy(x => x).ToList(), r.Spec.Actions.Select(a => a.Name).ToList());
        var quests = ctx.Quests.Where(q => q.EditorId != null).GroupBy(q => q.EditorId!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var r in ChroniclePackage.Check(ws, ctx, log, null, selectedOnly: true, st))
            b.Chronicle[r.Spec.Type] = new ChronicleState(r.Status, r.Spec.Plugin, r.Spec.Progress.Quest,
                r.Spec.Progress.Quest != null && quests.TryGetValue(r.Spec.Progress.Quest, out var q) ? q.Stages : [], r.Spec.Stages.Select(s => s.Value).ToList());
        return b;
    }

    public static string Signature(BridgeTarget t) =>
        $"{t.Owner}.{t.Function.Name}({string.Join(", ", t.Function.Params.Select(p => p.Type))}) -> {t.Function.Returns}";

    /// <summary>Stores b as the new baseline with copies of every current catalog, sheet and the edges; the previous
    /// baseline is kept as baseline-previous.</summary>
    public static void Save(Workspace ws, Baseline b, MapContext ctx) =>
        Save(ws, b, ctx.Inventory.ModsByName.Select(m => (m.Key, m.Value.EffectiveFingerprint)));

    internal static void Save(Workspace ws, Baseline b, IEnumerable<(string Mod, string Fingerprint)> mods)
    {
        var place = Path.Combine(ws.Root, "baseline");
        var prev = place + "-previous";
        var dir = place + "-new";
        // a save stopped before its last steps: a whole one goes to its place first, a half one goes
        if (!Whole(place))
        {
            if (Directory.Exists(place) && (Whole(dir) || Whole(prev))) Directory.Delete(place, true);
            if (Whole(dir)) Util.SafeMove.Folder(dir, place);
            else if (Whole(prev)) Util.SafeMove.Folder(prev, place);
        }
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        // made whole beside the one in use, then put in its place
        Directory.CreateDirectory(Path.Combine(dir, "catalog"));
        Directory.CreateDirectory(Path.Combine(dir, "sheets"));
        foreach (var (mod, fingerprint) in mods)
        {
            var cat = Path.Combine(ws.CatalogDir, mod, fingerprint + ".json");
            if (System.IO.File.Exists(cat)) Gzip(cat, Path.Combine(dir, "catalog", SafeName(mod) + ".json.gz"));
        }
        var sheets = Path.Combine(ws.StateDir, "sheets");
        if (Directory.Exists(sheets))
            foreach (var f in Directory.GetFiles(sheets, "*.json")) Gzip(f, Path.Combine(dir, "sheets", Path.GetFileName(f) + ".gz"));
        var edges = Path.Combine(ws.StateDir, "edges.jsonl");
        if (System.IO.File.Exists(edges)) Gzip(edges, Path.Combine(dir, "edges.jsonl.gz"));
        Json.Write(Path.Combine(dir, "baseline.json"), b);
        if (Directory.Exists(place))
        {
            if (Directory.Exists(prev)) Directory.Delete(prev, true);
            Util.SafeMove.Folder(place, prev);
        }
        Util.SafeMove.Folder(dir, place);
    }

    public static ModCatalog? Catalog(Workspace ws, string mod) => ReadGz<ModCatalog>(Path.Combine(Dir(ws), "catalog", SafeName(mod) + ".json.gz"))?.Covered();

    /// <summary>Every baseline sheet by mod.</summary>
    public static Dictionary<string, SheetFile> Sheets(Workspace ws)
    {
        var d = new Dictionary<string, SheetFile>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(Dir(ws), "sheets");
        if (!Directory.Exists(dir)) return d;
        foreach (var f in Directory.GetFiles(dir, "*.json.gz"))
            if (ReadGz<SheetFile>(f) is { } s) d[s.Mod] = Decide.Sheets.Covered(s);
        return d;
    }

    public static List<DepEdge> Edges(Workspace ws)
    {
        var f = Path.Combine(Dir(ws), "edges.jsonl.gz");
        if (!System.IO.File.Exists(f)) return [];
        using var gz = new GZipStream(System.IO.File.OpenRead(f), CompressionMode.Decompress);
        using var rd = new StreamReader(gz);
        var list = new List<DepEdge>();
        while (rd.ReadLine() is { } line)
            if (line.Length > 0 && JsonSerializer.Deserialize<DepEdge>(line, Json.Options) is { } e) list.Add(e);
        return list;
    }

    /// <summary>The file name a mod's copy is stored under (MO2 names may hold characters a file name cannot). A name so long that
    /// the file beside it while it is written would not fit is cut, with a mark of the whole name behind it.</summary>
    public static string SafeName(string mod)
    {
        var s = string.Concat(mod.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (s.Length <= 190) return s;
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(mod.ToLowerInvariant()));
        return s[..(char.IsHighSurrogate(s[149]) ? 149 : 150)] + "~" + Convert.ToHexString(hash, 0, 5).ToLowerInvariant();
    }

    private static void Gzip(string from, string to)
    {
        using var src = System.IO.File.OpenRead(from);
        Concord.Core.Util.AtomicFile.Write(to, dst =>
        {
            using var gz = new GZipStream(dst, CompressionLevel.Optimal, leaveOpen: true);
            src.CopyTo(gz);
        });
    }

    private static T? ReadGz<T>(string file) where T : class
    {
        if (!System.IO.File.Exists(file)) return null;
        using var gz = new GZipStream(System.IO.File.OpenRead(file), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(gz, Json.Options);
    }
}
