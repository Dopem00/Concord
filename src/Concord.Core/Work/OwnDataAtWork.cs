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

    /// <summary>How long a command that is just ending is waited for: the window's own short questions run for a few
    /// seconds after its start.</summary>
    public static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>A look at what goes, taken when no other Concord command runs any more: what one still writes belongs in it.
    /// After Patience it is taken all the same, and says what is in the way.</summary>
    private static OwnPlan Settled(Func<OwnPlan> look)
    {
        for (var until = DateTime.UtcNow + Patience; ;)
        {
            while (DateTime.UtcNow < until && Others(Processes()).Any(o => o.Passing)) Thread.Sleep(200);
            var plan = look();
            if (!plan.Passing || DateTime.UtcNow >= until) return plan;
        }
    }

    /// <summary>Only a Concord or Mod Organizer that runs from under this folder counts as at work: a made-up PC tried out
    /// beside a real one.</summary>
    public const string ProcessesFrom = "CONCORD_PROCESSES_FROM";

    /// <param name="pcHome">%LOCALAPPDATA%\Concord when it goes too (Remove), else null</param>
    private static void AtWork(OwnPlan plan, IReadOnlyList<string> roots, string? pcHome)
    {
        var list = plan.Blockers;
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
        var mine = Mine(all);
        foreach (var by in Others(all).GroupBy(o => o.By))
        {
            var ids = $"(process {string.Join(", ", by.Select(o => o.Id))})";
            list.Add(by.Key switch
            {
                TheWindow => new("A check of the Concord window is running", "wait until it is done, or stop it"),
                Typed => new($"A Concord command is running in a command window {ids}", "wait until it is done, or close that window"),
                "" => new($"A Concord command is still running in the background {ids}", "wait a minute and look again. If it is still there, end concord.exe in the Task Manager"),
                _ => new($"Concord is at work for {by.Key}", $"close {by.Key}"),
            });
            plan.Passing |= by.Any(o => o.Passing);
        }
        if (all.Any(p => !mine.Contains(p.Id) && Same(p.Name, "ConcordDesktop"))) list.Add(new("The Concord window is open", "close it, or do this in its Settings"));
        if (pcHome != null && all.Any(p => Same(p.Name, "ModOrganizer")))
            list.Add(new("Mod Organizer is open", "close it; if you opened Concord from there, open it from its own folder next time"));
    }

    private const string TheWindow = "ConcordDesktop", Typed = "a command window";

    /// <summary>This command and what started it: the window that runs it, the terminal it was typed in.</summary>
    private static HashSet<int> Mine(List<OwnProcess> all)
    {
        var mine = new HashSet<int>();
        for (var id = Environment.ProcessId; id > 0 && mine.Add(id) && all.Find(p => p.Id == id) is { } p;) id = p.Parent;
        return mine;
    }

    /// <summary>The other Concord commands. By: the program that started one, through any command window between them; "" when
    /// that one has ended. Passing: it may end by itself in a moment; what an AI app keeps open does not.</summary>
    private static List<(int Id, string By, bool Passing)> Others(List<OwnProcess> all)
    {
        var mine = Mine(all);
        return [.. all.Where(p => !mine.Contains(p.Id) && Same(p.Name, "concord")).Select(Starter)];

        (int, string, bool) Starter(OwnProcess p)
        {
            var shell = false;
            var seen = new HashSet<int> { p.Id };
            for (var q = Parent(p); q != null && seen.Add(q.Id); q = Parent(q))
                switch (q.Name.ToLowerInvariant())
                {
                    case "concord": break;
                    case "cmd" or "powershell" or "pwsh" or "bash" or "sh" or "conhost" or "openconsole" or "windowsterminal": shell = true; break;
                    case "claude": return (p.Id, "Claude", shell);
                    case "codex": return (p.Id, "Codex", shell);
                    case "cursor": return (p.Id, "Cursor", shell);
                    case "code": return (p.Id, "VS Code", shell);
                    case "windsurf": return (p.Id, "Windsurf", shell);
                    case "node": return (p.Id, "the AI app that uses it (node)", shell);
                    case "concorddesktop": return (p.Id, TheWindow, true);
                    case "modorganizer": return (p.Id, "Mod Organizer", true);
                    case "" or "explorer": return (p.Id, shell ? Typed : "", true);
                    default: return (p.Id, shell ? Typed : q.Name, true);
                }
            return (p.Id, shell ? Typed : "", true);
        }

        OwnProcess? Parent(OwnProcess p) => all.Find(q => q.Id == p.Parent);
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
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(nint process, out uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] path, ref uint length);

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
                var (path, ended) = name.ToLowerInvariant() is "concord" or "concorddesktop" or "modorganizer" ? PathOf((int)e.Id) : default;
                // ended, or elsewhere: kept without a name, so the chain of what started what stays whole. One whose path
                // Windows does not tell counts, and is asked again at the next look
                if (ended || from != null && path?.StartsWith(from, StringComparison.OrdinalIgnoreCase) == false) name = "";
                list.Add(new((int)e.Id, name, path, (int)e.Parent));
            }
        }
        finally { CloseHandle(snapshot); }
        return list;
    }

    /// <summary>A program's file, known from its first moment on (Process.MainModule is not: it reads the loaded modules).</summary>
    internal static (string? Path, bool Ended) PathOf(int id)
    {
        const uint queryLimited = 0x1000, stillActive = 259;
        const int noSuchProcess = 87;
        var process = OpenProcess(queryLimited, false, (uint)id);
        if (process == 0) return (null, Marshal.GetLastPInvokeError() == noSuchProcess);
        try
        {
            if (GetExitCodeProcess(process, out var code) && code != stillActive) return (null, true);
            var path = new char[32768];
            var length = (uint)path.Length;
            return (QueryFullProcessImageNameW(process, 0, path, ref length) ? new string(path, 0, (int)length) : null, false);
        }
        finally { CloseHandle(process); }
    }
}
