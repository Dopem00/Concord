// Part of Concord. Concord's own code (not ported): Concord's installation ledger reader (Steward/Installs) as patch
// age's IInstallHistory (stewardmerge2_1221, from lane 7's LEDGER_ADAPTER note).
// Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using System.Text.Json.Nodes;
using Concord.Core.Steward.Installs;

namespace Concord.Core.Steward.PatchAge;

/// <summary>A Concord Capture folder (installation ledger) read for patch age: each folder's recorded composition since
/// its last install or replace, and every recorded archive newest first. The events' own "archive" objects are passed on
/// as written (SkySteward's shape: nexus {game, modId, fileId} or null, path, sha256). A ledger that is not published,
/// in conflict or with a broken chain is refused by name, as SkySteward's installations reader refuses it.</summary>
public sealed class LedgerHistory : IInstallHistory
{
    private readonly InstallLedger ledger;
    private readonly List<InstallState> state;
    private readonly JsonObject evidence;

    private LedgerHistory(InstallLedger ledger)
    {
        this.ledger = ledger;
        state = ledger.State();
        evidence = new JsonObject { ["root"] = ledger.Root, ["path"] = ledger.LedgerFile, ["sha256"] = Age.FileDigest(ledger.LedgerFile!) };
    }

    /// <summary>Opens the capture folder DIR (the one holding capture.json and ledger\).</summary>
    public static LedgerHistory Open(string dir)
    {
        var l = InstallLedger.Open(dir);
        Age.Require(l.Conflict == null, $"the installation ledger in {l.Root} is in conflict: {l.Conflict}");
        Age.Require(l.Problems.Count == 0, $"the installation ledger in {l.Root} is not usable: {l.Problems.FirstOrDefault()}");
        Age.Require(l.LedgerFile != null, $"{l.Root} has no published installation ledger (ledger\\LATEST.json)");
        Age.Require(!string.IsNullOrEmpty(l.Instance) && !string.IsNullOrEmpty(l.ModsDirectory),
            $"{l.Root}\\capture.json names no instance or mods folder");
        var history = new LedgerHistory(l);
        Age.Require(l.Problems.Count == 0, $"the installation ledger in {l.Root} is not usable: {l.Problems.FirstOrDefault()}");
        return history;
    }

    public JsonObject Evidence => (JsonObject)evidence.DeepClone();
    public string Instance => ledger.Instance!;
    public string ModsDirectory => ledger.ModsDirectory!;

    public JsonObject? Composition(string folder) =>
        state.FirstOrDefault(s => s.Mod.Equals(folder, StringComparison.OrdinalIgnoreCase)) is not { } s ? null : new JsonObject
        {
            ["recordedCompositionComplete"] = s.RecordedCompositionComplete,
            ["appliedArchives"] = new JsonArray(s.Applied.Select(e => (JsonNode?)new JsonObject { ["archive"] = e.Raw["archive"]?.DeepClone() }).ToArray()),
        };

    public IEnumerable<JsonObject> ArchivesNewestFirst() =>
        Enumerable.Reverse(ledger.Events).Select(e => e.Raw["archive"]?.DeepClone() as JsonObject).OfType<JsonObject>();
}
