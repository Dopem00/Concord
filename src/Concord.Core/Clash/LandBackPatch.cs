using System.Buffers.Binary;
using System.Text;
using Concord.Core.Formats;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>The lost land as it is now, with the patch that puts it back.</summary>
public sealed class LandBackPlan
{
    public int Looked, BuiltOn;
    public List<LandBackCell> Cells = [];
    public List<string> NotChecked = [], Notes = [];
    public XfixPatchPlan Patch = new() { Port = LandBack.Port, Title = LandBack.Title, Esl = true };
    /// <summary>Why nothing can be written; null when it can.</summary>
    public string? Refusal;
    /// <summary>What each ground in the patch has to be, per part.</summary>
    internal readonly Dictionary<ulong, LandBack.Wanted> Wanted = [];
    /// <summary>The plugins the grounds are copied from.</summary>
    public readonly SortedSet<string> Sources = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A plugin that is on could not be read, or a ground could not be written: no reason to take out the patch there is.</summary>
    public bool Unsure;
}

public sealed partial class LandBack
{
    public const string Port = "land", Title = "Lost land";
    public static readonly string PatchName = XfixWrite.PatchBase(Port);

    public static string PreviewFile(string stateDir) => Path.Combine(stateDir, "land-back.json");

    /// <summary>Is this Concord's own patch? Leave it out of the list the index is opened with: the land is judged by what the
    /// other plugins say, and the file must be free to be replaced.</summary>
    public static bool IsOurs(string plugin) => plugin.StartsWith(PatchName, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- building

    public static LandBackPlan Build(PlaceIndex index, LandBackChoices choices, Action<string>? say = null)
    {
        var land = new LandBack(index);
        land.Scan(say);
        land.Answer(choices);
        land.Fit();
        var plan = new LandBackPlan { Looked = land._looked, BuiltOn = land._builtOn };
        // it may hold the ground of any cell
        if (index.NotChecked.Where(p => p.Records == null && p.Why.StartsWith("The file ", StringComparison.Ordinal)).Select(p => p.Plugin).ToList() is { Count: > 0 } shut)
            (plan.Unsure, plan.Refusal) = (true, $"{Words(shut)} could not be read, so Concord cannot tell which ground the game uses. Repair the mod or turn it off, then look again");
        land.Write(plan, say);
        plan.Cells = [.. land._cells.OrderBy(c => Array.IndexOf(States, c.State)).ThenBy(c => c.World, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.X).ThenBy(c => c.Y)];
        plan.NotChecked = [.. index.NotChecked.Select(p => $"{p.Plugin}: {p.Why}")];
        return plan;
    }

    private static readonly string[] States = [LandBackCell.Ask, LandBackCell.Back, LandBackCell.Left, LandBackCell.Kept];

    /// <summary>Puts the player's answers in. One given for other grounds is not used: the cell is asked again.</summary>
    private void Answer(LandBackChoices choices)
    {
        foreach (var s in _spots.Values)
        {
            var card = s.Out;
            if (choices.For(card.Id) is { } said)
            {
                var pick = card.Options.Find(o => o.Id.Equals(said.Pick, StringComparison.OrdinalIgnoreCase));
                if (said.Now != card.Print || pick == null)
                {
                    card.Changed = true;
                    (card.Before, card.Asked) = (card.State, card.Why);
                    card.State = LandBackCell.Ask;
                    card.Why = $"The ground changed since you chose. Look at it again.{(card.Why != null ? " " + card.Why : "")}";
                    continue;
                }
                (card.Pick, card.Before, card.Asked) = (pick.Id, card.State, card.Why);
                s.Taken = s.Choices.Find(c => c.Id == pick.Id);
                card.State = s.Taken != null ? LandBackCell.Back : LandBackCell.Kept;
                card.Why = null;
            }
            else if (card.State == LandBackCell.Back) s.Taken = s.Choices[0];
        }
    }

    // ---------------------------------------------------------------- the cells next to it

    /// <summary>The worst step at an edge the change opens or makes higher; 0 when the two grounds meet as well as before.
    /// Null for a ground: the one used now. Next to a cell whose ground is not known, the edge has to stay where it is.</summary>
    private float Tear(Spot s, float[]? mine, int side, float[]? theirs)
    {
        var (name, dx, dy) = PlaceLand.Sides[side];
        var next = (s.Cell.World, s.Cell.X + dx, s.Cell.Y + dy);
        var blind = _blind.Contains(next);
        if (!_rims.TryGetValue(s.Place, out var here) || !_rims.TryGetValue(next, out var there) && !blind) return 0;
        var back = (side + 2) % 4;
        int? hidden = null, hiddenThere = null;
        var most = 0f;
        for (var i = 0; i < PlaceLand.Side; i++)
        {
            var own = mine != null ? PlaceLand.Edge(mine, side, i) : here[side][i];
            var after = 0f;
            if (there != null)
            {
                var before = MathF.Abs(here[side][i] - there[back][i]);
                after = MathF.Abs(own - (theirs != null ? PlaceLand.Edge(theirs, back, i) : there[back][i]));
                if (after <= before + 1) after = 0;
            }
            if (blind) after = MathF.Max(after, MathF.Abs(own - here[side][i]));
            if (after < PlaceLand.Gap || after <= most) continue;
            hidden ??= _land.Hidden(s.Cell.World, s.Cell.X, s.Cell.Y, false);
            hiddenThere ??= _land.Hidden(next.World, next.Item2, next.Item3, false);
            if (PlaceLand.Drawn(hidden.Value, side, i) && PlaceLand.Drawn(hiddenThere.Value, back, i)) most = after;
        }
        return most;
    }

    private Spot? Next(Spot s, int side) =>
        _spots.GetValueOrDefault((s.Cell.World, s.Cell.X + PlaceLand.Sides[side].X, s.Cell.Y + PlaceLand.Sides[side].Y));

    private bool Blind(Spot s, int side) => _blind.Contains((s.Cell.World, s.Cell.X + PlaceLand.Sides[side].X, s.Cell.Y + PlaceLand.Sides[side].Y));

    private static float[]? Then(Spot? s) => s?.Taken is { } c ? s.Heights(c) : null;

    /// <summary>Takes every cell out that would not meet the cells next to it, until all that are left do. First those that
    /// tear against ground that stays as it is. Of two that tear against each other, the one that would not meet the other's
    /// ground of now either; both when that does not tell them apart.</summary>
    private void Fit()
    {
        while (true)
        {
            var torn = new List<(Spot Spot, int Side, float Step)>();
            void Find(bool still)
            {
                foreach (var s in _spots.Values)
                    for (var side = 0; side < 4; side++)
                        if (Then(s) is { } mine && Next(s, side) is var next && Then(next) is var theirs && theirs == null == still && Tear(s, mine, side, theirs) is > 0 and var step &&
                            (theirs == null || Tear(s, mine, side, null) > 0 || Tear(next!, theirs, (side + 2) % 4, null) == 0))
                        {
                            torn.Add((s, side, step));
                            break;
                        }
            }
            Find(still: true);
            if (torn.Count == 0) Find(still: false);
            if (torn.Count == 0) break;
            foreach (var (s, side, step) in torn)
            {
                s.Out.State = LandBackCell.Left;
                s.Out.Why = Blind(s, side) ? $"Concord cannot tell which ground the next cell has, on the {PlaceLand.Sides[side].Name} side, at {s.Cell.X + PlaceLand.Sides[side].X}, {s.Cell.Y + PlaceLand.Sides[side].Y}. The two might not meet."
                    : $"It would not meet the ground of the next cell: a step of {Metres(step)} on the {PlaceLand.Sides[side].Name} side, at {s.Cell.X + PlaceLand.Sides[side].X}, {s.Cell.Y + PlaceLand.Sides[side].Y}." +
                            (Next(s, side) is not { } next ? "" : next.Out.State == LandBackCell.Ask ? " That cell needs your choice first." : next.Taken != null && torn.Any(t => t.Spot == next) ? " Neither of the two is put back." : "");
            }
            foreach (var (s, _, _) in torn) s.Taken = null;
        }

        // what the answers open would do at the edges
        foreach (var s in _spots.Values)
            foreach (var c in s.Choices)
            {
                if (s.Heights(c) is not { } mine) continue;
                var (fits, unsure) = ("yes", false);
                for (var side = 0; side < 4; side++)
                {
                    var next = Next(s, side);
                    if (Tear(s, mine, side, Then(next)) == 0) continue;
                    fits = next != null && next.Choices.Any(o => o.Plugins.Any(p => c.Plugins.Any(q => Who(p) == Who(q))) && Tear(s, mine, side, next.Heights(o)) == 0) ? "together" : "no";
                    if (fits != "no") continue;
                    unsure = Blind(s, side);
                    break;
                }
                var option = s.Out.Options.Find(o => o.Id == c.Id)!;
                option.Fits = fits;
                if (fits == "together") option.Say += " Its edges only meet the next cells when the same mod is used there too.";
                else if (unsure) option.Say += " Concord cannot tell which ground one of the next cells has. The edges might not meet, so it cannot be put back now.";
                else if (fits == "no") option.Say += " Its edges would not meet the ground of the next cells, so it cannot be put back now.";
            }
    }

    // ---------------------------------------------------------------- the patch

    /// <summary>What a written ground has to be: per part the ground it is taken from.</summary>
    internal sealed class Wanted(Ground textures, Ground shape, Ground colour)
    {
        internal bool Is(EspRecord r, Func<uint, ulong> texture)
        {
            var got = Take(r, texture);
            return got.Odd == null && Same(Textures, got, textures) && Same(Shape, got, shape) && Same(Colour, got, colour) &&
                   (got.Normals ?? []).AsSpan().SequenceEqual(shape.Normals ?? []) && (got.Colours ?? []).AsSpan().SequenceEqual(colour.Colours ?? []);
        }
    }

    private void Write(LandBackPlan plan, Action<string>? say)
    {
        var drafts = new List<XfixPatchWriter.Draft>();
        var taken = new Dictionary<ulong, Spot>();
        foreach (var s in _spots.Values.Where(s => s.Taken != null))
        {
            if (Assemble(s, plan) is { } draft)
            {
                drafts.Add(draft);
                taken[s.Land] = s;
            }
            else Fail(s, "One of its grounds could not be read again.");
        }
        var patch = plan.Patch;
        patch.PlannedEdits = drafts.Sum(d => d.Edits.Count);
        XfixPatchWriter.Finish(_index.LoadOrder, patch, drafts, "Put back", say, Text, skip: n => XfixCommon.MakesGround(n) || Merged(n), ports: true);
        foreach (var skip in patch.Skipped)
            if (taken.Remove(skip.Record, out var s))
            {
                plan.Wanted.Remove(skip.Record);
                Fail(s, $"It cannot be written: {skip.Why}.");
            }
        // a cell that cannot be written was counted on by those next to it
        if (_failed && taken.Values.Any(s => Enumerable.Range(0, 4).Any(side => Torn(s, side))))
            plan.Refusal ??= "a cell could not be written, and the cells next to it need it";
        plan.Unsure |= _failed;
        foreach (var s in _spots.Values)
            s.Out.Say = s.Out.State switch
            {
                LandBackCell.Back => $"Comes back: {Describe(s, s.Taken!)["Use ".Length..]}",
                LandBackCell.Kept => "Stays as it is: you chose that.",
                LandBackCell.Ask => "Needs your choice.",
                _ => "Cannot be put back now.",
            };

        if (patch.Masters.Count > UdrPatchWriter.MaxMasters)
            plan.Refusal = $"the patch would need {patch.Masters.Count} other plugins, and a plugin can name {UdrPatchWriter.MaxMasters} at most. Keep the ground of some mods as it is now, then try again";
        else if (patch.Bytes.Length == 0)
            plan.Refusal ??= _spots.Values.Any(s => s.Out.State == LandBackCell.Ask) ? "there is no land to put back before you choose in the cells that ask"
                : _cells.Any(c => c.State == LandBackCell.Left) ? "none of the lost land can be put back" : _spots.Count > 0 ? "you chose to keep all land as it is now" : "no land is lost";
        if (patch.Bytes.Length == 0 || plan.Refusal != null) return;

        Notes(plan, [.. taken.Values]);
        if (Check(patch.Bytes, plan, _index) is { Count: > 0 } problems)
            plan.Refusal = "the finished patch does not pass Concord's own check: " + string.Join("; ", problems.Take(3));

        byte[]? Text(int p, uint id) => _index.Text(p, id) is not { } t ? null
            : ClashFields.Decode(UdrPatchWriter.ZString(t)) == t ? UdrPatchWriter.ZString(t) : [.. Encoding.UTF8.GetBytes(t), 0];
        bool Torn(Spot s, int side) => Then(s) is { } mine && Tear(s, mine, side, Then(Next(s, side))) > 0;
    }

    private bool _failed;

    private void Fail(Spot s, string why)
    {
        (_failed, s.Taken, s.Out.State, s.Out.Why) = (true, null, LandBackCell.Left, why);
    }

    /// <summary>The record: a whole copy where one plugin has everything wanted, else the textures' own version with the shape
    /// (and its light) and the colours of the others.</summary>
    private XfixPatchWriter.Draft? Assemble(Spot s, LandBackPlan plan)
    {
        var from = Sources(s, s.Taken!.Want).Select(i => s.All[i]).ToList();
        var records = from.Select(v => _index.Read(v.Link)).ToList();
        if (records.Contains(null)) return null;
        var fields = Fields(records[0]!);
        var touched = new HashSet<uint>();
        void Put(EspRecord r, params uint[] sigs)
        {
            fields.RemoveAll(f => sigs.Contains(f.Sig));
            foreach (var f in Fields(r).Where(f => sigs.Contains(f.Sig)))
            {
                var at = fields.FindIndex(o => Rank(o.Sig) > Rank(f.Sig));
                fields.Insert(at < 0 ? fields.Count : at, f);
            }
            foreach (var sig in sigs) touched.Add(sig);
        }
        if (from[1] != from[0]) Put(records[1]!, Vhgt, Vnml);
        if (from[2] != from[0]) Put(records[2]!, Vclr);
        if (touched.Count > 0 && fields.Find(f => f.Sig == Data) is { Data.Length: >= 4 } flags)
        {
            // which parts the record has: 1 shape, 2 colours
            var has = BinaryPrimitives.ReadUInt32LittleEndian(flags.Data) & ~3u | (fields.Any(f => f.Sig == Vhgt) ? 1u : 0) | (fields.Any(f => f.Sig == Vclr) ? 2u : 0);
            BinaryPrimitives.WriteUInt32LittleEndian(flags.Data, has);
            touched.Add(Data);
        }
        foreach (var v in from) plan.Sources.Add(_index.Plugins[v.Plugin].Name);
        plan.Wanted[s.Land] = new Wanted(Of(0), Of(1), Of(2));
        var b = records[0]!;
        var rec = new XfixPatchWriter.Rec
        {
            Sig = Land, Flags = b.Flags & ~EspRecord.FlagCompressed, FlagBits = EspRecord.FlagCompressed, Key = s.Land, Plugin = from[0].Plugin,
            FormVersion = b.FormVersion, Version2 = b.Version2, Fields = fields, Touched = touched,
        };
        return new XfixPatchWriter.Draft(rec, s.Cell.Key, s.Cell.World, 9, "",
            [.. Enumerable.Range(0, 3).Where(p => s.Taken.Want[p] != s.Now[p]).Select(p => $"ground {Parts[p]} of {Who(s.Author(p, s.Taken.Want[p]))}")]);

        Ground Of(int i) => Take(records[i]!, raw => Texture(from[i].Plugin, raw));
        static List<XfixPatchWriter.Field> Fields(EspRecord r) =>
            [.. r.Subs().Select(f => new XfixPatchWriter.Field(f.Item1, f.Item2.ToArray(), XfixPatchWriter.FidsOf(Land, f.Item1, f.Item2.Span)!))];
        static int Rank(uint sig) => sig == Data ? 0 : sig == Vnml ? 1 : sig == Vhgt ? 2 : sig == Vclr ? 3 : 4;
    }

    private void Notes(LandBackPlan plan, List<Spot> taken)
    {
        // a generated plugin that holds one of these cells, worlds or grounds has to come after the patch, and be made again
        var tools = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        // the plugins that have the cells and the worlds, for each of them
        var holders = taken.Select(s => s.Cell.Versions.Select(v => v.Plugin).ToList())
            .Concat(taken.Select(s => s.Cell.World).Distinct().Select(w => _index.All(w).Select(l => l.Plugin).ToList())).ToList();
        for (var p = 0; p < _made.Length; p++)
        {
            var name = _index.Plugins[p].Name;
            if ((ClashPatch.ToolOf(name) ?? XfixCommon.GroundTool(name) ?? (!Merged(name) ? null : name[0] is 'B' or 'b' ? "Wrye Bash" : "Mator Smash")) is not { } tool) continue;
            if (!taken.Any(s => _index.Has(p, s.Land)) && !holders.Any(h => h.Contains(p))) continue;
            if (!tools.TryGetValue(tool, out var made)) tools[tool] = made = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            made.Add(name);
        }
        foreach (var (tool, made) in tools)
        {
            var after = made.Where(n => !n.EndsWith(".esm", StringComparison.OrdinalIgnoreCase)).ToList();
            plan.Notes.Add(after.Count > 0 ? $"Put the patch before {string.Join(", ", after)} in MO2, then run {tool} again." : $"Run {tool} again after you turn the patch on.");
        }
        plan.Notes.Add("Turn the patch on in MO2 and keep it after all your other mods' plugins.");
        plan.Notes.Add("The patch holds a copy of the ground. When you update or remove one of the mods it comes from, look for lost land again and make the patch again.");
        // the cell and its world come from Concord's other patches too, where one of them has them
        var copied = holders.Select(h => h.Where(p => !XfixCommon.MakesGround(_index.Plugins[p].Name) && !Merged(_index.Plugins[p].Name)).DefaultIfEmpty(-1).Max()).ToHashSet();
        if (copied.Where(p => p >= 0).Order().Select(p => _index.Plugins[p].Name).Where(XfixCommon.IsPortPatch).ToList() is { Count: > 0 } ports)
            plan.Notes.Add($"Look for lost land again after you change or undo {string.Join(" or ", ports)}. This patch holds a copy of its cells.");
        if (taken.Any(s => Then(s) != null))
        {
            plan.Notes.Add("The ground changes its shape. If you use distant land made by xLODGen or DynDOLOD, make it again, or the far view shows the old hills.");
            plan.Notes.Add("Concord compares heights where cells meet. It does not check colours and textures there, nor the paths people walk on (navmesh). Look at these places in the game.");
        }
        plan.Notes.AddRange(plan.Patch.Notes);
    }

    /// <summary>Reads the ground records back from the plugin's bytes and compares each part with the plugin it was taken from.</summary>
    private static List<string> Check(byte[] bytes, LandBackPlan plan, PlaceIndex index)
    {
        var problems = new List<string>();
        var header = new EspRecord { Body = bytes[24..(24 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)))] };
        int[] masters = [.. header.Subs().Where(s => s.Item1 == S("MAST")).Select(s => index.LoadOrder.IndexOf(EspRecords.PluginName(s.Item2.Span)))];
        ulong Key(uint raw) => raw >> 24 is var m && m < masters.Length && masters[m] >= 0 ? XfixLoadOrder.Key(masters[m], raw) : XfixLoadOrder.None;
        var seen = new HashSet<ulong>();
        if (!EspRecords.Walk(bytes, null, r =>
            {
                if (r.Sig != Land) return;
                var key = Key(r.FormId);
                if (!plan.Wanted.TryGetValue(key, out var wanted) || !seen.Add(key)) problems.Add($"{index.Id(key)} should not be there");
                else if (!wanted.Is(r, Key)) problems.Add($"{index.Id(key)} is not the ground that was chosen");
            })) problems.Add("the plugin is not complete");
        problems.AddRange(plan.Wanted.Keys.Where(k => !seen.Contains(k)).Select(k => $"{index.Id(k)} is missing"));
        return problems;
    }

    /// <summary>Reads a written patch back: its structure and every record against the plugin it was copied from
    /// (XfixPatchVerifier), then shape, light, colours and textures of every ground.</summary>
    public static (bool Ok, List<string> Lines) Verify(string path, PlaceIndex index, LandBackPlan plan)
    {
        var r = XfixPatchVerifier.Verify(path, index.LoadOrder, plan.Patch);
        var problems = Check(File.ReadAllBytes(path), plan, index);
        var lines = r.Lines();
        lines.Add(problems.Count == 0 ? $"{Count(plan.Wanted.Count, "ground", "grounds")} compared with the plugins they were taken from: shape, light, colours and textures are the same"
            : $"{problems.Count:N0} not as planned: {string.Join("; ", problems.Take(5))}");
        return (r.Ok && problems.Count == 0, lines);
    }

    // ---------------------------------------------------------------- preview, answers, write

    /// <summary>The patch in place that Concord wrote and nobody changed since; null when there is none.</summary>
    public static XfixWriteSession? InPlace(string stateDir) =>
        XfixWrite.Changes(stateDir).FirstOrDefault(s => s.Port == Port && XfixWrite.HalfDone(s) == null && XfixWrite.Undoable(s, stateDir).Ok);

    /// <param name="overwrite">Masters, and plugins a ground is copied from, whose file is in MO2's overwrite folder.</param>
    public static LandBackPreview Preview(LandBackPlan plan, string modsDir, string stateDir, Func<string, bool> inLoadOrder, IEnumerable<string> overwrite,
        bool allowOverwrite, DateTime now)
    {
        var old = InPlace(stateDir);
        // the patch is made anew under its own name; one that was changed by hand keeps its folder and the new one gets a number
        var name = old != null ? Path.GetFileName(old.ModDir) : XfixWrite.NameFor(modsDir, Port, inLoadOrder);
        var patch = plan.Patch;
        var left = plan.Cells.Count(c => c.State == LandBackCell.Left);
        var back = plan.Cells.Where(c => c.State == LandBackCell.Back).ToList();
        var p = XfixWrite.Preview(Port, name, patch.Bytes, patch.Records.Count, patch.Edits, patch.PlannedEdits, left, 0, patch.Masters,
            back.Select(c => $"{Label(c)}: {c.Say}"), plan.Notes, overwrite, allowOverwrite, now);
        p.Title = Title;
        if (plan.Refusal != null) p.Refusal = plan.Refusal;
        var remove = patch.Bytes.Length == 0 && patch.Masters.Count <= UdrPatchWriter.MaxMasters && old != null && !plan.Unsure;
        if (remove) p.Refusal = null;
        var done = old != null && p.Refusal == null && !remove && old.Sha == p.Sha;
        if (done) p.Refusal = $"'{name}' holds all of it already. Turn it on in MO2 if it is off";
        if (XfixWrite.Changes(stateDir).FirstOrDefault(s => s.Port == Port && XfixWrite.HalfDone(s) != null) is { } half)
            p.Refusal = $"{XfixWrite.HalfDone(half)}. Take that back first: concord xfix undo {half.Id} --apply";
        if (old == null && name != PatchName) p.Notes.Add($"'{PatchName}' is there already and is not as Concord wrote it. Turn it off, or the two will clash.");
        var r = new LandBackPreview
        {
            When = now, Looked = plan.Looked, BuiltOn = plan.BuiltOn, Cells = plan.Cells, NotChecked = plan.NotChecked, Patch = p, Replaces = old?.Id, Remove = remove, Done = done,
        };
        Sum(r);
        return r;
    }

    /// <summary>Counts, mods and the sentence on top, from the cells.</summary>
    private static void Sum(LandBackPreview r)
    {
        int Of(string state) => r.Cells.Count(c => c.State == state);
        (r.Back, r.Ask, r.Kept, r.Left) = (Of(LandBackCell.Back), Of(LandBackCell.Ask), Of(LandBackCell.Kept), Of(LandBackCell.Left));
        var mods = new Dictionary<string, LandBackMod>(StringComparer.OrdinalIgnoreCase);
        LandBackMod Mod(string name) => mods.TryGetValue(name, out var m) ? m : mods[name] = new LandBackMod { Mod = name };
        foreach (var c in r.Cells.Where(c => c.Parts.Count > 0))
        {
            foreach (var m in c.Parts.SelectMany(p => p.Lost).Distinct(StringComparer.OrdinalIgnoreCase).Select(Mod))
            {
                m.Lost++;
                if (c.State == LandBackCell.Back) m.Back++;
                if (c.State == LandBackCell.Ask) m.Ask++;
                if (c.State == LandBackCell.Left) m.Left++;
            }
            Mod(c.Parts[0].TakenBy).Takes++;
        }
        r.Mods = [.. mods.Values.OrderByDescending(m => m.Lost).ThenByDescending(m => m.Takes).ThenBy(m => m.Mod, StringComparer.OrdinalIgnoreCase)];
        var lost = r.Cells.Count(c => c.Parts.Count > 0);
        var blind = r.Cells.Count - lost;
        var missed = blind > 0 ? $" {Count(blind, "cell", "cells")} could not be compared." : "";
        r.Say = lost == 0 ? $"No mod's ground is lost in the {Count(r.Looked, "cell", "cells")} with ground.{missed}"
            : $"A mod's ground is lost in {Count(lost, "cell", "cells")}. {Count(r.Back, "comes", "come")} back with the patch, {Count(r.Ask, "needs", "need")} your choice, " +
              $"{Count(r.Kept, "stays", "stay")} as you chose, {Count(r.Left - blind, "is", "are")} left out.{missed}";
    }

    /// <summary>Keeps an answer for every cell of the preview that the mod or plugin is part of, or for the named ones. keep: the
    /// ground stays as it is now; null: the answer is taken back. The cells answered; unclear gets those where the mod has more
    /// than one ground, so that its name does not say which.</summary>
    public static List<LandBackCell> Pick(LandBackPreview p, LandBackChoices choices, string? mod, IReadOnlyCollection<string> cells, string? use, DateTime now,
        List<LandBackCell>? unclear = null)
    {
        unclear ??= [];
        var asked = p.Cells.Where(c => c.Options.Count > 0).ToLookup(c => $"{c.X},{c.Y}");
        if (cells.FirstOrDefault(n => asked[n].Count() > 1) is { } two)
            throw new InvalidOperationException($"there is a cell {two} in more than one world. Name the cell by its ID instead: {string.Join(" or ", asked[two].Take(4).Select(c => $"{c.Id} ({c.World})"))}");
        var done = new List<LandBackCell>();
        foreach (var c in p.Cells.Where(c => c.Options.Count > 0))
        {
            if (cells.Count > 0 && !cells.Contains(c.Id, StringComparer.OrdinalIgnoreCase) && !cells.Contains($"{c.X},{c.Y}")) continue;
            var pick = use == LandBackChoices.Keep ? LandBackChoices.Keep : null;
            if (mod != null)
            {
                var exact = c.Options.Find(o => o.Id.Equals(mod, StringComparison.OrdinalIgnoreCase));
                var its = c.Options.FindAll(o => o.Mods.Contains(mod, StringComparer.OrdinalIgnoreCase));
                var holds = c.Parts.Any(q => q.Now.Equals(mod, StringComparison.OrdinalIgnoreCase));
                if (exact == null && its.Count == 0 && !holds) continue;
                if (use == Use && exact == null && (its.Count > 1 || c.Parts.Any(q => q.Now.Equals(mod, StringComparison.OrdinalIgnoreCase) && q.Lost.Contains(mod, StringComparer.OrdinalIgnoreCase))))
                {
                    unclear.Add(c);
                    continue;
                }
                // the mod's ground is the one used now: to use it is to keep it
                if (use == Use) pick = (exact ?? its.FirstOrDefault())?.Id ?? LandBackChoices.Keep;
            }
            if (use != null && pick == null) continue;
            choices.Set(c.Id, Label(c), pick, c.Print, now);
            // without the answer it is again what it was before
            if (pick == null && c.Before != null) (c.State, c.Say, c.Why, c.Before, c.Asked) = (c.Before, "The answer is taken back. Look again.", c.Asked, null, null);
            (c.Pick, c.Changed) = (pick, false);
            done.Add(c);
        }
        if (done.Count == 0 && unclear.Count > 0)
            throw new InvalidOperationException($"{mod} has more than one ground there. Say which one instead of the mod: {string.Join(" or ", unclear[0].Options.Where(o => o.Id != LandBackChoices.Keep).Select(o => o.Id))}, or keep the ground as it is");
        if (done.Count > 0)
        {
            Sum(p);
            p.Patch.Refusal = LookAgain;
        }
        return done;
    }

    public const string Use = "use";
    private const string LookAgain = "your choices changed; look for lost land again to see the new patch";

    public static string Label(LandBackCell c) => $"{(c.Name.Length > 0 && !c.Name.StartsWith("cell ", StringComparison.Ordinal) ? c.Name + ", " : "")}{c.World} {c.X}, {c.Y}";

    public static List<string> Lines(LandBackPreview p, int most = 40)
    {
        var l = new List<string> { p.Say };
        if (p.BuiltOn > 0) l.Add($"  In {Count(p.BuiltOn, "more cell", "more cells")} a later mod that needs the earlier one has its own ground: nothing is lost there.");
        if (p.Mods.Count > 0) l.Add("Mods (cells where the mod's ground is lost: back / your choice / left out; cells where its copy hides another's):");
        foreach (var m in p.Mods.Take(15)) l.Add($"  {m.Mod}: {m.Lost:N0} lost ({m.Back:N0} / {m.Ask:N0} / {m.Left:N0}), hides {m.Takes:N0}");
        if (p.Mods.Count > 15) l.Add($"  ... {p.Mods.Count - 15:N0} more mod(s)");
        foreach (var c in p.Cells.Take(most))
        {
            l.Add($"[{c.State}] {Label(c)} ({c.Id})");
            foreach (var q in c.Parts) l.Add("    " + q.Say);
            l.Add($"    {c.Say}{(c.Why != null ? " " + c.Why : "")}");
            if (c.State == LandBackCell.Ask) foreach (var o in c.Options) l.Add($"      {o.Id}: {o.Say}");
        }
        if (p.Cells.Count > most) l.Add($"... {p.Cells.Count - most:N0} more cell(s), all in state\\land-back.json");
        var w = p.Patch;
        if (w.Refusal != null) l.Add($"Nothing to write: {w.Refusal}.");
        else if (p.Remove) l.Add($"The patch would be empty now: '{w.ModName}' will be moved out of MO2's mods.");
        else
        {
            l.Add($"{w.Plugin} in {(p.Replaces != null ? "its mod folder, made anew" : "a new mod folder")} '{w.ModName}': the ground of {Count(w.Records, "cell", "cells")}.");
            l.Add($"  it needs {w.Masters.Count} plugin(s): {string.Join(", ", w.Masters.Take(12))}{(w.Masters.Count > 12 ? ", ..." : "")}");
        }
        foreach (var n in w.Notes) l.Add("  note: " + n);
        if (p.NotChecked.Count > 0) l.Add($"  not read: {string.Join("; ", p.NotChecked.Take(5))}{(p.NotChecked.Count > 5 ? $" and {p.NotChecked.Count - 5:N0} more" : "")}");
        l.Add("  Your mods are not touched. MO2 and the game must be closed to write the patch.");
        return l;
    }

    /// <summary>Writes the previewed patch (XfixWrite.Apply: sha256 check, new mod folder, read-back, ledger, undo). A patch
    /// already in place moves to Concord's backups first and comes back when anything goes wrong, or when this one is undone.
    /// Null: no land was left, the patch in place was only taken out.</summary>
    public static XfixWriteSession? Apply(LandBackPreview p, LandBackPreview previewed, byte[] bytes, string modsDir, string stateDir, string ledgerFile, string keptRoot,
        ISet<string> running, Func<string, (bool Ok, List<string> Lines)> verify, string source, DateTime now)
    {
        XfixWrite.RefuseWhileRunning(running, "written");
        if (p.Patch.Refusal != null) throw new InvalidOperationException("nothing written: " + p.Patch.Refusal);
        if (p.Patch.Sha != previewed.Patch.Sha || p.Remove != previewed.Remove || p.Replaces != previewed.Replaces)
            throw new InvalidOperationException("nothing written: your list or your choices changed since the preview. Look at the new preview first");
        if (p.Remove)
        {
            XfixWrite.Undo(stateDir, keptRoot, ledgerFile, p.Replaces!, running, source, now, bringBack: false);
            return null;
        }
        return XfixWrite.Apply(p.Patch, previewed.Patch.Sha, bytes, modsDir, stateDir, ledgerFile, keptRoot, running, verify, source, now, p.Replaces);
    }
}
