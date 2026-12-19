using Concord.Core.Map;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Tests;

/// <summary>The workspace: what changed between two inventories, damaged state files, the order of the first steps.</summary>
public static class WorkTests
{
    private static ModRecord Mod(string name, string own, string eff, string? basis = null) =>
        new(name, 0, null, null, null, 1, 0, 1, [], [], 0, own, eff, basis);

    private static InventorySnapshot Snap(params ModRecord[] mods) =>
        new("p", "now", mods.Length, 0, 0, mods.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase), []);

    [Test]
    public static void Inventory_changes_are_sorted_into_kinds()
    {
        var before = Snap(Mod("Same", "a", "a"), Mod("Edited", "a", "a", "b1"), Mod("Logs only", "a", "a", "b1"),
                          Mod("Overridden", "a", "a"), Mod("Gone", "a", "a"));
        var now = Snap(Mod("Same", "a", "a"), Mod("Edited", "x", "x", "b2"), Mod("Logs only", "y", "y", "b1"),
                       Mod("Overridden", "a", "z"), Mod("Fresh", "a", "a"));
        var r = Inventory.Compare(before, now);
        Assert.Equal("Fresh", string.Join("|", r.New), "new");
        Assert.Equal("Gone", string.Join("|", r.Removed), "removed");
        Assert.Equal("Edited|Logs only", string.Join("|", r.Changed), "own files changed");
        Assert.Equal("Overridden", string.Join("|", r.PatchedOnly), "only what overrides it changed");
        Assert.Equal("Same", string.Join("|", r.Unchanged), "unchanged");
        Assert.Equal("Logs only", string.Join("|", r.SameBasis), "changed, but its map stays current");
        Assert.Equal(5, Inventory.Compare(null, now).New.Count, "a first run: everything is new");
    }

    [Test]
    public static void Damaged_state_file_names_itself()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            var file = Path.Combine(dir.FullName, "inventory.json");
            File.WriteAllText(file, "{\"profile\": \"p\", \"mods\": ");
            try
            {
                Json.Read<InventorySnapshot>(file);
                Assert.True(false, "a truncated file must not read as empty");
            }
            catch (InvalidDataException e) { Assert.Contains(file, e.Message, "the message names the file"); }
            File.WriteAllText(file, "{\"a\":1}\n{oops\n");
            try
            {
                Json.ReadLines<Dictionary<string, int>>(file);
                Assert.True(false, "a damaged line must not be skipped");
            }
            catch (InvalidDataException e) { Assert.Contains("line 2", e.Message, "the message names the line"); }
            Assert.Null(Json.Read<InventorySnapshot>(Path.Combine(dir.FullName, "missing.json")), "a missing file reads as nothing");
        }
        finally { dir.Delete(true); }
    }

    [Test]
    public static void First_missing_step_is_named()
    {
        var dir = Directory.CreateTempSubdirectory("concord-test-");
        try
        {
            Assert.Equal("inventory", MapContext.MissingStep(dir.FullName), "a new workspace starts with the inventory");
            File.WriteAllText(Path.Combine(dir.FullName, "inventory.json"), "{}");
            File.WriteAllText(Path.Combine(dir.FullName, "scripts.jsonl"), "");
            Assert.Equal("extract", MapContext.MissingStep(dir.FullName), "after inventory and deps");
            File.WriteAllText(Path.Combine(dir.FullName, "extract-summary.json"), "{}");
            File.WriteAllText(Path.Combine(dir.FullName, "plugin-census.json"), "[]");
            Assert.Null(MapContext.MissingStep(dir.FullName), "every step ran");
        }
        finally { dir.Delete(true); }
    }
}
