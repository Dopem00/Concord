using System.Security.Cryptography;
using System.Text;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Xfix;

namespace Concord.Core.Update;

/// <summary>One plugin-update write: where it went (a new mod folder with the patch, or our copy in place with its
/// backup), the sha256 as written, the FormID map rows it added (in place), the read-back, the ledger entry, and the
/// undo (Outcome "undone ...").</summary>
public sealed class PuSession
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public string Mode { get; set; } = "patch";
    /// <summary>Our copy: its file name, its path, and the MO2 mod it is in.</summary>
    public string Plugin { get; set; } = "";
    public string Target { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Update { get; set; } = "";
    /// <summary>The file written (the patch, or our copy in place) and its sha256 as written; OldSha: our copy before.</summary>
    public string Written { get; set; } = "";
    public string Sha { get; set; } = "";
    public string OldSha { get; set; } = "";
    public string? ModDir { get; set; }
    public string? Backup { get; set; }
    public string? Map { get; set; }
    public string? MapBackup { get; set; }
    public string? MapSha { get; set; }
    public int Updated { get; set; }
    public int Added { get; set; }
    public List<string> FormIds { get; set; } = [];
    public List<string> ReadBack { get; set; } = [];
    public string? LedgerId { get; set; }
    /// <summary>The ledger entry of the undo.</summary>
    public string? UndoLedgerId { get; set; }
    public string? Outcome { get; set; }
    public string? Kept { get; set; }
    /// <summary>What the patch was made from besides our copy, for "My Concord patches" (null before 0.2.5, and for an update in
    /// place): the new plugin's sha256, the old one and the FormID map with theirs, and whether the light flag was asked for.</summary>
    public PuSource? From { get; set; }
    /// <summary>The Concord process at work on it, on record before anything is written and gone when it was done.</summary>
    public int? Writing { get; set; }
}

/// <summary>The files a patch was made from, as they were.</summary>
public sealed class PuSource
{
    public string UpdateSha { get; set; } = "";
    public string? Old { get; set; }
    public string? OldSha { get; set; }
    public string? Map { get; set; }
    public string? MapSha { get; set; }
    public bool Esl { get; set; }
}

/// <summary>The write half of the plugin update on the user's files: refused while MO2 or the game runs; our copy's file
/// must still be the one the plan read; the patch goes into a NEW mod folder in MO2's mods ("Concord - Plugin update
/// &lt;plugin&gt;"), in place only on the user's consent with a backup of our copy (and of the map) first; every write is read
/// back against the plan and taken back at once when it does not match; a ledger entry (kind patch) and a session file
/// (state\plugupd-changes) for the undo.</summary>
public static class PluginUpdateApply
{
    public const string FolderPrefix = "Concord - Plugin update ";
    public const string ManifestName = "concord-plugupd.json";

    public static string SessionsDir(string stateDir) => Path.Combine(stateDir, "plugupd-changes");

    public static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    /// <summary>The mod folder and plugin name of a new patch for our copy: "Concord - Plugin update X.esp" holding
    /// "X - Concord update.esp", numbered (2, 3, ...) while an earlier one is still in MO2's mods or the name is taken.</summary>
    public static (string Folder, string Plugin) PatchNames(string oursName, string modsDir, Func<string, bool> pluginTaken)
    {
        var stem = Path.GetFileNameWithoutExtension(oursName) + " - Concord update";
        for (var i = 1; ; i++)
        {
            var folder = FolderPrefix + oursName + (i > 1 ? $" {i}" : "");
            var plugin = stem + (i > 1 ? $" {i}" : "") + ".esp";
            if (!Directory.Exists(Path.Combine(modsDir, folder)) && !pluginTaken(plugin)) return (folder, plugin);
        }
    }

    private static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = new[] { "SkyrimSE", "SkyrimVR", "SkyrimSELauncher", "skse64_loader", "sksevr_loader", "ModOrganizer" }.Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first: " +
                                                "MO2 does not see a mod folder made while it runs, and the game holds the plugins.");
    }

    /// <summary>Writes the plan. modsDir: MO2's mods folder (patch mode). Throws InvalidOperationException with what to do
    /// when it refuses, or when a write or the read-back fails: then what was written is taken back at once. The session is
    /// saved before the first write, so a stop half way can still be undone.</summary>
    public static PuSession Apply(PluginUpdate.Inputs x, PuPlan plan, string mod, string modsDir, string stateDir, string backupsDir,
        string ledgerFile, ISet<string> running, string source, DateTime now)
    {
        RefuseWhileRunning(running, "written");
        if (plan.Bytes.Length == 0) throw new InvalidOperationException("nothing to write: " + string.Join("; ", plan.Notes.DefaultIfEmpty("no record to write")));
        var target = x.Ours.Path;
        var oldSha = Sha(x.Ours.Bytes);
        if (!File.Exists(target) || Sha(File.ReadAllBytes(target)) != oldSha)
            throw new InvalidOperationException($"{target} changed since it was read: run the dry run again");
        var s = new PuSession
        {
            Id = now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4], When = now.ToString("s"), Mode = plan.Mode,
            Plugin = x.Ours.Name, Target = target, Mod = mod, Update = x.New.Path, OldSha = oldSha,
            Updated = plan.Writes.Count(w => w.Status == "stale"), Added = plan.Writes.Count(w => w.Status == "missing"),
            FormIds = plan.Writes.Select(w => w.FormId).ToList(),
        };
        var keep = Path.Combine(backupsDir, "plugupd", s.Id);
        byte[]? newMap = null;
        if (plan.Mode == "patch")
        {
            s.ModDir = Path.Combine(modsDir, PatchFolderFor(plan.Output, x.Ours.Name));
            s.From = new PuSource
            {
                UpdateSha = Sha(x.New.Bytes), Old = x.Old?.Path, OldSha = x.Old == null ? null : Sha(x.Old.Bytes), Map = x.MapPath,
                MapSha = x.MapPath == null ? null : Sha(File.ReadAllBytes(x.MapPath)), Esl = plan.Esl,
            };
            if (Directory.Exists(s.ModDir)) throw new InvalidOperationException($"{s.ModDir} is there already: run the dry run again (it picks a new name)");
            s.Written = Path.Combine(s.ModDir, plan.Output);
        }
        else
        {
            s.Written = target;
            s.Backup = Path.Combine(keep, x.Ours.Name);
            if (plan.MapRows.Count > 0 && x.MapPath != null)
            {
                // the rows go below the map's own bytes: its encoding stays
                s.Map = x.MapPath;
                s.MapBackup = Path.Combine(keep, Path.GetFileName(x.MapPath));
                var text = Util.LiveFile.Read(s.Map, out var encoding);
                newMap = Util.LiveFile.Encode(text + (text.Length > 0 && !text.EndsWith('\n') ? "\n" : "") + string.Join("\n", plan.MapRows) + "\n", encoding, plan.MapRows)
                    ?? throw new InvalidOperationException($"nothing written: the FormID map {s.Map} is in an old Windows encoding and a new row has letters Concord cannot safely write there. Save the map as UTF-8 first");
                s.MapSha = Sha(newMap);
            }
        }
        s.Sha = Sha(plan.Bytes);
        var session = Path.Combine(SessionsDir(stateDir), s.Id + ".json");
        try
        {
            // one stopped before anything was written: what this one writes is not that one's
            foreach (var old in Changes(stateDir).Where(o => o.Writing != null && o.Outcome == null && HalfDone(o) == null))
            {
                (old.Outcome, old.Writing) = (LinkFix.NeverWritten, null);
                Json.Write(FileOf(stateDir, old.Id), old);
            }
            s.Writing = Environment.ProcessId;
            Json.Write(session, s);
            var what = Write(x, plan, s, keep, newMap, now);
            var files = new List<string> { s.Written };
            var olds = new List<string?> { plan.Mode == "patch" ? null : oldSha };
            if (s.Map != null) { files.Add(s.Map); olds.Add(s.MapBackup != null ? Ledger.Sha256(s.MapBackup) : null); }
            var entry = Ledger.Make("patch", what, now, files, olds, $"the mod's update ({Path.GetFileName(x.New.Path)}) changed records our copy of {x.Ours.Name} keeps",
                source, s.Backup != null ? keep : null);
            Ledger.Append(ledgerFile, [entry]);
            s.LedgerId = entry.Id;
            s.Writing = null;
            Json.Write(session, s);
            return s;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            string back;
            try { back = TakeBack(s, keep); }
            catch (Exception b) when (b is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"the update stopped half way ({e.Message}) and could not be taken back now ({b.Message}). " +
                                                    $"Close the program that uses the file, then run 'concord plugin undo {s.Id}'. The backup is in {keep}.");
            }
            if (File.Exists(session)) File.Delete(session);
            throw new InvalidOperationException($"not written: {e.Message.TrimEnd('.')}. {back}");
        }
    }

    /// <summary>Takes a write that failed back: the new mod folder moves out of MO2's mods, or our copy and the map come back
    /// from their backups. Returns what it did.</summary>
    private static string TakeBack(PuSession s, string keep)
    {
        if (s.Mode == "patch")
        {
            if (!Directory.Exists(s.ModDir)) return "Nothing changed.";
            SafeMove.Folder(s.ModDir, Path.Combine(keep, Path.GetFileName(s.ModDir)));
            return $"The folder is out of MO2's mods again, kept in {keep}.";
        }
        if (File.Exists(s.Backup)) PutBack(s.Backup, s.Target, s.OldSha);
        if (s.Map != null && File.Exists(s.MapBackup)) PutBack(s.MapBackup, s.Map, Ledger.Sha256(s.MapBackup));
        return $"{s.Plugin}{(s.Map != null ? " and the FormID map are" : " is")} as before. The backup is {s.Backup}.";
    }

    /// <summary>The backup back in place, unless the file holds its bytes already.</summary>
    private static void PutBack(string backup, string target, string? sha)
    {
        if (!File.Exists(target) || Ledger.Sha256(target) != sha) AtomicFile.Copy(backup, target);
    }

    /// <summary>The writes of one update, each read back; throws when one does not hold. Returns the ledger's line.</summary>
    private static string Write(PluginUpdate.Inputs x, PuPlan plan, PuSession s, string keep, byte[]? newMap, DateTime now)
    {
        if (plan.Mode == "patch")
        {
            var dir = s.ModDir!;
            Directory.CreateDirectory(dir);
            UdrPatchWriter.Write(s.Written, plan.Bytes);
            var written = File.ReadAllBytes(s.Written);
            var (problems, passed) = PluginUpdate.Verify(written, plan);
            s.ReadBack = [.. passed, .. problems.Select(p => "PROBLEM: " + p)];
            if (problems.Count > 0 || s.Sha != Sha(written))
                throw new InvalidOperationException($"the patch does not read back as planned ({string.Join("; ", problems.DefaultIfEmpty("its bytes differ"))})");
            AtomicFile.WriteAllText(Path.Combine(dir, ManifestName), Json.Serialize(s));
            AtomicFile.WriteAllText(Path.Combine(dir, "meta.ini"),
                $"[General]\nmodid=0\nversion={now:yyyy.MM.dd}\ninstalled=true\ncomments=Made by Concord: {plan.Writes.Count} record(s) of {x.Ours.Name} ({s.Mod}) " +
                $"brought up to {Path.GetFileName(x.New.Path)}. Load {plan.Output} right after {x.Ours.Name}. 'concord plugin undo {s.Id}' takes it away.\n",
                new UTF8Encoding(false));
            return $"plugin update patch {plan.Output} in the new mod folder '{Path.GetFileName(dir)}': {s.Updated} record(s) of {x.Ours.Name} updated, " +
                   $"{s.Added} added, from {Path.GetFileName(x.New.Path)}; not on in MO2 yet";
        }
        else
        {
            Directory.CreateDirectory(keep);
            File.WriteAllBytes(s.Backup!, x.Ours.Bytes);
            if (s.Map != null) AtomicFile.Copy(s.Map, s.MapBackup!);
            AtomicFile.WriteAllBytes(s.Target, plan.Bytes);
            var back = File.ReadAllBytes(s.Target);
            var (problems, passed) = PluginUpdate.Verify(back, plan);
            s.ReadBack = [.. passed, .. problems.Select(p => "PROBLEM: " + p)];
            if (problems.Count > 0 || s.Sha != Sha(back))
                throw new InvalidOperationException($"{x.Ours.Name} does not read back as planned ({string.Join("; ", problems.DefaultIfEmpty("its bytes differ"))})");
            if (s.Map != null)
                try { AtomicFile.WriteAllBytes(s.Map, newMap!); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new InvalidOperationException($"the FormID map {s.Map} cannot be written ({e.Message.TrimEnd('.')})"); }
            return $"plugin update in place: {x.Ours.Name} ({s.Mod}) rewritten with {s.Updated} record(s) updated and {s.Added} added from " +
                   $"{Path.GetFileName(x.New.Path)}{(s.Map != null ? $", {plan.MapRows.Count} row(s) added to the FormID map" : "")}";
        }
    }

    /// <summary>The mod folder a patch named plugin goes into (the number of the plugin's name carried over).</summary>
    public static string PatchFolderFor(string patchPlugin, string oursName)
    {
        var stem = Path.GetFileNameWithoutExtension(patchPlugin);
        var m = System.Text.RegularExpressions.Regex.Match(stem, @" (\d+)$");
        return FolderPrefix + oursName + (m.Success ? " " + m.Groups[1].Value : "");
    }

    public static List<PuSession> Changes(string stateDir)
    {
        var dir = SessionsDir(stateDir);
        if (!Directory.Exists(dir)) return [];
        var list = new List<PuSession>();
        foreach (var f in Directory.GetFiles(dir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
            try { if (Json.Read<PuSession>(f) is { } s) list.Add(s); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        return list;
    }

    public static string FileOf(string stateDir, string id) => Path.Combine(SessionsDir(stateDir), id + ".json");

    /// <summary>What a stop left half done of this update, in plain words; null when nothing is.</summary>
    public static string? HalfDone(PuSession s)
    {
        if (s.Writing == null || s.Outcome != null) return null;
        if (s.Mode == "patch")
            return Directory.Exists(s.ModDir) ? $"Concord was stopped while it wrote the plugin update patch '{Path.GetFileName(s.ModDir)}'. Its mod folder is there and may not be whole" : null;
        return File.Exists(s.Written) && Ledger.Sha256(s.Written) == s.Sha
            ? $"Concord was stopped while it brought {s.Plugin} up to date. The plugin is the new one{(s.Map != null ? ", the FormID map may still be the old one" : "")}" : null;
    }

    /// <summary>The write to take back, checked: known, not undone yet, its file still as Concord wrote it, its backup there.
    /// running: the programs an undo refuses beside (null: a preview, which changes nothing).</summary>
    private static PuSession Undoable(string stateDir, string id, ISet<string>? running)
    {
        var file = Path.Combine(SessionsDir(stateDir), id + ".json");
        var s = File.Exists(file) ? Json.Read<PuSession>(file) : null;
        if (s == null) throw new InvalidOperationException($"no plugin update {id} in this workspace ('concord plugin changes' lists them)");
        if ((Work.Workspace.Elsewhere(stateDir, s.Written) ?? Work.Workspace.Elsewhere(stateDir, s.Map, otherMo2Only: true)) is { } far) throw new InvalidOperationException($"plugin update {id} cannot be undone: {far}");
        if (running != null) RefuseWhileRunning(running, "undone");
        if (s.Outcome != null) throw new InvalidOperationException($"plugin update {id} was {s.Outcome} already");
        if (s.Mode == "patch" && HalfDone(s) != null && !File.Exists(s.Written)) return s;   // the folder alone
        if (!File.Exists(s.Written)) throw new InvalidOperationException($"{s.Written} is gone (moved or removed by hand)");
        // in place and as before already: the write or an earlier undo stopped half way, the rest can still be finished
        if (Ledger.Sha256(s.Written) is var sha && sha != s.Sha && !(s.Mode != "patch" && sha == s.OldSha))
            throw new InvalidOperationException($"{Path.GetFileName(s.Written)} changed since Concord wrote it (another tool?): undo would throw that away; put it back by hand" +
                                                (s.Backup != null ? $" from {s.Backup}" : ""));
        if (s.Mode != "patch" && (s.Backup == null || !File.Exists(s.Backup))) throw new InvalidOperationException($"the backup of {s.Plugin} is gone: nothing to put back");
        return s;
    }

    /// <summary>What an undo would do, in plain words; nothing changes. The same checks as the undo itself, except that MO2
    /// and the game may still run.</summary>
    public static List<string> PreviewUndo(string stateDir, string id)
    {
        var s = Undoable(stateDir, id, null);
        return
        [
            "Preview: nothing has changed yet. " + (s.Mode == "patch"
                ? $"Undo {id}: move the mod folder '{Path.GetFileName(s.ModDir)}' out of MO2's mods into Concord's backups (nothing is deleted)."
                : $"Undo {id}: put {s.Plugin} back from its backup {s.Backup}{(s.Map != null ? ", and the FormID map when nothing changed it since" : "")}."),
            $"  run it: concord plugin undo {id}  (MO2 and the game closed)",
        ];
    }

    /// <summary>Takes a write back. Patch: its mod folder moves into the backups (nothing deleted). In place: our copy
    /// comes back from its backup, and the map from its own. Refused while MO2 or the game runs, and when the written file
    /// changed since (another tool's work would be lost).</summary>
    public static PuSession Undo(string stateDir, string backupsDir, string ledgerFile, string id, ISet<string> running, string source, DateTime now)
    {
        var s = Undoable(stateDir, id, running);
        string what;
        var files = new List<string>();
        var olds = new List<string?>();
        if (s.Mode == "patch")
        {
            var kept = Path.Combine(backupsDir, "plugupd", s.Id, "undone", Path.GetFileName(s.ModDir!));
            try { SafeMove.Folder(s.ModDir!, kept); }
            catch (IOException e) { throw new InvalidOperationException($"nothing undone: {e.Message}", e); }
            s.Kept = kept;
            what = $"undo plugin update {id}: the mod folder '{Path.GetFileName(s.ModDir)}' moved out of MO2's mods into {kept}";
            files.Add(Path.Combine(kept, Path.GetFileName(s.Written)));
            olds.Add(s.Sha);
        }
        else
        {
            try { PutBack(s.Backup!, s.Target, s.OldSha); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { throw new InvalidOperationException($"nothing undone: {s.Target} cannot be written ({e.Message.TrimEnd('.')}). Close the program that uses it, then run this undo again"); }
            files.Add(s.Target);
            olds.Add(s.Sha);
            var mapNote = "";
            if (s.Map != null && s.MapBackup != null && File.Exists(s.MapBackup))
            {
                if (File.Exists(s.Map) && Ledger.Sha256(s.Map) == s.MapSha)
                {
                    try { AtomicFile.Copy(s.MapBackup, s.Map); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        throw new InvalidOperationException($"{s.Plugin} is back, but the FormID map {s.Map} cannot be written ({e.Message.TrimEnd('.')}). " +
                                                            "Close the program that uses it, then run this undo again to finish it");
                    }
                    files.Add(s.Map);
                    olds.Add(s.MapSha);
                    mapNote = " and the FormID map";
                }
                else if (File.Exists(s.Map) && Ledger.Sha256(s.Map) == Ledger.Sha256(s.MapBackup)) mapNote = " (the FormID map is as before)";
                else mapNote = $"; the FormID map changed since, so it is left as it is (its old copy: {s.MapBackup})";
            }
            s.Kept = s.Backup;
            what = $"undo plugin update {id}: {s.Plugin} put back from its backup{mapNote}";
        }
        var entry = Ledger.Make("revert", what, now, files, olds, "undo of a Concord plugin update", source, s.Kept);
        Ledger.Append(ledgerFile, [entry]);
        s.UndoLedgerId = entry.Id;
        s.Outcome = $"undone {now:s}";
        s.Writing = null;
        Json.Write(Path.Combine(SessionsDir(stateDir), id + ".json"), s);
        return s;
    }
}
