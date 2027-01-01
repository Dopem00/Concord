// Unit tests for the own host's pure half (src/OwnMenu.h): no game, no CommonLib. Build and run with
//   tests\run-own-menu-test.cmd
#include <cstdio>
#include <cstdlib>

#include "OwnMenu.h"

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

	MCMHostArgument Arg(std::uint32_t a_type, std::int32_t a_integer = 0)
	{
		MCMHostArgument a{};
		a.type = a_type;
		a.integer = a_integer;
		return a;
	}

	// An open menu with two pages, the second one shown: a value of every type.
	Own::RawMenu Menu()
	{
		Own::RawMenu m;
		m.pages = { "General", "Keys" };
		m.page = "Keys";
		m.pageNum = 2;
		m.flags.assign(Own::kSlots, 0);
		m.labels.assign(Own::kSlots, "");
		m.texts.assign(Own::kSlots, "");
		m.numbers.assign(Own::kSlots, 0.0f);
		m.states.assign(Own::kSlots, "");
		const auto put = [&](std::size_t i, int type, int flags, const char* label, const char* text, float number) {
			m.flags[i] = type + 0x100 * flags;
			m.labels[i] = label;
			m.texts[i] = text;
			m.numbers[i] = number;
		};
		put(0, 1, 0, "Header", "", 0.0f);
		put(1, 2, 0, "Reset", "Go", 0.0f);
		put(2, 3, 0, "On", "", 1.0f);
		put(3, 4, 1, "Size", "{0}%", 42.5f);
		put(4, 5, 0, "Style", "High", 0.0f);
		put(5, 6, 0, "Tint", "", static_cast<float>(0xDF2020));
		put(6, 7, 4, "Open", "", 34.0f);
		put(7, 8, 2, "Name", "Lydia", 0.0f);
		put(127, 7, 0, "Last", "", -1.0f);
		m.states[2] = "ON_STATE";
		return m;
	}

	// The open page's control in a slot; an empty one when there is none.
	Control At(const std::vector<Page>& a_pages, std::int32_t a_index)
	{
		for (const auto& page : a_pages)
			if (page.current)
				for (const auto& c : page.controls)
					if (c.index == a_index)
						return c;
		Control none;
		none.index = -1;
		return none;
	}
}

int main()
{
	Expect(Own::MayBegin("") && !Own::MayBegin("own:x.esp|000800|x_mcm"), "a menu that is still open: busy, not a wrong argument later");
	using namespace Own;
	{
		Expect(FindFunction("OpenConfig") && FindFunction("RemapKey"), "the menu functions are known");
		Expect(!FindFunction("ForcePageReset") && !FindFunction("openconfig") && !FindFunction(""), "nothing else is called");
		const auto& page = *FindFunction("SetPage");
		Expect(ArgumentsFit(page, { Arg(MCM_HOST_STRING), Arg(MCM_HOST_INTEGER, -1) }), "SetPage: the title page");
		Expect(!ArgumentsFit(page, { Arg(MCM_HOST_STRING), Arg(MCM_HOST_INTEGER, -2) }), "SetPage: no page before it");
		Expect(!ArgumentsFit(page, { Arg(MCM_HOST_INTEGER), Arg(MCM_HOST_STRING) }), "SetPage: types in order");
		const auto& select = *FindFunction("SelectOption");
		Expect(ArgumentsFit(select, { Arg(MCM_HOST_INTEGER, 0) }) && ArgumentsFit(select, { Arg(MCM_HOST_INTEGER, 127) }), "first and last slot");
		Expect(!ArgumentsFit(select, { Arg(MCM_HOST_INTEGER, -1) }) && !ArgumentsFit(select, { Arg(MCM_HOST_INTEGER, 128) }), "one past either end");
		Expect(!ArgumentsFit(select, {}) && !ArgumentsFit(select, { Arg(MCM_HOST_FLOAT) }), "count and type");
		Expect(ArgumentsFit(*FindFunction("SetMenuIndex"), { Arg(MCM_HOST_INTEGER, 300) }), "an accept's number is no slot");
	}
	{
		const auto pages = PagesOf(Menu(), {});
		Expect(pages.size() == 3 && pages[0].index == -1 && pages[1].name == "General" && pages[2].index == 1, "title page, then Pages");
		Expect(pages[2].current && !pages[0].current && !pages[1].current && pages[1].controls.empty(), "only the open page has controls");
		Expect(pages[2].controls.size() == 9, "empty slots are left out, a header stays");
		const auto header = At(pages, 0);
		Expect(header.index == 0 && header.type == 0 && header.label == "Header", "header");
		const auto text = At(pages, 1);
		Expect(text.type == MCM_HOST_TEXT && text.text == "Go", "text");
		const auto toggle = At(pages, 2);
		Expect(toggle.type == MCM_HOST_TOGGLE && toggle.integer == 1 && toggle.state == "ON_STATE", "switch and its state");
		const auto slider = At(pages, 3);
		Expect(slider.type == MCM_HOST_SLIDER && slider.number == 42.5f && slider.disabled && !slider.hidden, "slider, disabled");
		const auto menu = At(pages, 4);
		Expect(menu.type == MCM_HOST_MENU && menu.text == "High" && !menu.itemsUnknown && !menu.dialogReady, "menu choice before its dialog");
		const auto color = At(pages, 5);
		Expect(color.type == MCM_HOST_COLOR && color.integer == 0xDF2020, "a color survives the float buffer");
		const auto key = At(pages, 6);
		Expect(key.type == MCM_HOST_KEYMAP && key.integer == 34 && key.canUnmap && !key.disabled, "key with unmap");
		const auto input = At(pages, 7);
		Expect(input.type == MCM_HOST_INPUT && input.text == "Lydia" && input.hidden, "text input, hidden");
		const auto last = At(pages, 127);
		Expect(last.index == 127 && last.integer == -1 && !last.canUnmap, "no key set, and it may not be removed");
	}
	{
		// The dialog's numbers belong to the option asked about, on this page, and to no other.
		auto m = Menu();
		m.slider = { 42.5f, 50.0f, 0.0f, 100.0f, 0.5f };
		m.activeOption = 3 + 2 * 0x100;
		const Asked asked{ Dialog::kSlider, 3 };
		Expect(Reaches(m, asked, Dialog::kSlider) && !Reaches(m, asked, Dialog::kMenu), "the same option, the same dialog");
		auto pages = PagesOf(m, asked);
		Expect(At(pages, 3).dialogReady && At(pages, 3).numbers[3] == 100.0f && !At(pages, 4).dialogReady, "slider range");
		m.activeOption = 3 + 1 * 0x100;
		Expect(!Reaches(m, asked, Dialog::kSlider), "slot 3 of another page");
		m.activeOption = -1;
		Expect(!Reaches(m, asked, Dialog::kSlider) && !Reaches(m, {}, Dialog::kNone), "forgotten, or never asked");
		pages = PagesOf(m, asked);
		Expect(!At(pages, 3).dialogReady, "no range without the script's own mark");
	}
	{
		auto m = Menu();
		m.menu = { 2, 0 };
		m.activeOption = 4 + 2 * 0x100;
		const auto c = At(PagesOf(m, { Dialog::kMenu, 4 }), 4);
		Expect(c.dialogReady && c.menuIndex == 2 && c.menuDefault == 0 && c.itemsUnknown && c.menuItems.empty(), "position known, list not");
		Expect(!At(PagesOf(m, { Dialog::kSlider, 4 }), 4).dialogReady, "a slider's dialog on a menu option");
	}
	{
		auto m = Menu();
		Expect(Whole(m), "an open menu");
		m.numbers.resize(1);
		Expect(!Whole(m), "a closed one");
		Expect(!Whole({}), "variables that are not there");
	}
	{
		// Two pages of one name: the number decides. A page the list does not have is shown as it is.
		auto m = Menu();
		m.pages = { "Keys", "Keys" };
		auto pages = PagesOf(m, {});
		Expect(pages.size() == 3 && pages[2].current && !pages[1].current, "same name twice");
		m.pages = { "General" };
		pages = PagesOf(m, {});
		Expect(pages.size() == 3 && pages[2].current && pages[2].name == "Keys" && pages[2].index == 1, "Pages got shorter");
		m = Menu();
		m.pageNum = 0;
		m.page = "";
		pages = PagesOf(m, {});
		Expect(pages.size() == 3 && pages[0].current && pages[0].controls.size() == 9, "the title page can have options");
	}
	{
		Expect(MenuID("A Mod.esp", 0x000D62, "AModMCM") == "own:A Mod.esp|000D62|AModMCM", "menu id");
		Expect(MenuID("L.esl", 0xFE000801, "S") == "own:L.esl|000801|S", "load order digits are cut off");
		Expect(SameName("ski_configbase", "SKI_ConfigBase") && !SameName("SKI_ConfigBase", "SKI_ConfigBas"), "script names ignore case");
	}
	if (failures == 0)
		std::printf("OwnMenu: all tests passed\n");
	return failures == 0 ? EXIT_SUCCESS : EXIT_FAILURE;
}
