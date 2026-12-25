using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Setup;

/// <summary>The user folders and variables the AI-app detection reads: the real ones (Current), or a test's.</summary>
public sealed record AppEnv(string Home, string AppData, string LocalAppData, Func<string, string?> Var)
{
    public static AppEnv Current() => new(
        HouseCarl.HouseCarlClient.Home(),
        Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } ad ? ad : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Util.UserFolders.LocalAppData(),
        Environment.GetEnvironmentVariable);

    /// <summary>A program on PATH (name.exe, .cmd, .bat), or null.</summary>
    public string? OnPath(string name) =>
        (Var("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .SelectMany(d => new[] { ".exe", ".cmd", ".bat" }.Select(x => System.IO.Path.Combine(d, name + x)))
        .FirstOrDefault(File.Exists);

    /// <summary>A variable that is set and not empty, else null.</summary>
    public string? Set(string name) => Var(name) is { Length: > 0 } v ? v : null;

    /// <summary>Claude Code's folder: CLAUDE_CONFIG_DIR when set, else home\.claude.</summary>
    public string ClaudeDir => Set("CLAUDE_CONFIG_DIR") ?? System.IO.Path.Combine(Home, ".claude");

    /// <summary>Claude Code's .claude.json: in CLAUDE_CONFIG_DIR when set, else in the home folder.</summary>
    public string ClaudeJson => System.IO.Path.Combine(Set("CLAUDE_CONFIG_DIR") ?? Home, ".claude.json");

    /// <summary>Codex's folder: CODEX_HOME, else home\.codex.</summary>
    public string CodexHome => Set("CODEX_HOME") ?? System.IO.Path.Combine(Home, ".codex");
}

/// <summary>One AI app on this PC (M22 ai_apps[]). Found: a place below exists (a hint, not proof the app is installed);
/// FoundBy / LookedIn: the places, as paths. Concord / HouseCarl: the app's settings already have a server of that name
/// (null: the app has no settings file Concord reads). ConfigFile: where its MCP servers are kept (the newest place
/// found, else the newest place), ConfigKey: the key holding them there. OneClick: `concord connect` writes it (Claude Code,
/// Codex); the others get lines to copy. Plugin (Claude Code): Concord's plugin installed; Guide (Codex): Concord's skills
/// copied.</summary>
public sealed record AiApp(string Id, string Name, bool Found, List<string> FoundBy, List<string> LookedIn, bool? Concord, bool? HouseCarl,
    bool OneClick, string ConfigFile, string ConfigKey, bool? Plugin = null, bool? Guide = null)
{
    /// <summary>What the app's "concord" server starts (its command and args, as one line); null when there is none or
    /// the file does not say (a TOML file is read for names only). Whether it is THIS Concord: <see cref="AiApps.Starts"/>.</summary>
    public string? ConcordAt { get; init; }

    /// <summary>What the app's "housecarl" server starts, as <see cref="ConcordAt"/>; HouseCarlByConcord: this PC's Concord
    /// added that entry (its record in connect.json names the same command). A user's own houseCARL entry is false: never
    /// called added by Concord, never removed by Remove (AI re-test 21 Dec, B2).</summary>
    public string? HouseCarlAt { get; init; }
    public bool HouseCarlByConcord { get; init; }

    /// <summary>Claude Code: the folder Concord's plugin was added from (<see cref="AiApps.PluginMarketplaceDir"/>).</summary>
    public string? PluginFrom { get; init; }
}

/// <summary>M22 detection, read only: one table of places per app (DESIGN 11.2, newest place first). Nothing is started;
/// each place is a File.Exists or a read of that one settings file.</summary>
public static class AiApps
{
    /// <summary>Kind: "program" (on PATH), "config" (an MCP settings file; Key = its servers key, "toml" for Codex),
    /// "hint" (a file or folder that only says the app is there).</summary>
    public sealed record Place(string App, string Kind, Func<AppEnv, string?> Path, string Key = "");

    public static readonly (string Id, string Name, bool OneClick)[] Apps =
    [
        ("claude-code", "Claude Code", true),
        ("codex", "Codex", true),
        ("claude-desktop", "Claude desktop app", false),
        ("cursor", "Cursor", false),
        ("vscode", "VS Code", false),
        ("windsurf", "Windsurf / Devin Desktop", false),
    ];

    /// <summary>Every place, newest first per app (the one table: a new app version that moves its file is one line here).</summary>
    public static readonly Place[] Places =
    [
        new("claude-code", "program", e => e.OnPath("claude")),
        new("claude-code", "config", e => e.ClaudeJson, "mcpServers"),
        new("codex", "program", e => e.OnPath("codex")),
        new("codex", "config", e => System.IO.Path.Combine(e.CodexHome, "config.toml"), "toml"),
        new("codex", "hint", e => FirstDir(System.IO.Path.Combine(e.LocalAppData, "Packages"), "OpenAI.ChatGPT*")),
        new("codex", "hint", e => System.IO.Path.Combine(e.LocalAppData, "Programs", "ChatGPT", "ChatGPT.exe")),
        new("claude-desktop", "config", e => System.IO.Path.Combine(e.AppData, "Claude", "claude_desktop_config.json"), "mcpServers"),
        new("claude-desktop", "config", e => System.IO.Path.Combine(e.LocalAppData, "Packages", "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming", "Claude", "claude_desktop_config.json"), "mcpServers"),
        new("cursor", "config", e => System.IO.Path.Combine(e.Home, ".cursor", "mcp.json"), "mcpServers"),
        new("vscode", "config", e => System.IO.Path.Combine(e.Set("COPILOT_HOME") ?? System.IO.Path.Combine(e.Home, ".copilot"), "mcp-config.json"), "mcpServers"),
        new("vscode", "config", e => System.IO.Path.Combine(e.AppData, "Code", "User", "mcp.json"), "servers"),
        new("windsurf", "config", e => System.IO.Path.Combine(e.AppData, "devin", "mcp_config.json"), "mcpServers"),
        new("windsurf", "config", e => System.IO.Path.Combine(e.Home, ".codeium", "windsurf", "mcp_config.json"), "mcpServers"),
    ];

    public static List<AiApp> Detect(AppEnv? env = null)
    {
        env ??= AppEnv.Current();
        var apps = new List<AiApp>();
        foreach (var (id, name, oneClick) in Apps)
        {
            var places = Places.Where(p => p.App == id).ToList();
            var foundBy = new List<string>();
            var lookedIn = new List<string>();
            foreach (var p in places)
            {
                var path = p.Path(env);
                if (p.Kind == "program")
                {
                    lookedIn.Add($"PATH ({(id == "claude-code" ? "claude" : id)})");
                    if (path != null) foundBy.Add(path);
                }
                else if (path != null)
                {
                    lookedIn.Add(path);
                    if (File.Exists(path) || Directory.Exists(path)) foundBy.Add(path);
                }
            }
            var configs = places.Where(p => p.Kind == "config").Select(p => (Path: p.Path(env)!, p.Key)).ToList();
            var config = configs.FirstOrDefault(c => File.Exists(c.Path));
            if (config.Path == null) config = configs[0];
            var servers = File.Exists(config.Path) ? Servers(config.Path, config.Key) : null;
            bool? plugin = id == "claude-code" ? PluginInstalled(env) : null;
            bool? guide = id == "codex" ? GuideInstalled(env) : null;
            apps.Add(new AiApp(id, name, foundBy.Count > 0, foundBy, lookedIn,
                servers?.Contains("concord", StringComparer.OrdinalIgnoreCase), servers?.Contains("housecarl", StringComparer.OrdinalIgnoreCase),
                oneClick, config.Path, config.Key == "toml" ? "mcp_servers" : config.Key, plugin, guide)
            {
                // Codex's TOML too (C28): a block that starts a Concord in an old folder is noticed, not called "added"
                ConcordAt = File.Exists(config.Path) ? ServerCommand(config.Path, config.Key, "concord") : null,
                HouseCarlAt = File.Exists(config.Path) ? ServerCommand(config.Path, config.Key, "housecarl") : null,
                PluginFrom = plugin == true ? PluginMarketplaceDir(env) : null,
            });
            // ours: Claude Code by connect.json's record of the command, Codex by Concord's marker block in config.toml
            if (id == "claude-code" && apps[^1].HouseCarlAt is { } hcAt)
                apps[^1] = apps[^1] with { HouseCarlByConcord = Connect.AddedHouseCarl(env, hcAt) };
            else if (id == "codex" && apps[^1].HouseCarl == true)
                apps[^1] = apps[^1] with { HouseCarlByConcord = HasLine(config.Path, "# >>> concord housecarl") };
        }
        return apps;
    }

    /// <summary>The server names in an MCP settings file (JSON with comments and trailing commas allowed: VS Code's is
    /// JSONC; Codex's TOML [mcp_servers.*]); null when the file cannot be read, empty when it has none.</summary>
    public static List<string>? Servers(string file, string key)
    {
        try
        {
            if (key == "toml")
                return Tomlyn.Toml.ToModel(File.ReadAllText(file)) is { } model && model.TryGetValue("mcp_servers", out var s) && s is Tomlyn.Model.TomlTable t
                    ? t.Keys.ToList() : [];
            var root = JsonNode.Parse(File.ReadAllText(file), null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return root?[key] is JsonObject o ? o.Select(kv => kv.Key).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or Tomlyn.TomlException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The command line one server of a JSON MCP settings file starts ("C:\Tools\concord.exe mcp"); null when the
    /// server, its command or the file is not there.</summary>
    public static string? ServerCommand(string file, string key, string server)
    {
        try
        {
            if (key == "toml")
            {
                if (Tomlyn.Toml.ToModel(File.ReadAllText(file)) is not { } model || !model.TryGetValue("mcp_servers", out var s) || s is not Tomlyn.Model.TomlTable t)
                    return null;
                var row = t.FirstOrDefault(kv => kv.Key.Equals(server, StringComparison.OrdinalIgnoreCase)).Value as Tomlyn.Model.TomlTable;
                if (row == null || !row.TryGetValue("command", out var cmd) || cmd is not string prog) return null;
                var words = row.TryGetValue("args", out var argv) && argv is Tomlyn.Model.TomlArray arr ? arr.OfType<string>() : [];
                return string.Join(" ", words.Prepend(prog));
            }
            var root = JsonNode.Parse(File.ReadAllText(file), null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (root?[key] is not JsonObject servers) return null;
            var entry = servers.FirstOrDefault(kv => kv.Key.Equals(server, StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
            if (entry?["command"] is not JsonValue c || !c.TryGetValue<string>(out var command)) return null;
            var args = entry["args"] is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>() : [];
            return string.Join(" ", args.Prepend(command));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or Tomlyn.TomlException or InvalidOperationException) { return null; }
    }

    /// <summary>The program of a server's command line, for a text: what stands behind it can be a key.</summary>
    public static string Shown(string commandLine) =>
        System.Text.RegularExpressions.Regex.Match(commandLine, @"^""?(?:cmd(?:\.exe)?""? /[ck] ""?)?[A-Za-z]:[\\/][^:""]*?\.(?:exe|cmd|bat|com)(?=""|\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Value.Trim('"') : commandLine.Split(' ')[0];

    /// <summary>Does a server's command line (<see cref="AiApp.ConcordAt"/>) start this concord.exe: the command itself, or
    /// one of its words that ends in .exe (a "cmd /c ..." wrapper), as the same full path.</summary>
    public static bool Starts(string commandLine, string concordExe) =>
        StartsExe(commandLine, concordExe) || Starter(concordExe) is { } starter && StartsExe(commandLine, starter);

    /// <summary>The concord.exe above app\ that starts this one (entries made with 0.2.1 or typed by hand name it). Only of the
    /// same version: an old one beside a new app\ was left by an unzip that skipped a file in use, and is another Concord.</summary>
    private static string? Starter(string concordExe)
    {
        if (System.IO.Path.GetDirectoryName(concordExe) is not { } dir || !System.IO.Path.GetFileName(dir).Equals("app", StringComparison.OrdinalIgnoreCase)) return null;
        var starter = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dir)!, System.IO.Path.GetFileName(concordExe));
        try { return VersionOf(starter) is { } v && v == VersionOf(concordExe) ? starter : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? VersionOf(string exe) => File.Exists(exe) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "" : null;

    /// <summary>The program a server's command line starts, when its full path is written there and no file is at that place (a
    /// Concord folder that was deleted took its tools\ along); null when it is there or the line names no full path.</summary>
    public static string? GoneProgram(string? commandLine) =>
        commandLine != null && System.Text.RegularExpressions.Regex.Match(commandLine, @"^""?([A-Za-z]:[\\/][^:""]+?\.exe)(?=""|\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m &&
        !File.Exists(m.Groups[1].Value) ? m.Groups[1].Value : null;

    private static bool StartsExe(string commandLine, string concordExe)
    {
        static string Full(string p)
        {
            try { return System.IO.Path.GetFullPath(p.Trim('"')); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
        }
        var exe = Full(concordExe);
        return commandLine.StartsWith(concordExe + " ", StringComparison.OrdinalIgnoreCase) || Full(commandLine).Equals(exe, StringComparison.OrdinalIgnoreCase) ||
               commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.Trim('"').EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Full(w).Equals(exe, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Claude Code: concord@concord in its plugins\installed_plugins.json (user scope).</summary>
    public static bool PluginInstalled(AppEnv env)
    {
        var file = System.IO.Path.Combine(env.ClaudeDir, "plugins", "installed_plugins.json");
        try
        {
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["plugins"]?["concord@concord"] is JsonArray a &&
                   a.Any(x => x?["scope"]?.GetValue<string>() is null or "user");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return false; }
    }

    /// <summary>Claude Code: the folder its "concord" marketplace was added from (plugins\known_marketplaces.json, a
    /// directory source), or null when there is none or it is not a folder. A moved Concord folder leaves it pointing at
    /// the old place (C28).</summary>
    public static string? PluginMarketplaceDir(AppEnv env)
    {
        var file = System.IO.Path.Combine(env.ClaudeDir, "plugins", "known_marketplaces.json");
        try
        {
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["concord"]?["source"] is JsonObject src &&
                   src["source"]?.GetValue<string>() == "directory" && src["path"] is JsonValue p && p.TryGetValue<string>(out var dir) ? dir : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Codex: Concord's skills copied by `connect codex --part guide` (its record), or a concord skill folder in
    /// home\.agents\skills.</summary>
    public static bool GuideInstalled(AppEnv env)
    {
        var skills = System.IO.Path.Combine(env.Home, ".agents", "skills");
        try { return Directory.Exists(skills) && Directory.EnumerateDirectories(skills, "concord*").Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool HasLine(string file, string line)
    {
        try { return File.ReadLines(file).Any(l => l.Trim() == line); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The first folder matching pattern in dir, else dir\pattern (named under Looked in).</summary>
    private static string FirstDir(string dir, string pattern)
    {
        try { return (Directory.Exists(dir) ? Directory.EnumerateDirectories(dir, pattern).FirstOrDefault() : null) ?? System.IO.Path.Combine(dir, pattern); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return System.IO.Path.Combine(dir, pattern); }
    }
}
