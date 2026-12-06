using Session.SagaOrchestration;
using Session.Shared;

return await Demo.RunAsync("Saga - ORCHESTRATION (one coordinator tells everyone what to do)", args,
    new Scenario("happy", "Happy path: reserve -> charge -> ship", Scenarios.HappyPath),
    new Scenario("payment-declined", "Payment declined: release the stock", Scenarios.PaymentDeclined),
    new Scenario("shipping-fails", "Shipping fails: refund + release (reverse order)", Scenarios.ShippingFails),
    new Scenario("crash", "Orchestrator crashes mid-saga and recovers (idempotency)", Scenarios.CrashAndRecover),
    new Scenario("compensation", "Compensation retries and manual intervention", Scenarios.CompensationRetries));
