using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Steward.PatchTrack;
using static Concord.Tests.StewardPatchTrackTests;

namespace Concord.Tests;

/// <summary>stewardtrack1221: what Concord adds to SkySteward's patch tracking. The houseCARL 2.2.3 shapes (query echo,
/// field notes, status text) recorded from the pinned server; fingerprints identical to SkySteward's Python; Concord's own
/// profile facts; and the capture Concord runs itself through houseCARL (a fake reader here, no server, no network).</summary>
public static class StewardPatchTrackConcordTests
{
    private static string S(JsonNode? n) => n?.GetValue<string>() ?? "<null>";

    [Test]
    public static void StewardTrackConcord_FingerprintIsPythonsSortedCompactJson()
    {
        // Python: json.dumps(v, sort_keys=True, allow_nan=False, separators=(",", ":")), default ensure_ascii
        var v = new JsonObject
        {
            ["b"] = 1, ["a"] = "é\n\"x\\",
            ["c"] = new JsonArray(null, true, false, -3, new JsonObject { ["z"] = char.ConvertFromUtf32(0x1F600), ["y"] = "\u007f\u0001" }),
        };
        Assert.Equal("{\"a\":\"\\u00e9\\n\\\"x\\\\\",\"b\":1,\"c\":[null,true,false,-3,{\"y\":\"\\u007f\\u0001\",\"z\":\"\\ud83d\\ude00\"}]}",
            TrackJson.Canonical(v), "same text as Python");
        Assert.Equal("0d56efe2fd09dd17b793831045c00c21eca3c3cfece96464fa1fa90b88233360", TrackJson.Fingerprint(v), "same hash as Python");
        // a parsed document keeps its numbers as written
        Assert.Equal(TrackJson.Canonical(v), TrackJson.Canonical(TrackJson.Parse(v.ToJsonString(), "doc")), "parsed = built");
        var refused = false;
        try { TrackJson.Parse("{\"a\":1,\"a\":2}", "doc"); } catch (TrackRefusal) { refused = true; }
        Assert.True(refused, "a repeated key is refused");
    }

    [Test]
    public static void StewardTrackConcord_QueryEchoMatchesHouseCarl223()
    {
        // manifests' query members as houseCARL 2.2.3 wrote them on 21 Dec (housecarl_records, format json, to_file)
        var folder = Path.GetTempPath();
        var cases = new (JsonObject Call, string Echo)[]
        {
            (PatchCapture.MakeCall(folder, "patch", "tree", scope: "Dawnguard.esm"), "{\"form\":\"tree\",\"plugins\":\"Dawnguard.esm\",\"versus\":\"winner\"}"),
            (PatchCapture.MakeCall(folder, "ids-1", "tree", ids: ["000007:Skyrim.esm"]), "{\"formids\":\"1 inline formid(s)\",\"form\":\"tree\",\"source\":\"winner\",\"versus\":\"winner\"}"),
            (PatchCapture.MakeCall(folder, "ids-2", "everything", source: "Skyrim.esm", ids: ["000007:Skyrim.esm"]),
                "{\"formids\":\"1 inline formid(s)\",\"form\":\"everything\",\"source\":\"Skyrim.esm\",\"depth\":\"4\"}"),
            (PatchCapture.MakeCall(folder, "plugin-1", "everything", scope: "Dawnguard.esm", source: "Dawnguard.esm"),
                "{\"form\":\"everything\",\"plugins\":\"Dawnguard.esm\",\"depth\":\"4\",\"source\":\"Dawnguard.esm\"}"),
        };
        foreach (var (call, echo) in cases)
            Assert.True(TrackJson.Same(PatchCapture.ExpectedQuery(call), JsonNode.Parse(echo)),
                $"{call["to_file"]}: expected {PatchCapture.ExpectedQuery(call).ToJsonString()} = {echo}");
        Assert.Equal(4, cases[2].Call["project"]!["depth"]!.GetValue<int>(), "body reads ask depth 4");
        Assert.Null(cases[0].Call["project"]!["depth"], "tree reads ask no depth");
    }

    private static JsonObject Row(string source, params (string Path, string? Value, string? Note)[] fields) => new()
    {
        ["formid"] = "00e6a4:Dawnguard.esm", ["type"] = "PlacedObject", ["editorid"] = "X", ["winner"] = source, ["override_depth"] = 2, ["source"] = source,
        ["fields"] = new JsonArray([.. fields.Select(f => (JsonNode)(f.Value != null
            ? new JsonObject { ["path"] = f.Path, ["value"] = f.Value }
            : new JsonObject { ["path"] = f.Path, ["note"] = f.Note }))]),
    };

    [Test]
    public static void StewardTrackConcord_ProjectionReadsHouseCarl223Notes()
    {
        // the field lines of a placed reference read with project.depth=4 (houseCARL 2.2.3), two plugins' copies
        (string, string?, string?)[] Common(string versionControl, string flags, string compressed) =>
        [
            ("Base", "000034:Skyrim.esm", null), ("Scale", null, "(absent)"), ("Owner", null, "(null link)"),
            ("LinkedReferences", null, "[list: 0 item(s)]"), ("Placement", null, "[Placement]"),
            ("Placement.Position", "-1086.0652,230.38321,-127.99999", null), ("Placement.Rotation", "0,-0,5.6832075", null),
            ("Factions[0]", null, "[RankPlacement] Faction=09E0C9:Skyrim.esm"),
            ("FormKey", "00E6A4:Dawnguard.esm", null), ("IsDeleted", "False", null),
            ("VersionControl", versionControl, null), ("Version2", "2", null), ("FormVersion", "43", null), ("IsCompressed", compressed, null),
            ("MajorRecordFlagsRaw", flags, null), ("SkyrimMajorRecordFlags", flags, null),
        ];
        var gaps = new JsonArray();
        var a = PatchCapture.Projection(Row("A.esp", Common("5468178", "1024", "False")), gaps);
        var b = PatchCapture.Projection(Row("B.esp", Common("79128", (1024 | 0x40000).ToString(), "True")), gaps);
        Assert.Equal(0, gaps.Count, "no unread value: " + gaps.ToJsonString());
        var fields = a["fields"]!.AsObject();
        Assert.Equal("(absent)", S(fields["Scale"]), "absent is a value");
        Assert.Equal("(null link)", S(fields["Owner"]), "null link is a value");
        Assert.Equal("[list: 0 item(s)]", S(fields["LinkedReferences"]), "a list count is a value");
        Assert.False(fields.ContainsKey("Placement") || fields.ContainsKey("Factions[0]"), "struct headers are structure");
        foreach (var k in new[] { "VersionControl", "Version2", "FormVersion", "IsCompressed", "FormKey", "IsDeleted" })
            Assert.False(fields.ContainsKey(k), k + " left out");
        Assert.Equal("1024", S(b["fields"]!["MajorRecordFlagsRaw"]), "compression bit masked");
        Assert.Equal(PatchCapture.Representation, S(a["representation"]), "representation /2");
        Assert.False(a["deleted"]!.GetValue<bool>(), "deletion flag read");
        var record = new JsonObject { ["bodies"] = new JsonObject { ["a.esp"] = a, ["b.esp"] = b }, ["gaps"] = new JsonArray() };
        Assert.Equal(false, PatchDiff.Disagreement(record, ["a.esp", "b.esp"]), "copies differing only in storage agree");
        // a moved door is a disagreement
        var moved = Common("79128", "1024", "False");
        moved[5] = ("Placement.Position", "-1000,230.38321,-127.99999", null);
        record["bodies"]!["b.esp"] = PatchCapture.Projection(Row("B.esp", moved), gaps);
        Assert.Equal(true, PatchDiff.Disagreement(record, ["a.esp", "b.esp"]), "a moved position disagrees");
        // what 2.2.3 says when the read was too shallow, or cut: never a value
        var shallow = PatchCapture.Projection(Row("C.esp", ("Placement", null, "[Placement] — pass project.depth=2 to expand"), ("IsDeleted", "False", null),
            ("…", null, "[truncated at max_chars: 62 of 70 field lines shown; lower project.depth=, or raise max_chars]")), gaps);
        Assert.Equal(3, gaps.Count, "two unread lines and an incomplete projection: " + gaps.ToJsonString());
        Assert.Contains("incomplete field projection", S(gaps[2]), "incomplete");
        Assert.Contains("Placement has no resolved value", S(gaps[0]), "depth cut named");
        Assert.True(shallow["fields"]!.AsObject().Count == 0, "nothing invented");
    }

    [Test]
    public static void StewardTrackConcord_NamedCompressedFlagAndNullLinkWithSubrecordAreValues()
    {
        // stewardmerge2_1221, Grok p344 (1): the Player record of shape_every_d4.jsonl writes SkyrimMajorRecordFlags as
        // "Compressed" (MajorRecordFlagsRaw 262144); Patrol.Idle reads "(null link, subrecord present)"
        (string, string?, string?)[] Copy(string raw, string named) =>
        [
            ("Patrol.Idle", null, "(null link, subrecord present)"), ("IsDeleted", "False", null),
            ("MajorRecordFlagsRaw", raw, null), ("SkyrimMajorRecordFlags", named, null),
        ];
        var gaps = new JsonArray();
        var compressed = PatchCapture.Projection(Row("A.esp", Copy("262144", "Compressed")), gaps);
        var plain = PatchCapture.Projection(Row("B.esp", Copy("0", "0")), gaps);
        Assert.Equal(0, gaps.Count, "no unread value: " + gaps.ToJsonString());
        Assert.Equal("(null link, subrecord present)", S(compressed["fields"]!["Patrol.Idle"]), "a fixed state is a value");
        Assert.Equal("0", S(compressed["fields"]!["SkyrimMajorRecordFlags"]), "named Compressed left out");
        var record = new JsonObject { ["bodies"] = new JsonObject { ["a.esp"] = compressed, ["b.esp"] = plain }, ["gaps"] = new JsonArray() };
        Assert.Equal(false, PatchDiff.Disagreement(record, ["a.esp", "b.esp"]), "compressed and plain copies agree");
        Assert.Equal("Persistent", PatchCapture.WithoutCompressed("Compressed, Persistent"), "other names kept");
    }

    [Test]
    public static void StewardTrackConcord_StatusTextOfHouseCarl223()
    {
        using var f = new Flow();
        var n = f.Order.Count;
        // houseCARL 2.2.3's load order status header (synthetic counts and paths), with its log and profile lines after
        var text = $"load order status — profile 'P'\nserver:   2.2.3+c1dfa1e16c69372006151857a29294b3baa214bd\ninstance: {f.Inst}\n" +
                   $"mods:    5 enabled · 0 disabled\nplugins in load order: {n}\n  active:   {n}  ({n - 5} checked + 5 implicit masters/CC)\n" +
                   $"  inactive: 0  (present but unchecked — houseCARL excludes these)\nresolver: {n} plugins resolved to real files  epoch=e2-1ba1714ac8c30413\n" +
                   "containment: 1 child record(s) mapped to a containing record (the '*parent' step reads this)\n\nlog folders (Read the .log files directly):\n";
        var path = Path.Combine(f.Root, "status.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var (facts, _) = TrackFacts.Read(f.Facts);
        var status = PatchCapture.CheckStatus(path, facts, "e2-1ba1714ac8c30413");
        Assert.Equal("2.2.3+c1dfa1e16c69372006151857a29294b3baa214bd", S(status["build"]), "server build");
        Assert.Equal(n, status["active"]!.GetValue<int>(), "active = checked + implicit");
        var refused = false;
        try { PatchCapture.CheckStatus(path, facts, "e2-other"); } catch (TrackRefusal) { refused = true; }
        Assert.True(refused, "another epoch is refused");
    }

    [Test]
    public static void StewardTrackConcord_FactsFollowTheGamesActiveSet()
    {
        using var f = new Flow();
        var facts = TrackJson.Parse(File.ReadAllText(f.Facts), "facts")!.AsObject();
        var names = facts["activePlugins"]!.AsArray().Select(p => S(p!["name"])).ToList();
        Assert.Equal(string.Join(",", BaseMasters.Concat([BASE, CITY, JK, PATCH, LATE])), string.Join(",", names), "base masters first, then loadorder.txt");
        Assert.True(facts["complete"]!.GetValue<bool>(), "complete: " + facts["warnings"]!.ToJsonString());
        Assert.Equal($"{BASE},{CITY},{JK}", string.Join(",", facts["activePlugins"]![8]!["masters"]!.AsArray().Select(m => S(m))), "header masters");
        // a Creation Club plugin listed in Skyrim.ccc loads when its file exists; an unchecked plugin does not
        File.WriteAllText(Path.Combine(f.Game, "Skyrim.ccc"), "ccQDRSSE001-SurvivalMode.esl\nccBGSSSE001-Fish.esm\n");
        File.WriteAllBytes(Path.Combine(f.Game, "Data", "ccBGSSSE001-Fish.esm"), PluginBytes([]));
        File.WriteAllText(Path.Combine(f.Profile, "loadorder.txt"), string.Concat(new[] { "ccBGSSSE001-Fish.esm", BASE, CITY, JK, PATCH, LATE }.Select(x => x + "\n")));
        var plugins = Path.Combine(f.Profile, "plugins.txt");
        File.WriteAllText(plugins, File.ReadAllText(plugins).Replace("*" + LATE, LATE));
        File.Delete(Path.Combine(f.Inst, "mods", JK, "meta.ini"));
        var again = TrackFacts.Build(f.Inst, "P");
        names = again["activePlugins"]!.AsArray().Select(p => S(p!["name"])).ToList();
        Assert.True(names.Contains("ccBGSSSE001-Fish.esm") && !names.Contains("ccQDRSSE001-SurvivalMode.esl") && !names.Contains(LATE), "active set: " + string.Join(",", names));
        Assert.False(again["complete"]!.GetValue<bool>(), "a missing meta.ini makes the facts incomplete");
        // a changed plugin makes the saved facts stale
        File.WriteAllBytes(Path.Combine(f.Inst, "mods", CITY, CITY), PluginBytes([BASE], "changed later"));
        var stale = false;
        try { TrackFacts.Read(f.Facts); } catch (TrackRefusal e) { stale = e.Message.Contains("changed"); }
        Assert.True(stale, "stale facts refused");
    }

    /// <summary>houseCARL played by the flow's spill writer, counting what was asked.</summary>
    private sealed class FakeReader(Flow f, bool answer = true) : IRecordReader
    {
        public int Calls;
        public void Records(JsonObject call)
        {
            Calls++;
            if (answer) f.Spill(call);
        }
        public string Status() => f.StatusText();
    }

    [Test]
    public static void StewardTrackConcord_CaptureRunsTheHouseCarlCallsItself()
    {
        using var f = new Flow();
        f.Epoch = "e2-concord";
        var reader = new FakeReader(f);
        Concord.Cli.Program.PatchReaderOverride = () => reader;
        try
        {
            var dir = Path.Combine(f.Root, "cap1");
            var (code, so, se) = f.Run("capture", "--patch", PATCH, "--facts", f.Facts, "--track", f.Track, "--out", dir);
            Assert.Equal(0, code, "capture: " + so + se);
            var snap = Read(Path.Combine(dir, "snapshot.json"));
            Assert.True(File.Exists(Path.Combine(dir, "status.txt")) && File.Exists(Path.Combine(dir, "plan.json")), "plan and status kept as evidence");
            Assert.True(reader.Calls >= 4, $"tree + inventories + targeted reads ({reader.Calls})");
            Assert.Contains("round(s)", so, "rounds reported");
            Assert.Equal("houseCARL", S(snap["origin"]), "observation");
            Assert.Equal(0, snap["gaps"]!.AsArray().Count, "whole coverage: " + snap["gaps"]!.ToJsonString());
            // the same snapshot as the step-by-step route
            var stepwise = f.Capture();
            var report = f.Compare(stepwise, "--before", Path.Combine(dir, "snapshot.json"));
            Assert.Equal(0, report["records"]!.AsArray().Count, "nothing differs from the step-by-step capture");
            // a houseCARL that never writes: stops after the round limit, owed calls kept, no snapshot
            var silent = new FakeReader(f, answer: false);
            Concord.Cli.Program.PatchReaderOverride = () => silent;
            var dir2 = Path.Combine(f.Root, "cap2");
            (code, _, se) = f.Run("capture", "--patch", PATCH, "--facts", f.Facts, "--track", f.Track, "--out", dir2);
            Assert.Equal(2, code, "refused");
            Assert.Contains("requests.json", se, "names the owed calls");
            Assert.True(File.Exists(Path.Combine(dir2, "requests.json")) && !File.Exists(Path.Combine(dir2, "snapshot.json")), "no snapshot");
            Assert.Equal(1 + 2 * (PatchTrack.MaxRounds - 1), silent.Calls, "the patch tree, then tree + patch inventory each round, then stop");
        }
        finally { Concord.Cli.Program.PatchReaderOverride = null; }
    }

    [Test]
    public static void StewardTrackConcord_CommandLineRefusesByName()
    {
        using var f = new Flow();
        foreach (var (args, needle) in new (string[], string)[]
        {
            (["bogus"], "is not a patches tracking command"),
            (["compare"], "needs --current"),
            (["track", "--nope", "x"], "--nope is not an option"),
            (["stash", "--facts", f.Facts], "one of the two"),
            (["review", "--snapshot", "x"], "needs --id"),
            (["capture", "--facts", f.Facts], "one --patch"),
        })
        {
            var (code, _, err) = f.Run(args);
            Assert.Equal(2, code, string.Join(" ", args));
            Assert.Contains(needle, err, string.Join(" ", args));
        }
    }
}
