using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Desktop.Bridge;

/// <summary>The folder check's answer (M21, DESIGN 4.1 table): `concord instances --check PATH --json`.</summary>
public sealed record FolderVerdict(string Path, string Verdict, string? Use, string? Game, List<string> Profiles, List<string> UsedBy)
{
    /// <summary>The twelve verdicts of DESIGN 4.1 (M21).</summary>
    public static readonly IReadOnlySet<string> Verdicts = new HashSet<string>
    {
        "ok", "inside-mo2", "other-game", "no-profiles", "global-exe", "vortex", "game-folder", "wabbajack-app",
        "not-a-folder", "not-found", "unreadable", "not-mo2",
    };

    public static FolderVerdict Parse(string json)
    {
        JsonObject o;
        try { o = JsonNode.Parse(json) as JsonObject ?? throw new BridgeError("cli-bad-answer", "the folder check did not answer with an object"); }
        catch (JsonException e) { throw new BridgeError("cli-bad-answer", "the folder check's answer is not JSON: " + e.Message); }
        string? S(string k) => o[k]?.GetValueKind() == JsonValueKind.String ? o[k]!.GetValue<string>() : null;
        List<string> L(string k) => o[k] is JsonArray a ? a.Select(n => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : null).OfType<string>().ToList() : [];
        var verdict = S("verdict") ?? throw new BridgeError("cli-bad-answer", "the folder check's answer has no verdict");
        if (!Verdicts.Contains(verdict)) throw new BridgeError("cli-bad-answer", $"the folder check answered an unknown verdict '{verdict}'");
        return new FolderVerdict(S("path") ?? "", verdict, S("use"), S("game"), L("profiles"), L("used_by"));
    }
}

/// <summary>The Concord commands the host itself runs (not the page's): its version, what it supports, the folder check.
/// Behind an interface so tests (and builds of the window ahead of the CLI) use a fake; GAPS.md lists what the real one
/// needs from concord.exe.</summary>
public interface IConcordCli
{
    Task<string?> VersionAsync();
    Task<IReadOnlySet<string>> CapabilitiesAsync();
    Task<FolderVerdict> CheckFolderAsync(string path);
    /// <summary>`concord logs where --json [--workspace ROOT]`: the folder every log reader uses and why.</summary>
    Task<JsonObject> LogsWhereAsync(string? workspaceRoot);
    /// <summary>`concord tools set logs DIR`: remembers the game logs folder for every reader (the CLI's tools.json).</summary>
    Task SetLogsAsync(string dir);
    /// <summary>`concord tools forget logs`: back to the folder Concord finds itself.</summary>
    Task ResetLogsAsync();
    /// <summary>`concord tools set TOOL PATH` (housecarl / resaver): the CLI's own remembered path, the one `setup --json`
    /// reads ("Set by you"). Throws a BridgeError with the CLI's words when PATH holds no such program.</summary>
    Task SetToolAsync(string tool, string path);
    /// <summary>`concord tools forget TOOL`.</summary>
    Task ForgetToolAsync(string tool);

    /// <summary>`concord workspace fresh | remove-data --json`: without a token what goes and what stays, with the token of
    /// that answer it is done.</summary>
    Task<JsonObject> OwnAsync(string scope, string? root, bool keepUndo, bool decisions, string? token);

    /// <summary>After remove-data, as the window closes: the window's own files go once this process has ended.</summary>
    void OwnWindowFiles();
    /// <summary>`concord tools off TOOL` / `tools on TOOL`: the switch "Do not use houseCARL".</summary>
    Task SwitchToolAsync(string tool, bool off);
}

/// <summary>The real one: concord.exe through the runner, with the same rules as every other child.</summary>
public sealed partial class ConcordCli(ConcordRunner runner) : IConcordCli
{
    private IReadOnlySet<string>? _caps;

    [GeneratedRegex(@"^Concord\s+(\S+)")]
    private static partial Regex VersionLine();

    private async Task<(int Code, string Out, string Err)> RunAsync(params string[] argv)
    {
        Interlocked.Increment(ref _asking);
        try { return await RunOneAsync(argv).ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref _asking); }
    }

    /// <summary>This window's own short questions that still run.</summary>
    private int _asking;

    private async Task<(int Code, string Out, string Err)> RunOneAsync(string[] argv)
    {
        var o = new StringBuilder();
        var e = new StringBuilder();
        var env = new Dictionary<string, string?> { ["CONCORD_UTF8"] = "1", ["CONCORD_JSON"] = "line", ["CONCORD_WORKSPACE"] = null, ["CONCORD_OFFLINE"] = "1" };
        var h = runner.Start(argv, env, null, ev =>
        {
            if (ev is RunEvent.Output { Stream: "stdout" } so) lock (o) o.AppendLine(so.Line);
            else if (ev is RunEvent.Output se) lock (e) e.AppendLine(se.Line);
        });
        var r = await h.Completion.ConfigureAwait(false);
        lock (o) lock (e) return (r.Code, o.ToString(), e.ToString());
    }

    public async Task<string?> VersionAsync()
    {
        try
        {
            var (code, output, _) = await RunAsync("--version").ConfigureAwait(false);
            return code == 0 && VersionLine().Match(output.Trim()) is { Success: true } m ? m.Groups[1].Value : null;
        }
        catch (BridgeError) { return null; }
    }

    /// <summary>`concord capabilities --json` -> {"capabilities":["init-no-default",...]} (GAPS G1). A concord.exe without
    /// the command supports none of the additions; the window then refuses only what would break a promise.</summary>
    /// <summary>Asks concord.exe again on the next use (its main files may have been updated while the window was open;
    /// called when the page picks a list).</summary>
    public void ForgetCapabilities() => _caps = null;

    public async Task<IReadOnlySet<string>> CapabilitiesAsync()
    {
        if (_caps != null) return _caps;
        try
        {
            var (code, output, _) = await RunAsync("capabilities", "--json").ConfigureAwait(false);
            if (code == 0 && JsonNode.Parse(output) is JsonObject o && o["capabilities"] is JsonArray a)
                return _caps = a.Select(n => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : null).OfType<string>().ToHashSet();
        }
        catch (Exception e) when (e is JsonException or BridgeError) { }
        // a failed ask (concord.exe busy, missing for a moment, a broken answer) is not kept: the next use asks again, so one
        // bad start does not leave the window thinking the CLI can do nothing until it restarts (review C33). An old
        // concord.exe without the command answers "none" every time: one short process per use.
        return new HashSet<string>();
    }

    public async Task<FolderVerdict> CheckFolderAsync(string path)
    {
        if (!(await CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.InstancesCheck))
            throw new BridgeError("cli-too-old", "this concord.exe cannot check a folder yet; update Concord's main files");
        var (code, output, err) = await RunAsync("instances", "--check", path, "--json").ConfigureAwait(false);
        if (code != 0) throw new BridgeError("cli-failed", err.Trim().Split('\n').FirstOrDefault() ?? $"exit {code}");
        return FolderVerdict.Parse(output);
    }

    private async Task NeedLogsFolder()
    {
        if (!(await CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.LogsFolder))
            throw new BridgeError("cli-too-old", "this concord.exe cannot change where it looks for the game's logs yet; update Concord's main files");
    }

    private static string FirstError(string err, string output, int code) =>
        (err.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0)
         ?? output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? $"exit {code}").Replace("error: ", "");

    public async Task<JsonObject> LogsWhereAsync(string? workspaceRoot)
    {
        await NeedLogsFolder().ConfigureAwait(false);
        var (code, output, err) = workspaceRoot is { Length: > 0 }
            ? await RunAsync("logs", "where", "--json", "--workspace", workspaceRoot).ConfigureAwait(false)
            : await RunAsync("logs", "where", "--json").ConfigureAwait(false);
        if (code != 0) throw new BridgeError("cli-failed", FirstError(err, output, code));
        try { return JsonNode.Parse(output) as JsonObject ?? throw new BridgeError("cli-bad-answer", "logs where did not answer with an object"); }
        catch (JsonException e) { throw new BridgeError("cli-bad-answer", "the logs answer is not JSON: " + e.Message); }
    }

    public async Task SetLogsAsync(string dir)
    {
        await NeedLogsFolder().ConfigureAwait(false);
        var (code, output, err) = await RunAsync("tools", "set", "logs", dir).ConfigureAwait(false);
        if (code != 0) throw new BridgeError("not-found", FirstError(err, output, code));
    }

    public async Task ResetLogsAsync()
    {
        await NeedLogsFolder().ConfigureAwait(false);
        var (code, output, err) = await RunAsync("tools", "forget", "logs").ConfigureAwait(false);
        if (code != 0) throw new BridgeError("cli-failed", FirstError(err, output, code));
    }

    public async Task SetToolAsync(string tool, string path)
    {
        var (code, output, err) = await RunAsync("tools", "set", tool, path).ConfigureAwait(false);
        if (code != 0) throw new BridgeError("wrong-file", FirstError(err, output, code));
    }

    public async Task SwitchToolAsync(string tool, bool off)
    {
        var (code, output, err) = await RunAsync("tools", off ? "off" : "on", tool).ConfigureAwait(false);
        if (code != 0) throw new BridgeError("cli-failed", FirstError(err, output, code));
    }

    public async Task ForgetToolAsync(string tool)
    {
        var (code, output, err) = await RunAsync("tools", "forget", tool).ConfigureAwait(false);
        if (code != 0) throw new BridgeError("cli-failed", FirstError(err, output, code));
    }

    /// <summary>The command line of OwnAsync; --from-window in both steps, so the token fits.</summary>
    internal static List<string> OwnArgv(string scope, string? root, bool keepUndo, bool decisions, string? token)
    {
        var a = new List<string> { "workspace", scope == "fresh" ? "fresh" : "remove-data", "--json" };
        if (root != null) a.AddRange(["--workspace", root]);
        if (scope != "fresh") a.Add("--from-window");
        else if (decisions) a.Add("--decisions");
        if (!keepUndo) a.Add("--drop-undo");
        if (token != null) a.AddRange(["--yes", "--expect", token]);
        return a;
    }

    public async Task<JsonObject> OwnAsync(string scope, string? root, bool keepUndo, bool decisions, string? token)
    {
        if (!(await CapabilitiesAsync().ConfigureAwait(false)).Contains(Capability.OwnData))
            throw new BridgeError("cli-too-old", "this concord.exe cannot do that yet; update Concord's main files");
        // concord counts every other concord.exe as work: the window's own short questions end first
        for (var i = 0; i < 100 && Volatile.Read(ref _asking) > 0; i++) await Task.Delay(100).ConfigureAwait(false);
        var (code, output, err) = await RunAsync([.. OwnArgv(scope, root, keepUndo, decisions, token)]).ConfigureAwait(false);
        try { if (JsonNode.Parse(output) is JsonObject o) return o; }
        catch (JsonException) { }
        throw new BridgeError("cli-failed", FirstError(err, output, code));
    }

    public void OwnWindowFiles()
    {
        // not through the runner: this one outlives the window and nobody reads what it says
        var psi = new ProcessStartInfo(runner.Exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
        foreach (var a in new[] { "workspace", "remove-data", "--window-files", "--after", Environment.ProcessId.ToString(), "--yes" }) psi.ArgumentList.Add(a);
        psi.Environment.Remove("CONCORD_WORKSPACE");
        try { Process.Start(psi)?.Dispose(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
