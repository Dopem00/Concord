using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Work;

namespace Concord.Core.Setup;

/// <summary>One preflight check. Status: ok | missing | warn | off (installed, switched off) | info.</summary>
public sealed record SetupCheck(string Id, string Group, string Name, string Status, string Detail, string Enables, string? Fix = null);

public sealed class SetupReport
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    public List<SetupCheck> Checks { get; set; } = [];
    /// <summary>Setup questions (stage S0) this list raises that have no answer yet.</summary>
    public List<string> OpenQuestions { get; set; } = [];

    public bool Blocked => Checks.Any(c => c.Group == "required" && c.Status == "missing");
}

/// <summary>Stage S0 preflight, all code: what Concord needs, what each optional tool or mod enables, what is missing and
/// what to do about it. Reads only; it never installs, starts or changes anything (it suggests).</summary>
public static class Preflight
{
    /// <summary>The houseCARL release Concord was built and tested against (major.minor must match).</summary>
    public const string TestedHouseCarl = "2.2.3";

    /// <summary>Which MO2 runs, in words, or null: "MO2 (this instance)" when a portable instance's own
    /// ModOrganizer.exe runs, else "an MO2 (maybe another instance)" - a global instance's exe says nothing of it.</summary>
    public static string? Mo2Running(Instance inst, IEnumerable<string?>? exePaths = null)
    {
        exePaths ??= Process.GetProcessesByName("ModOrganizer").Select(p =>
        {
            try { return p.MainModule?.FileName; } catch (Exception) { return null; }
            finally { p.Dispose(); }
        }).ToList();
        var paths = exePaths.ToList();
        if (paths.Count == 0) return null;
        var own = Path.GetFullPath(inst.Path).TrimEnd('\\', '/');
        return paths.Any(p => p != null && string.Equals(Path.GetDirectoryName(Path.GetFullPath(p)), own, StringComparison.OrdinalIgnoreCase))
            ? "MO2 (this instance)" : "an MO2 (maybe another instance)";
    }

    public static SetupReport Run(Instance inst, string profileName, Workspace? ws = null)
    {
        var r = new SetupReport { Taken = DateTime.Now.ToString("s"), Profile = profileName };
        var profile = inst.Profile(profileName);
        var enabled = profile.ModList().Where(m => m.Enabled && !m.Separator).Select(m => m.Name).ToList();
        // enabled mods that ship a file (highest priority first: the one that wins)
        List<string> With(string rel) => enabled.AsEnumerable().Reverse()
            .Where(m => File.Exists(Path.Combine(inst.ModsDir, m, rel))).ToList();
        List<string> Disabled(string rel) => profile.ModList().Where(m => !m.Enabled && !m.Separator)
            .Where(m => File.Exists(Path.Combine(inst.ModsDir, m.Name, rel))).Select(m => m.Name).ToList();
        // the fix only shows when there is something to fix
        void Add(string id, string group, string name, string status, string detail, string enables, string? fix = null) =>
            r.Checks.Add(new SetupCheck(id, group, name, status, detail, enables, status == "ok" ? null : fix));
        string Enabled(string rel, string label, out string status)
        {
            var on = With(rel);
            var off = Disabled(rel);
            status = on.Count > 0 ? "ok" : off.Count > 0 ? "off" : "missing";
            return on.Count > 0 ? $"enabled ({string.Join(", ", on)})" : off.Count > 0 ? $"{label} installed but disabled ({string.Join(", ", off)})" : "not installed";
        }

        // ---------- required ----------
        Add("mo2", "required", "Mod Organizer 2 instance + profile", "ok", $"{inst.Path} | profile {profileName} | {enabled.Count} mods enabled",
            "everything");
        if (!string.Equals(inst.SelectedProfile, profileName, StringComparison.OrdinalIgnoreCase))
            Add("selected_profile", "required", "MO2's selected profile", "warn",
                $"MO2 has '{inst.SelectedProfile}' selected; this workspace is for '{profileName}'",
                "houseCARL reads only the profile MO2 has selected: record reads refuse until they match",
                $"select '{profileName}' in MO2, or make a workspace for '{inst.SelectedProfile}' (concord init --profile)");
        var mo2 = Mo2Running(inst);
        var gameRunning = Process.GetProcessesByName("SkyrimSE").Length > 0;
        if (mo2 != null || gameRunning)
            Add("running", "required", "MO2 / the game running", "warn", $"{mo2}{(mo2 != null && gameRunning ? " and " : "")}{(gameRunning ? "the game" : "")} running",
                "reading is fine; every install refuses until both are closed", "close them before installs");

        var exe = Path.Combine(inst.GamePath, "SkyrimSE.exe");
        var runtime = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion?.Replace(", ", ".") : null;
        Add("game", "required", "Skyrim SE / AE", runtime != null ? "ok" : "missing", runtime != null ? $"SkyrimSE.exe {runtime}" : $"no SkyrimSE.exe in {inst.GamePath}",
            "every runtime check (SKSE, Address Library, DLLs)");

        var parts = runtime?.Split('.') ?? [];
        var skseDll = parts.Length >= 3 ? $"skse64_{parts[0]}_{parts[1]}_{parts[2]}.dll" : null;
        var skseOk = skseDll != null && File.Exists(Path.Combine(inst.GamePath, skseDll)) && File.Exists(Path.Combine(inst.GamePath, "skse64_loader.exe"));
        var loaderVersion = File.Exists(Path.Combine(inst.GamePath, "skse64_loader.exe"))
            ? FileVersionInfo.GetVersionInfo(Path.Combine(inst.GamePath, "skse64_loader.exe")).FileVersion?.Replace(", ", ".") : null;
        Add("skse", "required", "SKSE64", skseOk ? "ok" : "missing",
            skseOk ? $"{skseDll}, loader {loaderVersion}"
                : runtime == null ? "the game version is unknown (no SkyrimSE.exe in the game folder), so the SKSE build cannot be checked"
                : $"no {skseDll ?? "skse64 dll"} for runtime {runtime} in the game folder",
            "every SKSE plugin, Concord Companion", "install the SKSE build for this runtime (skse.silverlock.org)");

        if (runtime != null)
        {
            var v = runtime.Replace('.', '-');
            var lib = string.CompareOrdinal(runtime, "1.6") >= 0 ? $"SKSE/Plugins/versionlib-{v}.bin" : $"SKSE/Plugins/version-{v}.bin";
            var al = With(lib);
            Add("address_library", "required", "Address Library for SKSE Plugins", al.Count > 0 ? "ok" : "missing",
                al.Count > 0 ? $"{Path.GetFileName(lib)} from {al[0]}" : $"no {Path.GetFileName(lib)} in an enabled mod",
                "SKSE plugins built on Address Library (most of them, and Concord Companion)", "Nexus 32444, the file for this runtime");
        }

        // not found is a setup row, not a crash: the code-only analyses run without it
        string? hc = null, notFound = null;
        try { hc = HouseCarl.HouseCarlClient.FindServer(); }
        catch (FileNotFoundException e) { notFound = e.Message; }
        if (hc == null || !File.Exists(hc))
            Add("housecarl", "required", "houseCARL", "missing", notFound ?? $"no housecarl-mcp.exe at {hc}",
                "records, script decompiling, BSA reading, record writes",
                "install houseCARL in Claude Code, or set CONCORD_HOUSECARL to housecarl-mcp.exe - until then the code-only " +
                "analyses still run (README: 'Before records has run')");
        else
        {
            var hv = FileVersionInfo.GetVersionInfo(hc).ProductVersion?.Split('+')[0] ?? "?";
            var same = hv.Split('.').Take(2).SequenceEqual(TestedHouseCarl.Split('.').Take(2));
            Add("housecarl", "required", "houseCARL", same ? "ok" : "warn", $"{hv} (tested with {TestedHouseCarl})",
                "records, script decompiling, BSA reading, record writes; Nexus lookups without a browser",
                same ? null : "a different houseCARL release: run `concord records` and check its output before relying on it");
        }

        foreach (var (label, dir) in new[] { ("MO2 instance", inst.Path), ("game", inst.GamePath) }.Concat(ws != null ? [("workspace", ws.Root)] : []))
        {
            // a folder on a drive that is gone (a removed USB disk, an instance copied from another PC): said, not a crash
            if (!Directory.Exists(dir))
            {
                Add($"disk_{label.Replace(' ', '_')}", "required", $"{label} folder", "missing", $"folder not found: {dir}",
                    "everything", label == "game" ? "fix the game path in MO2 (Settings)" : "check the path");
                continue;
            }
            DriveInfo drive;
            double gb;
            try
            {
                drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!);
                gb = drive.AvailableFreeSpace / 1024d / 1024 / 1024;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            if (gb < 10)
                Add($"disk_{label.Replace(' ', '_')}", "required", $"Free space ({label}, {drive.Name})", gb < 2 ? "missing" : "warn", $"{gb:0.0} GB free",
                    "extraction cache, staging, backups", "free some space");
        }
        if (!r.Checks.Any(c => c.Id.StartsWith("disk_")))
            Add("disk", "required", "Free space", "ok", "10 GB or more on every drive Concord uses", "extraction cache, staging, backups");

        // ---------- what the stages use ----------
        var snDetail = Enabled("SKSE/Plugins/SkyrimNet.dll", "SkyrimNet", out var snStatus);
        Add("skyrimnet", "stages", "SkyrimNet", snStatus, snDetail, "S8 SkyrimNet layer, S9 bridges, S10 Chronicle (S1-S7 work without it)");

        // the same places PapyrusCompiler.FindStock searches, without building the virtual Data folder
        var compiler = Path.Combine(inst.GamePath, "Papyrus Compiler", "PapyrusCompiler.exe");
        var sourceDirs = new[] { inst.DataDir }.Concat(enabled.Select(m => Path.Combine(inst.ModsDir, m)))
            .SelectMany(root => new[] { Path.Combine(root, "Scripts", "Source"), Path.Combine(root, "Source", "Scripts") })
            .Where(Directory.Exists).ToList();
        var skseSources = sourceDirs.Any(d => File.Exists(Path.Combine(d, "Form.psc")) &&
            File.ReadAllText(Path.Combine(d, "Form.psc")).Contains("SendModEvent", StringComparison.OrdinalIgnoreCase));
        var vanillaSources = sourceDirs.Any(d => File.Exists(Path.Combine(d, "Actor.psc")) && File.Exists(Path.Combine(d, "Quest.psc")));
        var compilerOk = File.Exists(compiler) && skseSources && vanillaSources;
        Add("papyrus_compiler", "stages", "Papyrus compiler + script sources", compilerOk ? "ok" : "missing",
            !File.Exists(compiler) ? "no Papyrus Compiler folder in the game folder"
                : $"PapyrusCompiler.exe; vanilla sources {(vanillaSources ? "found" : "MISSING")}, SKSE sources {(skseSources ? "found" : "MISSING")}",
            "S9 bridges and S10 Chronicle are compiled from source",
            compilerOk ? null : "install the Creation Kit (Steam) and unpack its Scripts.zip into Data; SKSE's own Scripts\\Source ships with SKSE");

        var ck = File.Exists(Path.Combine(inst.GamePath, "CreationKit.exe"));
        var ckpe = File.Exists(Path.Combine(inst.GamePath, "ckpe_loader.exe")) || File.Exists(Path.Combine(inst.GamePath, "CKPE.dll"));
        Add("creation_kit", "stages", "Creation Kit (+ CK Platform Extended)", ck ? "ok" : "missing",
            ck ? $"CreationKit.exe{(ckpe ? " with CK Platform Extended" : " (without CK Platform Extended - it fixes many CK crashes)")}" : "not installed",
            "the Papyrus compiler and sources come with it; Concord itself never starts the CK (FaceGen and other CK-only work stay by hand)");

        var memDetail = Enabled("SKSE/Plugins/MCMMemory.dll", "MCM Memory", out var memStatus);
        Add("mcm_memory", "stages", "MCM Memory", memStatus, memDetail, "S6 your live MCM values (its records), S7 delivery as a new MCM Memory profile");

        var recDetail = Enabled("Scripts/McmRecorder_Player.pex", "MCM Recorder", out var recStatus);
        Add("mcm_recorder", "stages", "MCM Recorder", recStatus == "missing" ? "info" : recStatus, recDetail,
            "S7 delivery route for options MCM Memory never recorded (optional; conflicts with MCM Bridge)");

        var bridgeDetail = Enabled("SKSE/Plugins/MCMBridge.dll", "MCM Bridge", out var bridgeStatus);
        var unlocked = With("SKSE/Plugins/MCM-Unlocked.dll");
        var companion = With("SKSE/Plugins/ConcordCompanion.dll");
        // the companion must be Concord's own version, built from the repository's companion source when concord.exe runs
        // from one (the version and source hash inside the DLL, CompanionPackage)
        var companionDll = companion.Count > 0
            ? Live.CompanionPackage.ReadDll(File.ReadAllBytes(Path.Combine(inst.ModsDir, companion[0], "SKSE/Plugins/ConcordCompanion.dll"))) : null;
        var companionVersion = companionDll?.Version;
        var companionNote = Live.CompanionPackage.VersionNote(companionVersion, Live.CompanionPackage.ConcordVersion(), companionDll?.Source,
            companionDll != null ? Live.CompanionPackage.RepoSourceHash() : null);
        var liveStatus = bridgeStatus == "ok" && companion.Count > 0 && unlocked.Count == 0 && companionNote == null ? "ok" : "info";
        Add("live_menus", "stages", "MCM Bridge + Concord Companion", liveStatus,
            $"{bridgeDetail}; companion {(companion.Count > 0 ? $"{companionVersion ?? "(no version)"} enabled" : "not enabled")}" +
            $"{(companionNote != null ? $" - {companionNote}" : "")}{(unlocked.Count > 0 ? $"; MCM Unlocked hosts the menus ({unlocked[0]}) - it excludes MCM Bridge" : "")}",
            "`concord live`: every MCM option's live value, range and items read in game; apply settings through their own handlers",
            liveStatus == "ok" ? null : "a test / delivery profile with MCM Bridge as the MCM host and the companion enabled (never on an existing Bridge-less save)");

        // ---------- testing and diagnosis (S11) ----------
        var dbDetail = Enabled("SKSE/Plugins/devbench.dll", "DevBench", out var dbStatus);
        var dbConfig = With("SKSE/Plugins/devbench/config.json").Select(m => Path.Combine(inst.ModsDir, m, "SKSE", "Plugins", "devbench", "config.json")).FirstOrDefault();
        var serverOn = dbConfig != null && JsonNode.Parse(File.ReadAllText(dbConfig))?["enabled"]?.GetValue<bool>() != false;
        Add("devbench", "testing", "DevBench (live game bench)", dbStatus == "ok" && serverOn ? "warn" : dbStatus == "missing" ? "info" : "ok",
            dbStatus != "ok" ? dbDetail : $"{dbDetail}; server {(serverOn ? "ON - any web page can reach it while the game runs (no auth)" : "off")}",
            "S11 tests driven from Claude: console, Papyrus calls, screenshots, recordings",
            serverOn ? "switch \"enabled\" off in its config.json (game closed) outside test sessions" : null);

        var resaver = Verify.ReSaver.Find(null, inst.Path);
        Add("resaver", "testing", "ReSaver++ (offline save tool)", resaver != null ? "ok" : "info",
            resaver != null ? $"{resaver}{(Verify.ReSaver.Version(resaver) is { } rv ? $" (version {rv})" : "")}" : "not found (CONCORD_RESAVER, an MO2 executable, or PATH)",
            "`concord saves`: its Papyrus report of a COPY of a save (threads, suspended stacks, unattached / undefined instances, floods) beside " +
            "Concord's own checks; `concord saves clean`: a cleaned COPY after your yes",
            resaver == null ? Verify.ReSaver.Where : null);

        var ffmpeg = OnPath("ffmpeg.exe");
        Add("ffmpeg", "testing", "ffmpeg", ffmpeg != null ? "ok" : "info", ffmpeg ?? "not on PATH", "frames from DevBench recordings (S11 video checks)",
            ffmpeg == null ? "winget install Gyan.FFmpeg" : null);

        var crashDetail = Enabled("SKSE/Plugins/CrashLogger.dll", "Crash Logger", out var crashStatus);
        // Crash Logger writes crash-<date>.log into the SKSE log folder unless its INI names another directory; Trainwreck
        // writes <date>.log into its Crashlogs subfolder
        var crashDir = Path.Combine(Verify.GameLogs.DefaultMyGames(), "SKSE");
        var crashLogs = Verify.CrashLogs.Files(crashDir);
        var newest = crashLogs.Select(File.GetLastWriteTime).DefaultIfEmpty().Max();
        Add("crash_logger", "testing", "Crash Logger", crashStatus == "missing" ? "info" : crashStatus,
            $"{crashDetail}; {crashLogs.Count} crash logs in {crashDir}{(crashLogs.Count > 0 ? $", newest {newest:yyyy-MM-dd HH:mm}" : "")}",
            "S11 crash triage (which DLL / script / record each crash points at)");

        var loot = Path.Combine(Util.UserFolders.LocalAppData(), "LOOT", "games", "Skyrim Special Edition", "masterlist.yaml");
        var lootAge = File.Exists(loot) ? (DateTime.Now - File.GetLastWriteTime(loot)).TotalDays : 0;
        Add("loot", "stages", "LOOT masterlist", !File.Exists(loot) ? "info" : lootAge > 30 ? "warn" : "ok",
            File.Exists(loot) ? $"{loot} ({File.GetLastWriteTime(loot):yyyy-MM-dd}, {lootAge:0} days old)" : "no LOOT data for Skyrim Special Edition",
            "S1 health / S4 facts: LOOT's known problems per plugin (dirty edits, incompatibilities, requirements) - `concord loot`",
            File.Exists(loot) ? "run LOOT once to refresh it (Concord only reads LOOT's copy)" : "run LOOT once so it downloads its masterlist");

        // Nexus facts: houseCARL's keyless Nexus tools (no API key); only how old the last read is, setup asks no website
        var nexus = ws == null ? null : Util.Json.Read<Deps.NexusReport>(Path.Combine(ws.StateDir, "nexus.json"));
        Add("nexus", "stages", "Nexus facts", nexus == null ? "info" : "ok",
            nexus == null ? "not read yet" : $"{nexus.Taken[..10]}: {nexus.Linked} linked mods - {Deps.NexusFacts.Summary(nexus).Split(" - ", 2)[1]}",
            "S1 health / S4 maintenance / S12 updates: each installed file's verdict on Nexus, page updates, Nexus requirements - `concord nexus` (extract runs it, cached a day)",
            nexus == null ? "concord nexus (needs an internet connection; any MO2 profile may be selected)" : null);

        var java = OnPath("java.exe");
        Add("java", "testing", "Java (only for FallrimTools' old Java ReSaver)", java != null ? "ok" : "info", java ?? "not on PATH",
            "not needed for ReSaver++ (resaverpp-cli.exe, its own line above): only the older Java ReSaver of FallrimTools runs on it");

        // ---------- setup questions ----------
        if (ws != null)
        {
            var answers = Decide.Questions.Answers(ws);
            foreach (var q in Decide.Questions.All(ws).Where(q => q.Stage == "S0"))
                if (!answers.ContainsKey(q.Id) && Decide.Questions.Applies(q, [], [], enabled, answers))
                    r.OpenQuestions.Add($"{q.Id}: {q.Text}");
        }
        return r;
    }

    public static string Render(SetupReport r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# Concord setup check (S0) - {r.Profile}, {r.Taken}").AppendLine();
        sb.AppendLine(r.Blocked ? "**Something Concord needs is missing - see the required checks.**" : "Everything Concord needs is there.").AppendLine();
        foreach (var g in r.Checks.GroupBy(c => c.Group))
        {
            sb.AppendLine($"## {g.Key switch { "required" => "Required", "stages" => "Used by the stages", _ => "Testing and diagnosis" }}").AppendLine();
            sb.AppendLine("| Check | Status | Found | Enables | To do |").AppendLine("|---|---|---|---|---|");
            foreach (var c in g)
                sb.AppendLine($"| {c.Name} | {c.Status} | {c.Detail.Replace("|", "/")} | {c.Enables} | {c.Fix ?? ""} |");
            sb.AppendLine();
        }
        if (r.OpenQuestions.Count > 0)
        {
            sb.AppendLine("## Setup questions not answered yet (`concord ask status`)").AppendLine();
            foreach (var q in r.OpenQuestions) sb.AppendLine($"- {q}");
        }
        return sb.ToString();
    }

    private static string? OnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(d => Path.Combine(d, exe)).FirstOrDefault(File.Exists);
}
