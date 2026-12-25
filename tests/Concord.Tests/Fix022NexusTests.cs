using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.HouseCarl;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>0.2.2: a page Nexus answered with an error is "not answered", never "page not found", and is asked again.</summary>
public static class Fix022NexusTests
{
    private const string NotFound = "{\"data\":null,\"errors\":[{\"message\":\"Mod not found\"}]}";
    private const string Broken = "{\"data\":null,\"errors\":[{\"message\":\"Internal server error\"}]}";

    private static string Info(string id) => $"\"m{id}\":{{\"modId\":{id},\"name\":\"Page {id}\",\"version\":\"1.0\",\"status\":\"published\"}}";
    private static string Files(string id) => $"\"f{id}\":[{{\"fileId\":1,\"name\":\"Main\",\"version\":\"1.0\",\"category\":\"MAIN\"}}]";
    private static List<string> Ids(string q, char kind) =>
        System.Text.RegularExpressions.Regex.Matches(q, $@"\b{kind}(\d+):").Select(m => m.Groups[1].Value).ToList();

    private static void With(Func<string, string?> nexus, Action<Sandbox> body)
    {
        var (direct, gap) = (NexusFacts.Direct, NexusFacts.DirectGap);
        var vars = new[] { "USERPROFILE", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CONCORD_HOUSECARL", "HOUSECARL_DATA_DIR", "CONCORD_OFFLINE" }
            .ToDictionary(v => v, Environment.GetEnvironmentVariable);
        var tools = Concord.Core.Setup.ToolFinder.ConcordDirOverride;
        var root = Directory.CreateTempSubdirectory("concord-fix022-").FullName;
        try
        {
            foreach (var v in vars.Keys) Environment.SetEnvironmentVariable(v, v is "USERPROFILE" or "CLAUDE_CONFIG_DIR" or "CODEX_HOME" ? root : null);
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = root;
            (NexusFacts.Direct, NexusFacts.DirectGap) = (nexus, TimeSpan.Zero);
            using var s = new Sandbox(new[] { 601, 602, 603, 604 }.ToDictionary(i => $"mods/Mod {i}/meta.ini",
                i => $"[General]\ngameName=SkyrimSE\nmodid={i}\nversion=1.0\n[installedFiles]\n1\\modid={i}\n1\\fileid=1\n"));
            body(s);
        }
        finally
        {
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = tools;
            (NexusFacts.Direct, NexusFacts.DirectGap) = (direct, gap);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Verdicts(Sandbox s) =>
        string.Join(",", Assert.NotNull(Json.Read<NexusReport>(s.State("nexus.json")), "nexus.json").Mods.OrderBy(m => m.ModId).Select(m => m.Verdict));

    [Test]
    public static void Only_a_silent_Nexus_is_called_silent()
    {
        foreach (var (e, silent) in new (Exception, bool)[]
        {
            (new InvalidOperationException("Nexus did not answer (Concord's own request, four tries)"), true),
            (new InvalidOperationException("houseCARL housecarl_nexus_graphql failed: 503"), true),
            (new HouseCarlFailedException("houseCARL tools/call did not answer within 2 minutes") { Looks = 240 }, true),
            (new HttpRequestException("no such host"), true),
            (new HouseCarlFailedException("houseCARL closed the connection"), false),
            (new InvalidOperationException("could not start houseCARL"), false),
            (new FileNotFoundException("houseCARL is not there"), false),
            (new IOException("There is not enough space on the disk"), false),
            (new UnauthorizedAccessException(), false),
            (new StoppedException("stopped"), false),
        }) Assert.Equal(silent, NexusFacts.NoAnswerIn(e), $"{e.GetType().Name}: {e.Message}");
    }

    [Test]
    public static void A_note_without_facts_is_not_read_as_facts()
    {
        using var s = new Sandbox();
        File.Delete(s.State("nexus.json"));
        NexusFacts.NoteNoAnswer(s.State("nexus.json"));
        Assert.Null(NexusFacts.Read(Path.GetDirectoryName(s.State("nexus.json"))!), "Nexus never answered here: there are no facts, not 0 linked mods");
        Json.Write(s.State("nexus.json"), new NexusReport { Taken = "2026-12-20T10:00:00", Linked = 3, NoAnswer = "2026-12-25T01:00:00" });
        Assert.Equal(3, NexusFacts.Read(Path.GetDirectoryName(s.State("nexus.json"))!)!.Linked, "the facts of an earlier day are");
    }

    [Test]
    public static void A_lookup_without_an_answer_is_written_down_and_goes_with_the_next_answer()
    {
        var there = true;
        With(q => there ? "{\"data\":{" + string.Join(",", Ids(q, 'm').Select(Info).Concat(Ids(q, 'f').Select(Files))) + "}}" : null, s =>
        {
            NexusReport Facts() => Assert.NotNull(Json.Read<NexusReport>(s.State("nexus.json")), "nexus.json");
            var (code, text) = s.Run("nexus", "--refresh");
            Assert.Equal(0, code, text);
            var (mods, taken) = (Facts().Mods.Count, Facts().Taken);
            Assert.Null(Facts().NoAnswer, "answered");
            there = false;
            s.Run("nexus", "--refresh");
            Assert.NotNull(Facts().NoAnswer, "no answer is written down");
            Assert.Equal($"{mods} {taken}", $"{Facts().Mods.Count} {Facts().Taken}", "what was known stays, with its date");
            there = true;
            (code, text) = s.Run("nexus", "--refresh");
            Assert.Equal(0, code, text);
            Assert.Null(Facts().NoAnswer, "the next answer clears it");
        });
    }

    [Test]
    public static void A_page_Nexus_answered_with_an_error_is_not_answered_and_asked_again()
    {
        // 601 is fine, 602 fails altogether, 603 does not exist, 604's file list fails
        var working = false;
        string Nexus(string q)
        {
            var (m, f) = (Ids(q, 'm'), Ids(q, 'f'));
            if (m.Contains("603")) return m.Count == 1 ? NotFound : m.Contains("602") && !working ? Broken : NotFound;
            if (!working && (m.Contains("602") || f.Contains("602") || f.Contains("604"))) return Broken;
            return "{\"data\":{" + string.Join(",", m.Select(Info).Concat(f.Select(Files))) + "}}";
        }
        With(Nexus, s =>
        {
            var (code, text) = s.Run("nexus", "--refresh");
            Assert.Equal(0, code, text);
            Assert.Equal("current,not-answered,page-missing,not-answered", Verdicts(s), "601 to 604");
            Assert.Contains(" 1 page not found, 2 not answered by Nexus (asked again next time)", text, "the summary line");
            var md = File.ReadAllText(s.State("nexus.md"));
            Assert.Contains("Page not found (hidden, deleted or another game) (1)", md, "only the page Nexus does not have");
            Assert.Contains("Nexus answered with an error (nothing is known about these pages; the next run asks again) (2)", md, "their own section");
            var facts = new Concord.Core.Map.ModFacts("Mod 602", "1.0", null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], 0, 0, 0, [], 0, 0) { NexusVerdict = "not-answered" };
            Assert.Contains("Nexus: page not looked up yet (Nexus answered with an error)", Concord.Core.Map.Facts.Line(facts), "the facts line");

            // the next run, inside the day the answers are kept, asks for the two again
            working = true;
            (code, text) = s.Run("nexus");
            Assert.Equal(0, code, text);
            Assert.Equal("current,current,page-missing,current", Verdicts(s), "answered now");
            Assert.False(text.Contains("not answered by Nexus"), "the line goes when nothing is open: " + text);
        });
    }

    [Test]
    public static void An_answer_with_empty_parts_beside_an_error_is_no_answer()
    {
        Assert.Contains("timeout", NexusFacts.DirectAnswer("{\"data\":{\"m1\":null},\"errors\":[{\"message\":\"timeout\"}]}"), "the error text");
        Assert.Contains("\"m1\":null", NexusFacts.DirectAnswer("{\"data\":{\"m1\":null},\"errors\":[{\"message\":\"Mod not found\"}]}"), "a page Nexus does not have");
        Assert.Contains("\"m1\":{", NexusFacts.DirectAnswer("{\"data\":{\"m1\":{}},\"errors\":[{\"message\":\"a warning\"}]}"), "a full answer is used");
    }

    [Test]
    public static void A_requirement_note_is_left_out_only_when_all_of_it_is_about_another_game()
    {
        foreach (var (name, notes) in new[]
                 {
                     ("CBPC - Physics with Collisions for SSE and VR", "Hard Requirement"), ("SKSE SE/AE/VR", "Make sure to download the right one"),
                     ("Behavior Data Injector Universal Support", "Required for AE and VR"), ("Address Library for SKSE Plugins", "For non-VR"),
                     ("Campfire - Complete Camping System (Supports Skyrim VR)", ""), ("SkyUI", "See the page for information"),
                 })
            Assert.False(NexusFacts.NotForSe(name, notes), $"needed here: {name} / {notes}");
        foreach (var (name, notes) in new[]
                 {
                     ("VR Address Library for SKSEVR", ""), ("Engine Fixes NG (formerly VR)", "For VR"), ("Skyrim VR ESL Support", "Required for VR (Not required when you use the other one)"),
                     ("Sink Or Swim", "Not needed; just for credits"), ("Crash Logger", "For info and credit; no files needed"),
                 })
            Assert.True(NexusFacts.NotForSe(name, notes), $"not for this game: {name} / {notes}");
        foreach (var notes in new[]
                 {
                     "For Skyrim SSE 1.5.97, 1.6.1170/1.6.1179(GOG), 1.7.99+ users", "The build for your game version (SE 1.5.97 or AE 1.6.1170).",
                     "Required. Use the 1.5.97 file if you have that", "may work on older versions, but untested",
                 })
            Assert.False(NexusFacts.OnlyOlder(notes), "for this game too: " + notes);
        foreach (var notes in new[]
                 {
                     "For 1.5.97", "SE 1.5.97 only - the plugins use the 1.71 format", "Only for older versions of the game.",
                     "Optional, only if your game version is below 1.6.1130", "for older Skyrim versions 1.5.97 through 1.6.659 only",
                 })
            Assert.True(NexusFacts.OnlyOlder(notes), "only for an older game: " + notes);
    }

    [Test]
    public static void Requirements_left_out_are_listed_not_silently_dropped() => With(
        q => q.Contains("m601")
            ? new JsonObject { ["data"] = new JsonObject { ["m601"] = JsonNode.Parse("""
                {"modId":601,"name":"Mod 601","version":"1.0","status":"published","updatedAt":"2026-01-01T00:00:00Z","modRequirements":{"nexusRequirements":{"nodes":[
                 {"modId":"9001","modName":"Behavior Data Injector","notes":"Required for AE and VR","externalRequirement":false},
                 {"modId":"9002","modName":"VR Address Library","notes":"For VR","externalRequirement":false}]}}}
                """) } }.ToJsonString()
            : """{"data":{}}""",
        s =>
        {
            var (code, text) = s.Run("nexus", "--refresh");
            Assert.Equal(0, code, text);
            var md = File.ReadAllText(s.State("nexus.md"));
            Assert.Contains("Behavior Data Injector [9001], needed by Mod 601 - \"Required for AE and VR\"", md, "a note that also names VR is a requirement");
            var at = md.IndexOf("Left out, because the note says", StringComparison.Ordinal);
            Assert.True(at > 0 && md.IndexOf("VR Address Library [9002]", StringComparison.Ordinal) > at, "the other one stands under left out: " + md);
            Assert.True(md.IndexOf("Behavior Data Injector [9001]", StringComparison.Ordinal) < at, "and the needed one does not");
        });
}
