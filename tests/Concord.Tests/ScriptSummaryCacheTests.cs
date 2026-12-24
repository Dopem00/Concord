using Concord.Core.Deps;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Tests;

/// <summary>What the second plugin check does not do again: parse scripts that did not change (cache\script-summaries.bin)
/// and write a report nothing changed in (HcCheck.KeptReport).</summary>
public static class ScriptSummaryCacheTests
{
    private static ScriptSummary Summary(string name, string layer, bool loose) =>
        new(name, layer, loose, "Quest", ["Actor", "Debug"], ["OnThing"], [], ["DoIt"], "2024-01-02");

    private static string Text(ScriptSummary s) => string.Join("/", s.Name, s.Layer, s.Loose, s.Parent, string.Join(",", s.Needs),
        string.Join(",", s.Listens), string.Join(",", s.Sends), s.Natives == null ? "-" : string.Join(",", s.Natives), s.Compiled ?? "-");

    [Test]
    public static void Script_summaries_are_reused_until_the_script_or_its_archive_changes()
    {
        using var sb = new Sandbox();
        sb.Write("mods/A/scripts/one.pex", "1");
        sb.Write("mods/A/A.bsa", "archive");
        var (pex, bsa, dir) = (Path.Combine(sb.Root, "mods", "A", "scripts", "one.pex"), Path.Combine(sb.Root, "mods", "A", "A.bsa"), Path.Combine(sb.Root, "sumcache"));
        var loose = new Provider("A", true, pex, null);
        var packed = new Provider("A", false, bsa, "scripts/two.pex");
        var bare = new Provider("A", false, bsa, "scripts/three.pex");
        var parsed = 0;
        ScriptSummary One(Provider p, string name) { parsed++; return Summary(name, p.Layer, p.Loose); }
        ScriptSummary Bare() { parsed++; return new("Three", "A", false, null, [], [], [], null, null); }
        string Pass(Provider first, bool fresh = false)
        {
            parsed = 0;
            var c = ScriptSummaryCache.Load(dir, fresh);
            var s = string.Join(" ", Text(c.Get(first, () => One(first, "One"))), Text(c.Get(packed, () => One(packed, "Two"))), Text(c.Get(bare, Bare)));
            Assert.Equal(parsed, c.Misses, "a miss is a parse");
            c.Save();
            return s;
        }

        var made = Pass(loose);
        Assert.Equal(3, parsed, "nothing cached yet");
        Assert.Equal(made, Pass(loose), "the same summaries from the cache, nulls and empty lists too");
        Assert.Equal(0, parsed, "nothing parsed again");
        Assert.Contains("One/B/True", Pass(loose with { Layer = "B" }), "the layer is the asker's, not the stored one");
        Assert.Equal(0, parsed, "a layer is no change of the script");
        Pass(loose, fresh: true);
        Assert.Equal(3, parsed, "--force parses every script");

        File.SetLastWriteTimeUtc(pex, DateTime.UtcNow.AddHours(1));
        Pass(loose);
        Assert.Equal(1, parsed, "only the changed script");
        File.WriteAllText(bsa, "archive, longer");
        Pass(loose);
        Assert.Equal(2, parsed, "both scripts of the changed archive");

        var file = Path.Combine(dir, ScriptSummaryCache.FileName);
        var bytes = File.ReadAllBytes(file);
        foreach (var damaged in new[] { bytes[..(bytes.Length / 2)], bytes[..6], [1, 2, 3], [.. bytes[..8], 255, 255, 255, 255, .. bytes[12..]] })
        {
            File.WriteAllBytes(file, damaged);
            Assert.Equal(made, Pass(loose), "a damaged cache is made again");
            Assert.Equal(3, parsed, "and nothing of it is believed");
        }
    }

    [Test]
    public static void The_kept_report_stands_only_for_its_own_key_and_untouched_files()
    {
        using var sb = new Sandbox();
        string At(string f) => Path.Combine(sb.Root, f);
        var (key, json, md) = (At("report.key"), At("hccheck.json"), At("hccheck.md"));
        HcCheck.KeptReport New() => new(key, "10 20", json, md);
        void Make(string? k)
        {
            Json.Write(json, new HcCheckReport("2026-01-01T00:00:00", "1", true, 7, 0, 0, [], [], []));
            File.WriteAllText(md, "text");
            var r = New();
            r.Key = k;
            r.Done();
        }

        Assert.True(New().Read("k") == null, "no report yet");
        Make("k");
        var kept = New();
        Assert.Equal(7, kept.Read("k")?.Plugins ?? -1, "the same key: the report as it was written");
        Assert.True(kept.Same, "nothing to write");
        File.SetLastWriteTimeUtc(json, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        kept.Done();
        Assert.True(File.GetLastWriteTimeUtc(json).Year > 2020, "dated by this run");
        Assert.True(New().Read("k") != null, "the date is not part of what is compared");
        Assert.True(New().Read("other") == null, "another key");
        Assert.True(New().Read(null) == null, "no key");
        File.WriteAllText(md, "text, edited");
        Assert.True(New().Read("k") == null, "a changed file is made again");
        Make("k");
        File.Delete(md);
        Assert.True(New().Read("k") == null, "a deleted file too");
        Make(null);
        Assert.True(!File.Exists(key), "a run without a key leaves none behind");
    }
}
