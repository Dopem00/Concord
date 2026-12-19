Scriptname ConcordTestGates extends Quest
{Fixture for Concord's tests: one function per case the bytecode proofs must get right. Compiled once with the
Creation Kit's PapyrusCompiler (tests\Concord.Tests\Fixtures\build.cmd); the .pex is committed.}

Bool Property Enabled Auto
Bool Property Messages Auto
Int Property Chance Auto
GlobalVariable Property Mode Auto

Function DoThing()
	Mode.SetValue(1.0)
EndFunction

Function Notify(String msg)
	Debug.Notification(msg)
EndFunction

; a plain gate around a plain roll: Enabled runs it only when true
Function PlainGate()
	If Enabled
		If Utility.RandomInt(1, 100) <= Chance
			DoThing()
		EndIf
	EndIf
EndFunction

; the roll in the else part of a negated if: still only when Enabled is true
Function NegatedElse()
	If !Enabled
		Debug.Trace("off")
	Else
		If Utility.RandomInt(1, 100) <= Chance
			DoThing()
		EndIf
	EndIf
EndFunction

; Chance 100 stops the roll but turns the result on: no rule may come out of this
Function OrChance()
	Bool b = Chance >= 100 || Utility.RandomInt(1, 100) <= Chance
	If b
		DoThing()
	EndIf
EndFunction

; Enabled guards the roll in an and-chain
Function AndChain()
	If Enabled && Utility.RandomInt(1, 100) <= Chance
		DoThing()
	EndIf
EndFunction

; a float global compared with an int literal (the literal is cast into a temp)
Function GlobalLiteral()
	If Mode.GetValue() == 1
		If Utility.RandomInt(1, 100) <= Chance
			DoThing()
		EndIf
	EndIf
EndFunction

; a local set inside an if and tested later: merged, proves nothing
Function MergedLocal()
	Bool x = False
	If Enabled
		x = True
	EndIf
	If x
		If Utility.RandomInt(1, 100) <= Chance
			DoThing()
		EndIf
	EndIf
EndFunction

; arithmetic on the source: "Chance - 1 == 0" is no rule on Chance
Function Computed()
	Int c = Chance - 1
	If c == 0
		If Utility.RandomInt(1, 100) <= 50
			DoThing()
		EndIf
	EndIf
EndFunction

; the roll before the if, its test inside: a test gate
Function RollFirst()
	Int r = Utility.RandomInt(1, 100)
	If Enabled
		If r <= Chance
			DoThing()
		EndIf
	EndIf
EndFunction

; chatter only (through a helper and directly) next to a mechanic
Function Chatter()
	If Messages
		Notify("hello")
	EndIf
EndFunction

Function ChatterDirect()
	If Messages
		Debug.Notification("direct")
	EndIf
EndFunction

Function Mechanic()
	If Enabled
		DoThing()
	EndIf
EndFunction

; a chance handed to a helper
Function Maybe(Int p)
	If Utility.RandomInt(1, 100) <= p
		DoThing()
	EndIf
EndFunction

Function CallsMaybe()
	Maybe(Chance)
EndFunction
