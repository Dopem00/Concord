using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Core.Mo2;

/// <summary>One MO2 folder the list shows. Kind: global (%LOCALAPPDATA%\ModOrganizer\&lt;game&gt;) or portable (its own
/// folder). FoundBy: global (MO2's own list of instances), nxmhandler (MO2's Nexus link setting), wabbajack (Wabbajack's
/// list of installs), picked (a folder the caller passed: the window's "you picked it before"), around (Concord's own folder lies in it). Title: the Wabbajack list's
/// name. Check: the folder check (M21) of this folder.</summary>
public sealed record FoundInstance(string Path, string Kind, List<string> FoundBy, string? Title, string? Game, List<string> Profiles,
    string? SelectedProfile, FolderVerdict Check);

/// <summary>What the hint files named but no row shows. WabbajackGone: records whose install folder holds no
/// ModOrganizer.ini (a list that failed or was deleted); VortexSeen: nxmhandler.ini names Vortex; Unreadable: hint files
/// that could not be read (a row-less note, never an error).</summary>
public sealed class HintsSkipped
{
    public int WabbajackGone { get; set; }
    public List<string> WabbajackGonePaths { get; set; } = [];
    public bool VortexSeen { get; set; }
    public List<string> Unreadable { get; set; } = [];
}

public sealed class InstanceList
{
    public List<FoundInstance> Instances { get; set; } = [];
    public HintsSkipped Skipped { get; set; } = new();
    /// <summary>Every file and folder the search read (no drive search: only these).</summary>
    public List<string> LookedIn { get; set; } = [];
}

/// <summary>M1 + M20: the MO2 instances of this Windows user without a drive search. FindLocal's global instances, then
/// two hint files, read only: MO2's %LOCALAPPDATA%\ModOrganizer\nxmhandler.ini (each registered ModOrganizer.exe with a
/// ModOrganizer.ini beside it = a portable instance; Vortex.exe only noted) and Wabbajack's
/// %LOCALAPPDATA%\Wabbajack\saved_settings\install-settings-*.json (InstallLocation, Metadata.Title; only when the folder
/// holds ModOrganizer.ini). Merged by full path (case, slashes, trailing slash), the first spelling kept.</summary>
public static class InstanceHints
{
    public static InstanceList Find(string? localAppData = null, IEnumerable<string>? picked = null, string? appData = null, string? program = null)
    {
        localAppData ??= Util.UserFolders.LocalAppData();
        var list = new InstanceList();
        var rows = new List<(string Path, string Kind, List<string> FoundBy, string? Title)>();
        void Add(string path, string kind, string by, string? title = null)
        {
            var i = rows.FindIndex(r => FolderCheck.Same(r.Path, path));
            if (i < 0) { rows.Add((path, kind, [by], title)); return; }
            var r = rows[i];
            if (!r.FoundBy.Contains(by)) r.FoundBy.Add(by);
            rows[i] = r with { Title = r.Title ?? title };
        }

        var mo2Root = System.IO.Path.Combine(localAppData, "ModOrganizer");
        list.LookedIn.Add(mo2Root);
        foreach (var (path, _) in Instance.FindLocal(mo2Root)) Add(path, "global", "global");

        var nxm = System.IO.Path.Combine(mo2Root, "nxmhandler.ini");
        list.LookedIn.Add(nxm);
        foreach (var exe in NxmHandlers(nxm, list.Skipped))
        {
            var name = System.IO.Path.GetFileName(exe);
            if (name.Equals("Vortex.exe", StringComparison.OrdinalIgnoreCase)) list.Skipped.VortexSeen = true;
            else if (name.Equals("ModOrganizer.exe", StringComparison.OrdinalIgnoreCase) && System.IO.Path.GetDirectoryName(exe) is { } dir &&
                     File.Exists(System.IO.Path.Combine(dir, "ModOrganizer.ini")))
                Add(dir, "portable", "nxmhandler");
            // a ModOrganizer.exe without ModOrganizer.ini uses the global instances, listed already
        }

        var wj = System.IO.Path.Combine(localAppData, "Wabbajack", "saved_settings");
        list.LookedIn.Add(wj);
        foreach (var (install, title) in WabbajackInstalls(wj, list.Skipped))
            if (File.Exists(System.IO.Path.Combine(install, "ModOrganizer.ini"))) Add(install, "portable", "wabbajack", title);
            else
            {
                list.Skipped.WabbajackGone++;
                list.Skipped.WabbajackGonePaths.Add(install);
            }

        // Concord unpacked inside a portable Mod Organizer: that one is the likeliest of all. No folder is searched, only the ones above
        if (program != null)
            for (var up = System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(program)); up != null; up = System.IO.Path.GetDirectoryName(up))
                if (File.Exists(System.IO.Path.Combine(up, "ModOrganizer.ini"))) { Add(up, "portable", "around"); break; }

        foreach (var p in picked ?? [])
            if (!string.IsNullOrWhiteSpace(p)) Add(p.Trim().Trim('"'), "portable", "picked");

        var known = rows.Select(r => r.Path).ToList();
        foreach (var (path, kind, by, title) in rows)
        {
            var check = FolderCheck.Check(path, known, appData);
            string? selected = null;
            try { if (check.Verdict is "ok" or "no-profiles" or "other-game") selected = new Instance(path).SelectedProfile; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            // a picked folder inside an instance's mods folder is the instance around it
            list.Instances.Add(new FoundInstance(path, kind, by, title, check.Game, check.Profiles, selected, check));
        }
        return list;
    }

    /// <summary>The executables nxmhandler.ini registers (Qt's [handlers] size=N, N\executable=...); none when the file is
    /// missing or unreadable.</summary>
    public static List<string> NxmHandlers(string file, HintsSkipped? skipped = null)
    {
        var exes = new List<string>();
        if (!File.Exists(file)) return exes;
        try
        {
            var ini = IniFile.Load(file);
            var size = int.TryParse(ini.Get("handlers", "size"), out var n) ? n : 0;
            for (var i = 1; i <= Math.Min(size, 64); i++)
                if (ini.Get("handlers", $"{i}\\executable") is { Length: > 0 } exe) exes.Add(exe.Trim().Trim('"'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped?.Unreadable.Add(file); }
        return exes;
    }

    /// <summary>Wabbajack 3.x / 4.x install records: (InstallLocation, Metadata.Title) per install-settings-*.json; a file
    /// that is not JSON of that shape is skipped (named in Unreadable).</summary>
    public static List<(string Install, string? Title)> WabbajackInstalls(string savedSettings, HintsSkipped? skipped = null)
    {
        var found = new List<(string, string?)>();
        if (!Directory.Exists(savedSettings)) return found;
        string[] files;
        try { files = Directory.GetFiles(savedSettings, "install-settings-*.json").Order(StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped?.Unreadable.Add(savedSettings); return found; }
        foreach (var f in files)
            try
            {
                var o = JsonNode.Parse(File.ReadAllText(f)) as JsonObject;
                var install = Text(o?["InstallLocation"]);
                if (install is not { Length: > 0 }) { skipped?.Unreadable.Add(f); continue; }
                found.Add((install.Replace('/', '\\'), Text(o?["Metadata"]?["Title"])));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                skipped?.Unreadable.Add(f);
            }
        return found;
    }

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
