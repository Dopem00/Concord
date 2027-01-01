using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>One record of a plugin: Key = "own:XXXXXX" (the plugin's own FormID, local part) or "Master.esm:XXXXXX" (an
/// override), its fields (subrecords; a repeated one numbered "CTDA#2") and its EditorID.</summary>
public sealed record PluginRecord(string Key, string Sig, uint Local, string? EditorId, uint Flags, List<(string Field, byte[] Data)> Fields);

/// <summary>One difference. Kind: new | removed | changed. Fields: what changed ("FULL changed", "CTDA#2 added"). Ours: our
/// copy's id for it from the FormID map (old_id -> new_id), null when the map has none. Need: what our copy needs.</summary>
public sealed record PluginChange(string Kind, string Sig, string Key, string? EditorId, List<string> Fields, string? Ours, string Need);

public sealed class PluginDiffReport
{
    public string Old { get; set; } = "";
    public string New { get; set; } = "";
    public int OldRecords { get; set; }
    public int NewRecords { get; set; }
    public bool Mapped { get; set; }
    public List<PluginChange> Changes { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

/// <summary>Round 8 (round 5 brief item 1): an author's old and new plugin compared record by record and field by field,
/// and with the FormID map of our compacted copy (CSV old_id,new_id,type,editorid; the original's own ids -> ours, as in
/// a mod's own FormID map) which records our copy needs and at which ids. Reads only: the writing half
/// is houseCARL's.</summary>
public static class PluginDiff
{
    private const uint Tes4 = 0x34534554, Grup = 0x50555247;

    /// <summary>Masters and records of a plugin file (compressed records decompressed). Null when it is no plugin.</summary>
    public static (List<string> Masters, Dictionary<string, PluginRecord> Records)? Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != Tes4) return null;
        var headerSize = EspRecords.Size(data.AsSpan(4));
        if (24L + headerSize > data.Length) return null;
        var masters = Fields(data.AsSpan(24, headerSize)).Where(f => f.Field.StartsWith("MAST", StringComparison.Ordinal))
            .Select(f => Text(f.Data)).ToList();
        var records = new Dictionary<string, PluginRecord>(StringComparer.Ordinal);
        var pos = 24 + headerSize;
        while (pos + 24 <= data.Length)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 4));
            if (sig == Grup) { pos += 24; continue; } // a group's records follow its header
            if (pos + 24L + size > data.Length) return null;
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 8));
            var formId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 12));
            var body = data.AsSpan(pos + 24, (int)size).ToArray();
            if ((flags & 0x40000) != 0 && body.Length >= 4)
            {
                using var z = new ZLibStream(new MemoryStream(body, 4, body.Length - 4), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                z.CopyTo(ms);
                body = ms.ToArray();
            }
            var index = (int)(formId >> 24);
            var local = formId & 0xFFFFFF;
            var key = index >= masters.Count ? $"own:{local:X6}" : $"{masters[index]}:{local:X6}";
            var fields = Fields(body);
            var edid = fields.FirstOrDefault(f => f.Field == "EDID").Data is { } e ? Text(e) : null;
            records[key] = new PluginRecord(key, Encoding.ASCII.GetString(data, pos, 4), local, edid, flags & ~0x40000u, fields);
            pos += 24 + (int)size;
        }
        return (masters, records);
    }

    /// <summary>A record body's subrecords; XXXX gives the next one's size; a repeated signature is numbered (#2, #3...).</summary>
    private static List<(string Field, byte[] Data)> Fields(ReadOnlySpan<byte> body)
    {
        var list = new List<(string, byte[])>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        uint? big = null;
        for (var i = 0; i + 6 <= body.Length;)
        {
            var sig = Encoding.ASCII.GetString(body.Slice(i, 4));
            var len = (int)(big ?? BinaryPrimitives.ReadUInt16LittleEndian(body[(i + 4)..]));
            big = null;
            if (i + 6 + len > body.Length) break;
            if (sig == "XXXX" && len == 4) { big = BinaryPrimitives.ReadUInt32LittleEndian(body[(i + 6)..]); i += 10; continue; }
            var n = seen[sig] = seen.GetValueOrDefault(sig) + 1;
            list.Add((n == 1 ? sig : $"{sig}#{n}", body.Slice(i + 6, len).ToArray()));
            i += 6 + len;
        }
        return list;
    }

    private static string Text(byte[] b) => Encoding.UTF8.GetString(b).TrimEnd('\0');

    /// <summary>The map: the original's own local id (hex) -> our id (hex). Rows that do not parse are left out.</summary>
    public static Dictionary<uint, string> ReadMap(string csv)
    {
        var map = new Dictionary<uint, string>();
        foreach (var line in File.ReadLines(csv).Skip(1))
        {
            var parts = line.Split(',');
            if (parts.Length >= 2 && uint.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.HexNumber, null, out var old))
                map[old & 0xFFFFFF] = parts[1].Trim().ToUpperInvariant();
        }
        return map;
    }

    public static PluginDiffReport Compare(string oldPath, string newPath, string? mapCsv = null)
    {
        var a = Read(oldPath) ?? throw new InvalidDataException($"{oldPath} is no plugin this reader can walk");
        var b = Read(newPath) ?? throw new InvalidDataException($"{newPath} is no plugin this reader can walk");
        var map = mapCsv != null ? ReadMap(mapCsv) : null;
        var r = new PluginDiffReport { Old = oldPath, New = newPath, OldRecords = a.Records.Count, NewRecords = b.Records.Count, Mapped = map != null };
        if (!a.Masters.SequenceEqual(b.Masters, StringComparer.OrdinalIgnoreCase))
            r.Notes.Add($"masters changed: {string.Join(", ", a.Masters)} -> {string.Join(", ", b.Masters)}");
        string? Ours(PluginRecord x) => map != null && x.Key.StartsWith("own:", StringComparison.Ordinal) && map.TryGetValue(x.Local, out var o) ? o : null;
        foreach (var (key, n) in b.Records)
        {
            if (!a.Records.TryGetValue(key, out var o))
            {
                var ours = Ours(n);
                r.Changes.Add(new("new", n.Sig, key, n.EditorId, [], ours,
                    map == null ? "" : ours != null ? $"our copy has this id already ({ours})" : n.Key.StartsWith("own:") ? "a new record: our copy needs a new id" : "an override: add it to our copy as is"));
                continue;
            }
            var fields = FieldChanges(o, n);
            if (fields.Count == 0) continue;
            var oid = Ours(o);
            r.Changes.Add(new("changed", n.Sig, key, n.EditorId ?? o.EditorId, fields, oid,
                map == null ? "" : oid != null ? $"update our {oid}" : n.Key.StartsWith("own:") ? "not in our map: cut when compacted, or the map is old" : "an override: update it in our copy"));
        }
        foreach (var (key, o) in a.Records.Where(kv => !b.Records.ContainsKey(kv.Key)))
        {
            var oid = Ours(o);
            r.Changes.Add(new("removed", o.Sig, key, o.EditorId, [], oid,
                map == null ? "" : oid != null ? $"our copy still has it at {oid}" : "not in our copy"));
        }
        r.Changes = r.Changes.OrderBy(c => c.Kind switch { "changed" => 0, "new" => 1, _ => 2 }).ThenBy(c => c.Sig, StringComparer.Ordinal)
            .ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
        if (map != null) r.Notes.Add("fields that hold FormIDs of the plugin's own records need the map applied in our copy (old id -> ours)");
        return r;
    }

    /// <summary>"FULL changed", "CTDA#2 added", "flags changed" - in the new record's field order.</summary>
    public static List<string> FieldChanges(PluginRecord o, PluginRecord n)
    {
        var list = new List<string>();
        if (o.Flags != n.Flags) list.Add($"record flags 0x{o.Flags:X} -> 0x{n.Flags:X}");
        var of = o.Fields.ToDictionary(f => f.Field, f => f.Data, StringComparer.Ordinal);
        var nf = n.Fields.ToDictionary(f => f.Field, f => f.Data, StringComparer.Ordinal);
        foreach (var (f, d) in n.Fields)
            if (!of.TryGetValue(f, out var od)) list.Add(f + " added");
            else if (!od.AsSpan().SequenceEqual(d)) list.Add(f + " changed");
        foreach (var (f, _) in o.Fields) if (!nf.ContainsKey(f)) list.Add(f + " removed");
        return list;
    }

    public static string Summary(PluginDiffReport r) =>
        $"{Path.GetFileName(r.Old)} ({r.OldRecords:N0} records) -> {Path.GetFileName(r.New)} ({r.NewRecords:N0}): " +
        $"{r.Changes.Count(c => c.Kind == "changed"):N0} changed, {r.Changes.Count(c => c.Kind == "new"):N0} new, {r.Changes.Count(c => c.Kind == "removed"):N0} removed" +
        (r.Mapped ? $"; our copy: {r.Changes.Count(c => c.Ours != null && c.Kind == "changed"):N0} to update, " +
                    $"{r.Changes.Count(c => c.Kind == "new" && c.Ours == null && c.Key.StartsWith("own:")):N0} need a new id" : "");

    public static string Render(PluginDiffReport r)
    {
        var sb = new StringBuilder($"# Plugin update - {Path.GetFileName(r.Old)} -> {Path.GetFileName(r.New)}\n\n");
        sb.AppendLine("Read-only. Records by key (own:ID = the plugin's own FormID, Master:ID = an override); fields = subrecords, a repeated one numbered (#2).");
        sb.AppendLine().AppendLine(Summary(r)).AppendLine();
        foreach (var n in r.Notes) sb.AppendLine("- NOTE: " + n);
        sb.AppendLine().AppendLine(r.Mapped ? "| kind | type | key | EditorID | fields | ours | our copy needs |\n|---|---|---|---|---|---|---|"
            : "| kind | type | key | EditorID | fields |\n|---|---|---|---|---|");
        foreach (var c in r.Changes)
            sb.AppendLine($"| {c.Kind} | {c.Sig} | {c.Key} | {c.EditorId} | {string.Join(", ", c.Fields)} |" + (r.Mapped ? $" {c.Ours} | {c.Need} |" : ""));
        return sb.ToString();
    }
}
