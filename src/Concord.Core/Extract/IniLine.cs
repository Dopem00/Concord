using System.Text.RegularExpressions;

namespace Concord.Core.Extract;

/// <summary>One line of an INI file, read the same way by extraction (ConfigExtractor, the MCM Helper defaults) and by
/// delivery (ConfigPatcher), so a key is addressed by the same "Section.Key" in both. A section header may carry a
/// trailing comment ("[Player] ; you"). A same-line comment starts at a ';' or '#' after a space or tab, outside a
/// quoted value ("1.0\t; seconds", "1 # flag", but not "\"x ; y\""). Value indexes are into the raw line.</summary>
public sealed record IniLine(IniLineKind Kind, string Section, string Key, int ValueStart, int ValueEnd, string? Comment)
{
    private static readonly Regex Header = new(@"^\[(.+?)\]\s*(?:[;#].*)?$", RegexOptions.CultureInvariant);

    /// <summary>The value text (no surrounding blanks, no same-line comment) - only for <see cref="IniLineKind.Key"/>.</summary>
    public string Value(string raw) => Kind == IniLineKind.Key ? raw[ValueStart..ValueEnd] : "";

    public static IniLine Parse(string raw)
    {
        var t = raw.Trim();
        if (t.Length == 0) return new(IniLineKind.Blank, "", "", 0, 0, null);
        if (t[0] is ';' or '#') return new(IniLineKind.Comment, "", "", 0, 0, null);
        if (t[0] == '[' && Header.Match(t) is { Success: true } h) return new(IniLineKind.Section, h.Groups[1].Value.Trim(), "", 0, 0, null);
        var eq = raw.IndexOf('=');
        if (eq < 0 || raw[..eq].Trim().Length == 0) return new(IniLineKind.Other, "", "", 0, 0, null);
        var start = eq + 1;
        while (start < raw.Length && char.IsWhiteSpace(raw[start])) start++;
        var c = CommentStart(raw, start);
        var end = c >= 0 ? c : raw.Length;
        while (end > start && char.IsWhiteSpace(raw[end - 1])) end--;
        var comment = c >= 0 ? raw[(c + 1)..].Trim() : null;
        return new(IniLineKind.Key, "", raw[..eq].Trim(), start, end, comment);
    }

    /// <summary>Index of the ';' / '#' that starts a same-line comment in raw[from..], or -1: it follows a space or tab
    /// inside the value and is outside double quotes (a single quote counts only when it opens the value - "Don't ; x").</summary>
    public static int CommentStart(string raw, int from)
    {
        char? q = null;
        for (var i = from; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (q != null) { if (ch == q) q = null; continue; }
            if (ch == '"' || (ch == '\'' && i == from)) q = ch;
            else if (ch is ';' or '#' && i > from && raw[i - 1] is ' ' or '\t') return i;
        }
        return -1;
    }

    /// <summary>"Section.Key", or the bare key before the first section.</summary>
    public static string Flat(string section, string key) => section.Length > 0 ? section + "." + key : key;
}

public enum IniLineKind { Blank, Comment, Section, Key, Other }
