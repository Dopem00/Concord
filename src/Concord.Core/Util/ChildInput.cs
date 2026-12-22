using System.Diagnostics;

namespace Concord.Core.Util;

/// <summary>A program Concord starts gets an input of its own that is already at its end, never Concord's. Inside
/// 'concord mcp' the input is the AI app's pipe, on which the server is always reading: a child that inherited it (git did)
/// could wait there before its first line, and the call came back only at its timeout. Start the child with
/// RedirectStandardInput = true and call this right after the start.</summary>
public static class ChildInput
{
    public static void Close(Process p)
    {
        try { p.StandardInput.Close(); }
        catch (IOException) { } // the program ended before its input was closed
    }
}
