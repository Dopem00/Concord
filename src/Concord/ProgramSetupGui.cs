using Concord.Core.Mo2;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>The commands the setup steps of Concord Desktop (and console users) run: instances (M1 + M20), the folder check
/// (M21), setup's checklist per mode (M22 + M24), connect (M23) and the feature list the window asks for (capabilities).</summary>
public static partial class Program
{
    /// <summary>What this concord.exe supports, for the window (`capabilities --json`); names are the window's.</summary>
    internal static readonly List<string> Capabilities =
        ["init-no-default", "init-default-if-none", "instances-json", "instances-check", "setup-json", "setup-mode", "connect"];

    private static int RunCapabilities(Dictionary<string, string> o)
    {
        // the setup names (lane A) and the run/card names (ProgramGuiRun.GuiRunCapabilities, lane B): one list
        var all = Capabilities.Concat(GuiRunCapabilities).Concat(FullCapabilities).ToList();
        if (o.ContainsKey("json")) Console.WriteLine(Json.Serialize(new { Capabilities = all }));
        else Console.WriteLine(string.Join("\n", all));
        return 0;
    }

    /// <summary>concord instances [--json] [--picked "A;B"] | instances --check PATH [--json]</summary>
    private static int RunInstances(List<string> a, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var picked = (o.GetValueOrDefault("picked") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (o.ContainsKey("check"))
        {
            if (a.Count != 1) return Fail("usage: concord instances --check PATH [--json] - one folder, or ModOrganizer.exe / .ini from it");
            var found = InstanceHints.Find(picked: picked, program: AppContext.BaseDirectory).Instances;
            var v = FolderCheck.Check(a[0], found.Select(i => i.Path).ToList());
            if (found.FirstOrDefault(i => FolderCheck.Same(i.Path, v.Use ?? v.Path))?.Title is { } title) v = v with { Title = title };
            if (json) Console.WriteLine(Json.Serialize(v));
            else
            {
                Console.WriteLine($"{v.Verdict}: {v.Message}");
                if (v.Use != null) Console.WriteLine($"  use: {v.Use}{(v.UseVerdict is { } uv ? $" ({uv})" : "")}");
                if (v.Profiles.Count > 0) Console.WriteLine($"  profiles: {string.Join(", ", v.Profiles)}");
            }
            return 0;
        }
        if (a.Count > 0) return Fail("usage: concord instances [--json] [--picked \"A;B\"] | instances --check PATH [--json]");
        var list = InstanceHints.Find(picked: picked, program: AppContext.BaseDirectory);
        if (json)
        {
            Console.WriteLine(Json.Serialize(list));
            return 0;
        }
        Console.Write(RenderInstances(list));
        return 0;
    }

    private static string RenderInstances(InstanceList list)
    {
        var sb = new System.Text.StringBuilder();
        if (list.Instances.Count == 0) sb.AppendLine("no MO2 instance found (MO2's own list, its Nexus link setting, Wabbajack's list of installs)");
        foreach (var i in list.Instances)
        {
            var by = string.Join(", ", i.FoundBy.Select(f => f switch
            {
                "global" => "MO2's own list of instances",
                "nxmhandler" => "MO2's Nexus link setting",
                "wabbajack" => "Wabbajack's list of installs",
                "around" => "Concord's own folder, which lies in it",
                _ => "picked before",
            }));
            sb.AppendLine($"  {(i.Check.Verdict == "ok" ? "" : $"[{i.Check.Verdict}] ")}{i.Path}{(i.Title != null ? $" ({i.Title})" : "")} - found by {by}");
            if (i.Check.Verdict == "ok")
                sb.AppendLine($"    concord init --instance \"{i.Path}\" --profile \"{i.SelectedProfile ?? i.Profiles.FirstOrDefault() ?? "<profile>"}\"" +
                              (i.Profiles.Count > 1 ? $"   (profiles: {string.Join(", ", i.Profiles)})" : ""));
            else sb.AppendLine($"    {i.Check.Message}");
        }
        if (list.Skipped.WabbajackGone > 0)
            sb.AppendLine($"  {list.Skipped.WabbajackGone} more Wabbajack list{(list.Skipped.WabbajackGone == 1 ? " is" : "s are")} not shown: the folder is not there any more");
        if (list.Skipped.VortexSeen) sb.AppendLine("  Vortex is registered for Nexus links too; Concord reads Mod Organizer 2 lists");
        foreach (var u in list.Skipped.Unreadable) sb.AppendLine($"  not read (not the shape Concord knows): {u}");
        return sb.ToString();
    }

    /// <summary>concord setup [--json] [--mode ai|solo] [--apps "claude-code;codex"]: the S0 preflight as before; with
    /// --json or --mode also the checklist per mode (state\checklist.json). --json prints only JSON.</summary>
    private static int RunSetupChecklist(Workspace ws, Dictionary<string, string> o)
    {
        // a tool update that was cut off is put right before anything looks for the tools
        foreach (var n in ToolInstall.RecoverAll()) if (!o.ContainsKey("json")) Console.WriteLine($"note: {n}");
        var inst = new Instance(ws.Config.Instance);
        var pre = Preflight.Run(inst, ws.Config.Profile, ws);
        Json.Write(Path.Combine(ws.StateDir, "setup.json"), pre);
        AtomicFile.WriteAllText(Path.Combine(ws.StateDir, "setup.md"), Preflight.Render(pre));
        var apps = (o.GetValueOrDefault("apps") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Checklist c;
        try { c = Checklist.Build(pre, inst, o.GetValueOrDefault("mode"), AiApps.Detect(), apps, ConcordExe(),
                Mo2Button.Row(Mo2Button.Find(inst, AppEnv.Current()), AppEnv.Current(), Mo2Button.Source, WindowExe()),
                Connect.CodexGuideOld(AppEnv.Current(), Path.Combine(ToolFinder.ConcordDir, "plugin"))); }
        catch (ArgumentException e) { return Fail(e.Message); }
        c.Counts = Checklist.CountsOf(() => ws.OpenProfile(inst));
        Json.Write(Path.Combine(ws.StateDir, "checklist.json"), c);
        if (o.ContainsKey("json")) Console.WriteLine(Json.Serialize(c));
        else
        {
            Console.Write(Checklist.Render(c));
            Console.WriteLine($"-> {Path.Combine(ws.StateDir, "checklist.json")}");
        }
        return c.Blocked ? 2 : 0;
    }

    /// <summary>concord setup --apps-only [--json]: the AI apps on this PC (read only, no workspace needed): what Concord
    /// Desktop's "How will you use Concord?" step shows before any list exists. JSON: {"ai_apps":[...]}.</summary>
    private static int RunSetupApps(Dictionary<string, string> o)
    {
        var apps = AiApps.Detect();
        if (o.ContainsKey("json")) Console.WriteLine(Json.Serialize(new { AiApps = apps }));
        else
            foreach (var a in apps)
                Console.WriteLine($"{a.Name}: {(a.Found ? "found" : "not found")}{(a.Concord == true ? ", has Concord" : "")}");
        return 0;
    }

    /// <summary>The concord.exe an AI app should start: the one beside this program.</summary>
    private static string ConcordExe() =>
        Path.Combine(AppContext.BaseDirectory, "concord.exe") is var e && File.Exists(e) ? e : Environment.ProcessPath ?? "concord.exe";

    /// <summary>Concord's window beside this program (not there in a command-line-only copy).</summary>
    private static string WindowExe() => Path.Combine(AppContext.BaseDirectory, "ConcordDesktop.exe");

    /// <summary>concord connect APP [--part server|plugin|guide|housecarl] [--dry-run] [--undo] [--yes] [--replace]
    /// [--agents-note] [--plugin DIR] [--json] | connect APP --print | connect mo2 --part button [--instance DIR] [--dry-run]
    /// [--undo] [--yes] [--json] (Mo2Button; without --instance: the default list's Mod Organizer)</summary>
    private static int RunConnect(List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 1)
            return Fail($"usage: concord connect <{string.Join("|", AiApps.Apps.Select(x => x.Id))}> --part server|plugin|guide|housecarl [--dry-run] [--undo] [--yes] | --print" +
                " | concord connect mo2 --part button [--instance DIR] [--dry-run] [--undo] [--yes]");
        if (a[0].Equals("mo2", StringComparison.OrdinalIgnoreCase))
        {
            if (o.GetValueOrDefault("part") is { } p && p != Mo2Button.Part) return Fail($"connect mo2 has one part: {Mo2Button.Part}");
            if (o.ContainsKey("print")) return Fail("connect mo2 has no --print: --dry-run shows the files");
            if ((o.GetValueOrDefault("instance") ?? (UsableDefault() is { } w ? Workspace.Open(w).Config.Instance : null)) is not { } dir)
                return Fail("connect mo2 needs --instance <the folder with ModOrganizer.ini>: this PC has no default list yet");
            if (!File.Exists(Path.Combine(dir, "ModOrganizer.ini"))) return Fail($"no ModOrganizer.ini in {dir}");
            return ShowConnect(Mo2Button.Run(o.ContainsKey("undo"), o.ContainsKey("dry-run"), o.ContainsKey("yes"), AppEnv.Current(),
                Mo2Button.Find(new Instance(Path.GetFullPath(dir)), AppEnv.Current()), Mo2Button.Source, WindowExe()), o.ContainsKey("json"));
        }
        var hc = Concord.Core.HouseCarl.HouseCarlClient.Locate();
        var exe = ConcordExe();
        var pluginDir = Path.GetFullPath(o.GetValueOrDefault("plugin") ?? Path.Combine(ToolFinder.ConcordDir, "plugin"));
        ConnectResult r;
        try
        {
            r = Connect.Run(a[0], o.GetValueOrDefault("part"), o.ContainsKey("undo"), o.ContainsKey("dry-run"), o.ContainsKey("yes"), o.ContainsKey("print"),
                o.ContainsKey("agents-note"), AppEnv.Current(), exe, pluginDir, hc.Path, hc.Where == "CONCORD_HOUSECARL", o.ContainsKey("replace"));
        }
        catch (ArgumentException ex) { return Fail(ex.Message); }
        return ShowConnect(r, o.ContainsKey("json"));
    }

    private static int ShowConnect(ConnectResult r, bool json)
    {
        if (json) Console.WriteLine(Json.Serialize(r));
        else
        {
            foreach (var c in r.Changes)
                Console.WriteLine(c.Kind is "append" or "remove" or "print" ? $"{c.Kind} {c.Target}:\n{Indent(c.Text)}" : $"{c.Kind} {c.Target}{(c.Kind == "run" ? "" : $" ({c.Text})")}{(c.Kind == "run" ? $": {c.Text}" : "")}");
            foreach (var n in r.Notes) Console.WriteLine($"note: {n}");
            Console.WriteLine($"{r.State}: {r.Message}");
        }
        return r.Exit;

        static string Indent(string t) => string.Join("\n", t.Replace("\r\n", "\n").Split('\n').Select(l => "    " + l));
    }
}
