using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>Settings of one workspace (one per MO2 profile). ConcordVersion is the cache format key; Release is the
/// Concord release that last made or reopened it (what a bug report should name).</summary>
public sealed record WorkspaceConfig(string Instance, string Profile, string Created, string ConcordVersion, string? Release = null);

/// <summary>The per-profile workspace: cache, answers, decisions, staging, runs, backups.
/// Default location: &lt;MO2 instance&gt;\Concord\&lt;profile&gt;. Nothing from different profiles ever mixes.</summary>
public sealed class Workspace
{
    public const string Version = "0.1.0-m1";
    public string Root { get; }
    public WorkspaceConfig Config { get; }

    public string CacheDir => Path.Combine(Root, "cache");
    public string CatalogDir => Path.Combine(Root, "catalog");
    public string StateDir => Path.Combine(Root, "state");
    public string AnswersDir => Path.Combine(Root, "answers");
    public string DecisionsDir => Path.Combine(Root, "decisions");
    public string StagingDir => Path.Combine(Root, "staging");
    public string RunsDir => Path.Combine(Root, "runs");
    public string BackupsDir => Path.Combine(Root, "backups");

    private Workspace(string root, WorkspaceConfig cfg)
    {
        Root = root;
        Config = cfg;
    }

    public static string DefaultRoot(Instance inst, string profile) => Path.Combine(inst.Path, "Concord", profile);

    /// <summary>Create (or reopen) the workspace for a profile.</summary>
    public static Workspace Init(Instance inst, string profile, string? root = null)
    {
        root = Path.GetFullPath(root ?? DefaultRoot(inst, profile));
        var cfgPath = Path.Combine(root, "workspace.json");
        var cfg = Json.Read<WorkspaceConfig>(cfgPath);
        var release = Live.CompanionPackage.ConcordVersion();
        if (cfg == null)
        {
            cfg = new WorkspaceConfig(inst.Path, profile, DateTime.Now.ToString("s"), Version, release);
            Json.Write(cfgPath, cfg);
        }
        else if (cfg.Release != release && string.Equals(cfg.Profile, profile, StringComparison.OrdinalIgnoreCase))
        {
            cfg = cfg with { Release = release };
            Json.Write(cfgPath, cfg);
        }
        else if (!string.Equals(cfg.Profile, profile, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"workspace {root} belongs to profile '{cfg.Profile}', not '{profile}'");
        }
        var ws = new Workspace(root, cfg);
        Vfs.VirtualData.IndexCacheDir = ws.CacheDir;
        foreach (var d in new[] { ws.CacheDir, ws.CatalogDir, ws.StateDir, ws.AnswersDir, ws.DecisionsDir, ws.StagingDir, ws.RunsDir, ws.BackupsDir })
            Directory.CreateDirectory(d);
        // a folder the user named may hold a README.txt of its own: only Concord's is written again (review S3)
        if (OwnReadme(Path.Combine(root, "README.txt"))) Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(root, "README.txt"),
            "Concord workspace for MO2 profile '" + profile + "'.\n" +
            "cache\\      file hash and archive index caches (safe to delete; makes the next run slower)\n" +
            "catalog\\    per-mod analyses, keyed by fingerprint\n" +
            "state\\      the last run's inventory, dependency graph and health findings\n" +
            "answers\\    your questionnaire answers\n" +
            "decisions\\  decided values, with reasons\n" +
            "staging\\    built files waiting to be delivered\n" +
            "runs\\       one folder per run: log and what changed\n" +
            "backups\\    every file Concord touched, saved before it was touched\n");
        return ws;
    }

    /// <summary>README.txt is missing, or its first line is the one Concord writes.</summary>
    private static bool OwnReadme(string file)
    {
        if (!File.Exists(file)) return !Directory.Exists(file);
        try
        {
            using var rd = new StreamReader(file);
            return rd.ReadLine()?.StartsWith("Concord workspace for MO2 profile", StringComparison.Ordinal) == true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static Workspace Open(string root)
    {
        root = Path.GetFullPath(root);
        var cfg = Json.Read<WorkspaceConfig>(Path.Combine(root, "workspace.json"))
                  ?? throw new FileNotFoundException($"no workspace.json in {root} - run 'concord init' first");
        var ws = new Workspace(root, cfg);
        Vfs.VirtualData.IndexCacheDir = ws.CacheDir; // one command = one workspace: its archive index cache
        return ws;
    }

    public string IgnoreFile => Path.Combine(Root, "ignore.txt");

    /// <summary>Mod folder names the analysis treats as disabled (ignore.txt: one per line, '#' starts a comment).</summary>
    public List<string> IgnoredMods() => File.Exists(IgnoreFile)
        ? File.ReadLines(IgnoreFile).Select(l => (l.Contains('#') ? l[..l.IndexOf('#')] : l).Trim()).Where(l => l.Length > 0).ToList()
        : [];

    public void SetIgnoredMods(IEnumerable<string> mods)
    {
        var lines = new List<string>
        {
            "# Mods Concord treats as disabled although MO2 has them enabled (one MO2 mod folder name per line).",
            "# Their files, archives and plugins are left out of every analysis. Typical use: a mod still in development.",
        };
        lines.AddRange(mods.Distinct(StringComparer.OrdinalIgnoreCase));
        Concord.Core.Util.AtomicFile.WriteAllLines(IgnoreFile, lines);
    }

    /// <summary>This workspace's MO2 profile, with the ignore list applied.</summary>
    /// <summary>Mods to treat as enabled at top priority for this run only (--with): checking a mod before enabling it.</summary>
    public List<string> AssumeEnabled { get; } = [];

    public Profile OpenProfile(Instance inst) => inst.Profile(Config.Profile, IgnoredMods(), AssumeEnabled);

    /// <summary>A new run folder: runs\yyyyMMdd-HHmmss-&lt;command&gt;.</summary>
    public string NewRunDir(string command)
    {
        var d = Path.Combine(RunsDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{command}");
        Directory.CreateDirectory(d);
        return d;
    }
}
