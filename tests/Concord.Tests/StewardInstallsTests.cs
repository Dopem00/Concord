// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_capture.py (GapTests), test_installations.py (state) and test_ricimport.py at commit c27cf8c4,
// with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: the cases the C# reader and RIC import carry, on synthetic capture folders written here
// (SkySteward's Python suites run unchanged on the vendored engine in companion-mo2/tests).
// Reads the save format of Remember Installation Choices by miere
// (https://www.nexusmods.com/skyrimspecialedition/mods/140678); no RIC code is included.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Steward.Installs;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Tests;

public static class StewardInstallsTests
{
    /// <summary>A temp MO2 instance (mods folder, ModOrganizer.ini) with a workspace, and a capture folder in it.</summary>
    internal sealed class Capture : IDisposable
    {
        public readonly string Root, Mods, Records;
        public readonly Workspace Ws;
        private readonly List<JsonObject> events = [];
        private readonly StringBuilder journal = new();
        private int sequence;

        public Capture(bool inWorkspace = true)
        {
            Root = Directory.CreateTempSubdirectory("concord-installs-").FullName;
            Mods = Path.Combine(Root, "mods");
            Directory.CreateDirectory(Mods);
            Directory.CreateDirectory(Path.Combine(Root, "profiles", "Test"));
            File.WriteAllText(Path.Combine(Root, "ModOrganizer.ini"), $"[General]\ngamePath={Path.Combine(Root, "game").Replace('\\', '/')}\nselected_profile=Test\n");
            Ws = Workspace.Init(new Instance(Root), "Test", Path.Combine(Root, "Concord", "Test"));
            Records = inWorkspace ? Path.Combine(Ws.Root, "installs") : Path.Combine(Root, "Concord", "Other", "installs");
            Directory.CreateDirectory(Path.Combine(Records, "ledger"));
            File.WriteAllText(Path.Combine(Records, "capture.json"), new JsonObject
            {
                ["schemaVersion"] = 1, ["kind"] = "mo2-capture-store", ["instance"] = Root, ["modsDirectory"] = Mods, ["createdAt"] = "2026-12-01T10:00:00+00:00",
            }.ToJsonString());
        }

        public JsonObject Event(string id, string mod, string op, string archive, string? version, string? previous, int nexusMod = 0, int nexusFile = 0,
            string? prior = null, JsonObject? choices = null, bool captured = true)
        {
            var e = new JsonObject
            {
                ["id"] = id, ["mod"] = mod, ["operation"] = op, ["previousEventId"] = previous, ["priorStateUnknown"] = prior,
                ["date"] = "2026-12-01", ["by"] = "user", ["recordedAt"] = "2026-12-01T10:05:00+00:00",
                ["archive"] = new JsonObject
                {
                    ["file"] = archive, ["path"] = Path.Combine(Root, "downloads", archive), ["sha256"] = new string('a', 64),
                    ["version"] = version, ["versionSource"] = version != null ? "MO2 download metadata" : null,
                    ["versionUnknownReason"] = version == null ? "not settled" : null,
                    ["nexus"] = nexusMod > 0 ? new JsonObject { ["game"] = "skyrimspecialedition", ["modId"] = nexusMod, ["fileId"] = nexusFile } : null,
                },
                ["choices"] = choices ?? new JsonObject { ["status"] = "not-applicable", ["reason"] = "no installer dialog appeared" },
            };
            if (captured) e["capture"] = new JsonObject { ["installationEndedAt"] = "2026-12-01T10:04:00+00:00" };
            events.Add(e);
            return e;
        }

        /// <summary>Publishes the events so far as the next ledger file and points LATEST.json at it.</summary>
        public string Publish()
        {
            sequence++;
            var doc = new JsonObject
            {
                ["schemaVersion"] = 2, ["kind"] = "installations", ["instance"] = Root, ["modsDirectory"] = Mods,
                ["installations"] = new JsonArray(events.Select(e => (JsonNode?)e.DeepClone()).ToArray()),
            };
            var name = $"installations-{sequence:D6}.json";
            var bytes = Encoding.UTF8.GetBytes(doc.ToJsonString());
            File.WriteAllBytes(Path.Combine(Records, "ledger", name), bytes);
            File.WriteAllText(Path.Combine(Records, "ledger", "LATEST.json"), new JsonObject
            {
                ["schemaVersion"] = 1, ["kind"] = "installation-ledger-pointer", ["ledger"] = name, ["sequence"] = sequence,
                ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)), ["eventCount"] = events.Count,
            }.ToJsonString());
            return Path.Combine(Records, "ledger", name);
        }

        public void Journal(string observation, string type, JsonObject data, string at = "2026-12-01T10:00:00+00:00")
        {
            journal.Append(new JsonObject
            {
                ["schemaVersion"] = 1, ["entry"] = Guid.NewGuid().ToString("N"), ["observation"] = observation, ["type"] = type, ["at"] = at, ["data"] = data,
            }.ToJsonString()).Append('\n');
            File.WriteAllText(Path.Combine(Records, "journal.jsonl"), journal.ToString());
        }

        public void Started(string oid, string archive, int modId = 0, int fileId = 0) =>
            Journal(oid, "started", new JsonObject
            {
                ["archive"] = Path.Combine(Root, "downloads", archive),
                ["downloadMeta"] = new JsonObject { ["present"] = modId > 0, ["values"] = new JsonObject { ["modID"] = modId.ToString(), ["fileID"] = fileId.ToString() } },
            });

        public void Folder(string name, string? installationFile)
        {
            Directory.CreateDirectory(Path.Combine(Mods, name));
            if (installationFile != null) File.WriteAllText(Path.Combine(Mods, name, "meta.ini"), $"[General]\nmodid=0\ninstallationFile={installationFile}\n");
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    [Test]
    public static void The_state_keeps_merges_and_starts_again_at_a_replace()
    {
        using var c = new Capture();
        c.Event("e1", "Example", "install", "main.7z", "2.0", null);
        c.Event("e2", "Example", "merge", "hotfix.7z", "2.0.1", "e1");
        c.Event("e3", "Other", "merge", "other.7z", "1.0", null, prior: "installed before capture");
        c.Event("e4", "Example", "replace", "main-3.7z", "3.0", "e2");
        c.Publish();
        var l = InstallLedger.Open(c.Records);
        Assert.Null(l.Conflict, "no conflict");
        Assert.Equal(4, l.Events.Count, "events read");
        var state = l.State();
        Assert.Equal(0, l.Problems.Count, "the chain holds: " + string.Join("; ", l.Problems));
        Assert.Equal("Example;Other", string.Join(";", state.Select(s => s.Mod)), "folders in first-seen order");
        var example = l.For("example")!;
        Assert.Equal("e4", string.Join(",", example.Applied.Select(e => e.Id)), "a replace starts a new composition");
        var other = l.For("Other")!;
        Assert.False(other.RecordedCompositionComplete, "a first merge leaves the base unrecorded");
        Assert.Equal("installed before capture", other.UnrecordedBase, "its reason is kept");
    }

    [Test]
    public static void A_broken_predecessor_chain_is_named()
    {
        using var c = new Capture();
        c.Event("e1", "Example", "install", "main.7z", "2.0", null);
        c.Event("e2", "Example", "merge", "hotfix.7z", "2.0.1", "e9");
        c.Publish();
        var l = InstallLedger.Open(c.Records);
        l.State();
        Assert.True(l.Problems.Any(p => p.Contains("e2") && p.Contains("predecessor")), "the problem names the event: " + string.Join("; ", l.Problems));
    }

    [Test]
    public static void A_pointer_that_does_not_match_its_file_is_a_conflict_never_repaired()
    {
        using var c = new Capture();
        c.Event("e1", "Example", "install", "main.7z", "2.0", null);
        var file = c.Publish();
        File.AppendAllText(file, " ");
        var l = InstallLedger.Open(c.Records);
        Assert.Contains("does not match", l.Conflict ?? "", "changed ledger");
        Assert.Equal(0, l.Events.Count, "nothing read from a ledger that fails its pointer");
        Assert.Equal(" ", File.ReadAllText(file)[^1..], "the file is left as it is");
    }

    [Test]
    public static void A_newer_ledger_file_the_pointer_does_not_name_is_a_conflict()
    {
        using var c = new Capture();
        c.Event("e1", "Example", "install", "main.7z", "2.0", null);
        c.Publish();
        File.WriteAllText(Path.Combine(c.Records, "ledger", "installations-000002.json"), "{}");
        var l = InstallLedger.Open(c.Records);
        Assert.Contains("installations-000002.json", l.Conflict ?? "", "the unnamed file is named");
        Assert.Equal(1, l.Events.Count, "the pointed ledger is still read");
    }

    [Test]
    public static void Pending_is_every_capture_that_is_not_recorded_dismissed_or_not_applied()
    {
        using var c = new Capture();
        c.Started("o1", "a.7z", 9001, 101);
        c.Journal("o1", "ended", new JsonObject { ["result"] = "SUCCESS", ["mod"] = "A" });
        c.Journal("o1", "version-lookup", new JsonObject { ["status"] = "page-not-held" });
        c.Started("o2", "b.7z");
        c.Journal("o2", "ended", new JsonObject { ["result"] = "CANCELED", ["mod"] = "B" });
        c.Started("o3", "c.7z");
        c.Journal("o3", "ended", new JsonObject { ["result"] = "SUCCESS", ["mod"] = "C" });
        c.Journal("o3", "published", new JsonObject { ["ledger"] = "installations-000001.json" });
        c.Started("o4", "d.7z");
        c.Journal("o4", "dismissed", new JsonObject { ["reason"] = "test" });
        c.Started("o5", "e.7z");   // still installing: MO2 has not named the folder
        File.AppendAllText(Path.Combine(c.Records, "journal.jsonl"), "{\"torn\":");
        var l = InstallLedger.Open(c.Records);
        var pending = l.Pending();
        Assert.Equal("o1;o5", string.Join(";", pending.Select(p => p.Observation)), "only the open captures");
        Assert.Equal(("A", 9001, 101, "page-not-held"), (pending[0].Folder, pending[0].NexusMod, pending[0].NexusFile, pending[0].VersionLookup), "what the journal says");
        Assert.Null(pending[1].Folder, "no folder yet");
        Assert.True(l.Problems.Any(p => p.Contains("unreadable")), "a torn last line is reported");
    }

    [Test]
    public static void Gaps_compare_the_mods_folder_with_the_ledger()
    {
        using var c = new Capture();
        c.Event("e1", "Recorded", "install", "rec.7z", "1.0", null);
        c.Event("e2", "Moved On", "install", "old.7z", "1.0", null);
        c.Event("e3", "Gone", "install", "gone.7z", "1.0", null);
        c.Publish();
        c.Folder("Recorded", "C:/downloads/REC.7z");
        c.Folder("Moved On", "new.7z");
        c.Folder("Never Seen", "x.7z");
        c.Folder("Made In MO2", null);
        File.WriteAllText(Path.Combine(c.Mods, "Made In MO2", "meta.ini"), "[General]\nmodid=0\n");
        c.Folder("No Meta", null);
        c.Folder("Armour_separator", null);
        c.Folder("Recordedbackup2", null);
        c.Folder("Waiting", "w.7z");
        c.Journal("", "capture-enabled", new JsonObject(), "2026-12-01T09:00:00+00:00");
        c.Journal("", "capture-disabled", new JsonObject(), "2026-12-02T09:00:00+00:00");
        c.Journal("", "capture-enabled", new JsonObject(), "2026-12-03T09:00:00+00:00");
        c.Started("o1", "w.7z");
        c.Journal("o1", "ended", new JsonObject { ["result"] = "SUCCESS", ["mod"] = "Waiting" });
        var g = InstallLedger.Open(c.Records).FindGaps();
        Assert.Equal("Made In MO2;Never Seen;No Meta", string.Join(";", g.Unrecorded.Select(r => r.Folder)), "unrecorded folders (a pending one is not a gap)");
        Assert.Contains("MO2 knows nothing about where this folder came from", g.Unrecorded.Single(r => r.Folder == "No Meta").Reason, "why: no meta.ini");
        Assert.Contains("not installed from a download", g.Unrecorded.Single(r => r.Folder == "Made In MO2").Reason, "why: made in MO2");
        Assert.Equal("Moved On", string.Join(";", g.DifferentArchive.Select(r => r.Folder)), "a path and another case still match the recorded name");
        Assert.Equal("Gone", string.Join(";", g.MissingFolders.Select(r => r.Folder)), "recorded but gone");
        Assert.Equal("Armour_separator;Recordedbackup2", string.Join(";", g.Skipped.Select(s => s.Folder)), "MO2 separators and backups");
        Assert.Equal(1, g.CaptureOff.Count, "one off window");
        Assert.Equal(("2026-12-02T09:00:00+00:00", "2026-12-03T09:00:00+00:00"), (g.CaptureOff[0].From, g.CaptureOff[0].Until), "its times");
        Assert.Equal("2026-12-01T09:00:00+00:00", g.CaptureStarted, "first enabled");
    }

    [Test]
    public static void The_catalogue_settles_a_version_offline_and_only_for_skyrim_se()
    {
        using var c = new Capture();
        var catalog = Path.Combine(c.Root, "catalog");
        Directory.CreateDirectory(Path.Combine(catalog, "pages", "9001"));
        File.WriteAllText(Path.Combine(catalog, "pages", "9001", "snapshot.json"),
            "{\"gameId\":1704,\"modId\":9001,\"readDate\":\"2026-12-01\",\"files\":[{\"fileId\":101,\"name\":\"Main\",\"version\":\" 2.0 \"},{\"fileId\":102,\"name\":\"Old\",\"version\":null}]}");
        Directory.CreateDirectory(Path.Combine(catalog, "pages", "77"));
        File.WriteAllText(Path.Combine(catalog, "pages", "77", "snapshot.json"), "{\"gameId\":1151,\"modId\":77,\"files\":[{\"fileId\":1,\"version\":\"1\"}]}");
        var hit = InstallLedger.FromCatalogue(9001, 101, catalog)!;
        Assert.Equal(("2.0", "Main", "2026-12-01"), (hit.Version, hit.FileName, hit.ReadDate), "the file's own version, trimmed");
        Assert.Null(InstallLedger.FromCatalogue(9001, 102, catalog)!.Version, "a file listed without a version");
        Assert.Null(InstallLedger.FromCatalogue(9001, 103, catalog), "a file the page does not list");
        Assert.Null(InstallLedger.FromCatalogue(77, 1, catalog), "another game's page");
        Assert.Null(InstallLedger.FromCatalogue(5, 1, catalog), "a page the catalogue does not hold");
        var saved = Environment.GetEnvironmentVariable("CONCORD_CATALOG_DIR");
        try
        {
            Environment.SetEnvironmentVariable("CONCORD_CATALOG_DIR", null);
            Assert.True(InstallLedger.CatalogDir().EndsWith(Path.Combine("Concord", "nexus-catalog")), "default: %LOCALAPPDATA%\\Concord\\nexus-catalog");
            Environment.SetEnvironmentVariable("CONCORD_CATALOG_DIR", catalog);
            Assert.Equal(catalog, InstallLedger.CatalogDir(), "CONCORD_CATALOG_DIR wins");
        }
        finally { Environment.SetEnvironmentVariable("CONCORD_CATALOG_DIR", saved); }
    }

    [Test]
    public static void Each_application_joins_the_change_ledger_once()
    {
        using var c = new Capture();
        c.Event("e1", "Example", "install", "main.7z", "2.0", null);
        c.Event("e2", "Example", "merge", "hotfix.7z", null, "e1", captured: false);
        c.Publish();
        var entries = InstallLedger.Open(c.Records).ToLedgerEntries();
        Assert.Equal("mo2;update", string.Join(";", entries.Select(e => e.Kind)), "first application mo2, a later one update");
        Assert.Equal("installs:e1", entries[0].Ref, "the event id is the reference");
        Assert.Contains("install main.7z 2.0 into Example", entries[0].What, "what");
        Assert.Equal(new string('a', 64), entries[0].Files[0].New, "the archive's sha256");
        Assert.False(entries[0].Approx, "a captured end time is exact");
        Assert.True(entries[1].Approx, "a hand-recorded event has only its date");
        var file = Ledger.FileFor(c.Ws.Root);
        Assert.Equal(2, Ledger.Append(file, entries).Count, "first join");
        Assert.Equal(0, Ledger.Append(file, InstallLedger.Open(c.Records).ToLedgerEntries()).Count, "a second join adds nothing");
    }

    [Test]
    public static void The_capture_folder_is_found_in_the_workspace_or_a_sibling_workspace_of_the_instance()
    {
        using (var c = new Capture())
            Assert.Equal(c.Records, InstallLedger.Find(c.Ws), "<workspace>\\installs");
        using (var c = new Capture(inWorkspace: false))
        {
            Assert.Equal(c.Records, InstallLedger.Find(c.Ws), "another profile's workspace of the same instance");
            File.WriteAllText(Path.Combine(c.Records, "capture.json"), new JsonObject { ["kind"] = "mo2-capture-store", ["instance"] = @"C:\Elsewhere" }.ToJsonString());
            Assert.Null(InstallLedger.Find(c.Ws), "not one bound to another instance");
            Assert.Equal(Path.GetFullPath(c.Root), InstallLedger.Find(c.Ws, c.Root), "--records wins");
        }
    }

    // ------------------------------------------------------------------ RIC import

    private static JsonObject RicSave(string option = "Option A", bool chosen = true) => new()
    {
        ["steps"] = new JsonArray(new JsonObject
        {
            ["title"] = "Main", ["widgetIndex"] = 0,
            ["groups"] = new JsonArray(new JsonObject
            {
                ["title"] = "Pick", ["widgetIndex"] = 0,
                ["choices"] = new JsonArray(
                    new JsonObject { ["text"] = option, ["isChecked"] = chosen, ["widgetIndex"] = 0 },
                    new JsonObject { ["text"] = "Option B", ["isChecked"] = !chosen }),
            }),
        }),
    };

    private static (string Ric, string Instance, string Mods) RicSetup(Capture c, params string[] mods)
    {
        var ric = RicImport.SavesDirectory(Path.Combine(c.Root, "plugin-data"), "Skyrim Special Edition", "v4");
        Directory.CreateDirectory(ric);
        foreach (var m in mods) c.Folder(m, m + ".7z");
        return (ric, c.Root, c.Mods);
    }

    [Test]
    public static void Ric_saves_become_an_installer_choices_record_with_every_choice()
    {
        using var c = new Capture();
        var (ric, inst, mods) = RicSetup(c, "Example Mod", "No Installer");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), RicSave().ToJsonString());
        File.WriteAllText(Path.Combine(ric, "Uninstalled.json"), RicSave().ToJsonString());
        Assert.True(ric.EndsWith(Path.Combine("saves_v4", "Skyrim_Special_Edition")), "RIC's game folder is v3-escaped: " + ric);
        var doc = RicImport.Build(inst, mods, ric);
        var entry = doc["mods"]!["Example Mod"]!;
        Assert.Equal("recorded-at-install", entry["provenance"]!.GetValue<string>(), "provenance");
        Assert.Equal("Option A", entry["selected"]![0]!["option"]!.GetValue<string>(), "selected kept");
        Assert.Equal("Option B", entry["unselected"]![0]!["option"]!.GetValue<string>(), "unselected kept");
        Assert.Equal("[0,0,1]", entry["unselected"]![0]!["ricPosition"]!.ToJsonString(), "position");
        Assert.Equal("[0,0,-1]", entry["unselected"]![0]!["ricWidgetIndices"]!.ToJsonString(), "a missing widgetIndex is -1");
        Assert.Equal("unverified", entry["installationMatch"]!["status"]!.GetValue<string>(), "RIC never verifies an installation");
        Assert.NotNull(entry["installationMatch"]!["metadataAtImport"], "meta.ini evidence");
        var info = doc["ricImport"]!;
        Assert.Equal("skysteward.ricimport", info["producer"]!.GetValue<string>(), "SkySteward's producer, so SkySteward's checker reads it");
        Assert.Equal("Uninstalled.json", info["unmatchedSaves"]![0]!["file"]!.GetValue<string>(), "a save with no folder");
        Assert.Equal("No Installer", info["modsWithoutSave"]![0]!["mod"]!.GetValue<string>(), "a folder with no save");
        var out1 = Path.Combine(c.Root, "out", "choices.json");
        RicImport.WriteNew(out1, doc, mods, ric);
        Assert.True(File.Exists(out1), "written");
        Assert.True(Throws(() => RicImport.WriteNew(out1, doc, mods, ric)).Contains("already exists"), "never overwrites");
        Assert.True(Throws(() => RicImport.WriteNew(Path.Combine(mods, "x.json"), doc, mods, ric)).Contains("outside"), "never inside the mods folder");
    }

    [Test]
    public static void A_merge_keeps_an_unchanged_record_and_replaces_a_changed_one_only_when_named()
    {
        using var c = new Capture();
        var (ric, inst, mods) = RicSetup(c, "Example Mod");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), RicSave().ToJsonString());
        var first = Path.Combine(c.Root, "out", "one.json");
        RicImport.WriteNew(first, RicImport.Build(inst, mods, ric), mods, ric);
        var again = RicImport.Build(inst, mods, ric, merge: first);
        Assert.Equal("[\"Example Mod\"]", again["ricImport"]!["unchangedMods"]!.ToJsonString(), "the same observation is unchanged");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), RicSave("Option C").ToJsonString());
        Assert.True(Throws(() => RicImport.Build(inst, mods, ric, merge: first)).Contains("--replace"), "a different record needs --replace");
        var replaced = RicImport.Build(inst, mods, ric, merge: first, replace: ["example mod"]);
        Assert.Equal("Option C", replaced["mods"]!["Example Mod"]!["selected"]![0]!["option"]!.GetValue<string>(), "replaced");
        Assert.Equal("[\"Example Mod\"]", replaced["ricImport"]!["replacedMods"]!.ToJsonString(), "named as replaced");
    }

    [Test]
    public static void Unusable_saves_refuse_the_whole_import()
    {
        using var c = new Capture();
        var (ric, inst, mods) = RicSetup(c, "Example Mod");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), "{\"steps\":[],\"steps\":[]}");
        Assert.Contains("not usable JSON", Throws(() => RicImport.Build(inst, mods, ric)), "a repeated key");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), "{\"steps\":[{\"title\":\"S\",\"groups\":[{\"title\":\"G\",\"choices\":[{\"text\":\"T\",\"isChecked\":true,\"widgetIndex\":-2}]}]}]}");
        Assert.Contains("invalid widgetIndex", Throws(() => RicImport.Build(inst, mods, ric)), "a widgetIndex below -1");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), "{\"steps\":[{\"title\":\"S\",\"groups\":[{\"title\":\"G\",\"choices\":[{\"text\":\"T\",\"isChecked\":1}]}]}]}");
        Assert.Contains("boolean isChecked", Throws(() => RicImport.Build(inst, mods, ric)), "isChecked must be a boolean");
        File.WriteAllText(Path.Combine(ric, "Example Mod.json"), "{\"steps\":[]}");
        Assert.Contains("no captured choices", Throws(() => RicImport.Build(inst, mods, ric)), "an empty save");
        File.Delete(Path.Combine(ric, "Example Mod.json"));
        File.WriteAllText(Path.Combine(ric, "Other.json"), RicSave().ToJsonString());
        Assert.Contains("no RIC save matched", Throws(() => RicImport.Build(inst, mods, ric)), "nothing matched");
    }

    [Test]
    public static void The_v3_layout_escapes_by_code_point()
    {
        Assert.Equal("Caf__Mod_.json", RicImport.SaveFilename("Café Mod!", "v3"), "one '_' per character");
        Assert.Equal("a_b.json", RicImport.SaveFilename("a\U0001F600b", "v3"), "a character outside the BMP is one '_', as in Python");
        Assert.Equal("Café Mod!.json", RicImport.SaveFilename("Café Mod!", "v4"), "v4 keeps the folder name");
        Assert.Contains("v3 or v4", Throws(() => RicImport.SaveFilename("x", "v5")), "other layouts refused");
    }

    [Test]
    public static void Times_are_written_as_python_isoformat()
    {
        Assert.Equal("2026-12-01T10:00:00+00:00", RicImport.Utc(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc)), "no fraction when there is none");
        Assert.Equal("2026-12-01T10:00:00.123400+00:00", RicImport.Utc(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc).AddTicks(1_234_000)), "microseconds");
        // file times in 100 ns ticks since 1970, as Python 3.12 printed them (os.stat's sec + nsec * 1e-9 as a double, rounded half-even)
        DateTime At(long ticksSince1970) => DateTime.UnixEpoch.AddTicks(ticksSince1970);
        Assert.Equal("2025-12-20T22:24:30.197750+00:00", RicImport.Utc(At(17662694701977497)), "rounded, not cut");
        Assert.Equal("2025-12-20T22:24:30+00:00", RicImport.Utc(At(17662694700000005)), "under half a microsecond");
        Assert.Equal("2025-12-20T22:24:31+00:00", RicImport.Utc(At(17662694709999996)), "rounding carries into the second");
        Assert.Equal("2025-12-20T22:25:12.736521+00:00", RicImport.Utc(At(17662695127365205)), "seconds + nanoseconds as os.stat adds them");
    }

    private static string Throws(Action a)
    {
        try { a(); }
        catch (RicRefusal e) { return e.Message; }
        throw new AssertException("expected a refusal");
    }
}
