using Session.Resilience;
using Session.Shared;

return await Demo.RunAsync("Basket calls Inventory — what if Inventory is down or slow?", args,
    new Scenario("retry", "Inventory returned 503 twice, then recovered — retry", Scenarios.RetryWithBackoff),
    new Scenario("breaker", "Inventory is down — stop calling it for a while", Scenarios.CircuitBreakerStates),
    new Scenario("timeout", "Inventory hangs — timeout + return last known stock", Scenarios.TimeoutAndFallback),
    new Scenario("bulkhead", "Too many slow Inventory calls — protect Basket", Scenarios.BulkheadIsolation));
