using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>Where an AI may point a file Concord writes (review C2). From the command line the user names the path
/// themselves; through this server the AI does, so a path that could land on any file is kept to where it belongs:
/// release check out= inside the workspace or a folder it checks, as a new .md / .txt file or over an earlier report, mo2 lock= a *.lock file, library export to= inside the
/// workspace or the MO2 instance folder, --out of catalog, author, patches, installs and plugin a new file or folder inside
/// the workspace (review M1: patches --out wrote over an MO2 plugins.txt).</summary>
public static partial class McpServer
{
    /// <summary>The refusal for a call whose report / lock / export path lies outside where it belongs; null when it is fine
    /// (or names no such path).</summary>
    internal static string? PathRefusal(string[] cmd, string? workspace)
    {
        string? Opt(string name)
        {
            // the last one, as the program reads it (review S2: mods=["--to", WORKSPACE] hid the real to=); --out=F counts too,
            // and so does --OUT
            for (var i = cmd.Length - 1; i >= 0; i--)
            {
                if (cmd[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return i + 1 < cmd.Length ? cmd[i + 1] : null;
                if (cmd[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) return cmd[i][(name.Length + 1)..];
            }
            return null;
        }
        switch (cmd)
        {
            case ["release", "check", ..] when Opt("--out") is { Length: > 0 } outFile:
            {
                // the release folders it checks: a folder as named, a file's or zip's own folder
                var allowed = cmd.Skip(2).TakeWhile(x => !x.StartsWith("--"))
                    .Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(Path.GetFullPath(p)))
                    .Where(p => p is { Length: > 0 }).Select(p => p!).ToList();
                if (workspace is { Length: > 0 }) allowed.Add(workspace);
                if (allowed.Any(a => Inside(outFile, a))) return NotAReport(outFile);
                return $"out= '{outFile}' is outside the workspace and the release folders this check reads, so nothing was " +
                       "written. Leave out= away (the report goes into the workspace's state folder) or name a file inside one of them.";
            }
            case ["catalog" or "author" or "patches" or "installs" or "plugin", ..] when Opt("--out") is { Length: > 0 } made:
                return workspace is { Length: > 0 } && Inside(made, workspace)
                    ? File.Exists(made) ? $"--out '{made}' exists already, so nothing was written. Name a new file." : null
                    : $"--out '{made}' is outside the workspace, so nothing was written. Name a new file or folder inside it" +
                      (workspace is { Length: > 0 } ? $" ({workspace})." : "; no workspace was found (concord init makes one).") +
                      " The user can name any folder from the command line.";
            case ["mo2", ..] when Opt("--lock") is { Length: > 0 } lockFile:
                return Concord.Core.Verify.Mo2Lock.Known(lockFile, Environment.GetEnvironmentVariable("CONCORD_MO2_LOCK"), PrivatePack.Setting("mo2_lock")) ? null
                    : $"lock= '{lockFile}' is {(lockFile.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ? "no MO2 lock Concord knows" : "not a .lock file")}, so nothing was done. " +
                      "Leave lock= away (MO2_WRITE.lock in the instance folder, or the user's CONCORD_MO2_LOCK) or name the lock file the user's " +
                      "sessions use: one named MO2_WRITE.lock, or one there now that starts with FREE or HELD by.";
            case ["library", "export", ..] or ["library", "decisions", "export", ..] when Opt("--to") is { Length: > 0 } to:
            {
                var allowed = new List<string>();
                if (workspace is { Length: > 0 })
                {
                    allowed.Add(workspace);
                    try
                    {
                        if (Json.Read<WorkspaceConfig>(Path.Combine(workspace, "workspace.json"))?.Instance is { Length: > 0 } inst) allowed.Add(inst);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
                }
                if (allowed.Any(a => Inside(to, a))) return null;
                return $"to= '{to}' is outside the workspace and the MO2 instance folder, so nothing was written. Leave to= away " +
                       "(the instance's own library) or name a folder inside one of them; the user can export anywhere from the command line.";
            }
            default:
                return null;
        }
    }

    /// <summary>Why the release report may not go to this file (review S4): the AI names both the checked folder and out=, so
    /// the place alone says little. A report is a .md or .txt file, and one already there must be an earlier release
    /// report: its first line is the report's title. From the command line the user may name any file (a backup is kept).</summary>
    internal static string? NotAReport(string outFile)
    {
        if (Path.GetExtension(outFile).ToLowerInvariant() is not (".md" or ".txt"))
            return $"out= '{outFile}' is not a .md or .txt file, so nothing was written. Leave out= away (the report goes into the " +
                   "workspace's state folder) or name a .md file.";
        try
        {
            if (Directory.Exists(outFile)) return $"out= '{outFile}' is a folder, so nothing was written. Name a .md file.";
            if (!File.Exists(outFile)) return null;
            using var rd = new StreamReader(outFile);
            if (rd.ReadLine() == Concord.Core.Deliver.ReleaseCheck.Title) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return $"out= '{outFile}' already exists and is not an earlier release report, so nothing was written. Name a new file, or " +
               "leave out= away (the report goes into the workspace's state folder).";
    }

    /// <summary>path is folder or lies under it (full paths, any case, no "..").</summary>
    internal static bool Inside(string path, string folder)
    {
        try
        {
            var p = Path.GetFullPath(path).TrimEnd('\\', '/');
            var f = Path.GetFullPath(folder).TrimEnd('\\', '/');
            return p.Equals(f, StringComparison.OrdinalIgnoreCase) || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
