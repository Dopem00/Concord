using System.Text;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Verify;

/// <summary>One thing the logging check found, with the step it offers. Level: ok | look | needs. Fix: the id
/// 'concord logs fix' takes (papyrus-off, papyrus-on: the file and the exact lines to set, a guided step Concord does not
/// make itself), or null; Do: what to do by hand (install a mod, a setting), with Link when a page helps.</summary>
public sealed record LoggingFinding(string Id, string Level, string Title, string Say, string? Fix = null, string? Do = null, string? Link = null);

/// <summary>state\logging.json: what 'concord logs check' found.</summary>
public sealed class LoggingReport
{
    public string Taken { get; set; } = "";
    /// <summary>The My Games folder the log readers use and why (GameFolders).</summary>
    public string MyGames { get; set; } = "";
    public string Why { get; set; } = "";
    public List<LoggingFinding> Findings { get; set; } = [];
    /// <summary>Papyrus logging as the game will run it: the INI files the game really loads (GameInis), nothing MO2 only
    /// lists (its INI Tweaks are never applied).</summary>
    public bool PapyrusLogging { get; set; }
    /// <summary>The Skyrim.ini the game reads (the MO2 profile's with local settings, else My Games'): where the Papyrus
    /// lines go.</summary>
    public string? IniFile { get; set; }
    /// <summary>A Papyrus setting set in a file that wins over Skyrim.ini (SkyrimCustom.ini, a plugin INI): key -> file.</summary>
    public Dictionary<string, string> PapyrusFrom { get; set; } = [];
    public string Level => Findings.Any(f => f.Level == "needs") ? "needs" : Findings.Any(f => f.Level == "look") ? "look" : "ok";
}

/// <summary>The logging check (0.2.1, ROADMAP quick win 2; a Nexus user's "my logging is a mess"): is a crash logger installed
/// and loading (Crash Logger SSE AE VR or Trainwreck), where the game, SKSE and Papyrus logs really go, Papyrus logging on
/// only while hunting a script problem (it costs speed), stale or missing logs. Each finding says what to do. The Papyrus
/// one is a guided step: the Skyrim.ini the game reads and the exact lines (Guide). Concord does not write it: MO2 never
/// applies a mod's INI Tweaks (MO2 issue #215; Grok p384), and editing the user's Skyrim.ini is the user's call.</summary>
public static class LoggingCheck
{
    public const string CrashLoggerPage = "https://www.nexusmods.com/skyrimspecialedition/mods/59818";
    /// <summary>The setting (concord tools set) for how many days old SKSE's log may be before the check says so.</summary>
    public const string StaleDaysSetting = "logging-stale-days";

    /// <summary>The Papyrus settings the check reads and the guide sets: logging, tracing, debug information (line numbers
    /// in stacks), profiling.</summary>
    public static readonly string[] PapyrusKeys = ["bEnableLogging", "bEnableTrace", "bLoadDebugInformation", "bEnableProfiling"];

    private static bool On(string? v) => v != null && v.Trim() is "1" or "true" or "True";

    /// <param name="papyrus">The [Papyrus] values as the game's INI files resolve them (GameInis), key -> value and the file
    /// that sets it; missing = not set.</param>
    /// <param name="iniFile">The Skyrim.ini the game reads (null: not known).</param>
    /// <param name="staleDays">SKSE's log older than this is called stale.</param>
    public static LoggingReport Run(VirtualData data, GameFolders.Place place, IReadOnlyDictionary<string, (string Value, string From)> papyrus,
        string? iniFile, DateTime now, int staleDays = 30)
    {
        var r = new LoggingReport { Taken = now.ToString("s"), MyGames = place.MyGames, Why = place.Why, IniFile = iniFile };
        var skseDir = Path.Combine(place.MyGames, "SKSE");

        // 1. a crash logger: installed, one of them, loading
        var loggers = new[] { ("Crash Logger", "CrashLogger.dll"), ("Trainwreck", "Trainwreck.dll") }
            .Select(x => (x.Item1, x.Item2, W: data.Winner($"skse/plugins/{x.Item2}"))).Where(x => x.W != null).ToList();
        if (loggers.Count == 0)
            r.Findings.Add(new("crash-logger", "needs", "No crash logger",
                "Neither Crash Logger nor Trainwreck is in this profile, so a crash leaves no log and nobody can tell what crashed.",
                Do: "Install Crash Logger SSE AE VR through Mod Organizer, like your other mods.", Link: CrashLoggerPage));
        else if (loggers.Count > 1)
            r.Findings.Add(new("crash-logger", "look", "Two crash loggers",
                $"Both {string.Join(" and ", loggers.Select(l => $"{l.Item1} (mod {l.W!.Layer})"))} are ticked. Only one of them gets to write a crash log.",
                Do: "Keep one: untick the other mod in Mod Organizer."));
        else r.Findings.Add(new("crash-logger", "ok", $"{loggers[0].Item1} is installed", $"From the mod {loggers[0].W!.Layer}."));
        var skse = GameLogs.ReadSkse(place.MyGames);
        if (skse != null)
            foreach (var (name, dll, _) in loggers)
                if (skse.SkseIssues.FirstOrDefault(i => i.Dll.Equals(dll, StringComparison.OrdinalIgnoreCase)) is { } issue)
                    r.Findings.Add(new("crash-logger-load", "needs", $"{name} did not load",
                        $"SKSE's log of the last start says: {issue.Line}. Until it loads, crashes leave no log.",
                        Do: $"Get the {name} file for your game version from its page.", Link: name == "Crash Logger" ? CrashLoggerPage : null));
        // Crash Logger's own folder setting: logs written somewhere else than the SKSE folder Concord reads
        if (data.Winner("skse/plugins/crashlogger.ini") is { Loose: true } ini && File.Exists(ini.FullPath))
            foreach (var (_, key, value, _) in Map.GameInis.Parse(ini.FullPath))
                if (key.Replace(" ", "").Equals("CrashlogDirectory", StringComparison.OrdinalIgnoreCase) && value.Trim('"', ' ') is { Length: > 0 } dir)
                    r.Findings.Add(new("crash-log-folder", "look", "Crash Logger writes somewhere else",
                        $"Crash Logger's settings (mod {ini.Layer}) send its logs to {dir}, not to the SKSE folder Concord reads.",
                        Do: $"Read them there with concord crashes --dir \"{dir}\", or empty that setting so the logs go to the SKSE folder."));

        // 2. where the logs go
        var missing = GameFolders.Missing(place.MyGames);
        var withLogs = place.Seen.Count(c => c.Newest != null);
        if (withLogs > 1)
            r.Findings.Add(new("logs-folder", "look", "Logs in more than one place",
                $"{withLogs} game folders in My Games have logs. Concord reads {place.MyGames} ({place.Why}).",
                Do: "If that is not the game you play, set the right folder: concord tools set logs <folder>, or Settings in the window."));
        var skseLog = new[] { "skse64.log", "sksevr.log" }.Select(f => Path.Combine(skseDir, f)).FirstOrDefault(File.Exists);
        if (skseLog == null)
            r.Findings.Add(new("skse-log", "needs", "No SKSE log",
                $"There is no SKSE log in {skseDir}. Either the game has not started through SKSE yet, or it writes its logs somewhere else.",
                Do: "Start the game once through SKSE from Mod Organizer. If there still is none, set the right folder: concord tools set logs <folder>."));
        else if ((now - File.GetLastWriteTime(skseLog)).TotalDays is var age && age > staleDays)
            r.Findings.Add(new("skse-log", "look", "SKSE's log is old",
                $"SKSE's log is {age:0} days old. If you played since, the game writes its logs to another folder (another edition, or OneDrive's Documents).",
                Do: "concord logs where shows the folders Concord sees; concord tools set logs <folder> picks one."));
        else r.Findings.Add(new("skse-log", "ok", "SKSE's log is there", $"Last written {File.GetLastWriteTime(skseLog):yyyy-MM-dd HH:mm}."));

        // 3. Papyrus logging: on only while hunting a script problem, read from the files the game really loads
        foreach (var (k, (_, from)) in papyrus)
            if (!from.Equals("Skyrim.ini", StringComparison.OrdinalIgnoreCase)) r.PapyrusFrom[k] = from;
        r.PapyrusLogging = On(papyrus.GetValueOrDefault("bEnableLogging").Value);
        var heavy = PapyrusKeys.Skip(1).Where(k => On(papyrus.GetValueOrDefault(k).Value)).ToList();
        if (r.PapyrusLogging)
            r.Findings.Add(new("papyrus-logging", "look", "Papyrus logging is on",
                "Papyrus logging writes every script error to a file while you play. That costs some speed and is only worth it while you hunt a script problem." +
                (heavy.Count > 0 ? $" {string.Join(", ", heavy)} {(heavy.Count == 1 ? "is" : "are")} on too, which cost more." : ""),
                Fix: "papyrus-off", Do: $"When the hunt is done, set the [Papyrus] lines to 0 in {IniName(r)} with the game closed."));
        else
            r.Findings.Add(new("papyrus-logging", "ok", "Papyrus logging is off",
                "Good for playing. While you hunt a script problem, turn it on for that time.", Fix: "papyrus-on"));
        var papyrusLog = Path.Combine(place.MyGames, "Logs", "Script", "Papyrus.0.log");
        if (r.PapyrusLogging && !File.Exists(papyrusLog) && skseLog != null)
            r.Findings.Add(new("papyrus-log", "look", "No Papyrus log yet",
                $"Papyrus logging is on, but there is no {papyrusLog}. It appears after the next start of the game; if it does not, the game writes it somewhere else."));
        // missing logs Concord's readers would miss, as GameFolders says them (the crash log line: no crash yet is fine)
        foreach (var m in missing.Where(m => m.StartsWith("the folder", StringComparison.Ordinal)))
            r.Findings.Add(new("logs-folder", "needs", "The logs folder is not there", m,
                Do: "Set the right folder: concord tools set logs <folder>, or Settings in the window."));
        return r;
    }

    private static string IniName(LoggingReport r) => r.IniFile ?? "Skyrim.ini";

    /// <summary>The [Papyrus] lines for logging on (a hunt: logging, tracing, line numbers) or off.</summary>
    public static string[] Lines(bool on) =>
        ["[Papyrus]", $"bEnableLogging={(on ? 1 : 0)}", $"bEnableTrace={(on ? 1 : 0)}", $"bLoadDebugInformation={(on ? 1 : 0)}", "bEnableProfiling=0"];

    /// <summary>The guided step for a fix (papyrus-off / papyrus-on): the file the game reads, the exact lines, and a file
    /// that wins over it for a key; or the problem. Concord writes nothing.</summary>
    public static (List<string> Lines, string? Problem) Guide(string fix, LoggingReport r)
    {
        if (fix is not ("papyrus-off" or "papyrus-on")) return ([], $"no fix '{fix}': papyrus-off | papyrus-on");
        var on = fix == "papyrus-on";
        var l = new List<string>
        {
            $"Papyrus logging {(on ? "ON while you hunt a script problem (logging, tracing, line numbers)" : "OFF (logging, tracing, line numbers, profiling)")}",
            $"with the game closed, open {IniName(r)} and set these lines (add the ones that are not there):",
        };
        l.AddRange(Lines(on).Select(x => "    " + x));
        foreach (var (k, from) in r.PapyrusFrom.Where(x => PapyrusKeys.Contains(x.Key, StringComparer.OrdinalIgnoreCase)))
            l.Add($"{k} is also set in {from}, which wins over Skyrim.ini: change it there too");
        l.Add("Mod Organizer's INI Editor (Tools menu) opens the same file for this profile");
        l.Add("Concord does not change your INI files itself; Check again reads them again");
        return (l, null);
    }

    public static string Render(LoggingReport r)
    {
        var sb = new StringBuilder("# Logging check\n\n");
        sb.AppendLine($"Game logs folder: {r.MyGames} ({r.Why}). Papyrus logging: {(r.PapyrusLogging ? "on" : "off")}.").AppendLine();
        foreach (var f in r.Findings)
        {
            sb.AppendLine($"- [{f.Level}] {f.Title}: {f.Say}");
            if (f.Do != null) sb.AppendLine($"  - what to do: {f.Do}{(f.Link != null ? $" ({f.Link})" : "")}");
            if (f.Fix != null) sb.AppendLine($"  - the lines to set: concord logs fix {f.Fix}");
        }
        return sb.ToString();
    }
}
