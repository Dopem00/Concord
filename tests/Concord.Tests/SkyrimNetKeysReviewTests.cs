using System.Diagnostics;
using System.Text;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Settings;
using Concord.Core.SkyrimNet;

namespace Concord.Tests;

/// <summary>What the strict reader of the SkyrimNet keys found. Every file here is made up.</summary>
public static class SkyrimNetKeysReviewTests
{
    private const string Cfg = "skse/plugins/skyrimnet/config/", Over = "overwrite/SKSE/Plugins/SkyrimNet/config/";
    private const string Text = "config:" + Cfg + "hotkey.yaml#textInput", Speech = "config:" + Cfg + "hotkey.yaml#recordSpeech", Font = "config:" + Cfg + "chatui.yaml#fontSize";
    private const string Marked = "marker: opened\n";   // no shape of a key: only the name can close the file

    private static string At(Sandbox sb, string rel) => Path.Combine(sb.Root, rel.Replace('/', Path.DirectorySeparatorChar));

    private static void With(Action<Sandbox> test, bool read = true)
    {
        var (before, held) = (Cli.Program.RunningNow, Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK"));
        Cli.Program.RunningNow = () => new HashSet<string>();
        try
        {
            using var sb = new Sandbox(new Dictionary<string, string> { ["mods/SkyrimNet/SKSE/Plugins/SkyrimNet.dll"] = "\0Hotkey.yaml\0" });
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", Path.Combine(sb.Root, "test.lock"));
            sb.Write(Over + "ChatUI.yaml", "pauseGame: false   # stop\r\nfontSize: 18\r\n");
            sb.Write(Over + "Hotkey.yaml", "# keys\nrecordSpeech: 118   # F7\ntextInput: 119\n");
            sb.Write(Over + "Providers.yaml", Marked);
            if (read) ReadAll(sb);
            test(sb);
        }
        finally
        {
            Cli.Program.RunningNow = before;
            Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", held);
        }
    }

    private static void ReadAll(Sandbox sb)
    {
        foreach (var step in new[] { new[] { "inventory" }, ["extract"], ["sheet"], ["hotkeys"], ["settings", "page"] }) Ran(sb, step);
    }

    private static string Ran(Sandbox sb, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.Equal(0, code, string.Join(' ', args) + ": " + text);
        return text;
    }

    private static string Changed(Sandbox sb, string id, string to)
    {
        Ran(sb, "settings", "change", id, "--value", to);
        var line = Ran(sb, "settings", "change", id, "--value", to, "--apply").Split('\n').First(l => l.Contains("undo: concord", StringComparison.Ordinal));
        return line[(line.IndexOf(" undo ", StringComparison.Ordinal) + 6)..].Split(' ')[0];
    }

    /// <summary>/H = a second name of the same file, /J = a folder link; neither needs rights.</summary>
    private static void Link(string kind, string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink {kind} \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode, "mklink " + kind);
    }

    /// <summary>Held so that nobody can read it: whoever opens it gets an error, whoever asks for its name does not.</summary>
    private static FileStream Held(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Test]
    public static void A_closed_file_is_known_under_every_name() => With(sb =>
    {
        var closed = At(sb, Over + "Providers.yaml");
        var second = At(sb, "mods/Leash/SKSE/Plugins/Leash/look.yaml");
        Link("/H", second, closed);
        Assert.Equal(SnFiles.Closed, SnFiles.PathProblem(second), "a second name of the file");
        File.WriteAllText(At(sb, Over + "my-api-keys.yaml"), Marked);
        var box = At(sb, "mods/Other/box");
        Link("/J", box, At(sb, "overwrite/SKSE/Plugins/SkyrimNet/config"));
        try { Assert.Equal(SnFiles.Closed, SnFiles.PathProblem(Path.Combine(box, "my-api-keys.yaml")), "through a folder link"); }
        finally { Directory.Delete(box); }
        foreach (var spelled in new[] { closed + "::$DATA", closed + ".", closed + " ", @"\\?\" + closed, closed.Replace("Providers", "PROVIDERS"), At(sb, Over) + @"x\..\Providers.yaml", closed.Replace('\\', '/') })
            Assert.Equal(SnFiles.Closed, SnFiles.PathProblem(spelled), spelled);
        Assert.True(SnFiles.PathProblem(At(sb, Over + "Hotkey.yaml")) == null, "an open file stays open");
        Assert.True(SnFiles.PathProblem(At(sb, Over + "not-there.yaml")) == null, "a file that is not there");
    }, read: false);

    [Test]
    public static void A_copy_of_a_closed_file_is_closed_in_any_folder()
    {
        foreach (var rel in new[] { "skse/plugins/skyrimnet - backup/config/providers.yaml", "backup/skse/plugins/skyrimnet/config/my-api-keys.yaml", "docs/Providers - Copy.yaml", "docs/openrouter.yaml.bak",
            "docs/OpenRouter (2).yml", "docs/auth_old.yaml", "skse/plugins/x/../skyrimnet/config/providers.yaml", "skse//plugins/./skyrimnet/config/auth.yaml", "skse/plugins/skyrimnet/config/auth.yaml.", "skse/plugins/skyrimnet/config/auth.yaml::$DATA" })
            Assert.True(SnFiles.IsClosed(rel), rel);
        foreach (var rel in new[] { "skse/plugins/authoria.yaml", "skse/plugins/authorsettings.yaml", "skse/plugins/tokens.ini", "skse/plugins/skyrimnet/config/hotkey.yaml", "skse/plugins/somemod/provider.json" })
            Assert.True(!SnFiles.IsClosed(rel), rel);
    }

    [Test]
    public static void A_path_with_dots_is_the_file_it_leads_to()
    {
        Assert.True(SnFiles.Under("skse/plugins/x/../skyrimnet/config/hotkey.yaml"), "x/..");
        Assert.True(SnFiles.Under("./skse/plugins//skyrimnet/config/hotkey.yaml"), "./ and //");
        Assert.True(!SnFiles.Under("skse/plugins/skyrimnet/../other/a.yaml"), "out of the folder again");
        Assert.True(!SnFiles.Allowed("skse/plugins/x/../skyrimnet/config/unknown.yaml"), "not on the list");
    }

    [Test]
    public static void Reading_the_mods_keeps_no_value_of_a_closed_file() => With(sb =>
    {
        sb.Write("mods/SkyrimNet/SKSE/Plugins/SkyrimNet - Backup/config/Providers.yaml", Marked);
        Link("/H", At(sb, "mods/SkyrimNet/SKSE/Plugins/Leash/look.yaml"), At(sb, Over + "Providers.yaml"));
        ReadAll(sb);
        foreach (var f in Directory.GetFiles(sb.Root, "*.json*", SearchOption.AllDirectories))
            Assert.True(!File.ReadAllText(f).Contains("\"opened\"", StringComparison.Ordinal), f + " holds a value of a closed file");
    }, read: false);

    [Test]
    public static void The_shared_readers_refuse_a_closed_file() => With(sb =>
    {
        var closed = At(sb, Over + "Providers.yaml");
        var there = new Core.Vfs.Provider("Overwrite", true, closed, null);
        foreach (var (name, read) in new (string, Action)[] { ("text", () => ExtractContext.ReadText(closed)), ("bytes", () => ExtractContext.ReadBytes(there)), ("content", () => SnContent.ReadBytes(there)) })
        {
            var said = "it was read";
            try { read(); }
            catch (IOException e) { said = e.Message; }
            Assert.Equal(SnFiles.Closed, said, name);
        }
    }, read: false);

    // a file nobody can read makes a command that opens it fail, or say that it could not; one that asks by name first does not notice
    [Test]
    public static void Commands_over_the_whole_list_do_not_show_a_closed_file() => With(sb =>
    {
        foreach (var args in new[] { new[] { "refs", "opened" }, ["patch-test", At(sb, Over + "Providers.yaml"), "marker=1"], ["settings", "compare", "--file", At(sb, Over + "Providers.yaml")] })
        {
            var (_, text) = sb.Run(args);
            Assert.True(!text.Contains("marker: opened", StringComparison.Ordinal) && !text.Contains("= opened", StringComparison.Ordinal), string.Join(' ', args) + ": " + text);
        }
        var (code, said) = sb.Run("patch-test", At(sb, Over + "Providers.yaml"), "marker=1");
        Assert.True(code != 0 && said.Contains(SnFiles.Closed, StringComparison.Ordinal), said);
    });

    [Test]
    public static void The_list_of_the_mods_files_is_made_while_a_closed_file_cannot_be_read() => With(sb =>
    {
        sb.Write("mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/Providers.yaml", Marked);
        using var a = Held(At(sb, Over + "Providers.yaml"));
        using var b = Held(At(sb, "mods/SkyrimNet/SKSE/Plugins/SkyrimNet/config/Providers.yaml"));
        var mark = Core.Work.HashCache.Load(Core.Work.Workspace.Open(sb.Ws)).Get(At(sb, Over + "Providers.yaml"), 15, 1);
        Assert.Equal(32, mark.Length, "a mark made without opening it");
        ReadAll(sb);
        Ran(sb, "which", "--conflicts");
    }, read: false);

    /// <summary>Asking Windows for the other names of a file costs more than hashing a small one, and the page asked it again for each setting.</summary>
    [Test]
    public static void The_disk_is_asked_once_for_a_file_and_only_where_a_key_can_be() => With(sb =>
    {
        sb.Write("mods/Many/SKSE/Plugins/Many.ini", "[Main]\n" + string.Concat(Enumerable.Range(0, 400).Select(i => $"iNumber{i}={i}\n")));
        sb.Write("mods/Many/SKSE/Plugins/Many.dll", "\0Data/SKSE/Plugins/Many.ini\0" + string.Concat(Enumerable.Range(0, 400).Select(i => $"iNumber{i}\0")));
        for (var i = 0; i < 60; i++) sb.Write($"mods/Many/scripts/s{i}.psc", "Scriptname s");
        var closed = At(sb, Over + "Providers.yaml");
        foreach (var name in new[] { "look.yaml", "look.json" }) Link("/H", At(sb, "mods/Many/" + name), closed);
        var list = At(sb, "profiles/Test/modlist.txt");
        File.WriteAllText(list, "+Many\n" + File.ReadAllText(list));
        var hashes = Core.Work.HashCache.Load(Core.Work.Workspace.Open(sb.Ws));
        var before = FileNames.Asked;
        for (var i = 0; i < 60; i++) hashes.Get(At(sb, $"mods/Many/scripts/s{i}.psc"), 12, 1);
        Assert.Equal(before, FileNames.Asked, "a script is hashed without the question");
        foreach (var name in new[] { "look.yaml", "look.json" })
            Assert.True(hashes.Get(At(sb, "mods/Many/" + name), 15, 1).StartsWith(Core.Work.HashCache.Unseen, StringComparison.Ordinal), name + ": a second name of a closed file is still not opened");

        Ran(sb, "inventory");
        before = FileNames.Asked;
        Ran(sb, "extract");
        var extract = FileNames.Asked - before;
        Assert.Contains("iNumber399", Ran(sb, "sheet", "Many"), "the settings are there");
        Ran(sb, "sheet");
        before = FileNames.Asked;
        Ran(sb, "settings", "page");
        var page = FileNames.Asked - before;
        Assert.True(page < 100, $"the page of 400 settings in one file: {page} questions");
        Assert.True(extract < 100, $"extract: {extract} questions");
    }, read: false);

    [Test]
    public static void A_text_without_a_mark_in_two_bytes_a_letter_counts_as_closed()
    {
        Assert.True(SnFiles.SecretIn(Encoding.Unicode.GetBytes("password: hunter-two\n")), "UTF-16 without a mark");
        Assert.True(SnFiles.SecretIn("openai_api_key_1: hunter-two\n"), "a number behind the name");
        Assert.True(!SnFiles.SecretIn("max_token_2: 400\nhotkey1: 44\n"), "numbers are no key");
    }

    [Test]
    public static void A_byte_that_is_no_letter_stays_as_it_was()
    {
        byte[] Join(params byte[][] parts) => [.. parts.SelectMany(p => p)];
        byte[] U(string s) => Encoding.UTF8.GetBytes(s);
        byte[] W(string s) => Encoding.Unicode.GetBytes(s);
        var before = Join([0xEF, 0xBB, 0xBF], U("# caf"), [0xE9], U("\r\nrecordSpeech: 118\r\n"));
        var after = Join([0xEF, 0xBB, 0xBF], U("# caf"), [0xE9], U("\r\nrecordSpeech: 65\r\n"));
        Assert.Equal(Convert.ToHexString(after), Convert.ToHexString(HotkeyPatch.Set("hotkey.yaml", before, "recordSpeech", 65)), "a mark in front and a stray byte");
        Assert.Equal(Convert.ToHexString(after), Convert.ToHexString(SettingPatch.Set("hotkey.yaml", before, "recordSpeech", "65")), "the same for a setting");
        foreach (var odd in new[] { Join([0xFF, 0xFE], W("# x"), [0x00, 0xD8], W("\nrecordSpeech: 118\n")), Join([0xFF, 0xFE], W("recordSpeech: 118\n"), [0x41]) })
            foreach (var set in new Func<byte[]>[] { () => HotkeyPatch.Set("hotkey.yaml", odd, "recordSpeech", 65), () => SettingPatch.Set("hotkey.yaml", odd, "recordSpeech", "65") })
            {
                var refused = false;
                try { set(); }
                catch (InvalidOperationException) { refused = true; }
                Assert.True(refused, "it was written with bytes lost");
            }
    }

    [Test]
    public static void An_undo_does_not_put_back_a_damaged_copy() => With(sb =>
    {
        foreach (var (id, to, file) in new[] { (Speech, "F8", "Hotkey.yaml"), (Font, "20", "ChatUI.yaml") })
        {
            var before = File.ReadAllText(At(sb, Over + file));
            var change = Changed(sb, id, to);
            var copy = Directory.GetFiles(sb.Root, file, SearchOption.AllDirectories).Single(f => f.Contains(change, StringComparison.Ordinal));
            File.WriteAllText(copy, "damaged");
            Ran(sb, "settings", "undo", change, "--apply");
            Assert.Equal(before, File.ReadAllText(At(sb, Over + file)), file);
        }
    });

    [Test]
    public static void A_file_that_became_another_name_of_a_closed_one_is_not_opened_by_an_undo() => With(sb =>
    {
        // the second round also proves that one such file does not stop the other changes
        foreach (var (id, to, file) in new[] { (Text, "F9", "Hotkey.yaml"), (Font, "20", "ChatUI.yaml") })
        {
            var change = Changed(sb, id, to);
            var at = At(sb, Over + file);
            File.Delete(at);
            Link("/H", at, At(sb, Over + "Providers.yaml"));
            using (Held(At(sb, Over + "Providers.yaml")))
            {
                var (code, text) = sb.Run("settings", "undo", change, "--apply");
                Assert.True(code != 0 && text.Contains("password or a key", StringComparison.Ordinal), text);
            }
            Assert.Equal(Marked, File.ReadAllText(at), file);
        }
    });

    // ------------------------------------------------------------------ what the second reader found in the repairs
    [Test]
    public static void Ordinary_files_with_such_a_word_in_their_name_stay_open()
    {
        foreach (var rel in new[] { "skse/plugins/weather/weather_providers.yaml", "skse/plugins/skyrimnet/config/triggers/secret_meeting.yaml", "skse/plugins/skyrimnet/config/actions/api_key_talk.yaml" })
            Assert.True(!SnFiles.IsClosed(rel), rel);
        foreach (var rel in new[] { "skse/plugins/skyrimnet/config/triggers/providers.yaml", "skse/plugins/skyrimnet/config/secret_meeting.yaml", "skse/plugins/skyrimnet/config/triggers/../my-api-keys.yaml",
            "docs/copy of providers.yaml", "docs/old_auth.yaml", "docs/Backup - OpenRouter.yaml" })
            Assert.True(SnFiles.IsClosed(rel), rel);
    }

    [Test]
    public static void Two_closed_files_are_never_called_the_same() => With(sb =>
    {
        foreach (var (mod, text) in new[] { ("One", "marker: aaaaaa\n"), ("Two", "marker: bbbbbb\n") })
        {
            sb.Write($"mods/{mod}/SKSE/Plugins/SkyrimNet/config/OpenRouter.yaml", text);
            File.SetLastWriteTimeUtc(At(sb, $"mods/{mod}/SKSE/Plugins/SkyrimNet/config/OpenRouter.yaml"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }
        var list = At(sb, "profiles/Test/modlist.txt");
        File.WriteAllText(list, "+One\n+Two\n" + File.ReadAllText(list));
        var ws = Core.Work.Workspace.Open(sb.Ws);
        var found = Core.Vfs.Conflicts.Find(ws, Core.Vfs.VirtualData.Build(ws.OpenProfile(new Core.Mo2.Instance(ws.Config.Instance)), new Core.Util.RunLog { Quiet = true }), null, null);
        var row = found.Rows.Single(r => r.Path.EndsWith("openrouter.yaml", StringComparison.OrdinalIgnoreCase));
        Assert.True(row.Unknown && !row.Copies.Any(c => c.SameAsWinner && c.Layer != row.Winner), "Concord did not look, so it cannot know");
    }, read: false);

    [Test]
    public static void A_copy_that_cannot_be_read_does_not_stop_the_list_or_the_undo() => With(sb =>
    {
        foreach (var (id, to, file) in new[] { (Speech, "F8", "Hotkey.yaml"), (Font, "20", "ChatUI.yaml") })
        {
            var before = File.ReadAllText(At(sb, Over + file));
            var change = Changed(sb, id, to);
            using (Held(Directory.GetFiles(sb.Root, file, SearchOption.AllDirectories).Single(f => f.Contains(change, StringComparison.Ordinal))))
            {
                Ran(sb, "hotkeys", "changes");
                Ran(sb, "settings", "changes");
                Ran(sb, "settings", "undo", change, "--apply");
            }
            Assert.Equal(before, File.ReadAllText(At(sb, Over + file)), file);
        }
    });

    [Test]
    public static void The_settings_page_does_not_open_a_file_of_another_mod_that_leads_to_a_closed_one() => With(sb =>
    {
        Link("/H", At(sb, "mods/SkyrimNet/SKSE/Plugins/Leash/look.yaml"), At(sb, Over + "Providers.yaml"));
        var ws = Core.Work.Workspace.Open(sb.Ws);
        var v = Core.Vfs.VirtualData.Build(ws.OpenProfile(new Core.Mo2.Instance(ws.Config.Instance)), new Core.Util.RunLog { Quiet = true });
        Assert.True(new SettingsPage.Fresh(v, sb.Root).Hidden("skse/plugins/leash/look.yaml"), "a second name of Providers.yaml");
        Assert.True(!new SettingsPage.Fresh(v, sb.Root).Hidden("skse/plugins/skyrimnet/config/hotkey.yaml"), "an open file");
    }, read: false);

    // ------------------------------------------------------------------ the third look
    [Test]
    public static void A_long_name_of_digits_or_signs_is_judged_at_once()
    {
        foreach (var name in new[] { new string('0', 60) + "x.nif", string.Concat(Enumerable.Repeat("copy--", 30)) + "x.yaml", string.Concat(Enumerable.Repeat("1 - ", 30)) + "x.dds" })
        {
            var asked = Task.Run(() => SnFiles.IsClosed("textures/" + name));
            Assert.True(asked.Wait(TimeSpan.FromSeconds(20)), name + " takes too long");
            Assert.True(!asked.Result, name);
        }
        Assert.True(SnFiles.IsClosed("docs/" + new string('0', 60) + "_copy of - old_auth.yaml"), "such a name in front of a closed one");
    }

    [Test]
    public static void A_closed_file_in_an_archive_is_refused_before_the_archive_is_opened()
    {
        var packed = new Core.Vfs.Provider("Mod", false, @"C:\none\there.bsa", "skse/plugins/skyrimnet/config/providers.yaml");
        foreach (var read in new Func<byte[]>[] { () => ExtractContext.ReadBytes(packed), () => SnContent.ReadBytes(packed) })
        {
            var said = "it was read";
            try { read(); }
            catch (IOException e) { said = e.Message; }
            Assert.Equal(SnFiles.Closed, said, "a packed one");
        }
    }

    [Test]
    public static void A_key_that_something_else_uses_is_named_before_the_yes() => With(sb =>
    {
        var before = File.ReadAllText(At(sb, Over + "Hotkey.yaml"));
        var seen = Ran(sb, "settings", "change", Speech, "--value", "F8");
        Assert.True(seen.Contains("WARNING: F8 is in use already by", StringComparison.Ordinal), seen);
        Assert.Equal(before, File.ReadAllText(At(sb, Over + "Hotkey.yaml")), "a preview writes nothing");
        // free in the preview, taken by the time of the yes
        seen = Ran(sb, "settings", "change", Speech, "--value", "F9");
        Assert.True(!seen.Contains("in use already", StringComparison.Ordinal), seen);
        sb.Write(Over + "Hotkey.yaml", before.Replace("119", "120", StringComparison.Ordinal));
        ReadAll(sb);
        var (code, said) = sb.Run("settings", "change", Speech, "--value", "F9", "--apply");
        Assert.True(code != 0 && said.Contains("got taken since the preview", StringComparison.Ordinal), said);
        Assert.True(File.ReadAllText(At(sb, Over + "Hotkey.yaml")).Contains("recordSpeech: 118 ", StringComparison.Ordinal), "nothing written");
    });

    [Test]
    public static void The_name_of_a_folder_above_the_mods_does_not_open_a_closed_file()
    {
        foreach (var path in new[] { "d:/skyrimnet/mods/prompts/skse/plugins/skyrimnet/config/api_keys.yaml", "d:/skyrimnet/triggers/skyrimnet/config/my-api-keys.yaml", "d:/skyrimnet pack/actions/skse/plugins/skyrimnet/config/openrouter.json" })
            Assert.True(SnFiles.IsClosed(path), path);
        foreach (var path in new[] { "d:/skyrimnet/mods/prompts/skse/plugins/skyrimnet/config/triggers/secret_meeting.yaml", "d:/skyrimnet/mods/x/skse/plugins/skyrimnet/prompts/secret.yaml" })
            Assert.True(!SnFiles.IsClosed(path), path);
    }

    [Test]
    public static void More_ways_to_name_a_copy()
    {
        foreach (var name in new[] { "Backup.Providers.yaml", "Copy (2) of Providers.yaml", "ProvidersBackup.yaml", "MyOpenRouter.yaml", "auth-old.yml", "[old] BardSinging.yaml.bak", "OpenRouter.json", "Copy of bardsinging.json" })
            Assert.True(SnFiles.IsClosed("docs/" + name), name);
        foreach (var name in new[] { "authority.yaml", "providersettings.yaml", "goldauth.yaml", "mythology.yaml", "office.yaml", "copy.yaml", "providers.json" })
            Assert.True(!SnFiles.IsClosed("docs/" + name), name);
    }

    [Test]
    public static void A_pin_or_a_ledger_entry_does_not_open_a_closed_file() => With(sb =>
    {
        var closed = At(sb, Over + "Providers.yaml");
        foreach (var args in new[] { new[] { "pin", "add", closed }, ["pin", "add", closed, "--key", "marker"] })
        {
            var (code, said) = sb.Run(args);
            Assert.True(code != 0 && said.Contains(SnFiles.Closed, StringComparison.Ordinal), string.Join(' ', args) + ": " + said);
        }
        Assert.True(Core.Verify.Ledger.Sha256(closed) == null, "the ledger's hash of a closed file");
        // a pin from before stays in the list and says why it is not compared
        var old = new Core.Update.PinFile();
        old.Pins.Add(new Core.Update.Pin { Id = "p1", File = closed, Value = new string('a', 64), Date = "2026-12-01 00:00" });
        var state = Core.Update.Pins.Check(old).Single();
        Assert.Equal("closed", state.State, "an older pin");
        Assert.True(!Core.Update.Pins.Line(state).Contains("missing", StringComparison.Ordinal), Core.Update.Pins.Line(state));
        Core.Update.Pins.Save(sb.Ws, old);
        var (exit, listed) = sb.Run("pin", "check");
        Assert.True(exit == 0 && listed.Contains("1 not compared", StringComparison.Ordinal) && listed.Contains("concord pin drop", StringComparison.Ordinal), listed);
    }, read: false);

    [Test]
    public static void The_library_of_maps_keeps_nothing_about_a_closed_file() => With(sb =>
    {
        foreach (var (mod, year) in new[] { ("One", 2025), ("Two", 2026) })
        {
            sb.Write($"mods/{mod}/SKSE/Plugins/SkyrimNet/config/OpenRouter.yaml", Marked);
            File.SetLastWriteTimeUtc(At(sb, $"mods/{mod}/SKSE/Plugins/SkyrimNet/config/OpenRouter.yaml"), new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }
        var list = At(sb, "profiles/Test/modlist.txt");
        File.WriteAllLines(list, new[] { "+One", "+Two" }.Concat(File.ReadAllLines(list)));
        ReadAll(sb);
        var ws = Core.Work.Workspace.Open(sb.Ws);
        var ctx = Core.Map.MapContext.Load(ws, new Core.Mo2.Instance(ws.Config.Instance), new Core.Util.RunLog { Quiet = true }, needsRecords: false);
        Assert.True(ctx.FilesByMod["Two"].Any(f => f.Rel.EndsWith("openrouter.yaml", StringComparison.OrdinalIgnoreCase)), "the loser is in the list");
        var (facts, _) = Core.Map.MapLibrary.Environment(ctx, "Two", Core.Work.HashCache.Load(ws), null, new HashSet<string>(), Path.Combine(sb.Root, "work"));
        Assert.True(!facts.Any(f => f.ToString().Contains("openrouter", StringComparison.OrdinalIgnoreCase)), string.Join("; ", facts));
    }, read: false);
}
