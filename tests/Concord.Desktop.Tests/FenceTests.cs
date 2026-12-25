using Concord.TestSupport;

namespace Concord.Desktop.Tests;

/// <summary>The window's tests run inside the same fence (tests\Fence.cs; what it keeps out is tested in Concord.Tests).</summary>
public static class FenceTests
{
    [Test]
    public static void The_fence_stands_here_too() => Assert.Equal("", string.Join("; ", Fence.Gaps()), "no folder and no program of this PC is in reach");
}
