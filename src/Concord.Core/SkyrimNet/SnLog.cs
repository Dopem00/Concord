using System.Text.RegularExpressions;

namespace Concord.Core.SkyrimNet;

/// <summary>A decorator SkyrimNet registered: kind function (C++, SkyrimNet's own or another SKSE plugin's - External) |
/// attribute (a field of decnpc(): name, race, possessivePronoun...) | core (render_template...) | papyrus (registered by a
/// mod's script; Script.Function implement it).</summary>
public sealed record SnMissingForm(string Kind, int Count);

public sealed record SnDecorator(string Name, string Kind, bool External, string? Script, string? Function);

/// <summary>What SkyrimNet's own log says about its registries at the last game start: decorators, actions (with the
/// category SkyrimNet parsed), event schemas, per-action configuration and content warnings. Read from the newest
/// SkyrimNet.log in the SKSE log folder. It describes the last session, so a list changed since then is checked against
/// the files, not the log (see Taken).</summary>
public sealed class SnLog
{
    /// <summary>The newest SkyrimNet build Concord's readers were checked against (file layout, log lines, config files):
    /// beta28 rc3 - every line read here is still in its DLL.</summary>
    public const int NewestTestedBeta = 28;

    public string? File { get; set; }
    public DateTime? Taken { get; set; }
    public string? Build { get; set; }

    /// <summary>A warning when the log's build is newer than <see cref="NewestTestedBeta"/>, or null.</summary>
    public string? BuildWarning =>
        Build != null && System.Text.RegularExpressions.Regex.Match(Build, @"beta(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m &&
        int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > NewestTestedBeta
            ? $"SkyrimNet {Build} is newer than the builds Concord was checked against (up to beta{NewestTestedBeta}): files and log lines may have moved - read what Concord reports with that in mind"
            : null;
    public Dictionary<string, SnDecorator> Decorators { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Action name -> category (CPP_NESTED_ACTION, PAPYRUS_QUEST, PAPYRUS, SUB_CATEGORY...).</summary>
    public Dictionary<string, string> Actions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> EventTypes { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Action name -> cooldown seconds set by the user's action configuration.</summary>
    public Dictionary<string, int> ActionCooldowns { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ContentWarnings { get; set; } = [];
    /// <summary>Render evidence: template variable -> times SkyrimNet logged "variable 'X' not found" while rendering.</summary>
    public Dictionary<string, int> MissingVariables { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Render evidence: EditorID -> (what was looked up, times) for "... with editor ID 'X' not found".</summary>
    public Dictionary<string, SnMissingForm> MissingForms { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Render evidence: template (prompt path without .prompt) -> the most missing variables one render had.</summary>
    public Dictionary<string, int> TemplatesWithMissing { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>rc3's Decision Gate: player lines it judged ("Decision gate: OUTCOME (N candidates, p(some memory)=P, MS ms)"),
    /// by outcome, their total and longest time, and decision requests that found no decisions route.</summary>
    public int GateRuns { get; set; }
    public Dictionary<string, int> GateOutcomes { get; set; } = new(StringComparer.Ordinal);
    public long GateMsTotal { get; set; }
    public int GateMsMax { get; set; }
    public int NoDecisionsRoute { get; set; }

    /// <summary>The SKSE log folder: SKSE in the game's My Games folder (Util.GameFolders: the folder set, else the edition
    /// with the newest logs, else Documents\My Games\Skyrim Special Edition).</summary>
    public static string DefaultFolder(Mo2.Instance? inst = null) =>
        Path.Combine(Util.GameFolders.MyGames(inst), "SKSE");

    private static readonly Regex Line = new(@"^\[(?<t>[0-9-]+ [0-9:.]+)\] \[\d+\] \[(?<lvl>\w+)\] \[(?<src>[^\]]+)\] (?<msg>.*)$", RegexOptions.Compiled);

    public static SnLog? Read(string? folder = null)
    {
        var dir = folder ?? DefaultFolder();
        var file = Path.Combine(dir, "SkyrimNet.log");
        if (!System.IO.File.Exists(file)) return null;
        var log = new SnLog { File = file, Taken = System.IO.File.GetLastWriteTime(file) };
        string? pendingAction = null;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        while (sr.ReadLine() is { } raw)
        {
            var m = Line.Match(raw);
            if (!m.Success) continue;
            var msg = m.Groups["msg"].Value;
            var src = m.Groups["src"].Value;
            Match x;
            if ((x = Regex.Match(msg, @"^Registered function decorator '([^']+)'")).Success)
                log.Decorators.TryAdd(x.Groups[1].Value, new SnDecorator(x.Groups[1].Value, "function", false, null, null));
            else if ((x = Regex.Match(msg, @"^PublicAPI: Registered external decorator '([^']+)'")).Success)
                log.Decorators[x.Groups[1].Value] = new SnDecorator(x.Groups[1].Value, "function", true, null, null);
            else if ((x = Regex.Match(msg, @"^Registered attribute decorator: (\w+)")).Success)
                log.Decorators.TryAdd(x.Groups[1].Value, new SnDecorator(x.Groups[1].Value, "attribute", false, null, null));
            else if ((x = Regex.Match(msg, @"^Registered core decorators \(([^)]*)\)")).Success)
                foreach (var n in x.Groups[1].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0))
                    log.Decorators.TryAdd(n, new SnDecorator(n, "core", false, null, null));
            else if ((x = Regex.Match(msg, @"^RegisterDecorator: decoratorId=(\S+) scriptName=(\S+) functionName=(\S+)")).Success)
                log.Decorators[x.Groups[1].Value] = new SnDecorator(x.Groups[1].Value, "papyrus", true, x.Groups[2].Value, x.Groups[3].Value);
            else if (src.StartsWith("ActionLibrary.cpp") && (x = Regex.Match(msg, @"^Parsed category: (\w+)")).Success)
                pendingAction = x.Groups[1].Value;
            else if (src.StartsWith("ActionLibrary.cpp") && (x = Regex.Match(msg, @"^ActionLibrary: Registered action '([^']+)'")).Success)
            {
                log.Actions[x.Groups[1].Value] = pendingAction ?? "?";
                pendingAction = null;
            }
            else if ((x = Regex.Match(msg, @"Registered schema for event type '([^']+)'")).Success)
                log.EventTypes.Add(x.Groups[1].Value);
            else if ((x = Regex.Match(msg, @"^ActionConfig: Set action '([^']+)' cooldown = (\d+)s")).Success)
                log.ActionCooldowns[x.Groups[1].Value] = int.Parse(x.Groups[2].Value);
            else if (log.Build == null && src.StartsWith("plugin.cpp") && (x = Regex.Match(msg, @"^Git: (\S+)")).Success)
                log.Build = x.Groups[1].Value; // "beta27-release"
            if ((x = Regex.Match(msg, @"^Decision gate: (\S+) \(\d+ candidates, p\(some memory\)=[0-9.]+, (\d+) ms\)")).Success)
            {
                log.GateRuns++;
                log.GateOutcomes[x.Groups[1].Value] = log.GateOutcomes.GetValueOrDefault(x.Groups[1].Value) + 1;
                var ms = int.Parse(x.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                log.GateMsTotal += ms;
                log.GateMsMax = Math.Max(log.GateMsMax, ms);
            }
            else if (msg.Contains(": no decisions route (", StringComparison.Ordinal)) log.NoDecisionsRoute++;
            if (m.Groups["lvl"].Value is "warning" or "error" && src.StartsWith("Content") && log.ContentWarnings.Count < 500)
                log.ContentWarnings.Add(msg);
            if (m.Groups["lvl"].Value == "warning")
            {
                if ((x = Regex.Match(msg, @"^RenderTemplate: '([^']+)' rendered with (\d+) missing variable")).Success)
                    log.TemplatesWithMissing[x.Groups[1].Value] = Math.Max(log.TemplatesWithMissing.GetValueOrDefault(x.Groups[1].Value), int.Parse(x.Groups[2].Value));
                else if ((x = Regex.Match(msg, @"variable '([^']+)' not found")).Success)
                    log.MissingVariables[x.Groups[1].Value] = log.MissingVariables.GetValueOrDefault(x.Groups[1].Value) + 1;
                else if ((x = Regex.Match(msg, @"(\w[\w ]*?) with editor ID '([^']+)' not found")).Success)
                {
                    var kind = x.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Last().ToLowerInvariant() switch
                    {
                        "effect" => "magic effect", var k => k,
                    };
                    var key = x.Groups[2].Value;
                    log.MissingForms[key] = new SnMissingForm(kind, log.MissingForms.TryGetValue(key, out var c) ? c.Count + 1 : 1);
                }
            }
        }
        return log;
    }
}
