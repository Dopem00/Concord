using Concord.Core;
using Concord.Core.Decide;
using Concord.Core.Work;
using Concord.Core.Settings;
using Concord.Core.SkyrimNet;

namespace Concord.Cli;

/// <summary>Keys on the settings page's commands: a key setting is changed with the Hotkeys page's own code (it knows which
/// keys are free and how a file writes a key), so 'settings change', 'settings changes' and 'settings undo' take keys too.</summary>
public static partial class Program
{
    /// <summary>A setting that is a key and that Concord can change.</summary>
    private static bool IsKey(SettingPlace place) => place is { Route: "hotkey", Mark: "here" };

    // SkyrimNet's own Hotkey.yaml: the Hotkeys page and the sheets name its keys differently
    private const string SnKeyId = "skyrimnet:" + HotkeyHomes.SkyrimNetHotkeys + "#", SnSheetId = "config:" + HotkeyHomes.SkyrimNetHotkeys + "#";
    private static string SheetId(string id) => id.StartsWith(SnKeyId, StringComparison.OrdinalIgnoreCase) ? SnSheetId + id[SnKeyId.Length..] : id;
    private static string KeyId(string id) => id.StartsWith(SnSheetId, StringComparison.OrdinalIgnoreCase) ? SnKeyId + id[SnSheetId.Length..] : id;

    private static int RunSettingKey(Workspace ws, string id, string wish, Dictionary<string, string> o)
    {
        // files count keys in two ways (F7 is 65 or 118), so a number would be a guess; one digit is the key with that digit
        if (Hotkeys.ParseKey(wish) == null) return Fail($"this setting is a key: write the key's name (F7, Num 8, Left Shift, Mouse 4 ...){(wish.Trim().All(char.IsAsciiDigit) ? ", not its number" : $". No key is called '{wish}'")}");
        var keys = o.Where(x => x.Key is not ("value" or "key" or "code")).ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
        keys["key"] = wish.Trim();
        return RunHotkeySet(ws, ["set", KeyId(id)], keys, "settings");
    }

    /// <summary>The key changes as rows of the settings page's list of changes.</summary>
    private static List<object> KeyChangeRows(HotkeyChanges changes)
    {
        var lost = changes.Overridden().ToDictionary(x => x.File, x => x.Why, StringComparer.OrdinalIgnoreCase);
        return changes.All().Select(c =>
        {
            var (ok, why, _) = changes.Undoable(c);
            return (object)new
            {
                c.Id, c.When, c.Setting, c.Mod, c.Label, Mark = "here", c.File, c.Key, From = c.FromName, NewValue = c.ToName, Where = c.Target != null ? "overwrite" : "own", Press = (string?)null, c.Outcome, c.LedgerId,
                CanUndo = ok, Why = why, IsKey = true, Overridden = c.Outcome == null && c.Target == null ? lost.GetValueOrDefault(c.File) : null,
                ModOff = c.Outcome == null && c.Target == null && !changes.ModOn && !lost.ContainsKey(c.File),
            };
        }).ToList();
    }

    /// <summary>The settings page's file after a key was changed or undone. Nothing to do when there is no page yet.</summary>
    private static void RenewSettingsPage(Workspace ws, Dictionary<string, string> o, string file)
    {
        if (!File.Exists(SettingsPageFile(ws))) return;
        try
        {
            var after = SettingsNow.Of(ws, o);
            if (SettingsPage.Touch(SettingsPageFile(ws), file, false, after.Fresh(), after.Changes, KeyChangeRows(after.Keys()))) return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        Console.Error.WriteLine("NOTE: the settings page could not be renewed and shows the old key: run 'concord settings page'");
    }

    /// <summary>What counts in the game once this change is undone: the same words in the preview and after it.</summary>
    private static string AfterUndo(SettingChanges changes, SettingChange c, bool last) =>
        changes.OverwriteWins(c) ? $"MO2's Overwrite folder has its own copy of {Path.GetFileName(c.File)}. That copy counts, and Concord leaves it as it is."
        : changes.AfterUndo(c) ?? (c.Where == "own" && !last && !changes.ModOn ? ModIsOff(SettingChanges.ModName) : changes.NewValueAfter(c) ? "the mod has a new version of this file: the value in that version counts from the next game start" : "the old value counts from the next game start");

    private static string AfterUndo(HotkeyChanges changes, HotkeyChange c, bool last) =>
        c.Target == null && changes.Overridden().Any(x => x.File.Equals(c.File, StringComparison.OrdinalIgnoreCase)) ? $"another copy of {Path.GetFileName(c.File)} wins over Concord's. That copy counts, and Concord leaves it as it is."
        : c.Target == null && !last && !changes.ModOn ? ModIsOff(HotkeyChanges.ModName) : changes.NewKeyAfter(c) ? "the mod has a new version of this file: the key in that version works from the next game start" : "the old key works from the next game start";

    private static string ModIsOff(string mod) => $"the mod '{mod}' is off in MO2, so the game does not read Concord's copy of this file at all.";

    /// <summary>The end of an undo's preview: that something else wrote the file since, and the line to run then.</summary>
    private static void PrintUndoLine(string group, string id, string? changed, string file, string what, bool onlyGame, string after)
    {
        Console.WriteLine("  afterwards: " + after);
        if (changed != null) Console.WriteLine("  LOOK FIRST: " + SnSince.Text(file, what));
        Console.WriteLine($"  run it: concord {group} undo {id} --apply{(changed != null ? " --changed " + changed : "")}  ({(onlyGame ? "the game closed" : "MO2 and the game closed")})");
    }
}
