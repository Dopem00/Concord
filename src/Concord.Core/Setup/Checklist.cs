using System.Runtime.InteropServices;
using Concord.Core.Mo2;

namespace Concord.Core.Setup;

/// <summary>One row of the Get ready checklist (M22). Need: required (blocks the window's Next until done) | suggested.
/// Section: required | ai_app ("For your AI app") | concord ("For Concord"). Modes: the modes that show it (ai, solo).
/// App: the AI app the row is for. Status: ok (found / done) | warn (there, with a note in Fix) | missing | todo (an AI-app
/// step not done yet) | off (installed, switched off). Adds: what it adds, in plain words; Without: what still works
/// without it; Fix: what to do ("Do this:"); Link: its page; Action: the Concord command that does it (connect, tools set),
/// when one does; FoundIn: where it was found; Part: the connect part of an AI-app row (server | plugin | guide | housecarl);
/// Recommended: a suggested row Concord recommends above the others (houseCARL: recommended, not required; the user 21 Dec).</summary>
public sealed record ChecklistRow(string Id, string Need, string Section, List<string> Modes, string Name, string Status, string Detail, string Adds,
    string? App = null, string? Fix = null, string? Link = null, string? Without = null, string? Action = null, string? FoundIn = null, string? Part = null,
    bool Recommended = false)
{
    /// <summary>The .NET the program needs, and whose it runs on (null: none); tooldrop_1224.</summary>
    public DotNet.Runtime? Runtime { get; init; }
    /// <summary>The tool's archive lying in Concord's tools folder, not unpacked, while its program is not found.</summary>
    public string? ZipHere { get; init; }
    /// <summary>A newer version, and the version before (0.2.4); null where Concord has no place to look.</summary>
    public ToolNewer.Row? Update { get; init; }
    /// <summary>"Install it for me": what concord tools get would download (null: the tool is there, or Concord has no download for it).</summary>
    public ToolGet.Offer? Get { get; init; }
}

/// <summary>A row this mode does not show, and why.</summary>
public sealed record HiddenRow(string Id, string Name, string Why);

/// <summary>`concord setup --json [--mode ai|solo]`: the checklist per mode (M22), the mode and where it came from (M24),
/// the AI apps found (read only), plus the S0 preflight's own checks and open questions as before.</summary>
public sealed class Checklist
{
    public string Taken { get; set; } = "";
    public string Profile { get; set; } = "";
    /// <summary>ai (Window and AI app (both)) or solo (Window only).</summary>
    public string Mode { get; set; } = "solo";
    /// <summary>Why this mode: "--mode", or what the detection found.</summary>
    public string ModeSource { get; set; } = "";
    /// <summary>The AI apps the checklist adds rows for (AI mode: --apps, else the one-click apps found).</summary>
    public List<string> Apps { get; set; } = [];
    public int RequiredTotal { get; set; }
    public int RequiredDone { get; set; }
    public int RequiredLeft => RequiredTotal - RequiredDone;
    public bool Blocked => RequiredLeft > 0;
    public List<ChecklistRow> Rows { get; set; } = [];
    public List<HiddenRow> Hidden { get; set; } = [];
    public List<AiApp> AiApps { get; set; } = [];
    /// <summary>The S0 preflight's checks (concord setup without --json: state\setup.json).</summary>
    public List<SetupCheck> Checks { get; set; } = [];
    public List<string> OpenQuestions { get; set; } = [];
    /// <summary>This concord.exe and its version: the program the connect rows add to an app.</summary>
    public ConcordInfo Concord { get; set; } = new(Environment.ProcessPath ?? "", Live.CompanionPackage.ConcordVersion());

    public sealed record ConcordInfo(string Exe, string Version);

    /// <summary>The list's size: enabled mods and active plugins of the profile (null: its files could not be read). The
    /// window's first-check step gives its time estimate from these; without them it said "several minutes the first
    /// time" for a 22-minute check (no-AI test 21 Dec, finding 11).</summary>
    public ListCounts? Counts { get; set; }

    public sealed record ListCounts(int Mods, int Plugins);

    /// <summary>The counts of a profile, or null when its lists cannot be read.</summary>
    public static ListCounts? CountsOf(Func<Mo2.Profile> profile)
    {
        try { var p = profile(); return new(p.EnabledModsLowToHigh().Count, p.Plugins().Count(x => x.Active)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    public static readonly string[] ModeNames = ["ai", "solo"];

    /// <summary>A row counts as done: ok, or there with a note.</summary>
    public static bool Done(ChecklistRow r) => r.Status is "ok" or "warn";

    /// <summary>M24: the mode given, else ai when an AI app already has Concord, else solo.</summary>
    public static (string Mode, string Source) ResolveMode(string? given, IReadOnlyList<AiApp> apps)
    {
        if (given is { Length: > 0 })
        {
            var m = given.Trim().ToLowerInvariant();
            if (!ModeNames.Contains(m)) throw new ArgumentException($"--mode {given}: use ai (Window and AI app (both)) or solo (Window only)");
            return (m, "--mode");
        }
        var with = apps.Where(a => a.Concord == true).Select(a => a.Name).ToList();
        return with.Count > 0 ? ("ai", $"an AI app already has Concord: {string.Join(", ", with)}") : ("solo", "no AI app has Concord yet");
    }

    /// <param name="mo2Button">Mo2Button.Row, or null: no such row</param>
    /// <param name="guideOld">Codex has skills another version of Concord copied (Connect.CodexGuideOld)</param>
    /// <param name="concordExe">this concord.exe: an app's "concord" server that starts another one is "warn", not done</param>
    public static Checklist Build(SetupReport pre, Instance inst, string? mode, IReadOnlyList<AiApp> apps, IReadOnlyCollection<string>? pickedApps = null,
        string? concordExe = null, ChecklistRow? mo2Button = null, bool guideOld = false)
    {
        var (m, source) = ResolveMode(mode, apps);
        var c = new Checklist { Taken = pre.Taken, Profile = pre.Profile, Mode = m, ModeSource = source, AiApps = apps.ToList(), Checks = pre.Checks, OpenQuestions = pre.OpenQuestions };
        SetupCheck? Pre(string id) => pre.Checks.FirstOrDefault(x => x.Id == id);
        List<string> both = ["ai", "solo"], aiOnly = ["ai"];
        void Row(ChecklistRow r) { if (r.Modes.Contains(m)) c.Rows.Add(r); }
        // the preflight's status in checklist words: an optional tool's "info" (not there) is missing here
        static string St(SetupCheck? s) => s == null ? "missing" : s.Status == "info" ? "missing" : s.Status;

        // ---------- required, both modes ----------
        var win = OperatingSystem.IsWindowsVersionAtLeast(10) && RuntimeInformation.OSArchitecture == Architecture.X64;
        Row(new("windows", "required", "required", both, "Windows 10 or 11, 64-bit", win ? "ok" : "missing",
            $"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}", "Concord and the window run on it",
            Fix: win ? null : "Concord needs 64-bit Windows 10 or 11"));
        var net = Environment.Version.Major >= 10;
        Row(new("dotnet", "required", "required", both, ".NET 10 Runtime", net ? "ok" : "missing", $".NET {Environment.Version}",
            "Concord runs on it; it comes with the download", Fix: net ? null : "unzip the whole Concord download again", Link: "https://dotnet.microsoft.com/download/dotnet/10.0"));
        var mo2 = Pre("mo2");
        var sel = Pre("selected_profile");
        // reading works whatever MO2 has selected, so this is a note and no lock (first-user test 23 Dec)
        Row(new("mo2", "required", "required", both, "Mod Organizer 2 and the profile", mo2 == null ? "missing" : sel != null ? "warn" : "ok",
            mo2?.Detail + (sel != null ? $"; MO2 has the profile '{inst.SelectedProfile}' selected right now" : ""), "everything: Concord reads the list from MO2's profile",
            Fix: sel == null ? null : $"you can go on: Concord reads '{pre.Profile}' either way. Only the full check needs '{pre.Profile}' selected in Mod Organizer 2",
            Link: "https://www.nexusmods.com/skyrimspecialedition/mods/6194"));
        var vr = inst.IsVr;
        var game = Pre("game");
        Row(new("game", "required", "required", both, vr ? "Skyrim VR" : "Skyrim Special Edition / Anniversary Edition", St(game), game?.Detail ?? "",
            "every check of the game version (SKSE, Address Library, SKSE plugins)", Fix: game?.Status == "ok" ? null : "fix the game folder in MO2 (Settings)"));
        var skse = Pre("skse");
        Row(new("skse", "required", "required", both, vr ? "SKSEVR" : "SKSE64", St(skse), skse?.Detail ?? "", "every SKSE plugin; the SKSE plugins card",
            Fix: skse?.Status == "ok" ? null : skse?.Fix, Link: "https://skse.silverlock.org"));

        // ---------- the AI apps (AI mode) ----------
        var picked = m == "ai"
            ? (pickedApps is { Count: > 0 } ? pickedApps.Select(a => a.Trim().ToLowerInvariant()).ToList()
                : apps.Where(a => a.OneClick && (a.Found || a.Concord == true)).Select(a => a.Id).ToList())
            : [];
        foreach (var id in picked)
            if (!apps.Any(a => a.Id == id))
                throw new ArgumentException($"--apps {id}: not an AI app Concord knows ({string.Join(", ", apps.Select(a => a.Id))})");
        c.Apps = picked;
        var hc = HouseCarl.HouseCarlClient.Locate(inst.ModsDir);
        var hcOff = hc.Where == HouseCarl.HouseCarlClient.SwitchedOff;
        foreach (var app in apps.Where(a => picked.Contains(a.Id)))
        {
            var key = app.Id.Replace('-', '_');
            if (app.OneClick)
            {
                var elsewhere = app.Concord == true && concordExe != null && app.ConcordAt is { } at && !Setup.AiApps.Starts(at, concordExe);
                Row(new($"concord_in_{key}", "required", "required", aiOnly, $"Concord in {app.Name}", elsewhere ? "warn" : app.Concord == true ? "ok" : "todo",
                    elsewhere ? $"{app.Name} has a \"concord\" server that starts another Concord ({Setup.AiApps.Shown(app.ConcordAt!)}), not this one ({app.ConfigFile})"
                        : app.Concord == true ? $"added ({app.ConfigFile})" : $"not added yet ({app.ConfigFile})",
                    $"ask {app.Name} in plain words and it runs Concord's checks for you", App: app.Id,
                    Fix: elsewhere ? $"Replace it with this Concord? Only if you no longer use the other one ({Setup.AiApps.Shown(app.ConcordAt!)})"
                        : app.Concord == true ? null : $"Add Concord to {app.Name}",
                    Action: elsewhere ? $"connect {app.Id} --part server --replace" : $"connect {app.Id} --part server", Part: "server"));
                // a deleted Concord folder: Claude Code still names it, and loads nothing
                var pluginGone = app.PluginFrom is { } from && !Directory.Exists(from) ? from : null;
                var pluginOk = app.Plugin == true && pluginGone == null;
                if (app.Id == "claude-code")
                    Row(new("claude_code_plugin", "suggested", "ai_app", aiOnly, "Concord's skills and helpers for Claude Code", pluginOk ? "ok" : "todo",
                        pluginOk ? "installed (concord@concord)" : pluginGone != null ? $"added from a folder that is not there any more ({pluginGone})" : "not installed", "Claude Code knows Concord's steps: what to run, in which order, what to check",
                        App: app.Id, Fix: pluginOk ? null : $"Add Concord's plugin to Claude Code{(pluginGone != null ? " again" : "")}", Action: "connect claude-code --part plugin", Part: "plugin"));
                var guideOk = app.Guide == true && !guideOld;
                if (app.Id == "codex")
                    Row(new("codex_guide", "suggested", "ai_app", aiOnly, "Concord's skills and helpers for Codex", guideOk ? "ok" : app.Guide == true ? "warn" : "todo",
                        guideOk ? "copied" : app.Guide == true ? "copied by another version of Concord, some texts are different now. New texts (files you changed stay): concord connect codex --part guide --yes" : "not copied", "Codex knows Concord's steps: what to run, in which order, what to check",
                        App: app.Id, Fix: guideOk ? null : app.Guide == true ? "Copy Concord's skills to Codex again (files you changed yourself stay)" : "Add Concord's skills to Codex", Action: "connect codex --part guide", Part: "guide"));
                // the user's own houseCARL entry: there and working, but not "added" by Concord and no Remove (no action)
                var ownHc = app.HouseCarl == true && !app.HouseCarlByConcord;
                var hcGone = app.HouseCarl == true ? Setup.AiApps.GoneProgram(app.HouseCarlAt) : null;
                var hcOk = app.HouseCarl == true && hcGone == null;
                // switched off: nobody is asked to get it or add it
                if (!hcOff || app.HouseCarl == true) Row(new($"housecarl_in_{key}", "suggested", "ai_app", aiOnly, $"houseCARL in {app.Name}", hcOk ? "ok" : ownHc ? "warn" : "todo",
                    hcGone != null ? $"{app.Name} should start {hcGone}, but that file is not there any more{(ownHc ? ". Concord did not add this entry and leaves it alone" : app.Id == "codex" && hc.Path != null ? ". To add it again: concord connect codex --part housecarl --yes" : "")}"
                        : ownHc ? $"in {app.Name} already, your own entry{(app.HouseCarlAt is { } hcAt ? $" ({Setup.AiApps.Shown(hcAt)})" : "")}: Concord did not add it and leaves it alone"
                        : app.HouseCarl == true ? "added by Concord" : hc.Path != null ? "not added yet" : "houseCARL is not installed yet (see houseCARL below)",
                    "so your AI can use houseCARL directly: make patch plugins, fix records, look things up", App: app.Id,
                    Fix: hcOk ? null : ownHc ? $"Correct the \"housecarl\" entry in {app.ConfigFile}, or take it out"
                        : hc.Path != null ? $"Add houseCARL to {app.Name}{(hcGone != null ? " again" : "")}" : "get houseCARL first",
                    Link: "https://www.nexusmods.com/skyrimspecialedition/mods/181738", Action: hc.Path != null && !ownHc ? $"connect {app.Id} --part housecarl" : null, Part: "housecarl"));
            }
        }
        // the other apps found: lines to copy, never a write (Q9)
        if (m == "ai")
            foreach (var app in apps.Where(a => !a.OneClick && (a.Found || picked.Contains(a.Id))))
                Row(new($"concord_in_{app.Id.Replace('-', '_')}", "suggested", "ai_app", aiOnly, $"Concord in {app.Name}", app.Concord == true ? "ok" : "todo",
                    app.Concord == true ? $"added ({app.ConfigFile})" : $"lines to copy into {app.ConfigFile}",
                    $"ask {app.Name} in plain words and it runs Concord's checks for you", App: app.Id,
                    Fix: app.Concord == true ? null : "Show the lines, paste them into the file named, restart the app", Action: $"connect {app.Id} --print", Part: "server"));

        // ---------- for Concord, both modes ----------
        var hcPre = Pre("housecarl");
        Row(new("housecarl", "suggested", "concord", both, "houseCARL", hcOff ? "off" : hc.Path == null ? "missing" : St(hcPre),
            hcOff ? HouseCarl.HouseCarlClient.OffDetail() : hc.Path == null ? "Concord could not find housecarl-mcp.exe" : hcPre?.Detail ?? hc.Path,
            "houseCARL is a program of its own that Concord starts to check your plugins. No AI is needed for it. You gain the plugin check: your plugins' records read and every plugin checked (broken references, missing masters, faces that turn dark in the game); " +
            "your MCM menus' hotkeys; Nexus pages with very long file lists checked file by file",
            Fix: hcOff ? null : hc.Path == null ? "Download houseCARL and drop the zip on Concord's window. Do not run houseCARL-Setup.exe. It is only for AI apps. You have it already: Set file... and pick housecarl-mcp.exe in its server folder" : hcPre?.Fix,
            Link: "https://www.nexusmods.com/skyrimspecialedition/mods/181738",
            Without: "Recommended, not required. Crashes, saves, SKSE plugins, logs, which mod wins, updates and the daily Nexus facts work; " +
                     "the plugin check and your MCM menus' hotkeys are off",
            Action: hcOff ? "tools on housecarl" : hc.Path == null ? "tools set housecarl <path>" : null, FoundIn: hc.Path != null ? hc.Where : null, Recommended: true)
            { Runtime = hcOff ? null : DotNet.For("houseCARL", hc.Path, DotNet.HouseCarlNeeds), ZipHere = !hcOff && hc.Path == null ? ToolFinder.ZipHere("housecarl") : null,
              Get = ToolGet.OfferFor("housecarl", !hcOff && hc.Path == null ? "missing" : "ok"),
              Update = hcOff ? null : ToolNewer.RowFor(ToolFinder.Get("housecarl"), hc.Path) });
        var al = Pre("address_library");
        Row(new("address_library", "suggested", "concord", both, vr ? "VR Address Library for SKSEVR" : "Address Library for SKSE Plugins", St(al), al?.Detail ?? "the game version is unknown",
            "most SKSE plugins need it; the SKSE plugins card names it first when one does", Fix: al?.Status == "ok" ? null : "a mod: install it through Mod Organizer (the file for your game version)",
            Link: vr ? "https://www.nexusmods.com/skyrimspecialedition/mods/58101" : "https://www.nexusmods.com/skyrimspecialedition/mods/32444"));
        var rs = Pre("resaver");
        Row(new("resaver", "suggested", "concord", both, "ReSaver++", St(rs), rs?.Detail ?? "", "the Saves card's Papyrus report and \"Make a cleaned copy\"",
            Fix: rs?.Status == "ok" ? null : "Download ReSaver++ and drop the zip on Concord's window. You have it already: Set file... and pick resaverpp-cli.exe",
            Link: "https://www.nexusmods.com/skyrimspecialedition/mods/196293", Without: "Concord's own save checks still run; only the cleaned copy is off",
            Action: rs?.Status == "ok" ? null : "tools set resaver <path>",
            // where it was found ("the path you set": the window's Set by you, also after a drop; tooldrop020)
            FoundIn: rs?.Status == "ok" && Verify.ReSaver.Locate(inst.Path) is { Path: not null } rsAt ? rsAt.Where : null)
            { ZipHere = rs?.Status == "ok" ? null : ToolFinder.ZipHere("resaver") });
        var loot = Pre("loot");
        Row(new("loot", "suggested", "concord", both, "LOOT's list of known problems", St(loot), loot?.Detail ?? "", "LOOT's notes per plugin on the Plugin check card",
            Fix: loot?.Status == "ok" ? null : loot?.Fix, Link: "https://loot.github.io"));
        var cl = Pre("crash_logger");
        Row(new("crash_logger", "suggested", "concord", both, "Crash Logger", St(cl), cl?.Detail ?? "", "the Crashes card: which DLL, script or record each crash points at",
            Fix: St(cl) == "ok" ? null : "a mod: install it through Mod Organizer", Link: "https://www.nexusmods.com/skyrimspecialedition/mods/59818"));
        if (mo2Button != null) Row(mo2Button);
        var recorders = FreezeRecorders(inst, pre.Profile, pre.Files);
        Row(new("freeze_recorder", "suggested", "concord", both, "A freeze recorder (BlackBox, The Watcher, SkyrimDiag, Lean Crash Helper NG)",
            recorders.Count > 0 ? "ok" : "missing", recorders.Count > 0 ? string.Join(", ", recorders) : "none enabled",
            "hangs and freezes on the Crashes card, beside the crash logs", Fix: recorders.Count > 0 ? null : "a mod: install one through Mod Organizer"));
        var pc = Pre("papyrus_compiler");
        Row(new("papyrus_compiler", "suggested", "concord", both, "Papyrus compiler and script sources", St(pc), pc?.Detail ?? "",
            "compiling scripts (bridges, Chronicle) and reading script sources", Fix: pc?.Fix));
        var pit = Papyrus.PapyrusLint.FindPitfalls(Util.PrivatePack.Setting("pitfalls"));
        // its own program, not a copy run with Python: does it start
        string? pitBad = null;
        if (pit is { Prefix.Count: 0 } own && ToolStarted.Check(ToolFinder.Get("pitfalls"), own.Exe) is { Ok: false } bad)
            (pit, pitBad) = (null, $"{own.Exe} is there, but it does not start: {bad.Line}");
        Row(new("pitfalls", "suggested", "concord", both, "Papyrus Pitfalls", pit != null ? "ok" : "missing", pit?.Label ?? pitBad ?? "not found",
            "a check of your mods' scripts for patterns known to break saves or stall the game", Fix: pit != null ? null : ToolFinder.Missing("pitfalls"),
            Link: ToolFinder.Get("pitfalls").Page,
            Without: "the script check still runs Concord's own speed checks; only the Pitfalls patterns are left out",
            Action: pit != null ? null : "tools set pitfalls <path>") { ZipHere = pit != null ? null : ToolFinder.ZipHere("pitfalls") });
        var ck = Pre("creation_kit");
        Row(new("creation_kit", "suggested", "concord", both, "Creation Kit", St(ck), ck?.Detail ?? "",
            "only brings the Papyrus compiler and sources; Concord never starts it", Fix: St(ck) == "ok" ? null : "install the Creation Kit from Steam"));
        var mem = Pre("mcm_memory");
        Row(new("mcm_memory", "suggested", "concord", both, "MCM Memory", St(mem), mem?.Detail ?? "", "your live MCM values (its records)",
            Fix: St(mem) == "ok" ? null : "a mod: install it through Mod Organizer"));
        var live = Pre("live_menus");
        Row(new("live_menus", "suggested", "concord", both, "MCM Bridge and Concord Companion", St(live), live?.Detail ?? "",
            "every MCM option's live value, read in the game", Fix: live?.Fix));
        var db = Pre("devbench");
        Row(new("devbench", "suggested", "concord", aiOnly, "DevBench", St(db), db?.Detail ?? "", "your AI app can drive the running game for tests Concord writes",
            Fix: db?.Fix ?? (St(db) == "missing" ? "a mod: install it through Mod Organizer" : null)));
        var ff = Pre("ffmpeg");
        Row(new("ffmpeg", "suggested", "concord", aiOnly, "ffmpeg", St(ff), ff?.Detail ?? "", "frames from DevBench recordings", Fix: ff?.Fix,
            Action: St(ff) == "ok" ? null : "tools set ffmpeg <path>") { ZipHere = St(ff) == "ok" ? null : ToolFinder.ZipHere("ffmpeg") });
        if (m == "solo")
            c.Hidden.AddRange([
                new("devbench", "DevBench", "only Run a test in the game and AI apps use it"),
                new("ffmpeg", "ffmpeg", "only an AI app uses it"),
                new("skylink", "SkyLink AI", "only an AI app uses it"),
                new("mo2_agent_control", "MO2 Agent Control", "only an AI app uses it"),
            ]);

        var req = c.Rows.Where(r => r.Need == "required").ToList();
        c.RequiredTotal = req.Count;
        c.RequiredDone = req.Count(Done);
        return c;
    }

    /// <summary>The freeze / crash recorders enabled in the profile (their SKSE plugins), and SkyrimDiag when its output
    /// folder is set. The mod folders were listed by the setup check already: asked again one by one, 4,000 mods took 0.9 s
    /// of its 2.</summary>
    internal static List<string> FreezeRecorders(Instance inst, string profile, Preflight.ModFiles? files = null)
    {
        files ??= new Preflight.ModFiles(inst.ModsDir);
        var found = new List<string>();
        List<string> enabled;
        try { enabled = inst.Profile(profile).ModList().Where(x => x.Enabled && !x.Separator).Select(x => x.Name).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return found; }
        foreach (var (label, dll) in new[] { ("BlackBox", "BlackBox.dll"), ("The Watcher", "TheWatcher.dll"), ("Lean Crash Helper NG", "LeanCrashHelperNG.dll"), ("SkyrimDiag", "SkyrimDiag.dll") })
            if (enabled.Any(mod => files.Has(mod, "SKSE/Plugins/" + dll))) found.Add(label);
        if (!found.Contains("SkyrimDiag") && Verify.SkyrimDiag.DefaultDir is { Length: > 0 } d && Directory.Exists(d)) found.Add("SkyrimDiag");
        return found;
    }

    /// <summary>The console's print: Required, then Suggested, the same rows as the JSON.</summary>
    public static string Render(Checklist c)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"checklist ({(c.Mode == "ai" ? "Window and AI app (both)" : "Window only")}, {c.ModeSource})");
        sb.AppendLine($"Required: {c.RequiredDone} of {c.RequiredTotal} done{(c.Blocked ? $" - {c.RequiredLeft} left" : "")}");
        foreach (var r in c.Rows.Where(r => r.Need == "required")) Line(r);
        foreach (var section in new[] { ("", "Recommended (not required)"), ("ai_app", "Suggested for your AI app"), ("concord", "Suggested for Concord") })
        {
            var rows = c.Rows.Where(r => r.Need == "suggested" && (section.Item1 == "" ? r.Recommended : !r.Recommended && r.Section == section.Item1)).ToList();
            if (rows.Count == 0) continue;
            sb.AppendLine($"{section.Item2}:");
            foreach (var r in rows) Line(r);
        }
        if (c.Hidden.Count > 0) sb.AppendLine($"Not shown: {string.Join(", ", c.Hidden.Select(h => h.Name))} (you do not need them to start)");
        return sb.ToString();

        void Line(ChecklistRow r)
        {
            sb.AppendLine($"  [{r.Status}] {r.Name}: {r.Detail}");
            if (r.Fix != null) sb.AppendLine($"        Do this: {r.Fix}{(r.Action != null ? $" (concord {r.Action})" : "")}");
        }
    }
}
