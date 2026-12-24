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
public sealed record StagedSetting(string Folder, string? StagedFile, string? LiveFile, string Before, string After, string Diff, List<string> Steps);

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
                r = PatchFile(folder, m, value, Path.Combine("profile", Path.GetFileName(m.Target)), m.Target,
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
                r = PatchFile(folder, m, value, m.Target.Replace('/', Path.DirectorySeparatorChar), win?.FullPath, steps, mcmUser: m.Source == "mcmhelper");
                break;
        }
        var changes = Path.Combine(folder, "CHANGES.md");
        var entry = new StringBuilder();
        if (!File.Exists(changes)) entry.AppendLine($"# {Path.GetFileName(folder)} - staged settings (not installed)").AppendLine();
        entry.AppendLine($"## {DateTime.Now:yyyy-MM-dd HH:mm:ss} [{m.Source}] {m.Id}: {r.Before} -> {r.After}");
        entry.AppendLine($"- owner {m.Owner}; the game now gets it from {m.From ?? "-"}");
        if (r.LiveFile != null) entry.AppendLine($"- live file (not touched): {r.LiveFile}");
        if (r.StagedFile != null) entry.AppendLine($"- staged: {Path.GetRelativePath(folder, r.StagedFile)}");
        foreach (var s in r.Steps) entry.AppendLine($"- to apply: {s}");
        entry.AppendLine().AppendLine("```diff").Append(r.Diff).AppendLine("```").AppendLine();
        File.AppendAllText(changes, entry.ToString());
        return r;
    }

    private static StagedSetting PatchFile(string folder, SettingMatch m, string value, string relInFolder, string? live, string steps, bool mcmUser = false)
    {
        var staged = Path.Combine(folder, relInFolder);
        // a second change to the same file builds on the first
        Encoding encoding = new UTF8Encoding(false);
        var baseText = File.Exists(staged) ? Concord.Core.Util.LiveFile.Read(staged, out encoding)
            : live != null && File.Exists(live) ? Concord.Core.Util.LiveFile.Read(live, out encoding)
            : mcmUser ? "" : throw new InvalidOperationException($"{m.Target}: no file to patch");
        var ext = m.Format is "ini" or "toml" or "json" or "yaml" or "yml" ? m.Format : Path.GetExtension(m.Target).TrimStart('.');
        var before = ConfigExtractor.Keys(ext, baseText).LastOrDefault(k => k.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase))?.Value;
        string after;
        if (before == null && ext == "ini" && m.Key.Contains('.'))
        {
            // an MCM Helper user file holds only what was changed: add the section / key the default file names
            var (section, key) = (m.Key[..m.Key.LastIndexOf('.')], m.Key[(m.Key.LastIndexOf('.') + 1)..]);
            after = AddIniKey(baseText, section, key, value);
        }
        else
        {
            var p = ConfigPatcher.Patch(ext, baseText, new Dictionary<string, string> { [m.Key] = value });
            if (p.Problems.Count > 0) throw new InvalidOperationException($"{m.Target}: not staged - {string.Join("; ", p.Problems)}");
            after = p.Text;
        }
        var bytes = Concord.Core.Util.LiveFile.Encode(after, encoding, [value])
            ?? throw new InvalidOperationException($"{m.Target}: not staged - the file is in an old code page, so Concord cannot tell how to write the letters of '{value}' in it. Make this edit by hand");
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        Concord.Core.Util.AtomicFile.WriteAllBytes(staged, bytes);
        return new StagedSetting(folder, staged, live, before ?? "(not set)", value, Diff(baseText, after, m.Target), [steps]);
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
    public static string Diff(string a, string b, string name)
    {
        var x = a.Replace("\r\n", "\n").Split('\n');
        var y = b.Replace("\r\n", "\n").Split('\n');
        var pre = 0;
        while (pre < x.Length && pre < y.Length && x[pre] == y[pre]) pre++;
        var suf = 0;
        while (suf < x.Length - pre && suf < y.Length - pre && x[^(suf + 1)] == y[^(suf + 1)]) suf++;
        var sb = new StringBuilder($"--- {name} (before)\n+++ {name} (after)\n");
        var from = Math.Max(0, pre - 2);
        sb.AppendLine($"@@ -{from + 1},{x.Length - suf - from} +{from + 1},{y.Length - suf - from} @@");
        for (var i = from; i < pre; i++) sb.AppendLine(" " + x[i]);
        for (var i = pre; i < x.Length - suf; i++) sb.AppendLine("-" + x[i]);
        for (var i = pre; i < y.Length - suf; i++) sb.AppendLine("+" + y[i]);
        for (var i = x.Length - suf; i < Math.Min(x.Length, x.Length - suf + 2); i++) sb.AppendLine(" " + x[i]);
        return sb.ToString();
    }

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
