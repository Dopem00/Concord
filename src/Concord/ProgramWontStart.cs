using Concord.Core.Formats;
using Concord.Core.Mo2;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.PatchFind;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord wontstart: why Skyrim does not open, one answer first; and wontstart off, the plugins with a fault
/// turned off together with all that needs them, as one step with one undo.</summary>
public static partial class Program
{
    internal static int RunWontStart(Workspace ws, List<string> pos, Dictionary<string, string> o)
    {
        const string usage = "usage: concord wontstart [--json] [--my-games DIR]  |  concord wontstart off --plugin NAME | --needs MASTER [--json] [--apply --sha CODE]";
        try
        {
            return pos switch
            {
                [] => RunWontStartCheck(ws, o),
                ["off"] => RunWontStartOff(ws, o, Mo2WriteGuard.Running(), DateTime.Now),
                _ => Fail(usage),
            };
        }
        catch (InvalidOperationException e) { return Fail(e.Message); }
    }

    private static WontStartInput StartInput(Workspace ws, Dictionary<string, string> o) => new()
    {
        MyGames = MyGames(o, new Instance(ws.Config.Instance)),
        Marks = SinceGood.ReadMarks(SinceGood.MarksFile(ws.Root)),
        CatalogDir = NexusCatalogLocation.Resolve(),
    };

    private static int RunWontStartCheck(Workspace ws, Dictionary<string, string> o)
    {
        var r = WontStart.Run(new Instance(ws.Config.Instance).Profile(ws.Config.Profile), StartInput(ws, o));
        var json = System.Text.Json.JsonSerializer.Serialize(r, Json.Options);
        var file = Path.Combine(ws.StateDir, "wontstart.json");
        var md = Path.Combine(ws.StateDir, "wontstart.md");
        // not kept is an error at the end too: the window draws the file, and must not draw an older one
        var kept = Kept(file, () => { AtomicFile.WriteAllText(file, json); AtomicFile.WriteAllText(md, WontStart.Render(r)); });
        if (o.ContainsKey("json")) { Console.WriteLine(json); return kept ? 0 : 1; }
        Console.WriteLine(r.Answer);
        foreach (var f in r.Findings.Take(10))
        {
            Console.WriteLine($"  {f.Severity}: {f.Title}{(f.Mod != null ? $" (mod: {f.Mod})" : "")}");
            Console.WriteLine($"    {f.What}");
            Console.WriteLine($"    What to do: {f.Do}");
            foreach (var x in f.Fixes) Console.WriteLine($"    {x.Label}: concord {WontStart.Line(x.Command)}");
        }
        if (r.Findings.Count > 10) Console.WriteLine($"  and {r.Findings.Count - 10} more, in the file below");
        if (r.Stops + r.May == 0) foreach (var l in r.Logs) Console.WriteLine($"  {l.Name}: {l.Path}{(l.There ? "" : " (not there)")}");
        if (kept) Console.WriteLine($"-> {md}");
        return kept ? 0 : 1;
    }

    internal static int RunWontStartOff(Workspace ws, Dictionary<string, string> o, ISet<string> running, DateTime now)
    {
        string? plugin = o.GetValueOrDefault("plugin"), needs = o.GetValueOrDefault("needs");
        if ((plugin == null) == (needs == null) || (plugin ?? needs) == "true") return Fail("say one of the two: --plugin NAME, or --needs MASTER (all that needs that file)");
        var profileDir = Mo2ProfileDir(ws, o);
        var masters = MastersOfList(new Instance(ws.Config.Instance), profileDir);
        Mo2EditPlan plan;
        if (plugin != null) plan = Mo2Edit.PlanPluginsOff(profileDir, [plugin], null, masters);
        else
        {
            var users = Mo2Change.ReadPlugins(Path.Combine(profileDir, "plugins.txt")).Where(p => p.On).Select(p => p.Name)
                .Where(p => masters(p)?.Contains(needs!, StringComparer.OrdinalIgnoreCase) == true).ToList();
            if (users.Count == 0) return Fail($"no ticked plugin needs \"{needs}\", so there is nothing to turn off");
            plan = Mo2Edit.PlanPluginsOff(profileDir, users, $"{(users.Count == 1 ? $"\"{users[0]}\" needs" : $"{users.Count} of them need")} {needs}.", masters);
        }
        var token = Mo2Edit.Token(plan);
        var md = Path.Combine(ws.StateDir, "wontstart-off.md");
        var again = $"concord wontstart off {(plugin != null ? "--plugin" : "--needs")} \"{plugin ?? needs}\" --apply --sha {token}";
        if (!o.ContainsKey("apply"))
        {
            var kept = Kept(md, () => AtomicFile.WriteAllText(md, Mo2Edit.Render(plan, false, null)));
            if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = false, sha = token, plan }, Json.Options)); return 0; }
            Console.WriteLine("Preview: nothing has changed yet.");
            foreach (var l in plan.Lines) Console.WriteLine("  " + l);
            foreach (var w in plan.Warnings) Console.WriteLine("  Note: " + w);
            Console.WriteLine($"  run it with MO2 and the game closed: {again}");
            if (kept) Console.WriteLine($"-> {md}");
            return 0;
        }
        if (o.GetValueOrDefault("sha") is not { Length: > 0 } sha || sha == "true") return Fail("look at the preview first: the same command without --apply. It gives the code for --sha");
        if (!sha.Equals(token, StringComparison.OrdinalIgnoreCase)) return Fail("your plugin list changed since the preview, so nothing was changed. Look at a new preview first");
        var holder = o.GetValueOrDefault("holder") ?? PrivatePack.Setting("mo2_holder") ?? Mo2Change.DefaultHolder;
        var reason = o.GetValueOrDefault("reason") is { } why ? Ledger.Clean(why, 300) : Ledger.Own(plan.Lines[0], 300);
        var s = Mo2Edit.Apply(plan, ws.StateDir, Path.Combine(ws.BackupsDir, "mo2"), Ledger.FileFor(ws.Root), profileDir, Mo2LockFile(ws, o), holder,
            reason, running, o.GetValueOrDefault("source") ?? "user", now);
        Kept(md, () => AtomicFile.WriteAllText(md, Mo2Edit.Render(plan, true, s.Id)), "The change is made. Only its report could not be kept");
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { applied = true, id = s.Id, backup = s.BackupDir, plan }, Json.Options)); return 0; }
        Console.WriteLine($"Done (change {s.Id}):");
        foreach (var l in plan.Lines) Console.WriteLine("  " + l);
        foreach (var w in plan.Warnings) Console.WriteLine("  Note: " + w);
        Console.WriteLine($"  the lists as they were: {s.BackupDir}; ledger entry {Ledger.Read(Ledger.FileFor(ws.Root)).LastOrDefault()?.Id ?? "written"}");
        Console.WriteLine($"  undo: concord mo2 undo {s.Id} --apply");
        return 0;
    }

    /// <summary>A plugin's masters by the copy the game loads: Data, the enabled mods from the lowest priority up, Overwrite.
    /// None for a ticked line with no file (the game does not load it); null = the file, or a folder it may be in, could not be read.</summary>
    private static Func<string, IReadOnlyList<string>?> MastersOfList(Instance inst, string profileDir)
    {
        var where = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var closed = false;
        foreach (var dir in ModsOn(profileDir).Select(m => Path.Combine(inst.ModsDir, m)).Reverse().Prepend(inst.DataDir).Append(inst.OverwriteDir).Where(Directory.Exists))
            try { foreach (var f in Directory.EnumerateFiles(dir).Where(EspHeader.IsPlugin)) where[Path.GetFileName(f)] = f; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { closed = true; }
        var read = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.OrdinalIgnoreCase);
        return p => read.TryGetValue(p, out var m) ? m : read[p] = where.TryGetValue(p, out var file) ? PatchIndex.TryReadMasters(file) : closed ? null : [];
    }
}
