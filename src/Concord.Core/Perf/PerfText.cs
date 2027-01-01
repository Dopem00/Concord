using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Concord.Core.Perf;

/// <summary>The words performance mode shows the user (concord perf explain, the window, the page), and the A/B record.</summary>
public static class PerfText
{
    public const string Explanation =
        "Performance mode\n" +
        "\n" +
        "What it does\n" +
        "  Newer Intel processors (12th generation and later) and some others have two kinds of cores: fast \"performance\"\n" +
        "  cores and slower \"efficiency\" cores. Windows decides which program runs where, and sometimes puts part of the\n" +
        "  game on a slow core. While the game runs, performance mode:\n" +
        "  - lets the game run only on the fast cores, at High priority;\n" +
        "  - moves the other programs named in its list (Mod Organizer, Steam, the NVIDIA overlay, Discord, Spotify, game\n" +
        "    launchers, houseCARL and the Claude app) to the slow cores, so they do not take fast cores from the game. Every\n" +
        "    running copy of a listed program is moved, also one you use for other work, and it stays slow until the game\n" +
        "    closes. It looks again every 30 seconds, so programs started later are moved too. Programs not on the list\n" +
        "    (browsers, your own scripts and tools) are left as they are;\n" +
        "  - keeps a small hidden Concord program running in the background meanwhile: it ends when the game closes, or,\n" +
        "    after \"perf on\", when you turn performance mode off;\n" +
        "  - puts everything back as it was when the game closes, or when you turn it off.\n" +
        "\n" +
        "What it does not do\n" +
        "  - It changes no game file, no mod, no Windows setting and nothing in the registry. The changes live only as long\n" +
        "    as those programs run (Concord keeps a small note of what it changed, so it can put it back).\n" +
        "  - It only moves programs named in its list (perf-helpers.json, which you can read and change). Windows' own\n" +
        "    programs are never touched.\n" +
        "  - It needs no administrator rights. Programs that run as a Windows service (one NVIDIA helper, for example) are\n" +
        "    left alone unless you start it with the --elevated option, which asks for administrator rights once.\n" +
        "  - On a processor with one kind of core it does nothing at all, and says so.\n" +
        "\n" +
        "Will it make the game faster?\n" +
        "  Maybe, maybe not. It helps most when listed programs are busy while you play (an AI app, a launcher's download).\n" +
        "  On a quiet PC the difference can be nothing, and a game that wants more threads than there are fast cores can\n" +
        "  even run a little worse. It is not a guaranteed gain: try it both ways (concord perf ab helps you note each run)\n" +
        "  and keep it only if your game runs better.\n" +
        "\n" +
        "How to undo it\n" +
        "  Turn it off (concord perf off), or simply close the game: everything is put back. If Concord was stopped by\n" +
        "  force, the next perf command puts back what it had changed. Restarting a program, or the PC, also undoes it.";

    /// <summary>One A/B record: when, the processor and its split, whether performance mode is on, the game's cores and
    /// priority, where each listed helper runs, the power plan. The arm is what the machine shows (A = on, B = off),
    /// or the one the user names.</summary>
    public static JsonObject AbRecord(CpuTopology t, PerfPlan plan, HelperList list, IProcessHost host, PerfStore store, string? arm, string? note)
    {
        var watcher = store.LoadWatcher();
        var watching = watcher != null && host.Find(watcher.Pid, watcher.Start) != null;
        var state = store.LoadState();
        var gameProc = host.List().Where(p => list.IsGame(p.Name)).OrderBy(p => p.StartTicks).FirstOrDefault();
        var cpuSets = plan.Mode == "cpusets";
        var pinned = gameProc != null && state?.Game is { } g && g.Pid == gameProc.Pid && g.Start == gameProc.StartTicks;
        var seen = pinned ? "A" : "B";
        var o = new JsonObject
        {
            ["time"] = DateTime.Now.ToString("s"),
            ["arm"] = arm ?? seen,
            ["arm_seen"] = seen,
            ["note"] = note,
            ["cpu"] = CpuName(),
            ["logical_processors"] = t.Cpus.Count,
            ["hybrid"] = t.Hybrid,
            ["fast"] = t.Describe(t.Fast),
            ["slow"] = t.Describe(t.Slow),
            ["mode"] = plan.Mode,
            ["fast_mask"] = plan.Mode == "affinity" ? $"0x{plan.FastMask:X}" : null,
            ["slow_mask"] = plan.Mode == "affinity" ? $"0x{plan.SlowMask:X}" : null,
            ["watcher"] = watching ? $"running (pid {watcher!.Pid}{(watcher.Elevated ? ", elevated" : "")})" : "off",
            ["power_plan"] = PowerPlan(),
        };
        if (gameProc == null) o["game"] = "not running";
        else
        {
            var game = new JsonObject { ["name"] = gameProc.Name, ["pid"] = gameProc.Pid };
            if (host.TryGetPlacement(gameProc.Pid, cpuSets, out var pl, out var e)) game["cores"] = pl.ToString(); else game["cores"] = $"unreadable: {e}";
            if (host.TryGetPriority(gameProc.Pid, out var pri, out e)) game["priority"] = pri.ToString(); else game["priority"] = $"unreadable: {e}";
            o["game"] = game;
        }
        var helpers = new JsonObject();
        foreach (var grp in host.List().Where(p => list.Match(p.Name) != null && !list.IsGame(p.Name)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).OrderBy(x => x.Key))
        {
            var where = grp.Select(p => host.TryGetPlacement(p.Pid, cpuSets, out var pl, out _) ? pl.ToString() : "unreadable")
                .GroupBy(x => x).Select(x => $"{x.Count()}x {x.Key}");
            helpers[grp.Key] = string.Join(", ", where);
        }
        o["helpers"] = helpers;
        return o;
    }

    /// <summary>A record in plain lines (what perf ab prints).</summary>
    public static IEnumerable<string> AbLines(JsonObject r)
    {
        yield return $"arm {r["arm"]}{(r["arm"]!.ToString() != r["arm_seen"]!.ToString() ? $" (but the machine looks like arm {r["arm_seen"]}: performance mode is {(r["arm_seen"]!.ToString() == "A" ? "on" : "off")} for the game)" : "")}" +
                     $", {r["time"]}{(r["note"] is { } n ? $", note: {n}" : "")}";
        yield return $"cpu: {r["cpu"]}, {r["logical_processors"]} logical processors, fast {r["fast"]}, slow {r["slow"]}";
        yield return $"performance mode: {r["watcher"]}; power plan: {r["power_plan"]}";
        yield return r["game"] is JsonObject g ? $"game: {g["name"]} pid {g["pid"]}, cores {g["cores"]}, priority {g["priority"]}" : $"game: {r["game"]}";
        var h = r["helpers"]!.AsObject();
        yield return h.Count == 0 ? "helpers running: none from the list" : $"helpers running: {string.Join("; ", h.Select(kv => $"{kv.Key} {kv.Value}"))}";
    }

    public static string CpuName()
    {
        if (!OperatingSystem.IsWindows()) return "unknown";
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown";
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return "unknown"; }
    }

    /// <summary>The active power plan's name (it changes results more than core placement can): read only.</summary>
    public static string PowerPlan()
    {
        if (!OperatingSystem.IsWindows()) return "unknown";
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out var guidPtr) != 0) return "unknown";
            var guid = Marshal.PtrToStructure<Guid>(guidPtr);
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, null, ref size);
            var buffer = new byte[size];
            var name = PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0
                ? System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0') : "";
            LocalFree(guidPtr);
            return name.Length > 0 ? $"{name} ({guid})" : guid.ToString();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return "unknown"; }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroup, IntPtr setting, byte[]? buffer, ref uint bufferSize);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);
}
