using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The write side, ROADMAP 2.4 + 2.5 (lane concordwrite2_1221): Fix it names a cleaned save copy when ReSaver++
/// found something to clean; broken links become one override patch (entries removed, fields cleared or pointed at a
/// record the user names, condition rows left to the user), made from every finding of houseCARL's own check file,
/// dry-run per record, written into a new mod folder only with MO2 and the game closed, in the ledger, and undone by
/// moving the folder into the backups. Missing masters become a step (the plugin off, undoable), never a patch.</summary>
public static class LinkFixTests
{
    private static readonly HashSet<string> None = [];

    private static void Throws(Action a, string what)
    {
        try { a(); }
        catch (InvalidOperationException) { return; }
        throw new AssertException(what + ": no refusal");
    }

    private static HcFinding Dangling(string plugin, string formId, string target, string type = "Npc", string? editorId = null) =>
        new("errors", "dangling", plugin, formId, editorId, type, target, null, null, null);

    private static JsonArray Fields(params (string Path, string? Value)[] f) =>
        new(f.Select(x => (JsonNode)(x.Value != null ? new JsonObject { ["path"] = x.Path, ["value"] = x.Value } : new JsonObject { ["path"] = x.Path, ["note"] = "[list]" })).ToArray());

    [Test]
    public static void Each_kind_of_link_gets_its_own_edit()
    {
        const string t = "000883:Gone.esm";
        var item = LinkFix.OpFor("ActorEffect[5]", t, null, out _)!;
        Assert.Equal(("Remove", "ActorEffect", "5"), (item.Verb, item.FieldPath, item.Key), "a list of links: the entry removed by its index");
        var entry = LinkFix.OpFor("Entries[3].Data.Reference", t, null, out _)!;
        Assert.Equal(("Remove", "Entries", "3"), (entry.Verb, entry.FieldPath, entry.Key), "a list of entries: the whole entry removed");
        var nested = LinkFix.OpFor("VirtualMachineAdapter.Scripts[0].Properties[2].Object", t, null, out _)!;
        Assert.Equal(("VirtualMachineAdapter.Scripts[0].Properties", "2"), (nested.FieldPath, nested.Key), "the innermost list: the script property, not the script");
        var scalar = LinkFix.OpFor("DefaultOutfit", t, null, out _)!;
        Assert.Equal(("Remove", "DefaultOutfit", (string?)null), (scalar.Verb, scalar.FieldPath, scalar.Key), "a single link: cleared");
        Assert.Null(LinkFix.OpFor("Conditions[0].Data.Reference", t, null, out var why), "a condition is left to the user");
        Assert.Contains("change when this applies", why!, "and says why");
        var re = LinkFix.OpFor("Conditions[0].Data.Reference", t, "000014:Skyrim.esm", out _)!;
        Assert.Equal(("Set", "Conditions[0].Data.Reference", "000014:Skyrim.esm"), (re.Verb, re.FieldPath, re.Value), "a condition can be pointed elsewhere");
        var reItem = LinkFix.OpFor("Keywords[1]", t, "000014:Skyrim.esm", out _)!;
        Assert.Equal(("SetAtIndex", "Keywords", "1"), (reItem.Verb, reItem.FieldPath, reItem.Key), "a list entry pointed elsewhere keeps its place");
        Assert.Contains("which no plugin defines", item.Words, "plain words");
    }

    [Test]
    public static void Removals_run_from_the_last_entry_and_never_twice()
    {
        const string t = "000883:Gone.esm";
        var (ops, left, cut) = LinkFix.OpsFor(Fields(("FormKey", t), ("Items", null), ("Items[1].Item.Item", t), ("Items[4].Item.Item", t), ("Items[4].Item.Owner", t),
            ("Race", "000019:Skyrim.esm"), ("DefaultOutfit", t), ("Conditions[2].Data.Reference", t), ("…", null)), [t], new Dictionary<string, string>());
        Assert.Equal(3, ops.Count, "Items[4] once, Items[1], DefaultOutfit; FormKey and the valid Race untouched: " + string.Join(" | ", ops.Select(o => o.Words)));
        Assert.Equal("DefaultOutfit", ops[0].FieldPath, "fields first");
        Assert.Equal("4", ops[1].Key, "then the list's last entry first");
        Assert.Equal("1", ops[2].Key, "so each index still names the entry the read named");
        Assert.Equal(1, left.Count, "the condition left");
        Assert.True(cut, "a cut read is noticed");
        var ops2 = LinkFix.OpsFor(Fields(("Items[1].Item.Item", t), ("Items[1].Count", "x")), [t], new Dictionary<string, string>()).Ops;
        Assert.Equal(1, ops2.Count, "one entry, one removal");
        // a repoint inside an entry that is removed anyway would land on the entry after it: dropped
        var mixed = LinkFix.OpsFor(Fields(("Items[1].Item.Item", "000001:A.esm"), ("Items[1].Item.Owner", t)), ["000001:A.esm", t],
            new Dictionary<string, string> { [t] = "000014:Skyrim.esm" }).Ops;
        Assert.Equal(1, mixed.Count, "the removal only: " + string.Join(" | ", mixed.Select(o => o.Words)));
        Throws(() => LinkFix.ParseRepoint("000883:Gone.esm=nothing"), "a repoint names two FormIDs");
        Assert.Equal("000014:Skyrim.esm", LinkFix.ParseRepoint(" 000883:Gone.esm = 000014:Skyrim.esm ;")["000883:GONE.ESM"], "trimmed, any case");
    }

    private static JsonNode Records(IEnumerable<string> ids, Dictionary<string, (string Winner, JsonArray Fields)> world) =>
        new JsonObject
        {
            ["records"] = new JsonArray(ids.Select(id => (JsonNode)(world.TryGetValue(id, out var w)
                ? new JsonObject { ["formid"] = id, ["type"] = "Npc", ["editorid"] = "E" + id[..6], ["winner"] = w.Winner, ["fields"] = w.Fields.DeepClone() }
                : new JsonObject { ["formid"] = id, ["error"] = "no such record" })).ToArray()),
        };

    private static Dictionary<string, (string, JsonArray)> World() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["000801:A.esp"] = ("A.esp", Fields(("DefaultOutfit", "00081F:Gone.esm"), ("ActorEffect[0]", "000883:Gone.esm"), ("ActorEffect[1]", "000883:Gone.esm"))),
        ["000802:A.esp"] = ("Later.esp", Fields(("DefaultOutfit", "000001:Later.esp"))),
        ["000803:A.esp"] = ("A.esp", Fields(("Conditions[0].Data.Reference", "000900:Gone.esm"))),
        ["000804:B.esp"] = ("B.esp", Fields(("Class", "000900:Gone.esm"))),
    };

    private static List<HcFinding> Findings() =>
    [
        Dangling("A.esp", "000801:A.esp", "00081F:Gone.esm"), Dangling("A.esp", "000801:A.esp", "000883:Gone.esm"),
        Dangling("A.esp", "000802:A.esp", "00081F:Gone.esm"), Dangling("A.esp", "000803:A.esp", "000900:Gone.esm"),
        Dangling("B.esp", "000804:B.esp", "000900:Gone.esm"), Dangling("A.esp", "000805:A.esp", "000901:Gone.esm"),
        new("errors", "missing_master", "C.esp", null, null, null, "Gone.esm", null, null, null),
    ];

    [Test]
    public static void The_plan_reads_the_winner_dry_runs_and_says_why_a_record_is_left_out()
    {
        var world = World();
        var reads = 0;
        var plan = LinkFix.Plan(Findings(), "2026-12-21T09:00:00", null, new Dictionary<string, string>(), 100,
            ids => { reads++; return Records(ids, world); },
            ops => ops.Any(o => o!["formid"]!.GetValue<string>() == "000804:B.esp") ? "Class is required; it cannot be cleared" : null,
            p => p == "A.esp" ? "Mod A" : null, new DateTime(2026, 12, 21, 22, 0, 0));
        Assert.Equal(1, reads, "five records read in one call (batches of 25)");
        Assert.Equal(5, plan.Records.Count, "one per record, not per link");
        var r1 = plan.Records.Single(r => r.FormId == "000801:A.esp");
        Assert.Null(r1.Skip, "fixable");
        Assert.Equal(3, r1.Ops.Count, "outfit cleared, both effects removed");
        Assert.Equal("Mod A", r1.Mod, "its mod folder");
        Assert.Contains("Later.esp", plan.Records.Single(r => r.FormId == "000802:A.esp").Skip!, "the version the game uses has no such link");
        Assert.Contains("conditions", plan.Records.Single(r => r.FormId == "000803:A.esp").Skip!, "only a condition");
        Assert.Contains("houseCARL refuses", plan.Records.Single(r => r.FormId == "000804:B.esp").Skip!, "the dry run's refusal");
        Assert.Contains("could not read", plan.Records.Single(r => r.FormId == "000805:A.esp").Skip!, "a record houseCARL cannot read");
        Assert.Equal(1, plan.Fixed, "one record goes into the patch");
        Assert.Equal(3, LinkFix.AllOps(plan).Count, "its three edits");
        Assert.Equal("C.esp", plan.MissingMasters.Single().Plugin, "a missing master is a step");
        Assert.Contains("--plugin \"C.esp\" --off", plan.MissingMasters[0].Off, "the undoable plugin off");
        var orphan = LinkFix.Plan([.. Findings(), Dangling("C.esp", "000806:C.esp", "000800:Gone.esm")], null, ["C.esp"], new Dictionary<string, string>(), 100,
            ids => { Assert.True(false, "a plugin without its master is not read"); return null; }, null, _ => null, DateTime.Now);
        Assert.Contains("does not load it", orphan.Records.Single().Skip!, "its links wait for the master");
        var md = LinkFix.Render(plan, null);
        Assert.Contains("Preview: nothing has changed yet", md, "a preview");
        Assert.Contains("Not in the patch:", md, "reasons shown");
        var only = LinkFix.Plan(Findings(), null, ["B.esp"], new Dictionary<string, string>(), 100, ids => Records(ids, world), null, _ => null, DateTime.Now);
        Assert.Equal(1, only.Records.Count, "named plugins only");
        var capped = LinkFix.Plan(Findings(), null, null, new Dictionary<string, string>(), 2, ids => Records(ids, world), null, _ => null, DateTime.Now);
        Assert.Equal(2, capped.Records.Count, "max records");
        Assert.Contains("run it again", capped.Notes[0], "and says the rest waits");
        var re = LinkFix.Plan(Findings(), null, ["A.esp"], new Dictionary<string, string> { ["000900:Gone.esm"] = "000014:Skyrim.esm" }, 100, ids => Records(ids, world), null, _ => null, DateTime.Now);
        Assert.Null(re.Records.Single(r => r.FormId == "000803:A.esp").Skip, "a repointed condition goes in");
    }

    /// <summary>The last button test of 0.2.1 (23 Dec 2026, the owner's list): a quest alias that points at the player (id
    /// 00000014, in no plugin file: the exe makes it) was called a broken link and its alias removed. houseCARL names that
    /// id after the plugin's first master, or after the plugin itself when it has none. Its own forms stay, the really
    /// broken links are still found, and a record that holds such a form stays out of a patch.</summary>
    [Test]
    public static void The_games_own_forms_are_never_broken_whatever_the_plugins_masters_are()
    {
        using var sb = new Sandbox();
        Json.Write(sb.State("plugins.json"), new List<Concord.Core.Deps.PluginSummary>
        {
            new("Bars.esp", "Bars", true, false, false, false, 1, []), new("Heels.esp", "Heels", true, false, false, false, 1, ["Framework.esm", "Skyrim.esm"]),
        });
        List<HcFinding> found =
        [
            Dangling("Bars.esp", "000D62:Bars.esp", "000014:Bars.esp", "Quest"), Dangling("Heels.esp", "000801:Heels.esp", "000007:Framework.esm", "MagicEffect"),
            Dangling("Bars.esp", "000802:Bars.esp", "000014:Bars.esp"), Dangling("Bars.esp", "000802:Bars.esp", "000883:Gone.esm"),
            Dangling("Heels.esp", "000803:Heels.esp", "000883:Gone.esm"),
        ];
        Json.Write(sb.State("hccheck.json"), new HcCheckReport("2026-12-23T09:00:00", "h", false, 2, 5, 5,
            [new HcPluginRow("Bars.esp", null, new() { ["dangling"] = 3 }, 0, 0, [], []), new HcPluginRow("Heels.esp", null, new() { ["dangling"] = 2 }, 0, 0, [], [])], [], []));
        var hc = Path.Combine(sb.Ws, "cache", "housecarl");
        Directory.CreateDirectory(hc);
        File.WriteAllLines(Path.Combine(hc, "hc_check_errors.jsonl"), found.Select(f => new JsonObject
        {
            ["family"] = f.Family, ["class"] = f.Class, ["plugin"] = f.Plugin, ["formid"] = f.FormId, ["record_type"] = f.Type, ["target"] = f.Target,
        }.ToJsonString()).Prepend("{\"housecarl_artifact\":1}"));
        var world = new Dictionary<string, (string, JsonArray)>(StringComparer.OrdinalIgnoreCase)
        {
            ["000D62:Bars.esp"] = ("Bars.esp", Fields(("Aliases[0].ForcedReference", "000014:Bars.esp"))),
            ["000801:Heels.esp"] = ("Heels.esp", Fields(("Archetype.Association", "000007:Framework.esm"))),
            ["000802:Bars.esp"] = ("Bars.esp", Fields(("CombatOverridePackageList", "000014:Bars.esp"), ("ActorEffect[0]", "000883:Gone.esm"))),
            ["000803:Heels.esp"] = ("Heels.esp", Fields(("ActorEffect[0]", "000883:Gone.esm"))),
        };
        var keep = Concord.Cli.Program.LinkFixTools;
        try
        {
            Concord.Cli.Program.LinkFixTools = () => new Concord.Cli.Program.LinkFixHouseCarl(ids => Records(ids, world), (_, _) => null, (_, _) => "{}", _ => null, null);
            var (code, text) = sb.Run("fixit", "links");
            Assert.Equal(0, code, "preview: " + text);
        }
        finally { Concord.Cli.Program.LinkFixTools = keep; }
        var plan = Json.Read<LinkFixPlan>(sb.State("linkfix.json"))!;
        Assert.Equal("000802:Bars.esp 000803:Heels.esp", string.Join(" ", plan.Records.Select(r => r.FormId).Order()), "only the records with a link into Gone.esm");
        Assert.Contains("the game's own forms", plan.Records.Single(r => r.FormId == "000802:Bars.esp").Skip ?? "", "a copy of it would lose the link to the player");
        Assert.Equal("Remove ActorEffect[0]", string.Join("; ", plan.Records.Where(r => r.Skip == null).SelectMany(r => r.Ops).Select(o => $"{o.Verb} {o.FieldPath}[{o.Key}]")), "the broken link itself is still taken out");
    }

    /// <summary>A repair that is not certain leaves the link alone and says so: what is taken out must be nothing but the
    /// broken link.</summary>
    [Test]
    public static void A_link_whose_removal_is_not_sure_to_be_right_is_left_and_named()
    {
        const string t = "000883:Gone.esm";
        (string Type, string Path, string Target)[] cases =
        [
            ("Quest", "Aliases[2].ForcedReference", t), ("Quest", "Aliases[2].UniqueActor", t), ("Quest", "Stages[1].LogEntries[0].Conditions[0].Data.Reference", t),
            ("ConstructibleObject", "Items[1].Item.Item", t), ("ConstructibleObject", "WorkbenchKeyword", t), ("FormList", "Items[4]", t),
            ("NavigationMeshInfoMap", "MapInfos[3].NavigationMesh", t), ("Cell", "Regions[0]", t), ("Location", "LocationCellMarkerReference[0].Location", t), ("Region", "Sounds.Sounds[1].Sound", t),
            ("DialogResponses", "PreviousDialog", t), ("Npc", "Race", t), ("PlacedObject", "Base", t), ("LeveledItem", "Entries[0].Data.Owner", t),
            ("Armor", "BodyTemplate.Slot", "0004C1:Gone.esm"),
        ];
        foreach (var (type, path, target) in cases)
        {
            var plan = LinkFix.Plan([Dangling("A.esp", "000801:A.esp", target, type)], null, null, new Dictionary<string, string>(), 100,
                ids => Records(ids, new() { ["000801:A.esp"] = ("A.esp", Fields((path, target))) }), null, _ => null, DateTime.Now);
            var r = plan.Records.Single();
            Assert.Equal(0, r.Ops.Count, $"{type} {path}: not taken out ({string.Join("; ", r.Ops.Select(o => o.Words))})");
            Assert.True(r.Skip != null, $"{type} {path}: not in the patch");
            Assert.Contains(target, r.Left.Single(), $"{type} {path}: named");
        }
    }

    [Test]
    public static void The_read_back_counts_what_the_plan_meant_to_take_out()
    {
        const string t = "000883:Gone.esm";
        var plan = new LinkFixPlan { Taken = "t", Records = [new LinkFixRecord { FormId = "000801:A.esp", Plugin = "A.esp", Targets = [t], Left = [LinkFix.Uncertain("Aliases[2].UniqueActor", t, "Quest")!] }] };
        var left = Dangling("Fix.esp", "000801:A.esp", t);
        var engine = Dangling("Fix.esp", "000801:A.esp", "000014:Skyrim.esm");
        Assert.True(LinkFix.ReadBackClean(LinkFix.ReadBackLine([left, engine], plan, null)), "a link left on purpose and the player: clean");
        Assert.Contains("beside 1", LinkFix.ReadBackLine([left, engine], plan, null), "and says so");
        Assert.False(LinkFix.ReadBackClean(LinkFix.ReadBackLine([left, Dangling("Fix.esp", "000801:A.esp", "000884:Gone.esm")], plan, null)), "another broken link: not clean");
        Assert.False(LinkFix.ReadBackClean(LinkFix.ReadBackLine([Dangling("Fix.esp", "000802:A.esp", t)], plan, null)), "the same link in another record: not clean");
    }

    [Test]
    public static void Findings_come_from_houseCARLs_whole_file_without_engine_forms()
    {
        var dir = Directory.CreateTempSubdirectory("concord-linkfix-").FullName;
        var hc = Path.Combine(dir, "housecarl");
        Directory.CreateDirectory(hc);
        static string Row(string cls, string plugin, string? formid, string? target) =>
            new JsonObject { ["family"] = "errors", ["class"] = cls, ["plugin"] = plugin, ["formid"] = formid, ["record_type"] = "Npc", ["target"] = target }.ToJsonString();
        File.WriteAllLines(Path.Combine(hc, "hc_check_errors.jsonl"),
        [
            new JsonObject { ["housecarl_artifact"] = 1, ["total"] = 4 }.ToJsonString(),
            Row("dangling", "A.esp", "000801:A.esp", "00081F:Gone.esm"), Row("dangling", "A.esp", "000801:A.esp", "00081F:Gone.esm"),
            Row("dangling", "A.esp", "000802:A.esp", "000028:Skyrim.esm"), Row("dangling", "Old.esp", "000803:Old.esp", "00081F:Gone.esm"),
            Row("missing_masters", "A.esp", null, "Gone.esm"),
        ]);
        var report = new HcCheckReport("t", "h", false, 1, 4, 4, [new HcPluginRow("A.esp", "Mod A", new() { ["dangling"] = 1 }, 0, 0, [], [])], [], []);
        var f = LinkFix.Findings(hc, report, []);
        Assert.Equal(2, f.Count, "the duplicate once, the engine's own texture set and a plugin no longer checked left out: " + string.Join(", ", f.Select(x => x.Class + " " + x.FormId)));
        var notes = new List<string>();
        var fallback = LinkFix.Findings(Path.Combine(dir, "none"), report with { Rows = [new HcPluginRow("A.esp", null, new() { ["dangling"] = 30 }, 0, 0, [], [Dangling("A.esp", "000801:A.esp", "00081F:Gone.esm")])] }, notes);
        Assert.Equal(1, fallback.Count, "the summary's findings when houseCARL's file is gone");
        Assert.Contains("1 of 30", notes.Single(), "and says how many it does not hold");
        notes.Clear();
        LinkFix.Findings(hc, report with { Rows = [.. report.Rows, new HcPluginRow("Odd.esp", "Odd", new() { [HcCheck.UnreadPlugin] = 1 }, 0, 0, [], [])], Notes = ["houseCARL did not check this for a part of the list. facegen: x"] }, notes);
        Assert.Contains("Odd.esp", notes.Single(), "a plugin houseCARL could not read: 'no broken link' does not speak of it");
        notes.Clear();
        LinkFix.Findings(hc, report with { Notes = ["houseCARL did not check this for a part of the list. errors: x"] }, notes);
        Assert.Contains("errors: x", notes.Single(), "nor for a list whose links houseCARL did not check");
    }

    [Test]
    public static void Apply_writes_one_new_folder_and_undo_moves_it_out()
    {
        var root = Directory.CreateTempSubdirectory("concord-linkfix-apply-").FullName;
        var mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Mod A"));
        var state = Path.Combine(root, "ws", "state");
        var ledger = Path.Combine(root, "ws", "ledger", "changes.jsonl");
        var world = World();
        var plan = LinkFix.Plan(Findings(), null, ["A.esp"], new Dictionary<string, string>(), 100, ids => Records(ids, world), null, _ => null, DateTime.Now);
        var kept = Path.Combine(root, "ws", "backups", "linkfix");
        JsonArray? sent = null;
        string Write(string name, JsonArray ops)
        {
            sent = ops;
            Directory.CreateDirectory(Path.Combine(mods, "houseCARL - " + name));
            File.WriteAllText(Path.Combine(mods, "houseCARL - " + name, name + ".esp"), "TES4 stand-in");
            return "{\"written\": true}";
        }
        string Clean(string p) => $"houseCARL's check of the patch: 0 broken link(s) in it ({p})";
        try { LinkFix.Apply(plan, mods, state, ledger, kept, new HashSet<string> { "ModOrganizer" }, Write, Clean, "user", DateTime.Now); Assert.True(false, "refused beside MO2"); }
        catch (InvalidOperationException e) { Assert.Contains("Close MO2", e.Message, "says why"); }
        Assert.Null(sent, "nothing asked of houseCARL beside MO2");
        var now = new DateTime(2026, 12, 21, 22, 30, 0);
        var s = LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, Clean, "user", now);
        Assert.Equal(3, sent!.Count, "every edit in one call");
        Assert.Equal("Concord Link Fix.esp", s.Plugin, "the plugin found in the new folder");
        Assert.Contains("0 broken link", s.ReadBack!, "read back");
        Assert.True(s.Verified, "the read-back vouches for it");
        var entries = Ledger.Read(ledger);
        Assert.Equal("patch", entries.Single().Kind, "a ledger entry of kind patch");
        Assert.Contains("'houseCARL - Concord Link Fix': 3 edit(s) in 1 record(s), broken links", entries[0].What, "the folder named, nothing cut");
        Assert.True(LinkFix.Undoable(s).Ok, "undoable");
        var md = LinkFix.Render(plan, s);
        Assert.Contains("NOT on in MO2 yet", md, "says the user turns it on");
        try { LinkFix.Undo(state, kept, ledger, s.Id, new HashSet<string> { "SkyrimSE" }, "user", now); Assert.True(false, "refused beside the game"); }
        catch (InvalidOperationException e) { Assert.Contains("SkyrimSE", e.Message, "names it"); }
        var u = LinkFix.Undo(state, kept, ledger, s.Id, None, "user", now);
        Assert.False(Directory.Exists(s.ModDir), "out of MO2's mods");
        Assert.True(File.Exists(Path.Combine(u.Kept!, "Concord Link Fix.esp")), "kept, not deleted");
        Assert.Equal("revert", Ledger.Read(ledger)[^1].Kind, "the undo is in the ledger");
        Assert.False(LinkFix.Undoable(LinkFix.Changes(state).Single()).Ok, "undone once only");
        // a patch edited after it was written is not thrown away by an undo
        var s2 = LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, Clean, "user", now.AddMinutes(1));
        Assert.Equal("Concord Link Fix.esp", s2.Plugin, "the first one is out of mods: the name is free again");
        File.AppendAllText(Path.Combine(s2.ModDir, s2.Plugin), "edited");
        Assert.Contains("changed since", LinkFix.Undoable(s2).Why, "refused after an edit");
        var empty = LinkFix.Plan([], null, null, new Dictionary<string, string>(), 100, _ => null, null, _ => null, DateTime.Now);
        Throws(() => LinkFix.Apply(empty, mods, state, ledger, kept, None, Write, Clean, "user", now), "nothing to write");
    }

    [Test]
    public static void A_stop_at_any_point_leaves_nothing_undo_does_not_know()
    {
        using var sb = new Sandbox();
        var (mods, state) = (Path.Combine(sb.Root, "mods"), Path.Combine(sb.Ws, "state"));
        var (ledger, kept) = (Ledger.FileFor(sb.Ws), Path.Combine(sb.Ws, "backups", "linkfix"));
        var plan = LinkFix.Plan(Findings(), null, ["A.esp"], new Dictionary<string, string>(), 100, ids => Records(ids, World()), null, _ => null, DateTime.Now);
        string Write(string name, JsonArray ops)
        {
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(mods, "houseCARL - " + name, name + ".esp"), "TES4 stand-in");
            return "{\"written\": true}";
        }
        LinkFixSession Apply() => LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, x => $"houseCARL's check of the patch: 0 broken link(s) in it ({x})", "user", DateTime.Now);
        List<string> Patches() => [.. Directory.GetDirectories(mods, "houseCARL - *").Select(d => Path.GetFileName(d)!)];
        var said = 0;
        var points = Stops.Each(sb.Root, () => Apply(), i =>
        {
            var s = LinkFix.Changes(state).SingleOrDefault();
            if (Patches().Count == 0)
            {
                Assert.True(s == null || !LinkFix.Undoable(s).Ok, $"stop {i}: nothing written, nothing to undo");
                var good = Apply();
                Assert.True(LinkFix.Changes(state).All(x => LinkFix.HalfDone(x) == null), $"stop {i}: made again, the good patch is not taken for a half one");
                Assert.Equal(good.Id, LinkFix.Changes(state).Single(x => LinkFix.Undoable(x).Ok).Id, $"stop {i}: only the good one can be undone");
                return;
            }
            Assert.True(s != null, $"stop {i}: the patch folder is on record");
            if (LinkFix.HalfDone(s!) != null) said++;
            LinkFix.Undo(state, kept, ledger, s!.Id, None, "user", DateTime.Now);
            Assert.Equal(0, Patches().Count, $"stop {i}: undo took it out");
            Assert.True(LinkFix.HalfDone(LinkFix.Changes(state).Single()) == null, $"stop {i}: nothing half done after it");
            Apply();
            Assert.Equal("houseCARL - Concord Link Fix", Patches().Single(), $"stop {i}: and the next one goes in");
        });
        Assert.True(points >= 3 && said >= 1, $"{points} points, {said} of them said as half done");
        // houseCARL that wrote nothing leaves no record
        foreach (var d in Directory.GetDirectories(mods, "houseCARL - *")) Directory.Delete(d, true);
        var n = LinkFix.Changes(state).Count;
        Throws(() => LinkFix.Apply(plan, mods, state, ledger, kept, None, (_, _) => "{}", _ => "", "user", DateTime.Now), "no folder");
        Assert.Equal(n, LinkFix.Changes(state).Count, "no record of a patch that never was");
    }

    [Test]
    public static void A_stop_in_the_undo_and_a_patch_never_written_leave_no_false_alarm()
    {
        using var sb = new Sandbox();
        var (mods, state) = (Path.Combine(sb.Root, "mods"), Path.Combine(sb.Ws, "state"));
        var (ledger, kept) = (Ledger.FileFor(sb.Ws), Path.Combine(sb.Ws, "backups", "linkfix"));
        var plan = LinkFix.Plan(Findings(), null, ["A.esp"], new Dictionary<string, string>(), 100, ids => Records(ids, World()), null, _ => null, DateTime.Now);
        string Write(string name, JsonArray ops)
        {
            Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(mods, "houseCARL - " + name, name + ".esp"), "TES4 stand-in");
            return "{\"written\": true}";
        }
        LinkFixSession Apply() => LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, x => $"houseCARL's check of the patch: 0 broken link(s) in it ({x})", "user", DateTime.Now);
        // stopped before houseCARL had written: the next fix takes the name, and the first one's record must not speak for it
        var never = 0;
        Stops.Each(sb.Root, () => Apply(), i =>
        {
            if (Directory.GetDirectories(mods, "houseCARL - *").Length > 0) return;
            never++;
            Apply();
            Assert.Equal(0, LinkFix.Changes(state).Count(x => LinkFix.HalfDone(x) != null), $"stop {i}: the good patch is not called unchecked");
        });
        Assert.True(never >= 1, "stopped before houseCARL had written");
        foreach (var d in Directory.GetDirectories(mods, "houseCARL - *")) Directory.Delete(d, true);
        foreach (var x in LinkFix.Changes(state)) File.Delete(LinkFix.FileOf(state, x.Id));
        var s = Apply();
        var between = 0;
        Stops.Each(sb.Root, () => LinkFix.Undo(state, kept, ledger, s.Id, None, "user", DateTime.Now), i =>
        {
            var now = LinkFix.Changes(state).Single();
            if (now.Outcome == null && !Directory.Exists(s.ModDir)) { between++; Assert.True(LinkFix.HalfDone(now) != null, $"stop {i}: said"); }
            if (now.Outcome == null) LinkFix.Undo(state, kept, ledger, s.Id, None, "user", DateTime.Now);
            now = LinkFix.Changes(state).Single();
            Assert.True(now.Outcome != null && LinkFix.HalfDone(now) == null, $"stop {i}: undone");
            Assert.True(File.Exists(Path.Combine(now.Kept ?? "", now.Plugin)), $"stop {i}: and Concord knows where it is kept");
        });
        Assert.True(between >= 1, "stopped between the move and the record");
    }

    [Test]
    public static void A_second_patch_beside_an_earlier_one_gets_its_own_folder_and_name()
    {
        var root = Directory.CreateTempSubdirectory("concord-linkfix-second-").FullName;
        var mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Mod A"));
        var (state, ledger, kept) = (Path.Combine(root, "ws", "state"), Path.Combine(root, "ws", "ledger", "changes.jsonl"), Path.Combine(root, "ws", "backups", "linkfix"));
        var world = World();
        var plan = LinkFix.Plan(Findings(), null, ["A.esp"], new Dictionary<string, string>(), 100, ids => Records(ids, world), null, _ => null, DateTime.Now);
        var names = new List<string>();
        // houseCARL as it is: a patch name it already has a folder for is written into that folder
        string Write(string name, JsonArray ops)
        {
            names.Add(name);
            Directory.CreateDirectory(Path.Combine(mods, "houseCARL - " + name));
            File.WriteAllText(Path.Combine(mods, "houseCARL - " + name, name + ".esp"), "TES4 stand-in " + names.Count);
            return "{}";
        }
        string Clean(string p) => "houseCARL's check of the patch: 0 broken link(s) in it";
        Assert.Equal("Concord Link Fix", LinkFix.PatchNameFor(mods), "the plain name while no link fix is in mods");
        var first = LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, Clean, "user", new DateTime(2026, 12, 22, 10, 0, 0));
        Assert.Equal("Concord Link Fix 2", LinkFix.PatchNameFor(mods), "the next name while the first is still in mods");
        var second = LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, Clean, "user", new DateTime(2026, 12, 22, 10, 5, 0));
        Assert.Equal("Concord Link Fix|Concord Link Fix 2", string.Join("|", names), "houseCARL asked for a new patch the second time");
        Assert.Equal("houseCARL - Concord Link Fix 2", Path.GetFileName(second.ModDir), "its own folder");
        Assert.Equal("Concord Link Fix 2.esp", second.Plugin, "and its own plugin name (two plugins of one name would hide each other)");
        Assert.Equal("TES4 stand-in 1", File.ReadAllText(Path.Combine(first.ModDir, first.Plugin)), "the first patch untouched");
        Assert.True(LinkFix.Undoable(first).Ok && LinkFix.Undoable(second).Ok, "both undoable on their own");
        // a mod folder of another name that holds a plugin of the next name takes that name too
        Directory.CreateDirectory(Path.Combine(mods, "Hand Copy"));
        File.WriteAllText(Path.Combine(mods, "Hand Copy", "Concord Link Fix 3.esp"), "x");
        Assert.Equal("Concord Link Fix 4", LinkFix.PatchNameFor(mods), "a plugin of that name anywhere in mods");
        LinkFix.Undo(state, kept, ledger, first.Id, None, "user", new DateTime(2026, 12, 22, 10, 6, 0));
        Assert.Equal("Concord Link Fix", LinkFix.PatchNameFor(mods), "the first name is free once its patch is undone");
    }

    [Test]
    public static void A_patch_its_read_back_does_not_vouch_for_is_moved_out_and_refused()
    {
        var root = Directory.CreateTempSubdirectory("concord-linkfix-readback-").FullName;
        var mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Mod A"));
        var (state, ledger, kept) = (Path.Combine(root, "ws", "state"), Path.Combine(root, "ws", "ledger", "changes.jsonl"), Path.Combine(root, "ws", "backups", "linkfix"));
        var world = World();
        var plan = LinkFix.Plan(Findings(), null, ["A.esp"], new Dictionary<string, string>(), 100, ids => Records(ids, world), null, _ => null, DateTime.Now);
        string Write(string name, JsonArray ops)
        {
            Directory.CreateDirectory(Path.Combine(mods, "houseCARL - " + name));
            File.WriteAllText(Path.Combine(mods, "houseCARL - " + name, name + ".esp"), "TES4 stand-in");
            return "{}";
        }
        Assert.True(LinkFix.ReadBackClean(LinkFix.ReadBackLine("{\"dangling\": 0}")), "0 broken links: clean");
        Assert.False(LinkFix.ReadBackClean(LinkFix.ReadBackLine("{\"dangling\": 10}")), "10 is not 0");
        Assert.False(LinkFix.ReadBackClean(LinkFix.ReadBackLine("houseCARL error: no such plugin")), "no count: not clean");
        Assert.False(LinkFix.ReadBackClean(null), "no answer: not clean");
        var checks = new (string Why, Func<string, string?> Check, string Says)[]
        {
            ("links left", _ => LinkFix.ReadBackLine("{\"dangling\": 2}"), "2 broken link(s)"),
            ("check failed", _ => throw new TimeoutException("houseCARL did not answer"), "not read back: houseCARL did not answer"),
            ("no answer", _ => null, "no answer"),
        };
        var t = new DateTime(2026, 12, 22, 11, 0, 0);
        foreach (var (why, check, says) in checks)
        {
            t = t.AddMinutes(1);
            try { LinkFix.Apply(plan, mods, state, ledger, kept, None, Write, check, "user", t); Assert.True(false, why + ": refused"); }
            catch (InvalidOperationException e)
            {
                Assert.Contains("not fixed", e.Message, why + ": a failure, not a success");
                Assert.Contains(says, e.Message, why + ": the read-back in the message");
            }
            Assert.False(Directory.Exists(Path.Combine(mods, "houseCARL - Concord Link Fix")), why + ": nothing left in MO2's mods");
            var s = LinkFix.Changes(state).First();
            Assert.False(s.Verified, why + ": not verified");
            Assert.True(s.Outcome?.StartsWith("undone") == true, why + ": the session says it was taken back");
            Assert.True(File.Exists(Path.Combine(s.Kept!, s.Plugin)), why + ": kept in the backups, not deleted");
        }
        Assert.Equal("patch revert patch revert patch revert", string.Join(" ", Ledger.Read(ledger).Select(e => e.Kind)), "each write and its taking back in the ledger");
    }

    [Test]
    public static void FixIt_names_the_cleaned_copy_and_the_link_patch()
    {
        var rs = new ReSaverReport { Counts = { ["undefined instances"] = 312, ["Unattached instances"] = 41, ["threads"] = 9 } };
        var item = FixIt.SaveItem(("Save 212 - Lydia.ess", "2026-12-21T20:40:00", rs))!;
        Assert.Equal("save", item.Kind, "a save step");
        Assert.Equal("concord saves clean \"Save 212 - Lydia\" --yes", item.Command, "the confirmed-copy command");
        Assert.Contains("312 script instances", item.Why, "the counts in words");
        Assert.Contains("your save stays as it is", item.Do, "the original is not touched");
        Assert.Null(FixIt.SaveItem(("S.ess", "t", new ReSaverReport { Counts = { ["threads"] = 4 } })), "nothing to clean: no step");
        Assert.Null(FixIt.SaveItem(("S.ess", "t", new ReSaverReport { Error = "exit 1", Counts = { ["undefined instances"] = 3 } })), "a failed read: no step");
        var world = World();
        var plan = LinkFix.Plan(Findings(), null, null, new Dictionary<string, string>(), 100, ids => Records(ids, world), null, _ => null, DateTime.Now);
        var r = FixIt.Build(null, null, _ => (null, null), DateTime.Now, ("Save 212 - Lydia.ess", "t", rs), plan);
        Assert.Equal("masters save links", string.Join(" ", r.Items.Select(i => i.Kind)), "the three steps Concord can do");
        Assert.Equal("concord fixit links", r.Items[2].Command, "the patch's preview command");
        var none = FixIt.Build(null, null, _ => (null, null), DateTime.Now);
        Assert.True(none.Missing.Any(m => m.Contains("broken-link plan")), "says the link plan was not made");
        Assert.Contains("Concord does it", FixIt.Render(r), "the report names the command");
        // the cleaned copy's folder keeps the path under 260 characters (ReSaver++ cannot open a longer one)
        Assert.Equal("Save78", Concord.Cli.Program.CleanFolderName(@"C:\x\Save78_8742BE44_0_41696461_WhiterunBanneredMare_000122_20261219183845_1_1.ess"), "the save's short name");
        Assert.Equal("Save 212 - Lydia", Concord.Cli.Program.CleanFolderName("Save 212 - Lydia.ess"), "a name without '_' stays whole");
    }

    /// <summary>Opt-in (CONCORD_LINKFIX_SCRATCH = a workspace of a SCRATCH MO2 instance whose plugin check ran, with
    /// CONCORD_HOUSECARL pinned to a houseCARL bound to that instance): the real round trip with houseCARL - preview,
    /// write, houseCARL's check of the patch, its records read back, undo. The real process list is not used (the
    /// user's own MO2 may be open on another instance). Skipped without it.</summary>
    [Test]
    public static void Scratch_instance_round_trip_with_houseCARL()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_LINKFIX_SCRATCH") is not { Length: > 0 } ws) return;
        (int, string) Run(params string[] args)
        {
            var sw = new StringWriter();
            var (o, e) = (Console.Out, Console.Error);
            Console.SetOut(sw);
            Console.SetError(sw);
            try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", ws]), sw.ToString()); }
            finally { Console.SetOut(o); Console.SetError(e); }
        }
        var keep = Concord.Cli.Program.RunningNow;
        var log = new List<string>();
        try
        {
            Concord.Cli.Program.RunningNow = () => [];
            var (code, text) = Run("fixit", "links");
            log.Add(text);
            Assert.Equal(0, code, "preview: " + text);
            var plan = Json.Read<LinkFixPlan>(Path.Combine(ws, "state", "linkfix.json"))!;
            Assert.True(plan.Fixed > 0, "something to fix on the scratch list: " + text);
            (code, text) = Run("fixit", "links", "--apply");
            log.Add(text);
            Assert.Equal(0, code, "written: " + text);
            Assert.Contains("0 broken link(s) in it", text, "houseCARL's check of the patch finds none left");
            var s = LinkFix.Changes(Path.Combine(ws, "state")).First();
            Assert.True(File.Exists(Path.Combine(s.ModDir, s.Plugin)), "the patch is in its new mod folder");
            // the patch's records as houseCARL reads the file: every fixed record is in it, none still names a broken target
            using (var hc = Concord.Core.HouseCarl.HouseCarlClient.Start())
            {
                var reply = hc.CallTool("housecarl_records", new JsonObject
                {
                    ["formids"] = new JsonArray(s.FormIds.Select(x => (JsonNode)x).ToArray()), ["source"] = s.Plugin,
                    ["project"] = new JsonObject { ["form"] = "everything", ["depth"] = 6 }, ["format"] = "json", ["max_chars"] = 400000,
                });
                log.Add(reply);
                var recs = JsonNode.Parse(reply)!["records"]!.AsArray();
                Assert.Equal(s.FormIds.Count, recs.Count(r => r?["error"] == null), "every fixed record is in the patch");
                var targets = plan.Records.Where(r => r.Skip == null).SelectMany(r => r.Targets).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var still = recs.SelectMany(r => r!["fields"]?.AsArray() ?? []).Where(f => f?["value"] is JsonValue v && v.TryGetValue<string>(out var x) && targets.Contains(x)).ToList();
                Assert.Equal(0, still.Count, "no broken link left in the patch: " + string.Join(", ", still.Select(f => f!["path"])));
            }
            (code, text) = Run("fixit", "undo", s.Id, "--apply");
            log.Add(text);
            Assert.Equal(0, code, "undone: " + text);
            Assert.False(Directory.Exists(s.ModDir), "the folder is out of the scratch mods");
        }
        finally
        {
            Concord.Cli.Program.RunningNow = keep;
            File.WriteAllText(Path.Combine(ws, "..", "roundtrip.log"), string.Join("\n\n----\n\n", log));
        }
    }

    /// <summary>The CLI round: fixit links previews (houseCARL stubbed), refuses --apply beside MO2 or after the list changed,
    /// writes with MO2 closed, lists the patch, and undo moves it out.</summary>
    [Test]
    public static void Cli_links_preview_apply_changes_undo()
    {
        using var sb = new Sandbox();
        var report = new HcCheckReport("2026-12-21T09:00:00", "h", false, 2, 6, 6,
            [new HcPluginRow("A.esp", "Config Mod", new() { ["dangling"] = 4 }, 0, 0, [], []), new HcPluginRow("C.esp", null, new() { ["missing_masters"] = 1 }, 0, 0, [], [])], [], []);
        Json.Write(sb.State("hccheck.json"), report);
        var hc = Path.Combine(sb.Ws, "cache", "housecarl");
        Directory.CreateDirectory(hc);
        File.WriteAllLines(Path.Combine(hc, "hc_check_errors.jsonl"), Findings().Select(f => new JsonObject
        {
            ["family"] = f.Family, ["class"] = f.Class, ["plugin"] = f.Plugin, ["formid"] = f.FormId, ["record_type"] = f.Type, ["target"] = f.Target,
        }.ToJsonString()).Prepend("{\"housecarl_artifact\":1}"));
        var world = World();
        var mods = Path.Combine(sb.Root, "mods");
        var keepTools = Concord.Cli.Program.LinkFixTools;
        var keepRun = Concord.Cli.Program.RunningNow;
        try
        {
            Concord.Cli.Program.LinkFixTools = () => new Concord.Cli.Program.LinkFixHouseCarl(ids => Records(ids, world), (_, _) => null,
                (_, _) =>
                {
                    Directory.CreateDirectory(Path.Combine(mods, "houseCARL - Concord Link Fix"));
                    File.WriteAllText(Path.Combine(mods, "houseCARL - Concord Link Fix", "Concord Link Fix.esp"), "TES4 stand-in");
                    return "{}";
                }, _ => "houseCARL's check of the patch: 0 broken link(s) in it", null);
            Concord.Cli.Program.RunningNow = () => [];
            var (code, text) = sb.Run("fixit", "links", "--apply");
            Assert.Equal(1, code, "no preview yet: " + text);
            (code, text) = sb.Run("fixit", "links");
            Assert.Equal(0, code, "preview: " + text);
            Assert.Contains("Preview: nothing has changed yet", text, "says so");
            Assert.Contains("C.esp misses Gone.esm", text, "the missing master");
            Assert.True(File.Exists(sb.State("linkfix.json")) && File.Exists(sb.State("linkfix.md")), "the preview's files");
            Assert.False(Directory.Exists(Path.Combine(mods, "houseCARL - Concord Link Fix")), "a preview writes no mod");
            (code, text) = sb.Run("fixit");
            Assert.Contains("Concord does it (after a preview and your yes): concord fixit links", text, "Fix it lists the patch as a step");
            Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
            (code, text) = sb.Run("fixit", "links", "--apply");
            Assert.Equal(1, code, "refused beside MO2: " + text);
            Concord.Cli.Program.RunningNow = () => [];
            world["000802:A.esp"] = ("A.esp", Fields(("DefaultOutfit", "00081F:Gone.esm")));
            (code, text) = sb.Run("fixit", "links", "--apply");
            Assert.Equal(1, code, "the plan changed since the preview: " + text);
            Assert.Contains("not the one previewed", text, "says so");
            (code, text) = sb.Run("fixit", "links", "--apply");
            Assert.Equal(0, code, "written: " + text);
            Assert.Contains("0 broken link(s)", text, "read back");
            var id = System.Text.RegularExpressions.Regex.Match(text, @"fixit undo (\S+) --apply").Groups[1].Value;
            Assert.True(id.Length > 0, "the undo id: " + text);
            (code, text) = sb.Run("fixit", "changes", "--json");
            Assert.Contains("\"can_undo\": true", text, "listed as undoable: " + text);
            (code, text) = sb.Run("fixit", "undo", id);
            Assert.Contains("Preview", text, "undo previews first");
            SafeMoveTests.UndoWithAnOpenFile(sb, "houseCARL - Concord Link Fix", "fixit", "undo", id, "--apply");
            (code, text) = sb.Run("fixit", "undo", id, "--apply");
            Assert.Equal(0, code, "undone: " + text);
            Assert.False(SafeMoveTests.IsOn(sb, "houseCARL - Concord Link Fix"), "turned off after the move: " + text);
            Assert.False(Directory.Exists(Path.Combine(mods, "houseCARL - Concord Link Fix")), "out of the mods folder");
            Assert.Equal("patch revert mo2", string.Join(" ", Ledger.Read(Path.Combine(sb.Ws, "ledger", "changes.jsonl")).Select(e => e.Kind)), "both in the ledger");
        }
        finally
        {
            Concord.Cli.Program.LinkFixTools = keepTools;
            Concord.Cli.Program.RunningNow = keepRun;
        }
    }
}
