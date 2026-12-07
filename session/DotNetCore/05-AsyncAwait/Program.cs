using Session.AsyncAwait;
using Session.Shared;

return await Demo.RunAsync("async/await — keep checkout responsive", args,
    new Scenario("deadlock", ".Result on async code can freeze forever", Scenarios.Deadlock),
    new Scenario("whenall", "Call 5 services together, not one by one", Scenarios.WhenAllAndErrors),
    new Scenario("fire-and-forget", "Send email without await — failure disappears", Scenarios.FireAndForget),
    new Scenario("cancellation", "User left the page — stop the work", Scenarios.Cancellation),
    new Scenario("starvation", "Blocking calls make the whole API lag", Scenarios.ThreadPoolStarvation));
