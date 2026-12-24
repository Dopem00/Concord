using System.Security.Cryptography;
using System.Text;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Core.Decide;

/// <summary>What `hotkeys set` would do: the setting, its file and key, the old and the new value as the file writes them,
/// who uses the new key already, and why it cannot be written (Refusal). Sha covers the new file and the mods on the new
/// key: --apply writes only what this preview showed.</summary>
public sealed class HotkeyPreview
{
    public string Setting { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Label { get; set; } = "";
    public string Where { get; set; } = "";
    public string Taken { get; set; } = "";
    public string? File { get; set; }
    public string? Key { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public int From { get; set; }
    public string FromName { get; set; } = "";
    public int To { get; set; }
    public string ToName { get; set; } = "";
    public string TargetMod { get; set; } = HotkeyChanges.ModName;
    public bool ModOn { get; set; }
    public string? Base { get; set; }
    public List<string> InUse { get; set; } = [];
    public string? GameUse { get; set; }
    public List<string> Notes { get; set; } = [];
    public string Sha { get; set; } = "";
    public string? Refusal { get; set; }
}

/// <summary>One key changed: where, from what to what, its ledger entry and, once undone, what became of it.</summary>
public sealed class HotkeyChange
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public string Setting { get; set; } = "";
    public string Mod { get; set; } = "";
    public string Label { get; set; } = "";
    public string File { get; set; } = "";
    public string Key { get; set; } = "";
    public string? OldValue { get; set; }
    public string NewValue { get; set; } = "";
    public int Stored { get; set; }
    public int? StoredBefore { get; set; }
    public int From { get; set; }
    public string FromName { get; set; } = "";
    public int To { get; set; }
    public string ToName { get; set; } = "";
    public string? Outcome { get; set; }
    public string? Kept { get; set; }
    public string? LedgerId { get; set; }
}

/// <summary>A file of Concord's hotkey mod: the file it was made from (Base = its mod, BaseSha) and the file as Concord
/// left it (Sha). Either one different now = an update of the mod, or a change made in the game or by hand. Mixed = it holds
/// such a change besides Concord's keys, so it is never made again from its base.</summary>
public sealed class HotkeyFile
{
    public string File { get; set; } = "";
    public string? Base { get; set; }
    public string? BaseSha { get; set; }
    public string Sha { get; set; } = "";
    public bool Mixed { get; set; }
}

/// <summary>A file whose mod has shipped a new version since: Concord's copy hides it until it is brought up to date.</summary>
public sealed record HotkeyStale(string File, string Mod, List<string> Keys, bool CanReapply, string Why);

/// <summary>Key changes written into one own mod, "Concord - Hotkeys", with the safety model: preview, the same preview
/// again at --apply, nothing while MO2 or the game runs, read back, ledger, undo. No mod's own file is edited. A file of the
/// hotkey mod is always the winning file of the other mods with the changed keys put in, so an update of that mod is taken
/// over by making it again (Reapply), never kept hidden silently.</summary>
public sealed class HotkeyChanges(HotkeyHomes homes, string modsDir, IReadOnlyList<string> modsLowToHigh, string stateDir, string backupsDir, string ledgerFile)
{
    public const string ModName = "Concord - Hotkeys";
    private const StringComparison Oic = StringComparison.OrdinalIgnoreCase;

    public string ModDir { get; } = Path.Combine(modsDir, ModName);
    public bool ModOn { get; } = modsLowToHigh.Contains(ModName, StringComparer.OrdinalIgnoreCase);

    private string SessionsDir => Path.Combine(stateDir, "hotkey-changes");
    private string FilesFile => Path.Combine(stateDir, "hotkey-files.json");
    public string PreviewFile(string setting) => Path.Combine(stateDir, "hotkey-set", Sha(Encoding.UTF8.GetBytes(setting.ToLowerInvariant()))[..16] + ".json");

    public static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>The changes made in this workspace, the newest first.</summary>
    public List<HotkeyChange> All()
    {
        var list = new List<HotkeyChange>();
        if (Directory.Exists(SessionsDir))
            foreach (var f in Directory.GetFiles(SessionsDir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
                try { if (Json.Read<HotkeyChange>(f) is { } s) list.Add(s); }
                catch (Exception e) when (e is IOException or InvalidDataException) { }
        return list;
    }

    private bool damaged;

    /// <summary>What Concord knows about its copies. Without it (or with it damaged) every copy counts as changed by hand, so
    /// nothing in one is lost; the next change writes the file again.</summary>
    private List<HotkeyFile> Files()
    {
        if (damaged || !File.Exists(FilesFile)) return [];
        try { return Json.Read<List<HotkeyFile>>(FilesFile) ?? []; }
        catch (InvalidDataException) { damaged = true; return []; }
    }

    /// <summary>What to say when Concord's notes about its copies cannot be read; null when they can.</summary>
    public string? Damaged()
    {
        Files();
        return damaged ? $"{FilesFile} is damaged: Concord treats its hotkey files as changed by hand, and the next key change writes it again" : null;
    }

    // ------------------------------------------------------------------ one file: ours, and the one under it
    private sealed record Now(string Rel, string Target, byte[]? Ours, HotkeyFile? Known, Provider? Under, byte[]? UnderBytes, List<HotkeyChange> Active)
    {
        public bool ByHand => Ours != null && (Known == null || Known.Mixed || Sha(Ours) != Known.Sha);
        public bool BaseNew => Ours != null && Known != null && (UnderBytes == null ? null : Sha(UnderBytes)) != Known.BaseSha;
    }

    private Now Look(string rel)
    {
        var under = homes.Under(rel);
        var spelled = under is { Loose: true } && under.FullPath.Replace('\\', '/').EndsWith(rel, Oic) ? under.FullPath.Replace('\\', '/')[^rel.Length..]
            : homes.Spelled(rel);
        var target = Path.Combine(ModDir, spelled.Replace('/', Path.DirectorySeparatorChar));
        var ours = File.Exists(target) ? File.ReadAllBytes(target) : null;
        // the file taken out by hand = its changes are gone with it
        var active = ours == null ? [] : All().Where(c => c.Outcome == null && c.File.Equals(rel, Oic)).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        return new(rel, target, ours, Files().FirstOrDefault(f => f.File.Equals(rel, Oic)), under, under is { Loose: true } ? File.ReadAllBytes(under.FullPath) : null, active);
    }

    /// <summary>The file under ours with the changes put in; the last one of a key counts.</summary>
    private static byte[] Build(Now n, IEnumerable<(string Key, int Stored)> changes)
    {
        var bytes = n.UnderBytes;
        foreach (var g in changes.GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase)) bytes = HotkeyPatch.Set(n.Rel, bytes, g.Key, g.Last().Stored);
        return bytes ?? [];
    }

    /// <summary>Why a file in the hotkey mod would not be the one the game reads, or null.</summary>
    private string? Loses(string rel)
    {
        if (homes.Block(rel) is { } over) return over;
        if (!ModOn || homes.Under(rel) is not { } under) return null;
        var order = modsLowToHigh.ToList();
        return order.FindIndex(m => m.Equals(under.Layer, Oic)) > order.FindIndex(m => m.Equals(ModName, Oic))
            ? $"The mod '{under.Layer}' sits below '{ModName}' in MO2 and has its own copy of this file, so that copy wins. Move '{ModName}' below it in MO2, then try again."
            : null;
    }

    /// <summary>The files of the changes in place that another copy wins over, each with the reason: those keys do not count.</summary>
    public List<(string File, string Why)> Overridden() => All().Where(c => c.Outcome == null).Select(c => c.File).Distinct(StringComparer.OrdinalIgnoreCase)
        .Where(f => Look(f).Ours != null).Select(f => (File: f, Why: Loses(f)?.Replace(", then try again", ""))).Where(x => x.Why != null).Select(x => (x.File, x.Why!)).ToList();

    /// <summary>The key the mod has once every written change counts (a change waits while the hotkey mod is off).</summary>
    public int? Pending(HotkeyRow r)
    {
        if (r.Home.File is not { } rel || All().FirstOrDefault(c => c.Outcome == null && c.Setting.Equals(r.B.Setting, Oic)) is not { } c) return null;
        if (c.To == r.B.Code || Look(rel).Ours == null) return null;
        return ModOn ? null : c.To;
    }

    // ------------------------------------------------------------------ set
    public (HotkeyPreview P, byte[] Bytes) Preview(HotkeyRow r, int to, IReadOnlyList<HotkeyRow> all, DateTime now)
    {
        var from = r.Pending ?? r.B.Code;
        var p = new HotkeyPreview
        {
            Setting = r.B.Setting, Mod = r.B.Mod, Label = r.B.Label, Where = r.B.Where, Taken = now.ToString("s"), File = r.Home.File, Key = r.Home.Key,
            From = from, FromName = Hotkeys.Name(from), To = to, ToName = Hotkeys.Name(to), ModOn = ModOn, GameUse = Hotkeys.GameUse(to),
        };
        (HotkeyPreview, byte[]) No(string why) { p.Refusal = why; return (p, []); }
        if (!r.Home.CanChange || r.Home.File == null || r.Home.Key == null) return No($"{r.Home.Why} {r.Home.How}");
        var (stored, bad) = Hotkeys.StoredCode(r.Home, from, to);
        if (stored is not { } code) return No(bad!);
        if (from == to) return No($"The key is {p.ToName} already.");
        p.InUse = all.Where(o => o != r && (o.Pending ?? o.B.Code) == to).Select(o => $"{o.B.Mod}: {o.B.Label}").Distinct().ToList();
        if (Loses(r.Home.File) is { } loses) return No(loses);
        var n = Look(r.Home.File);
        if (n.Under is { Loose: false }) return No($"{r.Home.File} sits inside an archive. Concord does not change it.");
        if (n.ByHand && n.BaseNew) return No($"Both the mod's own {Path.GetFileName(n.Rel)} and Concord's copy have changed since. {HandAdvice(n)}");
        byte[] bytes;
        try
        {
            bytes = n.ByHand ? HotkeyPatch.Set(n.Rel, n.Ours, r.Home.Key, code) : Build(n, [.. n.Active.Select(c => (c.Key, c.Stored)), (r.Home.Key, code)]);
        }
        catch (InvalidOperationException e) { return No(e.Message + "."); }
        p.Base = n.ByHand ? ModName : n.Under?.Layer;
        p.OldValue = (n.Ours ?? n.UnderBytes) is { } old ? HotkeyPatch.Read(n.Rel, old, r.Home.Key) : null;
        p.NewValue = HotkeyPatch.Read(n.Rel, bytes, r.Home.Key);
        if (n.ByHand) p.Notes.Add("This file was changed in the game or by hand since. Those changes stay.");
        if (n.BaseNew && !n.ByHand) p.Notes.Add($"{n.Under?.Layer ?? "The mod"} has a new version of this file. Concord starts from the new one and puts your key changes back in.");
        if (Partners(n.Rel, bytes, r.Home.Key) is { Count: > 0 } mods) p.Notes.Add($"It works together with {string.Join(" and ", mods)}. Concord leaves that alone.");
        if (r.Home.Kind == "skyrimnet-hotkeys") p.Notes.Add("SkyrimNet uses this file only while \"Use In-Game Hotkeys\" is off in its MCM menu.");
        if (to >= 266) p.Notes.Add("A controller button works only while you play with the controller.");
        if (r.Home.Kind is "mcm-helper-ini" or "mcm-helper-keybinds") p.Notes.Add("If you use a mod that saves and restores MCM settings, it can put the old key back.");
        p.Sha = Sha(Encoding.UTF8.GetBytes($"{r.B.Setting.ToLowerInvariant()}\n{from}>{to}\n{Sha(bytes)}\n{string.Join("\n", p.InUse)}"));
        return (p, bytes);
    }

    private static string HandAdvice(Now n) => $"Concord cannot join the two. Open both, or move {n.Target} away in Explorer and set the key again.";

    /// <summary>Modifier settings beside the key (same section): "iModifier = 42".</summary>
    private static List<string> Partners(string rel, byte[] bytes, string key)
    {
        if (key.StartsWith("keybinds:", Oic)) return [];
        var section = key.LastIndexOf('.') is > 0 and var d ? key[..(d + 1)] : "";
        var leaf = key[section.Length..];
        try
        {
            return Extract.ConfigExtractor.Keys(Path.GetExtension(rel), Extract.ExtractContext.Decode(bytes), lists: false)
                .Where(k => k.Key.StartsWith(section, Oic) && k.Key.IndexOf('.', section.Length) < 0 && !k.Key.Equals(key, Oic))
                .Select(k => (Leaf: k.Key[section.Length..], k.Value))
                .Where(k => k.Leaf.Contains("modifier", Oic) && (Stem(k.Leaf).Length == 0 || Stem(leaf).Contains(Stem(k.Leaf), Oic) || Stem(k.Leaf).Contains(Stem(leaf), Oic)))
                .Select(k => $"{k.Leaf} = {k.Value}").Take(3).ToList();
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { return []; }
        static string Stem(string s) => System.Text.RegularExpressions.Regex.Replace(s, "modifier|hot_?key|key_?code|key|^i(?=[A-Z])|_|[0-9]", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    public static List<string> Lines(HotkeyPreview p)
    {
        var l = new List<string>();
        if (p.Refusal != null) return [$"{p.Mod}: {p.Label} stays on {p.FromName}. {p.Refusal}"];
        l.Add($"{p.Mod}: {p.Label}: {p.FromName} -> {p.ToName}");
        if (p.InUse.Count > 0) l.Add($"  WARNING: {p.ToName} is in use already by {string.Join("; ", p.InUse)}");
        if (p.GameUse != null) l.Add($"  WARNING: Skyrim itself uses {p.ToName} for {p.GameUse} in its default controls");
        l.Add($"  file: {p.File}{(p.Base != null && p.Base != ModName ? $" (a copy of the one in '{p.Base}')" : "")}");
        l.Add($"  {p.Key}: {p.OldValue ?? "(not set)"} -> {p.NewValue}");
        l.Add($"  it goes into the mod '{ModName}'; no other mod's file is edited{(p.ModOn ? "" : ". That mod is not on in MO2 yet: turn it on afterwards")}");
        l.AddRange(p.Notes.Select(n => "  note: " + n));
        return l;
    }

    public (HotkeyChange C, List<string> ReadBack) Apply(HotkeyPreview p, string previewedSha, byte[] bytes, HotkeyRow r, ISet<string> running, string source, DateTime now)
    {
        RefuseWhileRunning(running, "written");
        if (p.Refusal != null) throw new InvalidOperationException("nothing written: " + p.Refusal);
        if (!p.Sha.Equals(previewedSha, Oic)) throw new InvalidOperationException("nothing written: something changed since the preview; look at the new preview and apply again");
        var n = Look(p.File!);
        var (stored, _) = Hotkeys.StoredCode(r.Home, p.From, p.To);
        var c = new HotkeyChange
        {
            Id = NewId(now), When = now.ToString("s"), Setting = p.Setting, Mod = p.Mod, Label = p.Label, File = p.File!, Key = p.Key!, OldValue = p.OldValue, NewValue = p.NewValue!,
            Stored = stored!.Value, StoredBefore = p.OldValue is { } o ? Hotkeys.ParseCode(o.Trim('\'')) : Hotkeys.StoredCode(r.Home, p.From, p.From).Stored,
            From = p.From, FromName = p.FromName, To = p.To, ToName = p.ToName,
        };
        // on record before the file is written, so a stop in between leaves nothing without an undo
        Save(c);
        try { Place(n, bytes, [(c.Key, c.Stored)]); }
        catch { File.Delete(Path.Combine(SessionsDir, c.Id + ".json")); throw; }
        if (n.Ours == null)
            foreach (var gone in All().Where(x => x.Id != c.Id && x.Outcome == null && x.File.Equals(n.Rel, Oic))) { gone.Outcome = "gone: its file was moved or removed by hand"; Save(gone); }
        Remember(n, bytes);
        var e = Ledger.Make("setting", $"hotkey {c.Mod}: {c.Label} from {c.FromName} to {c.ToName} ({c.File}, {c.Key}: {c.OldValue ?? "not set"} -> {c.NewValue}) in the mod '{ModName}'",
            now, [n.Target], [n.Ours == null ? null : Sha(n.Ours)], null, source, null);
        Ledger.Append(ledgerFile, [e]);
        c.LedgerId = e.Id;
        Save(c);
        return (c, [$"{c.Key} = {HotkeyPatch.Read(n.Rel, File.ReadAllBytes(n.Target), c.Key)} in {n.Target}", "every other setting in the file is as it was"]);
    }

    /// <summary>Writes the file and reads it back from disk; a file that does not read back goes straight back to what it was.</summary>
    private static void Place(Now n, byte[] bytes, IEnumerable<(string Key, int Stored)> keys)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(n.Target)!);
        AtomicFile.WriteAllBytes(n.Target, bytes);
        var back = File.ReadAllBytes(n.Target);
        if (back.AsSpan().SequenceEqual(bytes) && keys.All(k => HotkeyPatch.Read(n.Rel, back, k.Key) is { } got && Hotkeys.ParseCode(got.Trim('\'')) == k.Stored)) return;
        if (n.Ours != null) AtomicFile.WriteAllBytes(n.Target, n.Ours); else File.Delete(n.Target);
        throw new InvalidOperationException($"nothing changed: {n.Target} did not read back as written, so Concord put the old file back");
    }

    private void Remember(Now n, byte[]? ours)
    {
        var files = Files();
        var had = files.FirstOrDefault(f => f.File.Equals(n.Rel, Oic));
        files.RemoveAll(f => f.File.Equals(n.Rel, Oic));
        // a file changed in the game keeps the base it was made from
        if (ours != null) files.Add(new HotkeyFile { File = n.Rel, Base = n.Under?.Layer, BaseSha = n.ByHand && had != null ? had.BaseSha : n.UnderBytes == null ? null : Sha(n.UnderBytes), Sha = Sha(ours), Mixed = n.ByHand });
        Json.Write(FilesFile, files);
        damaged = false;
    }

    private void Save(HotkeyChange c)
    {
        Directory.CreateDirectory(SessionsDir);
        Json.Write(Path.Combine(SessionsDir, c.Id + ".json"), c);
    }

    /// <summary>The ids sort by time: two changes within one second still get their order.</summary>
    private string NewId(DateTime now)
    {
        if (All().FirstOrDefault()?.Id is { Length: > 15 } newest && string.CompareOrdinal(newest[..15], now.ToString("yyyyMMdd-HHmmss")) >= 0 &&
            DateTime.TryParseExact(newest[..15], "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out var t)) now = t.AddSeconds(1);
        return Stamp(now);
    }

    private static string Stamp(DateTime now) => now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];

    private static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0) throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first.");
    }

    // ------------------------------------------------------------------ undo
    /// <summary>Can it be undone now. Last = it is the only change left, so the whole mod folder goes.</summary>
    public (bool Ok, string Why, bool Last) Undoable(HotkeyChange c)
    {
        if (c.Outcome != null) return (false, $"it was {c.Outcome} already", false);
        var n = Look(c.File);
        if (n.Ours == null) return (false, $"{n.Target} is gone (moved or removed by hand)", false);
        if (n.Active.LastOrDefault(x => x.Key.Equals(c.Key, Oic)) is { } later && later.Id != c.Id) return (false, $"the same key was changed again later: undo {later.Id} first", false);
        var value = HotkeyPatch.Read(n.Rel, n.Ours, c.Key);
        if (value == null || Hotkeys.ParseCode(value.Trim('\'')) != c.Stored) return (false, $"the key was changed again since, in the game or by hand (now {value ?? "gone"})", false);
        if (n.ByHand && c.StoredBefore == null) return (false, "the file was changed in the game or by hand since, and Concord does not know the old value", false);
        var last = !n.ByHand && n.Active.Count == 1 && Directory.EnumerateFiles(ModDir, "*", SearchOption.AllDirectories)
            .All(f => f.Equals(n.Target, Oic) || Path.GetFileName(f).Equals("meta.ini", Oic));
        return (true, last ? $"the last change: the mod '{ModName}' goes too" : "the old key comes back", last);
    }

    public HotkeyChange Undo(string id, ISet<string> running, string source, DateTime now)
    {
        var c = All().FirstOrDefault(x => x.Id.Equals(id, Oic)) ?? throw new InvalidOperationException($"no hotkey change {id} in this workspace ('concord hotkeys changes' lists them)");
        RefuseWhileRunning(running, "undone");
        var (ok, why, last) = Undoable(c);
        if (!ok) throw new InvalidOperationException($"hotkey change {c.Id} cannot be undone: {why}");
        var n = Look(c.File);
        var kept = Path.Combine(backupsDir, c.Id);
        Directory.CreateDirectory(kept);
        var rest = n.Active.Where(x => x.Id != c.Id).Select(x => (x.Key, x.Stored)).ToList();
        string file;
        if (last)
        {
            c.Kept = Path.Combine(kept, ModName);
            SafeMove.Folder(ModDir, c.Kept);
            file = Path.Combine(c.Kept, Path.GetRelativePath(ModDir, n.Target));
            Remember(n, null);
        }
        else if (!n.ByHand && rest.Count == 0)
        {
            c.Kept = file = Path.Combine(kept, Path.GetFileName(n.Target));
            SafeMove.File(n.Target, file);
            for (var d = Path.GetDirectoryName(n.Target)!; !d.Equals(ModDir, Oic) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d)!) Directory.Delete(d);
            Remember(n, null);
        }
        else
        {
            var before = n.Active.LastOrDefault(x => x.Id != c.Id && x.Key.Equals(c.Key, Oic))?.Stored ?? c.StoredBefore;
            byte[] bytes;
            if (n.ByHand) bytes = HotkeyPatch.Set(n.Rel, n.Ours, c.Key, before!.Value);
            else
                try { bytes = Build(n, rest); }
                catch (InvalidOperationException e) { throw new InvalidOperationException($"nothing undone: another key change in the same file no longer fits the mod's new version ({e.Message}); undo that one first"); }
            c.Kept = Path.Combine(kept, Path.GetFileName(n.Target));
            File.Copy(n.Target, c.Kept, true);
            Place(n, bytes, n.ByHand ? [(c.Key, before!.Value)] : rest.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Last().Stored)));
            Remember(n, bytes);
            file = n.Target;
        }
        var e2 = Ledger.Make("revert", $"undo hotkey change {c.Id}: {c.Mod}: {c.Label} back from {c.ToName} to {c.FromName}{(last ? $"; the mod '{ModName}' moved out of MO2's mods" : "")}",
            now, [file], [Sha(n.Ours!)], "undo of a Concord hotkey change", source, c.Kept);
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
        var overridden = Overridden();
        foreach (var f in Files())
        {
            var first = All().FirstOrDefault(c => c.Outcome == null && c.File.Equals(f.File, Oic));
            var n = Look(f.File);
            if (!n.BaseNew || first == null) continue;
            var keys = n.Active.GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase).Select(g => $"{g.Last().Label} ({g.Last().ToName})").ToList();
            var mod = n.Under?.Layer ?? f.Base ?? "?";
            if (overridden.FirstOrDefault(o => o.File.Equals(f.File, Oic)).Why is { } wins) { list.Add(new(f.File, mod, keys, false, wins)); continue; }
            if (n.ByHand) { list.Add(new(f.File, mod, keys, false, $"The mod's file and Concord's copy have both changed. {HandAdvice(n)}")); continue; }
            if (n.UnderBytes == null && f.BaseSha != null) { list.Add(new(f.File, mod, keys, false, "The mod no longer has this file, or it is off. Undo the key changes in it if you removed the mod.")); continue; }
            try { Build(n, n.Active.Select(c => (c.Key, c.Stored))); list.Add(new(f.File, mod, keys, true, "The mod has a new version of this file. Concord's copy hides it until it is brought up to date.")); }
            catch (InvalidOperationException e) { list.Add(new(f.File, mod, keys, false, $"The new version does not fit the key change: {e.Message}. Undo the change, then set the key in the new version.")); }
        }
        return list;
    }

    /// <summary>Makes every stale file again from the mod's new version, with the same key changes; the old copy is kept.</summary>
    public (List<string> Files, string? LedgerId) Reapply(ISet<string> running, string source, DateTime now)
    {
        RefuseWhileRunning(running, "written");
        var id = NewId(now);
        var done = new List<(string Target, string? Old, string Mod)>();
        string? stopped = null;
        foreach (var s in Stale().Where(s => s.CanReapply))
        {
            var n = Look(s.File);
            var keys = n.Active.GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Last().Stored)).ToList();
            var kept = Path.Combine(backupsDir, id, s.File.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                File.Copy(n.Target, kept, true);
                var bytes = Build(n, keys);
                Place(n, bytes, keys);
                Remember(n, bytes);
            }
            catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException) { stopped = $"{n.Target} was not made again: {x.Message}"; break; }
            done.Add((n.Target, Sha(n.Ours!), s.Mod));
        }
        if (done.Count == 0) return stopped == null ? ([], null) : throw new InvalidOperationException(stopped);
        var e = Ledger.Make("setting", $"hotkey changes put into the new version of {string.Join(", ", done.Select(d => d.Mod).Distinct())} ({done.Count} file(s) in '{ModName}')",
            now, done.Select(d => d.Target).ToList(), done.Select(d => d.Old).ToList(), "a mod update shipped a new settings file", source, Path.Combine(backupsDir, id));
        Ledger.Append(ledgerFile, [e]);
        if (stopped != null) throw new InvalidOperationException($"{stopped} ({done.Count} other file(s) are done, ledger entry {e.Id}). Close the program that uses it, then run this again");
        return (done.Select(d => d.Target).ToList(), e.Id);
    }
}
