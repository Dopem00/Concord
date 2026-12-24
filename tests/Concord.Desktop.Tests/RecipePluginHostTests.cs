using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>The Maintenance page's Recipes and Plugin update parts at the host: previews and lists read, each write needs
/// the confirm dialog's token, only the exact lines run, and only with files the user picked in the window's own dialog.</summary>
public static class RecipePluginHostTests
{
    private static readonly WorkspaceChoice Ws = WorkspaceChoice.For(@"C:\MO2 Inst", "Main");

    private const string New = @"C:\dl\new\Bath.esp", Old = @"C:\dl\old\Bath.esp", Map = @"C:\dl\ids.csv", Spec = @"C:\dl\recipes.json";

    private static RunContext Ctx() => new() { Workspace = Ws, Online = false, Capabilities = new HashSet<string>(), InheritedEnv = _ => null };

    private static string Line(string[] a) => string.Join(" ", a);

    [Test]
    public static void Previews_read_and_writes_need_a_token()
    {
        string[][] reads =
        [
            ["recipe", "plan", "--file", Spec, "--json"], ["recipe", "list", "--json"], ["recipe", "undo", "20261222-101500-123"],
            ["plugin", "update", "Bath.esp", New, "--json"], ["plugin", "update", "Bath.esp", New, "--old", Old, "--map", Map, "--json"],
            ["plugin", "write", "Bath.esp", New, "--old", Old, "--map", Map, "--json"], ["plugin", "changes", "--json"],
            ["plugin", "undo", "20261222-101500-ab12", "--dry-run"],
        ];
        string[][] writes =
        [
            ["recipe", "apply", "--json"], ["recipe", "undo", "20261222-101500-123", "--apply"],
            ["plugin", "write", "Bath.esp", New, "--old", Old, "--map", Map, "--yes", "--json"], ["plugin", "undo", "20261222-101500-ab12"],
        ];
        foreach (var r in reads) Assert.False(CommandPolicy.NeedsToken(r), "reads: " + Line(r));
        foreach (var w in writes) Assert.True(CommandPolicy.NeedsToken(w), "a write: " + Line(w));
        foreach (var a in reads.Concat(writes))
            Assert.Equal(Line(a) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(a, Ctx()).Argv]), "runs as given: " + Line(a));
    }

    [Test]
    public static void Yes_in_any_case_is_a_write()
    {
        // the CLI reads its options in any case, so --YES writes too
        foreach (var yes in new[] { "--yes", "--YES", "--Yes=1" })
        {
            Assert.True(CommandPolicy.NeedsToken(["redo", "apply", yes]), "redo apply " + yes);
            Assert.True(CommandPolicy.NeedsToken(["redo", "undo", "x", yes]), "redo undo " + yes);
            Assert.True(CommandPolicy.NeedsToken(["plugin", "write", "Bath.esp", New, "--old", Old, yes]), "plugin write " + yes);
        }
        Assert.False(CommandPolicy.NeedsToken(["redo", "apply"]), "redo apply without it is the preview");
        Assert.True(CommandPolicy.NeedsToken(["recipe", "undo", "20261222-101500-123", "--APPLY"]), "--APPLY too");
    }

    [Test]
    public static void Shapes_are_exact()
    {
        string[][] refused =
        [
            ["recipe"], ["recipe", "plan", "--file", "recipes.json"], ["recipe", "plan", "--file", @"C:\dl\..\x.json"], ["recipe", "plan", "--file", @"C:\dl\x.txt"],
            ["recipe", "plan", "--file", @"\\server\x.json"], ["recipe", "plan", "--file", @"C:\dl\x.txt:y.json"], ["recipe", "plan", "--file"],
            ["recipe", "plan", "--file", Spec, "--mod-folder", "Other"], ["recipe", "plan", "--file", Spec, "--allow-overwrite"], ["recipe", "APPLY"], ["recipe", "apply", "x"],
            ["recipe", "apply", "--source", "lead"], ["recipe", "undo"], ["recipe", "undo", "--apply"], ["recipe", "undo", @"..\x"], ["recipe", "undo", "20261222-101500-ab12"],
            ["plugin"], ["plugin", "diff", Old, New], ["plugin", "update", "Bath.esp"], ["plugin", "update", @"C:\x\Bath.esp", New], ["plugin", "update", "Bath.esp", "Bath.esp"],
            ["plugin", "update", "Bath.esp", New, "--out", @"C:\x.md"], ["plugin", "update", "Bath.esp", New, "--yes"], ["plugin", "update", "Bath.esp", @"C:\dl\x.zip"],
            ["plugin", "write", "Bath.esp", New, "--old", Old, "--in-place", "--yes"], ["plugin", "write", "Bath.esp", New, "--old", Old, "--esl"],
            ["plugin", "write", "Bath.esp", New, "--old", Old, "--allow-overwrite"], ["plugin", "write", "Bath.esp", New, "--old", Map], ["plugin", "write", "Bath.esp", New, "--old", Old, "--YES"],
            ["plugin", "write", "Bath.esp", New, "--map", Old], ["plugin", "undo"], ["plugin", "undo", "20261222-101500-123"], ["plugin", "undo", "20261222-101500-ab12", "--apply"],
            ["plugin", "changes", "x"], ["plugin", "changes", "--workspace", @"C:\other"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), Line(r)).Code, "refused: " + Line(r));
    }

    [Test]
    public static void The_files_of_a_line_are_found_however_they_are_written()
    {
        Assert.Equal(Spec, string.Join("|", CommandPolicy.PickedFiles(["recipe", "plan", "--file", Spec, "--json"])), "--file");
        Assert.Equal(Spec, string.Join("|", CommandPolicy.PickedFiles(["recipe", "plan", "--file=" + Spec])), "--file=");
        Assert.Equal($"{New}|{Old}|{Map}", string.Join("|", CommandPolicy.PickedFiles(["plugin", "write", "Bath.esp", New, "--old", Old, "--map=" + Map, "--yes"])), "the update, --old, --map");
        Assert.Equal($"{Old}|{New}", string.Join("|", CommandPolicy.PickedFiles(["plugin", "write", "--old", Old, "Bath.esp", New])), "options first");
        Assert.Equal(0, CommandPolicy.PickedFiles(["plugin", "undo", "20261222-101500-ab12"]).Count, "an id is no file");
        Assert.Equal(0, CommandPolicy.PickedFiles(["xfix", "write", "stacked"]).Count, "other commands");
    }

    [Test]
    public static async Task Only_files_picked_in_the_window_are_named()
    {
        var ui = new FakeUi();
        var h = new BridgeHost(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = Path.Combine(Temp.Dir("gui"), "settings.json"), StopGrace = TimeSpan.FromSeconds(1) }, ui, new FakeCli());
        async Task<JsonObject> Ask(string type, JsonObject fields) => Json.Parse(await h.HandleAsync(Json.Req(type, fields)));
        Assert.True(Json.Ok(await Ask("workspace.use", new JsonObject { ["instance"] = Fake.Instance("Main"), ["profile"] = "Main" })), "a list in use");
        var dir = Temp.Dir("picks");
        string Make(string name) { var p = Path.Combine(dir, name); File.WriteAllText(p, "x"); return p; }
        string spec = Make("recipes.json"), other = Make("other.json"), update = Make("Bath.esp"), old = Make("Bath old.esp");
        async Task<JsonObject> Pick(string kind, string? file) { ui.FileAnswer = file; return await Ask("pickFile", new JsonObject { ["kind"] = kind }); }

        Assert.Equal("refused", Json.Code(await Ask("run.preview", new JsonObject { ["args"] = Json.Arr("recipe", "plan", "--file", spec, "--json") })), "a file nobody picked");
        Assert.Equal("refused", Json.Code(await Ask("run", new JsonObject { ["args"] = Json.Arr("recipe", "plan", "--file", spec, "--json") })), "nor a run with it");
        Assert.Equal("bad-field", Json.Code(await Pick("exe", spec)), "another kind");
        Assert.Equal("wrong-file", Json.Code(await Pick("recipe", update)), "a plugin is no recipe file");
        Assert.True((await Pick("recipe", null))["data"]!["cancelled"]!.GetValue<bool>(), "closed");
        Assert.Equal(spec, (await Pick("recipe", spec))["data"]!["path"]!.GetValue<string>(), "the picked file");
        Assert.True(Json.Ok(await Ask("run.preview", new JsonObject { ["args"] = Json.Arr("recipe", "plan", "--file", spec, "--json") })), "it runs now");
        Assert.Equal("refused", Json.Code(await Ask("run.preview", new JsonObject { ["args"] = Json.Arr("recipe", "plan", "--file", other, "--json") })), "the one beside it does not");

        var write = Json.Arr("plugin", "write", "Bath.esp", update, "--old", old, "--yes", "--json");
        await Pick("plugin", update);
        Assert.Equal("refused", Json.Code(await Ask("confirm.request", new JsonObject { ["args"] = write.DeepClone() })), "no token while one of its files was not picked");
        await Pick("plugin", old);
        Assert.True(Json.Ok(await Ask("confirm.request", new JsonObject { ["args"] = write.DeepClone() })), "a token once both are");
        Assert.Equal("needs-confirm", Json.Code(await Ask("run", new JsonObject { ["args"] = write.DeepClone() })), "and the write still needs it");
        h.Dispose();
    }
}
