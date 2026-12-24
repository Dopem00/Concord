// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchtrack.py (run, main's output rule) at commit c27cf8c4, with the author's permission. Co-authored by
// A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Adapts ideas and models from HappyCRappy (https://github.com/Synthesis-Collective/HappyCRappy,
// fe6b18d4b66acb22eb26736cdd58f53fcd03421d) by A Piranha, reused with the author's permission.
// Changes from the original: Python to C#; Concord runs the houseCARL calls itself (RunCapture: plan, the owed calls
// round by round, the load order status, the snapshot) where SkySteward's tool printed them for an assistant to run; the
// houseCARL side is an interface so the window and the tests need no AI.

using System.Text.Json.Nodes;
using Concord.Core.HouseCarl;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>What patch tracking asks houseCARL: one housecarl_records call whose answer goes to its to_file, and the
/// load order status text. Read-only calls only.</summary>
public interface IRecordReader
{
    void Records(JsonObject call);
    string Status();
}

/// <summary>houseCARL itself: one process for the whole capture (replaced once if it dies), bound to the workspace's
/// instance and profile by HouseCarlClient's own check.</summary>
public sealed class HouseCarlReader : IRecordReader, IDisposable
{
    private HouseCarlClient? _hc;
    public static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(30);

    public void Records(JsonObject call) =>
        HouseCarlClient.CallFresh(ref _hc, "housecarl_records", (JsonObject)call.DeepClone(), CallTimeout, Path.GetFileName(Str(call["to_file"]) ?? "records"));

    public string Status() =>
        HouseCarlClient.CallFresh(ref _hc, "housecarl_load_order_status", new JsonObject { ["max_chars"] = 2000 }, TimeSpan.FromMinutes(5), "load order status");

    public string? Server => _hc?.ServerInfo;

    public void Dispose() => _hc?.Dispose();
}

/// <summary>The commands of patch tracking as library calls (SkySteward's patchtrack.py), plus Concord's all-in-one capture.</summary>
public static class PatchTrack
{
    /// <summary>The most rounds of owed calls one capture asks before it stops and says what is still owed.</summary>
    public const int MaxRounds = 8;

    /// <summary>A new output: a .json file (a plan is a new folder) that does not exist yet.</summary>
    public static string NewOutput(string path, bool folder = false)
    {
        var full = Path.GetFullPath(path);
        Require(!File.Exists(full) && !Directory.Exists(full) && (folder || Path.GetExtension(full).Equals(".json", StringComparison.OrdinalIgnoreCase)),
            "choose a new private output");
        return full;
    }

    /// <summary>Write a record; a patch-snapshot gets its contentSha256 first.</summary>
    public static string Write(string path, JsonObject doc)
    {
        if (Str(doc["kind"]) == "patch-snapshot") doc["contentSha256"] = Fingerprint(doc);
        WriteNew(path, doc);
        return path;
    }

    public sealed record CaptureResult(string Folder, string Plan, string? Snapshot, int Rounds, int Calls, JsonObject? Pending, JsonObject? Doc);   // Doc: the snapshot without its records

    /// <summary>Plan, then ask houseCARL every owed call round by round until none is owed, save its load order status,
    /// and collect the observation. A capture that still owes calls after MaxRounds stops with the owed calls written
    /// (requests.json) and no snapshot.</summary>
    public static CaptureResult RunCapture(PatchCapture.PlanArgs args, JsonObject facts, JsonObject factsSource, IRecordReader reader, Action<string>? log = null)
    {
        var folder = NewOutput(args.Out, folder: true);
        var plan = PatchCapture.Plan(args with { Out = folder }, facts, factsSource);
        var planPath = Path.Combine(folder, "plan.json");
        WriteNew(planPath, plan);
        var calls = plan["housecarl_records"]!.AsArray().Select(c => (JsonObject)c!.DeepClone()).ToList();
        var spills = new Dictionary<string, PatchCapture.Spill>(StringComparer.OrdinalIgnoreCase);
        var asked = 0;
        var rounds = 0;
        while (calls.Count > 0)
        {
            if (rounds == MaxRounds)
            {
                var owed = new PatchCapture.Collection(planPath, spills);
                owed.Collect();
                var requests = owed.Requests();
                WriteNew(Path.Combine(folder, "requests.json"), requests);
                log?.Invoke($"still {calls.Count} call(s) owed after {MaxRounds} rounds: written to requests.json, no snapshot");
                return new CaptureResult(folder, planPath, null, rounds, asked, requests, null);
            }
            rounds++;
            log?.Invoke($"round {rounds}: {calls.Count} houseCARL call(s)");
            foreach (var call in calls)
            {
                reader.Records(call);
                asked++;
            }
            var collection = new PatchCapture.Collection(planPath, spills);
            collection.Collect();
            calls = collection.Pending.Select(c => (JsonObject)c!.DeepClone()).ToList();
        }
        var statusPath = Path.Combine(folder, "status.txt");
        Require(!File.Exists(statusPath), "status.txt already exists in the capture folder");
        File.WriteAllText(statusPath, reader.Status(), new System.Text.UTF8Encoding(false));
        var final = new PatchCapture.Collection(planPath, spills);
        final.Collect();
        var snapPath = Path.Combine(folder, "snapshot.json");
        var snapshot = final.Snapshot(statusPath, snapPath);
        return new CaptureResult(folder, planPath, snapPath, rounds, asked, null, snapshot);
    }

    /// <summary>A one-line summary of a comparison for the command line.</summary>
    public static string Summary(JsonObject comparison)
    {
        var records = comparison["records"]!.AsArray();
        var changed = records.Count(r => r!["changes"]!.AsArray().Count > 0);
        var outside = records.Count(r => Str(r!["outsidePatch"]) == "new disagreement");
        var lost = records.Sum(r => r!["patchFields"]!.AsArray().Count(f => Str(f!["observation"])!.EndsWith("— review", StringComparison.Ordinal)));
        var flips = records.Count(r => r!["changes"]!.AsArray().Any(c => Str(c) == "winner changed"));
        return $"{Str(comparison["patch"])}: {records.Count} record(s) need attention ({changed} with changes, {records.Count - changed} with " +
               $"coverage notes only); {lost} patch field(s) to review against the master's change; {outside} new disagreement(s) outside the " +
               $"patch; {flips} winner change(s); {Int(comparison["unchangedCount"])} unchanged; {comparison["gaps"]!.AsArray().Count} coverage note(s).";
    }
}
