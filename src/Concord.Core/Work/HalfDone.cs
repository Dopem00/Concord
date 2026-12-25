using Concord.Core.Setup;
using Concord.Core.Update;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Xfix;

namespace Concord.Core.Work;

/// <summary>What a stop (a crash, a power cut, the program ended by Task Manager) left half done, in plain words, with the
/// next step. Only reads; every change puts itself on record before it writes, so this finds it at the next start.</summary>
public static class HalfDone
{
    /// <summary>Next: the command that puts it right (null: nothing to do).</summary>
    public sealed record Item(string Text, string? Next);

    /// <param name="env">this PC's app settings; null: only the workspace</param>
    public static List<Item> Find(Workspace ws, AppEnv? env)
    {
        var list = new List<Item>();
        // one that cannot be read must not hide the others
        void Try(Action find)
        {
            try { find(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
        }
        // one another running Concord is at now is not half done
        void Add(string? say, int? pid, string record, string next)
        {
            if (say != null && !AtWork(pid, record)) list.Add(new(say + ".", next));
        }
        // read: how many records of the folder could be read; the damaged ones have no undo any more, so they are named
        void Damaged(string dir, int read)
        {
            if (Directory.Exists(dir) && Directory.GetFiles(dir, "*.json").Length != read) list.AddRange(DamagedIn(dir, ws.BackupsDir).Select(x => new Item(x, null)));
        }
        Try(() =>
        {
            var all = XfixWrite.Changes(ws.StateDir);
            foreach (var s in all) Add(XfixWrite.HalfDone(s), s.Pid, XfixWrite.FileOf(ws.StateDir, s.Id), $"concord xfix undo {s.Id} --apply");
            Damaged(XfixWrite.SessionsDir(ws.StateDir), all.Count);
        });
        Try(() =>
        {
            var all = PatchRefresh.Changes(ws.StateDir);
            foreach (var s in all) Add(PatchRefresh.HalfDone(s), s.Pid, PatchRefresh.FileOf(ws.StateDir, s.Id), $"concord patches undo {s.Id} --apply");
            Damaged(PatchRefresh.SessionsDir(ws.StateDir), all.Count);
        });
        Try(() =>
        {
            var all = LinkFix.Changes(ws.StateDir);
            foreach (var s in all) Add(LinkFix.HalfDone(s), s.Writing, LinkFix.FileOf(ws.StateDir, s.Id), $"concord fixit undo {s.Id} --apply");
            Damaged(LinkFix.SessionsDir(ws.StateDir), all.Count);
        });
        Try(() =>
        {
            var all = PluginUpdateApply.Changes(ws.StateDir);
            foreach (var s in all) Add(PluginUpdateApply.HalfDone(s), s.Writing, PluginUpdateApply.FileOf(ws.StateDir, s.Id), $"concord plugin undo {s.Id}");
            Damaged(PluginUpdateApply.SessionsDir(ws.StateDir), all.Count);
        });
        Try(() =>
        {
            var all = RedoApply.Changes(ws.StateDir);
            foreach (var s in all) Add(RedoApply.HalfDone(s), s.Writing, RedoApply.FileOf(ws.StateDir, s.Id), $"concord redo undo {s.Id} --yes");
            Damaged(RedoApply.SessionsDir(ws.StateDir), all.Count);
        });
        foreach (var kind in new[] { "mo2-changes", "setting-changes", "hotkey-changes" }) Try(() => Damaged(Path.Combine(ws.StateDir, kind), -1));
        Try(() => { if (Baselines.HalfDone(ws) is { } b) list.Add(new(b + ".", "concord update accept")); });
        Try(() => { if (env != null) list.AddRange(Connect.Stopped(env).Select(x => new Item(x.Text, x.Next))); });
        return list;
    }

    /// <summary>Another running Concord wrote this record and is still at it.</summary>
    public static bool AtWork(int? pid, string record) => pid is { } p && p != Environment.ProcessId && AtomicFile.Alive(p, File.GetLastWriteTimeUtc(record));

    /// <summary>The records in this folder that cannot be read, in plain words.</summary>
    public static List<string> DamagedIn(string dir, string backups) => !Directory.Exists(dir) ? [] : [.. Directory.GetFiles(dir, "*.json").Where(Broken).Select(f =>
        $"the record of a change cannot be read, so Concord cannot take that change back by itself: {f}. The files it saved before are in {backups}. Keep the file. To stop this line, move it to another folder.")];

    /// <summary>The file is there and is no JSON (empty or cut off after a power cut); one that is only in use is not.</summary>
    private static bool Broken(string file)
    {
        try { using var d = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file)); return false; }
        catch (System.Text.Json.JsonException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
