using System.Text.Json;
using System.Text.Json.Nodes;
using Concord.Core.Util;

namespace Concord.Core.Work;

/// <summary>Which lists Concord worked with on this PC: a portable Mod Organizer can lie anywhere, and "Remove Concord's data"
/// never searches the disks for it.</summary>
public static partial class OwnData
{
    /// <summary>%LOCALAPPDATA%\Concord\lists.txt: one folder per line, a workspace or a Mod Organizer.</summary>
    private const string ListsNote = "lists.txt";

    /// <summary>The longest a command waits here: the note is not worth more.</summary>
    private static readonly TimeSpan RememberWait = TimeSpan.FromSeconds(2);

    /// <summary>Writes down folders that are not in the note yet. The note is a help only: no command fails over it.</summary>
    public static void Remember(params IEnumerable<string?> folders)
    {
        try
        {
            var home = Path.Combine(UserFolders.LocalAppData(), "Concord");
            var file = Path.Combine(home, ListsNote);
            var known = new HashSet<string>(Noted(home), StringComparer.OrdinalIgnoreCase);
            var add = folders.OfType<string>().Select(f => f.Trim()).Where(f => f.Length > 0 && f.IndexOfAny(['\r', '\n']) < 0 && Path.IsPathFullyQualified(f))
                .Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f))).Where(known.Add).ToList();
            if (add.Count == 0) return;
            Directory.CreateDirectory(home);
            // added, never written anew, one program at a time: two commands at once lose nothing. A line that was cut off gets its end
            var since = System.Diagnostics.Stopwatch.StartNew();
            using var turn = Turn(file);
            var mine = false;
            try { mine = turn?.WaitOne(RememberWait) == true; }
            catch (AbandonedMutexException) { mine = true; }   // the one before was stopped
            try
            {
                // the one before may have written the same folder
                add.RemoveAll(new HashSet<string>(Noted(home), StringComparer.OrdinalIgnoreCase).Contains);
                if (add.Count == 0) return;
                while (true)
                    try
                    {
                        using var f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                        var cut = f.Length > 0 && f.Seek(-1, SeekOrigin.End) >= 0 && f.ReadByte() != '\n';
                        f.Seek(0, SeekOrigin.End);
                        f.Write(System.Text.Encoding.UTF8.GetBytes((cut ? "\r\n" : "") + string.Concat(add.Select(a => a + "\r\n"))));
                        return;
                    }
                    catch (IOException) when (since.Elapsed < RememberWait) { Thread.Sleep(10); }
            }
            finally { if (mine) turn!.ReleaseMutex(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    /// <summary>The queue for the note: Windows lets the waiting commands in one after the other, so none is passed over again and
    /// again. null: there is none (a Concord run as administrator made it), then only the file itself is waited for.</summary>
    private static Mutex? Turn(string file)
    {
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file.ToUpperInvariant())))[..16];
        try { return new Mutex(false, @"Local\ConcordLists" + name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException) { return null; }
    }

    private static string[] Noted(string home) => Text(Path.Combine(home, ListsNote))?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>The Mod Organizers in the note on houseCARL's setup.</summary>
    private static List<string> BoundInstances(string home)
    {
        try
        {
            return Text(Path.Combine(home, BindingNote)) is { } t && JsonNode.Parse(t) is JsonObject o
                ? [.. o.Select(kv => (kv.Value as JsonObject)?["instance"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().Where(s => s.Length > 0)] : [];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return []; }
    }
}
