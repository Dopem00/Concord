#include "Host.h"
#include "GameTask.h"
#include "OptionReader.h"

namespace Companion
{
	namespace
	{
		std::string Text(const char* a_text) { return a_text ? a_text : ""; }

		// The completion of one accepted call. The host calls it exactly once, on the game task queue; it owns the
		// pending record from then on.
		struct Pending
		{
			std::promise<CallResult>              promise;
			std::chrono::steady_clock::time_point started{ std::chrono::steady_clock::now() };
		};

		void MCM_HOST_CALL Completed(void* a_user, MCMHostResult a_result, uint32_t a_declined)
		{
			std::unique_ptr<Pending> pending{ static_cast<Pending*>(a_user) };
			CallResult               result;
			result.result = a_result;
			result.declined = a_declined != 0;
			result.ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - pending->started).count();
			pending->promise.set_value(result);
		}

		// A DLL's file version ("1.2.0"), or "unknown" when it carries none.
		std::string FileVersion(REX::W32::HMODULE a_module)
		{
			wchar_t path[1024]{};
			if (!REX::W32::GetModuleFileNameW(a_module, path, 1024))
				return "unknown";
			std::uint32_t handle{};
			const auto    size = REX::W32::GetFileVersionInfoSizeW(path, &handle);
			if (!size)
				return "unknown";
			std::vector<std::byte> data(size);
			// VS_FIXEDFILEINFO: dwSignature, dwStrucVersion, dwFileVersionMS, dwFileVersionLS, ...
			std::uint32_t* fixed{};
			std::uint32_t  length{};
			if (!REX::W32::GetFileVersionInfoW(path, 0, size, data.data()) ||
				!REX::W32::VerQueryValueW(data.data(), L"\\", reinterpret_cast<void**>(&fixed), &length) || !fixed ||
				length < 4 * sizeof(std::uint32_t) || fixed[0] != 0xFEEF04BD)
				return "unknown";
			return VersionText(fixed[2], fixed[3]);
		}

		Snapshot Copy(const MCMHostDataView& a_view)
		{
			Snapshot snapshot;
			snapshot.session = a_view.session;
			for (std::uint32_t i = 0; a_view.mods && i < a_view.mod_count; ++i) {
				const auto& m = a_view.mods[i];
				Mod         mod;
				mod.id = Text(m.mcm_id);
				mod.name = Text(m.name);
				mod.script = Text(m.script_name);
				mod.ownerPlugin = Text(m.owner_plugin);
				mod.questFormID = m.quest_form_id;
				mod.pageScopedState = m.page_scoped_state != 0;
				mod.open = m.navigation_ready != 0;
				for (std::uint32_t j = 0; m.pages && j < m.page_count; ++j) {
					const auto& p = m.pages[j];
					Page        page;
					page.name = Text(p.name);
					page.index = p.index;
					page.current = p.controls_ready != 0;
					for (std::uint32_t k = 0; p.controls && k < p.control_count; ++k) {
						const auto& c = p.controls[k];
						Control     control;
						control.index = c.option_index;
						control.type = c.type;
						control.disabled = c.disabled != 0;
						control.hidden = c.hidden != 0;
						control.label = Text(c.label);
						control.state = Text(c.state_name);
						control.settingID = Text(c.setting_id);
						control.valueType = c.value.type;
						control.integer = c.value.integer;
						control.number = c.value.number;
						if (c.value.type == MCM_HOST_STRING)
							control.text = Text(c.value.text);
						control.dialogReady = c.dialog_ready != 0;
						std::copy(std::begin(c.dialog_numbers), std::end(c.dialog_numbers), std::begin(control.numbers));
						control.dialogText = Text(c.dialog_text);
						control.menuIndex = c.menu_index;
						control.menuDefault = c.menu_default;
						for (std::uint32_t n = 0; c.menu_items && n < c.menu_count; ++n)
							control.menuItems.push_back(Text(c.menu_items[n]));
						page.controls.push_back(std::move(control));
					}
					mod.pages.push_back(std::move(page));
				}
				snapshot.mods.push_back(std::move(mod));
			}
			return snapshot;
		}

		std::vector<std::string> Strings(const RE::BSScript::Variable* a_variable)
		{
			std::vector<std::string> out;
			if (!a_variable || !a_variable->IsArray())
				return out;
			const auto array = a_variable->GetArray();
			if (!array)
				return out;
			out.reserve(array->size());
			for (std::uint32_t i = 0; i < array->size(); ++i) {
				const auto& item = (*array)[i];
				out.emplace_back(item.IsString() ? std::string(item.GetString()) : std::string{});
			}
			return out;
		}

		// The open menu's script buffers (OptionReader.h), read on the game thread in the same task as acquire_data.
		std::optional<ScriptPage> ReadScriptPage(const Mod& a_mod)
		{
			auto* quest = RE::TESDataHandler::GetSingleton()->LookupForm<RE::TESQuest>(a_mod.questFormID & 0xFFFFFF, a_mod.ownerPlugin);
			if (!quest)
				quest = RE::TESForm::LookupByID<RE::TESQuest>(a_mod.questFormID);
			auto* vm = RE::BSScript::Internal::VirtualMachine::GetSingleton();
			if (!quest || !vm)
				return std::nullopt;
			const auto handle = vm->GetObjectHandlePolicy()->GetHandleForObject(RE::TESQuest::FORMTYPE, quest);
			RE::BSTSmartPointer<RE::BSScript::Object> object;
			if (!handle || !vm->FindBoundObject(handle, a_mod.script.c_str(), object) || !object)
				return std::nullopt;
			const auto* page = object->GetVariable("_currentPage");
			if (!page || !page->IsString())
				return std::nullopt;
			ScriptPage out;
			out.page = page->GetString();
			out.labels = Strings(object->GetVariable("_textBuf"));
			out.states = Strings(object->GetVariable("_stateOptionMap"));
			out.values = Strings(object->GetVariable("_strValueBuf"));
			if (const auto* flags = object->GetVariable("_optionFlagsBuf"); flags && flags->IsArray())
				if (const auto array = flags->GetArray())
					for (std::uint32_t i = 0; i < array->size(); ++i)
						out.flags.push_back((*array)[i].IsInt() ? (*array)[i].GetSInt() : 0);
			return out;
		}

		// Labels and states the host left empty, from the open menu's script (OptionReader.h).
		void FillFromScript(Snapshot& a_snapshot)
		{
			for (auto& mod : a_snapshot.mods) {
				if (!mod.open)
					continue;
				for (auto& page : mod.pages) {
					if (!page.current || page.controls.empty())
						continue;
					const auto script = ReadScriptPage(mod);
					ReadScriptInto(page, script ? &*script : nullptr);
					if (page.labelRead == "ok")
						spdlog::debug("{} / {}: {} labels from the script", mod.id, page.name, page.labelsFilled);
					else
						spdlog::warn("{} / {}: {}", mod.id, page.name, page.labelDetail);
					return;
				}
			}
		}

		// MCM Bridge's host API (MCMBridge_GetHost).
		class BridgeHost final : public Host
		{
		public:
			const char*         Name() const override { return "bridge"; }
			bool                Load() override;
			bool                Loaded() const override { return api != nullptr; }
			const std::string&  BridgeVersion() const override { return bridgeVersion; }
			std::optional<bool> Ready() override;
			MCMHostResult       Begin(const std::string& a_owner, bool a_restore, MCMHostContext& a_context) override;
			MCMHostResult       End(MCMHostContext a_context, bool a_cancel) override;
			CallResult          Call(MCMHostContext a_context, const std::string& a_mcmID, const char* a_function,
						 std::vector<MCMHostArgument> a_args, std::uint32_t a_timeoutMs) override;
			MCMHostResult       Read(MCMHostContext a_context, Snapshot& a_out) override;

		private:
			const MCMBridgeHost* api{};
			std::string          bridgeVersion;
		};
	}

	const char* ResultName(MCMHostResult a_result)
	{
		switch (a_result) {
		case MCM_HOST_OK:
			return "ok";
		case MCM_HOST_BUSY:
			return "busy";
		case MCM_HOST_UNAVAILABLE:
			return "unavailable";
		case MCM_HOST_INVALID_ARGUMENT:
			return "invalid argument";
		case MCM_HOST_DISPATCH_FAILED:
			return "dispatch failed";
		case MCM_HOST_CANCELLED:
			return "cancelled";
		case MCM_HOST_TIMED_OUT:
			return "timed out";
		case MCM_HOST_SESSION_INVALIDATED:
			return "session invalidated";
		case MCM_HOST_INVALID_DATA:
			return "invalid data";
		default:
			return "unknown";
		}
	}

	const char* TypeName(std::uint32_t a_type) { return TypeText(a_type); }

	const Mod* Snapshot::Open() const
	{
		for (const auto& mod : mods)
			if (mod.open)
				return &mod;
		return nullptr;
	}

	const Page* Snapshot::Current() const
	{
		if (const auto* mod = Open())
			for (const auto& page : mod->pages)
				if (page.current)
					return &page;
		return nullptr;
	}

	MCMHostArgument Int(std::int32_t a_value) { return { MCM_HOST_INTEGER, a_value, 0.0f, nullptr }; }
	MCMHostArgument Float(float a_value) { return { MCM_HOST_FLOAT, 0, a_value, nullptr }; }
	MCMHostArgument Str(const std::string& a_value) { return { MCM_HOST_STRING, 0, 0.0f, a_value.c_str() }; }

	Host* Host::active{ &Host::Bridge() };

	Host& Host::Bridge()
	{
		static BridgeHost host;
		return host;
	}

	bool BridgeHost::Load()
	{
		if (api)
			return true;
		const auto module = REX::W32::GetModuleHandleW(L"MCMBridge.dll");
		const auto get = module ? reinterpret_cast<MCMBridgeGetHost>(REX::W32::GetProcAddress(module, "MCMBridge_GetHost")) : nullptr;
		const auto* host = get ? get() : nullptr;
		// The struct carries no version field: every entry must at least be there, and the DLL's file version says which
		// build it is (Concord refuses a write on a Bridge the companion was not tested on, C19).
		if (host && host->is_ready && host->begin_context && host->invoke && host->cancel_context && host->end_context &&
			host->acquire_data && host->release_data)
			api = host;
		if (module)
			bridgeVersion = FileVersion(module);
		return api != nullptr;
	}

	std::optional<bool> BridgeHost::Ready()
	{
		if (!api)
			return false;
		// nullopt: the game did not run the task within kGameWait (a loading screen) - no answer about the save (C20)
		return OnGame<bool>([api = api] { return api->is_ready() != 0; });
	}

	MCMHostResult BridgeHost::Begin(const std::string& a_owner, bool a_restore, MCMHostContext& a_context)
	{
		a_context = 0;
		if (!api)
			return MCM_HOST_UNAVAILABLE;
		// Not OnGame: a context begun after the worker gave up waiting would stay open with nobody to end it (the host
		// busy, and with restore the game paused). Whichever side comes second sees the other's mark.
		struct Handoff
		{
			std::mutex     lock;
			bool           gaveUp{};
			bool           done{};
			MCMHostResult  result{ MCM_HOST_UNAVAILABLE };
			MCMHostContext context{};
		};
		auto handoff = std::make_shared<Handoff>();
		auto promise = std::make_shared<std::promise<void>>();
		auto future = promise->get_future();
		SKSE::GetTaskInterface()->AddTask([api = api, owner = a_owner, a_restore, handoff, promise] {
			MCMHostContext context{};
			const auto     r = api->begin_context(owner.c_str(), a_restore ? 1U : 0U, &context);
			std::scoped_lock guard{ handoff->lock };
			if (handoff->gaveUp) {
				if (r == MCM_HOST_OK && context)
					api->end_context(context);
				return;
			}
			handoff->done = true;
			handoff->result = r;
			handoff->context = context;
			promise->set_value();
		});
		future.wait_for(kGameWait);
		std::scoped_lock guard{ handoff->lock };
		if (!handoff->done) {
			handoff->gaveUp = true;
			return MCM_HOST_TIMED_OUT;  // the game did not run the task in time, not "unavailable" (C20)
		}
		a_context = handoff->context;
		return handoff->result;
	}

	MCMHostResult BridgeHost::End(MCMHostContext a_context, bool a_cancel)
	{
		if (!api || !a_context)
			return MCM_HOST_UNAVAILABLE;
		// With a_cancel, cancel_context first (a call that timed out may still be running in the host), then
		// end_context. A context left open keeps the host busy and, with restore, the game paused.
		const auto r = OnGame<MCMHostResult>([api = api, a_context, a_cancel] {
			if (a_cancel)
				api->cancel_context(a_context);
			return api->end_context(a_context);
		}).value_or(MCM_HOST_UNAVAILABLE);
		if (r != MCM_HOST_OK)
			spdlog::warn("end_context: {}", ResultName(r));
		return r;
	}

	CallResult BridgeHost::Call(MCMHostContext a_context, const std::string& a_mcmID, const char* a_function,
		std::vector<MCMHostArgument> a_args, std::uint32_t a_timeoutMs)
	{
		if (!api)
			return {};
		// The task carries its own copies: it may still be running when this function gives up waiting.
		std::vector<std::string> texts;
		for (const auto& arg : a_args)
			texts.emplace_back(arg.type == MCM_HOST_STRING && arg.text ? arg.text : "");
		std::future<CallResult> done;
		// invoke answers BUSY while the host cannot start the call yet: with restore, a setter waits until the engine
		// pause it asked for is on (MCM Bridge gives that up to 2 s, then answers UNAVAILABLE), and any call waits
		// while the previous one's callback drains. A rejected call never ran: submit it again, for up to 10 s.
		for (int attempt = 0;; ++attempt) {
			auto* pending = new Pending;
			done = pending->promise.get_future();
			// Whichever side is first decides: a call withdrawn before the game took it never runs. Without this a setter
			// queued behind a loading screen would land minutes later, on a job that already said it timed out.
			auto claimed = std::make_shared<std::atomic_bool>(false);
			const auto submitted = OnGame<MCMHostResult>(
				[api = api, a_context, id = a_mcmID, function = std::string(a_function), args = a_args, texts, a_timeoutMs,
					pending, claimed]() mutable -> MCMHostResult {
					if (claimed->exchange(true)) {
						delete pending;
						return MCM_HOST_CANCELLED;
					}
					for (std::size_t i = 0; i < args.size(); ++i)
						if (args[i].type == MCM_HOST_STRING)
							args[i].text = texts[i].c_str();
					const MCMHostCall call{ id.c_str(), function.c_str(), args.empty() ? nullptr : args.data(),
						static_cast<std::uint32_t>(args.size()), a_timeoutMs, 0 };
					const auto r = api->invoke(a_context, &call, Completed, pending);
					if (r != MCM_HOST_OK)
						delete pending;  // a rejected call never completes
					return r;
				});
			if (!submitted) {
				CallResult result;
				result.result = MCM_HOST_TIMED_OUT;
				result.neverRan = !claimed->exchange(true);
				return result;
			}
			if (*submitted == MCM_HOST_OK)
				break;
			if (*submitted != MCM_HOST_BUSY || attempt >= 200) {
				CallResult result;
				result.result = *submitted;
				return result;
			}
			if (attempt == 0)
				spdlog::debug("  {} busy: submitting again until the host takes it", a_function);
			std::this_thread::sleep_for(50ms);
		}
		// The host times the call out itself; wait a little longer than that for its completion.
		if (done.wait_for(std::chrono::milliseconds(a_timeoutMs) + 15s) != std::future_status::ready) {
			CallResult result;
			result.result = MCM_HOST_TIMED_OUT;
			return result;
		}
		return done.get();
	}

	MCMHostResult BridgeHost::Read(MCMHostContext a_context, Snapshot& a_out)
	{
		if (!api)
			return MCM_HOST_UNAVAILABLE;
		// Right after a completion the host may still be finishing the callback: BUSY. Retry for up to 10 s.
		for (int attempt = 0; attempt < 200; ++attempt) {
			auto result = OnGame<std::pair<MCMHostResult, Snapshot>>([api = api, a_context] {
				MCMHostData*    data{};
				MCMHostDataView view{};
				Snapshot        snapshot;
				const auto      r = api->acquire_data(a_context, &data, &view);
				if (r == MCM_HOST_OK) {
					try {
						snapshot = Copy(view);
					} catch (...) {
						api->release_data(data);
						throw;
					}
					api->release_data(data);
					FillFromScript(snapshot);
				}
				return std::pair{ r, std::move(snapshot) };
			});
			if (!result)
				return MCM_HOST_TIMED_OUT;  // the game did not run the task in time, not "unavailable"
			if (result->first != MCM_HOST_BUSY) {
				if (result->first == MCM_HOST_OK)
					a_out = std::move(result->second);
				return result->first;
			}
			std::this_thread::sleep_for(50ms);
		}
		return MCM_HOST_BUSY;
	}
}
