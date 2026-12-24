using System.Text;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Lane review022: MO2 writes plugins.txt in the code page of this Windows, not in UTF-8.</summary>
public static class Review022Tests
{
    private static readonly Encoding Cyrillic = CodePagesEncodingProvider.Instance.GetEncoding(1251)!;

    /// <summary>A profile as MO2 leaves it on a Russian Windows.</summary>
    private static string Lists(Sandbox sb, string mod, string plugins, string order)
    {
        var profile = Path.Combine(sb.Root, "profiles", "Test");
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), mod + "\r\n+Base\r\n");
        File.WriteAllBytes(Path.Combine(profile, "plugins.txt"), Cyrillic.GetBytes(plugins));
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), order);
        return profile;
    }

    private static void OnRussianWindows(Action<Sandbox> run)
    {
        using var sb = new Sandbox();
        ListText.AnsiForTest = Cyrillic;
        try { run(sb); }
        finally { ListText.AnsiForTest = null; }
    }

    [Test]
    public static void The_profile_reads_plugin_names_in_the_code_page() => OnRussianWindows(sb =>
    {
        Lists(sb, "+Мечи", "*Меч.esp\r\nLast.esp\r\n", "Меч.esp\r\nLast.esp\r\n");
        var p = new Instance(sb.Root).Profile("Test");
        Assert.True(p.Plugins().Any(x => x.Name == "Меч.esp" && x.Active), "the plugin is found, active");
        Assert.True(!p.Problems.Any(x => x.Contains("UTF-8")), "MO2's own way to write it is no problem");
    });
}
