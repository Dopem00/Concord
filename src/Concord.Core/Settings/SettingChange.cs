using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.SkyrimNet;
using Concord.Core.Verify;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Settings;

/// <summary>What one change of a setting would do. Nothing is written; Refusal says why nothing can be.</summary>
public sealed class SettingPreview
{
    public string Setting { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Label { get; set; } = "";
    public string Mark { get; set; } = "";
    public string Taken { get; set; } = "";
    public string? File { get; set; }
    public string? Key { get; set; }
    /// <summary>The value that counts now, and what the file itself holds (null = the file does not name the setting).</summary>
    public string? From { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    /// <summary>own = Concord's own mod | overwrite = in MO2's Overwrite | hotkeys = in Concord's hotkey mod | game-ini</summary>
    public string Where { get; set; } = "own";
    public string? Target { get; set; }
    public string TargetMod { get; set; } = SettingChanges.ModName;
    public bool ModOn { get; set; }
    public string? Base { get; set; }
    public string? Press { get; set; }
    public List<string> Notes { get; set; } = [];
    public string Sha { get; set; } = "";
    /// <summary>The file as the preview read it.</summary>
    [JsonIgnore] public string? Start { get; set; }
    public string? Refusal { get; set; }
}

/// <summary>One setting changed: where, from what to what, its ledger entry and, once undone, what became of it.</summary>
public sealed class SettingChange
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public string Setting { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Label { get; set; } = "";
    public string Mark { get; set; } = "";
    public string File { get; set; } = "";
    public string Key { get; set; } = "";
    public string? From { get; set; }
    public string? OldValue { get; set; }
    public string NewValue { get; set; } = "";
    public string Where { get; set; } = "own";
    public string Target { get; set; } = "";
    public bool Added { get; set; }
    public string? Press { get; set; }
    /// <summary>A file changed where it lies: its copy from before, and the file as this change left it.</summary>
    public string? Backup { get; set; }
    public string? ShaBefore { get; set; }
    public string? ShaAfter { get; set; }
    /// <summary>The file an undo found, and as the undo left it.</summary>
    public string? UndoneFrom { get; set; }
    public string? UndoneTo { get; set; }
    public string? Outcome { get; set; }
    public string? Kept { get; set; }
    public string? LedgerId { get; set; }
}

/// <summary>Settings changed with the game closed, with the hotkey writer's safety model: preview, the same preview again at
/// --apply, nothing while MO2 or the game runs, read back, ledger, undo. A file of a mod is copied into one own mod,
/// "Concord - Settings", never edited. Three kinds of file have no mod to win over and are changed where they lie, with a
/// copy kept first: a file in MO2's Overwrite (it wins over every mod), a game INI, and a file that Concord's own hotkey
/// mod holds already (it wins over the settings mod, and both keep each other's changes).
/// SkyrimNet's files in the Overwrite have rules of their own (SnFiles): only settings on its list, never a file that holds
/// a password or a key, and only the game has to be closed, because MO2 has no part in a file of its Overwrite.</summary>
public sealed partial class SettingChanges(VirtualData v, string modsDir, IReadOnlyList<string> modsLowToHigh, string stateDir, string backupsDir, string ledgerFile, string iniFolder)
{
    public const string ModName = "Concord - Settings";
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;
    private static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;

    public string ModDir { get; } = Path.Combine(modsDir, ModName);
    public bool ModOn { get; } = modsLowToHigh.Contains(ModName, StringComparer.OrdinalIgnoreCase);

    private string HotkeyDir => Path.Combine(modsDir, HotkeyChanges.ModName);
    private string SessionsDir => Path.Combine(stateDir, "setting-changes");
    private string FilesFile => Path.Combine(stateDir, "setting-files.json");
    public string PreviewFile(string setting) => Path.Combine(stateDir, "setting-set", Sha(Encoding.UTF8.GetBytes(setting.ToLowerInvariant()))[..16] + ".json");

    public static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private List<SettingChange>? _all;

    /// <summary>The changes made in this workspace, the newest first.</summary>
    public List<SettingChange> All()
    {
        if (_all != null) return _all;
        var list = new List<SettingChange>();
        if (Directory.Exists(SessionsDir))
            foreach (var f in Directory.GetFiles(SessionsDir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
                try { if (Json.Read<SettingChange>(f) is { } s) list.Add(s); }
                catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { }
        return _all = list;
    }

    /// <summary>What Concord knows about its copies. Damaged, every copy counts as changed by hand, so nothing in one is
    /// lost; the next change writes the file again (as HotkeyChanges does).</summary>
    private List<HotkeyFile> Files()
    {
        if (!File.Exists(FilesFile)) return [];
        try { return Json.Read<List<HotkeyFile>>(FilesFile) ?? []; }
        catch (InvalidDataException) { return []; }
    }

    // ------------------------------------------------------------------ one file: where it is changed, ours, and the one under it
    private sealed record Now(string Rel, string Where, string Target, byte[]? Ours, HotkeyFile? Known, Provider? Under, byte[]? UnderBytes, List<SettingChange> Active)
    {
        public bool InPlace => Where != "own";
        public bool ByHand => !InPlace && Ours != null && (Known == null || Known.Mixed || Sha(Ours) != Known.Sha || Known.Lacks(Values(Active)));
        public bool BaseNew => !InPlace && Ours != null && Known != null && (UnderBytes == null ? null : Sha(UnderBytes)) != Known.BaseSha;
        /// <summary>The file the change starts from.</summary>
        public byte[]? Start => Ours ?? UnderBytes;
    }

    private Provider? Under(string rel) => v.Files.TryGetValue(rel, out var l) ? l.LastOrDefault(p => !SettingHomes.Own.Contains(p.Layer, Ci)) : null;

    private static string InMod(string dir, string spelled) => Path.Combine(dir, spelled.Replace('/', Path.DirectorySeparatorChar));

    private string Spelled(string rel) => Under(rel) is { Loose: true } u && u.FullPath.Replace('\\', '/') is var full && full.EndsWith(rel, Oic) ? full[^rel.Length..] : rel;

    private Now Look(string rel, string? where = null, string? at = null)
    {
        if (where == null)
        {
            if (v.Winner(rel) is { Loose: true, Layer: VirtualData.OverwriteLayer } o) (where, at) = ("overwrite", o.FullPath);
            else if (v.Winner(rel) is { Loose: true, Layer: HotkeyChanges.ModName } h) (where, at) = ("hotkeys", h.FullPath);
            else where = "own";
        }
        var target = at ?? InMod(ModDir, Spelled(rel));
        var ours = File.Exists(target) ? SnFiles.Bytes(target) : null;
        // the file taken out by hand = its changes are gone with it
        var active = ours == null ? [] : All().Where(c => c.Outcome == null && c.Target.Equals(target, Oic)).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        if (where != "own") return new(rel, where, target, ours, null, null, null, active);
        var under = Under(rel);
        return new(rel, where, target, ours, Files().FirstOrDefault(f => f.File.Equals(rel, Oic)), under, under is { Loose: true } ? SnFiles.Bytes(under.FullPath) : null, active);
    }

    private Now Look(SettingPlace place) => place.Route == "game-ini" ? Look(place.File!, "game-ini", Path.Combine(iniFolder, place.File!)) : Look(place.File!);
    private Now Look(SettingChange c) => Look(c.File, c.Where, c.Target);

    private static IEnumerable<(string Key, string Value)> Values(IEnumerable<SettingChange> changes) => changes.Select(c => (c.Key, c.NewValue));

    /// <summary>The file under ours with the changes put in; the last one of a key counts. They are on record already, all but
    /// the one of the key fresh.</summary>
    private static byte[] Build(Now n, IEnumerable<(string Key, string Value, bool Add)> changes, string? fresh = null)
    {
        var bytes = n.UnderBytes;
        foreach (var g in changes.GroupBy(c => c.Key, Ci)) bytes = SettingPatch.Set(n.Rel, bytes, g.Key, g.Last().Value, g.Any(x => x.Add), known: !g.Key.Equals(fresh, Oic));
        return bytes ?? [];
    }

    /// <summary>A value of a change for a text or a list. An older Concord changed settings that count as a password or a key
    /// now: its record keeps the value for the undo, and nobody is shown it.</summary>
    public string? Shown(SettingChange c, string? value)
    {
        return value != null && (Secrets.Is(c.Key, value) || Secrets.Is(c.Label, value) || ByTheFile()) ? Secrets.Mask : value;

        // the name beside the value. Asked while an undo is written down too, so a file that is in use or damaged must not stop it
        bool ByTheFile()
        {
            try { return Secrets.IsMask(SettingPatch.Read(c.File, Look(c).Start, c.Key)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    private static List<(string Key, string Value, bool Add)> Keys(IEnumerable<SettingChange> l) => l.Select(c => (c.Key, c.NewValue, c.Added)).ToList();

    /// <summary>Why a file in the settings mod would not be the one the game reads, or null.</summary>
    private string? Loses(string rel)
    {
        if (File.Exists(InMod(HotkeyDir, Spelled(rel))) && v.Winner(rel)?.Layer != HotkeyChanges.ModName)
            return $"The mod '{HotkeyChanges.ModName}' holds a copy of this file, but it is off or another mod wins over it in MO2. Turn it on, or undo its key changes, then try again.";
        if (!ModOn || Under(rel) is not { } under) return null;
        var order = modsLowToHigh.ToList();
        return order.FindIndex(m => m.Equals(under.Layer, Oic)) > order.FindIndex(m => m.Equals(ModName, Oic))
            ? $"The mod '{under.Layer}' sits below '{ModName}' in MO2 and has its own copy of this file, so that copy wins. Move '{ModName}' below it in MO2, then try again."
            : null;
    }

    /// <summary>A written value that waits because the settings mod is off, or null.</summary>
    public string? Pending(string setting) => ModOn ? null
        : All().FirstOrDefault(c => c.Outcome == null && c.Where == "own" && c.Setting.Equals(setting, Oic)) is { } c && File.Exists(c.Target) ? c.NewValue : null;

    // ------------------------------------------------------------------ change
    public (SettingPreview P, byte[] Bytes) Preview(SettingRow r, SettingPlace place, string wish, DateTime now)
    {
        var p = new SettingPreview
        {
            Setting = r.Id, Mod = r.Mod, Label = r.Label, Mark = place.Mark, Taken = now.ToString("s"), File = place.File, Key = place.Key, ModOn = ModOn, From = r.Live, NewValue = wish, Press = place.Press,
        };
        (SettingPreview, byte[]) No(string why) { p.Refusal = why; return (p, []); }
        // first of all, for every setting: the wish goes into the preview, the ledger and the command line's answer
        if (Secrets.IsMask(wish)) { p.NewValue = null; return No(Secrets.MaskWish); }
        if (SnFiles.LooksSecret(wish)) { p.NewValue = null; return No(SnFiles.SecretWish); }
        if (place.File is { } sn && SnFiles.FileProblem(sn, v.Winner(sn)) is { } closed)
        {
            p.From = p.OldValue = null;
            return No(closed);
        }
        (SettingPreview, byte[]) Hidden()
        {
            p.From = p.OldValue = p.NewValue = null;
            return No("This looks like a password or an API key. Concord neither shows nor changes it. Change it in the mod's own menu, or by hand in its file.");
        }
        if (SettingsPage.IsSecret(r, r.Live)) return Hidden();
        if (SettingsPage.WhyNot(r, wish) is { } not) { p.NewValue = null; return No(not); }
        if (place.Route == "hotkey") return No(place.Mark == "here" ? "This is a key. Change it on the Hotkeys page." : "This is a key. " + place.Why);
        if (place.Mark == "helper") return No(place.Why + " Change it in the mod's menu, or with Concord Companion.");
        if (place.Mark is not ("here" or "import") || place.File == null || place.Key == null) return No(place.Why);
        if (r.Kind == "keymap") return No("This is a key. Change it on the Hotkeys page.");
        var n = Look(place);
        (p.Where, p.Target) = (n.Where, n.Target);
        p.TargetMod = n.Where switch { "own" => ModName, "overwrite" => "MO2's Overwrite folder", "hotkeys" => HotkeyChanges.ModName, _ => "your game INI files" };
        if (n.Where == "own" && Loses(n.Rel) is { } loses) return No(loses);
        if (n.Under is { Loose: false }) return No($"{place.File} sits inside an archive. Concord does not change it.");
        if (n.InPlace && n.Ours == null) return No($"{n.Target} is not there.");
        if (n.Start == null && !place.Add) return No("The settings file is not there yet." + (place.Press != null ? " Press the menu's export button in the game once, then change the setting here." : ""));
        if (n.ByHand && n.BaseNew) return No($"Both the mod's own {Path.GetFileName(n.Rel)} and Concord's copy have changed since. {HandAdvice(n)}");
        if (Secret(n)) { p.From = null; return No(SnFiles.HoldsSecret); }
        p.Start = n.Start == null ? null : Sha(n.Start);
        p.OldValue = SettingPatch.Read(n.Rel, n.Start, place.Key);
        if (SettingsPage.IsSecret(r, p.OldValue)) return Hidden();
        p.From = p.OldValue ?? r.Live;
        if (SnFiles.Under(n.Rel) && SnFiles.Problem(r, n.Rel, p.OldValue) is { } closedSetting) return No(closedSetting);
        var (value, bad, note) = SnFiles.Under(n.Rel) ? FitSkyrimNet(r, n.Rel, place.Key, p.OldValue, wish) : Fit(r, place, p.From, wish);
        if (bad != null) return No(bad);
        if (SettingPatch.Same(p.From, value)) return No($"The value is {p.From} already.");
        byte[] bytes;
        try
        {
            bytes = n.InPlace || n.ByHand ? SettingPatch.Set(n.Rel, n.Ours, place.Key, value, place.Add) : Build(n, [.. Keys(n.Active), (place.Key, value, place.Add)], place.Key);
        }
        catch (SettingPatch.SecretSetting) { return Hidden(); }
        catch (InvalidOperationException e) { return No(e.Message + "."); }
        p.Base = n.ByHand ? ModName : n.Under?.Layer;
        p.NewValue = SettingPatch.Read(n.Rel, bytes, place.Key);
        if (note != null) p.Notes.Add(note);
        if (SnFiles.Under(n.Rel) && n.Where == "own") p.Notes.Add(InAMod(n));
        if (n.ByHand) p.Notes.Add("This file was changed in the game or by hand since. Those changes stay.");
        if (n.BaseNew && !n.ByHand) p.Notes.Add($"{n.Under?.Layer ?? "The mod"} has a new version of this file. Concord starts from the new one and puts your changes back in.");
        if (place.Mark == "import" && n.Start != null) p.Notes.Add("The import takes over every value in the file, not only this one. If you changed this mod's settings in the game since the file was made, export them again before you change it here.");
        if (place.Mark == "import" && n.Start == null) p.Notes.Add("The file will hold only this setting. The mod keeps its other settings when it reads it.");
        if (place.Route == "mcm-helper-ini") p.Notes.Add("If you use a mod that saves and restores MCM settings, it can put the old value back.");
        if (n.Where == "own" && ConfigExtractor.SecretsIn(Path.GetExtension(n.Rel), Util.LiveFile.Decode(bytes, out _)).Count > 0) p.Notes.Add(Secrets.DoNotShare);
        p.Sha = Sha(Encoding.UTF8.GetBytes($"{r.Id.ToLowerInvariant()}\n{p.From}>{value}\n{n.Target.ToLowerInvariant()}\n{(n.Start == null ? "" : Sha(n.Start))}\n{Sha(bytes)}"));
        return (p, bytes);
    }

    private static (string Value, string? Problem, string? Note) FitSkyrimNet(SettingRow r, string rel, string key, string? old, string wish)
    {
        var (value, problem) = SnFiles.Fit(r, rel, old, wish);
        return problem != null ? (value, problem, null) : SettingPatch.Styled(rel, key, old, value);
    }

    /// <summary>The wish as this setting's file holds it: a choice by its name, a colour as the number it is.</summary>
    private static (string Value, string? Problem, string? Note) Fit(SettingRow r, SettingPlace place, string? old, string wish)
    {
        var w = wish.Trim();
        string? note = null;
        if (place.Mark == "here")
        {
            // not set yet: its default says how it is written; without one, MCM Helper keeps an enum and a stepper by number, a menu by its text
            var like = old ?? r.Default;
            if (r.Kind is "menu" or "enum" or "stepper" && r.Choices is { Count: > 0 } ch && (like == null || SettingPatch.Number(like) is not null))
            {
                var i = ch.FindIndex(c => c.Equals(w, Oic));
                if (i < 0) i = ch.FindIndex(c => c.Trim().Equals(w, Oic));
                if (like == null && r.Kind == "menu") w = i >= 0 ? ch[i] : w;
                else if (i >= 0) w = i.ToString();
                else if (!int.TryParse(w, out var at) || at < 0 || at >= ch.Count) return (w, $"'{wish}' is not one of the choices: {string.Join(" / ", ch.Take(12))}{(ch.Count > 12 ? " / ..." : "")}", null);
            }
            else if (like == null && r.Kind == "toggle" && place.Route == "mcm-helper-ini" && SettingDecisions.Bool(w) is { } on) w = on ? "1" : "0";
            else if (r.Kind == "slider" && SettingDecisions.ValueProblem(r, w) is { } p)
            {
                if (p.StartsWith('!')) return (w, $"'{wish}' is not a number.", null);
                note = $"The mod's menu only goes from {r.Min} to {r.Max}.";
            }
            else if (r.Kind == "color" && w.StartsWith('#')) w = "0x" + w[1..];
        }
        else if (OtherScale(r, place)) note = "The file can keep this number on another scale than the menu shows (0.5 for 50). Go by the old value.";
        var s = SettingPatch.Styled(place.File!, place.Key!, old, w);
        return (s.Value, s.Problem, s.Note ?? note);
    }

    /// <summary>A menu's slider whose number the import file keeps as a decimal: the mod may divide it before it saves.</summary>
    public static bool OtherScale(SettingRow r, SettingPlace place) => place.Mark == "import" && r.Source == "mcm" && r.Kind == "slider" && place.Key?.StartsWith("float.", Oic) == true;

    private static string HandAdvice(Now n) => $"Concord cannot join the two. Open both, or move {n.Target} away in Explorer and change the setting again.";

    public static List<string> Lines(SettingPreview p)
    {
        if (p.Refusal != null) return [$"{p.Mod}: {p.Label} stays as it is. {p.Refusal}"];
        var l = new List<string>
        {
            $"{p.Mod}: {p.Label}: {p.From ?? "(not set)"} -> {p.NewValue}",
            $"  file: {p.File}{(p.Where == "own" && p.Base != null && p.Base != ModName ? $" (a copy of the one in '{p.Base}')" : "")}",
            $"  {p.Key}: {p.OldValue ?? "(not in the file)"} -> {p.NewValue}",
            p.Where switch
            {
                "own" => $"  it goes into the mod '{ModName}'; no other mod's file is edited{(p.ModOn ? "" : ". That mod is not on in MO2 yet: turn it on afterwards")}",
                "overwrite" => "  the file lies in MO2's Overwrite folder and is changed there; Concord keeps a copy of it first",
                "hotkeys" => $"  the file lies in Concord's own mod '{HotkeyChanges.ModName}' and is changed there; Concord keeps a copy of it first",
                _ => $"  the game's own file {p.Target} is changed; Concord keeps a copy of it first",
            },
        };
        if (p.Press != null) l.Add($"  afterwards, in the game: press {p.Press}");
        l.AddRange(p.Notes.Select(n => "  note: " + n));
        return l;
    }

    public (SettingChange C, List<string> ReadBack) Apply(SettingPreview p, string previewedSha, byte[] bytes, SettingPlace place, ISet<string> running, string source, DateTime now)
    {
        RefuseToStart(running, source, "written", OnlyGame(p.Where, p.File));
        if (p.Refusal != null) throw new InvalidOperationException("nothing written: " + p.Refusal);
        if (!p.Sha.Equals(previewedSha, Oic)) throw new InvalidOperationException("nothing written: something changed since the preview; look at the new preview and apply again");
        var n = Look(place);
        if ((n.Start == null ? null : Sha(n.Start)) != p.Start) throw new InvalidOperationException("nothing written: the file changed since the preview; look at the new preview and apply again");
        if (Secret(n) || SnFiles.Under(n.Rel) && SnFiles.SecretIn(bytes)) throw new InvalidOperationException("nothing written: " + SnFiles.HoldsSecret);
        var c = new SettingChange
        {
            Id = NewId(now), When = now.ToString("s"), Setting = p.Setting, Mod = p.Mod, Label = p.Label, Mark = p.Mark, File = n.Rel, Key = p.Key!, From = p.From, OldValue = p.OldValue, NewValue = p.NewValue!,
            Where = n.Where, Target = n.Target, Added = p.OldValue == null, Press = p.Press,
        };
        if (n.InPlace)
        {
            c.Backup = Path.Combine(backupsDir, c.Id, Path.GetFileName(n.Target));
            Directory.CreateDirectory(Path.GetDirectoryName(c.Backup)!);
            AtomicFile.WriteAllBytes(c.Backup, n.Ours!);
            (c.ShaBefore, c.ShaAfter) = (Sha(n.Ours!), Sha(bytes));
        }
        // on record before the file is written, so a stop in between leaves nothing without an undo
        Save(c);
        try { Place(n, bytes, [(c.Key, c.NewValue)]); }
        catch (Exception x)
        {
            if (x is WrittenMeanwhile || HotkeyChanges.AsBefore(n.Target, n.Ours)) File.Delete(Path.Combine(SessionsDir, c.Id + ".json"));
            _all = null;
            throw;
        }
        if (n.Ours == null)
            foreach (var gone in All().Where(x => x.Id != c.Id && x.Outcome == null && x.Target.Equals(n.Target, Oic)).ToList()) { gone.Outcome = "gone: its file was moved or removed by hand"; Save(gone); }
        if (!n.InPlace) Remember(n, bytes, [.. n.Active, c]);
        var e = Ledger.Make("setting", $"setting {c.Mod}: {Ledger.Clean(c.Label, 120)} from {c.From ?? "not set"} to {c.NewValue} ({c.File}, {c.Key}) in {(n.Where == "own" ? $"the mod '{ModName}'" : p.TargetMod)}",
            now, [n.Target], [n.Ours == null ? null : Sha(n.Ours)], null, source, c.Backup);
        Ledger.Append(ledgerFile, [e]);
        c.LedgerId = e.Id;
        Save(c);
        return (c, [$"{c.Key} = {SettingPatch.Read(n.Rel, File.ReadAllBytes(n.Target), c.Key)} in {n.Target}", "every other setting in the file is as it was"]);
    }

    /// <summary>Writes the file and reads it back from disk; a file that does not read back goes straight back to what it was.</summary>
    private static void Place(Now n, byte[] bytes, IEnumerable<(string Key, string Value)> keys)
    {
        if (!HotkeyChanges.AsBefore(n.Target, n.Ours)) throw new WrittenMeanwhile(n.Target);
        Directory.CreateDirectory(Path.GetDirectoryName(n.Target)!);
        Write(n.Target, bytes);
        var (back, why) = HotkeyChanges.ReadBack(n.Target);
        if (back != null && back.AsSpan().SequenceEqual(bytes) && keys.All(k => SettingPatch.Same(SettingPatch.Held(n.Rel, back, k.Key), k.Value))) return;
        if (n.Ours != null) Write(n.Target, n.Ours); else File.Delete(n.Target);
        throw new InvalidOperationException($"nothing changed: {n.Target} {why}, so Concord put the old file back");
    }

    /// <summary>Many players write-protect their game INIs so that the launcher leaves them alone: they stay protected.</summary>
    private static void Write(string target, byte[] bytes)
    {
        var locked = File.Exists(target) && File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly);
        if (locked) File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
        try { AtomicFile.WriteAllBytes(target, bytes); }
        finally { if (locked) File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly); }
    }

    private void Remember(Now n, byte[]? ours, IEnumerable<SettingChange>? holds = null, bool oldBase = false)
    {
        var files = Files();
        var had = files.FirstOrDefault(f => f.File.Equals(n.Rel, Oic));
        files.RemoveAll(f => f.File.Equals(n.Rel, Oic));
        // a file changed in the game keeps the base it was made from
        if (ours != null) files.Add(new HotkeyFile { File = n.Rel, Base = n.Under?.Layer, BaseSha = (n.ByHand || oldBase) && had != null ? had.BaseSha : n.UnderBytes == null ? null : Sha(n.UnderBytes), Sha = Sha(ours), Mixed = n.ByHand, Holds = HotkeyFile.Held(Values(holds ?? [])) });
        Json.Write(FilesFile, files);
    }

    private void Save(SettingChange c)
    {
        Directory.CreateDirectory(SessionsDir);
        Json.Write(Path.Combine(SessionsDir, c.Id + ".json"), c);
        _all = null;
    }

    /// <summary>The ids sort by time: two changes within one second still get their order.</summary>
    private string NewId(DateTime now)
    {
        if (All().FirstOrDefault()?.Id is { Length: > 15 } newest && string.CompareOrdinal(newest[..15], now.ToString("yyyyMMdd-HHmmss")) >= 0 &&
            DateTime.TryParseExact(newest[..15], "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out var t)) now = t.AddSeconds(1);
        return now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];
    }

    /// <summary>What would stop the change half way is asked first: the source goes into the ledger after the file is written.</summary>
    private static void RefuseToStart(ISet<string> running, string source, string what, bool onlyGame)
    {
        if (Busy(running.Contains, what, onlyGame) is { } busy) throw new InvalidOperationException(busy);
        if (!Ledger.Sources.Contains(source)) throw new InvalidOperationException($"nothing {what}: source '{source}' is not one of {string.Join(", ", Ledger.Sources)}");
    }

    /// <summary>SkyrimNet's file in the Overwrite: the running game writes it, MO2 does not.</summary>
    public static bool OnlyGame(string where, string? rel) => where == "overwrite" && SnFiles.Under(rel);

    /// <summary>Why a write must wait, or null.</summary>
    public static string? Busy(Func<string, bool> running, string what, bool onlyGame)
    {
        var busy = (onlyGame ? Mo2Change.Game : Mo2Change.Game.Append("ModOrganizer")).Where(running).ToList();
        return busy.Count == 0 ? null : $"nothing {what}: {string.Join(", ", busy)} is running. {(onlyGame ? "Close the game first." : "Close MO2 and the game first.")}";
    }

    // ------------------------------------------------------------------ undo
    /// <summary>Can it be undone now. Last = it is the only change left in the settings mod, so the whole mod folder goes.</summary>
    public (bool Ok, string Why, bool Last) Undoable(SettingChange c)
    {
        if (c.Outcome != null) return (false, $"it was {c.Outcome} already", false);
        var n = Look(c);
        if (n.Ours == null) return (false, $"{n.Target} is gone (moved or removed by hand)", false);
        if (Secret(n)) return (false, "the file holds a password or a key by now, and Concord does not copy it. Change the setting back in SkyrimNet's dashboard", false);
        if (n.Active.LastOrDefault(x => x.Key.Equals(c.Key, Oic)) is { } later && later.Id != c.Id) return (false, $"the same setting was changed again later: undo {later.Id} first", false);
        if (Exact(n, c)) return (true, "the file from before comes back", false);
        if (!SettingPatch.Same(SettingPatch.Held(n.Rel, n.Ours, c.Key), c.NewValue))
            return (false, $"the setting was changed again since, in the game or by hand (now {Shown(c, SettingPatch.Read(n.Rel, n.Ours, c.Key)) ?? "gone"})", false);
        if ((n.InPlace || n.ByHand) && ((c.OldValue ?? c.From) is not { } had || Secrets.IsMask(had))) return (false, "the file was changed since, and Concord does not know the old value", false);
        var last = !n.InPlace && !n.ByHand && n.Active.Count == 1 && Directory.EnumerateFiles(ModDir, "*", SearchOption.AllDirectories)
            .All(f => f.Equals(n.Target, Oic) || Path.GetFileName(f).Equals("meta.ini", Oic));
        return (true, last ? $"the last change: the mod '{ModName}' goes too" : "the old value comes back", last);
    }

    /// <summary>A file changed where it lies, still as Concord left it: its copy from before is put back byte for byte, when the copy is still whole.</summary>
    private static bool Exact(Now n, SettingChange c)
    {
        if (!n.InPlace || c.Backup == null || !File.Exists(c.Backup) || Sha(n.Ours!) != c.ShaAfter) return false;
        try { return Sha(File.ReadAllBytes(c.Backup)) is var there && (c.ShaBefore == null || there == c.ShaBefore); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>What still has to be done after an undo, or null: the hotkey mod's copy, or the import in the game.</summary>
    public string? AfterUndo(SettingChange c) =>
        c.Where == "own" && File.Exists(InMod(HotkeyDir, Spelled(c.File))) ? $"'{HotkeyChanges.ModName}' has its own copy of this file with the changed value in it. Open the Hotkeys page and bring that copy up to date."
        : c.Press != null ? $"If you imported the settings in the game already, press {c.Press} once more." : null;

    /// <summary>changed = the player's yes to a file that something else wrote since (ChangedSince).</summary>
    public SettingChange Undo(string id, ISet<string> running, string source, DateTime now, string? changed = null)
    {
        var c = All().FirstOrDefault(x => x.Id.Equals(id, Oic)) ?? throw new InvalidOperationException($"no setting change {id} in this workspace ('concord settings changes' lists them)");
        RefuseToStart(running, source, "undone", OnlyGame(c.Where, c.File));
        var (ok, why, last) = Undoable(c);
        if (!ok) throw new InvalidOperationException($"setting change {c.Id} cannot be undone: {why}");
        var n = Look(c);
        SnSince.Ask(ChangedSince(n, c), changed, n.Rel, "setting", $"concord settings undo {c.Id} --apply");
        var kept = Path.Combine(backupsDir, c.Id, "undone");
        Directory.CreateDirectory(kept);
        var rest = Keys(n.Active.Where(x => x.Id != c.Id));
        // the mod under Concord's copy of a SkyrimNet file has a new version: only this one value goes back, the rest waits for the reapply
        var alone = n.BaseNew && SnFiles.Under(n.Rel) && (c.OldValue ?? c.From) != null;
        string file;
        if (last)
        {
            c.Kept = Path.Combine(kept, ModName);
            SafeMove.Folder(ModDir, c.Kept);
            file = Path.Combine(c.Kept, Path.GetRelativePath(ModDir, n.Target));
            Remember(n, null);
        }
        else if (!n.InPlace && !n.ByHand && rest.Count == 0)
        {
            c.Kept = file = Path.Combine(kept, Path.GetFileName(n.Target));
            SafeMove.File(n.Target, file);
            for (var d = Path.GetDirectoryName(n.Target)!; !d.Equals(ModDir, Oic) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d)!) Directory.Delete(d);
            Remember(n, null);
        }
        else
        {
            byte[] bytes;
            List<(string Key, string Value)> check;
            var old = c.OldValue ?? c.From;
            if (Exact(n, c)) (bytes, check) = (File.ReadAllBytes(c.Backup!), []);
            else if (n.InPlace || n.ByHand || alone)
                try { (bytes, check) = (SettingPatch.Set(n.Rel, n.Ours, c.Key, old!, known: true), [(c.Key, old!)]); }
                catch (InvalidOperationException e) { throw new InvalidOperationException($"nothing undone: {e.Message}"); }
            else
                try { (bytes, check) = (Build(n, rest), rest.GroupBy(x => x.Key, Ci).Select(g => (g.Key, g.Last().Value)).ToList()); }
                catch (InvalidOperationException e) { throw new InvalidOperationException($"nothing undone: another change in the same file {(n.BaseNew ? "no longer fits the mod's new version" : "cannot be put back in")} ({e.Message}); undo that one first"); }
            c.Kept = Path.Combine(kept, Path.GetFileName(n.Target));
            AtomicFile.WriteAllBytes(c.Kept, n.Ours!);
            Place(n, bytes, check);
            (c.UndoneFrom, c.UndoneTo) = (Sha(n.Ours!), Sha(bytes));
            if (!n.InPlace) Remember(n, bytes, n.Active.Where(x => x.Id != c.Id), alone);
            file = n.Target;
        }
        var e2 = Ledger.Make("revert", $"undo setting change {c.Id}: {c.Mod}: {Ledger.Clean(c.Label, 120)} back from {Shown(c, c.NewValue)} to {Shown(c, c.From) ?? "not set"}{(last ? $"; the mod '{ModName}' moved out of MO2's mods" : "")}",
            now, [file], [Sha(n.Ours!)], "undo of a Concord setting change", source, c.Kept);
        Ledger.Append(ledgerFile, [e2]);
        c.Outcome = $"undone {now:s}";
        Save(c);
        return c;
    }

    // ------------------------------------------------------------------ a mod's update
    /// <summary>The files whose mod has a new version Concord's copy would hide.</summary>
    public List<HotkeyStale> Stale()
    {
        var list = new List<HotkeyStale>();
        foreach (var f in Files())
        {
            var n = Look(f.File, "own");
            if (!n.BaseNew || n.Active.Count == 0) continue;
            var keys = n.Active.GroupBy(c => c.Key, Ci).Select(g => $"{g.Last().Label} ({Shown(g.Last(), g.Last().NewValue)})").ToList();
            var mod = n.Under?.Layer ?? f.Base ?? "?";
            if (n.Active.Select(Overridden).FirstOrDefault(o => o != null) is { } wins) { list.Add(new(f.File, mod, keys, false, wins)); continue; }
            if (Secret(n)) { list.Add(new(f.File, mod, keys, false, SnFiles.HoldsSecret)); continue; }
            if (n.ByHand) { list.Add(new(f.File, mod, keys, false, $"The mod's file and Concord's copy have both changed. {HandAdvice(n)}")); continue; }
            if (n.UnderBytes == null && f.BaseSha != null) { list.Add(new(f.File, mod, keys, false, "The mod no longer has this file, or it is off. Undo the changes in it if you removed the mod.")); continue; }
            try { Build(n, Keys(n.Active)); list.Add(new(f.File, mod, keys, true, "The mod has a new version of this file. Concord's copy hides it until it is brought up to date.")); }
            catch (InvalidOperationException e) { list.Add(new(f.File, mod, keys, false, $"The new version does not fit the change: {e.Message}. Undo the change, then set the value in the new version.")); }
        }
        return list;
    }

    /// <summary>Makes every stale file again from the mod's new version, with the same changes; the old copy is kept.</summary>
    public (List<string> Files, string? LedgerId) Reapply(ISet<string> running, string source, DateTime now)
    {
        RefuseToStart(running, source, "written", false);
        var id = NewId(now);
        var done = new List<(string Target, string? Old, string Mod)>();
        string? stopped = null;
        foreach (var s in Stale().Where(s => s.CanReapply))
        {
            var n = Look(s.File, "own");
            var kept = Path.Combine(backupsDir, id, s.File.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                File.Copy(n.Target, kept, true);
                var bytes = Build(n, Keys(n.Active));
                Place(n, bytes, n.Active.GroupBy(c => c.Key, Ci).Select(g => (g.Key, g.Last().NewValue)));
                Remember(n, bytes, n.Active);
            }
            catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException) { stopped = $"{n.Target} was not made again: {x.Message}"; break; }
            done.Add((n.Target, Sha(n.Ours!), s.Mod));
        }
        if (done.Count == 0) return stopped == null ? ([], null) : throw new InvalidOperationException(stopped);
        var e = Ledger.Make("setting", $"setting changes put into the new version of {string.Join(", ", done.Select(d => d.Mod).Distinct())} ({done.Count} file(s) in '{ModName}')",
            now, done.Select(d => d.Target).ToList(), done.Select(d => d.Old).ToList(), "a mod update shipped a new settings file", source, Path.Combine(backupsDir, id));
        Ledger.Append(ledgerFile, [e]);
        if (stopped != null) throw new InvalidOperationException($"{stopped} ({done.Count} other file(s) are done, ledger entry {e.Id}). Close the program that uses it, then run this again");
        return (done.Select(d => d.Target).ToList(), e.Id);
    }
}
