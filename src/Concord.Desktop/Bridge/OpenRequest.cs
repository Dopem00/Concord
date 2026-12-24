using System.Text.Json;

namespace Concord.Desktop.Bridge;

/// <summary>What another program asked the window to show: ConcordDesktop.exe --instance FOLDER --profile NAME [--page NAME]
/// (the Concord button in Mod Organizer, companion-mo2\concord). Every part is optional, and a part the window cannot use is
/// left out: a wrong argument opens the window as it was, never an error.</summary>
public sealed record OpenRequest(string? Instance = null, string? Profile = null, string? Page = null)
{
    /// <summary>The pages that can be asked for: name -> the page's route in the window.</summary>
    public static readonly IReadOnlyDictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = "home", ["crashes"] = "card/crashes",
    };

    public static OpenRequest Parse(IReadOnlyList<string> args)
    {
        string? Value(string name)
        {
            for (var i = 0; i + 1 < args.Count; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }
        return new OpenRequest(Value("--instance"), Value("--profile"), Value("--page")).Checked();
    }

    public static OpenRequest FromJson(string json)
    {
        try { return (JsonSerializer.Deserialize<OpenRequest>(json) ?? new OpenRequest()).Checked(); }
        catch (JsonException) { return new OpenRequest(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>The same request with only what is usable: a list only with a full folder path that holds
    /// ModOrganizer.ini and a profile name; a page only from Pages.</summary>
    private OpenRequest Checked()
    {
        var list = List(Instance, Profile);
        return new OpenRequest(list?.Instance, list?.Profile, Page != null && Pages.ContainsKey(Page) ? Page.ToLowerInvariant() : null);
    }

    private static WorkspaceChoice? List(string? instance, string? profile)
    {
        if (string.IsNullOrWhiteSpace(instance) || string.IsNullOrWhiteSpace(profile)) return null;
        try
        {
            return Path.IsPathFullyQualified(instance) && File.Exists(Path.Combine(instance, "ModOrganizer.ini"))
                ? WorkspaceChoice.For(Path.TrimEndingDirectorySeparator(instance), profile) : null;
        }
        catch (Exception e) when (e is BridgeError or ArgumentException or IOException or NotSupportedException) { return null; }
    }

    /// <summary>The list asked for, or null: only a page, or only the window.</summary>
    public WorkspaceChoice? Choice => List(Instance, Profile);

    /// <summary>Concord has notes for this list already (`init` wrote workspace.json); without them the page goes to the
    /// setup's profile step with this list filled in.</summary>
    public static bool Ready(WorkspaceChoice c) => File.Exists(Path.Combine(c.Root, "workspace.json"));

    public static bool Same(WorkspaceChoice? a, WorkspaceChoice? b) =>
        a != null && b != null && string.Equals(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);
}
