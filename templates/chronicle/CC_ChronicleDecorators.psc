Scriptname CC_ChronicleDecorators Hidden
{Concord Chronicle - SkyrimNet decorators (template; Concord compiles it on the user's PC). A standalone Hidden script with
Global functions that all return String: the shape SkyrimNet dispatches (a decorator hosted on a quest script, or one that
returns Bool, registers but then fails at lookup - documented by SkyrimNet Relationships). For eligibility rules a
decorator answers "" for no and a non-empty string for yes, and the rule compares with != "" (SeverActions' rule: string
compare, never == true). A mod-added decorator works on the speaker or the target only (SkyrimNet devkit).}

CC_Chronicle Function Main() Global
	Return Quest.GetQuest("CC_ChronicleQuest") as CC_Chronicle
EndFunction

; {{ concord_chronicle(actorUUID) }}: every chronicle the character takes part in (all of it) or saw part of (what they saw).
String Function Chronicle(Actor akActor) Global
	CC_Chronicle c = Main()
	If !c || !akActor
		Return ""
	EndIf
	Return c.TextFor(akActor)
EndFunction

; concord_in_chronicle(currentActor) != "": the character takes part in an open chronicle (the answer is its id).
String Function InChronicle(Actor akActor) Global
	CC_Chronicle c = Main()
	If !c || !akActor
		Return ""
	EndIf
	Return c.OpenWith(akActor)
EndFunction

; concord_knows_chronicle(currentActor) != "": the character knows a chronicle - takes part, saw or heard of it (the
; answer is the newest one's id). The Tell action's rule.
String Function KnowsChronicle(Actor akActor) Global
	CC_Chronicle c = Main()
	If !c || !akActor
		Return ""
	EndIf
	Return c.KnownAbout(akActor, "")
EndFunction

; concord_player_free(player) != "": no open chain owns the player (one owner at a time).
String Function PlayerFree(Actor akActor) Global
	If StorageUtil.GetStringValue(None, "concord.player_status", "free") == "free"
		Return "free"
	EndIf
	Return ""
EndFunction

; {{ concord_player_status(player.UUID) }}: free | the status of the newest open chain that sets one (captive, owned...).
String Function PlayerStatus(Actor akActor) Global
	Return StorageUtil.GetStringValue(None, "concord.player_status", "free")
EndFunction
