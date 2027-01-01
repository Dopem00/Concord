using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord lightid [--json]: records (and common links) whose ID does not fit a light master, read from the plugin
/// files by Concord itself. Writes state\lightid.json / .md; changes nothing else. 'deps' and 'extract' run it too.</summary>
public static partial class Program
{
    private static LightIdReport RunLightIdCheck(Workspace ws, Instance inst, Profile profile, RunLog log)
    {
        var r = LightId.Check(LightId.Active(profile), m => NexusPage(inst, m), VirtualData.TakesLight(profile));
        Json.Write(LightId.FileFor(ws.StateDir), r);
        AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "lightid.md"), LightId.Render(r));
        log.Info("light IDs: " + LightId.Headline(r));
        return r;
    }

    private static string? NexusPage(Instance inst, string mod)
    {
        var meta = ModMeta.Read(Path.Combine(inst.ModsDir, mod));
        return int.TryParse(meta.ModId, out var id) && id > 0
            ? $"https://www.nexusmods.com/{(string.Equals(meta.GameName, "Skyrim", StringComparison.OrdinalIgnoreCase) ? "skyrim" : "skyrimspecialedition")}/mods/{id}"
            : null;
    }

    private static int RunLightId(Workspace ws, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var log = new RunLog { Quiet = json };
        var inst = new Instance(ws.Config.Instance);
        var profile = OpenProfile(ws, inst, log);
        var r = RunLightIdCheck(ws, inst, profile, new RunLog { Quiet = true });
        if (json) { Console.WriteLine(JsonSerializer.Serialize(r, Json.Options)); return 0; }
        Console.WriteLine($"light IDs: {LightId.Headline(r)}");
        foreach (var row in r.Rows.Where(x => x.Items.Any(i => i.Look)).Take(20))
        {
            var look = row.Items.Where(i => i.Look).ToList();
            Console.WriteLine($"  {row.Plugin}: {look.Count} to look at, {row.Items.Count - look.Count} quiet");
            foreach (var i in look.Take(3)) Console.WriteLine($"    {i.What} ({i.GameId}): {i.Say}");
        }
        if (r.Missing.Count > 0) Console.WriteLine($"  {r.Missing.Count} missing master(s): what points into them was not checked");
        if (r.Errors.Count > 0) Console.WriteLine($"  {r.Errors.Count} file(s) could not be read, first: {r.Errors[0]}");
        Console.WriteLine($"checked {r.Plugins:N0} plugins in {r.Seconds:0.0} s -> {Path.Combine(ws.StateDir, "lightid.md")}");
        return 0;
    }
}
