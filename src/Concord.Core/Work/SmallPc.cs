namespace Concord.Core.Work;

/// <summary>A PC with 4 cores or 16 GB of memory (or less): checks run one after another there, and the plugin check in one
/// houseCARL process. The window has the same rule (BridgeHost.SideBySide).</summary>
public static class SmallPc
{
    /// <summary>16 GB reads as up to 17.2 billion bytes; the next size sold is 24 GB.</summary>
    public static bool Is(int cores, long memory) => cores <= 4 || memory <= 20_000_000_000;

    public static bool This { get; } = Is(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
}
