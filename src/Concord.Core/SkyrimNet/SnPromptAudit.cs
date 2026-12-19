using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.Extract;

namespace Concord.Core.SkyrimNet;

/// <summary>A prompt path provided by more than one layer. Kind: override (the winner differs from what it hides) |
/// redundant (the winner equals the next copy - harmless between plugins; an overlay copy equal to a plugin's hides that
/// plugin's later updates). BaseDropped / BaseAdded: lines of SkyrimNet's own copy the winner lacks / adds.</summary>
public sealed record SnOverride(string Path, string Winner, List<string> Hidden, string Kind, bool ReplacesBase, int BaseDropped,
    int BaseAdded, string? WinnerMinVersion, string Note);

public sealed record SnFileRef(string File, string Layer);

public sealed record SnRefProblem(string Path, string Layer, string Kind, string Detail);

/// <summary>Two prompts of different plugins that render in the same place and talk about the same things - read both:
/// a duplicate (the model hears it twice) or a contradiction (one says gagged NPCs can talk, the other not).</summary>
public sealed record SnOverlap(string Folder, string A, string LayerA, string B, string LayerB, double Score, List<string> Shared);

/// <summary>A decorator a mod's script registers (static SkyrimNetApi.RegisterDecorator call) that SkyrimNet's last log
/// does not show registered: the registering code did not run, so every prompt using it renders without it.</summary>
public sealed record SnNotRegistered(string Decorator, string Mod, string Script, List<string> UsedBy);

/// <summary>What SkyrimNet logged while rendering (last session): a template variable it could not find, or a form a
/// prompt asked for that is not in the load order - with the prompt files that mention the name.</summary>
public sealed record SnRenderEvidence(string Kind, string Name, int Count, List<string> Files);

/// <summary>A static registration of a SkyrimNet decorator found in a mod's compiled scripts.</summary>
public sealed record SnStaticDecorator(string Name, string Mod, string Script);

public sealed class SnPromptReport
{
    public List<SnOverride> Overrides { get; set; } = [];
    public Dictionary<string, List<SnFileRef>> Submodules { get; set; } = new();
    public List<SnRefProblem> Problems { get; set; } = [];
    /// <summary>Decorator -> the prompt files that call it, for decorators no registry knows.</summary>
    public Dictionary<string, List<string>> UnknownDecorators { get; set; } = new();
    public List<SnNotRegistered> NotRegistered { get; set; } = [];
    /// <summary>One cause for the whole never-registered list when the last session itself was cut short (most
    /// Papyrus-registered decorators missing at once, a short Papyrus log): not a fault of each mod. Null otherwise.</summary>
    public string? SessionCause { get; set; }
    public List<SnRenderEvidence> RenderEvidence { get; set; } = [];
    public List<SnOverlap> Overlaps { get; set; } = [];
    public int DecoratorCalls { get; set; }
    /// <summary>Every decorator / function name known to exist: the last session's registry plus what SkyrimNet's own prompts call.</summary>
    public HashSet<string> Known { get; set; } = new(StringComparer.Ordinal);
    public string RegistrySource { get; set; } = "";
}

public static class SnPromptAudit
{
    // Inja's own functions and the template language's words (prompt-file-syntax.md, WORKFLOW_PROMPTS.md)
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal)
    {
        "upper", "lower", "capitalize", "range", "at", "length", "first", "last", "sort", "join", "round", "odd", "even",
        "divisibleBy", "max", "min", "int", "float", "default", "exists", "existsIn", "isString", "isArray", "isBoolean",
        "isFloat", "isInteger", "isNumber", "isObject", "replace", "contains", "super", "if", "for", "in", "and", "or", "not",
        "set", "include", "extends", "block", "elif", "else", "endif", "endfor", "true", "false", "null",
    };

    internal static readonly Regex Block = new(@"\{\{(.*?)\}\}|\{%(.*?)%\}", RegexOptions.Singleline | RegexOptions.Compiled);
    internal static readonly Regex Comment = new(@"\{#.*?#\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex EligibilityDecorator = new(@"decoratorName\s*:\s*[""']?([A-Za-z_]\w*)", RegexOptions.Compiled);
    private static readonly Regex Call = new(@"(?<![\w.])([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled);
    private static readonly Regex Strings = new(@"""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'", RegexOptions.Compiled);
    private static readonly Regex Section = new(@"^\s*\[\s*(end\s+)?(system|user|assistant|cache|raw)\s*\]\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TemplateRef = new(@"render_template\(\s*""([^""]+)""|\{%\s*include\s+""([^""]+)""", RegexOptions.Compiled);
    private static readonly Regex SubRef = new(@"render_subcomponent\(\s*""([^""]+)""", RegexOptions.Compiled);
    internal static readonly Regex Word = new(@"[A-Za-z][A-Za-z_]{4,}", RegexOptions.Compiled);
    private static readonly Regex SepRun = new(@"[\\/]+", RegexOptions.Compiled);
    internal static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "actor", "actorname", "actoruuid", "first_person", "render_mode", "decnpc", "their", "about", "which", "would", "there",
        "these", "those", "while", "should", "could", "other", "being", "where", "player", "npc_data", "possessivepronoun",
        "subjectivepronoun", "objectivepronoun", "reflexivepronoun", "capitalize", "endif", "endfor", "target", "speaker",
        "always", "never", "something", "someone", "because", "without", "within", "around", "every", "still", "after",
        "before", "under", "their", "them", "they", "with", "from", "this", "that", "into", "when", "what", "have", "will",
    };

    /// <param name="papyrus">the first and last time stamp of Papyrus.0.log (the same last session), when it exists.</param>
    public static SnPromptReport Run(SnState st, SnLog? log, IReadOnlyList<SnStaticDecorator>? registrations = null,
        (DateTime? First, DateTime? Last)? papyrus = null)
    {
        var r = new SnPromptReport();
        var prompts = st.Entries.Where(e => e.Root == "prompts" && e.Path.EndsWith(".prompt")).ToList();
        var byPath = prompts.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        var layerOf = st.Layers.ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Text(SnCopy c) => texts.TryGetValue(c.FullPath + "|" + c.Archive, out var t) ? t
            : texts[c.FullPath + "|" + c.Archive] = SafeRead(c);

        // 1. overrides
        foreach (var e in prompts.Where(e => e.Copies.Count > 1))
        {
            var w = e.Winner;
            var baseCopy = e.Copies.FirstOrDefault(c => c.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase));
            var replacesBase = baseCopy != null && !ReferenceEquals(baseCopy, w);
            int dropped = 0, added = 0;
            if (replacesBase && w.Hash != baseCopy!.Hash)
            {
                var bl = Lines(Text(baseCopy));
                var wl = Lines(Text(w));
                dropped = bl.Count(l => !wl.Contains(l));
                added = wl.Count(l => !bl.Contains(l));
                TurnTaking(r, e.Display, w.Layer, Comment.Replace(Text(baseCopy), ""), Comment.Replace(Text(w), ""));
                SnRecall.GatePromptProblems(r, e.Path, e.Display, w.Layer, Comment.Replace(Text(baseCopy), ""), Comment.Replace(Text(w), ""));
            }
            var redundant = w.Hash == e.Copies[1].Hash;
            var minV = layerOf.GetValueOrDefault(w.Layer)?.MinVersion;
            var note = redundant
                ? w.Layer == "overlay"
                    ? $"your dashboard copy equals {e.Copies[1].Layer}'s file: it hides that plugin's later updates - revert the overlay copy unless you want to freeze it"
                    : $"identical to {e.Copies[1].Layer}'s copy: rendered once, harmless"
                : replacesBase
                    ? $"replaces SkyrimNet's own prompt (base {st.BaseVersion}; {w.Layer} written for {minV ?? "?"}): {dropped} base lines missing, {added} added - check it against the current base after every SkyrimNet update"
                    : $"{w.Layer} replaces {string.Join(", ", e.Copies.Skip(1).Select(c => c.Layer))}'s version";
            r.Overrides.Add(new SnOverride(e.Display, w.Layer, e.Copies.Skip(1).Select(c => c.Layer).ToList(), redundant ? "redundant" : "override",
                replacesBase, dropped, added, minV, note));
        }

        // 2. submodule assembly (files of one folder are combined in filename order)
        foreach (var g in prompts.Where(e => e.Path.StartsWith("submodules/")).GroupBy(e => e.Path.Split('/')[1]).OrderBy(g => g.Key))
            r.Submodules[g.Key] = g.OrderBy(e => e.Path.Split('/')[^1], StringComparer.OrdinalIgnoreCase)
                .Select(e => new SnFileRef(e.Display.Split('/')[^1], e.Winner.Layer)).ToList();

        // 3. per file: section markers in submodules, references, decorator calls. A problem in SkyrimNet's own prompt
        // is an upstream bug (reported, not fixed here).
        var bodies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var calls = new List<(string Name, string File, string Layer)>();
        foreach (var e in prompts)
        {
            var text = Text(e.Winner);
            bodies[e.Path] = text;
            var layer = e.Winner.Layer;
            var who = layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase) ? " (SkyrimNet's own prompt: report it upstream)" : "";
            var code = Comment.Replace(text, "");
            if (e.Path.StartsWith("submodules/") && Section.IsMatch(code))
                r.Problems.Add(new SnRefProblem(e.Display, layer, "section-marker", "a chat section marker ([ system ] / [ user ]...) inside a submodule - only top-level prompts may use them" + who));
            foreach (Match m in TemplateRef.Matches(code))
            {
                // separators may be written "\\", "/" or doubled ("submodules//system_head//0010_setting")
                var target = SepRun.Replace(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, "/").Trim('/');
                var file = target.EndsWith(".prompt") ? target : target + ".prompt";
                if (!byPath.ContainsKey(file) && !target.Contains("{{"))
                    r.Problems.Add(new SnRefProblem(e.Display, layer, "missing-template", $"renders '{target}', which no layer provides" + who));
            }
            foreach (Match m in SubRef.Matches(code))
                if (!r.Submodules.ContainsKey(m.Groups[1].Value) && !m.Groups[1].Value.Contains("{{"))
                    r.Problems.Add(new SnRefProblem(e.Display, layer, "missing-submodule",
                        $"renders submodule folder '{m.Groups[1].Value}', which has no files (arguments swapped? render_subcomponent(folder, mode))" + who));
            foreach (Match b in Block.Matches(code))
                foreach (Match c in Call.Matches(Strings.Replace(b.Value, "\"\"")))
                    if (!Builtins.Contains(c.Groups[1].Value)) calls.Add((c.Groups[1].Value, e.Display, layer));
        }
        // action eligibility decorators: the same registry, so the never-registered list covers them too (actions.md
        // points back here)
        foreach (var e in st.Entries.Where(e => e.Root == "actions" && e.Active))
            foreach (Match m in EligibilityDecorator.Matches(Text(e.Winner)))
                calls.Add((m.Groups[1].Value, e.Display + " (eligibility)", e.Winner.Layer));
        // known = what SkyrimNet registered in its last session, plus whatever SkyrimNet's own prompts call (they ship
        // working, so their utility functions - append, has_key, get_scene_context... - exist even when not logged)
        var known = log?.Decorators.Keys.ToHashSet(StringComparer.Ordinal) ?? [];
        var fromBase = calls.Where(c => c.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        r.RegistrySource = log != null
            ? $"SkyrimNet.log of {log.Taken:yyyy-MM-dd HH:mm} ({log.Build}): {known.Count} decorators, plus {fromBase.Count(n => !known.Contains(n))} functions SkyrimNet's own prompts use"
            : "no SkyrimNet.log - decorator names not checked";
        r.DecoratorCalls = calls.Count;
        if (log != null)
        {
            known.UnionWith(fromBase);
            r.Known = known;
            var registeredBy = (registrations ?? []).GroupBy(x => x.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var g in calls.Where(c => !known.Contains(c.Name)).GroupBy(c => c.Name).OrderBy(g => g.Key))
            {
                var files = g.Select(c => $"{c.File} ({c.Layer})").Distinct().ToList();
                if (registeredBy.TryGetValue(g.Key, out var reg))
                    r.NotRegistered.Add(new SnNotRegistered(g.Key, reg.Mod, reg.Script, files));
                else
                    r.UnknownDecorators[g.Key] = files;
            }
            r.SessionCause = SessionCause(log, registrations ?? [], papyrus);
            // render evidence: names SkyrimNet could not resolve while rendering, traced to the prompts that mention them
            foreach (var (name, n) in log.MissingVariables.OrderByDescending(kv => kv.Value))
                r.RenderEvidence.Add(new SnRenderEvidence("variable", name, n, Mentions(name.Split('.')[0])));
            foreach (var (name, f) in log.MissingForms.OrderByDescending(kv => kv.Value.Count))
                r.RenderEvidence.Add(new SnRenderEvidence(f.Kind, name, f.Count, Mentions(name)));
            // templates SkyrimNet named as rendering with missing variables (character bios grouped)
            var bios = log.TemplatesWithMissing.Where(kv => kv.Key.StartsWith("characters/", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var (t, n) in log.TemplatesWithMissing.Where(kv => !kv.Key.StartsWith("characters/", StringComparison.OrdinalIgnoreCase)).OrderByDescending(kv => kv.Value))
            {
                var e = byPath.GetValueOrDefault(t + ".prompt");
                r.RenderEvidence.Add(new SnRenderEvidence("template", t, n, e != null ? [$"{e.Display} ({e.Winner.Layer})"] : []));
            }
            if (bios.Count > 0)
                r.RenderEvidence.Add(new SnRenderEvidence("template", $"characters/* ({bios.Count} bios)", bios.Max(kv => kv.Value), ["character bios: the missing variables come from the bio submodules above"]));
        }

        List<string> Mentions(string token) => bodies.Where(kv => kv.Value.Contains(token, StringComparison.OrdinalIgnoreCase))
            .Select(kv => $"{byPath[kv.Key].Display} ({byPath[kv.Key].Winner.Layer})").Take(8).ToList();

        // 4. overlaps between plugins in one render context (same folder), by shared distinctive words
        var docFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var words = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, text) in bodies)
        {
            var set = Word.Matches(Comment.Replace(text, " ")).Select(m => m.Value.ToLowerInvariant()).Where(w => !Stop.Contains(w)).ToHashSet();
            words[path] = set;
            foreach (var w in set) docFreq[w] = docFreq.GetValueOrDefault(w) + 1;
        }
        var nDocs = Math.Max(1, bodies.Count);
        foreach (var g in prompts.Where(e => !e.Winner.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase))
                     .GroupBy(e => Path.GetDirectoryName(e.Path)!.Replace('\\', '/')))
        {
            var list = g.ToList();
            for (var i = 0; i < list.Count; i++)
                for (var j = i + 1; j < list.Count; j++)
                {
                    if (list[i].Winner.Layer.Equals(list[j].Winner.Layer, StringComparison.OrdinalIgnoreCase)) continue;
                    var a = words[list[i].Path];
                    var b = words[list[j].Path];
                    // distinctive = rare across all prompts (idf); the score is the idf-weighted share of the smaller file's words
                    double W(string w) => Math.Log((double)nDocs / docFreq[w]);
                    var shared = a.Intersect(b).Where(w => docFreq[w] <= Math.Max(3, nDocs / 50)).ToList();
                    if (shared.Count < 3) continue;
                    var smaller = a.Count <= b.Count ? a : b;
                    var score = shared.Sum(W) / Math.Max(1e-9, smaller.Sum(W));
                    if (score < 0.12) continue;
                    r.Overlaps.Add(new SnOverlap(g.Key, list[i].Display, list[i].Winner.Layer, list[j].Display, list[j].Winner.Layer,
                        Math.Round(score, 2), shared.OrderByDescending(W).Take(10).ToList()));
                }
        }
        r.Overlaps = r.Overlaps.OrderByDescending(o => o.Score).ToList();
        return r;
    }

    public static string Render(SnState st, SnPromptReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# SkyrimNet prompt audit - base {st.BaseVersion}, {st.Entries.Count(e => e.Root == "prompts")} prompt paths");
        sb.AppendLine($"Decorator registry: {r.RegistrySource}; {r.DecoratorCalls} decorator calls checked.").AppendLine();
        var ov = r.Overrides.Where(o => o.Kind == "override").ToList();
        var red = r.Overrides.Where(o => o.Kind == "redundant").ToList();
        sb.AppendLine($"## Overrides ({ov.Count}) - one layer replaces another's prompt");
        foreach (var o in ov.OrderByDescending(o => o.ReplacesBase).ThenBy(o => o.Winner).ThenBy(o => o.Path))
            sb.AppendLine($"- `{o.Path}` - **{o.Winner}** over {string.Join(", ", o.Hidden)}: {o.Note}");
        sb.AppendLine().AppendLine($"## Identical copies ({red.Count})");
        foreach (var o in red) sb.AppendLine($"- `{o.Path}` - {o.Winner} = {o.Hidden[0]}: {o.Note}");
        sb.AppendLine().AppendLine($"## Problems ({r.Problems.Count})");
        foreach (var p in r.Problems) sb.AppendLine($"- [{p.Kind}] `{p.Path}` ({p.Layer}): {p.Detail}");
        sb.AppendLine().AppendLine($"## Decorators a mod registers that SkyrimNet did not register last session ({r.NotRegistered.Count})" + (r.SessionCause != null
            ? $" - ONE CAUSE FOR ALL: {r.SessionCause}"
            : " - the registering script did not run: every prompt below renders without its data"));
        foreach (var n in r.NotRegistered)
            sb.AppendLine($"- `{n.Decorator}` - registered by {n.Script} ({n.Mod}); used by {string.Join("; ", n.UsedBy.Take(4))}{(n.UsedBy.Count > 4 ? $" (+{n.UsedBy.Count - 4})" : "")}");
        sb.AppendLine().AppendLine($"## What SkyrimNet could not resolve while rendering last session ({r.RenderEvidence.Count})");
        foreach (var x in r.RenderEvidence)
            sb.AppendLine(x.Kind == "template"
                ? $"- template `{x.Name}` rendered with up to {x.Count} missing variable(s)" + (x.Files.Count > 0 ? $" - {x.Files[0]}" : " - built at runtime (no file)")
                : $"- {x.Kind} `{x.Name}` x{x.Count}" + (x.Files.Count > 0 ? $" - mentioned by {string.Join("; ", x.Files.Take(4))}{(x.Files.Count > 4 ? " ..." : "")}"
                                                                 : " - no prompt file names it (built at runtime)"));
        sb.AppendLine().AppendLine($"## Functions not seen anywhere ({r.UnknownDecorators.Count}) - not in SkyrimNet's registry or its own prompts, and no render error logged: verify once (SkyrimNet MCP validate_prompt, or the dashboard's Decorators page); a missing one fails the render with 'function not found'");
        foreach (var (d, files) in r.UnknownDecorators.OrderBy(kv => kv.Key))
            sb.AppendLine($"- `{d}` in {string.Join("; ", files.Take(4))}{(files.Count > 4 ? $" (+{files.Count - 4})" : "")}");
        sb.AppendLine().AppendLine($"## Overlapping prompts ({r.Overlaps.Count}) - same place, same subject, different plugins: read both (duplicate or contradiction)");
        foreach (var o in r.Overlaps.Take(60))
            sb.AppendLine($"- {o.Score:0.00} `{o.A}` ({o.LayerA}) ~ `{o.B}` ({o.LayerB}) - shared: {string.Join(", ", o.Shared)}");
        sb.AppendLine().AppendLine("## Submodule assembly (files combined in this order; * = not SkyrimNet's own)");
        foreach (var (folder, files) in r.Submodules)
        {
            var mine = files.Count(f => !f.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase));
            sb.AppendLine($"### {folder} ({files.Count} files, {mine} from plugins / your edits)");
            foreach (var f in files.Where(f => !f.Layer.Equals("skyrimnet.base", StringComparison.OrdinalIgnoreCase)))
                sb.AppendLine($"- * {f.File} ({f.Layer})");
        }
        return sb.ToString();
    }

    private static HashSet<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => Regex.Replace(l.Trim(), @"\s+", " ")).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);

    private static readonly Regex SpeechTurn = new(@"\bspeech_turn\b", RegexOptions.Compiled);

    /// <summary>An override of SkyrimNet's own prompt that drops what the base copy renders. SkyrimNet 0.28's turn-taking
    /// puts the lines merged into one turn in `speech_turn` (submodules/user_final_instructions/0805_merged_events, rendered
    /// by dialogue_response in "full" mode): an override without it makes NPCs answer one line and ignore the merged ones.</summary>
    internal static void TurnTaking(SnPromptReport r, string path, string layer, string baseCode, string winnerCode)
    {
        if (SpeechTurn.IsMatch(baseCode) && !SpeechTurn.IsMatch(winnerCode))
            r.Problems.Add(new SnRefProblem(path, layer, "drops-speech-turn",
                "SkyrimNet's copy reads speech_turn (0.28 turn-taking: the other lines merged into this turn); this override does not - " +
                "NPCs answer one line and miss the rest. Copy the speech_turn block from the base file into it"));
        var kept = Renders(winnerCode);
        foreach (var t in Renders(baseCode).Where(t => !kept.Contains(t)).Order(StringComparer.Ordinal))
            r.Problems.Add(new SnRefProblem(path, layer, "drops-render",
                $"SkyrimNet's copy renders '{t}', this override does not: whatever SkyrimNet adds there never reaches the model" +
                (t == "user_final_instructions" ? " (in 0.28 that includes the speech_turn block of merged lines)" : "")));
    }

    /// <summary>Templates and submodule folders a prompt renders (separators normalised).</summary>
    private static HashSet<string> Renders(string code)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in TemplateRef.Matches(code))
            set.Add(SepRun.Replace(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, "/").Trim('/').Replace(".prompt", ""));
        foreach (Match m in SubRef.Matches(code)) set.Add(m.Groups[1].Value);
        set.RemoveWhere(t => t.Contains("{{"));
        return set;
    }

    /// <summary>Most decorators that scripts register (static RegisterDecorator calls) missing from the log at once, and
    /// either no Papyrus-registered decorator at all or a Papyrus log of under two minutes: the session ended before the
    /// scripts' init ran (the game closed at the load screen). Thresholds: at least 3 expected, 80% missing.</summary>
    public static string? SessionCause(SnLog log, IReadOnlyList<SnStaticDecorator> registrations, (DateTime? First, DateTime? Last)? papyrus)
    {
        var expected = registrations.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var missing = expected.Count(n => !log.Decorators.ContainsKey(n));
        if (expected.Count < 3 || missing < 0.8 * expected.Count) return null;
        var fromPapyrus = log.Decorators.Values.Count(d => d.Kind == "papyrus");
        var span = papyrus is { First: { } a, Last: { } b } ? b - a : (TimeSpan?)null;
        var shortLog = span is { } sp && sp < TimeSpan.FromMinutes(2);
        if (fromPapyrus > 0 && !shortLog) return null;
        var why = new List<string> { $"{missing} of the {expected.Count} decorators scripts register are missing at once" };
        if (fromPapyrus == 0) why.Add("none was registered from Papyrus (only SkyrimNet's own C++ ones)");
        if (shortLog) why.Add($"Papyrus.0.log covers only {span!.Value.TotalSeconds:0} s ({papyrus!.Value.First:HH:mm:ss}-{papyrus.Value.Last:HH:mm:ss})");
        return string.Join("; ", why) + ": the last session most likely ended before the scripts' init ran (closed at the load screen). " +
               "Not a fault of each mod - play a full session (load a save, wait a minute) and run this again";
    }

    internal static string SafeRead(SnCopy c)
    {
        try { return ExtractContext.Decode(SnContent.ReadBytes(new Vfs.Provider(c.Mod, c.Archive == null, c.FullPath, c.Archive))); }
        catch (Exception e) when (e is IOException or InvalidDataException or FileNotFoundException) { return ""; }
    }
}
