using System.Net;
using System.Text.RegularExpressions;
using Concord.Core.Verify;

namespace Concord.Core.Update;

/// <summary>What an author writes under a file and in his change notes, read to the end. What the installed file's own texts said
/// already is no news and is left out.</summary>
public static class AuthorSays
{
    private static readonly Regex Break = new(@"(?i)<br\s*/?>|</p>|</li>|\[/?(?:\*|list)\]|[\r\n]+|(?<=[.!?])\s+|\s/\s");
    private static readonly Regex Markup = new(@"(?i)<[^>]*>|\[/?[a-z]+(?:=[^\]]*)?\]");
    // "If you still use 1.5.97, take version 2.0": about some players, not about the file
    private static readonly Regex SomePlayers = new(@"(?i)\b(?:if|unless|in case|older than|for (?:users|those|people|players))\b");

    public static List<string> Sentences(string? text) => [.. Break.Split(text ?? "")
        .Select(s => Regex.Replace(WebUtility.HtmlDecode(Markup.Replace(s, " ")), @"\s+", " ").Trim(' ', '-', '*', '/')).Where(s => s.Length > 0)];

    private static IEnumerable<string> Of(LiveFile f) => Sentences(f.Description).Concat((f.Changelog ?? []).SelectMany(Sentences));

    private static string Key(string s) => Regex.Replace(s.ToLowerInvariant(), @"[\W_]+", " ").Trim();

    public static List<string> News(IEnumerable<LiveFile> files, IEnumerable<LiveFile> installed)
    {
        var seen = installed.SelectMany(Of).Select(Key).ToHashSet(StringComparer.Ordinal);
        return [.. files.SelectMany(Of).Where(s => seen.Add(Key(s)))];
    }

    private const string NewGame = "(?:new|fresh|clean) (?:game|save|play-?through|start|character)";
    private const string Need = @"(?:requir\w+|needs?|needed|recommend\w*|(?:must|should)(?! not)|necessary|advis\w+|only|ready for|wait for|better)";

    /// <summary>Long texts tell of much that is no risk ("fixed a crash on a new game", "removed a button", "now requires 30 Light
    /// Armor"), so they are read with closer words than the short line of the plan. Some: the sentence counts also when it is about
    /// some players only. Inside: a "not" between the words turns it round.</summary>
    private static readonly (string Flag, Regex Rx, bool Some, bool Inside)[] Words =
    [
        ("new game", new($@"(?i)\b{Need}\b.{{0,60}}?\b{NewGame}\b|\b{NewGame}\b.{{0,40}}?\b{Need}\b" +
            $@"|(?<!\b(?:when|upon|after|before|on|from|by) )\b(?:start|begin)(?:ing)? (?:a |over with a )?{NewGame}\b"), true, true),
        ("new game", new(@"(?i)\b(?:do(?: not|n['’]?t)|never|cannot|can['’]t) (?:try to |be )?updated?\b(?! (?:the|this) mod with)" +
            @"|\b(?:not|isn['’]t) (?:be )?(?:save[- ]?(?:game )?(?:safe|compatible)|safe to (?:update|install) (?:on an? )?(?:mid|existing))"), true, false),
        ("removes files", new(@"(?i)(?:^\W*|\b(?:please|must|should|have to|need to|be sure to|first) )(?:delete|uninstall)\b" +
            @"|\b(?:removed|retired|dropped|deleted) (?:(?!in |from |of |for |with )[\w'’""+&.-]+ ){0,5}?(?:add-?ons?|patch(?:es)?|plugins?|es[pml])\b(?! (?:from|in|of)\b)"), false, false),
        ("new requirement", new(@"(?i)\b(?:now (?:also )?requires?\b:?(?! (?:\d|an? |one |two |three |four |five |more |less |fewer |at least |only |you|them|their|his |her |its? |to ))" +
            @"|(?:hard|new) requirements?\b|(?:is|are) now required\b" +
            @"|requires? (?:the )?(?!(?:skyrim|skse(?:64)?|(?:the )?game|runtime|sse?|ae|vr|steam|version|windows)\b)[a-z][\w'’ .:-]{1,40}?\s?v?\d+(?:\.\d+)*\s?(?:\+|(?:or|and) (?:newer|higher|later|above|up|greater)\b))"), false, false),
        ("install rule", new(@"(?i)\b(replace,? not merge|uninstall (?:(?:the|any|all|your) )?(?:old|previous)|install fresh|clean install)\b"), true, false),
    ];

    private static readonly Regex Negated = new(@"(?i)(?:\b(?:no|not|never|without|nothing)\b|n['’]t\b)[^.,;:/|]{0,25}$");
    private static readonly Regex Not = new(@"(?i)\b(?:no|not|never|without)\b|n['’]t\b");
    private static readonly Regex Repair = new(@"(?i)^\W*fix(?:ed|es)?\b(?!.*\b(?:requir|need|recommend))");

    /// <summary>The risk flags of these sentences, each with the sentence that raised it.</summary>
    public static IEnumerable<(string Flag, string Says)> Risks(IEnumerable<string> sentences) =>
        from s in sentences
        let some = SomePlayers.IsMatch(s)
        from w in Words
        where !(some && !w.Some) && !(w.Flag == "new game" && Repair.IsMatch(s)) &&
              w.Rx.Matches(s).Any(m => !Negated.IsMatch(s[..m.Index]) && !(w.Inside && Not.IsMatch(m.Value)))
        select (w.Flag, s);

    // ---------- for which game a file is made ----------

    // SKSE's own number says the game too: 2.0 is for 1.5, 2.1 and 2.2 for 1.6, 2.3 for 1.7
    private static readonly Regex Skse = new(@"(?i)\bSKSE(?:64)?\s*(?:version\s*)?v?2\.(?<line>[0-3])(?:\.\d+)*(?<open>\s*\(?(?:\+|(?:and|or|&)\s+(?:newer|later|above|up|higher|greater)\b))?");
    // the reader of game versions knows "1.7.99 and later", not "1.7.99 (and later)"
    private static readonly Regex Bracket = new(@"(?i)\((?=\s*(?:and|or|&)\s+(?:newer|later|above|up|higher|greater|older|below|lower|earlier)\b)");

    private static IEnumerable<FixItFiles.GameSpan> Spans(string text)
    {
        foreach (var s in FixItFiles.Games(Bracket.Replace(text, " "))) yield return s;
        foreach (Match m in Skse.Matches(text))
        {
            var line = int.Parse(m.Groups["line"].Value);
            var minor = line switch { 0 => 5, 3 => 7, _ => 6 };
            yield return new FixItFiles.GameSpan(new Version(1, minor, 0), m.Groups["open"].Success ? new Version(99, 0, 0) : new Version(1, minor, 9999), m.Value.Trim(), false);
        }
    }

    /// <summary>The versions a file's name and text say it is for, in the author's words, when the player's game is none of them; null
    /// when it is, when they name none, or when the text only names one more ("also works with 1.5.97"). A change note never says
    /// no: it only tells what came in.</summary>
    public static string? OtherGame(LiveFile f, Version? game)
    {
        if (game == null) return null;
        var text = Sentences(f.Description).Where(s => !SomePlayers.IsMatch(s)).ToList();
        // a mod's own 1.7.60 in the name of its file is no game version
        var spans = Spans(f.Name).Where(s => !UpdatePlan.SameVersion(s.Said, f.Version)).Concat(text.SelectMany(Spans)).ToList();
        bool Has(FixItFiles.GameSpan s) => s.Lo <= game && s.Hi >= game;
        if (spans.Where(s => !s.Not).ToList() is not { Count: > 0 } said || said.Any(Has)) return null;
        if (text.Any(s => Regex.IsMatch(s, @"(?i)\balso\b") && Spans(s).Any()) || (f.Changelog ?? []).SelectMany(Sentences).SelectMany(Spans).Any(s => !s.Not && Has(s))) return null;
        return string.Join(", ", said.Select(s => s.Said.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
    }
}
