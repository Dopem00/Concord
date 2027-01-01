using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Concord.Core.Clash;

/// <summary>Turns the data of a field into words for the page: hours, conditions, effects, colors, light and weather settings.
/// Only for showing: what was compared, and the fingerprint of an answer, never pass through here. A value without words of its
/// own answers null. record: the text for a FormID as it stands in the plugin.</summary>
internal static class ClashWords
{
    private const int MostParts = 8;

    /// <summary>One value inside a field. Kind: f a decimal, i u h H b whole numbers (4, 4, 2, 2 and 1 byte, i and h signed),
    /// c a color, C hundredths, s body slots, r a record, a a value of a person, d a turn in radians, % a share, x bytes without a meaning here.
    /// Names: "=a/b/c" the words for 0, 1, 2; "~1 a/4 b" the names of single bits (hexadecimal).</summary>
    private readonly record struct Part(int At, int Size, string Name, char Kind, string Names);

    // ---------------------------------------------------------------- layouts: "name kind; name kind"

    private const string SixColors = "from the east c;from the west c;from the north c;from the south c;from above c;from below c";
    private const string CastType = "=constant/one cast/held", Delivery = "=on self/touch/aimed/at a person/at a place";

    private const string SpellCost = "cost u;settings u~1 fixed cost/20000 a start spell of the player/80000 its area ignores line of sight/100000 ignores resistance/200000 no absorbing;" +
        "kind u=spell/disease/power/lesser power/ability/poison/?/?/?/?/addiction/voice;charge time f;cast u" + CastType +
        ";aim u" + Delivery + ";cast duration f;range f;half cost with perk r";

    private const string NpcFlags = "settings u~1 female/2 essential/8 respawns/10 stats by level/20 unique/40 not seen by the stealth eye/" +
        "80 levels with the player/800 protected/4000 summonable/10000 does not bleed/80000 moves like the other sex/" +
        "100000 simple/20000000 ghost/80000000 cannot be hurt";

    private static readonly string[] Skills =
    [
        "One-handed", "Two-handed", "Archery", "Block", "Smithing", "Heavy armor", "Light armor", "Pickpocket", "Lockpicking", "Sneak",
        "Alchemy", "Speech", "Alteration", "Conjuration", "Destruction", "Illusion", "Restoration", "Enchanting",
    ];

    private static readonly string[] SkyColors =
    [
        "upper sky", "near fog", "cloud layer", "surroundings", "sunlight", "sun", "stars", "lower sky", "horizon", "effect light",
        "far clouds", "far clouds, surroundings", "far fog", "sky objects", "water", "sun glare", "moon glare",
    ];

    private static readonly string[] Times = ["sunrise", "day", "sunset", "night"];

    private static readonly Dictionary<string, Part[]> Layouts = BuildLayouts();

    private static Dictionary<string, Part[]> BuildLayouts()
    {
        var map = new Dictionary<string, Part[]>(StringComparer.Ordinal);
        void Add(string fields, string layout)
        {
            var parts = new List<Part>();
            var at = 0;
            foreach (var p in layout.Split(';'))
            {
                var cut = p.IndexOfAny(['=', '~']) is >= 0 and var c ? c : p.Length;
                var (names, space) = (p[cut..], p.LastIndexOf(' ', cut - 1));
                var kind = p[space + 1];
                var size = kind == 'x' ? int.Parse(p[(space + 2)..cut], CultureInfo.InvariantCulture) : kind is 'h' or 'H' ? 2 : kind == 'b' ? 1 : 4;
                if (kind != 'x') parts.Add(new Part(at, size, space < 0 ? "" : p[..space], kind, names));
                at += size;
            }
            foreach (var f in fields.Split(' ')) map[f] = [.. parts];
        }
        // placed objects
        Add("REFR:XLIG", "angle f;fade f;end distance f;shadow depth f;x4");
        Add("REFR:XRDS", "f");
        Add("REFR:XALP", "see-through b;target b");
        Add("REFR:XPRM", "half width f;half depth f;half height f;red %;green %;blue %;x4;shape u=none/box/sphere/portal box/line");
        Add("REFR:XNDP ACHR:XNDP", "path r;piece H;x2");
        Add("REFR:XESP ACHR:XESP", "r;with b~1 the opposite of it/2 a pop-in");
        Add("REFR:XLOC ACHR:XLOC", "level b;x3;key r;settings b~4 leveled");
        Add("REFR:XTEL", "door r;x f;y f;z f;turn d;turn d;turn d;alarm u=yes/no");
        // light and weather
        const string light = "ambient light c;main light c;near fog c;fog starts at f;fog ends at f;light turned i;light height i;" +
            "main light strength f;nothing drawn past f;fog power f;";
        Add("CELL:XCLL", light + SixColors + ";shine c;shine strength f;far fog c;thickest fog f;lights fade from f;lights fade to f;" +
            "from the template u~1 ambient light/2 main light/4 fog color/8 fog start/10 fog end/20 light direction/40 light strength/" +
            "80 draw distance/100 fog power/200 thickest fog/400 light fade");
        Add("LGTM:DATA", light + "x32;far fog c;thickest fog f;lights fade from f;lights fade to f;x4");
        Add("LGTM:DALC WTHR:DALC", SixColors + ";shine c;shine strength f");
        Add("WTHR:NAM0", string.Join(";", SkyColors.SelectMany(s => Times.Select(t => $"{s} at {t} c"))));
        Add("WTHR:PNAM", string.Join(";", Enumerable.Range(1, 32).SelectMany(n => Times.Select(t => $"cloud layer {n} at {t} c"))));
        Add("WTHR:JNAM", string.Join(";", Enumerable.Range(1, 32).SelectMany(n => Times.Select(t => $"cloud layer {n} at {t}, thickness f"))));
        Add("WTHR:FNAM", "fog by day from f;to f;fog by night from f;to f;day fog power f;night fog power f;thickest day fog f;thickest night fog f");
        Add("WTHR:DATA", "wind b;x2;change speed b;sun glare b;sun damage b;rain fades in b;rain fades out b;thunder from b;thunder to b;" +
            "thunder often b;kind b~1 pleasant/2 cloudy/4 rainy/8 snow;lightning red b;lightning green b;lightning blue b;" +
            "effect from b;effect to b;wind from b;wind spread b");
        Add("LIGH:DATA", "burns for i;reach u;color c;settings u~1 changes/2 can be carried/8 flickers/20 off by default/40 flickers slowly/80 pulses/100 pulses slowly/200 spot light/" +
            "400 spot light with shadow/800 half round light with shadow/1000 light with shadow all round;falloff f;angle f;near edge f;flicker period f;flicker strength f;flicker movement f;value u;weight f");
        // people
        Add("NPC_:ACBS", NpcFlags + ";magicka h;stamina h;level H;lowest level H;highest level H;speed H;liked h;" +
            "from the template H~1 looks/2 stats/4 factions/8 spells/10 behaviour/20 schedules/40 animations/80 name/100 items/200 scripts/" +
            "400 default schedules/800 attacks/1000 keywords;health h;bleeding out below H");
        Add("NPC_:AIDT", "b=peaceful/attacks enemies/attacks everyone but friends/attacks everyone;b=coward/cautious/average/brave/never flees;energy b;" +
            "crimes b=allows any crime/only violence against enemies/only theft/no crime;mood b=neutral/angry/afraid/happy/sad/surprised/puzzled/disgusted;" +
            "b=helps nobody/helps allies/helps friends and allies;keeps a distance b=no/yes;x1;warns at u;warns or attacks at u;attacks at u");
        Add("NPC_:DNAM", string.Join(";", Skills.Select(s => s + " b")) + ";" + string.Join(";", Skills.Select(s => s + " extra b")) +
            ";health H;magicka H;stamina H;x2;far model from f;far models b;x3");
        Add("NPC_:QNAM", "red %;green %;blue %");
        Add("NPC_:NAM6", "height f");
        Add("NPC_:NAM7", "weight f");
        Add("NPC_:SNAM", "r;rank b;x3");
        Add("NPC_:PRKR", "r;rank b;x3");
        Add("NPC_:CNTO CONT:CNTO COBJ:CNTO", "r;× i");
        Add("LVLI:LVLO LVLN:LVLO LVSP:LVLO", "from level H;x2;r;× H;x2");
        Add("LVLI:LVLD LVLN:LVLD LVSP:LVLD", "chance of nothing b");
        Add("LVLI:LVLF LVLN:LVLF LVSP:LVLF", "b~1 any level up to the player's/2 rolled for each/4 uses all/8 special loot");
        Add("FACT:CRVA", "arrests b=no/yes;attacks b=no/yes;murder H;assault H;trespass H;pickpocketing H;x2;stealing f;escape H;werewolf H");
        // things
        Add("WEAP:DATA", "value u;weight f;damage H");
        Add("WEAP:DNAM", "kind b=hand/sword/dagger/war axe/mace/greatsword/battleaxe/bow/staff/crossbow;x3;speed f;reach f;settings H~8 cannot be dropped/" +
            "80 not playable;x2;aim angle f;x4;hit chance b;attack b;shots b;x1;nearest f;farthest f;on hit u=the usual rules/only takes limbs/only bursts/no bursting or lost limbs;" +
            "more settings u;attack speed f;x4;left shake f;right shake f;shake time f;x12;skill a;x8;resisted by a;x4;stagger f");
        Add("WEAP:CRDT", "critical damage H;x2;chance f;only when it kills b=no/yes;x7;effect r;x4");
        Add("ARMO:DATA MISC:DATA KEYM:DATA SLGM:DATA INGR:DATA APPA:DATA", "value i;weight f");
        Add("ARMO:BOD2 ARMA:BOD2", "covers s;u=light armor/heavy armor/clothing");
        Add("ARMO:DNAM", "C");
        Add("AMMO:DATA", "flies as r;settings u;damage f;value u;weight f");
        Add("BOOK:DATA", "settings b;kind b;x2;teaches x4;value u;weight f");
        Add("CONT:DATA", "settings b~2 fills again;weight f");
        Add("ALCH:DATA", "weight f");
        Add("ALCH:ENIT", "value i;settings u~1 fixed value/2 food/20000 poison;addiction r;addiction chance f;sound r");
        Add("SPEL:SPIT SCRL:SPIT", SpellCost);
        Add("ENCH:ENIT", "cost i;settings u;cast u" + CastType + ";amount i;aim u" + Delivery + ";kind u;charge time f;built on r;only on r");
        Add("MGEF:DATA", "settings u;cost f;linked to r;skill a;resisted by a;x4;light r;fade f;hit look r;enchantment look r;skill level u;area u;" +
            "cast time f;fade curve f;fade time f;second share f;x4;changes a;flies as r;explosion r;cast u" + CastType + ";aim u" + Delivery +
            ";also changes a;cast look r;hit effect r;impact r;skill gain f;dual cast r;dual strength f;enchantment effect r;x8;hands r;image r;perk r;" +
            "loudness u=loud/normal/silent/very loud;AI value f;delay f");
        // schedules and idles
        Add("PACK:PKDT", "settings u~1 offers services/4 must finish/8 keeps speed at the goal/40 unlocks doors at the start/80 unlocks doors at the end/" +
            "200 goes on near the player/400 once a day/2000 own speed/20000 always sneaks/40000 may swim/100000 ignores combat/200000 no weapons/" +
            "800000 weapon drawn/8000000 no alarm;x1;interrupted by b=nothing/a spectacle/a body/a guard's warning/combat;speed b=walk/jog/run/fast walk;x1;" +
            "may H~1 greet the player/2 chat with others/4 watch fights/8 react to bodies/10 react to the player/20 comment on friendly fire/" +
            "40 warn who comes close/80 chat while idle/200 use the world;x2");
        Add("PACK:PKCU", "inputs u;template r;version u");
        Add("PACK:IDLT IDLM:IDLT", "every f");
        Add("PACK:IDLF IDLM:IDLF", "b~1 in order/4 only once");
        Add("LAND:ATXT", "r;in the b=bottom left/bottom right/top left/top right;x1;layer H");
        Add("LAND:BTXT", "r;in the b=bottom left/bottom right/top left/top right;x3");
        Add("NPC_:TINC", "c");
        Add("WTHR:IMSP WTHR:HNAM", string.Join(";", Times.Select(t => t + " r")));
        Add("WTHR:QNAM WTHR:RNAM", string.Join(";", Enumerable.Range(1, 32).Select(n => $"speed of cloud layer {n} b")));
        Add("REFR:XMBO", "half width f;half depth f;half height f");
        Add("REFR:XRMR", "linked rooms b;x3");
        Add("IMGS:HNAM", "eyes adapt in f;glow blur f;glow from f;glow strength f;glow taken from f;white f;sunlight f;sky f;eyes adapt by f");
        Add("WRLD:CNAM", "r");
        Add("PERK:DATA/5", "trait b=no/yes;level b;ranks b;playable b=no/yes;hidden b=no/yes");
        Add("PERK:DATA/8", "quest r;stage b;x3");
        Add("PERK:PRKE", "b=sets a quest stage/gives a spell/changes a rule;rank b;priority b");
        Add("PERK:EPFT", "b=no value/a number/two numbers/a leveled list/a spell with text/a spell/a text/a text");
        Add("PERK:PRKC", "for b=the owner/the weapon or first target/the target");
        Add("WRLD:DATA", "b~1 small world/2 no fast travel/8 no far water/10 no landscape/20 no sky/40 fixed size/80 no grass");
        Add("CELL:DATA/1", "b~1 indoors/2 has water/4 no fast travel/8 no far water/20 public/80 shows the sky");
        Add("CELL:DATA/2", "H~1 indoors/2 has water/4 no fast travel/8 no far water/20 public/80 shows the sky/100 sky light");
        return map;
    }

    private static Part[]? Layout(string type, string field, int length) =>
        Layouts.GetValueOrDefault($"{type}:{field}/{length}") ?? Layouts.GetValueOrDefault(type + ":" + field);

    // ---------------------------------------------------------------- a whole value

    public static string? Show(string type, string field, byte[] d, Func<uint, string> record)
    {
        if (d.Length == 0) return "set";
        switch (field)
        {
            case "PSDT" when d.Length == 12: return Hours(d);
            case "CTDA" when d.Length >= 32: return Condition(d, record);
            case "EFID": return Effect(d, record);
            case "PLDT" or "PLVD" when d.Length == 12: return Location(d, record);
            case "PTDA" when d.Length == 12: return Target(d, record);
            case "XCLW" when d.Length == 4: return WaterHeight(U(d, 0));
            case "OBND" when d.Length == 12:
                int Side(int o) => BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o));
                return $"{Side(6) - Side(0)} × {Side(8) - Side(2)} × {Side(10) - Side(4)} units";
            case "IDLA" when d.Length is > 0 and <= 32 && d.Length % 4 == 0:
                return string.Join(", ", Enumerable.Range(0, d.Length / 4).Select(n => record(U(d, 4 * n))));
            case "NAM1" when type == "WTHR" && d.Length == 4:
                return string.Join(", ", Enumerable.Range(0, 32).Where(b => (U(d, 0) >> b & 1) != 0).Select(b => b + 1)) is { Length: > 0 } off ? "layers " + off : "none";
            case "NVNM" when d.Length >= 24: return WalkingPath(d);
            case "VTXT": return Count(d.Length / 8, "point");
            case "LLCT" when d.Length == 1: return Entries(d[0]);
            case "LLCT" or "COCT" or "SPCT" or "PRKZ" or "CITC" or "KSIZ" or "XWCN" or "XWCS" or "IDLC" when d.Length is 1 or 4:
                return Entries(d.Length == 1 ? d[0] : U(d, 0));
            case "MODS" or "MO2S" or "MO3S" or "MO4S" or "MO5S" or "DMDS" when d.Length >= 4: return Count(U(d, 0), "texture") + " swapped";
            case "MODT" or "MO2T" or "MO3T" or "MO4T" or "MO5T" or "DMDT": return "file checks of the model";
            case "TVDT" or "MHDT" or "OFST" or "XCLR" when d.Length > 40: return "the editor's map data " + Mark(d);
            case "XRGD": return $"a pose of {Count(d.Length / 28, "body part")} {Mark(d)}";
            case "NAM9" when type == "NPC_": return "face shape " + Mark(d);
            case "PRKC" when d.Length == 1 && type != "PERK": return null;
            case "DATA" when type == "PERK" && d.Length == 3:
                return $"{Names(ClashNames.PerkEntryPoints, d[0]) ?? "rule " + d[0]}, " + (d[1] switch
                {
                    1 => "set", 2 => "added to", 3 => "multiplied", 4 => "a range added", 5 => "raised by a skill", 8 => "a list added",
                    9 => "a choice added", 10 => "a spell", 11 or 15 => "a text", _ => "changed",
                });
            case "ACPR" or "LCPR" or "RCPR" or "ACUN" or "LCUN" or "RCUN" or "ACSR" or "LCSR" or "RCSR" or "ACEC" or "LCEC" or "RCEC" or
                "ACID" or "LCID" or "ACEP" or "LCEP" when type == "LCTN":
                var size = field[2..] switch { "SR" => 16, "EC" or "ID" or "EP" => 0, _ => 12 };
                return size > 0 ? Entries((uint)(d.Length / size)) : "a list the editor builds " + Mark(d);
        }
        if (Layout(type, field, d.Length) is not { } parts) return null;
        var words = parts.Where(p => p.At + p.Size <= d.Length).Select(p => Value(p, d, record)).OfType<string>().Where(w => w != "").ToList();
        // the owner of an entry stands behind it
        if (field is "CNTO" or "LVLO" && d.Length >= (field == "CNTO" ? 20 : 24) && U(d, field == "CNTO" ? 8 : 12) is not 0 and var owner)
            words.Add("owned by " + record(owner));
        if (words.Count == 0) return "nothing set";
        return string.Join(", ", words.Take(MostParts)) + (words.Count > MostParts ? $" and {words.Count - MostParts} more" : "");
    }

    /// <summary>The words for the four bytes at offset, or null when the field has no layout here.</summary>
    public static string? Spot(string type, string field, byte[] d, int offset, Func<uint, string> record)
    {
        switch (field)
        {
            // a part of an hour or of a condition says nothing by itself
            case "PSDT" or "PLDT" or "PLVD" or "PTDA" when d.Length == 12: return Show(type, field, d, record);
            case "XCLW" or "NVNM" or "TVDT" or "MHDT" or "OFST" or "XRGD" or "OBND" or "MODS" or "MO2S" or "MO3S" or "MO4S" or "MO5S" or "NAM9":
                return Show(type, field, d, record);
        }
        if (Layout(type, field, d.Length) is not { } parts) return null;
        var words = parts.Where(p => p.At < offset + 4 && p.At + p.Size > offset && p.At + p.Size <= d.Length)
            .Select(p => Value(p, d, record)).OfType<string>().ToList();
        return words.Count == 0 ? null : string.Join(", ", words.Where(w => w != "")) is { Length: > 0 } said ? said : "nothing set";
    }

    /// <summary>A part in words, "" for a bit field with no named bit set and a record or value that is none.</summary>
    private static string? Value(Part p, byte[] d, Func<uint, string> record)
    {
        long n = p.Kind switch
        {
            'b' => d[p.At],
            'h' => BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(p.At)),
            'H' => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p.At)),
            'i' or 'a' => (int)U(d, p.At),
            _ => U(d, p.At),
        };
        string With(string value) => p.Name == "" ? value : p.Name == "×" ? "×" + value : $"{p.Name} {value}";
        if (p.Names.StartsWith('~'))
        {
            var known = p.Names[1..].Split('/').Select(b => b.Split(' ', 2)).Where(b => (n & Convert.ToInt64(b[0], 16)) != 0).Select(b => b[1]).ToList();
            return known.Count == 0 ? "" : With(string.Join(" + ", known));
        }
        if (p.Names.StartsWith('=')) return With(p.Names[1..].Split('/') is var names && n < names.Length && names[n] != "?" ? names[n] : "no. " + n);
        // a level that follows the player's is stored in thousandths
        if (p is { Name: "level", Kind: 'H' } && (U(d, 0) & 0x80) != 0) return $"level ×{Num(n / 1000f)} of the player's";
        return p.Kind switch
        {
            'C' => With(Num((int)n / 100f)),
            's' => With(string.Join(" + ", Enumerable.Range(0, 32).Where(b => (n >> b & 1) != 0).Select(b => 30 + b)) is { Length: > 0 } slots ? slots : "nothing"),
            'c' => With(Color(d, p.At)),
            'r' => n == 0 ? p.Name == "" ? "none" : "" : With(record((uint)n)),
            'a' => n == -1 ? "" : With(Person((int)n)),
            'f' => With(Num(F(d, p.At))),
            'd' => With(Num(MathF.Round(F(d, p.At) * 180 / MathF.PI, 1)) + "°"),
            '%' => With(Num(MathF.Round(F(d, p.At) * 100)) + "%"),
            _ => With(n.ToString(CultureInfo.InvariantCulture)),
        };
    }

    // ---------------------------------------------------------------- values with rules of their own

    private static readonly string[] Months =
    [
        "Morning Star", "Sun's Dawn", "First Seed", "Rain's Hand", "Second Seed", "Mid Year", "Sun's Height", "Last Seed", "Hearthfire",
        "Frostfall", "Sun's Dusk", "Evening Star",
    ];

    private static readonly string[] Days =
    [
        "Sundas", "Morndas", "Tirdas", "Middas", "Turdas", "Fredas", "Loredas", "Morndas to Fredas", "Loredas and Sundas",
        "Morndas, Middas and Fredas", "Tirdas and Turdas",
    ];

    private static string Hours(byte[] d)
    {
        var (month, day, date, hour, minute, length) = ((sbyte)d[0], (sbyte)d[1], d[2], (sbyte)d[3], (sbyte)d[4], (int)U(d, 8));
        string Clock(int minutes) => $"{minutes / 60 % 24:00}:{minutes % 60:00}";
        var start = Math.Max((int)hour, 0) * 60 + Math.Clamp((int)minute, 0, 59);
        var text = hour < 0 ? length > 0 ? $"any time, for {Long(length)}" : "any time"
            : length is <= 0 or >= 1440 ? "from " + Clock(start) + (length >= 1440 ? ", all day" : "")
            : $"{Clock(start)} to {Clock(start + length)}";
        if (day >= 0 && day < Days.Length) text += ", on " + Days[day];
        if (date > 0) text += ", on day " + date;
        if (month >= 0 && month < Months.Length) text += ", in " + Months[month];
        return text;
    }

    private static string Long(int minutes) => minutes % 60 == 0 ? Count(minutes / 60, "hour") : minutes < 60 ? Count(minutes, "minute")
        : $"{Count(minutes / 60, "hour")} {Count(minutes % 60, "minute")}";

    private static readonly Dictionary<string, string> Asked = new(StringComparer.Ordinal)
    {
        ["GetIsID"] = "is", ["GetInFaction"] = "is in faction", ["GetIsRace"] = "is of race", ["GetIsSex"] = "is", ["GetIsClass"] = "is of class",
        ["GetIsVoiceType"] = "has the voice", ["GetStage"] = "stage of quest", ["GetStageDone"] = "quest stage done:",
        ["GetQuestRunning"] = "quest is running:", ["GetQuestCompleted"] = "quest is finished:", ["GetVMQuestVariable"] = "a value of quest",
        ["GetVMScriptVariable"] = "a script value of", ["GetFactionRank"] = "rank in", ["GetGlobalValue"] = "setting", ["GetInCell"] = "is in",
        ["GetInCurrentLoc"] = "is at", ["GetInWorldspace"] = "is in", ["GetActorValue"] = "", ["GetBaseActorValue"] = "base",
        ["GetActorValuePercent"] = "share of", ["GetPermanentActorValue"] = "lasting", ["HasKeyword"] = "has the keyword",
        ["LocationHasKeyword"] = "the place has the keyword", ["GetRandomPercent"] = "a random number (0 to 99)", ["GetCurrentTime"] = "hour of the day",
        ["GetDead"] = "is dead", ["GetDisabled"] = "is switched off", ["GetLevel"] = "level", ["GetSleeping"] = "sleeps", ["GetSitting"] = "sits",
        ["GetRelationshipRank"] = "relationship with", ["GetEquipped"] = "wears or holds", ["GetItemCount"] = "carries", ["GetDistance"] = "distance to",
        ["IsInCombat"] = "is fighting", ["GetCombatState"] = "combat state", ["IsSneaking"] = "is sneaking", ["HasPerk"] = "has the perk",
        ["HasSpell"] = "has the spell", ["HasMagicEffect"] = "is under the effect", ["GetIsAliasRef"] = "has quest role", ["IsTrespassing"] = "is trespassing",
        ["GetPlayerTeammate"] = "follows the player", ["GetTalkedToPC"] = "has talked to the player", ["IsGuard"] = "is a guard",
        ["IsPlayerInRegion"] = "the player is in region", ["GetIsReference"] = "is exactly", ["IsInList"] = "is in the list",
        ["GetIsCurrentPackage"] = "follows the schedule", ["GetIsCurrentWeather"] = "the weather is", ["IsScenePlaying"] = "the scene is playing:",
        ["GetHealthPercentage"] = "health share", ["GetDeadCount"] = "number killed of", ["IsWeaponOut"] = "weapon drawn", ["GetDayOfWeek"] = "day of the week",
    };

    /// <summary>The conditions that answer yes or no; all others answer with a number.</summary>
    private static readonly Regex YesNo = new(
        "^(Is|Has|Same|GetIs|GetIn(?!vent)|GetPCIs|GetPCIn|GetShould|GetTalkedToPC|GetWithin|GetIgnore|GetPCExpelled$|GetPCFaction|GetPCEnemy|EPMagic_|EPTempering|EPModSkill|EPAlchemy)"
        + "|HasKeyword$|HasRefType$|HasCastingPerk$|IsLocation$|Cleared$"
        + "|^(GetWantBlocking|GetLocked|GetLineOfSight|GetDisabled|MenuMode|GetDisease|GetDetected|GetDead|GetQuestRunning|GetQuestCompleted|GetStageDone"
        + "|GetAlarmed|GetAttacked|GetPlayerControlsDisabled|GetEquipped|GetEquippedShout|GetDestroyed|GetDefaultOpen|GetUnconscious|GetRestrained"
        + "|GetOffersServicesNow|GetFriendHit|GetIdleDoneOnce|GetNoRumors|GetHasNote|Exists|DoesNotExist|GetPlayerTeammate|GetMapMarkerVisible|PlayerKnows"
        + "|GetBribeSuccess|GetNoBleedoutRecovery|ShouldAttackKill|EffectWasDualCast)$", RegexOptions.CultureInvariant);

    private static string QuestRole(uint number) => number == uint.MaxValue ? "a quest role" : "quest role " + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>One condition: "is in faction X", "not: is dead", "stage of quest X is at least 20".</summary>
    private static string Condition(byte[] d, Func<uint, string> record)
    {
        int asks = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8));
        var entry = Entry(ClashNames.Conditions, asks).Split(':');
        var (name, kinds) = (entry[0] == "" ? "condition " + asks : entry[0], entry.Length > 1 ? entry[1] : "");
        var words = Asked.GetValueOrDefault(name) ?? Plain(name.StartsWith("Get", StringComparison.Ordinal) && name.Length > 3 ? name[3..] : name);
        for (var i = 0; i < kinds.Length && i < 2; i++)
        {
            var v = U(d, 12 + 4 * i);
            var value = kinds[i] switch
            {
                'R' => record(v),
                'A' => Person((int)v),
                'S' => v == 0 ? "male" : "female",
                'X' => v is 'X' or 'Y' or 'Z' ? ((char)v).ToString() : v.ToString(CultureInfo.InvariantCulture),
                'N' => v.ToString(CultureInfo.InvariantCulture),
                'T' => v switch { 0 => "left hand", 1 => "right hand", 2 => "voice", _ => "other" },
                _ => "",
            };
            if (value != "") words += (i == 1 ? ", " : " ") + value;
        }
        words = words.Trim();
        var (how, global, limit) = (d[0] >> 5, (d[0] & 0x04) != 0, F(d, 4));
        var who = U(d, 20) switch { 0 => "", 1 => "the target: ", 2 => record(U(d, 24)) + ": ", 3 => "the enemy: ", 4 => "a linked object: ", 5 => QuestRole(U(d, 28)) + ": ", 6 => "from the schedule: ", 7 => "from the event: ", _ => "another: " };
        if ((d[0] & 0x10) != 0) who = "asked the other way round: " + who;
        var or = (d[0] & 0x01) != 0 ? " (or the next)" : "";
        // "is 1" and "is not 0" are the same only for a yes or no: a level, a stage and a count keep their number
        var (yesNo, noneIsNo) = (YesNo.IsMatch(name), name is "GetSleeping" or "GetSitting" or "GetItemCount");
        if (!global && ((how, limit) is (1, 0) && (yesNo || noneIsNo) || (how, limit) is (0, 1) && yesNo)) return who + words + or;
        if (!global && ((how, limit) is (0, 0) && (yesNo || noneIsNo) || (how, limit) is (1, 1) && yesNo)) return who + "not: " + words + or;
        var than = how switch { 0 => "is", 1 => "is not", 2 => "is over", 3 => "is at least", 4 => "is under", 5 => "is at most", _ => "against" };
        return $"{who}{words} {than} {(global ? record(U(d, 4)) : Num(limit))}{or}";
    }

    /// <summary>An effect with its strength, and the conditions that follow it.</summary>
    private static string? Effect(byte[] d, Func<uint, string> record)
    {
        if (d.Length < 4) return null;
        var text = record(U(d, 0));
        if (d.Length < 16) return text;
        if (F(d, 4) != 0) text += ", strength " + Num(F(d, 4));
        if (U(d, 8) != 0) text += $", area {U(d, 8)}";
        if (U(d, 12) != 0) text += $", {Count(U(d, 12), "second")}";
        // the names inside a condition make the rest uneven: then the count is a guess, so it is left out
        if (d.Length > 16) text += (d.Length - 16) % 32 != 0 ? ", with conditions" : d.Length == 48 ? $", if {Condition(d[16..], record)}" : $", {(d.Length - 16) / 32} conditions";
        return text;
    }

    private static string Location(byte[] d, Func<uint, string> record)
    {
        var (value, radius) = (U(d, 4), (int)U(d, 8));
        var text = U(d, 0) switch
        {
            0 => "near " + record(value), 1 => "in " + record(value), 2 => "near where the schedule starts", 3 => "near the place set in the editor",
            4 => "near any " + record(value), 5 => "near any " + Thing(value), 6 => value == 0 ? "near the linked object" : "near the object linked by " + record(value),
            7 => "at the place of the schedule", 8 => $"near quest role {value}", 9 => $"at quest place {value}", 12 => "where they are", _ => "at a place",
        };
        return radius > 0 ? $"{text}, within {radius}" : text;
    }

    private static string Target(byte[] d, Func<uint, string> record)
    {
        var value = U(d, 4);
        return U(d, 0) switch
        {
            0 => record(value), 1 => "any " + record(value), 2 => "any " + Thing(value),
            3 => value == 0 ? "the linked object" : "the object linked by " + record(value), 4 => $"quest role {value}", 6 => "themselves", _ => "another target",
        };
    }

    private static readonly string[] Things =
    [
        "thing", "switch", "armor", "book", "clothing", "container", "door", "ingredient", "light", "odd item", "plant", "furniture", "weapon",
        "ammunition", "person", "creature", "key", "potion", "food", "armor or weapon", "wearable", "ranged weapon", "melee weapon", "no weapon",
        "spell", "spell at a target", "touch spell", "spell on self", "person or creature",
    ];

    private static string Thing(uint n) => n < Things.Length ? Things[n] : "thing";

    /// <summary>The editor writes a number no water can have for "the height of the world around it".</summary>
    private static string WaterHeight(uint raw)
    {
        var f = BitConverter.UInt32BitsToSingle(raw);
        return raw is 0x7F7FFFFF or 0x4F7FFFC9 || !float.IsFinite(f) || f > 1e8f ? "as in the world around it" : f < -1e8f ? "no water" : Num(f);
    }

    private static string WalkingPath(byte[] d)
    {
        long points = U(d, 16), at = 20 + 12 * points;
        if (at + 4 > d.Length) return "a walking path " + Mark(d);
        return $"{Count(points, "point")}, {Count(U(d, (int)at), "triangle")} {Mark(d)}";
    }

    // ---------------------------------------------------------------- small words

    /// <summary>Data nobody can read, with a mark by which two of them can be told apart.</summary>
    public static string Unreadable(ReadOnlySpan<byte> d) => $"{Count(d.Length, "byte")} of data without words {Mark(d)}";

    /// <summary>Four characters that differ when the data differs.</summary>
    private static string Mark(ReadOnlySpan<byte> d)
    {
        Span<byte> hash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(d, hash);
        return $"(version {Convert.ToHexString(hash[..2])})";
    }

    private static string Count(long n, string what) => $"{n:N0} {what}{(n == 1 ? "" : "s")}";
    private static string Entries(uint n) => n == 1 ? "1 entry" : $"{n:N0} entries";
    private static string Person(int n) => Names(ClashNames.ActorValues, n) ?? "value " + n;

    /// <summary>"GetIsID:R" for 72, "" when the number has no name.</summary>
    private static string Entry(string list, int n)
    {
        var key = n.ToString(CultureInfo.InvariantCulture) + ":";
        var at = list.StartsWith(key, StringComparison.Ordinal) ? 0 : list.IndexOf(" " + key, StringComparison.Ordinal) is >= 0 and var i ? i + 1 : -1;
        if (at < 0) return "";
        at += key.Length;
        return list.IndexOf(' ', at) is >= 0 and var end ? list[at..end] : list[at..];
    }

    private static string? Names(string list, int n) => Entry(list, n) is { Length: > 0 } name ? Plain(name) : null;

    /// <summary>"IsPlayerInRegion" -> "is player in region".</summary>
    private static string Plain(string name)
    {
        var s = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var newWord = i > 0 && char.IsUpper(name[i]) && (!char.IsUpper(name[i - 1]) || i + 1 < name.Length && char.IsLower(name[i + 1]));
            if (newWord) s.Append(' ');
            var acronym = char.IsUpper(name[i]) && (i + 1 < name.Length && char.IsUpper(name[i + 1]) || i > 0 && char.IsUpper(name[i - 1]) && !newWord);
            s.Append(name[i] == '_' ? ' ' : acronym ? name[i] : char.ToLowerInvariant(name[i]));
        }
        return s.ToString();
    }

    private static string Color(byte[] d, int at) => $"red {d[at]} green {d[at + 1]} blue {d[at + 2]}";
    private static string Num(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);
    private static uint U(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));
    private static float F(byte[] d, int at) => BitConverter.UInt32BitsToSingle(U(d, at));
}
