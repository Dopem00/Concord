using System.Text.RegularExpressions;

namespace Concord.Core.Mo2;

/// <summary>Minimal INI reader for MO2's files (ModOrganizer.ini, meta.ini). Section and key names are case-insensitive.
/// MO2 writes some values as Qt "@ByteArray(...)" with doubled backslashes; <see cref="Get"/> unwraps them.</summary>
public sealed partial class IniFile
{
    private readonly Dictionary<string, Dictionary<string, string>> _data = new(StringComparer.OrdinalIgnoreCase);

    public static IniFile Load(string path)
    {
        var ini = new IniFile();
        var section = "";
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            // "[General] ; note" in a hand-edited file is still [General]
            if (line[0] == '[' && Header().Match(line) is { Success: true } h)
            {
                section = h.Groups[1].Value.Trim();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            if (!ini._data.TryGetValue(section, out var sec))
                ini._data[section] = sec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            sec[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return ini;
    }

    public string? Get(string section, string key) =>
        _data.TryGetValue(section, out var sec) && sec.TryGetValue(key, out var v) ? Value(v) : null;

    /// <summary>A value as Qt's QSettings writes it: quotes, backslash escapes, \xHH for anything not plain ASCII (a
    /// character code - Qt escapes a hex digit that follows one, so reading hex digits greedily is safe), and
    /// @ByteArray(...) holding bytes - MO2 puts UTF-8 text there ("@ByteArray(T\xc3\xbcrk\xc3\xa7e)" = "Türkçe").</summary>
    public static string Value(string raw)
    {
        var v = raw.Trim();
        if (v.Length >= 2 && v[0] == '"' && v[^1] == '"') v = v[1..^1];
        var sb = new System.Text.StringBuilder(v.Length);
        for (var i = 0; i < v.Length; i++)
        {
            if (v[i] != '\\' || i + 1 >= v.Length) { sb.Append(v[i]); continue; }
            var c = v[++i];
            switch (c)
            {
                case 'x':
                {
                    var j = i + 1;
                    while (j < v.Length && j - i <= 4 && Uri.IsHexDigit(v[j])) j++;
                    if (j == i + 1) { sb.Append('x'); break; }
                    sb.Append((char)Convert.ToInt32(v[(i + 1)..j], 16));
                    i = j - 1;
                    break;
                }
                case '\\' or '"' or '\'' or '?': sb.Append(c); break;
                // \n, \t ... stay as written: a hand-edited path with single backslashes ("C:\Games\new list") must
                // survive, and MO2's paths and names never need a control character
                default: sb.Append('\\').Append(c); break;
            }
        }
        var s = sb.ToString();
        var m = ByteArray().Match(s);
        // the bytes come back as characters 0-255: their UTF-8 text
        return m.Success ? System.Text.Encoding.UTF8.GetString(m.Groups[1].Value.Select(ch => (byte)ch).ToArray()) : s;
    }

    [GeneratedRegex(@"^\[(.+?)\]\s*(?:[;#].*)?$")]
    private static partial Regex Header();

    [GeneratedRegex(@"^@ByteArray\((.*)\)$", RegexOptions.Singleline)]
    private static partial Regex ByteArray();
}
