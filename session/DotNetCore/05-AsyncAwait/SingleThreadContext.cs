using System.Collections.Concurrent;

namespace Session.AsyncAwait;

/// <summary>
/// A SynchronizationContext that runs everything on ONE thread, like a UI thread (WinForms/WPF) or classic ASP.NET.
/// After an <c>await</c>, the continuation is posted back here, so if this thread is blocked, the continuation can never run.
/// (ASP.NET Core has no SynchronizationContext, so this exact deadlock does not occur there; thread-pool starvation does, see scenario 'starvation'.)
/// </summary>
public sealed class SingleThreadContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

    public SingleThreadContext()
    {
        var thread = new Thread(Pump) { IsBackground = true, Name = "single-thread-context" };
        thread.Start();
    }

    private void Pump()
    {
        SetSynchronizationContext(this);
        foreach (var (callback, state) in _queue.GetConsumingEnumerable())
        {
            callback(state);
        }
    }

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    /// <summary>Runs a synchronous function on the context thread.</summary>
    public Task<T> RunSync<T>(Func<T> function)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(_ =>
        {
            try { tcs.SetResult(function()); }                  // <-- if function() blocks, this thread is blocked
            catch (Exception ex) { tcs.SetException(ex); }
        }, null);
        return tcs.Task;
    }

    /// <summary>Runs an async function on the context thread.</summary>
    public Task<T> RunAsync<T>(Func<Task<T>> function)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try { tcs.SetResult(await function()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }, null);
        return tcs.Task;
    }
}
