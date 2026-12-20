using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Deliver;
using Concord.Core.ReleaseKit;
using Concord.Core.Update;

namespace Concord.Tests;

/// <summary>Build round 4 (19 Dec): redo records (the hand edits an update undoes), the release kit (page pictures,
/// plugin archives) and the identity part of the release check.</summary>
public static class BuildFourTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-b4-" + name + "-").FullName;

    private const string Ini = "mods/Some Mod/SKSE/Plugins/some.ini";

    [Test]
    public static void Redo_check_tells_applied_lost_changed_and_gone()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\n" });
        var file = Path.Combine(sb.Root, Ini);
        var stock = Path.Combine(sb.Root, "stock.ini");
        File.Copy(file, stock);
        File.WriteAllText(file, "[General]\nbFeature=1\n");
        var (c1, t1) = sb.Run("redo", "add", "--mod", "Some Mod", "--file", "SKSE/Plugins/some.ini", "--change", "bFeature=0 -> 1",
            "--why", "the list needs it on", "--how", "set bFeature=1 again", "--stock", stock);
        Assert.Equal(0, c1, "add: " + t1);
        Assert.Contains("r1 recorded", t1, "the first id");
        var (c2, t2) = sb.Run("redo", "check");
        Assert.Equal(0, c2, "applied: " + t2);
        Assert.Contains("1 applied", t2, "counted");
        Assert.True(File.Exists(sb.State("redo-check.md")), "the page");

        File.Copy(stock, file, true);
        var (c3, t3) = sb.Run("redo", "check");
        Assert.Equal(1, c3, "an owed edit fails the check: " + t3);
        Assert.Contains("LOST", t3, "the stock file again");

        File.WriteAllText(file, "[General]\nbFeature=0\nbNewKey=1\n");
        Assert.Contains("CHANGED", sb.Run("redo", "check").Text, "neither edited nor stock");
        File.Delete(file);
        Assert.Contains("GONE", sb.Run("redo", "check", "Some Mod").Text, "the file is not there");

        var (c4, t4) = sb.Run("redo", "show", "r1");
        Assert.Equal(0, c4, "show: " + t4);
        Assert.Contains("set bFeature=1 again", t4, "how to redo it");
        Assert.Equal(1, sb.Run("redo", "add", "--mod", "No Such Mod", "--file", "x.ini", "--change", "c").Code, "an unknown mod folder");
        Assert.Equal(1, sb.Run("redo", "add", "--mod", "Some Mod", "--file", "missing.ini", "--change", "c").Code, "a file that is not there");
        var (c5, _) = sb.Run("redo", "drop", "r1");
        Assert.Equal(0, c5, "drop");
        Assert.Contains("no hand edits recorded", sb.Run("redo", "list").Text, "empty again");
    }

    [Test]
    public static void Redo_import_reads_the_markdown_form_once()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=1\n" });
        var md = Path.Combine(sb.Root, "REDO_AFTER_UPDATE.md");
        File.WriteAllText(md, "# Redo after an update\n\n## Standing rules\n\n- check this list first\n\n" +
                              "## Some Mod (5 Dec)\n\n- set bFeature=1 in `SKSE/Plugins/some.ini` (stock 0)\n\n" +
                              "## Not Installed Mod\n\n- recompile the patch\n");
        var (c1, t1) = sb.Run("redo", "import", md);
        Assert.Equal(0, c1, "import: " + t1);
        Assert.Contains("1 edit(s) added (1 with a file", t1, "one section names a folder here, and its file");
        Assert.Contains("Standing rules", t1, "the rest are named as skipped");
        var data = RedoRecords.Load(RedoRecords.FileFor(Path.Combine(sb.Ws, "decisions")));
        var e = data.Edits.Single();
        Assert.Equal("SKSE/Plugins/some.ini", e.File, "the file the section names");
        Assert.True(e.Sha256 != null && e.Source.Contains("as found at the import"), "hashed as found, and says so");
        Assert.Contains("0 edit(s) added", sb.Run("redo", "import", md).Text, "a second import adds nothing");
    }

    [Test]
    public static void Redo_records_reach_update_status_and_the_update_plan()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=1\n" });
        sb.FakeRecords();
        Assert.Equal(0, sb.Run("redo", "add", "--mod", "Some Mod", "--file", "SKSE/Plugins/some.ini", "--change", "bFeature=1",
            "--stock-sha", new string('0', 64)).Code, "add");
        File.WriteAllText(Path.Combine(sb.Root, Ini), "[General]\nbFeature=0\n");
        var (code, text) = sb.Run("update", "status", "--no-extract");
        Assert.Equal(0, code, "status: " + text);
        Assert.Contains("redo: 1 hand edit(s) - 1 changed", text, "update status reads the store without a baseline");

        var states = RedoRecords.CheckAll(RedoRecords.Load(RedoRecords.FileFor(Path.Combine(sb.Ws, "decisions"))), Path.Combine(sb.Root, "mods"));
        var sections = new Dictionary<string, List<(string Title, string Text)>>(StringComparer.OrdinalIgnoreCase);
        RedoRecords.MergeInto(sections, states);
        var hits = UpdatePlan.RedoFor("Some Mod", "123", sections, []);
        Assert.True(hits.Count == 1 && hits[0].Title.Contains("record r1") && hits[0].Title.Contains("[changed]"), "a redo step of the plan, with its state");
        Assert.Equal("config", hits[0].Kind, "an INI key is a config redo (tier 2)");
    }

    [Test]
    public static void Release_art_draws_three_sizes_with_text()
    {
        var dir = Temp("art");
        try
        {
            var files = ReleaseArt.Make("Example Fix", "SKSE plugin", ["requires Address Library", "GPL v3"], dir);
            Assert.Equal(3, files.Count, "three pictures");
            foreach (var f in files)
            {
                Assert.Equal((f.Width, f.Height), ReleaseArt.PngSize(f.Path) ?? (0, 0), $"{Path.GetFileName(f.Path)} is a PNG of its size");
                Assert.True(f.Ink is > 0.005 and < 0.5, $"{Path.GetFileName(f.Path)}: text drawn ({f.Ink:P1})");
            }
            Assert.True(files.Any(f => f.Path.EndsWith("ExampleFix_header_1300x372.png")), "the header's name");
            Assert.Equal(0, Directory.GetFiles(dir, "*.tmp").Length, "no temp file left");
            // a very long title shrinks to fit instead of running off the card
            var wide = ReleaseArt.Make(new string('W', 80), null, [], Path.Combine(dir, "wide"));
            Assert.True(wide.All(f => f.Ink > 0.005), "a long title still draws");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Release_art_designed_draws_the_mark_or_a_logo()
    {
        var dir = Temp("art-designed");
        try
        {
            var design = new ArtDesign { Mark = true, Nodes = ["MO2", "SKSE", "Papyrus"], Footer = "Skyrim SE / AE  ·  GPL-3.0-or-later" };
            var files = ReleaseArt.Make("Example Fix", "A crash fix for a long-standing engine bug in every build", ["requires Address Library", "GPL v3"], dir, design: design);
            Assert.Equal("ExampleFix_1920x1080.png,ExampleFix_header_1300x372.png,ExampleFix_1280x640.png,ExampleFix_mark_512.png",
                string.Join(",", files.Select(f => Path.GetFileName(f.Path))), "three cards and the mark alone");
            foreach (var f in files)
            {
                Assert.Equal((f.Width, f.Height), ReleaseArt.PngSize(f.Path) ?? (0, 0), $"{Path.GetFileName(f.Path)} is a PNG of its size");
                // bright pixels only: the navy background never counts
                Assert.True(f.Ink is > 0.01 and < 0.5, $"{Path.GetFileName(f.Path)}: mark and text drawn ({f.Ink:P1})");
            }
            // the author's own logo (here the mark just drawn) instead of the mark: no 512 picture of it
            var logo = ReleaseArt.Make("Logo Fix", "SKSE plugin", [], Path.Combine(dir, "logo"), design: new ArtDesign { Logo = files[^1].Path });
            Assert.Equal(3, logo.Count, "three cards with a logo");
            Assert.True(logo.All(f => f.Ink > 0.01), "the logo and the text drawn");
            var none = false;
            try { ReleaseArt.Make("X", null, [], Path.Combine(dir, "bad"), design: new ArtDesign { Logo = Path.Combine(dir, "nope.png") }); }
            catch (FileNotFoundException) { none = true; }
            Assert.True(none, "a missing logo is an error, not a blank card");
            Assert.Equal(0, Directory.GetFiles(dir, "*.tmp", SearchOption.AllDirectories).Length, "no temp file left");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Release_package_lays_out_the_plugin_and_passes_its_own_check()
    {
        var dir = Temp("pkg");
        try
        {
            var docs = Directory.CreateDirectory(Path.Combine(dir, "docs")).FullName;
            foreach (var n in new[] { "LICENSE.txt", "NOTICE.txt", "THIRD-PARTY-NOTICES.txt", "README.md" }) File.WriteAllText(Path.Combine(docs, n), n + "\n");
            var dll = Path.Combine(dir, "MyFix.dll");
            var pdb = Path.Combine(dir, "MyFix.pdb");
            File.WriteAllText(dll, "MZ not a real DLL");
            File.WriteAllText(pdb, "pdb bytes");
            var outDir = Path.Combine(dir, "out");
            var p = ReleasePackage.Pack(dll, pdb, "MyFix", "1.2.0", outDir, docs, null);
            Assert.Equal(Path.Combine(outDir, "MyFix-1.2.0.zip"), p.Main, "the main zip's name");
            Assert.Contains("SKSE/Plugins/MyFix.dll", string.Join("\n", p.Entries), "the DLL under SKSE/Plugins");
            Assert.Contains("SKSE/Plugins/MyFix/THIRD-PARTY-NOTICES.txt", string.Join("\n", p.Entries), "docs beside it");
            Assert.True(p.PdbEntries.Contains("MyFix.pdb") && p.PdbEntries.Contains("LICENSE.txt") && !p.PdbEntries.Contains("README.md"), "the pdb zip: the pdb and the licence files");
            var sums = File.ReadAllLines(p.Sums);
            Assert.Equal(4, sums.Length, "dll, pdb, both zips");
            Assert.True(sums.All(l => System.Text.RegularExpressions.Regex.IsMatch(l, "^[0-9a-f]{64} \\*\\S+$")), "sha256sum's format");
            var first = ReleasePackage.Sha(p.Main);
            ReleasePackage.Pack(dll, pdb, "MyFix", "1.2.0", outDir, docs, null);
            Assert.Equal(first, ReleasePackage.Sha(p.Main), "the same input gives the same zip");
            var r = ReleaseCheck.Check([p.Main, p.Pdb!], ReleaseCheck.DefaultTerms("nobody-here"), "nobody-here", []);
            Assert.Equal(0, r.Findings.Count(f => f.Severity is "error" or "warning"), "its own release check is clean: " + string.Join("; ", r.Findings.Select(f => f.What)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Release_check_finds_a_real_name_and_an_email_as_whole_words()
    {
        var dir = Temp("id");
        try
        {
            var zip = Path.Combine(dir, "Mod-1.0.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod.dll").Open(), Encoding.Unicode)) w.Write("built by Jane Public at home");
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod/README.md").Open())) w.Write("mail jane.public@example.org; Jane Publicity is a word; bugs: someone@example.com, 1+x@users.noreply.github.com");
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod/LICENSE.txt").Open())) w.Write("GPL");
            }
            var r = ReleaseCheck.Check([zip], ReleaseCheck.DefaultTerms("nobody-here"), "nobody-here", ["Jane Public", "jane.public@example.org"]);
            var errors = r.Findings.Where(f => f.Severity == "error").ToList();
            Assert.True(errors.Any(f => f.Where.EndsWith("Mod.dll") && f.What.Contains("utf-16")), "the name in UTF-16 inside the zip's DLL");
            Assert.True(errors.Any(f => f.What.StartsWith("<an identity e-mail>")), "the e-mail, by its kind");
            Assert.Equal(1, errors.Count(f => f.What.StartsWith("<an identity name>")), "the name in the DLL, not 'Jane Publicity' (whole words): " + string.Join("; ", errors.Select(f => f.What)));
            Assert.True(r.Findings.Any(f => f.Check == "e-mail" && f.Severity == "info" && f.What.Contains("someone@example.com")), "another address is a note");
            Assert.False(r.Findings.Any(f => f.What.Contains("noreply")), "a GitHub no-reply address is none");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_new_commands_are_grouped_mcp_actions()
    {
        var (redo, p1) = McpServer.Prepare("concord_update", new JsonObject { ["action"] = "redo check", ["mods"] = new JsonArray("Some Mod") });
        Assert.True(p1 == null, "redo check: " + p1);
        Assert.Equal("redo check Some Mod", string.Join(" ", redo!.Cmd!.Where(x => x != "--workspace")), "redo check's command line");
        var (add, _) = McpServer.Prepare("concord_update", new JsonObject { ["action"] = "redo add", ["mod"] = "M", ["file"] = "a.ini", ["change"] = "c", ["stock"] = new string('a', 64) });
        Assert.Contains("--stock-sha " + new string('a', 64), string.Join(" ", add!.Cmd!), "a sha256 as stock= goes as --stock-sha");
        Assert.True(McpAnnotations.ByTool.ContainsKey("concord_redo"), "annotated");
        // release art / package are CLI only (the grouped listing stays under its 32,000-character budget)
        var (_, p2) = McpServer.Prepare("concord_release", new JsonObject { ["action"] = "release art" });
        Assert.True(p2 != null, "no MCP action release art");
        var sb = new Sandbox();
        try
        {
            var dir = Path.Combine(sb.Root, "art");
            var (code, text) = sb.Run("release", "art", "--title", "T", "--line", "a", "--line", "b", "--out", dir);
            Assert.Equal(0, code, "release art on the CLI: " + text);
            Assert.Equal(3, Directory.GetFiles(dir, "*.png").Length, "three pictures, every --line taken");
        }
        finally { sb.Dispose(); }
    }
}
