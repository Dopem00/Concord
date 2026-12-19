using Concord.Core.Deliver;
using Concord.Core.Extract;

namespace Concord.Tests;

/// <summary>Review 3, findings 1 and 2: one INI line parser for extraction and the patcher - section headers with a
/// trailing comment, tab / '#' / quoted same-line comments, and the self-check refusing a key the file holds twice.</summary>
public static class IniLineTests
{
    private static Dictionary<string, string> Set(string key, string value) => new() { [key] = value };

    private static ConfigKey Key(string text, string key) =>
        ConfigExtractor.Keys("ini", text).Single(k => k.Key == key);

    [Test]
    public static void Section_header_with_a_trailing_comment_keeps_its_section()
    {
        const string text = "[Player] ; you\nfScale = 1.0\n[NPC] ; others\nfScale = 1.0\n";
        var keys = ConfigExtractor.Keys("ini", text).Select(k => k.Key).ToList();
        Assert.Equal("Player.fScale|NPC.fScale", string.Join("|", keys), "each fScale keeps its section");
        var r = ConfigPatcher.Patch(".ini", text, Set("Player.fScale", "2.0"));
        Assert.Equal(0, r.Problems.Count, string.Join("; ", r.Problems));
        Assert.Equal("[Player] ; you\nfScale = 2.0\n[NPC] ; others\nfScale = 1.0\n", r.Text, "only the Player line changes");
        Assert.Equal("a", ConfigExtractor.Keys("ini", "[a] ; see [b]\nk=1\n")[0].Key[..1], "a ']' in the header comment is not the section's end");
    }

    [Test]
    public static void Decided_key_under_a_commented_header_is_found_not_appended()
    {
        const string text = "[General] ; main options\nfDelay = 1.0\n";
        var r = ConfigPatcher.Patch(".ini", text, Set("General.fDelay", "2.0"));
        Assert.Equal(0, r.Problems.Count, string.Join("; ", r.Problems));
        Assert.Equal("[General] ; main options\nfDelay = 2.0\n", r.Text, "patched in place, no second [General]");
    }

    [Test]
    public static void Tab_and_hash_comments_leave_the_value()
    {
        const string text = "[A]\nfDelay = 1.0\t; seconds\nbOn = 1 # flag\nsText = Don't ; x\n";
        var d = Key(text, "A.fDelay");
        Assert.Equal("1.0", d.Value, "tab-led comment is not part of the value");
        Assert.Contains("seconds", d.Help ?? "", "the comment is the help");
        Assert.Equal("1", Key(text, "A.bOn").Value, "'#' after a space starts a comment");
        Assert.Equal("Don't", Key(text, "A.sText").Value, "an apostrophe inside the value is not a quote");
        var r = ConfigPatcher.Patch(".ini", text, Set("A.fDelay", "2.5"));
        Assert.Equal(0, r.Problems.Count, string.Join("; ", r.Problems));
        Assert.Contains("fDelay = 2.5\t; seconds\n", r.Text, "the comment and its tab survive the patch");
    }

    [Test]
    public static void Quoted_semicolon_is_part_of_the_value()
    {
        const string text = "[A]\nk2 = \"x ; y\" ; note\nk3 = 1\n";
        Assert.Equal("\"x ; y\"", Key(text, "A.k2").Value, "the quoted ' ;' stays in the value");
        var r = ConfigPatcher.Patch(".ini", text, Set("A.k2", "z"));
        Assert.Equal(0, r.Problems.Count, string.Join("; ", r.Problems));
        Assert.Contains("k2 = z ; note\n", r.Text, "the whole quoted value is replaced, the comment kept");
        Assert.False(r.Text.Contains("y\""), "no half of the old value is left");
    }

    [Test]
    public static void Key_the_file_holds_twice_is_refused()
    {
        var r = ConfigPatcher.Patch(".ini", "[A]\nk = 1\n[A]\nk = 2\n", Set("A.k", "3"));
        Assert.True(r.Problems.Any(p => p.Contains("ambiguous")), "a repeated section makes the key ambiguous: " + string.Join("; ", r.Problems));
        var dup = ConfigPatcher.Patch(".ini", "[A]\nk = 1\nk = 2\nj = 0\n", Set("A.j", "1"));
        Assert.Equal(0, dup.Problems.Count, "an unambiguous key of the same file still patches: " + string.Join("; ", dup.Problems));
    }

    [Test]
    public static void Crlf_lines_parse_and_keep_their_endings()
    {
        const string text = "[General] ; x\r\nfDelay = 1.0\t; s\r\n";
        Assert.Equal("1.0", Key(text, "General.fDelay").Value, "no '\\r' in the value");
        var r = ConfigPatcher.Patch(".ini", text, Set("General.fDelay", "3"));
        Assert.Equal(0, r.Problems.Count, string.Join("; ", r.Problems));
        Assert.Equal("[General] ; x\r\nfDelay = 3\t; s\r\n", r.Text, "CRLF kept");
    }
}
