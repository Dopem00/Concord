using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>Lane fix022: the exact file of a Fix it step (fixit files). Made-up mods; the wordings are the ones authors use.</summary>
public static class Fix022FilesTests
{
    private const long New = 1_780_000_000, Older = 1_700_000_000;   // May 2026, Nov 2023
    private const string Url = "https://www.nexusmods.com/skyrimspecialedition/mods/9100";

    private static PageFile F(long id, string name, string category = "MAIN", string about = "", string version = "1.0", long date = New) =>
        new(id, name, version, category, date, 2048, about);

    private static FileAdvice Pick(string? game, string kind, string[]? have, params PageFile[] files) => FixItFiles.Choose(
        new FixItem(kind, "Install the file of \"Snowy Paths\" made for your game version.", Url, "why"), new FilePage { ModId = "9100", Asked = "2026-12-22T10:00:00", Files = [.. files] }, game, have);

    private static string Games(string text) => string.Join("; ", FixItFiles.Games(text).Select(s => $"{(s.Not ? "not " : "")}{s.Lo}..{s.Hi}"));

    [Test]
    public static void Game_versions_as_authors_write_them()
    {
        foreach (var (text, want) in new[]
        {
            ("for 1.6.1170", "1.6.1170..1.6.1170"), ("(1.7.104.0)", "1.7.104..1.7.104"), ("1.6.1170 and newer", "1.6.1170..99.0.0"), ("AE 1.6.1170+", "1.6.1170..99.0.0"),
            ("1.5.39 - 1.5.97", "1.5.39..1.5.97"), ("from 1.6.317 to 1.6.640", "1.6.317..1.6.640"), ("ALL game versions up to 1.7.104.0", "1.0.0..1.7.104"),
            ("1.6.x", "1.6.0..1.6.9999"), ("SE 1.5.97 / AE 1.6.640", "1.5.97..1.5.97; 1.6.640..1.6.640"), ("1.6.640 and older", "1.0.0..1.6.640"),
            ("&gt;= 1.6.1130", "1.6.1130..99.0.0"), ("1.6.1170 &amp; newer", "1.6.1170..99.0.0"), ("<b>1.6.1170</b> or later", "1.6.1170..99.0.0"),
            ("Version 1.6.2 of the mod", ""), ("mod 1.4.0, v1.5.3", ""), ("2.1.5.97", ""), ("", ""),
            ("No longer supports 1.5.97.<br>For 1.6.1170", "not 1.5.97..1.5.97; 1.6.1170..1.6.1170"), ("Doesn't work on 1.6.640", "not 1.6.640..1.6.640"),
        }) Assert.Equal(want, Games(text), text);
    }

    [Test]
    public static void The_file_whose_author_names_the_game_version()
    {
        PageFile[] page = [F(1, "Snowy Paths SE", about: "For 1.5.97"), F(2, "Snowy Paths AE", about: "For 1.6.1170 and newer"), F(3, "Snowy Paths 1.6.640", "OLD_VERSION"),
            F(4, "Gone 1.6.1170", "REMOVED")];
        var a = Pick("1.6.1170.0", "dll", null, page);
        Assert.Equal(("sure", 2L), (a.State, a.File!.FileId), a.Say);
        Assert.Contains("1.6.1170 and newer", a.Say + a.File.Says, "its author's own words");
        Assert.Equal(Url + "?tab=files&file_id=2", a.File.Page, "the exact file on the exact page");
        Assert.Equal(Url + "?tab=files&file_id=2&nmm=1", a.File.Mo2, "Nexus' page with the mod manager button, no download of our own");
        Assert.Equal(1L, Pick("1.5.97.0", "dll", null, page).File!.FileId, "SE");
        a = Pick("1.6.640.0", "dll", null, page);
        Assert.Equal(("sure", 3L), (a.State, a.File!.FileId), a.Say);
        a = Pick("1.4.15.0", "dll", null, page);
        Assert.True(a.State == "none" && a.File == null, "none fits, and nothing is guessed: " + a.Say);
    }

    [Test]
    public static void When_the_page_does_not_say_the_user_chooses()
    {
        var a = Pick("1.6.1170.0", "known-fix", null, F(1, "Door Fix 1.2", version: "1.2"), F(2, "Door Fix 1.1", "OLD_VERSION", version: "1.1"));
        Assert.Equal(("likely", 1L), (a.State, a.File!.FileId), a.Say);
        a = Pick("1.6.1170.0", "dll", null, F(1, "Snow"), F(2, "Ice"));
        Assert.True(a.State == "choose" && a.Others.Count == 2 && a.File == null, a.Say);
        a = Pick("1.6.1170.0", "dll", null, F(1, "Snow", about: "1.6.1170"), F(2, "Snow with music", about: "1.6.1170"));
        Assert.True(a.State == "choose" && a.Others.Count == 2, "two for this game: " + a.Say);
        a = Pick(null, "dll", null, F(1, "Snow", about: "1.6.1170"), F(2, "Ice", about: "1.5.97"));
        Assert.True(a.State == "choose" && a.File == null, "no game version known yet: " + a.Say);
        Assert.Equal(1L, Pick("1.6.1170.0", "dll", null, F(1, "Snow"), F(2, "Snow VR"), F(3, "Snow GOG")).File!.FileId, "VR and GOG are others");
        a = Pick("1.7.99.0", "dll", null, F(1, "Preloader"), F(2, "Snow", about: "Supports SE 1.5.97 and AE 1.6.1170+"), F(3, "Snow beta", about: "for 1.7.99 only. The preloader is no longer required for 1.7.99"));
        Assert.Equal(("sure", 3L), (a.State, a.File!.FileId), "a no about something else does not count: " + a.Say);
        Assert.Contains("The page also has \"Preloader\"", a.Say, "a second part that names no version is not lost");
    }

    [Test]
    public static void The_file_already_installed_and_builds_that_are_too_old()
    {
        Assert.Equal("same", Pick("1.6.1170.0", "dll", ["7"], F(7, "Snow installer", about: "Supports 1.5.97 and 1.6.1170")).State, "an installer that asks");
        var page = new FilePage { ModId = "9100", Asked = "2026-12-22T10:00:00", Files = [F(1, "Snow", date: Older)] };
        var step = new FixItem("dll", "Install a newer build of \"Snow\" (one made after May 2025): SKSE 2.3.1 refuses it.", Url, "why");
        var a = FixItFiles.Choose(step, page, "1.7.104.0", null);
        Assert.True(a.State == "none", a.State + ": " + a.Say);
        page.Files.Add(F(2, "Snow"));
        Assert.Equal(2L, FixItFiles.Choose(step, page, "1.7.104.0", null).File!.FileId, "the newer one");
    }

    [Test]
    public static void Pages_that_are_no_answer_are_not_gone()
    {
        var step = new FixItem("dll", "x", Url, "why");
        Assert.Equal("not-asked", FixItFiles.Choose(step, null, "1.6.1170.0", null).State, "no answer");
        Assert.Equal("none", FixItFiles.Choose(step, new FilePage { Missing = true }, "1.6.1170.0", null).State, "gone");
        Assert.Equal("no-page", FixItFiles.Choose(step with { Url = "https://github.com/a/b" }, null, "1.6.1170.0", null).State, "another site");
        Assert.True(FixItFiles.PageId("https://www.nexusmods.com/skyrim/mods/12") == null && FixItFiles.PageId("https://evil.example/nexusmods.com/skyrimspecialedition/mods/12") == null,
            "only a Skyrim SE page on Nexus");
        Assert.Equal("12", FixItFiles.PageId("https://www.nexusmods.com/skyrimspecialedition/mods/12?tab=files"), "with a tab");

        const string gone = "{\"errors\":[{\"message\":\"Mod not found\",\"extensions\":{\"code\":\"NOT_FOUND\"}}],\"data\":null}", busy = "{\"errors\":[{\"message\":\"Internal server error\"}],\"data\":null}";
        var asked = new List<string>();
        var got = FixItFiles.Ask(["1", "2", "3", "1"], q =>
        {
            asked.Add(q);
            return asked.Count == 1 || q.Contains("m2:") ? gone : q.Contains("m3:") ? busy
                : "{\"data\":{\"m1\":{\"name\":\"Snow\"},\"f1\":[{\"fileId\":5,\"name\":\"Snow\",\"version\":\"1.0\",\"category\":\"MAIN\",\"date\":1780000000,\"size\":12,\"description\":\"1.6.1170\"}]}}";
        }, new DateTime(2026, 12, 22));
        Assert.True(got["1"].Files[0].FileId == 5 && !got["1"].Missing && got["2"].Missing && !got.ContainsKey("3"), "one unknown page does not spoil the others; an error is no answer");
        Assert.Equal(4, asked.Count, "all at once, then page by page");
        asked.Clear();
        Assert.Equal(0, FixItFiles.Ask(Enumerable.Range(1, 40).Select(x => x.ToString()), q => { asked.Add(q); return null; }, DateTime.Now).Count, "silent");
    }

    [Test]
    public static void Command_line_asks_once_a_day_and_never_offline()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Snow/meta.ini"] = "[General]\nmodid=9100\n[installedFiles]\n1\\modid=9100\n1\\fileid=5\nsize=1\n" });
        var keep = Concord.Cli.Program.FixItNexus;
        var asked = 0;
        Concord.Cli.Program.FixItNexus = _ => { asked++; return "{\"data\":{\"m9100\":{\"name\":\"Snow\"},\"f9100\":[{\"fileId\":6,\"name\":\"Snow\",\"version\":\"1.1\",\"category\":\"MAIN\",\"date\":1780000000,\"size\":12,\"description\":\"For 1.6.1170\"}]}}"; };
        try
        {
            var (code, text) = sb.Run("fixit", "files");
            Assert.True(code != 0 && text.Contains("run concord fixit first"), text);
            Concord.Core.Util.Json.Write(sb.State("fixit.json"), new FixItReport { Runtime = "1.6.1170.0", Items = [new FixItem("dll", "Install X.", Url, "why", "Snow"), new FixItem("save", "Clean.", null, "why")] });
            (code, text) = sb.Run("fixit", "files", "--offline");
            Assert.True(code == 0 && asked == 0 && !text.Contains("not found"), "offline: nothing asked, and not called gone: " + text);
            (code, text) = sb.Run("fixit", "files");
            Assert.True(code == 0 && asked == 1 && text.Contains("file_id=6") && !text.Contains("Clean."), text);
            Assert.True(File.Exists(sb.State("fixit-files.json")), "for the window");
            sb.Run("fixit", "files");
            Assert.Equal(1, asked, "the answer of today is kept");
            Assert.Contains("file_id=6", sb.Run("fixit", "files", "--offline").Item2, "and answers offline");
            sb.Run("fixit", "files", "--refresh");
            Assert.Equal(2, asked, "--refresh asks again");
            File.WriteAllText(sb.State("../cache/fixit-pages.json"), "{ \"9100\": {");
            (code, text) = sb.Run("fixit", "files");
            Assert.True(code == 0 && asked == 3, "a damaged note of the answers is asked for again: " + text);
        }
        finally { Concord.Cli.Program.FixItNexus = keep; }
    }
}
