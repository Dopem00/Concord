using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane w021-winwrite: the window's Apply buttons for the writers that exist. The previews (xfix write PORT, xfix
/// undo ID, xfix changes) are checks; writing (--apply), the ITM clean and the ESLifier hand-off need the confirm dialog's
/// token, word for word; Relevel Gear runs only as "xfix write relevel --opt-in-relevel"; the houseCARL --apply on a port
/// and the CLI's own relevel stay refused.</summary>
public static class WinWriteHostTests
{
    private static readonly WorkspaceChoice Ws = WorkspaceChoice.For(@"C:\MO2 Inst", "Main");

    private static RunContext Ctx() => new() { Workspace = Ws, Online = false, Capabilities = new HashSet<string>(), InheritedEnv = _ => null };

    private static string Line(string[] a) => string.Join(" ", a);

    [Test]
    public static void Xfix_write_previews_read_and_applies_need_a_token()
    {
        foreach (var port in new[] { "stacked", "keywords", "gear", "zrange", "udr" })
        {
            string[] preview = ["xfix", "write", port, "--json"], apply = ["xfix", "write", port, "--apply", "--json"];
            Assert.False(CommandPolicy.NeedsToken(preview), "a preview reads: " + Line(preview));
            Assert.Equal(Line(preview) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(preview, Ctx()).Argv]), "runs as given: " + Line(preview));
            Assert.True(CommandPolicy.NeedsToken(apply), "writing is a write: " + Line(apply));
            Assert.Equal(Line(apply) + $" --workspace {Ws.Root}", Line([.. CommandPolicy.Build(apply, Ctx()).Argv]), "built as given (the token decides): " + Line(apply));
            Assert.Equal(RunQueue.List, CommandPolicy.QueueOf(apply), "waits its turn with the list's checks");
        }
        Assert.False(CommandPolicy.NeedsToken(["xfix", "changes", "--json"]), "the patches written: a read");
        Assert.False(CommandPolicy.NeedsToken(["xfix", "undo", "20261222-101500-ab12"]), "an undo preview reads");
        Assert.True(CommandPolicy.NeedsToken(["xfix", "undo", "20261222-101500-ab12", "--apply"]), "undoing is a write");
        Assert.Equal("xfix|undo|20261222-101500-ab12|--apply", string.Join("|", CommandPolicy.Build(["xfix", "undo", "20261222-101500-ab12", "--apply"], Ctx()).Argv.Take(4)), "built");
        Assert.False(CommandPolicy.NeedsToken(["xfix", "undo", "20261222-101500-ab12", "--all"]), "the preview of Undo all reads");
        Assert.True(CommandPolicy.NeedsToken(["xfix", "undo", "20261222-101500-ab12", "--all", "--apply"]), "Undo all is a write");
        Assert.Equal("xfix|undo|20261222-101500-ab12|--all|--apply", string.Join("|", CommandPolicy.Build(["xfix", "undo", "20261222-101500-ab12", "--all", "--apply"], Ctx()).Argv.Take(5)), "built");
        Assert.True(CommandPolicy.NeedsToken(["xfix", "write", "stacked", "--APPLY"]), "--APPLY is a write too");
    }

    [Test]
    public static void Relevel_only_behind_its_switch()
    {
        string[] preview = ["xfix", "write", "relevel", "--opt-in-relevel", "--json"], apply = ["xfix", "write", "relevel", "--opt-in-relevel", "--apply", "--json"];
        Assert.False(CommandPolicy.NeedsToken(preview), "the opted-in preview reads");
        Assert.True(CommandPolicy.NeedsToken(apply), "writing it is a write");
        Assert.Equal(Line(apply), Line([.. CommandPolicy.Build(apply, Ctx()).Argv.Take(apply.Length)]), "built as given");
        string[][] refused =
        [
            ["xfix", "write", "relevel"], ["xfix", "write", "relevel", "--apply"], ["xfix", "write", "relevel", "--json"], ["xfix", "write", "RELEVEL", "--opt-in-relevel"],
            ["xfix", "write", "stacked", "--opt-in-relevel"], ["xfix", "write", "relevel", "--opt-in-relevel=1"], ["xfix", "write", "relevel", "--OPT-IN-RELEVEL"],
            ["xfix", "relevel", "--opt-in-relevel"], ["xfix", "undo", "relevel", "--opt-in-relevel"],
        ];
        foreach (var r in refused)
        {
            Assert.True(CommandPolicy.NeedsToken(r), "never a read: " + Line(r));
            var e = Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), Line(r));
            Assert.Equal("refused", e.Code, "refused: " + Line(r));
        }
    }

    [Test]
    public static void Xfix_writer_shapes_are_exact()
    {
        string[][] refused =
        [
            // the houseCARL apply on a port and its dry run stay on the command line
            ["xfix", "stacked", "--apply"], ["xfix", "--apply", "write", "stacked"], ["xfix", "WRITE", "stacked", "--apply"], ["xfix", "Undo", "20261222-101500-ab12", "--apply"],
            // a port the writer does not take, another case, a second word, a path, options the window has no use for
            ["xfix", "write", "assets"], ["xfix", "write", "STACKED"], ["xfix", "write", "stacked-duplicates"], ["xfix", "write"], ["xfix", "write", "stacked", "gear"],
            ["xfix", "write", "stacked", "--allow-overwrite"], ["xfix", "write", "stacked", "--out", @"C:\x\P.esp"], ["xfix", "write", "stacked", "--plugins", @"C:\x\A.esp"],
            ["xfix", "write", "stacked", "--dry-run"], ["xfix", "write", "stacked", "--source", "lead"], ["xfix", "write", "stacked", "--esl"], ["xfix", "write", "stacked", "--apply=1"],
            ["xfix", "undo"], ["xfix", "undo", @"..\x"], ["xfix", "undo", "20261222-101500-AB12"], ["xfix", "undo", "x", "--apply"], ["xfix", "undo", "20261222-101500-ab12", "--holder", "me"],
            ["xfix", "changes", "x"], ["xfix", "changes", "--all"], ["xfix", "write", "stacked", "--workspace", @"C:\other"],
        ];
        foreach (var r in refused)
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), Line(r)).Code, "refused: " + Line(r));
    }

    [Test]
    public static void Itm_clean_and_eslifier_hand_off_need_a_token()
    {
        Assert.True(CommandPolicy.NeedsToken(["itm", "apply", "Snowy Paths.esp"]), "the clean is a write");
        Assert.Equal("itm|apply|Snowy Paths.esp|--workspace", string.Join("|", CommandPolicy.Build(["itm", "apply", "Snowy Paths.esp"], Ctx()).Argv.Take(4)), "built");
        Assert.True(CommandPolicy.NeedsToken(["eslifier", "open", "--launch"]), "starting ESLifier is a write");
        Assert.Equal("eslifier|open|--launch|--workspace", string.Join("|", CommandPolicy.Build(["eslifier", "open", "--launch"], Ctx()).Argv.Take(4)), "built");
        foreach (var r in new[] { new[] { "itm", "apply" }, ["itm", "apply", "A.esp", "B.esp"], ["itm", "apply", @"C:\mods\A.esp"], ["itm", "apply", "readme.txt"],
                     ["eslifier", "open", "--launch", "--eslifier", @"C:\x"] })
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => CommandPolicy.Build(r, Ctx()), Line(r)).Code, "refused: " + Line(r));
    }

    /// <summary>The token is the gate (no bypass): an Apply the dialog did not ask a token for is refused by the bridge's own
    /// one-time tokens, and a token fits exactly one command line.</summary>
    [Test]
    public static void A_token_fits_one_apply_once()
    {
        var t = new WriteTokens();
        string[] apply = ["xfix", "write", "stacked", "--apply", "--json"];
        var tok = t.Issue(apply);
        Assert.False(t.Consume(tok, ["xfix", "write", "keywords", "--apply", "--json"]), "not for another port");
        Assert.False(t.Consume(tok, apply), "and gone after a wrong try");
        var tok2 = t.Issue(apply);
        Assert.True(t.Consume(tok2, apply), "the asked one runs once");
        Assert.False(t.Consume(tok2, apply), "never twice");
    }
}
