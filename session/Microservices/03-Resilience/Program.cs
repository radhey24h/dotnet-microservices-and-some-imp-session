using Session.Resilience;
using Session.Shared;

return await Demo.RunAsync("Resilience - retry, circuit breaker, timeout, fallback, bulkhead", args,
    new Scenario("retry", "Retry with exponential backoff + jitter", Scenarios.RetryWithBackoff),
    new Scenario("breaker", "Circuit breaker: Closed -> Open -> Half-open -> Closed", Scenarios.CircuitBreakerStates),
    new Scenario("timeout", "Timeout + retry + fallback (a pipeline)", Scenarios.TimeoutAndFallback),
    new Scenario("bulkhead", "Bulkhead / concurrency limiter", Scenarios.BulkheadIsolation),
    new Scenario("manual", "A circuit breaker written by hand (see how it works)", Scenarios.HandWrittenCircuitBreaker));
