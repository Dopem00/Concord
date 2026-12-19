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
	// Where a long job is (status.json's state).
	using Progress = std::function<void(const std::string&)>;

	// Runs one request (status, dump or apply) on the worker thread and returns the result document. Never throws.
	json Run(const json& a_request, const std::string& a_id, const Progress& a_progress = {});

	// UTC, ISO 8601, seconds.
	std::string Now();
}
