#pragma once

namespace Companion
{
	// Concord's version (CMakeLists.txt reads it from src\Concord\Concord.csproj)
	inline constexpr auto kVersion = CONCORD_COMPANION_VERSION;

	// The hash of the source it is built from (CMakeLists.txt). The tagged string stays whole in the DLL, so `concord
	// companion check` and `setup` find it there; status.json and every result carry the bare hash.
	inline constexpr std::string_view kSourceTag = "ConcordCompanionSource:" CONCORD_COMPANION_SOURCE;
	inline constexpr auto kSource = kSourceTag.substr(sizeof("ConcordCompanionSource:") - 1);
}

namespace Companion::Jobs
{
	// What a running job reports and asks. Every one may be empty.
	struct Hooks
	{
		std::function<void(const std::string&)> progress;  // where a long job is (status.json's state)
		std::function<void(const json&)>        partial;   // the result so far: what is left of it when the game closes
		std::function<bool()>                   stop;      // the player asked to stop this job
	};

	// Runs one request (status, dump or apply) on the worker thread and returns the result document. Never throws.
	json Run(const json& a_request, const std::string& a_id, const Hooks& a_hooks = {});

	// UTC, ISO 8601, seconds.
	std::string Now();
}
