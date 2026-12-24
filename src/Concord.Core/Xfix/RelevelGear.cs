using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>The options of Duke's Relevel Gear 1.0, same names, same defaults, except DryRun: Concord's default is a
/// preview (Duke's is False). Levels in the tables are final levels; LevelScale stretches or squashes the whole curve
/// (0.5 = Daedric around 38) and RoundUpTo rounds every scaled level up to a multiple (1 = off).</summary>
public sealed class RelevelSettings
{
    public double LevelScale { get; set; } = 1.0;
    public int RoundUpTo { get; set; } = 1;
    /// <summary>UESP: enchanted versions appear one level later.</summary>
    public int EnchantedOffset { get; set; } = 1;
    /// <summary>Set weight / value / damage / armor rating to the UESP base values of the material and type.</summary>
    public bool AdjustItemStats { get; set; } = true;
    /// <summary>Entries that point at a sub-list get the lowest level found inside it.</summary>
    public bool AdjustSublistEntries { get; set; } = true;
    /// <summary>"Use All" lists are NPC kits: left alone.</summary>
    public bool SkipUseAllLists { get; set; } = true;
    /// <summary>Lists whose EditorID contains one of these ';'-separated words are left alone (Duke's
    /// SKIP_LIST_EDITORID_CONTAINS, e.g. "Boss;Unique").</summary>
    public string SkipListWords { get; set; } = "";
    /// <summary>Lists made only of versions of one named item (Nightingale Blade 1-5) or only of uniques are left alone.</summary>
    public bool SkipTieredUniqueLists { get; set; } = true;
    /// <summary>An unknown "...Material..." keyword stops the run: nothing is planned, "Needs Classification" is written.</summary>
    public bool HaltOnUnknownMaterial { get; set; } = true;
    /// <summary>Gear with no material keyword stops the run too (False = it is left alone).</summary>
    public bool HaltOnNoMaterial { get; set; }
    /// <summary>True = a preview only (the log and the plan); False = the houseCARL edit manifest is written as well.
    /// Nothing is ever written into a plugin by this port.</summary>
    public bool DryRun { get; set; } = true;
    /// <summary>Named / owned / artifact items (ledger code -2) are taken out of random lists; boss lists keep them.</summary>
    public bool RemoveUniquesFromLists { get; set; } = true;
    public string BossListWords { get; set; } = "boss;unique;dragonpriest;dragon priest";
    public int SublistDepth { get; set; } = 8;
    /// <summary>Duke's Material Level Ledger: "plugin:objectid" (lower-case plugin, 6 hex digits) -> code. code &gt; 0 =
    /// level, 0 = never-random material (left alone), -1 = left alone, -2 = named/owned/artifact item.</summary>
    public Dictionary<string, int>? Ledger { get; set; }
    /// <summary>Duke's UserClassifications: keyword EditorID -> group (W / A), "#&lt;level&gt;" for an own level (WL / AL),
    /// "IGNORE" or "SKIP".</summary>
    public Dictionary<string, string> UserWeapon { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> UserArmor { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A ledger file: one "plugin:objectid=code" per line.</summary>
    public static Dictionary<string, int> ReadLedger(string path)
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.IndexOf('=');
            if (p > 0 && int.TryParse(line[(p + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)) d[line[..p].Trim()] = c;
        }
        return d;
    }
}

/// <summary>A weapon or armor (the winning version). Third = weapon damage, or armor rating x100 (ARMO DNAM). ArmorType:
/// 0 light, 1 heavy, 2 clothing, -1 none. AnimType: WEAP DNAM animation type (1 sword ... 7 bow, 9 crossbow).</summary>
public sealed record RgItem(ulong Key, string Sig, string EditorId, string Name, IReadOnlyList<string> Keywords, bool Enchanted,
    int ArmorType, uint FirstPersonFlags, int AnimType, float Weight, int Value, int Third, string Plugin, string LedgerKey = "");

public sealed record RgEntry(int Level, ulong Ref, int Count, bool HasExtra = false);

/// <summary>A leveled item list (the winning version). Flags: LVLF (1 all levels, 2 each item, 4 use all).</summary>
public sealed record RgList(ulong Key, string EditorId, byte Flags, IReadOnlyList<RgEntry> Entries, string Plugin);

/// <summary>What Relevel Gear reads: winning WEAP / ARMO / LVLI records and how to name a key (lo.FormKey for plugins).
/// Other: keys known to be some other record type (a MISC in a list); a key in none of the three is treated the same.</summary>
public sealed class RelevelModel
{
    public Dictionary<ulong, RgItem> Items { get; } = [];
    public Dictionary<ulong, RgList> Lists { get; } = [];
    public Func<ulong, string> FormKey { get; init; } = k => k.ToString("X8");
    public Func<ulong, string> HouseCarlId { get; init; } = k => k.ToString("X8");
    /// <summary>Plugin name -> its master names plus itself (for splitting the edit manifest by masters).</summary>
    public Func<string, IReadOnlyCollection<string>> Masters { get; init; } = p => [p];
    public List<string> Unreadable { get; } = [];
}

public sealed record RgLevelChange(ulong List, string ListEditorId, string Plugin, int Index, ulong Item, string ItemLabel, int From, int To, string Change);

public sealed record RgStatChange(ulong Item, string Sig, string Label, string Plugin, string Group, string Type,
    float WeightFrom, float WeightTo, int ValueFrom, int ValueTo, int ThirdFrom, int ThirdTo);

public sealed record RgUnknown(string Sig, string Keyword, int Count, List<string> Samples);

public sealed class RelevelResult
{
    public int ListsChecked, ListsSkipped, ListsChanged, ItemsChecked;
    public bool Halted;
    public List<RgLevelChange> Changes { get; } = [];
    public List<RgStatChange> Stats { get; } = [];
    public List<RgUnknown> Unknown { get; } = [];
    public List<string> NoMaterial { get; } = [];
    public List<(ulong List, string EditorId, string Reason)> Skipped { get; } = [];
    /// <summary>Lists whose new levels change the entry order but that carry entry extra data (COED): their levels are set
    /// in place and the list needs sorting by level by hand (xEdit sorts on save).</summary>
    public List<ulong> NeedsSort { get; } = [];
    public int Removed => Changes.Count(c => c.Change == "remove");
}

/// <summary>Port of Duke's Relevel Gear 1.0 (nicktheduke, Sloppy xEdit Utility Package; material tiers and item stats from
/// UESP Skyrim:Weapons and Skyrim:Armor). OPT-IN ONLY: it changes game balance (the level every weapon and armor shows up at
/// in leveled lists, and optionally their stats), so Concord never runs it by default and the command refuses without
/// --opt-in-relevel. Read from the plugin files: winning leveled item lists, the weapons and armor in them, classified by
/// material keyword (name overrides first, helper keywords and names as fallbacks). Pass 1 finds unknown materials (and
/// stops, writing "Needs Classification", when HaltOnUnknownMaterial); pass 2 plans each entry's new level and each item's
/// UESP stats. The output is a preview and, without DryRun, a houseCARL edit manifest for a NEW patch plugin; no plugin is
/// edited. Sloppy xEdit Loot Patcher does the same job another way: use one, not both.</summary>
public static class RelevelGear
{
    public const string Port = "relevel", PatchBase = "Concord - Relevel Gear Patch";
    public const string Credit = "Method from nicktheduke's Sloppy xEdit Utility Package (Relevel Gear 1.0), nexusmods.com/skyrimspecialedition/mods/197466; " +
                                 "material tiers and item stats from UESP (en.uesp.net Skyrim:Weapons and Skyrim:Armor); xEdit by ElminsterAU and the xEdit team.";
    public const string Alternative = "Sloppy xEdit Loot Patcher does the same job another way: use one, not both.";
    public const string Refusal =
        "Relevel Gear is opt-in only and was not run. It changes game balance: the level at which every weapon and armor " +
        "shows up in leveled lists (and, by default, their weight, value, damage and armor rating). Concord never runs it by " +
        "default. If you really want the preview, run it again with --opt-in-relevel (it still only writes a plan; no plugin " +
        "is edited). " + Alternative;

    // ---------------- tables (UESP via Duke's BuildTables) ----------------

    /// <summary>Weapon group -> final level (-1 = N/A on UESP, not in leveled lists).</summary>
    public static readonly Dictionary<string, int> WeaponLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Iron"] = 1, ["Wood"] = 1, ["Draugr"] = 1, ["Forsworn"] = 1,
        ["Steel"] = 10, ["DraugrHoned"] = 10, ["Imperial"] = 10,
        ["Orcish"] = 20, ["Dwarven"] = 25, ["Elven"] = 30, ["Falmer"] = 30,
        ["Dawnguard"] = 40, ["Nordic"] = 45, ["Glass"] = 60, ["Ebony"] = 65,
        ["Stalhrim"] = 65, ["Daedric"] = 75,
        ["Silver"] = -1, ["Dragonbone"] = -1, ["NordHero"] = -1, ["Skyforge"] = -1,
        // Creation Club and mod materials
        ["Saxhleel"] = 10, ["Bonemold"] = 20, ["Golden"] = 45, ["OldBlood"] = 45,
        ["Dark"] = 55, ["Amber"] = 75, ["Madness"] = 80,
    };

    /// <summary>Armor group -> (final level, type: "" either / "L" light / "H" heavy).</summary>
    public static readonly Dictionary<string, (int Level, string Type)> ArmorLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Stormcloak"] = (1, ""), ["Wood"] = (1, ""), ["AncientNord"] = (1, ""), ["Imperial"] = (10, ""), ["Dawnguard"] = (40, ""),
        ["NordHero"] = (15, ""), ["Bearskin"] = (15, ""), ["Bosmer"] = (20, ""), ["Mithril"] = (30, ""), ["SilverPlate"] = (30, ""),
        ["Golden"] = (45, ""), ["OldBlood"] = (45, ""), ["Adamantium"] = (50, ""), ["Dark"] = (55, ""), ["Amber"] = (75, ""), ["Madness"] = (80, ""),
        ["Hide"] = (1, "L"), ["Studded"] = (1, "L"), ["Forsworn"] = (1, "L"), ["Leather"] = (5, "L"), ["LeatherScout"] = (15, "L"),
        ["Vampire"] = (20, "L"), ["ChitinLight"] = (20, "L"), ["Elven"] = (20, "L"), ["ElvenHunter"] = (20, "L"), ["DwarvenMail"] = (20, "L"),
        ["Scaled"] = (30, "L"), ["ElvenGilded"] = (50, "L"), ["Glass"] = (60, "L"), ["StalhrimLight"] = (65, "L"),
        ["Dragonscale"] = (75, "L"), ["StuddedDragonscale"] = (75, "L"), ["DaedricMail"] = (75, "L"),
        ["Iron"] = (1, "H"), ["IronBanded"] = (5, "H"), ["Steel"] = (10, "H"), ["Bonemold"] = (20, "H"), ["ChitinHeavy"] = (20, "H"),
        ["Dwarven"] = (25, "H"), ["SteelPlate"] = (30, "H"), ["FalmerHardened"] = (30, "H"), ["Nordic"] = (45, "H"), ["FalmerHeavy"] = (45, "H"),
        ["Orcish"] = (50, "H"), ["Ebony"] = (65, "H"), ["EbonyPlate"] = (65, "H"), ["StalhrimHeavy"] = (65, "H"), ["StalhrimFur"] = (65, "H"),
        ["Dragonplate"] = (65, "H"), ["Daedric"] = (75, "H"),
    };

    /// <summary>Weapon keyword EditorID -> group. "&gt;Group" = fallback (only when there is no real material keyword),
    /// "SKIP" = never touched.</summary>
    public static readonly Dictionary<string, string> WeaponKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WeapMaterialIron"] = "Iron", ["WeapMaterialSteel"] = "Steel", ["WeapMaterialOrcish"] = "Orcish", ["WeapMaterialDwarven"] = "Dwarven",
        ["DLC2WeaponMaterialNordic"] = "Nordic", ["DLC2WeapMaterialNordic"] = "Nordic", ["WeapMaterialElven"] = "Elven", ["WeapMaterialGlass"] = "Glass",
        ["DLC2WeaponMaterialStalhrim"] = "Stalhrim", ["DLC2WeapMaterialStalhrim"] = "Stalhrim", ["WeapMaterialEbony"] = "Ebony",
        ["WeapMaterialDaedric"] = "Daedric", ["WeapMaterialSilver"] = "Silver", ["DLC1WeapMaterialDragonbone"] = "Dragonbone",
        ["DLC1WeaponMaterialDragonbone"] = "Dragonbone", ["WeapMaterialWood"] = "Wood", ["WeapMaterialDraugr"] = "Draugr",
        ["WeapMaterialDraugrHoned"] = "DraugrHoned", ["WeapMaterialImperial"] = "Imperial", ["WeapMaterialFalmer"] = "Falmer",
        ["WeapMaterialFalmerHoned"] = "Falmer", ["DLC1WeapMaterialDawnguard"] = "Dawnguard",
        ["ArmorMaterialIron"] = "Iron", // a mod put an armor keyword on a weapon
        ["ccBGSSSE025_WeapMaterialGolden"] = "Golden", ["ccBGSSSE025_WeapMaterialDark"] = "Dark", ["ccBGSSSE025_WeapMaterialAmber"] = "Amber",
        ["ccBGSSSE025_WeapMaterialMadness"] = "Madness", ["DV02WeapMaterialOldBlood"] = "OldBlood",
        ["WAF_WeapMaterialBlades"] = "SKIP",
        ["WAF_MaterialBonemold"] = ">Bonemold", ["WAF_MaterialNordic"] = ">Nordic", ["WAF_TreatAsMaterialEbony"] = ">Ebony",
        ["WAF_TreatAsMaterialDaedric"] = ">Daedric",
    };

    public static readonly Dictionary<string, string> ArmorKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ArmorMaterialHide"] = "Hide", ["ArmorMaterialStudded"] = "Studded", ["ArmorMaterialForsworn"] = "Forsworn",
        ["DLC1ArmorMaterialVampire"] = "Vampire", ["ArmorMaterialLeather"] = "Leather", ["DLC2ArmorMaterialChitinLight"] = "ChitinLight",
        ["ArmorMaterialElven"] = "Elven", ["ArmorMaterialScaled"] = "Scaled", ["ArmorMaterialElvenGilded"] = "ElvenGilded",
        ["DLC2ArmorMaterialStalhrimLight"] = "StalhrimLight", ["ArmorMaterialGlass"] = "Glass", ["ArmorMaterialDragonscale"] = "Dragonscale",
        ["ArmorMaterialIron"] = "Iron", ["ArmorMaterialIronBanded"] = "IronBanded", ["DLC2ArmorMaterialBonemoldHeavy"] = "Bonemold",
        ["ArmorMaterialSteel"] = "Steel", ["DLC2ArmorMaterialChitinHeavy"] = "ChitinHeavy", ["ArmorMaterialDwarven"] = "Dwarven",
        ["DLC1ArmorMaterialFalmerHardened"] = "FalmerHardened", ["ArmorMaterialSteelPlate"] = "SteelPlate", ["DLC2ArmorMaterialNordicHeavy"] = "Nordic",
        ["ArmorMaterialOrcish"] = "Orcish", ["DLC1ArmorMaterialFalmerHeavy"] = "FalmerHeavy", ["DLC1ArmorMaterialFalmerHeavyOriginal"] = "FalmerHeavy",
        ["ArmorMaterialEbony"] = "Ebony", ["DLC2ArmorMaterialStalhrimHeavy"] = "StalhrimHeavy", ["ArmorMaterialDragonplate"] = "Dragonplate",
        ["ArmorMaterialDaedric"] = "Daedric", ["ArmorMaterialStormcloak"] = "Stormcloak", ["ArmorMaterialStormcloakBear"] = "Stormcloak",
        ["ArmorMaterialWood"] = "Wood", ["ArmorMaterialImperialLight"] = "Imperial", ["ArmorMaterialImperialHeavy"] = "Imperial",
        ["ArmorMaterialImperialStudded"] = "Imperial", ["DLC1ArmorMaterialDawnguard"] = "Dawnguard", ["DLC1ArmorMaterialHunter"] = "Dawnguard",
        ["ArmorMaterialFalmer"] = "FalmerHardened", ["DLC2ArmorMaterialBonemoldLight"] = "Bonemold", ["ArmorMaterialBearStormcloak"] = "Bearskin",
        ["DLC2ArmorMaterialNordicLight"] = "Nordic", ["ccBGSSSE025_ArmorMaterialGolden"] = "Golden", ["ccBGSSSE025_ArmorMaterialDark"] = "Dark",
        ["ccBGSSSE025_ArmorMaterialAmber"] = "Amber", ["ccBGSSSE025_ArmorMaterialMadness"] = "Madness", ["ArmorMaterialMithril"] = "Mithril",
        ["JELArmorMaterialAdamantium"] = "Adamantium", ["DV02ArmorMaterialOldBlood"] = "OldBlood",
        ["SF_K_MaterialMasteryChitinHeavy"] = ">ChitinHeavy", ["SF_K_MaterialMasteryDawnguardHeavy"] = ">Dawnguard",
        ["SF_K_MaterialMasteryFurLight"] = ">Hide", ["WAF_MaterialNordic"] = ">Nordic", ["TH_MaterialBosmer"] = ">Bosmer", ["TH_MaterialSilver"] = ">SilverPlate",
        // faction gear: never touched
        ["ArmorMaterialThievesGuild"] = "SKIP", ["ArmorMaterialThievesGuildLeader"] = "SKIP", ["ArmorMaterialBlades"] = "SKIP",
        ["ArmorMaterialPenitus"] = "SKIP", ["DLC2ArmorMaterialMoragTong"] = "SKIP", ["ArmorDarkBrotherhood"] = "SKIP", ["ArmorNightingale"] = "SKIP",
    };

    /// <summary>Name overrides, checked first ("~word" = whole word only).</summary>
    public static readonly (string Part, string Group)[] WeaponNames =
        [("skyforge steel", "Skyforge"), ("nord hero", "NordHero"), ("dawnguard", "Dawnguard"), ("forsworn", "Forsworn")];

    public static readonly (string Part, string Group)[] ArmorNames =
    [
        ("studded dragonscale", "StuddedDragonscale"), ("leather scout", "LeatherScout"), ("elven hunter", "ElvenHunter"),
        ("dwarven mail", "DwarvenMail"), ("daedric mail", "DaedricMail"), ("ebony plate", "EbonyPlate"), ("stalhrim fur", "StalhrimFur"),
        ("bonemold", "Bonemold"), ("~guard", "Stormcloak"), ("ancient nord", "AncientNord"),
    ];

    /// <summary>Fallbacks for gear with no real material keyword (name or EditorID).</summary>
    public static readonly (string Part, string Group)[] WeaponFallbacks =
    [
        ("~golden", "Golden"), ("~amber", "Amber"), ("~madness", "Madness"), ("~dark", "Dark"), ("~stalhrim", "Stalhrim"),
        ("saxhleel", "Saxhleel"), ("~naga", "Saxhleel"), ("~goblin", "Iron"), ("glacial blade", "SKIP"), ("thriceborn", "SKIP"),
    ];

    public static readonly (string Part, string Group)[] ArmorFallbacks =
    [
        ("falmer heavy", "FalmerHeavy"), ("nord hero", "NordHero"), ("armordraugranheavy", "AncientNord"), ("scrapped draugr", "AncientNord"),
        ("~draugr", "AncientNord"), ("colovian fur", "Hide"), ("troll hide", "Hide"), ("wooly fur", "Hide"), ("bear fur", "Bearskin"),
        ("~fur", "Hide"), ("forsworn", "Forsworn"), ("saxhleel", "Leather"), ("khajiit moonstone", "Elven"), ("wolf armor", "SKIP"),
        ("wolf helmet", "SKIP"), ("argonian funerary", "SKIP"), ("boots of the cheetah", "SKIP"),
    ];

    /// <summary>"Group|Type" -> (weight, value, damage), UESP Skyrim:Weapons.</summary>
    public static readonly Dictionary<string, (double Weight, int Value, double Third)> WeaponStats = BuildWeaponStats();

    /// <summary>"Group|Slot" -> (weight, value, armor rating), UESP Skyrim:Armor. Hide, Bonemold and Falmer Heavy have none
    /// on purpose (one keyword covers variants with different stats).</summary>
    public static readonly Dictionary<string, (double Weight, int Value, double Third)> ArmorStats = BuildArmorStats();

    private static Dictionary<string, (double, int, double)> BuildWeaponStats()
    {
        var d = new Dictionary<string, (double, int, double)>(StringComparer.OrdinalIgnoreCase);
        void W(string g, string t, double wt, int val, int dmg) => d[g + "|" + t] = (wt, val, dmg);
        W("Iron", "Sword", 9, 25, 7); W("Steel", "Sword", 10, 45, 8); W("Orcish", "Sword", 11, 75, 9); W("Dwarven", "Sword", 12, 125, 10);
        W("Elven", "Sword", 13, 235, 11); W("Nordic", "Sword", 12, 290, 11); W("Glass", "Sword", 14, 410, 12); W("Ebony", "Sword", 15, 720, 13);
        W("Stalhrim", "Sword", 14, 985, 13); W("Daedric", "Sword", 16, 1250, 14);
        W("Iron", "WarAxe", 11, 30, 8); W("Steel", "WarAxe", 12, 55, 9); W("Orcish", "WarAxe", 13, 90, 10); W("Dwarven", "WarAxe", 14, 165, 11);
        W("Elven", "WarAxe", 15, 280, 12); W("Nordic", "WarAxe", 14, 350, 12); W("Glass", "WarAxe", 16, 490, 13); W("Ebony", "WarAxe", 17, 865, 14);
        W("Stalhrim", "WarAxe", 16, 1180, 15); W("Daedric", "WarAxe", 18, 1500, 15);
        W("Iron", "Mace", 13, 35, 9); W("Steel", "Mace", 14, 65, 10); W("Orcish", "Mace", 15, 105, 11); W("Dwarven", "Mace", 16, 190, 12);
        W("Elven", "Mace", 17, 330, 13); W("Nordic", "Mace", 16, 410, 13); W("Glass", "Mace", 18, 575, 14); W("Ebony", "Mace", 19, 1000, 15);
        W("Stalhrim", "Mace", 18, 1375, 16); W("Daedric", "Mace", 20, 1750, 16);
        W("Iron", "Dagger", 2, 10, 4); W("Steel", "Dagger", 2.5, 18, 5); W("Orcish", "Dagger", 3, 30, 6); W("Dwarven", "Dagger", 3.5, 55, 7);
        W("Elven", "Dagger", 4, 95, 8); W("Nordic", "Dagger", 3.5, 115, 8); W("Glass", "Dagger", 4.5, 165, 9); W("Ebony", "Dagger", 5, 290, 10);
        W("Stalhrim", "Dagger", 4.5, 395, 10); W("Daedric", "Dagger", 6, 500, 11);
        W("Iron", "Greatsword", 16, 50, 15); W("Steel", "Greatsword", 17, 90, 17); W("Orcish", "Greatsword", 18, 75, 18);
        W("Dwarven", "Greatsword", 19, 270, 19); W("Elven", "Greatsword", 20, 470, 20); W("Nordic", "Greatsword", 19, 585, 20);
        W("Glass", "Greatsword", 22, 820, 21); W("Ebony", "Greatsword", 22, 1440, 22); W("Stalhrim", "Greatsword", 21, 1970, 23);
        W("Daedric", "Greatsword", 23, 2500, 24);
        W("Iron", "Battleaxe", 20, 55, 16); W("Steel", "Battleaxe", 21, 100, 18); W("Orcish", "Battleaxe", 25, 165, 19);
        W("Dwarven", "Battleaxe", 23, 300, 20); W("Elven", "Battleaxe", 24, 520, 21); W("Nordic", "Battleaxe", 23, 650, 21);
        W("Glass", "Battleaxe", 25, 900, 22); W("Ebony", "Battleaxe", 26, 1585, 23); W("Stalhrim", "Battleaxe", 25, 2150, 24);
        W("Daedric", "Battleaxe", 27, 2750, 25);
        W("Iron", "Warhammer", 24, 60, 18); W("Steel", "Warhammer", 25, 110, 20); W("Orcish", "Warhammer", 26, 180, 21);
        W("Dwarven", "Warhammer", 27, 325, 22); W("Elven", "Warhammer", 28, 565, 23); W("Nordic", "Warhammer", 27, 700, 23);
        W("Glass", "Warhammer", 29, 985, 24); W("Ebony", "Warhammer", 30, 1725, 25); W("Stalhrim", "Warhammer", 29, 2850, 26);
        W("Daedric", "Warhammer", 31, 4000, 27);
        W("Orcish", "Bow", 9, 150, 10); W("Dwarven", "Bow", 10, 270, 12); W("Elven", "Bow", 12, 470, 13); W("Nordic", "Bow", 11, 580, 13);
        W("Glass", "Bow", 14, 820, 15); W("Ebony", "Bow", 16, 1440, 17); W("Stalhrim", "Bow", 15, 1800, 17); W("Daedric", "Bow", 18, 2500, 19);
        W("Orcish", "Crossbow", 15, 500, 22); W("Dwarven", "Crossbow", 20, 350, 22); W("Elven", "Crossbow", 21, 480, 23);
        W("Nordic", "Crossbow", 15, 700, 23); W("Glass", "Crossbow", 16, 800, 25); W("Ebony", "Crossbow", 23, 610, 25);
        W("Stalhrim", "Crossbow", 18, 1100, 27); W("Daedric", "Crossbow", 20, 1400, 28);
        return d;
    }

    private static Dictionary<string, (double, int, double)> BuildArmorStats()
    {
        var d = new Dictionary<string, (double, int, double)>(StringComparer.OrdinalIgnoreCase);
        void A(string g, string s, double wt, int val, double ar) => d[g + "|" + s] = (wt, val, ar);
        A("Studded", "Body", 6, 75, 23);
        A("Forsworn", "Body", 6, 100, 26); A("Forsworn", "Feet", 2, 20, 7); A("Forsworn", "Hands", 2, 20, 7); A("Forsworn", "Head", 2, 50, 12);
        A("Vampire", "Body", 5, 175, 25); A("Vampire", "Feet", 2, 25, 7); A("Vampire", "Hands", 1.5, 25, 8);
        A("Leather", "Body", 6, 125, 26); A("Leather", "Feet", 2, 25, 7); A("Leather", "Hands", 2, 25, 7); A("Leather", "Head", 2, 60, 12);
        A("ChitinLight", "Body", 4, 240, 30); A("ChitinLight", "Feet", 1, 50, 8.5); A("ChitinLight", "Hands", 2, 50, 8.5);
        A("ChitinLight", "Head", 1, 125, 13.5); A("ChitinLight", "Shield", 8, 215, 24.5);
        A("Elven", "Body", 4, 225, 29); A("Elven", "Feet", 1, 45, 8); A("Elven", "Hands", 1, 45, 8); A("Elven", "Head", 1, 110, 13); A("Elven", "Shield", 4, 115, 21);
        A("Scaled", "Body", 6, 350, 32); A("Scaled", "Feet", 2, 70, 9); A("Scaled", "Hands", 2, 70, 9); A("Scaled", "Head", 2, 175, 14);
        A("ElvenGilded", "Body", 4, 550, 35);
        A("StalhrimLight", "Body", 7, 925, 39); A("StalhrimLight", "Feet", 2, 215, 11.5); A("StalhrimLight", "Hands", 2, 215, 11.5);
        A("StalhrimLight", "Head", 2, 465, 16.5); A("StalhrimLight", "Shield", 10, 600, 29.5);
        A("Glass", "Body", 7, 900, 38); A("Glass", "Feet", 2, 190, 11); A("Glass", "Hands", 2, 190, 11); A("Glass", "Head", 2, 450, 16); A("Glass", "Shield", 6, 450, 27);
        A("Dragonscale", "Body", 10, 1500, 41); A("Dragonscale", "Feet", 3, 300, 12); A("Dragonscale", "Hands", 3, 300, 12);
        A("Dragonscale", "Head", 4, 750, 17); A("Dragonscale", "Shield", 6, 750, 29);
        A("LeatherScout", "Body", 6, 150, 27); A("LeatherScout", "Feet", 2, 35, 8); A("LeatherScout", "Hands", 2, 35, 8); A("LeatherScout", "Head", 2, 75, 13);
        A("ElvenHunter", "Body", 4, 225, 31); A("ElvenHunter", "Feet", 1, 45, 10); A("ElvenHunter", "Hands", 1, 45, 10);
        A("DwarvenMail", "Body", 15, 400, 25); A("DwarvenMail", "Feet", 5, 85, 10); A("DwarvenMail", "Hands", 4, 85, 10); A("DwarvenMail", "Head", 5, 200, 15);
        A("StuddedDragonscale", "Body", 10, 1500, 43); A("StuddedDragonscale", "Feet", 3, 300, 14);
        A("StuddedDragonscale", "Hands", 3, 300, 14); A("StuddedDragonscale", "Head", 4, 750, 19);
        A("DaedricMail", "Body", 12, 3200, 44); A("DaedricMail", "Feet", 4, 625, 14); A("DaedricMail", "Hands", 3, 625, 14);
        A("Iron", "Body", 30, 125, 25); A("Iron", "Feet", 6, 25, 10); A("Iron", "Hands", 5, 25, 10); A("Iron", "Head", 5, 60, 15); A("Iron", "Shield", 12, 60, 20);
        A("IronBanded", "Body", 35, 200, 28); A("IronBanded", "Shield", 12, 100, 22);
        A("Steel", "Body", 35, 275, 31); A("Steel", "Feet", 8, 55, 12); A("Steel", "Hands", 4, 55, 12); A("Steel", "Head", 5, 125, 17); A("Steel", "Shield", 12, 150, 24);
        A("ChitinHeavy", "Body", 35, 650, 40); A("ChitinHeavy", "Feet", 6, 135, 14); A("ChitinHeavy", "Hands", 5, 135, 14); A("ChitinHeavy", "Head", 5, 135, 19);
        A("Dwarven", "Body", 45, 400, 34); A("Dwarven", "Feet", 10, 85, 13); A("Dwarven", "Hands", 8, 85, 13); A("Dwarven", "Head", 12, 200, 18); A("Dwarven", "Shield", 12, 225, 26);
        A("FalmerHardened", "Body", 40, 250, 34); A("FalmerHardened", "Feet", 8, 50, 13); A("FalmerHardened", "Hands", 7, 60, 13); A("FalmerHardened", "Head", 10, 150, 10);
        A("SteelPlate", "Body", 38, 625, 40); A("SteelPlate", "Feet", 9, 125, 14); A("SteelPlate", "Hands", 6, 125, 14); A("SteelPlate", "Head", 6, 300, 19);
        A("Nordic", "Body", 37, 1600, 43); A("Nordic", "Feet", 6, 220, 15); A("Nordic", "Hands", 6, 220, 15); A("Nordic", "Head", 7, 550, 20); A("Nordic", "Shield", 10, 335, 26.5);
        A("Orcish", "Body", 35, 1000, 40); A("Orcish", "Feet", 7, 200, 15); A("Orcish", "Hands", 7, 200, 15); A("Orcish", "Head", 8, 500, 20); A("Orcish", "Shield", 14, 500, 30);
        A("Ebony", "Body", 38, 1500, 43); A("Ebony", "Feet", 7, 275, 16); A("Ebony", "Hands", 7, 275, 16); A("Ebony", "Head", 10, 750, 21); A("Ebony", "Shield", 14, 750, 32);
        A("EbonyPlate", "Body", 38, 1600, 44); A("EbonyPlate", "Feet", 7, 350, 17); A("EbonyPlate", "Hands", 7, 350, 17); A("EbonyPlate", "Head", 10, 850, 22);
        A("StalhrimHeavy", "Body", 38, 2200, 46); A("StalhrimHeavy", "Feet", 7, 450, 17); A("StalhrimHeavy", "Hands", 7, 450, 17); A("StalhrimHeavy", "Head", 7, 1135, 22);
        A("StalhrimFur", "Body", 38, 2200, 48); A("StalhrimFur", "Feet", 7, 450, 19); A("StalhrimFur", "Hands", 7, 450, 19); A("StalhrimFur", "Head", 7, 1135, 24);
        A("Dragonplate", "Body", 40, 2125, 46); A("Dragonplate", "Feet", 8, 425, 17); A("Dragonplate", "Hands", 8, 425, 17);
        A("Dragonplate", "Head", 8, 1050, 22); A("Dragonplate", "Shield", 15, 1050, 34);
        A("Daedric", "Body", 50, 3200, 49); A("Daedric", "Feet", 10, 625, 18); A("Daedric", "Hands", 6, 625, 18);
        A("Daedric", "Head", 15, 1600, 23); A("Daedric", "Shield", 15, 1600, 36);
        return d;
    }

    // ---------------- small helpers ----------------

    /// <summary>A table level scaled by LevelScale, always rounded up, then up to a multiple of RoundUpTo (Duke's
    /// ScaledLevel; levels at or below 1 stay 1).</summary>
    public static int ScaledLevel(int b, RelevelSettings s)
    {
        if (b <= 1) return 1;
        var x = b * s.LevelScale;
        var t = (int)Math.Round(x, MidpointRounding.ToEven);
        if (t < x - 0.0001) t++;
        if (s.RoundUpTo > 1) t = (t + s.RoundUpTo - 1) / s.RoundUpTo * s.RoundUpTo;
        return t;
    }

    /// <summary>True if any ';'-separated word occurs in s (case-insensitive).</summary>
    public static bool ContainsAnyWord(string s, string words) =>
        words.Split(';').Select(w => w.Trim()).Any(w => w.Length > 0 && s.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>"~word" = whole word only ("guard" matches "Guard Armor", not "Dawnguard"); otherwise a plain substring.
    /// nm is lower-case.</summary>
    public static bool NameMatch(string part, string nm)
    {
        if (!part.StartsWith('~')) return nm.Contains(part, StringComparison.Ordinal);
        var w = part[1..];
        for (var p = nm.IndexOf(w, StringComparison.Ordinal); p >= 0; p = nm.IndexOf(w, p + 1, StringComparison.Ordinal))
        {
            var before = p > 0 ? nm[p - 1] : ' ';
            var after = p + w.Length < nm.Length ? nm[p + w.Length] : ' ';
            if (before is not (>= 'a' and <= 'z') && after is not (>= 'a' and <= 'z')) return true;
        }
        return false;
    }

    private static string MatchNameList((string Part, string Group)[] list, string nm, string ed)
    {
        foreach (var (part, grp) in list)
            if (NameMatch(part, nm) || ed.Length > 0 && NameMatch(part, ed)) return grp;
        return "";
    }

    /// <summary>"Sword" ... "Crossbow" from the animation type (TwoHandAxe + WeapTypeWarhammer = Warhammer); "" = not gear
    /// Duke relevels (staff, hand to hand).</summary>
    public static string WeapKind(RgItem e) => e.AnimType switch
    {
        1 => "Sword", 2 => "Dagger", 3 => "WarAxe", 4 => "Mace", 5 => "Greatsword",
        6 => e.Keywords.Contains("WeapTypeWarhammer", StringComparer.OrdinalIgnoreCase) ? "Warhammer" : "Battleaxe",
        7 => "Bow", 9 => "Crossbow", _ => "",
    };

    /// <summary>"Shield" / "Body" / "Head" / "Hands" / "Feet" from the first person flags; "" = jewelry and the like.</summary>
    public static string ArmorSlot(RgItem e)
    {
        var f = e.FirstPersonFlags;
        if ((f & 0x200) != 0) return "Shield";
        if ((f & 0x4) != 0) return "Body";
        if ((f & 0x1003) != 0) return "Head";
        if ((f & 0x18) != 0) return "Hands";
        if ((f & 0x180) != 0) return "Feet";
        return "";
    }

    public static bool IsUniqueItem(RgItem e) =>
        e.Keywords.Any(k => k.Equals("MagicDisallowEnchanting", StringComparison.OrdinalIgnoreCase) || k.Equals("DaedricArtifact", StringComparison.OrdinalIgnoreCase));

    // ---------------- the run ----------------

    private sealed class Ctx(RelevelModel m, RelevelSettings s)
    {
        public readonly RelevelModel M = m;
        public readonly RelevelSettings S = s;
        public readonly Dictionary<ulong, string> ClassCache = [];
        public readonly Dictionary<ulong, int> SubCache = [];
        public readonly Dictionary<string, int> UserLevels = new(StringComparer.OrdinalIgnoreCase);

        public int Ledger(RgItem e) =>
            S.Ledger is { Count: > 0 } l && e.LedgerKey.Length > 0 && l.TryGetValue(e.LedgerKey, out var c) ? c : -99;

        /// <summary>Base (table) level of a group; -1 = N/A, -2 = no such group.</summary>
        public int GroupBase(string sig, string grp)
        {
            if (grp.StartsWith('#')) return UserLevels.TryGetValue(sig + grp, out var u) ? u : -2;
            if (sig == "WEAP") return WeaponLevels.TryGetValue(grp, out var w) ? w : -2;
            return ArmorLevels.TryGetValue(grp, out var a) ? a.Level : -2;
        }

        private string? KeywordGroup(string sig, string kw)
        {
            var user = sig == "WEAP" ? S.UserWeapon : S.UserArmor;
            if (user.TryGetValue(kw, out var u))
            {
                if (u.StartsWith('#') && int.TryParse(u[1..], out var lvl))
                {
                    UserLevels[sig + "#" + kw] = lvl;
                    return "#" + kw;
                }
                return u;
            }
            return (sig == "WEAP" ? WeaponKeywords : ArmorKeywords).TryGetValue(kw, out var g) ? g : null;
        }

        /// <summary>Group name, "SKIP" (not gear / never touched), "" (no material keyword) or "?Keyword" (unknown).</summary>
        public string Classify(RgItem e)
        {
            if (ClassCache.TryGetValue(e.Key, out var c)) return c;
            return ClassCache[e.Key] = ClassifyRaw(e);
        }

        private string ClassifyRaw(RgItem e)
        {
            (string, string)[] names, fallbacks;
            if (e.Sig == "ARMO")
            {
                if (e.ArmorType is not (0 or 1) || ArmorSlot(e) == "") return "SKIP";
                (names, fallbacks) = (ArmorNames, ArmorFallbacks);
            }
            else if (e.Sig == "WEAP")
            {
                if (WeapKind(e) == "") return "SKIP";
                (names, fallbacks) = (WeaponNames, WeaponFallbacks);
            }
            else return "SKIP";
            var nm = e.Name.ToLowerInvariant();
            var ed = e.EditorId.ToLowerInvariant();
            // 1. name overrides (CC alternative sets, guard, Skyforge, Nord Hero...)
            var m = MatchNameList(names, nm, "");
            if (m != "") return m;
            // 2. keywords: real material keywords win (the highest level); '>' keywords are fallbacks
            string best = "", fbBest = "", unknown = "";
            int bestLvl = -100, fbLvl = -100;
            foreach (var kw in e.Keywords)
            {
                var v = KeywordGroup(e.Sig, kw);
                if (v == "IGNORE") continue;
                if (v == "SKIP") return "SKIP";
                if (v is { Length: > 0 })
                {
                    if (v.StartsWith('>'))
                    {
                        var g = v[1..];
                        var l = GroupBase(e.Sig, g);
                        if (l > fbLvl) (fbLvl, fbBest) = (l, g);
                    }
                    else
                    {
                        var l = GroupBase(e.Sig, v);
                        if (l > bestLvl) (bestLvl, best) = (l, v);
                    }
                }
                else if (kw.Contains("material", StringComparison.OrdinalIgnoreCase) && unknown == "") unknown = kw;
            }
            if (best != "") return best;
            // 3. fallback names / EditorIDs (mod gear without a real material keyword)
            m = MatchNameList(fallbacks, nm, ed);
            if (m != "") return m;
            // 4. fallback keywords, then unknown, then nothing
            return fbBest != "" ? fbBest : unknown != "" ? "?" + unknown : "";
        }

        /// <summary>The leveled-list level for a weapon / armor, -1 = leave alone.</summary>
        public int ItemTarget(RgItem e)
        {
            var b = Ledger(e);
            if (b != -99) return b > 0 ? b : -1;
            var g = Classify(e);
            if (g is "" or "SKIP" || g.StartsWith('?')) return -1;
            b = GroupBase(e.Sig, g);
            if (b < 0) return -1;
            var r = ScaledLevel(b, S);
            return e.Enchanted ? r + S.EnchantedOffset : r;
        }

        /// <summary>The lowest level inside a sub-list (nested up to SublistDepth); -1 when anything inside is not gear the
        /// tables know.</summary>
        public int SublistLevel(RgList lst, int depth)
        {
            if (SubCache.TryGetValue(lst.Key, out var c)) return c;
            SubCache[lst.Key] = -1; // guards against loops while computing
            var mn = int.MaxValue;
            var bad = false;
            foreach (var ent in lst.Entries)
            {
                if (ent.Ref == XfixLoadOrder.None) continue;
                var t = -1;
                if (M.Items.TryGetValue(ent.Ref, out var it)) t = ItemTarget(it);
                else if (M.Lists.TryGetValue(ent.Ref, out var sub) && depth < S.SublistDepth) t = SublistLevel(sub, depth + 1);
                if (t < 0) { bad = true; break; }
                if (t < mn) mn = t;
            }
            var r = !bad && mn < int.MaxValue ? mn : -1;
            SubCache[lst.Key] = r;
            return r;
        }

        public int EntryTarget(RgEntry ent)
        {
            if (M.Items.TryGetValue(ent.Ref, out var it)) return ItemTarget(it);
            if (M.Lists.TryGetValue(ent.Ref, out var sub) && S.AdjustSublistEntries) return SublistLevel(sub, 1);
            return -1;
        }

        /// <summary>Every entry a unique (or ledger-named) weapon / armor: the item's own reward or display list.</summary>
        public bool ListAllUnique(RgList l) =>
            l.Entries.Count > 0 && l.Entries.All(en => M.Items.TryGetValue(en.Ref, out var it) && (IsUniqueItem(it) || Ledger(it) == -2));

        /// <summary>2+ different weapons / armors that all share one name and nothing else: the tiered versions of one quest
        /// reward.</summary>
        public bool IsTieredUniqueList(RgList l)
        {
            if (l.Entries.Count < 2) return false;
            string? first = null;
            ulong firstKey = 0;
            var distinct = false;
            foreach (var en in l.Entries)
            {
                if (!M.Items.TryGetValue(en.Ref, out var it)) return false;
                var nm = it.Name.Trim().ToLowerInvariant();
                if (nm == "") return false;
                if (first == null) (first, firstKey) = (nm, it.Key);
                else
                {
                    if (nm != first) return false;
                    if (it.Key != firstKey) distinct = true;
                }
            }
            return distinct;
        }

        public string? SkipReason(RgList l)
        {
            if (S.SkipTieredUniqueLists && (IsTieredUniqueList(l) || ListAllUnique(l))) return "tiered or unique-only list (a quest reward's own list)";
            if (S.SkipUseAllLists && (l.Flags & 4) != 0) return "Use All list (an NPC kit)";
            if (S.SkipListWords.Length > 0 && ContainsAnyWord(l.EditorId, S.SkipListWords)) return $"EditorID contains one of '{S.SkipListWords}'";
            return null;
        }

        public bool IsUniqueEntry(RgList l, RgEntry en)
        {
            if (!S.RemoveUniquesFromLists) return false;
            if (ContainsAnyWord(l.EditorId, S.BossListWords)) return false;
            if (ListAllUnique(l)) return false;
            return M.Items.TryGetValue(en.Ref, out var it) && Ledger(it) == -2;
        }
    }

    public static string Label(RelevelModel m, ulong key) =>
        m.Items.TryGetValue(key, out var it) ? $"{it.Name} [{it.EditorId} {m.FormKey(key)}] ({it.Plugin})"
        : m.Lists.TryGetValue(key, out var l) ? $"[{l.EditorId} {m.FormKey(key)}] ({l.Plugin})"
        : key == XfixLoadOrder.None ? "(none)" : m.FormKey(key);

    public static RelevelResult Run(RelevelModel m, RelevelSettings s, Action<string>? say = null)
    {
        var ctx = new Ctx(m, s);
        var r = new RelevelResult();
        var lists = m.Lists.Values.OrderBy(l => l.Key).ToList();
        var active = new List<RgList>();
        foreach (var l in lists)
        {
            if (ctx.SkipReason(l) is { } why) { r.ListsSkipped++; r.Skipped.Add((l.Key, l.EditorId, why)); }
            else active.Add(l);
        }

        // pass 1: materials the tables do not know
        say?.Invoke($"pass 1: checking the materials of the gear in {active.Count:N0} leveled lists");
        var seen = new HashSet<ulong>();
        var unk = new Dictionary<string, RgUnknown>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in active)
            foreach (var en in l.Entries)
            {
                if (!m.Items.TryGetValue(en.Ref, out var it) || !seen.Add(it.Key)) continue;
                if (IsUniqueItem(it) || ctx.Ledger(it) != -99) continue; // never halt over a unique; the ledger decides
                var g = ctx.Classify(it);
                if (g.StartsWith('?'))
                {
                    var k = it.Sig + " " + g[1..];
                    if (!unk.TryGetValue(k, out var u)) unk[k] = u = new RgUnknown(it.Sig, g[1..], 0, []);
                    unk[k] = u = u with { Count = u.Count + 1 };
                    if (u.Samples.Count < 6) u.Samples.Add(Label(m, it.Key));
                }
                else if (g == "") r.NoMaterial.Add($"{it.Sig}\t{Label(m, it.Key)}");
            }
        r.ItemsChecked = seen.Count;
        r.Unknown.AddRange(unk.Values.OrderBy(u => u.Sig).ThenBy(u => u.Keyword, StringComparer.OrdinalIgnoreCase));
        var halt = (s.HaltOnUnknownMaterial ? r.Unknown.Count : 0) + (s.HaltOnNoMaterial ? r.NoMaterial.Count : 0);
        if (halt > 0)
        {
            r.Halted = true;
            r.ListsChecked = active.Count;
            say?.Invoke($"stopped: {r.Unknown.Count} unknown material keyword(s), {r.NoMaterial.Count} item(s) with no material keyword; nothing planned");
            return r;
        }

        // pass 2: levels and stats
        say?.Invoke("pass 2: planning the new levels" + (s.AdjustItemStats ? " and item stats" : ""));
        var statDone = new HashSet<ulong>();
        foreach (var l in active)
        {
            r.ListsChecked++;
            if (s.AdjustItemStats)
                foreach (var en in l.Entries)
                    if (m.Items.TryGetValue(en.Ref, out var it) && statDone.Add(it.Key) && StatChange(ctx, it) is { } sc) r.Stats.Add(sc);
            var changes = new List<RgLevelChange>();
            for (var i = 0; i < l.Entries.Count; i++)
            {
                var en = l.Entries[i];
                if (ctx.IsUniqueEntry(l, en))
                {
                    changes.Add(new RgLevelChange(l.Key, l.EditorId, l.Plugin, i, en.Ref, Label(m, en.Ref), en.Level, en.Level, "remove"));
                    continue;
                }
                var t = ctx.EntryTarget(en);
                if (t >= 0 && t != en.Level)
                    changes.Add(new RgLevelChange(l.Key, l.EditorId, l.Plugin, i, en.Ref, Label(m, en.Ref), en.Level, t, "level"));
            }
            if (changes.Count == 0) continue;
            r.ListsChanged++;
            r.Changes.AddRange(changes);
            // rewriting moved entries in place would leave their extra data (COED) behind
            if (l.Entries.Any(e => e.HasExtra) && SortedAfter(l, changes) is var order && !order.SequenceEqual(Enumerable.Range(0, order.Count)))
                r.NeedsSort.Add(l.Key);
        }
        return r;
    }

    private static RgStatChange? StatChange(Ctx ctx, RgItem it)
    {
        var g = ctx.Classify(it);
        if (g is "" or "SKIP" || g.StartsWith('?') || g.StartsWith('#')) return null;
        if (ctx.GroupBase(it.Sig, g) < 0) return null;
        if (IsUniqueItem(it) || ctx.Ledger(it) == -2) return null;
        string typ;
        (double Weight, int Value, double Third) st;
        if (it.Sig == "WEAP")
        {
            typ = WeapKind(it);
            if (typ == "Crossbow" && it.Name.Contains("enhanced", StringComparison.OrdinalIgnoreCase)) return null;
            if (!WeaponStats.TryGetValue(g + "|" + typ, out st)) return null;
        }
        else
        {
            var type = ArmorLevels.TryGetValue(g, out var al) ? al.Type : "";
            if (type == "L" && it.ArmorType != 0 || type == "H" && it.ArmorType != 1) return null;
            typ = ArmorSlot(it);
            if (!ArmorStats.TryGetValue(g + "|" + typ, out st)) return null;
        }
        var third = it.Sig == "WEAP" ? (int)st.Third : (int)Math.Round(st.Third * 100);
        if (Math.Abs(it.Weight - st.Weight) <= 0.001 && it.Value == st.Value && it.Third == third) return null;
        return new RgStatChange(it.Key, it.Sig, Label(ctx.M, it.Key), it.Plugin, g, typ, it.Weight, (float)st.Weight, it.Value, st.Value, it.Third, third);
    }

    /// <summary>The original entry positions in the order the game needs after the change (removals dropped, stable sort by
    /// the new level).</summary>
    private static List<int> SortedAfter(RgList l, List<RgLevelChange> changes)
    {
        var to = changes.Where(c => c.Change == "level").ToDictionary(c => c.Index, c => c.To);
        var removed = changes.Where(c => c.Change == "remove").Select(c => c.Index).ToHashSet();
        return Enumerable.Range(0, l.Entries.Count).Where(i => !removed.Contains(i))
            .OrderBy(i => to.TryGetValue(i, out var t) ? t : l.Entries[i].Level).ThenBy(i => i).ToList();
    }

    // ---------------- reading the plugins ----------------

    private static readonly uint Weap = EspRecords.Sig("WEAP"), Armo = EspRecords.Sig("ARMO"), Lvli = EspRecords.Sig("LVLI"),
        Kywd = EspRecords.Sig("KYWD"), Edid = EspRecords.Sig("EDID"), Full = EspRecords.Sig("FULL"), Kwda = EspRecords.Sig("KWDA"),
        Eitm = EspRecords.Sig("EITM"), Dnam = EspRecords.Sig("DNAM"), Data = EspRecords.Sig("DATA"), Bod2 = EspRecords.Sig("BOD2"),
        Bodt = EspRecords.Sig("BODT"), Lvlf = EspRecords.Sig("LVLF"), Lvlo = EspRecords.Sig("LVLO"), Coed = EspRecords.Sig("COED");

    /// <summary>The model from the plugins: the winning version of every WEAP / ARMO / LVLI (a deleted winner is left out)
    /// and keyword EditorIDs. A localized plugin's names are string ids, so its gear has no name here (EditorIDs still
    /// match the fallbacks).</summary>
    public static RelevelModel Read(XfixLoadOrder lo, Action<string>? say = null)
    {
        var m = new RelevelModel
        {
            FormKey = lo.FormKey, HouseCarlId = lo.HouseCarlId,
            Masters = p => lo.IndexOf(p) is var i and >= 0 ? lo.Plugins[i].MasterNames.Append(p).ToList() : [p],
        };
        var kw = new Dictionary<ulong, string>();
        var itemKw = new Dictionary<ulong, List<ulong>>();
        var localized = lo.Plugins.Select(p =>
        {
            try { return EspHeader.Read(p.Path).Localized; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException) { return false; }
        }).ToArray();
        say?.Invoke("reading weapons, armor, leveled item lists and keywords of every plugin");
        lo.Walk(s => s == Weap || s == Armo || s == Lvli || s == Kywd, (p, r) =>
        {
            var plugin = lo.Plugins[p].Name;
            if (XfixCommon.IsPortPatch(plugin)) return;
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (r.Sig == Kywd) { if (!r.Deleted) kw[key] = r.Text(Edid); return; }
            if (r.Deleted) { m.Items.Remove(key); m.Lists.Remove(key); return; }
            var edid = r.Text(Edid);
            if (r.Sig == Lvli)
            {
                var entries = new List<RgEntry>();
                byte flags = 0;
                foreach (var (sig, d) in r.Subs())
                {
                    var sp = d.Span;
                    if (sig == Lvlf && sp.Length >= 1) flags = sp[0];
                    else if (sig == Lvlo && sp.Length >= 12)
                        entries.Add(new RgEntry(BinaryPrimitives.ReadUInt16LittleEndian(sp), lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(sp[4..])),
                            BinaryPrimitives.ReadUInt16LittleEndian(sp[8..])));
                    else if (sig == Coed && entries.Count > 0) entries[^1] = entries[^1] with { HasExtra = true };
                }
                m.Lists[key] = new RgList(key, edid, flags, entries, plugin);
                m.Items.Remove(key);
                return;
            }
            var name = localized[p] ? "" : r.Text(Full);
            var kws = new List<ulong>();
            if (r.Sub(Kwda) is { } kd)
                for (var i = 0; i + 4 <= kd.Length; i += 4)
                    if (lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(kd.Span[i..])) is var k && k != XfixLoadOrder.None) kws.Add(k);
            var ench = r.Sub(Eitm) is { Length: >= 4 } en && lo.Resolve(p, BinaryPrimitives.ReadUInt32LittleEndian(en.Span)) != XfixLoadOrder.None;
            var data = r.Sub(Data);
            int value = data is { Length: >= 4 } dv ? BinaryPrimitives.ReadInt32LittleEndian(dv.Span) : 0;
            float weight = data is { Length: >= 8 } dw ? BinaryPrimitives.ReadSingleLittleEndian(dw.Span[4..]) : 0;
            var master = lo.Plugins[XfixLoadOrder.PluginOf(key)].Name.ToLowerInvariant() + ":" + XfixLoadOrder.ObjectOf(key).ToString("X6");
            RgItem item;
            if (r.Sig == Weap)
            {
                var anim = r.Sub(Dnam) is { Length: >= 1 } dn ? dn.Span[0] : -1;
                var dmg = data is { Length: >= 10 } dd ? BinaryPrimitives.ReadUInt16LittleEndian(dd.Span[8..]) : 0;
                item = new RgItem(key, "WEAP", edid, name, [], ench, -1, 0, anim, weight, value, dmg, plugin, master);
            }
            else
            {
                uint fp = 0;
                var type = -1;
                if (r.Sub(Bod2) is { Length: >= 8 } b2)
                    (fp, type) = (BinaryPrimitives.ReadUInt32LittleEndian(b2.Span), BinaryPrimitives.ReadInt32LittleEndian(b2.Span[4..]));
                else if (r.Sub(Bodt) is { Length: >= 4 } bt)
                    (fp, type) = (BinaryPrimitives.ReadUInt32LittleEndian(bt.Span), bt.Length >= 12 ? BinaryPrimitives.ReadInt32LittleEndian(bt.Span[8..]) : -1);
                var ar = r.Sub(Dnam) is { Length: >= 4 } da ? BinaryPrimitives.ReadInt32LittleEndian(da.Span) : 0;
                item = new RgItem(key, "ARMO", edid, name, [], ench, type, fp, -1, weight, value, ar, plugin, master);
            }
            m.Items[key] = item;
            itemKw[key] = kws;
            m.Lists.Remove(key);
        }, m.Unreadable.Add);
        foreach (var (key, it) in m.Items.ToList())
            m.Items[key] = it with { Keywords = itemKw.GetValueOrDefault(key, []).Select(k => kw.GetValueOrDefault(k, "")).Where(e => e.Length > 0).ToList() };
        return m;
    }

    // ---------------- output ----------------

    /// <summary>houseCARL edits for a NEW patch plugin (only written when DryRun is off): per list the new levels (and, when
    /// the order changes, every moved entry's level, reference and count rewritten in level order so the list stays sorted),
    /// then removals from the end; per item its stats. Field names are Mutagen's (LeveledItem.Entries[i].Data.Level,
    /// Weapon.BasicStats.*, Armor.Weight / Value / ArmorRating).</summary>
    public static List<List<JsonObject>> Ops(RelevelModel m, RelevelResult r)
    {
        var edits = new List<(List<JsonObject> Ops, IReadOnlyCollection<string> Masters)>();
        foreach (var g in r.Changes.GroupBy(c => c.List))
        {
            var l = m.Lists[g.Key];
            var id = m.HouseCarlId(l.Key);
            var changes = g.ToList();
            var ops = new List<JsonObject>();
            if (r.NeedsSort.Contains(l.Key))
            {
                ops.AddRange(changes.Where(c => c.Change == "level").Select(c => Set(id, $"Entries[{c.Index}].Data.Level", c.To.ToString(CultureInfo.InvariantCulture))));
                ops.AddRange(changes.Where(c => c.Change == "remove").OrderByDescending(c => c.Index).Select(c =>
                    new JsonObject { ["formid"] = id, ["field_path"] = "Entries", ["op"] = "Remove", ["key"] = c.Index.ToString(CultureInfo.InvariantCulture) }));
            }
            else
            {
                var to = changes.Where(c => c.Change == "level").ToDictionary(c => c.Index, c => c.To);
                var order = SortedAfter(l, changes);
                for (var pos = 0; pos < order.Count; pos++)
                {
                    var src = l.Entries[order[pos]];
                    var lvl = to.TryGetValue(order[pos], out var t) ? t : src.Level;
                    if (order[pos] == pos && lvl == src.Level) continue;
                    var cur = l.Entries[pos];
                    if (lvl != cur.Level) ops.Add(Set(id, $"Entries[{pos}].Data.Level", lvl.ToString(CultureInfo.InvariantCulture)));
                    if (src.Ref != cur.Ref) ops.Add(Set(id, $"Entries[{pos}].Data.Reference", m.HouseCarlId(src.Ref)));
                    if (src.Count != cur.Count) ops.Add(Set(id, $"Entries[{pos}].Data.Count", src.Count.ToString(CultureInfo.InvariantCulture)));
                }
                for (var i = l.Entries.Count - 1; i >= order.Count; i--)
                    ops.Add(new JsonObject { ["formid"] = id, ["field_path"] = "Entries", ["op"] = "Remove", ["key"] = i.ToString(CultureInfo.InvariantCulture) });
            }
            if (ops.Count > 0) edits.Add((ops, m.Masters(l.Plugin)));
        }
        foreach (var s in r.Stats)
        {
            var id = m.HouseCarlId(s.Item);
            var weap = s.Sig == "WEAP";
            var ops = new List<JsonObject>
            {
                Set(id, weap ? "BasicStats.Weight" : "Weight", s.WeightTo.ToString("R", CultureInfo.InvariantCulture)),
                Set(id, weap ? "BasicStats.Value" : "Value", s.ValueTo.ToString(CultureInfo.InvariantCulture)),
                weap ? Set(id, "BasicStats.Damage", s.ThirdTo.ToString(CultureInfo.InvariantCulture))
                    : Set(id, "ArmorRating", (s.ThirdTo / 100.0).ToString("0.##", CultureInfo.InvariantCulture)),
            };
            edits.Add((ops, m.Masters(s.Plugin)));
        }
        return XfixCommon.SplitByMasters(edits).Select(p => p.SelectMany(o => o).ToList()).ToList();
    }

    private static JsonObject Set(string id, string path, string value) =>
        new() { ["formid"] = id, ["field_path"] = path, ["op"] = "Set", ["value"] = value };

    /// <summary>Duke's "Relevel Gear - Needs Classification.txt", with Concord's way to classify (RelevelSettings.UserWeapon /
    /// UserArmor) named instead of the script's UserClassifications.</summary>
    public static List<string> NeedsClassification(RelevelResult r)
    {
        var rep = new List<string>
        {
            "Relevel Gear - materials that need classifying",
            "Nothing was changed. Classify each keyword (weapon -> a weapon group, armor -> an armor group, or its own level), then run again.",
            "",
        };
        if (r.Unknown.Count > 0)
        {
            rep.Add($"=== UNKNOWN MATERIAL KEYWORDS ({r.Unknown.Count}) ===");
            foreach (var u in r.Unknown)
            {
                rep.Add("");
                rep.Add($"{(u.Sig == "WEAP" ? "Weapon keyword: " : "Armor keyword:  ")}{u.Keyword}   ({u.Count} items)");
                rep.AddRange(u.Samples.Select(s => "    e.g. " + s));
            }
            rep.Add("");
        }
        if (r.NoMaterial.Count > 0)
        {
            rep.Add($"=== GEAR WITH NO MATERIAL KEYWORD ({r.NoMaterial.Count}) ===");
            rep.AddRange(r.NoMaterial.Select(n => "  " + n));
        }
        return rep;
    }

    public static List<string> LogLines(RelevelModel m, RelevelResult r, RelevelSettings s)
    {
        var log = new List<string> { s.DryRun ? "Relevel Gear log (DRY RUN, nothing edited)" : "Relevel Gear log (plan; the patch is written only through houseCARL)" };
        foreach (var st in r.Stats)
            log.Add($"  STATS {st.Group} {st.Type}: {st.Label}: weight {st.WeightFrom:0.##} -> {st.WeightTo:0.##}, value {st.ValueFrom} -> {st.ValueTo}, " +
                    (st.Sig == "WEAP" ? $"damage {st.ThirdFrom} -> {st.ThirdTo}" : $"armor {st.ThirdFrom / 100.0:0.##} -> {st.ThirdTo / 100.0:0.##}"));
        foreach (var g in r.Changes.GroupBy(c => c.List))
        {
            var l = m.Lists[g.Key];
            log.Add($"LIST {l.EditorId} [{m.FormKey(l.Key)}] ({l.Plugin})");
            foreach (var c in g)
                log.Add(c.Change == "remove" ? $"    removed (named/owned item)  {c.ItemLabel}" : $"    {c.From} -> {c.To}  {c.ItemLabel}");
            if (r.NeedsSort.Contains(l.Key)) log.Add("    note: entries carry extra data; sort this list by level by hand after the patch is written");
        }
        return log;
    }

    public static string Summary(RelevelResult r) => r.Halted
        ? $"Relevel Gear stopped: {r.Unknown.Count} unknown material keyword(s), {r.NoMaterial.Count} item(s) with no material keyword; nothing was planned (see Needs Classification)"
        : $"Relevel Gear: {r.ListsChecked:N0} lists checked ({r.ListsSkipped:N0} left alone), {r.ListsChanged:N0} lists to change, " +
          $"{r.Changes.Count(c => c.Change == "level"):N0} entries releveled, {r.Removed:N0} named items out of random lists, {r.Stats.Count:N0} items with stat changes";

    public static JsonObject ToJson(RelevelModel m, RelevelResult r, RelevelSettings s) => new()
    {
        ["port"] = Port,
        ["credit"] = Credit,
        ["alternative"] = Alternative,
        ["optIn"] = true,
        ["dryRun"] = s.DryRun,
        ["pluginsEdited"] = false,
        ["settings"] = new JsonObject
        {
            ["levelScale"] = s.LevelScale, ["roundUpTo"] = s.RoundUpTo, ["enchantedOffset"] = s.EnchantedOffset,
            ["adjustItemStats"] = s.AdjustItemStats, ["adjustSublistEntries"] = s.AdjustSublistEntries, ["skipUseAllLists"] = s.SkipUseAllLists,
            ["skipTieredUniqueLists"] = s.SkipTieredUniqueLists, ["skipListWords"] = s.SkipListWords, ["bossListWords"] = s.BossListWords,
            ["haltOnUnknownMaterial"] = s.HaltOnUnknownMaterial, ["haltOnNoMaterial"] = s.HaltOnNoMaterial, ["sublistDepth"] = s.SublistDepth,
            ["daedricLevel"] = ScaledLevel(75, s),
        },
        ["summary"] = Summary(r),
        ["halted"] = r.Halted,
        ["listsChecked"] = r.ListsChecked,
        ["listsSkipped"] = r.ListsSkipped,
        ["listsChanged"] = r.ListsChanged,
        ["itemsChecked"] = r.ItemsChecked,
        ["changes"] = new JsonArray(r.Changes.Select(c => (JsonNode)new JsonObject
        {
            ["list"] = m.FormKey(c.List), ["listEditorId"] = c.ListEditorId, ["plugin"] = c.Plugin, ["index"] = c.Index,
            ["item"] = c.ItemLabel, ["change"] = c.Change, ["from"] = c.From, ["to"] = c.To,
        }).ToArray()),
        ["stats"] = new JsonArray(r.Stats.Select(st => (JsonNode)new JsonObject
        {
            ["item"] = st.Label, ["sig"] = st.Sig, ["group"] = st.Group, ["type"] = st.Type,
            ["weight"] = new JsonArray(st.WeightFrom, st.WeightTo), ["value"] = new JsonArray(st.ValueFrom, st.ValueTo),
            [st.Sig == "WEAP" ? "damage" : "armorRatingX100"] = new JsonArray(st.ThirdFrom, st.ThirdTo),
        }).ToArray()),
        ["needsClassification"] = new JsonObject
        {
            ["unknownKeywords"] = new JsonArray(r.Unknown.Select(u => (JsonNode)new JsonObject
            {
                ["sig"] = u.Sig, ["keyword"] = u.Keyword, ["count"] = u.Count, ["samples"] = new JsonArray(u.Samples.Select(x => (JsonNode)x).ToArray()),
            }).ToArray()),
            ["noMaterial"] = new JsonArray(r.NoMaterial.Select(x => (JsonNode)x).ToArray()),
        },
        ["skippedLists"] = new JsonArray(r.Skipped.Select(x => (JsonNode)new JsonObject { ["list"] = m.FormKey(x.List), ["editorId"] = x.EditorId, ["reason"] = x.Reason }).ToArray()),
        ["needsSort"] = new JsonArray(r.NeedsSort.Select(k => (JsonNode)m.FormKey(k)).ToArray()),
    };

    public static string Render(RelevelModel m, RelevelResult r, RelevelSettings s, string where)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Relevel Gear (concord xfix {Port}, opt-in)");
        sb.AppendLine();
        sb.AppendLine($"{where}. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        sb.AppendLine();
        sb.AppendLine($"Credit: {Credit}");
        sb.AppendLine();
        sb.AppendLine("This changes game balance and is never run by default. " + Alternative);
        sb.AppendLine(s.DryRun ? "Dry run: this is a preview; nothing was written anywhere but this report."
            : "Plan: the houseCARL edit manifest is written beside this report; no plugin was edited (a new patch is made only through houseCARL, enabling it is the step).");
        sb.AppendLine();
        sb.AppendLine($"Level curve: scale x{s.LevelScale.ToString(CultureInfo.InvariantCulture)}, round up to {s.RoundUpTo}, enchanted +{s.EnchantedOffset} " +
                      $"(Iron 1, Steel {ScaledLevel(10, s)}, Dwarven {ScaledLevel(25, s)}, Glass {ScaledLevel(60, s)}, Ebony {ScaledLevel(65, s)}, Daedric {ScaledLevel(75, s)}).");
        sb.AppendLine();
        sb.AppendLine(Summary(r) + ".");
        sb.AppendLine();
        if (r.Halted)
        {
            sb.AppendLine("Needs Classification:");
            foreach (var line in NeedsClassification(r).Skip(3)) sb.AppendLine(line);
            return sb.ToString();
        }
        if (r.Unknown.Count > 0 || r.NoMaterial.Count > 0)
            sb.AppendLine($"Unclassified gear left untouched: {r.Unknown.Count} keyword(s), {r.NoMaterial.Count} item(s).\n");
        if (r.Changes.Count == 0 && r.Stats.Count == 0) sb.AppendLine("Every list already matches the tables, so nothing would change.");
        foreach (var line in LogLines(m, r, s).Skip(1).Take(400)) sb.AppendLine(line);
        if (r.Skipped.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Lists left alone:");
            foreach (var x in r.Skipped.Take(100)) sb.AppendLine($"- {x.EditorId} [{m.FormKey(x.List)}]: {x.Reason}");
        }
        if (m.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {m.Unreadable.Count} plugin(s): {string.Join(", ", m.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
