namespace Concord.Desktop.Bridge;

/// <summary>What the window may ask with "concord place": a place's name, grid numbers or cell ID, or the newest crash log or
/// save; with --world and --json. It never names a file or a folder, and the count over the whole list (--survey)
/// stays with the command line.</summary>
public static class PlacePolicy
{
    private const int Longest = 100;

    /// <summary>Throws the refusal when these words are not one of the window's questions.</summary>
    public static void Check(IReadOnlyList<string> args)
    {
        if (!Allowed(args)) throw new BridgeError("refused", "the window asks 'concord place' for one place by name, grid numbers or ID, or for the newest crash log or save");
    }

    public static bool Allowed(IReadOnlyList<string> args)
    {
        int names = 0, newest = 0;
        bool world = false, json = false;
        for (var i = 1; i < args.Count; i++)
            switch (args[i])
            {
                case "--json" when !json: json = true; break;
                case "--world" when !world && i + 1 < args.Count && Plain(args[i + 1]): world = true; i++; break;
                case "--crash" or "--save": newest++; break;
                default:
                    if (!Plain(args[i])) return false;
                    names++;
                    break;
            }
        // a word after --crash or --save would be read as the file's name
        return newest == 0 ? names > 0 : newest == 1 && names == 0 && !world;
    }

    private static bool Plain(string word) =>
        word.Trim().Length is > 0 and <= Longest && !word.StartsWith("--", StringComparison.Ordinal) && !word.Any(char.IsControl);
}
