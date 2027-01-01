using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One face file of an NPC (its head mesh or its skin tint): the Data path, the mod that wins it now (null = no
/// mod has it), whether that copy is loose or inside an archive, and every mod that ships it, lowest first.</summary>
public sealed record FaceFile(string Path, string? WinnerMod, bool Loose, string? Archive, List<string> Mods)
{
    /// <summary>houseCARL's spelling of a winner: "Mod (loose)", "X.bsa (BSA) in Mod", or "none".</summary>
    public string Words => WinnerMod == null ? "none"
        : Loose ? $"{DarkFace.ModWords(WinnerMod)} (loose)" : $"{System.IO.Path.GetFileName(Archive)} (BSA) in {DarkFace.ModWords(WinnerMod)}";
}

/// <summary>One file the override mod would hold: its Data path (game spelling), the mod it comes from, and where the
/// bytes are (a loose file, or an entry of an archive).</summary>
public sealed record FaceCopy(string Rel, string FromMod, bool Loose, string Source, string? Entry);

/// <summary>One NPC's face as Concord sees it. Kind = houseCARL's facegen class (split_bake, stale_bake, bake_absent,
/// mesh_absent, tint_absent, foreign_index; advisory: family_split, inert, never_baked), or, for an NPC houseCARL listed
/// nothing for, what Concord's own look found (Live = true: "one_source", "split_bake", "bake_absent", ...; Concord
/// cannot see a stale bake). RecordWinner / RecordWinnerMod: the plugin that wins the NPC_ record and the mod that ships
/// that plugin. WinnerMismatch: the record winner's own mod ships face files that lose to another mod's. Changed: the
/// files' winners moved since hccheck ran. FixKind: override (the Concord override mod can do it: Copy), check (the head that
/// wins fits the record, nothing to copy: look in the game), reorder (a head that fits loses: MO2's order), forward-or-rebake,
/// rebake, reinstall, plugin-missing, none.</summary>
public sealed record DarkFaceCase(string FormId, string? EditorId, string Master, string Kind, bool Advisory, bool Live,
    string? RecordWinner, string? RecordWinnerMod, FaceFile Mesh, FaceFile Tint, bool WinnerMismatch, bool Changed,
    string Diagnosis, string Fix, string FixKind, string? HouseCarlFix, string? Detail, List<FaceCopy>? Copy, string? CopyFrom)
{
    public string Name => EditorId is { Length: > 0 } e ? $"{e} [{FormId}]" : FormId;
}

/// <summary>Every face case of the last hccheck, worked out against the list as it is now. Source = where the rows came
/// from (the facegen store, a sweep file, or state\hccheck.json, which keeps only ten findings per plugin: Complete false).</summary>
public sealed record DarkFaceReport(string Taken, string Source, bool Complete, List<DarkFaceCase> Cases, List<string> Notes)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public List<DarkFaceCase> Open => Cases.Where(c => !c.Advisory && c.Kind != "one_source").ToList();

    /// <summary>The open cases the override mod can fix by a copy: what the health plan counts.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Fixable => Open.Count(c => c.Copy != null);
}

/// <summary>One file of an override plan. Action: add (new), replace (Concord's own earlier copy, backed up first), same
/// (already in place, nothing to do), blocked (a file there Concord did not write: left alone, the NPC not fixed).</summary>
public sealed record FacePlanItem(string FormId, string? EditorId, string Rel, string FromMod, bool Loose, string Source,
    string? Entry, string Action);

/// <summary>What 'darkface apply' would do: the override mod folder, whether it exists / is enabled in the profile, the
/// files, the NPCs no copy can fix (with their fix in words), and Key: a hash over the items, so apply runs only the
/// plan the user saw. Left: of the NPCs whose two files do not belong together, the ones Concord copies nothing for.</summary>
public sealed record FacePlan(string ModName, string ModDir, bool ModExists, bool ModEnabled, List<FacePlanItem> Items,
    List<string> NotByCopy, string Key, List<FaceLeft>? Left = null)
{
    public int ToWrite => Items.Count(i => i.Action is "add" or "replace");
}

/// <summary>An NPC whose head and skin tint do not belong together and that no copy can fix: what to do instead, in words.</summary>
public sealed record FaceLeft(string FormId, string? EditorId, string Say);

/// <summary>One file an apply wrote: where, its hash, and the backup of the earlier Concord copy it replaced (null = new).</summary>
public sealed record FaceWritten(string Rel, string Hash, string? Backup, string FromMod);

/// <summary>One apply, kept for undo: the override folder, whether apply made the folder (and its meta.ini), the files.</summary>
public sealed record FaceJournal(string Stamp, string ModDir, bool CreatedDir, bool CreatedMeta, List<FaceWritten> Files, bool Undone = false);

/// <summary>Dark faces (ROADMAP 2.7): which NPC, which plugin wins its record and which mod wins its two baked face files
/// (FaceGeom head .nif, FaceTint .dds), the known fix in plain words, and for the cases a copy fixes a plan for a
/// dedicated override mod ("Concord - FaceGen Fixes"). Reads the facegen rows hccheck stored and the virtual Data
/// folder as it is now; never edits another mod's files (it only reads them) and writes only on apply, only inside the
/// override folder, every write journalled with its backup for undo.</summary>
public static partial class DarkFace
{
    public const string DefaultModName = "Concord - FaceGen Fixes";
    public const string MeshDir = "meshes/actors/character/facegendata/facegeom/";
    public const string TintDir = "textures/actors/character/facegendata/facetint/";

    /// <summary>The kinds houseCARL calls benign (HcFinding.FaceAdvisory).</summary>
    public static bool IsAdvisory(string kind) => kind is TexturePass or OtherHair || HcFinding.FaceAdvisory.Contains(kind);

    /// <summary>Concord's own kind for a split_bake row that is no dark face: past the mods that ship only skin
    /// files, for many NPCs (a texture optimiser's output, an upscale), both halves are one mod's.</summary>
    public const string TexturePass = "texture_pass";

    /// <summary>Concord's own kind for a split_bake row that is no dark face either: the head that wins has the parts the
    /// record asks for and, point for point, the face of the head the skin tint was made with. Only its hair (or beard, eyes) is
    /// another mesh, so it is a hair mod's head and meant to win.</summary>
    public const string OtherHair = "other_hair";

    /// <summary>From how many skin files on a mod without one head mesh counts as a texture mod. Below it, it is as likely a
    /// face mod with half its files missing, which is a real dark face.</summary>
    public const int TexturePassFiles = 10;

    /// <summary>The layers that ship skin files for many NPCs and not one head: they work on the skin files of other mods. A
    /// mod with heads and no skin file is not one: a new head without its skin file is a dark face. The game's own folder
    /// and the overwrite folder are no such mod.</summary>
    private static HashSet<string> TextureMods(VirtualData v, string overrideMod)
    {
        var heads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, providers) in v.Files)
        {
            if (rel.StartsWith(MeshDir, StringComparison.Ordinal)) foreach (var p in providers) heads.Add(p.Layer);
            else if (rel.StartsWith(TintDir, StringComparison.Ordinal))
                foreach (var l in providers.Select(p => p.Layer).Distinct(StringComparer.OrdinalIgnoreCase)) skins[l] = skins.GetValueOrDefault(l) + 1;
        }
        var mods = skins.Where(x => x.Value >= TexturePassFiles && !heads.Contains(x.Key)).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        mods.ExceptWith([VirtualData.GameLayer, VirtualData.OverwriteLayer, overrideMod]);
        return mods;
    }

    /// <summary>Whether a split comes only from texture mods: without them one mod wins both files, or the skin file has no
    /// other copy at all (it was made from a file that is gone from the list, so nothing contradicts it).</summary>
    private static bool OnlyPassOver(FaceFile mesh, FaceFile tint, HashSet<string> textureMods)
    {
        if (!(tint.WinnerMod is { } t && textureMods.Contains(t))) return false;
        var skin = tint.Mods.LastOrDefault(x => !textureMods.Contains(x));
        return skin == null || skin.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase);
    }

    public static string Dir(Work.Workspace ws) => Path.Combine(ws.StateDir, "darkface");
    public static string PlanFile(Work.Workspace ws) => Path.Combine(Dir(ws), "plan.json");

    /// <summary>"01328D:Skyrim.esm" -> ("Skyrim.esm", "0001328D"): the face files are named by the local id with a 00 load
    /// slot, ESL or not. Null for a form id of another shape.</summary>
    public static (string Master, string File)? Split(string formId)
    {
        var colon = formId.IndexOf(':');
        if (colon <= 0 || colon == formId.Length - 1) return null;
        if (!uint.TryParse(formId.AsSpan(0, colon), System.Globalization.NumberStyles.HexNumber, null, out var id)) return null;
        return (formId[(colon + 1)..], $"{id & 0xFFFFFF:X8}");
    }

    /// <summary>The two face files of an NPC, in the game's spelling (backslashes).</summary>
    public static (string Mesh, string Tint) FacePaths(string master, string file) =>
        ($@"meshes\actors\character\FaceGenData\FaceGeom\{master}\{file}.nif", $@"textures\actors\character\FaceGenData\FaceTint\{master}\{file}.dds");

    public static string ModWords(string? mod) => mod switch
    {
        null => "no mod",
        VirtualData.GameLayer => "the game's Data folder",
        VirtualData.OverwriteLayer => "MO2's overwrite folder",
        _ => mod,
    };

    /// <summary>The facegen rows hccheck left, best source first: the facegen store (every row of the last sweep), a sweep
    /// file of the cache, else state\hccheck.json (ten findings per plugin). Null = hccheck has not run with faces.</summary>
    public static (List<HcFinding> Rows, string Source, string Taken, bool Complete)? LoadRows(Work.Workspace ws)
    {
        var dir = Path.Combine(ws.CacheDir, "housecarl");
        var store = Path.Combine(dir, "hc_check_store_facegen.json");
        if (File.Exists(store) && Json.Read<HcCheck.FaceStore>(store) is { } s)
            return (HcCheck.Parse(s.Rows).Findings.Where(f => f.Family == "facegen").ToList(), store,
                File.GetLastWriteTime(store).ToString("s"), true);
        if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "hc_check_*facegen*.jsonl").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() is { } sweep)
            return (HcCheck.Parse(File.ReadLines(sweep)).Findings.Where(f => f.Family == "facegen").ToList(), sweep,
                File.GetLastWriteTime(sweep).ToString("s"), !LeftOut(File.ReadLines(sweep)));
        var report = HcCheck.FileFor(ws);
        if (File.Exists(report) && Json.Read<HcCheckReport>(report) is { Faces: true } r)
            return (r.Rows.SelectMany(x => x.Findings).Where(f => f.Family == "facegen").ToList(), report, r.Taken, false);
        return null;
    }

    /// <summary>The check's file says that houseCARL gave no answer for some of the faces (HcCheck.Skipped).</summary>
    internal static bool LeftOut(IEnumerable<string> sweep) =>
        sweep.Any(l => l.Contains(HcCheck.AskAgain, StringComparison.Ordinal) && System.Text.Json.Nodes.JsonNode.Parse(l)?["asked"]?.ToString().Contains("facegen") == true);

    /// <summary>Every facegen row worked out against the list now (Case). layerOrder: the layers lowest first (null = the
    /// order VirtualData met them); loadOrder: the active plugins in order (for spelling and whether a master loads).</summary>
    public static DarkFaceReport Analyze(IEnumerable<HcFinding> rows, VirtualData v, IReadOnlyList<string> loadOrder,
        string source = "", string taken = "", bool complete = true, string overrideMod = DefaultModName, IReadOnlyList<string>? layerOrder = null)
    {
        var rank = Ranks(v, layerOrder);
        var textureMods = TextureMods(v, overrideMod);
        var heads = new FaceHeads(v, loadOrder);
        var plugins = loadOrder.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var cases = rows.Where(f => f.Family == "facegen" && f.FormId != null)
            .GroupBy(f => f.FormId!, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .Select(f => Case(f, v, plugins, rank, overrideMod, textureMods, heads)).OfType<DarkFaceCase>().ToList();
        var notes = new List<string>();
        if (!complete && source.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
            notes.Add("houseCARL did not check every face in the last check: the page Plugin check says which plugins are missing here");
        else if (!complete) notes.Add("state\\hccheck.json keeps ten findings per plugin: run 'concord hccheck' so the face check's whole list is kept");
        var changed = cases.Count(c => c.Changed);
        if (changed > 0) notes.Add($"{changed} face(s) have other winning files than when hccheck ran: run 'concord hccheck' again to confirm them");
        // the worst first: what makes a dark face, then the advisory ones; by NPC within a kind
        var order = new[] { "split_bake", "stale_bake", "bake_absent", "mesh_absent", "tint_absent", "foreign_index" };
        cases = cases.OrderBy(c => c.Advisory ? 1 : 0).ThenBy(c => Array.IndexOf(order, c.Kind) is var i && i < 0 ? order.Length : i)
            .ThenBy(c => c.EditorId ?? c.FormId, StringComparer.OrdinalIgnoreCase).ToList();
        return new DarkFaceReport(taken, source, complete, cases, notes);
    }

    private static Dictionary<string, int> Ranks(VirtualData v, IReadOnlyList<string>? layerOrder)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in layerOrder ?? v.LayerDirs.Keys.ToList()) rank.TryAdd(l, rank.Count);
        return rank;
    }

    /// <summary>The winner and the shipping mods of one Data path (the providers, lowest first; the last wins).</summary>
    private static FaceFile Resolve(VirtualData v, string rel)
    {
        var list = v.Files.GetValueOrDefault(Paths.Norm(rel)) ?? [];
        var w = list.Count > 0 ? list[^1] : null;
        return new FaceFile(rel, w?.Layer, w?.Loose ?? false, w is { Loose: false } ? w.FullPath : null,
            list.Select(p => p.Layer).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>A layer's own copy of a path: its loose file, else its archived one (loose beats archived within a mod too).</summary>
    private static Provider? Own(VirtualData v, string rel, string layer) =>
        (v.Files.GetValueOrDefault(Paths.Norm(rel)) ?? []).LastOrDefault(p => p.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase));

    private static FaceCopy Copy(string rel, Provider p) => new(rel, p.Layer, p.Loose, p.FullPath, p.Archive);

    /// <summary>Which mod's head goes with the record that wins. Pair: the mod whose two files to copy (null = none).
    /// Loses: no pair, but this mod's head fits and another mod's wins. Shown: the head that wins now fits.</summary>
    private sealed record HeadChoice(HeadNeed Need, string? Pair, string? Loses, bool Shown);

    /// <summary>The mods whose head holds the parts the winning record asks for: the record winner's own mod first (when it
    /// ships that head and no tint, no other mod's pair is taken instead), then a mod of the same product, then the highest
    /// priority. The override mod itself never is one. anyPair false: only the record winner's own pair.</summary>
    private static HeadChoice Choose(FaceHeads heads, string formId, VirtualData v, FaceFile mesh, FaceFile tint, string? recordMod, bool anyPair,
        Dictionary<string, int> rank, string overrideMod)
    {
        var need = heads.Need(formId);
        bool Fits(string l) => Own(v, mesh.Path, l) is { } p && need.Fits(heads.Shapes(Copy(mesh.Path, p)));
        bool Is(string? a, string? b) => a != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
        // "Crowded Streets - HPH Faces" and "Crowded Streets": one product
        static string Product(string l) => l.Split(" - ")[0].Trim();
        var fit = mesh.Mods.Where(l => !Is(l, overrideMod) && Fits(l)).OrderByDescending(l => Is(l, recordMod))
            .ThenByDescending(l => recordMod != null && Is(Product(l), Product(recordMod))).ThenByDescending(l => rank.GetValueOrDefault(l, -1)).ToList();
        var own = fit.FirstOrDefault(l => Is(l, recordMod));
        var pair = (own != null ? [own] : anyPair ? fit : []).FirstOrDefault(l => Own(v, tint.Path, l) != null);
        var shown = mesh.WinnerMod is { } w && Fits(w);
        return new HeadChoice(need, pair, pair == null && (own ?? (shown ? null : fit.FirstOrDefault())) is { } best && !Is(best, mesh.WinnerMod) ? best : null, shown);
    }

    private static DarkFaceCase? Case(HcFinding f, VirtualData v, Dictionary<string, string> plugins, Dictionary<string, int> rank, string overrideMod, HashSet<string> textureMods, FaceHeads heads)
    {
        if (Split(f.FormId!) is not { } split) return null;
        var (masterRaw, file) = split;
        var master = plugins.GetValueOrDefault(masterRaw) ?? masterRaw;
        var (meshRel, tintRel) = FacePaths(master, file);
        var mesh = Resolve(v, meshRel);
        var tint = Resolve(v, tintRel);
        var winner = f.RecordWinner is { } rw ? plugins.GetValueOrDefault(rw) ?? rw : null;
        var winnerMod = winner != null ? v.Winner(winner)?.Layer : null;
        // what houseCARL saw against now: its winners in its own spelling, ours the same way
        var changed = f.MeshWinner != null && !Same(f.MeshWinner, mesh.Words) || f.TintWinner != null && !Same(f.TintWinner, tint.Words) ||
                      f.MeshWinner == null && mesh.WinnerMod != null && f.Class != "foreign_index" || f.TintWinner == null && tint.WinnerMod != null && f.Class != "foreign_index";
        var kind = f.Class == "split_bake" && OnlyPassOver(mesh, tint, textureMods) ? TexturePass : f.Class;
        if (kind == "split_bake" && tint.Mods.LastOrDefault(l => !textureMods.Contains(l)) is { } skin && !skin.Equals(overrideMod, StringComparison.OrdinalIgnoreCase) &&
            heads.Need(f.FormId!) is var need && SameFace(heads, need, v, mesh, skin)) kind = OtherHair;
        return Build(f.FormId!, f.EditorId, master, kind, false, winner, winnerMod, mesh, tint, changed, f.Fix, f.Detail,
            plugins.ContainsKey(masterRaw), v, rank, overrideMod, heads);
    }

    /// <summary>Whether the head that wins fits the record and has the face of that mod's own head.</summary>
    private static bool SameFace(FaceHeads heads, HeadNeed need, VirtualData v, FaceFile mesh, string mod) =>
        mesh.WinnerMod is { } w && Own(v, mesh.Path, w) is { } shown && Own(v, mesh.Path, mod) is { } own &&
        need.Fits(heads.Shapes(Copy(mesh.Path, shown))) && heads.SameFace(need, Copy(mesh.Path, shown), Copy(mesh.Path, own));

    /// <summary>The plugin a stale bake was made for, out of houseCARL's line; null when the line does not name it.</summary>
    private static string? BakePlugin(string? detail) =>
        System.Text.RegularExpressions.Regex.Match(detail ?? "", @"the bake's own plugin (.+?\.es[pml]) on ", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Groups[1].Value : null;

    private static bool Same(string houseCarl, string ours) => houseCarl.Equals(ours, StringComparison.OrdinalIgnoreCase) ||
        // houseCARL names the game's folder "Data"
        houseCarl.Replace("in Data", "in the game's Data folder", StringComparison.OrdinalIgnoreCase).Equals(ours, StringComparison.OrdinalIgnoreCase) ||
        houseCarl.Replace("Data (loose)", "the game's Data folder (loose)", StringComparison.OrdinalIgnoreCase).Equals(ours, StringComparison.OrdinalIgnoreCase);

    /// <summary>The case in words: the diagnosis, the fix, and the copy that fixes it when one does.</summary>
    private static DarkFaceCase Build(string formId, string? editorId, string master, string kind, bool live, string? winner, string? winnerMod,
        FaceFile mesh, FaceFile tint, bool changed, string? hcFix, string? detail, bool masterLoads, VirtualData v, Dictionary<string, int> rank, string overrideMod, FaceHeads heads)
    {
        var who = editorId is { Length: > 0 } e ? $"{e} ({formId})" : formId;
        var rw = winner ?? "?";
        var rwMod = ModWords(winnerMod);
        // the override mod wins both files: an apply already made one pair of them (hccheck, run again, confirms it)
        var overridden = overrideMod.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase) && overrideMod.Equals(tint.WinnerMod, StringComparison.OrdinalIgnoreCase);
        var mismatch = !overridden && winnerMod != null && (mesh.Mods.Contains(winnerMod, StringComparer.OrdinalIgnoreCase) || tint.Mods.Contains(winnerMod, StringComparer.OrdinalIgnoreCase)) &&
                       (!winnerMod.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase) || !winnerMod.Equals(tint.WinnerMod, StringComparison.OrdinalIgnoreCase));
        var head = $"{rw} wins {who}'s record ({(winnerMod != null ? "from " + rwMod : "its mod not found")}); head mesh: {mesh.Words}; skin tint: {tint.Words}.";
        var mismatchWords = mismatch ? $" The plugin that wins the record ships its own face files in {rwMod}, but they lose to {ModWords(LoserTo(winnerMod!, mesh, tint))}." : "";
        string diagnosis, fix, fixKind;
        List<FaceCopy>? copy = null;
        string? copyFrom = null;
        string ByCopy(string from, string why)
        {
            copyFrom = from;
            copy = [Copy(mesh.Path, Own(v, mesh.Path, from)!), Copy(tint.Path, Own(v, tint.Path, from)!)];
            return $"{why} Copy {ModWords(from)}'s head mesh and tint together into the Concord override mod ('concord darkface plan', " +
                   $"then 'concord darkface apply', then enable '{overrideMod}' in MO2){Reorder(v, from, mesh, tint)}.";
        }
        // no head to copy: what to do instead, and the fix kind
        (string, string) NoCopy(HeadChoice h, string rebake, string rebakeKind) =>
            h.Need.Parts == null
                ? ($"Concord copies nothing, because it cannot tell which head belongs to {who}: {h.Need.Why}. If the face is dark in the game: {rebake}", rebakeKind)
            : overrideMod.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase) && !h.Shown
                ? ($"The head Concord copied earlier does not fit the record in {rw}. Take it back with 'concord darkface undo'. That takes back the newest fix with all its faces: if {who} is not among them, run it again.", rebakeKind)
            : h.Loses is { } l
                ? ($"Concord copies nothing: the head that fits the record in {rw} is in {ModWords(l)}, but {ModWords(mesh.WinnerMod)} wins over it, and {ModWords(l)} has no skin tint to go with it. " +
                   (mesh.WinnerMod == VirtualData.OverwriteLayer ? $"In MO2, take {mesh.Path} out of Overwrite: what lies there always wins."
                       // the game's own folder is no row in MO2's list
                       : l != VirtualData.GameLayer && Own(v, mesh.Path, l) is { Loose: true } ? $"In MO2, move {ModWords(l)} below {ModWords(mesh.WinnerMod)} in the left list."
                       : $"In MO2, hide {mesh.Path} in {ModWords(mesh.WinnerMod)}."), "reorder")
            : h.Shown
                ? ($"Concord copies nothing: the head that shows now already fits the record in {rw}. Look at {who} in the game. If the face is fine, there is nothing to do. If it is dark: {rebake}", "check")
            : ($"Concord copies nothing: no mod has a head that fits the record in {rw}. If the face is dark in the game: {rebake}", rebakeKind);
        switch (kind)
        {
            case "split_bake":
            {
                diagnosis = $"{head} The head mesh and the skin tint come from different mods, so the face colour does not fit the head: a dark or mismatched face.{mismatchWords}";
                var h = Choose(heads, formId, v, mesh, tint, winnerMod, true, rank, overrideMod);
                var from = h.Pair;
                (fix, fixKind) = from != null && !from.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase) && SameFace(heads, h.Need, v, mesh, from)
                    // only the skin is another face's: a copy of the pair would take the hair away with it
                    ? ($"Concord copies nothing: the head from {ModWords(mesh.WinnerMod)} has the same face as the one from {ModWords(from)}, and a copy would take its hair away. " +
                       $"Only the skin tint is wrong, it should be the one from {ModWords(from)}. " +
                       (Own(v, tint.Path, from) is { Loose: true } && from != VirtualData.GameLayer &&
                        rank.GetValueOrDefault(tint.WinnerMod ?? "", int.MaxValue) < rank.GetValueOrDefault(mesh.WinnerMod ?? "", -1)
                           ? $"In MO2, move {ModWords(from)} below {ModWords(tint.WinnerMod)} in the left list, but keep it above {ModWords(mesh.WinnerMod)}."
                           : TintBack(v, tint, from)), "reorder")
                    : from != null
                    ? (ByCopy(from, from.Equals(winnerMod, StringComparison.OrdinalIgnoreCase)
                        ? $"Use the record winner's own pair from {ModWords(from)}." : $"Use one source for both files: {ModWords(from)} ships both, and its head fits the record."), "override")
                    : NoCopy(h, $"re-bake it for {rw} in the Creation Kit (select the NPC, Ctrl+F4) and keep the head mesh and tint of that bake together in one mod.", "rebake");
                break;
            }
            case "stale_bake":
            {
                var said = (detail != null ? $" ({detail})" : "") + mismatchWords;
                diagnosis = $"{head} The face files were baked for another version of the NPC than the record that wins, so head and face no longer fit.{said}";
                var h = Choose(heads, formId, v, mesh, tint, winnerMod, false, rank, overrideMod);
                var from = h.Pair;
                (fix, fixKind) = from != null && !(from.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase) && from.Equals(tint.WinnerMod, StringComparison.OrdinalIgnoreCase))
                    ? (ByCopy(from, $"{rw}'s own mod {ModWords(from)} ships a bake made for its record."), "override")
                    : ($"Make the record and the bake agree: forward the face (race, head parts, face morphs and parts, tint layers, weight) from the plugin the bake was made for into a patch that loads after {rw} " +
                       $"(houseCARL can forward records), or re-bake {who}'s face for {rw} in the Creation Kit (Ctrl+F4) and put both files in a mod that wins them.", "forward-or-rebake");
                // the head that shows fits the record: is the face of the plugin it was baked for the winner's too?
                if (copy == null && !changed && h is { Shown: true, Loses: null } && h.Need.Winner is { } nw && nw.Equals(winner, StringComparison.OrdinalIgnoreCase) &&
                    BakePlugin(detail) is { } bp && heads.Differs(formId, bp, nw) is { } differs)
                {
                    // a head with the winner's parts and not that plugin's was never baked for it: its face would spoil the head
                    if (heads.NeedIn(formId, bp) is { Parts: not null } old && !old.Fits(heads.Shapes(Copy(mesh.Path, Own(v, mesh.Path, mesh.WinnerMod!)!))))
                    {
                        diagnosis = $"{head} houseCARL takes the face files for a bake of {bp}, but the head mesh has the head parts {rw} asks for, not the ones {bp} asks for.{said}";
                        (fix, fixKind) = NoCopy(h, $"re-bake it for {rw} in the Creation Kit (select the NPC, Ctrl+F4) and put both files in a mod that wins them.", "forward-or-rebake");
                    }
                    else if (differs.Count > 0)
                        diagnosis = $"{head} The head mesh has the head parts {rw} asks for, but the face files were baked for {bp}, with other values than {rw} has: " +
                                    $"{string.Join(", ", differs)}. The face can look different from what {rw} wants.{said}";
                    else
                    {
                        diagnosis = $"{head} The face files were baked for {bp}. Its record and the one in {rw} give the same face, only written differently.{said}";
                        (fix, fixKind) = NoCopy(h, $"re-bake it for {rw} in the Creation Kit (select the NPC, Ctrl+F4) and put both files in a mod that wins them.", "forward-or-rebake");
                    }
                }
                break;
            }
            case "bake_absent" when heads.Need(formId) is { Taken: true } or { Parts.Count: 0, Either.Count: 0 }:
                diagnosis = $"{head} No mod has this NPC's face files, and none are needed: " +
                            (heads.Need(formId).Taken ? "the NPC takes its face from another NPC, its template." : "its race has no head parts, so there is no face to bake (a creature).");
                (fix, fixKind) = ("Nothing to do.", "none");
                break;
            case "bake_absent":
                diagnosis = $"{head} No mod has this NPC's face files ({mesh.Path} / {tint.Path}), so the game draws a dark or grey face.";
                (fix, fixKind) = ($"Install the face files (FaceGen) of the mod that adds or changes this NPC ({rw}{(winnerMod != null ? " in " + rwMod : "")}) if it has a separate download, " +
                                  $"or re-bake {who}'s face for {rw} in the Creation Kit (select the NPC, Ctrl+F4) and put both files in a mod.", "rebake");
                break;
            case "mesh_absent":
                diagnosis = $"{head} The skin tint is there but no mod has the head mesh ({mesh.Path}): a dark or broken face.";
                (fix, fixKind) = ($"Reinstall {ModWords(tint.WinnerMod)} (its head mesh may be missing from the download or was hidden), or re-bake {who}'s face for {rw} in the Creation Kit (Ctrl+F4) so both files come from one bake.", "reinstall");
                break;
            case "tint_absent":
                diagnosis = $"{head} The head mesh is there but no mod has the skin tint ({tint.Path}): a dark or grey face.";
                (fix, fixKind) = ($"Reinstall {ModWords(mesh.WinnerMod)} (its tint may be missing from the download or was hidden), or re-bake {who}'s face for {rw} in the Creation Kit (Ctrl+F4) so both files come from one bake.", "reinstall");
                break;
            case "foreign_index":
                diagnosis = $"Face files for {who} are keyed to {master}, which this list {(masterLoads ? "loads under another index" : "does not load")}: the game never reads them for this NPC.";
                (fix, fixKind) = ($"If you meant to use {master}, install and enable it; otherwise the files are leftovers the game ignores (harmless; remove them from {ModWords(mesh.WinnerMod ?? tint.WinnerMod)} to tidy).", "plugin-missing");
                break;
            case "one_source":
                diagnosis = $"{head} Both files come from one source; Concord sees no split here (it cannot see a bake made for another version of the record: hccheck can).{mismatchWords}";
                (fix, fixKind) = ("Nothing to do from the files alone.", "none");
                break;
            case TexturePass:
                diagnosis = $"{head} The head mesh ({ModWords(mesh.WinnerMod)}) and the skin tint ({ModWords(tint.WinnerMod)}) come from two mods, but the second ships only skin tints, for many NPCs " +
                            "(a texture optimiser's output, an upscale): it works on other mods' faces and is meant to win.";
                (fix, fixKind) = ("Nothing to do.", "none");
                break;
            case OtherHair:
                diagnosis = $"{head} The head mesh and the skin tint come from two mods, but both mods' heads have the same face, so the skin fits. " +
                            $"Only other parts differ, such as the hair: the head from {ModWords(mesh.WinnerMod)} is meant to win.";
                (fix, fixKind) = ($"Nothing to do. Only if this face is dark in the game after all: hide {mesh.Path} in {ModWords(mesh.WinnerMod)} in MO2. The other hair goes with it.", "none");
                break;
            default:
                diagnosis = IsAdvisory(kind)
                    ? $"{head} houseCARL calls this {kind.Replace('_', ' ')} benign" + (detail != null ? $" ({detail})" : "") + "."
                    : $"{head} houseCARL's class: {kind}." + (detail != null ? $" ({detail})" : "");
                (fix, fixKind) = (hcFix ?? "Nothing to do unless this NPC shows a dark face in the game.", "none");
                break;
        }
        if (overridden && !IsAdvisory(kind))
            fix = $"The Concord override mod '{overrideMod}' wins both files now: run 'concord hccheck' again to confirm the face is fixed. " + fix;
        return new DarkFaceCase(formId, editorId, master, kind, IsAdvisory(kind), live, winner, winnerMod, mesh, tint, mismatch, changed,
            diagnosis, fix, fixKind, hcFix, detail, copy, copyFrom);
    }

    /// <summary>How to make one mod's skin tint win while the head stays: hide every copy that wins over it, or, when one of
    /// them cannot be hidden (it is in an archive, or in no mod), a loose copy below all others.</summary>
    private static string TintBack(VirtualData v, FaceFile tint, string from)
    {
        var above = tint.Mods.Skip(tint.Mods.FindLastIndex(m => m.Equals(from, StringComparison.OrdinalIgnoreCase)) + 1).ToList();
        return above.All(m => m is not (VirtualData.GameLayer or VirtualData.OverwriteLayer) && Own(v, tint.Path, m) is { Loose: true })
            ? $"In MO2, hide {tint.Path} in {string.Join(" and in ", above.Select(ModWords))}."
            : $"Copy {tint.Path} from {ModWords(from)}{(Own(v, tint.Path, from) is { Loose: false } ? " (it is inside its archive)" : "")} into a new mod, and put that mod below all others in the left list.";
    }

    /// <summary>The mod a record winner's face files lose to (the mesh's winner, else the tint's).</summary>
    private static string? LoserTo(string mod, FaceFile mesh, FaceFile tint) =>
        !mod.Equals(mesh.WinnerMod, StringComparison.OrdinalIgnoreCase) ? mesh.WinnerMod : tint.WinnerMod;

    /// <summary>The MO2 way to the same pair, when there is one: a later mod wins loose files, but a loose file always beats
    /// one inside an archive, and archives follow the plugin order, not the mods' - so only a source whose two copies are
    /// loose can win both by moving it.</summary>
    private static string Reorder(VirtualData v, string from, FaceFile mesh, FaceFile tint)
    {
        var others = new[] { mesh.WinnerMod, tint.WinnerMod }.OfType<string>().Where(m => !m.Equals(from, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (others.Count == 0 || from is VirtualData.GameLayer) return "";
        return Own(v, mesh.Path, from) is { Loose: true } && Own(v, tint.Path, from) is { Loose: true }
            ? $"; or in MO2 move {from} below {string.Join(" and ", others.Select(ModWords))} in the left pane, if its other files may win too"
            : $"; moving mods in MO2 cannot do it here: {from}'s copies are inside an archive, and a loose file always beats an archived one";
    }

    /// <summary>An NPC houseCARL listed nothing for: Concord's own look at its two files and, when the plugins can be read,
    /// at which plugin wins its record (the last active plugin that carries it). It cannot see a stale bake.</summary>
    public static DarkFaceCase? Look(string formId, string? editorId, VirtualData v, IReadOnlyList<string> loadOrder,
        Func<string, FaceRecords?>? read = null, string overrideMod = DefaultModName, IReadOnlyList<string>? layerOrder = null)
    {
        if (Split(formId) is not { } split) return null;
        var (masterRaw, file) = split;
        var plugins = loadOrder.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var master = plugins.GetValueOrDefault(masterRaw) ?? masterRaw;
        var (meshRel, tintRel) = FacePaths(master, file);
        var mesh = Resolve(v, meshRel);
        var tint = Resolve(v, tintRel);
        read ??= EspNpcs.Read;
        string? winner = null;
        var key = $"{file[2..]}:{master}";
        foreach (var p in loadOrder)
            if (v.Winner(p) is { Loose: true } w && read(w.FullPath) is { } set && set.Records.Any(r => r.Sig == "NPC_" && r.Id.Equals(key, StringComparison.OrdinalIgnoreCase))) winner = p;
        var kind = !plugins.ContainsKey(masterRaw) ? "foreign_index"
            : mesh.WinnerMod == null && tint.WinnerMod == null ? "bake_absent"
            : mesh.WinnerMod == null ? "mesh_absent"
            : tint.WinnerMod == null ? "tint_absent"
            : !mesh.WinnerMod.Equals(tint.WinnerMod, StringComparison.OrdinalIgnoreCase) ? "split_bake" : "one_source";
        return Build(key, editorId, master, kind, true, winner,
            winner != null ? v.Winner(winner)?.Layer : null, mesh, tint, false, null, null, plugins.ContainsKey(masterRaw), v, Ranks(v, layerOrder), overrideMod, new FaceHeads(v, loadOrder));
    }

    /// <summary>The cases an NPC text names: a form id ("01328D:Skyrim.esm", "Skyrim.esm|01328D"), a bare hex id (every
    /// master), or an editor id / part of one (case-insensitive; exact matches first).</summary>
    public static List<DarkFaceCase> Find(DarkFaceReport r, string npc)
    {
        var t = npc.Trim();
        if (t.Contains('|') && t.Split('|') is [var pl, var hex]) t = $"{hex}:{pl}";
        if (Split(t) is { } s)
            return r.Cases.Where(c => c.Master.Equals(s.Master, StringComparison.OrdinalIgnoreCase) && Split(c.FormId)?.File == s.File).ToList();
        if (t.Length is > 0 and <= 8 && uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var id))
        {
            var byId = r.Cases.Where(c => Split(c.FormId)?.File == $"{id & 0xFFFFFF:X8}").ToList();
            if (byId.Count > 0) return byId;
        }
        var exact = r.Cases.Where(c => string.Equals(c.EditorId, t, StringComparison.OrdinalIgnoreCase)).ToList();
        return exact.Count > 0 ? exact : r.Cases.Where(c => c.EditorId?.Contains(t, StringComparison.OrdinalIgnoreCase) == true).ToList();
    }

    // ---- the override mod: plan, apply, undo ----

    /// <summary>The plan for the cases a copy fixes. modDir: the override mod folder; journals: this workspace's applies
    /// (a file there is Concord's own only when its hash is one an apply wrote).</summary>
    public static FacePlan Plan(DarkFaceReport r, string modDir, bool modEnabled, IEnumerable<FaceJournal> journals)
    {
        var ours = journals.Where(j => !j.Undone).SelectMany(j => j.Files).Select(f => f.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new List<FacePlanItem>();
        var notByCopy = new List<string>();
        foreach (var c in r.Open)
        {
            if (c.Copy == null)
            {
                notByCopy.Add($"{c.Name} ({c.Kind}): {c.Fix}");
                continue;
            }
            var rows = new List<FacePlanItem>();
            foreach (var cp in c.Copy)
            {
                var target = Paths.Under(modDir, cp.Rel) ?? throw new InvalidDataException($"a face path leaves the override folder: {cp.Rel}");
                var action = "add";
                if (File.Exists(target))
                {
                    var have = HashOf(File.ReadAllBytes(target));
                    action = have == HashOf(ReadSource(cp)) ? "same" : ours.Contains(have) ? "replace" : "blocked";
                }
                rows.Add(new FacePlanItem(c.FormId, c.EditorId, cp.Rel, cp.FromMod, cp.Loose, cp.Source, cp.Entry, action));
            }
            // one half blocked: neither is written (a pair from one source, or nothing)
            if (rows.Any(i => i.Action == "blocked")) rows = rows.Select(i => i with { Action = "blocked" }).ToList();
            items.AddRange(rows);
        }
        var key = Hashing.Lines(items.Select(i => $"{i.Rel}|{i.FromMod}|{i.Source}|{i.Entry}|{i.Action}|{SourceStamp(i)}").Prepend(modDir.ToLowerInvariant()));
        var left = r.Open.Where(c => c.Copy == null && c.Kind is "split_bake" or "stale_bake").Select(c => new FaceLeft(c.FormId, c.EditorId, c.Fix)).ToList();
        return new FacePlan(Path.GetFileName(modDir), modDir, Directory.Exists(modDir), modEnabled, items, notByCopy, key, left);
    }

    /// <summary>A source's identity for the plan key: a loose file's size and write time, an archive's.</summary>
    private static string SourceStamp(FacePlanItem i) =>
        new FileInfo(i.Source) is { Exists: true } fi ? $"{fi.Length} {fi.LastWriteTimeUtc.Ticks}" : "gone";

    /// <summary>A source's bytes, read only (a loose file, or one entry of an archive).</summary>
    public static byte[] ReadSource(FaceCopy c) => ReadSource(c.Loose, c.Source, c.Entry);

    public static byte[] ReadSource(bool loose, string source, string? entry)
    {
        if (loose)
        {
            using var fs = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            return ms.ToArray();
        }
        var bsa = Bsa.Open(source);
        var e = bsa.Find(entry ?? "") ?? throw new InvalidDataException($"{entry} is no longer in {source}");
        return bsa.Read(e);
    }

    public static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Writes the plan's add / replace files into the override folder: an earlier Concord copy is backed up
    /// (backupDir) first, every file is written atomically and read back, the journal is saved before every file
    /// (journalFile), so undo can take back even a cut-off apply. A file that cannot be written takes the ones before it
    /// back. Writes nothing outside modDir; reads the sources only.</summary>
    public static FaceJournal Apply(FacePlan plan, string journalFile, string backupDir, Action<string>? say = null)
    {
        var stamp = Path.GetFileNameWithoutExtension(journalFile);
        var createdDir = !Directory.Exists(plan.ModDir);
        Directory.CreateDirectory(plan.ModDir);
        var meta = Path.Combine(plan.ModDir, "meta.ini");
        var createdMeta = !File.Exists(meta);
        var j = new FaceJournal(stamp, plan.ModDir, createdDir, createdMeta, []);
        Json.Write(journalFile, j);
        try { WriteFiles(plan, j, meta, journalFile, backupDir, say); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            var (undone, _) = Undo(j);
            Json.Write(journalFile, undone);
            throw new IOException($"the face files were not written: {e.Message.TrimEnd('.')}. " + (undone.Undone ? "What was written before that is taken back"
                : "Some of what was written before that is in use: close the program that has it open, then run 'concord darkface undo'"), e);
        }
        return j;
    }

    private static void WriteFiles(FacePlan plan, FaceJournal j, string meta, string journalFile, string backupDir, Action<string>? say)
    {
        if (j.CreatedMeta)
            AtomicFile.WriteAllText(meta, "[General]\nmodid=0\nversion=" + DateTime.Now.ToString("yyyy.MM.dd") + "\ninstalled=true\n" +
                "comments=Made by Concord darkface: face files (FaceGen) copied from the mods named in Concord's journal so each NPC's head mesh and tint come from one source. Keep it enabled below the face mods; undo with 'concord darkface undo'.\n",
                new UTF8Encoding(false));
        foreach (var i in plan.Items.Where(i => i.Action is "add" or "replace"))
        {
            var target = Paths.Under(plan.ModDir, i.Rel) ?? throw new InvalidDataException($"a face path leaves the override folder: {i.Rel}");
            string? backup = null;
            if (File.Exists(target))
            {
                backup = Paths.Under(backupDir, i.Rel)!;
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(target, backup, true);
            }
            var bytes = ReadSource(i.Loose, i.Source, i.Entry);
            var hash = HashOf(bytes);
            j.Files.Add(new FaceWritten(i.Rel, hash, backup, i.FromMod));
            Json.Write(journalFile, j);
            AtomicFile.WriteAllBytes(target, bytes);
            if (HashOf(File.ReadAllBytes(target)) != hash) throw new IOException($"{target} reads back different from what was written");
            say?.Invoke($"{(backup != null ? "replaced" : "added")} {i.Rel} (from {ModWords(i.FromMod)})");
        }
    }

    /// <summary>The look that found the dark faces, over what an apply wrote: does one mod, the override, win both files now,
    /// and does its head fit the record that wins? The files of an NPC for which that is not so are taken back at once.
    /// v: the list after the write; an override mod not enabled yet counts as the last one, where MO2 puts it.</summary>
    public static (FaceJournal Journal, List<string> TakenBack) Check(FacePlan plan, FaceJournal j, string journalFile, VirtualData v, IReadOnlyList<string> loadOrder)
    {
        var heads = new FaceHeads(v, loadOrder);
        var lines = new List<string>();
        foreach (var npc in plan.Items.Where(i => i.Action != "blocked").GroupBy(i => i.FormId))
        {
            var files = j.Files.Where(f => npc.Any(i => i.Rel == f.Rel)).ToList();
            if (files.Count == 0) continue;
            var over = plan.ModEnabled ? npc.Select(i => v.Winner(i.Rel)?.Layer).FirstOrDefault(l => !plan.ModName.Equals(l, StringComparison.OrdinalIgnoreCase)) : null;
            var head = npc.First(i => i.Rel.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Rel;
            var why = over != null ? $"{ModWords(over)} still wins over '{plan.ModName}'. In MO2, move '{plan.ModName}' to the bottom of the left list, then try again"
                : !heads.Need(npc.Key).Fits(heads.Shapes(new FaceCopy(head, plan.ModName, true, Paths.Under(plan.ModDir, head)!, null)))
                    ? "the head does not fit the record that wins" : null;
            if (why == null) continue;
            var (undone, _) = Undo(j with { Files = files, CreatedDir = false });
            if (undone.Undone) j = j with { Files = j.Files.Except(files).ToList() };
            Json.Write(journalFile, j);
            lines.Add($"{(npc.First().EditorId is { Length: > 0 } e ? e : npc.Key)}: " + (undone.Undone ? "taken back"
                : "NOT taken back, a file is in use (close the program that has it open, then run 'concord darkface undo')") + $", because {why}");
        }
        if (j.Files.Count > 0) return (j, lines);
        (j, _) = Undo(j);
        Json.Write(journalFile, j);
        return (j, lines);
    }

    /// <summary>Takes one apply back, last file first: a file still as apply wrote it is deleted (or its backup put back);
    /// one changed since is left and named; one in use is left too, and the journal stays open so undo can run again. The folder goes when apply made it and only its meta.ini is left.</summary>
    public static (FaceJournal Journal, List<string> Lines) Undo(FaceJournal j)
    {
        var lines = new List<string>();
        var done = true;
        void Try(string what, Action take)
        {
            try { take(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { done = false; lines.Add($"{InUse}: {what}"); }
        }
        foreach (var f in Enumerable.Reverse(j.Files)) Try(f.Rel, () => TakeBack(j, f, lines));
        if (j.CreatedDir && Directory.Exists(j.ModDir)) Try(j.ModDir, () =>
        {
            // only the meta.ini apply made is left (empty folders aside): the folder goes
            var left = Directory.EnumerateFiles(j.ModDir, "*", SearchOption.AllDirectories).ToList();
            if (left.All(p => j.CreatedMeta && Path.GetFullPath(p).Equals(Path.GetFullPath(Path.Combine(j.ModDir, "meta.ini")), StringComparison.OrdinalIgnoreCase)))
            {
                Directory.Delete(j.ModDir, true);
                lines.Add($"removed the folder Concord made: {j.ModDir}");
            }
        });
        return (j with { Undone = done }, lines);
    }

    /// <summary>How Undo's line for a file another program holds open starts.</summary>
    public const string InUse = "LEFT (in use)";

    private static void TakeBack(FaceJournal j, FaceWritten f, List<string> lines)
    {
        var target = Paths.Under(j.ModDir, f.Rel);
        if (target == null || !File.Exists(target)) { lines.Add($"gone already: {f.Rel}"); return; }
        var now = HashOf(File.ReadAllBytes(target));
        if (now != f.Hash)
        {
            lines.Add(f.Backup != null && File.Exists(f.Backup) && now == HashOf(File.ReadAllBytes(f.Backup))
                ? $"put back already: {f.Rel}" : $"LEFT (changed since apply): {f.Rel}");
            return;
        }
        if (f.Backup != null && File.Exists(f.Backup))
        {
            AtomicFile.Copy(f.Backup, target);
            lines.Add($"put back the earlier copy: {f.Rel}");
        }
        else
        {
            File.Delete(target);
            lines.Add($"removed: {f.Rel}");
            // empty folders the file left behind, up to the mod folder
            for (var d = Path.GetDirectoryName(target); d != null && d.Length > j.ModDir.Length && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d))
                Directory.Delete(d);
        }
    }

    // ---- words ----

    /// <summary>The report in words: the counts, the mod pairs the open faces come from (most first), then the cases; without
    /// all, the open ones up to limit (a real list had ~13,000 face rows), with --all every case.</summary>
    public static string Render(DarkFaceReport r, bool all = false, int limit = 25)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Dark faces");
        sb.AppendLine();
        sb.AppendLine($"From hccheck's face check ({r.Taken}; {r.Source}), the winning files worked out again against the list as it is now.");
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        var open = r.Open;
        var byKind = open.GroupBy(c => c.Kind).Select(g => $"{g.Count()} {Words(g.Key, g.Count())}");
        sb.AppendLine();
        sb.AppendLine(open.Count == 0 ? "No dark-face case open." : $"{open.Count} face(s) to fix: {string.Join("; ", byKind)}.");
        var copyable = open.Count(c => c.Copy != null);
        if (copyable > 0) sb.AppendLine($"{copyable} of them the Concord override mod can fix by a copy ('concord darkface plan' shows it).");
        var look = open.Count(c => c.FixKind == "check");
        if (look > 0) sb.AppendLine($"{look} of them only need{(look == 1 ? "s" : "")} a look in the game: the head that shows now already fits.");
        var mismatch = open.Count(c => c.WinnerMismatch);
        if (mismatch > 0) sb.AppendLine($"{mismatch} where the plugin that wins the NPC ships face files that lose to another mod's.");
        var advisory = r.Cases.Count(c => c.Advisory);
        if (advisory > 0) sb.AppendLine($"{advisory} more need nothing (one product's two mods, unused files, presets, faces a texture mod reworks){(all ? "" : "; --all lists them")}.");
        var sources = open.Where(c => c.Mesh.WinnerMod != null || c.Tint.WinnerMod != null)
            .GroupBy(c => (c.Kind, Words: $"record {c.RecordWinner ?? "?"}, head mesh {ModWords(c.Mesh.WinnerMod)}, tint {ModWords(c.Tint.WinnerMod)}"))
            .Select(g => (N: g.Count(), Key: $"{Words(g.Key.Kind, g.Count())}: {g.Key.Words}"))
            .OrderByDescending(g => g.N).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        if (sources.Count > 1)
        {
            sb.AppendLine();
            sb.AppendLine("## Where they come from (most first)");
            foreach (var g in sources.Take(10)) sb.AppendLine($"- {g.N} {g.Key}");
            if (sources.Count > 10) sb.AppendLine($"- ... {sources.Count - 10} more combinations");
        }
        var shown = all ? r.Cases : open.Take(limit).ToList();
        foreach (var c in shown)
        {
            sb.AppendLine();
            Explain(sb, c);
        }
        if (!all && open.Count > shown.Count)
        {
            sb.AppendLine();
            sb.AppendLine($"... {open.Count - shown.Count} more: 'concord darkface status --all' lists every one, 'concord darkface explain NPC' one");
        }
        return sb.ToString();
    }

    public static void Explain(StringBuilder sb, DarkFaceCase c)
    {
        sb.AppendLine($"## {c.Name} - {Words(c.Kind, 1)}{(c.Live ? " (Concord's own look: hccheck listed nothing for this NPC)" : "")}");
        sb.AppendLine($"- NPC: {c.EditorId ?? "?"}, form {c.FormId}, defined in {c.Master}");
        sb.AppendLine($"- Record winner: {c.RecordWinner ?? "?"} ({ModWords(c.RecordWinnerMod)})");
        sb.AppendLine($"- Head mesh: {c.Mesh.Words} - {c.Mesh.Path}{Others(c.Mesh)}");
        sb.AppendLine($"- Skin tint: {c.Tint.Words} - {c.Tint.Path}{Others(c.Tint)}");
        if (c.WinnerMismatch) sb.AppendLine("- Mismatch: the record winner's own mod ships face files that do not win");
        if (c.Changed) sb.AppendLine("- Changed since hccheck: the winning files are not the ones houseCARL saw");
        sb.AppendLine($"- What is wrong: {c.Diagnosis}");
        sb.AppendLine($"- Fix: {c.Fix}");
        // a face to look at first: houseCARL's line would say to patch or re-bake it
        if (c.HouseCarlFix != null && c.FixKind != "check" && !c.Fix.Contains(c.HouseCarlFix, StringComparison.Ordinal)) sb.AppendLine($"- houseCARL says: {c.HouseCarlFix}");
    }

    private static string Others(FaceFile f) =>
        f.Mods.Count > 1 ? $" (also in: {string.Join(", ", f.Mods.Where(m => !m.Equals(f.WinnerMod, StringComparison.OrdinalIgnoreCase)).Select(ModWords))})" : "";

    public static string Words(string kind, int n) =>
        HcCheck.KindWords.TryGetValue("facegen:" + kind, out var w) ? w[n == 1 ? 0 : 1]
        : kind switch
        {
            "one_source" => n == 1 ? "face from one source" : "faces from one source",
            "family_split" => "one product's two mods (benign)",
            "inert" => "face file that keys no NPC (benign)",
            TexturePass => "face a texture mod reworks (benign)",
            OtherHair => n == 1 ? "face with a hair mod's head (benign)" : "faces with a hair mod's head (benign)",
            "never_baked" => "preset the Creation Kit never bakes (benign)",
            _ => kind,
        };

    public static string RenderPlan(FacePlan p)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Dark faces: override plan (preview)");
        sb.AppendLine();
        sb.AppendLine($"Override mod: {p.ModDir} ({(p.ModExists ? "exists" : "would be made")}; {(p.ModEnabled ? "enabled in this profile" : "not enabled in this profile yet")}).");
        sb.AppendLine("Only face files are copied into it; no other mod's files are changed. 'concord darkface apply' writes exactly this plan; 'concord darkface undo' takes it back.");
        sb.AppendLine();
        var by = p.Items.GroupBy(i => i.Action).ToDictionary(g => g.Key, g => g.Count());
        sb.AppendLine($"{p.ToWrite} file(s) to write ({by.GetValueOrDefault("add")} new, {by.GetValueOrDefault("replace")} replacing Concord's earlier copies); " +
                      $"{by.GetValueOrDefault("same")} already in place; {by.GetValueOrDefault("blocked")} blocked.");
        foreach (var g in p.Items.GroupBy(i => i.FormId))
        {
            var f = g.First();
            sb.AppendLine($"- {(f.EditorId is { Length: > 0 } e ? $"{e} [{f.FormId}]" : f.FormId)}: from {ModWords(f.FromMod)}");
            foreach (var i in g)
                sb.AppendLine($"  - {i.Action}: {i.Rel}{(i.Loose ? "" : $" (out of {Path.GetFileName(i.Source)})")}" +
                              (i.Action == "blocked" ? " - a file Concord did not write is there; left alone" : ""));
        }
        if (p.NotByCopy.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"## Not fixed by a copy ({p.NotByCopy.Count})");
            foreach (var l in p.NotByCopy) sb.AppendLine("- " + l);
        }
        if (p.ToWrite > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"After apply: refresh MO2 and enable '{p.ModName}' (a new mod lands last in the left pane, so its faces win); then run 'concord hccheck' again.");
        }
        return sb.ToString();
    }

    /// <summary>The report as JSON (the same names as state files: snake case).</summary>
    public static JsonNode ToJson<T>(T value) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(value, Json.Options))!;
}
