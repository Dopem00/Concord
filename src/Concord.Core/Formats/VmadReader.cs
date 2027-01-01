using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>One property of a script on a record. Kind as in the file: 1 object, 2 text, 3 whole number, 4 number, 5 yes / no,
/// 11 to 15 lists of these. Objects = the raw FormIDs and alias numbers (-1 = none) of kinds 1 and 11; Value = kinds 2 to 5;
/// Count = the entries of a list. Status 3 = taken off again.</summary>
public sealed record VmadProperty(string Name, byte Kind, byte Status, List<(uint Form, short Alias)> Objects, object? Value, int Count);

/// <summary>Status 2 and 3 = the script is taken off the record.</summary>
public sealed record VmadScript(string Name, byte Status, List<VmadProperty> Properties)
{
    public bool Removed => Status is 2 or 3;
    public VmadProperty? Property(string name) => Properties.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

public sealed record VmadFragment(int Stage, string Script, string Function);

public sealed record VmadAlias(short Alias, List<VmadScript> Scripts);

/// <summary>The scripts of one record with what their properties are filled with; for a quest also which function runs at which
/// stage, and the scripts of its aliases. Whole = read to the end; what stands before the damage is kept otherwise.</summary>
public sealed record VmadData(List<VmadScript> Scripts, List<VmadFragment> Fragments, List<VmadAlias> Aliases, bool Whole)
{
    public static VmadData Read(ReadOnlySpan<byte> v, bool quest)
    {
        var (scripts, fragments, aliases) = (new List<VmadScript>(), new List<VmadFragment>(), new List<VmadAlias>());
        var p = 0;
        try
        {
            List(v, ref p, scripts);
            if (quest && p < v.Length)
            {
                p++;                                             // fragment data version
                int n = U16(v, ref p);
                Text(v, ref p);                                  // fragment script file
                for (var i = 0; i < n; i++)
                {
                    int stage = U16(v, ref p);
                    p += 7;
                    var script = Text(v, ref p);
                    fragments.Add(new VmadFragment(stage, script, Text(v, ref p)));
                }
                n = U16(v, ref p);
                for (var i = 0; i < n; i++)
                {
                    // the alias as an object: its number stands in the middle in format 2, first after the FormID in format 1
                    var at = p;
                    p += 8;
                    var format = BinaryPrimitives.ReadInt16LittleEndian(v[(p + 2)..]);
                    var alias = new VmadAlias(BinaryPrimitives.ReadInt16LittleEndian(v[(at + (format == 1 ? 4 : 2))..]), []);
                    List(v, ref p, alias.Scripts);
                    aliases.Add(alias);
                }
            }
            return new VmadData(scripts, fragments, aliases, true);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or InvalidDataException)
        {
            return new VmadData(scripts, fragments, aliases, false);
        }
    }

    private static void List(ReadOnlySpan<byte> v, ref int p, List<VmadScript> to)
    {
        var version = BinaryPrimitives.ReadInt16LittleEndian(v[p..]);
        var format = BinaryPrimitives.ReadInt16LittleEndian(v[(p + 2)..]);
        p += 4;
        int count = U16(v, ref p);
        for (var s = 0; s < count; s++)
        {
            var name = Text(v, ref p).TrimEnd('\0', ' ');
            var status = version >= 4 ? v[p++] : (byte)0;
            int n = U16(v, ref p);
            var props = new List<VmadProperty>(Math.Min(n, 256));
            for (var i = 0; i < n; i++)
            {
                var prop = Text(v, ref p);
                var kind = v[p++];
                var st = version >= 4 ? v[p++] : (byte)1;
                var objects = new List<(uint, short)>();
                object? value = null;
                var entries = 0;
                if (kind is >= 11 and <= 15)
                {
                    var many = BinaryPrimitives.ReadUInt32LittleEndian(v[p..]);
                    p += 4;
                    if (many > v.Length) throw new InvalidDataException("a list longer than the record");
                    entries = (int)many;
                }
                switch (kind)
                {
                    case 1: objects.Add(Object(v, ref p, format)); break;
                    case 2: value = Text(v, ref p); break;
                    case 3: value = BinaryPrimitives.ReadInt32LittleEndian(v[p..]); p += 4; break;
                    case 4: value = BinaryPrimitives.ReadSingleLittleEndian(v[p..]); p += 4; break;
                    case 5: value = v[p++] != 0; break;
                    case 11: for (var k = 0; k < entries; k++) objects.Add(Object(v, ref p, format)); break;
                    case 12: for (var k = 0; k < entries; k++) Text(v, ref p); break;
                    case 13 or 14: p += 4 * entries; break;
                    case 15: p += entries; break;
                    default: throw new InvalidDataException($"property type {kind}");
                }
                if (p > v.Length) throw new InvalidDataException("the record breaks off");
                props.Add(new VmadProperty(prop, kind, st, objects, value, entries));
            }
            to.Add(new VmadScript(name, status, props));
        }
    }

    private static (uint, short) Object(ReadOnlySpan<byte> v, ref int p, int format)
    {
        var at = v.Slice(p, 8);
        p += 8;
        return format == 1
            ? (BinaryPrimitives.ReadUInt32LittleEndian(at), BinaryPrimitives.ReadInt16LittleEndian(at[4..]))
            : (BinaryPrimitives.ReadUInt32LittleEndian(at[4..]), BinaryPrimitives.ReadInt16LittleEndian(at[2..]));
    }

    private static ushort U16(ReadOnlySpan<byte> v, ref int p)
    {
        var x = BinaryPrimitives.ReadUInt16LittleEndian(v[p..]);
        p += 2;
        return x;
    }

    private static string Text(ReadOnlySpan<byte> v, ref int p)
    {
        int n = U16(v, ref p);
        var s = Encoding.Latin1.GetString(v.Slice(p, n));
        p += n;
        return s;
    }
}
