using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Formats;

namespace Concord.Core.Xfix;

/// <summary>One bad keyword entry on a record's winning version: the record, its winner, the entry's position in the
/// winner's keyword list, the raw value, what it resolves to (Target, None when it resolves to nothing) and why it is bad.
/// Action: "remove" (goes into the patch) or "left alone: ..." with the reason.</summary>
public sealed record KeywordFinding(ulong Record, string Sig, string EditorId, string Winner, int Index, uint Raw, ulong Target,
    string TargetSig, string Reason, string Action);

public sealed record KeywordReport(int RecordsChecked, int EntriesChecked, List<KeywordFinding> Findings, List<string> Unreadable)
{
    public int Records => Findings.Select(f => f.Record).Distinct().Count();
}

/// <summary>Port of Duke's Clean Invalid Keywords (Sloppy xEdit Utility Package): on the winning version of every weapon,
/// armor, ammo, misc item, potion, ingredient, book, scroll, key, soul gem, apparatus and NPC, a keyword entry is bad when
/// it is blank (00000000), names no record that exists ("not found") or names a record that is not a keyword ("not a
/// keyword (SIG)"). The fix removes those entries in an override of the winner; every other field stays the winner's.
/// The records are read from the plugin files (EspRecords), so the run needs neither xEdit nor houseCARL; the patch itself
/// is written by houseCARL from the manifest this builds.</summary>
public static class InvalidKeywords
{
    public const string Port = "invalid-keywords", PatchBase = "Concord - Clean Invalid Keywords Patch";

    public static readonly string[] Sigs = ["WEAP", "ARMO", "AMMO", "MISC", "ALCH", "INGR", "BOOK", "SCRL", "KEYM", "SLGM", "APPA", "NPC_"];
    private static readonly uint Kwda = EspRecords.Sig("KWDA"), Kywd = EspRecords.Sig("KYWD"), Edid = EspRecords.Sig("EDID");

    public static KeywordReport Run(XfixLoadOrder lo, Action<string>? say = null)
    {
        var want = Sigs.Select(EspRecords.Sig).ToHashSet();
        // the winning version of every record of those types: the last plugin that carries it
        var winners = new Dictionary<ulong, (int Plugin, EspRecord Rec)>();
        var order = new List<ulong>();
        var unreadable = new List<string>();
        say?.Invoke("reading the item and NPC records of every plugin");
        lo.Walk(s => want.Contains(s), (p, r) =>
        {
            if (XfixCommon.IsPortPatch(lo.Plugins[p].Name)) return;
            var key = lo.Resolve(p, r.FormId);
            if (key == XfixLoadOrder.None) return;
            if (!winners.ContainsKey(key)) order.Add(key);
            winners[key] = (p, r);
        }, unreadable.Add);
        // every keyword value on a winner, resolved
        var targets = new HashSet<ulong>();
        int checkedRecords = 0, entries = 0;
        var lists = new List<(ulong Key, int Plugin, EspRecord Rec, uint[] Raw)>();
        foreach (var key in order)
        {
            var (p, r) = winners[key];
            if (r.Sub(Kwda) is not { } d) continue;
            var raw = new uint[d.Length / 4];
            for (var i = 0; i < raw.Length; i++) raw[i] = BinaryPrimitives.ReadUInt32LittleEndian(d.Span[(i * 4)..]);
            checkedRecords++;
            entries += raw.Length;
            lists.Add((key, p, r, raw));
            foreach (var v in raw) if (lo.Resolve(p, v) is var t && t != XfixLoadOrder.None) targets.Add(t);
        }
        // which of the targets exist, and of what type (record headers only)
        say?.Invoke($"looking up {targets.Count:N0} keyword targets");
        var sigOf = new Dictionary<ulong, uint>();
        for (var p = 0; p < lo.Plugins.Count; p++)
        {
            var pi = p;
            EspRecords.Headers(lo.Plugins[p].Path, (sig, flags, raw) =>
            {
                var k = lo.Resolve(pi, raw);
                if (k != XfixLoadOrder.None && targets.Contains(k) && !sigOf.ContainsKey(k)) sigOf[k] = sig;
            });
        }
        var findings = new List<KeywordFinding>();
        foreach (var (key, p, r, raw) in lists)
        {
            var winner = lo.Plugins[p].Name;
            var edid = r.Text(Edid);
            for (var i = 0; i < raw.Length; i++)
            {
                var t = lo.Resolve(p, raw[i]);
                string reason;
                var tsig = "";
                if (raw[i] == 0) reason = "blank (NULL)";
                else if (t == XfixLoadOrder.None || !sigOf.TryGetValue(t, out var s)) reason = "not found";
                else if (s != Kywd) { tsig = EspRecords.SigName(s); reason = $"not a keyword ({tsig})"; }
                else continue;
                var action = XfixCommon.IsGenerated(winner) ? $"left alone: {winner} is a generator's output (rerun the generator)" : "remove";
                findings.Add(new KeywordFinding(key, r.Signature, edid, winner, i, raw[i], t, tsig, reason, action));
            }
        }
        return new KeywordReport(checkedRecords, entries, findings, unreadable);
    }

    /// <summary>Duke's log line for one removal: "  - EDID [SIG:FORMKEY]: removed keyword [TSIG:FORMKEY] (reason)". The
    /// keyword is printed as its load-order FormID; an entry that resolves to nothing prints the raw value.</summary>
    public static string LogLine(XfixLoadOrder lo, KeywordFinding f)
    {
        var kw = f.Target == XfixLoadOrder.None ? $"[{f.Raw:X8}]"
            : f.TargetSig.Length > 0 ? $"[{f.TargetSig}:{lo.FormKey(f.Target)}]" : $"[{lo.FormKey(f.Target)}]";
        return $"  - {f.EditorId} [{f.Sig}:{lo.FormKey(f.Record)}]: removed keyword {kw} ({f.Reason})";
    }

    public static List<string> CsvLines(XfixLoadOrder lo, KeywordReport r)
    {
        var lines = new List<string> { "Editor ID,Type,FormID,Winning plugin,Keyword,Reason,Action" };
        foreach (var f in r.Findings)
            lines.Add($"{XfixCommon.Csv(f.EditorId)},{f.Sig},{lo.FormKey(f.Record)},{XfixCommon.Csv(f.Winner)}," +
                      $"{(f.Target == XfixLoadOrder.None ? f.Raw.ToString("X8") : lo.FormKey(f.Target))},{XfixCommon.Csv(f.Reason)},{XfixCommon.Csv(f.Action)}");
        return lines;
    }

    /// <summary>houseCARL edits: per record, its bad entries removed by position, highest first, so earlier positions
    /// stay valid; split into parts of at most 250 masters.</summary>
    public static List<List<JsonObject>> Ops(XfixLoadOrder lo, KeywordReport r)
    {
        var edits = r.Findings.Where(f => f.Action == "remove").GroupBy(f => f.Record).Select(g =>
        {
            var w = lo.Plugins[lo.IndexOf(g.First().Winner)];
            var masters = w.MasterNames.Append(w.Name).ToList();
            var ops = g.OrderByDescending(f => f.Index).Select(f => new JsonObject
            {
                ["formid"] = lo.HouseCarlId(f.Record), ["field_path"] = "Keywords", ["op"] = "Remove", ["key"] = f.Index.ToString(),
            }).ToList();
            return (ops, (IReadOnlyCollection<string>)masters);
        });
        return XfixCommon.SplitByMasters(edits).Select(part => part.SelectMany(o => o).ToList()).ToList();
    }

    public static string Render(XfixLoadOrder lo, KeywordReport r, string profile)
    {
        var sb = new StringBuilder(XfixCommon.Header(Port, "Clean Invalid Keywords", profile, lo.Plugins.Count));
        sb.AppendLine($"Checked {r.EntriesChecked:N0} keyword entries on {r.RecordsChecked:N0} record(s) with keywords (weapons, armor, ammo, misc, potions, ingredients, books, scrolls, keys, soul gems, apparatus, NPCs).");
        sb.AppendLine();
        if (r.Findings.Count == 0) sb.AppendLine("No blank, missing or wrong keywords found, so nothing needs fixing.");
        else
        {
            sb.AppendLine($"Found {r.Findings.Count:N0} bad keyword entr{(r.Findings.Count == 1 ? "y" : "ies")} on {r.Records:N0} record(s):");
            foreach (var g in r.Findings.GroupBy(f => f.Reason.StartsWith("not a keyword") ? "not a keyword (another record type)" : f.Reason).OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            sb.AppendLine();
            sb.AppendLine("Most affected winning plugins:");
            foreach (var g in r.Findings.GroupBy(f => f.Winner).OrderByDescending(g => g.Count()).Take(15))
                sb.AppendLine($"- {g.Key}: {g.Count():N0}");
            var left = r.Findings.Count(f => f.Action != "remove");
            if (left > 0) sb.AppendLine($"\n{left:N0} left alone because a generator's output wins them (fix the input, rerun the generator).");
            sb.AppendLine();
            sb.AppendLine("Every entry (Duke's log line):");
            foreach (var f in r.Findings.Take(200)) sb.AppendLine(LogLine(lo, f));
            if (r.Findings.Count > 200) sb.AppendLine($"... {r.Findings.Count - 200:N0} more in the .csv / .log");
        }
        if (r.Unreadable.Count > 0) sb.AppendLine($"\nCould not read {r.Unreadable.Count} plugin(s): {string.Join(", ", r.Unreadable.Take(10))}");
        return sb.ToString();
    }
}
