Scriptname CC_ChroniclePlayer extends ReferenceAlias
{Concord Chronicle - the player alias (template). Decorators, mod events and the clock are registered per game session,
so the Chronicle restarts them after every save load.}

Event OnPlayerLoadGame()
	CC_Chronicle c = GetOwningQuest() as CC_Chronicle
	If c
		c.Bootstrap()
	EndIf
EndEvent
