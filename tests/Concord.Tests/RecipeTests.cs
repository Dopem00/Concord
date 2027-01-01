using System.Text.Json.Nodes;
using Concord.Core.Recipes;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>The recipe writers (DESIGN §51 writing half, item 2, lane w021-recipes): every SPID / KID / SkyPatcher form type
/// and filter section of the bundled grammars, the refusals (a spec the grammar cannot express, a token it lacks, a feature
/// newer than the installed DLL), and the files' placement, plan, apply, read-back, ledger and undo.</summary>
public static class RecipeTests
{
    private static readonly Dictionary<string, string> AllOn = SkyPatcherVocab.Types.ToDictionary(t => t.Toggle, _ => "1")
        .Append(new KeyValuePair<string, string>("iUpdateRefs", "1")).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    private static RecipeContext Ctx(bool tweaks = false, Dictionary<string, string>? ini = null) =>
        new(new HashSet<string>(["Skyrim.esm", "Update.esm", "X.esp", "Mod.esm"], StringComparer.OrdinalIgnoreCase), tweaks, ini ?? AllOn);

    private static RecipeLine C(string json, RecipeContext? ctx = null) => RecipeGrammar.Compose(JsonNode.Parse(json)!.AsObject(), "Test", ctx ?? Ctx());

    private static string L(string json, RecipeContext? ctx = null)
    {
        var r = C(json, ctx);
        Assert.Null(r.Refused, "not refused: " + json);
        return r.Line!;
    }

    private static void No(string json, string why, RecipeContext? ctx = null)
    {
        var r = C(json, ctx);
        Assert.True(r.Refused != null, "refused: " + json + " -> " + r.Line);
        Assert.Contains(why, r.Refused!, "the reason for " + json);
        Assert.Null(r.Line, "a refused recipe has no line");
    }

    // ================================================================ SPID

    [Test]
    public static void Spid_writes_every_form_type_and_the_death_and_final_keys()
    {
        foreach (var (what, key) in new[] { ("keyword", "Keyword"), ("faction", "Faction"), ("perk", "Perk"), ("spell", "Spell"), ("levspell", "LevSpell"),
                     ("leveled spell", "LevSpell"), ("shout", "Shout"), ("package", "Package"), ("item", "Item"), ("skin", "Skin"), ("sleepoutfit", "SleepOutfit"),
                     ("outfit", "Outfit"), ("form", "Form") })
            Assert.Equal($"{key} = Thing", L($$$"""{"id":"a","what":"{{{what}}}","form":"Thing"}"""), what);
        Assert.Equal("DeathItem = Thing", L("""{"id":"a","what":"item","form":"Thing","when":"death"}"""), "a Death line");
        Assert.Equal("FinalOutfit = Thing", L("""{"id":"a","what":"outfit","form":"Thing","final":true}"""), "Final on Outfit");
        Assert.Equal("spid", C("""{"id":"a","what":"perk","form":"Thing"}""").Tool, "SPID is the default tool");
        Assert.Equal("Concord_Test_DISTR.ini", C("""{"id":"a","what":"perk","form":"Thing"}""").File, "flat in Data, _DISTR in the name");
    }

    [Test]
    public static void Spid_writes_forms_suffix_tilde_with_the_load_index_stripped()
    {
        foreach (var f in new[] { "X.esp|0x800", "X.esp|800", "X.esp|01000800", "0x800~X.esp", "00000800 - X.esp" })
            Assert.Equal("Spell = 0x800~X.esp", L($$$"""{"id":"a","what":"spell","form":"{{{f}}}"}"""), f);
        Assert.Equal("Spell = 0x801~X.esp", L("""{"id":"a","what":"spell","form":"X.esp|FE001801"}"""), "an ESL id keeps its last three digits");
    }

    [Test]
    public static void Spid_reproduces_the_grammars_worked_lines()
    {
        Assert.Equal("Perk = 0xBCD2A~Skyrim.esm||BanditFaction|20|-U",
            L("""{"id":"p","what":"perk","form":"Skyrim.esm|0xBCD2A","to":{"faction":"BanditFaction","level":">=20","unique":false}}"""), "SKILL.md line 1");
        Assert.Equal("Keyword = HC_FrostTouched||NordRace||F||50",
            L("""{"id":"k","what":"keyword","form":"HC_FrostTouched","to":{"race":"NordRace","sex":"female"},"chance":50}"""), "SKILL.md line 2");
        Assert.Equal("Keyword = HC_Tag||BanditFaction|10",
            L("""{"id":"d","what":"keyword","form":"HC_Tag","to":{"faction":"BanditFaction","level":">=10"}}"""), "DESIGN §51's example");
    }

    [Test]
    public static void Spid_fills_the_string_filter_section()
    {
        Assert.Equal("Form = X|ActorTypeNPC,Whiterun Guard,*Guard,-Nazeem",
            L("""{"id":"a","what":"form","form":"X","to":{"keyword":"ActorTypeNPC","name":"Whiterun Guard","nameContains":"Guard","not":{"name":"Nazeem"}}}"""), "sugar");
        Assert.Equal("Form = X|ActorTypeNPC+Bandit+ActorTypeGhost,-Nazeem,*Guard,BalgruufTheGreater",
            L("""{"id":"a","what":"form","form":"X","to":{"strings":["ActorTypeNPC+Bandit+ActorTypeGhost","-Nazeem","*Guard"],"editorId":"BalgruufTheGreater"}}"""), "raw terms");
    }

    [Test]
    public static void Spid_fills_the_form_filter_section_with_every_filterable_form()
    {
        var line = L("""
            {"id":"a","what":"form","form":"X","to":{"faction":"BanditFaction","race":["NordRace","ImperialRace"],"class":"CombatWarrior1H",
             "combatStyle":"csHumanMelee","outfit":"BanditOutfit","perk":"Juggernaut00","npc":"Ysolda","voice":"MaleNord","spell":"Flames",
             "skin":"SkinNaked","location":"WhiterunLocation","formList":"MyList","plugin":"X.esp","not":{"faction":"CrimeFactionWhiterun"}}}
            """);
        Assert.Equal("Form = X||BanditFaction,NordRace,ImperialRace,CombatWarrior1H,csHumanMelee,BanditOutfit,Juggernaut00,Ysolda,MaleNord,Flames," +
                     "SkinNaked,WhiterunLocation,MyList,X.esp,-CrimeFactionWhiterun", line, "every filterable form type, a plugin and an exclusion");
        Assert.Equal("Form = X||NordRace+CrimeFactionWhiterun,-BanditFaction,0x801~X.esp",
            L("""{"id":"a","what":"form","form":"X","to":{"forms":["NordRace+CrimeFactionWhiterun","-BanditFaction","X.esp|801"]}}"""), "raw form terms");
        var actor = C("""{"id":"a","what":"form","form":"X","to":{"actor":"X.esp|0x900"}}""");
        Assert.Equal("Form = X||0x900~X.esp", actor.Line, "the Actor filter");
        Assert.Equal("7.3.0", actor.Needs.Values.Single(), "the Actor [ACHR] filter needs SPID 7.3");
    }

    [Test]
    public static void Spid_fills_the_level_trait_count_and_chance_sections()
    {
        foreach (var (given, want) in new[] { (">=10", "10"), ("10", "10"), ("10-20", "10/20"), ("10/20", "10/20"), ("=5", "5/5"), ("<=30", "0/30"), (">9", "10") })
            Assert.Equal($"Form = X|||{want}", L($$$"""{"id":"a","what":"form","form":"X","to":{"level":"{{{given}}}"}}"""), "level " + given);
        Assert.Equal("Form = X|||10,14(50),w1(2/3)",
            L("""{"id":"a","what":"form","form":"X","to":{"level":">=10","skills":[{"skill":"Destruction","level":">=50"},{"skill":"TwoHanded","level":"2-3","weight":true}]}}"""), "skills and skill weight");
        Assert.Equal("Form = X|||17(0/100)", L("""{"id":"a","what":"form","form":"X","to":{"skills":{"17":"0-100"}}}"""), "a skill index");
        Assert.Equal("Form = X||||F/-U/-C", L("""{"id":"a","what":"form","form":"X","to":{"sex":"female","unique":false,"child":false}}"""), "trait words");
        Assert.Equal("Form = X||||M/-U/L/-S/T/-D", L("""{"id":"a","what":"form","form":"X","to":{"traits":"M/-U/L/-S/T/-D"}}"""), "trait letters");
        Assert.Equal("Item = X|||||3", L("""{"id":"a","what":"item","form":"X","count":3}"""), "a count");
        Assert.Equal("Item = SteelArrow|||||10-20", L("""{"id":"a","what":"item","form":"SteelArrow","count":"10-20"}"""), "a count range");
        Assert.Equal("Package = Patrol|||||1", L("""{"id":"a","what":"package","form":"Patrol","index":1}"""), "a package index");
        Assert.Equal("Package = MyList|||||2", L("""{"id":"a","what":"package","form":"MyList","listType":2}"""), "a package list type");
        Assert.Equal("Form = X||||||60", L("""{"id":"a","what":"form","form":"X","chance":60}"""), "a chance");
        Assert.Equal("Form = X||||||33.3!", L("""{"id":"a","what":"form","form":"X","chance":33.3,"deterministic":true}"""), "a deterministic chance");
        Assert.Equal("ExclusiveGroup = Armor Sets|ArmorA,0x802~X.esp",
            L("""{"id":"a","what":"exclusiveGroup","group":"Armor Sets","forms":["ArmorA","X.esp|802"]}"""), "an exclusive group");
    }

    [Test]
    public static void Spid_refuses_what_its_grammar_cannot_express()
    {
        No("""{"id":"a","what":"spell","form":"0x12345"}""", "runtime FormID");
        No("""{"id":"a","what":"spell","form":"0001396B"}""", "without its plugin");
        No("""{"id":"a","what":"spell","form":"Gone.esp|800"}""", "not an active plugin");
        No("""{"id":"a","what":"bogus","form":"X"}""", "SPID hands out");
        No("""{"id":"a","what":"perk","form":"X","final":true}""", "Outfit only");
        No("""{"id":"a","what":"perk","form":"X","when":"later"}""", "only 'death'");
        No("""{"id":"a","what":"spell","form":"X","count":3}""", "Item lines only");
        No("""{"id":"a","what":"item","form":"X","count":"20-10"}""", "range min-max");
        No("""{"id":"a","what":"spell","form":"X","index":1}""", "Package lines only");
        No("""{"id":"a","what":"package","form":"X","listType":7}""", "4 enter combat");
        No("""{"id":"a","what":"form","form":"X","chance":150}""", "0 to 100");
        No("""{"id":"a","what":"form","form":"X","deterministic":true}""", "below 100");
        No("""{"id":"a","what":"form","form":"X","to":{"sex":"female","traits":"M"}}""", "both sexes");
        No("""{"id":"a","what":"form","form":"X","to":{"traits":"U/-U"}}""", "one trait twice");
        No("""{"id":"a","what":"form","form":"X","to":{"traits":"Q"}}""", "F M U S C L T D");
        No("""{"id":"a","what":"form","form":"X","to":{"level":"ten"}}""", ">=N");
        No("""{"id":"a","what":"form","form":"X","to":{"level":"20-10"}}""", "min above max");
        No("""{"id":"a","what":"form","form":"X","to":{"skills":{"Cooking":"5"}}}""", "0-17");
        No("""{"id":"a","what":"form","form":"X","to":{"strings":["-*Guard"]}}""", "one modifier");
        No("""{"id":"a","what":"form","form":"X","to":{"strings":["ActorTypeNPC-Guard"]}}""", "second modifier");
        No("""{"id":"a","what":"form","form":"X","to":{"strings":["-Guard+ActorTypeNPC"]}}""", "one modifier");
        No("""{"id":"a","what":"form","form":"X","to":{"forms":["*NordRace"]}}""", "string filters only");
        No("""{"id":"a","what":"form","form":"X","to":{"name":"NONE"}}""", "NONE");
        No("""{"id":"a","what":"form","form":"X","to":{"name":"A,B"}}""", "separator");
        No("""{"id":"a","what":"form","form":"X","to":{"not":{"nameContains":"Guard"}}}""", "one modifier");
        No("""{"id":"a","what":"form","form":"X","to":{"height":"tall"}}""", "not a SPID filter");
        No("""{"id":"a","what":"form","form":"X","to":{"plugin":"Gone.esp"}}""", "not an active plugin");
        No("""{"id":"a","what":"form","form":"X","linked":"Y"}""", "not a field");
        No("""{"what":"form","form":"X"}""", "needs an id");
        No("""{"id":"a","what":"exclusiveGroup","group":"G","forms":["A"]}""", "at least two");
        No("""{"id":"a","what":"perk","form":"X","forms":["A","B"]}""", "belong to an ExclusiveGroup");
    }

    [Test]
    public static void The_skypatcher_vocabulary_is_whole()
    {
        var kinds = new[] { "f", "k", "o", "q", "n", "b", "t", "s", "p", "i", "x" };
        foreach (var t in SkyPatcherVocab.Types)
        {
            Assert.True(t.Direct.All(d => t.Filters.ContainsKey(d)), $"{t.Name}: its direct filters are filters");
            Assert.True(t.Filters.Count > 0 && t.Ops.Count > 0, $"{t.Name}: filters and operations");
            foreach (var (key, kind) in t.Filters.Concat(t.Ops))
                Assert.True(kinds.Contains(kind) || kind.StartsWith("e:") && SkyPatcherVocab.Enums.ContainsKey(kind[2..]), $"{t.Name}.{key}: kind '{kind}'");
            Assert.False(t.Filters.Keys.Concat(t.Ops.Keys).Any(SkyPatcherVocab.Unverified.ContainsKey), $"{t.Name}: no unverified key is writable");
            Assert.Equal(t.Folder, SkyPatcherVocab.Find(t.Name)!.Folder, t.Name + " found by name");
        }
        Assert.True(SkyPatcherVocab.Find("weapon")!.Filters.ContainsKey("filterByKeywordsOr") && SkyPatcherVocab.Find("weapon")!.Filters.ContainsKey("filterByKeywordsExcluded"),
            "the …Or / …Excluded shorthand expands");
        Assert.True(SkyPatcherVocab.Find("outfit")!.Filters.ContainsKey("filterByFormsExclude"), "Outfit's …Exclude spelling");
        Assert.Equal("encounterzone", SkyPatcherVocab.Find("ECZN")!.Folder, "the lower-case encounterzone folder");
    }

    // ================================================================ KID

    [Test]
    public static void Kid_writes_every_item_type_into_its_own_file()
    {
        foreach (var t in RecipeGrammar.KidTypes)
        {
            var r = C($$$"""{"id":"a","form":"MyKwd","to":{"items":"{{{t}}}"}}""");
            Assert.Equal("kid", r.Tool, "to.items routes to KID");
            Assert.Equal($"Keyword = MyKwd|{t}", r.Line, t);
            Assert.Equal("Concord_Test_KID.ini", r.File, "flat in Data, _KID in the name");
        }
        Assert.Equal("Keyword = MyKwd|Magic Effect", L("""{"id":"a","form":"MyKwd","to":{"items":"MGEF"}}"""), "a record signature");
        Assert.Equal("Keyword = MyKwd|Misc Item", L("""{"id":"a","form":"MyKwd","to":{"items":"miscitem"}}"""), "spelt as KID spells it");
    }

    [Test]
    public static void Kid_fills_the_filter_trait_and_chance_sections()
    {
        Assert.Equal("Keyword = RustProne|Weapon|*Iron,-Wooden Sword|E|50",
            L("""{"id":"a","form":"RustProne","to":{"items":"Weapon","filters":["*Iron","-Wooden Sword"],"traits":["E"]},"chance":50}"""), "wildcard, exclusion, trait, chance");
        Assert.Equal("Keyword = 0x1234~X.esp|Armor|ArmorHeavy+ArmorGauntlet|-E",
            L("""{"id":"a","form":"X.esp|0x1234","to":{"items":"Armor","filters":["ArmorHeavy+ArmorGauntlet"],"traits":"-E"}}"""), "a requirement group");
        Assert.Equal("Keyword = MyModdedPoisonTag|Potion|-Skyrim.esm|P",
            L("""{"id":"a","form":"MyModdedPoisonTag","to":{"items":"Potion","not":["Skyrim.esm"],"traits":["P"]}}"""), "an exclusion-only filter");
        Assert.Equal("Keyword = Mystic|Magic Effect|0x801~X.esp,A+-*B,*Bound,X.esp",
            L("""{"id":"a","form":"Mystic","to":{"items":"Magic Effect","plugin":"X.esp","nameContains":"Bound","filters":["X.esp|801","A+-*B"]}}"""),
            "plugin, wildcard, FormID, a group part with - and *");
        Assert.Equal("Keyword = SteelMace|Weapon|*steelmace.nif", L("""{"id":"a","form":"SteelMace","to":{"items":"Weapon","filters":["*steelmace.nif"]}}"""), "a model path");
        Assert.Equal("Keyword = SpellTomeDestruction|Book||S,20", L("""{"id":"a","form":"SpellTomeDestruction","to":{"items":"Book","traits":["S","20"]}}"""), "traits without filters");
        Assert.Equal("ExclusiveGroup = Materials|MatA,-MatB", L("""{"id":"a","tool":"kid","what":"exclusiveGroup","group":"Materials","forms":["MatA","-MatB"]}"""), "a group");
        foreach (var (type, traits) in new[]
                 {
                     ("Armor", "E,-T,AR(10/50),W(1),33,HEAVY"), ("Weapon", "-E,T,W(1/5),D(5/10),OneHandSword"), ("Ammo", "B,D(1)"),
                     ("Magic Effect", "H,-DISPEL,D(2),CT(1),R(41),20(0/25)"), ("Potion", "P,-F"), ("Ingredient", "-F"), ("Book", "-S,AV,20"),
                     ("Soul Gem", "BLACK,SOUL(3),GEM(5)"), ("Spell", "H,ST(0),D(0),CT(1),20"), ("Scroll", "ST(13)"), ("Enchantment", "-H,ST(6)"),
                     ("Furniture", "T(2),BT(5),US(16)"),
                 })
            Assert.Equal($"Keyword = K|{type}||{traits}", L($$$"""{"id":"a","form":"K","to":{"items":"{{{type}}}","traits":"{{{traits}}}"}}"""), type + " traits");
    }

    [Test]
    public static void Kid_refuses_what_its_grammar_cannot_express()
    {
        No("""{"id":"a","form":"K","to":{"items":"Armour"}}""", "KID drops a line");
        No("""{"id":"a","form":"K","to":{"items":"Location","traits":["E"]}}""", "reads no traits");
        No("""{"id":"a","form":"K","to":{"items":"Magic Effect","traits":["XR(40)"]}}""", "not a Magic Effect trait");
        No("""{"id":"a","form":"K","to":{"items":"Armor","traits":["62"]}}""", "not a Armor trait");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","traits":["HandToHand"]}}""", "not a Weapon trait");
        No("""{"id":"a","form":"K","to":{"items":"Armor","filters":["*cuirass.nif"]}}""", "does not work for armors");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","filters":["*X.esp|800"]}}""", "matches nothing");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","filters":["X.ESP"]}}""", "lower-case");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","filters":["0x1234"]}}""", "runtime FormID");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","filters":["NONE"]}}""", "NONE");
        No("""{"id":"a","form":"K","to":{"items":"Weapon"},"deterministic":true,"chance":50}""", "no deterministic");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","traits":"E,-E"}}""", "one trait twice");
        No("""{"id":"a","what":"spell","form":"K","to":{"items":"Weapon"}}""", "adds keywords");
        No("""{"id":"a","form":"K","to":{"items":"Weapon","color":"red"}}""", "not a field");
    }

    // ================================================================ SkyPatcher

    private static readonly Dictionary<string, string> OneOp = new()
    {
        ["npc"] = "\"level\":10", ["weapon"] = "\"attackDamageMult\":2", ["armor"] = "\"damageResist\":30", ["ammo"] = "\"weight\":0", ["spell"] = "\"baseCost\":10",
        ["scroll"] = "\"value\":5", ["enchantment"] = "\"chargeTime\":1", ["magicEffect"] = "\"baseCost\":1", ["ingestible"] = "\"weight\":1",
        ["ingredient"] = "\"value\":2", ["book"] = "\"value\":3", ["misc"] = "\"weight\":1", ["soulGem"] = "\"value\":1", ["outfit"] = "\"clear\":true",
        ["formList"] = "\"clear\":true", ["leveledList"] = "\"chanceNone\":10", ["container"] = "\"clear\":true", ["constructibleObject"] = "\"count\":2",
        ["cell"] = "\"fogNear\":100", ["location"] = "\"fullName\":\"Home\"", ["encounterZone"] = "\"minLevel\":5", ["reference"] = "\"disable\":true",
        ["faction"] = "\"setFlags\":\"vendor\"", ["movementType"] = "\"walkLeft\":100", ["projectile"] = "\"speed\":2000", ["light"] = "\"radius\":512",
        ["race"] = "\"baseMass\":2", ["raceHook"] = "\"attackDataToRemove\":\"attackstart\"",
    };

    [Test]
    public static void SkyPatcher_writes_every_record_type_into_its_subfolder()
    {
        Assert.Equal(28, SkyPatcherVocab.Types.Length, "the 28 documented record types");
        foreach (var t in SkyPatcherVocab.Types)
        {
            var r = C($$$"""{"id":"a","record":"{{{t.Name}}}","where":{"{{{t.Direct[0]}}}":"Skyrim.esm|00012EB7"},"change":{ {{{OneOp[t.Name]}}} }}""");
            Assert.Null(r.Refused, t.Name);
            Assert.Equal("skypatcher", r.Tool, "record + change routes to SkyPatcher");
            Assert.True(r.Line!.StartsWith($"{t.Direct[0]}=Skyrim.esm|12EB7:"), $"{t.Name}: {r.Line}");
            Assert.Equal($"SKSE/Plugins/SkyPatcher/{t.Folder}/Concord/Concord_Test.ini", r.File, t.Name + " file");
        }
        Assert.Equal("location", C("""{"id":"a","record":"LCTN","where":{"filterByLocations":"Skyrim.esm|1"},"change":{"fullName":"Home"}}""").File!.Split('/')[3], "by signature");
        Assert.Equal("filterByLocations=Skyrim.esm|1:fullName=~Home~", L("""{"id":"a","record":"location","where":{"filterByLocations":"Skyrim.esm|1"},"change":{"fullName":"Home"}}"""), "a name in ~");
    }

    [Test]
    public static void SkyPatcher_reproduces_the_grammars_worked_lines()
    {
        Assert.Equal("filterByKeywords=WeapMaterialIron:attackDamageMult=2",
            L("""{"id":"a","record":"weapon","where":{"filterByKeywords":"WeapMaterialIron"},"change":{"attackDamageMult":2}}"""), "SKILL.md");
        Assert.Equal("filterByRaces=Skyrim.esm|131E8:levelRange=1~30:changeStats=health=625~900,calcStamina=10,calcMagicka=10:setPcLevelMult=false=50:setAutoCalcStats=false",
            L("""
              {"id":"a","record":"npc","where":{"filterByRaces":"Skyrim.esm|000131E8"},
               "change":{"levelRange":"1~30","changeStats":"health=625~900,calcStamina=10,calcMagicka=10","setPcLevelMult":"false=50","setAutoCalcStats":"false"}}
              """), "npc.md bears");
        Assert.Equal("filterByContainers=Skyrim.esm|1338A7:addToContainers=X.esp|E4001733~100",
            L("""{"id":"a","record":"container","where":{"filterByContainers":"Skyrim.esm|1338A7"},"change":{"addToContainers":"X.esp|E4001733~100"}}"""), "container.md");
        Assert.Equal("filterByNpcs=Skyrim.esm|13BBF:objectsToAdd=Skyrim.esm|73F34=5,Skyrim.esm|398F3=5",
            L("""{"id":"a","record":"npc","where":{"filterByNpcs":"Skyrim.esm|13BBF"},"change":{"objectsToAdd":"Skyrim.esm|73F34=5, Skyrim.esm|398F3=5"}}""").Replace(", ", ","), "npc.md objectsToAdd");
        Assert.Equal("filterByWeapons=Skyrim.esm|4822:restrictToSkills=twohanded:weaponHitType=dismember:soundLevel=silent",
            L("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|4822","restrictToSkills":"TwoHanded"},"change":{"weaponHitType":"dismember","soundLevel":"silent"}}"""), "enums, lower case");
        Assert.Equal("filterByArmors=Skyrim.esm|12E49:bipedSlotsToAdd=2,3:setFlags=nonplayable,shield",
            L("""{"id":"a","record":"armor","where":{"filterByArmors":"Skyrim.esm|12E49"},"change":{"bipedSlotsToAdd":[2,3],"setFlags":["nonplayable","shield"]}}"""), "lists");
        Assert.Equal("noFilterLL=true:removeFromLLs=Skyrim.esm|12EB7", L("""{"id":"a","record":"leveledList","where":{"noFilterLL":true},"change":{"removeFromLLs":"Skyrim.esm|12EB7"}}"""), "every leveled list");
        Assert.Equal("fogNear=100", L("""{"id":"a","record":"cell","all":true,"change":{"fogNear":100}}"""), "all cells, said");
        Assert.Equal("8.0.1", C("""{"id":"a","record":"cell","all":true,"change":{"fogNear":100}}""").Needs.Values.Single(), "a filterless cell line is 8.0.1");
        Assert.Equal("8.0.0", C("""{"id":"a","record":"npc","where":{"filterByTemplate":"Skyrim.esm|1"},"change":{"level":5}}""").Needs["filterByTemplate"], "dated key");
        Assert.Equal("7.1.0", C("""{"id":"a","record":"light","where":{"filterByLights":"Skyrim.esm|1"},"change":{"radius":5}}""").Needs.Values.Single(), "the Light patcher");
    }

    [Test]
    public static void SkyPatcher_refuses_unknown_unverified_and_silent_tokens()
    {
        No("""{"id":"a","record":"objectModification","change":{"x":1}}""", "has no effect in Skyrim");
        No("""{"id":"a","record":"bogus","change":{"x":1}}""", "one of npc");
        No("""{"id":"a","record":"weapon","where":{"filterbyKeywords":"A"},"change":{"weight":1}}""", "did you mean 'filterByKeywords'");
        No("""{"id":"a","record":"weapon","where":{"filterByHasAmmoFromWeaponList":"A"},"change":{"weight":1}}""", "unproven against the DLL");
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|1"},"change":{"critPercentMult":2}}""", "unverified");
        No("""{"id":"a","record":"npc","where":{"filterByNpcs":"Skyrim.esm|1"},"change":{"raceAttack":"x"}}""", "does nothing");
        No("""{"id":"a","record":"armor","where":{"filterByArmors":"Skyrim.esm|1"},"change":{"filterByNameContains":"x"}}""", "not a armor operation");
        No("""{"id":"a","record":"weapon","change":{"weight":1}}""", "patches EVERY weapon");
        No("""{"id":"a","record":"weapon","where":{"restrictToSkills":"bow"},"change":{"weight":1}}""", "one of onehanded");
        No("""{"id":"a","record":"weapon","where":{"restrictToSkills":"marksman"},"change":{"weight":1}}""", "narrowers and gates only remove");
        No("""{"id":"a","record":"weapon","all":true,"where":{"filterByWeapons":"Skyrim.esm|1"},"change":{"weight":1}}""", "one or the other");
        No("""{"id":"a","record":"leveledList","change":{"chanceNone":1}}""", "patches nothing");
        No("""{"id":"a","record":"leveledList","where":{"noFilterLL":false},"change":{"chanceNone":1}}""", "only true works");
        No("""{"id":"a","record":"leveledList","where":{"filterByLLs":"Skyrim.esm|1"},"change":{"calcForLevel":true,"calcUseAll":true}}""", "one flag operation");
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|1"}}""", "'change' is missing");
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|1"},"change":{}}""", "does nothing");
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"IronSword"},"change":{"weight":1}}""", "powerofthree's Tweaks");
        Assert.Equal("filterByWeapons=IronSword:weight=1", L("""{"id":"a","record":"weapon","where":{"filterByWeapons":"IronSword"},"change":{"weight":1}}""", Ctx(tweaks: true)), "with Tweaks");
        No("""{"id":"a","record":"weapon","where":{"filterByEditorIdContains":"Iron"},"change":{"weight":1}}""", "finds nothing");
        Assert.Equal("filterByEditorIdContains=Nord:baseMass=2", L("""{"id":"a","record":"race","where":{"filterByEditorIdContains":"Nord"},"change":{"baseMass":2}}"""), "races keep EditorIDs");
        No("""{"id":"a","record":"reference","where":{"filterByRefs":"MyRef"},"change":{"disable":true}}""", "Plugin.esp|FormID only");
        No("""{"id":"a","record":"npc","where":{"filterByNpcs":"Skyrim.esm|1"},"change":{"objectsToAdd":"Gold001=5"}}""", "Plugin.esp|FormID only");
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|1"},"change":{"weaponHitType":"maybe"}}""", "one of normal");
        No("""{"id":"a","record":"armor","where":{"filterByBipedSlots":"40"},"change":{"weight":1}}""", "INDEX 0-31");
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|1"},"change":{"attackDamage":"lots"}}""", "a number");
        No("""{"id":"a","record":"cell","where":{"filterByCells":"Skyrim.esm|1"},"change":{"ambientRed":300}}""", "0-255");
        No("""{"id":"a","record":"npc","where":{"filterByPCLevelMult":"yes","filterByNpcs":"Skyrim.esm|1"},"change":{"level":1}}""", "yes / no do not work");
        No("""{"id":"a","record":"npc","where":{"filterByNpcs":"Skyrim.esm|1"},"change":{"fullName":"A~B"}}""", "without '~'");
        No("""{"id":"a","record":"container","where":{"filterByContainers":"Skyrim.esm|1"},"change":{"addToContainers":"Gone.esp|800~1"}}""", "not an active plugin");
        No("""{"id":"a","record":"container","where":{"filterByContainers":"Skyrim.esm|1"},"change":{"addToContainers":"0x800~1"}}""", "runtime FormID");
        No("""{"id":"a","record":"container","where":{"filterByContainers":"Skyrim.esm|1"},"change":{"addToContainers":"a:b"}}""", "never hold ':'");
        No("""{"id":"a","record":"light","where":{"filterByLights":"Skyrim.esm|1"},"change":{"color":"255,180"}}""", "exactly three");
        No("""{"id":"a","record":"weapon","where":{"filterByModNames":"Gone.esp","filterByWeapons":"Skyrim.esm|1"},"change":{"weight":1}}""", "not an active plugin");
        var off = new Dictionary<string, string>(AllOn, StringComparer.OrdinalIgnoreCase) { ["iEnableWeaponPatching"] = "0", ["iUpdateRefs"] = "0" };
        No("""{"id":"a","record":"weapon","where":{"filterByWeapons":"Skyrim.esm|1"},"change":{"weight":1}}""", "does not run", Ctx(ini: off));
        No("""{"id":"a","record":"reference","where":{"filterByRefs":"Skyrim.esm|1"},"change":{"disable":true}}""", "iUpdateRefs=1", Ctx(ini: off));
        Assert.Null(C("""{"id":"a","record":"light","where":{"filterByLights":"Skyrim.esm|1"},"change":{"radius":5}}""", Ctx(ini: new(StringComparer.OrdinalIgnoreCase))).Refused,
            "the Light patcher runs without its key");
        Assert.True(C("""{"id":"a","record":"weapon","where":{"filterByKeywords":"A","filterByWeapons":"Skyrim.esm|1","filterBySkills":"onehanded"},"change":{"weight":1}}""")
            .Notes.Any(n => n.Contains("ADD UP")), "two finders add up: said");
    }

    [Test]
    public static void Every_line_reads_back_against_its_grammars_shape()
    {
        Assert.Null(RecipeGrammar.CheckLine("spid", "Keyword = HC_Tag||BanditFaction|10"), "a SPID line");
        Assert.Null(RecipeGrammar.CheckLine("spid", "DeathItem = X"), "a Death line");
        Assert.True(RecipeGrammar.CheckLine("spid", "Keywords = X") != null, "a key SPID skips");
        Assert.True(RecipeGrammar.CheckLine("spid", "Form = X|1|2|3|4|5|6|7") != null, "too many sections");
        Assert.Null(RecipeGrammar.CheckLine("kid", "Keyword = K|Misc Item"), "a KID line");
        Assert.True(RecipeGrammar.CheckLine("kid", "Keyword = K| Armor") != null, "a KID type with a space");
        var weapon = SkyPatcherVocab.Find("weapon")!;
        Assert.Null(RecipeGrammar.CheckLine("skypatcher", "filterByWeapons=Skyrim.esm|1:weight=1", weapon), "a SkyPatcher line");
        Assert.True(RecipeGrammar.CheckLine("skypatcher", "filterByWeapon=Skyrim.esm|1:weight=1", weapon) != null, "an unknown key");
    }

    // ================================================================ versions, placement, plan

    private sealed class World : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-recipe-").FullName;
        public readonly VirtualData V = new();
        public string ModDir => Path.Combine(Root, "mods", RecipeWriter.DefaultModFolder);

        public World()
        {
            foreach (var l in new[] { VirtualData.GameLayer, "SPID", "KID", "SkyPatcher", "Tweaks", "Other", VirtualData.OverwriteLayer })
                V.LayerDirs[l] = Path.Combine(Root, "mods", l.Trim('<', '>'));
        }

        public string Loose(string layer, string rel, string content)
        {
            var full = Path.Combine(V.LayerDirs[layer], rel.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
            var key = Paths.Norm(rel);
            if (!V.Files.TryGetValue(key, out var list)) V.Files[key] = list = [];
            list.Add(new Provider(layer, true, full, null));
            return full;
        }

        public string Spec(string json)
        {
            var f = Path.Combine(Root, "recipes.json");
            File.WriteAllText(f, json);
            return f;
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    private static readonly List<string> Active = ["Skyrim.esm", "Update.esm", "X.esp"];

    private static T WithVersions<T>(Dictionary<string, string?> byFile, Func<T> body)
    {
        var keep = RecipeWriter.FileVersion;
        RecipeWriter.FileVersion = p => byFile.GetValueOrDefault(Path.GetFileName(p));
        try { return body(); }
        finally { RecipeWriter.FileVersion = keep; }
    }

    internal const string ThreeTools = """
        {"mod":"Bath Tubs","recipes":[
          {"id":"spid-1","what":"keyword","form":"HC_Tag","to":{"faction":"BanditFaction","level":">=10"}},
          {"id":"spid-actor","what":"perk","form":"X.esp|0x900","to":{"actor":"X.esp|0xA00"}},
          {"id":"kid-1","form":"MyKwd","to":{"items":"Weapon","filters":["*Iron"]}},
          {"id":"sky-1","record":"weapon","where":{"filterByKeywords":"WeapMaterialIron"},"change":{"attackDamageMult":2}},
          {"id":"sky-type","record":"spell","where":{"filterByType":"x","filterBySpells":"Skyrim.esm|1"},"change":{"baseCost":1}}
        ]}
        """;

    [Test]
    public static void The_installed_dll_version_gates_dated_features_and_older_majors()
    {
        using var w = new World();
        w.Loose("SPID", "SKSE/Plugins/po3_SpellPerkItemDistributor.dll", "dll");
        w.Loose("KID", "SKSE/Plugins/po3_KeywordItemDistributor.dll", "dll");
        w.Loose("SkyPatcher", "SKSE/Plugins/SkyPatcher.dll", "dll");
        w.Loose("SkyPatcher", "SKSE/Plugins/SkyPatcher.ini", "[Patcher]\niEnableWeaponPatching=1 ; on\niEnableSpellPatching=1\n");
        var spec = w.Spec(ThreeTools);
        RecipePlan P(string? spid, string? kid, string? sky) => WithVersions(new()
            { ["po3_SpellPerkItemDistributor.dll"] = spid, ["po3_KeywordItemDistributor.dll"] = kid, ["SkyPatcher.dll"] = sky },
            () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [], false, DateTime.Now));
        RecipeLine Of(RecipePlan p, string id) => p.Lines.Single(l => l.Id == id);

        var now = P("7.3.3", "4.1.0", "8.0.1");
        Assert.Equal(0, now.Refused, "all written on current versions: " + string.Join("; ", now.Lines.Select(l => l.Refused)));
        Assert.True(now.Notes.Any(n => n.Contains("7.3.3 (the DLL's file version)") && n.Contains("newer than the 7.3.0 grammar")), "a newer DLL is said");

        var old = P("7.2.0", "4.0.6", "8.0.0");
        Assert.Contains("needs SPID 7.3.0", Of(old, "spid-actor").Refused ?? "", "the Actor filter on 7.2");
        Assert.Null(Of(old, "spid-1").Refused, "an undated SPID line on 7.2");
        Assert.Null(Of(old, "kid-1").Refused, "KID 4.0.6 reads the same");
        Assert.Contains("filterByType, which needs SkyPatcher 8.0.1", Of(old, "sky-type").Refused ?? "", "a dated SkyPatcher key");
        Assert.Contains("(its file version)", Of(old, "sky-type").Refused ?? "", "the version source is named");

        var major = P("6.8.5", "3.0.0", "7.1.3");
        Assert.Equal(5, major.Refused, "an older major refuses every line of the tool");
        Assert.Contains("older major", Of(major, "spid-1").Refused ?? "", "the reason");

        var unread = P(null, "4.1.0", "8.0.1");
        Assert.Contains("cannot be read", Of(unread, "spid-1").Refused ?? "", "no file version: not written blind");

        File.Delete(Path.Combine(w.V.LayerDirs["KID"], "SKSE", "Plugins", "po3_KeywordItemDistributor.dll"));
        w.V.Files.Remove(Paths.Norm("SKSE/Plugins/po3_KeywordItemDistributor.dll"));
        Assert.Contains("KID is not installed", Of(P("7.3.0", null, "8.0.1"), "kid-1").Refused ?? "", "a tool not installed");
    }

    [Test]
    public static void The_real_file_version_reader_reads_a_dlls_version_resource()
    {
        var dll = typeof(RecipeWriter).Assembly.Location;
        var v = RecipeWriter.FileVersion(dll);
        Assert.NotNull(v, "Concord.Core.dll has a Win32 file version");
        var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(dll);
        Assert.Equal($"{fvi.FileMajorPart}.{fvi.FileMinorPart}.{fvi.FileBuildPart}", v, "the version resource, not a manifest");
        Assert.Null(RecipeWriter.FileVersion(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid() + ".dll")), "no file: no version");
    }

    [Test]
    public static void Files_go_one_per_mod_and_tool_and_a_foreign_or_overwrite_copy_blocks_them()
    {
        using var w = new World();
        w.Loose("SPID", "SKSE/Plugins/po3_SpellPerkItemDistributor.dll", "dll");
        w.Loose("KID", "SKSE/Plugins/po3_KeywordItemDistributor.dll", "dll");
        w.Loose("SkyPatcher", "SKSE/Plugins/SkyPatcher.dll", "dll");
        w.Loose("SkyPatcher", "SKSE/Plugins/SkyPatcher.ini", "[Patcher]\niEnableWeaponPatching=1\niEnableSpellPatching=1\n");
        var spec = w.Spec(ThreeTools);
        var v = new Dictionary<string, string?> { ["po3_SpellPerkItemDistributor.dll"] = "7.3.0", ["po3_KeywordItemDistributor.dll"] = "4.1.0", ["SkyPatcher.dll"] = "8.0.1" };
        var plan = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [], false, DateTime.Now));
        Assert.Equal("Concord_Bath_Tubs_DISTR.ini|Concord_Bath_Tubs_KID.ini|SKSE/Plugins/SkyPatcher/weapon/Concord/Concord_Bath_Tubs.ini|" +
                     "SKSE/Plugins/SkyPatcher/spell/Concord/Concord_Bath_Tubs.ini", string.Join("|", plan.Files.Select(f => f.Rel)), "one file per mod and tool / record folder");
        Assert.True(plan.Files.All(f => f.Action == "add"), "all new");
        var spid = plan.Files[0].New!;
        Assert.Contains("; spid-1: SPID: Keyword HC_Tag to faction BanditFaction, level 10+\nKeyword = HC_Tag||BanditFaction|10\n", spid, "each line under its spec id");
        Assert.Contains("+ Keyword = HC_Tag||BanditFaction|10", string.Join("\n", plan.Files[0].Diff), "the diff");
        Assert.False(spid.Contains(w.Root, StringComparison.OrdinalIgnoreCase), "no machine path in a written file");

        w.Loose(VirtualData.OverwriteLayer, "Concord_Bath_Tubs_DISTR.ini", "stray");
        w.Loose("Other", "Concord_Bath_Tubs_KID.ini", "theirs");
        var blocked = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [], false, DateTime.Now));
        Assert.Contains("overwrite folder holds", blocked.Files[0].Why ?? "", "an overwrite copy blocks");
        Assert.Contains("the mod 'Other' ships", blocked.Files[1].Why ?? "", "another mod's copy blocks");
        var asked = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [], true, DateTime.Now));
        Assert.Equal("add", asked.Files[0].Action, "--allow-overwrite: written anyway");
        Assert.Equal("blocked", asked.Files[1].Action, "another mod's file is never overwritten");
    }

    [Test]
    public static void A_file_whose_recipes_are_refused_now_is_kept_and_one_dropped_from_the_recipes_is_removed()
    {
        using var w = new World();
        w.Loose("SPID", "SKSE/Plugins/po3_SpellPerkItemDistributor.dll", "dll");
        w.Loose("KID", "SKSE/Plugins/po3_KeywordItemDistributor.dll", "dll");
        var v = new Dictionary<string, string?> { ["po3_SpellPerkItemDistributor.dll"] = "7.3.0", ["po3_KeywordItemDistributor.dll"] = "4.1.0" };
        const string both = """{"mod":"M","recipes":[{"id":"s","what":"perk","form":"P"},{"id":"k","form":"K","to":{"items":"Armor"}}]}""";
        var spec = w.Spec(both);
        var plan = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [], false, DateTime.Now));
        var journal = Path.Combine(w.Root, "journal", "1.json");
        var j = RecipeWriter.Apply(plan, journal, Path.Combine(w.Root, "backups", "1"), Path.Combine(w.Root, "ledger.jsonl"), new HashSet<string>(), "user", DateTime.Now);
        Assert.Equal(2, j.Files.Count, "both files written");
        Assert.True(File.Exists(Path.Combine(w.ModDir, "Concord_M_KID.ini")), "the KID file");

        File.Delete(Path.Combine(w.V.LayerDirs["KID"], "SKSE", "Plugins", "po3_KeywordItemDistributor.dll"));
        w.V.Files.Remove(Paths.Norm("SKSE/Plugins/po3_KeywordItemDistributor.dll"));
        var gone = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [j], false, DateTime.Now));
        var kid = gone.Files.Single(f => f.Rel == "Concord_M_KID.ini");
        Assert.Equal("same", kid.Action, "KID gone: its file is not removed");
        Assert.Contains("refused now", kid.Why ?? "", "and says why");

        File.WriteAllText(spec, """{"mod":"M","recipes":[{"id":"s","what":"perk","form":"P"}]}""");
        var dropped = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [j], false, DateTime.Now));
        Assert.Equal("remove", dropped.Files.Single(f => f.Rel == "Concord_M_KID.ini").Action, "a recipe taken out of the file: its file goes");
        Assert.Equal("same", dropped.Files.Single(f => f.Rel == "Concord_M_DISTR.ini").Action, "the other file is unchanged");
        var j2 = RecipeWriter.Apply(dropped, Path.Combine(w.Root, "journal", "2.json"), Path.Combine(w.Root, "backups", "2"), Path.Combine(w.Root, "ledger.jsonl"),
            new HashSet<string>(), "user", DateTime.Now);
        Assert.False(File.Exists(Path.Combine(w.ModDir, "Concord_M_KID.ini")), "removed");
        var (_, lines) = RecipeWriter.Undo(j2, new HashSet<string>());
        Assert.True(File.Exists(Path.Combine(w.ModDir, "Concord_M_KID.ini")) && lines.Any(l => l.StartsWith("put back")), "undo puts the removed file back");
    }

    // ================================================================ the command

    internal static void Tools(Sandbox sb)
    {
        sb.Write("mods/SPID/SKSE/Plugins/po3_SpellPerkItemDistributor.dll", "dll");
        sb.Write("mods/KID/SKSE/Plugins/po3_KeywordItemDistributor.dll", "dll");
        sb.Write("mods/SkyPatcher/SKSE/Plugins/SkyPatcher.dll", "dll");
        sb.Write("mods/SkyPatcher/SKSE/Plugins/SkyPatcher.ini", "[Patcher]\niEnableWeaponPatching=1\niEnableSpellPatching=1\n");
        sb.Write("mods/Bathtubs/X.esp", "plugin");
        sb.Write("profiles/Test/plugins.txt", "*X.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nX.esp\n");
        sb.Write("profiles/Test/modlist.txt", "+SPID\n+KID\n+SkyPatcher\n+Bathtubs\n+Config Mod\n+Dll Mod\n");
    }

    [Test]
    public static void The_recipe_command_previews_applies_only_the_preview_reads_back_logs_and_undoes()
    {
        using var sb = new Sandbox();
        Tools(sb);
        var keepRun = Concord.Cli.Program.RunningNow;
        var keepVer = RecipeWriter.FileVersion;
        RecipeWriter.FileVersion = p => Path.GetFileName(p) switch
        {
            "po3_SpellPerkItemDistributor.dll" => "7.3.0", "po3_KeywordItemDistributor.dll" => "4.1.0", "SkyPatcher.dll" => "8.0.1", _ => null,
        };
        Concord.Cli.Program.RunningNow = () => [];
        try
        {
            var spec = Path.Combine(sb.Root, "recipes.json");
            File.WriteAllText(spec, ThreeTools);
            var modDir = Path.Combine(sb.Root, "mods", RecipeWriter.DefaultModFolder);

            Assert.False(Concord.Cli.Program.Writes(["recipe", "plan", "--file", spec]) || Concord.Cli.Program.Writes(["recipe", "list"]) ||
                         Concord.Cli.Program.Writes(["recipe", "undo"]), "plan / list / undo preview take no lock");
            Assert.True(Concord.Cli.Program.Writes(["recipe", "apply"]) && Concord.Cli.Program.Writes(["recipe", "undo", "--apply"]), "apply / undo --apply take the lock");

            var (nc, noPlan) = sb.Run("recipe", "apply");
            Assert.Equal(1, nc, "no preview: refused - " + noPlan);
            Assert.Contains("run 'concord recipe plan", noPlan, "says to preview");
            Assert.Equal(1, sb.Run("recipe", "plan").Code, "plan needs --file");

            var (pc, preview) = sb.Run("recipe", "plan", "--file", spec);
            Assert.Equal(0, pc, "plan: " + preview);
            Assert.Contains("nothing has changed yet", preview, "a dry run");
            Assert.Contains("ADD Concord_Bath_Tubs_DISTR.ini", preview, "the files");
            Assert.Contains("+ Keyword = HC_Tag||BanditFaction|10", preview, "the diff");
            Assert.False(Directory.Exists(modDir), "the plan writes no mod folder");

            Concord.Cli.Program.RunningNow = () => new(StringComparer.OrdinalIgnoreCase) { "ModOrganizer" };
            var (rc, running) = sb.Run("recipe", "apply");
            Assert.Equal(1, rc, "MO2 running: refused - " + running);
            Assert.Contains("ModOrganizer is running", running, "names it");
            Assert.False(Directory.Exists(modDir), "nothing written while MO2 runs");
            Concord.Cli.Program.RunningNow = () => [];

            var (ac, applied) = sb.Run("recipe", "apply");
            Assert.Equal(0, ac, "apply: " + applied);
            Assert.Contains("each read back and checked", applied, "the read-back");
            var distr = Path.Combine(modDir, "Concord_Bath_Tubs_DISTR.ini");
            Assert.Contains("; spid-actor: ", File.ReadAllText(distr), "each line commented with its spec id");
            Assert.True(File.Exists(Path.Combine(modDir, "Concord_Bath_Tubs_KID.ini")), "the KID file flat in the mod folder");
            Assert.True(File.Exists(Path.Combine(modDir, "SKSE", "Plugins", "SkyPatcher", "weapon", "Concord", "Concord_Bath_Tubs.ini")), "the SkyPatcher file in its type folder");
            Assert.Contains(RecipeWriter.Marker, File.ReadAllText(Path.Combine(modDir, "meta.ini")), "the folder is marked as Concord's");
            Assert.False(File.ReadAllBytes(distr).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }), "UTF-8 without a BOM");
            var ledger = Ledger.Read(Ledger.FileFor(sb.Ws));
            Assert.True(ledger.Any(e => e.Kind == "patch" && e.What.Contains("recipe files for Bath Tubs")), "a ledger entry");
            Assert.Equal(1, sb.Run("recipe", "apply").Code, "one preview, one apply");

            var (lc, list) = sb.Run("recipe", "list");
            Assert.Equal(0, lc, list);
            Assert.Contains("add Concord_Bath_Tubs_KID.ini", list, "the apply listed");

            // the same recipes again: nothing to write; a changed recipe: a replace with its diff
            Assert.Contains("0 file(s) to change", sb.Run("recipe", "plan", "--file", spec).Text, "unchanged");
            File.WriteAllText(spec, ThreeTools.Replace("\">=10\"", "\">=20\""));
            var (p2, preview2) = sb.Run("recipe", "plan", "--file", spec);
            Assert.Equal(0, p2, preview2);
            Assert.Contains("REPLACE Concord_Bath_Tubs_DISTR.ini", preview2, "a replace");
            Assert.Contains("- Keyword = HC_Tag||BanditFaction|10", preview2, "the old line");
            Assert.Contains("+ Keyword = HC_Tag||BanditFaction|20", preview2, "the new line");
            File.WriteAllText(spec, ThreeTools.Replace("\">=10\"", "\">=30\""));
            var (sc, stale) = sb.Run("recipe", "apply");
            Assert.Equal(1, sc, "the recipe file changed since the preview: refused - " + stale);
            Assert.Contains("not the one you saw", stale, "says so");
            Assert.Contains("|10\n", File.ReadAllText(distr), "nothing written");
            Assert.Equal(0, sb.Run("recipe", "apply").Code, "the new preview applies");
            Assert.Contains("|30\n", File.ReadAllText(distr), "the replace written");

            // a hand edit blocks the next write; undo of the last apply puts the earlier file back
            File.AppendAllText(Path.Combine(modDir, "Concord_Bath_Tubs_KID.ini"), "Keyword = Mine|Armor\n");
            File.WriteAllText(spec, ThreeTools.Replace("*Iron", "*Steel"));
            Assert.Contains("not as an apply wrote it", sb.Run("recipe", "plan", "--file", spec).Text, "a hand edit is never overwritten");

            var (uc, undoPreview) = sb.Run("recipe", "undo");
            Assert.Equal(0, uc, undoPreview);
            Assert.Contains("Preview: nothing has changed yet", undoPreview, "undo previews first");
            var (u2, undone) = sb.Run("recipe", "undo", "--apply");
            Assert.Equal(0, u2, "undo: " + undone);
            Assert.Contains("|10\n", File.ReadAllText(distr), "the earlier file is back");
            Assert.True(Ledger.Read(Ledger.FileFor(sb.Ws)).Any(e => e.Kind == "revert" && e.What.Contains("undo recipe apply")), "the undo is in the ledger");
            var (u3, undone2) = sb.Run("recipe", "undo", "--apply");
            Assert.Equal(2, u3, "the hand-edited file is left: " + undone2);
            Assert.Contains("LEFT (changed since the apply", undone2, "named");
            Assert.False(File.Exists(distr), "the first apply's untouched files are gone");
            Assert.True(Directory.Exists(modDir), "the folder stays while a file Concord did not write is in it");
        }
        finally
        {
            Concord.Cli.Program.RunningNow = keepRun;
            RecipeWriter.FileVersion = keepVer;
        }
    }

    /// <summary>The window's Recipes part reads these names (web/full/maintain/writers.js).</summary>
    [Test]
    public static void Cli_json_has_what_the_window_reads()
    {
        using var sb = new Sandbox();
        Tools(sb);
        var (keepRun, keepVer) = (Concord.Cli.Program.RunningNow, RecipeWriter.FileVersion);
        Concord.Cli.Program.RunningNow = () => [];
        RecipeWriter.FileVersion = p => Path.GetFileName(p) switch
        {
            "po3_SpellPerkItemDistributor.dll" => "7.3.0", "po3_KeywordItemDistributor.dll" => "4.1.0", "SkyPatcher.dll" => "8.0.1", _ => null,
        };
        static void Has(JsonNode? n, string where, params string[] keys)
        {
            foreach (var k in keys) Assert.True(n![k] != null, $"{where}: {k}");
        }
        try
        {
            var spec = Path.Combine(sb.Root, "recipes.json");
            File.WriteAllText(spec, ThreeTools);
            var plan = JsonNode.Parse(sb.RunSplit("recipe", "plan", "--file", spec, "--json").Out)!["plan"];
            Has(plan, "plan", "mod", "mod_dir", "mod_enabled", "lines", "files", "notes", "to_write");
            Has(plan!["lines"]![0], "line", "id", "words", "line");
            Has(plan["files"]![0], "file", "rel", "action", "diff");
            Assert.Equal("add", plan["files"]![0]!["action"]!.GetValue<string>(), "a new file's action");
            var journal = JsonNode.Parse(sb.RunSplit("recipe", "apply", "--json").Out)!["journal"];
            Has(journal, "journal", "id", "mod_dir", "files", "ledger_id");
            var row = JsonNode.Parse(sb.RunSplit("recipe", "list", "--json").Out)!["applies"]![0];
            Has(row, "applies", "id", "when", "mod", "folder", "files", "can_undo", "ledger_id");
            Assert.True(row!["can_undo"]!.GetValue<bool>(), "it can be undone");
        }
        finally
        {
            Concord.Cli.Program.RunningNow = keepRun;
            RecipeWriter.FileVersion = keepVer;
        }
    }

    [Test]
    public static void A_foreign_mod_folder_of_the_same_name_is_never_written()
    {
        using var sb = new Sandbox();
        Tools(sb);
        sb.Write($"mods/{RecipeWriter.DefaultModFolder}/readme.txt", "someone else's");
        var spec = Path.Combine(sb.Root, "recipes.json");
        File.WriteAllText(spec, ThreeTools);
        var (c, text) = sb.Run("recipe", "plan", "--file", spec);
        Assert.Equal(1, c, text);
        Assert.Contains("is not Concord's recipe folder", text, "refused");
        File.WriteAllText(spec, "{\"recipes\":[]}");
        Assert.Contains("has no \"mod\"", sb.Run("recipe", "plan", "--file", spec, "--mod-folder", "Elsewhere").Text, "a spec file without its mod");
    }

    [Test]
    public static void The_mcp_action_maps_to_the_command_and_asks_before_it_writes()
    {
        var tool = Concord.Cli.McpServer.Tools.First(t => t.Name == "concord_recipe");
        string Args(string json) => string.Join(" ", tool.Args(JsonNode.Parse(json)!.AsObject()));
        Assert.Equal("recipe plan --file r.json --mod-folder Mine", Args("""{"action":"plan","file":"r.json","to":"Mine"}"""), "plan");
        Assert.Equal("recipe apply", Args("""{"action":"apply"}"""), "apply");
        Assert.Equal("recipe undo 20261222-1 --apply", Args("""{"action":"undo","id":"20261222-1"}"""), "undo: the approval is the yes");
        Assert.Equal("recipe undo --apply", Args("""{"action":"undo"}"""), "undo the last");
        Assert.True(Concord.Cli.McpServer.OutsideWrite("recipe", JsonNode.Parse("""{"action":"apply"}""")!.AsObject()) != null, "apply asks the user");
        Assert.True(Concord.Cli.McpServer.OutsideWrite("recipe", JsonNode.Parse("""{"action":"undo"}""")!.AsObject()) != null, "undo asks the user");
        Assert.Null(Concord.Cli.McpServer.OutsideWrite("recipe", JsonNode.Parse("""{"action":"plan"}""")!.AsObject()), "plan does not");
        Assert.True(Concord.Cli.McpServer.Groups.Single(g => g.Name == "concord_ship").Commands.Contains("recipe"), "in concord_ship");
    }

    // ================================================================ review 22 Dec, S9 and S10

    /// <summary>S9: two mods whose names have no a-z letters do not share a file; a plain name keeps its file name.</summary>
    [Test]
    public static void Mods_with_other_alphabets_get_their_own_files()
    {
        Assert.Equal("Bath_Tubs", RecipeGrammar.SafeMod("Bath Tubs"), "a plain name as before");
        string a = RecipeGrammar.SafeMod("温泉"), b = RecipeGrammar.SafeMod("酒場");
        Assert.True(a != b, $"two names, two files: {a} {b}");
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(a, "^[A-Za-z0-9_]+$"), "still a plain file name: " + a);
        Assert.Equal(a, RecipeGrammar.SafeMod(" 温泉 "), "the same name gives the same file");
        Assert.True(RecipeGrammar.SafeMod("Köy") != RecipeGrammar.SafeMod("Küy"), "one lost letter is enough");
    }

    private static (World W, Func<string, List<RecipeJournal>, RecipePlan> Plan, Func<RecipePlan, string, RecipeJournal> Apply) OneFile()
    {
        var w = new World();
        w.Loose("SPID", "SKSE/Plugins/po3_SpellPerkItemDistributor.dll", "dll");
        var v = new Dictionary<string, string?> { ["po3_SpellPerkItemDistributor.dll"] = "7.3.0" };
        return (w,
            (spec, js) => { var file = w.Spec(spec); return WithVersions(v, () => RecipeWriter.Plan(file, w.V, Active, w.ModDir, false, js, false, DateTime.Now)); },
            (plan, id) => RecipeWriter.Apply(plan, Path.Combine(w.Root, "journal", id + ".json"), Path.Combine(w.Root, "backups", id), Path.Combine(w.Root, "ledger.jsonl"),
                new HashSet<string>(), "user", DateTime.Now));
    }

    [Test]
    public static void Two_names_with_one_file_name_do_not_overwrite_each_other()
    {
        var (w, plan, apply) = OneFile();
        using var world = w;
        var j = apply(plan("""{"mod":"Far View","recipes":[{"id":"s","what":"perk","form":"P"}]}""", []), "1");
        var other = plan("""{"mod":"Far-View","recipes":[{"id":"s","what":"perk","form":"Q"}]}""", [j]).Files.Single();
        Assert.Equal("blocked", other.Action, "the other mod's file is not replaced");
        Assert.Contains("'Far View'", other.Why ?? "", "it names the mod");
        Assert.Equal("replace", plan("""{"mod":"Far View","recipes":[{"id":"s","what":"perk","form":"Q"}]}""", [j]).Files.Single().Action, "the mod's own file still is");
    }

    /// <summary>S10: an undo that left a file stays open, and a second run closes it.</summary>
    [Test]
    public static void An_undo_that_left_a_file_can_run_again()
    {
        var (w, plan, apply) = OneFile();
        using var world = w;
        const string spec = """{"mod":"M","recipes":[{"id":"s","what":"perk","form":"P"}]}""";
        var j = apply(plan(spec, []), "1");
        var file = Path.Combine(w.ModDir, "Concord_M_DISTR.ini");
        File.AppendAllText(file, "; mine\n");
        var (open, lines) = RecipeWriter.Undo(j, new HashSet<string>());
        Assert.True(open.Outcome == null && File.Exists(file), "left and open: " + string.Join("; ", lines));
        File.Delete(file);
        var (closed, _) = RecipeWriter.Undo(open, new HashSet<string>());
        Assert.Contains("undone", closed.Outcome ?? "", "the file gone: closed");

        // a file in use
        j = apply(plan(spec, []), "2");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            (open, lines) = RecipeWriter.Undo(j, new HashSet<string>());
        Assert.True(open.Outcome == null && lines.Single().StartsWith("LEFT (in use", StringComparison.Ordinal), "in use: " + string.Join("; ", lines));
        (closed, _) = RecipeWriter.Undo(open, new HashSet<string>());
        Assert.True(closed.Outcome != null && !File.Exists(file), "then it goes");
    }

    /// <summary>A stop between two files, or a file that cannot be written: nothing is left behind.</summary>
    [Test]
    public static void An_apply_that_cannot_write_a_file_takes_the_others_back()
    {
        var (w, plan, apply) = OneFile();
        using var world = w;
        w.Loose("KID", "SKSE/Plugins/po3_KeywordItemDistributor.dll", "dll");
        var v = new Dictionary<string, string?> { ["po3_SpellPerkItemDistributor.dll"] = "7.3.0", ["po3_KeywordItemDistributor.dll"] = "4.1.0" };
        var spec = w.Spec("""{"mod":"M","recipes":[{"id":"s","what":"perk","form":"P"},{"id":"k","form":"K","to":{"items":"Armor"}}]}""");
        var both = WithVersions(v, () => RecipeWriter.Plan(spec, w.V, Active, w.ModDir, false, [], false, DateTime.Now));
        Directory.CreateDirectory(Path.Combine(w.ModDir, both.Files[1].Rel)); // a folder of the second file's name
        var said = "";
        try { apply(both, "1"); }
        catch (InvalidOperationException e) { said = e.Message; }
        Assert.Contains("cannot be written", said, "it says why");
        Assert.False(File.Exists(Path.Combine(w.ModDir, both.Files[0].Rel)), "the first file is taken back");
        Assert.True(Json.Read<RecipeJournal>(Path.Combine(w.Root, "journal", "1.json"))!.Outcome != null, "and the apply is closed");
    }
}
