using Concord.Core.Chronicle;

namespace Concord.Tests;

/// <summary>The Chronicle's manual compaction tool on a mirror written here in JsonUtil's layout: only runs of older
/// entries the same people know are compacted, the facts are listed and checked verbatim, and the import file counts each
/// start after the compactions before it.</summary>
public static class ChronicleCompactTests
{
    private const string Id = "qs.journey_000";

    private static string Mirror()
    {
        string E(int day, string place, string text, string seen) => $"[{day} Last Seed 4E 201, 09:00, {place}] {text}{(seen.Length > 0 ? $" Seen by: {seen}." : "")}";
        var entries = new[]
        {
            E(17, "Whiterun", "began - a caravan trip. Ulfric Stormcloak paid 500 gold for the cargo.", "Hulda"),
            E(17, "Whiterun", "the cargo was moved to the cellar; the guard said 'no visitors'.", "Hulda"),
            E(18, "Riverwood", "Ella worked 3 days at the mill.", "Hulda"),
            E(19, "Riverwood", "a stranger asked about the cargo.", "Alvor"),
            E(20, "Riverwood", "decided: wait one more week.", ""),
            E(21, "Riverwood", "Ella tried to leave early and was stopped.", ""),
            E(22, "Riverwood", "the toll grew by 200 gold.", ""),
            E(23, "Falkreath", "the cargo was sold on.", ""),
        };
        var known = new[] { "w:4321,;r:", "w:4321,;r:", "w:4321,;r:", "w:777,;r:", "w:;r:", "w:;r:", "w:;r:", "w:;r:" };
        string List(IEnumerable<string> xs) => "[" + string.Join(",", xs.Select(x => System.Text.Json.JsonSerializer.Serialize(x))) + "]";
        var json = "{\n\t\"string\" : { \"player_status\" : \"travelling\" },\n\t\"stringList\" : {\n" +
                   $"\t\t\"{Id}\" : {List(["Journey ({Id}, ongoing; now: on the road) | People: buyer: Ulfric Stormcloak; carter: Ella | - ..."])},\n" +
                   $"\t\t\"{Id}.entries\" : {List(entries)},\n" +
                   $"\t\t\"{Id}.known\" : {List(known)}\n\t}}\n}}";
        var dir = Directory.CreateTempSubdirectory("concord-chronicle-").FullName;
        var f = Path.Combine(dir, "ABC123.json");
        File.WriteAllText(f, json);
        return f;
    }

    [Test]
    public static void Plans_only_runs_the_same_people_know()
    {
        var plan = ChronicleCompact.Plan(Mirror(), keep: 1, minRun: 3);
        Assert.Equal("ABC123", plan.Save, "the save id is the mirror's name");
        Assert.Equal(2, plan.Compactions.Count, "two runs of 3+: entries 0-2 (Hulda saw them), 4-6 (no witness); the newest stays");
        var a = plan.Compactions[0];
        Assert.Equal((0, 3), (a.Start, a.Original.Count), "the first run");
        Assert.Equal((4, 3), (plan.Compactions[1].Start, plan.Compactions[1].Original.Count), "the second run (entry 3 has another witness)");
        Assert.Equal("[17 Last Seed 4E 201, 09:00 - 18 Last Seed 4E 201, 09:00, Whiterun; Riverwood]", a.Prefix, "when and where, by code");
        Assert.Equal(" Seen by: Hulda.", a.Seen, "the shared witnesses stay");
        foreach (var f in new[] { "Ulfric Stormcloak", "Ella", "500", "3", "no visitors" })
            Assert.True(a.Facts.Contains(f), $"fact '{f}' ({string.Join(" | ", a.Facts)})");
        Assert.Contains("Ella", string.Join("|", plan.Compactions[1].Facts), "a participant's name opening a sentence is a fact");
    }

    [Test]
    public static void Check_holds_every_fact_verbatim()
    {
        var plan = ChronicleCompact.Plan(Mirror(), keep: 1, minRun: 3);
        Assert.True(ChronicleCompact.Check(plan).Any(p => p.Contains("no body")), "unwritten bodies are refused");
        plan.Compactions[0].Body = "Ulfric Stormcloak paid 500 gold for the cargo, kept it in the cellar ('no visitors'), and Ella worked 3 days at the mill.";
        plan.Compactions[1].Body = "Ella waited a week longer, tried to leave early and was stopped; the toll grew by 200 gold.";
        Assert.Equal(0, ChronicleCompact.Check(plan).Count, string.Join("; ", ChronicleCompact.Check(plan)));
        plan.Compactions[1].Body = "Ella waited longer, left early and was stopped; the toll grew.";
        Assert.True(ChronicleCompact.Check(plan).Any(p => p.Contains("drops '200'")), "a dropped number is named");
        plan.Compactions[1].Body = "Ella said \"never\" and the toll grew by 200 gold.";
        Assert.True(ChronicleCompact.Check(plan).Any(p => p.Contains("double quote")), "text the runtime would change is refused");
    }

    [Test]
    public static void Import_counts_starts_after_earlier_compactions()
    {
        var plan = ChronicleCompact.Plan(Mirror(), keep: 1, minRun: 3);
        plan.Compactions[0].Body = "x";
        plan.Compactions[1].Body = "y";
        using var doc = System.Text.Json.JsonDocument.Parse(ChronicleCompact.ImportJson(plan));
        var list = doc.RootElement.GetProperty("compactions").EnumerateArray().ToList();
        Assert.Equal(0, list[0].GetProperty("start").GetInt32(), "the first starts where it was");
        Assert.Equal(2, list[1].GetProperty("start").GetInt32(), "the second moved up by the two entries the first removed");
        Assert.Equal(3, list[1].GetProperty("original").GetArrayLength(), "its originals, for the runtime's own check");
        Assert.True(list[0].GetProperty("summary").GetString()!.StartsWith("[17 Last Seed"), "the entry is prefix + body + witnesses");
    }

    private static CompactionPlan Written()
    {
        var plan = ChronicleCompact.Plan(Mirror(), keep: 1, minRun: 3);
        plan.Compactions[0].Body = "Ulfric Stormcloak bought Ella for 500 gold, kept her in the cellar ('no visitors') and worked her 3 days at the mill.";
        plan.Compactions[1].Body = "Ella was kept a week longer, tried to run and was caught; the debt grew by 200 gold.";
        return plan;
    }

    [Test]
    public static void A_save_name_with_a_folder_is_refused_and_nothing_is_written()
    {
        // review 22 Dec, C8: the plan's save went into a file name unchecked
        var plan = Written();
        Assert.Equal(0, ChronicleCompact.Check(plan).Count, "the written plan passes");
        plan.Save = @"..\..\escape";
        Assert.True(ChronicleCompact.Check(plan).Any(p => p.Contains("no save name")), "check names it");
        var root = Directory.CreateTempSubdirectory("concord-compact-put-").FullName;
        var mod = Path.Combine(root, "mod");
        try { ChronicleCompact.Put(plan, mod, Path.Combine(root, "backups")); Assert.True(false, "put refuses it"); }
        catch (InvalidDataException e) { Assert.Contains("no save name", e.Message, "the words"); }
        Assert.False(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any(), "nothing written");
        plan.Save = "ABC123";
        var written = ChronicleCompact.Put(plan, mod, Path.Combine(root, "backups"));
        Assert.Equal(Path.Combine(mod, "SKSE", "Plugins", "Concord", "Chronicle"), Path.GetDirectoryName(written), "a plain save name lands in the Chronicle's folder");
    }

    [Test]
    public static void Compact_put_and_the_mirror_search_find_the_folder_the_installer_made()
    {
        // 0.2.0 review, LATER 3: the installer writes into houseCARL's folder; only "Concord Chronicle" was looked for
        const string rel = "SKSE/Plugins/Concord/Chronicle/";
        foreach (var folder in new[] { "houseCARL - Concord Chronicle", "Concord Chronicle" })
        {
            using var s = new Sandbox();
            s.Write($"mods/{folder}/Concord Chronicle.esp", "x");
            s.Write($"mods/{folder}/{rel}ABC123.json", "{}");
            s.Write("profiles/Concord Test/modlist.txt", $"+{folder}\n+Config Mod\n+Dll Mod\n");
            s.Write("profiles/Concord Test/plugins.txt", "*Concord Chronicle.esp\n");
            s.Write("profiles/Concord Test/" + Concord.Core.Deliver.Installer.Marker, "test");
            var mod = Path.Combine(s.Root, "mods", folder);
            Assert.Equal(1, ChronicleCompact.Mirrors(new Concord.Core.Mo2.Instance(s.Root)).Count, folder + ": the mirror file is found once");
            var file = Path.Combine(s.Root, "plan.json");
            Concord.Core.Util.Json.Write(file, Written());
            var was = Concord.Cli.Program.InstallBlockers;
            try
            {
                Concord.Cli.Program.InstallBlockers = () => [];
                var (code, text) = s.Run("chronicle", "compact", "put", file, "--to", "Concord Test");
                Assert.Equal(0, code, folder + ": " + text);
                Assert.Contains(mod, text, "written into that folder");
                s.Write("profiles/Concord Test/modlist.txt", $"-{folder}\n+Config Mod\n+Dll Mod\n");
                (code, text) = s.Run("chronicle", "compact", "put", file, "--to", "Concord Test");
                Assert.True(code != 0 && text.Contains("not installed and enabled"), "a disabled one is refused: " + text);
            }
            finally { Concord.Cli.Program.InstallBlockers = was; }
        }
    }

    [Test]
    public static void Compact_put_refuses_while_MO2_or_the_game_runs()
    {
        using var s = new Sandbox();
        var file = Path.Combine(s.Root, "plan.json");
        Concord.Core.Util.Json.Write(file, Written());
        var was = Concord.Cli.Program.InstallBlockers;
        try
        {
            Concord.Cli.Program.InstallBlockers = () => ["SkyrimSE"];
            var (code, text) = s.Run("chronicle", "compact", "put", file);
            Assert.True(code != 0, "refused: " + text);
            Assert.Contains("close SkyrimSE first", text, "the install's words");
            Assert.Contains("nothing written", text, "and that nothing was written");
        }
        finally { Concord.Cli.Program.InstallBlockers = was; }
    }
}
