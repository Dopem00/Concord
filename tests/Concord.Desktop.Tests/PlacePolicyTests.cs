using Concord.Desktop.Bridge;

namespace Concord.Desktop.Tests;

/// <summary>What the window may ask with "concord place": one place, or the newest crash log or save. No file, no folder.</summary>
public static class PlacePolicyTests
{
    [Test]
    public static void PlaceQuestionsOfTheWindow()
    {
        foreach (var good in new[] { "Riverwood", "5,-3", "-5,3", "009732:Skyrim.esm", "High|Hrothgar", "Riverwood|--json", "5,-3|--world|Skyrim|--json", "--crash|--json", "--save" })
            PlacePolicy.Check(["place", .. good.Split('|')]);
        foreach (var bad in new[] { "", "--json", "--survey", "--crash|C:/x.log", "--crash|--save", "--save|Riverwood", "--crash|--world|Skyrim", "Riverwood|--dir|C:/x",
            "Riverwood|--my-games|C:/x", "Riverwood|--world", "Riverwood|--world|--json", "Riverwood|--json|--json", "Riverwood|--world|A|--world|B", "a\nb", new string('a', 101) })
            Assert.Equal("refused", Assert.Throws<BridgeError>(() => PlacePolicy.Check(bad.Length == 0 ? ["place"] : ["place", .. bad.Split('|')]), bad).Code, bad);
    }
}
