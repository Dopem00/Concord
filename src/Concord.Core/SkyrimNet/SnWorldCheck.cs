using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Bridges;
using Concord.Core.Chronicle;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.SkyrimNet;

/// <summary>One sentence of the world-rules pack. Id = &lt;folder&gt;/&lt;prompt&gt;#&lt;section&gt;-&lt;hash of the sentence&gt;: stable
/// while the sentence stays the same, wherever it moves. Hard: it forbids, denies or binds (never, no, only, barred...).</summary>
public sealed record SnWorldRule(string Id, string Prompt, string Section, string Text, bool Hard);

/// <summary>One text a bridge or Chronicle entry puts in front of SkyrimNet's model. InWorld: told as what happened or what
/// is (an event string, a tell, a Chronicle line, a stage meaning) - not an instruction to the model (an action
/// description, a clock question). Used: the workspace builds it (a workspace spec, or a chosen library one).</summary>
public sealed record SnSpecText(string Kind, string Spec, string Source, string Field, string Text, bool InWorld, bool Used);

public sealed class SnWorldFinding
{
    /// <summary>error | warning (code decided) | candidate (Claude judges) | judged (a stored "fits" verdict).</summary>
    public string Level { get; set; } = "candidate";
    public string Kind { get; set; } = "";
    public string Spec { get; set; } = "";
    public string Source { get; set; } = "";
    public bool Used { get; set; }
    public string Field { get; set; } = "";
    public string Text { get; set; } = "";
    public string? RuleId { get; set; }
    public string? Rule { get; set; }
    public string Why { get; set; } = "";
    public double Score { get; set; }
    /// <summary>Candidates: the verdict key (spec text + rule text hashed - a changed text asks again).</summary>
    public string? Key { get; set; }
    public string? Verdict { get; set; }
    public string? Note { get; set; }
}

/// <summary>Claude's verdict on one candidate (decisions\skyrimnet\world-verdicts.json, by key).</summary>
public sealed class SnWorldVerdict
{
    public string Verdict { get; set; } = "";
    public string Note { get; set; } = "";
    public string Spec { get; set; } = "";
    public string Field { get; set; } = "";
    public string Rule { get; set; } = "";
    public string Date { get; set; } = "";
}

public sealed class SnWorldCheckReport
{
    public string? Layer { get; set; }
    /// <summary>Why nothing was compared (no pack, setup.world_rules = none); null when it ran.</summary>
    public string? Skipped { get; set; }
    public int Prompts { get; set; }
    public int Rules { get; set; }
    public int HardRules { get; set; }
    /// <summary>What code decides on this pack: banned terms, the era, modern words, meta words.</summary>
    public List<string> Checks { get; set; } = [];
    public List<string> Banned { get; set; } = [];
    public int Specs { get; set; }
    public int Texts { get; set; }
    public List<SnWorldFinding> Findings { get; set; } = [];
    /// <summary>Verdicts whose candidate no longer exists (a text changed, a spec went): kept, unused.</summary>
    public int StaleVerdicts { get; set; }
}

/// <summary>World rules against bridge texts and Chronicle meanings (S8 x S9 / S10). Code splits the pack's shared
/// prompts (submodules\: the setting, guidelines, world descriptions, bios) into rule sentences and decides what it can
/// - banned terms (the pack's own "never say ..." and answers\world-rules.json "banned"), a year after the pack's own,
/// modern and meta words in in-world texts when the pack forbids them. Claude gets only the pairs code cannot settle: one
/// spec text against one rule sentence that shares names or rare words with it (a rule that says something does not exist
/// first), a few per text, with a verdict key; verdicts are stored, so a pair is judged once while both texts stay.</summary>
public static class SnWorldCheck
{
    public const int MaxPerText = 3;

    public static string VerdictFile(Workspace ws) => Path.Combine(ws.DecisionsDir, "skyrimnet", "world-verdicts.json");

    public static Dictionary<string, SnWorldVerdict> Verdicts(Workspace ws) =>
        Json.Read<Dictionary<string, SnWorldVerdict>>(VerdictFile(ws)) ?? new Dictionary<string, SnWorldVerdict>();

    public static readonly string[] VerdictWords = ["fits", "bends", "contradicts"];

    /// <summary>Stores Claude's verdict for a candidate of the last check (state\skyrimnet\world-check.json).</summary>
    public static string? Judge(Workspace ws, string key, string verdict, string note) =>
        JudgeMany(ws, [(key, verdict, note)]).Errors.FirstOrDefault();

    /// <summary>Several verdicts at once (G5, like `decide answer`): each checked as Judge does; the good ones stored in
    /// one write, the bad ones returned as "KEY: why".</summary>
    public static (int Stored, List<string> Errors) JudgeMany(Workspace ws, IReadOnlyList<(string Key, string Verdict, string Note)> items)
    {
        var errors = new List<string>();
        var last = Json.Read<SnWorldCheckReport>(Path.Combine(ws.StateDir, "skyrimnet", "world-check.json"));
        var all = Verdicts(ws);
        var stored = 0;
        foreach (var (key, verdict, note) in items)
        {
            string? Bad()
            {
                if (!VerdictWords.Contains(verdict)) return $"verdict '{verdict}': fits | bends | contradicts";
                if (verdict != "fits" && string.IsNullOrWhiteSpace(note)) return "a 'bends' or 'contradicts' verdict needs a note: what the text says against the rule";
                return null;
            }
            var f = last?.Findings.FirstOrDefault(x => x.Key != null && x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            var why = f == null ? $"no candidate {key} in the last check (concord skyrimnet worldcheck)" : Bad();
            if (why != null) { errors.Add(items.Count == 1 ? why : $"{key}: {why}"); continue; }
            all[f!.Key!] = new SnWorldVerdict { Verdict = verdict, Note = note.Trim(), Spec = $"{f.Kind} {f.Spec}", Field = f.Field, Rule = f.RuleId ?? "", Date = $"{DateTime.Now:yyyy-MM-dd}" };
            stored++;
        }
        if (stored > 0) Json.Write(VerdictFile(ws), all);
        return (stored, errors);
    }

    /// <summary>A verdict file: one line per pair, "KEY fits|bends|contradicts NOTE..." (the note may be quoted); blank
    /// lines and '#' comments skipped. Lines with fewer than two words come back as errors.</summary>
    public static (List<(string Key, string Verdict, string Note)> Items, List<string> Errors) VerdictLines(string text)
    {
        var items = new List<(string, string, string)>();
        var errors = new List<string>();
        foreach (var (raw, n) in text.Split('\n').Select((l, i) => (l.Trim(), i + 1)))
        {
            if (raw.Length == 0 || raw.StartsWith('#')) continue;
            var parts = raw.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) { errors.Add($"line {n}: KEY fits|bends|contradicts NOTE"); continue; }
            var note = parts.Length > 2 ? parts[2].Trim() : "";
            if (note.Length >= 2 && note[0] == '"' && note[^1] == '"') note = note[1..^1];
            items.Add((parts[0], parts[1].ToLowerInvariant(), note));
        }
        return (items, errors);
    }

    // ---- the pack's rules ----

    private static readonly Regex Heading = new(@"^\s*#{1,6}\s*(.+?)\s*#*\s*$", RegexOptions.Compiled);
    private static readonly Regex Literal = new(@"\{\{\s*""([^""{}]*)""\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex Sentence = new(@"(?<=[.!?])\s+(?=[""“'(A-Z])", RegexOptions.Compiled);
    private static readonly Regex Bullet = new(@"^\s*(?:[-*•]|\d+[.)])\s+", RegexOptions.Compiled);
    internal static readonly Regex HardRx = new(@"(?i)\b(never|nobody|no one|none|nothing|nowhere|not|no|don't|do not|doesn't|cannot|can't|must|always|only|barred|banned|forbidden|illegal)\b", RegexOptions.Compiled);

    /// <summary>A prompt's prose as rule sentences: template code dropped (a quoted literal kept: some packs render their
    /// headings that way), headings name the section, bullets and sentences split, fewer than 4 words skipped.</summary>
    public static List<SnWorldRule> Rules(string prompt, string text)
    {
        var rules = new List<SnWorldRule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var parts = prompt.Replace('\\', '/').Split('/');
        var shortName = string.Join("/", parts.TakeLast(2)).Replace(".prompt", "");
        text = SnPromptAudit.Comment.Replace(text, " ");
        text = Literal.Replace(text, "$1");
        text = SnPromptAudit.Block.Replace(text, " ");
        var section = "top";
        foreach (var raw in text.Split('\n'))
        {
            if (Heading.Match(raw) is { Success: true } h) { section = Slug(h.Groups[1].Value); continue; }
            var line = Bullet.Replace(raw, "").Trim();
            foreach (var s0 in Sentence.Split(line))
            {
                var s = Regex.Replace(s0, @"\s+", " ").Trim();
                if (s.Split(' ').Length < 4 || !seen.Add(s)) continue;
                rules.Add(new SnWorldRule($"{shortName}#{section}-{Hash(s)[..6]}", prompt, section, s, HardRx.IsMatch(s)));
            }
        }
        return rules;
    }

    /// <summary>The rules of the pack's prompts that render: under submodules\ (top-level prompts are task instructions -
    /// a diary, a song, a memory - not the world), not won by another layer.</summary>
    public static List<SnWorldRule> Rules(SnWorldRulesReport wr, SnState st)
    {
        var hidden = wr.Hidden.Select(h => h.Split(": ")[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rules = new List<SnWorldRule>();
        foreach (var e in st.Entries.Where(e => e.Root == "prompts" && wr.Files.Contains(e.Display, StringComparer.OrdinalIgnoreCase)))
        {
            if (!e.Display.StartsWith("submodules/", StringComparison.OrdinalIgnoreCase) || hidden.Contains(e.Display)) continue;
            var own = e.Copies.FirstOrDefault(c => c.Layer.Equals(wr.Layer, StringComparison.OrdinalIgnoreCase));
            if (own != null) rules.AddRange(Rules(e.Display, SnPromptAudit.SafeRead(own)));
        }
        return rules;
    }

    // ---- the specs' texts ----

    /// <summary>What a bridge renders: action and parameter descriptions (instructions to the action selector), the event
    /// string, tell and Chronicle texts (in-world). Title and why are documentation, never rendered.</summary>
    public static IEnumerable<SnSpecText> Texts(BridgeSpec s, string source, bool used)
    {
        SnSpecText T(string field, string? text, bool inWorld) => new("bridge", s.Id, source, field, text ?? "", inWorld, used);
        foreach (var a in s.Actions)
        {
            yield return T($"{a.Name}.description", a.Description, false);
            foreach (var p in a.Params)
            {
                yield return T($"{a.Name}.{p.Name}", p.Description, false);
                foreach (var (k, v) in p.Options) yield return T($"{a.Name}.{p.Name}.{k}", v, false);
            }
            yield return T($"{a.Name}.event_string", a.EventString, true);
            for (var i = 0; i < a.Do.Count; i++)
            {
                if (a.Do[i].Tell is { } t) yield return T($"{a.Name}.do[{i}].tell", t.Text, true);
                if (a.Do[i].Chronicle is { } c) yield return T($"{a.Name}.do[{i}].chronicle", c.Text, true);
            }
        }
    }

    /// <summary>What a Chronicle entry renders (ChronicleGen): title, about, stage meanings, option texts (in-world), clock
    /// questions (an instruction to the owner).</summary>
    public static IEnumerable<SnSpecText> Texts(ChronicleType c, string source, bool used)
    {
        SnSpecText T(string field, string? text, bool inWorld) => new("chronicle", c.Type, source, field, text ?? "", inWorld, used);
        yield return T("title", c.Title, true);
        yield return T("about", c.About, true);
        foreach (var s in c.Stages) yield return T($"stages[{s.Value}].meaning", s.Meaning, true);
        foreach (var d in c.Due)
        {
            yield return T($"due[{d.Id}].question", d.Question, false);
            foreach (var o in d.Options) yield return T($"due[{d.Id}].options[{o.Key}]", o.Text, true);
        }
    }

    /// <summary>Every bridge and Chronicle text: library, workspace and the drafts (staging\bridges\drafts,
    /// state\chronicle\drafts; their TODO texts skipped).</summary>
    public static (List<SnSpecText> Texts, int Specs) SpecTexts(Workspace ws)
    {
        var texts = new List<SnSpecText>();
        var specs = 0;
        var chosenB = BridgeSpecs.Chosen(ws);
        foreach (var (s, _, src) in BridgeSpecs.All(ws).Where(x => !x.Spec.Id.StartsWith('!')))
        {
            specs++;
            texts.AddRange(Texts(s, src, src == "workspace" ? s.Enabled : chosenB.Contains(s.Id)));
        }
        var chosenC = ChronicleSpecs.Chosen(ws);
        foreach (var (c, _, src) in ChronicleSpecs.All(ws).Where(x => !x.Spec.Type.StartsWith('!')))
        {
            specs++;
            texts.AddRange(Texts(c, src, src == "workspace" ? c.Enabled : chosenC.Contains(c.Type)));
        }
        foreach (var s in Drafts<BridgeSpec>(Path.Combine(ws.StagingDir, "bridges", "drafts")).Where(s => s.Id.Length > 0))
        {
            specs++;
            texts.AddRange(Texts(s, "draft", false));
        }
        foreach (var c in Drafts<ChronicleType>(Path.Combine(ws.StateDir, "chronicle", "drafts")).Where(c => c.Type.Length > 0))
        {
            specs++;
            texts.AddRange(Texts(c, "draft", false));
        }
        return (texts.Where(t => !string.IsNullOrWhiteSpace(t.Text) && !t.Text.Contains("TODO")).ToList(), specs);
    }

    private static readonly YamlDotNet.Serialization.IDeserializer De = new YamlDotNet.Serialization.DeserializerBuilder()
        .WithNamingConvention(YamlDotNet.Serialization.NamingConventions.UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build();

    /// <summary>Every document of every draft file; one that does not parse is skipped (a draft is work in progress).</summary>
    private static IEnumerable<T> Drafts<T>(string dir) where T : class
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.yaml").OrderBy(x => x, StringComparer.Ordinal))
            foreach (var doc in Regex.Split(File.ReadAllText(f), @"^---\s*$", RegexOptions.Multiline))
            {
                T? t = null;
                try { t = De.Deserialize<T>(doc); }
                catch (YamlDotNet.Core.YamlException) { }
                if (t != null) yield return t;
            }
    }

    // ---- the comparison ----

    private static readonly Regex Era = new(@"\b([1-4])E\s?(\d{1,3})\b", RegexOptions.Compiled);
    private static readonly Regex BanPhrase = new(@"(?i)\b(?:never|don't|do not|avoid)\s+(?:say(?:ing)?|us(?:e|ing)|writ(?:e|ing)|call(?:ing)?(?:\s+\w+)?)\s+((?:[""“][^""”]{2,40}[""”](?:\s*(?:,|or|and|nor)\s*)?)+)", RegexOptions.Compiled);
    private static readonly Regex Quoted = new(@"[""“]([^""”]{2,40})[""”]", RegexOptions.Compiled);
    private static readonly Regex ModernRule = new(@"(?i)\bno modern\b|\bmodern (?:language|words|slang|speech|idioms?|terms)\b", RegexOptions.Compiled);
    private static readonly Regex MetaRule = new(@"(?i)meta-?commentary|break(?:s|ing)? character|fourth wall|out of character", RegexOptions.Compiled);
    private static readonly Regex Modern = new(@"(?i)\b(okay|ok|guys|dude|cops?|police|phones?|internet|computers?|guns?|dollars?|teenagers?|weekends?|awesome|cool guy)\b", RegexOptions.Compiled);
    private static readonly Regex Meta = new(@"\b(NPCs?|MCM|PC|[Mm]ods?|[Qq]uest ?markers?|[Cc]onsole|[Ss]ave ?games?|[Rr]eload(?:s|ed|ing)?|[Hh]otkeys?|[Gg]ame ?mechanics?|[Pp]layer character)\b", RegexOptions.Compiled);
    private static readonly Regex[] Absent =
    [
        new(@"(?i)\bno one has (?:ever )?(?:seen|heard of|met) (?:an?|the|any) ([a-z]+)", RegexOptions.Compiled),
        new(@"(?i)\bthere (?:are|is) no ([a-z]+)", RegexOptions.Compiled),
        new(@"(?i)\bno ([a-z]+) (?:has|have) been seen", RegexOptions.Compiled),
        new(@"(?i)\b([a-z]+?)s? (?:do|does) not exist", RegexOptions.Compiled),
    ];
    private static readonly Regex Placeholder = new(@"\{\{.*?\}\}|\{%.*?%\}|\{[a-z_]+\}", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex ContentWord = new(@"[A-Za-z][A-Za-z'’-]{3,}", RegexOptions.Compiled);
    private static readonly Regex ShortWord = new(@"[A-Za-z][A-Za-z'’-]{2,}", RegexOptions.Compiled);
    private static readonly Regex CapWord = new(@"\b[A-Z][a-z][A-Za-z'’-]{1,}\b", RegexOptions.Compiled);

    /// <summary>Common 4+ letter words that say nothing about the world (with the prompt audit's stop words).</summary>
    private static readonly HashSet<string> Stop4 = new(StringComparer.OrdinalIgnoreCase)
    {
        "that", "with", "they", "them", "their", "what", "when", "from", "have", "will", "this", "into", "your", "only", "more",
        "most", "some", "than", "then", "were", "been", "does", "each", "here", "just", "like", "make", "much", "must", "over",
        "such", "very", "want", "well", "also", "even", "ever", "come", "done", "down", "away", "know", "said", "says", "once",
        "upon", "onto", "both", "same", "many", "next", "made", "used", "uses", "using", "else", "right", "line", "lines", "name",
        "names", "thing", "things", "time", "times", "people", "person", "yours", "yourself", "himself", "herself", "itself",
        "themselves", "doesn", "didn", "isn't", "don't", "can't", "it's", "one's", "make", "makes", "give", "gives", "gets",
        "keep", "keeps", "goes", "going", "took", "takes", "taking", "take", "being", "really", "whatever", "whoever", "every", "everyone",
        "anyone", "nobody", "none", "nothing", "never", "always", "only", "should", "would", "could", "might", "shall", "unless",
        "until", "where", "while", "which", "there", "these", "those", "other", "others", "another", "about",
    };

    private static string Stem(string w)
    {
        w = w.ToLowerInvariant().Replace('’', '\'');
        if (w.EndsWith("'s")) w = w[..^2];
        w = w.Trim('\'', '-');
        if (w.Length > 5 && w.EndsWith("ies")) return w[..^3] + "y";
        if (w.Length > 5 && (w.EndsWith("ches") || w.EndsWith("shes") || w.EndsWith("sses") || w.EndsWith("xes"))) return w[..^2];
        if (w.Length > 4 && w.EndsWith('s') && !w.EndsWith("ss") && !w.EndsWith("us")) return w[..^1];
        return w;
    }

    /// <summary>Topic families (stemmed members): a spec and a rule on the same topic often use different words - "jailed
    /// by the guards" against "prison is rarely chains". A family counts as one shared token, "@name".</summary>
    private static readonly Dictionary<string, string> Concept = new Dictionary<string, string[]>
    {
        ["captivity"] = ["captive", "captivity", "captor", "prisoner", "prison", "jail", "jailed", "imprisoned", "bound", "bondage", "bind",
            "chain", "chained", "shackle", "shackled", "restrain", "restrained", "slave", "slavery", "slaver", "enslave", "enslaved", "thrall",
            "indenture", "indentured", "bonded", "collar", "collared", "escape", "escaped", "runaway", "ransom", "hostage", "kidnap",
            "kidnapped", "abduct", "abducted", "capture", "captured", "release", "released", "rescue", "rescued", "freed"],
        ["violence"] = ["beat", "beaten", "beating", "kill", "killed", "killer", "murder", "murdered", "torture", "tortured", "wound",
            "wounded", "fight", "fought", "attack", "attacked", "defeat", "defeated", "surrender", "surrendered", "maim", "maimed"],
        ["sex"] = ["rape", "raped", "rapist", "sexual", "bedded", "whore", "brothel", "lust", "naked", "lover"],
        ["marriage"] = ["marry", "married", "marriage", "spouse", "wife", "husband", "wedding", "betrothed", "widow"],
        ["law"] = ["guard", "lawful", "illegal", "crime", "criminal", "arrest", "arrested", "bounty", "sentence", "sentenced", "court",
            "justice", "jarl", "curfew", "outlaw", "hang", "hanged"],
        ["money"] = ["coin", "gold", "debt", "debtor", "septim", "price", "paid", "sold", "sale", "bought", "trade", "trader", "merchant", "wage"],
        ["war"] = ["war", "soldier", "army", "legion", "legionnaire", "stormcloak", "imperial", "thalmor", "rebel", "deserter"],
        ["faith"] = ["divine", "daedra", "daedric", "temple", "priest", "priestess", "worship", "talos", "shrine", "prayer"],
        ["children"] = ["child", "children", "kid", "orphan", "orphanage", "infant", "baby"],
        ["magic"] = ["magic", "mage", "spell", "wizard", "witch", "sorcery", "sorcerer", "necromancer", "enchant"],
    }.SelectMany(kv => kv.Value.Select(w => (w, kv.Key))).ToDictionary(x => x.w, x => "@" + x.Key, StringComparer.Ordinal);

    private static HashSet<string> WordsOf(string text)
    {
        var words = ContentWord.Matches(text).Select(m => Stem(m.Value))
            .Where(w => w.Length >= 4 && !Stop4.Contains(w) && !SnPromptAudit.Stop.Contains(w)).ToHashSet(StringComparer.Ordinal);
        foreach (var w in ShortWord.Matches(text).Select(m => Stem(m.Value)).ToList())
            if (Concept.TryGetValue(w, out var c)) words.Add(c);
        return words;
    }

    private static bool SameMember(string concept, HashSet<string> a, HashSet<string> b) =>
        a.Any(w => b.Contains(w) && Concept.TryGetValue(w, out var c) && c == concept);

    public static string Plain(string text) => Regex.Replace(Placeholder.Replace(text, " "), @"\s+", " ").Trim();

    /// <summary>A text as Claude reads it: template variables kept short ({player.name}), whitespace collapsed.</summary>
    public static string Show(string text) =>
        Regex.Replace(Regex.Replace(text, @"\{\{\s*([A-Za-z_.]+)\s*\}\}", "{$1}"), @"\s+", " ").Trim();

    private static bool Has(string text, string term) =>
        Regex.IsMatch(text, @"(?i)(?<![A-Za-z])" + Regex.Escape(term) + @"(?![A-Za-z])");

    /// <summary>Banned phrases the pack spells out itself: never say "X", do not use "Y" or "Z".</summary>
    public static List<string> PackBanned(IEnumerable<SnWorldRule> rules) =>
        rules.SelectMany(r => BanPhrase.Matches(r.Text).SelectMany(m => Quoted.Matches(m.Groups[1].Value).Select(q => q.Groups[1].Value.Trim())))
            .Where(t => t.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static SnWorldCheckReport Run(Workspace ws, SnWorldRulesReport wr, SnState st)
    {
        if (wr.Answer?.StartsWith("none", StringComparison.OrdinalIgnoreCase) == true)
            return new SnWorldCheckReport { Skipped = "setup.world_rules = none (your answer)" };
        if (wr.Layer == null)
            return new SnWorldCheckReport { Skipped = wr.How == "ambiguous" ? "more than one layer looks like a world-rules pack - pin yours: concord skyrimnet world LAYER" : "no world-rules pack among the SkyrimNet layers" };
        var rules = Rules(wr, st);
        var (texts, specs) = SpecTexts(ws);
        var r = Check(rules, SnWorldRules.Banned(ws), texts, Verdicts(ws));
        r.Layer = wr.Layer;
        r.Prompts = rules.Select(x => x.Prompt).Distinct().Count();
        r.Specs = specs;
        return r;
    }

    /// <summary>The last `skyrimnet world` / audit's state (world-rules.json, content.json): no profile or VFS read - the
    /// pack's own prompt files are read by the paths stored there. Null when they are missing.</summary>
    public static (SnWorldRulesReport Wr, SnState St)? FromState(Workspace ws)
    {
        var dir = Path.Combine(ws.StateDir, "skyrimnet");
        var wr = Json.Read<SnWorldRulesReport>(Path.Combine(dir, "world-rules.json"));
        var st = Json.Read<SnState>(Path.Combine(dir, "content.json"));
        return wr == null || st == null ? null : (wr, st);
    }

    /// <summary>The comparison, pure: code findings, then the candidate pairs for Claude with the stored verdicts applied.</summary>
    public static SnWorldCheckReport Check(List<SnWorldRule> rules, List<string> userBanned, List<SnSpecText> texts, Dictionary<string, SnWorldVerdict> verdicts)
    {
        var r = new SnWorldCheckReport { Rules = rules.Count, HardRules = rules.Count(x => x.Hard), Texts = texts.Count };
        var packBanned = PackBanned(rules);
        r.Banned = packBanned.Concat(userBanned).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (r.Banned.Count > 0) r.Checks.Add($"banned terms ({packBanned.Count} from the pack, {userBanned.Count} yours)");
        // the pack's year = the latest it mentions (a pack that tells history names older years more often): a text set
        // after it contradicts it; an earlier year is history
        var era = rules.SelectMany(x => Era.Matches(x.Text).Select(m => (Rule: x, Era: int.Parse(m.Groups[1].Value), Year: int.Parse(m.Groups[2].Value))))
            .OrderByDescending(x => x.Era).ThenByDescending(x => x.Year).FirstOrDefault();
        if (era.Rule != null) r.Checks.Add($"the year: {era.Era}E {era.Year} ({era.Rule.Id})");
        var modern = rules.FirstOrDefault(x => ModernRule.IsMatch(x.Text));
        if (modern != null) r.Checks.Add($"modern words in in-world texts ({modern.Id})");
        var meta = rules.FirstOrDefault(x => MetaRule.IsMatch(x.Text));
        if (meta != null) r.Checks.Add($"meta words in in-world texts ({meta.Id})");

        SnWorldFinding F(SnSpecText t, string level, SnWorldRule? rule, string why) => new()
        {
            Level = level, Kind = t.Kind, Spec = t.Spec, Source = t.Source, Used = t.Used, Field = t.Field, Text = Show(t.Text),
            RuleId = rule?.Id, Rule = rule?.Text, Why = why,
        };

        foreach (var t in texts)
        {
            var plain = Plain(t.Text);
            foreach (var b in r.Banned.Where(b => Has(plain, b)))
            {
                var src = packBanned.Contains(b, StringComparer.OrdinalIgnoreCase) ? rules.FirstOrDefault(x => x.Text.Contains(b, StringComparison.OrdinalIgnoreCase)) : null;
                r.Findings.Add(F(t, "error", src, $"banned term '{b}'" + (src == null ? " (your list: answers\\world-rules.json)" : "")));
            }
            if (era.Rule != null)
                foreach (Match m in Era.Matches(plain))
                {
                    var (e, y) = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
                    if (e > era.Era || e == era.Era && y > era.Year)
                        r.Findings.Add(F(t, "error", era.Rule, $"'{m.Value}' is after the world's year {era.Era}E {era.Year}"));
                }
            if (!t.InWorld) continue;
            if (modern != null && Modern.Matches(plain).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } mw)
                r.Findings.Add(F(t, "warning", modern, $"modern word(s) {string.Join(", ", mw.Select(w => $"'{w}'"))} in a text told as what happened"));
            if (meta != null && Meta.Matches(plain).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } xw)
                r.Findings.Add(F(t, "warning", meta, $"game word(s) {string.Join(", ", xw.Select(w => $"'{w}'"))} in a text told as what happened"));
        }

        // ---- candidates: shared names and rare words, rules that deny something first ----
        var lowerSeen = rules.SelectMany(x => ContentWord.Matches(x.Text).Select(m => m.Value)).Where(w => char.IsLower(w[0]))
            .Select(w => w.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        // a name: capitalized inside a sentence and never written in lower case anywhere in the pack
        var namesOf = rules.ToDictionary(x => x.Id, x => CapWord.Matches(x.Text).Where(m => m.Index > 0 && !lowerSeen.Contains(m.Value.ToLowerInvariant()))
            .Select(m => m.Value).ToHashSet(StringComparer.Ordinal));
        var wordsOf = rules.ToDictionary(x => x.Id, x => WordsOf(x.Text));
        var absentOf = rules.ToDictionary(x => x.Id, x => Absent.SelectMany(a => a.Matches(x.Text).Select(m => Stem(m.Groups[1].Value))).Where(w => w.Length >= 3).ToHashSet(StringComparer.Ordinal));
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var set in wordsOf.Values) foreach (var w in set) df[w] = df.GetValueOrDefault(w) + 1;
        var n = Math.Max(1, rules.Count);
        var rareAt = Math.Max(3, n / 15);
        double Idf(string w) => Math.Log((double)(n + 1) / (df.GetValueOrDefault(w) + 1));

        // one regex per name for the whole check, and one answer per (text, name): not texts x rules x names compiles
        var nameRx = namesOf.Values.SelectMany(s => s).Distinct(StringComparer.Ordinal)
            .ToDictionary(nm => nm, nm => new Regex($@"\b{Regex.Escape(nm)}\b"), StringComparer.Ordinal);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in texts)
        {
            var plain = Plain(t.Text);
            var words = WordsOf(plain);
            var named = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool Named(string nm) => named.TryGetValue(nm, out var hit) ? hit : named[nm] = nameRx[nm].IsMatch(plain);
            var picks = new List<(SnWorldRule Rule, int Rank, double Score, string Why)>();
            foreach (var rule in rules)
            {
                var absent = absentOf[rule.Id].Where(words.Contains).ToList();
                var names = namesOf[rule.Id].Where(Named).ToList();
                // rare words, and topic families that are not everywhere in the pack
                // a family counts only when the two use different members of it (the same word counts as itself)
                var shared = words.Intersect(wordsOf[rule.Id]).Where(w => w[0] == '@' ? df[w] <= Math.Max(3, n / 3) && !SameMember(w, words, wordsOf[rule.Id]) : df[w] <= rareAt)
                    .OrderByDescending(Idf).ThenBy(w => w, StringComparer.Ordinal).ToList();
                var score = shared.Sum(Idf) + names.Count * 2.0 + (rule.Hard ? 1 : 0);
                if (absent.Count > 0)
                    picks.Add((rule, 0, score + 10, $"the rule says there is no {string.Join(", ", absent)}"));
                else if (names.Count > 0 && (shared.Count > 0 || rule.Hard))
                    picks.Add((rule, 1, score, $"names {string.Join(", ", names)}" + (shared.Count > 0 ? $"; shares {string.Join(", ", shared.Take(6))}" : "")));
                else if (shared.Count >= 2)
                    picks.Add((rule, 2, score, $"shares {string.Join(", ", shared.Take(6))}" + (rule.Hard ? " (a binding rule)" : "")));
            }
            foreach (var p in picks.OrderBy(p => p.Rank).ThenByDescending(p => p.Score).ThenBy(p => p.Rule.Id, StringComparer.Ordinal).Take(MaxPerText))
            {
                var f = F(t, "candidate", p.Rule, p.Why);
                f.Score = Math.Round(p.Score, 2);
                f.Key = Hash($"{t.Kind}|{t.Spec}|{t.Field}|{plain}|{p.Rule.Text}")[..10];
                keys.Add(f.Key);
                if (verdicts.TryGetValue(f.Key, out var v))
                {
                    f.Verdict = v.Verdict;
                    f.Note = v.Note;
                    f.Level = v.Verdict switch { "contradicts" => "error", "bends" => "warning", _ => "judged" };
                    if (f.Level != "judged") f.Why = $"Claude: {v.Verdict} - {v.Note}";
                }
                r.Findings.Add(f);
            }
        }
        r.StaleVerdicts = verdicts.Keys.Count(k => !keys.Contains(k));
        return r;
    }

    /// <summary>Adds one spec's findings to its check result: errors (status broken), warnings, and a note with the open
    /// candidates. Returns whether it added an error.</summary>
    public static bool Apply(SnWorldCheckReport? r, string kind, string spec, string source, List<string> errors, List<string> warnings, List<string> notes)
    {
        if (r == null || r.Skipped != null) return false;
        var mine = r.Findings.Where(f => f.Kind == kind && f.Spec.Equals(spec, StringComparison.OrdinalIgnoreCase) && f.Source == source).ToList();
        foreach (var f in mine.Where(f => f.Level == "error")) errors.Add($"world rules: {f.Field}: {f.Why}" + (f.RuleId != null ? $" ({f.RuleId})" : ""));
        foreach (var f in mine.Where(f => f.Level == "warning")) warnings.Add($"world rules: {f.Field}: {f.Why}" + (f.RuleId != null ? $" ({f.RuleId})" : ""));
        var open = mine.Count(f => f.Level == "candidate");
        if (open > 0) notes.Add($"world rules: {open} text / rule pairs for Claude to judge (concord skyrimnet worldcheck -> world-check.md)");
        return mine.Any(f => f.Level == "error");
    }

    /// <summary>The world check for bridge / chronicle check: the pack found from the resolved content (no prompt read
    /// beyond the pack's own), null when there is none.</summary>
    public static SnWorldCheckReport? ForChecks(Workspace ws, SnState st)
    {
        var wr = SnWorldRules.Find(ws, st);
        return wr.Layer == null ? null : Run(ws, wr, st);
    }

    public static string Summary(SnWorldCheckReport r)
    {
        if (r.Skipped != null) return $"world check: skipped - {r.Skipped}";
        var used = r.Findings.Where(f => f.Used).ToList();
        return $"world check: {r.Rules} rules ({r.HardRules} binding) from {r.Layer} against {r.Texts} texts of {r.Specs} bridges / Chronicle entries: " +
               $"{r.Findings.Count(f => f.Level == "error")} errors ({used.Count(f => f.Level == "error")} in used specs), " +
               $"{r.Findings.Count(f => f.Level == "warning")} warnings, {r.Findings.Count(f => f.Level == "candidate")} pairs for Claude, " +
               $"{r.Findings.Count(f => f.Level == "judged")} judged fine -> world-check.md";
    }

    public static string Render(SnWorldCheckReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# World rules against bridges and the Chronicle (S8 x S9 / S10)").AppendLine();
        sb.AppendLine(Summary(r) + ".").AppendLine();
        if (r.Skipped != null) return sb.ToString();
        sb.AppendLine($"Rules: the sentences of {r.Prompts} shared prompts of {r.Layer} (submodules\\, the ones that render). " +
                      $"Code checks here: {(r.Checks.Count > 0 ? string.Join("; ", r.Checks) : "nothing the pack states as a term, a year, or no modern / meta words")}.");
        if (r.Banned.Count > 0) sb.AppendLine($"Banned: {string.Join(", ", r.Banned.Select(b => $"\"{b}\""))}.");
        string Spec(SnWorldFinding f) => $"{f.Kind} {f.Spec} ({f.Source}{(f.Used ? ", used" : "")})";
        foreach (var (level, title) in new[] { ("error", "Errors - the text contradicts a rule (fix the spec; a used one does not build)"), ("warning", "Warnings") })
        {
            var list = r.Findings.Where(f => f.Level == level).ToList();
            if (list.Count == 0) continue;
            sb.AppendLine().AppendLine($"## {title} ({list.Count})");
            foreach (var f in list)
                sb.AppendLine($"- {Spec(f)} `{f.Field}`: {f.Why}" + (f.RuleId != null ? $" - rule `{f.RuleId}`: \"{Cut(f.Rule!, 300)}\"" : "") + $" - text: \"{Cut(f.Text, 200)}\"");
        }
        var open = r.Findings.Where(f => f.Level == "candidate").ToList();
        sb.AppendLine().AppendLine($"## For Claude: {open.Count} pairs to judge");
        if (open.Count > 0)
        {
            sb.AppendLine("Read each text against its rule only. fits = no conflict (or the text is about a rumour, the past, an exception the rule allows); " +
                          "bends = it stretches the rule (say how); contradicts = the world cannot be like that. Record each: " +
                          "`concord skyrimnet worldcheck judge KEY fits|bends|contradicts \"note\"` (MCP concord_skyrimnet action=worldcheck key= verdict= note=).");
            foreach (var g in open.GroupBy(Spec))
            {
                sb.AppendLine().AppendLine($"### {g.Key}");
                foreach (var tg in g.GroupBy(f => f.Field))
                {
                    sb.AppendLine($"- `{tg.Key}`: \"{Cut(tg.First().Text, 400)}\"");
                    foreach (var f in tg) sb.AppendLine($"  - `{f.Key}` vs `{f.RuleId}`: \"{Cut(f.Rule!, 400)}\" ({f.Why})");
                }
            }
        }
        var judged = r.Findings.Count(f => f.Level == "judged");
        if (judged > 0 || r.StaleVerdicts > 0)
            sb.AppendLine().AppendLine($"Judged fine before: {judged}. Stored verdicts no current pair uses: {r.StaleVerdicts} (a text changed or a spec went).");
        return sb.ToString();
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 3)] + "...";

    private static string Slug(string s)
    {
        var slug = Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "top" : slug.Length > 32 ? slug[..32].TrimEnd('-') : slug;
    }

    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
}
