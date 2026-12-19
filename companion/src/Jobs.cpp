#include "Jobs.h"

#include "Host.h"
#include "OptionReader.h"

namespace Companion::Jobs
{
	namespace
	{
		constexpr auto kOwner = "Concord";

		// timeout_ms per host call, kept between 1 s and 2 min: a negative or huge value would let one menu that never
		// answers hold the worker (and with restore the game paused) for as long as it says.
		std::uint32_t TimeoutOf(const json& a_request)
		{
			const auto it = a_request.find("timeout_ms");
			const auto ms = it != a_request.end() && it->is_number() ? it->get<double>() : 15000.0;
			return static_cast<std::uint32_t>(std::clamp(ms, 1000.0, 120000.0));
		}

		std::string Lower(std::string a_text)
		{
			std::ranges::transform(a_text, a_text.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
			return a_text;
		}

		// A result that leaves the host's context unusable for this menu: the host quarantines the menu (timeout,
		// invalid data, dispatch failure) or the game session changed. The job resets the context and moves on.
		bool Lost(MCMHostResult a_result)
		{
			return a_result == MCM_HOST_TIMED_OUT || a_result == MCM_HOST_INVALID_DATA || a_result == MCM_HOST_DISPATCH_FAILED ||
			       a_result == MCM_HOST_CANCELLED || a_result == MCM_HOST_SESSION_INVALIDATED;
		}

		const char* DialogCall(std::uint32_t a_type)
		{
			switch (a_type) {
			case MCM_HOST_SLIDER:
				return "RequestSliderDialogData";
			case MCM_HOST_MENU:
				return "RequestMenuDialogData";
			case MCM_HOST_COLOR:
				return "RequestColorDialogData";
			case MCM_HOST_INPUT:
				return "RequestInputDialogData";
			default:
				return nullptr;
			}
		}

		std::optional<double> Number(const Control& a_control)
		{
			if (a_control.valueType == MCM_HOST_FLOAT)
				return a_control.number;
			if (a_control.valueType == MCM_HOST_INTEGER)
				return a_control.integer;
			return std::nullopt;
		}

		json ValueOf(const Control& a_control)
		{
			switch (a_control.valueType) {
			case MCM_HOST_INTEGER:
				return a_control.type == MCM_HOST_TOGGLE ? json(a_control.integer != 0) : json(a_control.integer);
			case MCM_HOST_FLOAT:
				return a_control.number;
			case MCM_HOST_STRING:
				return a_control.text;
			default:
				return nullptr;
			}
		}

		json OptionOf(const Control& a_control)
		{
			json j;
			j["index"] = a_control.index;
			j["type"] = TypeName(a_control.type);
			j["label"] = a_control.label;
			if (!a_control.state.empty())
				j["state"] = a_control.state;
			if (!a_control.settingID.empty())
				j["setting_id"] = a_control.settingID;
			j["value"] = ValueOf(a_control);
			// A menu's value is its index (what apply takes back), with the item's text; the shown text apart.
			if (a_control.type == MCM_HOST_MENU) {
				const auto menu = MenuValueOf(a_control);
				j["value"] = menu.index >= 0 ? json(menu.index) : json(nullptr);
				if (!menu.item.empty())
					j["value_text"] = menu.item;
				if (!menu.shown.empty())
					j["shown"] = menu.shown;
			}
			if (a_control.disabled)
				j["disabled"] = true;
			if (a_control.hidden)
				j["hidden"] = true;
			if (a_control.dialogReady) {
				const auto& n = a_control.numbers;
				switch (a_control.type) {
				case MCM_HOST_SLIDER:
					j["slider"] = { { "start", n[0] }, { "default", n[1] }, { "min", n[2] }, { "max", n[3] }, { "step", n[4] } };
					break;
				case MCM_HOST_MENU:
					j["menu"] = { { "index", a_control.menuIndex }, { "default", a_control.menuDefault }, { "items", a_control.menuItems } };
					break;
				case MCM_HOST_COLOR:
					j["color"] = { { "start", static_cast<std::int64_t>(n[0]) }, { "default", static_cast<std::int64_t>(n[1]) } };
					break;
				case MCM_HOST_INPUT:
					j["input"] = { { "start", a_control.dialogText } };
					break;
				default:
					break;
				}
			}
			return j;
		}

		json ModOf(const Mod& a_mod)
		{
			json j;
			j["mcm_id"] = a_mod.id;
			j["name"] = a_mod.name;
			j["script"] = a_mod.script;
			j["owner_plugin"] = a_mod.ownerPlugin;
			j["quest"] = std::format("0x{:08X}", a_mod.questFormID);
			if (a_mod.pageScopedState)
				j["page_scoped_state"] = true;
			return j;
		}

		// One exclusive host context. A failed call can leave a menu open, and the host refuses to open another menu
		// while one is: Reset ends the context (the host closes the menu) and begins a new one.
		struct Session
		{
			Host&          host{ Host::Get() };
			MCMHostContext context{};
			bool           restore{};
			std::uint32_t  timeout{ 15000 };
			std::string    error;

			Session() = default;
			Session(const Session&) = delete;
			Session& operator=(const Session&) = delete;
			// A job that throws mid-way must still give the context back: an open one keeps the host busy, and with
			// restore the game paused, until the session ends.
			~Session() { End(true); }

			bool Begin()
			{
				// The player in a menu, or another client (MCM Memory), may hold the host: wait up to 60 s.
				for (int attempt = 0; attempt < 120; ++attempt) {
					const auto r = host.Begin(kOwner, restore, context);
					if (r == MCM_HOST_OK)
						return true;
					if (r != MCM_HOST_BUSY) {
						error = std::format("begin_context: {}", ResultName(r));
						return false;
					}
					std::this_thread::sleep_for(500ms);
				}
				error = "begin_context: the host stayed busy for 60 s (an open menu or another client holds it)";
				return false;
			}

			// a_cancel: a call may still be running in the host (it timed out on our side), so cancel it first.
			void End(bool a_cancel = false)
			{
				if (context)
					host.End(context, a_cancel);
				context = 0;
			}

			bool Reset()
			{
				End(true);
				return Begin();
			}

			CallResult Call(const std::string& a_mod, const char* a_function, std::vector<MCMHostArgument> a_args = {})
			{
				const auto r = host.Call(context, a_mod, a_function, std::move(a_args), timeout);
				if (r.result == MCM_HOST_OK)
					spdlog::debug("  {} -> ok ({:.0f} ms)", a_function, r.ms);
				else
					spdlog::warn("  {} {} -> {}", a_mod, a_function, ResultName(r.result));
				return r;
			}

			MCMHostResult Read(Snapshot& a_out) { return host.Read(context, a_out); }
		};

		struct Outcome
		{
			bool lost{};   // reset the context before the next menu
			bool fatal{};  // the game session changed: stop the job
		};

		void Note(Outcome& a_outcome, MCMHostResult a_result)
		{
			a_outcome.lost |= Lost(a_result);
			a_outcome.fatal |= a_result == MCM_HOST_SESSION_INVALIDATED;
		}

		// The mods a request names (mcm id exactly, or name / script ignoring case); all of them when it names none.
		std::vector<Mod> Select(const Snapshot& a_registry, const json& a_request, json& a_result)
		{
			const auto wanted = a_request.contains("mods") ? a_request["mods"] : json::array();
			if (!wanted.is_array() || wanted.empty())
				return a_registry.mods;
			std::vector<Mod> selected;
			json             unknown = json::array();
			for (const auto& w : wanted) {
				const auto name = w.is_string() ? w.get<std::string>() : std::string{};
				const auto lower = Lower(name);
				const auto it = std::ranges::find_if(a_registry.mods, [&](const Mod& m) {
					return m.id == name || Lower(m.name) == lower || Lower(m.script) == lower;
				});
				if (it == a_registry.mods.end())
					unknown.push_back(name);
				else if (std::ranges::none_of(selected, [&](const Mod& m) { return m.id == it->id; }))
					selected.push_back(*it);
			}
			if (!unknown.empty())
				a_result["unknown_mods"] = std::move(unknown);
			return selected;
		}

		// ---------- dump ----------

		// Drives the menu as the player would: open it, show the title page and every page, open each slider / menu /
		// color / input dialog to read its range or choices (without setting anything), close it. Closing runs the
		// mod's OnConfigClose, as closing the menu by hand does.
		json DumpMod(Session& a_session, const Mod& a_mod, bool a_dialogs, Outcome& a_outcome)
		{
			auto jm = ModOf(a_mod);
			json errors = json::array();
			auto fail = [&](const std::string& a_where, MCMHostResult a_result) {
				errors.push_back(std::format("{}: {}", a_where, ResultName(a_result)));
				Note(a_outcome, a_result);
				a_outcome.lost = true;
			};

			const auto open = a_session.Call(a_mod.id, "OpenConfig");
			if (open.result != MCM_HOST_OK) {
				fail("OpenConfig", open.result);
				jm["status"] = "failed";
				jm["errors"] = std::move(errors);
				return jm;
			}
			Snapshot navigation;
			std::vector<std::pair<std::string, std::int32_t>> visit{ { "", -1 } };
			if (const auto r = a_session.Read(navigation); r != MCM_HOST_OK)
				fail("read pages", r);
			else if (const auto* menu = navigation.Open())
				for (const auto& page : menu->pages)
					if (page.index >= 0)
						visit.emplace_back(page.name, page.index);

			json pages = json::array();
			for (const auto& [name, index] : visit) {
				if (a_outcome.lost)
					break;
				json jp;
				jp["name"] = name;
				jp["index"] = index;
				const auto set = a_session.Call(a_mod.id, "SetPage", { Str(name), Int(index) });
				if (set.result != MCM_HOST_OK) {
					fail(std::format("SetPage '{}'", name), set.result);
					jp["status"] = std::format("SetPage: {}", ResultName(set.result));
					pages.push_back(std::move(jp));
					continue;
				}
				Snapshot snapshot;
				if (const auto r = a_session.Read(snapshot); r != MCM_HOST_OK) {
					fail(std::format("read page '{}'", name), r);
					break;
				}
				const auto* page = snapshot.Current();
				// Why this page's labels are empty, when they are: the script read could not fill them (OptionReader.h).
				if (page && !page->labelRead.empty()) {
					jp["label_read"] = page->labelRead;
					if (page->labelRead == "ok")
						jp["labels_filled"] = page->labelsFilled;
					else
						jp["label_detail"] = page->labelDetail;
					jp["labels_empty"] = page->labelsEmpty;
				}
				json        options = json::array();
				for (const auto& control : page ? page->controls : std::vector<Control>{}) {
					Control     shown = control;
					std::string dialogError;
					const auto* dialog = a_dialogs && !control.disabled ? DialogCall(control.type) : nullptr;
					if (dialog) {
						const auto d = a_session.Call(a_mod.id, dialog, { Int(control.index) });
						if (d.result != MCM_HOST_OK) {
							dialogError = ResultName(d.result);
							if (Lost(d.result))
								fail(std::format("{} {}", dialog, control.index), d.result);
						} else if (Snapshot ds; a_session.Read(ds) == MCM_HOST_OK) {
							if (const auto* dp = ds.Current())
								for (const auto& dc : dp->controls)
									if (dc.index == control.index && dc.dialogReady)
										shown = dc;
						}
					}
					auto jo = OptionOf(shown);
					if (!dialogError.empty())
						jo["dialog_error"] = dialogError;
					if (control.type == MCM_HOST_MENU && jo["value"].is_null())
						jo["value_detail"] = !a_dialogs         ? "a menu's index is read from its dialog: dump without --no-dialogs" :
						                     control.disabled   ? "a disabled menu's dialog is not opened: no index" :
						                                          "the menu's dialog gave no index";
					options.push_back(std::move(jo));
					if (a_outcome.lost)
						break;
				}
				if (!page)
					jp["status"] = "the host showed no current page after SetPage";
				jp["options"] = std::move(options);
				pages.push_back(std::move(jp));
			}
			if (!a_outcome.lost) {
				const auto close = a_session.Call(a_mod.id, "CloseConfig");
				if (close.result != MCM_HOST_OK)
					fail("CloseConfig", close.result);
			}
			jm["status"] = errors.empty() ? "ok" : "partial";
			if (!errors.empty())
				jm["errors"] = std::move(errors);
			jm["pages"] = std::move(pages);
			return jm;
		}

		json Dump(const json& a_request, json a_result, const Progress& a_progress)
		{
			Snapshot registry;
			if (const auto r = Host::Get().Read(0, registry); r != MCM_HOST_OK) {
				a_result["error"] = std::format("registry: {}", ResultName(r));
				return a_result;
			}
			const auto selected = Select(registry, a_request, a_result);
			const bool dialogs = a_request.value("dialogs", true);
			a_result["dialogs"] = dialogs;
			Session session;
			session.timeout = TimeoutOf(a_request);
			if (!session.Begin()) {
				a_result["error"] = session.error;
				return a_result;
			}
			json mods = json::array();
			for (const auto& mod : selected) {
				spdlog::info("dump {} ({})", mod.name, mod.id);
				// A full dump runs for minutes: status.json names the menu it is on, Concord shows it.
				if (a_progress)
					a_progress(std::format("dump {}/{} {}", mods.size() + 1, selected.size(), mod.name));
				Outcome    outcome;
				const auto started = std::chrono::steady_clock::now();
				mods.push_back(DumpMod(session, mod, dialogs, outcome));
				mods.back()["ms"] = std::llround(std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - started).count());
				if (outcome.fatal) {
					a_result["error"] = "the game session changed (a save was loaded): dump stopped";
					break;
				}
				if (outcome.lost && !session.Reset()) {
					a_result["error"] = session.error;
					break;
				}
			}
			session.End();
			a_result["mods"] = std::move(mods);
			return a_result;
		}

		// ---------- apply ----------

		struct Change
		{
			json         raw;
			std::string  mod;  // mcm id
			std::string  page;
			std::string  settingID;
			std::string  state;
			std::string  label;
			std::string  type;
			std::int32_t nth{};
			std::int32_t index{ -1 };
			json         value;
		};

		std::optional<Change> ParseChange(const json& a_raw, std::string& a_error)
		{
			if (!a_raw.is_object() || !a_raw.contains("mcm_id") || !a_raw.contains("value")) {
				a_error = "a change needs mcm_id, page, option and value";
				return std::nullopt;
			}
			Change change;
			// value() throws on a field of another type (or an option that is not an object): that one change is a
			// bad_request, not the whole apply.
			try {
				change.raw = a_raw;
				change.mod = a_raw.value("mcm_id", std::string{});
				change.page = a_raw.value("page", std::string{});
				change.value = a_raw["value"];
				const auto option = a_raw.contains("option") ? a_raw["option"] : json::object();
				change.settingID = option.value("setting_id", std::string{});
				change.state = option.value("state", std::string{});
				change.label = option.value("label", std::string{});
				change.type = option.value("type", std::string{});
				change.nth = option.value("nth", 0);
				change.index = option.value("index", -1);
			} catch (const std::exception& e) {
				a_error = std::format("a field has the wrong type: {}", e.what());
				return std::nullopt;
			}
			// No index+type route: an index names a slot, not an option, and an option with no label after the script read
			// cannot be told from another of its type there.
			if (change.settingID.empty() && change.state.empty() && change.label.empty()) {
				a_error = "a change's option needs setting_id, state or label: dump the menu again (labels now come from "
				          "the script read) and make the change from the new dump";
				return std::nullopt;
			}
			return change;
		}

		// The control a change means, by the most stable identity first: an explicit setting id (MCM Helper), a state
		// option's state, then the label (with the dump's index, or the nth control of that label and type). ParseChange
		// refuses a change without any of them.
		const Control* Find(const Page& a_page, const Change& a_change, std::string& a_how)
		{
			const auto typeOK = [&](const Control& c) { return a_change.type.empty() || a_change.type == TypeName(c.type); };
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
			if (!a_change.settingID.empty())
				if (const auto* c = unique([&](const Control& c) { return c.settingID == a_change.settingID; }, "setting_id"))
					return c;
			if (!a_change.state.empty())
				if (const auto* c = unique([&](const Control& c) { return c.state == a_change.state; }, "state"))
					return c;
			if (a_change.label.empty())
				return nullptr;
			std::vector<const Control*> same;
			for (const auto& c : a_page.controls)
				if (typeOK(c) && c.label == a_change.label)
					same.push_back(&c);
			for (const auto* c : same)
				if (c->index == a_change.index) {
					a_how = "label+index";
					return c;
				}
			if (a_change.nth >= 0 && a_change.nth < static_cast<std::int32_t>(same.size())) {
				a_how = same.size() == 1 ? "label" : "label+nth";
				return same[static_cast<std::size_t>(a_change.nth)];
			}
			return nullptr;
		}

		// The control as the host shows it after a dialog request: only then does it carry range / choices.
		std::optional<Control> WithDialog(Session& a_session, const Change& a_change, std::int32_t a_index, const char* a_call,
			json& a_out, Outcome& a_outcome)
		{
			const auto d = a_session.Call(a_change.mod, a_call, { Int(a_index) });
			if (d.result != MCM_HOST_OK) {
				Note(a_outcome, d.result);
				a_out["status"] = "failed";
				a_out["detail"] = std::format("{}: {}", a_call, ResultName(d.result));
				return std::nullopt;
			}
			Snapshot snapshot;
			if (const auto r = a_session.Read(snapshot); r != MCM_HOST_OK) {
				Note(a_outcome, r);
				a_out["status"] = "failed";
				a_out["detail"] = std::format("read after {}: {}", a_call, ResultName(r));
				return std::nullopt;
			}
			if (const auto* page = snapshot.Current())
				for (const auto& c : page->controls)
					if (c.index == a_index && c.dialogReady)
						return c;
			a_out["status"] = "failed";
			a_out["detail"] = std::format("{} gave no dialog data", a_call);
			return std::nullopt;
		}

		std::optional<std::int32_t> ColorOf(const json& a_value)
		{
			if (a_value.is_number_integer())
				return a_value.get<std::int32_t>();
			if (a_value.is_string()) {
				auto text = a_value.get<std::string>();
				if (text.starts_with("0x") || text.starts_with("0X"))
					text = text.substr(2);
				else if (text.starts_with("#"))
					text = text.substr(1);
				try {
					return static_cast<std::int32_t>(std::stoul(text, nullptr, 16));
				} catch (...) {
				}
			}
			return std::nullopt;
		}

		// One change, on the page the host has open. Clicks only through the option's own handler; never presses a
		// text option (a button or a cycler); every confirmation box is declined.
		void ApplyOne(Session& a_session, const Change& a_change, bool a_dryRun, json& a_out, Outcome& a_outcome)
		{
			Snapshot snapshot;
			if (const auto r = a_session.Read(snapshot); r != MCM_HOST_OK) {
				Note(a_outcome, r);
				a_out["status"] = "failed";
				a_out["detail"] = std::format("read page: {}", ResultName(r));
				return;
			}
			const auto* page = snapshot.Current();
			if (page) {
				if (auto wrong = WrongPage(*page, a_change.page); !wrong.empty()) {
					a_out["status"] = "wrong_page";
					a_out["detail"] = std::move(wrong);
					return;
				}
			}
			std::string how;
			const auto* found = page ? Find(*page, a_change, how) : nullptr;
			if (!found) {
				a_out["status"] = "not_found";
				return;
			}
			const auto control = *found;
			const auto want = a_change.value;
			a_out["matched_by"] = how;
			a_out["index"] = control.index;
			a_out["type"] = TypeName(control.type);
			a_out["before"] = ValueOf(control);
			if (control.disabled) {
				a_out["status"] = "disabled";
				return;
			}
			const auto bad = [&](std::string a_detail) {
				a_out["status"] = "bad_value";
				a_out["detail"] = std::move(a_detail);
			};

			const char*                  setter{};
			std::vector<MCMHostArgument> args;
			std::string                  text;  // keeps a string argument alive until the call returns
			std::function<bool(const Control&)> verify;
			switch (control.type) {
			case MCM_HOST_TEXT:
				a_out["status"] = "skipped_text";
				a_out["detail"] = "a text option is a button or a cycler: never pressed";
				return;
			case MCM_HOST_TOGGLE:
				{
					if (!want.is_boolean() && !want.is_number())
						return bad("a toggle takes true / false");
					const bool on = want.is_boolean() ? want.get<bool>() : want.get<double>() != 0;
					if ((control.integer != 0) == on) {
						a_out["status"] = "unchanged";
						return;
					}
					setter = "SelectOption";
					args = { Int(control.index) };
					verify = [on](const Control& c) { return (c.integer != 0) == on; };
					break;
				}
			case MCM_HOST_SLIDER:
				{
					if (!want.is_number())
						return bad("a slider takes a number");
					const auto dialog = WithDialog(a_session, a_change, control.index, "RequestSliderDialogData", a_out, a_outcome);
					if (!dialog)
						return;
					const double v = want.get<double>();
					const double min = dialog->numbers[2], max = dialog->numbers[3];
					const double eps = 1e-4 * std::max(1.0, std::abs(v));
					a_out["range"] = { min, max };
					if (v < min - eps || v > max + eps) {
						a_out["status"] = "out_of_range";
						return;
					}
					if (const auto now = Number(control); now && std::abs(*now - v) <= eps) {
						a_out["status"] = "unchanged";
						return;
					}
					setter = "SetSliderValue";
					args = { Float(static_cast<float>(v)) };
					verify = [v, eps](const Control& c) { const auto n = Number(c); return n && std::abs(*n - v) <= eps; };
					break;
				}
			case MCM_HOST_MENU:
				{
					const auto dialog = WithDialog(a_session, a_change, control.index, "RequestMenuDialogData", a_out, a_outcome);
					if (!dialog)
						return;
					const auto&  items = dialog->menuItems;
					std::int32_t target = -1;
					if (want.is_number_integer())
						target = want.get<std::int32_t>();
					else if (want.is_string()) {
						const auto name = want.get<std::string>();
						for (std::size_t i = 0; i < items.size() && target < 0; ++i)
							if (items[i] == name)
								target = static_cast<std::int32_t>(i);
						for (std::size_t i = 0; i < items.size() && target < 0; ++i)
							if (Lower(items[i]) == Lower(name))
								target = static_cast<std::int32_t>(i);
					}
					if (target < 0 || target >= static_cast<std::int32_t>(items.size())) {
						a_out["items"] = items;
						return bad("a menu takes one of its items (text or index)");
					}
					a_out["want_index"] = target;
					if (dialog->menuIndex >= 0)
						a_out["before"] = dialog->menuIndex;
					if (dialog->menuIndex == target) {
						a_out["status"] = "unchanged";
						return;
					}
					setter = "SetMenuIndex";
					args = { Int(target) };
					verify = [item = items[static_cast<std::size_t>(target)]](const Control& c) { return c.text == item; };
					break;
				}
			case MCM_HOST_COLOR:
				{
					const auto color = ColorOf(want);
					if (!color)
						return bad("a color takes 0xRRGGBB or an integer");
					if (control.valueType == MCM_HOST_INTEGER && control.integer == *color) {
						a_out["status"] = "unchanged";
						return;
					}
					if (!WithDialog(a_session, a_change, control.index, "RequestColorDialogData", a_out, a_outcome))
						return;
					setter = "SetColorValue";
					args = { Int(*color) };
					verify = [color = *color](const Control& c) { return c.integer == color; };
					break;
				}
			case MCM_HOST_INPUT:
				{
					if (!want.is_string())
						return bad("an input option takes text");
					text = want.get<std::string>();
					if (control.text == text) {
						a_out["status"] = "unchanged";
						return;
					}
					if (!WithDialog(a_session, a_change, control.index, "RequestInputDialogData", a_out, a_outcome))
						return;
					setter = "SetInputText";
					args = { Str(text) };
					verify = [text](const Control& c) { return c.text == text; };
					break;
				}
			case MCM_HOST_KEYMAP:
				{
					if (!want.is_number_integer() || want.get<std::int32_t>() < 0)
						return bad("a keymap takes a key code (unbinding stays manual)");
					const auto code = want.get<std::int32_t>();
					if (control.integer == code) {
						a_out["status"] = "unchanged";
						return;
					}
					setter = "RemapKey";
					text.clear();  // no conflict control / name: Concord checks key clashes before it asks
					args = { Int(control.index), Int(code), Str(text), Str(text) };
					verify = [code](const Control& c) { return c.integer == code; };
					break;
				}
			default:
				a_out["status"] = "skipped_unknown_type";
				return;
			}

			if (a_dryRun) {
				a_out["status"] = "would_set";
				return;
			}
			const auto set = a_session.Call(a_change.mod, setter, std::move(args));
			if (set.result != MCM_HOST_OK) {
				Note(a_outcome, set.result);
				a_out["status"] = "failed";
				a_out["detail"] = std::format("{}: {}", setter, ResultName(set.result));
				// MCM Bridge pauses the game before every write (its "Pause during setting changes") and refuses the
				// write when the pause is not on within 2 s.
				if (set.result == MCM_HOST_UNAVAILABLE || set.result == MCM_HOST_BUSY)
					a_out["detail"] = std::format("{}: {} - MCM Bridge did not get the game paused for the write (its pause "
												  "menu must be able to open: game window running, no loading screen)",
						setter, ResultName(set.result));
				return;
			}
			if (set.declined) {
				a_out["status"] = "declined";
				a_out["detail"] = "the mod asked for a confirmation; it was declined";
				return;
			}
			Snapshot after;
			if (const auto r = a_session.Read(after); r != MCM_HOST_OK) {
				Note(a_outcome, r);
				a_out["status"] = "set_unverified";
				a_out["detail"] = std::format("read after set: {}", ResultName(r));
				return;
			}
			std::string again;
			const auto* now = after.Current() ? Find(*after.Current(), a_change, again) : nullptr;
			// A menu reads its index back as the dump does: its dialog requested again (the shown text is often no item's
			// text, and MCM Bridge may give none: SkyUI's icon theme came back set_unverified though it landed, 20 Dec).
			if (control.type == MCM_HOST_MENU) {
				const auto target = a_out["want_index"].get<std::int32_t>();
				std::string item;
				std::optional<Control> dialog;
				if (now) {
					json readBack;
					dialog = WithDialog(a_session, a_change, now->index, "RequestMenuDialogData", readBack, a_outcome);
					if (dialog && static_cast<std::size_t>(target) < dialog->menuItems.size())
						item = dialog->menuItems[static_cast<std::size_t>(target)];
					else if (!dialog)
						a_out["detail"] = readBack.value("detail", "");
				}
				const auto check = MenuReadBack(dialog ? &*dialog : nullptr, now, target, item);
				a_out["after"] = dialog && dialog->menuIndex >= 0 ? json(dialog->menuIndex) : json(nullptr);
				if (!item.empty())
					a_out["after_text"] = item;
				if (std::string_view(check) == "set") {
					a_out["status"] = "set";
					a_out.erase("detail");
					return;
				}
				a_out["status"] = "set_unverified";
				if (!now)
					a_out["detail"] = "the option is gone from the page after the change (the page was rebuilt)";
				else if (std::string_view(check) == "differs")
					a_out["detail"] = std::format("the menu's dialog reads index {} after the change, not {}", dialog->menuIndex, target);
				else if (!a_out.contains("detail"))
					a_out["detail"] = "the menu's dialog gave no index after the change";
				return;
			}
			if (!now) {
				a_out["status"] = "set_unverified";
				a_out["detail"] = "the option is gone from the page after the change (the page was rebuilt)";
				return;
			}
			a_out["after"] = ValueOf(*now);
			a_out["status"] = verify(*now) ? "set" : "set_unverified";
		}

		json Apply(const json& a_request, json a_result)
		{
			// A real apply must say so: dry_run defaults to true.
			const bool dryRun = a_request.value("dry_run", true);
			a_result["dry_run"] = dryRun;
			const auto raw = a_request.contains("changes") ? a_request["changes"] : json::array();
			std::vector<Change> changes;
			json                results = json::array();
			for (const auto& r : raw) {
				std::string error;
				if (auto change = ParseChange(r, error))
					changes.push_back(std::move(*change));
				else
					results.push_back({ { "change", r }, { "status", "bad_request" }, { "detail", error } });
			}
			Snapshot registry;
			if (const auto r = Host::Get().Read(0, registry); r != MCM_HOST_OK) {
				a_result["error"] = std::format("registry: {}", ResultName(r));
				return a_result;
			}
			// Group by menu, then by page, both in the order the request first names them.
			std::vector<std::string> mods;
			for (const auto& c : changes)
				if (std::ranges::find(mods, c.mod) == mods.end())
					mods.push_back(c.mod);

			Session session;
			session.restore = !dryRun;  // the host pauses the game while it writes
			session.timeout = TimeoutOf(a_request);
			if (!changes.empty() && !session.Begin()) {
				a_result["error"] = session.error;
				return a_result;
			}
			bool stop{};
			for (const auto& modID : mods) {
				std::vector<const Change*> mine;
				for (const auto& c : changes)
					if (c.mod == modID)
						mine.push_back(&c);
				const auto record = [&](const Change& a_change, json a_out) {
					a_out["change"] = a_change.raw;
					results.push_back(std::move(a_out));
				};
				if (stop) {
					for (const auto* c : mine)
						record(*c, { { "status", "not_run" } });
					continue;
				}
				if (std::ranges::none_of(registry.mods, [&](const Mod& m) { return m.id == modID; })) {
					for (const auto* c : mine)
						record(*c, { { "status", "unknown_mod" } });
					continue;
				}
				spdlog::info("apply {} change(s) to {}{}", mine.size(), modID, dryRun ? " (dry run)" : "");
				Outcome    outcome;
				const auto open = session.Call(modID, "OpenConfig");
				Snapshot   navigation;
				if (open.result != MCM_HOST_OK || session.Read(navigation) != MCM_HOST_OK) {
					Note(outcome, open.result);
					outcome.lost = true;
					for (const auto* c : mine)
						record(*c, { { "status", "failed" }, { "detail", std::format("OpenConfig: {}", ResultName(open.result)) } });
				} else {
					std::vector<std::string> pageOrder;
					for (const auto* c : mine)
						if (std::ranges::find(pageOrder, c->page) == pageOrder.end())
							pageOrder.push_back(c->page);
					for (const auto& pageName : pageOrder) {
						std::int32_t index = -1;
						bool         known = pageName.empty();
						if (const auto* menu = navigation.Open())
							for (const auto& p : menu->pages)
								if (!known && p.index >= 0 && p.name == pageName) {
									index = p.index;
									known = true;
								}
						for (const auto* c : mine) {
							if (c->page != pageName)
								continue;
							json out;
							if (outcome.lost)
								out["status"] = "not_run";
							else if (!known)
								out["status"] = "page_not_found";
							else {
								// SetPage before every change: a change may rebuild the page or switch it.
								const auto set = session.Call(modID, "SetPage", { Str(pageName), Int(index) });
								if (set.result != MCM_HOST_OK) {
									Note(outcome, set.result);
									out["status"] = "failed";
									out["detail"] = std::format("SetPage: {}", ResultName(set.result));
								} else
									ApplyOne(session, *c, dryRun, out, outcome);
							}
							record(*c, std::move(out));
						}
					}
					if (!outcome.lost) {
						const auto close = session.Call(modID, "CloseConfig");
						Note(outcome, close.result);
						if (close.result != MCM_HOST_OK)
							a_result["warnings"].push_back(std::format("{} CloseConfig: {}", modID, ResultName(close.result)));
					}
				}
				if (outcome.fatal) {
					a_result["error"] = "the game session changed (a save was loaded): apply stopped";
					stop = true;
				} else if (outcome.lost && !session.Reset()) {
					a_result["error"] = session.error;
					stop = true;
				}
			}
			session.End();
			json summary = json::object();
			for (const auto& r : results) {
				const auto status = r.value("status", std::string{ "?" });
				summary[status] = summary.value(status, 0) + 1;
			}
			a_result["summary"] = std::move(summary);
			a_result["changes"] = std::move(results);
			return a_result;
		}

		json Status(json a_result)
		{
			Snapshot registry;
			if (const auto r = Host::Get().Read(0, registry); r != MCM_HOST_OK) {
				a_result["error"] = std::format("registry: {}", ResultName(r));
				return a_result;
			}
			a_result["session"] = registry.session;
			json mods = json::array();
			for (const auto& mod : registry.mods)
				mods.push_back(ModOf(mod));
			a_result["mods"] = std::move(mods);
			return a_result;
		}
	}

	std::string Now()
	{
		return std::format("{:%Y-%m-%dT%H:%M:%SZ}", std::chrono::floor<std::chrono::seconds>(std::chrono::system_clock::now()));
	}

	json Run(const json& a_request, const std::string& a_id, const Progress& a_progress)
	{
		json result;
		result["id"] = a_id;
		result["companion"] = kVersion;
		result["source"] = std::string(kSource);
		result["started"] = Now();
		try {
			const auto action = a_request.is_object() ? a_request.value("action", std::string{}) : std::string{};
			result["action"] = action;
			auto& host = Host::Get();
			if (!a_request.is_object())
				result["error"] = "the request is not a JSON object";
			else if (!host.Loaded())
				result["error"] = "MCM Bridge is not loaded: it must be the MCM host in this profile";
			else if (!host.Ready())
				result["error"] = "MCM Bridge is not ready: load a save first";
			else if (action == "status")
				result = Status(std::move(result));
			else if (action == "dump")
				result = Dump(a_request, std::move(result), a_progress);
			else if (action == "apply")
				result = Apply(a_request, std::move(result));
			else
				result["error"] = "unknown action (status | dump | apply)";
		} catch (const std::exception& e) {
			result["error"] = std::format("exception: {}", e.what());
		}
		result["finished"] = Now();
		return result;
	}
}
