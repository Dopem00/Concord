using System.Text.Json;
using Concord.Core.Util;
using Concord.Core.Work;
using Concord.Core.Xfix;

namespace Concord.Core.Clash;

/// <summary>What is lost of one part of a cell's ground: its shape, its colours or its textures.</summary>
public sealed class LandBackPart
{
    /// <summary>"ground shape", "ground colour" or "ground textures".</summary>
    public string Part { get; set; } = "";
    /// <summary>The mods whose own version of it is not in the game, last loaded first.</summary>
    public List<string> Lost { get; set; } = [];
    /// <summary>The mod whose copy of the cell is used now, because it loads last.</summary>
    public string TakenBy { get; set; } = "";
    /// <summary>The mod whose version is in the game now: "the game" when TakenBy only holds the old ground.</summary>
    public string Now { get; set; } = "";
    /// <summary>What is used now is a change a mod made on purpose, compared with that mod's own master files.</summary>
    public bool OnPurpose { get; set; }
    public string Say { get; set; } = "";
}

/// <summary>One ground the player can have in a cell.</summary>
public sealed class LandBackOption
{
    /// <summary>The plugin to answer with; "keep" for the ground as it is now.</summary>
    public string Id { get; set; } = "";
    public List<string> Mods { get; set; } = [];
    public string Say { get; set; } = "";
    /// <summary>yes; together: only when the same mod is chosen in the cells next to it; no: the edges would not meet.</summary>
    public string Fits { get; set; } = "yes";
}

/// <summary>One cell where a mod's ground is lost.</summary>
public sealed class LandBackCell
{
    /// <summary>back: goes into the patch. ask: the player has to choose. kept: they chose the ground as it is now. left: it
    /// cannot be put back; Why says why.</summary>
    public const string Back = "back", Ask = "ask", Kept = "kept", Left = "left";

    /// <summary>The cell record: 0354EE:Skyrim.esm.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public string State { get; set; } = "";
    public string Say { get; set; } = "";
    public string? Why { get; set; }
    public List<LandBackPart> Parts { get; set; } = [];
    public List<LandBackOption> Options { get; set; } = [];
    /// <summary>The player's answer: an option's Id. Null when they gave none, or it no longer counts.</summary>
    public string? Pick { get; set; }
    /// <summary>What the cell was without the answer (back or ask); null when none was given.</summary>
    public string? Before { get; set; }
    /// <summary>Why it was asked then.</summary>
    public string? Asked { get; set; }
    /// <summary>An answer was given for another ground: it is asked again.</summary>
    public bool Changed { get; set; }
    /// <summary>The fingerprint of the grounds to choose from, kept with the answer.</summary>
    public string Print { get; set; } = "";
}

/// <summary>One mod in all the cells listed.</summary>
public sealed class LandBackMod
{
    public string Mod { get; set; } = "";
    /// <summary>Cells where its own ground is lost, and how many of them come back, ask or cannot come back.</summary>
    public int Lost { get; set; }
    public int Back { get; set; }
    public int Ask { get; set; }
    public int Left { get; set; }
    /// <summary>Cells where its copy hides another mod's ground.</summary>
    public int Takes { get; set; }
}

/// <summary>state\land-back.json: the cells and the patch as they were shown last.</summary>
public sealed class LandBackPreview
{
    public DateTime When { get; set; }
    public string Say { get; set; } = "";
    /// <summary>Outdoor cells with ground that were looked at.</summary>
    public int Looked { get; set; }
    public int Back { get; set; }
    public int Ask { get; set; }
    public int Kept { get; set; }
    public int Left { get; set; }
    /// <summary>Cells where a later mod that needs the earlier one, and so knows its ground, has its own: nothing is lost there.</summary>
    public int BuiltOn { get; set; }
    public List<LandBackMod> Mods { get; set; } = [];
    public List<LandBackCell> Cells { get; set; } = [];
    /// <summary>Plugins that could not be read.</summary>
    public List<string> NotChecked { get; set; } = [];
    /// <summary>The counts, names, masters, notes, sha256 and the refusal, as for every patch Concord writes.</summary>
    public XfixWritePreview Patch { get; set; } = new();
    /// <summary>The patch in place that this one takes the place of (its id in History).</summary>
    public string? Replaces { get; set; }
    /// <summary>No cell is left to write: the patch in place is only taken out.</summary>
    public bool Remove { get; set; }
    /// <summary>The patch in place holds all this already.</summary>
    public bool Done { get; set; }
    /// <summary>The patch written from this preview (its id in History).</summary>
    public string? Written { get; set; }
}

/// <summary>One answer as it is kept. Now: the fingerprint of the grounds there were to choose from; the answer counts only
/// while that is the same.</summary>
public sealed class LandBackChoice
{
    public string Cell { get; set; } = "";
    public string Pick { get; set; } = "";
    public string Now { get; set; } = "";
    public string Name { get; set; } = "";
    public string When { get; set; } = "";
}

/// <summary>The player's answers about lost land (decisions\land-back.json), one per cell.</summary>
public sealed class LandBackChoices
{
    public const string FormatName = "concord-land-back/1", Keep = "keep";

    public string Format { get; set; } = FormatName;
    public List<LandBackChoice> Items { get; set; } = [];

    public static string FileFor(Workspace ws) => Path.Combine(ws.Root, "decisions", "land-back.json");

    /// <summary>An unreadable file throws: saving over it would lose every answer.</summary>
    public static LandBackChoices Load(Workspace ws)
    {
        var file = FileFor(ws);
        if (!File.Exists(file)) return new LandBackChoices();
        try
        {
            return Json.Read<LandBackChoices>(file) is { Format: FormatName } d ? d
                : throw new InvalidDataException($"{file} is not a file of land answers this Concord can read; move it away to start again");
        }
        catch (InvalidDataException e) when (e.InnerException is JsonException j) { throw new InvalidDataException($"{file} cannot be read ({j.Message}); repair it or move it away to start again", e); }
    }

    public void Save(Workspace ws) => Json.Write(FileFor(ws), this);

    public LandBackChoice? For(string cell) => Items.LastOrDefault(i => i.Cell.Equals(cell, StringComparison.OrdinalIgnoreCase));

    /// <summary>pick null: takes the answer back.</summary>
    public void Set(string cell, string name, string? pick, string print, DateTime now)
    {
        Items.RemoveAll(i => i.Cell.Equals(cell, StringComparison.OrdinalIgnoreCase));
        if (pick != null) Items.Add(new LandBackChoice { Cell = cell, Name = name, Pick = pick, Now = print, When = now.ToString("yyyy-MM-dd HH:mm") });
    }
}
