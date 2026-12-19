using System.Text;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>The SKSE co-save reader on files built here in SKSE64's layout (Serialization.cpp / InternalSerialization.cpp):
/// the header, SKSE's own block with its plugin list, a plugin's records, a damaged file, and a file that is no co-save.</summary>
public static class CoSaveTests
{
    private static uint Ver(uint major, uint minor, uint build) => (major << 24) | (minor << 16) | (build << 4);
    private static uint Code(string four) => (uint)(four[0] << 24 | four[1] << 16 | four[2] << 8 | four[3]);

    /// <summary>SKSE's block (a PLGN record: Skyrim.esm, Light.esl at light index 1) and plugin "TEST" (two DATA records).</summary>
    private static byte[] Build()
    {
        var plgn = new MemoryStream();
        var p = new BinaryWriter(plgn);
        p.Write((ushort)2);
        p.Write((byte)0); p.Write((ushort)10); p.Write(Encoding.ASCII.GetBytes("Skyrim.esm"));
        p.Write((byte)0xFE); p.Write((ushort)1); p.Write((ushort)9); p.Write(Encoding.ASCII.GetBytes("Light.esl"));
        var plgnBytes = plgn.ToArray();

        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("SKSE")); w.Write(1u); w.Write(Ver(2, 3, 1)); w.Write(Ver(1, 6, 1170)); w.Write(2u);
        w.Write(0u); w.Write(1u); w.Write((uint)(12 + plgnBytes.Length));
        w.Write(Code("PLGN")); w.Write(0u); w.Write((uint)plgnBytes.Length); w.Write(plgnBytes);
        w.Write(Code("TEST")); w.Write(2u); w.Write((uint)(12 + 4 + 12 + 6));
        w.Write(Code("DATA")); w.Write(1u); w.Write(4u); w.Write(new byte[4]);
        w.Write(Code("DATA")); w.Write(1u); w.Write(6u); w.Write(new byte[6]);
        return ms.ToArray();
    }

    private static string Temp(byte[] bytes, string name = "save.skse")
    {
        var dir = Directory.CreateTempSubdirectory("concord-cosave-").FullName;
        var f = Path.Combine(dir, name);
        File.WriteAllBytes(f, bytes);
        return f;
    }

    [Test]
    public static void Reads_the_header_blocks_and_plugin_list()
    {
        var f = Temp(Build());
        var r = CoSave.Read(f);
        Assert.Equal("2.3.1", r.SkseVersion, "SKSE version");
        Assert.Equal("1.6.1170", r.RuntimeVersion, "game version");
        Assert.Equal(2, r.Plugins.Count, "plugin blocks");
        Assert.Equal("SKSE", r.Plugins[0].Uid, "SKSE's own block (id 0)");
        Assert.Equal("PLGN", r.Plugins[0].Records.Single().Type, "its plugin list record");
        Assert.Equal("Skyrim.esm|Light.esl", string.Join("|", r.SavedPlugins), "the plugin list, light index skipped");
        var test = r.Plugins[1];
        Assert.Equal("TEST", test.Uid, "a plugin id as its four characters");
        Assert.Equal(("DATA", 2, 10L), test.Records.Single(), "records by type: count and bytes");
        Assert.True(r.Plugins.All(x => x.Problem == null) && r.Notes.Count == 0, $"the file adds up ({string.Join("; ", r.Notes)})");

        // against the profile now; the id found in a DLL (its bytes as a 32-bit number in code)
        var dll = Temp([0x90, .. Encoding.ASCII.GetBytes("TSET"), 0x90], "test.dll");
        CoSave.Compare(r, ["Skyrim.esm", "New.esp"], "1.6.1170.0", "2.3.1", [("test.dll", dll), ("other.dll", Temp([1, 2, 3], "other.dll"))]);
        Assert.Equal("Light.esl", string.Join("|", r.NotActiveNow), "in the save, not active now");
        Assert.Equal("New.esp", string.Join("|", r.NewSinceSave), "active now, not in the save");
        Assert.Equal("test.dll", string.Join("|", r.Plugins[1].Named), "the DLL whose bytes hold the id");
        Assert.True(r.Notes.Count == 0, $"same game and SKSE: no note ({string.Join("; ", r.Notes)})");
        CoSave.Compare(r, ["Skyrim.esm"], "1.6.1179.0", "2.3.2", []);
        Assert.Equal(2, r.Notes.Count, "another game version and another SKSE are noted");
    }

    [Test]
    public static void A_damaged_file_is_reported_not_guessed()
    {
        var bytes = Build();
        var r = CoSave.Read(Temp(bytes[..^3]));
        Assert.True(r.Plugins.Last().Problem != null, "the cut block has a problem");
        Assert.True(r.Notes.Any(n => n.Contains("cut short")), "and a note says where the walk stopped");
        try
        {
            CoSave.Read(Temp(Encoding.ASCII.GetBytes("TESV_SAVEGAME and more bytes")));
            Assert.True(false, "a file that is no co-save must be refused");
        }
        catch (InvalidDataException e) { Assert.Contains("no SKSE co-save", e.Message, "the refusal"); }
    }

    [Test]
    public static void Finds_a_save_by_name_or_the_newest()
    {
        var dir = Directory.CreateTempSubdirectory("concord-saves-").FullName;
        File.WriteAllBytes(Path.Combine(dir, "Old.skse"), Build());
        File.SetLastWriteTimeUtc(Path.Combine(dir, "Old.skse"), DateTime.UtcNow.AddDays(-1));
        File.WriteAllBytes(Path.Combine(dir, "New.skse"), Build());
        Assert.Equal("New.skse", Path.GetFileName(CoSave.Find(dir, null)), "the newest");
        Assert.Equal("Old.skse", Path.GetFileName(CoSave.Find(dir, "Old.ess")), "by the save's name");
        Assert.Null(CoSave.Find(dir, "Missing"), "a save without a co-save");
    }
}
