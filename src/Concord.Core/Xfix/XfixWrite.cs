using System.Security.Cryptography;
using Concord.Core.Verify;

namespace Concord.Core.Xfix;

/// <summary>What `xfix write PORT` would write: the port (the window's short name), the patch plugin and its new mod
/// folder, the counts, the masters, the first records in plain words, the bytes' sha256 (Apply writes only a patch with
/// the same one) and why it cannot be written (Refusal: nothing to write, a master that wins from MO2's overwrite folder).</summary>
public sealed class XfixWritePreview
{
    public string Port { get; set; } = "";
    public string Title { get; set; } = "";
    public string Taken { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string ModName { get; set; } = "";
    public int Records { get; set; }
    public int Edits { get; set; }
    public int PlannedEdits { get; set; }
    public int Skipped { get; set; }
    public int Protected { get; set; }
    public int Bytes { get; set; }
    public string Sha { get; set; } = "";
    public List<string> Masters { get; set; } = [];
    public List<string> Items { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public List<string> Overwrite { get; set; } = [];
    public string? Refusal { get; set; }
}

/// <summary>An xfix patch written: its new mod folder and plugin (sha256 as written), the counts, the read-back's lines,
/// the ledger entry and, once undone, where the folder went.</summary>
public sealed class XfixWriteSession
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public string Port { get; set; } = "";
    public string Title { get; set; } = "";
    public string ModDir { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string? Sha { get; set; }
    public int Records { get; set; }
    public int Edits { get; set; }
    public List<string> Masters { get; set; } = [];
    public bool Verified { get; set; }
    public List<string> ReadBack { get; set; } = [];
    public string? Outcome { get; set; }
    public string? Kept { get; set; }
    /// <summary>The id of the patch this one took the place of.</summary>
    public string? Replaces { get; set; }
    public string? LedgerId { get; set; }
    /// <summary>What Concord was doing (XfixWrite.Writing, Undoing, Returning), on record before it began and gone when it was
    /// done: still there later, it was stopped half way (review 22 Dec, C).</summary>
    public string? Unfinished { get; set; }
    /// <summary>The Concord process that was doing it.</summary>
    public int? Pid { get; set; }
}

/// <summary>The xEdit ports' patches written the safe way (lane w021-winwrite: the window's Apply): `xfix write PORT` previews
/// (state\xfix-write\&lt;port&gt;.json), `--apply` makes the same patch again, writes it only when its bytes are the previewed
/// ones, into a NEW mod folder in MO2's mods (never over a plugin of the list), reads it back from disk with the port's
/// verifier, writes a ledger entry (kind patch) and keeps the session (state\xfix-changes\&lt;id&gt;.json) for its undo, which
/// moves the folder into the workspace's backups. Refused while MO2 or the game runs. The bytes come from the existing
/// pure-C# writers (XfixPatchWriter, UdrPatchWriter); this class only places, checks and records them.</summary>
public static class XfixWrite
{
    /// <summary>The ports that write a patch, by the window's short names; relevel only with its opt-in.</summary>
    public static readonly IReadOnlyDictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["stacked"] = "Stacked Duplicates", ["keywords"] = "Invalid Keywords", ["gear"] = "NPC Gear Duplicates", ["zrange"] = "Z-Range",
        ["udr"] = "Deleted Refs (UDR)", ["relevel"] = "Relevel Gear",
    };

    /// <summary>The patch's plugin name without its extension, per port (also its mod folder's name).</summary>
    public static string PatchBase(string port) => port.ToLowerInvariant() switch
    {
        "stacked" => "Concord - Stacked Duplicates Patch",
        "keywords" => "Concord - Clean Invalid Keywords Patch",
        "gear" => "Concord - NPC Gear Duplicates Patch",
        "zrange" => "Concord - Z-Range Patch",
        "udr" => "Concord - UDR Override Patch",
        "relevel" => "Concord - Relevel Gear Patch",
        Clash.ClashPatch.Port => "Concord - Record Choices Patch",   // built by Clash.ClashPatch, no port of xfix write
        Clash.LandBack.Port => "Concord - Lost Land Patch",          // built by Clash.LandBack
        var p => throw new InvalidOperationException($"xfix write: no patch for '{p}' (one of {string.Join(", ", Titles.Keys)})"),
    };

    public static string PreviewFile(string stateDir, string port) => Path.Combine(stateDir, "xfix-write", port.ToLowerInvariant() + ".json");
    public static string SessionsDir(string stateDir) => Path.Combine(stateDir, "xfix-changes");

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>The patch's name for a new write: PatchBase, or "PatchBase 2", 3, ... while a mod folder of that name is in
    /// MO2's mods or a plugin of that name is in the load order (an earlier patch still in place keeps its own).</summary>
    public static string NameFor(string modsDir, string port, Func<string, bool> inLoadOrder)
    {
        var b = PatchBase(port);
        bool Taken(string n) => Directory.Exists(Path.Combine(modsDir, n)) || inLoadOrder(n + ".esp");
        if (!Taken(b)) return b;
        for (var i = 2; ; i++)
            if (!Taken($"{b} {i}")) return $"{b} {i}";
    }

    /// <summary>The preview of one built patch (records as "SIG FormKey EditorID: edits"), with the refusal when it cannot
    /// be written: no bytes, or masters whose winning file is in MO2's overwrite folder (Concord writes no patch on a file
    /// that belongs to no mod; move it into a mod first, or pass --allow-overwrite).</summary>
    public static XfixWritePreview Preview(string port, string name, byte[] bytes, int records, int edits, int planned, int skipped, int protectedRefs,
        IEnumerable<string> masters, IEnumerable<string> items, IEnumerable<string> notes, IEnumerable<string> overwrite, bool allowOverwrite, DateTime now)
    {
        var p = new XfixWritePreview
        {
            Port = port.ToLowerInvariant(), Title = Titles.TryGetValue(port, out var t) ? t : port, Taken = now.ToString("s"), Plugin = name + ".esp", ModName = name,
            Records = records, Edits = edits, PlannedEdits = planned, Skipped = skipped, Protected = protectedRefs, Bytes = bytes.Length,
            Sha = bytes.Length > 0 ? Sha256(bytes) : "", Masters = masters.ToList(), Items = items.Take(20).ToList(), Notes = notes.ToList(),
            Overwrite = overwrite.ToList(),
        };
        if (bytes.Length == 0 || records == 0) p.Refusal = skipped > 0 ? "nothing to write: every record it would fix is left out" : "nothing to write: the check found nothing this patch fixes";
        else if (p.Overwrite.Count > 0 && !allowOverwrite)
            p.Refusal = $"{string.Join(", ", p.Overwrite)} win{(p.Overwrite.Count == 1 ? "s" : "")} from MO2's overwrite folder, which belongs to no mod: " +
                        "move it into a mod of its own first (MO2: right-click Overwrite, Create Mod), or give --allow-overwrite on the command line";
        return p;
    }

    /// <summary>The preview in plain words (state\xfix-write\&lt;port&gt;.md and the command line's lines).</summary>
    public static List<string> Lines(XfixWritePreview p)
    {
        var l = new List<string>
        {
            p.Refusal != null ? $"{p.Title}: no patch to write - {p.Refusal}."
                : $"{p.Title}: a new patch plugin {p.Plugin} in a new mod folder '{p.ModName}', {p.Edits:N0} edit(s) on {p.Records:N0} record(s).",
        };
        l.AddRange(p.Items.Select(i => "  " + i));
        if (p.Records > p.Items.Count) l.Add($"  ... {p.Records - p.Items.Count:N0} more record(s)");
        if (p.Skipped > 0) l.Add($"  {p.Skipped:N0} planned record(s) left out (each with its reason in the port's report)");
        if (p.Protected > 0) l.Add($"  {p.Protected:N0} object(s) left alone: a script, link or quest needs them");
        if (p.Masters.Count > 0) l.Add($"  it needs {p.Masters.Count} master(s): {string.Join(", ", p.Masters)}");
        if (p.Bytes > 0) l.Add("  it is a light plugin: it takes none of the 254 full plugin slots");
        foreach (var n in p.Notes) l.Add("  note: " + n);
        l.Add("  your plugins are not edited; the new mod is not on in MO2 until you turn it on (a new mod loads last); undo moves its folder out again");
        return l;
    }

    public const string Writing = "writing", Undoing = "undoing", Returning = "putting the earlier patch back";

    /// <summary>Writes the previewed patch: refuses while MO2 or the game runs, when the preview refused, or when the bytes
    /// made now are not the previewed ones (the list changed since). The session goes to state\xfix-changes\&lt;id&gt;.json before
    /// anything is written, so a stop at any point leaves nothing the undo does not know. A patch it replaces moves to the
    /// backups, and comes back when anything goes wrong. Makes the new mod folder modsDir\ModName (refused when it exists),
    /// writes the plugin as a new file, reads it back with verify (path -> ok + lines); a patch the read-back does not
    /// vouch for goes straight back out (Undo, in the ledger) and Apply refuses. The ledger entry (kind patch) goes to ledgerFile.</summary>
    public static XfixWriteSession Apply(XfixWritePreview p, string previewedSha, byte[] bytes, string modsDir, string stateDir, string ledgerFile, string keptRoot,
        ISet<string> running, Func<string, (bool Ok, List<string> Lines)> verify, string source, DateTime now, string? replaces = null)
    {
        RefuseWhileRunning(running, "written");
        if (p.Refusal != null) throw new InvalidOperationException("nothing written: " + p.Refusal);
        if (!string.Equals(p.Sha, previewedSha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("nothing written: the patch is not the one previewed (the list changed since); look at the new preview and apply again");
        var dir = Path.Combine(modsDir, p.ModName);
        var taken = $"nothing written: a mod folder '{p.ModName}' is there already; make the preview again";
        if (replaces == null && Directory.Exists(dir)) throw new InvalidOperationException(taken);
        var plugin = Path.Combine(dir, p.Plugin);
        var s = new XfixWriteSession
        {
            Id = now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4], When = now.ToString("s"), Port = p.Port, Title = p.Title,
            ModDir = dir, Plugin = p.Plugin, Sha = Sha256(bytes), Records = p.Records, Edits = p.Edits, Masters = p.Masters, Replaces = replaces, Unfinished = Writing, Pid = Environment.ProcessId,
        };
        var file = Path.Combine(SessionsDir(stateDir), s.Id + ".json");
        // one stopped before anything was written: this folder is not that one's
        foreach (var old in Changes(stateDir).Where(o => o.Unfinished == Writing && o.Outcome == null && !Directory.Exists(o.ModDir) && !Directory.Exists(o.Kept) &&
                                                         (o.Replaces == null || replaces == null && o.ModDir.Equals(dir, StringComparison.OrdinalIgnoreCase))))
        {
            (old.Outcome, old.Unfinished, old.Pid) = (LinkFix.NeverWritten, null, null);
            Util.Json.Write(FileOf(stateDir, old.Id), old);
        }
        // one whose undo was stopped after the folder moved out: it is out, and the folder made now is not that one's
        foreach (var old in Changes(stateDir).Where(o => o.Unfinished is Writing or Undoing && o.Outcome == null && !Directory.Exists(o.ModDir) && Directory.Exists(o.Kept) &&
                                                         o.ModDir.Equals(dir, StringComparison.OrdinalIgnoreCase)))
        {
            (old.Outcome, old.Unfinished, old.Pid) = ($"undone {now:s}", null, null);
            Util.Json.Write(FileOf(stateDir, old.Id), old);
        }
        Util.Json.Write(file, s);
        var made = false;
        try
        {
            if (replaces != null) Undo(stateDir, keptRoot, ledgerFile, replaces, running, source, now, bringBack: false);
            if (Directory.Exists(dir)) throw new InvalidOperationException(taken);
            made = true;
            Directory.CreateDirectory(dir);
            UdrPatchWriter.Write(plugin, bytes);
        }
        catch
        {
            try { if (made) Directory.Delete(dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw; }   // still on record: undo takes it out
            if (replaces != null) BringBack(stateDir, ledgerFile, replaces, source, now);
            File.Delete(file);
            throw;
        }
        try { (s.Verified, s.ReadBack) = verify(plugin); }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException) { s.ReadBack = ["not read back: " + e.Message]; }
        var entry = Ledger.Make("patch", $"{Kind(s)} {s.Plugin} ({s.Title}) in the new mod folder '{p.ModName}': {s.Edits} edit(s) in {s.Records} record(s), " +
                                         "not on in MO2 yet", now, [plugin], [null],
            s.Port == Clash.ClashPatch.Port ? "the user chose to put a mod's values back" : s.Port == Clash.LandBack.Port ? "the user put lost land back" : $"Concord's {s.Title} check found records to fix", source, null);
        Ledger.Append(ledgerFile, [entry]);
        s.LedgerId = entry.Id;
        (s.Unfinished, s.Pid) = (null, null);
        Util.Json.Write(file, s);
        if (!s.Verified)
        {
            var u = Undo(stateDir, keptRoot, ledgerFile, s.Id, running, source, now);
            throw new InvalidOperationException($"not fixed: Concord wrote {s.Plugin}, but reading it back found problems ({string.Join("; ", s.ReadBack.Take(3))}). " +
                                                $"The folder is out of MO2's mods again, kept in {u.Kept} (xfix {s.Id}).");
        }
        return s;
    }

    private static string Kind(XfixWriteSession s) => s.Port switch { Clash.ClashPatch.Port => "record choices patch", Clash.LandBack.Port => "lost land patch", _ => "xEdit check patch" };

    internal static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first: " +
                                                "MO2 does not see a mod folder made while it runs, and the game holds the plugins.");
    }

    public static List<XfixWriteSession> Changes(string stateDir)
    {
        var dir = SessionsDir(stateDir);
        if (!Directory.Exists(dir)) return [];
        var list = new List<XfixWriteSession>();
        foreach (var f in Directory.GetFiles(dir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
            try { if (Util.Json.Read<XfixWriteSession>(f) is { } s) list.Add(s); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        return list;
    }

    /// <summary>What a stop left half done of this change, in plain words; null when nothing is.</summary>
    public static string? HalfDone(XfixWriteSession s)
    {
        var mod = Path.GetFileName(s.ModDir);
        return s.Unfinished switch
        {
            Writing when Whole(s) => null,   // only the last mark is missing
            // the plugin comes to its place in one piece: another one there is the player's edit
            Writing when s.Replaces == null && File.Exists(Path.Combine(s.ModDir, s.Plugin)) => null,
            Writing when s.Replaces != null => $"Concord was stopped while it made the patch '{mod}' anew. Undo puts the earlier one back",
            Writing when Directory.Exists(s.ModDir) => $"Concord was stopped while it wrote the patch '{mod}'. Its mod folder is there, the patch in it is not whole",
            Writing when Directory.Exists(s.Kept) => $"Concord was stopped while it took back the patch '{mod}'",
            // with the folder still in its place it had not begun, and the player may have edited it since
            Undoing when !Directory.Exists(s.ModDir) => $"Concord was stopped while it took back the patch '{mod}'",
            Returning => $"Concord was stopped before the earlier patch '{mod}' was back in its place",
            _ => null,
        };
    }

    private static bool Whole(XfixWriteSession s) => File.Exists(Path.Combine(s.ModDir, s.Plugin)) && Ledger.Sha256(Path.Combine(s.ModDir, s.Plugin)) == s.Sha;

    /// <summary>Can it be undone now: not undone yet, its plugin still there as written; or stopped half way, which undo puts right.</summary>
    public static (bool Ok, string Why) Undoable(XfixWriteSession s, string? stateDir = null)
    {
        if (stateDir != null && Work.Workspace.Elsewhere(stateDir, s.ModDir) is { } far) return (false, far);
        if (HalfDone(s) is { } half) return (true, half);
        if (s.Outcome != null) return (false, $"it was {s.Outcome} already");
        if (s.Unfinished == Writing && !Directory.Exists(s.ModDir)) return (false, "Concord was stopped before it wrote anything");
        var plugin = Path.Combine(s.ModDir, s.Plugin);
        if (!File.Exists(plugin)) return (false, $"{plugin} is gone (moved or removed by hand)");
        if (Ledger.Sha256(plugin) is not { } sha) return (false, $"{plugin} cannot be read now: another program has it open. Close that program first");
        if (sha != s.Sha) return (false, $"{s.Plugin} has changed since it was written (edited in another tool?): undo would throw that away; remove its mod folder by hand");
        return (true, "the patch is as it was written");
    }

    /// <summary>Takes a patch back: its mod folder moves into keptRoot\&lt;id&gt; (nothing deleted), a ledger entry (kind revert).
    /// A mod MO2 has on is turned off by the caller after this (mo2 set, undoable on its own). A patch that took the place of an
    /// earlier one gives it back (bringBack).</summary>
    public static XfixWriteSession Undo(string stateDir, string keptRoot, string ledgerFile, string id, ISet<string> running, string source, DateTime now,
        bool bringBack = true)
    {
        if (id.IndexOfAny(['\\', '/', ':']) >= 0 || id.Contains("..", StringComparison.Ordinal)) throw new InvalidOperationException($"no xfix patch {id}");
        var file = Path.Combine(SessionsDir(stateDir), id + ".json");
        var s = File.Exists(file) ? Util.Json.Read<XfixWriteSession>(file) : null;
        if (s == null) throw new InvalidOperationException($"no xfix patch {id} in this workspace ('concord xfix changes' lists them)");
        RefuseWhileRunning(running, "undone");
        var (ok, why) = Undoable(s, stateDir);
        if (!ok) throw new InvalidOperationException($"xfix patch {id} cannot be undone: {why}");
        if (s.Unfinished == Returning) return Return();
        var kept = s.Unfinished != null && s.Kept != null ? s.Kept : Path.Combine(keptRoot, id, Path.GetFileName(s.ModDir));
        // stopped before the patch it replaces was out: the folder there is still that one's, also when a stop between two drives
        // left its copy in the backups
        var old = s.Unfinished == Writing && s.Replaces != null ? Session(stateDir, s.Replaces) : null;
        if (Directory.Exists(s.ModDir) && old is not { Outcome: null })
        {
            kept = Util.SafeMove.Free(kept);   // a stop on the way to another drive can leave a whole copy there
            var before = (s.Unfinished, s.Pid, s.Kept);
            (s.Unfinished, s.Pid, s.Kept) = (s.Unfinished ?? Undoing, Environment.ProcessId, kept);   // one that was never whole stays marked so
            Util.Json.Write(file, s);
            try { Util.SafeMove.Folder(s.ModDir, kept); }
            catch when (Directory.Exists(s.ModDir) && !Directory.Exists(kept))
            {
                // nothing moved: marked as begun, the next undo would not look whether the player edited it since
                (s.Unfinished, s.Pid, s.Kept) = before;
                Util.Json.Write(file, s);
                throw;
            }
        }
        else if (!Directory.Exists(kept))
        {
            s.Outcome = $"undone {now:s} (it was never written)";
            return Return();
        }
        var entry = Ledger.Make("revert", $"undo {Kind(s)} {id}: the mod folder '{Path.GetFileName(s.ModDir)}' ({s.Plugin}) moved out of MO2's mods into {kept}",
            now, [Path.Combine(kept, s.Plugin)], [s.Sha], $"undo of a Concord {Kind(s)}", source, kept);
        Ledger.Append(ledgerFile, [entry]);
        s.Outcome = $"undone {now:s}";
        s.Kept = kept;
        return Return();

        XfixWriteSession Return()
        {
            if (bringBack && s.Replaces != null)
            {
                (s.Unfinished, s.Pid) = (Returning, Environment.ProcessId);
                Util.Json.Write(file, s);
                // the patch is undone already: an earlier one that cannot come back stays in the backups, and the caller says so
                try { BringBack(stateDir, ledgerFile, s.Replaces, source, now); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException) { s.Pid = null; Util.Json.Write(file, s); return s; }
            }
            (s.Unfinished, s.Pid) = (null, null);
            Util.Json.Write(file, s);
            return s;
        }
    }

    /// <summary>The patches this one took the place of, the last one first.</summary>
    public static List<XfixWriteSession> Earlier(string stateDir, XfixWriteSession s)
    {
        var all = Changes(stateDir);
        var l = new List<XfixWriteSession>();
        while (s.Replaces is { } id && all.FirstOrDefault(x => x.Id == id) is { } e && !l.Contains(e)) l.Add(s = e);
        return l;
    }
    public static string FileOf(string stateDir, string id) => Path.Combine(SessionsDir(stateDir), id + ".json");

    private static XfixWriteSession? Session(string stateDir, string id) => Util.Json.Read<XfixWriteSession>(FileOf(stateDir, id));

    /// <summary>A patch that is not on record as out is in its place. Not when its whole copy is in the backups and the folder
    /// there is without its plugin: a stop between two drives, and somebody else's folder.</summary>
    internal static bool NeverLeft(XfixWriteSession s) => Directory.Exists(s.ModDir) && (File.Exists(Path.Combine(s.ModDir, s.Plugin)) || !Directory.Exists(s.Kept));

    /// <summary>Moves a patch that another one had replaced from the backups to its place again. False when it cannot: its
    /// folder is gone from the backups, or the place is taken.</summary>
    internal static bool BringBack(string stateDir, string ledgerFile, string id, string source, DateTime now)
    {
        var file = Path.Combine(SessionsDir(stateDir), id + ".json");
        if (!File.Exists(file) || Util.Json.Read<XfixWriteSession>(file) is not { Kept: { } kept } s) return false;
        // in its place already: Concord was stopped before it went out, or after it was back (between two drives the copy in the
        // backups is there too). One that is not on record as out never left, so what the player changed there stays
        var there = Whole(s) || (s.Outcome == null ? NeverLeft(s) : Directory.Exists(s.ModDir) && !Directory.Exists(kept));
        if (!there && (!Directory.Exists(kept) || Directory.Exists(s.ModDir)) || Work.Workspace.Elsewhere(stateDir, s.ModDir) != null) return false;
        if (!there) Util.SafeMove.Folder(kept, s.ModDir);
        var entry = Ledger.Make("patch", $"the earlier patch {id} is back: the mod folder '{Path.GetFileName(s.ModDir)}' ({s.Plugin}) moved out of the backups",
            now, [Path.Combine(s.ModDir, s.Plugin)], [s.Sha], "the patch that replaced it was undone or not written", source, null);
        Ledger.Append(ledgerFile, [entry]);
        (s.Outcome, s.Kept, s.Unfinished, s.Pid) = (null, null, null, null);
        Util.Json.Write(file, s);
        return true;
    }
}
