using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Lane concordwrite1221: the host's part of Fix it. fixit and the load order previews are checks (no token); a
/// change of MO2's lists (mo2 set / undo --apply) and the change window's own steps need the confirm dialog's token.</summary>
public static class WriteSideHostTests
{
    [Test]
    public static void Previews_read_and_applies_need_a_token()
    {
        Assert.False(CommandPolicy.NeedsToken(["fixit"]), "fixit reads");
        Assert.False(CommandPolicy.NeedsToken(["fixit", "--json"]), "fixit --json reads");
        Assert.False(CommandPolicy.NeedsToken(["mo2", "set", "--mod", "A", "--off", "--json"]), "a set preview reads");
        Assert.False(CommandPolicy.NeedsToken(["mo2", "undo", "20261221-210000"]), "an undo preview reads");
        Assert.False(CommandPolicy.NeedsToken(["mo2", "changes", "--json"]), "changes reads");
        Assert.False(CommandPolicy.NeedsToken(["mo2", "status"]), "status reads");
        Assert.False(CommandPolicy.NeedsToken(["mo2", "list", "--json"]), "list reads: the Fix it page's picker");
        Assert.True(CommandPolicy.NeedsToken(["mo2", "set", "--mod", "A", "--off", "--apply"]), "applying a change is a write");
        Assert.True(CommandPolicy.NeedsToken(["mo2", "undo", "20261221-210000", "--apply"]), "applying an undo is a write");
        Assert.False(CommandPolicy.NeedsToken(["mo2", "set", "--mod", "A", "--off", "--with-plugins", "--json"]), "its preview reads");
        Assert.True(CommandPolicy.NeedsToken(["mo2", "set", "--mod", "A", "--off", "--with-plugins", "--apply"]), "a mod with its plugins is a write");
        Assert.True(CommandPolicy.NeedsToken(["mo2", "rollback"]), "rollback stays a write");
        Assert.True(CommandPolicy.NeedsToken(["mo2", "begin", "--reason", "x"]), "begin stays a write");
        Assert.True(CommandPolicy.NeedsToken(["mo2"]), "mo2 alone is not known to be a read");
    }

    /// <summary>Lane concordwrite2_1221: the link patch's preview, its list and the undo preview read; writing the patch,
    /// undoing it and the cleaned save copy need the token.</summary>
    [Test]
    public static void Link_patch_and_cleaned_copy_need_a_token()
    {
        Assert.False(CommandPolicy.NeedsToken(["fixit", "links", "--json"]), "the link preview reads");
        Assert.False(CommandPolicy.NeedsToken(["fixit", "changes", "--json"]), "the patches written: a read");
        Assert.False(CommandPolicy.NeedsToken(["fixit", "undo", "20261221-213000-c3d4"]), "an undo preview reads");
        Assert.True(CommandPolicy.NeedsToken(["fixit", "links", "--apply"]), "writing the patch is a write");
        Assert.True(CommandPolicy.NeedsToken(["fixit", "links", "--plugin", "A.esp", "--apply"]), "with options too");
        Assert.True(CommandPolicy.NeedsToken(["fixit", "undo", "20261221-213000-c3d4", "--apply"]), "undoing it is a write");
        Assert.True(CommandPolicy.NeedsToken(["saves", "clean", "Save 212", "--yes"]), "the cleaned copy is a write");
    }
}
