Scriptname ConcordTestHud extends Quest
{Rule B11 fixtures (HudTests): a HUD widget that shows another mod's number, and messages that report the same number -
directly, and through a helper that only notifies.}

ConcordTestStat Property Stat Auto
iWant_Widgets Property Widgets Auto
Bool Property ShowMessages = True Auto
Int meter

Function Draw()
	Widgets.setMeterPercent(meter, Stat.GetLevel())
EndFunction

Function Report()
	If ShowMessages
		Debug.Notification("Level " + Stat.GetLevel())
	EndIf
EndFunction

Function ReportViaHelper()
	If ShowMessages
		Tell(Stat.GetLevel())
	EndIf
EndFunction

Function Tell(Int level)
	Debug.Notification("Level " + level)
EndFunction
