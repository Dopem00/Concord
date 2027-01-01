using System.Security.Cryptography;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>What Concord's copied face files of one NPC should be now. Say: Keep, Write, Go, None or Dark; Why and Next (what to
/// do) in words; Files: the two files as they should be (Keep: only when the sources were read, without their bytes) and the mod they
/// come from.</summary>
public sealed record FaceNow(string FormId, string Say, string Why, string? FromMod = null, List<(string Rel, byte[] Bytes, string Sha)>? Files = null, string? Next = null)
{
    public const string Keep = "keep", Write = "write", Go = "go", None = "none", Dark = "dark";
}

/// <summary>"My Concord patches" for dark face fixes: the copied files of each NPC against the mods they came from, with Concord's
/// own folder left out. Every answer comes from the files and the winning record, never from a date.</summary>
public static partial class DarkFace
{
    /// <summary>The files an override folder should hold: per path the latest apply that is not undone.</summary>
    public static Dictionary<string, FaceWritten> HeldIn(IEnumerable<FaceJournal> journals, string modDir)
    {
        var held = new Dictionary<string, FaceWritten>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in OpenIn(journals, modDir).SelectMany(j => j.Files)) held[f.Rel] = f;
        return held;
    }

    /// <summary>The applies into one folder that are not undone, oldest first.</summary>
    public static IEnumerable<FaceJournal> OpenIn(IEnumerable<FaceJournal> journals, string modDir) =>
        journals.Where(j => !j.Undone && SameDir(j.ModDir, modDir)).OrderBy(j => j.Stamp, StringComparer.Ordinal);

    private static bool SameDir(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>The NPC a face file belongs to, "01328D:Skyrim.esm"; null for another file.</summary>
    public static string? NpcOf(string rel)
    {
        var parts = rel.Replace('/', '\\').Split('\\');
        if (parts.Length < 3 || Path.GetFileNameWithoutExtension(parts[^1]) is not { Length: 8 } file) return null;
        var id = $"{file[2..]}:{parts[^2]}";
        return Split(id) is { } s && FacePaths(s.Master, s.File) is var (mesh, tint) &&
            (Paths.Norm(mesh) == Paths.Norm(rel) || Paths.Norm(tint) == Paths.Norm(rel)) ? id : null;
    }

    /// <summary>The judge for one list of mods: a profile's files and its plugins in order.</summary>
    public sealed class FaceJudge(VirtualData v, IReadOnlyList<string> loadOrder, string own)
    {
        private readonly FaceHeads _heads = new(v, loadOrder);
        private readonly Dictionary<string, int> _rank = Ranks(v, null);
        private HashSet<string>? _textures;

        private static bool Is(string? a, string? b) => a != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);

        /// <summary>held: the files as Concord wrote them.</summary>
        public FaceNow Now(string formId, IReadOnlyDictionary<string, FaceWritten> held)
        {
            FaceNow Say(string say, string why, string? next = null) => new(formId, say, why, Next: next);
            if (Split(formId) is not var (master, file)) return Say(FaceNow.Dark, "Concord cannot tell whose face it is");
            if (!loadOrder.Contains(master, StringComparer.OrdinalIgnoreCase))
                return Say(FaceNow.Keep, $"{master} is off, so the game does not use these files now");
            var (meshRel, tintRel) = FacePaths(master, file);
            var need = _heads.Need(formId);
            if (need.Parts == null) return Say(FaceNow.Dark, need.Why ?? "its record could not be read");

            var (mesh, tint) = (Resolve(v, meshRel), Resolve(v, tintRel));
            var recordMod = need.Winner is { } w ? v.Winner(w)?.Layer : null;
            var unread = false;
            bool Fits(string l)
            {
                if (Own(v, meshRel, l) is not { } p) return false;
                var shapes = _heads.Shapes(Copy(meshRel, p));
                unread |= shapes == null;
                return need.Fits(shapes);
            }

            // without Concord's folder: does the game load one mod's pair that fits
            string? Top(string rel) => (v.Files.GetValueOrDefault(Paths.Norm(rel)) ?? []).LastOrDefault(p => !Is(p.Layer, own))?.Layer;
            var (topMesh, topTint) = (Top(meshRel), Top(tintRel));
            var pick = Choose(_heads, formId, v, mesh, tint, recordMod, true, _rank, own).Pair;
            // the winning record's own head comes first in that choice: one that cannot be read now could be the right one
            if (recordMod != null) Fits(recordMod);
            if (unread) return Say(FaceNow.Dark, "a head file in one of your mods could not be read");
            // a head can fit and still be baked for another plugin: only the pair Concord would copy makes the copy needless
            if (topMesh != null && Is(topMesh, topTint) && Is(pick, topMesh))
                return Say(FaceNow.Go, $"the game loads both files of {ModWords(topMesh)} by itself now, and they fit");

            // another mod's file over Concord's: a new copy would not be seen
            if (mesh.Mods.Any(l => Is(l, own)))
            {
                _textures ??= TextureMods(v, own);
                var over = !Is(mesh.WinnerMod, own) ? mesh.WinnerMod : tint.Mods.Any(l => Is(l, own)) && !Is(tint.WinnerMod, own) && !_textures.Contains(tint.WinnerMod!) ? tint.WinnerMod : null;
                if (over != null) return Say(FaceNow.None, $"a face file of {ModWords(over)} wins over Concord's copy", over == VirtualData.OverwriteLayer
                    ? "MO2's Overwrite folder wins over every mod. Move that face file out of it, or delete it, then check once more" : $"move '{own}' below '{over}' on the left side of MO2, then check once more");
            }

            var from = held.GetValueOrDefault(meshRel)?.FromMod ?? held.GetValueOrDefault(tintRel)?.FromMod;
            // the mod it came from stays the source while it fits, unless the mod whose record wins has a pair of its own now
            var stays = from != null && !Is(pick, from) && Own(v, tintRel, from) != null && Fits(from);
            if (stays && !Is(pick, recordMod)) pick = from;
            // the winning record's own mod comes first, so its head counts even when nothing seems to change
            foreach (var l in mesh.Mods.Where(l => !Is(l, own) && (pick == null || !Is(pick, from) || Is(l, recordMod)))) Fits(l);
            if (unread) return Say(FaceNow.Dark, "a head file in one of your mods could not be read");
            if (pick == null)
                return Say(FaceNow.None, $"no mod that is on has a head and a skin file that fit {need.Winner ?? "the plugin"}, which decides on this NPC now",
                    "look for an update of that plugin's mod, or for a patch between it and the mod whose face you want. Concord's old copy stays until then");

            var files = new List<(string, byte[], string)>();
            try
            {
                foreach (var rel in new[] { meshRel, tintRel })
                {
                    var bytes = ReadSource(Copy(rel, Own(v, rel, pick)!));
                    files.Add((held.Keys.FirstOrDefault(k => k.Equals(rel, StringComparison.OrdinalIgnoreCase)) ?? rel, bytes, Convert.ToHexStringLower(SHA256.HashData(bytes))));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                return Say(FaceNow.Dark, $"the face files of {ModWords(pick)} could not be read");
            }
            var same = files.All(f => held.TryGetValue(f.Item1, out var h) && h.Hash.Equals(f.Item3, StringComparison.OrdinalIgnoreCase));
            if (same) return new FaceNow(formId, FaceNow.Keep, "", pick, [.. files.Select(f => (f.Item1, Array.Empty<byte>(), f.Item3))]);
            var why = Is(pick, from) ? $"{ModWords(pick)} has other face files now" : stays ? $"{ModWords(pick)}, whose plugin decides on this NPC, has face files of its own now"
                : from != null && Own(v, meshRel, from) == null && Own(v, tintRel, from) == null
                    ? $"{ModWords(from)}, the mod this face came from, is off or has no files for it any more, so Concord takes the face of {ModWords(pick)}. If that mod is only off, turn it on again before you refresh to keep its face"
                : $"the files of {ModWords(from)} do not fit any more, those of {ModWords(pick)} do";
            return new FaceNow(formId, FaceNow.Write, why, pick, files);
        }
    }

    /// <summary>The applies' records after a refresh: what was written is as if the latest apply of that file had written it, so
    /// 'darkface undo' still takes it back; a file that went is in none of them.</summary>
    public static Dictionary<string, FaceJournal> Renoted(IEnumerable<FaceJournal> open, IReadOnlyList<FaceNow> now)
    {
        var js = open.Select(j => j with { Files = [.. j.Files] }).ToList();
        foreach (var n in now.Where(n => n.Say == FaceNow.Write))
            foreach (var (rel, _, sha) in n.Files!)
            {
                var j = js.LastOrDefault(j => j.Files.Any(f => f.Rel.Equals(rel, StringComparison.OrdinalIgnoreCase))) ??
                        js.Last(j => j.Files.Any(f => NpcOf(f.Rel) is { } id && id.Equals(n.FormId, StringComparison.OrdinalIgnoreCase)));
                var i = j.Files.FindLastIndex(f => f.Rel.Equals(rel, StringComparison.OrdinalIgnoreCase));
                if (i < 0) j.Files.Add(new FaceWritten(rel, sha, null, n.FromMod!));
                else j.Files[i] = j.Files[i] with { Hash = sha, FromMod = n.FromMod! };
            }
        var gone = now.Where(n => n.Say == FaceNow.Go).Select(n => n.FormId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var j in js) j.Files.RemoveAll(f => NpcOf(f.Rel) is { } id && gone.Contains(id));
        // the folder goes with the last apply that is left: it has to know that Concord made it
        var (dir, meta) = (js.Any(j => j.CreatedDir), js.Any(j => j.CreatedMeta));
        var first = js.FindIndex(j => j.Files.Count > 0);
        return js.Select((j, i) => j with { Undone = j.Files.Count == 0, CreatedDir = i == first ? dir : j.CreatedDir && i > first, CreatedMeta = i == first ? meta : j.CreatedMeta && i > first })
            .ToDictionary(j => j.Stamp, StringComparer.OrdinalIgnoreCase);
    }
}
