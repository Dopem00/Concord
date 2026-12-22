using System.Text.Json;
using System.Text.Json.Nodes;

namespace Concord.Desktop.Bridge;

/// <summary>Reads files of one workspace for the page, and nothing outside it (DESIGN 8 "read(stateFile)"; the same rule
/// as Concord's InWorkspace). A path from the page is relative to the workspace root; refused: an absolute or UNC path, a
/// drive or stream name (':'), any '..' part, a Windows device name, a temporary file of an atomic write, and a path
/// that passes through a link or junction inside the workspace (it could lead out). Files are opened with full sharing,
/// so a reader never blocks Concord's rename, and a read that meets the rename is tried again.</summary>
public sealed class WorkspaceReader(string root)
{
    public const long MaxBytes = 64L << 20;

    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>The full path of a workspace-relative path, or a BridgeError("outside-workspace") saying why not. An empty
    /// path is the root itself (for list).</summary>
    public string Resolve(string relative)
    {
        if (relative.Contains('\0') || relative.Contains(':')) throw Outside(relative, "a drive or stream name");
        if (relative.StartsWith('\\') || relative.StartsWith('/') || Path.IsPathRooted(relative)) throw Outside(relative, "an absolute path");
        var parts = relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts)
        {
            if (p.Trim() is ".." or ".") throw Outside(relative, "'..' or '.'");
            if (Devices.Contains(p.Split('.')[0].TrimEnd(' '))) throw Outside(relative, "a device name");
            if (p.EndsWith(' ') || p.EndsWith('.')) throw Outside(relative, "a name ending in a space or dot");
        }
        if (parts.Length > 0 && FileUtil.IsTemp(parts[^1])) throw new BridgeError("temp-file", $"'{relative}' is a temporary file of a write in progress");
        var full = Path.GetFullPath(Path.Combine([Root, .. parts]));
        if (!string.Equals(full, Root, StringComparison.OrdinalIgnoreCase) &&
            !full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw Outside(relative, "it leads out of the workspace");
        // a link or junction under the root could point anywhere; the root itself may be one (an MO2 folder on a junction)
        var at = Root;
        foreach (var p in parts)
        {
            at = Path.Combine(at, p);
            if (!Path.Exists(at)) break;
            if (File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint)) throw Outside(relative, "it passes through a link or junction");
        }
        return full;
    }

    private BridgeError Outside(string relative, string why) =>
        new("outside-workspace", $"'{relative}' is refused: {why}; the window reads only inside {Root}");

    /// <summary>One file: JSON files parsed (the page gets the object), other files as text. Missing: "not-found".</summary>
    public JsonObject Read(string relative)
    {
        var full = Resolve(relative);
        if (Directory.Exists(full)) throw new BridgeError("is-folder", $"'{relative}' is a folder: use list");
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var info = new FileInfo(full);
                if (!info.Exists) throw new BridgeError("not-found", $"'{relative}' does not exist (yet)");
                if (info.Length > MaxBytes) throw new BridgeError("too-big", $"'{relative}' is {info.Length >> 20} MB; the window reads files up to {MaxBytes >> 20} MB");
                string text;
                using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs, detectEncodingFromByteOrderMarks: true))
                    text = r.ReadToEnd();
                var o = new JsonObject { ["path"] = relative.Replace('/', '\\'), ["modified"] = info.LastWriteTimeUtc.ToString("o"), ["bytes"] = info.Length };
                if (full.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    o["kind"] = "json";
                    o["json"] = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                }
                else
                {
                    o["kind"] = "text";
                    o["text"] = text;
                }
                return o;
            }
            catch (Exception e) when (e is (IOException and not FileNotFoundException and not DirectoryNotFoundException) or JsonException && attempt < 5)
            {
                // the file was being replaced (a rename between the size check and the read) or was locked a moment
                Thread.Sleep(100);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { throw new BridgeError("not-found", $"'{relative}' does not exist (yet)"); }
            catch (JsonException e) { throw new BridgeError("bad-json", $"'{relative}' is not valid JSON: {e.Message}"); }
            catch (IOException e) { throw new BridgeError("read-failed", $"'{relative}' could not be read: {e.Message}"); }
        }
    }

    /// <summary>A folder's entries, temporary files left out, folders first, then by name.</summary>
    public JsonArray List(string relative)
    {
        var full = Resolve(relative);
        if (!Directory.Exists(full)) throw new BridgeError("not-found", $"no folder '{relative}' (yet)");
        var list = new JsonArray();
        foreach (var e in new DirectoryInfo(full).EnumerateFileSystemInfos()
                     .Where(e => !FileUtil.IsTemp(e.Name))
                     .OrderBy(e => e is FileInfo).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(new JsonObject
            {
                ["name"] = e.Name,
                ["folder"] = e is DirectoryInfo,
                ["bytes"] = e is FileInfo f ? f.Length : null,
                ["modified"] = e.LastWriteTimeUtc.ToString("o"),
            });
        }
        return list;
    }

    /// <summary>Whether a full path (from Concord's output, or a folder to open) is inside the workspace.</summary>
    public bool Contains(string fullPath)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fullPath));
        return string.Equals(full, Root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
