using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Clash;

/// <summary>What the player decided about one record: "mine", "fine" or "later", and the three values it was decided on
/// (ClashRow.Fingerprint).</summary>
public sealed record ClashDecision(string Value, string Fingerprint);

/// <summary>A line that holds the small cards of one kind. MostRecords: the largest of them.</summary>
public sealed record ClashSmallRow(string Kind, IReadOnlyList<ClashCard> Cards, int Records, int MostRecords);

/// <summary>What is open when a side of a mod is first shown, and what waits behind a line that names it. Every card is in
/// exactly one of the three lists.</summary>
/// <param name="Later">The cards of tier 2 and 3, behind one line. Empty for a mod with few cards.</param>
public sealed record ClashFirstView(IReadOnlyList<ClashCard> Cards, IReadOnlyList<ClashSmallRow> Small, IReadOnlyList<ClashCard> Later)
{
    /// <summary>How many cards and lines the player sees.</summary>
    public int Places => Cards.Count + Small.Count + (Later.Count > 0 ? 1 : 0);
}

/// <summary>Turns the judged records of a mod into cards: one for each other plugin, kind of record and verdict, with a reason
/// in one or two sentences, in the order to show them. Fills Decision and CannotFix of the rows, and writes the two files.</summary>
public static class ClashReport
{
    /// <summary>A side with more Look cards than this is shortened.</summary>
    public const int MostCards = 40;

    private const int Examples = 5, NamedFields = 3;

    // ---------------------------------------------------------------- one mod

    /// <param name="decisions">By decision id (DecisionId); null: nothing was decided.</param>
    public static ClashModSummary Summarize(IClashSource source, ClashJudged judged, Func<string, ClashDecision?>? decisions = null)
    {
        var modOf = source.Plugins.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Mod, StringComparer.OrdinalIgnoreCase);
        var story = new ClashStory(source);
        foreach (var row in judged.Rows)
        {
            row.CannotFix = CannotFix(row);
            row.Tale = story.Tell(row);
            if (row.Verdict == ClashVerdict.Look && row.Tale.Advice == ClashStory.Leave) SetAside(row);
            var decision = decisions?.Invoke(DecisionId(judged.Mod, row));
            row.Decision = decision?.Value;
            row.DecisionChanged = decision == null ? null : decision.Fingerprint != row.Fingerprint;
        }
        var cards = judged.Rows.GroupBy(r => r.Card, StringComparer.OrdinalIgnoreCase)
            .Select(g => Card(g.Key, [.. g], modOf))
            .OrderBy(c => c.Side).ThenByDescending(c => c.Verdict).ThenBy(c => c.Tier)
            // what can be put back with one click comes before what only another tool can do
            .ThenByDescending(c => c.Fixable > 0).ThenByDescending(c => c.Records)
            .ThenBy(c => c.Plugin, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Type, StringComparer.Ordinal).ToList();
        foreach (var side in Enum.GetValues<ClashSide>()) MarkSmall([.. LookCards(cards, side)]);
        return new ClashModSummary
        {
            Mod = judged.Mod,
            Plugins = [.. judged.Plugins],
            Shared = judged.Shared,
            Loses = Count(judged.Rows, cards, ClashSide.Loses),
            Wins = Count(judged.Rows, cards, ClashSide.Wins),
            Cards = cards,
            Rows = "record-clashes/" + ClashFiles.RowsName(judged.Mod),
            Taken = DateTime.Now.ToString("s"),
        };
    }

    /// <summary>The rule number of a lost change that is too small to ask about. Only the story of the whole record shows that, so
    /// it is set here and not by ClashRules.</summary>
    public const int TooSmall = 15;

    private static void SetAside(ClashRow row)
    {
        foreach (var f in row.Fields.Where(f => f.Verdict == ClashVerdict.Look)) (f.Verdict, f.Rule) = (ClashVerdict.Harmless, TooSmall);
        ClashRules.Settle(row);
    }

    /// <summary>The id of the decision about a row: "mod|record|other plugin". The kind is "record-conflict".</summary>
    public static string DecisionId(string mod, ClashRow row) => $"{mod}|{row.Id}|{ClashRules.CardPlugin(row.Card)}";

    /// <summary>Each record once, with its worst verdict: on the wins side one can have a row per earlier mod.</summary>
    private static ClashCounts Count(List<ClashRow> rows, List<ClashCard> cards, ClashSide side)
    {
        var records = rows.Where(r => r.Side == side).GroupBy(r => r.Id).Select(g => g.MaxBy(r => (r.Verdict, r.Wanted))!).ToList();
        var counts = new ClashCounts
        {
            Look = records.Count(r => r.Verdict == ClashVerdict.Look),
            WantedKnown = records.Count(r => r is { Verdict: ClashVerdict.Wanted, Wanted: ClashWanted.Known }),
            WantedBoth = records.Count(r => r is { Verdict: ClashVerdict.Wanted, Wanted: ClashWanted.Both }),
            Harmless = records.Count(r => r.Verdict == ClashVerdict.Harmless),
            LookCards = LookCards(cards, side).Count(),
        };
        counts.Wanted = counts.WantedKnown + counts.WantedBoth;
        return counts;
    }

    // ---------------------------------------------------------------- what is open first

    private static IEnumerable<ClashCard> LookCards(IEnumerable<ClashCard> cards, ClashSide side) =>
        cards.Where(c => c.Side == side && c.Verdict == ClashVerdict.Look);

    /// <summary>A mod with many Look cards opens with those that can break something, and the small ones of them wait behind
    /// one line per kind. Small is one record; when that still leaves too many it is two, three and so on.</summary>
    private static void MarkSmall(List<ClashCard> look)
    {
        if (look.Count <= MostCards) return;
        var first = look.Where(c => c.Tier == 1).ToList();
        foreach (var size in first.Select(c => c.Records).Distinct().Order())
        {
            foreach (var c in first) c.Small = c.Records <= size;
            if (View(look).Places <= MostCards) return;
        }
    }

    /// <summary>What the "Look at this" part of one side shows first.</summary>
    public static ClashFirstView FirstView(ClashModSummary mod, ClashSide side) => View([.. LookCards(mod.Cards, side)]);

    private static ClashFirstView View(List<ClashCard> look)
    {
        if (look.Count <= MostCards) return new ClashFirstView(look, [], []);
        return new ClashFirstView([.. look.Where(c => c.Tier == 1 && !c.Small)],
            [.. look.Where(c => c.Tier == 1 && c.Small).GroupBy(c => c.Kind)
                .Select(g => new ClashSmallRow(g.Key, [.. g], g.Sum(c => c.Records), g.Max(c => c.Records)))],
            [.. look.Where(c => c.Tier > 1)]);
    }

    // ---------------------------------------------------------------- a card

    private static ClashCard Card(string id, List<ClashRow> rows, Dictionary<string, string> modOf)
    {
        var first = rows[0];
        var plugin = ClashRules.CardPlugin(id);
        // what put the records on this card: the fields with its verdict that its plugin took
        var fields = rows.SelectMany(r => r.Fields.Where(f => f.Verdict == r.Verdict &&
            (r.Side == ClashSide.Wins || f.By.Equals(plugin, StringComparison.OrdinalIgnoreCase)))).ToList();
        var reasons = rows.Select(r => r.CannotFix).OfType<string>().ToList();
        return new ClashCard
        {
            Id = id,
            Side = first.Side,
            Verdict = first.Verdict,
            Wanted = first.Verdict != ClashVerdict.Wanted ? null
                : rows.Any(r => r.Wanted == ClashWanted.Both) ? ClashWanted.Both : ClashWanted.Known,
            Plugin = plugin,
            Mod = modOf.GetValueOrDefault(plugin, ""),
            Type = first.Type,
            Kind = Kind(first.Type),
            Records = rows.Count,
            Why = Why(first.Side, first.Type, fields),
            Tier = fields.Min(f => Tier(first.Type, f.Field)),
            Fixable = rows.Count - reasons.Count,
            CannotFix = reasons.Count == 0 ? null : reasons.GroupBy(r => r).MaxBy(g => g.Count())!.Key,
            Tale = Tale(first.Type, rows),
            Examples = [.. rows.Take(Examples).Select(r => r.Id)],
        };
    }

    /// <summary>The story of a card: its one record's, or what its records have in common.</summary>
    private static ClashTale? Tale(string type, List<ClashRow> rows)
    {
        var tales = rows.Select(r => r.Tale).OfType<ClashTale>().ToList();
        if (tales.Count < 2) return tales.FirstOrDefault();
        var what = tales.GroupBy(t => t.What).OrderByDescending(g => g.Count()).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ({g.Count()} of these)").ToList();
        var main = tales.GroupBy(t => (t.Advice, t.AdviceWhy)).MaxBy(g => g.Count())!.First();
        string Common(Func<ClashTale, string> words, string mostly) =>
            tales.GroupBy(words).OrderByDescending(g => g.Count()).ToList() is var g && g.Count == 1 ? g[0].Key : mostly + g[0].Key;
        return new ClashTale
        {
            What = what.Count == 1 ? what[0] : $"{rows.Count:N0} {Kind(type).ToLowerInvariant()}: {string.Join("; ", what.Take(2))}{(what.Count > 2 ? " and more" : "")}",
            Happened = Common(t => t.Happened, "For most of them: "),
            Notice = Common(t => t.Notice, "For most of them: "),
            Advice = main.Advice,
            AdviceWhy = main.AdviceWhy,
        };
    }

    private static readonly HashSet<string> BreakingTypes = ["NAVM", "QUST", "INFO", "DIAL", "SCEN", "PACK", "SMQN", "SMEN", "SMBN"];
    private static readonly HashSet<string> BreakingFields = ["VMAD", "XTEL", "XESP", "XNDP", "XLKR", "PKID", ClashFields.StateField];
    private static readonly HashSet<string> LooksTypes = ["LAND", "CELL", "STAT", "SNDR", "LGTM", "LIGH", "PHZD", "ARMA", "TXST", "IPCT", "IPDS", "IMGS", "EFSH"];
    private static readonly HashSet<string> LooksFields = ["FULL", "SHRT", "DESC"];

    /// <summary>1 can break something, 2 gameplay, 3 looks and names.</summary>
    public static int Tier(string type, string field)
    {
        var f = ClashFields.BaseField(field);
        if (BreakingTypes.Contains(type) || BreakingFields.Contains(f)) return 1;
        var family = ClashFields.Family(type, f);
        return LooksTypes.Contains(type) || LooksFields.Contains(f) || family is "looks" or "model" ||
               type == "REFR" && f != "NAME" && family is "where it stands" or "light" ? 3 : 2;
    }

    /// <summary>What happened, for the reason most fields of the card have, and which parts it is about.</summary>
    private static string Why(ClashSide side, string type, List<ClashField> fields)
    {
        var main = fields.GroupBy(f => (f.Rule, State: f.Field == ClashFields.StateField)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Rule).First();
        var loses = side == ClashSide.Loses;
        var happened = main.Key switch
        {
            (9, true) => PutBack(loses, type, [.. main]),
            (13, true) => loses ? $"This plugin takes {Things(type)} out of the game that your mod changed."
                : $"Your mod takes {Things(type)} out of the game that this plugin changed.",
            (var rule, _) => rule switch
            {
                1 when main.Any(f => f.Field == ClashRules.Everything) => "This tool rebuilt the records from your mod's version.",
                1 => loses ? "This plugin changed what your mod had set, and a tool put your mod's values back."
                    : "A tool put this plugin's values back, on top of your mod.",
                2 => "Only data the editor saves by itself. It does nothing in the game.",
                3 => loses ? "Your mod made these records. This plugin was built on your mod and changes them."
                    : "This plugin made these records. Your mod or one before it was built on it and changes them.",
                4 => loses ? "This patch was made with your mod in mind." : "Your mod, or a patch with the same values, was made with this plugin in mind.",
                5 => "An xEdit ModGroup lists these two plugins as fine together.",
                6 => loses ? "This plugin gave these daily routines a new name and another job." : "Your mod gave these daily routines a new name and another job.",
                7 => "The two places are less than a hand apart. You will not see it.",
                8 when ClashFields.IsWhole(type) => loses ? "Both mods changed this routine or scene. The later one, this plugin, is used."
                    : "Both mods changed this routine or scene. The later one is used, not this plugin.",
                8 => loses ? "Your mod and this plugin both changed this. The game uses this plugin's version."
                    : "This plugin and your mod both changed this. The game does not use this plugin's version.",
                9 when main.Any(ClashStory.GoneBeside) => loses
                    ? "This plugin changed other parts here. For this part it still has the version from before your mod, so your change got lost."
                    : "Your mod changed other parts here. For this part it still has the version from before this plugin, so this plugin's change got lost.",
                9 => loses ? "This plugin has the version from before your mod. It changed nothing here itself, so your change got lost."
                    : "Your mod has the version from before this plugin. It changed nothing here itself, so this plugin's change got lost.",
                10 => Entries(loses, [.. main]),
                11 => loses ? "This plugin replaced the whole list with its own, so the entries your mod added are not in it."
                    : "Your mod replaced the whole list with its own, so the entries this plugin added are not in it.",
                12 => loses ? "Your mod and this plugin both changed a part that has to fit together with others. The game uses only this plugin's version."
                    : "This plugin and your mod both changed a part that has to fit together with others. This plugin's version is not used.",
                14 => "A few small differences in how something looks or sounds, most likely by accident.",
                TooSmall => loses ? "Your mod's change is gone here, but it is too small to matter." : "This plugin's change is gone here, but it is too small to matter.",
                _ => loses ? "Your mod and this plugin both changed this. The later one, this plugin, is used."
                    : "This plugin and your mod both changed this. The later one is used, not this plugin.",
            },
        };
        var labels = fields.Where(f => f.Field != ClashRules.Everything && f.Field != ClashFields.StateField).GroupBy(f => f.Label)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToList();
        if (labels.Count == 0) return happened;
        return $"{happened} {(main.Key.State ? "Also" : "It is about")}: {string.Join(", ", labels.Take(NamedFields))}" +
            (labels.Count > NamedFields ? $" and {labels.Count - NamedFields} more." : ".");
    }

    private static string PutBack(bool loses, string type, List<ClashField> fields)
    {
        // most of them: was it the mod that took them out?
        var shown = ClashFields.ShowState(0);
        var takenOut = fields.Count(f => f.Mine != shown) * 2 >= fields.Count;
        var (first, second) = loses ? ("Your mod", "This plugin") : ("This plugin", "Your mod");
        return takenOut ? $"{first} took {Things(type)} out of the game. {second} puts them back."
            : $"{first} put {Things(type)} into the game. {second} takes them out again.";
    }

    private static string Entries(bool loses, List<ClashField> fields)
    {
        bool gone = fields.Any(f => f.LostAdded != null), returned = fields.Any(f => f.LostRemoved != null);
        var (first, second) = loses ? ("Your mod", "this plugin") : ("This plugin", "your mod");
        return gone && returned ? $"{first} added entries to a list and took others out. With {second}, some of that is lost."
            : returned ? $"{first} took entries out of a list. With {second} they are back."
            : $"{first} added entries to a list. With {second} they are gone.";
    }

    private static string Things(string type) => type == "ACHR" ? "people" : "things";

    private static readonly Dictionary<string, string> Kinds = new(StringComparer.Ordinal)
    {
        ["REFR"] = "Placed objects", ["ACHR"] = "Placed people", ["PHZD"] = "Placed hazards", ["PGRE"] = "Placed traps", ["PMIS"] = "Placed missiles",
        ["NAVM"] = "Walking paths", ["NAVI"] = "Walking path index", ["LAND"] = "Ground", ["CELL"] = "Places", ["WRLD"] = "Worlds", ["LCTN"] = "Locations",
        ["LCRT"] = "Location markers", ["ECZN"] = "Enemy level zones", ["REGN"] = "Regions", ["QUST"] = "Quests", ["DIAL"] = "Dialogue topics",
        ["INFO"] = "Dialogue lines", ["DLBR"] = "Dialogue branches", ["DLVW"] = "Dialogue views", ["SCEN"] = "Scenes", ["PACK"] = "Daily routines",
        ["SMQN"] = "Story events", ["SMEN"] = "Story events", ["SMBN"] = "Story events", ["NPC_"] = "People and creatures", ["RACE"] = "Races", ["CLAS"] = "Classes",
        ["FACT"] = "Factions", ["CSTY"] = "Combat styles", ["VTYP"] = "Voices", ["RELA"] = "Relationships", ["HDPT"] = "Face parts", ["EYES"] = "Eyes",
        ["CLFM"] = "Colors", ["OTFT"] = "Outfits", ["WEAP"] = "Weapons", ["ARMO"] = "Armor", ["ARMA"] = "Armor looks", ["AMMO"] = "Arrows and bolts",
        ["ALCH"] = "Potions and food", ["INGR"] = "Ingredients", ["BOOK"] = "Books", ["MISC"] = "Misc items", ["KEYM"] = "Keys", ["SLGM"] = "Soul gems",
        ["SCRL"] = "Scrolls", ["APPA"] = "Alchemy tools", ["LVLI"] = "Random item lists", ["LVLN"] = "Random enemy lists", ["LVSP"] = "Random spell lists",
        ["COBJ"] = "Recipes", ["CONT"] = "Containers", ["SPEL"] = "Spells", ["MGEF"] = "Magic effects", ["ENCH"] = "Enchantments", ["PERK"] = "Perks",
        ["AVIF"] = "Skills", ["SHOU"] = "Shouts", ["WOOP"] = "Words of power", ["EQUP"] = "Equip slots", ["PROJ"] = "Projectiles", ["EXPL"] = "Explosions",
        ["HAZD"] = "Hazards", ["ACTI"] = "Things to activate", ["TACT"] = "Talking objects", ["DOOR"] = "Doors", ["FURN"] = "Furniture", ["FLOR"] = "Plants to pick",
        ["TREE"] = "Trees", ["GRAS"] = "Grass", ["STAT"] = "Static objects", ["MSTT"] = "Moving objects", ["LIGH"] = "Lights", ["LGTM"] = "Light templates",
        ["IMGS"] = "Image settings", ["IMAD"] = "Screen effects", ["WTHR"] = "Weathers", ["CLMT"] = "Climates", ["WATR"] = "Water", ["TXST"] = "Textures",
        ["LTEX"] = "Ground textures", ["MATT"] = "Materials", ["EFSH"] = "Effect looks", ["RFCT"] = "Visual effects", ["IPCT"] = "Impact effects",
        ["IPDS"] = "Impact effect sets", ["SNDR"] = "Sounds", ["SOUN"] = "Sound markers", ["SNCT"] = "Sound categories", ["SOPM"] = "Sound settings",
        ["ASPC"] = "Echo settings", ["MUSC"] = "Music", ["MUST"] = "Music tracks", ["FSTS"] = "Footstep sets", ["FSTP"] = "Footsteps", ["FLST"] = "Lists",
        ["KYWD"] = "Keywords", ["GLOB"] = "Global values", ["GMST"] = "Game settings", ["MESG"] = "Messages", ["LSCR"] = "Loading screens",
        ["IDLE"] = "Animations", ["IDLM"] = "Animation markers", ["AACT"] = "Actions", ["CAMS"] = "Camera shots", ["CPTH"] = "Camera paths",
        ["BPTD"] = "Body parts", ["DEBR"] = "Debris", ["ADDN"] = "Added effects", ["ANIO"] = "Animated objects", ["ARTO"] = "Art objects", ["ASTP"] = "Relationship types",
        ["DOBJ"] = "Default objects", ["COLL"] = "Collision layers", ["DUAL"] = "Dual casting", ["LENS"] = "Lens flares", ["VOLI"] = "Light rays", ["SPGD"] = "Rain and snow",
    };

    /// <summary>A record type in plain words.</summary>
    public static string Kind(string type) => Kinds.GetValueOrDefault(type, $"Other records ({type})");

    // ---------------------------------------------------------------- "Put it back"

    private static readonly HashSet<string> Writable =
    [
        "REFR", "ACHR", "NPC_", "WEAP", "ARMO", "AMMO", "MISC", "ALCH", "INGR", "BOOK", "SCRL", "KEYM", "SLGM", "APPA", "OTFT", "LVLI", "LVLN",
    ];

    public const string EditorOnly = "Only editor data differs. The game does not use it.";

    /// <summary>Why "Put it back" cannot write a record, or null when it can.</summary>
    public static string? CannotFix(ClashRow row) =>
        row.Side == ClashSide.Wins ? "Your mod's version is used here. To give the other mod its change back, open this page for that mod."
        : row.Fields.All(f => f.Rule == 1) ? "Your mod's values are already in the game."
        : row.Fields.All(f => f.Rule == 1 || ClashFields.IsEditorData(row.Type, f.Field)) ? EditorOnly
        : row.Type == "NAVM" ? "Concord cannot put walking paths back. Look for a patch made for both mods, or see the page Navmesh."
        : row.Type == "QUST" ? "Concord cannot put quests back. Look for a patch made for both mods."
        : !Writable.Contains(row.Type) ? $"Concord cannot put back {ClashStory.CannotWrite(row.Type)}. Look for a patch made for both mods."
        : row.Fields.All(f => f.Rule == 1 || ClashFields.BaseField(f.Field) == "VMAD") ? "Concord cannot put scripts back. Look for a patch made for both mods."
        : null;

    // ---------------------------------------------------------------- the files

    /// <summary>The rows of a mod, card by card in the order of its cards.</summary>
    public static List<ClashRow> InOrder(ClashModSummary mod, IEnumerable<ClashRow> rows)
    {
        var place = mod.Cards.Select((c, i) => (c.Id, i)).ToDictionary(c => c.Id, c => c.i, StringComparer.OrdinalIgnoreCase);
        return [.. rows.OrderBy(r => place[r.Card])];
    }

    public static void WriteRows(Workspace ws, ClashModSummary mod, IEnumerable<ClashRow> rows) =>
        Json.WriteLines(ClashFiles.Rows(ws, mod.Mod), InOrder(mod, rows));

    public static List<ClashRow> ReadRows(Workspace ws, string mod) => Json.ReadLines<ClashRow>(ClashFiles.Rows(ws, mod));

    /// <summary>Write the rows of every mod first: the summary names their files.</summary>
    public static void WriteSummary(Workspace ws, ClashSummary summary) => Json.Write(ClashFiles.Summary(ws), summary);

    /// <summary>The last answer, or null when there is none or another version of the rules made it.</summary>
    public static ClashSummary? ReadSummary(Workspace ws) =>
        File.Exists(ClashFiles.Summary(ws)) && Json.Read<ClashSummary>(ClashFiles.Summary(ws)) is { RuleVersion: ClashRules.Version } s ? s : null;
}
