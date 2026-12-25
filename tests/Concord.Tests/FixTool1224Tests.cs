using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>fixtool_1224 (0.2.3): helper programs and dropped files. tools.json written by two programs at once, a mod's
/// archive that is only big or odd, whose copy is "set by you", Papyrus Pitfalls' page, each row its own program.</summary>
public static class FixTool1224Tests
{
    private static void With(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("concord-fixtool-").FullName;
        var keep = new[] { "LOCALAPPDATA", "CONCORD_HOUSECARL", "CONCORD_RESAVER", "CONCORD_WHAM" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var (max, entries, jsonl) = (ToolInstall.MaxUnpacked, ToolInstall.MaxEntries, RunLog.Jsonl);
        try
        {
            foreach (var k in keep.Keys) Environment.SetEnvironmentVariable(k, null);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(root, "Local"));
            ToolFinder.ConcordDirOverride = Path.Combine(root, "Concord");
            Directory.CreateDirectory(ToolFinder.ToolsDir);
            body(root);
        }
        finally
        {
            ToolFinder.ConcordDirOverride = null;
            ToolInstall.ProbeOverride = null;
            (ToolInstall.MaxUnpacked, ToolInstall.MaxEntries, RunLog.Jsonl) = (max, entries, jsonl);
            foreach (var (k, v) in keep) Environment.SetEnvironmentVariable(k, v);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Put(string path, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Zip(string root, string name, params (string Name, string Text)[] files)
    {
        var path = Path.Combine(root, name);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (n, t) in files)
        {
            using var w = new StreamWriter(z.CreateEntry(n).Open());
            w.Write(t);
        }
        return path;
    }

    private static (int Code, string Text, string Err) Cli(params string[] args)
    {
        var (sw, se) = (new StringWriter(), new StringWriter());
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(se);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString(), se.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    // ------------------------------------------------------------------ U: tools.json

    [Test]
    public static void Two_writers_of_tools_json_lose_nothing() => With(_ =>
    {
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var writers = Enumerable.Range(0, 4).Select(w => new Thread(() =>
        {
            try { for (var i = 0; i < 25; i++) ToolFinder.RememberValue($"w{w}-{i}", "1"); }
            catch (Exception e) { errors.Enqueue(e); }
        })).ToList();
        writers.ForEach(t => t.Start());
        writers.ForEach(t => t.Join());
        Assert.Equal("", string.Join(" | ", errors.Select(e => e.Message).Distinct()), "no writer fails");
        Assert.Equal(100, ToolFinder.All().Count(kv => kv.Key.StartsWith('w')), "every value is there");
        Assert.False(File.Exists(ToolFinder.SettingsFile + ".lock"), "no lock file stays");
    });

    [Test]
    public static void A_held_tools_json_is_said_and_not_changed() => With(_ =>
    {
        ToolFinder.RememberValue("a", "1");
        var wait = ToolFinder.LockWait;
        ToolFinder.LockWait = TimeSpan.FromMilliseconds(200);
        try
        {
            using var held = new FileStream(ToolFinder.SettingsFile + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            var said = "";
            try { ToolFinder.RememberValue("b", "2"); } catch (IOException e) { said = e.Message; }
            Assert.Contains("nothing was changed", said, "said plainly");
            Assert.Null(ToolFinder.Remembered("b"), "not written");
        }
        finally { ToolFinder.LockWait = wait; }
        ToolFinder.RememberValue("b", "2");
        Assert.Equal("2", ToolFinder.Remembered("b"), "free again: written");
        // a lock file a killed program left behind holds nobody up
        File.WriteAllText(ToolFinder.SettingsFile + ".lock", "");
        ToolFinder.RememberValue("c", "3");
        Assert.Equal("3", ToolFinder.Remembered("c"), "an old lock file is no lock");
    });

    // ------------------------------------------------------------------ V: a mod's archive

    [Test]
    public static void A_mod_that_is_only_big_or_odd_is_called_a_mod() => With(root =>
    {
        ToolInstall.MaxEntries = 5;
        var many = Zip(root, "many.zip", [("SomeMod.esp", "TES4"), .. Enumerable.Range(0, 9).Select(i => ($"meshes/{i}.nif", "x"))]);
        Mod(ToolInstall.Inspect(many, null), "many files");
        Mod(ToolInstall.Inspect(many, "housecarl"), "many files on houseCARL's row");
        ToolInstall.MaxEntries = 50_000;

        ToolInstall.MaxUnpacked = 10;
        Mod(ToolInstall.Inspect(Zip(root, "big.zip", ("SomeMod.esp", new string('x', 100))), null), "big");
        ToolInstall.MaxUnpacked = 4L << 30;

        Mod(ToolInstall.Inspect(Zip(root, "twice.zip", ("SomeMod.esp", "a"), ("somemod.esp", "b")), null), "a file twice");
        Mod(ToolInstall.Inspect(Zip(root, "dot.zip", ("SomeMod.esp", "a"), ("docs/read me. ", "b")), null), "a name Windows changes");

        static void Mod(ToolInstall.Result r, string what)
        {
            Assert.Equal("wrong", r.State, $"{what}: {r.Message}");
            Assert.True(r.LooksLikeMod, $"{what}: seen as a mod");
            Assert.Contains("Mods go through Mod Organizer", r.Message, $"{what}: where it belongs");
            Assert.Equal(0, r.Unsafe.Count, $"{what}: nothing dangerous listed");
        }
    });

    [Test]
    public static void A_big_mod_folder_is_called_a_mod_and_a_big_tool_folder_is_not() => With(root =>
    {
        var mod = Path.Combine(root, "BigMod");
        Put(Path.Combine(mod, "BigMod.esp"));
        Directory.CreateDirectory(Path.Combine(mod, "meshes"));
        for (var i = 0; i <= ToolInstall.FolderMaxFiles; i++) File.WriteAllText(Path.Combine(mod, "meshes", i + ".nif"), "");
        var r = ToolInstall.Inspect(mod, null);
        Assert.Equal("wrong", r.State, r.Message);
        Assert.Contains("Mods go through Mod Organizer", r.Message, "a mod");
        // Concord stops reading a big folder early: a program it did not reach is still found
        Put(Path.Combine(mod, "zz", "server", "housecarl-mcp.exe"));
        r = ToolInstall.Inspect(mod, null);
        Assert.Equal("unsafe/big", $"{r.State}/{r.Unsafe.FirstOrDefault()?.Kind}", r.Message);
    });

    [Test]
    public static void What_is_dangerous_stays_dangerous_in_a_mod_too() => With(root =>
    {
        foreach (var bad in new[] { "../x.esp", "/abs/x.esp", "C:/x.esp", "a/b.txt:hidden" })
        {
            var r = ToolInstall.Inspect(Zip(root, $"{Guid.NewGuid():N}.zip", ("SomeMod.esp", "TES4"), (bad, "x")), null);
            Assert.Equal("unsafe", r.State, $"'{bad}': {r.Message}");
            Assert.Equal("escape", r.Unsafe[0].Kind, $"'{bad}'");
        }
        var link = Path.Combine(root, "link.zip");
        using (var z = ZipFile.Open(link, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("SomeMod.esp").Open())) w.Write("TES4");
            var e = z.CreateEntry("meshes");
            e.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
            using (var w = new StreamWriter(e.Open())) w.Write("/etc");
        }
        var l = ToolInstall.Inspect(link, null);
        Assert.Equal("unsafe/link", $"{l.State}/{l.Unsafe[0].Kind}", l.Message);

        // sizes that cannot be: two files that each say they hold as much as a number can
        foreach (var size in new[] { long.MaxValue, 300L << 30 })
        {
            var b = ToolInstall.Inspect(Liar(Path.Combine(root, $"liar{size}.zip"), size, "SomeMod.esp", "b.nif"), null);
            Assert.Equal("unsafe/bomb", $"{b.State}/{b.Unsafe.FirstOrDefault()?.Kind}", b.Message);
        }
    });

    [Test]
    public static void A_tool_that_is_too_big_is_refused_without_alarm() => With(root =>
    {
        ToolInstall.MaxEntries = 5;
        var r = ToolInstall.Inspect(Zip(root, "many.zip", [("hc/housecarl-mcp.exe", "exe"), .. Enumerable.Range(0, 9).Select(i => ($"hc/{i}.txt", "x"))]), null);
        Assert.Equal("unsafe/big", $"{r.State}/{r.Unsafe[0].Kind}", r.Message);
        Assert.Equal("houseCARL", r.Label, "which program it is");
        Assert.Contains(@"tools\houseCARL", r.Message, "what to do instead");
    });

    /// <summary>A zip whose list says each (empty) file unpacks to size bytes (zip64 fields).</summary>
    private static string Liar(string path, long size, params string[] names)
    {
        using var f = File.Create(path);
        using var w = new BinaryWriter(f);
        var at = new List<long>();
        foreach (var n in names)
        {
            at.Add(f.Position);
            w.Write(0x04034b50u); w.Write((ushort)45); w.Write((ushort)0); w.Write((ushort)8); w.Write(0u); w.Write(0u);
            w.Write(0u); w.Write(0u); w.Write((ushort)n.Length); w.Write((ushort)0); w.Write(Encoding.ASCII.GetBytes(n));
        }
        var list = f.Position;
        for (var i = 0; i < names.Length; i++)
        {
            w.Write(0x02014b50u); w.Write((ushort)45); w.Write((ushort)45); w.Write((ushort)0); w.Write((ushort)8); w.Write(0u); w.Write(0u);
            w.Write(0u); w.Write(0xFFFFFFFFu); w.Write((ushort)names[i].Length); w.Write((ushort)12); w.Write((ushort)0);
            w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write((uint)at[i]); w.Write(Encoding.ASCII.GetBytes(names[i]));
            w.Write((ushort)1); w.Write((ushort)8); w.Write(size);
        }
        var end = f.Position;
        w.Write(0x06054b50u); w.Write(0u); w.Write((ushort)names.Length); w.Write((ushort)names.Length); w.Write((uint)(end - list)); w.Write((uint)list); w.Write((ushort)0);
        return path;
    }

    // ------------------------------------------------------------------ the install's words and count

    [Test]
    public static void Another_tools_archive_names_its_program() => With(root =>
    {
        var r = ToolInstall.Inspect(Zip(root, "hc.zip", ("houseCARL/server/housecarl-mcp.exe", "exe")), "resaver");
        Assert.Equal("other", r.State, r.Message);
        Assert.Equal("houseCARL/server/housecarl-mcp.exe", r.FoundProgram, "the program that says so");
        var (_, text, _) = Cli("tools", "install", "--json", Path.Combine(root, "hc.zip"), "--name", "resaver", "--dry-run");
        Assert.Equal("houseCARL/server/housecarl-mcp.exe", (string?)JsonNode.Parse(text)!["found_program"], "in the answer the window reads");
    });

    [Test]
    public static void Unpacking_counts_what_it_did() => With(root =>
    {
        ToolInstall.ProbeOverride = (_, _) => (true, "it answered (test)");
        var zip = Zip(root, "hc.zip", ("housecarl-mcp.exe", new string('a', 300_000)), ("b.txt", new string('b', 300_000)));
        var (code, text, err) = Cli("tools", "install", zip, "--name", "housecarl", "--json", "--progress", "jsonl");
        Assert.Equal(0, code, text);
        var counts = err.Split('\n').Where(l => l.Contains("\"done\"")).Select(l => JsonNode.Parse(l)!).Where(j => ((string?)j["part"] ?? "").StartsWith("Unpacking")).ToList();
        Assert.True(counts.Count >= 2, "progress lines: " + err);
        Assert.Equal(600_000L, (long)counts[^1]["done"]!, "all of it at the end");
        Assert.Equal(600_000L, (long)counts[^1]["total"]!, "of the unpacked size");
    });

    // ------------------------------------------------------------------ whose copy it is

    [Test]
    public static void A_copy_Concord_installed_is_not_set_by_you() => With(root =>
    {
        ToolInstall.ProbeOverride = (_, _) => (true, "it answered (test)");
        var r = ToolInstall.Install(Zip(root, "hc.zip", ("housecarl-mcp.exe", "exe")), "housecarl", allowUpdate: false);
        Assert.Equal("done", r.State, r.Message);
        Assert.Equal("Concord's tools folder", Concord.Core.HouseCarl.HouseCarlClient.Locate().Where, "where it is, not who set it");
        var own = Put(Path.Combine(root, "mine", "housecarl-mcp.exe"));
        ToolFinder.Remember("housecarl", own);
        Assert.Equal("the path you set (concord tools set)", Concord.Core.HouseCarl.HouseCarlClient.Locate().Where, "a path of your own stays yours");
        // WHAM's own search says it the same way
        var wham = ToolFinder.Get("wham");
        ToolFinder.Remember("wham", Put(Path.Combine(ToolInstall.FolderFor(wham), wham.Program)));
        var (_, text, _) = Cli("tools", "--json");
        Assert.Equal("Concord's tools folder", (string?)JsonNode.Parse(text)!["tools"]!.AsArray().First(t => (string?)t!["name"] == "wham")!["where"], "WHAM");
    });

    // ------------------------------------------------------------------ the list of tools

    [Test]
    public static void Papyrus_Pitfalls_has_its_page() => With(_ =>
    {
        const string page = "https://www.nexusmods.com/skyrimspecialedition/mods/204994";
        Assert.Equal(page, ToolFinder.Get("pitfalls").Page, "its page");
        var m = ToolFinder.Missing("pitfalls");
        Assert.Contains(page, m, "and said when it is missing");
        Assert.False(m.Contains("no public download"), m);
    });

    [Test]
    public static void Each_row_shows_its_own_program() => With(root =>
    {
        var pit = Put(Path.Combine(ToolFinder.ToolsDir, "Papyrus Pitfalls", "papyrus-pitfalls.exe"));
        var (_, text, _) = Cli("tools", "--json");
        string? At(string name) => (string?)JsonNode.Parse(text)!["tools"]!.AsArray().First(t => (string?)t!["name"] == name)!["path"];
        Assert.Contains(pit, At("pitfalls") ?? "", "Papyrus Pitfalls");
        Assert.Null(At("eslifier"), "ESLifier is not there");
        var esl = Put(Path.Combine(ToolFinder.ToolsDir, "ESLifier", "ESLifier-SSE.exe"));
        text = Cli("tools", "--json").Text;
        Assert.Equal(esl, At("eslifier"), "ESLifier itself");
    });

    [Test]
    public static void The_list_names_a_zip_that_only_needs_unpacking() => With(_ =>
    {
        var zip = Put(Path.Combine(ToolFinder.ToolsDir, "ReSaverPP-1.0.zip"));
        var (_, text, _) = Cli("tools");
        Assert.Contains($"concord tools install \"{zip}\"", text, "the zip, and what to do with it");
    });
}
