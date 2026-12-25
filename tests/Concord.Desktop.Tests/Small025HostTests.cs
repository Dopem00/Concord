using System.Text.Json.Nodes;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>Get ready's Skip is kept per list (uismall_1225): the page writes the row ids, the window keeps them for the
/// list it shows.</summary>
public static class Small025HostTests
{
    private static BridgeHost Host(string settings) =>
        new(new BridgeOptions { ConcordExe = Fake.Exe, SettingsPath = settings }, new FakeUi());

    private static async Task Use(BridgeHost h, string instance, string profile) =>
        Assert.True(Json.Ok(Json.Parse(await h.HandleAsync(Json.Req("workspace.use", new JsonObject { ["instance"] = instance, ["profile"] = profile })))), "workspace.use " + profile);

    private static async Task<JsonObject> Skip(BridgeHost h, string row, bool on = true) =>
        Json.Parse(await h.HandleAsync(Json.Req("settings.set", new JsonObject { ["patch"] = new JsonObject { ["skip"] = new JsonObject { ["row"] = row, ["on"] = on } } })));

    private static async Task<string> Skipped(BridgeHost h)
    {
        var r = Json.Parse(await h.HandleAsync(Json.Req("settings.get", new JsonObject())));
        return string.Join(" ", ((JsonArray)r["data"]!["skipped"]!).Select(x => x!.GetValue<string>()));
    }

    [Test]
    public static async Task SkippedRowsAreKeptPerList()
    {
        var file = Path.Combine(Temp.Dir("gui"), "settings.json");
        var one = Fake.Instance("Main");
        var two = Fake.Instance("Other");
        using (var h = Host(file))
        {
            Assert.Equal("", await Skipped(h), "no list yet: nothing skipped");
            Assert.Equal("bad-field", Json.Code(await Skip(h, "resaver")), "no list: nowhere to keep it");
            await Use(h, one, "Main");
            Assert.True(Json.Ok(await Skip(h, "resaver")) && Json.Ok(await Skip(h, "crash_logger")), "two rows skipped");
            Assert.Equal("bad-field", Json.Code(await Skip(h, @"..\x")), "row ids only");
            Assert.Equal("resaver crash_logger", await Skipped(h), "the first list's");
            await Use(h, two, "Other");
            Assert.Equal("", await Skipped(h), "another list has none");
            Assert.True(Json.Ok(await Skip(h, "loot")), "its own");
        }
        using (var h = Host(file))
        {
            Assert.Equal("loot", await Skipped(h), "a new window: the last list's");
            await Use(h, one, "Main");
            Assert.Equal("resaver crash_logger", await Skipped(h), "and the first list's");
            Assert.True(Json.Ok(await Skip(h, "resaver", false)) && Json.Ok(await Skip(h, "crash_logger", false)), "both brought back");
        }
        using (var h = Host(file))
        {
            Assert.Equal("", await Skipped(h), "nothing left of the first");
            await Use(h, two, "Other");
            Assert.Equal("loot", await Skipped(h), "the other list keeps its own");
        }
    }

    /// <summary>Two windows, on two lists and on the same one: neither save takes away what the other one skipped.</summary>
    [Test]
    public static async Task TwoWindowsKeepEachOthersSkippedRows()
    {
        var file = Path.Combine(Temp.Dir("gui"), "settings.json");
        var one = Fake.Instance("Main");
        var two = Fake.Instance("Other");
        using var a = Host(file);
        using var b = Host(file);
        await Use(a, one, "Main");
        await Use(b, two, "Other");
        Assert.True(Json.Ok(await Skip(a, "resaver")), "in the first window");
        Assert.True(Json.Ok(await Skip(b, "loot")), "in the second window");
        Assert.True(Json.Ok(await Skip(a, "loot")), "again in the first window");
        await Use(b, one, "Main");
        Assert.True(Json.Ok(await Skip(b, "crash_logger")), "the second window on the first list");
        Assert.True(Json.Ok(await Skip(a, "resaver", false)), "brought back in the first window");
        Assert.True(Json.Ok(await Skip(b, "ffmpeg")), "the second window, which has not seen that");
        using var c = Host(file);
        await Use(c, one, "Main");
        Assert.Equal("loot crash_logger ffmpeg", await Skipped(c), "the first list");
        await Use(c, two, "Other");
        Assert.Equal("loot", await Skipped(c), "the second list");
    }
}
