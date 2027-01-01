using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Cli;

/// <summary>The server's own parts around the commands: the short answer every tool gives by default, background jobs,
/// asking the user (elicitation), progress and resources.</summary>
public static partial class McpServer
{
    // ---------- one call, prepared ----------

    /// <summary>A tools/call made ready: the tool name the answer is filed under, the command line (or the server's own
    /// work), how much of the answer, background or not, and the write outside the workspace that needs the user's yes.</summary>
    internal sealed record Call(string Tool, string Label, string[]? Cmd, Func<CancellationToken, Task<(string Text, bool Error)>>? Own,
        string? Detail, bool Background, string? Outside, string? Confirm);

    /// <summary>The commands that go to a background job unless background=false: the long reads of the profile.</summary>
    internal static readonly string[] BackgroundByDefault = ["extract", "records", "hccheck"];

    /// <summary>A tools/call checked and turned into a Call, or the problem (a -32602 answer). A group name resolves its
    /// action; an old per-command name runs as before (detail, background and confirm are taken by both).</summary>
    internal static (Call? Call, string? Problem) Prepare(string name, JsonObject args)
    {
        var detail = Text(args["detail"]);
        var confirm = Text(args["confirm"]);
        var background = args["background"] is JsonValue b && b.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? b.GetValue<bool>() : (bool?)null;
        // a name that is a group and an old tool (concord_skyrimnet, concord_map, concord_update) is the old tool when the
        // call names no action (its default) or the server lists the old tools
        var oldFirst = Tools.Any(t => t.Name == name) &&
                       (args["action"] is null || Environment.GetEnvironmentVariable("CONCORD_MCP_TOOLS") == "legacy");
        if (!oldFirst && Grouped.TryGetValue(name, out var group))
        {
            // the action's values are Resolve's to check: it also takes a bare command name and "cmd sub" in a group of one
            var loose = group.Listed.Schema.DeepClone().AsObject();
            loose["properties"]!["action"]!.AsObject().Remove("enum");
            if (Invalid(loose, args) is { } bad) return (null, $"{name}: {bad}");
            var action = Text(args["action"])!;
            // the server's own actions only in the groups that list them: concord_map action=jobs is the job scan, not
            // this server's background jobs (review C16)
            Func<CancellationToken, Task<(string, bool)>>? own = !OwnActions(name).Contains(action) ? null : action switch
            {
                "help" => _ => Task.FromResult((Help(name, Text(args["topic"])), false)),
                "jobs" => _ => JobsAction(args),
                "cancel" => _ => Task.FromResult(CancelAction(args)),
                "ask user" => ct => AskUser(args, ct),
                _ => null,
            };
            if (own != null) return (new Call(name, action, null, own, detail, false, null, confirm), null);
            var (resolved, ownArgs, problem) = Resolve(name, args);
            if ((problem ?? OptionText(ownArgs)) is { } wrongCall) return (null, $"{name} action={action}: {wrongCall}");
            // a command's own refusal of its arguments (patches --tool, a missing args=) is a bad call, not a server error
            string[] cmd;
            try { cmd = resolved!.Tool.Args(ownArgs); }
            catch (ArgumentException e) { return (null, $"{name} action={action}: {e.Message}"); }
            return (new Call(resolved.Tool.Name, $"{name} {action}", cmd, null, detail,
                background ?? BackgroundByDefault.Contains(resolved.Command), OutsideWrite(resolved.Command, ownArgs), confirm), null);
        }
        var tool = Tools.FirstOrDefault(t => t.Name == name);
        if (tool == null) return (null, $"unknown tool '{name}'");
        var rest = new JsonObject();
        foreach (var (k, v) in args)
            if (k is not ("detail" or "background" or "confirm")) rest[k] = v?.DeepClone();
        foreach (var (k, kind) in new[] { ("detail", "summary|full"), ("background", "boolean"), ("confirm", "string") })
            if (args[k] is { } v && Invalid(Schema((k, kind, k, false)), new JsonObject { [k] = v.DeepClone() }) is { } wrong) return (null, $"{name}: {wrong}");
        if ((Invalid(tool.Schema, rest) ?? Unmet(tool, rest) ?? OptionText(rest)) is { } p) return (null, $"{name}: {p}");
        string[] c;
        try { c = tool.Args(rest); }
        catch (ArgumentException e) { return (null, $"{name}: {e.Message}"); }
        // by the tool's name, as the grouped call: the command line's first word is another one for clashes_fix ("clashes", "xfix")
        return (new Call(tool.Name, name, c, null, detail, background ?? false, OutsideWrite(tool.Name["concord_".Length..], rest), confirm), null);
    }

    /// <summary>The refusal for a text that the command line would read as an option of its own: one that starts with
    /// "--". The question to the user is decided from the arguments, so a text must never add an option to the command
    /// (review S1: skse_logs="--apply", saves=[..., "--yes"]). args= is the command's own words, options included, but
    /// never the word that means the user said yes: that one comes only from apply=true, which the user is asked about.</summary>
    internal static string? OptionText(JsonObject args)
    {
        static bool Option(JsonNode? n) => Text(n) is { } s && s.StartsWith("--", StringComparison.Ordinal);
        foreach (var (k, v) in args)
            if (k != "args" && (v is JsonArray list ? list.Any(Option) : Option(v)))
                return $"{k}: a value may not start with '--' (nothing was run). An option of the command is an argument of this tool, if the tool has it.";
        if (args["args"] is JsonArray words && words.Select(Text).FirstOrDefault(w => w != null &&
                w.Split('=')[0].ToLowerInvariant() is "--yes" or "--apply" or "--launch") is { } yes)
            return $"args: {yes} is not taken here (nothing was run). A write is asked for with the tool's own apply=true, if the tool has it.";
        return null;
    }

    // ---------- short answers ----------

    /// <summary>The most a default (detail=summary) answer carries: its start, its end (the run log's summary lines) and the
    /// file with all of it.</summary>
    internal const int SummaryText = 1_500;

    /// <summary>An answer cut to the detail asked for: summary (default) at most SummaryText characters, full at most
    /// MaxText; when cut, the whole text is in a file the answer names (Cap).</summary>
    internal static string Shape(string text, string tool, string? workspace, string? detail) =>
        FromHere(text, detail == "full" ? Cap(text, tool, workspace) : Cap(text, tool, workspace, SummaryText, AnswerFirst.Contains(tool) ? 300 : 900));

    /// <summary>What an answer written for the command line or the window sends its reader to, and the call that does it here.</summary>
    private static readonly (string Said, string Here)[] Ways =
    [
        ("run 'concord init --instance DIR'", "concord_workspace action=init instance=<the MO2 folder with ModOrganizer.ini>; ask the player for it"),
        ("--with-plugins", MoveWay), ("concord wontstart off", MoveWay),
        ("Open the Crashes page", "the Crashes page is concord_logs action=crashes"), ("Open Plugin check for which ones", "Plugin check is concord_look action=wontstart"),
        ("then Lost script settings", "Lost script settings is concord_scan action=lost"), ("then IDs in light plugins", "IDs in light plugins is concord_scan action=lightid"),
        ("concord patches refresh --apply", "concord_steward action=patches args=[refresh] apply=true" + MyPatches), ("concord patches undo ", "concord_steward action=patches args=[undo, ID] apply=true" + MyPatches),
        ("concord mo2 set", MoveWay),
        ("Skyrim does not start: concord wontstart", "concord_look action=wontstart, concord_logs action=crashes, concord_scan action=hccheck"),
        ("the same command with --apply", "the same call with apply=true; it needs the player's yes"),
    ];

    private const string MyPatches = "; it needs the player's yes. The player can also do it on the page My Concord patches in the Concord window";

    private const string MoveWay = "concord_release action=\"mo2 set\" plugin= or mod=, on=false: first the plugins that need it, then the mod " +
                                   "(on=true: the mod first). A preview; apply=true needs the player's yes";

    [GeneratedRegex("Next: concord ([a-z]+)")]
    private static partial Regex NextCommand();

    private static string FromHere(string text, string answer)
    {
        var here = Ways.Where(w => text.Contains(w.Said, StringComparison.Ordinal)).Select(w => w.Here)
            .Concat(NextCommand().Matches(text).Select(m => m.Groups[1].Value)
                .SelectMany(c => Grouped.Where(g => g.Value.Group.Commands.Contains(c)).Select(g => $"{c} is {g.Key} action={c}"))).Distinct().ToList();
        return here.Count == 0 ? answer : answer.TrimEnd() + "\n\nFrom here: " + string.Join(". ", here) + ".";
    }

    /// <summary>Tools whose text starts with the answer, not with a log: the room of a short answer goes to its start.</summary>
    private static readonly HashSet<string> AnswerFirst = new(StringComparer.Ordinal) { "concord_hotkeys", "concord_symptom", "concord_place", "concord_wontstart", "concord_takeout" };

    /// <summary>The last look at an answer before an AI gets it: every command hides passwords and keys by itself, and a line that
    /// slipped through is covered here. In JSON only what has the shape of a key: the text must stay JSON.</summary>
    internal static string Covered(string text) => text.TrimStart() is ['{' or '[', ..]
        ? Concord.Core.Extract.Secrets.HideShapes(text)
        : Concord.Core.Extract.Secrets.Hide(text);

    /// <summary>What differs from the last answer (SinceLast), before the text. Of an answer that starts with what was asked
    /// and will be cut only its first line stays, so that it never pushes the answer out.</summary>
    internal static string WithSince(string tool, string since, string text) =>
        (AnswerFirst.Contains(tool) && since.Length + 2 + text.Length > SummaryText ? since.Split('\n')[0].TrimEnd('\r') : since) + "\n\n" + text;

    // ---------- changed since the last run ----------

    /// <summary>Tools that say themselves what changed since their last run (update status / plan) or that answer about
    /// the call itself (help, jobs): no second line.</summary>
    private static readonly HashSet<string> OwnChangeLine = new(StringComparer.Ordinal) { "concord_update", "concord_updates", "concord_jobs", "concord_init" };

    /// <summary>One line before a read tool's answer: what differs from this tool's previous answer to the same arguments
    /// in the same workspace (a compact copy of each answer in cache\last-answer\, keyed on tool + command line). Timings
    /// are left out of the compare. Null on the first answer, for writing tools and outside a workspace.</summary>
    internal static string? SinceLast(string tool, string[] cmd, string? workspace, string text, DateTime? now = null)
    {
        if (workspace == null || OwnChangeLine.Contains(tool) || !Directory.Exists(workspace)) return null;
        if (!McpAnnotations.ByTool.TryGetValue(tool, out var h) || !h.ReadOnly && !ReadCall(cmd)) return null;
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(tool + "\n" + string.Join("\n", cmd))))[..16].ToLowerInvariant();
        var dir = Path.Combine(workspace, "cache", "last-answer");
        var file = Path.Combine(dir, key + ".txt");
        var lines = Filled(text);
        string? note = null;
        // an answer an older Concord kept can hold a password, and would be quoted as "gone": it is written new instead
        const string kept = "#" + Concord.Core.Extract.Extractor.Version + " ";
        if (File.Exists(file) && File.ReadAllLines(file) is var before && before.Length > 0 && before[0].StartsWith(kept, StringComparison.Ordinal))
        {
            var when = File.GetLastWriteTime(file);
            var old = before.Skip(1).ToList();
            // compared without times and timings, shown as the answers said them
            var left = old.GroupBy(Normal, StringComparer.Ordinal).ToDictionary(g => g.Key, g => new Queue<string>(g), StringComparer.Ordinal);
            var added = new List<string>();
            foreach (var l in lines)
                if (left.TryGetValue(Normal(l), out var same) && same.Count > 0) same.Dequeue();
                else added.Add(l);
            var removed = left.Values.SelectMany(q => q).ToList();
            var ago = (now ?? DateTime.Now) - when;
            var at = $"{when:yyyy-MM-dd HH:mm}{(ago.TotalHours < 48 ? $", {(ago.TotalMinutes < 90 ? $"{(int)ago.TotalMinutes} min" : $"{(int)ago.TotalHours} h")} ago" : "")}";
            if (added.Count == 0 && removed.Count == 0) note = $"Since this tool's last answer here ({at}): no change.";
            else
            {
                var sb = new StringBuilder($"Since this tool's last answer here ({at}): {added.Count} line(s) new, {removed.Count} gone.");
                // a long line is shown around its first difference from its counterpart, so "+" and "-" never print the same text
                for (var i = 0; i < Math.Min(3, added.Count); i++) sb.Append("\n  + ").Append(Cut(added[i].Trim(), i < removed.Count ? removed[i].Trim() : null));
                for (var i = 0; i < Math.Min(3, removed.Count); i++) sb.Append("\n  - ").Append(Cut(removed[i].Trim(), i < added.Count ? added[i].Trim() : null));
                note = sb.ToString();
            }
        }
        try { Concord.Core.Util.AtomicFile.WriteAllLines(file, lines.Prepend(kept + Concord.Core.Extract.Secrets.ReportArgs(cmd))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return note;
    }

    /// <summary>A line cut to about 140 characters: from its start, or, when it begins like the other line, around the first
    /// character where the two differ.</summary>
    internal static string Cut(string s, string? other)
    {
        if (s.Length <= 140) return s;
        var d = 0;
        if (other != null) while (d < s.Length && d < other.Length && s[d] == other[d]) d++;
        if (d < 100) return s[..140] + "...";
        var from = Math.Max(0, d - 60);
        return "..." + s[from..Math.Min(s.Length, from + 140)] + (from + 140 < s.Length ? "..." : "");
    }

    /// <summary>A read call of a tool that also has a write action (crashes without a verdict, ledger show / since, a status,
    /// a check, a dry run): it says what changed since its last answer like a read-only tool. A call that writes never.</summary>
    internal static bool ReadCall(string[] cmd)
    {
        if (cmd.Length == 0 || cmd.Any(c => c is "--yes" or "--apply" or "--write" or "--accept" or "--verdict" or "--ban" or "--unban")) return false;
        if (cmd.Contains("--dry-run")) return true;
        var sub = cmd.Length > 1 && !cmd[1].StartsWith("--", StringComparison.Ordinal) ? cmd[1] : null;
        return cmd[0] is "crashes" && sub == null ||
               sub is "status" or "show" or "list" or "since" or "between" or "check" or "plan" or "audit" or "layers" or "prompts";
    }

    /// <summary>An answer's lines that say something.</summary>
    private static List<string> Filled(string text) => text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();

    /// <summary>A line without what changes on every run: timings ("12.3 s", "450 ms", with the blanks they are filled up
    /// with), clock times and the per-answer file names.</summary>
    internal static string Normal(string line)
    {
        line = System.Text.RegularExpressions.Regex.Replace(line, @"(?:(?<=\[)\s+)?\b\d+(?:\.\d+)?\s?(?:s|ms|sec|seconds)\b", "N s");
        line = System.Text.RegularExpressions.Regex.Replace(line, @"\[\s+N s\b", "[N s"); // as an older Concord kept it
        line = System.Text.RegularExpressions.Regex.Replace(line, @"\b\d\d:\d\d(?::\d\d)?\b", "HH:mm");
        return System.Text.RegularExpressions.Regex.Replace(line, @"mcp-out-[\w-]+\.txt", "mcp-out.txt");
    }

    /// <summary>The next steps an AI app cannot take as the command line says them, as calls of these tools.</summary>
    internal static string Calls(string text)
    {
        text = text.Replace("no workspace: run 'concord init --instance DIR' first", "no workspace: concord_workspace action=init instance=FOLDER")
            .Replace("no sheets - run 'concord sheet' first", "first run concord_look action=sheet");
        return System.Text.RegularExpressions.Regex.Replace(text, @"no setting '([^\r\n]*?)' in this list \('concord settings page'[^\r\n]*?first\)",
            "'$1' is no setting id. concord_look action=sheet mods=[MOD] shows them (config:FILE#Section.Key)");
    }

    // ---------- background jobs ----------

    internal sealed class Job
    {
        public required string Id;
        public required string Label;
        public required string Tool;
        public required string[] Cmd;
        public string? Workspace;
        public readonly DateTime Started = DateTime.Now;
        public DateTime? Ended;
        public int? Code;
        public string? Text;
        public int Lines;
        public string Last = "";
        /// <summary>The job's concord process while it runs (killed with its children by Cancel or StopJobs).</summary>
        public System.Diagnostics.Process? Child;
        public readonly CancellationTokenSource Cancel = new();
        public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static readonly ConcurrentDictionary<string, Job> Jobs = new();
    private static int _jobs;

    /// <summary>Starts a command as a background job: its id at once, the answer through action=jobs id=. ended: told when
    /// it ends (the server sends a log message). The newest 50 ended jobs are kept.</summary>
    internal static Job StartJob(string label, string tool, string[] cmd, Action<Job>? ended = null, string? exe = null)
    {
        var job = new Job { Id = "j" + Interlocked.Increment(ref _jobs), Label = label, Tool = tool, Cmd = cmd, Workspace = WorkspaceOf(cmd) };
        Jobs[job.Id] = job;
        foreach (var old in Jobs.Values.Where(j => j.Ended != null).OrderByDescending(j => j.Ended).Skip(50).ToList()) Jobs.TryRemove(old.Id, out _);
        _ = Task.Run(async () =>
        {
            try
            {
                var (code, text) = await RunChild(cmd, TimeoutFor(tool, cmd), job.Cancel.Token, exe, l =>
                {
                    Interlocked.Increment(ref job.Lines);
                    if (l.Trim().Length > 0) job.Last = Covered(l) is { Length: > 200 } c ? c[..200] : Covered(l);
                }, p => job.Child = p);
                job.Code = code;
                job.Text = Covered(text);
            }
            catch (Exception e) { job.Code = -1; job.Text = Covered(e.Message); }
            job.Child = null;
            job.Ended = DateTime.Now;
            job.Done.TrySetResult();
            ended?.Invoke(job);
        });
        return job;
    }

    /// <summary>Stops every job still running (the server is ending): each one's concord process and its children are
    /// killed, so none keeps state\.write.lock after the AI app closed; waits up to `wait` for them to end. The number
    /// stopped.</summary>
    internal static int StopJobs(TimeSpan wait)
    {
        var running = Jobs.Values.Where(j => j.Ended == null).ToList();
        foreach (var j in running)
            try { j.Cancel.Cancel(); }
            catch (ObjectDisposedException) { }
        Task.WaitAll(running.Select(j => j.Done.Task).ToArray(), wait);
        // a process the cancel did not reach in time (it had not started its wait yet): killed directly
        foreach (var j in running.Where(j => j.Ended == null))
            try { j.Child?.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return running.Count;
    }

    /// <summary>The first answer of a job: plainly not its results yet, how to wait for them, and a lock wait it starts with.</summary>
    internal static string StartedText(Job job, string? busy) =>
        $"started background job {job.Id}: {job.Label}. Its results are NOT ready yet: what it writes cannot be read until it ends." +
        (busy != null ? $"\n{busy}" : "") +
        $"\nWait for it: concord_workspace action=jobs id={job.Id} wait=600 (waits up to 10 minutes; call again until it says done or FAILED). " +
        $"A message says when it ends. Cancel: concord_workspace action=cancel id={job.Id}.";

    /// <summary>The jobs of this server still running on a workspace (same folder, any spelling).</summary>
    internal static List<Job> RunningOn(string? workspace)
    {
        if (workspace is not { Length: > 0 }) return [];
        static string Norm(string p) { try { return Path.GetFullPath(p).TrimEnd('\\', '/'); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; } }
        var ws = Norm(workspace);
        return Jobs.Values.Where(j => j.Ended == null && j.Workspace is { Length: > 0 } w && Norm(w).Equals(ws, StringComparison.OrdinalIgnoreCase))
            .OrderBy(j => j.Started).ToList();
    }

    /// <summary>A call on a workspace a job of this server still writes. Refusal: a read of a running extract's workspace
    /// (extract rewrites the catalogs, deps and inventory nearly every other answer is built from, so a read then mixes old
    /// and half-written files). Note: a read while records or hccheck runs (the documented flow runs the actions that need
    /// no records beside records: they answer, saying the job's results are not in), a read of the logs group (game logs,
    /// saves, the ledger: not what a scan writes), and a write (it waits for the workspace lock first: said, not silent).</summary>
    internal static (string? Refusal, string? Note) JobConflict(Call call, string[] cmd) =>
        Conflict(WorkspaceOf(cmd), cmd[0], call.Background, Program.Writes(cmd));

    /// <summary>The same rules for any reader or writer of a workspace (tool calls and resources/read). A writer outside this
    /// server's jobs - another session's server, a CLI run, an inline call of this server - is seen by the workspace lock it
    /// holds (state\.write.lock, no sharing) and named by what it wrote beside it.</summary>
    internal static (string? Refusal, string? Note) Conflict(string? workspace, string command, bool background, bool writes)
    {
        var busy = RunningOn(workspace);
        string names, waitFor;
        bool extract;
        if (busy.Count > 0)
        {
            names = "job " + string.Join(", ", busy.Select(j => $"{j.Id} ({j.Cmd[0]})"));
            waitFor = $"wait for it (concord_workspace action=jobs id={busy[0].Id} wait=600)";
            extract = busy.Any(j => j.Cmd[0] == "extract");
        }
        else if (workspace is { Length: > 0 } ws && Concord.Core.Work.WorkspaceLock.Held(ws))
        {
            var holder = Concord.Core.Work.WorkspaceLock.Holder(ws);
            names = holder != null ? $"a Concord command ({holder})" : "a Concord command";
            waitFor = @"wait until it ends (its lock: state\.write.lock)";
            extract = holder is { } h && Regex.IsMatch(h, @"^concord (?:--\S+ \S+ )*extract\b");
        }
        else return (null, null);
        var who = char.ToUpperInvariant(names[0]) + names[1..];
        if (background || writes)
            return (null, $"{who} is still writing this workspace: this {(background ? "job" : "call")} waits for it first (one writer " +
                          $"at a time, the workspace lock){(background ? "" : "; it ran after it")}.");
        var logs = Groups.First(g => g.Name == "concord_logs").Commands.Contains(command);
        if (!logs && extract)
            return ($"{who} is still writing this workspace; {waitFor}, then call again. Nothing was read: extract " +
                    "rewrites the files this answer is built from, so a read now would mix old and half-written data.", null);
        return (null, $"Note: {names} is still writing this workspace. This answer is from the data before it ends: what it writes " +
                      $"is old or missing here. For its results: {waitFor}, then call again.");
    }

    internal static string JobLine(Job j) =>
        $"{j.Id}  {j.Label}  " + (j.Ended == null
            ? $"running {(DateTime.Now - j.Started).TotalSeconds:0} s, {j.Lines} lines{(j.Last.Contains("waiting for another Concord command") ? " (waiting for the workspace lock)" : "")}, last: {j.Last}"
            : $"{(j.Cancel.IsCancellationRequested ? "cancelled" : j.Code is 0 or 2 ? "done" : "FAILED")} (exit {j.Code}) after {(j.Ended.Value - j.Started).TotalSeconds:0} s");

    /// <summary>action=jobs: every job of this server, or one with its answer (waiting up to `wait` seconds for it).</summary>
    internal static async Task<(string Text, bool Error)> JobsAction(JsonObject args)
    {
        var id = Text(args["id"]);
        if (id is not { Length: > 0 })
            return (Jobs.IsEmpty ? "no background jobs in this server (they live as long as the server)"
                : string.Join("\n", Jobs.Values.OrderBy(j => j.Started).Select(JobLine)), false);
        if (!Jobs.TryGetValue(id, out var job)) return ($"no job '{id}' (jobs: {string.Join(", ", Jobs.Keys.Order())})", true);
        var wait = args["wait"] is JsonValue w && w.TryGetValue<int>(out var s) ? Math.Clamp(s, 0, 600) : 0;
        if (job.Ended == null && wait > 0) await Task.WhenAny(job.Done.Task, Task.Delay(TimeSpan.FromSeconds(wait)));
        if (job.Ended == null) return (JobLine(job), false);
        var text = Shape(job.Text ?? "", job.Tool, job.Tool == "concord_keys" ? null : job.Workspace, Text(args["detail"]));
        if (job.Cmd[0] != "init" && Concord.Core.Util.Freshness.Stamp(job.Workspace, text) is { } stamp) text = text.TrimEnd() + "\n\n" + stamp;
        return (JobLine(job) + "\n\n" + text, job.Code is not (0 or 2));
    }

    internal static (string Text, bool Error) CancelAction(JsonObject args)
    {
        var id = Text(args["id"]);
        if (id is not { Length: > 0 } || !Jobs.TryGetValue(id, out var job)) return ($"no job '{id}' (jobs: {string.Join(", ", Jobs.Keys.Order())})", true);
        if (job.Ended != null) return ($"{id} has already ended: {JobLine(job)}", false);
        try { job.Cancel.Cancel(); }
        catch (ObjectDisposedException) { }
        return ($"{id} cancelled: its concord process and children are stopped (the workspace lock goes with them). Files it had " +
                $"already replaced stay replaced, and a file it was writing at that moment may be half-written: the workspace's state from " +
                $"'{job.Cmd[0]}' is not to be trusted. Run '{job.Cmd[0]}' again (to its end) before reading what it makes.", false);
    }

    // ---------- asking the user (elicitation) ----------

    /// <summary>The client said it can ask the user (capabilities.elicitation at initialize).</summary>
    internal static bool CanElicit;

    private static readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> Asked = new();
    private static int _asked;

    /// <summary>Sends one message to the client (set by Run; tests set their own).</summary>
    internal static Action<JsonObject>? SendToClient;

    /// <summary>Asks the user through the client: the answer's action (accept / decline / cancel) and content. Only when
    /// CanElicit.</summary>
    internal static async Task<(string Action, JsonObject? Content)> Elicit(string message, JsonObject schema, CancellationToken cancel)
    {
        var id = "concord-ask-" + Interlocked.Increment(ref _asked);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Asked[id] = answer;
        SendToClient!(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "elicitation/create",
            ["params"] = new JsonObject { ["message"] = message, ["requestedSchema"] = schema },
        });
        using var reg = cancel.Register(() => answer.TrySetCanceled());
        try
        {
            var r = await answer.Task;
            return (Text(r?["action"]) ?? "cancel", r?["content"] as JsonObject);
        }
        catch (OperationCanceledException) { return ("cancel", null); }
        finally { Asked.TryRemove(id, out _); }
    }

    /// <summary>A client's answer to one of this server's requests (an id with result / error, no method): true when it was
    /// one this server is waiting for. An error answer counts as cancel.</summary>
    internal static bool Answered(JsonObject msg)
    {
        var id = Text(msg["id"]);
        if (id == null || !Asked.TryGetValue(id, out var waiting)) return false;
        waiting.TrySetResult(msg["result"] ?? new JsonObject { ["action"] = "cancel" });
        return true;
    }

    /// <summary>The first name behind the action in args, read as the command reads it: an option in front of it is not the name.</summary>
    private static string? Named(JsonArray args) => Program.Positional([.. args.Select(x => Text(x) ?? "")]).ElementAtOrDefault(1);

    /// <summary>What a call writes outside the workspace, for the user's yes; null when it writes nothing outside it.</summary>
    internal static string? OutsideWrite(string command, JsonObject own) => (command, Text(own["action"])) switch
    {
        ("deliver", "install") => $"install the delivery into the NEW MO2 profile '{Text(own["to"])}' (backed up first)",
        ("bridge", "install") => "install the bridges into the profile the delivery made (houseCARL extends Concord Bridges.esp)",
        ("chronicle", "install") => "install the Chronicle into the profile the delivery made",
        ("chronicle", "compact") when Text(own["step"]) == "put" => "put a Chronicle compaction into the profile (applied at that save's next load)",
        ("live", "apply") when own["write"]?.GetValueKind() == JsonValueKind.True => "SET MCM values in the running game",
        ("settings", "change") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            $"set {Text(own["name"])} to '{Text(own["value"])}' in Concord's own mod '{Concord.Core.Settings.SettingChanges.ModName}', which the user then turns on in MO2 (undo in one step; MO2 and the game closed). Only a file SkyrimNet keeps in the Overwrite folder is changed there, and counts at once",
        ("settings", "undo") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            $"UNDO the setting change {Text(own["name"])}: put the value from before back into its file{(own["changed"] != null ? ", although SkyrimNet or another program wrote that file since (only this one value goes back)" : "")}. If it is the last change in Concord's own mod, that mod is turned off in MO2 and its folder moves into Concord's backups (the game must be closed, and MO2 too unless the file is SkyrimNet's in the Overwrite folder)",
        ("update", "renames") when own["apply"]?.GetValueKind() == JsonValueKind.True => "move maps, decisions and hand-offs to renamed mod folders",
        ("perf", "on") => PerfOnWhat + " until Performance mode is turned off",
        ("perf", "next game") => PerfOnWhat + " for the next game only (it ends when the game exits)",
        ("perf", "off") => "turn Performance mode OFF: stop its watcher and put the game's and the helper programs' cores and priority back",
        ("mo2", "set") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            (own["on"]?.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? "turn " : "CHANGE the MO2 profile's lists: ") +
            $"{(Text(own["mod"]) is { } m ? $"the mod '{m}'" : $"the plugin '{Text(own["plugin"])}'")} " +
            (own["on"]?.GetValueKind() == JsonValueKind.True ? "on" : own["on"]?.GetValueKind() == JsonValueKind.False ? "off"
                : Text(own["after"]) is { } af ? $"moved after '{af}'" : $"moved before '{Text(own["before"])}'") + SetLimits,
        ("mo2", "undo") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            $"UNDO the MO2 change {Text(own["id"])}: put modlist.txt / plugins.txt / loadorder.txt back as they were before it (MO2 and the game must be closed)",
        ("fixit", "links") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            "WRITE a new patch plugin through houseCARL into a NEW mod folder in MO2's mods: the broken links of the last preview removed or pointed " +
            "elsewhere (the original plugins are not changed; the mod stays off until turned on in MO2; undo moves the folder out; MO2 and the game must be closed)",
        ("plugin", _) when own["apply"]?.GetValueKind() == JsonValueKind.True && own["args"] is JsonArray { Count: > 0 } pa && Text(pa[0]) == "write" =>
            pa.Any(x => Text(x) == "--in-place")
                ? $"REWRITE the plugin {Named(pa) ?? "?"} IN PLACE with the update's records (backed up first; undo puts it back; MO2 and the game must be closed)"
                : $"WRITE a new patch plugin for {Named(pa) ?? "?"} into a NEW mod folder in MO2's mods (our copy is not changed; undo moves the folder out; MO2 and the game must be closed)",
        ("plugin", _) when own["apply"]?.GetValueKind() == JsonValueKind.True && own["args"] is JsonArray { Count: > 0 } ua && Text(ua[0]) == "undo" =>
            $"UNDO the plugin update {Named(ua) ?? "(the last)"}: its patch folder moves into Concord's backups, or the plugin is put back from its backup (MO2 and the game must be closed)",
        ("clashes_fix", _) when own["apply"]?.GetValueKind() == JsonValueKind.True => own["args"] is not JsonArray { Count: > 0 } ca
            ? "WRITE Concord's record choices patch anew from every choice made so far (undo gives the one before back; MO2 and the game must be closed)"
            : Text(ca[0]) switch
            {
                "changes" => null,
                "land" => (ca.Count > 1 ? Text(ca[1]) : "") switch
                {
                    "status" => null,
                    "pick" => $"KEEP the player's answer about lost land: {string.Join(" ", ca.Skip(2).Select(Text))} (only in Concord's own notes; the next patch uses it)",
                    _ => "WRITE the lost land patch shown last into a mod folder of its own in MO2's mods (the other mods are not changed, it stays off until turned on in MO2; undo takes it out; MO2 and the game must be closed)",
                },
                "undo" => $"UNDO the patch {Named(ca) ?? "?"}{(ca.Any(x => Text(x) == "--all") ? " and every write before it" : "")}: its mod folder moves into Concord's backups (MO2 and the game must be closed)",
                _ => $"{(ca.Any(x => Text(x) == "--drop") ? "TAKE BACK a choice in" : "WRITE a choice into")} Concord's record choices patch, a mod folder of its own in MO2's mods: " +
                     $"{string.Join(" ", ca.Select(Text))} (the other mods are not changed; undo gives the patch before back; MO2 and the game must be closed)",
            },
        ("patches", _) => PatchWrite(own),
        ("fixit", "undo") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            $"UNDO the link patch {Text(own["id"])}: its mod folder moves out of MO2's mods into Concord's backups (then it is turned off if it is on; MO2 and the game must be closed)",
        ("redo", "apply") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            "WRITE the lost hand edits of the last redo preview into the mods' own config files (backed up first, read back) and GLOB / GMST " +
            "values into a NEW patch plugin (off until turned on in MO2); undo in one step; MO2 and the game must be closed",
        ("redo", "undo") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            $"UNDO the redo apply {Text(own["id"])}: its files back from the backups, its patch folder out of MO2's mods (MO2 and the game must be closed)",
        ("recipe", "apply") => "WRITE the previewed SPID / KID / SkyPatcher recipe files into Concord's own mod folder in MO2's mods (backed up first; " +
                               "undo takes it back; MO2 and the game must be closed)",
        ("recipe", "undo") =>
            $"UNDO the recipe apply {Text(own["id"]) ?? "(the last)"}: its files removed or put back as they were (MO2 and the game must be closed)",
        ("mo2", "queue") when own["apply"]?.GetValueKind() == JsonValueKind.True =>
            $"INSTALL the archives of the queue '{Text(own["file"])}' through MO2's own installer into NEW mod folders, enable them and tick their plugins " +
            "(one MO2 change window, stops at the first error; rollback / undo with MO2 closed moves the folders out)",
        ("mo2", "rollback") => "RESTORE the MO2 profile's modlist.txt / plugins.txt / loadorder.txt from the 'mo2 begin' backup (MO2 and the game must be closed)",
        ("saves", "clean") => own["saves"] is JsonArray { Count: 1 } one
            ? $"write a CLEANED COPY of the save '{Text(one[0])}' with ReSaver++ (into the workspace; the original save is never touched)"
            : "write a CLEANED COPY of a save with ReSaver++ - but no single save is named (saves=[\"NAME\"]), so the call will refuse",
        _ => null,
    };

    private const string SetLimits = " (MO2's lists are backed up first; undo works only until you open MO2 again; MO2 and the game must be closed)";

    /// <summary>A change to MO2's lists or of one setting, looked at before the user is asked: one that cannot be made is refused
    /// without a question (and nothing of it gets into the log of the answers), and for MO2 the question names the plugin that
    /// stops the game afterwards. run: a concord command line to its exit code and text. What: the question, null = nothing to
    /// ask (Refused says why). look gets what the preview of a setting says: it goes into the question.</summary>
    internal static async Task<(string? Refused, string? What)> LookFirst(string what, string[] cmd, Func<string[], Task<(int Code, string Text)>> run, List<string>? look = null)
    {
        if (cmd is ["settings", "change", ..] && cmd.Contains("--apply"))
        {
            // its preview knows the setting with its label, this server only its id: "sCode:Main" can be "Your password"
            var (can, said) = await run([.. cmd.Where(c => c is not ("--apply" or "--json"))]);
            if (can != 0) return (Covered("nothing was changed: " + Calls(said.Replace("(finished with warnings - see above)", "").Replace(NothingYet, "").Trim())), null);
            look?.AddRange(PreviewLines(said));
            return (null, what);
        }
        if (cmd is not ["mo2", "set" or "undo", ..] || !cmd.Contains("--apply")) return (null, what);
        var open = Concord.Core.Verify.Mo2Change.Game.Append("ModOrganizer").Where(Program.RunningNow().Contains).ToList();
        if (open.Count > 0) return ($"nothing was changed: {string.Join(", ", open)} is running. Close MO2 and the game first, then call again.", null);
        var set = cmd[1] == "set";
        string[] preview = [.. cmd.Where(c => c != "--apply"), .. set ? ["--json"] : Array.Empty<string>()];
        var (code, text) = await run(preview);
        if (code != 0) return ("nothing was changed: " + text.Replace("(finished with warnings - see above)", "").Replace("Preview: nothing has changed yet. ", "").Trim(), null);
        if (!set) return (null, what);
        string? stops;
        try { stops = text.IndexOf('{') is >= 0 and var at ? Text(JsonNode.Parse(text[at..])?["plan"]?["wont_start"]) : null; }
        catch (JsonException) { stops = "Concord could not look if the game still starts then."; }
        return (null, stops == null ? what : what.Replace(SetLimits, "") + ". " + stops.TrimEnd('.') + SetLimits);
    }

    private const string NothingYet = "Preview: nothing has changed yet.";

    /// <summary>What the preview of a setting says, for the question and for the answer after the yes: the old and the new value, the
    /// file, what to do afterwards. Covered, and each in one line. A long preview is cut, but a warning never falls out: it is the
    /// reason to say no.</summary>
    internal static List<string> PreviewLines(string said)
    {
        if (said.IndexOf(NothingYet, StringComparison.Ordinal) is >= 0 and var at) said = said[(at + NothingYet.Length)..];
        static bool Warns(string l) => l.StartsWith("WARNING", StringComparison.Ordinal);
        static string Cut(string l) => l.Length > (Warns(l) ? 400 : 240) ? l[..(Warns(l) ? 400 : 240)] + " ..." : l;
        var lines = Covered(said).Split('\n').Select(l => Cut(OneLine(l).Trim())).Where(l => l.Length > 0 && !l.StartsWith("write it: ", StringComparison.Ordinal)).ToList();
        // the first line is the setting with its old and its new value, the file comes right after the warnings
        var room = Math.Max(500, 900 - lines.Where(Warns).Sum(l => l.Length));
        var kept = lines.Where((l, i) => Warns(l) || (room -= l.Length) >= 0 || i == 0).ToList();
        if (kept.Count < lines.Count) kept.Add($"({lines.Count - kept.Count} more line(s) in the preview: the same call without apply=true)");
        return kept;
    }

    private const string PerfOnWhat = "turn Performance mode ON: a hidden watcher gives the game the fast cores and High priority and " +
                                      "moves the listed helper programs to the slow cores while it runs (all put back when it ends)";

    /// <summary>How long a printed approval token stays valid.</summary>
    internal static readonly TimeSpan TokenLife = TimeSpan.FromMinutes(10);

    /// <summary>The clock the tokens use (tests move it).</summary>
    internal static Func<DateTime> Now = () => DateTime.UtcNow;

    /// <summary>Approval tokens printed and not used yet: token -> the command it was printed for, until when, and what the question showed.</summary>
    private static readonly ConcurrentDictionary<string, (string Key, DateTime Until, List<string> Look)> Tokens = new();

    /// <summary>Is this the token of a question that was asked for exactly this command, and still good?</summary>
    internal static bool Held(string? confirm, string[] cmd, string? workspace) =>
        !CanElicit && confirm is { Length: > 0 } && Tokens.TryGetValue(confirm, out var t) && t.Until >= Now() && t.Key == ApprovalKey(cmd, workspace);

    /// <summary>What one approval is bound to: the exact command line and the workspace it runs on (sha256, hex).</summary>
    internal static string ApprovalKey(string[] cmd, string? workspace)
    {
        var ws = workspace is { Length: > 0 } ? Path.GetFullPath(workspace).TrimEnd('\\', '/').ToLowerInvariant() : "";
        var bytes = Encoding.UTF8.GetBytes(string.Join("\0", cmd) + "\0\0" + ws);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>The user turned on yes-in-the-chat for a client with no form: CONCORD_APPROVE_IN_CHAT=1 in this server's
    /// environment (the AI app's MCP settings, which the user writes; tests set it). Off by default (review C6): a token
    /// printed to the AI reaches the user only if the AI passes the question on, so without the form the default is no.</summary>
    internal static bool? ChatApprovalForTests;

    internal static bool ChatApproval => ChatApprovalForTests ?? Environment.GetEnvironmentVariable("CONCORD_APPROVE_IN_CHAT") is { } v &&
        (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase));

    /// <summary>A name or value of the AI app stands in Concord's question: with its line breaks it read like Concord's own words.</summary>
    internal static string OneLine(string s) => string.Concat(s.Select(c => char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
        or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator ? ' ' : c));

    /// <summary>The user's yes for a write outside the workspace. A client that can ask the user always gets the form
    /// (confirm= never skips it). Without one the write is refused: the user runs the command themselves (a terminal, or the
    /// window), since nothing the AI sends back can prove the user said yes (review C6). Only when the user set
    /// CONCORD_APPROVE_IN_CHAT=1 does the refusal print a one-time token bound to this exact command and workspace, valid
    /// TokenLife; only that token passes, once; any other confirm= is refused with the question again (and a new token).
    /// Every yes is logged (LogApproval). Refused: the answer when it may not go ahead; Approved: a line for the answer
    /// saying how it was approved and where that is logged. look: what the preview said (<see cref="PreviewLines"/>), shown with the
    /// question, logged, and said again after the yes.</summary>
    internal static async Task<(string? Refused, string? Approved)> Approval(string what, string? confirm, string[] cmd, string? workspace,
        CancellationToken cancel, List<string>? look = null)
    {
        static string Told(List<string> seen) => string.Concat(seen.Select(l => "  " + l + "\n"));
        static string After(List<string> seen) => seen.Count == 0 ? "" : "\nThe question showed:\n" + Told(seen).TrimEnd();
        look ??= [];
        var key = ApprovalKey(cmd, workspace);
        // a password typed by mistake is refused before this; what is asked and logged shows none either, in the command and in the
        // sentence about it
        string[] shown = [.. Concord.Core.Extract.Secrets.HiddenArgs(cmd)];
        var line = OneLine(string.Join(" ", shown));
        foreach (var typed in cmd.Where((c, i) => c.Length > 0 && shown[i] == Concord.Core.Extract.Secrets.Mask)) what = what.Replace($"'{typed}'", $"'{Concord.Core.Extract.Secrets.Mask}'", StringComparison.Ordinal);
        what = OneLine(Concord.Core.Extract.Secrets.Hide(what));
        if (CanElicit)
        {
            var (action, content) = await Elicit($"Concord wants to {what}.\n\n{(look.Count == 0 ? "" : Told(look) + "\n")}Command: concord {line}\n\nGo ahead?", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["approve"] = new JsonObject { ["type"] = "boolean", ["title"] = "Go ahead", ["default"] = false } },
                ["required"] = new JsonArray("approve"),
            }, cancel);
            if (action != "accept" || content?["approve"]?.GetValueKind() != JsonValueKind.True)
                return ($"The user did not approve ({(action == "accept" ? "answered no" : action)}): nothing was done.", null);
            return (null, $"approved by the user through the client's form{(confirm is { Length: > 0 } ? " (confirm= is not used when the client can ask)" : "")}; " +
                          LogApproval(workspace, "form", line, what, look) + After(look));
        }
        if (!ChatApproval)
            return ($"This would {what}. Nothing was done.\n{Told(look)}Command: concord {line}\n" +
                    "This AI app cannot show Concord's question to the user, and Concord does not take a yes passed on through the " +
                    "chat. Tell the user what it would do and ask them to run it themselves: in a terminal (PowerShell) in " +
                    $"Concord's folder, .\\concord.exe {string.Join(" ", shown.Select(OneLine).Select(c => c.Length == 0 || c.Any(char.IsWhiteSpace) ? $"\"{c}\"" : c))}" +
                    " - or to do it in the Concord window. (A user who wants to answer in the chat instead can set " +
                    "CONCORD_APPROVE_IN_CHAT=1 in this AI app's settings for the Concord server.) confirm= is not taken.", null);
        var now = Now();
        foreach (var (t, old) in Tokens) if (old.Until < now) Tokens.TryRemove(t, out _);
        string why;
        if (confirm is not { Length: > 0 }) why = "";
        else if (Tokens.TryGetValue(confirm, out var held) && held.Key == key && held.Until >= now)
        {
            if (Tokens.TryRemove(confirm, out _))
                return (null, "approved with the one-time token the question printed; " + LogApproval(workspace, "token", line, what, held.Look) + After(held.Look));
            why = "that token was already used. ";
        }
        else why = Tokens.TryGetValue(confirm, out var other) && other.Key != key
            ? "that token was printed for another command or workspace. "
            : "confirm= takes only the token a refusal printed (unknown, used or expired: they last 10 minutes, once). ";
        var token = "ok-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
        Tokens[token] = (key, now + TokenLife, look);
        return ($"{why}This would {what}. Nothing was done.\n{Told(look)}Command: concord {line}\n" +
                $"Ask the user this question in plain words{(look.Count == 0 ? "" : ", with the old value, the new value and every WARNING")}. Only after they say yes, call again with exactly the same arguments and " +
                $"confirm=\"{token}\" (valid 10 minutes, once, for this command and workspace only; the approval is logged).", null);
    }

    /// <summary>Appends one approval to &lt;workspace&gt;\ledger\approvals.jsonl (else %LOCALAPPDATA%\Concord\approvals.jsonl):
    /// when, how (form | token), the command, what it does. Its own file, not changes.jsonl: an approval is no change to the
    /// setup, and bisect / the session report rank every changes.jsonl entry as one. Returns where it was logged.</summary>
    internal static string LogApproval(string? workspace, string how, string line, string what, List<string>? look = null)
    {
        var dir = workspace is { Length: > 0 } && Directory.Exists(workspace) ? Path.Combine(workspace, "ledger")
            : Path.Combine(Concord.Core.Util.UserFolders.LocalAppData(), "Concord");
        var file = Path.Combine(dir, "approvals.jsonl");
        var entry = new JsonObject
        {
            ["when"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), ["kind"] = "approval", ["how"] = how,
            ["by"] = how == "form" ? "the user, through the client's form" : "the caller, with the one-time token the refusal printed",
            ["command"] = "concord " + line, ["what"] = what,
        };
        if (look is { Count: > 0 }) entry["shown"] = new JsonArray([.. look.Select(l => (JsonNode)l)]);
        try
        {
            Directory.CreateDirectory(dir);
            lock (Tokens) File.AppendAllText(file, entry.ToJsonString() + "\n", new UTF8Encoding(false));
            return $"logged in {file}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"NOT logged ({e.Message})"; }
    }

    /// <summary>One open question of `concord ask status`.</summary>
    internal sealed record OpenQuestion(string Id, string Text, string? Why, string[] Options, string? Recommended);

    /// <summary>The open questions in `concord ask status` output ("  [ ] ID (origin): text", then "why:" and "options:").</summary>
    internal static List<OpenQuestion> OpenQuestions(string status)
    {
        var list = new List<OpenQuestion>();
        var lines = status.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var m = Regex.Match(lines[i], @"^  \[ \] (\S+) \([^)]*\): (.*)$");
            if (!m.Success) continue;
            string? why = null, rec = null;
            var options = Array.Empty<string>();
            for (var j = i + 1; j < lines.Count && lines[j].StartsWith("      "); j++)
            {
                var t = lines[j].Trim();
                if (t.StartsWith("why: ")) why = t[5..];
                else if (t.StartsWith("options: "))
                {
                    var o = t[9..];
                    var r = o.IndexOf("   (recommended: ", StringComparison.Ordinal);
                    if (r >= 0) { rec = o[(r + 17)..].TrimEnd(')'); o = o[..r]; }
                    options = o.Split(" | ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }
            }
            list.Add(new(m.Groups[1].Value, m.Groups[2].Value, why, options, rec));
        }
        return list;
    }

    /// <summary>The form for one question: one of its options (the name before ':'), or the user's own words, and a note.</summary>
    internal static JsonObject QuestionForm(OpenQuestion q)
    {
        var props = new JsonObject();
        var options = q.Options.Where(o => o.Split(':')[0].Trim().Length > 0).ToList();
        if (options.Count > 0)
            props["choice"] = new JsonObject
            {
                ["type"] = "string", ["title"] = "Answer",
                ["enum"] = new JsonArray(options.Select(o => (JsonNode)o.Split(':')[0].Trim()).ToArray()),
                ["enumNames"] = new JsonArray(options.Select(o => (JsonNode)o).ToArray()),
            };
        props["own_words"] = new JsonObject { ["type"] = "string", ["title"] = options.Count > 0 ? "Or in your own words" : "Answer" };
        props["note"] = new JsonObject { ["type"] = "string", ["title"] = "Note (optional)" };
        return new JsonObject { ["type"] = "object", ["properties"] = props };
    }

    /// <summary>A question as text, for a client that cannot ask the user itself.</summary>
    internal static string QuestionText(OpenQuestion q) =>
        $"{q.Id}: {q.Text}" + (q.Why != null ? $"\n  why: {q.Why}" : "") +
        (q.Options.Length > 0 ? $"\n  options: {string.Join(" | ", q.Options)}" : "") + (q.Recommended != null ? $"\n  recommended: {q.Recommended}" : "");

    /// <summary>action="ask user": the next open question (or id=) put to the user through the client, and the answer
    /// stored (concord ask answer, by the user); without elicitation the question comes back to relay.</summary>
    internal static async Task<(string Text, bool Error)> AskUser(JsonObject args, CancellationToken cancel)
    {
        var ws = Text(args["workspace"]) is { Length: > 0 } w ? w : Pinned();
        if (NoPlace(["ask", "answer"]) is { } noPlace && Text(args["workspace"]) is not { Length: > 0 }) return (noPlace, true);
        string[] Ws(params string[] c) => ws != null ? [.. c, "--workspace", ws] : c;
        var (code, status) = await RunChild(Ws("ask", "status"), TimeSpan.FromMinutes(5), cancel);
        if (code is not (0 or 2)) return (status, true);
        var open = OpenQuestions(status);
        var id = Text(args["id"]);
        var q = id is { Length: > 0 } ? open.FirstOrDefault(x => x.Id == id) : open.FirstOrDefault();
        if (q == null) return (id is { Length: > 0 } ? $"no open question '{id}' (open: {string.Join(", ", open.Select(x => x.Id))})" : "no open questions", id is { Length: > 0 });
        if (!CanElicit)
            return ($"This client cannot ask the user itself. Put this question to them, then store the answer with concord_decisions " +
                    $"action=\"ask answer\" id={q.Id} value=...:\n\n{QuestionText(q)}", false);
        var message = q.Text + (q.Why != null ? $"\n\nWhy: {q.Why}" : "") + (q.Recommended != null ? $"\nRecommended: {q.Recommended}" : "");
        var (action, content) = await Elicit(message, QuestionForm(q), cancel);
        if (action != "accept") return ($"{q.Id}: the user did not answer ({action}); nothing stored", false);
        var value = Text(content?["own_words"]) is { Length: > 0 } words ? words : Text(content?["choice"]);
        if (value is not { Length: > 0 }) return ($"{q.Id}: the user gave no answer; nothing stored", false);
        var cmd = new List<string> { "ask", "answer", q.Id, value, "--by", "user" };
        if (Text(content?["note"]) is { Length: > 0 } note) cmd.AddRange(["--note", note]);
        var (c, text) = await RunChild(Ws([.. cmd]), TimeSpan.FromMinutes(5), cancel);
        return (text, c is not (0 or 2));
    }

    // ---------- resources ----------

    internal static readonly (string Template, string Name, string Description)[] ResourceTemplates =
    [
        ("concord://mod/{name}", "mod", "A mod's dossier: identity, health, settings, quests, script signals, dialogue summary."),
        ("concord://plugin/{name}", "plugin", "A plugin: its layer, flags, masters, the plugins that need it, LOOT and houseCARL lines on it."),
        ("concord://crash/{id}", "crash", "One crash signature of the crash triage (its number in crashes.md)."),
        ("concord://ledger/{date}", "ledger", "The change ledger of one day (yyyy-MM-dd)."),
        ("concord://session/{id}", "session", "One game session's report (1 = newest, 2, or an id like 2026-12-18_09-58)."),
    ];

    /// <summary>The workspace of this server's last tool call that named one: resources read it (a URI carries none), else
    /// the server's default.</summary>
    internal static volatile string? LastWorkspace;

    /// <summary>resources/read: a concord:// resource as Markdown, or null when the uri names none (the problem in Why).</summary>
    internal static async Task<(string? Text, string? Why)> ReadResource(string uri, CancellationToken cancel)
    {
        var m = Regex.Match(uri, @"^concord://(mod|plugin|crash|ledger|session)/(.+)$");
        if (!m.Success) return (null, $"unknown resource '{uri}' (templates: {string.Join(", ", ResourceTemplates.Select(t => t.Template))})");
        var kind = m.Groups[1].Value;
        var arg = Uri.UnescapeDataString(m.Groups[2].Value);
        var ws = LastWorkspace ?? Pinned() ?? WorkspaceOf([]);
        if (ws == null) return (null, "no workspace: run concord_workspace action=init first");
        if (LastWorkspace == null && kind is "ledger" or "session" && NoPlace([ResourceCommand(kind)]) is { } noPlace) return (null, noPlace);
        // a URI names no workspace: every answer says which one was read (the last call's, which can differ from the pinned)
        var whose = LastWorkspace != null ? "the workspace of this server's last call that named one" : "this server's default";
        // the tool calls' guard: mod / plugin pages are built from what extract writes; crash / ledger / session are logs reads
        var (refusal, note) = Conflict(ws, ResourceCommand(kind), background: false, writes: false);
        if (refusal != null) return (null, $"{refusal} (workspace {ws})");
        var (text, why) = await ReadResourceIn(kind, arg, ws, cancel);
        return (text == null ? null : $"workspace read: {ws} ({whose})\n\n{(note != null ? note + "\n\n" : "")}{text}", why == null ? null : $"{why} (workspace {ws})");
    }

    /// <summary>The command a resource kind reads like (its group decides refusal or note).</summary>
    internal static string ResourceCommand(string kind) => kind switch
    {
        "mod" or "plugin" => "dossier", "crash" => "crashes", "ledger" => "ledger", _ => "session",
    };

    private static async Task<(string? Text, string? Why)> ReadResourceIn(string kind, string arg, string ws, CancellationToken cancel)
    {
        var state = Path.Combine(ws, "state");
        async Task<(int Code, string Text)> Run(params string[] c) => await RunChild([.. c, "--workspace", ws], TimeSpan.FromMinutes(10), cancel);
        string? ReadState(string file) { try { return File.ReadAllText(Path.Combine(state, file)); } catch (IOException) { return null; } }
        switch (kind)
        {
            case "mod":
            {
                var (code, text) = await Run("dossier", arg);
                return code is 0 or 2 ? (Cap(text, "resource-mod", ws), null) : (null, text.Trim());
            }
            case "crash":
            {
                var md = ReadState("crashes.md");
                if (md == null) return (null, "no crash triage yet: run concord_logs action=crashes");
                var start = Regex.Match(md, $@"^## {Regex.Escape(arg)}\. .*$", RegexOptions.Multiline);
                if (!start.Success) return (null, $"no crash signature {arg} in crashes.md");
                var next = Regex.Match(md[(start.Index + start.Length)..], @"^## ", RegexOptions.Multiline);
                return (md.Substring(start.Index, next.Success ? start.Length + next.Index : md.Length - start.Index).TrimEnd(), null);
            }
            case "ledger":
            {
                if (!DateOnly.TryParseExact(arg, "yyyy-MM-dd", out _)) return (null, $"ledger: '{arg}' is not a date (yyyy-MM-dd)");
                var (code, text) = await Run("ledger", "between", arg + " 00:00", arg + " 23:59");
                if (code is not (0 or 2)) return (null, text.Trim());
                return (Cap(ReadState("ledger.md") ?? text, "resource-ledger", ws), null);
            }
            case "session":
            {
                var (code, text) = await Run("session", "--session", arg);
                if (code is not (0 or 2)) return (null, text.Trim());
                return (Cap(ReadState("session.md") ?? text, "resource-session", ws), null);
            }
            default:
                return (PluginPage(ws, arg), null);
        }
    }

    /// <summary>concord://plugin/{name}: the plugin's entry in state\plugins.json, the plugins that name it as a master, and
    /// the LOOT and houseCARL check lines that name it.</summary>
    internal static string PluginPage(string ws, string name)
    {
        var state = Path.Combine(ws, "state");
        JsonArray? plugins = null;
        try { plugins = JsonNode.Parse(File.ReadAllText(Path.Combine(state, "plugins.json"))) as JsonArray; }
        catch (Exception e) when (e is IOException or JsonException) { }
        if (plugins == null) return "no plugin data yet: run concord_scan action=extract";
        var entry = plugins.OfType<JsonObject>().FirstOrDefault(p => string.Equals(Text(p["name"]), name, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return $"'{name}' is not a plugin of this profile";
        var sb = new StringBuilder($"# {Text(entry["name"])}\n\n");
        foreach (var (k, v) in entry)
            if (k is not ("name" or "masters")) sb.Append($"- {k}: {v?.ToJsonString().Trim('"')}\n");
        var masters = (entry["masters"] as JsonArray ?? []).Select(x => Text(x)).ToList();
        sb.Append($"- masters ({masters.Count}): {string.Join(", ", masters)}\n");
        var users = plugins.OfType<JsonObject>().Where(p => (p["masters"] as JsonArray ?? []).Any(x => string.Equals(Text(x), name, StringComparison.OrdinalIgnoreCase)))
            .Select(p => Text(p["name"])).ToList();
        sb.Append($"- needed by ({users.Count}): {string.Join(", ", users.Take(60))}{(users.Count > 60 ? $" ... +{users.Count - 60}" : "")}\n");
        foreach (var (file, title) in new[] { ("loot.md", "LOOT"), ("hccheck.md", "houseCARL check") })
        {
            string[] lines;
            try { lines = File.ReadAllLines(Path.Combine(state, file)); }
            catch (IOException) { continue; }
            var hits = lines.Where(l => l.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0) continue;
            sb.Append($"\n## {title} ({hits.Count} line(s), state\\{file})\n");
            foreach (var l in hits.Take(40)) sb.Append(l).Append('\n');
            if (hits.Count > 40) sb.Append($"... +{hits.Count - 40} more\n");
        }
        return Cap(sb.ToString().TrimEnd(), "resource-plugin", ws);
    }
}
