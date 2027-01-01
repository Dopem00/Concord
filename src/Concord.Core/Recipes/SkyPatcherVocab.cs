namespace Concord.Core.Recipes;

/// <summary>One SkyPatcher record type as the bundled grammar documents it (housecarl:skypatcher-authoring, SkyPatcher
/// 8.0.1): its subfolder, its [Patcher] toggle, its direct-list filters, and every filter and operation key with the kind
/// of value it takes. Only keys written here are written by a recipe: SkyPatcher ignores a key it does not know without a
/// word, so a misspelt filter can patch every record of the type.</summary>
public sealed record SkyType(string Name, string Sig, string Folder, string Toggle, string[] Direct, Dictionary<string, string> Filters,
    Dictionary<string, string> Ops)
{
    /// <summary>Its EditorIDs need no powerofthree's Tweaks (the game keeps them: races, cells).</summary>
    public bool OwnEditorIds => Name is "race" or "raceHook" or "cell";
}

/// <summary>The SkyPatcher vocabulary. Value kinds: f forms (an EditorID needs po3 Tweaks), k forms whose EditorIDs the game
/// keeps (keywords, races, voice types, music types, cells, globals), o FormID only (Plugin|ID), n number, b true/false,
/// t a name (~Name~), s text substrings, p plugin names, i biped slot indexes 0-31, x compound (the ~ / = shapes; only the
/// generic checks), q compound of FormIDs only, e:NAME one or more values of an enum.</summary>
public static class SkyPatcherVocab
{
    public const string Corpus = "8.0.1";

    /// <summary>Keys the corpus dates: the SkyPatcher version they need.</summary>
    public static readonly Dictionary<string, string> Since = new()
    {
        ["filterByTemplate"] = "8.0.0", ["filterByTemplateFlagExclude"] = "8.0.0", ["filterByType"] = "8.0.1",
        ["filterByPCLevelMult"] = "8.0.1", ["filterByAutoCalc"] = "8.0.1", ["filterByEssential"] = "8.0.1", ["filterByProtected"] = "8.0.1",
        ["filterByNameContains"] = "7.1.0", ["filterByNameContainsOr"] = "7.1.0", ["filterByNameContainsExcluded"] = "7.1.0",
    };

    /// <summary>Keys the corpus names but does not vouch for: refused with the reason.</summary>
    public static readonly Dictionary<string, string> Unverified = new()
    {
        ["filterByHasAmmoFromWeaponList"] = "the corpus says it is not in the 8.0.1 article and unproven against the DLL",
        ["critPercentMult"] = "the corpus marks it unverified against the DLL (it may set the field rather than multiply it)",
        ["raceAttack"] = "SkyPatcher 8.0.1 reads it but does nothing with it",
        ["changeBaseObject"] = "SkyPatcher 8.0.1 reads it but does nothing with it",
        ["addTemplateKeywords"] = "SkyPatcher 8.0.1 reads it but does nothing with it",
    };

    public static readonly Dictionary<string, string[]> Enums = new()
    {
        ["cast"] = ["concentration", "constanteffect", "fireandforget", "scroll"],
        ["delivery"] = ["aimed", "self", "targetactor", "targetlocation", "touch"],
        ["resist"] = ["resistdisease", "resistfire", "resistfrost", "resistmagic", "resistshock"],
        ["skills"] = ["alchemy", "alteration", "block", "conjuration", "destruction", "enchanting", "heavyarmor", "illusion", "lightarmor",
            "lockpicking", "marksman", "onehanded", "pickpocket", "restoration", "smithing", "sneak", "speechcraft", "twohanded"],
        ["combat"] = ["onehanded", "twohanded", "marksman", "destruction", "illusion", "conjuration", "alteration", "restoration"],
        ["soul"] = ["petty", "lesser", "common", "greater", "grand", "null"],
        ["archetype"] = ["absorb", "accumulatemagnitude", "valuemodifier", "script", "dispel", "curedisease", "dualvaluemodifier", "calm",
            "demoralize", "frenzy", "disarm", "commandsummoned", "invisibility", "light", "darkness", "nighteye", "lock", "open", "boundweapon",
            "summoncreature", "detectlife", "telekinesis", "paralysis", "reanimate", "soultrap", "turnundead", "guide", "werewolffeed",
            "cureparalysis", "cureaddiction", "curepoison", "concussion", "valueandparts", "stagger", "peakvaluemodifier", "cloak", "werewolf",
            "slowtime", "rally", "enhanceweapon", "spawnhazard", "etherealize", "banish", "spawnscriptedref", "disguise", "grabactor", "vampirelord"],
        ["av"] = ["aggression", "confidence", "energy", "morality", "mood", "assistance", "onehanded", "twohanded", "archery", "block", "smithing",
            "heavyarmor", "lightarmor", "pickpocket", "lockpicking", "sneak", "alchemy", "speech", "alteration", "conjuration", "destruction",
            "illusion", "restoration", "enchanting", "health", "magicka", "stamina", "healrate", "magickarate", "staminarate", "speedmult",
            "inventoryweight", "carryweight", "criticalchance", "meleedamage", "unarmeddamage", "mass", "voicepoints", "voicerate", "damageresist",
            "poisonresist", "resistfire", "resistshock", "resistfrost", "resistmagic", "resistdisease", "perceptioncondition", "endurancecondition",
            "leftattackcondition", "rightattackcondition", "leftmobilitycondition", "rightmobilitycondition", "braincondition", "paralysis",
            "invisibility", "nightvision", "wardpower", "rightitemcharge", "armorperks", "shieldperks", "warddeflection", "variable01", "variable02",
            "variable03", "variable04", "variable05", "variable06", "variable07", "variable08", "variable09", "variable10", "bowstaggerbonus",
            "telekinesis", "favoractive", "favorsperday", "favorsperdaytimer", "leftitemcharge", "absorbchance", "blindness", "fame", "infamy",
            "jumpingbonus", "onehandedmodifier", "twohandedmodifier", "marksmanmodifier", "blockmodifier", "smithingmodifier", "heavyarmormodifier",
            "lightarmormodifier", "pickpocketmodifier", "lockpickingmodifier", "sneakingmodifier", "alchemymodifier", "speechcraftmodifier",
            "alterationmodifier", "conjurationmodifier", "destructionmodifier", "illusionmodifier", "restorationmodifier", "enchantingmodifier",
            "dragonrend", "attackdamagemult", "healratemult", "magickaratemult", "staminaratemult", "werewolfperks", "vampireperks",
            "grabactoroffset", "grabbed", "deprecated05", "reflectdamage"],
        ["anim"] = ["handtohandmelee", "onehandsword", "onehanddagger", "onehandaxe", "onehandmace", "twohandsword", "twohandaxe", "bow", "staff", "crossbow"],
        ["hit"] = ["normal", "dismember", "explode", "no"],
        ["sound"] = ["loud", "normal", "silent", "veryloud", "quiet"],
        ["armorclass"] = ["heavy", "light", "clothing"],
        ["armortype"] = ["lightarmor", "heavyarmor", "clothing"],
        ["armorflags"] = ["nonplayable", "shield"],
        ["ammoflags"] = ["ignoresnormalweaponresistance", "nonplayable", "nonbolt"],
        ["bookflags"] = ["advancesactorvalue", "canttake", "teachesspell", "hasbeenread"],
        ["booktype"] = ["booktome", "notescroll"],
        ["enchflags"] = ["costoverride", "extendduration"],
        ["spellflags"] = ["costoverride", "fooditem", "extendduration", "pcstartspell", "instantcast", "ignoreloscheck", "ignoreresistance", "noabsorb", "nodualcastmods"],
        ["factionflags"] = ["hiddenfromnpc", "specialcombat", "playerisexpelled", "playerisenemy", "trackcrime", "ignorescrimes_murder",
            "ignorescrimes_assult", "ignorescrimes_stealing", "ingorescrimes_trespass", "donotreportcrimesagainstmembers", "crimegold_usedefaults",
            "ignorescrimes_pickpocket", "vendor", "canbeowner", "ignorescrimes_werewolf"],
        ["mgefflags"] = ["hostile", "recover", "detrimental", "snaptomesh", "nohitevent", "dispelwithkeywords", "noduration", "nomagnitude", "noarea",
            "fxpersist", "goryvisuals", "hideinui", "norecast", "poweraffectsmagnitude", "poweraffectsduration", "painless", "nohiteffect", "nodeathdispel"],
        ["lightflags"] = ["dynamic", "cancarry", "negative", "flicker", "deepcopy", "offbydefault", "flickerslow", "pulse", "pulseslow", "spotlight",
            "spotshadow", "hemishadow", "omnishadow", "portalstrict"],
        ["projflags"] = ["hitscanexplosion", "explosionalttrigger", "muzzleflash", "canturnoff", "canpickup", "supersonic", "pinslimbs",
            "passsmtransparent", "disablecombataimcorrection", "continuousupdate"],
        ["projtype"] = ["missile", "grenade", "beam", "flamethrower", "cone", "barrier", "arrow"],
        ["npcflags"] = ["female", "essential", "ischargenfacepreset", "respawn", "autocalcstats", "unique", "doesntaffectstealthmeter", "pclevelmult",
            "usestemplate", "calcfalltemplates", "protected", "norumors", "summonable", "doesntbleed", "bleedoutoverride", "oppositegenderanims",
            "simpleactor", "loopedscript", "noactivation", "loopedaudio", "isghost", "invulnerable"],
        ["templateflags"] = ["traits", "stats", "factions", "spells", "aidata", "aipackages", "unused", "basedata", "inventory", "script",
            "aidefpacklist", "attackdata", "keywords", "copiedtemplate"],
        ["gender"] = ["female", "male"],
        ["yesno"] = ["yes", "no", "true", "false", "none"],
        ["aggression"] = ["calmed", "unaggressive", "aggressive", "veryaggressive", "frenzied"],
        ["assistance"] = ["helpsnobody", "helpsallies", "helpsfriends"],
        ["confidence"] = ["cowardly", "cautious", "average", "brave", "foolhardy"],
        ["mood"] = ["neutral", "angry", "fear", "happy", "sad", "surprised", "puzzled", "disgusted"],
        ["morality"] = ["anycrime", "violenceagainstenemy", "propertycrimeonly", "nocrime"],
        ["weaponrestrict"] = ["boundweapon"],
        ["inherit"] = ["ambientcolor", "directionalcolor", "fogcolor", "fognear", "fogfar", "directionalrotation", "directionalfade", "clipdistance",
            "fogpower", "fogmax", "lightfadedistances"],
        ["cellflags"] = ["isinteriorcell", "haswater", "cantravelfromhere", "nolodwater", "hastempdata", "publicarea", "handchanged", "showsky",
            "useskylighting", "warntoleave"],
    };

    /// <summary>"a:f b:n" -> {a: f, b: n}; "x/Or/Excluded:k" expands the shorthand to x, xOr, xExcluded.</summary>
    private static Dictionary<string, string> K(string spec)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in spec.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = item.IndexOf(':');
            var kind = item[(colon + 1)..];
            var parts = item[..colon].Split('/');
            d[parts[0]] = kind;
            foreach (var suffix in parts.Skip(1)) d[parts[0] + suffix] = kind;
        }
        return d;
    }

    private const string Bounds = "minX:n minY:n minZ:n maxX:n maxY:n maxZ:n";
    private const string Textures = "alternateTexturesToAdd:x alternateTexturesToRemove:x alternateTexturesClear:b model:x";
    private const string Kw = "keywordsToAdd:k keywordsToRemove:k";
    private const string Mgefs = "mgefsToAdd:x mgefsToChange:x mgefsToChangeAdd:x mgefsToRemove:f";
    private const string Edid = "filterByEditorIdContains/Or/Excluded:s";
    private const string Kwf = "filterByKeywords/Or/Excluded:k";
    private const string Stats = "weight:n weightMult:n value:n valueMult:n";

    private static readonly string[] RaceValues = ["heightMale", "heightFemale", "weightMale", "weightFemale", "baseMass", "baseCarryweight",
        "startingHealth", "startingStamina", "startingMagicka", "regenHealth", "regenStamina", "regenMagicka", "damageUnarmed", "reachUnarmed",
        "accelerationRate", "decelerationRate", "accelerationAngularRate", "aimAngleTolerance"];

    private static string CellColors()
    {
        var l = new List<string>();
        foreach (var c in new[] { "Red", "Green", "Blue" })
        {
            l.AddRange([$"ambient{c}:n", $"directional{c}:n", $"fogColorNear{c}:n", $"directionalAmbientSpecular{c}:n"]);
            foreach (var axis in new[] { "X", "Y", "Z" })
                foreach (var m in new[] { "Min", "Max" }) l.Add($"directionalAmbient{axis}{m}{c}:n");
        }
        return string.Join(' ', l);
    }

    private static SkyType T(string name, string sig, string folder, string toggle, string direct, string filters, string ops) =>
        new(name, sig, folder, toggle, direct.Split(' ', StringSplitOptions.RemoveEmptyEntries), K(filters), K(ops));

    /// <summary>The 28 documented record types (Object Modification has no grammar: refused).</summary>
    public static readonly SkyType[] Types =
    [
        T("npc", "NPC_", "npc", "iEnableNPCPatching", "filterByNpcs",
            "filterByNpcs:f filterByNpcsExcluded:f filterByModNames:p filterByRaces:k filterByDefaultOutfits:f filterByFactions/Or/Excluded:f " +
            "filterByClass:f filterByClassExclude:f " + Kwf + " " + Edid + " filterByCombatStyle:f filterByTemplate:f filterByGender:e:gender " +
            "filterByPCLevelMult:b filterByAutoCalc:b filterByEssential:b filterByProtected:b filterByTemplateFlagExclude:e:templateflags " +
            "restrictToRaces:k restrictToGender:e:gender restrictToKeywords:k restrictToCombatStyle:f restrictToVoiceType:k restrictToFlags:e:npcflags " +
            "restrictToTemplateFlags:e:templateflags restrictToMaleModelContains:s restrictToSkill:x rvsRestrictToTraits:b",
            "fullName:t shortName:t copyVisualStyle:f setRandomVisualStyle:x addRandomVisualStyle:f haircolor:f level:n calcLevelMin:n calcLevelMax:n " +
            "setPcLevelMult:x setAutoCalcStats:e:yesno setEssential:e:yesno setProtected:e:yesno levelRange:x changeStats:x healthBonus:n " +
            "magickaBonus:n staminaBonus:n changeSkills:x speedMultiplier:n clearClassFromAttributes:b setFlags:e:npcflags removeFlags:e:npcflags " +
            "setTemplateFlags:e:templateflags removeTemplateFlags:e:templateflags objectsToAdd:q addOnceToInventory:x objectsToReplace:x " +
            "objectsToRemove:f removeInventoryObjectsByKeywords:k removeInventoryObjectsByCount:x clearInventory:b factionsToAdd:q " +
            "factionsToRemove:f " + Kw + " perksToAdd:f spellsToAdd:f spellsToRemove:f levSpellsToAdd:f levSpellsToRemove:f shoutsToAdd:f " +
            "shoutsToRemove:f setRandomCombatStyle:f race:k voiceType:k class:f skin:f deathItem:f outfitDefault:f outfitSleep:f weight:n height:n " +
            "setAggression:e:aggression setAssistance:e:assistance setConfidence:e:confidence setMood:e:mood setMorality:e:morality " +
            "aggressionRadiusBehavior:b aggressionRadiusRanges:x attackDataToAdd:x attackDataToChange:x attackDataToRemove:x"),
        T("weapon", "WEAP", "weapon", "iEnableWeaponPatching", "filterByWeapons",
            "filterByWeapons:f filterByWeaponsExcluded:f filterByModNames:p " + Kwf + " " + Edid + " filterByFirstPersonModelOr:f " +
            "filterBySkills:e:combat filterByAnimationTypeOr:e:anim hasPlugins:p hasPluginsOr:p restrictToSkills:e:combat " +
            "restrictToFlags:e:weaponrestrict filterByNameContains/Or/Excluded:s",
            "fullName:t animationType:e:anim skillType:e:skills attackDamage:n attackDamageMult:n attackDamageToAdd:n bashDamage:n critDamage:n " +
            "critDamageToAdd:n critDamageMult:n critDamageSetToBase:b " + Stats + " speed:n speedMult:n reach:n rangeMin:n rangeMax:n stagger:n " +
            "enchantAmount:n model:x modelFirstPerson:x equipSound:f unequipSound:f attackFailSound:f impactDataSet:f altBlockMaterialType:f " +
            "blockBashImpactDataSet:f equipSlot:f templateWeapon:f objectEffect:f weaponHitType:e:hit soundLevel:e:sound " + Kw + " mirrorWeapon:f " +
            Bounds + " attackDamageMatch:f valueMatch:f dwMatch:f acswMatch:f"),
        T("armor", "ARMO", "armor", "iEnableArmorPatching", "filterByArmors",
            "filterByArmors:f filterByArmorsExcluded:f filterByModNames:p filterByArmorTypes/Excluded:e:armorclass " + Kwf + " " +
            "filterByBipedSlots/Or/Excluded:i " + Edid + " filterByNameContains/Or/Excluded:s filterByArmorAddons/Or/Excluded:x hasPlugins:p " +
            "hasPluginsOr:p restrictToBipedSlots:i restrictToKeywords:k",
            "fullName:t damageResist:n damageResistMultiply:n damageResistMatch:f dwMatch:f enchantAmount:n " + Stats + " armorType:e:armortype " +
            "objectEffect:f equipSlot:f templateArmor:f altBlockMaterialType:f blockBashImpactDataSet:f pickUpSound:f putDownSound:f modelMatch:f " +
            "mirrorArmor:f armorAddonsToAdd:f armorAddonsToRemove:f clearArmorAddons:b bipedSlotsToAdd:i bipedSlotsToRemove:i " + Kw + " " +
            "setFlags:e:armorflags removeFlags:e:armorflags " + Bounds + " reCalcArmorRating:x reCalcArmorRatingv2:x valueMatch:f armaRaceToAdd:x " +
            "modelMale:x modelFemale:x"),
        T("ammo", "AMMO", "ammo", "iEnableAmmoPatching", "filterByAmmos",
            "filterByAmmos:f filterByAmmosExcluded:f filterByModNames:p filterByAlternateTextures:x " + Edid + " filterByWeightLessThan:n " +
            "hasPlugins:p hasPluginsOr:p restrictToBolts:b " + Kwf,
            "fullName:t attackDamage:n attackDamageMult:n attackDamageToAdd:n range:n rangeMult:n speed:n speedMult:n gravity:n gravityMult:n " +
            Stats + " setNewProjectile:f " + Kw + " " + Textures + " setFlags:e:ammoflags removeFlags:e:ammoflags addToFormList:x"),
        T("spell", "SPEL", "spell", "iEnableSpellPatching", "filterBySpells",
            "filterBySpells:f filterBySpellsExcluded:f filterByModNames:p " + Kwf + " filterByMgefs/Or/Excluded:f " + Edid + " " +
            "restrictToCastingType:e:cast filterByFlags/Or/Excluded:e:spellflags filterByCastingPerk:f filterByType:x restrictToSchool:x",
            "fullName:t setFlags:e:spellflags removeFlags:e:spellflags " + Kw + " " + Mgefs + " baseCost:n halfCostPerk:f castType:e:cast " +
            "chargeTime:n clear:b mgefsToChangeFirst:x mgefsToChangeDamageHealthEffects:x equipSlot:f"),
        T("scroll", "SCRL", "scroll", "iEnableScrollPatching", "filterByScrolls",
            "filterByScrolls:f filterByScrollsExcluded:f filterByModNames:p filterByAlternateTextures:x " + Kwf + " filterByMgefs/Or/Excluded:f " +
            Edid + " filterByFlags/Or/Excluded:e:spellflags filterByMinimumSkillLevel:x filterByType:x restrictToCastingType:e:cast restrictToSchool:x",
            "fullName:t " + Stats + " setFlags:e:spellflags removeFlags:e:spellflags " + Kw + " " + Mgefs + " mgefsToChangeFirst:x " +
            "mgefsToChangeDamageHealthEffects:x baseCost:n halfCostPerk:f castType:e:cast chargeTime:n clear:b " + Textures),
        T("enchantment", "ENCH", "enchantment", "iEnableEnchantmentPatching", "filterByEnchs",
            "filterByEnchs:f filterByEnchsExcluded:f filterByModNames:p " + Kwf + " filterByMgefs/Or/Excluded:f " + Edid,
            "fullName:t setFlags:e:enchflags removeFlags:e:enchflags " + Kw + " " + Mgefs + " baseCost:n castType:e:cast chargeTime:n " +
            "enchantmentAmount:n clear:b"),
        T("magicEffect", "MGEF", "magicEffect", "iEnableMagicEffectPatching", "filterByMgefs",
            "filterByMgefs:f filterByMgefsExcluded:f filterByModNames:p filterByModNamesExcluded:p modNamesExcluded:p " + Kwf + " " + Edid + " " +
            "filterByArchetypes:e:archetype filterBySounds:x effectShadersExcluded:f modNamesLastOverriddenExcluded:p " +
            "filterByModNamesLastOverriddenExcluded:p filterByDamageHealthMgefs:b restrictToCastingType:e:cast restrictToDeliveryType:e:delivery " +
            "restrictToActorValue:e:av restrictToResistType:e:resist restrictToAreaEffects:b restrictToDetrimentalEffects:b restrictToMagicSkill:x",
            "fullName:t minimumSkillLevel:n spellmakingCastingTime:n spellmakingArea:n baseCost:n skillUsageMult:n castingType:e:cast " +
            "projectile:f enchantArt:f castingArt:f impactDataSet:f enchantShader:f hitShader:f removeEdgeGlow:b perkToApply:f " +
            "setFlags:e:mgefflags removeFlags:e:mgefflags " + Kw + " soundsToChange:x magicItemDescription:x"),
        T("ingestible", "ALCH", "ingestible", "iEnableIngestiblePatching", "filterByAlchs",
            "filterByAlchs:f filterByAlchsExcluded:f filterByModNames:p filterByAlternateTextures:x " + Kwf + " filterByMgefs/Or/Excluded:f " +
            Edid + " filterByType:x",
            "fullName:t " + Kw + " " + Mgefs + " weight:n value:n clear:b " + Textures + " mgefsToChangeFirst:x mgefsToChangeDamageHealthEffects:x"),
        T("ingredient", "INGR", "ingredient", "iEnableIngredientPatching", "filterByIngs",
            "filterByIngs:f filterByIngsExcluded:f filterByModNames:p filterByAlternateTextures:x " + Kwf + " filterByMgefs/Or/Excluded:f filterByType:x",
            "fullName:t " + Kw + " " + Mgefs + " " + Stats + " clear:b " + Textures),
        T("book", "BOOK", "book", "iEnableBookPatching", "filterByBooks",
            "filterByBooks:f filterByBooksExcluded:f filterByModNames:p filterByAlternateTextures:x filterByCastingPerk:f " +
            "filterByFlags:e:bookflags " + Kwf + " " + Edid + " filterBySpellKeywordsOr:k",
            "fullName:t " + Stats + " " + Kw + " pickUpSound:f putDownSound:f inventoryArt:f teachSpell:f teachSkill:e:skills " +
            "setFlags:e:bookflags removeFlags:e:bookflags type:e:booktype " + Textures + " " + Bounds),
        T("misc", "MISC", "misc", "iEnableMiscPatching", "filterByMiscs",
            "filterByMiscs:f filterByMiscsExcluded:f filterByModNames:p filterByAlternateTextures:x " + Kwf + " " + Edid,
            "fullName:t " + Stats + " " + Kw + " pickUpSound:f putDownSound:f " + Textures),
        T("soulGem", "SLGM", "soulGem", "iEnableSoulGemPatching", "filterBySoulGems",
            "filterBySoulGems:f filterBySoulGemsExcluded:f filterByModNames:p filterByAlternateTextures:x",
            "fullName:t " + Stats + " " + Kw + " pickUpSound:f putDownSound:f currentSoul:e:soul soulCapacity:e:soul " + Textures),
        T("outfit", "OTFT", "outfit", "iEnableOutfitPatching", "filterByOutfits",
            "filterByOutfits:f filterByModNames:p filterByForms:f filterByFormsOr:f filterByFormsExclude:f",
            "formsToAdd:f formsToRemove:f formsToReplace:x clear:b"),
        T("formList", "FLST", "formList", "iEnableFormlistPatching", "filterByFormLists",
            "filterByFormLists:f filterByModNames:p",
            "formsToAdd:f formsToRemove:f formsToReplace:x clear:b"),
        T("leveledList", "LVLI", "leveledList", "iEnableLeveledListPatching", "filterByLLs filterByLLNPCs",
            "filterByLLs:f filterByLLNPCs:f noFilterLL:b noFilterLLNPC:b " + Edid,
            "addToLLs:x addOnceToLLs:x removeFromLLs:x removeObjectsByKeyword:k objectMultCount:x formsToReplace:q chanceNone:n chanceGlobal:k " +
            "clear:b calcForLevel:b calcEachItem:b calcLevelAndEachItem:b calcUseAll:b clearFlags:b"),
        T("container", "CONT", "container", "iEnableContainerPatching", "filterByContainers",
            "filterByContainers:f " + Edid + " filterByModNames:p",
            "addToContainers:x addOnceToContainers:x objectMultCount:x removeFromContainers:f removeContainerObjectsByCount:x " +
            "removeContainerObjectsByKeywords:k replaceInContainers:x clear:b"),
        T("constructibleObject", "COBJ", "constructibleObject", "iEnableConstructibleObjectPatching", "filterByCobjs",
            "filterByCobjs:f filterByCobjsExcluded:f filterByIngredients/Or/Excluded:f " + Kwf + " filterByWorkBenchKeywords:k " +
            "filterWorkbenchKeywordsExcluded:k filterByWorkbenchKeywordsExcluded:k " + Edid + " filterByModNames:p",
            "workbenchKeyword:k createdObject:f count:n countMult:n addToCobjs:x removeFromCobjs:f removeFromCobjsByCount:x changeCobjsCount:x " +
            "changeCobjsCountByMult:n replaceInCobjs:x clear:b " + Kw + " restrictToKeywords:k addToCobjsAdjusted:x"),
        T("cell", "CELL", "cell", "iEnableCellPatching", "filterByCells",
            "filterByCells:k filterByCellsExcluded:k skipRecordByLightingTemplateFromMod:p skipRecordByModNameContains:s filterByLocations:f " +
            "filterByAcousticSpace:f filterByMusicType:k filterBySkyRegion:f filterByImageSpace:f",
            "fogNear:n fogFar:n fogPower:n clipDist:n directionalXY:n directionalZ:n " + CellColors() + " lightingTemplate:f acousticSpace:f " +
            "musicType:k skyRegion:f imageSpace:f encounterZone:f waterType:f waterHeight:x setInheritanceFlags:e:inherit " +
            "removeInheritanceFlags:e:inherit setCellFlags:e:cellflags removeCellFlags:e:cellflags fullName:t location:f"),
        T("location", "LCTN", "location", "iEnableLocationPatching", "filterByLocations",
            "filterByLocations:f filterByLocationsExcluded:f filterByModNames:p " + Kwf + " filterByMusicType:k filterByParentLocation:f " +
            "filterByUnreportedCrimeFaction:f " + Edid,
            "fullName:t " + Kw + " musicType:k unreportedCrimeFaction:f parentLocation:f"),
        T("encounterZone", "ECZN", "encounterzone", "iEnableEncounterZonePatching", "filterByEncounterZones",
            "filterByEncounterZones:f filterByEncounterZonesExcluded:f filterByModNames:p " + Edid,
            "minLevel:n minLevelAdd:n minLevelMult:n maxLevel:n maxLevelAdd:n maxLevelMult:n location:f"),
        T("reference", "REFR", "reference", "iEnableReferencePatching", "filterByRefs",
            "filterByRefs:o filterByRefsExcluded:o",
            "disable:b replaceBaseObject:x"),
        T("faction", "FACT", "faction", "iEnableFactionPatching", "filterByFactions",
            "filterByFactions:f filterByFactionsExcluded:f filterByModNames:p",
            "setFlags:e:factionflags removeFlags:e:factionflags relationshipToAdd:x relationshipToChange:x relationshipToRemove:x"),
        T("movementType", "MOVT", "movementType", "iEnableMovementTypePatching", "filterByMovementTypes",
            "filterByMovementTypes:f filterByMovementTypesExcluded:f filterByModNames:p",
            "walkLeft:n runLeft:n walkRight:n runRight:n walkForward:n runForward:n walkBack:n runBack:n rotateInPlaceWalk:n rotateInPlaceRun:n " +
            "rotateWhileMovingRun:n"),
        T("projectile", "PROJ", "projectile", "iEnableProjectilePatching", "filterByProjectiles",
            "filterByProjectiles:f filterByProjectilesExcluded:f filterByModNames:p " + Edid + " filterByAlternateTextures:x",
            "range:n rangeMult:n speed:n speedMult:n gravity:n gravityMult:n sound:f explosion:f type:e:projtype setFlags:e:projflags " +
            "removeFlags:e:projflags " + Textures),
        T("light", "LIGH", "light", "iEnableLightPatching", "filterByLights",
            "filterByLights:f filterByLightsExcluded:f filterByModNames:p " + Edid,
            "radius:n fade:n falloffExponent:n fov:n nearDistance:n time:n color:x flickerPeriod:n flickerIntensityAmplitude:n " +
            "flickerMovementAmplitude:n setFlags:e:lightflags removeFlags:e:lightflags"),
        T("race", "RACE", "race", "iEnableRacePatching", "filterByRaces",
            "filterByRaces:k filterByRacesExcluded:k filterByModNames:p " + Kwf + " filterByMaleModelContains:s filterByFemaleModelContains:s " +
            "filterByVoiceTypeOr:k " + Edid,
            string.Join(' ', RaceValues.SelectMany(v => new[] { v + ":n", v + "Mult:n" })) + " skin:f " + Kw + " spellsToAdd:f spellsToRemove:f " +
            "levSpellsToAdd:f levSpellsToRemove:f shoutsToAdd:f shoutsToRemove:f changeStats:x voiceTypeMale:k voiceTypeFemale:k " +
            "keywordToAddIfKeywordsEIDDoesNotContain:x"),
        T("raceHook", "RACE", "raceHook", "iEnableRaceHookPatching", "filterByRaces",
            "filterByRaces:k filterByRacesExcluded:k filterByModNames:p " + Kwf,
            "attackDataToAdd:x attackDataToChange:x attackDataToRemove:x"),
    ];

    /// <summary>The record type a recipe names: the type name or subfolder in any case, or the xEdit signature (RACE is
    /// the Race patcher; raceHook by name).</summary>
    public static SkyType? Find(string name)
    {
        var n = name.Trim().Replace(" ", "");
        return Types.FirstOrDefault(t => t.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || t.Folder.Equals(n, StringComparison.OrdinalIgnoreCase)) ??
               Types.FirstOrDefault(t => t.Sig.Equals(n, StringComparison.OrdinalIgnoreCase)) ??
               (n.Equals("LVLN", StringComparison.OrdinalIgnoreCase) ? Types.First(t => t.Name == "leveledList") : null) ??
               n.ToLowerInvariant() switch
               {
                   "alchemy" or "potion" => Types.First(t => t.Name == "ingestible"),
                   "cobj" or "recipe" => Types.First(t => t.Name == "constructibleObject"),
                   "leveled list" or "ll" => Types.First(t => t.Name == "leveledList"),
                   "refr" or "placedreference" => Types.First(t => t.Name == "reference"),
                   _ => null,
               };
    }

    /// <summary>A filter key's role (grammar-core §5): direct | finder | narrower | gate | all.</summary>
    public static string Role(SkyType t, string key)
    {
        if (t.Direct.Contains(key)) return "direct";
        if (key is "hasPlugins" or "hasPluginsOr") return "gate";
        if (key is "noFilterLL" or "noFilterLLNPC") return "all";
        if (key.StartsWith("restrictTo", StringComparison.Ordinal) || key.EndsWith("Excluded", StringComparison.Ordinal) ||
            key.EndsWith("Exclude", StringComparison.Ordinal) || key.StartsWith("filterByModNames", StringComparison.Ordinal) ||
            key.StartsWith("skipRecordBy", StringComparison.Ordinal) || key.StartsWith("modNames", StringComparison.Ordinal) ||
            key is "filterByGender" or "filterByPCLevelMult" or "filterByAutoCalc" or "filterByEssential" or "filterByProtected" or "rvsRestrictToTraits")
            return "narrower";
        return "finder";
    }
}
