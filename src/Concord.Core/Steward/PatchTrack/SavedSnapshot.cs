// Part of Concord. Checks ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// skysteward/patchstate.py (load) at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: Python to C#; the records stay in the file and are read one at a time, because the snapshot
// of a big patch is bigger than the memory it may use.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>A saved patch-snapshot open for reading: everything but its records in memory (Head), each record read from
/// the file when it is asked for. Nothing can write the file while this is open.</summary>
public sealed class SavedSnapshot : IDisposable
{
    private readonly FileStream _file;
    private readonly string _name;
    private readonly Dictionary<string, (long At, int Length)> _records = new(StringComparer.Ordinal);

    public JsonObject Head { get; } = [];
    /// <summary>{path, sha256, modifiedAt} of the file.</summary>
    public JsonObject Source { get; }
    public IReadOnlyCollection<string> Keys => _records.Keys;
    public bool Has(string key) => _records.ContainsKey(key);

    public void Dispose() => _file.Dispose();

    /// <summary>load: a saved patch-snapshot whose contents still match its contentSha256.</summary>
    public SavedSnapshot(string path)
    {
        path = Path.GetFullPath(path);
        _name = Path.GetFileName(path);
        Require(File.Exists(path), $"{_name} does not exist");
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
        try
        {
            using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var content = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            try { Index(whole, content); }
            catch (JsonException e) { throw new TrackRefusal($"{_name} is not usable JSON ({e.Message})"); }
            Source = new JsonObject
            {
                ["path"] = path, ["sha256"] = BigJson.Hex(whole), ["modifiedAt"] = Utc(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero)),
            };
            Require(Int(Head["schemaVersion"]) == 1 && Str(Head["kind"]) == "patch-snapshot", "expected a schema-1 patch-snapshot document");
            var digest = Str(Head["contentSha256"]);
            Head.Remove("contentSha256");
            // a capture is saved in the very form that is hashed; any other layout is brought into it first
            content.AppendData("}"u8);
            if (digest != BigJson.Hex(content))
            {
                BigJson.WriteContent(new BigJson.Tee(Stream.Null, content), Head, _records.Keys, (key, sb, _) => Write(sb, Raw(key)));
                content.AppendData("}"u8);
                Require(digest == BigJson.Hex(content), "snapshot contents changed");
            }
            var plugins = Head["plugins"] as JsonObject;
            Require(Str(Head["origin"]) is "HappyCRappy" or "houseCARL" && plugins != null && Str(Head["patch"]) is { } p && plugins.ContainsKey(p)
                    && Head["gaps"] is JsonArray && _hasRecords, "invalid snapshot");
            PatchState.Identity(Head);
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    private bool _hasRecords;

    /// <summary>One pass over the file: the head's values, where each record is, the file's hash, and the hash of all that
    /// comes before a contentSha256 at the very end.</summary>
    private void Index(IncrementalHash whole, IncrementalHash content)
    {
        var buf = new byte[BigJson.Piece];
        int start = 0, end = 0;
        long at = 0;                                       // where buf[start] is in the file
        var until = _file.Length - BigJson.TailLength;
        var state = new JsonReaderState();
        var last = false;
        int from = 0, to = 0;                              // the token in hand, inside buf
        string? name = null;

        void More()
        {
            var before = _file.Position;
            var n = BigJson.Refill(_file, ref buf, ref start, ref end, whole);
            last = n == 0;
            if (before < until) content.AppendData(buf, end - n, (int)Math.Min(n, until - before));
        }

        // the next token, or with whole the next value; one that does not fit yet is read again with more of the file
        JsonTokenType Next(bool value = false)
        {
            while (true)
            {
                var r = new Utf8JsonReader(buf.AsSpan(start, end - start), last, state);
                if (r.Read())
                {
                    var kind = r.TokenType;
                    var first = (int)r.TokenStartIndex;
                    if (!value || r.TrySkip())
                    {
                        if (kind == JsonTokenType.PropertyName) name = r.GetString();
                        var used = (int)r.BytesConsumed;
                        (from, to) = (start + first, start + used);
                        at += used;
                        start = to;
                        state = r.CurrentState;
                        return kind;
                    }
                }
                else if (last) return JsonTokenType.None;
                More();
            }
        }

        while (end < 3 && !last) More();
        if (buf.AsSpan(0, end).StartsWith("﻿"u8)) (start, at) = (3, 3);
        Require(Next() == JsonTokenType.StartObject, $"{_name} is not a JSON object");
        while (Next() == JsonTokenType.PropertyName)
        {
            var key = name!;
            Require(!Head.ContainsKey(key) && !(key == "records" && _hasRecords), $"JSON repeats the key '{key}'");
            if (key != "records")
            {
                Next(value: true);
                Head[key] = JsonBytes(buf[from..to], _name);
                continue;
            }
            Require(Next() == JsonTokenType.StartObject, "invalid snapshot");
            _hasRecords = true;
            while (Next() == JsonTokenType.PropertyName)
            {
                var id = name!;
                Next(value: true);
                Require(_records.TryAdd(id, (at - (to - from), to - from)), $"JSON repeats the key '{id}'");
            }
        }
        Next();   // anything after the document is refused, and the last bytes are hashed
    }

    private JsonNode? Raw(string key)
    {
        var (at, length) = _records[key];
        var data = new byte[length];
        _file.Position = at;
        _file.ReadExactly(data);
        return JsonBytes(data, _name);
    }

    /// <summary>One record, checked; null when the snapshot does not hold it.</summary>
    public JsonObject? Get(string key)
    {
        if (!_records.ContainsKey(key)) return null;
        var row = Raw(key) as JsonObject;
        var plugins = Head["plugins"]!.AsObject();
        Require(row != null && FormKey(Str(row["formid"])) == key && row["bodies"] is JsonObject b && b.All(x => plugins.ContainsKey(x.Key))
                && (!Truthy(row["winner"]) || plugins.ContainsKey(Str(row["winner"]) ?? "")), $"invalid saved record {key}");
        return row;
    }
}
