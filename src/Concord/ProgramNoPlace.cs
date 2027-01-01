using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>A command that writes needs its workspace named (--workspace or CONCORD_WORKSPACE). The last workspace used on
/// this PC is a default for reading only: 'concord updates' typed for one list wrote its plan into another one (0.2.1).</summary>
public static partial class Program
{
    /// <summary>Would the command leave a file in the workspace: a writer (Writes), or one that writes only its own report?
    /// 'show', 'status', 'list' and the like read; so do the commands that open no workspace.</summary>
    internal static bool LeavesFiles(string[] a)
    {
        a = ActionFirst(a);
        var sub = a.Length > 1 ? a[1] : "";
        if (!Commands.ContainsKey(a[0]) || Subcommands.TryGetValue(a[0], out var subs) && sub.Length > 0 && !sub.StartsWith("--") && !subs.Contains(sub)) return false;
        var positional = Positional(a.Skip(1).ToArray());
        return a[0] switch
        {
            // no workspace at all, or only the folder the call names itself
            "init" or "mcp" or "keys" or "patch-test" or "companion" or "perf" or "instances" or "connect" or "capabilities" or "catalog" => false,
            "author" or "release" or "deploy" => false,            // --out, or a report only in a named workspace (ReportInWorkspace)
            "tools" => Writes(a),
            "setup" when a.Contains("--apps-only") => false,       // the AI apps of this PC, no list
            "workspace" => sub is "fresh" && a.Contains("--yes"),   // remove-data is about the whole PC
            "plugin" => sub is "undo" or "write",                  // diff and update read two plugin files and print
            // reads the plugin files named, writes only --out
            "navmesh" when sub is "nvpp" => false,
            "patches" or "nexus" when !Writes(a) && a.Contains("--out") => false,
            "status" or "which" or "pex" or "strings" or "symptom" => false,
            "dossier" => a.Contains("--all"),
            "facts" or "sheet" => positional.Count == 0,
            "logs" => sub is "check" or "keep" || sub == "fix",
            "ignore" => sub is "add" or "remove",
            // their lists are reports of their own (state\fixit.*, installs*.md, ledger.md)
            "fixit" or "installs" or "ledger" => sub is not "changes",
            // state\mo2-list.json, itm-check.md, navmesh-cells.json
            "mo2" when sub is "list" => true,
            "itm" or "navmesh" when sub is "status" => true,
            _ => Writes(a) || sub is not ("status" or "show" or "list" or "changes" or "explain" or "why"),
        };
    }

    /// <summary>The refusal for a command that writes when nobody named the workspace, with the command that names the last
    /// used one; null when the command may run. Nothing is written and no lock is taken.</summary>
    private static string? NoPlace(string[] args, Dictionary<string, string> o)
    {
        if (o.GetValueOrDefault("workspace") is { Length: > 0 } || EnvWorkspace() != null || !LeavesFiles(args)) return null;
        if (UsableDefault() is not { } last) return null;          // none: the command says to run init
        return NoPlaceText($"concord {args[0]}{(args.Length > 1 && !args[1].StartsWith('-') ? " " + args[1] : "")}", last,
            $"  concord {string.Join(" ", args.Select(Quoted))} --workspace \"{last}\"\n" +
            "or set CONCORD_WORKSPACE to it for this shell. 'concord init --instance DIR --profile NAME' makes a workspace for another profile.");
    }

    internal static string NoPlaceText(string command, string last, string how)
    {
        string? profile = null;
        try { profile = Workspace.Open(last).Config.Profile; }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        return $"which workspace? '{command}' writes into one and none was named, so nothing was done.\n" +
               $"The last one used on this PC is {(profile != null ? $"profile '{profile}': " : "")}{last}\nIf you mean that one:\n{how}";
    }

    private static string? EnvWorkspace() => Environment.GetEnvironmentVariable("CONCORD_WORKSPACE") is { Length: > 0 } env ? env : null;

    private static string Quoted(string a) => a.Length == 0 || a.Any(c => c is ' ' or ';' or '&' or '|') ? $"\"{a}\"" : a;

    /// <summary>The net under NoPlace: while a command runs on the remembered default, no file under it can be replaced. init names
    /// its list itself (--instance), and refuses a folder that belongs to another one.</summary>
    private static void GuardDefault(Dictionary<string, string> o) =>
        AtomicFile.ReadOnlyRoot = _command == "init" || o.GetValueOrDefault("workspace") is { Length: > 0 } || EnvWorkspace() != null ? null : UsableDefault();
}
