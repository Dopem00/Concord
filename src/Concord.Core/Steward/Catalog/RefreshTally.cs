namespace Concord.Core.Steward.Catalog;

/// <summary>What an add / refresh came to, page by page: saved now, already up to date (nothing to ask), not saved, and
/// why not in plain words. The command's exit code and the window's message read this: an add that saved nothing because
/// Nexus did not answer ended like a finished one, and the window said "saved" (review 22 Dec, S3).</summary>
public sealed record RefreshTally(int Saved, int UpToDate, int NotSaved, string? Why)
{
    /// <summary>The line the text answer ends with.</summary>
    public string Line => $"result: {Saved} page(s) saved now, {UpToDate} already up to date, {NotSaved} not saved{(Why is null ? "" : $" ({Why})")}";

    internal static RefreshTally Of(RefreshResult r, RefreshMode mode, int budget)
    {
        int saved = 0, upToDate = 0;
        var why = new List<string>();
        foreach (var p in r.Pages)
        {
            if (p.ServedFrom == "fetch") saved++;
            else if (Current(p, mode)) upToDate++;
            else if (WhyNot(p, mode, budget) is var w && !why.Contains(w)) why.Add(w);
        }
        return new RefreshTally(saved, upToDate, r.Pages.Count - saved - upToDate, why.Count == 0 ? null : string.Join("; ", why));
    }

    /// <summary>Nothing was asked because the saved copy is young enough, or another Concord had just read the page.</summary>
    private static bool Current(PageResult p, RefreshMode mode) =>
        p.Provenance.State == PageState.Fresh &&
        (mode == RefreshMode.IfStale || p.RequestsAttempted == 0 && Note(p).StartsWith("another writer refreshed", StringComparison.Ordinal));

    private static string Note(PageResult p) => p.Provenance.Note ?? "";

    private static string WhyNot(PageResult p, RefreshMode mode, int budget)
    {
        if (p.Provenance.State == PageState.UnsupportedSchema) return "the saved copy was written by another version of Concord and was left as it is";
        if (mode == RefreshMode.Offline) return "--refresh offline: Nexus was not asked";
        if (Note(p) == NexusPost.OfflineSentence) return "Concord is offline, so Nexus was not asked";
        if (Note(p).StartsWith("locked-by-another-writer", StringComparison.Ordinal)) return "another Concord was using the saved page";
        return (p.Provenance.LastAttempt?.Kind ?? p.Provenance.LastAttempt?.Outcome) switch
        {
            "offline" => "Nexus did not answer: no connection",
            "timeout" => "Nexus did not answer in time",
            "rate-limited" => "Nexus is limiting requests now, try again later",
            "http-error" or "graphql-error" => "Nexus answered with an error, try again later",
            "unreadable" or "incomplete" => "Nexus's answer could not be read whole, try again later",
            "not-found" or "forbidden" => "Nexus shows no such page: hidden, deleted or another game",
            "budget-exhausted" => $"the limit of {budget} request(s) for one run was reached, run it again for the rest",
            "store-write" => "the answer could not be written to the saved pages folder",
            var kind => $"Nexus did not answer{(kind is null ? "" : ": " + kind)}",
        };
    }
}
