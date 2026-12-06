using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Session.Shared;

namespace Session.BackgroundChannels;

public sealed record Job(int Id);

public sealed class Journal
{
    public List<int> Completed { get; } = [];
    public List<int> Aborted { get; } = [];
}

/// <summary>
/// A queue consumer hosted as a BackgroundService. The only difference between the two modes is which token the
/// job itself gets: the host's stopping token (job is killed mid-way) or none (job is allowed to finish).
/// </summary>
public sealed class JobWorker(Channel<Job> queue, Journal journal, bool graceful) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // NOTE: 'await foreach (... ReadAllAsync(stoppingToken))' would NOT stop here: while items are buffered it keeps
            // handing them out and only observes the token when it has to wait. So check the token before every dequeue.
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                if (stoppingToken.IsCancellationRequested || !queue.Reader.TryRead(out var job))
                {
                    break;                                                                // do NOT dequeue new work during shutdown
                }

                var token = graceful ? CancellationToken.None : stoppingToken;
                Demo.Log("worker", $"job {job.Id}: started");

                try
                {
                    await Task.Delay(300, token);                                         // the "work"
                    journal.Completed.Add(job.Id);
                    Demo.Log("worker", $"job {job.Id}: finished");
                }
                catch (OperationCanceledException)
                {
                    journal.Aborted.Add(job.Id);
                    Demo.Log("worker", $"job {job.Id}: ABORTED half-way (the side effect may be half-applied!)");
                    throw;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            Demo.Log("worker", "shutdown requested, leaving the loop");
        }
    }
}

/// <summary>A worker whose ExecuteAsync throws: what the host does about it is configurable.</summary>
public sealed class CrashingWorker : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(50, stoppingToken);
        throw new InvalidOperationException("unhandled exception in a background loop");
    }
}

/// <summary>The robust shape of a long-running loop: one bad item must never kill the loop.</summary>
public sealed class ResilientWorker(Channel<Job> queue, Journal journal) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (job.Id % 2 == 0)
                {
                    throw new InvalidOperationException($"job {job.Id} is poisoned");
                }

                journal.Completed.Add(job.Id);
                Demo.Log("worker", $"job {job.Id}: ok");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Demo.Log("worker", $"job {job.Id}: failed ({ex.Message}); logged, retried or dead-lettered, loop continues");
            }
        }
    }
}
