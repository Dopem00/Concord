using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Util;

namespace Concord.Core.Verify;

/// <summary>ReSaver++'s Papyrus report of one save, as Concord reads it from resaverpp-cli's plain analysis (no action).</summary>
public sealed class ReSaverReport
{
    public string Version { get; set; } = "";
    public string Exe { get; set; } = "";
    public string Copy { get; set; } = "";
    public string RawFile { get; set; } = "";
    public Dictionary<string, long> Counts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Findings { get; set; } = [];
    public List<NameCount> ThreadsByScript { get; set; } = [];
    public List<NameCount> ThreadsByFrame { get; set; } = [];
    public List<NameCount> Suspended { get; set; } = [];
    public List<NameCount> Floods { get; set; } = [];
    public double Seconds { get; set; }
    public string? Error { get; set; }

    public long Count(string key) => Counts.GetValueOrDefault(key);
}

/// <summary>ReSaver++ (tonycubed2, Nexus 196293) as the offline save tool beside Concord: its command-line tool reads a
/// save's Papyrus section (threads, suspended stacks, unattached / undefined instances, script-call floods) and cleans a
/// COPY. Concord runs it only on copies in the workspace; the original save is read once to copy it and checked unchanged
/// after. Cleaning is a separate command that needs the user's yes.</summary>
public static partial class ReSaver
{
    public const string CliName = "resaverpp-cli.exe";
    public const string GuiName = "ReSaverPP.exe";
    public static string Where => $"ReSaver++ on Nexus Mods (Skyrim Special Edition mod 196293): unzip it into its own folder inside Concord's tools folder " +
                                  $"({Setup.ToolFinder.OwnFolder("resaver")}), or point Concord at resaverpp-cli.exe with concord tools set resaver <path> " +
                                  "(also: --resaver, CONCORD_RESAVER, or ReSaverPP.exe as an MO2 executable)";

    /// <summary>The resaverpp-cli.exe to use: given, the path set with `concord tools set resaver`, Concord's tools folder,
    /// a ReSaver++ / ReSaverPP folder next to Concord's folder, CONCORD_RESAVER, a private pack's "resaver", an MO2
    /// executable of the instance whose binary is ReSaverPP.exe / resaverpp-cli.exe (its folder), PATH. Null when none.</summary>
    public static string? Find(string? given, string? mo2Instance) => Cli(given) ?? Locate(mo2Instance).Path;

    /// <summary>The same search, with where it was found in words (the setup row's "found in": "the path you set" is
    /// what the window shows as Set by you).</summary>
    public static Setup.ToolFinder.Found Locate(string? mo2Instance) => Setup.ToolFinder.Find("resaver",
        ("CONCORD_RESAVER", () => Cli(Environment.GetEnvironmentVariable("CONCORD_RESAVER"))),
        ("a private pack", () => Cli(PrivatePack.Setting("resaver"))),
        ("MO2's list of programs", () => InMo2(mo2Instance)),
        ("PATH", () => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => Cli(Path.Combine(d, CliName))).FirstOrDefault(p => p != null)));

    /// <summary>MO2's own list of programs ([customExecutables] in the instance's ModOrganizer.ini, read only): an entry
    /// whose binary is ReSaverPP.exe or resaverpp-cli.exe, as the CLI in that folder.</summary>
    public static string? InMo2(string? mo2Instance)
    {
        if (mo2Instance == null || !File.Exists(Path.Combine(mo2Instance, "ModOrganizer.ini"))) return null;
        foreach (var line in File.ReadLines(Path.Combine(mo2Instance, "ModOrganizer.ini")))
            if (BinaryLine().Match(line) is { Success: true } m && Cli(m.Groups[1].Value.Replace("/", "\\")) is { } p) return p;
        return null;
    }

    [GeneratedRegex(@"^\d+\\binary=(.+(?:ReSaverPP|resaverpp-cli)\.exe)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BinaryLine();

    /// <summary>A path (the CLI, the GUI beside it, or their folder) to the CLI, when it exists. Only a file named
    /// resaverpp-cli.exe is ever returned (review B2): Concord starts what this names, so no other program can stand in.</summary>
    internal static string? Cli(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim().Trim('"');
        if (Directory.Exists(path)) path = Path.Combine(path, CliName);
        else if (Path.GetFileName(path).Equals(GuiName, StringComparison.OrdinalIgnoreCase)) path = Path.Combine(Path.GetDirectoryName(path)!, CliName);
        if (!Path.GetFileName(path).Equals(CliName, StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(path) ? Path.GetFullPath(path) : null;
    }

    /// <summary>The version the CLI names in its help ("ReSaver++ version 111"), or null.</summary>
    public static string? Version(string exe)
    {
        var (code, text) = Run(exe, ["--help"], TimeSpan.FromSeconds(20));
        return VersionLine().Match(text) is { Success: true } m ? m.Groups[1].Value : code == 0 ? "?" : null;
    }

    [GeneratedRegex(@"ReSaver\+\+ version (\S+)")]
    private static partial Regex VersionLine();

    /// <summary>Copies a save and its co-save into a folder (the copy has the save's own file name).</summary>
    public static string CopySave(string ess, string dir)
    {
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, Path.GetFileName(ess));
        // the copy is removed after the run: it must never be the save itself
        if (File.Exists(copy) && SameFile(ess, copy))
            throw new InvalidOperationException($"{ess} lies in the folder Concord makes its copies in. Move the save to another folder first");
        AtomicFile.Copy(ess, copy);
        var skse = Path.ChangeExtension(ess, ".skse");
        if (File.Exists(skse)) AtomicFile.Copy(skse, Path.ChangeExtension(copy, ".skse"));
        return copy;
    }

    /// <summary>Two paths to one file: the same path, or (a folder link, a short name) one that cannot be opened for writing
    /// while the other is held. When in doubt it is the same file.</summary>
    private static bool SameFile(string a, string b)
    {
        if (Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase)) return true;
        using var held = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { using var w = new FileStream(b, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>ReSaver++'s analysis of a COPY of the save (made in workDir): counts, findings, floods, the thread tables.
    /// The original's sha256 is compared before and after: a change throws.</summary>
    public static ReSaverReport Report(string exe, string ess, string workDir, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        var before = Ledger.Sha256(ess);
        var copy = CopySave(ess, workDir);
        int code;
        string text;
        try { (code, text) = Run(exe, [copy], timeout); }
        finally
        {
            // the copy served this one run (its whole report stays in raw): removed, so cache\resaver holds no save per
            // save read - also when the run throws
            foreach (var f in new[] { copy, Path.ChangeExtension(copy, ".skse") })
                try { if (File.Exists(f)) File.Delete(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // in use: the next run replaces it
        }
        var raw = Path.Combine(workDir, Path.GetFileNameWithoutExtension(ess) + ".resaver.txt");
        AtomicFile.WriteAllText(raw, text);
        if (Ledger.Sha256(ess) != before) throw new IOException($"{ess} changed while ReSaver++ read a copy of it (the game saved over it?) - run again");
        var r = Parse(text);
        (r.Exe, r.Copy, r.RawFile, r.Seconds) = (exe, copy, raw, Math.Round(sw.Elapsed.TotalSeconds, 1));
        if (code != 0 && r.Counts.Count == 0) r.Error = $"resaverpp-cli exit {code}: {FirstLine(text)}";
        return r;
    }

    private static string FirstLine(string text) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "(no output)";

    /// <summary>The plain report: "Name 123 | Name 45" count lines, FINDINGS bullets, and tables of "  count  name" under
    /// their titles.</summary>
    public static ReSaverReport Parse(string text)
    {
        var r = new ReSaverReport();
        List<NameCount>? table = null;
        var inFindings = false;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) { inFindings = false; table = null; continue; }
            if (r.Counts.Count < 30 && line.Contains(" | ") && CountPart().Matches(line) is { Count: > 1 } parts && !line.StartsWith(' '))
            {
                foreach (Match p in parts) r.Counts[p.Groups[1].Value.Trim()] = long.Parse(p.Groups[2].Value);
                continue;
            }
            if (line.Trim() == "FINDINGS") { inFindings = true; continue; }
            if (inFindings && line.TrimStart().StartsWith('*')) { r.Findings.Add(line.TrimStart()[1..].Trim()); continue; }
            if (inFindings && line.StartsWith("    ") && r.Findings.Count > 0) { r.Findings[^1] += " " + line.Trim(); continue; }
            if (!line.StartsWith(' '))
            {
                inFindings = false;
                table = line.StartsWith("Threads by event script", StringComparison.OrdinalIgnoreCase) ? r.ThreadsByScript
                    : line.StartsWith("Threads by current frame", StringComparison.OrdinalIgnoreCase) ? r.ThreadsByFrame
                    : line.StartsWith("Suspended stacks", StringComparison.OrdinalIgnoreCase) ? r.Suspended : null;
                continue;
            }
            if (table != null && TableRow().Match(line) is { Success: true } t) table.Add(new NameCount { Name = t.Groups[2].Value.Trim(), Count = int.Parse(t.Groups[1].Value) });
        }
        foreach (var f in r.Findings)
            if (FloodLine().Match(f) is { Success: true } m) r.Floods.Add(new NameCount { Name = m.Groups[2].Value, Count = int.Parse(m.Groups[1].Value) });
        return r;
    }

    [GeneratedRegex(@"([A-Za-z][A-Za-z ]*?) (\d+)(?=\s*\||\s*$)")]
    private static partial Regex CountPart();

    [GeneratedRegex(@"^\s+(\d+)\s+(\S.*)$")]
    private static partial Regex TableRow();

    [GeneratedRegex(@"flood: (\d+) calls of (\S+?) are queued", RegexOptions.IgnoreCase)]
    private static partial Regex FloodLine();

    /// <summary>The cleaning actions offered (ReSaver++'s own Clean menu); default = the 17 Dec set.</summary>
    public static readonly string[] CleanActions = ["remove-undefined", "remove-unattached", "terminate-undefined", "remove-stranded-threads", "clear-floods"];

    /// <summary>Cleans a COPY: the save is copied into outDir, ReSaver++ writes Cleaned_&lt;name&gt;.ess beside it (with the
    /// co-save copied along), and the cleaned file is read back with a new report. The original is never opened for writing.</summary>
    public static (string Cleaned, string Log, ReSaverReport After) Clean(string exe, string ess, string outDir, IReadOnlyList<string> actions, TimeSpan timeout)
    {
        foreach (var a in actions)
            if (!CleanActions.Contains(a)) throw new InvalidOperationException($"cleaning action '{a}': one of {string.Join(", ", CleanActions)}");
        var before = Ledger.Sha256(ess);
        var copy = CopySave(ess, outDir);
        var cleaned = Path.Combine(outDir, "Cleaned_" + Path.GetFileName(ess));
        var (code, text) = Run(exe, [copy, .. actions.Select(a => "--" + a), "-o", cleaned], timeout);
        var log = Path.Combine(outDir, "clean.log");
        AtomicFile.WriteAllText(log, $"resaverpp-cli {Path.GetFileName(copy)} {string.Join(" ", actions.Select(a => "--" + a))} -o {Path.GetFileName(cleaned)}\nexit {code}\n\n{text}");
        if (Ledger.Sha256(ess) != before) throw new IOException($"{ess} changed during the cleaning of its copy (the game saved over it?) - nothing to trust; run again");
        if (code != 0 || !File.Exists(cleaned)) throw new InvalidDataException($"ReSaver++ wrote no cleaned save (exit {code}): {FirstLine(text)} - see {log}");
        var skse = Path.ChangeExtension(copy, ".skse");
        if (File.Exists(skse) && !File.Exists(Path.ChangeExtension(cleaned, ".skse"))) AtomicFile.Copy(skse, Path.ChangeExtension(cleaned, ".skse"));
        var after = Report(exe, cleaned, Path.Combine(outDir, "check"), timeout);
        return (cleaned, log, after);
    }

    /// <summary>Runs the CLI (no window), stdout + stderr, killed at the timeout.</summary>
    public static (int Code, string Text) Run(string exe, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{exe} did not start");
        Concord.Core.Util.ChildInput.Close(p);
        var sb = new StringBuilder();
        var err = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(timeout))
        {
            try { p.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            throw new TimeoutException($"resaverpp-cli did not finish within {timeout.TotalSeconds:0} s");
        }
        p.WaitForExit();
        return (p.ExitCode, sb.ToString() + (err.Length > 0 ? "\n" + err : ""));
    }

    /// <summary>The short lines for an answer: counts, floods, the first findings.</summary>
    public static List<string> Lines(ReSaverReport r, int findings = 4)
    {
        if (r.Error != null) return [$"ReSaver++: {r.Error}"];
        var l = new List<string>
        {
            $"ReSaver++ {r.Version} on a copy ({r.Seconds} s): threads {r.Count("threads"):N0}, suspended stacks {r.Count("suspended stacks"):N0}, " +
            $"function messages {r.Count("function messages"):N0}, instances {r.Count("instances"):N0} (unattached {r.Count("Unattached instances"):N0}, " +
            $"undefined {r.Count("undefined instances"):N0}; undefined scripts {r.Count("undefined scripts"):N0})",
        };
        if (r.Floods.Count > 0) l.Add("  floods: " + string.Join(", ", r.Floods.Take(5).Select(f => $"{f.Name} {f.Count}")));
        if (r.Suspended.Count > 0) l.Add("  suspended by script: " + string.Join(", ", r.Suspended.Where(s => s.Name != "<no data>").Take(5).Select(s => $"{s.Name} {s.Count}")));
        foreach (var f in r.Findings.Take(findings)) l.Add("  - " + (f.Length > 220 ? f[..220] + "..." : f));
        return l;
    }

    public static string Render(ReSaverReport r)
    {
        var sb = new StringBuilder("\n## ReSaver++ (offline, on a copy)\n\n");
        if (r.Error != null) return sb.AppendLine(r.Error).ToString();
        sb.AppendLine($"- tool: {r.Exe} (version {r.Version}); copy read (removed after the run): {r.Copy}; its whole report: {r.RawFile}");
        sb.AppendLine("- counts: " + string.Join(", ", r.Counts.Select(kv => $"{kv.Key} {kv.Value:N0}")));
        if (r.Findings.Count > 0) { sb.AppendLine("\n### Findings\n"); foreach (var f in r.Findings) sb.AppendLine("- " + f); }
        void Table(string title, List<NameCount> t)
        {
            if (t.Count == 0) return;
            sb.AppendLine($"\n### {title}\n\n| count | name |\n|---:|---|");
            foreach (var x in t.Take(25)) sb.AppendLine($"| {x.Count} | {x.Name} |");
        }
        Table("Threads by event script", r.ThreadsByScript);
        Table("Threads by current frame", r.ThreadsByFrame);
        Table("Suspended stacks", r.Suspended);
        sb.AppendLine("\nCleaning: `concord saves clean SAVE` writes a CLEANED COPY in the workspace (the user says yes first; the original is never touched). " +
                      "Load-test the copy before it replaces anything. Live stacks while the game runs: SkyLink (stack_report / check_save).");
        return sb.ToString();
    }
}
