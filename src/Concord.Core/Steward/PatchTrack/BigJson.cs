// Part of Concord. The files of patch tracking that can be bigger than the memory (houseCARL's spills, patch-snapshots),
// read and written piece by piece. Concord's own; the rules kept are SkySteward's (see TrackJson.cs, PatchState.cs).
// Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using static Concord.Core.Steward.PatchTrack.TrackJson;

namespace Concord.Core.Steward.PatchTrack;

/// <summary>Files read line by line or value by value: only the line or value in hand is in memory.</summary>
public static class BigJson
{
    /// <summary>How much of a file is read at once (tests make it small).</summary>
    public static int Piece { get; set; } = 1 << 20;

    /// <summary>The lines of a \n or \r\n file (bytes.splitlines()), every byte read added to the hash. A line is good
    /// until the next one is asked for.</summary>
    public static IEnumerable<ReadOnlyMemory<byte>> Lines(string path, IncrementalHash hash)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        var buf = new byte[Piece];
        int start = 0, end = 0, seen = 0;   // the line begins at start; its first seen bytes hold no line end
        var afterCr = false;
        while (true)
        {
            if (afterCr && start < end)
            {
                afterCr = false;
                if (buf[start] == (byte)'\n') start++;
            }
            var i = buf.AsSpan(start + seen, end - start - seen).IndexOfAny((byte)'\n', (byte)'\r');
            if (i >= 0)
            {
                i += start + seen;
                yield return buf.AsMemory(start, i - start);
                afterCr = buf[i] == (byte)'\r';
                (start, seen) = (i + 1, 0);
                continue;
            }
            seen = end - start;
            if (Refill(fs, ref buf, ref start, ref end, hash) > 0) continue;
            if (end > start) yield return buf.AsMemory(start, end - start);
            yield break;
        }
    }

    /// <summary>Move what is left to the front, make room when it fills the buffer, and read on; the count read.</summary>
    internal static int Refill(FileStream fs, ref byte[] buf, ref int start, ref int end, IncrementalHash hash)
    {
        if (start > 0)
        {
            buf.AsSpan(start, end - start).CopyTo(buf);
            (start, end) = (0, end - start);
        }
        if (end == buf.Length) Array.Resize(ref buf, (int)Math.Min(Array.MaxLength, buf.Length * 2L));
        var n = fs.Read(buf, end, buf.Length - end);
        hash.AppendData(buf, end, n);
        end += n;
        return n;
    }

    public static string Hex(IncrementalHash hash) => Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();

    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>One line as a document (dispose it); a repeated key or bytes that are not UTF-8 are refused.</summary>
    public static JsonDocument Document(ReadOnlyMemory<byte> data, string label)
    {
        if (data.Span.StartsWith("﻿"u8)) data = data[3..];
        Require(Utf8.IsValid(data.Span), $"{label} is not usable JSON (not UTF-8)");
        try { return JsonDocument.Parse(data, Strict); }
        catch (JsonException e) { throw new TrackRefusal($"{label} is not usable JSON ({e.Message})"); }
    }

    /// <summary>The text (all ASCII, as TrackJson's canonical form is) onto a stream, and the builder emptied.</summary>
    public static void Emit(StringBuilder sb, Stream to)
    {
        Span<byte> bytes = stackalloc byte[4096];
        foreach (var chunk in sb.GetChunks())
            for (var rest = chunk.Span; rest.Length > 0;)
            {
                var n = Math.Min(rest.Length, bytes.Length);
                Encoding.ASCII.GetBytes(rest[..n], bytes);
                to.Write(bytes[..n]);
                rest = rest[n..];
            }
        sb.Clear();
    }

    /// <summary>One plugin's version of a record, packed in memory (a big cell repeats its paths thousands of times).</summary>
    public static byte[] Pack(StringBuilder text)
    {
        var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true)) Emit(text, z);
        return ms.ToArray();
    }

    public static void Unpack(byte[] packed, Stream to)
    {
        using var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
        z.CopyTo(to);
    }

    /// <summary>A snapshot's content as sorted compact JSON, the text contentSha256 is the hash of, without its closing
    /// brace. record appends one record to the (then empty) text or writes it to the stream.</summary>
    public static void WriteContent(Stream to, JsonObject head, IEnumerable<string> keys, Action<string, StringBuilder, Stream> record)
    {
        var sb = new StringBuilder();
        var mark = '{';
        foreach (var (k, v) in head.Append(KeyValuePair.Create<string, JsonNode?>("records", null)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append(mark);
            mark = ',';
            Str(sb, k);
            sb.Append(':');
            if (k != "records")
            {
                Write(sb, v);
                continue;
            }
            sb.Append('{');
            var first = true;
            foreach (var key in keys.Order(StringComparer.Ordinal))
            {
                if (!first) sb.Append(',');
                first = false;
                Str(sb, key);
                sb.Append(':');
                Emit(sb, to);
                record(key, sb, to);
                Emit(sb, to);
            }
            sb.Append('}');
        }
        Emit(sb, to);
    }

    /// <summary>A new snapshot file: its content in the hashed form and contentSha256 last, one record in memory at a time.</summary>
    public static void WriteSnapshot(string path, JsonObject head, IEnumerable<string> keys, Action<string, StringBuilder, Stream> record) =>
        WriteNew(path, file =>
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            WriteContent(new Tee(file, hash), head, keys, record);
            hash.AppendData("}"u8);
            file.Write(Encoding.ASCII.GetBytes(Tail + Hex(hash) + "\"}\n"));
        });

    /// <summary>How a file of WriteSnapshot ends: Tail, the hash, a quote, the closing brace and a line end.</summary>
    private const string Tail = ",\"contentSha256\":\"";
    public static readonly int TailLength = Tail.Length + 64 + 3;

    /// <summary>A write-only stream that hashes what goes through it.</summary>
    public sealed class Tee(Stream to, IncrementalHash hash) : Stream
    {
        public override void Write(ReadOnlySpan<byte> data) { hash.AppendData(data); to.Write(data); }
        public override void Write(byte[] data, int offset, int count) => Write(data.AsSpan(offset, count));
        public override void Flush() => to.Flush();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] data, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
