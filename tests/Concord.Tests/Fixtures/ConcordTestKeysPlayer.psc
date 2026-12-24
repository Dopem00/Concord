Scriptname ConcordTestKeysPlayer extends ReferenceAlias
{Hotkey fixture (HotkeyVerdictTests): the small script on the player that calls the quest script at every load.}

ConcordTestKeysHood Property Hood Auto

Event OnPlayerLoadGame()
	Hood.Setup()
EndEvent
