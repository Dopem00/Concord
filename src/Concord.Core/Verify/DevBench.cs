using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;

namespace Concord.Core.Verify;

/// <summary>Where DevBench's server should be for one profile, read from its files (nothing started, nothing written): the
/// mod that ships it, the winning config.json (MO2's overwrite first: DevBench rewrites it there when it adds new keys),
/// whether its server is switched on, and the ports to try in order (config.json's, then the port its last start wrote to
/// runtime.json in overwrite and in its %LOCALAPPDATA%\devbench\se mirror, then the default 8920).</summary>
public sealed record DevBenchSetup(string? Mod, string? ConfigFile, bool ServerOn, List<int> Ports, string PortFrom);

/// <summary>One answer from DevBench's REST API. Status 0: no connection (nothing listens on the port, or it timed out).</summary>
public sealed record DevBenchReply(int Status, JsonNode? Body, string? Error)
{
    public bool Ok => Status == 200 && Error == null;
}

/// <summary>A small client for DevBench's plain REST API (GET /api/health, POST /api/tool/&lt;name&gt;; DevBench's README and
/// api.md). Always http://127.0.0.1:&lt;port&gt;: DevBench binds to the loopback address only, and Concord never talks to
/// another host. No proxy, no Origin header (DevBench refuses web-page origins), no AI.</summary>
public sealed class DevBenchClient : IDisposable
{
    private readonly HttpClient http;
    public int Port { get; }

    public DevBenchClient(int port)
    {
        Port = port;
        http = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2) })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>GET /api/health: answered off the game's main thread, so it works at the main menu and while loading.</summary>
    public DevBenchReply Health(TimeSpan? timeout = null) => Send(HttpMethod.Get, "api/health", null, timeout ?? TimeSpan.FromSeconds(3));

    /// <summary>POST /api/tool/&lt;name&gt; with the tool's JSON arguments.</summary>
    public DevBenchReply Tool(string name, JsonObject args, TimeSpan? timeout = null) =>
        Send(HttpMethod.Post, "api/tool/" + Uri.EscapeDataString(name), args, timeout ?? TimeSpan.FromSeconds(60));

    private DevBenchReply Send(HttpMethod method, string path, JsonObject? body, TimeSpan timeout)
    {
        if (!Listening(Port)) return new DevBenchReply(0, null, $"nothing listens on port {Port}");
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            using var req = new HttpRequestMessage(method, path);
            if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = http.Send(req, cts.Token);
            var text = new StreamReader(resp.Content.ReadAsStream(cts.Token)).ReadToEnd();
            JsonNode? node = null;
            try { node = text.Length > 0 ? JsonNode.Parse(text) : null; } catch (JsonException) { }
            var status = (int)resp.StatusCode;
            // DevBench puts the reason in the body on an HTTP error; a 200 can carry ok:false or error too (a refused tool)
            var error = status != 200 ? Reason(node) ?? (text.Length > 0 ? text[..Math.Min(300, text.Length)] : $"HTTP {status}")
                : node == null ? "not a JSON answer" : null;
            return new DevBenchReply(status, node, error);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            return new DevBenchReply(0, null, e is OperationCanceledException ? $"no answer within {timeout.TotalSeconds:0} s" : e.Message);
        }
    }

    /// <summary>Whether a program on this PC listens on the port. Windows tries a closed port again for 2 s before it says no,
    /// which held the page up whenever the game was not running. Unknown counts as yes: the request then finds out.</summary>
    private static bool Listening(int port)
    {
        try { return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port); }
        catch (Exception e) when (e is System.Net.NetworkInformation.NetworkInformationException or PlatformNotSupportedException) { return true; }
    }

    /// <summary>The error text DevBench gives in a body: "error" (a string or an object with "message"), else "message".</summary>
    public static string? Reason(JsonNode? n) => n is not JsonObject o ? null
        : o["error"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s
        : o["error"] is JsonObject eo && eo["message"] is JsonValue mv && mv.TryGetValue<string>(out var m) ? m
        : o["message"] is JsonValue mm && mm.TryGetValue<string>(out var msg) ? msg : null;

    public void Dispose() => http.Dispose();
}

/// <summary>One scenario step as DevBench reported it, with what Concord sent for it.</summary>
public sealed class DevBenchStep
{
    public int Index { get; set; }
    public string What { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public long? Ms { get; set; }
}

/// <summary>The outcome of one `concord devbench run` (state\tests\&lt;id&gt;.run.json). Outcome: ran (every step ok) |
/// step-failed | busy (DevBench runs another scenario) | timeout (Concord stopped waiting; the run may go on in the game) |
/// stopped (the cancel file) | refused (DevBench would not start it).</summary>
public sealed class DevBenchRun
{
    public string Id { get; set; } = "";
    public string Plan { get; set; } = "";
    public string Started { get; set; } = "";
    public string? Finished { get; set; }
    public int Port { get; set; }
    public string? DevbenchVersion { get; set; }
    public string? RunId { get; set; }
    public string Outcome { get; set; } = "";
    public bool Ok { get; set; }
    public int StepsRun { get; set; }
    public int Total { get; set; }
    public string? Error { get; set; }
    public Dictionary<string, string> Filled { get; set; } = [];
    public List<DevBenchStep> Steps { get; set; } = [];
    public string? Proposed { get; set; }
    public List<string> LogLines { get; set; } = [];
}

public static class DevBench
{
    public const int DefaultPort = 8920;

    /// <summary>The running game's process ("SkyrimSE.exe pid 1234"), or null. Only reads the process list; tests replace it.</summary>
    public static Func<string?> GameProcess = () =>
    {
        foreach (var name in new[] { "SkyrimSE", "SkyrimVR" })
        {
            var ps = Process.GetProcessesByName(name);
            try { if (ps.Length > 0) return $"{name}.exe pid {ps[0].Id}"; }
            finally { foreach (var p in ps) p.Dispose(); }
        }
        return null;
    };

    public static DevBenchSetup Find(Instance inst, string? profileName)
    {
        const string rel = "SKSE/Plugins/devbench";
        var enabled = inst.Profile(profileName).ModList().Where(m => m.Enabled && !m.Separator).Select(m => m.Name).ToList();
        // highest priority first: the copy that wins
        var mod = enabled.AsEnumerable().Reverse().FirstOrDefault(m => File.Exists(Path.Combine(inst.ModsDir, m, "SKSE/Plugins/devbench.dll")));
        var configs = new List<string> { Path.Combine(inst.OverwriteDir, rel, "config.json") };
        configs.AddRange(enabled.AsEnumerable().Reverse().Select(m => Path.Combine(inst.ModsDir, m, rel, "config.json")));
        var config = configs.FirstOrDefault(File.Exists);
        JsonNode? cfg = null;
        try { cfg = config != null ? JsonNode.Parse(File.ReadAllText(config)) : null; } catch (JsonException) { }
        // DevBench's own default for a missing key or file: on, 8920
        var on = cfg?["enabled"] is not JsonValue ev || !ev.TryGetValue<bool>(out var b) || b;
        var ports = new List<int>();
        var from = "default";
        if (PortOf(cfg) is { } cp) { ports.Add(cp); from = "config.json"; }
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var rt in new[] { Path.Combine(inst.OverwriteDir, rel, "runtime.json"), Path.Combine(local, "devbench", "se", "runtime.json") })
        {
            try
            {
                if (File.Exists(rt) && PortOf(JsonNode.Parse(File.ReadAllText(rt))) is { } p && !ports.Contains(p))
                {
                    ports.Add(p);
                    if (ports.Count == 1) from = "runtime.json";
                }
            }
            catch (Exception e) when (e is JsonException or IOException) { }
        }
        if (!ports.Contains(DefaultPort)) ports.Add(DefaultPort);
        return new DevBenchSetup(mod, config, on, ports, from);
    }

    // ---------- menus ----------

    /// <summary>The game's own menus that stop play while open (Skyrim's UI menu names). DevBench's blockedBy also lists
    /// menus mods keep open the whole time beside the HUD (BTPS Menu, TrueHUD, NeedsWidget ...; the lead's in-game check
    /// 21 Dec): only these block a test, the rest is information.</summary>
    private static readonly HashSet<string> BlockingMenus = new(StringComparer.OrdinalIgnoreCase)
    {
        "Main Menu", "Loading Menu", "MessageBoxMenu", "Console", "Console Native UI Menu", "InventoryMenu", "ContainerMenu",
        "BarterMenu", "GiftMenu", "MagicMenu", "FavoritesMenu", "MapMenu", "StatsMenu", "LevelUp Menu", "Journal Menu",
        "TweenMenu", "Dialogue Menu", "Sleep/Wait Menu", "Crafting Menu", "Lockpicking Menu", "Book Menu", "Training Menu",
        "Quantity Menu", "RaceSex Menu", "Tutorial Menu", "Credits Menu", "Mod Manager Menu", "Creation Club Menu",
        "Kinect Menu",
    };

    /// <summary>DevBench's blockedBy split: the first entry that stops play (its name and hint), and the names of the
    /// always-open overlays beside it.</summary>
    public static (JsonObject? Blocking, List<string> Overlays) Menus(JsonNode? state)
    {
        JsonObject? blocking = null;
        var overlays = new List<string>();
        if (state?["blockedBy"] is not JsonArray list) return (null, overlays);
        foreach (var m in list.OfType<JsonObject>())
        {
            var name = m["name"]?.ToString() ?? "";
            if (BlockingMenus.Contains(name.Trim())) blocking ??= m;
            else if (name.Length > 0 && !overlays.Contains(name)) overlays.Add(name);
        }
        return (blocking, overlays);
    }

    private static int? PortOf(JsonNode? n) => n?["port"] is JsonValue v && v.TryGetValue<int>(out var p) && p is > 0 and < 65536 ? p : null;

    /// <summary>The first port that answers /api/health, with that answer; null when none does.</summary>
    public static (DevBenchClient Client, JsonNode Health)? Connect(IEnumerable<int> ports)
    {
        foreach (var port in ports)
        {
            var c = new DevBenchClient(port);
            var h = c.Health();
            if (h.Status == 200 && h.Body != null) return (c, h.Body);
            c.Dispose();
        }
        return null;
    }

    // ---------- scenario placeholders ----------

    private static readonly Regex Placeholder = new(@"<([^<>""\r\n]+)>", RegexOptions.Compiled);

    /// <summary>Every &lt;placeholder&gt; still in the steps (its inner text), in order, each once. A string that holds a JSON
    /// object (the action parameters of SkyrimNetApi.ExecuteAction) is looked into.</summary>
    public static List<string> Placeholders(JsonNode? steps)
    {
        var found = new List<string>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o: foreach (var (_, v) in o) Walk(v); break;
                case JsonArray a: foreach (var v in a) Walk(v); break;
                case JsonValue v when v.TryGetValue<string>(out var s):
                    if (Nested(s) is { } inner) Walk(inner);
                    else foreach (Match m in Placeholder.Matches(s)) if (!found.Contains(m.Groups[1].Value)) found.Add(m.Groups[1].Value);
                    break;
            }
        }
        Walk(steps);
        return found;
    }

    /// <summary>A copy of the steps with the placeholders filled. A value's key is a placeholder's text ("speaker FormID", or
    /// its first word: "speaker"), or an action parameter's name (it fills that parameter's placeholder). Angle brackets
    /// around a key are allowed. Placeholders without a value stay.</summary>
    public static JsonArray Fill(JsonArray steps, IReadOnlyDictionary<string, string> values)
    {
        var keys = values.ToDictionary(kv => kv.Key.Trim().TrimStart('<').TrimEnd('>').Trim(), kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        string? Lookup(string inner)
        {
            if (keys.TryGetValue(inner, out var v)) return v;
            foreach (var (k, val) in keys)
                if (inner.StartsWith(k + " ", StringComparison.OrdinalIgnoreCase) || inner.StartsWith(k + ":", StringComparison.OrdinalIgnoreCase)) return val;
            return null;
        }
        string Text(string s) => Placeholder.Replace(s, m => Lookup(m.Groups[1].Value) ?? m.Value);
        JsonNode? Walk(JsonNode? n, bool byName)
        {
            switch (n)
            {
                case JsonObject o:
                {
                    var copy = new JsonObject();
                    foreach (var (k, v) in o)
                        copy[k] = byName && v is JsonValue pv && pv.TryGetValue<string>(out var ps) && Placeholder.Match(ps) is { Success: true } pm
                                  && pm.Length == ps.Length && keys.TryGetValue(k, out var byParam)
                            ? byParam : Walk(v, false);
                    return copy;
                }
                case JsonArray a: return new JsonArray(a.Select(v => Walk(v, false)).ToArray());
                case JsonValue v when v.TryGetValue<string>(out var s):
                    // a JSON object inside a string: filled as JSON and written back, so a value is escaped as JSON
                    return Nested(s) is { } inner ? Walk(inner, true)!.ToJsonString() : Text(s);
                default: return n?.DeepClone();
            }
        }
        return (JsonArray)Walk(steps, false)!;
    }

    private static JsonObject? Nested(string s)
    {
        if (!s.TrimStart().StartsWith('{')) return null;
        try { return JsonNode.Parse(s) as JsonObject; } catch (JsonException) { return null; }
    }

    /// <summary>What one step does, in a few words ("papyrus SkyrimNetApi.ExecuteAction", "wait for postLoadGame").</summary>
    public static string Describe(JsonNode? step)
    {
        if (step is not JsonObject o) return "?";
        if (o["tool"] is JsonValue t && t.TryGetValue<string>(out var tool))
        {
            var a = o["args"] as JsonObject;
            string? S(string k) => a?[k] is JsonValue x && x.TryGetValue<string>(out var s) ? s : null;
            var detail = tool switch
            {
                "papyrus" => $"{S("script")}.{S("function")}",
                "game" => $"{S("action")} {S("name")}".Trim(),
                "console" => S("command"),
                "capture" => S("checkpointId") ?? S("kind"),
                _ => S("action") ?? S("kind"),
            };
            return detail is { Length: > 0 } ? $"{tool} {detail}" : tool;
        }
        if (o["waitFor"] != null) return $"wait for {o["waitFor"]}";
        if (o["waitUntil"] != null) return $"wait until {o["waitUntil"]}";
        if (o["wait"] != null) return $"wait {o["wait"]} ms";
        return "step";
    }

    /// <summary>The live values for the two placeholders the game knows: &lt;speaker FormID&gt; = the reference picked in the
    /// console (click an NPC with the console open), &lt;now + 1&gt; = the game hour after the current one. Only reads.</summary>
    public static Dictionary<string, string> LiveValues(DevBenchClient c, IEnumerable<string> wanted)
    {
        var d = new Dictionary<string, string>();
        foreach (var w in wanted)
            if (w.Equals("speaker FormID", StringComparison.OrdinalIgnoreCase))
            {
                var r = c.Tool("inspect", new JsonObject { ["kind"] = "refs", ["selected"] = true }, TimeSpan.FromSeconds(15));
                if (r.Ok && FirstFormId(r.Body) is { } id) d[w] = id;
            }
            else if (w.Equals("now + 1", StringComparison.OrdinalIgnoreCase))
            {
                var r = c.Tool("papyrus", new JsonObject { ["action"] = "call", ["script"] = "Utility", ["function"] = "GetCurrentGameTime", ["args"] = new JsonArray() },
                    TimeSpan.FromSeconds(20));
                if (r.Ok && r.Body?["returned"] is JsonValue v && v.TryGetValue<double>(out var days))
                    d[w] = (((days - Math.Floor(days)) * 24 + 1) % 24).ToString("0.##", CultureInfo.InvariantCulture);
            }
        return d;
    }

    private static string? FirstFormId(JsonNode? n) => n switch
    {
        JsonObject o when o["formId"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 => s,
        JsonObject o => o.Select(kv => FirstFormId(kv.Value)).FirstOrDefault(x => x != null),
        JsonArray a => a.Select(FirstFormId).FirstOrDefault(x => x != null),
        _ => null,
    };

    // ---------- running a scenario ----------

    private static readonly string[] Finished = ["done", "finished", "completed", "complete", "failed", "error", "cancelled", "canceled", "aborted", "stopped"];

    /// <summary>Runs the filled steps with DevBench's `scenario` tool (async, then `status` polled), reporting each step as
    /// it ends. Stops waiting at <paramref name="wait"/> or when <paramref name="stop"/> says so; DevBench has no documented
    /// way to stop a scenario, so the run then goes on in the game and the outcome says that.</summary>
    public static DevBenchRun Run(DevBenchClient c, DevBenchRun run, JsonArray steps, TimeSpan wait, Func<bool> stop,
        Action<DevBenchStep> stepDone, TimeSpan? poll = null)
    {
        run.Port = c.Port;
        run.Total = steps.Count;
        var start = c.Tool("scenario", new JsonObject { ["action"] = "run", ["async"] = true, ["steps"] = steps.DeepClone() }, TimeSpan.FromSeconds(60));
        if (start.Status == 409) return End(run, "busy", start.Error ?? "DevBench runs another scenario");
        if (!start.Ok || start.Body?["runId"] == null && start.Body?["results"] == null && start.Body?["result"] == null)
            return End(run, "refused", start.Error ?? DevBenchClient.Reason(start.Body) ?? "no answer");
        run.RunId = start.Body?["runId"]?.ToString();
        var clock = Stopwatch.StartNew();
        // an older DevBench that ran the steps at once and answered with the transcript
        if (run.RunId == null) return Read(run, start.Body!, steps, stepDone, final: true);
        while (true)
        {
            Thread.Sleep(poll ?? TimeSpan.FromSeconds(1));
            var st = c.Tool("scenario", new JsonObject { ["action"] = "status", ["runId"] = start.Body!["runId"]!.DeepClone(), ["verbose"] = true }, TimeSpan.FromSeconds(30));
            if (st.Ok && st.Body != null && Read(run, st.Body, steps, stepDone, final: false) is { Outcome.Length: > 0 } done) return done;
            if (stop()) return End(run, "stopped", $"stopped by you after {run.StepsRun} of {run.Total} steps; DevBench may still finish the rest in the game");
            if (clock.Elapsed > wait)
                return End(run, "timeout", $"no end after {wait.TotalSeconds:0} s ({run.StepsRun} of {run.Total} steps); the run may still go on in the game");
        }
    }

    private static DevBenchRun Read(DevBenchRun run, JsonNode body, JsonArray steps, Action<DevBenchStep> stepDone, bool final)
    {
        // `status` nests the run under "result" (dbharness.unwrap); `run` answers with it at the top
        var inner = body["result"] as JsonObject ?? body as JsonObject ?? [];
        var results = inner["results"] as JsonArray ?? body["results"] as JsonArray ?? [];
        foreach (var r in results.OfType<JsonObject>())
        {
            var index = r["index"] is JsonValue iv && iv.TryGetValue<int>(out var i) ? i : run.Steps.Count;
            if (run.Steps.Any(s => s.Index == index)) continue;
            var step = new DevBenchStep
            {
                Index = index,
                What = Describe(index >= 0 && index < steps.Count ? steps[index] : null),
                Ok = r["ok"] is not JsonValue okNode || !okNode.TryGetValue<bool>(out var okv) || okv,
                Error = DevBenchClient.Reason(r) ?? DevBenchClient.Reason(r["result"]),
                Ms = r["elapsedMs"] is JsonValue ms && ms.TryGetValue<long>(out var m) ? m : r["ms"] is JsonValue ms2 && ms2.TryGetValue<long>(out var m2) ? m2 : null,
            };
            if (step.Ok) step.Error = null;
            run.Steps.Add(step);
            stepDone(step);
        }
        run.StepsRun = run.Steps.Count;
        bool Flag(string k) => body[k] is JsonValue v && v.TryGetValue<bool>(out var b) && b || inner[k] is JsonValue w && w.TryGetValue<bool>(out var c) && c;
        bool Not(string k) => body[k] is JsonValue v && v.TryGetValue<bool>(out var b) && !b || inner[k] is JsonValue w && w.TryGetValue<bool>(out var c) && !c;
        string? State(JsonNode? n) => n?["state"] is JsonValue s && s.TryGetValue<string>(out var t) ? t : n?["status"] is JsonValue s2 && s2.TryGetValue<string>(out var t2) ? t2 : null;
        var failed = run.Steps.FirstOrDefault(s => !s.Ok);
        // DevBench 1.35+ says "done" itself: then only it (and the state words) end the waiting, so a status that lists a
        // step not finished yet, or an aborted run's remaining steps, does not end it early (Grok p326). The step count
        // and the failed step decide only for an answer without a "done" field.
        var saysDone = body["done"] is JsonValue || inner["done"] is JsonValue;
        var done = final || Flag("done") || Flag("finished") || Not("running")
                   || Finished.Contains(State(body)?.ToLowerInvariant()) || Finished.Contains(State(inner)?.ToLowerInvariant())
                   || !saysDone && (run.StepsRun >= run.Total || failed != null);
        if (!done) return run;
        // the finished answer has "ok" at the top ({done:true, ok, result}); an older one inside the result
        var okAt = inner["ok"] as JsonValue ?? body["ok"] as JsonValue;
        var ok = okAt != null && okAt.TryGetValue<bool>(out var allOk) ? allOk && failed == null : failed == null && run.StepsRun >= run.Total;
        if (ok) return End(run, "ran", null);
        return End(run, "step-failed", failed != null ? $"step {failed.Index + 1} of {run.Total} ({failed.What}): {failed.Error ?? "failed"}"
            : DevBenchClient.Reason(inner) ?? $"{run.StepsRun} of {run.Total} steps ran");
    }

    private static DevBenchRun End(DevBenchRun run, string outcome, string? error)
    {
        run.Outcome = outcome;
        run.Ok = outcome == "ran";
        run.Error = error;
        run.Finished = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        return run;
    }
}
