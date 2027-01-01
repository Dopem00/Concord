using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Steward.PatchFind;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Repairs made while reading the VR and patch discovery changes by Piranha91 (0.2.5): an answer about nothing is
/// not "0" or "fine", and a normal Skyrim SE list keeps its answers. Every name here is made up.</summary>
public static class NothingToSearchTests
{
    private static void InTemp(Action<string> body)
    {
        var dir = Directory.CreateTempSubdirectory("concord-nothing-").FullName;
        try { body(dir); }
        finally { StewardFixtures.Clean(dir); }
    }

    private static string List(string root, string name) => StewardFixtures.Mo2Instance(root, name, "P",
        [("A", StewardFixtures.Files(("A.esp", StewardFixtures.Plugin([], "A"))), null), ("B", StewardFixtures.Files(("B.esp", StewardFixtures.Plugin([], "B"))), null)],
        StewardFixtures.Set("A.esp", "B.esp"));

    private static (string Out, JsonNode Doc) Pair(string dir, string target, params string[] roots)
    {
        var json = Path.Combine(dir, $"hits-{Guid.NewGuid():N}.json");
        var (code, o, e) = StewardFixtures.Capture((ow, ew) => PatchFindRun.Run(new PatchFindOptions(target, null, roots, null, [("A.esp", "B.esp")], Json: json), ow, ew));
        Assert.Equal(0, code, o + e);
        return (o, Assert.NotNull(StewardFixtures.ReadJson(json), "hit list"));
    }

    private static List<string> OtherLists(JsonNode doc) =>
        doc["sourcesNotSearched"]!.AsArray().Where(s => (string?)s!["kind"] == "other-lists").Select(s => (string)s!["why"]!).ToList();

    [Test]
    public static void PairWithoutAnotherListDoesNotSpeakForThisMachine() => InTemp(dir =>
    {
        var target = List(Path.Combine(dir, "one"), "Target");
        var (o, doc) = Pair(dir, target);
        Assert.False(o.Contains("anywhere on this machine", StringComparison.Ordinal), "one list is not this machine: " + o);
        Assert.Contains("NO PATCH in Target masters both", o, "what was searched");
        Assert.Contains("no other MO2 list was searched", OtherLists(doc).Single(), "named in the hit list");
        Assert.False((bool)doc["complete"]!, "incomplete");

        var empty = Directory.CreateDirectory(Path.Combine(dir, "empty")).FullName;
        Assert.Contains(empty, OtherLists(Pair(dir, target, empty).Doc).Single(), "the folder that held no list is named");

        var two = Path.Combine(dir, "two");
        List(two, "Other");
        (o, doc) = Pair(dir, target, two);
        Assert.Contains("NO PATCH anywhere on this machine masters both", o, "with another list searched the old sentence stays");
        Assert.Equal(0, OtherLists(doc).Count, "nothing left out");
    });

    [Test]
    public static void AListThatCannotBeReadIsNotSaidToBeMissing() => InTemp(dir =>
    {
        var target = List(Path.Combine(dir, "one"), "Target");
        var broken = Directory.CreateDirectory(Path.Combine(dir, "two", "Broken")).FullName;
        File.WriteAllText(Path.Combine(broken, "ModOrganizer.ini"), "[General]\n[Settings]\nmod_directory=relative/mods\n");
        var (o, doc) = Pair(dir, target, Path.Combine(dir, "two"));
        Assert.Contains("could be read", OtherLists(doc).Single(), "there is a list, it could not be read: " + o);
    });

    [Test]
    public static void AnEmptyDownloadFolderIsNothingToSearch() => InTemp(dir =>
    {
        var target = List(Path.Combine(dir, "one"), "Target");
        var pool = Directory.CreateDirectory(Path.Combine(dir, "pool")).FullName;
        var sz = Path.Combine(dir, "7z.exe");
        File.WriteAllText(sz, "never started: there is no archive");
        foreach (var what in new[] { "pool", "fomod" })
        {
            var json = Path.Combine(dir, what + ".json");
            var (code, o, e) = StewardFixtures.Capture((ow, ew) => what == "pool"
                ? PoolProbe.Run(new PoolProbeOptions(target, "P", pool, [], sz, Json: json), ow, ew)
                : FomodProbe.Run(new FomodProbeOptions(target, "P", pool, sz, Json: json), ow, ew));
            Assert.Equal(0, code, what + ": " + o + e);
            Assert.Contains("NOTHING TO SEARCH", o, what);
            var doc = Assert.NotNull(StewardFixtures.ReadJson(json), what + " hit list");
            Assert.False((bool)doc["complete"]!, what + " is not complete");
            Assert.True(doc["sourcesNotSearched"]!.AsArray().Any(s => (string?)s!["kind"] == "download-pool"), what + " names the folder");
        }
    });

    [Test]
    public static void HealthDoesNotCallAnUnreadCheckFine()
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        HealthLine Line(string area) => HealthCheck.Build(ws, DateTime.Now).Lines.Single(l => l.Area == area);
        void Crashes(CrashReport r) => Json.Write(sb.State("crashes.json"), r);

        Crashes(new CrashReport { Folder = Path.Combine(sb.Root, "no such folder") });
        Assert.Equal("unknown", Line("Crashes").Level, "no folder, no answer");
        Crashes(new CrashReport { Folder = sb.Root, Logs = 2, Unparsed = ["crash-a.log", "crash-b.log"] });
        Assert.Equal("look", Line("Crashes").Level, "logs that could not be read");
        Assert.Contains("2 crash logs could not be read", Line("Crashes").Say, "how many");
        Crashes(new CrashReport { Folder = sb.Root });
        Assert.Equal("ok", Line("Crashes").Level, "a folder without crash logs is still good news");

        void Plan(string json) => File.WriteAllText(sb.State("updates-plan.json"), json);
        Plan("""{"linked":0,"not_asked":0,"verdicts":{}}""");
        Assert.Equal("unknown", Line("Updates").Level, "no mod compared");
        // the plan's own word for "you have the newest file"
        Plan("""{"linked":3,"not_asked":0,"verdicts":{"CURRENT":3}}""");
        Assert.Equal("ok", Line("Updates").Level, "three compared, none newer");
        Plan("""{"linked":3,"not_asked":0,"verdicts":{"NO-FILEID":3}}""");
        Assert.Equal("unknown", Line("Updates").Level, "three mods, and none could be compared");

        File.WriteAllText(sb.State("hccheck.json"), "{}");
        File.WriteAllText(sb.State("health.json"), """{"missing_masters":[]}""");
        Assert.Equal("ok", Line("Plugins").Level, "both checks ran");
        File.Delete(sb.State("health.json"));
        Assert.Equal("unknown", Line("Plugins").Level, "the masters were never checked");
    }

    [Test]
    public static void WithoutTheCrashFolderNoSessionProvesAFix() => InTemp(dir =>
    {
        var store = Path.Combine(dir, "crash-loop.json");
        var day = new DateTime(2026, 12, 20, 12, 0, 0);
        CrashLoop.Track(store, CrashLoop.ParseSignature("SomeMod.dll+4C5F")!, "SomeMod", "updated SomeMod", null, day);
        PlayedSession[] played = [new(day.AddHours(1), day.AddHours(2), "a session")];
        var logs = Path.Combine(dir, "SKSE");
        Assert.Equal(CrashFixStatus.PendingVerification, CrashLoop.VerifyOutcome(store, logs, played, 1, day.AddHours(5)).Single().Status, "nothing could be read");
        Directory.CreateDirectory(logs);
        Assert.Equal(CrashFixStatus.Resolved, CrashLoop.VerifyOutcome(store, logs, played, 1, day.AddHours(5)).Single().Status, "an empty folder is a clean session");
    });

    [Test]
    public static void CrashAndLogCommandsStillWorkWhenTheMo2ListIsGone()
    {
        using var sb = new Sandbox();
        var logs = Directory.CreateDirectory(Path.Combine(sb.Root, "logs")).FullName;
        string[][] commands = [["crash", "loop", "verify", "--dir", logs], ["logs", "keep", "--my-games", sb.MyGames], ["ledger", "mark-good", "--my-games", sb.MyGames]];
        var before = commands.Select(c => sb.Run(c).Code).ToList();
        File.Delete(Path.Combine(sb.Root, "ModOrganizer.ini"));
        foreach (var (c, code) in commands.Zip(before))
        {
            var (now, text) = sb.Run(c);
            Assert.Equal(code, now, $"'{string.Join(' ', c)}' needs no MO2 list: {text}");
        }
    }

    [Test]
    public static void TextInsideABinIsDamagedAndABigCountAsksForNoMemory()
    {
        static bool Damaged(string name, string text)
        {
            try { AddressLibrary.Parse(Encoding.UTF8.GetBytes(text), name); return false; }
            catch (InvalidDataException) { return true; }
        }
        Assert.True(Damaged("versionlib-1-6-1170-0.bin", "id,offset\n1,0.324.0\n5115,0089dc0\n"), "the game cannot read text in a .bin");
        Assert.False(Damaged("version-1-4-15-0.csv", "id,offset\n1,0.324.0\n5115,0089dc0\n"), "the VR file is text");
        var start = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(Damaged("version-1-4-15-0.csv", "id,offset\n100000000,0.324.0\n5115,0089dc0\n"), "a count that is not true");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - start < 10_000_000, "no gigabytes for a damaged count");
    }

    [Test]
    public static void OnlyTheGamesOneDotSevenIsAGameVersion()
    {
        static bool Runtime(string line)
        {
            var row = new PlanRow
            {
                Folder = "Some Mod", ModId = "8004", Installed = "1.6", Verdict = "OUTDATED",
                Successor = new Concord.Core.Update.LiveFile(401, "Some Mod", "1.7", "MAIN", 2000, 0, [line]), Changelog = line,
            };
            UpdatePlan.Tier(row, [], hasDll: false);
            return row.ChangelogFlags.Contains("runtime");
        }
        foreach (var own in new[] { "1.7: fixed a typo", "Fixes since 1.7", "version 1.7 of the mod" }) Assert.False(Runtime(own), $"'{own}' is the mod's own version");
        foreach (var game in new[] { "AE 1.7 Support", "works with 1.7.104", "Skyrim 1.7 is supported" }) Assert.True(Runtime(game), $"'{game}' is the game");
    }

    [Test]
    public static void SkseForTheFlatGameIsNotSksevr()
    {
        var type = typeof(NexusFacts).GetNestedType("HostFacts", BindingFlags.NonPublic)!;
        string? Satisfies(bool vr, string name)
        {
            var host = Activator.CreateInstance(type, true)!;
            type.GetField("Skse")!.SetValue(host, "game folder");
            type.GetField("Vr")!.SetValue(host, vr);
            return (string?)type.GetMethod("Satisfies")!.Invoke(host, [name]);
        }
        Assert.Equal("SKSE (game folder)", Satisfies(false, "SKSE64"), "the words an SE list always had");
        Assert.Equal("SKSE (game folder)", Satisfies(false, "Skyrim Script Extender for SE, AE and VR"), "a page that names all three");
        Assert.True(Satisfies(false, "SKSEVR") == null, "SE has no SKSEVR");
        Assert.Equal("SKSEVR (game folder)", Satisfies(true, "SKSEVR"), "VR has it");
    }

    [Test]
    public static void SkseInARootFolderCountsForTheProfileThatHasIt() => InTemp(dir =>
    {
        var game = Directory.CreateDirectory(Path.Combine(dir, "game")).FullName;
        var boot = Directory.CreateDirectory(Path.Combine(dir, "mods", "Boot", "Root")).FullName;
        foreach (var (profile, mods) in new[] { ("Selected", "-Boot\n"), ("Mine", "+Boot\n") })
        {
            Directory.CreateDirectory(Path.Combine(dir, "profiles", profile));
            File.WriteAllText(Path.Combine(dir, "profiles", profile, "modlist.txt"), mods);
            File.WriteAllText(Path.Combine(dir, "profiles", profile, "plugins.txt"), "");
        }
        File.WriteAllText(Path.Combine(dir, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=Selected\n");
        // any file with a version stands in for the game: its version names the SKSE file that belongs to it
        var some = typeof(object).Assembly.Location;
        File.Copy(some, Path.Combine(game, "SkyrimSE.exe"));
        var inst = new Instance(dir);
        var v = SkseDlls.Versions(inst).Runtime!.Split('.');
        File.Copy(some, Path.Combine(boot, $"skse64_{v[0]}_{v[1]}_{v[2]}.dll"));
        Assert.True(SkseDlls.Versions(new Profile(inst, "Selected")).Skse == null, "off in this profile");
        Assert.True(SkseDlls.Versions(new Profile(inst, "Mine")).Skse != null, "on in this one, whatever MO2 has selected");
    });

    [Test]
    public static void OneUnreadListAmongOthersIsSaidToo() => InTemp(dir =>
    {
        var target = List(Path.Combine(dir, "one"), "Target");
        var more = Path.Combine(dir, "two");
        List(more, "Other");
        var broken = Directory.CreateDirectory(Path.Combine(more, "Broken")).FullName;
        File.WriteAllText(Path.Combine(broken, "ModOrganizer.ini"), "[General]\n[Settings]\nmod_directory=relative/mods\n");
        var (o, _) = Pair(dir, target, more);
        Assert.False(o.Contains("anywhere on this machine", StringComparison.Ordinal), "one list was not read: " + o);
        Assert.Contains("1 could not be read", o, "how many");
    });

    [Test]
    public static void SkyrimVrLoadsItsOwnMasterAndReadsItsOwnIni() => InTemp(dir =>
    {
        Instance Make(string name, string exe)
        {
            var root = Directory.CreateDirectory(Path.Combine(dir, name)).FullName;
            var game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            File.WriteAllText(Path.Combine(game, exe), "x");
            Directory.CreateDirectory(Path.Combine(root, "mods"));
            Directory.CreateDirectory(Path.Combine(root, "profiles", "P"));
            foreach (var f in new[] { "modlist.txt", "plugins.txt", "loadorder.txt" }) File.WriteAllText(Path.Combine(root, "profiles", "P", f), "");
            File.WriteAllText(Path.Combine(root, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=P\n");
            return new Instance(root);
        }
        var (se, vr) = (Make("se", "SkyrimSE.exe"), Make("vr", "SkyrimVR.exe"));
        Assert.Equal(5, Concord.Core.Vfs.VirtualData.ActivePluginsInOrder(new Profile(se, "P")).Count, "SE has five masters, as before");
        Assert.Equal("SkyrimVR.esm", Concord.Core.Vfs.VirtualData.ActivePluginsInOrder(new Profile(vr, "P"))[^1], "VR has a sixth");
        Assert.Equal("Skyrim.ini SkyrimVR.ini", $"{se.MainIni} {vr.MainIni}", "the INI each game reads");
    });

    [Test]
    public static void OnlyAnUpdateThatSpeaksForVrPassesOnVr()
    {
        static bool Warned(string line)
        {
            var row = new PlanRow
            {
                Folder = "Some Mod", ModId = "8004", Installed = "1.0", Verdict = "OUTDATED",
                Successor = new Concord.Core.Update.LiveFile(401, "Some Mod", "1.1", "MAIN", 2000, 0, [line]), Changelog = line,
            };
            UpdatePlan.Tier(row, [], hasDll: true, vr: true);
            return row.Why.Any(w => w.StartsWith("Skyrim VR 1.4.15", StringComparison.Ordinal));
        }
        foreach (var no in new[] { "small fix", "no VR support", "VR is not supported", "VR: not supported", "VR isn't supported", "VR support removed", "VR version is not supported" }) Assert.True(Warned(no), $"'{no}'");
        foreach (var yes in new[] { "added VR support", "VR: fixed a crash. AE is not changed", "works on VR, removed an old file" }) Assert.False(Warned(yes), $"'{yes}' names VR");
    }
}
