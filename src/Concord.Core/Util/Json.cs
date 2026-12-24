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
    public static T? Read<T>(string path) => Retrying(path, fs => JsonSerializer.Deserialize<T>(fs, Options));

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
    private static string DamagedText(string path, string where, JsonException e) => $"{path}{where} is damaged ({e.Message})" +
        (Path.GetFileName(Path.GetDirectoryName(path))?.EndsWith("-changes", StringComparison.OrdinalIgnoreCase) == true
            ? ", so Concord cannot take that change back by itself. Keep the file. Your other changes can still be undone"
            : ". Move it to another folder (do not delete it, an undo may need it), then run the step that writes it again");

    /// <summary>The records of a folder that cannot be read (empty or cut off after a power cut), each with what to say.</summary>
    public static List<string> Damaged<T>(string dir)
    {
        var l = new List<string>();
        foreach (var f in Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json") : [])
            try { Read<T>(f); }
            catch (InvalidDataException e) { l.Add(e.Message); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return l;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, JsonSerializerOptions> OnlyOptions = new();

    /// <summary>The file's content with only the named top-level properties of T filled (C# names); the rest of the
    /// file is skipped by the reader, not built. For big files where a step needs one part (a mod catalog's menus).</summary>
    public static T? ReadOnly<T>(string path, params string[] keep)
    {
        if (!File.Exists(path)) return default;
        var opts = OnlyOptions.GetOrAdd(typeof(T).FullName + "|" + string.Join(",", keep), _ => new JsonSerializerOptions(Options)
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
                    if (line.Length > 0 && JsonSerializer.Deserialize<T>(line, Options) is { } v) list.Add(v);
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
