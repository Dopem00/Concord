using Concord.Core.Clash;
using Concord.Core.Formats;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Tests;

/// <summary>What a card tells a player about a record: what it is, what happened, what to notice, what to do.</summary>
public static class ClashStoryTests
{
    private const int Sky = 0, Mine = 1, Late = 2;
    private static byte[] Place(float x) => ClashLab.Dec("DATA", x, 0, 0, 0, 0, 0);

    private static ClashLab Lab(params string[] masters)
    {
        var lab = new ClashLab();
        lab.Add("Skyrim.esm", []);
        lab.Add("Mine.esp", ["Skyrim.esm"], "Better Inns");
        lab.Add("Late.esp", masters.Length > 0 ? masters : ["Skyrim.esm"], "Big Towns");
        return lab;
    }

    private static (ClashRow Row, ClashModSummary Mod) Read(ClashLab lab)
    {
        var judged = new ClashRules(lab, ModGroups.None).Judge("Better Inns", lab.Chains);
        var mod = ClashReport.Summarize(lab, judged);
        return (judged.Rows.First(r => r.Side == ClashSide.Loses), mod);
    }

    /// <summary>A placed object of a base with this editor id, as the game, the mod and the later mod have it.</summary>
    private static ClashLab Object(string type, string id, byte[] before, byte[] mine, byte[] late, uint mineFlags = 0)
    {
        var lab = Lab();
        lab.Put(Sky, Sky, 0x50, type, 0, ClashLab.Text("EDID", id));
        foreach (var (p, own) in new[] { (Sky, before), (Mine, mine), (Late, late) })
            lab.Put(p, Sky, 0x100, "REFR", p == Mine ? mineFlags : 0, ClashLab.Num("NAME", 0x50), own);
        return lab;
    }

    private static void NoTechnicalWords(ClashTale t)
    {
        var all = string.Join(" ", t.What, t.Happened, t.Notice, t.AdviceWhy);
        foreach (var word in new[] { "FormID", "record", "override", "REFR", "NPC_", "PACK", "xEdit", ".esp", ".esm", "000100" })
            Assert.False(all.Contains(word, StringComparison.Ordinal), $"\"{word}\" in: {all}");
    }

    [Test]
    public static void ASmallSpotIsLeftAlone()
    {
        var (row, mod) = Read(Object("IDLM", "RailLeanMarker", Place(0), Place(0), Place(0), EspRecord.FlagInitiallyDisabled));
        var t = row.Tale!;
        Assert.Equal("A spot where people lean on a railing", t.What, "what it is");
        Assert.Equal("Better Inns had hidden it. Big Towns shows it again.", t.Happened, "what happened, with the names of the mods");
        Assert.Equal("Now and then somebody leans on the railing there again.", t.Notice, "what to notice");
        Assert.Equal(ClashStory.Leave, t.Advice, "nobody needs a patch for it");
        Assert.Equal($"Harmless {ClashReport.TooSmall}", $"{row.Verdict} {row.Fields[0].Rule}", "so it does not ask for a look");
        Assert.Equal("0 1", $"{mod.Loses.Look} {mod.Loses.Harmless}", "nor is it counted there");
        NoTechnicalWords(t);
    }

    [Test]
    public static void ABedThatChangedHandsIsPutBack()
    {
        var (row, mod) = Read(Object("FURN", "CommonBed01", ClashLab.Num("XOWN", 0x60), ClashLab.Num("XOWN", 0x61), ClashLab.Num("XOWN", 0x60)));
        Assert.Equal(ClashVerdict.Look, row.Verdict, "worth a look");
        Assert.Equal("A bed", row.Tale!.What, "what");
        Assert.Contains("who may use it", row.Tale.Happened, "what changed");
        Assert.Contains("another bed", row.Tale.Notice, "what to notice");
        Assert.Equal(ClashStory.Mine, row.Tale.Advice, "Concord can write it");
        Assert.Equal(row.Tale.What, mod.Cards.Single().Tale!.What, "the card tells the same");
        NoTechnicalWords(row.Tale);
    }

    [Test]
    public static void ASeatForSomebodyElseIsNotMadeToSoundBad()
    {
        var (row, _) = Read(Object("FURN", "CommonChair01", ClashLab.Num("XOWN", 0x60), ClashLab.Num("XOWN", 0x61), ClashLab.Num("XOWN", 0x60)));
        Assert.Equal("Somebody else may use it. Nothing breaks.", row.Tale!.Notice, "what to notice");
        NoTechnicalWords(row.Tale);
    }

    [Test]
    public static void AListThatWasKeptInPartSaysSo()
    {
        var lab = Lab();
        foreach (var (p, own) in new[] { (Sky, new uint[] { 0x60, 0x61 }), (Mine, [0x60, 0x62]), (Late, [0x60, 0x61, 0x63]) })
            lab.Put(p, Sky, 0x100, "NPC_", 0, [ClashLab.Text("EDID", "Belethor"), .. own.Select(o => ClashLab.Num("PKID", o))]);
        var (row, _) = Read(lab);
        Assert.Contains("keeps only some of that.", row.Tale!.Happened, "what happened");
        NoTechnicalWords(row.Tale);
    }

    [Test]
    public static void WhatConcordCannotWriteNamesTheKindAndSaysWhatElseToDo()
    {
        var lab = Lab();
        foreach (var (p, hour) in new[] { (Sky, 8u), (Mine, 9u), (Late, 8u) })
            lab.Put(p, Sky, 0x100, "PACK", 0, ClashLab.Text("EDID", "Sleep"), ClashLab.Num("PSDT", hour, 0, 1));
        var t = Read(lab).Row.Tale!;
        Assert.Equal(ClashStory.Patch, t.Advice, "look for a patch");
        Assert.Contains("daily routines of people", t.AdviceWhy, "the kind in plain words");
        Assert.Contains("Nexus", t.AdviceWhy, "and where to look");
        NoTechnicalWords(t);
    }

    [Test]
    public static void ConcordSaysWhenItDoesNotKnow()
    {
        var (row, _) = Read(Object("ACTI", "SomeTrigger", ClashLab.Num("XEZN", 0x60), ClashLab.Num("XEZN", 0x61), ClashLab.Num("XEZN", 0x60)));
        Assert.Equal("An invisible trigger", row.Tale!.What, "what");
        Assert.Equal(ClashStory.Unknown, row.Tale.Notice, "no guess");
    }

    [Test]
    public static void APatchForBothModsIsNoOpenQuestion()
    {
        var lab = new ClashLab();
        lab.Add("Skyrim.esm", []);
        lab.Add("Mine.esp", ["Skyrim.esm"], "Better Inns");
        lab.Add("Town.esp", ["Skyrim.esm"], "Big Towns");
        lab.Add("Patch.esp", ["Skyrim.esm", "Mine.esp", "Town.esp"], "Inns and Towns Patch");
        for (var p = 0; p < 4; p++) lab.Put(p, Sky, 0x100, "NPC_", 0, ClashLab.Text("FULL", "Hern"), ClashLab.Num("DOFT", 0x60u + (uint)p));
        var row = Read(lab).Row;
        Assert.Equal("Patch.esp", row.DecidedBy, "who decided");
        Assert.Equal(ClashWanted.Known, row.Wanted, "not \"both changed it\"");
        Assert.Equal("Inns and Towns Patch is a patch made for Better Inns and Big Towns. It decided what the game uses.", row.Tale!.Happened, "said plainly");
        Assert.Equal("leave A patch already took care of this. There is nothing to do.", $"{row.Tale.Advice} {row.Tale.AdviceWhy}", "nothing to do");
        // a later mod that knows only this one decided nothing between two mods
        lab = Lab("Skyrim.esm", "Mine.esp");
        for (var p = 0; p < 3; p++) lab.Put(p, Sky, 0x100, "NPC_", 0, ClashLab.Num("DOFT", 0x60u + (uint)p));
        Assert.Null(Read(lab).Row.DecidedBy, "a mod built on this one is no patch for two");
    }

    [Test]
    public static void ACardOfSeveralSaysWhatTheyHaveInCommon()
    {
        var lab = Lab();
        lab.Put(Sky, Sky, 0x50, "FURN", 0, ClashLab.Text("EDID", "CommonBed01"));
        for (uint n = 0x100; n < 0x103; n++)
            foreach (var (p, owner) in new[] { (Sky, 0x60u), (Mine, 0x61u), (Late, 0x60u) })
                lab.Put(p, Sky, n, "REFR", 0, ClashLab.Num("NAME", 0x50), ClashLab.Num("XOWN", owner));
        var card = Read(lab).Mod.Cards.Single();
        Assert.Equal(3, card.Records, "one card");
        Assert.Contains("A bed (3 of these)", card.Tale!.What, "said once");
        Assert.Equal(ClashStory.Mine, card.Tale.Advice, "one advice");
    }

    [Test]
    public static void APersonCopiedFromAnotherOneChangedAsAWhole()
    {
        byte[] name = ClashLab.Text("FULL", "Hern");
        var lab = Lab();
        lab.Put(Sky, Sky, 0x100, "NPC_", 0, name, ClashLab.Num("DOFT", 1));
        lab.Put(Mine, Sky, 0x100, "NPC_", 0, name, ClashLab.Num("DOFT", 2));
        lab.Put(Late, Sky, 0x100, "NPC_", 0, name, ClashLab.Num("DOFT", 1), ClashLab.Num("TPLT", 0x70));
        var row = Read(lab).Row;
        Assert.Equal("Wanted Both", $"{row.Verdict} {row.Wanted}", "the later mod takes the clothes from the other person");
    }
}
