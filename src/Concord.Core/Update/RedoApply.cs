using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Concord.Core.Deliver;
using Concord.Core.Extract;
using Concord.Core.Formats;
using Concord.Core.Verify;

namespace Concord.Core.Update;

/// <summary>One value a redo record sets again: a config key (Kind "key": the key path as 'concord keys' shows it, INI
/// "Section.key") or a plugin's game setting / global (Kind "gmst" / "glob": its EditorID).</summary>
public sealed class RedoSet
{
    public string Kind { get; set; } = "key";
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>One record in a redo apply plan. Action: write (a config file patched in place, after a backup) | patch (GLOB /
/// GMST values into a NEW patch plugin through houseCARL) | same (the file already holds every value: nothing to do) |
/// manual (left to the user, Why says why: free text, a file not there, a key the patcher cannot place, ...).</summary>
public sealed class RedoItem
{
    public string Id { get; set; } = "";
    public string Mod { get; set; } = "";
    public string File { get; set; } = "";
    public string Path { get; set; } = "";
    public string State { get; set; } = "";
    public string Action { get; set; } = "manual";
    public List<RedoSet> Sets { get; set; } = [];
    /// <summary>The file's sha256 now, and (write) the sha256 it will have.</summary>
    public string? Before { get; set; }
    public string? After { get; set; }
    /// <summary>The change in plain lines: "-" / "+" lines of a config file, "GLOB X: 1 -> 5" for a plugin value.</summary>
    public List<string> Diff { get; set; } = [];
    /// <summary>patch: houseCARL's ops (formid, field_path Data, value).</summary>
    public JsonArray? Ops { get; set; }
    public string? Why { get; set; }
    /// <summary>Which copy of the file the game reads (VirtualData), when it is not this mod's.</summary>
    public string? Winner { get; set; }
    /// <summary>The patched text (not saved: --yes makes it again and compares the sha256).</summary>
    [JsonIgnore] public byte[]? Bytes { get; set; }
}

public sealed class RedoPlan
{
    public string Taken { get; set; } = "";
    public List<RedoItem> Items { get; set; } = [];
    public int Applied { get; set; }
    public List<string> Notes { get; set; } = [];
    public int Writes => Items.Count(i => i.Action is "write" or "patch");
}

/// <summary>One file a redo apply wrote (or the patch it made), with what undo needs.</summary>
public sealed class RedoWritten
{
    public string Id { get; set; } = "";
    public string Path { get; set; } = "";
    public string? Backup { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }
    public string? LedgerId { get; set; }
    /// <summary>The record as it was before the apply changed its sha256 fields (undo puts it back).</summary>
    public RedoEdit? Was { get; set; }
    /// <summary>Undo put this file back already (an undo that stopped half way goes on from here).</summary>
    public bool Back { get; set; }
}

public sealed class RedoSession
{
    public string Id { get; set; } = "";
    public string When { get; set; } = "";
    public List<RedoWritten> Files { get; set; } = [];
    /// <summary>The patch plugin's mod folder and plugin (GLOB / GMST values), its sha256 and the records it redid.</summary>
    public string? PatchDir { get; set; }
    public string? PatchPlugin { get; set; }
    public string? PatchSha { get; set; }
    public string? PatchLedgerId { get; set; }
    public List<RedoWritten> PatchRecords { get; set; } = [];
    public bool PatchBack { get; set; }
    public List<string> Failed { get; set; } = [];
    public string? Outcome { get; set; }
    /// <summary>The Concord process at work on it, on record before anything is written and gone when it was done: still
    /// there later, it was stopped half way.</summary>
    public int? Writing { get; set; }
}

/// <summary>`concord redo apply`: the hand edits an update lost, written again from their redo records (DESIGN §51 writing
/// half, item 1). A record is writable when its values are known exactly: structured sets (redo add --set), or a change
/// whose whole text is one "KEY = VALUE" / "KEY: OLD -> NEW" ("GLOB X = 5", "GMST fX = 1.5" for a plugin). Config files
/// (INI / TOML / JSON / YAML) are patched key by key with ConfigPatcher (verified against the extraction parser); GLOB /
/// GMST values go into a NEW patch plugin through houseCARL, never into the mod's plugin. Everything else is listed as a
/// manual step, not guessed.</summary>
public static class RedoApply
{
    public const string PatchName = "Concord Redo";

    public static string PlanFile(string stateDir) => System.IO.Path.Combine(stateDir, "redo-apply.json");
    /// <summary>Why an apply cannot be taken back from this workspace (Workspace.Elsewhere); null = it can.</summary>
    public static string? Far(string stateDir, RedoSession s) =>
        s.Files.Select(f => f.Path).Append(s.PatchDir).Select(p => Work.Workspace.Elsewhere(stateDir, p, otherMo2Only: true)).FirstOrDefault(x => x != null);

    public static string SessionsDir(string stateDir) => System.IO.Path.Combine(stateDir, "redo-changes");

    private static readonly string[] ConfigExts = ["ini", "toml", "json", "yaml", "yml"];

    public static bool IsPluginFile(string file) => EspHeader.IsPlugin(file);

    // "[Section] key = value", "key=old -> new", "GLOB MyGlobal = 5", "Section.key: 0 -> 1"
    private static readonly Regex OneSet = new(
        @"^\s*(?:(?<kind>GLOB|GMST)\s+)?(?:\[(?<sec>[^\]\r\n]+)\]\s*)?(?<key>[A-Za-z0-9_][\w.\[\]\-]*)\s*(?:=|:)\s*(?:(?<old>[^\r\n]*?)\s*(?:->|→)\s*)?(?<val>[^\r\n]*?)\s*$",
        RegexOptions.IgnoreCase);

    /// <summary>The sets a change text gives when it is exactly one KEY = VALUE (or KEY: OLD -> NEW); null when it is free
    /// text. A value holding another arrow or nothing is free text.</summary>
    public static RedoSet? ParseChange(string change)
    {
        if (change.Contains('\n')) return null;
        var m = OneSet.Match(change);
        if (!m.Success) return null;
        var val = m.Groups["val"].Value.Trim();
        if (val.Length == 0 || val.Contains("->") || val.Contains('→')) return null;
        var key = (m.Groups["sec"].Success ? m.Groups["sec"].Value.Trim() + "." : "") + m.Groups["key"].Value;
        var kind = m.Groups["kind"].Success ? m.Groups["kind"].Value.ToLowerInvariant() : "key";
        return new RedoSet { Kind = kind, Key = key, Value = val };
    }

    /// <summary>--set "K=V;K2=V2" -> sets (Kind decided against the file later).</summary>
    public static List<RedoSet> ParseSets(string text)
    {
        var list = new List<RedoSet>();
        foreach (var part in text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) throw new InvalidOperationException($"--set: '{part}' is not KEY=VALUE");
            var key = part[..eq].Trim();
            var kind = "key";
            if (Regex.Match(key, @"^(GLOB|GMST)\s+(.+)$", RegexOptions.IgnoreCase) is { Success: true } k) { kind = k.Groups[1].Value.ToLowerInvariant(); key = k.Groups[2].Value.Trim(); }
            list.Add(new RedoSet { Kind = kind, Key = key, Value = part[(eq + 1)..].Trim() });
        }
        if (list.Count == 0) throw new InvalidOperationException("--set: no KEY=VALUE given");
        return list;
    }

    /// <summary>The config key a set names in this text: the key itself, or the one key ending in ".KEY" (an INI key
    /// written without its section). Null with why when the file has none or several.</summary>
    public static string? ResolveKey(string ext, string text, string key, out string? why)
    {
        why = null;
        var keys = ConfigExtractor.Keys(ext, text, lists: false).Select(k => k.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var exact = keys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        var tail = keys.Where(k => k.EndsWith("." + key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (tail.Count == 1) return tail[0];
        if (tail.Count > 1) { why = $"'{key}' is in {tail.Count} sections ({string.Join(", ", tail.Take(4))}): name the section"; return null; }
        // a key the file lacks: INI / TOML can add it when it names its section ("Section.key")
        if (key.Contains('.') && ext is "ini" or "toml") return key;
        why = $"the file has no key '{key}'";
        return null;
    }

    /// <summary>A plugin's GMST / GLOB forms by EditorID, with houseCARL's FormID text ("XXXXXX:Master.esp").</summary>
    public static Dictionary<string, (GameForm Form, string FormId)> PluginForms(string path)
    {
        var masters = EspHeader.Read(path).Masters;
        var self = System.IO.Path.GetFileName(path);
        var d = new Dictionary<string, (GameForm, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in EspGameForms.Read(path))
        {
            var idx = (int)(f.FormId >> 24);
            d[f.EditorId] = (f, $"{f.FormId & 0xFFFFFF:X6}:{(idx < masters.Count ? masters[idx] : self)}");
        }
        return d;
    }

    /// <summary>A value as houseCARL's Data field takes it: a bool GMST as true / false, the rest as written.</summary>
    public static string HcValue(GameForm f, string value) =>
        f.Kind == "gmst" && f.Type == "b" ? (value.Trim().ToLowerInvariant() is "1" or "true" or "on" or "yes" ? "true" : "false") : value.Trim();

    /// <summary>A value as EspGameForms reads it back (a bool as 1 / 0).</summary>
    public static string AsRead(string value) => value.Trim().ToLowerInvariant() switch { "true" => "1", "false" => "0", var v => v };

    public static string Sha(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>The plan. winnerOf: the layer whose copy of a mod-relative file the game reads (VirtualData), null when it
    /// cannot tell; throws when it cannot resolve at all. overwriteOk: write even when MO2's overwrite folder wins.</summary>
    public static RedoPlan Plan(RedoFile data, string modsDir, IReadOnlyCollection<string>? only, Func<string, string?>? winnerOf,
        bool overwriteOk, DateTime now)
    {
        var plan = new RedoPlan { Taken = now.ToString("s") };
        // two records on one file: the second is planned on the first one's result, so they are written in turn
        var planned = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in RedoRecords.CheckAll(data, modsDir, only))
        {
            if (s.State == "applied") { plan.Applied++; continue; }
            var e = s.Edit;
            var it = new RedoItem { Id = e.Id, Mod = e.Mod, File = e.File, Path = s.Path, State = s.State, Before = s.Now };
            plan.Items.Add(it);
            if (e.File.Length == 0) { it.Why = "no file recorded (an imported note): do it by hand as its record says"; continue; }
            if (s.State == "gone") { it.Why = (e.Patch != null ? "the plugin " : "the file ") + "is not there (renamed, moved or the mod removed): look at it by hand"; continue; }
            var sets = e.Sets is { Count: > 0 } ? e.Sets.Select(x => new RedoSet { Kind = x.Kind, Key = x.Key, Value = x.Value }).ToList()
                : ParseChange(e.Change) is { } one ? [one] : null;
            if (sets == null) { it.Why = "the change is free text, not one KEY = VALUE: do it by hand as its record says (redo add --set records it exactly)"; continue; }
            it.Sets = sets;
            var ext = System.IO.Path.GetExtension(e.File).ToLowerInvariant().TrimStart('.');
            if (!System.IO.Path.IsPathRooted(e.File) && winnerOf != null)
            {
                var w = winnerOf(e.File);
                if (w == Vfs.VirtualData.OverwriteLayer && !overwriteOk)
                {
                    it.Why = "MO2's overwrite folder holds a copy of this file that the game reads instead: look at that copy (--overwrite writes the mod's file anyway)";
                    continue;
                }
                if (w != null && !w.Equals(e.Mod, StringComparison.OrdinalIgnoreCase)) it.Winner = w;
            }
            try
            {
                if (IsPluginFile(e.File)) PlanPlugin(it, s.Path);
                else if (ConfigExts.Contains(ext)) PlanConfig(it, s.Path, ext, planned);
                else it.Why = $"a .{ext} file: only INI / TOML / JSON / YAML keys and plugin GLOB / GMST values are written; do it by hand";
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or FormatException)
            {
                it.Action = "manual";
                it.Why = "cannot read the file: " + x.Message;
            }
        }
        return plan;
    }

    private static void PlanConfig(RedoItem it, string path, string ext, Dictionary<string, byte[]> planned)
    {
        if (it.Sets.FirstOrDefault(x => x.Kind != "key") is { } bad) { it.Why = $"{bad.Kind.ToUpperInvariant()} {bad.Key} names a plugin record, but the file is a .{ext}"; return; }
        var bytes = planned.TryGetValue(path, out var earlier) ? earlier : File.ReadAllBytes(SkyrimNet.SnFiles.Openable(path));
        it.Before = Sha(bytes);
        var text = Util.LiveFile.Decode(bytes, out var encoding);
        if (!bytes.AsSpan().SequenceEqual(Util.LiveFile.Encode(text, encoding, [])))
        { it.Why = "the file's text is damaged: writing it would change other letters in it; do it by hand"; return; }
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? Now(string? key) => ConfigExtractor.Keys(ext, text, lists: false).LastOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;
        foreach (var set in it.Sets)
        {
            var key = ResolveKey(ext, text, set.Key, out var why);
            if (Secrets.WhyNot(key ?? set.Key, set.Value, Now(key)) is { } not) { it.Why = not; HideSets(it); return; }
            if (key == null) { it.Why = why + ": do it by hand"; return; }
            set.Key = key;
            changes[key] = set.Value;
        }
        var r = ConfigPatcher.Patch(ext, text, changes);
        if (r.Problems.Count > 0) { it.Why = "the patch does not check out: " + string.Join("; ", r.Problems.Take(3)) + " - do it by hand"; return; }
        if (r.Text == text) { it.Action = "same"; it.Why = "the file holds these values already: nothing to write ('redo add' again records its sha256)"; return; }
        if (Util.LiveFile.Encode(r.Text, encoding, changes.Select(c => c.Key + c.Value)) is not { } encoded)
        { it.Why = "the file is in an old Windows encoding and the value has letters Concord cannot safely write there: do it by hand"; return; }
        it.Bytes = encoded;
        it.After = Sha(it.Bytes);
        planned[path] = it.Bytes;
        string[] secrets = [.. ConfigExtractor.SecretsIn(ext, text), .. ConfigExtractor.SecretsIn(ext, r.Text)];
        it.Diff = Diff(text, r.Text).Select(l => Secrets.Hide(l, secrets)).ToList();
        it.Action = "write";
    }

    /// <summary>A refused item is still listed, with no password in it.</summary>
    private static void HideSets(RedoItem it)
    {
        foreach (var s in it.Sets.Where(s => Secrets.WhyNot(s.Key, s.Value) != null)) s.Value = Secrets.Mask;
    }

    private static void PlanPlugin(RedoItem it, string path)
    {
        var forms = PluginForms(path);
        var ops = new JsonArray();
        foreach (var set in it.Sets)
        {
            if (Secrets.WhyNot(set.Key, set.Value) is { } not) { it.Why = not; HideSets(it); return; }
            if (!forms.TryGetValue(set.Key, out var f)) { it.Why = $"{System.IO.Path.GetFileName(path)} has no game setting or global '{set.Key}': do it by hand"; return; }
            if (set.Kind != "key" && set.Kind != f.Form.Kind) { it.Why = $"'{set.Key}' is a {f.Form.Kind.ToUpperInvariant()}, not a {set.Kind.ToUpperInvariant()}: check the record"; return; }
            if (f.Form.Kind == "gmst" && f.Form.Type == "s") { it.Why = $"'{set.Key}' is a text game setting: do it by hand"; return; }
            if (f.Form.Type != "s" && !double.TryParse(set.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && !(f.Form.Type == "b" && bool.TryParse(set.Value, out _)))
            { it.Why = $"'{set.Value}' is not a number for {set.Key}: do it by hand"; return; }
            set.Kind = f.Form.Kind;
            if (ConfigPatcher.Equivalent(f.Form.Value, AsRead(set.Value))) continue;
            it.Diff.Add($"{f.Form.Kind.ToUpperInvariant()} {f.Form.EditorId} ({f.FormId}): {f.Form.Value} -> {set.Value}");
            ops.Add(new JsonObject { ["formid"] = f.FormId, ["field_path"] = "Data", ["value"] = HcValue(f.Form, set.Value) });
        }
        if (ops.Count == 0) { it.Action = "same"; it.Why = "the plugin holds these values already: nothing to write"; return; }
        it.Ops = ops;
        it.Action = "patch";
    }

    /// <summary>A short line diff: the changed lines with two lines of context around each hunk.</summary>
    public static List<string> Diff(string a, string b)
    {
        var x = a.Replace("\r\n", "\n").Split('\n');
        var y = b.Replace("\r\n", "\n").Split('\n');
        int pre = 0;
        while (pre < x.Length && pre < y.Length && x[pre] == y[pre]) pre++;
        int suf = 0;
        while (suf < x.Length - pre && suf < y.Length - pre && x[^(suf + 1)] == y[^(suf + 1)]) suf++;
        var xm = x[pre..(x.Length - suf)];
        var ym = y[pre..(y.Length - suf)];
        var ops = new List<(char Op, string Line)>();
        if ((long)xm.Length * ym.Length <= 4_000_000)
        {
            var l = new int[xm.Length + 1, ym.Length + 1];
            for (var i = xm.Length - 1; i >= 0; i--)
                for (var j = ym.Length - 1; j >= 0; j--)
                    l[i, j] = xm[i] == ym[j] ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
            int p = 0, q = 0;
            while (p < xm.Length || q < ym.Length)
            {
                if (p < xm.Length && q < ym.Length && xm[p] == ym[q]) { ops.Add((' ', xm[p])); p++; q++; }
                else if (p < xm.Length && (q == ym.Length || l[p + 1, q] >= l[p, q + 1])) ops.Add(('-', xm[p++]));
                else ops.Add(('+', ym[q++]));
            }
        }
        else { ops.AddRange(xm.Select(s => ('-', s))); ops.AddRange(ym.Select(s => ('+', s))); }
        var all = x[..pre].Select(s => (' ', s)).Concat(ops).Concat(x[(x.Length - suf)..].Select(s => (' ', s))).ToList();
        var keep = new bool[all.Count];
        for (var i = 0; i < all.Count; i++)
            if (all[i].Item1 != ' ')
                for (var k = Math.Max(0, i - 2); k <= Math.Min(all.Count - 1, i + 2); k++) keep[k] = true;
        var lines = new List<string>();
        for (var i = 0; i < all.Count; i++)
        {
            if (!keep[i]) continue;
            if (i > 0 && !keep[i - 1] && lines.Count > 0) lines.Add("  ...");
            lines.Add($"{all[i].Item1} {all[i].Item2}");
        }
        return lines;
    }

    /// <summary>What --yes compares with the saved preview: the writable items, their file now, the result and the ops.</summary>
    public static string Fingerprint(RedoPlan p) => string.Join("\n", p.Items.Where(i => i.Action is "write" or "patch")
        .Select(i => $"{i.Id}|{i.Path}|{i.Before}|{i.After}|{i.Ops?.ToJsonString()}"));

    /// <summary>Refuses while the game or MO2 runs: the files are in MO2's mods, and MO2 does not see a mod folder made
    /// beside it.</summary>
    public static void RefuseWhileRunning(ISet<string> running, string what)
    {
        var busy = Mo2Change.Game.Append("ModOrganizer").Where(running.Contains).ToList();
        if (busy.Count > 0)
            throw new InvalidOperationException($"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first " +
                                                "(the files are in MO2's mods; MO2 does not see a mod folder made while it runs)");
    }

    /// <summary>Writes the plan: per config file a backup (keptRoot\&lt;session&gt;\&lt;record&gt;\&lt;mod&gt;\&lt;file&gt;), the write, a
    /// read-back (the bytes as planned, every set's key holding its value; else the backup goes back and the file is
    /// listed as failed), a ledger entry (kind setting) and the record's sha256 updated (Sha256 = the file now, StockSha256
    /// = the file as the update left it). The session is saved before each write and after it, so a stop half way can still be
    /// undone; a file that cannot be written is put back and listed as failed, and the others go on. The GLOB / GMST values go into ONE new patch plugin through houseCARL
    /// (apply: patch name, ops -> reply), found as the new mod folder in modsDir, read back with EspGameForms (else the
    /// folder moves out again), ledger kind patch; the record keeps the patch path and sha256.</summary>
    public static RedoSession Apply(RedoPlan plan, RedoFile data, string modsDir, string stateDir, string ledgerFile, string keptRoot,
        ISet<string> running, Func<string, JsonArray, string>? apply, string source, DateTime now)
    {
        RefuseWhileRunning(running, "written");
        if (plan.Writes == 0) throw new InvalidOperationException("nothing to write: no lost edit in the plan can be written (the manual steps are listed)");
        var s = new RedoSession { Id = now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4], When = now.ToString("s"), Writing = Environment.ProcessId };
        // one stopped before anything was written: what this one writes is not that one's
        foreach (var old in Changes(stateDir).Where(o => o.Writing != null && o.Outcome == null && !Directory.Exists(o.PatchDir) &&
                                                         o.Files.All(f => File.Exists(f.Path) && RedoRecords.Sha256(f.Path) == f.Before)))
        {
            (old.Outcome, old.Writing) = (LinkFix.NeverWritten, null);
            SaveSession(stateDir, old);
        }
        var today = now.ToString("yyyy-MM-dd");
        foreach (var it in plan.Items.Where(i => i.Action == "write"))
        {
            var e = data.Edits.First(x => x.Id == it.Id);
            var now0 = RedoRecords.Sha256(it.Path);
            if (now0 != it.Before) { s.Failed.Add($"{it.Id} {it.File}: changed since the preview, not written"); continue; }
            if (Work.Workspace.Elsewhere(stateDir, it.Path, otherMo2Only: true) is { } far) { s.Failed.Add($"{it.Id} {it.File}: {far}, not written"); continue; }
            var backup = System.IO.Path.Combine(keptRoot, s.Id, Safe(it.Id), Safe(it.Mod), it.File.Replace('/', System.IO.Path.DirectorySeparatorChar));
            var w = new RedoWritten { Id = e.Id, Path = it.Path, Backup = backup, Before = it.Before, After = it.After, Was = Util.Json.Clone(e) };
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(backup)!);
                Util.AtomicFile.Copy(it.Path, backup);
                s.Files.Add(w);
                SaveSession(stateDir, s);
                Util.AtomicFile.WriteAllBytes(it.Path, it.Bytes!);
                if (ReadBack(it) is { } bad) throw new InvalidDataException($"the read-back failed: {bad}");
                var entry = Ledger.Make("setting", $"redo {e.Id}: {e.Mod}\\{e.File} - {string.Join(", ", it.Sets.Select(x => $"{x.Key} = {x.Value}"))} again (an update had undone it)",
                    now, [it.Path], [it.Before], e.Why ?? "a hand edit an update undid (concord redo apply)", source, backup);
                Ledger.Append(ledgerFile, [entry]);
                w.LedgerId = entry.Id;
                SaveSession(stateDir, s);
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                var why = $"{it.Id} {it.File}: {First(x.Message)}";
                if (PutBack(w) is { } stuck) s.Failed.Add($"{why}. The old file could not be put back ({stuck}); its backup is {backup}");
                else { s.Files.Remove(w); s.Failed.Add($"{why}. The file is as it was"); }
                continue;
            }
            e.StockSha256 = it.Before;
            e.Sha256 = it.After;
            e.Sets = it.Sets;
            e.Redone = today;
        }
        // records on one file: each holds the file as it is now, and the stock as the update left it
        foreach (var g in s.Files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            foreach (var w in g)
                if (data.Edits.FirstOrDefault(x => x.Id == w.Id) is { } e2) { e2.Sha256 = g.Last().After; e2.StockSha256 = g.First().Before; }
        var patches = plan.Items.Where(i => i.Action == "patch").ToList();
        if (patches.Count > 0)
        {
            if (apply == null) s.Failed.AddRange(patches.Select(i => $"{i.Id} {i.File}: houseCARL is not reachable, the GLOB / GMST values are not written"));
            else
                try { WritePatch(s, patches, data, modsDir, stateDir, ledgerFile, keptRoot, apply, source, now, today); }
                catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException)
                { s.Failed.AddRange(patches.Select(i => $"{i.Id} {i.File}: {First(x.Message)}")); }
        }
        s.Writing = null;
        if (s.Files.Count > 0 || s.PatchDir != null) SaveSession(stateDir, s);
        else if (Directory.Exists(SessionsDir(stateDir))) File.Delete(System.IO.Path.Combine(SessionsDir(stateDir), s.Id + ".json"));
        return s;
    }

    private static void SaveSession(string stateDir, RedoSession s)
    {
        Directory.CreateDirectory(SessionsDir(stateDir));
        Util.Json.Write(System.IO.Path.Combine(SessionsDir(stateDir), s.Id + ".json"), s);
    }

    /// <summary>Puts the backup back unless the file is as it was already; null when it is, else why not.</summary>
    private static string? PutBack(RedoWritten w)
    {
        try
        {
            if (RedoRecords.Sha256(w.Path) != w.Before) Util.AtomicFile.Copy(w.Backup!, w.Path);
            return null;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return First(x.Message); }
    }

    /// <summary>The file on disk as planned: its sha256, and every set's key holding its value as the extraction reads it.</summary>
    private static string? ReadBack(RedoItem it)
    {
        var sha = RedoRecords.Sha256(it.Path);
        if (sha != it.After) return "the file is not the bytes written";
        var keys = ConfigExtractor.Keys(System.IO.Path.GetExtension(it.Path), ExtractContext.ReadText(it.Path), lists: false)
            .GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        foreach (var set in it.Sets)
            if (!keys.TryGetValue(set.Key, out var v) || !ConfigPatcher.Equivalent(v, set.Value)) return $"'{set.Key}' reads '{v ?? "(missing)"}', not '{set.Value}'";
        return null;
    }

    private static void WritePatch(RedoSession s, List<RedoItem> items, RedoFile data, string modsDir, string stateDir, string ledgerFile, string keptRoot,
        Func<string, JsonArray, string> apply, string source, DateTime now, string today)
    {
        var before = Directory.Exists(modsDir) ? Directory.GetDirectories(modsDir).Select(System.IO.Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        var ops = new JsonArray(items.SelectMany(i => i.Ops!.Select(o => o!.DeepClone())).ToArray());
        // on record before houseCARL writes, under the name its folder gets; an older patch of that name is not this one
        if (!before.Contains("houseCARL - " + PatchName))
        {
            (s.PatchDir, s.PatchPlugin) = (System.IO.Path.Combine(modsDir, "houseCARL - " + PatchName), PatchName + ".esp");
            SaveSession(stateDir, s);
        }
        string reply;
        try { reply = apply(PatchName, ops); }
        finally { if (s.PatchDir != null && !Directory.Exists(s.PatchDir)) s.PatchDir = s.PatchPlugin = null; }
        var made = (Directory.Exists(modsDir) ? Directory.GetDirectories(modsDir) : []).Where(d => !before.Contains(System.IO.Path.GetFileName(d)))
            .Select(d => (Dir: d, Plugin: Directory.GetFiles(d, "*.esp").FirstOrDefault())).Where(x => x.Plugin != null).ToList();
        if (made.Count != 1)
            throw new InvalidOperationException($"houseCARL answered but Concord cannot tell which mod folder it wrote ({made.Count} new folders with a plugin): {First(reply)}");
        var (dir, plugin) = made[0];
        s.PatchDir = dir;
        s.PatchPlugin = System.IO.Path.GetFileName(plugin);
        s.PatchSha = Ledger.Sha256(plugin!);
        SaveSession(stateDir, s);
        // read back: every value as the patch now holds it
        string? bad = null;
        try
        {
            var got = EspGameForms.Read(plugin!).ToDictionary(f => f.EditorId, StringComparer.OrdinalIgnoreCase);
            foreach (var set in items.SelectMany(i => i.Sets))
            {
                var want = AsRead(set.Value);
                if (!got.TryGetValue(set.Key, out var f)) { bad = $"{set.Key} is not in the patch"; break; }
                if (!ConfigPatcher.Equivalent(f.Value, want)) { bad = $"{set.Key} reads {f.Value} in the patch, not {set.Value}"; break; }
            }
        }
        catch (Exception x) when (x is IOException or InvalidDataException) { bad = "the patch cannot be read: " + x.Message; }
        if (bad != null)
        {
            var kept = System.IO.Path.Combine(keptRoot, s.Id, System.IO.Path.GetFileName(dir));
            Util.SafeMove.Folder(dir, kept);
            s.PatchDir = s.PatchPlugin = null;
            throw new InvalidOperationException($"houseCARL wrote {System.IO.Path.GetFileName(plugin)}, but its read-back does not hold the values ({bad}); the folder is out of MO2's mods again, kept in {kept}");
        }
        var entry = Ledger.Make("patch", $"redo {string.Join(", ", items.Select(i => i.Id))}: {s.PatchPlugin} in the new mod folder '{System.IO.Path.GetFileName(dir)}' " +
                                         $"sets {string.Join(", ", items.SelectMany(i => i.Sets).Select(x => $"{x.Kind.ToUpperInvariant()} {x.Key} = {x.Value}"))} again; not on in MO2 yet",
            now, [plugin!], [null], "hand edits an update undid (concord redo apply)", source, null);
        Ledger.Append(ledgerFile, [entry]);
        s.PatchLedgerId = entry.Id;
        foreach (var it in items)
        {
            var e = data.Edits.First(x => x.Id == it.Id);
            var was = Util.Json.Clone(e);
            e.Sha256 = it.Before;
            e.StockSha256 = it.Before;
            e.Sets = it.Sets;
            e.Patch = plugin;
            e.PatchSha256 = s.PatchSha;
            e.Redone = today;
            s.PatchRecords.Add(new RedoWritten { Id = e.Id, Path = it.Path, Before = it.Before, After = it.Before, Was = was });
        }
    }

    /// <summary>What a stop left half done of this apply, in plain words; null when nothing is.</summary>
    public static string? HalfDone(RedoSession s) => s.Writing != null && s.Outcome == null && (s.Files.Count > 0 || Directory.Exists(s.PatchDir))
        ? "Concord was stopped while it put your lost edits back. Some of them may be in place, others not"
        : null;

    public static string FileOf(string stateDir, string id) => System.IO.Path.Combine(SessionsDir(stateDir), id + ".json");

    public static List<RedoSession> Changes(string stateDir)
    {
        var dir = SessionsDir(stateDir);
        if (!Directory.Exists(dir)) return [];
        var list = new List<RedoSession>();
        foreach (var f in Directory.GetFiles(dir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
            try { if (Util.Json.Read<RedoSession>(f) is { } s) list.Add(s); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        return list;
    }

    /// <summary>Takes an apply back: each file Concord wrote that still holds its bytes gets its backup back (one that
    /// changed since is left as it is and named), the patch folder moves into keptRoot\&lt;id&gt; (nothing deleted), the
    /// records get their earlier sha256 fields back, a ledger entry (kind revert) per file.</summary>
    public static (RedoSession Session, List<string> Done, List<string> Left) Undo(string stateDir, RedoFile data, string keptRoot, string ledgerFile,
        string id, ISet<string> running, string source, DateTime now)
    {
        var file = System.IO.Path.Combine(SessionsDir(stateDir), id + ".json");
        var s = File.Exists(file) ? Util.Json.Read<RedoSession>(file) : null;
        if (s == null) throw new InvalidOperationException($"no redo apply {id} in this workspace ('concord redo undo' lists them)");
        if (s.Outcome != null) throw new InvalidOperationException($"redo apply {id} was {s.Outcome} already");
        if (Far(stateDir, s) is { } far)
            throw new InvalidOperationException($"redo apply {id} cannot be undone: {far}");
        RefuseWhileRunning(running, "undone");
        var done = new List<string>();
        var left = new List<string>();
        void Restore(RedoWritten w)
        {
            if (w.Was == null) return;
            var i = data.Edits.FindIndex(x => x.Id == w.Id);
            if (i >= 0) data.Edits[i] = w.Was;
        }
        var stuckAt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // could not be put back now: the undo stays open for a second run
        // the last write first: two records on one file come back in turn
        foreach (var w in Enumerable.Reverse(s.Files))
        {
            if (w.Back) { Restore(w); continue; }
            if (stuckAt.Contains(w.Path)) continue;
            var sha = RedoRecords.Sha256(w.Path);
            // the apply stopped before this write, or the file is back already
            if (sha == w.Before) { Restore(w); w.Back = true; done.Add(w.Path); continue; }
            if (sha != w.After) { left.Add($"{w.Path}: changed since Concord wrote it - left as it is (the backup is {w.Backup})"); continue; }
            if (PutBack(w) is { } stuck)
            {
                left.Add($"{w.Path}: could not be put back ({stuck}). Close the program that uses it, then run this undo again");
                stuckAt.Add(w.Path);
                continue;
            }
            Restore(w);
            w.Back = true;
            SaveSession(stateDir, s);
            Ledger.Append(ledgerFile, [Ledger.Make("revert", $"undo redo apply {id}: {w.Path} back as the update left it", now, [w.Path], [w.After], "undo of concord redo apply", source, w.Backup)]);
            done.Add(w.Path);
        }
        if (s.PatchBack) foreach (var w in s.PatchRecords) Restore(w);
        if (s.PatchDir != null && !s.PatchBack)
        {
            var plugin = System.IO.Path.Combine(s.PatchDir, s.PatchPlugin!);
            var half = s.PatchSha == null;   // stopped before Concord had read what houseCARL wrote
            if (half && !Directory.Exists(s.PatchDir)) s.PatchBack = true;
            else if (!half && !File.Exists(plugin)) left.Add($"{plugin}: gone already");
            else if (!half && Ledger.Sha256(plugin) != s.PatchSha) left.Add($"{plugin}: changed since it was written - remove its mod folder by hand");
            else
            {
                var kept = System.IO.Path.Combine(keptRoot, s.Id, System.IO.Path.GetFileName(s.PatchDir));
                try
                {
                    Util.SafeMove.Folder(s.PatchDir, kept);
                    s.PatchBack = true;
                }
                catch (IOException x)
                {
                    left.Add($"{plugin}: {x.Message}. Then run this undo again");
                    stuckAt.Add(plugin);
                }
                if (s.PatchBack)
                {
                    foreach (var w in s.PatchRecords) Restore(w);
                    Ledger.Append(ledgerFile, [Ledger.Make("revert", $"undo redo apply {id}: the mod folder '{System.IO.Path.GetFileName(s.PatchDir)}' ({s.PatchPlugin}) moved out of MO2's mods into {kept}",
                        now, [System.IO.Path.Combine(kept, s.PatchPlugin!)], [s.PatchSha], "undo of concord redo apply", source, kept)]);
                    done.Add(plugin);
                }
            }
        }
        s.Outcome = stuckAt.Count > 0 ? null : left.Count == 0 ? $"undone {now:s}" : $"partly undone {now:s}";
        if (s.Outcome != null) s.Writing = null;
        Util.Json.Write(file, s);
        return (s, done, left);
    }

    public static string ActionWords(string action) => action switch
    {
        "write" => "write in place (backup first)", "patch" => "into a new patch plugin", "same" => "in place already", _ => "by hand",
    };

    public static string Summary(RedoPlan p)
    {
        var w = p.Items.Count(i => i.Action == "write");
        var pa = p.Items.Count(i => i.Action == "patch");
        var m = p.Items.Count(i => i.Action == "manual");
        var same = p.Items.Count(i => i.Action == "same");
        if (p.Items.Count == 0) return $"redo apply: nothing lost ({p.Applied} edit(s) still applied)";
        return $"redo apply: {w} file(s) to write, {pa} record(s) into a new patch plugin, {m} by hand" + (same > 0 ? $", {same} already in place" : "") + $"; {p.Applied} still applied";
    }

    public static string Render(RedoPlan p, RedoSession? s)
    {
        var sb = new StringBuilder("# Redo lost edits\n\n");
        sb.AppendLine(s == null
            ? "Preview: nothing has changed yet. Each config file below is written in place after a backup and read back; GLOB / GMST values go into ONE new patch plugin (the mod's own plugin is not touched). Run `concord redo apply --yes` to write exactly this.\n"
            : $"Written (redo apply {s.Id}): {s.Files.Count} file(s){(s.PatchPlugin != null ? $", the patch {s.PatchPlugin} (turn it on in MO2)" : "")}. Undo: concord redo undo {s.Id} --yes\n");
        sb.AppendLine(Summary(p) + ".\n");
        foreach (var n in p.Notes) sb.AppendLine($"- Note: {n}");
        if (s != null) foreach (var f in s.Failed) sb.AppendLine($"- NOT WRITTEN: {f}");
        foreach (var it in p.Items)
        {
            sb.AppendLine($"## {it.Id} {it.Mod}: {it.File} [{it.State}] - {ActionWords(it.Action)}");
            if (it.Winner != null) sb.AppendLine($"- The game reads {it.Winner}'s copy of this file, not this mod's.");
            if (it.Why != null) sb.AppendLine($"- {it.Why}");
            if (it.Diff.Count > 0) sb.AppendLine("```diff").AppendLine(string.Join("\n", it.Diff)).AppendLine("```");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Safe(string name) => string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static string First(string text) => text.Split('\n')[0].Trim() is var l && l.Length > 200 ? l[..200] : text.Split('\n')[0].Trim();
}
