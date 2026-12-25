using System.Text.Json.Nodes;

namespace Concord.Desktop.Bridge;

/// <summary>Settings > Concord's data: Start fresh and Remove Concord's data. concord.exe finds, shows and removes; the
/// window sees to it that nothing of its own runs meanwhile and that nothing is written back afterwards.</summary>
public sealed partial class BridgeHost
{
    /// <summary>Remove Concord's data is done: this window only shows what it says and closes.</summary>
    internal volatile bool Removed;
    /// <summary>The same for the error log, which has no host at hand; only the real settings folder counts.</summary>
    internal static volatile bool DataRemoved;
    /// <summary>Data goes right now.</summary>
    private int _owning;
    /// <summary>A window without settings that has not had a list yet.</summary>
    private bool _firstList;

    /// <summary>What writes, or starts something that writes.</summary>
    private static readonly IReadOnlySet<string> Writing = new HashSet<string>
    {
        "run", "settings.set", "settings.pickTool", "settings.clearTool", "workspace.use", "runs.remember", "pickFolder", "drop.route", "logs.pick", "logs.reset", "own.do",
    };

    private void OwnGate(string type)
    {
        if (Removed && type != "own.close") throw new BridgeError("removed", "Concord's data was removed; close this window");
        if (Volatile.Read(ref _owning) > 0 && Writing.Contains(type)) throw new BridgeError("busy", "Concord is moving its data to the Recycle Bin; wait a moment");
    }

    private static (string Scope, bool KeepUndo, bool Decisions) OwnAsked(Request r) =>
        (r.Need("scope") is var s and ("fresh" or "remove") ? s : throw new BridgeError("bad-field", "scope is fresh or remove"),
            r.Body["keepUndo"] is null || r.Bool("keepUndo"), r.Bool("decisions"));

    private string? OwnRoot(string scope) => Settings.Workspace?.Root ?? (scope == "fresh" ? throw new BridgeError("no-workspace", "pick a Mod Organizer profile first") : null);

    /// <summary>A check of this window that runs or waits stops it; its short reads are waited for.</summary>
    private async Task OwnFreeAsync()
    {
        for (var i = 0; ; i++)
        {
            // a check that just ended leaves the list, and gives its turn back, a moment after it said so: up to a second
            if (!_waiting.IsEmpty || i >= 10 && _runs.Values.Any(x => x.Track) || AdoptedStillRunning() != null)
                throw new BridgeError("busy", "a check is still running. Wait until it is done, or stop it, then try again");
            bool reads;
            lock (_asked) reads = _asked.Count > 0;
            if (!reads && _runs.IsEmpty && !_queue.Busy && !_pluginQueue.Busy && !_perfQueue.Busy) return;
            if (i >= 100) throw new BridgeError("busy", "Concord is still reading your list. Try again in a moment");
            await Task.Delay(100).ConfigureAwait(false);
        }
    }

    private async Task<JsonObject> OwnShowAsync(Request r)
    {
        var (scope, keepUndo, decisions) = OwnAsked(r);
        var root = OwnRoot(scope);
        await OwnFreeAsync().ConfigureAwait(false);
        return await _cli.OwnAsync(scope, root, keepUndo, decisions, null).ConfigureAwait(false);
    }

    private async Task<JsonObject> OwnDoAsync(Request r)
    {
        var (scope, keepUndo, decisions) = OwnAsked(r);
        var token = r.Need("token");
        var root = OwnRoot(scope);
        if (Interlocked.CompareExchange(ref _owning, 1, 0) != 0) throw new BridgeError("busy", "Concord is moving its data to the Recycle Bin; wait a moment");
        try
        {
            await OwnFreeAsync().ConfigureAwait(false);
            // the watcher holds the folder open
            _watcher?.Dispose();
            _watcher = null;
            var done = await _cli.OwnAsync(scope, root, keepUndo, decisions, token).ConfigureAwait(false);
            if (scope == "remove" && done["state"]?.GetValue<string>() is ("done" or "partly"))
            {
                Removed = true;
                if (_o.SettingsPath == null) DataRemoved = true;
            }
            return done;
        }
        finally
        {
            if (!Removed) HandOver(OpenWorkspace());
            Volatile.Write(ref _owning, 0);
        }
    }

    private object OwnClose()
    {
        if (!Removed) throw new BridgeError("refused", "only after Concord's data was removed");
        _ui.CloseWindow();
        return new { closing = true };
    }

    /// <summary>"Concord already knows this list": told once, with the first list of a window that has no settings (a
    /// reinstall, a deleted AppData folder) when Concord has looked at that list before.</summary>
    private JsonObject? TakeKnown()
    {
        if (!_firstList || Settings.Workspace is not { } w) return null;
        _firstList = false;
        var looked = Path.Combine(w.Root, "state", "inventory.json");
        if (!File.Exists(Path.Combine(w.Root, "workspace.json")) || !File.Exists(looked)) return null;
        return new JsonObject { ["instance"] = w.Instance, ["profile"] = w.Profile, ["at"] = File.GetLastWriteTime(looked).ToString("s") };
    }
}
