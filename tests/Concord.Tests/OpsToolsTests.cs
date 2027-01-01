using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deliver;
using Concord.Core.Formats;
using Concord.Core.Papyrus;
using Concord.Core.SkyrimNet;
using Concord.Core.Update;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The ops tools of the 18 Dec batch 3: updates plan, release check, upstream, skyrimnet budget, papyrus lint,
/// assets, deploy check / guard. No network: the Nexus transport is a function, the CLI run reads a seeded cache.</summary>
public static class OpsToolsTests
{
    private static long Day(string d) => DateTimeOffset.Parse(d + "T12:00:00Z").ToUnixTimeSeconds();

    private static LivePage Page(string id, string version, params LiveFile[] files) =>
        new() { ModId = id, Name = "Page " + id, Version = version, Status = "published", Files = files.ToList() };

    // ---- updates plan ----

    [Test]
    public static void Update_stem_and_similarity_match_a_renamed_version()
    {
        Assert.Equal("baked goods", UpdatePlan.Stem("Baked Goods 1.9.2"), "versions and dots leave the stem");
        Assert.Equal(UpdatePlan.Stem("Baked Goods 1.9.2"), UpdatePlan.Stem("Baked_Goods-v1.9.3"), "separators and v prefix");
        Assert.True(UpdatePlan.Similar("baked goods", "baked goods") == 1.0, "same stems");
        Assert.True(UpdatePlan.Similar("crowd engine", "crowd engine source code") is > 0.6 and < 1, "a longer name is similar, not equal");
        Assert.True(UpdatePlan.Similar("crowd engine", "texture pack") < 0.4, "different names");
    }

    [Test]
    public static void Update_verdicts_against_the_live_page()
    {
        var installed = new LiveFile(100, "Main File 1.0", "1.0", "OLD_VERSION", Day("2026-11-01"));
        var newer = new LiveFile(200, "Main File 1.1", "1.1", "MAIN", Day("2026-12-10"), Changelog: ["fixes a crash on load"]);
        var side = new LiveFile(300, "VR Patch", "1.1", "OPTIONAL", Day("2026-12-10"));
        var mod = new InstalledMod("Main Mod", "42", "1.0", ["100"], null, Day("2026-11-02"));
        var row = UpdatePlan.Analyze(mod, Page("42", "1.1", installed, newer, side));
        Assert.Equal("OUTDATED", row.Verdict, "an installed file the author retired");
        Assert.Equal(200L, row.Successor!.FileId, "the same-name newer file is the successor");
        Assert.Contains("fixes a crash", row.Changelog, "the successor's changelog text");
        Assert.True(row.NewerSideFiles.Any(f => f.FileId == 300), "the other newer file is listed apart");

        var current = UpdatePlan.Analyze(new InstalledMod("Cur", "7", "2.0", ["5"], null, 0), Page("7", "2.0", new LiveFile(5, "Cur 2.0", "2.0", "MAIN", Day("2026-12-01"))));
        Assert.Equal("CURRENT", current.Verdict, "nothing newer");
        var gone = UpdatePlan.Analyze(new InstalledMod("Gone", "8", "1", ["1"], null, 0), new LivePage { ModId = "8", Missing = true });
        Assert.Equal("PAGE-GONE", gone.Verdict, "Nexus does not know the page");
        Assert.Equal("!", gone.Tier, "page gone tier");
        // meta.ini already says the successor's version: updated by hand, the file id is stale
        var byHand = UpdatePlan.Analyze(mod with { Version = "1.1" }, Page("42", "1.1", installed, newer));
        Assert.Equal("META-SAYS-UPDATED", byHand.Verdict2, "a stale file id");
        Assert.Equal("CURRENT", byHand.Verdict, "an update already installed is not newer");
        var other = UpdatePlan.Analyze(new InstalledMod("O", "9", "1.0", ["1"], null, 0),
            Page("9", "1.1", new LiveFile(1, "Alpha Core 1.0", "1.0", "MAIN", Day("2026-11-01")), new LiveFile(2, "Alpha Core Complete", "1.1", "MAIN", Day("2026-12-01"))));
        Assert.Equal("NEWER-OTHER-FILE", other.Verdict, "a longer name of the installed main file above its version, the page above it too");
        Assert.Contains("Alpha Core Complete 1.1 [MAIN]", other.OtherFiles.FirstOrDefault() ?? "", "the file is named");
        var sameLevel = UpdatePlan.Analyze(new InstalledMod("O", "9", "1.0", ["1"], null, 0),
            Page("9", "1.0", new LiveFile(1, "Alpha Core 1.0", "1.0", "MAIN", Day("2026-11-01")), new LiveFile(2, "Totally Different Thing", "1.0", "MAIN", Day("2026-12-01"))));
        Assert.Equal("CURRENT", sameLevel.Verdict, "another main file at the installed version is another option of the page");
    }

    // the 22 Dec owner's list (3,048 rows, 861 "newer"): a sample of 50 against the live pages found 49 rows that were
    // other files of the page, not updates of the installed one. Each case below is one of them, by its real names.
    [Test]
    public static void Update_other_files_of_a_page_are_no_update()
    {
        PlanRow Row(InstalledMod m, LivePage p) { var r = UpdatePlan.Analyze(m, p); UpdatePlan.Tier(r, [], false); return r; }

        // Pandora: MO2's 5.0.0.0b- is the MAIN file's 5.0.0-beta; the later OPTIONAL preview is another file line
        var pandora = Row(new InstalledMod("Pandora Behaviour Engine Plus", "133232", "5.0.0.0b-", ["813165"], null, 0),
            Page("133232", "5.0.0-beta", new LiveFile(813165, "Pandora Behaviour Engine v5.0.0-beta", "5.0.0-beta", "MAIN", Day("2026-10-01")),
                new LiveFile(847591, "Pandora Behaviour Engine Preview", "5.0.0-preview-dd1fc50", "OPTIONAL", Day("2026-11-30"))));
        Assert.Equal("CURRENT", pandora.Verdict, "the newest main file is installed");
        Assert.Null(pandora.Successor, "an optional preview is no successor of the main file");
        Assert.Equal("5.0.0-beta", pandora.Have, "shown as Nexus spells it");
        Assert.Equal("-", pandora.Tier, "nothing to do");

        // a body variant of the installed file, with a higher version
        var variant = Row(new InstalledMod("ELLE - Sherwood Huntress", "91750", "1", ["1"], null, 0),
            Page("91750", "1", new LiveFile(1, "Sherwood Huntress 3BA", "1", "MAIN", Day("2023-05-20")), new LiveFile(3, "Sherwood Huntress BHUNP V4", "1.2", "MAIN", Day("2023-05-22"))));
        Assert.Equal("CURRENT", variant.Verdict, "3BA and BHUNP are two files, not two versions");

        // another mod's patch on a patch page
        var patch = Row(new InstalledMod("THTE - USSEP Patch", "1", "1.6", ["1"], null, 0),
            Page("1", "2.1.0", new LiveFile(1, "THTE - USSEP Patch", "1.6", "OPTIONAL", Day("2025-01-01")), new LiveFile(2, "THTE - CRF Patch", "2.1.0", "OPTIONAL", Day("2025-06-01"))));
        Assert.Equal("CURRENT", patch.Verdict, "a patch for another mod is no update of this one");

        // an optional patch installed on its own, then the page's main file updated
        var option = Row(new InstalledMod("Nature of the Wild Lands - CRF Patch", "63604", "3.10", ["10"], null, 0),
            Page("63604", "3.14", new LiveFile(10, "Nature of the Wild Lands - Patch Collection", "3.10", "OPTIONAL", Day("2025-04-03")),
                new LiveFile(14, "Nature of the Wild Lands", "3.14", "MAIN", Day("2025-09-02"))));
        Assert.Equal("CURRENT", option.Verdict, "the main file is no successor of an installed option");

        // a later variant at the same version (a re-upload for another body)
        var reupload = Row(new InstalledMod("Kalilies Brows", "40595", "1.1", ["1"], null, 0),
            Page("40595", "1.1", new LiveFile(1, "Kalilies Brows", "1.1", "MAIN", Day("2020-09-21")), new LiveFile(2, "Kalilies Brows - COR", "1.1", "MAIN", Day("2020-09-23"))));
        Assert.Equal("CURRENT", reupload.Verdict, "same version, other file");

        // a real update while the old file is still listed
        var jc = Row(new InstalledMod("JContainers SE", "16495", "4.3.2", ["1"], null, 0),
            Page("16495", "4.3.4", new LiveFile(1, "JContainers SE", "4.3.2", "MAIN", Day("2026-01-01")), new LiveFile(2, "JContainers SE", "4.3.4", "MAIN", Day("2026-06-01"))));
        Assert.Equal("NEWER-SAME-NAME", jc.Verdict, "the same name with a higher version is the update");
        Assert.Equal(2L, jc.Successor!.FileId, "its successor");
        Assert.Equal("1", jc.Tier, "safe");

        // the author's UPDATE file on top of the installed one: a look by hand
        var fix = Row(new InstalledMod("Vanilla Makeup HD", "24482", "1.0.0.0", ["1"], null, 0),
            Page("24482", "1.0", new LiveFile(1, "VMHD - Humans - 2K", "1.0", "OPTIONAL", Day("2019-03-26")),
                new LiveFile(2, "VMHD - FemaleLowerEyeSocketFix - 2K", "1.0.1", "UPDATE", Day("2019-03-27"))));
        Assert.Equal("NEWER-OTHER-FILE", fix.Verdict, "a newer UPDATE file");
        Assert.Equal("Q", fix.Tier, "check by hand");
        Assert.True(fix.Why.Any(w => w.Contains("FemaleLowerEyeSocketFix")), "the reason names the file");

        // meta.ini above its stale file id: updated by hand, the page agrees
        var stale = Row(new InstalledMod("Bathtubs Basins and Beyond", "36400", "1.1.1", ["1"], null, 0),
            Page("36400", "1.1.1", new LiveFile(1, "1. Bathing in Skyrim version", "1", "MAIN", Day("2020-05-24")),
                new LiveFile(2, "3. Keep it Clean version", "1.1", "MAIN", Day("2020-05-25"))));
        Assert.Equal("CURRENT", stale.Verdict, "meta.ini's 1.1.1 is the page's version");

        // no file id: Concord can't tell which file is installed, whatever the dates say
        var noId = Row(new InstalledMod("Vanilla Hair Flow Maps", "149011", "1.0", [], null, 0),
            Page("149011", "1.1.4", new LiveFile(1, "Vanilla Hair Flow Maps", "1.0", "OPTIONAL", Day("2025-08-06")), new LiveFile(2, "Hair Specular", "1.1.4", "MAIN", Day("2026-12-19"))));
        Assert.Equal("NO-FILEID", noId.Verdict, "no file id");
        Assert.Equal("-", noId.Tier, "not an update to queue");
        Assert.True(noId.Why.Any(w => w.Contains("1.1.4") && w.Contains("can't tell")), "says what meta.ini and the page say");
    }

    [Test]
    public static void Update_mo2_version_spelling()
    {
        // MO2 (modorganizer-uibase versioninfo.cpp) writes the Nexus version into meta.ini this way
        Assert.Equal("5.0.0.0b-", UpdatePlan.Mo2Canonical("5.0.0-beta"), "a release word becomes b, the rest stays");
        Assert.Equal("1.2.0.0", UpdatePlan.Mo2Canonical("1.2"), "four numbers");
        Assert.Equal("f1.03", UpdatePlan.Mo2Canonical("1.03"), "a leading-zero decimal");
        Assert.Equal("f1.03", UpdatePlan.Mo2Canonical("f1.03"), "its own spelling stays");
        Assert.Equal("1.5.0.0b", UpdatePlan.Mo2Canonical("1.5b"), "a b right after the numbers");
        Assert.Equal("3.0.0.0a4", UpdatePlan.Mo2Canonical("v3.0.0a4"), "v prefix, alpha");
        Assert.Equal("1.0.0.0rc1", UpdatePlan.Mo2Canonical("1.0.0rc1"), "release candidate");
        Assert.Equal("d2026.10.5.0", UpdatePlan.Mo2Canonical("d2026.10.5"), "a date keeps its d");
        Assert.Equal("1.0.0.0", UpdatePlan.Mo2Canonical("d1.0"), "a d before a small number is no date");
        Assert.Equal("gdpr-1.0.0", UpdatePlan.Mo2Canonical("gdpr-1.0.0"), "no leading number: as it is");
        Assert.Equal("5.0.0.0b-", UpdatePlan.Mo2Canonical("5.0.0.0b-"), "MO2's spelling read again is itself");

        Assert.True(UpdatePlan.SameVersion("5.0.0.0b-", "5.0.0-beta"), "MO2's beta is Nexus's beta");
        Assert.True(UpdatePlan.SameVersion("2.6.8.0b", "2.6.8b"), "a trailing letter");
        Assert.True(UpdatePlan.SameVersion("f3.0331", "v3.0331"), "decimal with v");
        Assert.False(UpdatePlan.SameVersion("5.0.0.0b-", "5.0.0"), "a beta is not the release");
        Assert.Equal(0, UpdatePlan.Compare("5.0.0.0b-", "5.0.0-beta"), "the same");
        Assert.Equal(-1, UpdatePlan.Compare("5.0.0-beta", "5.0.0"), "a beta is below its release");
        Assert.Equal(1, UpdatePlan.Compare("5.0.0", "5.0.0.0b-"), "the release is above MO2's beta");
        Assert.Equal(1, UpdatePlan.Compare("2.1fix", "2.1"), "any other suffix still ranks above none");

        Assert.True(UpdatePlan.SameName("JContainers SE", "JContainers SE"), "same name");
        Assert.True(UpdatePlan.SameName("Main File 1.0", "Main_File-v1.1"), "versions and separators");
        Assert.True(UpdatePlan.SameName("FSMP", "FSMP Beta"), "a beta of the same file");
        Assert.False(UpdatePlan.SameName("Sherwood Huntress 3BA", "Sherwood Huntress BHUNP V4"), "a body variant");
        Assert.False(UpdatePlan.SameName("Capital Whiterun Skychild Patch", "Capital Windhelm Skychild Patch"), "another patch");
    }

    private static PlanRow Candidate(string changelog = "fixes")
    {
        var row = UpdatePlan.Analyze(new InstalledMod("Main Mod", "42", "1.0", ["100"], null, 0),
            Page("42", "1.1", new LiveFile(100, "Main File 1.0", "1.0", "OLD_VERSION", Day("2026-11-01")),
                new LiveFile(200, "Main File 1.1", "1.1", "MAIN", Day("2026-12-10"), Changelog: [changelog])));
        Assert.True(row.Successor != null, "the candidate has a successor");
        return row;
    }

    [Test]
    public static void Update_versions_compare_after_mo2_padding()
    {
        Assert.True(UpdatePlan.SameVersion("1.0.0.0", "1.0.0"), "trailing zeros");
        Assert.True(UpdatePlan.SameVersion("f1.00", "1.0"), "MO2's f prefix");
        Assert.False(UpdatePlan.SameVersion("2.1", "2.1fix"), "a suffix is a version of its own");
        Assert.Equal(-1, UpdatePlan.Compare("4.6", "4.7.0.0"), "older");
        Assert.Equal(1, UpdatePlan.Compare("1.0.4", "1.0.3.0"), "newer");
        Assert.Equal(1, UpdatePlan.Compare("2.1fix", "2.1"), "a suffix ranks above none");
        Assert.Null(UpdatePlan.Compare("gdpr-1.0.0", "1.18"), "no leading number");
        PlanRow Row(string installedVersion, string nextVersion)
        {
            var r = UpdatePlan.Analyze(new InstalledMod("M", "5", installedVersion, ["1"], null, 0),
                Page("5", nextVersion, new LiveFile(1, "M File", installedVersion, "OLD_VERSION", Day("2026-11-01")),
                    new LiveFile(2, "M File", nextVersion, "MAIN", Day("2026-12-10"))));
            UpdatePlan.Tier(r, [], false);
            return r;
        }
        var same = Row("1.0.0", "1.0.0.0");
        Assert.Equal("REPLACED", same.Verdict2, "the installed file was retired for one with the same name and number");
        Assert.Equal("Q", same.Tier, "it can hold something else: by hand");
        var older = Row("4.7", "4.6");
        Assert.Equal("OLDER-VERSION", older.Verdict2, "an older same-name file");
        Assert.Equal("Q", older.Tier, "by hand");
        var preview = Row("5.0.0", "5.1.0-preview-dd1fc50");
        Assert.Equal("H", preview.Tier, "a preview build is held");
    }

    [Test]
    public static void Update_tiers_come_from_redo_held_and_changelog()
    {
        var safe = Candidate();
        UpdatePlan.Tier(safe, [], hasDll: false);
        Assert.Equal("1", safe.Tier, "no redo, no risk words: safe");

        var config = Candidate();
        config.Redo.Add(new RedoHit("REDO", "Main Mod", "Main.ini: iKey = 0 again", UpdatePlan.KindOf("Main.ini: iKey = 0 again")));
        UpdatePlan.Tier(config, [], false);
        Assert.Equal("2", config.Tier, "a config redo");

        var rebuild = Candidate();
        rebuild.Redo.Add(new RedoHit("registry", "Own Patch - Main", "houseCARL forward patch", UpdatePlan.KindOf("houseCARL forward + recompile")));
        UpdatePlan.Tier(rebuild, [], true);
        Assert.Equal("3", rebuild.Tier, "a patch to rebuild");
        Assert.True(rebuild.Why.Any(w => w.Contains("DLL")), "a DLL in the folder is named");

        var held = Candidate();
        UpdatePlan.Tier(held, [new HeldItem("42", "with the USSEP chain")], false);
        Assert.Equal("H", held.Tier, "held by id");
        Assert.Equal("with the USSEP chain", held.HeldReason, "the reason");

        var go = Candidate();
        UpdatePlan.Tier(go, [new HeldItem("Main Mod", "rebuild our port", "GO-BUILD")], false);
        Assert.Equal("3", go.Tier, "a held plan's GO-BUILD is a tier-3 step, not a hold");

        var beta = Candidate("2.0 beta: experimental build");
        UpdatePlan.Tier(beta, [], false);
        Assert.Equal("H", beta.Tier, "pre-release words hold it");

        var req = Candidate("now requires Address Library 2.0");
        UpdatePlan.Tier(req, [], false);
        Assert.Equal("3", req.Tier, "a new requirement");
    }

    [Test]
    public static void Update_sources_parse_redo_registry_held_plan()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var redo = Path.Combine(dir.FullName, "REDO.md");
            File.WriteAllText(redo, "# Redo\n\n## Standing rules\n- x\n\n## Main Mod\n\n- Main.ini: iKey=0 after every update.\n\n## Main Mod (18 Dec)\n- recompile our patch\n");
            var sections = UpdatePlan.RedoSections(redo);
            Assert.Equal(2, sections["Main Mod"].Count, "a later dated section joins the folder's");
            var csv = Path.Combine(dir.FullName, "reg.csv");
            File.WriteAllText(csv, "\uFEFFpatch,for_mods,patch_type,nexus_id,link,status,found,notes\n" +
                                   "\"Patch, one\",Main Mod,config edit,42,,installed,,\"line 1\nline 2\"\n" +
                                   "Old Patch,Main Mod,esp patch,,,dropped 3 Dec,,gone\n");
            var reg = UpdatePlan.Registry(csv);
            Assert.Equal(2, reg.Count, "two rows (a quoted line break is one field)");
            Assert.Equal("Patch, one", reg[0]["patch"], "a quoted comma");
            var hits = UpdatePlan.RedoFor("Main Mod", "42", sections, reg);
            Assert.Equal(3, hits.Count, "two REDO sections + one live registry row (the dropped row is no step)");
            Assert.True(hits.Any(h => h.Kind == "rebuild"), "recompile is a rebuild step");
            var plan = Path.Combine(dir.FullName, "HELD_PLAN.md");
            File.WriteAllText(plan, "# HELD\n\n## 1. Faction Fixes 2.2 -> 3.0 (Nexus 151138): **GO**\n\n- **Changelog:** plugin removed.\n\n" +
                                    "## 2. Lodestone, IM, SM (Nexus 186084 / 181842): **GO (together)**\n- together\n\n## 5. Big Thing (77): **END SWEEP**\n- with the tools\n");
            var held = UpdatePlan.HeldPlan(plan);
            Assert.Equal(4, held.Count, "every id of every heading");
            Assert.Equal("END SWEEP", held.First(h => h.Key == "77").Verdict, "a two-word verdict");
            Assert.Contains("plugin removed", held.First(h => h.Key == "151138").Reason, "the first bullet is the reason");
            var list = Path.Combine(dir.FullName, "held.txt");
            File.WriteAllText(list, "# comment\n266\tdeferred 5 Dec\nSome Folder\twatch list\n");
            Assert.Equal(2, UpdatePlan.HeldList(list).Count, "tab lines");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void Nexus_batches_fall_back_to_one_page_at_a_time()
    {
        var asked = new List<string>();
        string? Graph(string q)
        {
            asked.Add(q);
            // a batch with the unknown page 999 fails as a whole, as Nexus does
            if (q.Contains("m999") && q.Contains("m1:")) return "{\"data\":null,\"errors\":[{\"message\":\"Mod not found\"}]}";
            if (q.Contains("m999")) return "{\"data\":{\"m999\":null},\"errors\":[{\"message\":\"Mod not found\"}]}";
            if (q.Contains("f999")) return "{\"data\":{\"f999\":null}}";
            if (q.Contains("m1:")) return "{\"data\":{\"m1\":{\"name\":\"One\",\"version\":\"2.0\",\"status\":\"published\"}}}";
            return "{\"data\":{\"f1\":[{\"fileId\":11,\"name\":\"One 2.0\",\"version\":\"2.0\",\"category\":\"MAIN\",\"date\":1796955484,\"changelogText\":[\"fix\"]}]}}";
        }
        var pages = NexusLive.Fetch(["1", "999"], Graph, changelog: true, pauseMs: 0);
        Assert.Equal(1 + 4, asked.Count, "one batch, then each page and its files on their own");
        Assert.False(pages["1"].Missing, "the known page");
        Assert.Equal("One 2.0", pages["1"].Files[0].Name, "its file");
        Assert.Equal("fix", pages["1"].Files[0].Changelog![0], "the changelog text");
        Assert.True(pages["999"].Missing, "the unknown page");
        Assert.True(asked[0].Contains("changelogText"), "changelog asked");
    }

    [Test]
    public static void Download_list_is_safest_first_and_held_apart()
    {
        var mods = new List<InstalledMod>
        {
            new("Risky", "1", "1.0", ["10"], null, 0), new("Safe", "2", "1.0", ["20"], null, 0), new("Held", "3", "1.0", ["30"], null, 0),
        };
        var pages = new Dictionary<string, LivePage>();
        foreach (var (id, f) in new[] { ("1", 10L), ("2", 20L), ("3", 30L) })
            pages[id] = Page(id, "1.1", new LiveFile(f, $"File {id} 1.0", "1.0", "OLD_VERSION", Day("2026-11-01")), new LiveFile(f + 1, $"File {id} 1.1", "1.1", "MAIN", Day("2026-12-10")));
        var redo = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase) { ["Risky"] = [("Risky", "re-merge our patch")] };
        var r = UpdatePlan.Build(mods, pages, redo, [], [new HeldItem("3", "user 8 Dec")], _ => false);
        var list = UpdatePlan.DownloadList(r, held: false);
        Assert.Equal(2, list.Count, "two to queue");
        Assert.Equal(21L, list[0]![1]!.GetValue<long>(), "the safe one first");
        Assert.Contains("[tier 3]", list[1]![2]!.GetValue<string>(), "the redo one last");
        var held = UpdatePlan.DownloadList(r, held: true);
        Assert.Equal(1, held.Count, "one held");
        Assert.Contains("user 8 Dec", held[0]![2]!.GetValue<string>(), "with its reason");
        Assert.Contains("tier 1: 1", UpdatePlan.Summary(r), "the summary counts");
        Assert.Contains("| 3 | Risky", UpdatePlan.Render(r), "the rendered table");
    }

    [Test]
    public static void Updates_plan_runs_from_a_seeded_cache()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Nexus Mod/meta.ini"] = "[General]\nmodid=42\nversion=1.0\ngameName=SkyrimSE\n[installedFiles]\n1\\modid=42\n1\\fileid=100\nsize=1\n",
            ["mods/Nexus Mod/SKSE/Plugins/NexusMod.ini"] = "[General]\nb=1\n",
        });
        var cache = new JsonObject
        {
            ["taken"] = DateTime.Now.ToString("s"),
            ["pages"] = new JsonObject
            {
                ["42"] = JsonNode.Parse(Concord.Core.Util.Json.Serialize(Page("42", "1.1",
                    new LiveFile(100, "Nexus Mod 1.0", "1.0", "OLD_VERSION", Day("2026-11-01")), new LiveFile(101, "Nexus Mod 1.1", "1.1", "MAIN", Day("2026-12-10"), Changelog: ["ini key renamed"])))),
            },
            ["changelogs"] = new JsonArray("42"),
        };
        Directory.CreateDirectory(Path.Combine(sb.Ws, "cache"));
        File.WriteAllText(Path.Combine(sb.Ws, "cache", "updates-nexus.json"), cache.ToJsonString());
        sb.Write("notes/REDO.md", "## Nexus Mod\n- NexusMod.ini: b=1 again\n");
        var (code, text) = sb.Run("updates", "plan", "--offline", "--redo-list", Path.Combine(sb.Root, "notes", "REDO.md"));
        Assert.Equal(0, code, "updates plan: " + text);
        Assert.Contains("tier 2: 1", text, "a config redo");
        var dl = JsonNode.Parse(File.ReadAllText(sb.State("download-list.json")))!.AsArray();
        Assert.Equal(101L, dl[0]![1]!.GetValue<long>(), "the download list");
        Assert.True(File.Exists(Path.Combine(sb.Ws, "decisions", "updates-sources.json")), "the redo path is remembered");
        var (code2, text2) = sb.Run("updates", "plan", "--offline");
        Assert.Equal(0, code2, "second run: " + text2);
        Assert.Contains("tier 2: 1", text2, "the remembered redo list is used");
    }

    // ---- release check ----

    private static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (n, d) in entries)
            {
                var e = z.CreateEntry(n);
                using var s = e.Open();
                s.Write(d);
            }
        return ms.ToArray();
    }

    [Test]
    public static void Release_check_finds_paths_account_and_layout()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var dll = Encoding.ASCII.GetBytes("MZ....") .Concat(Encoding.Unicode.GetBytes(@"D:\Work\tester\build\out\Plugin.pdb")).ToArray();
            var inner = Zip(("readme.txt", Encoding.ASCII.GetBytes(@"built in E:\private\tester\src")));
            var zip = Path.Combine(dir.FullName, "Plugin-1.0.zip");
            File.WriteAllBytes(zip, Zip(("Plugin/SKSE/Plugins/Plugin.dll", dll), ("Plugin/inner.zip", inner),
                ("Plugin/LICENSE", Encoding.ASCII.GetBytes("GPL ... with a Modding Exception ..."))));
            var r = ReleaseCheck.Check([zip], ReleaseCheck.DefaultTerms("tester").Append("Modding").ToList(), "tester");
            Assert.True(r.Findings.Any(f => f.Check == "privacy" && f.Severity == "error" && f.What.Contains("utf-16")), "the account in UTF-16 in the DLL");
            Assert.True(r.Findings.Any(f => f.Where.Contains("inner.zip!readme.txt") && f.Check == "local-path"), "a zip inside a zip is opened");
            Assert.True(r.Findings.Any(f => f.Check == "privacy" && f.Severity == "info" && f.What.Contains("licence text")), "licence wording told apart");
            Assert.True(r.Findings.Any(f => f.Check == "layout" && f.What.Contains("wrapper folder")), "a wrapper folder");
            Assert.True(r.Findings.Any(f => f.Check == "licence" && f.What.Contains("NOTICE")), "a DLL without NOTICE");
            Assert.True(r.PathPrefixes.Keys.Any(k => k.StartsWith(@"D:\Work", StringComparison.OrdinalIgnoreCase)), "the path prefix");
            Assert.Contains("NOT READY", ReleaseCheck.Summary(r), "verdict");

            var clean = Path.Combine(dir.FullName, "Clean-1.0.zip");
            File.WriteAllBytes(clean, Zip(("SKSE/Plugins/Clean.ini", Encoding.ASCII.GetBytes("[General]\nb=1\n")), ("LICENSE", Encoding.ASCII.GetBytes("MIT")),
                ("README.md", Encoding.ASCII.GetBytes(@"Copy to C:\path\to\Data"))));
            var c = ReleaseCheck.Check([clean], ReleaseCheck.DefaultTerms("tester"), "tester");
            Assert.False(c.Findings.Any(f => f.Severity is "error" or "warning"), "a clean package: " + string.Join("; ", c.Findings.Select(f => f.What)));
            Assert.Contains("READY", ReleaseCheck.Summary(c), "ready");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void Pe_compare_tells_a_build_stamp_from_a_code_change()
    {
        var path = typeof(UpdatePlan).Assembly.Location;
        var a = File.ReadAllBytes(path);
        var img = new PeImage(a);
        Assert.True(img.Sections.Any(s => s.Name == ".text"), "sections read");
        var stamped = (byte[])a.Clone();
        stamped[img.PeOffset + 8] ^= 0x5A; // the link time
        var same = PeCompare.Compare(a, stamped);
        Assert.Equal("SAME-CODE", same.Verdict, "only the link time differs: " + PeCompare.Render(same));
        var text = img.Sections.First(s => s.Name == ".text");
        var changed = (byte[])a.Clone();
        // a byte early in .text, among the IL method bodies: the middle of .text can land in the debug directory's data,
        // which is (rightly) not code, depending on the build (rc020b: it failed for one commit's build, passed for the next)
        // eight bytes: one alone can equal the link time's first byte (1 build in 256) and then reads as a stamp
        for (var i = 0; i < 8; i++) changed[text.RawPtr + Math.Min(0x200, text.RawSize / 2) + i] ^= 0xFF;
        var diff = PeCompare.Compare(a, changed);
        Assert.Equal("DIFFERENT-CODE", diff.Verdict, "a .text byte");
        Assert.False(diff.TextSame, ".text differs");
        Assert.True(diff.Ranges.Any(x => x.Kind == "code/data"), "the range is code");
        // MSVC's anonymous-namespace tag in an RTTI name is a build-path stamp
        var tagged = (byte[])a.Clone();
        var at = (int)(text.RawPtr + 64);
        Encoding.ASCII.GetBytes("?A0x2f14bc8d").CopyTo(tagged, at);
        var tagged2 = (byte[])tagged.Clone();
        Encoding.ASCII.GetBytes("583a8654").CopyTo(tagged2, at + 4);
        var tag = PeCompare.Compare(tagged, tagged2);
        Assert.True(tag.Ranges.All(x => x.Kind == "anon-namespace-tag"), "the tag is recognised");
    }

    /// <summary>0.2.1: a changed code byte whose old value equals the first byte of the link time was called a time stamp
    /// (one build in 256 failed the test above).</summary>
    [Test]
    public static void Pe_compare_calls_a_code_byte_that_equals_a_byte_of_the_link_time_code()
    {
        var a = File.ReadAllBytes(typeof(UpdatePlan).Assembly.Location);
        var img = new PeImage(a);
        var at = (int)img.Sections.First(s => s.Name == ".text").RawPtr + 0x200;
        a[at] = a[img.PeOffset + 8];
        a[at + 1] = (byte)~a[img.PeOffset + 9];
        var changed = (byte[])a.Clone();
        changed[at] ^= 0xFF;
        Assert.Equal("code/data", PeCompare.Compare(a, changed).Ranges.Single().Kind, "one byte is not the link time");
        // the whole link time, copied into the code, is a stamp
        var (o, n) = ((byte[])a.Clone(), (byte[])a.Clone());
        n[img.PeOffset + 8] ^= 0x5A;
        o.AsSpan(img.PeOffset + 8, 4).CopyTo(o.AsSpan(at));
        n.AsSpan(img.PeOffset + 8, 4).CopyTo(n.AsSpan(at));
        Assert.True(PeCompare.Compare(o, n).Ranges.All(x => x.Kind == "timestamp"), "the copied link time");
    }

    [Test]
    public static void Release_cli_reports_and_fails_on_errors()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var zip = Path.Combine(dir.FullName, "X-1.0.zip");
            File.WriteAllBytes(zip, Zip(("SKSE/Plugins/X.dll", Encoding.ASCII.GetBytes(@"C:\Users\someone\x.pdb"))));
            var sw = new StringWriter();
            var (o, e) = (Console.Out, Console.Error);
            Console.SetOut(sw); Console.SetError(sw);
            int code;
            try { code = Concord.Cli.Program.Dispatch(["release", "check", zip, "--account", "nobody-here", "--out", Path.Combine(dir.FullName, "r.md")]); }
            finally { Console.SetOut(o); Console.SetError(e); }
            Assert.Equal(2, code, "an error: " + sw);
            Assert.Contains("C:\\Users", sw.ToString(), "the term");
            Assert.True(File.Exists(Path.Combine(dir.FullName, "r.md")), "the report");
            var (commit, differs, problem) = ReleaseCheck.TagState(dir.FullName, "v1.0");
            Assert.True(problem != null && commit == null && differs.Count == 0, "no repo, no tag: a problem, no crash");
        }
        finally { dir.Delete(true); }
    }

    // ---- upstream ----

    [Test]
    public static void Upstream_flags_what_each_row_owes()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var pkg = Path.Combine(dir.FullName, "fix.zip");
            File.WriteAllText(pkg, "zip");
            var f = new UpstreamFile
            {
                Rows =
                [
                    new() { Id = "A1", Mod = "Mod A", NexusId = "10", Finding = "typo", FoundIn = "1.2.0", Decision = "RELEASE", Package = pkg, PackageSha256 = "00ff", Sent = "ready" },
                    new() { Id = "A2", Mod = "Mod B", NexusId = "11", Finding = "crash", FoundIn = "2.0", Permission = "ask", PermissionRead = "2026-12-18", Sent = "sent", SentOn = "2026-11-01" },
                    new() { Id = "B3", Mod = "Mod C", Finding = "old", StillPresent = "no" },
                    new() { Id = "B4", Mod = "Mod D", Finding = "done", Sent = "closed", NexusId = "10" },
                ],
            };
            var pages = new Dictionary<string, LivePage>
            {
                ["10"] = new() { ModId = "10", Version = "1.3.0", UpdatedAt = "2026-12-20T00:00:00Z" },
                ["11"] = new() { ModId = "11", Version = "2.0", UpdatedAt = "2026-12-01T00:00:00Z" },
            };
            var flags = Upstream.Flags(f, pages);
            bool Has(string id, string flag) => flags.Any(x => x.Id == id && x.Flag == flag);
            Assert.True(Has("A1", "re-check"), "the author released 1.3.0 after 1.2.0");
            Assert.True(Has("A1", "permission-unread"), "a release without a permission read");
            Assert.True(Has("A1", "package-changed"), "the package's sha256 changed");
            Assert.True(Has("A1", "to-send"), "ready, not sent");
            Assert.False(Has("A2", "re-check"), "same version");
            Assert.True(Has("A2", "no-answer"), "sent long ago, no answer");
            Assert.True(Has("B3", "fixed-upstream"), "fixed upstream");
            Assert.False(flags.Any(x => x.Id == "B4"), "a closed row owes nothing");
            Assert.Null(Upstream.Set(f.Rows[0], "sent", "sent"), "a known state");
            Assert.True(f.Rows[0].SentOn != null, "sent-on filled");
            Assert.True(Upstream.Set(f.Rows[0], "sent", "maybe") != null, "an unknown state is refused");
            Assert.True(Upstream.Set(f.Rows[0], "colour", "x") != null, "an unknown field is refused");
            var into = new UpstreamFile { Rows = [new() { Id = "A1", Mod = "Mod A", Finding = "typo", Sent = "sent" }] };
            var (added, filled) = Upstream.Import(into, f);
            Assert.Equal(3, added, "three new rows");
            Assert.True(filled > 0 && into.Rows[0].Sent == "sent" && into.Rows[0].NexusId == "10", "own answers win, empty fields filled");
            Assert.Contains("| A1 |", Upstream.Render(f, flags, null), "rendered");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void Upstream_cli_add_set_status()
    {
        using var sb = new Sandbox();
        var (c1, t1) = sb.Run("upstream", "add", "X1", "--mod", "Some Mod", "--finding", "a typo in line 3", "nexus=123", "found-in=1.0");
        Assert.Equal(0, c1, "add: " + t1);
        var (c2, t2) = sb.Run("upstream", "set", "X1", "sent=ready", "permission=yes with credit", "permission-read=2026-12-18");
        Assert.Equal(0, c2, "set: " + t2);
        var (c3, t3) = sb.Run("upstream", "status");
        Assert.Equal(0, c3, "status: " + t3);
        Assert.Contains("X1 to-send", t3, "owed");
        Assert.True(File.Exists(sb.State("upstream.md")), "the page");
        var (c4, t4) = sb.Run("upstream", "set", "X1", "sent=nope");
        Assert.Equal(1, c4, "a bad state fails: " + t4);
        var seed = Path.Combine(sb.Root, "seed.json");
        File.WriteAllText(seed, Concord.Core.Util.Json.Serialize(new UpstreamFile { Rows = [new() { Id = "X2", Mod = "Other", Finding = "f" }] }));
        var (c5, t5) = sb.Run("upstream", "import", seed);
        Assert.Equal(0, c5, "import: " + t5);
        Assert.Contains("1 new row", t5, "imported");
    }

    // ---- skyrimnet budget ----

    private const string Log =
        "[2026-12-18 17:00:08.242] [action_evaluation] Generate request [req_1]:\n" +
        "{\"model\":\"m\",\"messages\":[{\"role\":\"system\",\"content\":\"## Lydia's Character Profile\\nLydia is a housecarl.\\n## Empty Block\\n## Rules\\nBe brief.\\nNo lists.\"}," +
        "{\"role\":\"user\",\"content\":\"# Scene\\nLydia stands in 3 rooms of the old keep by the river, near the gate.\\n# Options\\n1. wait\\n2. walk to the gate\\n3. ask the guard\"}]}\n" +
        "[2026-12-18 17:00:09.000] [action_evaluation] Generate request [req_2]:\n" +
        "{\"model\":\"m\",\"messages\":[{\"role\":\"system\",\"content\":\"## Borri's Character Profile\nBorri is a guard.\n## Rules\nBe brief.\"},{\"role\":\"user\",\"content\":\"# Scene\\nBorri stands in 12 rooms of the old keep by the river, near the gate.\"}]}\n" +
        "[2026-12-18 17:01:00.503] [] GenerateStreaming request [req_3]:\n" +
        "{\"messages\":[{\"role\":\"system\",\"content\":\"## World\\nA cold land.\"},{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Hi\"}]}]}\n" +
        "[2026-12-18 17:01:01.000] [memory] Generate request [req_4]:\n" +
        "not json at all\n";

    [Test]
    public static void Budget_reads_requests_sections_and_names_only()
    {
        var r = SnBudget.Read(new StringReader(Log), 2, "test.log");
        Assert.Equal(3, r.Requests, "three readable requests (one with raw line breaks in a string)");
        var ae = r.Categories.First(c => c.Category == "action_evaluation");
        Assert.Equal(2, ae.Calls, "two action_evaluation calls");
        Assert.Equal(1, r.Categories.First(c => c.Category == "memory").ParseFailed, "the unreadable body is counted");
        Assert.True(r.Categories.Any(c => c.Category == "(dialogue)" && c.Kind == "GenerateStreaming"), "the untagged category");
        var profile = ae.Blocks.FirstOrDefault(b => b.Header == "<NPC>'s Character Profile");
        Assert.True(profile != null && profile.Renders == 2, "the speaker's name is normalised, both renders count");
        Assert.Equal(1, ae.Blocks.First(b => b.Header == "Empty Block").Empty, "an empty section");
        Assert.True(ae.Blocks.Any(b => b.Slot == "FINAL" && b.Header == "Scene"), "the final message's sections");
        var md = SnBudget.Render(r);
        Assert.False(md.Contains("housecarl") || md.Contains("Be brief"), "no prompt text in the report");
        Assert.Contains("action_evaluation", SnBudget.Summary(r), "summary");
        Assert.Equal("{\"a\":\"x\\ny\"}", SnBudget.EscapeControls("{\"a\":\"x\ny\"}"), "a raw line break in a string is escaped");
    }

    [Test]
    public static void Budget_cli_with_a_log_and_the_content_library()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Pack A/SKSE/Plugins/SkyrimNet/external/pack_a/manifest.json"] = "{\"id\":\"pack_a\",\"title\":\"A\"}",
            ["mods/Pack A/SKSE/Plugins/SkyrimNet/external/pack_a/prompts/submodules/system_head/0100_rules.prompt"] = "## Rules\nx\n",
            ["mods/Pack B/SKSE/Plugins/SkyrimNet/external/pack_b/manifest.json"] = "{\"id\":\"pack_b\",\"title\":\"B\"}",
            ["mods/Pack B/SKSE/Plugins/SkyrimNet/external/pack_b/prompts/submodules/system_head/0100_rules.prompt"] = "## Rules\nyy\n",
        });
        sb.Write("logs/openrouter_input.log", Log);
        var (code, text) = sb.Run("skyrimnet", "budget", "--log", Path.Combine(sb.Root, "logs", "openrouter_input.log"));
        Assert.Equal(0, code, "budget: " + text);
        var md = File.ReadAllText(Path.Combine(sb.Ws, "state", "skyrimnet", "budget.md"));
        Assert.Contains("submodules/system_head/0100_rules.prompt", md, "a template two packs ship");
        Assert.Contains("system_head", md, "the submodule sizes");
    }

    // ---- papyrus lint ----

    private static byte[] FakePex(params string[] strings)
    {
        var b = new List<byte> { 0xFA, 0x57, 0xC0, 0xDE, 3, 2, 0, 1 };
        b.AddRange(new byte[8]);
        foreach (var s in new[] { "x.psc", "user", "machine" }) { b.Add(0); b.Add((byte)s.Length); b.AddRange(Encoding.ASCII.GetBytes(s)); }
        b.Add((byte)(strings.Length >> 8)); b.Add((byte)strings.Length);
        foreach (var s in strings) { var d = Encoding.ASCII.GetBytes(s); b.Add((byte)(d.Length >> 8)); b.Add((byte)d.Length); b.AddRange(d); }
        return b.ToArray();
    }

    [Test]
    public static void Lint_reads_the_pex_string_table_and_call_patterns()
    {
        var pex = FakePex("Name", new string('x', 5000), "short");
        Assert.Equal(3, PapyrusLint.StringLengths(pex)!.Count, "three strings");
        var s = new PexScript { Name = "T" };
        s.Calls.Add(new PexCall("method", null, "RegisterForUpdate", "self", null, "OnInit", [new PexValue("float", 5.0f)]));
        s.Calls.Add(new PexCall("method", null, "RegisterForSingleUpdate", "self", null, "OnUpdate", [new PexValue("float", 0.25f)]));
        s.Calls.Add(new PexCall("static", "Utility", "Wait", null, null, "OnUpdate", [new PexValue("float", 1.0f)]));
        s.Calls.Add(new PexCall("static", "Utility", "Wait", null, null, "DoWork", [new PexValue("float", 1.0f)]));
        var f = PapyrusLint.CheckPex("Mod", "T", pex, s, 3800).ToList();
        Assert.True(f.Any(x => x.Rule == "long-string" && x.Severity == "error"), "the 5000-byte string");
        Assert.True(f.Any(x => x.Rule == "repeating-update"), "a repeating update");
        Assert.True(f.Any(x => x.Rule == "fast-poll" && x.Severity == "warning"), "a quarter-second poll in OnUpdate");
        Assert.Equal(1, f.Count(x => x.Rule == "wait-in-update"), "a Wait in OnUpdate only");
        Assert.Null(PapyrusLint.StringLengths(Encoding.ASCII.GetBytes("not a pex at all, really")), "not a pex");
    }

    [Test]
    public static void Lint_reads_sources_for_loops_and_long_strings()
    {
        var psc = "Scriptname T extends Quest\n{" + new string('d', 4000) + "}\n" +
                  "Function Native1() native global\n" +
                  "Event OnUpdate()\n  int i = 0 ; a comment with Utility.Wait(1.0)\n  While i < 10\n    Utility.Wait(0.5)\n    Actor a = Game.FindClosestActor(0.0, 0.0, 0.0, 100.0)\n    i += 1\n  EndWhile\nEndEvent\n" +
                  "Function Work()\n  While !Done\n    Wait(1.0)\n  EndWhile\n  string s = \"" + new string('y', 4000) + "\"\nEndFunction\n" +
                  ";/ a block comment\nWhile x\nUtility.Wait(1)\nEndWhile /;\n";
        var f = PapyrusLint.CheckPsc("Mod", "T", psc, 3800).ToList();
        Assert.Equal(2, f.Count(x => x.Rule == "long-string-src"), "the doc comment and the literal");
        Assert.Equal(1, f.Count(x => x.Rule == "wait-loop" && x.Severity == "warning"), "a waiting loop in OnUpdate");
        Assert.Equal(1, f.Count(x => x.Rule == "wait-loop" && x.Severity == "note"), "a waiting loop elsewhere is a note");
        Assert.Equal(1, f.Count(x => x.Rule == "scan-in-update"), "a scan in an OnUpdate loop");
        Assert.True(f.All(x => !x.Where.Contains("line 19") && !x.Where.Contains("line 20")), "a block comment is not code");
    }

    [Test]
    public static void Lint_cli_over_the_sandbox()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Script Mod/Source/Scripts/PollQuest.psc"] = "Scriptname PollQuest extends Quest\nEvent OnUpdate()\n  While true\n    Utility.Wait(0.1)\n  EndWhile\nEndEvent\n",
        });
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", "Script Mod", "Scripts", "LongOne.pex").Also(p => Directory.CreateDirectory(Path.GetDirectoryName(p)!)), FakePex("LongOne", new string('z', 4100)));
        var (code, text) = sb.Run("papyrus", "lint", "--no-pitfalls");
        Assert.Equal(0, code, "papyrus lint: " + text);
        Assert.Contains("wait-loop", text, "the loop");
        Assert.Contains("long-string", text, "the long string");
        Assert.True(File.Exists(sb.State("papyrus-lint.md")), "the page");
        var (code2, _) = sb.Run("papyrus");
        Assert.True(code2 is 0 or 1, "plain 'papyrus' still runs the log triage");
    }

    private static string Also(this string s, Action<string> a) { a(s); return s; }

    // ---- assets ----

    internal static byte[] Dds(int w, int h, int mips, string fourCc = "DXT1", int rgbBits = 0, int dxgi = -1, int r = 0, int g = 0, int b = 0)
    {
        var d = new byte[dxgi >= 0 ? 148 : 128];
        Encoding.ASCII.GetBytes("DDS ").CopyTo(d, 0);
        BitConverter.GetBytes(124).CopyTo(d, 4);
        BitConverter.GetBytes(h).CopyTo(d, 12);
        BitConverter.GetBytes(w).CopyTo(d, 16);
        BitConverter.GetBytes(mips).CopyTo(d, 28);
        if (rgbBits > 0)
        {
            BitConverter.GetBytes(0x40 | (rgbBits == 32 ? 0x1 : 0)).CopyTo(d, 80);
            BitConverter.GetBytes(rgbBits).CopyTo(d, 88);
            BitConverter.GetBytes(r).CopyTo(d, 92); BitConverter.GetBytes(g).CopyTo(d, 96); BitConverter.GetBytes(b).CopyTo(d, 100);
        }
        else
        {
            BitConverter.GetBytes(0x4).CopyTo(d, 80);
            Encoding.ASCII.GetBytes(dxgi >= 0 ? "DX10" : fourCc).CopyTo(d, 84);
            if (dxgi >= 0) BitConverter.GetBytes(dxgi).CopyTo(d, 128);
        }
        return d;
    }

    [Test]
    public static void Dds_headers_and_vram()
    {
        var bc1 = AssetBudget.ReadDds(Dds(2048, 2048, 12))!;
        Assert.Equal("BC1", bc1.Format, "DXT1");
        Assert.Equal(2048L * 2048 / 2 * 4 / 3, AssetBudget.Vram(bc1), "half a byte a pixel, a third more for mips");
        var bc7 = AssetBudget.ReadDds(Dds(1024, 512, 1, dxgi: 98))!;
        Assert.Equal("BC7", bc7.Format, "DX10 BC7");
        Assert.Equal(1024L * 512, AssetBudget.Vram(bc7), "one byte a pixel, no mips");
        var raw = AssetBudget.ReadDds(Dds(1024, 1024, 1, rgbBits: 32))!;
        Assert.Equal("B8G8R8A8", raw.Format, "uncompressed");
        var r565 = AssetBudget.ReadDds(Dds(256, 256, 1, rgbBits: 16, r: 0xF800, g: 0x07E0, b: 0x1F))!;
        Assert.True(r565.Unsupported && r565.Format == "R5G6B5", "R5G6B5 is not supported on SSE");
        Assert.Null(AssetBudget.ReadDds(new byte[200]), "not a DDS");
    }

    [Test]
    public static void Assets_cli_counts_winners()
    {
        // as long as its header says: Concord counts a file that ends earlier as damaged
        static void Whole(string file, byte[] head, long picture)
        {
            using var f = File.Create(file);
            f.Write(head);
            f.SetLength(head.Length + picture);
        }
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Tex Mod/meshes/rock.nif"] = "nif",
            ["mods/Tex Mod/textures/rock.dds"] = "placeholder",
            ["mods/Tex Over/textures/rock.dds"] = "placeholder",
        });
        Whole(Path.Combine(sb.Root, "mods", "Tex Mod", "textures", "rock.dds"), Dds(4096, 4096, 1, rgbBits: 32), 4096L * 4096 * 4);
        Whole(Path.Combine(sb.Root, "mods", "Tex Over", "textures", "rock.dds"), Dds(512, 512, 10), 512L * 512 / 2 * 4 / 3);
        Whole(Path.Combine(sb.Root, "mods", "Tex Mod", "textures", "odd.dds"), Dds(1000, 1000, 1), 1000L * 1000 / 2);
        var (code, text) = sb.Run("assets");
        Assert.Equal(0, code, "assets: " + text);
        var r = Concord.Core.Util.Json.Read<AssetReport>(sb.State("assets-budget.json"))!;
        Assert.Equal(2, r.Textures, "two winning textures (the overridden one is not counted)");
        Assert.Equal(0, r.Unreadable, "both are whole: " + string.Join(", ", r.Broken));
        Assert.Equal(1, r.Meshes, "one mesh");
        var winner = r.Largest.First(t => t.Path == "textures/rock.dds");
        Assert.True(winner.Width == 4096, "the higher-priority copy wins: " + string.Join(", ", r.Mods.Select(m => m.Mod)));
        Assert.True(r.Warnings.Any(w => w.Contains("uncompressed")), "the uncompressed colour map");
        Assert.True(r.Warnings.Any(w => w.Contains("not a power of two")), "1000x1000");
        Assert.True(r.Warnings.Any(w => w.Contains("without mipmaps")), "no mips");
    }

    // ---- deploy check / guard ----

    [Test]
    public static void Deploy_check_reads_lists_and_live_files()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var live = Directory.CreateDirectory(Path.Combine(dir.FullName, "Live Mod")).FullName;
            Directory.CreateDirectory(Path.Combine(live, "Scripts"));
            File.WriteAllText(Path.Combine(live, "Scripts", "A.pex"), "new A");
            File.WriteAllText(Path.Combine(live, "Scripts", "B.pex"), "old B");
            File.WriteAllText(Path.Combine(live, "Scripts", "C.pex"), "someone else's C");
            string H(string t) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(t))).ToLowerInvariant();
            var list = Path.Combine(dir.FullName, "DEPLOY.md");
            File.WriteAllText(list,
                $"# deploy\n\nLive mod: {live.Replace('\\', '/')}. Built on the live tree.\n\n| File (in the mod) | live sha256 | new sha256 |\n|---|---|---|\n" +
                $"| Scripts/A.pex | {H("old A")} | {H("new A")} |\n| Scripts/B.pex | {H("old B")} | {H("new B")} |\n| Scripts/C.pex | {H("old C")} | {H("new C")} |\n" +
                $"| Scripts/D.pex | {H("old D")} | {H("new D")} |\n" +
                $"  Scripts/E.pex   new  {H("new E")} (12)\n" +
                $"  Scripts/A.pex new={H("new A")} old={H("old A")}\n");
            var r = DeployCheck.Check(list, null);
            Assert.Equal(live.Replace('\\', '/'), r.Root, "the live root from the list");
            string S(int i) => r.Items[i].State;
            Assert.Equal(6, r.Items.Count, "six lines");
            Assert.Equal("DEPLOYED", S(0), "A");
            Assert.Equal("NOT-YET", S(1), "B");
            Assert.Equal("CHANGED-SINCE", S(2), "C");
            Assert.Equal("MISSING", S(3), "D");
            Assert.Equal("NOT-YET", S(4), "a new file not there yet");
            Assert.Equal("DEPLOYED", S(5), "labels decide the order (new= before old=)");
            Assert.Contains("LOOK FIRST", DeployCheck.Summary(r), "verdict");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void Mo2_guard_only_checks()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var prof = Directory.CreateDirectory(Path.Combine(dir.FullName, "profile")).FullName;
            File.WriteAllText(Path.Combine(prof, "plugins.txt"), "# comment\n*A.esp\n*B.esp\nC.esp\n");
            File.WriteAllText(Path.Combine(prof, "modlist.txt"), "+A\n+B\n-C\n+Sep_separator\n");
            var before = Directory.GetFiles(prof).Length;
            var none = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var r = Mo2WriteGuard.Check(prof, null, null, 2, TimeSpan.FromHours(24), none);
            Assert.False(r.Safe, "no backup yet");
            Assert.Equal(2, r.Ticked, "ticked");
            Assert.Equal(2, r.ModsEnabled, "enabled mods without separators");
            File.WriteAllText(Path.Combine(prof, "plugins.txt.2026_12_18.bak"), "*A.esp\n");
            var ok = Mo2WriteGuard.Check(prof, Path.Combine(dir.FullName, "MO2_WRITE.lock"), null, 2, TimeSpan.FromHours(24), none);
            Assert.True(ok.Safe, "free lock, backup, enough ticked: " + Mo2WriteGuard.Render(ok));
            File.WriteAllText(Path.Combine(dir.FullName, "MO2_WRITE.lock"), "lane x 21:00");
            var locked = Mo2WriteGuard.Check(prof, Path.Combine(dir.FullName, "MO2_WRITE.lock"), null, 3, TimeSpan.FromHours(24), new HashSet<string> { "SkyrimSE", "ModOrganizer" });
            Assert.False(locked.Safe, "lock held, game running, MO2 running, too few ticked");
            Assert.Equal(4, locked.Checks.Count(c => !c.Ok), "four reasons: " + Mo2WriteGuard.Render(locked));
            Assert.Equal(before + 1, Directory.GetFiles(prof).Length, "the guard wrote nothing (only the test's backup file is new)");
        }
        finally { dir.Delete(true); }
    }

    // ---- Grok's b3 review (19 Dec, lane concordgrokfix1219) ----

    [Test]
    public static void Rebuild_words_in_every_form_and_config_notes_stay_config()
    {
        foreach (var t in new[] { "rebuilt the patch", "recompiled ABC_Foo", "regenerated the LOD", "regenerate FaceGen", "re-running Synthesis", "merged into the merge patch" })
            Assert.Equal("rebuild", UpdatePlan.KindOf(t), $"'{t}' is a rebuild");
        foreach (var t in new[] { "merge the new .ini settings", "port your MCM preset", "forward the config values" })
            Assert.Equal("config", UpdatePlan.KindOf(t), $"'{t}' is a config step (port / merge next to config words)");
        Assert.Equal("rebuild", UpdatePlan.KindOf("port the patch to 1.2"), "port without config words is a rebuild");
        Assert.Equal("note", UpdatePlan.KindOf("version 1.2 = 5 fixes"), "any 'x = 5' is no config");
        Assert.Equal("config", UpdatePlan.KindOf("Skyrim.ini: fFoo = 2"), "an INI key is");
    }

    [Test]
    public static void Go_wins_over_pre_release_words_and_fixed_broken_is_no_hold()
    {
        var go = Candidate("2.0 beta");
        UpdatePlan.Tier(go, [new HeldItem("Main Mod", "tested on the beta", "GO")], false);
        Assert.Equal("1", go.Tier, "a held entry cleared as GO is not held again by a pre-release word");
        Assert.True(go.Why.Any(w => w.Contains("cleared it as GO")), "the word is a reason");
        var build = Candidate("experimental");
        UpdatePlan.Tier(build, [new HeldItem("Main Mod", "rebuild our port", "GO-BUILD")], false);
        Assert.Equal("3", build.Tier, "GO-BUILD stays tier 3");
        var fixedBroken = Candidate("fixed broken textures; fixed a broken build script");
        UpdatePlan.Tier(fixedBroken, [], false);
        Assert.Equal("1", fixedBroken.Tier, "'fixed broken X' is no pre-release");
        var broken = Candidate("this upload is a broken build, use 1.0");
        UpdatePlan.Tier(broken, [], false);
        Assert.Equal("H", broken.Tier, "a broken build still holds it");
    }

    [Test]
    public static void Release_check_warns_on_local_roots_and_matches_the_account_as_a_word()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var dll = Path.Combine(dir.FullName, "Plugin.dll");
            // NUL between the strings, as in a real DLL (a path may hold spaces, so one line would read as one path)
            File.WriteAllBytes(dll, Encoding.ASCII.GetBytes("MZ..\0" + @"D:\Mods\lane\build\Plugin.pdb" + "\0" + @"W:\out\x64\Plugin.obj" + "\0bob\0"));
            var readme = Path.Combine(dir.FullName, "README.md");
            File.WriteAllBytes(readme, Encoding.ASCII.GetBytes(@"Install to C:\Games\Skyrim Special Edition\Data. The bobcat and kabob are no account."));
            var r = ReleaseCheck.Check([dll, readme], ReleaseCheck.DefaultTerms("bob"), "bob");
            Assert.True(r.Findings.Any(f => f.Check == "local-path" && f.Severity == "warning" && f.What.Contains(@"D:\Mods")), "a local root is a warning, not a note");
            Assert.True(r.Findings.Any(f => f.Check == "local-path" && f.Severity == "warning" && f.What.Contains(@"W:\out")), "so is a build folder");
            Assert.True(r.Findings.Any(f => f.Check == "local-path" && f.Severity == "info" && f.What.Contains(@"C:\Games")),
                "a game install example stays a note: " + string.Join(" ## ", r.Findings.Select(f => f.Severity + " " + f.What)));
            Assert.Equal(1, r.Findings.Count(f => f.Check == "privacy" && f.Severity == "error"), "the account once, as a word (not in bobcat / kabob): " +
                string.Join("; ", r.Findings.Where(f => f.Check == "privacy").Select(f => f.What)));
            Assert.True(ReleaseCheck.WordAt(Encoding.Unicode.GetBytes(" bob "), 2, 6, 2) && !ReleaseCheck.WordAt(Encoding.Unicode.GetBytes("bobcat"), 0, 6, 2), "UTF-16 words");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void Upstream_decisions_are_a_value_list_and_ask_first_owes_the_authors_yes()
    {
        var row = new UpstreamRow { Id = "A4", Mod = "Diverse NPC Heights", Finding = "line 2199", Decision = "RELEASE" };
        Assert.True(Upstream.Set(row, "decision", "ship it") != null, "any other text is refused");
        Assert.Equal("RELEASE", row.Decision, "and changes nothing");
        Assert.Null(Upstream.Set(row, "decision", "ask-first"), "a listed value, any case");
        Assert.Equal("ASK-FIRST", row.Decision, "stored as listed");
        var held = new UpstreamRow { Id = "A2", Mod = "M", Finding = "f", Decision = "HOLD-RELEASE" };
        var flags = Upstream.Flags(new UpstreamFile { Rows = [row, held] });
        Assert.True(flags.Any(f => f.Id == "A4" && f.Flag == "author-yes-owed"), "ask first: the author's yes is owed");
        Assert.True(flags.Any(f => f.Id == "A4" && f.Flag == "permission-unread"), "a planned release without a permission read");
        Assert.False(flags.Any(f => f.Id == "A2" && f.Flag == "permission-unread"), "a held release is no planned one");
    }
}
