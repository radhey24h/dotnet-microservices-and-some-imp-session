using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Session.Shared;

namespace Session.BackgroundChannels;

public static class Scenarios
{
    // =========================================================================================== 1
    public static async Task Backpressure()
    {
        async Task Run(string title, Channel<int> channel)
        {
            Demo.Step(title);
            var consumer = Task.Run(async () =>
            {
                await foreach (var item in channel.Reader.ReadAllAsync())
                {
                    await Task.Delay(100);                                  // slow consumer: 10 items/second
                    Demo.Log("consumer", $"handled {item}");
                }
            });

            var stopwatch = Stopwatch.StartNew();
            for (var i = 1; i <= 8; i++)
            {
                await channel.Writer.WriteAsync(i);                         // <-- breakpoint: with a full BOUNDED channel this line waits
                Demo.Log("producer", $"wrote {i}   (+{stopwatch.ElapsedMilliseconds} ms, queued now: {channel.Reader.Count})");
            }

            channel.Writer.Complete();
            await consumer;
        }

        await Run("UNBOUNDED: the producer is never slowed; the queue (memory) just grows",
            Channel.CreateUnbounded<int>());

        await Run("BOUNDED(2), FullMode.Wait: the producer is held back to the speed of the consumer (BACKPRESSURE)",
            Channel.CreateBounded<int>(new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.Wait }));

        await Run("BOUNDED(2), FullMode.DropOldest: the producer never waits, stale items are discarded (fine for 'latest value' data)",
            Channel.CreateBounded<int>(new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.DropOldest }));

        Demo.Lesson("An unbounded queue between a fast producer and a slow consumer is a memory leak with a delay. Bound it and choose: wait (backpressure), drop, or fail (TryWrite/503). Channel<T> is the in-process queue of choice.");
    }

    // =========================================================================================== 2
    public static async Task ParallelConsumers()
    {
        async Task<long> Run(int consumers)
        {
            var channel = Channel.CreateUnbounded<int>();
            for (var i = 1; i <= 12; i++) channel.Writer.TryWrite(i);
            channel.Writer.Complete();

            var stopwatch = Stopwatch.StartNew();
            var workers = Enumerable.Range(1, consumers).Select(n => Task.Run(async () =>
            {
                await foreach (var item in channel.Reader.ReadAllAsync())
                {
                    await Task.Delay(100);                                  // I/O-bound work
                }
            }));

            await Task.WhenAll(workers);
            return stopwatch.ElapsedMilliseconds;
        }

        foreach (var consumers in new[] { 1, 2, 4 })
        {
            Demo.Info($"  {consumers} consumer(s): 12 jobs x 100 ms took {await Run(consumers)} ms");
        }

        Demo.Lesson("Several readers of ONE channel share the work (each item goes to exactly one reader). Ordering across readers is lost; if per-key order matters use one channel per partition key.");
    }

    // =========================================================================================== 3
    public static async Task GracefulShutdown()
    {
        foreach (var graceful in new[] { false, true })
        {
            Demo.Step(graceful
                ? "GRACEFUL worker: the running job is allowed to finish, no new job is taken"
                : "CARELESS worker: the host's stopping token is passed into every job");

            var queue = Channel.CreateUnbounded<Job>();
            for (var i = 1; i <= 6; i++) queue.Writer.TryWrite(new Job(i));
            var journal = new Journal();
            var worker = new JobWorker(queue, journal, graceful);

            await worker.StartAsync(CancellationToken.None);
            await Task.Delay(450);                                          // job 1 is done, job 2 is half-way

            Demo.Warn("  >>> SIGTERM / deploy: host calls StopAsync");
            using var shutdownTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));   // like HostOptions.ShutdownTimeout
            await worker.StopAsync(shutdownTimeout.Token);

            Demo.Info($"  completed: [{string.Join(", ", journal.Completed)}]  aborted: [{string.Join(", ", journal.Aborted)}]  still queued: {queue.Reader.Count}");
        }

        Demo.Lesson("On shutdown the stopping token fires and you get ShutdownTimeout (default 30 s) to finish. Stop reading new work, let the in-flight item complete, and make sure unfinished items survive (a durable queue, or an outbox) - an in-memory Channel is lost when the process exits.");
    }

    // =========================================================================================== 4
    public static async Task WorkerCrashes()
    {
        foreach (var behavior in new[] { BackgroundServiceExceptionBehavior.StopHost, BackgroundServiceExceptionBehavior.Ignore })
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();                               // keep the demo output readable
            builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = behavior);
            builder.Services.AddHostedService<CrashingWorker>();

            using var host = builder.Build();
            await host.StartAsync();
            await Task.Delay(300);

            var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;
            Demo.Info($"  {behavior,-9}: the worker threw -> host is stopping the application: {stopping}");
            await host.StopAsync();
        }

        Demo.Step("The robust pattern: catch per item inside the loop");
        var queue = Channel.CreateUnbounded<Job>();
        for (var i = 1; i <= 5; i++) queue.Writer.TryWrite(new Job(i));
        queue.Writer.Complete();
        var journal = new Journal();
        var resilient = new ResilientWorker(queue, journal);
        await resilient.StartAsync(CancellationToken.None);
        await resilient.ExecuteTask!;
        Demo.Info($"  completed: [{string.Join(", ", journal.Completed)}]  (poisoned items did not kill the loop)");

        Demo.Lesson("Since .NET 6 an unhandled exception in ExecuteAsync STOPS THE WHOLE HOST (BackgroundServiceExceptionBehavior.StopHost). That is a good default for fail-fast + orchestrator restart, but a single bad message must not be able to do it: catch per item.");
    }

    // =========================================================================================== 5
    public static async Task PeriodicWork()
    {
        Demo.Step("System.Threading.Timer: ticks every 100 ms no matter what, so slow work OVERLAPS itself");
        var running = 0;
        var maxConcurrent = 0;
        using (var timer = new Timer(_ =>
               {
                   var now = Interlocked.Increment(ref running);
                   InterlockedMax(ref maxConcurrent, now);
                   Thread.Sleep(250);                                       // each tick takes 250 ms
                   Interlocked.Decrement(ref running);
               }, null, 0, 100))
        {
            await Task.Delay(1000);
        }

        Demo.Warn($"  max concurrent executions: {maxConcurrent}");
        await Task.Delay(400);

        Demo.Step("PeriodicTimer: the next tick is awaited only AFTER the work finished; missed ticks are skipped");
        var ticks = 0;
        using var periodic = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try
        {
            while (await periodic.WaitForNextTickAsync(stop.Token))
            {
                ticks++;
                await Task.Delay(250, CancellationToken.None);              // the same slow work, never overlapping
            }
        }
        catch (OperationCanceledException)
        {
        }

        Demo.Good($"  executions in 1 s: {ticks}, max concurrent: 1");

        Demo.Lesson("Prefer PeriodicTimer in a BackgroundService loop: async, cancellable, never overlaps. Note that it measures from tick to tick, so a long run delays nothing but also does not 'catch up'. For real schedules (cron, multi-instance) use Quartz/Hangfire or a distributed lock.");
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
        {
            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                break;
            }
        }
    }
}
