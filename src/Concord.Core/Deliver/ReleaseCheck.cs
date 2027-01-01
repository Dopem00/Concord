using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Formats;

namespace Concord.Core.Deliver;

/// <summary>One release-check finding. Severity: error (blocks a release) | warning | info.</summary>
public sealed record ReleaseFinding(string Severity, string Check, string Where, string What);

public sealed class ReleaseReport
{
    public string Taken { get; set; } = "";
    public List<string> Scanned { get; set; } = [];
    public int Files { get; set; }
    public int ZipEntries { get; set; }
    public List<ReleaseFinding> Findings { get; set; } = [];
    /// <summary>Distinct local path prefixes found (drive + first two folders), with their count: the PDB's build paths.</summary>
    public Dictionary<string, int> PathPrefixes { get; set; } = [];
    public PeCompare.Result? Pe { get; set; }
    public string? Tag { get; set; }
    public List<string> Notes { get; set; } = [];
    /// <summary>The account and identity values Mask hides in every path and text the report or console shows.</summary>
    public List<string> MaskWords { get; set; } = [];
    public string MaskAccount { get; set; } = "";
    /// <summary>A checked path, a finding's Where or What as shown: account / name / e-mail by kind.</summary>
    public string Shown(string text) => MaskWords.Count == 0 ? text : ReleaseCheck.Mask(text, MaskWords, MaskAccount);
}

/// <summary>`concord release check`: what to look at before a mod goes public (the 18 Dec release lanes as code).
/// Privacy: the account name, "C:\Users", any further terms, and every local drive path, as ASCII and UTF-16, in every
/// file, every zip member (zips inside zips too) and every member name - so a DLL's or PDB's build paths show; licence
/// text that merely says "Modding" is told apart. Licence: LICENSE / NOTICE / third-party notices present in each zip
/// and folder. Layout: zip members Data-relative (no wrapper or Data\ folder, no backslashes, no absolute or .. names, no
/// duplicates, a PDB not in the main zip). Shipped DLL = tagged source: a rebuild from the tag compared byte by byte
/// (PeCompare) and the tag's tree checked against the working tree (git, read-only). Reads only.</summary>
public static class ReleaseCheck
{
    /// <summary>Folders a mod zip may hold at its root (Data-relative), lowercase.</summary>
    public static readonly HashSet<string> DataRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "skse", "meshes", "textures", "scripts", "source", "interface", "sound", "music", "seq", "strings", "lodsettings", "grass",
        "shadersfx", "calientetools", "nemesis_engine", "pandora_engine", "fomod", "video", "lightplacer", "parallaxgen",
        "dialogueviews", "platform", "materials", "terrain", "vis", "facegen", "shaders", "mcm", "netscriptframework",
        "skyrimnet", "baseobjectswapper", "docs", "licenses", "optional",
    };

    private static readonly Regex LicenceWords = new(@"(?i)modding (exception|librar|communit|and linking)|modded code|open source modding|the modding");
    // printable ASCII path parts only, so bytes of compressed or binary data do not read as paths
    // (not after "\" or "?": "\d\d:\d\d" and "(?i:\b" in a regex are no drive)
    private static readonly Regex DrivePathA = new(@"(?i)(?<![A-Za-z\\?])[a-z]:[\\/](?:[A-Za-z0-9 _.$()~+@#&'!{}\[\],=%-]{1,80}[\\/]){1,}[A-Za-z0-9 _.$()~+@#&'!{}\[\],=%-]{0,80}", RegexOptions.Compiled);
    private static readonly Regex RegexLike = new(@"[\\/][dswbDSWB](?:[\\/\[\]()*+?{|.^$]|$)|\(\?|\[\^", RegexOptions.Compiled);
    private static readonly Regex UserFolder = new(@"(?i)[\\/](users|documents and settings|home)[\\/]|[\\/](desktop|documents|downloads|onedrive|appdata)[\\/]", RegexOptions.Compiled);
    /// <summary>Paths a README gives as an install example (a game, Steam, GOG, MO2 install): no project folders in them.</summary>
    private static readonly Regex DocExample = new(@"^[a-z]:[\\/](games|steam|steamlibrary|gog games|gog|skyrim[^\\/]*|modorganizer[^\\/]*|mo2|program files \(x86\)[\\/]steam)([\\/]|$)", RegexOptions.Compiled);
    private static readonly string[] Toolchain =
        [@"c:\program files", @"c:/program files", @"d:\a\_work", @"d:\os", @"d:\dbs", @"c:\windows", @"d:\a01\_work", @"e:\a\_work", @"vctools"];

    // the user-folder terms are joined at run time, so Concord's own binaries do not carry them as text
    public static List<string> DefaultTerms(string? account) =>
        new[] { account ?? Environment.UserName, string.Join('\\', "C:", "Users"), string.Join('/', "C:", "Users") }.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The identity a public release must not carry: the real name and e-mail given, else git's global
    /// user.name / user.email (the private identity; a public repo sets its own repo-local one).</summary>
    public static List<string> Identity(string? name, string? email, bool fromGit = true)
    {
        var list = new List<string>();
        foreach (var (given, key) in new[] { (name, "user.name"), (email, "user.email") })
        {
            var v = given ?? (fromGit ? Git(Environment.CurrentDirectory, "config", "--global", key) is { Code: 0 } g ? g.Out.Trim() : null : null);
            if (!string.IsNullOrWhiteSpace(v) && v.Length >= 3) list.Add(v.Trim());
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <param name="identity">Names and e-mails matched as whole words, each hit an error (Identity()).</param>
    public static ReleaseReport Check(IEnumerable<string> paths, IReadOnlyList<string> terms, string? account = null, IReadOnlyList<string>? identity = null)
    {
        var r = new ReleaseReport { Taken = DateTime.Now.ToString("s") };
        var acct = account ?? Environment.UserName;
        var words = new HashSet<string>(identity ?? [], StringComparer.OrdinalIgnoreCase) { acct };
        terms = terms.Concat(words).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        (r.MaskWords, r.MaskAccount) = (words.ToList(), acct);
        foreach (var p in paths)
        {
            r.Scanned.Add(p);
            if (File.Exists(p)) ScanFile(r, p, File.ReadAllBytes(p), terms, words, topLevel: true, acct);
            else if (Directory.Exists(p))
            {
                // (*.old-<time>: a copy publish moved aside because a running server held it - never shipped, named once)
                var old = Directory.EnumerateFiles(p, "*.old-*", SearchOption.AllDirectories).ToList();
                if (old.Count > 0) r.Findings.Add(new ReleaseFinding("warning", "layout", p, $"{old.Count} old copies a publish moved aside (*.old-*): delete them before zipping this folder - not scanned"));
                foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(f => !f.Replace('\\', '/').Contains("/.git/") && !old.Contains(f)))
                    ScanFile(r, f, File.ReadAllBytes(f), terms, words, topLevel: false, acct);
                LicenceCheck(r, p, Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(p, f).Replace('\\', '/')).ToList(), isZip: false);
            }
            else r.Findings.Add(new ReleaseFinding("error", "io", p, "no such file or folder"));
        }
        return r;
    }

    private static void ScanFile(ReleaseReport r, string label, byte[] data, IReadOnlyList<string> terms, HashSet<string> words, bool topLevel, string acct)
    {
        r.Files++;
        // a zip's own bytes are compressed: its members are scanned instead (a stored member shows there too)
        if (!label.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { Privacy(r, label, data, terms, words, acct); return; }
        try
        {
            using var z = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            var names = new List<string>();
            foreach (var e in z.Entries)
            {
                names.Add(e.FullName);
                Privacy(r, $"{label}!{e.FullName} [member name]", Encoding.UTF8.GetBytes(e.FullName), terms, words, acct);
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
                r.ZipEntries++;
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                ScanFile(r, $"{label}!{e.FullName}", ms.ToArray(), terms, words, topLevel: false, acct);
            }
            Layout(r, label, names);
            LicenceCheck(r, label, names.Where(n => !n.EndsWith('/')).ToList(), isZip: true);
        }
        catch (InvalidDataException e) { r.Findings.Add(new ReleaseFinding("error", "zip", label, "not a readable zip: " + e.Message)); }
    }

    // an e-mail address: name@domain.tld (printable ASCII)
    private static readonly Regex Email = new(@"(?<![A-Za-z0-9._%+-])[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,120}\.[A-Za-z]{2,12}(?![A-Za-z0-9])", RegexOptions.Compiled);

    private static void Privacy(ReleaseReport r, string label, byte[] data, IReadOnlyList<string> terms, HashSet<string> words, string acct)
    {
        foreach (var t in terms)
            foreach (var enc in new[] { Encoding.ASCII, Encoding.Unicode })
            {
                var needle = enc.GetBytes(t);
                var isAcct = words.Contains(t);
                foreach (var off in FindAll(data, needle))
                {
                    // the account name, a real name, an e-mail as a word: a short or common name inside another word is no leak
                    if (isAcct && !WordAt(data, off, needle.Length, enc == Encoding.Unicode ? 2 : 1)) continue;
                    var ctx = Mask(Context(data, off, needle.Length), words, acct);
                    if (t.Equals("Modding", StringComparison.OrdinalIgnoreCase) && LicenceWords.IsMatch(ctx))
                    {
                        r.Findings.Add(new ReleaseFinding("info", "privacy", label, $"'{t}' in licence text: {ctx}"));
                        continue;
                    }
                    var sev = isAcct ? "error" : "warning";
                    // the account, a real name or an e-mail is named by its kind, never by its value: the report is shared
                    var shown = isAcct ? WordLabel(t, acct) : $"'{t}'";
                    r.Findings.Add(new ReleaseFinding(sev, "privacy", label, $"{shown} ({(enc == Encoding.ASCII ? "ascii" : "utf-16")}) @{off}: {ctx}"));
                }
            }
        // every local drive path and e-mail address: ASCII as is, UTF-16 with its zero bytes dropped
        foreach (var (text, kind) in new[] { (Latin1(data), "ascii"), (Utf16Flat(data), "utf-16") })
        {
            if (text.Length == 0) continue;
            // an address the identity names is an error above; any other is a note (licence and notice texts carry authors'
            // addresses), a GitHub no-reply address none
            foreach (Match m in Email.Matches(text))
            {
                if (words.Contains(m.Value) || m.Value.EndsWith("@users.noreply.github.com", StringComparison.OrdinalIgnoreCase)) continue;
                if (r.Findings.Count(f => f.Check == "e-mail" && f.Where == label) >= 10) break;
                r.Findings.Add(new ReleaseFinding("info", "e-mail", label, $"{kind}: {m.Value}"));
            }
            foreach (Match m in DrivePathA.Matches(text))
            {
                var path = m.Value;
                var parts = Regex.Split(path, @"[\\/]");
                if (parts.Length < 3) continue;
                var prefix = string.Join("\\", parts.Take(3));
                var low = path.ToLowerInvariant();
                prefix = Mask(prefix, words, acct);
                if (!RegexLike.IsMatch(path)) r.PathPrefixes[prefix] = r.PathPrefixes.GetValueOrDefault(prefix) + 1;
                if (Toolchain.Any(low.StartsWith) || low.Contains("vctools") || low.Contains("windows kits")) continue;
                // placeholders in a README ("C:\path\to\...") are no leak
                if (Regex.IsMatch(low, @"^[a-z]:[\\/](path[\\/]to|your|<|\.\.\.)")) continue;
                // regex text in a binary ("d:\d\d)", "\s*", "\b[") is no path: a one-letter class escape as a part
                if (RegexLike.IsMatch(path)) continue;
                // a path naming the account, a user folder or a given term is private; any other local root (C:\Modding\...,
                // a repo or build folder, W:\out\...) still shows the machine's folders and project names: a warning too. Only a
                // documentation example of a game / launcher install (C:\Games\..., C:\Steam\...) is noted, with its prefix
                var personal = UserFolder.IsMatch(path) || Regex.IsMatch(low, $@"(?<![a-z0-9]){Regex.Escape(acct.ToLowerInvariant())}(?![a-z0-9])") ||
                               terms.Any(t => t.Length > 2 && !t.Equals(acct, StringComparison.OrdinalIgnoreCase) && low.Contains(t.ToLowerInvariant()));
                var sev = personal || !DocExample.IsMatch(low) ? "warning" : "info";
                if (r.Findings.Count(f => f.Check == "local-path" && f.Where == label && f.Severity == sev) >= 20) continue;
                var masked = Mask(path, words, acct);
                r.Findings.Add(new ReleaseFinding(sev, "local-path", label, $"{kind}: {(masked.Length > 140 ? masked[..140] + "..." : masked)}"));
            }
        }
    }

    /// <summary>The report's line on what was searched for: counts only (the account, the user folder, the --terms).</summary>
    public static string TermsNote(int searched, int given) =>
        $"terms: {searched} searched (the account name, the user folder, {given} given with --terms) - counted, never printed";

    /// <summary>How a finding names an identity value: by its kind, never by its text.</summary>
    private static string WordLabel(string w, string acct) =>
        w.Equals(acct, StringComparison.OrdinalIgnoreCase) ? "<the account name>" : w.Contains('@') ? "<an identity e-mail>" : "<an identity name>";

    /// <summary>Text with every account / name / e-mail value replaced by its kind, as a word and in the dotted form a
    /// UTF-16 context takes ("J.a.n.e"), so neither the report nor the console shows what was searched for.</summary>
    public static string Mask(string text, IEnumerable<string> words, string acct)
    {
        foreach (var w in words.Where(w => !string.IsNullOrEmpty(w)).OrderByDescending(w => w.Length))
        {
            var plain = Regex.Escape(w);
            var dotted = string.Join(@"\.?", w.Select(c => Regex.Escape(c.ToString())));
            text = Regex.Replace(text, $@"(?i)(?<![A-Za-z0-9])(?:{plain}|{dotted})(?![A-Za-z0-9])", WordLabel(w, acct));
        }
        return text;
    }

    /// <summary>True when the bytes before and after a hit are no letter or digit (step: 1 ASCII, 2 UTF-16LE).</summary>
    public static bool WordAt(byte[] d, int off, int len, int step)
    {
        static bool Alnum(byte b) => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z';
        var before = off - step;
        var after = off + len;
        var okBefore = before < 0 || !(Alnum(d[before]) && (step == 1 || d[before + 1] == 0));
        var okAfter = after + step - 1 >= d.Length || !(Alnum(d[after]) && (step == 1 || d[after + 1] == 0));
        return okBefore && okAfter;
    }

    private static string Latin1(byte[] d) => Encoding.Latin1.GetString(d);

    private static string Utf16Flat(byte[] d)
    {
        // keep only runs that look like UTF-16LE ASCII text (char, 0, char, 0 ...)
        var sb = new StringBuilder();
        for (var i = 0; i + 1 < d.Length; i += 2)
            sb.Append(d[i + 1] == 0 && d[i] >= 0x20 && d[i] < 0x7F ? (char)d[i] : '\0');
        var s = sb.ToString();
        // and the odd-aligned half
        var sb2 = new StringBuilder();
        for (var i = 1; i + 1 < d.Length; i += 2)
            sb2.Append(d[i + 1] == 0 && d[i] >= 0x20 && d[i] < 0x7F ? (char)d[i] : '\0');
        return s + "\0" + sb2;
    }

    private static IEnumerable<int> FindAll(byte[] hay, byte[] needle)
    {
        if (needle.Length == 0) yield break;
        // case-insensitive for ASCII letters
        static byte Low(byte b) => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b | 0x20) : b;
        var first = Low(needle[0]);
        for (var i = 0; i + needle.Length <= hay.Length; i++)
        {
            if (Low(hay[i]) != first) continue;
            var ok = true;
            for (var j = 1; j < needle.Length && ok; j++) ok = Low(hay[i + j]) == Low(needle[j]);
            if (ok) yield return i;
        }
    }

    private static string Context(byte[] d, int off, int len)
    {
        var s = Math.Max(0, off - 40);
        var e = Math.Min(d.Length, off + len + 40);
        var sb = new StringBuilder();
        for (var i = s; i < e; i++) sb.Append(d[i] is >= 0x20 and < 0x7F ? (char)d[i] : '.');
        return sb.ToString();
    }

    /// <summary>Zip members laid out for a mod manager: Data-relative.</summary>
    public static void Layout(ReleaseReport r, string zip, List<string> names)
    {
        var files = names.Where(n => !n.EndsWith('/')).ToList();
        foreach (var n in names.Where(n => n.Contains('\\'))) r.Findings.Add(new ReleaseFinding("warning", "layout", zip, $"backslash in member name '{n}' (some tools read it as one file name)"));
        foreach (var n in names.Where(n => n.StartsWith('/') || Regex.IsMatch(n, @"^[A-Za-z]:") || n.Split('/', '\\').Contains("..")))
            r.Findings.Add(new ReleaseFinding("error", "layout", zip, $"absolute or '..' member name '{n}'"));
        foreach (var g in files.GroupBy(n => n.Replace('\\', '/').ToLowerInvariant()).Where(g => g.Count() > 1))
            r.Findings.Add(new ReleaseFinding("error", "layout", zip, $"member twice: {g.Key}"));
        var tops = files.Select(n => n.Replace('\\', '/').Split('/')).Where(p => p.Length > 1).Select(p => p[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rootFiles = files.Where(n => !n.Replace('\\', '/').Contains('/')).ToList();
        if (tops.Any(t => t.Equals("Data", StringComparison.OrdinalIgnoreCase)))
            r.Findings.Add(new ReleaseFinding("warning", "layout", zip, "members under 'Data/': mod managers expect the Data folder's contents at the zip root"));
        else if (tops.Count == 1 && rootFiles.Count == 0 && !DataRoots.Contains(tops[0]))
            r.Findings.Add(new ReleaseFinding("warning", "layout", zip, $"everything sits in one wrapper folder '{tops[0]}/': mod managers need the Data contents at the root (or a FOMOD)"));
        foreach (var t in tops.Where(t => !DataRoots.Contains(t) && !t.Equals("Data", StringComparison.OrdinalIgnoreCase)))
            r.Findings.Add(new ReleaseFinding("info", "layout", zip, $"root folder '{t}/' is no Data folder the game reads"));
        var mainZip = !Path.GetFileName(zip).Contains("pdb", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(zip).Contains("source", StringComparison.OrdinalIgnoreCase);
        if (mainZip && files.Any(n => n.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)))
            r.Findings.Add(new ReleaseFinding("info", "layout", zip, "a .pdb in the main zip (usually its own -pdb zip)"));
        if (files.Count == 0) r.Findings.Add(new ReleaseFinding("error", "layout", zip, "empty zip"));
    }

    /// <summary>LICENSE, NOTICE and third-party notices: in each zip and folder (any depth). A DLL without a licence is an
    /// error; a missing NOTICE / third-party file is a warning when the package ships a DLL (statically linked libraries).</summary>
    public static void LicenceCheck(ReleaseReport r, string where, List<string> files, bool isZip)
    {
        var names = files.Select(f => Path.GetFileName(f.Replace('\\', '/')).ToLowerInvariant()).ToList();
        var hasLicence = names.Any(n => n.StartsWith("license") || n.StartsWith("licence") || n.StartsWith("copying") || n.Contains("gpl") && n.EndsWith(".txt"));
        var hasThird = names.Any(n => n.Contains("third") && (n.Contains("party") || n.Contains("notice")));
        // THIRD-PARTY-NOTICES serves as the NOTICE file too
        var hasNotice = hasThird || names.Any(n => n.StartsWith("notice"));
        var hasDll = names.Any(n => n.EndsWith(".dll"));
        var pdbOnly = names.Count > 0 && names.All(n => n.EndsWith(".pdb") || n.StartsWith("license") || n.StartsWith("readme"));
        if (!hasLicence) r.Findings.Add(new ReleaseFinding(hasDll ? "error" : "warning", "licence", where, "no LICENSE / COPYING file"));
        if (hasDll && !hasNotice && !pdbOnly) r.Findings.Add(new ReleaseFinding("warning", "licence", where, "a DLL but no NOTICE file"));
        if (hasDll && !hasThird && !pdbOnly) r.Findings.Add(new ReleaseFinding("warning", "licence", where, "a DLL but no third-party notices (statically linked libraries: CommonLib, spdlog, fmt, ...)"));
        if (!names.Any(n => n.StartsWith("readme")) && isZip) r.Findings.Add(new ReleaseFinding("info", "licence", where, "no README"));
    }

    /// <summary>The tag's commit and whether the working tree still equals it (git, read-only): "same", or the files that
    /// differ.</summary>
    public static (string? Commit, List<string> Differs, string? Problem) TagState(string repo, string tag)
    {
        var commit = Git(repo, "rev-parse", "--verify", tag + "^{commit}");
        if (commit.Code != 0) return (null, [], $"no tag '{tag}' in {repo}: {commit.Err.Trim()}");
        var diff = Git(repo, "diff", "--name-only", tag);
        var untracked = Git(repo, "ls-files", "--others", "--exclude-standard");
        var differs = diff.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(untracked.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f + " (untracked)")).ToList();
        return (commit.Out.Trim(), differs, null);
    }

    private static (int Code, string Out, string Err) Git(string repo, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(repo);
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            Concord.Core.Util.ChildInput.Close(p);
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, o.Result, e);
        }
        catch (System.ComponentModel.Win32Exception e) { return (-1, "", "git not found: " + e.Message); }
    }

    /// <summary>The shipped DLL against a rebuild from the tag, and the PDB path the shipped DLL names.</summary>
    public static void CompareDll(ReleaseReport r, string shipped, string rebuilt)
    {
        r.Pe = PeCompare.Compare(File.ReadAllBytes(shipped), File.ReadAllBytes(rebuilt));
        var sev = r.Pe.Verdict == "SAME-CODE" ? "info" : "error";
        r.Findings.Add(new ReleaseFinding(sev, "same-code", shipped, $"{r.Pe.Verdict} against {rebuilt} ({r.Pe.DiffBytes} differing bytes; kinds: " +
            string.Join(", ", r.Pe.Ranges.GroupBy(x => x.Kind).Select(g => $"{g.Key} {g.Count()}")) + ")"));
        if (r.Pe.OldPdb is { } pdb && Regex.IsMatch(pdb, @"^[A-Za-z]:[\\/]"))
            r.Findings.Add(new ReleaseFinding("warning", "local-path", shipped, $"the DLL names its PDB by a full path: {pdb} (link with /PDBALTPATH:%_PDB%)"));
    }

    public static string Summary(ReleaseReport r)
    {
        int S(string s) => r.Findings.Count(f => f.Severity == s);
        var verdict = S("error") > 0 ? "NOT READY" : S("warning") > 0 ? "CHECK" : "READY";
        return $"release check: {verdict} - {r.Files} files ({r.ZipEntries} zip members) scanned; {S("error")} error(s), {S("warning")} warning(s), {S("info")} note(s)" +
               (r.Pe != null ? $"; DLL vs rebuild: {r.Pe.Verdict}" : "") + (r.Tag != null ? $"; {r.Tag}" : "");
    }

    /// <summary>A report's first line: how an earlier report is told from someone else's file.</summary>
    public const string Title = "# Release check";

    public static string Render(ReleaseReport r)
    {
        var sb = new StringBuilder(Title + "\n\n").AppendLine(Summary(r)).AppendLine();
        // the checked paths and each finding's place are masked too: a path under the user folder or a zip member
        // named after the account would show it
        foreach (var s in r.Scanned) sb.AppendLine("- scanned: " + r.Shown(s));
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        foreach (var sev in new[] { "error", "warning", "info" })
        {
            var list = r.Findings.Where(f => f.Severity == sev).ToList();
            if (list.Count == 0) continue;
            sb.AppendLine().AppendLine($"## {sev} ({list.Count})").AppendLine();
            foreach (var g in list.GroupBy(f => f.Check))
            {
                sb.AppendLine($"### {g.Key}");
                foreach (var f in g.Take(200)) sb.AppendLine($"- {r.Shown(f.Where)}: {r.Shown(f.What)}");
            }
        }
        if (r.PathPrefixes.Count > 0)
        {
            sb.AppendLine().AppendLine("## Local path prefixes (drive + two folders)").AppendLine();
            foreach (var (k, v) in r.PathPrefixes.OrderByDescending(x => x.Value)) sb.AppendLine($"- {k}  ({v})");
        }
        if (r.Pe != null) sb.AppendLine().AppendLine("## Shipped DLL vs rebuild").AppendLine().AppendLine("```").Append(PeCompare.Render(r.Pe)).AppendLine("```");
        return sb.ToString();
    }
}
