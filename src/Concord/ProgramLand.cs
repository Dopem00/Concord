using System.Text.Json;
using Concord.Core.Clash;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

/// <summary>concord land [look | pick]: "Put lost land back". look finds the cells where a mod's own ground is lost to a later
/// plugin, puts the player's answers in and keeps what a patch would do in state\land-back.json; --yes writes exactly the patch
/// shown last. pick keeps answers (decisions\land-back.json). MO2 and the game must be closed to write. Undo: concord xfix undo
/// ID --apply, as for every patch Concord writes.</summary>
public static partial class Program
{
    private const string LandUsage = "land [look] [--dry-run | --yes] [--allow-overwrite] [--json] | land pick [--mod NAME] [--cell ID] --use | --keep | --clear [--dry-run] [--json] | land status [--json]";

    private static int RunLand(Workspace ws, List<string> pos, Dictionary<string, string> o)
    {
        var sub = pos.Count > 0 ? pos[0].ToLowerInvariant() : "look";
        if (pos.Count > 1 || sub is not ("look" or "pick" or "status")) return Fail($"'{string.Join(' ', pos)}' is not known - {LandUsage}");
        if (WrongLandOption(sub, o) is { } wrong) return Fail($"{wrong} - {LandUsage}");
        try { return sub switch { "pick" => LandPick(ws, o), "status" => LandStatus(ws, o), _ => LandLook(ws, o) }; }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>An option this command does not know, or one with a word it does not take: it would be dropped, and the player
    /// would get something else than they asked for. Null when all are known.</summary>
    private static string? WrongLandOption(string sub, Dictionary<string, string> o)
    {
        string[] own = sub switch { "look" => ["dry-run", "yes", "allow-overwrite", "json", "source"], "pick" => ["mod", "cell", "use", "keep", "clear", "dry-run", "json"], _ => ["json"] };
        string[] valued = ["mod", "cell", "source"], everywhere = ["workspace", "instance", "profile", "no-default", "default-if-none", "resaver", "offline", "progress"];
        foreach (var (key, value) in o)
        {
            var name = key.ToLowerInvariant();
            if (everywhere.Contains(name)) continue;
            if (!own.Contains(name)) return $"--{name} is not an option of concord land {sub}";
            if (valued.Contains(name) == (value == "true")) return value == "true" ? $"--{name} needs a value" : $"--{name} takes no value ('{value}')";
        }
        return null;
    }

    /// <summary>What the page needs beside the last look: the patch in place, is it on, can it be undone, what runs.</summary>
    private static int LandStatus(Workspace ws, Dictionary<string, string> o)
    {
        var patch = LandBack.InPlace(ws.StateDir);
        var on = false;
        List<string> missing = [];
        if (patch != null)
        {
            var log = new RunLog { Quiet = true };
            var profile = OpenProfile(ws, new Instance(ws.Config.Instance), log);
            var active = ClashIndex.ActivePlugins(profile, VirtualData.Build(profile, log)).Where(p => p.Path != "").Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            on = active.Contains(patch.Plugin);
            missing = [.. patch.Masters.Where(m => !active.Contains(m))];
        }
        var running = new List<string>();
        if (RunningNow().Overlaps(["ModOrganizer"])) running.Add("Mod Organizer 2");
        if (RunningNow().Overlaps(["SkyrimSE", "SkyrimVR"])) running.Add("Skyrim");
        if (o.ContainsKey("json"))
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                running, patch = patch == null ? null : new { patch.Id, patch.When, patch.Plugin, mod = Path.GetFileName(patch.ModDir), on, missing, patch.Records },
            }, Json.Options));
        else
            Console.WriteLine(patch == null ? "No patch with lost land is in place." : $"{patch.Plugin}, the ground of {patch.Records:N0} cell(s), written {patch.When}{(on ? ", turned on" : ", not turned on in MO2 yet")}. Undo: concord xfix undo {patch.Id} --apply"
                + (missing.Count == 0 ? "" : $"\nIt needs {string.Join(", ", missing)}, which is not active any more: {(on ? "the game will not start like this" : "do not turn it on like this")}. Run concord land and make the patch again, or undo it."));
        return 0;
    }

    private static int LandPick(Workspace ws, Dictionary<string, string> o)
    {
        bool use = o.ContainsKey("use"), keep = o.ContainsKey("keep"), clear = o.ContainsKey("clear");
        string? mod = o.GetValueOrDefault("mod"), cell = o.GetValueOrDefault("cell");
        if ((use ? 1 : 0) + (keep ? 1 : 0) + (clear ? 1 : 0) != 1 || use && string.IsNullOrEmpty(mod)) return Fail(LandUsage);
        if (string.IsNullOrEmpty(mod) && string.IsNullOrEmpty(cell)) return Fail($"name the mod or the cell - {LandUsage}");
        using var held = WorkspaceLock.Acquire(ws.Root, LockWait, null, null, ".land-back.lock");
        var file = LandBack.PreviewFile(ws.StateDir);
        if (!File.Exists(file)) return Fail("the land was not looked at yet: run concord land first");
        var seen = Json.Read<LandBackPreview>(file);
        var choices = LandBackChoices.Load(ws);
        var unclear = new List<LandBackCell>();
        var done = LandBack.Pick(seen, choices, string.IsNullOrEmpty(mod) ? null : mod, string.IsNullOrEmpty(cell) ? [] : cell.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            use ? LandBack.Use : keep ? LandBackChoices.Keep : null, DateTime.Now, unclear);
        if (done.Count == 0) return Fail($"no cell to choose for{(mod != null ? " " + mod : "")}{(cell != null ? " in " + cell : "")}: concord land shows the cells and the mods");
        var look = o.ContainsKey("dry-run");
        if (!look)
        {
            choices.Save(ws);
            Json.Write(file, seen);
        }
        if (o.ContainsKey("json")) Console.WriteLine(JsonSerializer.Serialize(new { applied = !look, answered = done.Count, cells = done.Select(c => new { c.Id, c.Pick }), unclear = unclear.Select(c => c.Id) }, Json.Options));
        else if (look) Console.WriteLine($"Preview: the choice would be for {done.Count:N0} cell(s). Nothing is kept yet.");
        else Console.WriteLine($"Your choice is kept for {done.Count:N0} cell(s). Run concord land to see the new patch.");
        if (unclear.Count > 0 && !o.ContainsKey("json"))
            Console.WriteLine($"{mod} has more than one ground in {unclear.Count:N0} other cell(s). Name the plugin there: {string.Join(", ", unclear.Take(5).Select(c => c.Id))}{(unclear.Count > 5 ? ", ..." : "")}");
        return 0;
    }

    private static int LandLook(Workspace ws, Dictionary<string, string> o)
    {
        bool json = o.ContainsKey("json"), yes = o.ContainsKey("yes");
        if (yes && o.ContainsKey("dry-run")) return Fail("--dry-run and --yes together: one shows the patch, the other writes it");
        if (yes && BusyWriting("written") is { } busy) return Fail(busy);
        void Say(string m) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");
        using var held = WorkspaceLock.Acquire(ws.Root, LockWait, null, null, ".land-back.lock");
        var inst = new Instance(ws.Config.Instance);
        var log = new RunLog { Quiet = true };
        var profile = OpenProfile(ws, inst, log);
        PlaceIndex Open() => PlaceIndex.Open(ws, profile, log, LandBack.IsOurs);
        LandBackPlan plan;
        LandBackPreview preview;
        using (var index = Open())
        {
            Say($"{index.Plugins.Count:N0} active plugins");
            plan = LandBack.Build(index, LandBackChoices.Load(ws), Say);
            // a line whose file is gone (an undone patch, until MO2 is opened) takes no name
            var names = index.Plugins.Where(p => p.Path != "").Select(p => p.Name).Concat(index.LeftOut).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var overwrite = index.Plugins.Where(p => p.Mod == VirtualData.OverwriteLayer).Select(p => p.Name).Intersect(plan.Patch.Masters.Concat(plan.Sources), StringComparer.OrdinalIgnoreCase);
            preview = LandBack.Preview(plan, inst.ModsDir, ws.StateDir, names.Contains, overwrite, o.ContainsKey("allow-overwrite"), DateTime.Now);
        }
        var file = LandBack.PreviewFile(ws.StateDir);
        if (!yes)
        {
            Json.Write(file, preview);
            if (json) Console.WriteLine(JsonSerializer.Serialize(new { applied = false, preview }, Json.Options));
            else
            {
                Console.WriteLine("Preview: nothing is written yet.");
                foreach (var l in LandBack.Lines(preview)) Console.WriteLine(l);
                Console.WriteLine($"-> {file}");
            }
            return 0;
        }
        var saved = File.Exists(file) ? Json.Read<LandBackPreview>(file) : null;
        if (saved == null) return Fail("no preview yet: run concord land first and look at it");
        (bool, List<string>) Verify(string path)
        {
            using var index = Open();
            return LandBack.Verify(path, index, plan);
        }
        // Apply refuses what differs from the preview shown last; that one stays as it was looked at
        var s = LandBack.Apply(preview, saved, plan.Patch.Bytes, inst.ModsDir, ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "xfix"), RunningNow(),
            Verify, o.GetValueOrDefault("source") ?? "user", DateTime.Now);
        var removed = preview.Remove;
        (preview.Remove, preview.Done, preview.Patch.Refusal) = (false, s != null, null);
        preview.Written = s?.Id;
        preview.Replaces = s?.Id;
        Json.Write(file, preview);
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { applied = true, id = s?.Id, session = s, removed, notes = preview.Patch.Notes }, Json.Options));
            return 0;
        }
        if (s == null)
        {
            Console.WriteLine($"Done: the patch would be empty now, so '{preview.Patch.ModName}' is out of MO2's mods and kept in Concord's backups.");
            return 0;
        }
        Console.WriteLine($"Done ({s.Id}): {s.Plugin} in the mod folder '{Path.GetFileName(s.ModDir)}', the ground of {s.Records:N0} cell(s). It is switched off until you turn it on in MO2.");
        foreach (var l in s.ReadBack.TakeLast(6)) Console.WriteLine("  read back: " + l);
        foreach (var n in preview.Patch.Notes) Console.WriteLine("  " + n);
        Console.WriteLine($"  ledger entry {s.LedgerId}; undo: concord xfix undo {s.Id} --apply");
        return 0;
    }
}
