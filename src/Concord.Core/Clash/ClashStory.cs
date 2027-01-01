using Concord.Core.Vfs;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>Tells a judged record to somebody who plays and does not make mods: what it is and where, what the two mods did,
/// what would be seen in the game and what to do. Names come from the records it points at. Where Concord does not know what a
/// change does, it says so.</summary>
public sealed partial class ClashStory(IClashSource source)
{
    public const string Leave = "leave", Mine = "mine", Patch = "patch";
    public const string Unknown = "Concord cannot say what this does in the game.";
    private const string Nothing = "Nothing.", Game = "The game itself";

    private readonly ClashFields _fields = new(source);
    private readonly Dictionary<string, int> _index = source.Plugins.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.First().Index, StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- one record

    public ClashTale Tell(ClashRow row)
    {
        var main = Main(row);
        var other = ClashRules.CardPlugin(row.Card);
        // first: whose value is not used; second: who took it
        var (first, second) = row.Side == ClashSide.Loses ? (ModOf(row.Mine), ModOf(other)) : (ModOf(other), ModOf(main.By is { Length: > 0 } by ? by : row.Winner));
        var links = Key(row.Id) is { } key ? source.All(key) : [];
        var thing = Thing(row, links);
        var tale = new ClashTale { What = thing.What, Happened = Happened(row.Type, main, first, second), Notice = Notice(row.Type, main, thing) };
        (tale.Advice, tale.AdviceWhy) = Advice(row, main, thing, first, second);
        if (row.DecidedBy is { } patch && row.Verdict != ClashVerdict.Look && main.Rule is not (1 or 2 or 7))
        {
            tale.Happened = $"{ModOf(patch)} {(Masters(patch) > PatchMasters ? "was built on" : "is a patch made for")} {MadeFor(patch, row.Chain, first)}. It decided what the game uses.";
            if (tale.Notice != Nothing && tale.Notice != Unknown) tale.Notice += " That is what the patch wants.";
            tale.AdviceWhy = "A patch already took care of this. There is nothing to do.";
        }
        return tale;
    }

    /// <summary>The field the story is about: of the row's verdict, the one a player would notice most.</summary>
    private static ClashField Main(ClashRow row) =>
        row.Fields.Where(f => f.Verdict == row.Verdict).OrderBy(f => ClashFields.BaseField(f.Field) switch
        {
            ClashRules.Everything => 0, ClashFields.StateField => 1, "NAME" => 2, "PKID" => 3, "XTEL" => 4, "XESP" => 5, "DATA" => 6, "VMAD" => 7, "XOWN" => 8, _ => 9,
        }).First();

    /// <summary>A plugin built on more mods than this is not "a patch made for" two of them.</summary>
    private const int PatchMasters = 6;
    private int Masters(string patch) => _index.TryGetValue(patch, out var p) ? source.Plugins[p].Masters.Count(m => !XfixLoadOrder.IsOfficial(m)) : 0;

    /// <summary>The mods in the chain a patch was built on, two names at most.</summary>
    private string MadeFor(string patch, List<string> chain, string first)
    {
        var masters = _index.TryGetValue(patch, out var p) ? source.Plugins[p].Masters : [];
        var mods = chain.Where(c => !XfixLoadOrder.IsOfficial(c) && !c.Equals(patch, StringComparison.OrdinalIgnoreCase) && masters.Contains(c, StringComparer.OrdinalIgnoreCase))
            .Select(ModOf).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m != first).Take(2).ToList();
        return mods.Count == 0 ? "these mods" : string.Join(" and ", mods);
    }

    private string ModOf(string plugin) => _index.TryGetValue(plugin, out var i) && source.Plugins[i].Mod is { Length: > 0 } mod
        ? mod == VirtualData.GameLayer ? Game : mod == VirtualData.OverwriteLayer ? plugin : mod : plugin;

    private ulong? Key(string id) => id.IndexOf(':') is > 0 and var at && _index.TryGetValue(id[(at + 1)..], out var p) &&
        uint.TryParse(id[..at], System.Globalization.NumberStyles.HexNumber, null, out var o) ? XfixLoadOrder.Key(p, o) : null;

    // ---------------------------------------------------------------- what happened

    private static string Happened(string type, ClashField f, string first, string second)
    {
        var part = Part(type, f.Field);
        switch (f.Rule)
        {
            case 1: return $"The game uses the version in {second}. It is the same as the one of {first}, so nothing is lost.";
            case 2: return "Only notes of the tool that mods are made with are different.";
            case 3 when first == Game: return $"This comes from the game itself. {second} changed {part}.";
            case 3: return $"{first} added this to the game. {second} was built on it and changed {part}.";
            case 4: return $"{second} was made to go with {first}. It changed {part} on purpose.";
            case 5: return $"{first} and {second} are listed as made to go together.";
            case 6: return $"{second} gave this routine another purpose.";
            case 7: return $"{first} and {second} put it in almost the same spot.";
        }
        if (f.Field == ClashFields.StateField)
        {
            var shown = ClashFields.ShowState(0);
            return f.How == ClashHow.Removed ? $"{first} changed it. {second} takes it out of the game."
                : f.Mine != shown && f.Now == shown ? $"{first} had hidden it. {second} shows it again."
                : f.Mine == shown ? $"{first} had put it into the game. {second} hides it again."
                : $"{first} and {second} both hide it, each in its own way.";
        }
        if (ClashFields.IsWhole(type) && f.Rule == 8) return $"{first} and {second} both changed {part}. The one of {second} is used, because it is loaded later.";
        return f.Rule switch
        {
            9 or 14 when GoneBeside(f) => $"{first} had changed {part}. {second} changed other things here and still has the old version of this one.",
            9 or 14 => $"{first} had changed {part}. {second} still has the old version, and the game uses that one.",
            10 when f.LostAdded == null => $"{first} had taken something out of {part}. With {second} it is back.",
            10 when f.LostRemoved == null => $"{first} had added something to {part}. With {second} that is missing.",
            10 => $"{first} had changed {part}. {second} keeps only some of that.",
            _ => $"{first} and {second} both changed {part}. The version of {second} is used, because it is loaded later.",
        };
    }

    internal static bool GoneBeside(ClashField f) => f.Why.EndsWith("changed other parts of it", StringComparison.Ordinal);

    // ---------------------------------------------------------------- the parts of a record in plain words

    private static string Part(string type, string field)
    {
        var f = ClashFields.BaseField(field);
        if (f == ClashRules.Everything) return type == "PACK" ? "this routine" : type == "SCEN" ? "this scene" : "it";
        var words = type switch
        {
            "REFR" or "ACHR" => f switch
            {
                "DATA" => "where it stands", "NAME" => "what stands there", "XESP" => "when it can be seen", "XOWN" or "XRNK" => "who may use it",
                "XLKR" => "what it is connected with", "XSCL" => "its size", "XTEL" => "where the door leads", "XLOC" => "its lock", "XIS2" => "whether people use it on their own",
                "XRDS" or "XEMI" or "XLIG" or "XALP" => "its light", "XPRM" or "XPOD" or "XOCP" or "XMBO" => "its shape", _ => null,
            },
            "NPC_" => f switch
            {
                "PKID" or "DPLT" => "which daily routines this person follows", "SPOR" or "ECOR" or "OCOR" or "GWOR" => "how this person reacts to trouble nearby",
                "AIDT" => "how brave, aggressive or helpful this person is", "ACBS" => "the level and basic settings", "DNAM" => "health and skills",
                "CNAM" => "what this person is trained in", "TPLT" => "which other person this one is copied from", "SNAM" => "the groups this person belongs to",
                "CRIF" => "whose guards care about a crime", "CNTO" => "what this person carries", "DOFT" or "SOFT" => "the clothes", "SPLO" => "the spells and powers",
                "PRKR" => "the perks", "ZNAM" or "CSDT" => "the way of fighting", "VTCK" => "the voice", "RNAM" => "the race", _ => null,
            },
            "CELL" => f switch
            {
                "XCAS" => "the background sound", "XCMO" => "the music", "XCLR" => "which weather and sounds belong here", "XCLW" or "XCWT" or "XNAM" or "XWEM" => "the water",
                "XCLL" or "LTMP" or "XCIM" => "the light", "XLCN" => "which place this belongs to", "XEZN" => "how strong the enemies are", "XOWN" or "XRNK" => "who it belongs to",
                "XCCM" => "the sky", _ => null,
            },
            "PACK" => "this routine",
            "SCEN" => "this scene",
            "QUST" => f switch { "INDX" => "the steps of the quest", "QOBJ" or "QSTA" or "NNAM" => "the goals", "ALST" or "ALLS" or "ALID" => "who takes part", "CTDA" => "when it can start", _ => null },
            "INFO" => f switch { "NAM1" or "RNAM" or "TRDT" => "the words", "CTDA" => "when it can be said", _ => null },
            _ => null,
        };
        if (words != null) return words;
        if (type == "NPC_" && ClashFields.Family(type, f) == "looks") return "the looks";
        return f switch
        {
            "FULL" or "SHRT" => "the name", "DESC" => "the description", "VMAD" => "a script (a small program inside the game)", "KWDA" => "the hidden labels other mods look for",
            "LVLO" => "what can be found in it", "MODL" => "how it looks", "CTDA" => "when it is used", "OBND" => "a technical size", _ => "a small setting",
        };
    }

    // ---------------------------------------------------------------- what the player would notice

    private static string Notice(string type, ClashField f, ClashThing thing)
    {
        var name = ClashFields.BaseField(f.Field);
        var hidden = thing.Kind == ThingKind.Hidden;
        if (f.Rule is 1 or 2 or 7 || name == "OBND") return Nothing;
        return type switch
        {
            "REFR" or "ACHR" => name switch
            {
                ClashFields.StateField when f.Now == ClashFields.ShowState(0) =>
                    thing.Does != null ? $"Now and then somebody {thing.Does} there again." : hidden ? Unknown : $"{thing.It} is there again. It may overlap with something else in the same place.",
                ClashFields.StateField => thing.Does != null ? "Nobody uses this spot." : hidden ? Unknown : $"{thing.It} is not there.",
                "DATA" when thing.Kind == ThingKind.Spot => "People stop at a slightly different point.",
                "XIS2" => "People may use it more often, or leave it alone.",
                "DATA" => hidden ? Unknown : $"{thing.It} stands a little different.",
                "NAME" => "Something else stands there.",
                "XESP" => hidden ? Unknown : $"{thing.It} may appear too early, too late or not at all.",
                "XOWN" or "XRNK" => thing.Kind switch
                {
                    ThingKind.Bed => "Somebody may sleep in another bed, or you may not be allowed to sleep in this one.",
                    ThingKind.Seat or ThingKind.Spot => "Somebody else may use it. Nothing breaks.",
                    _ => hidden ? Unknown : "Taking or using it may count as a crime, or not any more.",
                },
                "XTEL" => "The door may lead to another spot.",
                "XLOC" => "It may be locked or open when you do not expect it.",
                "XSCL" => $"{thing.It} is bigger or smaller.",
                "XRDS" or "XEMI" or "XLIG" or "XALP" => "The light is a little brighter or darker.",
                "XLKR" when thing.Kind is ThingKind.Spot or ThingKind.Seat or ThingKind.Bed or ThingKind.Person => "Somebody may walk to another spot.",
                _ => Unknown,
            },
            "NPC_" => name switch
            {
                "PKID" or "DPLT" => $"{thing.It} may be in other places at some times of the day.",
                "SPOR" or "ECOR" or "OCOR" or "GWOR" => $"{thing.It} may run, watch or join in when there is a fight.",
                "AIDT" => $"{thing.It} may attack, flee or help more or less often.",
                "ACBS" or "DNAM" or "CNAM" => $"{thing.It} may be stronger or weaker in a fight.",
                "SNAM" => $"{thing.It} may treat you or other people in another way.",
                "CNTO" => $"{thing.It} carries other things.",
                "DOFT" or "SOFT" => $"{thing.It} wears other clothes.",
                "SPLO" or "PRKR" or "ZNAM" or "CSDT" => $"{thing.It} fights in another way.",
                "VTCK" => $"{thing.It} may have another voice, or say nothing.",
                "FULL" or "SHRT" => "Another name is shown.",
                "RNAM" => $"{thing.It} looks different.",
                _ when ClashFields.Family(type, name) == "looks" => $"{thing.It} looks a little different.",
                _ => Unknown,
            },
            "PACK" => $"{Upper(thing.Person ?? "somebody")} may do something else at some time of the day, or do it in another place.",
            "CELL" => name switch
            {
                "XCAS" => "You hear another background sound there.", "XCMO" => "Other music plays there.",
                "XCLW" or "XCWT" or "XNAM" or "XWEM" => "The water is higher, lower or looks different.",
                "XCLL" or "LTMP" or "XCIM" => "It is a little brighter or darker there.", "XCLR" => "Weather and sounds can be different there.",
                "XEZN" => "Enemies can be stronger or weaker there.", "XOWN" or "XRNK" => "Taking things there may count as a crime, or not any more.", _ => Unknown,
            },
            _ => name switch
            {
                "NAM1" when type == "INFO" => "Somebody says other words.",
                "FULL" or "SHRT" => "Another name is shown.", "DESC" => "Another text is shown.", "MODL" => "It looks different.", "LVLO" => "Other things can be found.",
                _ => Unknown,
            },
        };
    }

    // ---------------------------------------------------------------- what to do

    /// <summary>The advice and its reason. A lost change is worth a press only when it can be noticed.</summary>
    private static (string, string) Advice(ClashRow row, ClashField f, ClashThing thing, string first, string second)
    {
        if (row.Verdict != ClashVerdict.Look) return (Leave, f.Rule switch
        {
            1 or 2 or 7 => "There is nothing to do.",
            3 or 4 or 5 or 6 => "This was done on purpose.",
            _ => "Two mods wanted something different here, and only one can be used. That is normal.",
        });
        if (row.Type == "REFR" && row.Fields.Where(x => x.Verdict == ClashVerdict.Look).All(x => Trifle(x, thing)))
            return (Leave, "It is one small spot. Nothing breaks.");
        if (row.Side == ClashSide.Wins)
            return (Patch, $"{second} is loaded later and wins here. Do you miss something from {first}? Then pick {first} at the top of this page.");
        if (row.CannotFix != null)
        {
            var what = ClashFields.BaseField(f.Field) == "VMAD" && !Whole(row.Type) ? "scripts" : CannotWrite(row.Type);
            return (Patch, $"Concord cannot put back {what}. Look on the Nexus pages of the two mods for a patch for both. If there is none and nothing bothers you in the game, leave it.");
        }
        return (Mine, $"{second} probably did not undo this on purpose. Only this one thing is put back.");
    }

    /// <summary>A place where people lean, sit or sweep that is there again or not: nobody needs a patch for it.</summary>
    private static bool Trifle(ClashField f, ClashThing thing) =>
        thing.Kind == ThingKind.Spot && ClashFields.BaseField(f.Field) is ClashFields.StateField or "XESP" or "DATA";

    private static bool Whole(string type) => CannotWrite(type) != Other;
    private const string Other = "things of this kind";

    /// <summary>The kinds "Put it back" cannot write, in plain words.</summary>
    public static string CannotWrite(string type) => type switch
    {
        "PACK" => "daily routines of people", "QUST" => "quests", "SCEN" => "scenes", "INFO" or "DIAL" or "DLBR" => "dialogue", "NAVM" or "NAVI" => "walking paths",
        "CELL" => "settings of a place", "WRLD" => "settings of a whole world", "LAND" => "the ground", "SPEL" or "MGEF" or "ENCH" or "PERK" => "magic and perks",
        "RACE" => "races", "FACT" or "RELA" => "groups of people", "LCTN" => "places on the map", _ => Other,
    };
}

/// <summary>How a thing behaves for the player.</summary>
internal enum ThingKind { Thing, Spot, Bed, Seat, Hidden, Person }

/// <param name="What">"A bed in The Bee and Barb".</param>
/// <param name="It">The same at the start of a sentence: "The bed".</param>
/// <param name="Does">A spot: what somebody does there, "leans on the railing".</param>
/// <param name="Person">Whose routine it is.</param>
internal sealed record ClashThing(string What, string It, ThingKind Kind = ThingKind.Thing, string? Does = null, string? Person = null);
