using System.Text;
using Concord.Core.Mo2;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>ITM cleaning as an override copy (ROADMAP 2.8): a throwaway MO2 tree per test and a fake Quick Auto Clean, so
/// no xEdit is needed. The original plugin is never written; the cleaned copy and its manifest go into
/// "Concord - Cleaned &lt;plugin&gt;"; check says stale / shadowed / in between; undo moves the folder into backups.</summary>
public static class ItmCleanTests
{
    private const string Plugin = "Dirty.esp";
    private const string CleanedFolder = "Concord - Cleaned Dirty.esp";

    /// <summary>A minimal plugin: a TES4 header (HEDR, the masters) and a payload that tells versions apart.</summary>
    internal static byte[] PluginBytes(string payload, params string[] masters)
    {
        var sub = new MemoryStream();
        void Field(string type, byte[] data)
        {
            sub.Write(Encoding.ASCII.GetBytes(type));
            sub.Write(BitConverter.GetBytes((ushort)data.Length));
            sub.Write(data);
        }
        Field("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(3u), .. BitConverter.GetBytes(0x800u)]);
        foreach (var m in masters)
        {
            Field("MAST", Encoding.ASCII.GetBytes(m + "\0"));
            Field("DATA", new byte[8]);
        }
        var body = sub.ToArray();
        var all = new MemoryStream();
        all.Write(Encoding.ASCII.GetBytes("TES4"));
        all.Write(BitConverter.GetBytes((uint)body.Length));
        all.Write(new byte[16]);
        all.Write(body);
        all.Write(Encoding.ASCII.GetBytes(payload));
        return all.ToArray();
    }

    private sealed class Tree : IDisposable
    {
        public readonly string Root;
        public Tree(string modlist)
        {
            Root = Directory.CreateTempSubdirectory("concord-itm-").FullName;
            var game = Path.Combine(Root, "game");
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            File.WriteAllBytes(Path.Combine(game, "Data", "Skyrim.esm"), PluginBytes("BASE GAME"));
            File.WriteAllText(Path.Combine(Root, "ModOrganizer.ini"), $"[General]\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
            Directory.CreateDirectory(Path.Combine(Root, "overwrite"));
            Modlist(modlist);
            File.WriteAllText(Path.Combine(Root, "profiles", "Test", "plugins.txt"), "*Dirty.esp\n");
            WritePlugin("Orig Mod", "ORIGINAL v1 [ITM][ITM][UDR]");
        }

        public void Modlist(string text)
        {
            Directory.CreateDirectory(Path.Combine(Root, "profiles", "Test"));
            File.WriteAllText(Path.Combine(Root, "profiles", "Test", "modlist.txt"), text);
        }

        public string WritePlugin(string mod, string payload)
        {
            var f = Path.Combine(Root, "mods", mod, Plugin);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllBytes(f, PluginBytes(payload, "Skyrim.esm"));
            return f;
        }

        public string Original => Path.Combine(Root, "mods", "Orig Mod", Plugin);
        public string Scratch => Path.Combine(Root, "ws", "staging", "itm");
        public string Backups => Path.Combine(Root, "ws", "backups", "itm");
        public Instance Inst => new(Root);
        public Profile Profile => Inst.Profile("Test");
        public string OverrideDir => Path.Combine(Root, "mods", CleanedFolder);

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>The fake Quick Auto Clean: drops the "[ITM]" and "[UDR]" marks from the copy and logs them as xEdit does.
    /// Every path it was given is recorded.</summary>
    private static ItmClean.Cleaner Fake(List<ItmClean.CleanRequest>? seen = null) => r =>
    {
        seen?.Add(r);
        var text = Encoding.ASCII.GetString(File.ReadAllBytes(r.Copy));
        var itm = (text.Length - text.Replace("[ITM]", "").Length) / 5;
        var udr = (text.Length - text.Replace("[UDR]", "").Length) / 5;
        File.WriteAllBytes(r.Copy, Encoding.ASCII.GetBytes(text.Replace("[ITM]", "").Replace("[UDR]", "")));
        var log = new StringBuilder("[00:00] Background Loader: finished\n");
        for (var i = 0; i < itm; i++) log.Append($"[00:01] Removing: GMST - Game Setting [GMST:0000{i:X4}] <fTest{i}>\n");
        for (var i = 0; i < udr; i++) log.Append($"[00:01] Undeleting: [REFR:0001A2B{i}] (places Rock in Riverwood)\n");
        log.Append($"[00:02] Done: Removing \"Identical to Master\" records, Processed Records: 10, Removed Records: {itm}, Elapsed Time: 00:00\n");
        log.Append($"[00:02] Done: Undeleting and Disabling References, Undeleted Records: {udr}, Elapsed Time: 00:00\n");
        return new ItmClean.CleanRun(0, log.ToString());
    };

    [Test]
    public static void An_xedit_that_ends_without_a_result_is_not_nothing_to_clean()
    {
        using var t = new Tree("+Orig Mod\n");
        var p = ItmClean.Plan(t.Profile, Plugin, t.Scratch, _ => new ItmClean.CleanRun(0, "[00:00] Background Loader: finished\n"));
        Assert.Contains("ended without a result", string.Join(" ", p.Problems), "said as it is");
    }

    [Test]
    public static void PlanShowsTheNoteTheHashAndTheRecordsBeforeWriting()
    {
        using var t = new Tree("+Orig Mod\n");
        var sha = ItmClean.Sha256(t.Original);
        var before = File.ReadAllBytes(t.Original);

        var bare = ItmClean.Plan(t.Profile, Plugin, t.Scratch, cleaner: null);
        Assert.Contains("ITMs are often harmless: your choice", bare.Text, "the note without an xEdit run");
        Assert.Contains(sha, bare.Text, "the original's SHA-256 without an xEdit run");
        Assert.Equal(0, bare.Problems.Count, "no problems");
        Assert.Null(bare.Records, "no records without a cleaner");

        var seen = new List<ItmClean.CleanRequest>();
        var p = ItmClean.Plan(t.Profile, Plugin, t.Scratch, Fake(seen));
        Assert.Contains(ItmClean.Note, p.Text, "the note with records");
        Assert.Contains(sha, p.Text, "the original's SHA-256");
        Assert.Equal(sha, p.OriginalSha256, "the hash is the whole file's SHA-256");
        Assert.Equal(64, p.OriginalSha256.Length, "a full SHA-256");
        Assert.Equal("Orig Mod", p.Original!.Mod, "the winning copy");
        Assert.Equal(2, p.Records!.RemovedCount, "two ITMs");
        Assert.Equal(1, p.Records.UndeletedCount, "one deleted reference");
        Assert.Contains("[GMST:00000001]", p.Text, "the records are listed");
        Assert.Contains("[REFR:0001A2B0]", p.Text, "the undeleted reference is listed");
        Assert.True(seen.Single().Copy.StartsWith(t.Scratch, StringComparison.OrdinalIgnoreCase), "the cleaner ran on the scratch copy");
        Assert.Equal("Skyrim.esm", seen.Single().Masters.Single().Name, "the masters are handed to the cleaner");
        Assert.True(before.AsSpan().SequenceEqual(File.ReadAllBytes(t.Original)), "plan never writes the original");
        Assert.False(Directory.Exists(t.OverrideDir), "plan writes no mod folder");
    }

    [Test]
    public static void PlanSaysWhenNoEnabledModHasThePlugin()
    {
        using var t = new Tree("-Orig Mod\n");
        var p = ItmClean.Plan(t.Profile, Plugin, t.Scratch, Fake());
        Assert.True(p.Problems.Single().Contains("disabled mods hold it: Orig Mod"), "the disabled holder is named: " + p.Text);
        Assert.Contains(ItmClean.Note, p.Text, "the note even then");
        var bad = ItmClean.Plan(t.Profile, @"..\Dirty.esp", t.Scratch, Fake());
        Assert.True(bad.Problems.Count == 1, "a path is no plugin name");
    }

    [Test]
    public static void ApplyNeverTouchesTheOriginalAndWritesCopyAndManifest()
    {
        using var t = new Tree("+Orig Mod\n");
        var before = File.ReadAllBytes(t.Original);
        var stamp = File.GetLastWriteTimeUtc(t.Original);
        var sha = ItmClean.Sha256(t.Original);
        var now = new DateTime(2026, 12, 22, 10, 30, 0);

        var r = ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), now, "fake QAC");
        Assert.True(r.Written, r.Message);
        Assert.True(before.AsSpan().SequenceEqual(File.ReadAllBytes(t.Original)), "the original's bytes are unchanged");
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(t.Original), "the original's time is unchanged");
        Assert.Equal(t.OverrideDir, r.ModDir, "the mod folder");
        var cleaned = Path.Combine(t.OverrideDir, Plugin);
        Assert.True(File.Exists(cleaned), "the cleaned copy has the same file name");
        Assert.False(Encoding.ASCII.GetString(File.ReadAllBytes(cleaned)).Contains("[ITM]"), "the copy is the cleaned one");
        Assert.True(File.Exists(Path.Combine(t.OverrideDir, "meta.ini")), "an MO2 meta.ini");

        var m = ItmClean.ReadManifest(t.OverrideDir)!;
        Assert.NotNull(m, "the manifest");
        Assert.Equal(Plugin, m.Plugin, "manifest plugin");
        Assert.Equal("Orig Mod", m.OriginalMod, "manifest original mod");
        Assert.Equal(t.Original, m.OriginalPath, "manifest original path");
        Assert.Equal(sha, m.OriginalSha256, "manifest original SHA-256");
        Assert.Equal(ItmClean.Sha256(cleaned), m.CleanedSha256, "manifest cleaned SHA-256");
        Assert.Equal("2026-12-22T10:30:00", m.Made, "manifest time");
        Assert.Equal(2, m.Removed, "manifest removed count");
        Assert.Equal(1, m.Undeleted, "manifest undeleted count");
        Assert.Equal(2, m.RemovedRecords.Count, "manifest record list");
        // MO2's lists are not written
        Assert.Equal("+Orig Mod\n", File.ReadAllText(Path.Combine(t.Root, "profiles", "Test", "modlist.txt")), "modlist.txt untouched");
    }

    [Test]
    public static void ApplyRefusesWhenTheCleanerTouchesTheOriginal()
    {
        using var t = new Tree("+Orig Mod\n");
        var original = t.Original;
        ItmClean.Cleaner rogue = r =>
        {
            File.AppendAllText(original, "written by a rogue tool");
            return Fake()(r);
        };
        var res = ItmClean.Apply(t.Profile, Plugin, t.Scratch, rogue, DateTime.Now);
        Assert.False(res.Written, "nothing written");
        Assert.Contains("ORIGINAL", res.Message, "the change to the original is named");
        Assert.False(Directory.Exists(t.OverrideDir), "no mod folder");
    }

    [Test]
    public static void ApplyWritesNothingWhenThereIsNothingToClean()
    {
        using var t = new Tree("+Orig Mod\n");
        t.WritePlugin("Orig Mod", "ALREADY CLEAN");
        var r = ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now);
        Assert.False(r.Written, "nothing written");
        Assert.Contains("nothing to clean", r.Message, "said so");
        Assert.False(Directory.Exists(t.OverrideDir), "no mod folder");
    }

    [Test]
    public static void ApplyRefusesAFolderOfTheNameThatIsNotConcords()
    {
        using var t = new Tree("+Orig Mod\n");
        Directory.CreateDirectory(t.OverrideDir);
        File.WriteAllText(Path.Combine(t.OverrideDir, "readme.txt"), "the user's own");
        var r = ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now);
        Assert.False(r.Written, "refused");
        Assert.False(File.Exists(Path.Combine(t.OverrideDir, Plugin)), "nothing put into the user's folder");
    }

    [Test]
    public static void CheckSaysOkThenStaleWhenTheOriginalChanges()
    {
        using var t = new Tree("+Orig Mod\n");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "applied");
        var off = ItmClean.Check(t.Profile).Single();
        Assert.True(off.Flags.Contains("NOT ENABLED"), "a folder MO2 does not enable is said: " + off.State);

        t.Modlist($"+{CleanedFolder}\n+Orig Mod\n");
        var ok = ItmClean.Check(t.Profile).Single();
        Assert.True(ok.Ok, "enabled above the original, original unchanged: " + string.Join(" | ", ok.Lines));

        t.WritePlugin("Orig Mod", "ORIGINAL v2 (an update) [ITM]");
        var stale = ItmClean.Check(t.Profile).Single();
        Assert.True(stale.Flags.Contains("STALE"), "the changed original makes the copy stale: " + stale.State);
        Assert.Contains("STALE", string.Join("\n", stale.Lines), "said in plain words");
        Assert.Contains("changed since the cleaned copy was made", string.Join("\n", stale.Lines), "what stale means");

        File.Delete(t.Original);
        var gone = ItmClean.Check(t.Profile).Single();
        Assert.True(gone.Flags.Contains("ORIGINAL GONE"), "a removed original: " + gone.State);
    }

    [Test]
    public static void CheckFindsAnotherModWinningAboveOrInBetween()
    {
        using var t = new Tree("+Orig Mod\n");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "applied");
        t.WritePlugin("Other Mod", "ANOTHER AUTHOR'S VERSION");

        // MO2 loads the lower one of two mods: every text says below, none says above
        var meta = File.ReadAllText(Path.Combine(t.OverrideDir, "meta.ini"));
        Assert.Contains("BELOW every other mod", meta, "the note in MO2");
        Assert.False(meta.Contains("ABOVE"), "never above: " + meta);

        // another mod's copy ABOVE the cleaned copy: the game loads that one
        t.Modlist($"+Other Mod\n+{CleanedFolder}\n+Orig Mod\n");
        var above = ItmClean.Check(t.Profile).Single();
        Assert.True(above.Flags.Contains("SHADOWED"), "shadowed: " + above.State);
        Assert.Contains("'Other Mod'", string.Join("\n", above.Lines), "the winner is named");

        // another mod's copy BETWEEN the original and the cleaned copy: the cleaned copy hides it
        t.Modlist($"+{CleanedFolder}\n+Other Mod\n+Orig Mod\n");
        var between = ItmClean.Check(t.Profile).Single();
        Assert.True(between.Flags.Contains("IN BETWEEN"), "in between: " + between.State);
        Assert.False(between.Flags.Contains("SHADOWED"), "the cleaned copy still wins");
        Assert.Contains("hides it", string.Join("\n", between.Lines), "what that means");

        // below the original: nothing to say
        t.Modlist($"+{CleanedFolder}\n+Orig Mod\n+Other Mod\n");
        Assert.True(ItmClean.Check(t.Profile).Single().Ok, "a copy below the original changes nothing");

        // MO2's overwrite folder beats every mod
        File.Copy(t.Original, Path.Combine(t.Root, "overwrite", Plugin));
        var ow = ItmClean.Check(t.Profile).Single();
        Assert.True(ow.Flags.Contains("SHADOWED") && ow.Flags.Contains("IN BETWEEN"), "the overwrite folder's copy: " + ow.State);
        Assert.Contains("overwrite", string.Join("\n", ow.Lines), "the overwrite folder is named");
    }

    /// <summary>Review 22 Dec, M8: the backups are on another drive and a file of the cleaned copy is open.</summary>
    [Test]
    public static void UndoToAnotherDriveNeverHalvesTheFolder()
    {
        using var t = new Tree("+Orig Mod\n");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "applied");
        var files = Directory.GetFiles(t.OverrideDir).Length;
        var backups = SafeMoveTests.OtherRoot(t.Backups);
        var failed = false;
        using (new FileStream(Path.Combine(t.OverrideDir, Plugin), FileMode.Open, FileAccess.Read, FileShare.Read))
            try { ItmClean.Undo(t.Inst, Plugin, backups, new DateTime(2026, 12, 22, 11, 0, 0)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed = true; }
        Assert.True(failed, "it says it could not");
        Assert.Equal(files, Directory.GetFiles(t.OverrideDir).Length, "the folder is whole");
        var to = ItmClean.Undo(t.Inst, Plugin, backups, new DateTime(2026, 12, 22, 11, 0, 0));
        Assert.Equal(files, Directory.GetFiles(to).Length, "the second try moves it whole");
        Assert.False(Directory.Exists(t.OverrideDir), "and it is gone from mods");
    }

    [Test]
    public static void UndoMovesTheFolderAwayAndLeavesTheOriginal()
    {
        using var t = new Tree("+Orig Mod\n");
        var before = File.ReadAllBytes(t.Original);
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "applied");
        var to = ItmClean.Undo(t.Inst, Plugin, t.Backups, new DateTime(2026, 12, 22, 11, 0, 0));
        Assert.False(Directory.Exists(t.OverrideDir), "the cleaned copy is gone from MO2's mods folder");
        Assert.True(File.Exists(Path.Combine(to, Plugin)) && File.Exists(Path.Combine(to, ItmClean.ManifestName)), "kept in backups");
        Assert.True(to.StartsWith(t.Backups, StringComparison.OrdinalIgnoreCase), "inside the backups folder");
        Assert.True(before.AsSpan().SequenceEqual(File.ReadAllBytes(t.Original)), "the original is as it was");
        Assert.Equal(0, ItmClean.Check(t.Profile).Count, "no cleaned copies left");

        var again = false;
        try { ItmClean.Undo(t.Inst, Plugin, t.Backups, DateTime.Now); }
        catch (InvalidOperationException) { again = true; }
        Assert.True(again, "a second undo says there is nothing");

        Directory.CreateDirectory(t.OverrideDir);
        var foreign = false;
        try { ItmClean.Undo(t.Inst, Plugin, t.Backups, DateTime.Now); }
        catch (InvalidOperationException e) { foreign = e.Message.Contains("not a folder Concord made"); }
        Assert.True(foreign, "a folder without a manifest is not taken");
        Assert.True(Directory.Exists(t.OverrideDir), "and stays");
    }

    [Test]
    public static void ParseLogReadsRecordsAndCounts()
    {
        var r = ItmClean.ParseLog("[00:01] Removing: [GMST:00012345] <fA>\r\nRemoving: [NPC_:00000007] <Player>\n" +
                                  "Undeleting: [REFR:0001A2B3]\nDone: Removing \"Identical to Master\" records, Processed Records: 9, Removed Records: 2, Elapsed Time: 00:00\n" +
                                  "Done: Undeleting and Disabling References, Undeleted Records: 1, Elapsed Time: 00:00\n");
        Assert.Equal(2, r.Removed.Count, "removed lines");
        Assert.Equal("[GMST:00012345] <fA>", r.Removed[0], "the record text");
        Assert.Equal(1, r.UndeletedCount, "undeleted");
        Assert.Equal(3, r.Total, "total");
        Assert.Equal(5, ItmClean.ParseLog("Removed Records: 5").RemovedCount, "a summary without lines still counts");
    }

    [Test]
    public static void FindXEditReadsMo2sProgramList()
    {
        using var t = new Tree("+Orig Mod\n");
        var exe = Path.Combine(t.Root, "tools", "SSEEdit", "SSEEdit.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "not a real program");
        File.AppendAllText(Path.Combine(t.Root, "ModOrganizer.ini"),
            $"[customExecutables]\nsize=2\n1\\title=LOOT\n1\\binary=C:/nowhere/LOOT.exe\n2\\title=SSEEdit\n2\\binary={exe.Replace('\\', '/')}\n");
        var prev = Environment.GetEnvironmentVariable("CONCORD_XEDIT");
        Environment.SetEnvironmentVariable("CONCORD_XEDIT", null);
        try { Assert.Equal(Path.GetFullPath(exe), ItmClean.FindXEdit(t.Inst), "found through MO2's programs"); }
        finally { Environment.SetEnvironmentVariable("CONCORD_XEDIT", prev); }
        var args = ItmClean.XEditArguments(new ItmClean.CleanRequest(Plugin, Path.Combine(t.Scratch, "w", "Data", Plugin), Path.Combine(t.Scratch, "w"), []));
        Assert.Contains("-qac", args, "quick auto clean");
        Assert.Contains("-D:\"" + Path.Combine(t.Scratch, "w", "Data"), args, "xEdit sees only the scratch Data folder");
    }

    /// <summary>Found with the real xEdit 4.1.5 (25 Dec): in a new folder it opened "A message from the developer" and waited.</summary>
    [Test]
    public static void XEditIsToldThatItsMessageWasSeen()
    {
        using var t = new Tree("+Orig Mod\n");
        var work = Path.Combine(t.Scratch, "w");
        Directory.CreateDirectory(Path.Combine(work, "Data"));
        // any program that ends by itself: only the files beside it are looked at
        ItmClean.XEditCleaner(Path.Combine(Environment.SystemDirectory, "hostname.exe"), TimeSpan.FromMinutes(1))(
            new ItmClean.CleanRequest(Plugin, Path.Combine(work, "Data", Plugin), work, []));
        Assert.Contains("[DeveloperMessage]", File.ReadAllText(Path.Combine(work, "plugins.sseviewsettings")), "beside plugins.txt, where xEdit looks");
        Assert.Contains("LastShownOn=46381\r\n", ItmClean.XEditSettings(new DateTime(2026, 12, 25, 17, 0, 0)), "the day as xEdit counts it");
    }

    [Test]
    public static void TheCommandLineLocksOnlyApplyAndUndo()
    {
        Assert.True(Concord.Cli.Program.Commands.ContainsKey("itm"), "itm in the command table");
        Assert.True(Concord.Cli.Program.Writes(["itm", "apply", Plugin]), "apply takes the lock");
        Assert.True(Concord.Cli.Program.Writes(["itm", "undo", Plugin]), "undo takes the lock");
        Assert.False(Concord.Cli.Program.Writes(["itm", "plan", Plugin]), "plan reads");
        Assert.False(Concord.Cli.Program.Writes(["itm", "status"]), "status reads");
        Assert.False(Concord.Cli.Program.Writes(["itm", "check"]), "check reads");
        var before = Console.Out;
        var o = new StringWriter();
        Console.SetOut(o);
        try { Concord.Cli.Program.Dispatch(["help", "itm"]); }
        finally { Console.SetOut(before); }
        Assert.Contains("itm status | plan PLUGIN", o.ToString(), "help itm shows its lines");
    }

    [Test]
    public static void TheCommandLinePlansAppliesChecksAndUndoes()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Orig Mod/readme.txt"] = "x" });
        var original = Path.Combine(sb.Root, "mods", "Orig Mod", Plugin);
        File.WriteAllBytes(original, PluginBytes("ORIGINAL [ITM]"));
        var bytes = File.ReadAllBytes(original);
        Concord.Cli.Program.ItmCleanerOverride = Fake();
        var keepRun = Concord.Cli.Program.RunningNow;
        try
        {
            // apply / undo refuse beside MO2 or the game (lane w021-winwrite)
            Concord.Cli.Program.RunningNow = () => new HashSet<string> { "ModOrganizer" };
            var (code, text) = sb.Run("itm", "apply", Plugin);
            Assert.Equal(1, code, "apply beside MO2: refused - " + text);
            Assert.Contains("ModOrganizer is running", text, "says why");
            Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", CleanedFolder)), "nothing written beside MO2");
            Concord.Cli.Program.RunningNow = () => [];
            (code, text) = sb.Run("itm", "plan", Plugin);
            Assert.Equal(0, code, "plan: " + text);
            Assert.Contains(ItmClean.Note, text, "plan prints the note");
            Assert.Contains(ItmClean.Sha256(original), text, "plan prints the hash");

            (code, text) = sb.Run("itm", "apply", Plugin);
            Assert.Equal(0, code, "apply: " + text);
            Assert.Contains("ledger entry ", text, "apply names its ledger entry");
            Assert.True(File.Exists(Path.Combine(sb.Root, "mods", CleanedFolder, Plugin)), "the cleaned copy is in its own mod folder");
            Assert.True(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(original)), "the original is unchanged");

            (code, text) = sb.Run("itm", "check");
            Assert.Equal(2, code, "check: not enabled yet is something to look at: " + text);
            Assert.Contains("NOT ENABLED", text, "said");
            Assert.True(File.Exists(sb.State("itm-check.md")), "the report");

            (code, text) = sb.Run("itm", "status");
            Assert.Equal(0, code, "status always 0: " + text);
            // Concord Desktop's ITM card: the same as JSON on stdout, and kept in state\itm-check.json
            (code, text) = sb.Run("itm", "status", "--json");
            Assert.Equal(0, code, "status --json: " + text);
            var doc = System.Text.Json.Nodes.JsonNode.Parse(text[text.IndexOf('{')..])!;
            var copy = doc["copies"]!.AsArray().Single()!;
            Assert.Equal(Plugin, copy["plugin"]!.ToString(), "the cleaned copy's plugin");
            Assert.True(copy["flags"]!.AsArray().Any(f => f!.ToString() == "NOT ENABLED") && !(bool)copy["ok"]!, "its flag, not ok");
            Assert.Equal(ItmClean.Note, doc["note"]!.ToString(), "the note");
            Assert.True(File.Exists(sb.State("itm-check.json")), "the JSON report");

            var cleaned = Path.Combine(sb.Root, "mods", CleanedFolder);
            var files = Directory.GetFiles(cleaned).Length;
            using (new FileStream(Path.Combine(cleaned, Plugin), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                (code, text) = sb.Run("itm", "undo", Plugin);
                Assert.True(code != 0 && text.Contains(CleanedFolder), "a file is open: refused by name: " + text);
            }
            Assert.Equal(files, Directory.GetFiles(cleaned).Length, "and the folder is whole");
            (code, text) = sb.Run("itm", "undo", Plugin);
            Assert.Equal(0, code, "undo: " + text);
            Assert.Contains("ledger entry ", text, "undo names its ledger entry");
            Assert.Equal("patch revert", string.Join(" ", Ledger.Read(Path.Combine(sb.Ws, "ledger", "changes.jsonl")).Select(e => e.Kind)), "both in the ledger");
            Assert.False(Directory.Exists(Path.Combine(sb.Root, "mods", CleanedFolder)), "the folder is gone");
            Assert.True(Directory.EnumerateDirectories(Path.Combine(sb.Ws, "backups", "itm")).Any(), "kept in the workspace's backups");

            (code, text) = sb.Run("itm", "plan");
            Assert.Equal(1, code, "plan without a plugin is a usage error: " + text);
        }
        finally { Concord.Cli.Program.ItmCleanerOverride = null; Concord.Cli.Program.RunningNow = keepRun; }
    }

    /// <summary>Review 22 Dec, M7: work done in the cleaned copy is not written over.</summary>
    [Test]
    public static void ApplyRefusesACopyEditedSince()
    {
        using var t = new Tree("+Orig Mod\n");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "applied");
        var copy = Path.Combine(t.OverrideDir, Plugin);
        File.AppendAllText(copy, " MY EDIT");
        var edited = File.ReadAllBytes(copy);
        var seen = new List<ItmClean.CleanRequest>();
        var again = ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(seen), DateTime.Now);
        Assert.False(again.Written, "refused");
        Assert.Contains("was changed after Concord wrote it", again.Message, "says why");
        Assert.Contains("concord itm undo", again.Message, "and what to do");
        Assert.Equal(0, seen.Count, "before xEdit runs");
        Assert.True(File.ReadAllBytes(copy).AsSpan().SequenceEqual(edited), "the edit is there");
        var to = ItmClean.Undo(t.Inst, Plugin, t.Backups, DateTime.Now);
        Assert.True(File.ReadAllBytes(Path.Combine(to, Plugin)).AsSpan().SequenceEqual(edited), "kept in the backups");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "then it cleans again");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "an unedited copy is made anew as before");
    }

    /// <summary>The fault of M2: a file in use must not leave half a folder.</summary>
    [Test]
    public static void UndoWithAFileInUseLeavesTheFolderWhole()
    {
        using var t = new Tree("+Orig Mod\n");
        Assert.True(ItmClean.Apply(t.Profile, Plugin, t.Scratch, Fake(), DateTime.Now).Written, "applied");
        var files = Directory.GetFiles(t.OverrideDir).Length;
        var said = "";
        using (new FileStream(Path.Combine(t.OverrideDir, Plugin), FileMode.Open, FileAccess.Read, FileShare.Read))
            try { ItmClean.Undo(t.Inst, Plugin, t.Backups, DateTime.Now); }
            catch (IOException e) { said = e.Message; }
        Assert.Contains("stays where it is", said, "says so");
        Assert.Equal(files, Directory.GetFiles(t.OverrideDir).Length, "every file still there");
        ItmClean.Undo(t.Inst, Plugin, SafeMoveTests.OtherRoot(t.Backups), DateTime.Now);
        Assert.False(Directory.Exists(t.OverrideDir), "then it goes, also to another drive");
    }
}
