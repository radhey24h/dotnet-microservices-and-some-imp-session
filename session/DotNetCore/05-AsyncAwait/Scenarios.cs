using System.Diagnostics;
using Session.Shared;

namespace Session.AsyncAwait;

public static class Scenarios
{
    // ------------------------------------------------------------------------------------------------ helpers
    private static async Task<string> LoadAsync()
    {
        await Task.Delay(100);                                       // continuation goes BACK to the captured SynchronizationContext
        return "data";
    }

    private static async Task<string> LoadLibraryStyleAsync()
    {
        await Task.Delay(100).ConfigureAwait(false);                 // library code: "I don't need the original context"
        return "data";
    }

    // =========================================================================================== 1
    public static async Task Deadlock()
    {
        async Task Try(string title, Func<SingleThreadContext, Task<string>> body)
        {
            Demo.Step(title);
            var context = new SingleThreadContext();
            var task = body(context);
            if (await Task.WhenAny(task, Task.Delay(1500)) == task)
            {
                Demo.Good($"  completed: {await task}");
            }
            else
            {
                Demo.Bad("  DEADLOCK: no result after 1.5 s (and there never will be)");
            }
        }

        await Try("A) .Result on a context thread, awaited code captures the context",
            context => context.RunSync(() => LoadAsync().Result));        // blocks the only thread the continuation needs

        await Try("B) same .Result, but the awaited code uses ConfigureAwait(false)",
            context => context.RunSync(() => LoadLibraryStyleAsync().Result));   // works, but it is a workaround, not a design

        await Try("C) async all the way: await instead of .Result",
            context => context.RunAsync(async () => await LoadAsync()));

        Demo.Lesson("Never block on async code (.Result, .Wait(), .GetAwaiter().GetResult()). With a SynchronizationContext it deadlocks; without one it still burns a thread and invites starvation. Go async all the way up to the entry point.");
    }

    // =========================================================================================== 2
    public static async Task WhenAllAndErrors()
    {
        async Task<int> CallAsync(int i, bool failEvenOnes)
        {
            await Task.Delay(200);
            if (failEvenOnes && i % 2 == 0)
            {
                throw new InvalidOperationException($"call {i} failed");
            }

            return i;
        }

        var stopwatch = Stopwatch.StartNew();
        for (var i = 1; i <= 5; i++) await CallAsync(i, false);
        Demo.Info($"  5 independent calls awaited one after another : {stopwatch.ElapsedMilliseconds} ms");

        stopwatch.Restart();
        await Task.WhenAll(Enumerable.Range(1, 5).Select(i => CallAsync(i, false)));
        Demo.Good($"  5 independent calls with Task.WhenAll         : {stopwatch.ElapsedMilliseconds} ms");

        Demo.Step("Two of the five calls fail. What does 'await Task.WhenAll' tell you?");
        var all = Task.WhenAll(Enumerable.Range(1, 5).Select(i => CallAsync(i, true)));
        try
        {
            await all;
        }
        catch (Exception ex)
        {
            Demo.Warn($"  await threw ONE exception: {ex.Message}");
            Demo.Warn($"  but the Task holds {all.Exception!.InnerExceptions.Count}: {string.Join("; ", all.Exception.InnerExceptions.Select(e => e.Message))}");
        }

        Demo.Lesson("Start independent I/O first, then await together. 'await' unwraps only the FIRST exception; inspect task.Exception.InnerExceptions (or await each task) when you must not lose the others.");
    }

    // =========================================================================================== 3
    public static async Task FireAndForget()
    {
        var unobserved = new List<string>();
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) => { unobserved.Add(e.Exception.InnerException?.Message ?? "?"); e.SetObserved(); };
        TaskScheduler.UnobservedTaskException += handler;

        try
        {
            static async Task SendEmailAsync()
            {
                await Task.Delay(50);
                throw new InvalidOperationException("SMTP server unreachable");
            }

            Demo.Step("Fire and forget: nobody awaits the task");
            _ = SendEmailAsync();                                            // <-- the exception has nowhere to go
            await Task.Delay(300);
            Demo.Warn("  300 ms later: no log, no crash, no error. The e-mail was never sent and nobody knows.");

            Demo.Info("  only when the garbage collector finalises the faulted task does .NET raise TaskScheduler.UnobservedTaskException ...");
            for (var i = 0; i < 3 && unobserved.Count == 0; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(50);
            }

            Demo.Info(unobserved.Count > 0
                ? $"  ... which finally reported: \"{unobserved[0]}\" (at some random later time, without any request context)"
                : "  ... (not raised yet in this run; in a real app it happens at an arbitrary later time)");

            Demo.Step("Better: observe the failure, e.g. by handing the work to a queue/worker that logs and retries");
            await SendEmailAsync().ContinueWith(t => Demo.Good($"  failure observed and could be logged/retried: {t.Exception!.InnerException!.Message}"), TaskContinuationOptions.OnlyOnFaulted);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }

        Demo.Lesson("Fire-and-forget loses errors, is cut off on shutdown, and (as 'async void') can crash the process. For background work enqueue it to a Channel + BackgroundService (DotNet demo 03) or an outbox (Microservices demo 06).");
    }

    // =========================================================================================== 4
    public static async Task Cancellation()
    {
        var stepsRun = 0;

        async Task<int> WorkAsync(CancellationToken ct)
        {
            for (var i = 1; i <= 10; i++)
            {
                await Task.Delay(100, ct);
                Interlocked.Increment(ref stepsRun);
            }

            return stepsRun;
        }

        Demo.Step("Token passed down: the caller gives up after 350 ms and the work stops");
        stepsRun = 0;
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350)))
        {
            try { await WorkAsync(cts.Token); }
            catch (OperationCanceledException) { Demo.Good($"  OperationCanceledException after {stepsRun} of 10 steps (this is a normal outcome, not an error)"); }
        }

        Demo.Step("Token NOT passed: the caller gives up, but the work keeps running (wasted CPU, DB and downstream calls)");
        stepsRun = 0;
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350)))
        {
            var work = WorkAsync(CancellationToken.None);
            await Task.Delay(350);
            Demo.Warn($"  caller gave up after 350 ms; steps done so far: {stepsRun}");
            await work;
            Demo.Bad($"  ...but the work ran to completion anyway: {stepsRun} steps");
        }

        Demo.Step("Combine a client disconnect with your own timeout (linked tokens)");
        stepsRun = 0;
        using var requestAborted = new CancellationTokenSource();                  // in ASP.NET Core: HttpContext.RequestAborted
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestAborted.Token, timeout.Token);
        try { await WorkAsync(linked.Token); }
        catch (OperationCanceledException) { Demo.Good($"  stopped after {stepsRun} steps; timeout fired: {timeout.IsCancellationRequested}, client aborted: {requestAborted.IsCancellationRequested}"); }

        Demo.Lesson("Accept a CancellationToken in every async method that does I/O and pass it on (ASP.NET Core gives you HttpContext.RequestAborted for free via a parameter). Cancellation is cooperative: if you don't pass the token, nothing stops the work.");
    }

    // =========================================================================================== 5
    public static async Task ThreadPoolStarvation()
    {
        ThreadPool.GetMinThreads(out var minWorkers, out _);
        var blockers = minWorkers * 3;                                        // far more than the pool starts with

        async Task<long> MeasureProbe(Func<int, Task> work, string title)
        {
            var running = Enumerable.Range(1, blockers).Select(work).ToArray();
            await Task.Delay(100);                                            // let them start
            var stopwatch = Stopwatch.StartNew();
            var probe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ThreadPool.UnsafeQueueUserWorkItem<object?>(_ => probe.SetResult(), null, preferLocal: false);   // the innocent bystander: needs one pool thread
            await probe.Task;                                                 // (global queue, like a new incoming request)
            var delay = stopwatch.ElapsedMilliseconds;
            Demo.Info($"  {title}: a trivial Task.Run waited {delay} ms for a thread (pool threads now: {ThreadPool.ThreadCount}, queued: {ThreadPool.PendingWorkItemCount})");
            await Task.WhenAll(running);
            return delay;
        }

        Demo.Step($"{blockers} operations of 1.5 s each (thread pool min threads = {minWorkers})");
        var blocked = await MeasureProbe(_ => Task.Run(() => Thread.Sleep(1500)), "BLOCKING (Thread.Sleep / .Result style)");
        var asynchronous = await MeasureProbe(async _ => await Task.Delay(1500), "ASYNC    (await Task.Delay)             ");

        Demo.Bad($"  blocking starved the pool: bystander delayed {blocked} ms vs {asynchronous} ms with async");
        Demo.Lesson("Blocking calls hold a pool thread while doing nothing. The pool adds threads slowly (~1 per 500 ms once past the minimum), so a burst of blocked requests makes the WHOLE service unresponsive, health checks included. Await I/O instead.");
    }
}
