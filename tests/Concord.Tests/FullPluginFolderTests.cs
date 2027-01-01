using System.Text.Json.Nodes;
using Concord.Core.Extract;

namespace Concord.Tests;

/// <summary>SKSE\Plugins of a long list holds hundreds of settings files. Every value here is made up.</summary>
public static class FullPluginFolderTests
{
    private static Dictionary<string, string> Snow(string more = "")
    {
        var mods = new Dictionary<string, string>();
        for (var i = 0; i < 9; i++)
        {
            mods[$"mods/Snow {i}/SKSE/Plugins/Snow{i}.dll"] = $"\0Data/SKSE/Plugins/Snow{i}.ini\0fDepth\0sPassword\0sVoice\0iHotkey\0";
            mods[$"mods/Snow {i}/SKSE/Plugins/Snow{i}.ini"] = $"[General]\n; how deep the snow is\nfDepth = 0.{i}\n{more}";
            mods[$"mods/Many Sounds/Sound/Defs/sound{i}.ini"] = "[Sound]\nloud = 1\n";
        }
        return mods;
    }

    /// <summary>With eight or more settings files in SKSE\Plugins (every list has them) none was shown: the folder was taken
    /// for one of definitions. One file per perk or sound, with no DLL to read it, stays data.</summary>
    [Test]
    public static void Settings_of_skse_plugins_are_shown_however_many_there_are()
    {
        using var sb = new Sandbox(Snow());
        Assert.Contains("fDepth", sb.Run("sheet", "Snow 4").Text, "one mod asked for by name");
        sb.Run("sheet");
        Assert.True(File.Exists(Path.Combine(sb.Ws, "state", "sheets", "Snow 7.json")), "all mods: each has its page");
        Assert.False(File.Exists(Path.Combine(sb.Ws, "state", "sheets", "Many Sounds.json")), "a folder of definitions stays data");
    }

    /// <summary>These files come to the sheet, the settings page and the export for the first time: their passwords do not.</summary>
    [Test]
    public static void Their_passwords_are_covered_on_sheet_page_and_export()
    {
        const string plain = "hunter-snow", label = "sk-" + "snow0123456789abcdef";
        using var sb = new Sandbox(Snow($"sPassword = {plain}\nsVoice = {label}\niHotkey = 42\n"));
        sb.FakeRecords();
        var said = sb.Run("sheet", "Snow 4").Text + sb.Run("sheet").Text + sb.Run("settings", "page").Text;
        var export = Path.Combine(sb.Ws, "export.json");
        said += sb.Run("settings", "export", "--out", export).Text + sb.Run("dossier", "Snow 4").Text + sb.Run("settings", "find", "sPassword").Text;
        var page = File.ReadAllText(sb.State("settings-page.json"));
        var rows = JsonNode.Parse(page)!["rows"]!.AsArray();
        Assert.Equal(9, rows.Count(r => r![0]!.ToString().EndsWith("sPassword", StringComparison.Ordinal)), "each file's password has its row: " + said);
        Assert.Equal(9, rows.Count(r => r![0]!.ToString().EndsWith("iHotkey", StringComparison.Ordinal) && r[8]?.ToString() == "42"), "and the hotkey its value");
        Assert.Contains("42", File.ReadAllText(export), "the export has the rest");
        foreach (var file in Directory.GetFiles(Path.Combine(sb.Ws, "state"), "*", SearchOption.AllDirectories).Append(export))
            foreach (var s in new[] { plain, label }) Assert.False(File.ReadAllText(file).Contains(s) || said.Contains(s), $"{s} in {Path.GetFileName(file)}");
        Assert.Contains(Secrets.Mask, File.ReadAllText(Path.Combine(sb.Ws, "state", "sheets", "Snow 7.json")), "the sheet says that there is one");
    }
}
