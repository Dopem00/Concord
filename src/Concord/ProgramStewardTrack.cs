using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Steward.PatchTrack;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Cli;

/// <summary>concord patches track | facts | plan | next | capture | import | compare | review | stash | order: patch
/// tracking ported from SkySteward by Piranha91 (src/Concord.Core/Steward/PatchTrack; its record models adapt
/// HappyCRappy's). What a tracked patch carried when it was last reviewed, read again through houseCARL after an update
/// or a reorder: patch changes the master's update now undoes or overrides, records that newly disagree outside the
/// patch, winners that moved. Only an explicit review moves the baseline. Every record is a new file (never
/// overwritten) under the workspace's decisions\patch-tracking unless --out names one. houseCARL is only read.
/// Exit 0 written, 2 refused (one sentence on stderr).</summary>
public static partial class Program
{
    internal const string PatchTrackUsage =
        "  patches facts [--instance DIR --profile NAME] [--out FILE]   the profile facts patch tracking reads (active plugins in load order, hashes, masters)\n" +
        "  patches track --patch P.esp... [--settings HappyCRappy\\Settings.json] [--facts FILE] [--out FILE]   patches to track\n" +
        "  patches capture --patch P.esp [--track FILE] [--include PLUGIN]... [--previous SNAPSHOT] [--patch-only] [--age FILE]\n" +
        "      [--history FILE] [--facts FILE] [--out NEW-DIR]   Concord asks houseCARL (read only) for everything the patch's\n" +
        "      records need and saves one observation (snapshot.json); the step-by-step form: patches plan, next, capture --plan --status\n" +
        "  patches compare --current SNAPSHOT [--reviews DECISIONS] [--before SNAPSHOT] [--all] [--out FILE]   lost patch changes,\n" +
        "      new disagreements outside the patch, winner changes, against the last review (or a named snapshot)\n" +
        "  patches review --snapshot SNAPSHOT --id ID --scope TEXT --decision TEXT --reason TEXT --by NAME\n" +
        "      --basis user-preference|assistant-judgement|test-result [--reviews DECISIONS] [--dismiss FORMID]... [--evidence FILE]...\n" +
        "      [--out FILE]   record an explicit review in a new decisions file (the only step that moves the baseline)\n" +
        "  patches import --file HAPPYCRAPPY-SNAPSHOT --profile P [--instance DIR] [--out FILE]   a HappyCRappy snapshot as an observation\n" +
        "  patches stash --group NAME P1.esp P2.esp... | --file LoadOrderStash.json [--facts FILE] [--out FILE]   save plugin groups\n" +
        "  patches order --stash FILE... [--rules FILE]... [--facts FILE] [--out FILE]   check saved groups against the order now\n" +
        "                 (patch tracking from SkySteward by Piranha91; changes nothing in MO2)\n";

    internal static readonly string[] PatchTrackVerbs = ["facts", "track", "plan", "next", "capture", "import", "compare", "review", "stash", "order"];

    private static readonly HashSet<string> PatchTrackSwitches = new(StringComparer.OrdinalIgnoreCase) { "patch-only", "all" };
    private static readonly HashSet<string> PatchTrackRepeat = new(StringComparer.OrdinalIgnoreCase) { "patch", "include", "evidence", "dismiss", "stash", "rules" };
    private static readonly HashSet<string> PatchTrackValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "out", "facts", "settings", "track", "previous", "age", "history", "plan", "status", "file", "instance", "profile", "current",
        "before", "reviews", "snapshot", "id", "scope", "decision", "reason", "by", "basis", "workspace",
    };

    /// <summary>The houseCARL side of `patches capture` (tests replace it).</summary>
    internal static Func<IRecordReader>? PatchReaderOverride;

    /// <summary>a: the arguments after "patches" (a[0] is the verb).</summary>
    internal static int RunPatchTrack(string[] a, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        var verb = a.Length > 0 ? a[0].ToLowerInvariant() : "";
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var many = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var groups = new List<List<string>>();
        for (var i = 1; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--")) return TrackFail(stderr, $"'{a[i]}' is not an option of patches {verb}; see concord help patches.");
            var key = a[i][2..];
            if (PatchTrackSwitches.Contains(key)) { o[key] = "true"; continue; }
            if (key.Equals("group", StringComparison.OrdinalIgnoreCase))
            {
                var g = new List<string>();
                while (i + 1 < a.Length && !a[i + 1].StartsWith("--")) g.Add(a[++i]);
                if (g.Count < 2) return TrackFail(stderr, "--group needs a name and at least one plugin.");
                groups.Add(g);
                continue;
            }
            if (!PatchTrackRepeat.Contains(key) && !PatchTrackValues.Contains(key)) return TrackFail(stderr, $"--{key} is not an option of patches {verb}; see concord help patches.");
            if (i + 1 >= a.Length) return TrackFail(stderr, $"--{key} needs a value.");
            if (PatchTrackRepeat.Contains(key))
            {
                if (!many.TryGetValue(key, out var l)) many[key] = l = [];
                l.Add(a[++i]);
            }
            else o[key] = a[++i];
        }
        string? O(string k) => o.TryGetValue(k, out var v) ? v : null;
        List<string> M(string k) => many.TryGetValue(k, out var l) ? l : [];
        bool S(string k) => o.ContainsKey(k);
        Concord.Core.Work.Workspace? ws = null;
        Concord.Core.Work.Workspace Ws() => ws ??= OpenWorkspace(O("workspace") is { } w ? new Dictionary<string, string> { ["workspace"] = w } : []);
        // to the millisecond: the window runs track and capture right after each other, and each writes its own facts
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        string Dir() => Path.Combine(Ws().DecisionsDir, "patch-tracking");
        string Out(string defaultName, bool folder = false) => PatchTrack.NewOutput(O("out") ?? Path.Combine(Dir(), defaultName), folder);

        // the profile facts are read from: --instance DIR --profile NAME, else the workspace's
        (string Instance, string Profile) Which() => O("instance") is { } inst && verb != "import"
            ? (inst, O("profile") ?? throw new TrackRefusal("--instance needs --profile NAME"))
            : (Ws().Config.Instance, Ws().Config.Profile);

        (JsonObject Facts, JsonObject Source) Facts()
        {
            if (O("facts") is { } f) return TrackFacts.Read(f);
            var path = O("instance") != null && O("out") is { } dest && verb == "facts" ? dest : Path.Combine(Dir(), "facts", $"profile-facts-{stamp}.json");
            var (inst, profile) = Which();
            WriteNew(path, TrackFacts.Build(inst, profile));
            return TrackFacts.Read(path);
        }

        string LatestTracking()
        {
            var files = Directory.Exists(Dir()) ? Directory.GetFiles(Dir(), "tracking-*.json").Order(StringComparer.Ordinal).ToList() : [];
            Require(files.Count > 0, "no patch-tracking record yet: run concord patches track --patch P.esp first, or name one with --track");
            return files[^1];
        }

        try
        {
            switch (verb)
            {
                case "facts":
                {
                    var path = PatchTrack.NewOutput(O("out") ?? Path.Combine(Dir(), "facts", $"profile-facts-{stamp}.json"));
                    var (inst, profile) = Which();
                    var facts = TrackFacts.Build(inst, profile);
                    WriteNew(path, facts);
                    stdout.WriteLine($"Wrote profile facts ({facts["activePlugins"]!.AsArray().Count} active plugins" +
                                     (Bool(facts["complete"]) == true ? "" : $", {facts["warnings"]!.AsArray().Count} warning(s)") + $") to {path}.");
                    return 0;
                }
                case "track":
                {
                    var (facts, source) = Facts();
                    var doc = PatchState.Track(M("patch"), O("settings"), facts, source);
                    return Done(stdout, PatchTrack.Write(Out($"tracking-{stamp}.json"), doc), doc);
                }
                case "plan":
                {
                    if (O("out") == null) return TrackFail(stderr, "plan needs --out NEW-DIR (the evidence folder the spills go to).");
                    var (facts, source) = Facts();
                    var args = PlanArgs(O("track") ?? LatestTracking(), Out("", folder: true), facts);
                    var plan = PatchCapture.Plan(args, facts, source);
                    var path = Path.Combine(args.Out, "plan.json");
                    WriteNew(path, plan);
                    return Done(stdout, path, plan);
                }
                case "next":
                {
                    if (O("plan") is not { } planPath) return TrackFail(stderr, "next needs --plan FILE.");
                    var c = new PatchCapture.Collection(planPath);
                    c.Collect();
                    stdout.WriteLine(c.Requests().ToJsonString());
                    return 0;
                }
                case "capture" when O("plan") is { } planPath:
                {
                    if (O("status") is not { } status) return TrackFail(stderr, "capture --plan needs --status FILE (a saved housecarl_load_order_status reply).");
                    var path = PatchTrack.NewOutput(O("out") ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(planPath))!, "snapshot.json"));
                    var c = new PatchCapture.Collection(planPath);
                    c.Collect();
                    return Done(stdout, path, c.Snapshot(status, path));
                }
                case "capture":
                {
                    if (M("patch").Count != 1) return TrackFail(stderr, "capture needs one --patch P.esp (or --plan FILE --status FILE).");
                    var (facts, source) = Facts();
                    var patch = M("patch")[0];
                    var args = PlanArgs(O("track") ?? LatestTracking(),
                        O("out") ?? Path.Combine(Dir(), $"capture-{Path.GetFileNameWithoutExtension(patch)}-{stamp}"), facts);
                    // houseCARL must read the list the facts describe: its binding check runs before the first record call
                    var expected = Concord.Core.HouseCarl.HouseCarlClient.Expected;
                    Concord.Core.HouseCarl.HouseCarlClient.Expected = (Str(facts["instance"])!, Str(facts["profile"])!);
                    PatchTrack.CaptureResult result;
                    try
                    {
                        using var hc = PatchReaderOverride == null ? new HouseCarlReader() : null;
                        var reader = PatchReaderOverride?.Invoke() ?? hc!;
                        result = PatchTrack.RunCapture(args, facts, source, reader, line => stderr.WriteLine(line));
                    }
                    catch (OutOfMemoryException)
                    {
                        // without its end this reading is of no use, and it can be over 1 GB; a folder the user named stays
                        if (O("out") == null) try { Directory.Delete(args.Out, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                        return TrackFail(stderr, "there is not enough memory to read this patch. No reading was saved. Close other programs and try again.");
                    }
                    finally { Concord.Core.HouseCarl.HouseCarlClient.Expected = expected; }
                    if (result.Snapshot == null)
                    {
                        _errorKey = ErrorKeys.Refused;
                        stderr.WriteLine($"REFUSED: the capture still owes houseCARL calls after {PatchTrack.MaxRounds} rounds; they are in " +
                                         Path.Combine(result.Folder, "requests.json") + " — check the inputs and retry.");
                        return 2;
                    }
                    stdout.WriteLine($"Asked houseCARL {result.Calls} call(s) in {result.Rounds} round(s).");
                    return Done(stdout, result.Snapshot, result.Doc!);
                }
                case "import":
                {
                    if (O("file") is not { } file || O("profile") is not { } profile) return TrackFail(stderr, "import needs --file FILE and --profile NAME.");
                    var instance = O("instance") ?? Ws().Config.Instance;
                    var doc = PatchState.ImportSnapshot(file, instance, profile);
                    return Done(stdout, PatchTrack.Write(Out($"import-{stamp}.json"), doc), doc);
                }
                case "compare":
                {
                    if (O("current") is not { } current) return TrackFail(stderr, "compare needs --current SNAPSHOT.");
                    var doc = PatchDiff.Compare(current, O("before"), O("reviews"), S("all"));
                    var path = PatchTrack.Write(Out($"compare-{stamp}.json"), doc);
                    stdout.WriteLine(PatchTrack.Summary(doc));
                    return Done(stdout, path, doc);
                }
                case "review":
                {
                    foreach (var k in new[] { "snapshot", "id", "scope", "decision", "reason", "by", "basis" })
                        if (O(k) == null) return TrackFail(stderr, $"review needs --{k}.");
                    var doc = PatchState.Review(new PatchState.ReviewArgs(O("snapshot")!, O("reviews"), O("id")!, O("scope")!, O("decision")!,
                        O("reason")!, O("by")!, O("basis")!, M("evidence"), M("dismiss")));
                    return Done(stdout, PatchTrack.Write(Out($"decisions-{stamp}.json"), doc), doc);
                }
                case "stash":
                {
                    if (groups.Count > 0 == (O("file") != null)) return TrackFail(stderr, "stash needs --group NAME PLUGIN... or --file LoadOrderStash.json (one of the two).");
                    var (facts, source) = Facts();
                    var doc = PatchOrder.Stash(groups, O("file"), facts, source);
                    return Done(stdout, PatchTrack.Write(Out($"groups-{stamp}.json"), doc), doc);
                }
                case "order":
                {
                    if (M("stash").Count == 0) return TrackFail(stderr, "order needs --stash FILE (from patches stash).");
                    var (facts, source) = Facts();
                    var doc = PatchOrder.Order(M("stash"), M("rules"), facts, source);
                    return Done(stdout, PatchTrack.Write(Out($"order-{stamp}.json"), doc), doc);
                }
                default:
                    return TrackFail(stderr, $"'{verb}' is not a patches tracking command. Usage:\n" + PatchTrackUsage.TrimEnd());
            }
        }
        catch (Exception e) when (e is TrackRefusal or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                                       or InvalidCastException or NullReferenceException or KeyNotFoundException or ArgumentException
                                       or FormatException or IndexOutOfRangeException or InvalidDataException)
        {
            _errorKey = ErrorKeys.Refused;
            stderr.WriteLine($"REFUSED: {string.Join(" ", e.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))} — check the inputs and retry.");
            return 2;
        }

        PatchCapture.PlanArgs PlanArgs(string track, string outDir, JsonObject facts)
        {
            Require(M("patch").Count == 1, "name one --patch");
            return new PatchCapture.PlanArgs(track, M("patch")[0], M("include"), O("previous"), S("patch-only"), O("age"), O("history"), outDir, O("out") == null ? Dir() : null);
        }
    }

    private static int Done(TextWriter stdout, string path, JsonObject doc)
    {
        stdout.WriteLine($"Wrote {Str(doc["kind"])} to {path}.");
        if (doc["gaps"] is JsonArray { Count: > 0 } gaps) stdout.WriteLine($"See {gaps.Count} coverage notes in the result.");
        return 0;
    }

    private static int TrackFail(TextWriter stderr, string sentence)
    {
        _errorKey = ErrorKeys.Refused;
        stderr.WriteLine("REFUSED: " + sentence);
        return 2;
    }
}
