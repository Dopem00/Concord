using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Concord.Core.Recipes;

/// <summary>One recipe made into a line, or refused. Tool spid | kid | skypatcher; File the Data-relative file it goes
/// into; Words the line in plain words; Needs the grammar features it uses with the tool version each needs (checked
/// against the installed DLL); Notes what the user should know about it (not a refusal).</summary>
public sealed class RecipeLine
{
    public string Id { get; set; } = "";
    public string Tool { get; set; } = "";
    public string? Line { get; set; }
    public string? File { get; set; }
    public string Words { get; set; } = "";
    public string? Refused { get; set; }
    public List<string> Notes { get; set; } = [];
    public Dictionary<string, string> Needs { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>What a recipe is checked against beyond the grammar: the profile's active plugins (a form in a plugin that is
/// not active resolves to nothing, silently), whether powerofthree's Tweaks is installed (SkyPatcher EditorIDs of most
/// record types need it), and the winning SkyPatcher.ini (its [Patcher] toggles and iUpdateRefs).</summary>
public sealed record RecipeContext(ISet<string> ActivePlugins, bool Tweaks, IReadOnlyDictionary<string, string>? SkyPatcherIni);

/// <summary>The recipe grammars (DESIGN §51 writing half, item 2): a structured spec -> one SPID / KID / SkyPatcher line,
/// built and checked against the bundled grammars of the houseCARL authoring skills (SPID 7.3.0, KID 4.1.0, SkyPatcher
/// 8.0.1). Nothing is guessed: a spec the grammar cannot express, a token the grammar does not have, or a line that would
/// silently do something else than the spec says is refused with the reason.</summary>
public static class RecipeGrammar
{
    public static readonly string[] Tools = ["spid", "kid", "skypatcher"];

    /// <summary>Data-relative file of a mod's recipes for a tool (and, for SkyPatcher, a record type's folder).</summary>
    public static string FileFor(string tool, string mod, SkyType? type = null) => tool switch
    {
        "spid" => $"Concord_{mod}_DISTR.ini",
        "kid" => $"Concord_{mod}_KID.ini",
        _ => $"SKSE/Plugins/SkyPatcher/{type!.Folder}/Concord/Concord_{mod}.ini",
    };

    /// <summary>A mod name as it goes into a file name: letters, digits and '_' (anything else '_'), so no '.' (a
    /// SkyPatcher file with '.esp' in its name is plugin-gated) and no space. A name with letters outside a-z loses them,
    /// so it gets a short hash of the whole name: two such mods never share a file.</summary>
    public static string SafeMod(string mod)
    {
        var s = Regex.Replace(mod.Trim(), "[^A-Za-z0-9_]", "_").Trim('_');
        if (s.Length == 0) s = "Mod";
        return mod.All(char.IsAscii) ? s
            : $"{s}_{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(mod.Trim().Normalize().ToLowerInvariant())))[..8]}";
    }

    public static readonly Regex IdRx = new("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$");
    private static readonly Regex EditorIdRx = new("^[A-Za-z_][A-Za-z0-9_]*$");
    private static readonly Regex PluginRx = new(@"^[^|~,+:;=*\\/]+\.(esp|esm|esl)$", RegexOptions.IgnoreCase);

    // ---- forms ----

    /// <summary>A form as a recipe may write it, parsed: Plugin.esp|0x800, Plugin.esp|00000800, 0x800~Plugin.esp,
    /// "00000800 - Plugin.esp" (xEdit's paste form) -> (plugin, local id: the load index stripped); an EditorID -> (null,
    /// null, editorId). A bare 0x1234 (a runtime id that depends on the load order) or a number alone is refused.</summary>
    public static (string? Plugin, uint? Local, string? EditorId, string? Error) ParseForm(string token)
    {
        var t = token.Trim();
        string? plugin = null, hex = null;
        var m = Regex.Match(t, @"^(?<p>[^|~]+\.(?:esp|esm|esl))\s*\|\s*(?:0x)?(?<h>[0-9A-Fa-f]{1,8})$", RegexOptions.IgnoreCase);
        if (m.Success) (plugin, hex) = (m.Groups["p"].Value.Trim(), m.Groups["h"].Value);
        else if (Regex.Match(t, @"^(?:0x)?(?<h>[0-9A-Fa-f]{1,8})\s*(?:~|\s-\s)\s*(?<p>[^|~]+\.(?:esp|esm|esl))$", RegexOptions.IgnoreCase) is { Success: true } m2)
            (plugin, hex) = (m2.Groups["p"].Value.Trim(), m2.Groups["h"].Value);
        if (plugin != null)
        {
            var v = uint.Parse(hex!, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            // the load index is not part of the id: written into the number it moves the form to another plugin's record
            var local = hex!.Length == 8 && (v >> 24) == 0xFE ? v & 0xFFF : v & 0xFFFFFF;
            return (plugin, local, null, null);
        }
        if (Regex.IsMatch(t, "^0x[0-9A-Fa-f]+$", RegexOptions.IgnoreCase))
            return (null, null, null, $"'{t}' is a runtime FormID: it depends on the load order. Write it with its plugin (Plugin.esp|{t[2..]})");
        if (Regex.IsMatch(t, "^[0-9A-Fa-f]{6,8}$") && Regex.IsMatch(t, "[0-9]"))
            return (null, null, null, $"'{t}' looks like a FormID without its plugin: write Plugin.esp|{t}");
        if (EditorIdRx.IsMatch(t)) return (null, null, t, null);
        return (null, null, null, $"'{t}' is neither a FormID with its plugin (Plugin.esp|0x800) nor an EditorID (letters, digits, _)");
    }

    /// <summary>A form for SPID / KID: 0x800~Plugin.esp, or the EditorID; null with the error.</summary>
    private static string? Tilde(string token, RecipeContext ctx, RecipeLine r, out string? error)
    {
        var (plugin, local, edid, err) = ParseForm(token);
        error = err;
        if (err != null) return null;
        if (edid != null) return edid;
        if (!ctx.ActivePlugins.Contains(plugin!))
        {
            error = $"{plugin} is not an active plugin in this profile: the form resolves to nothing and the line is dropped";
            return null;
        }
        return $"0x{local:X}~{plugin}";
    }

    /// <summary>A form for SkyPatcher: Plugin.esp|800, or the EditorID (tweaksFree: one the game keeps).</summary>
    private static string? Pipe(string token, RecipeContext ctx, bool editorIdOk, bool tweaksFree, out string? error)
    {
        error = null;
        if (token.Trim().Equals("null", StringComparison.OrdinalIgnoreCase)) return "null";
        var (plugin, local, edid, err) = ParseForm(token);
        if (err != null) { error = err; return null; }
        if (edid != null)
        {
            if (!editorIdOk) { error = $"'{edid}': this key takes Plugin.esp|FormID only, not an EditorID"; return null; }
            if (!tweaksFree && !ctx.Tweaks)
            {
                error = $"'{edid}' is an EditorID of a record type the game forgets without powerofthree's Tweaks (po3_Tweaks.dll, not installed): " +
                        "SkyPatcher would skip it silently. Write Plugin.esp|FormID, or install Tweaks";
                return null;
            }
            return edid;
        }
        if (!ctx.ActivePlugins.Contains(plugin!))
        {
            error = $"{plugin} is not an active plugin in this profile: SkyPatcher skips the form silently";
            return null;
        }
        return $"{plugin}|{local:X}";
    }

    // ---- reading the spec ----

    private static List<string> Strings(JsonNode? n)
    {
        if (n == null) return [];
        if (n is JsonArray a) return a.Select(x => x is JsonValue v ? Scalar(v) : x?.ToJsonString() ?? "").ToList();
        if (n is JsonValue s) return [Scalar(s)];
        return [n.ToJsonString()];
    }

    private static string Scalar(JsonValue v) => v.GetValueKind() switch
    {
        JsonValueKind.String => v.GetValue<string>(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => v.GetValue<double>().ToString(CultureInfo.InvariantCulture),
        _ => v.ToJsonString(),
    };

    private static string? Text(JsonNode? n) => n is JsonValue v ? Scalar(v) : null;

    /// <summary>Which tool a recipe is for: its "tool", else SkyPatcher when it names a record and a change, KID when
    /// its "to" names items, SPID otherwise.</summary>
    public static string ToolOf(JsonObject spec)
    {
        if (Text(spec["tool"]) is { Length: > 0 } t) return t.Trim().ToLowerInvariant();
        if (spec["record"] != null || spec["change"] != null) return "skypatcher";
        if (spec["to"] is JsonObject to && to["items"] != null) return "kid";
        return "spid";
    }

    /// <summary>One recipe -> its line (or the refusal). mod: the file name part (SafeMod).</summary>
    public static RecipeLine Compose(JsonObject spec, string mod, RecipeContext ctx)
    {
        var r = new RecipeLine { Id = Text(spec["id"]) ?? "", Tool = ToolOf(spec) };
        try
        {
            if (!IdRx.IsMatch(r.Id)) throw new RecipeRefused("every recipe needs an id: letters, digits, '_', '.', '-' (up to 64)");
            switch (r.Tool)
            {
                case "spid": Spid(spec, mod, ctx, r); break;
                case "kid": Kid(spec, mod, ctx, r); break;
                case "skypatcher": SkyPatcher(spec, mod, ctx, r); break;
                default: throw new RecipeRefused($"tool '{r.Tool}': one of spid, kid, skypatcher");
            }
        }
        catch (RecipeRefused e)
        {
            r.Refused = e.Message;
            r.Line = null;
        }
        return r;
    }

    private sealed class RecipeRefused(string message) : Exception(message);

    private static void Only(JsonObject o, string where, params string[] keys)
    {
        var bad = o.Select(kv => kv.Key).Where(k => !keys.Contains(k)).ToList();
        if (bad.Count > 0)
            throw new RecipeRefused($"{where}: '{string.Join("', '", bad)}' is not a field the grammar has here (fields: {string.Join(", ", keys)})");
    }

    private static string Chance(JsonNode? n, bool deterministicOk, bool deterministic)
    {
        if (n == null)
        {
            if (deterministic) throw new RecipeRefused("deterministic needs a chance below 100");
            return "";
        }
        var s = Text(n) ?? "";
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var c) || c < 0 || c > 100)
            throw new RecipeRefused($"chance '{s}': a number from 0 to 100");
        if (deterministic && !deterministicOk) throw new RecipeRefused("KID has no deterministic chance: its chance is fixed per item already");
        return c.ToString(CultureInfo.InvariantCulture) + (deterministic ? "!" : "");
    }

    /// <summary>Text a filter term may hold: no separator of the line, not NONE, no space at either end.</summary>
    private static void TermText(string text, string what, bool kid)
    {
        if (text.Length == 0) throw new RecipeRefused($"{what}: an empty term (SPID / KID drop the whole line for it)");
        if (text != text.Trim()) throw new RecipeRefused($"{what} '{text}': a space at the start or end of a term");
        if (text.Equals("NONE", StringComparison.OrdinalIgnoreCase)) throw new RecipeRefused($"{what}: NONE is not a term (as a list item it is looked up as a name)");
        if (text.IndexOfAny(['|', ',', '+', ';', '=']) >= 0) throw new RecipeRefused($"{what} '{text}' holds a separator (| , + ; =)");
        if (!kid && text.Contains('-')) throw new RecipeRefused($"{what} '{text}': a '-' inside a term reads as a second modifier (SPID allows one per term)");
        if (text.Contains('*')) throw new RecipeRefused($"{what} '{text}': '*' only at the start of a term");
    }

    // ================================================================ SPID 7.3.0

    private static readonly string[] SpidTypes = ["Keyword", "Faction", "Perk", "Spell", "LevSpell", "Shout", "Package", "Item", "Skin", "SleepOutfit", "Outfit", "Form"];

    /// <summary>The "to" keys that are string filters (position 1) and form filters (position 2), as words.</summary>
    private static readonly Dictionary<string, string> SpidStringSugar = new()
    {
        ["keyword"] = "keyword", ["keywords"] = "keyword", ["name"] = "name", ["names"] = "name", ["editorId"] = "EditorID", ["template"] = "template EditorID",
    };

    private static readonly Dictionary<string, string> SpidFormSugar = new()
    {
        ["faction"] = "faction", ["factions"] = "faction", ["race"] = "race", ["races"] = "race", ["class"] = "class", ["combatStyle"] = "combat style",
        ["outfit"] = "default outfit", ["perk"] = "perk", ["npc"] = "NPC", ["npcs"] = "NPC", ["voice"] = "voice type", ["spell"] = "known spell",
        ["skin"] = "skin", ["location"] = "editor location", ["formList"] = "form list", ["actor"] = "placed actor", ["plugin"] = "plugin",
    };

    private static readonly string[] Skills = ["onehanded", "twohanded", "archery", "block", "smithing", "heavyarmor", "lightarmor", "pickpocket",
        "lockpicking", "sneak", "alchemy", "speech", "alteration", "conjuration", "destruction", "illusion", "restoration", "enchanting"];

    private static readonly Dictionary<string, char> TraitWords = new()
    {
        ["unique"] = 'U', ["summonable"] = 'S', ["child"] = 'C', ["leveled"] = 'L', ["teammate"] = 'T', ["dead"] = 'D',
    };

    private static void Spid(JsonObject spec, string mod, RecipeContext ctx, RecipeLine r)
    {
        Only(spec, "spid recipe", "id", "tool", "note", "what", "form", "to", "count", "index", "listType", "chance", "deterministic", "final", "when", "group", "forms");
        r.File = FileFor("spid", mod);
        var what = Text(spec["what"]) ?? throw new RecipeRefused("'what' is missing: what SPID hands out (keyword, spell, perk, item, ...)");
        if (what.Equals("exclusiveGroup", StringComparison.OrdinalIgnoreCase) || what.Equals("exclusive group", StringComparison.OrdinalIgnoreCase))
        {
            SpidGroup(spec, ctx, r);
            return;
        }
        var type = SpidTypes.FirstOrDefault(t => t.Equals(what.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                   ?? (what.Equals("leveled spell", StringComparison.OrdinalIgnoreCase) ? "LevSpell" : null)
                   ?? throw new RecipeRefused($"what '{what}': SPID hands out {string.Join(", ", SpidTypes)} (spelt as SPID spells them)");
        var key = type;
        if (spec["group"] != null || spec["forms"] != null) throw new RecipeRefused("'group' and 'forms' belong to an ExclusiveGroup recipe (what: exclusiveGroup)");
        var final = spec["final"]?.GetValueKind() == JsonValueKind.True;
        var when = Text(spec["when"]);
        if (final)
        {
            if (type != "Outfit") throw new RecipeRefused($"final is for Outfit only: on {type} SPID drops 'Final'");
            key = "FinalOutfit";
        }
        if (when != null)
        {
            if (!when.Equals("death", StringComparison.OrdinalIgnoreCase)) throw new RecipeRefused($"when '{when}': only 'death' (a Death line, handed out when the NPC dies)");
            if (final) throw new RecipeRefused("a Death line with Final is not in the SPID grammar");
            key = "Death" + type;
        }
        var formTok = Text(spec["form"]) ?? throw new RecipeRefused("'form' is missing: the form to hand out (Plugin.esp|0x800 or an EditorID)");
        var form = Tilde(formTok, ctx, r, out var ferr) ?? throw new RecipeRefused("form: " + ferr);
        if (ParseForm(formTok).EditorId != null)
            r.Notes.Add(type is "Keyword" or "Form"
                ? $"'{form}' by EditorID: if no record holds that name, SPID creates a keyword of that name and hands it out"
                : $"'{form}' by EditorID: if the winning record renamed it, SPID drops the line; read the winner's EditorID first");

        var words = new List<string>();
        string strings = "", forms = "", level = "", traits = "";
        if (spec["to"] is JsonObject to)
            (strings, forms, level, traits) = SpidTo(to, ctx, r, words);
        else if (spec["to"] != null) throw new RecipeRefused("'to' is an object of filters (keyword, faction, race, level, sex, ...)");

        // position 5: count (Item / Form), index (Package with a PACK), list type (Package with a FLST)
        var count = "";
        if (spec["count"] is { } cn)
        {
            if (type is not ("Item" or "Form")) throw new RecipeRefused($"count is read on Item lines only (on {type} SPID reads position 5 as something else or not at all)");
            var c = Text(cn) ?? "";
            var m = Regex.Match(c, @"^(\d+)(?:-(\d+))?$");
            if (!m.Success || int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) < 1 ||
                (m.Groups[2].Success && int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) < int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)))
                throw new RecipeRefused($"count '{c}': a whole number from 1, or a range min-max");
            count = c;
            words.Add($"{c} of it");
        }
        if (spec["index"] is { } ix)
        {
            if (type != "Package") throw new RecipeRefused("index is the package index: Package lines only");
            if (!int.TryParse(Text(ix), NumberStyles.None, CultureInfo.InvariantCulture, out var i)) throw new RecipeRefused("index: a whole number from 0");
            if (count.Length > 0) throw new RecipeRefused("count and index share one section");
            count = i.ToString(CultureInfo.InvariantCulture);
            words.Add($"as package {i}");
        }
        if (spec["listType"] is { } lt)
        {
            if (type != "Package") throw new RecipeRefused("listType is for a Package FormList only");
            if (spec["index"] != null) throw new RecipeRefused("index and listType share one section");
            if (!int.TryParse(Text(lt), NumberStyles.None, CultureInfo.InvariantCulture, out var t) || t > 4)
                throw new RecipeRefused("listType: 0 default, 1 spectator, 2 observe corpse, 3 guard warn, 4 enter combat");
            count = t.ToString(CultureInfo.InvariantCulture);
            r.Notes.Add("a Package FormList must hold Packages only, or the game will most likely crash");
            words.Add($"package list type {t}");
        }
        var chance = Chance(spec["chance"], true, spec["deterministic"]?.GetValueKind() == JsonValueKind.True);
        if (chance.Length > 0) words.Add(chance.EndsWith('!') ? $"{chance.TrimEnd('!')}% (the same NPCs every session)" : $"{chance}%");
        var sections = new List<string> { form, strings, forms, level, traits, count, chance };
        while (sections.Count > 1 && sections[^1].Length == 0) sections.RemoveAt(sections.Count - 1);
        r.Line = $"{key} = {string.Join('|', sections)}";
        r.Words = $"SPID: {type}{(key.StartsWith("Death") ? " on death" : "")}{(final ? " (final outfit)" : "")} {form} to " +
                  (words.Count > 0 ? string.Join(", ", words) : "every NPC (no filter)");
    }

    private static (string Strings, string Forms, string Level, string Traits) SpidTo(JsonObject to, RecipeContext ctx, RecipeLine r, List<string> words)
    {
        var strings = new List<string>();
        var forms = new List<string>();
        void AddString(string term, bool exclude, string label)
        {
            var raw = term.Trim();
            if (raw.StartsWith('-') || raw.StartsWith('*') || raw.Contains('+')) throw new RecipeRefused($"{label} '{raw}': write modifiers in 'strings', or use 'not' / 'nameContains'");
            TermText(raw, label, false);
            strings.Add((exclude ? "-" : "") + raw);
            words.Add($"{(exclude ? "not " : "")}{label} {raw}");
        }
        void AddForm(string term, bool exclude, string label)
        {
            var raw = term.Trim();
            if (raw.StartsWith('-') || raw.Contains('+')) throw new RecipeRefused($"{label} '{raw}': write modifiers in 'forms', or use 'not'");
            var tok = SpidFormToken(raw, ctx, r, label);
            if (label == "placed actor") r.Needs["the Actor [ACHR] form filter"] = "7.3.0";
            forms.Add((exclude ? "-" : "") + tok);
            words.Add($"{(exclude ? "not " : "")}{label} {raw}");
        }
        void Section(JsonObject o, bool exclude)
        {
            foreach (var (k, v) in o)
            {
                if (SpidStringSugar.TryGetValue(k, out var sl)) { foreach (var s in Strings(v)) AddString(s, exclude, sl); continue; }
                if (SpidFormSugar.TryGetValue(k, out var fl)) { foreach (var s in Strings(v)) AddForm(s, exclude, fl); continue; }
                if (k == "nameContains")
                {
                    foreach (var s in Strings(v))
                    {
                        if (exclude) throw new RecipeRefused("not.nameContains: SPID allows one modifier per term ('-*X' is invalid)");
                        TermText(s.Trim(), "nameContains", false);
                        strings.Add("*" + s.Trim());
                        words.Add($"name, EditorID or keyword containing '{s.Trim()}'");
                    }
                    continue;
                }
                if (exclude) throw new RecipeRefused($"not.{k}: 'not' takes the keyword / name / form filters (keyword, name, faction, race, ...)");
                switch (k)
                {
                    case "strings":
                        foreach (var s in Strings(v)) strings.Add(SpidRawTerm(s, ctx, r, true));
                        words.Add($"string filter {string.Join(",", Strings(v))}");
                        break;
                    case "forms":
                        foreach (var s in Strings(v)) forms.Add(SpidRawTerm(s, ctx, r, false));
                        words.Add($"form filter {string.Join(",", Strings(v))}");
                        break;
                    case "not":
                        if (v is not JsonObject no) throw new RecipeRefused("'not' is an object of the filters to exclude");
                        Section(no, true);
                        break;
                    case "level": case "skills": case "traits": case "sex": case "unique": case "summonable": case "child": case "leveled": case "teammate": case "dead":
                        break;
                    default:
                        throw new RecipeRefused($"to.{k}: not a SPID filter. String filters: {string.Join(", ", SpidStringSugar.Keys)}, nameContains, strings; " +
                                                $"form filters: {string.Join(", ", SpidFormSugar.Keys)}, forms; level, skills; traits, sex, {string.Join(", ", TraitWords.Keys)}; not");
                }
            }
        }
        Section(to, false);

        // position 3: one level expression, any skill expressions
        var levels = new List<string>();
        if (to["level"] is { } lv)
        {
            var (expr, w) = SpidRange(Text(lv) ?? "", "level");
            levels.Add(expr);
            words.Add("level " + w);
        }
        if (to["skills"] is { } sk)
        {
            var items = new List<(string Skill, string Range, bool Weight)>();
            if (sk is JsonObject so) items.AddRange(so.Select(kv => (kv.Key, Text(kv.Value) ?? "", false)));
            else if (sk is JsonArray sa)
                foreach (var e in sa)
                {
                    if (e is not JsonObject eo) throw new RecipeRefused("skills: [{\"skill\": \"Destruction\", \"level\": \">=50\", \"weight\": false}]");
                    items.Add((Text(eo["skill"]) ?? "", Text(eo["level"]) ?? "", eo["weight"]?.GetValueKind() == JsonValueKind.True));
                }
            else throw new RecipeRefused("skills: {\"Destruction\": \">=50\"} or a list of {skill, level, weight}");
            foreach (var (skill, range, weight) in items)
            {
                var idx = int.TryParse(skill, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n
                    : Array.IndexOf(Skills, skill.Replace("-", "").Replace(" ", "").ToLowerInvariant() switch { "marksman" => "archery", "speechcraft" => "speech", var x => x });
                if (idx is < 0 or > 17) throw new RecipeRefused($"skill '{skill}': a skill name or index 0-17 (SPID's table)");
                var (expr, w) = SpidRange(range, $"skill {skill}");
                levels.Add($"{(weight ? "w" : "")}{idx}({expr})");
                words.Add($"{(weight ? "skill weight" : "skill")} {Skills[idx]} {w}");
            }
        }

        // position 4: one trait expression
        var traits = new List<string>();
        void Trait(string t)
        {
            var neg = t.StartsWith('-');
            var letter = neg ? t[1..] : t;
            if (letter.Length != 1 || "FMUSCLTD".IndexOf(letter[0]) < 0) throw new RecipeRefused($"trait '{t}': one of F M U S C L T D, '-' to exclude");
            traits.Add(t);
        }
        if (to["traits"] is { } tr)
            foreach (var s in Strings(tr).SelectMany(x => x.Split('/'))) Trait(s.Trim());
        if (Text(to["sex"]) is { } sex)
            Trait(sex.ToLowerInvariant() switch { "female" or "f" => "F", "male" or "m" => "M", _ => throw new RecipeRefused($"sex '{sex}': female or male") });
        foreach (var (word, letter) in TraitWords)
            if (to[word] is { } b)
            {
                if (b.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) throw new RecipeRefused($"{word}: true or false");
                Trait((b.GetValueKind() == JsonValueKind.True ? "" : "-") + letter);
            }
        // sex is binary in SPID (-F is M): two of them, or a trait and its own exclusion, can never both hold
        var sexes = traits.Where(t => t.TrimStart('-') is "F" or "M").Select(t => t is "-F" ? "M" : t is "-M" ? "F" : t).Distinct().ToList();
        if (sexes.Count > 1) throw new RecipeRefused("traits name both sexes: no NPC passes");
        if (traits.GroupBy(t => t.TrimStart('-')).Any(g => g.Count() > 1)) throw new RecipeRefused($"traits '{string.Join("/", traits)}' name one trait twice");
        if (traits.Count > 0) words.Add("traits " + string.Join("/", traits));
        return (string.Join(',', strings), string.Join(',', forms), string.Join(',', levels), string.Join('/', traits));
    }

    /// <summary>A range in words -> SPID's min / min/max: "&gt;=10" 10, "10-20" 10/20, "=10" 10/10, "&lt;=10" 0/10, "10" 10.</summary>
    private static (string Expr, string Words) SpidRange(string s, string what)
    {
        s = s.Trim().Replace(" ", "");
        Match m;
        if ((m = Regex.Match(s, @"^(?:>=)?(\d+)/?$")).Success) return (m.Groups[1].Value, $"{m.Groups[1].Value}+");
        if ((m = Regex.Match(s, @"^>(\d+)$")).Success) { var n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1; return ($"{n}", $"{n}+"); }
        if ((m = Regex.Match(s, @"^=(\d+)$")).Success) return ($"{m.Groups[1].Value}/{m.Groups[1].Value}", $"exactly {m.Groups[1].Value}");
        if ((m = Regex.Match(s, @"^<=(\d+)$")).Success) return ($"0/{m.Groups[1].Value}", $"up to {m.Groups[1].Value}");
        if ((m = Regex.Match(s, @"^(\d+)[-/](\d+)$")).Success)
        {
            var (a, b) = (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            if (a > b) throw new RecipeRefused($"{what} '{s}': min above max");
            return ($"{a}/{b}", $"{a}-{b}");
        }
        throw new RecipeRefused($"{what} '{s}': >=N, N-M, =N, <=N or N (SPID has min, min/max and exact ranges)");
    }

    /// <summary>A form-filter item: a FormID with its plugin, a plugin name (every NPC it defines), or an EditorID.</summary>
    private static string SpidFormToken(string raw, RecipeContext ctx, RecipeLine r, string label)
    {
        if (PluginRx.IsMatch(raw) && !raw.Contains('|'))
        {
            if (!ctx.ActivePlugins.Contains(raw)) throw new RecipeRefused($"{label} {raw} is not an active plugin in this profile: the filter matches nothing");
            return raw;
        }
        if (label == "plugin") throw new RecipeRefused($"plugin '{raw}': a plugin file name (.esp, .esm, .esl)");
        return Tilde(raw, ctx, r, out var err) ?? throw new RecipeRefused($"{label}: {err}");
    }

    /// <summary>A raw SPID filter term: at most one modifier - a leading '-', a leading '*' (strings only), or parts
    /// joined by '+'.</summary>
    private static string SpidRawTerm(string term, RecipeContext ctx, RecipeLine r, bool isString)
    {
        var t = term.Trim();
        var label = isString ? "string filter" : "form filter";
        if (t.StartsWith('-') || (isString && t.StartsWith('*')))
        {
            var body = t[1..];
            if (body.StartsWith('-') || body.StartsWith('*') || body.Contains('+')) throw new RecipeRefused($"{label} '{t}': one modifier per term");
            if (isString) { TermText(body, label, false); return t; }
            return "-" + SpidFormToken(body, ctx, r, label);
        }
        if (!isString && t.StartsWith('*')) throw new RecipeRefused($"form filter '{t}': '*' is for string filters only");
        if (t.Contains('+'))
        {
            var parts = t.Split('+');
            if (parts.Any(p => p.Trim().StartsWith('-') || p.Trim().StartsWith('*'))) throw new RecipeRefused($"{label} '{t}': one modifier per term ('+' with '-' or '*' is invalid)");
            return string.Join('+', parts.Select(p => isString ? Checked(p.Trim(), label) : SpidFormToken(p.Trim(), ctx, r, label)));
        }
        return isString ? Checked(t, label) : SpidFormToken(t, ctx, r, label);
    }

    private static string Checked(string text, string label)
    {
        TermText(text, label, false);
        return text;
    }

    private static void SpidGroup(JsonObject spec, RecipeContext ctx, RecipeLine r)
    {
        var name = Text(spec["group"]) ?? throw new RecipeRefused("an ExclusiveGroup needs 'group' (its name) and 'forms'");
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_ ]+$") || name != name.Trim()) throw new RecipeRefused($"group '{name}': letters, digits, '_' and inner spaces");
        var forms = Strings(spec["forms"]);
        if (forms.Count < 2) throw new RecipeRefused("an ExclusiveGroup needs at least two forms");
        var toks = forms.Select(f => Tilde(f.Trim(), ctx, r, out var e) ?? throw new RecipeRefused("forms: " + e)).ToList();
        r.Line = $"ExclusiveGroup = {name}|{string.Join(',', toks)}";
        r.Words = $"SPID: exclusive group {name}: an NPC gets at most one of {string.Join(", ", toks)}";
    }

    // ================================================================ KID 4.1.0

    public static readonly string[] KidTypes = ["Armor", "Weapon", "Ammo", "Magic Effect", "Potion", "Scroll", "Location", "Ingredient", "Book",
        "Misc Item", "Key", "Soul Gem", "Spell", "Activator", "Flora", "Furniture", "Race", "Talking Activator", "Enchantment"];

    private static readonly string[] KidSigs = ["ARMO", "WEAP", "AMMO", "MGEF", "ALCH", "SCRL", "LCTN", "INGR", "BOOK", "MISC", "KEYM", "SLGM", "SPEL",
        "ACTI", "FLOR", "FURN", "RACE", "TACT", "ENCH"];

    private static readonly string[] KidAnims = ["HandToHandMelee", "OneHandSword", "OneHandDagger", "OneHandAxe", "OneHandMace", "TwoHandSword",
        "TwoHandAxe", "Bow", "Staff", "Crossbow"];

    private static void Kid(JsonObject spec, string mod, RecipeContext ctx, RecipeLine r)
    {
        Only(spec, "kid recipe", "id", "tool", "note", "what", "form", "to", "chance", "deterministic", "group", "forms");
        r.File = FileFor("kid", mod);
        var what = Text(spec["what"]) ?? "keyword";
        if (what.Equals("exclusiveGroup", StringComparison.OrdinalIgnoreCase) || what.Equals("exclusive group", StringComparison.OrdinalIgnoreCase))
        {
            var name = Text(spec["group"]) ?? throw new RecipeRefused("an ExclusiveGroup needs 'group' (its name) and 'forms' (keywords)");
            if (!Regex.IsMatch(name, "^[A-Za-z0-9_]+$")) throw new RecipeRefused($"group '{name}': letters, digits, '_'");
            var members = Strings(spec["forms"]).Select(f => f.Trim()).ToList();
            if (members.Count == 0) throw new RecipeRefused("an ExclusiveGroup needs at least one keyword");
            var toks = members.Select(m =>
            {
                var neg = m.StartsWith('-');
                var body = neg ? m[1..] : m;
                if (body.StartsWith('*') || body.Contains('+')) throw new RecipeRefused($"group member '{m}': only '-' (take it out); no '+' or '*'");
                return (neg ? "-" : "") + (Tilde(body, ctx, r, out var e) ?? throw new RecipeRefused("forms: " + e));
            }).ToList();
            r.Line = $"ExclusiveGroup = {name}|{string.Join(',', toks)}";
            r.Words = $"KID: exclusive group {name}: an item holding one of these keywords gets no other ({string.Join(", ", toks)})";
            return;
        }
        if (!what.Equals("keyword", StringComparison.OrdinalIgnoreCase)) throw new RecipeRefused($"what '{what}': KID adds keywords to items (what: keyword)");
        if (spec["group"] != null || spec["forms"] != null) throw new RecipeRefused("'group' and 'forms' belong to an ExclusiveGroup recipe (what: exclusiveGroup)");
        var formTok = Text(spec["form"]) ?? throw new RecipeRefused("'form' is missing: the keyword (Plugin.esp|0x800 or its EditorID)");
        var kw = Tilde(formTok, ctx, r, out var kerr) ?? throw new RecipeRefused("form: " + kerr);
        if (ParseForm(formTok).EditorId != null) r.Notes.Add($"'{kw}': a name no keyword holds is created as a new keyword (a typo is not an error in KID)");
        if (spec["to"] is not JsonObject to) throw new RecipeRefused("'to' is missing: {\"items\": \"Weapon\", \"filters\": [...], \"traits\": [...]}");
        Only(to, "kid to", "items", "filters", "traits", "nameContains", "plugin", "not");
        var itemsText = Text(to["items"]) ?? throw new RecipeRefused("to.items: one of the 19 KID types");
        var typeIdx = Array.FindIndex(KidTypes, t => t.Replace(" ", "").Equals(itemsText.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        if (typeIdx < 0) typeIdx = Array.FindIndex(KidSigs, s => s.Equals(itemsText.Trim(), StringComparison.OrdinalIgnoreCase));
        if (typeIdx < 0) throw new RecipeRefused($"to.items '{itemsText}': one of {string.Join(", ", KidTypes)} (KID drops a line with any other type, silently)");
        var type = KidTypes[typeIdx];

        var words = new List<string>();
        var entries = new List<string>();
        foreach (var f in Strings(to["filters"])) entries.Add(KidEntry(f, type, ctx, r));
        foreach (var s in Strings(to["nameContains"]))
        {
            TermText(s.Trim(), "nameContains", true);
            entries.Add("*" + s.Trim());
            words.Add($"EditorID, name or keyword containing '{s.Trim()}'");
        }
        foreach (var p in Strings(to["plugin"]))
        {
            var t = p.Trim();
            if (!Regex.IsMatch(t, @"\.(esp|esm|esl)$")) throw new RecipeRefused($"plugin '{t}': a plugin file name ending .esp, .esm or .esl in lower case (KID reads the ending case-sensitively)");
            if (!ctx.ActivePlugins.Contains(t)) throw new RecipeRefused($"plugin {t} is not an active plugin in this profile");
            entries.Add(t);
            words.Add($"defined in {t}");
        }
        if (to["not"] is JsonArray na)
            foreach (var n in na.Select(x => Text(x) ?? ""))
            {
                var e = KidEntry(n, type, ctx, r);
                if (e.StartsWith('-') || e.Contains('+')) throw new RecipeRefused($"not '{n}': a plain term ('-' is added)");
                entries.Add("-" + e);
            }
        else if (to["not"] != null) throw new RecipeRefused("to.not: a list of terms to exclude");
        if (Strings(to["filters"]) is { Count: > 0 } fl) words.Add("filters " + string.Join(",", fl));
        if (to["not"] is JsonArray { Count: > 0 } nl) words.Add("not " + string.Join(",", nl.Select(x => Text(x))));

        var traits = Strings(to["traits"]).SelectMany(t => t.Split(',')).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        if (traits.Count > 0)
        {
            if (type is "Location" or "Misc Item" or "Key" or "Activator" or "Flora" or "Race" or "Talking Activator")
                throw new RecipeRefused($"KID reads no traits on {type} lines: they would be ignored (narrow with filters)");
            foreach (var t in traits) KidTrait(type, t);
            if (traits.Select(t => t.TrimStart('-')).GroupBy(x => x).Any(g => g.Count() > 1)) throw new RecipeRefused($"traits {string.Join(",", traits)}: one trait twice");
            words.Add("traits " + string.Join(",", traits));
        }
        var chance = Chance(spec["chance"], false, spec["deterministic"]?.GetValueKind() == JsonValueKind.True);
        if (chance.Length > 0) words.Add(chance + "%");
        var sections = new List<string> { kw, type, string.Join(',', entries), string.Join(',', traits), chance };
        while (sections.Count > 2 && sections[^1].Length == 0) sections.RemoveAt(sections.Count - 1);
        r.Line = $"Keyword = {string.Join('|', sections)}";
        r.Words = $"KID: keyword {kw} onto {type} records" + (words.Count > 0 ? ": " + string.Join(", ", words) : " (every one: no filter)");
    }

    /// <summary>One KID filter entry: a '+' group (each part with its own '-' and '*'), or a plain entry ('-' then '*').</summary>
    private static string KidEntry(string entry, string type, RecipeContext ctx, RecipeLine r)
    {
        var e = entry.Trim();
        if (e.Contains('+'))
        {
            var parts = e.Split('+').Select(p => KidPart(p.Trim(), type, ctx, r)).ToList();
            return string.Join('+', parts);
        }
        return KidPart(e, type, ctx, r);
    }

    private static string KidPart(string part, string type, RecipeContext ctx, RecipeLine r)
    {
        var neg = part.StartsWith('-');
        var rest = neg ? part[1..] : part;
        var star = rest.StartsWith('*');
        var body = star ? rest[1..] : rest;
        if (body.StartsWith('-') || body.StartsWith('*')) throw new RecipeRefused($"filter '{part}': '-' then '*', each once");
        if (body.Length == 0) throw new RecipeRefused($"filter '{part}': an empty term");
        if (body.Contains('~') || body.Contains('|') || Regex.IsMatch(body, "^0x", RegexOptions.IgnoreCase) || PluginRx.IsMatch(body))
        {
            if (star) throw new RecipeRefused($"filter '{part}': '*' before a FormID or plugin makes it a text test that matches nothing");
            if (PluginRx.IsMatch(body) && !body.Contains('|') && !body.Contains('~'))
            {
                if (!Regex.IsMatch(body, @"\.(esp|esm|esl)$")) throw new RecipeRefused($"filter '{body}': KID reads a plugin name only with a lower-case .esp / .esm / .esl");
                if (!ctx.ActivePlugins.Contains(body)) throw new RecipeRefused($"filter {body} is not an active plugin in this profile");
                return (neg ? "-" : "") + body;
            }
            return (neg ? "-" : "") + (Tilde(body, ctx, r, out var err) ?? throw new RecipeRefused("filter: " + err));
        }
        TermText(body, "filter", true);
        if (body.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
        {
            if (type == "Armor") throw new RecipeRefused($"filter '{part}': KID's model-path filter does not work for armors");
            if (body.Contains('/')) r.Notes.Add($"'{body}': KID turns '/' into '\\' on the term but not on the item's model path; a path stored with '/' will not match");
        }
        return (neg ? "-" : "") + (star ? "*" : "") + body;
    }

    /// <summary>A KID trait checked against its type's trait class (traits.md, value-tables.md).</summary>
    private static void KidTrait(string type, string t)
    {
        bool Bool(params string[] names) => names.Any(n => t == n || t == "-" + n);
        bool Range(string key) => Regex.IsMatch(t, $@"^{key}\(\d+(\.\d+)?(/\d+(\.\d+)?)?\)$");
        bool Value(string key, int lo, int hi) => Regex.Match(t, $@"^{key}\((-?\d+)\)$") is { Success: true } m && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var v && v >= lo && v <= hi;
        bool Number(int lo, int hi) => Regex.IsMatch(t, @"^\d+$") && int.Parse(t, CultureInfo.InvariantCulture) is var v && v >= lo && v <= hi;
        var ok = type switch
        {
            "Armor" => Bool("E", "T") || Range("AR") || Range("W") || Number(30, 61) || t is "HEAVY" or "LIGHT" or "CLOTHING",
            "Weapon" => Bool("E", "T") || Range("W") || Range("D") || KidAnims.Contains(t),
            "Ammo" => Bool("B") || Range("D"),
            "Magic Effect" => Bool("H", "DISPEL") || Value("D", 0, 4) || Value("CT", 0, 3) || Value("R", 39, 45) ||
                              Regex.Match(t, @"^(\d+)\(\d+(/\d+)?\)$") is { Success: true } m && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is >= 18 and <= 22,
            "Potion" => Bool("P", "F"),
            "Ingredient" => Bool("F"),
            "Book" => Bool("S", "AV") || Number(6, 23),
            "Soul Gem" => Bool("BLACK") || Value("SOUL", 1, 5) || Value("GEM", 1, 5) || Number(1, 5),
            "Spell" or "Scroll" or "Enchantment" => Bool("H") || Value("ST", 0, 13) || Value("D", 0, 4) || Value("CT", 0, 3) || Number(18, 22),
            "Furniture" => Value("T", 0, 3) || Value("BT", 1, 7) || Value("US", 6, 23),
            _ => false,
        };
        if (!ok) throw new RecipeRefused($"trait '{t}' is not a {type} trait in the KID grammar (KID would ignore it, or read it as another trait)");
    }

    // ================================================================ SkyPatcher 8.0.1

    private static void SkyPatcher(JsonObject spec, string mod, RecipeContext ctx, RecipeLine r)
    {
        Only(spec, "skypatcher recipe", "id", "tool", "note", "record", "where", "change", "all");
        var recordName = Text(spec["record"]) ?? throw new RecipeRefused("'record' is missing: the record type to patch (weapon, armor, npc, ...)");
        if (recordName.Replace(" ", "").Equals("objectModification", StringComparison.OrdinalIgnoreCase) || recordName.Equals("OMOD", StringComparison.OrdinalIgnoreCase))
            throw new RecipeRefused("Object Modification (OMOD) has no grammar in SkyPatcher 8.0.1 and 'has no effect in Skyrim'");
        var type = SkyPatcherVocab.Find(recordName) ?? throw new RecipeRefused(
            $"record '{recordName}': one of {string.Join(", ", SkyPatcherVocab.Types.Select(t => t.Name))}");
        r.File = FileFor("skypatcher", mod, type);
        var where = spec["where"] as JsonObject ?? (spec["where"] == null ? [] : throw new RecipeRefused("'where' is an object of filter keys"));
        var change = spec["change"] as JsonObject ?? throw new RecipeRefused("'change' is missing: the operations (a line without one does nothing)");
        if (change.Count == 0) throw new RecipeRefused("'change' is empty: a line without an operation does nothing");
        var all = spec["all"]?.GetValueKind() == JsonValueKind.True;

        var segs = new List<string>();
        var roles = new List<string>();
        foreach (var (key, v) in where)
        {
            if (!type.Filters.TryGetValue(key, out var kind)) throw Unknown(type, key, "filter", type.Filters.Keys);
            roles.Add(SkyPatcherVocab.Role(type, key));
            segs.Add($"{key}={SkyValue(type, key, kind, v, ctx, r)}");
        }
        var calc = new[] { "calcForLevel", "calcEachItem", "calcLevelAndEachItem", "calcUseAll", "clearFlags" };
        if (change.Count(kv => calc.Contains(kv.Key)) > 1) throw new RecipeRefused("a leveled list takes one flag operation per line");
        foreach (var (key, v) in change)
        {
            if (!type.Ops.TryGetValue(key, out var kind)) throw Unknown(type, key, "operation", type.Ops.Keys);
            segs.Add($"{key}={SkyValue(type, key, kind, v, ctx, r)}");
        }

        var finds = roles.Any(x => x is "direct" or "finder" or "all");
        if (type.Name is "leveledList" or "reference")
        {
            if (!finds) throw new RecipeRefused($"a {type.Name} line without a filter patches nothing" +
                                                (type.Name == "leveledList" ? " (noFilterLL / noFilterLLNPC take every list)" : ""));
            if (all) throw new RecipeRefused($"'all' does nothing on a {type.Name} line");
        }
        else if (!finds)
        {
            if (!all)
                throw new RecipeRefused($"no filter that finds records: the line patches EVERY {type.Name} record" +
                                        (roles.Count > 0 ? " (narrowers and gates only remove from that)" : "") + ". Add a filter, or say all: true");
            if (type.Name == "cell") r.Needs["a cell line without a filter (all cells)"] = "8.0.1";
            if (type.Name == "npc") r.Notes.Add("a line without filters skips the player (name him with filterByNpcs=Skyrim.esm|7)");
        }
        else if (all) throw new RecipeRefused("'all' with a filter: say one or the other");
        if (roles.Count(x => x == "finder") > 1) r.Notes.Add("two finder filters ADD UP (records of either), they do not narrow each other; narrow with restrictTo / Excluded keys");
        if (type.Name == "reference" && ctx.SkyPatcherIni is { } ini && ini.GetValueOrDefault("iUpdateRefs") != "1")
            throw new RecipeRefused("the Reference patcher needs iUpdateRefs=1 in SkyPatcher.ini's [Features]: it is off there");
        if (type.Name == "light") r.Needs["the Light patcher"] = "7.1.0";
        if (ctx.SkyPatcherIni is { } sp)
        {
            var on = sp.GetValueOrDefault(type.Toggle);
            if (type.Name == "light" ? on == "0" : on != "1")
                throw new RecipeRefused($"SkyPatcher.ini has {type.Toggle}={(on ?? "(missing: off)")}: the {type.Name} patcher does not run");
        }
        else r.Notes.Add("no SkyPatcher.ini wins in the profile: without it almost every patcher stays off");
        r.Line = string.Join(':', segs);
        r.Words = $"SkyPatcher {type.Name}: " + string.Join("; ", segs.Select(s => s.Replace("=", " = ")));
    }

    private static RecipeRefused Unknown(SkyType t, string key, string what, IEnumerable<string> keys)
    {
        if (SkyPatcherVocab.Unverified.TryGetValue(key, out var why)) return new RecipeRefused($"{key}: {why}");
        var near = keys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
        return new RecipeRefused($"'{key}' is not a {t.Name} {what} in SkyPatcher's grammar (an unknown key is ignored silently" +
                                 (what == "filter" ? ", and the line can then patch every record" : "") + ")" +
                                 (near != null ? $"; did you mean '{near}'? (keys are case-sensitive)" : ""));
    }

    private static string SkyValue(SkyType type, string key, string kind, JsonNode? v, RecipeContext ctx, RecipeLine r)
    {
        if (SkyPatcherVocab.Since.TryGetValue(key, out var since)) r.Needs[key] = since;
        var items = Strings(v);
        if (items.Count == 0) throw new RecipeRefused($"{key}: no value");
        foreach (var it in items)
            if (it.Contains(':') && kind != "t") throw new RecipeRefused($"{key}: a value can never hold ':' (it ends the segment)");
        switch (kind)
        {
            case "n":
            {
                if (items.Count != 1 || !double.TryParse(items[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw new RecipeRefused($"{key}: a number");
                if (type.Name == "cell" && (key.EndsWith("Red") || key.EndsWith("Green") || key.EndsWith("Blue")))
                    if (d is < 0 or > 255) throw new RecipeRefused($"{key}: a color channel 0-255");
                return d.ToString(CultureInfo.InvariantCulture);
            }
            case "b":
            {
                if (items.Count != 1) throw new RecipeRefused($"{key}: true or false");
                var b = items[0].ToLowerInvariant();
                if (key is "noFilterLL" or "noFilterLLNPC")
                    return b is "true" or "yes" ? "true" : throw new RecipeRefused($"{key}: only true works (any other value does nothing)");
                if (key is "filterByPCLevelMult" or "filterByAutoCalc" or "filterByEssential" or "filterByProtected")
                    return b is "true" or "false" ? b : throw new RecipeRefused($"{key}: true or false (yes / no do not work here)");
                return b switch
                {
                    "true" or "yes" or "1" or "on" => "true",
                    "false" or "no" or "0" or "off" => "false",
                    _ => throw new RecipeRefused($"{key}: true or false"),
                };
            }
            case "t":
            {
                if (items.Count != 1) throw new RecipeRefused($"{key}: one name");
                var t = items[0].Trim('~');
                if (t.Contains('~') || t.Length == 0) throw new RecipeRefused($"{key}: a name without '~'");
                return $"~{t}~";
            }
            case "s":
            {
                foreach (var s in items)
                    if (s.Trim().Length == 0 || s.IndexOfAny([',', '|', '~']) >= 0) throw new RecipeRefused($"{key} '{s}': text without , | ~");
                if (key.StartsWith("filterByEditorIdContains", StringComparison.Ordinal) && !ctx.Tweaks && !type.OwnEditorIds)
                    throw new RecipeRefused($"{key}: without powerofthree's Tweaks (po3_Tweaks.dll, not installed) the game keeps no {type.Name} EditorIDs, so it finds nothing");
                return string.Join(',', items.Select(s => s.Trim()));
            }
            case "p":
            {
                foreach (var p in items.Select(x => x.Trim()))
                {
                    if (!PluginRx.IsMatch(p)) throw new RecipeRefused($"{key} '{p}': a plugin file name");
                    if (key is not ("hasPlugins" or "hasPluginsOr" or "skipRecordByLightingTemplateFromMod" or "modNamesLastOverriddenExcluded" or "filterByModNamesLastOverriddenExcluded")
                        && !ctx.ActivePlugins.Contains(p))
                        throw new RecipeRefused($"{key}: {p} is not an active plugin in this profile");
                }
                return string.Join(',', items.Select(x => x.Trim()));
            }
            case "i":
            {
                foreach (var s in items)
                    if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i > 31)
                        throw new RecipeRefused($"{key} '{s}': a biped slot INDEX 0-31 (slot number - 30)");
                return string.Join(',', items);
            }
            case "f": case "k": case "o":
            {
                var free = kind == "k" || type.OwnEditorIds && key is "filterByRaces" or "filterByRacesExcluded";
                var forms = items.Select(f => Pipe(f, ctx, kind != "o", free, out var e) ?? throw new RecipeRefused($"{key}: {e}")).ToList();
                return string.Join(',', forms);
            }
            default:
                if (kind.StartsWith("e:", StringComparison.Ordinal))
                {
                    var allowed = SkyPatcherVocab.Enums[kind[2..]];
                    var vals = items.SelectMany(x => x.Split(',')).Select(x => x.Trim().ToLowerInvariant()).ToList();
                    foreach (var x in vals)
                        if (!allowed.Contains(x)) throw new RecipeRefused($"{key} '{x}': one of {string.Join(", ", allowed)}");
                    return string.Join(',', vals);
                }
                return Compound(type, key, string.Join(',', items), ctx, r, kind == "q");
        }
    }

    /// <summary>A compound value (the ~ / = shapes): its pieces with a plugin are checked (plugin active, an ID), a runtime
    /// FormID refused; the shape itself is SkyPatcher's to read.</summary>
    private static string Compound(SkyType type, string key, string value, RecipeContext ctx, RecipeLine r, bool formIdOnly)
    {
        var v = Regex.Replace(value, @"\s*\|\s*", "|");
        if (key == "color" && !Regex.IsMatch(v, @"^\d{1,3},\d{1,3},\d{1,3}$")) throw new RecipeRefused("color: exactly three values r,g,b");
        if (key == "waterHeight")
        {
            if (v.Equals("default", StringComparison.OrdinalIgnoreCase)) { r.Needs["waterHeight=default"] = "8.0.1"; return "default"; }
            if (v.Equals("null", StringComparison.OrdinalIgnoreCase)) return "null";
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) throw new RecipeRefused("waterHeight: a number, null or default");
            return v;
        }
        if (key == "changeStats" && type.Name == "race") r.Needs["changeStats on races"] = "8.0.1";
        if (key == "setRandomVisualStyle" && v.Split('~') is { Length: >= 3 } rv && rv[2].Equals("false", StringComparison.OrdinalIgnoreCase))
            r.Needs["setRandomVisualStyle keeping the voice with false"] = "8.0.0";
        if (key == "removeFromLLs" && (v.Contains("<=") || v.Contains(">="))) r.Needs["removeFromLLs with <= / >="] = "8.0.1";
        foreach (Match m in Regex.Matches(v, @"(?<p>[^,~=|]+\.(?:esp|esm|esl))\|(?<h>[^,~=|]*)", RegexOptions.IgnoreCase))
        {
            var p = m.Groups["p"].Value.Trim();
            if (!Regex.IsMatch(m.Groups["h"].Value, "^(0x)?[0-9A-Fa-f]{1,8}$")) throw new RecipeRefused($"{key}: '{m.Value}' has no FormID after the '|'");
            if (!ctx.ActivePlugins.Contains(p)) throw new RecipeRefused($"{key}: {p} is not an active plugin in this profile (SkyPatcher skips the form silently)");
        }
        if (formIdOnly)
            foreach (var piece in Regex.Replace(v, @"[^,~=|]+\.(?:esp|esm|esl)\|[^,~=|]*", "", RegexOptions.IgnoreCase).Split([',', '~', '=']))
                if (Regex.IsMatch(piece.Trim(), "^[A-Za-z_][A-Za-z0-9_]*$") && piece.Trim().ToLowerInvariant() is not ("null" or "none" or "true" or "false"))
                    throw new RecipeRefused($"{key}: '{piece.Trim()}' - this key takes Plugin.esp|FormID only, not an EditorID");
        if (Regex.IsMatch(v, @"(^|[,~=])0x[0-9A-Fa-f]+($|[,~=])", RegexOptions.IgnoreCase))
            throw new RecipeRefused($"{key}: a runtime FormID (0x...) without its plugin depends on the load order");
        if (Regex.IsMatch(v, @"[^|~,=]\s*~\s*[^|~,=]+\.(esp|esm|esl)", RegexOptions.IgnoreCase) && !v.Contains('|'))
            throw new RecipeRefused($"{key}: SkyPatcher writes a form as Plugin.esp|FormID (the 0x800~Plugin.esp form is SPID / KID's)");
        return v;
    }

    // ---- read-back ----

    /// <summary>A written line read back against its grammar's shape: SPID key and section count, KID's type and
    /// sections, SkyPatcher's keys. Null when it holds; else what is wrong.</summary>
    public static string? CheckLine(string tool, string line, SkyType? type = null)
    {
        switch (tool)
        {
            case "spid":
            {
                var m = Regex.Match(line, @"^(?<k>[A-Za-z]+) = (?<v>.+)$");
                if (!m.Success) return "not a 'Key = value' line";
                var k = m.Groups["k"].Value;
                if (k == "ExclusiveGroup") return m.Groups["v"].Value.Split('|').Length == 2 ? null : "an ExclusiveGroup line has two sections";
                var baseType = k.StartsWith("Death") ? k[5..] : k == "FinalOutfit" ? "Outfit" : k;
                if (!SpidTypes.Contains(baseType)) return $"'{k}' is no SPID key";
                return m.Groups["v"].Value.Split('|').Length is >= 1 and <= 7 ? null : "more than 7 sections";
            }
            case "kid":
            {
                var m = Regex.Match(line, @"^(?<k>Keyword|ExclusiveGroup) = (?<v>.+)$");
                if (!m.Success) return "not a 'Keyword = ...' line";
                var parts = m.Groups["v"].Value.Split('|');
                if (m.Groups["k"].Value == "ExclusiveGroup") return parts.Length == 2 ? null : "an ExclusiveGroup line has two sections";
                if (parts.Length is < 2 or > 5) return "a keyword line has 2-5 sections";
                return KidTypes.Contains(parts[1]) ? null : $"'{parts[1]}' is no KID type";
            }
            default:
            {
                if (type == null) return "no record type";
                foreach (var seg in line.Split(':'))
                {
                    var eq = seg.IndexOf('=');
                    if (eq <= 0) return $"segment '{seg}' is not key=value";
                    var k = seg[..eq];
                    if (!type.Filters.ContainsKey(k) && !type.Ops.ContainsKey(k)) return $"'{k}' is no {type.Name} key";
                }
                return null;
            }
        }
    }
}
