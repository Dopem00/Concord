using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Deps;
using Concord.Core.Mo2;
using Concord.Core.Update;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Nexus VR requirement equivalents, SkyrimVR meta.ini inclusion, and VR SKSE DLL update warnings.</summary>
public static class VrNexusAndUpdatesTests
{
    internal static byte[] Versioned(string version)
    {
        var b = File.ReadAllBytes(typeof(object).Assembly.Location);
        var key = Encoding.Unicode.GetBytes("FileVersion\0");
        var at = b.AsSpan().LastIndexOf(key) + key.Length;
        while (b[at] == 0) at += 2;
        var end = at;
        while (b[end] != 0) end += 2;
        Assert.True(end - at >= version.Length * 2, "room for version");
        Array.Clear(b, at, end - at);
        Encoding.Unicode.GetBytes(version).CopyTo(b, at);
        var fixedInfo = b.AsSpan().LastIndexOf(BitConverter.GetBytes(0xFEEF04BD));
        var v = version.Split('.').Select(uint.Parse).ToArray();
        BitConverter.GetBytes(v[0] << 16 | v[1]).CopyTo(b, fixedInfo + 8);
        BitConverter.GetBytes(v[2] << 16 | v[3]).CopyTo(b, fixedInfo + 12);
        return b;
    }

    private static void WithDirect(Func<string, string?> fake, Action body)
    {
        var prevDirect = NexusFacts.Direct;
        var prevGap = NexusFacts.DirectGap;
        var prevConcordDir = Concord.Core.Setup.ToolFinder.ConcordDirOverride;
        var vars = new[] { "USERPROFILE", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "CONCORD_HOUSECARL", "HOUSECARL_DATA_DIR", "CONCORD_OFFLINE" }
            .ToDictionary(v => v, Environment.GetEnvironmentVariable);
        var tmp = Directory.CreateTempSubdirectory("concord-vr-nexus-").FullName;
        try
        {
            foreach (var v in vars.Keys) Environment.SetEnvironmentVariable(v, v is "USERPROFILE" or "CLAUDE_CONFIG_DIR" or "CODEX_HOME" ? tmp : null);
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = tmp;
            Concord.Core.Setup.ToolFinder.Switch("housecarl", true);
            NexusFacts.Direct = fake;
            NexusFacts.DirectGap = TimeSpan.Zero;
            body();
        }
        finally
        {
            Concord.Core.Setup.ToolFinder.Switch("housecarl", false);
            Concord.Core.Setup.ToolFinder.ConcordDirOverride = prevConcordDir;
            foreach (var (k, v) in vars) Environment.SetEnvironmentVariable(k, v);
            NexusFacts.Direct = prevDirect;
            NexusFacts.DirectGap = prevGap;
            try { Directory.Delete(tmp, true); } catch (IOException) { }
        }
    }

    [Test]
    public static void Nexus_on_VR_includes_SkyrimVR_meta_detects_Root_SKSEVR_and_matches_VR_equivalents()
    {
        var mods = new Dictionary<string, string>
        {
            ["mods/VR Boot/Root/sksevr_loader.exe"] = "x",
            ["mods/VR AddrLib/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=58101\nversion=0.324.0\n",
            ["mods/Engine Fixes VR/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=62089\nversion=1.26.0\n",
            ["mods/SPID VR/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=59121\nversion=7.3.0\n",
            ["mods/BOS VR/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=61734\nversion=3.4.1\n",
            ["mods/Poached Bugs VR/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=107053\nversion=0.7.1\n",
            ["mods/SkyUI (GitHub VR)/SkyUI_SE.esp"] = "x",
            ["mods/VR Consumer/meta.ini"] = "[General]\ngameName=SkyrimVR\nmodid=7001\nversion=1.0.0\n",
        };
        using var sb = new Sandbox(mods);
        var game = Path.Combine(sb.Root, "game");
        File.WriteAllText(Path.Combine(sb.Root, "ModOrganizer.ini"),
            $"[General]\ngameName=Skyrim VR\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllBytes(Path.Combine(game, "SkyrimVR.exe"), Versioned("1.4.15.0"));

        WithDirect(q =>
        {
            var data = new JsonObject();
            if (q.Contains("m7001"))
                data["m7001"] = JsonNode.Parse("""
                {
                  "modId": 7001, "name": "VR Consumer", "version": "1.0.0", "status": "published", "updatedAt": "2026-01-01T00:00:00Z",
                  "modRequirements": { "nexusRequirements": { "nodes": [
                    { "modId": "32444", "modName": "Address Library for SKSE Plugins", "notes": "", "externalRequirement": false },
                    { "modId": "30379", "modName": "Skyrim Script Extender (SKSE64)", "notes": "", "externalRequirement": false },
                    { "modId": "12604", "modName": "SkyUI", "notes": "", "externalRequirement": false },
                    { "modId": "17230", "modName": "SSE Engine Fixes (skse64 plugin)", "notes": "", "externalRequirement": false },
                    { "modId": "36869", "modName": "Spell Perk Item Distributor (SPID)", "notes": "", "externalRequirement": false },
                    { "modId": "60805", "modName": "Base Object Swapper", "notes": "", "externalRequirement": false },
                    { "modId": "43532", "modName": "Scrambled Bugs", "notes": "", "externalRequirement": false },
                    { "modId": "0", "modName": "SKSE64", "notes": "", "externalRequirement": true },
                    { "modId": "0", "modName": "SkyUI-VR", "notes": "", "externalRequirement": true },
                    { "modId": "9001", "modName": "Flat Only Helper", "notes": "For Skyrim Special Edition", "externalRequirement": false },
                    { "modId": "9002", "modName": "VR Only Helper", "notes": "Required for VR", "externalRequirement": false }
                  ] } }
                }
                """);
            foreach (var id in new[] { "58101", "62089", "59121", "61734", "107053", "91535" })
                if (q.Contains("m" + id))
                    data["m" + id] = JsonNode.Parse("{\"modId\":" + id + ",\"name\":\"Mod " + id + "\",\"version\":\"1.0\",\"status\":\"published\",\"updatedAt\":\"2026-01-01T00:00:00Z\",\"modRequirements\":{\"nexusRequirements\":{\"nodes\":[]}}}");
            return new JsonObject { ["data"] = data }.ToJsonString();
        }, () =>
        {
            var (code, text) = sb.Run("nexus", "--refresh");
            Assert.Equal(0, code, "nexus runs: " + text);
            var report = Json.Read<NexusReport>(sb.State("nexus.json"))!;
            var consumer = report.Mods.FirstOrDefault(m => m.Mod == "VR Consumer");
            Assert.NotNull(consumer, "mod with gameName=SkyrimVR must be included in Nexus report");

            var missingRequired = consumer!.Requirements.Where(r => r.Kind == "required" && r.InstalledAs == null).Select(r => r.ModId).ToList();
            Assert.Equal("9002", string.Join(",", missingRequired),
                "only genuine missing VR requirement (9002) should be flagged; got: " +
                string.Join(", ", consumer.Requirements.Select(r => $"{r.ModId}:{r.Name}[{r.Kind}->{r.InstalledAs ?? "MISSING"}]")));

            var missingOffsite = consumer.Requirements.Where(r => r.Kind == "offsite" && r.InstalledAs == null).ToList();
            Assert.Equal(0, missingOffsite.Count, "off-site SKSE64 must be satisfied by Root Builder SKSEVR");

            var flatOnly = consumer.Requirements.Single(r => r.ModId == "9001");
            Assert.Equal("leftout", flatOnly.Kind, "SE-only requirement note should be leftout on VR");
        });
    }

    [Test]
    public static void UpdatePlan_on_VR_includes_SkyrimVR_meta_catches_AE_1_7_and_warns_on_flat_DLL_updates()
    {
        var mods = new Dictionary<string, string>
        {
            ["mods/Flat Dll Mod/meta.ini"] = "[General]\ngameName=SkyrimVR\nmodid=8001\nversion=1.0.0\n[installedFiles]\nsize=1\n1\\fileid=100\n",
            ["mods/Flat Dll Mod/SKSE/Plugins/FlatDll.dll"] = "x",
            ["mods/VR Native Mod/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=8002\nversion=1.0.0\n[installedFiles]\nsize=1\n1\\fileid=200\n",
            ["mods/VR Native Mod/SKSE/Plugins/VrMod.dll"] = "x",
            ["mods/Mesh Only Mod/meta.ini"] = "[General]\ngameName=SkyrimSE\nmodid=8003\nversion=1.0.0\n[installedFiles]\nsize=1\n1\\fileid=300\n",
            ["mods/Mesh Only Mod/meshes/a.nif"] = "x",
        };
        using var sb = new Sandbox(mods);
        var game = Path.Combine(sb.Root, "game");
        File.WriteAllText(Path.Combine(sb.Root, "ModOrganizer.ini"),
            $"[General]\ngameName=Skyrim VR\ngamePath={game.Replace('\\', '/')}\nselected_profile=Test\n");
        File.WriteAllBytes(Path.Combine(game, "SkyrimVR.exe"), Versioned("1.4.15.0"));

        // Verify Installed() includes gameName=SkyrimVR
        var installed = UpdatePlan.Installed(["Flat Dll Mod"], Path.Combine(sb.Root, "mods"));
        Assert.Equal(1, installed.Count, "UpdatePlan.Installed must accept gameName=SkyrimVR");

        // Verify changelog "AE 1.7 Support" sets the runtime risk flag
        var ae17 = new PlanRow
        {
            Folder = "Some NG Mod", ModId = "8004", Installed = "4.1.1", Verdict = "OUTDATED",
            Successor = new Concord.Core.Update.LiveFile(401, "Some NG Mod", "4.2.1", "MAIN", 2000, 0, ["AE 1.7 Support"]),
            Changelog = "4.2.1: AE 1.7 Support",
        };
        UpdatePlan.Tier(ae17, [], hasDll: true);
        Assert.True(ae17.ChangelogFlags.Contains("runtime"), "changelog naming 'AE 1.7' must trigger runtime flag");
        Assert.Equal("2", ae17.Tier, "runtime flag bumps tier to 2");

        // Seed offline updates cache (Json.Options uses snake_case) and run concord updates plan --offline on the VR workspace
        var cache = new JsonObject
        {
            ["taken"] = "2026-12-27T00:00:00",
            ["pages"] = new JsonObject
            {
                ["8001"] = JsonNode.Parse("""{"mod_id":"8001","name":"Flat Dll Mod","version":"1.1.0","status":"published","files":[{"file_id":100,"name":"Flat Dll Mod","version":"1.0.0","category":"OLD_VERSION","date":1000},{"file_id":101,"name":"Flat Dll Mod","version":"1.1.0","category":"MAIN","date":2000,"changelog":["Bug fix"]}]}"""),
                ["8002"] = JsonNode.Parse("""{"mod_id":"8002","name":"VR Native Mod","version":"1.1.0","status":"published","files":[{"file_id":200,"name":"VR Native Mod","version":"1.0.0","category":"OLD_VERSION","date":1000},{"file_id":201,"name":"VR Native Mod","version":"1.1.0","category":"MAIN","date":2000,"changelog":["VR fix"]}]}"""),
                ["8003"] = JsonNode.Parse("""{"mod_id":"8003","name":"Mesh Only Mod","version":"1.1.0","status":"published","files":[{"file_id":300,"name":"Mesh Only Mod","version":"1.0.0","category":"OLD_VERSION","date":1000},{"file_id":301,"name":"Mesh Only Mod","version":"1.1.0","category":"MAIN","date":2000,"changelog":["Mesh tweak"]}]}"""),
            },
            ["changelogs"] = new JsonArray("8001", "8002", "8003"),
        };
        Directory.CreateDirectory(Path.Combine(sb.Ws, "cache"));
        File.WriteAllText(Path.Combine(sb.Ws, "cache", "updates-nexus.json"), cache.ToJsonString());

        var (code, text) = sb.Run("updates", "plan", "--offline");
        Assert.Equal(0, code, "updates plan runs: " + text);
        var plan = Json.Read<UpdatePlanReport>(sb.State("updates-plan.json"))!;
        var flatRow = plan.Rows.Single(r => r.Folder == "Flat Dll Mod");
        var vrRow = plan.Rows.Single(r => r.Folder == "VR Native Mod");
        var meshRow = plan.Rows.Single(r => r.Folder == "Mesh Only Mod");

        Assert.Equal("2", flatRow.Tier, "flat-game SKSE DLL update on VR must be Tier 2 (never Tier 1 safe, never auto-held H)");
        Assert.True(flatRow.Why.Any(w => w.Contains("1.4.15") || w.Contains("VR")), "explains VR 1.4.15 risk: " + string.Join("; ", flatRow.Why));
        Assert.Equal("1", vrRow.Tier, "VR-specific SKSE DLL mod stays Tier 1 when no other risk words");
        Assert.Equal("1", meshRow.Tier, "non-DLL mesh mod stays Tier 1");
    }
}
