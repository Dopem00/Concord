using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Concord.Core.Extract;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Decide;

/// <summary>The keys the hotkey table cannot count as bindings, so that no key goes without a word (lane keys022):
///   - keys that hold nothing now, and menu keys whose number is only in the save game (Code 0)
///   - keys a file keeps by name ("VK_HOME")
///   - keys a script registers itself: a number in the script, or a value Concord cannot follow
///   - Skyrim's own controls (controlmap.txt)</summary>
public static partial class Hotkeys
{
    private static readonly Regex KeyLeaf = new(@"(hot_?key|key_?code|key_?bind(ing)?|short_?cut|[a-z]_?key|^key)\d*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FlagLeaf = new(@"^b[A-Z]|^(is|use|enabled?|requires?|disabled?|allow|has|show|hold)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex FlagPrefix = new("^b[A-Z]", RegexOptions.CultureInvariant);
    private static readonly Regex CodeWords = new(@"key\s?codes?|scan\s?codes?|virtual[\s-]?key|\bDIK\b|\bDXSC\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The keys of the sheets that Collect leaves out: Code 0, or a key given by its name.</summary>
    public static List<Binding> CollectRest(IEnumerable<SheetFile> sheets)
    {
        var list = new List<Binding>();
        foreach (var s in sheets)
            foreach (var r in s.Settings)
            {
                var value = r.User ?? r.Live ?? r.Default;
                if (r.Kind == "keymap")
                {
                    var n = value == null ? null : SettingDecisions.Num(value);
                    if (n is > 0 and <= 281) continue;
                    list.Add(new Binding(0, n == null ? HotkeyHomes.NotKnown : HotkeyHomes.NoKey, s.Mod, r.Id, r.Label, $"MCM {r.MenuName ?? r.Menu} > {r.Page ?? "?"}", "SKSE", null,
                        r.User != null, r.Help, s.Mod, [.. r.Writes ?? [], .. r.Key is { } mk ? new[] { mk } : []]));
                    continue;
                }
                if (value == null || r.Source != "config" || r.Key == null || r.File == null) continue;
                var leaf = r.Key[(r.Key.LastIndexOf('.') + 1)..];
                if (!BindingName.IsMatch(leaf) || NotBinding.IsMatch(leaf) || !KeyLeaf.IsMatch(leaf)) continue;
                var help = r.Help is { } h0 && !h0.StartsWith(ConfigExtractor.GroupNote, StringComparison.Ordinal) ? h0 : null;
                var family = "dir:" + Path.GetDirectoryName(r.File)!.Replace('\\', '/').ToLowerInvariant();
                if (ParseCode(value) is { } code)
                {
                    // 0 and -1 mean "no key" only where the name is a key's and not a switch's
                    if (code is not (0 or -1 or 255 or 65535) || FlagPrefix.IsMatch(leaf) || FlagLeaf.IsMatch(leaf)) continue;
                    if (help != null && (ChoiceList.IsMatch(help) || ModifierList.IsMatch(help))) continue;
                    list.Add(new Binding(0, HotkeyHomes.NoKey, s.Mod, r.Id, r.Key, $"`{r.File}`", help != null && CodeWords.IsMatch(help) ? "SKSE" : "?", null, r.User != null, r.Help, family, [r.Key]));
                }
                else if (NamedKey(value) is { } named)
                    list.Add(new Binding(named, value.Trim().Trim('"', '\''), s.Mod, r.Id, r.Key, $"`{r.File}`", "name", null, r.User != null, r.Help, family, [r.Key]));
            }
        return list;
    }

    /// <summary>A key by its name in a file: "VK_HOME", "NUMPAD6", "DIK_F5", "Ctrl Alt Num0" (the last one is the key).</summary>
    public static int? NamedKey(string text)
    {
        var t = text.Trim().Trim('"', '\'');
        if (t.Length is 0 or > 30) return null;
        var parts = Regex.Split(t, @"\s*[+,]\s*|\s+").Where(p => p.Length > 0).Select(p => Regex.Replace(p, "^(VK|DIK|KEY)_", "", RegexOptions.IgnoreCase)).ToList();
        if (parts.Count is 0 or > 4) return null;
        int? One(string p) => ParseCode(p) != null && p.Length > 1 ? null : ParseKey(Regex.Replace(p, "^(NUMPAD|KP_?)", "Num", RegexOptions.IgnoreCase));
        if (parts.Count > 1 && ParseKey(string.Concat(parts)) is { } whole) return whole;
        return parts.Take(parts.Count - 1).All(p => Regex.IsMatch(p, "^(l|r|left|right)?(ctrl|control|alt|menu|shift|win)$", RegexOptions.IgnoreCase)) ? One(parts[^1]) : null;
    }

    /// <summary>One line of Skyrim's control map, main gameplay part.</summary>
    public sealed record GameControl(string Event, int Code, bool InMenu);

    /// <summary>The main gameplay controls of controlmap.txt: "Name TAB keyboard TAB mouse TAB gamepad TAB can the Controls
    /// page change the keyboard key, the mouse button, ...". custom = the player's own ControlMap_Custom.txt.</summary>
    public static List<GameControl> ControlMap(string text, string? custom = null)
    {
        static IEnumerable<string[]> Rows(string t, bool firstPart)
        {
            var started = false;
            foreach (var raw in t.Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim('﻿', ' ');
                if (line.StartsWith("//", StringComparison.Ordinal)) continue;
                if (line.Trim().Length == 0) { if (started && firstPart) yield break; continue; }
                var f = Regex.Split(line, "\t+").Select(x => x.Trim()).ToArray();
                if (f.Length < 4) continue;
                started = true;
                yield return f;
            }
        }
        static IEnumerable<int> Codes(string field) => field.Split(',').Select(x => x.Split('+')[^1].Trim()).Where(x => x.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            .Select(x => ParseCode(x) ?? 255).Where(c => c is >= 0 and < 255);
        var own = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (custom != null) foreach (var f in Rows(custom, false)) own.TryAdd(f[0], f);
        var list = new List<GameControl>();
        foreach (var f0 in Rows(text, true))
        {
            var f = own.TryGetValue(f0[0], out var o) ? o : f0;
            list.AddRange(Codes(f[1]).Where(c => c > 0).Select(c => new GameControl(f[0], c, f0.Length > 4 && f0[4] == "1")));
            list.AddRange(Codes(f[2]).Where(c => c < 10).Select(c => new GameControl(f[0], 256 + c, f0.Length > 5 && f0[5] == "1")));
        }
        return list.DistinctBy(c => (c.Event, c.Code)).ToList();
    }
}

public sealed partial class HotkeyHomes
{
    /// <summary>The rows beside the bindings, each with its home: rest = CollectRest, open = the keys Read found unset.</summary>
    public List<HotkeyRow> More(List<Binding> rest, List<HotkeyRow> rows, List<HotkeyRow> open, string? gamePath)
    {
        var more = new List<HotkeyRow>();
        foreach (var u in open)
        {
            // a number of 0 in a file nobody explains may be a switch: only a proven key, or one the file calls a key code
            if (!u.Home.CanChange && u.B.Setting.StartsWith("config:", Oic) && u.B.System == "?") continue;
            more.Add(u with { B = (u.Home.CanChange ? Unset(u.B) : u.B) with { System = u.B.System == "?" ? "SKSE" : u.B.System } });
        }
        foreach (var b in rest.Where(b => b.System == "name"))
        {
            var rel = RelOf(b.Setting);
            more.Add(new(b, new(TextKind, false, rel, b.Setting[(b.Setting.LastIndexOf('#') + 1)..], "name", false, "The file holds the key's name, not its number. Concord does not write key names yet.",
                $"Close the game and change {b.Label} in {Path.GetFileName(rel ?? b.Where)} by hand, written the way it is now. Or look for a menu of {b.Mod} in the game.")));
        }
        more.AddRange(FromScripts(rows.Concat(more).ToList()));
        more.AddRange(GameControls(gamePath));
        return more.DistinctBy(r => (r.B.Setting.ToLowerInvariant(), r.B.Code)).ToList();
    }

    /// <summary>Keys the mods' scripts register themselves.</summary>
    private IEnumerable<HotkeyRow> FromScripts(List<HotkeyRow> known)
    {
        var mods = known.Select(r => r.B.Mod).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = known.SelectMany(r => new[] { r.B.Label }.Concat(r.B.Links ?? [])).Select(KeyHandlers.Norm).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var script in KeyScripts())
        {
            var path = $"scripts/{script}.pex";
            if (Winner(path) is not { } w || store.Get(script) is not { } s) continue;
            var open = new List<string>();
            // "Input.GetMappedKey("Activate")": the key follows the player's own controls, it is no key of the mod's
            var controls = s.Calls.Where(c => c.Function.Equals("GetMappedKey", Oic) && c.Args.Count > 0 && c.Args[0].AsString != null).Select(c => Letters(c.Args[0].AsString!.Split('/')[0])).Where(c => c.Length > 3).ToHashSet();
            foreach (var c in s.Calls.Where(c => c.Function.Equals("RegisterForKey", Oic) && c.Args.Count > 0))
            {
                // a library's helper registers for the script that calls it
                if (s.Functions.Any(f => f.Global && f.Name.Equals(c.InFunction, Oic))) continue;
                var a = c.Args[0];
                if (a.IsLiteral)
                {
                    if (a.Value is null || Hotkeys.ParseCode(Convert.ToString(a.Value, CultureInfo.InvariantCulture) ?? "") is not { } code || !Hotkeys.IsKey(code)) continue;
                    yield return new(new Binding(code, Hotkeys.Name(code), w.Layer, $"script:{s.Name}#{code}", $"{s.Name}.{c.InFunction}", $"script {s.Name}", "SKSE", null, false, null, w.Layer, [$"code:{code}"]),
                        new(ScriptKind, false, path, null, "dx", false, $"The number of this key is written into the mod's script {s.Name}. No setting changes it.", "A patch has to change the script."));
                }
                else if (KeyHandlers.Norm(c.Arg(0).Trim('<', '>')) is { } source && source.Length > 3 && !controls.Any(Letters(source).Contains)) open.Add(source);
            }
            // a mod with no key in any menu or file Concord reads
            if (open.Count == 0 || v.Files[path].Any(p => mods.Contains(p.Layer)) || open.Any(names.Contains)) continue;
            // a name only the function knows (a parameter, a local) says nothing: one row for the script then
            var kept = open.Where(o => s.Properties.Concat(s.Variables).Any(p => string.Equals(KeyHandlers.Norm(p.Name), o, Oic))).ToList();
            foreach (var source in (kept.Count > 0 ? kept : open.Take(1)).Distinct(StringComparer.OrdinalIgnoreCase))
                yield return new(new Binding(0, NotKnown, w.Layer, $"script:{s.Name}#{source}", source, $"script {s.Name}", "SKSE", null, false, null, w.Layer, [source]),
                    new(ScriptKind, false, path, source, "dx", false, $"The script {s.Name} listens to a key it keeps in \"{source}\". Concord finds no menu and no file of the mod that holds it, so it does not know the number.",
                        $"Read the page of {w.Layer} for its keys. If the number is in the mod's plugin, a patch can change it."));
        }
    }

    private static string Letters(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Where KeyScripts keeps what it saw, so that the next run reads only the scripts that changed. Null = no file.</summary>
    public string? ScriptCache { get; init; }

    private sealed record Seen(long Size, long Time, List<string> With, List<string> Without);

    /// <summary>The mods' scripts that register a key. Reads every winning script once; after that only what changed.</summary>
    private List<string> KeyScripts()
    {
        var files = v.Files.Keys.Where(f => f.StartsWith("scripts/", StringComparison.Ordinal) && f.EndsWith(".pex", StringComparison.Ordinal) && f.IndexOf('/', 8) < 0)
            .Select(f => (Script: f[8..^4], W: Winner(f))).Where(f => f.W != null && f.W.Layer != VirtualData.GameLayer).ToList();
        Dictionary<string, Seen> old = [];
        try { if (ScriptCache != null && File.Exists(ScriptCache)) old = Json.Read<Dictionary<string, Seen>>(ScriptCache) ?? []; }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
        var now = new ConcurrentDictionary<string, Seen>(StringComparer.Ordinal);
        // one entry per script folder's file or archive
        Parallel.ForEach(files.GroupBy(f => f.W!.FullPath, StringComparer.OrdinalIgnoreCase), new ParallelOptions { MaxDegreeOfParallelism = 4 }, g =>
        {
            var fi = new FileInfo(g.Key);
            if (!fi.Exists) return;
            var was = old.GetValueOrDefault(g.Key) is { } o && o.Size == fi.Length && o.Time == fi.LastWriteTimeUtc.Ticks ? o : null;
            var seen = new Seen(fi.Length, fi.LastWriteTimeUtc.Ticks, [], []);
            var (with, without) = (was?.With.ToHashSet() ?? [], was?.Without.ToHashSet() ?? []);
            foreach (var (script, _) in g)
                (with.Contains(script) || !without.Contains(script) && Registers(script) ? seen.With : seen.Without).Add(script);
            now[g.Key] = seen;
        });
        try { if (ScriptCache != null) Json.Write(ScriptCache, new SortedDictionary<string, Seen>(now, StringComparer.Ordinal)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return now.Values.SelectMany(s => s.With).Order(StringComparer.Ordinal).ToList();
    }

    private bool Registers(string script)
    {
        try { return store.Raw(script) is { } raw && Latin(raw.Bytes).Contains("registerforkey", StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    private const string ControlFile = "interface/controls/pc/controlmap.txt";

    /// <summary>Skyrim's own controls, from the control map that wins and the player's own changes in the game folder.</summary>
    private List<HotkeyRow> GameControls(string? gamePath)
    {
        if (Winner(ControlFile) is not { } p) return [];
        try
        {
            var custom = gamePath != null && Path.Combine(gamePath, "ControlMap_Custom.txt") is var f && File.Exists(f) ? File.ReadAllText(f) : null;
            return Hotkeys.ControlMap(ExtractContext.ReadText(p), custom).Select(c => new HotkeyRow(
                new Binding(c.Code, Hotkeys.Name(c.Code), "Skyrim", $"game:{c.Event}#{c.Code}", c.Event, "Skyrim's Controls page", "SKSE", null, custom != null, null, "game"),
                new(GameKind, false, ControlFile, c.Event, c.InMenu ? "menu" : "none", false, "Skyrim reads its control map when the game starts.", "Esc > System > Controls"))).ToList();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return []; }
    }
}
