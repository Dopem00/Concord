using Concord.Core.Mo2;
using Concord.Core.Setup;

namespace Concord.Tests;

/// <summary>init's setup check (lane perfai1221, no-AI test finding 9a: 34 s with one static line). Each mod folder is
/// listed once instead of one lookup per file per mod (13.5 s -> 1 s on 4,225 mods), with the same answers, and the
/// check prints a line per step (what, N of 6, seconds) that the window's loading panel shows.</summary>
public static class InitSpeedTests
{
    private static Sandbox Box()
    {
        var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/SN Mod/SKSE/Plugins/SkyrimNet.dll"] = "x",
            ["mods/Sources/Scripts/Source/Form.psc"] = "Function SendModEvent() native",
            ["mods/Sources/Scripts/Source/Actor.psc"] = "",
            ["mods/Sources/Scripts/Source/Quest.psc"] = "",
            ["mods/Off Mod/SKSE/Plugins/MCMMemory.dll"] = "x",
            ["mods/Folder Mod/SKSE/Plugins/devbench.dll/readme.txt"] = "a folder named like the file",
        });
        // Off Mod disabled; the others enabled
        sb.Write("profiles/Test/modlist.txt", "+SN Mod\n+Sources\n-Off Mod\n+Folder Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("game/Papyrus Compiler/PapyrusCompiler.exe", "x");
        return sb;
    }

    [Test]
    public static void Setup_check_answers_as_before_from_listed_folders()
    {
        using var sb = Box();
        var lines = new List<string>();
        var r = Preflight.Run(new Instance(sb.Root), "Test", null, lines.Add);
        var c = r.Checks.ToDictionary(x => x.Id);
        Assert.Equal("ok", c["skyrimnet"].Status, "an enabled mod's file is found");
        Assert.Contains("SN Mod", c["skyrimnet"].Detail, "and named");
        Assert.Equal("off", c["mcm_memory"].Status, "a disabled mod's file: installed but disabled");
        Assert.Contains("Off Mod", c["mcm_memory"].Detail, "and named");
        Assert.Equal("info", c["devbench"].Status, "a FOLDER named devbench.dll is no file");
        Assert.Equal("ok", c["papyrus_compiler"].Status, "Scripts\\Source in a mod: vanilla and SKSE sources found");
        Assert.Contains("6 of 6: setup questions", string.Join("\n", lines), "the last step");
        Assert.Equal(7, lines.Count, "the mod list line + one line per step");
        Assert.Contains("mods enabled, 1 disabled", lines[0], "the mod list read once, both counts");
        Assert.True(lines.All(l => l.StartsWith("setup check: ") && l.Contains(" s so far)")), "each line: what, and seconds");
        Assert.True(Enumerable.Range(1, 6).All(i => lines.Any(l => l.Contains($" {i} of 6: "))), "N of 6 for every step");
    }

    [Test]
    public static void Mod_files_list_each_folder_once_and_match_the_disk()
    {
        using var sb = Box();
        var mods = Path.Combine(sb.Root, "mods");
        var f = new Preflight.ModFiles(mods);
        Assert.True(f.Has("SN Mod", "skse/plugins/SKYRIMNET.DLL"), "any case, either slash");
        Assert.True(f.Has("SN Mod", @"SKSE\Plugins\SkyrimNet.dll"), "backslashes");
        Assert.False(f.Has("SN Mod", "SKSE/Plugins/Other.dll"), "a file that is not there");
        Assert.False(f.Has("Folder Mod", "SKSE/Plugins/devbench.dll"), "a folder is no file");
        Assert.True(f.Has("Folder Mod", "SKSE/Plugins/devbench.dll", dir: true), "but it is a folder");
        Assert.False(f.Has("No Such Mod", "SKSE/Plugins/SkyrimNet.dll"), "a mod folder that is gone");
        var listed = f.Listed;
        Assert.False(f.Has("Config Mod", "Scripts/McmRecorder_Player.pex"), "no Scripts folder");
        Assert.False(f.Has("Config Mod", "Scripts/Source", dir: true), "no Scripts folder");
        Assert.Equal(listed + 1, f.Listed, "a mod without the folder: only its top folder is listed, once");
        foreach (var rel in new[] { "SKSE/Plugins/SkyrimNet.dll", "SKSE/Plugins/MCMMemory.dll", "Scripts/Source" })
            foreach (var m in Directory.GetDirectories(mods).Select(Path.GetFileName))
                Assert.Equal(File.Exists(Path.Combine(mods, m!, rel)) || rel == "Scripts/Source" && Directory.Exists(Path.Combine(mods, m!, rel)),
                    f.Has(m!, rel, dir: rel == "Scripts/Source"), $"{m} {rel}: the disk's answer");
    }

    /// <summary>The page's list of rows is made from the folders the check has read: 4,000 mods asked again, four files
    /// each, took 0.9 s of its 2 (23 Dec). A file put there after the check shows whether a folder was looked at again.</summary>
    [Test]
    public static void The_checklist_reads_no_mod_folder_again()
    {
        using var sb = Box();
        sb.Write("mods/SN Mod/SKSE/Plugins/TheWatcher.dll", "MZ");
        var inst = new Instance(sb.Root);
        var pre = Preflight.Run(inst, "Test");
        sb.Write("mods/Config Mod/SKSE/Plugins/BlackBox.dll", "MZ");
        var said = string.Join("\n", Checklist.Build(pre, inst, "solo", []).Rows.Select(r => r.Detail));
        Assert.Contains("The Watcher", said, "a recorder the check could see");
        Assert.False(said.Contains("BlackBox"), "no folder is listed or asked a second time");
        Assert.Contains("BlackBox", string.Join("\n", Checklist.Build(Preflight.Run(inst, "Test"), inst, "solo", []).Rows.Select(r => r.Detail)), "the next check sees it");
    }

    [Test]
    public static void Init_prints_the_steps_for_the_loading_panel()
    {
        using var sb = Box();
        var (code, text) = sb.Run("init", "--instance", sb.Root, "--profile", "Test", "--no-default");
        Assert.True(code is 0 or 2, $"done; 2 = blocked by the sandbox's missing game ({code})");
        Assert.Contains("setup check: read the mod list: 5 mods enabled, 1 disabled", text, "the first step");
        Assert.Contains("setup check: 6 of 6: setup questions", text, "the last step");
        Assert.True(text.IndexOf("6 of 6", StringComparison.Ordinal) < text.IndexOf("setup check: ", text.IndexOf("6 of 6", StringComparison.Ordinal), StringComparison.Ordinal),
            "the step lines come before the summary line");
    }
}
