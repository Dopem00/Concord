#include "GameTask.h"
#include "OwnMenu.h"

#include <map>
#include <set>

// The companion as its own menu host, without MCM Bridge: it calls the public functions of SkyUI's menu script
// (SKI_ConfigBase), as the SkyUI window does on a click, and reads the script's variables after each call. Written from
// SkyUI's published script source. The window is never opened; what the script sends to it goes nowhere.
namespace Companion
{
	namespace
	{
		using Object = RE::BSScript::Object;
		using ObjectPtr = RE::BSTSmartPointer<Object>;
		using VM = RE::BSScript::Internal::VirtualMachine;

		constexpr auto kMenuScript = "SKI_ConfigBase";
		constexpr auto kPoll = 100ms;         // while a call runs: does the mod wait for an answer to its question?
		constexpr auto kFirstPoll = 300ms;    // most calls are done by then
		constexpr auto kAnswerEvery = 1000ms;  // the script looks every 0.1 s; a second question gets its own answer

		std::string TextOf(const RE::BSScript::Variable* a_variable)
		{
			return a_variable && a_variable->IsString() ? std::string(a_variable->GetString()) : std::string{};
		}

		template <class T, class F>
		std::vector<T> ListOf(const RE::BSScript::Variable* a_variable, F a_item)
		{
			std::vector<T> out;
			const auto     array = a_variable && a_variable->IsArray() ? a_variable->GetArray() : nullptr;
			if (!array)
				return out;
			out.reserve(array->size());
			for (std::uint32_t i = 0; i < array->size(); ++i)
				out.push_back(a_item((*array)[i]));
			return out;
		}

		std::vector<std::string> Texts(const RE::BSScript::Variable* a_variable)
		{
			return ListOf<std::string>(a_variable, [](const RE::BSScript::Variable& v) { return TextOf(&v); });
		}

		std::vector<std::int32_t> Ints(const RE::BSScript::Variable* a_variable)
		{
			return ListOf<std::int32_t>(a_variable, [](const RE::BSScript::Variable& v) { return v.IsInt() ? v.GetSInt() : 0; });
		}

		std::vector<float> Floats(const RE::BSScript::Variable* a_variable)
		{
			return ListOf<float>(a_variable, [](const RE::BSScript::Variable& v) { return v.IsFloat() ? v.GetFloat() : 0.0f; });
		}

		const RE::BSScript::Variable* PropertyOf(const Object& a_object, const char* a_name)
		{
			if (const auto* value = a_object.GetProperty(a_name))
				return value;
			return a_object.GetVariable(std::format("::{}_var", a_name));  // an auto property's own variable
		}

		bool IsMenuScript(const Object& a_object)
		{
			for (const auto* type = a_object.GetTypeInfo(); type; type = type->GetParent())
				if (Own::SameName(type->GetName(), kMenuScript))
					return true;
			return false;
		}

		bool Flag(const Object& a_object, const char* a_name)
		{
			const auto* value = a_object.GetVariable(a_name);
			return value && value->IsBool() && value->GetBool();
		}

		bool JournalOpen()
		{
			auto* ui = RE::UI::GetSingleton();
			return ui && ui->IsMenuOpen(RE::JournalMenu::MENU_NAME);
		}

		Own::RawMenu RawOf(const Object& a_object)
		{
			Own::RawMenu raw;
			raw.pages = Texts(PropertyOf(a_object, "Pages"));
			raw.page = TextOf(a_object.GetVariable("_currentPage"));
			if (const auto* number = a_object.GetVariable("_currentPageNum"); number && number->IsInt())
				raw.pageNum = number->GetSInt();
			raw.flags = Ints(a_object.GetVariable("_optionFlagsBuf"));
			raw.labels = Texts(a_object.GetVariable("_textBuf"));
			raw.texts = Texts(a_object.GetVariable("_strValueBuf"));
			raw.numbers = Floats(a_object.GetVariable("_numValueBuf"));
			raw.states = Texts(a_object.GetVariable("_stateOptionMap"));
			if (const auto* active = a_object.GetVariable("_activeOption"); active && active->IsInt())
				raw.activeOption = active->GetSInt();
			const auto slider = Floats(a_object.GetVariable("_sliderParams"));
			std::copy_n(slider.begin(), std::min(slider.size(), raw.slider.size()), raw.slider.begin());
			const auto menu = Ints(a_object.GetVariable("_menuParams"));
			std::copy_n(menu.begin(), std::min(menu.size(), raw.menu.size()), raw.menu.begin());
			const auto color = Ints(a_object.GetVariable("_colorParams"));
			std::copy_n(color.begin(), std::min(color.size(), raw.color.size()), raw.color.begin());
			raw.input = TextOf(a_object.GetVariable("_inputStartText"));  // newer SkyUI only
			return raw;
		}

		// A call's arguments, given to the script engine while it starts the call.
		class Arguments final : public RE::BSScript::IFunctionArguments
		{
		public:
			Arguments(const std::vector<MCMHostArgument>& a_args, const std::vector<std::string>& a_texts) :
				args(a_args), texts(a_texts)
			{}

			bool operator()(RE::BSScrapArray<RE::BSScript::Variable>& a_dst) const override
			{
				a_dst.resize(static_cast<std::uint32_t>(args.size()));
				for (std::uint32_t i = 0; i < a_dst.size(); ++i) {
					if (args[i].type == MCM_HOST_INTEGER)
						a_dst[i].SetSInt(args[i].integer);
					else if (args[i].type == MCM_HOST_FLOAT)
						a_dst[i].SetFloat(args[i].number);
					else
						a_dst[i].SetString(texts[i]);
				}
				return true;
			}

		private:
			const std::vector<MCMHostArgument>& args;
			const std::vector<std::string>&     texts;
		};

		// Told once when the script function returned. Dropped without that (a save load clears the engine's calls), it
		// says so: nobody waits for a call that is gone.
		class Returned final : public RE::BSScript::IStackCallbackFunctor
		{
		public:
			explicit Returned(std::shared_ptr<std::promise<MCMHostResult>> a_promise) :
				promise(std::move(a_promise))
			{}
			~Returned() override { Tell(MCM_HOST_DISPATCH_FAILED); }

			void operator()(RE::BSScript::Variable) override { Tell(MCM_HOST_OK); }
			void SetObject(const ObjectPtr&) override {}

		private:
			void Tell(MCMHostResult a_result)
			{
				if (!told.exchange(true))
					promise->set_value(a_result);
			}

			std::shared_ptr<std::promise<MCMHostResult>> promise;
			std::atomic_bool                             told{};
		};

		class OwnHost final : public Host
		{
		public:
			const char*         Name() const override { return "own"; }
			bool                Load() override { return true; }
			bool                Loaded() const override { return true; }
			const std::string&  BridgeVersion() const override { return Bridge().BridgeVersion(); }
			std::optional<bool> Ready() override;
			MCMHostResult       Begin(const std::string& a_owner, bool a_restore, MCMHostContext& a_context) override;
			MCMHostResult       End(MCMHostContext a_context, bool a_cancel) override;
			CallResult          Call(MCMHostContext a_context, const std::string& a_mcmID, const char* a_function,
						 std::vector<MCMHostArgument> a_args, std::uint32_t a_timeoutMs) override;
			MCMHostResult       Read(MCMHostContext a_context, Snapshot& a_out) override;

		private:
			// A menu of this game session: where its script sits.
			struct Entry
			{
				Mod           mod;
				RE::VMHandle  handle{};
				std::string   script;
				std::uint64_t loads{};
			};

			static ObjectPtr          Find(const Entry& a_entry);
			static std::vector<Entry> Menus();

			void       Forget();
			CallResult Dispatch(const Entry& a_entry, const Own::Function& a_function, const std::vector<MCMHostArgument>& a_args,
				const Own::Asked& a_asked, std::uint32_t a_timeoutMs);
			CallResult Close(std::uint32_t a_timeoutMs);

			// Only the worker thread touches these; tasks get copies.
			std::map<std::string, Entry> menus;
			std::set<std::string>        hung;  // a call never returned: not touched again in this game session
			std::string                  open;  // the menu OpenConfig was called on and CloseConfig not yet
			std::string                  page;  // the page shown last, shown again after a change
			std::int32_t                 pageIndex{ -1 };
			Own::Asked                   asked;
			bool                         stale{};  // a change went through, but its page could not be laid out again
			MCMHostContext               context{};
			MCMHostContext               contexts{};
			std::uint64_t                seen{};  // Loads() the fields above belong to
		};

		// The menu's script object, looked up for every call: a pointer kept over a save load would be another game's.
		ObjectPtr OwnHost::Find(const Entry& a_entry)
		{
			ObjectPtr object;
			auto*     vm = VM::GetSingleton();
			if (!vm || a_entry.loads != Loads() || !vm->FindBoundObject(a_entry.handle, a_entry.script.c_str(), object))
				return nullptr;
			return object;
		}

		// Every quest's scripts that are SkyUI menus (SKI_ConfigBase is a quest script) and have been set up.
		std::vector<OwnHost::Entry> OwnHost::Menus()
		{
			std::vector<Entry> found;
			auto*              vm = VM::GetSingleton();
			auto*              data = RE::TESDataHandler::GetSingleton();
			auto*              policy = vm ? vm->GetObjectHandlePolicy() : nullptr;
			if (!policy || !data)
				return found;
			for (auto* quest : data->GetFormArray<RE::TESQuest>()) {
				if (!quest)
					continue;
				const auto handle = policy->GetHandleForObject(RE::TESQuest::FORMTYPE, quest);
				if (handle == policy->EmptyHandle())
					continue;
				std::vector<ObjectPtr> scripts;
				{
					RE::BSSpinLockGuard guard{ vm->attachedScriptsLock };
					if (const auto it = vm->attachedScripts.find(handle); it != vm->attachedScripts.end())
						for (const auto& script : it->second)
							if (auto* object = script.get())
								scripts.emplace_back(object);
				}
				for (const auto& object : scripts) {
					if (!IsMenuScript(*object) || !Flag(*object, "_initialized"))
						continue;
					Entry entry;
					entry.handle = handle;
					entry.script = object->GetTypeInfo()->GetName();
					entry.loads = Loads();
					const auto* file = quest->GetFile(0);
					entry.mod.name = TextOf(PropertyOf(*object, "ModName"));
					entry.mod.script = entry.script;
					entry.mod.ownerPlugin = file ? std::string(file->GetFilename()) : std::string{};
					entry.mod.questFormID = quest->GetFormID();
					entry.mod.id = Own::MenuID(entry.mod.ownerPlugin, quest->GetLocalFormID(), entry.script);
					found.push_back(std::move(entry));
				}
			}
			return found;
		}

		// What was open or hung belongs to the game before the last save load.
		void OwnHost::Forget()
		{
			if (seen == Loads())
				return;
			seen = Loads();
			menus.clear();
			hung.clear();
			open.clear();
			asked = {};
			stale = false;
		}

		std::optional<bool> OwnHost::Ready()
		{
			return OnGame<bool>([] {
				auto*       ui = RE::UI::GetSingleton();
				const auto* player = RE::PlayerCharacter::GetSingleton();
				return ui && player && VM::GetSingleton() && player->Is3DLoaded() && !ui->IsMenuOpen(RE::MainMenu::MENU_NAME) &&
				       !ui->IsMenuOpen(RE::LoadingMenu::MENU_NAME);
			});
		}

		// The player's journal holds the menus (the SkyUI window lives there): busy while it is open. a_restore has no
		// meaning here: the game is not paused.
		MCMHostResult OwnHost::Begin(const std::string&, bool, MCMHostContext& a_context)
		{
			a_context = 0;
			Forget();
			if (context)
				return MCM_HOST_BUSY;
			const auto journal = OnGame<bool>(JournalOpen);
			if (!journal)
				return MCM_HOST_TIMED_OUT;
			if (*journal)
				return MCM_HOST_BUSY;
			if (!open.empty())
				Close(15000);  // left open when the player opened the journal in the middle of a job
			if (!Own::MayBegin(open))
				return MCM_HOST_BUSY;
			a_context = context = ++contexts;
			return MCM_HOST_OK;
		}

		MCMHostResult OwnHost::End(MCMHostContext a_context, bool)
		{
			if (!a_context || a_context != context)
				return MCM_HOST_UNAVAILABLE;
			context = 0;
			Forget();
			if (!open.empty())
				Close(15000);
			return MCM_HOST_OK;
		}

		CallResult OwnHost::Close(std::uint32_t a_timeoutMs)
		{
			const auto it = menus.find(open);
			if (it == menus.end() || hung.contains(open)) {
				open.clear();
				return {};
			}
			const auto r = Dispatch(it->second, *Own::FindFunction("CloseConfig"), {}, {}, a_timeoutMs);
			// CANCELLED: the journal is open. The menu stays marked open, the next Begin closes it.
			if (r.result != MCM_HOST_CANCELLED)
				open.clear();
			if (r.result == MCM_HOST_TIMED_OUT && !r.neverRan)
				hung.insert(it->first);
			return r;
		}

		CallResult OwnHost::Call(MCMHostContext a_context, const std::string& a_mcmID, const char* a_function,
			std::vector<MCMHostArgument> a_args, std::uint32_t a_timeoutMs)
		{
			CallResult no;
			if (!a_context || a_context != context)
				return no;
			if (seen != Loads()) {
				no.result = MCM_HOST_SESSION_INVALIDATED;
				return no;
			}
			no.result = MCM_HOST_INVALID_ARGUMENT;
			const auto* function = Own::FindFunction(a_function);
			const auto  it = menus.find(a_mcmID);
			if (!function || it == menus.end() || !Own::ArgumentsFit(*function, a_args))
				return no;
			if (function->step == Own::Step::kOpen ? !open.empty() : open != a_mcmID)
				return no;
			if (hung.contains(a_mcmID)) {
				no.result = MCM_HOST_UNAVAILABLE;
				return no;
			}
			if (function->step == Own::Step::kClose)
				return Close(a_timeoutMs);

			if (function->step == Own::Step::kOpen)
				open = a_mcmID;
			auto r = Dispatch(it->second, *function, a_args, asked, a_timeoutMs);
			if (r.result == MCM_HOST_TIMED_OUT && !r.neverRan)
				hung.insert(a_mcmID);
			// asked is the option of the last answered request, and only until the next call of another kind.
			asked = {};
			if (r.result != MCM_HOST_OK) {
				if (function->step == Own::Step::kOpen && (r.neverRan || r.result == MCM_HOST_CANCELLED))
					open.clear();  // OpenConfig never ran
				return r;
			}
			switch (function->step) {
			case Own::Step::kOpen:
				page.clear();
				pageIndex = -1;
				stale = false;
				break;
			case Own::Step::kPage:
				page = a_args[0].text ? a_args[0].text : "";
				pageIndex = a_args[1].integer;
				stale = false;
				break;
			case Own::Step::kDialog:
				asked = { function->dialog, a_args[0].integer };
				break;
			default:
				{
					// A change shows in the window only: the mod's SetToggleOptionValue and the like never reach the
					// script's buffers. Lay the page out again, so what is read back is what the mod now holds.
					const auto again = Dispatch(it->second, *Own::FindFunction("SetPage"), { Str(page), Int(pageIndex) }, {}, a_timeoutMs);
					stale = again.result != MCM_HOST_OK;
					if (again.result == MCM_HOST_TIMED_OUT && !again.neverRan)
						hung.insert(a_mcmID);
					break;
				}
			}
			return r;
		}

		CallResult OwnHost::Dispatch(const Entry& a_entry, const Own::Function& a_function,
			const std::vector<MCMHostArgument>& a_args, const Own::Asked& a_asked, std::uint32_t a_timeoutMs)
		{
			CallResult result;
			const auto started = std::chrono::steady_clock::now();
			const auto took = [&] { return std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - started).count(); };
			// The task carries its own copies: it may still be running when this function gives up waiting.
			std::vector<std::string> texts;
			for (const auto& arg : a_args)
				texts.emplace_back(arg.type == MCM_HOST_STRING && arg.text ? arg.text : "");
			auto promise = std::make_shared<std::promise<MCMHostResult>>();
			auto returned = promise->get_future();
			// Whichever side is first decides: a call withdrawn before the game took it never runs (as in Host.cpp).
			auto       claimed = std::make_shared<std::atomic_bool>(false);
			const auto submitted = OnGame<MCMHostResult>([=, entry = a_entry, function = a_function, asked = a_asked, args = a_args]() -> MCMHostResult {
				if (claimed->exchange(true))
					return MCM_HOST_CANCELLED;
				if (entry.loads != Loads())
					return MCM_HOST_SESSION_INVALIDATED;
				if (JournalOpen())
					return MCM_HOST_CANCELLED;
				auto object = Find(entry);
				if (!object)
					return MCM_HOST_UNAVAILABLE;
				if (function.step == Own::Step::kAccept && !Own::Reaches(RawOf(*object), asked, function.dialog))
					return MCM_HOST_INVALID_ARGUMENT;
				const Arguments                                       arguments{ args, texts };
				RE::BSTSmartPointer<RE::BSScript::IStackCallbackFunctor> functor{ new Returned(promise) };
				const RE::BSFixedString                               name{ function.name };
				return VM::GetSingleton()->DispatchMethodCall(object, name, const_cast<Arguments*>(&arguments), functor) ?
				           MCM_HOST_OK :
				           MCM_HOST_DISPATCH_FAILED;
			});
			if (!submitted && !claimed->exchange(true)) {
				result.result = MCM_HOST_TIMED_OUT;
				result.neverRan = true;
				result.ms = took();
				return result;
			}
			if (submitted && *submitted != MCM_HOST_OK) {
				result.result = *submitted;
				result.ms = took();
				return result;
			}

			const auto until = std::chrono::steady_clock::now() + std::chrono::milliseconds(a_timeoutMs);
			auto       wait = std::chrono::milliseconds(kFirstPoll);
			auto       answered = std::chrono::steady_clock::time_point{};
			result.result = MCM_HOST_TIMED_OUT;
			for (;;) {
				if (returned.wait_for(wait) == std::future_status::ready) {
					result.result = returned.get();
					break;
				}
				wait = kPoll;
				const auto now = std::chrono::steady_clock::now();
				if (now >= until)
					break;
				if (a_entry.loads != Loads()) {
					result.result = MCM_HOST_SESSION_INVALIDATED;
					break;
				}
				if (now - answered < kAnswerEvery)
					continue;
				// ShowMessage waits in the script until its window says which button was pressed. There is no window: say No,
				// with the event the window would send.
				const auto declined = OnGame<bool>([entry = a_entry] {
					const auto object = JournalOpen() ? nullptr : Find(entry);
					if (!object || !Flag(*object, "_waitForMessage"))
						return false;
					SKSE::ModCallbackEvent no{ "SKICP_messageDialogClosed", "", 0.0f, nullptr };
					SKSE::GetModCallbackEventSource()->SendEvent(&no);
					return true;
				});
				if (declined && *declined) {
					result.declined = true;
					answered = std::chrono::steady_clock::now();
				}
			}
			// The engine drops a call when a save is loaded: that is the reason to give, not a failed dispatch.
			if (result.result == MCM_HOST_DISPATCH_FAILED && a_entry.loads != Loads())
				result.result = MCM_HOST_SESSION_INVALIDATED;
			result.ms = took();
			return result;
		}

		MCMHostResult OwnHost::Read(MCMHostContext a_context, Snapshot& a_out)
		{
			if (!a_context) {
				Forget();
				auto found = OnGame<std::vector<Entry>>(Menus);
				if (!found)
					return MCM_HOST_TIMED_OUT;
				if (seen != Loads())
					return MCM_HOST_SESSION_INVALIDATED;
				menus.clear();
				a_out = {};
				a_out.session = seen;
				for (auto& entry : *found) {
					a_out.mods.push_back(entry.mod);
					menus.insert_or_assign(entry.mod.id, std::move(entry));
				}
				return MCM_HOST_OK;
			}
			if (a_context != context)
				return MCM_HOST_UNAVAILABLE;
			if (seen != Loads())
				return MCM_HOST_SESSION_INVALIDATED;
			const auto it = menus.find(open);
			if (it == menus.end())
				return MCM_HOST_UNAVAILABLE;
			if (stale || hung.contains(open))
				return MCM_HOST_INVALID_DATA;
			const auto raw = OnGame<std::optional<Own::RawMenu>>([entry = it->second]() -> std::optional<Own::RawMenu> {
				const auto object = Find(entry);
				return object ? std::optional(RawOf(*object)) : std::nullopt;
			});
			if (!raw)
				return MCM_HOST_TIMED_OUT;
			if (!*raw || !Own::Whole(**raw)) {
				spdlog::warn("{}: the menu script's page buffers could not be read", open);
				return MCM_HOST_INVALID_DATA;
			}
			a_out = {};
			a_out.session = seen;
			a_out.mods.push_back(it->second.mod);
			a_out.mods[0].open = true;
			a_out.mods[0].pages = Own::PagesOf(**raw, asked);
			return MCM_HOST_OK;
		}
	}

	Host& Host::Own()
	{
		static OwnHost host;
		return host;
	}
}
