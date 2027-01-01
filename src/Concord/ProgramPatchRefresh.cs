using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Recipes;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Cli;

/// <summary>concord patches: are the patches Concord wrote still right, and a refresh of the ones that are not. Each patch is
/// planned again by its own writer, on the list without that patch, and compared with the file in MO2's mods.</summary>
public static partial class Program
{
    private const string PatchesUsage = "usage: concord patches status [--json] | refresh [--apply [--shown KEY]] [--run-xedit] [--allow-overwrite] [--json] | changes [--json] | undo ID [--apply] [--json]";

    internal static int RunOwnPatches(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        try
        {
            return (a.Count > 0 ? a[0].ToLowerInvariant() : "status") switch
            {
                "status" => RunPatchStatus(ws, o),
                "refresh" => RunPatchRefresh(ws, o),
                "changes" => RunPatchChanges(ws, o),
                "undo" when a.Count > 1 => RunPatchUndo(ws, a[1], o),
                _ => Fail(PatchesUsage),
            };
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException) { return Fail(e.Message); }
    }

    private static PatchPlaces PatchesAt(Workspace ws) => new(ws.StateDir, ws.BackupsDir, Ledger.FileFor(ws.Root));

    private static string Patches(int count) => count == 1 ? "1 patch" : $"{count} patches";

    /// <summary>The preview goes when its work is done. One that cannot be deleted does no harm: it is compared before it is used.</summary>
    private static void Forget(string preview)
    {
        try { File.Delete(preview); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static int RunPatchStatus(Workspace ws, Dictionary<string, string> o)
    {
        using var planner = new PatchPlanner(ws, o, xEdit: false);
        var report = planner.Run();
        if (o.ContainsKey("json")) { Console.WriteLine(JsonSerializer.Serialize(new { applied = false, report }, Json.Options)); return 0; }
        foreach (var l in PatchRefresh.Lines(report)) Console.WriteLine(l);
        if (report.Rebuild + report.Remove > 0) Console.WriteLine("  see what a refresh would write: concord patches refresh");
        return 0;
    }

    private static int RunPatchRefresh(Workspace ws, Dictionary<string, string> o)
    {
        bool apply = o.ContainsKey("apply"), json = o.ContainsKey("json");
        if (apply && BusyWriting("written") is { } busy) return Fail(busy);
        if (PatchRefresh.Changes(ws.StateDir).FirstOrDefault(s => PatchRefresh.HalfDone(s) != null) is { } half)
            return Fail($"{PatchRefresh.HalfDone(half)} ('concord patches undo {half.Id} --apply')");
        var file = PatchRefresh.PreviewFile(ws.StateDir);
        var saved = apply && File.Exists(file) ? Json.Read<PatchReport>(file) : null;
        if (saved?.RunXedit == true) o["run-xedit"] = "true";   // it is compared with a preview xEdit was asked for
        using var planner = new PatchPlanner(ws, o, xEdit: true);
        var report = planner.Run();
        if (!apply)
        {
            PatchRefresh.SavePreview(ws.StateDir, report);
            if (json) { Console.WriteLine(JsonSerializer.Serialize(new { applied = false, report }, Json.Options)); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var l in PatchRefresh.Lines(report)) Console.WriteLine(l);
            Console.WriteLine(report.Rebuild + report.Remove == 0 ? "  Nothing to refresh."
                : $"  {report.Rebuild} to write again, {report.Remove} to take out. Do it: concord patches refresh --apply  (MO2 and the game closed)");
            return 0;
        }
        if (saved == null) return Fail("no preview yet: run concord patches refresh (without --apply) first and look at it");
        // the window: another check since then (the command line, the AI) put a preview there that its reader has not seen
        if (o.TryGetValue("shown", out var shown) && !shown.Equals(saved.Key, StringComparison.OrdinalIgnoreCase))
            return Fail("nothing written: your patches were checked again since this page showed them, and the result is another one. Look at it, then press Refresh again (in a terminal: concord patches refresh, then concord patches refresh --apply)");
        if (PatchRefresh.Fingerprint(saved) != PatchRefresh.Fingerprint(report))
        {
            PatchRefresh.SavePreview(ws.StateDir, report);
            return Fail("nothing was written, because your mods or your answers changed since the check. Concord has checked again. Look at the new result, then refresh again");
        }
        if (planner.Jobs.Count == 0)
        {
            if (json) Console.WriteLine(JsonSerializer.Serialize(new { applied = false, report }, Json.Options));
            else Console.WriteLine("Nothing to refresh, so nothing was written.");
            return 0;
        }
        var s = PatchRefresh.Apply(planner.Jobs, PatchesAt(ws), RunningNow(), o.GetValueOrDefault("source") ?? "user", DateTime.Now);
        Forget(file);
        // a folder that got another name is off in MO2: the player has to know
        var renamed = s.Steps.Where(x => x.NewModDir != null && !x.NewModDir.Equals(x.ModDir, StringComparison.OrdinalIgnoreCase)).ToList();
        if (json) { Console.WriteLine(JsonSerializer.Serialize(new { applied = true, id = s.Id, session = s, turn_on = renamed.Select(x => Path.GetFileName(x.NewModDir)) }, Json.Options)); return 0; }
        Console.WriteLine($"Done (refresh {s.Id}): {Patches(s.Steps.Count(x => x.Action == "rebuild"))} written again, {s.Steps.Count(x => x.Action == "remove")} taken out.");
        foreach (var x in s.Steps) Console.WriteLine($"  {Path.GetFileName(x.NewModDir ?? x.ModDir)}: {(x.Action == "remove" ? "taken out, it was not needed any more" : "written again")}");
        foreach (var x in renamed) Console.WriteLine($"  '{Path.GetFileName(x.NewModDir)}' is a new name: turn that mod on in MO2");
        // the ground is not refreshed here, and a renewed "Put mine back" can change what the land patch needs
        foreach (var n in report.Patches.Where(x => x.Kind == "land").SelectMany(x => x.Notes)) Console.WriteLine("  note: " + n);
        Console.WriteLine($"  undo: concord patches undo {s.Id} --apply");
        return 0;
    }

    private static int RunPatchChanges(Workspace ws, Dictionary<string, string> o)
    {
        var rows = PatchRefresh.Changes(ws.StateDir).Select(s => (S: s, U: PatchUndoable(ws, s))).ToList();
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                changes = rows.Select(r => new { r.S.Id, r.S.When, r.S.Outcome, mods = r.S.Steps.Select(x => Path.GetFileName(x.NewModDir ?? x.ModDir)), can_undo = r.U.Ok, why = r.U.Why,
                    half_done = Stopped(ws, r.S) }),
            }, Json.Options));
            return 0;
        }
        if (rows.Count == 0) { Console.WriteLine("no refresh of Concord's patches in this workspace"); return 0; }
        foreach (var (s, (ok, why)) in rows)
            Console.WriteLine($"  {s.Id}  {s.When[..19]}  {Patches(s.Steps.Count)}  {s.Outcome ?? "in place"}  - {(ok ? "undo: concord patches undo " + s.Id : "no undo: " + why)}");
        return 0;
    }

    /// <summary>PatchRefresh.HalfDone, unless another Concord is writing it right now.</summary>
    private static string? Stopped(Workspace ws, PatchRefreshSession s) => AtWork(ws, s) ? null : PatchRefresh.HalfDone(s);

    private const string AnotherIsAtWork = "another Concord is changing your patches right now. Wait until it is done, then try again";

    /// <summary>Asked by what only reads. A command that writes holds the workspace alone, so no other one is at it then; and the
    /// number of a program that is gone can belong to another one after a restart.</summary>
    private static bool AtWork(Workspace ws, PatchRefreshSession s) => WorkspaceLock.Held(ws.Root) && HalfDone.AtWork(s.Pid, PatchRefresh.FileOf(ws.StateDir, s.Id));

    /// <summary>PatchRefresh.Undoable, and the refresh that has to go back before this one.</summary>
    private static (bool Ok, string Why) PatchUndoable(Workspace ws, PatchRefreshSession s)
    {
        var mine = s.Steps.SelectMany(x => new[] { x.ModDir, x.NewModDir ?? x.ModDir }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // the PC's clock can go back and a folder can get another name: what replaced a patch of the other one came later
        static bool Follows(PatchRefreshSession a, PatchRefreshSession b) => a.Steps.Any(x => x.Kind != "itm" && b.Steps.Any(y => y.NewId != null && y.NewId == x.OldId) && !PatchRefresh.ByFile(x.Kind)) ||
            PatchRefresh.WroteOver(a, b) && !PatchRefresh.WroteOver(b, a);
        // newest first: the ones in front of it came later
        var all = PatchRefresh.Changes(ws.StateDir);
        var at = all.FindIndex(x => x.Id == s.Id);
        return s.Outcome == null && all.Where((x, i) => x.Outcome == null && x.Id != s.Id && (Follows(x, s) || i < at && x.Steps.Any(y => mine.Contains(y.ModDir)) && !Follows(s, x))).LastOrDefault() is { } later
            ? (false, $"refresh {later.Id} changed the same patches later: undo that one first") : PatchRefresh.Undoable(s, PatchesAt(ws));
    }

    private static int RunPatchUndo(Workspace ws, string id, Dictionary<string, string> o)
    {
        if (PatchRefresh.Changes(ws.StateDir).FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } s) return Fail($"no refresh {id}: concord patches changes lists them");
        var apply = o.ContainsKey("apply");
        if (apply && BusyWriting("undone") is { } busy) return Fail(busy);
        if (!apply && AtWork(ws, s)) return Fail(AnotherIsAtWork);
        var (ok, why) = PatchUndoable(ws, s);
        if (!ok) return Fail($"refresh {s.Id} cannot be undone: {why}. Nothing was changed.");
        if (apply)
        {
            s = PatchRefresh.Undo(s, PatchesAt(ws), RunningNow(), o.GetValueOrDefault("source") ?? "user", DateTime.Now);
            Forget(PatchRefresh.PreviewFile(ws.StateDir));   // it was made on the patches that are gone now
        }
        if (o.ContainsKey("json")) { Console.WriteLine(JsonSerializer.Serialize(new { applied = apply, id = s.Id, session = s }, Json.Options)); return 0; }
        var back = s.Steps.Count(x => x.Undone);
        var would = apply ? [] : PatchRefresh.GoingBack(s, PatchesAt(ws)).Select(x => Path.GetFileName(x.ModDir)).ToList();
        Console.WriteLine(apply ? $"Done: refresh {s.Id} is undone, {(back == 0 ? s.Steps.Any(x => x.PartBack) ? "a part of a patch from before is" : "no patch from before is" : back == 1 ? "the patch from before is" : $"the {back} patches from before are")} back."
            : "Preview: nothing has changed yet. " + (would.Count == 0 ? "No patch from before can come back now." : $"{(would.Count == 1 ? "The patch" : $"The {would.Count} patches")} from before would come back: {string.Join(", ", would)}"));
        if (!apply && why != "") Console.WriteLine($"  {why}");
        foreach (var x in s.Steps.Where(x => x.Left != null)) Console.WriteLine($"  {(x.PartBack ? "partly back" : "left as it is now")}: {x.Left}");
        foreach (var x in s.Steps.Where(x => x.BegunKept != null)) Console.WriteLine($"  the new '{Path.GetFileName(x.ModDir)}' Concord had begun is in {x.BegunKept}, in case you had changed it");
        foreach (var x in (s.PutAway ?? []).Where(Directory.Exists)) Console.WriteLine($"  a folder the stop had left among your mods is in {x}, in case you had changed something in it");
        Console.WriteLine(apply ? "  If you opened MO2 since the refresh, check there that they are still turned on." : $"  do it: concord patches undo {s.Id} --apply");
        return 0;
    }

    // ---- planning ----------------------------------------------------------------------------------------------------------

    /// <summary>One patch while it is planned.</summary>
    private sealed class PatchSlot
    {
        public PatchRow Row = new();
        public string ModDir = "", File = "";
        /// <summary>Its place in the load order; a patch that is off stands behind all.</summary>
        public int At = int.MaxValue;
        /// <summary>The file later patches are planned on: the new one when it is written again, null when it goes.</summary>
        public string? Use;
        public Action<PatchStep, string>? Write;
        public XfixWriteSession? Xfix;
        public LinkFixSession? Link;
        public ItmClean.Status? Itm;
        /// <summary>What was in the folder when it was checked.</summary>
        public List<string> Files = [];
        /// <summary>The plugins a link fix takes its records from: houseCARL writes the file, so it has no new one to read yet.</summary>
        public List<string> From = [];
        public bool Settled;
        public bool Cleaned => Row.Kind == "itm";
    }

    private sealed partial class PatchPlanner : IDisposable
    {
        private readonly Workspace _ws;
        private readonly Dictionary<string, string> _o;
        private readonly bool _xEdit;
        private readonly Instance _inst;
        private readonly Profile _profile;
        private readonly VirtualData _v;
        private readonly List<ClashIndex.Active> _active;
        private readonly List<string> _groups;
        private readonly List<PatchSlot> _slots = [];
        private readonly PatchPlaces _at;
        private readonly string _staged, _source;
        private LinkFixHouseCarl? _tools;
        private List<string>? _own, _broken;
        private List<OtherProfile>? _others;
        private readonly Dictionary<string, string[]> _pluginsIn = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _darkProfiles = [];
        private Dictionary<string, List<(string, uint)>>? _damaged;
        private readonly Dictionary<string, string?> _hash = new(StringComparer.OrdinalIgnoreCase);
        private XfixLoadOrder? _full;
        private readonly Dictionary<string, HashSet<(string, uint)>> _held = new(StringComparer.OrdinalIgnoreCase);

        public List<PatchJob> Jobs { get; } = [];

        public PatchPlanner(Workspace ws, Dictionary<string, string> o, bool xEdit)
        {
            (_ws, _o, _xEdit) = (ws, o, xEdit);
            _inst = new Instance(ws.Config.Instance);
            _profile = ws.OpenProfile(_inst);
            _v = VirtualData.Build(_profile, new RunLog { Quiet = true });
            _active = ClashIndex.ActivePlugins(_profile, _v);
            _groups = [.. ModGroups.Files([.. _active.Select((a, i) => new ClashPlugin(i, a.Name, a.Mod, a.Path, false, false, [], [], 0, "", 0, true))], _v)];
            _at = PatchesAt(ws);
            _staged = Path.Combine(ws.StagingDir, $"patches-{Environment.ProcessId}");   // a status beside a refresh keeps its own
            _source = o.GetValueOrDefault("source") ?? "user";
        }

        public void Dispose()
        {
            _tools?.Process?.Dispose();
            try { if (Directory.Exists(_staged)) Directory.Delete(_staged, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        private static void Say(string m) => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}");

        public PatchReport Run()
        {
            Find();
            FindMore();
            foreach (var s in _slots.Where(s => s.Itm != null).OrderBy(s => s.At)) PlanItm(s);
            foreach (var m in _more.Where(m => m.S is { Settled: false, Row.Kind: "update" }).OrderBy(m => m.S.At)) PlanUpdate(m);
            foreach (var s in _slots.Where(s => s.Xfix != null).OrderBy(s => s.At).ThenBy(s => s.Row.Id, StringComparer.Ordinal))
            {
                if (s.Settled) continue;
                Say($"{s.Row.Mod}: planned again");
                if (s.Xfix!.Port == ClashPatch.Port) PlanClash(s); else PlanPort(s);
                Shared(s);
            }
            foreach (var s in _slots.Where(s => s.Link != null && !s.Settled).OrderBy(s => s.At)) { PlanLink(s); Shared(s); }
            Early();
            foreach (var m in _more.Where(m => m.S is { Settled: false, Row.Kind: "face" })) PlanFace(m);
            foreach (var m in _more.Where(m => m.S is { Settled: false, Row.Kind: "recipe" })) PlanRecipe(m);
            // cleaned copies first (the patches were planned on them), then in load order, houseCARL's last
            var order = _slots.OrderBy(s => s.Itm != null ? 0 : s.Link != null ? 2 : 1).ThenBy(s => s.At).ThenBy(s => s.Row.Id, StringComparer.Ordinal).ToList();
            foreach (var s in order.Where(s => s.Row.Action != "none")) Jobs.Add(new PatchJob(s.Row, s.ModDir, (step, ledger) => { AsChecked(s); s.Write!(step, ledger); }));
            var more = _more.OrderBy(m => m.S.Row.Kind == "update" ? 0 : 1).ThenBy(m => m.S.At).ThenBy(m => m.S.Row.Id, StringComparer.Ordinal).ToList();
            Jobs.AddRange(more.Where(m => m.S.Row.Action != "none").Select(JobOf));
            var known = order.Concat(more.Select(m => m.S)).Select(s => Path.GetFileName(s.ModDir)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var report = new PatchReport
            {
                Taken = DateTime.Now.ToString("s"), Profile = _profile.Name, RunXedit = _o.ContainsKey("run-xedit"), Patches = [.. order.Concat(more.Select(m => m.S)).Select(s => s.Row)],
                NotChecked = [.. (Directory.Exists(_inst.ModsDir) ? Directory.GetDirectories(_inst.ModsDir, "Concord - *") : []).Select(d => Path.GetFileName(d)!)
                    .Where(n => !known.Contains(n)).Order(StringComparer.OrdinalIgnoreCase)],
            };
            if (Gone([]) is { Count: > 0 } gone)
                report.Notes.Add($"on in the plugin list, but no mod has the file: {string.Join(", ", gone.Take(5))}{(gone.Count > 5 ? $" and {gone.Count - 5} more" : "")}");
            if (_slots.Any(s => !s.Settled && !s.Cleaned) && Unreadable([.. _active.Where(a => a.Path != "")], Full()) is { Count: > 0 } dark)
                report.Notes.Add($"could not be read: {string.Join(", ", dark.Take(5))}{(dark.Count > 5 ? $" and {dark.Count - 5} more" : "")}. Concord cannot tell whether a patch needs something from there");
            if (_slots.Any(s => !s.Settled && !s.Cleaned) && Damaged([.. _active.Where(a => a.Path != "")], null) is { Count: > 0 } hurt)
                report.Notes.Add($"with a damaged record inside: {string.Join(", ", hurt.Take(5))}{(hurt.Count > 5 ? $" and {hurt.Count - 5} more" : "")}. A patch has nothing from that record. An update of that mod may help");
            // a patch whose record is damaged is not in the list above, and neither is one a stopped refresh took out
            foreach (var dir in new[] { XfixWrite.SessionsDir(_ws.StateDir), LinkFix.SessionsDir(_ws.StateDir), PatchRefresh.SessionsDir(_ws.StateDir),
                PluginUpdateApply.SessionsDir(_ws.StateDir), Path.Combine(DarkFace.Dir(_ws), "journal"), RecipeWriter.JournalDir(_ws) })
                report.Notes.AddRange(HalfDone.DamagedIn(dir, _ws.BackupsDir));
            foreach (var x in PatchRefresh.Changes(_ws.StateDir))
                if (Stopped(_ws, x) is { } half) report.Notes.Add($"{half}. Undo brings the patches back ('concord patches undo {x.Id} --apply')");
            // a patch that is right here says nothing about the profile next to it
            foreach (var s in order.Concat(more.Select(m => m.S)).Where(s => s.Row.State == PatchRefresh.Right)) s.Row.OtherProfiles = [.. UsedBy(s.Row.Mod).Select(p => p.Name)];
            report.Notes.AddRange(_darkProfiles.Select(n => $"the profile '{n}' could not be read, so Concord cannot tell whether it uses your patches too"));
            return report;
        }

        /// <summary>Another profile of MO2: the mods that are on in it, its plugins, and where a plugin's file is there.</summary>
        private sealed record OtherProfile(string Name, Profile Itself, HashSet<string> Mods, Lazy<List<string>> Order, Lazy<HashSet<string>> Plugins, Func<string, string?> FileOf);

        /// <summary>The other profiles that have this mod on: the folder is the same for all of them.</summary>
        private List<OtherProfile> UsedBy(string mod)
        {
            if (_others != null) return [.. _others.Where(p => p.Mods.Contains(mod))];
            _others = [];
            foreach (var n in Directory.GetDirectories(_inst.ProfilesDir).Select(d => Path.GetFileName(d)!)
                .Where(n => !n.Equals(_profile.Name, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(_inst.ProfilesDir, n, "modlist.txt"))))
            {
                var p = _inst.Profile(n, _ws.IgnoredMods());
                HashSet<string> mods;
                try { mods = p.ModList().Where(m => m.Enabled).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _darkProfiles.Add(n); continue; }
                var files = new Lazy<Dictionary<string, string>>(() =>
                {
                    // the game's own folder first, then the mods, overwrite last: the later one wins
                    var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var dir in p.EnabledModsLowToHigh().Select(m => Path.Combine(_inst.ModsDir, m)).Prepend(_inst.DataDir).Append(_inst.OverwriteDir))
                        foreach (var f in PluginsIn(dir)) all[Path.GetFileName(f)] = f;
                    return all;
                });
                string? FileOf(string plugin) => files.Value.GetValueOrDefault(plugin);
                var order = new Lazy<List<string>>(() =>
                {
                    var on = VirtualData.ActivePluginsInOrder(p, f => FileOf(f) != null);
                    // Creation Club content that came after this profile was last open: the game loads it, MO2's lists do not have it yet
                    var ignored = p.IgnoredPlugins();
                    on.InsertRange(VirtualData.GameMasters(_inst).Length, VirtualData.ImplicitPlugins(_inst).Where(f => FileOf(f) != null && !ignored.Contains(f) && !on.Contains(f, StringComparer.OrdinalIgnoreCase)));
                    return on;
                });
                _others.Add(new OtherProfile(n, p, mods, order, new(() => order.Value.ToHashSet(StringComparer.OrdinalIgnoreCase)), FileOf));
            }
            return [.. _others.Where(p => p.Mods.Contains(mod))];
        }

        /// <summary>The plugin files in a mod folder, looked up once for all profiles.</summary>
        private string[] PluginsIn(string dir)
        {
            if (_pluginsIn.TryGetValue(dir, out var files)) return files;
            return _pluginsIn[dir] = !Directory.Exists(dir) ? [] : [.. Directory.EnumerateFiles(dir, "*.es?").Where(f => Path.GetExtension(f).ToLowerInvariant() is ".esp" or ".esm" or ".esl")];
        }

        private const string Choose = "One patch cannot fit both profiles. In one of them, untick this patch's mod on the left side of MO2, then check again";

        private static List<string> Masters(string file) => XfixLoadOrder.Build([(Path.GetFileName(file), file)]).Plugins.FirstOrDefault()?.MasterNames.ToList() ?? [];

        /// <summary>The records a plugin file holds, by the plugin that defines them.</summary>
        private static HashSet<(string, uint)> Records(string file, HashSet<uint>? sigs = null) => PatchRefresh.Held(file, NameIn(file), sigs);

        private static Func<uint, (string, uint)> NameIn(string file)
        {
            var masters = Masters(file);
            return id => ((id >> 24 < masters.Count ? masters[(int)(id >> 24)] : Path.GetFileName(file)).ToLowerInvariant(), id & 0xFFFFFF);
        }

        /// <summary>A plugin that is on in only one of the two profiles, is another file there or loads in another order there,
        /// and changes a record of the patch, old or new: the patch holds its values or not, and one file cannot do both. A
        /// plugin is often no master of the patch that has its values.</summary>
        private string? Differs(PatchSlot s, OtherProfile p, Dictionary<string, bool?> seen)
        {
            var held = Held(s);
            var here = _active.Where(a => a.Path != "").DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(a => a.Name, a => a.Path, StringComparer.OrdinalIgnoreCase);
            var order = _active.Select(a => a.Name).ToList();
            var there = p.Order.Value.Where(n => !Other(n, p.Order.Value)).ToList();
            foreach (var n in there)
            {
                if (p.FileOf(n) is not { } file)
                {
                    if (VirtualData.GameMasters(_inst).Contains(n, StringComparer.OrdinalIgnoreCase)) continue;
                    return $"there {n} is on, but no mod has the file. Open that profile in MO2 once, so that MO2 tidies its list, or install the mod again. Then check once more";
                }
                var one = here.GetValueOrDefault(n);
                if (one != null && (one.Equals(file, StringComparison.OrdinalIgnoreCase) || Hash(one) is { } a && a == Hash(file))) continue;
                if (Touches(file) is not { } same) return $"{n} could not be read there. {ReadAgain}";
                if (one == null && same) return $"{n} is on in only one of the two profiles. That plugin changes the same things as this patch. {Choose}";
                if (one != null && (same || Touches(one) != false) && !SameValues(one, file)) return $"{n} is another file there, from another mod. That plugin changes the same things as this patch. {Choose}";
            }
            foreach (var (n, file) in here.Where(a => !p.Plugins.Value.Contains(a.Key) && !Other(a.Key, order)))
                if (Touches(file) != false) return $"{n} is on in only one of the two profiles. That plugin changes the same things as this patch. {Choose}";
            // the same plugins in another order: another one of them wins there
            var (off, offThere) = (order.Where(n => Other(n, order)).ToHashSet(StringComparer.OrdinalIgnoreCase), there.ToHashSet(StringComparer.OrdinalIgnoreCase));
            bool InBoth(string n) => here.ContainsKey(n) && offThere.Contains(n) && !off.Contains(n);
            var (mine, theirs) = (order.Where(InBoth).ToList(), there.Where(InBoth).ToList());
            if (mine.SequenceEqual(theirs, StringComparer.OrdinalIgnoreCase)) return null;
            mine = [.. mine.Where(n => Touches(here[n]) != false)];
            theirs = [.. theirs.Where(n => Touches(here[n]) != false)];
            var i = mine.Zip(theirs).ToList().FindIndex(x => !x.First.Equals(x.Second, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? null : $"{mine[i]} and {theirs[i]} load in another order there. Both change the same things as this patch, and the last one counts. {Choose}";

            // null: it cannot be read. The headers are enough, and a damaged record has one too
            bool? Touches(string file)
            {
                if (seen.TryGetValue(file, out var known)) return known;
                var (name, same) = (NameIn(file), false);
                return seen[file] = EspRecords.Headers(file, (_, _, id) => same |= held.Contains(name(id))) ? same : null;
            }

            // two versions of a plugin that say the same about everything this patch holds
            bool SameValues(string a, string b)
            {
                Dictionary<(string, uint), string> Of(string file)
                {
                    var (name, all) = (NameIn(file), new Dictionary<(string, uint), string>());
                    EspRecords.Headers(file, (_, _, id) => { if (held.Contains(name(id))) all[name(id)] = "damaged " + file; });
                    EspRecords.Walk(file, _ => true, r => { if (held.Contains(name(r.FormId))) all[name(r.FormId)] = $"{r.Flags & ~EspRecord.FlagCompressed} {XfixWrite.Sha256(r.Body)}"; });
                    return all;
                }
                if (!Masters(a).SequenceEqual(Masters(b), StringComparer.OrdinalIgnoreCase)) return false;
                var (x, y) = (Of(a), Of(b));
                return x.Count == y.Count && x.All(v => y.GetValueOrDefault(v.Key) == v.Value);
            }

            // not what this patch is made from: a tool's output, the patch itself, one of Concord's that loads after it (one
            // before it counts: a fix leaves out what another one changed already)
            bool Other(string n, List<string> all) => XfixCommon.IsGenerated(n) || n.Equals(s.Row.Plugin, StringComparison.OrdinalIgnoreCase) ||
                _slots.Any(y => !y.Cleaned && y.Row.Plugin.Equals(n, StringComparison.OrdinalIgnoreCase)) && At(all, s.Row.Plugin) is >= 0 and var me && At(all, n) > me;

            static int At(List<string> all, string n) => all.FindIndex(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The records of the patch, as it is and as it will be.</summary>
        private static HashSet<(string, uint)> Held(PatchSlot s)
        {
            var held = Records(s.File);
            if (s.Use != null && s.Use != s.File) held.UnionWith(Records(s.Use));
            return held;
        }

        private string? Hash(string file)
        {
            if (!_hash.TryGetValue(file, out var sha)) _hash[file] = sha = Ledger.Sha256(file);
            return sha;
        }

        /// <summary>The folder is the same for every profile that has it on: one that is not needed here may be needed there,
        /// and a new one that needs a plugin the other profile does not have would keep the game from starting there.</summary>
        private void Shared(PatchSlot s)
        {
            if (s.Row.Action == "none") return;
            var others = UsedBy(s.Row.Mod);
            if (_darkProfiles.Count > 0) { Stay(Dark(_darkProfiles[0])); return; }
            if (others.Count == 0) return;
            s.Row.OtherProfiles = [.. others.Select(p => p.Name)];
            if (s.Row.Action == "remove") { Stay($"the profile '{others[0].Name}' uses it too. If neither needs it, turn it off there first"); return; }
            var next = s.Link != null ? s.From : Masters(s.Use!);
            var gone = s.Link != null ? [] : Masters(s.File).Where(m => !next.Contains(m, StringComparer.OrdinalIgnoreCase) && !_active.Any(a => a.Name.Equals(m, StringComparison.OrdinalIgnoreCase))).ToList();
            var seen = new Dictionary<string, bool?>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var p in others) if (Unfit(p) is { } why) { Stay($"the profile '{p.Name}' uses this patch too, and {why}"); return; } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Stay(Dark(string.Join("' or '", others.Select(p => p.Name)))); return; }
            Both(s.Row, others);

            string? Unfit(OtherProfile p) =>
                next.FirstOrDefault(m => !p.Plugins.Value.Contains(m)) is { } lacks ? $"the new one needs {lacks}, which is not on there. {Choose}" :
                gone.FirstOrDefault(p.Plugins.Value.Contains) is { } keeps ? $"still has {keeps}, which the new one leaves out. {Choose}" : Differs(s, p, seen);

            void Stay(string why) => (s.Row.Action, s.Use, s.Row.Blocked) = ("none", s.File, why);
        }

        private static string Dark(string profile) => $"not everything in the profile '{profile}' could be read, and it may use this patch too. Close other programs that may have its files open, then check again";

        private static void Both(PatchRow row, List<OtherProfile> others) => row.Notes.Add(
            $"{(others.Count == 1 ? "the profile" : "the profiles")} {string.Join(", ", others.Select(p => $"'{p.Name}'"))} {(others.Count == 1 ? "uses" : "use")} it too and {(others.Count == 1 ? "gets" : "get")} the new one. " +
            "One patch fits all of them only while they have the same mods in the same order: check your patches there too");

        /// <summary>Planning takes a while: a file put into the folder meanwhile would go into the backups with the old patch.</summary>
        private static void AsChecked(PatchSlot s)
        {
            if (FilesOf(s.ModDir).Except(s.Files, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } added)
                throw new InvalidOperationException($"{added} was put into its folder during the check");
        }

        private static List<string> FilesOf(string dir) => [.. Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f))
            .Where(f => !f.Equals("meta.ini", StringComparison.OrdinalIgnoreCase))];

        // ---- which patches there are ---------------------------------------------------------------------------------------

        private void Find()
        {
            // one that was deleted by hand and made again has two records for one folder: the one whose file is there, then the newest
            static bool Written(string dir, string plugin, string? sha) => File.Exists(Path.Combine(dir, plugin)) && string.Equals(Ledger.Sha256(Path.Combine(dir, plugin)), sha, StringComparison.OrdinalIgnoreCase);
            foreach (var x in XfixWrite.Changes(_ws.StateDir).Where(x => x.Outcome == null).OrderBy(x => !Written(x.ModDir, x.Plugin, x.Sha)).DistinctBy(x => x.ModDir, StringComparer.OrdinalIgnoreCase))
            {
                if (Renamed(x.ModDir, x.Plugin) is { } now) { OtherName(Slot(KindOf(x), x.Id, x.Title, now, x.Plugin, x.Sha), x.ModDir); continue; }
                var s = Slot(KindOf(x), x.Id, x.Title, x.ModDir, x.Plugin, x.Sha);
                s.Xfix = x;
                if (Theirs(s, XfixWrite.HalfDone(x), $"press Undo beside it, {x.Port switch { ClashPatch.Port => "on the card Record clashes", LandBack.Port => "on the card Put lost land back", _ => "on the page Maintenance" }} ('concord xfix undo {x.Id} --apply')")) continue;
                if (x.Port == ClashPatch.Port && ClashPatch.InPlace(_ws.StateDir)?.Id != x.Id) Leave(s, PatchRefresh.Unchecked, "an older copy of \"Put mine back\"; only the newest one is checked");
                else if (x.Port == LandBack.Port && LandBack.InPlace(_ws.StateDir)?.Id != x.Id) Leave(s, PatchRefresh.Unchecked, "an older copy of the lost land patch; only the newest one is in use");
                else if (x.Port == LandBack.Port)
                {
                    Leave(s, PatchRefresh.Unchecked, "it holds ground, and this page does not check ground");
                    s.Row.Notes.Add("did you update, add or remove a mod that changes the ground, or renew \"Put mine back\"? Then open the card Put lost land back, press Look again and write the patch once more ('concord land look --yes')");
                }
                else if (x.Port != ClashPatch.Port && !XfixWrite.Titles.ContainsKey(x.Port)) Leave(s, PatchRefresh.Unchecked, "this Concord does not know how to make it again");
            }
            foreach (var x in LinkFix.Changes(_ws.StateDir).Where(x => x.Outcome == null && !LinkFix.NotWritten(x)).OrderBy(x => !Written(x.ModDir, x.Plugin, x.Sha)).DistinctBy(x => x.ModDir, StringComparer.OrdinalIgnoreCase))
            {
                if (Renamed(x.ModDir, x.Plugin) is { } now) { OtherName(Slot("link", x.Id, "Broken links taken out", now, x.Plugin, x.Sha), x.ModDir); continue; }
                var s = Slot("link", x.Id, "Broken links taken out", x.ModDir, x.Plugin, x.Sha);
                s.Link = x;
                if (Theirs(s, LinkFix.HalfDone(x), $"press Undo beside it, on the page Fix it ('concord fixit undo {x.Id} --apply')")) continue;
                if (x.FormIds.Count == 0) Leave(s, PatchRefresh.Unchecked, "an older Concord did not note which records it repaired");
            }
            foreach (var x in ItmClean.Check(_profile))
            {
                var s = Slot("itm", x.Plugin, $"Cleaned copy of {x.Plugin}", Path.Combine(_inst.ModsDir, x.ModFolder), x.Plugin, x.Manifest?.CleanedSha256);
                s.Itm = x;
                if (x.Manifest != null && !x.ModFolder.Equals(ItmClean.FolderName(x.Plugin), StringComparison.OrdinalIgnoreCase)) OtherName(s, ItmClean.FolderName(x.Plugin));
                else if (x.Manifest == null) Leave(s, PatchRefresh.Unchecked, $"its {ItmClean.ManifestName} is gone, so Concord cannot tell what it was made from");
                else Theirs(s, null, "");
            }
            // a cleaned copy is known by its folder's name; under a free name only the note in it tells
            var known = _slots.Select(s => s.ModDir).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var d in Directory.Exists(_inst.ModsDir) ? Directory.GetDirectories(_inst.ModsDir) : [])
                if (!known.Contains(d) && ItmClean.ReadManifest(d) is { Plugin: { Length: > 0 } plugin } m && File.Exists(Path.Combine(d, plugin)))
                    OtherName(Slot("itm", plugin, $"Cleaned copy of {plugin}", d, plugin, m.CleanedSha256), ItmClean.FolderName(plugin));
            _slots.RemoveAll(s => !Directory.Exists(s.ModDir));
            foreach (var s in _slots.Where(s => !s.Settled && !s.Cleaned && s.At == int.MaxValue))
                if (UsedBy(s.Row.Mod) is [var other, ..]) Leave(s, PatchRefresh.Unchecked, $"it is not in use in this profile, but the profile '{other.Name}' uses it, so Concord leaves it alone. Check it there");
        }

        /// <summary>Where a patch is whose folder is gone: the folder that has its plugin now, if no other patch of Concord's is there.</summary>
        private string? Renamed(string modDir, string plugin)
        {
            if (Directory.Exists(modDir) || !Directory.Exists(_inst.ModsDir) || Workspace.Elsewhere(_ws.StateDir, modDir) != null) return null;
            _own ??= [.. XfixWrite.Changes(_ws.StateDir).Where(x => x.Outcome == null).Select(x => x.ModDir), .. LinkFix.Changes(_ws.StateDir).Where(x => x.Outcome == null).Select(x => x.ModDir)];
            return Directory.GetDirectories(_inst.ModsDir).FirstOrDefault(d => File.Exists(Path.Combine(d, plugin)) &&
                !_own.Contains(d, StringComparer.OrdinalIgnoreCase) && _slots.All(s => !s.ModDir.Equals(d, StringComparison.OrdinalIgnoreCase)));
        }

        private static void OtherName(PatchSlot s, string was)
        {
            Leave(s, PatchRefresh.Unchecked, "its mod folder has another name than the one Concord gave it, so Concord leaves it alone");
            s.Row.Blocked = $"name it '{Path.GetFileName(was)}' in MO2 again, then check once more";
        }

        private static string KindOf(XfixWriteSession x) => x.Port switch { ClashPatch.Port => "clash", LandBack.Port => "land", _ => "xfix" };

        private PatchSlot Slot(string kind, string id, string title, string modDir, string plugin, string? sha)
        {
            var file = Path.Combine(modDir, plugin);
            var at = _active.FindIndex(a => a.Path.Equals(file, StringComparison.OrdinalIgnoreCase));
            var s = new PatchSlot
            {
                ModDir = modDir, File = file, Use = file, At = at < 0 ? int.MaxValue : at,
                Row = new PatchRow { Id = id, Kind = kind, Title = title, Mod = Path.GetFileName(modDir), Plugin = plugin, OldSha = sha ?? "", Enabled = at >= 0 },
            };
            if (at < 0) s.Row.Notes.Add("it is not in use: its mod or its plugin is off in MO2, or another mod has a plugin of the same name");
            _slots.Add(s);
            return s;
        }

        private static void Leave(PatchSlot s, string state, string why, string? next = null)
        {
            (s.Row.State, s.Row.Why, s.Row.Blocked, s.Row.Action, s.Settled) = (state, why, next, "none", true);
        }

        private const string Again = "If you want Concord's own patch again, remove this mod in MO2 and make the patch once more on the page where you made it";

        /// <summary>The checks before any planning: a patch that is not as Concord wrote it is the player's now.</summary>
        private bool Theirs(PatchSlot s, string? half, string undo)
        {
            if (!Directory.Exists(s.ModDir)) { s.Settled = true; return true; }
            if (Workspace.Elsewhere(_ws.StateDir, s.ModDir) is { } far) Leave(s, PatchRefresh.Unchecked, far);
            else if (half != null) { Leave(s, PatchRefresh.Unchecked, half); s.Row.Blocked = "take it out first: " + undo; }
            else if (!File.Exists(s.File)) Leave(s, PatchRefresh.ChangedByYou, $"{s.Row.Plugin} is not in the folder any more. Concord leaves it alone", Again);
            else if (s.Row.OldSha == "") Leave(s, PatchRefresh.Unchecked, "an older Concord did not note which file it wrote, so Concord cannot tell whether you changed it");
            else if (Ledger.Sha256(s.File) is not { } sha) Leave(s, PatchRefresh.Unchecked, $"{s.Row.Plugin} could not be read just now. Another program may have it open");
            else if (!string.Equals(sha, s.Row.OldSha, StringComparison.OrdinalIgnoreCase))
                Leave(s, PatchRefresh.ChangedByYou, $"{s.Row.Plugin} is not the file Concord wrote. You or another tool changed it, so Concord leaves it alone", "to keep your changes, do nothing. " + Again);
            else
            {
                s.Files = FilesOf(s.ModDir);
                var more = s.Files.Where(f => !f.Equals(s.Row.Plugin, StringComparison.OrdinalIgnoreCase) && !f.Equals(ItmClean.ManifestName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (more.Count > 0 && s.Row.Kind != "link") Leave(s, PatchRefresh.ChangedByYou, $"there are files in the folder that Concord did not write ({string.Join(", ", more.Take(3))}), so Concord leaves it alone",
                    "move those files into a mod of your own; then Refresh looks after this patch again");
                // houseCARL may keep files of its own beside its patch
                else if (more.Count > 0) s.Row.Notes.Add($"the folder has other files too ({string.Join(", ", more.Take(3))}); they go along into the backups when the patch is refreshed");
            }
            return s.Settled;
        }

        // ---- the list a patch is planned on --------------------------------------------------------------------------------

        /// <summary>The active plugins without this patch and without Concord's patches behind it. The ones before it are there
        /// as they will be after the refresh.</summary>
        private List<ClashIndex.Active> Input(PatchSlot me)
        {
            var list = new List<ClashIndex.Active>();
            for (var i = 0; i < _active.Count; i++)
            {
                var a = _active[i];
                var s = _slots.FirstOrDefault(x => x.At == i);
                if (s == me || s != null && !s.Cleaned && i > me.At || a.Path == "") continue;
                if (s == null) { if (AfterRefresh(a, i) is { } then) list.Add(then); }
                else if (s.Use != null) list.Add(s.Use == a.Path ? a : a with { Path = s.Use });
            }
            return list;
        }

        private XfixLoadOrder Order(List<ClashIndex.Active> input)
        {
            var lo = XfixLoadOrder.Build(input.Select(a => (a.Name, a.Path)), VirtualData.TakesLight(_profile));
            (lo.Data, lo.Language) = (_v, GameLanguage(_profile.Path, _inst));
            return lo;
        }

        /// <summary>The plugins that cannot be read: with one of them missing from the plan, "nothing to patch" proves nothing.</summary>
        private List<string> Unreadable(List<ClashIndex.Active> input, XfixLoadOrder lo)
        {
            if (_broken == null)
            {
                _broken = [];
                Full().Walk(_ => false, (_, _) => { }, _broken.Add);
            }
            return [.. input.Where(a => lo.IndexOf(a.Name) < 0 || _broken.Contains(a.Name, StringComparer.OrdinalIgnoreCase)).Select(a => a.Name)];
        }

        /// <summary>The whole load order as it is now.</summary>
        private XfixLoadOrder Full() => _full ??= Order([.. _active.Where(a => a.Path != "")]);

        /// <summary>The plugins that are on and have no file. The game's own five are always put into the order, listed or not:
        /// one of them counts only when it is needed.</summary>
        private List<string> Gone(List<string> needed) =>
            [.. _active.Where(a => a.Path == "" && (!VirtualData.GameMasters(_inst).Contains(a.Name, StringComparer.OrdinalIgnoreCase) || needed.Contains(a.Name, StringComparer.OrdinalIgnoreCase))).Select(a => a.Name)];

        /// <summary>A plugin is on, but its file is not there: a patch made without it could be a smaller one. Any plugin counts:
        /// the patch does not name every one whose values it has.</summary>
        private bool Missing(PatchSlot s)
        {
            var gone = Gone(Masters(s.File));
            if (gone.Count == 0) return false;
            Leave(s, PatchRefresh.Unchecked, $"{string.Join(", ", gone.Take(3))}{(gone.Count > 3 ? $" and {gone.Count - 3} more" : "")} {(gone.Count == 1 ? "is" : "are")} on in your plugin list, but no mod has the file. This patch may need what was in it",
                "if you removed that mod, open MO2 once so that it tidies its plugin list. If not, install the mod again. Then check once more");
            return true;
        }

        /// <summary>Not every plugin could be looked at: what comes out of such a list, less or nothing, is not to be trusted.</summary>
        private bool NotWhole(PatchSlot s, List<ClashIndex.Active> input, XfixLoadOrder lo)
        {
            if (Missing(s)) return true;
            var broken = Unreadable(input, lo);
            if (broken.Count > 0)
            {
                Leave(s, PatchRefresh.Unchecked, $"{string.Join(", ", broken.Take(3))} could not be read, so Concord cannot tell what this patch should hold now", ReadAgain);
                return true;
            }
            var hurt = Damaged(input, Records(s.File));
            if (hurt.Count == 0) return false;
            Leave(s, PatchRefresh.Unchecked, $"a record in {string.Join(", ", hurt.Take(3))} is damaged, and this patch changes the same thing. A new patch could leave it out",
                "install that mod again or look for an update of it, then check again. If it stays like this, tell its author, or turn that plugin off in MO2 if you can do without it");
            return true;
        }

        /// <summary>The plugins with a damaged record, of the kinds the patches hold: a writer passes over it without a word.
        /// held: only one of these records counts.</summary>
        private List<string> Damaged(List<ClashIndex.Active> input, HashSet<(string, uint)>? held)
        {
            if (_damaged == null)
            {
                _damaged = new(StringComparer.OrdinalIgnoreCase);
                var kinds = new HashSet<uint>();
                foreach (var s in _slots.Where(s => !s.Cleaned && File.Exists(s.File))) EspRecords.Headers(s.File, (sig, _, _) => kinds.Add(sig));
                foreach (var a in _active.Where(a => a.Path != ""))
                {
                    // want is asked for each record, visit comes only when its data could be unpacked
                    var (open, hurt, whole) = (false, false, new HashSet<uint>());
                    EspRecords.Walk(a.Path, sig =>
                    {
                        hurt |= open;
                        return open = kinds.Contains(sig);
                    }, x => { open = false; whole.Add(x.FormId); });
                    if (!(hurt | open)) continue;
                    var (name, ids) = (NameIn(a.Path), new List<(string, uint)>());
                    // a deleted record has nothing to unpack
                    EspRecords.Headers(a.Path, (sig, flags, id) => { if (kinds.Contains(sig) && (flags & EspRecord.FlagDeleted) == 0 && !whole.Contains(id)) ids.Add(name(id)); });
                    if (ids.Count > 0) _damaged[a.Path] = ids;
                }
            }
            return [.. input.Where(a => _damaged.TryGetValue(a.Path, out var ids) && (held == null || ids.Any(held.Contains))).Select(a => a.Name)];
        }

        private const string ReadAgain = "close other programs that may have the file open, then check again. If it stays like this, install that mod again, or turn that plugin off in MO2 if you can do without it";

        /// <summary>The new patch is another file: written again, unless its writer refuses.</summary>
        private void Changed(PatchSlot s, List<ClashIndex.Active> input, XfixLoadOrder lo, byte[] bytes, XfixWritePreview p)
        {
            if (NotWhole(s, input, lo)) return;
            var row = s.Row;
            row.State = PatchRefresh.SourceChanged;
            row.Why = "something it depends on has changed since it was written: a mod, the mod order, another Concord patch or Concord itself";
            row.Items = [.. p.Items.Take(20)];
            row.Notes.AddRange(p.Notes);
            row.NewSha = p.Sha;
            if (p.Refusal != null) { row.Blocked = p.Refusal; return; }
            row.Action = "rebuild";
            // the patches after it are planned on this file
            var dir = Path.Combine(_staged, p.Sha!);
            Directory.CreateDirectory(dir);
            s.Use = Path.Combine(dir, row.Plugin);
            File.WriteAllBytes(s.Use, bytes);
        }

        /// <summary>Nothing is left to patch: it goes, unless that may only look so.</summary>
        private void Empty(PatchSlot s, List<ClashIndex.Active> input, XfixLoadOrder lo, string why)
        {
            if (NotWhole(s, input, lo)) return;
            (s.Row.State, s.Row.Why, s.Row.Action, s.Use) = (PatchRefresh.NotNeeded, why, "remove", null);
        }

        // ---- xEdit's fixes ----------------------------------------------------------------------------------------------------

        private const string NoneLeft = "Concord cannot make this patch any more: something speaks against every change it would hold";

        private void PlanPort(PatchSlot s)
        {
            var x = s.Xfix!;
            var input = Input(s);
            var lo = Order(input);
            XfixWritePreview? preview = null;
            var made = BuildPort(lo, x.Port, _ => { });
            if (made.Halted != null) { Leave(s, PatchRefresh.Unchecked, made.Halted); return; }
            if (made.Bytes.Length == 0)
            {
                if (made.Skipped > 0)
                {
                    if (NotWhole(s, input, lo)) return;
                    (s.Row.State, s.Row.Why) = (PatchRefresh.SourceChanged, NoneLeft);
                    s.Row.Blocked = "look at it yourself, and turn it off in MO2 if you do not want it";
                    s.Row.Notes.AddRange(made.Notes);
                }
                else Empty(s, input, lo, "the plugins on now have nothing left that this patch would fix");
                Take();
                return;
            }
            if (XfixWrite.Sha256(made.Bytes).Equals(s.Row.OldSha, StringComparison.OrdinalIgnoreCase)) return;
            var overwrite = made.Masters.Where(m => input.Any(a => a.Mod == VirtualData.OverwriteLayer && a.Name.Equals(m, StringComparison.OrdinalIgnoreCase))).ToList();
            preview = XfixWrite.Preview(x.Port, s.Row.Mod, made.Bytes, made.Records, made.Edits, made.Planned, made.Skipped, made.Protected, made.Masters, made.Items, made.Notes,
                overwrite, _o.ContainsKey("allow-overwrite"), DateTime.Now);
            Changed(s, input, lo, made.Bytes, preview);
            Take();

            void Take()
            {
                if (s.Row.Action == "rebuild")
                    s.Write = (step, ledger) => New(step, XfixWrite.Apply(preview!, preview!.Sha!, made.Bytes, _inst.ModsDir, _ws.StateDir, ledger, _at.XfixKept, RunningNow(), made.Verify, _source, DateTime.Now,
                        replaces: x.Id));
                else if (s.Row.Action == "remove")
                    s.Write = (step, ledger) => step.OldKept = XfixWrite.Undo(_ws.StateDir, _at.XfixKept, ledger, x.Id, RunningNow(), _source, DateTime.Now, bringBack: false).Kept;
            }
        }

        private void New(PatchStep step, XfixWriteSession made)
        {
            (step.NewId, step.NewSha, step.NewModDir) = (made.Id, made.Sha, made.ModDir);
            step.OldKept = XfixWrite.Changes(_ws.StateDir).FirstOrDefault(c => c.Id == step.OldId)?.Kept;
        }

        // ---- "Put mine back" -------------------------------------------------------------------------------------------------

        private void PlanClash(PatchSlot s)
        {
            var input = Input(s).Where(a => !ClashPatch.IsOurs(a.Name)).ToList();
            var names = input.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hashes = HashCache.Load(_ws);
            ClashIndex Open() => ClashIndex.Open(_ws, input, hashes, new RunLog { Quiet = true });
            var decisions = ClashDecisions.Load(_ws);
            ClashPatchPlan plan;
            using (var index = Open()) plan = ClashPatch.Build(index, ModGroups.Read(index.Plugins, _groups), decisions, _ => { });

            // an answer whose values are not the ones it was given for is the player's to give again
            var mods = _active.Where(a => a.Path != "").Select(a => a.Mod).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var gone = plan.Skipped.Where(k => k.Changed && !mods.Contains(k.Mod)).ToList();
            var ask = plan.Skipped.Where(k => k.Changed && mods.Contains(k.Mod)).ToList();
            foreach (var m in gone.Select(k => k.Mod).Distinct(StringComparer.OrdinalIgnoreCase)) s.Row.Notes.Add($"{m} is not in your list any more; its values are left out");
            if (ask.Count > 0)
            {
                // a mod that cannot be read has no values: its answers are still good
                if (NotWhole(s, input, Order(input))) return;
                Leave(s, PatchRefresh.AskAgain, $"{ask.Count} of your \"Put mine back\" answers {(ask.Count == 1 ? "was" : "were")} given for other values than the mods have now");
                s.Row.Ask = [.. ask.Take(20).Select(k => $"{k.Mod}, {k.Type} {k.Record}: {k.Why}")];
                s.Row.Blocked = "answer them again under \"Put mine back\"; that writes the patch anew";
                return;
            }
            if (plan.Bytes.Length > 0 && XfixWrite.Sha256(plan.Bytes).Equals(s.Row.OldSha, StringComparison.OrdinalIgnoreCase)) return;
            var overwrite = input.Where(a => a.Mod == VirtualData.OverwriteLayer).Select(a => a.Name);
            var preview = ClashPatch.Preview(plan, _inst.ModsDir, _ws.StateDir, names.Contains, plan.Masters.Intersect(overwrite, StringComparer.OrdinalIgnoreCase), _o.ContainsKey("allow-overwrite"), DateTime.Now);
            if (plan.Bytes.Length > 0) Changed(s, input, Order(input), plan.Bytes, preview.Patch);
            else if (plan.Skipped.Count > gone.Count || !preview.Remove)
            {
                if (NotWhole(s, input, Order(input))) return;
                (s.Row.State, s.Row.Why) = (PatchRefresh.SourceChanged, NoneLeft);
                s.Row.Blocked = plan.Skipped.FirstOrDefault(k => !k.Changed)?.Why ?? preview.Patch.Refusal ?? "nothing could be written";
            }
            else Empty(s, input, Order(input), gone.Count > 0 ? "the mods whose values it puts back are not in your list any more" : "none of your answers needs it any more");

            if (s.Row.Action != "none")
                s.Write = (step, ledger) =>
                {
                    (bool, List<string>) Verify(string path)
                    {
                        using var index = Open();
                        return ClashPatch.Verify(path, index, plan);
                    }
                    if (ClashPatch.Apply(preview, preview, plan.Bytes, _inst.ModsDir, _ws.StateDir, ledger, _at.XfixKept, RunningNow(), Verify, _source, DateTime.Now) is { } made)
                    {
                        New(step, made);
                        Json.Write(ClashPatch.AnswersFile(_ws.StateDir, made.Id), decisions.Items.Where(i => i.Value == ClashDecisions.Mine).Select(i => i.Id).ToList());
                        Json.Write(ClashPatch.NotesFile(_ws.StateDir, made.Id), preview.Patch.Notes);
                    }
                    else step.OldKept = XfixWrite.Changes(_ws.StateDir).FirstOrDefault(c => c.Id == step.OldId)?.Kept;
                };
        }

        // ---- cleaned copies -----------------------------------------------------------------------------------------------------

        private void PlanItm(PatchSlot s)
        {
            if (s.Settled) return;
            if (s.At == int.MaxValue) { Leave(s, PatchRefresh.Unchecked, "it is not in use in this profile. Another profile may use it, so Concord leaves it alone"); return; }
            var (row, plugin) = (s.Row, s.Row.Plugin);
            var flags = s.Itm!.Flags;
            var original = ItmClean.Providers(_profile, plugin).LastOrDefault(p => !p.IsConcord);
            if (original == null)
            {
                (row.State, row.Why) = (PatchRefresh.NotNeeded, "the plugin it was made from is not in your list any more");
                row.Blocked = $"this copy is the only {plugin} your list has. If you do not want it any more, turn it off in MO2";
                return;
            }
            var stale = flags.Intersect(["STALE", "IN BETWEEN", "ORIGINAL GONE"]).Any();
            if (stale)
            {
                (row.State, row.Why) = (PatchRefresh.SourceChanged, $"{plugin} in {original.Label} is not the one it was made from, and the cleaned copy hides it");
                s.Use = original.Path;
            }
            else if (!_o.ContainsKey("run-xedit"))
            {
                row.PluginOnly = true;
                row.Notes.Add($"only {plugin} itself was compared. Whether a change in the plugins it needs matters, only xEdit can tell");
            }
            if (!_xEdit) { if (stale) row.Notes.Add("the refresh preview runs xEdit; until then the patches after it are checked against the uncleaned plugin"); return; }
            if (!stale && !_o.ContainsKey("run-xedit")) return;

            var (cleaner, tool) = ItmCleaner(_inst, _o);
            if (cleaner == null) { Failed("xEdit was not found, and only xEdit can clean it again. Add SSEEdit to the programs in MO2, then check again"); return; }
            Say($"{row.Mod}: xEdit cleans {plugin}");
            var scratch = Path.Combine(_ws.StagingDir, "itm");
            // its masters as they will be after the refresh; when it is written, those are in place
            var plan = ItmClean.Plan(_profile, plugin, scratch, r => cleaner(r with
            {
                Masters = [.. r.Masters.Select(m => (m.Name, _slots.FirstOrDefault(x => x.Itm != null && x.File.Equals(m.Path, StringComparison.OrdinalIgnoreCase))?.Use ?? m.Path))],
            }), tool);
            if (plan.Problems.Count > 0 || plan.CleanedCopy == null || plan.Records == null) { Failed(plan.Problems.FirstOrDefault() ?? "xEdit gave no cleaned copy"); return; }
            var others = UsedBy(row.Mod);
            var other = others.FirstOrDefault()?.Name;
            if (plan.Records.Total == 0)
            {
                if (other != null)
                {
                    (row.State, row.Why) = (PatchRefresh.NotNeeded, $"xEdit finds nothing to clean in {plugin} any more");
                    Stays($"the profile '{other}' uses it too. Turn it off here in MO2 if you do not want it");
                    return;
                }
                (row.State, row.Why, row.Action, s.Use) = (PatchRefresh.NotNeeded, $"xEdit finds nothing to clean in {plugin} any more", "remove", original.Path);
                s.Write = (step, ledger) => step.OldKept = Out(ledger);
                return;
            }
            if (plan.CleanedSha256.Equals(row.OldSha, StringComparison.OrdinalIgnoreCase) && !stale) return;
            row.State = PatchRefresh.SourceChanged;
            if (row.Why == "") row.Why = $"xEdit cleans {plugin} differently now: one of its masters changed";
            if (_darkProfiles.Count > 0) { Stays(Dark(_darkProfiles[0])); return; }
            foreach (var p in others)
            {
                var from = ItmClean.Providers(p.Itself, plugin).LastOrDefault(x => !x.IsConcord);
                // without the plugin the copy is all that profile has: another version of the same mod is what it had before
                if (from == null ? original.Mod.Equals(s.Itm.Manifest!.OriginalMod, StringComparison.OrdinalIgnoreCase) :
                    from.Path.Equals(original.Path, StringComparison.OrdinalIgnoreCase) || Hash(from.Path) is { } a && a == Hash(original.Path)) continue;
                Stays($"the profile '{p.Name}' uses this copy too, and there {plugin} comes from {from?.Label ?? "no mod"}, not from {original.Label}. {Choose}");
                return;
            }
            var needs = Masters(plan.CleanedCopy);
            foreach (var p in others)
                if (needs.FirstOrDefault(m => !p.Plugins.Value.Contains(m)) is { } lacks)
                {
                    Stays($"the profile '{p.Name}' uses this copy too, and the new one needs {lacks}, which is not on there. {Choose}");
                    return;
                }
            (row.Action, row.NewSha, s.Use) = ("rebuild", plan.CleanedSha256, plan.CleanedCopy);
            if (others.Count > 0) { row.OtherProfiles = [.. others.Select(p => p.Name)]; Both(row, others); }
            row.Items = [$"{plan.Records.RemovedCount} record(s) that change nothing go, {plan.Records.UndeletedCount} deleted object(s) come back switched off, so that they cannot crash the game"];
            s.Write = (step, ledger) =>
            {
                step.OldKept = Out(ledger);
                var done = ItmClean.Apply(_profile, plugin, scratch, cleaner, DateTime.Now, tool);
                if (!done.Written || done.ModDir == null) throw new InvalidOperationException(done.Message);
                var copy = Path.Combine(done.ModDir, plugin);
                step.NewSha = Ledger.Sha256(copy) ?? step.NewSha;   // what is there is Concord's, also when it is not what the preview had
                if (!string.Equals(step.NewSha, plan.CleanedSha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("xEdit did not give the same file as in the preview");
                Ledger.Append(ledger, [Ledger.Make("patch", $"ITM cleaned copy of {plugin} in the mod folder '{row.Mod}': {plan.Records.RemovedCount} ITM record(s) removed, " +
                    $"{plan.Records.UndeletedCount} deleted reference(s) restored", DateTime.Now, [copy], [], "ITM records cleaned on a copy (the original is not touched)", _source, null)]);
                (step.NewSha, step.NewModDir) = (plan.CleanedSha256, done.ModDir);
            };

            // the refresh leaves the copy there, so the patches after it are planned on it
            void Stays(string why) => (row.Blocked, s.Use) = (why, s.File);

            // the plugin is the same, but what was asked of xEdit has no answer: that is not "right"
            void Failed(string why)
            {
                if (!stale) (row.State, row.Why, row.PluginOnly) = (PatchRefresh.Unchecked, "xEdit could not check it", true);
                Stays(why);
            }

            string Out(string ledger)
            {
                var to = ItmClean.Undo(_inst, plugin, _at.ItmKept, DateTime.Now);
                Ledger.Append(ledger, [Ledger.Make("revert", $"undo the ITM cleaned copy of {plugin}: its mod folder moved out of MO2's mods into {to}", DateTime.Now, [s.File], [],
                    "its plugin changed or is gone", _source, to)]);
                return to;
            }
        }

        // ---- broken links ---------------------------------------------------------------------------------------------------------

        private string RepointFile(string id) => Path.Combine(_ws.StateDir, "patch-refresh-links", id + ".json");

        /// <summary>houseCARL writes these, so there are no bytes to compare: the links are looked up again in the records the
        /// patch was made from, and the patch's records must be what the edits make of them.</summary>
        private void PlanLink(PatchSlot s)
        {
            var (row, x) = (s.Row, s.Link!);
            if (!row.Enabled) { Leave(s, PatchRefresh.Unchecked, "houseCARL reads only plugins that are on: turn it on in MO2 and check again"); return; }
            if (Missing(s)) return;
            // the list as it is, without this patch and without Concord's own behind it
            var input = new List<ClashIndex.Active>();
            for (var i = 0; i < _active.Count; i++)
                if (i != s.At && _active[i].Path != "" && !(i > s.At && _slots.Any(y => y.At == i && !y.Cleaned))) input.Add(_active[i]);
            var lo = Order(input);
            var ids = new Dictionary<ulong, string>();
            foreach (var id in x.FormIds)
                if (id.Split(':', 2) is [var hex, var plugin] && lo.IndexOf(plugin) is >= 0 and var p && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var n))
                    ids[XfixLoadOrder.Key(p, n & 0xFFFFFF)] = id;
            var winners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sigs = new HashSet<uint>();
            EspRecords.Walk(s.File, null, r => sigs.Add(r.Sig));
            var broken = new List<string>();
            lo.Walk(sigs.Contains, (i, r) => { if (ids.TryGetValue(lo.Resolve(i, r.FormId), out var id)) winners[id] = lo.Plugins[i].Name; }, broken.Add);
            if (broken.Count > 0) { Leave(s, PatchRefresh.Unchecked, $"{string.Join(", ", broken.Take(3))} could not be read", ReadAgain); return; }

            var from = s.From = winners.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var moving = _slots.Where(y => y != s && y.Row.Action != "none" && from.Contains(y.Row.Plugin, StringComparer.OrdinalIgnoreCase)).Concat(MoreMoving.Where(y => from.Contains(y.Row.Plugin, StringComparer.OrdinalIgnoreCase))).Select(y => y.Row.Mod).ToList();
            if (moving.Count > 0)
            {
                Leave(s, PatchRefresh.Unchecked, $"it was made from '{moving[0]}', which this refresh changes");
                s.Row.Blocked = "refresh the others, then check once more";
                return;
            }
            if (winners.Count == 0) { Gone("the records it repaired are not in your list any more"); return; }

            LinkFixPlan plan;
            string? told = null;
            var masters = HcCheck.MastersOf(_ws.StateDir);
            var repoint = Repoints(x);
            try
            {
                _tools ??= LinkFixTools();
                if (_tools.Rows == null || _tools.ReadFrom == null) { Leave(s, PatchRefresh.Unchecked, "your houseCARL is too old for this check", "update houseCARL, then check again"); return; }
                var findings = new List<HcFinding>();
                foreach (var w in from)
                {
                    var rows = _tools.Rows(w);
                    var unread = HcCheck.Unread(rows);
                    findings.AddRange(rows.Where(f => f.Class == "dangling" && f.FormId != null && winners.TryGetValue(f.FormId, out var of) && of.Equals(w, StringComparison.OrdinalIgnoreCase) &&
                                                      HcCheck.NotBroken(f, masters, unread) == null));
                }
                if (findings.Count == 0) { Gone("the links it repaired are not broken any more"); return; }

                var source = Read(winners);
                var mine = Read(winners.Keys.ToDictionary(k => k, _ => row.Plugin, StringComparer.OrdinalIgnoreCase));
                LinkFixPlan Make(IReadOnlyDictionary<string, string> to) => LinkFix.Plan(findings, null, null, to, int.MaxValue, want => new JsonObject
                {
                    ["records"] = new JsonArray([.. want.Where(source.ContainsKey).Select(k => source[k].DeepClone())]),
                }, null, _ => null, DateTime.Now, masters);
                // true: the patch is what the plan makes; null: houseCARL did not read a record whole
                bool? Same(LinkFixPlan p)
                {
                    var done = p.Records.Where(r => r.Skip == null).ToList();
                    if (!done.Select(r => r.FormId).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(x.FormIds)) return false;
                    var all = done.Select(r => mine.TryGetValue(r.FormId, out var b) ? PatchRefresh.SameAfter(Fields(source[r.FormId]), r.Ops, Fields(b)) : null).ToList();
                    return all.Contains(false) ? false : all.Contains(null) ? null : true;
                }

                plan = Make(repoint);
                var same = Same(plan);
                if (same == false && repoint.Count == 0)
                {
                    // links pointed at another record when it was written, by a Concord that did not note them
                    var guess = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var r in plan.Records.Where(r => source.ContainsKey(r.FormId) && mine.ContainsKey(r.FormId)))
                        foreach (var (t, to) in PatchRefresh.PointedElsewhere(Fields(source[r.FormId]), r.Targets, Fields(mine[r.FormId]))) guess.TryAdd(t, to);
                    if (guess.Count > 0)
                    {
                        if (Same(Make(guess)) == true) { Json.Write(RepointFile(x.Id), guess); return; }
                        Leave(s, PatchRefresh.AskAgain, "its records changed, and some of its links seem to point where you told them to");
                        row.Ask = [.. guess.Take(20).Select(g => $"the broken link to {g.Key} now goes to {g.Value}. Did you choose that?")];
                        row.Blocked = $"take it out with Undo on the page Fix it, then make it again with the links you want ('concord fixit undo {x.Id} --apply')";
                        return;
                    }
                }
                if (same == true) return;
                if (same == null) { Leave(s, PatchRefresh.Unchecked, "houseCARL gave only a part of one of its records, so Concord cannot compare it"); return; }
                told = Told(plan);
            }
            catch (Exception e) when (e is InvalidOperationException or TimeoutException or JsonException or IOException)
            {
                Leave(s, PatchRefresh.Unchecked, "houseCARL is needed for this one and did not answer: " + e.Message.Split('\n')[0]);
                return;
            }

            row.State = PatchRefresh.SourceChanged;
            row.Why = "the records it was made from, or the way Concord repairs them, changed since it was written";
            row.Items = [.. plan.Records.Where(r => r.Skip == null).Take(20).Select(r => $"{r.Type} {r.EditorId ?? r.FormId}: {string.Join("; ", r.Ops.Select(q => q.Words).Take(3))}")];
            row.Notes.AddRange(plan.Records.Where(r => r.Skip != null).Take(5).Select(r => $"{r.EditorId ?? r.FormId} is left out: {r.Skip}"));
            row.NewSha = told;
            if (plan.Fixed == 0) { row.Blocked = "none of its records can be repaired by Concord now"; return; }
            // a Concord patch behind it holds a copy of the record: that copy was planned on the old one
            if (Behind() is { } behind) { row.Blocked = behind; return; }
            row.Action = "rebuild";
            s.Use = s.File;
            if (Directory.GetDirectories(_inst.ModsDir).FirstOrDefault(d => !d.Equals(s.ModDir, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d, x.Plugin))) is { } copy)
                row.Notes.Add($"the mod '{Path.GetFileName(copy)}' has a plugin of the same name, so the new patch gets another name and is off in MO2 until you turn it on. To keep the name, take '{Path.GetFileName(copy)}' out first and check again");
            s.Write = (step, ledger) =>
            {
                step.OldKept = LinkFix.Undo(_ws.StateDir, _at.LinkKept, ledger, x.Id, RunningNow(), _source, DateTime.Now).Kept;
                // a new houseCARL: the one that planned has the old patch in its list
                _tools?.Process?.Dispose();
                _tools = null;
                var tools = _tools = LinkFixTools();
                // the name it had: under another one it would be a new mod in MO2, and off
                var keep = Path.GetFileNameWithoutExtension(x.Plugin);
                var name = LinkFix.PatchNameFor(_inst.ModsDir, keep);
                var findings = plan.Records.SelectMany(r => r.Targets.Select(t => new HcFinding("errors", "dangling", r.Plugin, r.FormId, r.EditorId, r.Type, t, null, null, null))).ToList();
                var again = LinkFix.Plan(findings, null, null, repoint, int.MaxValue, tools.Read, ops => tools.DryRun(name, ops), _ => null, DateTime.Now, masters, look: tools.Look);
                if (again.Records.FirstOrDefault(r => r.Skip == null && !string.Equals(r.Winner, winners.GetValueOrDefault(r.FormId), StringComparison.OrdinalIgnoreCase)) is { } other)
                    throw new InvalidOperationException($"houseCARL reads {other.FormId} from {other.Winner}, not from {winners.GetValueOrDefault(other.FormId)}");
                if (LinkFix.AllOps(again).ToJsonString() != LinkFix.AllOps(plan).ToJsonString())
                    throw new InvalidOperationException(again.Records.FirstOrDefault(r => r.Skip != null && plan.Records.Any(q => q.FormId == r.FormId && q.Skip == null))?.Skip ?? "the edits are not the ones previewed");
                var made = LinkFix.Apply(again, _inst.ModsDir, _ws.StateDir, ledger, _at.LinkKept, RunningNow(), tools.Apply,
                    tools.Rows is { } rows ? p => LinkFix.ReadBackLine(rows(p), again, masters) : tools.Check, _source, DateTime.Now, keep, x.Id);
                (step.NewId, step.NewSha, step.NewModDir) = (made.Id, made.Sha, made.ModDir);
                if (repoint.Count > 0) Json.Write(RepointFile(made.Id), repoint);
            };

            string? Behind() => _slots.Where(y => y != s && !y.Cleaned && y.At != int.MaxValue && y.At > s.At && y.Row.Action != "remove").FirstOrDefault(y =>
            {
                // as it will be after the refresh: it may take in the record only now
                var file = y.Use ?? y.File;
                if (!_held.TryGetValue(file, out var held)) held = _held[file] = Records(file);
                return x.FormIds.Any(id => id.Split(':', 2) is [var h, var p] && uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var n) && held.Contains((p.ToLowerInvariant(), n & 0xFFFFFF)));
            }) is { } y ? $"'{y.Row.Mod}' loads after it and holds the same record: take that one out, refresh this one, then make it again" : null;

            void Gone(string why)
            {
                if (Behind() is { } behind) { (row.State, row.Why, row.Blocked) = (PatchRefresh.NotNeeded, why, behind); return; }
                (row.State, row.Why, row.Action, s.Use) = (PatchRefresh.NotNeeded, why, "remove", null);
                s.Write = (step, ledger) => step.OldKept = LinkFix.Undo(_ws.StateDir, _at.LinkKept, ledger, x.Id, RunningNow(), _source, DateTime.Now).Kept;
            }

            // the records as one plugin each has them
            Dictionary<string, JsonNode> Read(Dictionary<string, string> of)
            {
                var all = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in of.GroupBy(k => k.Value, k => k.Key, StringComparer.OrdinalIgnoreCase))
                    foreach (var chunk in g.Chunk(LinkFix.Batch))
                        foreach (var rec in _tools!.ReadFrom!(chunk, g.Key)?["records"]?.AsArray() ?? [])
                            if (rec?["formid"]?.GetValue<string>() is { } id && rec["error"] == null)
                            {
                                var one = rec.DeepClone();
                                one["winner"] = g.Key;
                                all[id] = one;
                            }
                return all;
            }

            string Told(LinkFixPlan p) => XfixWrite.Sha256(Encoding.UTF8.GetBytes(LinkFix.AllOps(p).ToJsonString() + string.Join("|", winners.OrderBy(w => w.Key, StringComparer.OrdinalIgnoreCase).Select(w => w.Key + "=" + w.Value))));
            static JsonArray Fields(JsonNode rec) => rec["fields"]?.AsArray() ?? [];
        }

        /// <summary>Where the player pointed the broken links when the patch was written.</summary>
        private Dictionary<string, string> Repoints(LinkFixSession x)
        {
            Dictionary<string, string>? own = null;
            try { own = File.Exists(RepointFile(x.Id)) ? Json.Read<Dictionary<string, string>>(RepointFile(x.Id)) : null; }
            catch (InvalidDataException) { }
            if (own == null && SavedLinkPlan(_ws) is { } p && p.Records.Where(r => r.Skip == null).Select(r => r.FormId).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(x.FormIds)) own = p.Repoint;
            return new(own ?? [], StringComparer.OrdinalIgnoreCase);
        }

        // ---- the place in the load order --------------------------------------------------------------------------------------------

        private void Early()
        {
            var on = _slots.Where(s => s.At != int.MaxValue && !s.Cleaned && s.Row.Action != "remove").ToList();
            if (on.Count == 0) return;
            var lo = Full();
            var at = on.Select(s => (S: s, I: lo.IndexOf(s.Row.Plugin))).Where(x => x.I >= 0).ToList();
            var broken = new List<string>();
            var after = PatchRefresh.LoadedAfter(lo, [.. at.Select(x => x.I)], at.Select(x => x.I).ToHashSet(), broken);
            foreach (var (s, i) in at)
            {
                var row = s.Row;
                // by name: Masters only knows the ones that load before it
                var late = lo.Plugins[i].MasterNames.Where(m => lo.IndexOf(m) > i).ToList();
                var over = after[i].Where(k => !XfixCommon.IsGenerated(k.Key)).ToList();
                foreach (var g in after[i].Where(k => XfixCommon.IsGenerated(k.Key))) row.Notes.Add($"{g.Key} is made by a tool from your list: run that tool again when this patch changes");
                if (late.Count + over.Count == 0) continue;
                var last = late.Concat(over.Select(k => k.Key)).MaxBy(lo.IndexOf);
                var why = over.Count > 0 ? $"{string.Join(", ", over.Take(3).Select(k => $"{k.Key} changes {k.Value} of its records"))}{(over.Count > 3 ? $" and {over.Count - 3} more plugins do" : "")} after it"
                    : $"{late[0]} loads after it, and it needs that plugin";
                if (row.State == PatchRefresh.Right) (row.State, row.Why, row.Blocked) = (PatchRefresh.TooEarly, why, $"move '{row.Plugin}' below {last} in MO2; Concord does not change your load order");
                else row.Notes.Add($"it also loads too early: {why}. Move '{row.Plugin}' below {last} in MO2");
            }
        }
    }
}
