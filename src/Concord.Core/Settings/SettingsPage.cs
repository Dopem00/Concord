using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Settings;

/// <summary>state\settings-page.json: every setting of every mod for the page "All settings". Sixty thousand rows have to
/// load in a moment, so a row is an array (Columns names its places) and texts that repeat stand once in a table:
///   texts    menu and page names, files, kinds, "where the value comes from"
///   mods     the mods' names
///   choices  lists of choices
///   places   where a setting lives and how it is changed (SettingPlace without file and key)
///   more     row number -> [help, min, max, step, choices number] for the rows that have any of them</summary>
public static class SettingsPage
{
    public static readonly string[] Columns = ["id", "mod", "label", "where", "kind", "place", "file", "key", "value", "default", "from", "state"];
    public const string FileName = "settings-page.json";

    /// <summary>2 = made with the rule for passwords of 0.2.5. A page an older Concord made shows some of them, so it counts as
    /// not made yet, here and in the window. The number stands first in the file.</summary>
    public const int Schema = 2;

    /// <summary>A page file that is there and was made by an older Concord.</summary>
    public static bool Older(string file)
    {
        if (!File.Exists(file)) return false;
        var first = new byte[40];
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var text = System.Text.Encoding.ASCII.GetString(first, 0, s.ReadAtLeast(first, first.Length, throwOnEndOfStream: false));
        return System.Text.RegularExpressions.Regex.Match(text, @"^\s*\{\s*""schema""\s*:\s*(\d+)") is { Success: true } m && int.Parse(m.Groups[1].Value) < Schema;
    }
    /// <summary>The state column, added up: never shown; changed, but Concord's mod is off; the file may keep the number on
    /// another scale than the menu; a button or a line of text in the menu.</summary>
    public const int Secret = 1, Waits = 2, Scale = 4, Line = 8;
    private static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions Flat = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed class Table
    {
        private readonly Dictionary<string, int> _at = new(StringComparer.Ordinal);
        public List<string> All { get; } = [];
        public int Of(string? s)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            if (_at.TryGetValue(s, out var i)) return i;
            All.Add(s);
            return _at[s] = All.Count - 1;
        }
    }

    /// <summary>The value of every setting as the winning files hold it now.</summary>
    public sealed class Fresh(VirtualData v, string iniFolder)
    {
        private readonly Dictionary<string, Dictionary<string, string>?> _files = new(Ci);
        private readonly Dictionary<string, bool> _hidden = new(Ci);

        /// <summary>null = the file or the setting is not there, or Concord cannot read the file.</summary>
        public string? Of(SettingPlace p) => p.File == null || p.Key == null ? null : File(p.Route == "game-ini" ? "ini:" + p.File : p.File)?.GetValueOrDefault(p.Key);

        /// <summary>A file that is there for passwords, or one of SkyrimNet that holds one: none of its values is shown.</summary>
        public bool Hidden(string? rel)
        {
            if (rel == null) return false;
            // asked once for each file, not for each of its settings: the answer comes from the disk
            if (!_hidden.TryGetValue(rel, out var h)) _hidden[rel] = h = SnFiles.FileProblem(rel, v.Winner(rel)) != null;
            return h;
        }

        private Dictionary<string, string>? File(string rel)
        {
            if (_files.TryGetValue(rel, out var d)) return d;
            if (Hidden(rel)) return _files[rel] = null;
            try
            {
                var path = rel.StartsWith("ini:", StringComparison.Ordinal) ? Path.Combine(iniFolder, rel[4..]) : v.Winner(rel) is { Loose: true } w ? w.FullPath : null;
                if (path == null || !System.IO.File.Exists(path) || new FileInfo(path).Length > 8 << 20) return _files[rel] = null;
                d = new(Ci);
                foreach (var (k, value) in SettingPatch.Values(rel, System.IO.File.ReadAllBytes(path)))
                    // a game INI: the game takes the first line of a setting; other readers take the last
                    if (rel.StartsWith("ini:", StringComparison.Ordinal)) d.TryAdd(k, value); else d[k] = value;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException || SettingPatch.Unreadable(e)) { d = null; }
            return _files[rel] = d;
        }
    }

    /// <summary>A switch, a number on a slider, a key and a color are never a password, whatever they are called.</summary>
    private static bool Harmless(SettingRow r) => r.Kind is "toggle" or "slider" or "keymap" or "color";

    /// <summary>Why this value is not decided for this setting, or null.</summary>
    public static string? WhyNot(SettingRow r, string? value) => value == null ? null : Secrets.IsMask(value) ? Secrets.MaskWish
        : Harmless(r) ? null : Secrets.WhyNot(r.Key ?? r.Label, value, r.Live ?? r.User ?? r.Default) ?? Secrets.WhyNot(r.Label, value);

    /// <summary>A value of a row for a report: a sheet or a decision of an older Concord can still hold a password.</summary>
    public static string? Shown(SettingRow r, string? value) => value != null && IsSecret(r, value) ? Secrets.Mask : value;

    public static bool IsSecret(SettingRow r, string? value) => Harmless(r) ? Secrets.IsMask(value) || Secrets.IsMask(r.Live) : IsSecret(r.Key ?? r.Label, value) || IsSecret(r.Label, value) || IsSecret(r.Key ?? r.Label, r.Live);

    /// <summary>A password or a key, by its name, by its value, or because the extraction has hidden it already.</summary>
    public static bool IsSecret(string key, string? value) => Secrets.Is(key, value);

    /// <summary>The value to show, with where it comes from. A setting in the save shows what the helper or MCM Memory saw last.</summary>
    public static (string? Value, string? From) ValueOf(SettingRow r, SettingPlace p, Fresh fresh, LiveMenus? live)
    {
        if (p.Mark is "helper" or HotkeyVerdict.InGame && live?.Of(r) is { } seen) return (seen, "the running game, " + live.Taken);
        if (fresh.Hidden(p.File)) return (null, null);
        if (fresh.Of(p) is { } now) return (now, p.Mark == "import" ? "the settings file" : null);
        // the mod's own default counts while no file names the setting
        return (r.Live, r.Live == null ? null : r.Source is "mcm" ? r.LiveFrom?.Split(" (")[0] : null);
    }

    /// <summary>The places with every password and key marked as one Concord does not change.</summary>
    public static List<SettingPlace> Guarded(IReadOnlyList<SettingRow> rows, IReadOnlyList<SettingPlace> places, Fresh fresh, LiveMenus? live) => rows.Zip(places, (r, p) =>
        p.Mark is "here" or "import" && IsSecret(r, ValueOf(r, p, fresh, live).Value)
            ? p with { Mark = "file", Route = "none", Why = "It looks like a password or a key. Concord does not show it and does not change it.", Press = null } : p).ToList();

    public static object Build(IReadOnlyList<SettingRow> rows, IReadOnlyList<SettingPlace> places, Fresh fresh, LiveMenus? live, IReadOnlyList<MenuImport> imports, VirtualData v, SettingChanges changes, string sheets, DateTime now, IReadOnlyList<object>? keys = null)
    {
        var (texts, mods) = (new Table(), new Table());
        var placeAt = new Dictionary<(string, string, string, string?), int>();
        var placeList = new List<object>();
        var choices = new Table();
        var more = new Dictionary<string, object?[]>();
        var list = new List<object?[]>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var (r, p) = (rows[i], places[i]);
            var (value, from) = ValueOf(r, p, fresh, live);
            var secret = IsSecret(r, value);
            if (!placeAt.TryGetValue((p.Mark, p.Route, p.Why, p.Press), out var at))
            {
                placeAt[(p.Mark, p.Route, p.Why, p.Press)] = at = placeList.Count;
                placeList.Add(new { p.Mark, p.Route, p.Why, p.Press });
            }
            var pending = changes.Pending(r.Id);
            secret |= pending != null && IsSecret(r, pending);
            var scale = SettingChanges.OtherScale(r, p);
            // a key the mod's author left in
            var shipped = (r.Default ?? r.Shipped) is { } d && !IsSecret(r, d) ? d : null;
            var where = string.Join(" › ", new[] { r.Source is "mcm" or "mcmhelper" or "native" or "gameini" ? r.MenuName ?? r.Menu : null, r.Page, r.Section }.Where(s => !string.IsNullOrWhiteSpace(s)));
            list.Add([r.Id, mods.Of(r.Mod), Short(r.Label, 200), texts.Of(where), texts.Of(r.Kind), at, texts.Of(p.File ?? r.File), p.Key ?? r.Key,
                secret ? null : Short(pending ?? value, 300), secret ? null : scale ? null : Short(shipped, 300), texts.Of(from),
                secret ? Secret : (pending != null ? Waits : 0) + (scale ? Scale : 0) + (r.Source == "mcm" && r.Kind == "text" && value == null ? Line : 0)]);
            var ch = r.Choices is { Count: > 0 } c ? choices.Of(string.Join('\n', c.Select(x => x.Replace('\n', ' ')))) : -1;
            if (r.Help != null || r.Min != null || r.Max != null || ch >= 0) more[i.ToString()] = [Short(Help(r), 300), r.Min, r.Max, r.Step, ch];
        }
        return new
        {
            Schema, Taken = now.ToString("s"), Sheets = sheets, Columns, Mods = mods.All, Texts = texts.All, Choices = choices.All.Select(c => c.Split('\n')), Places = placeList, Rows = list, More = more,
            Counts = Marks(rows, places),
            Kinds = rows.Zip(places).GroupBy(x => (x.First.Source, x.Second.Mark, x.Second.Route)).OrderByDescending(g => g.Count())
                .Select(g => new { g.Key.Source, g.Key.Mark, g.Key.Route, Settings = g.Count(), Mods = g.Select(x => x.First.Mod).Distinct(Ci).Count(), Files = g.Select(x => x.Second.File).OfType<string>().Distinct(Ci).Count() }),
            Imports = imports.Select(i => new { i.Mod, i.Menu, i.Script, i.Format, i.Files, i.Button, i.OnLoad, i.KeepsMissing, Settings = i.Keys.Count, There = i.Files.Any(f => v.Files.ContainsKey(f)) }),
            Live = live?.Taken,
            Changes = ChangeList(changes, keys), Stale = changes.Stale(), changes.ModOn, SettingChanges.ModName,
        };

        // a menu writes a line break as the two signs \n; in a file's own note they can be a folder (meshes\new)
        static string? Help(SettingRow r) => r.Source is "mcm" or "mcmhelper" ? r.Help?.Replace("\\r", "").Replace("\\n", "\n") : r.Help;
        static string? Short(string? s, int n) => s == null || s.Length <= n ? s : s[..n] + "…";
    }

    private static Dictionary<string, object> Marks(IReadOnlyList<SettingRow> rows, IReadOnlyList<SettingPlace> places) =>
        new[] { "here", "import", "helper", "file", HotkeyVerdict.InGame, HotkeyVerdict.Fixed, HotkeyVerdict.Unsure }.ToDictionary(m => m, m => (object)new { Settings = places.Count(p => p.Mark == m), Mods = rows.Zip(places).Where(x => x.Second.Mark == m).Select(x => x.First.Mod).Distinct(Ci).Count() });

    /// <summary>The changes made so far as the page lists them, the newest first; keys = the rows of the keys changed.</summary>
    public static object ChangeList(SettingChanges changes, IReadOnlyList<object>? keys = null) => changes.All().Select(c =>
    {
        var (ok, why, _) = changes.Undoable(c);
        return (object)new { c.Id, c.When, c.Setting, c.Mod, c.Label, c.Mark, c.File, c.Key, From = changes.Shown(c, c.From), NewValue = changes.Shown(c, c.NewValue), c.Where, c.Press, c.Outcome, c.LedgerId, CanUndo = ok, Why = why, Overridden = changes.Overridden(c) };
    }).Concat(keys ?? []).ToList();

    public static void Write(string file, object page)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        AtomicFile.WriteAllBytes(file, JsonSerializer.SerializeToUtf8Bytes(page, Flat));
    }

    /// <summary>After a change or an undo: the new values of one file and the list of changes go into the page's file, without
    /// reading every mod again. Nothing to do when there is no page yet. The change is made by then, so a page that is
    /// damaged or in use is no failure: false, and the next 'concord settings page' writes it anew.</summary>
    public static bool Touch(string file, string rel, bool gameIni, Fresh fresh, SettingChanges changes, IReadOnlyList<object>? keys = null)
    {
        try { return Older(file) || Renew(file, rel, gameIni, fresh, changes, keys); }   // an old page is not shown, so nothing in it has to be renewed
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Renew(string file, string rel, bool gameIni, Fresh fresh, SettingChanges changes, IReadOnlyList<object>? keys)
    {
        if (!File.Exists(file) || JsonNode.Parse(File.ReadAllBytes(file)) is not JsonObject page || page["rows"] is not JsonArray rows || page["texts"] is not JsonArray texts || page["places"] is not JsonArray places) return false;
        var files = Enumerable.Range(0, texts.Count).Where(i => ((string?)texts[i])?.Equals(rel, StringComparison.OrdinalIgnoreCase) == true).ToHashSet();
        foreach (var r in rows.OfType<JsonArray>())
        {
            if (!files.Contains((int)r[6]!) || (string?)r[7] is not { } key || (int)r[11]! == Secret) continue;
            var place = places[(int)r[5]!]!;
            if (((string?)place["route"] == "game-ini") != gameIni) continue;
            var pending = changes.Pending((string)r[0]!);
            // a file that is gone again: the default counts
            var value = pending ?? fresh.Of(new SettingPlace((string)place["mark"]!, (string)place["route"]!, rel, key, "")) ?? (fresh.Hidden(rel) ? null : (string?)r[9]);
            // a key somebody put into the file since the page was made
            if (value != null && (IsSecret(key, value) || (string?)r[2] is { } label && IsSecret(label, value)))
            {
                (r[8], r[9], r[11]) = (null, null, Secret);
                continue;
            }
            r[8] = value is { Length: > 300 } ? value[..300] + "…" : value;
            r[11] = ((int)r[11]! & ~Waits) + (pending != null ? Waits : 0);
        }
        page["changes"] = JsonSerializer.SerializeToNode(ChangeList(changes, keys), Flat);
        page["stale"] = JsonSerializer.SerializeToNode(changes.Stale(), Flat);
        page["mod_on"] = changes.ModOn;
        AtomicFile.WriteAllBytes(file, JsonSerializer.SerializeToUtf8Bytes(page, Flat));
        return true;
    }
}
