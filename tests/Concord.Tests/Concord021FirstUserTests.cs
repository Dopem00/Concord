using System.Diagnostics;
using Concord.Cli;
using Concord.Core;
using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>What a first user of the packed 0.2.1 ran into (try021_1223, 23 Dec): the setup page's words, the time left of the
/// plugin check, and what an undo leaves in MO2's lists.</summary>
public static class Concord021FirstUserTests
{
    [Test]
    public static void Another_profile_selected_in_MO2_is_a_note_in_plain_words()
    {
        using var sb = new Sandbox();
        var ini = Path.Combine(sb.Root, "ModOrganizer.ini");
        File.WriteAllText(ini, File.ReadAllText(ini).Replace("selected_profile=Test", "selected_profile=My other list"));
        var inst = new Instance(sb.Root);
        var row = Checklist.Build(Preflight.Run(inst, "Test"), inst, "solo", [], null, @"C:\Concord\concord.exe").Rows.Single(r => r.Id == "mo2");
        Assert.Equal("warn", row.Status, "a warning, not missing");
        Assert.Contains("'My other list' selected", row.Detail, "names the profile MO2 has");
        Assert.Contains("you can go on", row.Fix ?? "", "says it is no lock");
        Assert.Contains("'Test'", row.Fix ?? "", "names the profile Concord reads");
        foreach (var no in new[] { "workspace", "concord init", "--" })
            Assert.False((row.Detail + row.Fix).Contains(no), $"plain words, not '{no}': {row.Detail} / {row.Fix}");
    }

    [Test]
    public static void The_SKSE_row_names_the_file_that_is_missing()
    {
        using var sb = new Sandbox();
        var pe = Path.Combine(AppContext.BaseDirectory, "Concord.Core.dll");
        var game = Path.Combine(sb.Root, "game");
        File.Copy(pe, Path.Combine(game, "SkyrimSE.exe"));
        var p = FileVersionInfo.GetVersionInfo(pe).FileVersion!.Replace(", ", ".").Split('.');
        var dll = $"skse64_{p[0]}_{p[1]}_{p[2]}.dll";
        string Skse() => Preflight.Run(new Instance(sb.Root), "Test").Checks.Single(c => c.Id == "skse").Detail;

        Assert.Contains($"no {dll} and skse64_loader.exe", Skse(), "both are missing");
        File.WriteAllText(Path.Combine(game, dll), "dll");
        Assert.Contains("no skse64_loader.exe", Skse(), "only the loader is missing");
        Assert.False(Skse().Contains(dll), "the DLL is there: not named as missing");
        File.Delete(Path.Combine(game, dll));
        File.Copy(pe, Path.Combine(game, "skse64_loader.exe"));
        Assert.Contains($"no {dll} for", Skse(), "only the DLL is missing");
    }

    [Test]
    public static void No_time_left_before_a_third_of_the_parts_answered()
    {
        Assert.Equal("1 of 12 parts answered, the time left shows later", HcCheck.Words(12, 1, 3, 94_620, 60_000), "one part says nothing about the rest");
        Assert.Equal("3 of 12 parts answered, the time left shows later", HcCheck.Words(12, 3, 3, 13_260, 60_000), "still too few");
        Assert.Equal("about 3 min left", HcCheck.Words(12, 4, 3, 185, 60_000), "a third is in");
    }

    [Test]
    public static void Undo_after_MO2_wrote_its_lists_says_what_to_do()
    {
        using var sb = XfixWriteTests.KeywordSandbox();
        var plugins = Path.Combine(sb.Root, "profiles", "Test", "plugins.txt");
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            var (code, text) = sb.Run("mo2", "set", "--plugin", "Mod.esp", "--off", "--reason", "test", "--apply");
            Assert.Equal(0, code, text);
            var id = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(sb.Ws, "state", "mo2-changes"), "*.json").Single());
            File.WriteAllText(plugins, "# written by MO2\r\n" + File.ReadAllText(plugins));
            (code, text) = sb.Run("mo2", "undo", id, "--apply");
            Assert.Equal(1, code, "refused: " + text);
            Assert.Contains("MO2 writes its lists again each time it opens", text, "why");
            Assert.Contains("Change it back in MO2", text, "what to do");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    [Test]
    public static void Undoing_a_patch_unticks_its_plugin_too()
    {
        using var sb = XfixWriteTests.KeywordSandbox();
        var plugins = Path.Combine(sb.Root, "profiles", "Test", "plugins.txt");
        const string Patch = "Concord - Clean Invalid Keywords Patch";
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            Assert.Equal(0, sb.Run("xfix", "write", "keywords").Code, "preview");
            var (code, text) = sb.Run("xfix", "write", "keywords", "--apply");
            Assert.Equal(0, code, text);
            // the person turns it on in MO2, plays, and takes it back later
            var modlist = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
            File.WriteAllLines(modlist, new[] { "+" + Patch }.Concat(File.ReadAllLines(modlist).Where(l => !l.EndsWith(Patch))));
            File.AppendAllText(plugins, $"*{Patch}.esp\n");
            var listed = sb.Run("xfix", "changes", "--json").Text;
            var id = System.Text.RegularExpressions.Regex.Match(listed, @"\d{8}-\d{6}-[0-9a-f]{4}").Value;
            (code, text) = sb.Run("xfix", "undo", id, "--apply");
            Assert.Equal(0, code, text);
            Assert.False(SafeMoveTests.IsOn(sb, Patch), "the mod is off");
            Assert.False(File.ReadAllLines(plugins).Contains($"*{Patch}.esp"), "no ticked plugin that is gone (Home said a plugin's file is missing): " + text);
            Assert.True(File.ReadAllLines(plugins).Contains("*Mod.esp"), "the other plugins stay ticked");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    [Test]
    public static void The_readmes_say_unzip_first_and_not_into_the_MO2_folder()
    {
        var root = DocsTextTests.Repo();
        foreach (var rel in new[] { "README.md", Path.Combine("src", "Concord.Desktop", "README-Desktop.txt") })
        {
            var text = File.ReadAllText(Path.Combine(root, rel));
            Assert.Contains("Do not start it from inside the zip", text, rel);
            Assert.Contains("outside your Mod Organizer 2 folder", text, rel);
        }
    }
}
