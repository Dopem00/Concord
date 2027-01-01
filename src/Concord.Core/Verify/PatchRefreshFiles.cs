using System.Security.Cryptography;
using System.Text;
using Concord.Core.Recipes;
using Concord.Core.Update;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One file of a refresh that writes files in their place: a file of the patch, or Concord's own record of it (State),
/// so the writer's own undo and the next check know the new files. Old and New: its SHA-256 before and after, null: not there.</summary>
public sealed class PatchFile
{
    /// <summary>From the patch's mod folder, or for a record from the workspace's state folder.</summary>
    public string Rel { get; set; } = "";
    public bool State { get; set; }
    public string? Old { get; set; }
    public string? New { get; set; }
    /// <summary>What was there, from Concord's backups folder.</summary>
    public string? Kept { get; set; }
}

/// <summary>A file a refresh is to write (Bytes null: to take out). Old: its SHA-256 as it was planned against, null: not there.</summary>
public sealed record PatchFileJob(string Rel, bool State, string? Old, byte[]? Bytes)
{
    public string? New { get; } = Bytes == null ? null : Convert.ToHexStringLower(SHA256.HashData(Bytes));
}

/// <summary>Dark face fixes, recipe lines and plugin update mods. Their folder stays where it is, with its name and its place in
/// MO2; the files in it that differ are replaced one by one. All of them are on record and kept before the first one changes, so
/// after a stop each file is the one before or the new one, and the undo knows which.</summary>
public static partial class PatchRefresh
{
    /// <summary>The kinds written file by file.</summary>
    public static bool ByFile(string kind) => kind is "face" or "recipe" or "update";

    /// <summary>One name for a set of files: what the preview shows and the refresh checks.</summary>
    public static string SetSha(IEnumerable<(string Rel, string? Sha)> files) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join("\n", files.Select(f => $"{Paths.Norm(f.Rel)}|{f.Sha?.ToLowerInvariant()}").Order(StringComparer.Ordinal)))));

    /// <summary>A job that writes these files. what: the words for the history.</summary>
    public static PatchJob FilesJob(PatchRow row, string modDir, PatchPlaces at, IReadOnlyList<PatchFileJob> set, string what, string source, DateTime now, Action? check = null) =>
        new(row, modDir, (step, ledger) => { check?.Invoke(); WriteSet(step, at, set, what, ledger, source, now); }) { Set = [.. set.Where(f => !Same(f.Old, f.New))] };

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string SetPath(PatchStep s, PatchFile f, PatchPlaces at) => Paths.Under(f.State ? at.StateDir : s.ModDir, f.Rel)
        ?? throw new InvalidOperationException($"{f.Rel} is outside the patch's folder");

    /// <summary>Did refresh a replace a file that b wrote.</summary>
    public static bool WroteOver(PatchRefreshSession a, PatchRefreshSession b) => a.Steps.Any(x => x.Set != null && b.Steps.Any(y => y.Set != null &&
        y.ModDir.Equals(x.ModDir, StringComparison.OrdinalIgnoreCase) &&
        x.Set.Any(f => f.Old != null && f.Old != f.New && y.Set.Any(g => g.State == f.State && g.Rel == f.Rel && g.New == f.Old && g.New != g.Old))));

    /// <summary>Is this file there with these bytes (null: is it not there).</summary>
    private static bool Holds(string path, string? sha) => sha == null ? !File.Exists(path) : FileIs(path, sha);

    /// <summary>Puts the files on the step's record. Every one must still be as the preview saw it.</summary>
    private static void SetUp(PatchStep step, IReadOnlyList<PatchFileJob> set, PatchPlaces at, string session, int no)
    {
        if (Work.Workspace.Elsewhere(at.StateDir, step.ModDir) is { } far) throw new InvalidOperationException(far);
        var place = Path.Combine("patchrest", session, no.ToString());
        step.OldKept = Path.Combine(at.BackupsDir, place);
        step.Set = [];
        foreach (var f in set)
        {
            var file = new PatchFile { Rel = f.Rel, State = f.State, Old = f.Old, New = f.New, Kept = f.Old == null ? null : Path.Combine(place, f.State ? "record" : "mod", f.Rel) };
            if (!Holds(SetPath(step, file, at), f.Old)) throw new InvalidOperationException($"{Path.GetFileName(f.Rel)} has changed since the preview");
            step.Set.Add(file);
        }
    }

    private static void WriteSet(PatchStep step, PatchPlaces at, IReadOnlyList<PatchFileJob> jobs, string what, string ledger, string source, DateTime now)
    {
        var set = step.Set!;
        foreach (var f in set.Where(f => f.Kept != null))
        {
            var kept = Path.Combine(at.BackupsDir, f.Kept!);
            AtomicFile.Copy(SetPath(step, f, at), kept);
            if (!FileIs(kept, f.Old)) throw new InvalidOperationException($"{Path.GetFileName(f.Rel)} has changed since the preview");
        }
        // the patch's own files first: the record says "written" only when they are
        foreach (var f in set.OrderBy(f => f.State))
        {
            var path = SetPath(step, f, at);
            if (!Holds(path, f.Old)) throw new InvalidOperationException($"{Path.GetFileName(f.Rel)} has changed since the preview");
            Put(step, f, path, jobs.First(j => j.State == f.State && j.Rel == f.Rel).Bytes);
            if (!Holds(path, f.New)) throw new IOException($"{path} reads back different from what was written");
        }
        var mod = set.Where(f => !f.State).ToList();
        if (step.Action != "remove") (step.NewId, step.NewSha) = (step.OldId, SetSha(mod.Select(f => (f.Rel, f.New))));
        Ledger.Append(ledger, [Ledger.Make(step.Action == "remove" ? "revert" : "patch", what, now, [.. mod.Select(f => SetPath(step, f, at))], [.. mod.Select(f => f.Old)],
            "the mods it was made from have changed", source, step.OldKept)]);
    }

    /// <summary>Writes one file whole, or takes it out with the folders it leaves empty.</summary>
    private static void Put(PatchStep step, PatchFile f, string path, byte[]? bytes)
    {
        if (bytes != null) { AtomicFile.WriteAllBytes(path, bytes); return; }
        if (File.Exists(path)) File.Delete(path);
        AtomicFile.WrittenForTest?.Invoke();
        if (!f.State) DropEmpty(step.ModDir, Path.GetDirectoryName(path)!);
    }

    private static void DropEmpty(string modDir, string from)
    {
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modDir));
        for (var d = Path.GetFullPath(from); d.Length >= top.Length && d.StartsWith(top, StringComparison.OrdinalIgnoreCase); d = Path.GetDirectoryName(d)!)
        {
            if (!Directory.Exists(d)) continue;
            if (Directory.EnumerateFileSystemEntries(d).Any()) break;
            Directory.Delete(d);
        }
    }

    /// <summary>MO2 writes a meta.ini into every folder it sees: one that is there again is as good as the old one.</summary>
    private static bool MetaAgain(PatchFile f, string path) => f is { State: false, New: null, Rel: "meta.ini" } && File.Exists(path);

    private static Block? SetBlocks(PatchStep s, PatchPlaces at)
    {
        if (s.Done && s.Set!.Any(f => ClosedSince(s, f, at))) return "you took a part of it out since, with its own Undo. Take the rest out the same way, then undo this refresh";
        // with another name its files are not where the record says: put back now, they would make a second folder, half of each
        if (!Directory.Exists(s.ModDir) && FolderStays(s, at))
            return new($"the mod folder '{Path.GetFileName(s.ModDir)}' is not there. If you gave it another name, give it this one again first", true) { NoFolder = true };
        var all = s.Set!.Where(f => !NotedStaying(s, f, at)).Select(f => FileBlock(s, f, at)).OfType<Block>().ToList();
        // what the player can move away comes first: only then is it known what stays for good
        return (all.Find(b => b.Moves), all.Find(b => !b.Moves)) switch { ({ } wait, { } stays) => new($"{wait.Why}. Also: {stays.Why}", true), var (wait, stays) => wait ?? stays };
    }

    /// <summary>The refresh left files in this mod folder, so a folder that is not there is the player's doing: it replaces a file, or an
    /// open record of this folder names one that it wrote or did not touch. The writer's own undo closes its record.</summary>
    private static bool FolderStays(PatchStep s, PatchPlaces at)
    {
        if (s.Action == "remove") return false;
        if (s.Set!.Any(f => f is { State: false, Old: not null, New: not null })) return true;
        var gone = s.Set!.Where(f => f is { State: false, New: null }).Select(f => Paths.Norm(f.Rel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return s.Set!.Find(f => f.State) is { } record && OpenNotes(s, SetPath(s, record, at)).Any(n => n.Files.Any(x => !gone.Contains(Paths.Norm(x.Rel))));
    }

    /// <summary>The writer's records of this mod folder that are open, beside the given one and with it.</summary>
    private static List<(string Path, List<(string Rel, string? Sha)> Files)> OpenNotes(PatchStep s, string record) => Path.GetDirectoryName(record) is { } dir && Directory.Exists(dir)
        ? [.. Directory.GetFiles(dir, "*.json").Select(p => (Path: p, Note: NoteAt(s.Kind, p))).Where(x => x.Note is { Closed: false } n &&
            Paths.Norm(Path.GetFullPath(n.ModDir)) == Paths.Norm(Path.GetFullPath(s.ModDir))).Select(x => (x.Path, x.Note!.Value.Files))] : [];

    /// <summary>Can an empty folder of that name close it: after a stop what is gone stays gone, and else only when nothing new was written.</summary>
    private static string IfDeleted(PatchStep s, Block b, bool stopped) => b.NoFolder && (stopped || s.Set!.All(f => f.State || f.New == null || f.Old == null))
        ? ". If you deleted it, make an empty folder with this name" : "";

    /// <summary>Why this one file cannot go back now, or null.</summary>
    private static Block? FileBlock(PatchStep s, PatchFile f, PatchPlaces at)
    {
        var (path, name) = (SetPath(s, f, at), Path.GetFileName(f.Rel));
        if (Holds(path, f.Old) || MetaAgain(f, path)) return null;
        if (!Holds(path, f.New))
        {
            if (f.New == null) return new($"there is a file {name} in its place again, made since; move it away first", true);
            return f.State ? "Concord's own record of it has changed since: it was undone or written again on its own"
                : WrittenSince(s, f, path, at) ?? $"{name} was changed after Concord wrote it (by you or another tool), or is gone";
        }
        return f.Kept != null && !FileIs(Path.Combine(at.BackupsDir, f.Kept), f.Old) ? "the patch before it is not in Concord's backups any more, or it was changed there" : null;
    }

    /// <summary>The writer's own record: is it taken out, the folder it is about, and its files with their hashes.</summary>
    private static (bool Closed, string ModDir, string Undo, List<(string Rel, string? Sha)> Files)? NoteAt(string kind, string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            return kind switch
            {
                "face" => Json.Read<FaceJournal>(file) is { } j ? (j.Undone, j.ModDir, $"concord darkface undo --mod \"{Path.GetFileName(j.ModDir)}\"", [.. j.Files.Select(f => (f.Rel, (string?)f.Hash))]) : null,
                "recipe" => Json.Read<RecipeJournal>(file) is { } j ? (j.Outcome != null, j.ModDir, $"concord recipe undo {j.Id} --apply", [.. j.Files.Select(f => (f.Rel, f.Hash))]) : null,
                _ => Json.Read<PuSession>(file) is { ModDir: { } dir } j ? (j.Outcome != null, dir, $"concord plugin undo {j.Id}", [(Path.GetFileName(j.Written), j.Sha)]) : null,
            };
        }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException) { return null; }
    }

    /// <summary>A record this refresh wrote, open then and taken out by its own undo since.</summary>
    private static bool ClosedSince(PatchStep s, PatchFile f, PatchPlaces at) => f is { State: true, New: not null } && SetPath(s, f, at) is var p &&
        !Holds(p, f.New) && !Holds(p, f.Old) && NoteAt(s.Kind, p) is { Closed: true };

    /// <summary>A record the refresh itself closed, because that part was not needed any more (or open again: its undo got that far).</summary>
    private static bool ClosedByRefresh(PatchStep s, PatchFile f, PatchPlaces at) => f is { State: true, New: not null, Kept: not null } && SetPath(s, f, at) is var p &&
        (Holds(p, f.Old) || Holds(p, f.New) && NoteAt(s.Kind, p) is { Closed: true });

    /// <summary>The player took this patch out with its own undo after the refresh. That holds: nothing of it comes back.</summary>
    private static bool TakenOut(PatchStep s, PatchPlaces at) => s is { Done: true, Set: not null } && s.Set.Any(f => ClosedSince(s, f, at)) &&
        s.Set.Where(f => f is { State: true, New: not null }).All(f => ClosedByRefresh(s, f, at) || NoteAt(s.Kind, SetPath(s, f, at)) is { Closed: true });

    /// <summary>What comes back of a patch the player took out: the records the refresh had closed, which their undo never touched, with their files.</summary>
    private static List<PatchFile> ClosedFiles(PatchStep s, PatchPlaces at)
    {
        HashSet<string> Of(IEnumerable<string> notes) => notes.SelectMany(p => NoteAt(s.Kind, p)?.Files ?? []).Select(x => Paths.Norm(x.Rel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = s.Set!.Where(f => ClosedSince(s, f, at)).ToList();
        var theirs = Of(taken.Select(f => SetPath(s, f, at)).Concat(taken.Where(f => f.Kept != null).Select(f => Path.Combine(at.BackupsDir, f.Kept!))));
        // the player repaired it again since: that one stays
        var last = taken.Select(f => Path.GetFileName(f.Rel)).Max(StringComparer.OrdinalIgnoreCase);
        if (last != null) theirs.UnionWith(OpenNotes(s, SetPath(s, taken[0], at)).Where(n => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(n.Path), last) > 0)
            .SelectMany(n => n.Files).Select(x => Paths.Norm(x.Rel)));
        var back = new List<PatchFile>();
        foreach (var record in s.Set!.Where(f => ClosedByRefresh(s, f, at)))
        {
            var rels = Of([Path.Combine(at.BackupsDir, record.Kept!)]);
            var files = s.Set!.Where(f => !f.State && Paths.Norm(f.Rel) is var r && rels.Contains(r) && !theirs.Contains(r) && !back.Contains(f)).ToList();
            if (files.Count > 0) back.AddRange([record, .. files]);
        }
        return back;
    }

    private static Block? ClosedBlock(PatchStep s, PatchPlaces at) => ClosedFiles(s, at).Select(f => FileBlock(s, f, at)).OfType<Block>().OrderByDescending(b => b.Moves).FirstOrDefault();

    private static string CannotComeBack(Block b) => $"you took a part of it out since, with its own Undo, and that part stays out. The rest cannot come back: {b.Why}";

    private static string TakenOutWords(PatchStep s, PatchPlaces at) => ClosedFiles(s, at).Count == 0 ? "you took it out since, with its own Undo, so nothing of it comes back"
        : "you took a part of it out since, with its own Undo, and that part stays out. The part the refresh took out comes back";

    /// <summary>Did Concord itself write this file again after the refresh.</summary>
    private static string? WrittenSince(PatchStep s, PatchFile f, string path, PatchPlaces at)
    {
        if (s.Set!.Find(x => x.State) is not { } record || Path.GetDirectoryName(SetPath(s, record, at)) is not { } dir || !Directory.Exists(dir) || Ledger.Sha256(path) is not { } now) return null;
        foreach (var file in Directory.GetFiles(dir, "*.json").OrderDescending(StringComparer.Ordinal))
            if (NoteAt(s.Kind, file) is { Closed: false } n && Paths.Norm(Path.GetFullPath(n.ModDir)) == Paths.Norm(Path.GetFullPath(s.ModDir)) && n.Files.Any(x => Paths.Norm(x.Rel) == Paths.Norm(f.Rel) && Same(x.Sha, now)))
                return $"Concord wrote {Path.GetFileName(f.Rel)} again since. Take that back first ('{n.Undo}')";
        return null;
    }

    /// <summary>For a stopped refresh: a file that cannot go back stays, and the others do go back. Both files of one person's
    /// face stay together. Null: none can go back alone.</summary>
    private static List<PatchFile>? Staying(PatchStep s, PatchPlaces at)
    {
        if (s.Set == null || Work.Workspace.Elsewhere(at.StateDir, s.ModDir) != null) return null;
        var stay = s.Set.Where(f => FileBlock(s, f, at) != null).ToList();
        if (stay.Any(f => f.State && !NotedStaying(s, f, at))) return null;
        // all written and a kept file is lost: the new files and their record still belong together, and its own undo works.
        // Only a face record can be told what stays (NoteStaying)
        if (stay.Any(f => !f.State && Holds(SetPath(s, f, at), f.New)) && (s.Kind != "face" || s.Set.All(f => Holds(SetPath(s, f, at), f.New)))) return null;
        if (s.Kind == "face")
        {
            var people = stay.Select(f => DarkFace.NpcOf(f.Rel)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            stay = [.. s.Set.Where(f => stay.Contains(f) || !f.State && DarkFace.NpcOf(f.Rel) is { } id && people.Contains(id))];
        }
        return stay;
    }

    /// <summary>A record an undo has begun to note the staying files in (NoteStaying): neither the old nor the new one any more.</summary>
    private static bool NotedStaying(PatchStep s, PatchFile f, PatchPlaces at) => s.Noting && f is { State: true, Old: not null } && SetPath(s, f, at) is var p &&
        !Holds(p, f.Old) && !Holds(p, f.New) && NoteAt(s.Kind, p) is { Closed: false };

    /// <summary>The skin that stays with a changed head is still Concord's: the record from before gets its hash, so its own undo knows it.</summary>
    private static void NoteStaying(PatchStep s, PatchPlaces at, List<PatchFile> stay)
    {
        var kept = stay.Where(f => f.New != null && f.Old != null && Holds(SetPath(s, f, at), f.New)).ToList();
        if (s.Kind != "face" || kept.Count == 0) return;
        foreach (var path in s.Set!.Where(f => f is { State: true, Old: not null }).Select(f => SetPath(s, f, at)))
        {
            if (Json.Read<FaceJournal>(path) is not { } j) continue;
            var files = j.Files.Select(x => kept.Find(k => Paths.Norm(k.Rel) == Paths.Norm(x.Rel) && Same(k.Old, x.Hash)) is { } k ? x with { Hash = k.New! } : x).ToList();
            if (!files.SequenceEqual(j.Files)) Json.Write(path, j with { Files = files });
        }
    }

    private const string RestGoesBack = ". The other files of this patch go back";

    private static void SetBack(PatchStep s, PatchPlaces at, string source, DateTime now, List<PatchFile>? stay = null)
    {
        if (stay == null && SetBlocks(s, at) is { } no) throw new InvalidOperationException(no.Why);
        foreach (var f in s.Set!) AtomicFile.CleanLeftovers(SetPath(s, f, at));
        var back = s.Set.Where(f => stay?.Contains(f) != true && SetPath(s, f, at) is var p && !Holds(p, f.Old) && !MetaAgain(f, p)).ToList();
        // a stop before a new file's first byte can leave its folder, empty, also beside files that go back now
        void Folders()
        {
            foreach (var f in s.Set!.Where(f => f is { State: false, Old: null })) DropEmpty(s.ModDir, Path.GetDirectoryName(SetPath(s, f, at))!);
        }
        if (back.Count == 0) { Folders(); return; }
        OneEntry(at, ledger =>
        {
            foreach (var f in back.OrderByDescending(f => f.State))
            {
                var path = SetPath(s, f, at);
                Put(s, f, path, f.Kept == null ? null : File.ReadAllBytes(Path.Combine(at.BackupsDir, f.Kept)));
                if (!Holds(path, f.Old)) throw new InvalidOperationException("the patch before it could not be brought back");
            }
            var mod = back.Where(f => !f.State).ToList();
            Ledger.Append(ledger, [Ledger.Make("patch", $"'{Path.GetFileName(s.ModDir)}' is as it was before the refresh: {mod.Count} file(s) put back", now,
                [.. mod.Select(f => SetPath(s, f, at))], [.. mod.Select(f => f.New)], "the refresh was undone or not written", source, null)]);
        }, "patch", () => "");
        Folders();
    }
}
