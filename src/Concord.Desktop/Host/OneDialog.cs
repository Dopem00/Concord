namespace Concord.Desktop.Host;

/// <summary>Opens the window's file and folder pickers behind the page's message that asked for one, never inside it: WebView2
/// hands out no further event while one is still being worked off, so a picker opened inside it kept every message of the
/// page waiting until it was closed. One at a time: a second one asked for meanwhile counts as cancelled.</summary>
/// <param name="later">puts work at the end of the window thread's line (BeginInvoke)</param>
public sealed class OneDialog(Action<Action> later)
{
    private int _open;

    /// <summary>Any thread. The dialog's answer; null = cancelled.</summary>
    public Task<string?> Show(Func<string?> dialog)
    {
        if (Interlocked.CompareExchange(ref _open, 1, 0) != 0) return Task.FromResult<string?>(null);
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            later(() =>
            {
                string? picked;
                try { picked = dialog(); }
                catch (Exception e) { Volatile.Write(ref _open, 0); answer.SetException(e); return; }
                Volatile.Write(ref _open, 0);
                answer.SetResult(picked);
            });
        }
        catch { Volatile.Write(ref _open, 0); throw; }
        return answer.Task;
    }
}
