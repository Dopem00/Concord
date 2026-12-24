using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Setup;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>Lane guiclic1220 (20 Dec): the tools folder for the Concord Desktop window (DESIGN 11.4-11.5, M27 + M28):
/// tools --json, tools open NAME, tools install ARCHIVE [--name NAME], tools remove NAME. Every answer also as one JSON
/// object on stdout with --json (nothing else on stdout then).</summary>
public static partial class Program
{
    /// <summary>Where a standalone tool is found now (the same search each tool's own code does).</summary>
    internal static ToolFinder.Found ToolFound(ToolFinder.Tool t) => t.Name switch
    {
        "housecarl" => Concord.Core.HouseCarl.HouseCarlClient.Locate(),
        "ffmpeg" => Preflight.FindFfmpeg(),
        "resaver" => Concord.Core.Verify.ReSaver.Locate(null),
        "wham" => WhamToolFound(),
        "7z" => Concord.Core.Steward.PatchFind.SevenZip.Located(),
        _ => new ToolFinder.Found(Concord.Core.Papyrus.PapyrusLint.FindPitfalls(null)?.Label, "", []),
    };

    private static void PrintJson(JsonNode node) =>
        Console.WriteLine(node.ToJsonString(new JsonSerializerOptions(Json.Options) { WriteIndented = true }));

    /// <summary>concord tools --json (M27): the tools folder and each standalone tool: where it was found, whether it sits
    /// in its own folder (tools\&lt;Label&gt;\) or loose in tools\, the remembered path, its page.</summary>
    private static int ToolsJson()
    {
        var recovered = ToolInstall.RecoverAll();
        var dir = ToolFinder.ToolsDir;
        var set = ToolFinder.All();
        var tools = new JsonArray();
        foreach (var t in ToolFinder.Known)
        {
            var f = ToolFound(t);
            var own = ToolInstall.FolderFor(t);
            var inOwn = f.Path != null && Path.GetFullPath(f.Path).StartsWith(Path.GetFullPath(own).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            var loose = Path.Combine(dir, t.Program);
            tools.Add(new JsonObject
            {
                ["name"] = t.Name, ["label"] = t.Label, ["program"] = t.Program, ["page"] = t.Page.Length > 0 ? t.Page : null,
                ["found"] = f.Path != null, ["path"] = f.Path, ["where"] = f.Where.Length > 0 ? f.Where : null,
                ["notes"] = new JsonArray(f.Notes.Select(n => (JsonNode)n!).ToArray()),
                ["set"] = set.GetValueOrDefault(t.Name),
                ["folder"] = own, ["folder_exists"] = Directory.Exists(own),
                // in Concord's tools folder: own folder, loose in tools\ (the 11.4 tip), or elsewhere
                ["in_tools"] = f.Path == null ? null : inOwn ? "own-folder"
                    : Path.GetFullPath(f.Path).StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? "loose" : "outside",
                ["loose"] = File.Exists(loose) ? loose : null,
                // what Concord can do with a dropped archive of it: only unpack into tools\<Label>\
                ["installable"] = true,
            });
        }
        PrintJson(new JsonObject
        {
            ["format"] = "concord-tools/1", ["tools_dir"] = dir, ["tools_dir_exists"] = Directory.Exists(dir),
            ["settings_file"] = ToolFinder.SettingsFile, ["settings_note"] = ToolFinder.SettingsNote(), ["tools"] = tools,
            // a cut-off install put right first (Grok p332 note 4)
            ["recovered"] = new JsonArray(recovered.Select(n => (JsonNode)n!).ToArray()),
            ["exit_codes"] = new JsonObject(ToolInstall.ExitCodes.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
        });
        return 0;
    }

    /// <summary>concord decide show --json (M11): every decision kept in the workspace as one list, written to
    /// state\decisions.json; prints the counts and the file. Reads only (the pins' and redo edits' files are hashed now).</summary>
    private static int RunDecisionsJson(Workspace ws)
    {
        string? mods = null;
        try { mods = new Concord.Core.Mo2.Instance(ws.Config.Instance).ModsDir; }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or DirectoryNotFoundException) { }
        var l = DecisionLists.Collect(ws, mods);
        var file = DecisionLists.FileFor(ws);
        Json.Write(file, l);
        Console.WriteLine((l.Items.Count == 0 ? "no decisions kept yet" : $"{l.Items.Count} decision(s): {string.Join(", ", l.Counts.Where(kv => kv.Value > 0).Select(kv => $"{kv.Value} {kv.Key}"))}") +
                          $"{(l.NeedsYou > 0 ? $"; {l.NeedsYou} need you (a pin drifted or gone, a hand edit lost)" : "")}");
        foreach (var p in l.Problems) Console.WriteLine($"  could not read {p}");
        Console.WriteLine($"-> {file}");
        return 0;
    }

    /// <summary>tools open | install | remove; null = not one of these (RunTools goes on).</summary>
    private static int? RunToolsMore(List<string> a, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        switch (a)
        {
            case ["open"]:
            {
                // the tools folder itself (web B's openToolsFolder(null))
                var dir = ToolFinder.ToolsDir;
                var made = !Directory.Exists(dir);
                Directory.CreateDirectory(dir);
                if (json) PrintJson(new JsonObject { ["name"] = null, ["path"] = dir, ["made"] = made });
                else Console.WriteLine($"tools folder: {dir}{(made ? " (made now)" : "")}");
                return 0;
            }
            case ["open", var name]:
            {
                var tool = ToolFinder.Get(name);
                var dir = ToolInstall.FolderFor(tool);
                var made = !Directory.Exists(dir);
                Directory.CreateDirectory(dir);
                if (json) PrintJson(new JsonObject { ["name"] = tool.Name, ["label"] = tool.Label, ["path"] = dir, ["made"] = made });
                else Console.WriteLine($"{tool.Label}: {dir}{(made ? " (made now)" : "")} - unzip {tool.Label} into this folder, or drop its archive on the window");
                return 0;
            }
            // "install NAME ARCHIVE" (DESIGN M28's form) = "install ARCHIVE --name NAME"
            case ["install", _] or ["install", _, _] when a.Count == 2 || ToolFinder.Known.Any(t => t.Name.Equals(a[1], StringComparison.OrdinalIgnoreCase)):
            {
                var archive = a[^1];
                var name = o.GetValueOrDefault("name") ?? (a.Count == 3 ? a[1] : null);
                var offline = o.ContainsKey("offline") || Concord.Core.Util.Offline.On;
                var fingerprint = o.ContainsKey("fingerprint");
                Workspace? ws = o.ContainsKey("workspace") ? OpenWorkspace(o) : null;
                ToolInstall.Result r;
                try
                {
                    r = o.ContainsKey("dry-run")
                        ? ToolInstall.Inspect(archive, name, fingerprint, offline)
                        : ToolInstall.Install(archive, name, o.ContainsKey("update"), fingerprint, offline, ws?.Config.Instance);
                }
                catch (Exception e) when (json && e is IOException or UnauthorizedAccessException)
                {
                    // Install answers its own failures; this is the last guard so the window still gets one object
                    r = new ToolInstall.Result { State = "failed", DryRun = o.ContainsKey("dry-run"), Message = $"tools install stopped: {e.Message.Split('\n')[0]}" };
                    r.Archive.Path = archive;
                }
                if (ws != null && !r.DryRun && r.State is "done" or "rollback")
                    Ledger(ws, r.State == "done" ? $"tools install: {r.Label} into tools\\{r.Label}{(r.OldRecycled ? " (update; the old copy is in the Recycle Bin)" : r.OldKept != null ? $" (update; the old copy is {r.OldKept})" : "")}"
                                                 : $"tools install: {r.Label} did not start, rolled back", r.ProgramAfter, r.Archive.Path);
                if (json) PrintJson(JsonSerializer.SerializeToNode(r, Json.Options)!);
                else
                {
                    Console.WriteLine($"[{r.State}] {r.Message}");
                    if (r.Archive.Type.Length > 0)
                        Console.WriteLine($"  archive: {r.Archive.Path} ({r.Archive.Type}, {r.Archive.Files:N0} files, {r.Archive.UnpackedBytes:N0} bytes unpacked" +
                                          $"{(r.Archive.ZoneMark ? "; marked as downloaded from the internet: the mark is kept on each file" : "")})");
                    foreach (var p in r.Unsafe.Take(10)) Console.WriteLine($"  unsafe: {p.Entry}: {p.Why}");
                    if (r.Destination != null) Console.WriteLine($"  into: {r.Destination}{(r.Strip != null ? $" (without the archive's top folder {r.Strip})" : "")}");
                    if (r.Fingerprint.State != "skipped") Console.WriteLine($"  Nexus fingerprint: {r.Fingerprint.State}{(r.Fingerprint.Line != null ? $" - {r.Fingerprint.Line}" : "")}");
                    if (r.Loose != null) Console.WriteLine($"  note: {r.Loose} lies loose in the tools folder; move it, with the files that came with it, into tools\\{r.Label}");
                    foreach (var n in r.Notes) Console.WriteLine($"  note: {n}");
                }
                return r.ExitCode;
            }
            case ["remove", var name]:
            {
                Workspace? ws = o.ContainsKey("workspace") ? OpenWorkspace(o) : null;
                var (state, message, recycled, forgot, kept) = ToolInstall.Remove(name);
                if (ws != null && state == "removed")
                    Ledger(ws, $"tools remove: {ToolFinder.Get(name).Label} {(kept != null ? "moved aside (no Recycle Bin)" : "to the Recycle Bin")}", kept ?? recycled, null);
                if (json) PrintJson(new JsonObject { ["state"] = state, ["message"] = message, ["recycled"] = recycled, ["forgot"] = forgot, ["kept"] = kept });
                else Console.WriteLine($"[{state}] {message}");
                return state == "busy" ? 3 : 0;
            }
            case ["install", ..] or ["open", ..] or ["remove", ..]:
                return Fail("usage: concord tools install ARCHIVE [--name NAME] [--dry-run] [--update] [--fingerprint] [--offline] [--json] | open NAME | remove NAME");
        }
        return null;

        static void Ledger(Workspace ws, string what, string? file, string? from)
        {
            var e = new Concord.Core.Verify.LedgerEntry
            {
                When = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), Kind = "tool", What = what, Source = "user",
                Why = from != null ? $"from {from}" : null, Recorded = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                Files = file != null ? [new Concord.Core.Verify.LedgerFile { Path = file, New = File.Exists(file) ? Concord.Core.Verify.Ledger.Sha256(file) : null }] : [],
            };
            Concord.Core.Verify.Ledger.Append(Concord.Core.Verify.Ledger.FileFor(ws.Root), [e]);
        }
    }
}
