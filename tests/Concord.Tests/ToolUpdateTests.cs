using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>toolupd024_1224 (24 Dec, 0.2.4): newer versions of the helper programs Concord installed itself. The made-up web
/// server of ToolGetTests stands in for GitHub; nothing here asks the internet.</summary>
public static class ToolUpdateTests
{
    private const string Repo = "/Avick3110/houseCARL";
    private const string Exe = "housecarl/server/housecarl-mcp.exe";
    // every path these tests change starts here
    private static string Tools => ToolGetTests.InTemp(ToolFinder.ToolsDir);
    private static string Own => Path.Combine(Tools, "houseCARL");
    private static string ProgramFile => Path.Combine(Own, "housecarl", "server", "housecarl-mcp.exe");
    private static string Settings => Path.Combine(Own, "housecarl", "server", "houseCARL.user.json");
    private static JsonNode J(string text) => JsonNode.Parse(text)!;

    private static byte[] Zip(string version, params (string Path, string Text)[] more)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var (p, t) in new[] { (Exe, version), ("README.md", "read me " + version), ("housecarl/server/rules.json", "rules") }.Concat(more))
                using (var w = new StreamWriter(z.CreateEntry("houseCARL/" + p).Open())) w.Write(t);
        return m.ToArray();
    }

    private static JsonObject Release(ToolGetTests.Server s, string version, byte[] zip, string? sum = null) => new()
    {
        ["tag_name"] = "v" + version, ["draft"] = false, ["prerelease"] = false, ["html_url"] = $"{s.Root}{Repo}/releases/tag/v{version}",
        ["assets"] = new JsonArray(new JsonObject
        {
            ["name"] = $"houseCARL-{version}.zip", ["state"] = "uploaded", ["size"] = zip.Length, ["digest"] = "sha256:" + (sum ?? Convert.ToHexStringLower(SHA256.HashData(zip))),
            ["browser_download_url"] = $"{s.Root}{Repo}/releases/download/v{version}/houseCARL-{version}.zip",
        }),
    };

    private static string ZipPath(string version) => $"{Repo}/releases/download/v{version}/houseCARL-{version}.zip";

    private static void Publish(ToolGetTests.Server s, params JsonObject[] releases)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(new JsonArray(releases).ToJsonString());
        foreach (var q in new[] { "", "?per_page=10", "?per_page=20", "?per_page=30", "?per_page=100" }) s.File($"/repos{Repo}/releases{q}", body);
    }

    private static int Looks(ToolGetTests.Server s) { lock (s.Asked) return s.Asked.Count(a => a.StartsWith("/repos/")); }
    private static int Downloads(ToolGetTests.Server s) { lock (s.Asked) return s.Asked.Count(a => a.Contains("/download/")); }

    /// <summary>houseCARL 1.0.0 put in by Concord, with the person's settings beside it; 1.1.0 is out and Concord has looked.</summary>
    private static void Have(Action<ToolGetTests.Server> body, bool looked = true) => ToolGetTests.With((root, s, _) =>
    {
        try
        {
            ToolNewer.ServerOverride = s.Root;
            // the made-up program answers with the version written in it; "bad" does not start
            // "tools" also asks for programs of this PC (ffmpeg from PATH): those are not read, started or changed
            ToolInstall.ProbeOverride = (_, exe) => !Inside(exe) ? (true, "not looked at (test)") : !File.Exists(exe) ? (false, "it is not there") : File.ReadAllText(exe) is var v && v.Contains("bad") ? (false, "it ended with code 1") : (true, $"it answered (houseCARL {v})");
            Concord.Cli.Program.ToolsNewerAsk = _ => null;
            var zip = Path.Combine(root, "houseCARL-1.0.0.zip");
            File.WriteAllBytes(zip, Zip("1.0.0"));
            var (code, text, err) = ToolGetTests.Cli("tools", "install", zip, "--offline", "--json");
            Assert.Equal(0, code, text + err);
            File.WriteAllText(Settings, "my settings");
            Offer(s, Zip("1.1.0"));
            if (looked) Assert.Equal(0, ToolGetTests.Cli("tools", "newer", "--online").Code, "the look");
            body(s);
        }
        finally
        {
            ToolNewer.ServerOverride = null;
            ToolNewer.Now = () => DateTime.UtcNow;
            ToolUpdate.FreeOverride = null;
            ToolInstall.FailAt = null;
        }
    });

    /// <summary>Is this file in the made-up tools folder? A test may only change or delete those.</summary>
    private static bool Inside(string file) =>
        Path.GetFullPath(file).StartsWith(Path.GetFullPath(Tools) + "\\", StringComparison.OrdinalIgnoreCase) &&
        Path.GetFullPath(Tools).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase);

    /// <summary>What a virus scanner does with a program it does not like.</summary>
    private static void TakeAway(string exe)
    {
        if (Inside(exe)) File.Delete(ToolGetTests.InTemp(exe));
    }

    private static void Offer(ToolGetTests.Server s, byte[] zip, string version = "1.1.0", string? sum = null)
    {
        Publish(s, Release(s, version, zip, sum));
        s.File(ZipPath(version), zip);
    }

    private static (int Code, JsonNode J) Run(params string[] args)
    {
        var (code, text, err) = ToolGetTests.Cli([.. args, "--json"]);
        Assert.True(text.Length > 0, "an answer: " + err);
        return (code, J(text));
    }

    private static JsonNode Row() => Run("tools").J["tools"]!.AsArray().First(t => (string?)t!["name"] == "housecarl")!["update"]!;
    private static string[] Kept() => Directory.GetDirectories(Tools, "houseCARL.kept-before-*");

    private static void Untouched(string what)
    {
        Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), what + ": the old program");
        Assert.Equal("my settings", File.ReadAllText(Settings), what + ": the settings");
        Assert.False(Directory.Exists(Path.Combine(Tools, ".incoming")), what + ": nothing left in .incoming");
        Assert.Equal("houseCARL", string.Join("|", Directory.GetDirectories(Tools).Select(Path.GetFileName)), what + ": only its folder");
        Assert.Equal("1.0.0", (string?)Row()["version"], what + ": the row");
        Assert.True((bool)Row()["by_concord"]!, what + ": still Concord's own copy");
    }

    // ---------------- noticing ----------------

    [Test]
    public static void A_newer_version_is_said_once_a_day_in_one_line() => Have(s =>
    {
        var (_, j) = Run("tools", "newer", "--online");
        Assert.Equal("looked", (string?)j["state"], "first look");
        var u = j["tools"]!.AsArray().Single()!["update"]!;
        Assert.Equal("houseCARL 1.1.0 is out. You have 1.0.0.", (string?)u["line"], "the line");
        Assert.True((bool)u["newer"]!["can"]!, "one press");
        Assert.Equal("today", (string?)Run("tools", "newer", "--online").J["state"], "second look");
        Assert.Equal(1, Looks(s), "asked once");
        ToolNewer.Now = () => DateTime.UtcNow.AddHours(23);
        Run("tools", "newer", "--online");
        Assert.Equal(1, Looks(s), "still once after 23 hours");
        ToolNewer.Now = () => DateTime.UtcNow.AddHours(25);
        Run("tools", "newer", "--online");
        Assert.Equal(2, Looks(s), "again the next day");
        Assert.Contains("concord tools update housecarl", ToolGetTests.Cli("tools").Text, "the text list");
        Assert.Equal(0, Downloads(s), "looking downloads nothing");
    }, looked: false);

    [Test]
    public static void Never_asks_nobody_and_Ask_needs_a_yes() => Have(s =>
    {
        Assert.Equal("ask", (string?)Run("tools", "newer").J["state"], "nobody said yes");
        Concord.Cli.Program.ToolsNewerAsk = _ => false;
        Assert.Equal("ask", (string?)Run("tools", "newer").J["state"], "a no");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        Assert.Equal("offline", (string?)Run("tools", "newer", "--online").J["state"], "Never beats --online");
        Assert.Equal(0, Looks(s), "asked nobody");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
        Concord.Cli.Program.ToolsNewerAsk = _ => true;
        Assert.Equal("looked", (string?)Run("tools", "newer").J["state"], "a yes");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        var (code, j) = Run("tools", "update", "housecarl");
        Assert.Equal((17, "offline"), (code, (string?)j["state"]), "no download either");
        Assert.Equal(0, Downloads(s), "nothing downloaded");
        Untouched("offline");
    }, looked: false);

    [Test]
    public static void A_server_that_answers_wrongly_changes_nothing() => Have(s =>
    {
        s.Paths.Clear();
        var (code, j) = Run("tools", "newer", "--online");
        Assert.Equal((16, "failed"), (code, (string?)j["state"]), "404");
        Assert.True(j["tools"]![0]!["update"]!["newer"] is null, "nothing to offer");
        ToolNewer.Now = () => DateTime.UtcNow.AddDays(2);
        foreach (var q in new[] { "", "?per_page=10", "?per_page=20", "?per_page=30", "?per_page=100" }) s.File($"/repos{Repo}/releases{q}", "<html>"u8.ToArray());
        Assert.Equal("failed", (string?)Run("tools", "newer", "--online").J["state"], "no JSON");
        Untouched("wrong answers");
    }, looked: false);

    [Test]
    public static void Only_a_finished_higher_release_with_its_own_zip_counts() => Have(s =>
    {
        var zip = Zip("x");
        JsonObject With(string v, Action<JsonObject> change) { var r = Release(s, v, zip); change(r); return r; }
        void Next(params JsonObject[] r) { Publish(s, r); var t = ToolNewer.Now().AddDays(2); ToolNewer.Now = () => t; Run("tools", "newer", "--online"); }

        Next(Release(s, "0.9.0", zip), Release(s, "1.0.0", zip));
        Assert.True(Row()["newer"] is null, "older or the same is not newer");
        Next(With("2.0.0", r => r["draft"] = true), With("3.0.0", r => r["prerelease"] = true), With("4.0.0-beta", _ => { }));
        Assert.True(Row()["newer"] is null, "drafts and test versions");
        Next(Release(s, "1.9.0", zip), Release(s, "1.10.0", zip), Release(s, "1.2.0", zip));
        Assert.Equal("1.10.0", (string?)Row()["newer"]!["version"], "1.10 is higher than 1.9");
        foreach (var (what, change) in new (string, Action<JsonObject>)[]
        {
            ("no file", r => r["assets"] = new JsonArray()), ("another name", r => r["assets"]![0]!["name"] = "Source.zip"),
            ("no sum", r => r["assets"]![0]!["digest"] = null), ("another place", r => r["assets"]![0]!["browser_download_url"] = "https://example.org/houseCARL-5.0.0.zip"),
        })
        {
            Next(With("5.0.0", change));
            var n = Row()["newer"]!;
            Assert.False((bool)n["can"]!, what);
            Assert.True(((string?)n["page"])!.EndsWith("/releases/tag/v5.0.0"), what + ": where it is");
            Assert.Equal("yours", (string?)Run("tools", "update", "housecarl").J["state"], what);
        }
        Assert.Equal(0, Downloads(s), "nothing downloaded");
        Untouched("no usable release");
    });

    // ---------------- the update ----------------

    [Test]
    public static void One_press_updates_and_keeps_settings_and_the_old_copy() => Have(s =>
    {
        var (code, j) = Run("tools", "update", "housecarl", "--dry-run");
        Assert.Equal((0, "check"), (code, (string?)j["state"]), j.ToJsonString());
        Assert.Equal(0, Downloads(s), "a dry run downloads nothing");
        Untouched("dry run");

        (code, j) = Run("tools", "update", "housecarl");
        Assert.Equal((0, "done"), (code, (string?)j["state"]), j.ToJsonString());
        Assert.Equal("1.1.0", File.ReadAllText(ProgramFile), "the new program");
        Assert.Equal("my settings", File.ReadAllText(Settings), "the settings came along");
        var kept = Kept().Single();
        Assert.Equal("1.0.0", File.ReadAllText(Path.Combine(kept, Exe)), "the old copy is kept");
        Assert.False(Directory.Exists(Path.Combine(Tools, ".incoming")), "no download left");
        var row = Row();
        Assert.Equal(("1.1.0", "1.0.0", false), ((string?)row["version"], (string?)row["before"], (bool)row["before_is_newer"]!), "the row");
        Assert.True(row["newer"] is null && row["line"] is null, "nothing more to say");
        Assert.Equal("none", (string?)Run("tools", "update", "housecarl").J["state"], "a second press");
        Assert.Equal(1, Looks(s), "one look for all of it");
    });

    [Test]
    public static void Only_one_version_before_is_kept() => Have(s =>
    {
        Run("tools", "update", "housecarl");
        Offer(s, Zip("1.2.0"), "1.2.0");
        ToolNewer.Now = () => DateTime.UtcNow.AddDays(2);
        var again = Run("tools", "update", "housecarl").J;
        Assert.Equal("done", (string?)again["state"], "update looks by itself when a day is over: " + again.ToJsonString());
        Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(Kept().Single(), Exe)), "the one before");
    });

    [Test]
    public static void A_bad_download_changes_nothing() => Have(s =>
    {
        void Bad(string what) { var (code, j) = Run("tools", "update", "housecarl"); Assert.Equal((16, "failed"), (code, (string?)j["state"]), what + j.ToJsonString()); Untouched(what); }
        var zip = Zip("1.1.0");
        var other = (byte[])zip.Clone();
        other[^30] ^= 1;
        s.File(ZipPath("1.1.0"), other);
        Bad("wrong sum");
        s.File(ZipPath("1.1.0"), zip[..^50], zip.Length);
        Bad("cut off");
        s.File(ZipPath("1.1.0"), [.. zip, 0]);
        Bad("too long");
        s.Paths.Remove(ZipPath("1.1.0"));
        Bad("gone");
        ToolUpdate.FreeOverride = _ => 1000;
        var before = Downloads(s);
        Bad("no room");
        Assert.Equal(before, Downloads(s), "no room: not even downloaded");
    });

    [Test]
    public static void A_zip_with_a_bad_path_or_no_program_changes_nothing()
    {
        foreach (var zip in new[] { Zip("1.1.0", ("../../../evil.exe", "x")), new Func<byte[]>(() =>
        {
            var m = new MemoryStream();
            using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) using (var w = new StreamWriter(z.CreateEntry("houseCARL/README.md").Open())) w.Write("x");
            return m.ToArray();
        })() })
            Have(s =>
            {
                Offer(s, zip);
                var t = DateTime.UtcNow.AddDays(2);
                ToolNewer.Now = () => t;
                Assert.Equal("failed", (string?)Run("tools", "update", "housecarl").J["state"], "refused");
                Untouched("a bad zip");
            });
    }

    [Test]
    public static void One_that_does_not_start_never_takes_the_place() => Have(s =>
    {
        Offer(s, Zip("1.1.0 bad"));
        var t = DateTime.UtcNow.AddDays(2);
        ToolNewer.Now = () => t;
        var (code, j) = Run("tools", "update", "housecarl");
        Assert.Equal((13, "rollback"), (code, (string?)j["state"]), j.ToJsonString());
        Assert.Contains("1.0.0 is in use as before", (string)j["message"]!, "says so");
        Untouched("did not start");
    });

    [Test]
    public static void One_that_starts_beside_but_not_in_its_place_goes_back() => Have(s =>
    {
        var probe = ToolInstall.ProbeOverride!;
        ToolInstall.ProbeOverride = (t, exe) => exe == ProgramFile && File.ReadAllText(exe) == "1.1.0" ? (false, "it ended with code 1") : probe(t, exe);
        var (code, j) = Run("tools", "update", "housecarl");
        Assert.Equal((13, "rollback"), (code, (string?)j["state"]), j.ToJsonString());
        Untouched("did not start in its place");
    });

    [Test]
    public static void A_virus_scanner_that_takes_the_program_changes_nothing() => Have(s =>
    {
        var probe = ToolInstall.ProbeOverride!;
        ToolInstall.ProbeOverride = (t, exe) => { var r = probe(t, exe); if (exe != ProgramFile) TakeAway(exe); return r; };
        var (_, j) = Run("tools", "update", "housecarl");
        Assert.Equal("rollback", (string?)j["state"], j.ToJsonString());
        Assert.Contains("virus scanner", (string)j["message"]!, "names the likely reason");
        Untouched("taken beside");
        ToolInstall.ProbeOverride = (t, exe) => { var r = probe(t, exe); if (exe == ProgramFile && r.Item2.Contains("1.1.0")) TakeAway(exe); return r; };
        Assert.Equal("rollback", (string?)Run("tools", "update", "housecarl").J["state"], "taken in its place");
        Untouched("taken in its place");
    });

    [Test]
    public static void A_program_of_this_pc_is_never_touched_by_these_tests() => Have(s =>
    {
        // a stand-in for the real one, first in PATH, outside the made-up tools folder
        var dir = Directory.CreateTempSubdirectory("concord-toolget-path-").FullName;
        var path = Environment.GetEnvironmentVariable("PATH");
        var theirs = Path.Combine(dir, "ffmpeg.exe");
        File.WriteAllText(theirs, "theirs");
        try
        {
            Environment.SetEnvironmentVariable("PATH", dir + ";" + path);
            var probe = ToolInstall.ProbeOverride!;
            var asked = false;
            ToolInstall.ProbeOverride = (t, exe) => { asked |= exe == theirs; var r = probe(t, exe); if (exe != ProgramFile) TakeAway(exe); return r; };
            Run("tools");
            Assert.True(asked, "the listing asks for the one in PATH");
            Assert.Equal("theirs", File.ReadAllText(theirs), "and it is still there");
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); Directory.Delete(ToolGetTests.InTemp(dir), true); }
    });

    [Test]
    public static void A_running_program_is_not_replaced() => Have(s =>
    {
        using (File.Open(ProgramFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            foreach (var verb in new[] { "update", "back" })
            {
                var (code, j) = Run("tools", verb, "housecarl");
                if (verb == "update") Assert.Equal((3, "busy"), (code, (string?)j["state"]), j.ToJsonString());
                else Assert.Equal("none", (string?)j["state"], "nothing kept yet");
            }
        }
        Assert.Equal(0, Downloads(s), "not downloaded for nothing");
        Untouched("running");
    });

    [Test]
    public static void A_program_started_while_the_new_one_was_tried_is_not_replaced() => Have(s =>
    {
        var probe = ToolInstall.ProbeOverride!;
        FileStream? held = null;
        ToolInstall.ProbeOverride = (t, exe) => { held ??= File.Open(ProgramFile, FileMode.Open, FileAccess.Read, FileShare.Read); return probe(t, exe); };
        try { Assert.Equal("busy", (string?)Run("tools", "update", "housecarl").J["state"], "in use"); }
        finally { held?.Dispose(); }
        Untouched("started meanwhile");
    });

    [Test]
    public static void Two_Concords_do_not_change_it_at_once() => Have(s =>
    {
        using (new FileStream(ToolInstall.LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
        {
            Assert.Equal((3, "busy"), (Run("tools", "update", "housecarl") is var (c, j) ? c : -1, (string?)j["state"]), "update");
            Assert.Equal(3, Run("tools", "remove", "housecarl").Code, "remove");
        }
        Untouched("the other one");
    });

    /// <summary>A step that fails is put right at once; one the power cut stopped is put right by the next look.</summary>
    [Test]
    public static void Every_step_can_fail_or_be_cut_off()
    {
        foreach (var step in new[] { "record", "move-aside", "move-in", "keep" })
            Have(s =>
            {
                ToolInstall.FailAt = at => { if (at == step) throw new IOException("made up"); };
                var j = Run("tools", "update", "housecarl").J;
                Assert.True((string?)j["state"] is "failed" or "busy", step + j.ToJsonString());
                ToolInstall.FailAt = null;
                Untouched("failed at " + step);
            });
        foreach (var step in new[] { "move-aside", "move-in", "keep", "old-back" })
            Have(s =>
            {
                var cut = false;
                // no catch in the product takes this one, as nothing runs after the power is gone
                ToolInstall.FailAt = at =>
                {
                    if (at == step) cut = true;
                    if (cut) throw new OutOfMemoryException("power cut");
                    if (step == "old-back" && at == "move-in") throw new IOException("made up");
                };
                try { ToolGetTests.Cli("tools", "update", "housecarl", "--json"); } catch (OutOfMemoryException) { }
                Assert.True(cut, step + " was reached");
                ToolInstall.FailAt = null;
                Run("tools");
                Untouched("cut off at " + step);
                Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], step + ": and it works the next time");
            });
        // the second record: 1 = the switch begins, 2 = it is over
        Have(s =>
        {
            var n = 0;
            ToolInstall.FailAt = at => { if (at == "record" && ++n == 2) throw new OutOfMemoryException("power cut"); };
            try { ToolGetTests.Cli("tools", "update", "housecarl", "--json"); } catch (OutOfMemoryException) { }
            Assert.Equal(2, n, "the last record was reached");
            Assert.Equal(1, Kept().Length, "the old one was renamed already");
            ToolInstall.FailAt = null;
            Run("tools");
            Untouched("cut off before the last note");
        });
    }

    [Test]
    public static void An_old_copy_that_cannot_go_back_yet_is_never_lost() => Have(s =>
    {
        ToolInstall.FailAt = at => { if (at is "move-in" or "old-back") throw new IOException("made up"); };
        var j = Run("tools", "update", "housecarl").J;
        Assert.Equal("failed", (string?)j["state"], j.ToJsonString());
        Assert.Contains("houseCARL.old-", (string)j["message"]!, "says where the old copy is");
        var zip = Path.Combine(Path.GetDirectoryName(Tools)!, "..", "houseCARL-1.0.0.zip");
        Assert.Equal("busy", (string?)Run("tools", "install", zip, "--offline").J["state"], "no install over an unfinished change");
        Assert.Equal(1, Directory.GetDirectories(Tools, "houseCARL.old-*").Length, "still there");
        ToolInstall.FailAt = null;
        Run("tools");
        Untouched("put back later");
    });

    // ---------------- whose copy it is ----------------

    [Test]
    public static void A_copy_the_person_put_there_is_never_changed() => Have(s =>
    {
        // their own folder, set by hand
        var mine = Path.Combine(Path.GetDirectoryName(Tools)!, "mine", "housecarl-mcp.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "1.0.0");
        var remembered = ToolFinder.Remembered("housecarl");
        ToolFinder.Remember("housecarl", mine);
        var (code, j) = Run("tools", "update", "housecarl");
        Assert.Equal("yours", (string?)j["state"], j.ToJsonString());
        Assert.Equal(11, code, "code");
        Assert.True(((string?)j["page"])!.EndsWith("/releases/tag/v1.1.0"), "where the new one is");
        Assert.Equal("1.0.0", File.ReadAllText(mine), "theirs is as it was");
        ToolFinder.Remember("housecarl", remembered!);

        // Concord's own copy, but with another program file in it
        File.WriteAllText(ProgramFile, "1.0.0 mine");
        Assert.False((bool)Row()["by_concord"]!, "no longer as Concord left it");
        Assert.True((string?)Run("tools", "update", "housecarl").J["state"] is "yours" or "none", "not changed");
        Assert.Equal("1.0.0 mine", File.ReadAllText(ProgramFile), "theirs stays");
        Assert.Equal(0, Downloads(s), "nothing downloaded");
    });

    [Test]
    public static void Files_the_person_changed_or_added_come_along() => Have(s =>
    {
        File.WriteAllText(Path.Combine(Own, "README.md"), "my words");
        File.WriteAllText(Path.Combine(Own, "housecarl", "server", "rules.json"), "my rules");
        Directory.CreateDirectory(Path.Combine(Own, "notes"));
        File.WriteAllText(Path.Combine(Own, "notes", "a.txt"), "a note");
        File.SetAttributes(Path.Combine(Own, "notes", "a.txt"), FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(Own, "extra.dll"), "x");
        var (_, j) = Run("tools", "update", "housecarl");
        Assert.Equal("done", (string?)j["state"], j.ToJsonString());
        Assert.Equal("my rules", File.ReadAllText(Path.Combine(Own, "housecarl", "server", "rules.json")), "the release has the same file as before: theirs");
        Assert.Equal("read me 1.1.0", File.ReadAllText(Path.Combine(Own, "README.md")), "the release has a new one: that one");
        Assert.Equal("my words", File.ReadAllText(Path.Combine(Own, "README.md.yours")), "theirs beside it");
        Assert.Equal("a note", File.ReadAllText(Path.Combine(Own, "notes", "a.txt")), "their own file");
        Assert.False(File.Exists(Path.Combine(Own, "extra.dll")), "no foreign program file in the new copy");
        Assert.Equal(2, j["notes"]!.AsArray().Count, "both are said: " + j["notes"]!.ToJsonString());
        File.SetAttributes(Path.Combine(Own, "notes", "a.txt"), FileAttributes.Normal);
        File.SetAttributes(Path.Combine(Kept().Single(), "notes", "a.txt"), FileAttributes.Normal);
    });

    // ---------------- the way back ----------------

    [Test]
    public static void Back_brings_the_version_before_and_forward_again() => Have(s =>
    {
        Assert.Equal("none", (string?)Run("tools", "back", "housecarl").J["state"], "nothing kept yet");
        Run("tools", "update", "housecarl");
        File.WriteAllText(Settings, "newer settings");
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", "1");
        Assert.Equal("check", (string?)Run("tools", "back", "housecarl", "--dry-run").J["state"], "dry run");
        Assert.Equal("1.1.0", File.ReadAllText(ProgramFile), "a dry run changes nothing");
        var (_, j) = Run("tools", "back", "housecarl");
        Assert.Equal("done", (string?)j["state"], j.ToJsonString());
        Assert.Equal(("1.0.0", "newer settings"), (File.ReadAllText(ProgramFile), File.ReadAllText(Settings)), "the old program, today's settings");
        var row = Row();
        Assert.Equal(("1.1.0", true), ((string?)row["before"], (bool)row["before_is_newer"]!), "the newer one is kept");
        Assert.True(row["newer"] is null, "not offered again: the person just went back from it");
        Assert.Equal("done", (string?)Run("tools", "back", "housecarl").J["state"], "forward again");
        Assert.Equal("1.1.0", File.ReadAllText(ProgramFile), "the newer one");
        Assert.Equal(1, Kept().Length, "one kept copy");
        Assert.False(Directory.Exists(Path.Combine(Tools, ".incoming")), "nothing left over");
    });

    [Test]
    public static void Back_takes_the_old_settings_when_todays_do_not_work() => Have(s =>
    {
        Run("tools", "update", "housecarl");
        File.WriteAllText(Settings, "too new");
        var probe = ToolInstall.ProbeOverride!;
        ToolInstall.ProbeOverride = (t, exe) => Inside(exe) && File.ReadAllText(exe) == "1.0.0" && File.ReadAllText(Path.Combine(Path.GetDirectoryName(exe)!, "houseCARL.user.json")) == "too new" ? (false, "it ended with code 1") : probe(t, exe);
        var (_, j) = Run("tools", "back", "housecarl");
        Assert.Equal("done", (string?)j["state"], j.ToJsonString());
        Assert.Equal("my settings", File.ReadAllText(Settings), "the ones it had");
        Assert.True(j["notes"]!.AsArray().Any(n => ((string)n!).Contains("settings")), "says so");
        Assert.Equal("too new", File.ReadAllText(Path.Combine(Kept().Single(), "housecarl", "server", "houseCARL.user.json")), "today's are not lost");
        ToolInstall.ProbeOverride = probe;
        Assert.Equal("done", (string?)Run("tools", "back", "housecarl").J["state"], "and forward again");
        Assert.True(Directory.GetDirectories(Tools, "houseCARL.*").Any(d => Path.Combine(d, "housecarl", "server", "houseCARL.user.json") is var f && File.Exists(f) && File.ReadAllText(f) == "too new")
            || File.ReadAllText(Settings) == "too new", "also not by the next change");
    });

    [Test]
    public static void Back_that_does_not_start_stays_on_the_newer_one() => Have(s =>
    {
        Run("tools", "update", "housecarl");
        var probe = ToolInstall.ProbeOverride!;
        ToolInstall.ProbeOverride = (t, exe) => Inside(exe) && File.ReadAllText(exe) == "1.0.0" ? (false, "it ended with code 1") : probe(t, exe);
        Assert.Equal((13, "rollback"), (Run("tools", "back", "housecarl") is var (c, j) ? c : -1, (string?)j["state"]), "back");
        Assert.Equal("1.1.0", File.ReadAllText(ProgramFile), "the newer one stays");
        Assert.Equal("1.0.0", (string?)Row()["before"], "the old one is still kept");
        File.WriteAllText(Path.Combine(Kept().Single(), Exe), "changed");
        Assert.True((string?)Run("tools", "back", "housecarl").J["state"] is "failed", "a changed kept copy is not used");
    });

    [Test]
    public static void Remove_takes_the_kept_copy_too() => Have(s =>
    {
        Run("tools", "update", "housecarl");
        Assert.Equal("removed", (string?)Run("tools", "remove", "housecarl").J["state"], "removed");
        Assert.Equal(0, Directory.GetDirectories(Tools).Length, "no folder left");
        var zip = Path.Combine(Path.GetDirectoryName(Tools)!, "..", "houseCARL-1.0.0.zip");
        Assert.Equal("done", (string?)Run("tools", "install", zip, "--offline").J["state"], "in again");
        Assert.True(Row()["before"] is null, "a fresh start");
    });

    [Test]
    public static void A_damaged_note_means_hands_off() => Have(s =>
    {
        foreach (var text in new[] { "", "{", "[]", "{\"housecarl\":{\"now\":{\"program\":\"..\\\\..\\\\x.exe\"}}}" })
        {
            File.WriteAllText(ToolGetTests.InTemp(ToolRecord.BookFile), text);
            Assert.False((bool)Row()["by_concord"]!, "not known: " + text);
            Assert.Equal("yours", (string?)Run("tools", "update", "housecarl").J["state"], text);
        }
        File.WriteAllText(ToolGetTests.InTemp(ToolNewer.StoreFile), "{");
        Assert.True(Row()["newer"] is null, "a damaged answer is no answer");
        Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), "unchanged");
    });

    [Test]
    public static void Tools_without_a_known_source_only_get_their_page() => Have(s =>
    {
        Assert.Equal("none", (string?)Run("tools", "update", "resaver").J["state"], "resaver");
        foreach (var t in new[] { "resaver", "ffmpeg", "pitfalls", "7z", "eslifier" }) Assert.True(ToolNewer.SourceOf(t) is null, t);
    });

    // ---------------- what the second reader found ----------------

    private static void CutAt(string step, int nth = 1)
    {
        var n = 0;
        ToolInstall.FailAt = at => { if (at == step && ++n >= nth) throw new OutOfMemoryException("power cut"); };
        try { ToolGetTests.Cli("tools", "update", "housecarl", "--json"); } catch (OutOfMemoryException) { }
        Assert.True(n >= nth, step + " was reached");
        ToolInstall.FailAt = null;
    }

    /// <summary>The power went while the new one was in place but not proven; it was used for days, then Concord looks.</summary>
    [Test]
    public static void What_changed_in_the_new_copy_after_a_power_cut_is_kept() => Have(s =>
    {
        CutAt("record", 2);
        Assert.Equal("1.1.0", File.ReadAllText(ProgramFile), "the new one is in place");
        File.WriteAllText(Settings, "changed days later");
        File.WriteAllText(Path.Combine(Own, "mine.txt"), "mine");
        var (_, j) = Run("tools");
        Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), "the proven one is back");
        Assert.Equal("changed days later", File.ReadAllText(Settings), "with the settings of today");
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Own, "mine.txt")), "and the new file");
        var used = Directory.GetDirectories(Tools, "houseCARL.used-*").Single();
        Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(used, "housecarl", "server", "housecarl-mcp.exe")), "the used copy is not deleted");
        Assert.Contains(Path.GetFileName(used), j["recovered"]!.ToJsonString(), "said where it is");
        Run("tools");
        Assert.True(Directory.Exists(used), "nor the next time");
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "and the update works");
    });

    [Test]
    public static void A_copy_the_person_unpacked_after_a_power_cut_stays() => Have(s =>
    {
        CutAt("move-in");
        Assert.False(Directory.Exists(Own), "no folder at that moment");
        Directory.CreateDirectory(Path.GetDirectoryName(ProgramFile)!);
        File.WriteAllText(ProgramFile, "9.9.9");
        for (var i = 0; i < 2; i++)
        {
            Run("tools");
            Assert.Equal("9.9.9", File.ReadAllText(ProgramFile), "theirs stays");
            Assert.Equal("1.0.0", File.ReadAllText(Path.Combine(Directory.GetDirectories(Tools, "houseCARL.yours-*").Single(), Exe)), "Concord's old one too");
        }
        Assert.False((bool)Row()["by_concord"]!, "it is theirs");
    });

    [Test]
    public static void The_copy_in_use_comes_back_and_not_an_older_one() => Have(s =>
    {
        var older = Path.Combine(Tools, "houseCARL.old-20260101-120000");
        Directory.CreateDirectory(Path.Combine(older, "housecarl", "server"));
        File.WriteAllText(Path.Combine(older, "housecarl", "server", "housecarl-mcp.exe"), "0.1.0");
        Directory.Move(Own, Own + ".busy-check-1");
        Run("tools");
        Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), "the one in use");
        Assert.Equal("my settings", File.ReadAllText(Settings), "with its settings");
        Assert.True(Directory.Exists(older), "the older one stays where it was");
    });

    [Test]
    public static void A_second_update_overwrites_none_of_the_persons_files() => Have(s =>
    {
        const string config = "housecarl/server/config.json";
        var mine = Path.Combine(Own, "housecarl", "server", "config.json");
        Offer(s, Zip("1.1.0", (config, "one")));
        File.WriteAllText(mine, "my first");
        File.WriteAllText(Path.Combine(Own, "own.dll"), "x");
        ToolNewer.Now = () => DateTime.UtcNow.AddDays(2);
        Run("tools", "newer", "--online");
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "1.1.0");
        Assert.Equal("my first", File.ReadAllText(mine + ".yours"), "beside it");
        File.WriteAllText(mine, "my second");
        Offer(s, Zip("1.2.0", (config, "two")), "1.2.0");
        ToolNewer.Now = () => DateTime.UtcNow.AddDays(4);
        Run("tools", "newer", "--online");
        var (_, j) = Run("tools", "update", "housecarl");
        Assert.Equal("done", (string?)j["state"], j.ToJsonString());
        Assert.Equal("two", File.ReadAllText(mine), "the new one");
        Assert.Equal("my first", File.ReadAllText(mine + ".yours"), "the first edit");
        Assert.Equal("my second", File.ReadAllText(mine + ".yours-2"), "and the second");
        Assert.Contains("config.json.yours-2", j["notes"]!.ToJsonString(), "said by its name");
        Assert.True(Directory.GetDirectories(Tools, "houseCARL.yours-*").Any(k => File.Exists(Path.Combine(k, "own.dll"))), "their own program file is not thrown away with the old copy");
        Assert.Contains("own.dll", j["notes"]!.ToJsonString(), "and it is said");
    });

    [Test]
    public static void A_note_that_is_held_by_another_program_does_not_stop_the_way_back() => Have(s =>
    {
        FileStream? hold = null;
        var n = 0;
        ToolInstall.FailAt = at => { if (at == "record" && ++n == 2) hold = new(ToolRecord.BookFile, FileMode.Open, FileAccess.Read, FileShare.None); };
        try
        {
            var j = Run("tools", "update", "housecarl").J;
            Assert.Equal("failed", (string?)j["state"], j.ToJsonString());
            Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), "back although the note could not be written");
        }
        finally { hold?.Dispose(); ToolInstall.FailAt = null; }
        Untouched("the note is free again");

        CutAt("move-in");
        using (new FileStream(ToolRecord.BookFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains("could not read", Run("tools").J["recovered"]!.ToJsonString(), "says so");
            Assert.Equal(1, Directory.GetDirectories(Tools, "houseCARL.old-*").Length, "and touches nothing");
        }
        Run("tools");
        Untouched("read again");
    });

    [Test]
    public static void Stop_during_the_switch_waits_for_its_end() => Have(s =>
    {
        var stop = Path.Combine(Path.GetDirectoryName(Tools)!, "cancel");
        var before = Environment.GetEnvironmentVariable("CONCORD_CANCEL_FILE");
        var probe = ToolInstall.ProbeOverride!;
        ToolInstall.ProbeOverride = (t, exe) =>
        {
            if (exe.StartsWith(Own + "\\")) { File.WriteAllText(stop, ""); Thread.Sleep(250); Cancel.Check(); }
            return probe(t, exe);
        };
        Environment.SetEnvironmentVariable("CONCORD_CANCEL_FILE", stop);
        try
        {
            var j = Run("tools", "update", "housecarl").J;
            Assert.Equal("done", (string?)j["state"], j.ToJsonString());
            Assert.Equal("1.1.0", File.ReadAllText(ProgramFile), "the new one is in");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_CANCEL_FILE", before); Cancel.Reset(); }
    });

    [Test]
    public static void A_folder_left_by_a_cut_off_change_is_not_taken_for_the_program() => Have(s =>
    {
        CutAt("move-in");
        Assert.False(ToolFinder.Find("housecarl").Path?.Contains(".old-") == true, "not found in the folder moved aside");
        // straight to the update, without a look at the tools before
        var (_, j) = Run("tools", "update", "housecarl");
        Assert.Equal("done", (string?)j["state"], j.ToJsonString());
        Assert.Equal("my settings", File.ReadAllText(Settings), "the settings");
    });

    [Test]
    public static void A_folder_the_busy_check_could_not_rename_back_is_put_back_or_said() => Have(s =>
    {
        var n = 0;
        ToolInstall.FailAt = at => { if (at == "busy-back" && ++n == 1) throw new IOException("made up"); };
        var j = Run("tools", "update", "housecarl").J;
        Assert.Equal("failed", (string?)j["state"], j.ToJsonString());
        Assert.True(Directory.Exists(Own), "put back at once");
        Assert.Contains("is back", (string)j["message"]!, "said");
        ToolInstall.FailAt = at => { if (at is "busy-back" or "recover-move") throw new IOException("made up"); };
        j = Run("tools", "update", "housecarl").J;
        Assert.False(((string)j["message"]!).Contains("Nothing was changed"), "the folder is missing: " + j["message"]);
        ToolInstall.FailAt = null;
        Run("tools");
        Untouched("free again");
    });

    [Test]
    public static void An_odd_version_is_no_version()
    {
        Assert.True(ToolNewer.Number("v1.٢") is null, "other digits");
        Assert.True(ToolNewer.Number("v1.2") is not null, "plain ones");
    }

    /// <summary>The tools folder exactly as it is at each step, half-made folders too, as a killed Concord leaves it.</summary>
    [Test]
    public static void A_killed_Concord_leaves_nothing_that_cannot_be_put_right() => Have(s =>
    {
        var shots = Path.Combine(Path.GetDirectoryName(Tools)!, "shots");
        var steps = new List<string>();
        void Shot(string at)
        {
            Copy(Tools, Path.Combine(shots, $"{steps.Count:00}"));
            steps.Add(at);
        }
        var probe = ToolInstall.ProbeOverride!;
        ToolInstall.ProbeOverride = (t, exe) => { Shot("start"); return probe(t, exe); };
        ToolInstall.FailAt = Shot;
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "a good update");
        ToolInstall.FailAt = null;
        ToolInstall.ProbeOverride = probe;
        Assert.True(steps.Count >= 7, string.Join("|", steps));
        for (var i = 0; i < steps.Count; i++)
        {
            Directory.Delete(Tools, true);
            Copy(Path.Combine(shots, $"{i:00}"), Tools);
            Run("tools");
            Untouched($"killed at {i} {steps[i]}");
        }

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                try { File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f))); }
                catch (IOException) when (Path.GetFileName(f).Contains("lock")) { }
        }
    });

    // ---------------- the second reader's second look ----------------

    /// <summary>Everything under tools\ but the .used- and .failed- folders that is called like the settings.</summary>
    private static string SettingsFiles() => string.Join("|", Directory.GetFiles(Own, "houseCARL.user.json*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    [Test]
    public static void A_new_copy_that_is_still_running_is_put_right_later_with_its_last_settings() => Have(s =>
    {
        CutAt("record", 2);
        File.WriteAllText(Settings, "first");
        var patience = ToolUpdate.Tries;
        ToolUpdate.Tries = 1;
        try { using (new FileStream(ProgramFile, FileMode.Open, FileAccess.Read, FileShare.Read)) { Run("tools"); Run("tools"); } }
        finally { ToolUpdate.Tries = patience; }
        File.WriteAllText(Settings, "last");
        Run("tools");
        Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), "the proven one is back");
        Assert.Equal("last", File.ReadAllText(Settings), "with the last settings");
        Assert.False(SettingsFiles().Contains(".yours"), SettingsFiles());
    });

    [Test]
    public static void A_power_cut_while_settings_are_brought_back_is_put_right() => Have(s =>
    {
        foreach (var step in new[] { "bring-back", "bring-file", "old-back" })
        {
            CutAt("record", 2);
            File.WriteAllText(Settings, "changed " + step);
            var cut = false;
            ToolInstall.FailAt = at => { if (at == step) { cut = true; throw new OutOfMemoryException("power cut"); } };
            try { ToolGetTests.Cli("tools", "--json"); } catch (OutOfMemoryException) { }
            Assert.True(cut, step + " was reached");
            ToolInstall.FailAt = null;
            Run("tools");
            Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), step);
            Assert.Equal("changed " + step, File.ReadAllText(Settings), step);
            Assert.False(SettingsFiles().Contains(".yours") || SettingsFiles().Contains(".concord-new"), SettingsFiles());
        }
    });

    [Test]
    public static void Settings_that_a_power_cut_emptied_do_not_replace_good_ones() => Have(s =>
    {
        foreach (var torn in new[] { new byte[0], new byte[64] })
        {
            CutAt("record", 2);
            File.WriteAllBytes(Settings, torn);
            Run("tools");
            Assert.Equal("my settings", File.ReadAllText(Settings), "the good ones");
        }
        CutAt("record", 2);
        File.WriteAllText(Settings, "half a fi");
        Run("tools");
        Assert.Equal("half a fi", File.ReadAllText(Settings), "Concord cannot know that these are torn");
        Assert.Equal("my settings", File.ReadAllText(Settings + ".before"), "so the ones from before lie beside them");
    });

    [Test]
    public static void A_copy_with_an_own_program_file_stays_after_the_tool_is_removed() => Have(s =>
    {
        File.WriteAllText(Path.Combine(Own, "own.dll"), "x");
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "updated");
        ToolGetTests.Cli("tools", "remove", "housecarl", "--json");
        Run("tools");
        var stays = Directory.GetDirectories(Tools, "houseCARL.yours-*").Single();
        Assert.True(File.Exists(Path.Combine(stays, "own.dll")), "still there, under a name nothing clears");
    });

    [Test]
    public static void A_note_that_cannot_be_read_blocks_no_tool_without_a_change_under_way() => Have(s =>
    {
        using (new FileStream(ToolRecord.BookFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(ToolRecord.Unfinished(ToolFinder.Get("housecarl")), "nothing was moved aside");
            Directory.Move(Own, Own + ".busy-check-1");
            Run("tools");
            Assert.True(Directory.Exists(Own), "a missing folder is put back all the same");
        }
    });

    // ---------------- what the third look found ----------------

    [Test]
    public static void What_cannot_come_along_is_named_and_the_tool_still_works() => Have(s =>
    {
        CutAt("record", 2);
        File.WriteAllText(Settings, "today");
        File.WriteAllText(Path.Combine(Own, "notes.txt"), "a note");
        File.WriteAllText(Path.Combine(Own, "own.dll"), "x");
        // a folder where the file should go
        Directory.CreateDirectory(Path.Combine(Kept().Single(), "notes.txt"));
        var patience = ToolUpdate.Tries;
        ToolUpdate.Tries = 1;
        try
        {
            for (var i = 0; i < 2; i++)
            {
                var said = Run("tools").J["recovered"]!.ToJsonString();
                Assert.Equal("1.0.0", File.ReadAllText(ProgramFile), "the proven one is back: " + said);
                Assert.Equal("today", File.ReadAllText(Settings), "with what could come along");
                Assert.Contains("notes.txt", said, "the one that could not is named");
                Assert.Contains("own.dll", said, "and their own program file");
                var used = Directory.GetDirectories(Tools, "houseCARL.used-*").Single();
                Assert.Equal("a note", File.ReadAllText(Path.Combine(used, "notes.txt")), "it is still there");
            }
        }
        finally { ToolUpdate.Tries = patience; }
        Assert.Equal(0, Directory.GetFiles(Own, "*.concord-new", SearchOption.AllDirectories).Length, "no half file");
    });

    [Test]
    public static void A_removed_tool_does_not_come_back() => Have(s =>
    {
        var zip = Path.Combine(Path.GetDirectoryName(Tools)!, "..", "houseCARL-1.0.0.zip");
        foreach (var (step, nth, theirs) in new[] { ("move-in", 1, false), ("record", 2, false), ("move-in", 1, true) })
        {
            CutAt(step, nth);
            if (theirs)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ProgramFile)!);
                File.WriteAllText(ProgramFile, "9.9.9");
            }
            Assert.Equal("removed", (string?)Run("tools", "remove", "housecarl").J["state"], step);
            Run("tools");
            Assert.False(Directory.Exists(Own), $"{step}, theirs {theirs}: it stays away");
            Assert.Equal(0, Directory.GetDirectories(Tools).Count(d => !Path.GetFileName(d).StartsWith("houseCARL.yours-")), step + ": nothing of Concord's is left");
            Assert.Equal("done", (string?)Run("tools", "install", zip, "--offline").J["state"], step + ": in again");
        }
    });

    [Test]
    public static void A_kept_copy_without_a_note_is_not_thrown_away() => Have(s =>
    {
        File.WriteAllText(Path.Combine(Own, "own.dll"), "x");
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "updated");
        File.WriteAllText(ToolGetTests.InTemp(ToolRecord.BookFile), "{");
        var zip = Path.Combine(Path.GetDirectoryName(Tools)!, "..", "houseCARL-1.0.0.zip");
        Run("tools", "install", zip, "--offline", "--update");
        Assert.True(ToolRecord.For(ToolFinder.Get("housecarl")) != null, "a new note");
        var said = Run("tools").J["recovered"]!.ToJsonString();
        var stays = Directory.GetDirectories(Tools, "houseCARL.yours-*").Single();
        Assert.True(File.Exists(Path.Combine(stays, "own.dll")), "still there");
        Assert.Contains(Path.GetFileName(stays), said, "and said");
        Assert.False((Run("tools").J["recovered"]?.ToJsonString() ?? "").Contains(".yours-"), "once");
    });

    [Test]
    public static void A_note_that_cannot_be_read_blocks_nothing_after_a_finished_update() => Have(s =>
    {
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "updated");
        using (new FileStream(ToolRecord.BookFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(ToolRecord.Unfinished(ToolFinder.Get("housecarl")), "the tool is in its place, the kept copy is only kept");
    });

    // ---------------- what the reader of 25 Dec found ----------------

    /// <summary>A folder of the person's outside tools, with a write-protected file, and a link to it. Returns that file.</summary>
    private static string LinkTo(string link)
    {
        var far = ToolGetTests.InTemp(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Tools))!, "their own folder"));
        Directory.CreateDirectory(far);
        var file = Path.Combine(far, "theirs.txt");
        File.WriteAllText(file, "theirs");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        Directory.CreateDirectory(Path.GetDirectoryName(ToolGetTests.InTemp(link))!);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{far}\"") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        p.WaitForExit();
        Assert.True(new DirectoryInfo(link).LinkTarget != null, "a link");
        return file;
    }

    /// <summary>The test's temp folder can only be cleared when nothing in it is write-protected.</summary>
    private static void Unlock(string file)
    {
        if (File.Exists(ToolGetTests.InTemp(file))) File.SetAttributes(file, FileAttributes.Normal);
    }

    [Test]
    public static void Clearing_leftovers_changes_nothing_behind_a_link() => Have(s =>
    {
        foreach (var link in new[] { "houseCARL.failed-1", @"houseCARL.failed-2\inside\data", @".incoming\housecarl-1", @".incoming\housecarl-2\data", @".incoming\get-housecarl-3\data" })
        {
            var theirs = LinkTo(Path.Combine(Tools, link));
            try
            {
                Run("tools");
                Assert.False(Directory.Exists(Path.Combine(Tools, link)), link + ": the leftover is gone");
                Assert.Equal("theirs", File.ReadAllText(theirs), link + ": the file it led to is there");
                Assert.True(new FileInfo(theirs).IsReadOnly, link + ": and still write-protected");
            }
            finally { Unlock(theirs); }
        }
    });

    [Test]
    public static void A_leftover_with_a_write_protected_file_is_cleared_too() => Have(s =>
    {
        var files = new[] { "housecarl-1", "get-housecarl-2" }.Select(d => Path.Combine(ToolGetTests.InTemp(Path.Combine(Tools, ".incoming")), d, "settings.json")).ToList();
        foreach (var f in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "x");
            File.SetAttributes(f, FileAttributes.ReadOnly);
        }
        try
        {
            Run("tools");
            foreach (var f in files) Assert.False(Directory.Exists(Path.GetDirectoryName(f)!), "cleared: " + f);
        }
        finally { files.ForEach(Unlock); }
    });

    [Test]
    public static void A_link_made_while_the_new_one_is_tried_stops_the_update() => Have(s =>
    {
        var probe = ToolInstall.ProbeOverride!;
        string? theirs = null;
        ToolInstall.ProbeOverride = (t, exe) =>
        {
            if (exe.Contains(".incoming")) theirs ??= LinkTo(Path.Combine(Own, "housecarl", "server", "data"));
            return probe(t, exe);
        };
        try
        {
            var (_, j) = Run("tools", "update", "housecarl");
            Assert.Equal("yours", (string?)j["state"], j.ToJsonString());
            Untouched("a link");
            Assert.Equal("theirs", File.ReadAllText(theirs!), "theirs");
        }
        finally { if (theirs != null) Unlock(theirs); }
    });

    /// <summary>After a cut: the old copy got a link, and the new one a file in a folder of the same name.</summary>
    [Test]
    public static void Settings_are_not_brought_back_through_a_link() => Have(s =>
    {
        CutAt("record", 2);
        var old = Directory.GetDirectories(Tools, "houseCARL.kept-before-*").Concat(Directory.GetDirectories(Tools, "houseCARL.old-*")).Single();
        var theirs = LinkTo(Path.Combine(old, "data"));
        Unlock(theirs);
        Directory.CreateDirectory(Path.Combine(Own, "data"));
        File.WriteAllText(Path.Combine(Own, "data", "new.txt"), "new");
        File.WriteAllText(Settings, "changed later");
        var said = Run("tools").J["recovered"]!.ToJsonString();
        Assert.Equal("theirs.txt", string.Join("|", Directory.GetFiles(Path.GetDirectoryName(theirs)!).Select(Path.GetFileName)), "nothing new in their folder");
        Assert.Equal("changed later", File.ReadAllText(Settings), "the rest came along");
        Assert.Contains("data/new.txt", said, "said what did not");
        Assert.Equal("new", File.ReadAllText(Path.Combine(Directory.GetDirectories(Tools, "houseCARL.used-*").Single(), "data", "new.txt")), "and it is still there");
    });

    /// <summary>The list inside Concord has the sum of the version it was tested with: for that version GitHub's word is not enough.</summary>
    [Test]
    public static void A_version_Concord_knows_must_be_the_file_it_knows() => Have(s =>
    {
        var zip = Zip("1.1.0");
        Offer(s, zip);
        ToolGet.ListOverride = [new("housecarl", "1.1.0", s.Root + ZipPath("1.1.0"), zip.Length, new string('0', 64))];
        var (_, j) = Run("tools", "update", "housecarl");
        Assert.Equal("yours", (string?)j["state"], j.ToJsonString());
        Untouched("another file under a known version");
        ToolGet.ListOverride = [new("housecarl", "1.1.0", s.Root + ZipPath("1.1.0"), zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)))];
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "the known one goes in");
    });

    [Test]
    public static void A_look_without_an_answer_is_not_called_a_look() => Have(s =>
    {
        var noon = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        ToolNewer.Now = () => noon;
        s.Paths.Clear();
        Assert.Equal("failed", (string?)Run("tools", "newer", "--online").J["state"], "404");
        Assert.True(Row()["looked"] is null, "it has not looked");
        var again = Run("tools", "newer", "--online").J;
        Assert.Equal("today", (string?)again["state"], "asked nobody");
        Assert.Equal("Concord tried today at 12:00 and got no usable answer from GitHub. It can try again tomorrow at 12:00", (string?)again["message"], "said as it was");
        Assert.Equal("Concord does not know yet if there is a newer houseCARL", (string?)Run("tools", "update", "housecarl").J["message"], "nor that there is none");
        Offer(s, Zip("1.1.0"));
        ToolNewer.Now = () => noon.AddHours(24);
        Assert.Equal("looked", (string?)Run("tools", "newer", "--online").J["state"], "the next day");
        s.Paths.Clear();
        ToolNewer.Now = () => noon.AddHours(48);
        Run("tools", "newer", "--online");
        Assert.Equal(noon.AddHours(24), Row()["looked"]!.GetValue<DateTime>().ToUniversalTime(), "the last one that was answered");
        Assert.Equal("1.1.0", (string?)Row()["newer"]!["version"], "and what it found stays");
        // nobody there at all: an hour later is soon enough
        ToolNewer.ServerOverride = "http://127.0.0.1:1";
        ToolNewer.Now = () => noon.AddHours(72);
        Run("tools", "newer", "--online");
        Assert.Equal("Concord tried today at 12:00 and got no usable answer from GitHub. It can try again today at 13:00", (string?)Run("tools", "newer", "--online").J["message"], "not reached");
    }, looked: false);

    /// <summary>The folder for half-done work is itself a link: what lies behind it is the person's.</summary>
    [Test]
    public static void A_linked_work_folder_is_not_worked_in() => Have(s =>
    {
        var zip = Zip("1.1.0");
        ToolGet.ListOverride = [new("housecarl", "1.1.0", s.Root + ZipPath("1.1.0"), zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)))];
        Offer(s, zip);
        foreach (var args in new string[][] { ["tools"], ["tools", "update", "housecarl"], ["tools", "back", "housecarl"], ["tools", "get", "housecarl", "--update", "--online"] })
        {
            var theirs = LinkTo(Path.Combine(Tools, ".incoming"));
            var far = Path.GetDirectoryName(theirs)!;
            try
            {
                foreach (var d in new[] { "housecarl-mine", "get-housecarl-mine" })
                {
                    Directory.CreateDirectory(Path.Combine(far, d));
                    File.WriteAllText(Path.Combine(far, d, "work.txt"), "mine");
                }
                var (code, j) = Run(args);
                Assert.Equal(0, code, string.Join(" ", args) + j.ToJsonString());
                Assert.Equal("get-housecarl-mine|housecarl-mine|theirs.txt|work.txt|work.txt", string.Join("|", Directory.EnumerateFileSystemEntries(far, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal)), string.Join(" ", args) + ": their folder is as it was");
                Assert.False(Directory.Exists(Path.Combine(Tools, ".incoming")), "only the link is gone");
            }
            finally { Unlock(theirs); }
        }
    });

    /// <summary>After going back the newer one is not offered, and it is said why; without its kept copy it is offered again.</summary>
    [Test]
    public static void After_going_back_the_newer_version_is_not_lost() => Have(s =>
    {
        Run("tools", "update", "housecarl");
        Run("tools", "back", "housecarl");
        Assert.Equal("You went back from houseCARL 1.1.0, so Concord does not offer it again. To use it again: concord tools back housecarl", (string?)Run("tools", "update", "housecarl").J["message"], "not: there is none");
        var kept = ToolGetTests.InTemp(Kept().Single());
        Directory.Delete(kept, true);
        Assert.Equal("1.1.0", (string?)Row()["newer"]?["version"], "the way back is gone, so it is offered again");
        Assert.Equal("done", (string?)Run("tools", "update", "housecarl").J["state"], "and goes in");
    });

    /// <summary>No Update button that can only say no.</summary>
    [Test]
    public static void What_cannot_be_updated_has_no_button() => Have(s =>
    {
        var theirs = LinkTo(Path.Combine(Own, "data"));
        try
        {
            var n = Row()["newer"]!;
            Assert.Equal((false, @"tools\houseCARL is a link or has one inside, so Concord does not change it"), ((bool)n["can"]!, (string?)n["why"]), "a link");
        }
        finally { Unlock(theirs); }
        Directory.Delete(ToolGetTests.InTemp(Path.Combine(Own, "data")));
        Assert.True((bool)Row()["newer"]!["can"]!, "without it");
        ToolGet.ListOverride = [new("housecarl", "1.1.0", s.Root + ZipPath("1.1.0"), 5, new string('0', 64))];
        var other = Row()["newer"]!;
        Assert.Equal((false, "The file GitHub offers is not the one Concord knows as houseCARL 1.1.0, so Concord does not install it"), ((bool)other["can"]!, (string?)other["why"]), "another file under a known version");
    });

    [Test]
    public static void What_is_said_is_true() => Have(s =>
    {
        var noon = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        Assert.True(Row()["tried"] is null, "the last look was answered");
        s.File(ZipPath("1.1.0"), [.. Zip("1.1.0"), 0]);
        Assert.Equal("This is not the file GitHub lists as houseCARL 1.1.0, so it was thrown away. Nothing was changed", (string?)Run("tools", "update", "housecarl").J["message"], "Concord does not know this version itself");
        s.Paths.Clear();
        ToolNewer.Now = () => noon.AddYears(1);
        Run("tools", "newer", "--online");
        Assert.Equal(noon.AddYears(1), Row()["tried"]?.GetValue<DateTime>().ToUniversalTime(), "a look without an answer is said on the page");
    });

    /// <summary>The note about the last look cannot be read for a moment, just after Concord read it.</summary>
    [Test]
    public static void A_note_that_is_held_between_two_reads_is_no_crash() => Have(s =>
    {
        FileStream? held = null;
        ToolNewer.Now = () => { held ??= new FileStream(ToolGetTests.InTemp(ToolNewer.StoreFile), FileMode.Open, FileAccess.Read, FileShare.None); return DateTime.UtcNow; };
        try { Assert.Equal("today", ToolNewer.Ask([("housecarl", ProgramFile)], false).State, "asked nobody"); }
        finally { held?.Dispose(); }
    });

    [Test]
    public static void A_look_that_still_runs_is_not_called_a_failed_one() => Have(s =>
    {
        var noon = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        ToolNewer.Now = () => noon;
        // the other Concord has written "tried" and waits for GitHub
        File.WriteAllText(ToolGetTests.InTemp(ToolNewer.StoreFile), $$"""{"housecarl":{"tried":"{{noon:O}}","reached":true} }""");
        using (new FileStream(ToolGetTests.InTemp(ToolNewer.StoreFile + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            Assert.Equal("busy", ToolNewer.Ask([("housecarl", ProgramFile)], false).State, "it still looks");
        // two without an answer: the one that may be asked first counts
        File.WriteAllText(ToolGetTests.InTemp(ToolNewer.StoreFile), $$"""{"housecarl":{"tried":"{{noon.AddMinutes(-10):O}}","reached":false},"wham":{"tried":"{{noon:O}}","reached":true} }""");
        Assert.Equal("Concord tried today at 11:50 and got no usable answer from GitHub. It can try again today at 12:50", ToolNewer.Ask([("housecarl", ProgramFile), ("wham", ProgramFile)], false).Message, "the first one that is due");
    }, looked: false);

    /// <summary>An older copy put in by hand is no going back.</summary>
    [Test]
    public static void Only_who_went_back_is_told_so() => Have(s =>
    {
        Run("tools", "update", "housecarl");
        var zip = ToolGetTests.InTemp(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Tools))!, "houseCARL-0.9.0.zip"));
        File.WriteAllBytes(zip, Zip("0.9.0"));
        Assert.Equal(0, Run("tools", "install", zip, "--update", "--offline").Code, "by hand");
        Assert.Equal("1.0.0", (string?)Row()["before"], "the kept copy is newer than this one");
        File.Delete(ToolGetTests.InTemp(ToolNewer.StoreFile));
        s.Paths.Clear();
        var said = (string?)Run("tools", "update", "housecarl").J["message"];
        Assert.False(said!.Contains("went back"), said);
    });
}
