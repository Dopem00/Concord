using System.Diagnostics;
using Concord.Core.Mo2;

namespace Concord.Core.Setup;

/// <summary>The tools on the window's Your tools page that no other setup check covered (toolscheck020: the owner saw
/// "not checked" on git, WHAM and RIC, and Check again could never change it): git, 7-Zip and WHAM through their own
/// places, the MO2 plugins (MO2 Agent Control, Concord Capture, Remember Installation Choices) by their files in Mod
/// Organizer's own plugins folder, SkyLink AI through the profile's mods. Reads only: no program is started, nothing is
/// written. Each ends ok, warn (there, with a note), off (switched off) or info (not there), as the other optional
/// tools' checks do.</summary>
public static class ToolChecks
{
    /// <summary>An MO2 plugin: its folder names inside MO2's plugins folder (the name its download uses, and names it is
    /// known to be kept under), and the name it gives MO2 (a plugin folder or .py file declaring it in quotes counts
    /// too, so a renamed folder is still found).</summary>
    public sealed record Mo2Plugin(string Id, string Name, string[] Folders, string Page);

    public static readonly Mo2Plugin[] Plugins =
    [
        new("mo2_agent_control", "MO2 Agent Control", ["mo2_agent_control", "MO2AgentControl", "ApocryphaAgentControl"],
            "https://www.nexusmods.com/skyrimspecialedition/mods/196723"),
        new("concord_capture", "Concord Capture", ["concord_capture", @"concord\concord_capture"], "https://github.com/Dopem00/Concord/tree/main/companion-mo2"),
        new("ric", "Remember Installation Choices", ["remember_installation_choices"], "https://www.nexusmods.com/skyrimspecialedition/mods/140678"),
    ];

    /// <summary>Other MO2 plugins that also remember FOMOD choices but are not RIC (file or folder name in MO2's plugins
    /// folder, and what to call it): named on RIC's row when RIC is missing, so it says why a PC that remembers its FOMOD
    /// choices still shows RIC as not there. Concord reads RIC's saves and Concord Capture's history, not theirs.</summary>
    public static readonly (string File, string Name)[] RicLookalikes =
    [
        ("fomod_memory_native.dll", "FOMOD Memory Native"),
        ("fomod_memory", "FOMOD Memory"),
    ];

    /// <summary>The first RIC look-alike in MO2's plugins folder (its path and name), or null.</summary>
    public static (string Path, string Name)? RicLookalike(string pluginsDir)
    {
        foreach (var (file, name) in RicLookalikes)
        {
            var at = Path.Combine(pluginsDir, file);
            if (File.Exists(at) || Directory.Exists(at)) return (at, name);
        }
        return null;
    }

    public const string GitPage = "https://git-scm.com/downloads/win";
    public const string SkyLinkPage = "https://www.nexusmods.com/skyrimspecialedition/mods/175682";
    /// <summary>SkyLink AI's SKSE plugin: the file its mod folder carries.</summary>
    public const string SkyLinkDll = "SKSE/Plugins/SkyrimMCPPlugin.dll";

    /// <summary>Mod Organizer's own folder (ModOrganizer.exe and its plugins folder) for this instance, and how it was
    /// found; Dir null: not found (Looked says where Concord looked). A portable instance is its own folder; a global
    /// instance (in %LOCALAPPDATA%\ModOrganizer) is run by a ModOrganizer.exe somewhere else: the one running now, or
    /// the one MO2's Nexus link setting (nxmhandler.ini) registers. A ModOrganizer.exe beside another instance's
    /// ModOrganizer.ini is a portable MO2 of that instance, never this one's.</summary>
    public static (string? Dir, string How, List<string> Looked) Mo2Dir(Instance inst, string? localAppData = null, IEnumerable<string?>? running = null)
    {
        var looked = new List<string>();
        if (File.Exists(Path.Combine(inst.Path, "ModOrganizer.exe"))) return (inst.Path, "the instance's own folder (a portable MO2)", looked);
        looked.Add($"{inst.Path} (no ModOrganizer.exe: a global instance)");
        bool Runs(string? exe, out string dir)
        {
            dir = "";
            if (string.IsNullOrWhiteSpace(exe) || !Path.GetFileName(exe).Equals("ModOrganizer.exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetDirectoryName(Path.GetFullPath(exe)) is not { } d || !File.Exists(Path.Combine(d, "ModOrganizer.exe"))) return false;
            dir = d;
            return !File.Exists(Path.Combine(d, "ModOrganizer.ini")) || FolderCheck.Same(d, inst.Path);
        }
        running ??= Process.GetProcessesByName("ModOrganizer").Select(p =>
        {
            try { return p.MainModule?.FileName; } catch (Exception) { return null; }
            finally { p.Dispose(); }
        }).ToList();
        foreach (var exe in running)
            if (Runs(exe, out var dir)) return (dir, "the Mod Organizer running now", looked);
        looked.Add("the Mod Organizer running now (none)");
        var nxm = Path.Combine(localAppData ?? Util.UserFolders.LocalAppData(), "ModOrganizer", "nxmhandler.ini");
        foreach (var exe in InstanceHints.NxmHandlers(nxm))
            if (Runs(exe, out var dir)) return (dir, "Mod Organizer's Nexus link setting (nxmhandler.ini)", looked);
        looked.Add($"{nxm} (no Mod Organizer for global instances in it)");
        return (null, "", looked);
    }

    /// <summary>The plugin's folder or file inside MO2's plugins folder, or null: a folder of one of its names (holding
    /// a .py or .dll), else a plugin folder's __init__.py or a loose .py that names the plugin in quotes.</summary>
    public static string? FindPlugin(string pluginsDir, Mo2Plugin p)
    {
        if (!Directory.Exists(pluginsDir)) return null;
        foreach (var name in p.Folders)
        {
            var dir = Path.Combine(pluginsDir, name);
            try
            {
                if (Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any(f => f.EndsWith(".py", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                    return dir;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var quoted = $"\"{p.Name}\"";
        bool Names(string file)
        {
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length > 512 * 1024) return false;
                return File.ReadAllText(file).Contains(quoted, StringComparison.Ordinal);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(pluginsDir).Order(StringComparer.OrdinalIgnoreCase))
                if (Names(Path.Combine(dir, "__init__.py"))) return dir;
            foreach (var py in Directory.EnumerateFiles(pluginsDir, "*.py").Order(StringComparer.OrdinalIgnoreCase))
                if (Names(py)) return py;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>True when the instance's ModOrganizer.ini says MO2 has the plugin switched off ([PluginPersistance]
    /// "Name%20With%20Spaces\enabled=false").</summary>
    public static bool SwitchedOff(Instance inst, string plugin)
    {
        try
        {
            var ini = IniFile.Load(Path.Combine(inst.Path, "ModOrganizer.ini"));
            return string.Equals(ini.Get("PluginPersistance", $"{plugin.Replace(" ", "%20")}\\enabled"), "false", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>git.exe: on PATH (the release check runs "git" from PATH), else in Git for Windows' usual install folders
    /// (found, but the release check cannot run it: warn).</summary>
    public static (string? Path, bool OnPath) FindGit(string? pathVar = null, IEnumerable<string?>? installRoots = null)
    {
        foreach (var d in (pathVar ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            try { if (Path.Combine(d.Trim('"'), "git.exe") is var p && File.Exists(p)) return (Path.GetFullPath(p), true); }
            catch (ArgumentException) { }
        installRoots ??= [Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Path.Combine(Util.UserFolders.LocalAppData(), "Programs")];
        foreach (var root in installRoots.Where(r => !string.IsNullOrEmpty(r)))
            foreach (var rel in new[] { @"Git\cmd\git.exe", @"Git\bin\git.exe" })
                if (Path.Combine(root!, rel) is var p && File.Exists(p)) return (Path.GetFullPath(p), false);
        return (null, false);
    }

    private static string Version(string exe)
    {
        try { return FileVersionInfo.GetVersionInfo(exe).ProductVersion is { Length: > 0 } v ? $" {v.Split('+')[0].Trim()}" : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    /// <param name="mod">the profile's check of one mod file: (status ok | off | missing, detail), Preflight's Enabled</param>
    public static List<SetupCheck> Run(Instance inst, Func<string, string, (string Status, string Detail)> mod, string? localAppData = null,
        IEnumerable<string?>? running = null)
    {
        var checks = new List<SetupCheck>();
        void Add(string id, string name, string status, string detail, string enables, string? fix) =>
            checks.Add(new SetupCheck(id, "tools", name, status, detail, enables, status == "ok" ? null : fix));

        var (git, onPath) = FindGit();
        Add("git", "git", git == null ? "info" : onPath ? "ok" : "warn",
            git == null ? "not found (looked on PATH and in Git for Windows' install folders)"
                : onPath ? $"git.exe{Version(git)} on PATH: {git}" : $"git.exe{Version(git)} at {git}, but not on PATH",
            "`concord release check` (your name and e-mail, the tag's files)",
            git == null ? $"install Git for Windows from {GitPage}" : "add its cmd folder to PATH (Git for Windows' installer offers it): the release check runs the git on PATH");

        var zip = Steward.PatchFind.SevenZip.Located();
        Add("7z", "7-Zip", zip.Path != null ? "ok" : "info",
            (zip.Path != null ? $"{zip.Path} (found in {zip.Where})" : "not found (Concord's tools folder, concord tools set 7z, PATH, 7-Zip's install folder)") +
            string.Concat(zip.Notes.Select(n => $"; {n}")),
            "`concord patches pool | fomod`: reading your downloaded archives (7-Zip only lists and reads them, nothing in them runs)",
            $"install 7-Zip from {ToolFinder.Get("7z").Page}, or concord tools set 7z <path>");

        try
        {
            var w = Steward.Wham.Wham.Locate();
            Add("wham", "WHAM nexus-api-tool", "ok", $"{w.Path} (found in {w.Where})" + string.Concat(w.Notes.Select(n => $"; {n}")),
                "`concord patches wham`: archives holding an exact file name, mods that depend on a mod", null);
            checks[^1] = checks[^1] with { Update = ToolNewer.RowFor(ToolFinder.Get("wham"), w.Path) };
        }
        catch (Steward.Wham.WhamRefusal e)
        {
            // a CONCORD_WHAM that names nothing is the person's own setting gone wrong: Check, not Not found
            var explicitSet = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CONCORD_WHAM"));
            Add("wham", "WHAM nexus-api-tool", explicitSet ? "warn" : "info",
                explicitSet ? e.Message : "not found (Concord's tools folder, concord tools set wham, CONCORD_WHAM, PATH)",
                "`concord patches wham`: archives holding an exact file name, mods that depend on a mod",
                explicitSet ? "fix or clear CONCORD_WHAM" : ToolFinder.Missing("wham"));
        }

        var (mo2, how, looked) = Mo2Dir(inst, localAppData, running);
        var plugins = mo2 != null ? Path.Combine(mo2, "plugins") : null;
        foreach (var p in Plugins)
        {
            var enables = p.Id switch
            {
                "mo2_agent_control" => "your AI app changes Mod Organizer through Mod Organizer itself (ticking mods, switching profile)",
                "concord_capture" => "`concord installs`: the history of what you installed (archive, version, FOMOD choices)",
                _ => "the FOMOD choices in the installation history (`concord installs import-ric`, Concord Capture)",
            };
            if (plugins == null)
            {
                Add(p.Id, p.Name, "warn", $"not checked: Concord could not find Mod Organizer's own folder (looked: {string.Join("; ", looked)})", enables,
                    "start Mod Organizer once (or let it handle Nexus links), then Check again");
                continue;
            }
            var at = FindPlugin(plugins, p);
            if (at == null)
                Add(p.Id, p.Name, "info", $"not in Mod Organizer's plugins folder ({plugins}; Mod Organizer found through {how})" +
                    (p.Id == "ric" && RicLookalike(plugins) is { } alike
                        ? $"; {alike.Name} ({alike.Path}) is there: a different plugin that also remembers FOMOD choices, which Concord does not read"
                        : ""), enables,
                    $"put its folder into {plugins} (from {p.Page}), then restart Mod Organizer");
            else if (SwitchedOff(inst, p.Name))
                Add(p.Id, p.Name, "off", $"{at}, but Mod Organizer has it switched off (Settings > Plugins)", enables,
                    $"switch \"{p.Name}\" on in Mod Organizer's Settings > Plugins");
            else
                Add(p.Id, p.Name, "ok", $"{at} (Mod Organizer found through {how})", enables, null);
        }

        var (sl, slDetail) = mod(SkyLinkDll, "SkyLink AI");
        Add("skylink", "SkyLink AI", sl == "missing" ? "info" : sl, slDetail, "your AI app reads the running game (live script stacks, a live save check)",
            sl == "off" ? "enable its mod in Mod Organizer" : $"a mod: install it through Mod Organizer ({SkyLinkPage})");
        return checks;
    }
}
