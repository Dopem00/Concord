using System.Text;
using System.Text.Json;
using Concord.Core.Mo2;

namespace Concord.Core.Setup;

/// <summary>`concord connect mo2 --part button --instance DIR [--dry-run] [--undo] [--yes]`: the Concord button in Mod
/// Organizer's Tools menu (companion-mo2\concord, shipped beside concord.exe as mo2-plugin\concord). Copies those files to
/// Mod Organizer's plugins\concord with a note that says where Concord's window is. Never touches a file it did not write:
/// a plugins\concord folder it has no record of is left alone, and so is a file changed since. Undo removes its own files,
/// Python's compiled copies of them, and the folder when nothing else is in it.</summary>
public static class Mo2Button
{
    public const string Part = "button";
    public const string Note = "concord_window.json";
    public const string Restart = "Mod Organizer reads its plugins only when it starts: if it is open, close it and start it again";

    /// <summary>The plugin's files beside this concord.exe.</summary>
    public static string Source => Path.Combine(AppContext.BaseDirectory, "mo2-plugin", "concord");

    public sealed record Where(string? Mo2, string How, IReadOnlyList<string> Looked)
    {
        public string? Folder => Mo2 != null ? Path.Combine(Mo2, "plugins", "concord") : null;
    }

    private sealed class FileRecord
    {
        public List<string[]> Files { get; set; } = [];  // [path, sha256], and while an update runs also the sha256 of the new one
        public List<string> Dirs { get; set; } = [];
    }

    public static Where Find(Instance inst, AppEnv env, IEnumerable<string?>? running = null)
    {
        var (dir, how, looked) = ToolChecks.Mo2Dir(inst, env.LocalAppData, running);
        return new Where(dir, how, looked);
    }

    private static string Key(string folder) => "mo2:button:" + Path.GetFullPath(folder).ToLowerInvariant();
    private static FileRecord? Record(AppEnv env, string folder) => Connect.LoadRecord(env, Key(folder))?.Deserialize<FileRecord>(Util.Json.Options);

    /// <summary>What the folder should hold: (path, bytes).</summary>
    private static List<(string To, byte[] Bytes)> Plan(string folder, string source, string windowExe) =>
    [
        .. Directory.GetFiles(source).Order(StringComparer.OrdinalIgnoreCase).Select(f => (Path.Combine(folder, Path.GetFileName(f)), File.ReadAllBytes(f))),
        (Path.Combine(folder, Note), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { window = windowExe }))),
    ];

    /// <summary>none | ok | old (Concord's, from another version or another Concord folder) | edited | theirs (not copied by
    /// Concord).</summary>
    public static string State(AppEnv env, string folder, string source, string windowExe)
    {
        var there = Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
        if (Record(env, folder) is not { } rec) return there ? "theirs" : "none";
        if (!there) return "none";
        if (rec.Files.Any(f => Changed(f))) return "edited";
        return Plan(folder, source, windowExe).All(p => File.Exists(p.To) && Even(File.ReadAllBytes(p.To)).SequenceEqual(Even(p.Bytes))) ? "ok" : "old";
    }

    /// <summary>With the same line ends: the zip and a build of one's own differ in nothing else.</summary>
    private static byte[] Even(byte[] text) => [.. text.Where((b, i) => b != '\r' || i + 1 == text.Length || text[i + 1] != '\n')];

    private static bool Changed(string[] f) => File.Exists(f[0]) && !f[1..].Contains(Connect.Sha(File.ReadAllBytes(f[0])));

    /// <param name="source">the plugin's files (Source)</param>
    /// <param name="windowExe">ConcordDesktop.exe, the program the button starts</param>
    public static ConnectResult Run(bool undo, bool dryRun, bool yes, AppEnv env, Where at, string source, string windowExe)
    {
        var r = new ConnectResult { App = "mo2", Part = Part, Action = undo ? "undo" : "add", DryRun = dryRun || !yes };
        if (at.Folder is not { } folder)
            return Connect.Done(r, "unavailable", 2, $"Concord could not find Mod Organizer's own folder (looked: {string.Join("; ", at.Looked)}): start Mod Organizer once, then try again");
        r.File = folder;
        try
        {
            Connect.Begin(r, env, undo ? "taking its button out of Mod Organizer" : "adding its button to Mod Organizer", $"concord connect mo2 --part {Part}{(undo ? " --undo" : "")} --yes");
            r = undo ? Undo(r, env, folder) : Add(r, env, folder, source, windowExe);
            Connect.End(r, env);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Connect.Done(r, "failed", 1, $"Windows did not let Concord write in {folder}: {e.Message}");
        }
        if (!dryRun && !yes && r.State == "dry-run")
        {
            r.State = "needs-yes";
            r.Exit = 2;
            r.Message += " - nothing changed: add --yes to make this change";
        }
        return r;
    }

    private static ConnectResult Add(ConnectResult r, AppEnv env, string folder, string source, string windowExe)
    {
        if (!File.Exists(Path.Combine(source, "__init__.py"))) return Connect.Done(r, "unavailable", 2, $"the button's files are not beside concord.exe: {source}");
        if (!File.Exists(windowExe)) return Connect.Done(r, "unavailable", 2, $"the button opens Concord's window, which is not here: {windowExe}");
        switch (State(env, folder, source, windowExe))
        {
            case "ok": return Connect.Done(r, "already", 0, $"the Concord button is in Mod Organizer already ({folder}). {Restart}");
            case "theirs": return Connect.Done(r, "exists-outside", 2, $"{folder} is there already and was not copied by this Concord: left as it is");
            case "edited": return Connect.Done(r, "edited", 2, $"a file in {folder} was changed since Concord copied it: left as it is. Remove takes out the unchanged ones");
        }
        var plan = Plan(folder, source, windowExe);
        foreach (var (to, _) in plan) r.Changes.Add(new("copy", to, Path.GetFileName(to) == Note ? "where Concord's window is" : "the button's own file"));
        if (r.DryRun) return Connect.Done(r, "dry-run", 0, $"would copy {plan.Count} files to {folder}. {Restart}");

        var old = Record(env, folder);
        var record = new FileRecord { Dirs = old?.Dirs ?? [], Files = [.. plan.Select(p => new[] { p.To, Connect.Sha(p.Bytes) })] };
        for (var d = folder; d != null && !Directory.Exists(d); d = Path.GetDirectoryName(d)) record.Dirs.Add(d);
        // a file an older version had and this one has not
        var gone = (old?.Files ?? []).Where(f => record.Files.All(n => !n[0].Equals(f[0], StringComparison.OrdinalIgnoreCase))).ToList();
        // on record before anything is written, with both versions of each file: whatever a stop leaves is known as Concord's
        Connect.SaveRecord(env, Key(folder), JsonSerializer.SerializeToNode(new FileRecord
        {
            Dirs = record.Dirs,
            Files = [.. record.Files.Select(f => f.Concat((old?.Files ?? []).Where(o => o[0].Equals(f[0], StringComparison.OrdinalIgnoreCase)).SelectMany(o => o[1..])).ToArray()), .. gone],
        }, Util.Json.Options));
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var (to, bytes) in plan) Util.AtomicFile.WriteAllBytes(to, bytes);
            foreach (var f in gone) File.Delete(f[0]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a first copy that stopped half way goes away again; an update keeps the record of both versions
            if (old == null)
            {
                Clear(record, [.. record.Files.Select(f => f[0]).Where(File.Exists)]);
                Connect.SaveRecord(env, Key(folder), null);
                r.State = "failed";
                Connect.End(r, env);
            }
            throw;
        }
        Connect.SaveRecord(env, Key(folder), JsonSerializer.SerializeToNode(record, Util.Json.Options));
        return Connect.Done(r, "added", 0, $"copied {plan.Count} files to {folder}. {Restart}; then Tools > Concord opens this window");
    }

    private static ConnectResult Undo(ConnectResult r, AppEnv env, string folder)
    {
        if (Record(env, folder) is not { } rec)
            return Directory.Exists(folder)
                ? Connect.Done(r, "exists-outside", 2, $"{folder} was not copied by this Concord: left as it is")
                : Connect.Done(r, "not-added", 0, "the Concord button is not in Mod Organizer; nothing to remove");
        if (!r.DryRun) foreach (var f in rec.Files) Util.AtomicFile.CleanLeftovers(f[0]);
        var changed = rec.Files.Where(Changed).ToList();
        var mine = rec.Files.Except(changed).Select(f => f[0]).Where(File.Exists).ToList();
        // Python's compiled copies of these files, and of no other
        var cache = Path.Combine(folder, "__pycache__");
        if (Directory.Exists(cache))
            mine.AddRange(mine.Where(f => f.EndsWith(".py", StringComparison.OrdinalIgnoreCase)).ToList()
                .SelectMany(f => Directory.GetFiles(cache, Path.GetFileNameWithoutExtension(f) + ".*.pyc")));
        foreach (var f in mine) r.Changes.Add(new("delete", f, f.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ? "made by Python from Concord's file" : "copied by Concord"));
        r.Notes.AddRange(changed.Select(c => $"changed since Concord copied it, left in place: {c[0]}"));
        if (r.DryRun) return Connect.Done(r, "dry-run", 0, $"would remove {mine.Count} files from {folder}");
        Clear(rec, mine);
        // a changed file is the user's own from now on
        Connect.SaveRecord(env, Key(folder), null);
        return Connect.Done(r, "removed", 0,
            $"removed the Concord button from Mod Organizer{(changed.Count > 0 ? $"; {changed.Count} changed files left in place" : "")}. If Mod Organizer is open, the button goes away when you start it again");
    }

    private static void Clear(FileRecord rec, IReadOnlyList<string> files)
    {
        foreach (var f in files) File.Delete(f);
        var dirs = files.Select(f => Path.GetDirectoryName(f)!).Where(d => Path.GetFileName(d) == "__pycache__").Concat(rec.Dirs)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(d => d.Length);
        foreach (var d in dirs)
            if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
    }

    /// <summary>The setup checklist's row, or null when this copy of Concord has no button or no window (the command line
    /// alone).</summary>
    public static ChecklistRow? Row(Where at, AppEnv env, string source, string windowExe)
    {
        if (!File.Exists(Path.Combine(source, "__init__.py")) || !File.Exists(windowExe)) return null;
        string status, detail;
        string? action = "connect mo2 --part button";
        if (at.Folder is not { } folder)
            (status, detail, action) = ("missing", "Concord could not find Mod Organizer's own folder; start Mod Organizer once, then Check again", null);
        else
        {
            try
            {
                (status, detail, action) = State(env, folder, source, windowExe) switch
                {
                    "ok" => ("ok", $"Tools > Concord in Mod Organizer ({folder}). {Restart}", action),
                    "old" => ("warn", $"{folder} is from another copy or version of Concord", action),
                    "edited" => ("warn", $"a file in {folder} was changed since Concord copied it", action + " --undo"),
                    "theirs" when File.Exists(Path.Combine(folder, "button.py")) => ("ok", $"{folder}, not copied by this Concord", null),
                    "theirs" => ("warn", $"{folder} holds other files: Concord leaves that folder as it is", null),
                    _ => ("missing", "not added", action),
                };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { (status, detail, action) = ("warn", $"could not read {folder}: {e.Message}", null); }
        }
        return new ChecklistRow("mo2_button", "suggested", "concord", ["ai", "solo"], "A Concord button in Mod Organizer", status, detail,
            "Tools > Concord in Mod Organizer opens this window for the list you have open there", Action: action, Part: Part);
    }
}
