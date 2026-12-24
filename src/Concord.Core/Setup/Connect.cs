using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Setup;

/// <summary>One change connect makes (or would make): Kind run (a program's own command) | append (a marked block) |
/// remove (that block) | copy | delete | backup | print (lines for the user to paste; nothing written).</summary>
public sealed record ConnectChange(string Kind, string Target, string Text);

/// <summary>What `concord connect` did. State: added | already | removed | not-added | dry-run | printed | needs-yes |
/// exists-outside (the app has this server already, not from Concord: left alone) | edited (the block changed since Concord
/// wrote it: the backup is offered, nothing cut) | damaged (markers doubled or half there) | toml-error (config.toml does
/// not parse: nothing written) | override-present (AGENTS.override.md: the note was not written) | unavailable (the app's
/// command, Concord's plugin folder or houseCARL is not there) | failed (the app's command failed). Exit: 0 done or nothing
/// to do, 1 failed, 2 nothing (or not all) written and the message says why.</summary>
public sealed class ConnectResult
{
    public string App { get; set; } = "";
    public string Part { get; set; } = "";
    public string Action { get; set; } = "add";
    public bool DryRun { get; set; }
    public string State { get; set; } = "";
    public string Message { get; set; } = "";
    public List<ConnectChange> Changes { get; set; } = [];
    public string? File { get; set; }
    public string? Backup { get; set; }
    public List<string> Notes { get; set; } = [];
    public int Exit { get; set; }
    /// <summary>An earlier run of this change was stopped half way (Connect.Stopped).</summary>
    [System.Text.Json.Serialization.JsonIgnore] internal bool Resumed { get; set; }
}

/// <summary>M23 `concord connect &lt;app&gt; --part server|plugin|guide|housecarl [--dry-run] [--undo] [--yes]` and
/// `connect &lt;app&gt; --print`. Claude Code only through its own `claude mcp` / `claude plugin` commands (Concord never
/// writes .claude.json). Codex: a block between marker lines in config.toml, written only when the file parses before and
/// after, with a backup first; undo removes the block only while it is what Concord wrote (its hash, kept in
/// %LOCALAPPDATA%\Concord\connect.json), with the line breaks it added, keeping the file's line ends and BOM, so add + undo
/// is byte-identical. Codex's guide: Concord's skills to home\.agents\skills, its three helpers to CODEX_HOME\agents as
/// TOML, and only with --agents-note a short marked note at the end of CODEX_HOME\AGENTS.md (never when
/// AGENTS.override.md exists; that file is never written, changed or deleted). The other apps: lines to copy, no write.</summary>
public static class Connect
{
    public static readonly string[] Parts = ["server", "plugin", "guide", "housecarl"];

    /// <summary>Runs an app's own command: (exit code, output). Tests replace it.</summary>
    public static Func<string, IReadOnlyList<string>, (int Code, string Output)> RunProgram { get; set; } = RunReal;

    /// <summary>The record of what connect wrote (block hashes, copied files): %LOCALAPPDATA%\Concord\connect.json.</summary>
    public static string RecordFile(AppEnv env) => Path.Combine(env.LocalAppData, "Concord", "connect.json");

    /// <param name="concordExe">the concord.exe the apps should start</param>
    /// <param name="pluginDir">Concord's plugin folder (marketplace.json, skills, agents)</param>
    /// <param name="houseCarl">housecarl-mcp.exe (null: not found)</param>
    /// <param name="houseCarlOnlyByEnv">Concord finds houseCARL only through CONCORD_HOUSECARL: the Codex block passes it</param>
    /// <param name="replace">Claude Code's server: a "concord" entry that starts another Concord is replaced by this one
    /// (remove, then add); without it such an entry is left alone and named</param>
    public static ConnectResult Run(string app, string? part, bool undo, bool dryRun, bool yes, bool print, bool agentsNote, AppEnv env,
        string concordExe, string pluginDir, string? houseCarl, bool houseCarlOnlyByEnv, bool replace = false)
    {
        app = app.Trim().ToLowerInvariant();
        var known = AiApps.Apps.FirstOrDefault(a => a.Id == app);
        if (known.Id == null) throw new ArgumentException($"no AI app '{app}' (known: {string.Join(", ", AiApps.Apps.Select(a => a.Id))})");
        var r = new ConnectResult { App = app, Part = print ? "lines" : part ?? "server", Action = print ? "print" : undo ? "undo" : "add" };
        if (print) return Print(r, app, env, concordExe);
        if (!known.OneClick)
            return Done(r, "unavailable", 2, $"{known.Name}: Concord does not write its settings; `concord connect {app} --print` shows the lines to paste");
        if (!Parts.Contains(r.Part)) throw new ArgumentException($"--part {r.Part}: use {string.Join(" | ", Parts)}");
        r.DryRun = dryRun || !yes;
        var what = r.Part switch { "plugin" => "Concord's plugin", "guide" => "Concord's skills", "housecarl" => "houseCARL", _ => "Concord" };
        Begin(r, env, r.Action == "undo" ? $"taking {what} out of {known.Name}" : $"adding {what} to {known.Name}",
            $"concord connect {app} --part {r.Part}{(undo ? " --undo" : "")}{(replace ? " --replace" : "")}{(agentsNote ? " --agents-note" : "")} --yes");
        var res = app == "claude-code" ? ClaudeCode(r, env, concordExe, pluginDir, houseCarl, replace) : Codex(r, env, concordExe, pluginDir, houseCarl, houseCarlOnlyByEnv, agentsNote);
        End(res, env);
        if (!dryRun && !yes && res.State == "dry-run")
        {
            res.State = "needs-yes";
            res.Exit = 2;
            res.Message += " - nothing changed: add --yes to make this change";
        }
        return res;
    }

    // ---------------- stopped half way ----------------

    /// <summary>A change on record before its first write (connect.json "pending app part"), gone when it was done. Still
    /// there later: Concord was stopped in it (review 22 Dec, C). Was: the server it takes out to put its own in.</summary>
    internal sealed class Pending
    {
        public string What { get; set; } = "";
        public string Again { get; set; } = "";
        public string? Was { get; set; }
        public DateTime When { get; set; }
        public int Pid { get; set; }
    }

    private const string PendingKey = "pending ";

    internal static void Begin(ConnectResult r, AppEnv env, string what, string again)
    {
        var key = PendingKey + r.App + " " + r.Part;
        var earlier = LoadRecord(env, key)?.Deserialize<Pending>(Util.Json.Options);
        r.Resumed = earlier != null;
        if (!r.DryRun)
            SaveRecord(env, key, JsonSerializer.SerializeToNode(new Pending { What = what, Again = again, Was = earlier?.Was, When = DateTime.UtcNow, Pid = Environment.ProcessId }, Util.Json.Options));
    }

    /// <summary>The change is through, or refused with nothing half done; a repeat that failed leaves the note of the first stop.</summary>
    internal static void End(ConnectResult r, AppEnv env)
    {
        if (!r.DryRun && !(r.Resumed && r.State is "failed" or "unavailable" or "toml-error")) SaveRecord(env, PendingKey + r.App + " " + r.Part, null);
    }

    private static void Was(ConnectResult r, AppEnv env, string? command)
    {
        var key = PendingKey + r.App + " " + r.Part;
        if (LoadRecord(env, key)?.Deserialize<Pending>(Util.Json.Options) is not { } p) return;
        p.Was = command;
        SaveRecord(env, key, JsonSerializer.SerializeToNode(p, Util.Json.Options));
    }

    /// <summary>The changes to the AI apps and to Mod Organizer's button that Concord was stopped in, each with the command
    /// that finishes it. One another running Concord is at now is not among them.</summary>
    public static List<(string Text, string Next)> Stopped(AppEnv env)
    {
        JsonObject? all;
        try { all = File.Exists(RecordFile(env)) ? JsonNode.Parse(File.ReadAllText(RecordFile(env))) as JsonObject : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return []; }
        var list = new List<(string, string)>();
        foreach (var (key, node) in all ?? [])
        {
            Pending? p = null;
            try { if (key.StartsWith(PendingKey, StringComparison.Ordinal)) p = node.Deserialize<Pending>(Util.Json.Options); }
            catch (JsonException) { }
            if (p == null || (p.Pid != Environment.ProcessId && Util.AtomicFile.Alive(p.Pid, p.When))) continue;
            list.Add(($"Concord was stopped on {p.When.ToLocalTime():yyyy-MM-dd HH:mm} while it was {p.What}, so that may be only half done.{(p.Was != null ? $" Before, the server there was: {p.Was}." : "")}", p.Again));
        }
        return list;
    }

    // ---------------- Claude Code ----------------

    private static ConnectResult ClaudeCode(ConnectResult r, AppEnv env, string concordExe, string pluginDir, string? houseCarl, bool replace)
    {
        var detected = AiApps.Detect(env).First(a => a.Id == "claude-code");
        var claude = env.OnPath("claude");
        List<string[]> cmds;
        bool there;
        string? before = null;   // the entry --replace takes out
        switch (r.Part)
        {
            case "server":
                there = detected.Concord == true;
                cmds = r.Action == "add" ? [["mcp", "add", "--scope", "user", "concord", "--", concordExe, "mcp"]] : [["mcp", "remove", "--scope", "user", "concord"]];
                // a "concord" entry that starts ANOTHER Concord (a dev build, an older folder) is not this one's: never
                // "already done", never removed by undo; named, and replaced only when asked (AI test 21 Dec, finding 1)
                if (there && detected.ConcordAt is { } at && !AiApps.Starts(at, concordExe))
                {
                    r.File = detected.ConfigFile;
                    if (r.Action == "undo")
                        return Done(r, "exists-outside", 2, $"Claude Code's \"concord\" server starts another Concord ({at}), not this one ({concordExe}): " +
                            "left as it is, since this Concord did not add it. Remove it yourself (claude mcp remove --scope user concord) if you do not want it");
                    if (!replace)
                        return Done(r, "exists-outside", 2, $"Claude Code has a \"concord\" server already, but it starts another Concord ({at}), not this one ({concordExe}): " +
                            "left as it is. Replace it with this Concord? (connect claude-code --part server --replace)");
                    cmds = [["mcp", "remove", "--scope", "user", "concord"], .. cmds];
                    there = false;
                    before = at;
                }
                break;
            case "housecarl":
                there = detected.HouseCarl == true;
                // a "housecarl" entry Concord did not add (the user's own, by hand or `claude mcp add`) is theirs: never
                // "added", never removed by undo (AI re-test 21 Dec, B2); Concord's own is the one its record names
                if (there && !detected.HouseCarlByConcord)
                {
                    r.File = detected.ConfigFile;
                    var hcAt = detected.HouseCarlAt is { } c ? $" ({c})" : "";
                    return r.Action == "undo"
                        ? Done(r, "exists-outside", 2, $"Claude Code's \"housecarl\" server{hcAt} was not added by Concord: left as it is. Remove it yourself (claude mcp remove --scope user housecarl) if you do not want it")
                        : Done(r, "exists-outside", 2, $"Claude Code has its own \"housecarl\" server already{hcAt}, not added by Concord: left as it is; nothing to do");
                }
                if (r.Action == "add" && houseCarl == null) return Done(r, "unavailable", 2, "houseCARL is not installed: get it first (Nexus 181738), then add it to Claude Code");
                cmds = r.Action == "add" ? [["mcp", "add", "--scope", "user", "housecarl", "--", houseCarl!]] : [["mcp", "remove", "--scope", "user", "housecarl"]];
                break;
            case "plugin":
                there = detected.Plugin == true;
                if (r.Action == "add" && !File.Exists(Path.Combine(pluginDir, ".claude-plugin", "marketplace.json")))
                    return Done(r, "unavailable", 2, $"Concord's plugin folder has no marketplace file: {Path.Combine(pluginDir, ".claude-plugin", "marketplace.json")}");
                // marketplace remove also uninstalls its plugins; uninstall first keeps each step on its own
                cmds = r.Action == "add"
                    ? [["plugin", "marketplace", "add", pluginDir], ["plugin", "install", "concord@concord", "--scope", "user"]]
                    : [["plugin", "uninstall", "concord@concord", "--scope", "user"], ["plugin", "marketplace", "remove", "concord"]];
                // stopped (now or by an earlier Concord) between the two: the marketplace is there without its plugin
                if (!there && AiApps.PluginMarketplaceDir(env) is { } half && SameDir(half, pluginDir))
                {
                    cmds.RemoveAt(0);
                    there = r.Action == "undo";
                }
                // the marketplace is a local folder: a moved Concord folder leaves Claude Code reading the old one (C28);
                // add takes it out and adds it again from this folder
                if (r.Action == "add" && AiApps.PluginMarketplaceDir(env) is { } oldDir && !SameDir(oldDir, pluginDir))
                {
                    cmds = [["plugin", "uninstall", "concord@concord", "--scope", "user"], ["plugin", "marketplace", "remove", "concord"], .. cmds];
                    if (!there) cmds.RemoveAt(0);
                    there = false;
                    r.Notes.Add($"Claude Code reads Concord's plugin from {oldDir}, not this Concord's folder ({pluginDir}): it is added again from here");
                }
                break;
            default:
                return Done(r, "unavailable", 2, "Claude Code takes Concord's skills and helpers as its plugin: use --part plugin");
        }
        r.File = detected.ConfigFile;
        var what = r.Part == "plugin" ? "Concord's plugin" : r.Part == "housecarl" ? "houseCARL" : "Concord";
        if (r.Action == "add" && there) return Done(r, "already", 0, $"{what} is in Claude Code already; nothing to do");
        if (r.Action == "undo" && !there)
        {
            if (r.Part == "housecarl" && !r.DryRun && LoadRecord(env, HouseCarlKey) != null) SaveRecord(env, HouseCarlKey, null);
            return Done(r, "not-added", 0, $"{what} is not in Claude Code; nothing to undo");
        }
        foreach (var c in cmds) r.Changes.Add(new("run", "claude", "claude " + string.Join(" ", c.Select(Quote))));
        r.Notes.Add("Claude Code's own command changes its settings; Concord does not edit .claude.json");
        // the dry run says it too: the window's Add button runs exactly what the dry run promised, and with no `claude` the
        // run ended "unavailable" (exit 2) while the window said Done (rctest1221)
        if (claude == null) return Done(r, "unavailable", 2, "Claude Code's `claude` command is not on PATH: open a new terminal after installing Claude Code, or run the lines shown yourself");
        if (r.DryRun) return Done(r, "dry-run", 0, $"would run {cmds.Count} Claude Code command{(cmds.Count == 1 ? "" : "s")}");
        // on record before the command, so an entry it leaves is known as Concord's
        var earlier = r.Part == "housecarl" ? LoadRecord(env, HouseCarlKey) : null;
        if (r.Part == "housecarl" && r.Action == "add")
            SaveRecord(env, HouseCarlKey, JsonSerializer.SerializeToNode(new HouseCarlRecord { Command = houseCarl!, Added = DateTime.Now }, Util.Json.Options));
        var entry = before != null ? Entry(detected.ConfigFile, "concord") : null;
        if (before != null) Was(r, env, before);
        var (marketAdded, taken) = (false, false);
        foreach (var c in cmds)
        {
            var (code, output) = RunProgram(claude, c);
            if (code != 0)
            {
                var failed = $"`claude {string.Join(" ", c.Select(Quote))}` failed (exit {code}): {output.Trim()}";
                // the plugin is two commands: a marketplace added here without its plugin is taken out again (C28)
                if (marketAdded)
                {
                    var (undoCode, undoOut) = RunProgram(claude, ["plugin", "marketplace", "remove", "concord"]);
                    failed += undoCode == 0 ? "; the marketplace added just before was removed again, so no half-added plugin is left"
                        : $"; the marketplace added just before is still there (removing it failed: {undoOut.Trim()}): `claude plugin marketplace remove concord` takes it out";
                }
                if (r.Part == "housecarl" && r.Action == "add") SaveRecord(env, HouseCarlKey, earlier);
                // --replace took the other Concord's entry out and could not put this one in: that one comes back
                if (taken)
                    failed += entry != null && RunProgram(claude, ["mcp", "add-json", "--scope", "user", "concord", entry]).Code == 0
                        ? "; the entry that was there before is back" : $"; the entry that was there before is gone, it started: {before}";
                return Done(r, "failed", 1, failed);
            }
            if (c is ["plugin", "marketplace", "add", ..]) marketAdded = true;
            if (before != null && c is ["mcp", "remove", ..]) taken = true;
        }
        if (r.Part == "housecarl" && r.Action == "undo") SaveRecord(env, HouseCarlKey, null);
        return Done(r, r.Action == "add" ? "added" : "removed", 0,
            r.Action == "add" ? $"{what} added to Claude Code: start a new session (or /mcp) to see it" : $"{what} removed from Claude Code");
    }

    /// <summary>A server's whole entry in Claude Code's file, as one line for `claude mcp add-json`. claude.cmd runs through
    /// cmd.exe, which gives these signs a meaning of their own: as JSON escapes they have none.</summary>
    private static string? Entry(string? file, string server)
    {
        try
        {
            if (file == null || JsonNode.Parse(File.ReadAllText(file))?["mcpServers"]?[server] is not JsonObject e) return null;
            return e.ToJsonString().Replace("%", "\\u0025").Replace("^", "\\u005E").Replace("|", "\\u007C").Replace("!", "\\u0021");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    private const string HouseCarlKey = "claude-code housecarl";

    /// <summary>The houseCARL entry this Concord added to Claude Code (connect.json "claude-code housecarl").</summary>
    private sealed class HouseCarlRecord
    {
        public string Command { get; set; } = "";
        public DateTime Added { get; set; }
    }

    /// <summary>Did Concord add Claude Code's "housecarl" entry: its record names the program that entry starts.</summary>
    public static bool AddedHouseCarl(AppEnv env, string commandLine) =>
        LoadRecord(env, HouseCarlKey)?.Deserialize<HouseCarlRecord>(Util.Json.Options) is { Command.Length: > 0 } rec && AiApps.Starts(commandLine, rec.Command);

    // ---------------- Codex ----------------

    private static ConnectResult Codex(ConnectResult r, AppEnv env, string concordExe, string pluginDir, string? houseCarl, bool houseCarlOnlyByEnv, bool agentsNote)
    {
        var config = Path.Combine(env.CodexHome, "config.toml");
        switch (r.Part)
        {
            case "server":
            {
                var body = new List<string>
                {
                    "[mcp_servers.concord]",
                    $"command = {Toml(concordExe)}",
                    "args = [\"mcp\"]",
                    "startup_timeout_sec = 30",
                    // Concord's own call limit is 20 min; Codex's default wait is shorter
                    "tool_timeout_sec = 1260",
                    // Codex grades a whole tool by its readOnlyHint (C34, its config reference): concord_scan and concord_look
                    // are read-only and run without asking; the other eight groups each hold a command that writes, so Codex
                    // asks before every call of theirs, reads too. "prompt" would ask for scan and look as well, "auto" never
                    "# writes: concord_scan and concord_look run without asking; Codex asks before each call of the other Concord tools",
                    "default_tools_approval_mode = \"writes\"",
                };
                // only when Concord, started by Codex, would not find houseCARL by itself
                if (houseCarlOnlyByEnv && houseCarl != null) body.AddRange(["", "[mcp_servers.concord.env]", $"CONCORD_HOUSECARL = {Toml(houseCarl)}"]);
                return TomlBlock(r, env, config, "concord", "concord", body, concordExe);
            }
            case "housecarl":
            {
                if (r.Action == "add" && houseCarl == null) return Done(r, "unavailable", 2, "houseCARL is not installed: get it first (Nexus 181738), then add it to Codex");
                var body = new List<string>
                {
                    "[mcp_servers.housecarl]",
                    $"command = {Toml(houseCarl ?? "")}",
                    "startup_timeout_sec = 30",
                    "tool_timeout_sec = 600",
                    "default_tools_approval_mode = \"writes\"",
                };
                return TomlBlock(r, env, config, "concord housecarl", "housecarl", body, houseCarl);
            }
            case "guide":
                return CodexGuide(r, env, pluginDir, agentsNote);
            default:
                return Done(r, "unavailable", 2, "Codex takes Concord's skills and helpers as the guide: use --part guide");
        }
    }

    /// <param name="command">the program the block starts now: Concord's own block that starts another one (a moved
    /// Concord or houseCARL folder, C28) is replaced</param>
    private static ConnectResult TomlBlock(ConnectResult r, AppEnv env, string file, string marker, string table, List<string> body, string? command = null)
    {
        r.File = file;
        var start = $"# >>> {marker}";
        var end = $"# <<< {marker}";
        var how = $"# added by Concord; `concord connect codex --part {r.Part} --undo` removes it";
        string? Validate(string text)
        {
            try { _ = Tomlyn.Toml.ToModel(text); return null; }
            catch (Tomlyn.TomlException e) { return e.Message.Split('\n')[0]; }
        }
        bool HasTable(string text) =>
            Tomlyn.Toml.ToModel(text) is { } m && m.TryGetValue("mcp_servers", out var s) && s is Tomlyn.Model.TomlTable t && t.ContainsKey(table);
        var key = $"codex:{r.Part}";
        if (NotUtf8(file) is { } encoding) return Done(r, "failed", 2, encoding);
        if (r.Action == "add")
        {
            var (_, text, _) = ReadText(file);
            if (Validate(text) is { } bad) return Done(r, "toml-error", 2, $"{file} has a TOML error ({bad}); fix it in Codex first, nothing was written");
            if (HasTable(text))
            {
                if (Markers(text, start, end).Count == 0)
                    return Done(r, "exists-outside", 2, $"Codex's config.toml has [mcp_servers.{table}] already, not added by Concord (by hand or `codex mcp add`): left as it is");
                var at = AiApps.ServerCommand(file, "toml", table);
                if (command == null || at == null || AiApps.Starts(at, command))
                    return Done(r, "already", 0, $"[mcp_servers.{table}] is in Codex's config.toml already (Concord's block); nothing to do");
                // Concord's block, but it starts a program in an old place: out with it, in with the one for this place
                var stale = $"Concord's [mcp_servers.{table}] in {file} starts {at}, not {command}";
                if (r.DryRun)
                {
                    r.Changes.Add(new("remove", file, $"Concord's block for {at}"));
                    r.Changes.Add(new("append", file, string.Join("\n", [start, how, .. body, end])));
                    return Done(r, "dry-run", 0, $"{stale}: would replace Concord's block with one for {command}");
                }
                var removed = RemoveBlock(r, env, key, file, start, end, Validate);
                if (removed.State != "removed") return Done(r, removed.State, removed.Exit, $"{stale}; it was not replaced: {removed.Message}");
                var added = AddBlock(r, env, key, file, start, end, [how, .. body], t => Validate(t) ?? (HasTable(t) ? null : $"[mcp_servers.{table}] missing after the write"),
                    "Start a new Codex session: /mcp lists it");
                if (added.State == "added") added.Message = $"{stale}: replaced. {added.Message}";
                return added;
            }
            return AddBlock(r, env, key, file, start, end, [how, .. body], t => Validate(t) ?? (HasTable(t) ? null : $"[mcp_servers.{table}] missing after the write"),
                "Start a new Codex session: /mcp lists it");
        }
        return RemoveBlock(r, env, key, file, start, end, Validate);
    }

    // ---------------- marked blocks ----------------

    private sealed class BlockRecord
    {
        public string File { get; set; } = "";
        public string Hash { get; set; } = "";
        public string Inserted { get; set; } = "";
        public bool CreatedFile { get; set; }
        public string? Backup { get; set; }
        public string When { get; set; } = "";
    }

    private static ConnectResult AddBlock(ConnectResult r, AppEnv env, string key, string file, string start, string end, List<string> body,
        Func<string, string?> validateAfter, string after, bool record = true)
    {
        if (NotUtf8(file) is { } encoding) return Done(r, "failed", 2, encoding);
        var (bom, text, existed) = ReadText(file);
        var nl = text.Contains("\r\n") ? "\r\n" : text.Contains('\n') ? "\n" : "\r\n";
        if (Markers(text, start, end).Count > 0)
            return Done(r, "damaged", 2, $"{file} has Concord's marker lines already but not its block; remove them by hand or restore a backup");
        var block = string.Join(nl, [start, .. body, end]);
        var sep = text.Length == 0 ? "" : text.EndsWith('\n') ? nl : nl + nl;
        var inserted = sep + block + nl;
        var next = text + inserted;
        if (validateAfter(next) is { } bad) return Done(r, "failed", 1, $"the change would break {file} ({bad}); nothing was written");
        var backup = existed ? $"{file}.concord-backup-{DateTime.Now:yyyyMMdd-HHmmss}" : null;
        // two changes in one second (server, then houseCARL) each keep their own backup
        for (var n = 2; backup != null && File.Exists(backup); n++) backup = $"{file}.concord-backup-{DateTime.Now:yyyyMMdd-HHmmss}-{n}";
        if (backup != null) r.Changes.Add(new("backup", backup, $"a copy of {Path.GetFileName(file)} before the change"));
        r.Changes.Add(new("append", file, block));
        r.Backup = backup;
        if (r.DryRun) return Done(r, "dry-run", 0, $"would add {Lines(body)} lines between the marker lines at the end of {file}");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (backup != null) File.Copy(file, backup, overwrite: false);
        // on record before it is written: a stop in between leaves no block that undo takes for someone else's
        if (record)
            SaveRecord(env, key, JsonSerializer.SerializeToNode(new BlockRecord
            {
                File = file, Hash = Sha(block.Replace("\r\n", "\n")), Inserted = inserted, CreatedFile = !existed, Backup = backup, When = DateTime.Now.ToString("s"),
            }, Util.Json.Options));
        Util.AtomicFile.WriteAllBytes(file, Bytes(bom, next));
        return Done(r, "added", 0, $"added to {file}{(backup != null ? $" (backup: {backup})" : "")}. {after}");
    }

    private static ConnectResult RemoveBlock(ConnectResult r, AppEnv env, string key, string file, string start, string end, Func<string, string?>? validate)
    {
        var rec = LoadRecord(env, key)?.Deserialize<BlockRecord>(Util.Json.Options);
        if (!File.Exists(file)) return Forget(r, env, key, "not-added", 0, $"{file} is not there; nothing to undo");
        if (NotUtf8(file) is { } encoding) return Done(r, "failed", 2, encoding);
        var (bom, text, _) = ReadText(file);
        var found = Markers(text, start, end);
        if (found.Count == 0) return Forget(r, env, key, "not-added", 0, $"Concord's block is not in {file}; nothing to undo");
        r.Backup = rec?.Backup;
        var offer = rec?.Backup is { } b && File.Exists(b) ? $"; the backup from before Concord's change: {b}" : "";
        if (found.Count > 1 || found[0].End < 0)
            return Done(r, "damaged", 2, $"Concord's marker lines in {file} are doubled or half there; nothing was cut{offer}");
        var (s, e) = found[0];
        var block = text[s..e];
        if (rec == null || Sha(block.Replace("\r\n", "\n")) != rec.Hash)
        {
            r.Changes.Add(new("print", file, block));
            return Done(r, "edited", 2, $"Concord's block in {file} was changed since Concord wrote it; nothing was cut (the block is shown){offer}");
        }
        string next;
        var leftover = "";
        // the exact text Concord inserted, only where the marker block is (a pasted copy elsewhere is never the one cut; Grok p331)
        var at = s - Math.Max(0, rec.Inserted.IndexOf(start, StringComparison.Ordinal));
        if (at >= 0 && string.CompareOrdinal(text, at, rec.Inserted, 0, rec.Inserted.Length) == 0) next = text.Remove(at, rec.Inserted.Length);
        else
        {
            // the text around the block changed: the block and the line break after it; the line break(s) Concord put before
            // the block cannot be told from the person's own, so they stay
            var len = e - s + (text.AsSpan(e).StartsWith("\r\n") ? 2 : text.AsSpan(e).StartsWith("\n") ? 1 : 0);
            next = text.Remove(s, len);
            leftover = " (a blank line Concord added before it may stay)";
        }
        if (validate?.Invoke(next) is { } bad) return Done(r, "failed", 1, $"removing the block would break {file} ({bad}); nothing was cut{offer}");
        var delete = rec.CreatedFile && next.Length == 0 && bom.Length == 0;
        r.Changes.Add(delete ? new("delete", file, "the file Concord made") : new("remove", file, block));
        if (r.DryRun) return Done(r, "dry-run", 0, delete ? $"would delete {file} (Concord made it)" : $"would remove Concord's block from {file}");
        if (delete) File.Delete(file);
        else Util.AtomicFile.WriteAllBytes(file, Bytes(bom, next));
        return Forget(r, env, key, "removed", 0, delete ? $"removed {file} (Concord made it)" : $"Concord's block removed from {file}{leftover}");
    }

    /// <summary>Each start marker line: (its start, the end of its end marker line, -1 when there is none).</summary>
    private static List<(int Start, int End)> Markers(string text, string start, string end)
    {
        var list = new List<(int, int)>();
        foreach (Match m in new Regex($"^{Regex.Escape(start)}\\r?$", RegexOptions.Multiline).Matches(text))
        {
            var e = new Regex($"^{Regex.Escape(end)}(?=\\r?$)", RegexOptions.Multiline).Match(text, m.Index);
            list.Add((m.Index, e.Success ? e.Index + e.Length : -1));
        }
        return list;
    }

    /// <summary>The words when a file is not UTF-8 text (saved as ANSI or UTF-16): writing it back would turn its letters
    /// into replacement characters, so Concord leaves it alone. Null when it is UTF-8 or not there.</summary>
    private static string? NotUtf8(string file)
    {
        try { return ReadText(file).Text.Contains('\0') ? Words() : null; }
        catch (DecoderFallbackException) { return Words(); }
        string Words() => $"{file} is not saved as UTF-8, so Concord cannot change it without damaging its letters; nothing was written. " +
                          "Open it in Notepad, choose Save as with the encoding UTF-8, and try again";
    }

    private static (byte[] Bom, string Text, bool Existed) ReadText(string file)
    {
        if (!File.Exists(file)) return ([], "", false);
        var bytes = File.ReadAllBytes(file);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[..3] : [];
        return (bom, new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, bom.Length, bytes.Length - bom.Length), true);
    }

    private static byte[] Bytes(byte[] bom, string text) => [.. bom, .. new UTF8Encoding(false).GetBytes(text)];

    // ---------------- Codex guide ----------------

    /// <summary>The note's routing: short, under 2 KB with its markers.</summary>
    public static readonly string[] AgentsNote =
    [
        "## Concord (Skyrim modlist checks)",
        "- Concord's MCP server (`concord`) reads an MO2 Skyrim list offline: crashes, saves, SKSE plugins, which mod wins a file, updates, what changed.",
        "- Read with Concord before any write to the list; its skills (concord*) say which tool and which order.",
        "- Record changes, patch plugins, Papyrus compile, BSA, NIF, Nexus lookups: houseCARL.",
        "- Saves: ReSaver++ on a COPY through `concord_logs action=\"saves report\"`; a cleaned copy only after the user's yes.",
        "- Long calls: start `concord_live` with background=true and wait with `concord_workspace action=jobs wait=600` at most.",
    ];

    /// <summary>The line every copied skill gets (Codex's per-call wait is shorter than Concord's longest calls).</summary>
    public const string CodexSkillNote =
        "\n\n## In Codex\n\nStart long Concord work (`concord_live`, a full check) with background=true and wait with " +
        "`concord_workspace action=jobs wait=600` at most, so no single call outlasts Codex's tool timeout.\n";

    private sealed class GuideRecord
    {
        public List<string[]> Files { get; set; } = [];  // [path, sha256]
        public List<string> Dirs { get; set; } = [];
    }

    private static ConnectResult CodexGuide(ConnectResult r, AppEnv env, string pluginDir, bool agentsNote)
    {
        var skillsTo = Path.Combine(env.Home, ".agents", "skills");
        var agentsTo = Path.Combine(env.CodexHome, "agents");
        var agentsMd = Path.Combine(env.CodexHome, "AGENTS.md");
        var overrideMd = Path.Combine(env.CodexHome, "AGENTS.override.md");
        const string noteStart = "<!-- >>> concord -->", noteEnd = "<!-- <<< concord -->";
        r.File = skillsTo;
        var key = "codex:guide";
        if (r.Action == "undo")
        {
            var rec = LoadRecord(env, key)?.Deserialize<GuideRecord>(Util.Json.Options);
            var changed = new List<string>();
            foreach (var f in rec?.Files ?? [])
            {
                if (!r.DryRun) Util.AtomicFile.CleanLeftovers(f[0]);
                if (!File.Exists(f[0])) continue;
                if (Sha(File.ReadAllBytes(f[0])) != f[1]) { changed.Add(f[0]); continue; }
                r.Changes.Add(new("delete", f[0], "copied by Concord"));
                if (!r.DryRun) File.Delete(f[0]);
            }
            foreach (var d in (rec?.Dirs ?? []).OrderByDescending(d => d.Length))
                if (!r.DryRun && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            r.Notes.AddRange(changed.Select(c => $"changed since Concord copied it, left in place: {c}"));
            var noteDone = File.Exists(agentsMd) && (NotUtf8(agentsMd) != null ? LoadRecord(env, "codex:agents-note") != null
                    : Markers(ReadText(agentsMd).Text, noteStart, noteEnd).Count > 0)
                ? RemoveBlock(new ConnectResult { App = r.App, Part = r.Part, Action = "undo", DryRun = r.DryRun }, env, "codex:agents-note", agentsMd, noteStart, noteEnd, null)
                : null;
            if (noteDone != null) { r.Changes.AddRange(noteDone.Changes); if (noteDone.Exit != 0) r.Notes.Add(noteDone.Message); }
            if (rec == null && noteDone == null) return Done(r, "not-added", 0, "Concord's skills are not in Codex (no record of a copy); nothing to undo");
            if (!r.DryRun) SaveRecord(env, key, changed.Count == 0 ? null : JsonSerializer.SerializeToNode(new GuideRecord
                { Files = rec!.Files.Where(f => changed.Contains(f[0])).ToList(), Dirs = rec.Dirs }, Util.Json.Options));
            return Done(r, r.DryRun ? "dry-run" : "removed", changed.Count > 0 || noteDone?.Exit > 0 ? 2 : 0,
                r.DryRun ? $"would remove {r.Changes.Count} files Concord copied" : $"removed what Concord copied{(changed.Count > 0 ? $"; {changed.Count} changed files left in place" : "")}");
        }

        var skillsFrom = Path.Combine(pluginDir, "skills");
        if (!Directory.Exists(skillsFrom)) return Done(r, "unavailable", 2, $"Concord's skills folder is not there: {skillsFrom}");
        if (LoadRecord(env, key) != null)
        {
            if (!r.Resumed) return Done(r, "already", 0, "Concord's skills are in Codex already (copied before); undo first to copy them again");
            // stopped half way: what is there of that copy goes out, then all of it is copied
            if (r.DryRun) return Done(r, "dry-run", 0, "would take out what a stopped copy left, then copy Concord's skills and helpers again");
            var u = CodexGuide(new ConnectResult { App = r.App, Part = r.Part, Action = "undo" }, env, pluginDir, agentsNote);
            if (u.Exit != 0) return Done(r, "edited", u.Exit, $"a copy was stopped half way; {u.Message}. {string.Join(". ", u.Notes)}");
        }
        var plan = new List<(string To, Func<byte[]> Content)>();
        foreach (var dir in Directory.GetDirectories(skillsFrom).Where(d => File.Exists(Path.Combine(d, "SKILL.md"))).Order(StringComparer.OrdinalIgnoreCase))
        {
            var dest = Path.Combine(skillsTo, Path.GetFileName(dir));
            if (Directory.Exists(dest)) { r.Notes.Add($"{dest} is there already (not Concord's copy): left as it is"); continue; }
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            {
                var src = f;
                var to = Path.Combine(dest, Path.GetRelativePath(dir, f));
                plan.Add((to, Path.GetFileName(f).Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)
                    ? () => Encoding.UTF8.GetBytes(File.ReadAllText(src).TrimEnd() + CodexSkillNote)
                    : () => File.ReadAllBytes(src)));
            }
        }
        var agentsFrom = Path.Combine(pluginDir, "agents");
        if (Directory.Exists(agentsFrom))
            foreach (var md in Directory.GetFiles(agentsFrom, "*.md").Order(StringComparer.OrdinalIgnoreCase))
            {
                var to = Path.Combine(agentsTo, Path.GetFileNameWithoutExtension(md) + ".toml");
                if (File.Exists(to)) { r.Notes.Add($"{to} is there already: left as it is"); continue; }
                var src = md;
                plan.Add((to, () => Encoding.UTF8.GetBytes(AgentToml(File.ReadAllText(src)))));
            }
        foreach (var (to, _) in plan) r.Changes.Add(new("copy", to, to.StartsWith(agentsTo, StringComparison.OrdinalIgnoreCase) ? "a Concord helper as a Codex agent" : "a Concord skill"));
        ConnectResult? note = null;
        List<(string To, byte[] Bytes)> files = [];
        if (!r.DryRun)
        {
            files = [.. plan.Select(p => (p.To, p.Content()))];
            // on record before anything is written: undo knows every file a stop can leave
            var record = new GuideRecord { Files = [.. files.Select(f => new[] { f.To, Sha(f.Bytes) })] };
            foreach (var (to, _) in files)
                for (var d = Path.GetDirectoryName(to); d != null && !Directory.Exists(d) && !record.Dirs.Contains(d); d = Path.GetDirectoryName(d)) record.Dirs.Add(d);
            SaveRecord(env, key, JsonSerializer.SerializeToNode(record, Util.Json.Options));
        }
        if (agentsNote)
        {
            if (File.Exists(overrideMd))
                r.Notes.Add($"Codex reads {overrideMd} instead of AGENTS.md, so it would never see the note: the note was not written (the skills work without it)");
            else
            {
                note = AddBlock(new ConnectResult { App = r.App, Part = r.Part, DryRun = r.DryRun }, env, "codex:agents-note", agentsMd, noteStart, noteEnd,
                    [.. AgentsNote], _ => null, "");
                r.Changes.AddRange(note.Changes);
                r.Backup = note.Backup;
                if (note.Exit != 0) r.Notes.Add($"the note was not added to AGENTS.md: {note.Message}");
            }
        }
        if (r.DryRun)
            return Done(r, "dry-run", 0, $"would copy {plan.Count} files (skills to {skillsTo}, helpers to {agentsTo}){(note is { Exit: 0 } ? " and add the note to AGENTS.md" : "")}");
        foreach (var (to, bytes) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Util.AtomicFile.WriteAllBytes(to, bytes);
        }
        var skipped = agentsNote && note == null;
        return Done(r, skipped ? "override-present" : "added", skipped || note?.Exit > 0 ? 2 : 0,
            $"copied {plan.Count} files: Concord's skills to {skillsTo}, its helpers to {agentsTo}{(note?.State == "added" ? "; the note added to AGENTS.md" : "")}. Start a new Codex session");
    }

    /// <summary>A Claude Code agent file (front matter name / description / tools / model, then the instructions) as a
    /// Codex agent: name, description, developer_instructions. The tools line names Claude Code's tool ids, which Codex has
    /// no field for: dropped, and the instructions keep "use only Concord's tools".</summary>
    public static string AgentToml(string md)
    {
        var m = Regex.Match(md.Replace("\r\n", "\n"), @"^---\n(?<head>.*?)\n---\n(?<body>.*)$", RegexOptions.Singleline);
        var head = m.Success ? m.Groups["head"].Value : "";
        var body = (m.Success ? m.Groups["body"].Value : md).Trim();
        string? Field(string name) => Regex.Match(head, $@"^{name}:\s*(.*)$", RegexOptions.Multiline) is { Success: true } f ? f.Groups[1].Value.Trim() : null;
        var sb = new StringBuilder();
        sb.Append("# converted by Concord from its Claude Code agent; `concord connect codex --part guide --undo` removes it\n");
        sb.Append($"name = {Basic(Field("name") ?? "concord-agent")}\n");
        sb.Append($"description = {Basic(Field("description") ?? "")}\n");
        sb.Append($"developer_instructions = {Multi(body + "\n\nUse only Concord's tools (the concord MCP server) and houseCARL's read tools.")}\n");
        return sb.ToString();
    }

    // ---------------- lines to copy ----------------

    private static ConnectResult Print(ConnectResult r, string app, AppEnv env, string concordExe)
    {
        var detected = AiApps.Detect(env).First(a => a.Id == app);
        r.File = detected.ConfigFile;
        if (app == "claude-code")
            r.Changes.Add(new("print", "a terminal", $"claude mcp add --scope user concord -- {Quote(concordExe)} mcp"));
        else if (app == "codex")
        {
            r.Changes.Add(new("print", detected.ConfigFile, string.Join("\n", "[mcp_servers.concord]", $"command = {Toml(concordExe)}", "args = [\"mcp\"]",
                "startup_timeout_sec = 30", "tool_timeout_sec = 1260",
                "# writes: concord_scan and concord_look run without asking; Codex asks before each call of the other Concord tools",
                "default_tools_approval_mode = \"writes\"")));
            // a config.toml that does not parse: pasting more lines into it does not help (AI test 21 Dec, finding 10)
            if (File.Exists(detected.ConfigFile) && TomlProblem(detected.ConfigFile) is { } bad)
                r.Notes.Add($"{detected.ConfigFile} does not read as TOML now ({bad}): fix that first, or Codex reads none of its servers");
        }
        else
        {
            var entry = new JsonObject { ["command"] = concordExe, ["args"] = new JsonArray("mcp") };
            if (detected.ConfigKey == "servers") entry["type"] = "stdio";
            var opts = new JsonSerializerOptions { WriteIndented = true };
            var lines = $"\"concord\": {entry.ToJsonString(opts)}";
            var whole = new JsonObject { [detected.ConfigKey] = new JsonObject { ["concord"] = entry.DeepClone() } }.ToJsonString(opts);
            r.Changes.Add(new("print", detected.ConfigFile, lines));
            r.Notes.Add($"paste the lines inside \"{detected.ConfigKey}\": {{ ... }} in {detected.ConfigFile}; if the file has no \"{detected.ConfigKey}\" part yet, the whole file is:\n{whole}");
            r.Notes.Add($"then restart {AiApps.Apps.First(a => a.Id == app).Name}; to undo, delete the lines");
        }
        return Done(r, "printed", 0, $"lines for {AiApps.Apps.First(a => a.Id == app).Name}; nothing was written");
    }

    // ---------------- helpers ----------------

    /// <summary>Why a TOML file does not parse (its first error), or null when it does or cannot be read.</summary>
    private static string? TomlProblem(string file)
    {
        try
        {
            var doc = Tomlyn.Toml.Parse(File.ReadAllText(file), file);
            return doc.HasErrors ? doc.Diagnostics.First(d => d.Kind == Tomlyn.Syntax.DiagnosticMessageKind.Error).ToString() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static ConnectResult Done(ConnectResult r, string state, int exit, string message)
    {
        r.State = state;
        r.Exit = exit;
        r.Message = message;
        return r;
    }

    private static ConnectResult Forget(ConnectResult r, AppEnv env, string key, string state, int exit, string message)
    {
        if (!r.DryRun) SaveRecord(env, key, null);
        return Done(r, state, exit, message);
    }

    internal static JsonNode? LoadRecord(AppEnv env, string key)
    {
        try { return File.Exists(RecordFile(env)) ? JsonNode.Parse(File.ReadAllText(RecordFile(env)))?[key]?.DeepClone() : null; }
        catch (JsonException) { return null; }
    }

    internal static void SaveRecord(AppEnv env, string key, JsonNode? value)
    {
        var file = RecordFile(env);
        JsonObject all;
        try { all = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject() : new JsonObject(); }
        catch (JsonException) { all = new JsonObject(); }
        if (value == null) all.Remove(key);
        else all[key] = value;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Util.AtomicFile.WriteAllText(file, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string Sha(string s) => Sha(Encoding.UTF8.GetBytes(s));
    internal static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static int Lines(List<string> body) => body.Count + 2;

    /// <summary>A TOML string for a path: a literal string (backslashes as they are) unless it holds a quote.</summary>
    public static string Toml(string s) => s.Contains('\'') || s.Contains('\n') ? Basic(s) : $"'{s}'";

    private static string Basic(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "").Replace("\t", "\\t") + "\"";

    private static string Multi(string s) => s.Contains("'''") ? Basic(s) : $"'''\n{s.Replace("\r", "")}'''";

    private static string Quote(string a) => a.Contains(' ') || a.Length == 0 ? $"\"{a}\"" : a;

    /// <summary>How long an app's own command may take (C15: a `claude` that hangs froze setup).</summary>
    public static TimeSpan RunTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>One argument quoted the way a Windows program reads its command line (CommandLineToArgvW / the C runtime).</summary>
    internal static string ArgQuote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny([' ', '\t', '"']) < 0) return a;
        var sb = new StringBuilder("\"");
        for (var i = 0; i < a.Length; i++)
        {
            var slashes = 0;
            while (i < a.Length && a[i] == '\\') { slashes++; i++; }
            if (i == a.Length) { sb.Append('\\', slashes * 2); break; }
            if (a[i] == '"') sb.Append('\\', slashes * 2 + 1).Append('"');
            else sb.Append('\\', slashes).Append(a[i]);
        }
        return sb.Append('"').ToString();
    }

    /// <summary>The program and argument line that run an app's command: an exe as it is; a .cmd / .bat (claude.cmd) through
    /// cmd.exe. cmd /c drops the first and the last quote of its line when there are more than two, so a script path and an
    /// argument that both held a space came out broken (C15): /s and one more pair of quotes around the whole line keep each
    /// argument's own quotes.</summary>
    internal static (string File, string Arguments) CommandLine(string exe, IReadOnlyList<string> args)
    {
        var line = string.Join(" ", args.Select(ArgQuote));
        return Path.GetExtension(exe).ToLowerInvariant() is ".cmd" or ".bat"
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{ArgQuote(exe)}{(line.Length > 0 ? " " + line : "")}\"")
            : (exe, line);
    }

    private static (int, string) RunReal(string exe, IReadOnlyList<string> args)
    {
        var (file, arguments) = CommandLine(exe, args);
        var psi = new ProcessStartInfo(file, arguments)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {exe}");
        Concord.Core.Util.ChildInput.Close(p);
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(RunTimeout))
        {
            try { p.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            p.WaitForExit(5000);
            return (-1, $"it did not end within {RunTimeout.TotalSeconds:0} s and was stopped");
        }
        p.WaitForExit();
        return (p.ExitCode, output.Result + err.Result);
    }

    private static bool SameDir(string a, string b)
    {
        static string Full(string p)
        {
            try { return Path.GetFullPath(p).TrimEnd('\\', '/'); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
        }
        return string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
    }
}
