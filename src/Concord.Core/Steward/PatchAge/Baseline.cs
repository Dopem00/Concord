// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/baseline.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; Concord downloads nothing itself: SkySteward's Nexus download-link request (an API
// key) is not ported, because Concord asks Nexus without a key and only on the user's word. In its place the stage
// names the exact file to download (page link, file id, expected size) and stays a gap until the user supplies the
// archive. 7-Zip is found like Concord's other tools and gets its arguments as a list.

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using static Concord.Core.Steward.PatchAge.Age;

namespace Concord.Core.Steward.PatchAge;

/// <summary>Obtain one identified comparison plugin outside MO2: from an archive the caller names, or from an archive the
/// installation ledger recorded with a matching SHA-256. 7-Zip streams only that plugin into a private evidence folder;
/// no installer and no archive member is run, and no archive-controlled path is used as a destination.</summary>
public static class Baseline
{
    /// <summary>The 7-Zip program (tests and the CLI's --7z may set it); null = find it (Concord's tools, PATH, its
    /// install folder).</summary>
    public static string? SevenZipOverride;

    /// <summary>The Nexus page link that offers exactly this file.</summary>
    public static string FileLink(int mod, int file) =>
        $"https://www.nexusmods.com/skyrimspecialedition/mods/{mod}?tab=files&file_id={file}";

    /// <summary>What to download, on the user's yes, when no archive is held: never fetched here.</summary>
    internal static JsonObject DownloadRequest(JsonObject release)
    {
        int? mod = Int(release["modId"]), fid = Int(release["fileId"]);
        Require(mod is > 0 && fid is > 0, "Invalid Nexus file identity.");
        Require(Str(release["status"]) is "retired" or "live", "This file was removed. Supply a retained archive.");
        return new JsonObject
        {
            ["modId"] = mod, ["fileId"] = fid, ["name"] = Str(release["name"]), ["version"] = Str(release["version"]),
            ["uploadedUtc"] = Str(release["uploadedUtc"]), ["sizeInBytes"] = release["sizeInBytes"]?.DeepClone(),
            ["url"] = FileLink(mod!.Value, fid!.Value),
        };
    }

    /// <summary>An earlier ledger event may still point at the exact download, even after Replace.</summary>
    internal static (string Path, string Sha256)? Retained(IInstallHistory? history, JsonObject? expected, JsonObject release)
    {
        if (history == null) return null;
        if (expected != null)
            Require(Str(history.Evidence["sha256"]) == Str(expected["sha256"]), "The installation history changed. Repeat the age check.");
        foreach (var archive in history.ArchivesNewestFirst())
        {
            if (archive["nexus"] is not JsonObject nid) continue;
            if (!string.Equals(Str(nid["game"]), "skyrimspecialedition", StringComparison.OrdinalIgnoreCase)
                || Int(nid["modId"]) != Int(release["modId"]) || Int(nid["fileId"]) != Int(release["fileId"])) continue;
            if (Str(archive["path"]) is { Length: > 0 } path && File.Exists(path) && Str(archive["sha256"]) is { } sha && FileDigest(path) == sha)
                return (path, sha);
        }
        return null;
    }

    /// <summary>7z.exe by lane 1's one rule (PatchFind.SevenZip.Find: the tool table, PATH, 7-Zip's install folder).</summary>
    public static string? FindSevenZip() => SevenZipOverride ?? PatchFind.SevenZip.Find();

    static (int Exit, byte[] Out) Run(string exe, IEnumerable<string> args, Stream? into = null, int timeoutMs = 300_000)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new IOException("7-Zip could not be started");
        p.StandardInput.Close();
        var err = p.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var buffer = into == null ? new MemoryStream() : null;
        var copy = p.StandardOutput.BaseStream.CopyToAsync(into ?? buffer!);
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            throw new IOException("7-Zip did not finish in time");
        }
        copy.Wait();
        err.Wait();
        return (p.ExitCode, buffer?.ToArray() ?? []);
    }

    /// <summary>7-Zip sends a single member to the destination file. Returns the member's path inside the archive.</summary>
    internal static string Extract(string archive, string name, string destination, string? member = null)
    {
        var exe = FindSevenZip();
        Require(exe != null, "7-Zip was not found. Install it, put 7z on PATH or tell Concord where it is.");
        Require(name == Path.GetFileName(name) && name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0
                && Path.GetExtension(name).ToLowerInvariant() is ".esm" or ".esp" or ".esl", "Invalid comparison plugin filename.");
        var (exit, listing) = Run(exe!, ["l", "-slt", "-ba", "-sccUTF-8", "--", archive], timeoutMs: 120_000);
        Require(exit == 0, "7-Zip could not list the archive. Check the download.");
        var paths = Encoding.UTF8.GetString(listing).Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => l.StartsWith("Path = ", StringComparison.Ordinal)).Select(l => l[7..]).ToList();
        var matches = paths.Where(p => p.Replace('\\', '/').Split('/')[^1].Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (member != null) matches = matches.Where(p => p.Replace('\\', '/') == member.Replace('\\', '/')).ToList();
        Require(matches.Count == 1, "No unique plugin in the archive. Check the installer variant and specify its member.");
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
        {
            (exit, _) = Run(exe!, ["e", "-so", "-spd", "--", archive, matches[0]], output);
        }
        Require(exit == 0 && new FileInfo(destination).Length >= 24, "The comparison plugin could not be extracted. Check the archive.");
        return matches[0];
    }

    /// <summary>Use an explicit archive, then a hash-matched ledger copy, in order; with request = true and neither, name
    /// the exact file to download on the user's yes. Never a different file in its place. The result has path and sha256,
    /// or a gap.</summary>
    public static JsonObject Stage(string directory, string name, JsonObject release, string? archive = null, string? member = null,
        IInstallHistory? history = null, JsonObject? historyEvidence = null, bool request = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
        Require(!Directory.Exists(directory) && !File.Exists(directory), $"{directory} already exists");
        Directory.CreateDirectory(directory);
        var result = new JsonObject { ["modId"] = Int(release["modId"]), ["fileId"] = Int(release["fileId"]) };
        var temp = Path.Combine(directory, ".scratch-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            string? expected = null;
            string method;
            if (archive != null)
            {
                archive = Path.GetFullPath(archive);
                method = "caller-supplied";
            }
            else if (Retained(history, historyEvidence, release) is { } cached)
            {
                (archive, expected) = cached;
                method = "ledger-sha256";
            }
            else if (request)
            {
                result["download"] = DownloadRequest(release);
                result["gap"] = "No retained archive: Concord downloads nothing on its own. On the user's yes, download exactly this file " +
                                "from the link and run the review again with --archive.";
                return result;
            }
            else return With(result, ("gap", "No retained archive was established. Supply one or request a download."));
            result["sizeInBytes"] = new FileInfo(archive).Length;
            if (Long(release["sizeInBytes"]) is { } want && want > 0)
                Require(new FileInfo(archive).Length == want, "The archive size differs from the selected Nexus file. Verify its identity.");
            var digest = FileDigest(archive);
            Require(expected == null || digest == expected, "The retained archive changed. Repeat the check.");
            result["method"] = method;
            result["archiveSha256"] = digest;
            result["archivePath"] = archive;
            var plugin = Path.Combine(temp, "member");
            result["member"] = Extract(archive, name, plugin, member);
            Require(FileDigest(archive) == digest, "The archive changed during extraction. Repeat the check.");
            var target = Path.Combine(directory, name);
            result["sha256"] = FileDigest(plugin);
            File.Move(plugin, target);
            result["path"] = target;
        }
        catch (Exception e) when (e is AgeRefusal or IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            result["gap"] = e.Message;
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return result;
    }
}
