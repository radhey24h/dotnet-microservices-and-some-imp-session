using Session.AsyncAwait;
using Session.Shared;

return await Demo.RunAsync(".NET async/await - deadlocks, WhenAll, fire-and-forget, cancellation, starvation", args,
    new Scenario("deadlock", "Sync-over-async deadlock (and the fixes)", Scenarios.Deadlock),
    new Scenario("whenall", "Task.WhenAll: concurrency and lost exceptions", Scenarios.WhenAllAndErrors),
    new Scenario("fire-and-forget", "Fire-and-forget: the silent failure", Scenarios.FireAndForget),
    new Scenario("cancellation", "CancellationToken: cooperative cancellation", Scenarios.Cancellation),
    new Scenario("starvation", "Thread-pool starvation: blocking vs awaiting", Scenarios.ThreadPoolStarvation));
