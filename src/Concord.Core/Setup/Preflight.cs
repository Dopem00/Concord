using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Work;

namespace Concord.Core.Setup;

/// <summary>One preflight check. Status: ok | missing | warn | off (installed, switched off) | info.</summary>
public sealed record SetupCheck(string Id, string Group, string Name, string Status, string Detail, string Enables, string? Fix = null)
{
    /// <summary>A newer version of a helper program, and the version before (0.2.4).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ToolNewer.Row? Update { get; init; }
}

public sealed class SetupReport
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    public List<SetupCheck> Checks { get; set; } = [];
    /// <summary>Setup questions (stage S0) this list raises that have no answer yet.</summary>
    public List<string> OpenQuestions { get; set; } = [];

    /// <summary>The mod folders' listings this check read, for the checklist built from it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Preflight.ModFiles? Files { get; set; }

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

    public static SetupReport Run(Instance inst, string profileName, Workspace? ws = null, Action<string>? progress = null)
    {
        var clock = Stopwatch.StartNew();
        var lap = 0.0;
        void Say(string what)
        {
            var now = clock.Elapsed.TotalSeconds;
            progress?.Invoke($"setup check: {what} ({now - lap:0.0} s, {now:0.0} s so far)");
            lap = now;
        }
        var r = new SetupReport { Taken = DateTime.Now.ToString("s"), Profile = profileName };
        var profile = inst.Profile(profileName);
        // the mod list read once (it was read again for every optional tool's disabled copies)
        var mods = profile.ModList();
        var enabled = mods.Where(m => m.Enabled && !m.Separator).Select(m => m.Name).ToList();
        var disabled = mods.Where(m => !m.Enabled && !m.Separator).Select(m => m.Name).ToList();
        Say($"read the mod list: {enabled.Count} mods enabled, {disabled.Count} disabled");
        // each mod folder's listing read once for every file asked about (21 Dec: ~45,000 single lookups over 4,225 mods
        // took 11 of init's 13 s)
        var files = r.Files = new ModFiles(inst.ModsDir);
        // enabled mods that ship a file (highest priority first: the one that wins)
        List<string> With(string rel) => enabled.AsEnumerable().Reverse().AsParallel().AsOrdered().Where(m => files.Has(m, rel)).ToList();
        List<string> Disabled(string rel) => disabled.AsParallel().AsOrdered().Where(m => files.Has(m, rel)).ToList();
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
        Say("1 of 6: MO2 instance and profile");
        var mo2 = Mo2Running(inst);
        var gameRunning = new[] { "SkyrimSE", "SkyrimVR", "skse64_loader", "sksevr_loader" }.Any(n => Process.GetProcessesByName(n).Length > 0);
        if (mo2 != null || gameRunning)
            Add("running", "required", "MO2 / the game running", "warn", $"{mo2}{(mo2 != null && gameRunning ? " and " : "")}{(gameRunning ? "the game" : "")} running",
                "reading is fine; every install refuses until both are closed", "close them before installs");

        var vr = inst.IsVr;
        var exeName = vr ? "SkyrimVR.exe" : "SkyrimSE.exe";
        var exe = Path.Combine(inst.GamePath, exeName);
        var runtime = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion?.Replace(", ", ".") : null;
        Add("game", "required", vr ? "Skyrim VR" : "Skyrim SE / AE", runtime != null ? "ok" : "missing", runtime != null ? $"{exeName} {runtime}" : $"no {exeName} in {inst.GamePath}",
            "every runtime check (SKSE, Address Library, DLLs)");

        var parts = runtime?.Split('.') ?? [];
        var sksePrefix = vr ? "sksevr" : "skse64";
        var loaderName = $"{sksePrefix}_loader.exe";
        var skseDll = parts.Length >= 3 ? $"{sksePrefix}_{parts[0]}_{parts[1]}_{parts[2]}.dll" : null;
        string? Loader(string dir) => File.Exists(Path.Combine(dir, loaderName))
            ? FileVersionInfo.GetVersionInfo(Path.Combine(dir, loaderName)).FileVersion?.Replace(", ", ".") : null;
        var skseOk = skseDll != null && File.Exists(Path.Combine(inst.GamePath, skseDll)) && File.Exists(Path.Combine(inst.GamePath, loaderName));
        var loaderVersion = Loader(inst.GamePath);
        // Root Builder (C14): an enabled mod's Root\ folder is copied or linked into the game folder when the game starts
        var skseRoot = skseOk || skseDll == null ? null
            : With($"Root/{skseDll}").FirstOrDefault(m => files.Has(m, $"Root/{loaderName}"));
        if (skseRoot != null) loaderVersion = Loader(Path.Combine(inst.ModsDir, skseRoot, "Root"));
        // the file that really is not there, by its name (first-user test 23 Dec: only the loader was gone, the message named the DLL)
        var skseGone = string.Join(" and ", new[] { skseDll, loaderName }.Where(f => f != null && !File.Exists(Path.Combine(inst.GamePath, f))));
        Add("skse", "required", vr ? "SKSEVR" : "SKSE64", skseOk || skseRoot != null ? "ok" : "missing",
            skseOk ? $"{skseDll}, loader {loaderVersion}"
                : skseRoot != null ? $"{skseDll}, loader {loaderVersion}, in the Root folder of the mod {skseRoot} (Root Builder)"
                : runtime == null ? $"the game version is unknown (no {exeName} in the game folder), so the SKSE build cannot be checked"
                : $"no {skseGone} for game version {runtime}: not in the game folder, nor in an enabled mod's Root folder " +
                  "(fine if a mod puts SKSE there when the game starts)",
            vr ? "every SKSEVR plugin" : "every SKSE plugin, Concord Companion", runtime == null ? "fix the game folder first" : $"install the {(vr ? "SKSEVR" : "SKSE")} build for game version {runtime} (skse.silverlock.org)");

        if (runtime != null)
        {
            var v = runtime.Replace('.', '-');
            var lib = vr ? $"SKSE/Plugins/version-{v}.csv"
                : string.CompareOrdinal(runtime, "1.6") >= 0 ? $"SKSE/Plugins/versionlib-{v}.bin" : $"SKSE/Plugins/version-{v}.bin";
            var al = With(lib);
            Add("address_library", "required", vr ? "VR Address Library for SKSEVR" : "Address Library for SKSE Plugins", al.Count > 0 ? "ok" : "missing",
                al.Count > 0 ? $"{Path.GetFileName(lib)} from {al[0]}" : $"no {Path.GetFileName(lib)} in an enabled mod",
                vr ? "SKSEVR plugins built on VR Address Library" : "SKSE plugins built on Address Library (most of them, and Concord Companion)",
                vr ? "Nexus 58101, VR Address Library for SKSEVR" : "Nexus 32444, the file for this runtime");
        }

        Say("2 of 6: MO2 / game running, game version, SKSE, Address Library");
        // recommended, not required (the user 21 Dec): not found is a row of what it adds, never a block; crashes, SKSE
        // plugins, saves, logs and the Nexus facts run without it
        var found = HouseCarl.HouseCarlClient.Locate(inst.ModsDir);
        var passed = string.Concat(found.Notes.Select(n => $"; {n}"));
        if (found.Where == HouseCarl.HouseCarlClient.SwitchedOff)
            Add("housecarl", "stages", "houseCARL (recommended, not required)", "off", HouseCarl.HouseCarlClient.OffDetail(),
                "the plugin check (records, every plugin checked), script decompiling, BSA reading, record writes");
        else if (found.Path is not { } hc)
            Add("housecarl", "stages", "houseCARL (recommended, not required)", "info", $"not found{passed}",
                "the plugin check (records, every plugin checked), script decompiling, BSA reading, record writes",
                $"{ToolFinder.Missing("housecarl")} (AI app users: or add it to your AI app) - until then everything else runs: " +
                "crashes, SKSE plugins, saves, logs, which mod wins, updates and the Nexus facts (README: 'Before records has run')");
        else if (ToolStarted.Check(ToolFinder.Get("housecarl"), hc) is { Ok: false } bad)
            // there, but it cannot be used: not Found, so the full check leaves its steps out
            Add("housecarl", "stages", "houseCARL (recommended, not required)", "info", $"found in {found.Where}, but it does not start: {bad.Line} ({hc}){passed}",
                "the plugin check (records, every plugin checked), script decompiling, BSA reading, record writes",
                DotNet.For("houseCARL", hc) is { State: "missing" } net ? net.Text : "install it again: drop houseCARL's zip on Concord's window, or concord tools install <zip>");
        else
        {
            var hv = FileVersionInfo.GetVersionInfo(hc).ProductVersion?.Split('+')[0] ?? "?";
            var same = hv.Split('.').Take(2).SequenceEqual(TestedHouseCarl.Split('.').Take(2));
            // houseCARL reads the instance from its own houseCARL.user.json, else from the variable Concord gives it
            var own = HouseCarlOwnInstance(hc);
            var otherInstance = own != null && !SamePath(own, inst.Path);
            Add("housecarl", "stages", "houseCARL (recommended, not required)", same && found.Notes.Count == 0 ? "ok" : "warn",
                $"{hv} (tested with {TestedHouseCarl}), found in {found.Where}: {hc}; MO2 instance: " +
                (otherInstance ? $"this workspace's (houseCARL's own setting is {own}; Concord starts it with this one and leaves yours as it is)" : own != null ? $"houseCARL's own setting, {own}" : $"this workspace's, given by Concord when it starts houseCARL") + passed,
                "records, script decompiling, BSA reading, record writes; Nexus lookups without a browser",
                !same ? "a different houseCARL release: run `concord records` and check its output before relying on it"
                : found.Notes.Count > 0 ? "concord tools set housecarl <path> for the new place, or concord tools forget housecarl" : null);
        }
        if (found.Path != null) r.Checks[^1] = r.Checks[^1] with { Update = ToolNewer.RowFor(ToolFinder.Get("housecarl"), found.Path) };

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

        Say("3 of 6: houseCARL, free space");
        // ---------- what the stages use ----------
        var snDetail = Enabled("SKSE/Plugins/SkyrimNet.dll", "SkyrimNet", out var snStatus);
        Add("skyrimnet", "stages", "SkyrimNet", snStatus, snDetail, "S8 SkyrimNet layer, S9 bridges, S10 Chronicle (S1-S7 work without it)");

        // the same places PapyrusCompiler.FindStock searches, without building the virtual Data folder
        var compiler = Path.Combine(inst.GamePath, "Papyrus Compiler", "PapyrusCompiler.exe");
        var sourceDirs = new[] { Path.Combine(inst.DataDir, "Scripts", "Source"), Path.Combine(inst.DataDir, "Source", "Scripts") }.Where(Directory.Exists)
            .Concat(enabled.AsParallel().AsOrdered().SelectMany(m => new[] { "Scripts/Source", "Source/Scripts" }.Where(rel => files.Has(m, rel, dir: true))
                .Select(rel => Path.Combine(inst.ModsDir, m, rel))))
            .ToList();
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
        // enabled but older than Concord: "warn" (the window says Check), not "info" (it said Not found for an enabled companion)
        var liveStatus = bridgeStatus == "ok" && companion.Count > 0 && unlocked.Count == 0 && companionNote == null ? "ok"
            : companion.Count > 0 && companionNote != null && unlocked.Count == 0 ? "warn" : "info";
        if (vr) Add("live_menus", "stages", "MCM Bridge + Concord Companion", "info", Live.Companion.NotForVr, "`concord live`: not on Skyrim VR");
        else Add("live_menus", "stages", "MCM Bridge + Concord Companion", liveStatus,
            $"{bridgeDetail}; companion {(companion.Count > 0 ? $"{companionVersion ?? "(no version)"} enabled" : "not enabled")}" +
            // a "warn" row carries the note as its fix: said once, not in the detail too (no-AI re-test 21 Dec, B9)
            $"{(companionNote != null && liveStatus != "warn" ? $" - {companionNote}" : "")}{(unlocked.Count > 0 ? $"; MCM Unlocked hosts the menus ({unlocked[0]}) - it excludes MCM Bridge" : "")}",
            "`concord live`: every MCM option's live value, range and items read in game; apply settings through their own handlers",
            liveStatus == "ok" ? null : liveStatus == "warn" ? companionNote
                : bridgeStatus == "missing" ? "only for people who already have MCM Bridge: its Nexus page is hidden at the moment and https://github.com/Wuerfelhusten/MCM-Bridge has no download"
                : "a test / delivery profile with MCM Bridge as the MCM host and the companion enabled (never on an existing Bridge-less save)");

        Say("4 of 6: SkyrimNet, Papyrus compiler and sources, Creation Kit, MCM Memory / Recorder / Bridge, Concord Companion");
        // ---------- testing and diagnosis (S11) ----------
        var dbDetail = Enabled("SKSE/Plugins/devbench.dll", "DevBench", out var dbStatus);
        var dbConfig = With("SKSE/Plugins/devbench/config.json").Select(m => Path.Combine(inst.ModsDir, m, "SKSE", "Plugins", "devbench", "config.json")).FirstOrDefault();
        var serverOn = dbConfig != null && JsonNode.Parse(File.ReadAllText(dbConfig))?["enabled"]?.GetValue<bool>() != false;
        Add("devbench", "testing", "DevBench (live game bench)", dbStatus == "ok" && serverOn ? "warn" : dbStatus == "missing" ? "info" : "ok",
            dbStatus != "ok" ? dbDetail : $"{dbDetail}; server {(serverOn ? "ON - any web page can reach it while the game runs (no auth)" : "off")}",
            "S11 tests driven from Claude: console, Papyrus calls, screenshots, recordings",
            serverOn ? "switch \"enabled\" off in its config.json (game closed) outside test sessions" : null);

        var resaver = Verify.ReSaver.Find(null, inst.Path);
        var rsBad = resaver != null && ToolStarted.Check(ToolFinder.Get("resaver"), resaver) is { Ok: false } rb ? rb.Line : null;
        Add("resaver", "testing", "ReSaver++ (offline save tool)", resaver != null && rsBad == null ? "ok" : "info",
            rsBad != null ? $"{resaver} is there, but it does not start: {rsBad}" : resaver != null ? $"{resaver}{(Verify.ReSaver.Version(resaver) is { } rv ? $" (version {rv})" : "")}" : "not found (looked in the file you set, Concord's tools folder, a ReSaver++ or ReSaverPP folder next to Concord's, CONCORD_RESAVER, MO2's list of programs and PATH)",
            "`concord saves`: its Papyrus report of a COPY of a save (threads, suspended stacks, unattached / undefined instances, floods) beside " +
            "Concord's own checks; `concord saves clean`: a cleaned COPY after your yes",
            resaver == null ? Verify.ReSaver.Where : rsBad != null ? "install it again: drop its zip on Concord's window" : null);

        var ffmpeg = FindFfmpeg();
        var ffBad = ffmpeg.Path != null && ToolStarted.Check(ToolFinder.Get("ffmpeg"), ffmpeg.Path) is { Ok: false } fb ? fb.Line : null;
        Add("ffmpeg", "testing", "ffmpeg", ffmpeg.Path != null && ffBad == null ? "ok" : "info",
            (ffBad != null ? $"{ffmpeg.Path} is there, but it does not start: {ffBad}" : ffmpeg.Path != null ? $"{ffmpeg.Path} (found in {ffmpeg.Where})" : "not found (Concord's tools folder, concord tools set, PATH)") +
            string.Concat(ffmpeg.Notes.Select(n => $"; {n}")),
            "frames from DevBench recordings (S11 video checks)",
            ffmpeg.Path == null ? $"{ToolFinder.Missing("ffmpeg")}, or winget install Gyan.FFmpeg" : null);

        var crashDetail = Enabled("SKSE/Plugins/CrashLogger.dll", "Crash Logger", out var crashStatus);
        if (crashStatus != "ok" && Enabled("SKSE/Plugins/Trainwreck.dll", "Trainwreck", out var trainwreck) is var train && trainwreck == "ok") (crashDetail, crashStatus) = ($"Trainwreck {train}", trainwreck);
        // the logging check looks at Overwrite and the game's own folder too, so this one does
        foreach (var (dll, name) in new[] { ("CrashLogger.dll", "Crash Logger"), ("Trainwreck.dll", "Trainwreck") })
            foreach (var (dir, place) in new[] { (inst.OverwriteDir, "Mod Organizer's Overwrite"), (inst.DataDir, "the game folder") })
                if (crashStatus != "ok" && File.Exists(Path.Combine(dir, "SKSE", "Plugins", dll))) (crashDetail, crashStatus) = ($"{name} in {place}", "ok");
        if (crashStatus != "ok" && Verify.LoggingCheck.NetFrameworkFor(runtime) && Verify.LoggingCheck.NetFramework.Any(f => With(f).Count > 0 || File.Exists(Path.Combine(inst.DataDir, f))))
            (crashDetail, crashStatus) = (".NET Script Framework is enabled; it writes its crash logs into its own folder, which Concord does not read", "ok");
        // Crash Logger writes crash-<date>.log into the SKSE log folder unless its INI names another directory; Trainwreck
        // writes <date>.log into its Crashlogs subfolder
        var crashDir = Path.Combine(Verify.GameLogs.DefaultMyGames(inst), "SKSE");
        var crashLogs = Verify.CrashLogs.Files(crashDir);
        var newest = crashLogs.Select(File.GetLastWriteTime).DefaultIfEmpty().Max();
        Add("crash_logger", "testing", "Crash Logger", crashStatus == "missing" ? "info" : crashStatus,
            $"{crashDetail}; {crashLogs.Count} crash logs in {crashDir}{(crashLogs.Count > 0 ? $", newest {newest:yyyy-MM-dd HH:mm}" : "")}",
            "S11 crash triage (which DLL / script / record each crash points at)");

        var loot = Deps.Loot.DefaultMasterlist(inst);
        var lootDate = File.GetLastWriteTime(loot);
        Add("loot", "stages", "LOOT masterlist", !File.Exists(loot) ? "info" : Util.Ages.WholeDays(lootDate) > 30 ? "warn" : "ok",
            File.Exists(loot) ? $"{loot} ({lootDate:yyyy-MM-dd}, {Util.Ages.Old(lootDate)})" : $"no LOOT data for {(vr ? "Skyrim VR" : "Skyrim Special Edition")}",
            "S1 health / S4 facts: LOOT's known problems per plugin (dirty edits, incompatibilities, requirements) - `concord loot`",
            File.Exists(loot) ? "run LOOT once to refresh it (Concord only reads LOOT's copy)" : "run LOOT once so it downloads its list of known problems (the masterlist)");

        // Nexus facts: houseCARL's keyless Nexus tools (no API key); only how old the last read is, setup asks no website
        var nexus = ws == null ? null : Deps.NexusFacts.Read(ws.StateDir);
        Add("nexus", "stages", "Nexus facts", nexus == null ? "info" : "ok",
            nexus == null ? "not read yet" : $"{Deps.NexusFacts.Day(nexus)}: {nexus.Linked} linked mods - {Deps.NexusFacts.Summary(nexus).Split(" - ", 2)[1]}",
            "S1 health / S4 maintenance / S12 updates: each installed file's verdict on Nexus, page updates, Nexus requirements - `concord nexus` (extract runs it, cached a day)",
            nexus == null ? "concord nexus (needs an internet connection; any MO2 profile may be selected)" : null);

        var java = OnPath("java.exe");
        Add("java", "testing", "Java (only for FallrimTools' old Java ReSaver)", java != null ? "ok" : "info", java ?? "not on PATH",
            "not needed for ReSaver++ (resaverpp-cli.exe, its own line above): only the older Java ReSaver of FallrimTools runs on it");

        // the Your tools page's other tools (toolscheck020): git, 7-Zip, WHAM, the MO2 plugins, SkyLink AI
        r.Checks.AddRange(ToolChecks.Run(inst, (rel, label) => { var d = Enabled(rel, label, out var st); return (st, d); }));

        Say("5 of 6: DevBench, ReSaver++, ffmpeg, Crash Logger, LOOT, Nexus, Java, git, 7-Zip, WHAM, MO2 plugins, SkyLink AI");
        // ---------- setup questions ----------
        if (ws != null)
        {
            var answers = Decide.Questions.Answers(ws);
            foreach (var q in Decide.Questions.All(ws).Where(q => q.Stage == "S0"))
                if (!answers.ContainsKey(q.Id) && Decide.Questions.Applies(q, [], [], enabled, answers))
                    r.OpenQuestions.Add($"{q.Id}: {q.Text}");
        }
        Say("6 of 6: setup questions");
        return r;
    }

    /// <summary>Which files and folders mod folders hold: each folder on the way (the mod's top folder, SKSE, SKSE\Plugins,
    /// Scripts) listed once, so a file asked about in every mod costs no disk read in a mod without its folder; a name
    /// found is confirmed once with File.Exists / Directory.Exists, so the answers are theirs.</summary>
    internal sealed class ModFiles(string modsDir)
    {
        // the mods are asked side by side (listing 4,225 folders one by one took 3 s): a folder two threads list at once
        // is listed twice, with the same answer
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>?> _listed = new(StringComparer.OrdinalIgnoreCase);
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _asked = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>How many folders were listed and paths asked (tests).</summary>
        public int Listed => _listed.Count;
        public int Asked => _asked.Count;

        public bool Has(string mod, string rel, bool dir = false)
        {
            var parts = rel.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            var at = Path.Combine(modsDir, mod);
            for (var i = 0; i < parts.Length; i++)
            {
                // a folder that cannot be listed (Grok p361): ask the disk for the path itself, as before the listing
                if (List(at) is not { } names) break;
                if (!names.Contains(parts[i])) return false;
                at = Path.Combine(at, parts[i]);
            }
            var full = Path.Combine([modsDir, mod, .. parts]);
            return _asked.GetOrAdd((dir ? "dir|" : "file|") + full, _ => dir ? Directory.Exists(full) : File.Exists(full));
        }

        private HashSet<string>? List(string dir)
        {
            if (_listed.TryGetValue(dir, out var names)) return names;
            try { names = new HashSet<string>(Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { names = null; }
            return _listed[dir] = names;
        }
    }

    /// <summary>The setup questions are the AI side's (mapping budget, sub-agents, prompt packs): said plainly so a user
    /// without an AI app knows they can leave them (rel012 dogfood, 21 Dec).</summary>
    public const string QuestionsAreForAi = "these are for setting Concord up with an AI app (your AI app asks them); " +
                                            "without an AI app you can ignore them";

    public static string Render(SetupReport r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# Concord setup check (S0) - {r.Profile}, {r.Taken}").AppendLine();
        sb.AppendLine(r.Blocked ? "**Something Concord needs is missing - see the required checks.**" : "Everything Concord needs is there.").AppendLine();
        foreach (var g in r.Checks.GroupBy(c => c.Group))
        {
            sb.AppendLine($"## {g.Key switch { "required" => "Required", "stages" => "Used by the stages", "tools" => "Other tools", _ => "Testing and diagnosis" }}").AppendLine();
            sb.AppendLine("| Check | Status | Found | Enables | To do |").AppendLine("|---|---|---|---|---|");
            foreach (var c in g)
                sb.AppendLine($"| {c.Name} | {c.Status} | {c.Detail.Replace("|", "/")} | {c.Enables} | {c.Fix ?? ""} |");
            sb.AppendLine();
        }
        if (r.OpenQuestions.Count > 0)
        {
            sb.AppendLine("## Setup questions not answered yet (`concord ask status`)").AppendLine();
            sb.AppendLine(QuestionsAreForAi).AppendLine();
            foreach (var q in r.OpenQuestions) sb.AppendLine($"- {q}");
        }
        return sb.ToString();
    }

    /// <summary>The MO2 instance houseCARL's own settings name (Mo2InstanceDir in houseCARL.user.json beside its exe or in
    /// HOUSECARL_DATA_DIR), or null: then it takes the one Concord passes it.</summary>
    public static string? HouseCarlOwnInstance(string exe)
    {
        foreach (var dir in new[] { Environment.GetEnvironmentVariable("HOUSECARL_DATA_DIR"), Path.GetDirectoryName(exe) })
            try
            {
                if (dir is { Length: > 0 } && File.Exists(Path.Combine(dir, "houseCARL.user.json")) &&
                    JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "houseCARL.user.json")))?["Mo2InstanceDir"] is JsonValue v &&
                    v.TryGetValue<string>(out var s) && s.Length > 0) return s;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        return null;
    }

    /// <summary>ffmpeg.exe: the path set with `concord tools set ffmpeg`, Concord's tools folder, PATH.</summary>
    public static ToolFinder.Found FindFfmpeg() => ToolFinder.Find("ffmpeg", ("PATH", () => OnPath("ffmpeg.exe")));

    internal static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static string? OnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(d => Path.Combine(d, exe)).FirstOrDefault(File.Exists);
}
