using System.Text;

namespace Concord.Core.Formats;

/// <summary>Plugin header (TES4 record) of an .esp / .esm / .esl. Only the header is read, so this is instant even for
/// huge plugins. Record contents (quests, dialogue...) are read through houseCARL, which handles overrides, localized
/// strings and compression.</summary>
public sealed record EspHeader(uint Flags, bool MasterFlag, bool Light, bool Localized, float? Version, uint? Records,
    List<string> Masters, string Author, string Description)
{
    public const uint FlagMaster = 0x1, FlagLocalized = 0x80, FlagLight = 0x200;

    static EspHeader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static EspHeader Read(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        if (fs.Length < 24 || br.ReadUInt32() != 0x34534554) // "TES4"
            throw new InvalidDataException($"not a Skyrim plugin: {path}");
        var size = br.ReadUInt32();
        var flags = br.ReadUInt32();
        // cut off inside its header: what is left would read as fewer masters than it has
        if (24 + (long)size > fs.Length) throw new InvalidDataException($"the plugin is cut short: {path}");
        fs.Seek(24, SeekOrigin.Begin);
        var data = br.ReadBytes((int)Math.Min(size, fs.Length - 24));
        var cp = Encoding.GetEncoding(1252);
        float? version = null;
        uint? records = null;
        var masters = new List<string>();
        string author = "", description = "";
        var i = 0;
        while (i + 6 <= data.Length)
        {
            var typ = Encoding.ASCII.GetString(data, i, 4);
            int len = BitConverter.ToUInt16(data, i + 4);
            var v = data.AsSpan(i + 6, Math.Min(len, data.Length - i - 6));
            switch (typ)
            {
                case "HEDR" when v.Length >= 12:
                    version = MathF.Round(BitConverter.ToSingle(v[..4]), 2);
                    records = BitConverter.ToUInt32(v[4..8]);
                    break;
                case "MAST": masters.Add(EspRecords.PluginName(v)); break;
                case "CNAM": author = cp.GetString(v).TrimEnd('\0'); break;
                case "SNAM":
                    description = cp.GetString(v).TrimEnd('\0');
                    if (description.Length > 500) description = description[..500];
                    break;
            }
            i += 6 + len;
        }
        return new EspHeader(flags, (flags & FlagMaster) != 0, (flags & FlagLight) != 0, (flags & FlagLocalized) != 0,
            version, records, masters, author, description);
    }

    public static bool IsPlugin(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".esp" or ".esm" or ".esl";
}
