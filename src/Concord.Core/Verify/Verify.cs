using System.Text;
using Concord.Core.Bridges;
using Concord.Core.Chronicle;
using Concord.Core.Deliver;
using Concord.Core.Map;
using Concord.Core.SkyrimNet;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Verify;

/// <summary>A Concord package as installed: its mod folder, whether the profile enables it and its plugin, whether its
/// files win, and when it was installed (the newest file).</summary>
public sealed record PackageState(string Package, string? ModDir, bool Enabled, bool PluginActive, int Files, List<string> Losing, DateTime? Installed);

/// <summary>Stage S11: is what Concord built installed and working? Packages vs the profile and the virtual Data folder;
/// the last session's logs (Concord's own lines, errors in its scripts, SkyrimNet registering its actions and
/// decorators, SKSE plugins that did not load); recorded in-game tests.</summary>
public sealed class VerifyReport
{
    public List<PackageState> Packages { get; } = [];
    public GameLogs Logs { get; set; } = new();
    /// <summary>"id Action" -> outcome -> count (done / blocked by guard X / blocked: reason).</summary>
    public SortedDictionary<string, SortedDictionary<string, int>> Bridges { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Chronicle { get; } = [];
    public List<string> SkyrimNet { get; } = [];
    public List<string> Findings { get; } = [];
    public List<TestRecord> Tests { get; } = [];
}

public static class Verifier
{
    /// <summary>A finding when the last game session's SKSE log names DLLs this list mostly does not have (another MO2
    /// instance or profile ran the game last: MO2's own logs of that run sit in the other instance); null otherwise.</summary>
    public static string? ForeignSession(IReadOnlyCollection<string> sessionDlls, VirtualData data)
    {
        if (sessionDlls.Count < 4) return null;
        var ours = sessionDlls.Count(d => data.Winner($"skse/plugins/{d}") != null);
        return ours * 2 >= sessionDlls.Count ? null
            : $"the last game session was not started from this list ({ours} of its {sessionDlls.Count} SKSE plugins are in it): " +
              "its logs describe another MO2 instance or profile - start the game from this one, then verify again";
    }

    public static VerifyReport Run(Workspace ws, MapContext ctx, SnLog? log, string? myGames)
    {
        var r = new VerifyReport { Logs = GameLogs.Read(myGames ?? GameLogs.DefaultMyGames(ctx.Profile.Instance), vr: ctx.Profile.Instance.IsVr) };
        if (ForeignSession(r.Logs.SkseDlls, ctx.Data) is { } foreign) r.Findings.Add(foreign);
        var modlist = File.Exists(Path.Combine(ctx.Profile.Path, "modlist.txt")) ? File.ReadAllLines(Path.Combine(ctx.Profile.Path, "modlist.txt")) : [];
        var plugins = File.Exists(Path.Combine(ctx.Profile.Path, "plugins.txt")) ? Util.ListText.ReadLines(Path.Combine(ctx.Profile.Path, "plugins.txt")).ToArray() : [];
        foreach (var p in new[] { BridgePackage.Package, ChroniclePackage.Package })
        {
            var dir = ModPackageInstaller.FindPluginMod(ctx.Profile.Instance, p.PluginFile);
            if (dir == null) { r.Packages.Add(new PackageState(p.PatchName, null, false, false, 0, [], null)); continue; }
            var name = Path.GetFileName(dir);
            var enabled = modlist.Any(l => l == "+" + name);
            var active = plugins.Any(l => l.Equals("*" + p.PluginFile, StringComparison.OrdinalIgnoreCase));
            var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("meta.ini", StringComparison.OrdinalIgnoreCase)).ToList();
            var losing = new List<string>();
            foreach (var f in files)
            {
                var rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                var w = ctx.Data.Winner(rel);
                if (enabled && w != null && !w.Layer.Equals(name, StringComparison.OrdinalIgnoreCase)) losing.Add($"{rel} ({w.Layer} wins)");
            }
            var installed = files.Count > 0 ? files.Max(File.GetLastWriteTime) : (DateTime?)null;
            r.Packages.Add(new PackageState(p.PatchName, dir, enabled, active, files.Count, losing, installed));
            if (!enabled) r.Findings.Add($"{p.PatchName}: built into {name} but not enabled in the profile");
            else if (!active) r.Findings.Add($"{p.PatchName}: {p.PluginFile} is not active in plugins.txt");
            if (losing.Count > 0) r.Findings.Add($"{p.PatchName}: {losing.Count} file(s) do not win: {string.Join("; ", losing.Take(3))}");
            if (enabled && installed != null && (r.Logs.PapyrusLast == null || r.Logs.PapyrusLast < installed))
                r.Findings.Add($"{p.PatchName}: the game has not run since it was installed ({installed:yyyy-MM-dd HH:mm}) - start it once, then verify again");
        }

        // Concord's own lines: per bridge action, what happened
        foreach (var l in r.Logs.Concord.Where(l => l.Source.StartsWith("bridge ")))
        {
            var colon = l.Text.IndexOf(':');
            var action = colon > 0 ? l.Text[..colon] : "?";
            var what = colon > 0 ? l.Text[(colon + 1)..].Trim() : l.Text;
            var outcome = what.StartsWith("done for") ? "done" : what;
            var key = $"{l.Source[7..]} {action}";
            if (!r.Bridges.TryGetValue(key, out var d)) r.Bridges[key] = d = new SortedDictionary<string, int>(StringComparer.Ordinal);
            d[outcome] = d.GetValueOrDefault(outcome) + 1;
        }
        var chron = r.Logs.Concord.Where(l => l.Source == "chronicle").ToList();
        foreach (var g in chron.GroupBy(l => l.Text.Split(' ', 2)[0] switch { "ready" => "ready", _ => l.Text.Contains(" opened") ? "opened" : l.Text.Contains(" closed") ? "closed" : l.Text.Contains(": asked ") ? "asked" : l.Text.Contains(" -> ") ? "decided" : "other" }))
            r.Chronicle.Add($"{g.Key} ({g.Count()}): {string.Join("; ", g.TakeLast(3).Select(x => x.Text))}");

        // SkyrimNet: did it register what Concord ships?
        var bridgeActions = BridgeSpecs.Selected(ws).SelectMany(s => s.Spec.Actions.Select(a => a.Name)).ToList();
        var bridgesInstalled = r.Packages.Any(p => p.Package == BridgePackage.PatchName && p.Enabled);
        var chronicleInstalled = r.Packages.Any(p => p.Package == ChroniclePackage.PatchName && p.Enabled);
        if (log == null) r.SkyrimNet.Add("no SkyrimNet.log - start the game once");
        else
        {
            if (bridgesInstalled)
                foreach (var a in bridgeActions)
                    r.SkyrimNet.Add($"action {a}: {(log.Actions.ContainsKey(a) ? "registered" : "NOT registered last session")}");
            if (chronicleInstalled)
            {
                foreach (var d in new[] { "concord_chronicle", "concord_in_chronicle", "concord_player_status", "concord_player_free" })
                    r.SkyrimNet.Add($"decorator {d}: {(log.Decorators.ContainsKey(d) ? "registered" : "NOT registered last session")}");
                r.SkyrimNet.Add($"action Concord_ChronicleNote: {(log.Actions.ContainsKey("Concord_ChronicleNote") ? "registered" : "NOT registered last session")}");
            }
        }
        r.SkyrimNet.AddRange(r.Logs.SkyrimNetProblems.Take(20));
        foreach (var e in r.Logs.Errors) r.Findings.Add($"Papyrus error in Concord's scripts ({e.Time:HH:mm}): {e.Message}");
        r.Tests.AddRange(TestRecords.All(ws));
        return r;
    }

    public static string Render(VerifyReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Verify - {DateTime.Now:yyyy-MM-dd HH:mm}").AppendLine();
        sb.AppendLine($"Last game session (Papyrus log): {r.Logs.PapyrusOpened:yyyy-MM-dd HH:mm} - {r.Logs.PapyrusLast:HH:mm}; " +
                      $"SKSE: {r.Logs.SkseLoaded} of {r.Logs.SkseChecked} plugins loaded.");
        foreach (var m in r.Logs.Missing) sb.AppendLine($"- missing log: {m}");
        sb.AppendLine().AppendLine("## Findings");
        if (r.Findings.Count == 0) sb.AppendLine("- none");
        foreach (var f in r.Findings) sb.AppendLine($"- {f}");
        sb.AppendLine().AppendLine("## Concord packages");
        foreach (var p in r.Packages)
            sb.AppendLine(p.ModDir == null ? $"- {p.Package}: not installed"
                : $"- {p.Package}: {Path.GetFileName(p.ModDir)} - {(p.Enabled ? "enabled" : "NOT enabled")}, plugin {(p.PluginActive ? "active" : "NOT active")}, {p.Files} files, {p.Losing.Count} losing, installed {p.Installed:yyyy-MM-dd HH:mm}");
        sb.AppendLine().AppendLine("## Bridge actions in the last session");
        if (r.Bridges.Count == 0) sb.AppendLine("- no bridge ran");
        foreach (var (k, d) in r.Bridges) sb.AppendLine($"- {k}: {string.Join(", ", d.Select(kv => $"{kv.Key} x{kv.Value}"))}");
        sb.AppendLine().AppendLine("## Chronicle in the last session");
        if (r.Chronicle.Count == 0) sb.AppendLine("- no Chronicle lines");
        foreach (var c in r.Chronicle) sb.AppendLine($"- {c}");
        sb.AppendLine().AppendLine("## SkyrimNet");
        foreach (var s in r.SkyrimNet) sb.AppendLine($"- {s}");
        if (r.Logs.SkseIssues.Count > 0)
        {
            sb.AppendLine().AppendLine($"## SKSE plugins that did not load ({r.Logs.SkseIssues.Count})");
            foreach (var i in r.Logs.SkseIssues) sb.AppendLine($"- {i.Dll}: {i.Line}");
        }
        sb.AppendLine().AppendLine($"## In-game tests ({r.Tests.Count} recorded)");
        foreach (var t in r.Tests) sb.AppendLine($"- {t.Id} ({t.Kind}): {t.Result} on {t.Date}{(t.Note != null ? " - " + t.Note : "")}");
        return sb.ToString();
    }
}
