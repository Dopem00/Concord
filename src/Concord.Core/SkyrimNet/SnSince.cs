namespace Concord.Core.SkyrimNet;

/// <summary>Another program wrote the file between Concord's look at it and its write: nothing was written.</summary>
internal sealed class WrittenMeanwhile(string file) : InvalidOperationException($"nothing changed: another program wrote {file} just now. Concord left it as it is; look at the new preview and try again");

/// <summary>SkyrimNet writes its settings files itself, so one can be another file by the time the player wants a change
/// back. Then an undo stops, says so, and asks for a yes of its own: the token names the file exactly as it is now, and a
/// file written once more no longer fits it.</summary>
public static class SnSince
{
    public static string Token(string sha) => sha[..12];

    public static bool IsToken(string? s) => s is { Length: 12 } && s.All(char.IsAsciiHexDigitLower);

    /// <summary>Only Concord wrote the file since: its own changes and undos lead from the one state to the other.
    /// A step without its old state (a change made by an older Concord) leads nowhere, so the player is asked.</summary>
    public static bool OnlyOurs(string? from, string now, IEnumerable<(string? Before, string? After)> steps)
    {
        if (from == null) return false;
        var seen = new HashSet<string> { from };
        var left = steps.Where(s => s.Before != null && s.After != null).ToList();
        while (!seen.Contains(now))
        {
            var next = left.Where(s => seen.Contains(s.Before!)).ToList();
            if (next.Count == 0) return false;
            left.RemoveAll(next.Contains);
            seen.UnionWith(next.Select(s => s.After!));
        }
        return true;
    }

    /// <summary>What the player is told before the second yes; what = "setting" or "key".</summary>
    public static string Text(string rel, string what) =>
        $"{Path.GetFileName(rel)} has changed since: SkyrimNet, another program or another page of Concord wrote it. Only this one {what} goes back. Everything else in the file stays as it is now.";

    /// <summary>Stops an undo that has no yes for the file as it is now. token null = nothing to ask.</summary>
    public static void Ask(string? token, string? seen, string rel, string what, string command)
    {
        if (token == null || token.Equals(seen, StringComparison.OrdinalIgnoreCase)) return;
        throw new InvalidOperationException($"nothing undone yet: {(seen == null ? "" : "the file was written once more since you looked. ")}{Text(rel, what)} If you want that: {command} --changed {token}");
    }
}
