// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// the Run7z / FindSevenZip helpers of src/poolprobe/Program.cs and src/fomodprobe/Program.cs at commit c27cf8c4, with
// the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: one shared runner; arguments passed as a list (an archive or entry name with a quote or a
// leading dash cannot change the command) with "--" before the archive; the listing read as UTF-8 (it is asked for with
// -sccUTF-8); 7-Zip found through Concord's tools (concord tools set 7z), then PATH, then its default install folder.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
using System.Diagnostics;
using System.Text;

namespace Concord.Core.Steward.PatchFind;

/// <summary>The 7-Zip command line, the only thing that opens an archive here. Archives are untrusted: they are only
/// listed (<c>l</c>), read to memory (<c>e -so</c>) or extracted into a fresh scratch folder (<c>x</c>); nothing in them
/// is ever run.</summary>
public sealed class SevenZip(string exe)
{
    public string Exe { get; } = exe;

    /// <summary>7z.exe: the path Concord remembers (concord tools set 7z PATH) or Concord's tools folder, once the tool
    /// table names 7z; then PATH; then 7-Zip's default install folder. Null when none.</summary>
    public static string? Find()
    {
        if (Setup.ToolFinder.Known.Any(t => t.Name.Equals("7z", StringComparison.OrdinalIgnoreCase)))
            return Setup.ToolFinder.Find("7z", ("PATH", OnPath), ("7-Zip's install folder", Default)).Path;
        return OnPath() ?? Default();
    }

    /// <summary>Where 7z.exe was found and how, for <c>concord tools list</c> (stewardmerge1221).</summary>
    public static Setup.ToolFinder.Found Located() => Setup.ToolFinder.Find("7z", ("PATH", OnPath), ("7-Zip's install folder", Default));

    static string? OnPath()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in new[] { "7z.exe", "7za.exe" })
            {
                try { var p = Path.Combine(dir.Trim(), name); if (File.Exists(p)) return p; }
                catch (ArgumentException) { }
            }
        return null;
    }

    static string? Default()
    {
        foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") })
            if (!string.IsNullOrEmpty(pf) && Path.Combine(pf, "7-Zip", "7z.exe") is var p && File.Exists(p)) return p;
        return null;
    }

    /// <summary>The technical listing (<c>7z l -slt -ba -sccUTF-8</c>), one "Path = ..." per entry; "" when it failed.</summary>
    public string List(string archive, out bool ok) =>
        Encoding.UTF8.GetString(Run(["l", "-slt", "-ba", "-sccUTF-8", "--", archive], out ok));

    /// <summary>One entry's bytes on stdout (<c>7z e -so -bso0 -bse0</c>), nothing else.</summary>
    public byte[] Read(string archive, string entry, out bool ok) =>
        Run(["e", "-so", "-bso0", "-bse0", "--", archive, entry], out ok);

    /// <summary>The named entries into <paramref name="dir"/>, keeping the archive's folders (<c>7z x</c>).</summary>
    public void Extract(string archive, string dir, IEnumerable<string> entries, out bool ok) =>
        Run(["x", "-y", "-o" + dir, "--", archive, .. entries], out ok);

    /// <summary>Paths of a <c>-slt</c> listing.</summary>
    public static List<string> Paths(string listing) =>
        listing.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("Path = ", StringComparison.Ordinal)).Select(l => l[7..]).ToList();

    byte[] Run(IReadOnlyList<string> arguments, out bool ok)
    {
        ok = false;
        try
        {
            var psi = new ProcessStartInfo(Exe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in arguments) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return [];
            Concord.Core.Util.ChildInput.Close(p);
            // Read the RAW stream: a ModuleConfig.xml may be UTF-16, and letting a TextReader guess at
            // it would corrupt it before the XML reader ever sees the declaration.
            using var ms = new MemoryStream();
            var copy = p.StandardOutput.BaseStream.CopyToAsync(ms);
            var drainErr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(120_000)) { try { p.Kill(true); } catch (InvalidOperationException) { } return []; }
            copy.Wait(10_000);
            drainErr.Wait(5_000);
            ok = p.ExitCode == 0;
            return ms.ToArray();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return []; }
    }
}
