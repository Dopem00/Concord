using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Formats;

/// <summary>The string table of a compiled script, without reading its code: every name and literal the script uses
/// (functions, variables, types, string constants such as a StorageUtil / JsonUtil key or a mod event name). Used for
/// list-wide "who names this" sweeps (refs, deadkeys), where a full Pex.Parse of every script would cost minutes.</summary>
public static class PexStrings
{
    static PexStrings() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string[] Read(byte[] b)
    {
        if (b.Length < 18 || BinaryPrimitives.ReadUInt32BigEndian(b) != 0xFA57C0DE) throw new InvalidDataException("not a Skyrim pex");
        var cp = Encoding.GetEncoding(1252);
        var p = 4 + 1 + 1 + 2 + 8;
        string W()
        {
            int n = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p));
            var s = cp.GetString(b, p + 2, n);
            p += 2 + n;
            return s;
        }
        W(); W(); W(); // source, user, machine
        var st = new string[BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p))];
        p += 2;
        for (var i = 0; i < st.Length; i++) st[i] = W();
        return st;
    }
}
