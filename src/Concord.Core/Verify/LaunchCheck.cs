using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One line of a launch check: Ok, or what is wrong and what to do. Sure is false where Concord could not look, could not
/// read, or knows only that it may go wrong: that is no "ready" either.</summary>
public sealed record LaunchItem(string Name, bool Ok, string What, bool Sure = true)
{
    public string Mark => !Ok ? "NO" : Sure ? "ok" : "??";
}

public sealed class LaunchReport
{
    public List<LaunchItem> Items { get; } = [];
    /// <summary>Plugins the save lists that this profile does not load (the game's "missing content" box).</summary>
    public List<string> SaveMissing { get; } = [];
    public SaveRow? Save { get; set; }
    public bool Ready => Items.All(i => i.Ok && i.Sure);

    /// <summary>"READY", "NOT READY - masters", or "NOT SURE - ..." when nothing is wrong for certain.</summary>
    public string Headline => Ready ? "READY" : Items.Any(i => !i.Ok) ? "NOT READY - " + Names(i => !i.Ok) : "NOT SURE - " + Names(i => !i.Sure);

    private string Names(Func<LaunchItem, bool> which) => string.Join("; ", Items.Where(which).Select(i => i.Name).Distinct());
}

/// <summary>Before a launch (concord launch-check): is the game or MO2 running, how many plugins are ticked against the
/// floor, is the MO2 write lock free, are there stale SEQ files (a plugin newer than its seq\*.seq: start-enabled quests
/// read from an old list, AutoSEQ's check), and for a save: the plugins it lists that the profile lacks (they predict the
/// "missing content" box) and its number / location / game time. What 'concord wontstart' knows about the next start counts too:
/// READY never stands beside "the game will not start". Reads only.</summary>
public static class LaunchCheck
{
    /// <param name="catalogDir">The Nexus pages saved on this PC (which mod brings a missing master); null: not looked at</param>
    public static LaunchReport Run(Profile profile, VirtualData v, ISet<string> running, string? lockFile, int floor, string? saveFile, string? catalogDir = null)
    {
        var r = new LaunchReport();
        var game = new[] { "SkyrimSE", "SkyrimVR", "skse64_loader", "sksevr_loader", "SkyrimSELauncher" }.Where(running.Contains).ToList();
        r.Items.Add(new LaunchItem("game", game.Count == 0, game.Count == 0 ? "not running" : $"already running ({string.Join(", ", game)}): close it before a new launch"));
        r.Items.Add(new LaunchItem("MO2", true, running.Contains("ModOrganizer") ? "running (launch through it)" : "not running: start the game through MO2, or its mods are not loaded"));

        var plugins = profile.Plugins().ToList();
        var ticked = plugins.Count(p => p.Active);
        if (!File.Exists(Path.Combine(profile.Path, "plugins.txt")))
            r.Items.Add(new LaunchItem("ticked plugins", floor <= 0, "this profile has no plugins.txt, so nobody knows which plugins load: start MO2 once, it writes the file", Sure: false));
        else if (plugins.Count == 0 && profile.LoadOrder().Except(VirtualData.ImplicitPlugins(profile.Instance), StringComparer.OrdinalIgnoreCase).Count(p => !p.Equals("SkyrimVR.esm", StringComparison.OrdinalIgnoreCase)) is > 0 and var lost)
            r.Items.Add(new LaunchItem("ticked plugins", floor <= 0, $"plugins.txt names no plugin, and loadorder.txt names {lost}: plugins.txt may have lost its lines (restore it from MO2's backup before launching)", Sure: false));
        else if (ticked == 0 && plugins.Count > 0 && floor <= 0)
            r.Items.Add(new LaunchItem("ticked plugins", true, $"none of {plugins.Count} is ticked: if your mods should be on, plugins.txt lost its ticks (restore it from MO2's backup before launching)", Sure: false));
        else r.Items.Add(new LaunchItem("ticked plugins", floor <= 0 || ticked >= floor,
            floor <= 0 ? $"{ticked} of {plugins.Count} ticked (no floor set)" :
            ticked >= floor ? $"{ticked} of {plugins.Count} ticked (floor {floor})" :
            $"{ticked} of {plugins.Count} ticked - UNDER the floor {floor}: plugins.txt lost ticks (restore it from MO2's backup before launching)"));

        Mods(r, profile, v, plugins);
        Start(r, profile, catalogDir);

        if (lockFile != null)
        {
            var held = Mo2Lock.Holder(lockFile);
            r.Items.Add(new LaunchItem("MO2 lock", held == null, held == null ? $"free ({lockFile})" : $"HELD: {held} - wait until that MO2 write ends"));
        }

        // stale SEQ: seq\<plugin>.seq older than its plugin (AutoSEQ / a tool rerun rewrote the plugin, its start-enabled
        // quest list is old: those quests do not start on a new game)
        var active = VirtualData.ActivePluginsInOrder(profile, v);
        var stale = new List<string>();
        foreach (var p in active)
        {
            if (v.Winner("seq/" + Path.ChangeExtension(p, ".seq").ToLowerInvariant()) is not { Loose: true } seq || v.Winner(p.ToLowerInvariant()) is not { Loose: true } plugin) continue;
            // a mod that ships its plugin and SEQ together keeps them as its author built them (file dates say nothing);
            // a tool's output (SynthEBD, Synthesis, ... output folders) or a SEQ from another folder goes stale on a rerun
            var generated = Work.ChangeRules.RuntimeLayer(plugin.Layer) || Work.ChangeRules.GeneratedPlugins.Contains(p);
            if (!generated && string.Equals(seq.Layer, plugin.Layer, StringComparison.OrdinalIgnoreCase)) continue;
            var pt = File.GetLastWriteTimeUtc(plugin.FullPath);
            var st = File.GetLastWriteTimeUtc(seq.FullPath);
            if (pt > st.AddMinutes(1)) stale.Add($"{p} ({pt.ToLocalTime():yyyy-MM-dd HH:mm}) newer than its SEQ ({st.ToLocalTime():yyyy-MM-dd HH:mm}, {seq.Layer})");
        }
        r.Items.Add(new LaunchItem("SEQ files", stale.Count == 0, stale.Count == 0 ? "no plugin is newer than its SEQ file" :
            $"{stale.Count} stale: {string.Join("; ", stale.Take(5))}{(stale.Count > 5 ? "; ..." : "")} - regenerate the SEQ (houseCARL housecarl_write_seq, or rerun the tool that made it)"));

        if (saveFile != null)
        {
            SaveRow s;
            try { s = SaveList.Read(saveFile, plugins: true); }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or SaveHealth.ParseException)
            {
                r.Items.Add(new LaunchItem("save's plugins", false, $"{Path.GetFileName(saveFile)} cannot be read, it is not whole ({e.Message}): load another save"));
                return r;
            }
            r.Save = s;
            if ((s.Plugins?.Count ?? 0) == 0)
            {
                // every save names at least the game's own
                r.Items.Add(new LaunchItem("save's plugins", true, $"Concord found no plugin list in save {s.Number}, so it does not know whether they all load in this profile", Sure: false));
                return r;
            }
            var have = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
            // a mod on Concord's ignore list loads in the game all the same; SkyrimVR.esm is the game's own
            have.UnionWith(profile.IgnoredPlugins());
            if (File.Exists(Path.Combine(profile.Instance.DataDir, "SkyrimVR.esm"))) have.Add("SkyrimVR.esm");
            r.SaveMissing.AddRange((s.Plugins ?? []).Concat(s.LightPlugins ?? []).Where(p => !have.Contains(p)));
            var unticked = r.SaveMissing.Where(m => plugins.Any(p => p.Name.Equals(m, StringComparison.OrdinalIgnoreCase))).ToList();
            r.Items.Add(new LaunchItem("save's plugins", r.SaveMissing.Count == 0, r.SaveMissing.Count == 0
                ? $"all {(s.Plugins?.Count ?? 0) + (s.LightPlugins?.Count ?? 0)} plugins of save {s.Number} load in this profile"
                : $"{r.SaveMissing.Count} plugin(s) of save {s.Number} are not loaded - the game will show the missing-content box: " +
                  $"{string.Join(", ", r.SaveMissing.Take(8))}{(r.SaveMissing.Count > 8 ? ", ..." : "")}" +
                  (unticked.Count > 0 ? $" ({unticked.Count} of them are in the profile but unticked: {string.Join(", ", unticked.Take(5))})" : "")));
        }
        return r;
    }

    /// <summary>A tick loads nothing when no mod that is on has the file, and the game says nothing about it. A few such lines stay in every
    /// list; when most of the ticked plugins have none, the mods are off or modlist.txt is gone.</summary>
    private static void Mods(LaunchReport r, Profile profile, VirtualData v, List<PluginEntry> plugins)
    {
        if (!File.Exists(Path.Combine(profile.Path, "modlist.txt")))
        {
            r.Items.Add(new LaunchItem("mods", true, "this profile has no modlist.txt, so nobody knows which mods load: start MO2 once, it writes the file", Sure: false));
            return;
        }
        var ignored = profile.IgnoredPlugins();
        var ticked = plugins.Where(p => p.Active && !ignored.Contains(p.Name)).Select(p => p.Name).ToList();
        var empty = ticked.Where(p => v.Winner(p.ToLowerInvariant()) == null).ToList();
        if (empty.Count == 0) return;
        var most = empty.Count * 2 > ticked.Count;
        r.Items.Add(new LaunchItem("mods", true, $"{empty.Count} of {ticked.Count} ticked plugins have no file in a mod that is on, so the game does not load them: {string.Join(", ", empty.Take(5))}{(empty.Count > 5 ? ", ..." : "")}" +
            (most ? ". Are your mods switched on in this profile?" : ""), Sure: !most));
    }

    /// <summary>The checks of 'concord wontstart' that go by the files: the game, SKSE, Address Library, masters, slots, plugins for a
    /// newer game. One line when they found nothing, else one for each find.</summary>
    private static void Start(LaunchReport r, Profile profile, string? catalogDir)
    {
        // the game does not know Concord's ignore list: a plugin may need one of a mod on it
        var w = WontStart.Run(new Profile(profile.Instance, profile.Name, assumed: profile.Assumed), new WontStartInput { CatalogDir = catalogDir }, logs: false);
        var found = w.Findings;
        if (found.Count == 0)
            r.Items.Add(new LaunchItem("start", true, "nothing found that stops it: " + string.Join(" ", w.Checks.Where(c => c.State == "ok").Select(c => c.What))));
        foreach (var f in found.Take(5))
            r.Items.Add(new LaunchItem("start", f.Severity != WontStart.Stops, $"{f.Severity}: {f.Title}. {f.What} {f.Do}", Sure: false));
        if (found.Count > 5) r.Items.Add(new LaunchItem("start", found.Skip(5).All(f => f.Severity != WontStart.Stops), $"{found.Count - 5} more, all of them: concord wontstart", Sure: false));
    }

    /// <summary>A configured launch check (rules\launch.json "checks", private packs append theirs): run the command, a
    /// non-zero exit fails unless it is a skip code.</summary>
    public sealed class CommandCheck
    {
        public string Name { get; set; } = "";
        public List<string> Command { get; set; } = [];
        public string? Cwd { get; set; }
        public int TimeoutS { get; set; } = 120;
        public string? Ok { get; set; }
        public string? Fail { get; set; }
        public List<int> SkipCodes { get; set; } = [];
        public string? SkipNote { get; set; }
    }

    private sealed class LaunchRules { public List<CommandCheck> Checks { get; set; } = []; }

    /// <summary>rules\launch.json with every private pack's launch.json laid over it (none shipped publicly).</summary>
    public static List<CommandCheck> Commands()
    {
        var file = Path.Combine(Map.Rules.Dir(), "launch.json");
        var node = (File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject : null) ?? new JsonObject { ["checks"] = new JsonArray() };
        var rules = JsonSerializer.Deserialize<LaunchRules>(Util.PrivatePack.Overlay("launch.json", node), Util.Json.Options) ?? new LaunchRules();
        return rules.Checks.Where(c => c.Name.Length > 0 && c.Command.Count > 0).ToList();
    }

    /// <summary>Runs each configured command and adds its line: exit 0 = ok, a skip code = ok with its note, anything else
    /// (a start failure, a timeout) = NO with the command's first output lines.</summary>
    public static void RunCommands(LaunchReport r, IEnumerable<CommandCheck> checks)
    {
        foreach (var c in checks)
        {
            var cmd = c.Command.Select(Environment.ExpandEnvironmentVariables).ToList();
            var psi = new ProcessStartInfo(cmd[0]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in cmd.Skip(1)) psi.ArgumentList.Add(a);
            if (c.Cwd is { Length: > 0 } cwd) psi.WorkingDirectory = Environment.ExpandEnvironmentVariables(cwd);
            int code;
            string output;
            try
            {
                using var p = Process.Start(psi)!;
                Concord.Core.Util.ChildInput.Close(p);
                var o = p.StandardOutput.ReadToEndAsync();
                var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(TimeSpan.FromSeconds(Math.Max(1, c.TimeoutS))))
                {
                    try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    r.Items.Add(new LaunchItem(c.Name, false, $"{cmd[0]} did not end within {c.TimeoutS} s (stopped): {c.Fail ?? "the check could not finish"}"));
                    continue;
                }
                code = p.ExitCode;
                output = (o.Result + "\n" + e.Result).Trim();
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                r.Items.Add(new LaunchItem(c.Name, false, $"could not start {cmd[0]}: {e.Message}"));
                continue;
            }
            var first = string.Join(" | ", output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3));
            if (code == 0) r.Items.Add(new LaunchItem(c.Name, true, (c.Ok ?? "passed") + (first.Length > 0 ? $" ({first})" : "")));
            else if (c.SkipCodes.Contains(code)) r.Items.Add(new LaunchItem(c.Name, true, (c.SkipNote ?? $"skipped (exit {code})") + (first.Length > 0 ? $" ({first})" : "")));
            else r.Items.Add(new LaunchItem(c.Name, false, $"exit {code}: {c.Fail ?? "the check failed"}" + (first.Length > 0 ? $" - {first}" : "")));
        }
    }

    public static string Render(LaunchReport r)
    {
        var sb = new StringBuilder("# Launch check\n\n");
        sb.AppendLine(r.Ready ? "READY to launch." : r.Items.Any(i => !i.Ok) ? "NOT READY - fix the lines marked NO first."
            : "NOT SURE - nothing is wrong for certain, but look at the lines marked ?? first.").AppendLine();
        foreach (var i in r.Items) sb.AppendLine($"- [{i.Mark}] {i.Name}: {i.What}");
        if (r.Save is { } s)
        {
            sb.AppendLine().AppendLine($"## Save {s.Number}: {s.Character}, level {s.Level}, {s.Location}, game time {s.GameTime}, written {s.Written:yyyy-MM-dd HH:mm} ({s.File})").AppendLine();
            if (r.SaveMissing.Count > 0) sb.AppendLine("Plugins it lists that this profile does not load:").AppendLine().AppendLine(string.Join("\n", r.SaveMissing.Select(m => "- " + m)));
        }
        return sb.ToString();
    }
}
