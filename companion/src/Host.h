#pragma once

#include <atomic>
#include <chrono>
#include <optional>
#include <string>
#include <vector>

#include "MCMBridge/API/MCMBridgeHost.h"

namespace Companion
{
	// One control of the page the host has open, copied out of its view (the view dies on release_data).
	struct Control
	{
		std::int32_t             index{};
		std::uint32_t            type{};
		bool                     disabled{};
		bool                     hidden{};
		std::string              label;
		std::string              state;
		std::string              settingID;
		std::uint32_t            valueType{};  // MCM_HOST_INTEGER / FLOAT / STRING, 0 = none
		std::int32_t             integer{};
		float                    number{};
		std::string              text;
		bool                     dialogReady{};  // set only for the control whose dialog was just requested
		float                    numbers[5]{};   // slider: start, default, min, max, step; color: start, default
		std::string              dialogText;
		std::int32_t             menuIndex{ -1 };
		std::int32_t             menuDefault{ -1 };
		std::vector<std::string> menuItems;
		bool                     itemsUnknown{};  // the dialog was requested, its list of items cannot be read (own host)
		bool                     canUnmap{};      // a keymap whose mod lets the player remove the key (OPTION_FLAG_WITH_UNMAP)
	};

	struct Page
	{
		std::string          name;
		std::int32_t         index{};
		bool                 current{};
		std::vector<Control> controls;  // only the current page has them
		std::string          labelRead;  // the script read of labels (OptionReader.h): "" not tried, "ok", or why not
		std::string          labelDetail;
		std::size_t          labelsFilled{};
		std::size_t          labelsEmpty{};  // controls still without a label after the read
	};

	struct Mod
	{
		std::string       id;  // the host's mcm id: the identity every call names
		std::string       name;
		std::string       script;
		std::string       ownerPlugin;
		std::uint32_t     questFormID{};
		bool              pageScopedState{};
		bool              open{};  // the menu this context has open; only it carries pages
		std::vector<Page> pages;
	};

	struct Snapshot
	{
		std::uint64_t    session{};
		std::vector<Mod> mods;

		const Mod*  Open() const;
		const Page* Current() const;
	};

	struct CallResult
	{
		MCMHostResult result{ MCM_HOST_UNAVAILABLE };
		bool          declined{};  // the mod asked for a confirmation; the host declined it for us
		bool          neverRan{};  // the game took no task for kGameWait and the call was withdrawn: it will not run later
		double        ms{};
	};

	const char* ResultName(MCMHostResult a_result);
	const char* TypeName(std::uint32_t a_type);

	// How long the worker waits for the game thread to run a queued task (loading screens hold the queue).
	inline constexpr auto kGameWait = std::chrono::seconds(60);

	// What runs the mod menus for a job: MCM Bridge (Host.cpp), or the companion itself through SkyUI's own menu script
	// (OwnHost.cpp), when the request asks for it. Every call blocks the worker thread and runs on the game's task
	// queue - never call these from the game thread.
	class Host
	{
	public:
		virtual ~Host() = default;

		// The host the running job uses: MCM Bridge until Use names the other one. Only the worker thread switches it.
		static Host& Get() { return *active; }
		static void  Use(Host& a_host) { active = &a_host; }
		static Host& Bridge();
		static Host& Own();

		// Counts the saves loaded and games started (SKSE's messages, game thread). A job that sees another count than it
		// began with stops: its menus and values belong to the game that is gone.
		static void          NoteLoad() { ++loads; }
		static std::uint64_t Loads() { return loads; }

		virtual const char* Name() const = 0;  // "bridge" / "own", as the request and the result name it
		virtual bool        Load() = 0;
		virtual bool        Loaded() const = 0;
		// MCMBridge.dll's file version ("1.2.0"), "unknown" when it has none, "" when it is not loaded.
		virtual const std::string& BridgeVersion() const = 0;

		// Can menus be called now? nullopt when the game did not run the task in time (a loading screen).
		virtual std::optional<bool> Ready() = 0;
		virtual MCMHostResult Begin(const std::string& a_owner, bool a_restore, MCMHostContext& a_context) = 0;
		virtual MCMHostResult End(MCMHostContext a_context, bool a_cancel) = 0;
		// One classic call (OpenConfig, SetPage, SelectOption ...). Confirmation boxes are always declined.
		virtual CallResult Call(MCMHostContext a_context, const std::string& a_mcmID, const char* a_function,
			std::vector<MCMHostArgument> a_args, std::uint32_t a_timeoutMs) = 0;
		// Context 0 = the registry; an owned context adds its open menu's navigation and current page.
		virtual MCMHostResult Read(MCMHostContext a_context, Snapshot& a_out) = 0;

	private:
		static Host*                       active;
		static inline std::atomic_uint64_t loads{};
	};

	MCMHostArgument Int(std::int32_t a_value);
	MCMHostArgument Float(float a_value);
	MCMHostArgument Str(const std::string& a_value);  // points into a_value: keep it alive until Call returns
}
