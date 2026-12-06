using Session.SagaChoreography;
using Session.Shared;

return await Demo.RunAsync("Saga - CHOREOGRAPHY (no coordinator, services react to each other's events)", args,
    new Scenario("happy", "Happy path: events ripple through the services", Scenarios.HappyPath),
    new Scenario("payment-declined", "Payment declined: failure event -> stock released", Scenarios.PaymentDeclined),
    new Scenario("shipping-fails", "Shipping fails: compensation walks back via events", Scenarios.ShippingFails),
    new Scenario("duplicates", "At-least-once delivery: duplicates with and without an inbox", Scenarios.DuplicateDeliveries),
    new Scenario("stuck", "A broken participant: the order is stuck PENDING", Scenarios.StuckSaga));
