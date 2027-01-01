using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Lane guifold1221 (21 Dec 2026): Grok's p351 notes on the slim window's command-line fixes, and the game logs
/// folder a Concord user on Nexus asked for ("it was having problems finding my logs, you might want to add a way to
/// change where it looks for logs").</summary>
public static class GuiFoldTests
{
    private static JsonObject Obj(string text) => JsonNode.Parse(text)!.AsObject();

    private static void Throws<T>(Action run, string what) where T : Exception
    {
        try { run(); }
        catch (T) { return; }
        throw new AssertException(what + ": no " + typeof(T).Name);
    }

    /// <summary>Runs with CONCORD_DOCUMENTS and LOCALAPPDATA in fresh temp folders (tools.json lives in LOCALAPPDATA),
    /// and puts the runner's back afterwards.</summary>
    internal static void WithHome(Action<string> run)
    {
        var home = Directory.CreateTempSubdirectory("concord-logs-").FullName;
        var (docs, lad) = (Environment.GetEnvironmentVariable("CONCORD_DOCUMENTS"), Environment.GetEnvironmentVariable("LOCALAPPDATA"));
        Environment.SetEnvironmentVariable("CONCORD_DOCUMENTS", Path.Combine(home, "Documents"));
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(home, "AppData", "Local"));
        try { run(home); }
        finally
        {
            Environment.SetEnvironmentVariable("CONCORD_DOCUMENTS", docs);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", lad);
            try { Directory.Delete(TestSupport.Fence.Own(Path.GetTempPath(), home), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Edition(string home, string edition, string? log = null, DateTime? at = null)
    {
        var dir = Directory.CreateDirectory(Path.Combine(home, "Documents", "My Games", edition)).FullName;
        if (log != null)
        {
            var f = Path.Combine(dir, log);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "log");
            File.SetLastWriteTime(f, at ?? DateTime.Now);
        }
        return dir;
    }

    private static (int Code, string Text) Cli(params string[] args)
    {
        var sw = new StringWriter();
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(sw);
        Console.SetError(sw);
        try { return (Concord.Cli.Program.Dispatch(args), sw.ToString()); }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    /// <summary>Grok p351 (2): with no install time (an archive, a match by folder name) or no crash time, the line said
    /// "this crash is older than the fix" without grounds. Now it names the fix as installed and nothing more; with both
    /// times it says older or after as before. A DLL check (no crash) never says "this crash".</summary>
    [Test]
    public static void An_installed_fix_without_both_times_says_nothing_about_older_or_newer()
    {
        var f = KnownFixes.Load().First(x => x.Id == "papyrus-long-string");
        var noTime = KnownFixRef.Of(f) with { InstalledIn = "Some Mod", InstalledFile = "x.bsa" };
        Assert.False(noTime.OrderKnown, "no install time: the order is not known");
        Assert.Contains("INSTALLED FIX: Papyrus Long String Fix is in the list already (mod \"Some Mod\", x.bsa)", noTime.Say, "said as installed");
        Assert.False(noTime.Say.Contains("older"), "no older-than-the-fix claim: " + noTime.Say);
        Assert.False(noTime.Say.Contains("AFTER"), "nor an after claim");

        using var s = new Sandbox(new Dictionary<string, string> { ["mods/LSF/SKSE/Plugins/PapyrusLongStringFix.dll"] = "x" });
        var data = VirtualData.Build(Workspace.Open(s.Ws).OpenProfile(new Instance(s.Root)));
        var dll = KnownFixRef.Of(f, data, null);
        Assert.Equal("LSF", dll.InstalledIn, "installed");
        Assert.False(dll.OrderKnown, "no crash time (a DLL check)");
        Assert.False(dll.Say.Contains("this crash"), "a DLL check never says this crash: " + dll.Say);
        var older = KnownFixRef.Of(f, data, DateTime.Now.AddYears(-1));
        Assert.True(older.OrderKnown, "both times");
        Assert.Contains("older than the fix", older.Say, "with both times: older");
        var json = Obj(System.Text.Json.JsonSerializer.Serialize(dll, Json.Options));
        Assert.Equal(false, json["order_known"]?.GetValue<bool>(), "the window reads order_known");
    }

    /// <summary>fix_cli READY (no-AI 3, not done): concord session named a fix the list already has as one to install.
    /// With the profile's files it says INSTALLED FIX, as concord crashes does.</summary>
    [Test]
    public static void The_session_report_says_an_installed_fix_as_installed()
    {
        using var s = new Sandbox(new Dictionary<string, string> { ["mods/Chicken Soup/SKSE/Plugins/ChickenSoup.dll"] = "x" });
        var skse = Path.Combine(s.Root, "My Games", "SKSE");
        var tw = Directory.CreateDirectory(Path.Combine(skse, CrashLogs.TrainwreckFolder)).FullName;
        File.WriteAllText(Path.Combine(tw, "2026-12-18-02-30-00.log"), string.Join("\n",
            "SkyrimSE v1.6.1170", "trainwreck v1.4.0", "",
            "Unhandled exception \"EXCEPTION_ACCESS_VIOLATION\" at 0x7FF60C0CFDD3 SkyrimSE.exe+026FDD3", "",
            "PROBABLE CALL STACK:", "    [0 ] 0x7FF60C0CFDD3 SkyrimSE.exe+026FDD3", "        mov dword ptr [rax+134h],3F800000h", ""));
        var without = SessionReport.Crashes(skse, null, null, SessionRules.Load(null), null).Single();
        Assert.True(without.KnownFixes.Any(k => k.StartsWith("KNOWN FIX: Chicken Soup", StringComparison.Ordinal)), "without the files: one to install");
        var data = VirtualData.Build(Workspace.Open(s.Ws).OpenProfile(new Instance(s.Root)));
        var with = SessionReport.Crashes(skse, null, null, SessionRules.Load(null), null, data).Single();
        Assert.True(with.KnownFixes.Any(k => k.StartsWith("INSTALLED FIX: Chicken Soup", StringComparison.Ordinal) && k.Contains("older than the fix")),
            $"with them: installed, the crash older ({string.Join(" / ", with.KnownFixes)})");
    }

    /// <summary>Grok p351 (3): setup runs beside the writers but two setups wrote the same three reports. They take turns
    /// on state\.setup.lock, which is not the writers' lock.</summary>
    [Test]
    public static void Setups_take_turns_but_not_with_the_writers()
    {
        var root = Directory.CreateTempSubdirectory("concord-setuplock-").FullName;
        try
        {
            using (var writer = WorkspaceLock.Acquire(root, TimeSpan.FromSeconds(1)))
            using (var setup = WorkspaceLock.Acquire(root, TimeSpan.FromSeconds(1), file: WorkspaceLock.SetupLock))
            {
                Assert.True(WorkspaceLock.Held(root), "the writer holds its lock");
                string? waited = null;
                Throws<IOException>(() => WorkspaceLock.Acquire(root, TimeSpan.FromMilliseconds(700), m => waited = m, file: WorkspaceLock.SetupLock),
                    "a second setup waits for the first");
                Assert.Contains("another concord setup", waited ?? "", "and says what it waits for");
            }
            using var again = WorkspaceLock.Acquire(root, TimeSpan.FromSeconds(1), file: WorkspaceLock.SetupLock);
            Assert.False(WorkspaceLock.Held(root), "the setup lock is not the writers' lock");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    /// <summary>The game logs folder, detection: the My Games folder of the edition whose skse64.log or Papyrus.0.log is
    /// newest (a GOG game beside an old Special Edition folder); no logs anywhere = the Special Edition's usual folder.</summary>
    [Test]
    public static void Detect_picks_the_edition_with_the_newest_logs()
    {
        WithHome(home =>
        {
            var place = GameFolders.Resolve();
            Assert.Equal("default", place.Source, "nothing there: the default");
            Assert.Equal(Path.Combine(home, "Documents", "My Games", "Skyrim Special Edition"), place.MyGames, "the Special Edition's folder");
            var se = Edition(home, "Skyrim Special Edition", @"SKSE\skse64.log", DateTime.Now.AddDays(-30));
            var gog = Edition(home, "Skyrim Special Edition GOG", @"Logs\Script\Papyrus.0.log", DateTime.Now.AddHours(-1));
            Edition(home, "Skyrim VR");
            place = GameFolders.Resolve();
            Assert.Equal("detected", place.Source, "detected");
            Assert.Equal(gog, place.MyGames, "the GOG folder, its log is newer");
            Assert.Contains("2 editions", place.Why, "the reason names the choice");
            Assert.Equal(3, place.Seen.Count, "every edition folder there is seen");
            Assert.Equal(Path.Combine(gog, "SKSE"), Concord.Core.SkyrimNet.SnLog.DefaultFolder(), "the SKSE readers follow");
            Assert.Equal(gog, GameLogs.DefaultMyGames(), "the Papyrus and crash readers follow");
            File.SetLastWriteTime(Path.Combine(se, "SKSE", "skse64.log"), DateTime.Now);
            Assert.Equal(se, GameFolders.MyGames(), "a newer start of the other edition moves it back");
        });
    }

    /// <summary>The setting wins over detection, a run's own folder wins over the setting; a folder given as its SKSE
    /// folder or a log file in it means the My Games folder; a folder that is gone falls back to detection, with a note.</summary>
    [Test]
    public static void Setting_wins_over_detect_and_a_flag_wins_over_the_setting()
    {
        WithHome(home =>
        {
            var se = Edition(home, "Skyrim Special Edition", @"SKSE\skse64.log");
            var other = Directory.CreateDirectory(Path.Combine(home, "Elsewhere", "My Games", "Skyrim Special Edition", "SKSE")).FullName;
            File.WriteAllText(Path.Combine(other, "skse64.log"), "log");
            var otherRoot = Path.GetDirectoryName(other)!;
            Assert.Equal(otherRoot, GameFolders.Set(other), "the SKSE folder means its My Games folder");
            var place = GameFolders.Resolve();
            Assert.Equal(("setting", otherRoot), (place.Source, place.MyGames), "the setting wins over the detected folder");
            Assert.Equal(otherRoot, GameFolders.Normalize(Path.Combine(other, "skse64.log")), "a dropped log file means its folder");
            Assert.Equal(se, GameFolders.Normalize(Path.Combine(se, "Logs", "Script")), "Logs\\Script too");
            var flag = GameFolders.Resolve(se);
            Assert.Equal(("flag", se), (flag.Source, flag.MyGames), "a run's --my-games wins over the setting");
            Assert.Equal(Path.Combine(otherRoot, "SKSE"), Concord.Core.SkyrimNet.SnLog.DefaultFolder(), "the readers use the setting");
            Assert.Equal(se, GameLogs.Read(se).MyGames, "a reader given a folder reads that one");
            Throws<ArgumentException>(() => GameFolders.Set(Path.Combine(home, "nope")), "a folder that is not there is refused");

            Directory.Delete(Path.Combine(home, "Elsewhere"), true);
            place = GameFolders.Resolve();
            Assert.Equal(("detected", se), (place.Source, place.MyGames), "a folder set that is gone: detection again");
            Assert.True(place.Notes.Any(n => n.Contains("is gone")), "with a note");
            Assert.True(GameFolders.Reset(), "forget");
            Assert.False(GameFolders.Reset(), "nothing left to forget");
        });
    }

    /// <summary>concord tools set logs / forget logs / logs where [--json]: which folder each reader uses, why, and what
    /// is missing; a run's --my-games shows as the flag.</summary>
    [Test]
    public static void Logs_where_says_each_readers_folder_and_why()
    {
        WithHome(home =>
        {
            var se = Edition(home, "Skyrim Special Edition", @"SKSE\skse64.log");
            File.WriteAllText(Path.Combine(se, "SKSE", "crash-2026-12-21-08-00-00.log"), "CRASH TIME: 2026-12-21 08:00:00");
            var (code, text) = Cli("logs", "where", "--json");
            Assert.Equal(0, code, "logs where runs without a workspace: " + text);
            var j = Obj(text[text.IndexOf('{')..]);
            Assert.Equal("detected", j["source"]!.GetValue<string>(), "source");
            Assert.Equal(se, j["my_games"]!.GetValue<string>(), "folder");
            var readers = j["readers"]!.AsArray().Select(r => r!.AsObject()).ToDictionary(r => r["id"]!.GetValue<string>());
            Assert.True(readers["crashes"]["found"]!.GetValue<bool>(), "the crash log is found");
            Assert.True(readers["skse"]["found"]!.GetValue<bool>(), "SKSE's log is found");
            Assert.False(readers["papyrus"]["found"]!.GetValue<bool>(), "no Papyrus log");
            Assert.True(j["missing"]!.AsArray().Any(m => m!.GetValue<string>().Contains("bEnableLogging")), "missing: the Papyrus log, with why");

            var other = Directory.CreateDirectory(Path.Combine(home, "Logs here")).FullName;
            (code, text) = Cli("tools", "set", "logs", other);
            Assert.Equal(0, code, "tools set logs: " + text);
            Assert.Contains("every log reader looks here now", text, "says what it does");
            (code, text) = Cli("logs", "where");
            Assert.Contains("game logs folder: " + other, text, "logs where names the folder set");
            Assert.Contains("the folder you set", text, "and why");
            Assert.Contains("concord tools forget logs", text, "and how to go back");
            (code, text) = Cli("logs", "where", "--json", "--my-games", se);
            Assert.Equal("flag", Obj(text[text.IndexOf('{')..])["source"]!.GetValue<string>(), "a run's --my-games wins");
            (code, text) = Cli("tools", "list");
            Assert.Contains("set: " + other, text, "tools list shows the folder set");
            (code, text) = Cli("tools", "forget", "logs");
            Assert.Contains("game logs folder forgotten", text, "forget");
            Assert.Equal(se, GameFolders.MyGames(), "detected again");
            (code, text) = Cli("tools", "set", "logs", Path.Combine(home, "nope"));
            Assert.Equal(1, code, "a folder that is not there: " + text);
            Assert.False(Concord.Cli.Program.Writes(["logs", "where"]), "logs where takes no workspace lock");
        });
    }

    /// <summary>The saves folder follows the same My Games folder, under the sLocalSavePath the profile's own Skyrim.ini
    /// sets (MO2 LocalSettings=true), else Saves; a profile with local saves keeps its own.</summary>
    [Test]
    public static void Saves_follow_sLocalSavePath_of_the_profiles_own_ini()
    {
        using var s = new Sandbox();
        var profile = Workspace.Open(s.Ws).OpenProfile(new Instance(s.Root));
        var games = Directory.CreateDirectory(Path.Combine(s.Root, "Games")).FullName;
        Assert.Equal(Path.Combine(games, "Saves"), CoSave.SavesFolder(profile, games), "no INI: Saves");
        s.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\n");
        s.Write("profiles/Test/Skyrim.ini", "[General]\nsLocalSavePath=Saves\\Hero\\\n");
        var (folder, why) = CoSave.SavesPlace(profile, games);
        Assert.Equal(Path.Combine(games, @"Saves\Hero"), folder, "the profile's own INI's sLocalSavePath");
        Assert.Contains("sLocalSavePath", why, "said why");
        s.Write("profiles/Test/settings.ini", "[General]\nLocalSettings=true\nLocalSaves=true\n");
        Assert.Equal(Path.Combine(profile.Path, "saves"), CoSave.SavesFolder(profile, games), "local saves win");
    }
}
