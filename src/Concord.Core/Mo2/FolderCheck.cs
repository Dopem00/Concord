namespace Concord.Core.Mo2;

/// <summary>The folder check's answer for one path (M21). Verdict: ok | inside-mo2 | other-game | no-profiles | global-exe |
/// vortex | game-folder | wabbajack-app | not-a-folder | not-found | unreadable | not-mo2. Use: the MO2 folder to use
/// (a dropped ModOrganizer.exe / .ini: its folder; inside-mo2: the instance around it); UseVerdict: that folder's own
/// verdict (inside-mo2 is accepted only when it is ok); Selected: the profile MO2 has selected there; Title: a Wabbajack
/// list's name (instances --check fills it from Wabbajack's record of installs); UsedBy: known instances whose gamePath is this folder (game-folder).
/// Message: the plain sentence (DESIGN 4.1), so the console and `init` say what the window says.</summary>
public sealed record FolderVerdict(string Path, string Verdict, string? Use, string? Game, List<string> Profiles, List<string> UsedBy,
    string Message, string? DroppedFile = null, string? UseVerdict = null, string? Selected = null, string? Title = null);

/// <summary>M21: is this the folder of an MO2 Concord can read, and if not, what is it? One place for the rules (DESIGN 4.1
/// table, first match wins), used by `instances --check`, the Also-found rows and `init --instance`. Reads only: the
/// path, its folder entries, ModOrganizer.ini and the profiles folder; up to three folders up for inside-mo2.</summary>
public static class FolderCheck
{
    /// <summary>MO2's [General] gameName values Concord reads (MO2's own strings).</summary>
    public static readonly string[] Games = ["Skyrim Special Edition", "Skyrim VR"];

    /// <summary>The marker files of a Vortex staging or deployment folder.</summary>
    public static readonly string[] VortexMarkers = ["__vortex_staging_folder", "vortex.deployment.json"];

    /// <summary>The game's own folder: any of these in it.</summary>
    public static readonly string[] GameMarkers = ["SkyrimSE.exe", "SkyrimVR.exe", @"Data\Skyrim.esm"];

    /// <summary>How many folders up inside-mo2 looks for ModOrganizer.ini.</summary>
    public const int Up = 3;

    /// <summary>path: what was picked or dropped. known: the instances found already (their real mods / profiles /
    /// overwrite / downloads folders can sit anywhere; their gamePath names the game-folder's users). appData: %APPDATA%
    /// (Vortex's own folder is under it).</summary>
    public static FolderVerdict Check(string path, IEnumerable<string>? known = null, string? appData = null)
    {
        var knownList = (known ?? []).ToList();
        appData ??= Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } ad ? ad : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string full;
        try { full = System.IO.Path.GetFullPath(path.Trim().Trim('"')); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return V(path, "not-found");
        }
        if (File.Exists(full))
        {
            var name = System.IO.Path.GetFileName(full);
            if (name.Equals("ModOrganizer.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("ModOrganizer.ini", StringComparison.OrdinalIgnoreCase))
            {
                var dir = System.IO.Path.GetDirectoryName(full)!;
                var r = Check(dir, knownList, appData);
                return r with { Path = full, DroppedFile = name, Use = r.Use ?? dir };
            }
            return V(full, "not-a-folder");
        }
        if (!Directory.Exists(full)) return V(full, "not-found");
        try { _ = Directory.EnumerateFileSystemEntries(full).Take(1).ToList(); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return V(full, "unreadable"); }

        bool Has(string rel) => File.Exists(System.IO.Path.Combine(full, rel));
        if (Has("ModOrganizer.ini"))
        {
            var (game, profiles) = Read(full);
            if (game != null && !Games.Contains(game, StringComparer.OrdinalIgnoreCase))
                return V(full, "other-game", game: game, profiles: profiles);
            if (profiles == null || profiles.Count == 0) return V(full, "no-profiles", game: game, profiles: profiles);
            return V(full, "ok", game: game, profiles: profiles);
        }
        if (InsideMo2(full, knownList) is { } around)
        {
            var use = Check(around, knownList, appData);
            return V(full, "inside-mo2", use: around, game: use.Game, profiles: use.Profiles, useVerdict: use.Verdict);
        }
        if (Has("ModOrganizer.exe")) return V(full, "global-exe");
        var vortexHome = System.IO.Path.Combine(appData, "Vortex");
        if (Has("Vortex.exe") || Under(full, vortexHome) || VortexMarkers.Any(Has)) return V(full, "vortex");
        if (GameMarkers.Any(Has))
        {
            var users = knownList.Where(k =>
            {
                try { return Same(new Instance(k).GamePath, full); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
            }).ToList();
            return V(full, "game-folder", usedBy: users);
        }
        if (Has("Wabbajack.exe")) return V(full, "wabbajack-app");
        return V(full, "not-mo2");
    }

    /// <summary>gameName and the profile names of an instance folder (null profiles: no profiles folder).</summary>
    public static (string? Game, List<string>? Profiles) Read(string instanceDir)
    {
        string? game = null;
        try { game = IniFile.Load(System.IO.Path.Combine(instanceDir, "ModOrganizer.ini")).Get("General", "gameName"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (string.IsNullOrWhiteSpace(game)) game = null;
        try
        {
            var inst = new Instance(instanceDir);
            return (game, Directory.Exists(inst.ProfilesDir) ? inst.ProfileNames().ToList() : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return (game, null); }
    }

    /// <summary>The instance whose mods / profiles / overwrite / downloads folder holds path: an MO2 folder up to Up folders
    /// up (its real folder settings, which may point elsewhere), then the known instances' real folders.</summary>
    private static string? InsideMo2(string path, List<string> known)
    {
        var candidates = new List<string>();
        var dir = System.IO.Path.GetDirectoryName(path);
        for (var i = 0; i < Up && dir != null; i++, dir = System.IO.Path.GetDirectoryName(dir))
            if (File.Exists(System.IO.Path.Combine(dir, "ModOrganizer.ini"))) candidates.Add(dir);
        candidates.AddRange(known);
        foreach (var c in candidates)
            try
            {
                var inst = new Instance(c);
                if (new[] { inst.ModsDir, inst.ProfilesDir, inst.OverwriteDir, inst.DownloadsDir }.Any(d => Same(d, path) || Under(path, d)))
                    return inst.Path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    /// <summary>A path for comparing: full, without a trailing slash (a drive root keeps its own).</summary>
    public static string Norm(string p)
    {
        var f = System.IO.Path.GetFullPath(p.Trim().Trim('"'));
        var root = System.IO.Path.GetPathRoot(f);
        return f.Length > (root?.Length ?? 0) ? f.TrimEnd('\\', '/') : f;
    }

    public static bool Same(string a, string b)
    {
        try { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static bool Under(string path, string dir)
    {
        try { return Norm(path).StartsWith(Norm(dir) + "\\", StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static FolderVerdict V(string path, string verdict, string? use = null, string? game = null, List<string>? profiles = null,
        List<string>? usedBy = null, string? useVerdict = null) =>
        new(path, verdict, use, game, profiles ?? [], usedBy ?? [], Message(verdict, path, use, game, profiles, usedBy, useVerdict), null, useVerdict,
            Selected(use ?? path));

    private static string? Selected(string dir)
    {
        try { return File.Exists(System.IO.Path.Combine(dir, "ModOrganizer.ini")) ? new Instance(dir).SelectedProfile : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>The plain sentence for a verdict (DESIGN 4.1 "The window says").</summary>
    public static string Message(string verdict, string path, string? use = null, string? game = null, List<string>? profiles = null,
        List<string>? usedBy = null, string? useVerdict = null) => verdict switch
    {
        "ok" => $"Mod Organizer found: {path}, {profiles?.Count ?? 0} profile{(profiles?.Count == 1 ? "" : "s")}.",
        "other-game" => $"This Mod Organizer is set up for {game}. Concord reads {string.Join(" / ", Games)} lists.",
        "no-profiles" => "This Mod Organizer has no profiles yet. Start it once (for a Wabbajack list: ModOrganizer.exe in the list's folder), then pick this folder again.",
        "inside-mo2" => $"This folder is inside a Mod Organizer. Concord uses the folder that holds it: {use}" +
                        (useVerdict is { } uv && uv != "ok" ? $" - but that folder cannot be used: {Message(uv, use!, game: game, profiles: profiles)}" : ""),
        "global-exe" => "This Mod Organizer keeps its lists in its own instance folders. Those are in the list of instances Concord found. If that list is empty, start MO2 once and create an instance.",
        "vortex" => "This is a Vortex folder. Concord reads Mod Organizer 2 lists for now.",
        "game-folder" => "This is Skyrim's own folder. Pick the folder that has ModOrganizer.exe in it." +
                         (usedBy is { Count: > 0 } ? $" The MO2 in {usedBy[0]} plays this game folder." : ""),
        "wabbajack-app" => "This is Wabbajack itself, not a list. Pick the folder you installed the list into (Wabbajack's Installation Location).",
        "not-a-folder" => "Drop the folder, or ModOrganizer.exe from it.",
        "not-found" => "This folder is not there any more.",
        "unreadable" => "Windows did not let Concord open this folder.",
        _ => "No Mod Organizer in this folder. Pick the folder that has ModOrganizer.exe in it. For a Wabbajack list, that is the folder you installed the list into.",
    };
}
