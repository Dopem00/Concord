using System.Text.RegularExpressions;
using Concord.Core.Decide;

namespace Concord.Tests;

/// <summary>The in-game helper has one name, the one its download has: Concord Companion (the user's word, 24 Dec 2026). The
/// window once said "Requires Concord Helper", and no player would have found a file of that name.</summary>
public static class HelperNameTests
{
    // over a line break too, with what stands at the start of a comment's or a quote's next line
    private static readonly Regex Old = new("""Concord(?:[ \t]|\r?\n[ \t]*(?:///?|\*|#|>)?[ \t]*|"[ \t]*\+?[ \t]*\r?\n?[ \t]*")+Helper\b""", RegexOptions.Compiled);
    private static readonly string[] Shown = ["README.md", "CHANGELOG.md", "NOTICE", "publish.ps1", "src", "companion", "companion-mo2", "plugin", "rules", "docs", "shipped-tools"];
    private static readonly string[] Texts = [".cs", ".js", ".mjs", ".json", ".html", ".css", ".md", ".txt", ".cpp", ".h", ".py", ".ps1", ".yaml", ".rc"];

    [Test]
    public static void Nothing_a_player_reads_says_Concord_Helper()
    {
        var root = ContractTests.Repo();
        var files = Shown.Select(s => Path.Combine(root, s)).SelectMany(p => File.Exists(p) ? [p] : Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories) : (IEnumerable<string>)[])
            .Where(f => !Regex.IsMatch(Path.GetRelativePath(root, f), @"(^|[\\/])(bin|obj|node_modules|__pycache__)[\\/]") && (Texts.Contains(Path.GetExtension(f).ToLowerInvariant()) || Path.GetExtension(f) == "")).ToList();
        Assert.True(files.Count > 300, $"only {files.Count} files looked at");
        var bad = files.SelectMany(f => { var s = File.ReadAllText(f); return Old.Matches(s).Select(m => $"{Path.GetRelativePath(root, f)}:{s.AsSpan(0, m.Index).Count('\n') + 1}"); }).ToList();
        Assert.True(bad.Count == 0, $"the in-game helper is called Concord Companion: {string.Join(", ", bad.Take(30))}");
    }

    [Test]
    public static void The_look_for_the_old_name_finds_it_over_a_line_break_too()
    {
        foreach (var s in new[] { "Requires Concord Helper: only", "**Requires Concord\n  Helper** (the", "which Concord\r\n/// Helper reaches", "\"Requires Concord \" +\n    \"Helper\"" }) Assert.True(Old.IsMatch(s), s);
        // Codex's agents, MCM Helper and the test mod are something else
        foreach (var s in new[] { "a Concord helper as a Codex agent", "Concord, MCM Helper", "Concord HelperTest A" }) Assert.False(Old.IsMatch(s), s);
    }

    [Test]
    public static void The_answer_for_a_key_names_Concord_Companion_and_the_old_words_still_find_it()
    {
        Assert.Equal("Requires Concord Companion", HotkeyVerdict.NameOf(HotkeyVerdict.Helper), "what the window and the command line show");
        foreach (var s in new[] { "helper", "companion", "Concord Companion", "Requires Concord Companion", "requires concord helper" }) Assert.Equal(HotkeyVerdict.Helper, HotkeyVerdict.Parse(s), s);
        Assert.Equal("helper", HotkeyVerdict.Helper, "the id in the notes stays: a page and a list written before still fit");
    }

    [Test]
    public static void The_line_that_says_what_to_type_says_companion()
    {
        var said = HotkeyFind.Counts(new System.Text.Json.Nodes.JsonObject
        {
            ["bindings"] = 3,
            ["verdicts"] = new System.Text.Json.Nodes.JsonArray(
                new System.Text.Json.Nodes.JsonObject { ["id"] = "helper", ["name"] = "Requires Concord Companion", ["bindings"] = 2 },
                new System.Text.Json.Nodes.JsonObject { ["id"] = "in-game", ["name"] = "Change in the game", ["bindings"] = 1 }),
        });
        Assert.True(said.Contains("--verdict companion)") && said.Contains("--verdict in-game)") && !said.Contains("--verdict helper"), said);
        foreach (var id in HotkeyVerdict.All) Assert.Equal(id, HotkeyVerdict.Parse(HotkeyVerdict.Word(id)!), "the word it says is one it takes: " + id);
    }
}
