using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Concord.Core.Formats;

namespace Concord.Core.Verify;

/// <summary>Lean Crash Helper NG's page for one crash: Short = its "In short" sentence; PointsTo = the DLLs / plugins its
/// "What it points to" names, the ones it calls part of the crash itself first; Changed = its lead from the other crash
/// logs ("changed just before its first crash: added ..."), or null.</summary>
public sealed record LeanExplain(string Short, List<string> PointsTo, string? Changed);

/// <summary>The hooks Lean Crash Helper NG found at its last crash on the game functions of the call stack: Site =
/// SkyrimSE.exe+RVA of the patched call, Dll = the DLL the call now goes to.</summary>
public sealed record LeanHooks(DateTime? At, string? Exception, List<(uint Rva, string Dll, string Line)> Hooks);

/// <summary>Lean Crash Helper NG (Nexus 203613): at a crash it writes crash-&lt;time&gt;.html beside Crash Logger's
/// crash-&lt;time&gt;.log ("Skyrim crash explained": a verdict, what it points to, what to do, the crash among the other
/// logs) and LeanCrashHelperNG-hooks.txt (the hooks on the crash path's game functions, last crash only).
/// LeanCrashHelperNG-memory.bin is its own binary cache: not read.</summary>
public static partial class LeanCrashHelper
{
    public const string Tool = "LeanCrashHelperNG";
    public const string HooksFile = "LeanCrashHelperNG-hooks.txt";

    [GeneratedRegex(@"<b>In short:</b>(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex ShortRx();
    [GeneratedRegex(@"<h2>What it points to</h2>\s*<ul>(.*?)</ul>", RegexOptions.Singleline)]
    private static partial Regex PointsRx();
    [GeneratedRegex(@"<li>(.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex ItemRx();
    [GeneratedRegex(@"<b>\s*([^<]+?\.(?:dll|exe|esp|esm|esl))\s*</b>", RegexOptions.IgnoreCase)]
    private static partial Regex NameRx();
    [GeneratedRegex(@"changed just before its first crash: ([^\n<]+)")]
    private static partial Regex ChangedRx();
    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRx();
    [GeneratedRegex(@"^hook Skyrim(?:SE|VR)\.exe\+(?<rva>[0-9A-Fa-f]+) \d+ \w+ (?<dll>[^+\s]+)\+", RegexOptions.IgnoreCase)]
    private static partial Regex HookRx();

    /// <summary>The page's explanation, or null when the file is not Lean Crash Helper NG's.</summary>
    public static LeanExplain? Explain(string htmlFile)
    {
        var html = string.Join("\n", HookMap.ReadShared(htmlFile));
        if (!html.Contains(Tool, StringComparison.Ordinal) || ShortRx().Match(html) is not { Success: true } s) return null;
        var points = new List<string>();
        var nearby = new List<string>();
        if (PointsRx().Match(html) is { Success: true } p)
            foreach (Match li in ItemRx().Matches(p.Groups[1].Value))
                if (NameRx().Match(li.Groups[1].Value) is { Success: true } n)
                    (li.Groups[1].Value.Contains("Part of the crash itself", StringComparison.Ordinal) ? points : nearby).Add(Text(n.Groups[1].Value));
        // the first block of the history is this crash's own place
        var changed = ChangedRx().Match(html) is { Success: true } c ? Text(c.Groups[1].Value) : null;
        return new LeanExplain(Text(s.Groups[1].Value), points.Concat(nearby).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), changed);
    }

    /// <summary>One line for a crash: the verdict, what it points to and the change lead.</summary>
    public static string Line(LeanExplain e, int max = 400)
    {
        var s = e.Short + (e.PointsTo.Count > 0 ? $" Points to: {string.Join(", ", e.PointsTo)}." : "") +
                (e.Changed != null ? $" Changed shortly before its first crash (this can be chance, it is no proof): {e.Changed}" : "");
        return s.Length > max ? s[..max] + "..." : s;
    }

    /// <summary>LeanCrashHelperNG-hooks.txt: "time ...", "exception ...", "hook SkyrimSE.exe+RVA n call X.dll+off through ...".</summary>
    public static LeanHooks ReadHooks(string file)
    {
        DateTime? at = null;
        string? exc = null;
        var hooks = new List<(uint, string, string)>();
        foreach (var line in HookMap.ReadShared(file))
        {
            if (line.StartsWith("time ", StringComparison.Ordinal) &&
                DateTime.TryParseExact(line[5..].Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) at = t;
            else if (line.StartsWith("exception ", StringComparison.Ordinal)) exc = line[10..].Trim();
            else if (HookRx().Match(line) is { Success: true } m)
                hooks.Add((Convert.ToUInt32(m.Groups["rva"].Value, 16), m.Groups["dll"].Value, line.Trim()));
        }
        return new LeanHooks(at, exc, hooks);
    }

    /// <summary>The hooks as patch sites for the hook map: each is a call the DLL had really redirected at the crash
    /// ("applied"); dllOf maps a DLL's name to the list's file name.</summary>
    public static List<HookSite> HookSites(string file, AddressLibrary lib, Func<string, string> dllOf)
    {
        var h = ReadHooks(file);
        var list = new List<HookSite>();
        foreach (var (rva, dll, line) in h.Hooks)
            if (lib.Containing(rva) is { } c)
                list.Add(new HookSite(dllOf(dll), c.Id, c.Offset, "applied", HooksFile, $"seen at the crash of {h.At:yyyy-MM-dd HH:mm:ss}: {line}"));
        return list;
    }

    private static string Text(string html) => Regex.Replace(WebUtility.HtmlDecode(TagRx().Replace(html, "")), @"\s+", " ").Trim();
}
