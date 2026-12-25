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
            for (var attempt = 0; ; attempt++)
                try
                {
                    using var f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                    var cut = f.Length > 0 && f.Seek(-1, SeekOrigin.End) >= 0 && f.ReadByte() != '\n';
                    f.Seek(0, SeekOrigin.End);
                    f.Write(System.Text.Encoding.UTF8.GetBytes((cut ? "\r\n" : "") + string.Concat(add.Select(a => a + "\r\n"))));
                    return;
                }
                catch (IOException) when (attempt < 50) { Thread.Sleep(10); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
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
