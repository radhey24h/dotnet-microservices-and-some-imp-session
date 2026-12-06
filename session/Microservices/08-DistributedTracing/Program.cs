using Session.DistributedTracing;
using Session.Shared;

return await Demo.RunAsync("Distributed tracing - trace id, spans, W3C propagation, baggage", args,
    new Scenario("trace", "One request = one trace across four services", Scenarios.OneTraceAcrossServices),
    new Scenario("no-propagation", "What happens when a hop does NOT forward the headers", Scenarios.WithoutPropagation),
    new Scenario("failure", "Find the root cause of a failure from a trace", Scenarios.FindTheFailure),
    new Scenario("baggage", "Baggage: context that travels with the request", Scenarios.BaggageDemo),
    new Scenario("messaging", "Propagation through a message broker (parent vs link)", Scenarios.MessagingPropagation));
