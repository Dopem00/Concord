using System.Text.Json.Nodes;
using Concord.Core.Decide;

namespace Concord.Tests;

/// <summary>Lane keys022: every key has one verdict, and each new home a key is changed in is written, read back and undone.
/// Two made-up lists: Hoods() has one mod per new kind, Keepers() has the keys no file can change.</summary>
public static class HotkeyVerdictTests
{
    private const string Hood = "mcmhelper:Hood_Id Shown|iHoodKey:Controls", Cape = "mcmhelper:Hood_Id Shown|iCapeKey:Controls";
    private const string Storm = "config:skse/storm/settings.yaml#iStormKey", Calm = "config:skse/storm/settings.yaml#iCalmKey";
    private const string Cloud = "config:skse/plugins/cloud_default.ini#Diag.iCloudKey";
    private const string Whistle = "mcmhelper:Whistle_Id Shown|Whistle_Call", Stomp = "config:skse/plugins/stompconfig/keys.json#int.stompkey";

    private static string Menu(string name, params string[] controls) =>
        $"{{\"modName\":\"{name}\",\"displayName\":\"{name} Shown\",\"pages\":[{{\"pageDisplayName\":\"Main\",\"content\":[{string.Join(",", controls)}]}}]}}";

    private static string Keymap(string id, string label, string? source) =>
        $"{{\"id\":\"{id}\",\"text\":\"{label}\",\"type\":\"keymap\"{(source == null ? "" : $",\"valueOptions\":{{\"sourceType\":\"{source}\"}}")}}}";

    private static Dictionary<string, string> Hoods() => new()
    {
        // a small script on the player calls the quest script, which registers the key
        ["mods/Hood/MCM/Config/Hood_Id/config.json"] = Menu("Hood_Id", Keymap("iHoodKey:Controls", "Hood key", "ModSettingInt"), Keymap("iCapeKey:Controls", "Cape key", "ModSettingInt")),
        ["mods/Hood/MCM/Config/Hood_Id/settings.ini"] = "[Controls]\niHoodKey=48\niCapeKey=49\n",
        // a DLL with its own folder under Data\SKSE; one of its keys is not set
        ["mods/Storm/SKSE/Storm/Settings.yaml"] = "# DirectX scan codes\niStormKey: 73  # Num 9\niCalmKey: -1  # DirectX scan code, -1 = no key\nfWind: 1.5\n",
        ["mods/Storm/SKSE/Plugins/Storm.dll"] = "\0Data\\SKSE\\Storm\\Settings.yaml\0iStormKey\0iCalmKey\0",
        // a file of defaults that sends the user to a copy of it
        ["mods/Cloud/SKSE/Plugins/cloud_default.ini"] = "# Copy paste this file and name it cloud_user.ini, so an update does not overwrite your changes\n[Diag]\n# DirectX scan code\niCloudKey = 88 # F12\nbLog = 1\n",
        ["mods/Cloud/SKSE/Plugins/cloud.dll"] = "\0cloud_default.ini\0cloud_user.ini\0iCloudKey\0",
        // a key MCM Helper has never saved: no keybinds.json in MCM\Settings yet
        ["mods/Whistle/MCM/Config/Whistle_Id/config.json"] = Menu("Whistle_Id", Keymap("Whistle_Call", "Whistle", null)),
        ["mods/Whistle/MCM/Config/Whistle_Id/keybinds.json"] = "{\"modName\":\"Whistle_Id\",\"keybinds\":[{\"id\":\"Whistle_Call\",\"desc\":\"x\"}]}",
        ["mods/Stomp/SKSE/Plugins/StompConfig/Keys.json"] = "{\n\t\"int\" : \n\t{\n\t\t\"stompkey\" : 37,\n\t\t\"stompcount\" : 4\n\t}\n}",
    };

    private static readonly (string Mod, string Script)[] HoodScripts =
        [("Hood", "ConcordTestKeysHood"), ("Hood", "ConcordTestKeysPlayer"), ("Stomp", "ConcordTestKeysStore")];

    private const string SnKeys = "SKSE/Plugins/SkyrimNet/config/Hotkey.yaml";
    private static Dictionary<string, string> Keepers() => new()
    {
        ["mods/Saver/MCM/Config/Saver_Id/config.json"] = Menu("Saver_Id", Keymap("iSaverKey", "Saver key", "PropertyValueInt")),
        ["mods/Lantern/MCM/Config/Lantern_Id/config.json"] = Menu("Lantern_Id", Keymap("iLanternKey:Controls", "Lantern key", "ModSettingInt")),
        ["mods/Lantern/MCM/Config/Lantern_Id/settings.ini"] = "[Controls]\niLanternKey=48\n",
        ["mods/Lantern/SKSE/Plugins/Lantern.dll"] = "\0Data\\MCM\\Settings\\Lantern_Id.ini\0iLanternKey\0",
        ["mods/Talk/SKSE/Plugins/SkyrimNet.dll"] = "\0Hotkey.yaml\0",
        ["mods/Talk/" + SnKeys] = "hotkeys:\n  recordKey: 118\n  textKey: 119\n",
        ["mods/Window/SKSE/Plugins/Window.ini"] = "[Main]\niWindowKey = 50\n",
        ["mods/Window/SKSE/Plugins/Window.dll"] = "\0Window.ini\0iWindowKey\0GetAsyncKeyState\0ImGui\0",
        ["mods/Named/SKSE/Plugins/Named.ini"] = "[Main]\nsOpenKey = VK_HOME\n",
        ["mods/Named/SKSE/Plugins/Named.dll"] = "\0Named.ini\0sOpenKey\0",
        ["mods/Controls/Interface/Controls/PC/controlmap.txt"] =
            "// Main Gameplay\r\nActivate\t0x12\t0xff\t0x1000\t1\t0\t1\t0x4\r\nScreenshot\t0xb7\t0xff\t0xff\t0\t0\t0\t0x4\r\nForward\t0x11\t0xff\t0xff\t1\t0\t0\t0x4\r\n\r\n// Menu Mode\r\nCancel\t0x0f\t0xff\t0xff\t0\t0\t0\t0x4\r\n",
        ["mods/Fixed/readme.txt"] = "x",
    };

    private static void With(Dictionary<string, string> mods, IEnumerable<(string Mod, string Script)> scripts, Action<Sandbox> test, Action<Sandbox>? prepare = null)
    {
        var (before, pack) = (Concord.Cli.Program.RunningNow, Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK"));
        Concord.Cli.Program.RunningNow = () => new HashSet<string>();
        try
        {
            using var sb = new Sandbox(mods);
            // never the write lock of the PC the test runs on
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", Path.Combine(sb.Root, "test.lock"));
            foreach (var (mod, script) in scripts)
            {
                var dir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", mod, "Scripts")).FullName;
                File.Copy(Path.Combine(Fixtures.Dir, script + ".pex"), Path.Combine(dir, script + ".pex"));
            }
            prepare?.Invoke(sb);
            foreach (var step in new[] { "inventory", "extract", "sheet", "hotkeys" }) Ran(sb, step);
            test(sb);
        }
        finally { Concord.Cli.Program.RunningNow = before; Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", pack); }
    }

    private static string Ran(Sandbox sb, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.Equal(0, code, string.Join(' ', args) + ": " + text);
        return text;
    }

    private static JsonNode Answer(string text) => JsonNode.Parse(text[text.IndexOf('{')..(text.LastIndexOf('}') + 1)])!;
    private static string S(JsonNode? n) => n?.ToString() ?? "";
    private static JsonObject Summary(Sandbox sb) => JsonNode.Parse(File.ReadAllText(sb.State("hotkeys-summary.json")))!.AsObject();
    private static JsonNode Row(Sandbox sb, string setting)
    {
        var rows = HotkeyFind.Rows(Summary(sb), null, null);
        return rows.FirstOrDefault(r => S(r["setting"]).Equals(setting, StringComparison.OrdinalIgnoreCase)) ?? throw new AssertException($"no key {setting} in " + string.Join(", ", rows.Select(r => S(r["setting"]))));
    }

    private static void Says(Sandbox sb, string setting, string verdict, string why, string todo)
    {
        var r = Row(sb, setting);
        Assert.Equal(verdict, S(r["verdict"]), $"{setting}: {r["verdict_why"]}");
        Assert.Contains(why, S(r["verdict_why"]), setting);
        Assert.Contains(todo, S(r["verdict_do"]), setting);
        Assert.True(S(r["verdict_when"]).Length > 0, "it says when the change counts: " + setting);
    }

    private static Dictionary<string, int> Counts(Sandbox sb) => HotkeyFind.Rows(Summary(sb), null, null).GroupBy(r => S(r["verdict"])).ToDictionary(g => g.Key, g => g.Count());

    private static Dictionary<string, string> Files(Sandbox sb) => Directory.GetFiles(Path.Combine(sb.Root, "mods"), "*", SearchOption.AllDirectories)
        .Concat(Directory.GetFiles(Path.Combine(sb.Root, "overwrite"), "*", SearchOption.AllDirectories))
        .ToDictionary(f => Path.GetRelativePath(sb.Root, f), f => HotkeyChanges.Sha(File.ReadAllBytes(f)));

    private static void Switch(Sandbox sb, bool on)
    {
        var file = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        var lines = File.ReadAllLines(file).Where(l => l != "+" + HotkeyChanges.ModName).ToList();
        if (on) lines.Insert(0, "+" + HotkeyChanges.ModName);
        File.WriteAllLines(file, lines);
    }

    /// <summary>Preview, write, read the list again with the mod on, undo: every file is what it was.</summary>
    private static void ThereAndBack(Sandbox sb, string setting, int from, string file, string written)
    {
        var old = Files(sb);
        Assert.Equal(from, (int?)Row(sb, setting)["code"] ?? 0, "the key before: " + setting);
        Assert.Equal("here", S(Row(sb, setting)["verdict"]), $"{setting}: {Row(sb, setting)["verdict_why"]}");
        var p = Answer(Ran(sb, "hotkeys", "set", setting, "--key", "F6", "--json"))["preview"]!;
        Assert.Null(p["refusal"], "no refusal: " + setting);
        Assert.Equal(old.Count, Files(sb).Count, "a preview writes no file");
        var id = S(Answer(Ran(sb, "hotkeys", "set", setting, "--key", "F6", "--apply", "--json"))["id"]);
        var ours = Path.Combine(sb.Root, "mods", HotkeyChanges.ModName, file.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(ours), $"{file} is in the own mod");
        Assert.Contains(written, File.ReadAllText(ours), setting);
        Assert.True(old.All(f => Files(sb).GetValueOrDefault(f.Key) == f.Value), "no file of another mod changed");
        Assert.Contains("hotkey", File.ReadAllText(Directory.GetFiles(Path.Combine(sb.Ws, "ledger"), "*.jsonl").Single()), "the History line");
        Switch(sb, true);
        Ran(sb, "hotkeys");
        Assert.Equal(64, (int)Row(sb, setting)["code"]!, "the list reads the new key: " + setting);
        Switch(sb, false);
        Ran(sb, "hotkeys", "undo", id, "--apply");
        Ran(sb, "hotkeys");
        var now = Files(sb);
        Assert.True(old.Count == now.Count && old.All(f => now[f.Key] == f.Value), "every file as before: " + setting);
        Assert.Equal(from, (int?)Row(sb, setting)["code"] ?? 0, "the old key again: " + setting);
    }

    // ------------------------------------------------------------------ the new homes, there and back
    [Test]
    public static void Every_new_home_is_written_read_back_and_undone() => With(Hoods(), HoodScripts, sb =>
    {
        ThereAndBack(sb, Hood, 48, "MCM/Settings/Hood_Id.ini", "iHoodKey");
        ThereAndBack(sb, Storm, 73, "SKSE/Storm/Settings.yaml", "iStormKey: 64  # Num 9");
        ThereAndBack(sb, Calm, 0, "SKSE/Storm/Settings.yaml", "iCalmKey: 64");
        ThereAndBack(sb, Cloud, 88, "SKSE/Plugins/cloud_user.ini", "iCloudKey = 64");
        ThereAndBack(sb, Whistle, 0, "MCM/Settings/keybinds.json", "\"Whistle_Call\"");
        ThereAndBack(sb, Stomp, 37, "SKSE/Plugins/StompConfig/Keys.json", "\"stompkey\" : 64");
        // the key the script registers only after a change in the menu
        Says(sb, Cape, "helper", "nothing proves the mod reads the key again", "Esc > Mod Configuration > Hood_Id Shown > Main > Cape key.");
        Assert.Equal("helper 1, here 6", string.Join(", ", Counts(sb).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {c.Value}")), "the counts of this list");
    });

    [Test]
    public static void Two_changes_in_one_file_are_undone_one_by_one() => With(Hoods(), HoodScripts, sb =>
    {
        string Set(string setting, string key)
        {
            Ran(sb, "hotkeys", "set", setting, "--key", key);
            return S(Answer(Ran(sb, "hotkeys", "set", setting, "--key", key, "--apply", "--json"))["id"]);
        }
        var old = Files(sb);
        var (a, b) = (Set(Storm, "F6"), Set(Calm, "F7"));
        var ours = Path.Combine(sb.Root, "mods", HotkeyChanges.ModName, "SKSE", "Storm", "Settings.yaml");
        Ran(sb, "hotkeys", "undo", a, "--apply");
        Assert.Contains("iStormKey: 73  # Num 9\niCalmKey: 65  # DirectX", File.ReadAllText(ours), "the second change stays");
        Ran(sb, "hotkeys", "undo", b, "--apply");
        Assert.Equal(old.Count, Files(sb).Count, "the own mod is gone");
    });

    [Test]
    public static void A_refused_source_leaves_no_file() => With(Hoods(), HoodScripts, sb =>
    {
        Ran(sb, "hotkeys", "set", Storm, "--key", "F6");
        var (code, text) = sb.Run("hotkeys", "set", Storm, "--key", "F6", "--apply", "--source", "nobody");
        Assert.True(code != 0, "refused: " + text);
        Assert.Contains("nothing written", text, "it says so");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", HotkeyChanges.ModName)), "no file without a History line");
    });

    /// <summary>A SkyrimNet plugin's file that was saved before the plugin got a new key: the manifest has it, the file does not.</summary>
    [Test]
    public static void A_key_the_yaml_file_does_not_hold_yet_is_added_beside_its_group()
    {
        const string dir = "SKSE/Plugins/SkyrimNet/config/plugins/Leash/", leash = "config:skse/plugins/skyrimnet/config/plugins/leash/settings.yaml#leash.controls.key_pull";
        Dictionary<string, string> Leash(string settings) => new()
        {
            ["mods/Leash/" + dir + "manifest.yaml"] = "plugin:\n  name: Leash\nschema:\n  fields:\n    - path: leash.controls.key_pull\n      name: Pull key\n      type: hotkey\n      defaultValue: 97\n",
            ["mods/Leash/" + dir + "settings.yaml"] = settings,
            ["mods/Leash/SKSE/Plugins/Leash.dll"] = "\0leash.controls.key_pull\0",
        };
        With(Leash("leash:\n  controls:\n    key_call: 98 # call\n  other:\n    key_call: 3\n"), [], sb => ThereAndBack(sb, leash, 79, dir + "settings.yaml", "    key_call: 98 # call\n    key_pull: 117\n  other:\n"));
        // no such group in the file: no guess where it belongs
        With(Leash("other:\n  speed: 3\n"), [], sb => Says(sb, leash, "in-game", "no safe place", "dashboard"));
    }

    // ------------------------------------------------------------------ homes that look alike and are not proven
    [Test]
    public static void Near_misses_are_not_changed()
    {
        var mods = Hoods();
        mods["mods/Storm/SKSE/Plugins/Storm.dll"] = "\0Settings.yaml\0iStormKey\0iCalmKey\0";                             // the folder is not named
        mods["mods/Cloud/SKSE/Plugins/cloud.dll"] = "\0cloud_default.ini\0iCloudKey\0";                                    // the DLL does not know the user copy
        mods["mods/Whistle/MCM/Config/Whistle_Id/keybinds.json"] = "{\"modName\":\"Whistle_Id\",\"keybinds\":[]}";         // MCM Helper would not listen
        mods["mods/Stomp/SKSE/Plugins/StompConfig/Keys.json"] = "{\"int\":{\"otherkey\":37}}";                             // another name
        // the player's script is missing, so nothing calls the quest script at a load
        With(mods, HoodScripts.Where(s => s.Script != "ConcordTestKeysPlayer"), sb =>
        {
            var here = HotkeyFind.Rows(Summary(sb), "here", null);
            Assert.Equal("", string.Join(", ", here.Select(r => S(r["setting"]))), "none of them is offered");
            Says(sb, Hood, "helper", "nothing proves", "Concord Companion can set it");
            Says(sb, Whistle, "helper", "does not name this key", "Concord Companion can set it");
            foreach (var r in HotkeyFind.Rows(Summary(sb), null, null)) Assert.True(S(r["verdict_why"]).Length > 0 && S(r["verdict_do"]).Length > 0, "a reason and a way: " + r["setting"]);
        });
    }

    // ------------------------------------------------------------------ the settings page
    // the settings page has SkyrimNet's Hotkey.yaml under its file name
    private static string OnThePage(JsonNode k) => S(k["setting"]) is var id && id.StartsWith("skyrimnet:", StringComparison.OrdinalIgnoreCase) ? "config:" + id["skyrimnet:".Length..] : id;

    /// <summary>The keys of the settings page that the Hotkeys page has too: each with the same verdict and the same words.</summary>
    private static List<string> SameOnTheSettingsPage(Sandbox sb)
    {
        Ran(sb, "settings", "page");
        var page = JsonNode.Parse(File.ReadAllText(sb.State("settings-page.json")))!;
        var places = page["rows"]!.AsArray().ToDictionary(r => S(r![0]), r => page["places"]![(int)r![5]!]!, StringComparer.OrdinalIgnoreCase);
        var both = HotkeyFind.Rows(Summary(sb), null, null).Where(k => places.ContainsKey(OnThePage(k))).DistinctBy(k => S(k["setting"]).ToLowerInvariant()).ToList();
        foreach (var k in both)
        {
            var at = places[OnThePage(k)];
            Assert.Equal($"hotkey {k["verdict"]}: {k["verdict_why"]} {k["verdict_do"]}", $"{at["route"]} {at["mark"]}: {at["why"]}", S(k["setting"]));
        }
        Assert.Equal(both.Count, places.Values.Count(p => S(p["route"]) == "hotkey"), "no key on the settings page only");
        return both.Select(k => S(k["verdict"])).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    [Test]
    public static void The_settings_page_gives_a_key_the_same_answer()
    {
        With(Hoods(), HoodScripts, sb => Assert.True(SameOnTheSettingsPage(sb).Contains("here"), "keys Concord changes"));
        With(Keepers(), [("Fixed", "ConcordTestKeys")], sb => Assert.Equal("helper, here, in-game, unsure", string.Join(", ", SameOnTheSettingsPage(sb)), "the answers"));
    }

    // ------------------------------------------------------------------ the keys no file changes
    [Test]
    public static void Keys_no_file_can_change_say_what_to_do() => With(Keepers(), [("Fixed", "ConcordTestKeys")], sb =>
    {
        Says(sb, "mcmhelper:Saver_Id Shown|iSaverKey", "helper", "save game", "Esc > Mod Configuration > Saver_Id Shown > Main > Saver key.");
        Says(sb, "config:skse/plugins/window.ini#Main.iWindowKey", "in-game", "draws its own menu", "its own window in the game");
        Says(sb, "config:skse/plugins/named.ini#Main.sOpenKey", "unsure", "key's name, not its number", "Named.ini");
        Says(sb, "script:ConcordTestKeys#35", "fixed", "written into the mod's script", "patch");
        Says(sb, "game:Activate#18", "in-game", "Skyrim's own controls", "Esc > System > Controls > Activate.");
        Says(sb, "game:Screenshot#183", "fixed", "does not offer it", "controlmap.txt");
        Assert.False(HotkeyFind.Rows(Summary(sb), null, null).Any(r => S(r["setting"]).StartsWith("game:Cancel")), "only the main part of the control map");
        foreach (var r in HotkeyFind.Rows(Summary(sb), null, null)) Assert.True(HotkeyVerdict.All.Contains(S(r["verdict"])), "one of the five verdicts: " + r["setting"]);
        Assert.Equal("fixed 2, helper 1, here 3, in-game 3, unsure 6", string.Join(", ", Counts(sb).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {c.Value}")), "the counts of this list: " + string.Join(", ", HotkeyFind.Rows(Summary(sb), "unsure", null).Select(r => r["setting"] + " = " + r["verdict_why"])));
    });

    [Test]
    public static void A_copy_in_Overwrite_wins_until_it_is_a_mod()
    {
        const string record = "skyrimnet:skse/plugins/skyrimnet/config/hotkey.yaml#hotkeys.recordKey", lantern = "mcmhelper:Lantern_Id Shown|iLanternKey:Controls";
        With(Keepers(), [], sb =>
        {
            // a key that is not on the list for SkyrimNet's own files: only the dashboard changes it there
            Says(sb, record, "in-game", "Concord changes only the switches", "With the game running");
            Says(sb, lantern, "helper", "Overwrite", "choose Create Mod");
            var p = Answer(Ran(sb, "hotkeys", "set", lantern, "--key", "F6", "--json"))["preview"]!;
            Assert.Contains("Overwrite", S(p["refusal"]), "and it is not written");
            // what the row tells the player to do
            var mod = Path.Combine(sb.Root, "mods", "From Overwrite");
            Directory.Delete(mod, true);
            Directory.Move(Path.Combine(sb.Root, "overwrite"), mod);
            Directory.CreateDirectory(Path.Combine(sb.Root, "overwrite"));
            foreach (var step in new[] { "inventory", "extract", "sheet", "hotkeys" }) Ran(sb, step);
            ThereAndBack(sb, record, 66, SnKeys, "recordKey: 117");
            ThereAndBack(sb, lantern, 37, "MCM/Settings/Lantern_Id.ini", "iLanternKey");
        }, sb =>
        {
            sb.Write("overwrite/" + SnKeys, "hotkeys:\n  recordKey: 119\n  textKey: 120\n");
            sb.Write("overwrite/MCM/Settings/Lantern_Id.ini", "[Controls]\niLanternKey = 37\n");
            sb.Write("mods/From Overwrite/readme.txt", "x");
            var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
            File.WriteAllText(list, "+From Overwrite\n" + File.ReadAllText(list));
        });
    }

    // ------------------------------------------------------------------ the command line
    [Test]
    public static void The_command_line_filters_by_verdict_mod_and_key() => With(Keepers(), [("Fixed", "ConcordTestKeys")], sb =>
    {
        var text = Ran(sb, "hotkeys", "--verdict", "fixed");
        Assert.Contains("script:ConcordTestKeys#35", text, "a fixed key");
        Assert.False(text.Contains("iLanternKey"), "only the fixed ones: " + text);
        Assert.Contains("iLanternKey", Ran(sb, "hotkeys", "--find", "lantern"), "by mod");
        text = Ran(sb, "hotkeys", "--find", "B");
        Assert.Contains("B (48)", text, "by key, with its code");
        Assert.False(text.Contains("Window"), "the key B, not every name with a b: " + text);
        Assert.Contains("no mod Concord can read uses it", Ran(sb, "hotkeys", "--find", "Num 7"), "a free key");
        Assert.Contains("F6", Ran(sb, "hotkeys", "--free"), "the free keys");
        var json = Answer(Ran(sb, "hotkeys", "--verdict", "here", "--json"));
        Assert.True(json.ToString().Contains("recordKey") && !json.ToString().Contains("iSaverKey"), "the same as JSON");
        Assert.True(sb.Run("hotkeys", "--verdict", "maybe").Code != 0, "no such verdict");
    });

    [Test]
    public static void Names_of_verdicts_and_keys_are_read_as_people_write_them()
    {
        foreach (var (said, id) in new[] { ("here", "here"), ("Change here", "here"), ("requires Concord Companion", "helper"), ("in-game", "in-game"), ("Change in the game", "in-game"), ("Fixed by the mod", "fixed"), ("not sure", "unsure") })
            Assert.Equal(id, HotkeyVerdict.Parse(said), said);
        Assert.Null(HotkeyVerdict.Parse("later"), "no verdict");
        foreach (var (text, code) in new[] { ("VK_HOME", 199), ("NUMPAD6", 77), ("DIK_F5", 63), ("Ctrl Alt Num0", 82), ("\"F9\"", 67) })
            Assert.Equal((int?)code, Hotkeys.NamedKey(text), text);
        Assert.Equal((int?)null, Hotkeys.NamedKey("open the door"), "words are no key");
    }

    [Test]
    public static void The_control_map_reads_keys_mouse_and_the_players_own()
    {
        const string map = "// Main Gameplay\nJump\t0x39\t0xff\t0x8000\t1\t0\t1\t0x4\nAttack\t0xff\t0x0\t0xff\t0\t1\t0\t0x4\nSneak\t0x1d,0x2e\t0xff\t0xff\t1\n\n// Menu Mode\nUp\t0x11\t0xff\t0xff\t0\n";
        Assert.Equal("Jump 57 True, Attack 256 True, Sneak 29 True, Sneak 46 True", string.Join(", ", Hotkeys.ControlMap(map).Select(c => $"{c.Event} {c.Code} {c.InMenu}")), "as shipped");
        Assert.Equal("Jump 34", string.Join(", ", Hotkeys.ControlMap(map, "Jump\t0x22\t0xff\t0x8000\n").Take(1).Select(c => $"{c.Event} {c.Code}")), "the player's own key counts");
    }

    [Test]
    public static void Scripts_are_read_again_only_when_they_changed() => With(Keepers(), [("Fixed", "ConcordTestKeys")], sb =>
    {
        var seen = sb.State("hotkey-scripts.json");
        var first = File.ReadAllText(seen);
        Assert.Contains("concordtestkeys", first, "what was seen is kept");
        Ran(sb, "hotkeys");
        Assert.Equal(first, File.ReadAllText(seen), "and stays the same");
        File.Delete(Path.Combine(sb.Root, "mods", "Fixed", "Scripts", "ConcordTestKeys.pex"));
        Ran(sb, "hotkeys");
        Assert.False(HotkeyFind.Rows(Summary(sb), null, null).Any(r => S(r["setting"]).StartsWith("script:")), "a script that is gone has no keys");
        File.WriteAllText(seen, "not json");
        Ran(sb, "hotkeys");
    });
}
