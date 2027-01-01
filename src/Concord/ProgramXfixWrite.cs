using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

/// <summary>concord xfix write PORT [--opt-in-relevel] [--apply] [--allow-overwrite] [--json] | xfix changes [--json] |
/// xfix undo ID [--apply] (lane w021-winwrite): the xEdit ports' override patches written with the safety model, for the
/// window's Apply buttons and the command line alike. write previews (state\xfix-write\&lt;port&gt;.json + .md; nothing else
/// changes); --apply makes the patch again with the pure-C# writer, writes it only when it is the previewed one, into a
/// NEW mod folder in MO2's mods (MO2 and the game closed), reads it back, and writes a ledger entry and its undo id.
/// changes lists the patches written; undo moves one's folder into backups\xfix\&lt;id&gt; (a mod MO2 has on is turned off
/// first, as an undoable MO2 change). PORT: stacked | keywords | gear | zrange | udr | relevel (relevel only with
/// --opt-in-relevel: it changes game balance).</summary>
public static partial class Program
{
    private const string XfixWriteUsage = "usage: concord xfix write stacked|keywords|gear|zrange|udr|relevel [--opt-in-relevel] [--apply] [--json] | xfix changes [--json] | xfix undo ID [--all] [--apply]";

    /// <summary>Why a write into MO2's mods must wait: MO2 or the game running (RunningNow), else null.</summary>
    internal static string? BusyWriting(string what) =>
        Mo2Change.Game.Append("ModOrganizer").Where(RunningNow().Contains).ToList() is { Count: > 0 } busy
            ? $"nothing {what}: {string.Join(", ", busy)} is running. Close MO2 and the game first (MO2 does not see a mod folder changed while it runs, and the game holds the files)"
            : null;

    /// <summary>The words that make an xfix line one of these (before a port name is looked at).</summary>
    internal static bool IsXfixWrite(string word) => word.ToLowerInvariant() is "write" or "changes" or "undo";

    private static int RunXfixWrite(Workspace ws, List<string> a, Dictionary<string, string> o) => a[0].ToLowerInvariant() switch
    {
        "changes" => RunXfixChanges(ws, o),
        "undo" => RunXfixUndo(ws, a, o),
        _ => RunXfixWritePatch(ws, a, o),
    };

    private static int RunXfixWritePatch(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        var port = a.Count > 1 ? a[1].ToLowerInvariant() : "";
        if (!XfixWrite.Titles.ContainsKey(port)) return Fail(XfixWriteUsage);
        if (port == "relevel" && !o.ContainsKey("opt-in-relevel"))
        {
            Console.Error.WriteLine(RelevelGear.Refusal);
            return 2;
        }
        var apply = o.ContainsKey("apply");
        var json = o.ContainsKey("json");
        var running = RunningNow();
        if (apply && BusyWriting("written") is { } busy) return Fail(busy);
        void Say(string m) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");

        // the load order as the game sees it: each active plugin's winning file through MO2's virtual folder
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var names = VirtualData.ActivePluginsInOrder(profile, v);
        var lo = XfixLoadOrder.Build(names.Select(n => (n, v.Winner(n) is { Loose: true } w ? w.FullPath : "")), VirtualData.TakesLight(profile));
        (lo.Data, lo.Language) = (v, GameLanguage(profile.Path, inst));
        Say($"{lo.Plugins.Count:N0} active plugins");

        var made = BuildPort(lo, port, Say);
        if (made.Halted != null) return Fail(made.Halted);
        var (bytes, records, edits, planned, skipped, prot, masters, items, notes, verify, _) = made;

        // a master whose winning file is in MO2's overwrite folder belongs to no mod: refused unless asked
        var overwrite = masters.Where(m => v.Winner(m) is { Layer: VirtualData.OverwriteLayer }).ToList();
        var modsDir = inst.ModsDir;
        var name = XfixWrite.NameFor(modsDir, port, n => lo.IndexOf(n) >= 0);
        var preview = XfixWrite.Preview(port, name, bytes, records, edits, planned, skipped, prot, masters, items, notes, overwrite, o.ContainsKey("allow-overwrite"), DateTime.Now);
        var file = XfixWrite.PreviewFile(ws.StateDir, port);
        var md = Path.ChangeExtension(file, ".md");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var lines = XfixWrite.Lines(preview);
        if (!apply)
        {
            Json.Write(file, preview);
            AtomicFile.WriteAllText(md, "# " + preview.Title + ": the patch preview\n\nPreview: nothing has changed yet.\n\n" + string.Join("\n", lines) + "\n");
            if (json) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, preview }, Json.Options)); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var l in lines) Console.WriteLine(l);
            if (preview.Refusal == null) Console.WriteLine($"  write it: concord xfix write {port}{(port == "relevel" ? " --opt-in-relevel" : "")} --apply  (MO2 and the game closed)");
            Console.WriteLine($"-> {md}");
            return preview.Refusal == null ? 0 : 2;
        }
        // the patch written is the one previewed: the bytes made now must be the saved preview's
        var saved = File.Exists(file) ? Json.Read<XfixWritePreview>(file) : null;
        if (saved == null) return Fail($"no preview yet: run concord xfix write {port} (without --apply) first and look at it");
        try
        {
            if (saved.Sha != preview.Sha && preview.Refusal == null)
            {
                Json.Write(file, preview);
                AtomicFile.WriteAllText(md, "# " + preview.Title + ": the patch preview\n\nPreview: nothing has changed yet.\n\n" + string.Join("\n", lines) + "\n");
                return Fail($"nothing written: the patch is not the one previewed (the list changed since). The new preview is in {md}; look at it and apply again");
            }
            var s = XfixWrite.Apply(preview, saved.Sha, bytes, modsDir, ws.StateDir, Ledger.FileFor(ws.Root), Path.Combine(ws.BackupsDir, "xfix"), running, verify,
                o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            File.Delete(file);
            if (json) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = true, id = s.Id, session = s }, Json.Options)); return 0; }
            Console.WriteLine($"Done (xfix {s.Id}): {s.Plugin} in the new mod folder '{Path.GetFileName(s.ModDir)}', {s.Edits} edit(s) in {s.Records} record(s).");
            foreach (var l in s.ReadBack.Take(6)) Console.WriteLine("  read back: " + l);
            Console.WriteLine("  it is NOT on in MO2 yet: turn the mod on there (it loads last, after the plugins it fixes)");
            Console.WriteLine($"  ledger entry {s.LedgerId}; undo: concord xfix undo {s.Id} --apply");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>A port's patch as it would be written for this load order. Halted = why nothing was made.</summary>
    internal sealed record PortPatch(byte[] Bytes, int Records, int Edits, int Planned, int Skipped, int Protected, List<string> Masters, List<string> Items,
        List<string> Notes, Func<string, (bool, List<string>)> Verify, string? Halted = null);

    internal static PortPatch BuildPort(XfixLoadOrder lo, string port, Action<string> Say)
    {
        // light: the patches only override, so they need no ids of their own and no full plugin slot
        byte[] bytes;
        int records, edits, planned, skipped, prot;
        List<string> masters, items, notes;
        Func<string, (bool, List<string>)> verify;
        if (port == "udr")
        {
            var u = UdrCheck.Run(lo, Say);
            var p = UdrPatchWriter.Build(lo, u, true, Say);
            (bytes, records, edits, planned, skipped, prot) = (p.Bytes, p.Refs.Count, p.Refs.Count, u.Udrs.Count, p.Skipped.Count, 0);
            (masters, notes) = (p.Masters, [.. p.Notes, .. LeftOut(p.Skipped.Select(s => s.Why))]);
            items = u.Findings.Select(f => UdrCheck.LogLine(lo, f).Trim()).ToList();
            verify = path => { var r = UdrPatchVerifier.Verify(path); return (r.Ok, r.Lines()); };
        }
        else
        {
            XfixPatchPlan p;
            switch (port)
            {
                case "stacked": p = XfixPatchWriter.Stacked(lo, StackedDuplicates.Run(lo, new StackedSettings(), Say), true, Say); break;
                case "keywords": p = XfixPatchWriter.Keywords(lo, InvalidKeywords.Run(lo, Say), true, Say); break;
                case "gear": p = XfixPatchWriter.Gear(lo, NpcGearDuplicates.Run(lo, new GearSettings(), Say), true, Say); break;
                case "zrange": p = XfixPatchWriter.ZRangeRefs(lo, ZRange.Run(lo, Say), true, Say); break;
                default:
                {
                    var m = RelevelGear.Read(lo, Say);
                    var r = RelevelGear.Run(m, new RelevelSettings(), Say);
                    if (r.Halted)
                        return new([], 0, 0, 0, 0, 0, [], [], [], _ => (false, []), "Relevel Gear stopped: " + RelevelGear.Summary(r) + " - run 'concord xfix relevel --opt-in-relevel' for its report, then write again");
                    p = XfixPatchWriter.Relevel(lo, m, r, true, Say);
                    break;
                }
            }
            (bytes, records, edits, planned) = (p.Bytes, p.Records.Count, p.Edits, p.PlannedEdits);
            skipped = p.Skipped.Count(s => !s.Why.StartsWith(XfixPatchPlan.ProtectedPrefix, StringComparison.Ordinal));
            prot = p.Protected.Count + p.Skipped.Count - skipped;
            (masters, notes) = (p.Masters, [.. p.Notes, .. LeftOut(p.Skipped.Select(s => s.Why).Where(w => !w.StartsWith(XfixPatchPlan.ProtectedPrefix, StringComparison.Ordinal)))]);
            items = p.Records.Select(r => $"{r.Sig} {lo.FormKey(r.Record)}{(r.EditorId.Length > 0 ? " " + r.EditorId : "")} (from {r.Source}): {string.Join("; ", r.Edits)}").ToList();
            var plan = p;
            verify = path => { var r = XfixPatchVerifier.Verify(path, lo, plan); return (r.Ok, r.Lines()); };
        }
        return new(bytes, records, edits, planned, skipped, prot, masters, items, notes, verify);
    }

    /// <summary>The game's language: sLanguage in the profile's own main INI (LocalSettings) or My Games', else english.</summary>
    internal static string GameLanguage(string profileDir, Instance inst)
    {
        var lang = "english";
        var settings = Path.Combine(profileDir, "settings.ini");
        var local = File.Exists(settings) && Concord.Core.Mo2.IniFile.Load(settings).Get("General", "LocalSettings") is "true";
        foreach (var name in inst.MainInis)
            if (Path.Combine(local ? profileDir : GameLogs.DefaultMyGames(inst), name) is var f && File.Exists(f))
                foreach (var (sec, key, value, dup) in Concord.Core.Map.GameInis.Parse(f))
                    if (!dup && value.Trim().Length > 0 && sec.Equals("General", StringComparison.OrdinalIgnoreCase) && key.Equals("sLanguage", StringComparison.OrdinalIgnoreCase)) lang = value.Trim();
        return lang;
    }

    /// <summary>What a patch leaves out and why, the most common reasons first (a preview's notes).</summary>
    private static IEnumerable<string> LeftOut(IEnumerable<string> whys) =>
        whys.GroupBy(w => w).OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Count():N0} left out: {g.Key}");

    private static int RunXfixChanges(Workspace ws, Dictionary<string, string> o)
    {
        var rows = XfixWrite.Changes(ws.StateDir).Select(s => (S: s, U: XfixWrite.Undoable(s, ws.StateDir))).ToList();
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                changes = rows.Select(r => new { r.S.Id, r.S.When, r.S.Port, r.S.Title, r.S.Plugin, mod = Path.GetFileName(r.S.ModDir), r.S.Records, r.S.Edits, r.S.Verified,
                    r.S.Outcome, r.S.LedgerId, can_undo = r.U.Ok, why = r.U.Why }),
            }, Json.Options));
            return 0;
        }
        if (rows.Count == 0) { Console.WriteLine("no xEdit check patch written in this workspace"); return 0; }
        foreach (var (s, (ok, why)) in rows)
            Console.WriteLine($"  {s.Id}  {s.When}  {s.Plugin} ({s.Title}: {s.Edits} edit(s), {s.Records} record(s))  {s.Outcome ?? "in place"}  - {(ok ? "undo: concord xfix undo " + s.Id + " --apply" : "no undo: " + why)}");
        return 0;
    }

    /// <summary>concord xfix undo ID [--all] [--apply]: the patch's mod folder moves into backups\xfix\&lt;id&gt; (nothing deleted);
    /// a mod MO2 has on is turned off after that through 'mo2 set' (its own undoable change). A record choices patch gives the
    /// one it replaced its place back; --all takes every write back, so none comes.</summary>
    private static int RunXfixUndo(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count < 2) return Fail("usage: concord xfix undo ID [--all] [--apply]  ('concord xfix changes' lists the ids)");
        var id = a[1];
        var s = XfixWrite.Changes(ws.StateDir).FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (s == null) return Fail($"no xfix patch {id} in this workspace ('concord xfix changes' lists them)");
        var (ok, why) = XfixWrite.Undoable(s, ws.StateDir);
        var profileDir = Mo2ProfileDir(ws, o);
        var mod = Path.GetFileName(s.ModDir);
        var earlier = XfixWrite.Earlier(ws.StateDir, s);
        var next = !o.ContainsKey("all") && earlier.FirstOrDefault() is { Kept: { } k } e1 && Directory.Exists(k) ? e1 : null;
        // the patch this one replaced comes back under the same name: the mod stays as it is in MO2
        var on = next == null && ModsOn(profileDir).Contains(mod, StringComparer.OrdinalIgnoreCase);
        if (!o.ContainsKey("apply"))
        {
            Console.WriteLine($"Preview: nothing has changed yet. Undo {s.Id}: " + (ok
                ? $"move the folder of '{mod}' out of MO2's mods into Concord's backups (nothing is deleted)" +
                  (on ? ", then turn the mod off in MO2's list (an undoable change of its own)" : "") +
                  (next != null ? $", then bring back the patch you wrote before it, {Named(next)}" : "") + "."
                : "not possible - " + why + "."));
            if (ok) Console.WriteLine($"  run it: concord xfix undo {s.Id}{(o.ContainsKey("all") ? " --all" : "")} --apply  (MO2 and the game closed){(next != null ? "; --all takes back every write of this patch" : "")}");
            return ok ? 0 : 2;
        }
        if (!ok) return Fail($"xfix patch {s.Id} cannot be undone: {why}");
        var running = RunningNow();
        var now = DateTime.Now;
        var source = o.GetValueOrDefault("source") ?? "user";
        try
        {
            if (on && BusyWriting("undone") is { } busy) return Fail(busy);
            var modOff = on ? ModOff(ws, o, profileDir, mod, $"undo xfix patch {s.Id}: its mod off", running, source, now, Path.Combine(s.ModDir, s.Plugin)) : null;
            var u = XfixWrite.Undo(ws.StateDir, Path.Combine(ws.BackupsDir, "xfix"), Ledger.FileFor(ws.Root), s.Id, running, source, now, bringBack: next != null);
            var back = next != null && Directory.Exists(next.ModDir);
            var e = Ledger.Read(Ledger.FileFor(ws.Root)).LastOrDefault(x => x.Kind == "revert");
            Console.WriteLine(back ? $"Undone {s.Id}: it is kept in {u.Kept}. The patch you wrote before it, {Named(next!)}, is in MO2's mods again."
                : $"Undone {s.Id}: the mod folder is out of MO2's mods, kept in {u.Kept}. To use it again, move it back (MO2 closed).");
            var kept = earlier.Count(x => Directory.Exists(x.Kept));
            if (o.ContainsKey("all") && kept > 0)
                Console.WriteLine($"  The {(kept == 1 ? "one" : kept)} you wrote before it {(kept == 1 ? "stays" : "stay")} in the backups too.");
            else if (!back && earlier.Count > 0 && !o.ContainsKey("all")) Console.WriteLine("  The patch you wrote before it could not be brought back.");
            if (e != null) Console.WriteLine($"  ledger entry {e.Id}");
            modOff?.Invoke();
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }

        static string Named(XfixWriteSession x) => $"{x.Id} ({x.Records:N0} {(x.Records == 1 ? "record" : "records")})";
    }
}
