namespace Concord.Core.Util;

/// <summary>The Windows user's own folders, each from the environment first: LOCALAPPDATA (as the CLI's last-workspace
/// file already reads it) and CONCORD_DOCUMENTS (Documents). A shell or the tests point them elsewhere, so a test never
/// reads the user's real SkyrimNet.log, LOOT masterlist, MO2 instances or private packs.</summary>
public static class UserFolders
{
    /// <summary>%LOCALAPPDATA%: the environment's value first, else the shell folder.</summary>
    public static string LocalAppData() =>
        Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } la ? la : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Documents: CONCORD_DOCUMENTS first, else the shell folder.</summary>
    public static string Documents() =>
        Environment.GetEnvironmentVariable("CONCORD_DOCUMENTS") is { Length: > 0 } d ? d : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>The My Games folder of the global game INIs: Documents\My Games\Skyrim Special Edition, or the GOG / Epic /
    /// MS Store / VR edition's folder that holds them (GameFolders.IniFolder).</summary>
    public static string MyGames(Mo2.Instance? inst = null) => GameFolders.IniFolder(inst);
}
