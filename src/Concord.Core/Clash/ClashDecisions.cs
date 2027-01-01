using System.Text.Json;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Clash;

/// <summary>One answer as it is kept. Id: ClashReport.DecisionId. Now: the row's fingerprint when it was given; the answer
/// counts only while that is the same. Card: the card it was given on.</summary>
public sealed class ClashDecisionItem
{
    public string Id { get; set; } = "";
    public string Value { get; set; } = "";
    public string Now { get; set; } = "";
    public string When { get; set; } = "";
    public string Card { get; set; } = "";
}

/// <summary>The player's answers about clashes (decisions\record-clashes.json), one per record: a card's answer is stored for
/// each of its records, so a record that comes later is asked again. The decisions list (kind "record-conflict") reads it.</summary>
public sealed class ClashDecisions
{
    public const string FormatName = "concord-record-clash-decisions/1";
    public const string Mine = "mine", Fine = "fine", Later = "later";

    public string Format { get; set; } = FormatName;
    public List<ClashDecisionItem> Items { get; set; } = [];

    public static string FileFor(Workspace ws) => Path.Combine(ws.Root, "decisions", "record-clashes.json");

    /// <summary>An unreadable file throws: saving over it would lose every answer.</summary>
    public static ClashDecisions Load(Workspace ws)
    {
        var file = FileFor(ws);
        if (!File.Exists(file)) return new ClashDecisions();
        try
        {
            return Json.Read<ClashDecisions>(file) is { Format: FormatName } d ? d
                : throw new InvalidDataException($"{file} is not a file of clash answers this Concord can read; move it away to start again");
        }
        // Json.Read's own words say to delete the file; these are the player's answers
        catch (InvalidDataException e) when (e.InnerException is JsonException j) { throw new InvalidDataException($"{file} cannot be read ({j.Message}); repair it or move it away to start again", j); }
    }

    public void Save(Workspace ws) => Json.Write(FileFor(ws), this);

    /// <summary>By decision id, as ClashReport.Summarize takes it.</summary>
    public Func<string, ClashDecision?> Lookup()
    {
        var byId = new Dictionary<string, ClashDecision>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in Items) byId[i.Id] = new ClashDecision(i.Value, i.Now);
        return id => byId.GetValueOrDefault(id);
    }

    /// <summary>Stores one answer for each row, over an earlier one.</summary>
    public void Set(string mod, IReadOnlyCollection<ClashRow> rows, string value)
    {
        Clear(mod, rows);
        var when = DateTime.Now.ToString("s");
        Items.AddRange(rows.Select(r => new ClashDecisionItem { Id = ClashReport.DecisionId(mod, r), Value = value, Now = r.Fingerprint, When = when, Card = r.Card }));
    }

    /// <summary>Takes the answers of these rows back; how many there were.</summary>
    public int Clear(string mod, IEnumerable<ClashRow> rows)
    {
        var ids = rows.Select(r => ClashReport.DecisionId(mod, r)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Items.RemoveAll(i => ids.Contains(i.Id));
    }
}
