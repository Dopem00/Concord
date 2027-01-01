#include "Host.h"
#include "Jobs.h"

// Concord Companion: reads and sets MCM options in the running game through MCM Bridge's host API, on request from
// Concord. Requests and results are files in <Documents>\My Games\<game>\SKSE\ConcordCompanion\ (protocol: README.md).
namespace
{
	using namespace Companion;

	std::filesystem::path Folder()
	{
		const auto logs = SKSE::log::log_directory();
		return (logs ? *logs : std::filesystem::path{ "." }) / "ConcordCompanion";
	}

	std::string Utf8(const std::filesystem::path& a_path)
	{
		const auto text = a_path.u8string();
		return { reinterpret_cast<const char*>(text.data()), text.size() };
	}

	void InitLogging()
	{
		auto path = SKSE::log::log_directory();
		if (!path)
			return;
		*path /= "ConcordCompanion.log";
		// The log file may be locked or the folder unwritable: spdlog throws, and an exception out of the load ends the
		// game (C20). The companion then runs without its log.
		try {
			// Opened by path, not by name: a Documents folder with letters outside the system code page has no
			// std::string name (path::string() throws), and the companion then ran without a log.
			static std::ofstream file(*path, std::ios::binary | std::ios::trunc);
			if (!file)
				return;
			auto sink = std::make_shared<spdlog::sinks::ostream_sink_mt>(file);
			auto log = std::make_shared<spdlog::logger>("global", std::move(sink));
			log->set_level(spdlog::level::info);
			log->flush_on(spdlog::level::info);
			spdlog::set_default_logger(std::move(log));
			spdlog::set_pattern("[%H:%M:%S.%e] [%l] %v");
		} catch (...) {
		}
	}

	// Through a temporary file, so Concord never reads half a document. A temp file that could not be written whole
	// (disk full, no access) never replaces the last good one.
	void Write(const std::filesystem::path& a_path, const json& a_doc)
	{
		std::error_code ec;
		std::filesystem::create_directories(a_path.parent_path(), ec);
		auto temp = a_path;
		temp += ".tmp";
		bool written{};
		{
			std::ofstream file(temp, std::ios::binary | std::ios::trunc);
			file << a_doc.dump(2, ' ', false, json::error_handler_t::replace);
			file.close();
			written = !file.fail();
		}
		if (written)
			std::filesystem::rename(temp, a_path, ec);
		if (!written || ec) {
			spdlog::error("could not write {}: {}", Utf8(a_path), written ? ec.message() : "the temporary file failed");
			std::filesystem::remove(temp, ec);
		}
	}

	void Status(const std::string& a_state)
	{
		Write(Folder() / "status.json", { { "companion", kVersion }, { "source", std::string(kSource) }, { "bridge_loaded", Host::Bridge().Loaded() },
											{ "bridge_version", Host::Bridge().BridgeVersion() }, { "hosts", { "bridge", "own" } },
											{ "state", a_state }, { "updated", Jobs::Now() } });
	}

	// A field as text, or "" when the request lacks it or gives another type (value() would throw on this thread).
	std::string TextOf(const json& a_request, const char* a_key)
	{
		const auto it = a_request.find(a_key);  // end() for anything but an object
		return it != a_request.end() && it->is_string() ? it->get<std::string>() : std::string{};
	}

	std::string IdOf(const json& a_request)
	{
		auto id = TextOf(a_request, "id");
		std::erase_if(id, [](char c) { return !(std::isalnum(static_cast<unsigned char>(c)) || c == '-' || c == '_' || c == '.'); });
		if (id.size() > 64)  // a file name in requests\ and results\: keep the path short
			id.resize(64);
		if (id.empty()) {
			id = Jobs::Now();
			std::erase(id, ':');
		}
		return id;
	}

	// The player's stop (concord live stop): a file "stop" that names the job's id. One left over from another job
	// stops nothing.
	bool StopAsked(const std::filesystem::path& a_folder, const std::string& a_id)
	{
		std::error_code ec;
		if (!std::filesystem::exists(a_folder / "stop", ec))
			return false;
		std::ifstream file(a_folder / "stop", std::ios::binary);
		std::string   id;
		file >> id;
		return id == a_id;
	}

	// One request, if there is one. A request that can be neither moved nor removed is not run (it would run again
	// every second); the next check tries again.
	void CheckOnce(const std::filesystem::path& a_folder, const std::filesystem::path& a_request)
	{
		std::error_code ec;
		if (!std::filesystem::exists(a_request, ec))
			return;
		json        doc;
		std::string parseError;
		try {
			std::ifstream file(a_request, std::ios::binary);
			doc = json::parse(file);
		} catch (const std::exception& e) {
			parseError = e.what();
		}
		const auto id = IdOf(doc);
		// Moved away before it runs: a crash during the job must not run it again at the next start.
		std::filesystem::create_directories(a_folder / "requests", ec);
		std::filesystem::rename(a_request, a_folder / "requests" / (id + ".json"), ec);
		if (ec && !std::filesystem::remove(a_request, ec)) {
			spdlog::warn("request {}: could not move or remove request.json ({}); not run", id, ec.message());
			return;
		}
		const auto action = TextOf(doc, "action");
		spdlog::info("request {}: {}", id, action);
		Status("running " + id);
		const auto  partial = a_folder / "results" / (id + ".partial.json");
		Jobs::Hooks hooks;
		hooks.progress = [&id](const std::string& a_where) { Status("running " + id + ": " + a_where); };
		hooks.partial = [&partial](const json& a_sofar) { Write(partial, a_sofar); };
		hooks.stop = [&] { return StopAsked(a_folder, id); };
		const auto result = parseError.empty() ? Jobs::Run(doc, id, hooks) :
		                                         json{ { "id", id }, { "error", "the request is not valid JSON: " + parseError } };
		const auto final = a_folder / "results" / (id + ".json");
		Write(final, result);
		if (std::filesystem::exists(final, ec))  // a full disk may have kept the result out: the partial one then stays
			std::filesystem::remove(partial, ec);
		std::filesystem::remove(a_folder / "stop", ec);
		spdlog::info("request {} finished{}", id, result.contains("error") ? ": " + TextOf(result, "error") : "");
		Status("idle");
	}

	// One file check a second; the job runs on this thread, so two jobs never overlap. Nothing may escape this
	// thread: an uncaught exception here ends the game.
	void Watch()
	{
		const auto folder = Folder();
		const auto request = folder / "request.json";
		for (;;) {
			std::this_thread::sleep_for(1s);
			try {
				CheckOnce(folder, request);
			} catch (const std::exception& e) {
				spdlog::error("request check failed: {}", e.what());
			} catch (...) {
				spdlog::error("request check failed");
			}
		}
	}

	void HandleMessage(SKSE::MessagingInterface::Message* a_message)
	{
		switch (a_message->type) {
		case SKSE::MessagingInterface::kPostLoad:
			// Every plugin is loaded by now, MCM Bridge included when it is installed.
			if (Host::Bridge().Load())
				spdlog::info("MCM Bridge {} host API found", Host::Bridge().BridgeVersion());
			else
				spdlog::warn("MCM Bridge host API not found: only requests with \"host\": \"own\" are answered");
			break;
		case SKSE::MessagingInterface::kDataLoaded:
			Status("idle");
			std::thread(Watch).detach();
			break;
		case SKSE::MessagingInterface::kPreLoadGame:
		case SKSE::MessagingInterface::kNewGame:
			Host::NoteLoad();
			break;
		default:
			break;
		}
	}

	void OnMessage(SKSE::MessagingInterface::Message* a_message)
	{
		// Nothing may escape into SKSE's dispatch (C20): a failure is logged and the companion stays idle.
		try {
			HandleMessage(a_message);
		} catch (const std::exception& e) {
			spdlog::error("startup failed: {}", e.what());
		} catch (...) {
			spdlog::error("startup failed");
		}
	}
}

SKSEPluginLoad(const SKSE::LoadInterface* a_skse)
{
	InitLogging();
	// An exception out of the load ends the game (C20): log it and do not load.
	try {
		SKSE::Init(a_skse);
		spdlog::info("Concord Companion {} loading", kVersion);
		return SKSE::GetMessagingInterface()->RegisterListener(OnMessage);
	} catch (const std::exception& e) {
		spdlog::error("Concord Companion did not load: {}", e.what());
	} catch (...) {
		spdlog::error("Concord Companion did not load");
	}
	return false;
}
