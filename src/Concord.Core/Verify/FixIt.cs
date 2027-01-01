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
    /// <summary>masters: the plugin that stops the start, and what it needs ("A.esm and B.esm").</summary>
    public string? Plugin { get; init; }
    public string? Needs { get; init; }
}

public sealed class FixItReport : System.Text.Json.Serialization.IJsonOnDeserialized
{
    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        if (Rules < 1 && Items != null && (Runtime == null || Deps.SkseDlls.Cmp(Runtime, "1.6.0") < 0)) Items.RemoveAll(i => i.Kind is "dll" or "skse");
    }

    public string Taken { get; set; } = "";
    public string? Runtime { get; set; }
    public string? Skse { get; set; }
    /// <summary>1: the SKSE plugins were judged by the rules of the game they are for (0.2.4). A list without it is from an
    /// older Concord: on 1.5.97 and VR its "wrong file" steps do not count, and are left out when it is read (the window does the same).</summary>
    public int Rules { get; set; }
    public List<FixItem> Items { get; set; } = [];
    /// <summary>What was not read (a check that has not run yet), in plain words.</summary>
    public List<string> Missing { get; set; } = [];
    /// <summary>A check that did run but has no answer: running it again does not help, so it is no "not run yet".</summary>
    public List<string> NoAnswer { get; set; } = [];
    /// <summary>What was read, but is from before the list changed, in plain words.</summary>
    public List<string> Old { get; set; } = [];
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
    /// <param name="masters">Concord's own check of the masters, which needs no houseCARL; null = it has not run</param>
    /// <param name="hasSaves">there is a save to look at</param>
    public static FixItReport Build(SkseDllReport? dlls, CrashReport? crashes, Func<string, (string? Url, string? Version)> pageOf, DateTime now,
        (string File, string Written, ReSaverReport Report)? save = null, LinkFixPlan? links = null, MasterCheck? masters = null, bool hasSaves = false)
    {
        var r = new FixItReport { Taken = now.ToString("s"), Runtime = dlls?.Runtime, Skse = dlls?.Skse, Rules = 1 };
        if (masters == null) r.Missing.Add("The check for missing masters has not run yet (concord deps): a plugin that stops the game at its start is not named here.");
        else if (masters.Old) r.Old.Add($"Your list has changed since the check for missing masters ({masters.When:yyyy-MM-dd HH:mm}). Run it again: concord deps");
        if (dlls == null) r.Missing.Add("The SKSE plugin check has not run yet (concord dlls): no DLL advice.");
        // an older Concord's note first: this one may find the game version that one did not
        else if (dlls.OldJudged > 0) r.Missing.Add($"An older Concord checked your SKSE plugins {(dlls.Runtime == null ? "without your game version" : "by the wrong rules for your game")}. Check them again (concord dlls).");
        else if (dlls.Runtime == null && dlls.Dlls.Any(d => d.Wins && d.Verdict == "unknown")) r.NoAnswer.Add("Concord did not find your game version, so it could not check your SKSE plugins. Is the game folder in Mod Organizer's settings the right one?");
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
                    // the other way round before game 1.6: that file is too new, not too old
                    "SE API" when dlls.Runtime != null && SkseDlls.Cmp(dlls.Runtime, "1.6.0") < 0 =>
                        $"Install the file of {mod} made for game {dlls.Runtime}: {file} is built only for game 1.6 and newer.",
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
            // one item per fix, however many crash groups it is made for; harmless / fixed groups, other profiles' and those of another
            // game version left out
            var byFix = new Dictionary<string, (KnownFixRef Fix, int Crashes, List<string> Where, bool Since)>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in crashes.Groups.Where(g => !g.OtherProfileOnly && g.OldGame == null && !(g.Verdict is "harmless" or "fixed" && !g.Reopened)))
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
                    r.Items.Add(new FixItem("check", $"Update \"{fix.Name}\" to the newest file for your game version on its page and check its SKSE log: the game crashed this way after it was installed.",
                        NullIfEmpty(fix.Url), $"{at}; installed in the mod \"{fix.InstalledIn}\"{(fix.InstalledAt != null ? $" since about {fix.InstalledAt[..10]}" : "")}.",
                        fix.InstalledIn, fix.InstalledFile) { Crashes = n });
            }
        }
        // the same step twice (two crash groups and a DLL finding naming one fix): once
        r.Items = r.Items.GroupBy(i => (i.Kind == "check" ? "check" : "install", i.Do)).Select(x => x.First()).ToList();
        // nothing else matters while the game does not start
        r.Items.InsertRange(0, MasterItems(links, masters, pageOf));
        if (SaveItem(save) is { } s) r.Items.Add(s);
        if (hasSaves && save is not { Report.Error: null }) r.Missing.Add("ReSaver++ has not read a save yet (concord saves): what removed mods left in it is not known.");
        if (links != null)
        {
            if (links.Fixed > 0)
                r.Items.Add(new FixItem("links", $"Fix {Count(links.Fixed, "record")} with broken links in one new patch plugin (preview first; the original plugins stay as they are).",
                    null, $"The plugin check found {Count(links.Records.Sum(x => x.Targets.Count), "link")} into records no plugin defines; " +
                          $"{Count(links.Edits, "edit")} remove or repoint them" +
                          (links.Records.Count > links.Fixed ? $"; {links.Records.Count - links.Fixed} left out (the preview says why)" : "") + ".")
                    { Command = "concord fixit links" });
        }
        else r.Missing.Add("The broken-link plan has not been made yet (concord fixit links, after the plugin check): no patch for broken links.");
        return r;
    }

    /// <summary>One step for each plugin that misses a master, from Concord's own check and from houseCARL's (the broken-link
    /// plan). A plugin both name is one step, with every master one of them misses.</summary>
    private static IEnumerable<FixItem> MasterItems(LinkFixPlan? links, MasterCheck? own, Func<string, (string? Url, string? Version)> pageOf)
    {
        var need = (own?.Missing ?? []).Select(m => (m.Plugin, m.Master)).Concat((links?.MissingMasters ?? []).SelectMany(m => m.Masters.Select(x => (m.Plugin, Master: x))));
        foreach (var g in need.GroupBy(x => x.Plugin, StringComparer.OrdinalIgnoreCase))
        {
            var (plugin, missing) = (g.Key, g.Select(x => x.Master).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            var link = links?.MissingMasters.FirstOrDefault(m => m.Plugin.Equals(plugin, StringComparison.OrdinalIgnoreCase));
            var step = link != null && own?.Missing.Any(m => m.Plugin.Equals(plugin, StringComparison.OrdinalIgnoreCase)) != true ? link.Step : MissingMaster.Do(plugin, missing, own?.Missing);
            var mod = link?.Mod ?? own?.Mods.GetValueOrDefault(plugin);
            var off = $"concord mo2 set --plugin \"{plugin}\" --off";
            yield return new FixItem("masters", $"{char.ToUpperInvariant(step[0])}{step[1..]} (needed by {plugin}), or turn {plugin} off.", mod != null ? pageOf(mod).Url : null,
                $"{plugin} names {(missing.Count == 1 ? "a master" : "masters")} your list does not load; the game does not start with it. Turning it off can be undone until you open MO2 again: {off}", mod)
                { Command = off, Plugin = plugin, Needs = string.Join(" and ", missing) };
        }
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

    /// <summary>What stops the start comes first; "nothing to do" only when every check has run on the list as it is.</summary>
    public static string Summary(FixItReport r)
    {
        var gaps = string.Join(", ", new[]
        {
            r.Missing.Count > 0 ? $"{Count(r.Missing.Count, "check")} {(r.Missing.Count == 1 ? "has" : "have")} not run yet" : "",
            r.NoAnswer.Count > 0 ? $"{Count(r.NoAnswer.Count, "check")} gave no answer" : "",
            r.Old.Count > 0 ? $"{Count(r.Old.Count, "check")} {(r.Old.Count == 1 ? "is" : "are")} older than your list" : "",
        }.Where(x => x.Length > 0));
        if (r.Items.Count == 0) return "Fix it: nothing " + (gaps.Length > 0 ? "found, but " + gaps : "to do - no missing master, no refused SKSE plugin, no missing known fix");
        return (Stops(r) is { } stops ? stops + " " : "") + $"Fix it: {Count(r.Items.Count, "step")} ({string.Join(", ", r.Items.GroupBy(i => i.Kind).Select(g => $"{g.Count()} {g.Key}"))})" +
               (gaps.Length > 0 ? "; " + gaps : "");
    }

    /// <summary>"The game will not start: A.esp needs B.esm.", null when no plugin misses a master.</summary>
    public static string? Stops(FixItReport r)
    {
        var l = r.Items.Where(i => i.Kind == "masters").ToList();
        return l.Count == 0 ? null : "The game will not start: " + string.Join("; ", l.Take(2).Select(i => $"{i.Plugin} needs {i.Needs}")) + (l.Count > 2 ? $"; and {Count(l.Count - 2, "more plugin")}" : "") + ".";
    }

    public static string Render(FixItReport r)
    {
        var sb = new StringBuilder("# Fix it: what to install\n\n");
        sb.AppendLine($"Game {r.Runtime ?? "?"}, SKSE {r.Skse ?? "?"}. Concord changes no game file for the install steps: each is a file to get from the page named. " +
                      "The save and broken-link steps Concord does itself after a preview and your yes: a cleaned COPY of a save, a NEW patch plugin.\n");
        if (Stops(r) is { } stops) sb.AppendLine($"**{stops}**\n");
        foreach (var o in r.Old) sb.AppendLine(o + "\n");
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
        if (r.Missing.Count + r.NoAnswer.Count > 0) sb.AppendLine().AppendLine("## Not checked").AppendLine().AppendLine(string.Join("\n", r.Missing.Concat(r.NoAnswer).Select(m => "- " + m)));
        return sb.ToString();
    }
}
