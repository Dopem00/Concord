using Concord.Core.Clash;

namespace Concord.Tests;

/// <summary>Record clashes: xEdit's ModGroup files. Every mark, CRC lists, load order, and lines that cannot be read.</summary>
public static class ModGroupsTests
{
    private static readonly string[] Order = ["One.esm", "Two.esp", "Three.esp", "Four.esp", "Five.esp"];

    private static ModGroups Read(string text, string[]? order = null, Func<ClashPlugin, uint>? crc = null)
    {
        var lab = new ClashLab();
        foreach (var p in order ?? Order) lab.Add(p, []);
        var dir = Directory.CreateTempSubdirectory("concord-modgroups-").FullName;
        try
        {
            var path = Path.Combine(dir, "Two.modgroups");
            File.WriteAllText(path, text);
            return ModGroups.Read(lab.Plugins, [path], crc ?? (p => (uint)(0xAAAA0000 + p.Index)));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Every hidden pair as "later>earlier", places in the load order from 0.</summary>
    private static string Pairs(ModGroups g) =>
        string.Join(" ", from l in Enumerable.Range(0, 6) from e in Enumerable.Range(0, 6) where g.Hides(l, e) select $"{l}>{e}");

    private static void Is(string text, string pairs, string what, string[]? order = null)
    {
        var g = Read(text, order);
        Assert.Equal(pairs, Pairs(g), what);
        Assert.Equal(0, g.Problems.Count, $"{what}: every line reads ({string.Join("; ", g.Problems)})");
    }

    [Test]
    public static void PlainLinesHideEverythingAboveThem()
    {
        Is("[G]\nOne.esm\nTwo.esp\nThree.esp\n", "1>0 2>0 2>1", "three plugins in order");
        Is("[G]\nOne.esm\nTwo.esp\nNot There.esp\n", "", "a plugin it needs is not active");
        Is("[G]\nTwo.esp\nOne.esm\n", "", "another load order than the group's");
        Is("; note\r\n\r\n  [ G ]  \r\n  one.ESM \r\n; note\r\nTWO.esp\r\n", "1>0", "comments, blanks, Windows line ends, case");
    }

    [Test]
    public static void Optional()
    {
        Is("[G]\nOne.esm\n+Not There.esp\nThree.esp\n", "2>0", "missing: the group still counts");
        Is("[G]\nOne.esm\n+Two.esp\nThree.esp\n", "1>0 2>0 2>1", "there: it takes part");
    }

    [Test]
    public static void Forbidden()
    {
        Is("[G]\nOne.esm\nTwo.esp\n!Not There.esp\n", "1>0", "absent: the group counts");
        Is("[G]\nOne.esm\nTwo.esp\n!Three.esp\n", "", "there: it does not");
        Is("[G]\nOne.esm\nTwo.esp\n!Three.esp:DEADBEEF\n", "1>0", "there in another version: it counts, and the plugin takes no part");
        Is("[G]\nOne.esm\nTwo.esp\n!Three.esp:AAAA0002\n", "", "there in that version: it does not");
    }

    [Test]
    public static void BlockMembersInAnyOrder()
    {
        string[] swapped = ["One.esm", "Three.esp", "Two.esp", "Four.esp"];
        Is("[G]\nOne.esm\nTwo.esp\nThree.esp\nFour.esp\n", "", "without the mark the order is wrong", swapped);
        // in this order Three (1) loads before Two (2), so neither of the two hides the other
        Is("[G]\nOne.esm\n{Two.esp\n{Three.esp\nFour.esp\n", "1>0 2>0 3>0 3>1 3>2", "with it, any order inside the block", swapped);
        Is("[G]\n{Two.esp\n{Three.esp\nOne.esm\n", "", "what follows the block must load after all of it");
        Is("[G]\nTwo.esp\n{One.esm\n{Three.esp\n", "", "the block must load after what stands above it");
    }

    [Test]
    public static void AnyOrder()
    {
        Is("[G]\nTwo.esp\nThree.esp\n}One.esm\n", "2>1", "loads anywhere; it cannot hide what loads later than itself");
        Is("[G]\nOne.esm\n}Four.esp\nTwo.esp\n", "1>0 3>0", "and the next line does not have to follow it");
    }

    [Test]
    public static void NeitherSide() => Is("[G]\nOne.esm\n-Two.esp\nThree.esp\n", "2>0", "'-' hides nothing and is not hidden");

    [Test]
    public static void TargetOnly() => Is("[G]\nOne.esm\n@Two.esp\nThree.esp\n", "2>0 2>1", "'@' is hidden and hides nothing");

    [Test]
    public static void SourceOnly() => Is("[G]\nOne.esm\n#Two.esp\nThree.esp\n", "1>0 2>0", "'#' hides and is not hidden");

    [Test]
    public static void MarksTogether() => Is("[G]\nOne.esm\n+@Two.esp\n+#Not There.esp\n{+Three.esp\n", "2>0 2>1", "several marks on a line");

    [Test]
    public static void CrcList()
    {
        Is("[G]\nOne.esm\nTwo.esp:12345678,aaaa0001\n", "1>0", "one of the versions, digits in any case");
        Is("[G]\nOne.esm\nTwo.esp:12345678\n", "", "another version of a plugin it needs");
        Is("[G]\nOne.esm\n+Two.esp:12345678\nThree.esp\n", "2>0", "another version of an optional one: as if it was missing");
        var asked = new List<string>();
        Read("[G]\nOne.esm\nTwo.esp:AAAA0001\n", crc: p =>
        {
            asked.Add(p.Name);
            return 0xAAAA0001;
        });
        Assert.Equal("Two.esp", string.Join(",", asked), "only a plugin named with a CRC is read for it");
    }

    [Test]
    public static void CrcOfTheRealFile()
    {
        var dir = Directory.CreateTempSubdirectory("concord-modgroups-").FullName;
        try
        {
            var plugin = Path.Combine(dir, "One.esm");
            File.WriteAllText(plugin, "123456789");   // the known check value of CRC32: CBF43926
            var file = Path.Combine(dir, ModGroups.GlobalFile);
            File.WriteAllText(file, "[G]\nOne.esm:CBF43926\nTwo.esp\n");
            var lab = new ClashLab();
            lab.Add("One.esm", []);
            lab.Add("Two.esp", []);
            ClashPlugin[] plugins = [lab.Plugins[0] with { Path = plugin }, lab.Plugins[1]];
            Assert.True(ModGroups.Read(plugins, [file]).Hides(1, 0), "the CRC32 of the file's content");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void BadLinesAreNamedAndSwitchOnlyTheirGroupOff()
    {
        var g = Read("Stray.esp\n[A]\nOne.esm\nTwo.esp:12\n[B]\nOne.esm\nThree.esp\n[C]\nOne.esm\nFour.esp:11111111:22222222\n[D]\n+\n[E\nOne.esm\nFive.esp\n");
        Assert.Equal("2>0", Pairs(g), "only the good group counts");
        Assert.Equal(5, g.Problems.Count, $"each bad line once ({string.Join("; ", g.Problems)})");
        Assert.Contains("line 1: stands before the first group", g.Problems[0], "a line outside a group");
        Assert.Contains("Two.modgroups, line 4: a CRC is not 8 hexadecimal digits: Two.esp:12", g.Problems[1], "file, line and reason");
        Assert.Contains("more than one colon", g.Problems[2], "two colons");
        Assert.Contains("no plugin name", g.Problems[3], "marks only");
        Assert.Contains("no closing bracket", g.Problems[4], "a broken group name");
        Assert.Equal("a line in it could not be read", g.Groups[0].Inactive, "and the group says why it is off");
    }

    [Test]
    public static void AGroupSaysWhyItDoesNotCount()
    {
        var g = Read("[A]\nOne.esm\nNope.esp\n[B]\nTwo.esp\nOne.esm\n[C]\nOne.esm\nTwo.esp\n!Three.esp\n[D]\nOne.esm:00000000\n[E]\nOne.esm\n");
        Assert.Equal("Nope.esp is not active|One.esm loads in another place than the group says|" +
                     "Three.esp is active, and the group must not be used with it|One.esm is another version|",
            string.Join("|", g.Groups.Select(x => x.Inactive)), "the five groups");
    }
}
