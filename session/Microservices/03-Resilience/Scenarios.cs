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
        Demo.Step("Checkout without retry: Inventory returns 503 twice then OK — first call fails");
        var downstream = new FakeDownstream
        {
            Behavior = (n, _) => Task.FromResult(n <= 2 ? FakeDownstream.Unavailable() : FakeDownstream.Ok()),
        };
        await Clients.CallAsync(Clients.Create(downstream), "plain client");

        Demo.Step("Same situation WITH retry — checkout still succeeds");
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

        Demo.Lesson("Use retry for short blips only. Cap attempts. Add a circuit breaker so a long outage does not hammer Inventory.");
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

        Demo.Step("Inventory is completely down. Eight checkouts try to call it:");
        for (var i = 1; i <= 8; i++)
        {
            await Clients.CallAsync(client, $"call {i}");
        }

        Demo.Info($"  calls that actually reached the service: {downstream.Calls} of 8  (the rest failed fast without touching the network)");

        Demo.Step("Wait 3s (breaker open). Inventory comes back online...");
        downstream.Behavior = (_, _) => Task.FromResult(FakeDownstream.Ok());
        await Task.Delay(TimeSpan.FromSeconds(3.2));

        Demo.Step("Next checkout is a probe; success closes the circuit");
        await Clients.CallAsync(client, "probe");
        await Clients.CallAsync(client, "normal call");

        Demo.Lesson("After enough failures, stop calling Inventory for a few seconds so Basket stays responsive and Inventory can recover.");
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

        Demo.Step("Inventory hangs: timeout 500ms, one retry, then show last known stock");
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

        Demo.Lesson("Always set a timeout. Fallback = show last known stock so the page still works (choose carefully what is safe to cache).");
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

        Demo.Step("Only 3 Inventory calls at a time (plus 2 waiting). Extra checkouts fail fast");
        var client = Clients.Create(downstream, pipeline => pipeline.AddConcurrencyLimiter(permitLimit: 3, queueLimit: 2));

        var results = await Task.WhenAll(Enumerable.Range(1, 12).Select(i => Clients.CallAsync(client, $"request {i,2}")));

        Demo.Info($"  succeeded: {results.Count(r => r == "ok")}   rejected: {results.Count(r => r != "ok")}   " +
                  $"(reached the service: {downstream.Calls})");

        Demo.Lesson("Limit how many checkout threads can wait on Inventory. Reject the rest fast so the rest of Basket still works.");
    }
}
