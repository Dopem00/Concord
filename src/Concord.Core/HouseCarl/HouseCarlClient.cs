using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.HouseCarl;

/// <summary>Minimal MCP client for the houseCARL server (stdio, newline-delimited JSON-RPC 2.0).
/// The core uses it for bulk record reads, so big data goes houseCARL -> file -> core and never through Claude.
/// houseCARL is a required dependency of Concord (GPL-3.0, installed by the user); this talks to it, it embeds nothing.</summary>
public sealed class HouseCarlClient : IDisposable
{
    private readonly Process _proc;
    private int _nextId = 1;
    public string ServerInfo { get; private set; } = "";

    /// <summary>"houseCARL 2.2.3 started": ServerInfo in words (the raw JSON stood in a line the player reads, 22 Dec).</summary>
    public string Started => StartedWords(ServerInfo);

    internal static string StartedWords(string serverInfo)
    {
        try
        {
            if (JsonNode.Parse(serverInfo)?["version"]?.GetValue<string>() is { Length: > 0 } v) return $"houseCARL {v} started";
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
        return "houseCARL started";
    }
    /// <summary>houseCARL's last stderr lines (its log), for the message when a call fails.</summary>
    private readonly Queue<string> _stderr = new();
    private const int StderrLines = 12;
    /// <summary>Environment.TickCount64 of houseCARL's last output on either stream, and of its last CPU second (Stalled).</summary>
    private long _lastOutput = Environment.TickCount64, _lastBusy = Environment.TickCount64;
    private TimeSpan _lastCpu;
    private Task<string?>? _read;

    private HouseCarlClient(Process p) => _proc = p;

    /// <summary>How long houseCARL may go with no output and under StallCpu of CPU time before a call counts as stuck.
    /// CONCORD_HC_STALL_S=n overrides it (tests).</summary>
    public static TimeSpan StallAfter => TimeSpan.FromSeconds(
        int.TryParse(Environment.GetEnvironmentVariable("CONCORD_HC_STALL_S"), out var s) && s > 0 ? s : 300);
    private static readonly TimeSpan StallCpu = TimeSpan.FromSeconds(2);
    /// <summary>How often a waiting call looks at the process and the cancel file (2 s before 21 Dec: with three houseCARL
    /// processes closing 3 s each, Stop took 11 s to answer in the window's test).</summary>
    private static readonly TimeSpan Watch = TimeSpan.FromMilliseconds(500);

    /// <summary>Path of housecarl-mcp.exe (Locate); FileNotFoundException with what to do when there is none.</summary>
    public static string FindServer() => Found(Locate());

    public static string FindServer(string home, string? configDir, string currentDir) => Found(Locate(home, configDir, currentDir));

    private static string Found(Setup.ToolFinder.Found f) =>
        f.Path ?? throw new FileNotFoundException(f.Where == SwitchedOff ? OffText : string.Concat(f.Notes.Select(n => n + "; ")) + NotFound);

    /// <summary>"houseCARL not found" and what to do: one text for the error and the setup row.</summary>
    public static string NotFound => "houseCARL not found: " + Setup.ToolFinder.Missing("housecarl") + " (AI app users: or add it to your AI app)";

    /// <summary>Found.Where when the person switched houseCARL off (concord tools off housecarl).</summary>
    public const string SwitchedOff = "switched off";
    public const string OffText = "houseCARL is switched off (Do not use houseCARL). Switch it on in Concord's Settings, or with: concord tools on housecarl";

    /// <summary>The home folder: USERPROFILE first (a shell or a test can hide the real one), else the shell folder.</summary>
    public static string Home() =>
        Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static Setup.ToolFinder.Found Locate() =>
        Locate(Home(), Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Environment.CurrentDirectory);

    /// <summary>Nowhere while the person has switched houseCARL off (ToolFinder.IsOff: it wins over every place, the pin too).
    /// Else where housecarl-mcp.exe is, in this order: the CONCORD_HOUSECARL environment variable when set (an explicit
    /// pin: to compare two houseCARL releases on the same load order, and the tests' fake server; a pin that names no file
    /// is an error, never passed over); the path set with `concord tools set housecarl`; Concord's tools folder; a houseCARL
    /// folder next to Concord's folder; Claude Code's config (.claude.json under CLAUDE_CONFIG_DIR or the home folder:
    /// user-scope mcpServers.housecarl.command, then project-scope entries; a .mcp.json in the current folder), its default
    /// skill install, a Claude Code plugin install; Codex's config.toml (CODEX_HOME, else the home folder's .codex:
    /// [mcp_servers.housecarl] command) and houseCARL's own Codex install (%LOCALAPPDATA%\houseCARL\server).</summary>
    public static Setup.ToolFinder.Found Locate(string home, string? configDir, string currentDir)
    {
        if (Setup.ToolFinder.IsOff("housecarl")) return new(null, SwitchedOff, [OffText]);
        return Anywhere(home, configDir, currentDir);
    }

    private static Setup.ToolFinder.Found Anywhere(string home, string? configDir, string currentDir)
    {
        if (Environment.GetEnvironmentVariable("CONCORD_HOUSECARL") is { Length: > 0 } pinned)
            return File.Exists(pinned) ? new(pinned, "CONCORD_HOUSECARL", [])
                : new(null, "CONCORD_HOUSECARL", [$"CONCORD_HOUSECARL names no file: {pinned}"]);
        // a houseCARL folder next to Concord's folder: ToolFinder.Find's own step, after the tools folder
        return Setup.ToolFinder.Find("housecarl",
            ("Claude Code's houseCARL", () => InClaudeCode(home, configDir, currentDir)),
            ("Codex's houseCARL", () => InCodex(home, Util.UserFolders.LocalAppData())));
    }

    /// <summary>The setup row's words while houseCARL is switched off: a copy on this PC that Concord did not install is named,
    /// with the way to delete it (houseCARL's own setup program leaves one in the home folder, and Concord finds it again).</summary>
    public static string OffDetail()
    {
        var copy = Anywhere(Home(), Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Environment.CurrentDirectory);
        return "switched off by you; nothing was deleted" + (copy.Path == null ? ""
            : copy.Path.StartsWith(Setup.ToolFinder.ToolsDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? $". The copy in Concord's tools folder stays there, not used: {copy.Path}"
            : $". Not used: {copy.Path} (found in {copy.Where}). {NotOurs(copy)}");
    }

    /// <summary>A copy Concord did not install: said so, with the way to delete it. AI apps' copies come from houseCARL's own
    /// setup program, which also takes them out again.</summary>
    public static string NotOurs(Setup.ToolFinder.Found copy) => "Concord did not put it there, so it stays. To delete it, " +
        (copy.Where.EndsWith("'s houseCARL", StringComparison.Ordinal) ? "run houseCARL-Setup.exe and choose [4] Uninstall" : "delete that folder yourself");

    /// <summary>Codex: [mcp_servers.housecarl] command in CODEX_HOME's (else home\.codex) config.toml, read only; else
    /// houseCARL's Codex install folder.</summary>
    public static string? InCodex(string home, string localAppData)
    {
        var dir = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } ch ? ch : Path.Combine(home, ".codex");
        var file = Path.Combine(dir, "config.toml");
        try
        {
            if (File.Exists(file) && Tomlyn.Toml.ToModel(File.ReadAllText(file)) is { } model &&
                model.TryGetValue("mcp_servers", out var s) && s is Tomlyn.Model.TomlTable servers &&
                servers.TryGetValue("housecarl", out var h) && h is Tomlyn.Model.TomlTable hc &&
                hc.TryGetValue("command", out var c) && c is string cmd && File.Exists(cmd))
                return Path.GetFullPath(cmd);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Tomlyn.TomlException) { }
        var own = Path.Combine(localAppData, "houseCARL", "server", "housecarl-mcp.exe");
        return File.Exists(own) ? own : null;
    }

    private static string? InClaudeCode(string home, string? configDir, string currentDir)
    {
        static string? Command(JsonNode? servers) =>
            servers?["housecarl"]?["command"]?.GetValue<string>() is { Length: > 0 } c && File.Exists(c) ? c : null;
        static JsonNode? Read(string file)
        {
            try { return File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
        }
        var dirs = new[] { configDir, home }.OfType<string>().Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var dir in dirs)
            if (Read(Path.Combine(dir, ".claude.json")) is { } root)
            {
                if (Command(root["mcpServers"]) is { } user) return user;
                // houseCARL added at project / local scope
                if (root["projects"] is JsonObject projects)
                    foreach (var (_, proj) in projects)
                        if (Command(proj?["mcpServers"]) is { } local) return local;
            }
        if (Command(Read(Path.Combine(currentDir, ".mcp.json"))?["mcpServers"]) is { } shared) return shared;
        foreach (var dir in dirs.Select(d => d.Equals(home, StringComparison.OrdinalIgnoreCase) ? Path.Combine(d, ".claude") : d).Distinct())
        {
            var def = Path.Combine(dir, "skills", "housecarl", "server", "housecarl-mcp.exe");
            if (File.Exists(def)) return def;
            var plugins = Path.Combine(dir, "plugins");
            if (Directory.Exists(plugins) && Directory.EnumerateFiles(plugins, "housecarl-mcp.exe", SearchOption.AllDirectories).FirstOrDefault() is { } plugged)
                return plugged;
        }
        return null;
    }

    /// <summary>The MO2 instance and profile the running command works on. houseCARL always reads the profile MO2 has
    /// selected (ModOrganizer.ini, selected_profile) and cannot be told another one, so Start refuses while MO2's selection
    /// differs: houseCARL's records would describe another load order.</summary>
    public static (string Instance, string Profile)? Expected { get; set; }

    /// <summary>One housecarl_records call whose result goes to workFile, skipped when the same request was already answered
    /// for the same load order (a key file beside the result: Extract.LoadOrderKey + the request). loadOrderKey null = always
    /// ask. Returns false when the stored answer was reused. tool: another houseCARL tool that takes to_file (housecarl_check).</summary>
    public static bool RecordsToFile(JsonObject request, string workFile, string? loadOrderKey, TimeSpan timeout,
        string tool = "housecarl_records", string? what = null)
    {
        request["to_file"] = workFile;
        var key = loadOrderKey == null ? null : Util.Hashing.Lines([loadOrderKey, request.ToJsonString()]);
        var keyFile = workFile + ".key";
        if (key != null && File.Exists(workFile) && File.Exists(keyFile) && File.ReadAllText(keyFile).Trim() == key) return false;
        // a call that fails and never touched the last answer leaves it, with its key
        (long, DateTime)? Stat() => new FileInfo(workFile) is { Exists: true } f ? (f.Length, f.LastWriteTimeUtc) : null;
        var (was, before) = (File.Exists(keyFile) ? File.ReadAllText(keyFile) : null, Stat());
        if (was != null) File.Delete(keyFile);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(workFile))!);
        // a process that dies or stops working is replaced once (CallFresh)
        HouseCarlClient? hc = null;
        try { CallFresh(ref hc, tool, request, timeout, what ?? Path.GetFileName(workFile)); }
        catch
        {
            hc?.Dispose();
            if (was != null && before != null && Stat() == before) Util.AtomicFile.WriteAllText(keyFile, was);
            throw;
        }
        finally { hc?.Dispose(); }
        if (key != null) Concord.Core.Util.AtomicFile.WriteAllText(keyFile, key);
        return true;
    }

    /// <param name="profileIndependent">true for calls that read nothing from the load order (houseCARL's Nexus lookups):
    /// the selected-profile check is skipped.</param>
    /// <param name="patience">How long its first answer may take (null: 2 minutes).</param>
    public static HouseCarlClient Start(string? exe = null, bool profileIndependent = false, TimeSpan? patience = null)
    {
        if (!profileIndependent && Expected is { } want)
        {
            var selected = new Mo2.Instance(want.Instance).SelectedProfile;
            if (!string.Equals(selected, want.Profile, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"houseCARL reads the profile MO2 has selected ('{selected}'), but this workspace is for '{want.Profile}' - " +
                    $"select '{want.Profile}' in MO2 and run this again (or `concord init --instance ... --profile \"{selected}\"` " +
                    "for a workspace of that profile)");
        }
        exe ??= FindServer();
        // without its .NET it ends at once with a message nobody sees: said here (tooldrop_1224)
        if (Setup.DotNet.For("houseCARL", exe) is { State: "missing" } net) throw new InvalidOperationException(net.Text);
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var (k, v) in ChildEnvironment(Expected, exe)) psi.Environment[k] = v;
        // Concord's own .NET, for this one program only
        foreach (var (k, v) in Setup.DotNet.Environs(exe)) psi.Environment[k] = v;
        var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start houseCARL");
        var c = new HouseCarlClient(p);
        // drain stderr so it never blocks; its last lines go into a failed call's message
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not { Length: > 0 } line) return;
            lock (c._stderr)
            {
                c._stderr.Enqueue(line.Length > 300 ? line[..300] : line);
                while (c._stderr.Count > StderrLines) c._stderr.Dequeue();
            }
            Interlocked.Exchange(ref c._lastOutput, Environment.TickCount64);
        };
        p.BeginErrorReadLine();
        JsonNode? init;
        // no answer: the caller never gets this client, so the process is ended here
        try
        {
            init = c.Request("initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "concord", ["version"] = Live.CompanionPackage.ConcordVersion() },
            }, patience ?? TimeSpan.FromMinutes(2));
        }
        catch { c.Dispose(); throw; }
        c.ServerInfo = init?["serverInfo"]?.ToJsonString() ?? "";
        c.Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
        // houseCARL serves ONE MO2 instance (its own setting), whatever instance this workspace is for: MO2's selected profile
        // matching (above) is not enough - a sandbox instance would get the user's real list's records, silently
        if (!profileIndependent && Expected is { } expected && !Bound(expected))
        {
            // each concord command is its own process: a check passed before, with nothing it depends on changed (houseCARL's
            // exe and its settings file, MO2's ModOrganizer.ini, the instance and profile wanted), is not asked again
            var cacheKey = BindingCacheKey(exe, expected);
            if (cacheKey != null && CachedBinding(cacheKey) is { } cached)
            {
                lock (BoundLock) { _bound = expected; BoundInstance = cached.Instance; Binding = $"{cached.Binding} (checked {cached.At}; nothing it depends on changed since)"; }
                return c;
            }
            // a failed status says nothing about which list houseCARL reads: asked once more, then refused (fail closed)
            string? status = null, failure = null;
            for (var attempt = 0; attempt < 2 && status == null; attempt++)
                try { status = c.CallTool("housecarl_load_order_status", new JsonObject { ["max_chars"] = 400 }, TimeSpan.FromMinutes(2)); }
                catch (Exception e) when (e is InvalidOperationException or TimeoutException) { failure = e.Message; }
            if (status == null && NoProfileSelected(expected.Instance))
            {
                c.Dispose();
                throw new InvalidOperationException($"houseCARL reads the profile MO2 has selected, and MO2 has none selected yet - open Mod Organizer, " +
                                                    $"select '{expected.Profile}', close it and run this again");
            }
            if ((status == null ? StatusFailed(failure) : BindingProblem(status, expected.Instance, expected.Profile)) is { } problem)
            {
                c.Dispose();
                throw new InvalidOperationException(problem);
            }
            lock (BoundLock)
            {
                _bound = expected;
                BoundInstance = StatusInstance(status!);
                Binding = BindingState(status!);
            }
            if (cacheKey != null) StoreBinding(cacheKey, BoundInstance, Binding);
        }
        return c;
    }

    // a Mod Organizer that was never opened names no profile in its ini, and houseCARL fails on that
    private static bool NoProfileSelected(string instance) =>
        string.IsNullOrEmpty(Mo2.IniFile.Load(Path.Combine(instance, "ModOrganizer.ini")).Get("General", "selected_profile"));

    /// <summary>Where passed binding checks are kept across processes (tests point it elsewhere).</summary>
    public static string BindingCacheFile { get; set; } =
        Path.Combine(Util.UserFolders.LocalAppData(), "Concord", "housecarl-binding.json");

    /// <summary>How long a passed check is reused at most, even with nothing changed.</summary>
    public static readonly TimeSpan BindingCacheLife = TimeSpan.FromHours(12);

    /// <summary>The environment variables houseCARL reads its MO2 instance and data folder from (its plugin's .mcp.json).</summary>
    public static readonly string[] BindingEnv = ["HouseCarl__Mo2InstanceDir", "HOUSECARL_DATA_DIR"];

    /// <summary>What houseCARL's process gets on top of Concord's environment (that process only): the workspace's MO2
    /// instance as HouseCarl__Mo2InstanceDir, so a houseCARL never set up by an AI app reads the workspace's instance with
    /// no Windows setting. houseCARL's own houseCARL.user.json wins over the variable (checked with houseCARL 2.2.3): when
    /// it names another instance, this process gets a settings folder of Concord's (HOUSECARL_DATA_DIR) and reads the
    /// workspace's; the person's own file is never changed. The binding check in Start remains the guard either way.</summary>
    public static Dictionary<string, string> ChildEnvironment((string Instance, string Profile)? want, string? exe = null)
    {
        if (want is not { } w) return [];
        var env = new Dictionary<string, string> { ["HouseCarl__Mo2InstanceDir"] = Path.GetFullPath(w.Instance) };
        if (exe != null && Setup.Preflight.HouseCarlOwnInstance(exe) is { } own && !Setup.Preflight.SamePath(own, w.Instance))
            try { env["HOUSECARL_DATA_DIR"] = Directory.CreateDirectory(Path.Combine(Util.UserFolders.LocalAppData(), "Concord", "housecarl-data")).FullName; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // then the binding check says it
        return env;
    }

    /// <summary>What a binding check depends on, as one key: the wanted instance and profile, houseCARL's exe and every
    /// *.json and *.dll beside it (houseCARL.user.json holds its MO2 instance) by size and time, the BindingEnv values and
    /// the *.json in HOUSECARL_DATA_DIR, and the instance's ModOrganizer.ini (its selected profile). Null when a part
    /// cannot be read (then no cache).</summary>
    public static string? BindingCacheKey(string exe, (string Instance, string Profile) want)
    {
        try
        {
            static string Stamp(string f) => File.Exists(f) ? $"{Path.GetFullPath(f).ToLowerInvariant()}|{new FileInfo(f).Length}|{File.GetLastWriteTimeUtc(f).Ticks}" : $"{f}|missing";
            var parts = new List<string> { want.Instance.Trim().TrimEnd('\\', '/').ToLowerInvariant(), want.Profile.ToLowerInvariant(), Stamp(exe),
                Stamp(Path.Combine(want.Instance, "ModOrganizer.ini")) };
            if (Path.GetDirectoryName(Path.GetFullPath(exe)) is { } dir)
            {
                parts.AddRange(Directory.EnumerateFiles(dir, "*.json").Order(StringComparer.OrdinalIgnoreCase).Select(Stamp));
                // its own DLLs: an update that keeps the exe (an apphost) changes only these
                parts.AddRange(Directory.EnumerateFiles(dir, "*.dll").Order(StringComparer.OrdinalIgnoreCase).Select(Stamp));
            }
            // houseCARL started as a plugin takes its instance and its data folder (houseCARL.user.json) from the environment,
            // which houseCARL inherits from this process (or gets from ChildEnvironment): their values, and the settings in
            // that folder, are part of the key
            var child = ChildEnvironment(want, exe);
            foreach (var v in BindingEnv)
            {
                var value = child.GetValueOrDefault(v) ?? Environment.GetEnvironmentVariable(v);
                parts.Add($"{v}={value ?? ""}");
                if (v == "HOUSECARL_DATA_DIR" && value is { Length: > 0 } data && Directory.Exists(data))
                    parts.AddRange(Directory.EnumerateFiles(data, "*.json").Order(StringComparer.OrdinalIgnoreCase).Select(Stamp));
            }
            return Util.Hashing.Lines(parts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>A passed check stored under this key and younger than BindingCacheLife, or null.</summary>
    public static (string? Instance, string Binding, string At)? CachedBinding(string key)
    {
        try
        {
            if (!File.Exists(BindingCacheFile) || JsonNode.Parse(File.ReadAllText(BindingCacheFile))?[key] is not JsonObject hit) return null;
            var at = hit["at"]?.GetValue<string>();
            if (at == null || !DateTime.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var when) ||
                DateTime.Now - when > BindingCacheLife || hit["binding"]?.GetValue<string>() is not { } binding) return null;
            return (hit["instance"]?.GetValue<string>(), binding, at);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    private static void StoreBinding(string key, string? instance, string? binding)
    {
        try
        {
            var root = (File.Exists(BindingCacheFile) ? JsonNode.Parse(File.ReadAllText(BindingCacheFile)) as JsonObject : null) ?? new JsonObject();
            // old entries out: the file stays a handful of lines
            foreach (var (k, v) in root.ToList())
                if (v?["at"]?.GetValue<string>() is not { } a || !DateTime.TryParse(a, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ||
                    DateTime.Now - t > BindingCacheLife) root.Remove(k);
            root[key] = new JsonObject { ["instance"] = instance, ["binding"] = binding, ["at"] = DateTime.Now.ToString("s") };
            Directory.CreateDirectory(Path.GetDirectoryName(BindingCacheFile)!);
            var tmp = BindingCacheFile + "." + Environment.ProcessId + ".tmp";
            Concord.Core.Util.AtomicFile.WriteAllText(tmp, root.ToJsonString());
            File.Move(tmp, BindingCacheFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { } // next run checks again
    }

    private static readonly object BoundLock = new();
    private static (string Instance, string Profile)? _bound;

    /// <summary>The instance houseCARL said it reads, once checked in this process (records-source.json keeps it); null when
    /// its status named none (the instance is then unknown, never assumed).</summary>
    public static string? BoundInstance { get; private set; }

    /// <summary>What the binding check could prove in this process: "checked" (instance and profile both read and equal),
    /// "profile only" / "instance only", or "not checked: ..." (a status that names neither); null before any check.</summary>
    public static string? Binding { get; private set; }

    /// <summary>The refusal when housecarl_load_order_status failed twice.</summary>
    public static string StatusFailed(string? why) =>
        $"houseCARL's load_order_status failed ({why ?? "no answer"}), so which MO2 instance and profile it reads is unknown - its records " +
        "could describe another list. Check houseCARL (housecarl_load_order_status) and run this again";

    /// <summary>How much a status proved (see Binding).</summary>
    public static string BindingState(string status) => (StatusInstance(status) != null, StatusProfile(status) != null) switch
    {
        (true, true) => "checked",
        (true, false) => "instance only (houseCARL's status names no profile)",
        (false, true) => "profile only (houseCARL's status names no instance)",
        _ => "not checked: houseCARL's status names neither its instance nor its profile (an older houseCARL or another format)",
    };

    private static bool Bound((string Instance, string Profile) want)
    {
        lock (BoundLock) return _bound is { } b && b.Instance.Equals(want.Instance, StringComparison.OrdinalIgnoreCase) &&
                                b.Profile.Equals(want.Profile, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The "instance: DIR" line of houseCARL's load_order_status, or null (an older houseCARL does not print it).</summary>
    public static string? StatusInstance(string status) =>
        status.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("instance:", StringComparison.OrdinalIgnoreCase))?[9..].Trim();

    /// <summary>The profile in the status's first line ("load order status — profile 'X'"), or null.</summary>
    public static string? StatusProfile(string status) =>
        System.Text.RegularExpressions.Regex.Match(status, @"profile '([^'\r\n]+)'") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Why houseCARL's records would describe another load order than the workspace's, or null: it reads another
    /// MO2 instance, or another profile. A status that names neither (an older houseCARL) passes: the selected-profile
    /// check above is all there is then.</summary>
    public static string? BindingProblem(string status, string instance, string profile)
    {
        static string Norm(string p)
        {
            try { return Path.GetFullPath(p.Trim().Trim('"')).TrimEnd('\\', '/'); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p.Trim(); }
        }
        var hcInst = StatusInstance(status);
        var hcProfile = StatusProfile(status);
        if (hcInst != null && !Norm(hcInst).Equals(Norm(instance), StringComparison.OrdinalIgnoreCase))
            return $"houseCARL reads the MO2 instance {hcInst} (profile '{hcProfile ?? "?"}'), but this workspace is for {instance} " +
                   $"(profile '{profile}') - its records would describe another list. Point houseCARL at this instance " +
                   "(housecarl_set_mo2_instance) or use a workspace of houseCARL's instance";
        if (hcProfile != null && !hcProfile.Equals(profile, StringComparison.OrdinalIgnoreCase))
            return $"houseCARL reads the profile '{hcProfile}', but this workspace is for '{profile}' - select '{profile}' in MO2 and run this again";
        return null;
    }


    /// <summary>How often a call is asked again after houseCARL refused it because a plugin changed on disk during it.</summary>
    public const int ChangedOnDiskRetries = 2;

    /// <summary>Call a houseCARL tool; returns the concatenated text content. Throws if the tool reports an error.
    /// houseCARL refuses a call when a plugin changed on disk while it ran ("nothing was answered or written. Rerun the
    /// call"): that call is asked again, up to ChangedOnDiskRetries times. On a list other sessions edit, one whole-order
    /// sweep failed twice that way after 12-25 minutes (18 Dec).</summary>
    public string CallTool(string name, JsonObject arguments, TimeSpan? timeout = null, CancellationToken cancel = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            var result = Request("tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments.DeepClone() },
                timeout ?? TimeSpan.FromMinutes(20), cancel);
            var sb = new StringBuilder();
            if (result?["content"] is JsonArray content)
                foreach (var item in content)
                    if (item?["type"]?.GetValue<string>() == "text") sb.Append(item["text"]?.GetValue<string>());
            if (result?["isError"]?.GetValue<bool>() != true) return sb.ToString();
            var text = sb.ToString();
            if (attempt < ChangedOnDiskRetries && ChangedOnDisk(text))
            {
                Retried?.Invoke($"houseCARL {name}: a plugin changed on disk during the call - asking again ({text[..Math.Min(text.Length, 160)]})");
                continue;
            }
            // MO2 holds plugins.txt / modlist.txt open while it re-sorts: houseCARL changed nothing and says to ask again
            if (attempt < ChangedOnDiskRetries && ProfileFileBusy(text))
            {
                Retried?.Invoke($"houseCARL {name}: an MO2 profile file is held open (MO2 re-sorting?) - asking again in {5 + 10 * attempt} s");
                Thread.Sleep(TimeSpan.FromSeconds(5 + 10 * attempt));
                continue;
            }
            throw new InvalidOperationException($"houseCARL {name} failed: {text}");
        }
    }

    /// <summary>houseCARL's refusal while an MO2 profile file is held open by another process (nothing was changed).</summary>
    public static bool ProfileFileBusy(string error) =>
        error.Contains("is held open by another process", StringComparison.Ordinal) &&
        error.Contains("Nothing was changed", StringComparison.Ordinal);

    /// <summary>houseCARL's refusal of a call during which a plugin changed on disk (nothing was written).</summary>
    public static bool ChangedOnDisk(string error) =>
        error.Contains("changed on disk during this call", StringComparison.Ordinal) &&
        error.Contains("nothing was answered or written", StringComparison.Ordinal);

    /// <summary>Told about each call asked again (the command's log).</summary>
    public static Action<string>? Retried { get; set; }

    /// <summary>houseCARL's tools: name -> SHA-256 of its input schema (to notice an API change between runs).</summary>
    public Dictionary<string, string> ToolSchemas()
    {
        var result = Request("tools/list", new JsonObject(), TimeSpan.FromMinutes(2));
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in result?["tools"]?.AsArray() ?? [])
            if (t?["name"]?.GetValue<string>() is { } name)
                d[name] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(t["inputSchema"]?.ToJsonString() ?? "")))[..16].ToLowerInvariant();
        return d;
    }

    private void Send(JsonObject msg)
    {
        // houseCARL exited (or closed its input) between two calls: the same answer as a closed output, not "a bug in Concord"
        try
        {
            _proc.StandardInput.Write(msg.ToJsonString() + "\n");
            _proc.StandardInput.Flush();
        }
        catch (IOException e) { throw Failed($"houseCARL closed the connection ({e.Message.Trim()})", e); }
    }

    /// <summary>Waits for the answer in slices of Watch, looking at the process between them: an exited houseCARL, one
    /// with no output and almost no CPU time for StallAfter (stuck), and one past timeout fail at once with
    /// HouseCarlFailedException (the caller may ask again on a fresh process, CallFresh); cancel stops the wait (another
    /// part of the same sweep failed).</summary>
    private JsonNode? Request(string method, JsonObject pars, TimeSpan timeout, CancellationToken cancel = default)
    {
        var id = _nextId++;
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = pars });
        var started = Environment.TickCount64;
        _lastBusy = started;
        _lastCpu = Cpu();
        var stall = StallAfter;
        // the looks this wait took: all of them, and those since houseCARL's last sign of life
        var looks = 0;
        var quiet = 0;
        var life = 0L;
        while (true)
        {
            _read ??= _proc.StandardOutput.ReadLineAsync();
            if (!_read.Wait(Watch))
            {
                cancel.ThrowIfCancellationRequested();
                // a stop asked for (the cancel file): the caller's using / finally disposes this process
                Util.Cancel.Check();
                var now = Environment.TickCount64;
                looks++;
                if (_proc.HasExited && !_read.Wait(Watch))
                    throw Failed($"houseCARL exited (code {_proc.ExitCode}) during {method}");
                if (now - started > (long)timeout.TotalMilliseconds)
                    throw Failed($"houseCARL {method} did not answer within {Span(timeout)}", looks: looks);
                var cpu = Cpu();
                if (cpu - _lastCpu >= StallCpu) { _lastCpu = cpu; _lastBusy = now; }
                var last = Math.Max(_lastBusy, Interlocked.Read(ref _lastOutput));
                quiet = last == life ? quiet + 1 : 1;
                life = last;
                if (now - last > (long)stall.TotalMilliseconds)
                    throw Failed($"houseCARL stopped working during {method}: no output and under {StallCpu.TotalSeconds:0} s of CPU time for {Span(stall)}", looks: quiet);
                continue;
            }
            string? line;
            try { line = _read.Result; }
            catch (AggregateException e) { throw Failed($"houseCARL closed the connection ({e.InnerException?.Message.Trim()})", e); }
            finally { _read = null; }
            if (line == null) throw Failed(_proc.WaitForExit(2000) ? $"houseCARL closed the connection (exit code {_proc.ExitCode})" : "houseCARL closed the connection");
            Interlocked.Exchange(ref _lastOutput, Environment.TickCount64);
            if (line.Length == 0 || line[0] != '{') continue;
            JsonNode? msg;
            try { msg = JsonNode.Parse(line); }
            catch (JsonException) { continue; }
            if (msg?["id"] is not JsonValue v || v.GetValue<int>() != id) continue; // notifications / other ids
            if (msg["error"] is { } err) throw new InvalidOperationException($"houseCARL {method}: {err.ToJsonString()}");
            return msg["result"];
        }
    }

    private TimeSpan Cpu()
    {
        try { return _proc.TotalProcessorTime; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return _lastCpu; }
    }

    private static string Span(TimeSpan t) => t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0.#} min" : $"{t.TotalSeconds:0} s";

    public const string NeedsDotNet = "houseCARL needs the .NET 10 Runtime, and this PC does not have it. Install it from " +
                                      "Microsoft (.NET Runtime 10, x64): https://dotnet.microsoft.com/download/dotnet/10.0 - then check again";

    /// <summary>A failed process's exception, with houseCARL's last stderr lines.</summary>
    private HouseCarlFailedException Failed(string what, Exception? inner = null, int looks = 0)
    {
        // its exe ended before houseCARL's own code ran: Windows' .NET host says so with 0x80008081 to 0x800080FF
        if (_proc.WaitForExit(500) && (uint)_proc.ExitCode is >= 0x80008081 and <= 0x800080FF)
            return new HouseCarlFailedException($"{NeedsDotNet} (exit code 0x{(uint)_proc.ExitCode:X8})", inner) { Retry = false };
        string tail;
        lock (_stderr) tail = string.Join(" | ", _stderr.TakeLast(4));
        return new HouseCarlFailedException(what + (tail.Length > 0 ? $"; houseCARL's last log lines: {tail}" : ""), inner) { Looks = looks };
    }

    /// <summary>One tool call that is asked once more on a fresh houseCARL process when the first one died, stopped working
    /// or ran past timeout (HouseCarlFailedException), then fails with a message naming what was asked (what: a part and
    /// its plugins). hc: the process to use (null = start one); it is set to the one that answered, or null after a failure,
    /// so a worker reuses it for its next call.</summary>
    public static string CallFresh(ref HouseCarlClient? hc, string tool, JsonObject arguments, TimeSpan timeout, string what,
        CancellationToken cancel = default)
    {
        string? first = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                hc ??= Start();
                return hc.CallTool(tool, arguments, timeout, cancel);
            }
            catch (HouseCarlFailedException e)
            {
                hc?.Dispose();
                hc = null;
                if (!e.Retry) throw;
                if (first != null)
                    throw new InvalidOperationException($"houseCARL {tool} failed twice for {what}: {first}; then on a fresh process: {e.Message} - " +
                                                        "nothing of this call was kept; run the command again (CONCORD_HC_PROCS=1 runs one process at a time)", e);
                first = e.Message;
                Retried?.Invoke($"houseCARL {tool} for {what}: {e.Message} - asking again on a fresh houseCARL process");
            }
        }
    }

    public void Dispose()
    {
        try
        {
            _proc.StandardInput.Close();
            // after a stop the user waits on this: houseCARL only reads during a check, so it gets a short moment, then ends;
            // after a kill, wait for the exit too: a tools install rolls back right after and must not meet held files (Grok p332)
            if (!_proc.WaitForExit(Util.Cancel.Requested ? 300 : 3000)) { _proc.Kill(true); _proc.WaitForExit(5000); }
        }
        catch (Exception) { }
        _proc.Dispose();
    }
}

/// <summary>The houseCARL process of a call died, stopped working or ran past its time: nothing was answered, and the same
/// call may be asked again on a fresh process (HouseCarlClient.CallFresh).</summary>
public sealed class HouseCarlFailedException(string message, Exception? inner = null) : InvalidOperationException(message, inner)
{
    /// <summary>False when a fresh process would end the same way (no .NET on the PC).</summary>
    public bool Retry { get; init; } = true;

    /// <summary>How often the call looked at the process (every half second) before its time limit ended it: since the last
    /// sign of life for a stuck one, since the call for one past its timeout. On a busy PC a look takes longer, so there are
    /// fewer, never more: the tests measure the limits with it, not with a clock.</summary>
    public int Looks { get; init; }
}
