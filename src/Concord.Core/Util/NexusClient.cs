using System.Net.Http;

namespace Concord.Core.Util;

/// <summary>The web client for api.nexusmods.com. Nexus asks every program to say who it is: its name and its version stand in two
/// headers of their own. One place for all of Concord's questions, so that no new one forgets it.</summary>
public static class NexusClient
{
    public const string Name = "Concord";

    /// <summary>Such as "0.2.3".</summary>
    public static string Version => Live.CompanionPackage.ConcordVersion();

    /// <summary>part: which part of Concord asks (the user agent "Concord-part/1.0").</summary>
    public static HttpClient New(string part, TimeSpan timeout, HttpMessageHandler? handler = null)
    {
        var http = handler == null ? new HttpClient { Timeout = timeout } : new HttpClient(handler) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Concord-{part}/1.0");
        http.DefaultRequestHeaders.Add("Application-Name", Name);
        http.DefaultRequestHeaders.Add("Application-Version", Version);
        return http;
    }
}
