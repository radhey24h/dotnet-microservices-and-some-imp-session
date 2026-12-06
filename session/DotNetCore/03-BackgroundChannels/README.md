# .NET 03 - Background Work: `Channel<T>`, `BackgroundService`, Shutdown, Timers

> Anything that should not block an HTTP request (sending e-mail, projections, outbox relay, polling) runs in the background.
> The building blocks: `BackgroundService` (a long-running loop owned by the host) and `Channel<T>` (an async in-process queue).

## Concepts

- **`BackgroundService.ExecuteAsync(stoppingToken)`**: your loop. It starts with the host and must end promptly when the token fires.
- **`Channel<T>`**: thread-safe, async producer/consumer queue (`Writer.WriteAsync`, `Reader.ReadAllAsync`/`WaitToReadAsync`).
  - *Unbounded*: producers never wait; memory can grow without limit.
  - *Bounded* + `FullMode.Wait`: producers `await` when full = **backpressure**.
  - *Bounded* + `DropOldest/DropNewest/DropWrite`: shed load.
- **`PeriodicTimer`**: async timer for loops that does not overlap with itself.
- **Graceful shutdown**: SIGTERM -> host cancels the stopping token -> you have `HostOptions.ShutdownTimeout` (default 30 s) -> process exits.

## How to run

```powershell
cd Session\DotNetCore\03-BackgroundChannels
dotnet run                  # menu
dotnet run -- shutdown      # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What to observe |
|---|---|
| `backpressure` | Unbounded: producer finishes in ~5 ms while 7 items pile up. Bounded(2)+Wait: producer is held to ~1 item per 100 ms (the consumer's speed). DropOldest: only the last items survive |
| `consumers` | 1/2/4 readers on one channel: 1200 ms / 600 ms / 300 ms for I/O-bound jobs |
| `shutdown` | Careless: the in-flight job is killed half-way (and was already dequeued: **lost**). Graceful: it finishes; unprocessed items stay queued |
| `crash` | `StopHost` vs `Ignore` when `ExecuteAsync` throws; the robust "catch per item" loop |
| `periodic` | `System.Threading.Timer` overlaps itself (3 concurrent runs); `PeriodicTimer` does not |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Scenarios.cs` | `await channel.Writer.WriteAsync(i)` in `Backpressure` | With a full bounded channel, execution parks here until the consumer reads: backpressure in action |
| `Workers.cs` | `JobWorker.ExecuteAsync` loop | Step through `WaitToReadAsync` / `TryRead`; trigger shutdown while a job runs |
| `Workers.cs` | the `catch (OperationCanceledException)` blocks | Which exception arrives where when the token fires |
| `Scenarios.cs` | `worker.StopAsync(...)` | What `StopAsync` waits for (the `ExecuteAsync` task) and when it gives up (the token you pass) |

## Hard-won rules

1. **Bound your queues.** Decide what happens when full (wait, drop, reject).
2. **`ReadAllAsync(token)` keeps yielding buffered items after cancellation** and only notices the token when it must wait (the demo uses `WaitToReadAsync` + `TryRead` and checks the token before each dequeue). Verify what your shutdown really does.
3. **Honour the stopping token inside the work only if the work is safely abortable.** Otherwise let the item finish and stop taking more.
4. **In-memory queues die with the process.** Anything you cannot afford to lose belongs in a durable queue/outbox (demo 06), or must be re-derivable.
5. **One bad item must not kill the loop** (`try/catch` per item). An unhandled exception in `ExecuteAsync` stops the host by default (.NET 6+).
6. **A `BackgroundService` is a singleton**: create a scope per unit of work (`IServiceScopeFactory`) to use `DbContext` & friends (demo DI-01).
7. **`ExecuteAsync` must not block the host start**: everything before the first `await` runs synchronously inside `StartAsync`. Put heavy start-up work after an `await Task.Yield()` or in `StartAsync` deliberately.
8. **Don't use `Task.Run(() => ...)` fire-and-forget in request handlers.** It is lost on shutdown and swallows errors; enqueue to a channel instead.
9. **Overlapping timers**: prefer `PeriodicTimer`; for multi-instance deployments only one instance should run the job (distributed lock, leader election, or a scheduler like Quartz/Hangfire).
10. Set `HostOptions.ShutdownTimeout` >= your longest job, and `terminationGracePeriodSeconds` in Kubernetes to match.

## Exercises

1. Turn the `JobWorker` into a pool of 3 workers sharing one channel. What happens to the ordering of "finished" lines?
2. Make `Backpressure` use `TryWrite` on a bounded channel and return "503 Retry later" when it fails. When is this better than waiting?
3. In `GracefulShutdown`, set the shutdown token's timeout to 100 ms. What does `StopAsync` do when the job needs 300 ms?
4. Implement `IBackgroundTaskQueue` (a channel of `Func<CancellationToken, ValueTask>`) and a hosted service that executes it. Expose `Enqueue` to an endpoint.
5. Add a `Channel` with `SingleReader = true` / `SingleWriter = true` options and measure the throughput difference with a million items.

## Connection to this repository

The CQRS demo (`Microservices/01-Cqrs`) uses exactly this: an `EventBus` built on a `Channel` feeds a `BackgroundService` projection worker (open `Storage/Stores.cs` and check whether that channel is bounded; see rule 1).
In `src/`, MassTransit consumers are hosted services too, so the shutdown behaviour above decides whether in-flight messages are completed or redelivered during a deployment.
