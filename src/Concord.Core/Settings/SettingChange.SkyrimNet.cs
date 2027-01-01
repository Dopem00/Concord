using Concord.Core.SkyrimNet;
using Concord.Core.Vfs;

namespace Concord.Core.Settings;

/// <summary>What is special about a setting changed in one of SkyrimNet's files: SkyrimNet writes them too, and its copy
/// in MO2's Overwrite wins over every mod.</summary>
public sealed partial class SettingChanges
{
    /// <summary>The token of the second yes an undo needs because something else wrote the file since, or null.</summary>
    public string? ChangedSince(SettingChange c) => c.Outcome == null && SnFiles.Under(c.File) ? ChangedSince(Look(c), c) : null;

    private string? ChangedSince(Now n, SettingChange c)
    {
        if (n.Ours == null || !SnFiles.Under(n.Rel)) return null;
        var now = Sha(n.Ours);
        var ours = n.InPlace
            ? SnSince.OnlyOurs(c.ShaAfter, now, All().Where(x => x.Target.Equals(n.Target, Oic)).SelectMany(x => new[] { (x.ShaBefore, x.ShaAfter), (x.UndoneFrom, x.UndoneTo) }))
            : !n.ByHand;
        return ours ? null : SnSince.Token(now);
    }

    /// <summary>A SkyrimNet file with a password or a key in it, ours or the one under it.</summary>
    private static bool Secret(Now n) => SnFiles.IsClosed(n.Rel) || SnFiles.ClosedFile(n.Target) || n.Under is { Loose: true } u && SnFiles.ClosedFile(u.FullPath) ||
        SnFiles.Under(n.Rel) && (SnFiles.SecretIn(n.Ours) || SnFiles.SecretIn(n.UnderBytes));

    /// <summary>Why a change in one of Concord's mods does not count: SkyrimNet has its own copy in the Overwrite by now. Or null.</summary>
    public string? Overridden(SettingChange c) =>
        c.Outcome == null && c.Where != "overwrite" && SnFiles.Under(c.File) && v.Winner(c.File)?.Layer == VirtualData.OverwriteLayer
            ? $"MO2's Overwrite folder has its own copy of {Path.GetFileName(c.File)} by now. It wins over every mod, so this change does not count. Change the setting again: Concord then writes it into that copy."
            : null;

    /// <summary>A change in Concord's mod while MO2's Overwrite has its own copy of the file (any mod's): undoing it changes nothing in the game.</summary>
    public bool OverwriteWins(SettingChange c) => c.Where == "own" && v.Winner(c.File)?.Layer == VirtualData.OverwriteLayer;

    /// <summary>The undo gives the value of the mod's new version, not the one from before the change.</summary>
    public bool NewValueAfter(SettingChange c) => Look(c) is { BaseNew: true, ByHand: false } n && !(SnFiles.Under(n.Rel) && n.Active.Count > 1);

    /// <summary>Which copy counts when a SkyrimNet file lies in a mod.</summary>
    private static string InAMod(Now n) =>
        $"SkyrimNet reads this file from the mod '{n.Under?.Layer ?? ModName}'. Concord's copy wins over that one while the mod '{ModName}' is on. Should SkyrimNet write its own copy into MO2's Overwrite folder later, that copy wins.";
}
