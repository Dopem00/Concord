using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Concord.Cli;

public static partial class Program
{
    /// <summary>concord.exe double-clicked in Explorer (no arguments, and this process alone owns its console window):
    /// open the window, ConcordDesktop.exe beside it, instead of printing the help into a console that closes at once
    /// (the user, 21 Dec: a new user double-clicks concord.exe first). From a terminal, from an AI app (`concord mcp`) or with
    /// any argument, nothing changes. Returns null when it does not apply, else the exit code.</summary>
    internal static int? DoubleClicked(string[] args)
    {
        if (!OpensWindow(args.Length, Console.IsInputRedirected || Console.IsOutputRedirected, ConsoleProcesses())) return null;
        var desktop = Path.Combine(AppContext.BaseDirectory, "ConcordDesktop.exe");
        if (File.Exists(desktop))
        {
            try
            {
                Process.Start(new ProcessStartInfo(desktop) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });
                return 0;
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                Console.WriteLine($"Concord's window (ConcordDesktop.exe) did not start: {e.Message}");
            }
        }
        else Console.WriteLine("concord.exe is Concord's command line (AI apps start it themselves). Its window, ConcordDesktop.exe,"
            + " is not in this folder: unzip the whole Concord folder again.");
        Console.WriteLine("Press Enter to close.");
        Console.ReadLine();
        return 1;
    }

    /// <summary>The rule on its own (tested): no arguments, nothing redirected, and the console has this process only.</summary>
    internal static bool OpensWindow(int argCount, bool redirected, int consoleProcesses) =>
        argCount == 0 && !redirected && consoleProcesses == 1;

    /// <summary>How many processes share this console: 1 when Windows made the console for this process alone (a
    /// double-click), 2 or more in a terminal. 0 when it cannot tell (no console, not Windows).</summary>
    private static int ConsoleProcesses()
    {
        if (!OperatingSystem.IsWindows()) return 0;
        try { return (int)GetConsoleProcessList(new uint[4], 4); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return 0; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetConsoleProcessList(uint[] processList, uint processCount);
}
