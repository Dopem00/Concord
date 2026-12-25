using Concord.Core.Mo2;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>Settings of one workspace (one per MO2 profile). ConcordVersion is the cache format key; Release is the
/// Concord release that last made or reopened it (what a bug report should name). Moved: the MO2 folders this workspace
/// lay in before it was copied or moved here; its undo records still name them (Json.Rebase).</summary>
public sealed record WorkspaceConfig(string Instance, string Profile, string Created, string ConcordVersion, string? Release = null, List<string>? Moved = null);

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
        // a workspace that came along with a copied or moved MO2 folder names the old one: it works on the list it lies in
        // (OwnInstance), and one kept elsewhere never changes to another MO2 behind the user's back
        if (cfg != null && !SameFolder(cfg.Instance, inst.Path))
        {
            if (!(OwnInstance(root) is { } own && SameFolder(own, inst.Path)) && File.Exists(Path.Combine(cfg.Instance, "ModOrganizer.ini")))
                throw new InvalidOperationException($"workspace {root} belongs to the MO2 in {cfg.Instance}, not to {inst.Path}: name another folder with --workspace");
            cfg = MovedTo(cfg, inst.Path);
            Json.Write(cfgPath, cfg);
        }
        if (cfg == null)
        {
            cfg = new WorkspaceConfig(inst.Path, profile, DateTime.UtcNow.ToString("s") + "Z", Version, release);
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
        Json.Rebase(root, cfg.Moved, cfg.Instance);
        var ws = new Workspace(root, cfg);
        Vfs.VirtualData.IndexCacheDir = ws.CacheDir;
        foreach (var d in new[] { ws.CacheDir, ws.CatalogDir, ws.StateDir, ws.AnswersDir, ws.DecisionsDir, ws.StagingDir, ws.RunsDir, ws.BackupsDir })
            Directory.CreateDirectory(d);
        // a folder the user named may hold a README.txt of its own: only Concord's is written again (review S3)
        if (OwnReadme(Path.Combine(root, "README.txt"))) Concord.Core.Util.AtomicFile.WriteAllText(Path.Combine(root, "README.txt"),
            "Concord workspace for MO2 profile '" + profile + "'.\n" +
            "cache\\      file list, file hash and archive index caches (safe to delete; makes the next run slower)\n" +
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
    internal static bool OwnReadme(string file)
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
        if (OwnInstance(root) is { } own && !SameFolder(own, cfg.Instance))
        {
            cfg = MovedTo(cfg, own);
            // kept, so that a copy of this copy still knows the first folder; one that cannot be written works from memory
            try { Json.Write(Path.Combine(root, "workspace.json"), cfg); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        }
        Json.Rebase(root, cfg.Moved, cfg.Instance);
        var ws = new Workspace(root, cfg);
        Vfs.VirtualData.IndexCacheDir = ws.CacheDir; // one command = one workspace: its archive index cache
        return ws;
    }

    /// <summary>The MO2 folder a workspace in the default place (&lt;MO2&gt;\Concord\&lt;profile&gt;) lies in; null for one kept
    /// elsewhere. A copy of a whole MO2 folder brings its workspace along, and that one must never write to the original.</summary>
    internal static string? OwnInstance(string root) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) is { } notes && Path.GetFileName(notes).Equals("Concord", StringComparison.OrdinalIgnoreCase) &&
        Path.GetDirectoryName(notes) is { } mo2 && File.Exists(Path.Combine(mo2, "ModOrganizer.ini")) ? mo2 : null;

    /// <summary>The settings of a workspace that came along to another MO2 folder: it works on that one, and remembers the one before.</summary>
    private static WorkspaceConfig MovedTo(WorkspaceConfig cfg, string instance) => cfg with
    {
        Instance = instance,
        Moved = [.. (cfg.Moved ?? []).Append(cfg.Instance).Where(m => !SameFolder(m, instance)).Distinct(StringComparer.OrdinalIgnoreCase)],
    };

    /// <summary>Why a change recorded in this workspace must not be taken back from it: the file or folder it wrote lies outside
    /// the MO2 folder the workspace lies in (a copy brought the record along). Null when it is in there, or for a workspace kept
    /// elsewhere. otherMo2Only: a path that is in no MO2 folder at all is fine (the user named it).</summary>
    public static string? Elsewhere(string stateDir, string? path, bool otherMo2Only = false)
    {
        if (string.IsNullOrEmpty(path) || Path.GetDirectoryName(Path.GetFullPath(stateDir)) is not { } root || OwnInstance(root) is not { } own || Inside(path, own)) return null;
        var inst = new Instance(own);
        if (Inside(path, inst.ModsDir) || Inside(path, inst.ProfilesDir) || Inside(path, inst.OverwriteDir)) return null;
        if (otherMo2Only)
        {
            var d = Path.GetDirectoryName(Path.GetFullPath(path));
            while (d != null && !File.Exists(Path.Combine(d, "ModOrganizer.ini"))) d = Path.GetDirectoryName(d);
            if (d == null) return null;
        }
        return $"it was made in another MO2 folder ({path}), not in this one ({own})";
    }

    private static bool Inside(string path, string folder) =>
        (Path.GetFullPath(path) + "\\").StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + "\\", StringComparison.OrdinalIgnoreCase);

    internal static bool SameFolder(string a, string b) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public string IgnoreFile => Path.Combine(Root, "ignore.txt");

    /// <summary>Mod folder names the analysis treats as disabled (ignore.txt: one per line; a line with '#' in front is a
    /// comment, and so is what follows a '#' with a space on both sides: "Armor #2" is a mod's name).</summary>
    public List<string> IgnoredMods() => File.Exists(IgnoreFile)
        ? File.ReadLines(IgnoreFile).Select(l => l.Trim()).Select(l => (l.StartsWith('#') ? "" : l.IndexOf(" # ", StringComparison.Ordinal) is var i and > 0 ? l[..i] : l).Trim()).Where(l => l.Length > 0).ToList()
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

    /// <summary>Another profile, read the way OpenProfile reads the played one.</summary>
    public Profile SeenAsBuilt(Profile other) => other.Instance.Profile(other.Name, IgnoredMods(), AssumeEnabled);

    /// <summary>A new run folder: runs\yyyyMMdd-HHmmss-&lt;command&gt;.</summary>
    public string NewRunDir(string command)
    {
        var d = Path.Combine(RunsDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{command}");
        Directory.CreateDirectory(d);
        return d;
    }
}
