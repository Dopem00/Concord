namespace Concord.Core.Util;

/// <summary>Where the game writes its logs: its folder in My Games (SKSE\ for skse64.log, crash logs and the SKSE plugins'
/// logs, Logs\Script\ for Papyrus). Every log reader (crashes, logs, diagnose, session, skyrimnet, live, dlls, the hook map)
/// asks here, in this order: a run's own --my-games / --dir / --skse-logs (the caller passes it); the folder the user set
/// (concord tools set logs DIR, kept in tools.json); the My Games folder of the edition whose skse64.log or Papyrus.0.log is
/// newest, in every Documents folder Windows knows (OneDrive moves it); else Documents\My Games\Skyrim Special Edition.
/// A Nexus user's report (21 Dec): Concord had trouble finding the logs, with no way to say where they are.</summary>
public static class GameFolders
{
    public const string SeEdition = "Skyrim Special Edition", VrEdition = "Skyrim VR";

    /// <summary>The My Games folder names of the editions that write there.</summary>
    public static readonly string[] Editions =
        [SeEdition, "Skyrim Special Edition GOG", "Skyrim Special Edition EPIC", "Skyrim Special Edition MS", VrEdition];

    /// <summary>The name of the setting in tools.json (concord tools set logs DIR).</summary>
    public const string SettingName = "logs";

    /// <summary>One edition's folder that exists, with its newest log (null: none of the logs is there).</summary>
    public sealed record Candidate(string Folder, string Edition, DateTime? Newest, string? NewestFile);

    /// <summary>The folder the readers use. Source: flag (this run's option), setting, detected or default.</summary>
    public sealed record Place(string MyGames, string Source, string Why, List<string> Notes, List<Candidate> Seen);

    /// <summary>The logs that tell an edition's folder is the one the game writes to.</summary>
    private static readonly string[] LogFiles = [@"SKSE\skse64.log", @"SKSE\sksevr.log", @"Logs\Script\Papyrus.0.log"];

    /// <summary>The Documents folders to look in: CONCORD_DOCUMENTS alone when it is set (tests, a shell); else the one
    /// Windows reports (a OneDrive redirect is what it reports), then %USERPROFILE%\Documents and OneDrive's own
    /// Documents folders, each once.</summary>
    public static List<string> DocumentsRoots()
    {
        if (Environment.GetEnvironmentVariable("CONCORD_DOCUMENTS") is { Length: > 0 } pinned) return [pinned];
        var list = new List<string>();
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            var full = Path.GetFullPath(dir).TrimEnd('\\', '/');
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
        }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        if (Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } home)
        {
            Add(Path.Combine(home, "Documents"));
            Add(Path.Combine(home, "OneDrive", "Documents"));
        }
        foreach (var v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } od) Add(Path.Combine(od, "Documents"));
        // the first one stays even when it is not there: it is the default
        return list.Where((d, i) => i == 0 || Directory.Exists(d)).ToList();
    }

    /// <summary>Every edition's My Games folder that exists, in every Documents folder, with its newest log.</summary>
    public static List<Candidate> Candidates()
    {
        var seen = new List<Candidate>();
        foreach (var root in DocumentsRoots())
            foreach (var edition in Editions)
            {
                var dir = Path.Combine(root, "My Games", edition);
                if (!Directory.Exists(dir)) continue;
                DateTime? newest = null;
                string? file = null;
                foreach (var rel in LogFiles)
                {
                    var f = Path.Combine(dir, rel);
                    if (!File.Exists(f)) continue;
                    var t = File.GetLastWriteTime(f);
                    if (newest == null || t > newest) (newest, file) = (t, rel);
                }
                seen.Add(new Candidate(dir, edition, newest, file));
            }
        return seen;
    }

    /// <summary>The folder the user set, or null.</summary>
    public static string? Setting() => Setup.ToolFinder.Remembered(SettingName);

    /// <summary>A folder as the user may give it: the edition's My Games folder, or its SKSE, Logs or Logs\Script folder
    /// (the folder a log is in), or a log file in one of them (a dropped skse64.log). Gives the My Games folder.</summary>
    public static string Normalize(string dir)
    {
        var d = Path.GetFullPath(dir.Trim().Trim('"')).TrimEnd('\\', '/');
        if (File.Exists(d) && Path.GetDirectoryName(d) is { } holder) d = holder;
        var leaf = Path.GetFileName(d);
        var parent = Path.GetDirectoryName(d);
        if (parent == null) return d;
        if (leaf.Equals("SKSE", StringComparison.OrdinalIgnoreCase) || leaf.Equals("Logs", StringComparison.OrdinalIgnoreCase)) return parent;
        if (leaf.Equals("Script", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(parent).Equals("Logs", StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(parent) ?? parent;
        return d;
    }

    /// <summary>Remembers the folder (concord tools set logs DIR, the window's Settings). Returns the My Games folder
    /// kept; throws when the folder is not there.</summary>
    public static string Set(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) throw new ArgumentException("name the folder the game writes its logs to (its My Games folder, or the SKSE folder in it)");
        var d = Normalize(dir);
        if (!Directory.Exists(d)) throw new ArgumentException($"no folder {d}");
        Setup.ToolFinder.RememberValue(SettingName, d);
        return d;
    }

    /// <summary>Forgets the folder set; Concord looks for it itself again. False when none was set.</summary>
    public static bool Reset() => Setup.ToolFinder.ForgetValue(SettingName);

    /// <summary>The folder the log readers use and why. flag: this run's own folder option (--my-games), which wins.
    /// inst: when given, prefers the My Games folder matching that MO2 instance's edition (Skyrim VR vs SE/AE).</summary>
    public static Place Resolve(string? flag = null, Mo2.Instance? inst = null)
    {
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(flag))
            return new Place(Normalize(flag), "flag", "the folder this run was given (--my-games, --dir or --skse-logs)", notes, []);
        if (Setting() is { } set)
        {
            if (Directory.Exists(set)) return new Place(set, "setting", "the folder you set (concord tools set logs, or the window's Settings)", notes, []);
            notes.Add($"the folder set for the game's logs is gone ({set}), so Concord looked for it itself (concord tools set logs <folder> to fix it)");
        }
        var seen = Candidates();
        var vr = inst?.IsVr;
        var scoped = vr == null ? seen
            : seen.Where(c => vr.Value ? c.Edition.Equals(VrEdition, StringComparison.OrdinalIgnoreCase)
                                       : !c.Edition.Equals(VrEdition, StringComparison.OrdinalIgnoreCase)).ToList();
        var withLogs = scoped.Where(c => c.Newest != null).ToList();
        if (withLogs.MaxBy(c => c.Newest) is { } best)
        {
            var why = withLogs.Count > 1
                ? $"the newest game logs of {withLogs.Count} editions' folders ({best.Edition}: {best.NewestFile}, {best.Newest:yyyy-MM-dd HH:mm})"
                : vr != null && seen.Any(c => c.Newest != null && c.Folder != best.Folder)
                    ? $"matches this workspace's edition ({best.Edition}: {best.NewestFile}, {best.Newest:yyyy-MM-dd HH:mm})"
                    : $"the game's logs are here ({best.Edition}: {best.NewestFile}, {best.Newest:yyyy-MM-dd HH:mm})";
            return new Place(best.Folder, "detected", why, notes, seen);
        }
        if (vr == true && scoped.FirstOrDefault() is { } vrFolder)
            return new Place(vrFolder.Folder, "default", "Skyrim VR has no game log yet (sksevr.log or Papyrus.0.log), so Skyrim VR's folder", notes, seen);
        var defaultEdition = vr == true ? VrEdition : SeEdition;
        var fallback = Path.Combine(DocumentsRoots().FirstOrDefault() ?? UserFolders.Documents(), "My Games", defaultEdition);
        return new Place(fallback, "default", scoped.Count > 0
            ? $"no {(vr == true ? "Skyrim VR" : "edition's")} folder has a game log yet ({(vr == true ? "sksevr.log" : "skse64.log")} or Papyrus.0.log), so {(vr == true ? "Skyrim VR's" : "the Special Edition's")} usual folder"
            : $"no {(vr == true ? "Skyrim VR" : "edition's")} folder in My Games, so {(vr == true ? "Skyrim VR's" : "the Special Edition's")} usual folder", notes, seen);
    }

    /// <summary>The My Games folder of the game's logs (Resolve without a flag).</summary>
    public static string MyGames(Mo2.Instance? inst = null) => Resolve(null, inst).MyGames;

    /// <summary>The game INIs a profile without its own INIs reads (VR has SkyrimVR.ini for Skyrim.ini).</summary>
    private static readonly string[] IniNames = ["Skyrim.ini", "SkyrimPrefs.ini", "SkyrimVR.ini"];

    /// <summary>The My Games folder of the global game INIs (Skyrim.ini, SkyrimPrefs.ini): the logs' folder (Resolve: the
    /// folder set, else the edition matching the workspace or whose logs are newest) when the INIs are there; else the edition's folder, in any
    /// Documents folder, whose INIs were written last (GOG, Epic, MS Store, VR); else the edition's usual folder.
    /// Review 22 Dec, C9: deliver read only Documents\My Games\Skyrim Special Edition.</summary>
    public static string IniFolder(Mo2.Instance? inst = null)
    {
        var place = Resolve(null, inst);
        if (place.Source != "default" && NewestIni(place.MyGames) != null) return place.MyGames;
        var vr = inst?.IsVr;
        var pool = vr == null ? Candidates()
            : Candidates().Where(c => vr.Value ? c.Edition.Equals(VrEdition, StringComparison.OrdinalIgnoreCase)
                                               : !c.Edition.Equals(VrEdition, StringComparison.OrdinalIgnoreCase)).ToList();
        if (pool.Select(c => (c.Folder, Newest: NewestIni(c.Folder))).Where(c => c.Newest != null).OrderByDescending(c => c.Newest)
                .Select(c => c.Folder).FirstOrDefault() is { } best) return best;
        return Path.Combine(DocumentsRoots().FirstOrDefault() ?? UserFolders.Documents(), "My Games", vr == true ? VrEdition : SeEdition);
    }

    private static DateTime? NewestIni(string dir) =>
        IniNames.Select(n => Path.Combine(dir, n)).Where(File.Exists).Select(f => (DateTime?)File.GetLastWriteTimeUtc(f)).Max();

    /// <summary>What a reader would miss in a My Games folder, in a user's words.</summary>
    public static List<string> Missing(string myGames)
    {
        var missing = new List<string>();
        var skse = Path.Combine(myGames, "SKSE");
        if (!Directory.Exists(myGames)) return [$"the folder {myGames} is not there"];
        var vr = Path.GetFileName(myGames.TrimEnd('\\', '/')).Equals(VrEdition, StringComparison.OrdinalIgnoreCase);
        if (!File.Exists(Path.Combine(skse, "skse64.log")) && !File.Exists(Path.Combine(skse, "sksevr.log")))
            missing.Add($"no SKSE log (SKSE\\{(vr ? "sksevr.log" : "skse64.log")}): the game has not started through SKSE from here, or it writes to another folder");
        if (!File.Exists(Path.Combine(myGames, "Logs", "Script", "Papyrus.0.log")))
            missing.Add($"no Papyrus log (Logs\\Script\\Papyrus.0.log): Papyrus logging is off unless {(vr ? "SkyrimVR.ini" : "Skyrim.ini")} sets bEnableLogging=1 under [Papyrus]");
        if (!Directory.Exists(skse) || Verify.CrashLogs.Files(skse).Count == 0)
            missing.Add("no crash log (SKSE\\crash-*.log or SKSE\\Crashlogs): no crash since Crash Logger or Trainwreck was installed, or neither is");
        return missing;
    }
}
