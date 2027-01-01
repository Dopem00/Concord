using System.Text.RegularExpressions;

namespace Concord.TestSupport;

/// <summary>The words that must not get into what is public: names of a person, of their mod list, of their character. No file here
/// names one. They come from the environment: CONCORD_PRIVACY_TERMS ("one;two"), or CONCORD_PRIVATE_NAMES, the path of a text file
/// outside this repository with one word in each line ("#" starts a note, "!docs/own.md" names a file or folder that is not
/// published).</summary>
public static class PrivateNames
{
    public const string Terms = "CONCORD_PRIVACY_TERMS", ListFile = "CONCORD_PRIVATE_NAMES";
    public const string None = $"neither {ListFile} nor {Terms} gives the words to look for, so nobody looked";

    /// <summary>The words in small letters; none = nobody gave any. A list that is not there, is empty or lies in the repository is an error.</summary>
    public static List<string> Words()
    {
        var words = (Environment.GetEnvironmentVariable(Terms) ?? "").Split(';').Concat(Lines().Where(l => l[0] != '!')).Select(w => w.Trim().ToLowerInvariant()).Where(w => w.Length > 1).Distinct().ToList();
        return words.Count > 0 || Environment.GetEnvironmentVariable(ListFile) is not { Length: > 0 } file ? words : throw new InvalidOperationException($"{file} holds no word");
    }

    /// <summary>What the list says is not published, "/" between folders.</summary>
    public static List<string> NotPublic() => [.. Lines().Where(l => l[0] == '!').Select(l => l[1..].Trim().Replace('\\', '/').Trim('/')).Append("rules/private")];

    private static List<string> Lines()
    {
        if (Environment.GetEnvironmentVariable(ListFile) is not { Length: > 0 } file) return [];
        if (!File.Exists(file)) throw new InvalidOperationException($"{ListFile} names {file}, and it is not there");
        for (var d = new FileInfo(file).Directory; d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Concord.sln"))) throw new InvalidOperationException("the list of private names lies in the repository, where everybody can read it: move it out");
        return [.. File.ReadAllLines(file).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0)];
    }

    /// <summary>Is the word in the text, also in a spelling a search does not find: a letter in brackets, a string in two parts, a
    /// letter as its number? A word of up to four letters counts only between other signs than letters.</summary>
    public static bool In(string text, string word)
    {
        text = Plain(text);
        return word.Length > 4 ? Regex.IsMatch(text, string.Join(@"[^\p{L}\p{N}]{0,8}", word.Select(c => Regex.Escape(c.ToString()))), Ci)
            : Regex.IsMatch(text, $@"(?<!\p{{L}}){Regex.Escape(word)}(?!\p{{L}})", Ci);
    }

    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static string Plain(string text)
    {
        // \u0041, \x41 and &#65; as the letter they are
        text = Regex.Replace(text, @"\\u00([0-9a-f]{2})|\\x([0-9a-f]{2})|&#(\d{2,3});", m =>
            ((char)(m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : Convert.ToInt32(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, 16))).ToString(), Ci);
        // [a] and [aA] of a pattern, "a" + "b"
        text = Regex.Replace(text, @"\[(\p{L})\1?\]", "$1", Ci);
        return Regex.Replace(text, @"[""'`]\s{0,40}\+\s{0,40}[$@]{0,2}[""'`]", "");
    }
}
