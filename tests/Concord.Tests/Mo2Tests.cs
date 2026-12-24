using Concord.Core.Mo2;

namespace Concord.Tests;

/// <summary>Reading MO2's own files the way Qt writes them.</summary>
public static class Mo2Tests
{
    [Test]
    public static void Lists_names_every_mod_and_plugin_with_its_tick()
    {
        var dir = Directory.CreateTempSubdirectory("concord-mo2list-").FullName;
        try
        {
            File.WriteAllLines(Path.Combine(dir, "modlist.txt"), ["# written by MO2", "+Top Mod", "-houseCARL - Skyrim Tools", "+Looks_separator", "*DLC: Dawnguard", "+Lowest Mod"]);
            File.WriteAllLines(Path.Combine(dir, "plugins.txt"), ["# written by MO2", "*A.esm", "B.esp"]);
            var list = Concord.Core.Verify.Mo2Listing.Read(dir, "Test", _ => [], DateTime.Now);
            var (mods, plugins) = (list.Mods, list.Plugins);
            Assert.Equal("Lowest Mod+|houseCARL - Skyrim Tools-|Top Mod+", string.Join("|", mods.Select(m => m.Name + (m.On ? "+" : "-"))), "the left pane's order, no separator, no game entry");
            Assert.Equal("A.esm+|B.esp-", string.Join("|", plugins.Select(p => p.Name + (p.On ? "+" : "-"))), "the plugins");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void Ini_values_unescape_like_qt()
    {
        Assert.Equal(@"C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition",
            IniFile.Value(@"@ByteArray(C:\\Program Files (x86)\\Steam\\steamapps\\common\\Skyrim Special Edition)"), "a byte-array path");
        Assert.Equal("SkyrimNet Rebuild", IniFile.Value("@ByteArray(SkyrimNet Rebuild)"), "a plain profile name");
        Assert.Equal("Türkçe Profil", IniFile.Value(@"@ByteArray(T\xc3\xbcrk\xc3\xa7\x65 Profil)"), "UTF-8 bytes in a byte array (Qt escapes the hex digit 'e' after one)");
        Assert.Equal(@"D:\Oyunlar\Skýrim", IniFile.Value(@"D:\\Oyunlar\\Sk\xfdrim"), "a character code in a plain value");
        Assert.Equal("Ğ1", IniFile.Value(@"\x11e\x31"), "Qt escapes a digit that follows an escape");
        Assert.Equal("with \"quotes\"", IniFile.Value("\"with \\\"quotes\\\"\""), "a quoted value");
        Assert.Equal(@"C:\Games\new list", IniFile.Value(@"C:\Games\new list"), "a hand-edited path with single backslashes survives");
    }
}
