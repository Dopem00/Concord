using System.Text;

namespace Concord;

/// <summary>The program's output for the window: a JSON answer comes on one line. Concord prints JSON with a line for every
/// value, good to read in a console; the window gets every line as a message of its own, and on a list of 4,200 mods the
/// dark face answer had 256,645 of them (24 Dec 2026). One place for every command, so a new one cannot forget it. The
/// window asks for it with CONCORD_JSON=line; a console, a script and the AI tools see no difference.</summary>
internal sealed class OneLineJson(TextWriter to) : TextWriter
{
    public const string Variable = "CONCORD_JSON";

    /// <summary>After Console.OutputEncoding is set: setting it makes Console.Out anew.</summary>
    public static void UseIfAsked()
    {
        if (Environment.GetEnvironmentVariable(Variable) == "line") Console.SetOut(new OneLineJson(Console.Out));
    }

    /// <summary>Indented JSON without its line breaks and indents; every other text as it is. Indented JSON starts with a
    /// bracket and a line break, which no report of Concord does, and a line break inside a JSON text is always written as
    /// \n, so each real one is only layout.</summary>
    public static string? Join(string? s)
    {
        if (s == null || s.Length < 4 || s[0] is not ('{' or '[') || s[1] is not ('\r' or '\n')) return s;
        var end = s.AsSpan().TrimEnd("\r\n").Length;
        var b = new StringBuilder(end);
        for (var i = 0; i < end;)
        {
            var stop = s.AsSpan(i, end - i).IndexOfAny('\r', '\n');
            if (stop < 0) stop = end - i;
            b.Append(s, i, stop);
            for (i += stop; i < end && s[i] is '\r' or '\n';) i++;
            while (i < end && s[i] == ' ') i++;
        }
        return b.Append(s, end, s.Length - end).ToString();
    }

    public override Encoding Encoding => to.Encoding;
    public override void Write(char value) => to.Write(value);
    public override void Write(char[] buffer, int index, int count) => to.Write(buffer, index, count);
    public override void Write(ReadOnlySpan<char> buffer) => to.Write(buffer);
    public override void Write(string? value) => to.Write(Join(value));
    public override void WriteLine() => to.WriteLine();
    public override void WriteLine(string? value) => to.WriteLine(Join(value));
    public override void Flush() => to.Flush();
}
