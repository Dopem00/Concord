Scriptname ConcordTestEventListen extends Quest
{Listens for the fixtures' mod events (ModEventTests), and for one nothing in the list sends.}

Event OnInit()
	RegisterForModEvent("CT_Paid", "OnPaid")
	RegisterForModEvent("CT_Custom", "OnCustom")
	RegisterForModEvent("CT_FromDll", "OnFromDll")
EndEvent

Event OnPaid(String eventName, String strArg, Float numArg, Form sender)
	Debug.Notification(strArg)
EndEvent

Event OnCustom(Form akTarget, String asWhat, Int aiCount)
	Debug.Notification(asWhat)
EndEvent

Event OnFromDll(String eventName, String strArg, Float numArg, Form sender)
EndEvent
