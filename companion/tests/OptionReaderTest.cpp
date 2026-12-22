// Unit tests for MergeScriptPage (src/OptionReader.h): no game, no CommonLib. Build and run with
//   tests\run-option-reader-test.cmd
#include <cstdio>
#include <cstdlib>

#include "OptionReader.h"

using namespace Companion;

namespace
{
	int failures = 0;

	void Expect(bool a_ok, const char* a_what)
	{
		if (!a_ok) {
			std::printf("FAIL: %s\n", a_what);
			++failures;
		}
	}

	Control Make(std::int32_t a_index, std::uint32_t a_type)
	{
		Control c;
		c.index = a_index;
		c.type = a_type;
		return c;
	}

	// SkyUI's $General page as the 19 Dec dump had it: every label and state empty.
	Page General()
	{
		Page page;
		page.name = "$General";
		page.index = 0;
		page.current = true;
		page.controls = { Make(2, MCM_HOST_TEXT), Make(3, MCM_HOST_TOGGLE), Make(4, MCM_HOST_SLIDER), Make(6, MCM_HOST_MENU) };
		return page;
	}

	ScriptPage Script()
	{
		ScriptPage s;
		s.page = "$General";
		s.labels = { "$Item List", "", "$Font Size", "$Quantity Menu", "$Min. Quantity", "", "$Skin", "" };
		s.states = { "", "", "ITEMLIST_FONT_SIZE", "", "QUANTITY_MIN_COUNT", "", "SKIN", "" };
		return s;
	}
}

int main()
{
	{
		auto page = General();
		const auto filled = MergeScriptPage(page, Script());
		Expect(filled == 4, "four labels filled");
		Expect(page.controls[0].label == "$Font Size", "raw $KEY label by option index");
		Expect(page.controls[1].label == "$Quantity Menu", "toggle label");
		Expect(page.controls[2].state == "QUANTITY_MIN_COUNT", "state by option index");
		Expect(page.controls[1].state.empty(), "a non-state option keeps an empty state");
		Expect(page.controls[3].label == "$Skin" && page.controls[3].state == "SKIN", "menu label and state");
	}
	{
		auto page = General();
		page.controls[1].label = "$From Host";
		page.controls[1].state = "HOST_STATE";
		MergeScriptPage(page, Script());
		Expect(page.controls[1].label == "$From Host", "the host's label wins");
		Expect(page.controls[1].state == "HOST_STATE", "the host's state wins");
	}
	{
		auto page = General();
		auto script = Script();
		script.page = "$Controls";
		Expect(MergeScriptPage(page, script) == 0, "another page's buffers fill nothing");
		Expect(page.controls[0].label.empty(), "label stays empty on a page mismatch");
	}
	{
		auto page = General();
		page.current = false;
		Expect(MergeScriptPage(page, Script()) == 0, "a page that is not current fills nothing");
	}
	{
		auto page = General();
		auto script = Script();
		script.labels.resize(4);  // a closed menu leaves new string[1]; a short buffer must not read past its end
		script.states.resize(1);
		Expect(MergeScriptPage(page, script) == 2, "only options inside the buffer get labels");
		Expect(page.controls[2].label.empty() && page.controls[3].label.empty(), "options past the buffer stay empty");
		Expect(page.controls[0].state.empty(), "short state buffer leaves state empty");
	}
	{
		Page page;
		page.name = "";
		page.index = -1;
		page.current = true;
		page.controls = { Make(0, MCM_HOST_TOGGLE), Make(-1, MCM_HOST_TOGGLE) };
		ScriptPage script;
		script.page = "";
		script.labels = { "$Enabled" };
		Expect(MergeScriptPage(page, script) == 1, "the no-name start page matches the script's empty page");
		Expect(page.controls[1].label.empty(), "a negative index is skipped");
	}
	{
		// The page records the script read, so a dump says why its labels are empty.
		auto       page = General();
		const auto script = Script();
		ReadScriptInto(page, &script);
		Expect(page.labelRead == "ok" && page.labelsFilled == 4 && page.labelDetail.empty(), "read ok: four filled");
		Expect(page.controls[1].label == "$Quantity Menu", "ReadScriptInto fills like MergeScriptPage");
	}
	{
		auto page = General();
		ReadScriptInto(page, nullptr);
		Expect(page.labelRead == "no_script" && !page.labelDetail.empty(), "no script buffers: said, with a detail");
		Expect(page.labelsFilled == 0 && page.controls[0].label.empty(), "no script buffers: nothing filled");
	}
	{
		auto page = General();
		auto script = Script();
		script.page = "$Controls";
		ReadScriptInto(page, &script);
		Expect(page.labelRead == "other_page", "another script page: said");
		Expect(page.labelDetail.find("$Controls") != std::string::npos && page.labelDetail.find("$General") != std::string::npos,
			"the detail names both pages");
		Expect(page.labelsFilled == 0 && page.controls[1].label.empty(), "another script page: nothing filled");
		script.page = "$General";
		ReadScriptInto(page, &script);  // a later good read of the page clears the old reason
		Expect(page.labelRead == "ok" && page.labelDetail.empty() && page.labelsFilled == 4, "a later good read replaces it");
		Expect(page.labelsEmpty == 0, "a full fill leaves no control without a label");
	}
	{
		// A partial fill: the page matches, but the buffer is short and has an empty slot.
		auto page = General();
		ScriptPage script;
		script.page = "$General";
		script.labels = { "", "", "$Font Size", "", "$Min. Quantity" };
		ReadScriptInto(page, &script);
		Expect(page.labelRead == "ok" && page.labelsFilled == 2, "partial fill: ok, two filled");
		Expect(page.labelsEmpty == 2, "partial fill: two controls still without a label");
		ReadScriptInto(page, nullptr);
		Expect(page.labelsEmpty == 2, "labelsEmpty counts on a failed read too (labels kept from before)");
		auto fresh = General();
		ReadScriptInto(fresh, nullptr);
		Expect(fresh.labelsEmpty == 4, "no script: every control without a label");
		fresh.controls[0].label = "$Host Label";
		ReadScriptInto(fresh, nullptr);
		Expect(fresh.labelsEmpty == 3, "a host-given label is not counted");
	}
	{
		// Empty slots and headers (host type 0) have no label by design: a full fill of the real options reports 0.
		auto page = General();
		page.controls.insert(page.controls.begin(), { Make(0, 0), Make(1, 0) });
		page.controls.push_back(Make(5, 0));
		const auto script = Script();
		ReadScriptInto(page, &script);
		Expect(page.labelRead == "ok" && page.labelsFilled == 5, "type-0 slots: the real options and slot 0 filled");
		Expect(page.controls[1].label.empty() && page.controls[6].label.empty(), "type-0 slots with an empty buffer slot");
		Expect(page.labelsEmpty == 0, "type-0 slots are not counted as without a label");
		auto fresh = General();
		fresh.controls.push_back(Make(5, 0));
		ReadScriptInto(fresh, nullptr);
		Expect(fresh.labelsEmpty == 4, "no script: only the four real options counted, not the empty slot");
	}
	{
		// The change's page against the host's current page (ApplyOne refuses on a mismatch).
		Page current = General();
		Expect(WrongPage(current, "$General").empty(), "same page: no refusal");
		const auto wrong = WrongPage(current, "$Controls");
		Expect(wrong.find("$General") != std::string::npos && wrong.find("$Controls") != std::string::npos,
			"another page: refused, both named");
		Expect(!WrongPage(current, "$general").empty(), "names compared exactly");
		Page title;
		title.name = "";
		title.index = -1;
		title.current = true;
		Expect(WrongPage(title, "").empty(), "the title page \"\" (index -1) matches \"\"");
		Expect(!WrongPage(title, "$General").empty(), "the title page is not a named page");
		title.index = 0;
		Expect(!WrongPage(title, "").empty(), "a \"\" page with index 0 is not the title page");
		Expect(!WrongPage(current, "").empty(), "a named page is not the title page");
	}
	{
		// A menu the host gives no value for (SkyUI's $Category Icon Theme, 20 Dec): the script's _strValueBuf fills
		// the shown text; a host value wins, and other types are left alone.
		auto page = General();
		page.controls[2].valueType = MCM_HOST_FLOAT;  // the slider: the host gave a number
		auto script = Script();
		script.values = { "", "", "", "", "slider text", "", "Celtic", "" };
		MergeScriptPage(page, script);
		Expect(page.controls[3].valueType == MCM_HOST_STRING && page.controls[3].text == "Celtic", "menu shown text from the script");
		Expect(page.controls[2].valueType == MCM_HOST_FLOAT && page.controls[2].text.empty(), "a slider keeps the host's number");
		auto host = General();
		host.controls[3].valueType = MCM_HOST_STRING;
		host.controls[3].text = "From Host";
		MergeScriptPage(host, script);
		Expect(host.controls[3].text == "From Host", "the host's menu text wins");
		auto shortBuffer = General();
		script.values.resize(3);
		MergeScriptPage(shortBuffer, script);
		Expect(shortBuffer.controls[3].valueType == 0, "a short value buffer fills nothing past its end");
	}
	{
		// A menu's value: the index only from its dialog, with the item's text; the shown text apart.
		auto menu = Make(6, MCM_HOST_MENU);
		menu.valueType = MCM_HOST_STRING;
		menu.text = "Celtic";
		auto v = MenuValueOf(menu);
		Expect(v.index == -1 && v.item.empty() && v.shown == "Celtic", "no dialog: no index, only the shown text");
		menu.dialogReady = true;
		menu.menuIndex = 1;
		menu.menuItems = { "Straight", "Celtic (by GreatClone)", "Curved" };
		v = MenuValueOf(menu);
		Expect(v.index == 1 && v.item == "Celtic (by GreatClone)" && v.shown == "Celtic", "dialog: index and its item");
		menu.menuIndex = 7;
		v = MenuValueOf(menu);
		Expect(v.index == 7 && v.item.empty(), "an index past the items keeps the index, names no item");
		menu.menuIndex = -1;
		Expect(MenuValueOf(menu).index == -1, "a dialog without a start index: not known");
	}
	{
		// The read-back after SetMenuIndex: the dialog's index decides; the shown text only when it is the item.
		auto dialog = Make(6, MCM_HOST_MENU);
		dialog.dialogReady = true;
		dialog.menuIndex = 1;
		auto shown = Make(6, MCM_HOST_MENU);
		shown.valueType = MCM_HOST_STRING;
		shown.text = "Celtic";
		const std::string item = "Celtic (by GreatClone)";
		Expect(std::string(MenuReadBack(&dialog, &shown, 1, item)) == "set", "dialog index = target: set, though the text differs");
		Expect(std::string(MenuReadBack(&dialog, &shown, 2, item)) == "differs", "dialog index is another: differs");
		Expect(std::string(MenuReadBack(nullptr, &shown, 1, item)) == "unknown", "no dialog, shown text is no item: unknown");
		shown.text = item;
		Expect(std::string(MenuReadBack(nullptr, &shown, 1, item)) == "set", "no dialog, shown text is the item: set");
		Expect(std::string(MenuReadBack(nullptr, &shown, 1, "")) == "unknown", "no item text to compare: unknown");
		Expect(std::string(MenuReadBack(nullptr, nullptr, 1, item)) == "unknown", "nothing read: unknown");
		dialog.menuIndex = -1;
		shown.text = "Celtic";
		Expect(std::string(MenuReadBack(&dialog, &shown, 1, item)) == "unknown", "a dialog without an index proves nothing");
	}
	{
		// C19: an option id that matches no single control falls back to label + position, and says so.
		auto page = General();
		page.controls[1].label = "$Enable";
		page.controls[1].state = "enable_state";
		page.controls[2].label = "$Speed";
		page.controls[2].settingID = "fSpeed:General";
		std::string how;
		std::string fallback;
		OptionRef byState;
		byState.state = "enable_state";
		byState.label = "$Enable";
		Expect(FindControl(page, byState, how, fallback) == &page.controls[1] && how == "state" && fallback.empty(),
			"a state that matches one control: no fallback");
		OptionRef byID;
		byID.settingID = "fSpeed:General";
		Expect(FindControl(page, byID, how, fallback) == &page.controls[2] && how == "setting_id" && fallback.empty(),
			"a setting id that matches one control: no fallback");
		OptionRef moved;
		moved.state = "old_state";
		moved.label = "$Enable";
		const auto* found = FindControl(page, moved, how, fallback);
		Expect(found == &page.controls[1] && how == "label", "a missed state still finds the label");
		Expect(fallback.find("old_state") != std::string::npos && fallback.find("label") != std::string::npos,
			"and says it fell back, naming the state and the match");
		OptionRef movedID;
		movedID.settingID = "fGone:General";
		movedID.label = "$Speed";
		FindControl(page, movedID, how, fallback);
		Expect(fallback.find("setting_id \"fGone:General\"") != std::string::npos, "a missed setting id is named");
		OptionRef labelOnly;
		labelOnly.label = "$Enable";
		Expect(FindControl(page, labelOnly, how, fallback) == &page.controls[1] && fallback.empty(),
			"a change that names only a label is no fallback (delivery's plans)");
		page.controls[3].state = "enable_state";  // two toggles with the same state: no single match
		page.controls[3].type = MCM_HOST_TOGGLE;
		OptionRef twice;
		twice.state = "enable_state";
		twice.label = "$Enable";
		FindControl(page, twice, how, fallback);
		Expect(!fallback.empty(), "a state on two controls is no single match: fallback");
		OptionRef none;
		none.state = "old_state";
		none.label = "$Missing";
		Expect(FindControl(page, none, how, fallback) == nullptr && fallback.empty(), "nothing found: no fallback text");
	}
	{
		// C20: a timed-out setter may still land; other failures did not run.
		Expect(MayStillLand(MCM_HOST_TIMED_OUT), "timed out: may still land");
		Expect(!MayStillLand(MCM_HOST_UNAVAILABLE) && !MayStillLand(MCM_HOST_BUSY) && !MayStillLand(MCM_HOST_OK),
			"unavailable / busy / ok: not a timeout");
		// C19: MCM Bridge's file version as Concord compares it.
		Expect(VersionText((1u << 16) | 2u, 0u) == "1.2.0", "1.2.0.0 -> 1.2.0");
		Expect(VersionText((1u << 16) | 1u, 3u) == "1.1.0.3", "a fourth part is kept");
		Expect(std::string(TypeText(MCM_HOST_SLIDER)) == "slider" && std::string(TypeText(99)) == "unknown", "type names");
	}
	if (failures == 0)
		std::printf("OptionReader: all tests passed\n");
	return failures == 0 ? EXIT_SUCCESS : EXIT_FAILURE;
}
