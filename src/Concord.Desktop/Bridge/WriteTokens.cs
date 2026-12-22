using System.Security.Cryptography;
using System.Text.Json;

namespace Concord.Desktop.Bridge;

/// <summary>One-time tokens for writes (DESIGN 8, "confirm"): the page's confirm dialog asks the host for a token for one
/// exact command line, shows the change, and sends the token back with the run on the user's click. A token fits only
/// that command line, works once and expires after a few minutes, so no write runs without the dialog having asked
/// for exactly it.</summary>
public sealed class WriteTokens(TimeProvider? time = null)
{
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, (string Key, DateTimeOffset Until)> _open = [];

    private static string Key(IReadOnlyList<string> args) => JsonSerializer.Serialize(args);

    public string Issue(IReadOnlyList<string> args)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        lock (_open)
        {
            var now = _time.GetUtcNow();
            foreach (var old in _open.Where(kv => kv.Value.Until <= now).Select(kv => kv.Key).ToList()) _open.Remove(old);
            _open[token] = (Key(args), now + Life);
        }
        return token;
    }

    /// <summary>True once for a token issued for exactly these arguments and not expired; the token is gone afterwards
    /// whatever the answer (a wrong guess cannot be retried with other arguments).</summary>
    public bool Consume(string? token, IReadOnlyList<string> args)
    {
        if (string.IsNullOrEmpty(token)) return false;
        lock (_open)
        {
            if (!_open.Remove(token, out var t)) return false;
            return t.Until > _time.GetUtcNow() && t.Key == Key(args);
        }
    }
}
