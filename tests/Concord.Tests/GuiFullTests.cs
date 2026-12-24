using System.Text.Json.Nodes;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>What the full version of Concord Desktop reads on top of lanes C, D and E (lane guifullint1221): the play
/// sessions as JSON (the bisect picker), the capability names that switch the later screens on, the update status file
/// and the reason given with "accept", and a test id that cannot leave state\tests.</summary>
public static class GuiFullTests
{
    [Test]
    public static void Sessions_as_json_newest_first()
    {
        using var s = new Sandbox();
        var (code, text) = s.Run("session", "--list", "--json", "--my-games", s.MyGames);
        Assert.Equal(0, code, text);
        var list = JsonNode.Parse(text)!["sessions"]!.AsArray();
        Assert.True(list.Count >= 1, "the sandbox's Papyrus log is one session");
        Assert.True(list[0]!["id"]!.ToString().Length > 0 && list[0]!["started"] != null && list[0]!["minutes"] != null, "id, start, minutes: " + text);
        var empty = Path.Combine(s.Root, "no-logs");
        Directory.CreateDirectory(empty);
        (code, text) = s.Run("session", "--list", "--json", "--my-games", empty);
        Assert.Equal(0, code, "no session is an empty list, not an error: " + text);
        Assert.Equal(0, JsonNode.Parse(text)!["sessions"]!.AsArray().Count, "empty");
    }

    [Test]
    public static void Capabilities_name_the_full_screens()
    {
        var w = new StringWriter();
        var o = Console.Out;
        Console.SetOut(w);
        try { Assert.Equal(0, Concord.Cli.Program.Dispatch(["capabilities", "--json"]), "capabilities"); }
        finally { Console.SetOut(o); }
        var caps = JsonNode.Parse(w.ToString())!["capabilities"]!.AsArray().Select(x => x!.ToString()).ToList();
        foreach (var c in new[] { "tools-install", "conflicts-summary", "hotkeys-summary", "decisions-json", "devbench", "perf-status-json", "session-list-json", "update-status-json", "connect" })
            Assert.True(caps.Contains(c), c);
    }

    [Test]
    public static void A_test_id_stays_inside_state_tests()
    {
        using var s = new Sandbox();
        foreach (var id in new[] { "..\\..\\x", "../x", "a\\b", "c:x" })
        {
            var (code, text) = s.Run("devbench", "run", id, "--port", "1");
            Assert.Equal(1, code, id);
            Assert.Contains("is not a test id", text, id + ": " + text);
        }
    }

    [Test]
    public static void Update_status_file_and_the_reason_of_accept()
    {
        using var s = new Sandbox();
        s.FakeRecords();
        var (code, text) = s.Run("update", "status", "--no-extract");
        if (code != 0 && text.Contains("has not run in this workspace yet"))
        {
            // the baseline needs the feature maps' steps; a sandbox without them refuses before anything (as before)
            Assert.False(File.Exists(s.State("update-status.json")), "nothing written on a refusal");
            return;
        }
        Assert.Equal(0, code, text);
        var st = JsonNode.Parse(File.ReadAllText(s.State("update-status.json")))!;
        Assert.Equal("concord-update-status/1", st["format"]!.ToString(), "format");
        Assert.True(st["baseline"] is null, "no baseline yet");
        (code, text) = s.Run("update", "accept", "--why", "plays well for three sessions");
        Assert.Equal(0, code, text);
        var ledger = Ledger.Read(Ledger.FileFor(s.Ws));
        Assert.True(ledger.Any(e => e.Kind == "update" && e.Why == "plays well for three sessions" && e.Source == "user"), "the reason is one ledger line");
        // the window counts from the accept at once, not only after the next `update status` (final021 F7)
        var accepted = JsonNode.Parse(File.ReadAllText(s.State("update-status.json")))!["baseline"]?["when"]?.ToString();
        Assert.True(accepted != null, "accept writes the new baseline into update-status.json");
        Assert.Equal(19, accepted!.Length, "to the second: " + accepted);
        (code, text) = s.Run("update", "status", "--no-extract");
        Assert.Equal(0, code, text);
        st = JsonNode.Parse(File.ReadAllText(s.State("update-status.json")))!;
        Assert.True(st["baseline"]?["when"] != null, "the baseline's time: " + st.ToJsonString());
    }
}
