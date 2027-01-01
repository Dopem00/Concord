using System.Text;
using Concord.Core.Update;

namespace Concord.Tests;

/// <summary>The plugin-update report and its write half (DESIGN 51 item 4) on fixture plugins shaped like the Bathtubs
/// case of 19 Dec: the author's v1 and v2 (masters Skyrim.esm + Update.esm, own ids 9DF1...), our compacted ESL copy
/// (Update.esm dropped, ids from 0x800) and the FormID map between them.</summary>
public static class PluginUpdateTests
{
    internal static byte[] Sub(string sig, byte[] data) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)data.Length), .. data];
    internal static byte[] Z(string s) => [.. Encoding.ASCII.GetBytes(s), 0];
    internal static byte[] U(uint v) => BitConverter.GetBytes(v);

    internal sealed record R(string Sig, uint FormId, byte[][] Subs);

    private static byte[] Rec(R r)
    {
        var body = r.Subs.SelectMany(x => x).ToArray();
        return [.. Encoding.ASCII.GetBytes(r.Sig), .. U((uint)body.Length), .. U(0), .. U(r.FormId), .. new byte[4], .. BitConverter.GetBytes((ushort)44), .. new byte[2], .. body];
    }

    /// <summary>A plugin: TES4 (HEDR count + next id, masters, the ESL flag) and one top group per record type, in order.</summary>
    internal static byte[] Plugin(string[] masters, uint nextId, bool esl, params R[] records)
    {
        var groups = records.GroupBy(r => r.Sig).Select(g =>
        {
            var inner = g.SelectMany(Rec).ToArray();
            return (byte[])[.. Encoding.ASCII.GetBytes("GRUP"), .. U((uint)(24 + inner.Length)), .. Encoding.ASCII.GetBytes(g.Key), .. U(0), .. new byte[8], .. inner];
        }).ToList();
        var head = new List<byte[]> { Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. U((uint)(records.Length + groups.Count)), .. U(nextId)]) };
        foreach (var m in masters) { head.Add(Sub("MAST", Z(m))); head.Add(Sub("DATA", new byte[8])); }
        var hb = head.SelectMany(x => x).ToArray();
        byte[] tes4 = [.. Encoding.ASCII.GetBytes("TES4"), .. U((uint)hb.Length), .. U(esl ? 0x200u : 0u), .. U(0), .. new byte[8], .. hb];
        return [.. tes4, .. groups.SelectMany(x => x)];
    }

    private static readonly string[] Up = ["Skyrim.esm", "Update.esm"];
    private static readonly string[] Mine = ["Skyrim.esm"];

    internal static R Misc(uint id, string edid, string full, params byte[][] more) => new("MISC", id, [Sub("EDID", Z(edid)), Sub("FULL", Z(full)), .. more]);

    private static byte[] V1() => Plugin(Up, 0x9E00, false,
        Misc(0x02009DF1, "Towel", "Towel", Sub("DATA", [5, 0, 0, 0, 0, 0, 0x80, 0x3F])),
        new R("MESG", 0x02009DF2, [Sub("EDID", Z("Confirm")), Sub("DESC", Z("Old text"))]),
        new R("ACTI", 0x02009DF3, [Sub("EDID", Z("SoapPos")), Sub("FULL", Z("Soap")), Sub("PNAM", U(0x02009DF1))]),
        Misc(0x02009DF4, "Edited", "Plain"),
        Misc(0x02009DF5, "OnlyOurs", "Plain"),
        Misc(0x02009DF6, "CutOne", "Cut"),
        Misc(0x02009DF7, "Dropped", "Dropped"),
        Misc(0x00012345, "VanillaOverride", "A"));

    private static byte[] V2() => Plugin(Up, 0xA300, false,
        Misc(0x02009DF1, "Towel", "Towel", Sub("DATA", [5, 0, 0, 0, 0, 0, 0x80, 0x3F])),
        new R("MESG", 0x02009DF2, [Sub("EDID", Z("Confirm")), Sub("DESC", Z("New text"))]),
        new R("ACTI", 0x02009DF3, [Sub("EDID", Z("SoapPos")), Sub("FULL", Z("Soap")), Sub("PNAM", U(0x02009DF5))]),
        Misc(0x02009DF4, "Edited", "Upstream name"),
        Misc(0x02009DF5, "OnlyOurs", "Plain"),
        Misc(0x02009DF6, "CutOne", "Cut again"),
        Misc(0x00012345, "VanillaOverride", "B"),
        new R("COBJ", 0x0200A26E, [Sub("EDID", Z("WashTubRecipe")), Sub("COCT", U(1)), Sub("CNTO", [0xE4, 0xAC, 0x05, 0x00, 0x01, 0x00, 0x00, 0x00]),
            Sub("CNAM", U(0x02009DF1)), Sub("BNAM", U(0x00012345))]),
        Misc(0x0200A26F, "Unplaceable", "X", Sub("XTST", [0, 0xF1, 0x9D, 0x00, 0x02])),
        Misc(0x0200A270, "NeedsUpdate", "Y", Sub("ZTST", U(0x01000ABC))));

    private static byte[] Ours() => Plugin(Mine, 0x806, true,
        Misc(0x01000800, "Towel", "Towel", Sub("DATA", [5, 0, 0, 0, 0, 0, 0x80, 0x3F])),
        new R("MESG", 0x01000801, [Sub("EDID", Z("Confirm")), Sub("DESC", Z("Old text"))]),
        new R("ACTI", 0x01000802, [Sub("EDID", Z("SoapPos")), Sub("FULL", Z("Soap")), Sub("PNAM", U(0x01000800))]),
        Misc(0x01000803, "Edited", "Our name"),
        Misc(0x01000804, "OnlyOurs", "Our only"),
        Misc(0x01000805, "Dropped", "Dropped"),
        Misc(0x00012345, "VanillaOverride", "A"));

    private const string MapCsv = "old_id,new_id,type,editorid\n009DF1,000800,MISC,Towel\n009DF2,000801,MESG,Confirm\n009DF3,000802,ACTI,SoapPos\n" +
                                  "009DF4,000803,MISC,Edited\n009DF5,000804,MISC,OnlyOurs\n009DF7,000805,MISC,Dropped\n";

    private sealed class Files : IDisposable
    {
        public readonly string Root, Old, New, Ours, Map;
        public Files(string? oursDir = null)
        {
            Root = Directory.CreateTempSubdirectory("concord-plugupd-").FullName;
            Old = Path.Combine(Root, "upstream", "v1", "Bath.esp");
            New = Path.Combine(Root, "upstream", "v2", "Bath.esp");
            Ours = Path.Combine(oursDir ?? Path.Combine(Root, "ours"), "Bath.esp");
            Map = Path.Combine(Root, "Bath.esp.csv");
            foreach (var (f, b) in new[] { (Old, V1()), (New, V2()), (Ours, Ours()) })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllBytes(f, b);
            }
            File.WriteAllText(Map, MapCsv);
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } }
    }

    private static PuRow Row(PuReport r, string upstream) => r.Rows.Single(x => x.Upstream == upstream);

    [Test]
    public static void Report_three_way_tells_stale_missing_conflict_cut_and_removed()
    {
        using var f = new Files();
        var r = PluginUpdate.Compare(f.Ours, f.New, f.Old, f.Map).Report;
        Assert.Equal("stale", Row(r, "009DF2").Status, "the message the update changed and our copy still has old");
        Assert.Equal("DESC", string.Join(",", Row(r, "009DF2").Take), "its field");
        Assert.Equal("000801", Row(r, "009DF2").Ours, "at the id the map gives");
        Assert.Equal("stale", Row(r, "Skyrim.esm:012345").Status, "an override the update changed");
        Assert.Equal("missing", Row(r, "00A26E").Status, "the new recipe");
        Assert.Equal("conflict", Row(r, "009DF4").Status, "a field the update and our copy both changed");
        Assert.Equal("cut", Row(r, "009DF6").Status, "a record our compaction left out that the update changed");
        Assert.Equal("removed", Row(r, "009DF7").Status, "a record the update removed and our copy keeps");
        Assert.False(r.Rows.Any(x => x.Upstream is "009DF1"), "an unchanged record is current");
        Assert.Equal("stale", Row(r, "009DF3").Status, "an activator whose link the update pointed at another record");
        Assert.Equal(1, r.Current, "one current");
        Assert.Equal(1, r.OurEdits, "one with our own edit only");
        Assert.Contains("3 stale, 3 missing, 1 conflict, 1 cut and changed, 1 removed upstream", PluginUpdate.Summary(r), "summary");
        Assert.Contains("Update.esm", string.Join("\n", r.Notes), "the master our copy dropped is named");
    }

    [Test]
    public static void Report_without_the_old_version_says_differs_and_writes_nothing()
    {
        using var f = new Files();
        var x = PluginUpdate.Compare(f.Ours, f.New, null, f.Map);
        Assert.Equal("differs", Row(x.Report, "009DF2").Status, "two-way: our copy differs");
        Assert.Equal("absent", Row(x.Report, "00A26E").Status, "two-way: not in our copy");
        Assert.False(x.Report.Rows.Any(r => r.Upstream == "009DF1"), "the record the update kept is the same");
        var plan = PluginUpdate.Plan(x, "patch", "Bath - Concord update.esp", false);
        Assert.Equal(0, plan.Bytes.Length, "no write without the old version");
        Assert.Contains("--old", string.Join("\n", plan.Notes), "the note names --old");
    }

    [Test]
    public static void Patch_moves_links_through_the_map_refuses_what_it_cannot_place_and_reads_back()
    {
        using var f = new Files();
        var x = PluginUpdate.Compare(f.Ours, f.New, f.Old, f.Map);
        var plan = PluginUpdate.Plan(x, "patch", "Bath - Concord update.esp", false);
        Assert.Equal("Skyrim.esm|Bath.esp", string.Join("|", plan.Masters), "the patch masters our copy");
        Assert.Equal(4, plan.Writes.Count, "three updates and one new record");
        Assert.Equal(0x01000804u, BitConverter.ToUInt32(PuPlugin.Read(plan.Bytes, "p.esp").ByFormId[0x01000802].Fields.Single(z => z.Name == "PNAM").Data),
            "the activator's new link (9DF5) at our id 804, found by value in a subrecord of unknown layout");
        var refused = plan.Refused.ToDictionary(r => r.Upstream, r => r.Why);
        Assert.Contains("cannot place", refused["00A26F"], "an unaligned link in an unknown layout is refused, not guessed");
        Assert.Contains("Update.esm", refused["00A270"], "a link into a master our copy dropped is refused");
        Assert.True(refused.ContainsKey("009DF4") && refused.ContainsKey("009DF6") && refused.ContainsKey("009DF7"), "conflict, cut and removed are not written");
        var (problems, passed) = PluginUpdate.Verify(plan.Bytes, plan);
        Assert.Equal("", string.Join("; ", problems), "the patch reads back as planned");
        Assert.True(passed.Count >= 3, "the checks that passed are named");
        var p = PuPlugin.Read(plan.Bytes, "patch.esp");
        Assert.Equal("New text", Concord.Core.Formats.EspRecords.ZString(p.ByFormId[0x01000801].Fields.Single(z => z.Name == "DESC").Data), "the stale field at our id");
        var cobj = p.ByFormId[0x02000800];
        Assert.Equal(0x01000800u, BitConverter.ToUInt32(cobj.Fields.Single(z => z.Name == "CNAM").Data), "the recipe's link to the towel moved through the map onto our copy");
        Assert.Equal(0x00012345u, BitConverter.ToUInt32(cobj.Fields.Single(z => z.Name == "BNAM").Data), "a Skyrim.esm link keeps its index");
        // the item + count entry reads, at byte 1, like a link into Update.esm (dropped by our copy): its layout says only byte 0 is a FormID
        Assert.Equal("E4AC050001000000", Convert.ToHexString(cobj.Fields.Single(z => z.Name == "CNTO").Data), "a recipe's item entry is written as is");
        Assert.Contains("by value", string.Join("\n", PluginUpdate.PlanLines(plan)), "a link moved by value is shown as such");
        Assert.False(p.Light, "no ESL flag unless asked");
    }

    [Test]
    public static void In_place_keeps_every_other_record_byte_for_byte_and_extends_the_map()
    {
        using var f = new Files();
        var x = PluginUpdate.Compare(f.Ours, f.New, f.Old, f.Map);
        var plan = PluginUpdate.Plan(x, "in-place", "Bath.esp", false);
        Assert.Equal("Skyrim.esm", string.Join("|", plan.Masters), "in place: our copy's masters");
        Assert.True(plan.Esl, "our copy's ESL flag is kept");
        Assert.Equal("00A26E,000806,COBJ,WashTubRecipe", string.Join("|", plan.MapRows), "the new record at our next free id, in the map");
        var (problems, _) = PluginUpdate.Verify(plan.Bytes, plan);
        Assert.Equal("", string.Join("; ", problems), "the rewrite reads back as planned");
        var before = PuPlugin.Read(f.Ours);
        var after = PuPlugin.Read(plan.Bytes, f.Ours);
        foreach (var id in new uint[] { 0x01000800, 0x01000803, 0x01000804, 0x01000805 })
            Assert.True(before.Bytes.AsSpan(before.ByFormId[id].Start, 24 + before.ByFormId[id].Size)
                .SequenceEqual(after.Bytes.AsSpan(after.ByFormId[id].Start, 24 + after.ByFormId[id].Size)), $"record {id:X8} byte for byte");
        Assert.Equal(0x01000800u, BitConverter.ToUInt32(after.ByFormId[0x01000806].Fields.Single(z => z.Name == "CNAM").Data), "the new recipe links our towel");
        Assert.Equal(0x807u, after.NextId, "HEDR next id past the new record");
        Assert.Equal((uint)(after.Records.Count + after.GroupCount), after.HedrCount, "HEDR count");
        Assert.True(after.TopGroups.Contains(Concord.Core.Formats.EspRecords.Sig("COBJ")), "a COBJ group is added for the new record");
    }

    [Test]
    public static void Cli_report_runs_without_a_workspace_on_paths()
    {
        using var f = new Files();
        var outFile = Path.Combine(f.Root, "report.md");
        var sw = new StringWriter();
        var o = Console.Out;
        Console.SetOut(sw);
        int code;
        try { code = Concord.Cli.Program.Dispatch(["plugin", "update", f.Ours, f.New, "--old", f.Old, "--map", f.Map, "--out", outFile]); }
        finally { Console.SetOut(o); }
        Assert.Equal(0, code, "plugin update: " + sw);
        Assert.Contains("3 stale, 3 missing", sw.ToString(), "the summary line");
        Assert.Contains("| stale | MESG | 009DF2 | 000801 |", File.ReadAllText(outFile), "the report's row");
    }

    private static Sandbox Box(out Files f, string mod = "Bath Mod")
    {
        var box = new Sandbox(new Dictionary<string, string> { [$"mods/{mod}/readme.txt"] = "bath" });
        f = new Files(Path.Combine(box.Root, "mods", mod));
        File.WriteAllText(Path.Combine(box.Root, "profiles", "Test", "plugins.txt"), "*Bath.esp\n");
        Concord.Cli.Program.PluginUpdateRunning = () => new HashSet<string>();
        return box;
    }

    [Test]
    public static void Cli_write_dry_run_then_patch_then_undo()
    {
        using var box = Box(out var f);
        using var files = f;
        var mods = Path.Combine(box.Root, "mods");
        var oursSha = PluginUpdateApply.Sha(File.ReadAllBytes(f.Ours));
        var (code, text) = box.Run("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map);
        Assert.Equal(0, code, "dry run: " + text);
        Assert.Contains("dry run: nothing written", text, "the dry run says so");
        Assert.Contains("UPDATE MESG 000801:Bath.esp Confirm", text, "the diff names our id");
        Assert.Contains("DESC: 'Old text' -> 'New text'", text, "old -> new in plain words");
        Assert.False(Directory.Exists(Path.Combine(mods, "Concord - Plugin update Bath.esp")), "nothing written by the dry run");

        (code, text) = box.Run("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--yes");
        Assert.Equal(0, code, "write: " + text);
        var patch = Path.Combine(mods, "Concord - Plugin update Bath.esp", "Bath - Concord update.esp");
        Assert.True(File.Exists(patch), "the patch in a new mod folder");
        Assert.Equal(oursSha, PluginUpdateApply.Sha(File.ReadAllBytes(f.Ours)), "our copy untouched by the patch mode");
        var s = PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).Single();
        var ledger = Concord.Core.Verify.Ledger.Read(Concord.Core.Verify.Ledger.FileFor(box.Ws));
        Assert.True(ledger.Any(e => e.Id == s.LedgerId && e.Kind == "patch"), "a ledger entry, kind patch");

        (code, text) = box.Run("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map);
        Assert.Contains("Bath - Concord update 2.esp", text, "a second patch gets a new name, never the first one's");

        (code, text) = box.Run("plugin", "undo", s.Id, "--dry-run");
        Assert.Equal(0, code, "undo preview: " + text);
        Assert.Contains("nothing has changed yet", text, "the undo has a preview");
        Assert.True(File.Exists(patch), "the preview moved nothing");
        Assert.Null(PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).Single(c => c.Id == s.Id).Outcome, "and the session is as it was");

        (code, text) = box.Run("plugin", "undo", s.Id);
        Assert.Equal(0, code, "undo: " + text);
        Assert.False(Directory.Exists(Path.Combine(mods, "Concord - Plugin update Bath.esp")), "the folder is out of MO2's mods");
        var undone = PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).Single(c => c.Id == s.Id);
        Assert.True(File.Exists(Path.Combine(undone.Kept!, "Bath - Concord update.esp")), "kept in the backups");
        Assert.Contains("undone", undone.Outcome ?? "", "the session says undone");
        Assert.True(Concord.Core.Verify.Ledger.Read(Concord.Core.Verify.Ledger.FileFor(box.Ws)).Any(e => e.Kind == "revert" && e.Id == undone.UndoLedgerId), "the undo is in the ledger");
        Assert.Contains("ledger entry " + undone.UndoLedgerId, text, "and the undo names its entry");
        (code, _) = box.Run("plugin", "undo", s.Id, "--dry-run");
        Assert.Equal(1, code, "nor a preview of an undone one");
        (code, _) = box.Run("plugin", "undo", s.Id);
        Assert.Equal(1, code, "an undo twice is refused");
    }

    /// <summary>The window's Plugin update part reads these names (web/full/maintain/writers.js).</summary>
    [Test]
    public static void Cli_json_has_what_the_window_reads()
    {
        using var box = Box(out var f);
        using var files = f;
        static System.Text.Json.Nodes.JsonNode Node(string text) => System.Text.Json.Nodes.JsonNode.Parse(text)!;
        static void Has(System.Text.Json.Nodes.JsonNode? n, string where, params string[] keys)
        {
            foreach (var k in keys) Assert.True(n![k] != null, $"{where}: {k}");
        }
        var cmp = Node(box.RunSplit("plugin", "update", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--json").Out);
        Has(cmp, "update", "old", "counts", "notes", "rows");
        Has(cmp["counts"], "counts", "stale", "missing", "conflict", "cut", "removed", "differs", "absent", "current", "ourEdits");
        Has(cmp["rows"]![0], "row", "status", "sig", "upstream", "fields", "take");
        var write = Node(box.RunSplit("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--json").Out)["write"];
        Has(write, "write", "output", "masters", "writes", "refused", "notes");
        Has(write!["writes"]![0], "write row", "status", "sig", "form_id", "lines");
        Assert.True(write["writes"]!.AsArray().Any(w => w!["status"]!.GetValue<string>() is "stale" or "missing"), "the two kinds counted");

        var done = Node(box.RunSplit("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--yes", "--json").Out);
        Has(done, "written", "id", "written", "mod_dir", "updated", "added", "read_back", "ledger_id");
        var list = Node(box.RunSplit("plugin", "changes", "--json").Out).AsArray();
        Has(list[0], "changes", "id", "when", "mode", "plugin", "written", "updated", "added", "ledger_id");
        Assert.True(list[0]!["outcome"] == null, "in place: no outcome");
        box.Run("plugin", "undo", done["id"]!.GetValue<string>());
        Has(Node(box.RunSplit("plugin", "changes", "--json").Out)[0], "undone", "outcome");
    }

    [Test]
    public static void Cli_write_in_place_backs_up_rewrites_extends_the_map_and_undoes()
    {
        using var box = Box(out var f);
        using var files = f;
        var before = File.ReadAllBytes(f.Ours);
        var mapBefore = File.ReadAllText(f.Map);
        var (code, text) = box.Run("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--in-place", "--yes");
        Assert.Equal(0, code, "in place: " + text);
        var after = PuPlugin.Read(f.Ours);
        Assert.Equal("New text", Concord.Core.Formats.EspRecords.ZString(after.ByFormId[0x01000801].Fields.Single(z => z.Name == "DESC").Data), "our copy holds the new text");
        Assert.True(after.ByFormId.ContainsKey(0x01000806), "and the new record at 806");
        Assert.Contains("00A26E,000806,COBJ,WashTubRecipe", File.ReadAllText(f.Map), "the map row");
        var s = PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).Single();
        Assert.True(File.ReadAllBytes(s.Backup!).AsSpan().SequenceEqual(before), "the backup is our copy as it was");

        (code, text) = box.Run("plugin", "undo", s.Id);
        Assert.Equal(0, code, "undo: " + text);
        Assert.True(File.ReadAllBytes(f.Ours).AsSpan().SequenceEqual(before), "our copy back byte for byte");
        Assert.Equal(mapBefore, File.ReadAllText(f.Map), "the map back");
    }

    [Test]
    public static void Cli_write_refuses_an_overwrite_winner_a_running_mo2_and_a_copy_that_changed()
    {
        using var box = Box(out var f);
        using var files = f;
        var ow = Path.Combine(box.Root, "overwrite", "Bath.esp");
        File.Copy(f.Ours, ow);
        var (code, text) = box.Run("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--yes");
        Assert.Equal(1, code, "an overwrite winner is refused");
        Assert.Contains("overwrite", text, "it says why");
        File.Delete(ow);

        Concord.Cli.Program.PluginUpdateRunning = () => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ModOrganizer" };
        try
        {
            (code, text) = box.Run("plugin", "write", "Bath.esp", f.New, "--old", f.Old, "--map", f.Map, "--in-place", "--yes");
            Assert.Equal(1, code, "refused while MO2 runs");
            Assert.Contains("ModOrganizer is running", text, "it says why");
            Assert.True(File.ReadAllBytes(f.Ours).AsSpan().SequenceEqual(Ours()), "our copy untouched");
        }
        finally { Concord.Cli.Program.PluginUpdateRunning = () => new HashSet<string>(); }

        var x = PluginUpdate.Compare(f.Ours, f.New, f.Old, f.Map);
        var plan = PluginUpdate.Plan(x, "in-place", "Bath.esp", false);
        File.AppendAllText(f.Ours, "x");
        var ws = Path.Combine(box.Ws);
        try
        {
            PluginUpdateApply.Apply(x, plan, "Bath Mod", Path.Combine(box.Root, "mods"), Path.Combine(ws, "state"), Path.Combine(ws, "backups"),
                Concord.Core.Verify.Ledger.FileFor(ws), new HashSet<string>(), "user", DateTime.Now);
            Assert.True(false, "a copy that changed since the plan is refused");
        }
        catch (InvalidOperationException e) { Assert.Contains("changed since it was read", e.Message, "it says why"); }
    }

    private static (PluginUpdate.Inputs X, PuPlan Plan) InPlace(Files f)
    {
        var x = PluginUpdate.Compare(f.Ours, f.New, f.Old, f.Map);
        return (x, PluginUpdate.Plan(x, "in-place", "Bath.esp", false));
    }

    private static PuSession Write(Sandbox box, PluginUpdate.Inputs x, PuPlan plan, string? backups = null) =>
        PluginUpdateApply.Apply(x, plan, "Bath Mod", Path.Combine(box.Root, "mods"), Path.Combine(box.Ws, "state"), backups ?? Path.Combine(box.Ws, "backups"),
            Concord.Core.Verify.Ledger.FileFor(box.Ws), new HashSet<string>(), "user", DateTime.Now);

    private static PuSession Undo(Sandbox box, string id, string? backups = null) =>
        PluginUpdateApply.Undo(Path.Combine(box.Ws, "state"), backups ?? Path.Combine(box.Ws, "backups"), Concord.Core.Verify.Ledger.FileFor(box.Ws), id, new HashSet<string>(), "user", DateTime.Now);

    private static string Refused(Action act)
    {
        try { act(); }
        catch (InvalidOperationException e) { return e.Message; }
        throw new AssertException("it should have been refused");
    }

    /// <summary>Review 22 Dec, C: a stop at any point of the write leaves nothing undo does not know.</summary>
    [Test]
    public static void A_stop_at_any_point_is_undone_as_if_nothing_was_written()
    {
        foreach (var how in new[] { "patch", "in-place" })
        {
            using var box = Box(out var f);
            using var files = f;
            var mods = Path.Combine(box.Root, "mods");
            var mapFile = Path.Combine(mods, "Bath Mod", "Bath.esp.csv");   // in the folder that is put back at each point
            File.Copy(f.Map, mapFile);
            byte[] ours = File.ReadAllBytes(f.Ours), map = File.ReadAllBytes(mapFile);
            var folders = Directory.GetDirectories(mods).Length;
            bool AsBefore() => File.ReadAllBytes(f.Ours).AsSpan().SequenceEqual(ours) && File.ReadAllBytes(mapFile).AsSpan().SequenceEqual(map) && Directory.GetDirectories(mods).Length == folders;
            var x = PluginUpdate.Compare(f.Ours, f.New, f.Old, mapFile);
            var plan = PluginUpdate.Plan(x, how, "Bath.esp", false);
            var points = Stops.Each(box.Root, () => Write(box, x, plan), i =>
            {
                if (AsBefore())
                {
                    // nothing written yet, made again: the good one is not taken for a half one
                    Write(box, x, plan);
                    Assert.True(PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).All(c => PluginUpdateApply.HalfDone(c) == null), $"{how}, made again after stop {i}: nothing is half done");
                    return;
                }
                var s = PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).SingleOrDefault();
                Assert.True(s != null, $"{how}, stop {i}: on record");
                Undo(box, s!.Id);
                Assert.True(AsBefore(), $"{how}, stop {i}: undo brought all of it back");
                Assert.True(PluginUpdateApply.HalfDone(PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).Single()) == null, $"{how}, stop {i}: nothing half done after it");
            });
            Assert.True(points >= 3, $"{how}: {points} points");
        }
    }

    /// <summary>Review 22 Dec, M6: plugin and map are written both or not at all, and an undo that stopped goes on.</summary>
    [Test]
    public static void In_place_a_locked_map_changes_nothing_and_an_undo_can_be_finished_later()
    {
        using var box = Box(out var f);
        using var files = f;
        byte[] ours = File.ReadAllBytes(f.Ours), map = File.ReadAllBytes(f.Map);
        var (x, plan) = InPlace(f);
        using (new FileStream(f.Map, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("as before", Refused(() => Write(box, x, plan)), "it says that nothing is changed");
        Assert.True(File.ReadAllBytes(f.Ours).AsSpan().SequenceEqual(ours), "our copy is as it was");
        Assert.True(File.ReadAllBytes(f.Map).AsSpan().SequenceEqual(map), "the map too");
        Assert.Equal(0, PluginUpdateApply.Changes(Path.Combine(box.Ws, "state")).Count, "and no change is listed");

        var s = Write(box, x, plan);
        using (new FileStream(f.Map, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("run this undo again", Refused(() => Undo(box, s.Id)), "the undo says what to do");
        Assert.True(File.ReadAllBytes(f.Ours).AsSpan().SequenceEqual(ours), "our copy is back");
        Undo(box, s.Id);
        Assert.True(File.ReadAllBytes(f.Map).AsSpan().SequenceEqual(map), "the second run puts the map back");
    }

    /// <summary>The same fault as M4: the new rows go below the map's own bytes.</summary>
    [Test]
    public static void In_place_keeps_the_maps_encoding()
    {
        using var box = Box(out var f);
        using var files = f;
        byte[] map = [.. File.ReadAllBytes(f.Map), .. "00AAAA,000900,MISC,Ba"u8, 0xFE, (byte)'\n'];
        File.WriteAllBytes(f.Map, map);
        var (x, plan) = InPlace(f);
        Write(box, x, plan);
        var now = File.ReadAllBytes(f.Map);
        Assert.True(now.Length > map.Length && now.AsSpan(0, map.Length).SequenceEqual(map), "the old rows are the same bytes");
    }

    /// <summary>Review 22 Dec, M8: with the backups on another drive the patch folder still comes out.</summary>
    [Test]
    public static void A_patch_is_undone_to_another_drive()
    {
        using var box = Box(out var f);
        using var files = f;
        var x = PluginUpdate.Compare(f.Ours, f.New, f.Old, f.Map);
        var s = Write(box, x, PluginUpdate.Plan(x, "patch", "Bath - Concord Update.esp", false));
        var far = SafeMoveTests.OtherRoot(Path.Combine(box.Ws, "backups"));
        using (new FileStream(s.Written, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("nothing undone", Refused(() => Undo(box, s.Id, far)), "a file in use");
        Assert.True(File.Exists(s.Written), "still whole");
        Undo(box, s.Id, far);
        Assert.False(Directory.Exists(s.ModDir), "out of MO2's mods");
        Assert.True(File.Exists(Path.Combine(box.Ws, "backups", "plugupd", s.Id, "undone", Path.GetFileName(s.ModDir!), Path.GetFileName(s.Written))), "kept");
    }
}

/// <summary>The plugin update's MCP action (concord_update action=plugin): the CLI words it passes, --yes only through
/// apply=true, undo without apply only lists, and the write outside the workspace the user is asked about.</summary>
public static class PluginUpdateMcpTests
{
    private static string Cmd(System.Text.Json.Nodes.JsonObject a)
    {
        var (call, problem) = Concord.Cli.McpServer.Prepare("concord_update", a);
        Assert.Null(problem, "the call is taken");
        return string.Join(" ", call!.Cmd!);
    }

    [Test]
    public static void Plugin_action_passes_the_cli_words_and_yes_only_on_apply()
    {
        System.Text.Json.Nodes.JsonArray W(params string[] w) => new(w.Select(x => (System.Text.Json.Nodes.JsonNode)x).ToArray());
        Assert.Equal("plugin update Bath.esp new.esp --old old.esp --map m.csv",
            Cmd(new() { ["action"] = "plugin", ["args"] = W("update", "Bath.esp", "new.esp", "--old", "old.esp", "--map", "m.csv") }), "the report");
        Assert.Equal("plugin write Bath.esp new.esp --old old.esp",
            Cmd(new() { ["action"] = "plugin", ["args"] = W("write", "Bath.esp", "new.esp", "--old", "old.esp") }), "without apply: the dry run");
        Assert.Contains("--yes is not taken here", Concord.Cli.McpServer.Prepare("concord_update",
            new() { ["action"] = "plugin", ["args"] = W("write", "Bath.esp", "new.esp", "--old", "old.esp", "--yes") }).Item2 ?? "", "--yes in args is refused");
        Assert.Equal("plugin write Bath.esp new.esp --old old.esp --in-place --yes",
            Cmd(new() { ["action"] = "plugin", ["args"] = W("write", "Bath.esp", "new.esp", "--old", "old.esp", "--in-place"), ["apply"] = true }), "apply=true is the yes");
        Assert.Equal("plugin changes", Cmd(new() { ["action"] = "plugin", ["args"] = W("undo", "X") }), "undo without apply only lists");
        Assert.Equal("plugin undo X", Cmd(new() { ["action"] = "plugin", ["args"] = W("undo", "X"), ["apply"] = true }), "undo on apply");
        var own = new System.Text.Json.Nodes.JsonObject { ["args"] = W("write", "Bath.esp", "n.esp", "--in-place"), ["apply"] = true };
        Assert.Contains("IN PLACE", Concord.Cli.McpServer.OutsideWrite("plugin", own) ?? "", "an in-place write is put to the user as such");
        Assert.Contains("NEW mod folder", Concord.Cli.McpServer.OutsideWrite("plugin", new() { ["args"] = W("write", "Bath.esp", "n.esp"), ["apply"] = true }) ?? "", "a patch write too");
        Assert.Null(Concord.Cli.McpServer.OutsideWrite("plugin", new() { ["args"] = W("write", "Bath.esp", "n.esp") }), "a dry run asks nothing");
    }
}
