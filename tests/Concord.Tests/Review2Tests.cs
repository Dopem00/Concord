using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Steward.PatchSearch;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Odd names and odd answers (independent review 2 of 0.2.3, 24 Dec 2026): what it found and what was repaired.</summary>
public static partial class Review2Tests
{
    private static void Say(string s) => Console.WriteLine("    > " + s.ReplaceLineEndings(" | "));
    private static readonly HashSet<string> None = [];

    private static byte[] Head(params byte[][] masters)
    {
        byte[] body = [.. EspBuilder.Sub("HEDR", [.. EspBuilder.F32(1.7f), .. EspBuilder.U32(0, 0x800)])];
        foreach (var m in masters) body = [.. body, .. EspBuilder.Sub("MAST", [.. m, 0]), .. EspBuilder.Sub("DATA", new byte[8])];
        return EspBuilder.Record("TES4", 0, body, 0);
    }
    private static byte[] A(string s) => Encoding.ASCII.GetBytes(s);

    /// <summary>A small MO2 folder; mods from low to high, plugins ticked in this order.</summary>
    private sealed class Mo2 : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-rev2-").FullName;
        public readonly Workspace Ws;
        private readonly List<string> _mods = [], _plugins = [];
        public Encoding Page = new UTF8Encoding(false);
        public Mo2()
        {
            File.WriteAllText(P("ModOrganizer.ini"), $"[General]\ngamePath={P("game").Replace('\\', '/')}\nselected_profile=Test\n");
            foreach (var d in new[] { "game/Data", "mods", "overwrite", "profiles/Test", "My Games/Saves" }) Directory.CreateDirectory(P(d));
            File.WriteAllBytes(P("game/SkyrimSE.exe"), [1]);
            foreach (var m in new[] { "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm" }) File.WriteAllBytes(P("game/Data/" + m), Head());
            Lists();
            Ws = Workspace.Init(new Instance(Root), "Test", P("ws"));
        }
        public string P(string rel) => Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));
        public string Prof => P("profiles/Test");
        public Profile Profile => new(new Instance(Root), "Test");
        public void Mod(string name, params (string File, byte[] Bytes)[] files)
        {
            var dir = Path.Combine(Root, "mods", name);
            Directory.CreateDirectory(dir);
            _mods.Insert(0, "+" + name);
            foreach (var (f, b) in files)
            {
                var at = Path.Combine(dir, f.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                File.WriteAllBytes(at, b);
                if (!f.Contains('/') && f.Contains(".es")) _plugins.Add("*" + f);
            }
            Lists();
        }
        private void Lists()
        {
            File.WriteAllText(Path.Combine(Prof, "modlist.txt"), "# MO2\r\n" + string.Concat(_mods.Select(m => m + "\r\n")));
            File.WriteAllBytes(Path.Combine(Prof, "plugins.txt"), Page.GetBytes("# MO2\r\n" + string.Concat(_plugins.Select(m => m + "\r\n"))));
            File.WriteAllText(Path.Combine(Prof, "loadorder.txt"), "# MO2\r\n" + string.Concat(_plugins.Select(m => m[1..] + "\r\n")));
        }
        public WontStartReport Look()
        {
            WontStart.FileVersion = _ => "1.6.1170.0";
            try { return WontStart.Run(Profile, new WontStartInput { MyGames = P("My Games"), Now = DateTime.Now }); }
            finally { WontStart.FileVersion = WontStart.WindowsVersion; }
        }
        public (int Code, string Out, string Err) Run(params string[] args)
        {
            var (so, se) = (new StringWriter(), new StringWriter());
            var (o, e) = (Console.Out, Console.Error);
            Console.SetOut(so); Console.SetError(se);
            try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", Ws.Root]), so.ToString(), se.ToString()); }
            finally { Console.SetOut(o); Console.SetError(e); }
        }
        public (int Code, string Out, string Err) Off(params string[] kv)
        {
            var o = new Dictionary<string, string> { ["json"] = "true" };
            for (var i = 0; i < kv.Length; i += 2) o[kv[i]] = kv[i + 1];
            var (so, se) = (new StringWriter(), new StringWriter());
            var (a, b) = (Console.Out, Console.Error);
            Console.SetOut(so); Console.SetError(se);
            try { return (Concord.Cli.Program.RunWontStartOff(Ws, o, None, DateTime.Now), so.ToString(), se.ToString()); }
            catch (Exception e) when (e is InvalidOperationException) { return (1, so.ToString(), e.Message); }
            finally { Console.SetOut(a); Console.SetError(b); }
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
    private static string Field(string json, string name) => JsonDocument.Parse(json).RootElement.GetProperty(name).GetString()!;

    private static (Mo2 M, string Dir) History()
    {
        var m = new Mo2();
        m.Mod("Road", ("Road.esp", Head()));
        return (m, Path.Combine(m.Ws.StateDir, "list-history"));
    }

    private static FindPatchesReport? Find(string files, out string? thrown, string name = "Lamp and Inn Patch", string author = "Someone")
    {
        using var m = new Mo2();
        m.Mod("Lamp Glow"); m.Mod("Quiet Inns");
        File.WriteAllText(m.P("mods/Lamp Glow/meta.ini"), "[General]\ngameName=SkyrimSE\nmodid=501\n");
        File.WriteAllText(m.P("mods/Quiet Inns/meta.ini"), "[General]\ngameName=SkyrimSE\nmodid=502\n");
        var pc = new FindPatches.Pc(new Instance(m.Root), m.Profile);
        var mods = new List<PickedMod> { pc.Pick("Lamp Glow").Mod!, pc.Pick("Quiet Inns").Mod! };
        string Page(string id, string n, string f, string needs = "") => $"\"m{id}\":{{\"name\":{JsonSerializer.Serialize(n)},\"author\":{JsonSerializer.Serialize(author)},\"status\":\"published\",\"modRequirements\":{{\"nexusRequirements\":{{\"nodes\":[{needs}]}}}}}},\"f{id}\":[{f}]";
        string? Graph(string q)
        {
            var parts = new List<string>();
            foreach (Match x in Regex.Matches(q, @"\bm(\d+):mod\("))
                parts.Add(x.Groups[1].Value == "600" ? Page("600", name, files, "{\"modId\":\"501\",\"gameId\":\"1704\"},{\"modId\":\"502\",\"gameId\":\"1704\"}") : Page(x.Groups[1].Value, x.Groups[1].Value == "501" ? "Lamp Glow" : "Quiet Inns", ""));
            foreach (Match x in Regex.Matches(q, @"\bd(\d+)_(\d+):"))
                parts.Add($"\"{x.Value[..^1]}\":{{\"modRequirements\":{{\"modsRequiringThisMod\":{{\"totalCount\":1,\"nodes\":[{{\"modId\":\"600\",\"modName\":\"x\",\"gameId\":\"1704\"}}]}}}}}}");
            return "{\"data\":{" + string.Join(",", parts) + "}}";
        }
        thrown = null;
        try
        {
            var facts = PatchFacts.Ask(mods, pc.Names, Graph, _ => { }, DateTime.Now);
            return FindPatches.Build(pc, mods, facts, "asked", "1.6.1170.0", DateTime.Now);
        }
        catch (Exception e) { thrown = $"{e.GetType().Name}: {e.Message}"; return null; }
    }

    [Test]
    public static void R1_a_master_name_in_the_code_page_of_the_pc_is_not_missing()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bad = new List<string>();
        foreach (var (name, page) in new[] { ("Фонари.esp", 1251), ("Işık Köşesi.esp", 1254), ("ランプ.esp", 932), ("Фонари.esp", 65001), ("Müller.esp", 1252), ("Lampy żółte.esp", 1250) })
        {
            var enc = Encoding.GetEncoding(page);
            ListText.AnsiForTest = page == 65001 ? Encoding.GetEncoding(1251) : enc;
            try
            {
                using var m = new Mo2 { Page = ListText.AnsiForTest };
                m.Mod("Lamps", (name, Head()));
                m.Mod("Lamps Patch", ("Patch.esp", Head(enc.GetBytes(name))));
                var r = m.Look();
                var f = r.Findings.Where(x => x.Check == 4).Select(x => $"[{x.Severity}] {x.Title}").ToList();
                var t = TakeOut.Build(m.Profile, "Lamps", null, null);
                var off = m.Off("plugin", name);
                Say($"{name} cp{page}: wontstart: {(f.Count == 0 ? "nothing" : string.Join("; ", f))}; takeout needs: {string.Join(",", t.Needs.Select(n => n.Plugin))} answer {t.Answer}; off names Patch.esp: {off.Out.Contains("Patch.esp")}");
                if (f.Count > 0 || t.Needs.Count == 0 || !off.Out.Contains("Patch.esp")) bad.Add($"{name} cp{page}");
            }
            finally { ListText.AnsiForTest = null; }
        }
        Assert.Equal("", string.Join(", ", bad), "a master that is there, by its name in this Windows' letters");
    }

    [Test]
    public static void R2_the_offered_button_works_when_many_plugins_need_the_missing_master()
    {
        var bad = new List<string>();
        foreach (var (users, others) in new[] { (9, 40), (10, 40), (15, 60), (30, 250), (110, 1500) })
        {
            using var m = new Mo2();
            m.Mod("Base", [.. Enumerable.Range(0, others).Select(i => ($"Other{i}.esp", Head(A("Skyrim.esm"))))]);
            m.Mod("Needs", [.. Enumerable.Range(0, users).Select(i => ($"Need{i}.esp", Head(A("Gone.esm"))))]);
            var f = m.Look().Findings.First(x => x.Kind == "master-missing");
            var fix = f.Fixes[0];
            var pre = m.Off("needs", "Gone.esm");
            var (code, _, err) = m.Off("needs", "Gone.esm", "apply", "true", "sha", Field(pre.Out, "sha"), "lock", m.P("lock.txt"));
            Say($"button \"{fix.Label}\" ({fix.Command[0]} {fix.Command[1]}), {others + users} ticked: exit {code} {err}");
            if (code != 0) bad.Add($"{users} of {others + users}");
        }
        Assert.Equal("", string.Join(", ", bad), "the change the page offers is refused");
    }

    [Test]
    public static void R2b_a_mod_with_many_plugins_can_be_turned_off_with_its_plugins()
    {
        using var m = new Mo2();
        m.Mod("Base", [.. Enumerable.Range(0, 40).Select(i => ($"Other{i}.esp", Head(A("Skyrim.esm"))))]);
        m.Mod("Hub", [.. Enumerable.Range(0, 12).Select(i => ($"Hub{i}.esp", Head(A("Skyrim.esm"))))]);
        var keep = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => [];   // not what runs on this PC
        try
        {
            var pre = m.Run("mo2", "set", "--mod", "Hub", "--off", "--with-plugins");
            var r = m.Run("mo2", "set", "--mod", "Hub", "--off", "--with-plugins", "--apply", "--lock", m.P("lock.txt"));
            Say($"preview {pre.Code}; apply {r.Code} {r.Out} {r.Err}");
            Assert.Equal(0, r.Code, "mo2 set --mod Hub --off --with-plugins --apply (exit)");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    [Test]
    public static void R5_a_damaged_newest_copy_never_costs_the_only_one()
    {
        var (m, dir) = History();
        using (m)
        {
            var old = DateTime.Now.AddDays(-200);
            var list = Path.Combine(m.Prof, "modlist.txt");
            File.SetLastWriteTime(list, old);
            ListDates.Look(m.Ws, m.Profile);
            var copy = Directory.GetFiles(dir, "modlist.txt.*.gz").Single();
            File.WriteAllBytes(copy, []);   // a power cut while it was written
            var counts = new List<int>();
            for (var i = 0; i < 4; i++) { ListDates.Look(m.Ws, m.Profile); counts.Add(Directory.GetFiles(dir, "modlist.txt.*.gz").Count(f => new FileInfo(f).Length > 0)); }
            Say("good copies after each scan: " + string.Join(",", counts));
            Assert.True(counts.All(c => c > 0), "the only copy of an old list stays");
        }
    }

    [Test]
    public static void R6_odd_answers_of_nexus_do_not_end_the_search()
    {
        string F(string more) => "{\"fileId\":7,\"name\":\"Lamp Glow - Quiet Inns Patch\",\"version\":\"1\",\"category\":\"MAIN\",\"size\":1,\"description\":\"\"" + more + "}";
        var bad = new List<string>();
        foreach (var (what, f) in new[] { ("a normal one", F(",\"date\":1700000000")), ("date in milliseconds", F(",\"date\":1700000000000")), ("date far off", F(",\"date\":9999999999999")), ("date negative", F(",\"date\":-5")),
                     ("no date", F("")), ("size as text", F(",\"date\":\"1700000000\"")), ("nulls", "{\"fileId\":7,\"name\":null,\"version\":null,\"category\":null,\"date\":null,\"size\":null,\"description\":null}"),
                     ("negative numbers", "{\"fileId\":-7,\"name\":\"Lamp Glow - Quiet Inns Patch\",\"category\":\"MAIN\",\"date\":1}"), ("the same key twice", F(",\"date\":1,\"date\":2")), ("two files with one number", F(",\"date\":1") + "," + F(",\"date\":2")) })
        {
            var r = Find(f, out var thrown);
            Say($"{what}: {thrown ?? $"{r!.Found.Count} found, {string.Join(" ", r.Found.Select(x => $"{x.Date} {x.Page}"))}"}");
            if (thrown != null) bad.Add(what);
        }
        Assert.Equal("", string.Join(", ", bad), "the search ends with an error for");
    }

    [Test]
    public static void R9_the_printed_command_is_safe_to_paste()
    {
        var bad = new List<string>();
        foreach (var n in new[] { "Lamps&calc.exe", "Lamps;calc.exe", "Lamps|more", "50%PATH%", "Lamps(1)", "Lamps'x" })
        {
            var line = WontStart.Line(["mo2", "set", "--mod", n, "--off"]);
            Say(line);
            if (line.Contains(' ' + n + ' ') && n.IndexOfAny(['&', ';', '|', '(', '\'']) >= 0) bad.Add(n);
        }
        Assert.Equal("", string.Join(" ", bad), "without quotes");
    }
}
