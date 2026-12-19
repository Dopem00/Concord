using System.Diagnostics;

namespace Concord.Core.Util;

/// <summary>Progress lines with elapsed time. Printed (stderr, so stdout stays clean for MCP) and kept for the run log.</summary>
public sealed class RunLog
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private readonly List<string> _lines = [];
    public bool Quiet { get; init; }
    public IReadOnlyList<string> Lines => _lines;

    public void Info(string msg)
    {
        var line = $"[{_sw.Elapsed.TotalSeconds,7:F1}s] {msg}";
        lock (_lines) _lines.Add(line);
        if (!Quiet) Console.Error.WriteLine(line);
    }

    public void Warn(string msg) => Info("WARNING: " + msg);

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Concord.Core.Util.AtomicFile.WriteAllLines(path, _lines);
    }
}
