namespace Concord.Desktop.Bridge;

/// <summary>The web pages the window opens in the default browser (DESIGN 8 "openExternal"): https only, these hosts only,
/// no user name or port in the address. Every other link the page asks for is refused.</summary>
public static class Links
{
    public static readonly IReadOnlySet<string> Hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "www.nexusmods.com", "nexusmods.com", "github.com", "loot.github.io", "dotnet.microsoft.com",
        // the download pages Concord itself names (setup checklist: SKSE; tools list: ffmpeg, 7-Zip), else their link is refused
        "skse.silverlock.org", "ffmpeg.org", "www.7-zip.org",
        // Your tools' Get links (toolscheck020): git, and the Creation Kit (with the Papyrus compiler) on Steam
        "git-scm.com", "store.steampowered.com",
        // where a symptom's rules are known from (rules/symptoms.json): the console, the game's settings, combat styles, the
        // guides of STEP, the Nexus forums, and saved copies of pages that are gone
        "en.uesp.net", "geck.uesp.net", "stepmodifications.org", "forums.nexusmods.com", "web.archive.org",
    };

    public static bool IsAllowed(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0) return false;
        if (!Hosts.Contains(u.IdnHost)) return false;
        uri = u;
        return true;
    }
}
