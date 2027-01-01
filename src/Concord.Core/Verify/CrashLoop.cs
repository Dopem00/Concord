using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>A crash reduced to what makes it the same crash in another session: the exception and the code it crashed in
/// (module, lower case, + offset without leading zeros), and for the game itself the Address Library id too (an offset moves
/// with the game build, the id does not). Key "EXCEPTION_ACCESS_VIOLATION@skyrimse.exe+1B4D9F"; IdKey
/// "EXCEPTION_ACCESS_VIOLATION@skyrimse.exe#13663" or null. An empty Exception (a signature typed without one) matches any.</summary>
public sealed record CrashSignature(string Exception, string Module, string Offset, string? AddressId)
{
    public string Location => $"{Module}+{Offset}";
    public string Key => $"{Exception}@{Module.ToLowerInvariant()}+{Offset}";
    public string? IdKey => AddressId != null ? $"{Exception}@{Module.ToLowerInvariant()}#{AddressId}" : null;

    /// <summary>The same crash: the same place (by offset, or by Address Library id when both have one) and the same
    /// exception (an empty one, or one Crash Logger gave no name, matches any).</summary>
    public bool Matches(CrashSignature o)
    {
        if (Named(Exception) && Named(o.Exception) && !Exception.Equals(o.Exception, StringComparison.OrdinalIgnoreCase)) return false;
        if (!Module.Equals(o.Module, StringComparison.OrdinalIgnoreCase)) return false;
        return Offset == o.Offset || AddressId != null && AddressId == o.AddressId;
    }

    private static bool Named(string exception) => exception.Length > 0 && !exception.Equals(CrashLogs.UnnamedException, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Key;
}

/// <summary>What to do about a crash: Kind install-fix | check-installed-fix | update-or-disable-dll | review-plugins |
/// manual-review. Steps are plain words; Preview says what the fix changes, Undo how to take it back. Nothing here is
/// done by Concord: the user (or the window) does it, then 'concord crash loop track' records it.</summary>
public sealed class CrashFixPlan
{
    public string Kind { get; set; } = "manual-review";
    public string Title { get; set; } = "";
    public string Cause { get; set; } = "";
    /// <summary>The known fix's id (rules\knownfixes.json) when one is made for this crash.</summary>
    public string? CauseId { get; set; }
    public string? Url { get; set; }
    public List<string> Steps { get; set; } = [];
    public string Preview { get; set; } = "";
    public string Undo { get; set; } = "";
    /// <summary>Lean Crash Helper NG's explanation of the crash, when its page sits beside the log.</summary>
    public string? Explained { get; set; }
}

/// <summary>One crash log read for the loop: the file, its signature (null: the log could not be read), the time and the
/// named cause with the plan.</summary>
public sealed class CrashLoopCrash
{
    public string Log { get; set; } = "";
    public string? Signature { get; set; }
    public string? IdKey { get; set; }
    public string Location { get; set; } = "";
    public string Exception { get; set; } = "";
    public string? AddressId { get; set; }
    public string? At { get; set; }
    public string? Sha256 { get; set; }
    public CrashFixPlan Plan { get; set; } = new();
    [JsonIgnore] public CrashSignature? Sig { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<CrashFixStatus>))]
public enum CrashFixStatus { PendingVerification, Resolved, Recurred, Superseded }

/// <summary>A crash log seen after a fix: the file, when, its signature.</summary>
public sealed class CrashHit
{
    public string Log { get; set; } = "";
    public string At { get; set; } = "";
    public string Signature { get; set; } = "";
}

/// <summary>One tracked fix: the crash it is for, what was done and when, and what the logs say since.</summary>
public sealed class TrackedCrashFix
{
    public string Id { get; set; } = "";
    public string Signature { get; set; } = "";
    public string Exception { get; set; } = "";
    public string Module { get; set; } = "";
    public string Offset { get; set; } = "";
    public string? AddressId { get; set; }
    public string Cause { get; set; } = "";
    public string? CauseId { get; set; }
    public string Fix { get; set; } = "";
    /// <summary>Local time, "s" format: crash logs written after it count.</summary>
    public string TrackedAt { get; set; } = "";
    public string? BaselineLog { get; set; }
    public string? BaselineSha256 { get; set; }
    public CrashFixStatus Status { get; set; } = CrashFixStatus.PendingVerification;
    public string? CheckedAt { get; set; }
    /// <summary>Crashes with this signature since the fix, oldest first.</summary>
    public List<CrashHit> Recurrences { get; set; } = [];
    /// <summary>Crash-free game sessions and clean-run check-ins since the fix.</summary>
    public int CleanRuns { get; set; }
    /// <summary>Crashes with another signature since the fix (not this fix's crash; named, never counted against it).</summary>
    public List<CrashHit> OtherCrashes { get; set; } = [];
    public string? SupersededBy { get; set; }
    public string Summary { get; set; } = "";

    [JsonIgnore] public CrashSignature Sig => new(Exception, Module, Offset, AddressId);
    [JsonIgnore] public DateTime Time => DateTime.ParseExact(TrackedAt, "s", CultureInfo.InvariantCulture);
}

/// <summary>The user's word that a game session ran without a crash.</summary>
public sealed class CleanRunCheckIn
{
    public string At { get; set; } = "";
    public string? Note { get; set; }
}

public sealed class CrashLoopStore
{
    public int Version { get; set; } = 1;
    public List<TrackedCrashFix> Fixes { get; set; } = [];
    public List<CleanRunCheckIn> CheckIns { get; set; } = [];
}

/// <summary>A game session (local times): MO2's usvfs log of a game launch, or any other source that knows one ran.</summary>
public sealed record PlayedSession(DateTime Start, DateTime End, string Source);

/// <summary>Crash -> named cause -> fix plan -> tracked fix -> "did it come back" (ROADMAP 4.1). A crash log is reduced to a
/// <see cref="CrashSignature"/>; a known fix made for it (rules\knownfixes.json) names the cause, else the code it crashed in
/// does. A fix the user applied is tracked in a JSON store (decisions\crash-loop.json of the workspace); Verify reads the
/// crash logs written since and the sessions played since: the same signature again is Recurred, enough clean sessions
/// with none is Resolved, nothing played yet is PendingVerification. A crash with another signature is named beside the
/// fix, never counted against it.</summary>
public static class CrashLoop
{
    public const int DefaultCleanRuns = 1;

    /// <summary>A crash log's session may write the usvfs log a little after the crash log: a crash up to this long after
    /// a session's last write still belongs to it.</summary>
    public static readonly TimeSpan SessionSlack = TimeSpan.FromMinutes(10);

    /// <summary>A session written to this recently may still be running: it does not count as clean yet.</summary>
    public static readonly TimeSpan StillRunning = TimeSpan.FromMinutes(2);

    public static string StoreFor(Work.Workspace ws) => Path.Combine(ws.DecisionsDir, "crash-loop.json");

    public static CrashSignature? SignatureOf(CrashLog log)
    {
        if (log.Location.Length == 0 || log.Location.LastIndexOf('+') is var plus && plus <= 0) return null;
        return Make(log.Exception, log.Location[..plus], log.Location[(plus + 1)..], log.AddressId);
    }

    private static CrashSignature Make(string exception, string module, string offset, string? addressId)
    {
        var off = offset.Trim().ToUpperInvariant();
        if (off.StartsWith("0X", StringComparison.Ordinal)) off = off[2..];
        off = off.TrimStart('0');
        return new CrashSignature(exception.Trim().ToUpperInvariant(), module.Trim(), off.Length == 0 ? "0" : off,
            addressId is { Length: > 0 } id ? id.Trim() : null);
    }

    private static readonly Regex Typed = new(
        @"^\s*(?:(?<exc>[A-Za-z_][\w]*)\s*(?:@|\s+at\s+))?(?<mod>[^\s+#@]+\.(?:exe|dll))(?:\+(?<off>(?:0x)?[0-9A-Fa-f]+))?(?:\s*#\s*(?<id>\d+))?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A signature as typed or stored: "EXC at Module+Off" ('concord crashes' groups), "EXC@module+off",
    /// "EXC@module+off#id", "EXC@module#id" or "Module+Off" (any exception). Null when it is none of these.</summary>
    public static CrashSignature? ParseSignature(string text)
    {
        var m = Typed.Match(text);
        if (!m.Success || !m.Groups["off"].Success && !m.Groups["id"].Success) return null;
        // no offset ("EXC@module#id"): "?" never equals a real one, so it matches by the Address Library id only
        return Make(m.Groups["exc"].Value, m.Groups["mod"].Value, m.Groups["off"].Success ? m.Groups["off"].Value : "?",
            m.Groups["id"].Success ? m.Groups["id"].Value : null);
    }

    /// <summary>The newest crash log of a folder (by the time in its name, Crash Logger's and Trainwreck's), or null.</summary>
    public static string? Latest(string folder) => CrashLogs.Files(folder).LastOrDefault();

    /// <summary>One crash log read: its signature, named cause and plan. fixes = the known fixes (KnownFixes.Load());
    /// data, when given, says whether a known fix is installed already and which mod ships a DLL.</summary>
    public static CrashLoopCrash Read(string file, IReadOnlyList<KnownFix> fixes, Vfs.VirtualData? data = null)
    {
        var log = CrashLogs.Parse(file);
        var sig = SignatureOf(log);
        // the plan's "track --crash-log" step names the log by its full path: it runs from any folder
        log.File = Path.GetFullPath(file);
        return new CrashLoopCrash
        {
            Log = Path.GetFullPath(file), Signature = sig?.Key, IdKey = sig?.IdKey, Location = log.Location, Exception = log.Exception,
            AddressId = log.AddressId, At = (log.Time ?? File.GetLastWriteTime(file)).ToString("s", CultureInfo.InvariantCulture),
            Sha256 = Sha256(file), Sig = sig, Plan = Plan(log, sig, fixes, data, () => string.Join("\n", HookMap.ReadShared(file))),
        };
    }

    /// <summary>The named cause and the plan for one crash, most specific first: a known fix made for it (already installed:
    /// check it loads), a mod's own DLL it crashed in, the game's code with plugins near the crash, else a manual review.</summary>
    public static CrashFixPlan Plan(CrashLog log, CrashSignature? sig, IReadOnlyList<KnownFix> fixes, Vfs.VirtualData? data, Func<string> logText)
    {
        if (sig == null)
            return new CrashFixPlan
            {
                Kind = "manual-review", Title = "Read the crash log by hand", Cause = "a crash log Concord could not read", Explained = log.Explained,
                Steps =
                [
                    $"Open {log.File}: it names no exception with a module and offset (a cut-off log, or not Crash Logger's or Trainwreck's).",
                    "If Lean Crash Helper NG wrote a crash-<time>.html beside it, read its \"In short\" line.",
                    "Play once more: a second crash of the same kind gives a log that can be read.",
                ],
                Preview = "Nothing changes in the list.", Undo = "Nothing to undo.",
            };
        var module = sig.Module;
        var location = log.Location;
        if (KnownFixes.ForCrash(fixes, location, logText).FirstOrDefault() is { } f)
        {
            var fr = KnownFixRef.Of(f, data, log.Time);
            if (fr.InstalledIn != null)
                return new CrashFixPlan
                {
                    Kind = "check-installed-fix", Title = $"{f.Name} is installed: check that it loads", Cause = f.Name, CauseId = f.Id,
                    Url = f.Url.Length > 0 ? f.Url : null, Explained = log.Explained,
                    Steps =
                    [
                        $"{f.Name} is in the list already (mod \"{fr.InstalledIn}\"{(fr.InstalledFile != null ? $", {fr.InstalledFile}" : "")}).",
                        "Check that it loads: its line in SKSE's log (skse64.log), and that its version supports this game build.",
                        !fr.OrderKnown ? "Play on and let 'concord crash loop verify' say whether it comes back."
                            : fr.CrashedSince ? "This crash came AFTER it was installed: update it, or report the log to its author."
                            : "This crash is older than the fix: play on and let 'concord crash loop verify' say whether it comes back.",
                    ],
                    Preview = "Nothing changes unless you update the fix mod.", Undo = "An update in MO2 keeps the old archive in the downloads: reinstall it to go back.",
                };
            return new CrashFixPlan
            {
                Kind = "install-fix", Title = $"Install {f.Name}", Cause = f.Name, CauseId = f.Id, Url = f.Url.Length > 0 ? f.Url : null,
                Explained = log.Explained,
                Steps =
                [
                    $"Download {f.Name} by {f.Author}{(f.Url.Length > 0 ? $" from {f.Url}" : " (not on a public page yet)")}.",
                    "Install it in MO2 as a new mod and enable it (an SKSE plugin: no load order to sort).",
                    $"Record it: concord crash loop track --crash-log \"{log.File}\" --fix \"installed {f.Name}\".",
                    "Play as usual; 'concord crash loop verify' then says whether this crash came back.",
                ],
                Preview = $"Adds one mod ({f.Name}); it fixes: {f.Fixes}.",
                Undo = $"Disable or remove the mod {f.Name} in MO2.",
            };
        }
        if (!CrashLogs.IsGame(module) && !CrashLogs.IsSkse(module) &&
            !CrashLogs.SystemModules.Contains(module) && !CrashLogs.Hosts.Contains(module) &&
            !module.StartsWith("usvfs", StringComparison.OrdinalIgnoreCase))
        {
            var owner = data?.Winner($"skse/plugins/{module}") is { } w && w.Layer != Vfs.VirtualData.GameLayer ? w.Layer : null;
            var who = owner != null ? $"the mod \"{owner}\"" : "the mod that ships it";
            return new CrashFixPlan
            {
                Kind = "update-or-disable-dll", Title = $"Update or disable {module}", Cause = $"a fault in {module}" + (owner != null ? $" (mod \"{owner}\")" : ""),
                Explained = log.Explained,
                Steps =
                [
                    $"It crashed inside {module}, {who}: look for a newer version on its page first.",
                    "No update: turn it off in a safe window - 'concord mo2 begin', disable the mod in MO2, then 'concord mo2 end'.",
                    $"Record what you did: concord crash loop track --crash-log \"{log.File}\" --fix \"updated|disabled {owner ?? module}\".",
                    "Play as usual; 'concord crash loop verify' then says whether this crash came back.",
                ],
                Preview = $"Updates or disables one mod ({owner ?? module}); mods that need it may stop working while it is off.",
                Undo = "'concord mo2 rollback' restores the mod list from before 'concord mo2 begin'; an update keeps the old archive in MO2's downloads.",
            };
        }
        var plugins = log.Plugins.Take(3).ToList();
        if (plugins.Count > 0)
            return new CrashFixPlan
            {
                Kind = "review-plugins", Title = $"Check the plugins near the crash: {string.Join(", ", plugins)}",
                Cause = $"a crash in {(CrashLogs.Hosts.Contains(module) ? $"{module} (where other mods' faults surface)" : "the game's code")} at {location}" +
                        (log.AddressId != null ? $" (Address Library id {log.AddressId})" : "") + $", with {string.Join(", ", plugins)} near it",
                Explained = log.Explained,
                Steps =
                [
                    $"The objects near the crash come from {string.Join(", ", plugins)}: leads, not proof.",
                    "Look for an update or a known issue on their pages; 'concord crashes' shows how often this signature came and what else sat near it.",
                    "To test one: 'concord mo2 begin', disable that plugin's mod, play to where it crashed, then 'concord mo2 end'.",
                    $"Record it: concord crash loop track --crash-log \"{log.File}\" --fix \"<what you changed>\".",
                ],
                Preview = "Disables one mod for a test; a save made with it may miss its content while it is off.",
                Undo = "'concord mo2 rollback' restores the mod list from before 'concord mo2 begin'.",
            };
        return new CrashFixPlan
        {
            Kind = "manual-review", Title = "Review the crash by hand",
            Cause = $"a crash at {location}" + (log.AddressId != null ? $" (Address Library id {log.AddressId})" : "") + " with no fix known for it",
            Explained = log.Explained,
            Steps =
            [
                "Run 'concord crashes': it groups this crash with the others like it and names the DLLs on its call stack.",
                "Note what you did just before it crashed (a cell, a menu, a save load) and whether it happens again there.",
                "When it repeats, 'concord bisect' narrows it down by what changed between a good and a bad session.",
            ],
            Preview = "Nothing changes in the list.", Undo = "Nothing to undo.",
        };
    }

    public static CrashLoopStore Load(string storePath) => Json.Read<CrashLoopStore>(storePath) ?? new CrashLoopStore();

    public static void Save(string storePath, CrashLoopStore store)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(storePath))!);
        Json.Write(storePath, store);
    }

    /// <summary>Records a fix the user applied for a signature. An earlier fix for the same signature that is not settled
    /// yet (or came back) is Superseded by this one. baselineLog = the crash log it was made for (its sha256 is kept: a copy
    /// of it later is not a new crash).</summary>
    public static TrackedCrashFix Track(string storePath, CrashSignature sig, string cause, string fix, string? baselineLog, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(fix)) throw new InvalidOperationException("what was done is missing (--fix TEXT)");
        var store = Load(storePath);
        var at = now.ToString("s", CultureInfo.InvariantCulture);
        var id = "cf-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{sig.Key}|{at}|{fix}")))[..8].ToLowerInvariant();
        for (var n = 2; store.Fixes.Any(x => x.Id == id); n++) id = $"{id.Split('.')[0]}.{n}";
        var t = new TrackedCrashFix
        {
            Id = id, Signature = sig.Key, Exception = sig.Exception, Module = sig.Module, Offset = sig.Offset, AddressId = sig.AddressId,
            Cause = string.IsNullOrWhiteSpace(cause) ? $"the crash at {sig.Location}" : cause.Trim(), Fix = fix.Trim(), TrackedAt = at,
            BaselineLog = baselineLog != null ? Path.GetFullPath(baselineLog) : null,
            BaselineSha256 = baselineLog != null && File.Exists(baselineLog) ? Sha256(baselineLog) : null,
        };
        foreach (var old in store.Fixes.Where(x => x.Status != CrashFixStatus.Superseded && x.Status != CrashFixStatus.Resolved && x.Sig.Matches(sig)))
        {
            old.Status = CrashFixStatus.Superseded;
            old.SupersededBy = id;
            old.Summary = Say(old, DefaultCleanRuns);
        }
        t.Summary = Say(t, DefaultCleanRuns);
        store.Fixes.Add(t);
        Save(storePath, store);
        return t;
    }

    /// <summary>The user's word that a session ran clean (no crash): it counts as one clean run for every fix tracked
    /// before it.</summary>
    public static CleanRunCheckIn CheckIn(string storePath, DateTime now, string? note)
    {
        var store = Load(storePath);
        var c = new CleanRunCheckIn { At = now.ToString("s", CultureInfo.InvariantCulture), Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim() };
        store.CheckIns.Add(c);
        Save(storePath, store);
        return c;
    }

    /// <summary>Did each tracked fix's crash come back? Reads every crash log of crashLogsDir written after the fix (not its
    /// baseline log, nor a copy of it): one with the same signature makes it Recurred; otherwise cleanRunsNeeded clean runs
    /// (a session after the fix with no crash log in it, or a check-in) make it Resolved; fewer leave it PendingVerification.
    /// Crashes with another signature are listed beside it. Superseded fixes stay so. The store is written back.</summary>
    public static List<TrackedCrashFix> VerifyOutcome(string storePath, string crashLogsDir, IReadOnlyList<PlayedSession> sessionsObservedAfterFix,
        int cleanRunsNeeded = DefaultCleanRuns, DateTime? now = null)
    {
        if (cleanRunsNeeded < 1) throw new InvalidOperationException("--sessions must be 1 or more");
        var at = now ?? DateTime.Now;
        var store = Load(storePath);
        var canRead = Directory.Exists(crashLogsDir);
        var crashes = canRead ? CrashLogs.Files(crashLogsDir).Select(f =>
        {
            var log = CrashLogs.Parse(f);
            return (File: Path.GetFullPath(f), Time: log.Time ?? File.GetLastWriteTime(f), Sig: SignatureOf(log));
        }).ToList() : [];
        var hashes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? Hash(string f) => hashes.TryGetValue(f, out var h) ? h : hashes[f] = Sha256(f);
        foreach (var t in store.Fixes)
        {
            t.CheckedAt = at.ToString("s", CultureInfo.InvariantCulture);
            if (t.Status == CrashFixStatus.Superseded) continue;
            var since = t.Time;
            var sig = t.Sig;
            var after = crashes.Where(c => c.Time > since &&
                                           !(t.BaselineLog != null && c.File.Equals(t.BaselineLog, StringComparison.OrdinalIgnoreCase)) &&
                                           !(t.BaselineSha256 != null && Hash(c.File) == t.BaselineSha256)).ToList();
            CrashHit Hit((string File, DateTime Time, CrashSignature? Sig) c) =>
                new() { Log = c.File, At = c.Time.ToString("s", CultureInfo.InvariantCulture), Signature = c.Sig?.Key ?? "unreadable" };
            t.Recurrences = after.Where(c => c.Sig != null && sig.Matches(c.Sig)).Select(Hit).ToList();
            t.OtherCrashes = after.Where(c => c.Sig == null || !sig.Matches(c.Sig)).Select(Hit).ToList();
            // without the folder a session is not known to be clean; the player's own check-ins still count
            var cleanSessions = !canRead ? 0 : sessionsObservedAfterFix.Count(s => s.Start >= since && s.End <= at - StillRunning &&
                                                                    !crashes.Any(c => c.Time >= s.Start && c.Time <= s.End + SessionSlack));
            t.CleanRuns = cleanSessions + store.CheckIns.Count(c => DateTime.TryParseExact(c.At, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ct) && ct >= since);
            t.Status = t.Recurrences.Count > 0 ? CrashFixStatus.Recurred
                : t.CleanRuns >= cleanRunsNeeded ? CrashFixStatus.Resolved
                : CrashFixStatus.PendingVerification;
            t.Summary = Say(t, cleanRunsNeeded);
        }
        Save(storePath, store);
        return store.Fixes;
    }

    /// <summary>"Fix for &lt;cause&gt; — did it come back? No (2 clean runs since fix)" and the like.</summary>
    public static string Say(TrackedCrashFix t, int cleanRunsNeeded)
    {
        var head = $"Fix for {t.Cause} — did it come back? ";
        var others = t.OtherCrashes.Count > 0
            ? $"; a different crash came since ({string.Join(", ", t.OtherCrashes.GroupBy(o => o.Signature).Select(g => $"{g.Key} {g.Count()}x"))}): not this fix's crash, track it on its own"
            : "";
        return t.Status switch
        {
            CrashFixStatus.Recurred =>
                head + $"Yes — recurred {t.Recurrences.Count}x, last at {t.Recurrences[^1].At.Replace('T', ' ')} ({Path.GetFileName(t.Recurrences[^1].Log)})" + others,
            CrashFixStatus.Resolved => head + $"No ({t.CleanRuns} clean run{(t.CleanRuns == 1 ? "" : "s")} since fix)" + others,
            CrashFixStatus.Superseded => $"Fix for {t.Cause} — replaced by a later fix for the same crash ({t.SupersededBy})",
            _ => head + $"Not known yet ({t.CleanRuns} of {cleanRunsNeeded} clean run{(cleanRunsNeeded == 1 ? "" : "s")} since fix; play a session, " +
                 "or 'concord crash loop checkin' after one that did not crash)" + others,
        };
    }

    /// <summary>The plain-word lines for a list of tracked fixes: one per fix, newest first.</summary>
    public static string Render(IEnumerable<TrackedCrashFix> fixes)
    {
        var sb = new StringBuilder();
        foreach (var t in fixes.OrderByDescending(x => x.TrackedAt, StringComparer.Ordinal))
        {
            sb.AppendLine($"[{t.Status}] {t.Id}: {t.Summary}");
            sb.AppendLine($"    crash {t.Signature}{(t.AddressId != null ? $" (Address Library id {t.AddressId})" : "")}; fix: {t.Fix}; tracked {t.TrackedAt.Replace('T', ' ')}");
        }
        return sb.ToString();
    }

    private static string? Sha256(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
