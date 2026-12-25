// Part of Concord. Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using Concord.Core.Mo2;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>Hands one Nexus file to the Mod Organizer of this list, never to the program that owns nxm links on the PC.
/// OFF: Nexus' rules do not say that a program may do this without being registered. Until Nexus says yes, the file's page
/// is the way.</summary>
public static class Mo2HandOver
{
    /// <summary>The switch. Stays false until Nexus has allowed it (tests turn it on for themselves).</summary>
    public static bool On { get; internal set; }

    public const string Before = "Needs a Nexus Premium account that is signed in inside Mod Organizer. If Mod Organizer is closed, this opens it. " +
        "It only downloads the file: installing it and turning it on stays with you.";

    /// <summary>Exe null: it cannot be done, Say has the reason. Starts: Mod Organizer is closed and would be opened.</summary>
    public sealed record Plan(string? Exe, IReadOnlyList<string> Args, bool Starts, string Say);

    /// <summary>The Mod Organizers running now, by full path ("" = one Concord may not look at, which counts as another list's).</summary>
    public static List<string> Running() => System.Diagnostics.Process.GetProcessesByName("ModOrganizer").Select(p =>
    {
        try { return p.MainModule?.FileName ?? ""; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return ""; }
        finally { p.Dispose(); }
    }).ToList();

    /// <summary>The instance Mod Organizer keeps as its current one ("" = portable, null = not known).</summary>
    public static string? Current()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Mod Organizer Team\Mod Organizer");
        return k?.GetValue("CurrentInstance") as string;
    }

    /// <param name="running">the full paths of the ModOrganizer.exe running now</param>
    /// <param name="current">the instance Mod Organizer opened last ("" = portable, null = not known)</param>
    public static Plan For(Instance inst, long modId, long fileId, IReadOnlyList<string> running, string? current, string? localAppData = null)
    {
        static Plan No(string why) => new(null, [], false, why);
        if (!On) return No("Handing a file to Mod Organizer is switched off in this version. Open the file's page and use the button there.");
        if (modId <= 0 || fileId <= 0) return No("That is no Nexus file.");
        if (Setup.ToolChecks.Mo2Dir(inst, localAppData, running).Dir is not { } dir)
            return No("Concord did not find the Mod Organizer of this list. Open the file's page instead.");
        var exe = Path.GetFullPath(Path.Combine(dir, "ModOrganizer.exe"));
        var name = FolderCheck.Same(dir, inst.Path) ? "" : Path.GetFileName(inst.Path.TrimEnd('\\', '/'));
        // a second Mod Organizer passes the link on to the one that is open, whichever list that shows
        if (running.Count > 0 && (running.Any(r => r == "" || !Path.GetFullPath(r).Equals(exe, StringComparison.OrdinalIgnoreCase)) ||
            !name.Equals(current, StringComparison.OrdinalIgnoreCase)))
            return No("A Mod Organizer with another list may be open, and the file would go there. Close it first, or open the file's page.");
        return new Plan(exe, ["-i", name, $"nxm://skyrimspecialedition/mods/{modId}/files/{fileId}"], running.Count == 0, Before);
    }
}
