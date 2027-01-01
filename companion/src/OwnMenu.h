#pragma once

#include <array>
#include <cmath>
#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

#include "Host.h"

// What the own host (OwnHost.cpp) knows about SkyUI's menu script, SKI_ConfigBase, from its published source: which of its
// functions a job may call, and how its variables read as pages and options. Pure logic, no game.
namespace Companion::Own
{
	inline constexpr std::size_t kSlots = 128;  // OpenConfig makes the page buffers this long, CloseConfig 1 long

	enum class Dialog
	{
		kNone,
		kSlider,
		kMenu,
		kColor,
		kInput
	};

	enum class Step
	{
		kOpen,
		kClose,
		kPage,
		kDialog,  // Request...DialogData(index): fills the dialog's parameters and remembers the option
		kAccept,  // SetSliderValue ...: no index, it means the option of the last Request...
		kOption   // SelectOption, RemapKey: name their option
	};

	struct Function
	{
		std::string_view           name;
		Step                       step;
		Dialog                     dialog;
		std::vector<std::uint32_t> args;  // MCM_HOST_INTEGER / FLOAT / STRING
	};

	// SkyUI's menus are open one at a time: while the one a job left behind could not be closed (the player opened the
	// journal again), no new job may begin. Without this its first OpenConfig was refused as INVALID_ARGUMENT.
	inline bool MayBegin(std::string_view a_leftOpen) { return a_leftOpen.empty(); }

	// Every script function a job may call. Nothing else is ever dispatched.
	inline const Function* FindFunction(std::string_view a_name)
	{
		static const std::vector<Function> functions{
			{ "OpenConfig", Step::kOpen, Dialog::kNone, {} },
			{ "CloseConfig", Step::kClose, Dialog::kNone, {} },
			{ "SetPage", Step::kPage, Dialog::kNone, { MCM_HOST_STRING, MCM_HOST_INTEGER } },
			{ "RequestSliderDialogData", Step::kDialog, Dialog::kSlider, { MCM_HOST_INTEGER } },
			{ "RequestMenuDialogData", Step::kDialog, Dialog::kMenu, { MCM_HOST_INTEGER } },
			{ "RequestColorDialogData", Step::kDialog, Dialog::kColor, { MCM_HOST_INTEGER } },
			{ "RequestInputDialogData", Step::kDialog, Dialog::kInput, { MCM_HOST_INTEGER } },
			{ "SetSliderValue", Step::kAccept, Dialog::kSlider, { MCM_HOST_FLOAT } },
			{ "SetMenuIndex", Step::kAccept, Dialog::kMenu, { MCM_HOST_INTEGER } },
			{ "SetColorValue", Step::kAccept, Dialog::kColor, { MCM_HOST_INTEGER } },
			{ "SetInputText", Step::kAccept, Dialog::kInput, { MCM_HOST_STRING } },
			{ "SelectOption", Step::kOption, Dialog::kNone, { MCM_HOST_INTEGER } },
			{ "RemapKey", Step::kOption, Dialog::kNone, { MCM_HOST_INTEGER, MCM_HOST_INTEGER, MCM_HOST_STRING, MCM_HOST_STRING } },
		};
		for (const auto& f : functions)
			if (f.name == a_name)
				return &f;
		return nullptr;
	}

	// The arguments fit the function, and an option's index is one of the page's slots: the script indexes its buffers
	// with it unchecked.
	inline bool ArgumentsFit(const Function& a_function, const std::vector<MCMHostArgument>& a_args)
	{
		if (a_args.size() != a_function.args.size())
			return false;
		for (std::size_t i = 0; i < a_args.size(); ++i)
			if (a_args[i].type != a_function.args[i])
				return false;
		if (a_function.step == Step::kDialog || a_function.step == Step::kOption)
			return a_args[0].integer >= 0 && a_args[0].integer < static_cast<std::int32_t>(kSlots);
		return a_function.step != Step::kPage || a_args[1].integer >= -1;
	}

	// The option whose dialog was requested last; the script forgets it on an accept, and it means nothing after SetPage.
	struct Asked
	{
		Dialog       dialog{ Dialog::kNone };
		std::int32_t index{ -1 };
	};

	// The menu script's variables, copied after a call returned.
	struct RawMenu
	{
		std::vector<std::string>    pages;               // Pages
		std::string                 page;                // _currentPage
		std::int32_t                pageNum{};           // _currentPageNum = 1 + the page's index; 0 = the title page
		std::vector<std::int32_t>   flags;               // _optionFlagsBuf: type + 0x100 * flags
		std::vector<std::string>    labels;              // _textBuf
		std::vector<std::string>    texts;               // _strValueBuf (a slider's is its format, "{0}%")
		std::vector<float>          numbers;             // _numValueBuf
		std::vector<std::string>    states;              // _stateOptionMap
		std::int32_t                activeOption{ -1 };  // _activeOption: index + 0x100 * pageNum
		std::array<float, 5>        slider{};            // _sliderParams: start, default, min, max, step
		std::array<std::int32_t, 2> menu{ -1, -1 };      // _menuParams: start, default
		std::array<std::int32_t, 2> color{ -1, -1 };     // _colorParams: start, default
		std::string                 input;               // _inputStartText
	};

	// Do the buffers hold a page? They are 128 long only between OpenConfig and CloseConfig.
	inline bool Whole(const RawMenu& a_menu)
	{
		return a_menu.flags.size() == kSlots && a_menu.labels.size() == kSlots && a_menu.texts.size() == kSlots &&
		       a_menu.numbers.size() == kSlots && a_menu.states.size() == kSlots && a_menu.pageNum >= 0;
	}

	// Does an accept (SetSliderValue ...) now reach the option the job asked about? The script takes _activeOption, which
	// the mod's own code can have changed since.
	inline bool Reaches(const RawMenu& a_menu, const Asked& a_asked, Dialog a_dialog)
	{
		return a_dialog != Dialog::kNone && a_asked.dialog == a_dialog && a_asked.index >= 0 &&
		       a_menu.activeOption == a_asked.index + a_menu.pageNum * 0x100;
	}

	// SkyUI's types: 0 empty, 1 header, then 2 text .. 7 key map, 8 input: the host's 1 .. 7. Empty and header are 0.
	inline std::uint32_t HostType(std::int32_t a_flags)
	{
		const auto type = a_flags & 0xFF;
		return type >= 2 && type <= 8 ? static_cast<std::uint32_t>(type - 1) : 0;
	}

	inline Control ControlOf(const RawMenu& a_menu, std::size_t a_slot, const Asked& a_asked)
	{
		Control    c;
		const auto flags = a_menu.flags[a_slot] >> 8;
		c.index = static_cast<std::int32_t>(a_slot);
		c.type = HostType(a_menu.flags[a_slot]);
		c.disabled = (flags & 1) != 0;
		c.hidden = (flags & 2) != 0;
		c.label = a_menu.labels[a_slot];
		c.state = a_menu.states[a_slot];
		switch (c.type) {
		case MCM_HOST_TOGGLE:
			c.valueType = MCM_HOST_INTEGER;
			c.integer = a_menu.numbers[a_slot] != 0.0f ? 1 : 0;
			break;
		case MCM_HOST_SLIDER:
			c.valueType = MCM_HOST_FLOAT;
			c.number = a_menu.numbers[a_slot];
			break;
		case MCM_HOST_KEYMAP:
			c.canUnmap = (flags & 4) != 0;
			[[fallthrough]];
		case MCM_HOST_COLOR:
			c.valueType = MCM_HOST_INTEGER;
			c.integer = static_cast<std::int32_t>(std::lround(a_menu.numbers[a_slot]));
			break;
		case MCM_HOST_TEXT:
		case MCM_HOST_INPUT:
			c.valueType = MCM_HOST_STRING;
			c.text = a_menu.texts[a_slot];
			break;
		case MCM_HOST_MENU:
			if (!a_menu.texts[a_slot].empty()) {
				c.valueType = MCM_HOST_STRING;
				c.text = a_menu.texts[a_slot];
			}
			break;
		default:
			break;
		}
		if (a_asked.index != c.index || !Reaches(a_menu, a_asked, a_asked.dialog))
			return c;
		switch (a_asked.dialog) {
		case Dialog::kSlider:
			c.dialogReady = c.type == MCM_HOST_SLIDER;
			for (std::size_t i = 0; i < a_menu.slider.size(); ++i)
				c.numbers[i] = a_menu.slider[i];
			break;
		case Dialog::kMenu:
			c.dialogReady = c.type == MCM_HOST_MENU;
			c.menuIndex = a_menu.menu[0];
			c.menuDefault = a_menu.menu[1];
			c.itemsUnknown = true;  // SetMenuDialogOptions hands the list to the window and keeps no copy
			break;
		case Dialog::kColor:
			c.dialogReady = c.type == MCM_HOST_COLOR;
			c.numbers[0] = static_cast<float>(a_menu.color[0]);
			c.numbers[1] = static_cast<float>(a_menu.color[1]);
			break;
		case Dialog::kInput:
			c.dialogReady = c.type == MCM_HOST_INPUT;
			c.dialogText = a_menu.input;
			break;
		default:
			break;
		}
		return c;
	}

	// The open menu as the host's pages: the title page ("", -1), then the script's Pages. Only the current page has
	// controls. _currentPageNum, not the name, says which one it is: a mod may give two pages the same name.
	inline std::vector<Page> PagesOf(const RawMenu& a_menu, const Asked& a_asked)
	{
		std::vector<Page> pages(1);
		pages[0].index = -1;
		for (std::size_t i = 0; i < a_menu.pages.size(); ++i) {
			Page page;
			page.name = a_menu.pages[i];
			page.index = static_cast<std::int32_t>(i);
			pages.push_back(std::move(page));
		}
		auto slot = static_cast<std::size_t>(a_menu.pageNum);
		if (slot >= pages.size() || pages[slot].name != a_menu.page) {
			// The mod changed Pages (or its current page) while it laid the page out: show what is really there.
			Page page;
			page.name = a_menu.page;
			page.index = a_menu.pageNum - 1;
			slot = pages.size();
			pages.push_back(std::move(page));
		}
		auto& current = pages[slot];
		current.current = true;
		for (std::size_t i = 0; i < kSlots; ++i)
			if (HostType(a_menu.flags[i]) != 0 || !a_menu.labels[i].empty())
				current.controls.push_back(ControlOf(a_menu, i, a_asked));
		return pages;
	}

	// A menu's id, the same in every game session: the plugin, the quest's number inside it, the script.
	inline std::string MenuID(const std::string& a_plugin, std::uint32_t a_localForm, const std::string& a_script)
	{
		static constexpr char digits[] = "0123456789ABCDEF";
		std::string           form;
		for (int shift = 20; shift >= 0; shift -= 4)
			form += digits[(a_localForm >> shift) & 0xF];
		return "own:" + a_plugin + "|" + form + "|" + a_script;
	}

	// Script and class names ignore case, as the script engine does.
	inline bool SameName(std::string_view a_left, std::string_view a_right)
	{
		const auto lower = [](char c) { return c >= 'A' && c <= 'Z' ? static_cast<char>(c + 32) : c; };
		if (a_left.size() != a_right.size())
			return false;
		for (std::size_t i = 0; i < a_left.size(); ++i)
			if (lower(a_left[i]) != lower(a_right[i]))
				return false;
		return true;
	}
}
