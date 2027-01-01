using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>One decision kept in the workspace, in one shape for every kind (the History page's Decisions view, M11).
/// Kind: crash-verdict | pin | redo | setting | job | upstream | record-conflict | ignore. State is the kind's own word (a crash verdict,
/// a pin's same / DRIFT / gone, a redo edit's applied / lost / gone / changed / unhashed, a job decision's status, an
/// upstream finding's sent state).</summary>
public sealed class DecisionItem
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string What { get; set; } = "";
    public string State { get; set; } = "";
    public string? Value { get; set; }
    public string? Now { get; set; }
    public string? Mod { get; set; }
    public string? Why { get; set; }
    public string? When { get; set; }
    public string? By { get; set; }
    /// <summary>The file the decision is about (a pin's or redo edit's file), when it has one.</summary>
    public string? Target { get; set; }
    /// <summary>The workspace file the decision is kept in.</summary>
    public string Source { get; set; } = "";
    /// <summary>The state needs the user: a pin that drifted or is gone, a redo edit that was lost / is gone / changed.</summary>
    public bool NeedsYou { get; set; }
}

public sealed class DecisionList
{
    public string Format { get; set; } = "concord-decisions/1";
    public string Taken { get; set; } = "";
    public Dictionary<string, int> Counts { get; set; } = new();
    public int NeedsYou { get; set; }
    public List<DecisionItem> Items { get; set; } = [];
    /// <summary>Files that could not be read (named, never silently left out).</summary>
    public List<string> Problems { get; set; } = [];
}

/// <summary>`concord decide show --json`: every decision kept under decisions\ (and the ignore list) as one list,
/// written to state\decisions.json. Reads only; the pins' and redo edits' states are checked against the files now.</summary>
public static class DecisionLists
{
    public static readonly string[] Kinds = ["crash-verdict", "pin", "redo", "setting", "job", "upstream", "record-conflict", "ignore"];

    public static string FileFor(Workspace ws) => Path.Combine(ws.StateDir, "decisions.json");

    /// <summary>A text somebody typed or an older Concord stored, for showing.</summary>
    private static string? Told(string? text) => text == null ? null : Extract.Secrets.Hide(text);

    /// <param name="modsDir">MO2's mods folder for the redo edits' states (null: their states are "unchecked").</param>
    public static DecisionList Collect(Workspace ws, string? modsDir)
    {
        var l = new DecisionList { Taken = DateTime.Now.ToString("s") };
        void Try(string file, Action read)
        {
            try { read(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                l.Problems.Add($"{file}: {e.Message.Split('\n')[0]}");
            }
        }

        var verdicts = Verify.CrashLogs.VerdictFile(ws);
        Try(verdicts, () =>
        {
            foreach (var v in (Json.Read<Verify.CrashVerdictFile>(verdicts) ?? new()).Verdicts)
                l.Items.Add(new DecisionItem
                {
                    Kind = "crash-verdict", Id = v.Signature, What = v.Exception.Length > 0 ? $"{v.Signature} ({v.Exception})" : v.Signature,
                    State = v.Verdict, Mod = v.Mod, Why = v.Note.Length > 0 ? v.Note : null, When = v.At, Source = verdicts,
                });
        });

        var pins = Update.Pins.FileFor(ws.Root);
        Try(pins, () =>
        {
            foreach (var s in Update.Pins.Check(Update.Pins.Load(ws.Root)))
                l.Items.Add(new DecisionItem
                {
                    Kind = "pin", Id = s.Pin.Id, What = $"{Path.GetFileName(s.Pin.File)} {s.Pin.Key ?? "(whole file)"}", State = s.State,
                    Value = s.Pin.Value, Now = s.Now, Why = Told(s.Pin.Why), When = s.Pin.Date, Target = s.Pin.File, Source = pins, NeedsYou = s.State != "same",
                });
        });

        var redo = Update.RedoRecords.FileFor(ws.DecisionsDir);
        Try(redo, () =>
        {
            var data = Update.RedoRecords.Load(redo);
            foreach (var e in data.Edits)
            {
                var s = modsDir != null ? Update.RedoRecords.Check(e, modsDir) : null;
                l.Items.Add(new DecisionItem
                {
                    Kind = "redo", Id = e.Id, What = Told(e.Change)!, State = s?.State ?? "unchecked", Mod = e.Mod, Why = Told(e.Why), When = e.Added,
                    Target = s?.Path ?? (e.File.Length > 0 ? e.File : null), Value = Told(e.How), Source = redo,
                    NeedsYou = s != null && Update.RedoRecords.Owed(s),
                });
            }
        });

        var settings = Path.Combine(ws.DecisionsDir, "settings");
        if (Directory.Exists(settings))
            foreach (var f in Directory.GetFiles(settings, "*.json").Order(StringComparer.OrdinalIgnoreCase))
                Try(f, () =>
                {
                    if (Json.Read<Decide.SettingDecisionFile>(f) is not { } d) return;
                    var changes = d.Settings.Count(x => !x.Value.Equals("keep", StringComparison.OrdinalIgnoreCase));
                    l.Items.Add(new DecisionItem
                    {
                        Kind = "setting", Id = d.Mod.Length > 0 ? d.Mod : Path.GetFileNameWithoutExtension(f), Mod = d.Mod,
                        What = $"{d.Settings.Count} setting(s) decided ({changes} not 'keep'), {d.Groups.Count} group rule(s)",
                        State = "decided", By = d.DecidedBy.Length > 0 ? d.DecidedBy : null, When = d.DecidedAt, Source = f,
                    });
                });

        var jobs = Path.Combine(ws.DecisionsDir, "jobs");
        if (Directory.Exists(jobs))
            foreach (var f in Directory.GetFiles(jobs, "*.json").Order(StringComparer.OrdinalIgnoreCase))
                Try(f, () =>
                {
                    if (Json.Read<Map.JobDecision>(f) is not { } j) return;
                    l.Items.Add(new DecisionItem
                    {
                        Kind = "job", Id = j.Job, What = j.Summary.Length > 0 ? j.Summary : $"{j.Owners.Count} owner(s), {j.Candidates.Count} candidate(s)",
                        State = j.Status, By = j.DecidedBy.Length > 0 ? j.DecidedBy : null, When = j.DecidedAt, Source = f,
                    });
                });

        var clashes = Clash.ClashDecisions.FileFor(ws);
        Try(clashes, () =>
        {
            foreach (var c in Clash.ClashDecisions.Load(ws).Items)
            {
                if (c.Id.Split('|') is not [var mod, var record, var later]) continue;
                l.Items.Add(new DecisionItem
                {
                    Kind = "record-conflict", Id = c.Id, State = c.Value, Value = c.Value, Now = c.Now, Mod = mod, When = c.When, By = "user", Source = clashes,
                    What = $"{record}, changed by {later}: " + c.Value switch
                    {
                        Clash.ClashDecisions.Mine => $"put the values of {mod} back",
                        Clash.ClashDecisions.Fine => "this is fine",
                        _ => "ask me later",
                    },
                });
            }
        });

        var upstream = Deliver.Upstream.FileFor(ws.DecisionsDir);
        Try(upstream, () =>
        {
            foreach (var u in Deliver.Upstream.Load(upstream).Rows)
                l.Items.Add(new DecisionItem
                {
                    Kind = "upstream", Id = u.Id, What = u.Finding, State = u.Sent, Value = u.Decision, Mod = u.Mod,
                    When = u.SentOn ?? u.FoundOn, Source = upstream,
                });
        });

        Try(ws.IgnoreFile, () =>
        {
            foreach (var m in ws.IgnoredMods())
                l.Items.Add(new DecisionItem { Kind = "ignore", Id = m, Mod = m, What = $"{m} is left out of every analysis", State = "ignored", Source = ws.IgnoreFile });
        });

        foreach (var k in Kinds) l.Counts[k] = l.Items.Count(i => i.Kind == k);
        l.NeedsYou = l.Items.Count(i => i.NeedsYou);
        return l;
    }
}
