using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;

namespace Concord.Tests;

/// <summary>nohousecarl_1224 (24 Dec, 0.2.2): a houseCARL whose own setting names another Mod Organizer (an AI app set it once,
/// or a second list) still checks this list: Concord starts it with a settings folder of its own and never changes the
/// person's. And a Mod Organizer that has no profile selected yet is said in plain words.</summary>
public static class HouseCarlInstanceTests
{
    private static void With(string mode, string ini, Action<string, string> body)
    {
        FakeHouseCarl.With(mode, 30, dir =>
        {
            var (mine, data) = (Path.Combine(dir, "mine"), Path.Combine(dir, "data"));
            Directory.CreateDirectory(mine);
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(mine, "ModOrganizer.ini"), ini);
            var vars = new Dictionary<string, string?> { ["HOUSECARL_DATA_DIR"] = data, ["LOCALAPPDATA"] = Path.Combine(dir, "local") };
            var before = vars.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
            var cache = HouseCarlClient.BindingCacheFile;
            try
            {
                foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
                HouseCarlClient.BindingCacheFile = Path.Combine(dir, "binding.json");
                body(mine, data);
            }
            finally
            {
                foreach (var (k, v) in before) Environment.SetEnvironmentVariable(k, v);
                HouseCarlClient.BindingCacheFile = cache;
            }
        });
    }

    private static string? Start(string instance, string profile)
    {
        HouseCarlClient.Expected = (instance, profile);
        try { HouseCarlClient.Start().Dispose(); return null; }
        catch (InvalidOperationException e) { return e.Message; }
        finally { HouseCarlClient.Expected = null; }
    }

    private const string Selected = "[General]\nselected_profile=@ByteArray(Test)\n";

    [Test]
    public static void A_houseCARL_set_to_another_Mod_Organizer_reads_this_list()
    {
        With("bound", Selected, (mine, data) =>
        {
            var setting = Path.Combine(data, "houseCARL.user.json");
            var text = new JsonObject { ["Mo2InstanceDir"] = @"D:\Other MO2" }.ToJsonString();
            File.WriteAllText(setting, text);
            var said = Start(mine, "Test");
            Assert.Null(said, "started and checked: " + said);
            Assert.Equal(mine, HouseCarlClient.BoundInstance, "it reads this list");
            Assert.Equal(text, File.ReadAllText(setting), "the person's own setting is as it was");
            Assert.Null(Start(mine, "Test"), "again, with the kept check");
        });
    }

    [Test]
    public static void The_own_settings_folder_is_kept_when_it_fits()
    {
        With("bound", Selected, (mine, data) =>
        {
            Assert.True(!HouseCarlClient.ChildEnvironment((mine, "Test"), "x.exe").ContainsKey("HOUSECARL_DATA_DIR"), "no setting: nothing replaced");
            File.WriteAllText(Path.Combine(data, "houseCARL.user.json"), new JsonObject { ["Mo2InstanceDir"] = mine }.ToJsonString());
            Assert.True(!HouseCarlClient.ChildEnvironment((mine, "Test"), "x.exe").ContainsKey("HOUSECARL_DATA_DIR"), "this list: nothing replaced");
            Assert.Equal(0, HouseCarlClient.ChildEnvironment(null, "x.exe").Count, "no workspace: nothing passed");
        });
    }

    [Test]
    public static void The_setting_beside_the_program_counts_too()
    {
        With("bound", Selected, (mine, data) =>
        {
            var exe = Path.Combine(mine, "hc", "housecarl-mcp.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(Path.Combine(mine, "hc", "houseCARL.user.json"), new JsonObject { ["Mo2InstanceDir"] = @"D:\Other MO2" }.ToJsonString());
            var own = HouseCarlClient.ChildEnvironment((mine, "Test"), exe).GetValueOrDefault("HOUSECARL_DATA_DIR");
            Assert.True(own != null && own != data && Directory.Exists(own), "a folder of Concord's: " + own);
        });
    }

    [Test]
    public static void No_profile_selected_yet_is_said_in_plain_words()
    {
        With("no-profile", "[General]\ngameName=Skyrim Special Edition\n", (mine, _) =>
        {
            var said = Start(mine, "Default") ?? "";
            Assert.Contains("none selected yet", said, "what is missing");
            Assert.Contains("select 'Default'", said, "what to do");
            Assert.True(!said.Contains("bug report"), "no bug report: " + said);
        });
    }
}
