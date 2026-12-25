using System.Diagnostics;
using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>Changes of the mod list that were stopped, refused or could not be written down, and answers that could not be
/// kept: what the player reads and how to go on (faults the readers of 0.2.3 found, 25 Dec 2026).</summary>
public static class Small024ChangeTests
{
    private sealed class Pc : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-small024-").FullName;
        public readonly Workspace Ws;
        private readonly List<string> _mods = [], _plugins = [];
        private readonly Func<HashSet<string>> _was = Concord.Cli.Program.RunningNow;
        public Pc(int more = 0)
        {
            File.WriteAllText(P("ModOrganizer.ini"), $"[General]\ngamePath={P("game").Replace('\\', '/')}\nselected_profile=Test\n");
            foreach (var d in new[] { "game/Data", "mods", "overwrite", "profiles/Test", "My Games/Saves" }) Directory.CreateDirectory(P(d));
            File.WriteAllBytes(P("game/SkyrimSE.exe"), [1]);
            foreach (var m in new[] { "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm" }) File.WriteAllBytes(P("game/Data/" + m), new EspBuilder().Build());
            Lists();
            Ws = Workspace.Init(new Instance(Root), "Test", P("ws"));
            Concord.Cli.Program.RunningNow = () => [];
            Mod("Lamps", "Lamps.esp", "Lamps Two.esp");
            Mod("Lamps Patch", "Patch.esp");
            for (var i = 0; i < more; i++) Mod("Mod " + i, $"Mod{i}.esp");
        }
        public string P(string rel) => Path.Combine(Root, rel.Replace('/', '\\'));
        public bool Open => File.Exists(Path.Combine(Ws.StateDir, "mo2-change.json"));
        public string Prof => P("profiles/Test");
        public string Lock => P("lock.txt");
        public string[] Files => [.. new[] { "modlist.txt", "plugins.txt", "loadorder.txt" }.Select(f => Path.Combine(Prof, f))];
        public string Now() => string.Join("\n--\n", Files.Select(File.ReadAllText));
        public void Mod(string name, params string[] plugins)
        {
            Directory.CreateDirectory(P("mods/" + name));
            _mods.Insert(0, "+" + name);
            foreach (var p in plugins) { File.WriteAllBytes(P($"mods/{name}/{p}"), new EspBuilder().Master(p == "Patch.esp" ? "Lamps.esp" : "Skyrim.esm").Build()); _plugins.Add("*" + p); }
            Lists();
        }
        private void Lists()
        {
            File.WriteAllText(Path.Combine(Prof, "modlist.txt"), "# MO2\r\n" + string.Concat(_mods.Select(m => m + "\r\n")));
            File.WriteAllText(Path.Combine(Prof, "plugins.txt"), "# MO2\r\n" + string.Concat(_plugins.Select(m => m + "\r\n")));
            File.WriteAllText(Path.Combine(Prof, "loadorder.txt"), "# MO2\r\n" + string.Concat(_plugins.Select(m => m[1..] + "\r\n")));
        }
        public (int Code, string Text) Run(params string[] args)
        {
            var w = new StringWriter();
            var (o, e) = (Console.Out, Console.Error);
            Console.SetOut(w); Console.SetError(w);
            try { return (Concord.Cli.Program.Dispatch([.. args, "--workspace", Ws.Root]), w.ToString().Trim()); }
            catch (Exception x) when (x is UnauthorizedAccessException or IOException) { return (1, Concord.Cli.Program.WindowsRefused(x)); }
            catch (Exception x) when (x is InvalidOperationException or InvalidDataException) { return (1, x.Message); }
            finally { Console.SetOut(o); Console.SetError(e); }
        }
        public string TakeOut()
        {
            var r = Run("mo2", "set", "--mod", "Lamps", "--off", "--with-plugins", "--apply", "--json", "--lock", Lock);
            Assert.Equal(0, r.Code, r.Text);
            return JsonDocument.Parse(r.Text[r.Text.IndexOf('{')..]).RootElement.GetProperty("id").GetString()!;
        }
        public void Dispose()
        {
            Concord.Cli.Program.RunningNow = _was;
            foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            try { TestSupport.Fence.Recycle(Path.GetTempPath(), Root); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Test]
    public static void An_undo_stopped_at_any_point_can_be_put_right_with_the_words_shown()
    {
        using var m = new Pc();
        var on = m.Now();
        var id = m.TakeOut();
        var bad = new List<string>();
        Stops.Each(m.Root, () => { var r = m.Run("mo2", "undo", id, "--apply", "--lock", m.Lock); Assert.Equal(0, r.Code, r.Text); Assert.Equal(on, m.Now(), "undone"); }, i =>
        {
            var open = m.Open;
            var next = m.Run("mo2", "set", "--mod", "Lamps Patch", "--off", "--apply", "--lock", m.Lock);
            if (!open) { if (next.Code != 0) bad.Add($"point {i}: no change open, yet the next one is refused: {next.Text}"); return; }
            if (!next.Text.Contains($".\\concord.exe mo2 rollback --workspace \"{m.Ws.Root}\"")) bad.Add($"point {i}: the refusal names no whole command: {next.Text}");
            var back = m.Run("mo2", "rollback");
            if (back.Code != 0) { bad.Add($"point {i}: rollback: {back.Text}"); return; }
            var again = m.Run("mo2", "undo", id, "--apply", "--lock", m.Lock);
            if (m.Now() != on) bad.Add($"point {i}: after rollback and undo the mod is not on again: {again.Text}");
        });
        Assert.Equal("", string.Join(" / ", bad), "each stop");
    }

    [Test]
    public static void A_lock_of_a_begin_that_still_runs_is_not_freed()
    {
        using var m = new Pc();
        using var other = Process.Start(new ProcessStartInfo("ping.exe", "-n 600 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        try
        {
            File.WriteAllText(m.Lock, Mo2Lock.HeldText("Concord", "off", "20261225-000000", DateTime.Now) + "\n");
            File.WriteAllText(Path.Combine(m.Ws.StateDir, "mo2-taking.json"), JsonSerializer.Serialize(new { id = "20261225-000000", pid = other.Id, utc = DateTime.UtcNow }));
            Assert.True(m.Run("mo2", "set", "--mod", "Lamps", "--off", "--with-plugins", "--apply", "--lock", m.Lock).Code != 0, "that begin may still go on");
            Assert.True(File.Exists(Path.Combine(m.Ws.StateDir, "mo2-taking.json")), "the note of the running one stays");
        }
        finally { other.Kill(); other.WaitForExit(); }
        var r = m.Run("mo2", "set", "--mod", "Lamps", "--off", "--with-plugins", "--apply", "--lock", m.Lock);
        Assert.Equal(0, r.Code, "its writer is gone: " + r.Text);
    }

    [Test]
    public static void A_line_about_a_missing_master_is_read_however_the_file_is_written()
    {
        foreach (var name in new[] { "MOD.ESP", "Mod.esp", "Mod.Esm", "mod.ESL" })
            Assert.Equal((name, "B.esm"), Concord.Core.Deps.MissingMaster.Read($"{name} needs B.esm (not active)") is { } x ? (x.Plugin, x.Master) : default, name);
    }

    [Test]
    public static void A_list_marked_read_only_is_named_with_the_way_out()
    {
        foreach (var file in new[] { "plugins.txt", "modlist.txt" })
        {
            using var m = new Pc();
            var before = m.Now();
            File.SetAttributes(Path.Combine(m.Prof, file), FileAttributes.ReadOnly);
            var r = m.Run("mo2", "set", "--mod", "Lamps", "--off", "--with-plugins", "--apply", "--lock", m.Lock);
            Assert.True(r.Code != 0 && before == m.Now() && !m.Open, "all as before: " + r.Text);
            Assert.True(r.Text.Contains(file) && r.Text.Contains("is marked read-only") && r.Text.Contains("Properties"), r.Text);
        }
    }

    [Test]
    public static void A_full_disk_after_the_lists_are_written_says_that_they_are_changed()
    {
        var seen = 0;
        foreach (var undo in new[] { false, true })
            for (var after = 0; after < 20; after++)
            {
                using var m = new Pc();
                var id = undo ? m.TakeOut() : "";
                var before = m.Now();
                var n = 0;
                AtomicFile.WrittenForTest = () => { if (++n > after) throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)); };
                (int Code, string Text) r;
                try { r = undo ? m.Run("mo2", "undo", id, "--apply", "--lock", m.Lock) : m.Run("mo2", "set", "--mod", "Lamps", "--off", "--with-plugins", "--apply", "--lock", m.Lock); }
                finally { AtomicFile.WrittenForTest = null; }
                if (r.Code == 0 && !m.Open) break;
                if (m.Now() == before) continue;
                seen++;
                Assert.True(r.Text.Contains("The lists are changed") || r.Text.Contains("The lists could not be put back either") && r.Text.Contains("They are safe in"), $"full after {after}, undo {undo}: {r.Text}");
                if (m.Open) Assert.True(r.Text.Contains(".\\concord.exe mo2 rollback --workspace") && r.Text.Contains(".\\concord.exe mo2 end --workspace") && (r.Text.Contains("--accept") || r.Text.Contains("put back either")), r.Text);
                Assert.True(!r.Text.Contains("Nothing is wrong"), "the words of a file Windows refused do not fit: " + r.Text);
            }
        Assert.True(seen > 0, "the disk was full after the lists at least once");
    }

    [Test]
    public static void An_answer_that_cannot_be_kept_is_still_given()
    {
        using var m = new Pc();
        void Acl(string words) { using var p = Process.Start(new ProcessStartInfo("icacls.exe", $"\"{m.Ws.Root}\" {words}") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!; p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
        Acl($"/deny \"{Environment.UserName}\":(OI)(CI)(WD,AD,DC,DE)");
        try
        {
            var t = m.Run("takeout", "Lamps", "--no-save");
            Assert.True(t.Code == 1 && t.Text.Contains("Patch.esp") && t.Text.Contains("This answer could not be kept"), "takeout: " + t.Text);
            var w = m.Run("wontstart");
            Assert.True(w.Code == 1 && w.Text.Contains("This answer could not be kept") && w.Text.Split('\n').Length > 1, "wontstart: " + w.Text);
            var p = m.Run("mo2", "set", "--mod", "Lamps", "--off", "--lock", m.Lock);
            Assert.True(p.Code == 0 && p.Text.Contains("This answer could not be kept") && !p.Text.Contains("-> "), "preview: " + p.Text);
        }
        finally { Acl($"/remove:d \"{Environment.UserName}\""); }
    }

    [Test]
    public static void The_change_made_last_is_on_top_after_the_clock_was_set_back()
    {
        using var m = new Pc();
        Mo2ChangeSession Off(string mod, DateTime now) => Mo2Edit.Apply(Mo2Edit.Plan(m.Prof, "mod", mod, false, null, null), m.Ws.StateDir, Path.Combine(m.Ws.BackupsDir, "mo2"), Ledger.FileFor(m.Ws.Root), m.Prof, m.Lock, "Concord", "off " + mod, new HashSet<string>(), "user", now);
        Off("Lamps", DateTime.Now);
        var second = Off("Lamps Patch", DateTime.Now.AddHours(-1));
        Assert.Equal(second.Id, Mo2Edit.Changes(m.Ws.StateDir)[0].Id, "newest first");
    }

    [Test]
    public static void A_file_of_another_version_is_not_called_damaged()
    {
        using var m = new Pc();
        var file = Path.Combine(m.Ws.StateDir, "mo2-change.json");
        string Said() { try { Mo2Change.Open(m.Ws.StateDir); return "read"; } catch (InvalidDataException e) { return e.Message; } }
        File.WriteAllText(file, "{\"id\":{\"v\":1}}");
        Assert.True(Said().Contains("newest Concord") && !Said().Contains(" is damaged ("), Said());
        File.WriteAllText(file, "{\"id\":");
        Assert.True(Said().Contains(" is damaged ("), Said());
    }
}
