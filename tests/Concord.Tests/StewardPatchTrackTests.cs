// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_patchtrack.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Adapts ideas and models from HappyCRappy (https://github.com/Synthesis-Collective/HappyCRappy,
// fe6b18d4b66acb22eb26736cdd58f53fcd03421d) by A Piranha, reused with the author's permission.
// Changes from the original: Python unittest to Concord's runner, one [Test] per test of SkySteward's; profile facts come from
// Concord's builder (TrackFacts) instead of pagetext, so the synthetic game folder holds the five base masters; the
// simulated spills echo houseCARL 2.2.3's query (project depth "4" on body reads); SkySteward's ledger and age inputs are
// written as the JSON SkySteward's installations.py and patchage.py produce; SkySteward's test_local_archive_does_not_need_age_pages_or_key
// (patchreview prepare) belongs to the patch-age lane and is not here.

using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Steward.PatchTrack;

namespace Concord.Tests;

/// <summary>stewardtrack1221: synthetic HappyCRappy writer shapes and housecarl_records spills. No server, no real
/// profile, no network.</summary>
public static class StewardPatchTrackTests
{
    internal const string BASE = "Base.esm", CITY = "Expansion.esp", JK = "JK.esp", PATCH = "Door Patch.esp", LATE = "Later.esp";
    internal const string DOOR = "000801:Base.esm", OTHER = "000802:Base.esm", CONTROL = "000803:Base.esm";
    internal static readonly string[] BaseMasters = ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];

    /// <summary>A minimal TES4 header (HEDR, CNAM, MAST/DATA per master): enough to read the masters from.</summary>
    internal static byte[] PluginBytes(IEnumerable<string> masters, string tag = "")
    {
        static byte[] Sub(string t, byte[] data) => [.. Encoding.ASCII.GetBytes(t), .. BitConverter.GetBytes((ushort)data.Length), .. data];
        var body = new List<byte>();
        body.AddRange(Sub("HEDR", [.. BitConverter.GetBytes(1.71f), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(0x800u)]));
        body.AddRange(Sub("CNAM", [.. Encoding.ASCII.GetBytes(tag.Length > 0 ? tag : "fixture"), 0]));
        foreach (var m in masters)
        {
            body.AddRange(Sub("MAST", [.. Encoding.ASCII.GetBytes(m), 0]));
            body.AddRange(Sub("DATA", new byte[8]));
        }
        var head = new List<byte>(Encoding.ASCII.GetBytes("TES4"));
        head.AddRange(BitConverter.GetBytes((uint)body.Count));
        head.AddRange(BitConverter.GetBytes(0u));
        head.AddRange(BitConverter.GetBytes(0u));
        head.AddRange(BitConverter.GetBytes((ushort)0));
        head.AddRange(BitConverter.GetBytes((ushort)0));
        head.AddRange(BitConverter.GetBytes((ushort)44));
        head.AddRange(BitConverter.GetBytes((ushort)0));
        return [.. head, .. body];
    }

    internal static JsonObject Read(string path) => (JsonObject)JsonNode.Parse(File.ReadAllBytes(path))!;

    internal static string WriteJson(string path, JsonNode doc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, doc.ToJsonString(), new UTF8Encoding(false));
        return path;
    }

    internal static JsonObject Fields(int x, int @lock = 0, bool deleted = false, string kind = "PlacedObject") => new()
    {
        ["type"] = kind,
        ["fields"] = new JsonObject { ["Placement.X"] = x.ToString(), ["Lock.Level"] = @lock.ToString(), ["IsDeleted"] = deleted ? "True" : "False" },
    };

    /// <summary>JSONhandler&lt;ModSnapshot&gt; + StringEnumConverter. Real FormType contains an assembly-qualified name.</summary>
    private static JsonObject Legacy(string fmt = "JSON") => new()
    {
        ["CRModKey"] = PATCH, ["DateTaken"] = "2026-01-28T12:30:05.1234567", ["Version"] = "1.0.0",
        ["SnapshotsByType"] = new JsonArray(new JsonObject
        {
            ["FormKey"] = DOOR, ["FormType"] = "Untrusted.Example, Assembly", ["RecordType"] = "PlacedObjects",
            ["OverrideOrder"] = new JsonArray(CITY, PATCH),
            ["ContextSnapshots"] = new JsonArray([.. new[] { CITY, PATCH }.Select(n => (JsonNode)new JsonObject
            {
                ["SourceModKey"] = n, ["SerializationType"] = fmt, ["SerializationString"] = fmt == "JSON" ? "{\"Lock\": 2}" : "Lock: 2\n!unknown\n",
            })]),
        }),
    };

    /// <summary>One test's synthetic MO2 instance, facts, houseCARL spills and command runs (SkySteward's Workflow class).</summary>
    internal sealed class Flow : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "ss-tracking-" + Guid.NewGuid().ToString("N")[..10]);
        public List<string> Order = [BASE, CITY, JK, PATCH, LATE];
        public readonly string Game, Inst, Profile;
        public readonly Dictionary<string, string[]> Masters = new()
            { [BASE] = [], [CITY] = [BASE], [JK] = [BASE], [PATCH] = [BASE, CITY, JK], [LATE] = [BASE] };
        public Dictionary<string, Dictionary<string, JsonObject>> Data;
        public int I;
        public string Facts = "", Track = "", Plan = "", Status = "", Epoch = "";

        public Flow()
        {
            Game = Path.Combine(Root, "game");
            Directory.CreateDirectory(Path.Combine(Game, "Data"));
            foreach (var m in BaseMasters) File.WriteAllBytes(Path.Combine(Game, "Data", m), PluginBytes([]));
            Inst = Path.Combine(Root, "MO2");
            Profile = Path.Combine(Inst, "profiles", "P");
            Directory.CreateDirectory(Profile);
            File.WriteAllText(Path.Combine(Inst, "ModOrganizer.ini"), $"[General]\ngamePath={Game.Replace('\\', '/')}\nselected_profile=P\n");
            foreach (var n in Order)
            {
                var d = Path.Combine(Inst, "mods", n);
                Directory.CreateDirectory(d);
                File.WriteAllBytes(Path.Combine(d, n), PluginBytes(Masters[n]));
                File.WriteAllText(Path.Combine(d, "meta.ini"), "[General]\nversion=1.0\n");
            }
            File.WriteAllText(Path.Combine(Profile, "plugins.txt"), string.Concat(Order.Select(n => "*" + n + "\n")));
            File.WriteAllText(Path.Combine(Profile, "loadorder.txt"), string.Concat(Order.Select(n => n + "\n")));
            File.WriteAllText(Path.Combine(Profile, "modlist.txt"), string.Concat(Order.AsEnumerable().Reverse().Select(n => "+" + n + "\n")));
            Data = new()
            {
                [DOOR] = new() { [BASE] = Fields(10), [CITY] = Fields(10), [JK] = Fields(10), [PATCH] = Fields(10, 5) },
                [OTHER] = new() { [BASE] = Fields(1), [CITY] = Fields(1), [JK] = Fields(1), [LATE] = Fields(7) },
                [CONTROL] = new() { [BASE] = Fields(1), [CITY] = Fields(2), [JK] = Fields(2) },
            };
            Export();
            Track = Cli("track", ["--facts", Facts, "--patch", PATCH]);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Export()
        {
            I++;
            Facts = Path.Combine(Root, $"facts{I}", "profile-facts.json");
            WriteJson(Facts, TrackFacts.Build(Inst, "P"));
            Order = Read(Facts)["activePlugins"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()).ToList();
        }

        public (int Code, string Out, string Err) Run(params string[] args)
        {
            var (o, e) = (new StringWriter(), new StringWriter());
            var code = Concord.Cli.Program.RunPatchTrack(args, o, e);
            return (code, o.ToString(), e.ToString());
        }

        /// <summary>One command; fail = it must be refused (and leave no output). Returns the output path, the refusal
        /// text, or for next the owed calls.</summary>
        public string Cli(string command, string[] args, bool fail = false, string? @out = null)
        {
            I++;
            @out ??= Path.Combine(Root, command == "plan" ? $"work{I}" : $"result{I}.json");
            var all = new List<string> { command };
            all.AddRange(args);
            if (command != "next") all.AddRange(["--out", @out]);
            var (code, so, se) = Run([.. all]);
            Assert.Equal(fail ? 2 : 0, code, $"{command} exit ({so}{se})");
            if (fail)
            {
                Assert.True(se.StartsWith("REFUSED:"), "refusal sentence: " + se);
                if (command != "next") Assert.False(File.Exists(@out) || Directory.Exists(@out), "no output written");
                return se;
            }
            if (command == "next") return so;
            return command == "plan" ? Path.Combine(@out, "plan.json") : @out;
        }

        public JsonArray Next() => (JsonNode.Parse(Cli("next", ["--plan", Plan]))!["housecarl_records"] as JsonArray)!;

        /// <summary>What houseCARL 2.2.3 writes for one call: the manifest (query echo, counts, epoch, created) and the rows.</summary>
        public void Spill(JsonObject call)
        {
            var scope = call["plugins"]?["names"]?[0]?.GetValue<string>();
            var form = call["project"]!["form"]!.GetValue<string>();
            var query = new JsonObject { ["form"] = form };
            var ids = (call["formids"] as JsonArray)?.Select(f => f!.GetValue<string>()).ToList();
            if (scope != null) query["plugins"] = scope;
            else query["formids"] = $"{ids!.Count} inline formid(s)";
            if (form == "tree")
            {
                query["versus"] = "winner";
                if (scope == null) query["source"] = "winner";
            }
            else
            {
                query["source"] = call["source"]!.GetValue<string>();
                if (call["project"]!["depth"] is { } depth) query["depth"] = depth.ToJsonString();
            }
            var rows = new List<JsonObject>();
            foreach (var (fid, contributions) in Data)
            {
                if (scope != null && !contributions.ContainsKey(scope) || scope == null && !ids!.Contains(fid)) continue;
                var order = Order.Where(contributions.ContainsKey).ToList();
                var winner = order[^1];
                if (form == "tree")
                    rows.Add(new JsonObject
                    {
                        ["formid"] = fid, ["type"] = contributions[winner]["type"]!.DeepClone(), ["reference"] = winner,
                        ["touchers"] = new JsonArray([.. order.Select(n => (JsonNode)n)]),
                        ["nodes"] = new JsonArray([.. order.Select(n => (JsonNode)new JsonObject
                            { ["plugin"] = n, ["is_winner"] = n == winner, ["is_reference"] = n == winner, ["complete"] = true })]),
                    });
                else
                {
                    var n = call["source"]!.GetValue<string>();
                    var body = contributions[n];
                    rows.Add(new JsonObject
                    {
                        ["formid"] = fid, ["type"] = body["type"]!.DeepClone(), ["runtime_formid"] = I.ToString("x8"), ["editorid"] = "Fixture",
                        ["winner"] = winner, ["override_depth"] = order.Count, ["source"] = n,
                        ["fields"] = new JsonArray([.. body["fields"]!.AsObject().Select(p => (JsonNode)new JsonObject { ["path"] = p.Key, ["value"] = p.Value!.DeepClone() })]),
                    });
                }
            }
            var header = new JsonObject
            {
                ["tool"] = "housecarl_records", ["housecarl_artifact"] = 1, ["query"] = query, ["row_count"] = rows.Count, ["total"] = rows.Count,
                ["epoch"] = Epoch, ["created"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffzzz"), ["identity"] = "formid",
            };
            File.WriteAllText(call["to_file"]!.GetValue<string>(), string.Join("\n", new[] { header }.Concat(rows).Select(r => r.ToJsonString())), new UTF8Encoding(false));
        }

        public string StatusText(string? epoch = null)
        {
            var n = Order.Count;
            return $"load order status — profile 'P'\nserver:   synthetic\ninstance: {Inst}\n" +
                   $"  active:   {n}  ({n} checked + 0 implicit masters/CC)\n" +
                   $"resolver: {n} plugins resolved to real files  epoch={epoch ?? Epoch}\n";
        }

        public void Prepare(params string[] flags)
        {
            Plan = Cli("plan", ["--facts", Facts, "--patch", PATCH, "--track", Track, .. flags]);
            Epoch = $"e2-epoch{I}";
            Status = Path.Combine(Path.GetDirectoryName(Plan)!, "status.txt");
            File.WriteAllText(Status, StatusText(), new UTF8Encoding(false));
            var calls = Read(Plan)["housecarl_records"]!.AsArray();
            for (var round = 0; round < 6; round++)
            {
                foreach (var call in calls) Spill((JsonObject)call!);
                calls = Next();
                if (calls.Count == 0) return;
            }
            throw new AssertException("capture did not converge");
        }

        public string Capture(params string[] flags)
        {
            Prepare(flags);
            return Collect();
        }

        public string Collect(bool fail = false) => Cli("capture", ["--plan", Plan, "--status", Status], fail);

        public string Review(string snap, params string[] extra) =>
            Cli("review", ["--snapshot", snap, "--id", $"d{I}", "--scope", "harbour doors", "--reason", "Lock tested", "--decision", "Keep lock 5",
                "--by", "Tester", "--basis", "user-preference", .. extra]);

        public JsonObject Compare(string current, params string[] extra) => Read(Cli("compare", ["--current", current, .. extra]));

        public void Update(string plugin = CITY)
        {
            File.WriteAllBytes(Path.Combine(Inst, "mods", plugin, plugin), PluginBytes(Masters[plugin], $"update{I}"));
            Export();
        }

        public string Imported(JsonObject doc, bool fail = false)
        {
            var path = WriteJson(Path.Combine(Root, $"legacy{I}.yaml"), doc);
            var original = File.ReadAllBytes(path);
            var result = Cli("import", ["--file", path, "--instance", Inst, "--profile", "P"], fail);
            Assert.True(original.SequenceEqual(File.ReadAllBytes(path)), "the imported file is never changed");
            return result;
        }
    }

    internal static JsonObject Find(JsonObject report, string key = DOOR) =>
        (JsonObject)report["records"]!.AsArray().Concat((report["unchanged"] as JsonArray) ?? []).First(r => r!["formid"]!.GetValue<string>() == key)!;

    private static List<string> Strings(JsonNode? a) => (a as JsonArray ?? []).Select(n => n!.GetValue<string>()).ToList();

    private static string S(JsonNode? n) => n?.GetValue<string>() ?? "<null>";

    private static void With(Action<Flow> body)
    {
        using var f = new Flow();
        body(f);
    }

    [Test]
    public static void StewardTrack_ReviewTwoUpdatesLocalEditAndOfflineReplay() => With(f =>
    {
        var before = f.Capture();
        var review = f.Review(before, "--dismiss", DOOR);
        var frozen = File.ReadAllBytes(review);
        f.Data[DOOR][CITY] = Fields(20);
        f.Update();
        var now = f.Capture();
        Assert.True(S(Read(before)["epoch"]) != S(Read(now)["epoch"]), "a new capture has its own epoch");
        var report = f.Compare(now, "--reviews", review);
        var door = Find(report);
        Assert.Equal(PATCH, S(door["winnerNow"]), "patch still wins");
        Assert.Equal(DOOR, string.Join(",", Strings(report["skyWright"]!["formids"])), "world record for SkyWright");
        Assert.Equal(0, report["dismissed"]!.AsArray().Count, "nothing dismissed after a change");
        Assert.True(report["files"]!.AsArray().First(x => S(x!["plugin"]) == CITY)!["changed"]!.GetValue<bool>(), "master file changed");
        var changes = door["patchFields"]!.AsArray().Where(x => S(x!["plugin"]) == CITY).ToDictionary(x => S(x!["path"]), x => (JsonObject)x!);
        Assert.Contains("matches earlier", S(changes["Placement.X"]["observation"]), "patch keeps the old position");
        Assert.Equal("10|20|10", string.Join("|", new[] { "before", "after", "winningValue" }.Select(k => S(changes["Placement.X"][k]))), "values");
        Assert.Equal("independent patch difference", S(changes["Lock.Level"]["observation"]), "the patch's own lock");
        Assert.True(frozen.SequenceEqual(File.ReadAllBytes(review)), "review file unchanged");
        f.Data[DOOR][PATCH] = Fields(20, 5);
        f.Update(PATCH);
        var fixedSnap = f.Capture();
        door = Find(f.Compare(fixedSnap, "--reviews", review));
        Assert.True(door["patchFields"]!.AsArray().Any(x => S(x!["observation"]) == "forwards current value"), "fixed patch forwards");
        var nextReview = f.Review(fixedSnap, "--reviews", review, "--dismiss", DOOR);
        var log = Read(nextReview);
        Assert.Equal(0, TrackRecords.Check(log).Count, "decisions hold: " + string.Join("; ", TrackRecords.Check(log)));
        Assert.Equal("superseded", S(log["decisions"]![0]!["status"]), "old review superseded");
        Assert.Equal(S(log["decisions"]![0]!["id"]), S(log["decisions"]![1]!["supersedes"]), "supersedes link");
        Assert.Equal(DOOR, string.Join(",", Strings(f.Compare(f.Capture(), "--reviews", nextReview)["dismissed"])), "dismissed when unchanged");
        f.Data[DOOR][CITY] = Fields(30);
        f.Update();
        var later = f.Capture();
        Directory.Delete(f.Inst, true);
        report = f.Compare(later, "--reviews", nextReview);
        Assert.Equal(Path.GetFullPath(fixedSnap), S(report["before"]!["path"]), "the reviewed snapshot is the baseline");
        Assert.Equal("20", S(Find(report)["patchFields"]!.AsArray().First(x => S(x!["plugin"]) == CITY && S(x!["path"]) == "Placement.X")!["before"]), "before value");
        Assert.True(frozen.SequenceEqual(File.ReadAllBytes(review)), "first review file still unchanged");
    });

    [Test]
    public static void StewardTrack_SharedInventorySameValueControlAndNoHistory() => With(f =>
    {
        var full = f.Capture();
        var narrow = f.Capture("--patch-only");
        f.Data[OTHER][CITY] = Fields(3);
        f.Update();
        var current = f.Capture();
        var report = f.Compare(current, "--before", full);
        Assert.Equal("new disagreement", S(Find(report, OTHER)["outsidePatch"]), "outside disagreement");
        Assert.Equal(LATE, S(Find(report, OTHER)["winnerNow"]), "winner");
        Assert.Equal(BASE, string.Join(",", Strings(report["inheritedExcluded"])), "inherited master excluded");
        Assert.False(report["records"]!.AsArray().Any(r => S(r!["formid"]) == CONTROL), "control not flagged");
        var allRows = f.Compare(current, "--before", full, "--all");
        Assert.Equal("same projected values", S(Find(allRows, CONTROL)["outsidePatch"]), "control");
        foreach (var flags in new[] { Array.Empty<string>(), ["--before", narrow] })
            Assert.Equal("present now, previous state unknown", S(Find(f.Compare(current, flags), OTHER)["outsidePatch"]), "no history");
    });

    [Test]
    public static void StewardTrack_ExtraUpdatedPluginAndAbsenceInEarlierInventory() => With(f =>
    {
        f.Data[OTHER].Remove(JK);
        var old = f.Capture("--include", LATE);
        f.Data[OTHER][JK] = Fields(3);
        var report = f.Compare(f.Capture("--include", LATE), "--before", old);
        Assert.Equal("also present before", S(Find(report, OTHER)["outsidePatch"]), "included plugin");
        f.Data[OTHER].Remove(JK);
        old = f.Capture();
        f.Data[OTHER][JK] = Fields(3);
        report = f.Compare(f.Capture(), "--before", old);
        Assert.Equal("new disagreement", S(Find(report, OTHER)["outsidePatch"]), "absent before");
    });

    [Test]
    public static void StewardTrack_OrderOnlyChangeAndRuntimeNumbering() => With(f =>
    {
        f.Data[DOOR][LATE] = Fields(10, 5);
        var before = f.Capture();
        Assert.Equal(0, f.Compare(f.Capture(), "--before", before)["records"]!.AsArray().Count, "runtime numbering is no change");
        var n = f.Order.Count;
        (f.Order[n - 2], f.Order[n - 1]) = (LATE, PATCH);
        File.WriteAllText(Path.Combine(f.Profile, "plugins.txt"), string.Concat(f.Order.Select(x => "*" + x + "\n")));
        File.WriteAllText(Path.Combine(f.Profile, "loadorder.txt"), string.Concat(f.Order.Select(x => x + "\n")));
        f.Export();
        var changed = Find(f.Compare(f.Capture(), "--before", before));
        Assert.Equal("contributor order changed|winner changed", string.Join("|", Strings(changed["changes"])), "changes");
        Assert.Equal($"{LATE}|{PATCH}", S(changed["winnerBefore"]) + "|" + S(changed["winnerNow"]), "winners");
    });

    [Test]
    public static void StewardTrack_FollowDroppedPatchRecordEvenWithoutCurrentParticipants() => With(f =>
    {
        var previous = f.Capture();
        f.Data[DOOR].Remove(PATCH);
        f.Data[DOOR][CITY] = Fields(20);
        f.Data[DOOR][LATE] = Fields(21);
        var current = f.Capture("--previous", previous);
        var door = Find(f.Compare(current, "--before", previous));
        Assert.Equal(LATE, S(door["winnerNow"]), "winner now");
        Assert.True(Strings(door["changes"]).Contains(PATCH + " contribution removed"), "removed");
        Assert.True(Strings(door["changes"]).Contains("winner changed"), "winner changed");
        Assert.True(door["winnerChanges"]!.AsArray().Any(c => S(c!["after"]) == "21"), "winner field change");
        Assert.Equal("previously covered by the patch", S(door["outsidePatch"]), "outside");
    });

    [Test]
    public static void StewardTrack_LedgerAndUnresolvedAuthorTargetStaySeparateFromReview() => With(f =>
    {
        var ledger = WriteJson(Path.Combine(f.Root, "history.json"), new JsonObject
        {
            ["schemaVersion"] = 2, ["kind"] = "installations", ["instance"] = f.Inst, ["modsDirectory"] = Path.Combine(f.Inst, "mods"),
            ["installations"] = new JsonArray(new JsonObject
            {
                ["id"] = "update3", ["mod"] = CITY, ["operation"] = "install", ["previousEventId"] = null, ["priorStateUnknown"] = null,
                ["date"] = "2026-01-28", ["archive"] = new JsonObject { ["path"] = Path.Combine(f.Root, "main.zip"), ["sha256"] = new string('0', 64) },
                ["choices"] = new JsonObject { ["status"] = "unknown", ["reason"] = "fixture" },
            }),
        });
        var factsSha = TrackJson.Digest(File.ReadAllBytes(f.Facts));
        var age = WriteJson(Path.Combine(f.Root, "age.json"), new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "patch-age", ["facts"] = new JsonObject { ["path"] = f.Facts, ["sha256"] = factsSha },
            ["comparisons"] = new JsonArray(new JsonObject
            {
                ["patch"] = PATCH, ["master"] = CITY, ["chronology"] = "unknown",
                ["baseline"] = new JsonObject { ["requestedFileId"] = 8, ["evidence"] = "release notes", ["gap"] = "no catalogue page" },
            }),
            ["plugins"] = new JsonObject { [PATCH] = new JsonObject(), [CITY] = new JsonObject() }, ["coverageGaps"] = new JsonArray(),
        });
        var current = f.Capture("--history", ledger, "--age", age);
        var report = f.Compare(current);
        var city = report["files"]!.AsArray().First(r => S(r!["plugin"]) == CITY)!;
        Assert.Equal("update3", string.Join(",", Strings(city["eventsNow"]!["eventIds"])), "ledger events");
        var target = report["age"]!["pairs"]![0]!["baseline"]!;
        Assert.Equal("8|release notes", target["requestedFileId"]!.ToJsonString() + "|" + S(target["evidence"]), "age target");
        Assert.True(target["gap"] != null, "the age gap is kept");
        Assert.Null(report["review"], "no review");
    });

    [Test]
    public static void StewardTrack_IncompleteOldInventoryCannotProveNovelty() => With(f =>
    {
        f.Prepare();
        var path = Path.Combine(Path.GetDirectoryName(f.Plan)!, "plugin-6.jsonl");   // Expansion.esp after the five base masters
        var lines = File.ReadAllLines(path).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        lines[0]["row_count"] = lines[0]["row_count"]!.GetValue<int>() - 1;
        File.WriteAllText(path, string.Join("\n", new[] { lines[0] }.Concat(lines.Skip(1).Where(r => S(r["formid"]) != OTHER)).Select(r => r.ToJsonString())));
        var previous = f.Collect();
        f.Data[OTHER][CITY] = Fields(3);
        var report = f.Compare(f.Capture(), "--before", previous);
        Assert.Equal("present now, previous state unknown", S(Find(report, OTHER)["outsidePatch"]), "incomplete before");
    });

    [Test]
    public static void StewardTrack_WrongScopeWrongOrderAndTruncatedNodes() => With(f =>
    {
        f.Prepare();
        var path = Path.Combine(Path.GetDirectoryName(f.Plan)!, "patch.jsonl");
        var lines = File.ReadAllLines(path).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        var (header, row) = (lines[0], lines[1]);
        void Save() => File.WriteAllText(path, header.ToJsonString() + "\n" + row.ToJsonString());
        var touchers = row["touchers"]!.AsArray().Select(x => x!.DeepClone()).ToList();
        row["touchers"] = new JsonArray([.. touchers.AsEnumerable().Reverse()]);
        Save();
        f.Collect(fail: true);
        row["touchers"] = new JsonArray([.. touchers.Select(t => t.DeepClone())]);
        row["nodes"]!.AsArray().RemoveAt(row["nodes"]!.AsArray().Count - 1);
        Save();
        Assert.False(Read(f.Collect())["records"]![DOOR.ToLowerInvariant()]!["chainComplete"]!.GetValue<bool>(), "truncated nodes");
        header["query"]!["plugins"] = CITY;
        Save();
        f.Collect(fail: true);
    });

    /// <summary>Windows stamps a file up to 16 ms behind the clock programs read: a status file written right after the plan
    /// can look older than it, across a full second too.</summary>
    [Test]
    public static void StewardTrack_AFileClockBehindByMillisecondsIsNoOldStatus() => With(f =>
    {
        f.Prepare();
        var second = TrackJson.WholeSeconds(TrackJson.ParseTime(S(Read(f.Plan)["createdUtc"])!));
        File.SetLastWriteTimeUtc(f.Status, second.AddMilliseconds(-10).UtcDateTime);
        f.Collect();
        File.SetLastWriteTimeUtc(f.Status, second.AddMilliseconds(-200).UtcDateTime);
        Assert.Contains("predates", f.Collect(fail: true), "a really older one is still refused");
    });

    [Test]
    public static void StewardTrack_OldStatusOrInconsistentPluginHashIsRefused() => With(f =>
    {
        f.Prepare();
        File.SetLastWriteTimeUtc(f.Status, DateTimeOffset.FromUnixTimeSeconds(1_500_000_000).UtcDateTime);
        Assert.Contains("predates", f.Collect(fail: true), "old status");
        var facts = Read(f.Facts);
        facts["activePlugins"]![0]!["sha256"] = new string('a', 64);
        WriteJson(f.Facts, facts);
        Assert.Contains("hash", f.Cli("plan", ["--facts", f.Facts, "--track", f.Track, "--patch", PATCH], fail: true), "hash");
    });

    [Test]
    public static void StewardTrack_MissingProjectedValueNeverProvesDisagreement() => With(f =>
    {
        var previous = f.Capture();
        f.Prepare();
        var path = Path.Combine(Path.GetDirectoryName(f.Plan)!, "plugin-6.jsonl");
        var lines = File.ReadAllLines(path).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        var entry = lines.Skip(1).First(r => S(r["formid"]) == CONTROL);
        entry["fields"]![0] = new JsonObject { ["path"] = "Placement.X", ["note"] = "unavailable" };
        File.WriteAllText(path, string.Join("\n", lines.Select(r => r.ToJsonString())));
        var report = f.Compare(f.Collect(), "--before", previous);
        Assert.Equal("unassessed", S(Find(report, CONTROL)["outsidePatch"]), "unread value");
        Assert.True(Find(report, CONTROL)["gaps"]!.AsArray().Count > 0, "gap");
    });

    [Test]
    public static void StewardTrack_ObservationAndReviewFilesCannotBeOverwritten() => With(f =>
    {
        var snap = f.Capture();
        var decision = f.Review(snap);
        foreach (var path in new[] { snap, decision })
        {
            var original = File.ReadAllBytes(path);
            var (code, _, err) = f.Run("capture", "--plan", f.Plan, "--status", f.Status, "--out", path);
            Assert.Equal(2, code, "refused");
            Assert.Contains("REFUSED:", err, "refusal");
            Assert.True(original.SequenceEqual(File.ReadAllBytes(path)), "unchanged");
        }
    });

    [Test]
    public static void StewardTrack_RemappedTypeRemovedOverrideAndDeletedWinner() => With(f =>
    {
        var before = f.Capture();
        f.Data[DOOR][CITY] = Fields(11, kind: "Armor");
        f.Data[DOOR].Remove(JK);
        f.Data[DOOR][PATCH] = Fields(10, deleted: true);
        f.Data[CONTROL][PATCH] = Fields(1);
        var report = f.Compare(f.Capture(), "--before", before);
        var changes = Strings(Find(report)["changes"]);
        foreach (var c in new[] { CITY + " type changed", JK + " contribution removed", PATCH + " deleted" })
            Assert.True(changes.Contains(c), c + " in " + string.Join("; ", changes));
        Assert.Equal("deleted", S(Find(report)["winningState"]), "deleted winner");
        Assert.True(Strings(Find(report, CONTROL)["changes"]).Contains(PATCH + " contribution added"), "added");
    });

    [Test]
    public static void StewardTrack_UnreadBodyAndPartialInventoryAreNeverClearance() => With(f =>
    {
        var before = f.Capture();
        f.Prepare();
        var path = Path.Combine(Path.GetDirectoryName(f.Plan)!, "plugin-6.jsonl");
        var lines = File.ReadAllLines(path).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        lines[0]["total"] = lines[0]["total"]!.GetValue<int>() + 1;
        lines[1]["fields"]!.AsArray().Add(new JsonObject { ["path"] = "…", ["note"] = "truncated" });
        File.WriteAllText(path, string.Join("\n", lines.Select(r => r.ToJsonString())));
        var report = f.Compare(f.Collect(), "--before", before);
        Assert.True(Find(report)["gaps"]!.AsArray().Count > 0, "record gap");
        Assert.True(Strings(report["gaps"]).Any(g => g.Contains("is not complete, so something may be missing")), "paged");
        File.Delete(path);
        report = f.Compare(f.Collect(), "--before", before);
        Assert.True(Find(report)["gaps"]!.AsArray().Count > 0, "gap without the file");
        Assert.False(Strings(Find(report)["changes"]).Contains(CITY + " contribution removed"), "no removal claimed");
    });

    [Test]
    public static void StewardTrack_TamperedStaleAndMixedArtifacts() => With(f =>
    {
        f.Prepare();
        var path = Path.Combine(Path.GetDirectoryName(f.Plan)!, "plugin-6.jsonl");
        var original = File.ReadAllBytes(path);
        foreach (var (key, value) in new (string, JsonNode)[] { ("epoch", "other"), ("created", "2020-01-01T10:00:00Z"), ("order_degraded", true),
                     ("query", new JsonObject()), ("row_count", 99) })
        {
            var lines = Encoding.UTF8.GetString(original).Split('\n').Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
            lines[0][key] = value.DeepClone();
            File.WriteAllText(path, string.Join("\n", lines.Select(r => r.ToJsonString())));
            f.Collect(fail: true);
        }
        File.WriteAllBytes(path, original);
        var status = File.ReadAllText(f.Status);
        File.WriteAllText(f.Status, status.Replace("'P'", "'Other'"));
        f.Collect(fail: true);
        File.WriteAllText(f.Status, status);
        var snap = f.Collect();
        var decision = f.Review(snap);
        var changed = Read(snap);
        changed["patch"] = "other.esp";
        WriteJson(snap, changed);
        f.Cli("compare", ["--current", snap, "--reviews", decision], fail: true);
        f.Update();
        f.Collect(fail: true);
    });

    [Test]
    public static void StewardTrack_LegacyReadOnlyJsonYamlUnknownAndMixedRepresentations() => With(f =>
    {
        var old = f.Imported(Legacy());
        var yaml = f.Imported(Legacy("YAML"));
        Assert.False(Read(yaml)["legacy"]!["offsetKnown"]!.GetValue<bool>(), "no offset");
        Assert.Null(Read(yaml)["records"]![DOOR.ToLowerInvariant()]!["winner"], "no winner");
        Assert.True(Strings(Find(f.Compare(yaml, "--before", old))["gaps"]).Any(s => s.Contains("cannot be compared")), "mixed formats");
        foreach (var (fmt, value) in new[] { ("JSON", "bad"), ("YAML", "changed"), ("unknown", "preserved") })
        {
            var doc = Legacy(fmt);
            doc["SnapshotsByType"]![0]!["ContextSnapshots"]![0]!["SerializationString"] = value;
            var other = f.Imported(doc);
            var body = Read(other)["records"]![DOOR.ToLowerInvariant()]!["bodies"]![CITY.ToLowerInvariant()]!;
            Assert.Equal(value, S(body["payload"]), "payload kept");
            if (fmt == "YAML") Assert.True(Strings(Find(f.Compare(other, "--before", yaml))["changes"]).Contains(CITY + " serialized text changed"), "yaml text");
            else Assert.Null(body["representation"], "no representation");
        }
        var current = f.Capture();
        var result = f.Compare(current, "--before", old);
        Assert.Null(result["review"], "no review");
        Assert.True(Strings(Find(result)["gaps"]).Any(g => g.Contains("cannot be compared")), "legacy vs houseCARL");
        Assert.False(Strings(Find(result)["changes"]).Contains("record type changed"), "no type claim across origins");
        var reordered = Legacy();
        var orderArr = reordered["SnapshotsByType"]![0]!["OverrideOrder"]!.AsArray();
        reordered["SnapshotsByType"]![0]!["OverrideOrder"] = new JsonArray([.. orderArr.Select(x => x!.DeepClone()).Reverse()]);
        reordered["SnapshotsByType"]![0]!["ContextSnapshots"]![0]!["SerializationString"] = "{\"Lock\":5}";
        var row = Find(f.Compare(f.Imported(reordered), "--before", old));
        Assert.True(Strings(row["changes"]).Contains("contributor order changed"), "order");
        Assert.True(Strings(row["changes"]).Contains(CITY + " projected fields changed"), "fields");
    });

    [Test]
    public static void StewardTrack_MalformedInputMissingEvidenceAndWrongReview() => With(f =>
    {
        f.Imported(new JsonObject(), fail: true);
        var bad = Legacy();
        bad["SnapshotsByType"]![0]!["FormKey"] = "FE003801";
        f.Imported(bad, fail: true);
        var path = Path.Combine(f.Root, "missing");
        f.Cli("import", ["--file", path, "--instance", f.Inst, "--profile", "P"], fail: true);
        File.WriteAllText(path, "CRModKey: Patch.esp");
        f.Cli("import", ["--file", path, "--instance", f.Inst, "--profile", "P"], fail: true);
        var snap = f.Capture();
        var decision = f.Review(snap);
        f.Cli("compare", ["--current", snap, "--reviews", decision, "--before", f.Imported(Legacy())], fail: true);
        f.Plan = f.Cli("plan", ["--track", f.Track, "--facts", f.Facts, "--patch", PATCH]);
        f.Collect(fail: true);
    });

    private static Dictionary<string, byte[]> Bytes(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);

    [Test]
    public static void StewardTrack_GroupsMissingAnchorMasterConflictAndProfileBytes() => With(f =>
    {
        var saved = f.Cli("stash", ["--facts", f.Facts, "--group", "City", PATCH, JK]);
        var group = Read(saved)["groups"]![0]!;
        Assert.Equal($"{JK},{PATCH}", string.Join(",", Strings(group["members"])), "members in order");
        Assert.Equal($"{CITY}|{LATE}", S(group["after"]) + "|" + S(group["before"]), "anchors");
        var report = Read(f.Cli("order", ["--facts", f.Facts, "--stash", saved]));
        Assert.True(report["groups"]![0]!["fits"]!.GetValue<bool>(), "fits: " + report["gaps"]!.ToJsonString());
        var plugins = Path.Combine(f.Profile, "plugins.txt");
        File.WriteAllText(plugins, File.ReadAllText(plugins).Replace("*" + LATE, LATE));
        f.Export();
        var before = Bytes(f.Inst);
        report = Read(f.Cli("order", ["--facts", f.Facts, "--stash", saved]));
        Assert.Equal(LATE, string.Join(",", Strings(report["groups"]![0]!["lostAnchors"])), "lost anchor");
        Assert.Null(report["groups"]![0]!["fits"], "no verdict");
        var legacyStash = WriteJson(Path.Combine(f.Root, "LoadOrderStash.json"), new JsonObject
        {
            ["DateTaken"] = "2025-01-01T00:00:00", ["Version"] = "1.0.0",
            ["ModChunks"] = new JsonArray(new JsonObject { ["Name"] = "Door", ["Mods"] = new JsonArray(PATCH), ["PlaceAfter"] = "Null", ["PlaceBefore"] = JK }),
        });
        var imported = f.Cli("stash", ["--facts", f.Facts, "--file", legacyStash]);
        report = Read(f.Cli("order", ["--facts", f.Facts, "--stash", imported]));
        Assert.True(report["cycle"]!.AsArray().Count > 0, "cycle");
        Assert.False(report["groups"]![0]!["fits"]!.GetValue<bool>(), "does not fit");
        Assert.True(report["groups"]![0]!["conflicts"]!.AsArray().Any(x => S(x!["basis"]) == "header master"), "master conflict");
        var after = Bytes(f.Inst);
        Assert.True(before.Count == after.Count && before.All(kv => after.TryGetValue(kv.Key, out var b) && b.SequenceEqual(kv.Value)), "profile bytes unchanged");
    });

    [Test]
    public static void StewardTrack_ImportSettingsAndConflictingRecommendations() => With(f =>
    {
        var settings = WriteJson(Path.Combine(f.Root, "settings.json"), new JsonObject { ["TrackedModKeys"] = new JsonArray(PATCH, "Unknown.esp") });
        var tracked = f.Cli("track", ["--facts", f.Facts, "--settings", settings]);
        Assert.Equal("Unknown.esp", string.Join(",", Strings(Read(tracked)["absentFromActiveFacts"])), "absent");
        Assert.Equal(0, TrackRecords.Check(Read(tracked)).Count, "tracking record holds");
        var saved = f.Cli("stash", ["--facts", f.Facts, "--group", "City", JK, PATCH]);
        var rules = WriteJson(Path.Combine(f.Root, "rules.json"), new JsonObject
        {
            ["schemaVersion"] = 1, ["fixed"] = new JsonArray(),
            ["rules"] = new JsonArray(new JsonObject { ["before"] = LATE, ["after"] = PATCH, ["hardness"] = "advice", ["reason"] = "example" }),
        });
        var result = Read(f.Cli("order", ["--facts", f.Facts, "--stash", saved, "--rules", rules]));
        Assert.False(result["groups"]![0]!["fits"]!.GetValue<bool>(), "advice conflicts");
        Assert.True(result["cycle"]!.AsArray().Count > 0, "cycle");
    });

    [Test]
    public static void StewardTrack_MovedSplitMissingMembersAndReversedAnchors() => With(f =>
    {
        var saved = f.Cli("stash", ["--facts", f.Facts, "--group", "City", JK, PATCH]);
        JsonObject row = new();
        foreach (var names in new[] { new[] { BASE, JK, CITY, PATCH, LATE }, [BASE, LATE, JK, CITY, PATCH] })
        {
            File.WriteAllText(Path.Combine(f.Profile, "loadorder.txt"), string.Concat(names.Select(n => n + "\n")));
            f.Export();
            row = (JsonObject)Read(f.Cli("order", ["--facts", f.Facts, "--stash", saved]))["groups"]![0]!;
            Assert.True(row["moved"]!.GetValue<bool>(), "moved");
            Assert.True(Strings(row["issues"]).Contains("The group is split."), "split");
        }
        Assert.True(Strings(row["issues"]).Any(i => i.Contains("reversed")), "reversed anchors");
        Assert.False(row["fits"]!.GetValue<bool>(), "does not fit");
        var plugins = Path.Combine(f.Profile, "plugins.txt");
        File.WriteAllText(plugins, File.ReadAllText(plugins).Replace("*" + JK, JK));
        f.Export();
        row = (JsonObject)Read(f.Cli("order", ["--facts", f.Facts, "--stash", saved]))["groups"]![0]!;
        Assert.Equal(JK, string.Join(",", Strings(row["missing"])), "missing member");
        Assert.Null(row["fits"], "no verdict");
    });
}
