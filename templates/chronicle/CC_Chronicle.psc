Scriptname CC_Chronicle extends Quest
{Concord Chronicle - the runtime (template; Concord compiles it on the user's PC). The code is generic: everything
mod-specific comes from the generated catalogue SKSE\Plugins\Concord\chronicle-catalogue.json ('concord chronicle build').
It keeps a record of every running event chain (an instance of a catalogue type): the live stage, read from the game
whenever it is shown; a dated history with places and the named people who saw each step; the characters' own notes
(promises, rules, debts); second-hand knowledge (a character who knows a chain tells another - action Concord_ChronicleTell
- and the listener knows what the teller knew then, as hearsay from them); compactions Concord prepared ('concord chronicle
compact'), applied at a save load only where the entries still match. It shows each character what they know (decorator concord_chronicle), keeps the player-status
record (StorageUtil "concord.player_status"), and is the clock: once an hour it checks the open chains, and when one waits
on a character it asks that character's AI what they do next and runs the answer through the real SkyrimNet action.
Storage: StorageUtil on this quest, so it lives in the save. Readable mirror: SKSE\Plugins\Concord\Chronicle\<save>.json.}

String Property Catalogue = "../Concord/chronicle-catalogue" AutoReadOnly
String Property Prefix = "[Concord Chronicle] " AutoReadOnly
Int Property RuntimeVersion = 1 AutoReadOnly

; live values that are not stages
Int Property NotRunning = -1000 AutoReadOnly
Int Property Missing = -2000 AutoReadOnly
Int Property MaxWitnesses = 12 AutoReadOnly

Actor PlayerRef
Bool ticking = False
String pendingId = ""
Int pendingDue = -1
Float pendingAt = 0.0
String pendingContext = ""

; ------------------------------------------------------------------ lifecycle

Event OnInit()
	Bootstrap()
EndEvent

; Idempotent: runs at the first start and, through the player alias, after every save load (decorators, mod events and
; the clock are registered per session).
Function Bootstrap()
	PlayerRef = Game.GetPlayer()
	If !JsonUtil.IsGood(Catalogue)
		Log("the catalogue " + Catalogue + ".json is missing or unreadable - rebuild it with 'concord chronicle build'")
	EndIf
	StorageUtil.StringListClear(self, "cc.types")
	Int n = JsonUtil.PathCount(Catalogue, ".types")
	Int i = 0
	While i < n
		StorageUtil.StringListAdd(self, "cc.types", JsonUtil.GetPathStringValue(Catalogue, ".types[" + i + "].id", ""), True)
		i += 1
	EndWhile
	Migrate()
	ApplyCompactions()
	SkyrimNetApi.RegisterDecorator("concord_chronicle", "CC_ChronicleDecorators", "Chronicle")
	SkyrimNetApi.RegisterDecorator("concord_in_chronicle", "CC_ChronicleDecorators", "InChronicle")
	SkyrimNetApi.RegisterDecorator("concord_knows_chronicle", "CC_ChronicleDecorators", "KnowsChronicle")
	SkyrimNetApi.RegisterDecorator("concord_player_status", "CC_ChronicleDecorators", "PlayerStatus")
	SkyrimNetApi.RegisterDecorator("concord_player_free", "CC_ChronicleDecorators", "PlayerFree")
	RegisterForModEvent("Concord_Chronicle", "OnChronicleEvent")
	pendingId = ""
	pendingDue = -1
	ticking = False
	UpdatePlayerStatus()
	RegisterForSingleUpdateGameTime(1.0)
	Log("ready (runtime " + RuntimeVersion + ", catalogue " + JsonUtil.GetPathIntValue(Catalogue, ".version", 0) + "): " + n + " event types, " + StorageUtil.StringListCount(self, "cc.open") + " open")
EndFunction

; Catalogue migration (S12): an instance whose type is no longer in the catalogue follows the entry that lists the old id
; in renamed_from (with the old type's counters, so "once" and cooldowns still hold); others are kept but not shown.
Function Migrate()
	Int na = StorageUtil.StringListCount(self, "cc.all")
	Int orphans = 0
	Int k = 0
	While k < na
		String iid = StorageUtil.StringListGet(self, "cc.all", k)
		String itype = StorageUtil.GetStringValue(self, "cc." + iid + ".type", "")
		If StorageUtil.StringListFind(self, "cc.types", itype) < 0
			Int nt = RenamedTo(itype)
			If nt >= 0
				String newType = TypeId(nt)
				StorageUtil.SetStringValue(self, "cc." + iid + ".type", newType)
				If StorageUtil.GetIntValue(self, "cc.type." + itype + ".n", 0) > StorageUtil.GetIntValue(self, "cc.type." + newType + ".n", 0)
					StorageUtil.SetIntValue(self, "cc.type." + newType + ".n", StorageUtil.GetIntValue(self, "cc.type." + itype + ".n", 0))
				EndIf
				If StorageUtil.GetFloatValue(self, "cc.type." + itype + ".ended", -1000.0) > StorageUtil.GetFloatValue(self, "cc.type." + newType + ".ended", -1000.0)
					StorageUtil.SetFloatValue(self, "cc.type." + newType + ".ended", StorageUtil.GetFloatValue(self, "cc.type." + itype + ".ended", -1000.0))
				EndIf
				Log(iid + ": its type " + itype + " is now " + newType)
			Else
				orphans += 1
			EndIf
		EndIf
		k += 1
	EndWhile
	If orphans > 0
		Log(orphans + " instance(s) of types no longer in the catalogue are kept but not shown")
	EndIf
EndFunction

Int Function RenamedTo(String oldType)
	Int n = StorageUtil.StringListCount(self, "cc.types")
	Int t = 0
	While t < n
		If JsonUtil.FindPathStringElement(Catalogue, TP(t) + ".renamed_from", oldType) >= 0
			Return t
		EndIf
		t += 1
	EndWhile
	Return -1
EndFunction

; ------------------------------------------------------------------ the clock

Event OnUpdateGameTime()
	Tick()
	RegisterForSingleUpdateGameTime(1.0)
EndEvent

Function Tick()
	If ticking
		Return
	EndIf
	ticking = True
	If pendingId != "" && (Utility.GetCurrentGameTime() - pendingAt) * 24.0 > 2.0
		Log(pendingId + ": no answer to the last question - asking again later")
		pendingId = ""
	EndIf
	Int n = StorageUtil.StringListCount(self, "cc.types")
	Int t = 0
	While t < n
		TickType(t)
		t += 1
	EndWhile
	ticking = False
EndFunction

Function TickType(Int t)
	String type = TypeId(t)
	; the open instances follow the game (newest first; a closed one leaves the list)
	Int i = StorageUtil.StringListCount(self, "cc.open") - 1
	While i >= 0
		String id = StorageUtil.StringListGet(self, "cc.open", i)
		If StorageUtil.GetStringValue(self, "cc." + id + ".type", "") == type
			Track(id, t)
		EndIf
		i -= 1
	EndWhile
	; a chain the mod started itself gets an instance when its start condition becomes true (edge, not level)
	If JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".start.op", "") != ""
		Int v = Live(t, "")
		String armed = "cc.type." + type + ".armed"
		If !StartMet(t, v)
			StorageUtil.SetIntValue(self, armed, 1)
		ElseIf StorageUtil.GetIntValue(self, armed, 1) == 1 && CanOpen(t)
			StorageUtil.SetIntValue(self, armed, 0)
			Open(t, None, "", "")
		EndIf
	EndIf
EndFunction

Function Track(String id, Int t)
	Int v = Live(t, id)
	If v == Missing
		Return
	EndIf
	Int old = StorageUtil.GetIntValue(self, "cc." + id + ".value", -3000)
	If v == old && StorageUtil.GetIntValue(self, "cc." + id + ".changed", 1) == 0
		; opened (by a bridge) but the mod never got the chain under way
		Float lapse = JsonUtil.GetPathFloatValue(Catalogue, TP(t) + ".lapse_hours", 0.0)
		If lapse > 0.0 && (Utility.GetCurrentGameTime() - StorageUtil.GetFloatValue(self, "cc." + id + ".start", 0.0)) * 24.0 >= lapse
			Close(id, t, "lapsed", "it never got under way")
			Return
		EndIf
	EndIf
	If v != old
		StorageUtil.SetIntValue(self, "cc." + id + ".changed", 1)
		StorageUtil.SetIntValue(self, "cc." + id + ".value", v)
		StorageUtil.SetFloatValue(self, "cc." + id + ".since", Utility.GetCurrentGameTime())
		StorageUtil.UnsetStringValue(self, "cc." + id + ".asked")
		If v == NotRunning
			Close(id, t, "ended", "its quest stopped")
			Return
		EndIf
		Record(id, t, StageText(t, v))
		String outcome = EndOutcome(t, v)
		If outcome != ""
			Close(id, t, outcome, "")
			Return
		EndIf
		Mirror(id, t)
	EndIf
	Due(id, t, v)
EndFunction

; ------------------------------------------------------------------ instances

String Function Open(Int t, Actor sender, String senderRole, String text)
	String type = TypeId(t)
	Int count = StorageUtil.GetIntValue(self, "cc.type." + type + ".n", 0)
	String id = type + "_" + Pad3(count)
	Float now = Utility.GetCurrentGameTime()
	StorageUtil.SetIntValue(self, "cc.type." + type + ".n", count + 1)
	StorageUtil.StringListAdd(self, "cc.all", id, False)
	StorageUtil.StringListAdd(self, "cc.open", id, False)
	StorageUtil.SetStringValue(self, "cc." + id + ".type", type)
	StorageUtil.SetFloatValue(self, "cc." + id + ".start", now)
	Int nr = JsonUtil.PathCount(Catalogue, TP(t) + ".roles")
	Int r = 0
	While r < nr
		String role = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".roles[" + r + "].name", "")
		Actor who = None
		If sender && role == senderRole
			who = sender
		Else
			who = RoleActor(t, "", role)
		EndIf
		If who
			StorageUtil.SetFormValue(self, "cc." + id + ".role." + role, who)
			Know(who, id)
		EndIf
		r += 1
	EndWhile
	Int v = Live(t, id)
	StorageUtil.SetIntValue(self, "cc." + id + ".value", v)
	; a chain the mod started is under way; one a bridge opened is not until its value moves (else it lapses)
	If sender
		StorageUtil.SetIntValue(self, "cc." + id + ".changed", 0)
	Else
		StorageUtil.SetIntValue(self, "cc." + id + ".changed", 1)
	EndIf
	StorageUtil.SetFloatValue(self, "cc." + id + ".since", now)
	String began = "began"
	If v > NotRunning && EndOutcome(t, v) == ""
		began = "began - " + StageText(t, v)
	EndIf
	If text != ""
		began = began + ". " + text
	EndIf
	Record(id, t, began)
	UpdatePlayerStatus()
	Mirror(id, t)
	Log(id + " opened")
	Return id
EndFunction

Function Close(String id, Int t, String outcome, String text)
	Float now = Utility.GetCurrentGameTime()
	StorageUtil.StringListRemove(self, "cc.open", id, True)
	StorageUtil.SetStringValue(self, "cc." + id + ".outcome", outcome)
	StorageUtil.SetFloatValue(self, "cc." + id + ".ended", now)
	StorageUtil.SetFloatValue(self, "cc.type." + TypeId(t) + ".ended", now)
	String line = "ended (" + outcome + ")"
	If text != ""
		line = line + ": " + text
	EndIf
	Record(id, t, line)
	If pendingId == id
		pendingId = ""
	EndIf
	UpdatePlayerStatus()
	Mirror(id, t)
	Log(id + " closed: " + outcome)
EndFunction

; One history entry: date, place, what happened, and the named people near the player who saw it (they will know this
; part; the participants know everything). SkyrimNet's event history gets the same fact.
Function Record(String id, Int t, String text)
	String hkey = "cc." + id + ".h"
	Int n = StorageUtil.StringListCount(self, hkey)
	String line = "[" + DateNow() + ", " + Clean(PlaceNow()) + "] " + Clean(text)
	String seen = ""
	If JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".presence", "together") == "together"
		Actor[] near = MiscUtil.ScanCellNPCs(PlayerRef, 2500.0, None, True)
		Int i = 0
		Int count = 0
		While i < near.Length && count < MaxWitnesses
			Actor w = near[i]
			If w && w != PlayerRef && w.GetDisplayName() != "" && !IsParticipant(id, t, w)
				; every witness learns this entry; the text names each name once ("Bandit" x3 -> Bandit)
				StorageUtil.FormListAdd(self, hkey + "w" + n, w, False)
				Know(w, id)
				String wn = w.GetDisplayName()
				If seen == ""
					seen = wn
				ElseIf StringUtil.Find(", " + seen + ",", ", " + wn + ",", 0) < 0
					seen = seen + ", " + wn
				EndIf
				count += 1
			EndIf
			i += 1
		EndWhile
	EndIf
	If seen != ""
		line = line + " Seen by: " + Clean(seen) + "."
	EndIf
	StorageUtil.StringListAdd(self, hkey, line, True)
	Actor owner = RoleActor(t, id, OwnerRole(t))
	SkyrimNetApi.RegisterPersistentEvent(Clean(JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".title", "") + ": " + text), owner, PlayerRef)
EndFunction

Function AddNote(String id, Actor who, String note)
	String name = "someone"
	If who
		name = who.GetDisplayName()
	EndIf
	StorageUtil.StringListAdd(self, "cc." + id + ".notes", "[" + DateNow() + "] " + Clean(name) + ": " + Clean(note), True)
	Mirror(id, TypeOf(id))
	Log(id + ": note from " + name)
EndFunction

; ------------------------------------------------------------------ live truth

; The chain's current value, read from the game: a quest stage, a global, a faction rank or a StorageUtil int.
; NotRunning = its quest is not running; Missing = a form it needs is not there.
Int Function Live(Int t, String id)
	String p = TP(t) + ".progress."
	String kind = JsonUtil.GetPathStringValue(Catalogue, p + "kind", "")
	If kind == "quest"
		Quest q = Game.GetFormFromFile(JsonUtil.GetPathIntValue(Catalogue, p + "id", 0), JsonUtil.GetPathStringValue(Catalogue, p + "plugin", "")) as Quest
		If !q
			Return Missing
		EndIf
		If !q.IsRunning()
			Return NotRunning
		EndIf
		Return q.GetStage()
	ElseIf kind == "global"
		GlobalVariable g = Game.GetFormFromFile(JsonUtil.GetPathIntValue(Catalogue, p + "id", 0), JsonUtil.GetPathStringValue(Catalogue, p + "plugin", "")) as GlobalVariable
		If !g
			Return Missing
		EndIf
		Return g.GetValueInt()
	ElseIf kind == "faction"
		Faction f = Game.GetFormFromFile(JsonUtil.GetPathIntValue(Catalogue, p + "id", 0), JsonUtil.GetPathStringValue(Catalogue, p + "plugin", "")) as Faction
		Actor a = RoleActor(t, id, JsonUtil.GetPathStringValue(Catalogue, p + "of", ""))
		If !f || !a
			Return Missing
		EndIf
		Return a.GetFactionRank(f)
	ElseIf kind == "storage"
		String holderRole = JsonUtil.GetPathStringValue(Catalogue, p + "of", "")
		Form holder = None
		If holderRole != ""
			holder = RoleActor(t, id, holderRole)
			If !holder
				Return Missing
			EndIf
		EndIf
		Return StorageUtil.GetIntValue(holder, JsonUtil.GetPathStringValue(Catalogue, p + "key", ""), 0)
	EndIf
	Return Missing
EndFunction

Bool Function StartMet(Int t, Int v)
	String sp = TP(t) + ".start."
	String op = JsonUtil.GetPathStringValue(Catalogue, sp + "op", "")
	If op == "" || v == Missing || v == NotRunning || EndOutcome(t, v) != ""
		Return False
	EndIf
	Int x = JsonUtil.GetPathIntValue(Catalogue, sp + "value", 0)
	If op == "running"
		Return True
	ElseIf op == "eq"
		Return v == x
	ElseIf op == "ne"
		Return v != x
	ElseIf op == "ge"
		Return v >= x
	ElseIf op == "gt"
		Return v > x
	ElseIf op == "le"
		Return v <= x
	ElseIf op == "lt"
		Return v < x
	EndIf
	Return False
EndFunction

Bool Function CanOpen(Int t)
	String type = TypeId(t)
	String mode = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".repeat.mode", "sequence")
	Int openNow = OpenCount(type)
	If mode == "once"
		Return StorageUtil.GetIntValue(self, "cc.type." + type + ".n", 0) == 0
	ElseIf mode == "parallel"
		Return openNow < JsonUtil.GetPathIntValue(Catalogue, TP(t) + ".repeat.max", 1)
	EndIf
	If openNow > 0
		Return False
	EndIf
	Float last = StorageUtil.GetFloatValue(self, "cc.type." + type + ".ended", -1000.0)
	Return Utility.GetCurrentGameTime() - last >= JsonUtil.GetPathFloatValue(Catalogue, TP(t) + ".repeat.cooldown_days", 0.0)
EndFunction

; ------------------------------------------------------------------ the nudge: the deciding character's AI picks the next step

Function Due(String id, Int t, Int v)
	If pendingId != ""
		Return
	EndIf
	Int nd = JsonUtil.PathCount(Catalogue, TP(t) + ".due")
	Float hours = (Utility.GetCurrentGameTime() - StorageUtil.GetFloatValue(self, "cc." + id + ".since", 0.0)) * 24.0
	Int d = 0
	While d < nd
		String dp = TP(t) + ".due[" + d + "]"
		If JsonUtil.GetPathIntValue(Catalogue, dp + ".stage", -5000) == v && hours >= JsonUtil.GetPathFloatValue(Catalogue, dp + ".hours", 1.0)
			If StorageUtil.GetStringValue(self, "cc." + id + ".asked", "") != JsonUtil.GetPathStringValue(Catalogue, dp + ".id", "")
				Ask(id, t, d)
				Return
			EndIf
		EndIf
		d += 1
	EndWhile
EndFunction

Function Ask(String id, Int t, Int d)
	String dp = TP(t) + ".due[" + d + "]"
	StorageUtil.SetStringValue(self, "cc." + id + ".asked", JsonUtil.GetPathStringValue(Catalogue, dp + ".id", ""))
	Actor owner = RoleActor(t, id, OwnerRole(t))
	If !owner
		Log(id + ": nobody to ask (the deciding role is empty)")
		Return
	EndIf
	pendingId = id
	pendingDue = d
	pendingAt = Utility.GetCurrentGameTime()
	pendingContext = "{\"instance\":\"" + Clean(InstanceText(id, t, None, False)) + "\",\"owner\":\"" + Clean(owner.GetDisplayName()) + "\",\"player\":\"" + Clean(PlayerRef.GetDisplayName()) + "\",\"options\":\"" + Clean(Fill(OptionList(t, d), owner.GetDisplayName())) + "\"}"
	Int rc = SkyrimNetApi.SendCustomDecisionToLLM(JsonUtil.GetPathStringValue(Catalogue, dp + ".template", ""), pendingContext, self, "CC_Chronicle", "OnNudgeDecision")
	Log(id + ": asked " + owner.GetDisplayName() + " (" + JsonUtil.GetPathStringValue(Catalogue, dp + ".id", "") + ") -> " + rc)
	If rc != 1
		AskText()
	EndIf
EndFunction

Function OnNudgeDecision(String answer, String resultJson, Int success)
	If pendingId == ""
		Return
	EndIf
	If success == 1
		Decide(answer)
	ElseIf SkyrimNetApi.GetJsonString(resultJson, "error", "") == "no_decisions_route"
		AskText()
	Else
		Log(pendingId + ": the decision failed (" + resultJson + ")")
		pendingId = ""
	EndIf
EndFunction

; No decision model set up: ask the chat model instead and take the first option key in its answer.
Function AskText()
	Int rc = SkyrimNetApi.SendCustomPromptToLLM("concord/chronicle_nudge", "", pendingContext, self, "CC_Chronicle", "OnNudgeText")
	If rc != 1
		Log(pendingId + ": the chat model could not be asked (" + rc + ")")
		pendingId = ""
	EndIf
EndFunction

Function OnNudgeText(String response, Int success)
	If pendingId == ""
		Return
	EndIf
	If success != 1
		Log(pendingId + ": the chat model failed (" + response + ")")
		pendingId = ""
		Return
	EndIf
	Int t = TypeOf(pendingId)
	String dp = TP(t) + ".due[" + pendingDue + "]"
	Int no = JsonUtil.PathCount(Catalogue, dp + ".options")
	String best = ""
	Int bestAt = 100000
	Int o = 0
	While o < no
		String k = JsonUtil.GetPathStringValue(Catalogue, dp + ".options[" + o + "].key", "")
		Int at = StringUtil.Find(response, k, 0)
		If at >= 0 && at < bestAt
			best = k
			bestAt = at
		EndIf
		o += 1
	EndWhile
	If best == ""
		Log(pendingId + ": no option key in the answer: " + response)
		pendingId = ""
		Return
	EndIf
	Decide(best)
EndFunction

Function Decide(String optionKey)
	String id = pendingId
	Int d = pendingDue
	pendingId = ""
	Int t = TypeOf(id)
	If t < 0
		Return
	EndIf
	String dp = TP(t) + ".due[" + d + "]"
	Int no = JsonUtil.PathCount(Catalogue, dp + ".options")
	Int o = 0
	While o < no
		String op = dp + ".options[" + o + "]"
		If JsonUtil.GetPathStringValue(Catalogue, op + ".key", "") == optionKey
			Actor owner = RoleActor(t, id, OwnerRole(t))
			String ownerName = "someone"
			If owner
				ownerName = owner.GetDisplayName()
			EndIf
			Record(id, t, ownerName + " decided: " + Fill(JsonUtil.GetPathStringValue(Catalogue, op + ".text", optionKey), ownerName))
			String actionName = JsonUtil.GetPathStringValue(Catalogue, op + ".action", "")
			If actionName != "" && owner
				Int rc = SkyrimNetApi.ExecuteAction(actionName, owner, JsonUtil.GetPathStringValue(Catalogue, op + ".args", "{}"))
				Log(id + ": " + ownerName + " -> " + actionName + " (" + rc + ")")
			EndIf
			Mirror(id, t)
			Return
		EndIf
		o += 1
	EndWhile
	Log(id + ": the answer '" + optionKey + "' is not an option")
EndFunction

; ------------------------------------------------------------------ SkyrimNet action and mod event

; Action Concord_ChronicleNote: a character writes a promise, rule, deal or debt into the chronicle they share with the player.
Function Note_Execute(Actor akSpeaker, String note)
	If !akSpeaker || note == ""
		Return
	EndIf
	String id = OpenWith(akSpeaker)
	If id == ""
		Log("note from " + akSpeaker.GetDisplayName() + " ignored: no open chronicle with them")
		Return
	EndIf
	AddNote(id, akSpeaker, note)
EndFunction

; Second-hand knowledge (action Concord_ChronicleTell): the speaker tells someone near them about a chronicle they know -
; the newest whose title holds `about` (any, when about is empty). The listener learns what the speaker knows of it now.
Function Tell_Execute(Actor akSpeaker, String listenerName, String about)
	If !akSpeaker || listenerName == ""
		Return
	EndIf
	Actor listener = NearbyNamed(akSpeaker, listenerName)
	If !listener || listener == PlayerRef || listener == akSpeaker
		Log(akSpeaker.GetDisplayName() + " told no one: nobody named '" + listenerName + "' is near (or it is the player, who knows)")
		Return
	EndIf
	String id = KnownAbout(akSpeaker, about)
	If id == ""
		Log(akSpeaker.GetDisplayName() + " knows no chronicle about '" + about + "'")
		Return
	EndIf
	Log(id + ": " + akSpeaker.GetDisplayName() + " told " + listener.GetDisplayName() + " - " + Tell(id, akSpeaker, listener) + " new entries")
EndFunction

Actor Function NearbyNamed(Actor near, String name)
	Actor[] found = MiscUtil.ScanCellNPCs(near, 2500.0, None, True)
	Int i = 0
	While i < found.Length
		If found[i] && found[i].GetDisplayName() == name
			Return found[i]
		EndIf
		i += 1
	EndWhile
	Return None
EndFunction

; The newest chronicle the actor knows (takes part in, saw or heard of) whose title holds `about`.
String Function KnownAbout(Actor a, String about)
	Int i = StorageUtil.StringListCount(a, "cc.ids") - 1
	While i >= 0
		String id = StorageUtil.StringListGet(a, "cc.ids", i)
		Int t = TypeOf(id)
		If t >= 0 && (about == "" || StringUtil.Find(JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".title", ""), about, 0) >= 0)
			Return id
		EndIf
		i -= 1
	EndWhile
	Return ""
EndFunction

; The listener learns, as hearsay from the teller, every entry the teller knows now: all of it when the teller takes part,
; else what they saw or heard themselves. Entries recorded later stay unknown to the listener. Returns the new entries.
Int Function Tell(String id, Actor teller, Actor listener)
	Int t = TypeOf(id)
	If t < 0 || !listener || IsParticipant(id, t, listener)
		Return 0
	EndIf
	Bool full = IsParticipant(id, t, teller)
	String hkey = "cc." + id + ".h"
	Int n = StorageUtil.StringListCount(self, hkey)
	Int learned = 0
	Int i = 0
	While i < n
		If full || StorageUtil.FormListFind(self, hkey + "w" + i, teller) >= 0 || StorageUtil.FormListFind(self, hkey + "r" + i, teller) >= 0
			If StorageUtil.FormListFind(self, hkey + "w" + i, listener) < 0 && StorageUtil.FormListFind(self, hkey + "r" + i, listener) < 0
				StorageUtil.FormListAdd(self, hkey + "r" + i, listener, False)
				learned += 1
			EndIf
		EndIf
		i += 1
	EndWhile
	If learned > 0
		Know(listener, id)
		StorageUtil.SetStringValue(listener, "cc." + id + ".from", Clean(teller.GetDisplayName()) + ", " + DateNow())
		Mirror(id, t)
	EndIf
	Return learned
EndFunction

; Did the viewer see (not only hear of) any entry?
Bool Function SawAny(String hkey, Actor viewer)
	Int n = StorageUtil.StringListCount(self, hkey)
	Int i = 0
	While i < n
		If StorageUtil.FormListFind(self, hkey + "w" + i, viewer) >= 0
			Return True
		EndIf
		i += 1
	EndWhile
	Return False
EndFunction

; Who knows an entry, as text: the form ids of its witnesses and of those who heard of it ("w:1A2B,3C4D;r:"). Entries
; with the same key may be compacted into one without changing what anyone knows.
String Function KnownKey(String hkey, Int i)
	String s = "w:"
	Int n = StorageUtil.FormListCount(self, hkey + "w" + i)
	Int k = 0
	While k < n
		Form f = StorageUtil.FormListGet(self, hkey + "w" + i, k)
		If f
			s = s + f.GetFormID() + ","
		EndIf
		k += 1
	EndWhile
	s = s + ";r:"
	n = StorageUtil.FormListCount(self, hkey + "r" + i)
	k = 0
	While k < n
		Form f = StorageUtil.FormListGet(self, hkey + "r" + i, k)
		If f
			s = s + f.GetFormID() + ","
		EndIf
		k += 1
	EndWhile
	Return s
EndFunction

; ------------------------------------------------------------------ compaction (prepared by 'concord chronicle compact')

; SKSE\Plugins\Concord\Chronicle\compact-<save>.json: per compaction an instance id, the first entry, the original entries
; and the one entry that replaces them. Applied once per save (the ids go to StorageUtil "cc.compacted") and only where
; the stored entries are still exactly the originals and all share one who-knows key; the originals go to
; archive-<save>.json first. Witness and hearsay lists of later entries move up with them.
Function ApplyCompactions()
	String save = SkyrimNetApi.GetSaveUniqueID()
	String f = "../Concord/Chronicle/compact-" + save
	If save == "" || !JsonUtil.JsonExists(f)
		Return
	EndIf
	Int nc = JsonUtil.PathCount(f, ".compactions")
	Int c = 0
	While c < nc
		String cp = ".compactions[" + c + "]."
		String ckey = JsonUtil.GetPathStringValue(f, cp + "key", "")
		If ckey != "" && StorageUtil.StringListFind(self, "cc.compacted", ckey) < 0
			String why = Compact(f, cp, save)
			If why == ""
				StorageUtil.StringListAdd(self, "cc.compacted", ckey, False)
				Log("compacted " + ckey)
			Else
				Log("compaction " + ckey + " not applied: " + why)
			EndIf
		EndIf
		c += 1
	EndWhile
EndFunction

String Function Compact(String f, String cp, String save)
	String id = JsonUtil.GetPathStringValue(f, cp + "id", "")
	Int start = JsonUtil.GetPathIntValue(f, cp + "start", -1)
	Int count = JsonUtil.PathCount(f, cp + "original")
	String summary = Clean(JsonUtil.GetPathStringValue(f, cp + "summary", ""))
	Int t = TypeOf(id)
	If t < 0 || start < 0 || count < 2 || summary == ""
		Return "incomplete"
	EndIf
	String hkey = "cc." + id + ".h"
	Int n = StorageUtil.StringListCount(self, hkey)
	If start + count > n
		Return "the instance has fewer entries"
	EndIf
	String known = KnownKey(hkey, start)
	Int k = 0
	While k < count
		If StorageUtil.StringListGet(self, hkey, start + k) != JsonUtil.GetPathStringValue(f, cp + "original[" + k + "]", "")
			Return "entry " + (start + k) + " is not the original"
		EndIf
		If KnownKey(hkey, start + k) != known
			Return "entry " + (start + k) + " is known by other people"
		EndIf
		k += 1
	EndWhile
	String archive = "../Concord/Chronicle/archive-" + save
	k = 0
	While k < count
		JsonUtil.StringListAdd(archive, id, StorageUtil.StringListGet(self, hkey, start + k), True)
		k += 1
	EndWhile
	JsonUtil.Save(archive, False)
	; the first entry becomes the summary (its who-knows lists stay); the rest go, later entries move up
	StorageUtil.StringListSet(self, hkey, start, summary)
	k = 1
	While k < count
		StorageUtil.StringListRemoveAt(self, hkey, start + 1)
		k += 1
	EndWhile
	Int from = start + count
	While from < n
		MoveList(hkey + "w" + from, hkey + "w" + (from - count + 1))
		MoveList(hkey + "r" + from, hkey + "r" + (from - count + 1))
		from += 1
	EndWhile
	Int gone = n - count + 1
	While gone < n
		StorageUtil.FormListClear(self, hkey + "w" + gone)
		StorageUtil.FormListClear(self, hkey + "r" + gone)
		gone += 1
	EndWhile
	Mirror(id, t)
	Return ""
EndFunction

Function MoveList(String src, String dest)
	StorageUtil.FormListClear(self, dest)
	Int n = StorageUtil.FormListCount(self, src)
	Int i = 0
	While i < n
		StorageUtil.FormListAdd(self, dest, StorageUtil.FormListGet(self, src, i), True)
		i += 1
	EndWhile
EndFunction

; Bridges (and any mod) talk to the Chronicle with SendModEvent("Concord_Chronicle", "<op>|<type>|<role>|<text>"), the
; sender being the actor in that role. op: open (start an instance, if the type's repeat rule allows) | note.
Event OnChronicleEvent(String eventName, String strArg, Float numArg, Form sender)
	Actor who = sender as Actor
	String[] p = StringUtil.Split(strArg, "|")
	If p.Length < 3
		Log("bad Concord_Chronicle event: " + strArg)
		Return
	EndIf
	String text = ""
	Int i = 3
	While i < p.Length
		If text == ""
			text = p[i]
		Else
			text = text + "|" + p[i]
		EndIf
		i += 1
	EndWhile
	Int t = StorageUtil.StringListFind(self, "cc.types", p[1])
	If t < 0
		Log("Concord_Chronicle event for an unknown type: " + p[1])
		Return
	EndIf
	If p[0] == "open"
		If CanOpen(t)
			StorageUtil.SetIntValue(self, "cc.type." + p[1] + ".armed", 0)
			Open(t, who, p[2], text)
			Return
		EndIf
		Log(p[1] + ": not opened (its repeat rule allows no other instance now)")
	EndIf
	If text != ""
		String id = OpenOfTypeWith(p[1], who)
		If id != ""
			AddNote(id, who, text)
		EndIf
	EndIf
EndEvent

; ------------------------------------------------------------------ what each character knows (decorators)

; Every chronicle the actor takes part in (all of it), saw part of (the entries they witnessed) or heard of (the entries
; someone told them, marked as hearsay). Reads only the
; actor's own index (StorageUtil "cc.ids" on the actor), so a long history does not slow every NPC's prompt.
String Function TextFor(Actor viewer)
	String s = ""
	If !viewer
		Return s
	EndIf
	Int n = StorageUtil.StringListCount(viewer, "cc.ids")
	Int i = 0
	While i < n
		String id = StorageUtil.StringListGet(viewer, "cc.ids", i)
		Int t = TypeOf(id)
		If t >= 0
			String part = InstanceText(id, t, viewer, True)
			If part != ""
				If s == ""
					s = part
				Else
					s = s + "\n\n" + part
				EndIf
			EndIf
		EndIf
		i += 1
	EndWhile
	Return s
EndFunction

; The instance as text. viewer None = the whole record (for the clock and the mirror). One line (" | ") for JSON.
String Function InstanceText(String id, Int t, Actor viewer, Bool multiline)
	String nl = " | "
	If multiline
		nl = "\n"
	EndIf
	Bool full = !viewer || IsParticipant(id, t, viewer)
	String outcome = StorageUtil.GetStringValue(self, "cc." + id + ".outcome", "")
	String title = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".title", "")
	String hkey = "cc." + id + ".h"
	String s = ""
	If !full
		s = title + " (you saw part of it)"
		If viewer && !SawAny(hkey, viewer)
			s = title + " (you heard of it from " + StorageUtil.GetStringValue(viewer, "cc." + id + ".from", "someone") + ")"
		EndIf
	ElseIf outcome == ""
		Int v = Live(t, id)
		String now = StageText(t, v)
		If StorageUtil.GetIntValue(self, "cc." + id + ".changed", 1) == 0 && (EndOutcome(t, v) != "" || v == NotRunning)
			now = "not under way yet"
		EndIf
		s = title + " (" + id + ", ongoing; now: " + now + ")"
	Else
		s = title + " (" + id + ", " + outcome + ")"
	EndIf
	If full
		s = s + nl + "People: " + PeopleText(id, t)
		String about = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".about", "")
		If about != ""
			s = s + nl + "What it is: " + about
		EndIf
	EndIf
	Int n = StorageUtil.StringListCount(self, hkey)
	Int shown = 0
	Int i = 0
	While i < n
		If full || StorageUtil.FormListFind(self, hkey + "w" + i, viewer) >= 0
			s = s + nl + "- " + StorageUtil.StringListGet(self, hkey, i)
			shown += 1
		ElseIf StorageUtil.FormListFind(self, hkey + "r" + i, viewer) >= 0
			s = s + nl + "- (hearsay) " + StorageUtil.StringListGet(self, hkey, i)
			shown += 1
		EndIf
		i += 1
	EndWhile
	If !full
		If shown == 0
			Return ""
		EndIf
		Return s
	EndIf
	Int nn = StorageUtil.StringListCount(self, "cc." + id + ".notes")
	If nn > 0
		s = s + nl + "Promises, rules and notes:"
		Int k = 0
		While k < nn
			s = s + nl + "- " + StorageUtil.StringListGet(self, "cc." + id + ".notes", k)
			k += 1
		EndWhile
	EndIf
	Return s
EndFunction

; The newest open instance the actor takes part in (from the actor's own index: this runs in eligibility checks).
String Function OpenWith(Actor a)
	If !a
		Return ""
	EndIf
	Int i = StorageUtil.StringListCount(a, "cc.ids") - 1
	While i >= 0
		String id = StorageUtil.StringListGet(a, "cc.ids", i)
		If StorageUtil.StringListFind(self, "cc.open", id) >= 0
			Int t = TypeOf(id)
			If t >= 0 && IsParticipant(id, t, a)
				Return id
			EndIf
		EndIf
		i -= 1
	EndWhile
	Return ""
EndFunction

; The actor's own index of the chronicles they know (participant or witness).
Function Know(Actor a, String id)
	If a
		StorageUtil.StringListAdd(a, "cc.ids", id, False)
	EndIf
EndFunction

String Function OpenOfTypeWith(String type, Actor a)
	Int i = StorageUtil.StringListCount(self, "cc.open") - 1
	While i >= 0
		String id = StorageUtil.StringListGet(self, "cc.open", i)
		If StorageUtil.GetStringValue(self, "cc." + id + ".type", "") == type && (!a || IsParticipant(id, TypeOf(id), a))
			Return id
		EndIf
		i -= 1
	EndWhile
	Return ""
EndFunction

; The player-status record: the status of the newest open chain that sets one (one owner at a time), else "free".
; Kept in StorageUtil (global) so bridges and other mods can read it without depending on this script.
Function UpdatePlayerStatus()
	String status = "free"
	Form owner = None
	Int n = StorageUtil.StringListCount(self, "cc.open")
	Int i = 0
	While i < n
		String id = StorageUtil.StringListGet(self, "cc.open", i)
		Int t = TypeOf(id)
		If t >= 0
			String st = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".status", "")
			If st != ""
				status = st
				owner = RoleActor(t, id, OwnerRole(t))
			EndIf
		EndIf
		i += 1
	EndWhile
	StorageUtil.SetStringValue(None, "concord.player_status", status)
	StorageUtil.SetFormValue(None, "concord.player_owner", owner)
EndFunction

; The readable mirror, one JSON file per save: every line of the instance as stored.
Function Mirror(String id, Int t)
	If t < 0
		Return
	EndIf
	String f = "../Concord/Chronicle/" + SkyrimNetApi.GetSaveUniqueID()
	JsonUtil.StringListClear(f, id)
	JsonUtil.StringListAdd(f, id, InstanceText(id, t, None, False), True)
	; each entry as stored, with who knows it ('concord chronicle compact' reads these)
	JsonUtil.StringListClear(f, id + ".entries")
	JsonUtil.StringListClear(f, id + ".known")
	String hkey = "cc." + id + ".h"
	Int n = StorageUtil.StringListCount(self, hkey)
	Int i = 0
	While i < n
		JsonUtil.StringListAdd(f, id + ".entries", StorageUtil.StringListGet(self, hkey, i), True)
		JsonUtil.StringListAdd(f, id + ".known", KnownKey(hkey, i), True)
		i += 1
	EndWhile
	JsonUtil.SetStringValue(f, "player_status", StorageUtil.GetStringValue(None, "concord.player_status", "free"))
	JsonUtil.Save(f, False)
EndFunction

; ------------------------------------------------------------------ helpers

String Function TP(Int t)
	Return ".types[" + t + "]"
EndFunction

String Function TypeId(Int t)
	Return StorageUtil.StringListGet(self, "cc.types", t)
EndFunction

Int Function TypeOf(String id)
	Return StorageUtil.StringListFind(self, "cc.types", StorageUtil.GetStringValue(self, "cc." + id + ".type", ""))
EndFunction

String Function OwnerRole(Int t)
	Return JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".owner", "")
EndFunction

Int Function OpenCount(String type)
	Int c = 0
	Int n = StorageUtil.StringListCount(self, "cc.open")
	Int i = 0
	While i < n
		If StorageUtil.GetStringValue(self, "cc." + StorageUtil.StringListGet(self, "cc.open", i) + ".type", "") == type
			c += 1
		EndIf
		i += 1
	EndWhile
	Return c
EndFunction

; Who plays a role: the instance's own record first, else the role's source (the player, or a quest alias).
Actor Function RoleActor(Int t, String id, String role)
	If role == ""
		Return None
	EndIf
	If id != ""
		Form f = StorageUtil.GetFormValue(self, "cc." + id + ".role." + role, None)
		If f
			Return f as Actor
		EndIf
	EndIf
	Int nr = JsonUtil.PathCount(Catalogue, TP(t) + ".roles")
	Int r = 0
	While r < nr
		String rp = TP(t) + ".roles[" + r + "]."
		If JsonUtil.GetPathStringValue(Catalogue, rp + "name", "") == role
			String src = JsonUtil.GetPathStringValue(Catalogue, rp + "source", "")
			If src == "player"
				Return PlayerRef
			ElseIf src == "alias"
				Quest q = Game.GetFormFromFile(JsonUtil.GetPathIntValue(Catalogue, rp + "quest_id", 0), JsonUtil.GetPathStringValue(Catalogue, rp + "quest_plugin", "")) as Quest
				If q
					ReferenceAlias ra = q.GetAliasByName(JsonUtil.GetPathStringValue(Catalogue, rp + "alias", "")) as ReferenceAlias
					If ra
						Return ra.GetActorReference()
					EndIf
				EndIf
			EndIf
			Return None
		EndIf
		r += 1
	EndWhile
	Return None
EndFunction

Bool Function IsParticipant(String id, Int t, Actor a)
	If !a
		Return False
	EndIf
	Int nr = JsonUtil.PathCount(Catalogue, TP(t) + ".roles")
	Int r = 0
	While r < nr
		String role = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".roles[" + r + "].name", "")
		If StorageUtil.GetFormValue(self, "cc." + id + ".role." + role, None) == a
			Return True
		EndIf
		r += 1
	EndWhile
	Return False
EndFunction

String Function PeopleText(String id, Int t)
	String s = ""
	Int nr = JsonUtil.PathCount(Catalogue, TP(t) + ".roles")
	Int r = 0
	While r < nr
		String role = JsonUtil.GetPathStringValue(Catalogue, TP(t) + ".roles[" + r + "].name", "")
		Actor a = StorageUtil.GetFormValue(self, "cc." + id + ".role." + role, None) as Actor
		String name = "unknown"
		If a
			name = Clean(a.GetDisplayName())
		EndIf
		If s != ""
			s = s + "; "
		EndIf
		s = s + role + ": " + name
		r += 1
	EndWhile
	Return s
EndFunction

String Function StageText(Int t, Int v)
	Int ns = JsonUtil.PathCount(Catalogue, TP(t) + ".stages")
	Int s = 0
	While s < ns
		String sp = TP(t) + ".stages[" + s + "]."
		If JsonUtil.GetPathIntValue(Catalogue, sp + "value", -5000) == v
			Return JsonUtil.GetPathStringValue(Catalogue, sp + "meaning", "stage " + v)
		EndIf
		s += 1
	EndWhile
	Return "stage " + v
EndFunction

String Function EndOutcome(Int t, Int v)
	Int ns = JsonUtil.PathCount(Catalogue, TP(t) + ".stages")
	Int s = 0
	While s < ns
		String sp = TP(t) + ".stages[" + s + "]."
		If JsonUtil.GetPathIntValue(Catalogue, sp + "value", -5000) == v
			Return JsonUtil.GetPathStringValue(Catalogue, sp + "end", "")
		EndIf
		s += 1
	EndWhile
	Return ""
EndFunction

String Function OptionList(Int t, Int d)
	String s = ""
	String dp = TP(t) + ".due[" + d + "]"
	Int no = JsonUtil.PathCount(Catalogue, dp + ".options")
	Int o = 0
	While o < no
		String op = dp + ".options[" + o + "]."
		If s != ""
			s = s + "; "
		EndIf
		s = s + JsonUtil.GetPathStringValue(Catalogue, op + "key", "") + ": " + JsonUtil.GetPathStringValue(Catalogue, op + "text", "")
		o += 1
	EndWhile
	Return s
EndFunction

String Function Pad3(Int n)
	If n < 10
		Return "00" + n
	ElseIf n < 100
		Return "0" + n
	EndIf
	Return "" + n
EndFunction

; "17 Last Seed 4E 201, 09:00" from the game clock.
String Function DateNow()
	String s = Utility.GameTimeToString(Utility.GetCurrentGameTime())
	If StringUtil.GetLength(s) < 16
		Return s
	EndIf
	Int m = StringUtil.Substring(s, 0, 2) as Int
	Int d = StringUtil.Substring(s, 3, 2) as Int
	Int y = StringUtil.Substring(s, 6, 4) as Int
	Return "" + d + " " + MonthName(m) + " 4E " + y + ", " + StringUtil.Substring(s, 11, 5)
EndFunction

String Function MonthName(Int m)
	If m == 1
		Return "Morning Star"
	ElseIf m == 2
		Return "Sun's Dawn"
	ElseIf m == 3
		Return "First Seed"
	ElseIf m == 4
		Return "Rain's Hand"
	ElseIf m == 5
		Return "Second Seed"
	ElseIf m == 6
		Return "Midyear"
	ElseIf m == 7
		Return "Sun's Height"
	ElseIf m == 8
		Return "Last Seed"
	ElseIf m == 9
		Return "Hearthfire"
	ElseIf m == 10
		Return "Frostfall"
	ElseIf m == 11
		Return "Sun's Dusk"
	EndIf
	Return "Evening Star"
EndFunction

String Function PlaceNow()
	Location loc = PlayerRef.GetCurrentLocation()
	If loc && loc.GetName() != ""
		Return loc.GetName()
	EndIf
	Cell c = PlayerRef.GetParentCell()
	If c && c.GetName() != ""
		Return c.GetName()
	EndIf
	WorldSpace ws = PlayerRef.GetWorldSpace()
	If ws && ws.GetName() != ""
		Return ws.GetName()
	EndIf
	Return "somewhere"
EndFunction

; {owner} and {player} in catalogue texts become the names.
String Function Fill(String s, String ownerName)
	Return Replace(Replace(s, "{owner}", ownerName), "{player}", PlayerRef.GetDisplayName())
EndFunction

String Function Replace(String s, String what, String with)
	Int wl = StringUtil.GetLength(what)
	Int at = StringUtil.Find(s, what, 0)
	Int guard = 0
	While at >= 0 && guard < 20
		String before = ""
		If at > 0
			before = StringUtil.Substring(s, 0, at)
		EndIf
		String after = ""
		If at + wl < StringUtil.GetLength(s)
			after = StringUtil.Substring(s, at + wl, StringUtil.GetLength(s) - at - wl)
		EndIf
		s = before + with + after
		at = StringUtil.Find(s, what, at + StringUtil.GetLength(with))
		guard += 1
	EndWhile
	Return s
EndFunction

; Text that is safe inside JSON and the mirror: no double quotes, backslashes or line breaks.
String Function Clean(String s)
	If StringUtil.Find(s, "\"", 0) < 0 && StringUtil.Find(s, "\\", 0) < 0 && StringUtil.Find(s, "\n", 0) < 0 && StringUtil.Find(s, "\t", 0) < 0
		Return s
	EndIf
	String out = ""
	Int n = StringUtil.GetLength(s)
	Int i = 0
	While i < n
		String c = StringUtil.GetNthChar(s, i)
		If c == "\""
			out = out + "'"
		ElseIf c == "\\"
			out = out + "/"
		ElseIf c == "\n" || c == "\t"
			out = out + " "
		Else
			out = out + c
		EndIf
		i += 1
	EndWhile
	Return out
EndFunction

Function Log(String msg)
	Debug.Trace(Prefix + msg)
EndFunction
