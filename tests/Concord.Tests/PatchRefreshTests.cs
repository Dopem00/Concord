using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;
using static Concord.Tests.EspBuilder;
using Prog = Concord.Cli.Program;

namespace Concord.Tests;

/// <summary>"Refresh my Concord patches", from the command to the files, on made-up lists: one patch of each writer, what the
/// page says about it, and that a refresh is all or none and can be taken back to the byte.</summary>
public static partial class PatchRefreshTests
{
    private const string Npcs = "Npc Mod", Gear = "gear", Keywords = "keywords";

    // ---- a small list -----------------------------------------------------------------------------------------------------

    /// <summary>MO2 and the game closed, and every fake put back after.</summary>
    private static void Night(Action act)
    {
        var (run, tools, clean) = (Prog.RunningNow, Prog.LinkFixTools, Prog.ItmCleanerOverride);
        try { Prog.RunningNow = () => new HashSet<string>(); act(); }
        finally { (Prog.RunningNow, Prog.LinkFixTools, Prog.ItmCleanerOverride) = (run, tools, clean); }
    }

    private static (int Code, string Text) Patches(Sandbox sb, params string[] args) => PatchesAt(sb.Ws, args);

    private static (int Code, string Text) PatchesAt(string ws, params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        var (w, quiet) = (new StringWriter(), new StringWriter());
        Console.SetOut(w);
        Console.SetError(quiet);
        try
        {
            var code = Prog.RunOwnPatches(Workspace.Open(ws), Prog.Positional(args), Prog.ParseOptions(args));
            return (code, w + (code == 0 ? "" : quiet.ToString()));
        }
        finally { Console.SetOut(o); Console.SetError(e); }
    }

    private static List<PatchRow> Rows(Sandbox sb, string command = "status", params string[] more) => Whole(sb, command, more).Patches;

    private static PatchReport Whole(Sandbox sb, string command = "status", params string[] more)
    {
        var (code, text) = Patches(sb, [command, "--json", .. more]);
        Assert.Equal(0, code, command + ": " + text);
        return System.Text.Json.JsonSerializer.Deserialize<PatchReport>(JsonNode.Parse(text)!["report"]!.ToJsonString(), Json.Options)!;
    }

    private static PatchRow One(Sandbox sb, string command = "status", params string[] more)
    {
        var rows = Rows(sb, command, more);
        Assert.Equal(1, rows.Count, "one patch");
        return rows[0];
    }

    /// <summary>Preview, then do it. Returns the id of the refresh.</summary>
    private static string Refresh(Sandbox sb)
    {
        var (code, text) = Patches(sb, "refresh");
        Assert.Equal(0, code, "preview: " + text);
        Assert.Contains("nothing has changed yet", text, "a preview");
        (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(0, code, "refresh: " + text);
        return PatchRefresh.Changes(Path.Combine(sb.Ws, "state"))[0].Id;
    }

    /// <summary>Every file in MO2's mods with its bytes, so "as before" means just that.</summary>
    private static string Mods(Sandbox sb) => string.Join("\n", Directory.GetFiles(Path.Combine(sb.Root, "mods"), "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(f => Path.GetRelativePath(sb.Root, f) + " " + Ledger.Sha256(f)));

    private static int Entries(Sandbox sb) => Ledger.Read(Ledger.FileFor(sb.Ws)).Count;

    private static byte[] Armor(uint id, string e) => Record("ARMO", id, Cat(Sub("EDID", Z(e)), Sub("BOD2", U32(4, 0))));

    private static byte[] Npc(uint id, string e, uint[] items, uint[] keywords) => Record("NPC_", id, Cat([Sub("EDID", Z(e)), Sub("ACBS", new byte[24]), Sub("RNAM", U32(7)),
        Sub("COCT", U32((uint)items.Length)), .. items.Select(i => Sub("CNTO", U32(i, 1))), Sub("KSIZ", U32((uint)keywords.Length)), Sub("KWDA", U32(keywords))]));

    /// <summary>The bandit wears two cuirasses (the gear patch), the guard has an empty keyword (the keyword patch).</summary>
    private static void NpcMod(Sandbox sb, string bandit = "Bandit", string guard = "Guard", bool twice = true, bool empty = true) =>
        new EspBuilder().Top("KYWD", Record("KYWD", 0x700, Sub("EDID", Z("Kw")))).Top("ARMO", Armor(0x800, "CuirassA"), Armor(0x801, "CuirassB"))
            .Top("NPC_", Npc(0x830, bandit, twice ? [0x800, 0x801] : [0x800], [0x700]), Npc(0x831, guard, [0x800], empty ? [0x700, 0] : [0x700]))
            .Save(Path.Combine(sb.Root, "mods", Npcs), "Skyrim.esm");

    private static Sandbox List(params string[] ports)
    {
        var sb = new Sandbox(new Dictionary<string, string> { ["mods/Npc Mod/readme.txt"] = "x" });
        NpcMod(sb);
        On(sb);
        foreach (var p in ports)
        {
            foreach (var step in new[] { Array.Empty<string>(), ["--apply"] })
                if (sb.Run(["xfix", "write", p, .. step]) is { Code: not 0 } r) throw new InvalidOperationException(p + ": " + r.Text);
            On(sb);
        }
        return sb;
    }

    /// <summary>Npcs.esp with a person of its own who wears the same cuirass twice: a patch for it needs that plugin.</summary>
    private static void Own(Sandbox sb) => new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x01000840, "Local", [0x800, 0x801], [0x700]))
        .Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Npcs.esp");

    /// <summary>The list with Npcs.esp on, and one patch for both plugins.</summary>
    private static Sandbox WithOwn()
    {
        var sb = List();
        Own(sb);
        On(sb, more: ["Npcs.esp"]);
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] })
            if (sb.Run(["xfix", "write", Gear, .. step]) is { Code: not 0 } r) throw new InvalidOperationException(r.Text);
        On(sb, more: ["Npcs.esp"]);
        return sb;
    }

    private static List<string> Written(Sandbox sb) => Directory.GetFiles(Path.Combine(sb.Root, "mods"), "Concord - *.esp", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).ToList();

    private static string Patch(Sandbox sb, string like) => Written(sb).Single(f => Path.GetFileName(f).Contains(like, StringComparison.OrdinalIgnoreCase));

    /// <summary>All mods and plugins on, Concord's last (after: a plugin that loads behind them).</summary>
    private static void On(Sandbox sb, string[]? after = null, string[]? more = null)
    {
        var ours = Written(sb).Select(f => Path.GetFileName(f)).ToList();
        sb.Write("profiles/Test/modlist.txt", string.Join("\n", ours.Select(p => "+" + Path.GetFileNameWithoutExtension(p))) + "\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", string.Join("\n", new[] { "Skyrim.esm" }.Concat(more ?? []).Concat(ours).Concat(after ?? []).Select(p => "*" + p)) + "\n");
    }

    private static bool Holds(string plugin, string text) => Encoding.ASCII.GetString(File.ReadAllBytes(plugin)).Contains(text, StringComparison.Ordinal);

    // ---- xEdit's fixes --------------------------------------------------------------------------------------------------------

    [Test]
    public static void A_patch_is_right_until_its_source_changes_and_a_refresh_brings_the_new_value() => Night(() =>
    {
        using var sb = List(Gear);
        var patch = Patch(sb, "Gear");
        var row = One(sb);
        Assert.Equal("right", row.State, "just written: " + row.Why);
        Assert.True(row.Enabled, "and on");

        NpcMod(sb, bandit: "BanditTwo");
        Assert.True(Holds(patch, "Bandit") && !Holds(patch, "BanditTwo"), "the patch brings the old name back");
        row = One(sb);
        Assert.Equal("source changed rebuild", $"{row.State} {row.Action}", row.Why);
        var before = Mods(sb);
        var entries = Entries(sb);
        var id = Refresh(sb);
        Assert.True(Holds(patch, "BanditTwo"), "the new name is in the patch");
        Assert.Equal(1, Entries(sb) - entries, "one History entry for one patch");
        Assert.Equal("right", One(sb).State, "right again");

        // a second refresh changes nothing
        var after = Mods(sb);
        var (code, text) = Patches(sb, "refresh");
        Assert.Contains("Nothing to refresh", text, "the preview says so");
        (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("nothing was written", text, "and so does the second refresh");
        Assert.Equal(after, Mods(sb), "not one byte");
        Assert.Equal(1, PatchRefresh.Changes(Path.Combine(sb.Ws, "state")).Count, "and no new entry to undo");

        // the undo gives the same bytes back
        (code, text) = Patches(sb, "undo", id);
        Assert.Equal(0, code, text);
        Assert.Equal(after, Mods(sb), "the undo's preview changes nothing");
        (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Equal(before, Mods(sb), "every file is as it was before the refresh");
        Assert.Equal("source changed", One(sb).State, "and the page says so again");
        Assert.Equal(1, Patches(sb, "undo", id, "--apply").Code, "an undo is done once");
    });

    [Test]
    public static void A_patch_whose_source_is_gone_or_mended_is_taken_out() => Night(() =>
    {
        using var sb = WithOwn();
        NpcMod(sb, twice: false);
        new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x01000840, "Local", [0x800], [0x700])).Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Npcs.esp");
        var row = One(sb);
        Assert.Equal("no longer needed remove", $"{row.State} {row.Action}", "the mod's update mended it: " + row.Why);

        // the file gone, its line still in plugins.txt: it may only be missing for now
        File.Delete(Path.Combine(sb.Root, "mods", "Config Mod", "Npcs.esp"));
        row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Npcs.esp", row.Why, "which one");
        Assert.Contains("open MO2 once", row.Blocked ?? "", "and what to do");
        On(sb);
        Assert.Equal("no longer needed", One(sb).State, "gone");
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.Equal(0, Written(sb).Count, "the patch is out of MO2's mods");
        Assert.Equal(0, Rows(sb).Count, "and off the page");
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Equal(before, Mods(sb), "the undo brings the same file back");
    });

    [Test]
    public static void A_plugin_that_cannot_be_read_proves_nothing() => Night(() =>
    {
        using var sb = List(Gear);
        File.WriteAllText(Path.Combine(sb.Root, "mods", Npcs, "Skyrim.esm"), "not a plugin");
        var row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", "never taken out on that ground: " + row.Why);
    });

    [Test]
    public static void A_patch_the_player_changed_is_never_replaced() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        var gear = Patch(sb, "Gear");
        var bytes = File.ReadAllBytes(gear);
        bytes[^1] ^= 1;
        File.WriteAllBytes(gear, bytes);
        NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
        var rows = Rows(sb).ToDictionary(r => r.Mod.Contains("Gear") ? Gear : Keywords);
        Assert.Equal("changed by you none", $"{rows[Gear].State} {rows[Gear].Action}", rows[Gear].Why);
        Assert.Contains("to keep your changes, do nothing", rows[Gear].Blocked!, "what to do");
        Refresh(sb);
        Assert.True(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(gear)), "the player's file is untouched");
        Assert.True(Holds(Patch(sb, "Keywords"), "GuardTwo"), "the other one is new");

        // a file the player put beside the patch makes the folder theirs as well
        sb.Write($"mods/{Path.GetFileNameWithoutExtension(Patch(sb, "Keywords"))}/notes.txt", "mine");
        NpcMod(sb, guard: "GuardThree");
        Assert.Equal(2, Rows(sb).Count(r => r.State == "changed by you"), "both");
    });

    [Test]
    public static void When_the_second_patch_fails_the_first_goes_back() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
        Assert.Equal(2, Rows(sb).Count(r => r.Action == "rebuild"), "both are old");
        var before = Mods(sb);
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        // the list is read at the start and before each patch is written: MO2 comes up before the second one
        var written = 0;
        Prog.RunningNow = () => PatchRefresh.Changes(Path.Combine(sb.Ws, "state")).FirstOrDefault()?.Steps.Count == 2 && written++ == 0 ? new HashSet<string> { "ModOrganizer" } : [];
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(1, code, "refused: " + text);
        Assert.Equal(1, written > 0 ? 1 : 0, "the second write was reached");
        Assert.Contains("went back too", text, "said");
        Assert.Equal(before, Mods(sb), "all patches as they were");
        var s = PatchRefresh.Changes(Path.Combine(sb.Ws, "state"))[0];
        Assert.False(PatchRefresh.Undoable(s, new PatchPlaces(Path.Combine(sb.Ws, "state"), "", "")).Ok, "nothing of it is left to undo");
        Prog.RunningNow = () => new HashSet<string>();
        Refresh(sb);
        Assert.True(Rows(sb).All(r => r.State == "right"), "and it can be tried again");
    });

    [Test]
    public static void A_refresh_is_refused_beside_mo2_and_when_the_list_changed_since_the_preview() => Night(() =>
    {
        using var sb = List(Gear);
        NpcMod(sb, bandit: "BanditTwo");
        Assert.Contains("no preview yet", Patches(sb, "refresh", "--apply").Text, "a preview comes first");
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        var before = Mods(sb);
        Prog.RunningNow = () => new HashSet<string> { "ModOrganizer" };
        Assert.Equal(1, Patches(sb, "refresh", "--apply").Code, "beside MO2");
        Prog.RunningNow = () => new HashSet<string>();
        Assert.Equal(before, Mods(sb), "nothing written");
        NpcMod(sb, bandit: "BanditThree");
        before = Mods(sb);
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(1, code, text);
        Assert.Contains("changed since the check", text, "says why");
        Assert.Equal(before, Mods(sb), "nothing written");
    });

    [Test]
    public static void An_undo_stops_when_a_new_patch_was_changed_since() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
        var id = Refresh(sb);
        File.AppendAllText(Patch(sb, "Keywords"), "x");
        var before = Mods(sb);
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(1, code, text);
        Assert.Contains("Nothing was changed", text, "said");
        Assert.Equal(before, Mods(sb), "neither of the two");
        Assert.Contains("would throw that change away. The patch from before is kept in ", text, "why, and where the old one is");
        Assert.False(text.Contains("by hand", StringComparison.Ordinal), "no advice that leaves the old one out");
    });

    [Test]
    public static void A_refresh_that_was_stopped_half_way_is_named_and_goes_back_first() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
        var before = Mods(sb);
        var id = Refresh(sb);
        var file = PatchRefresh.FileOf(Path.Combine(sb.Ws, "state"), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        s.Pid = int.MaxValue; // the process that wrote is gone
        Json.Write(file, s);
        Assert.Contains($"concord patches undo {id} --apply", string.Join(" ", HalfDone.Find(Workspace.Open(sb.Ws), null).Select(x => x.Next)), "Concord says so at the start");
        var (code, text) = Patches(sb, "refresh");
        Assert.Equal(1, code, "no other refresh on top: " + text);
        Assert.Contains($"concord patches undo {id} --apply", text, "what to do");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        Assert.Equal(before, Mods(sb), "as before");
        Assert.Equal(0, Patches(sb, "refresh").Code, "and it can be tried again");
    });

    [Test]
    public static void The_later_refresh_goes_back_first() => Night(() =>
    {
        using var sb = List(Gear);
        var start = Mods(sb);
        NpcMod(sb, bandit: "BanditTwo");
        var one = Refresh(sb);
        NpcMod(sb, bandit: "BanditThree");
        var two = Refresh(sb);
        // both can carry the same second in their ids
        Assert.Equal($"{two} {one}", string.Join(" ", PatchRefresh.Changes(Path.Combine(sb.Ws, "state")).Select(s => s.Id)), "newest first");
        Assert.Contains("undo that one first", Patches(sb, "undo", one, "--apply").Text, "not over the later one's head");
        Assert.Equal(0, Patches(sb, "undo", two, "--apply").Code, "the later one");
        Assert.Equal(0, Patches(sb, "undo", one, "--apply").Code, "then this one");
        NpcMod(sb);
        Assert.Equal(start, Mods(sb), "back at the start");
    });

    [Test]
    public static void A_plugin_behind_the_patch_that_changes_its_record_is_named() => Night(() =>
    {
        using var sb = List(Gear);
        new EspBuilder().Master("Skyrim.esm").Top("NPC_", Npc(0x830, "Bandit", [0x800, 0x801], [0x700])).Save(Path.Combine(sb.Root, "mods", "Config Mod"), "Late.esp");
        On(sb, after: ["Late.esp"]);
        var row = One(sb);
        // the patch is made again on Late.esp's record; it still loads in front of it
        if (row.Action == "rebuild") { Refresh(sb); row = One(sb); }
        Assert.Equal("loads too early none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Late.esp", row.Why, "by name");
        Assert.Contains("below Late.esp", row.Blocked ?? "", "and what to do");
        On(sb, more: ["Late.esp"]);
        Assert.Equal("right", One(sb).State, "moved");
    });

    [Test]
    public static void A_patch_above_the_plugin_it_needs_is_named() => Night(() =>
    {
        using var sb = WithOwn();
        Assert.Equal("right", One(sb).State, One(sb).Why);
        On(sb, after: ["Npcs.esp"]);
        var row = One(sb);
        Assert.Equal("loads too early none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("Npcs.esp loads after it, and it needs that plugin", row.Why, "why");
        Assert.Contains("below Npcs.esp", row.Blocked ?? "", "and what to do");
    });

    [Test]
    public static void A_patch_that_is_off_is_checked_too() => Night(() =>
    {
        using var sb = List(Gear);
        sb.Write("profiles/Test/plugins.txt", "*Skyrim.esm\n");
        var row = One(sb);
        Assert.Equal("right False", $"{row.State} {row.Enabled}", row.Why);
        NpcMod(sb, bandit: "BanditTwo");
        Assert.Equal("source changed", One(sb).State, "off or on");
    });

    // ---- "Put mine back", and two patches on one record -----------------------------------------------------------------------------

    private static byte[] Weighty(uint id, string e, uint value, float weight) => Record("MISC", id, Cat(Sub("EDID", Z(e)), Sub("FULL", Z("Thing")), Sub("DATA", Cat(U32(value), F32(weight)))));

    /// <summary>Mine.esp gives the thing a value of 50, Later.esp takes it back; the player puts Mine's back.</summary>
    private static Sandbox Clash()
    {
        var sb = new Sandbox();
        Things(sb, "Base.esm", "Dll Mod", 1, 1);
        Things(sb, "Mine.esp", "Config Mod", 50, 1);
        Things(sb, "Later.esp", "Dll Mod", 1, 2);
        ClashOn(sb, false);
        var ws = Workspace.Open(sb.Ws);
        var profile = ws.OpenProfile(new Instance(sb.Root));
        using (var index = ClashIndex.Open(ws, ClashIndex.ActivePlugins(profile, VirtualData.Build(profile, new RunLog { Quiet = true })), HashCache.Load(ws)))
        {
            var judged = new ClashRules(index, ModGroups.None).Judge("Config Mod", index.Chains.SharedBy(index.PluginsOf("Config Mod")));
            ClashReport.WriteRows(ws, ClashReport.Summarize(index, judged), judged.Rows);
        }
        var opts = new Dictionary<string, string> { ["mod"] = "Config Mod", ["record"] = "000801:Base.esm" };
        var (o, e) = (Console.Out, Console.Error);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        try
        {
            Assert.Equal(0, Prog.RunClashFix(ws, ["fix"], opts), "previewed");
            Assert.Equal(0, Prog.RunClashFix(ws, ["fix"], new(opts) { ["yes"] = "true" }), "written");
        }
        finally { Console.SetOut(o); Console.SetError(e); }
        ClashOn(sb, true);
        return sb;
    }

    private static void Things(Sandbox sb, string plugin, string mod, uint value, float weight, string name = "Thing")
    {
        var b = new EspBuilder();
        if (plugin != "Base.esm") b.Master("Base.esm");
        b.Top("MISC", Weighty(0x801, name, value, weight)).Save(Path.Combine(sb.Root, "mods", mod), plugin);
    }

    private static void ClashOn(Sandbox sb, bool patch, bool mine = true)
    {
        var ours = "Concord - Record Choices Patch";
        sb.Write("profiles/Test/modlist.txt", $"{(patch ? $"+{ours}\n" : "")}{(mine ? "+" : "-")}Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Base.esm\n{(mine ? "*Mine.esp\n" : "")}*Later.esp\n{(patch ? $"*{ours}.esp\n" : "")}");
        sb.Write("profiles/Test/loadorder.txt", $"Base.esm\n{(mine ? "Mine.esp\n" : "")}Later.esp\n{(patch ? $"{ours}.esp\n" : "")}");
    }

    [Test]
    public static void Put_mine_back_follows_the_winner_and_asks_again_when_the_answers_values_changed() => Night(() =>
    {
        using var sb = Clash();
        var patch = Written(sb).Single();
        Assert.Equal("clash right", $"{One(sb).Kind} {One(sb).State}", One(sb).Why);

        // another value of the winner's: the answer stands, the patch is old
        Things(sb, "Later.esp", "Dll Mod", 1, 7);
        var row = One(sb);
        Assert.Equal("source changed rebuild", $"{row.State} {row.Action}", row.Why + " " + string.Join("; ", row.Ask));
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.Equal("right", One(sb).State, "made again");
        Assert.True(File.Exists(ClashPatch.AnswersFile(Path.Combine(sb.Ws, "state"), ClashPatch.InPlace(Path.Combine(sb.Ws, "state"))!.Id)), "its answers are kept with it");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        Assert.Equal(before, Mods(sb), "the same bytes");

        // the value the player put back is another one now
        Things(sb, "Mine.esp", "Config Mod", 60, 1);
        row = One(sb);
        Assert.Equal("ask again none", $"{row.State} {row.Action}", row.Why);
        Assert.Equal(1, row.Ask.Count, "which one");
        before = Mods(sb);
        Patches(sb, "refresh");
        Patches(sb, "refresh", "--apply");
        Assert.Equal(before, Mods(sb), "not refreshed without an answer");

        // the mod gone: nothing to put back
        ClashOn(sb, true, mine: false);
        row = One(sb);
        Assert.Equal("no longer needed remove", $"{row.State} {row.Action}", row.Why + " " + string.Join("; ", row.Ask));
        Assert.True(File.Exists(patch), "until the player refreshes");
        Refresh(sb);
        Assert.Equal(0, Written(sb).Count, "out");
    });

    /// <summary>The lost land patch is written by the card Put lost land back: this page names it, says where to renew it and never touches it.</summary>
    [Test]
    public static void The_lost_land_patch_is_named_and_left_alone() => Night(() =>
    {
        using var sb = List(Gear);
        const string name = "Concord - Lost Land Patch";
        var file = Path.Combine(sb.Root, "mods", name, name + ".esp");
        new EspBuilder().Master("Skyrim.esm").Top("STAT", Record("STAT", 0x8F0, Sub("EDID", Z("Rock")))).Save(Path.GetDirectoryName(file)!, name + ".esp");
        var s = new XfixWriteSession { Id = "20261225-120000-aa11", When = "2026-12-25T12:00:00", Port = LandBack.Port, Title = LandBack.Title, ModDir = Path.GetDirectoryName(file)!, Plugin = name + ".esp", Sha = Ledger.Sha256(file), Verified = true };
        Json.Write(Path.Combine(XfixWrite.SessionsDir(Path.Combine(sb.Ws, "state")), s.Id + ".json"), s);
        On(sb);
        PatchRow Land() => Rows(sb).Single(r => r.Kind == "land");

        Assert.Equal("not checked none", $"{Land().State} {Land().Action}", Land().Why);
        Assert.True(Land().Blocked == null && Whole(sb).Waiting == 0, "nothing waits for the player");
        Assert.Contains("concord land look --yes", string.Join(" ", Land().Notes), "how to renew it");
        Assert.Equal("right", Rows(sb).Single(r => r.Kind == "xfix").State, "the patch before it is not called too early");

        NpcMod(sb, bandit: "BanditTwo");
        var sha = Ledger.Sha256(file);
        Patches(sb, "refresh");
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(0, code, text);
        Assert.Contains("concord land look --yes", text, "the end says it once more");
        Assert.Equal(sha, Ledger.Sha256(file), "a refresh of the others leaves it");

        File.AppendAllText(file, "x");
        Assert.Equal("changed by you", Land().State, "and one the player changed is told as such");
    });

    [Test]
    public static void Two_patches_on_one_record_are_made_in_turn() => Night(() =>
    {
        // Mine.esp gives the bandit a health offset, Later.esp takes it back and gives them two cuirasses
        using var sb = List();
        byte[] Bandit(string e, ushort health, uint[] items) => Record("NPC_", 0x830, Cat([Sub("EDID", Z(e)), Sub("ACBS", Cat(new byte[20], BitConverter.GetBytes(health), new byte[2])), Sub("RNAM", U32(7)),
            Sub("COCT", U32((uint)items.Length)), .. items.Select(i => Sub("CNTO", U32(i, 1)))]));
        void Save(string plugin, string mod, byte[] npc) => new EspBuilder().Master("Skyrim.esm").Top("NPC_", npc).Save(Path.Combine(sb.Root, "mods", mod), plugin);
        Save("Mine.esp", "Config Mod", Bandit("Bandit", 50, [0x800]));
        Save("Later.esp", "Dll Mod", Bandit("Bandit", 0, [0x800, 0x801]));
        string[] both = ["Mine.esp", "Later.esp"];
        On(sb, more: both);
        Assert.Equal(0, sb.Run("xfix", "write", "gear").Code, "gear preview");
        Assert.Equal(0, sb.Run("xfix", "write", "gear", "--apply").Code, "gear");
        On(sb, more: both);

        var ws = Workspace.Open(sb.Ws);
        var profile = ws.OpenProfile(new Instance(sb.Root));
        List<ClashRow> rows;
        using (var index = ClashIndex.Open(ws, ClashIndex.ActivePlugins(profile, VirtualData.Build(profile, new RunLog { Quiet = true })), HashCache.Load(ws)))
        {
            var judged = new ClashRules(index, ModGroups.None).Judge("Config Mod", index.Chains.SharedBy(index.PluginsOf("Config Mod")));
            ClashReport.WriteRows(ws, ClashReport.Summarize(index, judged), judged.Rows);
            rows = judged.Rows;
        }
        Assert.True(rows.Any(r => r.Id == "000830:Skyrim.esm"), "a clash on the bandit");
        var opts = new Dictionary<string, string> { ["mod"] = "Config Mod", ["record"] = "000830:Skyrim.esm" };
        var (o, e) = (Console.Out, Console.Error);
        var said = new StringWriter();
        Console.SetOut(said);
        Console.SetError(said);
        try
        {
            Assert.Equal(0, Prog.RunClashFix(ws, ["fix"], opts), "previewed " + said);
            Assert.Equal(0, Prog.RunClashFix(ws, ["fix"], new(opts) { ["yes"] = "true" }), "written " + said);
        }
        finally { Console.SetOut(o); Console.SetError(e); }
        // the choices load after the gear patch and stand on it
        sb.Write("profiles/Test/modlist.txt", "+Concord - Record Choices Patch\n+" + Path.GetFileNameWithoutExtension(Patch(sb, "Gear")) + "\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*Mine.esp\n*Later.esp\n*{Path.GetFileName(Patch(sb, "Gear"))}\n*Concord - Record Choices Patch.esp\n");
        Assert.Equal("right right", string.Join(" ", Rows(sb).Select(r => r.State)), "each planned without itself: " + string.Join(" / ", Rows(sb).Select(r => $"{r.Mod}: {r.Why} {string.Join(";", r.Ask)}")));

        Save("Later.esp", "Dll Mod", Bandit("BanditTwo", 0, [0x800, 0x801]));
        Assert.Equal("rebuild rebuild", string.Join(" ", Rows(sb).Select(r => r.Action)), "both hold the old name");
        var before = Mods(sb);
        var id = Refresh(sb);
        Assert.True(Holds(Patch(sb, "Gear"), "BanditTwo") && Holds(Patch(sb, "Choices"), "BanditTwo"), "both hold the new one");
        Assert.Equal("right right", string.Join(" ", Rows(sb).Select(r => r.State)), "one refresh is enough");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        Assert.Equal(before, Mods(sb), "both back");
    });

    // ---- cleaned copies ---------------------------------------------------------------------------------------------------------------

    private static ItmClean.CleanRun FakeClean(ItmClean.CleanRequest r)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(r.Copy));
        var itm = (text.Length - text.Replace("[ITM]", "").Length) / 5;
        File.WriteAllBytes(r.Copy, Encoding.Latin1.GetBytes(text.Replace("[ITM]", "")));
        var log = string.Concat(Enumerable.Range(0, itm).Select(i => $"[00:01] Removing: GMST - Game Setting [GMST:0000{i:X4}] <fTest{i}>\n"));
        return new ItmClean.CleanRun(0, log + $"[00:02] Done: Removing \"Identical to Master\" records, Processed Records: 10, Removed Records: {itm}, Elapsed Time: 00:00\n");
    }

    [Test]
    public static void A_cleaned_copy_is_cleaned_again_when_its_plugin_is_updated() => Night(() =>
    {
        const string plugin = "Old.esp";
        using var sb = new Sandbox();
        var original = Path.Combine(sb.Root, "mods", "Config Mod", plugin);
        File.WriteAllBytes(original, ItmCleanTests.PluginBytes("ONE [ITM]"));
        sb.Write("profiles/Test/plugins.txt", $"*{plugin}\n");
        Prog.ItmCleanerOverride = FakeClean;
        Assert.Equal(0, sb.Run("itm", "apply", plugin).Code, "cleaned");
        sb.Write("profiles/Test/modlist.txt", $"+{ItmClean.FolderName(plugin)}\n+Config Mod\n+Dll Mod\n");
        var copy = Path.Combine(sb.Root, "mods", ItmClean.FolderName(plugin), plugin);
        Assert.Equal("itm right", $"{One(sb).Kind} {One(sb).State}", One(sb).Why);

        File.WriteAllBytes(original, ItmCleanTests.PluginBytes("TWO [ITM][ITM]"));
        Assert.Equal("source changed none", $"{One(sb).State} {One(sb).Action}", "a look runs no xEdit");
        var before = Mods(sb);
        var entries = Entries(sb);
        var id = Refresh(sb);
        Assert.True(Holds(copy, "TWO") && !Holds(copy, "[ITM]"), "the update, cleaned");
        Assert.Equal(1, Entries(sb) - entries, "one History entry");
        Assert.Equal("right", One(sb).State, "right");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "undo");
        Assert.Equal(before, Mods(sb), "the same bytes");

        // xEdit breaks between the preview and the write: the old copy stays
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        var runs = 0;
        Prog.ItmCleanerOverride = r => ++runs == 1 ? FakeClean(r) : new ItmClean.CleanRun(3, "crashed");
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal("1 2", $"{code} {runs}", text);
        Assert.Equal(before, Mods(sb), "the old one is back");

        Prog.ItmCleanerOverride = FakeClean;
        File.WriteAllBytes(original, ItmCleanTests.PluginBytes("THREE"));
        Assert.Equal("no longer needed remove", $"{One(sb, "refresh").State} {One(sb, "refresh").Action}", "the update has nothing to clean");
        Assert.Equal(0, Patches(sb, "refresh", "--apply").Code, "out");
        Assert.False(File.Exists(copy), "out of MO2's mods");
    });

    /// <summary>A cleaned copy of each plugin of Config Mod, all on.</summary>
    private static Sandbox CleanedCopies(ItmClean.Cleaner cleaner, params (string Plugin, string Payload, string[] Masters)[] plugins)
    {
        var sb = new Sandbox();
        foreach (var (plugin, payload, masters) in plugins) File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", plugin), ItmCleanTests.PluginBytes(payload, masters));
        sb.Write("profiles/Test/plugins.txt", string.Concat(plugins.Select(p => $"*{p.Plugin}\n")));
        Prog.ItmCleanerOverride = cleaner;
        var on = "+Config Mod\n+Dll Mod\n";
        foreach (var (plugin, _, _) in plugins)
        {
            if (sb.Run("itm", "apply", plugin) is { Code: not 0 } r) throw new InvalidOperationException(r.Text);
            sb.Write("profiles/Test/modlist.txt", on = $"+{ItmClean.FolderName(plugin)}\n{on}");
        }
        return sb;
    }

    [Test]
    public static void A_cleaned_copy_another_profile_may_need_is_left_alone() => Night(() =>
    {
        const string plugin = "Old.esp";
        using var sb = CleanedCopies(FakeClean, (plugin, "ONE [ITM]", []));
        var copy = "+" + ItmClean.FolderName(plugin);
        // off here, and its mod too: it is another profile's
        sb.Write("profiles/Test/modlist.txt", $"-{copy[1..]}\n-Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", "");
        Assert.Equal("not checked none", $"{One(sb).State} {One(sb).Action}", "off in this profile: " + One(sb).Why);

        // on here, and the only copy of a plugin that is on
        sb.Write("profiles/Test/modlist.txt", $"{copy}\n-Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*{plugin}\n");
        var row = One(sb);
        Assert.Equal("no longer needed none", $"{row.State} {row.Action}", "the list would lose the plugin: " + row.Why);
        Assert.True(row.Blocked != null, "says why");

        // nothing left to clean, but another profile has the copy on
        sb.Write("profiles/Test/modlist.txt", $"{copy}\n+Config Mod\n+Dll Mod\n");
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", plugin), ItmCleanTests.PluginBytes("TWO"));
        Assert.Equal("remove", One(sb, "refresh").Action, "this profile alone");
        sb.Write("profiles/Other/modlist.txt", $"{copy}\n+Dll Mod\n");
        row = One(sb, "refresh");
        Assert.Equal("none", row.Action, row.Why);
        Assert.Contains("Other", row.Blocked ?? "", "names the profile");

        // the same mod with something to clean: right for both profiles
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", plugin), ItmCleanTests.PluginBytes("TWO [ITM]"));
        Assert.Equal("rebuild", One(sb, "refresh").Action, "made from the same mod");
        // from another mod: the other profile may not have that one
        Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "Newer Mod"));
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Newer Mod", plugin), ItmCleanTests.PluginBytes("THREE [ITM]"));
        sb.Write("profiles/Test/modlist.txt", $"{copy}\n+Newer Mod\n+Config Mod\n+Dll Mod\n");
        row = One(sb, "refresh");
        Assert.Equal("none", row.Action, "made from another mod: " + row.Why);
        Assert.Contains("Newer Mod", row.Blocked ?? "", "names it");
    });

    [Test]
    public static void A_cleaned_copy_is_planned_on_the_new_copy_of_its_master() => Night(() =>
    {
        // what xEdit takes out depends on the masters: here their bytes are in the result
        ItmClean.CleanRun Clean(ItmClean.CleanRequest r)
        {
            var run = FakeClean(r);
            foreach (var (_, path) in r.Masters) File.AppendAllText(r.Copy, Ledger.Sha256(path));
            return run;
        }
        using var sb = CleanedCopies(Clean, ("A.esp", "ONE [ITM]", []), ("B.esp", "ONE [ITM]", ["A.esp"]));
        foreach (var (plugin, masters) in new[] { ("A.esp", Array.Empty<string>()), ("B.esp", ["A.esp"]) })
            File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Config Mod", plugin), ItmCleanTests.PluginBytes("TWO [ITM]", masters));
        Refresh(sb);
        Assert.True(Rows(sb).All(r => r.State == "right"), "both in one go");
    });

    // ---- what a refresh leaves behind when it goes wrong --------------------------------------------------------------------------------

    [Test]
    public static void A_patch_that_does_not_come_back_is_not_called_undone() => Night(() =>
    {
        using var sb = new Sandbox();
        var ws = Workspace.Open(sb.Ws);
        var at = new PatchPlaces(ws.StateDir, ws.BackupsDir, Ledger.FileFor(ws.Root));
        var dir = Path.Combine(sb.Root, "mods", ItmClean.FolderName("Old.esp"));
        sb.Write($"mods/{Path.GetFileName(dir)}/Old.esp", "old");
        var (kept, away) = (Path.Combine(at.ItmKept, "kept"), Path.Combine(sb.Root, "away"));
        var row = new PatchRow { Id = "Old.esp", Kind = "itm", Plugin = "Old.esp", Action = "rebuild", OldSha = Ledger.Sha256(Path.Combine(dir, "Old.esp"))! };
        var job = new PatchJob(row, dir, (step, _) =>
        {
            Directory.CreateDirectory(at.ItmKept);
            Directory.Move(dir, kept);
            step.OldKept = kept;
            sb.Write($"mods/{Path.GetFileName(dir)}/Old.esp", "half of a new one");
            Directory.Move(kept, away);   // somebody has the backup
            throw new IOException("the disk is full");
        });
        var said = "";
        try { PatchRefresh.Apply([job], at, new HashSet<string>(), "user", DateTime.Now); }
        catch (InvalidOperationException e) { said = e.Message; }
        Assert.False(said == "" || said.Contains("as they were"), "it is not true that all is as it was: " + said);
        var s = PatchRefresh.Changes(ws.StateDir)[0];
        Assert.Contains($"concord patches undo {s.Id} --apply", said, "the way out");
        Assert.True(s.Outcome == null && PatchRefresh.HalfDone(s) != null, "Concord goes on saying so");
        Directory.Move(away, kept);
        PatchRefresh.Undo(s, at, new HashSet<string>(), "user", DateTime.Now);
        Assert.Equal("old", File.ReadAllText(Path.Combine(dir, "Old.esp")), "and the undo brings it back");
    });

    [Test]
    public static void An_undo_stopped_half_way_is_named_and_can_go_on() => Night(() =>
    {
        using var sb = List(Gear, Keywords);
        NpcMod(sb, bandit: "BanditTwo", guard: "GuardTwo");
        var before = Mods(sb);
        var id = Refresh(sb);
        var first = PatchRefresh.Changes(Path.Combine(sb.Ws, "state"))[0].Steps[0];
        using (File.Open(Path.Combine(first.ModDir, first.Plugin), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(1, Patches(sb, "undo", id, "--apply").Code, "a program holds the last one");
        Assert.Contains($"concord patches undo {id} --apply", string.Join(" ", HalfDone.Find(Workspace.Open(sb.Ws), null).Select(x => x.Next)), "named");
        Assert.Equal(1, Patches(sb, "refresh").Code, "no refresh on the mix");
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Equal(before, Mods(sb), "all back");
    });

    [Test]
    public static void What_the_player_put_into_the_folder_is_kept() => Night(() =>
    {
        using var sb = List(Gear);
        var folder = "mods/" + Path.GetFileNameWithoutExtension(Patch(sb, "Gear"));
        sb.Write(folder + "/meta.ini", "[General]\nnotes=mine\n");
        NpcMod(sb, bandit: "BanditTwo");
        var id = Refresh(sb);
        Assert.Contains("notes=mine", File.Exists(Path.Combine(sb.Root, folder, "meta.ini")) ? File.ReadAllText(Path.Combine(sb.Root, folder, "meta.ini")) : "", "MO2's notes and category");
        sb.Write(folder + "/Concord.seq", "mine");
        var before = Mods(sb);
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(1, code, text);
        Assert.Contains("Concord.seq", text, "by name");
        Assert.Equal(before, Mods(sb), "nothing moved");
        File.Delete(Path.Combine(sb.Root, folder, "Concord.seq"));
        sb.Write(folder + "/meta.ini", "[General]\nnotes=new\n");
        Assert.Equal(0, Patches(sb, "undo", id, "--apply").Code, "MO2 writes meta.ini itself: that is no change");
        Assert.Contains("notes=new", File.ReadAllText(Path.Combine(sb.Root, folder, "meta.ini")), "and what it holds now stays with the mod");
    });

    // ---- broken links -----------------------------------------------------------------------------------------------------------------------

    /// <summary>houseCARL as far as a link fix needs it: records by plugin and id, a patch written as a real plugin.</summary>
    private sealed class FakeHouse(Sandbox sb)
    {
        public readonly Dictionary<(string Plugin, string Id), Dictionary<string, string>> Has = [];
        /// <summary>Fails: it stops before it writes. Late: it writes and never answers.</summary>
        public bool Fails, Late;
        /// <summary>The record of a patch, from its name.</summary>
        public Func<string, byte[]> Body = name => Record("NPC_", 0x830, Sub("EDID", Z(name)));

        public Prog.LinkFixHouseCarl Tools() => new(ids => Reply(ids, id => Has.Keys.Where(k => k.Id == id && Loaded(k.Plugin)).Select(k => k.Plugin).LastOrDefault()), (_, _) => null, Write,
            _ => null, null, plugin => [.. Has.Where(k => k.Key.Plugin == plugin).SelectMany(k => k.Value.Values.Where(v => v.EndsWith(":Gone.esm", StringComparison.Ordinal))
                .Select(v => new HcFinding("errors", "dangling", plugin, k.Key.Id, null, "Npc", v, null, null, null)))],
            (ids, plugin) => Reply(ids, id => Has.ContainsKey((plugin, id)) ? plugin : null));

        private bool Loaded(string plugin) => Directory.GetFiles(Path.Combine(sb.Root, "mods"), plugin, SearchOption.AllDirectories).Length > 0;

        private JsonNode Reply(IEnumerable<string> ids, Func<string, string?> from) => new JsonObject
        {
            ["records"] = new JsonArray([.. ids.Select(id => (JsonNode)(from(id) is { } p
                ? new JsonObject
                {
                    ["formid"] = id, ["type"] = "Npc", ["editorid"] = "Bandit", ["winner"] = p,
                    ["fields"] = new JsonArray([.. Has[(p, id)].Select(f => (JsonNode)new JsonObject { ["path"] = f.Key, ["value"] = f.Value })]),
                }
                : new JsonObject { ["formid"] = id, ["error"] = "no such record" }))]),
        };

        private string Write(string patch, JsonArray ops)
        {
            if (Fails) throw new InvalidOperationException("houseCARL stopped");
            var plugin = patch + ".esp";
            foreach (var g in ops.GroupBy(o => o!["formid"]!.ToString()))
            {
                var from = Has.Keys.Last(k => k.Id == g.Key && k.Plugin != plugin);
                var now = new Dictionary<string, string>(Has[from]);
                foreach (var op in g)
                    if (op!["op"]!.ToString() == "Remove") now.Remove(op["field_path"]!.ToString()); else now[op["field_path"]!.ToString()] = op["value"]!.ToString();
                Has.Remove((plugin, g.Key));
                Has[(plugin, g.Key)] = now;
            }
            new EspBuilder().Master("Skyrim.esm").Top("NPC_", Body(string.Join(",", Has.Where(k => k.Key.Plugin == plugin).SelectMany(k => k.Value.Values))))
                .Save(Directory.CreateDirectory(Path.Combine(sb.Root, "mods", "houseCARL - " + patch)).FullName, plugin);
            return Late ? throw new TimeoutException("houseCARL did not answer") : "{}";
        }
    }

    private const string Linked = "000830:Skyrim.esm";

    /// <summary>A link fix for the bandit's outfit, written and on.</summary>
    private static (FakeHouse House, LinkFixSession Made) LinkFixed(Sandbox sb, Func<string, byte[]>? body = null)
    {
        var house = new FakeHouse(sb) { Has = { [("Skyrim.esm", Linked)] = new() { ["Name"] = "Bandit", ["DefaultOutfit"] = "00081F:Gone.esm" } } };
        if (body != null) house.Body = body;
        Prog.LinkFixTools = house.Tools;
        var plan = LinkFix.Plan(house.Tools().Rows!("Skyrim.esm"), null, null, new Dictionary<string, string>(), 10, house.Tools().Read, null, _ => null, DateTime.Now);
        var ws = Workspace.Open(sb.Ws);
        var made = LinkFix.Apply(plan, Path.Combine(sb.Root, "mods"), ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "linkfix"), new HashSet<string>(), house.Tools().Apply,
            _ => "houseCARL's check of the patch: 0 broken link(s) in it", "user", DateTime.Now);
        sb.Write("profiles/Test/modlist.txt", $"+{Path.GetFileName(made.ModDir)}\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*{made.Plugin}\n");
        return (house, made);
    }

    [Test]
    public static void A_link_fix_houseCARL_wrote_without_answering_goes_out_and_the_old_one_comes_back() => Night(() =>
    {
        using var sb = List();
        var (house, made) = LinkFixed(sb);
        house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
        var old = new Dictionary<string, string>(house.Has[(made.Plugin, Linked)]);
        var before = Mods(sb);
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        house.Late = true;
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(1, code, text);
        Assert.Contains("All patches are as they were", text, "said");
        Assert.Equal(before, Mods(sb), "and it is so");
        house.Late = false;
        house.Has[(made.Plugin, Linked)] = old;
        Refresh(sb);
        Assert.Equal("right", One(sb).State, "and it can be tried again");
    });

    [Test]
    public static void A_stop_right_after_a_link_fix_was_written_can_be_undone() => Night(() =>
    {
        using var sb = List();
        var (house, _) = LinkFixed(sb);
        house.Has[("Skyrim.esm", Linked)]["Name"] = "BanditTwo";
        var before = Mods(sb);
        var id = Refresh(sb);
        // the writer was done, the refresh had not noted it yet
        var file = PatchRefresh.FileOf(Path.Combine(sb.Ws, "state"), id);
        var s = Json.Read<PatchRefreshSession>(file)!;
        s.Pid = int.MaxValue;
        (s.Steps[0].Done, s.Steps[0].NewId, s.Steps[0].NewSha, s.Steps[0].NewModDir, s.Steps[0].OldKept) = (false, null, null, null, null);
        Json.Write(file, s);
        var (code, text) = Patches(sb, "undo", id, "--apply");
        Assert.Equal(0, code, text);
        Assert.Equal(before, Mods(sb), "the old one is back");
    });

    [Test]
    public static void A_link_fix_stays_while_a_patch_behind_it_holds_its_record() => Night(() =>
    {
        using var sb = List();
        var (house, made) = LinkFixed(sb, name => Npc(0x830, name, [0x800, 0x801], [0x700]));
        foreach (var step in new[] { Array.Empty<string>(), ["--apply"] })
            Assert.Equal(0, sb.Run(["xfix", "write", Gear, .. step]).Code, "a gear patch on top of it");
        var gear = Path.GetFileName(Patch(sb, "Gear"));
        sb.Write("profiles/Test/modlist.txt", $"+{Path.GetFileNameWithoutExtension(gear)}\n+{Path.GetFileName(made.ModDir)}\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*{made.Plugin}\n*{gear}\n");
        Assert.True(Rows(sb).All(r => r.State == "right"), "both right");
        house.Has[("Skyrim.esm", Linked)].Remove("DefaultOutfit");
        var row = Rows(sb).Single(r => r.Kind == "link");
        Assert.Equal("no longer needed none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("holds the same record", row.Blocked ?? "", "why it waits");
    });

    [Test]
    public static void A_link_fix_is_made_again_from_the_record_as_it_is_now() => Night(() =>
    {
        const string id = "000830:Skyrim.esm";
        using var sb = List();
        var house = new FakeHouse(sb) { Has = { [("Skyrim.esm", id)] = new() { ["Name"] = "Bandit", ["DefaultOutfit"] = "00081F:Gone.esm" } } };
        Prog.LinkFixTools = house.Tools;
        var findings = house.Tools().Rows!("Skyrim.esm");
        var plan = LinkFix.Plan(findings, null, null, new Dictionary<string, string>(), 10, house.Tools().Read, null, _ => null, DateTime.Now);
        var ws = Workspace.Open(sb.Ws);
        var made = LinkFix.Apply(plan, Path.Combine(sb.Root, "mods"), ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "linkfix"), new HashSet<string>(), house.Tools().Apply,
            _ => "houseCARL's check of the patch: 0 broken link(s) in it", "user", DateTime.Now);
        var folder = Path.GetFileName(made.ModDir);
        sb.Write("profiles/Test/modlist.txt", $"+{folder}\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*{made.Plugin}\n");
        Assert.Equal("link right", $"{One(sb).Kind} {One(sb).State}", One(sb).Why);

        house.Has[("Skyrim.esm", id)]["Name"] = "BanditTwo";
        var row = One(sb);
        Assert.Equal("source changed rebuild", $"{row.State} {row.Action}", row.Why);
        var before = Mods(sb);
        var old = new Dictionary<string, string>(house.Has[(made.Plugin, id)]);

        // houseCARL stops while it writes: the old patch is there again
        Assert.Equal(0, Patches(sb, "refresh").Code, "preview");
        house.Fails = true;
        var (code, text) = Patches(sb, "refresh", "--apply");
        Assert.Equal(1, code, text);
        Assert.Equal(before, Mods(sb), "as it was");
        house.Fails = false;

        var undo = Refresh(sb);
        Assert.True(Holds(Path.Combine(sb.Root, "mods", folder, made.Plugin), "BanditTwo"), "the new name, without the link");
        Assert.Equal("right", One(sb).State, One(sb).Why);
        Assert.Equal(0, Patches(sb, "undo", undo, "--apply").Code, "undo");
        Assert.Equal(before, Mods(sb), "the same bytes");
        house.Has[(made.Plugin, id)] = old;

        // the mod's update took the broken link out itself
        house.Has[("Skyrim.esm", id)].Remove("DefaultOutfit");
        row = One(sb);
        Assert.Equal("no longer needed remove", $"{row.State} {row.Action}", row.Why);
        Refresh(sb);
        Assert.False(Directory.Exists(made.ModDir), "out");
    });

    [Test]
    public static void Without_houseCARL_a_link_fix_is_not_judged() => Night(() =>
    {
        const string id = "000830:Skyrim.esm";
        using var sb = List();
        var house = new FakeHouse(sb) { Has = { [("Skyrim.esm", id)] = new() { ["DefaultOutfit"] = "00081F:Gone.esm" } } };
        var plan = LinkFix.Plan(house.Tools().Rows!("Skyrim.esm"), null, null, new Dictionary<string, string>(), 10, house.Tools().Read, null, _ => null, DateTime.Now);
        var ws = Workspace.Open(sb.Ws);
        var made = LinkFix.Apply(plan, Path.Combine(sb.Root, "mods"), ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "linkfix"), new HashSet<string>(), house.Tools().Apply,
            _ => "houseCARL's check of the patch: 0 broken link(s) in it", "user", DateTime.Now);
        sb.Write("profiles/Test/modlist.txt", $"+{Path.GetFileName(made.ModDir)}\n+Npc Mod\n+Config Mod\n+Dll Mod\n");
        sb.Write("profiles/Test/plugins.txt", $"*Skyrim.esm\n*{made.Plugin}\n");
        Prog.LinkFixTools = () => throw new InvalidOperationException("houseCARL is not installed");
        var row = One(sb);
        Assert.Equal("not checked none", $"{row.State} {row.Action}", row.Why);
        Assert.Contains("houseCARL is not installed", row.Why, "says why");
    });

    [Test]
    public static void Concords_other_mod_folders_are_named_as_not_checked() => Night(() =>
    {
        using var sb = List(Gear);
        sb.Write("mods/Concord - FaceGen Fixes/readme.txt", "x");
        Assert.Contains("Not checked here: Concord - FaceGen Fixes", Patches(sb, "status").Text, "seen, and said");
    });
}
