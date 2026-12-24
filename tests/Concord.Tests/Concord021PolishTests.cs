using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>0.2.1 polish (lane concord_021_polish): 'health plan --stale-days N' and 'bisect cell init --data-dir', where
/// each plugin's masters come from its own TES4 header so --masters is optional. The plugins here are minimal synthetic
/// TES4 headers (HEDR + MAST/DATA pairs, no records) in temp folders.</summary>
public static class Concord021PolishTests
{
    // ---------- health plan --stale-days ----------

    private static HealthSource SlotsSource(string json) =>
        Assert.NotNull(JsonSerializer.Deserialize<HealthActionPlan>(json, Json.Options), "the JSON plan").Sources.First(s => s.Name == "eslifier-slots");

    [Test]
    public static void Health_plan_stale_days_sets_the_threshold()
    {
        using var sb = new Sandbox();
        // a note written three days ago
        var note = sb.State("eslifier-slots.json");
        File.WriteAllText(note, "{}");
        File.SetLastWriteTime(note, DateTime.Now.AddDays(-3));

        var (code, stdout, stderr) = sb.RunSplit("health", "plan", "--json", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "default: " + stderr);
        Assert.Equal("fresh", SlotsSource(stdout).State, "3 days old, the default limit is 7");

        (code, stdout, stderr) = sb.RunSplit("health", "plan", "--json", "--stale-days", "2", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "--stale-days 2: " + stderr);
        var src = SlotsSource(stdout);
        Assert.Equal("stale", src.State, "3 days old past a 2-day limit");
        Assert.Contains("3 days ago", src.Say, "says how old");

        (code, stdout, stderr) = sb.RunSplit("health", "plan", "--json", "--stale-days", "4", "--my-games", sb.MyGames);
        Assert.Equal(0, code, "--stale-days 4: " + stderr);
        Assert.Equal("fresh", SlotsSource(stdout).State, "3 days old within a 4-day limit");

        // the plain plan and fix take it too
        Assert.Equal(0, sb.Run("health", "plan", "--stale-days", "30", "--my-games", sb.MyGames).Code, "plain plan with --stale-days");
        Assert.Contains("--stale-days", sb.Run("help", "health").Text, "help names it");
    }

    [Test]
    public static void Health_plan_stale_days_rejects_what_is_no_positive_whole_number()
    {
        using var sb = new Sandbox();
        File.Delete(sb.State("health-plan.json"));
        foreach (var bad in new[] { "0", "-3", "abc", "1.5", "7d" })
        {
            var (code, stdout, stderr) = sb.RunSplit("health", "plan", "--json", "--stale-days", bad, "--my-games", sb.MyGames);
            Assert.Equal(1, code, $"--stale-days {bad} fails");
            Assert.Contains("--stale-days", stderr, $"names the option ({bad})");
            Assert.Contains("1 or more", stderr, $"says what it takes ({bad})");
            Assert.Equal("", stdout, $"no plan printed ({bad})");
        }
        Assert.False(File.Exists(sb.State("health-plan.json")), "no plan written on a bad value");
        var none = sb.RunSplit("health", "plan", "--stale-days");
        Assert.Equal(1, none.Code, "--stale-days without a number");
        var fix = sb.RunSplit("health", "fix", "--id", "logs-keep", "--stale-days", "zero");
        Assert.Equal(1, fix.Code, "fix checks it too");
        Assert.Contains("--stale-days 'zero'", fix.Err, "names the value");
    }

    // ---------- bisect cell init --data-dir ----------

    /// <summary>A minimal plugin: the TES4 record with HEDR and one MAST + DATA pair per master, nothing after it.</summary>
    private static byte[] Tes4(bool esm, params string[] masters)
    {
        var sub = new MemoryStream();
        void Field(string sig, byte[] v) { sub.Write(Encoding.ASCII.GetBytes(sig)); sub.Write(BitConverter.GetBytes((ushort)v.Length)); sub.Write(v); }
        var hedr = new byte[12];
        BitConverter.GetBytes(1.71f).CopyTo(hedr, 0);
        Field("HEDR", hedr);
        foreach (var m in masters) { Field("MAST", Encoding.ASCII.GetBytes(m + "\0")); Field("DATA", new byte[8]); }
        var all = new MemoryStream();
        all.Write("TES4"u8);
        all.Write(BitConverter.GetBytes((uint)sub.Length));
        all.Write(BitConverter.GetBytes(esm ? 1u : 0u));
        all.Write(new byte[12]);   // FormID, version control, form version
        sub.Position = 0;
        sub.CopyTo(all);
        return all.ToArray();
    }

    private static (int Code, string Out, string Err) Cli(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var (so, se) = (new StringWriter(), new StringWriter());
        Console.SetOut(so);
        Console.SetError(se);
        try { return (Concord.Cli.Program.Dispatch(args), so.ToString(), se.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    /// <summary>A Data folder: Skyrim.esm, Lib.esm (a master of two), A.esp, B.esp (needs Lib.esm), C.esp (needs B.esp and
    /// Lib.esm), D.esp; E.esp is in a second folder (an MO2 mod's own).</summary>
    private static (string Root, string Data, string Mod) Folders()
    {
        var root = Directory.CreateTempSubdirectory("concord-cellbisect-masters-").FullName;
        var data = Path.Combine(root, "Data");
        var mod = Path.Combine(root, "mods", "E Mod");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(mod);
        File.WriteAllBytes(Path.Combine(data, "Skyrim.esm"), Tes4(true));
        File.WriteAllBytes(Path.Combine(data, "Lib.esm"), Tes4(true, "Skyrim.esm"));
        File.WriteAllBytes(Path.Combine(data, "A.esp"), Tes4(false, "Skyrim.esm"));
        File.WriteAllBytes(Path.Combine(data, "B.esp"), Tes4(false, "Skyrim.esm", "Lib.esm"));
        File.WriteAllBytes(Path.Combine(data, "C.esp"), Tes4(false, "Skyrim.esm", "Lib.esm", "B.esp"));
        File.WriteAllBytes(Path.Combine(data, "D.esp"), Tes4(false, "Skyrim.esm"));
        File.WriteAllBytes(Path.Combine(mod, "E.esp"), Tes4(false, "Skyrim.esm", "D.esp"));
        return (root, data, mod);
    }

    [Test]
    public static void Read_masters_from_headers_keeps_the_list_only()
    {
        var (root, data, mod) = Folders();
        try
        {
            var notes = new List<string>();
            var m = CellBisect.ReadMasters(["Lib.esm", "A.esp", "B.esp", "C.esp", "D.esp", "E.esp", "Gone.esp"], [data, mod], notes);
            Assert.Equal("Lib.esm", string.Join("+", m["B.esp"]), "B.esp needs Lib.esm (Skyrim.esm is not in the list)");
            Assert.Equal("Lib.esm+B.esp", string.Join("+", m["c.esp"]), "C.esp in header order, any case");
            Assert.Equal("D.esp", string.Join("+", m["E.esp"]), "E.esp read from the second folder");
            Assert.False(m.ContainsKey("A.esp") || m.ContainsKey("Lib.esm"), "no master in the list: no entry");
            Assert.Contains("Gone.esp", string.Join(" | ", notes), "the plugin not found is named");

            File.WriteAllText(Path.Combine(data, "Bad.esp"), "not a plugin");
            notes.Clear();
            CellBisect.ReadMasters(["Bad.esp"], [data], notes);
            Assert.Contains("could not be read", string.Join(" | ", notes), "a damaged header is said, not thrown");

            var merged = CellBisect.MergeMasters(m, CellBisect.ParseMasters("B.esp=A.esp;D.esp=A.esp"));
            Assert.Equal("Lib.esm+A.esp", string.Join("+", merged["B.esp"]), "--masters adds to the header's");
            Assert.Equal("A.esp", string.Join("+", merged["D.esp"]), "--masters alone for a plugin the header ties to nothing");
            Assert.Equal("Lib.esm+B.esp", string.Join("+", CellBisect.MergeMasters(m, CellBisect.ParseMasters("C.esp=b.esp"))["C.esp"]), "no master twice");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void Init_with_data_dir_bisects_dependency_closed_without_masters()
    {
        var (root, data, mod) = Folders();
        try
        {
            var state = Path.Combine(root, "cell.json");
            var init = Cli("bisect", "cell", "init", "--cell", "Tamriel:5,-1", "--candidates", "A.esp,B.esp,C.esp,D.esp,E.esp",
                "--pinned", "Skyrim.esm,Lib.esm", "--data-dir", $"{data};{mod}", "--skip-baseline", "--skip-floor", "--state", state, "--json");
            Assert.Equal(0, init.Code, "init: " + init.Err);
            var j = JsonNode.Parse(init.Out)!.AsObject();
            var s = Assert.NotNull(CellBisect.Load(state), "state written");
            Assert.Equal("Skyrim.esm+Lib.esm+B.esp", string.Join("+", s.Masters["C.esp"]), "C.esp's masters among candidates and pinned, from its header");
            Assert.Equal("Skyrim.esm+D.esp", string.Join("+", s.Masters["E.esp"]), "E.esp's, from the mod folder");
            Assert.Contains("masters read from the plugin headers", string.Join(" | ", s.Notes), "said where the masters came from");
            Assert.Contains("masters read from the plugin headers", j.ToJsonString(), "and in the JSON");

            // every round, to the end: a plugin on has its masters on (dependency-closed), never a split that breaks one
            var culprit = "C.esp";
            for (var i = 0; i < 20 && !s.Done; i++)
            {
                var r = Assert.NotNull(s.Pending, "a pending round");
                var on = new HashSet<string>(r.Active, StringComparer.OrdinalIgnoreCase);
                foreach (var p in r.Active)
                    foreach (var m in s.Masters.GetValueOrDefault(p) ?? [])
                        Assert.True(on.Contains(m) || s.Pinned.Contains(m, StringComparer.OrdinalIgnoreCase), $"round {r.Number}: {p} on without its master {m}");
                if (r.Active.Contains("C.esp")) Assert.True(on.Contains("B.esp"), $"round {r.Number}: C.esp never without B.esp");
                var verdict = on.Contains(culprit) ? "crash" : "clean";
                var rec = Cli("bisect", "cell", "record", "--verdict", verdict, "--state", state);
                Assert.Equal(0, rec.Code, "record: " + rec.Err);
                s = CellBisect.Load(state)!;
            }
            Assert.True(s.Done, "the bisect ends");
            Assert.Contains("C.esp", string.Join(",", s.Found), "C.esp found: " + s.Result?.Say);
            Assert.False(s.Found.Contains("A.esp") || s.Found.Contains("D.esp"), "the innocent ones are not blamed");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void Init_data_dir_and_masters_merge_and_bad_folders_fail()
    {
        var (root, data, _) = Folders();
        try
        {
            var state = Path.Combine(root, "cell.json");
            // --masters adds A.esp to D.esp; the header gives C.esp -> B.esp; E.esp is not in this folder (said)
            var init = Cli("bisect", "cell", "init", "--cell", "3,4", "--candidates", "A.esp,B.esp,C.esp,D.esp,E.esp",
                "--data-dir", data, "--masters", "D.esp=A.esp", "--state", state);
            Assert.Equal(0, init.Code, "init: " + init.Err);
            var s = CellBisect.Load(state)!;
            Assert.Equal("B.esp", string.Join("+", s.Masters["C.esp"]), "from the header");
            Assert.Equal("A.esp", string.Join("+", s.Masters["D.esp"]), "from --masters");
            Assert.Contains("--masters added", init.Out, "says both were used");
            Assert.Contains("E.esp", init.Out, "the plugin not in the folder is named");

            // without --data-dir and without --masters: no masters, as before
            var plain = Cli("bisect", "cell", "init", "--cell", "3,4", "--candidates", "A.esp,B.esp", "--state", Path.Combine(root, "plain.json"));
            Assert.Equal(0, plain.Code, "plain init: " + plain.Err);
            Assert.Equal(0, CellBisect.Load(Path.Combine(root, "plain.json"))!.Masters.Count, "no masters given, none read");

            var gone = Cli("bisect", "cell", "init", "--cell", "3,4", "--candidates", "A.esp", "--data-dir", Path.Combine(root, "nope"), "--state", Path.Combine(root, "n.json"));
            Assert.Equal(1, gone.Code, "a folder that does not exist");
            Assert.Contains("--data-dir", gone.Err, "names the option");
            var empty = Cli("bisect", "cell", "init", "--cell", "3,4", "--candidates", "A.esp", "--data-dir", "--state", Path.Combine(root, "e.json"));
            Assert.Equal(1, empty.Code, "--data-dir without a folder");
            Assert.False(File.Exists(Path.Combine(root, "n.json")) || File.Exists(Path.Combine(root, "e.json")), "nothing written on a bad folder");
        }
        finally { Directory.Delete(root, true); }
    }
}
