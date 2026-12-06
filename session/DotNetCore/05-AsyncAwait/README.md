# .NET 05 - async/await Pitfalls

> `async/await` lets a thread do something else while waiting for I/O. In microservices (everything is I/O) that is what keeps a service
> responsive under load. Used badly it causes deadlocks, lost errors, runaway work and thread-pool starvation.

## Mental model

```csharp
var data = await LoadAsync();   // 1. LoadAsync starts and returns an incomplete Task
                                // 2. the CURRENT THREAD IS RELEASED (no thread waits for the I/O)
                                // 3. when I/O completes, the rest of the method runs on some thread
                                //    (back on the captured SynchronizationContext if there is one)
```

The compiler turns every `async` method into a state machine. `await` never blocks; `.Result` / `.Wait()` do.

## How to run

```powershell
cd Session\DotNetCore\05-AsyncAwait
dotnet run                  # menu
dotnet run -- starvation    # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What to observe |
|---|---|
| `deadlock` | A) `.Result` on a single-thread context: never finishes. B) `ConfigureAwait(false)`: works (workaround). C) `await`: works (the fix) |
| `whenall` | Sequential 1000 ms vs `Task.WhenAll` 200 ms. `await` throws only the first exception though two failed |
| `fire-and-forget` | A failing un-awaited task is completely silent; it only surfaces via `UnobservedTaskException` when the GC finalises it |
| `cancellation` | Token passed: stops after 3 steps. Token not passed: runs all 10 even though nobody wants the result. Linked tokens combine client abort + timeout |
| `starvation` | 36 blocking operations delay a trivial work item by ~2 s; the same load with `await` delays it 0 ms |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `SingleThreadContext.cs` | `RunSync`, inside the `Post` lambda | The context thread is stuck in `function()` while the continuation waits in the queue: that IS the deadlock. Look at the Threads and Tasks windows |
| `Scenarios.cs` | `LoadAsync`, the line after `await Task.Delay(100)` | Which thread/context runs the continuation (compare scenario A vs B in the debugger Threads window) |
| `Scenarios.cs` | `catch` after `await all` in `WhenAllAndErrors` | `ex` is one exception; `all.Exception.InnerExceptions` has all of them |
| `Scenarios.cs` | `WorkAsync` loop in `Cancellation` | `Task.Delay(100, ct)` throws at the exact moment the token fires |
| Debugger | Parallel Stacks / Tasks window during `starvation` | Dozens of pool threads sitting in `Thread.Sleep` |

## Rules

1. **Async all the way.** No `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` in request paths. If you must (e.g. `Main` of old code), do it at one edge only.
2. **Return `Task`, not `void`.** `async void` is only for event handlers; its exceptions can crash the process and cannot be awaited.
3. **Library code: `ConfigureAwait(false)`.** ASP.NET Core application code does not need it (no SynchronizationContext), but libraries may run under UI/legacy contexts.
4. **Start concurrent work, then await together** (`Task.WhenAll`). Limit parallelism for large fan-outs (`Parallel.ForEachAsync` with `MaxDegreeOfParallelism`, or `SemaphoreSlim`).
5. **Pass `CancellationToken` through every layer** (controller -> service -> repository -> `HttpClient`/EF Core). Handle `OperationCanceledException` as a normal outcome.
6. **No fire-and-forget** in request handlers. Use a queue + `BackgroundService` or an outbox.
7. **Don't wrap async in `Task.Run` on the server** (it only adds a thread hop) and don't wrap sync I/O in `Task.Run` to look async.
8. **`await` in `lock` is a compile error** for good reason; use `SemaphoreSlim.WaitAsync()` for async mutual exclusion.
9. Use `ValueTask` only for hot paths that often complete synchronously, and never await a `ValueTask` twice.
10. **Always dispose** `CancellationTokenSource` and `HttpResponseMessage`; timeouts on every outbound call (see Microservices demo 03).

## Diagnosing in production

- Thread-pool starvation symptoms: CPU low, latency high, requests queue, health endpoints time out. Use `dotnet-counters monitor System.Runtime` (look at `ThreadPool Queue Length` and `ThreadPool Thread Count`) and `dotnet-stack`/`dotnet-dump` to see what the threads are blocked on.
- Lost exceptions: subscribe to `TaskScheduler.UnobservedTaskException` for logging as a safety net, not as a design.

## Exercises

1. In `Deadlock` scenario A, put `.ConfigureAwait(false)` on the `Task.Delay` inside `LoadAsync`. Does it still deadlock? Why not?
2. Replace `Task.WhenAll` with `Task.WhenAny` in a loop to process results as they complete.
3. Limit the five calls in `whenall` to 2 concurrent ones with a `SemaphoreSlim`. What is the total time?
4. In `Cancellation`, add a database-like step that must not be cancelled half-way. Which token should it receive?
5. Raise the number of blocked operations in `starvation` and call `ThreadPool.SetMinThreads` to see how it hides (but does not fix) the problem.

## Connection to this repository

`BasketCheckoutConsumer` in `src/Services/Ordering` passes `context.CancellationToken` down to MediatR (`mediator.Send(command, context.CancellationToken)`):
that is rule 5 done right. As an exercise, search `src/` for `.Result` / `.Wait()` and for controller actions that do not accept a
`CancellationToken`; in a service, blocking calls are the fastest route to the starvation shown in `starvation`.
