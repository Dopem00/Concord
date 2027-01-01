using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane w022-hotkeychange: the window's Change key. The previews (hotkeys set / undo / reapply) and the list are
/// checks, --apply needs the confirm dialog's token; only a setting id of the table and an SKSE key code go through; an
/// older concord.exe, which would read "hotkeys set" as the plain table, is refused.</summary>
public static class HotkeyHostTests
{
    private static readonly WorkspaceChoice Ws = WorkspaceChoice.For(@"C:\MO2 Inst", "Main");
    private const string Helper = "mcmhelper:Frost Armour|iHoodKey:Controls", Ini = "config:skse/plugins/nro.ini#Keys.iShowMap";

    private static RunContext Ctx(params string[] caps) => new() { Workspace = Ws, Online = false, Capabilities = new HashSet<string>(caps), InheritedEnv = _ => null };

    private static string Line(string[] a) => string.Join(" ", a);

    [Test]
    public static void Previews_read_and_applies_need_a_token()
    {
        string[][] reads =
        [
            ["hotkeys", "set", Ini, "--code", "65", "--json"], ["hotkeys", "set", Helper, "--code", "281", "--json"],
            ["hotkeys", "set", "skyrimnet:skse/plugins/skyrimnet/config/hotkey.yaml#hotkeys.recordKey", "--code", "1"],
            ["hotkeys", "changes", "--json"], ["hotkeys", "undo", "20261222-121001-cd01"], ["hotkeys", "reapply", "--json"],
        ];
        foreach (var r in reads)
        {
            Assert.False(CommandPolicy.NeedsToken(r), "reads: " + Line(r));
            Assert.Equal(Line(r) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(r, Ctx("hotkeys-set")).Argv]), "runs as given: " + Line(r));
        }
        string[][] writes =
        [
            ["hotkeys", "set", Ini, "--code", "65", "--apply", "--json"], ["hotkeys", "undo", "20261222-121001-cd01", "--apply"], ["hotkeys", "undo", "20261222-121001-cd01", "--apply", "--changed", "0a1b2c3d4e5f"], ["hotkeys", "reapply", "--apply", "--json"],
        ];
        foreach (var w in writes)
        {
            Assert.True(CommandPolicy.NeedsToken(w), "writes: " + Line(w));
            Assert.Equal(Line(w) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(w, Ctx("hotkeys-set")).Argv]), "built as given (the token decides): " + Line(w));
            Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(w), "waits its turn with the list's checks");
        }
        Assert.True(CommandPolicy.NeedsToken(["hotkeys", "set", Ini, "--code", "65", "--APPLY"]), "--APPLY is a write too");
        Assert.False(CommandPolicy.NeedsToken(["hotkeys"]), "the table stays a check");
    }

    [Test]
    public static void Only_the_tables_ids_and_key_codes_go_through()
    {
        string[][] refused =
        [
            ["hotkeys", "set"], ["hotkeys", "set", Ini, Helper, "--code", "65"], ["hotkeys", "SET", Ini, "--code", "65"], ["hotkeys", "other"],
            // not a key code, or not one at all
            ["hotkeys", "set", Ini, "--code", "0"], ["hotkeys", "set", Ini, "--code", "282"], ["hotkeys", "set", Ini, "--code", "-5"], ["hotkeys", "set", Ini, "--code", "F7"],
            ["hotkeys", "set", Ini, "--code", "+65"], ["hotkeys", "set", Ini, "--key", "F7"],
            // no id of the table: a menu key by its bare name, a drive, a way up, a quote, a control character, a very long one
            ["hotkeys", "set", "iShowMap", "--code", "65"], ["hotkeys", "set", "mcm:Quiet Camp|iKey", "--code", "65"], ["hotkeys", "set", @"config:C:\x.ini#a", "--code", "65"],
            ["hotkeys", "set", "config:../../x.ini#a", "--code", "65"], ["hotkeys", "set", @"config:\\srv\x.ini#a", "--code", "65"], ["hotkeys", "set", "config:/x.ini#a", "--code", "65"],
            ["hotkeys", "set", "config:x\".ini#a", "--code", "65"], ["hotkeys", "set", "config:x\n.ini#a", "--code", "65"], ["hotkeys", "set", "config:" + new string('a', 500), "--code", "65"],
            ["hotkeys", "set", "config:", "--code", "65"],
            // options the window has no use for
            ["hotkeys", "set", Ini, "--code", "65", "--workspace", @"C:\other"], ["hotkeys", "set", Ini, "--code", "65", "--force"], ["hotkeys", "set", Ini, "--code", "65", "--apply=1"],
            ["hotkeys", "changes", "x"], ["hotkeys", "changes", "--apply"], ["hotkeys", "undo"], ["hotkeys", "undo", "20261222-121001-cd01", "--apply", "--changed", "x"], ["hotkeys", "undo", @"..\x"], ["hotkeys", "undo", "20261222-121001-CD01"],
            ["hotkeys", "reapply", "x"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx("hotkeys-set")), Line(r)).Code, "refused: " + Line(r));
    }

    [Test]
    public static void An_older_concord_is_told_to_update()
    {
        foreach (var r in new string[][] { ["hotkeys", "set", Ini, "--code", "65", "--json"], ["hotkeys", "changes", "--json"], ["hotkeys", "undo", "20261222-121001-cd01"], ["hotkeys", "reapply", "--json"] })
            Assert.Equal("cli-too-old", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), Line(r)).Code, Line(r));
        Assert.Equal("hotkeys", CommandPolicy.Build(["hotkeys"], Ctx()).Argv.First(), "the table runs with any concord.exe");
    }
}
