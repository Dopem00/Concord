using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Util;
using Concord.Core.Xfix;

namespace Concord.Core.Verify;

/// <summary>One mod folder Concord wrote, and whether it still fits the list. State is one of PatchRefresh's words. Action
/// says what a refresh does with it: "rebuild", "remove" or "none"; Blocked = why a refresh leaves one alone that is not
/// right.</summary>
public sealed class PatchRow
{
    /// <summary>The id of the writer's own change; an ITM copy has none, so it is the plugin's name.</summary>
    public string Id { get; set; } = "";
    /// <summary>"xfix", "clash", "land" (named, never checked), "link", "itm", "face", "recipe" or "update".</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string State { get; set; } = PatchRefresh.Right;
    public string Why { get; set; } = "";
    /// <summary>The plugin is on in MO2 and this file is the one the game loads.</summary>
    public bool Enabled { get; set; }
    public string Action { get; set; } = "none";
    public string? Blocked { get; set; }
    /// <summary>What the player has to answer again before it can be refreshed.</summary>
    public List<string> Ask { get; set; } = [];
    /// <summary>What the new patch changes (the first 20).</summary>
    public List<string> Items { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public string OldSha { get; set; } = "";
    /// <summary>The new file's SHA-256, or for a link fix the one of its edits. Null when nothing was made.</summary>
    public string? NewSha { get; set; }
    /// <summary>The other profiles of MO2 that have this patch on.</summary>
    public List<string> OtherProfiles { get; set; } = [];
    /// <summary>A cleaned copy: only its plugin was compared, not the masters it was cleaned against.</summary>
    public bool PluginOnly { get; set; }
}

public sealed class PatchReport
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    /// <summary>xEdit was asked about every cleaned copy.</summary>
    public bool RunXedit { get; set; }
    public List<PatchRow> Patches { get; set; } = [];
    /// <summary>Concord's other mod folders: seen, not checked.</summary>
    public List<string> NotChecked { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    /// <summary>Stands for what a refresh would write: the window sends back the one it showed.</summary>
    public string Key { get; set; } = "";
    public int Rebuild => Patches.Count(p => p.Action == "rebuild");
    public int Remove => Patches.Count(p => p.Action == "remove");
    /// <summary>Not right, and a refresh cannot help.</summary>
    public int Waiting => Patches.Count(p => p.State != PatchRefresh.Right && p.Action == "none" && (p.Kind != "land" || p.Blocked != null));
}

/// <summary>One patch of a refresh: which change was replaced (OldId) by which (NewId, null when the patch was only taken
/// out), and where the old folder is kept.</summary>
public sealed class PatchStep
{
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string ModDir { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string Action { get; set; } = "";
    public string OldId { get; set; } = "";
    public string OldSha { get; set; } = "";
    public string? OldKept { get; set; }
    public string? NewId { get; set; }
    public string? NewSha { get; set; }
    public string? NewModDir { get; set; }
    /// <summary>The files in the new folder when the step was done: another one there later is not Concord's.</summary>
    public List<string>? Files { get; set; }
    public bool Done { get; set; }
    public bool Undone { get; set; }
    /// <summary>Where the undo of a stopped refresh put the new patch Concord had begun: it may hold the player's edit.</summary>
    public string? BegunKept { get; set; }
    /// <summary>Records of the same folder from before the refresh, of patches deleted by hand: none of them is a patch made since.</summary>
    public List<string>? Stale { get; set; }
    /// <summary>Why the undo of a stopped refresh left this one as it is.</summary>
    public string? Left { get; set; }
    /// <summary>The files of a kind that is written file by file (PatchRefreshFiles.cs).</summary>
    public List<PatchFile>? Set { get; set; }
    /// <summary>The undo of a stopped refresh began to note the files that stay in the writer's own records.</summary>
    public bool Noting { get; set; }
    /// <summary>The player took out a part of it with its own undo; the part the refresh had taken out is back.</summary>
    public bool PartBack { get; set; }
}

public sealed class PatchRefreshSession
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public List<PatchStep> Steps { get; set; } = [];
    public string? Outcome { get; set; }
    /// <summary>The Concord process at work; still there later, it was stopped half way.</summary>
    public int? Pid { get; set; }
    /// <summary>What a stop between two drives had left in MO2's mods folder, in the backups now.</summary>
    public List<string>? PutAway { get; set; }
}

/// <summary>Where a refresh works.</summary>
public sealed record PatchPlaces(string StateDir, string BackupsDir, string LedgerFile)
{
    public string XfixKept => Path.Combine(BackupsDir, "xfix");
    public string LinkKept => Path.Combine(BackupsDir, "linkfix");
    public string ItmKept => Path.Combine(BackupsDir, "itm");
}

/// <summary>A patch to write. Write gets the step to fill in and the ledger file to use. When it throws, Apply brings the
/// old patch back.</summary>
public sealed record PatchJob(PatchRow Row, string ModDir, Action<PatchStep, string> Write)
{
    /// <summary>The files it replaces in their place, for the kinds of PatchRefreshFiles.cs.</summary>
    public IReadOnlyList<PatchFileJob>? Set { get; init; }
}

/// <summary>"Refresh my Concord patches": a patch holds whole records, so when the mod it was made from is updated the patch
/// brings the old values back. Each patch is planned again without itself in the list and compared with what is there; the
/// ones that differ are written again by their own writer, all or none, with one undo for all of them. Other people's
/// patches are followed elsewhere (docs/steward/PATCH-TRACKING.md).</summary>
public static partial class PatchRefresh
{
    public const string Right = "right", SourceChanged = "source changed", NotNeeded = "no longer needed", ChangedByYou = "changed by you",
        TooEarly = "loads too early", AskAgain = "ask again", Unchecked = "not checked";

    public static string PreviewFile(string stateDir) => Path.Combine(stateDir, "patch-refresh.json");
    public static string SessionsDir(string stateDir) => Path.Combine(stateDir, "patch-refresh-changes");
    public static string FileOf(string stateDir, string id) => Path.Combine(SessionsDir(stateDir), id + ".json");

    /// <summary>What a refresh would write, to compare a preview with the list as it is now.</summary>
    public static string Fingerprint(PatchReport r) =>
        string.Join("\n", r.Patches.Where(p => p.Action != "none").Select(p => $"{p.Kind}|{p.Id}|{p.Action}|{p.OldSha}|{p.NewSha}|{string.Join(",", p.OtherProfiles)}"));

    /// <summary>The preview goes to its file, with its key.</summary>
    public static void SavePreview(string stateDir, PatchReport r)
    {
        r.Key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Fingerprint(r))))[..16].ToLowerInvariant();
        Json.Write(PreviewFile(stateDir), r);
    }

    // ---- which records a patch holds, and what loads after it ----------------------------------------------------------

    /// <summary>For each patch (its index in the load order): the plugins after it that change a record it holds, with the
    /// number of records. ours: Concord's own patches, which may stand on each other.</summary>
    public static Dictionary<int, Dictionary<string, int>> LoadedAfter(XfixLoadOrder lo, IReadOnlyCollection<int> patches, IReadOnlySet<int> ours, List<string> broken)
    {
        var after = patches.ToDictionary(p => p, _ => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        if (patches.Count == 0) return after;
        var sigs = new HashSet<uint>();
        var held = patches.ToDictionary(p => p, p => Held(lo, p, sigs));
        var first = patches.Min();
        lo.Walk(sigs.Contains, (i, rec) =>
        {
            if (i <= first || ours.Contains(i)) return;
            var key = lo.Resolve(i, rec.FormId);
            foreach (var p in patches)
                if (p < i && held[p].Contains(key)) after[p][lo.Plugins[i].Name] = after[p].GetValueOrDefault(lo.Plugins[i].Name) + 1;
        }, broken.Add);
        return after;
    }

    /// <summary>The records plugin p holds, without the cells and worlds that are only there to hold others.</summary>
    public static HashSet<ulong> Held(XfixLoadOrder lo, int p, HashSet<uint>? sigs = null)
    {
        return Held(lo.Plugins[p].Path, id => lo.Resolve(p, id), sigs);
    }

    /// <summary>The same with key's names for the records, for a file that is in no load order.</summary>
    public static HashSet<T> Held<T>(string path, Func<uint, T> key, HashSet<uint>? sigs = null)
    {
        var (keys, parents) = (new HashSet<T>(), new HashSet<T>());
        EspRecords.Walk(path, null, r =>
        {
            keys.Add(key(r.FormId));
            sigs?.Add(r.Sig);
            if (r.ParentCell != 0) parents.Add(key(r.ParentCell));
            if (r.ParentWorld != 0) parents.Add(key(r.ParentWorld));
        });
        keys.ExceptWith(parents);
        return keys;
    }

    // ---- a link fix against the record it was made from ----------------------------------------------------------------

    /// <summary>Is the patch's record what these edits make of the source's record? Compared by value: houseCARL writes the
    /// record anew, so its bytes differ from the source's anyway. Null when houseCARL did not read one of them whole.</summary>
    public static bool? SameAfter(JsonArray source, IEnumerable<LinkFixOp> ops, JsonArray patch)
    {
        if (Values(source) is not { } a || Values(patch) is not { } b) return null;
        // a list's own line says how many entries it has: the entries are compared, not that line
        var lists = Containers(a);
        lists.UnionWith(Containers(b));
        foreach (var o in ops) a = Edited(a, o);
        return Plain(a, lists).SetEquals(Plain(b, lists));
    }

    /// <summary>A record as houseCARL reads it: path and value. Null when it was cut.</summary>
    private static List<(string Path, string Value)>? Values(JsonArray fields)
    {
        var l = new List<(string, string)>();
        foreach (var f in fields)
        {
            if (f?["path"]?.ToString() is not { } path) continue;
            if (path is "…" or "...") return null;
            if (f["value"] is JsonValue v) l.Add((path, v.ToString().Trim()));
        }
        return l;
    }

    private static HashSet<string> Containers(List<(string Path, string Value)> l)
    {
        var up = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, _) in l)
            for (var i = 1; i < path.Length; i++)
                if (path[i] is '.' or '[') up.Add(path[..i]);
        return up;
    }

    private static HashSet<(string, string)> Plain(List<(string Path, string Value)> l, HashSet<string> containers) =>
        l.Where(x => !containers.Contains(x.Path) && x.Value.Length > 0 && !x.Value.StartsWith("null", StringComparison.OrdinalIgnoreCase) &&
                     x.Path is not ("FormVersion" or "Version2" or "VersionControl")).Select(x => (x.Path, x.Value.ToLowerInvariant())).ToHashSet();

    private static bool Under(string path, string at) =>
        path == at || path.StartsWith(at + ".", StringComparison.Ordinal) || path.StartsWith(at + "[", StringComparison.Ordinal);

    private static List<(string Path, string Value)> Edited(List<(string Path, string Value)> l, LinkFixOp o)
    {
        var at = o.Key != null ? $"{o.FieldPath}[{o.Key}]" : o.FieldPath;
        if (o.Verb != "Remove")
            return [.. l.Select(x => Under(x.Path, at) && x.Value.Equals(o.Target, StringComparison.OrdinalIgnoreCase) ? (x.Path, o.Value ?? "") : x)];
        var left = l.Where(x => !Under(x.Path, at));
        if (!int.TryParse(o.Key, out var gone)) return [.. left];
        // the entries after the removed one move up by one
        var list = o.FieldPath + "[";
        return [.. left.Select(x =>
        {
            if (!x.Path.StartsWith(list, StringComparison.Ordinal)) return x;
            var end = x.Path.IndexOf(']', list.Length);
            return end > 0 && int.TryParse(x.Path.AsSpan(list.Length, end - list.Length), out var n) && n > gone ? ($"{list}{n - 1}{x.Path[end..]}", x.Value) : x;
        })];
    }

    [GeneratedRegex(@"\[\d+\]")] private static partial Regex Index();
    [GeneratedRegex(@"^[0-9A-Fa-f]{6}:.+\.es[pml]$", RegexOptions.IgnoreCase)] private static partial Regex Link();

    /// <summary>Broken links the player may have pointed at another record when the patch was written: target -> the link the
    /// patch has more of than the source in the same place. A guess: only good when the patch is what it makes.</summary>
    public static Dictionary<string, string> PointedElsewhere(JsonArray source, IEnumerable<string> targets, JsonArray patch)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Values(source) is not { } a || Values(patch) is not { } b) return found;
        static string Place(string path) => Index().Replace(path, "[]");
        static int Count(List<(string Path, string Value)> l, string place, string v) =>
            l.Count(x => Place(x.Path) == place && x.Value.Equals(v, StringComparison.OrdinalIgnoreCase));
        foreach (var t in targets)
            foreach (var place in a.Where(x => x.Value.Equals(t, StringComparison.OrdinalIgnoreCase)).Select(x => Place(x.Path)).Distinct())
                if (b.Where(x => Place(x.Path) == place && Link().IsMatch(x.Value)).Select(x => x.Value).FirstOrDefault(v => Count(b, place, v) > Count(a, place, v)) is { } to)
                    found.TryAdd(t, to);
        return found;
    }

    // ---- all or none -----------------------------------------------------------------------------------------------------

    /// <summary>Writes the jobs in their order. When one fails, it and the ones before it go back, last one first, and Apply
    /// throws. If one does not go back, the refresh stays half done and its undo can be run again. The history gets one entry
    /// per patch.</summary>
    public static PatchRefreshSession Apply(IReadOnlyList<PatchJob> jobs, PatchPlaces at, ISet<string> running, string source, DateTime now)
    {
        XfixWrite.RefuseWhileRunning(running, "written");
        if (jobs.Count == 0) throw new InvalidOperationException("nothing to refresh");
        var s = new PatchRefreshSession { Id = now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4], When = now.ToString("yyyy-MM-ddTHH:mm:ss.fff"), Pid = Environment.ProcessId };
        var file = FileOf(at.StateDir, s.Id);
        foreach (var j in jobs)
        {
            var step = new PatchStep
            {
                Kind = j.Row.Kind, Title = j.Row.Title, ModDir = j.ModDir, Plugin = j.Row.Plugin, Action = j.Row.Action, OldId = j.Row.Id, OldSha = j.Row.OldSha,
                // xEdit takes minutes: a copy there after a stop that is not this one is the player's
                NewSha = j.Row.Kind == "itm" && j.Row.Action != "remove" ? j.Row.NewSha : null,
            };
            var begun = false;
            try
            {
                var stale = Open(step, at).Where(x => x != step.OldId).ToList();
                if (stale.Count > 0) step.Stale = stale;
                if (j.Set != null) SetUp(step, j.Set, at, s.Id, s.Steps.Count + 1);
                else if (!FileIs(Path.Combine(step.ModDir, step.Plugin), step.OldSha)) throw new InvalidOperationException($"{step.Plugin} has changed since the preview");
                s.Steps.Add(step);
                begun = true;
                Json.Write(file, s);
                OneEntry(at, l => j.Write(step, l), step.Action == "remove" ? "revert" : "patch",
                    () => step.Action == "remove" ? "; it was not needed any more" : $"; it takes the place of the one before, kept in {step.OldKept}");
                if (step.Action != "remove" && step.Set == null)
                {
                    // MO2's own notes on the mod: category, comments
                    var dir = step.NewModDir ?? step.ModDir;
                    if (step.OldKept != null && File.Exists(Path.Combine(step.OldKept, "meta.ini"))) AtomicFile.Copy(Path.Combine(step.OldKept, "meta.ini"), Path.Combine(dir, "meta.ini"));
                    step.Files = FilesIn(dir);
                }
                step.Done = true;
                if (s.Steps.Count == jobs.Count) s.Pid = null;   // finished with the last one, in the same write
                Json.Write(file, s);
            }
            catch (Exception e)
            {
                s.Pid = Environment.ProcessId;
                var before = s.Steps.Count - (begun ? 1 : 0);
                var stuck = new List<string>();
                foreach (var d in Enumerable.Reverse(s.Steps))
                    try { TakeBack(d, at, running, source, now, () => Json.Write(file, s)); d.Undone = true; }
                    catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException) { stuck.Add($"{Path.GetFileName(d.ModDir)}: {x.Message}"); }
                // with one still out, it stays half done: that is said until its undo worked
                if (stuck.Count == 0) (s.Outcome, s.Pid) = ($"not done: '{Path.GetFileName(j.ModDir)}' failed and everything went back", null);
                try { Json.Write(file, s); }
                // a full disk: the record from before still names every step, and with everything back none is needed
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { if (stuck.Count == 0) File.Delete(file); }
                throw new InvalidOperationException((stuck.Count == 0 ? "nothing refreshed: " : "the refresh stopped half way: ") + $"'{Path.GetFileName(j.ModDir)}' could not be written ({e.Message.TrimEnd('.')}). " +
                    (stuck.Count > 0 ? $"These did not go back by themselves: {string.Join("; ", stuck)}. When nothing is in the way any more, press Undo on the page My Concord patches ('concord patches undo {s.Id} --apply')"
                        : before > 0 ? $"The {before} written before it went back too. All patches are as they were." : "All patches are as they were."), e);
            }
        }
        return s;
    }

    /// <summary>The writers log the old patch going out and the new one coming in; the history gets the one entry that
    /// matters. When the write fails, it gets all of them.</summary>
    private static void OneEntry(PatchPlaces at, Action<string> write, string kind, Func<string> more)
    {
        var scratch = Path.Combine(SessionsDir(at.StateDir), $"ledger-{Guid.NewGuid():N}.tmp");
        try
        {
            write(scratch);
            if (Ledger.Read(scratch, raw: true).LastOrDefault(x => x.Kind == kind) is not { } e) return;
            e.What += more();   // its id stays: the writer has it in its own record
            Ledger.Append(at.LedgerFile, [e]);
        }
        catch
        {
            if (File.Exists(scratch)) Ledger.Append(at.LedgerFile, Ledger.Read(scratch, raw: true));
            throw;
        }
        finally { File.Delete(scratch); }
    }

    /// <summary>What a stop between two drives left in MO2's mods folder goes into the backups: MO2 would show it as a mod.</summary>
    private static void PutAway(PatchRefreshSession s, PatchPlaces at)
    {
        foreach (var d in s.Steps.SelectMany(x => new[] { x.ModDir, x.NewModDir ?? x.ModDir }).Distinct(StringComparer.OrdinalIgnoreCase)
                     .Where(d => Work.Workspace.Elsewhere(at.StateDir, d) == null).SelectMany(SafeMove.Leftovers))
        {
            var to = SafeMove.Free(Path.Combine(at.BackupsDir, "leftovers", s.Id, Path.GetFileName(d)));
            (s.PutAway ??= []).Add(to);
            Json.Write(FileOf(at.StateDir, s.Id), s);
            SafeMove.Folder(d, to);
        }
    }

    /// <summary>The refresh had begun this xEdit fix or "Put mine back" patch, and the old one had not left its place.</summary>
    private static bool Untouched(PatchStep s, PatchPlaces at) => !s.Done && s.Kind is "xfix" or "clash" &&
        XfixOf(at, s.OldId) is { Outcome: null } old && XfixWrite.NeverLeft(old) && Work.Workspace.Elsewhere(at.StateDir, s.ModDir) == null;

    /// <summary>What a stopped refresh had done and not yet written into the history.</summary>
    private static void LostEntries(PatchPlaces at)
    {
        foreach (var f in Directory.GetFiles(SessionsDir(at.StateDir), "ledger-*.tmp"))
        {
            var there = File.Exists(at.LedgerFile) ? Ledger.Read(at.LedgerFile).Select(x => x.Id).ToHashSet() : [];
            if (Ledger.Read(f, raw: true).Where(x => !there.Contains(x.Id)).ToList() is { Count: > 0 } lost) Ledger.Append(at.LedgerFile, lost);
            File.Delete(f);
        }
    }

    /// <summary>The refreshes, newest first (by their time to the millisecond: two can share the second in their ids).</summary>
    public static List<PatchRefreshSession> Changes(string stateDir)
    {
        var dir = SessionsDir(stateDir);
        if (!Directory.Exists(dir)) return [];
        var list = new List<PatchRefreshSession>();
        foreach (var f in Directory.GetFiles(dir, "*.json"))
            try { if (Json.Read<PatchRefreshSession>(f) is { } s) list.Add(s); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        list.Sort((a, b) => string.CompareOrdinal(b.When, a.When));
        return list;
    }

    /// <summary>What a stop left half done, in plain words; null when nothing is.</summary>
    public static string? HalfDone(PatchRefreshSession s) =>
        s.Pid != null && s.Outcome == null ? "a refresh of your patches was not finished: some may be new, some old and some missing. Undo puts the old ones back" : null;

    /// <summary>Can the whole refresh be taken back: every new patch is as it was written, and every old one is still kept.
    /// One that was stopped half way has no such whole: what can go back goes, the rest stays and is named.</summary>
    public static (bool Ok, string Why) Undoable(PatchRefreshSession s, PatchPlaces at)
    {
        if (s.Outcome != null) return (false, $"it was {s.Outcome} already");
        var stopped = HalfDone(s) != null;
        var open = s.Steps.Where(x => !x.Undone && x.Left == null).ToList();
        var gone = "";
        if (!stopped && open.Select(x => Work.Workspace.Elsewhere(at.StateDir, x.ModDir)).FirstOrDefault(x => x != null) is { } far) return (false, far);
        List<(bool Moves, string Why)> all;
        try
        {
            var outAlready = open.Where(x => TakenOut(x, at)).ToList();
            open.RemoveAll(outAlready.Contains);
            // what the player took out holds nobody else up, unless a file they can move away is in its place
            gone = string.Join(". ", outAlready.Select(x => Said(x, ClosedBlock(x, at) is { Moves: false } lost ? CannotComeBack(lost) : TakenOutWords(x, at), at)));
            all = [.. open.Select(x => (Step: x, Block: Blocks(x, at))).Concat(outAlready.Select(x => (Step: x, Block: ClosedBlock(x, at))).Where(x => x.Block is { Moves: true })).Where(x => x.Block != null).Select(x => (x.Block!.Moves, Said(x.Step, x.Block.Why + IfDeleted(x.Step, x.Block, stopped) + (stopped && !x.Block.Moves && Staying(x.Step, at) != null ? RestGoesBack : ""), at)))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (false, e.Message.TrimEnd('.')); }
        if (all.Count == 0) return (true, gone);
        if (!stopped) return (false, all[0].Why);
        var (stay, wait) = (all.Where(x => !x.Moves).Select(x => x.Why).ToList(), all.Where(x => x.Moves).Select(x => x.Why).ToList());
        return (true, string.Join(". ", new[] { stay.Count > 0 ? "these stay as they are now: " + string.Join("; ", stay) : "", wait.Count > 0 ? "something is in the way: " + string.Join("; ", wait) : "", gone }.Where(x => x != "")));
    }

    /// <summary>The patches from before that an undo would bring back now.</summary>
    public static List<PatchStep> GoingBack(PatchRefreshSession s, PatchPlaces at) => [.. s.Steps.Where(x => !x.Undone && x.Left == null && (TakenOut(x, at) ? ClosedFiles(x, at).Count > 0 && ClosedBlock(x, at) == null : Blocks(x, at) == null))];

    private static string Said(PatchStep s, string why, PatchPlaces at)
    {
        var kept = s.Set != null ? s.OldKept : s.Kind switch { "itm" => ItmKeptOf(s, at), "link" => LinkOf(at, s.OldId)?.Kept, _ => XfixOf(at, s.OldId)?.Kept };
        return $"'{Path.GetFileName(s.ModDir)}': {why}" + (Directory.Exists(kept) ? $". The patch from before is kept in {kept}" : "");
    }

    /// <summary>Takes a refresh back, last patch first. All of them are asked before the first one moves.</summary>
    public static PatchRefreshSession Undo(PatchRefreshSession s, PatchPlaces at, ISet<string> running, string source, DateTime now)
    {
        XfixWrite.RefuseWhileRunning(running, "undone");
        var (ok, no) = Undoable(s, at);
        if (!ok) throw new InvalidOperationException($"refresh {s.Id} cannot be undone: {no}. Nothing was changed.");
        var stopped = HalfDone(s) != null;
        s.Pid = Environment.ProcessId;   // a stop between two of them leaves it half done
        try
        {
            Json.Write(FileOf(at.StateDir, s.Id), s);
            if (stopped) { LostEntries(at); PutAway(s, at); }
            var wait = new List<string>();
            foreach (var step in Enumerable.Reverse(s.Steps).Where(x => !x.Undone && x.Left == null))
            {
                if (TakenOut(step, at))
                {
                    var (words, closed) = (TakenOutWords(step, at), ClosedFiles(step, at));
                    if (ClosedBlock(step, at) is { } hold)
                    {
                        if (hold.Moves) { wait.Add(Said(step, hold.Why, at)); continue; }
                        (words, closed) = (CannotComeBack(hold), []);
                    }
                    if (closed.Count > 0) { SetBack(step, at, source, now, [.. step.Set!.Except(closed)]); step.PartBack = true; }
                    step.Left = Said(step, words, at);
                    Json.Write(FileOf(at.StateDir, s.Id), s);
                    continue;
                }
                var why = stopped ? Blocks(step, at) : null;
                if (why == null)
                    try { TakeBack(step, at, running, source, now, () => Json.Write(FileOf(at.StateDir, s.Id), s)); }
                    catch (InvalidOperationException) when (stopped && (why = Blocks(step, at)) != null) { }
                // its writer took another name when a stop had left a copy under that one
                if (step.BegunKept != null && Path.GetFileName(Path.GetDirectoryName(step.BegunKept)) is { } begun &&
                    (step.Kind == "link" ? LinkOf(at, begun)?.Kept : XfixOf(at, begun)?.Kept) is { } kept) step.BegunKept = kept;
                if (!Directory.Exists(step.BegunKept)) step.BegunKept = null;
                if (why == null) step.Undone = true;
                else if (why.Moves) wait.Add(Said(step, why.Why + IfDeleted(step, why, stopped), at));
                else
                {
                    var rest = Staying(step, at);
                    if (rest != null)
                    {
                        SetBack(step, at, source, now, rest);
                        step.Noting = true;
                        Json.Write(FileOf(at.StateDir, s.Id), s);
                        NoteStaying(step, at, rest);
                    }
                    step.Left = Said(step, why.Why + (rest != null ? RestGoesBack : ""), at);
                    // the new one was never made: its record goes, and the old one's says again that it is in its place
                    if (Untouched(step, at) && NewIdOf(step, at) is { } none) XfixWrite.Undo(at.StateDir, at.XfixKept, at.LedgerFile, none, running, source, now);
                }
                Json.Write(FileOf(at.StateDir, s.Id), s);
            }
            // the player can move that away: only then is the refresh over
            if (wait.Count > 0) throw new InvalidOperationException(string.Join("; ", wait));
            var left = s.Steps.Where(x => x.Left != null).Select(x => x.Left).ToList();
            (s.Outcome, s.Pid) = ($"undone {now:s}" + (left.Count == 0 ? "" : $", but not all of it: {string.Join("; ", left)}"), null);
            Json.Write(FileOf(at.StateDir, s.Id), s);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            throw new InvalidOperationException($"the undo stopped before it was finished ({e.Message.TrimEnd('.')}). Some patches may still be the new ones. " +
                $"When nothing is in the way any more, press Undo again ('concord patches undo {s.Id} --apply')", e);
        }
        return s;
    }

    private static XfixWriteSession? XfixOf(PatchPlaces at, string? id) => XfixWrite.Changes(at.StateDir).FirstOrDefault(x => x.Id == id);
    private static LinkFixSession? LinkOf(PatchPlaces at, string? id) => LinkFix.Changes(at.StateDir).FirstOrDefault(x => x.Id == id);

    /// <summary>The new patch's id. A step Concord was stopped in has none yet: it is found by the patch it replaces.</summary>
    private static string? NewIdOf(PatchStep s, PatchPlaces at) => s.NewId ?? (s.Done || s.Action == "remove" ? null : s.Kind switch
    {
        "xfix" or "clash" => XfixWrite.Changes(at.StateDir).FirstOrDefault(x => x.Replaces == s.OldId && x.Outcome == null)?.Id,
        "link" => LinkFix.Changes(at.StateDir).FirstOrDefault(x => x.Replaces == s.OldId && x.Outcome == null)?.Id,
        _ => null,
    });

    /// <summary>The folder the old cleaned copy went to: ItmClean.Undo names it by the time and the folder.</summary>
    private static string? ItmKeptOf(PatchStep s, PatchPlaces at) => s.OldKept ?? ItmKeptAs(s, at, s.OldSha);

    private static string? ItmKeptAs(PatchStep s, PatchPlaces at, string? sha) => Directory.Exists(at.ItmKept)
        ? Directory.GetDirectories(at.ItmKept, "*" + Path.GetFileName(s.ModDir)).Where(d => FileIs(Path.Combine(d, s.Plugin), sha)).Order(StringComparer.Ordinal).LastOrDefault() : null;

    /// <summary>A new patch whose undo was stopped after its folder went out: the one it replaced is still to come back.</summary>
    private static XfixWriteSession? Returning(PatchStep s, PatchPlaces at) => s.Kind is "xfix" or "clash"
        ? XfixWrite.Changes(at.StateDir).FirstOrDefault(x => x.Replaces == s.OldId && x.Outcome != null && XfixWrite.HalfDone(x) != null) : null;

    private static List<string> FilesIn(string dir) => [.. Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f)).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>A file somebody put beside the new patch would go into the backups with it. MO2 writes meta.ini itself.</summary>
    private static string? Added(PatchStep s)
    {
        var dir = s.NewModDir ?? s.ModDir;
        if (!s.Done || s.Files == null || !Directory.Exists(dir)) return null;
        var more = FilesIn(dir).Except(s.Files, StringComparer.OrdinalIgnoreCase).Where(f => !f.Equals("meta.ini", StringComparison.OrdinalIgnoreCase)).ToList();
        return more.Count == 0 ? null : $"there are files in the folder that Concord did not write ({string.Join(", ", more.Take(3))}); move them out first";
    }

    /// <summary>A file another program holds is neither the same nor another one: that throws, and the caller tries again later.</summary>
    private static bool FileIs(string file, string? sha) => File.Exists(file) &&
        (Ledger.Sha256(file) ?? throw new IOException($"{file} cannot be read now: another program has it open. Close that program first")).Equals(sha, StringComparison.OrdinalIgnoreCase);

    /// <summary>The old patch is in its place and no new one is there: Concord was stopped before this step, or the player took
    /// the new patch back on its own. A new cleaned copy can have the old one's bytes: then the old folder is still kept.
    /// With other bytes the old one is back, also when a stop between two drives left its copy in the backups.</summary>
    private static bool OldInPlace(PatchStep s, PatchPlaces at) => FileIs(Path.Combine(s.ModDir, s.Plugin), s.OldSha) &&
        !(s.Kind == "itm" && Directory.Exists(s.OldKept) && string.Equals(s.OldSha, s.NewSha, StringComparison.OrdinalIgnoreCase)) &&
        (NewIdOf(s, at) is not { } id || (s.Kind == "link" ? LinkOf(at, id)?.Outcome : XfixOf(at, id)?.Outcome) != null);

    /// <summary>Why a step cannot be taken back. Moves: the player only has to move something out of the way.</summary>
    private sealed record Block(string Why, bool Moves = false)
    {
        /// <summary>The mod folder itself is not there.</summary>
        public bool NoFolder { get; init; }
        public static implicit operator Block?(string? why) => why == null ? null : new(why);
    }

    /// <summary>Is the folder in the step's place a patch of Concord's own that is in use: the player made it again.</summary>
    private static bool MadeAgain(PatchStep s, PatchPlaces at) => s.Kind switch
    {
        "itm" => File.Exists(Path.Combine(s.ModDir, ItmClean.ManifestName)),
        _ => Open(s, at).Any(x => s.Stale?.Contains(x) != true),
    };

    /// <summary>The records that say the step's folder holds their patch.</summary>
    private static IEnumerable<string> Open(PatchStep s, PatchPlaces at) => s.Kind switch
    {
        "itm" => [],
        "link" => LinkFix.Changes(at.StateDir).Where(x => x.Outcome == null && !LinkFix.NotWritten(x) && x.ModDir.Equals(s.ModDir, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id),
        _ => XfixWrite.Changes(at.StateDir).Where(x => x.Outcome == null && x.ModDir.Equals(s.ModDir, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id),
    };

    /// <summary>Why this step cannot be taken back now, or null.</summary>
    private static Block? Blocks(PatchStep s, PatchPlaces at)
    {
        const string Gone = "Concord has no record of the new one any more, so it cannot tell whose it is";
        // the old one still on record as in its place: it never went out, and somebody changed it there
        var never = !s.Done && (s.Kind switch { "itm" => ItmKeptOf(s, at) == null, "link" => LinkOf(at, s.OldId) is { Outcome: null }, _ => XfixOf(at, s.OldId) is { Outcome: null } });
        Block Again() => new("a mod folder of that name is there again. To get the old patch back, move that folder out of MO2's mods folder first", true);
        Block Taken() => never ? $"{s.Plugin} was changed since the refresh began, and the refresh had not got to it yet"
            : MadeAgain(s, at) ? "you made this patch again since then, and that one stays"
            : Again();
        if (Work.Workspace.Elsewhere(at.StateDir, s.ModDir) is { } far) return far;
        if (s.Set != null) return SetBlocks(s, at);
        if (OldInPlace(s, at)) return null;
        if (Added(s) is { } added) return new(added, true);
        if (s.NewModDir != null) FileIs(Path.Combine(s.NewModDir, s.Plugin), null);   // can it be read at all
        string? oldKept;
        if (s.Kind == "itm")
        {
            oldKept = ItmKeptOf(s, at);
            var file = Path.Combine(s.ModDir, s.Plugin);
            if ((s.Action == "remove" || never) && Directory.Exists(s.ModDir)) return Taken();
            if (!s.Done && s.NewSha != null && File.Exists(file) && !FileIs(file, s.NewSha)) return $"{s.Plugin} there is not the copy the refresh was making, so it is yours";
            // the new one out and the old one not in yet: its undo was stopped between the two
            var between = !Directory.Exists(s.ModDir) && ItmKeptAs(s, at, s.NewSha) != null;
            if (s.Done && s.Action != "remove" && !between && !FileIs(file, s.NewSha)) return $"{s.Plugin} has changed since it was written, or is gone";
        }
        else if (s.Kind == "link")
        {
            var made = LinkOf(at, NewIdOf(s, at));
            if (NewIdOf(s, at) != null && made == null) return Gone;
            if (made?.Outcome != null || made != null && LinkFix.NotWritten(made)) made = null;   // it is not there, only the old one is missing
            if (made != null && LinkFix.Undoable(made, at.StateDir) is (false, var why)) return Plain(s, why);
            if (Directory.Exists(s.ModDir) && !s.ModDir.Equals(made?.ModDir, StringComparison.OrdinalIgnoreCase)) return Taken();
            oldKept = LinkOf(at, s.OldId)?.Kept;
        }
        else
        {
            var made = XfixOf(at, NewIdOf(s, at));
            if (NewIdOf(s, at) != null && made == null) return Gone;
            if (made?.Outcome != null) made = null;
            if (made != null && XfixWrite.Undoable(made, at.StateDir) is (false, var why)) return Plain(s, why);
            if (Untouched(s, at)) return FileIs(Path.Combine(s.ModDir, s.Plugin), s.OldSha) ? null : Taken();
            // its copy is whole in the backups, and the folder there is not it
            if (!s.Done && Directory.Exists(s.ModDir) && XfixOf(at, s.OldId) is { Outcome: null }) return Again();
            // stopped between the two: the writer's own undo sees to the old one
            if (made != null && !s.Done) return null;
            if (made == null && Directory.Exists(s.ModDir)) return Taken();
            oldKept = XfixOf(at, s.OldId)?.Kept;
        }
        return oldKept == null || !FileIs(Path.Combine(oldKept, s.Plugin), s.OldSha) ? "the patch before it is not in Concord's backups any more, or it was changed there" : null;
    }

    /// <summary>A changed plugin in the words of a refresh: the writer's own advice (remove its folder) would leave the old one out.</summary>
    private static string Plain(PatchStep s, string why) => !File.Exists(Path.Combine(s.ModDir, s.Plugin)) ? why
        : $"{s.Plugin} was changed after Concord wrote it (by you or another tool), and going back would throw that change away";

    private static void TakeBack(PatchStep s, PatchPlaces at, ISet<string> running, string source, DateTime now, Action save)
    {
        if (s.Set != null) { SetBack(s, at, source, now); return; }
        if (OldInPlace(s, at)) { Settle(s, at, running, source, now); return; }
        var id = NewIdOf(s, at);
        // what MO2 noted on the mod since the refresh (its category, the player's notes) stays with it
        var mo2 = Path.Combine(s.NewModDir ?? s.ModDir, "meta.ini");
        var notes = s.Done && s.Action != "remove" && File.Exists(mo2) ? File.ReadAllBytes(mo2) : null;
        var begun = !s.Done && s.Action != "remove";
        if (begun && id != null)
        {
            s.BegunKept = s.Kind == "link" ? Path.Combine(at.LinkKept, id, Path.GetFileName(LinkOf(at, id)?.ModDir ?? s.ModDir)) : Path.Combine(at.XfixKept, id, Path.GetFileName(s.ModDir));
            save();
        }
        OneEntry(at, ledger =>
        {
            switch (s.Kind)
            {
                case "itm":
                    var kept = ItmKeptOf(s, at) ?? throw new InvalidOperationException("the cleaned copy before it is not in Concord's backups any more");
                    if (Directory.Exists(s.ModDir))
                    {
                        var to = Path.Combine(at.ItmKept, $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}-{Path.GetFileName(s.ModDir)}");
                        if (begun) { s.BegunKept = to; save(); }   // on record before it moves
                        SafeMove.Folder(s.ModDir, to);
                    }
                    ItmBack(kept, s.ModDir, s.Plugin, ledger, source, now);
                    break;
                case "link":
                    if (LinkOf(at, id) is { Outcome: null } made)
                    {
                        if (LinkFix.NotWritten(made)) LinkFix.CloseNotWritten(at.StateDir, made, now);
                        else LinkFix.Undo(at.StateDir, at.LinkKept, ledger, made.Id, running, source, now);
                    }
                    LinkBack(at, ledger, s.OldId, source, now);
                    break;
                default:
                    if (Returning(s, at) is { } r) XfixWrite.Undo(at.StateDir, at.XfixKept, ledger, r.Id, running, source, now);
                    else if (id != null && XfixOf(at, id)?.Outcome == null) XfixWrite.Undo(at.StateDir, at.XfixKept, ledger, id, running, source, now);
                    else XfixWrite.BringBack(at.StateDir, ledger, s.OldId, source, now);
                    break;
            }
            if (!FileIs(Path.Combine(s.ModDir, s.Plugin), s.OldSha)) throw new InvalidOperationException("the patch before it could not be brought back");
        }, "patch", () => s.Action == "remove" ? "" : "; the refreshed one is in Concord's backups");
        var back = Path.Combine(s.ModDir, "meta.ini");
        if (notes != null && !(File.Exists(back) && File.ReadAllBytes(back).AsSpan().SequenceEqual(notes))) AtomicFile.WriteAllBytes(back, notes);
    }

    /// <summary>The old patch is back, but a stop came before its record said so: without this it would count as undone, and
    /// no check would look at it again.</summary>
    private static void Settle(PatchStep s, PatchPlaces at, ISet<string> running, string source, DateTime now)
    {
        // its own way out had begun and the folder never moved: left like that, a later undo would not look at the file
        if (s.Kind is "xfix" or "clash" && XfixOf(at, s.OldId) is { Outcome: null, Unfinished: not null, Kept: not null }) XfixWrite.BringBack(at.StateDir, at.LedgerFile, s.OldId, source, now);
        // the player made the same patch again since: that one is there, and the old one stays in the backups
        var again = MadeAgain(s, at);
        if (s.Kind == "link") { if (!again && LinkOf(at, s.OldId) is { Outcome: not null, Kept: not null }) LinkBack(at, at.LedgerFile, s.OldId, source, now); }
        else if (Returning(s, at) is { } r) XfixWrite.Undo(at.StateDir, at.XfixKept, at.LedgerFile, r.Id, running, source, now);
        else if (!again && s.Kind != "itm" && XfixOf(at, s.OldId) is { Outcome: not null, Kept: not null }) XfixWrite.BringBack(at.StateDir, at.LedgerFile, s.OldId, source, now);
    }

    /// <summary>A link fix that was taken out goes back to its place in MO2's mods (or is there already, and only its record is
    /// put right).</summary>
    public static void LinkBack(PatchPlaces at, string ledger, string id, string source, DateTime now)
    {
        var s = LinkOf(at, id);
        // between two drives a stop leaves the copy in the backups too
        var there = s != null && FileIs(Path.Combine(s.ModDir, s.Plugin), s.Sha);
        if (s?.Kept == null || !there && !Directory.Exists(s.Kept)) throw new InvalidOperationException($"link fix {id} is not in Concord's backups any more");
        if (!there) SafeMove.Folder(s.Kept, s.ModDir);
        Ledger.Append(ledger, [Ledger.Make("patch", $"the earlier link fix {id} is back: the mod folder '{Path.GetFileName(s.ModDir)}' ({s.Plugin}) moved out of the backups",
            now, [Path.Combine(s.ModDir, s.Plugin)], [null], "the patch that took its place was undone or not written", source, null)]);
        (s.Outcome, s.Kept) = (null, null);
        Json.Write(LinkFix.FileOf(at.StateDir, id), s);
    }

    public static void ItmBack(string kept, string modDir, string plugin, string ledger, string source, DateTime now)
    {
        SafeMove.Folder(kept, modDir);
        Ledger.Append(ledger, [Ledger.Make("patch", $"the earlier cleaned copy of {plugin} is back: the mod folder '{Path.GetFileName(modDir)}' moved out of the backups",
            now, [Path.Combine(modDir, plugin)], [null], "the copy that took its place was undone or not written", source, null)]);
    }

    // ---- in plain words ----------------------------------------------------------------------------------------------------

    public static List<string> Lines(PatchReport r)
    {
        var l = new List<string> { r.Patches.Count == 0 ? "Concord has no patch in MO2's mods." : $"{r.Patches.Count} Concord patch(es), {r.Patches.Count(p => p.State == Right)} right." };
        foreach (var p in r.Patches)
        {
            l.Add($"  {p.Mod}: {Said(p.State)}. {p.Why}".TrimEnd());
            if (p.Blocked != null) l.Add($"    what to do: {p.Blocked}");
            l.AddRange(First(p.Ask.Select(a => "answer again: " + a).ToList()));
            l.AddRange(First(p.Items));
            l.AddRange(p.Notes.Select(n => "    note: " + n));
            if (p.State == Right && p.OtherProfiles.Count > 0) l.Add($"    note: checked only for the profile '{r.Profile}'. Also used by: {string.Join(", ", p.OtherProfiles)}");
        }
        if (r.NotChecked.Count > 0) l.Add($"  Not checked here: {string.Join(", ", r.NotChecked)}");
        l.AddRange(r.Notes.Select(n => "  Note: " + n));
        return l;

        // the words of the page
        static string Said(string state) => state switch { Right => "still right", SourceChanged => "out of date", NotNeeded => "not needed any more", AskAgain => "needs your answer", _ => state };

        static IEnumerable<string> First(List<string> all) =>
            all.Take(5).Select(x => "    " + x).Concat(all.Count > 5 ? [$"    ... {all.Count - 5} more"] : []);
    }
}
