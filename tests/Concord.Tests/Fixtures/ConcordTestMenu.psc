Scriptname ConcordTestMenu extends SKI_ConfigBase
{Pages from the compiled code (SkyUiMcmExtractor without a decompile): literal and Pages[n] tests, the opening page,
helpers, a page parameter handed on, a helper under two pages, a footer outside every test.}

bool Property Enabled = true Auto
float Property Rate = 1.0 Auto

Event OnConfigInit()
	Pages = new string[3]
	Pages[0] = "$General"
	Pages[1] = "$Advanced"
	Pages[2] = "$Debug"
EndEvent

Event OnPageReset(string a_page)
	If a_page == ""
		AddTextOption("Welcome", "")
		TwoPages()
	ElseIf a_page == Pages[0]
		AddToggleOption("$Enabled", Enabled)
		AddSliderOption("Rate", Rate)
	ElseIf a_page == "$Advanced"
		AdvancedPage()
		TwoPages()
	ElseIf a_page == Pages[2]
		SharedPage(a_page)
	EndIf
	CommonFooter()
EndEvent

Function AdvancedPage()
	AddToggleOptionST("AdvState", "Advanced thing", false)
	DeeperHelper()
EndFunction

Function DeeperHelper()
	AddHeaderOption("Deep")
EndFunction

Function SharedPage(string p)
	If p == Pages[2]
		AddTextOption("Debug info", "")
	EndIf
EndFunction

Function TwoPages()
	AddTextOption("Either page", "")
EndFunction

Function CommonFooter()
	AddTextOption("Footer", "")
EndFunction
