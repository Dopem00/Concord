using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Concord.Desktop.Bridge;

/// <summary>The page &lt;-&gt; host messages (window.chrome.webview.postMessage / PostWebMessageAsJson). One JSON object
/// per message, versioned by "v". Three shapes:
///   page -> host request:  {"v":1, "id":"p7", "type":"run", ...fields}
///   host -> page reply:    {"v":1, "re":"p7", "ok":true, "data":{...}}  or  {"v":1, "re":"p7", "ok":false, "error":{"code","message"}}
///   host -> page event:    {"v":1, "event":"run.progress", "data":{...}}
/// The request types and events are listed in PROTOCOL.md beside this project; Types and Events below are the code's list.</summary>
public static class Protocol
{
    public const int Version = 1;

    /// <summary>Every request type the host answers. Anything else gets the error "unknown-type".</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>
    {
        "hello", "settings.get", "settings.set", "settings.pickTool", "settings.clearTool", "settings.toolOff", "workspace.use",
        "run", "run.preview", "stop", "runs.current", "runs.history", "runs.remember", "runs.keep", "confirm.request",
        "read", "list", "openExternal", "openPath", "pickFolder", "drop.route", "mo2.selectedProfile", "tools.open",
        "logs.where", "logs.pick", "logs.reset", "pickFile",
        "own.show", "own.do", "own.close",
    };

    /// <summary>Every event the host sends without being asked.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string>
    {
        "run.started", "run.output", "run.progress", "run.waiting", "run.exit", "files.changed", "settings.changed",
        "drag.over", "drag.leave", "drop", "open",
    };

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string Reply(string? id, object? data) =>
        new JsonObject { ["v"] = Version, ["re"] = id, ["ok"] = true, ["data"] = ToNode(data) }.ToJsonString();

    public static string Error(string? id, string code, string message) =>
        new JsonObject { ["v"] = Version, ["re"] = id, ["ok"] = false, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();

    public static string Event(string name, object? data) =>
        new JsonObject { ["v"] = Version, ["event"] = name, ["data"] = ToNode(data) }.ToJsonString();

    public static JsonNode? ToNode(object? data) => data switch
    {
        null => null,
        JsonNode n => n,
        _ => JsonSerializer.SerializeToNode(data, data.GetType(), Json),
    };
}

/// <summary>A request the page sent, parsed. Bad JSON, a wrong version or a missing type becomes a BridgeError.</summary>
public sealed class Request
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required JsonObject Body { get; init; }

    public static Request Parse(string json)
    {
        JsonObject o;
        try { o = JsonNode.Parse(json) as JsonObject ?? throw new BridgeError("bad-message", "a message must be a JSON object"); }
        catch (JsonException e) { throw new BridgeError("bad-message", "not JSON: " + e.Message); }
        if (o["v"]?.GetValueKind() != JsonValueKind.Number || o["v"]!.GetValue<int>() != Protocol.Version)
            throw new BridgeError("bad-version", $"this window speaks protocol version {Protocol.Version}");
        var id = o["id"]?.GetValueKind() == JsonValueKind.String ? o["id"]!.GetValue<string>() : throw new BridgeError("bad-message", "a request needs a string id");
        var type = o["type"]?.GetValueKind() == JsonValueKind.String ? o["type"]!.GetValue<string>() : throw new BridgeError("bad-message", "a request needs a string type");
        return new Request { Id = id, Type = type, Body = o };
    }

    public string? Str(string name) => Body[name]?.GetValueKind() == JsonValueKind.String ? Body[name]!.GetValue<string>() : null;

    public string Need(string name) => Str(name) ?? throw new BridgeError("bad-field", $"'{Type}' needs the text field '{name}'");

    public bool Bool(string name) => Body[name]?.GetValueKind() == JsonValueKind.True;

    public List<string> Strings(string name)
    {
        if (Body[name] is not JsonArray a) throw new BridgeError("bad-field", $"'{Type}' needs the list '{name}'");
        return a.Select(n => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : throw new BridgeError("bad-field", $"'{name}' holds text only")).ToList();
    }
}

/// <summary>An error with a stable code the page maps to plain words (DESIGN 4.7); the message is the technical detail.</summary>
public sealed class BridgeError(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
