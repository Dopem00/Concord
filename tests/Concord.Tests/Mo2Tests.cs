using Concord.Core.Mo2;

namespace Concord.Tests;

/// <summary>Reading MO2's own files the way Qt writes them.</summary>
public static class Mo2Tests
{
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
