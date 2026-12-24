Scriptname ConcordTestKeysStore extends ReferenceAlias
{Hotkey fixture (HotkeyVerdictTests): a key kept in a JsonUtil file and registered again at every load.}

Event OnPlayerLoadGame()
	RegisterForKey(JsonUtil.GetIntValue("../StompConfig/Keys.json", "stompkey", 37))
EndEvent
