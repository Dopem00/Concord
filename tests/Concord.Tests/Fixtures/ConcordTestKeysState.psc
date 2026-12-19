Scriptname ConcordTestKeysState extends Quest
{Hotkey context fixture (KeyContextTests, G3): a key handler that exists only in a scene-named state.}

Int Property EscapeKey = 57 Auto
Int tries

Event OnInit()
	RegisterForKey(EscapeKey)
EndEvent

State Struggling
	Event OnKeyDown(Int keyCode)
		tries += 1
	EndEvent
EndState
