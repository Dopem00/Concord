using System.Text;
using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Decide;
using Concord.Core.SkyrimNet;

namespace Concord.Tests;

/// <summary>Lane sn022: Concord changes SkyrimNet's setting files where they lie, in MO2's Overwrite. Only what SnFiles
/// lists, one value and no other byte, with a copy and an exact undo, only while the game is closed. Nothing of a file that
/// holds a password or a key gets out: the keys here are made up, and every answer, log, state file and backup is searched
/// for them.</summary>
public static class SkyrimNetFilesTests
{
    private const string Cfg = "skse/plugins/skyrimnet/config/", Folder = "overwrite/SKSE/Plugins/SkyrimNet/config/";
    private const string Pause = "config:" + Cfg + "chatui.yaml#pauseGame", Font = "config:" + Cfg + "chatui.yaml#fontSize", Scale = "config:" + Cfg + "dashboard.yaml#ui_scale";
    private const string Plain = "config:" + Cfg + "plugins/plain/settings.yaml#", Keyed = "config:" + Cfg + "plugins/keyed/settings.yaml#";
    private const string Speech = "skyrimnet:" + Cfg + "hotkey.yaml#recordSpeech";

    // made up; each in another shape and place
    private static readonly string[] Fakes =
        ["sk" + "-or-v1-fake0fake1fake2fake3fake4fake5fake6", "hunter2-fake-pass", "FakeInAComment0123456789ABCDEFabcdef99", "fakeplugin-Q7x", "fakeprovider-Z9y"];

    private const string Chat = "# the chat window\r\npauseGame: false   # stop the game while it is open\r\nfontSize: 18\r\n\r\nopacity: 80\r\nshowHistory: true\r\ndefaultTransform: false\r\nmyOwnNumber: 5\r\n";
    private const string PlainValues = "# written by SkyrimNet\ngeneral:\n  enabled: true\n  chance: 25\n  mode: calm\n  greeting: hello there\n";

    private static string Schema(string name) =>
        $"plugin:\n  name: {name}\nschema:\n  fields:\n" +
        "    - path: general.enabled\n      name: Enabled\n      type: boolean\n      defaultValue: true\n" +
        "    - path: general.chance\n      name: Chance\n      type: integer\n      defaultValue: 25\n      min: 0\n      max: 100\n" +
        "    - path: general.mode\n      name: Mode\n      type: select\n      defaultValue: calm\n      options:\n        - calm\n        - loud\n" +
        "    - path: general.greeting\n      name: Greeting\n      type: string\n      defaultValue: hi\n" +
        "    - path: general.note\n      name: Note\n      type: string\n      defaultValue: none\n";

    private static Dictionary<string, string> Mods() => new()
    {
        ["mods/SkyrimNet/SKSE/Plugins/SkyrimNet.dll"] = "\0Hotkey.yaml\0",
        ["mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/Diary.yaml"] = "enabled: true\nmax_recent_events: 10\n",
        ["mods/Plain/SKSE/Plugins/SkyrimNet/config/plugins/Plain/manifest.yaml"] = Schema("Plain"),
        ["mods/Keyed/SKSE/Plugins/SkyrimNet/config/plugins/Keyed/manifest.yaml"] = Schema("Keyed"),
    };

    private static void With(Action<Sandbox> test, Action<Sandbox>? prepare = null)
    {
        var (before, held) = (Cli.Program.RunningNow, Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK"));
        Cli.Program.RunningNow = () => new HashSet<string>();
        try
        {
            using var sb = new Sandbox(Mods());
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", Path.Combine(sb.Root, "test.lock"));
            sb.Write(Folder + "ChatUI.yaml", Chat);
            sb.Write(Folder + "Dashboard.yaml", "ui_scale: 1.0\nui_prepaint: true\n");
            sb.Write(Folder + "Hotkey.yaml", "# SkyrimNet keys\nrecordSpeech: 118   # F7\ntextInput: 119\n");
            sb.Write(Folder + "XTTS.yaml", "enabled: true\nspeed: 1.0\n");
            sb.Write(Folder + "plugins/Plain/settings.yaml", PlainValues);
            sb.Write("overwrite/SKSE/Plugins/Other.ini", "[Main]\nbOther=1\n");
            prepare?.Invoke(sb);
            Read(sb);
            test(sb);
        }
        finally
        {
            Cli.Program.RunningNow = before;
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", held);
        }
    }

    private static void Read(Sandbox sb)
    {
        foreach (var step in new[] { new[] { "inventory" }, ["extract"], ["sheet"], ["hotkeys"], ["settings", "page"] }) Ran(sb, step);
    }

    private static string Ran(Sandbox sb, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.Equal(0, code, string.Join(' ', args) + ": " + text);
        return text;
    }

    private static void Fails(Sandbox sb, string part, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.True(code != 0, string.Join(' ', args) + " must fail: " + text);
        Assert.Contains(part, text, string.Join(' ', args));
    }

    private static string S(JsonNode? n) => n?.ToString() ?? "";
    private static JsonNode Answer(string text) => JsonNode.Parse(text[text.IndexOf('{')..(text.LastIndexOf('}') + 1)])!;
    private static string At(Sandbox sb, string rel) => Path.Combine(sb.Root, (Folder + rel).Replace('/', Path.DirectorySeparatorChar));
    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    private static JsonNode Preview(Sandbox sb, string id, string value) => Answer(Ran(sb, "settings", "change", id, "--value", value, "--json"))["preview"]!;

    private static string Refused(Sandbox sb, string id, string value)
    {
        var why = S(Preview(sb, id, value)["refusal"]);
        Assert.True(why.Length > 0, $"{id} = {value} is refused");
        Assert.True(sb.Run("settings", "change", id, "--value", value, "--apply").Code != 0, "and not written");
        return why;
    }

    private static JsonNode Change(Sandbox sb, string id, string value)
    {
        Assert.Equal("", S(Preview(sb, id, value)["refusal"]), id);
        return Answer(Ran(sb, "settings", "change", id, "--value", value, "--apply", "--json"));
    }

    private static Dictionary<string, string> Files(Sandbox sb, string folder) => Directory.GetFiles(Path.Combine(sb.Root, folder), "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(sb.Root, f), f => HotkeyChanges.Sha(File.ReadAllBytes(f)));

    private static List<string> Differ(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).Select(k => Path.GetFileName(k)!).ToList();

    /// <summary>What the page says of a setting: its mark, route, reason and value.</summary>
    private static (string Mark, string Route, string Why, string? Value)? Row(Sandbox sb, string id)
    {
        var p = JsonNode.Parse(File.ReadAllText(sb.State("settings-page.json")))!;
        var r = p["rows"]!.AsArray().FirstOrDefault(x => S(x![0]).Equals(id, StringComparison.OrdinalIgnoreCase));
        if (r == null) return null;
        var at = p["places"]![(int)r[5]!]!;
        return (S(at["mark"]), S(at["route"]), S(at["why"]), (string?)r[8]);
    }

    // ------------------------------------------------------------------ one value, a copy, an exact undo
    private static void ThereAndBack(Sandbox sb, string id, string wish, string file, string old, string now)
    {
        var row = Row(sb, id);
        Assert.Equal("here", row?.Mark, id + ": " + row?.Why);
        Assert.Equal("skyrimnet", row?.Route, id);
        var (over, mods) = (Files(sb, "overwrite"), Files(sb, "mods"));
        var before = File.ReadAllBytes(At(sb, file));
        Preview(sb, id, wish);
        Assert.Equal(0, Differ(over, Files(sb, "overwrite")).Count, "a preview writes nothing");
        var a = Change(sb, id, wish);
        var text = Encoding.UTF8.GetString(before);
        Assert.Equal(1, text.Split(old).Length - 1, "the test's own text is there once: " + old);
        Assert.Equal(text.Replace(old, now), Encoding.UTF8.GetString(File.ReadAllBytes(At(sb, file))), "one value changed; comments, order and line ends stay");
        Assert.Equal(Path.GetFileName(file), string.Join(",", Differ(over, Files(sb, "overwrite"))), "nothing else in Overwrite changed");
        Assert.Equal(0, Differ(mods, Files(sb, "mods")).Count, "and nothing in the mods");
        Assert.True(Same(File.ReadAllBytes(S(a["change"]!["backup"])), before), "the copy is the file from before");
        Assert.Contains("the game closed", Ran(sb, "settings", "undo", S(a["id"])), "the undo's preview");
        Ran(sb, "settings", "undo", S(a["id"]), "--apply");
        Assert.True(Same(File.ReadAllBytes(At(sb, file)), before), "undo: byte for byte");
        Assert.Equal(0, Differ(over, Files(sb, "overwrite")).Count, "all of Overwrite is as it was");
    }

    private static void AllKinds(Sandbox sb)
    {
        ThereAndBack(sb, Pause, "on", "ChatUI.yaml", "pauseGame: false", "pauseGame: true");
        ThereAndBack(sb, Font, "22", "ChatUI.yaml", "fontSize: 18", "fontSize: 22");
        ThereAndBack(sb, Scale, "1.25", "Dashboard.yaml", "ui_scale: 1.0", "ui_scale: 1.25");
        ThereAndBack(sb, Plain + "general.enabled", "off", "plugins/Plain/settings.yaml", "enabled: true", "enabled: false");
        ThereAndBack(sb, Plain + "general.chance", "40", "plugins/Plain/settings.yaml", "chance: 25", "chance: 40");
        ThereAndBack(sb, Plain + "general.mode", "loud", "plugins/Plain/settings.yaml", "mode: calm", "mode: loud");
    }

    [Test]
    public static void A_setting_in_Overwrite_is_changed_there_and_comes_back_byte_for_byte_with_MO2_closed() => With(AllKinds);

    [Test]
    public static void And_with_MO2_open() => With(sb =>
    {
        Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
        AllKinds(sb);
    });

    [Test]
    public static void Undo_of_the_first_of_two_changes_takes_back_only_its_value() => With(sb =>
    {
        var first = S(Change(sb, Pause, "on")["id"]);
        Change(sb, Font, "22");
        Ran(sb, "settings", "undo", first, "--apply");
        Assert.Equal(Chat.Replace("fontSize: 18", "fontSize: 22"), File.ReadAllText(At(sb, "ChatUI.yaml")), "the second change stays");
    });

    // ------------------------------------------------------------------ when it refuses
    [Test]
    public static void Nothing_is_written_while_the_game_runs() => With(sb =>
    {
        Preview(sb, Pause, "on");
        var before = Files(sb, "overwrite");
        Cli.Program.RunningNow = () => new HashSet<string> { "SkyrimSE", "ModOrganizer" };
        Fails(sb, "SkyrimSE is running. Close the game first.", "settings", "change", Pause, "--value", "on", "--apply");
        Assert.Equal(0, Differ(before, Files(sb, "overwrite")).Count, "nothing written");
        Cli.Program.RunningNow = () => new HashSet<string>();
        var id = S(Change(sb, Pause, "on")["id"]);
        var changed = Files(sb, "overwrite");
        Cli.Program.RunningNow = () => new HashSet<string> { "SkyrimSE" };
        Fails(sb, "Close the game first.", "settings", "undo", id, "--apply");
        Assert.Equal(0, Differ(changed, Files(sb, "overwrite")).Count, "nothing undone");
    });

    [Test]
    public static void Nothing_is_written_when_the_file_changed_since_the_preview() => With(sb =>
    {
        Fails(sb, "no preview yet", "settings", "change", Pause, "--value", "on", "--apply");
        Preview(sb, Pause, "on");
        // another setting of the file: the value itself is the same
        var mine = Chat.Replace("opacity: 80", "opacity: 81");
        File.WriteAllText(At(sb, "ChatUI.yaml"), mine);
        Fails(sb, "changed since the preview", "settings", "change", Pause, "--value", "on", "--apply");
        Assert.Equal(mine, File.ReadAllText(At(sb, "ChatUI.yaml")), "untouched");
    });

    [Test]
    public static void Only_the_settings_on_the_list_and_only_values_of_their_kind() => With(sb =>
    {
        foreach (var id in new[] { "config:" + Cfg + "chatui.yaml#myOwnNumber", "config:" + Cfg + "xtts.yaml#speed", Plain + "general.greeting" })
        {
            Assert.Equal("none", Row(sb, id)?.Route, id);
            Assert.Contains("only the switches, numbers and choices", Refused(sb, id, "1"), id);
        }
        Assert.Contains("in the mod 'SkyrimNet'", Refused(sb, "config:" + Cfg + "diary.yaml#enabled", "off"), "a file that lies in a mod");
        Assert.Contains("on or off", Refused(sb, Pause, "maybe"), "a switch");
        Assert.Contains("whole number", Refused(sb, Font, "1.5"), "a whole number");
        Assert.Contains("ends at 100", Refused(sb, Plain + "general.chance", "101"), "the plugin's own limit");
        Assert.Contains("calm / loud", Refused(sb, Plain + "general.mode", "wild"), "a choice");
        Assert.Contains("a number", Refused(sb, Scale, "1\nui_prepaint: false"), "no second line");
        Assert.Equal(Chat, File.ReadAllText(At(sb, "ChatUI.yaml")), "nothing written");
    });

    // ------------------------------------------------------------------ passwords and keys
    private static void Secrets(Sandbox sb)
    {
        sb.Write(Folder + "Auth.yaml", $"enabled: true\npassword: {Fakes[1]}\n");
        sb.Write(Folder + "Providers.yaml", $"providers:\n  - name: one\n    api_key: {Fakes[0]}\n    note: {Fakes[4]}\n");
        sb.Write(Folder + "OpenRouter.yaml", $"enabled: true\napi_keys:\n  - {Fakes[0]}\n");
        sb.Write(Folder + "Dashboard.yaml", $"ui_scale: 1.0   # old one: {Fakes[2]}\nui_prepaint: true\n");
        sb.Write(Folder + "plugins/Keyed/settings.yaml", $"general:\n  enabled: true\n  chance: 25\n  mode: calm\n  greeting: hello\n  note: 'my token: {Fakes[3]}'\napi_key: {Fakes[3]}\n");
    }

    /// <summary>Every file Concord wrote (the workspace, the mods, the game's folders), and the text given.</summary>
    private static void NoLeak(Sandbox sb, string said, params string[] more)
    {
        var over = Path.Combine(sb.Root, "overwrite");
        var fakes = Fakes.Concat(more).ToList();
        foreach (var f in fakes) Assert.False(said.Contains(f, StringComparison.OrdinalIgnoreCase), $"an answer holds {f}: " + Around(said, f));
        var n = 0;
        foreach (var file in Directory.GetFiles(sb.Root, "*", SearchOption.AllDirectories).Where(f => !f.StartsWith(over, StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = File.ReadAllBytes(file);
            n++;
            foreach (var text in new[] { Encoding.UTF8.GetString(bytes), Encoding.Unicode.GetString(bytes) })
                foreach (var f in fakes) Assert.False(text.Contains(f, StringComparison.OrdinalIgnoreCase), $"{Path.GetRelativePath(sb.Root, file)} holds {f}: " + Around(text, f));
        }
        Assert.True(n > 20, $"the search saw Concord's files ({n})");
    }

    private static string Around(string text, string part)
    {
        var at = text.IndexOf(part, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? "" : text[Math.Max(0, at - 80)..at];
    }

    [Test]
    public static void No_password_or_key_gets_out_of_SkyrimNets_files() => With(sb =>
    {
        var said = new StringBuilder();
        void Say(params string[] args) => said.AppendLine(sb.Run(args).Text);
        var before = Files(sb, "overwrite");
        foreach (var step in new[] { new[] { "inventory" }, ["extract"], ["sheet"], ["hotkeys"], ["settings", "page"], ["settings", "page", "--json"], ["settings", "export"] }) Say(step);
        // a file that holds one: no value of it is shown, and no change
        foreach (var id in new[] { Scale, Keyed + "general.enabled", Keyed + "general.chance", Keyed + "general.note" })
        {
            Assert.Null(Row(sb, id)?.Value, "no value of " + id);
            Assert.Equal("none", Row(sb, id)?.Route, id);
            Assert.Contains("holds a password or a key", Refused(sb, id, "2"), id);
            Say("settings", "change", id, "--value", "2");
            Say("settings", "change", id, "--value", "2", "--apply");
        }
        // the files that are there for keys: not one setting of them
        foreach (var closed in new[] { "auth.yaml", "providers.yaml", "openrouter.yaml" })
            Assert.False(File.ReadAllText(sb.State("settings-page.json")).Contains(closed + "#", StringComparison.OrdinalIgnoreCase), closed + " gives no setting");
        foreach (var name in new[] { "password", "api_key", "enabled", "ui_scale", "note", "greeting" })
        {
            Say("settings", "find", name);
            Say("settings", "set", name, "2");
            Say("settings", "set", name, "2", "--file", "SKSE/Plugins/SkyrimNet/config/Auth.yaml");
            Say("settings", "set", name, "2", "--file", "SKSE/Plugins/SkyrimNet/config/Dashboard.yaml");
            Say("settings", "set", name, "2", "--file", "SKSE/Plugins/SkyrimNet/config/plugins/Keyed/settings.yaml");
        }
        // a change in a clean file beside them, and its undo
        var change = Change(sb, Pause, "on");
        said.AppendLine(change.ToJsonString());
        Say("settings", "changes");
        Say("settings", "undo", S(change["id"]), "--apply");
        Say("hotkeys", "set", Speech, "--key", "F6");
        Say("hotkeys", "set", Speech, "--key", "F6", "--apply");
        Say("hotkeys", "changes");
        Say("ledger");
        NoLeak(sb, said.ToString());
        Assert.Equal("Hotkey.yaml", string.Join(",", Differ(before, Files(sb, "overwrite"))), "only the file whose key was changed differs");
    }, Secrets);

    [Test]
    public static void A_typed_password_or_key_is_not_taken_shown_or_kept() => With(sb =>
    {
        const string typed = "sk" + "-ant-typed0typed1typed2typed3typed4";
        var said = new StringBuilder();
        foreach (var id in new[] { Pause, Plain + "general.greeting", "config:skse/plugins/configmod.ini#General.fChance" })
            foreach (var args in new[] { new[] { "--json" }, [], ["--apply"], ["--apply", "--json"] })
            {
                var text = sb.Run(["settings", "change", id, "--value", typed, .. args]).Text;
                Assert.Contains("looks like a password or a key", text, id);
                said.AppendLine(text);
            }
        said.AppendLine(sb.Run("settings", "set", "fChance", typed).Text);
        NoLeak(sb, said.ToString(), typed);
    });

    [Test]
    public static void A_key_that_came_into_the_file_later_is_not_copied_by_apply_or_undo() => With(sb =>
    {
        Preview(sb, Pause, "on");
        File.WriteAllText(At(sb, "ChatUI.yaml"), Chat + $"api_key: {Fakes[0]}\r\n");
        Assert.True(sb.Run("settings", "change", Pause, "--value", "on", "--apply").Code != 0, "no write");
        File.WriteAllText(At(sb, "ChatUI.yaml"), Chat);
        var id = S(Change(sb, Pause, "on")["id"]);
        File.AppendAllText(At(sb, "ChatUI.yaml"), $"api_key: {Fakes[0]}\r\n");
        var with = File.ReadAllBytes(At(sb, "ChatUI.yaml"));
        var said = sb.Run("settings", "undo", id, "--apply");
        Assert.True(said.Code != 0, "no undo: " + said.Text);
        Assert.Contains("SkyrimNet's dashboard", said.Text, "it says where to do it");
        Assert.True(Same(File.ReadAllBytes(At(sb, "ChatUI.yaml")), with), "the file is untouched");
        NoLeak(sb, said.Text);
    });

    [Test]
    public static void What_counts_as_a_password_or_a_key()
    {
        foreach (var yes in new[]
                 {
                     "api_key: abc", "apiKey: 'abc'", "x:\n  password: \"hunter2\"", "password: 12345678", "# token: abc", "secret: |\n  abc\n", "api_keys2_key: abcdefgh1",
                     "url: https://me:pw@host/", "h: Bearer abcdefgh123", "note: sk" + "-1234567890abcdef1234", "v: 0123456789abcdef0123456789abcdef", "api_key:\n  - abc\n", "{ \"access_token\": \"abc\" }",
                 })
            Assert.True(SnFiles.SecretIn(yes), "holds one: " + yes);
        foreach (var no in new[]
                 {
                     Chat, PlainValues, "api_key:\n", "api_key: \"\"\nmodel: gpt\n", "maxTokens: 4096\nmax_tokens: 200\n", "captureKey: 47\n", "voice: en_us_female_calm\n", "use_token: false\n",
                     "url: http://127.0.0.1:8020/tts\n", "password: null\n",
                 })
            Assert.False(SnFiles.SecretIn(no), "holds none: " + no);
    }

    // ------------------------------------------------------------------ keys
    [Test]
    public static void A_key_of_SkyrimNet_is_changed_in_Overwrite_and_comes_back() => With(sb =>
    {
        foreach (var open in new[] { false, true })
        {
            Cli.Program.RunningNow = () => open ? new HashSet<string> { "ModOrganizer" } : [];
            var over = Files(sb, "overwrite");
            var before = File.ReadAllBytes(At(sb, "Hotkey.yaml"));
            var p = Answer(Ran(sb, "hotkeys", "set", Speech, "--key", "F6", "--json"))["preview"]!;
            Assert.Equal("", S(p["refusal"]), "no refusal");
            Assert.Equal(0, Differ(over, Files(sb, "overwrite")).Count, "a preview writes nothing");
            var lines = Ran(sb, "hotkeys", "set", Speech, "--key", "F6");
            Assert.True(lines.Contains("MO2's Overwrite folder") && lines.Contains("(the game closed)"), lines);
            Cli.Program.RunningNow = () => new HashSet<string> { "SkyrimSE" };
            Fails(sb, "Close the game first.", "hotkeys", "set", Speech, "--key", "F6", "--apply");
            Cli.Program.RunningNow = () => open ? new HashSet<string> { "ModOrganizer" } : [];
            var id = S(Answer(Ran(sb, "hotkeys", "set", Speech, "--key", "F6", "--apply", "--json"))["id"]);
            Assert.Equal("# SkyrimNet keys\nrecordSpeech: 117   # F7\ntextInput: 119\n", File.ReadAllText(At(sb, "Hotkey.yaml")), "one number changed");
            Assert.Equal("Hotkey.yaml", string.Join(",", Differ(over, Files(sb, "overwrite"))), "nothing else");
            Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", HotkeyChanges.ModName)), "no mod is made for it");
            Assert.Contains(id, Ran(sb, "hotkeys", "changes"), "it is on the list of changes");
            Ran(sb, "hotkeys", "undo", id, "--apply");
            Assert.True(Same(File.ReadAllBytes(At(sb, "Hotkey.yaml")), before), "undo: byte for byte");
        }
    });

    [Test]
    public static void A_key_stays_when_the_file_changed_or_holds_a_password() => With(sb =>
    {
        Ran(sb, "hotkeys", "set", Speech, "--key", "F6");
        File.AppendAllText(At(sb, "Hotkey.yaml"), "voiceThought: 0\n");
        var now = File.ReadAllBytes(At(sb, "Hotkey.yaml"));
        Fails(sb, "changed since the preview", "hotkeys", "set", Speech, "--key", "F6", "--apply");
        Assert.True(Same(File.ReadAllBytes(At(sb, "Hotkey.yaml")), now), "untouched");
        File.AppendAllText(At(sb, "Hotkey.yaml"), $"# password: {Fakes[1]}\n");
        var said = sb.Run("hotkeys", "set", Speech, "--key", "F6").Text + sb.Run("hotkeys", "set", Speech, "--key", "F6", "--apply").Text;
        Assert.Contains("holds a password or a key", said, "refused");
        Assert.True(File.ReadAllText(At(sb, "Hotkey.yaml")).Contains("recordSpeech: 118"), "not written");
        NoLeak(sb, said);
    });

    // ------------------------------------------------------------------ MCP
    [Test]
    public static void MCP_offers_the_same_change_asks_first_and_never_prints_a_key() => With(sb =>
    {
        JsonObject Args(string action, string? name, string? value, bool apply)
        {
            var a = new JsonObject { ["action"] = action, ["workspace"] = sb.Ws };
            if (name != null) a["name"] = name;
            if (value != null) a["value"] = value;
            if (apply) a["apply"] = true;
            return a;
        }
        // the group's action is "settings change"; the old tool's is "change"
        foreach (var (tool, prefix) in new[] { ("concord_decisions", "settings "), ("concord_settings", "") })
        {
            McpServer.Call Call(string action, string? name, string? value, bool apply)
            {
                var (call, problem) = McpServer.Prepare(tool, Args(prefix + action, name, value, apply));
                Assert.True(call != null, $"{tool} {action}: {problem}");
                return call!;
            }
            string Do(McpServer.Call c) => Ran(sb, c.Cmd!.Take(Array.IndexOf(c.Cmd!, "--workspace")).Concat(c.Cmd!.Skip(Array.IndexOf(c.Cmd!, "--workspace") + 2)).ToArray());
            var preview = Call("change", Pause, "on", false);
            Assert.Null(preview.Outside, "a preview asks nothing");
            Assert.Contains("nothing has changed yet", Do(preview), "the preview");
            var write = Call("change", Pause, "on", true);
            Assert.Contains("pauseGame", write.Outside ?? "", "a write asks the user first");
            Do(write);
            Assert.True(File.ReadAllText(At(sb, "ChatUI.yaml")).Contains("pauseGame: true"), "written");
            var list = Do(Call("changes", null, null, false));
            var id = System.Text.RegularExpressions.Regex.Match(list, @"\b\d{8}[-_]\d{6}[\w\-]*").Value;
            Assert.True(id.Length > 0, "the list names the change: " + list);
            var undo = Call("undo", id, null, true);
            Assert.Contains(id, undo.Outside ?? "", "so does an undo");
            Do(undo);
            Assert.Equal(Chat, File.ReadAllText(At(sb, "ChatUI.yaml")), "and back");
            foreach (var action in new[] { "change", "set" })
            {
                var (call, problem) = McpServer.Prepare(tool, Args(prefix + action, Pause, Fakes[0], true));
                Assert.True(call == null, "no call, so no question and no log line");
                Assert.True(problem!.Contains("looks like a password or a key") && !problem.Contains(Fakes[0]), problem);
            }
        }
        NoLeak(sb, "");
    });
}
