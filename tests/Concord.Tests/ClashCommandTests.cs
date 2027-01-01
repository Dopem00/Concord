using System.Text.Json.Nodes;
using Concord.Core.Clash;
using Concord.Core.Mo2;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>concord clashes from the command line on a small list (lane w022-clash-page): the answer, the older answer, the
/// mods to pick, the player's own answers, and the MCP action that runs the same command.</summary>
public static class ClashCommandTests
{
    /// <summary>Base.esm in the game's Data, and four mods, low to high: Sharp Swords changes three names, Late Tweaks puts the
    /// first back and has its own idea of the second, Quiet Mod shares nothing, No Plugin has no plugin.</summary>
    private sealed class List : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("concord-clashcmd-").FullName;
        public string Root => Path.Combine(Dir, "ws");
        public Workspace Ws { get; }

        public List()
        {
            File.WriteAllText(Path.Combine(Dir, "ModOrganizer.ini"), $"[General]\ngamePath={Path.Combine(Dir, "Game").Replace('\\', '/')}\nselected_profile=Test\n");
            Save("Game/Data", "Base.esm", b => b.Top("WEAP", Sword(0x801, "One", "Sword"), Sword(0x802, "Two", "Axe"), Sword(0x803, "Three", "Bow")));
            Save("mods/Sharp Swords", "Sharp.esp", b => b.Master("Base.esm").Top("WEAP", Sword(0x801, "One", "Sharp Sword"), Sword(0x802, "Two", "Sharp Axe"), Sword(0x803, "Three", "Sharp Bow")));
            Late("Sword");
            Save("mods/Quiet Mod", "Quiet.esp", b => b.Master("Base.esm").Top("WEAP", Sword(0x01000801, "Own", "Own")));
            Directory.CreateDirectory(Path.Combine(Dir, "mods", "No Plugin"));
            Directory.CreateDirectory(Path.Combine(Dir, "overwrite"));
            var profile = Path.Combine(Dir, "profiles", "Test");
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+No Plugin\n+Quiet Mod\n+Late Tweaks\n+Sharp Swords\n");
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Base.esm\n*Sharp.esp\n*Late.esp\n*Quiet.esp\n");
            File.WriteAllText(Path.Combine(profile, "loadorder.txt"), "Base.esm\nSharp.esp\nLate.esp\nQuiet.esp\n");
            Ws = Workspace.Init(new Instance(Dir), "Test", Root);
        }

        public void Late(string first) =>
            Save("mods/Late Tweaks", "Late.esp", b => b.Master("Base.esm").Top("WEAP", Sword(0x801, "One", first), Sword(0x802, "Two", "Late Axe")));

        private void Save(string dir, string name, Action<EspBuilder> fill)
        {
            var b = new EspBuilder();
            fill(b);
            Directory.CreateDirectory(Path.Combine(Dir, dir));
            b.Save(Path.Combine(Dir, dir), name);
        }

        private static byte[] Sword(uint id, string edid, string name) =>
            EspBuilder.Record("WEAP", id, EspBuilder.Cat(EspBuilder.Sub("EDID", EspBuilder.Z(edid)), EspBuilder.Sub("FULL", EspBuilder.Z(name))));

        /// <summary>Runs "clashes ..." on this list.</summary>
        public (int Code, string Out, string Err) Run(params string[] args)
        {
            var (o, e) = (Console.Out, Console.Error);
            var (so, se) = (new StringWriter(), new StringWriter());
            Console.SetOut(so);
            Console.SetError(se);
            try { return (Concord.Cli.Program.Dispatch(["clashes", .. args, "--workspace", Root]), so.ToString(), se.ToString()); }
            finally { Console.SetOut(o); Console.SetError(e); }
        }

        public string Ok(params string[] args)
        {
            var (code, text, err) = Run(args);
            Assert.Equal(0, code, string.Join(" ", args) + ": " + err + text);
            return text;
        }

        public JsonNode Read(params string[] args) => JsonNode.Parse(Ok([.. args, "--json"]))!;

        public void Dispose()
        {
            try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Test]
    public static void Clashes_read_says_what_the_mod_loses()
    {
        using var t = new List();
        var text = t.Ok("read", "--mod", "sharp swords");
        Assert.Contains("Sharp Swords: loses 2 of 3 shared records. 1 look, 1 wanted (0 known patch or tool, 1 both changed), 0 harmless.", text, "header");
        Assert.Contains("LOOK  Late.esp  WEAP 1  ", text, "card");
        Assert.Contains("(000801)", text, "its id");
        Assert.Contains(@"every record: state\record-clashes\Sharp Swords.jsonl", text, "rows file");
        Assert.True(File.Exists(ClashFiles.Summary(t.Ws)), "summary");
        Assert.Contains("WANTED  Late.esp  WEAP 1", t.Ok("--mod", "Sharp Swords", "--filter", "wanted"), "filter wanted, read is the default");
        Assert.Contains("Nothing under harmless.", t.Ok("--mod", "Sharp Swords", "--filter", "harmless"), "nothing there");
        Assert.Contains(" more card", t.Ok("--mod", "Sharp Swords", "--filter", "WEAP", "--limit", "1"), "limit");
        var one = t.Ok("--mod", "Sharp Swords", "--name", "000801");
        Assert.Contains("every plugin: Base.esm > Sharp.esp > Late.esp", one, "chain");
        Assert.Contains("before Sword | mine Sharp Sword | now Sword (Late.esp)", one, "three values");
        Assert.Equal(one, t.Ok("--mod", "Sharp Swords", "--name", "one"), "by editor id");
        Assert.Contains("'nothing' is not among the clashes of Sharp Swords. Try the editor id", t.Ok("--mod", "Sharp Swords", "--name", "nothing"), "unknown record");
    }

    [Test]
    public static void Clashes_read_answers_from_the_last_read_until_the_list_changes()
    {
        using var t = new List();
        Assert.Equal(1, t.Run("read").Code, "nothing read yet");
        t.Ok("--mod", "Sharp Swords");
        var file = ClashFiles.Summary(t.Ws);
        var s = ClashReport.ReadSummary(t.Ws)!;
        s.Profile = "marked";
        ClashReport.WriteSummary(t.Ws, s);
        t.Ok("--mod", "Sharp Swords");
        Assert.Contains("marked", File.ReadAllText(file), "the same list: not read again");
        t.Ok("--mod", "Sharp Swords", "--force");
        Assert.False(File.ReadAllText(file).Contains("marked"), "--force reads again");
        Assert.False((bool)t.Read("status")["changed"]!, "same list");
        Assert.False(t.Ok("mods", "--json").Trim().Contains('\n'), "the long list of mods is one line for the window");

        t.Late("A Longer Sword");
        var status = t.Read("status");
        Assert.True((bool)status["changed"]!, "changed");
        Assert.Equal("1 plugin changed", (string?)status["why"], "why");
        Assert.Contains("This is an older answer. 1 plugin changed since.", t.Ok("read"), "without --mod the older answer, said so");
        Assert.Contains("0 look, 2 wanted", t.Ok("--mod", "Sharp Swords"), "with --mod read again");
        Assert.False(t.Ok("read").Contains("older answer"), "fresh again");
    }

    [Test]
    public static void Clashes_read_takes_several_mods_and_keeps_earlier_ones()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        var two = t.Read("read", "--mod", "Late Tweaks;Quiet Mod")["mods"]!.AsArray();
        Assert.Equal("Late Tweaks|Quiet Mod", string.Join("|", two.Select(m => (string?)m!["mod"])), "in the order asked");
        Assert.Equal(1, (int)two[0]!["wins"]!["look"]!, "the winner's side of the same clash");
        Assert.Equal(0, (int)two[1]!["shared"]!, "shares nothing");
        Assert.Equal(3, ClashReport.ReadSummary(t.Ws)!.Mods.Count, "the first mod stays in the file");
        Assert.True(File.Exists(Path.Combine(t.Root, "state", "record-clashes", "Sharp Swords.jsonl")), "and its rows");
    }

    [Test]
    public static void Clashes_refuses_what_it_cannot_read()
    {
        using var t = new List();
        void Bad(string says, params string[] args)
        {
            var r = t.Run(args);
            Assert.Equal(1, r.Code, string.Join(" ", args));
            Assert.Contains(says, r.Err, string.Join(" ", args));
        }
        Bad("did you mean: Sharp Swords", "--mod", "sharp");
        Bad("did you mean: Sharp Swords", "--mod", "Sharp.esp");
        Bad("has no plugin that is switched on", "--mod", "No Plugin");
        Bad("not an enabled mod", "--mod", "Sharp Swords;Nobody");
        Bad("give 1 or more", "--mod", "Sharp Swords", "--limit", "0");
        Bad("a record type such as NPC_", "--mod", "Sharp Swords", "--filter", "all of it");
        Bad("a mod is named with --mod", "read", "Sharp Swords");
        Bad("clashes fix [--mod NAME", "fix", "--mod", "Sharp Swords");
        Bad("a mod is named with --mod", "fix", "Sharp Swords");
        Bad("one shows the patch, the other writes it", "fix", "--dry-run", "--yes");
        Assert.False(File.Exists(ClashFiles.Summary(t.Ws)), "nothing written");
    }

    [Test]
    public static void Clashes_mods_and_status_are_what_the_page_opens_with()
    {
        using var t = new List();
        var mods = t.Read("mods")["mods"]!.AsArray();
        Assert.Equal("Late Tweaks|Quiet Mod|Sharp Swords", string.Join("|", mods.Select(m => (string?)m!["mod"])), "by name, only with a plugin, not the game");
        Assert.Equal("Late.esp", (string?)mods[0]!["plugins"]![0], "its plugins");
        var s = t.Read("status");
        Assert.False((bool)s["ready"]!, "nothing read yet");
        Assert.False((bool)s["changed"]!, "so nothing is old");
        Assert.True(s["patch"] == null && (int)s["waiting"]! == 0 && (int)s["extra"]! == 0, "no patch, nothing to put in one");
    }

    /// <summary>"Put mine back" from the command line, as the page and an AI app run it: the patch, what the page is told about
    /// it, the other answers, and an undo that gives the files back but not the answers.</summary>
    [Test]
    public static void Clashes_fix_and_what_the_page_is_told_about_it()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        string[] one = ["fix", "--mod", "Sharp Swords", "--record", "000801:Base.esm"], two = ["fix", "--mod", "Sharp Swords", "--record", "000802:Base.esm"];
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            var p = t.Read(one);
            Assert.False((bool)p["applied"]!, "a preview");
            var f = p["preview"]!["records"]![0]!["fields"]![0]!;
            Assert.Equal("Sword > Sharp Sword", $"{f["old"]} > {f["new"]}", "old and new value");
            Assert.True(t.Read("status")["patch"] == null, "nothing written");

            var id = (string)t.Read([.. one, "--yes"])["id"]!;
            var s = t.Read("status");
            Assert.Equal($"{id} Concord - Record Choices Patch.esp 1 1 True 0 0", $"{s["patch"]!["id"]} {s["patch"]!["plugin"]} {s["patch"]!["records"]} {s["patch"]!["edits"]} {(bool)s["patch"]!["can_undo"]!} {s["waiting"]} {s["extra"]}", "the patch in place");

            // MO2 lists the new mod: it is judged by nobody and offered nowhere
            var profile = Path.Combine(t.Dir, "profiles", "Test");
            File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Concord - Record Choices Patch\n" + File.ReadAllText(Path.Combine(profile, "modlist.txt")));
            foreach (var (file, star) in new[] { ("plugins.txt", "*"), ("loadorder.txt", "") })
                File.AppendAllText(Path.Combine(profile, file), star + "Concord - Record Choices Patch.esp\n");
            Assert.False((bool)t.Read("status")["changed"]!, "the last read is not old because of it");
            Assert.False((bool)s["patch"]!["on"]!, "written, not turned on in Mod Organizer 2 yet");
            Assert.True(s["patch"]!["notes"] is System.Text.Json.Nodes.JsonArray, "and what is left to do after that");
            Assert.False(t.Ok("mods", "--json").Contains("Record Choices"), "no mod to pick");
            Assert.Contains("1 look, 1 wanted", t.Ok("--mod", "Sharp Swords", "--force"), "judged as without it");

            Assert.Contains("clashes fix --drop", t.Run("decide", "fine", "--mod", "Sharp Swords", "--record", "000801:Base.esm").Err, "fine does not reach into the patch");
            Assert.Equal("mine", ClashDecisions.Load(t.Ws).Items.Single().Value, "still put back");

            t.Ok(two);
            var second = (string)t.Read([.. two, "--yes"])["id"]!;
            Assert.Equal(2, (int)t.Read("status")["patch"]!["records"]!, "both");
            Assert.Equal(0, Concord.Cli.Program.Dispatch(["xfix", "undo", second, "--apply", "--workspace", t.Root]), "undo");
            s = t.Read("status");
            Assert.Equal($"{id} 1 0", $"{s["patch"]!["id"]} {s["waiting"]} {s["extra"]}", "the patch before is back, one answer is not in it");
            t.Ok([.. two, "--drop"]);
            t.Ok([.. two, "--drop", "--yes"]);
            s = t.Read("status");
            Assert.Equal("1 0 0", $"{s["patch"]!["records"]} {s["waiting"]} {s["extra"]}", "taken back: they agree again");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    /// <summary>--yes writes what was looked at, so a --yes nobody looked before writes nothing, however often it is run.</summary>
    [Test]
    public static void Clashes_fix_yes_without_a_look_never_writes()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        string[] one = ["fix", "--mod", "Sharp Swords", "--record", "000801:Base.esm"], two = ["fix", "--mod", "Sharp Swords", "--record", "000802:Base.esm"];
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            for (var i = 0; i < 2; i++)
            {
                var r = t.Run([.. one, "--yes"]);
                Assert.Equal(1, r.Code, $"try {i + 1} is refused");
                Assert.Contains("without --yes first", r.Err, "and says what to do");
            }
            t.Ok(one);
            for (var i = 0; i < 2; i++)
            {
                var r = t.Run([.. two, "--yes"]);
                Assert.Equal(1, r.Code, $"another choice than the one looked at, try {i + 1}");
                Assert.Contains("without --yes", r.Err, "and says what to do");
            }
            Assert.True(t.Read("status")["patch"] == null, "nothing written");
            t.Ok(one);
            t.Ok([.. one, "--yes"]);
            Assert.True(t.Read("status")["patch"] != null, "looked at, then written");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    /// <summary>An undone patch leaves its line in the plugin list until MO2 is opened: the next patch gets the plain name,
    /// and nothing that is not in the game is called turned on.</summary>
    [Test]
    public static void Clashes_fix_after_an_undo_does_not_trip_over_the_old_line()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        string[] one = ["fix", "--mod", "Sharp Swords", "--record", "000801:Base.esm"];
        var profile = Path.Combine(t.Dir, "profiles", "Test");
        const string mod = "Concord - Record Choices Patch";
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            t.Ok(one);
            var id = (string)t.Read([.. one, "--yes"])["id"]!;
            File.WriteAllText(Path.Combine(profile, "modlist.txt"), $"+{mod}\n" + File.ReadAllText(Path.Combine(profile, "modlist.txt")));
            foreach (var (file, star) in new[] { ("plugins.txt", "*"), ("loadorder.txt", "") }) File.AppendAllText(Path.Combine(profile, file), star + mod + ".esp\n");
            Assert.True((bool)t.Read("status")["patch"]!["on"]!, "turned on");
            var ticked = File.ReadAllText(Path.Combine(profile, "plugins.txt"));
            Assert.Equal(0, Concord.Cli.Program.Dispatch(["xfix", "undo", id, "--apply", "--workspace", t.Root]), "undo");
            Assert.False(Directory.Exists(Path.Combine(t.Dir, "mods", mod)), "its folder is gone");
            // MO2 open meanwhile: its own save keeps the line and the tick
            File.WriteAllText(Path.Combine(profile, "plugins.txt"), ticked);

            var p = t.Read(one)["preview"]!["patch"]!;
            Assert.Equal(mod, (string?)p["mod_name"], "the plain name again");
            Assert.False(p["notes"]!.AsArray().Any(n => ((string)n!).Contains("Turn it off")), "nothing to turn off");
            t.Ok([.. one, "--yes"]);
            Assert.False((bool)t.Read("status")["patch"]!["on"]!, "the line alone does not put it in the game");
            File.WriteAllText(Path.Combine(profile, "modlist.txt"), File.ReadAllText(Path.Combine(profile, "modlist.txt")).Replace("-" + mod, "+" + mod));
            Assert.True((bool)t.Read("status")["patch"]!["on"]!, "its mod turned on: now it is");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    /// <summary>"Undo all" after three writes: one press takes every write out, and each undo says which files are where.</summary>
    [Test]
    public static void Clashes_undo_all_takes_back_every_write_and_the_words_match_the_files()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        string[] Pick(string id) => ["fix", "--mod", "Sharp Swords", "--record", id];
        string Write(params string[] pick) { t.Ok(pick); return (string)t.Read([.. pick, "--yes"])["id"]!; }
        (int Code, string Out) Undo(params string[] args)
        {
            var (keepOut, text) = (Console.Out, new StringWriter());
            Console.SetOut(text);
            try { return (Concord.Cli.Program.Dispatch(["xfix", "undo", .. args, "--workspace", t.Root]), text.ToString()); }
            finally { Console.SetOut(keepOut); }
        }
        var folder = Path.Combine(t.Dir, "mods", "Concord - Record Choices Patch");
        var modlist = Path.Combine(t.Dir, "profiles", "Test", "modlist.txt");
        var keep = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            var first = Write(Pick("000801:Base.esm"));
            File.WriteAllText(modlist, "+Concord - Record Choices Patch\n" + File.ReadAllText(modlist));
            var second = Write(Pick("000802:Base.esm"));

            // one step back: the first patch is in the game again, and both the preview and the result say so
            Assert.Contains($"bring back the patch you wrote before it, {first}", Undo(second).Out, "the preview names what comes back");
            var (code, said) = Undo(second, "--apply");
            Assert.Equal(0, code, said);
            Assert.True(Directory.Exists(folder), "the first patch is back");
            Assert.Contains($"{first} (1 record), is in MO2's mods again", said, "and the line says so");
            Assert.False(said.Contains("the mod folder is out of MO2's mods"), "not that the folder is gone: " + said);
            Assert.Contains("+Concord - Record Choices Patch", File.ReadAllText(modlist), "still on");

            // the first answer is taken back: only writes from before that still hold it
            Write(Pick("000802:Base.esm"));
            var third = Write([.. Pick("000801:Base.esm"), "--drop"]);
            Assert.Equal(1, (int)t.Read("status")["patch"]!["records"]!, "one thing left");
            Assert.False(Undo(third, "--all").Out.Contains("bring back"), "the preview of all brings nothing back");
            Assert.True(Directory.Exists(folder), "a preview");
            (code, said) = Undo(third, "--all", "--apply");
            Assert.Equal(0, code, said);
            Assert.False(Directory.Exists(folder), "one press, and no patch is left in MO2's mods");
            Assert.Contains("the mod folder is out of MO2's mods", said, "as the line says");
            Assert.Contains("The 2 you wrote before it stay in the backups too", said, "and where the others are");
            Assert.Contains("-Concord - Record Choices Patch", File.ReadAllText(modlist), "its mod is off");
            var s = t.Read("status");
            Assert.Equal("True 1 0", $"{s["patch"] == null} {s["waiting"]} {s["extra"]}", "the answer stays");

            var again = Write(Pick("000801:Base.esm"));
            Assert.False(Undo(again).Out.Contains("bring back"), "a patch made after that starts anew");

            // the first patch cannot come back (its copy is gone from the backups): said, and the mod is turned off
            var last = Write([.. Pick("000801:Base.esm"), "--drop"]);
            Directory.Delete(Path.Combine(t.Ws.BackupsDir, "xfix", again), true);
            (code, said) = Undo(last, "--apply");
            Assert.True(code == 0 && !Directory.Exists(folder), "undone");
            Assert.Contains("the mod folder is out of MO2's mods", said, "nothing came back, and the line does not claim it");
        }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    [Test]
    public static void Clashes_decide_keeps_an_answer_until_the_record_changes()
    {
        using var t = new List();
        const string card = "loses|look|Late.esp|WEAP";
        Assert.Contains("was not read yet", t.Run("decide", "fine", "--mod", "Sharp Swords", "--card", card).Err, "before a read");
        t.Ok("--mod", "Sharp Swords");
        Assert.Contains("1 record answered 'this is fine'", t.Ok("decide", "fine", "--mod", "Sharp Swords", "--card", card), "a card");
        Assert.Contains("[answered: 1]", t.Ok("--mod", "Sharp Swords"), "shown");
        var kept = ClashDecisions.Load(t.Ws).Items;
        Assert.Equal(1, kept.Count, "one record, one answer");
        Assert.Equal("fine", kept[0].Value, "value");
        Assert.True(kept[0].Now.Length > 0, "fingerprint");

        t.Ok("decide", "later", "--mod", "Sharp Swords", "--record", "000801:Base.esm");
        Assert.Equal("later", string.Join("|", ClashDecisions.Load(t.Ws).Items.Select(i => i.Value)), "over the earlier one");

        // Late.esp now says something else about the record: the old answer does not count
        t.Late("A Longer Sword");
        Assert.False(t.Ok("--mod", "Sharp Swords", "--filter", "wanted").Contains("[answered"), "asked again");

        Assert.Contains("1 answer taken back", t.Ok("decide", "clear", "--mod", "Sharp Swords", "--record", "000801:Base.esm"), "clear");
        Assert.Equal(0, ClashDecisions.Load(t.Ws).Items.Count, "none left");
        Assert.Contains("use: clashes fix", t.Run("decide", "mine", "--mod", "Sharp Swords", "--card", card).Err, "mine");
        Assert.Contains("in the last read", t.Run("decide", "fine", "--mod", "Sharp Swords", "--record", "000999:Base.esm").Err, "no such record");
        Assert.Contains("name the card or the record", t.Run("decide", "fine", "--mod", "Sharp Swords").Err, "not the whole mod at once");
    }

    [Test]
    public static void Clashes_decide_never_saves_over_a_file_it_cannot_read()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        var file = ClashDecisions.FileFor(t.Ws);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{ broken");
        string? said = null;
        try { ClashDecisions.Load(t.Ws); } catch (InvalidDataException e) { said = e.Message; }
        Assert.Contains("repair it or move it away", said ?? "", "load says it");
        int code;
        try { code = t.Run("decide", "fine", "--mod", "Sharp Swords", "--record", "000801:Base.esm").Code; }
        catch (InvalidDataException) { code = 1; } // Main says it
        Assert.Equal(1, code, "refused");
        Assert.Equal("{ broken", File.ReadAllText(file), "left as it was");
        Assert.Equal(0, t.Run("--mod", "Sharp Swords").Code, "reading works without the answers");
    }

    [Test]
    public static void Clashes_read_again_over_a_damaged_answer()
    {
        using var t = new List();
        t.Ok("--mod", "Sharp Swords");
        File.WriteAllText(ClashFiles.Summary(t.Ws), "{ broken");
        File.WriteAllText(ClashScan.FileFor(t.Ws), "{ broken");
        Assert.False((bool)t.Read("status")["ready"]!, "a damaged answer counts as none");
        Assert.Contains("1 look, 1 wanted", t.Ok("--mod", "Sharp Swords"), "read again");
        Assert.True((bool)t.Read("status")["ready"]!, "whole again");
    }

    [Test]
    public static void Clash_scan_says_what_changed_in_plain_words()
    {
        static ClashScan Of(params string[] p) => new() { Plugins = [.. p.Select(x => x.Split(':')).Select(x => new ClashScan.Line(x[0], "M", x.Length > 1 ? int.Parse(x[1]) : 1, 1))] };
        Assert.Null(Of("a", "b").Since(Of("A", "b")), "the same");
        Assert.Equal("1 plugin is new", Of("a", "b").Since(Of("a")), "new");
        Assert.Equal("2 plugins are gone", Of("a").Since(Of("a", "b", "c")), "gone");
        Assert.Equal("The load order changed", Of("b", "a").Since(Of("a", "b")), "order");
        Assert.Equal("1 plugin is new, 1 plugin is gone and 1 plugin changed", Of("a:2", "c").Since(Of("a", "b")), "all");
        var text = Of("a");
        text.Others.Add("x.modgroups|1|1");
        Assert.Equal("A text file or ModGroup file changed", text.Since(Of("a")), "texts");
    }

    [Test]
    public static void Mcp_runs_the_same_clashes_command()
    {
        Assert.True(Concord.Cli.McpServer.Grouped["concord_look"].Actions.Any(a => a.Name == "clashes"), "in concord_look");
        var tool = Concord.Cli.McpServer.Tools.First(x => x.Name == "concord_clashes");
        var argv = string.Join("|", tool.Args(new JsonObject { ["mods"] = new JsonArray("A", "B"), ["name"] = "000801", ["filter"] = "wins", ["limit"] = 4 }));
        Assert.Contains("clashes|read", argv, "the command");
        Assert.Contains("--mod|A;B|--name|000801|--filter|wins|--limit|4", argv, "its options");
        Assert.False(argv.Contains("--force"), "no more than that");
        Assert.True((bool)Concord.Cli.McpAnnotations.For("concord_clashes")["readOnlyHint"]!, "a read");
    }

    /// <summary>"Put mine back" for an AI app: it may look, and writing goes through the user's yes, however the words are put.</summary>
    [Test]
    public static void Mcp_clashes_fix_writes_only_with_the_users_yes()
    {
        Assert.True(Concord.Cli.McpServer.Grouped["concord_update"].Actions.Any(a => a.Name == "clashes fix"), "in concord_update");
        var tool = Concord.Cli.McpServer.Tools.First(x => x.Name == "concord_clashes_fix");
        static JsonObject Of(bool apply, params string[] w) => new() { ["args"] = new JsonArray([.. w.Select(x => (JsonNode)x)]), ["apply"] = apply };
        string Argv(bool apply, params string[] w) => string.Join("|", tool.Args(Of(apply, w)));
        string? Asks(bool apply, params string[] w) => Concord.Cli.McpServer.OutsideWrite("clashes_fix", Of(apply, w));

        string[] one = ["--mod", "Sharp Swords", "--record", "000801:Base.esm"];
        Assert.Contains("clashes|fix", Argv(false, one), "the command");
        Assert.Contains("--mod|Sharp Swords|--record|000801:Base.esm", Argv(false, one), "its words");
        // a word that is wrong or has no value is refused: left out, the patch was written anew from the old choices after a yes to the new one
        foreach (var w in new string[][] { ["--mod", "--yes"], ["--card", "--yes", .. one], ["--mod", "Sharp Swords", "--card"], ["--mod", "Sharp Swords", "--recrod", "000801:Base.esm"] })
            foreach (var apply in new[] { false, true })
            {
                var refused = false;
                try { Argv(apply, w); }
                catch (ArgumentException e) { refused = e.Message.Contains("clashes fix"); }
                Assert.True(refused, "refused, not left out: " + string.Join(" ", w));
            }
        foreach (var w in new string[][] { one, [], [.. one, "--yes"], [.. one, "--drop", "--yes"] })
        {
            Assert.False(Argv(false, w).Contains("--yes"), "no yes of its own: " + string.Join(" ", w));
            Assert.Null(Asks(false, w), "a preview asks nothing: " + string.Join(" ", w));
            Assert.True(Argv(true, w).EndsWith("|--yes"), "apply writes: " + string.Join(" ", w));
            Assert.True(Asks(true, w) != null, "and the user is asked: " + string.Join(" ", w));
        }
        Assert.Contains("TAKE BACK", Asks(true, [.. one, "--drop"])!, "what is asked");
        Assert.Contains("Sharp Swords", Asks(true, one)!, "with the mod's name");
        Assert.Contains("xfix|changes", Argv(true, "changes"), "the patches written");
        Assert.Null(Asks(true, "changes"), "only a list");
        Assert.False(Argv(false, "undo", "rc-1", "--apply").Contains("--apply"), "undo without the yes only looks");
        Assert.Contains("xfix|undo", Argv(true, "undo", "rc-1"), "undo");
        Assert.True(Argv(true, "undo", "rc-1").EndsWith("rc-1|--apply"), "for real");
        Assert.True(Argv(true, "undo", "rc-1", "--all").EndsWith("rc-1|--all|--apply"), "every write at once");
        Assert.Contains("UNDO the patch rc-1", Asks(true, "undo", "rc-1")!, "asked with its id");

        // "Put lost land back" goes through the same tool
        Assert.Contains("land|look", Argv(false, "land"), "the land look");
        Assert.Contains("land|status", Argv(true, "land", "status"), "its state");
        Assert.Null(Asks(true, "land", "status"), "which only looks");
        string[] pick = ["land", "pick", "--cell", "009751:Skyrim.esm;009752:Skyrim.esm", "--mod", "Sharp Swords", "--use"];
        Assert.Contains("land|pick|--cell|009751:Skyrim.esm;009752:Skyrim.esm|--mod|Sharp Swords|--use", Argv(true, pick), "an answer");
        Assert.False(Argv(true, pick).Contains("--dry-run"), "kept after the yes");
        Assert.True(Argv(false, pick).EndsWith("|--dry-run"), "without the yes only shown");
        Assert.Contains("Sharp Swords", Asks(true, pick)!, "the user sees the answer");
        foreach (var w in new string[][] { ["land"], ["land", "look", "--yes"], ["land", "--yes"], pick })
        {
            Assert.False(Argv(false, w).Contains("--yes"), "land, no yes of its own: " + string.Join(" ", w));
            Assert.Null(Asks(false, w), "land, a preview asks nothing: " + string.Join(" ", w));
            Assert.True(Asks(true, w) != null, "land, the user is asked: " + string.Join(" ", w));
            Assert.Equal(w != pick, Argv(true, w).EndsWith("|--yes"), "land, only the look writes a patch: " + string.Join(" ", w));
        }
        foreach (var w in new string[][] { ["land", "--mod", "--yes"], ["land", "009751:Skyrim.esm"], ["land", "pick", "--cells", "0,0", "--keep"], ["land", "pick", "look", "--keep"] })
            try { Argv(false, w); throw new AssertException("land, a word that is not known: " + string.Join(" ", w)); }
            catch (ArgumentException e) { Assert.Contains("is not known", e.Message, string.Join(" ", w)); }
        Assert.True((bool)Concord.Cli.McpAnnotations.For("concord_clashes_fix")["destructiveHint"]!, "marked as a write");
    }

    /// <summary>A word that is left out changes what is written: --plugin with a typing mistake made "fixit links" take every plugin.</summary>
    [Test]
    public static void Mcp_a_word_a_write_does_not_know_is_refused_before_the_question()
    {
        static string? Problem(string tool, string action, params string[] w) => Concord.Cli.McpServer.Prepare(tool, new JsonObject
            { ["action"] = action, ["args"] = new JsonArray([.. w.Select(x => (JsonNode)x)]), ["apply"] = true }).Problem;
        var (links, plugin) = (Concord.Cli.McpServer.Grouped.First(g => g.Value.Actions.Any(a => a.Name == "fixit links")).Key,
            Concord.Cli.McpServer.Grouped.First(g => g.Value.Actions.Any(a => a.Name == "plugin")).Key);
        Assert.Contains("'--plugins' is not known", Problem(links, "fixit links", "--plugins", "A.esp") ?? "", "a typing mistake");
        Assert.Contains("--plugin needs its value", Problem(links, "fixit links", "--plugin") ?? "", "no value");
        Assert.Contains("'A.esp' is not known", Problem(links, "fixit links", "A.esp") ?? "", "a name without its option");
        Assert.Null(Problem(links, "fixit links", "--plugin", "A.esp", "--max", "5"), "what it knows");
        Assert.Contains("'--inplace' is not known", Problem(plugin, "plugin", "write", "A.esp", "New.esp", "--old", "Old.esp", "--inplace") ?? "", "a typing mistake");
        Assert.Contains("--map needs its value", Problem(plugin, "plugin", "write", "A.esp", "New.esp", "--old", "Old.esp", "--map") ?? "", "no value");
        Assert.Null(Problem(plugin, "plugin", "write", "A.esp", "New.esp", "--old", "Old.esp", "--in-place"), "what it knows");
    }
}
