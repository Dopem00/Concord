using System.Globalization;
using Concord.Core.Decide;
using Concord.Core.SkyrimNet;
using Concord.Core.Extract;
using Concord.Core.Mo2;
using Concord.Core.Settings;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord hotkeys [--verdict V] [--find MOD or KEY] [--free] [--json] | [set SETTING --key NAME | --code N [--apply] | changes | undo ID [--apply] | reapply [--apply]]:
/// the hotkey table, and one key changed outside the game (lane w022-hotkeychange). Only a key whose file the game provably
/// reads again is changed (HotkeyHomes); the changed copy goes into Concord's own mod (HotkeyChanges). SETTING is the id
/// state\hotkeys-summary.json names; --code is an SKSE key code, whatever the file itself holds. Without --apply each one
/// only previews. Plain "hotkeys" is the whole table; its options look keys up in it (HotkeyFind). For the window and the command line, not the MCP server (its tool list is near its size cap).</summary>
public static partial class Program
{
    private const string HotkeysUsage = "usage: concord hotkeys [--verdict here|companion|in-game|fixed|unsure] [--find MOD or KEY] [--free] [--json] | hotkeys set SETTING --key NAME | --code N [--apply] [--json] | hotkeys changes [--json] | hotkeys undo ID [--apply] | hotkeys reapply [--apply] [--json]";

    private static int RunHotkeys(Workspace ws, List<string> a, Dictionary<string, string> o) => (a.Count > 0 ? a[0] : "") switch
    {
        "" => o.ContainsKey("apply") ? Fail(HotkeysUsage) : RunHotkeyTable(ws, o),
        "set" => RunHotkeySet(ws, a, o),
        "changes" => RunHotkeyChanges(ws, o),
        "undo" => RunHotkeyUndo(ws, a, o),
        "reapply" => RunHotkeyReapply(ws, o),
        _ => Fail(HotkeysUsage),
    };

    /// <summary>The hotkey table (rule B13) from the sheets - every bound key, clash candidates, free keys.</summary>
    private static int RunHotkeyTable(Workspace ws, Dictionary<string, string> o)
    {
        var verdict = o.TryGetValue("verdict", out var said) ? HotkeyVerdict.Parse(said) : null;
        if (said != null && verdict == null) return Fail($"no verdict is called '{said}' ({string.Join(", ", HotkeyVerdict.All)})");
        if (!HasSheets(ws)) return Fail("no sheets - run 'concord sheet' first");
        var text = WriteHotkeys(ws);
        var find = o.GetValueOrDefault("find");
        if (verdict != null || find != null || o.ContainsKey("free") || o.ContainsKey("json")) return PrintHotkeys(ws, verdict, find, o.ContainsKey("free"), o.ContainsKey("json"));
        Console.WriteLine(text.Split('\n').TakeWhile(l => !l.StartsWith("## Every binding")).Aggregate("", (s, l) => s + l + "\n"));
        return 0;
    }

    /// <summary>--verdict / --find / --free / --json: the keys that fit, each with how it can be changed.</summary>
    private static int PrintHotkeys(Workspace ws, string? verdict, string? find, bool free, bool json)
    {
        var s = Json.Read<System.Text.Json.Nodes.JsonObject>(Path.Combine(ws.StateDir, "hotkeys-summary.json"))!;
        var rows = free && verdict == null && find == null ? [] : HotkeyFind.Rows(s, verdict, find);
        if (json)
        {
            PrintJson(new { bindings = s["bindings"], verdicts = s["verdicts"], not_known = s["not_known"], count = rows.Count, keys = rows, free_keys = free ? s["free_keys"] : null });
            return 0;
        }
        if (free)
        {
            Console.WriteLine("Free keys (no mod Concord can read uses them):");
            foreach (var k in s["free_keys"]!.AsArray()) Console.WriteLine($"  {k!["name"]} ({k["code"]}){(k["game"] is { } g ? $"  the game itself: {g}" : "")}");
            if ((int?)s["not_known"] is > 0 and var n) Console.WriteLine($"  {n} keys are on numbers Concord cannot read. One of these may be taken: look in the game before you rely on it.");
        }
        foreach (var r in rows) Console.WriteLine(HotkeyFind.Line(r));
        if (!free || rows.Count > 0) Console.WriteLine(rows.Count == 0 && verdict == null && find != null && HotkeyFind.Free(s, find) is { } nobody ? nobody : $"{(rows.Count == 1 ? "1 key" : $"{rows.Count} keys")}{(verdict != null ? $" with the verdict \"{HotkeyVerdict.NameOf(verdict)}\"" : "")}{(find != null ? $" for \"{find}\"" : "")}");
        return 0;
    }

    private static bool HasSheets(Workspace ws) => Directory.Exists(Path.Combine(ws.StateDir, "sheets"));

    /// <summary>Writes state\hotkeys.md, state\hotkeys.json and state\hotkeys-summary.json; the text of the first.</summary>
    private static string WriteHotkeys(Workspace ws)
    {
        var (rows, more, changes) = ReadHotkeys(ws, contexts: true);
        var all = rows.Select(r => r.B).ToList();
        Json.Write(Path.Combine(ws.StateDir, "hotkeys.json"), all);
        // the Hotkeys card: clash verdicts, free keys, where each key lives (hotkeys.json stays the plain list)
        var summary = Hotkeys.Summary(all, rows, changes, more);
        Json.Write(Path.Combine(ws.StateDir, "hotkeys-summary.json"), summary);
        var text = Hotkeys.Render(all, more.Where(r => r.Home.Kind != HotkeyHomes.GameKind).Select(r => r.B.Code)).Replace("## Every binding", HotkeyFind.Counts(summary) + "\n## Every binding");
        AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "hotkeys.md"), text);
        return text;
    }

    /// <summary>The list after a change. The change is made by then: a list that is in use is a note, no failure.</summary>
    private static void RenewHotkeys(Workspace ws)
    {
        try { WriteHotkeys(ws); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"NOTE: the list of keys could not be renewed and shows the old key: run 'concord hotkeys' ({e.Message})"); }
    }

    private static HotkeyChanges ChangesOf(Workspace ws, Instance inst, Profile profile, HotkeyHomes homes)
    {
        var c = new HotkeyChanges(homes, inst.ModsDir, profile.EnabledModsLowToHigh(), ws.StateDir, Path.Combine(ws.BackupsDir, "hotkeys"), Ledger.FileFor(ws.Root));
        if (c.Damaged() is { } note) Console.Error.WriteLine("NOTE: " + note);
        return c;
    }

    /// <summary>Every binding with its home, from the sheets and the files as they are now, and the changes made so far.</summary>
    private static (List<HotkeyRow> Rows, List<HotkeyRow> More, HotkeyChanges Changes) ReadHotkeys(Workspace ws, bool contexts)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        var store = new ScriptStore(v);
        var homes = new HotkeyHomes(v, store) { ScriptCache = Path.Combine(ws.StateDir, "hotkey-scripts.json") };
        var changes = ChangesOf(ws, inst, profile, homes);
        var sheets = Sheets.AllStored(ws.StateDir);
        var (rows, more) = JudgeKeys(v, store, homes, changes, sheets, inst.GamePath, contexts);
        return (rows, more, changes);
    }

    /// <summary>Every key of these sheets with its verdict: the one answer of the Hotkeys page and of the settings page.</summary>
    private static (List<HotkeyRow> Rows, List<HotkeyRow> More) JudgeKeys(VirtualData v, ScriptStore store, HotkeyHomes homes, HotkeyChanges changes, List<SheetFile> sheets, string gamePath, bool contexts)
    {
        var all = Hotkeys.Collect(sheets);
        // SkyrimNet's native hotkeys: its config folder belongs to the SkyrimNet stage, so the sheets leave it out
        if (v.Winner(HotkeyHomes.SkyrimNetHotkeys) is { Loose: true } w && !SnFiles.ClosedFile(w.FullPath))
        {
            var snMod = v.Winner("skse/plugins/skyrimnet.dll")?.Layer ?? "SkyrimNet";
            all.AddRange(Hotkeys.FromSkyrimNetHotkeys(ExtractContext.ReadText(w.FullPath), HotkeyHomes.SkyrimNetHotkeys, snMod));
        }
        var (rest, open) = (Hotkeys.CollectRest(sheets), new List<HotkeyRow>());
        var rows = homes.Read(all.Concat(rest.Where(b => b.System != "name")), open);
        var more = homes.More(rest, rows, open, gamePath);
        // the clash candidates' contexts from their mods' OnKeyDown handlers (G3): Claude judges only what code cannot
        if (contexts) rows = rows.Zip(Hotkeys.WithCode(rows.Select(r => r.B).ToList(), KeyHandlers.ScriptsOf(v, store)), (r, b) => r with { B = b }).ToList();
        var judged = homes.Judge(rows.Concat(more).Select(r => r with { Pending = changes.Pending(r) }).ToList());
        return (judged[..rows.Count], judged[rows.Count..]);
    }

    /// <summary>The changes and the files they are about, without reading the sheets.</summary>
    private static HotkeyChanges ReadHotkeyFiles(Workspace ws)
    {
        var inst = new Instance(ws.Config.Instance);
        var profile = ws.OpenProfile(inst);
        var v = VirtualData.Build(profile, new RunLog { Quiet = true });
        return ChangesOf(ws, inst, profile, new HotkeyHomes(v, new ScriptStore(v)));
    }

    private static void PrintJson(object o) => Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(o, Json.Options));

    private static int RunHotkeySet(Workspace ws, List<string> a, Dictionary<string, string> o, string group = "hotkeys")
    {
        if (a.Count != 2 || o.ContainsKey("key") == o.ContainsKey("code")) return Fail(HotkeysUsage);
        int? to = o.TryGetValue("code", out var c)
            ? int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null
            : Hotkeys.ParseKey(o["key"]);
        if (to == null) return Fail(c != null ? $"--code takes a key's number, not '{c}'" : $"no key is called '{o["key"]}' (F7, Num 8, Left Shift, Mouse 4 ...)");
        if (!HasSheets(ws)) return Fail("no sheets - run 'concord sheet' first");
        var (apply, json) = (o.ContainsKey("apply"), o.ContainsKey("json"));
        var (bound, more, changes) = ReadHotkeys(ws, contexts: false);
        var rows = bound.Concat(more).ToList();
        if (rows.FirstOrDefault(r => r.B.Setting.Equals(a[1], StringComparison.OrdinalIgnoreCase)) is not { } row)
            return Fail($"no key setting '{a[1]}' in this list (state\\hotkeys-summary.json names each one; after a mod changed, run 'concord sheet' and 'concord hotkeys' first)");
        var now = DateTime.Now;
        var (p, bytes) = changes.Preview(row, to.Value, rows, now);
        if (apply && SettingChanges.Busy(RunningNow().Contains, "written", p.InOverwrite) is { } busy) return Fail(busy);
        var file = changes.PreviewFile(row.B.Setting);
        var line = group == "settings" ? $"concord settings change \"{SheetId(row.B.Setting)}\" --value \"{o["key"]}\"" : $"concord hotkeys set \"{row.B.Setting}\" --code {to}";
        if (!apply)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Json.Write(file, p);
            if (json) { PrintJson(new { applied = false, preview = p }); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var l in HotkeyChanges.Lines(p)) Console.WriteLine(l);
            if (p.Refusal == null) Console.WriteLine($"  write it: {line} --apply  ({(p.InOverwrite ? "the game closed" : "MO2 and the game closed")})");
            return p.Refusal == null ? 0 : 2;
        }
        // the change written is the one previewed: same file, same key, same mods on it
        var saved = File.Exists(file) ? Json.Read<HotkeyPreview>(file) : null;
        if (saved == null || saved.To != to) return Fail($"no preview yet of this key: run {line} (without --apply) first and look at it");
        try
        {
            if (p.Refusal == null && saved.Sha != p.Sha)
            {
                Json.Write(file, p);
                var fresh = p.InUse.Except(saved.InUse).ToList();
                return Fail("nothing written: " + (fresh.Count > 0 ? $"{p.ToName} got taken since the preview by {string.Join("; ", fresh)}" : "the file or the key changed since the preview") + ". Look at the new preview and apply again");
            }
            var (s, back) = changes.Apply(p, saved.Sha, bytes, row, RunningNow(), o.GetValueOrDefault("source") ?? "user", now);
            File.Delete(file);
            RenewHotkeys(ws);
            RenewSettingsPage(ws, o, s.File);
            if (json) { PrintJson(new { applied = true, id = s.Id, change = s, read_back = back, mod = p.TargetMod, mod_on = p.ModOn }); return 0; }
            Console.WriteLine($"Done (hotkey change {s.Id}): {s.Mod}: {s.Label} is on {s.ToName} now, was {s.FromName}.");
            foreach (var l in back) Console.WriteLine("  read back: " + l);
            Console.WriteLine(p.ModOn ? "  the new key works from the next game start" : $"  it does NOT count yet: turn the mod '{HotkeyChanges.ModName}' on in MO2 (if MO2 is open, press F5 in it first)");
            Console.WriteLine($"  ledger entry {s.LedgerId}; undo: concord {group} undo {s.Id} --apply");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    private static int RunHotkeyChanges(Workspace ws, Dictionary<string, string> o)
    {
        var changes = ReadHotkeyFiles(ws);
        var rows = changes.All().Select(s => (S: s, U: changes.Undoable(s))).ToList();
        var stale = changes.Stale();
        var overridden = changes.Overridden();
        if (o.ContainsKey("json"))
        {
            PrintJson(new
            {
                mod = HotkeyChanges.ModName, mod_on = changes.ModOn, stale, overridden = overridden.Select(x => new { file = x.File, why = x.Why }),
                changes = rows.Select(r => new { r.S.Id, r.S.When, r.S.Setting, r.S.Mod, r.S.Label, r.S.File, r.S.Key, r.S.OldValue, r.S.NewValue, r.S.FromName, r.S.ToName, r.S.Outcome, r.S.LedgerId, in_overwrite = r.S.Target != null, can_undo = r.U.Ok, why = r.U.Why }),
            });
            return 0;
        }
        if (rows.Count == 0) { Console.WriteLine("no hotkey changed by Concord in this workspace"); return 0; }
        foreach (var (s, (ok, why, _)) in rows)
            Console.WriteLine($"  {s.Id}  {s.When}  {s.Mod}: {s.Label}  {s.FromName} -> {s.ToName}  {s.Outcome ?? "in place"}  - {(ok ? $"undo: concord hotkeys undo {s.Id} --apply" : "no undo: " + why)}");
        foreach (var s in stale.Where(s => overridden.All(x => x.File != s.File))) Console.WriteLine($"  STALE {s.File} ({s.Mod}): {s.Why}{(s.CanReapply ? " Run: concord hotkeys reapply" : "")}");
        foreach (var (file, why) in overridden) Console.WriteLine($"  DOES NOT COUNT {file}: {why}");
        if (!changes.ModOn && rows.Any(r => r.S.Outcome == null && r.S.Target == null)) Console.WriteLine($"  the mod '{HotkeyChanges.ModName}' is not on in MO2: the changes do not count yet");
        return 0;
    }

    /// <summary>concord hotkeys undo ID [--apply]: the old key back. Undoing the last change moves the whole mod folder out of
    /// MO2's mods into backups\hotkeys\; a mod MO2 has on is turned off after that through 'mo2 set'.</summary>
    private static int RunHotkeyUndo(Workspace ws, List<string> a, Dictionary<string, string> o, string group = "hotkeys")
    {
        if (a.Count != 2) return Fail("usage: concord hotkeys undo ID [--apply] [--changed CODE]  ('concord hotkeys changes' lists the ids)");
        var changes = ReadHotkeyFiles(ws);
        var s = changes.All().FirstOrDefault(x => x.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase));
        if (s == null) return Fail($"no hotkey change {a[1]} in this workspace ('concord hotkeys changes' lists them)");
        var (ok, why, last) = changes.Undoable(s);
        var changed = changes.ChangedSince(s);
        var after = ok ? AfterUndo(changes, s, last) : "";
        var profileDir = Mo2ProfileDir(ws, o);
        const string mod = HotkeyChanges.ModName;
        var off = last && ModsOn(profileDir).Contains(mod, StringComparer.OrdinalIgnoreCase);
        if (!o.ContainsKey("apply"))
        {
            Console.WriteLine($"Preview: nothing has changed yet. Undo {s.Id}: " + (ok
                ? $"{s.Mod}: {s.Label} goes back from {s.ToName} to {s.FromName}." + (last ? $" It is the last change in the mod '{mod}', so {(off ? "the mod is turned off in MO2's lists and " : "")}its folder moves into Concord's backups (nothing is deleted)." : "")
                : $"not possible - {why}."));
            if (ok) PrintUndoLine(group, s.Id, changed, s.File, "key", s.Target != null, after);
            return ok ? 0 : 2;
        }
        if (!ok) return Fail($"hotkey change {s.Id} cannot be undone: {why}");
        if (SettingChanges.Busy(RunningNow().Contains, "undone", s.Target != null) is { } busy) return Fail(busy);
        var (running, now, source) = (RunningNow(), DateTime.Now, o.GetValueOrDefault("source") ?? "user");
        try
        {
            // asked before the mod is turned off
            SnSince.Ask(changed, o.GetValueOrDefault("changed"), s.File, "key", $"concord {group} undo {s.Id} --apply");
            var modOff = off ? ModOff(ws, o, profileDir, mod, $"undo hotkey change {s.Id}: its mod off", running, source, now) : null;
            var u = changes.Undo(s.Id, running, source, now, o.GetValueOrDefault("changed"));
            Console.WriteLine($"Undone {s.Id}: {u.Mod}: {u.Label} is back on {u.FromName}. What was there is kept in {u.Kept}.");
            Console.WriteLine("  " + after);
            if (Ledger.Read(Ledger.FileFor(ws.Root)).LastOrDefault() is { } e) Console.WriteLine($"  ledger entry {e.Id}");
            modOff?.Invoke();
            if (HasSheets(ws)) RenewHotkeys(ws);
            RenewSettingsPage(ws, o, s.File);
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>concord hotkeys reapply [--apply]: a mod's update shipped a new settings file; Concord's copy is made again
    /// from the new one, with the same keys.</summary>
    private static int RunHotkeyReapply(Workspace ws, Dictionary<string, string> o)
    {
        var changes = ReadHotkeyFiles(ws);
        var (apply, json) = (o.ContainsKey("apply"), o.ContainsKey("json"));
        var stale = changes.Stale();
        if (!apply || !stale.Any(s => s.CanReapply))
        {
            var overridden = changes.Overridden();
            if (json) { PrintJson(new { applied = false, stale, overridden = overridden.Select(x => new { file = x.File, why = x.Why }) }); return 0; }
            var lost = overridden.Where(x => stale.All(s => s.File != x.File)).ToList();
            foreach (var (file, why) in lost) Console.WriteLine($"  DOES NOT COUNT {file}: {why}");
            if (stale.Count == 0 && lost.Count > 0) return 2;
            if (stale.Count == 0) { Console.WriteLine("every changed key sits in the mod's current settings file: nothing to do"); return 0; }
            if (!apply) Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var s in stale) Console.WriteLine($"  {(s.CanReapply ? "make again" : "NOT possible")}: {s.File} ({s.Mod}) with {string.Join(", ", s.Keys)}. {s.Why}");
            if (stale.Any(s => s.CanReapply)) Console.WriteLine("  run it: concord hotkeys reapply --apply  (MO2 and the game closed)");
            return stale.Any(s => !s.CanReapply) ? 2 : 0;
        }
        if (BusyWriting("written") is { } busy) return Fail(busy);
        try
        {
            var (files, ledger) = changes.Reapply(RunningNow(), o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            if (HasSheets(ws)) RenewHotkeys(ws);
            var left = changes.Stale();
            if (json) { PrintJson(new { applied = true, files, ledger_id = ledger, stale = left }); return 0; }
            foreach (var f in files) Console.WriteLine($"Made again from the mod's new version, with your keys: {f}");
            foreach (var s in left) Console.WriteLine($"  still stale: {s.File} ({s.Mod}). {s.Why}");
            Console.WriteLine($"  ledger entry {ledger}; the old copies are in {Path.Combine(ws.BackupsDir, "hotkeys")}");
            return left.Count > 0 ? 2 : 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }
}
