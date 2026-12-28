using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>One file of a deploy list: where it goes, the hash before (null = a new file), the hash after (null = a
/// removal), and what the live file is now.</summary>
public sealed record DeployItem(int Line, string Path, string? Old, string? New, string? Live, string State, string Why);

public sealed class DeployCheckReport
{
    public string File { get; set; } = "";
    public string? Root { get; set; }
    public List<DeployItem> Items { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>`concord deploy check FILE`: a lane's DEPLOY.md / DEPLOY_LIST.txt against the live files, read-only. Each
/// line naming a path and sha256 hashes ("| path | old | new |" tables, "path old=... new=...", "path new SHA",
/// "path same SHA") is checked: DEPLOYED (live = new), NOT-YET (live = old), MISSING, CHANGED-SINCE (neither: someone
/// else changed the file - look before deploying), REMOVED (a removal done). The live root comes from --root, else a
/// "Live mod:" / "Live folder:" / "mod folder:" line, else the path itself when absolute.</summary>
public static class DeployCheck
{
    private static readonly Regex Sha = new(@"\b[0-9a-fA-F]{64}\b", RegexOptions.Compiled);
    private static readonly Regex RootLine = new(@"(?i)\b(?:live mod|live folder|mod folder|live root|target)\s*:\s*`?(?<p>[A-Za-z]:[\\/][^`|\n]+?)`?\s*(?:\.(?:\s|$)|[;,(]|$)", RegexOptions.Compiled);
    private static readonly Regex PathToken = new(@"(?:[A-Za-z]:[\\/])?[^\s|`*""<>]*[\\/]?[^\s|`*""<>]+\.[A-Za-z0-9]{1,8}\b", RegexOptions.Compiled);

    public static string Sha256(string path)
    {
        using var s = System.IO.File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static (List<(int Line, string Path, string? Old, string? New)> Items, string? Root) Parse(string text)
    {
        var items = new List<(int, string, string?, string?)>();
        string? root = null;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var ln = lines[i];
            if (root == null && RootLine.Match(ln) is { Success: true } rm) root = rm.Groups["p"].Value.Trim().TrimEnd('/', '\\');
            var hashes = Sha.Matches(ln).Select(m => m.Value.ToLowerInvariant()).ToList();
            if (hashes.Count == 0) continue;
            // the path: a table's first cell, else the first token that looks like a file path (not a hash, not a url)
            string? path = null;
            if (ln.TrimStart().StartsWith('|'))
            {
                var cells = ln.Trim().Trim('|').Split('|').Select(c => c.Trim().Trim('`')).ToList();
                // a "Live target" column (an absolute path) wins over a staged copy's relative path
                path = cells.FirstOrDefault(c => Regex.IsMatch(c, @"^[A-Za-z]:[\\/]") && !Sha.IsMatch(c) && PathToken.IsMatch(c))
                       ?? cells.FirstOrDefault(c => c.Length > 0 && !Sha.IsMatch(c) && PathToken.IsMatch(c));
                if (path != null && PathToken.Match(path) is { Success: true } pm && pm.Value.Length < path.Length && !path.Contains(' ')) path = pm.Value;
            }
            path ??= PathToken.Matches(ln).Select(m => m.Value).FirstOrDefault(t => !Sha.IsMatch(t) && !t.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(t, @"^\d+(\.\d+)+$"));
            if (path == null) continue;
            string? oldH = null, newH = null;
            var low = ln.ToLowerInvariant();
            if (hashes.Count >= 2)
            {
                // "new=... old=..." in that order: the labels decide
                var oi = low.IndexOf("old", StringComparison.Ordinal);
                var ni = low.IndexOf("new", StringComparison.Ordinal);
                var first = ln.IndexOf(hashes[0], StringComparison.OrdinalIgnoreCase);
                var second = ln.IndexOf(hashes[1], StringComparison.OrdinalIgnoreCase);
                if (oi >= 0 && ni >= 0 && ni < oi && ni < first && oi > first && oi < second) (oldH, newH) = (hashes[1], hashes[0]);
                else (oldH, newH) = (hashes[0], hashes[1]);
            }
            else if (Regex.IsMatch(low, @"\b(same|unchanged)\b")) oldH = newH = hashes[0];
            else if (Regex.IsMatch(low, @"\b(old|before|live|was)\b") && !Regex.IsMatch(low, @"\bnew\b")) oldH = hashes[0];
            else newH = hashes[0];
            if (Regex.IsMatch(low, @"\b(delete|remove)d?\b") && hashes.Count == 1 && !Regex.IsMatch(low, @"\bnew\b")) (oldH, newH) = (hashes[0], null);
            items.Add((i + 1, path.Replace('\\', '/'), oldH, newH));
        }
        return (items, root);
    }

    public static DeployCheckReport Check(string file, string? root)
    {
        var (items, found) = Parse(System.IO.File.ReadAllText(file));
        var r = new DeployCheckReport { File = file, Root = root ?? found };
        if (items.Count == 0) r.Notes.Add("no line with a path and a sha256 found");
        foreach (var (line, path, oldH, newH) in items)
        {
            var live = Path.IsPathRooted(path) ? path : r.Root != null ? Path.Combine(r.Root, path) : null;
            if (live == null)
            {
                r.Items.Add(new DeployItem(line, path, oldH, newH, null, "NO-ROOT", "a relative path and no live root (--root DIR)"));
                continue;
            }
            if (!System.IO.File.Exists(live))
            {
                var state = newH == null ? "REMOVED" : oldH == null ? "NOT-YET" : "MISSING";
                r.Items.Add(new DeployItem(line, path, oldH, newH, null, state,
                    state == "REMOVED" ? "the removal is done" : state == "NOT-YET" ? "a new file, not deployed yet" : $"not found at {live}"));
                continue;
            }
            var sha = Sha256(live);
            var st = sha == newH ? (oldH == newH ? "SAME" : "DEPLOYED") : sha == oldH ? (newH == null ? "NOT-YET" : "NOT-YET") : "CHANGED-SINCE";
            var why = st switch
            {
                "DEPLOYED" => "live = new",
                "SAME" => "the list says unchanged; live matches",
                "NOT-YET" => newH == null ? "still there: the removal is not done" : "live = old: not deployed yet",
                _ => $"live {sha[..12]} is neither old nor new: changed by someone else, look before deploying",
            };
            r.Items.Add(new DeployItem(line, path, oldH, newH, sha, st, why));
        }
        return r;
    }

    public static string Summary(DeployCheckReport r)
    {
        var by = r.Items.GroupBy(i => i.State).ToDictionary(g => g.Key, g => g.Count());
        var verdict = r.Items.Count == 0 ? "NOTHING TO CHECK"
            : r.Items.All(i => i.State is "DEPLOYED" or "SAME" or "REMOVED") ? "ALL DEPLOYED"
            : r.Items.Any(i => i.State is "CHANGED-SINCE" or "MISSING" or "NO-ROOT") ? "LOOK FIRST"
            : "NOT DEPLOYED YET";
        return $"deploy check: {verdict} - {r.Items.Count} file(s): " + string.Join(", ", by.OrderBy(kv => kv.Key).Select(kv => $"{kv.Value} {kv.Key}")) +
               (r.Root != null ? $"; live root {r.Root}" : "");
    }

    public static string Render(DeployCheckReport r)
    {
        var sb = new StringBuilder("# Deploy check\n\n").AppendLine(Summary(r)).AppendLine().AppendLine($"List: {r.File}").AppendLine();
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine("| line | file | state | why | old | new | live |").AppendLine("|---|---|---|---|---|---|---|");
        foreach (var i in r.Items)
            sb.AppendLine($"| {i.Line} | {i.Path} | {i.State} | {i.Why} | {i.Old?[..12] ?? "-"} | {i.New?[..12] ?? "-"} | {i.Live?[..12] ?? "-"} |");
        return sb.ToString();
    }
}

/// <summary>What an MO2 write needs before it may run, checked only (the memory rules of the 9-18 Dec sessions as code):
/// nobody holds the write lock, MO2's own UI or tools and the game are not running (or are named), a recent backup of
/// the profile's lists exists, and the ticked-plugin count has not collapsed (a double launch once left 1198 of 3759
/// ticked). Writes nothing.</summary>
public sealed record GuardCheck(string Name, bool Ok, string What);

public sealed class GuardReport
{
    public bool Safe { get; set; }
    public List<GuardCheck> Checks { get; set; } = [];
    public int Ticked { get; set; }
    public int PluginLines { get; set; }
    public int ModsEnabled { get; set; }
}

public static class Mo2WriteGuard
{
    /// <summary>Running processes by name (no .exe), lowercase; a function so tests do not depend on the machine.</summary>
    public static HashSet<string> Running()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            try { set.Add(p.ProcessName); }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        return set;
    }

    /// <param name="lockFile">The write lock (MO2_WRITE.lock); its presence means someone writes now.</param>
    /// <param name="backupsDir">A folder of profile backups (newest one must be younger than maxBackupAge), or null to look
    /// for MO2's own backups: AutoModlistBackups\modlist_*.txt and copies of modlist.txt / plugins.txt / loadorder.txt in the
    /// profile folder (another tool's file with "backup" in its name is no backup of the lists).</param>
    /// <param name="minTicked">The fewest active plugins plugins.txt may hold (0 = not checked).</param>
    public static GuardReport Check(string profileDir, string? lockFile, string? backupsDir, int minTicked, TimeSpan maxBackupAge,
        ISet<string> running, bool mo2MayRun = false)
    {
        var r = new GuardReport();
        if (lockFile != null)
        {
            if (Mo2Lock.Holder(lockFile) is { } holder)
                r.Checks.Add(new GuardCheck("write lock", false, $"{lockFile} is held{(holder.Length > 0 ? ": " + (holder.Length > 160 ? holder[..160] : holder) : "")}"));
            else r.Checks.Add(new GuardCheck("write lock", true, $"{lockFile}: free"));
        }
        var game = new[] { "SkyrimSE", "SkyrimVR", "SkyrimSELauncher", "skse64_loader", "sksevr_loader" }.Where(running.Contains).ToList();
        r.Checks.Add(new GuardCheck("game", game.Count == 0, game.Count == 0 ? "not running" : $"running: {string.Join(", ", game)} - plugins.txt is in use"));
        var mo2 = running.Contains("ModOrganizer");
        r.Checks.Add(new GuardCheck("MO2", !mo2 || mo2MayRun, mo2 ? (mo2MayRun ? "running (a write through its own API)" : "running: it rewrites modlist.txt / plugins.txt on exit and on refresh - write through MO2, or close it") : "not running"));
        var tools = new[] { "DynDOLODx64", "TexGenx64", "xEdit", "SSEEdit", "SSEEdit64", "xEdit64", "Synthesis", "LOOT", "Pandora Behaviour Engine+", "Pandora", "BodySlide x64", "PGPatcher", "ParallaxGen", "xLODGenx64", "Nemesis Unlimited Behavior Engine" }
            .Where(running.Contains).ToList();
        r.Checks.Add(new GuardCheck("tools", tools.Count == 0, tools.Count == 0 ? "no MO2 tool running" : $"running: {string.Join(", ", tools)} - one MO2 tool at a time, nothing while a tool runs"));

        var plugins = Path.Combine(profileDir, "plugins.txt");
        if (File.Exists(plugins))
        {
            var lines = Util.LiveFile.ReadLines(plugins, out _).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
            r.PluginLines = lines.Count;
            r.Ticked = lines.Count(l => l.StartsWith('*'));
            r.Checks.Add(new GuardCheck("ticked plugins", minTicked <= 0 || r.Ticked >= minTicked,
                minTicked <= 0 ? $"{r.Ticked} of {r.PluginLines} ticked (no minimum given)" : $"{r.Ticked} of {r.PluginLines} ticked (minimum {minTicked})"));
        }
        else r.Checks.Add(new GuardCheck("ticked plugins", false, $"no plugins.txt in {profileDir}"));
        var modlist = Path.Combine(profileDir, "modlist.txt");
        if (File.Exists(modlist)) r.ModsEnabled = File.ReadLines(modlist).Count(l => l.StartsWith('+') && !l.EndsWith("_separator"));

        var newest = NewestBackup(profileDir, backupsDir);
        r.Checks.Add(newest == null
            ? new GuardCheck("backup", false, $"no backup of the profile's lists found ({backupsDir ?? profileDir}) - back up modlist.txt, plugins.txt, loadorder.txt first")
            : new GuardCheck("backup", DateTime.Now - newest.Value.Time <= maxBackupAge,
                $"newest {newest.Value.Path} ({newest.Value.Time:yyyy-MM-dd HH:mm}){(DateTime.Now - newest.Value.Time > maxBackupAge ? $" - older than {maxBackupAge.TotalHours:0} h: back up again" : "")}"));
        r.Safe = r.Checks.All(c => c.Ok);
        return r;
    }

    private static (string Path, DateTime Time)? NewestBackup(string profileDir, string? backupsDir)
    {
        IEnumerable<FileSystemInfo> c;
        if (backupsDir != null)
        {
            if (!Directory.Exists(backupsDir)) return null;
            var d = new DirectoryInfo(backupsDir);
            c = d.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly);
        }
        else
        {
            if (!Directory.Exists(profileDir)) return null;
            // MO2's automatic backups (AutoModlistBackups\modlist_<date>.txt) and copies of the lists next to them
            // (modlist.txt.<date>.bak, plugins.txt.bak, loadorder.txt.bak_*); never another tool's *.backup file
            var lists = new Regex(@"(?i)^(modlist|plugins|loadorder)(\.txt.+|[_-].+\.txt)$");
            var auto = Path.Combine(profileDir, "AutoModlistBackups");
            c = new DirectoryInfo(profileDir).EnumerateFiles().Where(f => lists.IsMatch(f.Name))
                .Concat(Directory.Exists(auto) ? new DirectoryInfo(auto).EnumerateFiles().Where(f => lists.IsMatch(f.Name)) : []);
        }
        var newest = c.OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
        return newest == null ? null : (newest.FullName, newest.LastWriteTime);
    }

    public static string Summary(GuardReport r) =>
        $"MO2 write guard: {(r.Safe ? "SAFE to write" : "NOT SAFE")} - " + string.Join("; ", r.Checks.Where(c => !c.Ok).Select(c => $"{c.Name}: {c.What}")) +
        (r.Safe ? $"{r.Ticked} plugins ticked, {r.ModsEnabled} mods enabled" : "");

    public static string Render(GuardReport r)
    {
        var sb = new StringBuilder("# MO2 write guard (checks only)\n\n").AppendLine(Summary(r)).AppendLine();
        foreach (var c in r.Checks) sb.AppendLine($"- [{(c.Ok ? "ok" : "NO")}] {c.Name}: {c.What}");
        return sb.ToString();
    }
}
