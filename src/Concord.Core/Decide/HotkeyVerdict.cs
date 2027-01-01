using System.Text.RegularExpressions;

namespace Concord.Core.Decide;

/// <summary>How one key can be changed. Id = here | helper | in-game | fixed | unsure; Name = the words people see; Reason =
/// why; Do = what to do; When = when the change counts; See = the setting of the row that really holds the key.</summary>
public sealed record HotkeyVerdict(string Id, string Reason, string Do, string When, string? See = null)
{
    public const string Here = "here", Helper = "helper", InGame = "in-game", Fixed = "fixed", Unsure = "unsure";
    public static readonly string[] All = [Here, Helper, InGame, Fixed, Unsure];

    public string Name => NameOf(Id);

    public static string NameOf(string id) => id switch
    {
        Here => "Change here", Helper => "Requires Concord Companion", InGame => "Change in the game", Fixed => "Fixed by the mod", _ => "Not sure",
    };

    /// <summary>The word a person types for it, as the help says it: companion for the id "helper", which older notes keep.</summary>
    public static string? Word(string? id) => id == Helper ? "companion" : id;

    /// <summary>The verdict a person means: "here", "Not sure", "game", "ingame".</summary>
    public static string? Parse(string text)
    {
        var t = Regex.Replace(text.ToLowerInvariant(), "[^a-z]", "");
        return t switch
        {
            "here" or "changehere" or "file" => Here,
            "helper" or "companion" or "requiresconcordcompanion" or "concordcompanion" or "requiresconcordhelper" or "concordhelper" => Helper,
            "ingame" or "game" or "changeinthegame" => InGame,
            "fixed" or "fixedbythemod" => Fixed,
            "unsure" or "notsure" => Unsure,
            _ => null,
        };
    }
}

/// <summary>Gives every key one verdict (lane keys022). A proven file wins (HotkeyHomes); a key of a mod's own menu needs the
/// running game, which Concord Companion reaches; the rest is said as it is.</summary>
public sealed partial class HotkeyHomes
{
    public const string TextKind = "text-key", ScriptKind = "script", GameKind = "game";
    private const string NextStart = "From the next game start. No new game needed.";
    private const string AtOnce = "At once, in the running game. Save the game afterwards to keep it. No new game needed.";
    private const string Unblock = " Or, with the game closed, right-click Overwrite in MO2 and choose Create Mod. After that Concord can change it here.";
    // the menus a DLL draws itself: their names are in the DLL
    private static readonly (string Word, string Name)[] DllMenus =
    [
        ("sksemenuframework", "the Mod Control Panel of SKSE Menu Framework"), ("prismaui", "its own window in the game (Prisma UI)"), ("imgui", "its own window in the game"),
    ];

    /// <summary>Every row with its verdict; rows = all of them, so an export file can point at the menu key it copies.</summary>
    public List<HotkeyRow> Judge(IReadOnlyList<HotkeyRow> rows)
    {
        var menus = rows.Where(r => IsMenu(r.B)).GroupBy(r => r.B.Mod, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        return rows.Select(r => r with { Verdict = Verdict(r, menus) }).ToList();
    }

    private static bool IsMenu(Binding b) => b.Setting.StartsWith("mcm:", Oic) || b.Setting.StartsWith("mcmhelper:", Oic);

    private HotkeyVerdict Verdict(HotkeyRow r, Dictionary<string, List<HotkeyRow>> menus)
    {
        var (b, h) = (r.B, r.Home);
        if (h.CanChange && r.Blocked == null)
            return new(HotkeyVerdict.Here, h.Why, r.InOverwrite ? "Pick a new key in Concord while the game is closed." : "Pick a new key in Concord while the game and MO2 are closed.", NextStart);
        if (IsMenu(b))
            return new(HotkeyVerdict.Helper, r.Blocked != null ? "MO2's Overwrite folder has its own copy of the file, and it wins over every mod." : h.Kind == "save" ? "The menu keeps this key in your save game, so no file can change it." : h.Why,
                $"Concord Companion can set it while the game runs. By hand: {ByHand(b)}" + (r.Blocked != null ? Unblock : ""), AtOnce);
        switch (h.Kind)
        {
            case GameKind:
                return h.Codes == "menu"
                    ? new(HotkeyVerdict.InGame, "This is one of Skyrim's own controls.", $"In the game: Esc > System > Controls > {b.Label}.", "At once. No new game needed.")
                    : new(HotkeyVerdict.Fixed, "This is one of Skyrim's own controls, and Skyrim's Controls page does not offer it.", "Only a mod with its own controlmap.txt changes it. Look on Nexus for a control map mod.", NextStart);
            case ScriptKind when b.Code > 0:
                return new(HotkeyVerdict.Fixed, h.Why, "Use a patch that changes the script, use another mod, or ask the mod's author for a setting. Until then keep other mods off this key.", "Only after the mod's script is replaced.");
            case ScriptKind:
                return new(HotkeyVerdict.Unsure, h.Why, h.How, "Not known.");
            case TextKind:
                return new(HotkeyVerdict.Unsure, h.Why, h.How, "Most mods read such a file when the game starts.");
        }
        if (h.Kind == "skyrimnet-hotkeys" || h.File?.StartsWith(SkyrimNetPlugins, StringComparison.Ordinal) == true)
            return new(HotkeyVerdict.InGame, r.Blocked ?? h.Why,
                $"With the game running: {h.How}", "At once when SkyrimNet saves it. No new game needed.");
        // a settings file next to a menu: often only the menu's export
        if (menus.GetValueOrDefault(b.Mod) is { } own)
        {
            if ((own.FirstOrDefault(m => SameKey(m.B, b)) ?? own.FirstOrDefault(m => SameWords(m.B, b))) is { } twin)
                return twin.Home.CanChange && twin.Blocked == null
                    ? new(HotkeyVerdict.Unsure, $"The mod's menu has this key too ({twin.B.Label}), and that one counts.", "Change the menu's key in this list. This file is a copy.", NextStart, twin.B.Setting)
                    : new(HotkeyVerdict.Helper, $"The mod's menu holds this key ({twin.B.Label}). This file is only a copy it saves or loads.", $"Concord Companion can set the menu's key while the game runs. By hand: {ByHand(twin.B)}", AtOnce, twin.B.Setting);
            if (h.Kind == "unproven" && !DllNames(h, b))
                return new(HotkeyVerdict.Unsure, "This is a file the mod saves and loads. Concord did not find what takes the key from it.", $"Look in the mod's menu in the game first: {b.Mod} has keys there. Concord does not see which of them this file belongs to.", "Not known.");
        }
        if (h.File != null && DllMenu(h, b) is { } menu)
            return new(HotkeyVerdict.InGame, $"The mod's DLL reads this key and draws its own menu. {h.Why}", $"In the game: open {menu} and look for {b.Mod}, {b.Label}.", "Most of these menus use the new key at once. No new game needed.");
        return new(HotkeyVerdict.Unsure, h.Kind == "unproven" && b.Label.StartsWith("int.", Oic) ? "This is a file a script of the mod saves and loads. Concord did not find the place where a script takes the key from it." : h.Why, h.File != null
            ? $"Look for a menu of {b.Mod} in the game. If it has none, close the game and change {b.Label} in {Path.GetFileName(h.File)} by hand, then test the key."
            : h.How, "Not known.");
    }

    private static string ByHand(Binding b) => $"Esc > Mod Configuration{(b.Where.StartsWith("MCM ", StringComparison.Ordinal) ? $" > {b.Where[4..].Replace(" > ?", "")}" : "")} > {b.Label}.";

    private static bool SameKey(Binding menu, Binding file)
    {
        var names = new[] { file.Label }.Concat(file.Links ?? []).Select(KeyHandlers.Norm).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (menu.Links ?? []).Select(KeyHandlers.Norm).OfType<string>().Any(names.Contains);
    }

    /// <summary>"Surrender Key" in the menu, "int.surrenderkey" in the file.</summary>
    private static bool SameWords(Binding menu, Binding file)
    {
        var (m, f) = (Letters(menu.Label), Letters(file.Label[(file.Label.LastIndexOf('.') + 1)..]));
        return m.Length >= 6 && (m == f || f == "i" + m);
    }

    private bool DllNames(HotkeyHome h, Binding b) => h.File != null && h.Key is { } key && key[(key.LastIndexOf('.') + 1)..].ToLowerInvariant() is { Length: >= 4 } leaf &&
        Layers(h.File, b.Mod).SelectMany(Dlls).Any(d => Names(DllText(d), leaf, true));

    /// <summary>The menu a DLL of the mod draws, when the same DLL names the key or its file.</summary>
    private string? DllMenu(HotkeyHome h, Binding b)
    {
        var leaf = h.Key?[(h.Key.LastIndexOf('.') + 1)..].ToLowerInvariant();
        foreach (var d in Layers(h.File!, b.Mod).SelectMany(Dlls))
        {
            var t = DllText(d);
            if (!(leaf is { Length: >= 4 } && Names(t, leaf, true)) && !Names(t, Path.GetFileName(h.File!), false)) continue;
            foreach (var (word, name) in DllMenus) if (Names(t, word, false)) return name;
        }
        return null;
    }
}
