// Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
// tests/python/test_authorreading.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// SkySteward took this from SkyWright by A Piranha (https://github.com/Piranha91/SkyWright, GPL-3.0-only).
// Changes from the original: Python unittest to Concord's [Test], one test per test, same fixtures and assertions; the
// verifier is Verify.Run / concord author verify instead of authorreading.py, and preparation is concord author prepare;
// the whole-pages test writes a ModOrganizer.ini (Concord's MO2 reader needs the file SkySteward's reader only hashed).

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Concord.Core.Steward.AuthorReading;

namespace Concord.Tests;

/// <summary>Quote integrity, explicit missing readings and profile checks for model-authored claims.</summary>
public static class StewardAuthorReadingTests
{
    /// <summary>A code-point slice, as Python's text[start:end].</summary>
    internal static string Cp(string text, int start, int end)
    {
        var index = PageWords.CodePoints(text);
        return text[index[start]..index[end]];
    }

    internal static int CpLength(string text) => PageWords.CodePoints(text).Length - 1;

    /// <summary>Python's text.index(needle), in code points.</summary>
    internal static int CpIndex(string text, string needle) => CpLength(text[..text.IndexOf(needle, StringComparison.Ordinal)]);

    internal static string Sha(string text) => Verify.Digest(System.Text.Encoding.UTF8.GetBytes(text));

    private sealed class Rig : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("concord-authorreading-").FullName;
        public readonly string Raw, Meta, Text;
        public readonly int Split;
        public readonly JsonObject Page, Pages, Claim, Claims, Facts;

        public Rig()
        {
            Raw = Path.Combine(Root, "saved-page.json");
            File.WriteAllText(Raw, "synthetic source, never a copied author page");
            Text = "\U0001F408\nLoad Alpha.esp after Beta.esp.\nIf Optional.esp is active, use the patch.";
            Split = CpIndex(Text, "If Optional");
            var len = CpLength(Text);
            Page = new JsonObject
            {
                ["pageId"] = 9001, ["status"] = "available", ["text"] = Text, ["textSha256"] = Sha(Text), ["spanUnit"] = "unicode-code-points",
                ["readDate"] = "2026-11-30", ["url"] = "https://example.invalid/pages/9001", ["name"] = "Synthetic Alpha",
                ["source"] = new JsonObject { ["path"] = Raw, ["sha256"] = Verify.Digest(File.ReadAllBytes(Raw)) },
                ["passages"] = new JsonArray(
                    P("p000001", 0, 2, Cp(Text, 0, 2)), P("p000002", 2, Split, Cp(Text, 2, Split)), P("p000003", Split, len, Cp(Text, Split, len))),
            };
            Pages = new JsonObject { ["schemaVersion"] = 1, ["producer"] = "pagetext", ["targetPageId"] = 9001, ["pages"] = new JsonArray(Page) };
            Claim = new JsonObject
            {
                ["id"] = "load-order", ["pageId"] = 9001, ["textSha256"] = Sha(Text), ["kind"] = "order",
                ["interpretation"] = "The model reads this as Beta preceding Alpha.",
                ["quotes"] = new JsonArray(new JsonObject { ["passageId"] = "p000002", ["start"] = 2, ["end"] = Split - 1, ["quote"] = Cp(Text, 2, Split - 1) }),
                ["mentions"] = new JsonArray(Mention("a", "Alpha.esp", new JsonObject { ["plugin"] = "Alpha.esp" }),
                    Mention("b", "Beta.esp", new JsonObject { ["plugin"] = "Beta.esp" })),
                ["order"] = new JsonArray("b", "a"),
            };
            Claims = new JsonObject
            {
                ["schemaVersion"] = 1, ["targetPageId"] = 9001, ["model"] = "controlled test reading",
                ["readings"] = new JsonArray(new JsonObject { ["pageId"] = 9001, ["textSha256"] = Sha(Text), ["state"] = "read" }),
                ["claims"] = new JsonArray(Claim),
            };
            Meta = Path.Combine(Root, "meta.ini");
            File.WriteAllText(Meta, "synthetic profile input");
            Facts = new JsonObject
            {
                ["schemaVersion"] = 1, ["complete"] = true,
                ["directoryFilter"] = new JsonObject { ["names"] = new JsonArray("meta.ini"), ["extensions"] = new JsonArray(".esp", ".esm", ".esl") },
                ["inputs"] = new JsonArray(new JsonObject { ["path"] = Meta, ["sha256"] = Verify.Digest(File.ReadAllBytes(Meta)) }),
                ["directories"] = new JsonArray(new JsonObject { ["path"] = Root, ["files"] = new JsonArray("meta.ini") }),
                ["activePlugins"] = new JsonArray(new JsonObject { ["name"] = "Alpha.esp" }, new JsonObject { ["name"] = "Beta.esp" }),
                ["mods"] = new JsonArray(
                    new JsonObject { ["nexusId"] = 9001, ["folder"] = "Alpha", ["activePlugins"] = new JsonArray("Alpha.esp"), ["installedFileIds"] = new JsonArray(123), ["metadataKnown"] = true },
                    new JsonObject { ["nexusId"] = 9002, ["folder"] = "Beta", ["activePlugins"] = new JsonArray("Beta.esp"), ["installedFileIds"] = new JsonArray(456), ["metadataKnown"] = true }),
            };
        }

        static JsonObject P(string id, int start, int end, string text) => new() { ["id"] = id, ["start"] = start, ["end"] = end, ["text"] = text };

        static JsonObject Mention(string id, string asWritten, JsonObject reference) =>
            new() { ["id"] = id, ["asWritten"] = asWritten, ["confidence"] = "high", ["reference"] = reference };

        public JsonObject Quote0 => (JsonObject)((JsonArray)Claim["quotes"]!)[0]!;
        public JsonObject Mention0 => (JsonObject)((JsonArray)Claim["mentions"]!)[0]!;
        public JsonObject Run(bool claims = true, bool facts = true) => Verify.Run(Pages, claims ? Claims : null, facts ? Facts : null);
        public JsonObject Claim0(JsonObject report) => (JsonObject)((JsonArray)report["claims"]!)[0]!;

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal static void Refused(Action run, string pattern, string what)
    {
        try { run(); }
        catch (AuthorReadingRefusal e)
        {
            Assert.True(Regex.IsMatch(e.Message, pattern), $"{what}: refusal '{e.Message}' does not match /{pattern}/");
            return;
        }
        throw new AssertException($"{what}: no refusal (expected /{pattern}/)");
    }

    private static string S(JsonNode? n) => n?.GetValue<string>() ?? "";
    private static int Count(JsonNode? n) => ((JsonArray)n!).Count;

    [Test]
    public static void TrueQuotePreservesAiAttributionAndEmitsAdvisoryRule()
    {
        using var r = new Rig();
        var report = r.Run();
        Assert.Equal("read", S(report["readingStatus"]), "readingStatus");
        Assert.Equal(Verify.Label, S(report["label"]), "label");
        var rules = (JsonArray)report["rules"]!;
        Assert.Equal(1, rules.Count, "one rule");
        Assert.Equal("Beta.esp|Alpha.esp|advice", $"{S(rules[0]!["before"])}|{S(rules[0]!["after"])}|{S(rules[0]!["hardness"])}", "rule");
        Assert.True(r.Claim0(report)["quoteVerified"]!.GetValue<bool>(), "quoteVerified");
        Assert.Contains(S(r.Quote0["quote"]), S(rules[0]!["provenance"]!["note"]), "the quote is in the rule's note");
    }

    [Test]
    public static void OneChangedCharacterRefusesTheClaimByName()
    {
        using var r = new Rig();
        r.Quote0["quote"] = S(r.Quote0["quote"]).Replace("after", "AFTER");
        Refused(() => r.Run(), "claim 'load-order'.*not verbatim", "AFTER");
    }

    [Test]
    public static void WrongPassageRefusesEvenWhenQuoteExistsElsewhere()
    {
        using var r = new Rig();
        r.Quote0["passageId"] = "p000003";
        Refused(() => r.Run(), "claim 'load-order'.*passage", "wrong passage");
    }

    [Test]
    public static void OtherPageAndStaleTextHashAreRefused()
    {
        using var r = new Rig();
        r.Claim["pageId"] = 9002;
        Refused(() => r.Run(), "claim 'load-order'.*page", "other page");
        r.Claim["pageId"] = 9001;
        r.Claim["textSha256"] = new string('0', 64);
        Refused(() => r.Run(), "claim 'load-order'.*hash", "stale hash");
    }

    [Test]
    public static void Utf16OffsetIsRefusedWhileUnicodeCodePointOffsetPasses()
    {
        using var r = new Rig();
        r.Run();
        r.Quote0["start"] = r.Quote0["start"]!.GetValue<int>() + 1;
        r.Quote0["end"] = r.Quote0["end"]!.GetValue<int>() + 1;
        Refused(() => r.Run(), "not verbatim", "UTF-16 offsets");
    }

    [Test]
    public static void MultipleQuotesPreserveDistinctPassages()
    {
        using var r = new Rig();
        var p = (JsonObject)((JsonArray)r.Page["passages"]!)[2]!;
        ((JsonArray)r.Claim["quotes"]!).Add(new JsonObject { ["passageId"] = p["id"]!.DeepClone(), ["start"] = p["start"]!.DeepClone(), ["end"] = p["end"]!.DeepClone(), ["quote"] = p["text"]!.DeepClone() });
        r.Claim["condition"] = new JsonObject { ["text"] = "If Optional.esp is active", ["check"] = new JsonObject { ["kind"] = "plugin-active", ["plugin"] = "Optional.esp" } };
        var report = r.Run();
        Assert.Equal(2, Count(r.Claim0(report)["quotes"]), "two quotes kept");
        Assert.Equal("false", S(r.Claim0(report)["conditionResult"]!["state"]), "condition false");
        Assert.Equal(0, Count(report["rules"]), "no rule");
    }

    [Test]
    public static void UnknownInstallerConditionRemainsInReportWithoutRule()
    {
        using var r = new Rig();
        r.Claim["condition"] = new JsonObject { ["text"] = "Depends on the installer option", ["check"] = new JsonObject { ["kind"] = "unknown" } };
        var report = r.Run();
        Assert.Equal(0, Count(report["rules"]), "no rule");
        Assert.Equal("unknown", S(r.Claim0(report)["conditionResult"]!["state"]), "unknown");
        Assert.Equal("Depends on the installer option", S(r.Claim0(report)["conditionResult"]!["text"]), "the author's text kept");
    }

    [Test]
    public static void MissingProfileOrInactiveFilenameIsNotResolved()
    {
        using var r = new Rig();
        var report = r.Run(facts: false);
        Assert.Equal("cannot-be-resolved", S(r.Claim0(report)["resolution"]!["status"]), "no facts");
        Assert.Equal(0, Count(report["rules"]), "no rule without facts");
        r.Facts["activePlugins"] = new JsonArray(new JsonObject { ["name"] = "Alpha.esp" });
        report = r.Run();
        Assert.Equal("not-in-this-profile", S(r.Claim0(report)["resolution"]!["status"]), "Beta inactive");
        Assert.Equal(0, Count(report["rules"]), "no rule with Beta inactive");
    }

    [Test]
    public static void NexusMappingCannotChooseOneOfSeveralActivePlugins()
    {
        using var r = new Rig();
        r.Mention0["reference"] = new JsonObject { ["nexusId"] = 9001 };
        ((JsonArray)r.Facts["activePlugins"]!).Add(new JsonObject { ["name"] = "AlphaPatch.esp" });
        ((JsonArray)r.Facts["mods"]![0]!["activePlugins"]!).Add("AlphaPatch.esp");
        var report = r.Run();
        Assert.Equal(0, Count(report["rules"]), "no rule");
        Assert.Equal("cannot-be-resolved", S(r.Claim0(report)["resolution"]!["status"]), "status");
        Assert.Contains("several", S(r.Claim0(report)["resolution"]!["reason"]), "reason");
    }

    [Test]
    public static void IncompleteFactsNameTheWarningInsteadOfClaimingAbsence()
    {
        using var r = new Rig();
        r.Facts["complete"] = false;
        r.Facts["warnings"] = new JsonArray("metadata for enabled mod Beta is unavailable");
        var report = r.Run();
        var mention = r.Claim0(report)["resolution"]!["mentions"]![0]!;
        Assert.Equal("cannot-be-resolved", S(mention["status"]), "status");
        Assert.Contains("incomplete", S(mention["reason"]), "reason says incomplete");
        Assert.Contains("metadata for enabled mod Beta is unavailable", S(mention["reason"]), "reason carries the warning");
        Assert.False(S(mention["reason"]).Contains("not supplied"), "not 'not supplied'");
        Assert.Equal(0, Count(report["rules"]), "no rule");
    }

    [Test]
    public static void ChangedProfileFileAndNewPluginInvalidateFacts()
    {
        using var r = new Rig();
        var original = File.ReadAllBytes(r.Meta);
        File.WriteAllBytes(r.Meta, "changed"u8.ToArray());
        Refused(() => r.Run(), "profile input.*changed", "changed meta.ini");
        File.WriteAllBytes(r.Meta, original);
        File.WriteAllBytes(Path.Combine(r.Root, "New.esp"), "new plugin"u8.ToArray());
        Refused(() => r.Run(), "directory.*changed", "new plugin");
    }

    [Test]
    public static void DirectoryCurrentnessUsesTheExportedFilter()
    {
        using var r = new Rig();
        r.Facts["directoryFilter"] = new JsonObject { ["names"] = new JsonArray("meta.ini"), ["extensions"] = new JsonArray(".fixture") };
        File.WriteAllBytes(Path.Combine(r.Root, "Listed.fixture"), "listed"u8.ToArray());
        ((JsonArray)r.Facts["directories"]![0]!["files"]!).Add("Listed.fixture");
        r.Run();
        File.WriteAllBytes(Path.Combine(r.Root, "Added.fixture"), "added after preparation"u8.ToArray());
        Refused(() => r.Run(), "directory.*changed", "added file under the filter");
    }

    [Test]
    public static void ChangedSourceArchiveIsRefused()
    {
        using var r = new Rig();
        File.WriteAllBytes(r.Raw, "different saved page"u8.ToArray());
        Refused(() => r.Run(), "source archive changed", "changed archive");
    }

    [Test]
    public static void ClashKeepsSymptomAndRequiresThePageModInProfile()
    {
        // Deliberately arbitrary interpretation: the checker proves quotes and
        // profile facts, never whether this model interpretation is sensible.
        using var r = new Rig();
        r.Claim["kind"] = "clash";
        r.Claim["symptom"] = "The model records a blocked entrance.";
        r.Claim.Remove("order");
        var report = r.Run();
        Assert.Equal(0, Count(report["rules"]), "no rule from a clash");
        Assert.Equal("The model records a blocked entrance.", S(report["clashes"]![0]!["symptom"]), "symptom kept");
        r.Facts["mods"] = new JsonArray(r.Facts["mods"]![1]!.DeepClone());
        report = r.Run();
        Assert.Equal(0, Count(report["clashes"]), "no clash without the page's mod");
        Assert.Equal("not-in-this-profile", S(r.Claim0(report)["resolution"]!["status"]), "status");
    }

    [Test]
    public static void ExplicitUnresolvedReferencePreservesTheNamedClash()
    {
        using var r = new Rig();
        r.Claim["kind"] = "clash";
        r.Claim["symptom"] = "The model records a blocked entrance.";
        r.Claim["condition"] = new JsonObject { ["text"] = "Depends on the installer option", ["check"] = new JsonObject { ["kind"] = "unknown" } };
        r.Claim.Remove("order");
        const string reason = "The page names this mod but establishes no exact filename or confirmed Nexus id.";
        r.Mention0["reference"] = new JsonObject { ["unresolved"] = reason };
        var report = r.Run();
        var row = r.Claim0(report);
        Assert.Equal("The model records a blocked entrance.", S(row["symptom"]), "symptom");
        Assert.Equal("cannot-be-resolved", S(row["resolution"]!["status"]), "status");
        Assert.Equal(reason, S(row["resolution"]!["mentions"]![0]!["reason"]), "the model's reason kept");
        Assert.Equal("unknown", S(row["conditionResult"]!["state"]), "condition");
        Assert.Equal(0, Count(report["rules"]), "no rules");
        Assert.Equal(0, Count(report["clashes"]), "no clashes");
    }

    [Test]
    public static void NoPageAndNoReadingAreDifferentExplicitStates()
    {
        using var r = new Rig();
        var report = Verify.Run(r.Pages);
        Assert.Equal("available", S(report["pages"]![0]!["availability"]), "available");
        Assert.Equal("not-read", S(report["pages"]![0]!["reading"]), "not read");
        r.Pages["pages"] = new JsonArray(new JsonObject { ["pageId"] = 9001, ["status"] = "unavailable", ["reason"] = "No saved page supplied." });
        report = Verify.Run(r.Pages);
        Assert.Equal("unavailable", S(report["pages"]![0]!["availability"]), "unavailable");
        Assert.Equal("not-read", S(report["readingStatus"]), "not read");
        Assert.Equal(0, Count(report["rules"]), "no rules");
    }

    [Test]
    public static void MissingNeighbourReadingKeepsTheWholeReadingIncomplete()
    {
        using var r = new Rig();
        ((JsonArray)r.Pages["pages"]!).Add(new JsonObject { ["pageId"] = 9002, ["status"] = "unavailable", ["reason"] = "No neighbour page." });
        Assert.Equal("incomplete", S(r.Run()["readingStatus"]), "incomplete");
    }

    internal static (int Exit, string Out, string Err) AuthorCli(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var exit = Concord.Cli.Program.RunAuthor(args, o, e);
        return (exit, o.ToString(), e.ToString());
    }

    [Test]
    public static void CliRecordsReportAndRulesAndRefusesADifferentProfileHash()
    {
        using var r = new Rig();
        string pages = Path.Combine(r.Root, "pages.json"), facts = Path.Combine(r.Root, "facts.json"), claims = Path.Combine(r.Root, "claims.json");
        File.WriteAllText(pages, r.Pages.ToJsonString());
        File.WriteAllText(facts, r.Facts.ToJsonString());
        r.Claims["profileSha256"] = Verify.Digest(File.ReadAllBytes(facts));
        File.WriteAllText(claims, r.Claims.ToJsonString());
        var output = Path.Combine(r.Root, "verified");
        var (exit, stdout, stderr) = AuthorCli("verify", "--pages", pages, "--facts", facts, "--claims", claims, "--out", output);
        Assert.Equal(0, exit, "verify: " + stdout + stderr);
        Assert.Equal(Verify.Label, S(JsonNode.Parse(File.ReadAllBytes(Path.Combine(output, "report-9001.json")))!["label"]), "report label");
        Assert.Equal("advice", S(JsonNode.Parse(File.ReadAllBytes(Path.Combine(output, "rules-9001.json")))!["rules"]![0]!["hardness"]), "rule hardness");
        r.Claims["profileSha256"] = new string('0', 64);
        File.WriteAllText(claims, r.Claims.ToJsonString());
        var bad = Path.Combine(r.Root, "bad");
        (exit, _, stderr) = AuthorCli("verify", "--pages", pages, "--facts", facts, "--claims", claims, "--out", bad);
        Assert.Equal(2, exit, "a different profile hash is refused");
        Assert.Contains("profile-facts hash", stderr, "the refusal names the hash");
        Assert.False(Directory.Exists(bad), "nothing written");
    }

    [Test]
    public static void FullSavedPagesThroughRealPreparationAndVerifier()
    {
        using var r = new Rig();
        var instance = Path.Combine(r.Root, "instance");
        var profile = Path.Combine(instance, "profiles", "P");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(instance, "ModOrganizer.ini"), "[General]\nselected_profile=@ByteArray(P)\n");
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Alpha\n+Beta\n");
        File.WriteAllText(Path.Combine(profile, "loadorder.txt"), "Beta.esp\nAlpha.esp\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Beta.esp\n*Alpha.esp\n");
        foreach (var (name, mid) in new[] { ("Alpha", 9001), ("Beta", 9002) })
        {
            var folder = Path.Combine(instance, "mods", name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "meta.ini"), $"[General]\nmodid={mid}\n");
            File.WriteAllBytes(Path.Combine(folder, $"{name}.esp"), System.Text.Encoding.UTF8.GetBytes(name));
            File.WriteAllText(Path.Combine(r.Root, $"{mid}.json"), StewardPageTextTests.RawPage(mid, mid == 9001 ? r.Text : "A synthetic neighbour page.").ToJsonString());
        }
        var output = Path.Combine(r.Root, "prepared");
        var (exit, stdout, stderr) = AuthorCli("prepare", "--mod", "9001", "--page", Path.Combine(r.Root, "9001.json"), "--with", "9002",
            "--page", "9002=" + Path.Combine(r.Root, "9002.json"), "--instance", instance, "--profile", "P", "--game", Path.Combine(r.Root, "game"), "--out", output);
        Assert.Equal(0, exit, "prepare: " + stdout + stderr);
        var pages = JsonNode.Parse(File.ReadAllBytes(Path.Combine(output, "pages.json")))!;
        var text = S(pages["pages"]![0]!["text"]);
        const string quote = "Load Alpha.esp after Beta.esp.";
        var start = CpIndex(text, quote);
        var passage = ((JsonArray)pages["pages"]![0]!["passages"]!).First(p => p!["start"]!.GetValue<int>() <= start && start < p["end"]!.GetValue<int>())!;
        r.Claim["textSha256"] = pages["pages"]![0]!["textSha256"]!.DeepClone();
        r.Claim["quotes"] = new JsonArray(new JsonObject { ["passageId"] = passage["id"]!.DeepClone(), ["start"] = start, ["end"] = start + CpLength(quote), ["quote"] = quote });
        r.Claims["readings"] = new JsonArray(((JsonArray)pages["pages"]!).Select(p => (JsonNode)new JsonObject
            { ["pageId"] = p!["pageId"]!.DeepClone(), ["textSha256"] = p["textSha256"]!.DeepClone(), ["state"] = "read" }).ToArray());
        r.Claims["profileSha256"] = Verify.Digest(File.ReadAllBytes(Path.Combine(output, "profile-facts.json")));
        var claims = Path.Combine(r.Root, "whole-reading.json");
        File.WriteAllText(claims, r.Claims.ToJsonString());
        var checkedDir = Path.Combine(r.Root, "whole-verified");
        (exit, stdout, stderr) = AuthorCli("verify", "--pages", Path.Combine(output, "pages.json"), "--claims", claims,
            "--facts", Path.Combine(output, "profile-facts.json"), "--out", checkedDir);
        Assert.Equal(0, exit, "verify: " + stdout + stderr);
        var report = JsonNode.Parse(File.ReadAllBytes(Path.Combine(checkedDir, "report-9001.json")))!;
        Assert.Equal("read", S(report["readingStatus"]), "read");
        Assert.Equal("Beta.esp|Alpha.esp", S(report["rules"]![0]!["before"]) + "|" + S(report["rules"]![0]!["after"]), "the rule");
    }
}
