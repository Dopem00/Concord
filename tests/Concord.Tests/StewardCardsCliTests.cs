using System.Text.Json.Nodes;

namespace Concord.Tests;

/// <summary>Lane guistewardcards1221: what Concord Desktop's SkySteward cards read from the CLI.</summary>
public static class StewardCardsCliTests
{
    [Test]
    public static void Installs_show_json_writes_the_history_for_the_window()
    {
        using var s = new Sandbox();
        var (code, text) = s.Run("installs", "show", "--json");
        Assert.Equal(0, code, "no capture folder is an answer, not a failure: " + text);
        var none = JsonNode.Parse(File.ReadAllText(s.State("installs.json")))!;
        Assert.Equal("concord-installs/1", none["format"]!.ToString(), "format");
        Assert.True(none["capture_folder"] == null, "no capture folder yet");
        Assert.Equal(Path.Combine(s.Ws, "installs"), none["suggested_folder"]!.ToString(), "the folder to give Concord Capture");
        StewardInstallsCliTests.Capture(s);
        (code, text) = s.Run("installs", "show", "--json");
        Assert.Equal(0, code, text);
        var doc = JsonNode.Parse(File.ReadAllText(s.State("installs.json")))!;
        Assert.Equal(Path.Combine(s.Ws, "installs"), doc["capture_folder"]!.ToString(), "the capture folder read");
        var folder = doc["folders"]!.AsArray().Single()!;
        Assert.Equal("Config Mod", folder["mod"]!.ToString(), "the recorded folder");
        var ev = folder["applied"]!.AsArray().Single()!;
        Assert.Equal("config.7z", ev["archive"]!.ToString(), "its archive");
        Assert.Equal(9001, (int)ev["nexus_mod"]!, "its Nexus page");
        Assert.True(ev["version"] == null && ev["version_unknown_reason"]!.ToString() == "asked", "an unknown version says why");
        Assert.Equal("available", ev["choices"]!.ToString(), "the installer choices' state");
        Assert.True(doc["gaps"]!["unrecorded"]!.AsArray().Any(r => r!["folder"]!.ToString() == "Dll Mod"), "a folder with no recorded installation is a gap");
        Assert.Equal(0, doc["problems"]!.AsArray().Count, "no problems");
    }

    [Test]
    public static void Capabilities_name_the_steward_cards()
    {
        using var s = new Sandbox();
        var text = s.Run("capabilities", "--json").Text;
        foreach (var c in new[] { "steward-patches", "steward-catalog", "steward-search", "steward-age", "installs-json", "steward-author", "steward-tracking" })
            Assert.True(text.Contains($"\"{c}\""), "capability " + c);
    }

    /// <summary>The Wave 1-2 cards of Concord Desktop (since it last worked, plugin slots, dark faces, ITM copies) show only
    /// when the concord.exe beside the window names them (lane concord_desktop_wave2_ui).</summary>
    [Test]
    public static void Capabilities_name_the_wave2_cards()
    {
        using var s = new Sandbox();
        var text = s.Run("capabilities", "--json").Text;
        foreach (var c in new[] { "ledger-since-good", "eslifier-slots", "darkface", "itm-json" })
            Assert.True(text.Contains($"\"{c}\""), "capability " + c);
    }

    /// <summary>The Wave 3-4 additions (the Navmesh page, the crash loop, health fix plan and cell bisect cards) show only
    /// when the concord.exe beside the window names them (lane concord_desktop_wave3_ui).</summary>
    [Test]
    public static void Capabilities_name_the_wave3_cards()
    {
        using var s = new Sandbox();
        var text = s.Run("capabilities", "--json").Text;
        foreach (var c in new[] { "navmesh", "crash-loop-json", "health-plan-json", "bisect-cell-json" })
            Assert.True(text.Contains($"\"{c}\""), "capability " + c);
    }
}
