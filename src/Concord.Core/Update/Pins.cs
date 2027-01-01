using System.Text;
using Concord.Core.Extract;
using Concord.Core.Util;

namespace Concord.Core.Update;

/// <summary>One pinned value: a key of a config file (INI "Section.key", JSON / YAML / TOML path as 'concord keys' shows
/// it) or, without a key, the whole file by sha256. File is a full path (the file the game or tool reads).</summary>
public sealed class Pin
{
    public string Id { get; set; } = "";
    public string File { get; set; } = "";
    public string? Key { get; set; }
    public string Value { get; set; } = "";
    public string? Why { get; set; }
    public string Date { get; set; } = "";
}

public sealed class PinFile
{
    public string Format { get; set; } = "concord-pins/1";
    public List<Pin> Pins { get; set; } = [];
}

/// <summary>A pin's state now: same | DRIFT (another value) | gone (no file, or no such key).</summary>
public sealed record PinState(Pin Pin, string State, string? Now);

/// <summary>Pins (concord pin add | list | check | drop): values we decided in files that the game or a tool REWRITES
/// without any update (a shader preset's SettingsUser.json rewritten at launch, a preset pack's order) - unlike redo
/// records, which say what an update undid. 'pin check' after a launch names every drift. Store:
/// &lt;workspace&gt;\decisions\pins.json. Reads only, but for that file.</summary>
public static class Pins
{
    public static string FileFor(string workspaceRoot) => Path.Combine(workspaceRoot, "decisions", "pins.json");

    public static PinFile Load(string workspaceRoot) => Json.Read<PinFile>(FileFor(workspaceRoot)) ?? new PinFile();

    public static void Save(string workspaceRoot, PinFile f) => Json.Write(FileFor(workspaceRoot), f);

    /// <summary>The value now: the key's value, or the file's sha256 without a key; null when the file or key is gone.</summary>
    public static string? Current(string file, string? key)
    {
        if (!System.IO.File.Exists(file)) return null;
        SkyrimNet.SnFiles.Openable(file);
        if (key == null) return Verify.Ledger.Sha256(file);
        var text = ExtractContext.ReadText(file);
        var k = ConfigExtractor.Keys(Path.GetExtension(file), text).LastOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return k?.Value;
    }

    private const string NoSecret = "this is a password or a key, and Concord does not keep or compare one. Pin the whole file instead (without --key)";

    /// <summary>A new pin of the value the file holds now (or the value given, when the file is to be set to it).</summary>
    public static Pin Add(PinFile f, string file, string? key, string? value, string? why)
    {
        var now = value ?? Current(file, key) ?? throw new InvalidOperationException(key == null ? $"no file {file}" : $"{file} has no key '{key}' ('concord keys {file}' lists them)");
        if (Secrets.IsMask(value)) throw new InvalidOperationException(Secrets.MaskWish);
        if (why != null && Secrets.Hide(why) != why) throw new InvalidOperationException("the reason holds something that looks like a password or a key. Write it without the value");
        if (key != null && Secrets.Is(key, now)) throw new InvalidOperationException(NoSecret);
        var n = f.Pins.Select(p => int.TryParse(p.Id.TrimStart('p'), out var i) ? i : 0).DefaultIfEmpty(0).Max() + 1;
        var pin = new Pin { Id = "p" + n, File = Path.GetFullPath(file), Key = key, Value = now, Why = why, Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
        f.Pins.RemoveAll(p => p.File.Equals(pin.File, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        f.Pins.Add(pin);
        return pin;
    }

    public static List<PinState> Check(PinFile f) => f.Pins.Select(p =>
    {
        string? now;
        if (SkyrimNet.SnFiles.ClosedFile(p.File)) return new PinState(p, "closed", null);
        // pinned by an older Concord, or a password by now
        if (p.Key != null && Secrets.Is(p.Key, p.Value)) return Closed(p);
        try { now = Current(p.File, p.Key); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { now = null; }
        if (p.Key != null && Secrets.IsMask(now)) return Closed(p);
        return new PinState(p, now == null ? "gone" : now == p.Value ? "same" : "DRIFT", now);
    }).ToList();

    private static PinState Closed(Pin p) =>
        new(new Pin { Id = p.Id, File = p.File, Key = p.Key, Value = Secrets.Mask, Why = p.Why, Date = p.Date }, "closed", null);

    public static string Line(PinState s) =>
        $"{s.Pin.Id} [{s.State}] {Path.GetFileName(s.Pin.File)}{(s.Pin.Key != null ? " " + s.Pin.Key : " (whole file)")}: pinned {Short(s.Pin.Value)}" +
        (s.State == "DRIFT" ? $", now {Short(s.Now)}" : s.State == "gone" ? ", now missing" : s.State == "closed" ? ", not compared: Concord does not read passwords or keys" : "") + (s.Pin.Why != null ? $" - {Secrets.Hide(s.Pin.Why)}" : "");

    private static string Short(string? v) => v == null ? "?" : v.Length == 64 && v.All(char.IsAsciiHexDigit) ? v[..12] : v.Length > 60 ? v[..60] + "..." : v;

    public static string Render(IReadOnlyList<PinState> states)
    {
        var sb = new StringBuilder("# Pins\n\n").AppendLine($"{states.Count(s => s.State == "DRIFT")} drift, {states.Count(s => s.State == "gone")} gone, {states.Count(s => s.State == "same")} same{(states.Count(s => s.State == "closed") is > 0 and var closed ? $", {closed} not compared" : "")}.").AppendLine();
        sb.AppendLine("| id | state | file | key | pinned | now | why | since |").AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var s in states.OrderBy(s => s.State == "same"))
            sb.AppendLine($"| {s.Pin.Id} | {s.State} | {s.Pin.File} | {s.Pin.Key ?? "(whole file)"} | {Short(s.Pin.Value)} | {Short(s.Now)} | {(s.Pin.Why is { } why ? Secrets.Hide(why).Replace("|", "/") : null)} | {s.Pin.Date} |");
        return sb.ToString();
    }
}
