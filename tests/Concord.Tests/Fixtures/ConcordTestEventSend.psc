Scriptname ConcordTestEventSend extends Quest
{Sends the fixtures' mod events (ModEventTests): a plain SendModEvent with arguments built in temps, and a custom
event made with ModEvent.Create and pushed values.}

MiscObject Property Gold001 Auto
Int Property Count Auto
String Property Who Auto

Function Pay(Actor akTarget)
	akTarget.AddItem(Gold001 as Form, Count / 2)
	SendModEvent("CT_Paid", Who + "_paid", Count as Float)
EndFunction

Function Tell(Actor akTarget)
	Int handle = ModEvent.Create("CT_Custom")
	If handle
		ModEvent.PushForm(handle, akTarget)
		ModEvent.PushString(handle, "struggle")
		ModEvent.PushInt(handle, Count)
		ModEvent.Send(handle)
	EndIf
EndFunction
