# 03 - Resilience: Retry, Circuit Breaker, Timeout, Fallback, Bulkhead

> In a distributed system a call to another service **will** be slow, fail, or hang. Resilience patterns decide
> what your service does *when that happens*, so one sick dependency doesn't take everybody down (a *cascading failure*).

## The problem

`Basket` calls `Inventory`. Inventory is overloaded and answers in 30 s (or not at all):

- every Basket request waits 30 s, holding a thread and a connection
- the thread pool/connection pool of Basket fills up, so Basket becomes slow too
- whoever calls Basket now suffers, and so on up the chain

Retrying blindly makes it worse: you add load to the service that is already drowning.

## The patterns (and the demo that shows each)

| Pattern | Question it answers | Demo key |
|---|---|---|
| **Retry** (+ backoff + jitter) | "Was that just a blip?" | `retry` |
| **Circuit breaker** | "Should I even try, or is the dependency clearly down?" | `breaker`, `manual` |
| **Timeout** | "How long am I willing to wait?" | `timeout` |
| **Fallback** | "What can I answer when everything failed?" | `timeout` |
| **Bulkhead** (concurrency limiter) | "How much of my capacity may this dependency consume?" | `bulkhead` |

### Circuit breaker state machine

```
          N failures                    break duration elapsed
 Closed ---------------> Open -----------------------------------> Half-open
   ^                       ^                                          |
   |                       +------------ probe failed ---------------+
   +----------------------------- probe succeeded --------------------+
```

- **Closed**: normal. Failures are counted (Polly: ratio of failures inside a sampling window).
- **Open**: calls fail instantly (`BrokenCircuitException`). The callee gets time to recover, the caller keeps its threads.
- **Half-open**: one probe is let through. Success closes the circuit, failure re-opens it.

## How to run

```powershell
cd Session\Microservices\03-Resilience
dotnet run                  # interactive menu
dotnet run -- breaker       # one scenario by key (or number)
dotnet run -- --all         # everything
```

Debug in Visual Studio / Rider / VS Code: set `Session.Resilience` as the startup project and press F5.

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Support.cs` | `FakeDownstream.SendAsync` | Each *real* attempt that reaches the service. Compare this count with the number of calls your code made. |
| `Scenarios.cs` | `OnRetry`, `OnOpened`, `OnHalfOpened`, `OnClosed` callbacks | The exact moment of each state transition. |
| `ManualCircuitBreaker.cs` | `ExecuteAsync`, `OnFailure` | The state machine in 50 lines, step through it. |
| `Scenarios.cs` | `CircuitBreakerStates` after the loop | `downstream.Calls == 4` while we made 8 calls: that is the fail-fast effect. |

## What you should observe

1. **retry**: the plain client fails on the first 503; the retrying client succeeds on attempt 3 with growing, randomised delays (`93 ms`, `444 ms`...).
2. **breaker**: calls 1-4 reach the service (503), the circuit opens, calls 5-8 fail in ~0 ms without touching it. After 3 s a probe succeeds and the circuit closes.
3. **timeout**: each attempt is cut after 500 ms, the retry also times out, the fallback returns cached data. The caller got an answer in ~1 s instead of hanging 3 s+ (or 100 s with the default `HttpClient`).
4. **bulkhead**: 12 simultaneous requests, limit 3 running + 2 queued: 5 succeed, 7 are rejected immediately.
5. **manual**: the same state machine driven by a fake clock, so no waiting.

## Using it in a real ASP.NET Core service

```csharp
builder.Services.AddHttpClient<InventoryClient>(c => c.BaseAddress = new Uri("http://inventory"))
       .AddStandardResilienceHandler();            // rate limiter > total timeout > retry > circuit breaker > attempt timeout
```

`AddStandardResilienceHandler` (package `Microsoft.Extensions.Http.Resilience`, built on Polly v8) is a sensible default.
Use `AddResilienceHandler("name", builder => ...)` (as the demo does) when you need custom behaviour. **Order matters**:
the first strategy added is the outermost.

## Rules of thumb

- **Retry only idempotent operations** (GET, PUT, or POST with an idempotency key - see demo 07). Retrying "charge the card" without idempotency double-charges.
- Always **cap** retries, use **exponential backoff with jitter** (otherwise 1000 clients retry in lockstep: a "retry storm").
- **Retries multiply**: 3 layers each retrying 3 times = 27 calls. Retry at one layer only.
- **Every outgoing call needs a timeout.** `HttpClient` defaults to 100 s.
- Fallbacks must be a conscious business choice: cached catalog, yes; cached account balance, no.
- Circuit breakers should be **per dependency** (per named client), not global.
- Measure it: Polly emits metrics/telemetry (`Polly.*` meters) for retries and breaker state; alert on "circuit open".

## Exercises

1. In `breaker`, change `FailureRatio` to `0.9` and `MinimumThroughput` to `10`. How many calls reach the service before it opens?
2. Add `AddRetry` *outside* the circuit breaker in `CircuitBreakerStates`. What happens when the circuit opens during the retries? Now move it *inside*. Which is better, and why?
3. Make the downstream fail only for POST. Should the retry handle POST? (Hint: `ShouldHandle` / `DisableFor(HttpMethod.Post)`.)
4. Make `ManualCircuitBreaker` count failures in a *window* (e.g. 5 failures in 30 s) instead of "in a row".

## Connection to this repository

In `src/`, the `Shopping.Aggregator` gateway fans out HTTP calls to Catalog, Basket and Ordering (see `Program.cs` and `Services/Services.cs`).
That is exactly where a slow downstream hurts most; check there how the typed clients are registered and consider adding `AddStandardResilienceHandler()`.
