using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>What Concord Desktop's cards and Running page read (lane guiclib1220): the exit codes, status --json, and the
/// capability names of these additions.</summary>
public static partial class Program
{
    /// <summary>The exit codes (M16): 0 ok; 1 failed; 2 ran but found something blocking (warnings); 3 busy - another
    /// Concord command held the workspace lock past the wait (nothing was done; run it again later); 4 stopped by the
    /// cancel file (finished steps keep their files, the rest did not run).</summary>
    internal static class ExitCodes
    {
        public const int Ok = 0, Failed = 1, Warnings = 2, Busy = 3, Stopped = 4;
    }

    /// <summary>The capability names of these additions (`capabilities --json` lists them beside the setup ones): offline
    /// (M17), progress-jsonl (M3), cancel-file (M15), exit-busy (M16), status-json (M2), known fixes in crashes.json and
    /// skse-dlls.json (M4, M8), saves\list.json (M7), latest per update row (M10), the save-clean ledger entry (M19), the
    /// jsonl end event's "error" key for a known end (error-keys: no-saves).</summary>
    internal static readonly string[] GuiRunCapabilities =
        ["offline", "progress-jsonl", "cancel-file", "exit-busy", "status-json", "crashes-known-fixes", "dlls-known-fixes", "saves-list-json", "updates-latest", "ledger-save-clean", "error-keys", "logs-folder",
         // 0.2.0: concord nexus find-file / dependents, the two Nexus lookups built in (lane wham021)
         "nexus-lookup"];

    /// <summary>The full version's additions (lanes C, D, E and the full integration): Concord Desktop shows a later screen
    /// only when the concord.exe beside it names that screen's capability.</summary>
    internal static readonly string[] FullCapabilities =
        ["tools-install", "tools-json", "tools-update", "tools-off", "conflicts-summary", "hotkeys-summary", "decisions-json", "devbench", "perf", "perf-status-json",
         "session-list-json", "update-status-json", "update-accept-why",
         // the SkySteward port's cards (lane guistewardcards1221): patches local/pool/fomod, catalog --format json, patch
         // search records, patches age, installs show --json, author reading, patch tracking
         "steward-patches", "steward-catalog", "steward-search", "steward-age", "installs-json", "steward-author", "steward-tracking",
         // the write side's first steps (lane concordwrite1221): fixit --json; mo2 set / changes / undo with a preview
         "fixit", "mo2-set",
         // lane fix022: mo2 list (state\mo2-list.json), mo2 set --with-plugins
         "mo2-list",
         // lane startfresh_1224: workspace fresh / remove-data (--json, --expect)
         "workspace-fresh",
         // lane takeout: takeout MOD --json (state\takeout\MOD.json)
         "takeout",
         // lane fix022: fixit files (state\fixit-files.json)
         "fixit-files",
         // lane wontstart: wontstart (state\wontstart.json), wontstart off
         "wontstart",
         // lane nexus1: patches find (state\find-patches.json)
         "find-patches",
         // the Wave 1-2 cards (lane concord_desktop_wave2_ui): ledger since-good --json / mark-good, eslifier slots / check
         // (state\eslifier-*.json), darkface status / plan --json, itm status --json
         "ledger-since-good", "eslifier-slots", "darkface", "itm-json",
         // symptom list / ID --json (the Fix it page's "What do you see in the game?")
         "symptom",
         // the Wave 3-4 cards (lane concord_desktop_wave3_ui): the Navmesh page (navmesh check / show / preflight / plan nvpp:
         // state\navmesh\*.json), crash loop status / verify --json, health plan --json, bisect cell status --json
         "navmesh", "crash-loop-json", "health-plan-json", "bisect-cell-json",
         // the xEdit Checks card (lane concord_xfix_ui): xfix assets | stacked | keywords | gear | zrange | udr [--plan] --json
         "xfix-json",
         // the Maintenance card's navmesh patch part (lane w021-navstamp): navmesh status -> state\navmesh\patch-status.json
         "navmesh-stamps",
         // the window's Apply buttons (lane w021-winwrite): xfix write PORT [--apply] / changes / undo ID [--all] [--apply], the patch in
         // its own new mod folder with a ledger entry and an undo
         "xfix-write",
         // the Maintenance page's Recipes and Plugin update parts: recipe plan --file / apply / list --json / undo ID [--apply];
         // plugin update / write / changes --json / undo ID [--dry-run]
         "recipes", "plugin-update",
         // My Concord patches (lane refreshall): patches status | refresh [--apply] | changes --json | undo ID [--apply]
         "patches-refresh",
         // the Hotkeys page's Change key (lane w022-hotkeychange): hotkeys set / changes / undo / reapply
         "hotkeys-set",
         // the All settings page: settings page / change / changes / undo / reapply / export / compare
         "settings-page",
         // the Record clashes page (lane w022-clash-page): clashes read / mods / status / decide -> state\record-clashes*,
         // decisions\record-clashes.json
         "record-clashes",
         // its "Put mine back" (lane w022-clash-join): clashes fix [--yes | --drop], undone with xfix undo
         "record-clashes-fix",
         // the "What changed this place?" page (lane place): place NAME / --crash / --save -> state\place.json
         "place",
         // the "Put lost land back" page (lane landback024): land look / pick / status -> state\land-back.json, decisions\land-back.json;
         // land look --yes writes the patch, undone with xfix undo
         "land-back"];

    /// <summary>concord status --json (M2): the same facts as one JSON object on stdout, for a window's top bar and its
    /// "Check again": each step's and each card file's last time, the game and SKSE versions of the last DLL check, the
    /// Nexus answers' date and offline state, the next step, an open MO2 change, the workspace lock and a pending cancel.</summary>
    private static int StatusJson(Workspace ws)
    {
        string? When(string path) => File.Exists(path) ? File.GetLastWriteTime(path).ToString("s") : null;
        var o = new System.Text.Json.Nodes.JsonObject
        {
            ["workspace"] = ws.Root,
            ["instance"] = ws.Config.Instance,
            ["profile"] = ws.Config.Profile,
            ["concord"] = Concord.Core.Live.CompanionPackage.ConcordVersion(),
            ["ignored"] = new System.Text.Json.Nodes.JsonArray(ws.IgnoredMods().Select(m => (System.Text.Json.Nodes.JsonNode?)m).ToArray()),
            ["resaver"] = Concord.Core.Verify.ReSaver.Find(null, ws.Config.Instance),
        };
        // the PC's default list (last-workspace.txt; the window's init leaves it alone): Claude Code's concord server and
        // every command without --workspace read it, not the window's. With the profiles of this MO2 that have a list, the
        // Add to Claude Code dialog names it when it is another list or when there are several (p402 Q2)
        static WorkspaceConfig? ConfigIn(string dir)
        {
            try { return Json.Read<WorkspaceConfig>(Path.Combine(dir, "workspace.json")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
        }
        o["default_workspace"] = DefaultWorkspace() is { Length: > 0 } def
            ? new System.Text.Json.Nodes.JsonObject { ["workspace"] = def, ["profile"] = ConfigIn(def)?.Profile }
            : null;
        var lists = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { ws.Config.Profile };
        try
        {
            var own = Path.Combine(ws.Config.Instance, "Concord");
            if (Directory.Exists(own))
                foreach (var d in Directory.GetDirectories(own))
                    if (ConfigIn(d) is { } c && string.Equals(Path.GetFullPath(c.Instance).TrimEnd('\\'), Path.GetFullPath(ws.Config.Instance).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        lists.Add(c.Profile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        o["lists"] = new System.Text.Json.Nodes.JsonArray(lists.Select(p => (System.Text.Json.Nodes.JsonNode?)p).ToArray());
        if (Concord.Core.Verify.Mo2Change.Open(ws.StateDir) is { } mo2)
            o["mo2_change"] = new System.Text.Json.Nodes.JsonObject { ["id"] = mo2.Id, ["started"] = mo2.Started, ["reason"] = mo2.Reason };
        o["half_done"] = new System.Text.Json.Nodes.JsonArray([.. HalfDone.Find(ws, Concord.Core.Setup.AppEnv.Current())
            .Select(h => new System.Text.Json.Nodes.JsonObject { ["text"] = h.Text, ["next"] = h.Next })]);
        o["runs"] = new System.Text.Json.Nodes.JsonArray(Directory.GetDirectories(ws.RunsDir).OrderByDescending(x => x).Take(10)
            .Select(d => (System.Text.Json.Nodes.JsonNode?)Path.GetFileName(d)).ToArray());
        if (Json.Read<InventorySnapshot>(Path.Combine(ws.StateDir, "inventory.json")) is { } inv)
            o["inventory"] = new System.Text.Json.Nodes.JsonObject { ["taken"] = inv.Taken, ["mods"] = inv.Mods, ["paths"] = inv.Paths, ["archives"] = inv.Archives };
        var steps = new System.Text.Json.Nodes.JsonArray();
        foreach (var (step, file) in Concord.Core.Map.MapContext.Steps.Append(("hccheck", "hccheck.md")))
            steps.Add(new System.Text.Json.Nodes.JsonObject { ["step"] = step, ["file"] = file, ["last"] = When(Path.Combine(ws.StateDir, file)) });
        o["steps"] = steps;
        // the files the cards read, each with its time (null: not made yet)
        var cards = new System.Text.Json.Nodes.JsonObject();
        var inputs = CardInputs(ws);
        var dllNote = File.Exists(Concord.Core.Deps.SkseDlls.FileFor(ws)) ? Json.Read<Concord.Core.Deps.SkseDllReport>(Concord.Core.Deps.SkseDlls.FileFor(ws)) : null;
        foreach (var (card, file) in new[] { ("crashes", "crashes.json"), ("skse_dlls", "skse-dlls.json"), ("saves", Path.Combine("saves", "list.json")),
                     ("hccheck", "hccheck.json"), ("health", "health.json"), ("loot", "loot.json"), ("lightid", "lightid.json"), ("lost", "lost.json"), ("updates", "updates-plan.json"), ("nexus", "nexus.json"),
                     ("conflicts", "conflicts.summary.json") })
        {
            var path = Path.Combine(ws.StateDir, file);
            var c = new System.Text.Json.Nodes.JsonObject { ["file"] = path, ["last"] = When(path) };
            // out of date: one of the card's inputs changed after its file was written ("stale_why" names which); a card
            // without inputs here (loot, updates, nexus: their own freshness rules) has no stale field
            if (inputs.TryGetValue(card, out var ins))
            {
                var made = File.Exists(path) ? File.GetLastWriteTime(path) : (DateTime?)null;
                var newer = made == null ? [] : ins.Where(i => i.Changed > made.Value).Select(i => i.What).ToList();
                c["stale"] = made != null && newer.Count > 0;
                // judged by the wrong rules by an older Concord: due again, though nothing in the list changed
                if (card == "skse_dlls" && made != null && dllNote is { OldJudged: > 0 }) { newer.Add("an older Concord made it"); c["stale"] = true; }
                if (newer.Count > 0) c["stale_why"] = string.Join("; ", newer);
            }
            cards[card] = c;
        }
        o["cards"] = cards;
        if (dllNote is { } dlls)
            o["game"] = new System.Text.Json.Nodes.JsonObject { ["runtime"] = dlls.Runtime, ["skse"] = dlls.Skse, ["checked"] = dlls.Taken };
        if (Concord.Core.Deps.NexusFacts.Read(ws.StateDir) is { } nx)
            o["nexus"] = new System.Text.Json.Nodes.JsonObject { ["taken"] = nx.Taken, ["linked"] = nx.Linked, ["offline"] = nx.Offline, ["not_asked"] = nx.NotAsked };
        var accepted = Path.Combine(Concord.Core.Update.Baselines.Dir(ws), "baseline.json");
        o["baseline"] = When(accepted);
        var next = Concord.Core.Map.MapContext.MissingStep(ws.StateDir) ?? (File.Exists(Path.Combine(ws.StateDir, "jobs-scan.json")) ? null : "jobs");
        // another version of Concord read the mods: once more, before anything else. then = what would be next without that
        if (next is null or "records" or "jobs" && Concord.Core.Extract.Extractor.ReadByAnother(ws) is > 0 and var another)
        {
            o["reread"] = new System.Text.Json.Nodes.JsonObject { ["mods"] = another, ["why"] = Concord.Core.Extract.Extractor.AnotherRead(another), ["then"] = next };
            next = "extract";
        }
        o["next"] = next;
        o["records_problem"] = Concord.Core.Map.MapContext.HasRecordsIn(ws.StateDir) ? Concord.Core.Map.MapContext.RecordsProblem(ws.StateDir, ws.Config.Profile) : null;
        o["busy"] = new System.Text.Json.Nodes.JsonObject { ["held"] = WorkspaceLock.Held(ws.Root), ["holder"] = WorkspaceLock.Holder(ws.Root) };
        o["cancel_pending"] = File.Exists(Cancel.FileFor(ws.Root));
        Console.WriteLine(o.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    /// <summary>What each card of status --json is made from, with the time it last changed (DESIGN 4.1: Check again runs
    /// the steps that are out of date, as status decides): the list (the profile's modlist.txt, plugins.txt, loadorder.txt)
    /// for every card; the newest crash log for crashes; the newest save for saves. Only times are
    /// read (no file is opened); a part that cannot be read counts as unchanged.</summary>
    private static Dictionary<string, List<(string What, DateTime Changed)>> CardInputs(Workspace ws)
    {
        var list = new List<(string, DateTime)>();
        string? saves = null;
        Concord.Core.Mo2.Instance? cardInst = null;
        try
        {
            cardInst = new Concord.Core.Mo2.Instance(ws.Config.Instance);
            var profile = ws.OpenProfile(cardInst);
            // not the mod folders: MO2 rewrites every mod's meta.ini when it checks Nexus for updates, which would make every
            // card out of date after each such check; a mod updated in place without a profile change is left to Check all
            foreach (var f in new[] { "modlist.txt", "plugins.txt", "loadorder.txt" })
                if (File.Exists(Path.Combine(profile.Path, f))) list.Add(($"the profile's {f} changed", File.GetLastWriteTime(Path.Combine(profile.Path, f))));
            saves = Concord.Core.Verify.CoSave.SavesFolder(profile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
        List<(string, DateTime)> With(string what, Func<DateTime?> changed)
        {
            DateTime? t = null;
            try { t = changed(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            return t is { } v ? [.. list, (what, v)] : [.. list];
        }
        DateTime? Newest(IEnumerable<string> files) => files.Select(File.GetLastWriteTime).DefaultIfEmpty().Max() is var m && m > DateTime.MinValue ? m : null;
        var crashDir = Path.Combine(Concord.Core.Verify.GameLogs.DefaultMyGames(cardInst), "SKSE");
        return new()
        {
            ["crashes"] = With("a newer crash log", () => Directory.Exists(crashDir) ? Newest(Concord.Core.Verify.CrashLogs.Files(crashDir)) : null),
            ["saves"] = With("a newer save", () => saves != null && Directory.Exists(saves) ? Newest(Directory.EnumerateFiles(saves, "*.ess")) : null),
            ["skse_dlls"] = [.. list],
            ["health"] = [.. list],
            ["lightid"] = [.. list],
            ["lost"] = With("a newer Papyrus log", () => PapyrusLogFor(cardInst) is var papyrus && File.Exists(papyrus) ? File.GetLastWriteTime(papyrus) : null),
            ["hccheck"] = [.. list],
        };
    }
}
