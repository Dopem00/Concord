using System.Text;
using Concord.Core.Formats;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>One line of the health check: an area, how it stands (ok | look | needs | unknown), one plain sentence and the
/// next step (null: nothing to do).</summary>
/// <summary>One area of the health check. Checked: when the note it is read from was written (the "as of" of that line;
/// null: never checked, or a count made now).</summary>
public sealed record HealthLine(string Area, string Level, string Say, string? Next = null, string? Checked = null);

/// <summary>state\health-check.json: the health check's summary.</summary>
public sealed class HealthSummary
{
    public string Taken { get; set; } = "";
    public string Level { get; set; } = "ok";
    public string Headline { get; set; } = "";
    public List<HealthLine> Lines { get; set; } = [];
}

/// <summary>The health check (0.2.1, ROADMAP quick win 4): one summary a user reads in a minute, from the notes the checks
/// already wrote (crashes, SKSE plugins, saves, plugin check, updates, the logging check, log copies). It runs no long
/// check itself: an area never checked says so and names the step that checks it. The window's Health check builds the
/// same from its cards; this is the command line's and the AI apps' one.</summary>
public static class HealthCheck
{
    private static readonly string[] Newer = ["OUTDATED", "NEWER-SAME-NAME", "NEWER-OTHER-FILE"];

    private const string NoFile = "active but no file found";

    /// <summary>The game's own master files that the dependency check did not find (Skyrim VR has a sixth).</summary>
    internal static List<string> OwnMissing(System.Text.Json.Nodes.JsonNode? health) => health?["missing_masters"]?.AsArray().Select(x => $"{x}".Split(": ", 2))
        .Where(x => x is [_, NoFile] && (HcCheck.BaseMasters.Contains(x[0], StringComparer.OrdinalIgnoreCase) || x[0].Equals("SkyrimVR.esm", StringComparison.OrdinalIgnoreCase))).Select(x => x[0]).ToList() ?? [];

    /// <summary>A tick in the list without a file: the game passes it over.</summary>
    internal static bool OnlyATick(string line) => line.EndsWith(": " + NoFile, StringComparison.Ordinal);

    internal const string OwnStep = "Let Steam or GOG verify the game's files.";
    internal static string OwnWords(List<string> own) => $"{string.Join(", ", own)} {(own.Count == 1 ? "is" : "are")} missing. {(own.Count == 1 ? "It is one" : "They are some")} of the game's own files: the game will not start.";

    /// <param name="env">this PC's app settings (what a stopped `connect` left); null: not looked at</param>
    public static HealthSummary Build(Work.Workspace ws, DateTime now, Setup.AppEnv? env = null)
    {
        var st = ws.StateDir;
        var lines = Work.HalfDone.Find(ws, env).Select(h => new HealthLine("Half done", "needs", h.Text, h.Next)).ToList();

        // crashes: open ones, a known fix not installed, crashes that came back
        if (Json.Read<CrashReport>(Path.Combine(st, "crashes.json")) is { } c)
        {
            // a crash whose fix went in after it needs only a tick, not the user (as the window's Crashes card)
            var open = c.Groups.Count(g => g.OldGame == null && (g.Reopened || g.Counts && g.Verdict is (null or "open") && !g.KnownFixes.Any(f => f.InstalledIn != null && !f.CrashedSince)));
            var fix = c.Groups.Where(g => g.OldGame == null).SelectMany(g => g.KnownFixes.Where(f => f.InstalledIn == null).Select(f => (g, f))).FirstOrDefault();
            var back = c.Groups.Count(g => g.Reopened && g.OldGame == null);
            var old = c.Groups.Count(g => g.OldGame != null);
            // no log that could be read is not "no crash"
            lines.Add(c.Groups.Count == 0 && c.Unparsed.Count > 0
                ? new("Crashes", "look", $"{Count(c.Unparsed.Count, "crash log")} could not be read.", "concord crashes")
                : c.Groups.Count == 0 && c.Logs == 0 && c.KeptSessions == 0 && c.Folder.Length > 0 && !Directory.Exists(c.Folder)
                ? new("Crashes", "unknown", "The folder for crash logs is not there, so no crash log was read.", "concord crashes")
                : c.Groups.Count == 0
                ? new("Crashes", "ok", $"No crash logs{(c.KeptSessions > 0 ? $" in the last {c.KeptSessions} game sessions Concord kept" : "")}.")
                : new("Crashes", open > 0 ? "needs" : "look",
                    $"{Count(c.Groups.Count, "different crash", "different crashes")} in {Count(c.Logs, "crash log")}" +
                    (old > 0 ? $", {old} of them from another game version (old, nothing to do)" : "") +
                    (c.Groups.Count(g => g.Verdict == null && g.OldGame == null) is var nov and > 0 ? $", {nov} without your verdict" : old == c.Groups.Count ? "" : ", all with your verdict") + (back > 0 ? $"; {Count(back, "crash", "crashes")} you marked fixed came back" : "") + ".",
                    fix.f != null ? $"Install {fix.f.Name}: it is made for crash {fix.g.Number}." : c.Groups.Any(g => g.Verdict is (null or "open") && g.OldGame == null) ? "Open Crashes: mark each crash fixed, ignored or still open." : null));
        }
        else lines.Add(new("Crashes", "unknown", "Not checked yet.", "concord crashes"));

        // SKSE plugins that will not load on this game
        if (File.Exists(Deps.SkseDlls.FileFor(ws)) && Json.Read<Deps.SkseDllReport>(Deps.SkseDlls.FileFor(ws)) is { } d)
        {
            var bad = d.Dlls.Where(Deps.SkseDlls.WillNotLoad).ToList();
            var skipped = d.Dlls.Where(Deps.SkseDlls.Skipped).ToList();
            var unsure = d.Dlls.Count(x => x.Wins && x.Verdict == "unknown" && !Deps.SkseDlls.Skipped(x));
            lines.Add(d.OldJudged > 0 && d.Runtime != null
                ? new("SKSE plugins", "look", $"An older Concord judged {Count(d.OldJudged, "SKSE plugin")} by the rules of newer games. That does not count for your game ({d.Runtime}).", "Check again.")
                : bad.Count > 0
                ? new("SKSE plugins", "needs", $"{Count(bad.Count, "SKSE plugin")} will not load on your game ({d.Runtime ?? "?"}): {string.Join(", ", bad.Take(3).Select(x => x.Mod))}{(bad.Count > 3 ? ", ..." : "")}.",
                    "Get the version for your game from each mod's page, or untick it.")
                : d.KnownFixes.Count > 0
                ? new("SKSE plugins", "needs", $"Your SKSE plugins need {d.KnownFixes[0].Name} for your game ({d.Runtime ?? "?"}).", "Open SKSE plugins: it names the file.")
                : skipped.Count > 0
                ? new("SKSE plugins", "look", $"{Count(skipped.Count, "SKSE plugin")} did not load at the last start of the game: {string.Join(", ", skipped.Take(3).Select(x => x.Mod))}{(skipped.Count > 3 ? ", ..." : "")}.",
                    "Open SKSE plugins: it shows what SKSE said about each.")
                : new("SKSE plugins", unsure > 0 ? "look" : "ok", unsure > 0 && d.Runtime == null ? $"Concord did not find your game version, so it cannot judge your {Count(unsure, "SKSE plugin")}.{(d.OldJudged > 0 ? " An older Concord made this check: check again." : "")}"
                    : unsure > 0 ? $"None that will not load; Concord cannot judge {unsure} of them." : $"All fit your game version ({d.Runtime ?? "?"}{(d.Skse != null ? $", SKSE {d.Skse}" : "")})."));
            // nothing was compared: no version to compare with, or nothing that has one
            if (lines[^1] is { Level: "ok" } fine && (d.Runtime == null || d.Dlls.Count == 0))
                lines[^1] = d.Runtime == null ? fine with { Level = "unknown", Say = "Concord did not find your game version, so it compared no SKSE plugin with it.", Next = "concord dlls" }
                    : fine with { Say = "There is no SKSE plugin in your list." };
        }
        else lines.Add(new("SKSE plugins", "unknown", "Not checked yet.", "concord dlls"));

        // the newest save
        if (Json.Read<SaveListFile>(Path.Combine(st, "saves", "list.json")) is { Saves.Count: > 0 } sl)
        {
            var s = sl.Saves[0];
            lines.Add(s.Verdict switch
            {
                "WILL CRASH" => new("Saves", "needs", $"Your newest save ({Path.GetFileNameWithoutExtension(s.File)}) will not load: {s.VerdictLine}", "Open Saves: a cleaned copy can help. The save itself is never changed."),
                "RISKY" => new("Saves", "look", $"Your newest save ({Path.GetFileNameWithoutExtension(s.File)}) is close to a limit: {s.VerdictLine}", "Open Saves for what grows."),
                "OK" => new("Saves", "ok", $"Your newest save ({Path.GetFileNameWithoutExtension(s.File)}) is fine."),
                _ => new("Saves", "unknown", "Your newest save is not checked yet.", "concord saves"),
            });
            // the game wrote the same save again after its report; a newer save that cannot be read stands only under the problems
            if (!s.ReportCurrent && s.Verdict != null)
                lines[^1] = new("Saves", "unknown", $"Your newest save ({Path.GetFileNameWithoutExtension(s.File)}) was written again after its last check.", "concord saves");
            if (sl.NewestUnread is { } bad)
                lines[^1] = new("Saves", "look", $"Your newest save ({Path.GetFileNameWithoutExtension(bad)}) could not be read.", "Try it in the game. If it does not load, load the one before it.");
        }
        else lines.Add(new("Saves", "unknown", "Not checked yet.", "concord saves"));

        // plugins: missing masters (the game will not start), houseCARL's open problems
        var health = Node(Path.Combine(st, "health.json"));
        // "X.esp: active but no file found" is a tick without a file: the game passes it over, except for one of its own five
        var own = OwnMissing(health);
        var unmet = health?["missing_masters"]?.AsArray().Select(x => x?.ToString() ?? "").Where(x => x.Contains(" needs ")).ToList() ?? [];
        var masters = unmet.Count;
        // one file can be missed by several plugins: both are counted, as the Plugin check page counts the files
        var missed = unmet.Select(Deps.MissingMaster.Read).OfType<Deps.MissingMaster>().ToList();
        var (needing, missing) = (missed.Select(x => x.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).Count() + masters - missed.Count, missed.Select(x => x.Master).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var hc = Node(Path.Combine(st, "hccheck.json"));
        var lid = Json.Read<LightIdReport>(LightId.FileFor(st)) is { Look: > 0 } li ? li : null;
        var lost = LostSettings.Load(st) is { } lo && LostSettings.ToLook(lo) > 0 ? lo : null;
        if (own.Count > 0) lines.Add(new("Plugins", "needs", OwnWords(own), OwnStep));
        else if (health == null && hc == null && lost == null) lines.Add(new("Plugins", "unknown", "Not checked yet.", "concord deps"));
        else if (masters > 0) lines.Add(new("Plugins", "needs", $"{Count(needing, "plugin")} {(needing == 1 ? "needs" : "need")} {(missing <= 1 ? "a master that is" : $"{missing} masters that are")} not active: the game will not start.", "Open Plugin check for which ones."));
        else if (health?["unreadable_files"] is System.Text.Json.Nodes.JsonArray un && un.Select(x => $"{x}").Where(x => EspHeader.IsPlugin(x.Split(": ", 2)[0])).ToList() is { Count: > 0 } bad)
            lines.Add(new("Plugins", "look", $"{Count(bad.Count, "plugin")} could not be read, so nobody knows which masters {(bad.Count == 1 ? "it needs" : "they need")}: {string.Join(", ", bad.Take(3).Select(x => x.Split(": ", 2)[0]))}{(bad.Count > 3 ? ", ..." : "")}.", "Install the mod again, or untick the plugin."));
        else if (lost != null && lid == null) lines.Add(new("Plugins", "look", LostSettings.Short(lost), "Open Plugin check, then Lost script settings."));
        else if (lid != null)
            lines.Add(new("Plugins", "look", $"{Count(lid.Rows.Count(x => x.Items.Any(i => i.Look)), "plugin has", "plugins have")} IDs too high for a light plugin (light master): in game they change the wrong object or add a copy.{(lost == null ? "" : " " + LostSettings.Short(lost))}", "Open Plugin check, then IDs in light plugins."));
        else if (health == null) lines.Add(new("Plugins", "unknown", "Masters are not checked yet.", "concord deps"));
        else lines.Add(new("Plugins", hc == null ? "unknown" : "ok", hc == null ? "Every plugin's masters are there. houseCARL's plugin check has not run." : "Every plugin's masters are there."));
        var toLook = (hc?["rows"] as System.Text.Json.Nodes.JsonArray ?? []).SelectMany(x => x?["open"] as System.Text.Json.Nodes.JsonObject ?? []).Where(x => !NotForThePlayer.Contains(x.Key)).Sum(x => x.Value!.GetValue<int>());
        if (toLook > 0 && lines[^1].Level is "ok" or "unknown")
            lines[^1] = new("Plugins", "look", $"houseCARL's plugin check found {Count(toLook, "problem")} to look at." + (health != null ? " Every plugin's masters are there." : ""), "Open Plugin check.");

        // updates: newer files on Nexus
        if (Node(Path.Combine(st, "updates-plan.json")) is { } up && up["verdicts"] is System.Text.Json.Nodes.JsonObject v)
        {
            var newer = Newer.Sum(k => v[k]?.GetValue<int>() ?? 0);
            var notAsked = Math.Max(v["NOT-FETCHED"]?.GetValue<int>() ?? 0, up["not_asked"]?.GetValue<int>() ?? 0);
            if (up["linked"]?.GetValue<int>() == 0)
                lines.Add(new("Updates", "unknown", "No mod was compared with its Nexus page.", "concord updates plan"));
            else if (notAsked > 0)
                lines.Add(new("Updates", newer > 0 ? "look" : "unknown", (newer > 0 ? $"{Count(newer, "mod has", "mods have")} a newer file on Nexus. " : "") +
                    $"{Count(notAsked, "mod was", "mods were")} not looked up on Nexus.", "Check for updates again with the internet on."));
            else lines.Add(newer > 0 ? new("Updates", "look", $"{Count(newer, "mod has", "mods have")} a newer file on Nexus.", "Open Updates for the order and what to redo.")
                : new("Updates", "ok", "Your mods are up to date with their Nexus pages."));
            // "up to date" only for what was compared: a mod without a file number, or whose page or file is gone, was not
            var same = v["CURRENT"]?.GetValue<int>() ?? 0;
            var rest = v.Sum(x => x.Value!.GetValue<int>()) - same;
            if (up["only"] is System.Text.Json.Nodes.JsonArray { Count: > 0 } only)
                lines[^1] = new("Updates", newer > 0 ? "look" : "unknown", $"The last check was only for {Count(only.Count, "mod")}{(newer > 0 ? $", and {newer} of them {(newer == 1 ? "has" : "have")} a newer file on Nexus" : "")}.", "concord updates plan");
            else if (newer == 0 && notAsked == 0 && same + rest == 0)
                lines[^1] = new("Updates", "unknown", "No mod was compared with its Nexus page.", "concord updates plan");
            else if (newer == 0 && notAsked == 0 && rest > 0)
                lines[^1] = new("Updates", same > 0 ? "ok" : "unknown", $"No newer file for the {Count(same, "mod")} Concord could compare; {rest} could not be compared for certain (the page or the file is gone, or Mod Organizer does not know which file you have).");
        }
        else lines.Add(new("Updates", "unknown", "Not checked yet.", "concord updates plan"));

        // logging and log copies
        if (Json.Read<LoggingReport>(Path.Combine(st, "logging.json")) is { } lg)
        {
            var worst = lg.Findings.Where(f => f.Level != "ok").OrderBy(f => f.Level == "needs" ? 0 : 1).FirstOrDefault();
            // .NET Script Framework is a crash logger too, but Concord does not read its logs: then no crash here is no good news
            var unread = lg.Findings.FirstOrDefault(f => f is { Id: "crash-logger", Level: "ok", Do: not null });
            lines.Add(worst == null && unread != null ? new("Logging", "look", $"{unread.Title}. {unread.Say}", unread.Do)
                : worst == null ? new("Logging", "ok", $"A crash logger is in, the logs are where Concord looks, Papyrus logging is {(lg.PapyrusLogging ? "on" : "off")}.")
                : new("Logging", worst.Level, $"{worst.Title}. {worst.Say}", worst.Fix != null ? $"concord logs fix {worst.Fix}" : worst.Do));
        }
        else lines.Add(new("Logging", "unknown", "Not checked yet.", "concord logs check"));
        var kept = LogCopies.Sessions(ws.Root);
        lines.Add(kept.Count > 0 ? new("Log copies", "ok", $"Concord keeps the logs of the last {Count(kept.Count, "game session")} ({LogCopies.Mb(kept.Sum(k => k.Bytes))}).")
            : new("Log copies", "ok", "No game session kept yet: Concord copies the logs after each one (concord logs keep)."));

        // the "as of" of each line: when its note was written (an old crashes.json must not read as today's; Grok p384)
        var notes = new Dictionary<string, string[]>
        {
            ["Crashes"] = [Path.Combine(st, "crashes.json")], ["SKSE plugins"] = [Deps.SkseDlls.FileFor(ws)],
            ["Saves"] = [Path.Combine(st, "saves", "list.json")], ["Plugins"] = [Path.Combine(st, "health.json"), Path.Combine(st, "hccheck.json"), LightId.FileFor(st), LostSettings.FileFor(st)],
            ["Updates"] = [Path.Combine(st, "updates-plan.json")], ["Logging"] = [Path.Combine(st, "logging.json")],
        };
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Level != "unknown" && notes.TryGetValue(lines[i].Area, out var files) && files.Where(File.Exists).Select(File.GetLastWriteTime).DefaultIfEmpty().Max() is var t && t != default)
                lines[i] = lines[i] with { Checked = t.ToString("yyyy-MM-dd HH:mm") };
        var level = lines.Any(l => l.Level == "needs") ? "needs" : lines.Any(l => l.Level == "look") ? "look" : "ok";
        var needs = lines.Count(l => l.Level == "needs");
        var look = lines.Count(l => l.Level == "look");
        var unknown = lines.Count(l => l.Level == "unknown");
        if (level == "ok" && unknown > 0) level = "unknown";
        var headline = needs > 0 ? $"{Count(needs, "thing needs", "things need")} you now{(look > 0 ? $", {look} worth a look" : "")}."
            : look > 0 ? $"Nothing urgent; {Count(look, "thing is", "things are")} worth a look."
            : unknown > 0 ? "Nothing found in what was checked." : "All good.";
        if (unknown > 0) headline += $" {Count(unknown, "part is", "parts are")} not checked yet.";
        return new HealthSummary { Taken = now.ToString("s"), Level = level, Headline = headline, Lines = lines };
    }

    // as the window counts: two kinds of face matter only when it looks wrong in the game, and empty script links are for the mod's author
    private static readonly HashSet<string> NotForThePlayer = ["facegen:split_bake", "facegen:bake_absent", "facegen:foreign_index", "unbound_object", "unbound_scalar"];

    private static System.Text.Json.Nodes.JsonNode? Node(string path) => File.Exists(path) ? Json.Read<System.Text.Json.Nodes.JsonNode>(path) : null;

    public static string Render(HealthSummary h)
    {
        var sb = new StringBuilder("# Health check\n\n").AppendLine(h.Headline).AppendLine();
        foreach (var l in h.Lines.OrderBy(l => Rank(l.Level)))
            sb.AppendLine($"- {Word(l.Level)} {l.Area}: {l.Say}{(l.Next != null ? $" Next: {l.Next}" : "")}{AsOf(l)}");
        return sb.ToString();
    }

    /// <summary>" (checked yyyy-MM-dd HH:mm)" for a line read from a note, else "".</summary>
    public static string AsOf(HealthLine l) => l.Checked != null ? $" (checked {l.Checked})" : "";

    public static int Rank(string level) => level switch { "needs" => 0, "look" => 1, "unknown" => 2, _ => 3 };

    public static string Word(string level) => level switch { "needs" => "[needs you]", "look" => "[worth a look]", "unknown" => "[not checked]", _ => "[fine]" };

    private static string Count(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";
}
