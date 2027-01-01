using System.Text;
using Concord.Core.Decide;
using Concord.Core.Settings;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Settings an older Concord changed and whose names count as a password or a key now: their undo, and all else in
/// the same file, still work; the password is said nowhere, and "&lt;secret&gt;" gets into no file.</summary>
public static partial class SettingsPageTests
{
    private const string VoiceIni = "SKSE/Plugins/Voices.ini", VoiceJson = "SKSE/Plugins/Speech.json", VoiceToml = "SKSE/Plugins/Talk.toml", VoiceYaml = "SKSE/Plugins/Chorus.yaml";

    // every file with a section of its own, as two files with one setting are never changed
    private static readonly (string Rel, string Kind, string Section)[] Kinds = [(VoiceIni, "ini", "Main"), (VoiceJson, "json", "Server"), (VoiceToml, "toml", "Cloud"), (VoiceYaml, "yaml", "Remote")];

    private static void Voices(Dictionary<string, string> m)
    {
        m["mods/Voices/" + VoiceIni] = "; Voices\r\n[Main]\r\nsUserPass=ini-made-up-old   ; mine\r\nfSpeed=1.5\r\niVolume=50\r\n";
        m["mods/Voices/" + VoiceJson] = "{\n  \"Server\": { \"sUserPass\": \"json-made-up-old\", \"fSpeed\": 1.5, \"iVolume\": 50 }\n}\n";
        m["mods/Voices/" + VoiceToml] = "# Voices\n[Cloud]\nsUserPass = \"toml-made-up-old\"\nfSpeed = 1.5\niVolume = 50\n";
        m["mods/Voices/" + VoiceYaml] = "Remote:\n  sUserPass: yaml-made-up-old # mine\n  fSpeed: 1.5\n  iVolume: 50\n";
        m["mods/Voices/SKSE/Plugins/Voices.dll"] = "\0Data/SKSE/Plugins/Voices.ini\0Data/SKSE/Plugins/Speech.json\0Data/SKSE/Plugins/Talk.toml\0Data/SKSE/Plugins/Chorus.yaml\0Main\0Server\0Cloud\0Remote\0sUserPass\0fSpeed\0iVolume\0sKept\0";
    }

    /// <summary>What 0.2.4 left behind when it had changed settings of one file: the copy in its own mod, a record per change
    /// and its note on the file. Gives the ids of the changes.</summary>
    private static List<string> By024(Sandbox sb, string mod, string rel, params (string Key, string From, string To)[] changes)
    {
        var (under, ours) = (File.ReadAllBytes(Theirs(sb, mod + "/" + rel)), Path.GetFullPath(Ours(sb, rel)));
        var text = Encoding.UTF8.GetString(under);
        foreach (var c in changes)
        {
            Assert.True(text.Contains(c.From), c.Key + " of " + rel);
            text = text.Replace(c.From, c.To);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ours)!);
        File.WriteAllText(ours, text);
        File.WriteAllText(Path.Combine(sb.Root, "mods", Mod, "meta.ini"), "[General]\n");
        var files = File.Exists(sb.State("setting-files.json")) ? Json.Read<List<HotkeyFile>>(sb.State("setting-files.json"))! : [];
        files.Add(new HotkeyFile
        {
            File = rel.ToLowerInvariant(), Base = mod, BaseSha = SettingChanges.Sha(under), Sha = SettingChanges.Sha(File.ReadAllBytes(ours)),
            Holds = HotkeyFile.Held(changes.Select(c => (c.Key, c.To))),
        });
        Json.Write(sb.State("setting-files.json"), files);
        return changes.Select(c => Record(sb, new SettingChange
        {
            Setting = $"config:{rel.ToLowerInvariant()}#{c.Key}", Mod = mod, File = rel.ToLowerInvariant(), Key = c.Key, From = c.From, OldValue = c.From, NewValue = c.To, Target = ours,
        })).ToList();
    }

    private static string Record(Sandbox sb, SettingChange c)
    {
        var dir = sb.State("setting-changes");
        Directory.CreateDirectory(dir);
        var n = Directory.GetFiles(dir).Length;
        (c.Id, c.When, c.Label, c.Mark) = ($"20261230-1000{n:00}-made", $"2026-12-30T10:00:{n:00}", c.Key, "here");
        Json.Write(Path.Combine(dir, c.Id + ".json"), c);
        return c.Id;
    }

    /// <summary>A command whose answer names no password; it ends well.</summary>
    private static string Quiet(Sandbox sb, params string[] args)
    {
        var (code, text) = sb.Run(args);
        Assert.False(text.Contains("made-up"), $"'{string.Join(' ', args)}' says a password: {text}");
        Assert.Equal(0, code, $"'{string.Join(' ', args)}': {text}");
        return text;
    }

    private static void NoMaskIn(Sandbox sb)
    {
        foreach (var f in new[] { "mods", "profiles", "overwrite" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(sb.Root, d), "*", SearchOption.AllDirectories)))
            Assert.False(File.ReadAllText(f).Contains("<secret>"), "the mask is in " + f);
    }

    [Test]
    public static void A_change_of_an_older_Concord_to_a_setting_hidden_now_goes_back_and_blocks_nothing()
    {
        foreach (var (rel, kind, section) in Kinds)
            With(sb =>
            {
                TurnOn(sb);
                var ids = By024(sb, "Voices", rel, (section + ".sUserPass", kind + "-made-up-old", kind + "-made-up-new"), (section + ".fSpeed", "1.5", "2.5"));
                var (ours, was) = (Ours(sb, rel), File.ReadAllText(Theirs(sb, "Voices/" + rel)));
                Quiet(sb, "settings", "page");
                Quiet(sb, "settings", "changes");
                Quiet(sb, "settings", "changes", "--json");

                // a new change of another setting in the same file
                var volume = S(Change(sb, $"config:{rel.ToLowerInvariant()}#{section}.iVolume", "70")["id"]);
                Assert.Equal(was.Replace("made-up-old", "made-up-new").Replace("1.5", "2.5").Replace("50", "70"), File.ReadAllText(ours), rel + ": one more value, and nothing else");

                // the harmless one goes back, then the password itself
                Quiet(sb, "settings", "undo", ids[1]);
                Quiet(sb, "settings", "undo", ids[1], "--apply");
                Assert.Equal(was.Replace("made-up-old", "made-up-new").Replace("50", "70"), File.ReadAllText(ours), rel + ": the speed is back");
                Assert.Contains("does not show it", Quiet(sb, "settings", "undo", ids[0]), "said, not shown");
                Quiet(sb, "settings", "undo", ids[0], "--apply");
                Assert.Equal(was.Replace("50", "70"), File.ReadAllText(ours), rel + ": the old password is back");
                NoMaskIn(sb);
                Quiet(sb, "settings", "undo", volume, "--apply", "--lock", Path.Combine(sb.Root, "test.lock"), "--holder", "test");   // the last one turns the mod off first
                Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "the last one takes the mod along");
                Quiet(sb, "ledger", "show");
            }, Voices);
    }

    [Test]
    public static void Changed_by_hand_too_the_old_password_still_goes_back() => With(sb =>
    {
        TurnOn(sb);
        foreach (var (rel, kind, section) in Kinds)
        {
            var id = By024(sb, "Voices", rel, (section + ".sUserPass", kind + "-made-up-old", kind + "-made-up-new"))[0];
            var (ours, was) = (Ours(sb, rel), File.ReadAllText(Theirs(sb, "Voices/" + rel)));
            File.WriteAllText(ours, File.ReadAllText(ours).Replace("50", "55"));
            Quiet(sb, "settings", "undo", id, "--apply");
            Assert.Equal(was.Replace("50", "55"), File.ReadAllText(ours), rel);
        }
        NoMaskIn(sb);
        // a copy that is no whole YAML any more: the list still comes, nothing is undone and the file stays as it is
        sb.Write("mods/Voices/SKSE/Plugins/Torn.yaml", "Torn:\n  sUserPass: torn-made-up-old\n  fSpeed: 1.5\n");
        var torn = By024(sb, "Voices", "SKSE/Plugins/Torn.yaml", ("Torn.sUserPass", "torn-made-up-old", "torn-made-up-new"), ("Torn.fSpeed", "1.5", "2.5"));
        const string half = "Torn:\n  sUserPass: \"torn-made-up-new\n   fSpeed: [";
        File.WriteAllText(Ours(sb, "SKSE/Plugins/Torn.yaml"), half);
        Quiet(sb, "settings", "changes");
        foreach (var id in torn)
        {
            var (no, said) = sb.Run("settings", "undo", id, "--apply");
            Assert.True(no != 0 && !said.Contains("made-up") && !said.Contains("this is a bug"), said);
        }
        Assert.Equal(half, File.ReadAllText(Ours(sb, "SKSE/Plugins/Torn.yaml")), "as it was");
        // and the page of all settings is made all the same: before, one such file ended it
        var (bad, page) = sb.Run("settings", "page");
        Assert.True(bad == 0 && !page.Contains("this is a bug"), page);
        // really changed by hand: not Concord's to take back, and neither value is said
        sb.Write("mods/Voices/SKSE/Plugins/More.ini", "[Main]\r\nsUserPass=one-made-up\r\n");
        var last = By024(sb, "Voices", "SKSE/Plugins/More.ini", ("Main.sUserPass", "one-made-up", "two-made-up"))[0];
        File.WriteAllText(Ours(sb, "SKSE/Plugins/More.ini"), "[Main]\r\nsUserPass=three-made-up\r\n");
        var (code, text) = sb.Run("settings", "undo", last, "--apply");
        Assert.True(code != 0 && text.Contains("changed again since") && !text.Contains("made-up"), text);
        Assert.Contains("three-made-up", File.ReadAllText(Ours(sb, "SKSE/Plugins/More.ini")), "it stays");
    }, Voices);

    [Test]
    public static void After_a_mods_update_a_change_to_a_setting_hidden_now_is_made_again() => With(sb =>
    {
        TurnOn(sb);
        var ids = Kinds.Select(k => By024(sb, "Voices", k.Rel, (k.Section + ".sUserPass", k.Kind + "-made-up-old", k.Kind + "-made-up-new"), (k.Section + ".fSpeed", "1.5", "2.5"))).ToList();
        foreach (var (rel, _, _) in Kinds) sb.Write("mods/Voices/" + rel, File.ReadAllText(Theirs(sb, "Voices/" + rel)).Replace("50", "60"));
        Quiet(sb, "settings", "page");
        Quiet(sb, "settings", "changes");
        Quiet(sb, "settings", "reapply");
        Assert.Contains("Made again", Quiet(sb, "settings", "reapply", "--apply") + Quiet(sb, "settings", "changes"), "made again");
        foreach (var (rel, _, _) in Kinds)
            Assert.Equal(File.ReadAllText(Theirs(sb, "Voices/" + rel)).Replace("made-up-old", "made-up-new").Replace("1.5", "2.5"), File.ReadAllText(Ours(sb, rel)), rel + ": the new file with both changes");
        foreach (var l in ids) Quiet(sb, "settings", "undo", l[0], "--apply");
        foreach (var (rel, _, _) in Kinds) Assert.Contains("made-up-old", File.ReadAllText(Ours(sb, rel)), rel + ": and back");
        NoMaskIn(sb);
    }, Voices);

    [Test]
    public static void In_the_games_ini_too_after_a_change_by_hand() => With(sb =>
    {
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        const string was = "[General]\r\nsUserPass=game-made-up-old\r\nsLanguage=ENGLISH\r\n";
        var (file, backup) = (Path.Combine(sb.Root, "profiles", "Test", "Skyrim.ini"), Path.Combine(sb.Ws, "backups", "settings", "made", "Skyrim.ini"));
        sb.Write("profiles/Test/Skyrim.ini", was.Replace("-old", "-new"));
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.WriteAllText(backup, was);
        string Made() => Record(sb, new SettingChange
        {
            Setting = "gameini:Skyrim.ini#General.sUserPass", Mod = "Skyrim INIs (profile)", File = "Skyrim.ini", Key = "General.sUserPass", From = "game-made-up-old", OldValue = "game-made-up-old",
            NewValue = "game-made-up-new", Where = "game-ini", Target = file, Backup = backup, ShaAfter = SettingChanges.Sha(Encoding.UTF8.GetBytes(was.Replace("-old", "-new"))),
        });
        var id = Made();
        File.WriteAllText(file, File.ReadAllText(file).Replace("ENGLISH", "FRENCH"));
        Quiet(sb, "settings", "changes");
        Quiet(sb, "settings", "undo", id, "--apply");
        Assert.Equal(was.Replace("ENGLISH", "FRENCH"), File.ReadAllText(file), "the password of before, and the change by hand stays");
        // nothing else wrote it: the whole file comes back
        File.WriteAllText(file, was.Replace("-old", "-new"));
        Quiet(sb, "settings", "undo", Made(), "--apply");
        Assert.Equal(was, File.ReadAllText(file), "as it was");
        NoMaskIn(sb);
    });

    /// <summary>The value of a quoted line was read with its quotes, and the undo put them inside new ones.</summary>
    [Test]
    public static void A_quoted_value_goes_back_with_one_pair_of_quotes() => With(sb =>
    {
        TurnOn(sb);
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\r\nfRainRate = 1.5\r\nsNotRead=\"a b\"\r\nbThunder=1\r\n");
        var id = By024(sb, "Rainfall", "SKSE/Plugins/Rainfall.ini", ("Main.sNotRead", "\"a b\"", "\"c d\""))[0];
        var ours = Ours(sb, "SKSE/Plugins/Rainfall.ini");
        File.WriteAllText(ours, File.ReadAllText(ours).Replace("bThunder=1", "bThunder=0"));
        Assert.Equal(0, sb.Run("settings", "undo", id, "--apply").Code, "undo");
        Assert.Contains("sNotRead=\"a b\"\r\n", File.ReadAllText(ours), "one pair");
    });

    [Test]
    public static void A_new_change_of_such_a_setting_stays_refused() => With(sb =>
    {
        TurnOn(sb);
        By024(sb, "Voices", VoiceIni, ("Main.sUserPass", "ini-made-up-old", "ini-made-up-new"));
        Quiet(sb, "settings", "page");
        const string id = "config:skse/plugins/voices.ini#Main.sUserPass";
        static void No(Action set, string what)
        {
            try { set(); }
            catch (InvalidOperationException e) { Assert.False(e.Message.Contains("made-up"), what + " says it: " + e.Message); return; }
            throw new AssertException(what + ": written");
        }
        foreach (var wish in new[] { "another-made-up", "<secret>" })
        {
            Refused(sb, id, wish);
            Assert.False(sb.Run("settings", "change", id, "--value", wish).Text.Contains("made-up"), "and nothing of it is said");
        }
        Assert.Contains("ini-made-up-new", File.ReadAllText(Ours(sb, VoiceIni)), "it stays as it is");
        // only the name beside the value says what it is
        var json = Encoding.UTF8.GetBytes("{\"a\":{\"name\":\"sPassword\",\"value\":\"abc-made-up\"},\"b\":{\"name\":\"sColour\",\"value\":\"red\"}}");
        No(() => SettingPatch.Set("x.json", json, "a.value", "other"), "by the name beside it");
        Assert.Contains("\"blue\"", Encoding.UTF8.GetString(SettingPatch.Set("x.json", json, "b.value", "blue")), "the other one is free");
        foreach (var file in new[] { "x.ini", "x.toml", "x.yaml" })
            No(() => SettingPatch.Set(file, Encoding.UTF8.GetBytes(file == "x.yaml" ? "M:\n  sUserPass: x1-made-up\n" : "[M]\nsUserPass = \"x1-made-up\"\n"), "M.sUserPass", "<secret>", known: true), file + ": the mask, whoever asks");
        NoMaskIn(sb);
    }, Voices);
}
