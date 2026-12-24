using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord health [--json] | plan [--json] [--stale-days N] | fix --id ID [--dry-run] [--json] (ROADMAP 4.2, HealthFixes). plan:
/// every check's note turned into fixes, worst first, each with its command, safety and undo (state\health-plan.json /
/// .md). fix: one fix's steps; its safe step run (a read, a preview, a copy into the workspace); a write is refused with
/// the exact preview and apply commands, the user runs the apply.</summary>
public static partial class Program
{
    private const string HealthUsage = "usage: concord health [--json] | plan [--json] [--my-games DIR] [--stale-days N] | fix --id ID [--dry-run] [--json] [--my-games DIR] [--stale-days N]";

    private static int RunHealthCommand(string[] args, Dictionary<string, string> o)
    {
        var a = Positional(args.Skip(1).ToArray());
        return (a.Count > 0 ? a[0] : "") switch
        {
            "" => RunHealth(o),
            "plan" => RunHealthPlan(OpenWorkspace(o), o),
            "fix" => RunHealthFix(OpenWorkspace(o), a.Count > 1 ? a[1] : o.GetValueOrDefault("id"), o),
            _ => Fail(HealthUsage),
        };
    }

    /// <summary>--stale-days N: a note older than N whole days is stale (default 7). Null with the error when N is no
    /// whole number of 1 or more.</summary>
    internal static TimeSpan? StaleDays(Dictionary<string, string> o, out string? error)
    {
        error = null;
        if (!o.TryGetValue("stale-days", out var v)) return null;
        if (int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0)
            return TimeSpan.FromDays(n);
        error = $"--stale-days '{(v == "true" ? "" : v)}': a whole number of days, 1 or more (default {(int)HealthFixes.DefaultStale.TotalDays})";
        return null;
    }

    /// <summary>The plan from the notes, with the ITM copies checked against the profile now when MO2's instance opens.</summary>
    private static HealthActionPlan BuildHealthPlan(Workspace ws, Dictionary<string, string> o, TimeSpan? staleAfter)
    {
        IReadOnlyList<ItmClean.Status>? itm = null;
        int? faces = null;
        try
        {
            var profile = ws.OpenProfile(new Instance(ws.Config.Instance));
            itm = ItmClean.Check(profile);
            if (DarkFace.LoadRows(ws) is { } rows)
            {
                var v = VirtualData.Build(profile, new RunLog { Quiet = true });
                faces = DarkFace.Analyze(rows.Rows, v, VirtualData.ActivePluginsInOrder(profile, v), rows.Source, rows.Taken, rows.Complete, DarkFace.DefaultModName).Fixable;
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException) { }
        return HealthFixes.Build(ws, DateTime.Now, new HealthFixOptions(StaleAfter: staleAfter, MyGames: o.GetValueOrDefault("my-games"), Itm: itm, FixableFaces: faces));
    }

    private static int RunHealthPlan(Workspace ws, Dictionary<string, string> o)
    {
        var stale = StaleDays(o, out var bad);
        if (bad != null) return Fail(bad);
        var plan = BuildHealthPlan(ws, o, stale);
        var md = Path.ChangeExtension(HealthFixes.FileFor(ws), ".md");
        Json.Write(HealthFixes.FileFor(ws), plan);
        AtomicFile.WriteAllText(md, HealthFixes.Render(plan));
        if (o.ContainsKey("json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(plan, Json.Options)); return 0; }
        Console.Write(HealthFixes.Render(plan));
        Console.WriteLine($"-> {md}");
        return 0;
    }

    private static int RunHealthFix(Workspace ws, string? id, Dictionary<string, string> o)
    {
        if (string.IsNullOrWhiteSpace(id) || id == "true") return Fail(HealthUsage + "  ('concord health plan' lists the ids)");
        var stale = StaleDays(o, out var bad);
        if (bad != null) return Fail(bad);
        var plan = BuildHealthPlan(ws, o, stale);
        var wantsWrite = o.ContainsKey("apply") || o.ContainsKey("yes");
        var json = o.ContainsKey("json");
        // the safe step's own output goes with --json into stderr, so the JSON answer stays one object on stdout
        int Run(string[] args)
        {
            if (!json) return Dispatch([.. args, "--workspace", ws.Root]);
            var outer = Console.Out;
            Console.SetOut(Console.Error);
            try { return Dispatch([.. args, "--workspace", ws.Root]); }
            finally { Console.SetOut(outer); }
        }
        var r = HealthFixes.Fix(plan, id, o.ContainsKey("dry-run"), wantsWrite, Run);
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r, Json.Options));
            return r.Exit;
        }
        if (r.Outcome is "refused" or "unknown") Console.Error.WriteLine(r.Say);
        else Console.WriteLine(r.Say);
        foreach (var s in r.Steps) Console.WriteLine($"  - {s}");
        if (r.ApplyCommand != null && r.Outcome != "refused") Console.WriteLine($"  write (yours to run, after the preview): {r.ApplyCommand}");
        return r.Exit;
    }
}
