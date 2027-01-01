using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Cli;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Settings;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>A workspace an older Concord filled, with passwords under names that Concord did not hide: what this version reads
/// back from it says none of them, in old and in new answers, and its mods are read once more first.</summary>
public static class OlderConcordTests
{
    private const string Mod = "Full Mod", Before = "m1.16", Dir = "mods/Full Mod/SKSE/Plugins/FullMod";

    private static Dictionary<string, string> Files() => new()
    {
        [Dir + ".ini"] = "[Main]\n; was ini-old-made-up once, sUserPass = note-made-up\nsUserPass=ini-made-up\nsName=x\nfSpeed=1.5\n",
        [Dir + ".json"] = "{\n  \"server\": { \"userPass\": \"json-made-up\", \"port\": 80 },\n  \"rows\": { \"name\": \"sPassword\", \"value\": \"beside-made-up\" }\n}\n",
        [Dir + ".toml"] = "[server]\nuserPass = \"toml-made-up\"\nspeed = 1.5\n",
        [Dir + ".yaml"] = "server:\n  userPass: yaml-made-up\n  speed: 1.5\n",
        ["mods/Full Mod/SKSE/Plugins/FullMod.dll"] = "\0Data/SKSE/Plugins/FullMod.ini\0FullMod.json\0FullMod.toml\0FullMod.yaml\0sUserPass\0sName\0fSpeed\0",
        ["mods/Full Mod/MCM/Config/Full_Id/config.json"] = "{\"modName\": \"Full_Id\", \"displayName\": \"Full\", \"minMcmVersion\": 9, \"content\": [{\"id\": \"sUserPass:Main\", \"text\": \"Login\", \"type\": \"input\", \"valueOptions\": {\"sourceType\": \"ModSettingString\"}}]}",
        ["mods/Full Mod/MCM/Config/Full_Id/settings.ini"] = "[Main]\nsUserPass=mcm-made-up\n",
    };

    /// <summary>The stored readings as 0.2.4 left them: every value in clear and its version in them.</summary>
    private static Workspace Filled(Sandbox sb)
    {
        sb.FakeRecords();
        Assert.Equal(0, sb.Run("sheet").Code, "sheet");
        Assert.Equal(0, sb.Run("settings", "page").Code, "settings page");
        var ws = Workspace.Open(sb.Ws);
        Uncover(sb, ws);
        return ws;
    }

    private static string Clear(string text) => text.Replace(Secrets.Mask, "mcm-made-up");

    private static void Uncover(Sandbox sb, Workspace ws)
    {
        var clear = new Dictionary<string, List<ConfigKey>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(Path.Combine(ws.CatalogDir), "*.json", SearchOption.AllDirectories).Where(f => !f.EndsWith(".features.json")))
        {
            var cat = Json.Read<ModCatalog>(file)!;
            cat.ConcordVersion = Before;
            cat.Configs = cat.Configs.Select(c => Path.Combine(sb.Root, "mods", cat.Mod, c.Path) is var at && File.Exists(at)
                ? c with { Keys = clear[c.Path] = ConfigExtractor.Raw(Path.GetExtension(at), File.ReadAllText(at)) } : c).ToList();
            Json.Write(file, cat);
            File.WriteAllText(file, Clear(File.ReadAllText(file)));
        }
        foreach (var file in Directory.GetFiles(sb.State("sheets"), "*.json"))
        {
            var s = Json.Read<SheetFile>(file)!;
            string? Old(SettingRow r, string? v) => v == Secrets.Mask && r.File != null && clear.TryGetValue(r.File, out var l) && l.FirstOrDefault(x => x.Key == r.Key) is { } k ? k.Value : v;
            Json.Write(file, s with { BuiltBy = null, Settings = s.Settings.Select(r => r with { Default = Old(r, r.Default), Live = Old(r, r.Live), User = Old(r, r.User), Shipped = Old(r, r.Shipped) }).ToList() });
            File.WriteAllText(file, Clear(File.ReadAllText(file)));
        }
        var counts = Path.Combine(ws.CacheDir, "extract-counts.json");
        File.WriteAllText(counts, File.ReadAllText(counts).Replace($"\"{Extractor.Version}\"", $"\"{Before}\""));
        var page = sb.State(SettingsPage.FileName);
        File.WriteAllText(page, Clear(File.ReadAllText(page).Replace("\"schema\": 2", "\"schema\": 1").Replace("\"schema\":2", "\"schema\":1")));
        foreach (var what in new[] { "ini-made-up", "json-made-up", "beside-made-up", "toml-made-up", "yaml-made-up", "mcm-made-up" })
            Assert.True(Directory.GetFiles(ws.CatalogDir, "*.json", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains(what)), "the made-up old catalogs hold " + what);
        Assert.Contains("ini-made-up", File.ReadAllText(Path.Combine(sb.State("sheets"), Mod + ".json")), "and the old sheet");
    }

    private static string Sheet(Sandbox sb) => Path.Combine(sb.State("sheets"), Mod + ".json");

    private static void Quiet(string text, string what) => Assert.False(text.Contains("made-up"), $"{what} says a password: {text}");

    /// <summary>The files of the workspace that hold a password, with what they hold.</summary>
    private static Dictionary<string, string> Holding(Workspace ws) => Directory.EnumerateFiles(ws.Root, "*", SearchOption.AllDirectories)
        .Select(f => (f, t: File.ReadAllText(f))).Where(x => x.t.Contains("made-up")).ToDictionary(x => x.f, x => x.t);

    [Test]
    public static void Old_readings_of_the_mods_give_no_password_away()
    {
        using var sb = new Sandbox(Files());
        var ws = Filled(sb);
        var had = Holding(ws);
        foreach (var args in new string[][]
        {
            ["dossier", Mod], ["refs", "sUserPass"], ["refs", "ini-made"], ["settings", "find", "sUserPass"], ["settings", "find", "userPass", "--json", "--all-json"], ["deadkeys"], ["map", "draft", Mod], ["map", "auto"],
            ["hotkeys"], ["report", "configs"], ["decide", "queue", Mod], ["decide", "queue", "--all"], ["decide", "status"], ["decide", "auto", "--dry-run"], ["status"], ["status", "--json"], ["health", "--json"], ["session"], ["sheet", Mod],
            ["settings", "page"], ["settings", "export"],
        })
        {
            var (_, text) = sb.Run(args);
            if (args[0] is "refs" && args[1] == "ini-made") Assert.False(text.Contains("ini-made-up"), "not found by its value: " + text);
            else Quiet(text, string.Join(' ', args));
        }
        Assert.Contains(Secrets.Mask, sb.Run("dossier", Mod).Text, "the setting itself is there");
        // the file the AI app is told to read holds the setting, and not its value
        Assert.True(Directory.GetFiles(DecideQueues.Dir(ws), "batch-*.md").Select(File.ReadAllText).Any(t => t.Contains("sUserPass") && t.Contains("fSpeed")), "the batch of the queues was written");
        foreach (var (f, t) in Holding(ws)) Assert.True(had.TryGetValue(f, out var was) && was == t, "a new file with a password: " + f);
    }

    [Test]
    public static void An_old_catalog_and_sheet_read_like_new_ones()
    {
        using var sb = new Sandbox(Files());
        sb.FakeRecords();
        Assert.Equal(0, sb.Run("sheet").Code, "sheet");
        var ws = Workspace.Open(sb.Ws);
        string Cat() => Directory.GetFiles(Path.Combine(ws.CatalogDir, Mod), "*.json").Single(f => !f.EndsWith(".features.json"));
        List<ConfigKey> Keys() => ModCatalog.Stored(Cat())!.Configs.SelectMany(c => c.Keys?.ToList() ?? []).ToList();
        var (keys, rows) = (Keys(), Sheets.Stored(Sheet(sb))!.Settings);
        Assert.Equal(0, sb.Run("settings", "page").Code, "page");
        Uncover(sb, ws);
        Assert.Equal(string.Join("\n", keys), string.Join("\n", Keys()), "the settings of the files, with their notes");
        Assert.Equal(string.Join("\n", rows.Select(r => $"{r.Id} {r.Default} {r.Live} {r.User} {r.Shipped} {r.Help}")),
            string.Join("\n", Sheets.Stored(Sheet(sb))!.Settings.Select(r => $"{r.Id} {r.Default} {r.Live} {r.User} {r.Shipped} {r.Help}")), "the sheet");
        Assert.True(ModCatalog.Stored(Cat(), nameof(ModCatalog.McmMenus))!.Configs.Count == 0 && ModCatalog.Stored(Cat(), nameof(ModCatalog.Configs))!.Configs.All(c => c.Keys!.All(k => !k.Value.Contains("made-up"))), "a part of it too");
        // a stored sheet that is damaged is named, in every command that reads them all, and nothing is written over it
        var (good, broken) = (File.ReadAllText(Sheet(sb)), "{ \"mod\": \"Full");
        File.WriteAllText(Sheet(sb), broken);
        foreach (var args in new string[][] { ["settings", "page"], ["hotkeys"] })
        {
            var (code, text) = sb.Run(args);
            Assert.True(code != 0 && text.Contains(Mod) && !text.Contains("this is a bug"), string.Join(' ', args) + ": " + text);
        }
        Assert.Equal(broken, File.ReadAllText(Sheet(sb)), "left as it is");
        File.WriteAllText(Sheet(sb), good);
        Assert.Equal(good, File.ReadAllText(Sheet(sb)), "reading covers, it writes nothing");
        // this version's own are taken as they are: no second walk over a big list
        var own = new ModCatalog { ConcordVersion = Extractor.Version };
        var configs = own.Configs = [new("a.ini", "ini", 1, true, null, 1, new List<ConfigKey> { new("sUserPass", "x") }, null)];
        Assert.True(ReferenceEquals(configs, own.Covered().Configs), "not looked at");
    }

    [Test]
    public static void An_update_report_against_an_old_baseline_names_no_password_and_no_false_change()
    {
        using var sb = new Sandbox(Files());
        var ws = Filled(sb);
        Assert.Equal(0, sb.Run("update", "accept").Code, "accept");
        Uncover(sb, ws);
        void Gz(string from, string to)
        {
            using var o = new GZipStream(File.Create(to), CompressionLevel.Fastest);
            o.Write(File.ReadAllBytes(from));
        }
        var baseline = Path.Combine(ws.Root, "baseline");
        Gz(Directory.GetFiles(Path.Combine(ws.CatalogDir, Mod), "*.json").Single(f => !f.EndsWith(".features.json")), Path.Combine(baseline, "catalog", Mod + ".json.gz"));
        Gz(Sheet(sb), Path.Combine(baseline, "sheets", Mod + ".json.gz"));
        Quiet(string.Join("\n", Baselines.Catalog(ws, Mod)!.Configs.SelectMany(c => c.Keys!).Concat(Baselines.Sheets(ws)[Mod].Settings.Select(r => new ConfigKey(r.Id, r.Live + " " + r.Default)))), "the baseline");

        sb.Write(Dir + ".ini", Files()[Dir + ".ini"].Replace("1.5", "1.75"));
        var (code, text) = sb.Run("update", "status");
        Assert.True(code is 0 or 2, text);
        Quiet(text, "update status");
        var all = Directory.GetFiles(ws.RunsDir, "*", SearchOption.AllDirectories).Append(sb.State("update.md")).Where(f => Path.GetFileName(f).StartsWith("update", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(all.Count >= 3, "the report: " + string.Join(", ", all));
        foreach (var f in all) Quiet(File.ReadAllText(f), f);
        var md = File.ReadAllText(sb.State("update.md"));
        Assert.Contains("Main.fSpeed", md, "what changed is there");
        Assert.False(md.Contains("-> " + Secrets.Mask) || md.Contains("userPass", StringComparison.OrdinalIgnoreCase), "nobody changed the password: " + md);
    }

    [Test]
    public static void Status_names_the_new_reading_first_and_everything_still_works()
    {
        using var sb = new Sandbox(Files());
        var ws = Filled(sb);
        var text = sb.Run("status").Text;
        Assert.Contains("next: concord extract", text, "first of all");
        Assert.Contains("once more with 'concord extract'", text, "why");
        Assert.True(text.Contains("a few minutes on a big list") && text.Contains("You can stop it and go on"), "what it costs, and that it can wait: " + text);
        Assert.Contains("then: concord ", text, "and what was next anyway");
        JsonNode Status() { var t = sb.RunSplit("status", "--json").Out; return JsonNode.Parse(t[t.IndexOf('{')..(t.LastIndexOf('}') + 1)])!; }
        var o = Status();
        Assert.Equal("extract", o["next"]?.ToString(), "for the window");
        Assert.True((int)o["reread"]!["mods"]! >= 3 && o["reread"]!["then"]?.ToString() == "jobs", o["reread"]!.ToJsonString());
        foreach (var args in new string[][] { ["refs", "fSpeed"], ["deadkeys"], ["dossier", Mod] })
            Assert.True(sb.Run(args) is var (c, said) && c != 1 && !said.Contains("has not run in this workspace"), string.Join(' ', args) + ": " + said);

        // stopped half-way: what is done stays done
        var counts = Path.Combine(ws.CacheDir, "extract-counts.json");
        var read = new List<string>();
        Extractor.BeforeMod = m => { lock (read) read.Add(m); };
        try
        {
            var first = sb.Run("extract");
            Assert.Equal(0, first.Code, "extract");
            Assert.True(read.Contains(Mod), "read once more");
            Assert.Contains("once after an update", first.Text, "and it says why it takes longer");
            File.WriteAllText(counts, File.ReadAllText(counts).Replace($"\"{Extractor.Version}\"", $"\"{Before}\""));
            read.Clear();
            Assert.Equal(0, sb.Run("extract").Code, "extract again");
            Assert.Equal(0, read.Count, "a mod that was done before the stop is not read again");
        }
        finally { Extractor.BeforeMod = null; }
        Assert.False(sb.Run("status").Text.Contains("concord extract"), "done: no word of it");
        o = Status();
        Assert.True(o["next"]?.ToString() == "jobs" && o["reread"] == null, "nor for the window: " + o["next"]);
        // a list with no readings at all: what it says does not change
        File.Delete(counts);
        Assert.Equal(0, Extractor.ReadByAnother(ws), "nothing read yet");
    }

    [Test]
    public static void The_history_is_said_without_the_passwords_of_old_lines()
    {
        foreach (var (was, now) in new[]
        {
            ("setting Voice Mod: Main.sUserPass from one-made-up to two-made-up (skse/plugins/voicemod.ini, Main.sUserPass) in the mod 'Concord - Settings'", "setting Voice Mod: Main.sUserPass from <secret> to <secret> (skse/plugins/voicemod.ini, Main.sUserPass) in the mod 'Concord - Settings'"),
            ("setting Voice Mod: Login from not set to two-made-up (mcm/settings/voice.ini, Main.sUserPass) in MO2's Overwrite folder", "setting Voice Mod: Login from not set to <secret> (mcm/settings/voice.ini, Main.sUserPass) in MO2's Overwrite folder"),
            ("setting Voice Mod: Your password from a (b, c) in d to e from f to g-made-up (x.ini, Main.sText) in the mod 'Concord - Settings'", "setting Voice Mod: Your password from <secret> to <secret> (x.ini, Main.sText) in the mod 'Concord - Settings'"),
            ("undo setting change 20261230-100000-abcd: Voice Mod: Main.sUserPass back from two-made-up to one-made-up; the mod 'Concord - Settings' moved out of MO2's mods", "undo setting change 20261230-100000-abcd: Voice Mod: Main.sUserPass back from <secret> to <secret>; the mod 'Concord - Settings' moved out of MO2's mods"),
            ("undo setting change 20261230-100000-abcd: Voice Mod: Main.sUserPass back from two-made-up to not set", "undo setting change 20261230-100000-abcd: Voice Mod: Main.sUserPass back from <secret> to not set"),
            ("redo r1: Voice Mod\\SKSE/Plugins/VoiceMod.ini - Main.fSpeed = 2, Main.sUserPass = two-made-up again (an update had undone it)", "redo r1: Voice Mod\\SKSE/Plugins/VoiceMod.ini - Main.fSpeed = 2, Main.sUserPass = <secret>"),
        }) Assert.True(Ledger.Told(was).StartsWith(now, StringComparison.Ordinal) && !Ledger.Told(was).Contains("made-up"), $"{was}: {Ledger.Told(was)}");
        foreach (var same in new[]
        {
            "setting Rainfall: Main.fRainRate from 1.5 to 2 (skse/plugins/rainfall.ini, Main.fRainRate) in the mod 'Concord - Settings'", "setting Doors: Password doors from true to false (x.ini, Main.bPasswordDoors) in the mod 'Concord - Settings'",
            "installed Password Doors from the archive to the list", "setting the alarm", "undo setting change x: A: fSpeed back from 2 to 1",
        }) Assert.Equal(same, Ledger.Told(same), "left alone");

        using var sb = new Sandbox();
        var file = Ledger.FileFor(sb.Ws);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Ledger.Append(file, [Ledger.Make("setting", "setting Voice Mod: Main.sUserPass from one-made-up to two-made-up (skse/plugins/voicemod.ini, Main.sUserPass) in the mod 'Concord - Settings'", DateTime.Now.AddHours(-1), [], [], null, "user", null)]);
        var kept = File.ReadAllText(file);
        foreach (var args in new string[][] { ["ledger", "show"], ["ledger", "since", "2020-01-01"], ["ledger", "between", "2020-01-01", "2099-01-01"], ["session"] }) Quiet(sb.Run(args).Text, string.Join(' ', args));
        foreach (var f in Directory.EnumerateFiles(Path.Combine(sb.Ws, "state"), "*", SearchOption.AllDirectories)) Quiet(File.ReadAllText(f), f);
        Assert.Equal(kept, File.ReadAllText(file), "the history itself is not rewritten");
        Assert.Contains("one-made-up", kept, "it still holds them");
        // what is written into a history again is what was written, not what is shown; and showing it twice changes nothing more
        Assert.Contains("one-made-up", Ledger.Read(file, raw: true).Single().What, "raw: as written");
        var shown = Ledger.Read(file).Single().What;
        Assert.Equal(shown, Ledger.Told(shown), "covered twice is covered once");
        // a long line typed by hand with the same words in it takes no time
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Ledger.Told("setting " + string.Concat(Enumerable.Repeat("a from b to c (d, e) ", 2000)));
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:0.0} s for one line");
    }

    [Test]
    public static void Old_decisions_on_passwords_are_not_said_and_stop_no_later_answer()
    {
        using var sb = new Sandbox(Files());
        var ws = Filled(sb);
        var rows = Json.Read<SheetFile>(Sheet(sb))!.Settings;
        string Id(string end) => rows.First(r => r.Id.EndsWith(end, StringComparison.OrdinalIgnoreCase)).Id;
        var (pass, other, speed) = (Id("fullmod.ini#Main.sUserPass"), Id("fullmod.toml#server.userPass"), Id("fullmod.ini#Main.fSpeed"));
        // the player's own value of one of them, as the old sheet has it
        var sheet = Json.Read<SheetFile>(Sheet(sb))!;
        Json.Write(Sheet(sb), sheet with { Settings = sheet.Settings.Select(r => r.Id == pass ? r with { User = "own-made-up", Live = "own-made-up", UserFrom = "MO2's Overwrite" } : r).ToList() });
        Json.Write(SettingDecisions.FileFor(ws, Mod), new SettingDecisionFile
        {
            Mod = Mod, DecidedBy = "user",
            Settings =
            [
                new() { Id = pass, Value = "decided-made-up", Source = "taste", Reason = "code: your own value (own-made-up, from MO2's Overwrite) stays (rule A3)" },
                new() { Id = other, Value = "second-made-up", Source = "taste", Reason = "second-made-up is the one of the forum" },
            ],
        });
        var (code, text) = sb.Run("decide", "show", Mod);
        Assert.Equal(0, code, text);
        Quiet(text, "decide show");
        Assert.True(text.Contains("the user's own value <secret> stays") && text.Contains("from MO2's Overwrite"), text);
        Quiet(sb.Run("decide", "show", "--json").Text + File.ReadAllText(sb.State("decisions.json")), "decide show --json");

        // the answer to another setting of this mod
        Assert.Equal(0, sb.Run("decide", "queue", Mod).Code, "queue");
        var q = Json.Read<DecideQueue>(DecideQueues.FileFor(ws, Mod))!;
        Quiet(File.ReadAllText(DecideQueues.FileFor(ws, Mod)), "the queue");
        var answer = Path.Combine(sb.Root, "answer.txt");
        File.WriteAllText(answer, $"mod: {Mod}\nqueue: {q.Hash}\nrest: keep | default-confirmed | as shipped\n");
        (code, text) = sb.Run("decide", "answer", answer);
        Assert.True(code is 0 or 2 && text.Contains("stored") && !text.Contains("NOT stored"), "the old password decisions stop nothing: " + text);
        Assert.Contains("decided with an older Concord", text, "but it says so");
        Quiet(text, "decide answer");
        var f = Json.Read<SettingDecisionFile>(SettingDecisions.FileFor(ws, Mod))!;
        Assert.True(f.Settings.Any(d => d.Id == speed && d.Value == "keep") && f.Settings.Any(d => d.Id == pass && d.Value == "decided-made-up"), "the new one is stored, and the old one stays");
        (code, text) = sb.Run("decide", "auto", Mod);
        Assert.False(text.Contains("NOT written"), "nor the automatic ones: " + text);
        Quiet(text, "decide auto");

        // a new one is still refused
        f.Settings.Single(d => d.Id == other).Value = "third-made-up";
        var put = Path.Combine(sb.Root, "put.json");
        Json.Write(put, f);
        (code, text) = sb.Run("decide", "put", put);
        Assert.True(code == 1 && text.Contains("is a password or a key"), text);
        Quiet(text, "decide put");
        foreach (var d in f.Settings.Where(d => d.Id == other)) d.Value = "<secret>";
        Json.Write(put, f);
        Assert.Equal(1, sb.Run("decide", "put", put).Code, "and the mask");
    }

    [Test]
    public static void An_old_settings_page_counts_as_not_made()
    {
        using var sb = new Sandbox(Files());
        Filled(sb);
        var file = sb.State(SettingsPage.FileName);
        Assert.True(SettingsPage.Older(file), "made by an older one");
        foreach (var args in new string[][] { ["settings", "export"], ["settings", "compare", "--file", Path.Combine(sb.Root, Dir + ".ini")] })
        {
            var (code, text) = sb.Run(args);
            Assert.True(code != 0 && text.Contains("run 'concord settings page' first"), string.Join(' ', args) + ": " + text);
            Quiet(text, args[1]);
        }
        Assert.Equal(0, sb.Run("settings", "page").Code, "page");
        Assert.False(SettingsPage.Older(file), "made anew");
        Quiet(File.ReadAllText(file), "the page");
        Assert.Equal(0, sb.Run("settings", "export").Code, "export");
        Assert.False(SettingsPage.Older(Path.Combine(sb.Ws, "state", "no such file")), "no page is no old page");
    }

    [Test]
    public static void An_answer_an_older_Concord_kept_is_not_quoted()
    {
        using var sb = new Sandbox();
        string[] cmd = ["which", "a.nif"];
        var dir = Path.Combine(sb.Ws, "cache", "last-answer");
        Assert.Null(McpServer.SinceLast("concord_which", cmd, sb.Ws, "one\nMain.sUserPass = <secret>"), "the first answer");
        var file = Directory.GetFiles(dir).Single();
        File.WriteAllText(file, "#cmd dossier\none\nMain.sUserPass = old-made-up\n");
        Assert.Null(McpServer.SinceLast("concord_which", cmd, sb.Ws, "one\nMain.sUserPass = <secret>"), "the kept one of the older Concord is let go");
        Quiet(File.ReadAllText(file), "and written new");
        Assert.Contains("no change", McpServer.SinceLast("concord_which", cmd, sb.Ws, "one\nMain.sUserPass = <secret>") ?? "", "then as before");
    }
}
