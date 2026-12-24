using System.Text.Json;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>ROADMAP 4.3, "what changed since it last worked" (concord ledger since-good / mark-good): the anchor (last good
/// mark or crash-free session, or --since), the net list diff (exact from saved lists, folded from the ledger's text), the
/// installs / settings with a change undone dropped, crashes new or recurring, and the plain-word and JSON output. Every
/// file is in a temp folder.</summary>
public static class SessionDiffTests
{
    private static readonly DateTime Day = new(2026, 12, 20);

    private static string Temp() => Directory.CreateTempSubdirectory("concord-sincegood-").FullName;

    private static string W(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss");

    private static LedgerEntry E(string kind, DateTime when, string what, string? file = null, string? old = null, string? @new = null,
        string? backup = null, string? @ref = null)
    {
        var e = new LedgerEntry { Kind = kind, When = W(when), What = what, Backup = backup, Ref = @ref };
        if (file != null) e.Files.Add(new LedgerFile { Path = file, Old = old, New = @new });
        e.Id = Ledger.IdOf(e);
        return e;
    }

    private static GameSession S(DateTime start, DateTime end, string? endedNote = null) =>
        new() { Id = start.ToString("yyyy-MM-dd_HH-mm"), Start = start, End = end, WindowEnd = end.AddMinutes(10), EndedNote = endedNote };

    private static CrashLog C(DateTime t, string exc = "EXCEPTION_ACCESS_VIOLATION", string loc = "SkyrimSE.exe+0012345") =>
        new() { File = $"crash-{t:yyyy-MM-dd-HH-mm-ss}.log", Time = t, Exception = exc, Location = loc };

    private static string Profile(string root, string modlist, string plugins, string? loadorder = null)
    {
        var dir = Path.Combine(root, "profiles", "Test");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "modlist.txt"), modlist);
        File.WriteAllText(Path.Combine(dir, "plugins.txt"), plugins);
        if (loadorder != null) File.WriteAllText(Path.Combine(dir, "loadorder.txt"), loadorder);
        return dir;
    }

    // ---------------------------------------------------------------- the anchor

    [Test]
    public static void The_anchor_is_the_last_crash_free_session()
    {
        var sessions = new List<GameSession>
        {
            S(Day.AddHours(10), Day.AddHours(11)),                     // worked
            S(Day.AddHours(12), Day.AddHours(13)),                     // a crash log inside it
            S(Day.AddHours(14), Day.AddHours(15), "BlackBox at the next launch: DID NOT end cleanly: no quit record (crash or kill)"),
        };
        var input = new SinceGoodInput { Sessions = sessions, Crashes = [C(Day.AddHours(13))], Now = Day.AddHours(20) };
        var a = Assert.NotNull(SinceGood.Anchor(input, out var error), "an anchor");
        Assert.Null(error, "no error");
        Assert.Equal("session", a.Kind, "a session");
        Assert.Equal("2026-12-20_10-00", a.Id, "the 10:00 session: 12:00 crashed, 14:00 did not end cleanly");
        Assert.Equal(W(Day.AddHours(11)), a.When, "from its end");
        Assert.Contains("last crash-free run", a.Label, "said in plain words");
    }

    [Test]
    public static void A_newer_good_mark_wins_over_an_older_crash_free_session_and_the_other_way_round()
    {
        var sessions = new List<GameSession> { S(Day.AddHours(10), Day.AddHours(11)) };
        var mark = new GoodMark { Id = "good-20261220-120000", When = W(Day.AddHours(12)), Note = "after the ENB swap" };
        var a = SinceGood.Anchor(new SinceGoodInput { Sessions = sessions, Marks = [mark], Now = Day.AddHours(20) }, out _)!;
        Assert.Equal("mark", a.Kind, "the 12:00 mark is newer than the 11:00 session end");
        Assert.Equal("marked good: after the ENB swap", a.Label, "the note in the label");
        sessions.Add(S(Day.AddHours(13), Day.AddHours(14)));
        a = SinceGood.Anchor(new SinceGoodInput { Sessions = sessions, Marks = [mark], Now = Day.AddHours(20) }, out _)!;
        Assert.Equal("session", a.Kind, "a crash-free session after the mark is newer");
        Assert.Equal("2026-12-20_13-00", a.Id, "the 13:00 session");
    }

    [Test]
    public static void An_explicit_since_names_a_mark_an_entry_a_session_or_a_time()
    {
        var e1 = E("deploy", Day.AddHours(9), "x.dll 1.0");
        var mark = new GoodMark { Id = "good-20261220-080000", When = W(Day.AddHours(8)) };
        var sessions = new List<GameSession> { S(Day.AddHours(10), Day.AddHours(11)), S(Day.AddHours(12), Day.AddHours(13)) };
        SinceAnchor? At(string since, out string? err) =>
            SinceGood.Anchor(new SinceGoodInput { Entries = [e1], Marks = [mark], Sessions = sessions, Since = since, Now = Day.AddHours(20) }, out err);
        Assert.Equal("mark", At("good", out _)!.Kind, "good = the newest mark");
        Assert.Equal("mark", At(mark.Id, out _)!.Kind, "a mark id");
        var entry = At(e1.Id[..8], out _)!;
        Assert.Equal(("entry", e1.Id, e1.When), (entry.Kind, entry.Id, entry.When), "a ledger entry id prefix");
        var s = At("2", out _)!;
        Assert.Equal(("session", "2026-12-20_10-00", W(Day.AddHours(11))), (s.Kind, s.Id, s.When), "session 2 = the one before the newest, from its end");
        var t = At("2026-12-20 07:30", out _)!;
        Assert.Equal(("time", W(Day.AddHours(7.5))), (t.Kind, t.When), "a time");
        Assert.Null(At("not-a-ref", out var err), "nothing named");
        Assert.Contains("is no good mark", err!, "it says what it takes");
        try
        {
            SinceGood.Analyze(new SinceGoodInput { Since = "not-a-ref", Now = Day });
            Assert.True(false, "Analyze refuses an unknown --since");
        }
        catch (InvalidOperationException) { }
    }

    [Test]
    public static void No_list_change_of_Concords_own_is_said_in_plain_words()
    {
        using var s = new Sandbox(new Dictionary<string, string>());
        var r = SinceGood.Analyze(new SinceGoodInput { Sessions = [S(Day.AddHours(10), Day.AddHours(11))], ProfileDir = Profile(s.Root, "+A\n", "*A.esp\n"), Now = Day.AddHours(20) });
        var said = string.Join(" / ", r.Notes);
        Assert.Contains("by hand", said, "says what it cannot see");
        Assert.True(!said.Contains("ledger") && !said.Contains("anchor"), "no inner words: " + said);
    }

    [Test]
    public static void Without_an_anchor_it_says_how_to_get_one()
    {
        var r = SinceGood.Analyze(new SinceGoodInput { Entries = [E("deploy", Day, "x.dll")], Sessions = [S(Day.AddHours(1), Day.AddHours(2))], Crashes = [C(Day.AddHours(1.5))], Now = Day.AddHours(3) });
        Assert.Null(r.Anchor, "the only session crashed and there is no mark");
        Assert.Contains("Nothing to compare against", r.Summary, "plain words");
        Assert.True(r.Notes.Any(n => n.Contains("mark-good")), "names mark-good");
        Assert.Equal(0, r.Installs.Count + r.Mods.Count + r.Plugins.Count, "no diff without an anchor");
    }

    // ---------------------------------------------------------------- net diffs

    [Test]
    public static void Ledger_text_folds_so_a_mod_switched_on_and_off_again_cancels_out()
    {
        var from = Day.AddHours(11);
        var entries = new List<LedgerEntry>
        {
            E("mo2", from.AddMinutes(10), "MO2 write: try A - mods: on 1 (Mod A) | plugins: ticked 1 (A.esp); added 1 (New.esp)"),
            E("mo2", from.AddMinutes(20), "MO2 write: undo A - mods: off 1 (Mod A) | plugins: unticked 1 (A.esp); moved 2 (B.esp, C.esp)"),
            E("mo2", from.AddMinutes(30), "modlist (Test): added 2 (Mod New, (off) Mod Spare); removed 1 (Mod Old)"),
            E("mo2", from.AddMinutes(40), "modlist (Test): removed 1 (Mod Spare); off 1 (Mod Keep)"),
        };
        var (mods, plugins, partial) = SinceGood.FoldText(entries);
        string Of(List<NetListChange> l) => string.Join("|", l.Select(x => $"{x.Change}:{x.Name}{(x.Off == true ? "(off)" : "")}"));
        Assert.Equal("added:Mod New|removed:Mod Old|disabled:Mod Keep", Of(mods), "Mod A on then off nets out; Mod Spare added then removed nets out");
        Assert.Equal("added:New.esp|reordered:B.esp|reordered:C.esp", Of(plugins), "A.esp ticked then unticked nets out");
        Assert.False(partial, "every list named all its items");
        var (_, _, cut) = SinceGood.FoldText([E("mo2", from, "mods: on 7 (A, B, C, D, E, ...)")]);
        Assert.True(cut, "a list cut with '...' is partial");
    }

    [Test]
    public static void The_lists_at_a_good_mark_against_the_profile_now_give_the_exact_net_change()
    {
        var root = Temp();
        var profile = Profile(root, "+Mod A\n+Mod B\n-Mod C\n+Base_separator\n", "*A.esp\n*B.esp\nC.esp\n", "A.esp\nB.esp\nC.esp\n");
        var mark = SinceGood.Mark(root, "clean run", Day.AddHours(11), profile, "2026-12-20_10-00");
        Assert.Equal("good-20261220-110000", mark.Id, "id from the time");
        Assert.True(File.Exists(Path.Combine(mark.Snapshot!, "plugins.txt")), "the lists copied");
        Assert.Equal(mark.Id, SinceGood.ReadMarks(SinceGood.MarksFile(root)).Single().Id, "one line in ledger\\good.jsonl");
        Assert.Equal("good-20261220-110000-2", SinceGood.Mark(root, null, Day.AddHours(11), null, null).Id, "a second mark in the same second gets its own id");
        // after the mark: Mod D added, Mod C switched on and off again (no net change), Mod B off, B.esp unticked, D.esp
        // added, C.esp moved above B.esp; a by-hand change, so nothing in the ledger
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Mod D\n+Mod A\n-Mod B\n-Mod C\n+Base_separator\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*A.esp\nC.esp\nB.esp\n*D.esp\n");
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), "A.esp\nC.esp\nB.esp\nD.esp\n");
        var r = SinceGood.Analyze(new SinceGoodInput
        {
            Marks = SinceGood.ReadMarks(SinceGood.MarksFile(root)).Take(1).ToList(), ProfileDir = profile, Now = Day.AddHours(20),
        });
        Assert.Equal("lists", r.ListSource, "exact, from the mark's copy");
        string Of(List<NetListChange> l) => string.Join("|", l.Select(x => $"{x.Change}:{x.Name}").Order(StringComparer.Ordinal));
        Assert.Equal("added:Mod D|disabled:Mod B", Of(r.Mods), "Mod C is as it was; the separator is no mod");
        Assert.Equal("added:D.esp|disabled:B.esp|reordered:B.esp", Of(r.Plugins), "B.esp unticked and moved below C.esp");
        Assert.Equal("Since 2026-12-20 11:00 (marked good: clean run): +1 plugin, 1 plugin unticked, 1 plugin reordered, +1 mod, 1 mod disabled; no crash since.",
            r.Summary, "plain words");
    }

    [Test]
    public static void Without_a_mark_the_backup_the_first_mo2_write_after_the_anchor_took_is_the_baseline()
    {
        var root = Temp();
        var profile = Profile(root, "+Mod A\n+Mod B\n", "*A.esp\n*X.esp\n");
        var backup1 = Path.Combine(root, "backups", "mo2-1");
        var backup2 = Path.Combine(root, "backups", "mo2-2");
        Directory.CreateDirectory(backup1);
        Directory.CreateDirectory(backup2);
        // at the anchor: Mod A, Mod B, A.esp; write 1 added X.esp and Y.esp; write 2 removed Y.esp
        File.WriteAllText(Path.Combine(backup1, "modlist.txt"), "+Mod A\n+Mod B\n");
        File.WriteAllText(Path.Combine(backup1, "plugins.txt"), "*A.esp\n");
        File.WriteAllText(Path.Combine(backup2, "plugins.txt"), "*A.esp\n*X.esp\n*Y.esp\n");
        var lists = Path.Combine(profile, "plugins.txt");
        var entries = new List<LedgerEntry>
        {
            E("mo2", Day.AddHours(12), "MO2 write: add X and Y - mods: no change", lists, backup: backup1),
            E("mo2", Day.AddHours(13), "MO2 write: drop Y - mods: no change", lists, backup: backup2),
            E("mo2", Day.AddHours(13), "MO2 write: another profile", Path.Combine(root, "profiles", "Other", "plugins.txt"), backup: Path.Combine(root, "nowhere")),
        };
        var r = SinceGood.Analyze(new SinceGoodInput
        {
            Entries = entries, Sessions = [S(Day.AddHours(10), Day.AddHours(11))], ProfileDir = profile, Now = Day.AddHours(20),
        });
        Assert.Equal("session", r.Anchor!.Kind, "the crash-free session");
        Assert.Equal("lists", r.ListSource, "the first write's backup");
        Assert.Equal(Path.Combine(backup1, "modlist.txt"), r.Baseline.First(b => b.EndsWith("modlist.txt")), "write 1's copy, not write 2's");
        Assert.Equal("added:X.esp", string.Join("|", r.Plugins.Select(x => $"{x.Change}:{x.Name}")), "Y.esp added and removed again nets out");
        Assert.Equal(0, r.Mods.Count, "the mods as they were");
    }

    [Test]
    public static void Installs_and_settings_fold_per_file_and_a_change_undone_drops_out()
    {
        var from = Day.AddHours(11);
        var entries = new List<LedgerEntry>
        {
            E("deploy", from.AddMinutes(-5), "before the anchor", "x.dll", "00000000aa", "11111111bb"),
            E("deploy", from.AddMinutes(5), "x.dll 1.1", "x.dll", "11111111bbbb", "22222222cccc"),
            E("deploy", from.AddMinutes(15), "x.dll 1.2", "x.dll", "22222222cccc", "33333333dddd"),
            E("setting", from.AddMinutes(10), "fChance=50", "Foo.ini", "aaaaaaaa1111", "bbbbbbbb2222"),
            E("setting", from.AddMinutes(20), "fChance back to 25", "Foo.ini", "bbbbbbbb2222", "aaaaaaaa1111"),
            E("mo2", from.AddMinutes(25), "install config.7z into Config Mod", "config.7z", null, "cafe", @ref: "installs:mo2-1"),
            E("tool", from.AddMinutes(26), "xEdit 4.1.5 set as the xEdit tool"),
            E("revert", from.AddMinutes(30), "rolled back the ENB preset"),
            E("save-clean", from.AddMinutes(31), "cleaned save 12"),
        };
        var r = SinceGood.Analyze(new SinceGoodInput { Entries = entries, Marks = [new GoodMark { Id = "good-1", When = W(from) }], Now = Day.AddHours(20) });
        Assert.Equal(8, r.Entries, "the entries after the anchor");
        var x = r.Installs.Single(c => c.Files.Contains("x.dll"));
        Assert.Equal((2, "11111111bbbb", "33333333dddd", "x.dll 1.2"), (x.Times, x.Old, x.New, x.What), "two deploys of x.dll: one row, first old -> last new");
        Assert.Equal("deploy|install|tool", string.Join("|", r.Installs.Select(c => c.Kind).Order(StringComparer.Ordinal)), "installs / updates / tools");
        Assert.Equal(0, r.Settings.Count, "Foo.ini changed and changed back");
        Assert.Contains("Foo.ini (2 changes)", string.Join(",", r.BackAsBefore), "said as no net change");
        Assert.Equal(1, r.Reverts.Count, "the revert");
        Assert.Equal(1, r.Saves.Count, "the cleaned save");
        Assert.Equal("none", r.ListSource, "no list write");
    }

    [Test]
    public static void Crashes_since_the_anchor_are_new_or_recurring()
    {
        var from = Day.AddHours(11);
        var crashes = new List<CrashLog>
        {
            C(from.AddHours(-3), loc: "Old.dll+10"),
            C(from.AddHours(1), loc: "Old.dll+10"),
            C(from.AddHours(2), loc: "New.dll+20"),
            C(from.AddHours(3), loc: "New.dll+20"),
        };
        var r = SinceGood.Analyze(new SinceGoodInput { Crashes = crashes, Marks = [new GoodMark { Id = "good-1", When = W(from) }], Now = Day.AddHours(20) });
        Assert.Equal(2, r.Crashes.Count, "two signatures since");
        var nw = r.Crashes.Single(c => c.Signature.Contains("New.dll"));
        Assert.Equal((2, 0, true), (nw.Count, nw.Before, nw.New), "New.dll: twice since, never before");
        var old = r.Crashes.Single(c => c.Signature.Contains("Old.dll"));
        Assert.Equal((1, 1, false), (old.Count, old.Before, old.New), "Old.dll: seen before the anchor");
        Assert.Contains("3 crashes since (1 new signature, 2 recurring)", r.Summary, "plain words");
    }

    // ---------------------------------------------------------------- output

    [Test]
    public static void No_change_since_reads_as_such_and_the_json_round_trips()
    {
        var r = SinceGood.Analyze(new SinceGoodInput { Marks = [new GoodMark { Id = "good-1", When = W(Day.AddHours(11)) }], Now = Day.AddHours(20) });
        Assert.Equal("Since 2026-12-20 11:00 (marked good): nothing changed; no crash since.", r.Summary, "no change");
        var text = SinceGood.Render(r);
        Assert.Contains("0 ledger entries after the anchor", text, "the count");
        var json = JsonSerializer.Serialize(r, Concord.Core.Util.Json.Options);
        Assert.Contains("\"list_source\": \"none\"", json, "snake_case like the other reports");
        var back = JsonSerializer.Deserialize<SinceGoodReport>(json, Concord.Core.Util.Json.Options)!;
        Assert.Equal((r.Summary, "mark", "good-1"), (back.Summary, back.Anchor!.Kind, back.Anchor.Id), "round trip");
    }

    [Test]
    public static void Render_lists_each_kind_of_change()
    {
        var from = Day.AddHours(11);
        var r = SinceGood.Analyze(new SinceGoodInput
        {
            Entries = [E("mo2", from.AddMinutes(5), "modlist (Test): added 1 (Mod New)"), E("update", from.AddMinutes(6), "Foo 1.0 -> 1.1", "foo.dll")],
            Crashes = [C(from.AddMinutes(30))], Marks = [new GoodMark { Id = "good-1", When = W(from), Note = "baseline" }], Now = Day.AddHours(20),
        });
        Assert.Equal("ledger", r.ListSource, "no profile: the ledger's text");
        Assert.Equal("Since 2026-12-20 11:00 (marked good: baseline): +1 mod, 1 install / update; 1 crash since (1 new signature, 0 recurring).", r.Summary, "summary");
        var text = SinceGood.Render(r);
        Assert.Contains("Mods:\n  added (1):\n    Mod New", text.Replace("\r\n", "\n"), "the mod");
        Assert.Contains("[update] Foo 1.0 -> 1.1", text, "the update");
        Assert.Contains("NEW", text, "the crash is new");
        Assert.Contains("the list changes come from Concord's notes", text, "where the list changes come from");
    }

    // ---------------------------------------------------------------- command line

    [Test]
    public static void Cli_mark_good_then_since_good_prints_text_and_json()
    {
        using var s = new Sandbox();
        var (code, text) = s.Run("ledger", "mark-good", "--note", "first boot fine", "--my-games", s.MyGames);
        Assert.Equal(0, code, text);
        Assert.Contains("marked good: good-", text, "the mark");
        Assert.Contains("the profile's lists kept in", text, "a copy of the lists");
        Thread.Sleep(1100);
        s.Write("profiles/Test/modlist.txt", "+New Mod\n+Config Mod\n+Dll Mod\n");
        (code, text) = s.Run("ledger", "since-good", "--my-games", s.MyGames);
        Assert.Equal(0, code, text);
        Assert.Contains("(marked good: first boot fine): +1 mod", text, "the new mod, from the mark's copy");
        (code, text) = s.Run("ledger", "since-good", "--json", "--my-games", s.MyGames);
        Assert.Equal(0, code, text);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal("added", doc.RootElement.GetProperty("mods")[0].GetProperty("change").GetString(), "JSON mods");
        Assert.Equal("lists", doc.RootElement.GetProperty("list_source").GetString(), "JSON list source");
        (code, text) = s.Run("ledger", "since-good", "--since", "nonsense-ref", "--my-games", s.MyGames);
        Assert.Equal(1, code, "an unknown --since fails: " + text);
        (code, text) = s.Run("help", "ledger");
        Assert.Contains("ledger since-good", text, "usage");
        Assert.Contains("ledger mark-good", text, "usage");
    }

    [Test]
    public static void Since_good_is_lock_free_and_mark_good_takes_the_lock()
    {
        Assert.False(Concord.Cli.Program.Writes(["ledger", "since-good"]), "since-good only reads");
        Assert.True(Concord.Cli.Program.Writes(["ledger", "mark-good"]), "mark-good writes");
    }
}
