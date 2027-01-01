using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane w023-settings: the window's All settings page. Reading, the previews, the export and the comparison are
/// checks; --apply needs the confirm dialog's token; only a setting's id, a one-line value and a file the user picked go
/// through; an older concord.exe is refused.</summary>
public static class SettingsHostTests
{
    private static readonly WorkspaceChoice Ws = WorkspaceChoice.For(@"C:\MO2 Inst", "Main");
    private const string Ini = "config:skse/plugins/rainfall.ini#Main.fRainAmount", Undo = "20261222-121001-ce01";

    private static RunContext Ctx(params string[] caps) => new() { Workspace = Ws, Online = false, Capabilities = new HashSet<string>(caps), InheritedEnv = _ => null };

    private static string Line(string[] a) => string.Join(" ", a);

    private static readonly string[][] Reads =
    [
        ["settings", "page"], ["settings", "page", "--json"], ["settings", "change", Ini, "--value", "2.5", "--json"],
        ["settings", "change", "mcm:Ledger Menu|Town|\"Closed\" sign...#0", "--value", "1", "--json"], ["settings", "change", "mcmhelper:Frost Armour|bHood:Main", "--value", "0", "--json"],
        ["settings", "change", "gameini:Skyrim.ini#Display.fShadowDistance", "--value", "-1", "--json"], ["settings", "change", Ini, "--value", "say \"hi\", 50% & more", "--json"],
        ["settings", "changes", "--json"], ["settings", "undo", Undo], ["settings", "reapply", "--json"], ["settings", "export", "--json"],
        ["settings", "compare", "--file", @"C:\Users\you\Downloads\their settings.json", "--json"], ["settings", "compare", "--file", @"C:\Users\you\Downloads\hearth.xml", "--json"],
    ];

    [Test]
    public static void Reading_is_a_check_and_applies_need_a_token()
    {
        foreach (var r in Reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "reads: " + Line(r));
            Assert.Equal(Line(r) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(r, Ctx("settings-page")).Argv]), "runs as given: " + Line(r));
        }
        string[][] writes = [["settings", "change", Ini, "--value", "2.5", "--apply", "--json"], ["settings", "undo", Undo, "--apply"], ["settings", "undo", Undo, "--apply", "--changed", "0a1b2c3d4e5f"], ["settings", "reapply", "--apply", "--json"]];
        foreach (var w in writes)
        {
            Assert.True(CommandPolicy.NeedsToken(w), "writes: " + Line(w));
            Assert.Equal(Line(w) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(w, Ctx("settings-page")).Argv]), "built as given (the token decides): " + Line(w));
            Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(w), "waits its turn with the list's checks");
        }
        Assert.True(CommandPolicy.NeedsToken(["settings", "change", Ini, "--value", "2", "--APPLY"]), "--APPLY is a write too");
    }

    [Test]
    public static void Only_ids_one_line_values_and_known_verbs_go_through()
    {
        string[][] refused =
        [
            ["settings"], ["settings", "PAGE"], ["settings", "other"], ["settings", "page", "x"], ["settings", "change"], ["settings", "change", Ini, Ini, "--value", "1"],
            // a value shaped like a key (a made-up one): it reaches no command line and no log
            ["settings", "change", Ini, "--value", "sk-or-v1-" + new string('a', 20) + "0123456789"],
            // no value, an option as the value, two lines, a very long one
            ["settings", "change", Ini, "--value"], ["settings", "change", Ini, "--value", "--apply"], ["settings", "change", Ini, "--value=--force"], ["settings", "change", Ini, "--value", " "],
            ["settings", "change", Ini, "--value", "1\r\nsOther=2"], ["settings", "change", Ini, "--value", new string('a', 301)],
            // no setting's id: a bare name, a drive, a way up, a share, a control character, a very long one
            ["settings", "change", "fRainAmount", "--value", "1"], ["settings", "change", @"config:C:\x.ini#a", "--value", "1"], ["settings", "change", "config:../../x.ini#a", "--value", "1"],
            ["settings", "change", @"config:\\srv\x.ini#a", "--value", "1"], ["settings", "change", "config:/x.ini#a", "--value", "1"], ["settings", "change", "config:x\".ini#a", "--value", "1"],
            ["settings", "change", "mcm:a\nb", "--value", "1"], ["settings", "change", "mcm:" + new string('a', 1000), "--value", "1"], ["settings", "change", "mcm:", "--value", "1"],
            // options the window has no use for, and files that are no settings
            ["settings", "change", Ini, "--value", "1", "--workspace", @"C:\other"], ["settings", "change", Ini, "--value", "1", "--force"], ["settings", "change", Ini, "--value", "1", "--apply=1"],
            ["settings", "changes", "--apply"], ["settings", "undo", Undo, "--apply", "--changed"], ["settings", "undo", Undo, "--apply", "--changed", "0A1B2C3D4E5F"], ["settings", "undo", Undo, "--apply", "--changed", "--source"], ["settings", "undo"], ["settings", "undo", @"..\x"], ["settings", "reapply", "x"], ["settings", "export", "--out", @"C:\x.json"], ["settings", "export", @"C:\x.json"],
            ["settings", "compare", "--file", @"C:\x\save.ess"], ["settings", "compare", "--file", @"C:\x\..\y.json"], ["settings", "compare", "--file", @"\\srv\y.json"], ["settings", "compare", "--folder", @"C:\x"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx("settings-page")), Line(r)).Code, "refused: " + Line(r));
        Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(["recipe", "plan", "--file", @"C:\x\a.ini", "--json"], Ctx("settings-page")), "a recipe").Code, "a recipe stays .json");
    }

    [Test]
    public static void An_older_concord_is_told_to_update()
    {
        foreach (var r in Reads)
            Assert.Equal("cli-too-old", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), Line(r)).Code, Line(r));
    }

    [Test]
    public static void The_compared_file_is_one_the_user_picked() =>
        Assert.Equal(@"C:\a\b.ini|", string.Join("|", CommandPolicy.PickedFiles(["settings", "compare", "--file", @"C:\a\b.ini"])) + "|" + string.Join("|", CommandPolicy.PickedFiles(["settings", "change", Ini, "--value", "x"])), "the file, and none for a change");
}
