using Concord.Core.Mo2;
using Concord.Core.Util;
using Concord.Core.Verify;
using Concord.Core.Vfs;

namespace Concord.Cli;

public static partial class Program
{
    private const string OtherWays = "Skyrim does not start: concord wontstart. A crash: concord crashes. Every dark face: concord hccheck.";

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
                // every name first: a short answer shows only the start (McpServer.Shape)
                Console.WriteLine($"Names: {string.Join(", ", all.Select(s => s.Id))}. Your own words work too.");
                foreach (var g in all.GroupBy(s => s.Group))
                {
                    if (g.Key != "") Console.WriteLine($"{Environment.NewLine}{g.Key}");
                    foreach (var s in g) Console.WriteLine($"  concord symptom {s.Id}   {s.Title}: {s.Describe}");
                }
            }
            return 0;
        }
        var fit = Symptoms.Fitting(all, said);
        if (fit.Count == 0 && Symptoms.Near(all, said) is { Count: > 0 } near)
            return Fail($"nothing fits all of '{said}'. The nearest: {string.Join(", ", near.Select(s => $"{s.Id} ({s.Title})"))}. {OtherWays}");
        if (fit is not [var symptom])
            return Fail($"{(fit.Count == 0 ? $"no symptom '{said}'. {OtherWays} Concord knows" : $"'{said}' fits more than one. Pick one")}: {string.Join(", ", (fit.Count == 0 ? all : fit).Select(s => $"{s.Id} ({s.Title})"))}");
        var ws = OpenWorkspace(o);
        var profile = OpenProfile(ws, new Instance(ws.Config.Instance), new RunLog { Quiet = true });
        var report = Symptoms.Run(symptom, profile, VirtualData.Build(profile, new RunLog { Quiet = true }), StartInput(ws, o));
        Console.Write(o.ContainsKey("json") ? Symptoms.ToJson(report).ToJsonString(Json.Options) + Environment.NewLine : Symptoms.Render(report));
        return 0;
    }
}
