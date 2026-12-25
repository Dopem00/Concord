using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>ITM cleaning as an override copy (ROADMAP 2.8): the plugin that wins in MO2 is copied into a scratch folder,
/// xEdit's Quick Auto Clean runs on the copy only, and the cleaned copy (same file name) goes into a mod folder of its own,
/// "Concord - Cleaned &lt;plugin&gt;", that wins when enabled. The original mod file is never written: its SHA-256 is taken
/// before and after the run, and a change refuses the write. The records are shown before anything is written, with the
/// note that ITMs are often harmless. A manifest beside the copy keeps the original's hash, so a later check says when the
/// original changed (the copy is STALE), when another mod's copy of the plugin wins above the cleaned one (SHADOWED), and
/// when another mod's copy came to sit between the original and the cleaned one (the cleaned copy hides it). Undo moves the
/// folder into the workspace's backups; MO2's lists are never written.</summary>
public static partial class ItmClean
{
    public const string Note = "ITMs are often harmless: your choice";
    public const string FolderPrefix = "Concord - Cleaned ";
    public const string ManifestName = "concord-itm.json";

    /// <summary>The words for a provider with no mod: the game's own Data folder, and MO2's overwrite folder.</summary>
    public const string GameData = "(game Data folder)", Overwrite = "(MO2 overwrite)";

    /// <summary>A copy of the plugin in the load order: its mod (or GameData / Overwrite), its file, its MO2 priority (the
    /// game's Data folder -1, overwrite above every mod).</summary>
    public sealed record Provider(string Mod, string Path, int Priority)
    {
        public bool IsConcord => Mod.StartsWith(FolderPrefix, StringComparison.OrdinalIgnoreCase);
        public string Label => Mod is GameData or Overwrite ? Mod : $"'{Mod}'";
    }

    /// <summary>One clean run: the plugin's copy inside WorkDir\Data, the files of its masters (winning copies; the xEdit
    /// runner copies them beside it, a fake runner ignores them).</summary>
    public sealed record CleanRequest(string Plugin, string Copy, string WorkDir, IReadOnlyList<(string Name, string Path)> Masters);

    /// <summary>What the cleaner did: its exit code and its log (xEdit's Quick Auto Clean lines).</summary>
    public sealed record CleanRun(int ExitCode, string Log);

    /// <summary>Cleans the copy named in the request in place. The xEdit one is <see cref="XEditCleaner"/>; tests pass a fake.</summary>
    public delegate CleanRun Cleaner(CleanRequest request);

    /// <summary>The records a clean run removed (identical to master) and undeleted (deleted references, now disabled).</summary>
    public sealed class Records
    {
        public List<string> Removed { get; set; } = [];
        public List<string> Undeleted { get; set; } = [];
        public int RemovedCount { get; set; }
        public int UndeletedCount { get; set; }
        public int Total => RemovedCount + UndeletedCount;
    }

    /// <summary>Kept beside the cleaned copy (concord-itm.json).</summary>
    public sealed class Manifest
    {
        public string Plugin { get; set; } = "";
        public string OriginalMod { get; set; } = "";
        public string OriginalPath { get; set; } = "";
        public string OriginalSha256 { get; set; } = "";
        public string CleanedSha256 { get; set; } = "";
        public string Made { get; set; } = "";
        public string Tool { get; set; } = "";
        public int Removed { get; set; }
        public int Undeleted { get; set; }
        public List<string> RemovedRecords { get; set; } = [];
        public List<string> UndeletedRecords { get; set; } = [];
    }

    public sealed class PlanResult
    {
        public string Plugin { get; set; } = "";
        public Provider? Original { get; set; }
        public string OriginalSha256 { get; set; } = "";
        /// <summary>The other copies of the plugin (not Concord's), lowest priority first.</summary>
        public List<Provider> Others { get; set; } = [];
        /// <summary>Concord's cleaned copy of the plugin when there is one already.</summary>
        public Provider? Existing { get; set; }
        public Records? Records { get; set; }
        /// <summary>The cleaned copy in the scratch folder (null: no run).</summary>
        public string? CleanedCopy { get; set; }
        public string CleanedSha256 { get; set; } = "";
        public string Tool { get; set; } = "";
        public List<string> Problems { get; set; } = [];
        public string Text { get; set; } = "";
    }

    public sealed class ApplyResult
    {
        public PlanResult Plan { get; set; } = new();
        public bool Written { get; set; }
        public string? ModDir { get; set; }
        public Manifest? Manifest { get; set; }
        public string Message { get; set; } = "";
    }

    public sealed record Status(string Plugin, string ModFolder, bool Enabled, List<string> Flags, List<string> Lines, Manifest? Manifest)
    {
        public bool Ok => Flags.Count == 0;
        public string State => Ok ? "ok" : string.Join(", ", Flags);
    }

    public static string FolderName(string plugin) => FolderPrefix + plugin;

    public static bool IsPluginName(string name) =>
        name.Length > 4 && name.IndexOfAny(['\\', '/', ':']) < 0 && EspHeader.IsPlugin(name);

    /// <summary>The whole file's SHA-256, lowercase hex.</summary>
    public static string Sha256(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    /// <summary>Every copy of the plugin MO2 would show the game, lowest priority first: the game's Data folder, each
    /// enabled mod (top level of its folder), MO2's overwrite folder. The last one wins.</summary>
    public static List<Provider> Providers(Profile profile, string plugin)
    {
        var inst = profile.Instance;
        var list = new List<Provider>();
        var data = Path.Combine(inst.DataDir, plugin);
        if (inst.GamePath.Length > 0 && File.Exists(data)) list.Add(new Provider(GameData, data, -1));
        foreach (var m in profile.ModList().Where(m => m.Enabled && !m.Separator).OrderBy(m => m.Priority))
        {
            var f = Path.Combine(inst.ModsDir, m.Name, plugin);
            if (File.Exists(f)) list.Add(new Provider(m.Name, f, m.Priority));
        }
        var ow = Path.Combine(inst.OverwriteDir, plugin);
        if (File.Exists(ow)) list.Add(new Provider(Overwrite, ow, int.MaxValue));
        return list;
    }

    /// <summary>The records out of a Quick Auto Clean log: "Removing: X" / "Undeleting: X" lines, and the counts of its
    /// "Removed Records: N" / "Undeleted Records: N" summaries (the lines counted when a summary is missing).</summary>
    public static Records ParseLog(string log)
    {
        var r = new Records();
        int? removed = null, undeleted = null;
        foreach (var raw in log.Split('\n'))
        {
            var line = raw.Trim();
            if (RemovingLine().Match(line) is { Success: true } a) r.Removed.Add(a.Groups[1].Value.Trim());
            else if (UndeletingLine().Match(line) is { Success: true } b) r.Undeleted.Add(b.Groups[1].Value.Trim());
            if (RemovedCount().Match(line) is { Success: true } c) removed = (removed ?? 0) + int.Parse(c.Groups[1].Value);
            if (UndeletedCount().Match(line) is { Success: true } d) undeleted = (undeleted ?? 0) + int.Parse(d.Groups[1].Value);
        }
        r.RemovedCount = Math.Max(removed ?? 0, r.Removed.Count);
        r.UndeletedCount = Math.Max(undeleted ?? 0, r.Undeleted.Count);
        return r;
    }

    /// <summary>xEdit got as far as its counts or its first record: a log without either is no "nothing to clean".</summary>
    private static bool HasResult(string log) => RemovedCount().IsMatch(log) || UndeletedCount().IsMatch(log) ||
        log.Split('\n').Any(l => RemovingLine().IsMatch(l.Trim()) || UndeletingLine().IsMatch(l.Trim()));

    [GeneratedRegex(@"^(?:\[[^\]]*\]\s*)?Removing:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RemovingLine();
    [GeneratedRegex(@"^(?:\[[^\]]*\]\s*)?Undeleting:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UndeletingLine();
    [GeneratedRegex(@"Removed Records:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex RemovedCount();
    [GeneratedRegex(@"Undeleted Records:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex UndeletedCount();

    /// <summary>The plan: which copy wins (Concord's own cleaned copies left out), its SHA-256, the other copies, and -
    /// with a cleaner - the records a clean would remove, from a run on a scratch copy (the original is never written).
    /// Text always carries <see cref="Note"/>.</summary>
    public static PlanResult Plan(Profile profile, string plugin, string scratchRoot, Cleaner? cleaner, string tool = "")
    {
        var p = new PlanResult { Plugin = plugin, Tool = tool };
        if (!IsPluginName(plugin))
        {
            p.Problems.Add($"'{plugin}' is no plugin file name (name the .esp / .esm / .esl as the plugin list shows it)");
            p.Text = Render(p);
            return p;
        }
        var all = Providers(profile, plugin);
        p.Existing = all.LastOrDefault(x => x.IsConcord);
        var real = all.Where(x => !x.IsConcord).ToList();
        p.Original = real.LastOrDefault();
        if (p.Original == null)
        {
            var off = profile.ModList().Where(m => !m.Enabled && !m.Separator && File.Exists(Path.Combine(profile.Instance.ModsDir, m.Name, plugin)))
                .Select(m => m.Name).ToList();
            p.Problems.Add($"no enabled mod and no game file holds {plugin}" + (off.Count > 0 ? $" (disabled mods hold it: {string.Join(", ", off)})" : ""));
            p.Text = Render(p);
            return p;
        }
        p.Others = real.Take(real.Count - 1).ToList();
        p.OriginalSha256 = Sha256(p.Original.Path);
        if (cleaner != null)
        {
            var work = Path.Combine(scratchRoot, $"{plugin}-{p.OriginalSha256[..12]}");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            var dataDir = Path.Combine(work, "Data");
            Directory.CreateDirectory(dataDir);
            var copy = Path.Combine(dataDir, plugin);
            File.Copy(p.Original.Path, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            if (!Sha256(copy).Equals(p.OriginalSha256, StringComparison.Ordinal))
            {
                p.Problems.Add($"the scratch copy of {plugin} does not match the original (the file changed while it was copied) - run the plan again");
                p.Text = Render(p);
                return p;
            }
            var masters = new List<(string, string)>();
            try
            {
                foreach (var m in EspHeader.Read(copy).Masters)
                    if (Providers(profile, m).LastOrDefault() is { } w) masters.Add((m, w.Path));
                    else p.Problems.Add($"master {m} of {plugin} is in no enabled mod: xEdit cannot load {plugin} without it");
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException) { p.Problems.Add($"{plugin}: {e.Message}"); }
            if (p.Problems.Count == 0)
            {
                CleanRun run;
                try { run = cleaner(new CleanRequest(plugin, copy, work, masters)); }
                catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
                { run = new CleanRun(-1, e.Message); }
                File.WriteAllText(Path.Combine(work, "clean.log"), run.Log);
                // the original after the run: a cleaner that wrote anywhere but the copy is a refusal, never a write
                if (!Sha256(p.Original.Path).Equals(p.OriginalSha256, StringComparison.Ordinal))
                    p.Problems.Add($"the ORIGINAL {plugin} in {p.Original.Label} changed during the clean run - nothing is written; check that mod");
                else if (run.ExitCode != 0) p.Problems.Add($"the clean run failed (exit {run.ExitCode}): {FirstLines(run.Log)} - log: {Path.Combine(work, "clean.log")}");
                else if (!HasResult(run.Log)) p.Problems.Add($"xEdit ended without a result, so nothing is known about {plugin} - log: {Path.Combine(work, "clean.log")}");
                else if (!File.Exists(copy)) p.Problems.Add($"the clean run left no {plugin} in {dataDir}");
                else
                {
                    p.Records = ParseLog(run.Log);
                    p.CleanedCopy = copy;
                    p.CleanedSha256 = Sha256(copy);
                }
            }
        }
        p.Text = Render(p);
        return p;
    }

    private static string FirstLines(string log)
    {
        var lines = log.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3).ToList();
        return lines.Count == 0 ? "no log" : string.Join(" / ", lines);
    }

    /// <summary>The plan in plain words; always with <see cref="Note"/>.</summary>
    public static string Render(PlanResult p)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ITM clean plan: {p.Plugin}");
        if (p.Original != null)
        {
            sb.AppendLine($"  original: {p.Original.Path} (from {p.Original.Label}; it wins now)");
            sb.AppendLine($"  original SHA-256: {p.OriginalSha256}");
            foreach (var o in p.Others) sb.AppendLine($"  another copy, below the original (hidden by it): {o.Label} - {o.Path}");
            if (p.Existing != null) sb.AppendLine($"  a cleaned copy exists already: {p.Existing.Path} ('concord itm check' says whether it is current)");
        }
        foreach (var pr in p.Problems) sb.AppendLine($"  PROBLEM: {pr}");
        if (p.Records is { } r)
        {
            sb.AppendLine($"  identical-to-master records xEdit's Quick Auto Clean removes: {r.RemovedCount}");
            foreach (var x in r.Removed.Take(50)) sb.AppendLine($"    - {x}");
            if (r.Removed.Count > 50) sb.AppendLine($"    ... and {r.Removed.Count - 50} more");
            sb.AppendLine($"  deleted references it undeletes and disables: {r.UndeletedCount}");
            foreach (var x in r.Undeleted.Take(50)) sb.AppendLine($"    - {x}");
            if (r.Undeleted.Count > 50) sb.AppendLine($"    ... and {r.Undeleted.Count - 50} more");
            if (r.Total == 0) sb.AppendLine("  nothing to clean: the plugin has no ITMs and no deleted references; nothing would be written");
        }
        else if (p.Original != null && p.Problems.Count == 0)
            sb.AppendLine("  records: not read (no xEdit run; give --xedit PATH, or set CONCORD_XEDIT, to see them before writing)");
        sb.AppendLine($"  {Note}. An identical-to-master record only matters when it puts back a change that a plugin loaded");
        sb.AppendLine("  before this one made; many lists play fine with them. Clean only when you want to.");
        if (p.Original != null && p.Problems.Count == 0)
        {
            sb.AppendLine($"  apply: concord itm apply \"{p.Plugin}\" writes the cleaned copy into a NEW mod folder '{FolderName(p.Plugin)}'");
            sb.AppendLine("         (the original file is never touched); enable that mod in MO2, below every other mod with this plugin (the lower one wins).");
        }
        return sb.ToString();
    }

    /// <summary>Plans (a clean run on a scratch copy) and, when there is something to clean, writes the cleaned copy and
    /// its manifest into the mod folder "Concord - Cleaned &lt;plugin&gt;" in MO2's mods folder. Never writes the original
    /// nor MO2's lists; refuses a folder of that name that is not Concord's, and one whose copy was edited since.</summary>
    public static ApplyResult Apply(Profile profile, string plugin, string scratchRoot, Cleaner cleaner, DateTime now, string tool = "")
    {
        // asked before xEdit runs: a copy edited since Concord wrote it is the user's work now
        if (IsPluginName(plugin) && EditedCopy(Path.Combine(profile.Instance.ModsDir, FolderName(plugin)), plugin) is { } edited)
            return new ApplyResult { Plan = Plan(profile, plugin, scratchRoot, null, tool), Message = edited };
        var res = new ApplyResult { Plan = Plan(profile, plugin, scratchRoot, cleaner, tool) };
        var p = res.Plan;
        if (p.Problems.Count > 0 || p.Original == null) { res.Message = "nothing written: " + string.Join("; ", p.Problems); return res; }
        if (p.Records == null || p.CleanedCopy == null) { res.Message = "nothing written: the clean run gave no result"; return res; }
        if (p.Records.Total == 0 || p.CleanedSha256 == p.OriginalSha256)
        {
            res.Message = $"nothing written: {plugin} has nothing to clean (no identical-to-master records, no deleted references)";
            return res;
        }
        var modDir = Path.Combine(profile.Instance.ModsDir, FolderName(plugin));
        if (Directory.Exists(modDir) && !File.Exists(Path.Combine(modDir, ManifestName)))
        {
            res.Message = $"nothing written: the folder {modDir} is there and is not Concord's (no {ManifestName}) - rename it, or remove it yourself";
            return res;
        }
        if (EditedCopy(modDir, plugin) is { } late) { res.Message = late; return res; }
        Directory.CreateDirectory(modDir);
        var m = new Manifest
        {
            Plugin = plugin, OriginalMod = p.Original.Mod, OriginalPath = p.Original.Path, OriginalSha256 = p.OriginalSha256,
            CleanedSha256 = p.CleanedSha256, Made = now.ToString("yyyy-MM-ddTHH:mm:ss"), Tool = tool,
            Removed = p.Records.RemovedCount, Undeleted = p.Records.UndeletedCount,
            RemovedRecords = p.Records.Removed, UndeletedRecords = p.Records.Undeleted,
        };
        // the manifest first: a stop after it leaves a folder 'itm undo' can still take away
        AtomicFile.WriteAllText(Path.Combine(modDir, ManifestName), JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }));
        AtomicFile.Copy(p.CleanedCopy, Path.Combine(modDir, plugin));
        if (!Sha256(Path.Combine(modDir, plugin)).Equals(p.CleanedSha256, StringComparison.Ordinal))
        {
            res.Message = $"the cleaned copy in {modDir} does not read back as written - 'concord itm undo {plugin}' takes it away, then run apply again";
            return res;
        }
        AtomicFile.WriteAllText(Path.Combine(modDir, "meta.ini"),
            $"[General]\nmodid=0\nversion={now:yyyy.MM.dd}\ninstalled=true\ncomments=Made by Concord: {plugin} from {p.Original.Mod} cleaned of ITMs by xEdit Quick Auto Clean on a copy. " +
            $"Keep it BELOW every other mod with {plugin} in MO2 (the lower one wins). 'concord itm check' says when it is stale; 'concord itm undo {plugin}' takes it away.\n",
            new UTF8Encoding(false));
        // the original once more: written files stay, but the user hears of it
        var after = Sha256(p.Original.Path);
        res.Written = true;
        res.ModDir = modDir;
        res.Manifest = m;
        res.Message = after == p.OriginalSha256
            ? $"wrote {Path.Combine(modDir, plugin)} ({p.Records.RemovedCount} ITM removed, {p.Records.UndeletedCount} deleted reference undeleted); the original is unchanged. " +
              $"Enable '{FolderName(plugin)}' in MO2, below {p.Original.Label}{(p.Others.Count > 0 ? " and the other mods with " + plugin : "")} (the lower one wins)."
            : $"wrote {modDir}, but the original {p.Original.Path} changed meanwhile: the copy is already STALE - run 'concord itm apply {plugin}' again";
        return res;
    }

    /// <summary>Why the cleaned copy in this folder must not be written over: it is not the file Concord wrote. Null when it is,
    /// or when there is none.</summary>
    private static string? EditedCopy(string modDir, string plugin)
    {
        var copy = Path.Combine(modDir, plugin);
        if (!File.Exists(copy) || !File.Exists(Path.Combine(modDir, ManifestName))) return null;
        if (ReadManifest(modDir) is { } m && Sha256(copy).Equals(m.CleanedSha256, StringComparison.OrdinalIgnoreCase)) return null;
        return $"nothing written: the cleaned {plugin} in {modDir} was changed after Concord wrote it, and cleaning again would lose that change. " +
               $"To keep it, copy the file somewhere else. 'concord itm undo {plugin}' moves the folder into Concord's backups; then run apply again";
    }

    /// <summary>Concord's cleaned copies in MO2's mods folder (folders with a manifest), by name.</summary>
    public static List<(string Folder, Manifest? Manifest)> Overrides(Instance inst)
    {
        var list = new List<(string, Manifest?)>();
        if (!Directory.Exists(inst.ModsDir)) return list;
        foreach (var dir in Directory.GetDirectories(inst.ModsDir, FolderPrefix + "*").Order(StringComparer.OrdinalIgnoreCase))
            list.Add((dir, ReadManifest(dir)));
        return list;
    }

    public static Manifest? ReadManifest(string modDir)
    {
        var f = Path.Combine(modDir, ManifestName);
        try { return File.Exists(f) ? JsonSerializer.Deserialize<Manifest>(File.ReadAllText(f)) : null; }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    /// <summary>Every cleaned copy against the load order now: STALE (the original's SHA-256 changed), ORIGINAL GONE,
    /// SHADOWED (another mod's copy wins above the cleaned one), IN BETWEEN (another mod's copy now wins over the original
    /// and the cleaned one hides it), COPY CHANGED (the cleaned file is not the one written), NOT ENABLED, NO MANIFEST.</summary>
    public static List<Status> Check(Profile profile)
    {
        var list = new List<Status>();
        var mods = profile.ModList().ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (dir, m) in Overrides(profile.Instance))
        {
            var folder = Path.GetFileName(dir);
            var enabled = mods.TryGetValue(folder, out var entry) && entry.Enabled;
            var flags = new List<string>();
            var lines = new List<string>();
            var plugin = m?.Plugin is { Length: > 0 } named ? named : folder[FolderPrefix.Length..];
            if (m == null)
            {
                flags.Add("NO MANIFEST");
                lines.Add($"{folder} has no {ManifestName}: Concord cannot tell what it was made from - 'concord itm undo {plugin}' cannot take it either; remove it in MO2");
                list.Add(new Status(plugin, folder, enabled, flags, lines, null));
                continue;
            }
            var copy = Path.Combine(dir, plugin);
            if (!File.Exists(copy)) { flags.Add("COPY GONE"); lines.Add($"the cleaned {plugin} is not in {dir} any more"); }
            else if (!Sha256(copy).Equals(m.CleanedSha256, StringComparison.OrdinalIgnoreCase))
            { flags.Add("COPY CHANGED"); lines.Add($"the cleaned {plugin} in {folder} is not the file Concord wrote (another tool saved over it)"); }

            if (!File.Exists(m.OriginalPath))
            {
                flags.Add("ORIGINAL GONE");
                lines.Add($"the original {m.OriginalPath} is gone (its mod was removed or renamed): the cleaned copy stands in for a plugin that is no longer there - undo it, or clean the new one");
            }
            else if (!Sha256(m.OriginalPath).Equals(m.OriginalSha256, StringComparison.OrdinalIgnoreCase))
            {
                flags.Add("STALE");
                lines.Add($"STALE: the original {plugin} in {(m.OriginalMod is GameData or Overwrite ? m.OriginalMod : "'" + m.OriginalMod + "'")} changed since the cleaned copy was made ({m.Made}) - " +
                          $"the cleaned copy still holds the OLD version and hides the update. Run 'concord itm plan {plugin}' and apply again, or undo it");
            }

            var all = Providers(profile, plugin);
            var baseWinner = all.Where(x => !x.IsConcord).LastOrDefault();
            if (baseWinner != null && !baseWinner.Mod.Equals(m.OriginalMod, StringComparison.OrdinalIgnoreCase))
            {
                flags.Add("IN BETWEEN");
                lines.Add($"another copy of {plugin} now wins over the original: {baseWinner.Label} ({baseWinner.Path}). " +
                          (enabled ? "The cleaned copy (made from " + (m.OriginalMod is GameData or Overwrite ? m.OriginalMod : "'" + m.OriginalMod + "'") + ") hides it - " : "") +
                          $"clean that one instead ('concord itm undo {plugin}', then plan and apply again)");
            }
            if (enabled)
            {
                var winner = all.LastOrDefault();
                if (winner != null && !winner.Mod.Equals(folder, StringComparison.OrdinalIgnoreCase))
                {
                    flags.Add("SHADOWED");
                    lines.Add($"SHADOWED: {winner.Label} has its own {plugin} and wins over the cleaned copy - the game loads that one, not the cleaned one. " +
                              $"Move '{folder}' below every other mod with {plugin} in MO2{(winner.Mod == Overwrite ? " (or move the file out of MO2's overwrite folder)" : "")}");
                }
            }
            else
            {
                flags.Add("NOT ENABLED");
                lines.Add($"'{folder}' is not enabled in profile '{profile.Name}': the game still loads the original. Enable it in MO2 to use the cleaned copy");
            }
            if (flags.Count == 0) lines.Add($"ok: the cleaned {plugin} wins, and the original in {(m.OriginalMod is GameData or Overwrite ? m.OriginalMod : "'" + m.OriginalMod + "'")} is unchanged since {m.Made}");
            list.Add(new Status(plugin, folder, enabled, flags, lines, m));
        }
        return list;
    }

    public static string RenderCheck(IReadOnlyList<Status> all)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# ITM cleaned copies: {all.Count}, {all.Count(s => !s.Ok)} to look at");
        sb.AppendLine();
        if (all.Count == 0) sb.AppendLine($"No cleaned copies ('{FolderPrefix}...' folders) in MO2's mods folder.");
        foreach (var s in all)
        {
            sb.AppendLine($"## {s.Plugin} - {s.State}");
            sb.AppendLine($"- folder: {s.ModFolder} ({(s.Enabled ? "enabled" : "not enabled")})");
            if (s.Manifest is { } m) sb.AppendLine($"- made {m.Made} from {m.OriginalPath} (SHA-256 {m.OriginalSha256}); {m.Removed} ITM removed, {m.Undeleted} undeleted");
            foreach (var l in s.Lines) sb.AppendLine($"- {l}");
            sb.AppendLine();
        }
        sb.AppendLine($"{Note}.");
        return sb.ToString();
    }

    /// <summary>Takes the cleaned copy away: its folder moves into backupsDir (nothing is deleted; the original was never
    /// touched). MO2's lists are not written: MO2 drops the folder's line on its next refresh. Returns where it went, or
    /// throws InvalidOperationException with the reason, or an IOException when the folder could not move (it is whole then).</summary>
    public static string Undo(Instance inst, string plugin, string backupsDir, DateTime now)
    {
        if (!IsPluginName(plugin)) throw new InvalidOperationException($"'{plugin}' is no plugin file name");
        var dir = Path.Combine(inst.ModsDir, FolderName(plugin));
        if (!Directory.Exists(dir)) throw new InvalidOperationException($"no cleaned copy of {plugin} ({dir} is not there) - 'concord itm status' lists them");
        if (ReadManifest(dir) == null) throw new InvalidOperationException($"{dir} has no {ManifestName}: not a folder Concord made - remove it in MO2 yourself");
        Directory.CreateDirectory(backupsDir);
        var to = Path.Combine(backupsDir, $"{now:yyyyMMdd-HHmmss}-{FolderName(plugin)}");
        for (var n = 2; Directory.Exists(to); n++) to = Path.Combine(backupsDir, $"{now:yyyyMMdd-HHmmss}-{n}-{FolderName(plugin)}");
        Util.SafeMove.Folder(dir, to);
        return to;
    }

    // ---- xEdit -------------------------------------------------------------------------------------------------------

    private static readonly string[] XEditPrograms = ["SSEEdit.exe", "SSEEdit64.exe", "xEdit.exe", "xEdit64.exe"];

    /// <summary>xEdit's program file: the path given, CONCORD_XEDIT, "xedit" in Concord's tools.json, MO2's own list of
    /// programs (ModOrganizer.ini [customExecutables]), Concord's tools folder. Null when none.</summary>
    public static string? FindXEdit(Instance? inst, string? given = null)
    {
        foreach (var c in new[] { given, Environment.GetEnvironmentVariable("CONCORD_XEDIT"), Setup.ToolFinder.Remembered("xedit") })
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            var path = c.Trim().Trim('"');
            if (File.Exists(path)) return Path.GetFullPath(path);
            if (Directory.Exists(path))
                foreach (var prog in XEditPrograms)
                    if (Setup.ToolFinder.InFolder(path, prog) is { } hit) return hit;
        }
        if (inst != null && File.Exists(Path.Combine(inst.Path, "ModOrganizer.ini")))
        {
            var ini = IniFile.Load(Path.Combine(inst.Path, "ModOrganizer.ini"));
            var size = int.TryParse(ini.Get("customExecutables", "size"), out var s) ? s : 64;
            for (var i = 1; i <= size; i++)
                if (ini.Get("customExecutables", $@"{i}\binary") is { Length: > 0 } bin &&
                    XEditPrograms.Contains(Path.GetFileName(bin.Replace('/', '\\')), StringComparer.OrdinalIgnoreCase) && File.Exists(bin))
                    return Path.GetFullPath(bin);
        }
        foreach (var prog in XEditPrograms)
            if (Setup.ToolFinder.InFolder(Setup.ToolFinder.ToolsDir, prog) is { } hit) return hit;
        return null;
    }

    /// <summary>The xEdit arguments for one Quick Auto Clean of the scratch copy: its own Data folder (-D), its own plugin
    /// list (-P) and log (-R), so xEdit sees only the scratch folder.</summary>
    public static string XEditArguments(CleanRequest r) =>
        $"-SSE -qac -autoexit -autoload " +
        $"-D:\"{Path.Combine(r.WorkDir, "Data")}\\\" -P:\"{Path.Combine(r.WorkDir, "plugins.txt")}\" -R:\"{Path.Combine(r.WorkDir, "xedit.log")}\" " +
        $"\"{r.Plugin}\"";

    /// <summary>What xEdit remembers beside the plugin list it is given (plugins.sseviewsettings). The scratch folder is new
    /// each time, so without this file xEdit takes every run for its first one, opens "A message from the developer" and
    /// waits for a click. A day is counted as Delphi counts it, from 30 December 1899.</summary>
    public static string XEditSettings(DateTime today)
    {
        var day = (today.Date - new DateTime(1899, 12, 30)).Days;
        return $"[DeveloperMessage]\r\nLastShownOn={day}\r\nVersion=99999999\r\n\r\n[Init]\r\nFirstStart=1\r\n\r\n[Options]\r\nShowTip=0\r\n\r\n" +
               $"[WhatsNew]\r\nVersion=99999999\r\n\r\n[Patreon]\r\nSnoozeCounter=0\r\nSnoozeDate={day}\r\n";
    }

    /// <summary>The real cleaner: copies the masters beside the scratch copy (copies, never links: xEdit must not reach
    /// the originals), writes a plugins.txt of masters + plugin and <see cref="XEditSettings"/>, runs xEdit with <see cref="XEditArguments"/> and returns
    /// its log.</summary>
    public static Cleaner XEditCleaner(string exe, TimeSpan timeout) => r =>
    {
        var data = Path.Combine(r.WorkDir, "Data");
        foreach (var (name, path) in r.Masters)
        {
            var dest = Path.Combine(data, name);
            if (!File.Exists(dest)) File.Copy(path, dest);
        }
        File.WriteAllLines(Path.Combine(r.WorkDir, "plugins.txt"), r.Masters.Select(m => "*" + m.Name).Append("*" + r.Plugin));
        File.WriteAllText(Path.Combine(r.WorkDir, "plugins.sseviewsettings"), XEditSettings(DateTime.Now));
        var psi = new ProcessStartInfo(exe, XEditArguments(r))
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"xEdit did not start: {exe}");
        Concord.Core.Util.ChildInput.Close(proc);
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeout))
        {
            try { proc.Kill(true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"xEdit ran longer than {timeout.TotalMinutes:0} minutes and was stopped");
        }
        var log = Path.Combine(r.WorkDir, "xedit.log");
        var text = (File.Exists(log) ? File.ReadAllText(log) : "") + "\n" + outTask.Result + "\n" + errTask.Result;
        return new CleanRun(proc.ExitCode, text);
    };
}
