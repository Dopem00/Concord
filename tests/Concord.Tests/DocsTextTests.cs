using System.Text.RegularExpressions;
using Concord.Cli;

namespace Concord.Tests;

/// <summary>The shipped texts the 22 Dec review checked (docs020): the public skills name only the tools tools/list shows
/// (C5), no control characters (C24), no lane or reviewer names in the CHANGELOG (C35).</summary>
public static class DocsTextTests
{
    // the private repository ships plugin\part1 as the public plugin; the public tree has it as plugin\ itself (rc020b:
    // these tests run in the public 0.2.0 tree too)
    internal static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !(Directory.Exists(Path.Combine(d.FullName, "plugin", "skills")) && File.Exists(Path.Combine(d.FullName, "CHANGELOG.md"))))
            d = d.Parent;
        return Assert.NotNull(d, "the repository").FullName;
    }

    /// <summary>The pictures under docs/images a text links that are not there; a picture of another website does not count. GitHub tells upper and lower case apart.</summary>
    internal static List<string> LostPictures(string text, IReadOnlySet<string> there) =>
        Regex.Matches(text, @"(?<!https?://(?!raw\.githubusercontent\.com/|github\.com/)[^\s""<>]*)(?<![\w-])images[/\\]([\w. %()/-]+?\.(?:png|jpe?g|gif|webp|svg|mp4))", RegexOptions.IgnoreCase)
            .Select(m => Uri.UnescapeDataString(m.Groups[1].Value)).Where(n => !there.Contains(n)).Distinct().ToList();

    /// <summary>An old release note stays online: a picture it links must stay in docs/images too.</summary>
    [Test]
    public static void No_text_links_a_picture_that_is_gone()
    {
        var there = new HashSet<string>(["new.png", "a b.png"], StringComparer.Ordinal);
        Assert.Equal("old.png, New.png, sub/s.png", string.Join(", ", LostPictures("![x](docs/images/old.png) <img src=\"https://raw.githubusercontent.com/a/b/main/docs/images/New.png\"> ![y](images/new.png) ![z](docs/images/a%20b.png) ![s](docs/images/sub/s.png) https://example.com/images/x.png", there)), "the check finds a lost one");

        var repo = Repo();
        var images = Path.Combine(repo, "docs", "images");
        var real = new HashSet<string>(Directory.Exists(images) ? Directory.GetFiles(images, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(images, f).Replace('\\', '/')) : [], StringComparer.Ordinal);
        var texts = Directory.Exists(Path.Combine(repo, "docs")) ? Directory.GetFiles(Path.Combine(repo, "docs"), "*.md", SearchOption.AllDirectories) : [];
        foreach (var file in texts.Append(Path.Combine(repo, "CHANGELOG.md")).Append(Path.Combine(repo, "README.md")))
            Assert.Equal("", string.Join(", ", LostPictures(File.ReadAllText(file), real)), Path.GetRelativePath(repo, file) + " links pictures that are not in docs/images");
    }

    private static string PublicSkills(string repo) =>
        Directory.Exists(Path.Combine(repo, "plugin", "part1")) ? Path.Combine(repo, "plugin", "part1", "skills") : Path.Combine(repo, "plugin", "skills");

    /// <summary>C5: every concord_X a public skill names is one of the ten listed tools, and every action= written after one
    /// is an action of that tool; the confirm wording is the one-time value, not a phrase.</summary>
    [Test]
    public static void Public_skills_name_only_listed_tools_and_their_actions()
    {
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(PublicSkills(Repo()), "SKILL.md", SearchOption.AllDirectories))
        {
            var skill = Path.GetFileName(Path.GetDirectoryName(file))!;
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"(?<![\w_])concord_([a-z_]+)"))
                if (!McpServer.Grouped.ContainsKey("concord_" + m.Groups[1].Value)) bad.Add($"{skill}: concord_{m.Groups[1].Value}");
            foreach (Match m in Regex.Matches(text, @"(?<![\w_])(concord_[a-z]+) action=(?:""([^""]+)""|([a-z_]+))"))
            {
                var group = m.Groups[1].Value;
                if (!McpServer.Grouped.TryGetValue(group, out var g)) continue;
                var known = g.Actions.Select(a => a.Name).Concat(McpServer.OwnActions(group)).ToHashSet();
                var value = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                var parts = value.Split("\\|");
                var prefix = parts[0].Contains(' ') ? parts[0][..parts[0].LastIndexOf(' ')] + " " : "";
                foreach (var a in parts.Select((p, i) => i == 0 ? p : prefix + p))
                    if (!known.Contains(a)) bad.Add($"{skill}: {group} action={a}");
            }
            if (text.Contains("the user, in chat")) bad.Add($"{skill}: confirm phrase");
        }
        Assert.True(bad.Count == 0, "not listed: " + string.Join("; ", bad.Distinct()));
    }

    /// <summary>Review 22 Dec, M10: the README said Concord never edits a mod or the played list, and left out the commands that
    /// write there.</summary>
    [Test]
    public static void The_readme_names_every_command_that_writes_to_the_list_or_a_mod()
    {
        var text = File.ReadAllText(Path.Combine(Repo(), "README.md"));
        var at = text.IndexOf("## Safety", StringComparison.Ordinal);
        var safety = text[at..text.IndexOf("\n## ", at + 5, StringComparison.Ordinal)];
        foreach (var c in new[] { "mo2 set", "mo2 queue", "hotkeys set", "redo apply", "plugin write --in-place", "xfix write", "darkface apply", "itm apply", "fixit links", "recipe apply", "clashes fix", "land look" })
            Assert.Contains("`" + c + "`", safety, "Safety names it");
        foreach (var old in new[] { "never edits an existing mod", "never writes it", "only reads your list" })
            Assert.False(text.Contains(old), "no longer true: " + old);
    }

    /// <summary>A Nexus user, 24 Dec: after a reinstall Concord still knew everything, and only one line of the README said
    /// where its notes are. The zip has REMOVE.txt, and each text names the buttons.</summary>
    [Test]
    public static void The_texts_say_how_to_remove_everything()
    {
        var root = Repo();
        var desktop = Path.Combine(root, "src", "Concord.Desktop");
        string Flat(string path) => Regex.Replace(File.ReadAllText(path), @"\s+", " ");
        var remove = Flat(Path.Combine(desktop, "REMOVE.txt"));
        foreach (var text in new[] { remove, Flat(Path.Combine(root, "README.md")), Flat(Path.Combine(desktop, "README-Desktop.txt")) })
        {
            Assert.Contains("Remove Concord's data", text, "the button");
            Assert.Contains("Start fresh", text, "the other button");
        }
        Assert.Contains(@"%LOCALAPPDATA%\Concord", remove, "one place");
        Assert.Contains("workspace.json", remove, "the other, told by its file");
        Assert.Contains("concord workspace remove-data", remove, "without the window");
        Assert.Contains("concord workspace fresh", Flat(Path.Combine(root, "README.md")), "the command line");
        var publish = File.ReadAllText(Path.Combine(root, "publish.ps1"));
        Assert.True(Regex.Matches(publish, @"REMOVE\.txt").Count >= 2, "publish.ps1 copies REMOVE.txt and keeps it at the top");
    }

    /// <summary>C24 and C35: the shipped notices and changelog hold no control characters, and the CHANGELOG no lane or
    /// reviewer names in its headings.</summary>
    [Test]
    public static void Shipped_texts_hold_no_control_characters_or_lane_names()
    {
        var root = Repo();
        foreach (var rel in new[] { "THIRD-PARTY-NOTICES.md", "NOTICE", "CHANGELOG.md", Path.Combine("src", "Concord.Desktop", "README-Desktop.txt"), Path.Combine("src", "Concord.Desktop", "REMOVE.txt") })
        {
            var text = File.ReadAllText(Path.Combine(root, rel));
            Assert.False(text.Any(c => c < ' ' && c is not '\n' and not '\r' and not '\t'), $"{rel}: a control character");
        }
        var log = File.ReadAllLines(Path.Combine(root, "CHANGELOG.md"));
        var lanes = log.Where(l => Regex.IsMatch(l, @"\(lanes? |\bGrok\b(?!FixTests)|\bp3\d\d\b")).ToList();
        Assert.True(lanes.Count == 0, "lane / reviewer names: " + string.Join(" | ", lanes));
    }

    /// <summary>The lead's page check of 22 Dec: credits say "with permission", never he / his (we do not know anyone's
    /// pronouns); README-Desktop.txt has no Performance mode line; nothing sends the user to MCM Bridge's Nexus page
    /// while it is hidden.</summary>
    [Test]
    public static void Shipped_texts_name_people_neutrally_and_link_no_hidden_page()
    {
        var root = Repo();
        var web = Path.Combine(root, "src", "Concord.Desktop", "web");
        var texts = new[] { "THIRD-PARTY-NOTICES.md", "NOTICE", "CHANGELOG.md", "README.md", Path.Combine("src", "Concord.Desktop", "README-Desktop.txt"), Path.Combine("companion-mo2", "README.md"), Path.Combine("companion-mo2", "VENDORED.txt") }
            .Select(rel => Path.Combine(root, rel))
            .Concat(new[] { Path.Combine(root, "plugin"), Path.Combine(root, "docs"), web }.Where(Directory.Exists)
                .SelectMany(d => Directory.EnumerateFiles(d, "*.*", SearchOption.AllDirectories)).Where(f => Path.GetExtension(f) is ".md" or ".js" or ".html" or ".txt" or ".json"))
            .Where(File.Exists).ToList();
        Assert.True(texts.Count > 60, $"{texts.Count} texts read");
        var bad = new List<string>();
        foreach (var f in texts)
        {
            var lines = File.ReadAllLines(f);
            for (var i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"\b([Hh]e|[Hh]is|[Hh]im)\b")) bad.Add($"{Path.GetRelativePath(root, f)}:{i + 1} he / his");
                if (lines[i].Contains("skyrimspecialedition/mods/193476")) bad.Add($"{Path.GetRelativePath(root, f)}:{i + 1} MCM Bridge's hidden page");
            }
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
        Assert.False(File.ReadAllText(Path.Combine(root, "src", "Concord.Desktop", "README-Desktop.txt")).Contains("Performance mode"), "README-Desktop.txt: no Performance mode line");
    }
}
