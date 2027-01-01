using Concord.Core.SkyrimNet;

namespace Concord.Core.Decide;

/// <summary>What is special about a key changed in one of SkyrimNet's files (as SettingChanges has it).</summary>
public sealed partial class HotkeyChanges
{
    /// <summary>The token of the second yes an undo needs because something else wrote the file since, or null.</summary>
    public string? ChangedSince(HotkeyChange c) => c.Outcome == null && SnFiles.Under(c.File) ? ChangedSince(Look(c), c) : null;

    private string? ChangedSince(Now n, HotkeyChange c)
    {
        if (n.Ours == null || !SnFiles.Under(n.Rel)) return null;
        var now = Sha(n.Ours);
        var ours = n.InPlace
            ? SnSince.OnlyOurs(c.ShaAfter, now, All().Where(x => n.Target.Equals(x.Target, Oic)).SelectMany(x => new[] { (x.ShaBefore, x.ShaAfter), (x.UndoneFrom, x.UndoneTo) }))
            : !n.ByHand;
        return ours ? null : SnSince.Token(now);
    }

    /// <summary>A SkyrimNet file with a password or a key in it, ours or the one under it.</summary>
    private static bool Secret(Now n) => SnFiles.IsClosed(n.Rel) || SnFiles.ClosedFile(n.Target) || n.Under is { Loose: true } u && SnFiles.ClosedFile(u.FullPath) ||
        SnFiles.Under(n.Rel) && (SnFiles.SecretIn(n.Ours) || SnFiles.SecretIn(n.UnderBytes));

    /// <summary>The undo gives the key of the mod's new version, not the one from before the change.</summary>
    public bool NewKeyAfter(HotkeyChange c) => Look(c) is { InPlace: false, BaseNew: true, ByHand: false } n && !(SnFiles.Under(n.Rel) && n.Active.Count > 1);

    /// <summary>Which copy counts when a SkyrimNet file lies in a mod.</summary>
    private static string InAMod(Now n) =>
        $"SkyrimNet reads this file from the mod '{n.Under?.Layer ?? ModName}'. Concord's copy wins over that one while the mod '{ModName}' is on. Should SkyrimNet write its own copy into MO2's Overwrite folder later, that copy wins.";
}
