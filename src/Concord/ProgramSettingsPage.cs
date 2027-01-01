using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Map;
using Concord.Core.Mo2;
using Concord.Core.Settings;
using Concord.Core.SkyrimNet;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord settings page | change ID --value V [--apply] | changes | undo ID [--apply] | reapply [--apply]:
/// every setting of every mod with its value, where it lives and how it can be changed, and one setting changed with the
/// game closed. 'settings find' and 'settings set' (one name, staged) stay what they were. For the window and the command
/// line, not the MCP server (its tool list is near its size cap).</summary>
public static partial class Program
{
    private const string SettingsPageUsage = "usage: concord settings page [--json] | settings change ID --value VALUE [--apply] [--json] | settings changes [--json] | settings undo ID [--apply] [--changed CODE] | settings reapply [--apply] [--json] | settings export [--out FILE.json] [--json] | settings compare --file FILE|FOLDER [--json]";
    private static readonly string[] SettingsPageVerbs = ["page", "change", "changes", "undo", "reapply", "export", "compare"];

    private static int RunSettingsPage(Workspace ws, List<string> a, Dictionary<string, string> o) => a[0] switch
    {
        "page" => RunSettingsBuild(ws, o),
        "change" => RunSettingChange(ws, a, o),
        "changes" => RunSettingChanges(ws, o),
        "undo" => RunSettingUndo(ws, a, o),
        "reapply" => RunSettingReapply(ws, o),
        "export" => RunSettingsExport(ws, a, o),
        "compare" => RunSettingsCompare(ws, a, o),
        _ => Fail(SettingsPageUsage),
    };

    /// <summary>The list's files as they are now, what the settings pages need of them.</summary>
    private sealed class SettingsNow
    {
        public required Workspace Ws;
        public required VirtualData V;
        public required ScriptStore Store;
        public required SettingChanges Changes;
        public required string IniFolder;
        public required string GamePath;
        public required Func<HotkeyHomes, HotkeyChanges> KeyChanges;

        public static SettingsNow Of(Workspace ws, Dictionary<string, string> o)
        {
            var inst = new Instance(ws.Config.Instance);
            var profile = ws.OpenProfile(inst);
            var v = VirtualData.Build(profile, new RunLog { Quiet = true });
            var ini = GameInis.FolderOf(profile, o.GetValueOrDefault("my-games"));
            return new()
            {
                Ws = ws, V = v, Store = new ScriptStore(v), IniFolder = ini, GamePath = inst.GamePath, KeyChanges = homes => ChangesOf(ws, inst, profile, homes),
                Changes = new(v, inst.ModsDir, profile.EnabledModsLowToHigh(), ws.StateDir, Path.Combine(ws.BackupsDir, "settings"), Ledger.FileFor(ws.Root), ini),
            };
        }

        /// <summary>The keys Concord changed.</summary>
        public HotkeyChanges Keys() => KeyChanges(new HotkeyHomes(V, Store) { ScriptCache = Path.Combine(Ws.StateDir, "hotkey-scripts.json") });

        public SettingsPage.Fresh Fresh() => new(V, IniFolder);

        public List<MenuImport> Imports() => MenuImports.Read(Json.Read<List<DecompiledMenu>>(Path.Combine(Ws.StateDir, "menus.json")) ?? [], Path.Combine(Ws.CacheDir, "decompiled"));

        /// <summary>The place of these rows; the sheets they came from hold the keys the Hotkeys page knows.</summary>
        public List<SettingPlace> Places(IReadOnlyList<SettingRow> rows, IReadOnlyList<SheetFile> sheets, IReadOnlyList<MenuImport> imports)
        {
            var keys = new Dictionary<string, HotkeyRow>(StringComparer.OrdinalIgnoreCase);
            var homes = new HotkeyHomes(V, Store) { ScriptCache = Path.Combine(Ws.StateDir, "hotkey-scripts.json") };
            var (bound, more) = JudgeKeys(V, Store, homes, KeyChanges(homes), sheets.ToList(), GamePath, contexts: false);
            foreach (var k in bound.Concat(more)) keys.TryAdd(SheetId(k.B.Setting), k);
            return new SettingHomes(V, Store, imports, keys).Read(rows);
        }
    }

    private static List<SheetFile> SheetsOf(Workspace ws) => Sheets.AllStored(ws.StateDir);

    private static string SettingsPageFile(Workspace ws) => Path.Combine(ws.StateDir, SettingsPage.FileName);

    private static int RunSettingsBuild(Workspace ws, Dictionary<string, string> o)
    {
        if (!HasSheets(ws)) return Fail("no sheets - run 'concord sheet' first");
        var now = SettingsNow.Of(ws, o);
        var sheets = SheetsOf(ws);
        var rows = sheets.SelectMany(s => s.Settings).ToList();
        var imports = now.Imports();
        var places = now.Places(rows, sheets, imports);
        var live = LiveMenus.Read(Path.Combine(ws.StateDir, "live"));
        places = SettingsPage.Guarded(rows, places, now.Fresh(), live);
        var page = SettingsPage.Build(rows, places, now.Fresh(), live, imports, now.V, now.Changes, sheets.Max(s => s.Built) ?? "", DateTime.Now, KeyChangeRows(now.Keys()));
        SettingsPage.Write(SettingsPageFile(ws), page);
        // the version the sheets were read with, not today's: else an update made since then would be noted without its settings
        var invFile = Path.Combine(ws.StateDir, "inventory.json");
        var inv = Json.Read<InventorySnapshot>(invFile);
        var old = inv != null && Directory.GetFiles(Path.Combine(ws.StateDir, "sheets"), "*.json").Min(File.GetLastWriteTimeUtc) < File.GetLastWriteTimeUtc(invFile);
        var covered = (old ? sheets.Select(s => s.Mod) : now.Changes.Stale().Select(s => s.Mod)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var updates = SettingsCompare.Updates(ws.StateDir, SettingsCompare.Page(SettingsPageFile(ws))!, m => inv?.ModsByName.GetValueOrDefault(m)?.Version, SettingsCompare.LeftOver(rows, now.V), DateTime.Now, covered,
            m => inv?.ModsByName.GetValueOrDefault(m)?.EffectiveFingerprint);
        var count = places.GroupBy(p => p.Mark).ToDictionary(g => g.Key, g => g.Count());
        if (o.ContainsKey("json")) { PrintJson(new { settings = rows.Count, mods = sheets.Count, marks = count, updates = updates.Count, file = SettingsPageFile(ws) }); return 0; }
        Console.WriteLine($"{rows.Count:n0} settings of {rows.Select(r => r.Mod).Distinct(StringComparer.OrdinalIgnoreCase).Count()} mods:");
        foreach (var (mark, text) in new[] { ("here", "change here, with the game closed"), ("import", "change here, then import in the mod's menu"), ("helper", "Requires Concord Companion: only the running game can change it"), ("file", "in a file, but nothing proves that the game reads a change"), ("in-game", "a key: change it in the game"), ("fixed", "a key: fixed by the mod"), ("unsure", "a key: not sure what takes it") })
            Console.WriteLine($"  {count.GetValueOrDefault(mark),7:n0}  {text}");
        foreach (var u in updates.Take(5)) Console.WriteLine($"  {u.When[..10]} {u.Mod} {u.From} -> {u.To}: {u.Gone.Count} settings gone ({u.Gone.Count(g => g.NowId != null)} look renamed), {u.AddedCount} new");
        Console.WriteLine($"-> {SettingsPageFile(ws)}");
        return 0;
    }

    private const string NoSettingsPage = "no settings page yet - run 'concord settings page' first";

    /// <summary>The settings as the page's file holds them; null = there is none, or an older Concord made it.</summary>
    private static List<SettingOption>? PageRows(Workspace ws) => SettingsPage.Older(SettingsPageFile(ws)) ? null : SettingsCompare.Page(SettingsPageFile(ws));

    /// <summary>concord settings export [--out FILE]: your settings as one file for someone else to compare with.</summary>
    private static int RunSettingsExport(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 1) return Fail(SettingsPageUsage);
        if (PageRows(ws) is not { } mine) return Fail(NoSettingsPage);
        var file = Path.GetFullPath(o.GetValueOrDefault("out") ?? Path.Combine(ws.StateDir, "my-settings.json"));
        if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return Fail("the file's name must end with .json");
        if (File.Exists(file) && !SettingsCompare.IsExport(file)) return Fail($"{file} is there already and is not a settings file of Concord. Pick another name");
        var (bytes, count, left) = SettingsCompare.Export(mine, DateTime.Now);
        AtomicFile.WriteAllBytes(file, bytes);
        if (o.ContainsKey("json")) { PrintJson(new { file, settings = count, left_out = left }); return 0; }
        Console.WriteLine($"{count:n0} settings -> {file}");
        if (left > 0) Console.WriteLine($"  {left:n0} left out: what Concord took for a password or a key, very long texts, and values that name a folder on this PC or an e-mail address. It can miss a password. Look through the file before you share it");
        return 0;
    }

    /// <summary>concord settings compare --file FILE|FOLDER: reads only; the result is in state\settings-compare.json.</summary>
    private static int RunSettingsCompare(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 1 || !o.TryGetValue("file", out var path)) return Fail(SettingsPageUsage);
        if (PageRows(ws) is not { } mine) return Fail(NoSettingsPage);
        SettingsCompare.Result r;
        try { r = SettingsCompare.With(Path.GetFullPath(path), mine, DateTime.Now); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
        var file = Path.Combine(ws.StateDir, SettingsCompare.FileName);
        Json.Write(file, r);
        if (o.ContainsKey("json")) { PrintJson(new { r.What, r.Same, different = r.Different.Count, only_yours = r.OnlyYoursCount, only_theirs = r.OnlyTheirsCount, files = r.Files.Count, skipped = r.Skipped.Count, file }); return 0; }
        Console.WriteLine($"{r.Name}: {r.Same:n0} the same, {r.Different.Count:n0} different, {r.OnlyYoursCount:n0} only in yours, {r.OnlyTheirsCount:n0} only in theirs");
        var byId = mine.GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var d in r.Different.Take(20)) Console.WriteLine($"  {byId[d[0]!].Mod}: {byId[d[0]!].Label}  yours {byId[d[0]!].Value ?? "not set"}, theirs {d[1]}");
        foreach (var s in r.Skipped.Take(5)) Console.WriteLine("  not compared: " + s);
        Console.WriteLine($"-> {file}");
        return 0;
    }

    private static int RunSettingChange(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 2 || !o.TryGetValue("value", out var wish)) return Fail(SettingsPageUsage);
        if (!HasSheets(ws)) return Fail("no sheets - run 'concord sheet' first");
        var (apply, json) = (o.ContainsKey("apply"), o.ContainsKey("json"));
        var sheets = SheetsOf(ws);
        if (sheets.SelectMany(s => s.Settings).FirstOrDefault(r => r.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase)) is not { } row)
            return Fail($"no setting '{a[1]}' in this list ('concord settings page' names each one; after a mod changed, run 'concord sheet' first)");
        var state = SettingsNow.Of(ws, o);
        // the proof for a file looks at all of the file's settings
        bool SameFile(SettingRow r) => r == row || r.Source == row.Source && r.File != null && r.File.Equals(row.File, StringComparison.OrdinalIgnoreCase);
        var near = sheets.Where(s => s.Settings.Any(SameFile)).ToList();
        var rows = near.SelectMany(s => s.Settings).Where(SameFile).ToList();
        var place = state.Places(rows, near, state.Imports())[rows.IndexOf(row)];
        if (IsKey(place) && !SnFiles.LooksSecret(wish)) return RunSettingKey(ws, row.Id, wish, o);
        var now = DateTime.Now;
        var (p, bytes) = state.Changes.Preview(row, place, wish, now);
        // a refusal is said as it is: asking for the preview first would hide the reason and print what was typed
        if (apply && p.Refusal != null) return Fail("nothing written: " + p.Refusal);
        var onlyGame = SettingChanges.OnlyGame(p.Where, p.File);
        if (apply && SettingChanges.Busy(RunningNow().Contains, "written", onlyGame) is { } busy) return Fail(busy);
        var file = state.Changes.PreviewFile(row.Id);
        var line = $"concord settings change \"{row.Id}\" --value \"{wish}\"";
        if (!apply)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Json.Write(file, p);
            if (json) { PrintJson(new { applied = false, preview = p }); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var l in SettingChanges.Lines(p)) Console.WriteLine(l);
            if (p.Refusal == null) Console.WriteLine($"  write it: {line} --apply  ({(onlyGame ? "the game closed" : "MO2 and the game closed")})");
            return p.Refusal == null ? 0 : 2;
        }
        // the change written is the one previewed: same file, same value
        var saved = File.Exists(file) ? Json.Read<SettingPreview>(file) : null;
        if (saved == null || p.Refusal == null && saved.NewValue != p.NewValue) return Fail($"no preview yet of this change: run {line} (without --apply) first and look at it");
        try
        {
            if (p.Refusal == null && saved.Sha != p.Sha)
            {
                Json.Write(file, p);
                return Fail("nothing written: the file or the setting changed since the preview. Look at the new preview and apply again");
            }
            var (c, back) = state.Changes.Apply(p, saved.Sha, bytes, place, RunningNow(), o.GetValueOrDefault("source") ?? "user", now);
            File.Delete(file);
            Refresh(ws, o, c);
            if (json) { PrintJson(new { applied = true, id = c.Id, change = c, read_back = back, mod = SettingChanges.ModName, mod_on = state.Changes.ModOn }); return 0; }
            Console.WriteLine($"Done (setting change {c.Id}): {c.Mod}: {c.Label} is {c.NewValue} now, was {c.From ?? "not set"}.");
            foreach (var l in back) Console.WriteLine("  read back: " + l);
            if (c.Where == "own" && !state.Changes.ModOn) Console.WriteLine($"  it does NOT count yet: turn the mod '{SettingChanges.ModName}' on in MO2 (if MO2 is open, press F5 in it first)");
            Console.WriteLine(c.Press != null ? $"  then, in the game: press {c.Press}" : "  the new value counts from the next game start");
            Console.WriteLine($"  ledger entry {c.LedgerId}; undo: concord settings undo {c.Id} --apply");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>The new state of one changed file goes into the page's file.</summary>
    private static void Refresh(Workspace ws, Dictionary<string, string> o, SettingChange c)
    {
        var after = SettingsNow.Of(ws, o);
        if (!SettingsPage.Touch(SettingsPageFile(ws), c.File, c.Where == "game-ini", after.Fresh(), after.Changes, KeyChangeRows(after.Keys())) && File.Exists(SettingsPageFile(ws)))
            Console.Error.WriteLine("NOTE: the settings page could not be renewed and shows the old value: run 'concord settings page'");
    }

    private static int RunSettingChanges(Workspace ws, Dictionary<string, string> o)
    {
        var state = SettingsNow.Of(ws, o);
        var (changes, keys) = (state.Changes, state.Keys());
        var stale = changes.Stale();
        if (o.ContainsKey("json")) { PrintJson(new { mod = SettingChanges.ModName, mod_on = changes.ModOn, stale, changes = SettingsPage.ChangeList(changes, KeyChangeRows(keys)) }); return 0; }
        var rows = changes.All();
        var lost = keys.Overridden();
        if (rows.Count == 0 && keys.All().Count == 0) { Console.WriteLine("no setting changed by Concord in this workspace"); return 0; }
        foreach (var c in rows)
        {
            var (ok, why, _) = changes.Undoable(c);
            Console.WriteLine($"  {c.Id}  {c.When}  {c.Mod}: {c.Label}  {changes.Shown(c, c.From) ?? "not set"} -> {changes.Shown(c, c.NewValue)}  {c.Outcome ?? (c.Where == "own" ? $"in '{SettingChanges.ModName}'" : "in place")}  - {(ok ? $"undo: concord settings undo {c.Id} --apply" : "no undo: " + why)}");
            if (changes.Overridden(c) is { } lose) Console.WriteLine("    DOES NOT COUNT: " + lose);
        }
        foreach (var k in keys.All())
        {
            var (ok, why, _) = keys.Undoable(k);
            Console.WriteLine($"  {k.Id}  {k.When}  {k.Mod}: {k.Label}  {k.FromName} -> {k.ToName} (a key)  {k.Outcome ?? "in place"}  - {(ok ? $"undo: concord settings undo {k.Id} --apply" : "no undo: " + why)}");
            if (k.Outcome == null && k.Target == null && lost.FirstOrDefault(x => x.File.Equals(k.File, StringComparison.OrdinalIgnoreCase)).Why is { } lose) Console.WriteLine("    DOES NOT COUNT: " + lose);
        }
        foreach (var s in stale) Console.WriteLine($"  STALE {s.File} ({s.Mod}): {s.Why}{(s.CanReapply ? " Run: concord settings reapply" : "")}");
        if (!changes.ModOn && rows.Any(c => c.Outcome == null && c.Where == "own")) Console.WriteLine($"  the mod '{SettingChanges.ModName}' is not on in MO2: its changes do not count yet");
        if (!keys.ModOn && keys.All().Any(k => k.Outcome == null && k.Target == null)) Console.WriteLine($"  the mod '{HotkeyChanges.ModName}' is not on in MO2: its keys do not count yet");
        return 0;
    }

    private static string BackTo(string to, string? value) =>
        Concord.Core.Extract.Secrets.IsMask(value) ? "to the value from before (it looks like a password or a key, so Concord does not show it)" : $"{to} {value ?? "not set"}";

    /// <summary>concord settings undo ID [--apply]: the old value back. Undoing the last change of the settings mod moves its
    /// folder out of MO2's mods into backups\settings\; a mod MO2 has on is turned off first through 'mo2 set'.</summary>
    private static int RunSettingUndo(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 2) return Fail("usage: concord settings undo ID [--apply] [--changed CODE]  ('concord settings changes' lists the ids)");
        var state = SettingsNow.Of(ws, o);
        var changes = state.Changes;
        var c = changes.All().FirstOrDefault(x => x.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase));
        if (c == null && state.Keys().All().Any(k => k.Id.Equals(a[1], StringComparison.OrdinalIgnoreCase))) return RunHotkeyUndo(ws, a, o, "settings");
        if (c == null) return Fail($"no setting change {a[1]} in this workspace ('concord settings changes' lists them)");
        var (ok, why, last) = changes.Undoable(c);
        var onlyGame = SettingChanges.OnlyGame(c.Where, c.File);
        var (changed, after) = (changes.ChangedSince(c), ok ? AfterUndo(changes, c, last) : "");
        var profileDir = Mo2ProfileDir(ws, o);
        const string mod = SettingChanges.ModName;
        var off = last && ModsOn(profileDir).Contains(mod, StringComparer.OrdinalIgnoreCase);
        if (!o.ContainsKey("apply"))
        {
            Console.WriteLine($"Preview: nothing has changed yet. Undo {c.Id}: " + (ok
                ? $"{c.Mod}: {c.Label} goes back {BackTo($"from {changes.Shown(c, c.NewValue)} to", changes.Shown(c, c.From))}." + (last ? $" It is the last change in the mod '{mod}', so {(off ? "the mod is turned off in MO2's lists and " : "")}its folder moves into Concord's backups (nothing is deleted)." : "")
                : $"not possible - {why}."));
            if (ok) PrintUndoLine("settings", c.Id, changed, c.File, "setting", onlyGame, after);
            return ok ? 0 : 2;
        }
        if (!ok) return Fail($"setting change {c.Id} cannot be undone: {why}");
        if (SettingChanges.Busy(RunningNow().Contains, "undone", onlyGame) is { } busy) return Fail(busy);
        var (running, now, source) = (RunningNow(), DateTime.Now, o.GetValueOrDefault("source") ?? "user");
        try
        {
            // asked before the mod is turned off
            SnSince.Ask(changed, o.GetValueOrDefault("changed"), c.File, "setting", $"concord settings undo {c.Id} --apply");
            if (off)
            {
                var plan = Mo2Edit.Plan(profileDir, "mod", mod, false, null, null, _ => null, _ => []);
                var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder;
                var m = Mo2Edit.Apply(plan, ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), profileDir, Mo2LockFile(ws, o), holder,
                    Ledger.Clean($"undo setting change {c.Id}: its mod off", 300), running, source, now);
                Console.WriteLine($"  the mod '{mod}' turned off first (MO2 change {m.Id}; undo: concord mo2 undo {m.Id} --apply)");
            }
            var u = changes.Undo(c.Id, running, source, now, o.GetValueOrDefault("changed"));
            Console.WriteLine($"Undone {c.Id}: {u.Mod}: {u.Label} is back {BackTo("to", changes.Shown(u, u.From))}. What was there is kept in {u.Kept}.");
            Console.WriteLine("  " + after);
            if (Ledger.Read(Ledger.FileFor(ws.Root)).LastOrDefault() is { } e) Console.WriteLine($"  ledger entry {e.Id}");
            Refresh(ws, o, u);
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    /// <summary>concord settings reapply [--apply]: a mod's update shipped a new settings file; Concord's copy is made again
    /// from the new one, with the same changes.</summary>
    private static int RunSettingReapply(Workspace ws, Dictionary<string, string> o)
    {
        var changes = SettingsNow.Of(ws, o).Changes;
        var (apply, json) = (o.ContainsKey("apply"), o.ContainsKey("json"));
        var stale = changes.Stale();
        if (!apply || !stale.Any(s => s.CanReapply))
        {
            if (json) { PrintJson(new { applied = false, stale }); return 0; }
            if (stale.Count == 0) { Console.WriteLine("every changed setting sits in the mod's current settings file: nothing to do"); return 0; }
            if (!apply) Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var s in stale) Console.WriteLine($"  {(s.CanReapply ? "make again" : "NOT possible")}: {s.File} ({s.Mod}) with {string.Join(", ", s.Keys)}. {s.Why}");
            if (stale.Any(s => s.CanReapply)) Console.WriteLine("  run it: concord settings reapply --apply  (MO2 and the game closed)");
            return stale.Any(s => !s.CanReapply) ? 2 : 0;
        }
        if (BusyWriting("written") is { } busy) return Fail(busy);
        try
        {
            var (files, ledger) = changes.Reapply(RunningNow(), o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            var after = SettingsNow.Of(ws, o);
            foreach (var s in stale.Where(s => s.CanReapply)) SettingsPage.Touch(SettingsPageFile(ws), s.File, false, after.Fresh(), after.Changes, KeyChangeRows(after.Keys()));
            var left = after.Changes.Stale();
            if (json) { PrintJson(new { applied = true, files, ledger_id = ledger, stale = left }); return 0; }
            foreach (var f in files) Console.WriteLine($"Made again from the mod's new version, with your changes: {f}");
            foreach (var s in left) Console.WriteLine($"  still stale: {s.File} ({s.Mod}). {s.Why}");
            Console.WriteLine($"  ledger entry {ledger}; the old copies are in {Path.Combine(ws.BackupsDir, "settings")}");
            return left.Count > 0 ? 2 : 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }
}
