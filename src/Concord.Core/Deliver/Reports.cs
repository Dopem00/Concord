using System.Text;
using Concord.Core.Decide;
using Concord.Core.Map;

namespace Concord.Core.Deliver;

/// <summary>The three files a delivery ends with (rule B16 / A6):
///   MANUAL.md  what no file can carry: one-time steps, button presses, settings to set by hand (with reasons)
///   FLAGS.md   every place Concord overrode the user's own value, every open question, every patch still needed
///   REPORT.md  what was built, by which route, and the verification results</summary>
public static class Reports
{
    public static string Manual(DeliveryOptions opt, List<DeliveryItem> items, List<BuildResult> results, List<Adapter> adapters,
        bool memBuilt, bool recBuilt, int live = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Manual list").AppendLine();
        sb.AppendLine("What Concord's files cannot carry. Work through it once, on a NEW game, in this order.").AppendLine();
        sb.AppendLine("## 1. Once, at the start");
        var step = 0;
        if (memBuilt) sb.AppendLine($"{++step}. F1 > SKSE Menu Framework > MCM Memory > Profile: check that **{opt.ProfileName}** is active (Concord made it active), then **Restore Now** (or keep Automatic restore on for every new game).");
        if (recBuilt) sb.AppendLine($"{++step}. MCM > MCM Recorder > play **{opt.RecordingName}** and confirm. Steps it cannot find are listed in its log and below.");
        var patchedFiles = results.SelectMany(r => r.Delivered).Where(i => i.Route == "config").Select(i => i.S.Row.File!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var a in adapters.Where(a => patchedFiles.Contains(a.File, StringComparer.OrdinalIgnoreCase) && a.Button != null))
            sb.AppendLine($"{++step}. **{a.Mod}**: {a.Button} (reads `{a.File}`){(a.Note != null ? " - " + a.Note : "")}");
        foreach (var i in items.Where(i => i.Route == "action"))
            sb.AppendLine($"{++step}. **{i.S.Row.MenuName ?? i.S.Row.Menu}** > {i.S.Row.Page ?? "?"} > press **{i.S.Row.Label}** once - {i.S.Reason}");
        if (step == 0) sb.AppendLine("Nothing.");

        var byHand = items.Where(i => i.Route == "manual").Select(i => (i.S, Why: i.Detail ?? ""))
            .Concat(results.SelectMany(r => r.Failed).Select(f => (f.Item.S, Why: f.Why))).ToList();
        sb.AppendLine().AppendLine($"## 2. Settings to set by hand ({byHand.Count})");
        if (live > 0)
            sb.AppendLine().AppendLine($"{live} of the MCM options below can be set for you: with Concord Companion and MCM Bridge enabled in the new " +
                                       "profile and a save loaded, run `concord live apply staging\\delivery\\live-apply.json` (a dry run), then " +
                                       "the same with `--write`. Its result says which it set; set the rest by hand.");
        foreach (var mod in byHand.GroupBy(x => x.S.Row.Mod).OrderBy(g => g.Key))
        {
            sb.AppendLine().AppendLine($"### {mod.Key}");
            foreach (var x in mod.OrderBy(x => x.S.Row.Menu).ThenBy(x => x.S.Row.Page).ThenBy(x => x.S.Row.Section))
            {
                var r = x.S.Row;
                var where = r.Source == "mcm" ? $"MCM {r.MenuName ?? r.Menu} > {r.Page ?? "?"}{(r.Section != null ? " > " + r.Section : "")} > **{r.Label}**"
                    : $"`{r.File}` [{r.Key}]";
                sb.AppendLine($"- {where}: **{Settings.SettingsPage.Shown(r, x.S.Final)}** (now {Settings.SettingsPage.Shown(r, r.Live) ?? "?"}) - {Extract.Secrets.Hide(x.S.Reason ?? "")}  _({x.Why})_");
            }
        }
        return sb.ToString();
    }

    public static string Flags(List<FinalSetting> finals, IEnumerable<JobDecision> jobs, IEnumerable<BankQuestion> open,
        Dictionary<string, int> undecided, IReadOnlyList<JobSwitch>? switches = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Flags - decisions worth your yes or no").AppendLine();
        var ov = finals.Where(f => f.Flag).ToList();
        sb.AppendLine($"## Your own value overridden ({ov.Count})");
        sb.AppendLine("Rule A3: your value wins unless one of your answers, a job's ownership or a rule requires otherwise. These are the exceptions.");
        foreach (var f in ov.OrderBy(f => f.Row.Mod))
            sb.AppendLine(f.Row.Source == "mcm"
                ? $"- **{f.Row.Mod}** MCM {f.Row.MenuName ?? f.Row.Menu} > {f.Row.Page ?? "?"} > {f.Row.Label}: **{Settings.SettingsPage.Shown(f.Row, f.Final)}** - {f.Reason} [{f.Source}]"
                : $"- **{f.Row.Mod}** `{f.Row.File}` [{f.Row.Key}]: **{Settings.SettingsPage.Shown(f.Row, f.Final)}** - {f.Reason} [{f.Source}]");
        var notDone = (switches ?? []).Where(s => s.State is "missing" or "unresolved" or "other").ToList();
        sb.AppendLine().AppendLine($"## Job switches not carried out ({notDone.Count})");
        sb.AppendLine("A job decision switches these features off (or hands them over); the setting decisions do not do it yet, so the mods still overlap.");
        foreach (var s in notDone) sb.AppendLine($"- [{s.State}] {s.Job}: **{s.Mod}** / {s.Feature} via {s.Control} - {s.Detail}");
        var patches = jobs.SelectMany(j => j.Others.Where(o => o.Action == "patch").Select(o => (j.Job, o))).ToList();
        sb.AppendLine().AppendLine($"## Patches needed ({patches.Count})");
        foreach (var (job, o) in patches) sb.AppendLine($"- {job}: **{o.Mod}** / {o.Feature} - {o.Why}");
        var asked = jobs.Where(j => j.Status == "asked").ToList();
        var openList = open.ToList();
        sb.AppendLine().AppendLine($"## Open questions ({openList.Count})");
        foreach (var q in openList) sb.AppendLine($"- `{q.Id}` {q.Text} ({string.Join(" / ", q.Options)})");
        foreach (var j in asked) sb.AppendLine($"- job **{j.Job}** waits for an answer: {j.Summary}");
        sb.AppendLine().AppendLine($"## Settings still undecided ({undecided.Values.Sum()})");
        foreach (var (mod, n) in undecided.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value)) sb.AppendLine($"- {mod}: {n}");
        return sb.ToString();
    }

    public static string Report(DeliveryOptions opt, List<DeliveryItem> items, List<BuildResult> results, int settings, int decided)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Delivery report - {DateTime.Now:yyyy-MM-dd HH:mm}").AppendLine();
        sb.AppendLine($"Config mod **{opt.ConfigModName}** (top priority) - MCM Memory profile **{opt.ProfileName}**" +
                      (opt.UseRecorder ? $" - MCM Recorder recording **{opt.RecordingName}**" : "")).AppendLine();
        sb.AppendLine($"- settings: {settings:N0}, decided {decided:N0}");
        foreach (var g in items.GroupBy(i => i.Route).OrderBy(g => g.Key)) sb.AppendLine($"- route {g.Key}: {g.Count()}");
        var delivered = results.SelectMany(r => r.Delivered).Count();
        var failed = results.SelectMany(r => r.Failed).Count();
        sb.AppendLine($"- delivered by files: {delivered}; could not be built: {failed} (they are on the manual list)").AppendLine();
        sb.AppendLine("## Builders");
        foreach (var n in results.SelectMany(r => r.Notes)) sb.AppendLine("- " + n);
        sb.AppendLine().AppendLine("## Files");
        foreach (var f in results.SelectMany(r => r.Files).Distinct()) sb.AppendLine($"- `{f}`");
        return sb.ToString();
    }
}
