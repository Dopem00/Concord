#pragma once

#include <cstdint>
#include <string>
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
}
