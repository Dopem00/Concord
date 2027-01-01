using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Vfs;

namespace Concord.Core.Settings;

/// <summary>One setting as the page's file holds it.</summary>
public sealed record SettingOption(string Id, string Mod, string Label, string? File, string? Key, string? Value, bool Secret, bool Cut);

/// <summary>A setting that is gone, and the one that may have taken its place.</summary>
public sealed record SettingGone(string Label, string? Key, string? Value, string? NowId = null, string? NowLabel = null);

/// <summary>What an update did to a mod's options.</summary>
public sealed record SettingUpdate(string Mod, string? From, string? To, string When, List<SettingGone> Gone, List<string> Added, int AddedCount);

/// <summary>Settings side by side: yours with those of someone else (a file made by 'settings export', one settings file, or a
/// folder of them), and a mod's options before and after an update. Everything here reads; nothing changes a setting.</summary>
public static partial class SettingsCompare
{
    public const string Kind = "concord-settings", FileName = "settings-compare.json", KnownFile = "settings-known.json", UpdatesFile = "settings-updates.json";
    private const int Listed = 2000;
    private static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions Flat = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // a folder on this PC, or an e-mail address, is nobody else's business
    [GeneratedRegex(@"(^|[^A-Za-z])[A-Za-z]:[\\/]|\\\\[A-Za-z0-9]|[^\s@]+@[^\s@]+\.[A-Za-z]{2,}")]
    private static partial Regex Private();

    /// <summary>The rows of state\settings-page.json. Null when there is none yet, or a damaged one.</summary>
    public static List<SettingOption>? Page(string file)
    {
        if (!File.Exists(file)) return null;
        JsonDocument d;
        try { d = JsonDocument.Parse(File.ReadAllBytes(file)); }
        catch (JsonException) { return null; }
        using var page = d;
        var root = d.RootElement;
        string?[] Table(string n) => root.GetProperty(n).EnumerateArray().Select(e => e.GetString()).ToArray();
        var (texts, mods) = (Table("texts"), Table("mods"));
        var routes = root.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("route").GetString()).ToArray();
        return root.GetProperty("rows").EnumerateArray().Where(r => (r[11].GetInt32() & SettingsPage.Line) == 0).Select(r =>
        {
            var value = r[8].GetString();
            var at = r[6].GetInt32();
            var rel = at < 0 ? null : texts[at];
            return new SettingOption(r[0].GetString()!, mods[r[1].GetInt32()] ?? "", r[2].GetString() ?? "", routes[r[5].GetInt32()] == "game-ini" || r[0].GetString()!.StartsWith("gameini:", StringComparison.Ordinal) ? "ini:" + rel : rel,
                r[7].GetString(), value, (r[11].GetInt32() & SettingsPage.Secret) != 0, value is { Length: > 300 });
        }).ToList();
    }

    // ------------------------------------------------------------------ your settings as one file

    /// <summary>Your settings for someone else: no passwords or keys, and no value that names a folder of this PC.</summary>
    public static (byte[] Bytes, int Settings, int LeftOut) Export(IReadOnlyList<SettingOption> mine, DateTime now)
    {
        var give = mine.Where(o => o.Value != null && !o.Secret && !o.Cut && !Private().IsMatch(o.Value)).ToList();
        var file = new
        {
            Kind, Schema = 1, Made = now.ToString("yyyy-MM-dd"),
            Mods = give.GroupBy(o => o.Mod, Ci).OrderBy(g => g.Key, Ci).Select(g => new { Mod = g.Key, Settings = g.Select(o => new[] { o.Id, o.Label, o.Value }) }),
        };
        return (JsonSerializer.SerializeToUtf8Bytes(file, Flat), give.Count, mine.Count(o => o.Value != null || o.Secret) - give.Count);
    }

    // ------------------------------------------------------------------ yours and theirs

    public sealed class Result
    {
        /// <summary>As SettingsPage.Schema: the window leaves out a comparison an older Concord made.</summary>
        public int Schema { get; set; } = SettingsPage.Schema;
        public string Name { get; set; } = "";
        public string Taken { get; set; } = "";
        /// <summary>export, file or folder</summary>
        public string What { get; set; } = "";
        public int Same { get; set; }
        /// <summary>[id, their value]</summary>
        public List<string?[]> Different { get; set; } = [];
        public List<string> OnlyYours { get; set; } = [];
        public int OnlyYoursCount { get; set; }
        public List<OnlyTheirs> OnlyTheirs { get; set; } = [];
        public int OnlyTheirsCount { get; set; }
        /// <summary>Mods with settings on one side only (an export names mods; a settings file does not).</summary>
        public List<string> ModsOnlyYours { get; set; } = [];
        public List<string> ModsOnlyTheirs { get; set; } = [];
        public List<string> Files { get; set; } = [];
        /// <summary>Files Concord could not place or read, with the reason.</summary>
        public List<string> Skipped { get; set; } = [];
    }

    public sealed record OnlyTheirs(string Mod, string Label, string? Value, string? LikeId, string? LikeLabel);

    /// <summary>Compare with a file or a folder. Throws InvalidOperationException with a reason a player can act on.</summary>
    public static Result With(string path, IReadOnlyList<SettingOption> mine, DateTime now)
    {
        var r = new Result { Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), Taken = now.ToString("s") };
        if (Directory.Exists(path)) { r.What = "folder"; Folder(r, path, mine); }
        else if (!File.Exists(path)) throw new InvalidOperationException($"There is no file {path}.");
        else if (SkyrimNet.SnFiles.ClosedFile(path)) throw new InvalidOperationException(SkyrimNet.SnFiles.Closed);
        else if (new FileInfo(path).Length > 64 << 20) throw new InvalidOperationException("The file is larger than 64 MB. That is not a settings file.");
        else if (Exported(path) is { } root) { r.What = "export"; FromExport(r, root, mine); }
        else { r.What = "file"; One(r, path, mine); }
        (r.OnlyYoursCount, r.OnlyTheirsCount) = (r.OnlyYours.Count, r.OnlyTheirs.Count);
        if (r.OnlyYours.Count > Listed) r.OnlyYours = r.OnlyYours[..Listed];
        if (r.OnlyTheirs.Count > Listed) r.OnlyTheirs = r.OnlyTheirs[..Listed];
        return r;
    }

    private static JsonObject? Exported(string path)
    {
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || SkyrimNet.SnFiles.ClosedFile(path)) return null;
        try { return JsonNode.Parse(File.ReadAllBytes(path), null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is JsonObject o && o["kind"] is JsonValue k && k.TryGetValue<string>(out var s) && s == Kind ? o : null; }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }

    public static bool IsExport(string path) => Exported(path) != null;

    private static string? Str(JsonNode? n) => n is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToJsonString() : null;

    private static void FromExport(Result r, JsonObject root, IReadOnlyList<SettingOption> mine)
    {
        var theirs = new Dictionary<string, SettingOption>(Ci);
        foreach (var m in (root["mods"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (var s in (m["settings"] as JsonArray ?? []).OfType<JsonArray>().Where(s => s.Count >= 3 && Str(s[0]) != null))
                theirs.TryAdd(Str(s[0])!, new(Str(s[0])!, Str(m["mod"]) ?? "", Str(s[1]) ?? "", null, null, Str(s[2]), Hidden(Str(s[2]), Str(s[0]), Str(s[1])), false));
        if (theirs.Count == 0) throw new InvalidOperationException("The file holds no settings.");
        var ids = mine.Select(o => o.Id).ToHashSet(Ci);
        var yours = new List<SettingOption>();
        foreach (var o in mine)
            if (theirs.TryGetValue(o.Id, out var t)) Put(r, o, t.Value, t.Secret);
            else if (o is { Value: not null, Secret: false, Cut: false } && !Private().IsMatch(o.Value)) yours.Add(o);
        var gone = theirs.Values.Where(t => !ids.Contains(t.Id)).ToList();
        // a mod folder can have another name in the other list: what counts is whether the two share settings
        var shared = theirs.Values.Where(t => ids.Contains(t.Id)).Select(t => t.Mod).ToHashSet(Ci);
        var sharedMine = mine.Where(o => theirs.ContainsKey(o.Id)).Select(o => o.Mod).ToHashSet(Ci);
        r.ModsOnlyTheirs = gone.Select(t => t.Mod).Where(m => !shared.Contains(m)).Distinct(Ci).Order(Ci).ToList();
        r.ModsOnlyYours = yours.Select(o => o.Mod).Where(m => !sharedMine.Contains(m)).Distinct(Ci).Order(Ci).ToList();
        yours = yours.Where(o => sharedMine.Contains(o.Mod)).ToList();
        gone = gone.Where(t => shared.Contains(t.Mod)).ToList();
        r.OnlyYours = yours.Select(o => o.Id).ToList();
        var modOf = mine.Where(o => theirs.ContainsKey(o.Id)).GroupBy(o => theirs[o.Id].Mod, Ci).ToDictionary(g => g.Key, g => g.First().Mod, Ci);
        foreach (var g in gone.GroupBy(t => modOf[t.Mod], Ci)) Theirs(r, g.Key, g.ToList(), yours.Where(o => o.Mod.Equals(g.Key, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    /// <summary>A password or a key in somebody else's settings, by any of its names: a file made with Concord 0.2.4 or older can hold some.</summary>
    private static bool Hidden(string? value, params string?[] names) => value is { Length: > 0 } && names.Any(n => n != null && SettingsPage.IsSecret(n, value));

    private static void Put(Result r, SettingOption mine, string? theirs, bool hidden = false)
    {
        if (mine.Secret || mine.Cut || theirs == null) return;
        if (Extract.Secrets.IsMask(theirs)) { r.Skipped.Add($"{mine.Id}: the other file hides its value"); return; }
        if (hidden || Hidden(theirs, mine.Key, mine.Label)) { r.Skipped.Add($"{mine.Id}: what the other file holds here looks like a password or a key"); return; }
        if (mine.Value != null && SettingPatch.Same(mine.Value, theirs)) r.Same++;
        else r.Different.Add([mine.Id, theirs.Length > 300 ? theirs[..300] + "…" : theirs]);
    }

    private static void Theirs(Result r, string mod, List<SettingOption> gone, List<SettingOption> free)
    {
        var like = Renamed(gone, free);
        r.OnlyTheirs.AddRange(gone.Select(t => new OnlyTheirs(mod, t.Label, t.Secret ? null : t.Value is { Length: > 300 } l ? l[..300] + "…" : t.Value, like.GetValueOrDefault(t.Id)?.Id, like.GetValueOrDefault(t.Id)?.Label)));
    }

    private static Dictionary<string, List<SettingOption>> ByFile(IReadOnlyList<SettingOption> mine) =>
        mine.Where(o => o.File != null && o.Key != null).GroupBy(o => o.File!.Replace('\\', '/').ToLowerInvariant()).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    private static void One(Result r, string path, IReadOnlyList<SettingOption> mine)
    {
        if (!SettingPatch.Formats.Contains(Path.GetExtension(path))) throw new InvalidOperationException("Concord reads settings from ini, json, toml, yaml and xml files, and from a file made with 'Save my settings as a file'.");
        var files = ByFile(mine);
        var full = path.Replace('\\', '/').ToLowerInvariant();
        var rel = Place(full, files.Keys.ToHashSet(StringComparer.Ordinal));
        if (rel == null)
        {
            var name = "/" + Path.GetFileName(full);
            var same = files.Keys.Where(f => f.EndsWith(name, StringComparison.Ordinal)).ToList();
            if (same.Count == 0) throw new InvalidOperationException($"No mod in your list has a settings file named {Path.GetFileName(path)}.");
            if (same.Count > 1) throw new InvalidOperationException($"{same.Count} settings files in your list are named {Path.GetFileName(path)} ({string.Join(", ", same.Take(3))}{(same.Count > 3 ? ", ..." : "")}). Put the file into folders of the same names and pick it there, so Concord can tell which one it is.");
            rel = same[0];
        }
        if (!Match(r, path, rel, files[rel], out var why)) throw new InvalidOperationException(why);
    }

    private static void Folder(Result r, string dir, IReadOnlyList<SettingOption> mine)
    {
        var files = ByFile(mine);
        var known = files.Keys.ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var n = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (++n > 500_000) throw new InvalidOperationException("The folder holds more than 500,000 files. Pick the folder with the settings files.");
            if (!SettingPatch.Formats.Contains(Path.GetExtension(f)) || SkyrimNet.SnFiles.ClosedFile(f)) continue;
            if (Place(f.Replace('\\', '/').ToLowerInvariant(), known) is { } rel) (found.TryGetValue(rel, out var l) ? l : found[rel] = []).Add(f);
        }
        foreach (var (rel, at) in found.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            // the same file in two mods of a mods folder: which one wins is not known here
            if (at.Count > 1 && at.Select(f => new FileInfo(f).Length).Distinct().Count() + at.Select(File.ReadAllBytes).Select(SettingChanges.Sha).Distinct().Count() > 2) { r.Skipped.Add($"{rel}: {at.Count} different copies, and nothing here says which one wins"); continue; }
            if (!Match(r, at[0], rel, files[rel], out var why)) r.Skipped.Add($"{rel}: {why}");
        }
        if (r.Files.Count == 0) throw new InvalidOperationException("Concord found no settings file in this folder that one of your mods has as well.");
    }

    /// <summary>The Data-relative path a full path ends with, when your list has a settings file there; a game INI by its name.</summary>
    private static string? Place(string full, HashSet<string> known)
    {
        for (var i = full.IndexOf('/'); i >= 0; i = full.IndexOf('/', i + 1))
            if (full.IndexOf('/', i + 1) > 0 && known.Contains(full[(i + 1)..])) return full[(i + 1)..];
        return known.Contains("ini:" + full[(full.LastIndexOf('/') + 1)..]) ? "ini:" + full[(full.LastIndexOf('/') + 1)..] : null;
    }

    private static bool Match(Result r, string path, string rel, List<SettingOption> mine, out string why)
    {
        why = "";
        var theirs = new Dictionary<string, string>(Ci);
        try
        {
            if (new FileInfo(path).Length > 8 << 20) { why = "the file is larger than 8 MB"; return false; }
            foreach (var (k, value) in SettingPatch.Values(rel, File.ReadAllBytes(path)))
                if (rel.StartsWith("ini:", StringComparison.Ordinal)) theirs.TryAdd(k, value); else theirs[k] = value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or System.Xml.XmlException) { why = "Concord cannot read this file: it is damaged or not a settings file."; return false; }
        if (theirs.Count == 0) { why = "Concord found no setting in this file."; return false; }
        r.Files.Add(rel.StartsWith("ini:", StringComparison.Ordinal) ? rel[4..] : rel);
        var yours = new List<SettingOption>();
        // a menu's option and the line in its file are one setting: one of the two is enough
        foreach (var o in mine.GroupBy(o => o.Key!, Ci).Select(g => g.First()))
            if (theirs.Remove(o.Key!, out var t)) Put(r, o, t);
            else if (o.Value != null && !o.Secret) yours.Add(o);
        r.OnlyYours.AddRange(yours.Select(o => o.Id));
        Theirs(r, mine[0].Mod, theirs.Select(t => new SettingOption(t.Key, mine[0].Mod, t.Key, rel, t.Key, t.Value, SettingsPage.IsSecret(t.Key, t.Value), false)).ToList(), yours);
        return true;
    }

    // ------------------------------------------------------------------ gone, or only renamed?

    /// <summary>For each setting that is gone the new one that looks like it: the same label, or a name that is nearly the
    /// same. Each new setting is used once. A guess for the reader, never acted on.</summary>
    public static Dictionary<string, SettingOption> Renamed(IReadOnlyList<SettingOption> gone, IReadOnlyList<SettingOption> added)
    {
        var found = new Dictionary<string, SettingOption>(Ci);
        var used = new HashSet<string>(Ci);
        void Use(SettingOption g, SettingOption a) { if (!found.ContainsKey(g.Id) && used.Add(a.Id)) found[g.Id] = a; }
        var byLabel = added.ToLookup(a => a.Label.Trim(), Ci);
        foreach (var g in gone.GroupBy(g => g.Label.Trim(), Ci))
            if (g.Key.Length > 2 && g.Count() == 1 && byLabel[g.Key].Take(2).ToList() is [var one]) Use(g.First(), one);
        if ((long)gone.Count * added.Count > 60_000) return found;
        foreach (var (g, a, _) in gone.Where(g => !found.ContainsKey(g.Id)).SelectMany(g => added.Where(a => !used.Contains(a.Id)).Select(a => (g, a, S: Alike(g, a)))).Where(x => x.S >= 0.8).OrderByDescending(x => x.S).ToList()) Use(g, a);
        return found;
    }

    private static double Alike(SettingOption g, SettingOption a)
    {
        var (x, y) = (Leaf(g.Key ?? g.Label), Leaf(a.Key ?? a.Label));
        // Rate1 and Rate2 are two settings, not one renamed
        if (x.Length < 5 || y.Length < 5 || Digits(x) != Digits(y)) return 0;
        return UpdatePlan.Similar(x, y);
        static string Leaf(string s) => s[(s.LastIndexOf('.') + 1)..].ToLowerInvariant();
        static string Digits(string s) => string.Concat(s.Where(char.IsAsciiDigit));
    }

    // ------------------------------------------------------------------ after an update

    /// <summary>state\settings-updates.json: what the last updates did, and saved menu values nothing reads any more
    /// ([mod, file, key, value]).</summary>
    public sealed record UpdateFile(List<SettingUpdate> Updates, List<string?[]> LeftOver);

    /// <summary>Files: the fingerprint of the mod's files then; Menus: were the menus read then ('concord menus').</summary>
    private sealed record Known(string? Version, Dictionary<string, string?[]> Settings, string? Files = null, bool Menus = false);

    /// <summary>Compare the options with the ones the last page had, keep today's for the next time, and return the updates
    /// of the last 60 days, the newest first. A setting counts as gone only when no mod in the list has it any more. A mod's
    /// menu comes from the mod alone, so any change of it is an update when the mod's files changed too; a settings file can be written by the game, so its
    /// lines count only when the mod's version changed as well. The options of a mod in
    /// <paramref name="covered"/> are the old ones (Concord's copy hides its new file, or its sheet is older than the list),
    /// so its update waits.</summary>
    public static List<SettingUpdate> Updates(string stateDir, IReadOnlyList<SettingOption> now, Func<string, string?> version, List<string?[]> leftOver, DateTime when, IReadOnlySet<string>? covered = null, Func<string, string?>? files = null)
    {
        var (knownFile, updatesFile) = (Path.Combine(stateDir, KnownFile), Path.Combine(stateDir, UpdatesFile));
        var before = File.Exists(knownFile) ? Try(() => JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllBytes(knownFile), Flat)) : null;
        var last = File.Exists(updatesFile) ? Try(() => JsonSerializer.Deserialize<UpdateFile>(File.ReadAllBytes(updatesFile), Flat)) : null;
        // an older Concord kept the last value of a password that is gone
        var list = (last?.Updates ?? []).Select(u => u with { Gone = (u.Gone ?? []).Select(g => g.Value != null && (SettingsPage.IsSecret(g.Label, g.Value) || g.Key != null && SettingsPage.IsSecret(g.Key, g.Value)) ? g with { Value = null } : g).ToList() }).ToList();
        var menus = File.Exists(Path.Combine(stateDir, "menus.json"));
        var ids = now.Select(o => o.Id).ToHashSet(Ci);
        var mods = now.GroupBy(o => o.Mod, Ci).ToDictionary(g => g.Key, g => (Version: version(g.Key), Options: g.ToList()), Ci);
        var fresh = new List<SettingUpdate>();
        foreach (var (mod, old) in before ?? [])
        {
            // a mod folder can get a new name with an update
            var name = mods.ContainsKey(mod) ? mod : mods.Where(m => !before!.ContainsKey(m.Key)).Select(m => (m.Key, N: m.Value.Options.Count(o => old.Settings.ContainsKey(o.Id)))).Where(m => m.N * 2 > old.Settings.Count).OrderByDescending(m => m.N).Select(m => m.Key).FirstOrDefault();
            if (name == null || covered?.Contains(name) == true) continue;
            var (to, options) = mods[name];
            var updated = to != old.Version;
            // the same files: the mod is the same, and Concord reads it in another way than the last time (its menus were read
            // for the first time, or a newer Concord reads more). The same for menus while they were read once and once not.
            if (!updated && old.Files != null && old.Files == files?.Invoke(name)) continue;
            bool Counts(string id) => id.StartsWith("mcm:", StringComparison.Ordinal) ? old.Menus == menus
                : updated || !id.StartsWith("config:", StringComparison.Ordinal) && !id.StartsWith("gameini:", StringComparison.Ordinal);
            var gone = old.Settings.Where(s => !ids.Contains(s.Key) && Counts(s.Key)).Select(s => new SettingOption(s.Key, name, s.Value[0] ?? "", null, s.Value.ElementAtOrDefault(2), s.Value[1], false, false)).ToList();
            var added = options.Where(o => !old.Settings.ContainsKey(o.Id) && Counts(o.Id)).ToList();
            if (gone.Count == 0 && (added.Count == 0 || !updated)) continue;
            var like = Renamed(gone, added);
            fresh.Add(new(name, old.Version, to, when.ToString("s"), gone.Take(500).Select(g => new SettingGone(g.Label, g.Key, SettingsPage.IsSecret(g.Label, g.Value) || g.Key != null && SettingsPage.IsSecret(g.Key, g.Value) ? null : g.Value, like.GetValueOrDefault(g.Id)?.Id, like.GetValueOrDefault(g.Id)?.Label)).ToList(),
                added.Where(a => !like.Values.Contains(a)).Take(200).Select(a => a.Id).ToList(), added.Count - like.Count));
        }
        list = [.. fresh, .. list.Where(u => DateTime.TryParse(u.When, System.Globalization.CultureInfo.InvariantCulture, out var t) && when - t < TimeSpan.FromDays(60)).Take(200)];
        // a mod that is off for now keeps what was known of it
        var keep = (before ?? []).Where(b => !mods.ContainsKey(b.Key) && !fresh.Any(f => f.Gone.Count > 0 && b.Value.Settings.Keys.Any(k => ids.Contains(k)))).ToDictionary(b => b.Key, b => b.Value, Ci);
        foreach (var (mod, m) in mods)
            if (covered?.Contains(mod) != true) keep[mod] = new(m.Version, m.Options.GroupBy(o => o.Id, Ci).ToDictionary(g => g.Key, g => new[] { g.First().Label, g.First().Secret ? null : g.First().Value, g.First().Key }, Ci), files?.Invoke(mod), menus);
            else if (before?.GetValueOrDefault(mod) is { } old) keep[mod] = old;
        // what stays from an older Concord's file: the value of a password is not written again
        foreach (var s in keep.Where(k => !mods.ContainsKey(k.Key) || covered?.Contains(k.Key) == true).SelectMany(k => k.Value.Settings.Values))
            if (s.ElementAtOrDefault(1) is { } v && (SettingsPage.IsSecret(s[0] ?? "", v) || s.ElementAtOrDefault(2) is { } key && SettingsPage.IsSecret(key, v))) s[1] = null;
        AtomicFile.WriteAllBytes(knownFile, JsonSerializer.SerializeToUtf8Bytes(keep, Flat));
        // the option is gone, and with it the label that said "password": the last page knew it, and the last list has it hidden already
        var secret = (before ?? []).SelectMany(b => b.Value.Settings.Values.Where(s => s.ElementAtOrDefault(2) != null).Select(s => (Mod: b.Key, Key: s[2]!, Label: s[0] ?? "")))
            .Concat(list.SelectMany(u => u.Gone.Where(g => g.Key != null).Select(g => (u.Mod, Key: g.Key!, g.Label)))).ToLookup(s => s.Mod + "|" + s.Key, s => s.Label, Ci);
        var hidden = (last?.LeftOver ?? []).Where(l => l is { Length: 4 } && Extract.Secrets.IsMask(l[3])).Select(l => l[1] + "|" + l[2]).ToHashSet(Ci);
        foreach (var l in leftOver)
            if (l[3] is { Length: > 0 } value && (hidden.Contains(l[1] + "|" + l[2]) || secret[l[0] + "|" + l[2]].Any(label => SettingsPage.IsSecret(label, value)))) l[3] = Extract.Secrets.Mask;
        AtomicFile.WriteAllBytes(updatesFile, JsonSerializer.SerializeToUtf8Bytes(new UpdateFile(list, leftOver), Flat));
        return list;

        static T? Try<T>(Func<T?> read) where T : class { try { return read(); } catch (Exception e) when (e is IOException or JsonException) { return null; } }
    }

    /// <summary>Values the player saved in a MCM Helper menu for an option that the menu does not have any more.</summary>
    public static List<string?[]> LeftOver(IReadOnlyList<SettingRow> rows, VirtualData v)
    {
        var list = new List<string?[]>();
        foreach (var g in rows.Where(r => r.Source == "mcmhelper" && r.File != null).GroupBy(r => r.File!.Replace('\\', '/').ToLowerInvariant()))
        {
            if (!g.Key.StartsWith("mcm/settings/", StringComparison.Ordinal) || Bytes(g.Key) is not { } mine) continue;
            var known = g.Select(r => r.Key).OfType<string>().ToHashSet(Ci);
            if (Bytes($"mcm/config/{Path.GetFileNameWithoutExtension(g.Key)}/settings.ini") is { } defaults) known.UnionWith(SettingPatch.Values("x.ini", defaults).Select(x => x.Key));
            list.AddRange(SettingPatch.Values(g.Key, mine).Where(x => !known.Contains(x.Key) && !SettingsPage.IsSecret(x.Key, x.Value)).Select(x => new[] { g.First().Mod, g.Key, x.Key, x.Value }));
        }
        return list;

        byte[]? Bytes(string rel)
        {
            try { return v.Winner(rel) is { Loose: true } p && !SkyrimNet.SnFiles.ClosedFile(p.FullPath) ? File.ReadAllBytes(p.FullPath) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }
}
