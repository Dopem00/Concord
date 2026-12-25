using System.Buffers.Binary;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Vfs;

namespace Concord.Core.Xfix;

/// <summary>Duke's settings for Missing Assets, with the script's defaults.</summary>
public sealed record MissingSettings
{
    public bool CheckModels { get; init; } = true;
    public bool CheckNifTextures { get; init; } = true;
    public bool CheckTextureSets { get; init; } = true;
    public bool CheckFaceGen { get; init; } = true;
    /// <summary>Whether something points at the record; false saves the slow half of the run and calls all of them BROKEN.</summary>
    public bool CheckUse { get; init; } = true;
    public bool SkipOfficialWinners { get; init; } = true;
    /// <summary>For telling a player what is wrong (concord symptom): leaves out what the game's own records name too, the game's
    /// own meshes and meshes whose record swaps the textures; names every record of a mesh, and the missing body of the other weight.</summary>
    public bool Careful { get; init; }
    /// <summary>Called before each record and each mesh; one that throws ends the run (a time limit).</summary>
    public Action? Step { get; init; }
    public string SkipPlugins { get; init; } = "bsassets.esm";
    public string ModelSigs { get; init; } = "ACTI,ADDN,ALCH,AMMO,ANIO,ARMA,ARMO,ARTO,BOOK,BPTD,CONT,DOOR,EXPL,FLOR,FURN,GRAS," +
                                             "HAZD,HDPT,IDLM,INGR,IPCT,KEYM,LIGH,MISC,MSTT,PROJ,SCRL,SLGM,STAT,TACT,TREE,WEAP";
}

/// <summary>One missing file: BROKEN when something in the load order points at the record, else UNUSED (an INI
/// distributor can still hand it out). Kind: Mesh, Texture (texture set), Texture (inside mesh), FaceGen head mesh,
/// FaceGen face tint.</summary>
public sealed record MissingFinding(string Category, string Kind, string EditorId, string Sig, ulong Record, string Winner,
    string Missing, string Note);

public sealed record MissingReport(int Records, int Nifs, List<MissingFinding> Findings, List<string> UnreadableNifs, List<string> Unreadable)
{
    public int Broken => Findings.Count(f => f.Category.StartsWith("BROKEN", StringComparison.Ordinal));
}

/// <summary>Port of Duke's Missing Assets (Sloppy xEdit Utility Package), report only: records whose winning version
/// points at a mesh that does not exist, meshes that point at textures that do not exist, texture sets that point at
/// textures that do not exist, and NPCs whose race uses a FaceGen head with no head mesh or face tint. Files are looked up
/// the way the game sees them (loose files over the loaded archives: Concord's virtual Data). Records whose winner is a
/// base game, DLC or Creation Club plugin are skipped (dev leftovers that never load), as in Duke's default.</summary>
public static class MissingAssets
{
    public const string Port = "missing-assets";

    private static readonly uint Edid = EspRecords.Sig("EDID"), Acbs = EspRecords.Sig("ACBS"), Tplt = EspRecords.Sig("TPLT"),
        Rnam = EspRecords.Sig("RNAM"), DataSig = EspRecords.Sig("DATA"), Txst = EspRecords.Sig("TXST"), Npc = EspRecords.Sig("NPC_"),
        Race = EspRecords.Sig("RACE"), Lvln = EspRecords.Sig("LVLN");
    private static readonly uint[] ModelSubs = new[] { "MODL", "MOD2", "MOD3", "MOD4", "MOD5" }.Select(EspRecords.Sig).ToArray();
    // the texture swap of the model at the same place in ModelSubs
    private static readonly uint[] SwapSubs = new[] { "MODS", "MO2S", "MO3S", "MO4S", "MO5S" }.Select(EspRecords.Sig).ToArray();
    private static readonly uint Arma = EspRecords.Sig("ARMA"), Dnam = EspRecords.Sig("DNAM");
    private static readonly uint[] TxSubs = Enumerable.Range(0, 8).Select(i => EspRecords.Sig($"TX0{i}")).ToArray();

    public static MissingReport Run(XfixLoadOrder lo, VirtualData v, MissingSettings? settings = null, Action<string>? say = null)
    {
        var s = settings ?? new MissingSettings();
        var skip = s.SkipPlugins.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sigs = new HashSet<uint>();
        if (s.CheckModels) foreach (var x in s.ModelSigs.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) sigs.Add(EspRecords.Sig(x));
        if (s.CheckTextureSets) sigs.Add(Txst);
        if (s.CheckFaceGen) sigs.Add(Npc);
        var want = new HashSet<uint>(sigs) { Race, Lvln };
        var winners = new Dictionary<ulong, (int Plugin, EspRecord Rec)>();
        var order = new List<ulong>();
        var unreadable = new List<string>();
        var shipped = new HashSet<(ulong, string)>(); // files the game's own version of the record names
        say?.Invoke("reading the records that carry meshes and textures");
        lo.Walk(want.Contains, (p, r) =>
        {
            s.Step?.Invoke();
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (!winners.ContainsKey(key)) order.Add(key);
            winners[key] = (p, r);
            if (s.Careful && sigs.Contains(r.Sig) && XfixLoadOrder.IsOfficial(lo.Plugins[p].Name))
                foreach (var (sig, d) in r.Subs())
                    if (Array.IndexOf(TxSubs, sig) >= 0) shipped.Add((key, Norm(EspRecords.ZString(d.Span), "textures")));
                    else if (Array.IndexOf(ModelSubs, sig) >= 0) shipped.Add((key, Norm(EspRecords.ZString(d.Span), "meshes")));
        }, unreadable.Add);

        var findings = new List<(string Kind, ulong Record, string Missing, string Note)>();
        var nifs = new Dictionary<string, List<ulong>>(StringComparer.Ordinal); // existing mesh -> first record that uses it (Careful: all)
        var nifOrder = new List<string>();
        var exists = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool Exists(string path)
        {
            if (!exists.TryGetValue(path, out var e)) exists[path] = e = v.Winner(path.Replace('\\', '/')) != null;
            return e;
        }
        var records = 0;
        foreach (var key in order)
        {
            var (p, w) = winners[key];
            if (!sigs.Contains(w.Sig)) continue;
            var winner = lo.Plugins[p].Name;
            if (s.SkipOfficialWinners && XfixLoadOrder.IsOfficial(winner) || skip.Contains(winner)) continue;
            if (w.Deleted) continue;
            records++;
            if (w.Sig == Txst)
            {
                foreach (var tx in TxSubs)
                {
                    var path = Norm(w.Text(tx), "textures");
                    if (path.Length > 0 && !Exists(path) && !shipped.Contains((key, path))) findings.Add(("Texture (texture set)", key, path, ""));
                }
            }
            else if (w.Sig == Npc) FaceGen(lo, winners, key, w, Exists, findings);
            else
                foreach (var (sig, d) in w.Subs())
                {
                    if (Array.IndexOf(ModelSubs, sig) < 0) continue;
                    var raw = EspRecords.ZString(d.Span);
                    // an armor's MODL entries link to armature records, not files
                    if (!raw.Contains(".nif", StringComparison.OrdinalIgnoreCase)) continue;
                    var path = Norm(raw, "meshes");
                    if (path.Length == 0) continue;
                    if (Exists(path))
                    {
                        if (s.Careful) OtherWeight(sig, path);
                        if (!s.CheckNifTextures || s.Careful && (w.Sub(SwapSubs[Array.IndexOf(ModelSubs, sig)]) != null ||
                            v.Winner(path.Replace('\\', '/')) is { Loose: false, Layer: VirtualData.GameLayer })) continue;
                        if (!nifs.TryGetValue(path, out var users)) { nifs[path] = users = []; nifOrder.Add(path); }
                        if (users.Count == 0 || s.Careful && !users.Contains(key)) users.Add(key);
                    }
                    else if (!shipped.Contains((key, path))) findings.Add(("Mesh", key, path, ""));
                }

            // worn armor with the weight slider on needs both files, name_0.nif (thin) and name_1.nif (heavy)
            void OtherWeight(uint sig, string path)
            {
                var at = Array.IndexOf(ModelSubs, sig) + 1; // MOD2 = men, byte 2 of DNAM; MOD3 = women, byte 3
                if (w.Sig != Arma || at is not (2 or 3) || w.Sub(Dnam) is not { Length: >= 4 } dnam || (dnam.Span[at] & 2) == 0) return;
                var other = path.EndsWith("_1.nif", StringComparison.Ordinal) ? path[..^6] + "_0.nif" : path.EndsWith("_0.nif", StringComparison.Ordinal) ? path[..^6] + "_1.nif" : null;
                if (other != null && !Exists(other)) findings.Add(("Mesh", key, other, " (the shape for the other body weight)"));
            }
        }

        var unreadableNifs = new List<string>();
        var nNifs = 0;
        if (s.CheckNifTextures)
        {
            say?.Invoke($"reading textures inside {nifOrder.Count:N0} meshes");
            var archives = new Dictionary<string, Bsa?>(StringComparer.OrdinalIgnoreCase);
            foreach (var mesh in nifOrder.OrderBy(m => m, StringComparer.Ordinal))
            {
                s.Step?.Invoke();
                var data = ReadFile(v, mesh, archives);
                var tex = data == null ? null : NifTextures.Read(data);
                if (tex == null) { unreadableNifs.Add(mesh); continue; }
                nNifs++;
                foreach (var t in tex)
                {
                    var path = Norm(t, "textures");
                    if (path.Length > 0 && !Exists(path)) findings.AddRange(nifs[mesh].Select(k => ("Texture (inside mesh)", k, path, $" (used by {mesh})")));
                }
            }
        }

        // BROKEN or UNUSED: does anything point at the record
        if (s.CheckUse) say?.Invoke("checking which of them something points at");
        var used = s.CheckUse ? RefScan.Referenced(lo, findings.Select(f => f.Record).ToHashSet(), (_, _) => s.Step?.Invoke()) : null;
        var rows = findings.Select(f =>
        {
            var (p, w) = winners[f.Record];
            return new MissingFinding(used?.ContainsKey(f.Record) != false ? "BROKEN (in use)" : "UNUSED (nothing points at it)", f.Kind,
                w.Text(Edid), w.Signature, f.Record, lo.Plugins[p].Name, f.Missing, f.Note);
        }).ToList();
        return new MissingReport(records, nNifs, rows, unreadableNifs, unreadable);
    }

    /// <summary>NPCs whose race uses a FaceGen head need a head mesh and a face tint, named by the defining plugin and the
    /// object id; a chargen preset, or an NPC that takes its traits from a template that exists, is skipped.</summary>
    private static void FaceGen(XfixLoadOrder lo, Dictionary<ulong, (int Plugin, EspRecord Rec)> winners, ulong key, EspRecord w,
        Func<string, bool> exists, List<(string, ulong, string, string)> findings)
    {
        var p = winners[key].Plugin;
        // the player (Skyrim.esm 00000007) gets the face from the character menu, never from FaceGen files
        if (XfixLoadOrder.ObjectOf(key) == 7 && lo.NameOf(key).Equals("Skyrim.esm", StringComparison.OrdinalIgnoreCase)) return;
        if (w.Sub(Acbs) is not { Length: >= 20 } acbs) return;
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(acbs.Span);
        if ((flags & 4) != 0) return;
        var templateFlags = BinaryPrimitives.ReadUInt16LittleEndian(acbs.Span[18..]);
        if ((templateFlags & 1) != 0 && w.Sub(Tplt) is { Length: >= 4 } tp &&
            lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(tp.Span)) is var t && t != XfixLoadOrder.None && winners.ContainsKey(t)) return;
        if (w.Sub(Rnam) is not { Length: >= 4 } rn) return;
        var race = lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(rn.Span));
        if (race == XfixLoadOrder.None || !winners.TryGetValue(race, out var rw)) return;
        if (rw.Rec.Sub(DataSig) is not { Length: >= 36 } rd || (BinaryPrimitives.ReadUInt32LittleEndian(rd.Span[32..]) & 2) == 0) return;
        var plug = lo.NameOf(key).ToLowerInvariant();
        var id = XfixLoadOrder.ObjectOf(key).ToString("x8");
        var mesh = $"meshes\\actors\\character\\facegendata\\facegeom\\{plug}\\{id}.nif";
        if (!exists(mesh)) findings.Add(("FaceGen head mesh", key, mesh, " (grey or dark face)"));
        var tint = $"textures\\actors\\character\\facegendata\\facetint\\{plug}\\{id}.dds";
        if (!exists(tint)) findings.Add(("FaceGen face tint", key, tint, " (dark face)"));
    }

    /// <summary>Duke's MA_Norm: lower case, backslashes, no leading "data\", the folder prefix added, and a full path cut to
    /// what follows "\folder\".</summary>
    public static string Norm(string path, string folder)
    {
        var r = path.Trim().ToLowerInvariant().Replace('/', '\\').TrimStart('\\');
        if (r.Length == 0) return "";
        var p = r.IndexOf("\\" + folder + "\\", StringComparison.Ordinal);
        if (p >= 0) r = r[(p + 1)..];
        if (r.StartsWith("data\\", StringComparison.Ordinal)) r = r[5..];
        if (!r.StartsWith(folder + "\\", StringComparison.Ordinal)) r = folder + "\\" + r;
        return r;
    }

    private static byte[]? ReadFile(VirtualData v, string path, Dictionary<string, Bsa?> archives)
    {
        var w = v.Winner(path.Replace('\\', '/'));
        if (w == null) return null;
        try
        {
            if (w.Loose) return File.ReadAllBytes(w.FullPath);
            if (!archives.TryGetValue(w.FullPath, out var bsa))
            {
                try { bsa = Bsa.Open(w.FullPath); } catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException) { bsa = null; }
                archives[w.FullPath] = bsa;
            }
            return bsa?.Find(w.Archive ?? path) is { } e2 ? bsa.Read(e2) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException) { return null; }
    }

    public static List<string> CsvLines(XfixLoadOrder lo, MissingReport r)
    {
        var lines = new List<string> { "Category,Kind,Editor ID,Type,FormID,Winning plugin,Missing file,Note" };
        foreach (var f in r.Findings)
            lines.Add($"{XfixCommon.Csv(f.Category)},{XfixCommon.Csv(f.Kind)},{XfixCommon.Csv(f.EditorId)},{f.Sig},{lo.FormKey(f.Record)}," +
                      $"{XfixCommon.Csv(f.Winner)},{XfixCommon.Csv(f.Missing)},{XfixCommon.Csv(f.Note)}");
        return lines;
    }

    public static string Render(XfixLoadOrder lo, MissingReport r, string profile)
    {
        var sb = new StringBuilder(XfixCommon.Header(Port, "Missing Assets (report only)", profile, lo.Plugins.Count));
        sb.AppendLine($"Checked {r.Records:N0} records and {r.Nifs:N0} meshes.");
        if (r.Findings.Count == 0) sb.AppendLine("Nothing missing.");
        else
        {
            sb.AppendLine($"BROKEN (in use, shows up in game): {r.Broken:N0}");
            sb.AppendLine($"UNUSED (nothing points at it, usually harmless): {r.Findings.Count - r.Broken:N0}");
            sb.AppendLine($"Of those, missing textures inside meshes: {r.Findings.Count(f => f.Kind == "Texture (inside mesh)"):N0}, FaceGen: {r.Findings.Count(f => f.Kind.StartsWith("FaceGen")):N0}.");
            sb.AppendLine("\"Unused\" only means no plugin points at it. SPID, KID, SkyPatcher and other INI distributors can still hand those records out, so check before deleting.");
            sb.AppendLine();
            sb.AppendLine("By kind:");
            foreach (var g in r.Findings.GroupBy(f => (f.Kind, f.Category)).OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key.Kind}, {g.Key.Category}: {g.Count():N0}");
            sb.AppendLine();
            sb.AppendLine("Winning plugins with the most BROKEN rows:");
            foreach (var g in r.Findings.Where(f => f.Category.StartsWith("BROKEN")).GroupBy(f => f.Winner).OrderByDescending(g => g.Count()).Take(20))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            sb.AppendLine();
            foreach (var f in r.Findings.OrderBy(f => f.Category).Take(200))
                sb.AppendLine($"  {f.Category} {f.Kind}: {f.EditorId} [{f.Sig}:{lo.FormKey(f.Record)}] in {f.Winner} -> {f.Missing}{f.Note}");
            if (r.Findings.Count > 200) sb.AppendLine($"... {r.Findings.Count - 200:N0} more in the .csv");
        }
        if (r.UnreadableNifs.Count > 0) sb.AppendLine($"\nCould not read {r.UnreadableNifs.Count:N0} mesh(es) (not a Skyrim 20.2.0.7 NIF or damaged), e.g. {string.Join(", ", r.UnreadableNifs.Take(5))}");
        if (r.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {r.Unreadable.Count} plugin(s): {string.Join(", ", r.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
