using System.Text.RegularExpressions;

namespace Concord.Core.SkyrimNet;

/// <summary>What a password or a key looks like. The window compiles this file too (it does not load Concord.Core):
/// a value like that is refused before it reaches a command line or a log.</summary>
internal static class SecretShape
{
    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // the shapes of the providers' keys, anywhere in a text
    private static readonly Regex Shape = new(
        @"sk-[A-Za-z0-9_\-]{16,}|sk_[A-Za-z0-9_]{16,}|AIza[0-9A-Za-z_\-]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|" +
        @"AKIA[0-9A-Z]{16}|hf_[A-Za-z0-9]{20,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY", RegexOptions.CultureInvariant);
    private static readonly Regex Header = new(@"\bbearer\s+[A-Za-z0-9_\-.+/=]{8,}|\bauthorization[""']?\s*[:=]\s*\S|://[^/\s:@]+:[^/\s@]+@", Ci);
    private static readonly Regex Run = new(@"[A-Za-z0-9]{32,}|[A-Za-z0-9+_=\-]{40,}", RegexOptions.CultureInvariant);

    /// <summary>A text that holds something shaped like a password or a key.</summary>
    public static bool In(string? s) => s != null && (Shape.IsMatch(s) || Header.IsMatch(s) || Run.Matches(s).Any(m => IsRandom(m.Value)));

    // letters and digits in one long run; a long name with _ or - counts only when it mixes both cases too
    private static bool IsRandom(string s) => s.Any(char.IsDigit) && s.Any(char.IsLetter) &&
        (s.All(char.IsLetterOrDigit) || s.Any(char.IsUpper) && s.Any(char.IsLower));
}
