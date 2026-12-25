using System.Text.RegularExpressions;
using Concord.Core.Mo2;
using Concord.Core.Steward.PatchSearch;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>0.2.3 "Find patches": this PC first, then Nexus with made-up answers; what is sure, what is doubtful, and who
/// has to say yes before anything is asked. No request leaves the PC here.</summary>
public static class FindPatchesTests
{
    // ---------- names ----------

    [Test]
    public static void A_mod_is_found_under_the_ways_patches_write_its_name()
    {
        var jk = new PatchNames("JK's Skyrim");
        Assert.Equal(Named.Full, jk.In("Lux - JKs Skyrim patch"), "without the apostrophe");
        Assert.Equal(Named.Full, jk.In("Lux_JKsSkyrim_Patch"), "in one word");
        Assert.Equal(Named.Short, jk.In("Lux JK patch"), "JK alone can be JK's Interiors");
        Assert.Equal(Named.No, jk.In("Lux - Skyrim patch"), "Skyrim alone names nothing");
        var lotd = new PatchNames("Legacy of the Dragonborn SSE");
        Assert.Equal(Named.Short, lotd.In("Glass Weapons - LOTD Patch"), "initials");
        Assert.Equal(Named.Full, lotd.In("Glass Weapons - Legacy of the Dragonborn Patch"), "the whole name");
    }

    [Test]
    public static void A_longer_name_of_another_mod_does_not_name_the_shorter_one()
    {
        var lux = new PatchNames("Lux");
        lux.AddOther("Lux Orbis");
        lux.AddOther("Lux Patch Hub");
        Assert.Equal(Named.No, lux.In("Lux Orbis - Embers patch"), "Lux Orbis is its own mod");
        Assert.Equal(Named.Full, lux.In("Lux and Lux Orbis - Embers patch"), "both are named");
        Assert.Equal(Named.Full, lux.In("Lux Patch Hub"), "a hub for Lux names Lux");
        Assert.True(!new PatchNames("Lux").In("Deluxe Inn").Equals(Named.Full), "part of a word is no name");
    }

    [Test]
    public static void Translations_are_seen()
    {
        foreach (var t in new[] { "Embers XD RU", "Embers XD CHS", "Lux Patch - Turkish Translation", "Lux Patch (FR)" })
            Assert.True(PatchNames.SaysTranslation(t), t);
        foreach (var t in new[] { "Embers XD - Patch - Lux", "Lux - Frostfall Patch" }) Assert.True(!PatchNames.SaysTranslation(t), t);
    }

    // ---------- a list with two mods, and a Nexus of our own ----------

    private const string Lamp = "Lamp Glow", Inn = "Quiet Inns";

    private static string Meta(int id, int file = 0, string version = "1.0") =>
        $"[General]\ngameName=SkyrimSE\nmodid={id}\nversion={version}\n" + (file > 0 ? $"[installedFiles]\n1\\modid={id}\n1\\fileid={file}\n" : "");

    private static Dictionary<string, string> TwoMods() => new()
    {
        [$"mods/{Lamp}/meta.ini"] = Meta(501), [$"mods/{Inn}/meta.ini"] = Meta(502), ["mods/Other Thing/meta.ini"] = Meta(503),
    };

    private static void Put(Sandbox s, string mod, string plugin, params string[] masters)
    {
        Directory.CreateDirectory(Path.Combine(s.Root, "mods", mod));
        File.WriteAllBytes(Path.Combine(s.Root, "mods", mod, plugin), EslifierTests.Plugin(masters, []));
    }

    private sealed class FakePage(string name, long[]? needs = null, params string[] files)
    {
        public string Json(string id) => $"\"m{id}\":{{\"name\":\"{name}\",\"author\":\"Someone\",\"status\":\"{Status}\",\"uploader\":{{\"name\":\"Someone\"}},\"modRequirements\":" +
            $"{{\"nexusRequirements\":{{\"nodes\":[{string.Join(",", (needs ?? []).Select(n => $"{{\"modId\":\"{n}\",\"gameId\":\"1704\"}}"))}]}}}}}},\"f{id}\":[{string.Join(",", files)}]";
        public string Status = "published";
        public string Name => name;
        public long[] Needs => needs ?? [];
    }

    private static string File_(long id, string name, string category = "MAIN", long date = 1700000000, string about = "") =>
        $"{{\"fileId\":{id},\"name\":\"{name}\",\"version\":\"1.0\",\"category\":\"{category}\",\"date\":{date},\"size\":12,\"description\":\"{about}\"}}";

    private sealed class FakeNexus
    {
        public readonly Dictionary<long, FakePage> Pages = new()
        {
            [501] = new(Lamp, null, File_(5010, Lamp)), [502] = new(Inn, null, File_(5020, Inn)),
        };
        public readonly List<(long Mod, long File, string Path)> Inside = [];
        public readonly List<string> Sent = [];
        public int SilentAfter = int.MaxValue;

        public string? Answer(string q)
        {
            Sent.Add(q);
            if (Sent.Count > SilentAfter) return null;
            var parts = new List<string>();
            foreach (Match m in Regex.Matches(q, @"\bm(\d+):mod\("))
            {
                var id = m.Groups[1].Value;
                if (!Pages.TryGetValue(long.Parse(id), out var p))
                    return $"{{\"errors\":[{{\"message\":\"Mod not found\",\"path\":[\"m{id}\"]}}],\"data\":null}}";
                parts.Add(p.Json(id));
            }
            foreach (Match m in Regex.Matches(q, @"\bd(\d+)_(\d+):"))
            {
                var rows = m.Groups[2].Value == "0" ? Pages.Where(p => p.Value.Needs.Contains(long.Parse(m.Groups[1].Value))).ToList() : [];
                parts.Add($"\"{m.Value[..^1]}\":{{\"modRequirements\":{{\"modsRequiringThisMod\":{{\"totalCount\":{rows.Count},\"nodes\":[" +
                    string.Join(",", rows.Select(p => $"{{\"modId\":\"{p.Key}\",\"modName\":\"{p.Value.Name}\",\"gameId\":\"1704\"}}")) + "]}}}");
            }
            foreach (Match m in Regex.Matches(q, @"\b(o\d+|n\d+_\d+):mods\("))
            {
                var both = m.Value.StartsWith('n') ? Pages.Where(p => p.Value.Name.Contains("Lamp") && p.Value.Name.Contains("Inn")).ToList() : [];
                parts.Add($"\"{m.Groups[1].Value}\":{{\"totalCount\":{both.Count},\"nodes\":[{string.Join(",", both.Select(p => $"{{\"modId\":{p.Key},\"name\":\"{p.Value.Name}\"}}"))}]}}");
            }
            foreach (Match m in Regex.Matches(q, @"\b(c\d+_\d+|i(\d+)_\d+):modFileContents\("))
            {
                var hits = Inside.Where(h => m.Groups[2].Value == "" || h.Mod == long.Parse(m.Groups[2].Value)).ToList();
                parts.Add($"\"{m.Groups[1].Value}\":{{\"totalCount\":{hits.Count},\"nodes\":[{string.Join(",", hits.Select(h => $"{{\"modId\":{h.Mod},\"fileId\":{h.File},\"filePath\":\"{h.Path}\"}}"))}]}}");
            }
            return "{\"data\":{" + string.Join(",", parts) + "}}";
        }
    }

    private static void With(Action<Sandbox, FakeNexus> body, Dictionary<string, string>? mods = null, string? internet = null, bool? answer = null)
    {
        var was = (Concord.Cli.Program.PatchesFindNexus, Concord.Cli.Program.PatchesFindWait, Concord.Cli.Program.PatchesFindAsk, Offline.WindowSettingsPath,
            Environment.GetEnvironmentVariable("CONCORD_OFFLINE"));
        var settings = Path.Combine(Path.GetTempPath(), $"concord-findpatches-{Guid.NewGuid():N}.json");
        var nexus = new FakeNexus();
        try
        {
            if (internet != null) File.WriteAllText(settings, $"{{\"internet\":\"{internet}\"}}");
            Offline.WindowSettingsPath = settings;
            (Concord.Cli.Program.PatchesFindNexus, Concord.Cli.Program.PatchesFindWait, Concord.Cli.Program.PatchesFindAsk) = (nexus.Answer, _ => { }, _ => answer);
            using var s = Quiet(mods ?? TwoMods());
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
            body(s, nexus);
        }
        finally
        {
            (Concord.Cli.Program.PatchesFindNexus, Concord.Cli.Program.PatchesFindWait, Concord.Cli.Program.PatchesFindAsk, Offline.WindowSettingsPath, var off) = was;
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", off);
            File.Delete(settings);
        }
    }

    /// <summary>A sandbox runs extract, which would ask the real Nexus about mods that have a page number.</summary>
    private static Sandbox Quiet(Dictionary<string, string> mods)
    {
        var was = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        try { return new Sandbox(mods); }
        finally { Environment.SetEnvironmentVariable("CONCORD_OFFLINE", was); }
    }

    private static FindPatchesReport Find(Sandbox s, params string[] more)
    {
        var (code, text) = s.Run(["patches", "find", Lamp, Inn, .. more]);
        Assert.Equal(0, code, text);
        return Assert.NotNull(Json.Read<FindPatchesReport>(s.State("find-patches.json")), "find-patches.json");
    }

    // ---------- this PC ----------

    [Test]
    public static void A_patch_that_is_there_but_turned_off_comes_first_and_needs_no_download() => With((s, nexus) =>
    {
        Put(s, Lamp, "Lamp.esp", "Skyrim.esm");
        Put(s, Inn, "Inns.esp", "Skyrim.esm");
        Put(s, "My Glue", "Glue.esp", "Skyrim.esm", "Lamp.esp", "Inns.esp");
        s.Write("profiles/Test/modlist.txt", $"-My Glue\n+{Lamp}\n+{Inn}\n");
        s.Write("profiles/Test/plugins.txt", "*Lamp.esp\n*Inns.esp\n");
        nexus.Pages[600] = new("Lamp Glow - Quiet Inns Patch", [501, 502], File_(6000, "Lamp Glow - Quiet Inns Patch"));
        var r = Find(s, "--online");
        Assert.Equal("pc,nexus", string.Join(",", r.Found.Select(f => f.Where)), "the order");
        Assert.Equal("off", r.Found[0].State, "turned off");
        Assert.Contains("turned off in Mod Organizer. Nothing to download", r.Found[0].StateSay, "what to do");
        Assert.Contains("Glue.esp needs plugins of both mods", r.Found[0].Why, "the reason");
        Assert.Equal("sure", r.Found[1].Sure, "named after both and needs both");
        Assert.Equal("https://www.nexusmods.com/skyrimspecialedition/mods/600?tab=files&file_id=6000", r.Found[1].Page, "the exact file");
    });

    [Test]
    public static void A_download_that_was_never_installed_is_found() => With((s, _) =>
    {
        s.Write("downloads/Lamp Glow - Quiet Inns Patch-600-1-0.7z", "x");
        s.Write("downloads/Lamp Glow - Quiet Inns Patch-600-1-0.7z.meta", "[General]\ngameName=SkyrimSE\nmodID=600\nfileID=6000\nname=Lamp Glow - Quiet Inns Patch\n");
        var r = Find(s);
        Assert.Equal("download", r.Found.Single().Where, "from the downloads");
        Assert.Contains("Already downloaded, not installed", r.Found[0].StateSay, "said");
    });

    // ---------- Nexus: how sure ----------

    [Test]
    public static void The_plugin_inside_a_file_names_the_exact_file() => With((s, nexus) =>
    {
        nexus.Pages[700] = new("Lamp Glow - Patch Hub", [501], File_(7000, "Hub A"), File_(7001, "Hub B"), File_(6999, "Hub A", "OLD_VERSION"));
        nexus.Inside.AddRange([(700, 7001, "Quiet/Lamp Glow - Quiet Inns.esp"), (700, 6999, "Lamp Glow - Quiet Inns.esp"), (700, 7000, "Lamp Glow - Castle.esp")]);
        var f = Find(s, "--online").Found.Single();
        Assert.Equal((7001L, "sure"), (f.FileId, f.Sure), "Hub B, not the old file");
        Assert.Contains("It holds Lamp Glow - Quiet Inns.esp. Its page needs Lamp Glow.", f.Why, "the reason");
        Assert.Equal("Not on this PC.", f.StateSay, "the state");
    });

    [Test]
    public static void A_mods_own_page_with_a_patch_for_the_other_is_sure() => With((s, nexus) =>
    {
        nexus.Pages[501] = new(Lamp, null, File_(5010, Lamp), File_(5011, "Quiet Inns patch", "OPTIONAL"));
        var f = Find(s, "--online").Found.Single();
        Assert.Equal((5011L, "sure"), (f.FileId, f.Sure), "the optional file");
        Assert.Contains("on the page of Lamp Glow itself", f.Why, "the reason");
        Assert.Equal("other", f.State, "another file of this page is installed");
    });

    [Test]
    public static void A_doubtful_find_says_so_and_comes_last() => With((s, nexus) =>
    {
        nexus.Pages[800] = new("Castle Walls", [501, 502, 9001], File_(8000, "Castle Walls"));
        nexus.Pages[801] = new("Lamp Glow and Quiet Inns - Russian Translation", [501, 502], File_(8010, "Patch"));
        nexus.Pages[802] = new("Lamp Glow - Quiet Inns", [501], File_(8020, "Main file"));
        nexus.Pages[803] = new("Gone Lamp Inn Patch - Lamp Glow - Quiet Inns", [501, 502], File_(8030, "Main file")) { Status = "hidden" };
        var r = Find(s, "--online");
        Assert.Equal("802:likely,801:doubtful,800:doubtful", string.Join(",", r.Found.OrderBy(f => f.Sure == "doubtful").ThenByDescending(f => f.ModId).Select(f => $"{f.ModId}:{f.Sure}")), "how sure");
        Assert.Equal(802L, r.Found[0].ModId, "the better one first");
        Assert.Contains("1 mod you did not pick", r.Found.Single(f => f.ModId == 800).Doubt ?? "", "the third mod");
        Assert.Contains("translation", r.Found.Single(f => f.ModId == 801).Doubt ?? "", "the translation");
        Assert.Contains("and 2 doubtful ones", r.Say, "the summary");
    });

    [Test]
    public static void A_copy_of_a_picked_mod_with_its_own_patch_inside_is_doubtful() => With((s, nexus) =>
    {
        nexus.Pages[501] = new(Lamp, null, File_(5010, Lamp));
        nexus.Pages[810] = new("Lamp Glow Darker", null, File_(8100, "Lamp Glow Darker"));
        nexus.Inside.AddRange([(810, 8100, "Lamp Glow - Quiet Inns.esp"), (501, 5010, "Lamp Glow - Quiet Inns.esp")]);
        var r = Find(s, "--online");
        Assert.Equal("501:sure,810:doubtful", string.Join(",", r.Found.Select(f => $"{f.ModId}:{f.Sure}")), "the mod's own page first");
        Assert.Contains("a copy or a changed version of Lamp Glow", r.Found[1].Doubt ?? "", "said");
    });

    [Test]
    public static void An_older_installed_file_is_replaced_by_the_newer_one() => With((s, nexus) =>
    {
        nexus.Pages[600] = new("Lamp Glow - Quiet Inns Patch", [501, 502], File_(6001, "Inn Lamp Patch", date: 1710000000), File_(6000, "Inn Lamp Patch", "OLD_VERSION"));
        var f = Find(s, "--online").Found.Single(x => x.Where == "nexus");
        Assert.Equal("newer", f.State, f.StateSay);
        Assert.Contains("You have an older one in Glue (version 0.9)", f.StateSay, "which one");
    }, new(TwoMods()) { ["mods/Glue/meta.ini"] = Meta(600, 6000, "0.9") });

    [Test]
    public static void The_installed_file_is_one_line_with_what_Nexus_says() => With((s, nexus) =>
    {
        nexus.Pages[600] = new("Lamp Glow - Quiet Inns Patch", [501, 502], File_(6000, "Lamp Glow - Quiet Inns Patch"));
        var f = Find(s, "--online").Found.Single();
        Assert.Equal(("pc", "on", "Someone"), (f.Where, f.State, f.Author), "one line, on, with its author");
    }, new(TwoMods()) { ["mods/Lamp Glow - Quiet Inns Patch/meta.ini"] = Meta(600, 6000) });

    [Test]
    public static void Nothing_found_says_what_was_searched() => With((s, _) =>
    {
        var (code, text) = s.Run("patches", "find", Lamp, Inn, "--online");
        Assert.Equal(0, code, text);
        Assert.Contains("No patch found between Lamp Glow and Quiet Inns", text, "plain words");
        Assert.Contains("Searched: Your mods in Mod Organizer", text, "this PC");
        Assert.Contains("Plugins inside files on Nexus", text, "Nexus");
    });

    [Test]
    public static void A_file_for_another_game_version_says_so()
    {
        var mods = new List<PickedMod> { new() { Name = Lamp, ModId = 501 }, new() { Name = Inn, ModId = 502 } };
        var facts = new PatchFacts { Asked = "2026-12-24T10:00:00" };
        facts.Pages[600] = new PatchPage
        {
            ModId = 600, Name = "Lamp Glow - Quiet Inns Patch", Needs = [501, 502],
            Files = [new(1, "Patch for 1.5.97", "1", "MAIN", 2, 1, ""), new(2, "Patch for 1.6.1170", "1", "MAIN", 1, 1, "")],
        };
        using var s = Quiet(TwoMods());
        var inst = new Instance(s.Root);
        var r = FindPatches.Build(new FindPatches.Pc(inst, inst.Profile("Test")), mods, facts, "saved", "1.6.1170.0", DateTime.Now);
        Assert.Equal("1:other,2:fits", string.Join(",", r.Found.OrderBy(f => f.FileId).Select(f => $"{f.FileId}:{f.Game}")), "both files");
        Assert.Contains("Your game is 1.6.1170", r.Found[0].GameSay, "said");
    }

    // ---------- who has to say yes ----------

    [Test]
    public static void Never_means_never_even_with_online() => With((s, nexus) =>
    {
        var r = Find(s, "--online");
        Assert.Equal((0, "no"), (nexus.Sent.Count, r.Nexus), "nothing sent");
        Assert.Contains("Internet setting is Never", string.Join(";", r.NotSearched), "said");
    }, internet: "never", answer: true);

    [Test]
    public static void Ask_sends_nothing_without_a_yes_and_tells_an_AI_app_what_to_do() => With((s, nexus) =>
    {
        var (_, text) = s.Run("patches", "find", Lamp, Inn);
        Assert.Equal(0, nexus.Sent.Count, "nothing sent");
        Assert.Contains("Nexus was not asked. Ask the user; after a yes run it again with --online", text, "what to do");
    }, internet: "ask");

    [Test]
    public static void A_no_at_the_keyboard_sends_nothing_a_yes_does()
    {
        With((s, nexus) => { Find(s); Assert.Equal(0, nexus.Sent.Count, "no"); }, internet: "ask", answer: false);
        With((s, nexus) => { Find(s); Assert.True(nexus.Sent.Count > 0, "yes"); }, internet: "ask", answer: true);
        With((s, nexus) => { Find(s); Assert.True(nexus.Sent.Count > 0, "allow asks no question"); }, internet: "allow");
    }

    [Test]
    public static void Saved_answers_serve_for_a_day_and_offline() => With((s, nexus) =>
    {
        nexus.Pages[600] = new("Lamp Glow - Quiet Inns Patch", [501, 502], File_(6000, "Main"));
        Find(s, "--online");
        var sent = nexus.Sent.Count;
        var again = Find(s);
        Assert.Equal((sent, "saved", 1), (nexus.Sent.Count, again.Nexus, again.Found.Count), "from the saved answers");
        var off = Find(s, "--refresh", "--offline");
        Assert.Equal((sent, "no", 1), (nexus.Sent.Count, off.Nexus, off.Found.Count), "offline too");
    });

    // ---------- Nexus answers badly ----------

    [Test]
    public static void A_silent_Nexus_is_asked_once_and_never_reads_as_nothing_found() => With((s, nexus) =>
    {
        nexus.SilentAfter = 0;
        var (_, text) = s.Run("patches", "find", Lamp, Inn, "--online");
        Assert.Equal(1, nexus.Sent.Count, "it stops at the first silence");
        Assert.Contains("Nexus was not searched", text, "said");
        Assert.Contains("Nexus did not answer. Try again later", text, "what to do");
    });

    [Test]
    public static void Half_an_answer_is_shown_and_asked_again() => With((s, nexus) =>
    {
        nexus.Pages[600] = new("Lamp Glow - Quiet Inns Patch", [501, 502], File_(6000, "Main"));
        nexus.SilentAfter = 2;
        var r = Find(s, "--online");
        Assert.True(r.NotSearched.Any(n => n.Contains("Nexus did not answer")), string.Join(";", r.NotSearched));
        nexus.SilentAfter = int.MaxValue;
        Assert.Equal(1, Find(s, "--online").Found.Count, "the next search asks again");
    });

    [Test]
    public static void A_page_Nexus_no_longer_has_does_not_spoil_the_others() => With((s, nexus) =>
    {
        nexus.Pages.Remove(502);
        nexus.Pages[600] = new("Lamp Glow - Quiet Inns Patch", [501], File_(6000, "Main"));
        var r = Find(s, "--online");
        Assert.Equal(1, r.Found.Count, "found all the same");
        Assert.Contains("The page of Quiet Inns: Nexus does not have it any more", string.Join(";", r.NotSearched), "said");
    });

    [Test]
    public static void A_name_with_quotes_stays_inside_its_text() => With((s, nexus) =>
    {
        var mods = new List<PickedMod> { new() { Name = "Od\"d) {x}" }, new() { Name = Inn, ModId = 502 } };
        PatchFacts.Ask(mods, [], nexus.Answer, _ => { }, DateTime.Now);
        foreach (var q in nexus.Sent)
        {
            var plain = Regex.Replace(q, "\"(?:\\\\.|[^\"\\\\])*\"", "");
            Assert.True(!plain.Contains('"') && !plain.Contains("{x}"), "balanced: " + q);
        }
        Assert.True(nexus.Sent.Count is > 2 and <= PatchFacts.MaxRequests, "asked");
    });

    // ---------- the mods, the switch ----------

    [Test]
    public static void Mods_are_named_as_in_Mod_Organizer_or_by_a_clear_part() => With((s, _) =>
    {
        Assert.Equal(0, s.Run("patches", "find", "lamp", "quiet inns").Code, "a clear part, small letters");
        var (code, text) = s.Run("patches", "find", "Mod", Inn);
        Assert.Equal(1, code, "two mods have it");
        Assert.Contains("fits more than one mod", text, "said");
        Assert.Contains("Config Mod", text, "which");
        Assert.Contains("no mod 'Nowhere'", s.Run("patches", "find", "Nowhere", Inn).Text, "unknown");
        Assert.Contains("two or more different mods", s.Run("patches", "find", Lamp, Lamp).Text, "one mod twice");
    });

    [Test]
    public static void Handing_over_is_off_and_goes_only_to_this_lists_Mod_Organizer()
    {
        using var s = new Sandbox();
        Assert.True(!Mo2HandOver.On, "off as shipped");
        Assert.Contains("unknown: concord patches hand", s.Run("patches", "hand", "600", "6000").Text, "switched off, the command is not there at all");
        var inst = new Instance(s.Root);
        s.Write("ModOrganizer.exe", "x");
        var exe = Path.GetFullPath(Path.Combine(s.Root, "ModOrganizer.exe"));
        try
        {
            Mo2HandOver.On = true;
            var plan = Mo2HandOver.For(inst, 600, 6000, [], null, s.Root);
            Assert.Equal((exe, true), (plan.Exe, plan.Starts), "the portable one, which this opens");
            Assert.Equal("-i||nxm://skyrimspecialedition/mods/600/files/6000", string.Join("|", plan.Args), "what it gets");
            Assert.Contains("Premium", plan.Say, "said before the press");
            Assert.Equal(null, Mo2HandOver.For(inst, 600, 6000, [@"C:\Else\ModOrganizer.exe"], "", s.Root).Exe, "another one is open");
            Assert.Equal(null, Mo2HandOver.For(inst, 600, 6000, [""], "", s.Root).Exe, "one that cannot be read is open");
            Assert.Equal(null, Mo2HandOver.For(inst, 600, 0, [], null, s.Root).Exe, "no file");
        }
        finally { Mo2HandOver.On = false; }
    }
}
