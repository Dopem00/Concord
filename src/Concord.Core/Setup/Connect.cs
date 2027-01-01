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
    /// <summary>What a player added to the entry that is replaced, by name only (a value may be a key): env X, args, timeout.</summary>
    public List<string>? OwnSettings { get; set; }
    /// <summary>They are in the new entry too.</summary>
    public bool OwnSettingsStay { get; set; }
    /// <summary>Where the entry as it was is kept until they are in the new one (Connect.KeptFile).</summary>
    public string? OwnSettingsFile { get; set; }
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
    /// there later: Concord was stopped in it (review 22 Dec, C). Was: the server it takes out to put its own in; Kept: the
    /// file with that whole entry, when a player added something to it.</summary>
    internal sealed class Pending
    {
        public string What { get; set; } = "";
        public string Again { get; set; } = "";
        public string? Was { get; set; }
        public string? Kept { get; set; }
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
            SaveRecord(env, key, JsonSerializer.SerializeToNode(new Pending { What = what, Again = again, Was = earlier?.Was, Kept = earlier?.Kept, When = DateTime.UtcNow, Pid = Environment.ProcessId }, Util.Json.Options));
    }

    /// <summary>The change is through, or refused with nothing half done; a repeat that failed leaves the note of the first stop.</summary>
    internal static void End(ConnectResult r, AppEnv env)
    {
        if (!r.DryRun && !(r.Resumed && r.State is "failed" or "unavailable" or "toml-error")) SaveRecord(env, PendingKey + r.App + " " + r.Part, null);
    }

    private static void Was(ConnectResult r, AppEnv env, string? command, string? kept)
    {
        var key = PendingKey + r.App + " " + r.Part;
        if (LoadRecord(env, key)?.Deserialize<Pending>(Util.Json.Options) is not { } p) return;
        (p.Was, p.Kept) = (command, kept);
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
            list.Add(($"Concord was stopped on {p.When.ToLocalTime():yyyy-MM-dd HH:mm} while it was {p.What}, so that may be only half done.{(p.Was != null ? $" Before, the server there was: {p.Was}." : "")}{(File.Exists(p.Kept) ? $" That entry, with your own settings in it, is kept in {p.Kept}." : "")}", p.Again));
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
        string? moved = null;    // that entry with this houseCARL in it, when a player added something to it
        string? kept = null;     // the file that entry is kept in until its settings are in the new one
        // stopped after the old entry was out: what the player had added to it is in that file
        var half = r.Resumed && r.Action == "add" && LoadRecord(env, PendingKey + r.App + " " + r.Part)?.Deserialize<Pending>(Util.Json.Options)?.Kept is { } k && File.Exists(k) ? k : null;
        var on = LoadRecord(env, HouseCarlKey)?.Deserialize<HouseCarlRecord>(Util.Json.Options);
        // a player's own settings can hold a key, so no text shows that entry
        string Line(string[] c) => "claude " + string.Join(" ", c.Select(a => a == moved ? $"<the entry as it is, starting {houseCarl}>" : Quote(a)));
        switch (r.Part)
        {
            case "server":
                there = detected.Concord == true;
                cmds = r.Action == "add" ? [["mcp", "add", "--scope", "user", "concord", "--", concordExe, "mcp"]] : [["mcp", "remove", "--scope", "user", "concord"]];
                // a "concord" entry that starts ANOTHER Concord (a dev build, an older folder) is not this one's: never
                // "already done", never removed by undo; named, and replaced only when asked (AI test 21 Dec, finding 1)
                if (there && detected.ConcordAt is { } line && !AiApps.Starts(line, concordExe))
                {
                    var at = AiApps.Shown(line);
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
                    Moved(r, detected.ConfigFile, "concord", [], concordExe);
                }
                else if (half != null && !there) Moved(r, half, "concord", [], concordExe);
                break;
            case "housecarl":
                there = detected.HouseCarl == true;
                // a "housecarl" entry Concord did not add (the user's own, by hand or `claude mcp add`) is theirs: never
                // "added", never removed by undo (AI re-test 21 Dec, B2); Concord's own is the one its record names
                if (there && !detected.HouseCarlByConcord)
                {
                    r.File = detected.ConfigFile;
                    var hcAt = detected.HouseCarlAt is { } c ? $" ({AiApps.Shown(c)})" : "";
                    return r.Action == "undo"
                        ? Done(r, "exists-outside", 2, $"Claude Code's \"housecarl\" server{hcAt} was not added by Concord: left as it is. Remove it yourself (claude mcp remove --scope user housecarl) if you do not want it")
                        : Done(r, "exists-outside", 2, $"Claude Code has its own \"housecarl\" server already{hcAt}, not added by Concord: left as it is; nothing to do");
                }
                if (r.Action == "add" && houseCarl == null) return Done(r, "unavailable", 2, "houseCARL is not installed: get it first (Nexus 181738), then add it to Claude Code");
                cmds = r.Action == "add" ? [["mcp", "add", "--scope", "user", "housecarl", "--", houseCarl!]] : [["mcp", "remove", "--scope", "user", "housecarl"]];
                // Concord's own entry for a houseCARL in another place (an old Concord folder with its tools\), as in TomlBlock
                List<string> from = [.. new[] { on?.Command, on?.Was }.OfType<string>()];
                if (half != null && !there)
                {
                    moved = Moved(r, half, "housecarl", from, houseCarl!);
                    if (claude == null) r.OwnSettingsStay = false;
                    else if (moved != null) cmds[0] = ["mcp", "add-json", "--scope", "user", "housecarl", moved];
                }
                else if (r.Action == "add" && there && detected.HouseCarlAt is { } oldHc && !AiApps.Starts(oldHc, houseCarl!))
                {
                    cmds = [["mcp", "remove", "--scope", "user", "housecarl"], .. cmds];
                    there = false;
                    before = AiApps.Shown(oldHc);
                    r.Notes.Add($"Claude Code starts houseCARL from {before}, not {houseCarl}: it is added again from here");
                    moved = Moved(r, detected.ConfigFile, "housecarl", from, houseCarl!);
                    if (claude == null) r.OwnSettingsStay = false;   // the lines shown are run by hand: no values in them
                    else if (moved != null) cmds[1] = ["mcp", "add-json", "--scope", "user", "housecarl", moved];
                }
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
                if (!there && AiApps.PluginMarketplaceDir(env) is { } market && SameDir(market, pluginDir))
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
        var server = r.Part == "housecarl" ? "housecarl" : "concord";
        var what = r.Part == "plugin" ? "Concord's plugin" : r.Part == "housecarl" ? "houseCARL" : "Concord";
        if (r.Action == "add" && there)
        {
            // stopped after the new entry was in
            if (half != null && Moved(new(), half, server, [.. new[] { on?.Command, on?.Was }.OfType<string>()], houseCarl ?? "") is { } asked && Lost(asked, EntryOf(detected.ConfigFile, server)).Count == 0)
            {
                if (!r.DryRun) File.Delete(half);
            }
            else if (half != null) r.Notes.Add(Stays(half));
            return Done(r, "already", 0, $"{what} is in Claude Code already; nothing to do");
        }
        if (r.Action == "undo" && !there)
        {
            if (r.Part == "housecarl" && !r.DryRun && LoadRecord(env, HouseCarlKey) != null) SaveRecord(env, HouseCarlKey, null);
            return Done(r, "not-added", 0, $"{what} is not in Claude Code; nothing to undo");
        }
        foreach (var c in cmds) r.Changes.Add(new("run", "claude", Line(c)));
        if (r.OwnSettings != null && claude != null) r.OwnSettingsFile = kept = half ?? KeptFile(env, server);
        // said before the change; a run says it as it went
        if (r.OwnSettings is { } own && (r.DryRun || claude == null))
            r.Notes.Add(r.OwnSettingsStay ? $"your own settings in that entry go along: {string.Join(", ", own)}"
                : $"your own settings in that entry are not taken along: {string.Join(", ", own)}. " + (kept == null ? "Write them down first and add them again afterwards"
                    : $"Concord keeps the old entry in {kept}, so you can add them again"));
        r.Notes.Add("Claude Code's own command changes its settings; Concord does not edit .claude.json");
        // the dry run says it too: the window's Add button runs exactly what the dry run promised, and with no `claude` the
        // run ended "unavailable" (exit 2) while the window said Done (rctest1221)
        if (claude == null) return Done(r, "unavailable", 2, "Claude Code's `claude` command is not on PATH: open a new terminal after installing Claude Code, or run the lines shown yourself");
        if (r.DryRun) return Done(r, "dry-run", 0, $"would run {cmds.Count} Claude Code command{(cmds.Count == 1 ? "" : "s")}");
        // on record before the command, so an entry it leaves is known as Concord's
        var earlier = r.Part == "housecarl" ? LoadRecord(env, HouseCarlKey) : null;
        if (r.Part == "housecarl" && r.Action == "add")
            SaveRecord(env, HouseCarlKey, JsonSerializer.SerializeToNode(new HouseCarlRecord { Command = houseCarl!, Was = OldHouseCarl(on, detected.HouseCarlAt) ?? on?.Was, Added = DateTime.Now }, Util.Json.Options));
        var entry = before != null ? Entry(detected.ConfigFile, server) : null;
        if (before != null)
        {
            Was(r, env, before, kept);   // names the file first: a stop between the two leaves no copy nobody knows of
            if (kept != null)
                Util.AtomicFile.WriteAllText(kept, new JsonObject { ["mcpServers"] = new JsonObject { [server] = JsonNode.Parse(entry!) } }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        var (marketAdded, taken) = (false, false);
        foreach (var c in cmds)
        {
            var (code, output) = RunProgram(claude, c);
            if (code != 0)
            {
                var failed = $"`{Line(c)}` failed (exit {code}): {output.Trim()}";
                // the plugin is two commands: a marketplace added here without its plugin is taken out again (C28)
                if (marketAdded)
                {
                    var (undoCode, undoOut) = RunProgram(claude, ["plugin", "marketplace", "remove", "concord"]);
                    failed += undoCode == 0 ? "; the marketplace added just before was removed again, so no half-added plugin is left"
                        : $"; the marketplace added just before is still there (removing it failed: {undoOut.Trim()}): `claude plugin marketplace remove concord` takes it out";
                }
                if (r.Part == "housecarl" && r.Action == "add") SaveRecord(env, HouseCarlKey, earlier);
                // --replace took the other Concord's entry out and could not put this one in: that one comes back
                var back = taken && entry != null && RunProgram(claude, ["mcp", "add-json", "--scope", "user", server, entry]).Code == 0;
                if (taken) failed += back ? "; the entry that was there before is back" : $"; the entry that was there before is gone, it started: {before}";
                if (kept != null && before != null && (!taken || back && Lost(entry!, EntryOf(detected.ConfigFile, server)).Count == 0)) File.Delete(kept);
                else if (kept != null) r.Notes.Add(Stays(kept));
                // Claude Code's own error can repeat the entry with its values
                return Done(r, "failed", 1, Extract.Secrets.Hide(failed));
            }
            if (c is ["plugin", "marketplace", "add", ..]) marketAdded = true;
            if (before != null && c is ["mcp", "remove", ..]) taken = true;
        }
        if (r.Part == "housecarl" && r.Action == "undo") SaveRecord(env, HouseCarlKey, null);
        if (r.OwnSettings is { } mine)
        {
            r.OwnSettingsStay = moved != null;
            var left = moved != null ? Lost(moved, EntryOf(detected.ConfigFile, server)) : mine;
            var along = mine.Except(left).ToList();
            if (along.Count > 0) r.Notes.Add($"your own settings in that entry went along: {string.Join(", ", along)}");
            if (left.Count == 0) File.Delete(kept!);
            else r.Notes.Add($"{(moved != null ? "Claude Code did not take these settings" : "your own settings in that entry are not in the new one")}: {string.Join(", ", left)}. {Stays(kept!)}");
        }
        if (r.Part == "housecarl" && r.Action == "add") SaveRecord(env, HouseCarlKey, JsonSerializer.SerializeToNode(new HouseCarlRecord { Command = houseCarl!, Added = DateTime.Now }, Util.Json.Options));
        return Done(r, r.Action == "add" ? "added" : "removed", 0,
            r.Action == "add" ? $"{what} added to Claude Code: start a new session (or /mcp) to see it" : $"{what} removed from Claude Code");
    }

    /// <summary>A server's whole entry in Claude Code's file, as one line for `claude mcp add-json`.</summary>
    private static string? Entry(string? file, string server) => EntryOf(file, server) is { } e ? OneLine(e) : null;

    private static JsonObject? EntryOf(string? file, string server)
    {
        try { return file == null ? null : JsonNode.Parse(File.ReadAllText(file))?["mcpServers"]?[server] as JsonObject; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>The settings of an entry that are not in the one Claude Code has now.</summary>
    private static List<string> Lost(string asked, JsonObject? now)
    {
        List<string> lost = [];
        foreach (var (key, value) in JsonNode.Parse(asked)!.AsObject())
            if (key == "env" && value is JsonObject vars) lost.AddRange(vars.Where(v => !JsonNode.DeepEquals(v.Value, now?["env"]?[v.Key])).Select(v => "env " + v.Key));
            else if (!JsonNode.DeepEquals(value, now?[key])) lost.Add(key);
        return lost;
    }

    /// <summary>In Concord's own folder: the entry that is taken out, until the player's settings are in the new one.</summary>
    private static string KeptFile(AppEnv env, string server)
    {
        string Name(string n) => Path.Combine(Path.GetDirectoryName(RecordFile(env))!, $"claude-code-{server}-before{n}.json");
        var file = Name("");
        for (var n = 2; File.Exists(file); n++) file = Name($"-{n}");
        return file;
    }

    private static string Stays(string kept) => $"The old entry is kept in {kept}. A setting in it can be a key: delete that file when you no longer need it";

    /// <summary>claude.cmd runs through cmd.exe, which gives these signs a meaning of their own: as JSON escapes they have none.</summary>
    private static string OneLine(JsonObject e) =>
        e.ToJsonString().Replace("%", "\\u0025").Replace("^", "\\u005E").Replace("|", "\\u007C").Replace("!", "\\u0021");

    /// <summary>The entry with another program in the place of from, when a player added something to it (named in
    /// r.OwnSettings); null when there is nothing of theirs in it, or no word of it is that program alone.</summary>
    private static string? Moved(ConnectResult r, string? file, string server, List<string> from, string to)
    {
        if (EntryOf(file, server) is not { } e) return null;
        bool Is(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && from.Any(f => SameDir(s.Trim('"'), f));
        List<string> own = [];
        foreach (var (key, value) in e)
            if (key == "env" && value is JsonObject vars) own.AddRange(vars.Select(v => "env " + v.Key));
            // "mcp" is the one argument `connect` itself gives the concord server
            else if (key == "args" && value is JsonArray words) { if (words.Any(w => server != "concord" || w?.ToString() != "mcp")) own.Add(key); }
            else if (key is not ("type" or "command")) own.Add(key);
        if (own.Count == 0) return null;
        r.OwnSettings = own;
        // Claude Code refuses an entry with one of these that is no text, a wait that is no number and an alwaysLoad that is no yes or no
        bool Text(JsonNode? n) => n?.GetValueKind() == JsonValueKind.String;
        if (e["env"] is JsonObject env && !env.All(v => Text(v.Value)) || e["args"] is JsonArray all && !all.All(Text)
            || e["timeout"] is { } wait && wait.GetValueKind() != JsonValueKind.Number || e["alwaysLoad"] is { } always && always.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) return null;
        var at = e["args"] is JsonArray args ? args.ToList().FindIndex(Is) : -1;
        if (Is(e["command"])) e["command"] = to;
        else if (at >= 0) e["args"]![at] = to;
        else return null;
        r.OwnSettingsStay = true;
        return OneLine(e);
    }

    private const string HouseCarlKey = "claude-code housecarl";

    /// <summary>The houseCARL entry this Concord added to Claude Code (connect.json "claude-code housecarl").</summary>
    private sealed class HouseCarlRecord
    {
        public string Command { get; set; } = "";
        /// <summary>The one the entry started before, until the change to Command is through.</summary>
        public string? Was { get; set; }
        public DateTime Added { get; set; }
    }

    private static string? OldHouseCarl(HouseCarlRecord? on, string? commandLine) =>
        commandLine == null ? null : new[] { on?.Command, on?.Was }.FirstOrDefault(c => c is { Length: > 0 } && AiApps.Starts(commandLine, c));

    /// <summary>Did Concord add Claude Code's "housecarl" entry: its record names the program that entry starts.</summary>
    public static bool AddedHouseCarl(AppEnv env, string commandLine) =>
        OldHouseCarl(LoadRecord(env, HouseCarlKey)?.Deserialize<HouseCarlRecord>(Util.Json.Options), commandLine) != null;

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
                at = AiApps.Shown(at);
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
            // what somebody added can be a key and is not shown
            r.Changes.Add(new("print", file, Extract.Secrets.Hide(block, Extract.ConfigExtractor.SecretsIn(".toml", block))));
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
        public List<string[]> Files { get; set; } = [];  // [path, sha256]; while a newer version is copied over it also the sha256 before
        public List<string> Dirs { get; set; } = [];
        /// <summary>What the copy left out because the user had deleted it: after a stop, a missing file that is not named here was never written.</summary>
        public List<string>? Out { get; set; }
    }

    /// <summary>The files Concord's skills and helpers become in Codex, with their content there.</summary>
    private static List<(string To, Func<byte[]> Content)> GuideFiles(AppEnv env, string pluginDir)
    {
        var plan = new List<(string, Func<byte[]>)>();
        var skillsFrom = Path.Combine(pluginDir, "skills");
        if (Directory.Exists(skillsFrom))
            foreach (var dir in Directory.GetDirectories(skillsFrom).Where(d => File.Exists(Path.Combine(d, "SKILL.md"))).Order(StringComparer.OrdinalIgnoreCase))
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
                    plan.Add((Path.Combine(SkillsTo(env), Path.GetRelativePath(skillsFrom, f)), Path.GetFileName(f).Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)
                        ? () => Encoding.UTF8.GetBytes(File.ReadAllText(f).TrimEnd() + CodexSkillNote)
                        : () => File.ReadAllBytes(f)));
        var agentsFrom = Path.Combine(pluginDir, "agents");
        if (Directory.Exists(agentsFrom))
            foreach (var md in Directory.GetFiles(agentsFrom, "*.md").Order(StringComparer.OrdinalIgnoreCase))
                plan.Add((Path.Combine(AgentsTo(env), Path.GetFileNameWithoutExtension(md) + ".toml"), () => Encoding.UTF8.GetBytes(AgentToml(File.ReadAllText(md)))));
        return plan;
    }

    private static string SkillsTo(AppEnv env) => Path.Combine(env.Home, ".agents", "skills");
    private static string AgentsTo(AppEnv env) => Path.Combine(env.CodexHome, "agents");
    private static string GuideNote(AppEnv env, string to) => to.StartsWith(AgentsTo(env), StringComparison.OrdinalIgnoreCase) ? "a Concord helper as a Codex agent" : "a Concord skill";

    /// <summary>What another version's copy in Codex lacks: the files to write (new, or Concord's as it copied them) and those
    /// this version does not have any more. Files the user changed or deleted, and skills and agents of their own, are in neither.</summary>
    /// <param name="stopped">Concord was stopped in a copy: a file of its record that is not there was never written, but for those in rec.Out</param>
    private static (List<(string To, byte[] Bytes)> Write, List<string> Drop, List<string> Edited, List<string> Out) GuideChanges(AppEnv env, string pluginDir, GuideRecord rec, bool stopped = false)
    {
        var known = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in rec.Files) known[f[0]] = f[1..];
        var plan = GuideFiles(env, pluginDir);
        // the skill's folder: one that is there without a file of Concord's is the user's
        string Skill(string to) => Path.Combine(SkillsTo(env), Path.GetRelativePath(SkillsTo(env), to).Split('\\', '/')[0]);
        var theirs = plan.Where(p => !p.To.StartsWith(AgentsTo(env), StringComparison.OrdinalIgnoreCase)).Select(p => Skill(p.To)).Distinct()
            .Where(d => Directory.Exists(d) && !known.Keys.Any(k => Skill(k).Equals(d, StringComparison.OrdinalIgnoreCase))).ToHashSet();
        // a skill the user took out: its SKILL.md was copied and is gone
        bool Gone(string to) => Path.Combine(Skill(to), "SKILL.md") is var s && known.ContainsKey(s) && !File.Exists(s);
        var write = new List<(string, byte[])>();
        var edited = new List<string>();
        var left = new List<string>();
        foreach (var (to, content) in plan)
        {
            if (!to.StartsWith(AgentsTo(env), StringComparison.OrdinalIgnoreCase) && theirs.Contains(Skill(to))) continue;
            var bytes = content();
            var now = File.Exists(to) ? Sha(File.ReadAllBytes(to)) : null;
            if (now == Sha(bytes)) continue;
            if (now == null && (stopped ? rec.Out?.Contains(to, StringComparer.OrdinalIgnoreCase) == true
                    : known.ContainsKey(to) || !to.StartsWith(AgentsTo(env), StringComparison.OrdinalIgnoreCase) && Gone(to))) { left.Add(to); continue; }
            if (now != null && known.GetValueOrDefault(to)?.Contains(now) != true) { edited.Add(to); continue; }
            write.Add((to, bytes));
        }
        var planned = plan.Select(p => p.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var drop = new List<string>();
        foreach (var (file, shas) in known.Where(k => !planned.Contains(k.Key) && File.Exists(k.Key)))
            (shas.Contains(Sha(File.ReadAllBytes(file))) ? drop : edited).Add(file);
        return (write, drop, edited, left);
    }

    /// <summary>Codex has skills or helpers that another version of Concord copied, and this one's texts differ.</summary>
    public static bool CodexGuideOld(AppEnv env, string pluginDir)
    {
        try
        {
            return Directory.Exists(Path.Combine(pluginDir, "skills")) && LoadRecord(env, "codex:guide")?.Deserialize<GuideRecord>(Util.Json.Options) is { } rec &&
                   GuideChanges(env, pluginDir, rec) is var c && c.Write.Count + c.Drop.Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    private static ConnectResult UpdateGuide(ConnectResult r, AppEnv env, string pluginDir, GuideRecord rec, bool agentsNote)
    {
        var (write, drop, edited, left) = GuideChanges(env, pluginDir, rec, r.Resumed);
        var deleted = left.Count(l => rec.Files.Any(f => f[0].Equals(l, StringComparison.OrdinalIgnoreCase)));
        r.Notes.AddRange(edited.Select(e => $"not Concord's text any more, left as it is: {e}"));
        if (deleted > 0) r.Notes.Add($"{Files(deleted)} you deleted stay{(deleted == 1 ? "s" : "")} out. To get all of them back: undo, then add again");
        var (note, skipped) = agentsNote ? AddAgentsNote(r, env) : (null, false);
        var wouldNote = note is { Exit: 0, State: "added" or "dry-run" };
        var (state, exit) = (skipped ? "override-present" : "added", skipped || note?.Exit > 0 ? 2 : 0);
        if (write.Count + drop.Count == 0 && !wouldNote)
            return Done(r, exit == 0 ? "already" : state, exit, "Concord's skills are in Codex already; nothing to do");
        foreach (var (to, _) in write) r.Changes.Add(new("copy", to, GuideNote(env, to)));
        foreach (var file in drop) r.Changes.Add(new("delete", file, "copied by Concord, not part of this version"));
        var onlyNote = write.Count + drop.Count == 0;
        if (r.DryRun)
            return Done(r, "dry-run", 0, onlyNote ? "would add the note to AGENTS.md" : $"another version of Concord copied these skills: would copy {Files(write.Count)}{(drop.Count > 0 ? $" and take out {Files(drop.Count)}" : "")}{(wouldNote ? " and add the note to AGENTS.md" : "")}");
        // on record before anything is written, with what was there: a stop leaves no file that looks changed by the user
        var before = rec.Files.ToDictionary(f => f[0], f => f[1..], StringComparer.OrdinalIgnoreCase);
        foreach (var (to, bytes) in write)
        {
            before[to] = [Sha(bytes), .. before.GetValueOrDefault(to) ?? []];
            for (var d = Path.GetDirectoryName(to); d != null && !Directory.Exists(d) && !rec.Dirs.Contains(d); d = Path.GetDirectoryName(d)) rec.Dirs.Add(d);
        }
        void Save()
        {
            rec.Out = left;
            rec.Files = [.. before.Select(f => (string[])[f.Key, .. f.Value])];
            SaveRecord(env, "codex:guide", JsonSerializer.SerializeToNode(rec, Util.Json.Options));
        }
        Save();
        foreach (var (to, bytes) in write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Util.AtomicFile.WriteAllBytes(to, bytes);
            before[to] = [Sha(bytes)];
        }
        foreach (var file in drop)
        {
            File.Delete(file);
            before.Remove(file);
            if (Path.GetDirectoryName(file) is { } d && rec.Dirs.Contains(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        }
        Save();
        return Done(r, state, exit, onlyNote ? "the note was added to AGENTS.md. Start a new Codex session" : $"copied {Files(write.Count)} of this version{(drop.Count > 0 ? $" and took out {Files(drop.Count)}" : "")}{(wouldNote ? "; the note added to AGENTS.md" : "")}. Start a new Codex session");
    }

    private static string Files(int n) => $"{n} file{(n == 1 ? "" : "s")}";

    private const string NoteStart = "<!-- >>> concord -->", NoteEnd = "<!-- <<< concord -->";

    /// <summary>Concord's note in Codex's AGENTS.md; skipped when Codex would never read it there. Null when it is there already.</summary>
    private static (ConnectResult? Note, bool Skipped) AddAgentsNote(ConnectResult r, AppEnv env)
    {
        var agentsMd = Path.Combine(env.CodexHome, "AGENTS.md");
        var overrideMd = Path.Combine(env.CodexHome, "AGENTS.override.md");
        if (File.Exists(overrideMd))
        {
            r.Notes.Add($"Codex reads {overrideMd} instead of AGENTS.md, so it would never see the note: the note was not written (the skills work without it)");
            return (null, true);
        }
        if (LoadRecord(env, "codex:agents-note") != null && File.Exists(agentsMd) && NotUtf8(agentsMd) == null &&
            Markers(ReadText(agentsMd).Text, NoteStart, NoteEnd) is [{ End: >= 0 }]) return (null, false);
        var note = AddBlock(new ConnectResult { App = r.App, Part = r.Part, DryRun = r.DryRun }, env, "codex:agents-note", agentsMd, NoteStart, NoteEnd,
            [.. AgentsNote], _ => null, "");
        r.Changes.AddRange(note.Changes);
        r.Backup = note.Backup;
        if (note.Exit != 0) r.Notes.Add($"the note was not added to AGENTS.md: {note.Message}");
        return (note, false);
    }

    private static ConnectResult CodexGuide(ConnectResult r, AppEnv env, string pluginDir, bool agentsNote)
    {
        var (skillsTo, agentsTo) = (SkillsTo(env), AgentsTo(env));
        var agentsMd = Path.Combine(env.CodexHome, "AGENTS.md");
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
                if (!f[1..].Contains(Sha(File.ReadAllBytes(f[0])))) { changed.Add(f[0]); continue; }
                r.Changes.Add(new("delete", f[0], "copied by Concord"));
                if (!r.DryRun) File.Delete(f[0]);
            }
            foreach (var d in (rec?.Dirs ?? []).OrderByDescending(d => d.Length))
                if (!r.DryRun && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            r.Notes.AddRange(changed.Select(c => $"changed since Concord copied it, left in place: {c}"));
            var noteDone = File.Exists(agentsMd) && (NotUtf8(agentsMd) != null ? LoadRecord(env, "codex:agents-note") != null
                    : Markers(ReadText(agentsMd).Text, NoteStart, NoteEnd).Count > 0)
                ? RemoveBlock(new ConnectResult { App = r.App, Part = r.Part, Action = "undo", DryRun = r.DryRun }, env, "codex:agents-note", agentsMd, NoteStart, NoteEnd, null)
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
        // a copy that was stopped half way is finished the same way: its record names every file it was to write
        if (LoadRecord(env, key)?.Deserialize<GuideRecord>(Util.Json.Options) is { } copied) return UpdateGuide(r, env, pluginDir, copied, agentsNote);
        var plan = new List<(string To, Func<byte[]> Content)>();
        foreach (var part in GuideFiles(env, pluginDir).GroupBy(p => p.To.StartsWith(agentsTo, StringComparison.OrdinalIgnoreCase) ? p.To
                     : Path.Combine(skillsTo, Path.GetRelativePath(skillsTo, p.To).Split('\\', '/')[0])))
        {
            if (File.Exists(part.Key) || Directory.Exists(part.Key)) { r.Notes.Add($"{part.Key} is there already (not Concord's copy): left as it is"); continue; }
            plan.AddRange(part);
        }
        foreach (var (to, _) in plan) r.Changes.Add(new("copy", to, GuideNote(env, to)));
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
        var (note, skipped) = agentsNote ? AddAgentsNote(r, env) : (null, false);
        if (r.DryRun)
            return Done(r, "dry-run", 0, $"would copy {plan.Count} files (skills to {skillsTo}, helpers to {agentsTo}){(note is { Exit: 0 } ? " and add the note to AGENTS.md" : "")}");
        foreach (var (to, bytes) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Util.AtomicFile.WriteAllBytes(to, bytes);
        }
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
