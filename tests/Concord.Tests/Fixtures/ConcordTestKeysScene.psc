Scriptname ConcordTestKeysScene extends Quest
{Hotkey context fixture (KeyContextTests, G3): the key is registered only when a SexLab scene starts (its start event's
callback), and its handler checks nothing.}

Int Property ResistKey = 34 Auto
Int resisted

Event OnInit()
	RegisterForModEvent("HookAnimationStart", "OnBegin")
	RegisterForModEvent("HookAnimationEnd", "OnDone")
EndEvent

Event OnBegin(String eventName, String argString, Float argNum, Form sender)
	RegisterForKey(ResistKey)
EndEvent

Event OnDone(String eventName, String argString, Float argNum, Form sender)
	UnregisterForKey(ResistKey)
EndEvent

Event OnKeyDown(Int keyCode)
	If keyCode == ResistKey
		resisted += 1
	EndIf
EndEvent
