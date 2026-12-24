using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Steward.Installs;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>The SkySteward-derived installs commands (from SkySteward by Piranha91, GPL-3.0-only parts: see NOTICE). Handlers
/// only; the command table entries are wired in Program.cs.</summary>
public static partial class Program
{
    /// <summary>concord installs show [MOD] | gaps | choices MOD | join [--dry-run] | import-ric --ric-dir DIR [...]: the
    /// installation history Concord Capture records in MO2 (per archive: hash, version, Nexus ids, install / merge /
    /// replace, FOMOD choices through RIC). Reads only, except join (append-only change ledger) and import-ric (a new
    /// file). No network: a version the capture could not settle is looked up in the Nexus catalogue on disk.</summary>
    private static int RunInstalls(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var sub = a.Count > 0 ? a[0] : "show";
        if (sub == "import-ric") return RunInstallsImportRic(ws, o);
        var root = InstallLedger.Find(ws, o.GetValueOrDefault("records"));
        if (sub == "show" && o.ContainsKey("json")) return InstallsJson(ws, root);
        if (root == null)
            return Fail($"no installation capture for this instance yet: install Concord Capture in MO2 (an optional MO2 plugin, not in this download yet; see companion-mo2 in Concord's GitHub repository), " +
                        $"enable it with {Path.Combine(ws.Root, "installs")} as its folder, then install mods through MO2 - or name a capture folder with --records DIR");
        var l = InstallLedger.Open(root);
        // say which capture folder was read, and any other one of this instance it did not read (Grok p339 (3))
        Console.WriteLine($"capture folder: {root}");
        foreach (var other in InstallLedger.Others(ws, root)) Console.WriteLine($"  also bound to this instance, not read: {other} (--records names it)");
        switch (sub)
        {
            case "show":
            {
                var md = RenderInstalls(l, a.Count > 1 ? a[1] : null, o.GetValueOrDefault("catalog"));
                var file = Path.Combine(ws.StateDir, "installs.md");
                AtomicFile.WriteAllText(file, md);
                var pending = l.Pending();
                Console.WriteLine($"installs: {l.State().Count} folder(s), {l.Events.Count} recorded archive application(s), {pending.Count} still in the capture journal" +
                                  (l.Conflict != null ? $"; LEDGER CONFLICT: {l.Conflict}" : ""));
                foreach (var p in l.Problems.Take(5)) Console.WriteLine("  problem: " + p);
                Console.WriteLine($"-> {file}");
                return l.Conflict != null ? 2 : 0;
            }
            case "choices":
            {
                if (a.Count < 2) return Fail("usage: concord installs choices MOD   (the MO2 folder name)");
                var state = l.For(a[1]);
                if (state == null) return Fail($"the installation ledger records no archive in '{a[1]}' ('concord installs gaps' lists the folders it does not know)");
                Console.WriteLine($"{state.Mod}: {state.Applied.Count} archive(s) since its last install or replace" +
                                  (state.UnrecordedBase != null ? $" (its earlier base is not recorded: {state.UnrecordedBase})" : ""));
                foreach (var ev in state.Applied) Console.Write(RenderChoices(ev));
                Console.WriteLine("RIC records no archive or version: choices tie to an archive only as the capture says (association).");
                return 0;
            }
            case "gaps":
            {
                InstallLedger.Gaps g;
                try { g = l.FindGaps(); }
                catch (InvalidOperationException e) { return Fail(e.Message); }
                var md = RenderGaps(g, l);
                var file = Path.Combine(ws.StateDir, "installs-gaps.md");
                AtomicFile.WriteAllText(file, md);
                Console.WriteLine($"installs gaps: {g.Unrecorded.Count} folder(s) with no recorded installation, {g.DifferentArchive.Count} from another archive " +
                                  $"than the last recorded, {g.MissingFolders.Count} recorded folder(s) gone, {g.Pending.Count} still in the journal, capture off {g.CaptureOff.Count} time(s)");
                Console.WriteLine("A gap is a lead, not an error: installs made while capture was off are recorded by hand (capture.py) and adopted.");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            case "join":
            {
                if (l.Conflict != null) return Fail(l.Conflict);
                // the change ledger is append-only: another instance's capture (--records) never goes in
                if (l.NotOf(ws.Config.Instance) is { } foreign) return Fail(foreign);
                var file = Ledger.FileFor(ws.Root);
                // an event already joined is known by its Ref (installs:<event id>), not only by the id, which hangs on the
                // local time of When: a time zone or DST change would add it again (Grok p339 (4))
                var joined = Ledger.Read(file, raw: true).Select(e => e.Ref).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var all = l.ToLedgerEntries();
                var entries = all.Where(e => e.Ref == null || !joined.Contains(e.Ref)).ToList();
                if (o.ContainsKey("dry-run"))
                {
                    var have = Ledger.Read(file, raw: true).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
                    var fresh = entries.Where(e => !have.Contains(e.Id)).ToList();
                    foreach (var e in fresh.Take(20)) Console.WriteLine("  would add " + Ledger.Short(e));
                    Console.WriteLine($"installs join (dry run): {fresh.Count} of {all.Count} recorded application(s) not in the change ledger yet");
                    return 0;
                }
                var added = Ledger.Append(file, entries);
                Console.WriteLine($"installs join: {added.Count} entr{(added.Count == 1 ? "y" : "ies")} added to the change ledger ({all.Count - added.Count} already there)");
                Console.WriteLine($"-> {file}");
                return 0;
            }
            default:
                return Fail($"unknown: concord installs {sub} - use show | gaps | choices | join | import-ric");
        }
    }

    /// <summary>concord installs show --json (Concord Desktop's Installs card, lane guistewardcards1221): the same history as
    /// state\installs.json (concord-installs/1): the capture folder (null: none yet, with the step that makes one), each
    /// folder's recorded archives since its last install or replace, the journal's open captures, the gaps, problems and a
    /// ledger conflict. Reads only; exit 0 also without a capture, so the window can say "not set up" instead of "failed".</summary>
    private static int InstallsJson(Workspace ws, string? root)
    {
        var file = Path.Combine(ws.StateDir, "installs.json");
        JsonArray Strs(IEnumerable<string> s) => new(s.Select(x => (JsonNode?)x).ToArray());
        var doc = new JsonObject
        {
            ["format"] = "concord-installs/1", ["taken"] = DateTime.Now.ToString("s", CultureInfo.InvariantCulture), ["capture_folder"] = root,
            ["suggested_folder"] = Path.Combine(ws.Root, "installs"),
        };
        if (root == null)
        {
            doc["why"] = "no installation capture for this instance yet: install Concord Capture in MO2 and give it the suggested folder";
            Json.Write(file, doc);
            Console.WriteLine("installs: no capture folder for this instance yet");
            Console.WriteLine($"-> {file}");
            return 0;
        }
        var l = InstallLedger.Open(root);
        var states = l.State();
        JsonObject Ev(InstallEvent e) => new()
        {
            ["id"] = e.Id, ["operation"] = e.Operation, ["date"] = e.Date, ["by"] = e.By, ["recorded_at"] = e.RecordedAt, ["archive"] = e.ArchiveFile,
            ["sha256"] = e.Sha256, ["version"] = e.Version, ["version_source"] = e.VersionSource, ["version_unknown_reason"] = e.VersionUnknownReason,
            ["nexus_mod"] = e.NexusMod > 0 ? e.NexusMod : null, ["nexus_file"] = e.NexusFile > 0 ? e.NexusFile : null, ["choices"] = e.ChoicesStatus,
        };
        doc["others"] = Strs(InstallLedger.Others(ws, root));
        doc["ledger_file"] = l.LedgerFile;
        doc["sequence"] = l.Sequence;
        doc["conflict"] = l.Conflict;
        doc["events"] = l.Events.Count;
        doc["folders"] = new JsonArray(states.Select(s => (JsonNode?)new JsonObject
        {
            ["mod"] = s.Mod, ["last_event"] = s.LastEventId, ["unrecorded_base"] = s.UnrecordedBase, ["complete"] = s.RecordedCompositionComplete,
            ["applied"] = new JsonArray(s.Applied.Select(e => (JsonNode?)Ev(e)).ToArray()),
        }).ToArray());
        doc["pending"] = new JsonArray(l.Pending().Select(p => (JsonNode?)new JsonObject
        {
            ["archive"] = p.Archive, ["folder"] = p.Folder, ["started"] = p.Started, ["nexus_mod"] = p.NexusMod > 0 ? p.NexusMod : null,
            ["nexus_file"] = p.NexusFile > 0 ? p.NexusFile : null, ["version_answered"] = p.VersionAnswered,
        }).ToArray());
        try
        {
            var g = l.FindGaps();
            JsonArray Rows(List<InstallLedger.GapRow> rows) => new(rows.Select(r => (JsonNode?)new JsonObject
                { ["folder"] = r.Folder, ["installation_file"] = r.InstallationFile, ["reason"] = r.Reason }).ToArray());
            doc["gaps"] = new JsonObject
            {
                ["unrecorded"] = Rows(g.Unrecorded), ["different_archive"] = Rows(g.DifferentArchive), ["missing_folders"] = Rows(g.MissingFolders),
                ["capture_off"] = new JsonArray(g.CaptureOff.Select(c => (JsonNode?)new JsonObject { ["from"] = c.From, ["until"] = c.Until }).ToArray()),
                ["capture_started"] = g.CaptureStarted,
            };
        }
        catch (InvalidOperationException e) { doc["gaps"] = null; doc["gaps_error"] = e.Message; }
        doc["problems"] = Strs(l.Problems);
        Json.Write(file, doc);
        Console.WriteLine($"installs: {states.Count} folder(s), {l.Events.Count} recorded archive application(s)" + (l.Conflict != null ? $"; LEDGER CONFLICT: {l.Conflict}" : ""));
        Console.WriteLine($"-> {file}");
        return l.Conflict != null ? 2 : 0;
    }

    /// <summary>concord installs import-ric --ric-dir DIR [--layout v4|v3] [--merge FILE] [--replace "A;B"] [--out FILE]:
    /// RIC's saves into a NEW installer-choices record (default &lt;workspace&gt;\installs\ric\ric-import-&lt;time&gt;.json).</summary>
    private static int RunInstallsImportRic(Workspace ws, Dictionary<string, string> o)
    {
        if (o.GetValueOrDefault("ric-dir") is not { } ricDir)
            return Fail("usage: concord installs import-ric --ric-dir \"<MO2 folder>\\plugins\\data\\remember_installation_choices\\saves_v4\\<game>\" " +
                        "[--layout v4|v3] [--merge FILE] [--replace \"MOD;MOD\"] [--out FILE]");
        var inst = new Instance(ws.Config.Instance);
        var layout = o.GetValueOrDefault("layout") ?? "v4";
        var replace = (o.GetValueOrDefault("replace") ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var output = o.GetValueOrDefault("out")
                     ?? Path.Combine(ws.Root, "installs", "ric", $"ric-import-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.json");
        try
        {
            var doc = RicImport.Build(inst.Path, inst.ModsDir, ricDir, layout, o.GetValueOrDefault("merge"), replace);
            RicImport.WriteNew(output, doc, inst.ModsDir, ricDir);
            var info = doc["ricImport"]!;
            Console.WriteLine($"Wrote the new record: {info["importedMods"]!.AsArray().Count} imported, {info["unchangedMods"]!.AsArray().Count} unchanged, " +
                              $"{info["modsWithoutSave"]!.AsArray().Count} mod folders without a save, {info["unmatchedSaves"]!.AsArray().Count} unmatched saves; " +
                              "current installation matches remain unverified.");
            Console.WriteLine($"-> {Path.GetFullPath(output)}");
            // the earlier record is shape-checked only, not by SkySteward's records.check (Grok p339 (5))
            if (o.ContainsKey("merge"))
                Console.WriteLine("The earlier record was carried over after a shape check only; run Concord Capture's records.py check on the new file " +
                                  "(py -3.12 companion-mo2\\concord\\concord_capture\\engine\\skysteward\\records.py check FILE) before relying on it.");
            return 0;
        }
        catch (Exception e) when (e is RicRefusal or IOException or UnauthorizedAccessException)
        {
            return Fail($"REFUSED: RIC choices could not be imported ({e.Message}); check the named folders, saves and merge record, then retry with a new output file.");
        }
    }

    private static string RenderInstalls(InstallLedger l, string? onlyMod, string? catalog)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Installation history (Concord Capture)");
        sb.AppendLine();
        sb.AppendLine($"Capture folder: {l.Root}. Instance: {l.Instance ?? "?"}. Ledger: {(l.LedgerFile != null ? Path.GetFileName(l.LedgerFile) + $" (sequence {l.Sequence})" : "none published yet")}.");
        sb.AppendLine("Recorded archive applications since each folder's last install or replace, in application order. Surviving files are not assessed; a merge may have overwritten part of an earlier archive.");
        if (l.Conflict != null) sb.AppendLine().AppendLine($"**Ledger conflict:** {l.Conflict}");
        foreach (var p in l.Problems) sb.AppendLine($"- problem: {p}");
        foreach (var s in l.State().Where(s => onlyMod == null || s.Mod.Equals(onlyMod, StringComparison.OrdinalIgnoreCase)))
        {
            sb.AppendLine().AppendLine($"## {s.Mod}");
            if (s.UnrecordedBase != null) sb.AppendLine($"Earlier base not recorded: {s.UnrecordedBase}");
            foreach (var ev in s.Applied)
            {
                var version = ev.Version ?? "version unknown" + (ev.VersionUnknownReason != null ? $" ({ev.VersionUnknownReason})" : "");
                sb.AppendLine($"- {ev.Date} {ev.Operation} **{ev.ArchiveFile}** {version}; Nexus {(ev.NexusMod > 0 ? $"{ev.NexusMod}/{ev.NexusFile}" : "unknown")}; choices {ev.ChoicesStatus}; sha256 {ev.Sha256?[..12]}...; event {ev.Id}");
                if (ev.Version == null && InstallLedger.FromCatalogue(ev.NexusMod, ev.NexusFile, catalog) is { Version: { } cv } c)
                    sb.AppendLine($"  - the Nexus catalogue (page read {c.ReadDate ?? "?"}) lists file {c.FileId} '{c.FileName}' as version {cv}; the ledger stays as recorded");
            }
        }
        var pending = l.Pending();
        if (pending.Count > 0)
        {
            sb.AppendLine().AppendLine("## Still in the capture journal (answer, retry or dismiss in MO2: Tools > Concord Capture)");
            foreach (var p in pending)
            {
                sb.AppendLine($"- {p.Started?[..Math.Min(19, p.Started.Length)]} {p.Archive} -> {p.Folder ?? "(folder not named yet)"}; observation {p.Observation}");
                if (p.VersionLookup is "page-not-held" or "file-not-on-page" && !p.VersionAnswered)
                    sb.AppendLine(InstallLedger.FromCatalogue(p.NexusMod, p.NexusFile, catalog) is { Version: { } v } c
                        ? $"  - its version: the Nexus catalogue (page read {c.ReadDate ?? "?"}) lists file {c.FileId} '{c.FileName}' as version {v}; answer the version question with it (source: that page)"
                        : $"  - its version: the Nexus catalogue does not hold mod {p.NexusMod}'s page with file {p.NexusFile}; Concord's catalogue can read it when the Internet switch is on");
            }
        }
        return sb.ToString();
    }

    private static string RenderChoices(InstallEvent ev)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"- {ev.Operation} {ev.ArchiveFile} {ev.Version ?? "(version unknown)"} on {ev.Date}: choices {ev.ChoicesStatus}");
        var choices = ev.Raw["choices"]?.AsObject();
        if (ev.ChoicesStatus != "available")
        {
            if (choices?["reason"] is { } why) sb.AppendLine($"    {why}");
            return sb.ToString();
        }
        sb.AppendLine($"    association: {choices?["association"]?["status"]} - {choices?["association"]?["reason"]}");
        foreach (var (label, key) in new[] { ("selected", "selected"), ("not selected", "unselected") })
            foreach (var row in choices?["record"]?[key]?.AsArray() ?? [])
                sb.AppendLine($"    {label}: {row?["step"]} > {row?["group"]} > {row?["option"]}");
        return sb.ToString();
    }

    private static string RenderGaps(InstallLedger.Gaps g, InstallLedger l)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Installation history: gaps");
        sb.AppendLine();
        sb.AppendLine($"Mods folder {l.ModsDirectory} against the ledger in {l.Root}. Folders are compared by name and MO2's last recorded installation archive only; a gap is a lead for the user.");
        sb.AppendLine($"Capture first enabled: {g.CaptureStarted ?? "never"}.");
        void Rows(string title, IEnumerable<string> rows)
        {
            var list = rows.ToList();
            sb.AppendLine().AppendLine($"## {title} ({list.Count})");
            foreach (var r in list) sb.AppendLine("- " + r);
        }
        Rows("No recorded installation", g.Unrecorded.Select(r => $"{r.Folder}: {r.Reason}{(r.InstallationFile != null ? $" (MO2: {r.InstallationFile})" : "")}"));
        Rows("From another archive than the last recorded", g.DifferentArchive.Select(r => $"{r.Folder}: MO2 says {r.InstallationFile ?? "nothing"}, the ledger {r.LastRecorded?.ArchiveFile} ({r.LastRecorded?.Date}, {r.LastRecorded?.Operation})"));
        Rows("Recorded but gone", g.MissingFolders.Select(r => $"{r.Folder}: last {r.LastRecorded?.ArchiveFile} ({r.LastRecorded?.Date})"));
        Rows("Still in the capture journal", g.Pending.Select(p => $"{p.Folder ?? "(no folder yet)"}: {p.Archive}, observation {p.Observation}"));
        Rows("Capture off", g.CaptureOff.Select(c => $"{c.From} until {c.Until ?? "now"}"));
        Rows("Skipped", g.Skipped.Select(s => $"{s.Folder}: {s.Reason}"));
        return sb.ToString();
    }
}
