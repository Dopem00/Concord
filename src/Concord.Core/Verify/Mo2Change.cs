using System.Text;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>The MO2 write lock as hand-run sessions keep it, as code: a small text file; absent, empty of a holder or
/// starting with "FREE" = free, anything else = "HELD by WHO HH:mm (yyyy-MM-dd): why". Concord takes it only when free and
/// gives it back the way it found it (a FREE line when the file was there, no file when it was not).</summary>
public static class Mo2Lock
{
    /// <summary>Who holds the lock (its text), or null when free.</summary>
    public static string? Holder(string lockFile)
    {
        if (!File.Exists(lockFile)) return null;
        string text;
        try { text = File.ReadAllText(lockFile); }
        catch (IOException) { return "(the lock file is open in another program)"; }
        return HeldBy(text);
    }

    private static string? HeldBy(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.StartsWith("FREE", StringComparison.OrdinalIgnoreCase)) return null;
        return text.Replace('\r', ' ').Replace('\n', ' ');
    }

    /// <summary>The lock's own name: in the instance folder unless the user keeps theirs elsewhere.</summary>
    public const string FileName = "MO2_WRITE.lock";

    /// <summary>Is this the MO2 lock and no other program's *.lock (yarn.lock, .install.lock): one of the places Concord is
    /// told of, a file of the lock's own name, or a file there now that reads FREE or HELD by. Taking a lock replaces the
    /// file and giving it back may delete it.</summary>
    public static bool Known(string lockFile, params string?[] places)
    {
        try
        {
            var full = Path.GetFullPath(lockFile);
            if (places.Any(p => p is { Length: > 0 } && Path.GetFullPath(p).Equals(full, StringComparison.OrdinalIgnoreCase))) return true;
            if (!full.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false;
            if (Path.GetFileName(full).Equals(FileName, StringComparison.OrdinalIgnoreCase)) return true;
            return File.Exists(full) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(full).TrimStart(), @"^(FREE\b|HELD by )", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public static string HeldText(string holder, string reason, string id, DateTime when) =>
        $"HELD by {holder} {when:HH:mm} ({when:yyyy-MM-dd}): {reason} [concord mo2 {id}]";

    /// <summary>What to do about a held lock, in words: a run that died leaves one behind.</summary>
    public static string HeldHelp(string holder, string lockFile) =>
        $"the MO2 write lock is held: {holder} ({lockFile}). Wait until that is done. If nothing is running any more (Concord was closed or the PC stopped in the middle), " +
        "run 'concord mo2 status': with a change open there, 'concord mo2 rollback' or 'concord mo2 end' frees it; with none, delete that file";

    public static string FreeText(string holder, string reason, DateTime when) => $"FREE ({holder} {when:HH:mm}, {reason} done)";

    /// <summary>Takes the lock: a new file is created exclusively; a FREE file is opened for this taker alone, read again
    /// and written, so two takers never both get it. Null = taken, else who holds it.</summary>
    public static string? Take(string lockFile, string text)
    {
        if (Holder(lockFile) is { } other) return other;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockFile))!);
        if (!File.Exists(lockFile))
        {
            try
            {
                using var fs = new FileStream(lockFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                fs.Write(Encoding.UTF8.GetBytes(text + "\n"));
                return null;
            }
            catch (IOException) { return Holder(lockFile) ?? "(another writer took it at the same moment)"; }
        }
        for (var tries = 1; ; tries++)
        {
            try
            {
                using var fs = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                using var r = new StreamReader(fs, leaveOpen: true);
                if (HeldBy(r.ReadToEnd()) is { } first) return first;
                var line = Encoding.UTF8.GetBytes(text + "\n");
                fs.Position = 0;
                fs.Write(line);
                fs.SetLength(line.Length);
                return null;
            }
            catch (IOException)
            {
                if (Holder(lockFile) is { } now) return now;
                // still FREE: another program only reads it at this moment
                if (tries == 20) return "(the lock file is open in another program)";
                Thread.Sleep(10);
            }
        }
    }
}

/// <summary>One "mo2 begin .. end" window (state\mo2-change.json while it is open; state\mo2-changes\ID.json after).</summary>
public sealed class Mo2ChangeSession
{
    public string Id { get; set; } = "";
    public string Holder { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Started { get; set; } = "";
    public string ProfileDir { get; set; } = "";
    public string LockFile { get; set; } = "";
    /// <summary>The lock file's text before begin (null = there was no file): end / rollback give it back this way.</summary>
    public string? LockBefore { get; set; }
    public string BackupDir { get; set; } = "";
    public Dictionary<string, string?> Sha { get; set; } = [];
    public int Ticked { get; set; }
    public int PluginLines { get; set; }
    public int ModsEnabled { get; set; }
    public int Floor { get; set; }
    public string? Ended { get; set; }
    public string? Outcome { get; set; }
    /// <summary>Each list's sha256 when the window ended (null = no such file): 'mo2 undo' takes a change back only while
    /// the lists still hold this, so it never throws away a later edit.</summary>
    public Dictionary<string, string?> After { get; set; } = [];
    /// <summary>Each list's sha256 as Concord last wrote it or showed it (mo2 check) in this window. A list that is neither
    /// this nor the backup was changed since: a rollback says so before it throws that away.</summary>
    public Dictionary<string, string?> Seen { get; set; } = [];
}

public sealed class Mo2Diff
{
    public List<string> ModsOn { get; set; } = [];
    public List<string> ModsOff { get; set; } = [];
    public List<string> ModsAdded { get; set; } = [];
    public List<string> ModsRemoved { get; set; } = [];
    public List<string> ModsMoved { get; set; } = [];
    public List<string> PluginsTicked { get; set; } = [];
    public List<string> PluginsUnticked { get; set; } = [];
    public List<string> PluginsAdded { get; set; } = [];
    public List<string> PluginsRemoved { get; set; } = [];
    public List<string> PluginsMoved { get; set; } = [];
    public int TickedBefore { get; set; }
    public int TickedNow { get; set; }
    public int LinesBefore { get; set; }
    public int LinesNow { get; set; }
    public List<string> Changed { get; set; } = [];
    public List<string> Errors { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public bool Any => Changed.Count > 0;
}

/// <summary>Safe MO2 changes (concord mo2 begin | check | end | rollback): a guard AROUND the writes an agent makes with
/// mo2-agent / houseCARL / MO2 itself, and around Concord's own writes (Mo2Edit: mo2 set / undo). begin takes the
/// write lock, backs up modlist.txt / plugins.txt / loadorder.txt and counts the ticked plugins; check says what changed
/// against that backup and warns on a drop; end checks once more, writes a ledger entry (kind mo2) and frees the lock;
/// rollback puts the three files back (MO2 and the game closed).</summary>
public static class Mo2Change
{
    public static readonly string[] Lists = ["modlist.txt", "plugins.txt", "loadorder.txt"];
    public static readonly string[] Game = ["SkyrimSE", "SkyrimVR", "SkyrimSELauncher", "skse64_loader", "sksevr_loader"];

    /// <summary>Who holds a change when nobody is named. Not the Windows user: the lock, the session and the ledger get
    /// shared in bug reports (review 22 Dec, C). A name in older files stays and is read like any other.</summary>
    public const string DefaultHolder = "Concord";

    public static string SessionFile(string stateDir) => Path.Combine(stateDir, "mo2-change.json");

    public static Mo2ChangeSession? Open(string stateDir) => File.Exists(SessionFile(stateDir)) ? Json.Read<Mo2ChangeSession>(SessionFile(stateDir)) : null;

    /// <summary>Plugin lines of plugins.txt: name and ticked (comments and empty lines left out).</summary>
    public static List<(string Name, bool On)> ReadPlugins(string file) =>
        !File.Exists(file) ? [] : Util.ListText.ReadLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.StartsWith('*') ? (l[1..].Trim(), true) : (l, false)).ToList();

    private static List<string> ReadOrder(string file) =>
        !File.Exists(file) ? [] : Util.ListText.ReadLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    private static int ModsOn(string modlist) =>
        File.Exists(modlist) ? File.ReadLines(modlist).Count(l => l.StartsWith('+') && !l.EndsWith("_separator", StringComparison.OrdinalIgnoreCase)) : 0;

    public static Mo2ChangeSession Begin(string stateDir, string backupsRoot, string profileDir, string lockFile, string holder, string reason,
        int floor, ISet<string> running, DateTime now)
    {
        if (Open(stateDir) is { } open)
            throw new InvalidOperationException($"an MO2 change is already open in this workspace: {open.Id} by {open.Holder} since {open.Started} ({open.Reason}) - " +
                                                "'concord mo2 end' or 'concord mo2 rollback' first. " + HowToFinish(stateDir));
        if (Game.Where(running.Contains).ToList() is { Count: > 0 } g)
            throw new InvalidOperationException($"the game is running ({string.Join(", ", g)}): it holds plugins.txt; close it before an MO2 write");
        if (!File.Exists(Path.Combine(profileDir, "modlist.txt")))
            throw new InvalidOperationException($"no modlist.txt in {profileDir}: not an MO2 profile folder");
        // one id per window: a change and its undo in the same second get the next free second (the backup folder is the id)
        while (Directory.Exists(Path.Combine(backupsRoot, now.ToString("yyyyMMdd-HHmmss"))) ||
               File.Exists(Path.Combine(stateDir, "mo2-changes", now.ToString("yyyyMMdd-HHmmss") + ".json"))) now = now.AddSeconds(1);
        var id = now.ToString("yyyyMMdd-HHmmss");
        var s = new Mo2ChangeSession
        {
            Id = id, Holder = holder, Reason = reason, Started = now.ToString("yyyy-MM-ddTHH:mm:ss"), ProfileDir = profileDir, LockFile = Path.GetFullPath(lockFile),
            LockBefore = File.Exists(lockFile) ? File.ReadAllText(lockFile).Trim() : null, BackupDir = Path.Combine(backupsRoot, id),
        };
        FreeOwn(stateDir, lockFile, now);
        // held: the note there may be that of a begin of this workspace that still runs
        if (Mo2Lock.Holder(lockFile) is { } held) throw new InvalidOperationException(Mo2Lock.HeldHelp(held, lockFile));
        Json.Write(TakingFile(stateDir), new Taking(id, Environment.ProcessId, DateTime.UtcNow));
        if (Mo2Lock.Take(lockFile, Mo2Lock.HeldText(holder, reason, id, now)) is { } other)
        {
            File.Delete(TakingFile(stateDir));
            throw new InvalidOperationException(Mo2Lock.HeldHelp(other, lockFile));
        }
        try
        {
            Directory.CreateDirectory(s.BackupDir);
            foreach (var f in Lists)
            {
                var src = Path.Combine(profileDir, f);
                if (!File.Exists(src)) { s.Sha[f] = null; continue; }
                AtomicFile.Copy(src, Path.Combine(s.BackupDir, f));
                s.Sha[f] = Ledger.Sha256(Path.Combine(s.BackupDir, f));
                if (s.Sha[f] != Ledger.Sha256(src)) throw new IOException($"{src} changed while it was backed up - begin again");
            }
            var plugins = ReadPlugins(Path.Combine(s.BackupDir, "plugins.txt"));
            s.Ticked = plugins.Count(p => p.On);
            s.PluginLines = plugins.Count;
            s.ModsEnabled = ModsOn(Path.Combine(s.BackupDir, "modlist.txt"));
            s.Floor = floor;
            Json.Write(SessionFile(stateDir), s);
            Json.Write(Path.Combine(s.BackupDir, "session.json"), s);
            File.Delete(TakingFile(stateDir));
        }
        catch
        {
            GiveBack(s, now, "begin failed");
            throw;
        }
        return s;
    }

    /// <summary>The note a begin leaves while it has the lock and no open change yet: whose id is in the lock, and who writes it.</summary>
    private sealed record Taking(string Id, int Pid, DateTime Utc);
    private static string TakingFile(string stateDir) => Path.Combine(stateDir, "mo2-taking.json");

    /// <summary>Gives back a lock this workspace took in a begin that was stopped before its change was open: nothing was
    /// changed then, and no 'end' or 'rollback' would free it. Never while that begin may still run.</summary>
    public static void FreeOwn(string stateDir, string lockFile, DateTime now)
    {
        Taking? t;
        try { t = Json.Read<Taking>(TakingFile(stateDir)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return; }
        if (t?.Id is not { Length: > 0 } id || t.Pid != Environment.ProcessId && AtomicFile.Alive(t.Pid, t.Utc)) return;
        if (Mo2Lock.Holder(lockFile)?.Contains($"[concord mo2 {id}]", StringComparison.Ordinal) == true)
            AtomicFile.WriteAllText(lockFile, Mo2Lock.FreeText("Concord", "a change stopped before it began", now) + "\n");
    }

    /// <summary>How to finish an open change by hand, with whole commands to copy (the window has no button for it).</summary>
    public static string HowToFinish(string stateDir)
    {
        var at = $"--workspace \"{Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(stateDir)))}\"";
        return $"Close MO2 and the game, open a terminal in Concord's folder and run one of the two: .\\concord.exe mo2 rollback {at} (puts the lists back as they were), " +
               $"or .\\concord.exe mo2 end {at} (keeps the lists as they are now)";
    }

    /// <summary>What changed since begin, with errors (a list cut short, ticked under the floor) and warnings (a drop).</summary>
    public static Mo2Diff Check(Mo2ChangeSession s, ISet<string> running, IReadOnlyDictionary<string, byte[]>? planned = null)
    {
        var d = new Mo2Diff();
        if (Game.Where(running.Contains).ToList() is { Count: > 0 } g)
            d.Errors.Add($"the game is running ({string.Join(", ", g)}): plugins.txt is in use - nothing compared; close it first");
        if (d.Errors.Count > 0) return d;
        foreach (var f in Lists)
        {
            var now = Path.Combine(s.ProfileDir, f);
            var sha = File.Exists(now) ? Ledger.Sha256(now) : null;
            if (sha != s.Sha.GetValueOrDefault(f)) d.Changed.Add(f);
            if (s.Sha.GetValueOrDefault(f) != null && !File.Exists(now)) d.Errors.Add($"{f} is GONE from the profile (rollback restores it)");
        }
        var bm = Path.Combine(s.BackupDir, "modlist.txt");
        var nm = Path.Combine(s.ProfileDir, "modlist.txt");
        if (File.Exists(bm) && File.Exists(nm))
        {
            static List<(string N, char S)> Read(string p) =>
                File.ReadLines(p).Where(l => l.Length > 1 && l[0] is '+' or '-' or '*').Select(l => (l[1..].Trim(), l[0])).ToList();
            var a = Read(bm);
            var b = Read(nm);
            var am = a.GroupBy(x => x.N, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().S, StringComparer.OrdinalIgnoreCase);
            var bmap = b.GroupBy(x => x.N, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().S, StringComparer.OrdinalIgnoreCase);
            d.ModsOn = b.Where(x => x.S == '+' && am.TryGetValue(x.N, out var st) && st == '-').Select(x => x.N).ToList();
            d.ModsOff = b.Where(x => x.S == '-' && am.TryGetValue(x.N, out var st) && st == '+').Select(x => x.N).ToList();
            d.ModsAdded = b.Where(x => !am.ContainsKey(x.N)).Select(x => x.N + (x.S == '+' ? "" : " (off)")).ToList();
            d.ModsRemoved = a.Where(x => !bmap.ContainsKey(x.N)).Select(x => x.N).ToList();
            d.ModsMoved = Ledger.Moved(a.Where(x => bmap.ContainsKey(x.N)).Select(x => x.N).ToList(), b.Where(x => am.ContainsKey(x.N)).Select(x => x.N).ToList());
        }
        var pa = ReadPlugins(Path.Combine(s.BackupDir, "plugins.txt"));
        var pb = ReadPlugins(Path.Combine(s.ProfileDir, "plugins.txt"));
        var pam = pa.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().On, StringComparer.OrdinalIgnoreCase);
        var pbm = pb.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().On, StringComparer.OrdinalIgnoreCase);
        d.PluginsTicked = pb.Where(x => x.On && pam.TryGetValue(x.Name, out var o) && !o).Select(x => x.Name).ToList();
        d.PluginsUnticked = pb.Where(x => !x.On && pam.TryGetValue(x.Name, out var o) && o).Select(x => x.Name).ToList();
        d.PluginsAdded = pb.Where(x => !pam.ContainsKey(x.Name)).Select(x => x.Name + (x.On ? "" : " (unticked)")).ToList();
        d.PluginsRemoved = pa.Where(x => !pbm.ContainsKey(x.Name)).Select(x => x.Name).ToList();
        // the order: loadorder.txt when both have one (it holds every plugin), else plugins.txt
        var oa = ReadOrder(Path.Combine(s.BackupDir, "loadorder.txt"));
        var ob = ReadOrder(Path.Combine(s.ProfileDir, "loadorder.txt"));
        if (oa.Count == 0 || ob.Count == 0) { oa = pa.Select(x => x.Name).ToList(); ob = pb.Select(x => x.Name).ToList(); }
        var oas = oa.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var obs = ob.ToHashSet(StringComparer.OrdinalIgnoreCase);
        d.PluginsMoved = Ledger.Moved(oa.Where(obs.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            ob.Where(oas.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        d.TickedBefore = pa.Count(x => x.On);
        d.TickedNow = pb.Count(x => x.On);
        d.LinesBefore = pa.Count;
        d.LinesNow = pb.Count;
        if (d.LinesBefore > 20 && d.LinesNow < d.LinesBefore / 2)
            d.Errors.Add($"plugins.txt holds {d.LinesNow} plugin lines, {d.LinesBefore} at begin: CUT SHORT? (rollback restores it)");
        // a cut that keeps more than half: the file stops mid-line, or its last line is no plugin either list knew
        var (tailError, tailWarning) = TailProblem(Path.Combine(s.ProfileDir, "plugins.txt"), pb, oas, obs, pam, EndsInLineBreak(Path.Combine(s.BackupDir, "plugins.txt")));
        if (tailError != null) d.Errors.Add($"plugins.txt {tailError}: CUT SHORT? (rollback restores it)");
        if (tailWarning != null) d.Warnings.Add(tailWarning);
        if (s.Floor > 0 && d.TickedNow < s.Floor)
            d.Errors.Add($"{d.TickedNow} plugins ticked, under the floor of {s.Floor} (rollback restores {d.TickedBefore})");
        var drop = d.TickedBefore - d.TickedNow;
        if (drop > 0)
        {
            var big = drop >= Math.Max(10, d.TickedBefore / 50);
            d.Warnings.Add($"{drop} fewer plugins ticked ({d.TickedBefore} -> {d.TickedNow}){(big ? ": a big drop - is that what the write meant?" : "")}");
            // relative to begin's own count, beside the fixed floor (Grok p181 1): end it with --accept when meant. No fault when plugins.txt
            // is byte for byte what Concord planned: the player saw these plugins in the preview
            var meant = planned?.GetValueOrDefault("plugins.txt") is { } want && File.ReadAllBytes(Path.Combine(s.ProfileDir, "plugins.txt")).AsSpan().SequenceEqual(want);
            if (!meant && drop >= Math.Min(100, Math.Max(10, d.TickedBefore / 10)))
                d.Errors.Add($"{drop} fewer plugins ticked ({d.TickedBefore} -> {d.TickedNow}): 100 or 10% of begin's count (rollback restores it; --accept when meant)");
        }
        if (drop > 0 && d.PluginsUnticked.Count + d.PluginsRemoved.Count < drop)
            d.Warnings.Add($"the drop of {drop} is more than the plugins unticked / removed by name ({d.PluginsUnticked.Count + d.PluginsRemoved.Count})");
        return d;
    }

    /// <summary>The end of plugins.txt: an error when there is no line break after the last line (and begin's had one) or the last plugin line
    /// is not a whole plugin name (.esp / .esm / .esl); a warning when that name is new to begin's plugins.txt and both
    /// loadorder.txt files (a plugin added at the end is a normal write, a cut that ends on a whole name is not).</summary>
    internal static (string? Error, string? Warning) TailProblem(string file, List<(string Name, bool On)> now, ISet<string> orderBefore,
        ISet<string> orderNow, IDictionary<string, bool> before, bool endedBefore)
    {
        if (!File.Exists(file) || now.Count == 0) return (null, null);
        if (endedBefore && !EndsInLineBreak(file)) return ("does not end with a line break", null);
        var last = now[^1].Name;
        var ext = Path.GetExtension(last).ToLowerInvariant();
        if (ext is not (".esp" or ".esm" or ".esl")) return ($"ends in \"{last}\", not a plugin name", null);
        if (!before.ContainsKey(last) && !orderBefore.Contains(last) && !orderNow.Contains(last))
            return (null, $"plugins.txt ends in \"{last}\", a plugin neither begin's lists nor loadorder.txt name: added on purpose, or a cut?");
        return (null, null);
    }

    /// <summary>False only for a file with text after its last line break.</summary>
    private static bool EndsInLineBreak(string file)
    {
        if (!File.Exists(file)) return true;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length == 0) return true;
        fs.Seek(-1, SeekOrigin.End);
        return fs.ReadByte() == '\n';
    }

    public static string Summary(Mo2Diff d)
    {
        if (d.Errors.Count > 0 && d.Changed.Count == 0 && d.LinesNow == 0 && d.LinesBefore == 0) return string.Join("; ", d.Errors);
        static string Part(string label, List<string> l) => l.Count == 0 ? "" : $"{label} {l.Count} ({string.Join(", ", l.Take(5))}{(l.Count > 5 ? ", ..." : "")}); ";
        var mods = Part("on", d.ModsOn) + Part("off", d.ModsOff) + Part("added", d.ModsAdded) + Part("removed", d.ModsRemoved) + Part("moved", d.ModsMoved);
        var plugins = Part("ticked", d.PluginsTicked) + Part("unticked", d.PluginsUnticked) + Part("added", d.PluginsAdded) + Part("removed", d.PluginsRemoved) + Part("moved", d.PluginsMoved);
        return $"mods: {(mods.Length == 0 ? "no change" : mods.TrimEnd(' ', ';'))} | plugins: {(plugins.Length == 0 ? "no change" : plugins.TrimEnd(' ', ';'))} | " +
               $"ticked {d.TickedBefore} -> {d.TickedNow}";
    }

    public static string Render(Mo2ChangeSession s, Mo2Diff d)
    {
        var sb = new StringBuilder($"# MO2 change {s.Id}\n\n");
        sb.AppendLine($"- by {s.Holder} since {s.Started}: {s.Reason}").AppendLine($"- profile: {s.ProfileDir}").AppendLine($"- backup: {s.BackupDir}")
            .AppendLine($"- lock: {s.LockFile}").AppendLine($"- ticked at begin: {s.Ticked} of {s.PluginLines}; floor {(s.Floor > 0 ? s.Floor : "not set")}").AppendLine()
            .AppendLine(Summary(d)).AppendLine();
        foreach (var e in d.Errors) sb.AppendLine("- ERROR: " + e);
        foreach (var w in d.Warnings) sb.AppendLine("- WARNING: " + w);
        void List(string title, List<string> l)
        {
            if (l.Count == 0) return;
            sb.AppendLine($"\n## {title} ({l.Count})\n");
            foreach (var x in l) sb.AppendLine("- " + x);
        }
        List("Mods turned on", d.ModsOn); List("Mods turned off", d.ModsOff); List("Mods added", d.ModsAdded); List("Mods removed", d.ModsRemoved);
        List("Mods moved", d.ModsMoved); List("Plugins ticked", d.PluginsTicked); List("Plugins unticked", d.PluginsUnticked);
        List("Plugins added", d.PluginsAdded); List("Plugins removed", d.PluginsRemoved); List("Plugins moved", d.PluginsMoved);
        return sb.ToString();
    }

    /// <summary>Ends the window: a ledger entry (kind mo2; nothing when no list changed), the lock given back, the session
    /// moved to state\mo2-changes. Refused while the check has errors unless accept.</summary>
    public static (Mo2Diff Diff, LedgerEntry? Entry) End(string stateDir, string ledgerFile, Mo2ChangeSession s, ISet<string> running, string source, bool accept, DateTime now,
        IReadOnlyDictionary<string, byte[]>? planned = null)
    {
        var d = Check(s, running, planned);
        if (d.Errors.Count > 0 && !(accept && !Game.Any(running.Contains)))
            throw new InvalidOperationException("not ended: " + string.Join("; ", d.Errors) +
                                                " - fix it, run 'concord mo2 rollback' (MO2 closed), or end with --accept when this is what the write meant");
        LedgerEntry? e = null;
        if (d.Any)
        {
            // an end over errors says so in the ledger, with the errors it was accepted over (Grok p181 1)
            var over = d.Errors.Count > 0 ? $"ACCEPTED OVER {d.Errors.Count} ERROR(S): {string.Join("; ", d.Errors)} | " : "";
            e = Ledger.Make("mo2", Ledger.Own($"MO2 write: {s.Reason} - {over}{Summary(d)}", 600), now, Lists.Select(f => Path.Combine(s.ProfileDir, f)).ToList(),
                Lists.Select(f => s.Sha.GetValueOrDefault(f)).ToList(), $"concord mo2 {s.Id} by {s.Holder}", source, s.BackupDir);
            Ledger.Append(ledgerFile, [e]);
        }
        s.Ended = now.ToString("yyyy-MM-ddTHH:mm:ss");
        s.Outcome = d.Any ? "ended" : "ended (no change)";
        foreach (var f in Lists) s.After[f] = File.Exists(Path.Combine(s.ProfileDir, f)) ? Ledger.Sha256(Path.Combine(s.ProfileDir, f)) : null;
        Close(stateDir, s, now);
        return (d, e);
    }

    /// <summary>Why a change cannot be taken back from this workspace: it was made in another MO2 folder (this one is a copy of
    /// it, or the folder was moved). Null when it was made in this one.</summary>
    public static string? MadeElsewhere(Mo2ChangeSession s, string profileDir) => Work.Workspace.SameFolder(s.ProfileDir, profileDir) ? null
        : $"it was made in another MO2 folder ({s.ProfileDir}), not in this one ({profileDir})";

    /// <summary>Puts on record what the open window's lists hold now (planned: what Concord is about to write into them).</summary>
    public static void Saw(string stateDir, Mo2ChangeSession s, IReadOnlyDictionary<string, byte[]>? planned = null)
    {
        foreach (var f in Lists)
        {
            var live = Path.Combine(s.ProfileDir, f);
            s.Seen[f] = planned == null ? File.Exists(live) ? Ledger.Sha256(live) : null
                : planned.TryGetValue(f, out var b) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant() : s.Sha.GetValueOrDefault(f);
        }
        Json.Write(SessionFile(stateDir), s);
    }

    /// <summary>The lists a rollback would put back over changes nobody has looked at: not the backup's, and not what Concord
    /// last wrote or showed.</summary>
    public static List<string> ChangedSince(Mo2ChangeSession s) => Lists.Where(f =>
        s.Sha.GetValueOrDefault(f) is { } was && Path.Combine(s.ProfileDir, f) is var live && File.Exists(live) &&
        Ledger.Sha256(live) is var now && now != was && now != s.Seen.GetValueOrDefault(f)).ToList();

    /// <summary>What went wrong with a write, once its lists are back; when they cannot be put back either, both, the write's
    /// own error first (a full disk stops both), and how to put them back later.</summary>
    internal static Exception PutBack(string stateDir, string ledgerFile, Mo2ChangeSession s, ISet<string> running, string source, DateTime now, Exception why)
    {
        try { Rollback(stateDir, ledgerFile, s, running, source, now); return why; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new InvalidOperationException($"{why.Message.TrimEnd('.')}. The lists could not be put back either ({e.Message.TrimEnd('.')}). They are safe in {s.BackupDir}. " +
                                   "Once that is solved: " + HowToFinish(stateDir), why);
        }
    }

    /// <summary>Puts the three files back from the backup. MO2 must be closed (it rewrites the lists on exit and on a
    /// refresh) and so must the game. The files as they were go to BACKUP\before-rollback first; a second try after one that
    /// stopped half way keeps those copies, and what changed in between goes to before-rollback-2.</summary>
    public static (List<string> Restored, LedgerEntry Entry) Rollback(string stateDir, string ledgerFile, Mo2ChangeSession s, ISet<string> running, string source, DateTime now)
    {
        var busy = Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"not rolled back: {string.Join(", ", busy)} running. Close MO2 (and the game) first - MO2 rewrites " +
                                                "modlist.txt / plugins.txt / loadorder.txt when it exits or refreshes, so a restore under it would be lost. " +
                                                "Start MO2 again after the rollback.");
        var before = Path.Combine(s.BackupDir, "before-rollback");
        Directory.CreateDirectory(before);
        var restored = new List<string>();
        var olds = new List<string?>();
        foreach (var f in Lists)
        {
            var live = Path.Combine(s.ProfileDir, f);
            var saved = Path.Combine(s.BackupDir, f);
            olds.Add(File.Exists(live) ? Ledger.Sha256(live) : null);
            if (File.Exists(live) && !File.Exists(Path.Combine(before, f))) AtomicFile.Copy(live, Path.Combine(before, f));
            else if (File.Exists(live) && olds[^1] != s.Sha.GetValueOrDefault(f) && olds[^1] != Ledger.Sha256(Path.Combine(before, f)))
            {
                var n = 2;
                while (File.Exists(Path.Combine($"{before}-{n}", f))) n++;
                Directory.CreateDirectory($"{before}-{n}");
                AtomicFile.Copy(live, Path.Combine($"{before}-{n}", f));
            }
            if (s.Sha.GetValueOrDefault(f) == null) continue;   // no such file at begin: left as it is
            if (Ledger.Sha256(saved) != s.Sha[f]) throw new IOException($"the backup {saved} no longer matches what begin saved - nothing more restored ({string.Join(", ", restored)} done)");
            if (Ledger.Sha256(live) == s.Sha[f]) continue;
            AtomicFile.Copy(saved, live);
            if (Ledger.Sha256(live) != s.Sha[f]) throw new IOException($"{live} did not read back equal to the backup after the restore");
            restored.Add(f);
        }
        var e = Ledger.Make("revert", Ledger.Own($"MO2 rollback of {s.Id} ({s.Reason}): {(restored.Count == 0 ? "nothing differed" : string.Join(", ", restored) + " restored")}", 600),
            now, Lists.Select(f => Path.Combine(s.ProfileDir, f)).ToList(), olds, $"concord mo2 rollback {s.Id}", source, before);
        Ledger.Append(ledgerFile, [e]);
        s.Ended = now.ToString("yyyy-MM-ddTHH:mm:ss");
        s.Outcome = "rolled back";
        Close(stateDir, s, now);
        return (restored, e);
    }

    private static void Close(string stateDir, Mo2ChangeSession s, DateTime now)
    {
        Json.Write(Path.Combine(stateDir, "mo2-changes", s.Id + ".json"), s);
        GiveBack(s, now, s.Reason);
        File.Delete(SessionFile(stateDir));
    }

    /// <summary>The lock back as it was found, only while it still names this session.</summary>
    private static void GiveBack(Mo2ChangeSession s, DateTime now, string reason)
    {
        if (!File.Exists(s.LockFile)) return;
        string text;
        try { text = File.ReadAllText(s.LockFile); }
        catch (IOException) { return; }
        if (!text.Contains($"[concord mo2 {s.Id}]", StringComparison.Ordinal)) return;
        if (s.LockBefore == null) File.Delete(s.LockFile);
        else AtomicFile.WriteAllText(s.LockFile, Mo2Lock.FreeText(s.Holder, reason, now) + "\n");
    }
}
