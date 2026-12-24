using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Cli;

public static partial class Program
{
    private const string SymptomUsage = "usage: concord symptom [list | ID | WORDS] [--json]";

    /// <summary>concord symptom: what the player sees in the game, checked against the files of the list (rules\symptoms.json).
    ///   list          the symptoms Concord has rules for, with the words each is found by
    ///   ID or WORDS   runs that symptom's checks: found, possible, looked at and fine, cannot be seen from files
    /// Reads only: no file is written, not even in the workspace.</summary>
    private static int RunSymptom(List<string> a, Dictionary<string, string> o)
    {
        var all = Symptoms.Load();
        var said = string.Join(' ', a);
        if (said is "" or "list")
        {
            if (o.ContainsKey("json")) Console.WriteLine(Symptoms.ToJson(all).ToJsonString(Json.Options));
            else
            {
                Console.WriteLine("What do you see in the game?");
                foreach (var s in all) Console.WriteLine($"  concord symptom {s.Id}   {s.Title}: {s.Describe}");
            }
            return 0;
        }
        if (Symptoms.Find(all, said) is not { } symptom)
            return Fail($"no symptom '{said}'. Concord knows: {string.Join(", ", all.Select(s => $"{s.Id} ({s.Title})"))}\n{SymptomUsage}");
        var ws = OpenWorkspace(o);
        var profile = OpenProfile(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
        var report = Symptoms.Run(symptom, profile, VirtualData.Build(profile, new RunLog { Quiet = true }));
        Console.Write(o.ContainsKey("json") ? Symptoms.ToJson(report).ToJsonString(Json.Options) + Environment.NewLine : Symptoms.Render(report));
        return 0;
    }
}
