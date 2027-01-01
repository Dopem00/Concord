using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>Lane w022-hotkeychange: `concord hotkeys set | changes | undo | reapply`. Which key's home is proven, every file
/// kind written into "Concord - Hotkeys" with all other bytes as they were, the refusals, undo, and a mod's update.</summary>
public static class HotkeyChangeTests
{
    private const string Mod = HotkeyChanges.ModName;
    private const string HelperId = "mcmhelper:Lantern_Id Shown|iLanternKey:Controls";
    private const string IniId = "config:skse/plugins/farview.ini#Keys.iZoomKey";

    private static string Menu(string name, params string[] controls) =>
        $"{{\"modName\":\"{name}\",\"displayName\":\"{name} Shown\",\"pages\":[{{\"pageDisplayName\":\"Main\",\"content\":[{string.Join(",", controls)}]}}]}}";

    private static string Keymap(string id, string label, string? source) =>
        $"{{\"id\":\"{id}\",\"text\":\"{label}\",\"type\":\"keymap\"{(source == null ? "" : $",\"valueOptions\":{{\"sourceType\":\"{source}\"}}")}}}";

    /// <summary>One mod per kind of key. A DLL is plain text that names what it reads, as the real ones do.</summary>
    private static Dictionary<string, string> Mods() => new()
    {
        ["mods/Lantern/MCM/Config/Lantern_Id/config.json"] = Menu("Lantern_Id", Keymap("iLanternKey:Controls", "Lantern key", "ModSettingInt")),
        ["mods/Lantern/MCM/Config/Lantern_Id/settings.ini"] = "[Controls]\niLanternKey=48\niOther=5\n",
        ["mods/Lantern/SKSE/Plugins/Lantern.dll"] = "\0Data\\MCM\\Settings\\Lantern_Id.ini\0iLanternKey\0",
        ["mods/Guess/MCM/Config/Guess_Id/config.json"] = Menu("Guess_Id", Keymap("iGuessKey:Controls", "Guess key", "ModSettingInt")),
        ["mods/Guess/MCM/Config/Guess_Id/settings.ini"] = "[Controls]\niGuessKey=49\n",
        ["mods/Saved/MCM/Config/Saved_Id/config.json"] = Menu("Saved_Id", Keymap("iSavedKey", "Saved key", "PropertyValueInt")),
        ["mods/Armour/MCM/Config/Armour_Id/config.json"] = Menu("Armour_Id", Keymap("Armour_Toggle", "Toggle helmet", null)),
        ["mods/Armour/MCM/Config/Armour_Id/keybinds.json"] = "{\"modName\":\"Armour_Id\",\"keybinds\":[{\"id\":\"Armour_Toggle\",\"desc\":\"x\"}]}",
        ["mods/Armour/MCM/Settings/keybinds.json"] = "{\n  \"keybinds\": [\n    { \"id\": \"Armour_Toggle\", \"keycode\": 35, \"modName\": \"Armour_Id\" },\n    { \"id\": \"Other\", \"keycode\": 36, \"modName\": \"Other_Id\" }\n  ],\n  \"version\": 1\n}",
        ["mods/Far View/SKSE/Plugins/FarView.ini"] = "; Far View\r\n[Keys]\r\n; DirectX scan code\r\niZoomKey = 0x2F   ; V\r\niZoomModifier=42\r\n\r\n[Main]\r\nfSpeed=1.5\r\n",
        ["mods/Far View/SKSE/Plugins/FarView.dll"] = "\0Data/SKSE/Plugins/FarView.ini\0iZoomKey\0iZoomModifier\0",
        ["mods/Senses/SKSE/Plugins/Senses.json"] = "{\r\n\t\"keys\": { \"mark_key\": 33 },\r\n\t\"note\": \"a  b\",\r\n\t\"list\": [1,2 ,3]\r\n}",
        ["mods/Senses/SKSE/Plugins/Senses.dll"] = "\0Senses.json\0mark_key\0",
        ["mods/Banners/SKSE/Plugins/Banners.toml"] = "# Windows virtual key codes\n[ui]\nmenu_hotkey = 120 # F9\ntitle = \"x\"\n",
        ["mods/Banners/SKSE/Plugins/Banners.dll"] = "\0Banners.toml\0menu_hotkey\0",
        ["mods/Scope/SKSE/Plugins/Scope.ini"] = "[Main]\n; Mouse button used to zoom [Default: 1 (Right mouse button)]\niScopeKey = 1\n",
        ["mods/Scope/SKSE/Plugins/Scope.dll"] = "\0Scope.ini\0iScopeKey\0",
        ["mods/Poller/SKSE/Plugins/Poller.ini"] = "[Main]\niPollKey = 50\n",
        ["mods/Poller/SKSE/Plugins/Poller.dll"] = "\0Poller.ini\0iPollKey\0GetAsyncKeyState\0",
        ["mods/Nameless/SKSE/Plugins/Nameless.ini"] = "[Main]\niNamelessKey = 51\n",
        ["mods/Nameless/SKSE/Plugins/Nameless.dll"] = "\0Other.ini\0iNamelessKey\0",
        ["mods/Talk/SKSE/Plugins/SkyrimNet.dll"] = "\0Hotkey.yaml\0",
        ["mods/Talk/SKSE/Plugins/SkyrimNet/config/Hotkey.yaml"] = "# keys\nhotkeys:\n  recordKey: 118   # F7\n  textKey: 119\n",
        ["mods/Leash/SKSE/Plugins/Leash.dll"] = "\0leash.controls.hotkey\0",
        ["mods/Leash/SKSE/Plugins/SkyrimNet/config/plugins/Leash/settings.yaml"] = "leash:\n  controls:\n    hotkey: 220\n    range: 4\n",
        ["mods/Leash/SKSE/Plugins/SkyrimNet/config/plugins/Leash/manifest.yaml"] = "plugin:\n  name: Leash\nschema:\n  fields:\n    - path: leash.controls.hotkey\n      name: Leash key\n      type: hotkey\n      defaultValue: 220\n",
    };

    private static Sandbox Make(Action<Dictionary<string, string>>? more = null)
    {
        var mods = Mods();
        more?.Invoke(mods);
        var sb = new Sandbox(mods);
        Refresh(sb);
        return sb;
    }

    private static void Refresh(Sandbox sb)
    {
        var (code, text) = sb.Run("extract");
        Assert.Equal(0, code, "extract: " + text);
        (code, text) = sb.Run("sheet");
        Assert.Equal(0, code, "sheet: " + text);
        (code, text) = sb.Run("hotkeys");
        Assert.Equal(0, code, "hotkeys: " + text);
    }

    private static void With(Action<Sandbox> test, Action<Dictionary<string, string>>? more = null)
    {
        var before = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => new HashSet<string>();
        try { using var sb = Make(more); test(sb); }
        finally { Concord.Cli.Program.RunningNow = before; }
    }

    private static JsonNode Answer(string text) => JsonNode.Parse(text[text.IndexOf('{')..(text.LastIndexOf('}') + 1)])!;
    private static string S(JsonNode? n) => n?.ToString() ?? "";
    private static JsonNode Row(Sandbox sb, string setting) =>
        JsonNode.Parse(File.ReadAllText(sb.State("hotkeys-summary.json")))!["all"]!.AsArray().FirstOrDefault(r => S(r!["setting"]).Equals(setting, StringComparison.OrdinalIgnoreCase))
        ?? throw new AssertException($"no binding {setting} in " + string.Join(", ", JsonNode.Parse(File.ReadAllText(sb.State("hotkeys-summary.json")))!["all"]!.AsArray().Select(r => S(r!["setting"]))));
    private static string Ours(Sandbox sb, string rel) => Path.Combine(sb.Root, "mods", Mod, rel.Replace('/', Path.DirectorySeparatorChar));
    private static byte[] Theirs(Sandbox sb, string rel) => File.ReadAllBytes(Path.Combine(sb.Root, "mods", rel));

    private static JsonNode Preview(Sandbox sb, string setting, string key)
    {
        var (code, text) = sb.Run("hotkeys", "set", setting, "--key", key, "--json");
        Assert.Equal(0, code, $"preview {setting} {key}: {text}");
        return Answer(text)["preview"]!;
    }

    private static JsonNode Set(Sandbox sb, string setting, string key)
    {
        var p = Preview(sb, setting, key);
        Assert.Null(p["refusal"], $"no refusal for {setting} {key}");
        var (code, text) = sb.Run("hotkeys", "set", setting, "--key", key, "--apply", "--json");
        Assert.Equal(0, code, $"apply {setting} {key}: {text}");
        return Answer(text);
    }

    private static string Refused(Sandbox sb, string setting, string key)
    {
        var p = Preview(sb, setting, key);
        var why = S(p["refusal"]);
        Assert.True(why.Length > 0, $"{setting} on {key} is refused");
        var (code, text) = sb.Run("hotkeys", "set", setting, "--key", key, "--apply");
        Assert.True(code != 0, "the refused change is not written either: " + text);
        return why;
    }

    private static void TurnOn(Sandbox sb, bool top = true)
    {
        var file = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        var lines = File.ReadAllLines(file).Where(l => l != "+" + Mod).ToList();
        if (top) lines.Insert(0, "+" + Mod); else lines.Add("+" + Mod);
        File.WriteAllLines(file, lines);
    }

    /// <summary>The file is the old one with one stretch of text swapped: every other byte is where it was.</summary>
    private static void Only(byte[] old, byte[] now, string from, string to, Encoding? enc = null)
    {
        var e = enc ?? Encoding.UTF8;
        var (a, b) = (Encoding.Latin1.GetString(old), Encoding.Latin1.GetString(now));
        var (f, t) = (Encoding.Latin1.GetString(e.GetBytes(from)), Encoding.Latin1.GetString(e.GetBytes(to)));
        Assert.Equal(1, a.Split(f).Length - 1, $"'{from}' is once in the old file");
        Assert.Equal(a.Replace(f, t), b, $"only '{from}' became '{to}'");
    }

    private static string Throws(Action a)
    {
        try { a(); }
        catch (InvalidOperationException e) { return e.Message; }
        throw new AssertException("expected a refusal");
    }

    // ------------------------------------------------------------------ which key can be changed
    [Test]
    public static void Every_kind_is_proven_or_says_why_not() => With(sb =>
    {
        void Can(string setting, string kind, string codes, int code)
        {
            var r = Row(sb, setting);
            Assert.True((bool)r["can_change"]!, $"{setting} can be changed: {r}");
            Assert.Equal($"{kind} {codes} {code}", $"{r["kind"]} {r["codes"]} {r["code"]}", setting);
        }
        void Not(string setting, string kind, string why)
        {
            var r = Row(sb, setting);
            Assert.False((bool)r["can_change"]!, $"{setting} cannot: {r}");
            Assert.Equal(kind, S(r["kind"]), setting);
            Assert.Contains(why, S(r["why"]), setting);
            Assert.True(S(r["how"]).Length > 0, "it says where the key is changed: " + setting);
        }
        Can(HelperId, "mcm-helper-ini", "dx", 48);
        Can("mcmhelper:Armour_Id Shown|Armour_Toggle", "mcm-helper-keybinds", "dx", 35);
        Can(IniId, "skse-config", "dx", 47);
        Can("config:skse/plugins/senses.json#keys.mark_key", "skse-config", "dx", 33);
        Can("config:skse/plugins/banners.toml#ui.menu_hotkey", "skse-config", "vk", 67);       // VK 120 = F9 = scan code 67
        Can("config:skse/plugins/scope.ini#Main.iScopeKey", "skse-config", "mouse", 257);
        Can("skyrimnet:skse/plugins/skyrimnet/config/hotkey.yaml#hotkeys.recordKey", "skyrimnet-hotkeys", "vk", 65);
        Can("config:skse/plugins/skyrimnet/config/plugins/leash/settings.yaml#leash.controls.hotkey", "skyrimnet-plugin", "vk", 43);
        Not("mcmhelper:Guess_Id Shown|iGuessKey:Controls", "unproven", "nothing proves the mod reads the key again");
        Not("config:skse/plugins/poller.ini#Main.iPollKey", "unproven", "which kind of key number");
        Not("config:skse/plugins/nameless.ini#Main.iNamelessKey", "unproven", "No DLL of the mod names both");
        Assert.Contains("MCM > ", S(Row(sb, "mcmhelper:Guess_Id Shown|iGuessKey:Controls")["how"]), "the way through the menu");
    });

    [Test]
    public static void A_key_only_in_the_save_is_never_written()
    {
        // MCM Helper gives a property's key no default in a file, so the binding is made by hand here
        using var sb = new Sandbox(Mods());
        var inst = new Instance(sb.Root);
        var v = VirtualData.Build(new Profile(inst, "Test"), new Concord.Core.Util.RunLog { Quiet = true });
        var homes = new HotkeyHomes(v, new ScriptStore(v));
        foreach (var id in new[] { "mcmhelper:Saved_Id|iSavedKey", "mcm:savedmenu|Keys|3" })
        {
            var b = new Binding(38, "L", "Saved", id, "Saved key", "MCM Saved > Main", "SKSE", null, true, null, "Saved");
            var row = new HotkeyRow(b, homes.Of(b));
            Assert.Equal("save", row.Home.Kind, id);
            Assert.False(row.Home.CanChange, id);
            Assert.Equal("Change it in the game: MCM > Saved > Main", row.Home.How, id);
            var changes = new HotkeyChanges(homes, inst.ModsDir, [], sb.State(""), Path.Combine(sb.Ws, "backups"), Path.Combine(sb.Ws, "ledger.jsonl"));
            var (p, bytes) = changes.Preview(row, 65, [row], DateTime.Now);
            Assert.Contains("save game", p.Refusal!, id);
            Assert.Equal(0, bytes.Length, "nothing to write");
        }
    }

    [Test]
    public static void A_script_proves_a_key_only_when_it_registers_it_at_every_load()
    {
        const string id = "iHoodKey:Controls";
        static PexKeyStep Step(string? calls = null, string? registers = null, bool unknown = false, params string[] guards) => new([], [.. guards], unknown, calls, registers);
        static bool Loads(params PexKeyFunction[] f)
        {
            var s = Fixtures.Pex("ConcordTestKeys");
            s.KeyFunctions.Clear();
            s.KeyFunctions.AddRange(f);
            return HotkeyHomes.RegistersOnLoad(s, id);
        }
        Assert.True(Loads(new PexKeyFunction(null, "OnGameReload", [Step(registers: id)])), "straight in OnGameReload");
        Assert.True(Loads(new PexKeyFunction(null, "OnPlayerLoadGame", [Step(calls: "Setup")]), new PexKeyFunction(null, "Setup", [Step(registers: "IHOODKEY:controls")])), "through a function");
        Assert.False(Loads(new PexKeyFunction(null, "OnSettingChange", [Step(registers: id)])), "only when the menu changes it");
        Assert.False(Loads(new PexKeyFunction(null, "OnGameReload", [Step(registers: "iOther:Controls")])), "another key");
        Assert.False(Loads(new PexKeyFunction(null, "OnGameReload", [Step(registers: id, guards: "bOn")])), "behind a check");
        Assert.False(Loads(new PexKeyFunction(null, "OnGameReload", [Step(registers: id, unknown: true)])), "behind something Concord cannot read");
        Assert.False(Loads(new PexKeyFunction("Busy", "OnGameReload", [Step(registers: id)])), "only in one state");
        Assert.False(Loads(new PexKeyFunction(null, "OnGameReload", [Step(calls: "A")]), new PexKeyFunction(null, "A", [Step(calls: "OnGameReload")])), "a circle ends");
    }

    [Test]
    public static void Two_files_with_the_same_key_prove_nothing() => With(sb =>
    {
        var r = Row(sb, IniId);
        Assert.False((bool)r["can_change"]!, "which file wins is unknown");
        Assert.Contains("farview_custom.ini holds the same key", S(r["why"]), "it says which");
    }, m =>
    {
        m["mods/Far View/SKSE/Plugins/FarView_custom.ini"] = "[Keys]\niZoomKey=20\n";
        m["mods/Far View/SKSE/Plugins/FarView.dll"] += "FarView_custom.ini\0";
    });

    [Test]
    public static void A_settings_ini_belongs_to_the_DLL_that_names_its_folder() => With(sb =>
    {
        var r = Row(sb, "config:skse/plugins/porter/settings.ini#Menu.iPorterKey");
        Assert.True((bool)r["can_change"]!, "another mod's settings.ini with the same key does not count: " + r);
        Assert.False((bool)Row(sb, "config:skse/plugins/stray/settings.ini#Menu.iPorterKey")["can_change"]!, "no DLL names the folder of this one");
    }, m =>
    {
        m["mods/Porter/SKSE/Plugins/Porter/settings.ini"] = "; DirectX scan code\n[Menu]\niPorterKey = 66\n";
        m["mods/Porter/SKSE/Plugins/Porter.dll"] = "\0Data/SKSE/Plugins/Porter/settings.ini\0iPorterKey\0";
        m["mods/Stray/SKSE/Plugins/Stray/settings.ini"] = "; DirectX scan code\n[Menu]\niPorterKey = 67\n";
    });

    [Test]
    public static void A_SkyrimNet_key_not_in_the_file_yet_shows_its_default() => With(sb =>
    {
        var r = Row(sb, "config:skse/plugins/skyrimnet/config/plugins/leash/settings.yaml#leash.controls.hotkey");
        Assert.Equal("vk 43", $"{r["codes"]} {r["code"]}", "the manifest's 220 is a Windows code: backslash");
    }, m => m["mods/Leash/SKSE/Plugins/SkyrimNet/config/plugins/Leash/settings.yaml"] = "leash:\n  controls:\n    range: 4\n");

    // ------------------------------------------------------------------ writing, one file kind after the other
    [Test]
    public static void Every_file_kind_is_written_with_all_other_bytes_as_they_were() => With(sb =>
    {
        void Case(string setting, string key, string file, string from, string to)
        {
            var before = Theirs(sb, file);
            var a = Set(sb, setting, key);
            var rel = file[(file.IndexOf('/') + 1)..];
            Only(before, File.ReadAllBytes(Ours(sb, rel)), from, to);
            Assert.True(before.AsSpan().SequenceEqual(Theirs(sb, file)), "the mod's own file is untouched: " + file);
            Assert.True(a["read_back"]!.AsArray().Count > 0 && S(a["change"]!["ledger_id"]).Length > 0, "read back and in the ledger");
        }
        Case(IniId, "F7", "Far View/SKSE/Plugins/FarView.ini", "0x2F", "0x41");
        Case("config:skse/plugins/senses.json#keys.mark_key", "Num 8", "Senses/SKSE/Plugins/Senses.json", "33", "72");
        Case("config:skse/plugins/banners.toml#ui.menu_hotkey", "F10", "Banners/SKSE/Plugins/Banners.toml", "120", "121");
        Case("config:skse/plugins/scope.ini#Main.iScopeKey", "Mouse 4", "Scope/SKSE/Plugins/Scope.ini", "iScopeKey = 1", "iScopeKey = 3");
        Case("mcmhelper:Armour_Id Shown|Armour_Toggle", "F11", "Armour/MCM/Settings/keybinds.json", "35", "87");
        Case("skyrimnet:skse/plugins/skyrimnet/config/hotkey.yaml#hotkeys.recordKey", "F6", "Talk/SKSE/Plugins/SkyrimNet/config/Hotkey.yaml", "118", "117");
        Case("config:skse/plugins/skyrimnet/config/plugins/leash/settings.yaml#leash.controls.hotkey", "Right Shift", "Leash/SKSE/Plugins/SkyrimNet/config/plugins/Leash/settings.yaml", "220", "161");
        // MCM Helper: the user's file is not there yet - a new one holds this key alone, the defaults stay the defaults
        Set(sb, HelperId, "K");
        Assert.Equal("[Controls]\r\niLanternKey = 37\r\n", File.ReadAllText(Ours(sb, "MCM/Settings/Lantern_Id.ini")), "a file with the one key");
        // the ledger, the changes, and the table rewritten without the user asking
        Assert.Equal(8, Ledger.Read(Ledger.FileFor(sb.Ws)).Count(e => e.What.StartsWith("hotkey ", StringComparison.Ordinal)), "eight ledger entries");
        Assert.Equal("F7", S(Row(sb, IniId)["pending"]), "the mod is off in MO2: the key waits");
        TurnOn(sb);
        Refresh(sb);
        Assert.Equal("65", S(Row(sb, IniId)["code"]), "on: the key counts");
        Assert.Equal("Far View", S(Row(sb, IniId)["mod"]), "the real mod keeps its name");
        Assert.Equal("37", S(Row(sb, HelperId)["code"]), "MCM Helper's file wins over the defaults");
        Assert.Null(Row(sb, IniId)["pending"], "nothing waits any more");
        var all = JsonNode.Parse(File.ReadAllText(sb.State("hotkeys-summary.json")))!;
        Assert.False(all["all"]!.AsArray().Any(r => S(r!["mod"]) == Mod), "Concord's own mod is no user of a key");
    });

    [Test]
    public static void Encodings_and_line_ends_stay()
    {
        const string text = "; Größe\r\n[Keys]\r\niZoomKey=47\r\nsName=Fjölnir\r\n\r\n";
        byte[] With(byte[] mark, Encoding e, string t) => [.. mark, .. e.GetBytes(t)];
        foreach (var (what, enc, bytes) in new[]
        {
            ("UTF-16", Encoding.Unicode, With([0xFF, 0xFE], Encoding.Unicode, text)), ("UTF-8 with its mark", Encoding.UTF8, With([0xEF, 0xBB, 0xBF], Encoding.UTF8, text)),
            ("plain UTF-8", Encoding.UTF8, With([], Encoding.UTF8, text)), ("an old code page", Encoding.Latin1, With([], Encoding.Latin1, text)),
            ("LF, no last line end", Encoding.UTF8, With([], Encoding.UTF8, text.Replace("\r\n", "\n").TrimEnd())), ("mixed line ends", Encoding.UTF8, With([], Encoding.UTF8, "[A]\nx=1\r\n[Keys]\niZoomKey=47\r\n\n\n")),
        })
        {
            Only(bytes, HotkeyPatch.Set("skse/plugins/farview.ini", bytes, "Keys.iZoomKey", 65), "iZoomKey=47", "iZoomKey=65", enc);
            Assert.Equal("47", HotkeyPatch.Read("a.ini", bytes, "Keys.iZoomKey"), what);
        }
        byte[] J(string t) => Encoding.UTF8.GetBytes(t);
        Only(J("{ // note\n \"a\": {\"Key\": \"0x1f\",}, \"b\":[ 31 ] }"), HotkeyPatch.Set("a.json", J("{ // note\n \"a\": {\"Key\": \"0x1f\",}, \"b\":[ 31 ] }"), "a.Key", 74), "0x1f", "0x4a");
        // a key the ini does not hold yet goes to the end of its section
        Assert.Equal("[Keys]\nb=2\nKeyA=65\n\n[Z]\nc=1\n", Encoding.UTF8.GetString(HotkeyPatch.Set("a.ini", J("[Keys]\nb=2\n\n[Z]\nc=1\n"), "Keys.KeyA", 65)), "added in its section");
        Assert.Contains("no key", Throws(() => HotkeyPatch.Set("a.json", J("{\"x\":1}"), "a.Key", 65)), "no key is added to a json file");
        Assert.Contains("times", Throws(() => HotkeyPatch.Set("a.json", J("{\"Key\":1,\"Key\":2}"), "Key", 65)), "a key twice in a json file");
        Assert.Contains("JSON", Throws(() => HotkeyPatch.Set("a.json", J("{\"Key\":"), "Key", 65)), "a broken json file");
    }

    // ------------------------------------------------------------------ refusals
    [Test]
    public static void A_wrong_key_is_refused_in_plain_words() => With(sb =>
    {
        Assert.Contains("Esc belongs", Refused(sb, IniId, "Esc"), "Esc");
        Assert.Contains("mouse button or a controller", Refused(sb, IniId, "Mouse 4"), "a mouse button for a keyboard setting");
        Assert.Contains("Pick a mouse button", Refused(sb, "config:skse/plugins/scope.ini#Main.iScopeKey", "F7"), "a key for a mouse setting");
        Assert.Contains("already", Refused(sb, "config:skse/plugins/senses.json#keys.mark_key", "F"), "the key it has");
        Assert.Contains("nothing proves", Refused(sb, "mcmhelper:Guess_Id Shown|iGuessKey:Controls", "F7"), "an unproven key");
        (string[] Args, string Says)[] bad =
        [
            ([IniId, "--code", "200000"], "no key code Concord knows"), ([IniId, "--code", "95"], "no key code Concord knows"), ([IniId, "--code", "F7"], "--code takes a key's number"),
            ([IniId, "--key", "Frobnicate"], "no key is called"), (["config:skse/plugins/nothere.ini#a", "--key", "F7"], "no key setting"),
            ([IniId], "usage"), ([IniId, "--key", "F7", "--code", "65"], "usage"),
        ];
        foreach (var (args, says) in bad)
        {
            var (code, text) = sb.Run(["hotkeys", "set", .. args]);
            Assert.True(code != 0, "refused: " + string.Join(" ", args));
            Assert.Contains(says, text, string.Join(" ", args));
        }
        // a Windows code has one number for numpad Enter and Enter
        Assert.Contains("Windows key code", Refused(sb, "config:skse/plugins/banners.toml#ui.menu_hotkey", "Num Enter"), "a key without its own Windows code");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "nothing was written");
    });

    [Test]
    public static void A_key_that_is_changed_is_never_told_as_failed_because_of_the_list() => With(sb =>
    {
        Preview(sb, IniId, "F7");
        // another program has the list open at that moment
        using var held = File.Open(sb.State("hotkeys.md"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply");
        Assert.True(code == 0, "changed: " + text);
        Assert.Contains("Done", text, "says so");
        Assert.Contains("could not be renewed", text, "and what is not up to date");
    });

    [Test]
    public static void Apply_needs_the_preview_and_closed_programs() => With(sb =>
    {
        var (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply");
        Assert.True(code != 0, "no preview, no write");
        Assert.Contains("no preview yet", text, "it says so");
        Preview(sb, IniId, "F7");
        (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F6", "--apply");
        Assert.Contains("no preview yet", text, "another key than previewed");
        foreach (var exe in new[] { "ModOrganizer", "SkyrimSE" })
        {
            Concord.Cli.Program.RunningNow = () => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { exe };
            (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply");
            Assert.True(code != 0, exe + " is open");
            Assert.Contains(exe + " is running", text, "it says which");
            Assert.Equal(0, sb.Run("hotkeys", "set", IniId, "--key", "F7").Code, "a preview works while it runs");
        }
        Concord.Cli.Program.RunningNow = () => new HashSet<string>();
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "nothing was written");
        Assert.Equal(0, sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply").Code, "closed: written");
    });

    [Test]
    public static void A_key_taken_since_the_preview_is_not_written() => With(sb =>
    {
        Preview(sb, IniId, "F7");
        Set(sb, "config:skse/plugins/senses.json#keys.mark_key", "F7");
        var (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply");
        Assert.True(code != 0, "F7 got taken in between");
        Assert.Contains("F7 got taken since the preview by Senses", text, "it names the mod");
        Assert.False(File.Exists(Ours(sb, "SKSE/Plugins/FarView.ini")), "nothing written");
        // the same command again: the new preview was shown with the warning, so now it is the user's own decision
        var p = Preview(sb, IniId, "F7");
        Assert.True(p["in_use"]!.AsArray().Any(x => S(x).Contains("Senses")), "the new preview warns: " + p);
        Assert.Equal(0, sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply").Code, "written after the warning");
        // the file changed under the preview
        Preview(sb, "config:skse/plugins/banners.toml#ui.menu_hotkey", "F10");
        sb.Write("mods/Banners/SKSE/Plugins/Banners.toml", "# Windows virtual key codes\n[ui]\nmenu_hotkey = 120\nnew = 1\n");
        (code, text) = sb.Run("hotkeys", "set", "config:skse/plugins/banners.toml#ui.menu_hotkey", "--key", "F10", "--apply");
        Assert.True(code != 0, "another file than previewed");
        Assert.Contains("changed since the preview", text, "it says so");
    });

    [Test]
    public static void The_preview_warns_about_users_modifiers_and_the_game() => With(sb =>
    {
        var p = Preview(sb, IniId, "B");
        Assert.True(p["in_use"]!.AsArray().Any(x => S(x) == "Lantern: Lantern key"), "the mod on the key: " + p["in_use"]);
        Assert.True(p["notes"]!.AsArray().Any(x => S(x).Contains("iZoomModifier = 42")), "its modifier: " + p["notes"]);
        Assert.Equal("0x2F>0x30", $"{p["old_value"]}>{p["new_value"]}", "old and new as the file writes them");
        Assert.Equal("activate", S(Preview(sb, IniId, "E")["game_use"]), "Skyrim's own use");
        var (_, text) = sb.Run("hotkeys", "set", IniId, "--key", "B");
        foreach (var part in new[] { "WARNING: B is in use already by Lantern", "skse/plugins/farview.ini", "0x2F -> 0x30", "Preview: nothing has changed yet", Mod })
            Assert.Contains(part, text, "the text preview");
    });

    /// <summary>An AI app can ask for the write at once. Then only the question can tell the player what the preview says.</summary>
    [Test]
    public static void The_question_of_an_AI_app_shows_the_warning_the_old_value_and_the_file() => With(sb =>
    {
        var was = (Concord.Cli.McpServer.CanElicit, Concord.Cli.McpServer.ChatApprovalForTests);
        try
        {
            (Concord.Cli.McpServer.CanElicit, Concord.Cli.McpServer.ChatApprovalForTests) = (false, true);
            var (call, problem) = Concord.Cli.McpServer.Prepare("concord_decisions", new JsonObject { ["action"] = "settings change", ["name"] = IniId, ["value"] = "B", ["apply"] = true });
            Assert.Null(problem, "prepared");
            List<string> look = [];
            var (no, what) = Concord.Cli.McpServer.LookFirst(call!.Outside!, call.Cmd!, c => Task.FromResult(sb.Run(c)), look).GetAwaiter().GetResult();
            Assert.Null(no, "possible");
            var question = Concord.Cli.McpServer.Approval(what!, null, call.Cmd!, sb.Ws, default, look).GetAwaiter().GetResult().Refused ?? "";
            string[] parts = ["WARNING: B is in use already by Lantern", "file: skse/plugins/farview.ini", "0x2F -> 0x30", "turn it on afterwards"];
            foreach (var part in parts) Assert.Contains(part, question, "the question");
            Assert.False(question.Contains("write it:") || question.Contains("nothing has changed yet"), "and not what only a preview says: " + question);
            var token = System.Text.RegularExpressions.Regex.Match(question, "ok-[0-9a-f]+").Value;
            // the second call brings the yes and looks no more
            var yes = Concord.Cli.McpServer.Approval(what!, token, call.Cmd!, sb.Ws, default).GetAwaiter().GetResult().Approved ?? "";
            var log = File.ReadAllText(Path.Combine(sb.Ws, "ledger", "approvals.jsonl"));
            foreach (var part in parts)
            {
                Assert.Contains(part, yes, "the answer after the yes");
                Assert.True(JsonNode.Parse(log)!["shown"]!.AsArray().Any(l => S(l).Contains(part)), "the log: " + log);
            }
            var (code, text) = sb.Run(call.Cmd!);
            Assert.Equal(0, code, "and the write is the one that was shown: " + text);
        }
        finally { (Concord.Cli.McpServer.CanElicit, Concord.Cli.McpServer.ChatApprovalForTests) = was; }
    });

    [Test]
    public static void A_long_preview_is_cut_and_its_warning_stays()
    {
        var said = "note before\nPreview: nothing has changed yet.\nFar View: Zoom: V -> B\n" + string.Concat(Enumerable.Range(0, 30).Select(i => $"  note: {i} " + new string('n', 90) + "\n")) +
                   $"  WARNING: B is in use already by {string.Join("; ", Enumerable.Range(0, 60).Select(i => "Lantern " + i))}\n  sPassword: hunter-old -> hunter-new\n  write it: concord settings change x --apply\n";
        var lines = Concord.Cli.McpServer.PreviewLines(said);
        Assert.True(lines[0] == "Far View: Zoom: V -> B" && lines.Any(l => l.StartsWith("WARNING: B is in use already by Lantern 0; Lantern 1", StringComparison.Ordinal)), string.Join("\n", lines));
        Assert.True(lines.Sum(l => l.Length) < 1100 && lines[^1].Contains("more line(s) in the preview"), "short enough to read: " + lines.Sum(l => l.Length));
        // four long warnings leave the old value and the file where they are
        var four = Concord.Cli.McpServer.PreviewLines("Preview: nothing has changed yet.\nFar View: Zoom: V -> B\n" + string.Concat(Enumerable.Range(0, 4).Select(i => $"  WARNING: {i} " + new string('w', 600) + "\n")) + "  file: a.ini\n  iZoomKey: 47 -> 48\n");
        Assert.True(four.Count == 7 && four.Contains("file: a.ini") && four.Contains("iZoomKey: 47 -> 48"), string.Join("\n", four));
        Assert.False(lines.Any(l => l.Contains("hunter") || l.Contains("write it") || l.Contains("note before")), string.Join("\n", lines));
    }

    [Test]
    public static void A_file_that_wins_over_the_mod_is_named() => With(sb =>
    {
        // MO2's overwrite folder wins over every mod
        sb.Write("overwrite/SKSE/Plugins/FarView.ini", "[Keys]\n; DirectX scan code\niZoomKey = 0x2F\n");
        Refresh(sb);
        Assert.Contains("Overwrite", S(Row(sb, IniId)["blocked"]), "the table says so before a click");
        Assert.Contains("Overwrite folder has its own copy", Refused(sb, IniId, "F7"), "and the change is refused");
        File.Delete(Path.Combine(sb.Root, "overwrite", "SKSE", "Plugins", "FarView.ini"));
        // a mod sorted below Concord's
        Set(sb, IniId, "F7");
        TurnOn(sb, top: false);
        Assert.Contains($"The mod 'Far View' sits below '{Mod}'", Refused(sb, IniId, "F8"), "a mod that wins");
        TurnOn(sb);
        Set(sb, IniId, "F8");
    });

    // ------------------------------------------------------------------ undo
    [Test]
    public static void Undo_takes_back_one_key_and_the_last_one_the_mod() => With(sb =>
    {
        var second = "[Keys]\r\n; DirectX scan code\r\niZoomKey = 0x2F\r\niMapKey = 0x31\r\n";
        sb.Write("mods/Far View/SKSE/Plugins/FarView.ini", second);
        sb.Write("mods/Far View/SKSE/Plugins/FarView.dll", "\0FarView.ini\0iZoomKey\0iMapKey\0");
        Refresh(sb);
        const string mapId = "config:skse/plugins/farview.ini#Keys.iMapKey";
        var a = S(Set(sb, IniId, "F7")["id"]);
        var b = S(Set(sb, mapId, "F8")["id"]);
        var c = S(Set(sb, IniId, "F6")["id"]);
        var file = Ours(sb, "SKSE/Plugins/FarView.ini");
        Assert.Equal(second.Replace("0x2F", "0x40").Replace("0x31", "0x42"), File.ReadAllText(file), "several changes in one file of one mod");
        var (code, text) = sb.Run("hotkeys", "undo", a, "--apply");
        Assert.True(code != 0, "the first change of a key changed twice");
        Assert.Contains($"undo {c} first", text, "it names the later one");
        Assert.Equal(0, sb.Run("hotkeys", "undo", c).Code, "a preview");
        Assert.Contains("0x40", File.ReadAllText(file), "a preview undoes nothing");
        Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
        Assert.True(sb.Run("hotkeys", "undo", c, "--apply").Code != 0, "MO2 is open");
        Concord.Cli.Program.RunningNow = () => new HashSet<string>();
        Assert.Equal(0, sb.Run("hotkeys", "undo", c, "--apply").Code, "undone");
        Assert.Equal(second.Replace("0x2F", "0x41").Replace("0x31", "0x42"), File.ReadAllText(file), "back to the change before");
        Assert.Equal(0, sb.Run("hotkeys", "undo", a, "--apply").Code, "the first one now");
        Assert.Equal(second.Replace("0x31", "0x42"), File.ReadAllText(file), "the other key stays changed");
        Assert.True(sb.Run("hotkeys", "undo", a, "--apply").Code != 0, "not twice");
        // the last change: MO2 has the mod on, so its folder goes into the backups and then the mod is turned off
        TurnOn(sb);
        SafeMoveTests.UndoWithAnOpenFile(sb, Mod, "hotkeys", "undo", b, "--apply");
        (code, text) = sb.Run("hotkeys", "undo", b, "--apply");
        Assert.Equal(0, code, text);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "the mod is gone from MO2's mods");
        Assert.True(File.Exists(Path.Combine(sb.Ws, "backups", "hotkeys", b, Mod, "SKSE", "Plugins", "FarView.ini")), "and kept in the backups");
        Assert.False(File.ReadAllText(Path.Combine(sb.Root, "profiles", "Test", "modlist.txt")).Contains("+" + Mod), "off in MO2's list");
        Assert.Equal(3, Ledger.Read(Ledger.FileFor(sb.Ws)).Count(e => e.What.StartsWith("undo hotkey change", StringComparison.Ordinal) && e.Kind == "revert"), "each undo is in the ledger");
        Assert.Equal("47", S(Row(sb, IniId)["code"]), "the table is right at once");
        Assert.True(Answer(sb.Run("hotkeys", "changes", "--json").Text)["changes"]!.AsArray().All(x => !(bool)x!["can_undo"]!), "nothing left to undo");
        Assert.Contains("no hotkey change", sb.Run("hotkeys", "undo", "20200101-000000-aaaa", "--apply").Text, "an id of nothing");
    });

    [Test]
    public static void Undo_of_one_file_leaves_the_others() => With(sb =>
    {
        var a = S(Set(sb, IniId, "F7")["id"]);
        Set(sb, HelperId, "K");
        Assert.Equal(0, sb.Run("hotkeys", "undo", a, "--apply").Code, "undone");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod, "SKSE")), "its file and empty folders are gone");
        Assert.True(File.Exists(Ours(sb, "MCM/Settings/Lantern_Id.ini")), "the other key stays");
    });

    /// <summary>Review 22 Dec: a damaged hotkey-files.json stopped every hotkeys command, the undo too.</summary>
    [Test]
    public static void Damaged_notes_stop_nothing_and_are_written_again() => With(sb =>
    {
        var a = S(Set(sb, HelperId, "K")["id"]);
        TurnOn(sb);
        var notes = sb.State("hotkey-files.json");
        File.WriteAllText(notes, "{ broken");
        var (code, json, err) = sb.RunSplit("hotkeys", "changes", "--json");
        Assert.Equal(0, code, "the list still works: " + err);
        Assert.Contains(a, json, "with the change in it");
        Assert.Contains("hotkey-files.json is damaged", err, "and it says so");
        var b = S(Set(sb, HelperId, "F7")["id"]);
        Assert.True(JsonNode.Parse(File.ReadAllText(notes)) is JsonArray { Count: 1 }, "the next change writes the notes again");
        File.WriteAllText(notes, "{ broken");
        Assert.Equal(0, sb.Run("hotkeys", "undo", b, "--apply").Code, "the undo works with them damaged");
        Assert.Contains("iLanternKey = 37", File.ReadAllText(Ours(sb, "MCM/Settings/Lantern_Id.ini")), "back to the key before");
    });

    /// <summary>Review 24 Dec: as in SettingsPageTests, for keys.</summary>
    [Test]
    public static void A_key_change_without_its_record_keeps_its_key() => With(sb =>
    {
        TurnOn(sb);
        var file = Ours(sb, "MCM/Settings/Lantern_Id.ini");
        var a = S(Set(sb, HelperId, "K")["id"]);
        var record = Path.Combine(sb.State("hotkey-changes"), a + ".json");
        var whole = File.ReadAllText(record);
        File.WriteAllText(record, "{ \"id\": \"cut");
        var b = S(Set(sb, "mcmhelper:Lantern_Id Shown|iWickKey:Controls", "F7")["id"]);
        var text = File.ReadAllText(file);
        Assert.True(text.Contains("iLanternKey = 37") && text.Contains("iWickKey = 65"), "the next key leaves the first one in: " + text);
        var (code, said, err) = sb.RunSplit("hotkeys", "undo", b, "--apply");
        Assert.Equal(0, code, said + err);
        Assert.Contains(a, err, "the damaged record is named");
        Assert.True(File.Exists(file) && File.ReadAllText(file).Contains("iLanternKey = 37"), "the undo does not take the first key away");
        File.WriteAllText(record, whole);
        Assert.Equal(0, sb.Run("hotkeys", "undo", a, "--apply").Code, "with its record back the first one can be undone");
    }, mods =>
    {
        mods["mods/Lantern/MCM/Config/Lantern_Id/config.json"] = Menu("Lantern_Id", Keymap("iLanternKey:Controls", "Lantern key", "ModSettingInt"), Keymap("iWickKey:Controls", "Wick key", "ModSettingInt"));
        mods["mods/Lantern/MCM/Config/Lantern_Id/settings.ini"] = "[Controls]\niLanternKey=48\niWickKey=49\niOther=5\n";
        mods["mods/Lantern/SKSE/Plugins/Lantern.dll"] = "\0Data\\MCM\\Settings\\Lantern_Id.ini\0iLanternKey\0iWickKey\0";
    });

    [Test, System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void A_key_file_that_cannot_be_read_back_goes_away_again() => With(sb =>
    {
        TurnOn(sb);
        var dir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", Mod, "SKSE", "Plugins"));
        using var closed = NoReading.In(dir);
        Preview(sb, IniId, "F7");
        var (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F7", "--apply");
        Assert.True(code != 0, text);
        Assert.False(File.Exists(Ours(sb, "SKSE/Plugins/FarView.ini")), "no file is left that no record names: " + text);
        Assert.Contains("nothing changed", text, "and it says so");
    });

    // ------------------------------------------------------------------ changed in the game, by hand, by an update
    [Test]
    public static void What_the_game_wrote_into_the_copy_stays() => With(sb =>
    {
        var a = S(Set(sb, HelperId, "K")["id"]);
        TurnOn(sb);
        var file = Ours(sb, "MCM/Settings/Lantern_Id.ini");
        // MCM Helper saves into the file that wins: ours
        File.WriteAllText(file, "[Controls]\r\niLanternKey = 37\r\niOther = 9\r\n");
        Refresh(sb);
        var p = Preview(sb, HelperId, "F7");
        Assert.True(p["notes"]!.AsArray().Any(x => S(x).Contains("in the game or by hand")), "the preview says so");
        var b = S(Set(sb, HelperId, "F7")["id"]);
        Assert.Equal("[Controls]\r\niLanternKey = 65\r\niOther = 9\r\n", File.ReadAllText(file), "the game's own change stays");
        Assert.Equal(0, sb.Run("hotkeys", "undo", b, "--apply").Code, "undone");
        Assert.Equal("[Controls]\r\niLanternKey = 37\r\niOther = 9\r\n", File.ReadAllText(file), "only the key goes back");
        // the key itself changed in the game's menu: there is nothing of Concord's to take back
        File.WriteAllText(file, "[Controls]\r\niLanternKey = 20\r\niOther = 9\r\n");
        var (code, text) = sb.Run("hotkeys", "undo", a, "--apply");
        Assert.True(code != 0, "not over the user's newer key");
        Assert.Contains("changed again since", text, "it says why");
        // the file taken away by hand
        File.Delete(file);
        Assert.Contains("is gone", sb.Run("hotkeys", "undo", a, "--apply").Text, "nothing to undo");
    });

    [Test]
    public static void A_mods_update_is_named_and_taken_over() => With(sb =>
    {
        Set(sb, IniId, "F7");
        TurnOn(sb);
        Refresh(sb);
        Assert.Contains("nothing to do", sb.Run("hotkeys", "reapply").Text, "no update yet");
        var v2 = "; Far View 2\r\n[Keys]\r\n; DirectX scan code\r\niZoomKey = 0x2F\r\niNewKey = 0x14\r\n[New]\r\nbNew=1\r\n";
        sb.Write("mods/Far View/SKSE/Plugins/FarView.ini", v2);
        Assert.Equal(0, sb.Run("hotkeys").Code, "the table again");
        var stale = JsonNode.Parse(File.ReadAllText(sb.State("hotkeys-summary.json")))!["stale"]!.AsArray();
        Assert.Equal(1, stale.Count, "the hidden update is named");
        Assert.Equal("Far View true", $"{stale[0]!["mod"]} {stale[0]!["can_reapply"]}", "with its mod");
        Assert.Contains("STALE", sb.Run("hotkeys", "changes").Text, "on the command line too");
        Assert.Contains("make again", sb.Run("hotkeys", "reapply").Text, "a preview");
        Assert.False(File.ReadAllText(Ours(sb, "SKSE/Plugins/FarView.ini")).Contains("bNew"), "which writes nothing");
        var a = Answer(sb.Run("hotkeys", "reapply", "--apply", "--json").Text);
        Assert.Equal("true 1 0", $"{a["applied"]} {a["files"]!.AsArray().Count} {a["stale"]!.AsArray().Count}", "taken over: " + a);
        Assert.Equal(v2.Replace("0x2F", "0x41"), File.ReadAllText(Ours(sb, "SKSE/Plugins/FarView.ini")), "the new file with the user's key");
        // an update without the key: named, not guessed
        sb.Write("mods/Far View/SKSE/Plugins/FarView.ini", "[Zoom]\r\niZoomKey = 0x2F\r\n");
        a = Answer(sb.Run("hotkeys", "reapply", "--json").Text);
        Assert.Equal(1, a["stale"]!.AsArray().Count, "still named: " + a);
        // both changed: never joined by guess
        sb.Write("mods/Far View/SKSE/Plugins/FarView.ini", v2 + "x=1\r\n");
        File.AppendAllText(Ours(sb, "SKSE/Plugins/FarView.ini"), "y=1\r\n");
        a = Answer(sb.Run("hotkeys", "reapply", "--json").Text);
        Assert.Equal("false", S(a["stale"]![0]!["can_reapply"]), "not possible");
        Assert.Contains("have both changed", S(a["stale"]![0]!["why"]), "it says why");
        Assert.Contains("have changed since", Refused(sb, IniId, "F8"), "and no new key on top");
    });

    [Test]
    public static void Key_codes_in_both_systems()
    {
        Assert.Equal(65, Hotkeys.ParseKey("f7"), "F7");
        Assert.Equal(42, Hotkeys.ParseKey("Left Shift"), "left shift");
        Assert.Equal(54, Hotkeys.ParseKey("RShift"), "right shift");
        Assert.Equal(2, Hotkeys.ParseKey("1"), "a digit is the key, not a code");
        Assert.Equal(259, Hotkeys.ParseKey("mouse 4"), "mouse 4");
        foreach (var (code, vk) in new[] { (65, 118), (42, 160), (54, 161), (29, 162), (157, 163), (56, 164), (184, 165), (43, 220) })
        {
            Assert.Equal(vk, Hotkeys.ToVk(code), $"{Hotkeys.Name(code)} as a Windows code");
            Assert.Equal(code, Hotkeys.FromVk(vk), $"Windows code {vk}");
        }
        Assert.Equal("0x0A 0xff 47.0 12", string.Join(" ", HotkeyPatch.Styled("0x01", 10), HotkeyPatch.Styled("0xab", 255), HotkeyPatch.Styled("30.0", 47), HotkeyPatch.Styled("7", 12)), "the old number's style");
    }

    /// <summary>Review 22 Dec, S11: a written key another copy wins over is named in the list and by reapply, never made again on top of it.</summary>
    [Test]
    public static void A_written_key_that_loses_says_who_wins() => With(sb =>
    {
        Set(sb, IniId, "F7");
        TurnOn(sb);
        Refresh(sb);
        Assert.False(sb.Run("hotkeys", "changes").Text.Contains("DOES NOT COUNT"), "ours wins: no word of it");
        TurnOn(sb, top: false);
        Refresh(sb);
        Assert.Contains("The mod 'Far View' sits below", sb.Run("hotkeys", "changes").Text, "the list names the mod that wins");
        var (code, text) = sb.Run("hotkeys", "reapply");
        Assert.Equal("2 True", $"{code} {text.Contains("The mod 'Far View' sits below")}", "reapply too: " + text);
        TurnOn(sb);
        sb.Write("overwrite/SKSE/Plugins/FarView.ini", "[Keys]\n; DirectX scan code\niZoomKey = 0x2F\nnew = 1\n");
        Refresh(sb);
        Assert.Contains("Overwrite folder has its own copy", sb.Run("hotkeys", "changes").Text, "the Overwrite folder");
        var before = File.ReadAllText(Ours(sb, "SKSE/Plugins/FarView.ini"));
        (code, text) = sb.Run("hotkeys", "reapply", "--apply");
        Assert.Equal("2 True", $"{code} {text.Contains("Overwrite folder has its own copy")}", "said, not written: " + text);
        Assert.Equal(before, File.ReadAllText(Ours(sb, "SKSE/Plugins/FarView.ini")), "nothing written");
    });

    /// <summary>A file in use: the change is not written and not on record either.</summary>
    [Test]
    public static void A_locked_hotkey_file_leaves_no_change_behind() => With(sb =>
    {
        Set(sb, IniId, "F7");
        using (new FileStream(Ours(sb, "SKSE/Plugins/FarView.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (code, text) = sb.Run("hotkeys", "set", IniId, "--key", "F8", "--apply");
            Assert.True(code != 0, "refused: " + text);
        }
        Assert.Equal(1, Answer(sb.Run("hotkeys", "changes", "--json").Text)["changes"]!.AsArray().Count, "only the first change");
    });
}
