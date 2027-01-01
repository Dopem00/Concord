using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>One value of a field, or one entry of a list, ready to compare: unused bytes are zeroed, joined subrecords
/// (an effect with its strength, an item with its owner) are one entry. Fids: byte offsets of the FormIDs in Data.
/// UnknownFrom: from this byte on the layout is not known, so a word there may be a number or a FormID (0 = nothing known,
/// int.MaxValue = everything known). Text: the words of a text field (Data is empty then). Name: the script, or
/// "script.property", of a script entry. BytesFrom: from here on every byte is a small number of its own (the ground grids),
/// so four of them are neither a decimal nor a FormID.</summary>
public sealed record ClashItem(byte[] Data, int[] Fids, int UnknownFrom = int.MaxValue, string? Text = null, string? Name = null,
    int BytesFrom = int.MaxValue)
{
    /// <summary>True: a FormID starts here. False: a number. Null: the layout does not say.</summary>
    public bool? IsFid(int offset) => offset >= BytesFrom ? false : offset >= UnknownFrom ? null : Fids.Contains(offset);
}

/// <summary>One plugin's version of a record, cut into fields: subrecord name -> its values in file order.</summary>
public sealed class ClashVersion
{
    public required int Plugin { get; init; }
    public required uint Sig { get; init; }
    public required uint Flags { get; init; }
    public Dictionary<string, List<ClashItem>> Fields { get; } = new(StringComparer.Ordinal);

    public string Type => EspRecords.SigName(Sig);
    public IReadOnlyList<ClashItem> this[string field] => Fields.TryGetValue(field, out var l) ? l : [];
    public string EditorId => this["EDID"] is { Count: > 0 } e ? EspRecords.ZString(e[0].Data) : "";
    public string Name => this["FULL"] is { Count: > 0 } f ? f[0].Text ?? "" : "";

    /// <summary>"deleted", "switched off" or "in the game": the two header flags that decide whether an object is there.</summary>
    public const uint StateMask = EspRecord.FlagDeleted | EspRecord.FlagInitiallyDisabled;
    public uint State => Flags & StateMask;
}

/// <summary>Cuts records into fields and compares the fields of two plugins' versions by meaning: FormIDs by the record they
/// name, lists by content, text without case, decimals with a small tolerance, unused bytes not at all. A field whose layout
/// is not known is compared as raw data, never dropped. The field map is Concord's own; layouts of the types the xEdit ports
/// write come from <see cref="XfixFieldLayout"/>. Safe to use from several threads.</summary>
public sealed class ClashFields(IClashSource source)
{
    /// <summary>Goes into the key of every cached verdict: raise it when a mask, a layout, a comparison or
    /// the words for a value change.</summary>
    public const int Version = 4;

    /// <summary>The whole value differs, not single words of it (<see cref="Diff"/>).</summary>
    public const int Whole = -1;

    // ---------------------------------------------------------------- what a field is

    /// <summary>Data the editor or a tool keeps up by itself (Editor IDs, bounds, model hashes, counters, caches).</summary>
    private static readonly HashSet<string> EditorFields =
    [
        "EDID", "OBND", "MODT", "MO2T", "MO3T", "MO4T", "MO5T", "DMDT", "KSIZ", "SPCT", "LLCT", "COCT", "PRKZ", "CITC", "XWCS", "XWCN",
        "XWCU", "OFST", "TVDT", "MHDT", "TIFC", "NVPP", "CSDC", "XLRL", "VNML",
    ];

    /// <summary>LCTN: lists of what stands in the place, rebuilt by the editor on every save.</summary>
    private static readonly HashSet<string> PlaceCaches =
    [
        "ACPR", "LCPR", "RCPR", "ACUN", "LCUN", "RCUN", "ACSR", "LCSR", "RCSR", "ACEC", "LCEC", "RCEC", "ACID", "LCID", "ACEP", "LCEP",
    ];

    /// <summary>Text the player reads: a string id in a localized plugin, plain text elsewhere.</summary>
    private static readonly HashSet<string> TextFields =
    [
        "FULL", "DESC", "SHRT", "ACTI:RNAM", "FLOR:RNAM", "INFO:NAM1", "BOOK:CNAM", "QUST:NNAM", "QUST:CNAM", "INFO:RNAM", "AMMO:ONAM",
        "MGEF:DNAM", "MESG:ITXT", "REGN:RDMP",
    ];

    /// <summary>Parts that must fit together: two mods that both changed one cannot simply be layered.</summary>
    private static readonly HashSet<string> WorkingParts = ["VMAD", "NVNM", "XTEL", "XESP", "XNDP", "PKDT", "XLOC"];

    /// <summary>Lists whose entries stand alone, so a lost entry can be told from a rewritten value.</summary>
    private static readonly HashSet<string> EntryLists =
    [
        "KWDA", "PKID", "LVLO", "CNTO", "SPLO", "PRKR", "NPC_:SNAM", "VMAD", "FLST:LNAM", "XCLR", "CTDA", "XLKR", "ALST", "ALLS", "ALID",
        "INDX", "QSTA", "DIAL:PNAM", "OTFT:INAM", "TPIC",
    ];

    /// <summary>"TYPE:FIELD" -> the group of fields that belong together. A later mod that touched one field of a group knew
    /// the group; one that touched none of it carries old data.</summary>
    private static readonly Dictionary<string, string> Families = BuildFamilies();

    private static Dictionary<string, string> BuildFamilies()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string types, string family, string fields)
        {
            foreach (var t in types.Split(' '))
                foreach (var f in fields.Split(' '))
                    map[t + ":" + f] = family;
        }
        Add("REFR ACHR PHZD PMIS PGRE", "where it stands", "DATA NAME XSCL");
        Add("REFR ACHR", ShownOrHidden, $"{StateField} XESP");
        Add("REFR", "light", "XRDS XEMI XLIG XALP");
        Add("REFR ACHR", "owner and lock", "XOWN XRNK XLOC");
        Add("REFR", "shape", "XPRM XPOD XOCP XMBO");
        Add("WEAP ARMO AMMO", "stats", "DATA DNAM CRDT BOD2 BODT");
        Add("WEAP ARMO", "enchantment", "EITM EAMT");
        Add("WEAP ARMO AMMO ALCH INGR MISC BOOK SCRL SPEL MGEF PERK ACTI CONT DOOR", "name and text", "FULL DESC");
        Add("WEAP ARMO AMMO ALCH INGR MISC BOOK SCRL ACTI CONT DOOR STAT", "model", "MODL MODS MOD2 MO2S MOD4 MO4S ICON MICO ICO2 MIC2 WNAM");
        Add("SPEL ALCH SCRL ENCH INGR", "effects and cost", "EFID SPIT ENIT DATA");
        Add("NPC_", "stats and level", "ACBS DNAM CNAM TPLT");
        Add("NPC_", "daily life", "AIDT PKID DPLT SPOR OCOR GWOR ECOR CRIF ZNAM CSDT");
        Add("NPC_", "looks", "PNAM HCLF NAM9 NAMA QNAM FTST TINI TINC TINV TIAS WNAM NAM6 NAM7 RNAM VTCK");
        Add("NPC_", "clothes", "DOFT SOFT");
        Add("LAND", "ground height", "VHGT VNML DATA");
        Add("LAND", "ground paint", "ATXT BTXT VTXT VCLR VTEX");
        Add("CELL", "light", "XCLL LTMP XCIM");
        Add("CELL", "water", "XCLW XCWT XNAM XWEM XWCN XWCU");
        Add("CELL", "sound", "XCMO XCAS");
        Add("CELL", "place", "XLCN XEZN XCLR XCCM DATA");
        Add("CELL", "owner", "XOWN XRNK XILL");
        Add("SNDR", "sound", "GNAM CNAM ANAM ONAM BNAM LNAM SNAM FNAM");
        Add("IPCT IPDS", "impact", "MODL DATA DODT DNAM ENAM SNAM NAM1 NAM2 PNAM");
        Add("LVLI LVLN LVSP", "random list", "LVLD LVLF LVLG LVLO");
        return map;
    }

    /// <summary>A record that is one whole, like a daily routine: a mod that changed anything in it meant all of it.</summary>
    public static bool IsWhole(string type) => type is "PACK" or "SCEN";

    /// <summary>The field that stands for the two header flags "deleted" and "initially disabled".</summary>
    public const string StateField = "flags";
    public const string ShownOrHidden = "shown or hidden";

    /// <summary>The subrecord a field id names: "DATA" of "DATA+8" (one word of a value).</summary>
    public static string BaseField(string field) => field.Split('+')[0];

    /// <summary>The group a field belongs to; a field in no group is its own.</summary>
    public static string Family(string type, string field) => Families.GetValueOrDefault(type + ":" + BaseField(field), BaseField(field));

    private static bool Listed(HashSet<string> set, string type, string field) => set.Contains(field) || set.Contains(type + ":" + field);

    /// <summary>Only data the editor saves by itself: harmless whoever wins.</summary>
    public static bool IsEditorData(string type, string field) =>
        EditorFields.Contains(BaseField(field)) || type is "NAVI" or "TES4" || type == "LCTN" && PlaceCaches.Contains(BaseField(field));

    public static bool IsWorkingPart(string field) => WorkingParts.Contains(BaseField(field));

    public static bool IsEntryList(string type, string field) => Listed(EntryLists, type, BaseField(field));

    public static bool IsText(string type, string field) => Listed(TextFields, type, field);

    /// <summary>The player only sees or hears this field. The size of a box (XPRM) is not one: it is also how far a trigger
    /// reaches.</summary>
    public static bool IsVisual(string type, string field) => BaseField(field) != "XPRM" && Family(type, field) switch
    {
        "model" or "ground paint" or "shape" or "impact" => true,
        "sound" => type == "SNDR",
        "where it stands" or "light" => type == "REFR",
        _ => false,
    };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        [StateField] = "Shown in the game", ["EDID"] = "Editor ID", ["FULL"] = "Name", ["SHRT"] = "Short name", ["DESC"] = "Description",
        ["KWDA"] = "Keywords", ["VMAD"] = "Scripts", ["MODL"] = "Model", ["CTDA"] = "Conditions", ["XESP"] = "Shown together with",
        ["XTEL"] = "Door leads to", ["XNDP"] = "Walking path at the door", ["NVNM"] = "Walking path", ["XLOC"] = "Lock", ["XOWN"] = "Owner",
        ["XLKR"] = "Linked objects", ["XSCL"] = "Size", ["XEMI"] = "Light source", ["XRDS"] = "Light reach", ["XLIG"] = "Light settings",
        ["XLCN"] = "Place", ["LVLO"] = "Entries", ["CNTO"] = "Items", ["SPLO"] = "Spells", ["PRKR"] = "Perks", ["PKID"] = "AI schedules",
        ["EFID"] = "Effects", ["EITM"] = "Enchantment", ["XCLR"] = "Regions", ["XCLW"] = "Water height", ["XCLL"] = "Light",
        ["REFR:DATA"] = "Where it stands", ["ACHR:DATA"] = "Where it stands", ["REFR:NAME"] = "Object used", ["ACHR:NAME"] = "Person used",
        ["NPC_:SNAM"] = "Factions", ["NPC_:ACBS"] = "Level and settings", ["NPC_:DNAM"] = "Skills and health", ["NPC_:AIDT"] = "Behaviour",
        ["NPC_:DOFT"] = "Outfit", ["NPC_:RNAM"] = "Race", ["NPC_:CNAM"] = "Class", ["NPC_:VTCK"] = "Voice", ["NPC_:TPLT"] = "Template",
        ["NPC_:PNAM"] = "Face parts", ["OTFT:INAM"] = "Clothes", ["FLST:LNAM"] = "Entries", ["BOOK:CNAM"] = "Book text",
        ["INFO:NAM1"] = "Spoken line", ["INFO:RNAM"] = "Player's line", ["PACK:PKDT"] = "AI settings", ["PACK:PSDT"] = "Hours",
        ["LAND:VHGT"] = "Ground height", ["LAND:ATXT"] = "Ground texture layers", ["LAND:BTXT"] = "Base ground texture",
        ["LAND:VTXT"] = "Ground texture strength", ["LAND:VCLR"] = "Ground color", ["QUST:CNAM"] = "Journal text",
        ["QUST:NNAM"] = "Objective text", ["QUST:INDX"] = "Stages", ["QUST:QSTA"] = "Objective targets", ["QUST:ALST"] = "Quest roles",
        ["QUST:ALLS"] = "Quest places", ["QUST:ALID"] = "Role names", ["MGEF:DNAM"] = "Effect text", ["WEAP:DATA"] = "Value, weight, damage",
        ["ARMO:DATA"] = "Value and weight", ["LLCT"] = "Number of entries", ["COCT"] = "Number of items", ["SPCT"] = "Number of spells",
        ["PRKZ"] = "Number of perks", ["KSIZ"] = "Number of keywords", ["CITC"] = "Number of conditions", ["XLRL"] = "Place marker",
        ["XALP"] = "See-through", ["XPRM"] = "Box around it", ["XRGD"] = "Pose", ["XPOD"] = "Portal", ["XLRT"] = "Kind of place marker",
        ["XEZN"] = "Enemy zone", ["XLIB"] = "Leveled object", ["XCNT"] = "How many", ["XRNK"] = "Owner's rank", ["XAPR"] = "Switched on by",
        ["XPWR"] = "Water shown in it", ["XLRM"] = "Room", ["OBND"] = "Size of the box around it", ["MODT"] = "File checks of the model",
        ["MODS"] = "Swapped textures", ["MO2S"] = "Swapped textures", ["MO3S"] = "Swapped textures", ["MO4S"] = "Swapped textures",
        ["MO5S"] = "Swapped textures", ["MHDT"] = "Height map", ["TVDT"] = "Map data", ["OFST"] = "Map data", ["XCMO"] = "Music",
        ["XCAS"] = "Sound of the place", ["XCCM"] = "Sky", ["XCIM"] = "Look of the picture", ["XCWT"] = "Water", ["XCLC"] = "Place on the map",
        ["ICON"] = "Picture", ["MICO"] = "Picture", ["DEST"] = "What happens when it breaks", ["SPIT"] = "Cost and casting",
        ["EFIT"] = "Strength of the effect", ["ENIT"] = "Value and use", ["LVLD"] = "Chance of nothing", ["LVLF"] = "How entries are picked",
        ["LVLG"] = "Chance setting", ["YNAM"] = "Pick-up sound", ["ZNAM"] = "Put-down sound", ["ETYP"] = "Worn on or held in",
        ["BIDS"] = "Block sound", ["BAMT"] = "Material when blocking", ["BOD2"] = "Kind and body slots", ["BODT"] = "Kind and body slots",
        ["EAMT"] = "Charge", ["CELL:DATA"] = "Settings", ["WRLD:DATA"] = "Settings", ["LTMP"] = "Light template",
        ["WEAP:DNAM"] = "Speed, reach and settings", ["WEAP:CNAM"] = "Made from", ["WEAP:INAM"] = "Impact", ["ARMO:TNAM"] = "Made from",
        ["ARMO:MODL"] = "Worn models", ["ARMO:RNAM"] = "Race", ["AMMO:DATA"] = "Damage, value and weight", ["MISC:DATA"] = "Value and weight",
        ["KEYM:DATA"] = "Value and weight", ["SLGM:DATA"] = "Value and weight", ["INGR:DATA"] = "Value and weight", ["ALCH:DATA"] = "Weight",
        ["BOOK:DATA"] = "Value, weight and what it teaches", ["CONT:DATA"] = "Weight and settings", ["LIGH:DATA"] = "Light",
        ["LIGH:FNAM"] = "Brightness", ["MGEF:DATA"] = "How the effect works", ["FACT:DATA"] = "Settings", ["FACT:CRVA"] = "Bounties",
        ["FACT:XNAM"] = "Relations with other factions", ["LGTM:DATA"] = "Light", ["DALC"] = "Light from each side",
        ["WTHR:NAM0"] = "Colors of the sky", ["WTHR:PNAM"] = "Colors of the clouds", ["WTHR:JNAM"] = "Thickness of the clouds",
        ["WTHR:FNAM"] = "Fog", ["WTHR:DATA"] = "Wind, sun and thunder", ["WTHR:IMSP"] = "Look of the picture", ["WTHR:SNAM"] = "Sounds",
        ["NPC_:QNAM"] = "Skin color", ["NPC_:NAM6"] = "Height", ["NPC_:NAM7"] = "Weight", ["NPC_:NAM8"] = "Loudness", ["NPC_:NAM9"] = "Face shape",
        ["NPC_:NAMA"] = "Face shape", ["NPC_:HCLF"] = "Hair color", ["NPC_:FTST"] = "Face texture", ["NPC_:WNAM"] = "Skin",
        ["NPC_:SOFT"] = "Sleeping clothes", ["NPC_:ZNAM"] = "Fighting style", ["NPC_:INAM"] = "Items when dead", ["NPC_:CRIF"] = "Crime faction",
        ["NPC_:DPLT"] = "Default schedules", ["NPC_:GNAM"] = "Gift list", ["NPC_:ATKR"] = "Attacks of race", ["NPC_:TINI"] = "Face paint",
        ["NPC_:TINC"] = "Face paint color", ["NPC_:TINV"] = "Face paint strength", ["NPC_:TIAS"] = "Face paint choice",
        ["PACK:PLDT"] = "Where", ["PACK:PTDA"] = "With what or whom", ["PACK:PKCU"] = "Built on schedule", ["PACK:CNAM"] = "Value",
        ["PACK:ANAM"] = "Kind of value", ["PACK:UNAM"] = "Number of the value", ["PACK:PNAM"] = "Step of the schedule", ["PACK:QNAM"] = "Quest",
        ["PACK:IDLA"] = "Idle moves", ["PACK:IDLC"] = "Number of idle moves", ["PACK:IDLF"] = "How idle moves are picked",
        ["PACK:IDLT"] = "Time between idle moves", ["PACK:TPIC"] = "Topic", ["PERK:DATA"] = "What the perk does", ["PERK:PRKE"] = "Kind of rule",
        ["PERK:PRKC"] = "Conditions are for", ["PERK:EPFT"] = "Kind of value", ["PERK:EPFD"] = "Value", ["PERK:PRKF"] = "End of a rule",
        ["PERK:NNAM"] = "Next rank", ["PERK:EPF2"] = "Button text", ["PERK:EPF3"] = "Button settings", ["LCTN:PNAM"] = "Lies in",
        ["LCTN:MNAM"] = "Map marker", ["LCTN:FNAM"] = "Crime faction", ["LCTN:NAM1"] = "Music", ["QUST:DNAM"] = "Settings",
        ["QUST:ALFR"] = "Person of a quest role", ["QUST:ALUA"] = "Person of a quest role", ["QUST:FNAM"] = "Settings",
        ["DIAL:PNAM"] = "Order", ["INFO:PNAM"] = "Follows line", ["INFO:ENAM"] = "Settings", ["INFO:TRDT"] = "Mood of the line",
        ["INFO:NAM2"] = "Notes for the actor", ["GMST:DATA"] = "Value", ["GLOB:FLTV"] = "Value", ["COBJ:CNAM"] = "Made item",
        ["LCTN:ACSR"] = "Special places in it", ["LCTN:LCSR"] = "Special places in it", ["LCTN:RCSR"] = "Special places taken out",
        ["LCTN:ACPR"] = "People who can be in it", ["LCTN:LCPR"] = "People who can be in it", ["LCTN:RCPR"] = "People taken out",
        ["LCTN:ACUN"] = "People of its own", ["LCTN:LCUN"] = "People of its own", ["LCTN:RCUN"] = "People of its own taken out",
        ["LCTN:ACEP"] = "What switches on and off in it", ["LCTN:LCEP"] = "What switches on and off in it", ["LCTN:ACID"] = "Objects off at the start",
        ["LCTN:LCID"] = "Objects off at the start", ["LCTN:ACEC"] = "Map squares of its people", ["LCTN:LCEC"] = "Map squares of its people",
        ["REFR:LNAM"] = "Light of the room", ["REFR:XRMR"] = "Linked rooms", ["REFR:XMBO"] = "Size of the room", ["REFR:XACT"] = "How it is used",
        ["REFR:ONAM"] = "Opens by default", ["IMGS:HNAM"] = "Brightness and glow", ["WTHR:HNAM"] = "Light through the fog",
        ["WTHR:NAM1"] = "Cloud layers switched off", ["WTHR:QNAM"] = "Speed of the clouds", ["WTHR:RNAM"] = "Speed of the clouds",
        ["WRLD:CNAM"] = "Climate", ["WRLD:PNAM"] = "What it takes from the larger world", ["AVIF:XNAM"] = "Place in the perk tree",
        ["AVIF:YNAM"] = "Place in the perk tree", ["AVIF:HNAM"] = "Place in the perk tree", ["AVIF:VNAM"] = "Place in the perk tree",
        ["AVIF:PNAM"] = "Perks of the tree", ["AVIF:FNAM"] = "Lines of the perk tree", ["AVIF:CNAM"] = "Lines of the perk tree",
        ["AVIF:INAM"] = "Number in the perk tree", ["AVIF:SNAM"] = "Skill of the perk tree", ["PACK:XNAM"] = "End of the inputs",
        ["PACK:BNAM"] = "Name of an input", ["PACK:FNAM"] = "Settings of a step", ["PACK:PKC2"] = "Input of a step", ["PACK:PRCB"] = "Order of the steps",
        ["DIAL:TIFC"] = "Number of lines", ["EFSH:DATA"] = "Look of the effect", ["WEAP:NAM9"] = "Draw sound", ["WEAP:NAM8"] = "Put-away sound",
        ["NAVI:NVPP"] = "Walking paths between places", ["NAVI:NVMI"] = "Walking paths between places",
        ["COBJ:BNAM"] = "Made at", ["COBJ:NAM1"] = "How many are made", ["WEAP:CRDT"] = "Critical hits", ["ARMO:DNAM"] = "Armor rating", ["CELL:LTMP"] = "Light template",
    };

    /// <summary>The field in plain words; a field without a name of its own shows its group, and unknown data says so.</summary>
    public static string Label(string type, string field)
    {
        var f = BaseField(field);
        if (Labels.TryGetValue(type + ":" + f, out var own) || Labels.TryGetValue(f, out own)) return own;
        var family = Family(type, f);
        return family == f ? $"Other data ({f})" : $"{char.ToUpperInvariant(family[0])}{family[1..]} ({f})";
    }

    // ---------------------------------------------------------------- cutting a record into fields

    private const string Coed = "COED";

    /// <summary>One plugin's version of a record, cut into fields; null when it cannot be read.</summary>
    public ClashVersion? Read(ClashLink link) =>
        source.Read(link) is { } r ? Read(link.Plugin, r.Sig, r.Flags, r.Body) : null;

    /// <summary>Cuts a record body (already unpacked) of plugin number plugin into fields.</summary>
    public ClashVersion Read(int plugin, uint sig, uint flags, byte[] body)
    {
        var v = new ClashVersion { Plugin = plugin, Sig = sig, Flags = flags };
        var type = v.Type;
        // the entry a following part (COED, EFIT, CTDA ...) belongs to
        List<ClashItem>? open = null;
        var openField = "";
        List<ClashItem> At(string field)
        {
            if (!v.Fields.TryGetValue(field, out var l)) v.Fields[field] = l = [];
            return l;
        }
        foreach (var (s, memory) in new EspRecord { Sig = sig, Body = body }.Subs())
        {
            var field = EspRecords.SigName(s);
            var d = memory.ToArray();
            if (field == "VMAD")
            {
                At(field).AddRange(Scripts(d, type == "QUST"));
                open = null;
                continue;
            }
            if (IsText(type, field))
            {
                At(field).Add(new ClashItem([], [], Text: Words(plugin, d)));
                open = null;
                continue;
            }
            ClearUnused(type, field, d);
            var known = Fids(sig, s, type, field, d);
            if (open != null && Joins(openField, field))
            {
                var part = open[^1];
                var from = part.Data.Length;
                open[^1] = part with
                {
                    Data = [.. part.Data, .. d],
                    Fids = known == null ? part.Fids : [.. part.Fids, .. known.Select(o => o + from)],
                    UnknownFrom = known == null ? Math.Min(part.UnknownFrom, from) : part.UnknownFrom,
                };
                continue;
            }
            if (field is "KWDA" or "XCLR" || type == "OTFT" && field == "INAM")
            {
                for (var i = 0; i + 4 <= d.Length; i += 4) At(field).Add(new ClashItem(d[i..(i + 4)], [0]));
                open = null;
                continue;
            }
            open = At(field);
            openField = field;
            open.Add(new ClashItem(d, known ?? [], known == null ? 0 : int.MaxValue, BytesFrom: BytesFrom(type, field)));
        }
        // a dry cell keeps a water height the game never uses
        if (type == "CELL" && v["DATA"] is { Count: > 0 } settings && settings[0].Data.Length > 0 && (settings[0].Data[0] & 0x02) == 0)
            v.Fields.Remove("XCLW");
        return v;
    }

    /// <summary>The ground grids: light normals and colors are bytes only, the height starts with one decimal.</summary>
    private static int BytesFrom(string type, string field) => (type, field) switch
    {
        ("LAND", "VNML") or ("LAND", "VCLR") => 0,
        ("LAND", "VHGT") => 4,
        _ => int.MaxValue,
    };

    /// <summary>True when a subrecord continues the entry before it: the owner of an item, the strength and conditions of an
    /// effect, the names inside a condition.</summary>
    private static bool Joins(string open, string field) => field switch
    {
        Coed => open is "LVLO" or "CNTO",
        "EFIT" or "CTDA" => open == "EFID",
        "CIS1" or "CIS2" => open is "EFID" or "CTDA",
        _ => false,
    };

    /// <summary>The FormID offsets of a subrecord, or null when its layout is not known.</summary>
    private static int[]? Fids(uint sig, uint sub, string type, string field, byte[] d) => (type, field) switch
    {
        // numbers only: a water height or a grid position must never be read as a FormID
        ("CELL", "XCLC") or ("CELL", "XCLW") => [],
        // a strength, never a FormID, whichever record the effect sits in
        (_, "EFIT") => [],
        // the names inside a condition
        (_, "CIS1") or (_, "CIS2") => [],
        _ => XfixFieldLayout.Fids(sig, sub, d),
    };

    /// <summary>Zeroes the bytes the game does not read: the editor leaves whatever was in memory there, so two copies of the
    /// same value differ in them.</summary>
    private static void ClearUnused(string type, string field, byte[] d)
    {
        void Clear(int from, int to)
        {
            for (var i = from; i < to && i < d.Length; i++) d[i] = 0;
        }
        switch (field)
        {
            case "CTDA": Clear(1, 4); Clear(10, 12); break;
            case "CRDT" when d.Length == 24: Clear(2, 4); Clear(9, 16); Clear(20, 24); break;
            case "XESP": Clear(5, 8); break;
            case "VTXT":
                for (var i = 0; i + 8 <= d.Length; i += 8) Clear(i + 2, i + 4);
                break;
            case "ATXT" or "BTXT": Clear(5, 6); break;
            case "VHGT": Clear(1093, 1096); break;
            case "DNAM" when type == "NPC_": Clear(42, 44); Clear(49, 52); break;
            case "AIDT": Clear(7, 8); break;
            case "XLOC": Clear(1, 4); Clear(9, 12); break;
            case "LVLO": Clear(2, 4); Clear(10, 12); break;
            case "SNAM" when type == "NPC_": Clear(5, 8); break;
            case "PRKR": Clear(5, 8); break;
            case "PSDT": Clear(5, 8); break;
            // besides unused bytes, one interrupt bit without a known meaning
            case "PKDT":
                Clear(7, 8);
                Clear(10, 12);
                if (d.Length > 9) d[9] &= 0xFE;
                break;
            // four "hide this quarter of the ground" bits, the rest is left over
            case "XCLC" when type == "CELL" && d.Length >= 12:
                d[8] &= 0x0F;
                Clear(9, 12);
                break;
        }
    }

    /// <summary>The words of a text field: looked up in the string files for a localized plugin.</summary>
    private string Words(int plugin, byte[] d)
    {
        if (d.Length != 4 || !source.Plugins[plugin].Localized) return Decode(d);
        var id = BinaryPrimitives.ReadUInt32LittleEndian(d);
        return source.Text(plugin, id) ?? $"(text {id:X} of {source.Plugins[plugin].Name} not found)";
    }

    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Zero-terminated text: UTF-8 where it is valid, else Windows-1252, so the same words compare equal whichever
    /// of the two a plugin was saved with.</summary>
    public static string Decode(ReadOnlySpan<byte> d)
    {
        var end = d.IndexOf((byte)0);
        if (end >= 0) d = d[..end];
        try { return Utf8.GetString(d); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(d); }
    }

    /// <summary>The name of the entry that holds what follows the scripts of a quest, a dialogue line or a scene: which piece
    /// of script runs at which stage.</summary>
    public const string ScriptLinks = "(quest and dialogue script links)";

    /// <summary>Script data (VMAD) as entries: one per script, one per filled property ("Script.Property") and one for the
    /// links after them. Data that does not read to its end becomes one raw entry, so a difference in it still shows.</summary>
    private static List<ClashItem> Scripts(byte[] d, bool quest)
    {
        var items = new List<ClashItem>();
        if (d.Length < 6) return items;
        var version = BinaryPrimitives.ReadInt16LittleEndian(d);
        var format = BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(2));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(4));
        var i = 6;
        for (var s = 0; s < count; s++)
        {
            var start = i;
            if (OneScript(d, version, format, ref i) is not { } script)
            {
                items.Add(new ClashItem(d[start..], [], 0, Name: "?"));
                return items;
            }
            items.AddRange(script);
        }
        if (i < d.Length)
        {
            // fragment names: the game ignores their case, and so does the comparison
            var aliases = quest ? AliasScripts(d, i) : null;
            var rest = d[i..(aliases?.From ?? d.Length)];
            for (var z = 0; z < rest.Length; z++)
                if (rest[z] is >= (byte)'A' and <= (byte)'Z') rest[z] += 32;
            items.Add(new ClashItem(rest, [], 0, Name: ScriptLinks));
            if (aliases != null) items.AddRange(aliases.Value.Items);
        }
        return items;
    }

    /// <summary>The scripts of a quest's roles, which stand behind its script links, and where they begin. Null when the data
    /// does not read to its end that way.</summary>
    private static (int From, List<ClashItem> Items)? AliasScripts(byte[] d, int at)
    {
        int U16() { at += 2; return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at - 2)); }
        void SkipText() { var n = U16(); at += n; }
        try
        {
            at++;
            var links = U16();
            SkipText();
            for (var k = 0; k < links; k++)
            {
                at += 9;
                SkipText();
                SkipText();
            }
            var from = at;
            var items = new List<ClashItem>();
            for (int k = 0, n = U16(); k < n; k++)
            {
                // the role itself is a link too: its number stands in the middle in both formats
                int role = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 2)), first = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 4));
                at += 8;
                int version = U16(), format = U16(), scripts = U16();
                for (var s = 0; s < scripts; s++)
                {
                    if (OneScript(d, version, format, ref at) is not { } script) return null;
                    items.AddRange(script.Select(x => x with { Name = $"role {(format == 1 ? first : role)}: {x.Name}" }));
                }
            }
            return at == d.Length ? (from, items) : null;
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static List<ClashItem>? OneScript(byte[] d, int version, int format, ref int i)
    {
        var at = i;
        bool Skip(long n)
        {
            if (n < 0 || at + n > d.Length) return false;
            at += (int)n;
            return true;
        }
        string? Text()
        {
            if (at + 2 > d.Length) return null;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at));
            var from = at + 2;
            return Skip(2 + n) ? Encoding.ASCII.GetString(d, from, n) : null;
        }
        long Count()
        {
            var from = at;
            return Skip(4) ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(from)) : -1;
        }
        var status = version >= 4 ? 1 : 0;
        if (Text() is not { } name || !Skip(status + 2)) return null;
        int properties = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at - 2));
        var items = new List<ClashItem> { new([0], [], Name: name) };
        for (var p = 0; p < properties; p++)
        {
            if (Text() is not { } property) return null;
            var start = at;
            if (!Skip(1 + status)) return null;
            var kind = d[start];
            var objects = new List<int>();
            // format 1: FormID, role, unused; format 2: unused, role, FormID
            bool Object()
            {
                objects.Add((format == 1 ? at : at + 4) - start);
                return Skip(8);
            }
            var ok = kind switch
            {
                0 => true,
                1 => Object(),
                2 => Text() != null,
                3 or 4 => Skip(4),
                5 => Skip(1),
                13 or 14 => Skip(4 * Math.Max(Count(), -1)),
                15 => Skip(Count()),
                11 or 12 => Entries(),
                _ => false,
            };
            bool Entries()
            {
                var n = Count();
                if (n < 0) return false;
                for (long e = 0; e < n; e++)
                    if (!(kind == 11 ? Object() : Text() != null)) return false;
                return true;
            }
            if (!ok) return null;
            var value = d[start..at];
            foreach (var o in objects)
            {
                // the game's own files write format 1 and the Creation Kit writes format 2: the same link is the same entry
                var link = format == 1 ? o : o - 4;
                if (format == 1)
                {
                    value.AsSpan(link, 4).CopyTo(value.AsSpan(link + 4));
                    d.AsSpan(start + link + 4, 2).CopyTo(value.AsSpan(link + 2));
                }
                value[link] = value[link + 1] = 0;
            }
            // so is a property from before version 4, which has no "edited" byte
            if (status == 1) value[1] = 0; else value = [value[0], 0, .. value[1..]];
            var fids = objects.Select(o => o + (format == 1 ? 4 : 0) + (1 - status)).ToArray();
            items.Add(new ClashItem(value, fids, Name: name + "." + property));
        }
        i = at;
        return items;
    }

    // ---------------------------------------------------------------- comparing

    private static uint Word(byte[] d, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(offset));

    /// <summary>Equal as decimals: -0 is 0, and a rounding difference of one part in 10,000 is none, up to 0.1: at the
    /// edge of the map an object moved by 15 units is a change too.</summary>
    private static bool Near(uint a, uint b)
    {
        if (a == b || ((a | b) & 0x7FFFFFFF) == 0) return true;
        float x = BitConverter.UInt32BitsToSingle(a), y = BitConverter.UInt32BitsToSingle(b);
        float ax = MathF.Abs(x), ay = MathF.Abs(y);
        return ax > 1e-6f && ay > 1e-6f && ax < 1e7f && ay < 1e7f && MathF.Abs(x - y) <= MathF.Min(0.1f, 1e-4f * MathF.Max(1, MathF.Max(ax, ay)));
    }

    /// <summary>One 4-byte word of plugin p against one of plugin q. fid: whether it is a FormID (null: not known, then it is
    /// equal when it is equal as a number or names the same record).</summary>
    public bool SameWord(int p, uint a, int q, uint b, bool? fid)
    {
        if (fid == true)
        {
            var x = source.Resolve(p, a);
            return x == source.Resolve(q, b) && (x != XfixLoadOrder.None || a == b);
        }
        if (Near(a, b)) return true;
        if (fid == false || (a & 0xFFFFFF) != (b & 0xFFFFFF)) return false;
        if (a >> 24 > source.Plugins[p].Masters.Length || b >> 24 > source.Plugins[q].Masters.Length) return false;
        var key = source.Resolve(p, a);
        return key != XfixLoadOrder.None && key == source.Resolve(q, b);
    }

    private bool SameWord(int p, ClashItem a, int q, ClashItem b, int offset)
    {
        uint x = Word(a.Data, offset), y = Word(b.Data, offset);
        return offset >= a.BytesFrom ? x == y : SameWord(p, x, q, y, a.IsFid(offset));
    }

    /// <summary>Where two values differ: the byte offsets of the 4-byte words that do, [<see cref="Whole"/>] when they can only
    /// be told apart as a whole, empty when they mean the same.</summary>
    public List<int> Diff(int p, ClashItem a, int q, ClashItem b)
    {
        if (a.Text != null || b.Text != null) return string.Equals(a.Text, b.Text, StringComparison.OrdinalIgnoreCase) ? [] : [Whole];
        if (!string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)) return [Whole];
        if (a.Name == null && a.Fids.Length == 0 && b.Fids.Length == 0 && IsPath(a.Data) && IsPath(b.Data))
            return NormalPath(a.Data) == NormalPath(b.Data) ? [] : [Whole];
        if (a.Data.Length != b.Data.Length) return [Whole];
        // FormIDs that do not sit on a 4-byte step (script properties, swapped textures): the bytes between them, then each one
        if (a.UnknownFrom == int.MaxValue && (a.Name != null || a.Fids.Any(o => o % 4 != 0))) return SamePieces(p, a, q, b) ? [] : [Whole];
        var differ = new List<int>();
        var i = 0;
        for (; i + 4 <= a.Data.Length; i += 4)
            if (!SameWord(p, a, q, b, i)) differ.Add(i);
        if (!a.Data.AsSpan(i).SequenceEqual(b.Data.AsSpan(i))) differ.Add(i);
        return differ;
    }

    public bool Same(int p, ClashItem a, int q, ClashItem b) => Diff(p, a, q, b).Count == 0;

    private bool SamePieces(int p, ClashItem a, int q, ClashItem b)
    {
        if (!a.Fids.SequenceEqual(b.Fids)) return false;
        var from = 0;
        foreach (var o in a.Fids)
        {
            if (!a.Data.AsSpan(from, o - from).SequenceEqual(b.Data.AsSpan(from, o - from))) return false;
            if (!SameWord(p, Word(a.Data, o), q, Word(b.Data, o), true)) return false;
            from = o + 4;
        }
        return a.Data.AsSpan(from).SequenceEqual(b.Data.AsSpan(from));
    }

    /// <summary>Printable text of six bytes or more with its closing zero: a file path.</summary>
    private static bool IsPath(byte[] d) => d.Length > 5 && d[^1] == 0 && !d.AsSpan(0, d.Length - 1).ContainsAnyExceptInRange((byte)32, (byte)126);

    private static string NormalPath(byte[] d)
    {
        var s = Encoding.ASCII.GetString(d).TrimEnd('\0').ToLowerInvariant().Replace('/', '\\').TrimStart('\\');
        return s.StartsWith(@"data\", StringComparison.Ordinal) ? s[5..] : s;
    }

    /// <summary>The entries of a that b does not have, wherever they stand; an entry that is there twice needs two.</summary>
    public List<ClashItem> Minus(int p, IReadOnlyList<ClashItem> a, int q, IReadOnlyList<ClashItem> b)
    {
        var used = new bool[b.Count];
        var missing = new List<ClashItem>();
        var next = 0;   // lists mostly keep their order: look first where the last match ended
        foreach (var item in a)
        {
            var hit = -1;
            for (var o = 0; o < b.Count && hit < 0; o++)
            {
                var i = (next + o) % b.Count;
                if (!used[i] && Same(p, item, q, b[i])) hit = i;
            }
            if (hit < 0) missing.Add(item);
            else
            {
                used[hit] = true;
                next = hit + 1;
            }
        }
        return missing;
    }

    /// <summary>The two versions hold the same values in this field, in any order.</summary>
    public bool SameField(ClashVersion a, ClashVersion b, string field)
    {
        if (field == StateField) return a.State == b.State;
        IReadOnlyList<ClashItem> x = a[field], y = b[field];
        return x.Count == y.Count && Minus(a.Plugin, x, b.Plugin, y).Count == 0;
    }

    /// <summary>The 4-byte word at offset of a field with one value; 0 when it is not there.</summary>
    public static uint WordAt(ClashVersion v, string field, int offset) =>
        v[field] is { Count: 1 } l && offset + 4 <= l[0].Data.Length ? Word(l[0].Data, offset) : 0;

    /// <summary>The two versions hold the same 4-byte word at offset of a field with one value (a tail of one to three bytes
    /// counts as a word). A version where the field is missing, there twice or of another length does not.</summary>
    public bool SameSpot(ClashVersion a, ClashVersion b, string field, int offset)
    {
        if (a[field] is not [var x] || b[field] is not [var y] || x.Data.Length != y.Data.Length || offset >= x.Data.Length) return false;
        if (offset + 4 > x.Data.Length) return x.Data.AsSpan(offset).SequenceEqual(y.Data.AsSpan(offset));
        return SameWord(a.Plugin, x, b.Plugin, y, offset);
    }

    /// <summary>Values to the last byte, in a form that stays the same when the load order moves: known FormIDs as record ids,
    /// the rest in hexadecimal. For a fingerprint, not for the page.</summary>
    public string Exact(int plugin, IEnumerable<ClashItem> items)
    {
        var text = new StringBuilder();
        foreach (var item in items)
        {
            text.Append('[').Append(item.Name).Append('=').Append(item.Text);
            var from = 0;
            foreach (var o in item.Fids.Order())
            {
                text.Append(Convert.ToHexString(item.Data, from, o - from)).Append('<').Append(ShowFid(plugin, Word(item.Data, o))).Append('>');
                from = o + 4;
            }
            text.Append(Convert.ToHexString(item.Data, from, item.Data.Length - from)).Append(']');
        }
        return text.ToString();
    }

    // ---------------------------------------------------------------- showing

    public static string ShowState(uint state) =>
        (state & EspRecord.FlagDeleted) != 0 ? "deleted" : (state & EspRecord.FlagInitiallyDisabled) != 0 ? "switched off" : "yes";

    /// <summary>The first eight values of a field in one line; "" when there is none.</summary>
    public string Show(ClashVersion v, string field) => Show(v.Plugin, v.Type, field, v[field]);

    public string Show(int plugin, string type, string field, IReadOnlyList<ClashItem> items)
    {
        if (field == "DATA" && type is "REFR" or "ACHR" && items is [{ Data.Length: 24 }]) return Place(items[0].Data);
        var s = string.Join(" | ", items.Take(8).Select(i => Show(plugin, type, field, i)));
        return items.Count > 8 ? $"{s} | and {items.Count - 8} more" : s;
    }

    private static string Num(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Place(byte[] d)
    {
        float At(int o) => BitConverter.UInt32BitsToSingle(Word(d, o));
        string Turn(int o) => Num(MathF.Round(At(o) * 180 / MathF.PI, 1) + 0f); // + 0: no "-0"
        return $"x {Num(At(0))}, y {Num(At(4))}, z {Num(At(8))}, turned {Turn(12)} / {Turn(16)} / {Turn(20)}";
    }

    private string Show(int plugin, string type, string field, ClashItem item)
    {
        if (item.Text is { } words) return words.Length > 70 ? words[..70] + "..." : words;
        if (item.Name is { } script)
        {
            if (item.Data.Length <= 1) return script;
            if (item.Fids.Length > 0) return $"{script} = {string.Join(", ", item.Fids.Take(4).Select(o => ShowRecord(plugin, Word(item.Data, o))))}";
            return item.UnknownFrom == 0 ? script : $"{script} = {PropertyValue(item.Data)}";
        }
        if (ClashWords.Show(type, field, item.Data, raw => ShowRecord(plugin, raw)) is { } said) return said;
        if (item.Fids.Length > 0)
        {
            var ids = string.Join(", ", item.Fids.Take(4).Select(o => ShowRecord(plugin, Word(item.Data, o))));
            return 4 * item.Fids.Length == item.Data.Length && item.Fids.Length <= 4 ? ids : $"{ids}, {ClashWords.Unreadable(item.Data)}";
        }
        if (IsPath(item.Data)) return Encoding.ASCII.GetString(item.Data).TrimEnd('\0');
        return item.Data.Length switch
        {
            1 => item.Data[0].ToString(CultureInfo.InvariantCulture),
            2 => BinaryPrimitives.ReadUInt16LittleEndian(item.Data).ToString(CultureInfo.InvariantCulture),
            4 => ShowNamed(plugin, Word(item.Data, 0), item.IsFid(0)),
            _ => ClashWords.Unreadable(item.Data),
        };
    }

    /// <summary>A script property without FormIDs: type byte, status byte, value.</summary>
    private static string PropertyValue(byte[] d) => d[0] switch
    {
        2 when d.Length >= 4 => "\"" + Encoding.ASCII.GetString(d, 4, d.Length - 4) + "\"",
        3 when d.Length >= 6 => ((int)Word(d, 2)).ToString(CultureInfo.InvariantCulture),
        4 when d.Length >= 6 => Num(BitConverter.UInt32BitsToSingle(Word(d, 2))),
        5 when d.Length >= 3 => d[2] != 0 ? "true" : "false",
        0 => "empty",
        > 10 when d.Length >= 6 => $"a list of {Word(d, 2):N0}",
        _ => ClashWords.Unreadable(d),
    };

    private string ShowFid(int plugin, uint raw)
    {
        var key = source.Resolve(plugin, raw);
        return raw == 0 ? "none" : key == XfixLoadOrder.None ? $"unknown {raw:X8}" : source.Id(key);
    }

    /// <summary>The player as an object in the world: the game makes it, no plugin holds a record of it.</summary>
    private const string Player = "000014:Skyrim.esm";

    /// <summary>What a placed object or person is, by the name of the record it was placed from. It has no name of its own.</summary>
    public string? PlacedName(ClashVersion v) =>
        v.Type is "REFR" or "ACHR" && v["NAME"] is { Count: > 0 } n && n[0].Data.Length == 4 && source.Resolve(v.Plugin, Word(n[0].Data, 0)) is var key && key != XfixLoadOrder.None
            ? source.Name(key) : null;

    /// <summary>ShowFid with the name of the record in front, where it has one. For the page only.</summary>
    private string ShowRecord(int plugin, uint raw)
    {
        var id = ShowFid(plugin, raw);
        if (id == Player) return $"the player ({id})";
        return raw != 0 && source.Resolve(plugin, raw) is var key && key != XfixLoadOrder.None && source.Name(key) is { Length: > 0 } name ? $"{name} ({id})" : id;
    }

    private string ShowNamed(int plugin, uint word, bool? fid) => fid == true ? ShowRecord(plugin, word) : ShowWord(plugin, word, fid);

    /// <summary>What the word at offset of a field with one value means, in words where the field has any.</summary>
    public string ShowSpot(ClashVersion v, string field, int offset)
    {
        var item = v[field][0];
        if (offset >= item.BytesFrom) return ShowWord(v, field, offset);
        return ClashWords.Spot(v.Type, field, item.Data, offset, raw => ShowRecord(v.Plugin, raw)) ?? ShowNamed(v.Plugin, WordAt(v, field, offset), item.IsFid(offset));
    }

    /// <summary>One word of a field with one value, as it stands.</summary>
    public string ShowWord(ClashVersion v, string field, int offset)
    {
        var item = v[field][0];
        if (offset < item.BytesFrom) return ShowWord(v.Plugin, WordAt(v, field, offset), item.IsFid(offset) ?? (OnlyNumbers(BaseField(field), offset) ? false : null));
        var bytes = item.Data.AsSpan(offset, Math.Min(4, item.Data.Length - offset)).ToArray();
        return string.Join(" ", bytes.Select(b => BaseField(field) == "VCLR" ? b : (int)(sbyte)b));
    }

    /// <summary>Fields that hold flags and numbers only, and a spell's settings before its perk: a value there is never shown as
    /// the record whose FormID it happens to equal.</summary>
    private static bool OnlyNumbers(string field, int offset) => field is "PKDT" or "TVDT" or "MHDT" || field == "SPIT" && offset < 32;

    /// <summary>One word of a value for the page: a record, a decimal or a whole number, whichever it is or looks like.</summary>
    public string ShowWord(int plugin, uint word, bool? fid)
    {
        if (fid == true) return ShowFid(plugin, word);
        var f = BitConverter.UInt32BitsToSingle(word);
        if (MathF.Abs(f) is > 1e-6f and < 1e8f) return Num(f);
        if (fid == null && word > 0x800 && word >> 24 <= source.Plugins[plugin].Masters.Length &&
            source.Resolve(plugin, word) is var key && key != XfixLoadOrder.None) return source.Id(key);
        return word.ToString(CultureInfo.InvariantCulture);
    }
}
