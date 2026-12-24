using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Concord.Desktop.Bridge;

namespace Concord.Desktop.Host;

/// <summary>One window per Concord folder and Windows user: a second start hands what it was asked to show to the window
/// that is open, which comes to the front, and ends. The hand-over is a named pipe only the same user can open; one request
/// is one line of at most MaxBytes and can only name a list and a page (OpenRequest). When the open window does not answer,
/// the second start opens a window of its own, as before.</summary>
public sealed class OneWindow : IDisposable
{
    internal const int MaxBytes = 8 * 1024;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    private readonly Mutex _mutex;
    private readonly string _name;
    private readonly CancellationTokenSource _end = new();
    private readonly object _gate = new();
    private readonly List<OpenRequest> _early = [];
    private Action<OpenRequest>? _received;

    private OneWindow(Mutex mutex, string name)
    {
        _mutex = mutex;
        _name = name;
        _ = Task.Run(ListenAsync);
    }

    /// <summary>Called for each request, on a pool thread; requests from before it was set are given to it at once.</summary>
    public Action<OpenRequest>? Received
    {
        set
        {
            List<OpenRequest> early;
            lock (_gate) { _received = value; early = [.. _early]; _early.Clear(); }
            foreach (var r in early) value?.Invoke(r);
        }
    }

    /// <summary>The name of this window's mutex and pipe: this Windows session and user, the settings folder and the
    /// program folder (two Concord folders are two windows).</summary>
    public static string NameFor(string settingsFolder, string programFolder)
    {
        static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)).ToLowerInvariant();
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var key = string.Join("\n", me.SessionId, Environment.UserDomainName, Environment.UserName, Full(settingsFolder), Full(programFolder));
        return "Concord.Desktop." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];
    }

    /// <summary>This process is the window from now on; null: one is open already (or Windows does not let this one see
    /// it, when one of the two runs as administrator).</summary>
    public static OneWindow? Take(string name)
    {
        try
        {
            var m = new Mutex(false, @"Local\" + name, out var mine);
            if (mine) return new OneWindow(m, name);
            m.Dispose();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException) { }
        return null;
    }

    private async Task ListenAsync()
    {
        while (!_end.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_end.Token).ConfigureAwait(false);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
                limit.CancelAfter(Limit);
                if (await LineAsync(pipe, limit.Token).ConfigureAwait(false) is not { } line) continue;
                await pipe.WriteAsync("ok\n"u8.ToArray(), limit.Token).ConfigureAwait(false);
                await pipe.FlushAsync(limit.Token).ConfigureAwait(false);
                Take(OpenRequest.FromJson(line));
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // the other side went away, or the name is still held for a moment: listen again, not in a tight loop
                try { await Task.Delay(250, _end.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
    }

    private void Take(OpenRequest r)
    {
        Action<OpenRequest>? to;
        lock (_gate) { to = _received; if (to == null) _early.Add(r); }
        to?.Invoke(r);
    }

    private static async Task<string?> LineAsync(Stream s, CancellationToken stop)
    {
        var buffer = new byte[MaxBytes];
        var n = 0;
        while (n < buffer.Length)
        {
            var got = await s.ReadAsync(buffer.AsMemory(n), stop).ConfigureAwait(false);
            if (got == 0) return null;
            n += got;
            var end = Array.IndexOf(buffer, (byte)'\n', 0, n);
            if (end >= 0) return Encoding.UTF8.GetString(buffer, 0, end);
        }
        return null;
    }

    /// <summary>Hands the request to the open window and lets it come to the front. False: it did not answer.</summary>
    public static bool Send(string name, OpenRequest request)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect((int)Limit.TotalMilliseconds);
            // Windows lets only the program the user just started bring a window to the front: pass that on
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid)) AllowSetForegroundWindow(pid);
            var bytes = Encoding.UTF8.GetBytes(request.ToJson() + "\n");
            if (bytes.Length > MaxBytes) return false;
            using var limit = new CancellationTokenSource(Limit);
            pipe.WriteAsync(bytes, limit.Token).AsTask().GetAwaiter().GetResult();
            return LineAsync(pipe, limit.Token).GetAwaiter().GetResult() == "ok";
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException) { return false; }
    }

    public void Dispose()
    {
        _end.Cancel();
        _mutex.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint pid);
}
