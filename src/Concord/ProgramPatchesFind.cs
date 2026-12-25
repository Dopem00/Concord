// Part of Concord. Copyright (C) 2026 Dopem.
// Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.

using System.Globalization;
using System.Text.Json;
using Concord.Core.Mo2;
using Concord.Core.Steward.PatchSearch;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Cli;

/// <summary>concord patches find A B [C ...] [--online] [--refresh] [--json] (0.2.3): patches between two or more mods of the
/// list, on this PC first, then on Nexus. Nexus is asked only when the Internet setting is Allow, with --online (a yes for
/// this one search), or after a yes to the question here; its answers are kept for a day. Installs nothing.
/// -> state\find-patches.json</summary>
public static partial class Program
{
    /// <summary>One question to Nexus' public lookup; tests put their own answers here.</summary>
    internal static Func<string, string?> PatchesFindNexus = Concord.Core.Update.NexusLive.Http;
    internal static Action<TimeSpan> PatchesFindWait = t => Thread.Sleep(t);
    /// <summary>Asks the user at the keyboard; null = nobody can answer (an AI app, a script).</summary>
    internal static Func<string, bool?> PatchesFindAsk = AskAtTheKeyboard;

    private const int PatchesFindShown = 9, PatchesFindDoubtful = 3;

    private static bool? AskAtTheKeyboard(string question)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected) return null;
        Console.Write(question + " [y/N] ");
        return Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
    }

    /// <summary>The window's Internet setting is "allow".</summary>
    private static bool InternetAllowed()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Offline.WindowSettingsFile));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("internet", out var i) &&
                   i.ValueKind == JsonValueKind.String && i.GetString() == "allow";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    /// <param name="words">the mods, as the user wrote them</param>
    private static int RunPatchesFind(Workspace ws, List<string> words, Dictionary<string, string> o, DateTime now)
    {
        var inst = new Instance(ws.Config.Instance);
        var pc = new FindPatches.Pc(inst, ws.OpenProfile(inst));
        var mods = new List<PickedMod>();
        foreach (var w in words)
        {
            var (mod, close) = pc.Pick(w);
            if (mod == null)
                return Fail(close.Count > 0 ? $"'{w}' fits more than one mod: {string.Join(" | ", close)}. Write the whole name." : $"no mod '{w}' in this list. Use its name in Mod Organizer.");
            if (mods.All(m => m.Name != mod.Name)) mods.Add(mod);
        }
        if (mods.Count < 2) return Fail("name two or more different mods: concord patches find \"MOD A\" \"MOD B\"");
        if (mods.Count > FindPatches.MaxMods) return Fail($"at most {FindPatches.MaxMods} mods in one search");

        var cache = PatchFacts.CacheFor(ws, mods);
        var facts = PatchFacts.Load(cache);
        var nexus = "saved";
        if (facts == null || !facts.Fresh(now) || o.ContainsKey("refresh"))
        {
            nexus = Offline.On ? "no" : o.ContainsKey("online") || InternetAllowed() ||
                PatchesFindAsk($"Ask Nexus Mods about these {mods.Count} mods? Their names and page numbers are sent, no account.") == true ? "asked" : "ask";
            if (nexus == "asked")
            {
                var got = PatchFacts.Ask(mods, pc.Names, PatchesFindNexus, PatchesFindWait, now, m => Console.Error.WriteLine($"asking Nexus: {m}"));
                if (got == null) nexus = "silent";
                // half an answer does not replace a whole one from before
                else if (got.Partial && facts is { Partial: false }) nexus = "silent";
                else
                {
                    facts = got;
                    Kept(cache, () => Json.Write(cache, got), "The answers of Nexus could not be kept for the next search");
                }
            }
        }
        var r = FindPatches.Build(pc, mods, facts, nexus, Concord.Core.Deps.SkseDlls.Versions(inst).Runtime, now);
        var file = FindPatches.FileFor(ws);
        // not kept is an error at the end too: the window draws the file, and must not draw an older one
        var kept = Kept(file, () => Json.Write(file, r));
        if (o.ContainsKey("json")) { Console.WriteLine(JsonSerializer.Serialize(r, Json.Options)); return kept ? 0 : 1; }

        Console.WriteLine(r.Say);
        var n = 0;
        // a few doubtful ones are enough next to better ones
        var good = r.Found.Where(f => f.Sure != "doubtful").Take(PatchesFindShown).ToList();
        var shown = good.Concat(r.Found.Where(f => f.Sure == "doubtful").Take(good.Count > 0 ? PatchesFindDoubtful : PatchesFindShown)).ToList();
        foreach (var f in shown)
        {
            Console.WriteLine($"  {++n}. [{f.Sure}] {f.Name}{(f.Version is { Length: > 0 } v ? $", version {v}" : "")}{(f.Date != null ? $" ({f.Date})" : "")}" +
                (f.PageName != null && f.PageName != f.Name ? $" - {f.PageName}" : "") + (f.Author is { Length: > 0 } a ? $" by {a}" : ""));
            Console.WriteLine($"     For: {string.Join(" + ", f.For)}. {f.Why}{(f.Doubt != null ? " " + f.Doubt : "")}");
            Console.WriteLine($"     {string.Join(" ", new[] { f.StateSay, f.Game is "unsaid" or "" ? "" : f.GameSay }.Where(s => s != ""))}");
            if (f.Page != null && f.State != "on") Console.WriteLine($"     {f.Page}");
        }
        if (r.Found.Count > shown.Count) Console.WriteLine($"  ... {r.Found.Count - shown.Count} more in the file");
        Console.WriteLine("Searched: " + string.Join("; ", r.Searched));
        if (r.NotSearched.Count > 0) Console.WriteLine("Not searched: " + string.Join("; ", r.NotSearched));
        if (facts != null) Console.WriteLine($"Nexus answers from {r.Asked?.Replace('T', ' ')}.");
        if (nexus == "ask") Console.WriteLine("Nexus was not asked. Ask the user; after a yes run it again with --online (a yes for this one search).");
        if (nexus == "silent") Console.WriteLine("Nexus did not answer. Try again later.");
        Console.WriteLine($"Concord downloads and turns on nothing: get a file on its page.{(kept ? $" -> {file}" : "")}");
        return kept ? 0 : 1;
    }

    /// <summary>concord patches hand MODID FILEID: gives one Nexus file to the Mod Organizer of this list. Switched off
    /// (Mo2HandOver.On) until Nexus allows it.</summary>
    private static int RunPatchesHand(Workspace ws, List<string> words)
    {
        long Id(int i) => i < words.Count && long.TryParse(words[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var plan = Mo2HandOver.For(new Instance(ws.Config.Instance), Id(0), Id(1), Mo2HandOver.Running(), Mo2HandOver.Current());
        if (plan.Exe == null) return Fail(plan.Say);
        var start = new System.Diagnostics.ProcessStartInfo(plan.Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(plan.Exe)! };
        foreach (var a in plan.Args) start.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(start);
        Console.WriteLine((plan.Starts ? "Mod Organizer is opening and gets the file. " : "Mod Organizer got the file. ") + Mo2HandOver.Before);
        return 0;
    }
}
