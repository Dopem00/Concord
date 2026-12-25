using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;
using ConcordCli = Concord.Cli.Program;

namespace Concord.Tests;

/// <summary>The open points of the review of 22 Dec (part C, A13) around MO2's lists and the update check.</summary>
public static class Open022ListTests
{
    private static readonly string[] Three = ["modlist.txt", "plugins.txt", "loadorder.txt"];

    private static (string State, string Backups, string Ledger, string Profile, string Lock) Lists(Sandbox sb, string plugins, string order)
    {
        var profile = Path.Combine(sb.Root, "profiles", "Test");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), plugins);
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), order);
        return (sb.State(""), Path.Combine(sb.Ws, "backups", "mo2"), Path.Combine(sb.Ws, "ledger", "changes.jsonl"), profile, Path.Combine(sb.Root, "MO2_WRITE.lock"));
    }

    private static void Closed(Action run)
    {
        var keep = ConcordCli.RunningNow;
        ConcordCli.RunningNow = () => [];
        try { run(); }
        finally { ConcordCli.RunningNow = keep; }
    }

    [Test]
    public static void A_plugin_loadorder_does_not_name_is_put_there_or_said()
    {
        using var sb = new Sandbox();
        var l = Lists(sb, "*A.esp\r\n*B.esp\r\n*C.esp\r\n", "Skyrim.esm\r\nA.esp\r\nB.esp");
        var p = Mo2Edit.Plan(l.Profile, "plugin", "C.esp", null, null, "A.esp");
        Assert.Equal("plugins.txt,loadorder.txt", string.Join(",", p.Changes), "both lists");
        Assert.Equal("Skyrim.esm|A.esp|C.esp|B.esp", System.Text.Encoding.UTF8.GetString(p.Files["loadorder.txt"]).Replace("\r\n", "|"), "in its place, the rest as it was");
        Assert.Contains("did not name \"C.esp\"", string.Join(" ", p.Lines), "and said");
        p = Mo2Edit.Plan(l.Profile, "plugin", "A.esp", null, null, "C.esp");
        Assert.Equal("plugins.txt", string.Join(",", p.Changes), "no place to put it");
        Assert.Contains("does not name \"C.esp\", so only plugins.txt changes", string.Join(" ", p.Warnings), "said, with what to look at");
        p = Mo2Edit.Plan(l.Profile, "plugin", "B.esp", null, "A.esp", null);
        Assert.Equal(0, p.Warnings.Count, "both named: nothing to say");
    }

    /// <summary>A13: 'mo2 rollback' long after 'mo2 begin' put the old lists over everything done in MO2 since, unasked.</summary>
    [Test]
    public static void A_rollback_says_first_what_changed_since() => Closed(() =>
    {
        using var sb = new Sandbox();
        var l = Lists(sb, "*A.esp\r\n", "A.esp\r\n");
        var list = Path.Combine(l.Profile, "modlist.txt");
        var before = File.ReadAllText(list);
        var (code, text) = sb.Run("mo2", "begin", "--reason", "a test", "--lock", l.Lock);
        Assert.Equal(0, code, text);
        // days later the user has added a mod
        var mine = before + "+My New Mod\n";
        File.WriteAllText(list, mine);
        (code, text) = sb.Run("mo2", "rollback", "--lock", l.Lock);
        Assert.Equal(2, code, "not done yet: " + text);
        Assert.Equal(mine, File.ReadAllText(list), "the list is untouched");
        Assert.Contains("modlist.txt changed since", text, "which list");
        Assert.Contains("My New Mod", text, "what would go");
        Assert.Contains("concord mo2 rollback --accept", text, "how to do it all the same");
        Assert.Contains("concord mo2 end", text, "how to keep it");
        (code, text) = sb.Run("mo2", "rollback", "--accept", "--lock", l.Lock);
        Assert.Equal(0, code, text);
        Assert.Equal(before, File.ReadAllText(list), "the lists as they were");
        Assert.Equal(mine, File.ReadAllText(Directory.GetFiles(l.Backups, "modlist.txt", SearchOption.AllDirectories).Single(f => f.Contains("before-rollback"))), "the newer one is kept");
    });

    [Test]
    public static void A_rollback_of_what_a_check_showed_or_of_nothing_asks_nothing() => Closed(() =>
    {
        using var sb = new Sandbox();
        var l = Lists(sb, "*A.esp\r\n", "A.esp\r\n");
        var list = Path.Combine(l.Profile, "modlist.txt");
        var before = File.ReadAllText(list);
        Assert.Equal(0, sb.Run("mo2", "begin", "--reason", "a test", "--lock", l.Lock).Code, "begin");
        var (code, text) = sb.Run("mo2", "rollback", "--lock", l.Lock);
        Assert.Equal(0, code, "nothing changed: " + text);
        Assert.Equal(0, sb.Run("mo2", "begin", "--reason", "a test", "--lock", l.Lock).Code, "begin");
        File.WriteAllText(list, before + "+The Write\n");
        (code, text) = sb.Run("mo2", "check");
        Assert.Contains("The Write", text, "the check shows it");
        (code, text) = sb.Run("mo2", "rollback", "--lock", l.Lock);
        Assert.Equal(0, code, "seen in the check: " + text);
        Assert.Equal(before, File.ReadAllText(list), "back");
    });

    /// <summary>A full disk stops the write and then the putting back: the user must read about the disk, not about the rollback.</summary>
    [Test]
    public static void A_write_that_fails_says_why_even_when_the_lists_cannot_go_back()
    {
        using var sb = new Sandbox();
        var l = Lists(sb, "*A.esp\r\n*B.esp\r\n", "A.esp\r\nB.esp\r\n");
        var before = Three.Select(f => File.ReadAllText(Path.Combine(l.Profile, f))).ToList();
        var p = Mo2Edit.Plan(l.Profile, "plugin", "B.esp", null, "A.esp", null);
        var n = 0;
        AtomicFile.WrittenForTest = () =>
        {
            if (n == 0 && File.ReadAllText(Path.Combine(l.Profile, "plugins.txt")) == before[1]) return;
            throw new InvalidOperationException(++n == 1 ? "There is not enough space on the disk." : "the second error");
        };
        string said;
        try
        {
            Mo2Edit.Apply(p, l.State, l.Backups, l.Ledger, l.Profile, l.Lock, "Concord", "a test", new HashSet<string>(), "user", DateTime.Now);
            said = "no error";
        }
        catch (Exception e) { said = e.Message; }
        finally { AtomicFile.WrittenForTest = null; }
        Assert.True(said.StartsWith("There is not enough space on the disk", StringComparison.Ordinal), "the write's own error first: " + said);
        Assert.Contains("the second error", said, "and why the lists are not back");
        Assert.Contains("concord.exe mo2 rollback --workspace", said, "and what to do");
        Closed(() =>
        {
            var (code, text) = sb.Run("mo2", "rollback", "--lock", l.Lock);
            Assert.Equal(0, code, "Concord's own half write needs no yes: " + text);
        });
        Assert.Equal(string.Join("|", before), string.Join("|", Three.Select(f => File.ReadAllText(Path.Combine(l.Profile, f)))), "all three back");
    }

    /// <summary>These files go along with bug reports.</summary>
    [Test]
    public static void Lock_session_and_ledger_do_not_name_the_Windows_user() => Closed(() =>
    {
        using var sb = new Sandbox();
        var l = Lists(sb, "*A.esp\r\n*B.esp\r\n", "A.esp\r\nB.esp\r\n");
        var held = new HashSet<string>();
        AtomicFile.WrittenForTest = () => { if (File.Exists(l.Lock)) held.Add(File.ReadAllText(l.Lock).Split(' ')[2]); };
        try
        {
            var (code, text) = sb.Run("mo2", "set", "--plugin", "B.esp", "--off", "--apply", "--lock", l.Lock);
            Assert.Equal(0, code, text);
        }
        finally { AtomicFile.WrittenForTest = null; }
        Assert.Equal("Concord", string.Join(",", held), "the lock");
        var session = Json.Read<Mo2ChangeSession>(Directory.GetFiles(sb.State("mo2-changes")).Single())!;
        Assert.Equal("Concord", session.Holder, "the session");
        var line = Ledger.Read(l.Ledger).Last(e => e.Kind == "mo2");
        Assert.Contains($"{session.Id} by Concord", JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(line, Json.Options))!.ToJsonString(), "the ledger");

        // one of an older Concord, with a name in it, is read and undone as before
        session.Holder = "An Old Name";
        Json.Write(Directory.GetFiles(sb.State("mo2-changes")).Single(), session);
        Assert.Contains(session.Id, sb.Run("mo2", "changes").Text, "listed");
        var undo = sb.Run("mo2", "undo", session.Id, "--apply", "--lock", l.Lock);
        Assert.Equal(0, undo.Code, undo.Text);
    });

    [Test]
    public static void A_page_that_failed_to_load_is_not_kept_as_an_answer()
    {
        var env = Environment.GetEnvironmentVariable("CONCORD_OFFLINE");
        var http = ConcordCli.UpdatesHttp;
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1"); // the sandbox itself asks nothing
        Sandbox? s = null;
        try
        {
            s = new Sandbox(new Dictionary<string, string>
            {
                ["mods/Linked A/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=111\nversion=1.0\n[installedFiles]\n1\\modid=111\n1\\fileid=5\n",
            });
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
            var asked = 0;
            foreach (var bad in new[] { "no page", "no files" })
            {
                File.Delete(Path.Combine(s.Ws, "cache", "updates-nexus.json"));
                asked = 0;
                ConcordCli.UpdatesHttp = q => q.Contains("changelogText") && ++asked > 0 ? Page(q, bad) : Page(q, null);
                var (code, text) = s.Run("updates", "plan");
                Assert.Equal(0, code, text);
                Assert.True(asked > 0, $"{bad}: the changelog was asked for");
                var cache = JsonNode.Parse(File.ReadAllText(Path.Combine(s.Ws, "cache", "updates-nexus.json")))!;
                Assert.Equal(0, cache["changelogs"]!.AsArray().Count, $"{bad}: not on record as looked up");
                Assert.Equal(2, cache["pages"]!["111"]!["files"]!.AsArray().Count, $"{bad}: the good answer before it is kept");
                ConcordCli.UpdatesHttp = q => Page(q, null);
                Assert.Equal(0, s.Run("updates", "plan").Code, "plan");
                Assert.Contains("fixes a crash", File.ReadAllText(Path.Combine(s.Ws, "cache", "updates-nexus.json")), $"{bad}: asked again the next time");
            }
        }
        finally
        {
            ConcordCli.UpdatesHttp = http;
            Environment.SetEnvironmentVariable("CONCORD_OFFLINE", env);
            s?.Dispose();
        }

        static string Page(string q, string? bad) => new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["m111"] = bad == "no page" ? null : new JsonObject { ["name"] = "Linked A", ["version"] = "2.0", ["status"] = "published" },
                ["f111"] = bad != null ? null : new JsonArray(
                    new JsonObject { ["fileId"] = 5, ["name"] = "Linked A", ["version"] = "1.0", ["category"] = "OLD_VERSION", ["date"] = 1 },
                    new JsonObject { ["fileId"] = 6, ["name"] = "Linked A", ["version"] = "2.0", ["category"] = "MAIN", ["date"] = 2000000,
                        ["changelogText"] = q.Contains("changelogText") ? new JsonArray("fixes a crash") : null }),
            },
        }.ToJsonString();
    }
}
