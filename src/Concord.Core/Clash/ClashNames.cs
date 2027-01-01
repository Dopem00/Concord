namespace Concord.Core.Clash;

/// <summary>Names the game's own files only hold as numbers: what a condition asks, the values of a person, the places a perk
/// works at. "number:Name", and for a condition its two parameters: R a record, A a value of a person, S female or male,
/// X an axis, N a number, - unused.</summary>
internal static class ClashNames
{
    public const string Conditions =
        "0:GetWantBlocking 1:GetDistance:R 5:GetLocked 6:GetPos:X 8:GetAngle:X 10:GetStartingPos:X 11:GetStartingAngle:X " +
        "12:GetSecondsPassed 14:GetActorValue:A 18:GetCurrentTime 24:GetScale 25:IsMoving 26:IsTurning 27:GetLineOfSight:R " +
        "32:GetInSameCell:R 35:GetDisabled 36:MenuMode 39:GetDisease 41:GetClothingValue 42:SameFaction:R 43:SameRace:R " +
        "44:SameSex:R 45:GetDetected:R 46:GetDead 47:GetItemCount:R 48:GetGold 49:GetSleeping 50:GetTalkedToPC " +
        "53:GetScriptVariable:R 56:GetQuestRunning:R 58:GetStage:R 59:GetStageDone:RN 60:GetFactionRankDifference:RR " +
        "61:GetAlarmed 62:IsRaining 63:GetAttacked 64:GetIsCreature 65:GetLockLevel 66:GetShouldAttack:R 67:GetInCell:R " +
        "68:GetIsClass:R 69:GetIsRace:R 70:GetIsSex:S 71:GetInFaction:R 72:GetIsID:R 73:GetFactionRank:R 74:GetGlobalValue:R " +
        "75:IsSnowing 77:GetRandomPercent 79:GetQuestVariable:R 80:GetLevel 81:IsRotating 84:GetDeadCount:R 91:GetIsAlerted " +
        "98:GetPlayerControlsDisabled:NN 99:GetHeadingAngle:R 101:IsWeaponMagicOut 102:IsTorchOut 103:IsShieldOut " +
        "106:IsFacingUp 107:GetKnockedState 108:GetWeaponAnimType 109:IsWeaponSkillType:A 110:GetCurrentAIPackage " +
        "111:IsWaiting 112:IsIdlePlaying 116:IsIntimidatedbyPlayer 117:IsPlayerInRegion:R 118:GetActorAggroRadiusViolated " +
        "122:GetCrime:RN 123:IsGreetingPlayer 125:IsGuard 127:HasBeenEaten 128:GetStaminaPercentage 129:GetPCIsClass:R " +
        "130:GetPCIsRace:R 131:GetPCIsSex:S 132:GetPCInFaction:R 133:SameFactionAsPC 134:SameRaceAsPC 135:SameSexAsPC " +
        "136:GetIsReference:R 141:IsTalking 142:GetWalkSpeed 143:GetCurrentAIProcedure 144:GetTrespassWarningLevel " +
        "145:IsTrespassing 146:IsInMyOwnedCell 147:GetWindSpeed 148:GetCurrentWeatherPercent 149:GetIsCurrentWeather:R " +
        "150:IsContinuingPackagePCNear 152:GetIsCrimeFaction:R 153:CanHaveFlames 154:HasFlames 157:GetOpenState " +
        "159:GetSitting 161:GetIsCurrentPackage:R 162:IsCurrentFurnitureRef:R 163:IsCurrentFurnitureObj:R 170:GetDayOfWeek " +
        "172:GetTalkedToPCParam:R 175:IsPCSleeping 176:IsPCAMurderer 180:HasSameEditorLocAsRef:RR " +
        "181:HasSameEditorLocAsRefAlias:NR 182:GetEquipped:R 185:IsSwimming 190:GetAmountSoldStolen 192:GetIgnoreCrime " +
        "193:GetPCExpelled:R 195:GetPCFactionMurder:R 197:GetPCEnemyofFaction:R 199:GetPCFactionAttack:R 203:GetDestroyed " +
        "214:HasMagicEffect:R 215:GetDefaultOpen 219:GetAnimAction 223:IsSpellTarget:R 224:GetVATSMode " +
        "225:GetPersuasionNumber 226:GetVampireFeed 227:GetCannibal 228:GetIsClassDefault:R 229:GetClassDefaultMatch " +
        "230:GetInCellParam:RR 235:GetVatsTargetHeight 237:GetIsGhost 242:GetUnconscious 244:GetRestrained " +
        "246:GetIsUsedItem:R 247:GetIsUsedItemType:N 248:IsScenePlaying:R 249:IsInDialogueWithPlayer " +
        "250:GetLocationCleared:R 254:GetIsPlayableRace 255:GetOffersServicesNow 258:HasAssociationType:RR " +
        "259:HasFamilyRelationship:R 261:HasParentRelationship:R 262:IsWarningAbout:R 263:IsWeaponOut 264:HasSpell:R " +
        "265:IsTimePassing 266:IsPleasant 267:IsCloudy 274:IsSmallBump 277:GetBaseActorValue:A 278:IsOwner:R " +
        "280:IsCellOwner:RR 282:IsHorseStolen 285:IsLeftUp 286:IsSneaking 287:IsRunning 288:GetFriendHit 289:IsInCombat " +
        "300:IsInInterior 304:IsWaterObject 305:GetPlayerAction 306:IsActorUsingATorch 309:IsXBox 310:GetInWorldspace:R " +
        "312:GetPCMiscStat:N 313:GetPairedAnimation 314:IsActorAVictim 315:GetTotalPersuasionNumber 318:GetIdleDoneOnce " +
        "320:GetNoRumors 323:GetCombatState 325:GetWithinPackageLocation:N 327:IsRidingMount 329:IsFleeing " +
        "332:IsInDangerousWater 338:GetIgnoreFriendlyHits 339:IsPlayersLastRiddenMount 353:IsActor 354:IsEssential " +
        "358:IsPlayerMovingIntoNewSpace 359:GetInCurrentLoc:R 360:GetInCurrentLocAlias:N 361:GetTimeDead 362:HasLinkedRef:R " +
        "365:IsChild 366:GetStolenItemValueNoCrime:R 367:GetLastPlayerAction 368:IsPlayerActionActive:N " +
        "370:IsTalkingActivatorActor:R 372:IsInList:R 373:GetStolenItemValue:R 375:GetCrimeGoldViolent:R " +
        "376:GetCrimeGoldNonviolent:R 378:HasShout:R 381:GetHasNote 390:GetHitLocation 391:IsPC1stPerson 396:GetCauseofDeath " +
        "397:IsLimbGone:N 398:IsWeaponInList:R 402:IsBribedbyPlayer 403:GetRelationshipRank:R 407:GetVATSValue " +
        "408:IsKiller:R 409:IsKillerObject:R 410:GetFactionCombatReaction:RR 414:Exists:R 415:GetGroupMemberCount " +
        "416:GetGroupTargetCount 426:GetIsVoiceType:R 427:GetPlantedExplosive 429:IsScenePackageRunning " +
        "430:GetHealthPercentage 432:GetIsObjectType:N 434:GetDialogueEmotion 435:GetDialogueEmotionValue " +
        "437:GetIsCreatureType 444:GetInCurrentLocFormList:R 445:GetInZone:R 446:GetVelocity:X 447:GetGraphVariableFloat:-N " +
        "448:HasPerk:R 449:GetFactionRelation:R 450:IsLastIdlePlayed:R 453:GetPlayerTeammate 454:GetPlayerTeammateCount " +
        "458:GetActorCrimePlayerEnemy 459:GetCrimeGold:R 463:IsPlayerGrabbedRef:R 465:GetKeywordItemCount:R " +
        "470:GetDestructionStage 473:GetIsAlignment:N 476:IsProtected 477:GetThreatRatio:R 479:GetIsUsedItemEquipType:R " +
        "487:IsCarryable 488:GetConcussed 491:GetMapMarkerVisible 493:PlayerKnows:R 494:GetPermanentActorValue:A " +
        "495:GetKillingBlowLimb 497:CanPayCrimeGold:R 499:GetDaysInJail 500:EPAlchemyGetMakingPoison " +
        "501:EPAlchemyEffectHasKeyword:R 503:GetAllowWorldInteractions 508:GetLastHitCritical 513:IsCombatTarget:R " +
        "515:GetVATSRightAreaFree:R 516:GetVATSLeftAreaFree:R 517:GetVATSBackAreaFree:R 518:GetVATSFrontAreaFree:R " +
        "519:GetLockIsBroken 520:IsPS3 521:IsWin32 522:GetVATSRightTargetVisible:R 523:GetVATSLeftTargetVisible:R " +
        "524:GetVATSBackTargetVisible 525:GetVATSFrontTargetVisible:R 528:IsInCriticalStage:N 530:GetXPForNextLevel " +
        "533:GetInfamy:R 534:GetInfamyViolent:R 535:GetInfamyNonViolent:R 543:GetQuestCompleted:R 547:IsGoreDisabled " +
        "550:IsSceneActionComplete:RN 552:GetSpellUsageNum:R 554:GetActorsInHigh 555:HasLoaded3D 560:HasKeyword:R " +
        "561:HasRefType:R 562:LocationHasKeyword:R 563:LocationHasRefType:R 565:GetIsEditorLocation:R 566:GetIsAliasRef:N " +
        "567:GetIsEditorLocAlias:N 568:IsSprinting 569:IsBlocking 570:HasEquippedSpell:T 571:GetCurrentCastingType:T " +
        "572:GetCurrentDeliveryType:T 574:GetAttackState 576:GetEventData:NN 577:IsCloserToAThanB:RR 579:GetEquippedShout:R " +
        "580:IsBleedingOut 584:GetRelativeAngle:RX 589:GetMovementDirection 590:IsInScene 591:GetRefTypeDeadCount:RR " +
        "592:GetRefTypeAliveCount:RR 594:GetIsFlying 595:IsCurrentSpell:RT 596:SpellHasKeyword:TR 597:GetEquippedItemType:T " +
        "598:GetLocationAliasCleared:N 600:GetLocAliasRefTypeDeadCount:NR 601:GetLocAliasRefTypeAliveCount:NR " +
        "602:IsWardState:N 603:IsInSameCurrentLocAsRef:RR 604:IsInSameCurrentLocAsRefAlias:NR 605:LocAliasIsLocation:NR " +
        "606:GetKeywordDataForLocation:RR 608:GetKeywordDataForAlias:NR 610:LocAliasHasKeyword:NR 611:IsNullPackageData:N " +
        "612:GetNumericPackageData:N 613:IsFurnitureAnimType:N 614:IsFurnitureEntryType:N 615:GetHighestRelationshipRank " +
        "616:GetLowestRelationshipRank 617:HasAssociationTypeAny:R 618:HasFamilyRelationshipAny 619:GetPathingTargetOffset:X " +
        "620:GetPathingTargetAngleOffset:X 621:GetPathingTargetSpeed 622:GetPathingTargetSpeedAngle:X 623:GetMovementSpeed " +
        "624:GetInContainer:R 625:IsLocationLoaded:R 626:IsLocAliasLoaded:N 627:IsDualCasting 629:GetVMQuestVariable:R " +
        "630:GetVMScriptVariable:R 631:IsEnteringInteractionQuick 632:IsCasting 633:GetFlyingState 635:IsInFavorState " +
        "636:HasTwoHandedWeaponEquipped 637:IsExitingInstant 638:IsInFriendStateWithPlayer 639:GetWithinDistance:RN " +
        "640:GetActorValuePercent:A 641:IsUnique 642:GetLastBumpDirection 644:IsInFurnitureState:N 645:GetIsInjured " +
        "646:GetIsCrashLandRequest 647:GetIsHastyLandRequest 650:IsLinkedTo:RR 651:GetKeywordDataForCurrentLocation:R " +
        "652:GetInSharedCrimeFaction:R 654:GetBribeSuccess 655:GetIntimidateSuccess 656:GetArrestedState " +
        "657:GetArrestingActor 659:EPTemperingItemIsEnchanted 660:EPTemperingItemHasKeyword:R 664:GetReplacedItemType:T " +
        "672:IsAttacking 673:IsPowerAttacking 674:IsLastHostileActor 675:GetGraphVariableInt:-N 676:GetCurrentShoutVariation " +
        "678:ShouldAttackKill:R 680:GetActivatorHeight 681:EPMagic_IsAdvanceSkill:A 682:WornHasKeyword:R " +
        "683:GetPathingCurrentSpeed 684:GetPathingCurrentSpeedAngle:X 691:EPModSkillUsage_AdvanceObjectHasKeyword:R " +
        "692:EPModSkillUsage_IsAdvanceAction:N 693:EPMagic_SpellHasKeyword:R 694:GetNoBleedoutRecovery " +
        "696:EPMagic_SpellHasSkill:A 697:IsAttackType:R 698:IsAllowedToFly 699:HasMagicEffectKeyword:R 700:IsCommandedActor " +
        "701:IsStaggered 702:IsRecoiling 703:IsExitingInteractionQuick 704:IsPathing 705:GetShouldHelp:R " +
        "706:HasBoundWeaponEquipped:T 707:GetCombatTargetHasKeyword:R 709:GetCombatGroupMemberCount 710:IsIgnoringCombat " +
        "711:GetLightLevel 713:SpellHasCastingPerk:R 714:IsBeingRidden 715:IsUndead 716:GetRealHoursPassed " +
        "718:IsUnlockedDoor 719:IsHostileToActor:R 720:GetTargetHeight:R 721:IsPoison 722:WornApparelHasKeywordCount:R " +
        "723:GetItemHealthPercent 724:EffectWasDualCast 725:GetKnockedStateEnum 726:DoesNotExist 730:IsOnFlyingMount " +
        "731:CanFlyHere 732:IsFlyingMountPatrolQueud 733:IsFlyingMountFastTravelling 734:IsOverEncumbered 735:GetActorWarmth " +
        "1024:GetSKSEVersion 1025:GetSKSEVersionMinor 1026:GetSKSEVersionBeta 1027:GetSKSERelease " +
        "1028:ClearInvalidRegistrations";

    public const string ActorValues =
        "0:Aggression 1:Confidence 2:Energy 3:Morality 4:Mood 5:Assistance 6:OneHanded 7:TwoHanded 8:Archery 9:Block " +
        "10:Smithing 11:HeavyArmor 12:LightArmor 13:Pickpocket 14:Lockpicking 15:Sneak 16:Alchemy 17:Speech 18:Alteration " +
        "19:Conjuration 20:Destruction 21:Illusion 22:Restoration 23:Enchanting 24:Health 25:Magicka 26:Stamina 27:HealRate " +
        "28:MagickaRate 29:StaminaRate 30:SpeedMult 31:InventoryWeight 32:CarryWeight 33:CriticalChance 34:MeleeDamage " +
        "35:UnarmedDamage 36:Mass 37:VoicePoints 38:VoiceRate 39:DamageResist 40:PoisonResist 41:ResistFire 42:ResistShock " +
        "43:ResistFrost 44:ResistMagic 45:ResistDisease 53:Paralysis 54:Invisibility 55:NightEye 56:DetectLifeRange " +
        "57:WaterBreathing 58:WaterWalking 60:Fame 61:Infamy 62:JumpingBonus 63:WardPower 64:RightItemCharge 65:ArmorPerks " +
        "66:ShieldPerks 67:WardDeflection 68:Variable01 69:Variable02 70:Variable03 71:Variable04 72:Variable05 " +
        "73:Variable06 74:Variable07 75:Variable08 76:Variable09 77:Variable10 78:BowSpeedBonus 79:FavorActive " +
        "80:FavorsPerDay 81:FavorsPerDayTimer 82:LeftItemCharge 83:AbsorbChance 84:Blindness 85:WeaponSpeedMult " +
        "86:ShoutRecoveryMult 87:BowStaggerBonus 88:Telekinesis 89:FavorPointsBonus 90:LastBribedIntimidated " +
        "91:LastFlattered 92:MovementNoiseMult 93:BypassVendorStolenCheck 94:BypassVendorKeywordCheck 95:WaitingForPlayer " +
        "96:OneHandedModifier 97:TwoHandedModifier 98:MarksmanModifier 99:BlockModifier 100:SmithingModifier " +
        "101:HeavyArmorModifier 102:LightArmorModifier 103:PickpocketModifier 104:LockpickingModifier 105:SneakingModifier " +
        "106:AlchemyModifier 107:SpeechcraftModifier 108:AlterationModifier 109:ConjurationModifier 110:DestructionModifier " +
        "111:IllusionModifier 112:RestorationModifier 113:EnchantingModifier 114:OneHandedSkillAdvance " +
        "115:TwoHandedSkillAdvance 116:MarksmanSkillAdvance 117:BlockSkillAdvance 118:SmithingSkillAdvance " +
        "119:HeavyArmorSkillAdvance 120:LightArmorSkillAdvance 121:PickpocketSkillAdvance 122:LockpickingSkillAdvance " +
        "123:SneakingSkillAdvance 124:AlchemySkillAdvance 125:SpeechcraftSkillAdvance 126:AlterationSkillAdvance " +
        "127:ConjurationSkillAdvance 128:DestructionSkillAdvance 129:IllusionSkillAdvance 130:RestorationSkillAdvance " +
        "131:EnchantingSkillAdvance 132:LeftWeaponSpeedMultiply 133:DragonSouls 134:CombatHealthRegenMultiply " +
        "135:OneHandedPowerModifier 136:TwoHandedPowerModifier 137:MarksmanPowerModifier 138:BlockPowerModifier " +
        "139:SmithingPowerModifier 140:HeavyArmorPowerModifier 141:LightArmorPowerModifier 142:PickpocketPowerModifier " +
        "143:LockpickingPowerModifier 144:SneakingPowerModifier 145:AlchemyPowerModifier 146:SpeechcraftPowerModifier " +
        "147:AlterationPowerModifier 148:ConjurationPowerModifier 149:DestructionPowerModifier 150:IllusionPowerModifier " +
        "151:RestorationPowerModifier 152:EnchantingPowerModifier 153:DragonRend 154:AttackDamageMult 155:HealRateMult " +
        "156:MagickaRateMult 157:StaminaRateMult 158:WerewolfPerks 159:VampirePerks 160:GrabActorOffset 161:Grabbed " +
        "163:ReflectDamage";

    public const string PerkEntryPoints =
        "0:CalculateWeaponDamage 1:CalculateMyCriticalHitChance 2:CalculateMyCriticalHitDamage 3:CalculateMineExplodeChance " +
        "4:AdjustLimbDamage 5:AdjustBookSkillPoints 6:ModRecoveredHealth 7:GetShouldAttack 8:ModBuyPrices " +
        "9:AddLeveledListOnDeath 10:GetMaxCarryWeight 11:ModAddictionChance 12:ModAddictionDuration " +
        "13:ModPositiveChemDuration 14:Activate 15:IgnoreRunningDurationDetection 16:IgnoreBrokenLock " +
        "17:ModEnemyCriticalHitChance 18:ModSneakAttackMult 19:ModMaxPlacableMinex 20:ModBowZoom 21:ModRecoverArrowChance " +
        "22:ModSkillUse 23:ModTelekinesisDistance 24:ModTelekinesisDamageMult 25:ModTelekinesisDamage 26:ModBashingDamage " +
        "27:ModPowerAttackStamina 28:ModPowerAttackDamage 29:ModSpellMagnitude 30:ModSpellDuration " +
        "31:ModSecondaryValueWeight 32:ModArmorWeight 33:ModIncomingStagger 34:ModTargetStagger 35:ModAttackDamage " +
        "36:ModIncomingDamage 37:ModTargetDamageResistance 38:ModSpellCost 39:ModPercentBlocked " +
        "40:ModShieldDefectArrowChance 41:ModIncomingSpellMagnitude 42:ModIncomingSpellDuration 43:ModPlayerIntimidation " +
        "44:ModPlayerReputation 45:ModFavorPoints 46:ModBribeAmount 47:ModDetectionLight 49:ModSoulGemRecharge " +
        "50:SetSweepAttack 51:ApplyCombatHitSpell 52:ApplyBashingSpell 53:ApplyReanimateSpell 54:SetBooleanGraphVariable " +
        "55:ModSpellCastingSoundEvent 56:ModPickpocketChance 57:ModDetectionSneakSkill 58:ModFallingDamage " +
        "59:ModLockpickSweetSpot 60:ModSellPrices 61:CanPickpocketEquippedItem 62:ModLockpicLevelAllowed " +
        "63:SetLockpickStartingArc 64:SetProgressionPicking 65:MakeLockpicksUnbreakable 66:ModAlchemyEffectiveness " +
        "67:ApplyWeaponSwingSpell 68:ModCommandedActorLimit 69:ApplySneakingSpell 70:ModPlayerMagicSlowdown " +
        "71:ModWardMagickaAbsorptionPct 72:ModInitialIngredientEffectsLearned 73:PurifyAlchemyIngredients " +
        "74:FilterActivation 75:CanDualCastSpell 76:ModTemperingHealth 77:ModEnchantmentPower " +
        "78:ModSoulPercentCapturedToWeapon 79:ModSoulGemEnchanting 80:ModNumAppliedEnchantmentsAllowed 81:SetActivateLabel " +
        "82:ModShoutOk 83:ModPoisonDoseCount 84:ShouldApplyPlacedItem 85:ModArmorRating 86:ModLockpickingCrimeChance " +
        "87:ModIngredientsHarvested 88:ModSpellRange 89:ModPotionsCreated 90:ModLockpickingKeyRewardChance " +
        "91:AllowMountActor";
}
