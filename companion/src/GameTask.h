#pragma once

#include "Host.h"

namespace Companion
{
	// Runs a_work on the game's task queue and waits for its result. The work owns everything it uses: when the
	// wait gives up, the task may still run later.
	template <class T>
	std::optional<T> OnGame(std::function<T()> a_work)
	{
		auto promise = std::make_shared<std::promise<T>>();
		auto future = promise->get_future();
		SKSE::GetTaskInterface()->AddTask([promise, work = std::move(a_work)]() {
			try {
				promise->set_value(work());
			} catch (...) {
				promise->set_exception(std::current_exception());
			}
		});
		if (future.wait_for(kGameWait) != std::future_status::ready)
			return std::nullopt;
		try {
			return future.get();
		} catch (const std::exception& e) {
			spdlog::error("game task threw: {}", e.what());
			return std::nullopt;
		}
	}
}
