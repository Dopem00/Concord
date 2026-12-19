Scriptname ConcordTestKeys extends Quest
{Hotkey context fixtures (KeyContextTests, G3): one OnKeyDown handler whose keys are live in different contexts - a
menu check, a dialogue check behind an early return, a scene check in an and, an or code cannot read, a scene check
inside a helper, a return inside an inner if, a literal key code.}

ConcordTestSexLab Property SexLab Auto
Actor Property PlayerRef Auto
GlobalVariable Property MenuKeyGlobal Auto
Int Property StruggleKey = 48 Auto
Int Property TalkKey = 20 Auto
Int Property PlainKey = 21 Auto
Int Property MixedKey = 22 Auto
Int Property HelperKey = 23 Auto
Int Property NestedKey = 24 Auto
Int count

Event OnInit()
	RegisterForKey(StruggleKey)
	RegisterForKey(TalkKey)
	RegisterForKey(PlainKey)
	RegisterForKey(MixedKey)
	RegisterForKey(HelperKey)
	RegisterForKey(MenuKeyGlobal.GetValueInt())
	RegisterForKey(35)
EndEvent

Event OnKeyDown(Int keyCode)
	If keyCode == MenuKeyGlobal.GetValueInt()
		If Utility.IsInMenuMode()
			count += 1
		EndIf
		Return
	EndIf
	If keyCode == TalkKey
		If !PlayerRef.IsInDialogueWithPlayer()
			Return
		EndIf
		Debug.Notification("talk")
		Return
	EndIf
	If Utility.IsInMenuMode()
		Return
	EndIf
	If keyCode == StruggleKey && SexLab.IsActorActive(PlayerRef)
		Struggle()
	ElseIf keyCode == PlainKey
		Debug.Notification("plain")
	ElseIf keyCode == MixedKey
		If SexLab.IsActorActive(PlayerRef) || PlayerRef.IsInDialogueWithPlayer()
			Debug.Notification("mixed")
		EndIf
	ElseIf keyCode == HelperKey
		Helper()
	ElseIf keyCode == NestedKey
		Nested()
	ElseIf keyCode == 35
		Debug.Notification("literal")
	EndIf
EndEvent

Function Struggle()
	count += 1
EndFunction

Function Helper()
	If !SexLab.IsActorActive(PlayerRef)
		Return
	EndIf
	count += 2
EndFunction

Function Nested()
	If !SexLab.IsActorActive(PlayerRef)
		If count > 5
			Return
		EndIf
	EndIf
	count += 3
EndFunction
