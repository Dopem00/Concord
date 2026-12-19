using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deliver;
using Concord.Core.Live;

namespace Concord.Tests;

/// <summary>Build round 7 (19 Dec): the release check masks the checked paths and each finding's place too, THIRD-PARTY-
/// NOTICES counts as the NOTICE file, the companion dump summary names pages whose labels were not read.</summary>
public static class BuildSevenTests
{
    private static string Temp(string name) => Directory.CreateTempSubdirectory("concord-b7-" + name + "-").FullName;

    [Test]
    public static void Release_check_masks_the_checked_paths_and_places()
    {
        var root = Temp("rel");
        try
        {
            // a folder named after the account, and a zip member whose name holds it
            var dir = Directory.CreateDirectory(Path.Combine(root, "zorkuser", "out")).FullName;
            var zip = Path.Combine(dir, "Mod-1.0.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/zorkuser/Mod.dll").Open())) w.Write("x");
                using (var w = new StreamWriter(z.CreateEntry("SKSE/Plugins/Mod/LICENSE.txt").Open())) w.Write("GPL");
            }
            var r = ReleaseCheck.Check([zip, Path.Combine(dir, "missing.zip")], ReleaseCheck.DefaultTerms("zorkuser"), "zorkuser", []);
            Assert.True(r.Findings.Any(f => f.Where.Contains("zorkuser")), "the raw place still holds the path: " + string.Join("; ", r.Findings.Select(f => f.Where)));
            var report = ReleaseCheck.Render(r);
            Assert.False(report.Contains("zorkuser", StringComparison.OrdinalIgnoreCase), "the report prints the account:\n" + report);
            Assert.Contains("- scanned: ", report, "the checked paths are listed");
            Assert.Contains("<the account name>", report, "named by kind");
            Assert.Equal(Path.Combine(root, "<the account name>", "out"), r.Shown(dir), "Shown masks a path part");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public static void Third_party_notices_count_as_the_notice_file()
    {
        var r = new ReleaseReport();
        ReleaseCheck.LicenceCheck(r, "pub", ["concord.dll", "LICENSE", "THIRD-PARTY-NOTICES.md"], isZip: false);
        Assert.Equal(0, r.Findings.Count(f => f.Severity == "warning"), "no NOTICE warning: " + string.Join("; ", r.Findings.Select(f => f.What)));
        var bare = new ReleaseReport();
        ReleaseCheck.LicenceCheck(bare, "pub", ["concord.dll", "LICENSE"], isZip: false);
        Assert.True(bare.Findings.Any(f => f.What == "a DLL but no NOTICE file"), "still warned without either");
    }

    [Test]
    public static void Dump_summary_names_pages_whose_labels_were_not_read()
    {
        var dump = JsonNode.Parse("""
            {"mods":[{"name":"Mod","mcm_id":"m1","status":"ok","pages":[
              {"name":"A","label_read":"ok","labels_empty":0,"options":[{}]},
              {"name":"B","label_read":"ok","labels_empty":2,"options":[{},{}]},
              {"name":"C","label_read":"no_script","label_detail":"no source","options":[]},
              {"name":"D","options":[{}]}]}]}
            """)!.AsObject();
        var (totals, problems) = Companion.DumpSummary(dump);
        Assert.Contains("4 pages, 4 options", totals, "totals");
        Assert.Equal(2, problems.Count, "B and C only: " + string.Join("; ", problems));
        Assert.Contains("Mod (m1) / B: 2 option(s) still without a label after the script read", problems[0], "count as given");
        Assert.Contains("Mod (m1) / C: labels not read from the script (no_script) - no source", problems[1], "why");
    }

    [Test]
    public static void Dump_summary_counts_menus_without_a_value()
    {
        // concordmenu1220: a menu's value is its index, read from its dialog; with --no-dialogs the companion says so
        var dump = JsonNode.Parse("""
            {"mods":[{"name":"SKY UI","mcm_id":"SKI_ConfigMenu::SKY UI","status":"ok","pages":[
              {"name":"$General","options":[
                {"type":"menu","value":null,"shown":"Celtic","value_detail":"a menu's index is read from its dialog: dump without --no-dialogs"},
                {"type":"menu","value":null,"value_detail":"a menu's index is read from its dialog: dump without --no-dialogs"},
                {"type":"menu","value":1,"value_text":"Celtic (by GreatClone)"},
                {"type":"toggle","value":true}]}]}]}
            """)!.AsObject();
        var (totals, problems) = Companion.DumpSummary(dump);
        Assert.Contains("2 menu option(s) without a value (a menu's index is read from its dialog: dump without --no-dialogs)", totals, "said in the totals");
        Assert.Equal(0, problems.Count, "not a problem line: " + string.Join("; ", problems));
        var full = JsonNode.Parse("""{"mods":[{"name":"M","mcm_id":"m","status":"ok","pages":[{"name":"P","options":[{"type":"menu","value":2}]}]}]}""")!.AsObject();
        Assert.False(Companion.DumpSummary(full).Totals.Contains("without a value"), "a dump with dialogs says nothing");
    }
}
