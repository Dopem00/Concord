using System.Globalization;
using System.Text.Json;
using Concord.Core.Clash;
using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord place NAME | X,Y: which mods change a place, by kind (land, objects, navmesh, light and weather), who wins
/// and what is lost, and when each came into this list (--since: what is newer). Writes state\place.json; --survey counts the ground of the whole list into state\place-survey.json. MO2, the
/// game and the mods are only read.</summary>
public static partial class Program
{
    private const int PlaceMatchesShown = 20, PlaceItemsShown = 5, PlaceDatesShown = 3;
    private const string PlaceUsage = "place NAME | X,Y | ID [--world NAME] [--since yesterday|played|DATE] [--json] | place --crash [LOG] | place --save [SAVE] | place --survey";

    private static int RunPlace(Workspace ws, List<string> pos, Dictionary<string, string> o)
    {
        var json = o.ContainsKey("json");
        var log = new RunLog { Quiet = json };
        bool crash = o.ContainsKey("crash"), save = o.ContainsKey("save"), survey = o.ContainsKey("survey");
        if ((pos.Count > 0 ? 1 : 0) + (crash ? 1 : 0) + (save ? 1 : 0) + (survey ? 1 : 0) != 1) return Fail($"name one place - {PlaceUsage}");
        // a value is optional: "true" is what ParseOptions gives a bare option
        string? Named(string option) => o[option] is var v && v != "true" ? v : null;

        var profile = OpenProfile(ws, new Instance(ws.Config.Instance), log);
        var since = o.GetValueOrDefault("since");
        if (since != null && since != "played" && PlaceDates.From(since, null, DateTime.Now).Error is { } wrong) return Fail(wrong);
        PlaceAnswer Dated(PlaceAnswer found, PlaceIndex index) => PlaceDates.Fill(found, index, () => new ListDates(ws, profile), o.GetValueOrDefault("my-games"));
        PlaceAnswer a;
        if (crash)
        {
            var folder = o.GetValueOrDefault("dir") ?? Path.Combine(GameLogs.DefaultMyGames(profile.Instance), "SKSE");
            var file = Named("crash") is { } n ? File.Exists(n) ? n : Path.Combine(folder, n) : CrashLogs.Files(folder).LastOrDefault();
            if (file == null) return Fail($"no crash log in {folder}");
            if (!File.Exists(file)) return Fail($"no such crash log: {file}");
            var near = CrashLogs.Parse(file).Near;
            using var index = PlaceIndex.Open(ws, profile, log);
            a = Dated(new PlaceReport(index).AskCrash(near, Path.GetFileName(file)), index);
        }
        else if (save)
        {
            var folder = CoSave.SavesFolder(profile, o.GetValueOrDefault("my-games"));
            string? file;
            if (Named("save") is { } n) file = File.Exists(n) ? n : Path.Combine(folder, n.EndsWith(".ess", StringComparison.OrdinalIgnoreCase) ? n : n + ".ess");
            else file = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("*.ess").MaxBy(f => f.LastWriteTimeUtc)?.FullName : null;
            if (file == null) return Fail($"no save (.ess) in {folder}", ErrorKeys.NoSaves);
            if (!File.Exists(file)) return Fail($"no such save: {file}");
            string location;
            try { location = SaveList.Read(file).Location; }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException) { return Fail($"{Path.GetFileName(file)} could not be read: {e.Message}"); }
            using var index = PlaceIndex.Open(ws, profile, log);
            a = Dated(new PlaceReport(index).AskSave(location, Path.GetFileName(file)), index);
        }
        else if (survey) return PlaceSurveyRun(ws, profile, log, json);
        else
        {
            using var index = PlaceIndex.Open(ws, profile, log);
            a = Dated(new PlaceReport(index).Ask(string.Join(' ', pos), o.GetValueOrDefault("world")), index);
        }
        if (since != null && a.Place != null)
        {
            var now = DateTime.Now;
            var (from, name, error) = PlaceDates.From(since, a.LastPlayed, now);
            if (error != null) return Fail(error);
            a.Since = PlaceDates.Since(a, since, from, name, now);
        }
        var kept = a.Save(ws);
        if (!kept) Console.Error.WriteLine($"This answer could not be kept: {PlaceAnswer.FileFor(ws)} cannot be written.");
        if (json) { Console.WriteLine(JsonSerializer.Serialize(a, Json.Options)); return 0; }
        PrintPlace(a, since);
        if (kept) Console.WriteLine($"-> {PlaceAnswer.FileFor(ws)}");
        return 0;
    }

    private const int PlaceModsFew = 3, PlaceModsShown = 10;

    internal static void PrintPlace(PlaceAnswer a, string? asked)
    {
        if (a.From != null) Console.WriteLine($"from {a.From}");
        if (a.Place is { } p)
            Console.WriteLine($"{p.Name}{(p.EditorId.Length > 0 && p.EditorId != p.Name ? $" ({p.EditorId})" : "")}, {(p.X != null ? $"{p.World}, grid {p.X}, {p.Y}" : p.World ?? "inside")}, cell {p.Id}");
        var now = DateTime.Now;
        // no time asked for: the newest change all the same
        var since = a.Place == null ? null : a.Since ?? PlaceDates.Since(a, "all", null, "", now);
        if (since != null) Console.WriteLine(since.Say);
        Console.WriteLine(a.Say);
        // many mods: all by name first, before the parts (a short answer shows only the start: McpServer.Shape). Rows are in load
        // order and the last one wins, so it comes first
        var who = a.Kinds.SelectMany(k => k.Rows.Where(r => r.Result != PlaceRow.Same).Reverse().Select(r => (Mod: r.Mod.Length > 0 ? r.Mod : r.Plugin, What: k.Kind + (r.Result == PlaceRow.Lost ? ", lost" : ""))))
            .GroupBy(x => x.Mod, StringComparer.OrdinalIgnoreCase).ToList();
        if (who.Count > PlaceModsFew)
            Console.WriteLine($"By: {string.Join("; ", who.Take(PlaceModsShown).Select(g => $"{g.Key} ({string.Join(", ", g.Select(x => x.What).Distinct())})"))}{(who.Count > PlaceModsShown ? $"; and {who.Count - PlaceModsShown} more" : "")}.");
        foreach (var m in a.Matches.Take(PlaceMatchesShown)) Console.WriteLine($"  {m.Name}, {m.Kind}, {m.Where}: concord place {m.Ask}{(asked == null ? "" : asked.Contains(' ') ? $" --since \"{asked}\"" : $" --since {asked}")}");
        if (a.MatchCount > Math.Min(a.Matches.Count, PlaceMatchesShown)) Console.WriteLine($"  and {a.MatchCount - Math.Min(a.Matches.Count, PlaceMatchesShown)} more: type more of the name");
        foreach (var t in a.Tears) Console.WriteLine($"  {t.Say}");
        foreach (var k in a.Kinds)
        {
            Console.WriteLine();
            Console.WriteLine($"{k.Title}: {k.Say}");
            var rows = PlaceDates.Newest(k.Rows.Where(r => r.Result != PlaceRow.Same)).ToList();
            var shown = since?.From is { } from ? rows.Where(r => r.Dates.Any(d => d.When >= from)).ToList() : rows;
            foreach (var r in shown)
            {
                Console.WriteLine($"  [{r.Result}] {r.Plugin}{(r.Mod.Length > 0 ? $" ({r.Mod})" : "")}: {r.Say}");
                Console.WriteLine($"      {(r.Dates.Count > 0 ? string.Join("; ", r.Dates.Take(PlaceDatesShown).Select(d => PlaceDates.Say(d, now))) : r.DateSay)}");
                if (k.Kind == "land") continue;
                foreach (var i in r.Items.Take(PlaceItemsShown))
                    Console.WriteLine($"      {i.Name}{(i.Id != null ? $" {i.Id}" : "")}: {i.What}{(i.Used ? "" : $", lost to {i.By}")}");
                if (r.ItemCount > PlaceItemsShown) Console.WriteLine($"      and {r.ItemCount - PlaceItemsShown} more");
            }
            if (rows.Count > shown.Count) Console.WriteLine($"  {rows.Count - shown.Count} more without a known change since then");
            if (k.Rows.Count(r => r.Result == PlaceRow.Same) is > 0 and var same) Console.WriteLine($"  {same} {(same == 1 ? "plugin holds a copy and changes" : "plugins hold a copy and change")} nothing.");
        }
        foreach (var s in a.Swaps) Console.WriteLine($"  {s.Say}");
        foreach (var n in a.Notes.Concat(a.DateNotes).Concat(since?.Notes ?? [])) Console.WriteLine($"Note: {n}");
        if (a.NotChecked.Count > 0) Console.WriteLine("\nNot checked:");
        foreach (var n in a.NotChecked) Console.WriteLine($"  {n}");
    }

    private static int PlaceSurveyRun(Workspace ws, Profile profile, RunLog log, bool json)
    {
        using var index = PlaceIndex.Open(ws, profile, log);
        var s = new PlaceReport(index).Survey(log.Info);
        var file = Path.Combine(ws.StateDir, "place-survey.json");
        Json.Write(file, s);
        if (json) { Console.WriteLine(JsonSerializer.Serialize(s, Json.Options)); return 0; }
        string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        Console.WriteLine($"{N(s.Cells)} cells with ground; mods have a version of {N(s.TouchedByMods)} and shape {N(s.ShapedByMods)}.");
        Console.WriteLine($"{N(s.Gaps)} edges do not meet, and {N(s.GapsInTheGame)} more that the game's own files have too.");
        Console.WriteLine($"{N(s.CellsWithALostShape)} cells have {N(s.LostShapes)} lost ground shapes; {N(s.WouldFit)} of them would open no new gap if put back alone (textures, navmesh and objects not compared).");
        foreach (var g in s.Widest.Take(5)) Console.WriteLine($"  {g.World} {g.X}, {g.Y}, {g.Side} edge: {g.Units / 70.0:0.0} m apart at {g.Points} of 33 points ({g.Here} / {g.There})");
        Console.WriteLine($"-> {file}");
        return 0;
    }
}
