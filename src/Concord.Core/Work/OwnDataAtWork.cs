using System.Diagnostics;
using System.Runtime.InteropServices;
using Concord.Core.Perf;

namespace Concord.Core.Work;

/// <summary>A running program as the check sees it; Path only for Concord's and Mod Organizer's.</summary>
public sealed record OwnProcess(int Id, string Name, string? Path, int Parent);

/// <summary>What must end before Concord's data can go: it would write into it, or write it again.</summary>
public static partial class OwnData
{
    /// <summary>The running programs (tests: a made-up list).</summary>
    public static Func<List<OwnProcess>> Processes { get; set; } = RealProcesses;

    /// <summary>Only a Concord or Mod Organizer that runs from under this folder counts as at work: a made-up PC tried out
    /// beside a real one.</summary>
    public const string ProcessesFrom = "CONCORD_PROCESSES_FROM";

    /// <param name="pcHome">%LOCALAPPDATA%\Concord when it goes too (Remove), else null</param>
    private static List<OwnBlocker> AtWork(IReadOnlyList<string> roots, string? pcHome)
    {
        var list = new List<OwnBlocker>();
        foreach (var root in roots)
        {
            if (WorkspaceLock.Held(root))
                list.Add(new($"Concord is working on a list{(WorkspaceLock.Holder(root) is { } h ? $" ({h})" : "")}", "wait until it is done, or stop it"));
            var state = Path.Combine(root, "state");
            if (File.Exists(Path.Combine(state, "mo2-change.json")) || File.Exists(Path.Combine(state, "mo2-queue.json")))
                list.Add(new($"A change to Mod Organizer is not finished ({root})", "finish it or take it back first (concord mo2 end, or concord mo2 rollback)"));
        }
        if (pcHome != null && new PerfStore(Path.Combine(pcHome, "perf")) is var perf && (File.Exists(perf.StateFile) || File.Exists(perf.WatcherFile)))
            list.Add(new("Performance mode is on", "turn it off in the window, or run concord perf off"));

        var all = Processes();
        var byId = all.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        // this command and what started it: the window that runs it, the terminal it was typed in
        var mine = new HashSet<int>();
        for (var id = Environment.ProcessId; id > 0 && mine.Add(id) && byId.TryGetValue(id, out var p);) id = p.Parent;
        foreach (var by in all.Where(p => !mine.Contains(p.Id) && Same(p.Name, "concord")).GroupBy(p => Starter(p), StringComparer.OrdinalIgnoreCase))
            list.Add(Same(by.Key, "ConcordDesktop") ? new("A check of the Concord window is running", "wait until it is done, or stop it")
                : by.Key.Length > 0 ? new($"Concord is at work for {by.Key}", $"close {by.Key}")
                : new($"Another Concord command is running (process {string.Join(", ", by.Select(p => p.Id))})", "close the program it runs in"));
        if (all.Any(p => !mine.Contains(p.Id) && Same(p.Name, "ConcordDesktop"))) list.Add(new("The Concord window is open", "close it, or do this in its Settings"));
        if (pcHome != null && all.Any(p => Same(p.Name, "ModOrganizer")))
            list.Add(new("Mod Organizer is open", "close it; if you opened Concord from there, open it from its own folder next time"));
        return list;

        string Starter(OwnProcess p) => (byId.TryGetValue(p.Parent, out var q) ? q.Name : "").ToLowerInvariant() switch
        {
            "claude" => "Claude", "codex" => "Codex", "cursor" => "Cursor", "code" => "VS Code", "windsurf" => "Windsurf", "node" => "the AI app that uses it (node)",
            "concorddesktop" => "ConcordDesktop", "concord" or "" => "", var other => other,
        };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, Id;
        public nuint Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Exe;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    private static List<OwnProcess> RealProcesses()
    {
        var list = new List<OwnProcess>();
        if (!OperatingSystem.IsWindows()) return list;
        var from = Environment.GetEnvironmentVariable(ProcessesFrom) is { Length: > 0 } f ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)) + "\\" : null;
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) throw new IOException("Windows did not say which programs are running, so nothing was changed");
        try
        {
            var e = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var ok = Process32FirstW(snapshot, ref e); ok; ok = Process32NextW(snapshot, ref e))
            {
                var name = Path.GetFileNameWithoutExtension(e.Exe);
                var path = name.ToLowerInvariant() is "concord" or "concorddesktop" or "modorganizer" ? PathOf((int)e.Id) : null;
                // elsewhere: kept without a name, so the chain of what started what stays whole
                if (from != null && path?.StartsWith(from, StringComparison.OrdinalIgnoreCase) == false) name = "";
                list.Add(new((int)e.Id, name, path, (int)e.Parent));
            }
        }
        finally { CloseHandle(snapshot); }
        return list;

        static string? PathOf(int id)
        {
            try { using var p = Process.GetProcessById(id); return p.MainModule?.FileName; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
        }
    }
}
