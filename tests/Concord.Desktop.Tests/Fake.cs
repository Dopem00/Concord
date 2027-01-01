using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>This test exe as a fake concord.exe: CONCORD_FAKE names what it does. --version, capabilities and instances
/// --check answer as the CLI contract says (GAPS.md), whatever the mode.</summary>
public static class Fake
{
    public const string ModeVar = "CONCORD_FAKE";
    public const string ArgVar = "CONCORD_FAKE_ARG";
    public const string CapsVar = "CONCORD_FAKE_CAPS";

    public static string Exe => Path.Combine(AppContext.BaseDirectory, "Concord.Desktop.Tests.exe");

    public static int Run(string mode, string[] args)
    {
        var arg = Environment.GetEnvironmentVariable(ArgVar);
        if (args is ["--version", ..]) { Console.WriteLine("Concord 9.9.9 (fake)"); return 0; }
        if (args is ["capabilities", ..])
        {
            if (Environment.GetEnvironmentVariable(CapsVar) is not { } caps) { Console.Error.WriteLine("error: unknown command 'capabilities' - 'concord help' lists them"); return 1; }
            Console.WriteLine(new JsonObject { ["capabilities"] = new JsonArray(caps.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(c => (JsonNode)c!).ToArray()) }.ToJsonString());
            return 0;
        }
        if (args is ["instances", "--check", var path, ..]) { Console.WriteLine(Check(path).ToJsonString()); return 0; }
        var workspace = args.SkipWhile(a => a != "--workspace").Skip(1).FirstOrDefault();
        switch (mode)
        {
            case "echo":
                Console.WriteLine(new JsonObject
                {
                    ["args"] = new JsonArray(args.Select(a => (JsonNode)a!).ToArray()),
                    ["cwd"] = Environment.CurrentDirectory,
                    ["env"] = new JsonObject
                    {
                        ["CONCORD_OFFLINE"] = Environment.GetEnvironmentVariable("CONCORD_OFFLINE"),
                        ["CONCORD_HOUSECARL"] = Environment.GetEnvironmentVariable("CONCORD_HOUSECARL"),
                        ["HouseCarl__Mo2InstanceDir"] = Environment.GetEnvironmentVariable("HouseCarl__Mo2InstanceDir"),
                        ["CONCORD_WORKSPACE"] = Environment.GetEnvironmentVariable("CONCORD_WORKSPACE"),
                        ["CONCORD_HC_WAIT_S"] = Environment.GetEnvironmentVariable("CONCORD_HC_WAIT_S"),
                        ["CONCORD_UTF8"] = Environment.GetEnvironmentVariable("CONCORD_UTF8"),
                    },
                }.ToJsonString());
                return 0;
            case "progress":
                var code = int.Parse(arg ?? "0");
                Console.Error.WriteLine("""{"step":"records","done":1,"total":3,"elapsed_s":0.5}""");
                Console.Error.WriteLine("""{"step":"records","done":3,"total":3,"elapsed_s":1.0}""");
                Console.Error.WriteLine("[    2.0s] hccheck: 10/40 plugins");
                Console.WriteLine("result line");
                if (code == 1) Console.Error.WriteLine("error: something failed here");
                return code;
            case "jsonl":
                // the real CLI's --progress jsonl (lane B, M3): every stderr line a JSON object; error: lines plain
                Console.Error.WriteLine("""{"event":"start","step":"extract","pid":1}""");
                Console.Error.WriteLine("""{"step":"extract","line":"translations: 12 keys; scripts known: 3","elapsed_s":0.1}""");
                Console.Error.WriteLine("""{"step":"extract","line":"extracted 2/4 mods","elapsed_s":0.4,"done":2,"total":4}""");
                Console.Error.WriteLine("""{"step":"extract","what":"mods","done":4,"total":4,"elapsed_s":0.9}""");
                Console.Error.WriteLine("stopped: the cancel file asked this command to stop");
                Console.Error.WriteLine("""{"event":"end","step":"extract","exit":4,"elapsed_s":1.0}""");
                return 4;
            case "nosaves":
                // saves with no .ess (Grok p338 note 2): the message, and the end event names it by key
                Console.Error.WriteLine("""{"event":"start","step":"saves","pid":1}""");
                Console.Error.WriteLine("error: something worded otherwise in a later release");
                Console.Error.WriteLine("""{"event":"end","step":"saves","exit":1,"elapsed_s":0.1,"error":"no-saves"}""");
                return 1;
            case "lockmsg":
                Console.Error.WriteLine("waiting for another Concord command that writes this workspace to finish: concord extract (pid 1)");
                Console.Error.WriteLine("error: another Concord command has been writing this workspace for 30 min (concord extract) (state\\.write.lock in X); let it finish or stop it, then run this again");
                return 1;
            case "nodotnet":
                // the .NET apphost without its runtime: its own text on stderr, a host status code (FrameworkMissingFailure)
                Console.Error.WriteLine("You must install or update .NET to run this application.");
                Console.Error.WriteLine("");
                Console.Error.WriteLine("Framework: 'Microsoft.NETCore.App', version '10.0.0' (x64)");
                Console.Error.WriteLine("https://aka.ms/dotnet-core-applaunch?framework=Microsoft.NETCore.App&framework_version=10.0.0");
                return unchecked((int)0x80008096);
            case "flood":
                // 10 MB on each stream, interleaved: a reader of only one would fill the other's pipe and hang
                var chunk = new string('x', 1000);
                for (var i = 0; i < 10_000; i++) { Console.Out.WriteLine(chunk); Console.Error.WriteLine(chunk); }
                return 0;
            case "cancel":
                // M15 as designed: ends between items once gui\cancel exists
                var cancel = CancelFile.PathFor(workspace)!;
                for (var i = 0; i < 600; i++)
                {
                    if (Named(cancel)) { Console.Error.WriteLine("stopped: cancel file seen"); return 4; }
                    Thread.Sleep(50);
                }
                return 0;
            case "ignore":
                // a concord.exe without M15 that also started a child (houseCARL): only the tree kill ends both
                var child = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, Environment = { [ModeVar] = "sleep" } })!;
                File.WriteAllText(arg!, $"{Environment.ProcessId}\n{child.Id}\n");
                Thread.Sleep(TimeSpan.FromMinutes(5));
                return 0;
            case "sleep":
                Thread.Sleep(TimeSpan.FromMinutes(5));
                return 0;
            case "read":
                // a command that only reads and takes its time: ARG is "milliseconds|folder", one file there says when it ran
                var (ms, notes) = (int.Parse(arg!.Split('|')[0]), arg.Split('|')[1]);
                var began = DateTime.UtcNow.Ticks;
                Thread.Sleep(ms);
                File.WriteAllText(Path.Combine(notes, $"{Environment.ProcessId}.txt"), $"{args[0]}|{began}|{DateTime.UtcNow.Ticks}");
                Console.WriteLine("answer " + args[0]);
                return 0;
            case "slowwrite":
                // a check that outlives its window: keeps writing to the (closed) pipes, then writes its result file
                for (var i = 0; i < 15; i++) { Console.WriteLine($"line {i}"); Console.Error.WriteLine($"[{i * 0.2,7:F1}s] step: {i}/15 items"); Thread.Sleep(200); }
                File.WriteAllText(arg!, "finished");
                return 0;
            case "host":
                // the window: starts a check through the real runner, then is gone at once
                var r = new ConcordRunner(Exe);
                var h = r.Start([], new Dictionary<string, string?> { [ModeVar] = "slowwrite", [ArgVar] = arg }, null, _ => { });
                Console.WriteLine(h.Pid);
                Environment.Exit(0);
                return 0;
            default:
                Console.Error.WriteLine($"error: fake mode '{mode}' unknown");
                return 1;
        }
    }

    /// <summary>The cancel file is there and names this process, as the real Concord reads it.</summary>
    private static bool Named(string file)
    {
        try { return File.ReadAllLines(file).Contains($"pid {Environment.ProcessId}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A small stand-in for M21: enough verdicts for the host's routing (ok, inside-mo2, no-profiles, not-mo2).</summary>
    public static JsonObject Check(string path)
    {
        var full = Path.GetFullPath(path);
        JsonObject V(string verdict, string? use = null) => new() { ["path"] = full, ["verdict"] = verdict, ["use"] = use, ["profiles"] = new JsonArray(), ["used_by"] = new JsonArray() };
        if (File.Exists(Path.Combine(full, "ModOrganizer.ini")))
            return Directory.Exists(Path.Combine(full, "profiles")) && Directory.GetDirectories(Path.Combine(full, "profiles")).Length > 0 ? V("ok") : V("no-profiles");
        var parent = Path.GetDirectoryName(full);
        if (parent != null && File.Exists(Path.Combine(parent, "ModOrganizer.ini"))) return V("inside-mo2", parent);
        return V("not-mo2");
    }

    /// <summary>A minimal MO2 instance folder.</summary>
    public static string Instance(string profile = "Test", bool withProfiles = true)
    {
        var dir = Temp.Dir("mo2");
        var game = Directory.CreateDirectory(Path.Combine(dir, "game", "Data")).Parent!.FullName;
        File.WriteAllText(Path.Combine(dir, "ModOrganizer.ini"), $"[General]\ngameName=Skyrim Special Edition\ngamePath={game.Replace('\\', '/')}\nselected_profile={profile}\n");
        Directory.CreateDirectory(Path.Combine(dir, "mods"));
        if (withProfiles)
        {
            var p = Directory.CreateDirectory(Path.Combine(dir, "profiles", profile)).FullName;
            File.WriteAllText(Path.Combine(p, "modlist.txt"), "");
            File.WriteAllText(Path.Combine(p, "plugins.txt"), "");
        }
        return dir;
    }
}

/// <summary>The window's native side, recorded.</summary>
public sealed class FakeUi : IHostUi
{
    public readonly List<JsonObject> Posted = [];
    public string? FolderAnswer;
    public string? FileAnswer;
    public readonly List<string> Opened = [];
    /// <summary>Called for each event in the moment the window sends it.</summary>
    public Action<JsonObject>? Sent;

    public void Post(string json)
    {
        var e = (JsonObject)JsonNode.Parse(json)!;
        Sent?.Invoke(e);
        lock (Posted) Posted.Add(e);
    }

    public List<JsonObject> Events(string name)
    {
        lock (Posted) return Posted.Where(p => p["event"]?.GetValue<string>() == name).ToList();
    }

    /// <summary>Waits until an event matching the test arrives. The limit is for an event that never comes, not for speed: on a
    /// full PC a program of 3 seconds once needed more than 60.</summary>
    public async Task<JsonObject> WaitFor(string name, Func<JsonObject, bool>? match = null, int seconds = 240)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (Events(name).FirstOrDefault(e => match == null || match(e)) is { } hit) return hit;
            await Task.Delay(50);
        }
        lock (Posted) throw new AssertException($"no '{name}' event within {seconds} s. What came: {string.Join(" | ", Posted.TakeLast(12).Select(e => e.ToJsonString() is var t && t.Length > 200 ? t[..200] : e.ToJsonString()))}");
    }

    public Task<string?> PickFolderAsync(string title) => Task.FromResult(FolderAnswer);
    public Task<string?> PickFileAsync(string title, string fileName) => Task.FromResult(FileAnswer);
    public void OpenExternal(Uri url) => Opened.Add(url.AbsoluteUri);
    public void OpenPath(string fullPath, bool folder) => Opened.Add((folder ? "folder:" : "file:") + fullPath);
    public int Closed;
    public void CloseWindow() => Closed++;
}

/// <summary>An IConcordCli with fixed answers.</summary>
public sealed class FakeCli(params string[] caps) : IConcordCli
{
    public readonly List<string> Checked = [];
    public Task<string?> VersionAsync() => Task.FromResult<string?>("9.9.9");
    public Task<IReadOnlySet<string>> CapabilitiesAsync() => Task.FromResult<IReadOnlySet<string>>(caps.ToHashSet());
    public Task<FolderVerdict> CheckFolderAsync(string path)
    {
        Checked.Add(path);
        return Task.FromResult(FolderVerdict.Parse(Fake.Check(path).ToJsonString()));
    }

    /// <summary>The game logs folder the fake CLI remembers (tools set logs), and the one it "detects".</summary>
    public string? LogsSet;
    public string LogsDetected = @"C:\Users\you\Documents\My Games\Skyrim Special Edition";
    public readonly List<string?> LogsAsked = [];
    public Task<JsonObject> LogsWhereAsync(string? workspaceRoot)
    {
        LogsAsked.Add(workspaceRoot);
        return Task.FromResult(new JsonObject
        {
            ["my_games"] = LogsSet ?? LogsDetected, ["source"] = LogsSet != null ? "setting" : "detected", ["setting"] = LogsSet,
            ["why"] = LogsSet != null ? "the folder you set" : "the game's logs are here", ["missing"] = new JsonArray(),
        });
    }
    public Task SetLogsAsync(string dir) { LogsSet = dir; return Task.CompletedTask; }
    public Task ResetLogsAsync() { LogsSet = null; return Task.CompletedTask; }

    /// <summary>The tools the fake CLI remembers (tools set / forget); a path in RefuseTools is refused as the CLI does.</summary>
    public readonly Dictionary<string, string> ToolsSet = [];
    public readonly HashSet<string> RefuseTools = [];
    public Task SetToolAsync(string tool, string path)
    {
        if (RefuseTools.Contains(path)) throw new BridgeError("wrong-file", $"no {tool} program at {path}");
        ToolsSet[tool] = path;
        return Task.CompletedTask;
    }
    public readonly HashSet<string> ToolsOff = [];
    public Task SwitchToolAsync(string tool, bool off) { if (off) ToolsOff.Add(tool); else ToolsOff.Remove(tool); return Task.CompletedTask; }
    public Task ForgetToolAsync(string tool) { ToolsSet.Remove(tool); return Task.CompletedTask; }

    /// <summary>workspace fresh / remove-data: what was asked, how it ends, and what happens meanwhile.</summary>
    public readonly List<string> Own = [];
    public string State = "done";
    public Action? OnDo;
    public int WindowFiles;
    public Task<JsonObject> OwnAsync(string scope, string? root, bool keepUndo, bool decisions, string? token)
    {
        Own.Add($"{(token == null ? "show" : "do")} {scope} {root ?? "-"} undo={keepUndo} decisions={decisions}{(token == null ? "" : " " + token)}");
        if (token == null) return Task.FromResult(new JsonObject { ["scope"] = scope, ["goes"] = new JsonArray(), ["token"] = "T1" });
        OnDo?.Invoke();
        return Task.FromResult(new JsonObject { ["state"] = State, ["message"] = "said by concord", ["left"] = new JsonArray() });
    }
    public void OwnWindowFiles() => WindowFiles++;
}

public static class Json
{
    public static JsonObject Parse(string s) => (JsonObject)JsonNode.Parse(s)!;
    public static string Req(string type, JsonObject? fields = null, string id = "t1")
    {
        var o = new JsonObject { ["v"] = 1, ["id"] = id, ["type"] = type };
        foreach (var (k, v) in fields ?? []) o[k] = v?.DeepClone();
        return o.ToJsonString();
    }
    public static JsonArray Arr(params string[] items) => new(items.Select(i => (JsonNode)i!).ToArray());
    public static bool Ok(JsonObject reply) => reply["ok"]?.GetValue<bool>() == true;
    public static string? Code(JsonObject reply) => reply["error"]?["code"]?.GetValue<string>();
    public static string Text(JsonNode? n) => n?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "null";
}
