using Session.DistributedTracing;
using Session.Shared;

return await Demo.RunAsync("Checkout failed — follow one trace id across services", args,
    new Scenario("trace", "One checkout, one trace (Gateway → Basket → Catalog → Ordering)", Scenarios.OneTraceAcrossServices),
    new Scenario("no-propagation", "Forgot to forward trace header — logs don't connect", Scenarios.WithoutPropagation),
    new Scenario("failure", "Ordering SQL times out — tree shows the root cause", Scenarios.FindTheFailure),
    new Scenario("baggage", "Pass tenant/user with the request", Scenarios.BaggageDemo),
    new Scenario("messaging", "Trace id on a RabbitMQ-style message", Scenarios.MessagingPropagation));
