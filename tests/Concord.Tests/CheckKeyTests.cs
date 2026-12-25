using System.Text;
using Concord.Core.HouseCarl;

namespace Concord.Tests;

/// <summary>fixcheck_1224: the plugin check with nothing changed is reused, whatever only looks changed (a check MO2's other
/// profile refused, another spelling of the game's path, the records step's list written again), and everything that did
/// change is still seen and named in the log. Through 'concord hccheck' with the houseCARL stand-in.</summary>
public static class CheckKeyTests
{
    private const string Reused = "unchanged since its last sweep - reused";

    /// <summary>A plugin file with only its header: the masters, and a description so its content can differ.</summary>
    private static byte[] Plugin(string says, params string[] masters)
    {
        byte[] Sub(string sig, byte[] data) => [.. Encoding.ASCII.GetBytes(sig), .. BitConverter.GetBytes((ushort)data.Length), .. data];
        byte[] body = [.. Sub("HEDR", new byte[12]), .. Sub("SNAM", Encoding.ASCII.GetBytes(says + "\0")),
            .. masters.SelectMany(m => Sub("MAST", Encoding.ASCII.GetBytes(m + "\0")).Concat(Sub("DATA", new byte[8])))];
        return [.. "TES4"u8, .. BitConverter.GetBytes((uint)body.Length), .. new byte[16], .. body];
    }

    private static void Write(Sandbox sb, string plugin, string says, params string[] masters) =>
        File.WriteAllBytes(Path.Combine(sb.Root, "mods", plugin + " Mod", plugin + ".esp"), Plugin(says, masters));

    private static string Check(Sandbox sb, params string[] more)
    {
        var (code, text) = sb.Run(["hccheck", .. more]);
        Assert.Equal(0, code, "hccheck: " + text);
        return text;
    }

    /// <summary>Two plugins, a loose script and one in the game's own archive, records run, and one finished check.</summary>
    private static void With(Action<Sandbox> body) => FakeHouseCarl.With("ok", 20, _ =>
    {
        using var sb = new Sandbox(new Dictionary<string, string>
        {
            ["mods/Alpha Mod/scripts/alpha.pex"] = "one", ["mods/Beta Mod/readme.txt"] = "b",
        });
        Write(sb, "Alpha", "a");
        Write(sb, "Beta", "b");
        File.WriteAllBytes(Path.Combine(sb.Root, "game", "Data", "Skyrim.esm"), Plugin("game"));
        ArchiveCacheTests.WriteBsa(Path.Combine(sb.Root, "game", "Data", "Skyrim.bsa"), "scripts/base.pex",
            "meshes/actors/character/facegendata/facegeom/skyrim.esm/00000007.nif");
        sb.Write("profiles/Test/plugins.txt", "*Alpha.esp\n*Beta.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nAlpha.esp\nBeta.esp\n");
        sb.FakeRecords();
        Check(sb);
        body(sb);
    });

    [Test]
    public static void Nothing_changed_is_reused() => With(sb =>
    {
        var text = Check(sb);
        Assert.Contains(Reused, text, "the second check");
        Assert.False(text.Contains("different", StringComparison.Ordinal), "nothing is named as different: " + text);
    });

    [Test]
    public static void A_check_that_was_refused_leaves_the_last_answer() => With(sb =>
    {
        var ini = Path.Combine(sb.Root, "ModOrganizer.ini");
        var was = File.ReadAllText(ini);
        Directory.CreateDirectory(Path.Combine(sb.Root, "profiles", "Other"));
        // a plugin changed and MO2 has another profile selected: houseCARL cannot be asked
        Write(sb, "Beta", "b, changed");
        File.WriteAllText(ini, was.Replace("selected_profile=Test", "selected_profile=Other"));
        var (code, said) = sb.Run("hccheck");
        Assert.True(code != 0, "refused: " + said);
        // the change is taken back: the last finished check is still the answer
        File.WriteAllText(ini, was);
        Write(sb, "Beta", "b");
        Assert.Contains(Reused, Check(sb), "the last finished check");
        // and it was not given to the changed list
        Write(sb, "Beta", "b, changed");
        Assert.False(Check(sb).Contains(Reused, StringComparison.Ordinal), "a changed plugin is swept");
    });

    [Test]
    public static void A_question_that_failed_keeps_its_last_answer() => FakeHouseCarl.With("ok", 20, dir =>
    {
        var file = Path.Combine(dir, "answer.jsonl");
        bool Ask(string key) => HouseCarlClient.RecordsToFile(new() { ["q"] = 1 }, file, key, TimeSpan.FromSeconds(20), "housecarl_check");
        Assert.True(Ask("one"), "asked");
        Assert.False(Ask("one"), "reused");
        Environment.SetEnvironmentVariable(FakeHouseCarl.ModeVar, "close");
        var failed = false;
        try { Ask("two"); }
        catch (Exception) { failed = true; }
        Assert.True(failed, "houseCARL ended without an answer");
        Assert.False(Ask("one"), "the untouched answer still stands for its own key");
        Environment.SetEnvironmentVariable(FakeHouseCarl.ModeVar, "ok");
        Assert.True(Ask("two"), "and never for the other one");
    });

    [Test]
    public static void Another_spelling_of_the_games_path_is_no_change() => With(sb =>
    {
        var ini = Path.Combine(sb.Root, "ModOrganizer.ini");
        var game = Path.Combine(sb.Root, "game");
        File.WriteAllText(ini, File.ReadAllText(ini).Replace(game.Replace('\\', '/'), game.ToUpperInvariant().Replace("\\", @"\\")));
        Assert.Contains(Reused, Check(sb), "the same folder written with \\ and other capitals");
    });

    [Test]
    public static void The_records_list_written_again_the_same_keeps_the_report() => With(sb =>
    {
        var report = sb.State("hccheck.json");
        var was = File.ReadAllText(report);
        File.SetLastWriteTimeUtc(sb.State("attachments.jsonl"), DateTime.UtcNow.AddMinutes(5));
        var text = Check(sb);
        Assert.Contains("report: reused", text, "the same list, a new time");
        Assert.Equal(was, File.ReadAllText(report), "the report as it was");
        File.WriteAllText(sb.State("attachments.jsonl"), "{\"plugin\":\"Alpha.esp\",\"formId\":\"000800:Alpha.esp\",\"type\":\"QUST\",\"script\":\"alpha\"}\n");
        text = Check(sb);
        Assert.False(text.Contains("report: reused", StringComparison.Ordinal), "another list: made again");
        Assert.Contains("the list of scripts from the records step", text, "and it says so");
    });

    private static void Seen(string what, string names, Action<Sandbox> change) => With(sb =>
    {
        change(sb);
        var text = Check(sb);
        Assert.False(text.Contains(Reused, StringComparison.Ordinal), what + " must be checked again: " + text);
        Assert.Contains("different since the last finished check: " + names, text, what + " is named in the log");
        Assert.Contains(Reused, Check(sb), what + ": then reused again");
    });

    [Test] public static void A_changed_plugin_is_seen() => Seen("a changed plugin", "1 plugin file (beta.esp)", sb => Write(sb, "Beta", "other"));

    [Test]
    public static void Another_load_order_is_seen() => Seen("another order", "the load order", sb =>
    {
        sb.Write("profiles/Test/plugins.txt", "*Beta.esp\n*Alpha.esp\n");
        sb.Write("profiles/Test/loadorder.txt", "Skyrim.esm\nBeta.esp\nAlpha.esp\n");
    });

    [Test]
    public static void A_plugin_switched_off_is_seen() => Seen("a plugin off", "which plugins are on", sb =>
        sb.Write("profiles/Test/plugins.txt", "*Alpha.esp\nBeta.esp\n"));

    [Test]
    public static void A_changed_script_is_seen() => Seen("a script", "script files", sb => sb.Write("mods/Alpha Mod/scripts/alpha.pex", "one two"));

    [Test]
    public static void A_changed_archive_is_seen() => Seen("an archive", "script files, face files", sb =>
        File.SetLastWriteTimeUtc(Path.Combine(sb.Root, "game", "Data", "Skyrim.bsa"), DateTime.UtcNow.AddHours(1)));

    [Test]
    public static void A_new_face_file_is_seen() => Seen("a face file", "face files", sb =>
        sb.Write("mods/Alpha Mod/meshes/actors/character/facegendata/facegeom/alpha.esp/00000800.nif", "face"));

    [Test]
    public static void A_changed_SkyPatcher_file_is_seen() => Seen("SkyPatcher", "SkyPatcher files", sb =>
        sb.Write("mods/Alpha Mod/SKSE/Plugins/SkyPatcher/npc/a.ini", "filterByNpcs=Alpha.esp|800"));

    [Test]
    public static void Another_houseCARL_version_is_seen() => With(sb =>
    {
        // a program with another version number that does not answer: were the old answer reused, the check would succeed
        Environment.SetEnvironmentVariable("CONCORD_HOUSECARL", Path.Combine(Environment.SystemDirectory, "where.exe"));
        var (code, text) = sb.Run("hccheck");
        Assert.True(code != 0, "not reused: " + text);
        Assert.Contains("different since the last finished check: the houseCARL version", text, "named");
    });

    [Test]
    public static void Another_Concord_version_makes_the_report_again_and_says_so() => With(sb =>
    {
        Assert.Contains("report: reused", Check(sb), "the same version");
        // as another version leaves it: its own number, and a key made with that
        var file = Path.Combine(sb.Ws, "cache", "housecarl", "hc_check_report.key");
        var lines = File.ReadAllLines(file);
        var i = Array.FindIndex(lines, l => l.StartsWith("concord\t", StringComparison.Ordinal));
        Assert.True(i > 0, "the version is in the key file");
        (lines[0], lines[i]) = ("0123", "concord\tanother");
        File.WriteAllLines(file, lines);
        var text = Check(sb);
        Assert.Contains(Reused, text, "houseCARL's answers stand");
        Assert.Contains("report: made again, different since the last one: Concord itself (another version)", text, "named");
    });

    [Test]
    public static void Force_asks_again() => With(sb => Assert.False(Check(sb, "--force").Contains(Reused, StringComparison.Ordinal), "--force"));
}
