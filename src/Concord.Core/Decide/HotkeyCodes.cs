using System.Globalization;

namespace Concord.Core.Decide;

public static partial class Hotkeys
{
    /// <summary>A Windows virtual-key code as an SKSE input code; null = no key Concord knows.</summary>
    public static int? FromVk(int vk) => VkToSkse.TryGetValue(vk, out var c) ? c : null;

    /// <summary>The virtual-key code of a key; null = Windows has none of its own (NumEnter, the wheel, a gamepad). Several
    /// codes can mean one key ("Shift" and "Left Shift", Num5 with NumLock off and on): the exact one is written.</summary>
    public static int? ToVk(int code) => VkToSkse.Where(kv => kv.Value == code && kv.Key is not (0x0C or 0x10 or 0x11 or 0x12))
        .Select(kv => (int?)kv.Key).FirstOrDefault();

    public static bool IsKey(int code) => Names.ContainsKey(code);

    /// <summary>Every key Concord can name.</summary>
    public static IEnumerable<(int Code, string Name)> Keys => Names.Select(n => (n.Key, n.Value)).OrderBy(n => n.Key);

    /// <summary>A key given by its name ("F7", "num 8", "Left Shift", "mouse 4"). A digit is the key with that digit, never
    /// a code.</summary>
    public static int? ParseKey(string name)
    {
        static string Flat(string s) => s.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "");
        int? Named(string n) => Names.Where(kv => Flat(kv.Value) == n).Select(kv => (int?)kv.Key).FirstOrDefault();
        var n = Flat(name);
        if (n.Length == 0) return null;
        if (Named(n) is { } exact) return exact;
        if (n.StartsWith("numpad", StringComparison.Ordinal)) n = "num" + n[6..];
        n = n.Replace("control", "ctrl");
        if (n.StartsWith("left", StringComparison.Ordinal) && Named("l" + n[4..]) is { } l) return l;
        if (n.StartsWith("right", StringComparison.Ordinal) && Named("r" + n[5..]) is { } r) return r;
        return Named(n switch
        {
            "escape" => "esc", "return" => "enter", "shift" => "lshift", "ctrl" => "lctrl", "alt" => "lalt", "spacebar" => "space",
            "del" => "delete", "ins" => "insert", "pgup" => "pageup", "pgdn" or "pgdown" => "pagedown", "tilde" or "~" or "backtick" => "`",
            "minus" => "-", "equals" => "=", "comma" => ",", "period" => ".", "slash" => "/", "backslash" => "\\", "semicolon" => ";",
            "apostrophe" => "'", "leftmouse" => "mouseleft", "rightmouse" => "mouseright", "middlemouse" => "mousemiddle",
            _ => n,
        });
    }

    /// <summary>What Skyrim itself does with a key in its default controls, or null. The player may have changed them.</summary>
    public static string? GameUse(int code) => code switch
    {
        1 => "the system menu", >= 2 and <= 9 => "favorites hotkeys", 15 => "the character menu", 16 => "the favorites menu",
        17 or 30 or 31 or 32 => "walking", 18 => "activate", 19 => "draw or sheathe a weapon", 20 => "wait", 23 => "the inventory", 25 => "the magic menu",
        29 => "sneak", 33 => "change the view", 36 => "the journal", 41 => "the console", 42 => "run", 44 => "shouts and powers", 46 => "auto-move",
        50 => "the map", 53 => "the skills menu", 56 => "sprint", 57 => "jump", 58 => "always run", 63 => "quicksave", 67 => "quickload",
        183 => "screenshots", 256 or 257 => "attack and block", 264 or 265 => "zoom", >= 266 and <= 281 => "the controller's own controls",
        _ => null,
    };

    /// <summary>The number to write for a key in a home's code system, or why that key cannot go there.</summary>
    public static (int? Stored, string? Why) StoredCode(HotkeyHome home, int from, int to)
    {
        if (to == 1) return (null, "Esc belongs to Skyrim's own menus. Pick another key.");
        if (!IsKey(to)) return (null, $"{to.ToString(CultureInfo.InvariantCulture)} is no key code Concord knows. The free keys in 'concord hotkeys' show some.");
        if (home.Codes == "mouse")
            return to is >= 256 and <= 263 ? (to - 256, null) : (null, "This setting holds a mouse button. Pick a mouse button.");
        if (to >= 256 && !home.MouseAndPad && from < 256)
            return (null, "Nothing proves this mod takes a mouse button or a controller button here. Pick a key on the keyboard.");
        if (home.Codes != "vk") return (to, null);
        return ToVk(to) is { } vk ? (vk, null) : (null, $"This setting is stored as a Windows key code, and {Name(to)} has none of its own. Pick another key.");
    }
}
