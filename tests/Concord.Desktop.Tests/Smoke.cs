using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Concord.Desktop.Tests.exe smoke PATH\concord.exe: the bridge against a real concord.exe on a scratch MO2
/// folder and workspace. Read-only commands only, every one with --workspace; the real CLI default
/// (%LOCALAPPDATA%\Concord\last-workspace.txt) is compared byte for byte before and after (MVP_PLAN test 15). The window's
/// settings go to a scratch file. Prints one line per step and "smoke ok" or the failures.</summary>
public static class Smoke
{
    public static int Run(string[] args)
    {
        if (args.Length != 1 || !File.Exists(args[0])) { Console.WriteLine("usage: Concord.Desktop.Tests smoke PATH\\concord.exe"); return 2; }
        var exe = Path.GetFullPath(args[0]);
        var last = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Concord", "last-workspace.txt");
        var before = File.Exists(last) ? File.ReadAllBytes(last) : null;
        var failures = 0;
        void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) failures++; }
        // every concord.exe the bridge starts gets a scratch LOCALAPPDATA: the window's setup init (--default-if-none,
        // Grok p402 (a)) writes the default when there is none, and that must never be this PC's real one
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Temp.Dir("smoke-lad"));
        try { RunAsync(exe, Check).GetAwaiter().GetResult(); }
        catch (Exception e) { Check(false, "smoke threw: " + e); }
        var after = File.Exists(last) ? File.ReadAllBytes(last) : null;
        Check(before == null ? after == null : after != null && before.AsSpan().SequenceEqual(after), $"last-workspace.txt unchanged byte for byte ({before?.Length ?? 0} bytes)");
        Console.WriteLine(failures == 0 ? "smoke ok" : $"smoke: {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    private static async Task RunAsync(string exe, Action<bool, string> check)
    {
        var ui = new FakeUi();
        var settings = Path.Combine(Temp.Dir("smoke-gui"), "settings.json");
        using var host = new BridgeHost(new BridgeOptions { ConcordExe = exe, SettingsPath = settings }, ui);
        async Task<JsonObject> Ask(string type, JsonObject? f = null) => Json.Parse(await host.HandleAsync(Json.Req(type, f)));
        async Task<JsonObject> Run(params string[] a)
        {
            var r = await Ask("run", new JsonObject { ["args"] = Json.Arr(a) });
            if (!Json.Ok(r)) return r;
            var id = r["data"]!["runId"]!.GetValue<string>();
            return await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == id, 180);
        }

        var hello = await Ask("hello");
        var version = hello["data"]?["concord"]?["version"]?.GetValue<string>();
        check(version != null, $"hello: concord {version}, capabilities [{string.Join(",", hello["data"]?["capabilities"]?.AsArray().Select(c => c!.GetValue<string>()) ?? [])}]");

        var help = await Run("help");
        check(help["data"]?["outcome"]?.GetValue<string>() == "ok", "help: exit " + help["data"]?["code"]);
        check(ui.Events("run.output").Count > 20, $"help: {ui.Events("run.output").Count} lines read");

        // a scratch MO2 and its workspace, made by a concord.exe whose LOCALAPPDATA is a scratch folder too: init's
        // last-workspace.txt lands there, never in the real one
        var inst = Fake.Instance("Smoke ü");
        var scratchHome = Temp.Dir("smoke-home");
        var choice = WorkspaceChoice.For(inst, "Smoke ü");
        var init = new ConcordRunner(exe).Start(["init", "--instance", inst, "--profile", "Smoke ü", "--workspace", choice.Root],
            new Dictionary<string, string?> { ["LOCALAPPDATA"] = scratchHome, ["CONCORD_OFFLINE"] = "1", ["CONCORD_WORKSPACE"] = null }, null, _ => { });
        var ir = await init.Completion;
        check(File.Exists(Path.Combine(choice.Root, "workspace.json")), $"scratch workspace made (init exit {ir.Code}: {ir.ErrorLine})");

        var use = await Ask("workspace.use", new JsonObject { ["instance"] = inst, ["profile"] = "Smoke ü" });
        check(Json.Ok(use), "workspace.use");
        ui.Posted.Clear();
        var status = await Run("status");
        var argv = ui.Events("run.started").SingleOrDefault()?["data"]?["argv"]?.AsArray().Select(a => a!.GetValue<string>()).ToList() ?? [];
        check(argv.Contains("--workspace") && argv.Contains(choice.Root), "status ran with --workspace " + choice.Root);
        check(status["data"]?["outcome"]?.GetValue<string>() is "ok" or "warnings", $"status: {status["data"]?["outcome"]} (exit {status["data"]?["code"]}) {status["data"]?["errorLine"]}");
        check(ui.Events("run.output").Any(e => e["data"]!["line"]!.GetValue<string>().Contains("Smoke ü")), "non-ASCII profile name came back intact over the pipe");

        var list = await Ask("list", new JsonObject { ["path"] = "" });
        check(Json.Ok(list), "list the workspace: " + string.Join(",", list["data"]?.AsArray().Select(e => e!["name"]!.GetValue<string>()) ?? []));
        var cfg = await Ask("read", new JsonObject { ["path"] = "workspace.json" });
        check(cfg["data"]?["json"]?["Profile"]?.GetValue<string>() == "Smoke ü" || cfg["data"]?["json"]?["profile"]?.GetValue<string>() == "Smoke ü", "read workspace.json");

        var sel = await Ask("mo2.selectedProfile");
        check(sel["data"]?["profile"]?.GetValue<string>() == "Smoke ü", "mo2.selectedProfile through the Concord.Core.dll beside concord.exe: " + Json.Text(sel["data"] ?? sel["error"]));

        // the guards against this concord.exe as it is (no M18, no M17 yet): refused, not run
        var initRefused = await Ask("run", new JsonObject { ["args"] = Json.Arr("init") });
        check(Json.Code(initRefused) == "cli-too-old" || Json.Ok(initRefused) && hello["data"]!["capabilities"]!.AsArray().Any(c => c!.GetValue<string>() == Capability.InitNoDefault),
            "init without --no-default support is refused: " + Json.Text(initRefused));
        if (Json.Ok(initRefused) && hello["data"]!["capabilities"]!.AsArray().Any(c => c!.GetValue<string>() == Capability.InitDefaultIfNone))
        {
            var initId = initRefused["data"]!["runId"]!.GetValue<string>();
            await ui.WaitFor("run.exit", e => e["data"]!["runId"]!.GetValue<string>() == initId, 180);
            var lad = Environment.GetEnvironmentVariable("LOCALAPPDATA")!;
            var made = Path.Combine(lad, "Concord", "last-workspace.txt");
            check(File.Exists(made) && File.ReadAllText(made).Trim().Equals(choice.Root, StringComparison.OrdinalIgnoreCase),
                "the setup init made its list the default where there was none (scratch LOCALAPPDATA)");
        }
        var extract = await Ask("run", new JsonObject { ["args"] = Json.Arr("extract") });
        check(Json.Code(extract) == "cli-too-old" || hello["data"]!["capabilities"]!.AsArray().Any(c => c!.GetValue<string>() == Capability.Offline),
            "extract with Internet = Ask and no M17 is refused: " + Json.Text(extract));
        check(Directory.GetFiles(scratchHome, "last-workspace.txt", SearchOption.AllDirectories).Length == 1, "the scratch init wrote its default into the scratch folder");
    }
}
