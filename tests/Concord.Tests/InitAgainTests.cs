using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>'concord init' on the list that was used last: it names its list itself, so the guard of the remembered list is not for it.</summary>
public static class InitAgainTests
{
    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    /// <summary>A PC whose last used list is that of the profile Test in this Mod Organizer, made by an older Concord.</summary>
    private static void LastUsed(Action<Sandbox, string, string> body)
    {
        using var sb = new Sandbox();
        var home = Path.Combine(sb.Root, "pc");
        Directory.CreateDirectory(Path.Combine(home, "Concord"));
        var keep = new[] { "LOCALAPPDATA", "CONCORD_WORKSPACE", "CONCORD_OFFLINE" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", home);
            Environment.SetEnvironmentVariable("CONCORD_WORKSPACE", null);
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
            var ws = Workspace.Init(new Instance(sb.Root), "Test").Root;
            File.WriteAllText(Path.Combine(home, "Concord", "last-workspace.txt"), ws);
            File.WriteAllText(Path.Combine(ws, "README.txt"), "Concord workspace for MO2 profile 'Test'.\nold text\n");
            body(sb, ws, home);
        }
        finally { foreach (var (k, v) in keep) Environment.SetEnvironmentVariable(k, v); }
    }

    [Test]
    public static void Init_runs_again_on_the_list_used_last() => LastUsed((sb, ws, _) =>
    {
        var (code, text) = Cli("init", "--instance", sb.Root, "--profile", "Test");
        Assert.False(text.Contains("nothing was written"), "init names its list itself: " + text);
        Assert.True(code is 0 or 2, text);
        Assert.False(File.ReadAllText(Path.Combine(ws, "README.txt")).Contains("old text"), "and renews it");
        // every other writer still has to name it
        (code, text) = Cli("ignore", "add", "Config Mod");
        Assert.True(code == 1 && text.Contains("which workspace?") && !File.Exists(Path.Combine(ws, "ignore.txt")), "refused: " + text);
    });

    [Test]
    public static void Init_through_the_AI_server_runs_again_on_the_list_used_last() => LastUsed((sb, ws, home) =>
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "concord.exe"), "mcp")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false), StandardOutputEncoding = new System.Text.UTF8Encoding(false),
        };
        using var answers = new System.Collections.Concurrent.BlockingCollection<string>();
        using var p = System.Diagnostics.Process.Start(psi)!;
        try
        {
            p.OutputDataReceived += (_, e) => { if (e.Data != null && JsonNode.Parse(e.Data) is JsonObject o && o["id"] != null) answers.Add(e.Data); };
            p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            void Send(JsonObject m) { m["jsonrpc"] = "2.0"; p.StandardInput.Write(m.ToJsonString() + "\n"); p.StandardInput.Flush(); }
            string Call(int id, JsonObject a)
            {
                Send(new JsonObject { ["id"] = id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "concord_workspace", ["arguments"] = a } });
                Assert.True(answers.TryTake(out var said, TimeSpan.FromSeconds(60)), "an answer in 60 s");
                return said!;
            }
            Send(new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } } });
            Assert.True(answers.TryTake(out _, TimeSpan.FromSeconds(60)), "started");
            Send(new JsonObject { ["method"] = "notifications/initialized" });
            Assert.Contains("which workspace?", Call(2, new JsonObject { ["action"] = "ignore add", ["mods"] = new JsonArray("Config Mod") }), "a writer still needs a name");
            var made = Call(3, new JsonObject { ["action"] = "init", ["instance"] = sb.Root, ["profile"] = "Test" });
            Assert.False(made.Contains("nothing was written") || made.Contains("\"isError\":true"), made);
            Assert.False(File.ReadAllText(Path.Combine(ws, "README.txt")).Contains("old text"), "renewed: " + made);
        }
        finally
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            p.WaitForExit(5000);
        }
    });
}
