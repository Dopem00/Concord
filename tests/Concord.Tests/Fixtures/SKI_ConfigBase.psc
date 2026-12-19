Scriptname SKI_ConfigBase extends Quest
{Stand-in for SkyUI's menu base script: only what ConcordTestMenu compiles against.}

string[] Property Pages Auto

Event OnConfigInit()
EndEvent

Event OnPageReset(string a_page)
EndEvent

int Function AddHeaderOption(string a_text, int a_flags = 0)
	return 0
EndFunction

int Function AddTextOption(string a_text, string a_value, int a_flags = 0)
	return 0
EndFunction

int Function AddToggleOption(string a_text, bool a_checked, int a_flags = 0)
	return 0
EndFunction

int Function AddSliderOption(string a_text, float a_value, string a_formatString = "{0}", int a_flags = 0)
	return 0
EndFunction

Function AddToggleOptionST(string a_stateName, string a_text, bool a_checked, int a_flags = 0)
EndFunction
