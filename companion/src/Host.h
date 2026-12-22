#pragma once

#include <optional>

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
		double        ms{};
	};

	const char* ResultName(MCMHostResult a_result);
	const char* TypeName(std::uint32_t a_type);

	// MCM Bridge's host API (MCMBridge_GetHost). Every call blocks the worker thread and runs on the game's task queue,
	// as the API requires - never call these from the game thread.
	class Host
	{
	public:
		static Host& Get();

		bool Load();
		bool Loaded() const { return api != nullptr; }
		// MCMBridge.dll's file version ("1.2.0"), "unknown" when it has none, "" when it is not loaded.
		const std::string& BridgeVersion() const { return bridgeVersion; }

		// is_ready on the game thread; nullopt when the game did not run the task in time (a loading screen).
		std::optional<bool> Ready();
		MCMHostResult Begin(const std::string& a_owner, bool a_restore, MCMHostContext& a_context);
		MCMHostResult End(MCMHostContext a_context, bool a_cancel);
		// One classic call (OpenConfig, SetPage, SelectOption ...). Confirmation boxes are always declined.
		CallResult Call(MCMHostContext a_context, const std::string& a_mcmID, const char* a_function,
			std::vector<MCMHostArgument> a_args, std::uint32_t a_timeoutMs);
		// acquire_data: context 0 = the registry; an owned context adds its open menu's navigation and current page.
		MCMHostResult Read(MCMHostContext a_context, Snapshot& a_out);

	private:
		const MCMBridgeHost* api{};
		std::string          bridgeVersion;
	};

	MCMHostArgument Int(std::int32_t a_value);
	MCMHostArgument Float(float a_value);
	MCMHostArgument Str(const std::string& a_value);  // points into a_value: keep it alive until Call returns
}
