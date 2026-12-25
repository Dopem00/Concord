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
        "pitfalls" => new ToolFinder.Found(Concord.Core.Papyrus.PapyrusLint.FindPitfalls(null)?.Label, "", []),
        _ => ToolFinder.Find(t.Name),
    };

    private static void PrintJson(JsonNode node) =>
        Console.WriteLine(node.ToJsonString(new JsonSerializerOptions(Json.Options) { WriteIndented = true }));

    /// <summary>houseCARL can also be in the list's mods folder: names the list, when there is one, for a command that opens none.</summary>
    private static void ExpectList(Dictionary<string, string> o)
    {
        try
        {
            if ((o.GetValueOrDefault("workspace") ?? DefaultWorkspace()) is not { Length: > 0 } root) return;
            var c = Workspace.Open(root).Config;
            Concord.Core.HouseCarl.HouseCarlClient.Expected = (c.Instance, c.Profile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or ArgumentException or InvalidDataException) { }
    }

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
            (bool Ok, string Line)? started = f.Path != null && ToolStarted.Tested.Contains(t.Name) ? ToolStarted.Check(t, f.Path) : null;
            var own = ToolInstall.FolderFor(t);
            var inOwn = f.Path != null && Path.GetFullPath(f.Path).StartsWith(Path.GetFullPath(own).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            var loose = Path.Combine(dir, t.Program);
            tools.Add(new JsonObject
            {
                ["name"] = t.Name, ["label"] = t.Label, ["program"] = t.Program, ["page"] = t.Page.Length > 0 ? t.Page : null,
                ["found"] = f.Path != null, ["path"] = f.Path, ["where"] = f.Where.Length > 0 ? f.Where : null,
                // found, and it started once (null: no start test for it); why it did not
                ["started"] = started?.Ok, ["start_line"] = started is { Line.Length: > 0 } s ? s.Line : null,
                ["runtime"] = t.Name == "housecarl" && DotNet.For(t.Label, f.Path, DotNet.HouseCarlNeeds) is { } rt
                    ? new JsonObject { ["name"] = rt.Name, ["tool"] = rt.Tool, ["state"] = rt.State, ["version"] = rt.Version, ["system"] = rt.System, ["page"] = rt.Page, ["pick"] = rt.Pick, ["text"] = rt.Text } : null,
                ["zip_here"] = f.Path == null ? ToolFinder.ZipHere(t.Name) : null,
                ["get"] = f.Path == null && f.Where != Concord.Core.HouseCarl.HouseCarlClient.SwitchedOff && ToolGet.OfferFor(t.Name, "missing") is { } offer
                    ? JsonSerializer.SerializeToNode(offer, Json.Options) : null,
                ["notes"] = new JsonArray(f.Notes.Select(n => (JsonNode)n!).ToArray()),
                ["set"] = set.GetValueOrDefault(t.Name),
                // a newer version, and the version before (0.2.4)
                ["update"] = JsonSerializer.SerializeToNode(ToolNewer.RowFor(t, f.Path), Json.Options),
                // "Do not use houseCARL": switched off by the user (tools off)
                ["off"] = f.Where == Concord.Core.HouseCarl.HouseCarlClient.SwitchedOff,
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

    /// <summary>tools open | install | get | remove; null = not one of these (RunTools goes on).</summary>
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
                else Console.WriteLine($"{tool.Label}: {dir}{(made ? " (made now)" : "")} - unzip {tool.Label} into this folder, or drop its archive or folder on the window");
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
                return Answer(r, ws, "install");
            }
            // "Install it for me" (0.2.2): the tool's own release from Concord's fixed list, then the install above
            case ["get", var name]:
            {
                Workspace? ws = o.ContainsKey("workspace") ? OpenWorkspace(o) : null;
                return Answer(ToolGet.Get(name, o.ContainsKey("dry-run"), o.ContainsKey("update"), o.ContainsKey("offline") || Concord.Core.Util.Offline.On,
                                          ws?.Config.Instance, new RunLog { Quiet = json }), ws, "get");
            }
            case ["remove", var name]:
            {
                Workspace? ws = o.ContainsKey("workspace") ? OpenWorkspace(o) : null;
                var (state, message, recycled, forgot, kept) = ToolInstall.Remove(name);
                if (ws != null && state == "removed")
                    ToolLedger(ws, $"tools remove: {ToolFinder.Get(name).Label} {(kept != null ? "moved aside (no Recycle Bin)" : "to the Recycle Bin")}", kept ?? recycled, null);
                // another copy that Concord did not install is still found: named, never touched (0.2.2)
                var left = state == "busy" ? null : ToolFound(ToolFinder.Get(name));
                if (left?.Path != null)
                    message += $". Another copy is still used: {left.Path} (found in {left.Where}). " + (ToolFinder.Get(name).Name == "housecarl"
                        ? Concord.Core.HouseCarl.HouseCarlClient.NotOurs(left) + ". To go on without houseCARL and delete nothing, switch it off: concord tools off housecarl"
                        : "Concord did not put it there, so it stays");
                if (json) PrintJson(new JsonObject { ["state"] = state, ["message"] = message, ["recycled"] = recycled, ["forgot"] = forgot, ["kept"] = kept,
                    ["still"] = left?.Path, ["still_where"] = left?.Path != null ? left.Where : null });
                else Console.WriteLine($"[{state}] {message}");
                return state == "busy" ? 3 : 0;
            }
            case ["off" or "on", var name]:
            {
                // "Do not use houseCARL" (0.2.2): remembered in tools.json; nothing is deleted
                if (ToolFinder.Get(name).Name != "housecarl") return Fail($"tools {a[0]} is for housecarl only; concord tools forget {name} forgets a path you set");
                ToolFinder.Switch(name, a[0] == "off");
                var now = ToolFound(ToolFinder.Get(name));
                var said = a[0] == "off" ? "houseCARL is switched off: Concord does not use it, wherever a copy lies. Nothing was deleted. The checks run without the plugin check"
                    : now.Path != null ? $"houseCARL is switched on: {now.Path} (found in {now.Where})" : "houseCARL is switched on, but Concord did not find it on this PC";
                if (json) PrintJson(new JsonObject { ["state"] = a[0], ["message"] = said, ["path"] = now.Path });
                else Console.WriteLine(said);
                return 0;
            }
            case ["install", ..] or ["get", ..] or ["open", ..] or ["remove", ..]:
                return Fail("usage: concord tools install ARCHIVE|FOLDER [--name NAME] [--dry-run] [--update] [--fingerprint] [--offline] [--json] | get NAME [--dry-run] [--update] [--offline] [--json] | open NAME | remove NAME");
        }
        return RunToolUpdate(a, o);

        // one answer for install and get: the ledger line, then JSON or words
        int Answer(ToolInstall.Result r, Workspace? ws, string verb)
        {
            if (ws != null && !r.DryRun && r.State is "done" or "rollback")
                ToolLedger(ws, r.State == "done" ? $"tools {verb}: {r.Label} into tools\\{r.Label}{(r.OldRecycled ? " (update; the old copy is in the Recycle Bin)" : r.OldKept != null ? $" (update; the old copy is {r.OldKept})" : "")}"
                                             : $"tools {verb}: {r.Label} did not start, rolled back", r.ProgramAfter, r.Archive.Path);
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
    }

    private static void ToolLedger(Workspace ws, string what, string? file, string? from)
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
