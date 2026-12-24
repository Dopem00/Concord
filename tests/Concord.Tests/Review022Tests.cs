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
    public static void A_plugin_named_in_the_code_page_is_ticked_not_added_twice() => OnRussianWindows(sb =>
    {
        var profile = Lists(sb, "-Мечи", "*Base.esm\r\nМеч.esp\r\n*Last.esp\r\n", "Base.esm\r\nМеч.esp\r\nLast.esp\r\n");
        var p = Mo2Edit.PlanWithPlugins(profile, "Мечи", true, _ => ["Меч.esp"], _ => null);
        Assert.Equal("*Base.esm\r\n*Меч.esp\r\n*Last.esp\r\n", Cyrillic.GetString(p.Files["plugins.txt"]), "its own line ticked, no second line");
        Assert.True(!p.Files.ContainsKey("loadorder.txt"), "the order stays");
    });

    [Test]
    public static void A_plugin_named_in_the_code_page_is_unticked_with_its_mod() => OnRussianWindows(sb =>
    {
        var profile = Lists(sb, "+Мечи", "*Base.esm\r\n*Меч.esp\r\n*Last.esp\r\n", "Base.esm\r\nМеч.esp\r\nLast.esp\r\n");
        var p = Mo2Edit.PlanWithPlugins(profile, "Мечи", false, _ => ["Меч.esp"], _ => null, x => x == "Last.esp" ? ["Меч.esp"] : []);
        Assert.Equal("*Base.esm\r\nМеч.esp\r\n*Last.esp\r\n", Cyrillic.GetString(p.Files["plugins.txt"]), "unticked");
        Assert.Contains("until you untick \"Last.esp\" too", p.Warnings[0], "who needs it is said");
    });

    [Test]
    public static void A_new_plugin_is_written_in_the_code_page_or_refused() => OnRussianWindows(sb =>
    {
        var profile = Lists(sb, "-Мечи", "*Base.esm\r\n", "Base.esm\r\n");
        var p = Mo2Edit.PlanWithPlugins(profile, "Мечи", true, _ => ["Меч.esp"], _ => null);
        Assert.Equal("*Base.esm\r\n*Меч.esp\r\n", Cyrillic.GetString(p.Files["plugins.txt"]), "plugins.txt in the code page");
        Assert.Equal("Base.esm\r\nМеч.esp\r\n", Encoding.UTF8.GetString(p.Files["loadorder.txt"]), "loadorder.txt in UTF-8");
        var said = "";
        try { Mo2Edit.PlanWithPlugins(profile, "Мечи", true, _ => ["剣.esp"], _ => null); }
        catch (InvalidOperationException e) { said = e.Message; }
        Assert.Contains("Give the plugin file a name in plain letters", said, "a letter the code page lacks");
    });

    [Test]
    public static void The_profile_reads_plugin_names_in_the_code_page() => OnRussianWindows(sb =>
    {
        Lists(sb, "+Мечи", "*Меч.esp\r\nLast.esp\r\n", "Меч.esp\r\nLast.esp\r\n");
        var p = new Instance(sb.Root).Profile("Test");
        Assert.True(p.Plugins().Any(x => x.Name == "Меч.esp" && x.Active), "the plugin is found, active");
        Assert.True(!p.Problems.Any(x => x.Contains("UTF-8")), "MO2's own way to write it is no problem");
    });
}
