using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Deps;

namespace Concord.Core.Verify;

/// <summary>One thing to install (ROADMAP 2.2, "recommend and point"): Do = the step in one plain sentence ("Install the
/// file of X made for game 1.6.1170"), Url = the page to get it from (the mod's own page from MO2's meta.ini, or the
/// known fix's page), Why = what Concord found. Kind: skse (SKSE itself), dll (a plugin DLL SKSE will not load),
/// known-fix (a published fix for a crash or a check finding), check (a fix that is installed but did not hold).
/// Concord writes no file for any of them. Three more kinds (ROADMAP 2.4 / 2.5): save (a cleaned COPY of a save through
/// ReSaver++, after a preview and the user's yes; the save itself is never touched), links (broken links fixed in one
/// new patch plugin, after a preview and the user's yes), masters (a plugin whose master is missing: get it, or the
/// plugin off through the undoable 'mo2 set').</summary>
public sealed record FixItem(string Kind, string Do, string? Url, string Why, string? Mod = null, string? File = null, string? Have = null)
{
    /// <summary>The crashes behind it (known fixes for crashes), 0 otherwise.</summary>
    public int Crashes { get; init; }
    /// <summary>The Concord command that does the step (a cleaned save copy, the link patch's preview), null = a file to get.</summary>
    public string? Command { get; init; }
    /// <summary>save: the save's file name (the window's clean button names it).</summary>
    public string? Save { get; init; }
}

public sealed class FixItReport
{
    public string Taken { get; set; } = "";
    public string? Runtime { get; set; }
    public string? Skse { get; set; }
    public List<FixItem> Items { get; set; } = [];
    /// <summary>What was not read (a check that has not run yet), in plain words.</summary>
    public List<string> Missing { get; set; } = [];
}

/// <summary>Builds "Fix it" from the checks that already ran (skse-dlls.json, crashes.json): every SKSE plugin SKSE refuses
/// on this game becomes "install the right file" with its mod page, every published fix for a crash or finding that is
/// not installed becomes "install this", and an installed fix the game crashed past becomes "update / check it".</summary>
public static partial class FixIt
{
    public const string SkseUrl = "https://www.nexusmods.com/skyrimspecialedition/mods/30379";

    public static string FileFor(Work.Workspace ws) => Path.Combine(ws.StateDir, "fixit.json");

    [GeneratedRegex(@"needs SKSE (?<v>[0-9.]+)")]
    private static partial Regex NeedsSkse();

    [GeneratedRegex(@"built only for (?<l>.+?); the game is")]
    private static partial Regex BuiltFor();

    /// <summary>pageOf: a mod folder's page (meta.ini url or Nexus id) and the version MO2 recorded; null = none known.</summary>
    /// <param name="save">the newest save ReSaver++ read, with its report (the Saves check)</param>
    /// <param name="links">the broken-link plan (state\linkfix.json), when it was made</param>
    public static FixItReport Build(SkseDllReport? dlls, CrashReport? crashes, Func<string, (string? Url, string? Version)> pageOf, DateTime now,
        (string File, string Written, ReSaverReport Report)? save = null, LinkFixPlan? links = null)
    {
        var r = new FixItReport { Taken = now.ToString("s"), Runtime = dlls?.Runtime, Skse = dlls?.Skse };
        if (dlls == null) r.Missing.Add("The SKSE plugin check has not run yet (concord dlls): no DLL advice.");
        if (crashes == null) r.Missing.Add("The crash check has not run yet (concord crashes): no crash fixes.");
        if (dlls != null)
        {
            // SKSE's own log wins over the static rules: a DLL it reported "loaded correctly" asks for no other file
            var refused = dlls.Dlls.Where(d => d.Wins && d.Verdict == "refused" && !SkseDlls.Disagrees(d)).ToList();
            // SKSE itself first: one update fixes every plugin that needs a newer SKSE
            var needs = refused.Where(d => d.Basis == "SKSE minimum").ToList();
            if (needs.Count > 0)
            {
                var max = needs.Select(d => NeedsSkse().Match(d.Why)).Where(m => m.Success).Select(m => m.Groups["v"].Value)
                    .OrderByDescending(v => Extract.SkseDll.Pack(v)).FirstOrDefault();
                r.Items.Add(new FixItem("skse", $"Update SKSE to {max ?? "the newest version"} or newer{(dlls.Skse != null ? $" (you have {dlls.Skse})" : "")}.",
                    SkseUrl, $"SKSE will not load {Count(needs.Count, "plugin")} that need{(needs.Count == 1 ? "s" : "")} a newer SKSE: " +
                             string.Join(", ", needs.Select(d => Path.GetFileName(d.File)).Take(6)) + (needs.Count > 6 ? ", ..." : "") + ".",
                    Have: dlls.Skse));
            }
            foreach (var d in refused.Where(d => d.Basis != "SKSE minimum"))
            {
                var file = Path.GetFileName(d.File);
                var (url, version) = pageOf(d.Mod);
                var mod = $"\"{d.Mod}\"";
                var step = d.Basis switch
                {
                    "SE API" => $"Install the AE build of {mod} (the file on its page for game {dlls.Runtime ?? "1.6 or newer"}): {file} is an SE-only build that SKSE for AE does not load.",
                    "Address Library" => $"Install a newer build of {mod} (one made after May 2025): SKSE {dlls.Skse ?? ""} refuses {file} as built for the old Address Library.",
                    "runtime list" => $"Install the file of {mod} made for your game version {dlls.Runtime ?? "?"}: {file} is built only for " +
                                      $"{(BuiltFor().Match(d.Why) is { Success: true } m ? m.Groups["l"].Value : "another game version")}.",
                    _ => $"Install a file of {mod} that loads on game {dlls.Runtime ?? "?"} and SKSE {dlls.Skse ?? "?"}: SKSE does not load {file}.",
                };
                if (url == null) step += " Its mod folder names no page (no Nexus id in MO2's meta.ini): look the mod up by its name.";
                r.Items.Add(new FixItem("dll", step, url, d.Why + (d.Log != null ? $" (SKSE's log: {d.Log})" : ""), d.Mod, d.File, version));
            }
            foreach (var k in dlls.KnownFixes.Where(k => k.InstalledIn == null))
                r.Items.Add(new FixItem("known-fix", $"Install \"{k.Name}\".", NullIfEmpty(k.Url), Strip(k.Line)));
        }
        if (crashes != null)
        {
            // one item per fix, however many crash groups it is made for; harmless / fixed groups and other profiles' left out
            var byFix = new Dictionary<string, (KnownFixRef Fix, int Crashes, List<string> Where, bool Since)>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in crashes.Groups.Where(g => !g.OtherProfileOnly && !(g.Verdict is "harmless" or "fixed" && !g.Reopened)))
                foreach (var k in g.KnownFixes)
                {
                    var had = byFix.GetValueOrDefault(k.Id, (k, 0, [], false));
                    had.Where.Add(g.Location);
                    byFix[k.Id] = (had.Fix, had.Crashes + g.Files.Count, had.Where, had.Since || k.CrashedSince);
                }
            foreach (var (fix, n, where, since) in byFix.Values.OrderByDescending(x => x.Crashes))
            {
                var at = $"{Count(n, "crash")} at {string.Join(", ", where.Distinct().Take(3))}";
                if (fix.InstalledIn == null)
                    r.Items.Add(new FixItem("known-fix", $"Install \"{fix.Name}\".", NullIfEmpty(fix.Url), $"{at}. {Strip(fix.Line)}") { Crashes = n });
                else if (since)
                    r.Items.Add(new FixItem("check", $"Update \"{fix.Name}\" to the newest file on its page and check its SKSE log: the game crashed this way after it was installed.",
                        NullIfEmpty(fix.Url), $"{at}; installed in the mod \"{fix.InstalledIn}\"{(fix.InstalledAt != null ? $" since about {fix.InstalledAt[..10]}" : "")}.",
                        fix.InstalledIn, fix.InstalledFile) { Crashes = n });
            }
        }
        // the same step twice (two crash groups and a DLL finding naming one fix): once
        r.Items = r.Items.GroupBy(i => (i.Kind == "check" ? "check" : "install", i.Do)).Select(x => x.First()).ToList();
        if (SaveItem(save) is { } s) r.Items.Add(s);
        if (links != null)
        {
            if (links.Fixed > 0)
                r.Items.Add(new FixItem("links", $"Fix {Count(links.Fixed, "record")} with broken links in one new patch plugin (preview first; the original plugins stay as they are).",
                    null, $"The plugin check found {Count(links.Records.Sum(x => x.Targets.Count), "link")} into records no plugin defines; " +
                          $"{Count(links.Edits, "edit")} remove or repoint them" +
                          (links.Records.Count > links.Fixed ? $"; {links.Records.Count - links.Fixed} left out (the preview says why)" : "") + ".")
                    { Command = "concord fixit links" });
            foreach (var m in links.MissingMasters)
                r.Items.Add(new FixItem("masters", $"Install {string.Join(", ", m.Masters)} (needed by {m.Plugin}), or turn {m.Plugin} off.",
                    m.Mod != null ? pageOf(m.Mod).Url : null, $"{m.Plugin} names {(m.Masters.Count == 1 ? "a master" : "masters")} your list does not have; " +
                                                             $"the game does not start with it. Turning it off is undoable: {m.Off}", m.Mod) { Command = m.Off });
        }
        else r.Missing.Add("The broken-link plan has not been made yet (concord fixit links, after the plugin check): no patch for broken links.");
        return r;
    }

    /// <summary>A cleaned copy of the newest save ReSaver++ read, when its report shows something ReSaver++ cleans: script
    /// instances whose script is gone (undefined) or that sit on nothing (unattached), calls queued in floods. Many lists
    /// carry a few harmlessly; the step says so, and the copy is the user's to load-test.</summary>
    public static FixItem? SaveItem((string File, string Written, ReSaverReport Report)? save)
    {
        if (save is not { } s || s.Report.Error != null) return null;
        var r = s.Report;
        long undefined = r.Count("undefined instances"), unattached = r.Count("Unattached instances"), flooded = r.Floods.Sum(f => (long)f.Count);
        if (undefined + unattached + flooded == 0) return null;
        var parts = new List<string>();
        if (undefined > 0) parts.Add($"{undefined:N0} script instance{(undefined == 1 ? "" : "s")} whose script is gone");
        if (unattached > 0) parts.Add($"{unattached:N0} unattached");
        if (flooded > 0) parts.Add($"{flooded:N0} call{(flooded == 1 ? "" : "s")} queued in floods ({string.Join(", ", r.Floods.Take(3).Select(f => f.Name))})");
        var name = Path.GetFileNameWithoutExtension(s.File);
        return new FixItem("save", $"Make a cleaned copy of the save \"{name}\" with ReSaver++ (your save stays as it is; you load-test the copy).", null,
            $"ReSaver++ read it on {s.Written}: {string.Join(", ", parts)}. A few of these are often harmless; many slow the game's scripts or come from a removed mod.",
            File: s.File) { Command = $"concord saves clean \"{name}\" --yes", Save = name };
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private static string Strip(string line) => line.StartsWith("KNOWN FIX: ", StringComparison.Ordinal) ? line["KNOWN FIX: ".Length..] : line;

    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : what.EndsWith('h') ? "es" : "s")}";

    /// <summary>A mod folder's page: meta.ini's url, else its Nexus id on the game's Nexus site; and the version MO2 recorded.</summary>
    public static (string? Url, string? Version) PageOf(string modsDir, string mod)
    {
        if (string.IsNullOrEmpty(mod) || mod == Vfs.VirtualData.GameLayer) return (null, null);
        var dir = Path.Combine(modsDir, mod);
        if (!Directory.Exists(dir)) return (null, null);
        var m = Mo2.ModMeta.Read(dir);
        if (m.Url is { } u && u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return (u, m.Version);
        if (m.ModId is { } id && int.TryParse(id, out var n) && n > 0)
        {
            var game = (m.GameName ?? "skyrimse").ToLowerInvariant() switch
            {
                "skyrimvr" => "skyrimspecialedition",
                "skyrim" => "skyrim",
                _ => "skyrimspecialedition",
            };
            return ($"https://www.nexusmods.com/{game}/mods/{n}", m.Version);
        }
        return (null, m.Version);
    }

    public static string Summary(FixItReport r) =>
        r.Items.Count == 0 ? "Fix it: nothing to do" + (r.Missing.Count > 0 ? $" ({r.Missing.Count} check(s) not run yet)" : " - no refused SKSE plugin, no missing known fix")
                           : $"Fix it: {Count(r.Items.Count, "step")} ({string.Join(", ", r.Items.GroupBy(i => i.Kind).Select(g => $"{g.Count()} {g.Key}"))})";

    public static string Render(FixItReport r)
    {
        var sb = new StringBuilder("# Fix it: what to install\n\n");
        sb.AppendLine($"Game {r.Runtime ?? "?"}, SKSE {r.Skse ?? "?"}. Concord changes no game file for the install steps: each is a file to get from the page named. " +
                      "The save and broken-link steps Concord does itself after a preview and your yes: a cleaned COPY of a save, a NEW patch plugin.\n");
        if (r.Items.Count == 0) sb.AppendLine("Nothing to install from the checks that ran.");
        var n = 0;
        foreach (var i in r.Items)
        {
            sb.AppendLine($"{++n}. {i.Do}");
            if (i.Url != null) sb.AppendLine($"   - Page: {i.Url}");
            if (i.Have != null) sb.AppendLine($"   - You have: {i.Have}");
            if (i.Command != null) sb.AppendLine($"   - Concord does it (after a preview and your yes): {i.Command}");
            sb.AppendLine($"   - Why: {i.Why}");
        }
        if (r.Missing.Count > 0) sb.AppendLine().AppendLine("## Not checked").AppendLine().AppendLine(string.Join("\n", r.Missing.Select(m => "- " + m)));
        return sb.ToString();
    }
}
