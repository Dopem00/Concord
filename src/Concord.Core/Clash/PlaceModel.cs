using System.Text.Json;
using Concord.Core.Util;
using Concord.Core.Work;

namespace Concord.Core.Clash;

/// <summary>state\place.json: the last answer to "What changed this place?". Either Matches to pick from, or Place with what
/// every mod changes there.</summary>
public sealed class PlaceAnswer
{
    public string Asked { get; set; } = "";
    /// <summary>Where the question came from: null for a typed one, else the crash log or save it was read from.</summary>
    public string? From { get; set; }
    /// <summary>The answer in one or two sentences; also why there is none.</summary>
    public string Say { get; set; } = "";
    public List<PlaceMatch> Matches { get; set; } = [];
    /// <summary>How many fit in all; Matches holds the first of them.</summary>
    public int MatchCount { get; set; }
    public PlaceInfo? Place { get; set; }
    public List<PlaceKind> Kinds { get; set; } = [];
    public List<PlaceTear> Tears { get; set; } = [];
    public List<PlaceSwap> Swaps { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public List<string> NotChecked { get; set; } = [];
    /// <summary>When the player last played, as far as this PC says; null when there is no save and no log.</summary>
    public LastPlayed? LastPlayed { get; set; }
    /// <summary>From here on Concord knows which mods were on and in what order.</summary>
    public DateTime? ListsFrom { get; set; }
    /// <summary>Mods turned off or removed, newest first: they are in no row, and nobody can tell if they changed this place.</summary>
    public List<ListGone> Gone { get; set; } = [];
    public List<string> DateNotes { get; set; } = [];
    /// <summary>Only when a time was asked for (--since).</summary>
    public PlaceSince? Since { get; set; }
    public DateTime Made { get; set; }
    public double Seconds { get; set; }
    /// <summary>Plugins read for this question; the others were known from an earlier one.</summary>
    public int ReadAgain { get; set; }

    public static string FileFor(Workspace ws) => Path.Combine(ws.StateDir, "place.json");
    /// <summary>Keeps the answer for the page. False when the file cannot be written: the answer itself is still good.</summary>
    public bool Save(Workspace ws)
    {
        try { AtomicFile.WriteAllText(FileFor(ws), JsonSerializer.Serialize(this, Json.Options)); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>One place the question may mean. Ask: the words that ask for exactly this one.</summary>
/// <param name="Kind">"cell", "map marker", "location" or "world".</param>
public sealed record PlaceMatch(string Name, string Kind, string Where, string Ask);

/// <param name="Id">The cell record, "009732:Skyrim.esm".</param>
/// <param name="World">The worldspace's name; null for an interior.</param>
public sealed record PlaceInfo(string Name, string EditorId, string Id, string? World, string? WorldId, int? X, int? Y, string? Location);

/// <summary>Land, objects, navmesh, or light and weather. Say: who wins, in words.</summary>
public sealed class PlaceKind
{
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public string Say { get; set; } = "";
    public List<PlaceRow> Rows { get; set; } = [];
}

/// <summary>What one plugin does here. Rows are in load order; <see cref="PlaceDates.Newest"/> puts the newest change first.</summary>
public sealed class PlaceRow
{
    /// <summary>used: all of it is in the game. lost: none of it. partly: some. hides: it changes nothing itself, but carries
    /// older values over another mod's change. same: it holds a copy of what was there.</summary>
    public const string Used = "used", Lost = "lost", Partly = "partly", Hides = "hides", Same = "same";

    public required string Plugin { get; init; }
    public required string Mod { get; init; }
    public string Result { get; set; } = Same;
    public string Say { get; set; } = "";
    public List<PlaceItem> Items { get; set; } = [];
    /// <summary>How many there are in all; Items holds the first of them, lost ones first.</summary>
    public int ItemCount { get; set; }
    /// <summary>What happened to the mod in this list, newest first.</summary>
    public List<ListChange> Dates { get; set; } = [];
    /// <summary>The newest of them in words, or "date not known" and why.</summary>
    public string DateSay { get; set; } = "";
    /// <summary>Why no date is known; null when one is.</summary>
    public string? NoDate { get; set; }
}

/// <summary>What changed a place since a time.</summary>
/// <param name="Changed">The mods that did for sure.</param>
/// <param name="Maybe">Known only to have changed between two times, one before and one after; or they came with the whole list.</param>
/// <param name="NoDate">How many mods here have no known date.</param>
public sealed record PlaceSince(string Asked, DateTime? From, string Say, List<string> Changed, List<string> Maybe, int NoDate, List<string> Notes);

/// <param name="What">"moved", "deleted" ... for an object, else the thing changed ("ground shape").</param>
/// <param name="By">The plugin whose version is used instead, when this one is lost.</param>
public sealed record PlaceItem(string Name, string? Id, string What, bool Used, string? By = null);

/// <summary>An edge where the ground does not meet the next cell's.</summary>
/// <param name="Points">How many of the 33 points along the edge are apart.</param>
/// <param name="Units">The widest gap, in game units (about 70 to a metre).</param>
/// <param name="InGame">The game's own files have this gap too.</param>
public sealed record PlaceTear(string Side, int X, int Y, int Points, int Units, bool InGame, string Here, string There, string Say);

/// <summary>A lost ground shape, put back on its own: would the edges still meet?</summary>
public sealed record PlaceSwap(string Plugin, string Mod, bool Fits, int NewTears, string Say);
