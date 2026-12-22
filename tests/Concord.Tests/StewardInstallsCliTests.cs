// Part of Concord. The command-line wiring of the installation history ported from SkySteward by A Piranha
// (Piranha91), https://github.com/Piranha91/SkySteward, at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
// Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
// Changes from the original: new tests of the concord installs commands (SkySteward's capture CLI is Python, companion-mo2).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Verify;

namespace Concord.Tests;

public static class StewardInstallsCliTests
{
    internal static void Capture(Sandbox s)
    {
        var records = Path.Combine(s.Ws, "installs");
        Directory.CreateDirectory(Path.Combine(records, "ledger"));
        File.WriteAllText(Path.Combine(records, "capture.json"), new JsonObject
            { ["schemaVersion"] = 1, ["kind"] = "mo2-capture-store", ["instance"] = s.Root, ["modsDirectory"] = Path.Combine(s.Root, "mods") }.ToJsonString());
        var choices = new JsonObject
        {
            ["status"] = "available",
            ["association"] = new JsonObject { ["status"] = "ric-save-written-during-installation", ["reason"] = "seen" },
            ["record"] = new JsonObject
            {
                ["provenance"] = "recorded-at-install",
                ["selected"] = new JsonArray(new JsonObject { ["step"] = "Main", ["group"] = "Pick", ["option"] = "Option A" }),
                ["unselected"] = new JsonArray(new JsonObject { ["step"] = "Main", ["group"] = "Pick", ["option"] = "Option B" }),
            },
        };
        var doc = new JsonObject
        {
            ["schemaVersion"] = 2, ["kind"] = "installations", ["instance"] = s.Root, ["modsDirectory"] = Path.Combine(s.Root, "mods"),
            ["installations"] = new JsonArray(new JsonObject
            {
                ["id"] = "mo2-1", ["mod"] = "Config Mod", ["operation"] = "install", ["previousEventId"] = null, ["priorStateUnknown"] = null,
                ["date"] = "2026-12-01", ["by"] = "user",
                ["archive"] = new JsonObject { ["file"] = "config.7z", ["sha256"] = new string('b', 64), ["version"] = null, ["versionUnknownReason"] = "asked",
                    ["nexus"] = new JsonObject { ["game"] = "skyrimspecialedition", ["modId"] = 9001, ["fileId"] = 101 } },
                ["choices"] = choices, ["capture"] = new JsonObject { ["installationEndedAt"] = "2026-12-01T10:04:00+00:00" },
            }),
        };
        var bytes = Encoding.UTF8.GetBytes(doc.ToJsonString());
        File.WriteAllBytes(Path.Combine(records, "ledger", "installations-000001.json"), bytes);
        File.WriteAllText(Path.Combine(records, "ledger", "LATEST.json"), new JsonObject
        {
            ["kind"] = "installation-ledger-pointer", ["ledger"] = "installations-000001.json", ["sequence"] = 1,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
        }.ToJsonString());
    }

    [Test]
    public static void Installs_show_choices_gaps_and_join_read_the_capture_folder()
    {
        using var s = new Sandbox();
        var (code, text) = s.Run("installs", "show");
        Assert.Equal(1, code, "no capture folder yet: " + text);
        Assert.Contains("Concord Capture", text, "it says how to get one");
        // C23 (review 22 Dec): the download holds no companion-mo2\README.md; the message says where Capture is
        Assert.Contains("not in this download yet; see companion-mo2 in Concord's GitHub repository", text, "where to get it");
        Assert.False(text.Contains("companion-mo2\\README.md"), "no file the download does not hold");
        Capture(s);
        var catalog = Path.Combine(s.Root, "catalog");
        Directory.CreateDirectory(Path.Combine(catalog, "pages", "9001"));
        File.WriteAllText(Path.Combine(catalog, "pages", "9001", "snapshot.json"),
            "{\"gameId\":1704,\"modId\":9001,\"readDate\":\"2026-12-02\",\"files\":[{\"fileId\":101,\"name\":\"Main\",\"version\":\"2.0\"}]}");
        (code, text) = s.Run("installs", "show", "--catalog", catalog);
        Assert.Equal(0, code, text);
        Assert.Contains("1 folder(s), 1 recorded archive application(s)", text, "summary");
        var md = File.ReadAllText(s.State("installs.md"));
        Assert.Contains("config.7z", md, "the archive");
        Assert.Contains("lists file 101 'Main' as version 2.0", md, "the catalogue names the version the ledger lacks");
        (code, text) = s.Run("installs", "choices", "config mod");
        Assert.Equal(0, code, text);
        Assert.Contains("selected: Main > Pick > Option A", text, "selected choice");
        Assert.Contains("not selected: Main > Pick > Option B", text, "unselected choice");
        (code, text) = s.Run("installs", "gaps");
        Assert.Equal(0, code, text);
        Assert.Contains("1 folder(s) with no recorded installation", text, "Dll Mod has no recorded installation");
        (code, text) = s.Run("installs", "join");
        Assert.Equal(0, code, text);
        Assert.Contains("1 entry added", text, "joined");
        Assert.Equal("installs:mo2-1", Ledger.Read(Ledger.FileFor(s.Ws)).Single().Ref, "the ledger entry names the event");
        (_, text) = s.Run("installs", "join");
        Assert.Contains("0 entries added", text, "a second join adds nothing");
        (code, text) = s.Run("installs", "nope");
        Assert.True(code != 0 && text.Contains("show | gaps | choices | join | import-ric"), "an unknown action lists the known ones: " + text);
    }

    [Test]
    public static void Installs_import_ric_writes_a_new_record_and_never_overwrites()
    {
        using var s = new Sandbox();
        var ric = Path.Combine(s.Root, "ric", "saves_v4", "Skyrim_Special_Edition");
        Directory.CreateDirectory(ric);
        File.WriteAllText(Path.Combine(ric, "Config Mod.json"),
            "{\"steps\":[{\"title\":\"Main\",\"groups\":[{\"title\":\"Pick\",\"choices\":[{\"text\":\"Option A\",\"isChecked\":true}]}]}]}");
        var output = Path.Combine(s.Root, "ric-out.json");
        var (code, text) = s.Run("installs", "import-ric", "--ric-dir", ric, "--out", output);
        Assert.Equal(0, code, text);
        Assert.Contains("1 imported", text, "summary");
        Assert.Equal("installer-choices", JsonNode.Parse(File.ReadAllText(output))!["kind"]!.GetValue<string>(), "the record");
        (code, text) = s.Run("installs", "import-ric", "--ric-dir", ric, "--out", output);
        Assert.True(code != 0 && text.Contains("already exists"), "never overwrites: " + text);
        (code, text) = s.Run("installs", "import-ric", "--ric-dir", ric);
        Assert.Equal(0, code, text);
        Assert.True(Directory.GetFiles(Path.Combine(s.Ws, "installs", "ric"), "ric-import-*.json").Length == 1, "the default output is in the workspace");
    }
}
