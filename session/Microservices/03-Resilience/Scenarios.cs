using Polly;
using Polly.CircuitBreaker;
using Polly.Fallback;
using Polly.Retry;
using Polly.Timeout;
using Microsoft.Extensions.Http.Resilience;
using Session.Shared;

namespace Session.Resilience;

public static class Scenarios
{
    // =========================================================================================== 1
    public static async Task RetryWithBackoff()
    {
        Demo.Step("WITHOUT resilience: the dependency has a 2-call hiccup (503, 503, then healthy)");
        var downstream = new FakeDownstream
        {
            Behavior = (n, _) => Task.FromResult(n <= 2 ? FakeDownstream.Unavailable() : FakeDownstream.Ok()),
        };
        await Clients.CallAsync(Clients.Create(downstream), "plain client");

        Demo.Step("WITH retry (3 retries, exponential backoff 200ms, 400ms.. + jitter)");
        downstream = new FakeDownstream
        {
            Behavior = (n, _) => Task.FromResult(n <= 2 ? FakeDownstream.Unavailable() : FakeDownstream.Ok()),
        };
        var client = Clients.Create(downstream, pipeline => pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            Delay = TimeSpan.FromMilliseconds(200),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,   // spreads retries of many callers so they do not hammer the service in sync
            OnRetry = args =>
            {
                Demo.Warn($"  retry #{args.AttemptNumber + 1} scheduled in {args.RetryDelay.TotalMilliseconds:0} ms " +
                          $"(last result: {(args.Outcome.Result is { } r ? ((int)r.StatusCode).ToString() : args.Outcome.Exception?.GetType().Name)})");
                return default;
            },
        }));
        await Clients.CallAsync(client, "retrying client");
        Demo.Info($"  the downstream saw {downstream.Calls} attempts for ONE business call");

        Demo.Lesson("Retry fixes transient faults (blips, deploys, throttling). Only retry idempotent calls, always cap attempts, use backoff + jitter. Alone it can make an outage worse -> add a circuit breaker.");
    }

    // =========================================================================================== 2
    public static async Task CircuitBreakerStates()
    {
        var downstream = new FakeDownstream { Behavior = (_, _) => Task.FromResult(FakeDownstream.Unavailable()) };   // hard down

        var client = Clients.Create(downstream, pipeline => pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,                           // open when >= 50% of calls fail ...
            MinimumThroughput = 4,                        // ... but only judge after at least 4 calls ...
            SamplingDuration = TimeSpan.FromSeconds(10),  // ... within this window
            BreakDuration = TimeSpan.FromSeconds(3),      // stay open this long before probing
            OnOpened = args => { Demo.Bad($"  >>> CIRCUIT OPENED (for {args.BreakDuration.TotalSeconds}s)"); return default; },
            OnHalfOpened = _ => { Demo.Warn("  >>> circuit HALF-OPEN: letting one probe call through"); return default; },
            OnClosed = _ => { Demo.Good("  >>> circuit CLOSED again"); return default; },
        }));

        Demo.Step("The dependency is DOWN. Eight calls in a row:");
        for (var i = 1; i <= 8; i++)
        {
            await Clients.CallAsync(client, $"call {i}");
        }

        Demo.Info($"  calls that actually reached the service: {downstream.Calls} of 8  (the rest failed fast without touching the network)");

        Demo.Step("Waiting for the break duration (3s) while the dependency recovers ...");
        downstream.Behavior = (_, _) => Task.FromResult(FakeDownstream.Ok());
        await Task.Delay(TimeSpan.FromSeconds(3.2));

        Demo.Step("Next call is the probe; success closes the circuit");
        await Clients.CallAsync(client, "probe");
        await Clients.CallAsync(client, "normal call");

        Demo.Lesson("The breaker protects the CALLER (no threads piling up on timeouts) and gives the CALLEE time to recover. 'BrokenCircuitException' is an answer in microseconds, not after a 30s timeout.");
    }

    // =========================================================================================== 3
    public static async Task TimeoutAndFallback()
    {
        var downstream = new FakeDownstream
        {
            Behavior = async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(3), ct);   // the dependency hangs
                return FakeDownstream.Ok();
            },
        };

        Demo.Step("Pipeline (outer -> inner): Fallback > Retry(1) > Timeout(500 ms per attempt)");
        var client = Clients.Create(downstream, pipeline => pipeline
            .AddFallback(new FallbackStrategyOptions<HttpResponseMessage>
            {
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>().Handle<Exception>().HandleResult(r => !r.IsSuccessStatusCode),
                FallbackAction = _ =>
                {
                    Demo.Warn("  fallback: serving the last known value instead of an error");
                    return Outcome.FromResultAsValueTask(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"sku":"KB-1","stock":-1,"source":"cached-fallback"}"""),
                    });
                },
            })
            .AddRetry(new HttpRetryStrategyOptions { MaxRetryAttempts = 1, Delay = TimeSpan.FromMilliseconds(100) })
            .AddTimeout(new HttpTimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromMilliseconds(500),
                OnTimeout = _ => { Demo.Warn("  attempt timed out after 500 ms (the dependency is hanging)"); return default; },
            }));

        await Clients.CallAsync(client, "call with hanging dependency");

        Demo.Lesson("Always set a timeout (the default HttpClient timeout is 100 s!). A fallback turns 'error' into 'degraded but working' - choose it consciously: stale prices may be fine, a stale balance is not.");
    }

    // =========================================================================================== 4
    public static async Task BulkheadIsolation()
    {
        var downstream = new FakeDownstream
        {
            Behavior = async (_, ct) =>
            {
                await Task.Delay(400, ct);   // slow dependency
                return FakeDownstream.Ok();
            },
        };

        Demo.Step("Concurrency limiter: max 3 calls in flight + 2 waiting; everything else is rejected immediately");
        var client = Clients.Create(downstream, pipeline => pipeline.AddConcurrencyLimiter(permitLimit: 3, queueLimit: 2));

        var results = await Task.WhenAll(Enumerable.Range(1, 12).Select(i => Clients.CallAsync(client, $"request {i,2}")));

        Demo.Info($"  succeeded: {results.Count(r => r == "ok")}   rejected: {results.Count(r => r != "ok")}   " +
                  $"(reached the service: {downstream.Calls})");

        Demo.Lesson("A bulkhead (named after ship compartments) keeps one slow dependency from eating all your threads / connections, so the rest of the service stays healthy. Rejecting fast is a feature.");
    }

    // =========================================================================================== 5
    public static async Task HandWrittenCircuitBreaker()
    {
        var clock = new ManualClock();
        var healthy = false;
        var breaker = new CircuitBreaker(failureThreshold: 3, breakDuration: TimeSpan.FromSeconds(30), clock,
            (from, to) => Demo.Bad($"  state: {from} -> {to}"));

        async Task Try(string label)
        {
            try
            {
                await breaker.ExecuteAsync(() => healthy
                    ? Task.FromResult("pong")
                    : throw new InvalidOperationException("dependency error"));
                Demo.Good($"  {label}: success   (state {breaker.State})");
            }
            catch (CircuitOpenException ex)
            {
                Demo.Warn($"  {label}: rejected without calling -> {ex.Message}");
            }
            catch (Exception ex)
            {
                Demo.Warn($"  {label}: dependency failed -> {ex.Message}   (state {breaker.State})");
            }
        }

        Demo.Step("Three consecutive failures open the circuit (threshold = 3)");
        for (var i = 1; i <= 3; i++) await Try($"call {i}");

        Demo.Step("Open: calls are rejected at once");
        await Try("call 4");

        Demo.Step("30 seconds later (we move a fake clock) the next call is a probe, but the dependency is still broken");
        clock.Advance(TimeSpan.FromSeconds(31));
        await Try("probe 1");

        Demo.Step("Another 30 seconds, the dependency has recovered: the probe succeeds and the circuit closes");
        clock.Advance(TimeSpan.FromSeconds(31));
        healthy = true;
        await Try("probe 2");
        await Try("call 5");

        Demo.Lesson("Set a breakpoint in CircuitBreaker.ExecuteAsync and walk the three states. Polly adds sliding windows, failure ratios, jitter and metrics, but the state machine is exactly this.");
    }
}
