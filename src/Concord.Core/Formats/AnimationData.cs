using System.Text;

namespace Concord.Core.Formats;

/// <summary>How many animations of each body ('DefaultMale') hold a moment of one kind ('HitFrame'), read from
/// animationdatasinglefile.txt. Whole = false: the file breaks off or does not follow its own counts.</summary>
public sealed record AnimationEvents(Dictionary<string, int> PerBody, bool Whole)
{
    /// <summary>The file: the number of bodies and their names; then for each body a counted block of lines ("1", its files,
    /// "1" when it moves, then its animations: name, id, speed, two crop times, the events, an empty line) and, when it
    /// moves, a second counted block.</summary>
    public static AnimationEvents Read(byte[] file, string moment)
    {
        var lines = Encoding.Latin1.GetString(file).Split('\n');
        var per = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        string Line(int at) => at < lines.Length ? lines[at].TrimEnd('\r') : "";
        bool Count(int at, out int n) => int.TryParse(Line(at).Trim(), out n) && n >= 0 && n <= lines.Length;

        if (!Count(i++, out var bodies)) return new(per, false);
        var names = Enumerable.Range(1, bodies).Select(k => Path.GetFileNameWithoutExtension(Line(k).Trim())).ToList();
        i += bodies;
        foreach (var name in names)
        {
            if (!Count(i++, out var length) || i + length > lines.Length) return new(per, false);
            var (at, end) = (i, i + length);
            i = end;
            var hits = 0;
            if (length > 0 && Line(at).Trim() == "1")
            {
                if (!Count(at + 1, out var files) || at + 2 + files >= end) return new(per, false);
                var moves = Line(at + 2 + files).Trim() == "1";
                for (at += 3 + files; at < end;)
                {
                    if (Line(at).Length == 0) { at++; continue; }
                    if (!Count(at + 5, out var events) || at + 6 + events > end) return new(per, false);
                    if (Enumerable.Range(at + 6, events).Any(e => Line(e).StartsWith(moment + ":", StringComparison.OrdinalIgnoreCase))) hits++;
                    at += 6 + events;
                }
                if (moves)
                {
                    if (!Count(i++, out var motion) || i + motion > lines.Length) return new(per, false);
                    i += motion;
                }
            }
            per[name] = hits;
        }
        return new(per, true);
    }
}
