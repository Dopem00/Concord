using System.Buffers;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using K4os.Compression.LZ4;

namespace Concord.Core.Extract;

/// <summary>The keys of one config file, kept packed. A big list has 15 million of them (one mod alone 13 million); as
/// objects they took over 3 GB. Each key is stored as what differs from the key before it, then LZ4; walking the list
/// makes the ConfigKey objects one at a time. Every walk unpacks again, so a caller that looks up many keys makes its
/// own list or dictionary first.</summary>
[JsonConverter(typeof(ConfigKeysJson))]
[CollectionBuilder(typeof(ConfigKeys), nameof(Create))]
public sealed class ConfigKeys : IReadOnlyCollection<ConfigKey>
{
    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    private readonly byte[] _data;
    /// <summary>The length before LZ4; 0 = not compressed.</summary>
    private readonly int _raw;
    /// <summary>Text that UTF-8 cannot hold (half a surrogate pair) stays as it is.</summary>
    private readonly List<ConfigKey>? _plain;

    public int Count { get; }

    private ConfigKeys(byte[] data, int raw, int count, List<ConfigKey>? plain = null) => (_data, _raw, Count, _plain) = (data, raw, count, plain);

    public static ConfigKeys Create(ReadOnlySpan<ConfigKey> keys) => Of(keys.ToArray());

    [return: NotNullIfNotNull(nameof(keys))]
    public static implicit operator ConfigKeys?(List<ConfigKey>? keys) => keys == null ? null : Of(keys);

    public static ConfigKeys Of(IReadOnlyCollection<ConfigKey> keys)
    {
        using var p = new Packer();
        try
        {
            foreach (var k in keys)
                p.Add(Strict.GetBytes(k.Key), k.Value == null ? null : Strict.GetBytes(k.Value), k.Value == null,
                    k.Help == null ? null : Strict.GetBytes(k.Help), k.Help == null);
        }
        catch (EncoderFallbackException) { return new ConfigKeys([], 0, keys.Count, keys.ToList()); }
        return p.Done();
    }

    public IEnumerator<ConfigKey> GetEnumerator() => (_plain ?? Unpack()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private IEnumerable<ConfigKey> Unpack()
    {
        var b = _data;
        byte[]? rented = null;
        var key = ArrayPool<byte>.Shared.Rent(256);
        try
        {
            if (_raw > 0)
            {
                b = rented = ArrayPool<byte>.Shared.Rent(_raw);
                if (LZ4Codec.Decode(_data, 0, _data.Length, b, 0, _raw) != _raw) throw new InvalidDataException("packed config keys do not unpack");
            }
            var at = 0;
            for (var i = 0; i < Count; i++)
            {
                var shared = Number(b, ref at);
                var rest = Number(b, ref at);
                if (key.Length < shared + rest)
                {
                    var bigger = ArrayPool<byte>.Shared.Rent(shared + rest);
                    key.AsSpan(0, shared).CopyTo(bigger);
                    ArrayPool<byte>.Shared.Return(key);
                    key = bigger;
                }
                b.AsSpan(at, rest).CopyTo(key.AsSpan(shared));
                at += rest;
                yield return new ConfigKey(Encoding.UTF8.GetString(key, 0, shared + rest), Text(b, ref at)!, Text(b, ref at));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(key);
            if (rented != null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static int Number(byte[] b, ref int at)
    {
        int n = 0, shift = 0;
        while (true)
        {
            var x = b[at++];
            n |= (x & 0x7F) << shift;
            if (x < 0x80) return n;
            shift += 7;
        }
    }

    // stored one too high, so 0 can say "none"
    private static string? Text(byte[] b, ref int at)
    {
        var n = Number(b, ref at) - 1;
        if (n < 0) return null;
        at += n;
        return Encoding.UTF8.GetString(b, at - n, n);
    }

    internal sealed class Packer : IDisposable
    {
        private byte[] _buf = ArrayPool<byte>.Shared.Rent(4096), _key = ArrayPool<byte>.Shared.Rent(256);
        private int _at, _keyLength, _count;

        public void Add(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, bool noValue, ReadOnlySpan<byte> help, bool noHelp)
        {
            Room(key.Length + value.Length + help.Length + 20);
            var shared = key.CommonPrefixLength(_key.AsSpan(0, _keyLength));
            Number(shared);
            Number(key.Length - shared);
            Put(key[shared..]);
            Number(noValue ? 0 : value.Length + 1);
            Put(value);
            Number(noHelp ? 0 : help.Length + 1);
            Put(help);
            if (_key.Length < key.Length)
            {
                ArrayPool<byte>.Shared.Return(_key);
                _key = ArrayPool<byte>.Shared.Rent(key.Length);
            }
            key.CopyTo(_key);
            _keyLength = key.Length;
            _count++;
        }

        public ConfigKeys Done()
        {
            if (_at >= 128)
            {
                var small = ArrayPool<byte>.Shared.Rent(LZ4Codec.MaximumOutputSize(_at));
                try
                {
                    var n = LZ4Codec.Encode(_buf, 0, _at, small, 0, small.Length);
                    if (n > 0 && n < _at) return new ConfigKeys(small.AsSpan(0, n).ToArray(), _at, _count);
                }
                finally { ArrayPool<byte>.Shared.Return(small); }
            }
            return new ConfigKeys(_buf.AsSpan(0, _at).ToArray(), 0, _count);
        }

        private void Put(ReadOnlySpan<byte> s)
        {
            s.CopyTo(_buf.AsSpan(_at));
            _at += s.Length;
        }

        private void Number(int n)
        {
            while (n >= 0x80)
            {
                _buf[_at++] = (byte)(n | 0x80);
                n >>= 7;
            }
            _buf[_at++] = (byte)n;
        }

        private void Room(int more)
        {
            if (_at + more <= _buf.Length) return;
            var bigger = ArrayPool<byte>.Shared.Rent(Math.Max(_at + more, _buf.Length * 2));
            _buf.AsSpan(0, _at).CopyTo(bigger);
            ArrayPool<byte>.Shared.Return(_buf);
            _buf = bigger;
        }

        public void Dispose()
        {
            ArrayPool<byte>.Shared.Return(_buf);
            ArrayPool<byte>.Shared.Return(_key);
        }
    }
}

/// <summary>The same JSON as a List of ConfigKey, read straight into the packed form (no string is made).</summary>
internal sealed class ConfigKeysJson : JsonConverter<ConfigKeys>
{
    public override ConfigKeys Read(ref Utf8JsonReader r, Type type, JsonSerializerOptions options)
    {
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("the keys of a config file are a list");
        using var p = new ConfigKeys.Packer();
        byte[] key = ArrayPool<byte>.Shared.Rent(256), value = ArrayPool<byte>.Shared.Rent(1024), help = ArrayPool<byte>.Shared.Rent(1024);
        try
        {
            while (r.Read() && r.TokenType != JsonTokenType.EndArray)
            {
                if (r.TokenType != JsonTokenType.StartObject) throw new JsonException("a config key is an object");
                int k = -1, v = -1, h = -1;
                while (r.Read() && r.TokenType != JsonTokenType.EndObject)
                {
                    var into = r.ValueTextEquals("key"u8) ? 0 : r.ValueTextEquals("value"u8) ? 1 : r.ValueTextEquals("help"u8) ? 2 : 3;
                    r.Read();
                    switch (into)
                    {
                        case 0: k = Copy(ref r, ref key); break;
                        case 1: v = Copy(ref r, ref value); break;
                        case 2: h = Copy(ref r, ref help); break;
                        default: r.Skip(); break;
                    }
                }
                p.Add(key.AsSpan(0, Math.Max(k, 0)), value.AsSpan(0, Math.Max(v, 0)), v < 0, help.AsSpan(0, Math.Max(h, 0)), h < 0);
            }
            return p.Done();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(key);
            ArrayPool<byte>.Shared.Return(value);
            ArrayPool<byte>.Shared.Return(help);
        }
    }

    private static int Copy(ref Utf8JsonReader r, ref byte[] into)
    {
        if (r.TokenType == JsonTokenType.Null) return -1;
        if (r.TokenType != JsonTokenType.String) throw new JsonException("a config key, its value and its help are text");
        var most = r.HasValueSequence ? checked((int)r.ValueSequence.Length) : r.ValueSpan.Length;
        if (into.Length < most)
        {
            ArrayPool<byte>.Shared.Return(into);
            into = ArrayPool<byte>.Shared.Rent(most);
        }
        try { return r.CopyString(into); }
        catch (InvalidOperationException e) { throw new JsonException(e.Message, e); }
    }

    public override void Write(Utf8JsonWriter w, ConfigKeys keys, JsonSerializerOptions options)
    {
        w.WriteStartArray();
        foreach (var k in keys)
        {
            w.WriteStartObject();
            w.WriteString("key"u8, k.Key);
            if (k.Value != null) w.WriteString("value"u8, k.Value);
            if (k.Help != null) w.WriteString("help"u8, k.Help);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }
}
