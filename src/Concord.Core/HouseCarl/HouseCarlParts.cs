namespace Concord.Core.HouseCarl;

/// <summary>A houseCARL question over a list of names that failed, asked again in halves until what fails is one name: one
/// plugin it stops over does not cost the answer for the other 3,000.</summary>
public static class HouseCarlParts
{
    /// <summary>Calls that may fail before it gives up. A plugin alone among 3,000 costs 12; one that ends the process costs a new
    /// start each time.</summary>
    private const int MaxRefused = 60, MaxDied = 16;
    /// <summary>This many failures and not one answer (all halves and quarters; for refusals, which cost no new start, all
    /// eighths too): it is not about a name in the list.</summary>
    private const int NoAnswerDied = 6, NoAnswerRefused = 14;

    /// <param name="first">Why the whole question failed: thrown when the parts do not work either.</param>
    /// <param name="ask">Asks the names of one part (its place in the list first), throws as CallTool does.</param>
    /// <param name="others">Other parts of the same check have their answers: when every name fails, that is an answer too.</param>
    /// <returns>The names without an answer, with houseCARL's reason: those that fail alone, and those near them when it gives up.</returns>
    public static Dictionary<string, string> Ask(IReadOnlyList<string> names, Exception first, Action<int, IReadOnlyList<string>> ask, bool others = false)
    {
        var alone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (refused, died, answered) = (0, 0, 0);
        // both halves before their quarters: with one bad name one of the two answers at once
        var todo = new Queue<(int At, int Count)>();
        void Halve(int at, int count)
        {
            todo.Enqueue((at, count / 2));
            todo.Enqueue((at + count / 2, count - count / 2));
        }
        if (names.Count > 1) Halve(0, names.Count);
        else if (others && names.Count == 1) alone[names[0]] = Said(first);
        var has = 0; // names with an answer
        while (todo.TryDequeue(out var part))
        {
            try
            {
                ask(part.At, names.Skip(part.At).Take(part.Count).ToList());
                answered++;
                has += part.Count;
            }
            catch (HouseCarlUnreadException) { has += part.Count; } // told already, each with its reason
            catch (Exception e) when (HouseCarlClient.PartsMayWork(e))
            {
                if (HouseCarlClient.HasDied(e)) died++; else refused++;
                if (answered == 0 && (died >= NoAnswerDied || refused >= NoAnswerRefused)) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
                if (died > MaxDied || refused > MaxRefused)
                {
                    // most of the list has its answer: the rest is named, not the whole check lost
                    if (has * 2 < names.Count) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
                    foreach (var (at, count) in todo.Prepend(part))
                        for (var i = at; i < at + count; i++) alone[names[i]] = "houseCARL failed too often near it, so it was not asked alone: " + Said(e);
                    return alone;
                }
                if (part.Count > 1) Halve(part.At, part.Count);
                else alone[names[part.At]] = Said(e);
            }
        }
        if (answered == 0 && !(others && alone.Count > 0))
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
        return alone;
    }

    /// <summary>The first line of a failure, about 300 characters.</summary>
    internal static string Said(Exception e)
    {
        var line = e.Message.Split('\n')[0].Trim();
        return line.Length > 300 ? line[..300].TrimEnd() + "..." : line;
    }
}
