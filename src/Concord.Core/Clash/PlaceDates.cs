using System.Globalization;
using Concord.Core.Work;

namespace Concord.Core.Clash;

/// <summary>When each change of a place came into this list, in words, and what changed since a time. The page says the same
/// sentences (web/full/place/page.js): both are tested with web/full/tests/place_dates.json.</summary>
public static class PlaceDates
{
    public const string Blind = "This cannot see changed game settings, what happened inside your save, or scripts that name no place.";
    private const int Named = 5, GoneKept = 20;

    /// <summary>Puts the dates on the rows of an answer. Reads the folders of the mods, not their plugins.</summary>
    public static PlaceAnswer Fill(PlaceAnswer a, PlaceIndex index, Func<ListDates> open, string? myGames = null)
    {
        if (a.Place == null) return a;
        var dates = open();
        var rows = a.Kinds.SelectMany(k => k.Rows).ToList();
        var here = rows.Select(r => r.Plugin).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = dates.Of([.. index.Plugins.Where(p => here.Contains(p.Name)).Select(p => (p.Name, p.Mod, p.Path))]);
        foreach (var r in rows)
        {
            if (!known.TryGetValue(r.Plugin, out var d)) continue;
            (r.Dates, r.NoDate) = (d.Changes, d.Why);
            r.DateSay = d.Changes.Count > 0 ? Say(d.Changes[0], null) : $"date not known: {d.Why}";
        }
        dates.Save();
        a.LastPlayed = dates.Played(myGames);
        a.ListsFrom = dates.ListsFrom;
        a.Gone = [.. dates.Gone().Take(GoneKept)];
        a.DateNotes = dates.Notes;
        return a;
    }

    /// <summary>Newest change first; the rows without a date after them, what is lost first.</summary>
    public static IEnumerable<PlaceRow> Newest(IEnumerable<PlaceRow> rows) => rows
        .OrderByDescending(r => r.Dates.Count > 0 ? r.Dates[0].When : DateTime.MinValue)
        .ThenBy(r => r.Dates.Count > 0 ? 0 : Array.IndexOf([PlaceRow.Lost, PlaceRow.Partly, PlaceRow.Hides, PlaceRow.Used, PlaceRow.Same], r.Result));

    // ------------------------------------------------------------ words

    private static string F(DateTime t, string format) => t.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>"today", "yesterday", "23 Dec", or with the year when it is another one or nobody said what today is.</summary>
    private static string Day(DateTime t, DateTime? now) =>
        now is not { } n ? F(t, "d MMM yyyy") : t.Date == n.Date ? "today" : t.Date == n.Date.AddDays(-1) ? "yesterday" : F(t, t.Year == n.Year ? "d MMM" : "d MMM yyyy");

    public static string Time(DateTime t, DateTime? now) => $"{Day(t, now)} {F(t, "HH:mm")}";

    private static string At(ListChange c, DateTime? now) =>
        c.Day ? Day(c.Low, now) : c.After is { } after ? $"between {Time(after, now)} and {Time(c.When, now)}" : Time(c.When, now);

    /// <summary>"updated from 1.2 to 1.3, yesterday 21:14". Without now: the full date, for a file read on another day.</summary>
    public static string Say(ListChange c, DateTime? now) => c.What switch
    {
        ListDates.Installed => c.Whole ? "came with most of the list" : "installed",
        ListDates.Again => c.Whole ? "came with most of the list" : "installed again",
        ListDates.Updated => $"updated from {c.From} to {c.To},",
        ListDates.Back => $"went back from {c.From} to {c.To},",
        ListDates.Replaced => "its plugin was replaced",
        ListDates.Edited => "its plugin was edited",
        ListDates.On => "turned on",
        ListDates.Added => "added to the list",
        ListDates.PluginOn => "its plugin was ticked",
        ListDates.Moved => $"moved {c.Beside}",
        ListDates.Overwrite => "put in the Overwrite folder",
        _ => c.What,
    } + " " + At(c, now);

    private static string Mods(int n) => n == 1 ? "1 mod" : $"{n} mods";

    private static string Names(IReadOnlyList<string> names) =>
        names.Count > Named ? $"{string.Join(", ", names.Take(Named))} and {names.Count - Named} more"
        : names.Count > 1 ? $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}" : names.FirstOrDefault() ?? "";

    // ------------------------------------------------------------ since

    /// <summary>The time a --since means, and how a sentence names it. Error: why it means none.</summary>
    public static (DateTime? From, string Name, string? Error) From(string asked, LastPlayed? played, DateTime now)
    {
        switch (asked.Trim().ToLowerInvariant())
        {
            case "all": return (null, "", null);
            case "today": return (now.Date, "today", null);
            case "yesterday": return (now.Date.AddDays(-1), "yesterday", null);
            case "played":
                return played is { } p ? (p.When, $"you last played ({Time(p.When, now)}, {p.What})", null)
                    : (null, "", "no save and no game log was found, so nobody knows when you last played. Name a date instead: --since 2026-12-23");
        }
        if (!DateTime.TryParseExact(asked.Trim(), ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return (null, "", $"--since takes yesterday, played, all or a date like 2026-12-23, not '{asked}'");
        if (t > now) return (null, "", $"{asked} has not come yet");
        return (t, t == t.Date ? Day(t, now) : Time(t, now), null);
    }

    /// <summary>What changed the place since then. A copy that changes nothing does not count.</summary>
    public static PlaceSince Since(PlaceAnswer a, string asked, DateTime? from, string name, DateTime now)
    {
        var mods = a.Kinds.SelectMany(k => k.Rows).Where(r => r.Result != PlaceRow.Same)
            .GroupBy(r => r.Mod.Length > 0 ? r.Mod : r.Plugin, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Dates: g.SelectMany(r => r.Dates).Distinct().OrderByDescending(d => d.When).ToList()))
            .OrderByDescending(m => m.Dates.Count > 0 ? m.Dates[0].When : DateTime.MinValue).ToList();
        var unknown = mods.Count(m => m.Dates.Count == 0);
        bool Sure(ListChange d) => !d.Whole && d.Low >= from;
        List<string> changed = from == null ? [] : [.. mods.Where(m => m.Dates.Any(Sure)).Select(m => m.Name)];
        List<string> maybe = from == null ? [] : [.. mods.Where(m => !m.Dates.Any(Sure) && m.Dates.Any(d => d.When >= from)).Select(m => m.Name)];
        var before = mods.SelectMany(m => m.Dates.Where(d => from == null || d.When < from).Select(d => (m.Name, Date: d))).OrderByDescending(d => d.Date.When).FirstOrDefault();
        var last = before.Name == null ? null : $"{before.Name}, {Say(before.Date, now)}.";

        List<string> gone = from == null ? [] : [.. a.Gone.Where(g => g.When >= from).Select(g => g.Name)];
        string say;
        if (mods.Count == 0) say = "No mod changes this place now.";
        else if (from == null) say = last == null ? "No change here has a known date." : $"Newest change: {last}";
        else if (changed.Count > 0) say = $"Since {name} {Mods(changed.Count)} changed this place: {Names(changed)}." + (maybe.Count > 0 ? $" {maybe.Count} more may have: {Names(maybe)}." : "");
        else if (maybe.Count > 0) say = $"Since {name} no mod changed this place for sure, but {maybe.Count} may have: {Names(maybe)}.";
        else say = (gone.Count > 0 ? $"No mod that is on now changed this place since {name}. " : $"No mod changed this place since {name}. ") + (last == null ? "No change before that has a known date." : $"The last change before that: {last}");
        if (unknown > 0) say += $" {Mods(unknown)} here {(unknown == 1 ? "has" : "have")} no known date.";

        var notes = new List<string>();
        if (from != null)
        {
            if (gone.Count > 0) notes.Add($"Turned off or removed since then: {Names(gone)}. Nobody can tell from here if {(gone.Count == 1 ? "it" : "they")} changed this place.");
            if (a.ListsFrom is { } lists && from < lists)
                notes.Add($"Concord knows which mods were on, and their order, only since {Time(lists, now)}. A mod turned on, off or moved before that is not seen here.");
        }
        notes.Add(Blind);
        return new PlaceSince(asked, from, say, changed, maybe, unknown, notes);
    }
}
