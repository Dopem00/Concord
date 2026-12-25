using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Concord.Core.Util;

/// <summary>JSON files: readable (indented, no needless escaping) and written atomically (temp file + replace), so an
/// interrupted run never leaves a half-written file behind.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The file's content, or default when it does not exist. A damaged file names itself in the error.</summary>
    public static T? Read<T>(string path) => Retrying(path, fs => JsonSerializer.Deserialize<T>(fs, For(path) ?? Options));

    // the workspaces that were copied or moved with their MO2 folder: root (with a separator at the end) and how to read there
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Key, JsonSerializerOptions Options)> Rebased = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>From now on, a path in a JSON file under root that lies in one of the from folders is read as the same path
    /// in the to folder. An undo record of a copied MO2 folder names files of the original: undone as written, it would
    /// change the original, not the copy. The files themselves stay as they are.</summary>
    public static void Rebase(string root, IReadOnlyList<string>? from, string to)
    {
        var at = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        if (from is not { Count: > 0 }) { Rebased.TryRemove(at, out _); return; }
        var key = at + "|" + string.Join("|", from) + ">" + to;
        if (Rebased.TryGetValue(at, out var had) && had.Key == key) return;
        var o = new JsonSerializerOptions(Options);
        o.Converters.Add(new PathRebaser(from, to));
        Rebased[at] = (key, o);
    }

    private static JsonSerializerOptions? For(string path) => Moved(path).Options;

    private static (string Key, JsonSerializerOptions? Options) Moved(string path)
    {
        if (Rebased.IsEmpty) return ("", null);
        var full = Path.GetFullPath(path);
        foreach (var (root, v) in Rebased)
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                !full[root.Length..].Equals("workspace.json", StringComparison.OrdinalIgnoreCase)) return v;   // names the folders themselves
        return ("", null);
    }

    private sealed class PathRebaser(IReadOnlyList<string> from, string to) : JsonConverter<string>
    {
        private readonly string[] _from = [.. from.Select(Path.TrimEndingDirectorySeparator).OrderByDescending(f => f.Length)];
        private readonly string _to = Path.TrimEndingDirectorySeparator(to);

        private string? Own(string? s)
        {
            if (s == null || s.Length < 3 || (s[1] != ':' && s[0] != '\\') || Under(s, _to)) return s;
            foreach (var f in _from)
                if (Under(s, f)) return _to + s[f.Length..];
            return s;
        }

        private static bool Under(string s, string folder)
        {
            if (s.Length < folder.Length || (s.Length > folder.Length && s[folder.Length] is not ('\\' or '/'))) return false;
            for (var i = 0; i < folder.Length; i++)
                if (char.ToUpperInvariant(s[i] == '/' ? '\\' : s[i]) != char.ToUpperInvariant(folder[i] == '/' ? '\\' : folder[i])) return false;
            return true;
        }

        public override string? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => Own(r.GetString());
        public override void Write(Utf8JsonWriter w, string v, JsonSerializerOptions o) => w.WriteStringValue(v);
        public override string ReadAsPropertyName(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => Own(r.GetString())!;
        public override void WriteAsPropertyName(Utf8JsonWriter w, string v, JsonSerializerOptions o) => w.WritePropertyName(v);
    }

    /// <summary>Reads a file another process may be replacing right now (readers take no lock; an older Concord build or
    /// another tool may still write in place): opened sharing read / write / delete, asked again twice after a short
    /// wait when the read fails, then a damaged file names itself instead of a crash.</summary>
    private static T? Retrying<T>(string path, Func<Stream, T?> read)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (!File.Exists(path)) return default;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return read(fs);
            }
            // a NullReferenceException is a bug, not a damaged file (Grok p181 2): it goes to the "a bug in Concord" handler
            catch (Exception e) when (e is JsonException or IOException && e is not FileNotFoundException && attempt < 2)
            {
                Thread.Sleep(250);
            }
            catch (JsonException e)
            {
                throw new InvalidDataException(DamagedText(path, "", e), e);
            }
        }
    }

    /// <summary>What is said about a damaged file. Never "delete it": an undo may need what is left of it.</summary>
    private static string DamagedText(string path, string where, JsonException e) => $"{path}{where} " +
        // whole JSON with a field of another kind is no damage: that is how a newer Concord may write it
        (e.Message.Contains("could not be converted", StringComparison.Ordinal)
            ? $"cannot be read by this version of Concord ({e.Message}). A newer version may have written it: use the newest Concord. If you already do, the file is damaged"
            : $"is damaged ({e.Message})") +
        (Path.GetFileName(Path.GetDirectoryName(path))?.EndsWith("-changes", StringComparison.OrdinalIgnoreCase) == true
            ? ", so Concord cannot take that change back by itself. Keep the file. Your other changes can still be undone"
            : ". Move it to another folder (do not delete it, an undo may need it), then run the step that writes it again");

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonSerializerOptions> OnlyOptions = new();

    /// <summary>The file's content with only the named top-level properties of T filled (C# names); the rest of the
    /// file is skipped by the reader, not built. For big files where a step needs one part (a mod catalog's menus).</summary>
    public static T? ReadOnly<T>(string path, params string[] keep)
    {
        if (!File.Exists(path)) return default;
        var (moved, own) = Moved(path);
        var opts = OnlyOptions.GetOrAdd(moved + "|" + typeof(T).FullName + "|" + string.Join(",", keep), _ => new JsonSerializerOptions(own ?? Options)
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
            {
                Modifiers =
                {
                    ti =>
                    {
                        if (ti.Type != typeof(T)) return;
                        for (var i = ti.Properties.Count - 1; i >= 0; i--)
                            if (ti.Properties[i].AttributeProvider is System.Reflection.MemberInfo m && !keep.Contains(m.Name))
                                ti.Properties.RemoveAt(i);
                    },
                },
            },
        });
        return Retrying(path, fs => JsonSerializer.Deserialize<T>(fs, opts));
    }

    private static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Compact);

    /// <summary>A deep copy through JSON.</summary>
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Compact), Options)!;

    public static void Write<T>(string path, T value) => AtomicFile.Write(path, fs => JsonSerializer.Serialize(fs, value, Options));

    /// <summary>Reads a file written by WriteLines (missing file = empty list): shared and asked again like Read
    /// (Grok p181 2), so a file being replaced or appended to by another process is read whole or named as damaged.</summary>
    public static List<T> ReadLines<T>(string path)
    {
        var options = For(path) ?? Options;
        for (var attempt = 0; ; attempt++)
        {
            var list = new List<T>();
            if (!File.Exists(path)) return list;
            var n = 0;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs);
                while (r.ReadLine() is { } line)
                {
                    n++;
                    if (line.Length > 0 && JsonSerializer.Deserialize<T>(line, options) is { } v) list.Add(v);
                }
                return list;
            }
            catch (Exception e) when (e is JsonException or IOException && e is not FileNotFoundException && attempt < 2)
            {
                Thread.Sleep(250);
            }
            catch (JsonException e)
            {
                throw new InvalidDataException(DamagedText(path, $" line {n}", e), e);
            }
        }
    }

    /// <summary>One JSON object per line (for big result sets: easy to stream, grep and append).</summary>
    public static void WriteLines<T>(string path, IEnumerable<T> rows)
    {
        AtomicFile.Write(path, fs =>
        {
            using var w = new StreamWriter(fs, new System.Text.UTF8Encoding(false), 1 << 16, leaveOpen: true) { NewLine = "\n" };
            foreach (var r in rows) w.WriteLine(JsonSerializer.Serialize(r, Compact));
        });
    }
}
