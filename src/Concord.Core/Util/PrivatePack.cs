using System.Text.Json.Nodes;

namespace Concord.Core.Util;

/// <summary>Private rules packs: rules for one user's own mods that the public build must not carry (key prefixes, DLL
/// logs, timing lines, an own lock file). A pack is a folder of JSON files: pack.json ({"name", "settings": {...}}) and
/// files named like a shipped rules file (session.json, ...) whose lists are appended to it and whose values replace
/// its values. Packs are read from CONCORD_PRIVATE_RULES (folders, ';'-separated), from every folder under
/// %LOCALAPPDATA%\Concord\private (the user's own, outside the install) and under rules\private beside concord.exe (a
/// development build; publish leaves rules\private out, so a released folder carries no pack); none present = Concord's
/// generic behaviour, nothing missing.</summary>
public static class PrivatePack
{
    /// <summary>Tests point this at their own folders (null = the environment and rules\private).</summary>
    public static IReadOnlyList<string>? Override { get; set; }

    public static IReadOnlyList<string> Folders()
    {
        if (Override != null) return Override.Where(Directory.Exists).ToList();
        var list = new List<string>();
        foreach (var d in (Environment.GetEnvironmentVariable("CONCORD_PRIVATE_RULES") ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (Directory.Exists(d)) list.Add(Path.GetFullPath(d));
        var local = UserFolders.LocalAppData();
        if (!string.IsNullOrEmpty(local) && Directory.Exists(Path.Combine(local, "Concord", "private")))
            list.AddRange(Directory.GetDirectories(Path.Combine(local, "Concord", "private")).Order(StringComparer.OrdinalIgnoreCase));
        try
        {
            var priv = Path.Combine(Map.Rules.Dir(), "private");
            if (Directory.Exists(priv))
                list.AddRange(Directory.GetDirectories(priv).Order(StringComparer.OrdinalIgnoreCase));
        }
        catch (FileNotFoundException) { }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The packs' names (pack.json "name", else the folder name), for a status line.</summary>
    public static List<string> Names() =>
        Folders().Select(f => Read(Path.Combine(f, "pack.json"))?["name"]?.GetValue<string>() ?? Path.GetFileName(f)).ToList();

    /// <summary>A setting of pack.json "settings" (the last pack that sets it wins), as text.</summary>
    public static string? Setting(string key)
    {
        string? v = null;
        foreach (var f in Folders())
            if (Read(Path.Combine(f, "pack.json"))?["settings"]?[key] is { } n)
                v = n is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : n.ToJsonString();
        return v;
    }

    public static int? IntSetting(string key) => int.TryParse(Setting(key), out var n) ? n : null;

    /// <summary>The shipped rules object with every pack's file of the same name laid over it.</summary>
    public static JsonObject Overlay(string fileName, JsonObject baseObj)
    {
        foreach (var f in Folders())
            if (Read(Path.Combine(f, fileName)) is JsonObject add) Merge(baseObj, add);
        return baseObj;
    }

    /// <summary>Lists are appended, objects merged key by key, anything else replaced; "_about" keys are kept as they were.</summary>
    public static void Merge(JsonObject into, JsonObject add)
    {
        foreach (var (k, v) in add)
        {
            if (k.StartsWith('_') || v == null) continue;
            if (into[k] is JsonArray a && v is JsonArray b)
                foreach (var x in b) a.Add(x?.DeepClone());
            else if (into[k] is JsonObject o && v is JsonObject p) Merge(o, p);
            else into[k] = v.DeepClone();
        }
    }

    private static JsonNode? Read(string file)
    {
        if (!File.Exists(file)) return null;
        try { return JsonNode.Parse(File.ReadAllText(file), documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{file}: not valid JSON ({e.Message}) - a private rules pack file"); }
    }
}
