using System.Text;
using Concord.Core.Deliver;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Core.Map;

/// <summary>What 'settings set' staged: the patch mod folder, the file it wrote there, the before / after diff.</summary>
public sealed record StagedSetting(string Folder, string? StagedFile, string? LiveFile, string Before, string After, string Diff, List<string> Steps, List<string>? Notes = null);

/// <summary>One value 'settings set' put into a staged file, what the live file held then (Live; null: no such key), and what
/// it held before any of these values was installed (Was).</summary>
public sealed record StagedKey(string Key, string Value, string? Was, string? Live = null);

/// <summary>What a staged file was made from: the content of the live file and of the staged one, and the values set in it.
/// Edited: the staged copy also holds something Keys does not know (an edit by hand, or values an older Concord staged).</summary>
public sealed record StagedFrom(string Live, string Staged, List<StagedKey> Keys, bool Edited = false);

/// <summary>'concord settings set NAME VALUE': STAGES the change, never writes a live file. The winning copy (or the copy
/// staged earlier in the same patch folder) is patched with the delivery patcher (ConfigPatcher: only that key changes,
/// proven by re-reading) into staging\settings-set\&lt;folder&gt;\, a mod folder MO2 can take as it is (meta.ini, Data
/// layout). Profile INIs are staged under profile\ with the path they replace. GMST / GLOB get a record spec for
/// houseCARL (a plugin is houseCARL's to write). SkyUI menu options live in the save and are refused. Every change is
/// appended to the folder's CHANGES.md with its before / after diff.</summary>
public static class SettingsStage
{
    public const string DefaultFolder = "Concord Settings Patch";

    public static StagedSetting Set(Workspace ws, Instance inst, SettingMatch m, string value, string? folderName = null)
    {
        if ((Secrets.WhyNot(m.Key, value, m.Effective) ?? (m.Label is { } said ? Secrets.WhyNot(said, value, m.Effective) : null)) is { } not) throw new InvalidOperationException(not);
        if (SnFiles.LooksSecret(value)) throw new InvalidOperationException(SnFiles.SecretWish);
        if (SnFiles.Under(m.Target) && SnFiles.FileProblem(m.Target, VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true }).Winner(Paths.Norm(m.Target))) is { } closed)
            throw new InvalidOperationException(closed);
        var folder = FolderFor(ws.StagingDir, folderName);
        Directory.CreateDirectory(folder);
        var meta = Path.Combine(folder, "meta.ini");
        if (!File.Exists(meta))
            Concord.Core.Util.AtomicFile.WriteAllText(meta, "[General]\r\nmodid=0\r\nversion=1.0\r\ncomments=Staged by concord settings set - not installed. Review CHANGES.md, then copy into MO2 (MO2 and the game closed).\r\n");
        StagedSetting r;
        switch (m.Source)
        {
            case "skyui":
                throw new InvalidOperationException($"'{m.Id}' is a SkyUI menu option: its value lives in the save, not in a file - set it in game " +
                                                    "(or with 'concord live apply' while the game runs)");
            case "gmst":
            case "glob":
                r = RecordSpec(folder, m, value);
                break;
            case "gameini":
                r = PatchFile(ws, folder, m, value, Path.Combine("profile", Path.GetFileName(m.Target)), m.Target,
                    $"copy profile\\{Path.GetFileName(m.Target)} over {m.Target} with the game closed (MO2 rewrites profile INIs from its own copy: " +
                    "close MO2 too, or change it in MO2's INI editor)");
                break;
            default:
                var v = VirtualData.Build(ws.OpenProfile(inst), new RunLog { Quiet = true });
                var win = v.Winner(m.Target);
                if (win is { Loose: false }) throw new InvalidOperationException($"{m.Target} wins from an archive ({win.Layer}): not patched - extract it first");
                var steps = $"MO2 (closed): add the folder as a mod, priority above {win?.Layer ?? "everything"}; it then provides {m.Target}";
                if (m.Source == "mcmhelper")
                    steps += ". MCM Helper writes the user file itself when you change a value in game (into overwrite): a copy there beats this mod";
                r = PatchFile(ws, folder, m, value, m.Target.Replace('/', Path.DirectorySeparatorChar), win?.FullPath, steps, mcmUser: m.Source == "mcmhelper");
                break;
        }
        var changes = Path.Combine(folder, "CHANGES.md");
        var entry = new StringBuilder();
        if (!File.Exists(changes)) entry.AppendLine($"# {Path.GetFileName(folder)} - staged settings (not installed)").AppendLine();
        entry.AppendLine($"## {DateTime.Now:yyyy-MM-dd HH:mm:ss} [{m.Source}] {m.Id}: {r.Before} -> {r.After}");
        entry.AppendLine($"- owner {m.Owner}; the game now gets it from {m.From ?? "-"}");
        if (r.LiveFile != null) entry.AppendLine($"- live file (not touched): {r.LiveFile}");
        if (r.StagedFile != null) entry.AppendLine($"- staged: {Path.GetRelativePath(folder, r.StagedFile)}");
        foreach (var n in r.Notes ?? []) entry.AppendLine($"- note: {n}");
        foreach (var s in r.Steps) entry.AppendLine($"- to apply: {s}");
        entry.AppendLine().AppendLine("```diff").Append(r.Diff).AppendLine("```").AppendLine();
        File.AppendAllText(changes, entry.ToString());
        return r;
    }

    private static StagedSetting PatchFile(Workspace ws, string folder, SettingMatch m, string value, string relInFolder, string? live, string steps, bool mcmUser = false)
    {
        var staged = Path.Combine(folder, relInFolder);
        var ext = m.Format is "ini" or "toml" or "json" or "yaml" or "yml" ? m.Format : Path.GetExtension(m.Target).TrimStart('.');
        var records = Path.Combine(ws.StateDir, "settings-set.json");
        var all = Json.Read<Dictionary<string, StagedFrom>>(records) ?? [];
        var id = Path.GetRelativePath(ws.StagingDir, staged).Replace('\\', '/').ToLowerInvariant();
        var from = File.Exists(staged) ? all.GetValueOrDefault(id) : null;
        var keys = from?.Keys ?? [];
        var notes = new List<string>();
        // the live file as it is now; a second change to the same file builds on the first
        Encoding encoding = new UTF8Encoding(false);
        var livePrint = FreshLook.Print(live);
        var liveText = livePrint == FreshLook.Absent ? null : Concord.Core.Util.LiveFile.Read(live!, out encoding);
        string baseText;
        var edited = false;
        List<string> written = [value];
        var stagedPrint = FreshLook.Print(staged);
        if (stagedPrint != FreshLook.Absent && StagedStillFits(from, livePrint, stagedPrint, m.Target, staged))
        {
            baseText = Concord.Core.Util.LiveFile.Read(staged, out encoding);
            edited = from == null || from.Edited || from.Staged != stagedPrint;
        }
        else
        {
            baseText = liveText ?? (mcmUser ? "" : throw new InvalidOperationException($"{m.Target}: no file to patch"));
            if (from != null) (baseText, keys) = Again(ext, baseText, keys, m, notes);
            written.AddRange(keys.Select(k => k.Value));
        }
        var others = keys.Where(k => !k.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase) && (liveText == null || ValueOf(ext, liveText, k.Key) != k.Value)).ToList();
        if (others.Count > 0)
            notes.Add("the staged copy also holds what you set before: " + string.Join(", ", others.Take(5).Select(k => $"{k.Key} = {Said(k.Key, k.Value)}")) +
                      (others.Count > 5 ? $", and {others.Count - 5} more (see CHANGES.md)" : ""));
        var before = ValueOf(ext, baseText, m.Key);
        if (Secrets.WhyNot(m.Key, value, before) is { } not) throw new InvalidOperationException(not);
        var after = SetKey(ext, baseText, m.Key, value, m.Target);
        var bytes = Concord.Core.Util.LiveFile.Encode(after, encoding, written)
            ?? throw new InvalidOperationException($"{m.Target}: not staged - the file is in an old code page, so Concord cannot tell how to write the letters of '{string.Join("', '", written)}' in it. Make this edit by hand");
        if (ConfigExtractor.SecretsIn(ext, after).Count > 0) notes.Add(Secrets.DoNotShare);
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        Concord.Core.Util.AtomicFile.WriteAllBytes(staged, bytes);
        var was = liveText == null ? null : ValueOf(ext, liveText, m.Key);
        // the live file is this patch, installed: what stood there before it is still what it was
        var liveNow = was;
        if (from?.Keys.FirstOrDefault(k => k.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase)) is { } earlier && (was == earlier.Value || was == earlier.Live)) was = earlier.Was;
        all[id] = new StagedFrom(livePrint, FreshLook.Print(staged),
            [.. keys.Where(k => !k.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase)), new StagedKey(m.Key, ValueOf(ext, after, m.Key) ?? value, was, liveNow)], edited);
        Json.Write(records, all);
        return new StagedSetting(folder, staged, live, before == null ? "(not set)" : Said(m.Key, before), Said(m.Key, value), Diff(baseText, after, m.Target, ext), [steps], notes);
    }

    /// <summary>May the next change build on the staged copy? Yes while the live file is the one it was made from (or is this
    /// very copy, installed). No: it is made again from the live file of now. An edit by hand in the staged copy is never
    /// thrown away: then the player decides.</summary>
    private static bool StagedStillFits(StagedFrom? from, string live, string staged, string target, string path)
    {
        if (live == staged || from?.Live == live || (from == null && live == FreshLook.Absent)) return true;
        if (from is { Edited: false } && from.Staged == staged) return false;
        throw new InvalidOperationException($"{target}: not staged - " + (from == null
            ? "the copy staged earlier is not the same as the file in your list, and Concord does not know which of the two is newer. "
            : "the file in your list changed since the copy was staged, and the staged copy holds more than 'settings set' put there (an edit by hand, or values an older Concord staged). ") +
            $"Move or delete {path} and set your values again, or stage into another folder with --into NAME");
    }

    /// <summary>The values set earlier, put into the live file of now. A value somebody changed there since then stays.</summary>
    private static (string Text, List<StagedKey> Keys) Again(string ext, string text, List<StagedKey> keys, SettingMatch m, List<string> notes)
    {
        var kept = new List<StagedKey>();
        foreach (var k in keys.Where(k => !k.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase)))
        {
            var now = ValueOf(ext, text, k.Key);
            if (Secrets.WhyNot(k.Key, k.Value, now) is { } not) { notes.Add(not); continue; }
            if (now != k.Value && now != k.Was && now != k.Live)
            {
                notes.Add(now == null ? $"{k.Key} is no longer in the file: your earlier {Said(k.Key, k.Value)} is left out"
                    : $"{k.Key} was changed in the file to {Said(k.Key, now)} since: that stays, not your earlier {Said(k.Key, k.Value)}");
                continue;
            }
            if (now != k.Value) text = SetKey(ext, text, k.Key, k.Value, m.Target);
            kept.Add(k);
        }
        notes.Insert(0, $"{m.Target} changed since the last 'settings set': staged again from the file as it is now");
        return (text, kept);
    }

    private static string? ValueOf(string ext, string text, string key) =>
        ConfigExtractor.Keys(ext, text).LastOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;

    private static string SetKey(string ext, string text, string name, string value, string target)
    {
        if (ext == "ini" && name.Contains('.') && ValueOf(ext, text, name) == null)
        {
            // an MCM Helper user file holds only what was changed: add the section / key the default file names
            var (section, key) = (name[..name.LastIndexOf('.')], name[(name.LastIndexOf('.') + 1)..]);
            return AddIniKey(text, section, key, value);
        }
        var p = ConfigPatcher.Patch(ext, text, new Dictionary<string, string> { [name] = value });
        if (p.Problems.Count > 0) throw new InvalidOperationException($"{target}: not staged - {string.Join("; ", p.Problems)}");
        return p.Text;
    }

    private static string AddIniKey(string text, string section, string key, string value)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
        var at = lines.FindIndex(l => IniLine.Parse(l) is { Kind: IniLineKind.Section } h && h.Section.Equals(section, StringComparison.OrdinalIgnoreCase));
        if (at < 0) { if (lines.Count > 0) lines.Add(""); lines.Add($"[{section}]"); lines.Add($"{key}={value}"); }
        else
        {
            var end = at + 1;
            while (end < lines.Count && IniLine.Parse(lines[end]).Kind != IniLineKind.Section) end++;
            while (end > at + 1 && lines[end - 1].Trim().Length == 0) end--;
            lines.Insert(end, $"{key}={value}");
        }
        return string.Join(nl, lines) + nl;
    }

    private static StagedSetting RecordSpec(string folder, SettingMatch m, string value)
    {
        var dir = Path.Combine(folder, "record-specs");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{m.Source}-{Safe(m.Id)}.json");
        var winner = m.Copies.LastOrDefault(c => c.Wins);
        Json.Write(file, new
        {
            kind = m.Source,
            editor_id = m.Id,
            value,
            before = m.Effective,
            winning_plugin = m.From,
            note = "A plugin is houseCARL's to write: a new patch plugin (housecarl_create / housecarl_forward from the winner), loaded " +
                   $"after {m.From}. Nothing was written. A GLOB the game already saved keeps its saved value; set it with the console then.",
        });
        var diff = $"--- {m.Source} {m.Id} ({winner?.File})\n+++ patch plugin (to make with houseCARL)\n-{m.Id} = {m.Effective}\n+{m.Id} = {value}\n";
        return new StagedSetting(folder, file, null, m.Effective ?? "(not set)", value, diff,
            [$"make a patch plugin with houseCARL from {Path.GetRelativePath(folder, file)} (load it after {m.From})"]);
    }

    /// <summary>A unified-style diff of the lines that changed (patches change lines in place, so the common start and end
    /// are cut away), with up to 2 lines of context.</summary>
    public static string Diff(string a, string b, string name, string ext = "")
    {
        string[] secrets = [.. ConfigExtractor.SecretsIn(ext, a), .. ConfigExtractor.SecretsIn(ext, b)];
        var x = a.Replace("\r\n", "\n").Split('\n');
        var y = b.Replace("\r\n", "\n").Split('\n');
        var pre = 0;
        while (pre < x.Length && pre < y.Length && x[pre] == y[pre]) pre++;
        var suf = 0;
        while (suf < x.Length - pre && suf < y.Length - pre && x[^(suf + 1)] == y[^(suf + 1)]) suf++;
        var sb = new StringBuilder($"--- {name} (before)\n+++ {name} (after)\n");
        var from = Math.Max(0, pre - 2);
        sb.AppendLine($"@@ -{from + 1},{x.Length - suf - from} +{from + 1},{y.Length - suf - from} @@");
        for (var i = from; i < pre; i++) sb.AppendLine(" " + Shown(x, i, ext, secrets));
        for (var i = pre; i < x.Length - suf; i++) sb.AppendLine("-" + Shown(x, i, ext, secrets));
        for (var i = pre; i < y.Length - suf; i++) sb.AppendLine("+" + Shown(y, i, ext, secrets));
        for (var i = x.Length - suf; i < Math.Min(x.Length, x.Length - suf + 2); i++) sb.AppendLine(" " + Shown(x, i, ext, secrets));
        return sb.ToString();
    }

    /// <summary>A line of a file without its passwords. The account numbers in [Bethesda.net] have no such name: there the section tells,
    /// also for a line that is switched off (<see cref="GameInis.OfAccount"/>).</summary>
    private static string Shown(string[] lines, int i, string ext, string[] secrets)
    {
        var line = lines[i];
        if (ext.TrimStart('.').Equals("ini", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') is > 0 and var eq && line[(eq + 1)..].Trim().Length > 0)
        {
            var at = i;
            while (at >= 0 && IniLine.Parse(lines[at]).Kind != IniLineKind.Section) at--;
            if (at >= 0 && GameInis.OfAccount(IniLine.Parse(lines[at]).Section, line[..eq].Trim(' ', '\t', ';', '#'), line[(eq + 1)..].Split(';')[0].Trim())) return line[..(eq + 1)] + Secrets.Mask;
        }
        return Secrets.Hide(line, secrets);
    }

    /// <summary>A value of "Section.Key" as it is said: the same rule.</summary>
    private static string Said(string key, string value) => key.LastIndexOf('.') is > 0 and var dot && GameInis.OfAccount(key[..dot], key, value) ? Secrets.Mask : value;

    private static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>The patch folder for --into: one folder directly under staging\settings-set. A name that is empty, only dots
    /// ("." / ".."), or that would land anywhere else is refused (it would write staging\ or staging\settings-set itself).</summary>
    public static string FolderFor(string stagingDir, string? folderName)
    {
        var name = Safe(folderName ?? DefaultFolder).Trim();
        var root = Path.GetFullPath(Path.Combine(stagingDir, "settings-set"));
        if (name.Trim('.', ' ').Length == 0)
            throw new InvalidOperationException($"--into '{folderName}': a folder name, not only dots or spaces (it goes under staging\\settings-set)");
        var folder = Path.GetFullPath(Path.Combine(root, name));
        if (!string.Equals(Path.GetDirectoryName(folder), root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"--into '{folderName}': the folder must sit directly in staging\\settings-set");
        return folder;
    }
}
