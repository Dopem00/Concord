using System.Text.Json.Nodes;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Live;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Vfs;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord live: the steps every job shares, and the keys (live keys, live key) and the page (live page).</summary>
public static partial class Program
{
    /// <summary>The companion's own way into the menus, without MCM Bridge: only when asked for.</summary>
    private static bool LiveOwn(Dictionary<string, string> o) =>
        o.ContainsKey("own") || string.Equals(Environment.GetEnvironmentVariable("CONCORD_LIVE_HOST"), "own", StringComparison.OrdinalIgnoreCase);

    private static (JsonObject? St, string? VersionNote) LiveStatus(Companion companion, bool own, Action<string> say)
    {
        var st = companion.Status();
        if (st == null)
        {
            say($"no companion status in {companion.Folder} yet - it appears once the game reaches the main menu with the companion installed");
            return (null, null);
        }
        var loaded = st["bridge_loaded"]?.GetValue<bool>() == true;
        say($"companion {st["companion"]}, MCM Bridge {(loaded ? "loaded" : "NOT loaded")}" +
            $"{(st["bridge_version"] is { } bv ? " " + bv : "")}, {st["state"]} (since {st["updated"]})");
        if (!own && !loaded && Companion.OwnRefusal(st) == null) say("  --own reads the menus without MCM Bridge (new, not tried in the game yet)");
        var versionNote = CompanionPackage.VersionNote(st["companion"]?.ToString(), CompanionPackage.ConcordVersion(), st["source"]?.ToString(), CompanionPackage.RepoSourceHash());
        if (versionNote != null) say("  warning: " + versionNote);
        return (st, versionNote);
    }

    /// <summary>Gives changes that name their menu by script / name (delivery's live-apply.json) the running game's menu
    /// ids. Returns why nothing can be sent, or null.</summary>
    private static string? LivePlace(Companion companion, JsonArray toSend, bool own, Action<string> say)
    {
        if (!toSend.Any(c => Companion.NeedsMenu(c, own))) return null;
        var ask = new JsonObject { ["action"] = "status" };
        if (own) ask["host"] = "own";
        var registry = companion.Wait(companion.Send(ask), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), out _, _ => { });
        if (registry?["mods"] is not JsonArray menus)
            return own ? $"the companion gave no list of the game's menus{(registry?["error"] is { } e ? $": {e}" : " - is a save loaded?")}"
                : "the companion gave no list of the menus MCM Bridge hosts - is MCM Bridge loaded?";
        foreach (var u in Companion.ResolveMenus(toSend, menus, own)) say("  left out: " + u);
        return toSend.Count > 0 ? null : own ? "no change could be placed in a menu of the game" : "no change could be placed in a menu MCM Bridge hosts";
    }

    /// <summary>Sends a job, waits for its result and keeps it in state\live\&lt;id&gt;.json. Result null = None says why.</summary>
    private static (JsonObject? Result, string Id, string Keep, string? None) LiveJob(Workspace ws, Companion companion, JsonObject request, bool own,
        bool writes, Dictionary<string, string> o, Action<string> say)
    {
        if (own) request["host"] = "own";
        var asked = request["mods"]?.DeepClone();
        var id = companion.Send(request);
        say($"request {id} -> {companion.RequestFile}");
        var run = TimeSpan.FromSeconds(int.TryParse(o.GetValueOrDefault("wait"), out var seconds) ? seconds : 3600);
        var result = companion.Wait(id, TimeSpan.FromSeconds(30), run, out var taken, state => say("  companion: " + state));
        if (result == null && companion.GameClosed && taken && companion.Partial(id) is { } sofar)
        {
            // a dump's menus or a write's options up to then, with the old values for the undo file
            result = sofar;
            result["error"] = "the game closed while the companion ran the job: this is what it had done" + (writes ? " (the next option may have been set too)" : "");
        }
        var keep = Path.Combine(ws.StateDir, "live", id + ".json");
        if (result == null)
            return (null, id, keep, companion.GameClosed
                ? $"no result for {id}: the game closed {(taken ? "while the companion ran the job" : "before the companion took the request")} - {(taken && writes ? "one of the options may have been set" : "nothing was written")}; start the game, load a save and run this again"
                : taken
                ? $"no result for {id} within {run.TotalSeconds:0} s - the job may still be running: its result will be in {companion.ResultFile(id)}"
                : $"no result for {id}: the companion did not take the request within 30 s - is the game running with a save loaded, and {(own ? "is the companion" : "are the companion and MCM Bridge")} enabled in this profile? (request withdrawn)");
        // a dump of named menus says so: 'live keys' and 'live page' lay it over the last whole one
        if (asked != null) result["asked"] = asked;
        Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
        AtomicFile.WriteAllText(keep, Companion.Hidden(result).ToJsonString(Json.Options));
        return (result, id, keep, null);
    }

    /// <summary>The way back from a write: an apply file with the old values. Returns its path, or null when there is
    /// nothing to set back.</summary>
    private static string? LiveUndoFile(Workspace ws, string id, JsonObject result, bool own, Action<string> say)
    {
        var (undo, cannot) = Companion.Undo(result);
        foreach (var c in cannot) say("  no way back: " + c);
        // an old value that is a password is not kept in a file, and 'live apply' would not send it
        foreach (var c in undo.ToList())
            if (Companion.Refused([c!.DeepClone()]) != null)
            {
                undo.Remove(c);
                say($"  no way back: {c["option"]?["label"] ?? c["option"]?["state"]}: its old value is a password or a key");
            }
        if (undo.Count == 0) return null;
        var back = Path.Combine(ws.StateDir, "live", id + ".undo.json");
        AtomicFile.WriteAllText(back, undo.ToJsonString(Json.Options));
        say($"undo ({undo.Count} option(s) back to the old value): concord live apply \"{back}\" --write{(own ? " --own" : "")}");
        return back;
    }

    private static List<SettingRow> LiveSheets(Workspace ws) => Sheets.AllStored(ws.StateDir).SelectMany(s => s.Settings).ToList();

    /// <summary>The dump a command reads: the named one (a file, or an id in state\live), else what the game last showed.</summary>
    private static (string File, JsonObject Dump)? LiveDump(Workspace ws, string? name)
    {
        if (name == null) return McmDumps.Current(ws.StateDir);
        var file = File.Exists(name) ? name : Path.Combine(ws.StateDir, "live", name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name : name + ".json");
        return McmDumps.Read(file) is { } dump ? (file, dump) : null;
    }

    private static string NoDump(Workspace ws, string? name) => name != null
        ? $"'{name}' is no dump: give a file, or an id in {Path.Combine(ws.StateDir, "live")}"
        : "no dump yet: start the game, load a save and run 'concord live dump' once";

    private static LiveKeys LiveKeysOf(Workspace ws, JsonObject? dump) =>
        new(dump, LiveSheets(ws), Json.Read<List<Binding>>(Path.Combine(ws.StateDir, "hotkeys.json")) ?? []);

    /// <summary>concord live keys [DUMP] [--json]: every key in the mod menus of the last dump, with who shares it. No game
    /// needed.</summary>
    private static int RunLiveKeys(Workspace ws, string? name, Dictionary<string, string> o)
    {
        if (LiveDump(ws, name) is not { } d) return Fail(NoDump(ws, name));
        var keys = LiveKeysOf(ws, d.Dump).All;
        var made = File.GetLastWriteTime(d.File).ToString("yyyy-MM-dd HH:mm");
        if (o.ContainsKey("json"))
        {
            Console.WriteLine(Json.Serialize(new { Dump = d.File, Made = made, Keys = keys }));
            return 0;
        }
        Console.WriteLine($"{keys.Count} keys in the mod menus, {keys.Count(k => k.Others.Count > 0)} of them shared (dump of {made})");
        foreach (var menu in keys.GroupBy(k => k.Menu).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine(menu.Key);
            foreach (var k in menu)
            {
                Console.WriteLine($"  {k.KeyName,-12} {(k.Page.Length > 0 ? k.Page + " / " : "")}{k.Label}{(k.Disabled ? " (greyed out)" : "")}{(k.Others.Count > 0 ? "  also: " + string.Join("; ", k.Others) : "")}");
                Console.WriteLine($"               \"{k.Id}\"");
            }
        }
        return 0;
    }

    /// <summary>concord live key SETTING --key NAME | --code N | --none [--write [--force]] [--own] [--json]: one key of a mod
    /// menu changed in the running game. Without --write it only reads: the key now, the new one, who else uses the new one.
    /// --write reads it all again and goes ahead only when it still is what that preview showed; then it reads the key back
    /// and leaves an undo file.</summary>
    private static int RunLiveKey(Workspace ws, List<string> a, Dictionary<string, string> o)
    {
        if (a.Count != 2 || new[] { "key", "code", "none" }.Count(o.ContainsKey) != 1)
            return Fail("usage: concord live key SETTING --key NAME | --code N | --none [--write] (SETTING: an id of 'concord live keys', or \"menu / option\")");
        var inst = InstanceOrNull(ws);
        if (inst?.IsVr == true) return Fail(Companion.NotForVr);
        int? to = null;
        if (!o.ContainsKey("none"))
        {
            to = o.TryGetValue("key", out var named) ? LiveKeys.Parse(named) : int.TryParse(o["code"], out var n) ? n : null;
            if (to == null) return Fail($"'{named ?? o["code"]}' is no key Concord knows. Keys are named as in 'concord hotkeys': F7, num 8, mouse 4");
            if (LiveKeys.Refuse(to.Value) is { } no) return Fail(no);
        }
        var keys = LiveKeysOf(ws, LiveDump(ws, null)?.Dump);
        var (target, why) = keys.Resolve(LiveKeys.MenuKey(Json.Read<JsonObject>(Path.Combine(ws.StateDir, "hotkeys-summary.json")), a[1]));
        if (target == null) return Fail(why!);
        if (!Companion.GameRunning()) return Fail("the game is not running - a menu's key can only be changed in the running game: start it, load a save, then run this again");
        var (own, write, json) = (LiveOwn(o), o.ContainsKey("write"), o.ContainsKey("json"));
        Action<string> say = json ? _ => { } : Console.WriteLine;
        var companion = new Companion(o.GetValueOrDefault("skse-logs"), inst);
        if (companion.NotInThisSession(own) is { } notStarted) return Fail(notStarted);
        var (st, versionNote) = LiveStatus(companion, own, say);
        if (own && Companion.OwnRefusal(st) is { } tooOld) return Fail(tooOld);
        if (write && Companion.WriteRefusal(st, versionNote, o.ContainsKey("force"), own) is { } refusal) return Fail(refusal);

        var changes = new JsonArray(target.To(to));
        if (LivePlace(companion, changes, own, say) is { } notPlaced) return Fail(notPlaced);
        // allow_fallback false: a key found by its label alone may be another one
        JsonObject Apply(bool dryRun) => new() { ["action"] = "apply", ["dry_run"] = dryRun, ["allow_fallback"] = false, ["changes"] = changes.DeepClone() };
        var (dry, _, _, none) = LiveJob(ws, companion, Apply(true), own, writes: false, o, say);
        if (dry == null) return Fail(none!);
        var now = keys.Preview(target, to, dry, own ? "own" : "bridge", DateTime.Now);
        var file = Path.Combine(ws.StateDir, "live", "key-preview.json");
        say($"{now.Menu} / {(now.Page.Length > 0 ? now.Page + " / " : "")}{now.Label}");
        say($"  now: {now.FromName}, new: {now.ToName}");
        if (now.To != null)
        {
            say($"  others on {now.ToName}: {(now.Others.Count > 0 ? string.Join("; ", now.Others) : "none that Concord knows")}");
            say($"  the game's own use of {now.ToName}: {(now.GameUses == null ? "not known (the companion gave no answer to it)" : now.GameUses.Count > 0 ? string.Join(", ", now.GameUses) : "none")}");
        }
        if (now.Problem != null) return Fail($"cannot change it: {now.Problem}");
        if (now.Status == "unchanged")
        {
            if (json) Console.WriteLine(Json.Serialize(new { Preview = now, Written = false }));
            else say("it is on that key already: nothing to do");
            return 0;
        }
        if (!write)
        {
            Json.Write(file, now);
            if (json) Console.WriteLine(Json.Serialize(new { Preview = now, Written = false }));
            else say("nothing changed yet. To change it, run the same command again with --write");
            return 0;
        }
        var seen = Json.Read<LiveKeyPreview>(file);
        if (seen == null) return Fail("nothing changed: look at the preview first (the same command without --write)");
        if (seen.Moved(now) is { } moved) return Fail($"nothing changed: {moved}. Run the command without --write for a new preview");
        File.Delete(file);  // one yes, one change
        var (result, id, keep, noResult) = LiveJob(ws, companion, Apply(false), own, writes: true, o, say);
        if (result == null) return Fail(noResult!);
        var done = (result["changes"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var status = done?["status"]?.ToString() ?? "";
        var undo = LiveUndoFile(ws, id, result, own, say);
        var problem = status == "set" ? null : done?["detail"]?.ToString() ?? result["error"]?.ToString() ?? result["stopped"]?.ToString()
            ?? (status == "set_unverified" ? "the menu shows another key after the change" : status.Length > 0 ? status : "no answer for this key");
        if (json)
            Console.WriteLine(Json.Serialize(new { Preview = now, Written = status == "set", Status = status, Problem = problem, Undo = undo, Result = keep }));
        else
            say(problem == null ? $"changed: {now.FromName} -> {now.ToName}, read back from the menu. Save the game to keep it"
                : $"not confirmed ({(status.Length > 0 ? status : "no status")}): {problem}. Look at the key in the game's menu");
        return problem == null ? 0 : 2;
    }

    /// <summary>The words of the menus' "$KEY" strings from the profile's translation files; null when the profile cannot be
    /// read (the page then has only the words the sheets know).</summary>
    private static Dictionary<string, string>? LiveTranslations(Workspace ws)
    {
        try
        {
            return ExtractContext.LoadTranslations(
                VirtualData.Build(ws.OpenProfile(new Instance(ws.Config.Instance)), new RunLog { Quiet = true }));
        }
        catch (Exception e)
        {
            Console.WriteLine($"some labels stay as the scripts have them: the mod list's translation files could not be read ({e.Message})");
            return null;
        }
    }

    /// <summary>Why --out may not write this file, or null: another kind of file, or one that is there and that Concord did not make.</summary>
    private static string? NotConcords(string file, string ending, Func<string, bool> made)
    {
        if (!file.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) return $"the file's name must end with {ending}";
        return File.Exists(file) && !made(File.ReadAllText(file)) ? $"{file} is there already and Concord did not make it. Pick another name" : null;
    }

    /// <summary>A list of changes for 'concord live apply': every entry names its menu.</summary>
    private static bool IsApplyFile(string text)
    {
        try { return JsonNode.Parse(text) is JsonArray a && a.All(x => x is JsonObject o && (o.ContainsKey("mcm_id") || o.ContainsKey("script"))); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>concord live page [DUMP] [--out FILE]: every mod setting on one page with a search box. No game needed.</summary>
    private static int RunLivePage(Workspace ws, string? name, string? outFile)
    {
        if (LiveDump(ws, name) is not { } d) return Fail(NoDump(ws, name));
        var (html, menus, settings) = McmPage.Build(d.Dump, LiveSheets(ws), File.GetLastWriteTime(d.File).ToString("yyyy-MM-dd HH:mm"), LiveTranslations(ws));
        if (settings == 0) return Fail($"{d.File} has no settings in it");
        var file = Path.GetFullPath(outFile ?? Path.Combine(ws.StateDir, "live", "settings.html"));
        if (NotConcords(file, ".html", text => text.Contains("<title>Mod settings</title>", StringComparison.Ordinal)) is { } no) return Fail(no);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        AtomicFile.WriteAllText(file, html);
        Console.WriteLine($"{menus} menus, {settings} settings -> {file}");
        return 0;
    }
}
