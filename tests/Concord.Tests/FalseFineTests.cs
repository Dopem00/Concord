using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Concord never says "ready", "fine", "0" or "nothing found" when it could not look, could not
/// read or did not understand. Each fault on a made-up list, and the healthy list beside it, which stays fine.</summary>
public static class FalseFineTests
{
    // ------------------------------------------------------------------------------------------------ launch-check

    /// <summary>launch-check on the rig's list, with the made-up game's version and a PC where nothing runs.</summary>
    private static LaunchReport Launch(WontStartTests.Rig rig)
    {
        WontStart.FileVersion = f => Path.GetFileName(f) == "SkyrimSE.exe" ? (rig.Game.Length > 0 ? rig.Game : null) : Path.GetFileName(f).StartsWith("skse64_") ? "0.2.2.6" : null;
        try
        {
            var p = new Instance(rig.Root).Profile("Test");
            return LaunchCheck.Run(p, VirtualData.Build(p, new RunLog { Quiet = true }), new HashSet<string>(), null, 0, null);
        }
        finally { WontStart.FileVersion = WontStart.WindowsVersion; }
    }

    private static string Lines(LaunchReport r) => string.Join(" | ", r.Items.Select(i => $"{(i.Ok ? "ok" : "NO")} {i.Name}: {i.What}"));

    [Test]
    public static void Launch_check_stays_ready_on_a_healthy_list()
    {
        using var rig = new WontStartTests.Rig();
        var r = Launch(rig);
        Assert.True(r.Ready, Lines(r));
        Assert.Contains("READY to launch.", LaunchCheck.Render(r), "the report");
        // the logs of the last start say nothing about the next one
        File.Delete(rig.P("My Games/SKSE/skse64.log"));
        rig.CrashLog(DateTime.Now, "DllMod.dll+0001234", "00:00:20.000");
        Assert.True(Launch(rig).Ready, "an old crash does not stop the next start: " + Lines(Launch(rig)));
    }

    [Test]
    public static void Launch_check_is_not_ready_when_the_game_will_not_start()
    {
        using (var rig = new WontStartTests.Rig())
        {
            rig.Mod("Wider Roads", ("WiderRoads.esp", WontStartTests.Plugin("Skyrim.esm", "Gone.esm")));
            var r = Launch(rig);
            Assert.False(r.Ready, "a missing master: " + Lines(r));
            Assert.Contains("Gone.esm", LaunchCheck.Render(r), "and it names the master");
            Assert.Contains("WiderRoads.esp", LaunchCheck.Render(r), "and who needs it");
        }
        using (var rig = new WontStartTests.Rig())
        {
            rig.Mod("Library", true, false, ("Library.esm", WontStartTests.Plugin("Skyrim.esm")));
            rig.Mod("Wider Roads", ("WiderRoads.esp", WontStartTests.Plugin("Library.esm")));
            Assert.False(Launch(rig).Ready, "its tick is off");
        }
        using (var rig = new WontStartTests.Rig())
        {
            File.Delete(rig.P("game/skse64_1_6_1170.dll"));
            rig.Bytes("game/skse64_1_5_97.dll", [1]);
            Assert.False(Launch(rig).Ready, "SKSE for another game version");
        }
        using (var rig = new WontStartTests.Rig())
        {
            File.Delete(rig.P("game/Data/Update.esm"));
            Assert.False(Launch(rig).Ready, "one of the game's own master files is gone");
        }
    }

    [Test]
    public static void Launch_check_is_not_ready_when_it_could_not_look()
    {
        using (var rig = new WontStartTests.Rig())
        {
            rig.Mod("Broken", ("Broken.esp", [1, 2, 3]));
            var r = Launch(rig);
            Assert.False(r.Ready, "a damaged plugin is ticked: " + Lines(r));
            Assert.Contains("Broken.esp", LaunchCheck.Render(r), "and it names the plugin");
        }
        using (var rig = new WontStartTests.Rig())
        {
            // another program has it open and lets nobody read it
            rig.Mod("Busy", ("Busy.esp", WontStartTests.Plugin("Skyrim.esm")));
            using var held = new FileStream(rig.P("mods/Busy/Busy.esp"), FileMode.Open, FileAccess.Read, FileShare.None);
            var r = Launch(rig);
            Assert.False(r.Ready, "nobody knows what it needs: " + Lines(r));
        }
        using (var rig = new WontStartTests.Rig { Game = "" })
            Assert.False(Launch(rig).Ready, "the game's version was not found, so SKSE and Address Library were not compared with it");
        using (var rig = new WontStartTests.Rig())
        {
            File.Delete(rig.P("profiles/Test/plugins.txt"));
            Assert.False(Launch(rig).Ready, "plugins.txt is not there");
        }
        using (var rig = new WontStartTests.Rig())
        {
            File.WriteAllText(rig.P("profiles/Test/plugins.txt"), "# MO2\r\nLantern.esp\r\n");
            Assert.False(Launch(rig).Ready, "every tick is gone");
        }
    }

    [Test]
    public static void The_launch_check_command_says_it_too()
    {
        using var rig = new WontStartTests.Rig();
        rig.Mod("Wider Roads", ("WiderRoads.esp", WontStartTests.Plugin("Skyrim.esm", "Gone.esm")));
        var ws = rig.P("ws");
        Workspace.Init(new Instance(rig.Root), "Test", ws);
        var (code, text) = Cli("launch-check", "--workspace", ws);
        Assert.Equal(2, code, text);
        Assert.Contains("launch check: NOT READY", text, "the first line");
        Assert.Contains("Gone.esm", text, "the master");
    }

    /// <summary>The second reader's lists: each is healthy, or broken, in a way the first tests did not have.</summary>
    [Test]
    public static void Launch_check_knows_the_lists_that_look_odd()
    {
        static LaunchReport With(WontStartTests.Rig rig, string[]? ignored = null, string[]? assumed = null, string? save = null)
        {
            WontStart.FileVersion = f => Path.GetFileName(f) is "SkyrimSE.exe" or "SkyrimVR.exe" ? (rig.Game.Length > 0 ? rig.Game : null)
                : Path.GetFileName(f).StartsWith("skse64_") ? "0.2.2.6" : Path.GetFileName(f).StartsWith("sksevr_") ? "0.2.0.12" : null;
            try
            {
                var p = new Profile(new Instance(rig.Root), "Test", ignored, assumed);
                return LaunchCheck.Run(p, VirtualData.Build(p, new RunLog { Quiet = true }), new HashSet<string>(), null, 0, save);
            }
            finally { WontStart.FileVersion = WontStart.WindowsVersion; }
        }
        // healthy: a mod on Concord's ignore list, one tick left behind, a mod "as if it were on", SKSE in a Root folder, VR with what VR needs
        using (var rig = new WontStartTests.Rig())
        {
            rig.Mod("New Work", ("NewWork.esp", WontStartTests.Plugin("Skyrim.esm")));
            rig.Mod("Needs It", ("NeedsIt.esp", WontStartTests.Plugin("NewWork.esp")));
            Assert.True(With(rig, ignored: ["New Work"]).Ready, "the game loads it all the same: " + Lines(With(rig, ignored: ["New Work"])));
            File.AppendAllText(rig.P("profiles/Test/plugins.txt"), "*Removed.esp\r\n");
            var r = With(rig);
            Assert.True(r.Ready, "one old tick stops nothing: " + Lines(r));
            Assert.Contains("Removed.esp", Lines(r), "and is still said");
        }
        using (var rig = new WontStartTests.Rig())
        {
            rig.Mod("Library", false, false, ("Library.esm", WontStartTests.Plugin("Skyrim.esm")));
            rig.Mod("Roads", ("Roads.esp", WontStartTests.Plugin("Library.esm")));
            File.AppendAllText(rig.P("profiles/Test/plugins.txt"), "*Library.esm\r\n");
            Assert.False(With(rig).Ready, "the mod with its master is off");
            Assert.True(With(rig, assumed: ["Library"]).Ready, "as if it were on: " + Lines(With(rig, assumed: ["Library"])));
        }
        using (var rig = new WontStartTests.Rig())
        {
            Directory.CreateDirectory(rig.P("mods/SKSE/Root"));
            foreach (var f in new[] { "skse64_1_6_1170.dll", "skse64_loader.exe" }) File.Move(rig.P("game/" + f), rig.P("mods/SKSE/Root/" + f));
            File.WriteAllText(rig.P("profiles/Test/modlist.txt"), "+SKSE\r\n" + File.ReadAllText(rig.P("profiles/Test/modlist.txt")));
            Assert.True(With(rig).Ready, "Root Builder: " + Lines(With(rig)));
        }
        using (var rig = new WontStartTests.Rig())
        {
            // VR has an SKSE, an Address Library and a way to read the newer plugin format of its own
            File.Move(rig.P("game/SkyrimSE.exe"), rig.P("game/SkyrimVR.exe"));
            rig.Game = "1.4.15.0";
            rig.Bytes("game/Data/SkyrimVR.esm", WontStartTests.Plugin(1.7f, 1));
            Assert.True(With(rig).Headline.StartsWith("NOT READY"), "VR with the SKSE of the normal game: " + Lines(With(rig)));
            foreach (var f in new[] { "skse64_1_6_1170.dll", "skse64_loader.exe" }) File.Move(rig.P("game/" + f), rig.P("game/" + (f.EndsWith(".exe") ? "sksevr_loader.exe" : "sksevr_1_4_15.dll")));
            Assert.True(With(rig).Headline.StartsWith("NOT SURE"), "VR with the Address Library of the normal game, and no plugin says whether it needs it: " + Lines(With(rig)));
            rig.Bytes("mods/Address Library/SKSE/Plugins/version-1-4-15-0.csv", Encoding.ASCII.GetBytes("id,offset\n1,0.324.0\n5115,0089dc0\n"));
            Assert.True(With(rig).Ready, "VR: " + Lines(With(rig)));
            rig.Mod("Newer", ("Newer.esp", WontStartTests.Plugin(1.71f, 0, "Skyrim.esm")));
            Assert.True(With(rig).Headline.StartsWith("NOT SURE"), "VR may not read a plugin in the newer format: " + Lines(With(rig)));
            rig.Bytes("mods/Newer/SKSE/Plugins/SkyrimVRESL.dll", [1]);
            Assert.True(With(rig).Ready, "VR with Skyrim VR ESL Support: " + Lines(With(rig)));
            rig.Game = "";
            Assert.True(With(rig).Headline.StartsWith("NOT SURE"), "VR whose version cannot be read: " + Lines(With(rig)));
        }
        // broken: none of the ticked plugins has a file, modlist.txt is gone, plugins.txt lost its lines, a plugin cut short in its header
        using (var rig = new WontStartTests.Rig())
        {
            File.WriteAllText(rig.P("profiles/Test/modlist.txt"), File.ReadAllText(rig.P("profiles/Test/modlist.txt")).Replace('+', '-'));
            Assert.False(With(rig).Ready, "every mod is off: " + Lines(With(rig)));
            File.Delete(rig.P("profiles/Test/modlist.txt"));
            Assert.False(With(rig).Ready, "modlist.txt is gone: " + Lines(With(rig)));
        }
        using (var rig = new WontStartTests.Rig())
        {
            File.WriteAllText(rig.P("profiles/Test/loadorder.txt"), "Skyrim.esm\r\nLantern.esp\r\n");
            File.WriteAllText(rig.P("profiles/Test/plugins.txt"), "# This file was automatically generated by Mod Organizer.\r\n");
            Assert.False(With(rig).Ready, "plugins.txt is empty: " + Lines(With(rig)));
        }
        using (var rig = new WontStartTests.Rig())
        {
            rig.Mod("Cut", ("Cut.esp", WontStartTests.Plugin("Skyrim.esm", "Gone.esm")[..60]));
            Assert.False(With(rig).Ready, "cut short inside its header, its masters are not known: " + Lines(With(rig)));
        }
    }

    [Test]
    public static void Launch_check_does_not_miss_the_plugins_of_an_ignored_mod_in_a_save()
    {
        using var s = new Sandbox();
        Bytes(s, "mods/New Work/NewWork.esp", WontStartTests.Plugin("Skyrim.esm"));
        s.Write("profiles/Test/modlist.txt", "+New Work\n+Config Mod\n+Dll Mod\n");
        s.Write("profiles/Test/plugins.txt", "*NewWork.esp\n");
        var ess = Path.Combine(s.Root, "Save1.ess");
        File.WriteAllBytes(ess, SaveWith("Skyrim.esm", "NewWork.esp"));
        LaunchItem Item(params string[] ignored)
        {
            var p = new Profile(new Instance(s.Root), "Test", ignored);
            return LaunchCheck.Run(p, VirtualData.Build(p, new RunLog { Quiet = true }), new HashSet<string>(), null, 0, ess).Items.Single(i => i.Name == "save's plugins");
        }
        Assert.True(Item().Ok, Item().What);
        Assert.True(Item("New Work").Ok, "the game loads it: " + Item("New Work").What);
        File.WriteAllBytes(ess, SaveWith("Skyrim.esm", "Other.esp"));
        Assert.False(Item().Ok, "one that is not here is still named");
        File.WriteAllBytes(ess, SaveWith());
        Assert.False(Item() is { Ok: true, Sure: true }, "no list found in the save is no \"all 0 load\": " + Item().What);
    }

    /// <summary>A save without compression, with these full plugins and nothing else.</summary>
    private static byte[] SaveWith(params string[] plugins)
    {
        var names = plugins.SelectMany(p => (byte[])[(byte)p.Length, 0, .. Encoding.ASCII.GetBytes(p)]).ToArray();
        byte[] W(string t) => [(byte)t.Length, 0, .. Encoding.ASCII.GetBytes(t)];
        byte[] head = [.. BitConverter.GetBytes(12u), .. BitConverter.GetBytes(1u), .. W("Wren"), .. BitConverter.GetBytes(1u), .. W("Riften"), .. W("001.03.28"), .. W("NordRace"),
            0, 0, .. new byte[8], .. new byte[8], .. BitConverter.GetBytes(1u), .. BitConverter.GetBytes(1u), 0, 0];
        // the table of places: delta 0, the third data table right after it with one entry, an empty Papyrus part
        var info = 1 + names.Length + 2;
        var table = new uint[25];
        table[2] = table[5] = (uint)(5 + info + 100);
        return [.. "TESV_SAVEGAME"u8, .. BitConverter.GetBytes((uint)head.Length), .. head, .. new byte[4],
            78, .. BitConverter.GetBytes((uint)info), (byte)plugins.Length, .. names, 0, 0, .. table.SelectMany(BitConverter.GetBytes), .. BitConverter.GetBytes(1001u), .. BitConverter.GetBytes(0u)];
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    // ------------------------------------------------------------------------------------------------ refs

    /// <summary>A made-up list: Roads.esp in a mod that is on; who needs it is the test's.</summary>
    private static Sandbox Roads()
    {
        var s = new Sandbox();
        Bytes(s, "mods/Roads/Roads.esp", WontStartTests.Plugin("Skyrim.esm"));
        s.Write("profiles/Test/modlist.txt", "+Roads\n+Config Mod\n+Dll Mod\n");
        s.Write("profiles/Test/plugins.txt", "*Roads.esp\n");
        s.Write("profiles/Test/loadorder.txt", "Roads.esp\n");
        return s;
    }

    private static void Bytes(Sandbox s, string rel, byte[] b)
    {
        var f = TestSupport.Fence.Own(s.Root, Path.Combine(s.Root, rel));
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, b);
    }

    private static void Scan(Sandbox s)
    {
        foreach (var step in new[] { "inventory", "deps", "extract" }) Assert.Equal(0, s.Run(step).Code, step);
    }

    [Test]
    public static void Refs_names_the_mods_that_are_off_and_the_plugins_without_a_tick()
    {
        using var s = Roads();
        Bytes(s, "mods/Roads Patch/RoadsPatch.esp", WontStartTests.Plugin("Skyrim.esm", "Roads.esp"));
        Bytes(s, "mods/Village/Village.esp", WontStartTests.Plugin("Roads.esp"));
        s.Write("profiles/Test/modlist.txt", "-Roads Patch\n+Village\n+Roads\n+Config Mod\n+Dll Mod\n");
        s.Write("profiles/Test/plugins.txt", "*Roads.esp\nVillage.esp\n");
        Scan(s);
        foreach (var kind in new[] { new[] { "refs", "Roads.esp", "--kind", "plugin" }, ["refs", "Roads.esp"] })
        {
            var (code, text) = s.Run(kind);
            Assert.Equal(0, code, text);
            Assert.False(text.Contains("(as plugin): 0"), "two plugins need it: " + text);
            Assert.Contains("Roads Patch: RoadsPatch.esp", text, "the mod that is off");
            Assert.Contains("switched off", text, "and that it is off");
            Assert.Contains("Village: Village.esp", text, "the plugin without a tick");
            Assert.Contains("not ticked", text, "and that it has none");
        }
        // ticked since the last check: plugins.json does not know it yet
        s.Write("profiles/Test/plugins.txt", "*Roads.esp\n*Village.esp\n");
        var late = s.Run("refs", "Roads.esp").Text;
        Assert.False(late.Contains("not ticked"), late);
        Assert.Contains("turned on after Concord's last check", late, "it is ticked now");
    }

    [Test]
    public static void Refs_with_nobody_says_what_it_looked_through()
    {
        using var s = Roads();
        Scan(s);
        var (_, text) = s.Run("refs", "Roads.esp");
        Assert.Contains(": 0", text, "nobody needs it");
        Assert.Contains("No plugin in your list needs it, also none that is switched off.", text, "a 0 that was looked for");
        // a name that is in no mod is no plugin that nobody needs
        text = s.Run("refs", "Raods.esp").Text;
        Assert.Contains("There is no plugin \"Raods.esp\" in your list", text, "a typing mistake");
        // an item's name is not in the files refs reads
        text = s.Run("refs", "Iron Sword").Text;
        Assert.Contains("is no script, event or plugin Concord knows here", text, "read as a setting's key only");
        Assert.False(File.ReadAllText(Directory.GetFiles(s.State("refs"), "iron*.md")[0]).Contains("Nothing in this list references it."), "the report promises no more than it looked at");
    }

    [Test]
    public static void Refs_reads_an_ID_as_houseCARL_and_clashes_write_it()
    {
        using var s = Roads();
        s.Write("mods/Config Mod/SKSE/Plugins/ConfigMod.ini", "[General]\nsSword=Skyrim.esm|0x12EB7\n");
        Scan(s);
        Assert.Contains("ConfigMod.ini", s.Run("refs", "Skyrim.esm|0x12EB7").Text, "the form as the files write it");
        var (_, text) = s.Run("refs", "012EB7:Skyrim.esm");
        Assert.Contains("ConfigMod.ini", text, "the same form as houseCARL writes it: " + text);
    }

    [Test]
    public static void Refs_says_when_a_plugin_could_not_be_read()
    {
        using var s = Roads();
        Bytes(s, "mods/Broken/Broken.esp", [1, 2, 3]);
        s.Write("profiles/Test/modlist.txt", "-Broken\n+Roads\n+Config Mod\n+Dll Mod\n");
        Scan(s);
        var (_, text) = s.Run("refs", "Roads.esp");
        Assert.Contains("1 plugin could not be read", text, "it may need it");
        Assert.False(text.Contains("No plugin in your list needs it"), "so nobody knows: " + text);
    }

    // ------------------------------------------------------------------------------------------------ patches local

    [Test]
    public static void Patches_local_says_when_the_patch_it_found_is_switched_off()
    {
        using var s = new Sandbox();
        Bytes(s, "mods/Roads/Roads.esp", WontStartTests.Plugin("Skyrim.esm"));
        Bytes(s, "mods/Cottages/Cottages.esp", WontStartTests.Plugin("Skyrim.esm"));
        Bytes(s, "mods/Roads Patch/RoadsPatch.esp", WontStartTests.Plugin("Roads.esp", "Cottages.esp"));
        string Ask(string mod, string tick)
        {
            s.Write("profiles/Test/modlist.txt", $"{mod}Roads Patch\n+Cottages\n+Roads\n+Config Mod\n+Dll Mod\n");
            s.Write("profiles/Test/plugins.txt", $"*Roads.esp\n*Cottages.esp\n{tick}");
            var (code, text) = s.Run("patches", "local", "--pair", "Roads.esp", "Cottages.esp");
            Assert.Equal(0, code, text);
            return text;
        }
        Assert.Contains("You have it, but its mod is switched off in Mod Organizer", Ask("-", ""), "the mod is off");
        Assert.Contains("You have it, but the plugin is not ticked", Ask("+", "RoadsPatch.esp\n"), "the plugin is off");
        // plugins.txt can keep the tick of a mod that is off: nothing of it loads all the same
        Assert.Contains("its mod is switched off in Mod Organizer", Ask("-", "*RoadsPatch.esp\n"), "a tick left behind");
        var on = Ask("+", "*RoadsPatch.esp\n");
        Assert.Contains("[Active", on, "one that is on");
        Assert.False(on.Contains("switched off") || on.Contains("not ticked"), on);
        Assert.Equal(0, s.Run("ignore", "add", "Roads Patch").Code, "on Concord's ignore list");
        on = Ask("+", "*RoadsPatch.esp\n");
        Assert.False(on.Contains("switched off") || on.Contains("not ticked") || on.Contains("does nothing"), "the game loads it: " + on);
        Assert.Contains("ignore list", on, "why Concord does not count it");
    }

    // ------------------------------------------------------------------------------------------------ saves --compare

    [Test]
    public static void Saves_compare_says_which_save_is_missing()
    {
        using var s = new Sandbox();
        s.Write("profiles/Test/settings.ini", "[General]\nLocalSaves=true\n");
        var dir = Path.Combine(s.Root, "profiles", "Test", "saves");
        void Put(string name, int hours) { Bytes(s, "profiles/Test/saves/" + name, DiagnoseTests.Save(0)); File.SetLastWriteTime(Path.Combine(dir, name), DateTime.Now.AddHours(-hours)); }
        Put("Save 47 - Wren.ess", 2);
        var (code, text) = s.Run("saves", "--compare", "--no-resaver");
        Assert.Contains("compare: not made", text, "one save cannot be compared");
        Assert.Contains("there is only one", text, "why");
        Assert.Equal(2, code, "what was asked was not done");
        Put("Save 48 - Wren.ess", 1);
        text = s.Run("saves", "--compare", "--no-resaver").Text;
        Assert.Contains("compare: not made", text, "no second save was named");
        Assert.Contains("concord saves \"Save 47 - Wren\" \"Save 48 - Wren\" --compare", text, "the command that does it");
        (code, text) = s.Run("saves", "Save 47 - Wren", "Save 48 - Wren", "--compare", "--no-resaver");
        Assert.Equal(0, code, text);
        Assert.Contains("compare Save 47 - Wren.ess -> Save 48 - Wren.ess", text, "both named");
        Assert.Contains("co-save none -> none", text, "no .skse file is no co-save of 0.0 MB");
        Assert.False(text.Contains("0.0 MB"), "a number nobody measured: " + text);
        Bytes(s, "profiles/Test/saves/Save 47 - Wren.ess", [.. "TESV_SAVEGAME"u8, 60, 0, 0, 0, 12, 0]);
        (code, text) = s.Run("saves", "Save 47 - Wren", "Save 48 - Wren", "--compare", "--no-resaver");
        Assert.Contains("compare: not made: Save 47 - Wren.ess could not be read", text, "one of the two is damaged");
        Assert.Equal(2, code, "not done");
        text = s.Run("saves", "Save 48 - Wren", "--no-resaver").Text;
        Assert.False(text.Contains("compare:") || text.Contains("compare Save"), "nobody asked to compare: " + text);
    }

    // ------------------------------------------------------------------------------------------------ which

    [Test]
    public static void Which_keeps_to_the_mod_it_was_asked_about()
    {
        using var s = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Faces/meshes/face.nif"] = "a", ["mods/Cottages/meshes/house.nif"] = "b", ["mods/Cottages/meshes/face.nif"] = "c",
        });
        var (code, text) = s.Run("which", "--under", "meshes", "--mod", "Faces");
        Assert.Equal(0, code, text);
        Assert.Contains("meshes/face.nif", text, "its file");
        Assert.False(text.Contains("house.nif"), "a file it does not have: " + text);
        text = s.Run("which", "--under", "scripts", "--mod", "Faces").Text;
        Assert.Contains("'Faces' has no file there", text, "nothing of it, said for the mod");
        foreach (var args in new[] { new[] { "which", "--under", "meshes", "--mod", "Facse" }, ["which", "--conflicts", "--mod", "Facse"] })
        {
            (code, text) = s.Run(args);
            Assert.Equal(1, code, string.Join(" ", args) + ": " + text);
            Assert.Contains("'Facse' is not an enabled mod in this profile", text, "a typing mistake is no 0");
        }
        (code, text) = s.Run("which", "meshes/face.nif", "--conflicts");
        Assert.Equal(1, code, "a path and --conflicts do not go together: " + text);
        (code, text) = s.Run("which", "--conflicts", "--under", "mehses");
        Assert.Contains("no file under 'mehses'", text, "0 conflicts in a folder that is not there");
        text = s.Run("which", "--conflicts", "--under", "meshes/fa*").Text;
        Assert.True(text.StartsWith("1 path(s)") && !text.Contains("there is no file"), "a name that starts with: " + text);
        Assert.Contains("1 path(s) with more than one provider", s.Run("which", "--conflicts", "--mod", "Faces").Text, "the right question still works");
    }

    // ------------------------------------------------------------------------------------------------ assets

    [Test]
    public static void A_damaged_texture_has_no_size()
    {
        var bad = OpsToolsTests.Dds(0x40404040, 0x40404040, 1);
        Assert.Null(AssetBudget.ReadDds(bad), "no graphics card takes a texture of a billion pixels a side");
        Assert.Null(AssetBudget.ReadDds(OpsToolsTests.Dds(-4, 64, 1)), "nor a negative one");
        Assert.Null(AssetBudget.ReadDds(OpsToolsTests.Dds(0, 64, 1)), "nor none");
        Assert.Equal(16384, AssetBudget.ReadDds(OpsToolsTests.Dds(16384, 16384, 15, dxgi: 98))!.Width, "the biggest real one");
        Assert.Null(AssetBudget.ReadDds(OpsToolsTests.Dds(1024, 1024, 11, dxgi: 98).AsSpan(0, 140)), "it ends inside its header");
        using var s = new Sandbox();
        Bytes(s, "mods/Config Mod/textures/good.dds", [.. OpsToolsTests.Dds(256, 256, 1), .. new byte[256 * 256 / 2]]);
        var (_, text) = s.Run("assets");
        Assert.False(text.Contains("could not be read"), "a healthy list: " + text);
        Assert.Contains("1 winning textures", text, "the good one");
        Bytes(s, "mods/Config Mod/textures/bad.dds", bad);
        Bytes(s, "mods/Config Mod/textures/short.dds", OpsToolsTests.Dds(4096, 4096, 13));
        text = s.Run("assets").Text;
        Assert.Contains("2 textures could not be read", text, "the damaged ones, in the first line");
        Assert.False(text.Contains("8K+") || text.Contains("4K:"), "no size for them: " + text);
        Assert.Contains("textures/bad.dds", File.ReadAllText(s.State("assets-budget.md")), "the report names them");
        Assert.Contains("textures/short.dds", File.ReadAllText(s.State("assets-budget.md")), "also the one cut short");
    }

    [Test]
    public static void A_mod_that_is_not_there_has_no_0()
    {
        using var s = new Sandbox();
        foreach (var args in new[] { new[] { "assets", "--mod", "Confg Mod" }, ["papyrus", "lint", "--mod", "Confg Mod", "--no-pitfalls"], ["updates", "plan", "--mod", "Confg Mod", "--offline"] })
        {
            var (code, text) = s.Run(args);
            Assert.Equal(1, code, string.Join(" ", args) + ": " + text);
            Assert.Contains("'Confg Mod' is not an enabled mod in this profile", text, string.Join(" ", args));
        }
        Assert.Equal(0, s.Run("assets", "--mod", "Config Mod").Code, "a right name");
        Assert.Equal(0, s.Run("assets", "--mod", "<overwrite>").Code, "and Overwrite, as the lists show it");
        Assert.Equal(1, s.Run("papyrus", "lint", "--mod", "<game Data>", "--no-pitfalls").Code, "the game's own scripts are never judged, so 0 would be no answer");
    }

    // ------------------------------------------------------------------------------------------------ the order of the game's Creations

    /// <summary>The game loads what Skyrim.ccc names right after its own five masters, in that file's order, also when loadorder.txt
    /// does not name it (facts: REPORT.md of this lane, a crash log and the running game of 25 December).</summary>
    [Test]
    public static void Creations_come_right_after_the_games_own_masters()
    {
        using var rig = new WontStartTests.Rig();
        File.WriteAllText(rig.P("game/Skyrim.ccc"), "ccFirst.esl\r\nccFull.esm\r\nccNotHere.esl\r\nccSecond.esl\r\n");
        rig.Bytes("game/Data/ccFirst.esl", WontStartTests.Plugin(1.7f, 0x200));
        rig.Bytes("game/Data/ccFull.esm", WontStartTests.Plugin(1.7f, 1));
        rig.Bytes("game/Data/ccSecond.esl", WontStartTests.Plugin(1.7f, 0x200));
        rig.Mod("Inn", ("Inn.esp", WontStartTests.Plugin(1.7f, 0x200, "Skyrim.esm")));
        void Is(string loadorder, string why)
        {
            File.WriteAllText(rig.P("profiles/Test/loadorder.txt"), loadorder);
            var p = new Instance(rig.Root).Profile("Test");
            var order = VirtualData.ActivePluginsInOrder(p, VirtualData.Build(p, new RunLog { Quiet = true }));
            Assert.Equal("Skyrim.esm|Update.esm|Dawnguard.esm|HearthFires.esm|Dragonborn.esm|ccFirst.esl|ccFull.esm|ccSecond.esl|Lantern.esp|Inn.esp", string.Join("|", order), why);
            var lo = Concord.Core.Xfix.XfixLoadOrder.Build(order.Select(n => (n, VirtualData.Build(p, new RunLog { Quiet = true }).Winner(n)?.FullPath ?? "")));
            Assert.Equal("FE002800", lo.FormKey(Concord.Core.Xfix.XfixLoadOrder.Key(lo.IndexOf("Inn.esp"), 0x800)), why + ": the number the console takes");
        }
        Is("Skyrim.esm\nUpdate.esm\nDawnguard.esm\nHearthFires.esm\nDragonborn.esm\nccFirst.esl\nccFull.esm\nccSecond.esl\nLantern.esp\nInn.esp\n", "MO2 wrote them all");
        Is("Lantern.esp\nInn.esp\n", "loadorder.txt does not name them yet");
        Is("Skyrim.esm\nccSecond.esl\nLantern.esp\nInn.esp\n", "it names one of them");
    }

    /// <summary>MO2's plugins.txt has no line for the game's own Creations, and they take slots all the same: 10 full ones with the
    /// Anniversary upgrade.</summary>
    [Test]
    public static void The_slot_counts_count_the_games_own_Creations()
    {
        using var rig = new WontStartTests.Rig();
        File.WriteAllText(rig.P("game/Skyrim.ccc"), "ccFirst.esl\r\nccFull.esm\r\nccNotHere.esm\r\n");
        rig.Bytes("game/Data/ccFirst.esl", WontStartTests.Plugin(1.7f, 0x200));
        rig.Bytes("game/Data/ccFull.esm", WontStartTests.Plugin(1.7f, 1));
        File.WriteAllText(rig.P("profiles/Test/loadorder.txt"), "Skyrim.esm\nUpdate.esm\nDawnguard.esm\nHearthFires.esm\nDragonborn.esm\nccFirst.esl\nccFull.esm\nLantern.esp\n");
        var p = new Instance(rig.Root).Profile("Test");
        Assert.Equal(7, EslSlots.FullWith(p, "Lantern.esp"), "the game's five, the Creation and the lanterns");
        var r = EslSlots.Scan(p, readDlls: false, game: "1.6.1170.0");
        Assert.Equal((7, 1), (r.Full, r.Light), "the slots page");
    }

    // ------------------------------------------------------------------------------------------------ no game version

    [Test]
    public static void Without_a_game_version_no_SKSE_plugin_is_called_fitting()
    {
        using var s = new Sandbox();
        HealthLine Line(SkseDllReport r)
        {
            Json.Write(SkseDlls.FileFor(Workspace.Open(s.Ws)), r);
            return HealthCheck.Build(Workspace.Open(s.Ws), DateTime.Now).Lines.Single(l => l.Area == "SKSE plugins");
        }
        var none = Line(new SkseDllReport("2026-12-25T10:00:00", null, null, null, null, [], []));
        Assert.Equal("unknown", none.Level, none.Say);
        Assert.False(none.Say.Contains("(?)") || none.Say.Contains("All fit"), none.Say);
        var empty = Line(new SkseDllReport("2026-12-25T10:00:00", "1.6.1170.0", "2.2.6", null, null, [], []));
        Assert.Equal("ok", empty.Level, empty.Say);
        Assert.Contains("no SKSE plugin", empty.Say, "none to fit");
        // the Companion gives 1.0.0.0 sixteen times: a place nobody filled in, no game version
        var placeholder = new SkseDllHeader("version-data", 1, 1, "Companion", Compatible: [.. Enumerable.Repeat("1.0.0.0", 16)]);
        Assert.False(SkseDlls.Judge(placeholder, null, null).Why.Contains("1.0.0.0"), SkseDlls.Judge(placeholder, null, null).Why);
        var real = new SkseDllHeader("version-data", 1, 1, "Real", Compatible: ["1.6.640.0", "1.6.1170.0", "1.6.1170.0"]);
        Assert.Contains("(it is built for 1.6.640.0, 1.6.1170.0)", SkseDlls.Judge(real, null, null).Why, "real versions, each once");
    }

    // ------------------------------------------------------------------------------------------------ brothers: the health check

    private static HealthLine Health(Sandbox s, string area) => HealthCheck.Build(Workspace.Open(s.Ws), DateTime.Now).Lines.Single(l => l.Area == area);

    [Test]
    public static void Health_is_not_all_good_with_parts_not_checked()
    {
        using var rig = new WontStartTests.Rig();
        Workspace.Init(new Instance(rig.Root), "Test", rig.P("ws"));
        var h = HealthCheck.Build(Workspace.Open(rig.P("ws")), DateTime.Now);
        Assert.Equal("Nothing found in what was checked. 6 parts are not checked yet.", h.Headline, "nothing was checked");
        Assert.Equal("unknown", h.Level, "and the JSON for AI apps says the same");
    }

    [Test]
    public static void Health_names_plugins_that_could_not_be_read()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.State("hccheck.json"), "{}");
        File.WriteAllText(s.State("health.json"), """{"missing_masters":[],"unreadable_files":["Broken.esp: no plugin","scripts/x.pex (Mod): cut short"]}""");
        var line = Health(s, "Plugins");
        Assert.Equal("look", line.Level, line.Say);
        Assert.Contains("Broken.esp", line.Say, "the one whose masters nobody knows");
        Assert.False(line.Say.Contains("x.pex"), "a script is no plugin");
        File.WriteAllText(s.State("health.json"), """{"missing_masters":[],"unreadable_files":["scripts/x.pex (Mod): cut short"]}""");
        Assert.Equal("ok", Health(s, "Plugins").Level, "all plugins read");
    }

    [Test]
    public static void Health_calls_no_save_fine_it_did_not_read()
    {
        using var s = new Sandbox();
        var saves = Path.Combine(s.Root, "saves");
        Directory.CreateDirectory(saves);
        Directory.CreateDirectory(s.State("saves"));
        var written = new DateTime(2026, 12, 25, 10, 0, 0);
        void List(bool current, params string[] problems)
        {
            Json.Write(s.State("saves/Save 47 - Wren.json"), new SaveHealthReport { Save = "Save 47 - Wren.ess", Written = (current ? written : written.AddHours(-1)).ToString("s"), Verdict = "OK", VerdictLine = "OK: fine" });
            Json.Write(s.State("saves/list.json"), SaveListFile.Build([new SaveRow("Save 47 - Wren.ess", 47, "Wren", 1, "Riften", "1.2", written, 1, null, null)], saves, s.State("saves"), [.. problems]));
        }
        List(true);
        Assert.Equal("ok", Health(s, "Saves").Level, "its report is of this very file");
        List(false);
        Assert.Equal("unknown", Health(s, "Saves").Level, "the save was written again after its report");
        // a newer one that cannot be read at all stands only under the problems
        File.WriteAllText(Path.Combine(saves, "Save 48 - Wren.ess"), "broken");
        File.SetLastWriteTime(Path.Combine(saves, "Save 48 - Wren.ess"), new DateTime(2026, 12, 25, 11, 0, 0));
        List(true, "Save 48 - Wren.ess: not a Skyrim SE save");
        var line = Health(s, "Saves");
        Assert.Equal("look", line.Level, line.Say);
        Assert.Contains("Save 48 - Wren", line.Say, "the newest one");
        File.SetLastWriteTime(Path.Combine(saves, "Save 48 - Wren.ess"), new DateTime(2026, 12, 25, 9, 0, 0));
        List(true, "Save 48 - Wren.ess: not a Skyrim SE save");
        Assert.Equal("ok", Health(s, "Saves").Level, "an old damaged one says nothing about the newest");
    }

    [Test]
    public static void Health_calls_only_compared_mods_up_to_date()
    {
        using var s = new Sandbox();
        HealthLine Say(string plan) { File.WriteAllText(s.State("updates-plan.json"), plan); return Health(s, "Updates"); }
        Assert.Equal("Your mods are up to date with their Nexus pages.", Say("""{"linked":5,"verdicts":{"CURRENT":5}}""").Say, "every one compared");
        var some = Say("""{"linked":9,"verdicts":{"CURRENT":5,"NO-FILEID":3,"PAGE-GONE":1}}""");
        Assert.Contains("4 could not be compared", some.Say, "some have no file number, or their page is gone");
        Assert.False(some.Say.Contains("Your mods are up to date"), some.Say);
        Assert.Equal("unknown", Say("""{"linked":3,"verdicts":{"NO-FILEID":3}}""").Level, "none compared");
        var one = Say("""{"linked":1,"only":["Config Mod"],"verdicts":{"CURRENT":1}}""");
        Assert.Equal("unknown", one.Level, one.Say);
        Assert.Contains("only for 1 mod", one.Say, "a check of one mod says nothing about the list");
        Assert.Equal("unknown", Say("""{"linked":0,"verdicts":{}}""").Level, "no mod knows its page: nothing compared");
    }

    [Test]
    public static void Health_counts_what_houseCARL_found()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.State("health.json"), """{"missing_masters":["Old.esp: active but no file found"]}""");
        File.WriteAllText(s.State("hccheck.json"), """{"rows":[{"plugin":"A.esp","open":{"unbound_object":7,"facegen:bake_absent":2}}]}""");
        Assert.Equal("ok", Health(s, "Plugins").Level, "nothing for the player, and a tick without a file stops nothing: " + Health(s, "Plugins").Say);
        File.WriteAllText(s.State("health.json"), """{"missing_masters":["Update.esm: active but no file found"]}""");
        Assert.Equal("needs", Health(s, "Plugins").Level, "one of the game's own files stops the start");
        Assert.Contains("Update.esm is missing. It is one of the game's own files: the game will not start", Health(s, "Plugins").Say, "in words");
        List<HealthAction> Plan() => HealthFixes.Build(Concord.Core.Work.Workspace.Open(s.Ws), DateTime.Now).Actions;
        Assert.True(Plan().Any(a => a.Id == "game-files") && !Plan().Any(a => a.Steps.Any(t => t.Contains("turn Update.esm off"))), "the plan gives the same step and never turns it off");
        File.WriteAllText(s.State("health.json"), """{"missing_masters":["SkyrimVR.esm: active but no file found"]}""");
        Assert.Equal("needs", Health(s, "Plugins").Level, "the sixth one of a VR list too");
        File.WriteAllText(s.State("health.json"), """{"missing_masters":["Old.esp: active but no file found"]}""");
        Assert.False(Plan().Any(a => a.Id is "fixit-masters" or "game-files"), "an old tick is no step of the plan");
        File.WriteAllText(s.State("hccheck.json"), """{"rows":[{"plugin":"A.esp","open":{"unbound_object":7,"dangling":3}}]}""");
        Assert.Equal("look", Health(s, "Plugins").Level, "three broken links: " + Health(s, "Plugins").Say);
        Assert.Contains("3 problems", Health(s, "Plugins").Say, "the count the window shows");
    }

    // ------------------------------------------------------------------------------------------------ brothers: crash logs

    [Test]
    public static void Crashes_says_when_nothing_writes_crash_logs()
    {
        using var s = new Sandbox();
        GuiFoldTests.WithHome(home =>
        {
            Directory.CreateDirectory(Path.Combine(home, "Documents", "My Games", "Skyrim Special Edition", "SKSE"));
            Assert.Contains("there is no crash logger in this profile", s.Run("crashes").Text, "a crash leaves no log, so 0 logs is no answer");
            s.Write("mods/Dll Mod/SKSE/Plugins/CrashLogger.dll", "x");
            Assert.False(s.Run("crashes").Text.Contains("there is no crash logger"), "one is in");
        });
    }

    // ------------------------------------------------------------------------------------------------ brothers: what was not looked at is said

    [Test]
    public static void Fixit_says_when_it_knows_no_game_version()
    {
        using var s = new Sandbox();
        Json.Write(SkseDlls.FileFor(Workspace.Open(s.Ws)), new SkseDllReport("2026-12-25T10:00:00", null, null, null, null,
            [new SkseDllRow("X", "X.dll", true, "version-data", "X", null, "2026-01-01", "?", "unknown", "Concord did not find out your game version", null)], []));
        Assert.Contains("did not find your game version, so it could not check your SKSE plugins", s.Run("fixit").Text, "no advice is no all-clear");
    }

    [Test]
    public static void Lost_settings_without_a_Papyrus_log_say_so()
    {
        using var s = new Sandbox();
        GuiFoldTests.WithHome(home =>
        {
            var text = s.Run("lost").Text;
            Assert.Contains("one of them the settings the game refused: there is no Papyrus log", text, "one of the four faults stands only there");
            Directory.CreateDirectory(Path.Combine(home, "Documents", "My Games", "Skyrim Special Edition", "Logs", "Script"));
            File.WriteAllText(Path.Combine(home, "Documents", "My Games", "Skyrim Special Edition", "Logs", "Script", "Papyrus.0.log"), "[10/19/2026 - 10:00:00AM] Papyrus log opened (PC)\n");
            Assert.False(s.Run("lost").Text.Contains("there is no Papyrus log"), "the log is there: all four looked for");
        });
    }

    [Test]
    public static void The_navmesh_check_names_a_plugin_it_could_not_read_in_full()
    {
        using var s = Roads();
        Assert.False(s.Run("navmesh", "check", "--no-baseline").Text.Contains("not read in full"), "a healthy list");
        Bytes(s, "mods/Roads/Roads.esp", [.. WontStartTests.Plugin("Skyrim.esm"), .. Encoding.ASCII.GetBytes("no group and no record, only junk")]);
        var text = s.Run("navmesh", "check", "--no-baseline").Text;
        Assert.Contains("not read in full: 1 place", text, "0 findings there is no answer: " + text);
        Assert.Contains("Roads.esp", text, "the plugin");
    }

    [Test]
    public static void The_script_check_says_what_it_could_not_read()
    {
        using var s = new Sandbox();
        Assert.False(s.Run("papyrus", "lint", "--no-pitfalls").Text.Contains("could not be read"), "no script, nothing unread");
        s.Write("mods/Config Mod/scripts/broken.pex", "no script");
        Assert.Contains("1 script could not be read", s.Run("papyrus", "lint", "--no-pitfalls").Text, "0 errors in it is no answer");
    }

    // ------------------------------------------------------------------------------------------------ brothers: masters

    [Test]
    public static void A_plugin_without_a_file_is_a_missing_master()
    {
        using var s = Roads();
        Bytes(s, "mods/Village/Village.esp", WontStartTests.Plugin("Ghost.esm"));
        s.Write("profiles/Test/modlist.txt", "+Village\n+Roads\n+Config Mod\n+Dll Mod\n");
        s.Write("profiles/Test/plugins.txt", "*Ghost.esm\n*Roads.esp\n*Village.esp\n");
        s.Write("profiles/Test/loadorder.txt", "Ghost.esm\nRoads.esp\nVillage.esp\n");
        Scan(s);
        Assert.Contains("Village.esp needs Ghost.esm", s.Run("fixit").Text, "ticked in plugins.txt, but no mod has it: the game will not start");
    }

    [Test]
    public static void Mo2_set_looks_in_Overwrite_and_for_the_Creation_itself()
    {
        using var s = Roads();
        Bytes(s, "overwrite/Merged.esp", WontStartTests.Plugin("Roads.esp"));
        s.Write("profiles/Test/plugins.txt", "*Roads.esp\n*Merged.esp\nFishing Patch.esp\n");
        Assert.Contains("the game will not start without it: \"Merged.esp\"", s.Run("mo2", "set", "--plugin", "Roads.esp", "--off").Text, "a plugin in Overwrite needs it");
        Bytes(s, "mods/Config Mod/Fishing Patch.esp", WontStartTests.Plugin("ccFishing.esm"));
        Assert.Contains("needs \"ccFishing.esm\"", s.Run("mo2", "set", "--plugin", "Fishing Patch.esp", "--on").Text, "a Creation nobody installed");
        Bytes(s, "game/Data/ccFishing.esm", WontStartTests.Plugin());
        Assert.False(s.Run("mo2", "set", "--plugin", "Fishing Patch.esp", "--on").Text.Contains("ccFishing"), "installed: it loads without a tick");
    }

    [Test]
    public static void Crash_logs_that_Concord_does_not_read_are_said()
    {
        using var s = new Sandbox();
        s.Write("mods/NET Script Framework/NetScriptFramework/NetScriptFramework.config.txt", "x");
        s.Write("profiles/Test/modlist.txt", "+NET Script Framework\n+Config Mod\n+Dll Mod\n");
        var p = new Instance(s.Root).Profile("Test");
        var r = LoggingCheck.Run(VirtualData.Build(p, new RunLog { Quiet = true }), GameFolders.Resolve(s.MyGames), new Dictionary<string, (string, string)>(), null, DateTime.Now);
        r.Findings.RemoveAll(f => f.Level != "ok");   // nothing else to say: SKSE's log is there, the settings are right
        Json.Write(s.State("logging.json"), r);
        var line = Health(s, "Logging");
        Assert.Equal("look", line.Level, line.Say);
        Assert.Contains("Concord does not read those", line.Say, "then no crash here is no good news");
    }
}
