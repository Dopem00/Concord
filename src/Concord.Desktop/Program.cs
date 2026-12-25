using System.Diagnostics;
using Concord.Desktop.Host;
using Microsoft.Web.WebView2.Core;

namespace Concord.Desktop;

/// <summary>ConcordDesktop.exe: checks what it needs before any window (concord.exe beside it, WebView2), then opens the
/// window. .NET comes in the download; a self-built one uses the PC's .NET 10, which the .NET host checks before this code.</summary>
public static class Program
{
    public const string ConcordPage = "https://www.nexusmods.com/skyrimspecialedition/mods/204041";
    public const string WebView2Page = "https://developer.microsoft.com/microsoft-edge/webview2/";

    [STAThread]
    public static int Main(string[] args)
    {
        // an error nothing else caught ends the window with a message and a log, never in silence (review C11)
        try { return Start(args); }
        catch (Exception e)
        {
            var log = WriteErrorLog(e);
            try
            {
                MessageBox.Show("Concord Desktop stopped because of an error it did not expect:\n\n" + e.Message +
                    (log != null ? "\n\nThe details are in " + log : ""), "Concord Desktop", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
            return 1;
        }
    }

    /// <summary>%LOCALAPPDATA%\Concord\gui\desktop-error.log (beside the window's settings): the error and its stack, newest
    /// at the end. null when even that cannot be written.</summary>
    internal static string? WriteErrorLog(Exception e, string? folder = null) => AddToLog($"\n{e}\n\n", folder);

    /// <summary>One line in the same file: something the window repaired by itself.</summary>
    internal static string? WriteLogLine(string text, string? folder = null) => AddToLog($": {text}\n", folder);

    private static string? AddToLog(string text, string? folder)
    {
        if (folder == null && Bridge.BridgeHost.DataRemoved) return null;
        try
        {
            folder ??= Bridge.WindowSettings.Folder;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "desktop-error.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Concord Desktop {Application.ProductVersion}{text}");
            return path;
        }
        catch { return null; }
    }

    private static int Start(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var exe = FindConcord();
        if (exe == null)
        {
            Ask("Concord Desktop needs the Concord main files",
                "Concord Desktop runs the concord.exe in its own folder, and there is none here. Unzip the whole Concord download into one folder: concord.exe and ConcordDesktop.exe come together.",
                ("Open Concord's page", ConcordPage));
            return 2;
        }
        string? webView;
        try { webView = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { webView = null; }
        if (string.IsNullOrEmpty(webView))
        {
            Ask("Concord needs Microsoft Edge WebView2",
                "Concord needs Microsoft Edge WebView2 to draw its window. It comes with Windows 11 and is a free 2 MB download from Microsoft.\n\n" +
                "Only the window needs it: your AI app (Claude Code, Codex) and the command line work without it. Every check of this window is a concord.exe command (README: \"2-minute quickstart\" runs them, \"Everything it does\" lists them).",
                ("Get it", WebView2Page));
            return 3;
        }
        var asked = Bridge.OpenRequest.Parse(args);
        // the unseen self-test window never answers for the user's own
        if (Environment.GetEnvironmentVariable("CONCORD_DESKTOP_SELFTEST") is { Length: > 0 }) { Application.Run(new MainForm(exe, asked)); return 0; }
        var name = OneWindow.NameFor(Bridge.WindowSettings.Folder, AppContext.BaseDirectory);
        using var one = OneWindow.Take(name);
        if (one == null && OneWindow.Send(name, asked)) return 0;
        var form = new MainForm(exe, asked);
        if (one != null) form.HandleCreated += (_, _) => one.Received = form.Open;
        Application.Run(form);
        return 0;
    }

    /// <summary>concord.exe beside this exe; for a development build, CONCORD_EXE names it.</summary>
    public static string? FindConcord()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "concord.exe");
        if (File.Exists(beside)) return beside;
        return Environment.GetEnvironmentVariable("CONCORD_EXE") is { Length: > 0 } dev && File.Exists(dev) ? Path.GetFullPath(dev) : null;
    }

    /// <summary>A plain Windows dialog with one link button and Close.</summary>
    private static void Ask(string heading, string text, (string Label, string Url) link)
    {
        var open = new TaskDialogButton(link.Label);
        var page = new TaskDialogPage
        {
            Caption = "Concord Desktop",
            Heading = heading,
            Text = text,
            Icon = TaskDialogIcon.Warning,
            Buttons = { open, TaskDialogButton.Close },
        };
        if (TaskDialog.ShowDialog(page) == open)
            Process.Start(new ProcessStartInfo(link.Url) { UseShellExecute = true });
    }
}
