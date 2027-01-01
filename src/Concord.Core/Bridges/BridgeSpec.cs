using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Concord.Core.Bridges;

/// <summary>A bridge (stage S9): the AI decides, the mod executes. One spec = one or more SkyrimNet actions whose Papyrus
/// side calls the target mod's own entry points (functions, mod events, quest stages). Specs live in the shipped library
/// (bridges\&lt;mod&gt;\&lt;id&gt;.yaml) or in a workspace (decisions\bridges\&lt;id&gt;.yaml); the core checks them against the load
/// order, generates the Papyrus script and the SkyrimNet action files, compiles and packages them.
/// The target mod is named by its PLUGIN, so a library spec matches any list that has the mod, whatever its MO2 name.</summary>
public sealed class BridgeSpec
{
    /// <summary>Unique, lowercase: letters, digits, '.', '_', '-' (e.g. "ex.start_quest").</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The target mod's plugin (e.g. "ExampleMod.esp").</summary>
    public string Plugin { get; set; } = "";
    /// <summary>Feature map id of the feature this bridge drives (optional).</summary>
    public string? Feature { get; set; }
    /// <summary>The job decision that made this bridge necessary (optional).</summary>
    public string? Job { get; set; }
    /// <summary>Why the bridge exists - e.g. "the mod's own random roll is off (D29); the AI decides when".</summary>
    public string Why { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = "";
    /// <summary>What must exist for the bridge to work - the compatibility contract a library match is checked against.</summary>
    public BridgeRequires Requires { get; set; } = new();
    public List<BridgeAction> Actions { get; set; } = [];
    /// <summary>Notes for whoever reviews or tests it (what to watch in game).</summary>
    public string? Test { get; set; }
    /// <summary>A workspace spec can be kept but left out of builds.</summary>
    public bool Enabled { get; set; } = true;
}

public sealed class BridgeRequires
{
    /// <summary>Quest EditorIDs.</summary>
    public List<string> Quests { get; set; } = [];
    /// <summary>"Script.Function(Type, Type)" - the exact signature (types as in the compiled script).</summary>
    public List<string> Functions { get; set; } = [];
    /// <summary>Mod events the target mod's scripts listen for (RegisterForModEvent).</summary>
    public List<string> EventsListened { get; set; } = [];
    /// <summary>Forms as "XXXXXX:Plugin.esp" with what they should be ("Faction", "GlobalVariable"...).</summary>
    public Dictionary<string, string> Forms { get; set; } = new();
}

public sealed class BridgeAction
{
    /// <summary>The action name the model sees (letters, digits, '_').</summary>
    public string Name { get; set; } = "";
    /// <summary>When to use it, for the model - from the roleplay side; never repeat the eligibility checks.</summary>
    public string Description { get; set; } = "";
    /// <summary>customCategory of an existing category, or null for the top level.</summary>
    public string? Category { get; set; }
    public int Priority { get; set; } = 5;
    /// <summary>Guard presets (rules\bridge-guards.yaml): never in combat, never in a scene...</summary>
    public List<string> Guards { get; set; } = [];
    /// <summary>Extra eligibility conditions (SkyrimNet decorators).</summary>
    public List<BridgeCondition> Eligibility { get; set; } = [];
    /// <summary>What the model fills in (the speaker is always passed first).</summary>
    public List<BridgeParam> Params { get; set; } = [];
    /// <summary>The steps, in order (see BridgeStep).</summary>
    public List<BridgeStep> Do { get; set; } = [];
    /// <summary>What the event history records ("{{ actor.name }} ..."), SkyrimNet template.</summary>
    public string? EventString { get; set; }
    public bool ShortLived { get; set; }
    /// <summary>Seconds before the model may pick it again, set after each successful run (SkyrimNetApi.SetActionCooldown;
    /// 0 = SkyrimNet's default).</summary>
    public int Cooldown { get; set; }
    /// <summary>Situational facts computed by script when the action runs: if any check gives its value, the action does
    /// nothing (and says why in the Papyrus log). For states no SkyrimNet decorator can see (e.g. "the player is
    /// already on the quest").</summary>
    public List<BridgeUnless> Unless { get; set; } = [];
}

/// <summary>A blocking check: call { script, function, on, args } returning Bool/Int/String; the action is blocked when the
/// result equals Value.</summary>
public sealed class BridgeUnless
{
    public CallStep Call { get; set; } = new();
    public string Value { get; set; } = "true";
    public string Why { get; set; } = "";
}

public sealed class BridgeCondition
{
    public string Decorator { get; set; } = "";
    public List<string> Args { get; set; } = [];
    public string Op { get; set; } = "==";
    public string Value { get; set; } = "true";
    /// <summary>Only when this plugin is loaded (the condition names its forms).</summary>
    public string? RequiresPlugin { get; set; }
}

/// <summary>A parameter the model fills. type: actor (an actor present, by name) | string | int | float | bool | choice
/// (one of Options' keys; the bridge maps it to the option's value).</summary>
public sealed class BridgeParam
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "string";
    public string Description { get; set; } = "";
    public bool Optional { get; set; }
    /// <summary>What an optional parameter is when the model leaves it empty (written as the action's default). Unset:
    /// "" / 0 / 0.0 / false by type; an optional choice must name one of its options.</summary>
    public string? Default { get; set; }
    public Dictionary<string, string> Options { get; set; } = new();
}

/// <summary>One step; exactly one of the members is set. Argument tokens: speaker | player | &lt;param name&gt; | a number |
/// true / false | "text" (quoted) | form:XXXXXX:Plugin.esp.
///   call            { script, function, on: quest:&lt;EditorID&gt; | alias:&lt;QuestEditorID&gt;/&lt;AliasName&gt; | global, args }
///   mod_event       { name, sender: speaker | player | &lt;actor param&gt;, str?, num? }
///   set_stage       { quest, stage }
///   start_quest / stop_quest   quest EditorID
///   set_faction_rank { actor, faction: form:..., rank }
///   set_global      { global: form:..., value }
///   tell            { text, to?, react? } - tells SkyrimNet what happened ({speaker}, {player}, {&lt;param&gt;} are
///                   replaced by names / values). react false (default): SkyrimNetApi.RegisterPersistentEvent (stored,
///                   no one answers it); react true: SkyrimNetApi.DirectNarration (the speaker reacts to it; from
///                   SkyrimNet 0.28 when its turn comes - lines arriving together merge into one turn, so one per action).</summary>
public sealed class BridgeStep
{
    public CallStep? Call { get; set; }
    public ModEventStep? ModEvent { get; set; }
    public StageStep? SetStage { get; set; }
    public string? StartQuest { get; set; }
    public string? StopQuest { get; set; }
    public FactionStep? SetFactionRank { get; set; }
    public GlobalStep? SetGlobal { get; set; }
    public TellStep? Tell { get; set; }
    public ChronicleStep? Chronicle { get; set; }
}

/// <summary>Tells the Chronicle (mod event "Concord_Chronicle"; no compile dependency): op open = start an instance of the
/// catalogue type with the speaker in Role (if the type's repeat rule allows; else the text becomes a note) | note = add
/// Text to the open instance of the type the speaker takes part in. Text placeholders as in tell.</summary>
public sealed class ChronicleStep
{
    public string Op { get; set; } = "open";
    public string Type { get; set; } = "";
    public string Role { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class CallStep
{
    public string Script { get; set; } = "";
    public string Function { get; set; } = "";
    public string On { get; set; } = "global";
    public List<string> Args { get; set; } = [];
}

public sealed class ModEventStep
{
    public string Name { get; set; } = "";
    public string Sender { get; set; } = "speaker";
    public string Str { get; set; } = "";
    public string Num { get; set; } = "0";
}

public sealed class StageStep
{
    public string Quest { get; set; } = "";
    public int Stage { get; set; }
}

public sealed class FactionStep
{
    public string Actor { get; set; } = "player";
    public string Faction { get; set; } = "";
    public string Rank { get; set; } = "0";
}

public sealed class GlobalStep
{
    public string Global { get; set; } = "";
    public string Value { get; set; } = "0";
}

public sealed class TellStep
{
    public string Text { get; set; } = "";
    /// <summary>The other actor of the event: player | speaker | an actor param; empty = none.</summary>
    public string? To { get; set; }
    public bool React { get; set; }
}

public static class BridgeSpecs
{
    private static readonly IDeserializer De = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance).Build();

    private static readonly ISerializer Ser = new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults | DefaultValuesHandling.OmitEmptyCollections).Build();

    public static BridgeSpec Load(string file)
    {
        var spec = De.Deserialize<BridgeSpec>(File.ReadAllText(file)) ?? throw new InvalidDataException($"{file}: empty bridge spec");
        return spec;
    }

    public static string Write(BridgeSpec spec) => Ser.Serialize(spec);

    /// <summary>The shipped library: bridges\**\*.yaml next to concord.exe (in a source checkout, the repo's bridges
    /// folder). Null when there is none.</summary>
    public static string? LibraryDir()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "bridges");
        if (Directory.Exists(beside)) return beside;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "bridges")) && File.Exists(Path.Combine(d.FullName, "rules", "jobs.yaml")))
                return Path.Combine(d.FullName, "bridges");
        return null;
    }

    /// <summary>Spec ids: lowercase letters, digits, '.', '_', '-'; starts with a letter.</summary>
    public static bool ValidId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z][a-z0-9._-]{1,60}$");

    /// <summary>The Papyrus script a spec compiles to: CB_ + the id with '.' and '-' as '_' (Papyrus identifiers).</summary>
    public static string ScriptName(BridgeSpec s) => "CB_" + System.Text.RegularExpressions.Regex.Replace(s.Id, "[^a-z0-9_]", "_");

    /// <summary>Every spec: the workspace's own (decisions\bridges) win over a library spec with the same id.</summary>
    public static List<(BridgeSpec Spec, string File, string Source)> All(Work.Workspace ws)
    {
        var list = new Dictionary<string, (BridgeSpec, string, string)>(StringComparer.OrdinalIgnoreCase);
        void Read(string dir, string source)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "*.yaml", SearchOption.AllDirectories).OrderBy(x => x))
                try { var s = Load(f); list[s.Id] = (s, f, source); }
                catch (Exception e) when (e is YamlDotNet.Core.YamlException or InvalidDataException)
                { list["!" + f] = (new BridgeSpec { Id = "!" + Path.GetFileNameWithoutExtension(f), Title = "unreadable: " + e.Message }, f, source); }
        }
        if (LibraryDir() is { } lib) Read(lib, "library");
        Read(Path.Combine(ws.DecisionsDir, "bridges"), "workspace");
        return list.Values.Select(v => (v.Item1, v.Item2, v.Item3)).OrderBy(v => v.Item1.Id).ToList();
    }

    /// <summary>decisions\bridges\library.txt: the library bridges this workspace uses (one id per line). A library
    /// bridge is never built unless chosen ('concord bridge use ID'); a workspace spec is built unless enabled: false.</summary>
    public static string ChosenFile(Work.Workspace ws) => Path.Combine(ws.DecisionsDir, "bridges", "library.txt");

    public static HashSet<string> Chosen(Work.Workspace ws) =>
        File.Exists(ChosenFile(ws))
            ? File.ReadAllLines(ChosenFile(ws)).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static void SetChosen(Work.Workspace ws, IEnumerable<string> ids)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ChosenFile(ws))!);
        Concord.Core.Util.AtomicFile.WriteAllLines(ChosenFile(ws), new[] { "# library bridges this workspace uses (concord bridge use / drop)" }.Concat(ids.OrderBy(x => x)));
    }

    /// <summary>The specs a build uses: workspace specs that are enabled, and the chosen library specs.</summary>
    public static List<(BridgeSpec Spec, string File, string Source)> Selected(Work.Workspace ws)
    {
        var chosen = Chosen(ws);
        return All(ws).Where(x => x.Source == "workspace" ? x.Spec.Enabled : chosen.Contains(x.Spec.Id)).ToList();
    }
}
