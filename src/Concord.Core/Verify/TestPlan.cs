using System.Text;
using Concord.Core.Bridges;
using Concord.Core.Chronicle;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Verify;

/// <summary>The outcome of one in-game test (decisions\tests\&lt;id&gt;.json). Result: passed | failed | blocked (the guards
/// or checks refused, as designed for the situation tested) | partial.</summary>
public sealed class TestRecord
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Result { get; set; } = "";
    public string Date { get; set; } = "";
    public string? Note { get; set; }
    public List<string> Evidence { get; set; } = [];
}

public static class TestRecords
{
    public static string Dir(Workspace ws) => Path.Combine(ws.DecisionsDir, "tests");

    public static List<TestRecord> All(Workspace ws) =>
        Directory.Exists(Dir(ws)) ? Directory.GetFiles(Dir(ws), "*.json").Select(Json.Read<TestRecord>).OfType<TestRecord>().OrderBy(t => t.Id).ToList() : [];

    public static void Save(Workspace ws, TestRecord t)
    {
        Directory.CreateDirectory(Dir(ws));
        Json.Write(Path.Combine(Dir(ws), t.Id + ".json"), t);
    }
}

/// <summary>Stage S11 / M8: in-game test plans run with DevBench (a live-game MCP server Claude drives; it must be switched on
/// for the test and off again after), and the log check that judges them. A bridge is tested through SkyrimNet's own
/// dispatch (SkyrimNetApi.ExecuteAction - the same path the model's choice takes, without the model) and its Papyrus log
/// lines; a Chronicle entry through the instance it opens, the player-status record and what its decorator shows.</summary>
public static class TestPlans
{
    private const string Before =
        "Before: the user switches DevBench's server ON with the game closed (mods\\DevBench\\SKSE\\Plugins\\devbench\\config.json " +
        "\"enabled\": true), starts the game and loads a save they can lose. After: back to \"enabled\": false (its server has no " +
        "authentication; it must not run during normal play).";

    public static string Bridge(BridgeResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Test plan - bridge {r.Spec.Id} ({r.Spec.Title})").AppendLine();
        sb.AppendLine(Before).AppendLine();
        if (!r.Ready) sb.AppendLine($"NOT READY ({r.Status}): {string.Join("; ", r.Errors)} - fix it first.").AppendLine();
        sb.AppendLine($"The situation to set up (the spec's test): {r.Spec.Test ?? "(the spec has no test notes - write them)"}").AppendLine();
        var n = 0;
        foreach (var a in r.Spec.Actions)
        {
            sb.AppendLine($"## {a.Name}");
            sb.AppendLine($"{++n}. `game` save, name `concord-test-{r.Spec.Id}` - the state to return to.");
            sb.AppendLine($"{++n}. Find the speaker: the NPC who would act (crosshair: console `prid` on them, or `inspect` nearby actors); note the reference's FormID.");
            var args = "{}";
            if (a.Params.Count > 0)
                args = "{" + string.Join(", ", a.Params.Select(p => $"\\\"{p.Name}\\\": \\\"<{p.Type}{(p.Options.Count > 0 ? ": " + string.Join(" | ", p.Options.Keys) : "")}>\\\"")) + "}";
            sb.AppendLine($"{++n}. Note the time, then `papyrus` call: script `SkyrimNetApi`, function `ExecuteAction`, args [\"{a.Name}\", {{\"form\": \"<speaker FormID>\"}}, \"{args}\"] " +
                          "(global - no self): SkyrimNet dispatches the action as for the model's choice, without the model. Whether it " +
                          "re-checks eligibility on this path is not documented - note the return value and whether the bridge's line appears; " +
                          "the bridge's own Papyrus guards always run.");
            sb.AppendLine($"{++n}. Wait ~10 s (`wait`), `capture` a screenshot (kind native), read it.");
            sb.AppendLine($"{++n}. `concord test check {r.Spec.Id} --since \"<the time>\"` - it reads the Papyrus log for this bridge's lines.");
            sb.AppendLine($"   - expected: `[Concord bridge {r.Spec.Id}] {a.Name}: done for <name>`, then the target mod's own reaction{(r.Spec.Test != null ? " (see the situation above)" : "")};");
            sb.AppendLine("   - `blocked by guard X` / `blocked: <why>`: the bridge refused - right if the situation breaks that rule, a design question if not;");
            sb.AppendLine("   - no line at all: SkyrimNet did not reach the script (check `concord verify`: action registered? quest and script installed?).");
            foreach (var u in a.Unless) sb.AppendLine($"   - its script check: {u.Why}");
            sb.AppendLine($"{++n}. `game` load `concord-test-{r.Spec.Id}`.");
            sb.AppendLine($"{++n}. Record: `concord test record {r.Spec.Id} passed|failed|blocked|partial --note \"...\"`.").AppendLine();
        }
        return sb.ToString();
    }

    public static string Chronicle(ChronicleResult r)
    {
        var s = r.Spec;
        var sb = new StringBuilder();
        sb.AppendLine($"# Test plan - Chronicle {s.Type} ({s.Title})").AppendLine();
        sb.AppendLine(Before).AppendLine();
        if (!r.Ready) sb.AppendLine($"NOT READY ({r.Status}): {string.Join("; ", r.Errors)} - fix it first.").AppendLine();
        sb.AppendLine($"The situation (the entry's test): {s.Test ?? "(no test notes - write them)"}").AppendLine();
        var n = 0;
        sb.AppendLine($"{++n}. Right after loading: `concord test check chronicle` - expect `[Concord Chronicle] ready (runtime 1, ...)` with this type counted.");
        sb.AppendLine($"{++n}. `game` save `concord-test-{s.Type}`.");
        if (s.StartedBy.Count > 0) sb.AppendLine($"{++n}. Open a chain the way play would: run the bridge test of {string.Join(" / ", s.StartedBy)} (its plan), or let the mod start one itself.");
        else sb.AppendLine($"{++n}. Let the mod start a chain ({s.Start}).");
        sb.AppendLine($"{++n}. Wait one game hour (console `set gamehour to <now+1>` or `wait`), then `concord test check {s.Type} --since \"<the time>\"`: expect `{s.Type}_NNN opened` and, as the stages move, one history entry each.");
        if (s.Status != null)
            sb.AppendLine($"{++n}. `papyrus` call `StorageUtil.GetStringValue` args [None, \"concord.player_status\", \"\"] (global) - expect `{s.Status}` while it is open, `free` after it closes.");
        if (s.Owner != null && s.Roles.GetValueOrDefault(s.Owner)?.Source != "player")
            sb.AppendLine($"{++n}. `papyrus` call `CC_ChronicleDecorators.Chronicle` args [{{\"form\": \"<the {s.Owner}'s FormID>\"}}] (global) - the text the {s.Owner}'s bio shows: the record, who saw it, notes.");
        foreach (var d in s.Due)
            sb.AppendLine($"{++n}. Clock rule {d.Id}: stay at stage {d.Stage} for {d.Hours} game hours - expect `asked <owner> ({d.Id})` and a `decided:` history entry within two hours; the option's action line follows.");
        sb.AppendLine($"{++n}. Read the mirror: SKSE\\Plugins\\Concord\\Chronicle\\<save id>.json (MO2 overwrite).");
        sb.AppendLine($"{++n}. `game` load `concord-test-{s.Type}`; record: `concord test record {s.Type} passed|failed|partial --note \"...\"`.");
        return sb.ToString();
    }

    /// <summary>Which DevBench Companion skill runs an exported scenario, and the ones its steps lean on.</summary>
    public const string RunWith =
        "devbench-in-game-testing (DevBench's `scenario` tool runs the steps; it also says how to fill the placeholders from live refs). " +
        "Screenshots: devbench-screenshots. Launching / closing the game around it: skyrim-autopilot. A frame-time question: skyrim-benchmarking. " +
        "Read each skill's 'Local overrides for this machine' section first when it has one: those limits win.";

    /// <summary>A test plan as a DevBench scenario (steps run server-side by the `scenario` tool): the same order as the
    /// Markdown plan, with &lt;placeholders&gt; for what only the live game knows (the speaker's FormID, an action's
    /// parameters). DevBench's own /api/tools decides the argument names; a step it refuses stops the run.</summary>
    public static System.Text.Json.Nodes.JsonObject BridgeScenario(BridgeResult r)
    {
        var steps = new System.Text.Json.Nodes.JsonArray();
        var save = $"concord-test-{r.Spec.Id}";
        steps.Add(Step("game", new() { ["action"] = "save", ["name"] = save }));
        steps.Add(new System.Text.Json.Nodes.JsonObject { ["waitFor"] = "saveGame", ["timeoutMs"] = 30000 });
        foreach (var a in r.Spec.Actions)
        {
            var args = new System.Text.Json.Nodes.JsonObject();
            foreach (var p in a.Params) args[p.Name] = $"<{p.Type}{(p.Options.Count > 0 ? ": " + string.Join(" | ", p.Options.Keys) : "")}>";
            steps.Add(Step("papyrus", new()
            {
                ["action"] = "call", ["script"] = "SkyrimNetApi", ["function"] = "ExecuteAction",
                ["args"] = new System.Text.Json.Nodes.JsonArray(a.Name, new System.Text.Json.Nodes.JsonObject { ["form"] = "<speaker FormID>" }, args.ToJsonString()),
            }));
            steps.Add(new System.Text.Json.Nodes.JsonObject { ["wait"] = 10000 });
            steps.Add(Step("capture", new() { ["kind"] = "native", ["checkpointId"] = $"{save}-{a.Name}" }));
            steps.Add(Step("game", new() { ["action"] = "load", ["name"] = save }));
            steps.Add(new System.Text.Json.Nodes.JsonObject { ["waitFor"] = "postLoadGame", ["timeoutMs"] = 120000 });
            steps.Add(new System.Text.Json.Nodes.JsonObject { ["waitUntil"] = "playerLoaded" });
        }
        return Scenario($"bridge {r.Spec.Id}", r.Ready, r.Status, steps,
            [$"after the run: concord test check {r.Spec.Id} --since \"<the run's start>\", then concord test record {r.Spec.Id} passed|failed|blocked|partial"],
            ["<speaker FormID>: the NPC who would act (console prid / inspect nearby actors)", .. r.Spec.Actions.SelectMany(a => a.Params).Select(p => $"<{p.Type}...>: the action parameter {p.Name}").Distinct()]);
    }

    public static System.Text.Json.Nodes.JsonObject ChronicleScenario(ChronicleResult r)
    {
        var s = r.Spec;
        var save = $"concord-test-{s.Type}";
        var steps = new System.Text.Json.Nodes.JsonArray
        {
            Step("game", new() { ["action"] = "save", ["name"] = save }),
            new System.Text.Json.Nodes.JsonObject { ["waitFor"] = "saveGame", ["timeoutMs"] = 30000 },
            Step("console", new() { ["command"] = "set gamehour to <now + 1>" }),
            new System.Text.Json.Nodes.JsonObject { ["wait"] = 5000 },
        };
        if (s.Status != null)
            steps.Add(Step("papyrus", new() { ["action"] = "call", ["script"] = "StorageUtil", ["function"] = "GetStringValue", ["args"] = new System.Text.Json.Nodes.JsonArray(null, "concord.player_status", "") }));
        steps.Add(Step("game", new() { ["action"] = "load", ["name"] = save }));
        steps.Add(new System.Text.Json.Nodes.JsonObject { ["waitFor"] = "postLoadGame", ["timeoutMs"] = 120000 });
        return Scenario($"chronicle {s.Type}", r.Ready, r.Status, steps,
            [$"start a chain first the way play would ({(s.StartedBy.Count > 0 ? "the bridge test of " + string.Join(" / ", s.StartedBy) : s.Start)})",
             $"after the run: concord test check {s.Type} --since \"<the run's start>\", then concord test record {s.Type} passed|failed|partial"],
            ["<now + 1>: the game hour after the current one"]);
    }

    private static System.Text.Json.Nodes.JsonObject Step(string tool, System.Text.Json.Nodes.JsonObject args) => new() { ["tool"] = tool, ["args"] = args };

    private static System.Text.Json.Nodes.JsonObject Scenario(string what, bool ready, string status, System.Text.Json.Nodes.JsonArray steps, string[] notes, IEnumerable<string> placeholders) => new()
    {
        ["about"] = $"Concord test plan for {what} as a DevBench scenario. Fill every <placeholder> first; DevBench's /api/tools decides argument names.",
        ["runWith"] = RunWith,
        ["before"] = Before,
        ["ready"] = ready,
        ["status"] = status,
        ["placeholders"] = new System.Text.Json.Nodes.JsonArray(placeholders.Select(p => (System.Text.Json.Nodes.JsonNode)p).ToArray()),
        ["notes"] = new System.Text.Json.Nodes.JsonArray(notes.Select(n => (System.Text.Json.Nodes.JsonNode)n).ToArray()),
        ["steps"] = steps,
    };

    /// <summary>What the Papyrus log shows for one bridge id or Chronicle type since a time: the lines, and a proposed
    /// result (the user / Claude records the real one).</summary>
    public static (string Proposed, List<string> Lines) Check(string id, GameLogs logs)
    {
        var lines = new List<string>();
        var bridge = logs.Concord.Where(l => l.Source.Equals("bridge " + id, StringComparison.OrdinalIgnoreCase)).ToList();
        var chron = logs.Concord.Where(l => l.Source == "chronicle" && (id == "chronicle" || l.Text.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase) || l.Text.Contains(" " + id + " "))).ToList();
        lines.AddRange(bridge.Concat(chron).OrderBy(l => l.Time).Select(l => $"{l.Time:HH:mm:ss} {l.Text}"));
        // errors count against what they name: a bridge's script (CB_<id>), or the Chronicle's (CC_*)
        var script = bridge.Count > 0 || chron.Count == 0 ? "CB_" + System.Text.RegularExpressions.Regex.Replace(id.ToLowerInvariant(), "[^a-z0-9_]", "_") : "CC_Chronicle";
        var errors = logs.Errors.Where(e => (e.Message + " " + string.Join(" ", e.Stack)).Contains(script, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var e in errors) lines.Add($"{e.Time:HH:mm:ss} ERROR {e.Message} | {string.Join(" | ", e.Stack.Take(3))}");
        string proposed;
        if (errors.Count > 0) proposed = $"failed (Papyrus errors in {script})";
        else if (bridge.Count > 0)
            proposed = bridge.Any(l => l.Text.Contains(": done for ")) ? "passed (the bridge ran; confirm the mod's own reaction)"
                : bridge.Any(l => l.Text.Contains(": blocked")) ? "blocked (the bridge refused - right for the situation?)" : "partial";
        else if (chron.Count > 0) proposed = chron.Any(l => l.Text.Contains(" opened") || l.Text.StartsWith("ready")) ? "passed so far (see the lines)" : "partial";
        else proposed = "no evidence (no line from it since that time)";
        return (proposed, lines);
    }
}
