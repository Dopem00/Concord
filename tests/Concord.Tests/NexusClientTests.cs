using System.Net;
using System.Text.RegularExpressions;
using Concord.Core.Steward.Catalog;
using Concord.Core.Steward.Wham;
using Concord.Core.Update;
using Concord.Core.Util;

namespace Concord.Tests;

/// <summary>Nexus asks every program to say its name and its version with each question. Nothing here asks Nexus.</summary>
public static class NexusClientTests
{
    private sealed class Ear : HttpMessageHandler
    {
        public HttpRequestMessage? Heard;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Heard = r;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    [Test]
    public static void Every_question_to_Nexus_says_who_asks()
    {
        var ear = new Ear();
        using (var http = NexusClient.New("test", TimeSpan.FromSeconds(5), ear))
            http.PostAsync("https://nexus.invalid/graphql", new StringContent("{}")).GetAwaiter().GetResult();
        string One(string name) => string.Join("|", ear.Heard!.Headers.GetValues(name));
        Assert.Equal("Concord", One("Application-Name"), "its name");
        Assert.True(Regex.IsMatch(One("Application-Version"), @"^\d+\.\d+\.\d+$"), "its version: " + One("Application-Version"));
        Assert.Equal("Concord-test/1.0", One("User-Agent"), "the user agent as before");
        Assert.False(ear.Heard!.Headers.Contains("apikey") || ear.Heard.Headers.Authorization != null, "no key");
    }

    /// <summary>The updates and the search for patches (NexusLive), the search (NexusLookup), the saved pages (LiveSource).</summary>
    [Test]
    public static void All_the_places_that_ask_Nexus_use_it()
    {
        using var updates = NexusLive.Client();
        foreach (var (where, http) in new[] { ("updates", updates), ("lookup", NexusLookup.Http.Value), ("catalog", new LiveSource().Client) })
        {
            Assert.Equal("Concord", http.DefaultRequestHeaders.GetValues("Application-Name").Single(), where + ": its name");
            Assert.Equal(NexusClient.Version, http.DefaultRequestHeaders.GetValues("Application-Version").Single(), where + ": its version");
            Assert.Equal($"Concord-{where}/1.0", http.DefaultRequestHeaders.UserAgent.ToString(), where + ": the user agent as before");
        }
    }
}
