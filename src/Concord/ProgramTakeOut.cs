using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord takeout: what needs a mod and what it leaves in a save, before it is switched off.</summary>
public static partial class Program
{
    /// <summary>concord takeout MOD [--save NAME | --no-save] [--my-games DIR] [--json]. Reads the list and one save (the
    /// newest without --save); writes only state\takeout\MOD.json and .md. The switch itself is "mo2 set".</summary>
    private static int RunTakeOut(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count == 0 && o.TryGetValue("mod", out var named)) a = [named];
        if (a.Count != 1) return Fail("name one mod: concord takeout MOD [--save NAME] [--json]  (a name with spaces in quotes; one that begins with -- as --mod=\"--NAME\")");
        var profile = ws.OpenProfile(new Instance(ws.Config.Instance));
        string? save = null, noSave = null;
        if (!o.ContainsKey("no-save"))
        {
            var folder = CoSave.SavesFolder(profile, o.GetValueOrDefault("my-games"));
            if (o.TryGetValue("save", out var n) && n.Length > 0)
            {
                var p = File.Exists(n) ? n : Path.Combine(folder, n.EndsWith(".ess", StringComparison.OrdinalIgnoreCase) ? n : n + ".ess");
                if (!File.Exists(p)) return Fail($"no save '{n}' in {folder}");
                save = Path.ChangeExtension(p, ".ess");
            }
            else
            {
                save = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("*.ess").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName : null;
                if (save == null) noSave = $"a save: there is none (.ess) in {folder}";
            }
        }
        TakeOutReport r;
        try { r = TakeOut.Build(profile, a[0], save, Path.Combine(ws.StateDir, "scripts.jsonl")); }
        catch (InvalidOperationException e) { return Fail(e.Message + Alike(profile, a[0])); }
        if (noSave != null) r.NotRead.Add(noSave);

        var dir = Path.Combine(ws.StateDir, "takeout");
        var file = Path.Combine(dir, Core.Update.Baselines.SafeName(r.Mod) + ".json");
        var md = Path.ChangeExtension(file, null) + ".md";
        // not kept is an error at the end too: the window draws the file, and must not draw an older one
        var kept = Kept(file, () => { AtomicFile.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(r, Json.Options)); AtomicFile.WriteAllText(md, r.Render()); });
        if (o.ContainsKey("json"))
        {
            var canClean = ReSaver.Find(o.GetValueOrDefault("resaver"), ws.Config.Instance) != null;
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { mod = r.Mod, enabled = r.Enabled, answer = r.Answer, answer_line = r.AnswerLine, blockers = r.Blockers,
                save = r.Save?.File, made_without = r.Save?.MadeWithout, not_read = r.NotRead.Count, can_clean = canClean, file = kept ? file : null }, Json.Options));
            return kept ? 0 : 1;
        }
        Console.WriteLine($"{r.Mod}: {r.AnswerLine}");
        foreach (var b in r.Blockers) Console.WriteLine("  " + b);
        if (r.Leans.Count > 0) Console.WriteLine($"  mods that lean on it: {r.Leans.Select(x => x.Mod).Distinct(StringComparer.OrdinalIgnoreCase).Count()}");
        if (r.LinesTotal > 0) Console.WriteLine($"  lines of other mods' settings files that name it: {r.LinesTotal}");
        if (r.Save is { Opened: true } s)
        {
            Console.WriteLine($"  in {s.File}: its scripts {s.Scripts.Count} (calls in the middle {s.Scripts.Sum(x => x.Running + x.Waiting + x.Paused)}), " +
                $"quests {s.Quests.Sum(x => x.Count)}, items {s.Items.Sum(x => x.Count)}, other changed records {s.Changed.Sum(x => x.Count)}, SKSE blocks {s.Blocks.Count}");
            if (s.Plugins.Count > 0) Console.WriteLine($"  it was made with {string.Join(", ", s.Plugins)}. {TakeOut.ContentMissing}");
            // ReSaver++ removes only what has lost its mod
            if (s.MadeWithout == "yes" && s.Found) Console.WriteLine("  this save was made without the mod's plugins. " + (r.Enabled ? "To have the rest removed from a copy, turn the mod off first, then look again."
                : $"A cleaned copy: concord saves clean \"{Path.GetFileNameWithoutExtension(s.File)}\" --yes"));
        }
        foreach (var x in r.NotRead.Take(5)) Console.WriteLine("  not read: " + x);
        if (r.NotRead.Count > 5) Console.WriteLine($"  not read: {r.NotRead.Count - 5} more");
        if (r.Enabled) Console.WriteLine($"  nothing was changed. The switch: concord mo2 set --mod \"{r.Mod}\" --off --with-plugins  (a preview; --apply does it)");
        if (kept) Console.WriteLine($"-> {md}");
        return kept ? 0 : 1;
    }

    /// <summary>Up to three mods whose name holds what was typed.</summary>
    private static string Alike(Profile profile, string typed)
    {
        var l = profile.ModList().Where(m => !m.Separator && !m.Unmanaged && m.Name.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase)
            && !m.Name.Equals(typed.Trim(), StringComparison.OrdinalIgnoreCase)).Take(3).Select(m => $"\"{m.Name}\"").ToList();
        return l.Count > 0 ? $". Did you mean {string.Join(", ", l)}?" : "";
    }
}
