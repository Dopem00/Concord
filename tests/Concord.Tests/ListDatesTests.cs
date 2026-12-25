using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Clash;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>When each change came into the list. Made-up MO2 folders; every date is set by hand.</summary>
public static class ListDatesTests
{
    /// <summary>Whole seconds, because the names of the kept copies have no more.</summary>
    private static readonly DateTime Now = new(DateTime.Now.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Local);
    private static DateTime Ago(double days, double minutes = 0) => Now.AddDays(-days).AddMinutes(-minutes);

    private sealed class List : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-dates-").FullName;
        public readonly string Prof;
        public readonly Workspace Ws;

        public List()
        {
            File.WriteAllText(Path.Combine(Dir, "ModOrganizer.ini"), $"[General]\ngamePath={Path.Combine(Dir, "Game").Replace('\\', '/')}\nselected_profile=Test\n");
            foreach (var d in new[] { "mods", "overwrite", "Game/Data", "profiles/Test" }) Directory.CreateDirectory(Path.Combine(Dir, d));
            Prof = Path.Combine(Dir, "profiles", "Test");
            Ws = Workspace.Init(new Instance(Dir), "Test", Path.Combine(Dir, "ws"));
        }

        /// <summary>A mod folder with one plugin of the same name.</summary>
        public void Mod(string name, DateTime born, DateTime? fileBorn = null, DateTime? written = null, string? version = null)
        {
            var dir = Path.Combine(Dir, "mods", name);
            Directory.CreateDirectory(dir);
            if (version != null) File.WriteAllText(Path.Combine(dir, "meta.ini"), $"[General]\nversion={version}\n");
            var file = Plugin(name);
            File.WriteAllText(file, "x");
            File.SetCreationTime(file, fileBorn ?? born);
            File.SetLastWriteTime(file, written ?? new DateTime(2019, 5, 1));
            Directory.SetCreationTime(dir, born);
        }

        public string Plugin(string mod) => Path.Combine(Dir, "mods", mod, mod + ".esp");

        public void Put(string file, DateTime written, params string[] lines)
        {
            File.WriteAllLines(Path.Combine(Prof, file), lines);
            File.SetLastWriteTime(Path.Combine(Prof, file), written);
        }

        public void Lists(DateTime written, params string[] mods)
        {
            Put("modlist.txt", written, [.. mods.Reverse().Select(m => m[0] == '-' ? m : "+" + m)]);
            Put("loadorder.txt", written, [.. mods.Where(m => m[0] != '-').Select(m => m + ".esp")]);
            Put("plugins.txt", written, [.. mods.Where(m => m[0] != '-').Select(m => "*" + m + ".esp")]);
        }

        public Dictionary<string, ListDated> Look(DateTime? now, params string[] mods) => Open(now, mods).Found;

        public (ListDates Dates, Dictionary<string, ListDated> Found) Open(DateTime? now, params string[] mods)
        {
            var d = new ListDates(Ws, new Profile(new Instance(Dir), "Test"), now ?? Now);
            var found = d.Of([.. mods.Select(m => (m + ".esp", m, Plugin(m)))]);
            d.Save();
            return (d, found);
        }

        public void Dispose() { try { Directory.Delete(Dir, true); } catch (IOException) { } }
    }

    private static string Say(ListDated d) => string.Join(" | ", d.Changes.Select(c =>
        $"{c.What}{(c.Whole ? " whole" : "")}{(c.From != null ? $" {c.From}>{c.To}" : "")}{(c.Beside != null ? " " + c.Beside : "")} {(c.Day ? "day " : "")}{(c.After is { } a && !c.Day ? $"{Back(a)}..{Back(c.When)}" : Back(c.When))}"));
    /// <summary>Days before now, with minutes when it is no whole day.</summary>
    private static string Back(DateTime t) { var m = (int)Math.Round((Now - t).TotalMinutes); return m % 1440 == 0 ? $"{m / 1440}d" : $"{m}m"; }

    [Test]
    public static void Dates_a_mod_came_when_its_folder_was_made_never_when_the_author_built_it()
    {
        using var l = new List();
        l.Mod("Road", Ago(3));
        l.Lists(Ago(3), "Road");
        Assert.Equal("installed 3d", Say(l.Look(null, "Road")["Road.esp"]), "the folder's date, not 2019");
    }

    [Test]
    public static void Dates_without_a_date_it_says_why()
    {
        using var l = new List();
        l.Mod("Broken", new DateTime(1999, 1, 1));
        l.Mod("Ahead", Now.AddDays(40));
        l.Lists(Ago(3), "Broken", "Ahead", "Lost");
        var d = new ListDates(l.Ws, new Profile(new Instance(l.Dir), "Test"), Now).Of([
            ("Broken.esp", "Broken", l.Plugin("Broken")), ("Ahead.esp", "Ahead", l.Plugin("Ahead")), ("Lost.esp", "Lost", l.Plugin("Lost")),
            ("Dawnguard.esm", "", Path.Combine(l.Dir, "Game", "Data", "Dawnguard.esm"))]);
        Assert.Equal("the date of its folder cannot be right", d["Broken.esp"].Why, "1999");
        Assert.Equal("the date of its folder cannot be right", d["Ahead.esp"].Why, "in the future");
        Assert.Equal("its folder is not among your mods any more", d["Lost.esp"].Why, "no folder");
        Assert.Equal("it is in the game's own folder, not in a mod of Mod Organizer", d["Dawnguard.esm"].Why, "the game's folder");
        Assert.True(d.Values.All(x => x.Changes.Count == 0), "no guess");
    }

    [Test]
    public static void Dates_a_plugin_in_the_overwrite_folder()
    {
        using var l = new List();
        var file = Path.Combine(l.Dir, "overwrite", "Made.esp");
        File.WriteAllText(file, "x");
        File.SetCreationTime(file, Ago(2));
        File.SetLastWriteTime(file, Ago(2));
        var d = new ListDates(l.Ws, new Profile(new Instance(l.Dir), "Test"), Now).Of([("Made.esp", "", file)]);
        Assert.Equal("overwrite 2d", Say(d["Made.esp"]), "put there");
    }

    [Test]
    public static void Dates_a_plugin_replaced_or_edited_later()
    {
        using var l = new List();
        l.Mod("Swapped", Ago(9), fileBorn: Ago(4));
        l.Mod("Edited", Ago(9), written: Now);
        l.Mod("Copied", Ago(9), written: Ago(5));
        l.Lists(Ago(9), "Swapped", "Edited", "Copied");
        // Windows changed all three files now: that is when the test wrote them
        var d = l.Look(Now.AddMinutes(1), "Swapped", "Edited", "Copied");
        Assert.Equal("replaced 4d | installed 9d", Say(d["Swapped.esp"]), "a new file in the old folder");
        Assert.Equal("edited 0d | installed 9d", Say(d["Edited.esp"]), "written and changed at the same time");
        // the write date is five days old, but Windows touched the file today: a file copied over the old one looks like that
        var copied = d["Copied.esp"].Changes[0];
        Assert.True(copied.What == ListDates.Edited && copied.After == Ago(9) && copied.When >= Now, "only between: " + Say(d["Copied.esp"]));
    }

    [Test]
    public static void Dates_turned_on_added_and_ticked_between_two_looks()
    {
        using var l = new List();
        foreach (var m in new[] { "Road", "Wall", "New" }) l.Mod(m, Ago(30));
        l.Put("modlist.txt", Ago(20), "-Wall", "+Road");
        l.Put("loadorder.txt", Ago(20), "Road.esp", "New.esp");
        l.Put("plugins.txt", Ago(20), "Road.esp", "*New.esp");
        l.Look(Ago(5), "Road", "Wall", "New");
        l.Put("modlist.txt", Ago(2), "+New", "+Wall", "+Road");
        l.Put("plugins.txt", Ago(2), "*Road.esp", "*New.esp");
        var d = l.Look(null, "Road", "Wall", "New");
        Assert.Equal("on 5d..2d | installed 30d", Say(d["Wall.esp"]), "turned on");
        Assert.Equal("plugin_on 5d..2d | installed 30d", Say(d["Road.esp"]), "ticked");
        Assert.Equal("added 5d..2d | installed 30d", Say(d["New.esp"]), "a folder that was not in this profile");
    }

    [Test]
    public static void Dates_a_change_seen_minutes_after_a_look_has_its_moment_and_keeps_it()
    {
        using var l = new List();
        l.Mod("Road", Ago(30));
        l.Mod("Wall", Ago(30));
        l.Lists(Ago(20), "Road", "-Wall");
        l.Look(Ago(5), "Road", "Wall");
        l.Lists(Ago(5, -4), "Road", "Wall");
        Assert.Equal("on 7196m | installed 30d", Say(l.Look(Ago(4), "Wall")["Wall.esp"]), "four minutes apart is the moment");
        Assert.Equal("on 7196m | installed 30d", Say(l.Look(null, "Wall")["Wall.esp"]), "the next look still knows it");
        l.Lists(Ago(0, 30), "Wall", "Road");
        Assert.Equal("on 7196m | installed 30d", Say(l.Look(null, "Wall")["Wall.esp"]), "and after another change too");
    }

    [Test]
    public static void Dates_looking_twice_says_the_same()
    {
        using var l = new List();
        l.Mod("Road", Ago(30), version: "1.0");
        l.Mod("Wall", Ago(30));
        l.Lists(Ago(20), "Road", "Wall");
        l.Look(Ago(5), "Road", "Wall");
        l.Lists(Ago(2), "Wall", "Road");
        l.Mod("Road", Ago(30), version: "1.1");
        var (first, a) = l.Open(Ago(1), "Road", "Wall");
        var (second, b) = l.Open(null, "Road", "Wall");
        Assert.Equal(Say(a["Road.esp"]) + Say(a["Wall.esp"]), Say(b["Road.esp"]) + Say(b["Wall.esp"]), "the page would draw itself again and again");
        Assert.Equal(first.ListsFrom, second.ListsFrom, "known since");
    }

    [Test]
    public static void Dates_an_mo2_backup_knows_an_older_order()
    {
        using var l = new List();
        l.Mod("Road", Ago(30));
        l.Mod("Wall", Ago(30));
        l.Lists(Ago(1), "Road", "Wall");
        var name = $"modlist.txt.{Ago(6):yyyy_MM_dd_HH_mm_ss}";
        File.WriteAllLines(Path.Combine(l.Prof, name), ["-Wall", "+Road"]);
        var (dates, d) = l.Open(null, "Road", "Wall");
        Assert.Equal("on 6d..1d | installed 30d", Say(d["Wall.esp"]), "the date in the name of the copy");
        Assert.Equal(Ago(6), dates.ListsFrom, "known since the copy");
    }

    [Test]
    public static void Dates_an_old_list_put_back_is_not_dated_by_its_file()
    {
        using var l = new List();
        l.Mod("Road", Ago(30));
        l.Mod("Wall", Ago(30));
        l.Lists(Ago(3), "Road", "-Wall");
        l.Look(Ago(2), "Wall");
        l.Lists(Ago(25), "Road", "Wall");
        Assert.Equal("on 2d..0d | installed 30d", Say(l.Look(null, "Wall")["Wall.esp"]), "between the looks, not 25 days ago");
    }

    [Test]
    public static void Dates_moved_names_the_plugin_beside_it_and_only_plugins_of_the_place_count()
    {
        using var l = new List();
        foreach (var m in new[] { "Road", "Wall", "Tree", "Far" }) l.Mod(m, Ago(30));
        l.Lists(Ago(20), "Road", "Wall", "Tree", "Far");
        l.Look(Ago(5), "Road", "Wall", "Tree");
        l.Lists(Ago(2), "Wall", "Tree", "Far", "Road");
        var d = l.Look(null, "Road", "Wall", "Tree");
        Assert.Equal("moved below Tree.esp 5d..2d | installed 30d", Say(d["Road.esp"]), "the one that moved");
        Assert.Equal("installed 30d", Say(d["Wall.esp"]), "the others stood still");
        l.Lists(Ago(0, 60), "Far", "Wall", "Tree", "Road");
        Assert.False(Say(l.Look(null, "Road", "Wall", "Tree")["Wall.esp"]).Contains("moved"), "a plugin that is not here moved");
        l.Lists(Ago(0, 20), "Far", "Road", "Wall", "Tree");
        Assert.True(Say(l.Look(null, "Road", "Wall", "Tree")["Road.esp"]).StartsWith("moved above Wall.esp"), "to the top");
    }

    [Test]
    public static void Dates_an_update_has_both_versions()
    {
        using var l = new List();
        l.Mod("Road", Ago(30), version: "1.2");
        l.Mod("Wall", Ago(30), version: "2.0");
        l.Mod("Tree", Ago(30), version: "1.0");
        l.Lists(Ago(30), "Road", "Wall", "Tree");
        l.Look(Ago(5), "Road", "Wall", "Tree");
        l.Mod("Road", Ago(2), version: "1.3");
        l.Mod("Wall", Ago(30), version: "1.9");
        var d = l.Look(null, "Road", "Wall", "Tree");
        Assert.Equal("updated 1.2>1.3 2d", Say(d["Road.esp"]), "the new folder says when");
        Assert.Equal("back 2.0>1.9 5d..0d | installed 30d", Say(d["Wall.esp"]), "an older version");
        Assert.Equal("installed 30d", Say(d["Tree.esp"]), "the same version");
    }

    [Test]
    public static void Dates_the_last_scan_knows_the_version_before()
    {
        using var l = new List();
        l.Mod("Road", Ago(1), version: "1.3");
        l.Lists(Ago(30), "Road");
        Directory.CreateDirectory(l.Ws.StateDir);
        File.WriteAllText(Path.Combine(l.Ws.StateDir, "inventory.json"), new JsonObject
        {
            ["taken"] = Ago(4).ToString("yyyy-MM-ddTHH:mm:ss"), ["mods_by_name"] = new JsonObject { ["Road"] = new JsonObject { ["version"] = "1.2" } },
        }.ToJsonString());
        Assert.Equal("updated 1.2>1.3 1d", Say(l.Look(null, "Road")["Road.esp"]), "from the scan");
    }

    [Test]
    public static void Dates_concord_captures_records_come_first()
    {
        using var c = new StewardInstallsTests.Capture();
        var profile = Path.Combine(c.Root, "profiles", "Test");
        DateTime ended = new(2026, 12, 1, 12, 4, 0, DateTimeKind.Utc), now = new(2026, 12, 24, 18, 0, 0);
        c.Event("a", "Road", "install", "Road 1.zip", "1.2", null)["capture"] = new JsonObject { ["installationEndedAt"] = "2026-11-01T12:04:00+00:00" };
        c.Event("b", "Road", "install", "Road 2.zip", "1.3", "a")["capture"] = new JsonObject { ["installationEndedAt"] = "2026-12-01T12:04:00+00:00" };
        c.Event("d", "Wall", "install", "Wall.zip", "1.0", null, captured: false);
        c.Publish();
        foreach (var m in new[] { "Road", "Wall" }) Directory.CreateDirectory(Path.Combine(c.Mods, m));
        Directory.SetCreationTime(Path.Combine(c.Mods, "Road"), ended.ToLocalTime().AddMinutes(-1));
        Directory.SetCreationTime(Path.Combine(c.Mods, "Wall"), new DateTime(2026, 11, 20));   // a folder laid over: only the record knows
        var d = new ListDates(c.Ws, new Profile(new Instance(c.Root), "Test"), now).Of([("Road.esp", "Road", Path.Combine(c.Mods, "Road", "Road.esp")), ("Wall.esp", "Wall", Path.Combine(c.Mods, "Wall", "Wall.esp"))]);
        var road = d["Road.esp"].Changes;
        Assert.Equal(2, road.Count, "two installs, the folder is the second one: " + Say(d["Road.esp"]));
        Assert.True(road[0] is { What: ListDates.Updated, From: "1.2", To: "1.3", After: null } && road[0].When == ended.ToLocalTime(), "to the minute");
        Assert.Equal(ListDates.Installed, road[1].What, "the first one");
        var wall = d["Wall.esp"].Changes[0];
        Assert.True(wall.Day && wall.After == new DateTime(2026, 12, 1), "a record with only a day says a day: " + wall);
    }

    [Test]
    public static void Dates_a_list_installed_in_one_evening_is_said_so()
    {
        using var l = new List();
        for (var i = 0; i < 25; i++) l.Mod($"M{i:00}", Ago(7, i));
        l.Mod("Own", Ago(1));
        l.Lists(Ago(1), "M00", "Own");
        var (dates, d) = l.Open(null, "M00", "Own");
        Assert.Equal("installed whole 7d", Say(d["M00.esp"]), "came with the list");
        Assert.Equal("installed 1d", Say(d["Own.esp"]), "the player's own");
        Assert.Contains("the whole list was installed or copied then", string.Join(" ", dates.Notes), "and why");
    }

    [Test]
    public static void Dates_mods_that_are_gone_are_named()
    {
        using var l = new List();
        foreach (var m in new[] { "Road", "Wall", "Tree" }) l.Mod(m, Ago(30));
        l.Lists(Ago(20), "Road", "Wall", "Tree");
        l.Look(Ago(5), "Road");
        l.Lists(Ago(2), "Road", "-Wall");
        var gone = l.Open(null, "Road").Dates.Gone();
        Assert.Equal("Tree removed, Wall off", string.Join(", ", gone.OrderBy(g => g.Name).Select(g => $"{g.Name} {g.What}")), "each once");
        Assert.True(gone.All(g => g.When == Ago(2) && g.After == Ago(5)), "between the looks");
    }

    [Test]
    public static void Dates_when_the_player_last_played()
    {
        using var l = new List();
        l.Lists(Ago(20), "Road");
        var games = Path.Combine(l.Dir, "my games");
        var dates = new ListDates(l.Ws, new Profile(new Instance(l.Dir), "Test"), Now);
        Assert.Null(dates.Played(games), "no save and no log");
        Directory.CreateDirectory(Path.Combine(games, "Saves"));
        Directory.CreateDirectory(Path.Combine(games, "SKSE"));
        void Put(string file, DateTime t) { File.WriteAllText(Path.Combine(games, file), "x"); File.SetLastWriteTime(Path.Combine(games, file), t); }
        Put("Saves/Save 1.ess", Ago(4));
        Put("Saves/Save 2.ess", Ago(3));
        Assert.Equal(new LastPlayed(Ago(3), "your newest save"), dates.Played(games), "the newest save");
        Put("SKSE/skse64.log", Ago(1));
        Assert.Equal(new LastPlayed(Ago(1), "the game's last log"), dates.Played(games), "played without saving");
    }

    [Test]
    public static void Dates_a_change_concord_made_itself()
    {
        using var l = new List();
        l.Mod("Road", Ago(30));
        l.Mod("Wall", Ago(30));
        l.Lists(Ago(3), "Road", "Wall");
        var backup = Path.Combine(l.Dir, "before");
        Directory.CreateDirectory(backup);
        File.WriteAllLines(Path.Combine(backup, "modlist.txt"), ["-Wall", "+Road"]);
        Directory.CreateDirectory(Path.Combine(l.Ws.StateDir, "mo2-changes"));
        Json.Write(Path.Combine(l.Ws.StateDir, "mo2-changes", "one.json"), new Mo2ChangeSession { Started = Ago(3, 1).ToString("o"), Ended = Ago(3).ToString("o"), ProfileDir = l.Prof, BackupDir = backup });
        Assert.Equal("on 3d | installed 30d", Say(l.Look(null, "Wall")["Wall.esp"]), "to the minute");
    }

    [Test]
    public static void Dates_keeps_its_copies_and_writes_nothing_beside_the_players_files()
    {
        using var l = new List();
        l.Mod("Road", Ago(30));
        string Players() => string.Join("\n", new[] { l.Prof, Path.Combine(l.Dir, "mods") }.SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).Order().Select(f => $"{f} {File.GetLastWriteTimeUtc(f):o}"));
        for (var i = 0; i < 24; i++)
        {
            // every fifth day: the first ones are more than 90 days ago, one in a week, and stay
            l.Lists(Ago(5 * (25 - i)), i % 2 == 0 ? "Road" : "-Road", "M" + i);
            var before = Players();
            l.Look(Ago(5 * (25 - i), -30), "Road");
            Assert.Equal(before, Players(), "only looked at");
        }
        var kept = Directory.GetFiles(Path.Combine(l.Ws.StateDir, "list-history"), "modlist.txt.*.gz").Length;
        Assert.True(kept is >= 23 and <= 24, $"all of the last 90 days and one per week before ({kept})");
        Assert.Equal(kept, JsonNode.Parse(File.ReadAllText(Path.Combine(l.Ws.StateDir, "list-history", "seen.json")))!["last"]!.AsObject().Count(k => k.Key.StartsWith("modlist.txt")), "and what was noted of them");
    }

    [Test]
    public static void Dates_the_copies_have_a_limit()
    {
        var now = new DateTime(2026, 12, 24, 20, 0, 0);   // a Thursday
        List<string> Left(params DateTime[] at)
        {
            var copies = at.Order().Select(t => (t.ToString("MMdd HH:mm"), t)).ToList();
            var gone = ListDates.TooMany(copies, now);
            Assert.True(gone.Distinct().Count() == gone.Count && gone.All(g => copies.Any(c => c.Item1 == g)), "each one once");
            return [.. copies.Select(c => c.Item1).Except(gone)];
        }
        DateTime Day(int ago, int hour = 12) => now.Date.AddDays(-ago).AddHours(hour);

        Assert.Equal(1, Left(Day(400)).Count, "the only copy stays, however old");
        Assert.Equal(0, ListDates.TooMany([], now).Count, "nothing to thin");
        Assert.Equal(90, Left([.. Enumerable.Range(0, 30).SelectMany(d => new[] { 8, 12, 18 }.Select(h => Day(d, h)))]).Count, "three a day for a month: all of them");
        // Monday 3 Aug to Sunday 16 Aug 2026, twice a day: two weeks, the last look of each
        Assert.Equal("0809 18:00,0816 18:00", string.Join(",", Left([.. Enumerable.Range(0, 14).SelectMany(d => new[] { new DateTime(2026, 8, 3, 9, 0, 0).AddDays(d), new DateTime(2026, 8, 3, 18, 0, 0).AddDays(d) })])), "older ones: one per week");
        // ten a day for a year: the last two weeks whole, one a day up to 90 days, one a week before
        var much = Left([.. Enumerable.Range(0, 365).SelectMany(d => Enumerable.Range(9, 10).Select(h => Day(d, h)))]);
        Assert.True(much.Count is > 240 and < 300, $"ten a day for a year ({much.Count})");
        Assert.True(Enumerable.Range(0, 14).All(d => much.Count(x => x.StartsWith(Day(d).ToString("MMdd"))) == 10), "the last two weeks are whole");
        Assert.True(Enumerable.Range(15, 74).All(d => much.Contains(Day(d, 18).ToString("MMdd HH:mm"))), "then the last one of every day");
    }

    [Test]
    public static void Dates_the_scan_looks_too_so_the_first_question_has_an_answer()
    {
        using var l = new List();
        var profile = new Profile(new Instance(l.Dir), "Test");
        void Scan(DateTime taken, string version)
        {
            Directory.CreateDirectory(l.Ws.StateDir);
            File.WriteAllText(Path.Combine(l.Ws.StateDir, "inventory.json"), new JsonObject
            {
                ["taken"] = taken.ToString("yyyy-MM-ddTHH:mm:ss"), ["mods_by_name"] = new JsonObject { ["Road"] = new JsonObject { ["version"] = version } },
            }.ToJsonString());
            ListDates.Look(l.Ws, profile);
        }
        l.Mod("Road", Ago(300), version: "1.2");
        l.Mod("Wall", Ago(300));
        l.Lists(Ago(200), "Road", "-Wall");
        Scan(Ago(4), "1.2");
        l.Lists(Now, "Road", "Wall");
        File.WriteAllText(Path.Combine(l.Dir, "mods", "Road", "meta.ini"), "[General]\nversion=1.3\n");
        Scan(Now, "1.3");
        var found = l.Look(Now.AddMinutes(5), "Road", "Wall");
        Assert.Contains("updated 1.2>1.3", Say(found["Road.esp"]), "the version before, though nobody had asked for this mod");
        Assert.Contains("on ", Say(found["Wall.esp"]), "turned on since the scan before");
        Assert.Equal(2, Directory.GetFiles(Path.Combine(l.Ws.StateDir, "list-history"), "modlist.txt.*.gz").Length, "one copy for each state");
    }

    [Test]
    public static void Dates_concord_extract_keeps_the_lists()
    {
        using var sb = new Sandbox();
        Assert.Equal(0, sb.Run("extract").Code, "the scan");
        Assert.Equal(1, Directory.GetFiles(sb.Root, "modlist.txt.*.gz", SearchOption.AllDirectories).Length, "the mod list of this moment is kept");
        Assert.Equal(0, sb.Run("extract").Code, "once more");
        Assert.Equal(1, Directory.GetFiles(sb.Root, "modlist.txt.*.gz", SearchOption.AllDirectories).Length, "nothing changed: no second copy");
    }

    [Test]
    public static void Dates_a_fault_in_the_history_is_one_line_and_never_stops_the_scan()
    {
        using var l = new List();
        l.Lists(Ago(3), "Road");
        // a file lies where the folder should be: nothing can be kept there
        Directory.CreateDirectory(l.Ws.StateDir);
        File.WriteAllText(Path.Combine(l.Ws.StateDir, "list-history"), "x");
        var log = new RunLog { Quiet = true };
        Concord.Cli.Program.KeepListHistory(l.Ws, new Profile(new Instance(l.Dir), "Test"), log);
        // something nobody thought of
        Concord.Cli.Program.KeepListHistory(l.Ws, null!, log);
        var file = Path.Combine(l.Dir, "log.txt");
        log.Save(file);
        Assert.Contains("list history: not kept this time", File.ReadAllText(file), "said in the log");
    }

    // ------------------------------------------------------------ the words, the same ones as the page's

    [Test]
    public static void Dates_the_sentences_are_the_ones_of_the_page()
    {
        var cases = JsonNode.Parse(File.ReadAllText(Cases()))!;
        var now = cases["now"]!.GetValue<DateTime>();
        T Read<T>(JsonNode? n) => n.Deserialize<T>(Json.Options)!;
        foreach (var c in cases["says"]!.AsArray())
        {
            var change = Read<ListChange>(c!["change"]);
            Assert.Equal((string?)c["say"], PlaceDates.Say(change, now), "for today");
            Assert.Equal((string?)c["full"], PlaceDates.Say(change, null), "for a file");
        }
        foreach (var c in cases["since"]!.AsArray())
        {
            var a = new PlaceAnswer { Kinds = Read<List<PlaceKind>>(c!["kinds"]), Gone = c["gone"] is { } g ? Read<List<ListGone>>(g) : [], ListsFrom = c["lists_from"]?.GetValue<DateTime>() };
            var asked = (string)c["asked"]!;
            var (from, name, error) = PlaceDates.From(asked, c["last_played"] is { } p ? Read<LastPlayed>(p) : null, now);
            Assert.Null(error, asked);
            var s = PlaceDates.Since(a, asked, from, name, now);
            Assert.Equal((string?)c["say"], s.Say, asked);
            Assert.Equal(string.Join("|", Read<string[]>(c["changed"])), string.Join("|", s.Changed), "changed: " + s.Say);
            Assert.Equal(string.Join("|", Read<string[]>(c["maybe"])), string.Join("|", s.Maybe), "maybe: " + s.Say);
            Assert.Equal((int)c["no_date"]!, s.NoDate, "no date: " + s.Say);
            Assert.Equal(string.Join("|", Read<string[]>(c["notes"])), string.Join("|", s.Notes), "notes: " + s.Say);
        }
    }

    private static string Cases()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Path.Combine(d.FullName, "src", "Concord.Desktop", "web", "full", "tests", "place_dates.json") is var f && File.Exists(f)) return f;
        throw new FileNotFoundException("place_dates.json");
    }

    [Test]
    public static void Dates_a_time_nobody_can_use_is_refused()
    {
        DateTime now = new(2026, 12, 24, 18, 0, 0);
        Assert.Contains("not 'last week'", PlaceDates.From("last week", null, now).Error, "no such word");
        Assert.Contains("has not come yet", PlaceDates.From("2027-01-01", null, now).Error, "in the future");
        Assert.Contains("no save and no game log was found", PlaceDates.From("played", null, now).Error, "never played");
        Assert.Equal(new DateTime(2026, 12, 23, 21, 0, 0), PlaceDates.From("2026-12-23 21:00", null, now).From, "with a time");
        Assert.Equal("yesterday 21:00", PlaceDates.From("2026-12-23T21:00", null, now).Name, "and its name");
    }
}
