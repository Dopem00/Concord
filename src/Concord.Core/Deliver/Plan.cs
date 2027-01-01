using Concord.Core.Decide;
using Concord.Core.Util;

namespace Concord.Core.Deliver;

/// <summary>A mod's import / settings file quirks (rule B17), per workspace (decisions\adapters.json): which button reads
/// the file in game, whether the file must be complete, and notes such as "never press X". Code writes mod / file /
/// button for the files a menu reads back only through one of its options (DeliveryPlan.FromMenus); Claude adds
/// completeness (null = not judged yet) and the files code cannot see. Delivery adds the button press to the manual list
/// whenever it patches that file.</summary>
public sealed record Adapter(string Mod, string File, string? Button, string? Completeness, string? Note);

/// <summary>One change on its way to the game. Route: mcm-memory | mcm-recorder | config | game-ini | live | manual | action.</summary>
public sealed record DeliveryItem(FinalSetting S, string Route, string? Detail);

public sealed class DeliveryOptions
{
    public bool UseMcmMemory { get; init; } = true;
    public bool UseRecorder { get; init; }
    public required string ConfigModName { get; init; }
    public required string ProfileName { get; init; }
    public required string RecordingName { get; init; }
}

public static class DeliveryPlan
{
    public static string AdaptersFile(Work.Workspace ws) => Path.Combine(ws.DecisionsDir, "adapters.json");

    public static List<Adapter> Adapters(Work.Workspace ws) => Json.Read<List<Adapter>>(AdaptersFile(ws)) ?? [];

    /// <summary>The adapters code can name: every JsonUtil file a menu writes and reads back only when one of its options
    /// is pressed (the sheet's FileRole menu-export), with the option whose handler runs the reading function (or whose
    /// state reads it). Button null = the read happens in a shared handler (OnOptionSelect) code cannot tie to one
    /// option. Completeness stays null: whether the import resets missing keys is Claude's call.</summary>
    public static List<Adapter> FromMenus(IReadOnlyDictionary<string, Extract.ModCatalog> catalogs)
    {
        var list = new List<Adapter>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (mod, cat) in catalogs.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            foreach (var m in cat.McmMenus)
                foreach (var f in m.Files ?? [])
                {
                    if (f.ReadBy.Count == 0 || Sheets.ReadsOnItsOwn(f) || !seen.Add(f.Path)) continue;
                    // a function that writes the file too is the export (Wartimes' SaveSettings reads a key back), not the import
                    var reading = f.ReadBy.Where(r => !f.WrittenBy.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } only ? only : f.ReadBy;
                    var readers = reading.Select(r => r.Split('.').Last()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var states = reading.Where(r => r.Contains('.')).Select(r => r[..r.LastIndexOf('.')]).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var buttons = m.Options.Where(o => o.Kind != "header" &&
                            (o.Writes?.Any(w => w.EndsWith("()") && w[..^2].All(c => char.IsLetterOrDigit(c) || c == '_') && readers.Contains(w[..^2])) == true ||
                             o.Id is { } id && id.StartsWith("state:", StringComparison.Ordinal) && states.Contains(id[6..])))
                        .Select(o => $"{m.DisplayName ?? m.Name} > {o.Page ?? "?"} > press \"{o.Text ?? o.RawText}\"")
                        .Distinct().ToList();
                    list.Add(new Adapter(mod, f.Path, buttons.Count > 0 ? string.Join(" or ", buttons) : null, null,
                        buttons.Count > 0 ? null : $"code: the menu reads it back in {string.Join(", ", f.ReadBy)} - the option that runs it was not found; name the button"));
                }
        return list;
    }

    /// <summary>Adds the adapters code names (FromMenus) for files decisions\adapters.json has no entry for; never changes
    /// an existing entry. Returns the added ones (written unless dryRun).</summary>
    public static List<Adapter> StoreFromMenus(Work.Workspace ws, IReadOnlyDictionary<string, Extract.ModCatalog> catalogs, bool dryRun)
    {
        static string Norm(string p) => p.Replace('\\', '/').Trim('/').ToLowerInvariant();
        var have = Adapters(ws);
        var known = have.Select(a => Norm(a.File)).ToHashSet();
        var added = FromMenus(catalogs).Where(a => !known.Contains(Norm(a.File))).ToList();
        if (!dryRun && added.Count > 0) Json.Write(AdaptersFile(ws), have.Concat(added).ToList());
        return added;
    }

    /// <summary>Routes every decided change (outcome set / override). MCM options go to MCM Memory when MCM Memory has
    /// captured the option (so its identity is exact), else to MCM Recorder when chosen, else to the manual list; buttons
    /// become a Recorder click or a manual one-time action; MCM Helper options and settings files become file patches.</summary>
    public static List<DeliveryItem> Build(IEnumerable<FinalSetting> finals, DeliveryOptions opt)
    {
        var items = new List<DeliveryItem>();
        foreach (var f in finals.Where(f => f.Outcome is "set" or "override"))
        {
            var r = f.Row;
            // decided in an older Concord, or with the mask copied from a page: a hand has to set it
            if (Settings.SettingsPage.WhyNot(r, f.Final) != null) { items.Add(new DeliveryItem(f, "manual", "a password or a key. Set it in the mod's own menu")); continue; }
            switch (r.Source)
            {
                case "mcmhelper":
                case "config":
                    // a file a menu reads back only through its import option: patching it is half the job
                    items.Add(new DeliveryItem(f, "config", $"{r.File} : {r.Key}" +
                        (r.Notes?.Contains("press its import", StringComparison.Ordinal) == true ? " - then press the menu's import / load option once" : "")));
                    break;
                case "native":
                    // a menu the mod's DLL draws and keeps the values of (SeverActions' Shift+8 menu)
                    items.Add(new DeliveryItem(f, "manual", $"set \"{r.Label}\" in {r.MenuName}"));
                    break;
                case "gameini":
                    // the game INIs live in the new MO2 profile: patched copies go into it (Builders.GameInis)
                    items.Add(new DeliveryItem(f, "game-ini", $"[{r.Page}] {r.Label} in the new profile's {r.File}"));
                    break;
                case "mcm" when r.Kind == "text":
                    if (!(f.Final?.Equals("press", StringComparison.OrdinalIgnoreCase) ?? false)) break;
                    items.Add(opt.UseRecorder
                        ? new DeliveryItem(f, "mcm-recorder", "click")
                        : new DeliveryItem(f, "action", "press once"));
                    break;
                case "mcm":
                    var captured = r.LiveFrom?.StartsWith("MCM Memory") == true;
                    items.Add(captured && opt.UseMcmMemory ? new DeliveryItem(f, "mcm-memory", r.LiveFrom)
                        : opt.UseRecorder ? new DeliveryItem(f, "mcm-recorder", captured ? null : "not captured by MCM Memory")
                        : new DeliveryItem(f, "manual", captured ? "MCM Memory not used" : "not captured by MCM Memory - open this MCM page once with automatic backup on, then rebuild"));
                    break;
            }
        }
        return items;
    }
}
