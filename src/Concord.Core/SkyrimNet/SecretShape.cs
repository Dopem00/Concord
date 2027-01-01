using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.SkyrimNet;

/// <summary>What a password or a key looks like. The window compiles this file too (it does not load Concord.Core):
/// a value like that is refused before it reaches a command line or a log.</summary>
internal static partial class SecretShape
{
    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // the shapes of the providers' keys, anywhere in a text
    [GeneratedRegex(@"(?<![A-Za-z0-9])sk-[A-Za-z0-9_\-]{16,}|(?<![A-Za-z0-9])sk_[A-Za-z0-9_]{16,}|AIza[0-9A-Za-z_\-]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|" +
        @"AKIA[0-9A-Z]{16}|hf_[A-Za-z0-9]{20,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY|/api/(v\d+/)?webhooks/\d+/[A-Za-z0-9_\-]{4,}|hooks\.slack\.com/services/[A-Za-z0-9/]{8,}|" +
        // more services, each with its own beginning
        @"(?<![A-Za-z0-9])(gsk_[A-Za-z0-9]{20,}|r8_[A-Za-z0-9]{20,}|pplx-[A-Za-z0-9]{20,}|glpat-[A-Za-z0-9_\-]{16,}|npm_[A-Za-z0-9]{24,}|SG\.[A-Za-z0-9_\-]{12,}\.[A-Za-z0-9_\-]{12,}|oauth:[a-z0-9]{24,}|" +
        // the token of a Discord bot, of a Telegram bot, and the header of a login ("Basic" with padding, or long and mixed)
        @"[MNO][A-Za-z0-9_\-]{22,27}\.[A-Za-z0-9_\-]{5,7}\.[A-Za-z0-9_\-]{27,}|\d{8,10}:AA[A-Za-z0-9_\-]{30,}|Basic +([A-Za-z0-9+/]{7,}={1,2}(?![\w=])|(?=[A-Za-z+/]*\d)(?=[A-Z0-9+/]*[a-z])(?=[a-z0-9+/]*[A-Z])[A-Za-z0-9+/]{20,}))", RegexOptions.CultureInvariant)]
    internal static partial Regex Shape { get; }
    // "...?key=abc&x=1": a web address that carries its key with it
    private const string Query = @"([\w\-]*(api[_-]?key|access[_-]?key|auth[_-]?key|subscription[_-]?key|private[_-]?key|token|secret|pass[_-]?w(or)?d|pass[_-]?phrase|pwd|signature)|key|auth|sig|([\w\-]+[_-])?pass)";
    // "Bearer" with a key behind it, not "the bearer resistance"; "Authorization" with its scheme, not "authorization: speak to the Jarl"
    private const string Bearer = @"\bbearer\s+)(?=[\w\-.+/=]*\d|[\w\-.+/=]{20})[\w\-.+/=]{8,}", Auth = @"\bauthorization[""']?\s*[:=]\s*[""']?(basic|bearer|token|digest|apikey)\s+)[^\s""',;}\]<]+",
        Login = @"://)[^/\s:@""]*:[^/\s@""]+(?=@)", Asked = @"[?&#;]" + Query + @"=)[^&\s""'<>\\]{4,}";
    // "me:hunter2@proxy.example:8080", the usual form of a proxy. "Contact:me@x.org" is a mail address
    private const string Proxy = @"(?<![\w.\-/:@])(?!(mailto|e-?mail|mail|contact|author|from|to|by|support|maintainer):)[\w.\-]{1,64}:)[^/\s:@"",]{3,}(?=@([a-z0-9\-]+(\.[a-z0-9\-]+)*:\d{2,5}|([a-z0-9\-]+\.)+[a-z]{2,}|\d{1,3}(\.\d{1,3}){3})(?!\w))";
    [GeneratedRegex($"({Bearer}|({Auth}|({Login}|({Proxy}|({Asked}", Ci)]
    internal static partial Regex Header { get; }
    [GeneratedRegex(@"[A-Za-z0-9]{32,}|[A-Za-z0-9+_=\-]{40,}", RegexOptions.CultureInvariant)]
    internal static partial Regex Run { get; }

    // A quick look before each of the three patterns: where it says no, the pattern can only say no. Nearly every text is done with here.
    private static readonly SearchValues<string> Beginnings = SearchValues.Create(
        ["sk-", "sk_", "AIza", "ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_", "xoxa-", "xoxb-", "xoxp-", "xoxr-", "xoxs-", "AKIA", "hf_", "eyJ", "-----BEGIN", "webhooks/", "hooks.slack.com/", "gsk_", "r8_", "pplx-", "glpat-", "npm_",
         "SG.", "oauth:", ":AA", "Basic "], StringComparison.Ordinal);
    private static readonly SearchValues<char> RunSigns = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+_=-"), Asks = SearchValues.Create("?&#;");

    /// <summary>For <see cref="Shape"/>. The token of a Discord bot has no beginning of its own, but two dots, and it is long.</summary>
    internal static bool CanShape(string s) => s.AsSpan().ContainsAny(Beginnings) || s.Length >= 57 && s.AsSpan().Count('.') >= 2;

    /// <summary>For <see cref="Header"/>.</summary>
    internal static bool CanHeader(string s) => s.Contains('@') || s.Contains('=') && s.AsSpan().ContainsAny(Asks) || !Ascii.IsValid(s) ||
        s.Contains("bearer", StringComparison.OrdinalIgnoreCase) || s.Contains("authorization", StringComparison.OrdinalIgnoreCase);

    /// <summary>For <see cref="Run"/>.</summary>
    internal static bool CanRun(ReadOnlySpan<char> s)
    {
        while (s.Length >= 32)
        {
            var end = s.IndexOfAnyExcept(RunSigns);
            if (end is < 0 or >= 32) return true;
            s = s[(end + 1)..];
        }
        return false;
    }

    /// <summary>A text that holds something shaped like a password or a key.</summary>
    public static bool In(string? s) => s != null && (CanShape(s) && Shape.IsMatch(s) || CanHeader(s) && Header.IsMatch(s) || CanRun(s) && Run.Matches(s).Any(m => IsRandom(m.Value)));

    /// <summary>As <see cref="In"/>, but without the long runs of letters and digits: those are checksums as often as keys.
    /// A name with underscores and no digit in it is no key either.</summary>
    public static bool Has(string s) => s.Length >= 10 && (CanShape(s) && Shape.Matches(s).Any(m => IsKey(m.Value)) || CanHeader(s) && Header.IsMatch(s));

    private static bool IsKey(string s) => s.Any(char.IsDigit) || s[0] == '-' || s[^1] == '=';

    /// <summary>What <see cref="Has"/> finds, covered where it stands in a line.</summary>
    public static string Cover(string line, string mask)
    {
        if (line.Length < 10) return line;
        if (CanShape(line)) line = Shape.Replace(line, m => IsKey(m.Value) ? mask : m.Value);
        return CanHeader(line) ? Sent.Replace(line, m => m.Groups["head"].Value + mask) : line;
    }

    [GeneratedRegex($"(?<head>{Auth}|(?<head>{Bearer}|(?<head>{Login}|(?<head>{Proxy}|(?<head>{Asked}", Ci)]
    private static partial Regex Sent { get; }

    // letters and digits in one long run; a long name with _ or - counts only when it mixes both cases too
    private static bool IsRandom(string s) => s.Any(char.IsDigit) && s.Any(char.IsLetter) &&
        (s.All(char.IsLetterOrDigit) || s.Any(char.IsUpper) && s.Any(char.IsLower));
}
