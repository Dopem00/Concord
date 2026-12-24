using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Live;

namespace Concord.Tests;

/// <summary>concord live keys / key: the keys in the mod menus, who shares one, and what stands between a preview and the
/// change.</summary>
public static class LiveKeysTests
{
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static SettingRow Row(string id, string source, string menu, string name, string? page, string label, string? rawLabel, string? rawPage = null, string? state = null) =>
        new(id, name, source, menu, name, page, null, label, rawLabel, 0, state, "keymap", null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, RawPage: rawPage);

    private static Binding Bound(int code, string mod, string setting, string label, string where) =>
        new(code, Hotkeys.Name(code), mod, setting, label, where, "DirectX", null, false, null, null);

    /// <summary>Three menus: a script menu, an MCM Helper menu (its sheet row has no script), and one with two keys of one
    /// name.</summary>
    private static LiveKeys Keys() => new(Obj("""
        {"action":"dump","mods":[
          {"mcm_id":"Q::A","script":"ModAMCM","name":"$A_Name","pages":[{"name":"$A_Page","options":[
            {"index":1,"type":"keymap","state":"OpenKey","label":"$A_Open","value":65},
            {"index":3,"type":"keymap","state":"CloseKey","label":"Close","value":-1,"can_unmap":true},
            {"index":5,"type":"toggle","label":"On","value":true}]}]},
          {"mcm_id":"Q::B","script":"HelperMCM","name":"Mod B","pages":[{"name":"$Controls","options":[{"index":1,"type":"keymap","label":"$Search","value":57}]}]},
          {"mcm_id":"Q::C","script":"ModCMCM","name":"Mod C","pages":[{"name":"","options":[
            {"index":1,"type":"keymap","label":"Hotkey","value":65},{"index":3,"type":"keymap","label":"Hotkey","value":66,"disabled":true}]}]}]}
        """),
        [Row("mcm:ModAMCM|$A_Page|OpenKey", "mcm", "ModAMCM", "Mod A", "Keys", "Open the book", "$A_Open", "$A_Page", "OpenKey"),
         Row("mcmhelper:Mod B|iSearch:Controls", "mcmhelper", "Mod B", "Mod B", "Controls", "Find", "$search"),
         Row("mcmhelper:Mod B|iPad:Controls", "mcmhelper", "Mod B", "Mod B", "Controls", "Pad button", "$Pad"),
         Row("mcm:Unread|P|x", "mcm", "Unread", "Unread", "P", "Some key", null, "P", "x")],
        [Bound(65, "Mod A", "mcm:ModAMCM|$A_Page|OpenKey", "Open the book", "MCM: Mod A"),
         Bound(65, "Mod D", "file:d.ini|Key", "Key", "`d.ini`"),
         // the table is older than the dump: this key has moved since
         Bound(66, "Mod B", "mcmhelper:Mod B|iSearch:Controls", "Find", "MCM: Mod B")]);

    [Test]
    public static void Keys_have_the_words_of_the_sheets_and_say_who_shares_them()
    {
        var all = Keys().All;
        Assert.Equal(5, all.Count, "every key of the dump, nothing else");
        var open = all[0];
        Assert.Equal("ModAMCM|$A_Page|OpenKey|0", open.Id, "the id is made of raw strings");
        Assert.Equal("Mod A / Keys / Open the book / F7", $"{open.Menu} / {open.Page} / {open.Label} / {open.KeyName}", "the words are the player's");
        Assert.Equal("Mod C / Hotkey|Mod D: Key (d.ini)", string.Join("|", open.Others), "another menu and a file, not itself");
        Assert.True(all[1] is { Code: null, KeyName: "no key", CanRemove: true, Others.Count: 0 }, "a key that is not set");
        Assert.True(all[4].Disabled, "greyed out");
        Assert.Equal(0, all[4].Others.Count, "the table's older F8 of a key the dump shows elsewhere does not count");
    }

    [Test]
    public static void Key_of_an_MCM_Helper_menu_is_found_by_its_words()
    {
        var keys = Keys();
        var find = keys.All[2];
        Assert.Equal("mcmhelper:Mod B|iSearch:Controls", find.Setting, "menu by name, label in any case");
        var (target, _) = keys.Resolve("mcmhelper:Mod B|iSearch:Controls");
        Assert.Equal("$Controls", target!.Change["page"]!.GetValue<string>(), "the change has the page as the script has it");
        Assert.Equal("HelperMCM", target.Change["script"]!.GetValue<string>(), "and the script");
        Assert.Contains("live dump", keys.Resolve("mcmhelper:Mod B|iPad:Controls").Why!, "a key the menu did not show is not sent on a guess");
        Assert.Contains("live dump", new LiveKeys(null, [Row("mcmhelper:X|k", "mcmhelper", "X", "X", "P", "K", "$K")], []).Resolve("mcmhelper:X|k").Why!, "nor without any dump");
    }

    [Test]
    public static void Key_whose_file_is_a_copy_goes_to_the_menu_key_the_table_names()
    {
        var summary = JsonNode.Parse("""{"all": [{"setting": "config:a.json#open", "verdict": "helper", "see": "mcm:ModAMCM|$A_Page|OpenKey"}, {"setting": "config:b.json#k", "verdict": "in-game", "see": "mcm:X"}], "more": []}""")!.AsObject();
        Assert.Equal("ModAMCM|$A_Page|OpenKey|0", Keys().Resolve(LiveKeys.MenuKey(summary, "config:A.json#open")).Found!.Id, "a helper key is one the helper finds");
        Assert.Equal("config:b.json#k", LiveKeys.MenuKey(summary, "config:b.json#k"), "a key of another answer stays what it is");
        Assert.Equal("Mod A / open", LiveKeys.MenuKey(null, "Mod A / open"), "no table yet");
    }

    [Test]
    public static void Key_is_found_when_the_game_spells_its_page_or_label_in_another_case()
    {
        var keys = new LiveKeys(Obj("""
            {"action":"dump","mods":[{"mcm_id":"Q::V","script":"VampMCM","name":"Vamp","pages":[{"name":"Keybinds","options":[{"index":1,"type":"keymap","label":"domination","value":65}]}]}]}
            """), [Row("mcm:VampMCM|KeyBinds|Domination#0", "mcm", "VampMCM", "Other name", "KeyBinds", "Domination", "Domination", "KeyBinds")], []);
        var change = keys.Resolve("mcm:VampMCM|KeyBinds|Domination#0").Found!.Change;
        Assert.Equal("Keybinds", change["page"]!.GetValue<string>(), "the page as the game spells it");
        Assert.Equal("domination", change["option"]!["label"]!.GetValue<string>(), "the label as the game spells it");
    }

    [Test]
    public static void Resolve_takes_ids_and_words_and_never_guesses_between_two()
    {
        var keys = Keys();
        Assert.Equal("ModAMCM|$A_Page|OpenKey|0", keys.Resolve("modamcm|$a_page|openkey|0").Found!.Id, "an id in any case");
        Assert.Equal("ModAMCM|$A_Page|OpenKey|0", keys.Resolve("mcm:ModAMCM|$A_Page|OpenKey").Found!.Id, "the hotkey table's id");
        Assert.Equal("ModAMCM|$A_Page|OpenKey|0", keys.Resolve("Mod A / open").Found!.Id, "words");
        Assert.Equal("ModCMCM||Hotkey|1", keys.Resolve("ModCMCM||Hotkey|1").Found!.Id, "the second of two names");
        Assert.Equal(1, keys.Resolve("ModCMCM||Hotkey|1").Found!.Change["option"]!["nth"]!.GetValue<int>(), "sent as the second");
        Assert.Contains("fits 2 keys", keys.Resolve("Mod C / Hotkey").Why!, "two of one name");
        Assert.Contains("d.ini", keys.Resolve("file:d.ini|Key").Why!, "a key in a file is not the helper's");
        Assert.Contains("no menu key", keys.Resolve("Mod A / nothing").Why!, "nothing fits");
        Assert.True(keys.Resolve(" / ").Found == null, "no words");
        Assert.Equal("Unread", keys.Resolve("mcm:Unread|P|x").Found!.Change["script"]!.GetValue<string>(), "a menu the dump lacks goes by its sheet");
    }

    [Test]
    public static void Key_names_are_those_of_the_hotkey_table()
    {
        Assert.Equal("65,72,259,3,29,82", string.Join(",", new[] { "f7", "num 8", "Mouse 4", "2", "LControl", "numpad0" }.Select(LiveKeys.Parse)), "names as Concord writes them");
        Assert.Equal(null, LiveKeys.Parse("F77"), "no such key");
        Assert.Equal(null, LiveKeys.Parse("key 120"), "a code without a name is no name");
        // every named key comes back as itself
        foreach (var c in Enumerable.Range(1, 281).Where(c => LiveKeys.Parse(Hotkeys.Name(c)) != null))
            Assert.Equal(Hotkeys.Name(c), Hotkeys.Name(LiveKeys.Parse(Hotkeys.Name(c))!.Value), "there and back");
        Assert.True(LiveKeys.Refuse(1) != null && LiveKeys.Refuse(0) != null && LiveKeys.Refuse(300) != null && LiveKeys.Refuse(65) == null, "Esc and unknown codes are refused");
    }

    private static LiveKeyPreview Preview(string change, int? to = 66, string extra = ""","host":"bridge" """)
    {
        var keys = Keys();
        return keys.Preview(keys.Resolve("Mod A / open").Found!, to, Obj($$"""{"changes":[{{change}}]{{extra}}}"""), "bridge", new DateTime(2026, 12, 22));
    }

    [Test]
    public static void Preview_says_the_key_of_now_the_new_one_and_who_uses_it()
    {
        var p = Preview("""{"status":"would_set","type":"keymap","before":65,"game_uses":["Quicksave"]}""");
        Assert.Equal("F7 -> F8", $"{p.FromName} -> {p.ToName}", "both keys");
        Assert.Equal("Mod C / Hotkey", string.Join("|", p.Others), "who else has F8");
        Assert.Equal("Quicksave", string.Join("|", p.GameUses!), "the game's own use");
        Assert.Equal(null, p.Problem, "nothing in the way");
        Assert.Equal(0, Preview("""{"status":"would_set","before":65}""").GameUses!.Count, "a new companion that names none: there is none");
        Assert.Equal(null, Preview("""{"status":"would_set","before":65}""", extra: "").GameUses, "an old one does not say");
        Assert.Equal(null, Preview("""{"status":"would_set","before":65,"game_uses":null}""").GameUses, "the game did not answer: not known, not none");
        Assert.Equal("no key", Preview("""{"status":"would_set","before":-1}""").FromName, "not set before");
        Assert.Equal(0, Preview("""{"status":"would_set","before":65}""", to: null).Others.Count, "removing a key clashes with nobody");
    }

    [Test]
    public static void Preview_names_what_stands_in_the_way()
    {
        Assert.Contains("found only by its label", Preview("""{"status":"would_set","before":65,"fallback":"by label"}""").Problem!, "maybe another key");
        Assert.Contains("no such key", Preview("""{"status":"not_found"}""").Problem!, "the menu changed");
        Assert.Contains("greyed out", Preview("""{"status":"disabled","before":65}""").Problem!, "disabled");
        Assert.Equal("why", Preview("""{"status":"bad_value","detail":"why"}""").Problem, "the companion's own words");
        Assert.Contains("no save", Preview("", extra: ""","error":"no save is loaded" """).Problem!, "the whole job failed");
    }

    [Test]
    public static void Yes_counts_only_for_what_the_preview_showed()
    {
        var seen = Preview("""{"status":"would_set","before":65}""");
        Assert.Equal(null, seen.Moved(Preview("""{"status":"would_set","before":65}""")), "the same");
        Assert.Contains("is F9 now", seen.Moved(Preview("""{"status":"would_set","before":67}"""))!, "the key moved");
        Assert.Contains("another change", seen.Moved(Preview("""{"status":"would_set","before":65}""", to: 67))!, "another new key");
        Assert.Contains("who else", seen.Moved(Preview("""{"status":"would_set","before":65,"game_uses":["Quicksave"]}"""))!, "another user of the key");
        Assert.Equal(null, (seen with { Others = [.. seen.Others] }).Moved(seen), "a list is compared by what is in it (it comes back from a file)");
    }

    [Test]
    public static void Removing_a_key_is_sent_as_minus_one()
    {
        var target = Keys().Resolve("Mod A / open").Found!;
        Assert.Equal(-1, target.To(null)["value"]!.GetValue<int>(), "no key");
        Assert.Equal(66, target.To(66)["value"]!.GetValue<int>(), "a key");
        Assert.True(target.Change["value"] == null, "the target itself stays open");
    }
}
