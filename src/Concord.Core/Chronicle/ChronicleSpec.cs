using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Chronicle;

/// <summary>A Chronicle catalogue entry (stage S10): the "information pamphlet" of one event type a mod runs - what it is,
/// who takes part, where its progress is read in the game, every stage with its meaning, how it ends, how often it may
/// run, when it waits on a character's decision and what that character may do then. The Chronicle runtime keeps one
/// instance per running chain of this type. Library entries (chronicle\&lt;mod&gt;\&lt;type&gt;.yaml next to concord.exe) are
/// keyed by the mod's PLUGIN and chosen per workspace; workspace entries live in decisions\chronicle\. The catalogue is
/// always generated for the modlist at hand - never shipped as a finished file.</summary>
public sealed class ChronicleType
{
    /// <summary>Lowercase id: letters, digits, '.', '_', '-' (e.g. "ex.journey"). Instances are &lt;type&gt;_000, _001...</summary>
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The mod's plugin; the entry applies only when it is loaded.</summary>
    public string Plugin { get; set; } = "";
    /// <summary>What it is, what it does in game, its effects - shown to the characters who take part.</summary>
    public string About { get; set; } = "";
    public string? Why { get; set; }
    /// <summary>Role name -> who plays it.</summary>
    public Dictionary<string, ChronicleRole> Roles { get; set; } = new();
    /// <summary>The role whose AI decides at a nudge (an NPC role).</summary>
    public string? Owner { get; set; }
    /// <summary>The player-status word while an instance is open (captive, owned, jailed...); one owner at a time - the
    /// newest open chain with a status sets it. Empty = this chain does not change the player's status.</summary>
    public string? Status { get; set; }
    public ChronicleProgress Progress { get; set; } = new();
    /// <summary>When the mod itself started a chain, the clock opens an instance: "running" (the quest runs) or a
    /// comparison on the live value ("&gt;= 10", "== 5"). Null = only bridges / the mod event open instances.</summary>
    public string? Start { get; set; }
    /// <summary>Bridge actions that open an instance (documentation and checking; the bridge's chronicle step does it).</summary>
    public List<string> StartedBy { get; set; } = [];
    public List<ChronicleStage> Stages { get; set; } = [];
    /// <summary>An instance still at the value it opened with after this many game hours closes as "lapsed" (a bridge
    /// opened it but the mod never got the chain under way). 0 = never.</summary>
    public double LapseHours { get; set; }
    public ChronicleRepeat Repeat { get; set; } = new();
    /// <summary>together (the player is there; witnesses are recorded) | remote.</summary>
    public string Presence { get; set; } = "together";
    public List<ChronicleDue> Due { get; set; } = [];
    /// <summary>The event graph: other event types this one can lead to.</summary>
    public List<ChronicleNext> Next { get; set; } = [];
    /// <summary>What happens instead when the chain is blocked.</summary>
    public string? Alternatives { get; set; }
    public string? Test { get; set; }
    /// <summary>A workspace entry can be kept but left out of builds.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Earlier ids of this type: instances saved under them follow this entry (catalogue migration, S12).</summary>
    public List<string> RenamedFrom { get; set; } = [];
}

/// <summary>source: player | alias:&lt;QuestEditorID&gt;/&lt;AliasName&gt; (whoever fills that alias) | bridge (the actor the opening
/// bridge action names - usually its speaker).</summary>
public sealed class ChronicleRole
{
    public string Source { get; set; } = "bridge";
    public string? About { get; set; }
}

/// <summary>Where the live value is read; exactly one: quest (its stage) | global (form) | faction {form, of role}
/// (that role's rank) | storage {key, of role or empty = global} (a StorageUtil int).</summary>
public sealed class ChronicleProgress
{
    public string? Quest { get; set; }
    public string? Global { get; set; }
    public string? Faction { get; set; }
    public string? Storage { get; set; }
    /// <summary>The role whose faction rank / StorageUtil value is read.</summary>
    public string? Of { get; set; }
}

public sealed class ChronicleStage
{
    public int Value { get; set; }
    public string Meaning { get; set; } = "";
    /// <summary>What advances it: mod | dialogue | ai:&lt;ActionName&gt; | free text.</summary>
    public string? Advance { get; set; }
    /// <summary>success | failure - this value ends the chain.</summary>
    public string? End { get; set; }
}

/// <summary>mode: once | sequence (one at a time, then cooldown_days) | parallel (up to max open).</summary>
public sealed class ChronicleRepeat
{
    public string Mode { get; set; } = "sequence";
    public int Max { get; set; } = 1;
    public double CooldownDays { get; set; }
}

/// <summary>A clock rule: when an instance has been at Stage for Hours game hours, the owner's AI is asked Question and
/// picks one option; the option's action (a SkyrimNet action) then runs with the owner as its actor.</summary>
public sealed class ChronicleDue
{
    public string Id { get; set; } = "";
    public int Stage { get; set; }
    public double Hours { get; set; } = 24;
    /// <summary>What the owner decides; {owner} and {player} are replaced by names.</summary>
    public string Question { get; set; } = "";
    public List<ChronicleOption> Options { get; set; } = [];
}

public sealed class ChronicleOption
{
    /// <summary>Lowercase key the model answers with.</summary>
    public string Key { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>The SkyrimNet action to run (empty = do nothing now).</summary>
    public string? Action { get; set; }
    /// <summary>The action's parameters (name -> value) for SkyrimNetApi.ExecuteAction.</summary>
    public Dictionary<string, string> Args { get; set; } = new();
    /// <summary>A hand-off into another mod's chain: offered only once tested in game (tested: true).</summary>
    public bool Handoff { get; set; }
    public bool Tested { get; set; }
}

public sealed class ChronicleNext
{
    public string Type { get; set; } = "";
    public string? Via { get; set; }
    public string? When { get; set; }
    public bool Tested { get; set; }
}

public static class ChronicleSpecs
{
    private static readonly IDeserializer De = new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).Build();

    public static ChronicleType Load(string file) =>
        De.Deserialize<ChronicleType>(File.ReadAllText(file)) ?? throw new InvalidDataException($"{file}: empty catalogue entry");

    /// <summary>The shipped library: chronicle\**\*.yaml next to concord.exe (in a source checkout, the repo's folder).</summary>
    public static string? LibraryDir()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "chronicle");
        if (Directory.Exists(beside)) return beside;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "chronicle")) && File.Exists(Path.Combine(d.FullName, "rules", "jobs.yaml")))
                return Path.Combine(d.FullName, "chronicle");
        return null;
    }

    public static string WorkspaceDir(Work.Workspace ws) => Path.Combine(ws.DecisionsDir, "chronicle");
    public static string ChosenFile(Work.Workspace ws) => Path.Combine(WorkspaceDir(ws), "library.txt");

    public static bool ValidId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z][a-z0-9._-]{1,50}$");

    /// <summary>Every entry: the workspace's own win over a library entry with the same type id.</summary>
    public static List<(ChronicleType Spec, string File, string Source)> All(Work.Workspace ws)
    {
        var list = new Dictionary<string, (ChronicleType, string, string)>(StringComparer.OrdinalIgnoreCase);
        void Read(string dir, string source)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "*.yaml", SearchOption.AllDirectories).OrderBy(x => x))
                try { var s = Load(f); list[s.Type] = (s, f, source); }
                catch (Exception e) when (e is YamlDotNet.Core.YamlException or InvalidDataException)
                { list["!" + f] = (new ChronicleType { Type = "!" + Path.GetFileNameWithoutExtension(f), Title = "unreadable: " + e.Message }, f, source); }
        }
        if (LibraryDir() is { } lib) Read(lib, "library");
        Read(WorkspaceDir(ws), "workspace");
        return list.Values.Select(v => (v.Item1, v.Item2, v.Item3)).OrderBy(v => v.Item1.Type).ToList();
    }

    public static HashSet<string> Chosen(Work.Workspace ws) =>
        File.Exists(ChosenFile(ws))
            ? File.ReadAllLines(ChosenFile(ws)).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static void SetChosen(Work.Workspace ws, IEnumerable<string> ids)
    {
        Directory.CreateDirectory(WorkspaceDir(ws));
        Concord.Core.Util.AtomicFile.WriteAllLines(ChosenFile(ws), new[] { "# library Chronicle entries this workspace uses (concord chronicle use / drop)" }.Concat(ids.OrderBy(x => x)));
    }

    /// <summary>The entries a build uses: workspace entries that are enabled, and the chosen library entries.</summary>
    public static List<(ChronicleType Spec, string File, string Source)> Selected(Work.Workspace ws)
    {
        var chosen = Chosen(ws);
        return All(ws).Where(x => x.Source == "workspace" ? x.Spec.Enabled : chosen.Contains(x.Spec.Type)).ToList();
    }
}
