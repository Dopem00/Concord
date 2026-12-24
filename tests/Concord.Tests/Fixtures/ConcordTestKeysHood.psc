Scriptname ConcordTestKeysHood extends Quest
{Hotkey fixture (HotkeyVerdictTests): the quest script that registers MCM Helper's key. It has no load event of its own;
ConcordTestKeysPlayer calls it. The second key is registered only from the menu.}

Function Setup()
	RegisterForKey(MCM.GetModSettingInt("Hood_Id", "iHoodKey:Controls"))
EndFunction

Event OnSettingChange(string a_ID)
	RegisterForKey(MCM.GetModSettingInt("Hood_Id", "iCapeKey:Controls"))
EndEvent
