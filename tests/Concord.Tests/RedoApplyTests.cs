using System.Text;
using System.Text.Json.Nodes;
using Concord.Core.Update;
using Concord.Core.Verify;

namespace Concord.Tests;

/// <summary>redo apply (lane w021-redo, DESIGN §51 writing half item 1): the hand edits an update lost, written again from
/// their redo records. Fixture mods whose files an "update" put back to stock; houseCARL is a stand-in that writes a real
/// GLOB plugin, so the read-back reads real bytes.</summary>
public static class RedoApplyTests
{
    private const string Ini = "mods/Some Mod/SKSE/Plugins/some.ini";
    private const string JsonFile = "mods/Json Mod/SKSE/Plugins/cfg.json";
    private const string Yaml = "mods/Yaml Mod/config/settings.yaml";
    private const string Toml = "mods/Toml Mod/SKSE/Plugins/opts.toml";

    /// <summary>Edits a sandbox file the way a user would, records it, then an "update" puts the stock file back.</summary>
    private static void EditRecordUpdate(Sandbox sb, string rel, string edited, params string[] add)
    {
        var file = Path.Combine(sb.Root, rel);
        var stock = file + ".stock";
        File.Copy(file, stock, true);
        File.WriteAllText(file, edited);
        var parts = rel.Split('/');
        var (code, text) = sb.Run(["redo", "add", "--mod", parts[1], "--file", string.Join("/", parts.Skip(2)), "--stock", stock, .. add]);
        Assert.Equal(0, code, "add: " + text);
        File.Copy(stock, file, true);
        File.Delete(stock);
    }

    private static T WithRunning<T>(Func<T> f, HashSet<string>? running = null)
    {
        var keep = Concord.Cli.Program.RunningNow;
        Concord.Cli.Program.RunningNow = () => running ?? [];
        try { return f(); }
        finally { Concord.Cli.Program.RunningNow = keep; }
    }

    private static RedoFile Store(Sandbox sb) => RedoRecords.Load(RedoRecords.FileFor(Path.Combine(sb.Ws, "decisions")));

    [Test]
    public static void Change_text_is_parsed_only_when_it_is_one_key_and_value()
    {
        Assert.Equal("bFeature=1", Show(RedoApply.ParseChange("bFeature=0 -> 1")), "old -> new");
        Assert.Equal("General.fChance=50", Show(RedoApply.ParseChange("[General] fChance = 50")), "a section in brackets");
        Assert.Equal("a.b[0].c=true", Show(RedoApply.ParseChange("a.b[0].c: false -> true")), "a JSON path with a colon");
        Assert.Equal("glob:MyGlobal=5", Show(RedoApply.ParseChange("GLOB MyGlobal = 5")), "a global");
        Assert.Equal("null", Show(RedoApply.ParseChange("turned the spawn chance up because bandits were too rare")), "free text");
        Assert.Equal("null", Show(RedoApply.ParseChange("x = 1\ny = 2")), "two lines");
        Assert.Equal("null", Show(RedoApply.ParseChange("x = 1 -> 2 -> 3")), "two arrows");
        var sets = RedoApply.ParseSets("a.b=1; GMST fJumpHeightMin=120");
        Assert.Equal("a.b=1 gmst:fJumpHeightMin=120", string.Join(" ", sets.Select(Show)), "--set");
    }

    [Test]
    public static void Mcp_apply_previews_unless_asked_and_asks_the_user_before_a_write()
    {
        var tool = Concord.Cli.McpServer.Tools.First(t => t.Name == "concord_redo");
        string Args(string json) => string.Join(" ", tool.Args((JsonObject)JsonNode.Parse(json)!).SkipWhile(x => x != "redo"));
        Assert.Equal("redo apply Some Mod --dry-run", Args("{\"action\":\"apply\",\"mods\":[\"Some Mod\"]}"), "a preview by default");
        Assert.Equal("redo apply --yes", Args("{\"action\":\"apply\",\"apply\":true}"), "apply=true writes");
        Assert.Equal("redo undo 20261222-1 --yes", Args("{\"action\":\"undo\",\"id\":\"20261222-1\",\"apply\":true}"), "undo");
        Assert.Contains("--set a.b=1", Args("{\"action\":\"add\",\"mod\":\"M\",\"file\":\"f.json\",\"change\":\"c\",\"set\":\"a.b=1\"}"), "add --set");
        Assert.Null(Concord.Cli.McpServer.OutsideWrite("redo", new JsonObject { ["action"] = "apply" }), "a preview needs no yes");
        Assert.Contains("WRITE the lost hand edits", Concord.Cli.McpServer.OutsideWrite("redo", new JsonObject { ["action"] = "apply", ["apply"] = true }) ?? "", "the write asks");
        Assert.Contains("UNDO the redo apply", Concord.Cli.McpServer.OutsideWrite("redo", new JsonObject { ["action"] = "undo", ["id"] = "x", ["apply"] = true }) ?? "", "the undo asks");
    }

    private static string Show(RedoSet? s) => s == null ? "null" : (s.Kind == "key" ? "" : s.Kind + ":") + s.Key + "=" + s.Value;

    [Test]
    public static void Diff_shows_the_changed_lines_with_context()
    {
        var d = RedoApply.Diff("a\nb\nc\nd\ne\nf\ng\nh\n", "a\nb\nc\nD\ne\nf\ng\nh\n");
        Assert.Equal("  b|  c|- d|+ D|  e|  f", string.Join("|", d), "one hunk, two lines around it");
    }

    [Test]
    public static void Ini_edit_lost_to_an_update_is_previewed_written_read_back_and_undone()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\n; the feature\nbFeature=0\nfChance=25.0\n" });
        var file = Path.Combine(sb.Root, Ini);
        EditRecordUpdate(sb, Ini, "[General]\n; the feature\nbFeature=1\nfChance=25.0\n", "--change", "bFeature=0 -> 1", "--why", "the list needs it");
        Assert.Contains("LOST", sb.Run("redo", "check").Text, "the update undid it");
        var stockSha = RedoRecords.Sha256(file);

        WithRunning(() =>
        {
            var (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(1, code, "no preview yet: " + text);
            Assert.Contains("no preview yet", text, "says so");

            (code, text) = sb.Run("redo", "apply", "--dry-run");
            Assert.Equal(0, code, "preview: " + text);
            Assert.Contains("Preview: nothing has changed yet", text, "a preview");
            Assert.Contains("- bFeature=0", text, "the old line");
            Assert.Contains("+ bFeature=1", text, "the new line");
            Assert.Equal(stockSha, RedoRecords.Sha256(file), "a preview writes nothing");
            Assert.True(File.Exists(sb.State("redo-apply.md")) && File.Exists(sb.State("redo-apply.json")), "the preview's files");

            (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(0, code, "written: " + text);
            Assert.Contains("1 file(s) written and read back", text, "read back");
            Assert.Equal("[General]\n; the feature\nbFeature=1\nfChance=25.0\n", File.ReadAllText(file), "only the key changed, the comment kept");
            var e = Store(sb).Edits.Single();
            Assert.Equal(RedoRecords.Sha256(file), e.Sha256, "the record's sha256 is the file now");
            Assert.Equal(stockSha, e.StockSha256, "stock = the file the update left");
            Assert.Equal("General.bFeature", e.Sets!.Single().Key, "the set kept exactly, with its section");
            Assert.Contains("1 applied", sb.Run("redo", "check").Text, "applied again");
            var ledger = Ledger.Read(Ledger.FileFor(sb.Ws));
            Assert.Equal("setting", ledger.Single().Kind, "ledger kind setting");
            Assert.Equal(stockSha, ledger.Single().Files.Single().Old, "the old sha256 in the ledger");
            Assert.True(ledger.Single().Backup is { } b && File.Exists(b), "the backup is kept");

            var id = System.Text.RegularExpressions.Regex.Match(text, @"redo undo (\S+) --yes").Groups[1].Value;
            Assert.True(id.Length > 0, "the undo id: " + text);
            Assert.Contains(id, sb.Run("redo", "undo").Text, "listed");
            (code, text) = sb.Run("redo", "undo", id);
            Assert.Contains("Preview", text, "undo previews first");
            (code, text) = sb.Run("redo", "undo", id, "--yes");
            Assert.Equal(0, code, "undone: " + text);
            Assert.Equal(stockSha, RedoRecords.Sha256(file), "the file as the update left it");
            Assert.Contains("LOST", sb.Run("redo", "check").Text, "the record as it was");
            Assert.Equal("setting revert", string.Join(" ", Ledger.Read(Ledger.FileFor(sb.Ws)).Select(x => x.Kind)), "both in the ledger");
            Assert.Equal(1, sb.Run("redo", "undo", id, "--yes").Code, "an undo once only");
            return 0;
        });
    }

    [Test]
    public static void Two_records_on_one_file_are_written_in_turn_and_undone_in_turn()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\nfChance=25.0\n" });
        var file = Path.Combine(sb.Root, Ini);
        var stock = File.ReadAllText(file);
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=1\nfChance=25.0\n", "--change", "bFeature=1");
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=0\nfChance=50\n", "--change", "fChance = 50");
        WithRunning(() =>
        {
            Assert.Equal(0, sb.Run("redo", "apply").Code, "preview");
            var (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(0, code, "both written: " + text);
            Assert.Equal("[General]\nbFeature=1\nfChance=50\n", File.ReadAllText(file), "both values");
            Assert.Contains("2 applied", sb.Run("redo", "check").Text, "both applied");
            var id = System.Text.RegularExpressions.Regex.Match(text, @"redo undo (\S+) --yes").Groups[1].Value;
            (code, text) = sb.Run("redo", "undo", id, "--yes");
            Assert.Equal(0, code, "undone: " + text);
            Assert.Equal(stock, File.ReadAllText(file), "the file as the update left it");
            return 0;
        });
    }

    [Test]
    public static void Json_yaml_and_toml_paths_are_written_from_their_sets()
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            [JsonFile] = "{\n  \"spawn\": { \"chance\": 10, \"max\": 3 },\n  \"name\": \"x\"\n}\n",
            [Yaml] = "# settings\nmemory:\n  enabled: false\n  size: 20\n",
            [Toml] = "[combat]\nstagger = 1.0\n",
        });
        EditRecordUpdate(sb, JsonFile, "{\n  \"spawn\": { \"chance\": 40, \"max\": 3 },\n  \"name\": \"x\"\n}\n", "--change", "spawn chance up", "--set", "spawn.chance=40");
        EditRecordUpdate(sb, Yaml, "# settings\nmemory:\n  enabled: true\n  size: 20\n", "--change", "memory on", "--set", "memory.enabled=true");
        EditRecordUpdate(sb, Toml, "[combat]\nstagger = 2.5\n", "--change", "stagger = 2.5");
        Assert.Equal(1, sb.Run("redo", "add", "--mod", "Json Mod", "--file", "SKSE/Plugins/cfg.json", "--change", "c", "--set", "spawn.chance=99").Code,
            "--set must match the edited file");
        WithRunning(() =>
        {
            var (code, text) = sb.Run("redo", "apply");
            Assert.Equal(0, code, "preview: " + text);
            Assert.Contains("3 file(s) to write", text, "all three: " + text);
            (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(0, code, "written: " + text);
            return 0;
        });
        Assert.Contains("\"chance\": 40", File.ReadAllText(Path.Combine(sb.Root, JsonFile)), "the JSON path");
        Assert.Equal("# settings\nmemory:\n  enabled: true\n  size: 20\n", File.ReadAllText(Path.Combine(sb.Root, Yaml)), "the YAML path, comment kept");
        Assert.Equal("[combat]\nstagger = 2.5\n", File.ReadAllText(Path.Combine(sb.Root, Toml)), "the TOML key from the change text");
        Assert.Contains("3 applied", sb.Run("redo", "check").Text, "all applied again");
        Assert.Equal(3, Ledger.Read(Ledger.FileFor(sb.Ws)).Count(x => x.Kind == "setting"), "one ledger entry per file");
    }

    [Test]
    public static void Free_text_stays_a_manual_step_and_a_changed_plan_is_refused()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\nfChance=25.0\n" });
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=1\nfChance=25.0\n", "--change", "turned the feature on because the quest needs it");
        WithRunning(() =>
        {
            var (code, text) = sb.Run("redo", "apply", "--json");
            Assert.Equal(0, code, "preview: " + text);
            var plan = JsonNode.Parse(text)!["plan"]!;
            Assert.Equal("manual", plan["items"]![0]!["action"]!.GetValue<string>(), "free text is listed, not guessed");
            (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(1, code, "nothing to write: " + text);
            Assert.Contains("nothing to write", text, "says so");
            return 0;
        });

        using var sb2 = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\nfChance=25.0\n" });
        EditRecordUpdate(sb2, Ini, "[General]\nbFeature=1\nfChance=25.0\n", "--change", "bFeature=1");
        WithRunning(() =>
        {
            Assert.Equal(0, sb2.Run("redo", "apply").Code, "preview");
            File.WriteAllText(Path.Combine(sb2.Root, Ini), "[General]\nbFeature=0\nfChance=30.0\n");
            var (code, text) = sb2.Run("redo", "apply", "--yes");
            Assert.Equal(1, code, "the file changed since the preview: " + text);
            Assert.Contains("not the one previewed", text, "says so");
            Assert.Equal("[General]\nbFeature=0\nfChance=30.0\n", File.ReadAllText(Path.Combine(sb2.Root, Ini)), "nothing written");
            (code, text) = sb2.Run("redo", "apply", "--yes");
            Assert.Equal(0, code, "the new preview, accepted: " + text);
            Assert.Equal("[General]\nbFeature=1\nfChance=30.0\n", File.ReadAllText(Path.Combine(sb2.Root, Ini)), "written onto the new version");
            Assert.Equal(RedoRecords.Sha256(Path.Combine(sb2.Root, Ini)), Store(sb2).Edits.Single().Sha256, "the record follows the new version");
            return 0;
        });
    }

    [Test]
    public static void Refused_beside_MO2_and_where_the_overwrite_folder_wins()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\n" });
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=1\n", "--change", "bFeature=1");
        var file = Path.Combine(sb.Root, Ini);
        var before = File.ReadAllText(file);
        WithRunning(() =>
        {
            Assert.Equal(0, sb.Run("redo", "apply").Code, "a preview runs beside MO2");
            var (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(1, code, "refused: " + text);
            Assert.Contains("ModOrganizer is running", text, "says why");
            return 0;
        }, new HashSet<string> { "ModOrganizer" });
        Assert.Equal(before, File.ReadAllText(file), "nothing written beside MO2");

        sb.Write("overwrite/SKSE/Plugins/some.ini", "[General]\nbFeature=0\n");
        Assert.Equal(0, sb.Run("inventory").Code, "the overwrite copy seen");
        WithRunning(() =>
        {
            var (code, text) = sb.Run("redo", "apply");
            Assert.Equal(0, code, "preview: " + text);
            Assert.Contains("overwrite folder", text, "the overwrite copy wins: " + text);
            Assert.Equal(1, sb.Run("redo", "apply", "--yes").Code, "nothing to write");
            (code, text) = sb.Run("redo", "apply", "--overwrite");
            Assert.Contains("+ bFeature=1", text, "--overwrite asks for it: " + text);
            Assert.Equal(0, sb.Run("redo", "apply", "--overwrite", "--yes").Code, "written when asked");
            return 0;
        });
        Assert.Equal("[General]\nbFeature=1\n", File.ReadAllText(file), "the mod's file");
    }

    // ---- GLOB / GMST into a new patch plugin ----

    private static byte[] Sub(string type, byte[] data) => [.. Encoding.ASCII.GetBytes(type), .. BitConverter.GetBytes((ushort)data.Length), .. data];

    private static byte[] Rec(string type, uint formId, byte[] data) =>
        [.. Encoding.ASCII.GetBytes(type), .. BitConverter.GetBytes((uint)data.Length), .. BitConverter.GetBytes(0u), .. BitConverter.GetBytes(formId), .. new byte[8], .. data];

    /// <summary>A plugin with one master (Skyrim.esm) and GLOB records: EditorID -> (form id, value).</summary>
    internal static byte[] GlobPlugin(params (string Edid, uint FormId, float Value)[] globs)
    {
        var hedr = Sub("HEDR", [.. BitConverter.GetBytes(1.7f), .. BitConverter.GetBytes(globs.Length), .. BitConverter.GetBytes(0x800u)]);
        var tes4 = Rec("TES4", 0, [.. hedr, .. Sub("MAST", Encoding.ASCII.GetBytes("Skyrim.esm\0")), .. Sub("DATA", new byte[8])]);
        var recs = globs.SelectMany(g => Rec("GLOB", g.FormId, [.. Sub("EDID", Encoding.ASCII.GetBytes(g.Edid + "\0")), .. Sub("FNAM", [(byte)'f']), .. Sub("FLTV", BitConverter.GetBytes(g.Value))])).ToArray();
        var grup = (byte[])[.. Encoding.ASCII.GetBytes("GRUP"), .. BitConverter.GetBytes((uint)(24 + recs.Length)), .. Encoding.ASCII.GetBytes("GLOB"), .. BitConverter.GetBytes(0u), .. new byte[8], .. recs];
        return [.. tes4, .. grup];
    }

    [Test]
    public static void A_global_lost_to_an_update_goes_into_a_new_patch_plugin_never_in_place()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Glob Mod/readme.txt"] = "x" });
        var esp = Path.Combine(sb.Root, "mods", "Glob Mod", "GlobMod.esp");
        File.WriteAllBytes(esp, GlobPlugin(("GMSpawnRate", 0x01000801, 1f), ("GMOther", 0x01000802, 3f)));
        var stock = esp + ".stock";
        File.Copy(esp, stock);
        File.WriteAllBytes(esp, GlobPlugin(("GMSpawnRate", 0x01000801, 5f), ("GMOther", 0x01000802, 3f)));
        var (code, text) = sb.Run("redo", "add", "--mod", "Glob Mod", "--file", "GlobMod.esp", "--change", "spawn rate up in xEdit", "--set", "GMSpawnRate=5", "--stock", stock);
        Assert.Equal(0, code, "add with --set: " + text);
        Assert.Equal("glob", Store(sb).Edits.Single().Sets!.Single().Kind, "the kind read from the plugin");
        Assert.Equal(1, sb.Run("redo", "add", "--mod", "Glob Mod", "--file", "GlobMod.esp", "--change", "c", "--set", "GMSpawnRate=7", "--id", "r9").Code, "a value the plugin does not hold");
        File.Copy(stock, esp, true);
        var stockSha = RedoRecords.Sha256(esp);

        var mods = Path.Combine(sb.Root, "mods");
        var calls = new List<(bool Dry, string Ops)>();
        var keep = Concord.Cli.Program.RedoHouseCarl;
        try
        {
            Concord.Cli.Program.RedoHouseCarl = (patch, ops, dry) =>
            {
                calls.Add((dry, ops.ToJsonString()));
                if (dry) return "{\"dry_run\":true}";
                var dir = Path.Combine(mods, "houseCARL - " + patch);
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, patch + ".esp"), GlobPlugin(("GMSpawnRate", 0x01000801, float.Parse(ops[0]!["value"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture))));
                return "{}";
            };
            WithRunning(() =>
            {
                (code, text) = sb.Run("redo", "apply");
                Assert.Equal(0, code, "preview: " + text);
                Assert.Contains("GLOB GMSpawnRate (000801:GlobMod.esp): 1 -> 5", text, "the value and houseCARL's form id");
                Assert.Contains("into a new patch plugin", text, "never in place");
                Assert.True(calls.Single().Dry, "houseCARL's dry run in the preview");
                Assert.Contains("\"field_path\":\"Data\"", calls[0].Ops, "the Data field");
                (code, text) = sb.Run("redo", "apply", "--yes");
                Assert.Equal(0, code, "written: " + text);
                Assert.Contains("Concord Redo.esp", text, "the patch named");
                return 0;
            });
        }
        finally { Concord.Cli.Program.RedoHouseCarl = keep; }
        Assert.Equal(stockSha, RedoRecords.Sha256(esp), "the mod's own plugin is untouched");
        var e = Store(sb).Edits.Single();
        Assert.True(e.Patch != null && File.Exists(e.Patch), "the record holds the patch");
        Assert.Contains("1 applied", sb.Run("redo", "check").Text, "applied through the patch");
        Assert.Equal("patch", Ledger.Read(Ledger.FileFor(sb.Ws)).Single().Kind, "ledger kind patch");

        var id = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(sb.Ws, "state", "redo-changes")).Single());
        WithRunning(() => { Assert.Equal(0, sb.Run("redo", "undo", id, "--yes").Code, "undone"); return 0; });
        Assert.False(Directory.Exists(Path.Combine(mods, "houseCARL - Concord Redo")), "the patch folder out of MO2's mods");
        Assert.Contains("LOST", sb.Run("redo", "check").Text, "the record as it was");
    }

    /// <summary>Review 22 Dec, C: the patch folder is on record before houseCARL writes it.</summary>
    [Test]
    public static void A_patch_stopped_at_any_point_is_known_and_undone()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Glob Mod/readme.txt"] = "x" });
        var esp = Path.Combine(sb.Root, "mods", "Glob Mod", "GlobMod.esp");
        var stock = esp + ".stock";
        File.WriteAllBytes(stock, GlobPlugin(("GMSpawnRate", 0x01000801, 1f)));
        File.WriteAllBytes(esp, GlobPlugin(("GMSpawnRate", 0x01000801, 5f)));
        Assert.Equal(0, sb.Run("redo", "add", "--mod", "Glob Mod", "--file", "GlobMod.esp", "--change", "spawn rate up", "--set", "GMSpawnRate=5", "--stock", stock).Code, "added");
        File.Copy(stock, esp, true);
        var folder = Path.Combine(sb.Root, "mods", "houseCARL - Concord Redo");
        var state = Path.Combine(sb.Ws, "state");
        var keep = Concord.Cli.Program.RedoHouseCarl;
        try
        {
            Concord.Cli.Program.RedoHouseCarl = (patch, ops, dry) =>
            {
                if (dry) return "{\"dry_run\":true}";
                Concord.Core.Util.AtomicFile.Write(Path.Combine(folder, patch + ".esp"), fs => fs.Write(GlobPlugin(("GMSpawnRate", 0x01000801, 5f))));
                return "{}";
            };
            var said = 0;
            WithRunning(() =>
            {
                Assert.Equal(0, sb.Run("redo", "apply").Code, "preview");
                Stops.Each(sb.Root, () => { var (c, t) = sb.Run("redo", "apply", "--yes"); Assert.Equal(0, c, "written: " + t); }, i =>
                {
                    if (!Directory.Exists(folder))
                    {
                        var (again, how) = sb.Run("redo", "apply", "--yes");
                        Assert.Equal(0, again, $"made again after stop {i}: {how}");
                        Assert.True(RedoApply.Changes(state).All(x => RedoApply.HalfDone(x) == null), $"made again after stop {i}: nothing is half done");
                        return;
                    }
                    var s = RedoApply.Changes(state).SingleOrDefault();
                    Assert.True(s != null, $"stop {i}: the patch folder is on record");
                    if (RedoApply.HalfDone(s!) != null) said++;
                    var (code, text) = sb.Run("redo", "undo", s!.Id, "--yes");
                    Assert.Equal(0, code, $"stop {i}: {text}");
                    Assert.False(Directory.Exists(folder), $"stop {i}: undo took it out");
                });
                return 0;
            });
            Assert.True(said >= 1, "said as half done");
        }
        finally { Concord.Cli.Program.RedoHouseCarl = keep; }
    }

    /// <summary>Review 24 Dec: the same for a settings file: stopped before it was written, then done again.</summary>
    [Test]
    public static void A_redo_done_again_after_an_early_stop_is_not_half_done()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { ["mods/Ini Mod/SKSE/Plugins/Ini.ini"] = "[Main]\nfRate=5\n" });
        var ini = Path.Combine(sb.Root, "mods", "Ini Mod", "SKSE", "Plugins", "Ini.ini");
        var stock = Path.Combine(sb.Root, "Ini.stock");
        File.WriteAllText(stock, "[Main]\nfRate=1\n");
        Assert.Equal(0, sb.Run("redo", "add", "--mod", "Ini Mod", "--file", "SKSE/Plugins/Ini.ini", "--change", "rate up", "--set", "Main.fRate=5", "--stock", stock).Code, "added");
        File.Copy(stock, ini, true);
        var state = Path.Combine(sb.Ws, "state");
        var tried = 0;
        WithRunning(() =>
        {
            Assert.Equal(0, sb.Run("redo", "apply").Code, "preview");
            Stops.Each(sb.Root, () => { var (c, t) = sb.Run("redo", "apply", "--yes"); Assert.Equal(0, c, "written: " + t); }, i =>
            {
                if (File.ReadAllText(ini).Contains('5')) return;
                var (again, how) = sb.Run("redo", "apply", "--yes");
                Assert.Equal(0, again, $"made again after stop {i}: {how}");
                tried++;
                Assert.Contains("fRate=5", File.ReadAllText(ini), $"stop {i}: the edit is in place");
                Assert.True(RedoApply.Changes(state).All(x => RedoApply.HalfDone(x) == null), $"made again after stop {i}: nothing is half done");
            });
            return 0;
        });
        Assert.True(tried > 0, "a stop before the file was written");
    }

    private static string UndoId(string text) => System.Text.RegularExpressions.Regex.Match(text, @"redo undo (\S+) --yes").Groups[1].Value;

    /// <summary>Review 22 Dec, M4: a file in an old Windows code page keeps its letters, byte for byte.</summary>
    [Test]
    public static void An_old_code_page_file_keeps_its_letters_or_is_left_to_the_user()
    {
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\nsName=x\n" });
        var file = Path.Combine(sb.Root, Ini);
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=1\nsName=x\n", "--change", "bFeature=1");
        // Windows-1254: 0xFE = s with a cedilla, 0xF0 = g with a breve; no valid UTF-8
        byte[] Bytes(char v) => [.. Encoding.ASCII.GetBytes("; Ba"), 0xFE, .. Encoding.ASCII.GetBytes("ka da"), 0xF0, .. Encoding.ASCII.GetBytes($"\n[General]\nbFeature={v}\nsName=x\n")];
        File.WriteAllBytes(file, Bytes('0'));
        WithRunning(() =>
        {
            Assert.Equal(0, sb.Run("redo", "apply").Code, "preview");
            var (code, text) = sb.Run("redo", "apply", "--yes");
            Assert.Equal(0, code, "written: " + text);
            Assert.Equal(Convert.ToHexString(Bytes('1')), Convert.ToHexString(File.ReadAllBytes(file)), "only the value's byte changed");
            Assert.Equal(0, sb.Run("redo", "undo", UndoId(text), "--yes").Code, "undone");
            Assert.Equal(Convert.ToHexString(Bytes('0')), Convert.ToHexString(File.ReadAllBytes(file)), "back");
            return 0;
        });

        // a value with a letter whose byte there is not known: by hand, nothing written
        File.WriteAllText(file, "[General]\nbFeature=0\nsName=x\n");
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=0\nsName=Ayşe\n", "--change", "sName=Ayşe");
        File.WriteAllBytes(file, Bytes('0'));
        WithRunning(() =>
        {
            var text = sb.Run("redo", "apply").Text;
            Assert.Contains("old Windows encoding", text, "says why");
            sb.Run("redo", "apply", "--yes");
            Assert.False(File.ReadAllBytes(file).AsSpan().IndexOf(Encoding.UTF8.GetBytes("ş")) >= 0, "no UTF-8 letter in an old file");
            return 0;
        });
    }

    /// <summary>Review 22 Dec, M5: a file that cannot be written does not lose the undo of the ones before it.</summary>
    [Test]
    public static void A_locked_file_leaves_the_others_written_and_undoable()
    {
        const string second = "mods/Zeta Mod/zeta.ini";
        using var sb = new Sandbox(new Dictionary<string, string> { [Ini] = "[General]\nbFeature=0\n", [second] = "[Main]\niOther=0\n" });
        string a = Path.Combine(sb.Root, Ini), b = Path.Combine(sb.Root, second);
        EditRecordUpdate(sb, Ini, "[General]\nbFeature=1\n", "--change", "bFeature=1");
        EditRecordUpdate(sb, second, "[Main]\niOther=5\n", "--change", "iOther=5");
        WithRunning(() =>
        {
            Assert.Equal(0, sb.Run("redo", "apply").Code, "preview");
            string text;
            using (new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read))
                text = sb.Run("redo", "apply", "--yes").Text;
            Assert.Contains("bFeature=1", File.ReadAllText(a), "the first file is written");
            Assert.Contains("iOther=0", File.ReadAllText(b), "the locked one is as it was");
            Assert.Contains("The file is as it was", text, "and the answer says so");
            var id = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.Combine(sb.Ws, "state", "redo-changes")).Single());
            Assert.Contains("1 applied", sb.Run("redo", "check").Text, "one applied, one lost");

            // the undo too: a locked file keeps it open, a second run finishes it
            using (new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read))
                text = sb.Run("redo", "undo", id, "--yes").Text;
            Assert.Contains("run this undo again", text, "says what to do");
            Assert.Contains("bFeature=1", File.ReadAllText(a), "not back yet");
            (var code, text) = sb.Run("redo", "undo", id, "--yes");
            Assert.Equal(0, code, "the second run: " + text);
            Assert.Contains("bFeature=0", File.ReadAllText(a), "back");
            return 0;
        });
    }

    /// <summary>Review 22 Dec, M8: the patch folder goes to the backups also when they are on another drive.</summary>
    [Test]
    public static void The_patch_folder_is_undone_to_another_drive()
    {
        using var sb = new Sandbox();
        var dir = Path.Combine(sb.Root, "mods", "houseCARL - Concord Redo");
        Directory.CreateDirectory(dir);
        var plugin = Path.Combine(dir, "Concord Redo.esp");
        File.WriteAllText(plugin, "patch");
        var state = Path.Combine(sb.Ws, "state");
        Directory.CreateDirectory(Path.Combine(state, "redo-changes"));
        Concord.Core.Util.Json.Write(Path.Combine(state, "redo-changes", "one.json"),
            new RedoSession { Id = "one", PatchDir = dir, PatchPlugin = "Concord Redo.esp", PatchSha = Ledger.Sha256(plugin) });
        var data = Store(sb);
        var kept = SafeMoveTests.OtherRoot(Path.Combine(sb.Ws, "backups", "redo"));
        using (new FileStream(plugin, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (open, _, stay) = RedoApply.Undo(state, data, kept, Ledger.FileFor(sb.Ws), "one", new HashSet<string>(), "user", DateTime.Now);
            Assert.Null(open.Outcome, "a file in use keeps the undo open");
            Assert.Contains("run this undo again", stay.Single(), "says what to do");
        }
        var (s, done, left) = RedoApply.Undo(state, data, kept, Ledger.FileFor(sb.Ws), "one", new HashSet<string>(), "user", DateTime.Now);
        Assert.Equal("1 0", $"{done.Count} {left.Count}", "done: " + string.Join("; ", left));
        Assert.Contains("undone", s.Outcome ?? "", "closed");
        Assert.False(Directory.Exists(dir), "out of MO2's mods");
        Assert.Equal("patch", File.ReadAllText(Path.Combine(sb.Ws, "backups", "redo", "one", "houseCARL - Concord Redo", "Concord Redo.esp")), "kept");
    }
}
