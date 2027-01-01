#pragma once

#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

#include "Host.h"

namespace Companion
{
	// The page as the menu's own script laid it out: SKI_ConfigBase's _textBuf (the raw label, "$KEY" as the script
	// passed it), _stateOptionMap (a state option's state) and _strValueBuf (an option's shown text), slot = option index. MCM Bridge's acquire_data leaves
	// label empty (1.1.0 source: HostData publishes MCMControl::rawLabel, which only its localizer fills, and the host
	// read never localizes; 1.2.0 the same, seen in game 19 Dec) and, for most menus, state too; these buffers carry both.
	struct ScriptPage
	{
		std::string              page;  // the script's _currentPage: the buffers belong to that page only
		std::vector<std::string> labels;
		std::vector<std::string> states;
		std::vector<std::string> values;  // _strValueBuf: the text a menu / text option shows next to its label
		std::vector<std::int32_t> flags;  // _optionFlagsBuf: type + 0x100 * flags
	};

	// Fills the empty label / state of the current page's controls from a_script. What the host gives wins; a script
	// page other than the one the host has current, or buffers shorter than an option's index, fill nothing for it.
	// Returns how many controls got a label.
	inline std::size_t MergeScriptPage(Page& a_page, const ScriptPage& a_script)
	{
		if (!a_page.current || a_script.page != a_page.name)
			return 0;
		std::size_t filled{};
		for (auto& control : a_page.controls) {
			if (control.index < 0)
				continue;
			const auto slot = static_cast<std::size_t>(control.index);
			if (control.label.empty() && slot < a_script.labels.size() && !a_script.labels[slot].empty()) {
				control.label = a_script.labels[slot];
				++filled;
			}
			if (control.state.empty() && slot < a_script.states.size())
				control.state = a_script.states[slot];
			if (control.type == MCM_HOST_KEYMAP && slot < a_script.flags.size())
				control.canUnmap = (a_script.flags[slot] & 0x400) != 0;  // OPTION_FLAG_WITH_UNMAP
			// A menu's shown text, when the host gives none (SkyUI's $Category Icon Theme had value null, 20 Dec).
			if (control.type == MCM_HOST_MENU && control.valueType == 0 && slot < a_script.values.size() &&
				!a_script.values[slot].empty()) {
				control.valueType = MCM_HOST_STRING;
				control.text = a_script.values[slot];
			}
		}
		return filled;
	}

	// A menu option's current value. MCM Bridge gives a menu's index only with its dialog requested (the mod's
	// OnOptionMenuOpen sets the start index); otherwise there is only the text the option shows, which need not be any
	// item's text (SkyUI's icon theme shows a short name, its items are long names), so it cannot stand for the index.
	struct MenuValue
	{
		std::int32_t index{ -1 };  // -1: not known
		std::string  item;         // the item at index, when index is inside the items
		std::string  shown;        // the text next to the option (host value or the script's _strValueBuf)
	};

	inline MenuValue MenuValueOf(const Control& a_control)
	{
		MenuValue v;
		if (a_control.valueType == MCM_HOST_STRING)
			v.shown = a_control.text;
		if (a_control.dialogReady && a_control.menuIndex >= 0) {
			v.index = a_control.menuIndex;
			if (static_cast<std::size_t>(v.index) < a_control.menuItems.size())
				v.item = a_control.menuItems[static_cast<std::size_t>(v.index)];
		}
		return v;
	}

	// The read-back after SetMenuIndex(a_target): the menu's dialog requested again gives the index the mod now holds
	// (a_dialog, may be null when it could not be requested); without it the shown text, but only a text equal to the
	// target item proves anything. "set", "differs" (the index read back is another) or "unknown".
	inline const char* MenuReadBack(const Control* a_dialog, const Control* a_page, std::int32_t a_target, const std::string& a_item)
	{
		if (a_dialog && a_dialog->dialogReady && a_dialog->menuIndex >= 0)
			return a_dialog->menuIndex == a_target ? "set" : "differs";
		if (a_page && a_page->valueType == MCM_HOST_STRING && !a_item.empty() && a_page->text == a_item)
			return "set";
		return "unknown";
	}

	// The script read for the host's current page, recorded on the page so a dump says why its labels are empty:
	// labelRead "ok" (labelsFilled = how many it filled), "no_script" (a_script null: the menu's script object or its
	// _currentPage could not be read) or "other_page" (the script's buffers belong to another page). labelsEmpty counts
	// the controls still without a label after it, so a partial fill ("ok" with short or empty slots) shows too. Host
	// type 0 (Bridge's empty slots and headers) has no label by design and is not counted.
	inline void ReadScriptInto(Page& a_page, const ScriptPage* a_script)
	{
		a_page.labelsFilled = 0;
		if (!a_script) {
			a_page.labelRead = "no_script";
			a_page.labelDetail = "the menu's script buffers could not be read: labels left empty";
		} else if (a_script->page != a_page.name) {
			a_page.labelRead = "other_page";
			a_page.labelDetail = "the script's page is \"" + a_script->page + "\", the host's \"" + a_page.name +
			                     "\": labels left empty";
		} else {
			a_page.labelRead = "ok";
			a_page.labelDetail.clear();
			a_page.labelsFilled = MergeScriptPage(a_page, *a_script);
		}
		a_page.labelsEmpty = 0;
		for (const auto& control : a_page.controls)
			if (control.type != 0 && control.label.empty())
				++a_page.labelsEmpty;
	}

	// A change names its page; SetPage by name can return OK and still leave another page current (the mod redirects).
	// Empty when the host's current page is the change's page (names compared exactly, so the title page "" matches
	// "", and then it must have index -1), else why not, naming both pages.
	inline std::string WrongPage(const Page& a_current, const std::string& a_page)
	{
		if (a_current.name == a_page && (!a_page.empty() || a_current.index == -1))
			return {};
		return "the host's current page is \"" + a_current.name + "\" (index " + std::to_string(a_current.index) +
		       "), the change's \"" + a_page + "\": nothing changed";
	}

	// The MCM option type as apply and dump name it.
	inline const char* TypeText(std::uint32_t a_type)
	{
		switch (a_type) {
		case MCM_HOST_TEXT:
			return "text";
		case MCM_HOST_TOGGLE:
			return "toggle";
		case MCM_HOST_SLIDER:
			return "slider";
		case MCM_HOST_MENU:
			return "menu";
		case MCM_HOST_COLOR:
			return "color";
		case MCM_HOST_KEYMAP:
			return "keymap";
		case MCM_HOST_INPUT:
			return "input";
		default:
			return "unknown";
		}
	}

	// Which option a change names (Jobs.cpp ParseChange): by setting id, state, or label with the dump's index / nth.
	struct OptionRef
	{
		std::string  settingID;
		std::string  state;
		std::string  label;
		std::string  type;
		std::int32_t nth{};
		std::int32_t index{ -1 };
	};

	// The control a change means, by the most stable identity first: an explicit setting id (MCM Helper), a state
	// option's state, then the label (with the dump's index, or the nth control of that label and type). a_how says
	// which matched. a_fallback is set when the change named a setting id or state that matched no single control and
	// the label and position found the control instead (C19): after a mod update that moved an option, that may be
	// another option, so a write refuses it unless the request allows it.
	inline const Control* FindControl(const Page& a_page, const OptionRef& a_ref, std::string& a_how, std::string& a_fallback)
	{
		a_fallback.clear();
		const auto typeOK = [&](const Control& c) { return a_ref.type.empty() || a_ref.type == TypeText(c.type); };
		const auto unique = [&](auto a_match, const char* a_name) -> const Control* {
			const Control* found{};
			int            count{};
			for (const auto& c : a_page.controls)
				if (typeOK(c) && a_match(c)) {
					found = &c;
					++count;
				}
			if (count != 1)
				return nullptr;
			a_how = a_name;
			return found;
		};
		if (!a_ref.settingID.empty())
			if (const auto* c = unique([&](const Control& c) { return c.settingID == a_ref.settingID; }, "setting_id"))
				return c;
		if (!a_ref.state.empty())
			if (const auto* c = unique([&](const Control& c) { return c.state == a_ref.state; }, "state"))
				return c;
		if (a_ref.label.empty())
			return nullptr;
		std::vector<const Control*> same;
		for (const auto& c : a_page.controls)
			if (typeOK(c) && c.label == a_ref.label)
				same.push_back(&c);
		const Control* found{};
		for (const auto* c : same)
			if (c->index == a_ref.index) {
				a_how = "label+index";
				found = c;
				break;
			}
		if (!found && a_ref.nth >= 0 && a_ref.nth < static_cast<std::int32_t>(same.size())) {
			a_how = same.size() == 1 ? "label" : "label+nth";
			found = same[static_cast<std::size_t>(a_ref.nth)];
		}
		if (found && (!a_ref.settingID.empty() || !a_ref.state.empty()))
			a_fallback = (!a_ref.settingID.empty() ? "its setting_id \"" + a_ref.settingID + "\"" : "its state \"" + a_ref.state + "\"") +
			             " matched no single control on the page; found by " + a_how + " instead";
		return found;
	}

	// An SKSE key code as the game's control map holds it: the device (0 keyboard, 1 mouse, 2 controller) and the number
	// there. A controller's number is its button bit; the triggers are 9 and 10. Device -1: no key.
	inline std::pair<int, std::uint16_t> DeviceKey(std::int32_t a_code)
	{
		static constexpr std::uint16_t pad[] = { 0x0001, 0x0002, 0x0004, 0x0008, 0x0010, 0x0020, 0x0040, 0x0080,
			0x0100, 0x0200, 0x1000, 0x2000, 0x4000, 0x8000, 0x0009, 0x000A };
		if (a_code <= 0 || a_code > 281)
			return { -1, std::uint16_t{} };
		if (a_code >= 266)
			return { 2, pad[a_code - 266] };
		if (a_code >= 256)
			return { 1, static_cast<std::uint16_t>(a_code - 256) };
		return { 0, static_cast<std::uint16_t>(a_code) };
	}

	// A color as apply takes it: "0xRRGGBB", "#RRGGBB" or "RRGGBB", every character a hex digit. "0xZZ" or "#12 red" is
	// no color; the dump's own numbers go through InRange.
	inline std::optional<std::int32_t> ParseColor(std::string_view a_text)
	{
		if (a_text.starts_with("0x") || a_text.starts_with("0X"))
			a_text.remove_prefix(2);
		else if (a_text.starts_with("#"))
			a_text.remove_prefix(1);
		if (a_text.empty() || a_text.size() > 6)
			return std::nullopt;
		std::int32_t value{};
		for (const char c : a_text) {
			const int digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
			if (digit < 0)
				return std::nullopt;
			value = value * 16 + digit;
		}
		return value;
	}

	inline constexpr std::int32_t kMaxColor = 0xFFFFFF;
	inline constexpr std::int32_t kMaxKey = 281;  // SKSE's key codes: keyboard 0-255, mouse 256-265, gamepad 266-281

	// A whole number from a request as the 32-bit argument the host takes, or nothing outside 0..a_max: a cast would
	// turn 4294967297 into 1 and set it.
	inline std::optional<std::int32_t> InRange(std::int64_t a_value, std::int32_t a_max)
	{
		if (a_value < 0 || a_value > a_max)
			return std::nullopt;
		return static_cast<std::int32_t>(a_value);
	}

	// The key code a change may set: 0..281, or -1 (no key) for an option whose mod lets the player remove the key.
	inline std::optional<std::int32_t> KeyOf(std::int64_t a_value, bool a_canUnmap)
	{
		if (a_value == -1 && a_canUnmap)
			return -1;
		return InRange(a_value, kMaxKey);
	}

	// The item a menu change means, by its text: exactly, else ignoring case. -1 when there is none.
	inline std::int32_t ItemNamed(const std::vector<std::string>& a_items, const std::string& a_name)
	{
		const auto lower = [](std::string a_text) {
			for (auto& c : a_text)
				if (c >= 'A' && c <= 'Z')
					c = static_cast<char>(c + 32);
			return a_text;
		};
		for (std::size_t i = 0; i < a_items.size(); ++i)
			if (a_items[i] == a_name)
				return static_cast<std::int32_t>(i);
		for (std::size_t i = 0; i < a_items.size(); ++i)
			if (lower(a_items[i]) == lower(a_name))
				return static_cast<std::int32_t>(i);
		return -1;
	}

	// The own host cannot read a menu option's items, so a change brings the list from an earlier dump. Is it still this
	// menu's list? Empty when nothing speaks against it, else why not: the index now is outside it, or the text the
	// option shows is an item at another place.
	inline std::string StaleChoices(const std::vector<std::string>& a_choices, std::int32_t a_index, const std::string& a_shown)
	{
		if (a_index >= static_cast<std::int32_t>(a_choices.size()))
			return "the menu is at choice " + std::to_string(a_index) + ", the list has only " + std::to_string(a_choices.size());
		if (a_index < 0 || a_shown.empty() || a_choices[static_cast<std::size_t>(a_index)] == a_shown)
			return {};
		for (std::size_t i = 0; i < a_choices.size(); ++i)
			if (a_choices[i] == a_shown)
				return "the menu shows \"" + a_shown + "\" at choice " + std::to_string(a_index) + ", the list has it at " + std::to_string(i);
		return {};
	}

	// The status of a change whose confirmation was answered with No. Some mods set the value first and ask or tell
	// afterwards, so what counts is what the menu reads back: only an option that reads as before was really declined.
	inline std::string DeclinedStatus(const std::string& a_readBack, bool a_asBefore)
	{
		return a_readBack != "set" && a_asBefore ? "declined" : a_readBack;
	}

	// A setter that timed out on our side may still run in the host (C20): the option may be set or not.
	inline bool MayStillLand(MCMHostResult a_result) { return a_result == MCM_HOST_TIMED_OUT; }

	// A file version (VS_FIXEDFILEINFO's dwFileVersionMS / LS) as "a.b.c" when the last part is 0, else "a.b.c.d".
	inline std::string VersionText(std::uint32_t a_ms, std::uint32_t a_ls)
	{
		auto text = std::to_string(a_ms >> 16) + "." + std::to_string(a_ms & 0xFFFF) + "." + std::to_string(a_ls >> 16);
		if ((a_ls & 0xFFFF) != 0)
			text += "." + std::to_string(a_ls & 0xFFFF);
		return text;
	}
}
