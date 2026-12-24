using System.Text.Json;
using Concord.Core.Clash;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

/// <summary>concord clashes fix [--mod NAME (--card CARD | --record ID [--card CARD]) [--drop]] [--dry-run | --yes] [--json]
/// (lane w022-clash-writer): "Put mine back". The patch "Concord - Record Choices Patch" is made anew from every answer "mine";
/// --mod with a card or a record adds those answers, --drop takes them back. Without --yes it only shows what it would do and
/// keeps that in state\record-clashes.fix.json; --yes writes exactly the patch shown last, then keeps the answers. MO2 and
/// the game must be closed. Undo: concord xfix undo ID --apply, as for every patch Concord writes.</summary>
public static partial class Program
{
    private const string ClashFixUsage = "clashes fix [--mod NAME (--card CARD | --record ID [--card CARD]) [--drop]] [--dry-run | --yes] [--allow-overwrite] [--json]";

    internal static int RunClashFix(Workspace ws, List<string> pos, Dictionary<string, string> o)
    {
        if (pos.Count > 1) return Fail($"'{pos[1]}': a mod is named with --mod \"NAME\" - {ClashFixUsage}");
        bool json = o.ContainsKey("json"), yes = o.ContainsKey("yes"), drop = o.ContainsKey("drop");
        if (yes && o.ContainsKey("dry-run")) return Fail("--dry-run and --yes together: one shows the patch, the other writes it");
        if (yes && BusyWriting("written") is { } busy) return Fail(busy);
        string? mod = o.GetValueOrDefault("mod"), card = o.GetValueOrDefault("card"), record = o.GetValueOrDefault("record");
        if (string.IsNullOrEmpty(mod) ? drop || card != null || record != null : string.IsNullOrEmpty(card) && string.IsNullOrEmpty(record)) return Fail(ClashFixUsage);
        void Say(string m) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");
        try
        {
            using var held = WorkspaceLock.Acquire(ws.Root, LockWait, null, null, ".clashes-decide.lock");
            var decisions = ClashDecisions.Load(ws);
            List<ClashRow> rows = [];
            // by the answers themselves: a record that the patch puts right may not be in the last read any more
            int Drop(ClashDecisions d) => d.Items.RemoveAll(i => i.Value == ClashDecisions.Mine && i.Id.Split('|') is [var m, var r, _] &&
                m.Equals(mod, StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(record) || r.Equals(record, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(card) || i.Card.Equals(card, StringComparison.OrdinalIgnoreCase)));
            if (drop)
            {
                if (Drop(decisions) == 0) return Fail($"no such answer to take back: nothing of {mod} is put back there");
            }
            else if (!string.IsNullOrEmpty(mod))
            {
                rows = [.. ClashReport.ReadRows(ws, mod).Where(r => (string.IsNullOrEmpty(card) || r.Card.Equals(card, StringComparison.OrdinalIgnoreCase)) &&
                                                                  (string.IsNullOrEmpty(record) || r.Id.Equals(record, StringComparison.OrdinalIgnoreCase)))];
                if (rows.Count == 0) return Fail($"{mod} has no such card or record in the last read: concord clashes --mod \"{mod}\"");
                decisions.Set(mod, rows, ClashDecisions.Mine);
            }

            var inst = new Instance(ws.Config.Instance);
            var (active, groupFiles) = ClashFixPlugins(ws, inst);
            // a line whose file is gone (an undone patch, until MO2 is opened) takes no name
            var names = active.Where(a => a.Path != "").Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hashes = HashCache.Load(ws);
            ClashIndex Open() => ClashIndex.Open(ws, [.. active.Where(a => !ClashPatch.IsOurs(a.Name))], hashes, new RunLog { Quiet = true });
            ClashPatchPlan plan;
            List<string> overwrite;
            using (var index = Open())
            {
                Say($"{index.Plugins.Count:N0} active plugins, {index.Chains.Count:N0} records in two or more");
                plan = ClashPatch.Build(index, ModGroups.Read(index.Plugins, groupFiles), decisions, Say);
                overwrite = [.. index.Plugins.Where(p => p.Mod == VirtualData.OverwriteLayer).Select(p => p.Name)];
            }
            var preview = ClashPatch.Preview(plan, inst.ModsDir, ws.StateDir, names.Contains, plan.Masters.Intersect(overwrite, StringComparer.OrdinalIgnoreCase),
                o.ContainsKey("allow-overwrite"), DateTime.Now);
            var file = ClashPatch.PreviewFile(ws.StateDir);
            var saved = yes && File.Exists(file) ? Json.Read<ClashFixPreview>(file) : null;
            if (!yes || saved == null || saved.Patch.Sha != preview.Patch.Sha || saved.Remove != preview.Remove || saved.Replaces != preview.Replaces)
            {
                // not kept as the preview: the same line once more would write what nobody looked at
                if (yes)
                    return Fail(saved == null ? "no preview yet: run the same line without --yes first and look at it"
                        : "nothing written: your list or your answers changed since the preview. Run the same line without --yes, look at the new preview and try again");
                Json.Write(file, preview);
                if (json) Console.WriteLine(JsonSerializer.Serialize(new { applied = false, preview }, Json.Options));
                else
                {
                    Console.WriteLine("Preview: nothing is written yet.");
                    foreach (var l in ClashPatch.Lines(preview)) Console.WriteLine(l);
                    Console.WriteLine($"-> {file}");
                }
                return preview.Patch.Refusal == null ? 0 : 2;
            }

            (bool, List<string>) Verify(string path)
            {
                using var index = Open();
                return ClashPatch.Verify(path, index, plan);
            }
            // the last answers taken back, and their patch was undone before: only the answers are left to forget
            var only = drop && plan.Bytes.Length == 0 && !preview.Remove;
            var s = only ? null : ClashPatch.Apply(preview, saved, plan.Bytes, inst.ModsDir, ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "xfix"), RunningNow(),
                Verify, o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            // an answer is kept when the patch carries it out: a record that was left out is still open
            if (drop || rows.Count > 0)
            {
                var kept = ClashDecisions.Load(ws);
                var left = plan.Skipped.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (drop) Drop(kept);
                else kept.Set(mod!, [.. rows.Where(r => !left.Contains(ClashReport.DecisionId(mod!, r)))], ClashDecisions.Mine);
                kept.Save(ws);
            }
            if (s != null) Json.Write(ClashPatch.AnswersFile(ws.StateDir, s.Id), ClashDecisions.Load(ws).Items.Where(i => i.Value == ClashDecisions.Mine).Select(i => i.Id).ToList());
            if (s != null) Json.Write(ClashPatch.NotesFile(ws.StateDir, s.Id), preview.Patch.Notes);
            File.Delete(file);
            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { applied = true, id = s?.Id, session = s, removed = preview.Remove ? preview.Replaces : null, skipped = preview.Skipped, notes = preview.Patch.Notes }, Json.Options));
                return 0;
            }
            if (s == null)
            {
                Console.WriteLine(only ? "Done: the answer is taken back. No patch was in place, so none was changed."
                    : $"Done: no answer is left to write, so '{preview.Patch.ModName}' is out of MO2's mods and kept in Concord's backups.");
                return 0;
            }
            Console.WriteLine($"Done ({s.Id}): {s.Plugin} in the mod folder '{Path.GetFileName(s.ModDir)}', {s.Edits:N0} value(s) in {s.Records:N0} record(s).");
            foreach (var l in s.ReadBack.Take(6)) Console.WriteLine("  read back: " + l);
            if (preview.Skipped.Count > 0) Console.WriteLine($"  {preview.Skipped.Count:N0} answer(s) were not written; the preview says why");
            foreach (var n in preview.Patch.Notes) Console.WriteLine("  " + n);
            Console.WriteLine($"  ledger entry {s.LedgerId}; undo: concord xfix undo {s.Id} --apply");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>What the index needs of the virtual Data folder, and the ModGroup files in it. A method of its own, so the
    /// folder is let go before the index opens.</summary>
    private static (List<ClashIndex.Active> Active, List<string> Groups) ClashFixPlugins(Workspace ws, Instance inst)
    {
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var active = ClashIndex.ActivePlugins(profile, v);
        return (active, [.. ModGroups.Files([.. active.Select((a, i) => new ClashPlugin(i, a.Name, a.Mod, a.Path, false, false, [], [], 0, "", 0, true))], v)]);
    }
}
