using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Cli;
using Concord.Core.Decide;
using Concord.Core.Settings;
using Concord.Core.SkyrimNet;

namespace Concord.Tests;

/// <summary>Lane skynkeys: the keys in SkyrimNet's files are changed from the settings page, 'settings change' and an AI app
/// too; an undo asks once more when something else wrote the file since; a file that lies in a mod is changed by a copy.
/// Every folder here is made up.</summary>
public static class SkyrimNetKeysTests
{
    private const string Cfg = "skse/plugins/skyrimnet/config/", Over = "overwrite/SKSE/Plugins/SkyrimNet/config/", InMod = "mods/Leash/SKSE/Plugins/SkyrimNet/config/";
    private const string Leash = "config:" + Cfg + "plugins/leash/settings.yaml#leash.controls.hotkey", Pull = "config:" + Cfg + "plugins/leash/settings.yaml#leash.controls.pull_hotkey";
    private const string Speech = "config:" + Cfg + "hotkey.yaml#recordSpeech", Pause = "config:" + Cfg + "chatui.yaml#pauseGame", Font = "config:" + Cfg + "chatui.yaml#fontSize";
    private const string Fake = "sk" + "-or-v1-fake0fake1fake2fake3fake4fake5fake6";

    // both kinds of line end, a tab, spaces at a line's end, a letter outside ASCII, no line end last
    private const string LeashFile = "# Leine ü: 220 is the old key\r\nleash:\r\n  controls:\n    hotkey: 220   # 220 = \\ \t \r\n    range: 4\r\n    pull_hotkey: 118\r\n\r\n  # end";
    private const string Chat = "# the chat window\r\npauseGame: false   # stop\r\nfontSize: 18\r\n";

    private static Dictionary<string, string> Mods() => new()
    {
        ["mods/SkyrimNet/SKSE/Plugins/SkyrimNet.dll"] = "\0Hotkey.yaml\0",
        ["mods/Leash/SKSE/Plugins/Leash.dll"] = "\0leash.controls.hotkey\0leash.controls.pull_hotkey\0",
        [InMod + "plugins/Leash/manifest.yaml"] = "plugin:\n  name: Leash\nschema:\n  fields:\n" +
            "    - path: leash.controls.hotkey\n      name: Leash key\n      type: hotkey\n      defaultValue: 220\n" +
            "    - path: leash.controls.pull_hotkey\n      name: Pull key\n      type: hotkey\n      defaultValue: 118\n",
    };

    private static byte[] Bytes(string text, bool bom = true) => [.. bom ? Encoding.UTF8.Preamble.ToArray() : [], .. Encoding.UTF8.GetBytes(text)];

    private static void With(Action<Sandbox> test, Action<Sandbox>? prepare = null)
    {
        var (before, held) = (Cli.Program.RunningNow, Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK"));
        Cli.Program.RunningNow = () => new HashSet<string>();
        try
        {
            using var sb = new Sandbox(Mods());
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", Path.Combine(sb.Root, "test.lock"));
            sb.Write(Over + "ChatUI.yaml", Chat);
            sb.Write(Over + "Hotkey.yaml", "# keys\nrecordSpeech: 118   # F7\ntextInput: 119\n");
            if (prepare == null) Put(sb, Over + "plugins/Leash/settings.yaml", Bytes(LeashFile));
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

    private static string At(Sandbox sb, string rel) => Path.Combine(sb.Root, rel.Replace('/', Path.DirectorySeparatorChar));
    private static string LeashAt(Sandbox sb) => At(sb, Over + "plugins/Leash/settings.yaml");

    private static void Put(Sandbox sb, string rel, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(sb, rel))!);
        File.WriteAllBytes(At(sb, rel), bytes);
    }

    private static string Ran(Sandbox sb, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.Equal(0, code, string.Join(' ', args) + ": " + text);
        return text;
    }

    private static string Fails(Sandbox sb, string part, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.True(code != 0, string.Join(' ', args) + " must fail: " + text);
        Assert.Contains(part, text, string.Join(' ', args));
        return text;
    }

    private static string S(JsonNode? n) => n?.ToString() ?? "";
    private static JsonNode Answer(string text) => JsonNode.Parse(text[text.IndexOf('{')..(text.LastIndexOf('}') + 1)])!;
    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    /// <summary>Every file under the made-up mods and Overwrite, by its bytes.</summary>
    private static Dictionary<string, string> Files(Sandbox sb) => new[] { "mods", "overwrite" }.Select(d => Path.Combine(sb.Root, d))
        .SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).ToDictionary(f => f, f => Convert.ToHexString(File.ReadAllBytes(f)));

    private static void Untouched(Sandbox sb, Dictionary<string, string> before, string what)
    {
        var now = Files(sb);
        Assert.Equal("", string.Join(", ", before.Keys.Union(now.Keys).Where(k => before.GetValueOrDefault(k) != now.GetValueOrDefault(k)).Select(Path.GetFileName)), what);
    }

    private static string Change(Sandbox sb, string id, string value)
    {
        Ran(sb, "settings", "change", id, "--value", value);
        return S(Answer(Ran(sb, "settings", "change", id, "--value", value, "--apply", "--json"))["id"]);
    }

    private static string Code(string preview) => Regex.Match(preview, @"--apply --changed ([0-9a-f]{12})\b").Groups[1].Value;

    private static JsonNode? PageChange(Sandbox sb, string id) =>
        JsonNode.Parse(File.ReadAllText(sb.State("settings-page.json")))!["changes"]!.AsArray().FirstOrDefault(c => S(c!["id"]) == id);

    // ------------------------------------------------------------------ the keys, from the settings commands
    [Test]
    public static void A_plugins_key_is_changed_by_settings_change_and_no_other_byte() => With(sb =>
    {
        foreach (var bom in new[] { true, false })
        {
            var was = Bytes(LeashFile, bom);
            Put(sb, Over + "plugins/Leash/settings.yaml", was);
            var all = Files(sb);
            var preview = Ran(sb, "settings", "change", Leash, "--value", "F6");
            Assert.Contains("Preview: nothing has changed yet.", preview, "a preview first");
            Assert.Contains("--value \"F6\" --apply", preview, "the line that writes it");
            Assert.Contains("game start", preview, "it says when the key counts");
            Untouched(sb, all, "a preview writes nothing");
            var id = S(Answer(Ran(sb, "settings", "change", Leash, "--value", "F6", "--apply", "--json"))["id"]);
            Assert.True(Same(File.ReadAllBytes(LeashAt(sb)), Bytes(LeashFile.Replace("hotkey: 220   #", "hotkey: 117   #"), bom)), "one number; mark, comments, both line ends and the end stay");
            Assert.Contains(id, Ran(sb, "settings", "changes"), "on the list");
            var row = PageChange(sb, id)!;
            Assert.True((bool)row["is_key"]! && S(row["new_value"]) == "F6", "and on the page: " + row.ToJsonString());
            var undo = Ran(sb, "settings", "undo", id);
            Assert.False(undo.Contains("LOOK FIRST"), "nobody else wrote the file: " + undo);
            Assert.Contains("next game start", Ran(sb, "settings", "undo", id, "--apply"), "it says when the old key counts");
            Assert.True(Same(File.ReadAllBytes(LeashAt(sb)), was), "byte for byte");
            Untouched(sb, all, "nothing else");
        }
    });

    [Test]
    public static void A_key_wants_a_name_never_a_number() => With(sb =>
    {
        var all = Files(sb);
        Fails(sb, "write the key's name", "settings", "change", Leash, "--value", "117");
        Fails(sb, "No key is called 'banana'", "settings", "change", Leash, "--value", "banana");
        Fails(sb, "no preview yet", "settings", "change", Leash, "--value", "F6", "--apply");
        Untouched(sb, all, "nothing written");
        Fails(sb, "write the key's name", "settings", "change", Speech, "--value", "117");
        Change(sb, Speech, "Num 8");
        Assert.True(Ran(sb, "settings", "change", Speech, "--value", "F6").Contains($"settings change \"{Speech}\" --value \"F6\" --apply"), "the line has the settings page's name for it");
        Assert.Contains("recordSpeech: 104   # F7\n", File.ReadAllText(At(sb, Over + "Hotkey.yaml")), "SkyrimNet's own keys too, by name");
    });

    [Test]
    public static void No_key_is_written_or_undone_while_the_game_runs() => With(sb =>
    {
        var id = Change(sb, Leash, "F6");
        Ran(sb, "settings", "change", Pull, "--value", "F9");
        var all = Files(sb);
        Cli.Program.RunningNow = () => new HashSet<string> { "SkyrimSE" };
        Fails(sb, "Close the game first.", "settings", "change", Pull, "--value", "F9", "--apply");
        Fails(sb, "Close the game first.", "settings", "undo", id, "--apply");
        Untouched(sb, all, "nothing written");
        Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
        Ran(sb, "settings", "undo", id, "--apply"); // MO2 may stay open for the Overwrite
    });

    // ------------------------------------------------------------------ SkyrimNet wrote the file in between
    private static void WrittenSince(Sandbox sb, string group, string setting, string wish, string file, string mine, string old, string add)
    {
        var id = Change(sb, setting, wish);
        File.AppendAllText(At(sb, file), add);
        var all = Files(sb);
        var preview = Ran(sb, group, "undo", id);
        Assert.Contains("LOOK FIRST:", preview, "the preview says it");
        Assert.Contains("has changed since", preview, "in words");
        var code = Code(preview);
        Assert.Equal(12, code.Length, "and gives the code: " + preview);
        Fails(sb, "nothing undone yet", group, "undo", id, "--apply");
        Fails(sb, "nothing undone yet", group, "undo", id, "--apply", "--changed", "0123456789ab");
        Untouched(sb, all, "no yes, no write");
        // written once more after the player looked: the old yes does not count
        File.AppendAllText(At(sb, file), "# again\n");
        all = Files(sb);
        Fails(sb, "written once more", group, "undo", id, "--apply", "--changed", code);
        Untouched(sb, all, "still no write");
        var now = File.ReadAllText(At(sb, file));
        Ran(sb, group, "undo", id, "--apply", "--changed", Code(Ran(sb, group, "undo", id)));
        Assert.Equal(now.Replace(mine, old), File.ReadAllText(At(sb, file)), "only the one value went back, what came since stays");
    }

    [Test]
    public static void An_undo_asks_again_when_the_file_was_written_since() => With(sb =>
    {
        WrittenSince(sb, "settings", Pause, "on", Over + "ChatUI.yaml", "pauseGame: true", "pauseGame: false", "opacity: 80\r\n");
        WrittenSince(sb, "settings", Leash, "F6", Over + "plugins/Leash/settings.yaml", "    hotkey: 117 ", "    hotkey: 220 ", "\n# SkyrimNet was here\n");
        WrittenSince(sb, "hotkeys", Speech, "F6", Over + "Hotkey.yaml", "recordSpeech: 117", "recordSpeech: 118", "voiceThought: 0\n");
    });

    [Test]
    public static void An_undo_leaves_a_value_SkyrimNet_changed_itself() => With(sb =>
    {
        var (a, b) = (Change(sb, Font, "22"), Change(sb, Leash, "F6"));
        File.WriteAllText(At(sb, Over + "ChatUI.yaml"), Chat.Replace("18", "30"));
        File.WriteAllText(LeashAt(sb), LeashFile.Replace("hotkey: 220", "hotkey: 65"));
        var all = Files(sb);
        foreach (var id in new[] { a, b })
        {
            var (_, text) = sb.Run("settings", "undo", id);
            Assert.True(!text.Contains("run it:"), "no line to run: " + text);
            Assert.True(sb.Run("settings", "undo", id, "--apply").Code != 0, "refused");
        }
        Untouched(sb, all, "SkyrimNet's values stay");
    });

    [Test]
    public static void Concords_own_later_changes_are_no_reason_to_ask() => With(sb =>
    {
        var (first, second) = (Change(sb, Pause, "on"), Change(sb, Font, "22"));
        foreach (var id in new[] { first, second })
        {
            Assert.False(Ran(sb, "settings", "undo", id).Contains("LOOK FIRST"), "only Concord wrote it");
            Ran(sb, "settings", "undo", id, "--apply");
        }
        Assert.Equal(Chat, File.ReadAllText(At(sb, Over + "ChatUI.yaml")), "all back");
    });

    [Test]
    public static void The_chain_of_own_writes()
    {
        Assert.True(SnSince.OnlyOurs("a", "a", []), "unchanged");
        Assert.True(SnSince.OnlyOurs("a", "c", [("b", "c"), ("a", "b")]), "two steps, any order");
        Assert.False(SnSince.OnlyOurs("a", "c", [("b", "c")]), "a gap: someone else wrote");
        Assert.False(SnSince.OnlyOurs(null, "a", [(null, "a")]), "an old change without its state");
        Assert.False(SnSince.OnlyOurs("a", "x", [("a", "b"), ("b", "a")]), "a circle ends");
        Assert.True(SnSince.IsToken("0123456789ab") && !SnSince.IsToken("0123456789AB") && !SnSince.IsToken("--apply 1234") && !SnSince.IsToken(null), "a code's shape");
    }

    // ------------------------------------------------------------------ the file lies in a mod
    [Test]
    public static void A_file_in_a_mod_is_changed_by_a_copy_and_a_later_Overwrite_copy_is_named() => With(sb =>
    {
        var all = Files(sb);
        var preview = Ran(sb, "settings", "change", Leash, "--value", "F6");
        Assert.Contains("SkyrimNet reads this file from the mod 'Leash'", preview, "which one wins");
        Untouched(sb, all, "a preview writes nothing");
        Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
        Fails(sb, "Close", "settings", "change", Leash, "--value", "F6", "--apply"); // a mod of Concord's: MO2 has to be closed
        Untouched(sb, all, "nothing written");
        Cli.Program.RunningNow = () => new HashSet<string>();
        var (key, value) = (Change(sb, Leash, "F6"), Change(sb, Pause, "on"));
        Assert.Equal(LeashFile, File.ReadAllText(At(sb, InMod + "plugins/Leash/settings.yaml")), "the mod's own file stays");
        var copy = Directory.GetFiles(Path.Combine(sb.Root, "mods", HotkeyChanges.ModName), "settings.yaml", SearchOption.AllDirectories).Single();
        Assert.Equal(LeashFile.Replace("hotkey: 220   #", "hotkey: 117   #"), File.ReadAllText(copy), "the copy has the one new number");
        Assert.False(File.Exists(LeashAt(sb)), "no file appears in Overwrite");
        var chat = Directory.GetFiles(Path.Combine(sb.Root, "mods", SettingChanges.ModName), "ChatUI.yaml", SearchOption.AllDirectories).Single();
        Assert.Equal(Chat.Replace("false", "true"), File.ReadAllText(chat), "a switch the same way");
        Assert.False(Ran(sb, "settings", "changes").Contains("DOES NOT COUNT"), "both count");

        // SkyrimNet writes its own copies into Overwrite: they win
        Put(sb, Over + "plugins/Leash/settings.yaml", Bytes(LeashFile));
        sb.Write(Over + "ChatUI.yaml", Chat);
        Read(sb);
        var list = Ran(sb, "settings", "changes");
        Assert.Equal(2, list.Split("DOES NOT COUNT").Length - 1, "said for both: " + list);
        foreach (var id in new[] { key, value }) Assert.Contains("Overwrite", S(PageChange(sb, id)?["overridden"]), "the page says it too");
        // changed again: now where it counts
        Change(sb, Leash, "F8");
        Assert.Contains("    hotkey: 119   #", File.ReadAllText(LeashAt(sb)), "the winning copy");
        Ran(sb, "settings", "undo", value, "--apply");
        Assert.Equal(Chat, File.ReadAllText(At(sb, Over + "ChatUI.yaml")), "the undo leaves SkyrimNet's own copy alone");
    }, sb =>
    {
        File.Delete(At(sb, Over + "ChatUI.yaml"));
        sb.Write("mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/ChatUI.yaml", Chat);
        Put(sb, InMod + "plugins/Leash/settings.yaml", Bytes(LeashFile));
    });

    [Test]
    public static void An_undo_in_a_mods_copy_touches_one_value_although_the_mod_was_updated() => With(sb =>
    {
        var (pause, font) = (Change(sb, Pause, "on"), Change(sb, Font, "20"));
        var (key, _) = (Change(sb, Leash, "F6"), Change(sb, Pull, "F9"));
        string Copy(string mod, string name) => File.ReadAllText(Directory.GetFiles(Path.Combine(sb.Root, "mods", mod), name, SearchOption.AllDirectories).Single());
        Assert.Contains("is off in MO2", Ran(sb, "settings", "undo", pause), "the preview says that nothing of it counts yet");
        // the mods ship new files with other values in them
        sb.Write("mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/ChatUI.yaml", Chat + "opacity: 0.5\r\n");
        Put(sb, InMod + "plugins/Leash/settings.yaml", Bytes(LeashFile.Replace("range: 4", "range: 9")));
        Read(sb);
        Ran(sb, "settings", "undo", pause, "--apply");
        Assert.Equal(Chat.Replace("18", "20"), Copy(SettingChanges.ModName, "ChatUI.yaml"), "only the switch went back");
        Ran(sb, "settings", "undo", key, "--apply");
        Assert.Equal(LeashFile.Replace("118", "120"), Copy(HotkeyChanges.ModName, "settings.yaml"), "only the key went back");
        Assert.Contains("value in that version counts", Ran(sb, "settings", "undo", font), "the last change: the new version's own value comes, and the preview says so");
        // the new versions still wait for the player's own yes
        Assert.Contains("ChatUI.yaml", Ran(sb, "settings", "reapply", "--apply").ToLowerInvariant().Replace("chatui.yaml", "ChatUI.yaml"), "still offered");
        Assert.Equal(Chat.Replace("18", "20") + "opacity: 0.5\r\n", Copy(SettingChanges.ModName, "ChatUI.yaml"), "taken over then");
        Ran(sb, "hotkeys", "reapply", "--apply");
        Assert.Equal(LeashFile.Replace("118", "120").Replace("range: 4", "range: 9"), Copy(HotkeyChanges.ModName, "settings.yaml"), "the keys too");
    }, InMods);

    [Test]
    public static void A_copy_that_lost_to_the_Overwrite_is_not_offered_the_mods_new_version() => With(sb =>
    {
        Change(sb, Pause, "on");
        sb.Write("mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/ChatUI.yaml", Chat + "opacity: 0.5\r\n");
        Read(sb);
        Assert.Contains("copy hides it", Ran(sb, "settings", "changes"), "a new version of the mod's file");
        sb.Write(Over + "ChatUI.yaml", Chat);
        Read(sb);
        var said = Ran(sb, "settings", "changes");
        Assert.True(!said.Contains("hides it") && said.Contains("does not count"), said);
        var all = Files(sb);
        sb.Run("settings", "reapply", "--apply");
        Untouched(sb, all, "nothing is made again");
    }, InMods);

    private static void InMods(Sandbox sb)
    {
        File.Delete(At(sb, Over + "ChatUI.yaml"));
        sb.Write("mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/ChatUI.yaml", Chat);
        Put(sb, InMod + "plugins/Leash/settings.yaml", Bytes(LeashFile));
    }

    // ------------------------------------------------------------------ files with passwords or API keys
    [Test]
    public static void The_keys_command_refuses_them_too_by_name_and_by_content() => With(sb =>
    {
        foreach (var name in new[] { "Providers.yaml", "Auth.yaml", "OpenRouter.yaml", "providers.yml", "Providers - Copy.yaml", "auth.json", "OpenRouter.yaml.bak" })
        {
            sb.Write(Over + name, $"a: 1\n# {Fake}\n");
            using var held = new FileStream(At(sb, Over + name), FileMode.Open, FileAccess.ReadWrite, FileShare.None); // opening it would fail in other words
            Assert.Contains("does not open it", Fails(sb, "", "keys", At(sb, Over + name)), name);
        }
        sb.Write("elsewhere/Providers.yaml", "a: 1\n");
        Assert.Contains("does not open it", Fails(sb, "", "keys", At(sb, "elsewhere/Providers.yaml")), "outside SkyrimNet's folder too");
        sb.Write(Over + "Memory.yaml", $"a: 1\n# {Fake}\nb: 2\n");
        var said = Fails(sb, "", "keys", At(sb, Over + "Memory.yaml"));
        Assert.True(said.Contains("holds a password or a key") && !said.Contains(Fake), said);
        sb.Write("elsewhere/other.yaml", $"# {Fake}\na: 1\npwd: hunter2x\n");
        Assert.False(Ran(sb, "keys", At(sb, "elsewhere/other.yaml")) is var other && (other.Contains(Fake) || other.Contains("hunter2x")), "another mod's file: the value and the comment are hidden");
        sb.Write("My SkyrimNet Edition/mods/Lamp/tokens.yaml", "a: 1\npwd: hunter2x\n");
        Assert.Contains("a = 1", Ran(sb, "keys", At(sb, "My SkyrimNet Edition/mods/Lamp/tokens.yaml")), "SkyrimNet in the mod list's folder name closes nothing");
        Assert.Contains("fontSize = 18", Ran(sb, "keys", At(sb, Over + "ChatUI.yaml")), "a plain file is read as before");
    });

    [Test]
    public static void Names_and_contents_that_close_a_file()
    {
        foreach (var name in new[] { "Providers.yml", "providers - copy.yaml", "auth.json", "auth_backup.yaml", "openrouter2.yaml", "my-api-keys.txt", "credentials.yaml", "UserCredentials.json", "oauth.json", "authentication.yaml", "auth_token.yaml", "tokens.yaml" }) Assert.True(SnFiles.IsClosed(Cfg + name), name);
        foreach (var name in new[] { "authors.yaml", "chatui.yaml", "hotkey.yaml", "memory.yaml", "tts.yaml", "token_limits.yaml", "../prompts/secrets.prompt" }) Assert.False(SnFiles.IsClosed(Cfg + name), name);
        const string plain = "0f1e2d3c4b5a69788796a5b4c3d2e1f0";
        foreach (var text in new[] { $"api_keys:\n  - {plain}\n", $"api_keys:\n  main: {plain}\n", "pwd: hunter2x\n", "pwd: 1234\n", $"apiKeys: [{plain}]\n", "auth_keys:\n  - hunter2x\n" }) Assert.True(SnFiles.SecretIn(text), text);
        foreach (var text in new[] { "max_tokens: 4096\n", "api_keys:\nnext: 1\n", "hotkey: 118\n", "api_keys: []\n" }) Assert.False(SnFiles.SecretIn(text), text);
    }

    [Test]
    public static void Closed_files_are_never_opened_by_name() => With(sb =>
    {
        // held open so that nobody else can open them: a step that tried would fail or say so
        var held = new List<FileStream>();
        try
        {
            foreach (var name in new[] { "Providers.yaml", "OpenRouter.yaml", "Auth.yaml" })
                held.Add(new FileStream(At(sb, Over + name), FileMode.Open, FileAccess.ReadWrite, FileShare.None));
            Read(sb);
            foreach (var (name, key) in new[] { ("providers", "hotkey"), ("openrouter", "enabled"), ("auth", "enabled") })
            {
                var rel = Cfg + name + ".yaml";
                Assert.True(SnFiles.IsClosed(rel) && !SnFiles.Allowed(rel), rel);
                foreach (var wish in new[] { "on", "F6" })
                    foreach (var more in new[] { Array.Empty<string>(), ["--apply"] })
                        Assert.True(sb.Run(["settings", "change", $"config:{rel}#{key}", "--value", wish, .. more]).Code != 0, $"{rel} = {wish} is refused");
                Assert.True(sb.Run("hotkeys", "set", $"config:{rel}#{key}", "--key", "F6").Code != 0, rel + " as a key");
            }
        }
        finally { held.ForEach(h => h.Dispose()); }
        foreach (var file in Directory.GetFiles(sb.Root, "*", SearchOption.AllDirectories).Where(f => !f.StartsWith(Path.Combine(sb.Root, "overwrite"), StringComparison.OrdinalIgnoreCase)))
            Assert.False(Encoding.Latin1.GetString(File.ReadAllBytes(file)).Contains(Fake), Path.GetFileName(file) + " holds the made-up key");
    }, sb =>
    {
        foreach (var name in new[] { "Providers.yaml", "OpenRouter.yaml", "Auth.yaml" }) sb.Write(Over + name, $"enabled: true\nhotkey: 118\napi_key: {Fake}\n");
        Put(sb, Over + "plugins/Leash/settings.yaml", Bytes(LeashFile));
    });

    [Test]
    public static void A_file_that_holds_a_key_is_refused_by_its_content() => With(sb =>
    {
        // in the Overwrite, and in a mod: no copy of it is made anywhere
        foreach (var place in new[] { Over, InMod })
        {
            if (place == InMod) File.Delete(LeashAt(sb));
            Put(sb, place + "plugins/Leash/settings.yaml", Bytes(LeashFile + $"\n# {Fake}\n"));
            Read(sb);
            var all = Files(sb);
            var said = Fails(sb, "", "settings", "change", Leash, "--value", "F6") + Fails(sb, "", "settings", "change", Leash, "--value", "F6", "--apply") +
                       Fails(sb, "", "hotkeys", "set", Leash, "--key", "F6");
            Assert.Contains("holds a password or a key", said, place);
            Assert.False(said.Contains(Fake), "not printed");
            Untouched(sb, all, "nothing written");
        }
    });

    [Test]
    public static void A_password_that_came_later_stops_the_undo_too() => With(sb =>
    {
        var id = Change(sb, Leash, "F6");
        File.AppendAllText(LeashAt(sb), $"\napi_key: {Fake}\n");
        var all = Files(sb);
        var (_, text) = sb.Run("settings", "undo", id);
        Assert.True(!text.Contains("run it:") && !text.Contains(Fake), text);
        Assert.False(Fails(sb, "", "settings", "undo", id, "--apply", "--changed", "0123456789ab").Contains(Fake), "not printed");
        Untouched(sb, all, "nothing written");
    });

    // ------------------------------------------------------------------ an AI app
    [Test]
    public static void MCP_changes_a_key_asks_first_and_passes_the_second_yes() => With(sb =>
    {
        foreach (var (tool, prefix) in new[] { ("concord_decisions", "settings "), ("concord_settings", "") })
        {
            McpServer.Call Call(string action, bool apply, string? name = null, string? value = null, string? changed = null)
            {
                var a = new JsonObject { ["action"] = prefix + action, ["workspace"] = sb.Ws };
                if (name != null) a["name"] = name;
                if (value != null) a["value"] = value;
                if (changed != null) a["changed"] = changed;
                if (apply) a["apply"] = true;
                var (call, problem) = McpServer.Prepare(tool, a);
                Assert.True(call != null, $"{tool} {action}: {problem}");
                return call!;
            }
            string[] Cmd(McpServer.Call c) => c.Cmd!.Take(Array.IndexOf(c.Cmd!, "--workspace")).Concat(c.Cmd!.Skip(Array.IndexOf(c.Cmd!, "--workspace") + 2)).ToArray();
            var was = File.ReadAllBytes(LeashAt(sb));
            var preview = Call("change", false, Leash, "F6");
            Assert.Null(preview.Outside, "a preview asks nothing");
            Ran(sb, Cmd(preview));
            var write = Call("change", true, Leash, "F6");
            Assert.True(!string.IsNullOrEmpty(write.Outside), "a write asks the player first");
            Ran(sb, Cmd(write));
            var id = Regex.Match(Ran(sb, Cmd(Call("changes", false))), @"(?m)^\s+(\d{8}-\d{6}-[0-9a-f]{4}) .*\(a key\)\s+in place").Groups[1].Value;
            Assert.True(id.Length > 0, "the list names the key");
            File.AppendAllText(LeashAt(sb), "\n# SkyrimNet\n");
            var code = Code(Ran(sb, Cmd(Call("undo", false, id))));
            Fails(sb, "nothing undone yet", Cmd(Call("undo", true, id)));
            var undo = Call("undo", true, id, changed: code);
            Assert.Contains("since", undo.Outside ?? "", "the question names the other writer");
            Ran(sb, Cmd(undo));
            Assert.Equal(Encoding.UTF8.GetString(was) + "\n# SkyrimNet\n", Encoding.UTF8.GetString(File.ReadAllBytes(LeashAt(sb))), "only the key went back");
            var (none, why) = McpServer.Prepare(tool, new JsonObject { ["action"] = prefix + "undo", ["workspace"] = sb.Ws, ["name"] = id, ["changed"] = "x --apply", ["apply"] = true });
            Assert.True(none == null && why != null, "only a code goes through");
            Put(sb, Over + "plugins/Leash/settings.yaml", was);
        }
    });
}
