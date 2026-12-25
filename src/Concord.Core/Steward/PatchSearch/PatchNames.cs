// Part of Concord. Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using System.Text.RegularExpressions;

namespace Concord.Core.Steward.PatchSearch;

/// <summary>How a text names a mod. Short: only by its initials or the start of its name, which another mod can share.</summary>
public enum Named { No, Short, Full }

/// <summary>One mod's name as patches write it: "JK's Skyrim" is also JKsSkyrim and "JKs Skyrim"; "Lux Orbis" is not "Lux".</summary>
public sealed partial class PatchNames
{
    // words that say nothing about which mod is meant
    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal)
    {
        "se", "sse", "ae", "le", "the", "a", "an", "of", "for", "and", "by", "with", "in", "to", "skyrim", "special", "edition", "anniversary",
        "version", "main", "file", "mod", "esp", "esm", "esl",
    };

    // "Lux Patch" is a patch for Lux, no other mod called so (words as Tokens writes them)
    private static readonly HashSet<string> About = new(StringComparer.Ordinal)
    {
        "patch", "patche", "fix", "fixe", "hub", "addon", "add", "tweak", "update", "compatibility", "compat", "collection", "variant", "replacer",
        "retexture", "translation", "optional", "plugin", "resource", "conflict", "consistency",
    };

    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])|[^\p{L}\p{N}]+")]
    private static partial Regex Gaps();

    [GeneratedRegex(@"\s+[-–—|~]\s+|[:(\[]")]
    private static partial Regex Subtitle();

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]|\([^)]*\))\s*")]
    private static partial Regex Label();

    [GeneratedRegex(@"patch|\bcompat|\bconsistency\b|\bconflict|\bsynergy\b", RegexOptions.IgnoreCase)]
    private static partial Regex PatchWord();

    [GeneratedRegex(@"\b(?:translat(?:ion|ed)|traduction|traduzione|traducci[oó]n|tradu[cç][aã]o|[uü]bersetzung|deutsch|german|french|russian|polish|spanish|italian|chinese|korean|japanese|turkish|czech|portuguese|brazilian)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LanguageWord();

    [GeneratedRegex(@"[\[(](?:FR|DE|GER|RU|RUS|PL|ES|ESP|IT|ITA|CN|CHS|CHT|JP|KR|TR|CZ|PT|BR|PTBR)\b[^\])]*[\])]|\b(?:FR|RU|PL|CHS|CHT|PTBR)\s+-|\s(?:FR|RU|RUS|PL|CN|PTBR)$|\b(?:CHS|CHT)\b")]
    private static partial Regex LanguageMark();

    private readonly List<string> _main;          // all of these in a row = named
    private readonly List<string>? _start;        // the first words of a long name
    private readonly HashSet<string> _initials = new(StringComparer.Ordinal);
    private readonly bool _bare;                  // the word alone is too short to be sure ("JK")
    private readonly List<List<string>> _others = [];

    public string Name { get; }

    /// <summary>The words to look for, as the author wrote them ("JK's"; "Embers", "XD").</summary>
    public IReadOnlyList<string> Words { get; }

    /// <summary>The initials a long name is known by (lotd, ussep).</summary>
    public IReadOnlyCollection<string> Initials => _initials;

    public PatchNames(string name)
    {
        Name = name.Trim();
        var core = Core(Name);
        var all = Tokens(core);
        var written = core.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _main = all.Where(Says).ToList();
        Words = written.Where(w => Tokens(w).Any(Says)).ToList();
        if (_main.Count == 0) (_main, Words) = (all, written);
        if (_main.Count == 1 && _main[0].Length <= 2 && all.IndexOf(_main[0]) is var at && at + 1 < all.Count)
        {
            _bare = true;
            _start = [_main[0]];
            _main = [_main[0], all[at + 1]];
        }
        else if (_main.Count >= 3) _start = _main.Take(2).ToList();
        if (!_bare)
            foreach (var set in new[] { all, all.Where(t => t is not ("se" or "sse" or "ae" or "le")).ToList(), _main })
                if (set.Count >= 3) _initials.Add(string.Concat(set.Select(t => t[0])));
    }

    /// <summary>False for a name of signs only ("★★★"): no text can be compared with it, and Nexus cannot be asked for it.</summary>
    public bool HasWords => _main.Count > 0;

    private static bool Says(string t) => !Noise.Contains(t) && !t.All(char.IsDigit);

    /// <summary>The name without a label in front and without its subtitle: "[Lights] Lux - Even Brighter" is Lux.</summary>
    private static string Core(string name)
    {
        var s = Label().Replace(name, "");
        var cut = Subtitle().Match(s);
        var head = cut.Success ? s[..cut.Index] : s;
        return Tokens(head).Any(Says) ? head : s;
    }

    /// <summary>A text as plain words: small letters, no apostrophes, "LuxOrbis" as two words, no plural s.</summary>
    public static List<string> Tokens(string? text) =>
        Gaps().Split((text ?? "").Replace("'", "").Replace("’", "").Replace("`", "")).Where(t => t.Length > 0)
            .Select(t => t.ToLowerInvariant()).Select(t => t.Length > 2 && t[^1] == 's' && t[^2] != 's' ? t[..^1] : t).ToList();

    /// <summary>A longer name that starts like this one and is a mod of its own (Lux Orbis for Lux): a text that only names
    /// that one does not name this mod.</summary>
    public void AddOther(string name)
    {
        var raw = Tokens(Core(name));
        // "Lux and JK's Skyrim" is a patch, no longer name
        if (PatchWord().IsMatch(name) || raw.IndexOf("and") > 0 || raw.IndexOf("for") > 0 || raw.IndexOf("with") > 0) return;
        var t = raw.Where(x => !Noise.Contains(x)).ToList();
        var own = _bare ? _start! : _main;
        if (own.Count == 0) return;
        if (t.Count <= own.Count || !t.Take(own.Count).SequenceEqual(own) || About.Contains(t[own.Count]) || !Says(t[own.Count])) return;
        if (!_others.Any(o => o.SequenceEqual(t))) _others.Add(t);
    }

    public Named In(string? text)
    {
        if (!HasWords) return Named.No;
        var all = Tokens(text);
        var plain = all.Where(t => !Noise.Contains(t)).ToList();
        foreach (var o in _others.OrderByDescending(o => o.Count))
            for (int at; (at = Find(plain, o)) >= 0;)
            {
                plain.RemoveRange(at, o.Count);
                plain.Insert(at, "|");
            }
        if (_bare) return Find(all, _main) >= 0 ? Named.Full : Find(plain, _start!) >= 0 ? Named.Short : Named.No;
        // a name made of noise words only ("The Edition") is looked for as it is
        if (Find(_main.Any(Says) ? plain : all, _main) >= 0 || _main.Count > 1 && plain.Contains(string.Concat(_main))) return Named.Full;
        return _start != null && Find(plain, _start) >= 0 || all.Any(_initials.Contains) ? Named.Short : Named.No;
    }

    private static int Find(List<string> text, List<string> words)
    {
        for (var i = 0; words.Count > 0 && i + words.Count <= text.Count; i++)
            if (text.Skip(i).Take(words.Count).SequenceEqual(words)) return i;
        return -1;
    }

    public static bool SaysPatch(string? text) => PatchWord().IsMatch(text ?? "");

    public static bool SaysTranslation(string? text) => LanguageWord().IsMatch(text ?? "") || LanguageMark().IsMatch(text ?? "");
}
