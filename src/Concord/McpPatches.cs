using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Util;
using Concord.Core.Verify;

namespace Concord.Cli;

/// <summary>"My Concord patches" for an AI app: args=[refresh] and args=[undo, ID] look, apply=true writes after the user's yes.</summary>
public static partial class McpServer
{
    /// <summary>The words after 'concord patches', with --apply when apply=true says so. The user is asked about these words and
    /// no others, so apply=true with any other one (--with, --allow-overwrite, --workspace) is refused, not left out.</summary>
    private static string[] PatchWords(JsonObject a, string[] words)
    {
        if (a["apply"]?.GetValueKind() != JsonValueKind.True) return words;
        if (PatchWrite(a) == null)
            throw new ArgumentException("patches: apply=true goes with args=[refresh] (also --run-xedit, --shown KEY, --json) or args=[undo, ID] only (nothing was run)");
        return [.. words, "--apply"];
    }

    /// <summary>What the user is asked before a refresh or its undo writes. Null: nothing of this kind is written.</summary>
    private static string? PatchWrite(JsonObject own)
    {
        if (own["apply"]?.GetValueKind() != JsonValueKind.True || own["action"] != null || own["args"] is not JsonArray { Count: > 0 } list || Text(list[0]) == "--json") return null;   // "refresh" first: NameThePatches knows it by that
        var w = list.Select(Text).Where(x => x != "--json").ToList();
        if (w is ["refresh", ..] && w.IndexOf("--shown") is > 0 and var i && i + 1 < w.Count && w[i + 1]?.StartsWith("--") == false) w.RemoveRange(i, 2);
        return w switch
        {
            ["refresh"] or ["refresh", "--run-xedit"] => RefreshAsks + " and take out the ones no longer needed, all or none, in Concord's own mod folders in MO2's mods" +
                "; xEdit is started if a cleaned plugin has to be checked or made again (undo gives the ones before back; patches changed by hand are left alone; MO2 and the game must be closed)",
            ["undo", { } id] when !id.StartsWith("--") => $"UNDO the patch refresh {id}: the patches it wrote leave MO2's mods and the ones from before come back (one you changed by hand since stays as it is; MO2 and the game must be closed)",
            _ => null,
        };
    }

    private const string RefreshAsks = "WRITE the patches Concord made that no longer fit again";

    /// <summary>A refresh asks about the preview that lies there now: its patches by name, and the command gets that preview's
    /// key, so a yes never writes another one (a second check while the form is open). No preview, or nothing in it: refused
    /// without a question. Every other question passes as it is. What: null = nothing to ask (Refused says why).</summary>
    internal static (string? Refused, string? What, string[] Cmd) NameThePatches(string what, string[] cmd, string? workspace)
    {
        if (cmd is not ["patches", "refresh", ..] || !cmd.Contains("--apply")) return (null, what, cmd);
        (string?, string?, string[]) No(string why) => ("nothing was written: " + why, null, cmd);
        PatchReport? saved = null;
        try { if (workspace is { Length: > 0 } && PatchRefresh.PreviewFile(Path.Combine(workspace, "state")) is var file && File.Exists(file)) saved = Json.Read<PatchReport>(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { }
        if (saved is not { Key.Length: > 0 }) return No("there is no preview yet. Call args=[refresh] without apply first and show the user what it says.");
        var shown = Array.IndexOf(cmd, "--shown");
        if (shown > 0 && !saved.Key.Equals(cmd.ElementAtOrDefault(shown + 1), StringComparison.OrdinalIgnoreCase))
            return No("the patches were checked again since that preview. Call args=[refresh] without apply and show the user the new one.");
        if (saved.Rebuild + saved.Remove == 0) return No("the last preview has nothing to refresh.");
        string Names(string action)
        {
            var n = saved.Patches.Where(p => p.Action == action).Select(p => p.Mod is { Length: > 0 } ? p.Mod : p.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return n.Count == 0 ? "none" : string.Join(", ", n.Take(20)) + (n.Count > 20 ? $" and {n.Count - 20} more" : "");
        }
        return (null, what.Replace(RefreshAsks, $"{RefreshAsks} ({Names("rebuild")})").Replace("the ones no longer needed", $"the ones no longer needed ({Names("remove")})"),
            shown > 0 ? cmd : [.. cmd, "--shown", saved.Key]);
    }
}
