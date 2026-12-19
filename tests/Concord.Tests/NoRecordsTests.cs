using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>A new workspace before 'concord records' (houseCARL): the analyses that read no plugin records run, the others
/// refuse with the records message, and nothing built on records is answered from empty lists.</summary>
public static class NoRecordsTests
{
    private const string NotRun = "'concord records' has not run";

    [Test]
    public static void Code_only_commands_run_before_records()
    {
        using var s = new Sandbox();
        Assert.Equal("records", MapContext.MissingStep(Path.Combine(s.Ws, "state")), "only records is missing");
        string[][] commands =
        [
            ["dlls", "--my-games", s.MyGames], ["papyrus", "--my-games", s.MyGames], ["sheet"], ["report", "configs"],
            ["report", "gameini"], ["verify", "--my-games", s.MyGames, "--skse-logs", s.MyGames], ["bridge", "migrate"],
            ["skyrimnet", "layers", "--skse-logs", s.MyGames], ["skyrimnet", "prompts", "--skse-logs", s.MyGames],
            ["skyrimnet", "audit", "--skse-logs", s.MyGames],
        ];
        foreach (var c in commands)
        {
            var (code, text) = s.Run(c);
            var name = string.Join(" ", c.TakeWhile(x => !x.StartsWith("--")));
            Assert.True(code is 0 or 2, $"'concord {name}' runs without records (exit {code}: {text.Trim()})");
            Assert.Equal(1, text.Split('\n').Count(l => l.StartsWith("note: " + NotRun)), $"'concord {name}' says once what waits for records");
        }

        // the DLL check: verdicts written, its natives check left out (null, not "none") with a note; extract made it too
        var dlls = Assert.NotNull(Json.Read<Concord.Core.Deps.SkseDllReport>(s.State("skse-dlls.json")), "skse-dlls.json");
        Assert.Equal("unknown", dlls.Dlls.Single().Verdict, "the DLL that is no PE file");
        Assert.Null(dlls.Natives, "the natives check waits for records");
        Assert.True(dlls.Notes.Any(n => n.Contains(NotRun)), "the report says why");
        Assert.Contains("natives not checked", Concord.Core.Deps.SkseDlls.Summary(dlls), "the summary does not count it as none");
        Assert.True(File.Exists(Path.Combine(s.Ws, "state", "sheets", "Config Mod.json")), "the settings sheet");
        Assert.Contains(NotRun, File.ReadAllText(s.State(Path.Combine("skyrimnet", "SUMMARY.md"))), "the audit summary says what it left out");
        Assert.False(File.Exists(s.State(Path.Combine("skyrimnet", "actions.json"))), "no action audit without records");

        // menus: the decompiled menus, but no menu identities or runtime options read from no attachments
        var (mcode, mtext) = s.Run("menus");
        Assert.Equal(0, mcode, $"'concord menus' without records ({mtext.Trim()})");
        Assert.Contains(NotRun, mtext, "menus says what it leaves out");
        Assert.True(File.Exists(s.State("menus.json")), "menus.json");
        Assert.False(File.Exists(s.State("menu-identities.json")), "no empty menu identities");
        Assert.False(File.Exists(s.State("runtime-options.json")), "no empty runtime options");

        var (_, status) = s.Run("status");
        Assert.Contains("next: concord records", status, "status names the next step");
        Assert.Contains("before it:", status, "and what runs already");
    }

    [Test]
    public static void Record_commands_refuse_before_records()
    {
        using var s = new Sandbox();
        Assert.Equal(0, s.Run("sheet").Code, "the sheets decide auto reads");
        var runs = Directory.GetDirectories(Path.Combine(s.Ws, "runs")).Length;
        string[][] commands =
        [
            ["profile"], ["facts"], ["facts", "Config Mod"], ["jobs"], ["dossier", "Config Mod"], ["controls", "--all"],
            ["map", "status"], ["map", "show", "Config Mod"], ["rank", "draft", "hud"], ["decide", "auto"], ["report", "early"],
            ["report", "ingame"], ["library", "match"], ["skyrimnet", "actions"], ["skyrimnet", "triggers"],
            ["skyrimnet", "awareness"], ["bridge", "status"], ["chronicle", "status"], ["chronicle", "draft", "Config Mod"],
            ["test", "plan"], ["update", "status"], ["update", "accept"],
        ];
        foreach (var c in commands)
        {
            var (code, text) = s.Run(c);
            Assert.Equal(1, code, $"'concord {string.Join(" ", c)}' refuses ({text.Trim()})");
            Assert.Contains("error: " + NotRun, text, $"'concord {string.Join(" ", c)}' says records has not run");
        }
        Assert.Equal(runs, Directory.GetDirectories(Path.Combine(s.Ws, "runs")).Length, "update refuses before it runs extract");
        foreach (var f in new[] { "facts.json", "profiles.json", "jobs-scan.json", "early-report.md", "ingame-menus.md", "controls" })
            Assert.False(File.Exists(s.State(f)) || Directory.Exists(s.State(f)), $"nothing built on records is written: {f}");
    }

    [Test]
    public static void Record_data_cannot_be_read_without_records()
    {
        using var s = new Sandbox();
        try
        {
            s.Load(needsRecords: true);
            Assert.True(false, "a context that needs records must not load without them");
        }
        catch (InvalidOperationException e) { Assert.Contains(NotRun + " in this workspace yet - run 'concord records'", e.Message, "the records message"); }

        var ctx = s.Load(needsRecords: false);
        Assert.False(ctx.HasRecords, "loaded without records");
        Assert.Equal(2, ctx.Inventory.ModsByName.Count, "the inventory is there");
        void Refuses(string what, Func<object> read)
        {
            try { read(); Assert.True(false, $"{what} answered from empty lists"); }
            catch (InvalidOperationException e) { Assert.Contains(NotRun, e.Message, what); }
        }
        Refuses("quests", () => ctx.Quests);
        Refuses("dialogue", () => ctx.Dialogue);
        Refuses("attachments", () => ctx.Attachments);
        Refuses("the plugin census", () => ctx.Census);
        Refuses("unlinked scripts", () => ctx.Unlinked);
        Refuses("missing fragments", () => ctx.MissingFragments);
        Refuses("attached labels", () => ctx.AttachedLabels);
        Refuses("a mod's profile", () => ModProfiler.Profile(ctx, "Config Mod"));
        Refuses("ranking facts", () => Facts.For(ctx, "Config Mod"));

        // the record files of an unfinished records run (census not written yet) are not read either
        File.WriteAllText(s.State("quests.jsonl"), "{\"formId\":\"000800:x.esp\",\"plugin\":\"x.esp\"}\n");
        Assert.False(s.Load(needsRecords: false).HasRecords, "no census: records has not run");

        // once records has run (the census last), the same context has records; menus that ran before it are named
        File.WriteAllText(s.State("quests.jsonl"), "");
        File.WriteAllText(s.State("menus.json"), "[]");
        File.WriteAllText(s.State("plugin-census.json"), "[]");
        var log = new RunLog { Quiet = true };
        var full = s.Load(needsRecords: true, log);
        Assert.True(full.HasRecords, "records ran");
        Assert.Equal(0, full.Quests.Count, "its (empty) quests read");
        Assert.True(log.Lines.Any(l => l.Contains("'concord menus' ran before 'concord records'")), "menus to run again");
    }
}
