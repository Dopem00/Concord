using Concord.Core.Util;

namespace Concord.Core.Extract;

/// <summary>Everything Concord extracted from ONE mod (cached per effective fingerprint in catalog\&lt;mod&gt;\).
/// Deterministic facts only; meaning, features and rankings are added later by Claude (feature map, M2).</summary>
public sealed class ModCatalog
{
    public string Mod { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public string Extracted { get; set; } = "";
    public string ConcordVersion { get; set; } = "";
    public List<ConfigFileInfo> Configs { get; set; } = [];
    public List<McmMenu> McmMenus { get; set; } = [];
    public SkyrimNetContent SkyrimNet { get; set; } = new();
    public List<AnimationSet> Animations { get; set; } = [];
    public List<DistributorFile> Distributors { get; set; } = [];
    public List<ScriptEvents> ScriptEvents { get; set; } = [];
    /// <summary>SKSE plugin DLLs the mod ships: UI frameworks they build menus with, settings files they name.</summary>
    public List<SksePluginInfo> SksePlugins { get; set; } = [];
    /// <summary>Documentation written into the Papyrus sources the mod ships (API guides, function docs, documented events).</summary>
    public List<ScriptDoc> ScriptDocs { get; set; } = [];
    public List<string> Notes { get; set; } = [];

    /// <summary>A stored catalog, or null when there is none: the one way every command reads them. only = the parts the
    /// caller needs, the rest of the file is skipped (one mod's configs can be 600 MB).</summary>
    public static ModCatalog? Stored(string file, params string[] only) =>
        (only.Length == 0 ? Json.Read<ModCatalog>(file) : Json.ReadOnly<ModCatalog>(file, [.. only, nameof(ConcordVersion)]))?.Covered();

    /// <summary>A catalog an older Concord wrote holds passwords and keys under names it did not know yet: they are covered
    /// here the way a new extraction covers them. This version's own catalogs are not looked at, so they cost nothing.
    /// (The default of a menu option is covered by McmOption itself.)</summary>
    internal ModCatalog Covered()
    {
        if (ConcordVersion == Extractor.Version) return this;
        Configs = Configs.Where(c => !Concord.Core.SkyrimNet.SnFiles.IsClosed(c.Path)).Select(c => c with { Keys = ConfigExtractor.Covered(c.Keys), ParseError = c.ParseError == null ? null : Secrets.Hide(c.ParseError) }).ToList();
        return this;
    }
}

/// <summary>A config file the mod ships. Keys are flattened ("Section.Key" for INI/TOML, "a.b[0].c" for JSON/YAML).</summary>
public sealed record ConfigFileInfo(string Path, string Format, long Size, bool Wins, string? WinnerIfLost, int KeyCount,
    ConfigKeys? Keys, string? ParseError, string? Role = null);

/// <summary>One flattened key. Help = the comment block written directly above the key (or after it on the same line)
/// in INI / TOML / YAML files - authors document ranges, units and code systems there.</summary>
public sealed record ConfigKey(string Key, string Value, string? Help = null);

/// <summary>An MCM menu. Source "mcmhelper" (config.json) or "skyui" (read from the compiled script).</summary>
public sealed class McmMenu
{
    public string Source { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Script { get; set; }
    public string? ScriptParent { get; set; }
    public List<string> Pages { get; set; } = [];
    public List<McmOption> Options { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    /// <summary>The name shown in the MCM list (SkyUI's ModName property, set on the quest record; may be a $key).</summary>
    public string? DisplayName { get; set; }
    /// <summary>MCM Helper only: the MCM\Config folder name (= the modName). MCM Helper keeps the user's values in
    /// MCM\Settings\&lt;this&gt;.ini; Name is the shown displayName and stays the decision key.</summary>
    public string? Folder { get; set; }
    /// <summary>MCM Helper's user settings file, Data-relative and lower case: mcm/settings/&lt;folder&gt;.ini.</summary>
    public string HelperSettingsFile() => $"mcm/settings/{(Folder ?? Name).ToLowerInvariant()}.ini";
    /// <summary>The quest record that carries the menu script (FormID), when known.</summary>
    public string? Quest { get; set; }
    /// <summary>JsonUtil files the menu script writes and reads - an Export / Import button, a settings profile (LMAO's
    /// Interface\LMAO\Settings.json): a way to set many values at once.</summary>
    public List<MenuFile>? Files { get; set; }
}

/// <summary>A JsonUtil file a menu script writes / reads. Path = Data-relative (JsonUtil paths start at
/// SKSE\Plugins\StorageUtilData\, ".json" added when missing). Keys = what each Set call stores, in order.</summary>
public sealed class MenuFile
{
    public string Path { get; set; } = "";
    public List<string> WrittenBy { get; set; } = [];
    public List<string> ReadBy { get; set; } = [];
    public List<MenuFileKey> Keys { get; set; } = [];
}

/// <summary>Key = the key, or its pattern when it is built per item ("{CrimeName}_Crime_Enabled"); Value = what is
/// stored (the expression); PerItem = one key per item of a list (a crime, a city); Type = JsonUtil's group (int /
/// float / string / form) - the file holds the key lower-cased under it ("int.curfewenabled").</summary>
public sealed record MenuFileKey(string Key, string Value, bool PerItem, string? Type = null);

/// <summary>One MCM option. Text is translated when a translation exists ("$KEY" otherwise). Unknown values are null.</summary>
public sealed record McmOption(string Kind, string? Text, string? RawText, string? Id, string? Page, string? Help,
    string? Default, double? Min, double? Max, double? Step, List<string>? Choices, string? Source, string? Section = null,
    string? RawPage = null, List<string>? RawChoices = null, bool? ReadOnly = null,
    // what the option shows (its value argument: a variable, a global's GetValue()...) and what its handler writes
    // (variables, globals, storage keys, quest calls, mod events, functions it calls) - the option -> setting link
    string? Shows = null, List<string>? Writes = null)
{
    /// <summary>Hidden when the label or the id says it is a password, whoever reads the menu.</summary>
    public string? Default { get; init; } = Default is { Length: > 0 } && (Secrets.Is(Text ?? "", Default) || Secrets.Is(Id ?? "", Default)) ? Secrets.Mask : Default;
}

/// <summary>SkyrimNet content a mod ships: packages, actions, triggers, prompts, plugin settings, and the actions /
/// decorators / event types its scripts register at runtime.</summary>
public sealed class SkyrimNetContent
{
    public List<SnPackage> Packages { get; set; } = [];
    public List<SnAction> Actions { get; set; } = [];
    public List<string> Triggers { get; set; } = [];
    public List<SnPrompt> Prompts { get; set; } = [];
    public List<string> PluginSettings { get; set; } = [];
    public List<SnRuntimeRegistration> RuntimeRegistrations { get; set; } = [];
    /// <summary>Scripts that send SkyrimNet events and name the key "_skyrimnet", which SkyrimNet 0.28 reserves and strips.</summary>
    public List<string> ReservedKeyScripts { get; set; } = [];
}

public sealed record SnPackage(string Id, string? Title, string? Version, string? Description, string Path);

public sealed record SnAction(string File, string? Name, string? Label, string? Description, string? Category,
    string? Script, string? Function, List<string> Parameters, bool? Enabled, int EligibilityRules, string? Package);

/// <summary>Prompt file: relative prompt path (what SkyrimNet resolves by), the layer it sits in, and whether this
/// copy wins in the virtual Data folder (SkyrimNet's own layer priority is resolved later, in the SkyrimNet stage).</summary>
public sealed record SnPrompt(string PromptPath, string Layer, string File, bool WinsFile);

public sealed record SnRuntimeRegistration(string Kind, string Name, string Script, string? Detail);

/// <summary>FNIS list (with behaviour file presence - Pandora needs both), OAR / DAR replacer folders.</summary>
public sealed record AnimationSet(string Kind, string Path, int Entries, bool? BehaviorFilePresent, string? Detail);

public sealed record DistributorFile(string Kind, string Path, int Lines, bool Wins);

/// <summary>Mod events a mod's scripts listen for / send.</summary>
public sealed record ScriptEvents(string Script, List<string> Listens, List<string> Sends);
