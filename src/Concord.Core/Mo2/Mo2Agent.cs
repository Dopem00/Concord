using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Concord.Core.Mo2;

/// <summary>A running MO2 that answers MO2 Agent Control requests (its PROTOCOL.md, version 1): one JSON request, one JSON
/// reply. The install queue talks to MO2 through this; tests give a fake.</summary>
public interface IMo2Agent
{
    /// <summary>One request; the reply object (ok, error, refused, ...). An unreachable MO2 throws IOException.</summary>
    JsonObject Send(string cmd, JsonObject? args, TimeSpan timeout);
}

/// <summary>The loopback client: reads &lt;instance&gt;\plugins\data\ApocryphaAgentControl\channel.json (port, this MO2 run's
/// token, its pid) and sends one line to 127.0.0.1, never another host. The user's own yes for a write while MO2 is in
/// use (the plugin's confirm) is passed only when the user gave one.</summary>
public sealed class Mo2AgentClient(int port, string token, string? confirm) : IMo2Agent
{
    public const string ChannelFile = @"plugins\data\ApocryphaAgentControl\channel.json";

    /// <summary>The client for the MO2 running on this instance, or null and why not.</summary>
    public static (Mo2AgentClient? Client, string Why) Connect(string instance, string? confirm)
    {
        var path = Path.Combine(instance, ChannelFile);
        JsonObject? ch;
        try { ch = JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return (null, $"no MO2 Agent Control channel ({path}): start MO2 on this instance with the MO2 Agent Control plugin");
        }
        if (ch?["host"]?.ToString() != "127.0.0.1") return (null, $"{path} names another host than 127.0.0.1: refused");
        if (ch["port"] is not JsonValue pv || !pv.TryGetValue<int>(out var port) || ch["token"]?.ToString() is not { Length: > 0 } token)
            return (null, $"{path} holds no port or token");
        if (ch["pid"] is JsonValue pidv && pidv.TryGetValue<int>(out var pid) && !Alive(pid))
            return (null, $"the MO2 that wrote {path} (pid {pid}) is not running: start MO2 on this instance");
        return (new Mo2AgentClient(port, token, confirm), "");
    }

    private static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    public JsonObject Send(string cmd, JsonObject? args, TimeSpan timeout)
    {
        var req = new JsonObject { ["token"] = token, ["cmd"] = cmd, ["args"] = args?.DeepClone() ?? new JsonObject() };
        if (confirm is { Length: > 0 }) req["confirm"] = confirm;
        using var tcp = new TcpClient();
        tcp.ReceiveTimeout = tcp.SendTimeout = (int)Math.Min(int.MaxValue, timeout.TotalMilliseconds);
        tcp.Connect("127.0.0.1", port);
        using var s = tcp.GetStream();
        s.Write(Encoding.UTF8.GetBytes(req.ToJsonString() + "\n"));
        var buf = new MemoryStream();
        var part = new byte[65536];
        while (true)
        {
            var n = s.Read(part, 0, part.Length);
            if (n <= 0) break;
            buf.Write(part, 0, n);
            if (Array.IndexOf(part, (byte)'\n', 0, n) >= 0) break;
        }
        var line = Encoding.UTF8.GetString(buf.ToArray()).Split('\n')[0];
        if (line.Length == 0) throw new IOException($"MO2 closed the connection without an answer to {cmd}");
        return JsonNode.Parse(line) as JsonObject ?? throw new IOException($"MO2's answer to {cmd} is no JSON object");
    }
}
