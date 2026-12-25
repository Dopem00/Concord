using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Setup;
using Concord.Core.Util;

namespace Concord.Cli;

/// <summary>concord tools newer | update NAME | back NAME (0.2.4): newer versions of the helper programs Concord installed
/// itself, and the way back to the version before.</summary>
public static partial class Program
{
    /// <summary>Asks the user at the keyboard; null = nobody can answer (an AI app, a script).</summary>
    internal static Func<string, bool?> ToolsNewerAsk = AskAtTheKeyboard;

    /// <summary>null = not one of these.</summary>
    private static int? RunToolUpdate(List<string> a, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var offline = o.ContainsKey("offline") || Offline.On;
        switch (a)
        {
            case ["newer"]:
            {
                var known = ToolFinder.Known.Where(t => ToolNewer.SourceOf(t.Name) != null).Select(t => (Tool: t, ToolFound(t).Path)).ToList();
                var here = known.Select(k => (k.Tool.Name, k.Path)).ToList();
                var may = offline || !here.Any(h => h.Path != null && ToolNewer.IsDue(h.Name)) || o.ContainsKey("online") || InternetAllowed()
                          || ToolsNewerAsk("Concord asks github.com if there are newer versions of your helper programs. Look now?") == true;
                var look = may ? ToolNewer.Ask(here, offline)
                    : new("ask", "Concord did not look. It asks github.com only when you say yes: concord tools newer --online");
                var rows = known.Select(k => (k.Tool, Row: ToolNewer.RowFor(k.Tool, k.Path))).Where(r => r.Row != null).ToList();
                if (json) PrintJson(new JsonObject
                {
                    ["format"] = "concord-tools-newer/1", ["state"] = look.State, ["message"] = look.Message,
                    ["tools"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
                    {
                        ["name"] = r.Tool.Name, ["label"] = r.Tool.Label, ["update"] = JsonSerializer.SerializeToNode(r.Row, Json.Options),
                    }).ToArray()),
                });
                else
                {
                    Console.WriteLine(look.Message + ".");
                    foreach (var (tool, row) in rows)
                        Console.WriteLine($"  {tool.Name,-10} {UpdateLine(tool, row!) ?? $"no newer version known{(row!.Version != null ? $"; you have {row.Version}" : "")}"}");
                }
                return look.State switch { "failed" => 16, "busy" => 3, "offline" => 17, _ => 0 };
            }
            case ["update" or "back", var name]:
            {
                var tool = ToolFinder.Get(name);
                var ws = o.ContainsKey("workspace") ? OpenWorkspace(o) : null;
                var dry = o.ContainsKey("dry-run");
                // a cut-off change is put right first, else the program looks as if it were not here
                var recovered = dry ? [] : ToolInstall.RecoverAll();
                var path = ToolFound(tool).Path;
                var r = a[0] == "update" ? ToolUpdate.Update(name, path, dry, offline, ws?.Config.Instance, new RunLog { Quiet = json })
                                         : ToolUpdate.Back(name, path, dry, ws?.Config.Instance);
                r.Notes.InsertRange(0, recovered.Where(n => !r.Notes.Contains(n)));
                if (ws != null && !dry && r.State is "done" or "rollback")
                    ToolLedger(ws, r.State == "done" ? $"tools {a[0]}: {r.Label} {r.VersionBefore} -> {r.VersionAfter}; the version before is kept in {r.Kept}"
                                                  : $"tools {a[0]}: {r.Label} {r.VersionAfter} did not start, {r.VersionBefore} stays", r.ProgramAfter, a[0] == "update" ? r.From : null);
                if (json) PrintJson(JsonSerializer.SerializeToNode(r, Json.Options)!);
                else
                {
                    Console.WriteLine($"[{r.State}] {r.Message}");
                    foreach (var n in r.Notes) Console.WriteLine($"  note: {n}");
                }
                return r.ExitCode;
            }
            case ["update" or "back", ..]:
                return Fail("usage: concord tools newer [--online] [--offline] [--json] | update NAME [--dry-run] [--offline] [--json] | back NAME [--dry-run] [--json]");
        }
        return null;
    }

    /// <summary>The calm line for the list, with the command; null when there is nothing to say.</summary>
    private static string? UpdateLine(ToolFinder.Tool tool, ToolNewer.Row row)
    {
        var line = row.Newer is not { } n ? null
            : $"{row.Line} " + (n.Can ? $"Update: concord tools update {tool.Name}" : $"{n.Why}. New version: {n.Page}");
        if (line != null && row.Note != null) line = $"{line}. {row.Note}";
        var back = row.Before == null ? null : $"{(row.BeforeIsNewer ? "Use" : "Go back to")} {(row.Before.Length > 0 ? row.Before : "the version before")}: concord tools back {tool.Name}";
        return line != null && back != null ? $"{line}. {back}" : line ?? back;
    }
}
