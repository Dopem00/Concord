using Concord.Core.Decide;
using Concord.Core.SkyrimNet;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>SkyrimNet 0.28 rc3 (checked against beta28-rc3's DLL, dashboard and base prompts): the Decision Gate only from
/// the user's answer, Record Recall Debug off for play, the gate's decisions route, its template, Stream Audio, `*` in
/// carry-over audio tags, the gate's log lines, and crash logs of a DLL without a .pdb.</summary>
public static class RecallTests
{
    private const string Mem = SnContent.Root + "config/memory.yaml";
    private const string Or = SnContent.Root + "config/openrouter.yaml";
    private const string BaseGate = "[ question memory choice ]\n[ criteria ]\n{% for m in decision_memories %}{{ m.key }}{% endfor %}\n[ end criteria ]\n[ end question ]\n" +
                                    "{% if decision_support %}[ question support_{{ m.key }} noul ]\n[ end question ]{% endif %}";

    private static SnCopy Copy(string dir, string layer, string name, string text)
    {
        var path = Path.Combine(dir, layer + "_" + name.Replace('/', '_'));
        File.WriteAllText(path, text);
        return new SnCopy(layer, layer, path, null, text.GetHashCode().ToString("x"));
    }

    private static SnState Rc3(string dir, params SnCopy[] overrides)
    {
        var st = new SnState();
        st.Entries.Add(new SnEntry("prompts", SnRecall.GatePrompt, SnRecall.GatePrompt,
            overrides.Append(Copy(dir, "skyrimnet.base", SnRecall.GatePrompt, BaseGate)).ToList(), true, false, null));
        return st;
    }

    private static SettingRow Row(string file, string key, string? live, string? def = null) =>
        new($"config:{file}#{key}", "SkyrimNet", "config", file, "SkyrimNet", null, null, key, null, 0, null, "value", null, def, null, null,
            null, null, file, key, live, file, null, null, def, null);

    private static Dictionary<string, Answer> Answer(string value) =>
        new() { [SnRecall.GateQuestion] = new Answer(SnRecall.GateQuestion, value, "2026-10-20", null, "user") };

    [Test]
    public static void The_known_keys_carry_rc3s_defaults_and_ranges()
    {
        var floor = SnRecall.Find("memory.yaml", "memory_retrieval.line_memory_floor");
        Assert.Equal("0.3 0..1", $"{floor?.Default} {floor?.Min}..{floor?.Max}", "the dashboard's default and slider range");
        Assert.Equal("2 0.75", $"{SnRecall.Find("memory.yaml", "memory_retrieval.line_related_memories")?.Default} {SnRecall.Find("memory.yaml", "memory_retrieval.line_related_cut")?.Default}", "related memories and cut");
        Assert.Equal("0.7 2 3000", string.Join(" ", new[] { "min_probability", "support_max_picks", "timeout_ms" }.Select(k => SnRecall.Find("memory.yaml", "memory_retrieval.decision_gate." + k)?.Default)), "gate defaults");
        Assert.Equal("Stream Audio", SnRecall.Find("elevenlabs.yaml", "stream_audio")?.Label, "a base TTS key is known in every provider's file");
        Assert.Null(SnRecall.Find("conversation.yaml", "memory_retrieval.line_memory_floor"), "the memory keys only in Memory.yaml");
        Assert.Equal(SnRecall.GateQuestion, SnRecall.QuestionFor("config:" + Mem + "#" + SnRecall.GateKey), "the gate is the answer's alone");
        Assert.Null(SnRecall.QuestionFor("config:" + Mem + "#memory_retrieval.line_memory_floor"), "the floor is an ordinary setting");
    }

    [Test]
    public static void The_gate_is_decided_only_by_the_users_answer()
    {
        var gate = Row(Mem, SnRecall.GateKey, "false");
        Assert.Null(SnRecall.Decide(gate, new Dictionary<string, Answer>()), "no answer: undecided, the question waits");
        var on = SnRecall.Decide(gate, Answer("on: a decisions model picks the memory (+0.2-0.4 s and one request per line)"));
        Assert.Equal("true answer:ai.decision_gate required", $"{on?.Value} {on?.Source} {on?.Strength}", "the answer sets it");
        Assert.Equal("false", SnRecall.Decide(gate, Answer("off: the plain similarity search (no extra request)"))?.Value, "off");
        Assert.Equal("True", SnRecall.Decide(Row(Mem, SnRecall.GateKey, "False"), Answer("on"))?.Value, "the file's own spelling");

        var debug = SnRecall.Decide(Row(Mem, SnRecall.DebugKey, "true"), new Dictionary<string, Answer>());
        Assert.Equal("false rule:B14", $"{debug?.Value} {debug?.Source}", "Record Recall Debug off for play");
        Assert.Null(SnRecall.Decide(Row(Mem, "memory_retrieval.line_memory_floor", "0.3"), Answer("on")), "the floor is not code's");

        // the check refuses Claude's taste or a confirmed default on the gate; the answer and the user's own value pass
        var sheet = new SheetFile("SkyrimNet", "now", 1, 0, 0, [gate]);
        string Errors(string value, string source) => string.Join(" ", SettingDecisions.Check(sheet,
            new SettingDecisionFile { Mod = "SkyrimNet", Settings = [new SettingDecision { Id = gate.Id, Value = value, Source = source, Reason = "x" }] },
            Answer("on"), []).Errors);
        Assert.Contains("only your answer to ai.decision_gate", Errors("true", "taste"), "taste refused");
        Assert.Contains("only your answer", Errors("false", "default-confirmed"), "a default refused");
        Assert.Equal("", Errors("true", "answer:ai.decision_gate"), "the answer passes");
        Assert.Equal("", Errors("keep", "default-confirmed"), "keep changes nothing and passes");
    }

    [Test]
    public static void A_gate_template_override_must_keep_its_questions()
    {
        var dir = Directory.CreateTempSubdirectory("concord-recall").FullName;
        try
        {
            var st = Rc3(dir, Copy(dir, "acme.prompts", SnRecall.GatePrompt, "[ question pick choice ]\n[ end question ]"));
            Assert.True(SnRecall.HasDecisionGate(st), "SkyrimNet's own gate template: an rc3 build");
            Assert.False(SnRecall.HasDecisionGate(new SnState()), "no gate template: before rc3");
            var kinds = SnPromptAudit.Run(st, null).Problems.Where(p => SnRecall.PromptKinds.Contains(p.Kind)).Select(p => p.Kind).Order().ToList();
            Assert.Equal("drops-gate-question|drops-gate-support", string.Join("|", kinds), "both questions lost");
            var good = Rc3(dir, Copy(dir, "good.prompts", SnRecall.GatePrompt, BaseGate + "\n{# reworded #}"));
            Assert.Equal(0, SnPromptAudit.Run(good, null).Problems.Count(p => SnRecall.PromptKinds.Contains(p.Kind)), "an override that keeps them is fine");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_report_checks_the_route_debug_stream_and_wildcards()
    {
        var dir = Directory.CreateTempSubdirectory("concord-recall").FullName;
        try
        {
            var v = new VirtualData();
            void Put(string key, string layer, string text)
            {
                var path = Path.Combine(dir, layer.Trim('<', '>') + "_" + key.Replace('/', '_'));
                File.WriteAllText(path, text);
                v.Files[key] = [new Provider(layer, true, path, null)];
            }
            Put(SnContent.Root + "config/elevenlabs.yaml", "<overwrite>", "model_id: eleven_v4_turbo\noutput_format: mp3_44100_128\n");
            Put(SnContent.Root + "overlay/config/carry_tags_mine.yaml", "Acme Tags", "kind: carry_audio_tags\nname: Mine\ntags:\n  - whisper*\n  - calm\n");
            Put(SnContent.Root + "overlay/config/carry_tags_all.yaml", "Acme Tags", "kind: carry_audio_tags\nname: All\ntags:\n  - \"*\"\n");
            Put(SnContent.Root + "overlay/config/other.yaml", "Acme Tags", "kind: something_else\ntags:\n  - x*\n");

            var rows = new List<SettingRow>
            {
                Row(Mem, SnRecall.GateKey, "true"), Row(Mem, SnRecall.DebugKey, "true"), Row(Mem, "memory_retrieval.line_memory_floor", "0.25", "0.3"),
                Row(Or, "openrouter.variants.dialogue.model_name", "fateless/dialogue"),
            };
            var st = Rc3(dir);
            var r = SnRecall.Run(v, st, SnPromptAudit.Run(st, null), rows, null);
            var warn = string.Join(" | ", r.Warnings);
            Assert.Equal("on", r.Gate, "the gate is on");
            Assert.Contains("names no model for the decisions agent", warn, "on without a decisions route");
            Assert.Contains("Record Recall Debug is on", warn, "debug log on");
            Assert.Contains("output_format is mp3_44100_128", warn, "Stream Audio (default on) with a non-PCM format");
            Assert.Contains("a bare `*`", warn, "a bare wildcard carries every tag");
            Assert.Equal(2, r.Wildcards.Count, "two carry-tag files with `*`, not the other kind");
            Assert.Contains("fateless/dialogue", string.Join(" ", r.Notes), "Fateless reported");
            Assert.Contains("0.25 (default 0.3)", SnRecall.Render(r), "the user's floor against the default");

            rows.Add(Row(Or, "openrouter.variants.decisions.model_name", "google/gemini-2.5-flash-lite"));
            var routed = SnRecall.Run(v, st, SnPromptAudit.Run(st, null), rows, null);
            Assert.Equal("google/gemini-2.5-flash-lite", routed.DecisionsModel, "the decisions model");
            Assert.False(routed.Warnings.Any(w => w.Contains("decisions agent")), "a route: no warning");

            var old = SnRecall.Run(v, new SnState(), SnPromptAudit.Run(new SnState(), null), [], null);
            Assert.Contains("need SkyrimNet 0.28 rc3+", string.Join(" ", old.Warnings), "`*` before rc3 is literal");
            Assert.Contains("no Decision Gate", string.Join(" ", old.Notes), "before rc3: listed for the update");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_log_counts_gated_lines_and_missing_routes()
    {
        var dir = Directory.CreateTempSubdirectory("concord-recall").FullName;
        try
        {
            File.WriteAllLines(Path.Combine(dir, "SkyrimNet.log"),
            [
                "[2026-10-20 12:00:00.100] [11] [info] [plugin.cpp:10] Git: beta28-rc3",
                "[2026-10-20 12:00:01.100] [11] [info] [MemoryRetrieval_Gate.cpp:88] Decision gate: decision_gate (8 candidates, p(some memory)=0.912, 310 ms)",
                "[2026-10-20 12:00:02.100] [11] [info] [MemoryRetrieval_Gate.cpp:88] Decision gate: fallback_low_probability (8 candidates, p(some memory)=0.402, 250 ms)",
                "[2026-10-20 12:00:03.100] [11] [info] [MemoryRetrieval_Gate.cpp:88] Decision gate: decision_gate (6 candidates, p(some memory)=0.880, 440 ms)",
                "[2026-10-20 12:00:04.100] [11] [warning] [DecisionAsk.cpp:40] evaluate_mood: no decisions route (no provider); using the chat prompt",
            ]);
            var log = SnLog.Read(dir)!;
            Assert.Null(log.BuildWarning, "beta28 is a tested build now");
            Assert.Equal("3 1000 440 1", $"{log.GateRuns} {log.GateMsTotal} {log.GateMsMax} {log.NoDecisionsRoute}", "runs, time, longest, no route");
            Assert.Equal(2, log.GateOutcomes["decision_gate"], "outcomes counted");
            var r = SnRecall.Run(new VirtualData(), new SnState(), new SnPromptReport(), [], log);
            Assert.Equal(333, r.Log?.AverageMs ?? 0, "the average");
            Assert.Contains("found no decisions route", string.Join(" ", r.Warnings), "the log's missing route is a warning");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_crash_in_a_dll_without_a_pdb_reads_by_offset()
    {
        var dir = Directory.CreateTempSubdirectory("concord-recall").FullName;
        try
        {
            var file = Path.Combine(dir, "crash-2026-10-20-12-00-00.log");
            File.WriteAllLines(file,
            [
                "Skyrim SSE v1.6.1170",
                "CrashLoggerSSE v1-17-0-0 Oct 1 2025 00:00:00",
                "",
                "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FFB12A2B3C4 SkyrimNet.dll+1A2B3C4\tmov rax, [rcx+0x10]",
                "",
                "CALL STACK (P = probable, S = stack scan):",
                "\t[ 0][P] 0x7FFB12A2B3C4 SkyrimNet.dll+1A2B3C4\tmov rax, [rcx+0x10]",
                "\t[ 1][P] 0x7FFB12A00010 SkyrimNet.dll+0A00010",
                "\t[ 2][P] 0x7FF6A0001000 SkyrimSE.exe+0001000 -> 12345+0x10",
            ]);
            var log = CrashLogs.Parse(file);
            Assert.Equal("SkyrimNet.dll+1A2B3C4 SkyrimNet.dll,SkyrimSE.exe", $"{log.Location} {string.Join(",", log.Stack)}", "module+offset, no symbols needed");
            var v = new VirtualData();
            v.Files["skse/plugins/skyrimnet.dll"] = [new Provider("SkyrimNet", true, Path.Combine(dir, "SkyrimNet.dll"), null)];
            var g = CrashLogs.Triage(dir, [log], v).Groups.Single();
            Assert.True(g.NoSymbols, "no SkyrimNet.pdb beside the DLL");
            Assert.Contains("no SkyrimNet.pdb beside the DLL", CrashLogs.Render(CrashLogs.Triage(dir, [log], v)), "the report says the offset is per build");
            v.Files["skse/plugins/skyrimnet.pdb"] = [new Provider("SkyrimNet", true, Path.Combine(dir, "SkyrimNet.pdb"), null)];
            Assert.False(CrashLogs.Triage(dir, [log], v).Groups.Single().NoSymbols, "with the pdb (rc2 and before): symbols");
        }
        finally { Directory.Delete(dir, true); }
    }
}
