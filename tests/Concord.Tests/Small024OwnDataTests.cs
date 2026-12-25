using System.Diagnostics;
using System.Text.Json.Nodes;
using Concord.Core.Mo2;
using Concord.Core.Work;

namespace Concord.Tests;

using Pc = StartFreshTests.Pc;

/// <summary>Start fresh and Remove Concord's data where the folders are not as Concord made them: links, a clock of another
/// time zone, a note that is gone (a reader of 0.2.3 found it, 25 Dec 2026).</summary>
public static class Small024OwnDataTests
{
    private static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "the junction is there");
    }
    private static void Unlink(params string[] links) { foreach (var l in links) if (Directory.Exists(l) && new DirectoryInfo(l).LinkTarget != null) Directory.Delete(l); }
    private static string Words(OwnPlan p) => "goes: " + string.Join("; ", p.Goes.Select(g => g.Path)) + " || stays: " + string.Join("; ", p.Stays.Select(s => s.Path + " (" + s.Why + ")")) + " || refused: " + p.Refused;
    private static string Picked(Pc pc, string folder, string profile = "Main")
    {
        var ws = Path.Combine(pc.Root, folder);
        Workspace.Init(new Instance(pc.Mo2), profile, ws);
        return ws;
    }

    [Test]
    public static void The_shared_notes_behind_a_link_are_not_moved()
    {
        using var pc = new Pc();
        // the user keeps <MO2>\Concord on another drive, with a junction; one list has its workspace in a folder the user picked
        var moved = Path.Combine(pc.Root, "OtherDrive");
        Directory.Move(TestSupport.Fence.Own(pc.Root, Path.Combine(pc.Mo2, "Concord")), moved);
        var link = Path.Combine(pc.Mo2, "Concord");
        Junction(link, moved);
        try
        {
            var own = Picked(pc, "MyWork");
            var plan = OwnData.Remove(pc.At(workspace: own));
            var behind = plan.Goes.Where(g => g.Path.StartsWith(link + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
            var r = OwnData.DoRemove(pc.At(workspace: own));
            Assert.Equal(0, behind.Count, "nothing behind a link is moved: " + string.Join("; ", behind.Select(b => b.Path)));
        }
        finally { Unlink(link); }
    }

    [Test]
    public static void One_mod_organizer_by_two_names()
    {
        using var pc = new Pc();
        var link = Path.Combine(pc.Root, "MO2link");
        Junction(link, pc.Mo2);
        // the link is this test's own and leads into its own folder: the fence is asked about the folder itself
        var move = OwnData.Recycle;
        OwnData.Recycle = p => move(p.StartsWith(link + "\\", StringComparison.OrdinalIgnoreCase) ? pc.Mo2 + p[link.Length..] : p);
        try
        {
            pc.Write("Local/Concord/lists.txt", link + "\r\n" + pc.Mo2 + "\r\n");
            var plan = OwnData.Remove(pc.At());
            var r = OwnData.DoRemove(pc.At());
            Assert.Equal("done", r.State, "all of it is gone, so the answer says so");
        }
        finally { Unlink(link); }
    }

    [Test]
    public static void A_picked_folder_is_still_concords_after_a_journey_to_another_time_zone()
    {
        using var pc = new Pc();
        var own = Picked(pc, "MyWork");
        Assert.Null(OwnData.Fresh(own).Refused, "at home");
        // the same moment, written by a clock three hours further east and by one five hours further west
        var file = Path.Combine(own, "workspace.json");
        var j = JsonNode.Parse(File.ReadAllText(file))!;
        foreach (var hours in new[] { 3, -5 })
        {
            j["created"] = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(hours)).ToString("yyyy-MM-ddTHH:mm:sszzz");
            File.WriteAllText(file, j.ToJsonString());
            Assert.Null(OwnData.Fresh(own).Refused, $"{hours} hours");
        }
        // a folder that was there before the workspace is still the user's
        j["created"] = DateTime.UtcNow.AddHours(1).ToString("s") + "Z";
        File.WriteAllText(file, j.ToJsonString());
        Assert.True(OwnData.Fresh(own).Refused != null, "older than the note");
    }

    [Test]
    public static void The_note_of_a_workspace_names_its_time_zone()
    {
        using var pc = new Pc();
        var made = JsonNode.Parse(File.ReadAllText(Path.Combine(Picked(pc, "MyWork"), "workspace.json")))!["created"]!.GetValue<string>();
        Assert.True(made.EndsWith('Z'), made);
    }

    [Test]
    public static void A_list_whose_note_is_gone_is_at_least_named()
    {
        using var pc = new Pc();
        // Start fresh killed after workspace.json was moved, before state\: the rest lies there without the note
        File.Delete(TestSupport.Fence.Own(pc.Root, Path.Combine(pc.Second, "workspace.json")));
        var plan = OwnData.Remove(pc.At());
        Assert.True(plan.Goes.Concat(plan.Stays.Select(s => new OwnPiece(s.Path, "", 0, 0, ""))).Any(x => x.Path.StartsWith(pc.Second, StringComparison.OrdinalIgnoreCase)), "the folder is named somewhere");
    }

    [Test]
    public static void Start_fresh_keeps_when_the_mods_were_turned_on()
    {
        using var pc = new Pc();
        pc.Write("MO2/Concord/Main/state/list-history/20261201-101010.txt", "+Lamps");
        var plan = OwnData.Fresh(pc.Ws);
        Assert.True(plan.Stays.Any(s => s.Path.EndsWith("list-history")), "it says so before: " + Words(plan));
        var r = OwnData.DoFresh(pc.Ws);
        Assert.Equal("done", r.State, r.Message);
        Assert.True(pc.Has("MO2/Concord/Main/state/list-history/20261201-101010.txt"), "no scan can make the dates again");
        Assert.True(r.Message.Contains("The dates of your mods stay"), r.Message);
        // Remove Concord's data takes them: nothing of Concord is left then
        OwnData.DoRemove(pc.At());
        Assert.False(pc.Has("MO2/Concord/Main/state/list-history"), "gone with the rest: " + pc.Rest());
    }
}
