using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Verify;

/// <summary>Copy for help (0.2.1, ROADMAP quick win 1): a ready text about one crash or finding for a Reddit or Discord
/// post: what crashed, the named cause, the known fix, the versions. No personal paths: the user's own folder becomes
/// %USERPROFILE%. The window's Copy for help, `concord crashes --share N` and the MCP action all use these.</summary>
public static class HelpText
{
    /// <summary>Concord's Nexus page: the last line says once where the text came from.</summary>
    public const string Page = "https://www.nexusmods.com/skyrimspecialedition/mods/204041";

    /// <summary>The versions a helper asks for first. Null = not known (left out).</summary>
    public sealed record Versions(string? Game = null, string? Skse = null, string? Logger = null, string? Concord = null)
    {
        public string Line => string.Join(", ", new[] { Game, Skse != null ? "SKSE " + Skse : null, Logger, Concord != null ? "Concord " + Concord : null }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    /// <summary>A Windows user folder written out (C:\Users\NAME, either slash), whoever's it is.</summary>
    private static readonly Regex UserDir = new(@"\b[A-Za-z]:[\\/]+Users[\\/]+(?:[^\\/""'<>|:*?\r\n]+(?=[\\/])|[^\\/\s""'<>|:*?]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The text with every user folder as %USERPROFILE%: this user's own (USERPROFILE, or home when given) first,
    /// then any C:\Users\NAME left (a log copied from another PC names its own).</summary>
    public static string Anonymize(string text, string? home = null)
    {
        home ??= Environment.GetEnvironmentVariable("USERPROFILE");
        if (!string.IsNullOrWhiteSpace(home))
        {
            var h = home.TrimEnd('\\', '/');
            text = Regex.Replace(text, Regex.Escape(h) + @"(?=$|[\\/\s""'])", "%USERPROFILE%", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, Regex.Escape(h.Replace('\\', '/')) + @"(?=$|[\\/\s""'])", "%USERPROFILE%", RegexOptions.IgnoreCase);
        }
        return UserDir.Replace(text, "%USERPROFILE%");
    }

    /// <summary>The crash logger's name and version from a log's header ("CrashLoggerSSE v1-29-3-0 Dec 14 2026 ..." ->
    /// "CrashLoggerSSE v1-29-3-0"; "Trainwreck v1.3.0"), or null.</summary>
    public static string? LoggerOf(string headerLine)
    {
        var m = Regex.Match(headerLine.Trim(), @"^(CrashLogger\w*|Trainwreck)\s+(v?\d[\w.\-]*)", RegexOptions.IgnoreCase);
        return m.Success ? $"{m.Groups[1].Value} {m.Groups[2].Value}" : null;
    }

    /// <summary>What a crash is put on, in a user's words: the user's verdict (never
    /// the note beside it: that is the user's own), the mod whose own DLL it crashed in, the
    /// crash family, Lean Crash Helper NG's explanation; null when nothing names one.</summary>
    public static string? Cause(CrashGroup g)
    {
        if (g.Verdict is "understood" && g.Mod != null) return $"marked as caused by the mod {g.Mod}";
        if (g.Verdict is "harmless") return "marked harmless";
        if (g.KnownCauses.Count > 0) return $"{g.KnownCauses[0].Head}: {g.KnownCauses[0].Title}";
        if (g.Mod != null) return $"it happened in the mod {g.Mod}'s own SKSE plugin";
        if (g.FamilyLabel is { Length: > 0 } fam) return fam;
        if (g.Explained.Count > 0) return g.Explained[0][(g.Explained[0].IndexOf(": ", StringComparison.Ordinal) is var c and > 0 ? c + 2 : 0)..];
        return null;
    }

    /// <summary>"1.7.104" of a log's "Skyrim SSE v1.7.104" and of the DLL check's "Skyrim 1.7.104.0".</summary>
    internal static string? GameOf(string? game) =>
        Regex.Match(game ?? "", @"\d+(\.\d+)+") is { Success: true } m ? string.Join('.', m.Value.Split('.').Take(3)) : null;

    /// <summary>The text for one crash signature.</summary>
    public static string ForCrash(CrashGroup g, Versions v, string? home = null)
    {
        // the crash log's own game and logger lines win: they say what crashed, not what is installed today. A log of
        // another game version: today's SKSE did not run then, so it has a line of its own
        var today = GameOf(g.Game) is { } then && GameOf(v.Game) is { } now && then != now ? new Versions(v.Game, v.Skse) : null;
        v = v with { Game = g.Game ?? v.Game, Skse = today == null ? v.Skse : null, Logger = g.Logger ?? v.Logger };
        var sb = new StringBuilder();
        sb.AppendLine($"**Skyrim crash: {g.Exception} in {g.Where}**");
        sb.AppendLine($"- Where: `{g.Location}`{(g.AddressId != null ? $" (Address Library id {g.AddressId})" : "")}" +
                      $"{(g.Instruction != null ? $", instruction `{g.Instruction}`" : "")}");
        var seen = g.Files.Count == 1 ? $"once, {g.Last:yyyy-MM-dd}" : $"{g.Files.Count} times, {g.First:yyyy-MM-dd} to {g.Last:yyyy-MM-dd}";
        sb.AppendLine($"- Seen: {seen}{(g.ShortestUptime is { } s ? $", after {Up(s)}{(g.Files.Count > 1 && g.LongestUptime is { } l && l != s ? $" to {Up(l)}" : "")} in game" : "")}" +
                      (g.SessionsKept > 0 ? $"; in {g.SessionsWith} of the last {g.SessionsKept} game sessions" : ""));
        sb.AppendLine($"- Named cause: {Cause(g) ?? "none named yet (the lines below are what sat near the crash: leads, not a verdict)"}");
        if (g.Reopened) sb.AppendLine("- It came back after it was marked fixed.");
        else if (g.CameBackSay != null) sb.AppendLine($"- It {g.CameBackSay.Replace("your note", "a note")}.");
        foreach (var c in g.KnownCauses)
            sb.AppendLine($"- Known cause to check: {string.Join(" and ", c.Mods.Select(m => $"{m.Name}{(m.Version != null ? " " + m.Version : "")} ({m.Url})"))}. {c.Have}.");
        foreach (var f in g.KnownFixes)
            sb.AppendLine($"- Known fix: {f.Name}{(f.Url.Length > 0 ? $" ({f.Url})" : "")}" +
                          (f.InstalledIn == null ? ": not installed" : $": installed{(f.InstalledIn != f.Name ? $" (mod {f.InstalledIn})" : "")}" +
                              (f.OrderKnown ? f.CrashedSince ? ", and it crashed this way again after that" : ", the crash is older than the fix" : "")));
        if (g.KnownFixes.Count == 0) sb.AppendLine("- Known fix: none known for this crash");
        if (g.Near.Count > 0) sb.AppendLine($"- Nearest object: {g.Near[0].Say}");
        if (g.Shared.Count > 0) sb.AppendLine($"- The same in all {g.Files.Count} logs: {string.Join("; ", g.Shared)}");
        if (g.Dlls.Count > 0) sb.AppendLine($"- SKSE plugins near it: {string.Join("; ", g.Dlls.Take(4))}");
        if (g.Plugins.Count > 0) sb.AppendLine($"- Plugins near it: {string.Join("; ", g.Plugins.Take(5))}");
        if (v.Line.Length > 0) sb.AppendLine($"- Versions: {v.Line}");
        if (today != null) sb.AppendLine($"- Now installed: {today.Line} (the crash is from another game version)");
        if (g.Files.Count > 0) sb.AppendLine($"- Newest log: {Path.GetFileName(g.Files[^1])} (attach it, or paste it to a paste site)");
        sb.AppendLine("- The cause and fix lines are what the log matches, not a final verdict.");
        sb.Append($"(Made with Concord: {Page})");
        return Anonymize(sb.ToString(), home);
    }

    /// <summary>The text for one finding of a check (an SKSE plugin, a plugin, a save, a logging problem).</summary>
    public static string ForFinding(string title, string? cause, string? fix, IEnumerable<string> details, Versions v, string? home = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"**Skyrim modlist problem: {title}**");
        sb.AppendLine($"- Named cause: {(string.IsNullOrWhiteSpace(cause) ? "none named yet" : cause)}");
        sb.AppendLine($"- Known fix: {(string.IsNullOrWhiteSpace(fix) ? "none known yet" : fix)}");
        foreach (var d in details.Where(d => !string.IsNullOrWhiteSpace(d)).Take(6)) sb.AppendLine($"- {d}");
        if (v.Line.Length > 0) sb.AppendLine($"- Versions: {v.Line}");
        sb.Append($"(Made with Concord: {Page})");
        return Anonymize(sb.ToString(), home);
    }

    private static string Up(TimeSpan t) => t.TotalMinutes < 1 ? $"{t.TotalSeconds:0} s" : t.TotalHours < 1 ? $"{t.TotalMinutes:0} min" : $"{t:h\\:mm} h";
}
