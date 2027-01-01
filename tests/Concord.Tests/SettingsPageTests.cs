using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Settings;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Lane w023-settings: `concord settings page | change | changes | undo | reapply | export | compare`. The mark of
/// every kind of setting, a change in "Concord - Settings" with all other bytes as they were, a menu's import file, the
/// refusals, undo, a mod's update, and settings side by side.</summary>
public static partial class SettingsPageTests
{
    private const string Mod = SettingChanges.ModName;
    private const string Rain = "config:skse/plugins/rainfall.ini#Main.fRainRate";
    private const string Thunder = "config:skse/plugins/rainfall.ini#Main.bThunder";
    private const string Beacon = "mcmhelper:Beacon_Id Shown|bBeaconOn:General";
    private const string Curfew = "mcm:TestLedgerMenu|Rules";

    private static string Toggle(string id, string label, string source) =>
        $"{{\"id\":\"{id}\",\"text\":\"{label}\",\"type\":\"toggle\",\"valueOptions\":{{\"sourceType\":\"{source}\"}}}}";

    private static string Menu(string name, params string[] controls) =>
        $"{{\"modName\":\"{name}\",\"displayName\":\"{name} Shown\",\"pages\":[{{\"pageDisplayName\":\"Main\",\"content\":[{string.Join(",", controls)}]}}]}}";

    private static Dictionary<string, string> Mods() => new()
    {
        ["mods/Rainfall/SKSE/Plugins/Rainfall.ini"] = "; Rainfall\r\n[Main]\r\nfRainRate = 1.5   ; per hour\r\nbThunder=1\r\nsNotRead=abc\r\n\r\n[Login]\r\nsApiKey=sk" + "-1234567890abcdef1234567890abcdef\r\nsPassword=hunter-two\r\nbUseToken=1\r\n",
        ["mods/Rainfall/SKSE/Plugins/Rainfall.dll"] = "\0Data/SKSE/Plugins/Rainfall.ini\0fRainRate\0bThunder\0sApiKey\0sPassword\0bUseToken\0",
        ["mods/Orchard/SKSE/Plugins/Orchard.json"] = "{\n  \"trees\": { \"growth_days\": 7, \"evergreen\": true },\n  \"note\": \"a  b\"\n}\n",
        ["mods/Orchard/SKSE/Plugins/Orchard.dll"] = "\0Orchard.json\0growth_days\0evergreen\0",
        ["mods/Mystery/SKSE/Plugins/Mystery.ini"] = "[Main]\niUnproven=5\n",
        ["mods/Beacon/MCM/Config/Beacon_Id/config.json"] = Menu("Beacon_Id", Toggle("bBeaconOn:General", "Beacon on", "ModSettingBool"), Toggle("bUnread:General", "Unread", "ModSettingBool"), Toggle("bInSave", "In the save", "PropertyValueBool")),
        ["mods/Beacon/MCM/Config/Beacon_Id/settings.ini"] = "[General]\nbBeaconOn=1\nbUnread=0\n",
        ["mods/Ledger Menu/SKSE/Plugins/StorageUtilData/Ledger/Settings.json"] = "{\n\t\"int\" : \n\t{\n\t\t\"curfew\" : 1,\n\t\t\"tax\" : 5,\n\t\t\"guards\" : 2\n\t}\n}",
        ["mods/Reader/readme.txt"] = "x",
    };

    private const string LedgerSource = """
        Scriptname TestLedgerMenu extends SKI_ConfigBase
        int Property Curfew = 0 Auto
        int Property Tax = 0 Auto
        int Property Guards = 0 Auto
        int Property Unsaved = 0 Auto

        Event OnConfigInit()
            Pages = new string[1]
            Pages[0] = "Rules"
        EndEvent

        Event OnPageReset(string a_page)
            If a_page == "Rules"
                AddSliderOptionST("CurfewST", "Curfew hour", Curfew)
                AddSliderOptionST("TaxST", "Tax", Tax)
                AddSliderOptionST("UnsavedST", "Unsaved thing", Unsaved)
                AddTextOptionST("ImportST", "Import settings", "GO")
            EndIf
        EndEvent

        Function LoadAll()
            Curfew = JsonUtil.GetIntValue("../StorageUtilData/Ledger/Settings.json", "curfew")
            Tax = JsonUtil.GetIntValue("../StorageUtilData/Ledger/Settings.json", "tax")
            Guards = JsonUtil.GetIntValue("../StorageUtilData/Ledger/Settings.json", "guards")
        EndFunction

        State CurfewST
            Event OnSliderAcceptST(float a_value)
                Curfew = a_value as int
            EndEvent
        EndState
        State TaxST
            Event OnSliderAcceptST(float a_value)
                Tax = a_value as int
            EndEvent
        EndState
        State UnsavedST
            Event OnSliderAcceptST(float a_value)
                Unsaved = a_value as int
            EndEvent
        EndState
        State ImportST
            Event OnSelectST()
                LoadAll()
            EndEvent
        EndState
        """;

    /// <summary>A compiled script of nothing but calls: per function the (class, function, texts) it calls.</summary>
    private static byte[] Pex(string name, string parent, params (string Function, (string Class, string Call, string[] Texts)[] Calls)[] functions)
    {
        var strings = new List<string>();
        ushort At(string s) { var i = strings.IndexOf(s); if (i < 0) { strings.Add(s); i = strings.Count - 1; } return (ushort)i; }
        var body = new MemoryStream();
        void U16(Stream s, int x) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)x); s.Write(b); }
        void U32(Stream s, uint x) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, x); s.Write(b); }
        void Text(Stream s, string t) { U16(s, t.Length); s.Write(Encoding.Latin1.GetBytes(t)); }
        void Id(string t) { body.WriteByte(1); U16(body, At(t)); }
        U16(body, 0);                       // user flags
        U16(body, 1);                       // one object
        U16(body, At(name)); U32(body, 0); U16(body, At(parent)); U16(body, At("")); U32(body, 0); U16(body, At(""));
        U16(body, 0); U16(body, 0);         // variables, properties
        U16(body, 1); U16(body, At("")); U16(body, functions.Length);
        foreach (var (f, calls) in functions)
        {
            U16(body, At(f)); U16(body, At("None")); U16(body, At("")); U32(body, 0); body.WriteByte(0); U16(body, 0);
            U16(body, 1); U16(body, At("::temp0")); U16(body, At("bool"));
            U16(body, calls.Length);
            foreach (var (cls, call, texts) in calls)
            {
                if (cls == "self") { body.WriteByte(23); Id(call); Id("self"); Id("::temp0"); }
                else { body.WriteByte(25); Id(cls); Id(call); Id("::temp0"); }
                body.WriteByte(3); U32(body, (uint)texts.Length);
                foreach (var t in texts) { body.WriteByte(2); U16(body, At(t)); }
            }
        }
        var all = new MemoryStream();
        U32(all, 0xFA57C0DE); all.WriteByte(3); all.WriteByte(2); U16(all, 1); U32(all, 0); U32(all, 0);
        Text(all, name + ".psc"); Text(all, "u"); Text(all, "m");
        U16(all, strings.Count);
        foreach (var s in strings) Text(all, s);
        all.WriteByte(0);
        body.WriteTo(all);
        return all.ToArray();
    }

    private static void Bytes(Sandbox sb, string rel, byte[] b)
    {
        var f = Path.Combine(sb.Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, b);
    }

    private static Sandbox Make(Action<Dictionary<string, string>>? more)
    {
        var mods = Mods();
        more?.Invoke(mods);
        var sb = new Sandbox(mods);
        // a quest script that asks MCM Helper for one of the two settings while the game runs
        Bytes(sb, "mods/Beacon/Scripts/TestBeaconQuest.pex", Pex("TestBeaconQuest", "Quest",
            ("OnUpdate", [("self", "Light", [])]), ("Light", [("MCM", "GetModSettingBool", ["Beacon_Id", "bBeaconOn:General"])]), ("NeverCalled", [("MCM", "GetModSettingBool", ["Beacon_Id", "bUnread:General"])])));
        Bytes(sb, "mods/Ledger Menu/Scripts/TestLedgerMenu.pex", Pex("TestLedgerMenu", "SKI_ConfigBase", ("OnPageReset", [])));
        Bytes(sb, "mods/Ledger Menu/Scripts/SKI_ConfigBase.pex", File.ReadAllBytes(Path.Combine(Fixtures.Dir, "SKI_ConfigBase.pex")));
        var dir = Path.Combine(sb.Ws, "cache", "decompiled", "TestLedgerMenu", "h1");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "TestLedgerMenu.psc"), LedgerSource);
        Json.Write(sb.State("menus.json"), new List<DecompiledMenu> { new("Ledger Menu", "TestLedgerMenu", "h1", PscMenuParser.Parse(LedgerSource, "TestLedgerMenu", s => s)!) });
        Refresh(sb);
        return sb;
    }

    private static void Refresh(Sandbox sb)
    {
        foreach (var step in new[] { new[] { "extract" }, ["sheet"], ["settings", "page"] })
        {
            var (code, text) = sb.Run(step);
            Assert.Equal(0, code, string.Join(' ', step) + ": " + text);
        }
    }

    private static void With(Action<Sandbox> test, Action<Dictionary<string, string>>? more = null)
    {
        var before = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => new HashSet<string>();
        try { using var sb = Make(more); test(sb); }
        finally { Concord.Cli.Program.RunningNow = before; }
    }

    private static string S(JsonNode? n) => n?.ToString() ?? "";
    private static JsonNode Answer(string text) => JsonNode.Parse(text[text.IndexOf('{')..(text.LastIndexOf('}') + 1)])!;
    private static JsonNode Page(Sandbox sb) => JsonNode.Parse(File.ReadAllText(sb.State("settings-page.json")))!;

    private sealed record Row(string Id, string Label, string Mark, string Route, string Why, string File, string Key, string? Value, string? Default, int State, string? Press);

    private static List<Row> Rows(Sandbox sb)
    {
        var p = Page(sb);
        string T(JsonNode? i) => (int)i! < 0 ? "" : S(p["texts"]![(int)i!]);
        return p["rows"]!.AsArray().Select(r => (r: r!, at: p["places"]![(int)r![5]!]!)).Select(x =>
            new Row(S(x.r[0]), S(x.r[2]), S(x.at["mark"]), S(x.at["route"]), S(x.at["why"]), T(x.r[6]), S(x.r[7]), (string?)x.r[8], (string?)x.r[9], (int)x.r[11]!, (string?)x.at["press"])).ToList();
    }

    private static Row Find(Sandbox sb, string part)
    {
        var all = Rows(sb);
        return all.FirstOrDefault(r => r.Id.Equals(part, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(r => r.Id.Contains(part, StringComparison.OrdinalIgnoreCase) || r.Label == part)
            ?? throw new AssertException($"no setting {part} in " + string.Join(", ", all.Select(r => r.Id)));
    }

    private static string Ours(Sandbox sb, string rel) => Path.Combine(sb.Root, "mods", Mod, rel);
    private static string Theirs(Sandbox sb, string rel) => Path.Combine(sb.Root, "mods", rel);

    private static JsonNode Preview(Sandbox sb, string id, string value)
    {
        var (code, text) = sb.Run("settings", "change", id, "--value", value, "--json");
        Assert.Equal(0, code, $"preview {id}: {text}");
        return Answer(text)["preview"]!;
    }

    private static JsonNode Change(Sandbox sb, string id, string value)
    {
        Assert.Null(Preview(sb, id, value)["refusal"], $"no refusal for {id}");
        var (code, text) = sb.Run("settings", "change", id, "--value", value, "--apply", "--json");
        Assert.Equal(0, code, $"apply {id}: {text}");
        return Answer(text);
    }

    private static string Refused(Sandbox sb, string id, string value)
    {
        var p = Preview(sb, id, value);
        var why = S(p["refusal"]);
        Assert.True(why.Length > 0, $"{id} = {value} is refused: {p.ToJsonString()}");
        Assert.True(sb.Run("settings", "change", id, "--value", value, "--apply").Code != 0, "and not written either");
        return why;
    }

    private static void TurnOn(Sandbox sb)
    {
        var f = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(f, $"+{Mod}\n" + File.ReadAllText(f));
    }

    // ------------------------------------------------------------------ the page
    [Test]
    public static void Every_kind_of_setting_has_its_mark() => With(sb =>
    {
        void Is(string id, string mark, string route, string? value) { var r = Find(sb, id); Assert.Equal($"{mark} {route} {value}", $"{r.Mark} {r.Route} {r.Value}", id + ": " + r.Why); }
        Is(Rain, "here", "skse-config", "1.5");
        Is("orchard.json#trees.growth_days", "here", "skse-config", "7");
        Is("#Main.sNotRead", "file", "none", "abc");
        Is("#Main.iUnproven", "file", "none", "5");
        Is(Beacon, "here", "mcm-helper-ini", "1");
        Is("bUnread:General", "file", "none", "0");
        Is("bInSave", "helper", "save", null);
        var curfew = Find(sb, "Curfew hour");
        Assert.Equal("import import 1", $"{curfew.Mark} {curfew.Route} {curfew.Value}", curfew.Why);
        Assert.Contains("Import settings", curfew.Press ?? "", "it names the button");
        Assert.Equal("helper", Find(sb, "Unsaved thing").Mark, "the import does not read this one");
        Assert.Equal(SettingsPage.Line, Find(sb, "Import settings").State & SettingsPage.Line, "a button is no setting");
    });

    /// <summary>0.2.3: 876 help texts of a big list showed the two signs a menu writes for a line break.</summary>
    [Test]
    public static void A_menus_line_break_is_one_and_a_path_stays() => With(sb =>
    {
        var help = Page(sb)["more"]!.AsObject().Select(m => S(m.Value![0])).ToList();
        Assert.True(help.Contains("Lights the beacon.\nDefault: on"), "a line break: " + string.Join(" | ", help));
        Assert.True(help.Any(h => h.Contains(@"meshes\new\rain.nif")), "a folder's name in a file's note is no line break: " + string.Join(" | ", help));
    }, m =>
    {
        m["mods/Beacon/MCM/Config/Beacon_Id/config.json"] = Menu("Beacon_Id", Toggle("bBeaconOn:General", "Beacon on", "ModSettingBool").Replace("\"type\"", "\"help\":\"Lights the beacon.\\\\nDefault: on\",\"type\""));
        m["mods/Rainfall/SKSE/Plugins/Rainfall.ini"] = "[Main]\n; uses meshes\\new\\rain.nif\nfRainRate = 1.5\n";
    });

    [Test]
    public static void A_change_that_cannot_be_recorded_is_not_written() => With(sb =>
    {
        sb.Run("settings", "change", Rain, "--value", "3");
        var (code, text) = sb.Run("settings", "change", Rain, "--value", "3", "--apply", "--source", "nobody");
        Assert.True(code != 0 && text.Contains("nothing written"), text);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "no copy of the file without an undo");
    });

    [Test]
    public static void A_password_is_never_in_the_page_nor_changed() => With(sb =>
    {
        var r = Find(sb, "#Login.sApiKey");
        Assert.True(r.Value == null && r.Default == null && r.State == SettingsPage.Secret, r.ToString());
        Assert.Equal("file none", $"{r.Mark} {r.Route}", "not marked as one to change");
        void Clean(string file) { var t = File.ReadAllText(sb.State(file)); Assert.False(t.Contains("sk-1234567890") || t.Contains("hunter-two"), "not in " + file); }
        Clean("settings-page.json");
        Clean("settings-known.json");
        Assert.Equal(SettingsPage.Secret, Find(sb, "#Login.sPassword").State, "a password by its name");
        Assert.Equal("1", Find(sb, "#Login.bUseToken").Value, "a switch is none");
        foreach (var id in new[] { r.Id, "config:skse/plugins/rainfall.ini#Login.sPassword" })
        {
            Refused(sb, id, "other");
            var said = sb.Run("settings", "change", id, "--value", "other", "--json").Text;
            Assert.False(said.Contains("sk-1234567890") || said.Contains("hunter-two"), "nor in a preview");
        }
        Assert.Equal(0, sb.Run("settings", "export").Code, "export");
        Clean("my-settings.json");
    });

    /// <summary>The setting was empty and its name gives nothing away: the refusal of the new key said the key.</summary>
    [Test]
    public static void A_key_typed_for_an_empty_setting_is_refused_without_saying_it() => With(sb =>
    {
        const string typed = "0a1b2c3d4e5f6a7b8c9d", id = "config:skse/plugins/change.ini#Main.sUserToken";
        sb.Write("mods/Rainfall/SKSE/Plugins/change.ini", "[Main]\nsUserToken=\nbOn=1\n");
        Refresh(sb);
        Refused(sb, id, typed);
        foreach (var more in new[] { Array.Empty<string>(), ["--json"], ["--apply"], ["--apply", "--json"] })
            Assert.False(sb.Run(["settings", "change", id, "--value", typed, .. more]).Text.Contains(typed), "not said: " + string.Join(" ", more));
    });

    /// <summary>A key pasted in by hand after the page was made, the one of a friend's file, one the author left in the
    /// shipped file, an old one in a menu dump, and one built into a DLL.</summary>
    [Test]
    public static void Keys_of_others_and_keys_that_come_later_are_hidden() => With(sb =>
    {
        const string later = "0a1b2c3d4e5f6a7b8c9d0e1f2a", friends = "friend-made-up-9", authors = "sk-" + "madeup0123456789abcdef", old = "old-made-up-1", fresh = "new-made-up-2";
        void Clean(string file, string s) => Assert.False(File.ReadAllText(sb.State(file)).Contains(s), $"{s} in {file}");
        const string rel = "mods/Rainfall/SKSE/Plugins/Rainfall.ini";
        sb.Write(rel, $"[Main]\nfRainRate = 1.1\nsVoiceService={authors}\nelevenLabsKey=\n");
        Refresh(sb);
        Clean("settings-page.json", authors);
        sb.Write(rel, $"[Main]\nfRainRate = 1.1\nsVoiceService={authors}\nelevenLabsKey={later}\n");
        var said = Change(sb, Rain, "2").ToJsonString();
        Assert.False(said.Contains(later), said);
        Clean("settings-page.json", later);

        var theirs = Path.Combine(sb.Root, "friend", "Rainfall.ini");
        sb.Write("friend/Rainfall.ini", $"[Main]\nfRainRate = 3\nllm.api_key={friends}\nelevenLabsKey={friends}\n");
        var (_, text) = sb.Run("settings", "compare", "--file", theirs);
        Assert.False(text.Contains(friends), text);
        Clean("settings-compare.json", friends);

        string Dump(string v) => $$"""{"action": "dump", "dry_run": false, "complete": true, "mods": [{"name": "Full", "script": "Full_MCM", "mcm_id": "full", "pages": [{"page": "", "name": "", "options": [{"label": "Your password", "type": "input", "value": "{{v}}"}, {"label": "Name", "type": "input", "value": "{{v.Length}}x"}]}]}]}""";
        sb.Write("old.json", Dump(old));
        sb.Write("new.json", Dump(fresh + "3"));
        var diff = sb.Run("live", "diff", Path.Combine(sb.Root, "old.json"), Path.Combine(sb.Root, "new.json"), "--out", Path.Combine(sb.Root, "back.json"));
        Assert.Contains("13x", diff.Text, "the other field is compared");
        var back = Path.Combine(sb.Root, "back.json");
        foreach (var s in new[] { old, fresh }) Assert.False(diff.Text.Contains(s) || File.Exists(back) && File.ReadAllText(back).Contains(s), diff.Text);

        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.dll", $"\0plain text\0{authors}\0");
        var strings = sb.Run("strings", "Rainfall", "--all").Text;
        Assert.True(strings.Contains("plain text") && !strings.Contains(authors), strings);
    });

    [Test]
    public static void Two_dlls_or_a_script_that_know_a_setting_too_leave_it_unproven() => With(sb =>
    {
        Assert.Equal("file", Find(sb, "#Main.fRainRate").Mark, "another file of the same DLL holds it as well");
        Assert.Equal("here", Find(sb, "#Main.bThunder").Mark, "the other line is clear");
    }, m =>
    {
        m["mods/Rainfall/SKSE/Plugins/Rainfall.dll"] = "\0Data/SKSE/Plugins/Rainfall.ini\0Data/SKSE/Plugins/RainfallUser.ini\0fRainRate\0bThunder\0";
        m["mods/Rainfall/SKSE/Plugins/RainfallUser.ini"] = "[Main]\nfRainRate=2\n";
    });

    [Test]
    public static void The_page_shows_what_the_helper_read_in_the_game() => With(sb =>
    {
        Directory.CreateDirectory(sb.State("live"));
        File.WriteAllText(Path.Combine(sb.State("live"), "a.json"), """{"action":"dump","mods":[{"script":"TestLedgerMenu","name":"Ledger","pages":[{"page":"Rules","options":[{"state":"UnsavedST","label":"Unsaved thing","type":"slider","value":42}]}]}]}""");
        Assert.Equal(0, sb.Run("settings", "page").Code, "page");
        Assert.Equal("42", Find(sb, "Unsaved thing").Value, "the value of the running game");
        File.WriteAllText(Path.Combine(sb.State("live"), "b.json"), "{ broken");
        Assert.Equal(0, sb.Run("settings", "page").Code, "a broken answer is skipped");
    });

    // ------------------------------------------------------------------ change
    [Test]
    public static void One_value_changes_and_every_other_byte_stays() => With(sb =>
    {
        var old = File.ReadAllText(Theirs(sb, "Rainfall/SKSE/Plugins/Rainfall.ini"));
        var p = Preview(sb, Rain, "2");
        Assert.Equal("1.5 2.0", $"{p["from"]} {p["new_value"]}", "preview: the way the file writes numbers");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "a preview writes nothing");
        var a = Change(sb, Rain, "2");
        Assert.Equal(old.Replace("= 1.5   ;", $"= {a["change"]!["new_value"]}   ;"), File.ReadAllText(Ours(sb, "SKSE/Plugins/Rainfall.ini")), "one value, nothing else");
        Assert.Equal(old, File.ReadAllText(Theirs(sb, "Rainfall/SKSE/Plugins/Rainfall.ini")), "the mod's own file is as it was");
        var last = Ledger.Read(Ledger.FileFor(sb.Ws)).Last();
        Assert.Equal(S(a["change"]!["ledger_id"]), last.Id, "History has it");
        var r = Find(sb, Rain);
        Assert.True((r.State & SettingsPage.Waits) != 0, "the mod is off: it waits");
        Assert.Equal(1, Page(sb)["changes"]!.AsArray().Count, "the page lists it");
        TurnOn(sb);
        Assert.Equal(0, sb.Run("settings", "page").Code, "page");
        r = Find(sb, Rain);
        Assert.True(SettingPatch.Same(r.Value, "2") && r.State == 0, "it counts now: " + r);
        // json next to it, in the same mod
        Change(sb, "config:skse/plugins/orchard.json#trees.growth_days", "9");
        Assert.Equal(File.ReadAllText(Theirs(sb, "Orchard/SKSE/Plugins/Orchard.json")).Replace("7", "9"), File.ReadAllText(Ours(sb, "SKSE/Plugins/Orchard.json")), "json");
    });

    [Test]
    public static void An_mcm_helper_setting_goes_into_the_file_the_menu_saves() => With(sb =>
    {
        Change(sb, Beacon, "0");
        var text = File.ReadAllText(Ours(sb, "MCM/Settings/Beacon_Id.ini"));
        Assert.Contains("[General]", text, "section");
        Assert.Contains("bBeaconOn", text, "the setting");
        Assert.False(text.Contains("bUnread"), "only this one");
        // the menu saves its own copy in Overwrite: undoing Concord's change does not bring a value back in the game
        sb.Write("overwrite/MCM/Settings/Beacon_Id.ini", "[General]\nbBeaconOn=1\n");
        Assert.Equal(0, sb.Run("extract").Code, "extract");
        var id = Page(sb)["changes"]!.AsArray()[0]!["id"]!.ToString();
        var said = sb.Run("settings", "undo", id).Text;
        Assert.True(said.Contains("That copy counts") && !said.Contains("old value counts"), said);
    });

    [Test]
    public static void A_choice_not_set_yet_is_written_the_way_the_mod_keeps_it() => With(sb =>
    {
        const string id = "mcmhelper:Lantern_Id Shown|";
        // a quest script that asks for all of them while the game runs
        string[] whole = ["iBurn", "iStep", "iOther", "iLast"];
        Bytes(sb, "mods/Lantern/Scripts/TestLanternQuest.pex", Pex("TestLanternQuest", "Quest",
            ("OnUpdate", [.. whole.Select(k => ("MCM", "GetModSettingInt", new[] { "Lantern_Id", k + ":General" })), ("MCM", "GetModSettingString", ["Lantern_Id", "sOil:General"]), ("MCM", "GetModSettingBool", ["Lantern_Id", "bLit:General"])])));
        Refresh(sb);
        string Written(string key) => File.ReadAllLines(Ours(sb, "MCM/Settings/Lantern_Id.ini")).Single(l => l.StartsWith(key)).Replace(" ", "");
        // MCM Helper keeps an enum and a stepper by number, a menu by its text, a toggle as 1 or 0
        Change(sb, id + "iBurn:General", "long");
        Assert.Equal("iBurn=1", Written("iBurn"), "an enum by its name");
        Change(sb, id + "iStep:General", "Bright");
        Assert.Equal("iStep=2", Written("iStep"), "a stepper by its name");
        Change(sb, id + "iOther:General", "2");
        Assert.Equal("iOther=2", Written("iOther"), "by its number");
        Change(sb, id + "sOil:General", "whale");
        Assert.Equal("sOil=Whale", Written("sOil"), "a menu keeps the text, as its list spells it");
        Change(sb, id + "bLit:General", "on");
        Assert.Equal("bLit=1", Written("bLit"), "a toggle");
        foreach (var bad in new[] { "Longest", "3", "-1" })
            Assert.Contains("is not one of the choices", S(Preview(sb, id + "iLast:General", bad)["refusal"]), bad);
    }, m =>
    {
        string Pick(string key, string type, string source, params string[] names) =>
            $"{{\"id\":\"{key}:General\",\"text\":\"{key}\",\"type\":\"{type}\",\"valueOptions\":{{\"sourceType\":\"{source}\",\"options\":[\"{string.Join("\",\"", names)}\"]}}}}";
        m["mods/Lantern/MCM/Config/Lantern_Id/config.json"] = Menu("Lantern_Id", Pick("iBurn", "enum", "ModSettingInt", "Short", "Long", "Endless"), Pick("iStep", "stepper", "ModSettingInt", "Dim", "Normal", "Bright"),
            Pick("iOther", "enum", "ModSettingInt", "Short", "Long", "Endless"), Pick("iLast", "enum", "ModSettingInt", "Short", "Long", "Endless"), Pick("sOil", "menu", "ModSettingString", "Olive", "Whale"), Toggle("bLit:General", "Lit", "ModSettingBool"));
    });

    [Test]
    public static void An_import_file_is_changed_and_the_button_named() => With(sb =>
    {
        var id = Find(sb, "Tax").Id;
        var (code, text) = sb.Run("settings", "change", id, "--value", "8");
        Assert.Equal(0, code, text);
        Assert.Contains("press", text, "what to do in the game");
        Assert.Contains("every value in the file", text, "the import takes over all of it");
        var a = Change(sb, id, "8");
        Assert.Contains("Import settings", S(a["change"]!["press"]), "the button");
        Assert.Equal(File.ReadAllText(Theirs(sb, "Ledger Menu/SKSE/Plugins/StorageUtilData/Ledger/Settings.json")).Replace("5", "8"), File.ReadAllText(Ours(sb, "SKSE/Plugins/StorageUtilData/Ledger/Settings.json")), "one number");
    });

    [Test]
    public static void What_cannot_be_changed_says_why() => With(sb =>
    {
        Assert.Contains("save", Refused(sb, Find(sb, "bInSave").Id, "1"), "in the save");
        Assert.Contains("DLL", Refused(sb, Find(sb, "#Main.sNotRead").Id, "x"), "not proven");
        Assert.Contains("already", Refused(sb, Rain, "1.50"), "the same number");
        Refused(sb, Rain, "wet");
        Refused(sb, Find(sb, "growth_days").Id, "\"a\": 1");
        Assert.Contains("no setting", sb.Run("settings", "change", "config:none#x", "--value", "1").Text, "an unknown id");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "nothing was written");
    });

    [Test]
    public static void Nothing_is_written_without_its_own_preview_or_while_MO2_runs() => With(sb =>
    {
        Assert.Contains("preview", sb.Run("settings", "change", Rain, "--value", "3", "--apply").Text, "no preview yet");
        Preview(sb, Rain, "3");
        Assert.True(sb.Run("settings", "change", Rain, "--value", "4", "--apply").Code != 0, "another value than the one previewed");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 1.7\n");
        Assert.Contains("changed since the preview", sb.Run("settings", "change", Rain, "--value", "3", "--apply").Text, "the file changed");
        Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
        Assert.True(sb.Run("settings", "change", Rain, "--value", "3", "--apply").Code != 0, "MO2 is open");
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "nothing was written");
    });

    [Test]
    public static void A_file_in_overwrite_is_changed_there_with_a_copy_and_comes_back() => With(sb =>
    {
        sb.Write("overwrite/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 3.5\nbThunder=0\n");
        Assert.Equal(0, sb.Run("settings", "page").Code, "page");
        var file = Path.Combine(sb.Root, "overwrite", "SKSE", "Plugins", "Rainfall.ini");
        var before = File.ReadAllBytes(file);
        var a = Change(sb, Rain, "4.5");
        Assert.Equal("overwrite", S(a["change"]!["where"]), "in place");
        Assert.Contains("4.5", File.ReadAllText(file), "changed there");
        Assert.True(File.ReadAllBytes(S(a["change"]!["backup"])).AsSpan().SequenceEqual(before), "the copy is the old file");
        Assert.Equal(0, sb.Run("settings", "undo", S(a["id"]), "--apply").Code, "undo");
        Assert.True(File.ReadAllBytes(file).AsSpan().SequenceEqual(before), "byte for byte");
    });

    [Test]
    public static void A_change_made_by_hand_in_Concords_copy_stays() => With(sb =>
    {
        TurnOn(sb);
        var id = S(Change(sb, Rain, "2")["id"]);
        var ours = Ours(sb, "SKSE/Plugins/Rainfall.ini");
        File.WriteAllText(ours, File.ReadAllText(ours).Replace("sNotRead=abc", "sNotRead=mine"));
        Assert.Contains("by hand", S(Preview(sb, "config:skse/plugins/rainfall.ini#Main.bThunder", "0")["notes"]![0]), "it says so");
        Change(sb, "config:skse/plugins/rainfall.ini#Main.bThunder", "0");
        var text = File.ReadAllText(ours);
        Assert.True(text.Contains("sNotRead=mine") && text.Contains("bThunder=0"), text);
        Assert.Equal(0, sb.Run("settings", "undo", id, "--apply").Code, "undo of the first");
        text = File.ReadAllText(ours);
        Assert.True(text.Contains("sNotRead=mine") && text.Contains("1.5") && text.Contains("bThunder=0"), text);
        // changed by hand once more: that value is not Concord's to take back
        File.WriteAllText(ours, text.Replace("bThunder=0", "bThunder=1"));
        var last = S(Page(sb)["changes"]!.AsArray().First(c => S(c!["key"]) == "Main.bThunder")!["id"]);
        Assert.Contains("changed again since", sb.Run("settings", "undo", last, "--apply").Text, "refused");
    });

    [Test]
    public static void A_game_ini_is_changed_in_place_with_a_copy_and_undone() => With(sb =>
    {
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        sb.Write("profiles/Test/Skyrim.ini", "[Display]\r\nfShadowDistance=3000\r\n; mine\r\n[General]\r\nsLanguage=ENGLISH\r\n");
        Refresh(sb);
        var r = Find(sb, "gameini:Skyrim.ini#Display.fShadowDistance");
        Assert.Equal("here game-ini", $"{r.Mark} {r.Route}", r.Why);
        var file = Path.Combine(sb.Root, "profiles", "Test", "Skyrim.ini");
        var before = File.ReadAllText(file);
        var a = Change(sb, r.Id, "4000");
        Assert.Equal(before.Replace("3000", S(a["change"]!["new_value"])), File.ReadAllText(file), "one value");
        Assert.Equal(before, File.ReadAllText(S(a["change"]!["backup"])), "the copy");
        Assert.Equal(0, sb.Run("settings", "undo", S(a["id"]), "--apply").Code, "undo");
        Assert.Equal(before, File.ReadAllText(file), "as it was");
    });

    /// <summary>The section where the game keeps the account also holds the switch players turn off against the message about Creations.</summary>
    [Test]
    public static void The_switch_of_the_Creations_platform_is_a_setting_and_the_account_beside_it_is_not() => With(sb =>
    {
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        sb.Write("profiles/Test/SkyrimPrefs.ini", "[Bethesda.net]\r\nbEnablePlatform=1\r\nuAccountNumber=4071822936\r\nsPersona=Made Up Name\r\nbOdd=4071822936\r\n");
        Refresh(sb);
        var r = Find(sb, "gameini:SkyrimPrefs.ini#Bethesda.net.bEnablePlatform");
        Assert.Equal("1 here game-ini", $"{r.Value} {r.Mark} {r.Route}", r.Why);
        var file = Path.Combine(sb.Root, "profiles", "Test", "SkyrimPrefs.ini");
        var before = File.ReadAllText(file);
        Change(sb, r.Id, "0");
        Assert.Equal(before.Replace("bEnablePlatform=1", "bEnablePlatform=0"), File.ReadAllText(file), "turned off, and nothing else");
        Refresh(sb);
        Assert.Equal("0", Find(sb, r.Id).Value, "read again");
        var shown = sb.Run("report", "gameini").Text + sb.Run("settings", "find", "Bethesda").Text + string.Concat(Directory.GetFiles(Path.Combine(sb.Ws, "state"), "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.False(shown.Contains("4071822936") || shown.Contains("Made Up Name"), "the account");
        // a sheet of an older Concord holds them as they are
        SettingRow Kept(string key, string value) => new($"gameini:SkyrimPrefs.ini#Bethesda.net.{key}", "Skyrim INIs (profile)", "gameini", "SkyrimPrefs.ini", "x", "Bethesda.net", null, key, null, 0, null, "value", null, null, null, null, null, null,
            "SkyrimPrefs.ini", "Bethesda.net." + key, value, "SkyrimPrefs.ini", value, "SkyrimPrefs.ini", null, null);
        var old = Sheets.Covered(new SheetFile("Skyrim INIs (profile)", "2026-12-20", 3, 0, 0, [Kept("bEnablePlatform", "0"), Kept("uAccountNumber", "4071822936"), Kept("sPersona", "Made Up Name")], "0.2.4")).Settings;
        Assert.Equal("0 0, <secret> <secret>, <secret> <secret>", string.Join(", ", old.Select(o => $"{o.Live} {o.User}")), "covered the same way");
    });

    /// <summary>'settings set' shows two lines on each side of a change, on the screen and in CHANGES.md. In SkyrimPrefs.ini they can be the account.</summary>
    [Test]
    public static void A_staged_change_beside_the_account_shows_none_of_its_numbers() => With(sb =>
    {
        sb.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        const string prefs = "[Display]\r\nfGamma=1.0\r\n[Bethesda.net]\r\nuPersistentUuid0=4071822936\r\nuPersistentUuid1=12\r\nbEnablePlatform=1\r\nsPersona=Made Up Name\r\n;uOldNumber=3344556677\r\n[General]\r\nfNext=5.5\r\n";
        sb.Write("profiles/Test/SkyrimPrefs.ini", prefs);
        var said = "";
        foreach (var (key, value) in new[] { ("Bethesda.net.bEnablePlatform", "0"), ("Display.fGamma", "1.2"), ("General.fNext", "6.5"), ("Bethesda.net.uPersistentUuid1", "13") })
        {
            var (code, text) = sb.Run("settings", "set", key, value, "--source", "gameini");
            Assert.Equal(0, code, key + ": " + text);
            said += text;
        }
        var staged = Directory.GetFiles(Path.Combine(sb.Ws, "staging", "settings-set"), "*", SearchOption.AllDirectories);
        said += File.ReadAllText(staged.Single(f => Path.GetFileName(f) == "CHANGES.md"));
        foreach (var number in new[] { "4071822936", "uPersistentUuid1=1", "Made Up Name", "3344556677", "12 -> 13" }) Assert.False(said.Contains(number), number + ": " + said);
        foreach (var part in new[] { "-bEnablePlatform=1", "+bEnablePlatform=0", "uPersistentUuid0=<secret>", "sPersona=<secret>", "-fGamma=1.0", "+fGamma=1.2", "+fNext=6.5" }) Assert.Contains(part, said, "the change, and what stands beside it");
        Assert.Equal(prefs.Replace("bEnablePlatform=1", "bEnablePlatform=0").Replace("fGamma=1.0", "fGamma=1.2").Replace("fNext=5.5", "fNext=6.5").Replace("Uuid1=12", "Uuid1=13"),
            File.ReadAllText(staged.Single(f => Path.GetFileName(f) == "SkyrimPrefs.ini")), "the staged file itself is whole");
        // the game writes a new number into the file, then something else is set: the note about it names no number
        sb.Write("profiles/Test/SkyrimPrefs.ini", prefs.Replace("Uuid1=12", "Uuid1=4071822937"));
        var (again, after) = sb.Run("settings", "set", "Display.fGamma", "1.3", "--source", "gameini");
        Assert.Equal(0, again, after);
        Assert.Contains("uPersistentUuid1 was changed in the file", after, "it is said that the other value stays");
        foreach (var number in new[] { "4071822937", "earlier 13" }) Assert.False(after.Contains(number), number + ": " + after);
    });

    // ------------------------------------------------------------------ undo, update
    [Test]
    public static void Undo_takes_back_one_change_and_the_last_one_the_mod() => With(sb =>
    {
        TurnOn(sb);
        var a = S(Change(sb, Rain, "2")["id"]);
        var b = S(Change(sb, "config:skse/plugins/rainfall.ini#Main.bThunder", "0")["id"]);
        var c = S(Change(sb, Rain, "3")["id"]);
        Assert.Contains($"undo {c} first", sb.Run("settings", "undo", a, "--apply").Text, "the later one first");
        Assert.Equal(0, sb.Run("settings", "undo", c).Code, "a preview");
        Assert.True(SettingPatch.Same(Find(sb, Rain).Value, "3"), "changes nothing");
        foreach (var id in new[] { c, a })
        {
            var (code, text) = sb.Run("settings", "undo", id, "--apply");
            Assert.Equal(0, code, text);
        }
        Assert.True(SettingPatch.Same(Find(sb, Rain).Value, "1.5"), "the first value again");
        Assert.True(File.Exists(Ours(sb, "SKSE/Plugins/Rainfall.ini")), "the other change stays");
        // the last one turns the mod off first, through MO2's lists: with a lock of this test, never a real one
        var mine = Path.Combine(sb.Root, "test.lock");
        var (last, said) = sb.Run("settings", "undo", b, "--apply", "--lock", mine, "--holder", "test");
        Assert.Equal(0, last, said);
        Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", Mod)), "the mod is gone");
        Assert.Equal(3, Ledger.Read(Ledger.FileFor(sb.Ws)).Count(e => e.What.StartsWith("undo setting", StringComparison.Ordinal)), "each undo is in History");
        Assert.True(sb.Run("settings", "undo", b, "--apply").Code != 0, "not twice");
    });

    [Test]
    public static void After_a_mods_update_the_change_is_made_again() => With(sb =>
    {
        TurnOn(sb);
        Change(sb, Rain, "2");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 1.1\nbNew=1\n");
        var stale = Answer(sb.Run("settings", "changes", "--json").Text)["stale"]!.AsArray();
        Assert.True(stale.Count == 1 && (bool)stale[0]!["can_reapply"]!, stale.ToJsonString());
        Assert.Equal(0, sb.Run("settings", "reapply").Code, "a preview");
        Assert.False(File.ReadAllText(Ours(sb, "SKSE/Plugins/Rainfall.ini")).Contains("bNew"), "writes nothing");
        var (code, text) = sb.Run("settings", "reapply", "--apply");
        Assert.Equal(0, code, text);
        text = File.ReadAllText(Ours(sb, "SKSE/Plugins/Rainfall.ini"));
        Assert.True(text.Contains("bNew=1") && !text.Contains("1.1"), text);
        Assert.Equal(0, Answer(sb.Run("settings", "changes", "--json").Text)["stale"]!.AsArray().Count, "nothing stale");
    });

    [Test]
    public static void Files_made_again_before_one_failed_are_on_record() => With(sb =>
    {
        TurnOn(sb);
        Change(sb, Rain, "2");
        Change(sb, "config:skse/plugins/orchard.json#trees.growth_days", "9");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 1.1\nbNew=1\n");
        sb.Write("mods/Orchard/SKSE/Plugins/Orchard.json", "{ \"trees\": { \"growth_days\": 8, \"evergreen\": true }, \"fresh\": 1 }\n");
        var stale = Answer(sb.Run("settings", "changes", "--json").Text)["stale"]!.AsArray();
        Assert.Equal(2, stale.Count, stale.ToJsonString());
        var first = Ours(sb, S(stale[0]!["file"]));
        // another program holds the second one open
        using (new FileStream(Ours(sb, S(stale[1]!["file"])), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (code, text) = sb.Run("settings", "reapply", "--apply");
            Assert.True(code != 0 && text.Contains("1 other file(s) are done"), "says what is done: " + text);
        }
        Assert.True(File.ReadAllText(first).Contains("bNew") || File.ReadAllText(first).Contains("fresh"), "the first one is made again");
        Assert.Contains(Path.GetFileName(first), sb.Run("ledger").Text, "and in the ledger");
        Assert.Equal(0, sb.Run("settings", "reapply", "--apply").Code, "the rest afterwards");
    });

    [Test]
    public static void A_damaged_note_about_the_copies_stops_nothing_and_loses_nothing() => With(sb =>
    {
        TurnOn(sb);
        var id = S(Change(sb, Rain, "2")["id"]);
        File.WriteAllText(sb.State("setting-files.json"), "");
        var (code, text) = sb.Run("settings", "page");
        Assert.Equal(0, code, "the page: " + text);
        Change(sb, "config:skse/plugins/rainfall.ini#Main.bThunder", "0");
        text = File.ReadAllText(Ours(sb, "SKSE/Plugins/Rainfall.ini"));
        Assert.True(text.Contains("bThunder=0") && text.Contains("= 2"), text);
        Assert.Equal(0, sb.Run("settings", "undo", id, "--apply").Code, "undo of the first");
    });

    /// <summary>Review 24 Dec: a change whose record Concord cannot use was left out when the file was made again, so its value
    /// went back without a word; and the undo of the other change took the whole mod away.</summary>
    private static void Keeps_the_first(Func<string, string> bad, bool named) => With(sb =>
    {
        TurnOn(sb);
        var file = Ours(sb, "SKSE/Plugins/Rainfall.ini");
        var a = S(Change(sb, Rain, "2")["id"]);
        var record = Path.Combine(sb.State("setting-changes"), a + ".json");
        var whole = File.ReadAllText(record);
        File.WriteAllText(record, bad(whole));
        var b = S(Change(sb, Thunder, "0")["id"]);
        var text = File.ReadAllText(file);
        Assert.True(text.Contains("fRainRate = 2") && text.Contains("bThunder=0"), "the next change leaves the first one in: " + text);
        var (code, said, err) = sb.RunSplit("settings", "undo", b, "--apply");
        Assert.Equal(0, code, said + err);
        Assert.Equal(named, err.Contains("cannot be read", StringComparison.Ordinal) && err.Contains(a, StringComparison.Ordinal), "a damaged record is named: " + err);
        Assert.True(File.Exists(file), "the undo does not take the file with the other change away");
        text = File.ReadAllText(file);
        Assert.True(text.Contains("fRainRate = 2") && text.Contains("bThunder=1"), "only the second one goes back: " + text);
        File.WriteAllText(record, whole);
        Assert.Equal(0, sb.Run("settings", "undo", a, "--apply").Code, "with its record back the first one can be undone");
        Assert.True(SettingPatch.Same(Find(sb, Rain).Value, "1.5"), "the first value again");
    });

    [Test]
    public static void A_change_with_a_damaged_record_keeps_its_value() => Keeps_the_first(_ => "{ \"id\": \"cut", named: true);

    [Test]
    public static void A_change_made_before_the_MO2_folder_moved_keeps_its_value() => Keeps_the_first(whole => whole.Replace("mods", "moved"), named: false);

    /// <summary>The mod's update comes while a record is damaged: the file is not made again without that change.</summary>
    [Test]
    public static void A_new_version_is_not_taken_over_while_a_record_is_damaged() => With(sb =>
    {
        TurnOn(sb);
        var a = S(Change(sb, Rain, "2")["id"]);
        Change(sb, Thunder, "0");
        File.WriteAllText(Path.Combine(sb.State("setting-changes"), a + ".json"), "");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 1.1\nbThunder=1\nbNew=1\n");
        sb.Run("settings", "reapply", "--apply");
        Assert.Contains("fRainRate = 2", File.ReadAllText(Ours(sb, "SKSE/Plugins/Rainfall.ini")), "the first value is still there");
    });

    /// <summary>Review 24 Dec: the file was written, reading it back failed, and only the record of the change was taken away.</summary>
    [Test, System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void A_file_that_cannot_be_read_back_goes_away_again() => With(sb =>
    {
        TurnOn(sb);
        var dir = Directory.CreateDirectory(Path.Combine(sb.Root, "mods", Mod, "SKSE", "Plugins"));
        using var closed = NoReading.In(dir);
        Preview(sb, Rain, "2");
        var (code, text) = sb.Run("settings", "change", Rain, "--value", "2", "--apply");
        Assert.True(code != 0, text);
        Assert.False(File.Exists(Ours(sb, "SKSE/Plugins/Rainfall.ini")), "no file is left that no record names: " + text);
        Assert.Contains("nothing changed", text, "and it says so");
    });

    [Test]
    public static void A_change_that_is_made_is_never_told_as_failed_because_of_the_page() => With(sb =>
    {
        var page = sb.State("settings-page.json");
        // the window (or another program) reads the page's file at that moment
        Preview(sb, Rain, "2");
        using (File.Open(page, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var r = sb.Run("settings", "change", Rain, "--value", "2", "--apply", "--json");
            Assert.True(r.Code == 0, "made: " + r.Text);
        }
        // cut by a power loss
        File.WriteAllText(page, "");
        var none = sb.Run("settings", "export");
        Assert.Contains("settings page", none.Text, "says what to run");
        Assert.False(none.Text.Contains("bug in Concord"), "no bug report");
        Preview(sb, Rain, "3");
        var u = sb.Run("settings", "change", Rain, "--value", "3", "--apply", "--json");
        Assert.True(u.Code == 0, "made: " + u.Text);
    });

    [Test]
    public static void An_update_under_Concords_copy_is_told_once_the_copy_is_made_again() => With(sb =>
    {
        JsonArray Updates() => JsonNode.Parse(File.ReadAllText(sb.State("settings-updates.json")))!["updates"]!.AsArray();
        TurnOn(sb);
        Change(sb, Rain, "2");
        Refresh(sb);
        sb.Write("mods/Rainfall/meta.ini", "[General]\nversion=2.0.0.0\n");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 1.1\nbNew=1\n");
        Refresh(sb);
        Assert.Equal(0, Updates().Count, "the copy still hides the new file");
        Assert.Equal(0, sb.Run("settings", "reapply", "--apply").Code, "made again");
        Refresh(sb);
        var u = Updates();
        Assert.Equal(1, u.Count, u.ToJsonString());
        Assert.Equal("2.0.0.0", S(u[0]!["to"]), "the new version");
        Assert.True(u[0]!["gone"]!.AsArray().Any(g => S(g!["label"]) == "Main.bThunder"), u.ToJsonString());
    });

    // ------------------------------------------------------------------ side by side
    private static JsonNode Compare(Sandbox sb, string path)
    {
        var (code, text) = sb.Run("settings", "compare", "--file", path);
        Assert.Equal(0, code, text);
        return JsonNode.Parse(File.ReadAllText(sb.State("settings-compare.json")))!;
    }

    [Test]
    public static void Your_settings_go_out_as_one_file_and_come_back_equal() => With(sb =>
    {
        var file = Path.Combine(sb.Root, "mine.json");
        Assert.Equal(0, sb.Run("settings", "export", "--out", file).Code, "export");
        var text = File.ReadAllText(file);
        Assert.False(text.Contains("C:\\\\Somebody"), "no folder of this PC");
        var same = Compare(sb, file);
        Assert.Equal("export 0 0 0", $"{same["what"]} {same["different"]!.AsArray().Count} {same["only_yours_count"]} {same["only_theirs_count"]}", "all equal");
        // another author's: one value differs, one setting has another name there, one mod only they have
        var o = JsonNode.Parse(text)!;
        var rain = o["mods"]!.AsArray().First(m => S(m!["mod"]) == "Rainfall")!["settings"]!.AsArray();
        foreach (var r in rain)
            if (S(r![0]) == Rain) r[2] = "9";
            else if (S(r[0]).EndsWith("bThunder", StringComparison.Ordinal)) { r[0] = S(r[0]).Replace("bThunder", "bThunders"); r[1] = "bThunders"; }
        o["mods"]!.AsArray().Add(JsonNode.Parse("""{"mod":"Only Theirs","settings":[["config:x.ini#a.b","b","1"]]}"""));
        File.WriteAllText(file, o.ToJsonString());
        var d = Compare(sb, file);
        Assert.Equal($"[[\"{Rain}\",\"9\"]]", d["different"]!.ToJsonString(), "the one that differs");
        Assert.Equal("Only Theirs", string.Join(",", d["mods_only_theirs"]!.AsArray().Select(S)), "their mod");
        Assert.True(S(d["only_theirs"]![0]!["like_id"]).EndsWith("bThunder", StringComparison.Ordinal), "it looks renamed: " + d["only_theirs"]!.ToJsonString());
        // Concord never writes over something else
        File.WriteAllText(file, "{\"mine\":1}");
        Assert.True(sb.Run("settings", "export", "--out", file).Code != 0, "not over another file");
    }, m => m["mods/Orchard/SKSE/Plugins/Orchard.json"] = "{ \"growth_days\": 7, \"evergreen_folder\": \"C:\\\\Somebody\\\\Trees\" }");

    [Test]
    public static void One_file_or_a_folder_of_someone_else() => With(sb =>
    {
        sb.Write("given/rainfall.ini", "[Main]\nfRainRate=1.50\nbThunder=0\nbExtra=1\n");
        var one = Compare(sb, Path.Combine(sb.Root, "given", "rainfall.ini"));
        Assert.Equal("file 1 1 1", $"{one["what"]} {one["same"]} {one["different"]!.AsArray().Count} {one["only_theirs_count"]}", one.ToJsonString());
        sb.Write("list/mods/A/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate=7\n");
        sb.Write("list/mods/B/SKSE/Plugins/Orchard.json", "{ broken");
        sb.Write("list/mods/B/SKSE/Plugins/Unknown.ini", "[a]\nb=1\n");
        var all = Compare(sb, Path.Combine(sb.Root, "list"));
        Assert.Equal("folder 1 1", $"{all["what"]} {all["files"]!.AsArray().Count} {all["skipped"]!.AsArray().Count}", all.ToJsonString());
        sb.Write("list/mods/C/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate=8\n");
        Assert.Contains("found no settings file", sb.Run("settings", "compare", "--file", Path.Combine(sb.Root, "list")).Text, "two copies: nobody says which wins");
        Assert.Contains("No mod in your list", sb.Run("settings", "compare", "--file", Path.Combine(sb.Root, "list", "mods", "B", "SKSE", "Plugins", "Unknown.ini")).Text, "a file of no mod");
        Assert.True(sb.Run("settings", "compare", "--file", Path.Combine(sb.Root, "nothing.ini")).Code != 0, "no file");
    });

    [Test]
    public static void After_an_update_the_page_knows_what_is_gone_and_what_looks_renamed() => With(sb =>
    {
        JsonArray Updates() => JsonNode.Parse(File.ReadAllText(sb.State("settings-updates.json")))!["updates"]!.AsArray();
        Assert.Equal(0, Updates().Count, "the first page has nothing to compare with");
        // the game writes a new line into a file: no update
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRate = 1.5\nbThunder=1\n");
        Refresh(sb);
        Assert.Equal(0, Updates().Count, "same version: not an update");
        sb.Write("mods/Rainfall/meta.ini", "[General]\nversion=2.0.0.0\n");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRates = 1.5\nbSnow=1\n");
        Refresh(sb);
        var u = Updates();
        Assert.Equal(1, u.Count, u.ToJsonString());
        Assert.Equal("Rainfall 2.0.0.0", $"{u[0]!["mod"]} {u[0]!["to"]}", "which mod");
        var gone = u[0]!["gone"]!.AsArray();
        Assert.Equal("Main.bThunder:1:,Main.fRainRate:1.5:Main.fRainRates", string.Join(",", gone.Select(g => $"{g!["label"]}:{g["value"]}:{g["now_label"]}").Order(StringComparer.Ordinal)), "gone, with the old values");
        Assert.True(u[0]!["added"]!.AsArray().Any(x => S(x).EndsWith("bSnow", StringComparison.Ordinal)), "new");
        Refresh(sb);
        Assert.Equal(1, Updates().Count, "told once");
        // only the page is made again after another update: it waits for the list and the sheets
        sb.Write("mods/Rainfall/meta.ini", "[General]\nversion=3.0.0.0\n");
        sb.Write("mods/Rainfall/SKSE/Plugins/Rainfall.ini", "[Main]\nfRainRates = 1.5\n");
        Assert.Equal(0, sb.Run("settings", "page").Code, "the page alone");
        Assert.Equal(0, sb.Run("extract").Code, "the list alone");
        Assert.Equal(0, sb.Run("settings", "page").Code, "the page with old sheets");
        Assert.Equal(1, Updates().Count, "not told yet");
        Refresh(sb);
        Assert.Equal(2, Updates().Count, "told, not lost");
        // the mod is taken out: nothing to report
        Directory.Delete(Path.Combine(sb.Root, "mods", "Orchard"), true);
        var list = Path.Combine(sb.Root, "profiles", "Test", "modlist.txt");
        File.WriteAllText(list, File.ReadAllText(list).Replace("+Orchard\n", ""));
        Assert.Equal(0, sb.Run("inventory").Code, "inventory");
        Refresh(sb);
        Assert.Equal(2, Updates().Count, "a removed mod is no update");
    });

    /// <summary>The real list, 24 Dec: after the menus were read for the first time, the page told of 49 updates "8.0.2.3 to 8.0.2.3".</summary>
    [Test]
    public static void Reading_a_menu_better_is_no_update_of_the_mod()
    {
        var dir = Directory.CreateTempSubdirectory("concord-updates-").FullName;
        try
        {
            var day = new DateTime(2026, 12, 24, 12, 0, 0);
            var files = "f1";
            int Told(params string[] menu) => SettingsCompare.Updates(dir, menu.Select(x => new SettingOption($"mcm:Lantern|Main|{x}#0", "Lantern", x, null, "1", null, false, false)).ToList(),
                _ => "1.0", [], day = day.AddHours(1), null, _ => files).Count;
            Assert.Equal(0, Told("LanternColor", "LanternRange"), "the first page has nothing to compare with");
            Assert.Equal(0, Told("LanternColor", "Range of the light"), "the same files: Concord read the menu in another way");
            files = "f2";
            Assert.Equal(1, Told("LanternColor", "Brightness"), "other files, another menu: an update, also with the same version");
            // the menus are read for the first time while a file of the mod is another one too
            File.WriteAllText(Path.Combine(dir, "menus.json"), "{}");
            files = "f3";
            Assert.Equal(1, Told("Colour of the light", "How bright it is"), "read in another way than the last time: nothing new is told");
            files = "f4";
            Assert.Equal(2, Told("Colour of the light"), "and the next change counts again");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_value_left_in_a_menus_file_is_named() => With(sb =>
    {
        var left = JsonNode.Parse(File.ReadAllText(sb.State("settings-updates.json")))!["left_over"]!.AsArray();
        Assert.Equal("""["Beacon","mcm/settings/beacon_id.ini","General.bOldOne","1"]""", string.Join(";", left.Select(l => l!.ToJsonString())), "only the one the menu does not have");
    }, m => m["mods/Beacon/MCM/Settings/Beacon_Id.ini"] = "[General]\nbBeaconOn=0\nbOldOne=1\n");

    /// <summary>The id of the menu's text field gives nothing away, its label does.</summary>
    [Test]
    public static void A_text_field_that_only_its_label_calls_a_password_is_hidden_also_after_the_option_is_gone() => With(sb =>
    {
        const string mine = "hunter-two", shipped = "authors-word", config = "mods/Beacon/MCM/Config/Beacon_Id/config.json";
        foreach (var ask in new[] { "password", "sCode" })
        {
            var (code, text) = sb.Run("settings", "find", ask);
            Assert.Equal(0, code, text);
            Assert.True(text.Contains("sCode") && !text.Contains(mine) && !text.Contains(shipped), ask + ": " + text);
        }
        Assert.True(sb.Run("settings", "set", "sCode:General", "other-word").Code != 0, "nor set by its name");
        Clean(shipped);
        sb.Write(config, Menu("Beacon_Id", Toggle("bBeaconOn:General", "Beacon on", "ModSettingBool")));
        sb.Write("mods/Beacon/MCM/Config/Beacon_Id/settings.ini", "[General]\nbBeaconOn=1\n");
        Refresh(sb);
        Assert.Contains("General.sCode", File.ReadAllText(sb.State("settings-updates.json")), "the value nothing reads any more is named");
        Clean();
        Refresh(sb);
        Clean();

        void Clean(params string[] also)
        {
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(sb.State("x"))!, "*", SearchOption.AllDirectories))
                foreach (var s in (string[])[mine, .. also]) Assert.False(File.ReadAllText(f).Contains(s), $"{s} in {f}");
        }
    }, m =>
    {
        m["mods/Beacon/MCM/Settings/Beacon_Id.ini"] = "[General]\nbBeaconOn=0\nsCode=hunter-two\n";
        m["mods/Beacon/MCM/Config/Beacon_Id/settings.ini"] = "[General]\nbBeaconOn=1\nsCode=authors-word\n";
        m["mods/Beacon/MCM/Config/Beacon_Id/config.json"] = Menu("Beacon_Id", Toggle("bBeaconOn:General", "Beacon on", "ModSettingBool"), Toggle("sCode:General", "Your password", "ModSettingString").Replace("\"toggle\"", "\"input\""));
    });

    // ------------------------------------------------------------------ the parts
    [Test]
    public static void Numbered_settings_are_not_each_others_new_name()
    {
        static SettingOption O(string key) => new("x#" + key, "M", key, null, key, "1", false, false);
        Assert.Equal(0, SettingsCompare.Renamed([O("Main.fRate1")], [O("Main.fRate2")]).Count, "Rate1 is not Rate2");
        Assert.Equal(0, SettingsCompare.Renamed([O("Main.bSnow")], [O("Main.bThunder")]).Count, "two words");
        var r = SettingsCompare.Renamed([O("Main.fSpawnChance"), O("Main.fSpawnChances")], [O("Other.fSpawnChance")]);
        Assert.Equal("x#Main.fSpawnChance", string.Join(",", r.Keys), "the nearer one, once");
    }

    [Test]
    public static void A_menus_import_is_read_from_its_source()
    {
        var i = MenuImports.Of("Ledger Menu", PscMenuParser.Parse(LedgerSource, "TestLedgerMenu", s => s)!, LedgerSource);
        Assert.Equal(1, i.Count, "one import");
        Assert.Equal("jsonutil skse/plugins/storageutildata/ledger/settings.json 3 False False", $"{i[0].Format} {string.Join("|", i[0].Files)} {i[0].Keys.Count} {i[0].OnLoad} {i[0].KeepsMissing}", "the import");
        Assert.Contains("Import settings", i[0].Button ?? "", "its button");
    }

    [Test]
    public static void The_button_is_named_as_the_player_sees_it() => With(sb =>
    {
        var sheet = Directory.GetFiles(sb.State("sheets"), "*.json").Single(x => File.ReadAllText(x).Contains("Curfew hour"));
        var j = JsonNode.Parse(File.ReadAllText(sheet))!;
        foreach (var r in j["settings"]!.AsArray())
        {
            r!["menu_name"] = "The Ledger";
            r["live"] = "4";
            r["live_from"] = "MCM Memory 'Default' (host.userChange)";
        }
        File.WriteAllText(sheet, j.ToJsonString());
        Assert.Equal(0, sb.Run("settings", "page").Code, "the page");
        Assert.Equal("The Ledger > Rules > Import settings", Find(sb, "Curfew hour").Press ?? "", "the menu's name, not its script");
        var page = File.ReadAllText(sb.State("settings-page.json"));
        Assert.True(page.Contains("MCM Memory") && !page.Contains("host.userChange"), "where a value comes from, without MCM Memory's own word");

        var source = LedgerSource.Replace("a_page == \"Rules\"", "a_page == Pages[7]");
        var i = MenuImports.Of("Ledger Menu", PscMenuParser.Parse(source, "TestLedgerMenu", s => s)!, source);
        Assert.Equal("page 8 > Import settings", i[0].Button ?? "", "a page known only by its place");
    });

    private static MenuImport One(string body)
    {
        var source = LedgerSource[..LedgerSource.IndexOf("Function LoadAll()", StringComparison.Ordinal)] + body + LedgerSource[LedgerSource.IndexOf("State CurfewST", StringComparison.Ordinal)..];
        var i = MenuImports.Of("Ledger Menu", PscMenuParser.Parse(source, "TestLedgerMenu", s => s)!, source);
        Assert.Equal(1, i.Count, "one import in: " + body);
        return i[0];
    }

    [Test]
    public static void Fiss_mcm_helper_and_a_file_read_at_every_load_are_imports_too()
    {
        var f = One("""
                Function LoadAll()
                    FISSInterface fiss = FISSFactory.getFISS()
                    fiss.beginLoad("Ledger.xml")
                    Curfew = fiss.loadInt("curfew")
                    Tax = fiss.loadInt("tax")
                    Guards = fiss.loadInt("guards")
                    fiss.endLoad()
                EndFunction

            """);
        Assert.Equal("fiss skse/plugins/fiss/ledger.xml 3", $"{f.Format} {f.Files[0]} {f.Keys.Count}", "FISS");
        var m = One("""
                Function LoadAll()
                    Curfew = MCM.GetModSettingInt("Ledger", "iCurfew:Main")
                    Tax = MCM.GetModSettingInt("Ledger", "iTax:Main")
                    Guards = MCM.GetModSettingInt("Ledger", "iGuards:Main")
                EndFunction

            """);
        Assert.Equal("mcm mcm/settings/ledger.ini Main.iCurfew", $"{m.Format} {m.Files[0]} {m.Keys[0].Key}", "MCM Helper");
        var l = One("""
                Event OnGameReload()
                    LoadAll()
                EndEvent

                Function LoadAll()
                    Curfew = JsonUtil.GetIntValue("Ledger.json", "curfew", Curfew)
                    Tax = JsonUtil.GetIntValue("Ledger.json", "tax", Tax)
                    Guards = JsonUtil.GetIntValue("Ledger.json", "guards", Guards)
                EndFunction

            """);
        Assert.Equal("True True", $"{l.OnLoad} {l.KeepsMissing}", "read at each load; a missing value stays");
    }

    [Test]
    public static void Every_format_takes_one_value_and_keeps_the_rest()
    {
        foreach (var (rel, text, key, old, value) in new[]
        {
            ("a.toml", "# note\n[Main]\nrate = 1.5 # per hour\nname = \"x\"\n", "Main.rate", "1.5", "2.5"),
            ("a.yaml", "main:\n  rate: 5   # per hour\n  other: 5\n", "main.rate", "5", "6"),
            ("a.xml", "<fiss><Header><Version>1</Version></Header><Data><rate>5</rate><other>5</other></Data></fiss>", "rate", "5", "6"),
        })
        {
            var b = Encoding.UTF8.GetBytes(text);
            Assert.Equal(old, SettingPatch.Read(rel, b, key), rel);
            var at = text.IndexOf(old, text.IndexOf("rate", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Equal(text[..at] + value + text[(at + old.Length)..], Encoding.UTF8.GetString(SettingPatch.Set(rel, b, key, value)), rel);
        }
    }

    [Test]
    public static void Readable_text_of_a_dll_holds_both_kinds_of_letters()
    {
        var b = Encoding.Latin1.GetBytes("\u0001\u0002Rainfall.ini\0\u0003").Concat(Encoding.Unicode.GetBytes("Data\\SKSE\\Wide.ini")).Concat(new byte[] { 0, 0, 7 }).ToArray();
        var t = SettingHomes.Readable(b);
        Assert.Contains("rainfall.ini", t, "ASCII");
        Assert.Contains("skse/wide.ini", t, "UTF-16");
    }
}
